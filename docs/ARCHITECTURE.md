# Moment Path — Architecture

Last updated 2026-11-25 (Phase 0).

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

A deterministic offset derived from `HMAC(serverSecret, momentId)` places the public point
within approximately one kilometre of the real one. It is computed at publish time and
**stored immutably** in `MomentPublicLocation`.

Rationale: re-randomising per request would let an observer average repeated reads and
recover the true centre. A stored value also keeps map tiles, clusters, caches and any CDN
consistent with each other.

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

### 2.5 Data access — `PROPOSED` (A-04)

EF Core for writes and ordinary reads; hand-written SQL for spatial, bounding-box,
clustering and feed queries where generated SQL and tuned SQL diverge sharply. Spatial
support via a persisted computed `geography` column with a spatial index, while plain
`decimal(9,6)` latitude and longitude columns are retained for simple filters and for
debugging.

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
