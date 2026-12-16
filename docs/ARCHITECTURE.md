# Moment Path — Architecture

Last updated 2026-12-16 (Phase 8, part 15).

**Status legend used throughout:** `APPROVED` (decided by the user) ·
`PROPOSED` (assistant recommendation, awaiting approval) · `SCAFFOLDED PENDING APPROVAL`
(created so that the project builds, cheap to reverse).

---

## 1. System shape

```
┌──────────────────────────┐        HTTPS         ┌───────────────────────────┐
│  Flutter app (Android)   │  ─────────────────►  │  ASP.NET Core Web API     │
│  release APK on device   │   ngrok tunnel in    │  localhost, modular       │
│                          │   development        │  monolith                 │
│  SQLite (Drift)          │                      │                           │
│  - offline outbox        │                      │   ├── SQL Server 2022     │
│  - raw location points   │                      │   └── Media store         │
│  - captured media queue  │                      │       (outside SQL)       │
└──────────────────────────┘                      └───────────────────────────┘
```

The mobile app is the **local source of truth for capture**: location points and Moments
are written locally first and synchronised afterwards. The backend is the **authority for
privacy, entitlements and all limits**. No client assertion about privacy, photo counts,
video duration or rewarded-ad completion is ever trusted.

---

## 2. Backend architecture

### 2.1 Solution layout — `SCAFFOLDED PENDING APPROVAL` (D-03)

```
backend/MomentPath.slnx
  src/MomentPath.Domain          entities, value objects, invariants, privacy rules; no dependencies
  src/MomentPath.Application     use cases, DTOs, validation, authorization policies
  src/MomentPath.Infrastructure  EF Core + SQL Server, tuned SQL, Google token validation,
                                 IMediaStore, background jobs
  src/MomentPath.Contracts       request/response contracts shared with API consumers
  src/MomentPath.Api             endpoints, authentication, versioning, rate limiting, ProblemDetails
  tests/MomentPath.Domain.UnitTests
  tests/MomentPath.Application.UnitTests
  tests/MomentPath.Api.IntegrationTests   (WebApplicationFactory against real SQL Server)
```

Dependency direction: `Domain` ← `Application` ← `Infrastructure` ← `Api`, with `Contracts`
shared by `Application` and `Api`. Verified by an actual build.

Feature modules are **folders**, not assemblies: Identity, Users, Tracking, Journeys,
Moments, Media, Privacy, Globe, Feed, EarthMate, Social (comments, favourites, reports,
blocks, hides), Entitlements, Notifications, Moderation, Ops. One deployable unit with
clean seams for later extraction. Deliberately avoided: repository-per-entity, mediator
buses, and other abstraction the specification warns against.

Target framework: `net10.0` — `SCAFFOLDED PENDING APPROVAL` (D-02).

### 2.2 Privacy by type — `PROPOSED` (A-01)

Exact coordinates are not a member of any contract reachable from a public endpoint. Three
distinct projection types exist instead of one conditionally-masked type:

| Type | Audience | Location content |
|---|---|---|
| `OwnerMomentDto` | the owner only | exact coordinates |
| `MateMomentDto` | authorized Earth Mate relationships | per approved policy |
| `PublicMomentDto` | Globe and public surfaces | **approximated coordinates only** |

Rationale: with a single type plus an `if`, one forgotten flag leaks a home address. With
separate types, a leak requires someone to write a new mapping. Backed by integration tests
that serialize every public response and assert the exact latitude and longitude never
appear anywhere in the payload.

### 2.3 Public coordinates computed once — `PROPOSED` (A-02)

A deterministic offset derived from `HMAC(serverSecret, locationId)` places the public point
within approximately one kilometre of the real one. It is computed at publish time and
**stored immutably**.

Rationale: re-randomising per request would let an observer average repeated reads and
recover the true centre. A stored value also keeps map tiles, clusters, caches and any CDN
consistent with each other.

**Built in Phase 8 part 1, with one correction (D-72).** This section originally keyed the offset
on `momentId` and stored it in a `MomentPublicLocation` table. Keyed on the Moment, every Moment
at one place gets an independent offset around the same true point, and the mean of n of them
converges on that point - twenty public Moments at home locate it to about 220 m. Globe's own
clustering computes that mean on the observer's behalf, which is the surface R-04 names as
"cluster centroids at high zoom". Keyed on the **location anchor**, every Moment at a place
publishes the same point and repetition reveals nothing, which is also why the columns live on
`MomentLocations` rather than in a table of their own.

Offset uniformly over the disc (the radius scaled by the *square root* of the derived value, not
by the value itself), stored to three decimal places in a `decimal(6,3)` column so that nothing
can later write a coordinate more precise than the value deserves. See
`PublicLocationProjector`.

**Part 4 built the clustering this correction was made for** (D-75), and the keying is what makes it
safe: the points a cell averages belong to distinct places and are frozen, so every average Globe
computes is one an observer could already compute from the point query's own responses. `GlobeGrid`
is consequently the file that would *become* this leak if the point ever went back to being
per-Moment, and the argument is written there as well as here. The published precision also turned
out to set the lattice's own limit - a cell finer than the 0.001-degree step between two published
points cannot group anything - so `GlobeGrid.MaxZoom` is computed from
`PublicCoordinate.DecimalPlaces` rather than chosen.

**Part 8's filters are the first thing that would have exploited the original keying** (D-79). A
capture window that isolates one Moment at a time at one place would, under a per-Moment offset, have
handed an observer a fresh independent sample of the same truth on every request - and the cluster
query would have averaged them towards the capture on their behalf, at any zoom. With the offset keyed
on the place there is nothing to average: narrowing a window until one Moment survives yields that
place's published point, which is what the point query returns for it anyway. **A filter narrows a
set; a box narrows a coordinate**, which is why `GlobeFilter` needs no equivalent of `GlobeBounds`'
warning and why nothing on it may ever become a radius or a centre.

**Part 15 keys the offset on an area rather than on a place** (D-84, user-approved). Keying on the
place stopped repetition at one place from averaging away, but two places were two independent
offsets, so a user's home, cafe and gym - several anchors within a few hundred metres - were
independent samples around that cluster, averaging down as roughly the radius over the square root of
the count. The key is now `HMAC(secret, userId || cell)` applied to the **cell's centre**, so every
place of one user inside one cell publishes one identical point and there is nothing to average. The
cell is 0.004 degrees, deliberately not `GeoGrid`'s 0.001, which narrows a lookup rather than
deciding anything. Two consequences are accepted rather than hidden: a Globe marker can now stand for
several of one user's places, and the stated error grew to 1,394.5 m because a place in a corner of
its cell is further from the point published for it.

**Part 12 ties the words to the number** (D-83). Five surfaces stated the approximation bound in
prose, each as its own literal, none referring to `PublishedCoordinate.maxErrorMeters` - so the
figure could have changed without a single failure. `approximateBound` is now the one string the
five quote, and a test holds the constant to the range those words can honestly describe. The same
part removed a claim that could not be checked rather than rewording it: a Moment captured on another
device is counted and not inserted (I-40), so the capture screen no longer says one is visible
anywhere the user signs in.

**Part 11 covers the other control that can publish** (D-82, closing I-43). The capture screen can
set a Moment public before it is ever saved, where there is no row to read a point from, so the same
question is asked of a *position*: find the place a capture here would join by D-49's radius rule -
the third reader of that one rule - and ask whether it has a point. Every uncertainty resolves toward
asking, and the fix's accuracy deliberately does not widen the search, because matching a place is
what silences the question. The dialog itself is one shared function, since privacy copy kept in two
places eventually disagrees with itself and the stale half is the one nobody reads.

**Part 10 is where it reaches the person deciding** (D-81). Parts 6 and 7 explain the published
point on a map; the control that publishes a Moment is on the viewer, which a user can reach, use and
leave without opening one. `PublishedDisclosure` sorts a row into four states - never published,
public with no point yet, public with a point, private with a point - because the two a reader calls
impossible are both ordinary, and the viewer states the real offset for this place rather than the
bound a stranger could infer. The first public Moment at a place is confirmed and no later one is,
the predicate being the place's point rather than the Moment's visibility: the first share is a
permanent disclosure about a location and every later one discloses nothing new. Where this device's
knowledge of the point is stale (I-40), it over-warns, which is the safe direction.

**Part 7 is where it becomes checkable** (I-39, D-78). The owner's own Moment response carries the
published point alongside the exact one - the only place in this product where those two numbers sit
together, and defensible only because the recipient is the person both describe. It is reported
whenever the *place* has a point, including when nothing there is public any more, because a place
never un-publishes (D-73). The map draws both circles with a line between them, so a user can see for
themselves the two properties this whole section rests on: that every Moment at one place shares one
point, and that the point never moves. Those were previously things to be believed.

**Part 5 is where this reaches the eye** (D-76). The stored point is the thing a user actually sees,
so the device never draws it as a point: a place is a circle of 1,394.5 m since part 15 and was
1,080 m before it - the offset disc, the privacy cell's half-diagonal (D-84) and the
slack three decimal places add - measured in metres on the ground rather than pixels on the screen,
so the uncertainty becomes *more* visible as the user zooms in, which is when a marker would
otherwise start reading as an address. A cluster centroid gets no circle at all, because the mean of
several kilometre-wide approximations has no radius that would mean anything. And because one place
publishes one point, the device groups Moments into places before drawing: forty Moments at a cafe
are one circle and one tappable marker, not forty identical circles stacked on each other.

### 2.4 Three-tier location data — `PROPOSED` (A-03)

```
RawLocationPoints     append-only, exact, owner-only, original timestamps preserved
        │  validation and filtering pipeline
        ▼
TrackPoints           validated points with quality metadata
        │  segmentation and simplification
        ▼
JourneySegments       derived geometry for rendering; gaps are explicit rows
```

Simplification never destroys raw data. Tracking gaps are first-class records rather than
something inferred from absent rows, so the map can show a gap as a gap and never bridge
two unrelated journeys into one misleading line.

Idempotency: every point carries a client-generated identifier, with a unique index on
`(UserId, ClientPointId)`, so retries and partial synchronisation cannot create duplicates.

**Built in Phase 3:** the raw tier and the gap records, on both the server and the device, with
the quality pipeline's judgement stored beside each fix rather than applied to it. See
`LOCATION_TRACKING.md` section 3.

**Built in Phase 4, and as a computation rather than a table (D-42):** the derived tier exists as
`JourneyRoute`, built from the raw tier on every read. A segment is a pure function of the accepted
fixes and the recorded gaps, and both keep arriving after a journey is stopped - offline recording
syncs late, and a gap is sent twice, once when it opens and again when it closes - so a stored
segment row would be stale the moment either landed. The response contract is the segments, so the
storage can change later without the contract changing. See `JOURNEY_VISUALISATION.md`.

**One deviation, documented:** the raw tier stores coordinates as `float` rather than
`decimal(9,6)`. Decimal rounds to roughly 0.11 m, which is invisible against GPS accuracy - and
that is exactly what makes it wrong for the one table this section declares exact and
append-only. The decimal choice still stands for the derived and public tiers. See D-35.

### 2.5 Data access — `PROPOSED` (A-04)

EF Core for writes and ordinary reads; hand-written SQL for spatial, bounding-box,
clustering and feed queries where generated SQL and tuned SQL diverge sharply. Spatial
support via a persisted computed `geography` column with a spatial index, while plain
`decimal(9,6)` latitude and longitude columns are retained for simple filters and for
debugging.

**Answered in Phase 8 part 3, and the answer was smaller than expected.** Neither Phase 3 nor Phase
4 added a `geography` column or a spatial index, because nothing queried spatially; Phase 4 was
expected to be the trigger and was not, since rendering a route *returns* geometry for one journey
rather than filtering on it. Globe is the first real spatial query, and it turns out to be a
rectangle over two `decimal(6,3)` columns - which is a range seek, served by two filtered composite
indexes and no spatial type at all.

So `geography` is still not built, now for a better reason than "nothing asks": the thing that asks
does not need it. It earns its place when the query stops being a rectangle - a radius, a true
distance ordering, a polygon.

**Part 8's filters needed no migration either**, which is worth recording beside the above: the
filtered composite index already leads on visibility and then capture time, so a capture window is a
seek on the index the ordering was built for, and the media filter reaches the asset table through its
unique index on the Moment. The stored aggregate this section's warning is really about is still the
unfiltered whole-world count.

**Part 4 then asked both questions again and got the same answer twice.** Clustering was named here
as the likely first use of a `geography` column and of hand-written SQL, and it needed neither. The
aggregate is a `GROUP BY FLOOR(...)` over the same filtered index - still a range seek with an
arithmetic grouping on top - and the generated plan is what hand-written SQL would have asked for.
There was a positive reason not to write it by hand as well: the lattice's arithmetic is defined once
in `GlobeGrid`, where the domain tests check it, and a string would have put a second definition of
it somewhere the two could drift apart silently.

What part 4 did hit is the other half of this section's warning - the point where generated SQL and
tuned SQL diverge - but from an unexpected direction. EF typed a parameter from the column it was
divided into, so the cell size reached SQL Server as `decimal(6,3)` and 0.001373 became 0.001;
`EF.Constant` fixed it by inlining the value as a literal. The lesson is the one part 3 already
recorded from the opposite side: with a value-converted column, the conversion follows the column
into every expression it touches, in both directions.

SQL will earn its place at a stored aggregate that avoids scanning the box at all, which is the
change a million public Moments will force and nothing before that will.

### 2.6 Session model — `PROPOSED` (A-05)

Short-lived JWT access token plus an opaque refresh token stored **hashed** in SQL Server,
with rotation, reuse detection and per-device revocation. A Google ID token is used exactly
once, at exchange time, and is never used as a session token. Tokens are never logged.

---

## 3. Flutter architecture — stack `APPROVED` (D-04)

Riverpod (state and dependency injection), go_router with `StatefulShellRoute`
(navigation, per-tab state preservation, deep links), Drift over SQLite (local store and
sync outbox), Dio (HTTP, with interceptors for token refresh, retry with backoff, and
idempotency keys).

### 3.1 Folder layout — `PROPOSED`

```
lib/
  app/            bootstrap, dependency injection, router, theme, environment config
  core/           errors, result types, network, logging, permissions, utilities
                  formatting/ app-wide distance, duration and date formats
                  geo/        the haversine, shared by anything that measures a distance
                  map/        tile sources, tile-failure tracking, attribution and offline chrome
                  privacy/    the published coordinate's precision and error, read by both maps
  design_system/  tokens and reusable components (buttons, cards, state views, sheets, viewers)
  data/
    local/        Drift database, DAOs, outbox and queue tables
    remote/       Dio API client and interceptors
    repositories/
  domain/         entities, value objects, use cases
  features/       auth, path, moment, globe, earthmate, feed, profile, settings
                  (each with presentation/ and state/)
  services/       tracking, sync, camera, media_upload, notifications
```

No significant business logic in widgets. No giant files. Packages are added only when a
concrete need exists.

**What moves into `core/` and when** - added 2026-12-14, after Phase 8 part 5 moved two files there.
A file starts in the feature that needs it. It moves to `core/` the moment a *second* feature needs
it, and the move happens then rather than later, because the alternative is an import that reaches
into another feature's `presentation/` - and one such import makes the layering rule decorative for
every import after it. `core/formatting/app_formats.dart` and `core/map/` both arrived this way:
the formats file had already been reached across for by diagnostics, and the tile chrome was about to
be reached across for by Globe. `core/geo/` followed in part 6, having been reached across for by Your
Moment since Phase 5, and `core/privacy/` in part 7, when Your Moment's map needed the published
error Globe already drew with. Neither move changed behaviour; each was made as a separate step,
verified green, before the feature that needed it was written.

### 3.2 Feed state restoration — `PROPOSED`

This is an explicit, separately tested product requirement, so the architecture is chosen
around it rather than retrofitted:

- Feed items, pagination cursor and selected filter live in a `keepAlive` provider keyed by
  filter, so switching filters and returning does not discard loaded pages.
- The Image Viewer and Video Player are pushed **onto the same shell branch navigator** as
  the feed, so the feed widget is never disposed while a viewer is open.
- Scroll position is restored by **item key anchor**, not pixel offset, so items arriving
  late cannot shift the restored view.

### 3.3 Offline and synchronisation — `PROPOSED`

One shared mechanism, not one per feature. A single transactional outbox in Drift carries
pending location batches, Moment creations and media uploads, each with attempt counts,
backoff, an idempotency key and a terminal-failure state surfaced in the UI. Nothing is
reported as synchronised until the server has acknowledged it, and pending data is never
silently discarded.

**Phase 3 added the worker that drains it**, and with it two rules that only became visible once
there was something real in the queue: a run sends in strict order and halts at the first failure
it will retry, because operations on one journey are causally ordered; and it steps over an entry
it has given up on, because otherwise one dead entry freezes the queue forever. The second rule
is why the server accepts points for a bounded window after a journey was stopped. See D-34 and
`LOCATION_TRACKING.md` section 7.

**Phase 8 part 9 added the other direction, and it is deliberately not the outbox.** The outbox
carries what this device has decided; `MomentRefreshService` asks what the server has decided, once a
session and on a pull, and writes it onto rows this device already holds (D-80). The two are kept
apart by a rule rather than by convention: the refresh touches only rows that are synced, unqueued
and unrefused, so a row in flight has exactly one writer. Three further rules make the asking safe -
silence is never a deletion, because the list is capped and absence means "older than the hundredth";
a Moment the server knows and this device does not is counted rather than inserted (I-40); and a
local media file the server's description no longer matches is treated as a cache and evicted, which
is only sound because an unsynced row - whose file is the only copy there is - is never reached.

The thing it actually backfills could not have been computed locally at all: a place's published
point is `HMAC(serverSecret, locationId)` and the key is deliberately not on the phone (D-73), so
before this the device only ever learned one as a side effect of uploading or editing.

---

## 4. Development deployment model

Release APK on a physical device, reaching the localhost API through an ngrok tunnel,
backed by local SQL Server. Consequences that shape Phase 1:

1. The API base URL must be configurable without rebuilding, because the free ngrok tunnel
   URL changes on restart (D-06).
2. A release APK has no debugger attached, so structured logging and an in-app diagnostics
   view (recent API calls, sync queue depth, tracking state) are part of the foundation
   rather than an afterthought.
3. Google Sign-In in a release APK requires the release keystore SHA-1 to be registered on
   the Android OAuth client (risk R-02), so signing is settled before Phase 2.

---

## 5. Roadmap adjustments — `PROPOSED` (A-06)

1. Build the shared offline, sync and outbox infrastructure in **Phase 1**, rather than
   separately inside Phase 3 and again in Phase 5.
2. Merge **Phase 6 (Media Infrastructure) into Phase 5 (Your Moment)**, or run Phase 6
   first. Building capture against a non-existent upload target guarantees rewriting the
   upload state machine.
3. Enforce photo and video limits server-side in **Phase 5**, with rewarded ads merely
   granting entitlements later in Phase 11. The entitlement tables must exist in the
   Phase 5 schema or the limits get bolted on insecurely.
4. Fold **Phase 7 (Moment Map) into Phase 8 (Globe)** — same spatial query layer, same
   clustering, same privacy projection.

Resulting order: Phase 0 → 1 → 2 → 3 → 4 → 5 with 6 → 8 with 7 → 9 → 10 → 11 → 12 → 13 → 14.
