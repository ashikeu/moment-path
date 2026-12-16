# Moment Path — API Conventions

Last updated 2026-12-15 (Phase 8, part 9). Conventions established here apply to every endpoint added
in later phases.

## 1. Versioning

URL-segment versioning: `/api/v{version}/...`, for example `/api/v1/ping`.

- `AssumeDefaultVersionWhenUnspecified` is **off**. A client must state the version it was built
  against, so an unversioned call fails loudly instead of silently binding to whatever the
  server currently considers default.
- `ReportApiVersions` is on, so responses advertise supported versions.
- Health endpoints are deliberately unversioned (`/health/live`, `/health/db`): they describe
  the process, not the product contract.

## 2. Success responses

JSON, camelCase (ASP.NET Core default). Each endpoint has a named contract type in
`MomentPath.Contracts`, never an anonymous object, so the mobile client and the server share one
definition of the payload.

**Enums travel as camelCase names, never as numbers** (`"recording"`, `"permissionRevoked"`).
A device reading a name cannot misinterpret it, whereas `2` silently changes meaning the moment
a value is inserted into an enum — and a phone in the field is the worst place to discover that.

The wire value is declared on the enum member itself, with `[JsonConverter]` on the type and
`[JsonStringEnumMemberName]` on each member, rather than configured globally on the host. That is
not a style preference: a global converter was tried first and changed what the API sends
**without changing the generated OpenAPI document**, which went on describing every enum as an
integer. A published contract that contradicts the traffic is worse than either format on its
own. Declaring the value on the member fixes both at once, because the schema is derived from
the type's own serialisation metadata, and
`OpenApiDocument_DescribesEnumsWithTheValuesActuallySent` asserts that the document lists
exactly the values that are sent.

For the same reason, contract enums are **declared in `MomentPath.Contracts`, separately from
the domain enums they mirror**, and mapped with an exhaustive switch. The names happen to match
today; the switch is what makes a future divergence a compile error instead of a wrong value on
a device.

## 3. Error responses

Every failure returns one shape:

```json
{
  "error": {
    "code": "not_found",
    "message": "The requested resource does not exist.",
    "traceId": "0HNQB2CS2UOS3:00000001",
    "details": null
  }
}
```

- `code` comes from `ErrorCodes` and is part of the public contract: codes may be added, never
  renamed or repurposed. Clients branch on `code`, never on `message`.
- `message` is diagnostic, written for developers. The Flutter client maps `code` and failure
  kind to its own user-facing text and never shows `message` to a user.
- `traceId` correlates with the server log entry and is surfaced in the app's error views and
  diagnostics screen.
- `details` is populated only for `validation_failed`, one entry per offending field.

The envelope covers paths that never reach a controller as well: unmatched routes, wrong
methods, framework-level 401 and 403, rate-limit rejections, and unhandled exceptions. That
uniformity is enforced by `UseStatusCodePages`, `InvalidModelStateResponseFactory`, the rate
limiter's `OnRejected`, and `GlobalExceptionHandler`, with an explicitly configured fallback so
the middleware never drops back to RFC 7807 ProblemDetails and give clients a second shape to
parse.

### Current error codes

`validation_failed` · `malformed_request` · `unsupported_api_version` · `unauthenticated` ·
`session_expired` · `session_revoked` · `forbidden` · `not_found` · `conflict` · `rate_limited` ·
`internal_error` · `dependency_unavailable`

The Moment routes add their own, each because the client's repair differs: `rewarded_ad_required`,
`media_limit_reached`, `outside_moment_radius`, `current_location_unknown`,
`unsupported_media_type`, `media_too_large`, `media_unreadable`, `video_too_long`, and
`place_never_public`.

### Information disclosure

No exception message, type name or stack trace is ever returned, **in any environment**. During
development the API is published through a public ngrok tunnel, so "development only" disclosure
would in practice be internet-facing. This is asserted by a test that throws an exception whose
message contains a password, a server name and a coordinate pair, then verifies none of it
appears in the response body.

## 4. Rate limiting

Two fixed-window limiters, both partitioned by client IP with no queue:

| Policy | Limit | Applies to |
|---|---|---|
| global | 300 / minute | every endpoint |
| `authentication` | 20 / 5 minutes | `/api/v1/auth/*` |

Rejections return `429` with the standard envelope, code `rate_limited`, and a `Retry-After`
header. Health endpoints are exempt, because the diagnostics screen polls them: throttling them
would break the one tool for diagnosing a connectivity problem exactly when it is needed.

Both limits come from the `RateLimits` configuration section rather than being constants. The
right value depends on deployment and on how many users share an egress IP, and the integration
suite needs to drive the limiter deliberately. Hard-coded limits would have meant either a
flaky suite or an untested limiter.

Client IP is resolved from forwarded headers, so the limiter partitions by real device rather
than by the tunnel.

## 5. Reverse proxy and TLS

`UseForwardedHeaders` is enabled for `X-Forwarded-For` and `X-Forwarded-Proto`, with the known
networks and proxies lists cleared, because the tunnel endpoint is not a known address.

**HTTPS redirection is deliberately disabled.** ngrok terminates TLS and forwards plain HTTP to
localhost; a redirect would bounce the device to an `https://localhost` URL that does not exist
on the phone. The clearing of the proxy allow-list and the absence of redirection are both
development accommodations that must be revisited before any real deployment.

## 6. Endpoints implemented so far

| Method | Path | Auth | Purpose |
|---|---|---|---|
| GET | `/api/v1/ping` | none | Reachability, API version, server time for clock-skew detection |
| GET | `/health/live` | none | Liveness. Runs no checks, so it answers while SQL Server is down |
| GET | `/health/db` | none | Readiness, including SQL Server connectivity |
| GET | `/openapi/v1.json` | none, Development only | Generated OpenAPI document, one per API version |
| POST | `/api/v1/auth/google` | none | Exchange a Google ID token for a session; creates the account on first use |
| POST | `/api/v1/auth/refresh` | none | Rotate the refresh token |
| POST | `/api/v1/auth/signout` | none | Revoke a session; always 204 |
| GET | `/api/v1/users/me` | bearer | The profile of the signed-in owner |
| POST | `/api/v1/journeys` | bearer | Start a journey, or adopt the one this device already started. 201 first time, 200 on a repeat |
| POST | `/api/v1/journeys/{clientJourneyId}/points` | bearer | Store a batch of raw fixes and tracking gaps |
| POST | `/api/v1/journeys/{clientJourneyId}/pause` | bearer | Pause recording. No-op if already paused |
| POST | `/api/v1/journeys/{clientJourneyId}/resume` | bearer | Resume recording. No-op if already recording |
| POST | `/api/v1/journeys/{clientJourneyId}/complete` | bearer | Stop a journey, permanently |
| GET | `/api/v1/journeys` | bearer | The owner's journeys, newest first. `?limit=` clamped to 1–100; `?from=`/`?to=` narrow to journeys **overlapping** that window |
| GET | `/api/v1/journeys/{clientJourneyId}` | bearer | One journey with its tracking gaps |
| GET | `/api/v1/journeys/{clientJourneyId}/route` | bearer | The journey as drawable geometry: segments, gaps and authoritative statistics. `?simplifyToleranceMeters=` thins the geometry for drawing only |
| GET | `/api/v1/globe/moments` | bearer | Public Moments whose place falls inside `?south=&north=&west=&east=`, newest capture first, optionally narrowed by `?capturedAfter=&capturedBefore=&media=`. The only endpoints here not scoped to the caller |
| GET | `/api/v1/globe/clusters` | bearer | How many public Moments are in each cell of `?zoom=` over `?south=&north=&west=&east=`, with each cell's centroid. Any box, including the whole world. Takes the same three filter parameters |

**This table is behind.** The Phase 5 Moment routes (`/api/v1/moments` and its children) are
implemented, tested and absent from it; they are described in `PROJECT_PROGRESS.md` and in
`MomentsController`. Globe is listed because it is new, not because the rest is complete.

See `AUTHENTICATION.md` for the session model, rotation and replay handling, and
`LOCATION_TRACKING.md` for how the device produces what these endpoints receive.

### The owner's Moment carries the approximation as well as the truth

`GET /moments`, `GET /moments/{id}`, the capture response and the edit responses all carry
`publicPoint` when the Moment's **place** has published: latitude, longitude, `radiusMeters`, and the
time the place published.

**This is the only response in the product where an approximated coordinate sits beside the exact
one**, and it is defensible for one reason: the recipient is the person both numbers describe. A user
who cannot see what was published cannot judge whether to publish again. The figure is derived from
their own coordinate and shown to strangers, so withholding it protected nobody.

Three things about the field are easy to get wrong when writing a client:

- **It is a property of the place, not the Moment.** Every Moment at one anchor reports the identical
  point (D-72). A client that keyed a marker on it would draw one marker for a place, which is
  correct, and should not be surprised when forty Moments share a coordinate.
- **It is present when the Moment is no longer public.** A place publishes once and never
  un-publishes (D-73), so a Moment made private again still reports the point standing behind it.
  Gating a disclosure on current visibility would hide the case an owner most wants to know about.
  "Is public" and "has published" are different questions.
- **`radiusMeters` is stated so a client need not remember it.** A circle of that radius around the
  published point always contains the real coordinate. Drawing it to scale, in metres on the ground,
  is what tells a user that a marker is not a position.

No other account ever receives this shape, and the public contracts still carry no field an exact
coordinate could be put in (D-74).

### A place can refuse to be published at all, and says so on every Moment at it

`placeNeverPublic` rides on the same responses as `publicPoint`, and is a fact about the **place**
for the same reason: a client addresses a place through the Moments it holds, because an anchor's
own identifier is server-generated and never leaves the server (D-84, option B).

It is a sibling of `publicPoint` rather than a field inside it, because it matters most when there
is no point - a place marked before it ever published has one and not the other.

**`PUT /moments/{id}/place/never-public`** sets or withdraws it, with a body of
`{"neverPublic": true|false}`. The field is required: the two directions of a privacy switch must
not share a default, so a body that omits it is a 400 rather than a withdrawal. Three things a
client has to expect:

- **The Moment it returns may carry a visibility nobody asked to change.** Marking a place makes
  every Moment at it `onlyMe`, which is the half of the operation a user can see - a flag governing
  only future publishes would leave a published place exactly where it was on Globe. The response is
  the row after that cascade, and a client that kept the row it sent would disagree with the server
  until its next refresh.
- **It never withdraws a published point.** A place publishes once and never un-publishes (D-73).
  Globe stops drawing the place because nothing public stands at it, and `publicPoint` keeps
  reporting the coordinate that was published. Withdrawing the mark later re-uses that same point
  rather than computing a second one, which is what makes the switch safe to toggle.
- **Withdrawing publishes nothing.** It removes a refusal. Nothing the marking made private is put
  back, because restoring previous visibilities would mean storing a record of what a user used to
  share.

While the mark stands, both publish doors refuse with `403 place_never_public`: `PUT
/moments/{id}/visibility` to `public`, and a capture sent as `public`. The capture form also accepts
`placeNeverPublic`, so a first capture can mark the place it creates - there is no row to address
the route with until then, which is the argument the control rests on. Sending that field *and*
`visibility=public` on one capture is a 400: the contradiction is refused rather than resolved,
because resolving it either way would decide something the user did not.

#### `GET /moments` is also the device's backfill, which constrains how a client may read it

A published point is the server's to compute and cannot be derived on a phone (D-73), so a client
only ever learns one by being told. Since 2026-12-15 the app asks for the newest hundred on its first
frame and on a pull, and writes what comes back onto the rows it already holds (D-80). Two properties
of this endpoint are what make that safe, and a client that forgets either will lose a user's data or
misreport their account:

- **The answer is capped, so absence is not deletion.** `limit` defaults to 30 and is capped at 100.
  A Moment missing from the answer is overwhelmingly older than the last one in it. A client that
  reconciled by deleting what the server did not name would delete every Moment past the hundredth
  for every user who has that many. Nothing in this contract distinguishes "deleted" from "beyond the
  page", and until something does, a client must not infer the first (I-42).
- **The list carries `publicPoint` exactly as the detail read does.** It is loaded by both queries on
  purpose - a reader that forgot would report "never published" for a published place, which is the
  most misleading answer available - and an integration test compares the capture response, the
  detail read and the list entry so it stays that way.

A reversed window still returns an empty list here rather than a refusal, unlike Globe's; the two
differ because an empty answer about your own Moments tells you something you can check, while an
empty answer about a public map is a claim about everybody else.

### Globe is two queries, and the limits are what divide them

`GET /globe/moments` names every Moment it found; `GET /globe/clusters` counts them per cell. The
pair exists because the two questions cannot be bounded the same way, and the difference shows up in
the contract.

- **`/globe/moments` refuses a box wider than ten degrees on either axis**, and within an allowed box
  returns at most a hundred Moments with `truncated` saying whether there were more. "How many
  public Moments are in this box?" is only answerable by looking, so the brake is on the answer and
  the response has to admit when it was cut. A map drawing forty Moments where there are forty
  thousand lies about how busy a place is; `truncated` is what lets a client avoid drawing that.
- **`/globe/clusters` accepts any rectangle on Earth and refuses a lattice of more than 1,024
  cells** at the zoom asked for. How many cells a box touches is arithmetic on the request, so the
  brake is on the question - and **the response therefore has no `truncated` flag at all**. Every
  cell with anything in it is returned, every cell with nothing in it is absent, and a client never
  has to wonder whether the counts it is drawing are all of them. The refusal names how many cells
  were asked for, because that is the one figure a client cannot work out without reimplementing the
  lattice.

The two ranges overlap by construction: every box either endpoint refuses, the other can answer, and
the widest box `/globe/moments` accepts still clusters at zoom 9, where a cell is about 39 km. There
is no view a client can want that neither serves.

`zoom` runs from 0, where the world is four cells, to 17, where a cell is about 152 m. The upper end
is derived from the published coordinate's own precision rather than chosen: a finer cell cannot
group anything, because every published point is rounded to about 111 m, so a request below it is
refused with advice to ask for the Moments instead. The whole world fits the cell cap up to zoom 4.

Every coordinate either endpoint returns is the **place's published approximation**, within about a
kilometre of the real capture, and every Moment at one place carries the same pair (A-02, D-72). A
cluster's `latitude` and `longitude` are the mean of the published points in its cell, weighted by
how many Moments sit on each - not the cell's centre, and **not a location**: a cluster of two places
renders where neither of them is. Each cluster carries its cell's bounds for that reason, and its
cell indices, which are a key that stays the same between requests at one zoom.

Neither endpoint's response has any field for an exact coordinate, for an accuracy or mocked flag,
for an author, or for a route to the media. See D-74 and D-75 for why each absence is load-bearing.

### Both Globe endpoints take the same three filters, and that is a requirement

`capturedAfter`, `capturedBefore` and `media` narrow what is in the box (G-01, D-79). All three are
optional; **both window edges are inclusive**, as the box is on all four sides, so a Moment captured
exactly on a boundary appears in both adjacent windows rather than falling between them. `media` is
one of `any`, `withMedia`, `photos`, `videos` or `textOnly`, bound by name and case-insensitively;
anything else is a 400 from the model binder with the usual envelope. A window whose end is before its
start is refused rather than answered with an empty list - on this surface an empty answer is a claim
about everybody else, so answering a question nobody asked with a confident nothing is the failure the
`truncated` flag exists to avoid, wearing different clothes.

**A client must send the same filter to both endpoints for one view.** The counts are counts of
exactly the Moments the other endpoint would name for the same filter, and the whole counts-first
protocol below rests on that: filter one and not the other and you decide whether an answer will be
complete from a number that counts something else. The server applies one predicate to both queries,
so the only way to break the pairing is from the client.

**A filter does not raise either limit.** A box too wide for `/globe/moments` is refused however
narrow the window, and a lattice over the cell cap is refused likewise. A refusal is about the shape
of the question and never about what the answer would have been - a limit that gave way to a narrow
enough filter would let a client measure how busy a box is by probing for the filter that is
accepted. A filtered view also truncates on the same hundred, and reports it the same way.

**Timestamps: send UTC with a `Z`.** The round-trip form of an offset time ends in `+00:00`, and a
bare `+` in a query string decodes to a space, so the value arrives unparseable and the request is a
400 that looks like a correct request being refused. Escape the `+` or, better, send `Z`.

No filter here touches a coordinate, and none may. A rectangle is a question about a position and is
tested against the published point for that reason (D-74); capture time and media kind are not
positions, which is why they need no equivalent protection - see D-79 for the full argument, including
why filtering is safe only because the published point is keyed on the place (D-72).

**How a client is expected to use the pair** (D-76, as the Flutter app does since 2026-12-14): ask
`/globe/clusters` first, always, and ask `/globe/moments` only when the cluster totals say the answer
will be complete *and* the box is inside the ten-degree span. Choosing by zoom instead fails on
density - a city block can hold four hundred public Moments and a county none - so a zoom rule asks
for Moments and is handed a hundred with `truncated: true`, which has to be handled anyway. Honour
`truncated` regardless, as a net under your own copy of the limits. And note that a client that draws
clusters needs the same cell arithmetic this server uses: the two implementations were compared over
404 rectangles when the Flutter one was written, and that comparison is worth repeating if the
lattice ever changes.

### The route response is segments, not a point list

`GET /journeys/{id}/route` returns one list of points **per segment**, where a segment is a stretch
that may be drawn as one unbroken line. This is deliberate contract design rather than a
convenience: a gap must never be bridged (P-08), and handing a client a single point list plus a
separate list of gaps would make correct rendering depend on the client breaking it in the right
places. The server has already decided where the breaks are, and the shape of the response is what
stops a client undoing that. A client draws one line per segment and never joins two.

Two further properties of this endpoint are part of the contract:

- **`simplifyToleranceMeters` cannot change a figure.** Every value in `statistics` is computed
  from the full recorded set before any thinning happens, and the first and last fix of each
  segment always survive. A tolerance below one metre is treated as no request, and the applied
  value is echoed back so a client never has to guess which happened.
- **`statistics.distanceMeters` supersedes the summary's `distanceMeters`.** The summary figure is
  a running total that accumulates as batches arrive and also adds the straight line across a gap;
  the route figure is recomputed with the gaps known and is normally the smaller of the two. See
  D-46 and `JOURNEY_VISUALISATION.md` section 3.

Date filtering on the list endpoint matches on **overlap**, so a journey that crossed midnight is
found by a request for either day. A window given the wrong way round returns an empty list rather
than being silently swapped: answering a different question than the one asked is worse than
answering nothing.

### Journeys are addressed by the device's identifier, not the server's

Every journey route takes the **device-generated** `clientJourneyId`. That is what lets recording
start with no network at all: the device owns the identifier from the first fix, and the server
adopts it when the queue drains. There is no endpoint that accepts a user identifier, so no
parameter exists through which one account could reach another's journeys.

A journey belonging to another account returns **404, not 403**. Reporting the difference would
make the endpoint a way to discover that a given identifier is in use.

### Every journey operation is idempotent

This is the central constraint, not a refinement. The device records offline and queues the
result; the queue retries; a retry cannot tell a lost request from a lost response.

| Operation | What a repeat does |
|---|---|
| start | Returns the existing journey with `200`, keeping its original start time and profile |
| append | Reports the points as `pointsDuplicate`. A duplicate is a success, not a warning |
| pause / resume | Nothing, and returns the journey |
| complete | Keeps the **first** end time. A retry must not rewrite when the user stopped |

Idempotency is enforced by unique indexes on `(UserId, ClientJourneyId)`,
`(UserId, ClientPointId)` and `(UserId, ClientGapId)` — by the database, not by a prior read that
two concurrent sync runs would race. A collision that was not visible when the batch was read is
returned as `409 conflict`, which the client treats as retryable for batches only.

### Partial acceptance of a batch

An append can succeed while refusing individual points. Each refusal is returned by device
identifier in `pointsRejected`, so the device can record and surface it rather than retrying
forever or discarding recorded data silently.

A point is refused when it was recorded before the journey started, or more than 15 minutes
after it was stopped. **Late points inside that window are accepted**, because the outbox is not
ordered by success: a batch that failed can legitimately arrive after the stop that succeeded.

Batch limits are part of the contract: 200 points and 50 gaps per request. Exceeding either is
`400 validation_failed`.

### What journey responses do not contain

No coordinates. A journey summary carries counts, times, a state and an approximate distance —
nothing a leak could expose. An integration test asserts that the latitude and longitude of a
stored fix appear nowhere in the journey list or detail payloads, so a future convenience field
cannot quietly add one.

`distanceMeters` is explicitly approximate: it accumulates from fixes that arrived in time
order, so a journey still synchronising reports less than its final length. It is labelled
rather than hidden, because showing a settling number as final would be the dishonest option.

Health payloads carry structured per-check results so the in-app diagnostics screen can show
which dependency failed. They deliberately **discard** the health checks' own descriptions and
exception text, which routinely contain the server name, instance and credential mode — asserted
by a test that scans the response for connection-string fragments.

## 7. Conventions for later phases

- Cursor-based pagination for feeds and lists, not offset. The journey list is deliberately a
  clamped `limit` and not a cursor: it is a short, owner-only list in this phase, and the
  cursor contract belongs with the feed that actually needs it.
- Idempotency keys on every create that a mobile client may retry; the key is generated on the
  device and stored in the outbox so a retry cannot duplicate server state.
- Separate response contracts per audience (`Owner…`, `Mate…`, `Public…`), so exact coordinates
  are not a member of any publicly reachable type. See `ARCHITECTURE.md` section 2.2.
