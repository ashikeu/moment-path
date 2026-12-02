# Journey Visualisation

**Status of this document:** living. Written during Phase 4 (2026-12-02), when journeys first
became something to look at rather than only something to record.

This covers how a recorded journey becomes a line on a map, what the figures beside it mean, and
which of them are measurements rather than estimates. `LOCATION_TRACKING.md` covers the recording
that produces the data; this covers reading it back.

---

## 1. The one rule everything here serves

**A gap is never bridged.** P-08 is a recording requirement and a rendering requirement, and the
rendering half is the easier one to break, because the mistake looks like an improvement: flatten
a journey into one list of points, draw one line, get a tidier picture. That picture asserts a
route nobody recorded.

So the break is decided once, on the server, and expressed in the shape of the data rather than
left to a convention a client has to honour:

```
GET /api/v1/journeys/{id}/route
  segments: [ { points: [...] }, { points: [...] } ]   <- two lists, not one
  gaps:     [ { startedAt, endedAt, reason } ]
```

A client draws one polyline per segment. There is no single point list it could join by accident,
and `JourneyMap` is tested on exactly that: *no polyline contains points from two segments*.

Gaps are drawn as an absence with its ends marked, not as a dotted line. A line of any kind across
a gap suggests a path, and there was none.

---

## 2. How a route is built

`JourneyRoute.Build` is a pure function of a journey, its stored fixes and its recorded gaps.

```
raw fixes (all of them, any order)
  │
  ├─ rejected fixes removed from geometry, kept in the counts      P-07
  │
  ├─ sorted by recorded time, tie-broken by device identifier
  │
  ├─ split wherever a recorded gap overlaps the interval
  │  between two consecutive fixes                                 D-45
  ▼
segments ── each a stretch that may be drawn as one line
  │
  └─ statistics computed here, from the FULL accepted set          D-46
       │
       └─ geometry thinned afterwards, for drawing only            D-44
```

Four things about that order are load-bearing:

- **Sorting happens here, not in the caller.** Storage order is arrival order: fixes are written as
  batches land, and a retried batch lands out of order routinely.
- **The tie-break is not decoration.** Two fixes can carry the same timestamp at the resolution the
  platform reports. Without it, identical stored data could render in a different order on two
  reads, and the distance would wobble with it.
- **Statistics come before thinning.** Measuring a thinned line under-reports, and the error grows
  with the tolerance, so a user who zoomed out would watch their walk get shorter.
- **Only a recorded gap splits a line.** Splitting on a time threshold would invent gaps the
  recorder never observed - see D-45.

### The derived tier is computed, not stored

A-03's `JourneySegments` exists as a computation, not a table (D-42). Segments are a function of
the accepted fixes and the recorded gaps, and both keep arriving after a journey is stopped:
offline recording syncs late, and a gap is sent twice, once when it opens and again when it
closes. A stored row would be stale the moment either landed.

### What breaks a line, precisely

A gap breaks the line between fixes `a` and `b` when `gap.StartedAt < b.RecordedAt` and
`(gap.EndedAt ?? forever) > a.RecordedAt` - an overlap, not a containment. A paused journey opens
its gap immediately after one fix and closes it immediately before the next, so the gap touches
the fixes either side rather than sitting strictly between them; a containment test would miss the
commonest gap there is.

---

## 3. The figures, and what each one actually claims

| Figure | What it is | What it is not |
|---|---|---|
| `distanceMeters` | Sum of great-circle distances between consecutive accepted fixes, **within** segments | Not the path walked - a polyline between samples cuts every corner, so it is short. Said on screen for every journey |
| `recordedDurationSeconds` | Sum of the segment durations | Not the journey's span. Every gap is excluded by construction, not by subtracting one total from another |
| `observedDurationSeconds` | Last observed mark minus the start | Never measured against the server clock, so two reads of one journey agree |
| `closedGapDurationSeconds` | Total length of gaps whose end is known | Open gaps are **counted, not measured**. An unresolved interruption has no length, and guessing one from the clock would turn "we do not know" into a number |
| `averageSpeedMetersPerSecond` | Distance over **recorded** time | Not over the journey's span. Dividing by a span containing a two-hour gap would report a walk as a stroll that never happened. Absent when there is nothing to divide |
| `maxReportedSpeedMetersPerSecond` | The highest speed the **platform** reported | Never derived from two fixes: that figure is a function of the sampling interval and would exceed anything real as soon as two fixes arrived close together. Absent when the platform never reported one, which is not the same as standing still |
| `excludedPointCount` | Fixes the device judged unusable | Not deleted data. They are stored with their original values and counted here, so a sparse route can be explained rather than looking lost (P-07) |

### Why this disagrees with the running total, on purpose

`Journey.DistanceMeters` accumulates as batches arrive. When a fix lands the recorder cannot know
that the silence before it was a gap, so it adds the displacement anyway. The route figure is
computed later with every gap known, so it is **normally smaller** - and correct, because the
ground across a gap was never observed being travelled (D-46).

Both are shown, differently: the history list shows the running total with a tilde, and the detail
screen shows the authoritative figure with its qualifications. A test asserts the inequality, so
the difference stays intended behaviour rather than drifting into a bug.

---

## 4. Simplification

Thinning for drawing uses Ramer-Douglas-Peucker, applied per segment, after every figure is
computed. It is requested by the client (`?simplifyToleranceMeters=`), and the server echoes back
the tolerance it actually applied - a request below one metre is treated as no request, because it
is below GPS accuracy and could remove nothing meaningful.

Three guarantees:

- **No measurement changes.** Distance, duration, speed and all counts come from the full accepted
  set. A test reads one journey at four tolerances and asserts one distance.
- **Endpoints always survive.** The first and last fix of a segment are where a journey, a pause or
  a gap begins and ends, so a simplified segment still starts and ends at the times it reports.
- **The cost is bounded.** Input above 6,000 points is strided down first (D-44). This came from a
  measurement: 20,000 fixes shaped as a worst case took about twenty seconds, which is not an
  amount of processor time a read endpoint may spend. A test pins it.

`PointCount` on a segment reports the geometry being sent, so a client can tell it is holding a
thinned line, while the recorded total stays in the statistics.

---

## 5. The screens

### Journey history (`/path/journeys`)

A child route of the Moment and Path branch, not a top-level one, so opening it does not dispose
Your Path and the recording state on it.

- **Date filters.** All time, Today, Last 7 days, Last 30 days, and a custom range. Presets resolve
  against local time, because "today" means the user's today; a window built in UTC would put an
  evening walk on the wrong date. A custom range includes all of the last chosen day.
- **The window matches on overlap**, so a journey from 23:40 to 00:20 is found by a request for
  either day. Matching on the start alone would hide it from the later day entirely, which is the
  sort of absence a user reads as lost data.
- **Per journey / Single line.** Per-journey colours answer "which journey is which"; Single Line
  mode (P-09) answers "what shape is where I go", where a dozen colours is noise. The segments stay
  separate in both: one colour is a presentation choice, bridging a gap would not be.
- **The map is capped at twelve journeys and says so** (D-47). The list is not capped.

### Journey detail (`/path/journeys/{id}`)

The route, the authoritative statistics, and **every interruption listed with its own reason** -
not a count. A gap is the one thing the app cannot make up for; a bare number would meet the letter
of showing it and lose the point.

A journey with no usable fixes is a real state - started indoors, never got a signal. It renders as
an explanation rather than an empty map or an error.

### Where the data comes from, and what that costs

Both screens read the server (D-48), because the gap-aware geometry and the authoritative figures
are computed there. The plain list on Your Path still reads the device's own store, so it works
offline and shows what has not synced yet.

**The consequence is on screen:** a journey still in the outbox has not reached the server, so it
is not in the history yet. The empty-window state says so, because a missing journey the user knows
they recorded is exactly where trust in the recording is lost.

---

## 6. Map tiles

One configured source, `MapTileSource`. The provider is **free OpenStreetMap raster tiles**, by the
user's decision (D-54): no paid provider, now or at release.

The URL is the single-host `https://tile.openstreetmap.org/{z}/{x}/{y}.png`. The `{s}.` subdomain
form was specified and implemented first, and `flutter_map` rejected it: *"Avoid using subdomains
with the OpenStreetMap public tile server. Support may become slow or be removed in future."* The
same tiles come from the same provider either way, so the single host costs nothing; the specified
form is kept in the code and pinned by a test so the change is one line to reverse.

**There is no tile cache, and that is wanted rather than tolerated.** The policy forbids bulk
downloading and prefetch, and the user does not want offline maps. `panBuffer: 1` loads tiles
adjacent to the viewport, which is rendering rather than prefetching, and must stay that way.

**A tile that fails while online is reported, with a code (D-55).** Failures are classified into a
closed taxonomy - `map_tile_network`, `map_tile_timeout`, `map_tile_not_found`,
`map_tile_rate_limited`, `map_tile_forbidden`, `map_tile_server_error`, `map_tile_decode_failed`,
`map_tile_unknown` - because a 429 and a dead socket look identical to a user and need completely
different responses from us. Two of them, `rate_limited` and `forbidden`, are what OSM returns when
its usage policy is being enforced against us, which makes them the early warning for I-10.

A banner appears over the map - not in place of it, since the route and the figures are still
correct when only the backdrop is missing - at **4 failures within 15 seconds**. One failed tile is
a dropped packet while panning, and surfacing it would make a working map feel broken. A retry is
offered only where retrying could work: a 403 or a 404 will not fix itself.

Failures go to a bounded, in-memory log shown on the diagnostics screen. It keeps the time, the
kind, the HTTP status and the **zoom** - and has **no field for the tile's `x` and `y`**, because
those identify a square of the Earth, and a log of failed tiles would otherwise be a log of where
the user was looking.

**Offline, no map is drawn at all.** Not a map that fails - with no cache a tile loader left to fail
produces a grid of grey holes with a route floating on it, which reads as a broken screen rather
than an absent one. `JourneyMap(isOffline: true)` builds no `FlutterMap`, and the panel in its place
says two things deliberately: the map needs a connection, **and** the recorded journeys are safe.
A user looking at a missing map will assume the worse of those unless told.

Offline the app shows **no content at all** - no map, no stale list, no partial figures (D-56).
Every figure on these screens is computed on the server from the full stored set, so a cached list
would be showing numbers that may already be wrong. What continues is *recording*: the service keeps
sampling, the local store keeps writing, and the outbox delivers in the background once a connection
returns.

Offline is detected by branching on `ApiFailureKind.network` or `timeout` from the journey read that
has already happened - the data and the tiles share a network, so no connectivity package is needed
and there is no second source of truth to disagree with. A `server` failure is deliberately not
treated as offline, because a 500 is not a connectivity problem and saying so sends the user looking
in the wrong place.

**Still open (I-10):** the OSM Foundation's policy does not permit an app to rely on
`tile.openstreetmap.org` in production, however free it is. "For now" is the user's own framing and
the right one. The free, OSM-based release routes are **OpenFreeMap** (no key, no stated request
limit, but vector tiles, so it needs a vector renderer) or **self-hosting**. The source stays marked
`isProductionReady: false` and the history screen keeps saying so.

Two obligations are met in the map widget rather than per screen, so neither can be forgotten on one
of them: the ODbL attribution is rendered on every map, and the User-Agent carries the application
id and **nothing identifying the person using the app**.

---

## 7. What is not built, and why

- **Journey replay / playback (I-17).** Classified MVP Optional and deferred, as recommended before
  this phase began. The core Path experience is not yet confirmed on a device, and animating a
  route is worth nothing if the route itself is wrong.
- **No spatial column or index.** A-04 describes a `geography` column; nothing here runs a spatial
  query. It belongs to the phase that does - Globe, in Phase 8.
- **No cursor pagination on the journey list.** Still a clamped `limit`, as recorded in `API.md`.
  The list is short and owner-only; the cursor contract belongs with the feed that needs it.
- **Nothing has been seen on a device.** Every rule above is tested without one, which is what
  makes it testable; what a map looks like in a hand, and whether tiles load over the ngrok hop,
  is part of the outstanding device session (I-24).
