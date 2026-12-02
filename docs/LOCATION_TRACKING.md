# Moment Path — Location Tracking

Written during Phase 3, because there is now real implementation to describe. Everything below
is what the code does, not what it is intended to do. Where something has not been verified on a
device, this document says so rather than implying otherwise.

Last updated 2026-11-27.

---

## 1. The promises this feature has to keep

These come from the approved product rules, and every design choice further down traces back to
one of them:

| Promise | How it is kept |
|---|---|
| Tracking begins only on explicit user activation | A journey exists only because `TrackingRecorder.start` was called from the Start button. There is no code path that creates one otherwise, and `autoRunOnBoot` is deliberately off |
| History is never reconstructed or fabricated | No interpolation, no smoothing, no bridging. The recorder has no method capable of inventing a point |
| Background tracking is best-effort | Said out loud on the screen. The status is `interrupted`, not `recording`, when nothing is arriving, and a readiness checklist reports every condition that decides whether a long recording survives — including the three that no app can control. See section 8 |
| Explicit start, pause, resume, stop | Four operations, each idempotent, each queued |
| Offline-first with queue, retry and de-duplication | Recording never touches the network. Everything goes through the shared Phase 1 outbox, keyed on device-generated identifiers |
| Raw GPS data preserved alongside derived routes | `RawLocationPoints` on the server and `location_fixes` on the device are append-only. Excluded fixes are stored with their original coordinates and the reason |
| Tracking gaps are shown as gaps, never bridged | A gap is a row, not an inference. `TrackingGaps` server-side, `tracking_gaps` on the device, and both are synchronised |

---

## 2. Packages, and what was given up

`geolocator` 14.1.2 for fixes, `flutter_foreground_task` 11.0.3 for the Android `location`
foreground service. No paid licence. This is decision D-29, and the reasoning in short:

- **Per-fix accuracy is equivalent to the paid alternative.** `geolocator` calls
  `FusedLocationProviderClient`, which is the same platform API. Accuracy on Android is set by
  the OS provider, the requested priority and the distance and interval filters — not by the
  Dart wrapper.
- **What is given up is continuity, not accuracy.** The paid package bundles motion and stop
  detection, aggressive reboot restart, mitigations for manufacturer battery killers, and its
  own persistence and HTTP queue. The last of those the approved architecture already supplies.
- **The residual risk is accepted and must never be hidden from users.** Tracking continuity on
  aggressive OEM builds will be worse. Nothing in this product may describe recording as
  continuous.

### Android manifest requirements

Taken from developer.android.com rather than secondary sources (D-30):

```
ACCESS_COARSE_LOCATION, ACCESS_FINE_LOCATION
ACCESS_BACKGROUND_LOCATION       required to create a location foreground service from the background
FOREGROUND_SERVICE, FOREGROUND_SERVICE_LOCATION
RECEIVE_BOOT_COMPLETED, WAKE_LOCK
POST_NOTIFICATIONS
```

with the service declared as `android:foregroundServiceType="location"`.

On Android 11 and higher the system dialog does not offer "Allow all the time" at all. The
all-the-time grant is reachable only from app settings, which is why the permission flow is two
steps and why the screen says so instead of showing a dialog that cannot produce the answer.

---

## 3. The three-tier model, as built

The approved architecture (A-03) defines three tiers. Phase 3 built the bottom one and the gap
records; Phase 4 added the derived tier as a computation rather than a table (D-42). See
`JOURNEY_VISUALISATION.md` for how it is built and what its figures claim.

```
raw fixes            append-only, exact, owner-only, original timestamps preserved
  │                  device: location_fixes      server: RawLocationPoints
  │  quality pipeline — judges, never alters
  ▼
exclusion reasons    stored beside each fix, so a wrong-looking route can be explained
  │
  ▼
derived geometry     built in Phase 4 as `JourneyRoute`, computed on every read.
                     Segments break at recorded gaps and are never bridged
```

**Gaps sit outside this stack**, as first-class rows, because an absent row cannot be told apart
from a row that has not synchronised yet.

### Why the raw tier stores coordinates as `float` and not `decimal(9,6)`

A-04 calls for `decimal(9,6)` coordinate columns, and that still holds for the derived and
public tiers where coordinates are filtered and compared. It is deliberately not applied to
`RawLocationPoints`: `decimal(9,6)` would silently round every fix on the way in. The rounding
is below GPS accuracy and therefore invisible, which is exactly what makes it the wrong default
for the one table the architecture declares immutable.

### Why the device stores timestamps as text and not as unix integers

Drift's default stores a datetime as `millisecondsSinceEpoch ~/ 1000` and returns a **local**
value. Both halves of that are unacceptable here:

- Sub-second precision is discarded. Fixes seven seconds apart on the accuracy-first profile are
  the finest data this app collects.
- The UTC flag is lost on read. This is an app about travelling between places; a device whose
  time zone changes mid-journey would read back its own earlier fixes against a different
  offset.

`storeDateTimeAsText: true` keeps the instant, the precision and the offset. The cost is a
migration of the Phase 1 outbox columns, which is written and tested
(`test/data/local/schema_migration_test.dart`) against a real schema-1 database file.

---

## 4. The quality pipeline

`LocationFilter` is pure: no clock, no database, no plugin. It decides whether a fix counts
towards route geometry and never discards anything — the fix is stored either way, with the
decision beside it.

The checks run in this order, and the order matters:

| Check | Why it is where it is |
|---|---|
| Invalid coordinate | A fix with impossible coordinates must not be measured against anything |
| Mock location | Kept and synchronised, never counted. A journey built from a mock provider has to stay identifiable |
| Out-of-order timestamp | A fix that arrived out of order has no meaningful speed |
| Accuracy worse than the profile allows | Per profile, not a fixed number: 60 m is usable when sampling every 75 m and useless when asking for 10 m |
| Implausible speed | Over 60 m/s (216 km/h) **and** further apart than the two accuracy radii combined. The uncertainty allowance stops two fixes each uncertain by 70 m being called a teleport |

### The three profiles

User-selectable, because they are the real control surface over accuracy and battery.

| Profile | Priority | Distance filter | Interval | Accuracy ceiling |
|---|---|---|---|---|
| Battery first | medium | 75 m | 60 s | 150 m |
| Balanced (default) | high | 25 m | 20 s | 75 m |
| Accuracy first | best | 10 m | 7 s | 40 m |

The distance filter is the main battery lever: the OS suppresses updates below it, so a
stationary device costs almost nothing regardless of the interval. The profile a journey was
recorded with is stored on the journey, so a sparse route can be explained by its settings
rather than looking like lost data. Changing the profile does not alter a journey in progress.

---

## 5. Gaps

| Reason | When it is recorded |
|---|---|
| `userPaused` | The user paused. A deliberate gap, not a fault |
| `permissionRevoked` | Permission withdrawn or downgraded while recording |
| `locationServicesDisabled` | Device location switched off |
| `serviceStopped` | The foreground service stopped without the user asking |
| `appRestarted` | Recording was on, the process restarted, and the time between has no fixes |
| `noFixAvailable` | Nothing arrived for longer than the profile allows, with no other explanation |

Rules that are enforced rather than assumed:

- **At most one gap is open per journey.** Two overlapping gaps would be reported to the user as
  two interruptions when one thing happened.
- **A gap closes when a fix arrives**, at the fix's own recorded time.
- **A reason is only ever narrowed.** An `unknown` gap can later be attributed to a revoked
  permission; a known reason is never overwritten, because that would quietly rewrite what the
  user was already told.
- **The no-fix threshold is six profile intervals, floored at three minutes.** Short enough to
  notice a real interruption, long enough that walking through a building is not reported as
  one.
- **Nothing arriving is detected by elapsed time, not by a fix.** That is the whole point: a
  fix-driven check cannot notice the absence of fixes.

---

## 6. Why the recorder has no timers

`TrackingRecorder` owns every rule about what is stored, what counts, when a gap opens and when
a batch is queued — and contains no `Timer`. Time arrives through `tick()`, called by the host:

- in production, the foreground service's repeating event (every 30 seconds);
- while the app is open, the controller's heartbeat (every 20 seconds, and **only while a
  journey is open**);
- in tests, directly, with a controlled clock.

This is what makes gap detection and batching testable at all. A rule that only fires after
three real minutes is a rule nobody verifies.

---

## 7. Synchronisation

### Batching

A batch is formed when 25 fixes have accumulated or when a minute has passed, whichever comes
first, and always on pause and on stop. The payload is built **once**, at enqueue time, and that
payload is what gets retried. Rebuilding it at send time would quietly include fixes recorded
after the batch was formed, and two different bodies under one idempotency key is the one thing
idempotency cannot survive.

Points and gaps travel in the same request because they describe the same stretch of time.
Sending them separately would allow a journey to hold points for a period the device had already
reported as having none.

### The outbox worker

Two rules, both about failure:

1. **Strict order, halting on a retryable failure.** Operations on one journey are causally
   ordered. Sending a later operation after an earlier one failed would tell the server that a
   journey stopped before it heard that it started.
2. **Step over a terminal failure.** An entry that has been given up on will never succeed, so
   halting on it would freeze the queue forever.

Rule 2 is why the server allows a bounded window for points that arrive after a journey was
stopped: 15 minutes past the end time (`Journey.LatePointGrace`). Without it, a skipped batch
would strand real recorded data in a dead queue entry.

Retryability is decided per handler, because it depends on what the operation means:

| Failure | Retryable | Why |
|---|---|---|
| network, timeout, 5xx, 429 | yes | Properties of the connection or the server's health |
| no base URL configured | yes | The developer settings screen can fix it |
| 401 unauthenticated | yes | Signing in again makes it work. Discarding a journey because a token expired would be the worst possible response |
| 409 on a batch of points | yes | Two writes raced on the idempotency index; the retry counts the rows as duplicates |
| 409 on pause or resume | no | The journey is already stopped, which no retry can undo |
| 400, 403, 404, unrecognised response | no | Properties of the request |

The queue is only drained while there is a session. Running it signed out would spend the retry
budget on requests that cannot succeed, and an entry that exhausts its attempts is reported as a
permanent failure.

### Idempotency keys

| Operation | Key |
|---|---|
| start | `journey_start:<journeyId>` |
| batch | `journey_points:<journeyId>:<batchId>` |
| pause / resume | `journey_pause:<journeyId>:<microseconds>` |
| complete | `journey_complete:<journeyId>` |

Device-generated identifiers are `[A-Za-z0-9_-]{1,64}`: enough for a GUID in any format, and
nothing that needs escaping in a URL. They are generated by `Identifiers.generate`, written in
the project rather than taken from a package, because the output has to match the character set
the API accepts.

### What the server refuses

An append can succeed while refusing individual points — recorded before the journey started, or
more than the grace period after it was stopped. Those are returned by device identifier,
recorded against the local fix as `server_rejection_reason`, and surfaced as a count. The fix
stays on the device, so nothing is lost; the difference between "on the server" and "only here"
is something the user can be told.

---

## 8. Two isolates, one database

The foreground service runs its Dart code in a **separate isolate** with no access to the app's
providers, so `TrackingTaskHandler` builds its own database connection, data access and
recorder. Both isolates read and write the same journey rows, which is safe by construction:

- the journey identifier is the primary key;
- a fix is inserted once by identifier, checked inside a transaction;
- counters are updated inside transactions.

The service isolate **records and queues; it does not send**. Delivery needs the session tokens
and the HTTP stack, and the outbox is durable, so the queue is drained by the app when it is next
alive rather than duplicating the whole network layer in a second isolate.

### How hard this tries to survive

The product requirement, set by the user, is that recording is interrupted only by the user:
either by stopping it or by switching location off. Android cannot guarantee that, and no app
can. What the app does is everything the platform permits, and then says plainly what is left.

| Setting | Effect |
|---|---|
| `autoRunOnBoot: true` | the service restarts after a device reboot |
| `autoRunOnMyPackageReplaced: true` | and after the app is updated |
| `stopWithTask: false` | recording continues when the app is swiped away |
| `allowAutoRestart: true` | the service asks to be restarted if the system kills it |
| `allowWakeLock: true` | sampling continues while the device dozes |
| battery-optimisation exemption | requested from the user; without it the system may stop the service in deep Doze |
| notification permission | requested before a journey starts, because the notification is the user's only proof that recording is on |

**Resuming after a reboot does not mean recording without consent**, which is what an earlier
version of this design worried about (D-31, reversed by D-40). Two independent checks have to
agree before a restarted service records anything:

1. the package's reboot receiver refuses to restart a service that was stopped through
   `stopService`, so pressing Stop means a reboot resumes nothing;
2. `TrackingTaskHandler.onStart` reads the database and stops the service immediately if no
   journey is open.

**And the hole is never filled in.** The time the device was off is written as an
`appRestarted` gap, and the notification says "Recording resumed" rather than implying the
journey was continuous. A journey may resume; it does not acquire a position it never had.

### What still stops recording, and cannot be fixed in code

Stated here because the user interface states it too, in these words:

- **A force stop from Android settings.** The system then withholds `BOOT_COMPLETED` from the
  app until it is launched manually. There is no API that changes this (R-15).
- **Manufacturer autostart managers.** Xiaomi, Oppo, Vivo, Huawei and some Samsung builds
  require autostart to be enabled in their own settings and expose no interface for asking
  (I-26).
- **The device being switched off.** Nothing can be observed while it is off, so that stretch is
  a gap because that is what it is.
- **Location switched off, or permission withdrawn.** The journey stays open and the time is
  recorded as a gap with its real reason, so recording resumes by itself when location returns.

`LocationSource` remains an interface, and not only for test convenience: it confines the
question of how fixes are obtained inside the service isolate to a single implementation. The
user has stated that `geolocator` registers there; if that ever proves unreliable, the
replacement is `fl_location` — written by the author of `flutter_foreground_task` for exactly
that isolate — rather than a rewrite of the pipeline.

---

## 9. What the user sees, and why

Four things are visible on Your Path that an app of this kind usually hides:

1. **A readiness checklist for background recording**: all-the-time location, the
   battery-optimisation exemption, and the notification permission, each with the action that
   fixes it. It states the remaining limits even when all three are satisfied, because a row of
   green ticks with no caveat would be the overclaim the product rules forbid.
2. **Whether the background service is actually running.** If it did not start, recording still
   works while the app is open and stops being reliable when it is not. The user is told which
   of those they have.
3. **Whether a gap is open right now**, and its reason in plain words. A revoked permission is
   something they can fix; the system stopping the service is not.
4. **How much of what was recorded has reached the server**, including fixes still only on the
   device and fixes the server refused.

Other deliberate choices:

- Distance is labelled **approximate**, because it is: it accumulates from fixes that arrived in
  order, so a journey still synchronising reports less than its final length.
- Distance under a kilometre is shown in whole metres. A decimal place would be invented
  precision.
- Excluded fixes are shown as "points set aside — kept, not counted", not hidden.
- Stopping asks for confirmation, because a stopped journey never reopens.
- The tracking notification is low importance with no sound. Android requires it to exist, and
  it is the user's proof that recording is on, not an alert.

---

## 10. Not verified

Honest status, as of the end of Phase 3:

| Item | Status |
|---|---|
| Quality pipeline, gap rules, batching, local store, outbox ordering, retryability, UI states | **Verified by tests** — 208 Flutter tests, 260 backend tests, all passing |
| The reboot guard: a service started with no open journey stops instead of recording | **Verified by tests** — `background_survival_test.dart` |
| A journey open across a restart resumes into the same journey, with the lost time as a gap | **Verified by tests** against the real local database |
| The readiness checklist, and that it states its limits | **Verified by widget tests** |
| Journey endpoints end to end against real SQL Server | **Verified** by integration tests, including the idempotency indexes |
| Schema 1 → 2 migration | **Verified** against a real schema-1 database file |
| `geolocator` inside the foreground-service isolate (R-12) | **Answered by the user**, not by execution. The device run confirms it in passing |
| Recording surviving the app being swiped away | **Not verified.** Needs a device, and is OEM-dependent (I-24) |
| Reboot actually restarting the service (R-13) | **Not verified**, and now relied upon by requirement. Permitted by omission in the Android documentation rather than by statement, and the refusal path is handled (I-24) |
| Whether the battery-optimisation dialog is offered on this device | **Not verified.** Several builds offer it once only, which is why there is a fallback to the settings screen |
| Battery cost of each profile | **Not measured** |

These are listed in `OPEN_ISSUES_AND_REQUIREMENTS.md` and must be settled before any claim is
made to a user about background recording.
