# Moment Path — Project Progress

Only work that has actually been executed and verified is recorded here.
Last updated 2026-12-16 (Phase 8, part 16).

---

## Phase 0 — Requirements, Architecture and Project Inspection

**Status: complete** as of 2026-11-25. All Phase 0 decisions are resolved; Phase 1 is
approved to begin.

### Completed and verified

| Item | Evidence |
|---|---|
| Workspace inspected | `D:\bikash project` was empty; no prior work existed to preserve |
| Toolchain verified by execution | `flutter doctor -v` reported "No issues found"; Flutter 3.47.9 / Dart 3.13.7; .NET SDK 10.0.404; SQL Server 2022 Standard 16.0.1000.6; ngrok 3.39.11; adb 1.0.41; JDK 17.0.12 |
| SQL Server reachable | `sqlcmd -S localhost -E` returned version and edition; `IsIntegratedSecurityOnly = 1` |
| Flutter project scaffolded | `mobile/` — Dart package `moment_path`, org `com.momentpath`, platforms android and ios, 75 files |
| Flutter project verified | `flutter analyze` reported "No issues found!"; `flutter test` passed 1 of 1 |
| Android configuration inspected | compileSdk 36, minSdk 24, targetSdk 36, AGP 9.1.0, Kotlin 2.4.0, Gradle 9.3.1, JVM target 17; the release build currently signs with the **debug** key |
| Backend solution scaffolded | `backend/MomentPath.slnx` — 5 source projects and 3 test projects; references wired Domain to Application to Infrastructure to Api, with Contracts shared |
| Backend verified | `dotnet build MomentPath.slnx` reported **Build succeeded, 0 Warning(s), 0 Error(s)** |
| Git initialised | Local repository at the workspace root with a secret-excluding `.gitignore` |
| Documentation established | `PROJECT_OVERVIEW.md`, `ARCHITECTURE.md`, `PROJECT_DECISION_LOG.md`, `OPEN_ISSUES_AND_REQUIREMENTS.md`, `REQUIREMENTS_TRACEABILITY.md`, and this file |

### Notes on the scaffold

- The solution file is `MomentPath.slnx`, the newer XML solution format emitted by the
  .NET 10 CLI. Visual Studio 2026 (installed: Community 18.11) and the `dotnet` CLI both
  handle it; older tooling may not.
- The empty `Class1.cs` files produced by the class-library templates were removed.
- No product code, no packages beyond template defaults, and no database objects have been
  created. Neither project implements a feature yet.

### Decisions resolved on 2026-11-25 (second review round)

| Decision | Outcome |
|---|---|
| D-02 target framework | **`net10.0`**. The user initially selected `net8.0`; the assistant objected with end-of-support evidence (.NET 8 support ended 10 November 2026), and the user moved to .NET 10 LTS. No retargeting needed. |
| D-03 solution shape | Approved as scaffolded (user delegated the choice). |
| D-05 database auth | Approved — `Integrated Security=true` for development. |
| D-06 release-APK config | Approved — `--dart-define` plus a runtime developer override for the ngrok URL. |
| D-08 applicationId | **`com.softechlimited.moment_path_app`** — implemented and frozen. |
| D-09 Google OAuth | Web client ID supplied and recorded for use as `serverClientId` and backend audience. |
| A-01 … A-06 | All six architectural positions approved as a set. |

### applicationId change — implemented and verified

- Android `namespace` and `applicationId` set to `com.softechlimited.moment_path_app`.
- Kotlin package directory moved to
  `app/src/main/kotlin/com/softechlimited/moment_path_app/`; the old `com/momentpath`
  tree was deleted; no stale references remain anywhere under `android/`.
- **Verified by building a real release APK and inspecting the artifact**, not by reading
  the source:

| Check | Actual result |
|---|---|
| `flutter build apk --release` | **succeeded** in 152.3s — `app-release.apk`, 42.1 MB |
| `aapt2 dump badging` | `package: name='com.softechlimited.moment_path_app' versionCode='1' versionName='1.0.0'` |
| SDK levels in the artifact | `minSdkVersion 24`, `targetSdkVersion 36`, compiled against Android 16 / API 36 |
| `apksigner verify --print-certs` | signer DN `C=US, O=Android, CN=Android Debug` — **confirms risk R-03**: the release build is still signed with the debug key |
| Debug keystore SHA-1 (needed for the Android OAuth client) | `53:4A:BC:03:AC:FA:CE:F9:89:EB:60:82:67:73:8B:8A:E8:46:A7:B1` |

Note on size: 42.1 MB is a universal APK containing every ABI. Per-ABI splits or an app
bundle will reduce the installed size substantially; that is a Phase 14 release concern,
not a problem now.

### Not yet done in Phase 0

- Feature-specific documents (`DATABASE.md`, `API.md`, `LOCATION_TRACKING.md`,
  `OFFLINE_SYNC.md`, `PRIVACY_AND_SECURITY.md`, `TESTING.md`, `DEPLOYMENT.md`, `COSTS.md`,
  `LIMITATIONS.md`) are deliberately deferred to their phases so that they do not contain
  speculation presented as fact.

---

## Phase 1 — Foundation

**Status: complete except for one item blocked on a user decision** (release signing, see
below). Completed 2026-11-25.

### Backend delivered

| Item | Detail |
|---|---|
| Target framework | `net10.0` across all 8 projects |
| Packages | Pinned to exact versions, no floating ranges: EF Core 10.0.15, Serilog.AspNetCore 11.0.0, Asp.Versioning 10.2.1 / OpenApi 10.2.3, Mvc.Testing 10.0.15 |
| Domain | `User`, `ExternalIdentity`, `UserSession` with enforced invariants; `DomainException` |
| Persistence | `MomentPathDbContext`, three entity configurations, initial migration applied to SQL Server |
| Logging | Serilog to console and rolling file, with `SensitiveDataRedactor` masking coordinates, tokens, secrets and personal data; request logging never enriches headers; health polling logged at Debug so it does not bury real entries |
| Errors | `ApiError` envelope with stable `ErrorCodes`, `GlobalExceptionHandler`, explicit fallback handler, `UseStatusCodePages`, validation mapped into the same shape |
| API | URL-segment versioning with no implicit default, `/api/v1/ping`, `/health/live`, `/health/db`, versioned OpenAPI document |
| Hardening | Global rate limiter (300/min per IP, health exempt), forwarded-headers handling for the tunnel, HTTPS redirection deliberately off |
| Build | `dotnet build` — **0 warnings, 0 errors**, including four analyzer warnings found and fixed rather than suppressed |

### Flutter delivered

| Item | Detail |
|---|---|
| Packages | flutter_riverpod 3.5, go_router 18.1, dio 5.11, drift 2.35 + drift_flutter 0.3 |
| Structure | `app/`, `core/`, `design_system/`, `data/`, `features/` as per `ARCHITECTURE.md` |
| Design system | Spacing, radii, motion, size and colour tokens; light and dark themes from one seed; text scaling clamped to 0.8–1.6 |
| Shared UX states | Loading, empty, error with trace id, offline, permission-denied, and an inline sync banner — all seven states the specification requires, implemented once |
| Navigation | `StatefulShellRoute.indexedStack` with five branches, each with its own navigator and restoration scope; settings layered above the shell |
| Local store | Drift schema v1: `app_settings` and the shared `outbox_entries` queue with backoff, single-claim, terminal retention and crash recovery |
| Networking | Dio with base-URL, failure-mapping and diagnostics interceptors; `ApiFailure` model that distinguishes "the API refused this" from "something that is not the API answered" |
| Configuration | `--dart-define` base URL plus a runtime override screen, so a new ngrok URL needs no rebuild (D-06) |
| Diagnostics | In-app screen showing configuration, API and database health, server clock skew, outbox depth and the last 50 API calls |
| Analyze | **No issues found** |

### Tests executed — actual results

```
dotnet test MomentPath.slnx  → Domain.UnitTests        34 passed
                               Application.UnitTests   59 passed
                               Api.IntegrationTests    10 passed
                               Failed: 0, Total: 103
flutter test                 → All tests passed! (52)
flutter analyze              → No issues found!
```

Integration tests run against the real SQL Server instance; nothing is stubbed.

### Two defects found by the tests and fixed

1. `StatefulShellRoute` lacked its own `restorationScopeId` while its branches declared theirs.
   go_router asserts on that combination, so the whole app failed to build. The first navigation
   test caught it.
2. `UseExceptionHandler()` requires an explicitly configured fallback; without one the host
   threw during start-up. The integration tests surfaced it immediately.

### End-to-end verification — the acceptance criterion

The full path was exercised with real requests on 2026-11-25:

| Hop | Result |
|---|---|
| localhost → API → SQL Server | `/health/db` → `{"status":"healthy", … "checks":[{"name":"sqlserver","status":"healthy","durationMs":19.2}]}` |
| ngrok tunnel → API → SQL Server | same healthy payload through `https://bd71-103-55-145-189.ngrok-free.app`, 21 ms total |
| Tunnel → `/api/v1/ping` | `{"service":"moment-path-api","apiVersion":"1.0", …}` |
| Error envelope over the wire | `/api/v1/nope` → `{"error":{"code":"not_found", … "traceId":"0HNQB2CS2UOS3:00000001"}}` |
| Release APK | Built with the tunnel URL baked in: `app-release.apk`, 56.9 MB, `applicationId com.softechlimited.moment_path_app`, minSdk 24, targetSdk 36, ABIs arm64-v8a / armeabi-v7a / x86_64 |

**Not yet confirmed:** the final hop of installing that APK on the physical device and seeing
the diagnostics screen report healthy. The APK is built and the tunnel was verified with real
HTTP requests, but a device install is a manual step and is **not** recorded as verified until
it has actually been done.

### Blocked within Phase 1

Release signing is wired (`android/key.properties` driven, git-ignored, with a documented
template and a debug-key fallback so the project still builds), but **no keystore was created**.
The fingerprint supplied for the Google OAuth registration does not match any keystore on this
machine — see issue I-19. Creating a new keystore before that is resolved would invalidate the
registration that already exists.

The release APK is therefore still debug-signed, confirmed by inspecting the artifact:
signer DN `C=US, O=Android, CN=Android Debug`.

---

## Phase 2 — Google Authentication and User Foundation

**Status: complete except for manual device sign-in** (see below). Completed 2026-11-25.

### Backend delivered

| Item | Detail |
|---|---|
| Google verification | `GoogleIdTokenVerifier` using Google's own `GoogleJsonWebSignature.ValidateAsync`, with the audience supplied explicitly — without it the library accepts a token minted for any Google client |
| Identity | Account found or created by the `sub` claim; profile fields read from the verified token, never from the request body |
| Duplicate prevention | The unique index on `(Provider, Subject)`, with the store translating the constraint violation into the existing account |
| Sessions | 15-minute HS256 access token carrying only user id, session id and `jti`; 30-day refresh token stored as a SHA-256 hash only |
| Rotation | Every refresh issues a new session and retires the old one; a replayed token revokes **every** session for that user |
| Endpoints | `POST /auth/google`, `POST /auth/refresh`, `POST /auth/signout` (always 204), `GET /users/me` |
| Hardening | Dedicated 20-per-5-minute limiter on `/auth/*`; 30-second clock skew instead of the 5-minute default; `MapInboundClaims = false`; options validated with `ValidateOnStart` |
| Secrets | Signing key is 48 bytes of randomness in `dotnet user-secrets`, never in the repository; the app refuses to start without it |

### Flutter delivered

| Item | Detail |
|---|---|
| Google Sign-In | `google_sign_in` 7.2.0 via Credential Manager, web client ID passed as `serverClientId` |
| Failure translation | Cancellation shows nothing; a configuration error says so explicitly rather than looking like a user mistake |
| Token storage | `flutter_secure_storage` 11.2.0, Keystore-backed; tokens deliberately not in the Drift database |
| Session controller | Restores at launch, renews a stale access token before the first request, and clears an expired refresh token instead of letting it fail |
| Single-flight renewal | One shared future, so a burst of 401s triggers one refresh. Without it, parallel refreshes would trip the server's replay detection and revoke the account's own sessions |
| HTTP | `AuthInterceptor` attaches the bearer token and retries once after renewal; a separate unauthenticated client is used for the auth endpoints so a 401 on refresh cannot trigger another refresh |
| UI | Sign-in screen offering only Google, splash during restore, profile with real account data and confirmed sign-out, router gate |
| Deadlock avoided | Diagnostics and server-address screens stay reachable **while signed out** — if the API is unreachable, sign-in is exactly what fails |

### Tests executed — actual results

```
dotnet build MomentPath.slnx → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test MomentPath.slnx  → 34 + 84 + 30 = 148 passed, 0 failed
flutter analyze              → No issues found!
flutter test                 → All tests passed! (81)
```

Phase 1 totals were 103 and 52, so Phase 2 added 45 backend and 29 Flutter tests.

### Three defects found by the tests and fixed

1. The integration suite throttled itself against its own authentication limiter. Fixed by making
   limits configuration-driven — which also made the limiter testable for the first time, closing
   a gap recorded in Phase 1.
2. Two test classes started two hosts in parallel, both migrating the same test database. Fixed
   with a shared collection fixture.
3. A single-flight assertion was wrong, not the code: the launch-time renewal already owned the
   in-flight refresh, so the calls under test correctly joined it.

### Verified over the wire through the ngrok tunnel

| Request | Actual response |
|---|---|
| `GET /api/v1/users/me` with no token | `401` `{"error":{"code":"unauthenticated","message":"Authentication is required.","traceId":"0HNQB32PRKPGT:00000001"}}` |
| `POST /api/v1/auth/google` with a bogus token | `401` `{"error":{"code":"unauthenticated","message":"Authentication failed."}}` — no reason leaked |
| `POST /api/v1/auth/google` with an empty token | `400` `validation_failed` with per-field details on `idToken` |
| `POST /api/v1/auth/refresh` with an unknown token | `401 unauthenticated` |
| `POST /api/v1/auth/signout` with an unknown token | `204` — identical to a valid token, so it is not an oracle |

### Not verified

**Manual sign-in on a device has not been performed** (issue I-21). The live
`GoogleJsonWebSignature` path cannot be exercised by automated tests, since that would need
tokens signed by Google's private keys, so it is the one part of this phase resting on a manual
check that has not happened yet. It also requires the Android OAuth client to be registered with
the debug SHA-1 (I-18).

---

## Phase 3 - Location Tracking Foundation

**Status: complete except for the device spike** (see below). Completed 2026-11-26.

Full design rationale is in `LOCATION_TRACKING.md`; this section records what was built and what
was actually run.

### Backend delivered

| Item | Detail |
|---|---|
| Domain | `Journey` with an idempotent state machine, `RawLocationPoint` (append-only, exact), `TrackingGap` (open or closed, reason only ever narrowed), `Geo` haversine |
| Persistence | Three tables, three configurations, migration `20261126160402_TrackingSchema` applied to SQL Server |
| Idempotency | Unique indexes on `(UserId, ClientJourneyId)`, `(UserId, ClientPointId)`, `(UserId, ClientGapId)`. Duplicates are resolved by the database, not by a prior read that two sync runs would race |
| Application | `JourneyService`: start, append, pause, resume, complete, list, get - every one idempotent, every read scoped by user so ownership is enforced by the query |
| API | Seven endpoints under `/api/v1/journeys`, addressed by the **device-generated** journey identifier so recording can start with no network |
| Partial acceptance | A batch can succeed while refusing individual points; each refusal is returned by device identifier rather than failing the batch or being dropped |
| Wire format | Enums serialise as camelCase names, and contract enums are declared separately from the domain enums with exhaustive mapping (D-37) |
| Build | `dotnet build` - **0 warnings, 0 errors** |

### Flutter delivered

| Item | Detail |
|---|---|
| Packages | `geolocator` 14.1.2, `flutter_foreground_task` 11.0.3 (D-29), plus `sqlite3` as a dev dependency for the migration test |
| Quality pipeline | `LocationFilter` - pure, no clock or plugin: invalid coordinates, mock locations, out-of-order timestamps, per-profile accuracy ceilings, and a teleport rule that subtracts the two accuracy radii so jitter is not called impossible |
| Profiles | Three user-selectable profiles, persisted, with the active one stored on each journey so a sparse route can be explained by its settings |
| Local store | Drift schema 2: `journeys`, `location_fixes`, `tracking_gaps`, explicit indexes, cascade enabled with a pragma, and timestamps stored as ISO-8601 text (D-36) |
| Recorder | `TrackingRecorder` - all the rules, no timers. Time arrives through `tick()` (D-32) |
| Gaps | Six reasons, at most one open per journey, closed by the next fix, reason only ever narrowed |
| Sync | The first real producer for the Phase 1 outbox, plus `OutboxWorker`: strict order, halt on a retryable failure, step over a terminal one (D-34) |
| Isolation | `LocationSource` interface, so the unresolved isolate question is confined to one implementation (D-33) |
| Foreground service | `location` service type, restart on boot and on app update, wake lock, survives task removal, auto-restart after a system kill, low-importance notification (D-40) |
| Background readiness | Battery-optimisation exemption and notification permission requested, with a fallback to the settings screen; every condition reported in a checklist on Your Path (D-41) |
| UI | Your Path: five permission states, live stats, open-gap notice with its reason in plain words, confirmed stop, journey list, profile picker |
| Honesty surfaces | Whether the background service is actually running, whether a gap is open now, how much is still only on the device, and how much the server refused |
| Analyze | **No issues found** |

### Tests executed - actual results

```
dotnet build MomentPath.slnx -> Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test MomentPath.slnx  -> Domain.UnitTests        104 passed
                                Application.UnitTests   107 passed
                                Api.IntegrationTests     49 passed
                                Failed: 0, Total: 260
flutter analyze              -> No issues found!
flutter test                 -> All tests passed! (208)
```

Phase 2 totals were 148 and 81, so Phase 3 added **112 backend and 127 Flutter tests**.
Integration tests run against the real SQL Server instance, including the real unique indexes
that make synchronisation idempotent.

### Four things the tests caught

1. **Drift's default timestamp storage was silently lossy.** The first run of the data-access
   tests failed on timestamp equality, which turned out to be drift storing
   `millisecondsSinceEpoch ~/ 1000` and returning a *local* value: sub-second precision gone, UTC
   flag gone. Fixed by switching to text storage with a migration for the Phase 1 outbox columns
   (D-36). Without a test comparing an exact timestamp this would have shipped invisibly.
2. **"Did that insert anything" cannot be read from an ignored insert.** The duplicate-fix guard
   relied on `InsertMode.insertOrIgnore` returning zero, and SQLite does not clear its
   last-inserted-row id when a conflicting insert is ignored. The duplicate test failed, and the
   check became an explicit read inside the same transaction.
3. **The generated OpenAPI document contradicted the traffic.** Enums were made to serialise
   as names with a global JSON converter, and a real request to `/openapi/v1.json` showed the
   document still describing every one of them as an integer - a published contract that
   disagreed with what the API actually sends. The wire value is now declared on each enum
   member, which fixes both at once, and two tests pin the document and a real response to the
   same values. This one was found by probing the running API over a socket rather than by a
   test, which is exactly why that probe is part of finishing a phase.
4. **A periodic timer on the default screen meant the app never settled.** Every app-level widget
   test began timing out once Your Path became real. The fix was not a test accommodation: the
   heartbeat now exists only while a journey is open, which is also the correct behaviour, since
   a timer firing on an idle screen burns battery for nothing. A second, related finding is that
   a `geolocator` call inside the widget-test harness does not resolve while the test pumps
   frames, so the permission check is injected and faked - which is why `path_panel_test.dart`
   can exist at all.

### Release APK verified by inspecting the artifact

| Check | Actual result |
|---|---|
| `flutter build apk --release` | **succeeded** in 402.4s - `app-release.apk`, 59.8 MB |
| `aapt2 dump badging` | `package: name='com.softechlimited.moment_path_app'`, minSdk 24, targetSdk 36, ABIs arm64-v8a / armeabi-v7a / x86_64 |
| Location permissions in the artifact | `ACCESS_COARSE_LOCATION`, `ACCESS_FINE_LOCATION`, **`ACCESS_BACKGROUND_LOCATION`**, `FOREGROUND_SERVICE`, **`FOREGROUND_SERVICE_LOCATION`**, `RECEIVE_BOOT_COMPLETED`, `WAKE_LOCK`, `POST_NOTIFICATIONS` |
| Foreground service in the artifact | `com.pravera.flutter_foreground_task.service.ForegroundService` with `foregroundServiceType` declared |
| Restart receivers in the artifact | `RebootReceiver` registered for `BOOT_COMPLETED`, `QUICKBOOT_POWERON` and `MY_PACKAGE_REPLACED`, plus `RestartReceiver` — so the reboot path exists in the shipped manifest, not only in the source |
| `apksigner verify --print-certs` | signer DN `C=US, O=Android, CN=Android Debug` - still debug-signed, as recorded in I-20 and R-03 |

### Verified over a real socket

The integration suite runs the real host in process, so the endpoints were also exercised over
an actual HTTP connection on `localhost:5199`:

| Request | Actual response |
|---|---|
| `GET /api/v1/journeys` with no token | `401` `{"error":{"code":"unauthenticated","message":"Authentication is required.","traceId":"0HNQBRQ8R65TQ:00000001"}}` |
| `POST /api/v1/journeys` with no token | `401 unauthenticated` - the gate is the attribute, not the payload |
| `GET /openapi/v1.json` | all seven journey paths present; enum schemas list `recording / paused / completed`, `unknown / userPaused / ...`, matching what the API sends |

The ngrok hop is unchanged from Phase 1 and was not re-run: nothing in this phase touches
tunnelling, and an authenticated journey call needs a device sign-in, which is the outstanding
spike.

Size grew from 56.9 MB to 59.8 MB, which is the two new plugins and their native dependencies.
Per-ABI splits or an app bundle remain a Phase 14 release concern.

### Requirement change accepted mid-phase: recording must survive a restart

The user set the requirement directly after reviewing the phase: tracking must not be killed by a
device restart or by any state of the app, with location being switched off as the one acceptable
interruption. That reverses D-31, which had deliberately turned reboot-resume off.

**D-31's reasoning was wrong, and in an instructive way.** It treated resuming after a power
cycle as recording without consent. But a user who started a journey and never stopped it has
asked for it to continue; treating a reboot as withdrawal of that request was the assistant's
inference, not the user's instruction. Avoiding R-13 — whether Android permits a `location`
service to start from `BOOT_COMPLETED` — was convenient rather than correct, because it meant the
product silently did less than the platform allows.

What changed (D-40, D-41):

| Change | Effect |
|---|---|
| `autoRunOnBoot: true`, `autoRunOnMyPackageReplaced: true` | the service restarts after a reboot and after an app update |
| Guard in `TrackingTaskHandler.onStart` | a service that starts with no open journey stops immediately, so a restart can never record a journey the user stopped |
| Battery-optimisation exemption | requested, with a fallback to the settings screen when the dialog is refused |
| Notification permission | requested before a journey starts |
| Readiness checklist on Your Path | every condition that decides survival, each with the action that fixes it |

**Two things did not change, and both matter.** Pressing Stop still means stopped — the package's
reboot receiver refuses to restart a service that was stopped through `stopService`, and the
database guard agrees with it. And the time a device was off is still recorded as an
`appRestarted` gap, with the notification reading "Recording resumed": a journey may resume, but
it never acquires a position it did not have.

**What cannot be promised, and is said on screen rather than buried here:** a force stop from
Android settings (after which the system withholds `BOOT_COMPLETED` until the app is launched
manually, R-15), manufacturer autostart managers which expose no interface to ask (I-26), and the
device being switched off. The readiness card states all three even when every item on it is
green, because a row of ticks with no caveat would be exactly the overclaim the product rules
forbid.

### Not verified - and this is the gate on Phase 3

Everything above the `LocationSource` interface is covered by tests that need no device, and so
is the reboot guard and the readiness reporting. What is left needs a phone, and it is now one
session rather than four separate questions:

- **I-24, the device run.** Grant all-the-time location and the battery exemption, start a
  journey, then background the app, swipe it away, and reboot. Four things to observe: fixes keep
  arriving in the background, recording survives task removal, the service restarts after the
  reboot with the off-time shown as a gap, and the two isolates writing one SQLite file behave
  (R-14). Whatever happens per device is what gets written down.
- **R-12 is answered but not executed.** The user states that `geolocator` registers inside the
  service isolate; the device run confirms it in passing. The `LocationSource` interface still
  confines the question to one implementation if it ever proves otherwise.
- **I-25, battery cost per profile.** Not measured. The profile descriptions shown to users are
  reasoned, not measured, and must be corrected to match a measurement rather than the other way
  round.

Phase 2's manual device sign-in (I-21) and the Android OAuth client registration (I-18) are also
still outstanding, and the tracking spike needs a signed-in session on the device, so the two
device sessions are naturally done together.

**Until the spike has happened, nothing in this project may describe background recording as
working.**

### Deferred out of Phase 3, deliberately

- **I-16, the home-radius default**, moves to Phase 8 (D-39, needs user confirmation). Phase 3
  records journeys and shares nothing, so a radius now would be an untested setting guarding
  nothing, with a default chosen before the sensitive-location design work (I-09) that should
  inform it.
- **The derived geometry tier** (`TrackPoints`, `JourneySegments` from A-03) belongs to Phase 4,
  which renders a route. The raw tier and the gap records are what Phase 4 will build from.
- **No `geography` column or spatial index.** A-04 describes one; it belongs to the phase that
  runs a spatial query. An index nothing queries is speculative work.

---

## Phase 4 - Journey Visualisation and History

**Status: implemented and tested off-device. Not seen on a phone.** Completed 2026-12-02.

Journeys became something to look at. The phase delivers P-09 in full, re-asserts P-08 at the
rendering layer where it is easiest to break, and produces the authoritative statistics that P-10
reserved for this phase.

### What was built

| Layer | What |
|---|---|
| Domain | `JourneyRoute` - segmentation, gap-aware statistics, bounds. `RouteSimplifier` - Douglas-Peucker with a bounded cost |
| Application | `JourneyService.GetRouteAsync`, date-filtered `ListAsync`, `JourneyListFilter` |
| Infrastructure | `ITrackingStore.ListPointsAsync`, overlap-matching journey filter. **No new tables** |
| API | `GET /journeys/{id}/route`, `?from=`/`?to=` on the list, five new published schemas |
| Mobile | `JourneyMap` (flutter_map), `JourneyHistoryScreen`, `JourneyDetailScreen`, `JourneyHistoryApi`, `MapTileSource`, date filters, per-journey colours and Single Line mode |

### The one rule the phase is organised around

**A gap is never bridged** - and the rendering half of P-08 is the easier half to break, because
the mistake looks like an improvement: flatten a journey into one point list, draw one line, get a
tidier picture. That picture asserts a route nobody recorded.

So the break is decided once, on the server, and expressed in the **shape of the response** rather
than left to a convention a client must honour. `GET .../route` returns one point list per
segment. There is no single list a client could join by accident, and the map test asserts exactly
that: *no polyline contains points from two segments*.

Gaps are drawn as an absence with its ends marked, never as a dotted line across. A line of any
kind over a gap suggests a path, and there was none.

### Four decisions worth reading

**D-42, the derived tier is computed rather than stored.** A-03 defines `JourneySegments` as a
tier, and it exists - as a function, not a table. A segment is determined by the accepted fixes and
the recorded gaps, and *both keep arriving after a journey is stopped*: offline recording syncs
late, a retried batch lands out of order, and a gap is sent twice, once when it opens and again
when it closes. A stored segment row would be stale the moment any of that landed. The choice was
between recomputing something cheap and inventing cache invalidation for it. This is the same
reasoning that kept Phase 3 from adding a spatial index, and here it also happens to be the
correct answer rather than merely the smaller one.

**D-45, a line breaks only where a gap was recorded.** Tempting alternative: also split when two
fixes are far apart in time. Rejected, because the battery-first profile legitimately samples
minutes apart, and turning that into a break would report an interruption that never happened. An
invented gap is as dishonest as a bridged one. The recorder already opens a real gap whenever
silence exceeds the profile's threshold, so a long quiet stretch with no gap row means recording
genuinely continued. The test is an *overlap*, not a containment, because a paused journey opens
its gap immediately after one fix and closes it immediately before the next - a containment test
would miss the commonest gap there is.

**D-46, the authoritative distance is lower than the running total, and both are shown.** The
figure on the journey row accumulates as batches arrive; when a fix lands the recorder cannot know
the silence before it was a gap, so it adds the displacement anyway. The route figure is computed
later with every gap known, so it is normally *smaller* - and correct, because the ground across a
gap was never observed being travelled. Rather than quietly replacing one with the other, the
history list shows the running total with a tilde and the detail screen shows the authoritative
figure with its qualifications. A test asserts the two **differ**, which pins the difference as
intended behaviour instead of leaving it to surface later as a bug report.

**D-43, the map tile provider is isolated rather than chosen.** I-10 is a cost and licensing
question this phase cannot answer, and what the phase needed was a real map to test against. So
the provider is named in exactly one class, defaults to OpenStreetMap's public tiles, and is
marked `isProductionReady: false` - which the history screen states on screen. Settling I-10 is now
one value plus an attribution string, not a change to any screen.

### A performance problem found by a test, not by inspection

The domain suite went from 0.5 s to 22 s when the simplifier arrived. One test was responsible: a
20,000-point route shaped as Douglas-Peucker's worst case - every fix on the opposite side of its
own chord, so almost none can be discarded and the recursion splits as unevenly as it can. That
shape took about **twenty seconds**.

The fix was not a smaller fixture. Twenty seconds of processor time is not something a read
endpoint may spend, however unusual the shape that causes it, and shrinking the test would have
hidden a real cost in real code. The input is now strided down to at most 6,000 points before the
recursion runs (D-44); the same case completes in well under a second, and three tests pin the
bound, the even sampling, and the response time. The suite is back to 4 s.

What striding gives up is stated rather than glossed: it can drop a sharp corner that
Douglas-Peucker would have kept. 6,000 points is far more than a phone screen can resolve, so the
loss is invisible in practice - and it cannot touch a measurement, because every figure is computed
from the full accepted set before any thinning runs.

### A robustness defect the widget tests found

`JourneyRoute.fromJson` cast nested objects with `as Map<String, dynamic>`, which throws on a
`Map<dynamic, dynamic>` - exactly what a Dart map literal or a value rebuilt from a cache produces.
Every other read in that file is written to tolerate input it did not expect, which made this the
single place where a whole journey screen could be lost to a type. Found by a test passing
`const {}` and fixed with one safe reader used everywhere.

### Honesty surfaces added, and why each exists

| Surface | Why |
|---|---|
| Distance always labelled as measured *between recorded positions* | A polyline between samples is shorter than the path walked. That is sampling, not a defect, and it is stated for every journey rather than only when the error is large |
| "Not enough data" instead of `0.0 m/s` | A zero reads as standing still, which is a different claim from not knowing |
| Open gaps counted but never measured | An unresolved interruption has no length. Measuring it against the current clock would turn "we do not know" into a number |
| Fixes set aside reported as *kept, not deleted* | P-07. A sparse route is explained by the fixes that were rejected rather than looking like data that went missing |
| "The map shows the 12 most recent journeys. All 40 are listed below." | A map that silently drew 12 of 40 would be read as all 40 (D-47) |
| "Map tiles come from a development source and are not suitable for release." | A build that quietly used donated capacity is how that becomes a production dependency by accident |
| Empty-window state mentions journeys still waiting to sync | The history screen reads the server (D-48); a journey still in the outbox is not there yet. A missing journey the user knows they recorded is exactly where trust in recording is lost |
| A thinned route says the figures come from every recorded position | The one thing a user could reasonably misread about a simplified line: that the numbers describe the line they can see |

### A stale document corrected

The traceability matrix still listed P-01's implementation as "`autoRunOnBoot` is false" - true
when it was written, and reversed by D-40 on 2026-11-27, five days earlier. The row now records
what actually guarantees P-01 today: the guard in `TrackingTaskHandler.onStart` that stops a
service starting with no open journey, plus the package refusing to restart a deliberately stopped
one. Worth noting as a process point: a changed decision is not finished until every document
asserting the old behaviour has been found.

### Verified

| Check | Actual result |
|---|---|
| `dotnet build` | succeeded, 0 warnings, 0 errors |
| `dotnet test` | **341 passed**, 0 failed (145 domain, 128 application, 68 integration) |
| `flutter analyze` | no issues |
| `flutter test` | **293 passed**, 0 failed |
| Socket probe: `GET .../route` unauthenticated | `401 unauthenticated` |
| Socket probe: bad tolerance, unauthenticated | `401` - the gate is the attribute, not the payload |
| Socket probe: `GET /openapi/v1.json` | route path published; `RoutePointResponse` carries `at`/`lat`/`lon`/`acc`; `from`/`to` typed `date-time`; gap reasons are names |

81 new backend tests and 85 new Flutter tests. `flutter_map` printed the OpenStreetMap tile-policy
warning on every map it built, which is recorded in D-43 as independent confirmation of I-10
rather than treated as noise to suppress.

### Not verified - and this is the gate on Phase 4

**Nothing in this phase has been seen on a device.** Every rule above is tested without one, which
is what makes it testable; none of it says what a map looks like in a hand.

- **I-24, the device run**, now carries Phase 4 as well: whether tiles load over the ngrok hop,
  whether a route of a few thousand points scrolls and zooms acceptably, and whether the history
  fan-out of twelve route requests is tolerable over the tunnel (I-27).
- **I-10, the tile provider**, is now **P1 and blocks release** rather than P2. The decision is
  isolated to one class, but it is still a decision, and it needs a budget.
- **I-25 (battery per profile)** and **I-26 (OEM autostart guidance)** were targeted at this phase
  and are **not done**, because both need a phone and the user has deferred the device session.
  I-26 in particular would mean writing per-manufacturer instructions with no device of that
  manufacturer to check them against, which is guidance nobody has followed once.

**Until the device session has happened, nothing in this project may describe background recording
as working, and nothing may describe the map as verified.**

### Deferred out of Phase 4, deliberately

- **I-17, journey replay**, stays deferred, as was recommended before the phase began. The core
  Path experience is still unverified on a device, and animating a route is worth nothing if the
  route is wrong. The geometry a replay needs now exists, so it is a presentation feature whenever
  it is wanted.
- **No `geography` column or spatial index.** Phase 4 was expected to be the trigger and turned out
  not to be: rendering *returns* geometry for one journey rather than filtering on it, which the
  existing `(JourneyId, RecordedAt)` index already serves. Globe, in Phase 8, is the first real
  spatial query.
- **No cursor pagination on the journey list.** Still a clamped `limit`, with date filters added.
  The list is short and owner-only; the cursor contract belongs with the feed that needs it.

---

## Phase 5 - Your Moment: in-app capture

**Status: feature-complete and tested, with two product questions still open at the edges.** A
Moment can be taken on a phone, captioned, stored, queued, delivered, refused, opened, rewritten
while the user is still at the place, reshared, stripped back to words, and deleted from anywhere -
all of it under test. **Its metadata is destroyed as it arrives** (M-06, D-70), so no stored byte in
the product carries a coordinate. What is not built is video playback, which belongs to the Moments
feed in Phase 10, and the two decisions nothing yet depends on: what a video costs (I-36) and which
ad provider verifies an ad (I-12). One piece of engineering is owed rather than open: the files
stored before stripping existed still hold their EXIF and need a one-off pass (I-37).

### The domain tier, built 2026-12-02 (part 1)

| Piece | What it does |
|---|---|
| `MomentLimits` | Every approved limit in one place: 100 m radius, 2 free uploads, ceiling of 5, 15 s video, 2,000 graphemes, 24 h clock skew |
| `GeoGrid` | A ~111 m grid used **only** to narrow a lookup to nine cells. It never decides membership |
| `MomentLocation` | The anchor the allowance belongs to, with the two counters and the upload verdict |
| `MomentText` | Grapheme counting, normalisation, and the plain-text rules |

**61 new domain tests, all passing.** Backend total: 402.

### The grid never decides anything, and that is the point

Grouping *by* grid cell would be cheaper and wrong: at a four-cell corner a user would get a fresh
free tier in each by stepping a metre, while two captures 10 m apart could land in different cells
and two 140 m apart could share one diagonally. So the cell narrows the search and **distance
decides**, which is the hybrid approach D-49 settled on.

That split has an invariant worth stating: the grid step must exceed the same-location radius, or an
in-radius anchor could sit two cells away and be missed - silently creating a second location a few
metres from the first and silently handing out a second free tier. A test asserts the step exceeds
the radius, and two more walk a full ring of points at the radius from both a cell centre and a cell
corner, asserting every one lands in the nine cells being searched. That is a monetisation hole that
would never have surfaced as an error.

### Two counters, because the rules differ

| Counter | Rises | Falls |
|---|---|---|
| `FreeUploadsUsed` | on each of the first 2 uploads at the location | **never** |
| `StoredMediaCount` | on every upload | on every delete |

The sequence the user described in words is a test: fill the location, delete one, and the next
upload is refused without a verified ad and accepted with one. A second test deletes *everything*
and asserts the free tier is still spent - that is the loophole which would have made the free tier
renewable, and therefore unlimited.

### A real bug the tests found, in the part that looked safest

**.NET and Dart disagree about how long Bengali text is.** D-51 fixed the limit at 2,000 grapheme
clusters and required client and server to count identically. They did not:

| | `ক্ষ` - one Bengali conjunct |
|---|---|
| .NET `StringInfo` | **2** |
| Dart `characters` | **1** |

.NET implements the older text-element rules, which break after a virama; Dart implements Unicode
15.1, whose GB9c rule keeps an Indic conjunct together. Left alone, a Bengali user would have been
shown "1 character" per conjunct and charged 2, so conjunct-heavy text would be refused at **half**
the stated limit - the exact discrimination D-51 was written to prevent, reintroduced one layer down
where nobody would look for it.

The server now follows the client (D-57), because the user's count is the one that must be true. A
first attempt merged across a virama unconditionally and made `ক্ ক` two characters instead of
three, so one stray virama merged two words into a single character; Unicode joins a linker only to
a following consonant, and the fix requires it.

**Every figure was measured against the client rather than reasoned about** - a throwaway Dart test
was run to get the real numbers before the C# changed, and again to settle the edge cases. Seven
of those numbers are now fixtures. The residual risk - two Unicode implementations drifting apart -
is **I-32**, mitigated by those fixtures rather than assumed away.

### The aggregate, added 2026-12-11 (part 2)

| Piece | What it does |
|---|---|
| `Moment` | One occasion at a place: text, one file, or both - never nothing |
| `MomentAsset` | The one photo or video, where its bytes are, and which tier paid for it |
| `MomentMediaFormat` | The whitelist: `image/jpeg` and `video/mp4`, with the extension chosen by the server |
| `MomentEnums` | The three privacy levels, and the two kinds of media |
| `ClientIdentifier` | The device-identifier rule, moved out of `Journey` now that two tiers need it |
| `MomentLocation` | Gains a replacement verdict and a replacement registration |

**85 new domain tests, all passing.** Backend total: **487** (291 domain, 128 application, 68 API),
0 failures, build clean with 0 warnings.

### One file per Moment, and the collection that was not written

A Moment carries **at most one** photo or video, plus optional text. D-50 makes a capture one
photo and D-49 makes a revisit a new Moment at the same anchor, so the only way a Moment could
hold several files is if something imported them - which M-01 forbids. A collection would have
cost nothing today and would eventually have been the way five photos ended up on one Moment, at
which point the ceiling of five per *location* is satisfied in the code and broken in fact. It is
one-to-one, with a unique index to come.

**A Moment never carries nothing**, and that is an invariant checked at construction rather than a
validation somewhere. It is only possible because the bytes arrive as a draft and the Moment builds
its own asset row: a "create then attach" pair would have made the invariant a rule somebody has to
remember. The consequence is a product rule in its own right - removing the only thing in a Moment
is refused, and the user is told to delete the Moment instead. Deleting it for them would be a
surprise; an empty row would be a lie.

### The question D-52 left open is now answered, in four outcomes rather than two

D-52 permits an edit only while the user is still inside the Moment's 100 m radius, and said the
check "needs a current fix, which may be stale, absent or inaccurate". D-59 settles it:

| Outcome | When |
|---|---|
| Permitted | inside the radius, with a fix good enough to say so |
| `OutsideRadius` | a good fix, too far away - the Moment is frozen to deletion |
| `FixTooInaccurate` | a real fix whose accuracy is worse than 100 m |
| `InvalidFix` | not usable numbers at all |

**No fix at all is refused one tier up**, where the absence is visible: an edit permitted on a
missing fix is an edit permitted anywhere, which is the whole rule gone.

Two things in that are decisions rather than transcription, and both are the stricter reading:

- **The radius is measured from the Moment, not from the anchor.** The anchor can be a full 100 m
  away, so measuring from it would permit edits 200 m from where the thing actually happened.
- **A fix vaguer than the radius is refused.** A fix accurate to 400 m cannot place anybody inside
  a 100 m circle however close its coordinates look, and accepting it would make the rule
  enforceable only against users whose phones happen to know where they are. The boundary is
  inclusive at exactly 100 m, which is where urban fixes sit.

Deletion is never location-checked, and a test asserts it from 5 km away. **Visibility is not
frozen either, which is a reading and is flagged as one (I-34):** the rule protects the record from
being rewritten, and a user who cannot unshare from where they are is trapped with a published
Moment they regret.

### The limit a client could have lied its way past

M-03 caps a video at 15 seconds **server-side**. A duration taken from the request body is not a
server-side limit - it is a client-side limit with a server-shaped hole in it, and the hole is the
one that stores a ten-minute video as "15 seconds". D-60 settles that the duration is read from the
MP4's own `mvhd` header, which needs no transcoder and no new dependency, and the domain refuses a
video with no duration rather than defaulting it to zero - so no path stores a video nobody
measured. The reader itself belongs with the code that holds the bytes, in the media tier.

The whitelist is two content types, and the shortness is the point: every byte of media here comes
from the app's own camera, which produces JPEG and MP4. `image/svg+xml` is the sharpest thing the
list keeps out, because an SVG is a document that can carry script and it would be stored as an
image and served as one. The **extension is chosen by the server**, never taken from the request,
because it becomes a real name on a real filesystem (D-53) - and never using a client string is
stronger than escaping one.

### Two figures here are engineering's rather than the user's, and they say so

12 MiB a photo, 64 MiB a video (I-35). No approved rule bounds a file's size and something must, or
the upload endpoint is a way to fill a disk. 64 MiB accepts 15 seconds of 1080p30 and refuses 15
seconds of 4K, **which means the app must cap its own capture resolution** rather than let a user
discover the limit after recording.

### Four questions raised, none of them invented work

| ID | Question |
|---|---|
| **I-36** | **P1.** M-03 grants a video entitlement for 3 rewarded ads; D-49 says every upload past the free two costs an ad, "photo/video", with no separate entitlement. Unreconciled. The code follows D-49. **This blocks video capture and nothing else** |
| I-33 | Does replacing a photo draw on the free tier, or always cost an ad? D-52's wording attaches an ad to a reupload; its own gloss says "under the same allowance as a new upload". The code follows the gloss |
| I-34 | Does the edit freeze cover visibility? The code says no |
| I-35 | The two size ceilings above |

### The application tier, added 2026-12-11 (part 3)

| Piece | What it does |
|---|---|
| `MomentService` | Capture, the allowance, editing, deletion, and serving media |
| `IMomentStore` | The persistence operations capture needs, every read scoped by owner |
| `IMediaStore` | Where bytes live. Told the kind of media and nothing else (D-61) |
| `IRewardedAdEntitlement` | Whether the **server** has verified an ad. No request can claim one |
| `NoRewardedAdProvider` | The only implementation until Phase 11: it refuses, and logs why |
| `MomentAbstractions` | The inputs, the results, and eleven named failure reasons |

**58 new application tests, all passing.** Backend total: **545** (291 domain, 186 application, 68
API), 0 failures, build clean with 0 warnings.

### Every limit is enforced here, and none of them can be passed in

| Limit | Where its value comes from |
|---|---|
| 2 free, ceiling of 5 | the location anchor's own counters |
| a rewarded ad | `IRewardedAdEntitlement`, never a request field (D-62) |
| file size | counted while writing, not read from a header |
| video duration | read from the file's container, not from the request (D-60) |
| 2,000 graphemes | `MomentText`, which is the only way to make text |

There is no parameter on any method of `MomentService` that a client could fill in to change what
something costs. That is the whole design, and `IRewardedAdEntitlement` exists for it: a `bool
adWasVerified` would have satisfied the rule exactly until somebody wired it to a request body,
which is the sort of change that looks like plumbing in a diff.

**What that costs today, stated plainly:** until an ad provider is chosen (I-12), a user who spends
their two free uploads at a place **cannot** upload a third there. They are told it needs a
rewarded ad. That is a real limitation of the prototype and the right one - the missing provider is
visible as a refused upload rather than invisible as a free one. Every refusal is logged at warning
level, because each one is the measurement that says when the ad work has become urgent.

### Two orderings, both chosen against the user's disadvantage (D-63)

**The ad is consumed last.** The size and the duration are the server's own measurements, so they
are not known until the file has arrived. Taking the entitlement first would mean a video refused
for running over 15 seconds had already spent the ad - watched, and nothing to show for it. Taking
it last costs bandwidth on an upload that is then deleted, and only for a client that did not ask
what the upload would cost first. A wasted upload is recoverable; a wasted ad is not. A test asserts
the entitlement is never even consulted when the file is rejected.

**The bytes are deleted after the row is committed.** The other order means a failed commit leaves a
Moment whose photo has been deleted: broken, visible to its owner, unfixable. This order leaves a
file nobody points at, which a sweep can find. The domain enforces it by having no other option -
`MomentAsset.Replace` and `Moment.RemoveMedia` return the displaced key instead of deleting
anything.

The ceiling is still checked first, because no ad lifts it and there is no reason to accept bytes
that cannot be stored under any circumstances. A test fills a place, verifies an ad, and asserts
the sixth upload is refused **and the ad untouched**.

### What the tests are mostly about

Not the happy path. The sequences that matter are the ones a plausible implementation gets wrong
while looking right:

- A **retried upload** storing a second Moment and spending the allowance twice. It resolves to the
  Moment the first attempt created, reports success so the device can stop retrying, and discards
  the bytes it re-sent.
- The user's own sequence, end to end: fill the free tier, delete one, and the next upload is
  **refused without an ad and accepted with one**.
- An anchor **across a cell boundary** still being found, which is the failure that would silently
  create a second anchor metres from the first and silently hand out a second free tier.
- A **refused upload leaving its bytes on disk** - checked for an oversized file, an unreadable
  one, a video over 15 seconds, a missing ad, and a concurrent write.
- Text still being free at a place whose five media slots are spent.
- A swap succeeding **at the ceiling**, which is the case a single verdict gets wrong.
- Another user's Moment being **not found** rather than forbidden, because the query is scoped by
  owner.
- A deletion **succeeding** when storage refuses to delete the file, because the user asked for the
  Moment to be gone and it is.

### One race named rather than solved (R-16)

Two simultaneous first captures at the same new place can create two anchors, each with its own free
tier - at most two extra free uploads for a user who manages to race their own device. There is no
key for a unique index to enforce, because membership is decided by distance and one grid cell may
legitimately hold two anchors more than 100 m apart. The realistic case, a retry of one capture, is
resolved by the device identifier before the anchor is looked at. **A unique index on
(UserId, GridCellKey) is not the fix** and is written down as not being the fix, because it would
merge two genuinely different places that share a cell and charge an ad where a free upload was
owed.

### One registration deliberately left out, and what caught it

`MomentService` is **not** registered in the container yet. Its `IMomentStore` and `IMediaStore`
have no implementations until the infrastructure tier exists, and the API validates every
registration on build - which is what caught it, as 65 failing integration tests the moment the
registration was added. It goes in with the change that supplies what it needs. The container's
validate-on-build setting earned its place here.

### The infrastructure tier, added 2026-12-11 (part 4)

| Piece | What it does |
|---|---|
| `MomentStore` | The EF implementation. Owner-scoped reads; returns candidates and decides nothing |
| `FileSystemMediaStore` | Bytes under `C:\Moment_Files`, measured and verified as they land |
| `Mp4Duration` | Reads a video's length from its own `moov/mvhd` header |
| `MediaStorageOptions` | One setting, because the layout needs one |
| Three EF configurations | `Moments`, `MomentLocations`, `MomentAssets` |
| `20261211161306_MomentSchema` | The migration, applied to the development **and** test databases |

**51 new tests in a new project, `MomentPath.Infrastructure.UnitTests`.** Backend total: **596**
(291 domain, 186 application, 51 infrastructure, 68 API), 0 failures, build clean with 0 warnings.

`MomentService` is now registered, alongside the stores it needs.

### The schema, and the two things deliberately absent from it

Three tables. The full column list is in `DATABASE.md`; what is worth repeating here is what the
indexes are for:

| Index | What it protects |
|---|---|
| `UX_Moments_UserId_ClientMomentId` | idempotent capture - a retry cannot become a second Moment |
| `UX_Moments_LocationId_CapturedAt` | **D-49's duplicate rule, in the database** |
| `UX_MomentAssets_MomentId` | one file per Moment (D-58) |
| `IX_MomentLocations_UserId_GridCellKey` | the nine-cell anchor lookup, which is why the grid exists |
| `IX_Moments_UserId_CapturedAt` | every list is "this user's, newest first" |

`IX_MomentLocations_UserId_GridCellKey` is **not unique, deliberately**: one cell is about 111 m
across and may legitimately hold two anchors more than 100 m apart, so a unique index there would
merge two different places into one allowance and charge an ad where a free upload was owed.

**No soft-delete column**, because nothing yet reads a deleted Moment and a deleted-but-present row
is how a deletion fails to propagate (M-07). **No public approximated coordinate**, because A-02
computes it at publish time against a server secret and stores it immutably, and there is no public
surface until Globe. **No geography column and no spatial index**, because the anchor lookup is an
equality match on nine strings.

`Text` is `nvarchar(max)`, which is the one column where the obvious choice would have been wrong:
the promised limit is 2,000 **grapheme clusters**, and 2,000 family emoji are over 40,000 UTF-16
code units. Any `nvarchar(n)` would be a second, invisible limit refusing text the stated rule
allows - D-51's failure, one layer further down.

### The media store does four things a file copy would not

- **Counts the bytes while writing**, and stops at the ceiling mid-stream. `Content-Length` is a
  claim: a client can understate it and a chunked upload has none. A test hands it a stream of JPEG
  bytes that never ends and asserts both the refusal and that it stopped reading near the ceiling,
  because buffering to measure first would make an oversized upload a memory problem rather than a
  refusal.
- **Checks that the bytes begin the way the declared format must begin.** The whitelist checks a
  *declaration*; this checks the *content*. A PNG declared as `image/jpeg` is refused, and that
  matters because `image/svg+xml` renamed is a document that can carry script.
- **Reads a video's duration from its own container**, which is what makes M-03 a server-side limit
  instead of a client-side one with a server-shaped hole in it.
- **Leaves nothing behind when it refuses.** Four tests assert an empty directory after a refusal.

Every path component is still the server's - the date, the GUID and the extension - so there is no
client string in a stored path and nothing to escape. Keys are also checked after resolution and
refused if they leave the root, which cannot happen today and is there because the cost of being
wrong about that is arbitrary file access.

### 27 tests for two numbers in a header

`Mp4Duration` reads a timescale and a tick count out of `moov/mvhd`. That needs no dependency, no
native binary and no decoding of a single frame - and it is a hand-written parser of
attacker-controlled input, which is the classic shape of a bad afternoon. So **18 of its 27 tests
are files it must refuse** and 9 are durations it must read: a box shorter than its own header
(which would walk the reader backwards for ever), a box claiming to end past the end of the file, a
timescale of zero, the "duration unknown" sentinel treated as 49 days, a truncated file, two
thousand tiny boxes, an unknown header version.

**Measuring is separate from judging, on purpose.** The store reports a 60-second video without
complaint and the service refuses it and deletes it. That is what lets the rewarded ad be taken
after the file has been measured (D-63), so a video refused for running long never costs somebody
the ad they watched.

### Three high-severity advisories, found by a restore nobody asked for (D-65)

Adding a test project forced a fresh restore, and NuGet's audit reported three advisories against
packages nothing here references directly: `Microsoft.Bcl.Cryptography` 10.0.2 under
`Microsoft.IdentityModel.Tokens`, and `System.Text.Json` 11.0.0 under
`Microsoft.Extensions.DependencyModel`. Both leaves are now pinned to patched versions, each with a
comment saying what the pin is for and when it goes, and a restore is clean.

**None of it was introduced by this work, and that is the uncomfortable part.** NU1903 is reported
at restore time, so an incremental build never showed it: *0 warnings on an incremental build is
not the same as 0 warnings on a clean one.* AS-01 already requires package versions to be
re-verified at the moment of each decision; this was the same point about a decision nobody made.

### The API tier, added 2026-12-11 (part 5)

Eleven endpoints under `/api/v1/moments`, all owner-scoped from the access token, all addressed by
the device's own identifier:

| Route | What it is for |
|---|---|
| `GET /allowance?latitude=&longitude=` | what the next upload here would cost |
| `POST /` | capture: multipart, 201 first time, 200 on a retry |
| `GET /` | the owner's Moments, newest first, optional window |
| `GET /{id}` | one Moment |
| `GET /{id}/media` | the bytes, through the API |
| `PUT /{id}/text` | rewrite the caption - needs a fix (D-52) |
| `DELETE /{id}/text` | remove the caption - no fix needed |
| `PUT /{id}/media` | add or swap the file - needs a fix |
| `DELETE /{id}/media` | remove the file - no fix needed |
| `PUT /{id}/visibility` | who may see it - never location-checked |
| `DELETE /{id}` | delete it - always allowed, 204 |

**40 new integration tests**, against real SQL Server and real files on disk. Backend total:
**636** (291 domain, 186 application, 51 infrastructure, 108 API), 0 failures, build clean.

### Eight error codes, because the screen has to do something different for each

A single `conflict` would make a truthful screen impossible. Needing an ad opens an ad; being at
capacity offers a swap; having walked away explains why the edit button did nothing; a file too
long asks for a shorter one. A product that returned one code for all four would have to guess, in
front of the user.

| Reason | Status | Code |
|---|---|---|
| free tier spent | 403 | `rewarded_ad_required` |
| five files stored here | 409 | `media_limit_reached` |
| left the Moment's radius | 403 | `outside_moment_radius` |
| fix missing or too vague | 400 | `current_location_unknown` |
| not JPEG or MP4 | 415 | `unsupported_media_type` |
| over the size ceiling | 413 | `media_too_large` |
| bytes are not the declared format | 400 | `media_unreadable` |
| video over 15 s | 400 | `video_too_long` |

**402 Payment Required was considered for the ad and rejected**: watching an ad is not a payment,
402 carries payment semantics some intermediaries and client libraries act on, and what a client
must branch on is the code rather than the status.

### Two things about the upload path that the defaults would have got wrong

**Kestrel's request-body ceiling is 30 MB**, well under this product's 64 MiB video ceiling. Without
an explicit `[RequestSizeLimit]` and `[RequestFormLimits]` on both upload routes, a long video
would have been cut off before any handler saw it - a bare 413 with no code, no message, and
nothing in the log to say which limit had been reached. The limit is deliberately set *above* the
domain's, so an oversized file is refused by the rule that knows why rather than by a transport
limit that cannot tell a 65 MiB video from a 65 MiB photo.

**A capture is multipart, not JSON.** Base64 in a JSON body inflates every upload by a third and
forces the whole of it into memory before a single field can be checked. One test asserts that the
published OpenAPI document says `multipart/form-data` and *not* `application/json`, because a
document that got this wrong would send whoever writes the client down a road that cannot work.

### Media has no URL, and that is the point

The response describes the file - kind, content type, byte size, duration, which tier paid for it -
and carries no storage key and no link. The bytes are read through `GET /{id}/media` after the
query has already scoped the row to its owner (D-53), so there is no path for a client to keep,
forward, or walk by guessing, and nothing to leak if a response is cached somewhere it should not
be. That response is `no-store, private`, and its content type comes from the stored kind rather
than from anything a client uploaded.

**A Moment belonging to another account is 404, not 403** - the rule the journey endpoints already
follow, because a 403 confirms that an identifier is in use. One test sends a stranger at the
detail route, the media route and the delete route and asserts 404 from all three, then asserts the
owner's Moment is untouched by the attempt.

### The allowance endpoint is advice, not a permit

A client should ask it, because the worst moment to learn that an upload needs an ad is once the
photo has been taken. But nothing in the capture path consults the answer: every limit is
re-decided server-side on the request that would spend it. The tests walk the whole sequence over
HTTP - two free photos, then a third refused with `rewarded_ad_required`, then the same coordinates
from a second account finding an untouched allowance, then a point a kilometre away finding another
one.

**A test found a rule rather than a bug**, which is worth recording honestly. A list test dated two
Moments two days apart in the future and was refused: the ≤24 h clock-skew rule was doing exactly
what it is for. The fixture now dates them in the past.

### The Flutter data tier, added 2026-12-11 (part 6)

| Piece | What it does |
|---|---|
| `MomentText` | Counts graphemes and normalises, the way the server does |
| `MomentLimits` | The figures, labelled as a copy of the server's |
| `Moment`, `MomentAllowance`, `MomentMedia` | The wire shapes, parsed defensively |
| `MomentDraft` / `MomentDraftRules` | The checks the device applies before anything is written |
| `MomentsApi` | All eleven endpoints, with the refusal codes mapped onto an enum |
| `captured_moments` (schema 3) | The device's own record of what it captured |
| `MomentDao` | Row and queue entry in one transaction |
| `MomentMediaStore` | Where a file waits, in the documents directory |
| `MomentCaptureService` | Capture and delete, without ever touching the network |
| `CaptureMomentHandler`, `DeleteMomentHandler` | Delivery, through the shared outbox |

**77 new tests. Flutter total: 403**, 0 failures, `flutter analyze` clean. The backend is
unchanged at 636, so the project now has **1,039 tests**.

### Capture is local-first, and the result type says what actually happened

`MomentCaptureService.capture` writes a row and an outbox entry and returns. **It never touches the
network.** That is what makes capturing in a cellar with no signal the ordinary path rather than an
error case, and it is why the success type is named for the device: the Moment is *on this phone*,
which is not the same claim as "saved". The sync state is shown separately, from the row.

The order of operations is the part worth arguing about. The file is moved out of the camera's
temporary directory **before** the row is written, because a row pointing at a file that is not
there loses the user's photograph, while a file no row points at only wastes bytes. That trade is
only defensible if the second case is cleaned up - so a failed write deletes the file it adopted,
and a test asserts the directory is empty afterwards.

Media lives in the app's **documents** directory, never a cache directory: the system may empty a
cache whenever it wants space, and a queued Moment whose file has been emptied away is lost data.

### The text counter is a contract, and the tests are both halves of it

The limit is 2,000 **grapheme clusters**, the server counts them the way Dart's `characters`
package counts them (D-57), and the same fixtures with the same expected numbers now exist on both
sides - `MomentTextTests` on the server and `moment_text_test.dart` on the device. "ক্ষ" is 1,
"আমার সোনার বাংলা" is 10, "ক্ ক" is 3, "ক্7" is 2, 2,000 conjuncts are exactly the limit at 6,000
UTF-16 code units. If either side moves, the other fails. Without that, a counter saying "fits" is
followed by a rejection on submit, and the first person to find out is a user with a Bengali
keyboard.

**One divergence is stated rather than hidden.** The device does not apply Unicode NFC
normalisation, because Dart has no normaliser in its core libraries and a correct one is a large
table, not twenty lines. For text in a decomposed form the server may store a string that differs
byte for byte and may count a different number of graphemes. The gap is only reachable by text no
mobile keyboard produces, the server's reading is authoritative, and it is recorded as **R-17**
with the note that the fix is a normaliser on the device and never a looser check on the server.

### What is queueable, and what deliberately is not

**Capture and deletion queue. Editing does not.** An edit to text or media is refused once the user
leaves the place (D-52), so a queued edit delivered an hour later from somewhere else would be
refused anyway - queueing it would manufacture a failure and report it late. **A visibility change
is also interactive**, even though the server does not location-check it, for a different reason:
queueing "make this private" would mean telling somebody their Moment is private while it is still
public on the server, and that is not a lie this product should be able to tell.

A queued Moment's payload carries **its identifier and nothing else**, which is the opposite of the
tracking payloads and deliberately so: a location batch is frozen at enqueue time, while a Moment
is a single row the user can still correct while it waits. The handler reads the row at send time,
so a corrected caption is the one that uploads.

### A refusal is recorded, not retried, and never costs the user their photograph

The eight product codes from D-66 all mean the user has to do something - watch an ad, delete
something at that place, go back, retake. Those are written onto the row and never retried: a queue
that retried them for a day would spend a day's battery discovering the same thing and tell nobody.
Everything that is a property of the connection, the server's health or an expired session **is**
retried, and the photograph waits.

**A refused Moment keeps its file.** A photograph refused because the place is full is still the
user's photograph. Nothing on the device deletes a capture because the server said no.

### Two things found along the way

**A column could not be called `text`.** Drift's own column builder is `Table.text()`, and a field
of that name shadows it and breaks every other column in the table. The failure mode was the
interesting part: code generation produced an *empty* database class rather than an error, and the
first real signal was four unrelated "undefined name" errors. The getter is now `momentText` with
`.named('text')`, so the SQL column still matches the server's field name.

**A test that proved nothing.** The orphaned-file test originally closed the database underneath
the service to force a failure - and drift did not fail, so the capture succeeded and the test was
asserting cleanup that never ran. It now uses a store whose write throws. Worth recording because a
test that passes for the wrong reason is worse than no test: it is a claim nobody will re-check.

### The camera and the screens, added 2026-12-12 (part 7)

| Piece | What it does |
|---|---|
| `MomentCamera` | The camera behind an interface: open, preview, photo, record, stop |
| `PluginMomentCamera` | The real one. The plugin's lifecycle and **no product decisions at all** |
| `MomentCaptureController` | The place, the allowance, the shutter, the 15-second cap, the caption, the save |
| `MomentCaptureScreen` | Capture: preview, retake, the grapheme counter, the sharing choice |
| `MomentPanel` | Your Moment: this device's captures, each saying where it actually stands |
| `Routes.momentCapture` | A child route of the Moment and Path branch, not a top-level push |
| `camera: ^0.12.2` | The one new package, with `CAMERA` and `RECORD_AUDIO` declared in the app's own manifest |

**59 new tests - 25 on the controller, 18 on the capture screen, 16 on the list. Flutter total:
462**, 0 failures, `flutter analyze` clean. The backend is unchanged at 636, so the project now has
**1,098 tests**.

### The picker that is not there, and the test that keeps it that way

M-01 is a camera-only rule and **the server cannot enforce it**: a photograph taken on this phone
and one chosen from its gallery are the same JPEG, byte for byte. The only place that rule can be
kept is the absence of a picker in the app, which makes it the one requirement in this project held
by something *not* being written.

So it is asserted rather than remembered. A test looks for a gallery button, a file button, a
"Choose", an "Upload" and four plausible icons on the capture screen, and a second looks for an
"import" on the list. They pass today by finding nothing, and the day somebody adds a picker they
fail with the requirement's name on them. A comment would not have done that.

### Two faults these screens had, and only one of them was in a test

**The shutter was below the fold.** With the controls at the end of one long scroll, a preview tall
enough to frame a photograph in put the shutter at **y = 1,376 on an 800x600 surface** - so the
first thing a user had to do on the capture screen was scroll down to find out how to capture, and
the caption and the save button were further down still. The controls are now pinned below the
scroll view, where every camera puts them and where nothing above can push them anywhere, and the
preview has a height ceiling so the picture and the caption are on screen together.

Two things about how that was found are worth recording. The widget tests were **run on an
800x600 surface, which is a shape no phone has** - wider than it is tall, which is exactly the
shape that makes a full-width preview short enough to hide this. They now run on a phone-shaped
surface, and a test asserts that the shutter and the save button are inside it without scrolling,
with the old coordinate in its comment. And the fault was reported as eleven unrelated-looking
failures - "could not find caption", "found 0 widgets with key save-moment" - because a `ListView`
does not build what is off screen. **A missing widget and an unreachable widget look identical to
a finder**, and the instinct to reach for a bigger test surface would have made all eleven pass
while leaving the screen broken.

**A cancelled drift stream stalled the whole suite.** Cancelling a drift query stream posts a
zero-duration `Timer`. If the `ProviderScope` is only unmounted by the framework's own end-of-test
frame, that timer is created with no pump left to run it: `flutter_test` fails the test for a
pending timer and then **the rest of the file never runs** - sixteen tests reported as "did not
complete" after a five-minute stall. The list tests now take their tree down inside the test and
pump with a duration, because `pump()` with no argument schedules a frame without advancing the
fake clock and leaves a zero-duration timer exactly as pending as it was.

That one also reached backwards. `MomentPanel` watches a drift stream and Your Moment is half of
the default screen, so **two pre-existing navigation tests started failing** the moment the panel
replaced its placeholder - and `navigation_state_test.dart` already had the same override for the
outbox stream, with a comment explaining this exact trap. The new stream is overridden the same
way, for the reason already written in that file: a navigation test has no business depending on
the database.

Both of these are the reason the whole suite went from appearing to hang for twenty minutes to
**passing 462 tests in 41 seconds**.

### The camera is an interface because no test can open a camera

`MomentCamera` exposes a preview *widget*, which is an odd shape for something called a service and
is the honest one: the plugin's preview is a platform view only it can build, and an interface
handing back a texture id would leak everything and hide nothing.

The split is where the value is. `PluginMomentCamera` holds the plugin's lifecycle and decides
nothing; the cap, the retake, the allowance and the stages live above it, where a fake camera that
writes real files can drive all of them. Without that line, the capture screen would be a screen
with no tests - and the things worth testing on it are the fifteen-second cap, the retake path and
what happens when there is no camera at all, none of which are about the plugin.

**Resolution is capped at `ResolutionPreset.medium`, and that is I-35 showing up as a product
decision.** The ceilings are 12 MiB a photo and 64 MiB a video; a modern sensor at full resolution
can exceed both, which would turn "take a photo" into "watch an upload fail" - after the moment has
passed. A smaller frame also uploads on the connection a phone outdoors actually has.

### Fifteen seconds is enforced by stopping, not by refusing

The app stops the recording itself at the limit and shows a **countdown** rather than a stopwatch,
because the limit is the thing the user has to plan around. The alternative - let it run and refuse
the clip afterwards - throws away a recording of something that has already happened, and no retake
brings that back. The server still reads the real length out of the file's own container (D-60) and
its answer is the one M-03 is applied to; the app's figure is its own stopwatch, so the review
screen says "about 7.4 seconds" rather than claiming a measurement it did not make.

### The allowance is said before the shutter, including when it is not known

Four states, because a truthful screen has to do something different in each: free uploads left,
an ad needed, the place full, and **not known**. The last one matters most. The allowance is advice
(D-66) and nothing in the capture path consults it, so when the request fails the screen says the
figure is unconfirmed and invites the capture anyway - it does not assert a number nobody gave it,
and it does not withhold the camera over a number that decides nothing.

That catch was widened from `ApiFailure` to anything at all while these tests were being fixed, and
the reason is the point: **nothing about a figure the screen only displays should be able to stop a
capture.** A narrower catch meant a parse failure or a bug in that one call took the camera down
with it and lost a Moment.

The ad state is also where the prototype's honesty is tested. There is no rewarded-ad provider
(I-12), so a third upload at a place cannot succeed, and the banner says exactly that: both free
uploads are used, ads are not available in this build, a photo here will be refused - **and a
written Moment will not.** Saying "watch an ad" with no ad to watch would have been worse than
saying nothing.

### A refused permission had no way out, and now has one

A comment claimed the no-camera banner sent the user to settings. It did not: for a refused
permission the screen offered no action at all, which on Android is a dead end, because the system
does not ask twice once somebody has chosen "don't allow". The banner now offers the app's settings
page - reusing the tracking tier's `openAppSettings`, which opens *the app's* page and is not
specific to location - and a test taps it and asserts the call. The retry button stays where
retrying can work: a camera another app had taken. A device with no camera will not grow one, and
is offered text instead.

### What a video costs is unreconciled, and today it does not matter

**I-36 is still open and video capture is built anyway**, which needs justifying rather than
assuming. The question is whether a video is an ordinary upload under D-49 or carries M-03's own
three-ad entitlement. Both readings agree completely inside the free tier, and outside it **neither
can be reached**: no ad provider exists, so no upload past the free two succeeds under either
answer. The divergence becomes real on the day an ad provider is chosen (I-12), and not before, so
the capture surface is built and the charging question stays open where it belongs.

### The viewer and the edit path, added 2026-12-12 (part 8)

| Piece | What it does |
|---|---|
| `MomentEditability` | D-52 on the device: five verdicts, mirroring the server's four |
| `MomentEditService` | The five edits, interactive and never queued, with the local row kept true |
| `MomentViewerController` | The fix, the verdict, the caption draft, and the replacement camera |
| `MomentViewerScreen` | One Moment: the file, the words, who can see it, and what may still change |
| `MomentDao.applyServerState` / `watchOne` | Writing a server answer onto a row; watching one row |
| `NoticeBanner` | The capture screen's banner, moved into the design system on its second use |
| `Routes.momentDetail` | A child route of the Moment and Path branch, like capture |

**55 new tests - 14 on the rule, 18 on the service, 22 on the screen, 1 on the list. Flutter total:
517**, 0 failures, `flutter analyze` clean. The backend is unchanged at 636, so the project now has
**1,153 tests**.

### The whole screen exists to make one unusual rule legible

D-52 says a Moment may be rewritten only while the user is still inside its 100 m radius. No other
app has that rule, which means **a greyed-out button would read as a bug rather than as a
permission**. So the viewer states where the user is relative to the Moment, what that permits, and
why, before anybody reaches for a control:

| What the screen says | When |
|---|---|
| "You are still here" | inside the radius, with a fix good enough to say so |
| "You are about 5.0 km away" | a good fix, somewhere else - frozen, with no retry offered |
| "Your location is too rough to be sure" | a real fix, vaguer than the radius - **check again** offered |
| "Where you are is not known yet" | no fix - a wait, not a refusal |
| "Finding where you are" | the first fix is still being taken |

Two of those distinctions are decisions rather than presentation. **"Check again" is offered on
every refusal except having walked away**, because a better fix genuinely changes the answer when
the fix is vague and cannot possibly change it when the user is 5 km away - a button suggesting
otherwise is a small lie. And **"no fix" is a fifth verdict the server does not have.** The server
refuses a missing fix one tier up, where the absence is visible in the request; on the device it is
an ordinary state - indoors, a permission withdrawn since the capture - and it reads completely
differently to a user than being told they are in the wrong place.

The rule itself is a mirror, tested as one: `moment_editability_test.dart` uses **the same fixtures
and the same expected verdicts as `MomentTests.EvaluateEditLocation_*` on the server**, including
the two inclusive boundaries - exactly 100 m away is permitted, and a fix accurate to exactly 100 m
is still good enough. That is the second cross-stack contract in this feature, after the grapheme
counter, and for the same reason: if the two sides disagree, a user is shown a live button the
server refuses, or a frozen screen the server would have accepted.

### What is frozen is narrower than "editing", and the screen draws that line

| Action | Needs you to be there |
|---|---|
| Rewrite the words | **yes** |
| Replace the file | **yes** |
| Remove the words | no |
| Remove the file | no |
| Change who can see it | no |
| Delete the Moment | no - and it works with no connection at all |

Only two controls are frozen. The rest stay live from anywhere, and each has its own reason:
removing is not rewriting, so D-52 does not reach it; visibility is a privacy control and a user who
cannot unshare from where they are is trapped with a Moment they regret (I-34, still a reading);
deletion is never location-checked, because deleting is not rewriting.

**Deletion is also the only action on this screen that works offline**, and the dialog says so.
Every edit is interactive by decision (D-67), so with no connection none of them work - which is
a real limitation and is stated rather than hidden behind a spinner.

### The local row is written from the server's answer, nulls included

An edit returns the Moment as the server now holds it, and that is what goes onto the row - not what
was asked for. The nulls are the point: **a removed caption has to come back as absent**, and a
column left alone by an "only write what changed" update is how a Moment keeps showing words its
owner deleted. The same applies to the file, and the row can never hold a path with no media or
media with no path, because both are derived from one answer in one place.

Files follow the ordering D-63 settled on the server, for the reason D-63 gives: **the row is
written first and the displaced file deleted after.** The other order can leave a Moment whose photo
has been deleted - broken, visible to its owner, unfixable - while this one can leave a file nothing
points at, which a sweep can find.

Replacing a file inverts capture's ordering, and that is deliberate too. Capture secures the file
*before* the row, because the device is the only place the photograph exists. A replacement uploads
*first* and adopts the local copy afterwards, because the server has the bytes the moment the
request succeeds: if adopting fails, the row simply has no local copy and the viewer offers to
download it. **A row can outlive its file** anyway - clearing the app's storage does it, and so does
restoring a backup - so the viewer says "this device no longer has the file, it is still in your
account" rather than calling it missing, and offers to fetch it.

### Two faults found by writing the tests, both in the code

**An unexpected error on this screen was a red error page over somebody's photograph.** The edit
path caught `ApiFailure`, which is what the interceptors produce - and nothing else. Anything they
did not produce propagated into the widget tree. It now catches broadly and reports "this change
did not happen, try again", which is the one thing the screen always needs to be able to say. This
is the same lesson as part 7's allowance: **a narrow catch around something the user is looking at
is a decision to crash on the unanticipated.**

**The caption field moved the cursor to the end of the text on every keystroke.** A
`TextEditingController` built in `build` from the controller's state is a new controller per frame,
and setting its selection to the end each time means anybody correcting the middle of a sentence is
thrown to the end of it. The field now owns its controller and the state owns the value the counter
reads.

### A third trap for the testing notes

**Real file I/O never completes under the fake clock.** The replacement upload checks the file is
there, measures it against the ceiling and then adopts it - all real filesystem calls - and under
`flutter_test`'s fake async those futures simply never finish. The symptom is the worst kind:
**the tap appeared to do nothing**, with no error, no exception and a passing-looking screen. It
needs `tester.runAsync`, the same answer as `Image.file` in part 7, and the general rule is now
written down: if the code under test touches the disk, the pump has to happen inside `runAsync`.

### Still not built, and deliberately

**Video playback.** The viewer says "playback arrives with the Moments feed" and shows the clip's
length as the *server* measured it, which is the figure M-03 was applied to. A half-built player
here would be a worse answer than a straight one, and the Image Viewer and Video Player are Phase
10's work.

**The exact coordinates are never shown as numbers**, and a test asserts it. A screenshot of this
screen is a share, the coordinates are the most sensitive field on the row (A-01), and nothing a
user can do with six decimal places is worth that. The screen says where it happened is stored with
the Moment and never shown to anybody else at that precision.

### What part 7 recorded as still to build

**The viewer.** Opening a Moment to see the photograph at full size, and the edit path - rewrite the
caption, swap the file, change who can see it - which the API has had since part 5 and the device
has deliberately kept off the queue: an edit is refused once the user leaves the place (D-52), so a
queued edit delivered later from somewhere else would manufacture a failure and report it late.
That is interactive work against endpoints that already exist and are tested.

Nothing else in this part is waiting on a decision. The three things owed from earlier parts stand
unchanged: the orphan sweep, EXIF stripping before any Moment is readable by anybody but its owner
(M-06), and the two open questions above.

### What part 6 recorded as still to build

The camera and the screens: a camera-only capture surface with preview and retake, the live
grapheme counter wired to the counter that now exists, the allowance shown before the shutter, a
Moments list that distinguishes stored from waiting from refused, and the viewer. The data tier
underneath them is finished and tested, and so is the backend, so what is left is interface work
against a contract rather than a design problem.

**The gallery picker is the part to get right by omission.** M-01 is a camera-only rule, and the
server cannot enforce it: a photograph taken on this phone and one chosen from its gallery are the
same JPEG. The only place that rule can be kept is the absence of a picker in the app.

**Two product questions bound parts of it.** I-36 - whether a video is an ordinary upload under
D-49 or carries its own three-ad entitlement - blocks video capture, though not photos or text.
I-12, which rewarded-ad provider verifies an ad, blocks the third upload at any place: the server
refuses it today with `rewarded_ad_required` and nothing can yet satisfy that.

**One approved requirement is now worth saying out loud, because the code has reached the point
where it could have been done quietly and was not.** M-06 requires EXIF and sensitive metadata to
be stripped before public distribution. The media store writes the uploaded JPEG through unchanged,
so a stored original keeps whatever the camera wrote, **GPS tags included**. Nothing leaks today -
there is no public surface, no feed and no CDN, and a Moment is readable only by its owner - and
the stripping belongs on the distribution path, which is built with Globe. It must be in place
before any Moment is readable by anybody but its owner. The exact coordinates are already a column
on the row, so stripping the file's metadata costs the product nothing.

Two smaller things are owed and are not forgotten. **An orphan sweep**: a refused upload cleans up
after itself, but a process that dies between writing a file and committing its row leaves a file
nobody points at. And **the integration tests for the Moment endpoints**, which is where the
schema's unique indexes get exercised against real SQL Server rather than against a fake that
imitates them. **I-28, I-29 and I-30 are closed**, so the photo and text paths
are unblocked; **video capture waits on I-36**, which is a question about what a video costs and
not about how it is stored.

Two things are deliberately absent from the schema rather than forgotten. There is **no soft-delete
column**, because nothing yet reads a deleted Moment and a deleted-but-present row is how a deletion
fails to propagate (M-07). There is **no public approximated coordinate**, because A-02 computes it
at publish time against a server secret and stores it immutably, and there is no public surface
until Globe - so one computed now would be a value nothing can read, derived from a secret nobody
has chosen. Public Moments created before Globe exists will need it backfilled, which is a
migration rather than a redesign (D-58).

**Both blockers were resolved by the user on 2026-12-02**, before any of the phase was built:

- **I-07** is closed by D-49. "One location" is within **100 m** of an anchor. The first 2 uploads
  there are free, uploads 3-5 each cost a rewarded ad, and a 6th is refused. **Revisiting resets
  nothing** - a revisitor may keep adding, always behind an ad.
  **This entry was corrected the same day.** It first recorded the allowance as resetting *per
  visit*, from over-reading "user will be allowed as a revisitor" as granting a fresh allowance
  when it means *not blocked from adding more*. The assistant had flagged that reading as its own
  choice rather than the user's, so one sentence from the user settled it and no schema had been
  built on it. The corrected rule is the simpler of the two: a location has an allowance and a
  count, with no visit, session window or day boundary to define.
- **I-08** is closed by D-51. 2,000 grapheme clusters, plain text, newlines kept, no auto-linking,
  normalised on input.
- **M-01 is sharpened by D-50:** capture → preview → upload or retake, one photo per upload, no
  batch endpoint. A retake is discarded before anything is written, so it costs nothing from the
  allowance.

Three narrow questions surfaced while recording those answers, and the user answered all three the
same day - closing **I-28**, **I-29** and **I-30**. The answer to I-29 brought a rule nobody had
asked for, and it is the strongest thing in this set:

- **D-52: a Moment may be edited only while the user is still inside its 100 m radius.** Walk away
  and it is frozen to deletion-only - no text edit, no reupload. It makes editability a function of
  *being there*, which is the product's identity expressed as a permission rather than a slogan,
  and it removes a class of abuse without needing a policy: nobody can rewrite last year's Moment,
  because they are no longer standing where it happened. Deletion stays available forever, because
  deleting is not rewriting.

**Storage and tiles were both settled too, and neither is fully closed:**

- **D-53 resolves I-11 for development:** media goes to the local filesystem under a configured
  root, defaulting to `C:\Moment_Files`, laid out `{yyyy}\{MM}\{momentId}\{assetId}.{ext}`.
  Every path component is server-generated - the date is the server's *receipt* date, the
  identifiers are GUIDs - so there is no client string in the path to escape, and a device
  reporting 1970 cannot create a directory to match. A folder per Moment makes M-07's deletion a
  single recursive delete. An object store and CDN remain open for release, which is what
  `IMediaStore` exists for.
- **D-54 narrows I-10 without closing it.** The user ruled out paying: free, OSM-based tiles only.
  That settles the budget question, and leaves the licensing one, because the OSM Foundation's
  Tile Usage Policy does not permit an app to rely on `tile.openstreetmap.org` in production -
  checked against the policy rather than recalled. Two free OSM-based routes remain: **OpenFreeMap**
  (no API key, no stated request limit, but **vector** tiles, so it needs a vector renderer in
  Flutter, and its commercial terms need reading) or **self-hosting**. The policy also forbids
  bulk downloading and prefetch, which matters here because this project is offline-first and a
  tile cache is an obvious next feature - tracked as **I-31** so nobody adds one believing it
  harmless.

### Metadata stripping, added 2026-12-13 (part 9)

| Piece | What it does |
|---|---|
| `JpegMetadata.Strip` | Copies a JPEG without its metadata segments, and reads the orientation out of the EXIF before dropping it |
| `Mp4Metadata.Neutralise` | Renames `udta`, `meta` and `uuid` to `free` and zeroes them, in place, without moving a byte |
| `MediaOrientation` + extensions | EXIF's own 1-8, with the quarter turns, the mirroring and the dimension swap derived in one place |
| `MomentAssets.Orientation` | The column the orientation tag became, defaulting to 1 for the rows that predate it |
| `MediaOrientationDto` / `orientation` | The field on the media response, named for what the client must do rather than for the EXIF number |
| `MediaOrientation` (Dart), `_Oriented` | The device's half: read off the wire, kept on the row, spent as a `RotatedBox` in the viewer |
| Device schema 4 | `media_orientation`, nullable, additive |

**101 new backend test cases, from 62 test methods - 35 on the JPEG stripper, 17 on the MP4 one,
32 on the enum, 7 on the store, 3 on the asset, 2 on the service and 5 over HTTP. Backend total:
737** (326 domain, 188 application, 110 infrastructure, 113 integration), 0 failures, build clean
with 0 warnings.
**14 new Flutter tests - 10 on the orientation, 2 on the viewer, 1 on the sync handler, 1 on the
schema-3 upgrade. Flutter total: 531**, 0 failures, `flutter analyze` clean. The project now has
**1,268 tests**.

**M-06 is now implemented**, and its traceability row says where and how. It had been the oldest
owed item in the phase.

### Stripping on the way in is the decision, and it is not what the requirement says

M-06 says metadata is stripped "before public distribution", which reads as something done on the
way out. It is done on the way in instead (D-70). Distribution-time stripping keeps the original on
disk for ever and makes every reader responsible: a cache, a CDN, a thumbnailer, a debug endpoint
or a feature nobody has written yet can each serve the unstripped bytes by forgetting to ask.
Ingest-time stripping means **no stored byte in this product has ever had metadata in it**, so no
code path can leak it, including the ones that do not exist yet.

The cost is the owner's own EXIF, and it is nothing: the capture time, the coordinate, the accuracy
and the duration are already columns, taken from the request and from the container rather than
from the file's headers. The EXIF was never this product's source for any of them.

### The orientation had to be rescued, or the privacy measure would have looked like a bug

A phone camera does not rotate its pixels. It writes them in the sensor's order and records a tag
saying which way up the phone was. Strip the tag and **every portrait photograph in the product is
displayed on its side** - and a privacy measure that visibly breaks photographs is a privacy
measure that gets reverted.

So the orientation is read out of the EXIF before the EXIF is destroyed, and stored as a column.
That is strictly better than keeping the tag: the one piece of metadata the product needs travels
as a typed value every surface can reason about, and the file keeps no APP1 segment at all. "We
strip everything except the bit we need" is a sentence that invites the next exception.

The numbers are EXIF's own 1-8 so the column can be compared against an original tag without a
mapping table, and the four mirrored values are carried rather than flattened - a mirror selfie
shown unmirrored is wrong in a way its owner can see. The wire uses names instead, because
`rotate90` is an instruction and `6` is a number from a specification the client has no other
reason to know.

### The two formats are handled in opposite ways, for one reason

A JPEG is rewritten: the metadata segments are simply not copied, the compressed image data is
copied verbatim, and the file gets smaller. **Nothing is re-encoded and no image decoder runs over
an uploaded file** - which matters more than the file size, because the alternative is pointing a
decoder at attacker-controlled bytes to remove a tag.

An MP4 cannot be rewritten that cheaply. Its sample tables locate every frame by absolute offset
from the start of the file, so deleting bytes anywhere before the media data yields a file of
plausible length and correct structure **that plays nothing**. Each metadata box therefore keeps
its size and position, is renamed `free` - the format's own word for ignorable padding - and is
zeroed. The coordinate is gone from the disk rather than merely unreferenced, every offset stays
true, and the price is a few hundred bytes of padding. Rewriting the offset tables is what a real
remuxer does; it is also far more machinery to get wrong, and getting it wrong destroys a video.

`mdat` is never descended into. The four bytes `udta` occur inside compressed video by coincidence
constantly, and a walker that treated media data as a box tree would eventually "neutralise" a run
of frames - the one outcome worse than leaving the metadata in place.

### A file that cannot be taken apart is refused, and that is a real behaviour change

This is the strict reading of M-06: a file whose structure nobody could walk is a file nobody can
promise to have cleaned. The refusal deletes the bytes like any other refusal and spends no ad.
The consequence is named rather than hidden - **a JPEG with a valid signature and an unparseable
body was accepted before this and is refused now** - and there is a test whose only job is to say
so. A signature check reads three bytes; this reads the whole structure.

Both parsers treat the file as hostile, the way `Mp4Duration` already did: every offset checked
against what remains, no length in the file sizing an allocation, the box walk depth-limited and
box-count-capped, and a file that cannot be parsed reported rather than half-written. The MP4 pass
reads before it writes, so a video it ends up refusing is still byte-for-byte as it arrived.

### Three faults found while building this, and two of them were in the code

**The missing default that the compiler was asked to catch.** `MomentMediaDraft.Orientation` had a
default value for about an hour, and in that hour the service dropped it: the call site did not
pass it, compiled cleanly, and stored every photograph as "no rotation". A sideways photograph is
not an error anything can detect at runtime, so the default was removed. Compile time was the only
place this was catchable.

**The migration that broke every upgrade path except its own.** Drift's `createTable` builds a
table from the class as it stands *today*, so the schema-3 step hands a device arriving from
schema 1 or 2 a table that already has `media_orientation` - and the schema-4 step then tried to
add it again, which SQLite refuses, failing the whole upgrade. The schema-4 path alone passed.
**All four older migration tests failed at once**, which is the entire argument for having tests
per path rather than per step: "each step works" and "the sequence works" are different statements,
and this bug lived in the gap between them. The fix is a lower bound on the step, and a schema-3
fixture and upgrade test now exist alongside the schema-1 and schema-2 ones.

**Two doc comments ended up attached to the wrong method**, because the new methods were inserted
between an existing comment and the method it described. Harmless to run and invisible to the
compiler - which is why it is worth writing down: the remarks on `InspectAsync` and
`ValidateDuration` had silently become remarks on metadata stripping.

### Still owed, and said plainly

**The rows written before this existed still have their EXIF inside the file (I-37).** The
migration's default of 1 states that rather than implying it. They need a one-off pass that strips each stored
file and writes the orientation it finds; until it runs, a photograph captured before this part may
display rotated, and its bytes still carry whatever the camera wrote. It is deliberately not in the
migration, because a migration should not be reading and rewriting megabytes of media inside a
transaction. Nothing leaks today - a Moment is still readable only by its owner - but this is the
remaining half of M-06 and it must run before any Moment is readable by anybody else.

**A video's own rotation is not handled anywhere.** It lives in the track matrix, survives stripping
by design, and nothing yet plays a video back (Phase 10).

**The orphan sweep is still owed**, unchanged from part 4, and it now has a second thing to sweep: a
`.clean` file left beside a photograph by a process that died mid-strip. The strip is written beside
the original and moved over it precisely so that such a death leaves the original intact and a
stray file for a sweep to find, rather than a half-written photograph.

### The two maintenance passes, added 2026-12-13 (part 10)

| Piece | What it does |
|---|---|
| `MediaMaintenanceService.StripStoredMediaAsync` | Strips the files stored before stripping existed, oldest exposure first, and writes back the orientation it rescues |
| `MediaMaintenanceService.SweepOrphansAsync` | Deletes files no asset row points at, once they are old enough to be certain |
| `MomentAssets.MetadataStrippedAt` | The column that makes "every stored file has been cleaned" checkable rather than asserted |
| `MomentAsset.RecordMetadataStripped` | The three values that have to move together, and the one that must never be written back |
| `IMediaMaintenance` / `IMediaMaintenanceStore` | The walk-and-rewrite seam, and the only store in the product whose queries are not scoped to a user |
| `MediaMaintenanceHostedService` | The schedule, deliberately dull about failure |
| `MediaMaintenanceOptions` | The grace period, the batch size, the interval - every figure engineering's rather than the user's |

**45 new backend tests - 7 on the asset, 16 on the passes, 15 on the storage, 7 over the real host.
Backend total: 782** (333 domain, 204 application, 125 infrastructure, 120 integration), 0 failures,
build clean with 0 warnings. The device is untouched in this part, so Flutter stays at **531**. The
project now has **1,313 tests**.

**Both items this part closes were owed rather than new.** I-37 is closed: the second half of M-06,
the files stored before D-70. And the orphan sweep has been owed since part 4, when the media store
was built and a process dying between writing a file and committing its row was first named.

### The age test is the only thing standing between the sweep and somebody's photograph

This is the only code in the product that deletes a file nobody asked it to, so what it declines to
do matters more than what it does.

A file is written **before** the row that points at it is committed - deliberately, because the
reverse would be a row promising bytes nobody wrote (D-63). So during every single upload there is
a window in which a real file on this disk has no row and is not an orphan. A sweep without an age
test would eventually delete one of those, and the user would experience it as a photograph that
vanished.

The grace period is an hour by default and the options floor is five minutes, because a grace period
a test could set to zero is one a deployment could set to zero. The cost of being generous is that
an orphan survives an hour longer than it had to. The cost of being tight is deleting somebody's
photograph mid-upload. Those are not comparable quantities, so the figure is not a compromise
between them.

**A second refusal sits behind it: an empty set of known keys aborts the sweep.** From inside the
sweep, "no row points at any file" reads two ways - a product with no media, or a database that
answered wrongly - and one of those readings ends with every photograph in the product deleted. So
neither is acted on, and the walk continues only so the log can say how many files were spared.
Every deletion that does happen is logged individually, by key, size and write time, because a sweep
that deletes somebody's bytes and reports only a count leaves nothing to investigate if it was ever
wrong.

### A column exists because no other column could answer the question

`Orientation` cannot say whether a file has been cleaned: a photograph that genuinely needs no
rotation and a row written before stripping existed both read as `Normal`. Without somewhere to
record the difference, **"every stored file has had its metadata destroyed" is a sentence nobody can
check** - and M-06 is a guarantee whose entire value is that it can be stated.

So `MetadataStrippedAt` is null for exactly the set the pass has to find, which is also what lets the
pass resume after a failure and lets somebody ask whether it has finished. The index over it is
filtered to the nulls, so it holds only the backlog and empties as the pass works through it.

It is set by the row rather than reported back by the store, and the distinction is worth naming: a
store asserting "I stripped this" is a claim rather than a measurement, and a field for a
self-assertion is ceremony. What is actually recorded is which side of D-70 a row was written on,
and the row knows that without being told.

### The subtlest rule in the part is one that refuses to write

**A strip never writes an orientation of `Normal` back.** A file with no metadata left states
nothing, and nothing must not overwrite something already known.

The case is real rather than theoretical. A file stored after D-70 was already stripped at ingest,
so a pass that re-reads it finds no metadata and reads nothing back - and if that were written, a
photograph correctly recorded as `Rotate90` would be turned upright and shown on its side, which is
the exact regression stripping was built not to cause. Because the column's own default is `Normal`,
writing `Normal` can only ever be a no-op or a destruction, so it is simply never done.

**`UpdatedAt` also deliberately does not move.** It means "the user replaced the file" and is what a
client compares against to decide whether what it holds is stale. A maintenance pass is not an edit,
and marking every Moment in the product as freshly updated on the day the pass ran would be a lie
told to every surface that reads the column.

### A design defect the integration suite found, and the unit tests had endorsed

The stripping pass was first written to ask repeatedly for "the oldest outstanding rows" and to stop
when a batch made no progress. There was a unit test asserting exactly that, and it passed.

It is wrong. A row whose file cannot be stripped stays unstamped, so it stays outstanding, so it
stays oldest - **so a full batch of such rows hides everything behind it for ever.** The integration
suite demonstrated it on the first run: its test database holds asset rows from every previous run,
whose files are long gone because the media root is disposable, and fifty of those rows stalled the
pass before it ever reached the row the test had planted. In production the same shape arrives after
a restore, or a lost volume, or any file deleted outside the app.

The fix is keyset pagination on `(StoredAt, Id)`: the cursor advances before anything can fail, so
every outcome moves the pass forward and an unfixable row costs one attempt per pass instead of the
whole pass. The "no progress" guard then became unnecessary and was deleted. **The simpler design
was also the correct one, and only the test knew** - the unit test had encoded the bug as intended
behaviour, which is the failure mode of writing the test and the code with the same mistaken idea in
mind.

Keyset rather than `Skip`, incidentally, for a second reason: the set being paged shrinks as the
pass works, so every stamped row would shift an offset-based page and skip whatever moved into the
gap.

### What the suite switched off, one test switches back on

Every test here drives the passes by hand, and the whole integration suite disables the schedule -
because a sweep running on a timer against the same media root the suite is writing to and deleting
out of would be the one thing worse than an untested sweep.

That left the background service's own loop never executed. An inverted `Enabled` check, a delay
that never elapses, or a first tick that threw would all have shipped looking tested. So one host
starts with the schedule live and no startup delay, plants a backdated orphan, and waits for it to
disappear.

### Two interfaces that could have been methods, and why they are not

`IMediaMaintenance` is separate from `IMediaStore` because the request path needs write, read and
delete, while reconciliation needs walking and rewriting - and an implementation can serve every
request in the product without either. Putting enumeration on the request-path seam would oblige the
object store still open for release (I-11) to implement a listing no request ever calls.

`IMediaMaintenanceStore` is separate from `IMomentStore` for a sharper reason. **Every method on
that one takes a user, and that is not an accident of its design - it is how ownership scoping is
enforced**, because a query that cannot be written without a user cannot accidentally be written
without one. The maintenance pass is the single legitimate caller that spans every account, and it
says so by needing a different interface rather than by passing a user it does not have. It also
reads no Moment, caption, coordinate or user: a pass that joined to Moments would be holding
somebody's location data in order to decide whether a file had been cleaned.

### Still owed after this part

**A file that cannot be stripped is never stamped, so it is retried once per pass for ever.** That
is the correct cost - it is a real outstanding exposure, and the log naming the asset is where a
human sees it - but nothing yet repairs such a file, and nothing yet repairs a row pointing at bytes
that are not there. Both are reported and counted; neither is fixed, because the fix for each is a
decision about somebody's Moment rather than a maintenance action.

**The orphan comparison loads every storage key into memory**, which is the pass's one unbounded
allocation and is stated in the interface rather than hidden. A key is about fifty characters, so a
million assets is tens of megabytes: comfortable now, a real limit later. The remedy when it matters
is a merge of two sorted streams rather than a set, which is more code than this stage of the product
justifies writing blind.

**A video's own rotation is still untouched**, by design: it lives in the track matrix rather than in
metadata, so stripping neither removes it nor needs to.

## Phase 8 - Globe: the public map

Phase 7 (Moment Map) is folded into this one (A-06), so this phase owns both the map of a user's own
Moments and the public discovery surface. It is the first phase in which the product shows one
person's data to another, which is why it begins with the coordinate rather than with the map.

### The public coordinate, added 2026-12-13 (part 1)

**Status: the domain and its column. Nothing publishes yet, and nothing can** - see I-38.

A place now has somewhere to keep the approximated point Globe may show, and exactly one way to
compute it. `PublicLocationProjector` derives a deterministic offset from `HMAC(serverSecret,
locationId)`, scatters it uniformly over a disc of 1 km, and `MomentLocation.PublishPublicLocation`
stores it the first time and returns the stored value every time after.

**The design as written would have leaked the thing it protects, and the correction is the whole of
this part** (D-72). A-02 keyed the offset on the Moment. One place, many Moments, each with its own
independent offset around the same true point - and the mean of n independent offsets converges on
that point, the error falling as the radius over the root of n. Twenty public Moments captured at
home locate it to about 220 m; a hundred to about 100 m. No privileged access is needed, because
publishing those points is what Globe is *for*, and **the clustering computes the mean on the
observer's behalf**: a cluster renders at its centroid, which is the average in question. R-04 had
already written down "cluster centroids at high zoom" as a leakage surface without anyone joining it
to the coordinate scheme that would supply it.

Keyed on the place, there is nothing to average. A thousand Moments at one anchor publish one point,
so the thousandth read tells an observer precisely what the first did. The product already had the
right object: the anchor is its own notion of a place (D-49), and it commonly carries several
Moments - which is the fact that makes the per-Moment version dangerous and the per-place version
free.

### Three smaller decisions in the same part

**`PublicCoordinate` is a type, not a pair of doubles.** Privacy by type (A-01) keeps exact
coordinates out of any contract a public endpoint can reach, and bare doubles defeat that the first
time somebody assigns the wrong pair to the right field. Its only constructor rounds, so no instance
can carry a coordinate at full precision even if one is handed in. A compiler error is the only
review that happens every time.

**The column is `decimal(6,3)` and the narrowness is deliberate.** A-03 names `decimal(9,6)` for the
public tier, which is about 0.11 m - a precision this value does not have and should not advertise.
At three places the database itself cannot hold a fourth, so an exact coordinate written there by
some future mapping is rounded away rather than published. The wrong code still runs; it still does
not leak.

**Computed once and frozen, and the freezing is the privacy property rather than a cache.** A point
recomputed per publish, per request or per tile hands an observer a fresh sample of the same truth
each time, and enough samples average to the truth. Returning the stored point to the second caller
is therefore not an optimisation - recomputing would be the leak. The caller is given no way to ask
for a new one.

### Still owed after part 1

**No key, so no publishing** (I-38, closed by part 2 below). The projector took the secret as a
parameter and refused one shorter than 32 bytes, which was as far as the domain could go; nothing
read a key from configuration or validated it on start-up, so nothing could publish and part 1 added
no endpoint.

### The key, and the seam that publishes through it, added 2026-12-13 (part 2)

**Status: complete. Closes I-38.** A place now actually acquires its point, through the API, into
SQL Server.

`PublicLocation:Secret` is base64 and decodes to at least 32 bytes; a host without a usable one
refuses to start, with both the annotation and a validator running under `ValidateOnStart` (D-73).
The base64 requirement is the one departure from the signing key's precedent, and it is there
because a free-text setting invites a passphrase - forty bits of entropy however long it reads - and
this is the one key whose compromise yields real people's homes. The length rule is written on the
decoded bytes, because forty characters of base64 is twenty-eight bytes of key and a character count
would wave that through.

`PublicLocationPublisher` is the only reader of the key, so a rotation has one place to touch and no
code path can publish with something else. It is called from exactly two places: capture, when the
Moment is public, and the visibility change, which is the commoner route - a Moment captured
privately and opened up later. Neither is new behaviour for the user.

**Going private again does not clear the point, and that is the subtle part.** Clearing it would
mean the next publish computed a second offset around the same place, and two samples of a disc
narrow the truth to where the discs overlap - so forgetting the point is the one operation that
would reintroduce the averaging D-72 exists to prevent. The columns therefore mean "this place has
published at least once, ever". Two consequences, written down because they are easy to get wrong
later: Globe's query must start from public Moments and join here only for the coordinate, and a
place whose Moments are all private still carries a point - which leaks nothing, because an
approximated point with nothing attached to it identifies nothing.

The key is never rendered. The options object reports `Secret = <redacted>` and a validation failure
never echoes the value it refused, because a misconfigured secret is still a secret and a start-up
failure lands in whatever collects logs (S-07). What no code can enforce is written in
`AUTHENTICATION.md` section 9 instead: the key must not be stored wherever the database is, since a
backup holding both is a backup of everybody's exact locations.

### Still owed after part 2

**Nothing serves the point yet.** Closed by part 3 below.

### Globe's query, added 2026-12-13 (part 3)

**Status: the query, the contract and the endpoint. Not clustering, and not shippable** - see below.

`GET /api/v1/globe/moments?south=&north=&west=&east=` returns the public Moments whose place falls
inside a rectangle, newest capture first. It is the first query in this product that is not scoped
to the caller, and the first code that shows one person's data to another.

**The bounding box is tested against the published coordinate, and that is the entire safety
argument** (D-74). A box test against the real coordinate answers "is this Moment's true location
inside this rectangle?", and the client picks the rectangle - so it halves the box, asks again, and
has a home address in about forty requests, while every response stays perfectly approximated
throughout. The leak would be the filter, not the payload. So the point the query filters on and the
point it returns are the same point, and the real coordinate is not read anywhere on this path.

Three more decisions, each the less obvious option:

**A box wider than ten degrees is refused, not truncated.** Without clustering a wide box must
return some capped subset, and a map drawing forty Moments where there are forty thousand lies about
how busy a place is. A refusal says "zoom in"; a truncated answer says nothing and looks correct.

**Within an allowed box, a cut-off view says so.** The store is asked for one row more than the cap,
so a full page and an over-full page are different answers without a second query, and the response
carries `truncated`. A cut-off view is otherwise indistinguishable from a quiet area, and a quiet
area is a claim about the world.

**North below south is refused; west east of east is honoured.** The first is not a rectangle in any
projection. The second is an ordinary box crossing the antimeridian - a map centred on Fiji has
exactly that - so the longitude test inverts and the width is measured the way the box runs.

**What the public contract has no room for** is as deliberate as what it carries: no exact
coordinate, no accuracy or mocked flag (an accuracy of 4 m beside an approximated point says the
underlying reading was precise, which is information about the truth sitting next to the value meant
to hide it), no author - there is no public profile, and no author field also stops this surface
linking one person's places together - and no route to the media, because the file is safe to serve
but a public media surface needs a way to report what it shows (I-14).

Indexes exist now that there is a query to shape them (A-04): both filtered, to published places and
to public Moments, because most rows in both tables are neither and an unfiltered index is paid for
on every write. Still no `geography` column - a rectangle over two decimal columns is a range seek.

### What this part got wrong, and how long each took to see

**Seventeen passing tests tested none of it.** The first `GlobeEndpointTests` was green and every box
in it was wide enough to hold both coordinates, so all seventeen would have passed against a query
filtering on the real location. Fixed by two tests with a box about 220 m across - one around the
capture asserting absence, one around the published point asserting presence - and then verified by
introducing the leak on purpose and watching exactly those two fail.

**A cast in a projection is a cast in SQL.** A test helper read the stored point as
`(decimal?)location.PublicLatitude`, which EF translates to `CAST(... AS decimal(18,2))`, losing the
third decimal place on every read. The symptom was a published point 1,720 m from its capture
against a bound of 1,080 m. Most of a day went into the write path on that evidence - two EF
configurations tried, a 200,000-sample model of the projector built to find a worst case that did not
exist - before `SELECT TOP 5 PublicLatitude FROM MomentLocations` showed `23.757`, correct all along.
The production change made on the wrong diagnosis was reverted. Read the storage before accusing the
writer.

**Four start-up tests broke three unrelated ones**, with `The logger is already frozen`. The new test
class had been written outside `ApiIntegrationCollection`, so it built hosts in parallel with the
collection - which is exactly what that collection exists to prevent, as its own documentation says.
One attribute.

### Still owed after part 3

**Clustering, which is the next part and the reason a whole-world view is currently refused**
(G-01). Closed by part 4 below. It is also where the hand-written SQL A-04 anticipated may finally
be needed, because an aggregate is the whole query rather than a filter on one, and where a
`geography` column might first earn its place - neither of which turned out to be true.

**No pagination.** A dense box returns the hundred newest and says it was truncated; there is no way
to ask for the next hundred. Cursor pagination is specified for the feed (FD-02) and the same
mechanism should serve here, which is an argument for building it once, later, rather than twice.

**No filters.** G-01 names filters alongside clustering and there are none - not by time, not by
media, not by anything.

**No favourite, comment, report, block or hide** (G-02), which is the half of the public surface that
makes it governable rather than merely visible.

**It is not shippable, and the gap is policy rather than code.** Nothing applies a home radius
(I-16), protects sensitive locations beyond a radius (I-09, S-06), or enforces a moderation policy
(I-14). The query is complete and tested; a public surface without those three is a prototype. They
stopped being deferrable at this part rather than an earlier one.

**No backfill, now or ever.** Places that published before today have no point, and places that have
only ever been private must not acquire one: a point is derived from the secret, so a backfill would
publish an approximation of every place the product has recorded. They are published one at a time,
when something at them is made public.

**Rotation is defined but not exercised.** D-73 says what a rotation means - new publications only,
stored points untouched - and nothing has rotated a key, so the claim rests on the code reading the
value once at start-up rather than on a test of the operation. It is worth a rehearsal before
release, alongside the other operational drills owed in O-05.

**A video's track rotation and the remaining Phase 8 blockers are untouched**, the latter being
decisions rather than code: the home-radius default (I-16), sensitive locations beyond a radius
(I-09, S-06), and the moderation policy that G-02's Report and Block are enforced against (I-14).
None of them blocked the coordinate. All of them block a public surface, which is what the next part
builds - so they stop being deferrable at that point rather than this one.

### Globe's clusters, added 2026-12-14 (part 4)

**Status: complete, and it closes the gap part 3 left.** `GET /api/v1/globe/clusters?south=&north=&west=&east=&zoom=`
returns how many public Moments are in each cell of a lattice over the requested area, with the
centroid of each cell's published points. Any box on Earth is allowed, including the whole world,
which is the box the Moment query refuses outright.

**Clustering is the operation D-72 was written about, and the first job of this part was to
establish that it is safe** (D-75). A cluster renders at the mean of the points inside it, and the
mean of repeated samples of one truth converges on that truth - which is exactly what a point per
Moment would have supplied. Keyed on the place, the points in a cell belong to distinct places and
each was computed once and frozen, so the mean is of distinct values rather than of samples. At its
strongest: **every average this grid computes is one an observer could already compute from the
point query's own responses**, because the points it averages are the points that query returns.
Clustering grants no capability the surface did not already grant.

The residual is written down rather than claimed away. An anchor belongs to one user (D-49), so two
people whose homes are the same house publish two independent points about one truth, and the mean
of two carries 1/root-2 of the error of one - about 700 m. It needs an observer who knows the two
anchors are the same house, and it is available from the point query with no clustering at all. A
popular venue converges further as more people publish there, which is the one case where
converging is harmless. `GlobeGrid` is therefore the file that would *become* the leak if the public
point ever went back to being per-Moment, and says so in its own first paragraph.

### The five decisions under the geometry

**A lattice fixed to the world, not distance-based clustering and not one fixed to the request.**
Supercluster-style agglomeration depends on the order points arrive and on which points are in the
set, so panning by a pixel reshuffles the clusters and two people looking at one city see different
ones. A lattice anchored at the south-west corner of the world gives one answer per cell per zoom,
for everybody. Anchoring it to the box - to make cells square on screen at the box's own latitude,
say - would be a different lattice on every pan, which is the same defect wearing a grid's clothes.

**The zoom range is derived from the published coordinate's own precision rather than chosen.** A
cell at the finest zoom is still wider than the step between two published coordinates; one zoom
finer is not, and below that point every cell holds at most one distinct published value - so the
count is "how many Moments at this one place" and the centroid is that place's point, which the
point query already returns with the Moments attached. `MaxZoom` is computed from
`PublicCoordinate.DecimalPlaces`, so publishing to four places one day moves it without anybody
remembering the two were related. It is 17 today, where a cell is about 152 m.

**The cluster query brakes on the question; the Moment query brakes on the answer.** "How many
public Moments are in this box?" is only answerable by looking, so that one returns a capped page and
admits it was cut. "How many cells does this box touch at this zoom?" is arithmetic on the request,
so a request covering more than 1,024 cells is refused before the database is touched and every
other request is answered in full. **There is no `truncated` flag on a cluster response and its
absence is a promise** - every cell with anything in it is returned. Returning the thousand largest
clusters instead would understate every sparse corner of the view, which is the same lie as a
truncated list. The world is available up to zoom 4, a 32 by 16 lattice.

**The two limits overlap by construction, and a test asserts it.** Every box the Moment query
accepts can be clustered at some zoom, every box it refuses can be clustered at some zoom, and the
widest box it accepts still clusters down to zoom 9 - cells of about 39 km, a useful map rather than
a formality. Had the two rules left a gap, a client would have found a zoom at which the map simply
stopped.

**Cells are square in degrees, which is not square on a Mercator screen** - about 1.7 times taller
than wide in London, worse further north. The exact Mercator lattice needs a logarithm and a tangent
per row inside a `GROUP BY`, and a client cannot reproduce its cell edges from a response without
repeating that arithmetic in the same precision. Each cluster carries its cell's bounds, so a client
that wants square markers draws them square at the centroid.

**What a cluster carries:** the centroid, the count of Moments, and the cell - indices, which are a
key that survives a pan, and bounds, which are the rectangle to ask about next. No author, and no
count of places: a place is one person's notion of one of their own haunts, so counting places would
begin to describe who is in a cell rather than what is.

**The span limit moved out of `GlobeBounds.Create` into `GlobeService.ListAsync`.** It was never a
property of a rectangle - it was a property of the one query that had to answer without clustering.
There are two things that ask about boxes now, and a cell's own bounds are a rectangle too, 180
degrees wide at the coarsest zoom, which a span-checking constructor would have refused to describe.

**EF Core, including for the aggregate, which A-04 expected to be where SQL started.** The generated
`GROUP BY FLOOR(...)` over the filtered index is the plan hand-written SQL would have asked for, and
a string would have moved the lattice's arithmetic out of C# - where `GlobeGrid` defines it once and
the domain tests check it - into a place where the two definitions could drift apart silently. No
`geography` column either, for the fourth phase running. SQL will earn its place at a stored
aggregate that avoids scanning the box at all.

### What this part got wrong

**The divisor was converted to the column's type, and every cluster landed in the wrong
hemisphere.** Passed as an ordinary captured variable, the cell size reached SQL Server as
`DECLARE @size decimal(6,3)` - typed from the column it was divided into - so the finest grid's
0.001373 was stored in it as 0.001. The query ran, the plan was correct, the centroids were correct,
and the cell indices were off by a factor of 1.37: a Moment at 121 W was reported in a cell at
99 W. Fixed with `EF.Constant`, which inlines the size as a literal of its own scale and keeps the
whole computation in exact decimal arithmetic.

**It is the same trap as part 3's, from the other side.** There, a cast in a projection became a
cast in SQL and silently dropped a decimal place; here, a parameter inherited a column's mapping and
silently rounded one away. Both times the value was wrong and nothing failed. The difference is that
this one was caught in minutes rather than a day, because the test that caught it asserts the
database's cell assignment against the domain grid's - so the failure named both numbers side by
side instead of leaving a distance to be explained.

**A test asserted an empty response over a tenth of a degree, and passed until it did not.** The
suite's coordinates are random within one stretch of ocean and the test database persists between
runs, so a box that size eventually contains a stranger's published point - which is the same defect
the markers elsewhere in this class exist to prevent, and a cluster carries no marker to filter on.
Replaced by a test that captures a public, a private and an Earth Mate Moment at one place and
asserts the cell counts exactly one, which is a stronger claim and does not care who else is on the
map.

### How the privacy properties were verified

Both leaks were introduced on purpose and the failures counted:

| Leak introduced | Tests that failed |
|---|---|
| Cells assigned and centroids averaged from `MomentLocation.Latitude` | `APublicMomentIsCountedInTheCellOfItsPublishedPoint`, `ManyMomentsAtOnePlaceAreOneClusterStandingOnOnePoint`, `TheExactCoordinateNeverAppearsInAClusterResponse` |
| Bounds compared against `MomentLocation.Latitude` | the four coordinate tests, plus two whose premises stop holding |

The second row is the shared filter, so it fails part 3's two tests as well as part 4's. Worth
noting what the first row does *not* break: a cell drawn around a capture still counts nothing,
because the filter was still correct and the row was never selected. The filter and the projection
are different leaks and are tested separately.

### Still owed after part 4

**No filters, which is the other half of what G-01 names.** Not by time, not by media, not by
anything - on either endpoint.

**No pagination**, unchanged from part 3. A dense box returns the hundred newest Moments and says it
was truncated; clustering now gives a client somewhere useful to go instead, but not a next page.

**No stored aggregate.** A whole-world cluster request scans every published row inside the box,
which at zoom 4 is every public Moment there is. The answer is small and the scan is on a filtered
index, so it is acceptable now and will not be at a million rows. That is the change hand-written
SQL is for.

**The mobile Globe screen is still the Phase 8 placeholder.** Both queries exist, are tested over
the real host, and are published in the OpenAPI document; nothing draws them. The map is the next
part.

**It is still not shippable, and the gap is still policy rather than code** - the home radius (I-16),
sensitive locations beyond a radius (I-09, S-06), and the moderation policy that G-02's Report and
Block are enforced against (I-14). Part 3 said these stopped being deferrable at the point a public
surface existed. They have not moved, and clustering makes the surface wider rather than safer - not
by publishing anything more precise, but by making the world cheap to sweep. Before this part,
finding the inhabited corners of the map meant about thirteen hundred ten-degree requests. It is now
one request at zoom 4 and a handful more to narrow down, after which the point query gives up the
published points as it always did. Nothing new is disclosed; everything is easier to find, which is
what a discovery surface is for and exactly why the policies above have to exist before it ships.

**No favourite, comment, report, block or hide** (G-02), unchanged.

**A video's track rotation**, unchanged.

### The Globe map, added 2026-12-14 (part 5)

**Status: Globe draws.** The tab that held a placeholder since Phase 8 opened is now a map of the
public surface: a world view of counts, a close view of places, and one rule that decides which of
them the user is looking at.

| Piece | What it is |
|---|---|
| `GlobeArea` | the camera as a rectangle - wrap-aware longitude, latitude clamped to Web Mercator, and the two questions a rectangle has to answer: is it drawable, and will the Moment query accept it |
| `GlobeLattice` | the client's copy of the server's grid: cell sizes, cell counts, and the zoom to ask for given a camera |
| `globe_models.dart` | the public contract, read tolerantly, plus `PublicPlace.group` - the grouping that turns a list of Moments into a list of places |
| `GlobeApi` | two calls, one per endpoint |
| `globe_providers.dart` | the camera selection with its settle delay, and the provider that decides which query to ask |
| `GlobeMap` | circles for places, banded bubbles for counts, tap to open or to zoom |
| `PublicPlaceSheet` | what is at a place, and what the coordinate does and does not mean |
| `GlobeScreen` | the map, and the strip that says what is being shown |

### The query the app asks is decided by an answer, not by the zoom

**The cluster query is asked first, always.** Its total says how many public Moments are in view, and
only when that total fits in one Moment response - and the box is narrow enough for the Moment query
to accept at all - does the app ask for the Moments themselves.

The obvious design is a zoom threshold: counts above zoom *n*, Moments below it. It is wrong for a
reason the data makes plain. A city block at street zoom can hold four hundred public Moments and a
county at the same zoom can hold none; a threshold asks for Moments in the first case and is given a
hundred of them with a flag saying so. **Globe never draws a partial map**, so that flag would have
to be handled anyway - and handling it means falling back to counts after a wasted round trip, which
is the design below arrived at late instead of first.

The cost is one extra request in the sparse case, against an endpoint built to be cheap: a count per
cell over a filtered index, capped at 1,024 cells. The benefit is that the app never asks a question
whose answer it will have to throw away, and never shows some of the Moments in an area as though
they were all of them.

**The truncated flag is still honoured, as a net under the app's own arithmetic.** If a Moment
response comes back truncated when the counts said it would fit, the app's copy of the server's cap
is wrong - and the right behaviour is to draw the complete thing rather than the incomplete one that
looks finished. A test holds that path.

### Nothing on this surface is drawn as a point

Every coordinate Globe has is an approximation: a place's published point, up to about a kilometre
from where anything happened, or a centroid of several such points, which is not a location at all.

**A place is drawn as a circle of 1,080 m with a small marker at its centre** - deliberately the GPS
accuracy idiom, which users already read as "somewhere in here". `useRadiusInMeter: true`, so the
circle is a kilometre on the ground at every zoom: it looks like a dot from orbit and fills the
screen at street level, which is exactly when a user would otherwise start reading the marker as an
address. The radius is the offset disc plus the slack that rounding to three decimal places adds, so
the drawn circle is never smaller than the real uncertainty.

**A cluster is drawn as a banded bubble and no circle.** A radius proportional to the count would
claim a precision the eye cannot read - nobody tells 60 from 70 by area - and would make a popular
city a circle covering the screen. Four bands, and a label rounded to a magnitude past a thousand.
No circle, because a centroid has no radius that would mean anything.

**Tapping a cluster moves the camera to that cell's own bounds**, which is the one movement that
answers the question a count raises without pretending to know where in the cell anything is.

### What the screen says it is showing

A strip along the bottom, in every state, carrying two things: what the request is doing, and what
the figures mean. A sparse view counts Moments and places separately, because they differ and the
difference is D-72 at the surface - forty Moments at one café are one circle, and a user told only
"forty Moments" would look for the other thirty-nine. The approximation notice is present in every
state including the first, before any figure it will later show.

The sheet behind a place says the same thing in full before it lists anything, names no author
because the contract carries none, and says a photograph exists while offering no way to open it -
because a blank space where a photograph should be invites a bug report, and this is not a bug
(I-14).

### Three fixes this part made to code it did not write

**Two files moved out of `features/tracking/`**, because Globe needed them and a feature reaching
into another feature's `presentation/` is the import that makes a layering rule decorative:
`map_tiles.dart` to `core/map/`, and `tracking_formats.dart` to `core/formatting/app_formats.dart`
with `TrackingFormats` renamed to `AppFormats` across 52 references. The formats file had already
been reached across for by `diagnostics_screen.dart`, so the boundary was already broken.

**The tile chrome was extracted to `core/map/map_chrome.dart`** - `TileFailureTracker`, the
attribution badge, the failure banner, the offline panel, and `isOfflineFailure` - which took 197
lines out of `journey_map.dart` and gave the two maps one answer to "the tiles are not loading"
rather than two that would drift.

**Riverpod's automatic retry is off for `globeViewProvider`.** The default retries a failed provider
on an exponential curve; here that means every device looking at a failed Globe retrying a public,
unauthenticated, read-everyone's-data endpoint in step, which is the herd a rate limit exists to
stop. Panning the map refetches anyway, so the screen already has a retry the user can see.

### What this part got wrong

**The map published a camera the map was about to leave.** `onMapReady` fired before `flutter_map`
applied `initialCameraFit`, so the first area published was the pre-fit camera and the fitted one
arrived a frame later as a movement - two requests on opening the tab, the first for somewhere
nobody was looking. The first camera the widget reports is now the first *position*, not the ready
callback.

**A test caught the retry timer rather than the retry.** The failure tests ended with a pending
timer, which is how Riverpod's automatic retry announces itself; `retry: null` does not switch it off
(null means "unspecified" and falls through to the container default) and the fix is a callback that
returns no delay. The behaviour it exposed was worth changing on its own merits, which is the second
time in this phase that a test complaining about something small has named something real.

**An error reached the screen as a loading state carrying an error**, so a type test on `AsyncError`
showed "Looking for public Moments" over a request that had already failed. Keying on `hasError`
fixes it and is better anyway: a retry in flight now keeps showing the failure rather than flickering
back to "looking" and returning to it.

### The lattice is defined twice, and the two definitions were checked against each other

`GlobeLattice` in Dart and `GlobeGrid` in C# compute the same cell indices and the same cell counts,
and nothing in either codebase would notice if they stopped agreeing - a client asking a zoom the
server refuses is an empty map with no explanation.

So they were compared directly. A throwaway Dart test emitted 404 camera rectangles with the zoom
the client would ask for and the cell count it computed; a throwaway xUnit test fed the same
rectangles to `GlobeBounds.Create` and `GlobeGrid.CellsWithin`. **Every count matched exactly, every
rectangle was accepted, and none exceeded the 1,024-cell cap** - so no view the client can reach asks
a question the server refuses. Breaking the Dart cell size on purpose failed the cross-check, which
is how it is known to have teeth. Both throwaway tests were then deleted: the check is a proof about
today's arithmetic, not a test that could run in either suite.

### Verification

- `flutter analyze` - "No issues found!"
- `flutter test` - **603 passed, 0 failures** (531 before this part, 72 new)
- `flutter test test/features/globe` run three further times - 72 each time
- `dotnet build MomentPath.slnx` - 0 warnings, 0 errors; `dotnet test MomentPath.slnx` - 939 passed
- The cross-check above, and its deliberate break

One existing test changed: `navigation_state_test.dart` asserted the Globe placeholder's "Nothing to
discover yet". It now asserts that the Moment/Path screen is gone, which is what that test is
actually about - Globe is a live map now and what it says depends on what its request did.

### Still owed after part 5

**No filters and no pagination**, unchanged from part 4. The map now gives a dense box somewhere to
go - zoom in on a number - which is not the same as a next page.

**No stored aggregate**, unchanged. A whole-world cluster request still scans every published row in
the box.

**The map does not say when a count is stale.** Pan away and back and the figures are refetched;
stay still and they are not. For a discovery surface that is right, and the day Globe has to show
something closer to live it will need more than a settle delay.

**Nothing on this surface can be reported, hidden or blocked** (G-02, I-14). The sheet names what a
Moment is and offers no action on it, which is honest and is not enough.

**No media.** A public photograph is reported as existing and cannot be opened. That is deliberate
until there is a moderation policy to open it under, and it is the most visible hole in the surface.

**It is still not shippable, and the gap is still policy rather than code** - the home radius (I-16),
sensitive locations (I-09, S-06), and the moderation policy (I-14). Part 4 noted that clustering made
the world cheap to sweep without disclosing anything new. A map that draws it makes the sweep
pleasant, which is the point of the feature and the reason those three cannot be deferred past it.

### Your Moment on a map, added 2026-12-14 (part 6)

**Status: the folded Phase 7 exists.** This phase owns two maps, and the second one is now built -
the user's own Moments, pinned where they actually happened. Your Moment has a List/Map toggle, and
the map is drawn entirely from the device's own database.

| Piece | What it is |
|---|---|
| `core/geo/geo.dart` | the haversine, moved out of `features/tracking/domain/` - a second feature had been reaching across for it since Phase 5 |
| `CapturedPlace` | the device replaying D-49's anchor rule over its own rows, so captures group into places without asking the server |
| `MomentDao.watchAll` | every row, no limit, for the map |
| `capturedPlacesProvider` | the grouped places, live over the same table the list reads |
| `MomentMap` | pins at the real coordinate, accuracy circles, upload state on the marker |
| `CapturedPlaceSheet` | what is at one of your own places, opened when a pin holds more than one |
| `MomentTile` | the list's row, made public so the sheet shows the same row the list does |

### The whole design is one contrast, held by a test

**`MomentMap` is the deliberate inverse of `GlobeMap`, and every difference has the same cause.**
Globe draws other people's Moments and so may not draw a coordinate as a point; this draws the
user's own, to the user, so it draws them exactly. An approximation here would be a privacy measure
protecting somebody from themselves.

| | Globe | Your Moment |
|---|---|---|
| the point | published, ~1 km off, frozen (A-02, D-72) | the GPS fix, exact |
| the circle | a constant 1,080 m: the uncertainty the scheme manufactures | the fix's own accuracy, which varies per capture |
| the marker | never a pin; a count or a circle's centre | a pin, because here a pin is true |
| offline | no backdrop **and** no Moments | no backdrop; the Moments are in SQLite |
| moving the camera | a request, debounced | nothing at all |

The two maps share a tile source, a failure tracker, an attribution badge and an offline panel, so
the shared code will keep growing - which is exactly why `moment_map_test.dart` has a group called
"the opposite of Globe" that asserts each row of that table. One test checks the drawn radii are the
two fixes' own accuracies **and** that neither is `PublicPlace.publishedErrorMeters`, which is the
specific way these two could silently become one map.

### What the grouping is, and what it is not

A pin holds a place, not a Moment, because the free tier is two media per place and the ceiling is
five (D-49) - Moments *are* clustered at a handful of coordinates by design, and a user's café would
otherwise be five markers within a few metres, overlapping into something that looks like one pin
and cannot be tapped apart.

`CapturedPlace.group` walks the captures **oldest first** and seeds a place from each capture that
is not already near one, which is the server's own algorithm: the first capture creates the anchor
and the anchor never moves. A grouping seeded from the newest capture would have pinned places where
the server's anchors are not, with both inside a hundred metres of the truth and neither agreeing
with the other. A capture inside two radii joins the **nearer** place, so the grouping depends on
where the capture was rather than on which anchor happens to be earlier in a list.

**It is for drawing and nothing else, and the file says so twice.** The server matches a fix against
anchors in the nine grid cells around it and then by distance, so a capture near a cell boundary can
group differently there than here; and this device holds only what this device captured, so a place
filled from another phone is a place this map does not know is full. Every allowance question still
goes to `GET /moments/allowance`, which is the authority (M-02).

### Three smaller decisions

**The map loads every row, with no limit.** A list may show the fifty most recent and stop, because
a list is scrolled and the user can see there is more below. A map has no scroll bar: a limit there
would leave places off with no way to tell the gap was a limit rather than a year spent at home. The
cost is one row per Moment in memory, and the fix if that ever stops being acceptable is a bounds
query against the camera - the shape Globe already uses, which is the reason it is worth recognising
here rather than reaching for a limit.

**Upload state is on the pin.** A refusal colours it with the error colour, a pending upload with the
tertiary, and the semantics label says which - because the map is the one surface where a user is
hunting for a particular Moment rather than reading a list of them, and M-08's rule that pending data
never looks delivered has to hold there too.

**The view choice is widget state, not a provider.** The Moment/Path choice one level up survives
leaving the product area because the approved structure requires it; this is a preference about one
panel, and a panel whose own state outlived the screen would surprise a user returning to the list
they left.

### What this part got wrong

**A user whose Moments were all at one place saw the Atlantic.** The map fitted the camera to its
places, and a fit over a single coordinate is a fit over a rectangle of zero size - it moves nothing,
so the camera stayed on `initialCenter`, which the first version set only for the no-places case: the
null island. No error, no empty state, just an empty ocean. One place is now centred rather than
fitted, and the centre is always the answer.

**The first regression test for it guarded nothing.** Written against what was drawn, it passed in
both states, because in a test with a fixed 400x600 box the markers are on screen regardless of where
the camera opened. It now asserts `MapOptions.initialCenter` directly, and reintroducing the bug fails
it - which is how it is known to be a test rather than a decoration. The panel tests caught the bug;
the widget test had to be rewritten to be able to.

**One failing assertion read as eleven broken tests.** `panelTest` unmounts the widget tree so a
drift stream's close timer has a frame to fire in. It did that *after* the body, so a test that threw
never unmounted, the next test inherited a pending timer, and every test after it reported "did not
complete" - eight minutes of stall for one wrong finder. The unmount is now in a `finally`.

**`pumpAndSettle` does not return once a map is in the tree.** The tile layer keeps scheduling frames
for tiles a test will never be given, so "settled" is a state the tree never reaches and the call
sits there until its ten-minute timeout. The map group waits out a fixed 400 ms for the sheet's
transition instead, with the reason written where the next person will hit it.

### Verification

- `flutter analyze` - "No issues found!"
- `flutter test` - **639 passed, 0 failures** (603 before this part, 36 new)
- `flutter test test/features/moments test/features/globe` run twice more - 310 each time
- The single-place bug reintroduced on purpose, to confirm its test now fails

### Still owed after part 6

**The owner cannot see what Globe published about them** (I-39). This is the gap worth naming first. A
public place's sheet says that Globe shows an approximated point up to a kilometre away; it cannot
show *where*, because the published point comes from `HMAC(serverSecret, locationId)`, the key is
deliberately not on the phone (D-73), and `MomentResponse` has no field for it. The owner is
unambiguously entitled to that figure - it is derived from their own coordinate and shown to
strangers - and the natural next part is the server reporting it and this map drawing both circles at
once, which would teach A-02 better than any settings screen could.

**The map has no filters and no time window**, while the list has neither either. Every Moment ever
captured is drawn at once, which is right for a thousand and wrong for twenty thousand.

**A place filled from another phone looks empty here** (I-40), because the grouping sees only this
device's rows. The list has the same limit and has had it since Phase 5; a map makes it more visible, because
a gap on a map reads as "I was never there".

**Globe's filters, pagination and stored aggregate**, unchanged from part 5.

**Public media, moderation, the home radius and sensitive locations** (I-14, I-16, I-09, S-06),
unchanged and still the reason the public half is not shippable.

### What Globe published, told to the owner, added 2026-12-14 (part 7)

**Status: I-39 is closed.** The person a published point was derived from can now see it. Your
Moment's map draws two circles for a public place - where the user was, and where Globe tells
everybody else they were - with a line between them.

| Side | What changed |
|---|---|
| Contract | `PublicPointResponse` (latitude, longitude, radiusMeters, publishedAt), carried as `publicPoint` on the owner's `MomentResponse` |
| Store | `MomentStore` includes `Location` on the detail and list queries |
| Controller | `ToPublicPoint`, which reports the place's point whenever it has one |
| Device schema | schema 5: `public_latitude`, `public_longitude`, `public_published_at`, additive and nullable |
| Device | `PublicPoint` on the contract, the point threaded through both write-back paths, `CapturedPlace.publicPoint` and `publishedOffsetMeters`, the second circle and the offset line on `MomentMap`, and four different sentences in `CapturedPlaceSheet` |
| Shared | `core/privacy/published_coordinate.dart` - two features now need the published error, so it moved out of Globe's domain |

### Why this is a disclosure and not a leak

Every other place in this product where an approximated coordinate sits beside the exact one would
be the breach A-01 exists to prevent. Here the recipient is **the person both numbers describe**,
and the pair is the answer to a question only they can ask: *what did you tell everybody else?*

A user who cannot see what was published cannot judge whether to publish again. That is the whole
argument, and it is why the figure the sheet shows is the **actual offset for this place** rather
than "up to a kilometre" - the actual number is the one nobody but the owner can ever be given.

### Two circles explain A-02 better than any settings screen could

The small circle is the fix's own accuracy, usually a few metres. The large one is 1,080 m, centred
up to a kilometre away. **At street zoom they do not overlap at all**, so a user can see that the
approximation is an approximation rather than a rounding - and the line between them is what makes
the pairing legible once two places are within a kilometre of each other, which is exactly the scale
this feature operates at.

The camera opens on both. A fit over the places alone would open with half the explanation off the
edge of the screen, which is the sort of thing that makes a feature look broken rather than subtle.

### "Is public" and "has published" are different questions

A place publishes the first time anything at it becomes public and **never un-publishes** (D-73). So
a place can be entirely private today and still be on Globe, and that is the case its owner would
most want to be told about. The sheet therefore has four cases and three sentences:

| State | What it says |
|---|---|
| never published | nothing at all - most places, and a notice on each would be noise |
| public, point not yet known | *that* an approximation is published, not where |
| public, point known | where, and how far it is from the truth |
| private now, published before | that the point did not go with the withdrawal, and never will |

### The one field that is never written as null

`applyServerState` sets every column from the server's answer **including its nulls**, because a
caption or a file the owner deleted has to come back as absent - that rule was written in Phase 5
and is load-bearing. The published point is the single exception. It cannot be deleted, so "the
server did not mention one" means the place has never published; writing null would be the app
forgetting a disclosure that still stands. Both write-back paths use `Value.absent()`, and two tests
hold the sequences that would otherwise lose it.

### What this part got wrong, and what it found

**Nothing in the implementation, which is worth saying plainly** - the migration bound was written
correctly the first time *because* schema 4 got it wrong, and removing it on purpose fails five
tests. The two problems were both in tests.

**A new test flaked on the shared test database.** `WhatTheOwnerIsToldIsExactlyWhatGlobeShows`
captured at the same anchor as every other test in its file, so the box it asked Globe about filled
with other runs' published points - past a hundred the query truncates and the test fails having
found nothing wrong. It now captures at a point chosen at random from the whole world, which is a
place nobody else is standing on.

**An older test was already flaking the same way, and this part is how it was noticed.**
`AMediaMomentSaysSoWithoutOfferingAWayToFetchIt` asserted its box held exactly one Moment with
media; two runs that happen to pick points within a tenth of a degree of each other break it. It
failed once in several full-suite runs, which is how a flake of this kind announces itself. Fixed
the way part 4 fixed its sibling: by claiming something about *this* Moment - a unique caption -
rather than about everything in a shared patch of ocean. The suite then ran clean three times.

### Verification

- `dotnet build MomentPath.slnx` - 0 warnings, 0 errors
- `dotnet test MomentPath.slnx` - **947 passed** (939 before, 8 new), run three times after the
  flake fixes, clean each time
- `flutter analyze` - "No issues found!"
- `flutter test` - **673 passed, 0 failures** (639 before, 34 new)
- The leak introduced on purpose, twice: reporting the real coordinate as the published point fails
  both of its guards, and dropping the schema-5 migration bound fails five migration tests

### How the privacy property was verified

| Leak introduced | Tests that failed |
|---|---|
| `ToPublicPoint` reports `location.Latitude` / `.Longitude` | `ThePublicPointIsTheApproximationAndNotTheCapture`, `WhatTheOwnerIsToldIsExactlyWhatGlobeShows` |

Only two of the eight new tests fail on it, and that is by design rather than by weakness: the other
six assert things that stay true of a leaked coordinate - every Moment at one place still reports
the same point, two places still differ, and a withdrawn Moment still reports one. **The two that do
fail are shaped differently from each other**, which is the part worth keeping. The first asks
whether the reported point looks like an approximation at all; the second asks whether it is *the*
approximation, by fetching the same place from Globe and comparing. A response that echoed the real
coordinate fails both; one that invented a different approximation would fail only the second.

### Still owed after part 7

**A published point reaches the device only on a server answer.** A Moment captured offline draws no
published circle until its upload is confirmed, and a Moment captured before this build draws none
until something about it is next confirmed. There is no backfill and there cannot be one locally -
the point is the server's to compute - but a "refresh my Moments" sync would close it, and nothing
yet asks the list endpoint for its own sake.

**The published point is not shown in the Moment viewer**, only on the map and in the place sheet. A
user who never opens the map never sees it, which is a reasonable place to stop and not an obviously
right one.

**Globe's filters, pagination and stored aggregate**, unchanged since part 5.

**The device's place grouping is still a second implementation of D-49** (I-40), unchanged.

**Public media, moderation, the home radius and sensitive locations** (I-14, I-16, I-09, S-06),
unchanged, and still the reason the public half is not shippable.

### Globe's filters, and the question a filter cannot ask, added 2026-12-15 (part 8)

**Status: G-01's filters exist, on both endpoints and on the map.** A capture window and a kind of
media narrow what Globe shows. Owed since part 3.

| Side | What changed |
|---|---|
| Domain | `GlobeFilter` (capture window, `PublicMediaFilter`), with `Matches` as the mirror of the SQL |
| Application | `IGlobeStore` and `GlobeService` take the filter on both queries |
| Infrastructure | `GlobeStore.Narrow`, applied inside the one shared predicate |
| Contract | `GlobeMediaFilterDto`; `capturedAfter`, `capturedBefore` and `media` on both endpoints |
| Device domain | `globe_filter.dart` - `GlobeFilter` (what the user chose) and `ResolvedGlobeFilter` (what a request carries) |
| Device state | `globeFilterProvider`, `globeClockProvider`, the filter carried on `GlobeView` |
| Device UI | `GlobeFilterBar` over the map, and four new sentences in the status strip |

### A filter narrows a set; a box narrows a coordinate

That is the whole privacy argument, and it is why this part has no counterpart to the long warning on
`GlobeBounds`. A rectangle is a question *about a position*: a client free to choose the box and have
it tested against the real coordinate halves it forty times and arrives at a home address. Capture
time and media kind are not positions, so no sequence of answers about them converges on anything.

**One thing does change, and it is a disclosure rather than a leak.** Narrow a window until one
Moment survives in a cell and that cell's centroid is exactly one place's published point - at a zoom
where the point query refuses the box outright. The point is public by construction: it is what
`GET /globe/moments` returns for that place, every time. The protection was never that the point is
hard to obtain. It is the kilometre of offset, and no question asked here changes the offset.

**It is safe only because of D-72, and that join is the part worth keeping.** Under A-02 as
originally written - an independent offset per Moment - filters would have been the attack rather
than a feature. A window isolating one Moment at a time at one place yields a fresh independent
sample of the same truth per request, and the cluster query computes the running mean on the
observer's behalf. Part 1 corrected the keying before any filter existed; **this is the first thing
that would have exploited it had it not been corrected.**

### One predicate, because the client's protocol has a hinge

Globe asks for counts first and asks for Moments only when the count says the answer will be
complete. A filter honoured by one query and not the other breaks exactly that: the client decides
from an unfiltered count and then draws a filtered list. So the filter is applied inside
`PublicMomentsIn`, the predicate both queries are already built from, and the controller parses the
query string once for both endpoints.

Introduced the divergence on purpose - the cluster query asking unfiltered - and two tests failed:
`ACountAndAListAgreeUnderOneFilter` and `AFilteredCentroidIsThePlacesPublishedPointAndNotItsCapture`.

### A filter does not buy a wider box

Both brakes are applied before the filter is looked at. "The box is too wide, but I only want the
last hour of it" is refused exactly as the unfiltered request is, for two reasons. A refusal here is
about the shape of the question and never about what the answer would have been - and a limit that
gave way to a narrow enough filter would make the refusal a function of the data, so probing for the
filter that is accepted becomes a way of measuring how busy a box is. The other reason is simpler: a
continent filtered to one day can still hold a hundred thousand Moments.

### Three smaller decisions on the server

**Both window edges are inclusive, as the box is on all four sides.** A Moment on a boundary is shown
in both adjacent windows at worst and is never dropped. Half-open windows tile exactly and lose a
Moment whenever a client computes a boundary a tick out - and a Moment missing from a map is
invisible in a way a Moment shown twice is not.

**A window given the wrong way round is refused, and the journey list is not the precedent.** That
one returns an empty list for the same mistake. The difference is what an empty answer claims: a user
seeing none of their own journeys knows what they have, while an empty Globe says *nothing has been
shared publicly in this part of the world*. This surface already carries a truncation flag because a
misleading emptiness is its characteristic failure.

**No migration.** `IX_Moments_Visibility_CapturedAt` - added in part 2 for the Moment query's
ordering - leads on visibility and then capture time, which is a seek for exactly this range. The
media filter reaches the asset table through its unique index on the Moment. The stored aggregate
Globe will eventually need is still the unfiltered whole-world count.

### On the device: a relative window, fixed once per fetch

The user picks "the past week", not a pair of dates. A discovery map is browsed rather than searched,
and a calendar is the right control for the user's own history, where they are looking for a day they
remember.

A named window is relative, so it is resolved to an instant **once per fetch**, at the top of the
view provider, and both requests are given the same resolved filter. Resolved inside each call, the
Moment request's floor would be a round trip later than the count request's and a Moment captured in
between would fall through the gap; resolved when the chip was tapped, a map left open for an hour
would be asking about the wrong hour.

**That property needed a clock to be testable.** With `DateTime.now()` the two resolutions differ by
microseconds, so the assertion would pass by luck on a fast machine and prove nothing.
`globeClockProvider` lets a test install a clock that moves an hour per read, and resolving twice
then fails deterministically - verified by doing it.

### The filter outlives the screen, because the chips always show it

Part 6 made the Moment/Path view choice widget state, arguing that state outliving its screen
surprises a user who comes back. **The rule behind that argument is not "state must not outlive the
screen" but *state the user cannot see must not*** - and the bar names both halves on every frame,
including when neither is filtering anything. Coming back to a map that still says "Past week" is
being reminded, not surprised.

### What an empty view is allowed to claim

"No public Moments here" is a claim about everybody else's behaviour, and it is false the instant
anything is being filtered out. The strip now has four states rather than two:

| State | What it says |
|---|---|
| empty, unfiltered | nothing is here; zoom out to find the parts of the world that have some |
| empty, filtered | nothing here **matches**, what was asked for, and to change the filters |
| found something, unfiltered | the counts, and what a circle means |
| found something, filtered | the same, and that the figures are filtered |

The way out differs as much as the sentence does: a filtered empty view must not say "zoom out",
which would send a user looking for Moments the filter would hide wherever they went. This is the
truncation flag's discipline applied to the other way this map could lie about a quiet area.

### What this part got wrong

**A second `GlobeScreen` pumped over the first left a Riverpod dispose timer pending**, which fails
the test it is in with a stack trace about timers rather than about anything the test asserted. The
"nothing to clear until something is filtered" test had pumped two screens to compare the two states;
it is now two tests, with the reason written where the next person will do the same thing. The same
trap part 6 hit with the drift stream's close timer, arrived at from the other direction.

**The chips were three semantics nodes each.** `Semantics(label:)` wrapping a row of icon, text and
arrow annotates without replacing, so a screen reader heard "Past week" and two unnamed icons, and
`find.bySemanticsLabel('When: Past week')` found nothing. `excludeSemantics: true` makes each chip one
node that names its dimension - which is what the label was for, since "Past week" alone does not say
what it is a week of.

**One run failed one integration test and the test was never identified.** The output was not
captured and the next seven runs were clean, so there is no honest way to name it after the fact. What
it prompted was an audit of the new tests for the defect this suite keeps producing, and that found one
by construction: the centroid test asserted an exact count over a box twelve degrees wide inside a
window an hour wide, and an hour is a target for a database that accumulates five filter captures per
run scattered over a year. The window is now two ticks wide. The other new assertions name their own
Moment by caption or compare the two endpoints against each other, where a neighbour affects both
sides equally.

**The status strip was given a filter it never read.** Declared, documented, passed in from the screen
and used by nothing, because every sentence that names a filter names the one its *answer* was about -
which the view already carries. Removed, with the reason left in its place so it is not added back.

### Verification

- `dotnet build MomentPath.slnx` - 0 warnings, 0 errors
- `dotnet test MomentPath.slnx` - **977 passed** (947 before this part, 30 new), run four times after
  the window was narrowed, clean each time
- `flutter analyze` - "No issues found!"
- `flutter test` - **714 passed, 0 failures** (673 before, 41 new)
- `flutter test test/features/globe test/features/moments` run twice - 383 each time
- Three faults introduced on purpose and confirmed to fail: the cluster query asking unfiltered, the
  centroid averaging the real coordinate, and the window resolved once per call instead of once per
  fetch

### How the privacy property was verified

| Fault introduced | Tests that failed |
|---|---|
| The cluster query filtered while the Moment query was not | `ACountAndAListAgreeUnderOneFilter`, `AFilteredCentroidIsThePlacesPublishedPointAndNotItsCapture` |
| The centroid averaged `Location.Latitude` rather than `PublicLatitude` | the two cluster tests from parts 4 and 5, **and** `AFilteredCentroidIsThePlacesPublishedPointAndNotItsCapture` |

The new test earns its place by failing on both, which the older cluster tests do not: they assert
things that stay true of a filter applied to one query only. It narrows a window to a single Moment
over a box twelve degrees wide - a box the point query refuses, which is the whole point - and then
asserts the centroid is that place's published point, is more than a metre from the capture, and is
within the published error of it.

### Still owed after part 8

**No pagination**, unchanged since part 3. A dense box returns the hundred newest Moments and says it
was truncated; a filter narrows which hundred and does not add a next page. Cursor pagination is
specified for the feed (FD-02) and the same mechanism should serve here.

**No stored aggregate**, unchanged. A whole-world cluster request still scans every published row in
the box - and the filters do not change where that bites, because the view that will need it is the
unfiltered one.

**The device sends no `capturedBefore`.** The server takes one and is tested on it; nothing in the
product asks "before" of a public map, because a window that ends in the past is a search rather than
a browse. A parameter the app never sends is a parameter nothing on this side holds to anything.

**No filter by anything else**, which is the honest reading of G-01's "filters". Not by text, not by
how busy a place is, and - deliberately - not by author, since there is no public author on this
surface and a filter that grouped a person's places together would be a different disclosure from
publishing any one of them.

**Your Moment's map still has no filters and no time window** (noted in part 6), while Globe now has
both. The two maps are written as inverses of each other (D-77), so the next person to want this will
reasonably expect the same chips there - and the window there should probably be a pair of dates
rather than named windows, for the reason given above.

**A published point reaches the device only on a server answer**, unchanged from part 7.

**Nothing on this surface can be reported, hidden or blocked** (G-02, I-14), and **public media,
moderation, the home radius and sensitive locations** (I-14, I-16, I-09, S-06) are unchanged - still
the reason the public half is not shippable. A filter is not a moderation tool: "text only" hides
every photograph from a user who would rather not see any, which is a preference and not a remedy.

### The device asks what the server knows, added 2026-12-15 (part 9)

**Status: a published point now reaches a device that was never told one.** `MomentRefreshService`
asks `GET /api/v1/moments` for the newest hundred and writes the answer onto rows this device already
holds. Owed since part 7, which named the gap in the same breath as the feature that created it.

| Side | What changed |
|---|---|
| Backend | **Nothing.** The list endpoint already carries the published point, and part 7 already tested it |
| Device service | `moment_refresh_service.dart` - `MomentRefreshService`, `MomentRefreshReport` |
| Device state | `momentRefreshServiceProvider`, `momentRefreshProvider` (kept alive, not retried) |
| Device UI | Pull-to-refresh on Your Moment's list, and one sentence about Moments this device lacks |
| Device API | `MomentsApi.list` acquired its first caller, two months after it was written |

### What the server was already told to do

The first thing this part did was check rather than assume. `MomentStore.ListMomentsAsync` includes
the Moment's place, `ToResponse` maps it the same way for every reader, and
`APublishedPointIsTheSameForTheCaptureTheDetailAndTheList` has compared all three since part 7 -
written, its own comment says, because "the detail and list queries each had to be told to load the
place; a reader that forgot would report 'never published' for a published place". So the server side
of this part was built before the client needed it, and the honest entry in the table above is a
blank.

### Silence is not a deletion, and that rule is first for a reason

The list answers with the newest hundred, so a Moment's absence from the answer means "older than the
hundredth" far more often than it means "deleted". A sync that read silence as a deletion would delete
every Moment past the hundredth for every user who has that many - the most destructive mistake this
feature could contain, and the easiest to write by accident while reconciling two lists. It is pinned
by a test rather than described in a comment, because a comment does not fail.

### A second writer, confined to rows the first has finished with

The refresh touches only rows that are synced, unqueued and unrefused; everything else is counted as
`leftToTheOutbox`. The server naming a Moment this device still thinks is queued means the upload
landed and its confirmation was lost, which the outbox's own retry resolves idempotently (D-66) *and*
clears the queue entry for, which a refresh cannot. The rule also makes the file handling safe by
construction rather than by care: an unsynced row's file is the only copy of it anywhere, and an
unsynced row is never reached.

### A local file is a cache once the server has the bytes

When the server's description of a Moment's file - kind, size, duration - does not match what the row
was last told, the local path is cleared and the bytes are deleted. The alternative is a row carrying
one file's figures and another file's path, which is a viewer confidently showing the photograph its
owner replaced. The comparison is between two of the *server's* own numbers: `mediaByteSize` has
always been the size after the server stripped the metadata (M-06) and has never matched the bytes on
this disk, so what is being asked is "has the server's file changed since this row heard about it".
The row is written before the file is removed, the ordering D-63 settled for the same reason.

### A limitation put in front of the user instead of only in a document

The server knows about Moments this device has no row for - the user's other phone's captures - and
this part counts them rather than inserting them, because a row with no capture behind it changes what
the local table means to every reader of it (I-40). What is new is that the panel says so: "2 Moments
on your account were captured on other devices and are not shown here." On the map especially, an
omission reads as "I was never there", and a number is a smaller lie than a silence.

### One page, once a session, and never in front of the rows

The report carries `olderMomentsNotAskedAbout` when the answer came back full, so the limit of one
page is stated rather than hidden; walking further back by capture time would be a second cursor in a
product that has decided to build one properly for the feed (FD-02), with its own boundary bug to get
right twice. The refresh is a `FutureProvider`, so watching it runs it and `ref.invalidate` is the
whole of pull-to-refresh; it is kept alive, because a request per tab switch is a request nobody asked
for; and it is not retried, because a failure leaves the rows exactly as correct as they were. The
rows are drawn from SQLite on the first frame throughout, which is the promise the panel is built on.

### What this part got wrong

**Watching the refresh from the panel broke a panel test that had nothing to do with refreshing.**
Building the real `MomentsApi` reaches the auth interceptor and the secure storage behind it, which
has no implementation in a widget test - so one test failed with `MissingPluginException`, and only
one: whichever happened to pump long enough for the token read to land. A panel test has no business
on a network, so `pumpPanel` now overrides the API in every test, with the reason written on the
field. A failure that appears in one arbitrary test is worse than one that appears in all of them.

**`AsyncValue.valueOrNull` does not exist**, which the analyzer said and the first write of
`_buildAccountNotice` assumed. `.value` is the one that returns null rather than throwing.

**The empty state was not scrollable, so the pull was refused in the one state that most needs it.**
A user with nothing on this device is the user most likely to pull - signed in on a new phone, waiting
for their Moments - and `EmptyView` on its own gives `RefreshIndicator` nothing to overscroll. It now
sits in a `ListView` with `AlwaysScrollableScrollPhysics`, and the fault was introduced on purpose to
confirm two tests catch it.

**The report had a convenience getter nothing read**, which is part 8's dead-state mistake in a
different costume. `changedSomething` was asserted by two tests and read by nothing, and it could not
become useful: the list is a stream and redraws itself, so no screen needs to be told that something
changed. Removed. The four counters stayed, because each is a statement about what the refresh did
*not* do, and the class now says plainly that only one of them reaches a user.

### Verification

- `dotnet build MomentPath.slnx` - 0 warnings, 0 errors
- `dotnet test MomentPath.slnx` - **977 passed** (unchanged; this part changed no backend code)
- `flutter analyze` - "No issues found!"
- `flutter test` - **742 passed, 0 failures** (714 before, 28 new)
- `flutter test test/features/moments` - 298, run after each fault was reverted
- Three faults introduced on purpose and confirmed to fail: the refresh writing over the outbox's
  rows, the local file trusted whatever the server says, and the empty state made unscrollable

### How the destructive cases were verified

| Fault introduced | Tests that failed |
|---|---|
| The guard removed, so queued and refused rows were written over | `a queued Moment is left to the outbox, even when the server names it`, `a refused Moment keeps its refusal and its text` |
| `_pathToKeep` returning the local path whatever the server described | `a file replaced on another device is dropped rather than shown`, `a video whose length differs is a different video` |
| `EmptyView` outside a scroll view | `a pull works with nothing on the device at all`, `a pull that fails says so, where the silent one does not` |

The fourth rule - that silence is never a deletion - is asserted directly rather than by fault
injection, because the fault that would break it is the absence of code rather than a line of it: the
test captures a Moment, syncs it, has the server answer with nothing, and requires the row and its
caption and its sync time to be exactly as they were.

### Still owed after part 9

**A Moment on the account that this device never captured is still not shown** (I-40). It is now
counted and named to the user, which makes the gap visible without closing it. Inserting such rows is
the decision, and it is a decision about what the local table means rather than about a line of code.

**No second page.** One hundred Moments, newest first, and a flag when there were as many as that.
The same pagination FD-02 owes the feed.

**A refresh is the only thing that backfills, and it runs once a session.** A Moment whose place
publishes while the app is open still shows nothing until the next launch or the next pull. A push or
a periodic sync would close that, and neither exists.

**Nothing reconciles a deletion made on another device.** A Moment deleted elsewhere stays on this
phone until the server is asked about it specifically, because silence cannot be read as a deletion
from a capped list. Closing that needs the server to say what was deleted, which is a contract change.

**Your Moment's map still has no filters and no time window** (I-41), **the device still sends no
`capturedBefore`** to Globe, and **no stored aggregate** exists - all unchanged from part 8.

**Public media, moderation, the home radius and sensitive locations** (I-14, I-16, I-09, S-06),
unchanged, and still the reason the public half is not shippable.

### The decision moves next to its consequence, added 2026-12-16 (part 10)

**Status: the viewer now says what Globe published about this place, and asks once before the one
act on the screen that has no undo.** Parts 6 and 7 explained the published point thoroughly - on a
map, and in a place sheet reached from a map. The control that publishes a Moment is on the viewer,
which a user can reach, use and leave without ever opening either.

| Side | What changed |
|---|---|
| Backend | **Nothing.** The fields were already on the row; part 7 put them there |
| Device domain | `published_disclosure.dart` - `PublishedDisclosure`, its four states, `offsetMeters`, `wouldPublishForTheFirstTime` |
| Device UI | `_Published` on the viewer, and a confirmation on the first public share of a place |
| Device UI | The capture screen's visibility note, which had become false for `public` |

### Four states, because two of them are the ones a reader calls impossible

`PublishedDisclosure.of` sorts a row into never published, public with no point yet, public with a
point, or private with a point. The middle one is a Moment captured offline or captured before the
field existed: the device is only ever *told* a published point and cannot derive one, because the
key is deliberately not on the phone (D-73, D-80), so "published, and this device has not been told
where" is a real state and must not be rendered as the silence that means "nothing is published".
The last one is the state a user is most likely to be wrong about - a place never un-publishes, so
making a Moment private withdraws the Moment and not the disclosure. That is the screen's single
most useful sentence: *This place is still on Globe.*

### The figure, not the bound

A stranger can infer "up to about a kilometre". The owner is told 739 m, because the distance is
between two numbers the owner already holds and so reveals nothing to anybody else - the argument
D-78 made for showing the point at all, applied to the one number that makes the guarantee
checkable. No coordinate is printed as digits in any of the four states, which has its own test: a
screenshot of this screen is a share, and an approximated coordinate is still a coordinate.

### The question is asked of the point, not of the visibility

A place acquires its point the first time something there becomes public and never loses it (D-72,
D-73), so the first public Moment at a place is permanent and the second discloses nothing new.
Asking every time would train the user to dismiss the question that mattered, so the predicate is
"does this row have a point". Where this device's knowledge is stale - a place another phone
published at, before a refresh brings the point (I-40) - it over-warns, which is the direction worth
erring in.

The dialog names the two permanent things and the one reversible thing: the place gets a point, the
point never moves or goes away even if the Moment is made private or deleted, and who can see this
Moment is still the user's to change at any time. The third line is pinned by a test, because a
warning that reads as "this is forever" when the *Moment* is not forever would stop a user doing
something they are allowed to undo. Unsharing is never confirmed at all (I-34).

### A false sentence found above the other publish control

Reading the capture screen in order to write I-43 turned up copy that had quietly stopped being
true: "Sharing surfaces arrive in a later phase. Until then, Earth Mate and Public Moments are
stored with that setting but are still only visible to you." That was correct when written, in a
build where neither shared level had a surface. **Globe has been a routed tab since part 3**, so the
screen was telling its user that a public Moment was visible only to them, immediately above the
control that publishes it - and a test was holding the sentence in place, with a comment explaining
why it was honest.

The note is now written per level: Globe and its approximated point for public, the unchanged
promise for Earth Mate (E-02, still true), and what "only me" actually means for the default. A test
can preserve a statement that has stopped being true, and nothing about it will fail - which is the
transferable lesson, and the reason this is recorded rather than quietly fixed.

### What this part got wrong

**The confirmation was awaited and its answer thrown away.** `_choose` called the dialog, waited for
it, and then called `setVisibility` whatever came back - so "Keep it private" published the Moment.
It analysed clean, the dialog looked right by hand, and every other test in the file passed; the
test that caught it asserts the stored row and the API calls rather than the dialog, which is why it
caught it. A confirmation whose answer is discarded is worse than no confirmation, because it
reports consent that was refused.

### Verification

- `dotnet build` / `dotnet test` - not re-run; **no backend code was changed by this part**
- `flutter analyze` - "No issues found!"
- `flutter test` - **767 passed, 0 failures** (742 before, 25 new)
- Baseline re-measured at `fbe1fab` with the work stashed - 742 - rather than quoted from part 9
- Four faults introduced on purpose and confirmed to fail the right tests

| Fault introduced | Tests that failed |
|---|---|
| The dialog's answer discarded, as originally written | `declining changes nothing at all` |
| `wouldPublishForTheFirstTime` asked of the visibility instead of the point | `a place that has already published is not asked about again`, `a place that has published would not`, `it is asked of the point and not of the visibility` |
| `publicAwaitingPoint` collapsed into `neverPublished` | `a public Moment whose point has not arrived says that, not nothing`, `public with no point is waiting to be told, not unpublished`, `half a point is no point` |
| The capture screen's old note restored for the public level | `choosing Public says it goes on Globe, not that nobody can see it` |

### Still owed after part 10

**The capture screen still does not ask** (I-43). Its note now says truthfully what publishing
does, but a Moment can be set public there before it is ever saved and nothing confirms the first
publish at a place. It is the harder half: there is no row yet, so whether this place has already
published has to be answered from the places the device already holds rather than from a point the
row carries.

**The over-warning is not repaired by anything.** A place another device published at is warned
about again here until a refresh brings the point, and the refresh runs once a session (D-80).

**Everything part 9 still owed is still owed**: no second page, no backfill more often than once a
session, no reconciliation of a deletion made on another device (I-42), Moments captured on other
devices counted but not shown (I-40), Your Moment's map without filters or a time window (I-41).

**Public media, moderation, the home radius and sensitive locations** (I-14, I-16, I-09, S-06),
unchanged, and still the reason the public half is not shippable.

### The other control that publishes, added 2026-12-16 (part 11)

**Status: I-43 is closed.** Part 10 put the first-publish confirmation on the viewer and filed an
issue against itself for the screen it did not cover. Both controls that can publish a place now ask
before the first one.

| Side | What changed |
|---|---|
| Backend | **Nothing**, again |
| Device domain | `PublishedDisclosure.wouldPublishForTheFirstTimeAt`, `nearestPlaceTo` |
| Device UI | `first_publish_dialog.dart` - one dialog, used by both screens; `_VisibilityPicker` now asks |
| Device tests | `support/widget_tree_harness.dart` - one copy of a wrapper that existed twice |

### The same question, asked of a position instead of a row

The viewer reads `publicLatitude` off the Moment. On the capture screen there is no Moment: the
point is written when the server confirms the upload, so the only things available are where the
device is standing and what it has captured before. `wouldPublishForTheFirstTimeAt` finds the place
a capture here would join - by the radius rule the map groups with and the server anchors with
(D-49), nearest rather than first found, inclusive at the boundary - and asks whether that place has
a point.

**Everything it cannot answer, it answers by asking.** No fix yet, no places loaded yet, a place
another phone published at (I-40): each of those asks. Inverting that single predicate was one of
the four faults below, and it silences the question for every genuinely new place - which is the
whole population this feature exists for.

**The fix's accuracy does not widen the search**, tempting though it is. Matching a place is what
*silences* the question, so widening the radius by the accuracy would turn an uncertain position
into a reason not to warn.

### One dialog, because part 10's lesson was eight days old

The viewer carried the dialog's copy inline, and the capture screen would have been the second place
holding the most consequential sentence in the product. Part 10 had just finished correcting a note
on this very screen that was true when written and false for a week. `confirmFirstPublish` is now
one function both screens call.

### What this part cost, and where

**Twenty capture-screen tests failed at once, none of them about this change.** The capture screen
began watching the device's places, which is a drift query stream; cancelling one posts a
zero-duration timer, and if the provider scope is unmounted only by the framework's own end-of-test
frame, `flutter_test` fails the test for a pending timer and reports the rest of the file as "did
not complete". So a file of twenty passing tests went red with nothing in the diff to explain it.

**The wrapper that fixes it already existed, twice** - in `moment_panel_test.dart`, with a paragraph
explaining the trap, and in `moment_viewer_screen_test.dart`, which had copied it *without the
`finally`*, so a failing assertion there silently took the rest of that file down too. It is now one
function in `support/widget_tree_harness.dart`, and the viewer's latent version of the bug went with
it. The file is named `_harness` rather than `_test` because `flutter test` runs anything matching
`*_test.dart`, which it duly did, reporting a failure in a library containing no tests.

### Verification

- `dotnet build` / `dotnet test` - not re-run; **no backend code was changed by this part**
- `flutter analyze` - "No issues found!"
- `flutter test` - **781 passed, 0 failures** (767 before, 14 new)
- Four faults introduced on purpose and confirmed to fail the right tests

| Fault introduced | Tests that failed |
|---|---|
| The radius widened by 200 m | `a published place further off than the radius does not count`, `a published place beyond the radius is a different place` |
| The first place found taken instead of the nearest | `the nearest place decides, not the first in the list` |
| The agreement forgotten, so every toggle re-asks | `the question is asked once, not on every toggle` |
| An unknown place resolved toward silence rather than toward asking | 4 capture tests, including `a place this device has never captured at is asked about` |

### Still owed after part 11

**The device still answers from its own places only.** A place another phone published at is warned
about again until a refresh brings the point, and the refresh runs once a session (D-80). Closing
that means asking the server at the moment of the decision, which is a network call on a screen that
is built to work without one.

**Everything part 9 and part 10 owed is unchanged**: no second page, one backfill a session, no
reconciliation of a deletion made elsewhere (I-42), other devices' Moments counted but not shown
(I-40), Your Moment's map without filters or a time window (I-41).

**Public media, moderation, the home radius and sensitive locations** (I-14, I-16, I-09, S-06),
unchanged, and still the reason the public half is not shippable.

### What the product says about itself, pinned to what it does, added 2026-12-16 (part 12)

**Status: one false claim removed, and one class of drift made to fail loudly.** Three parts running
found a statement the app made about itself that had stopped being true - and part 10 wrote a new
one while fixing the first. This part treats that as a pattern rather than three accidents.

| Side | What changed |
|---|---|
| Backend | **Nothing** |
| Device core | `PublishedCoordinate.approximateBound` - the bound said in words, once |
| Device UI | Five screens now quote it instead of each carrying a literal |
| Device UI | The capture screen's "only me" note, which part 10 had made false |
| Device tests | `core/privacy/published_coordinate_test.dart` - the tripwire, new |

### Five screens were describing a number none of them referred to

The first-publish dialog, the viewer's disclosure, the public place sheet, Globe's empty state and
`CapturedPlace.whatGlobeShows` all told the user "about a kilometre". Each was its own literal and
none referred to `PublishedCoordinate.maxErrorMeters`, the figure they were all describing. A change
to the server's `MaxPublishedErrorMeters` would have left five screens stating a bound the product
no longer had, and nothing would have failed.

**That the five really read the constant now was checked rather than assumed**: changing the phrase
to "about two kilometres" failed six widget tests across Globe, the panel and the place sheet. A
shared constant nothing actually reads is the same bug with more indirection.

### The words stay written, and the number is held to them

"1.08 km" is not what a privacy sentence should say, and generating "about two kilometres" from
2,160 is a number-to-words problem that does not belong in one. So the phrase is prose, and a test
pins `maxErrorMeters` to the range the prose can honestly describe - 750 m to 1,500 m - with a
failure message that names the five screens and says the words need rewriting rather than the bound
re-rounding.

### A claim removed rather than reworded

"Only you can see this Moment, on this device and on any other you sign in to" was written in part
10, in the sentence immediately below the one it was correcting. It is true of the **account** and
false of the **product**: the refresh counts a Moment captured on another device and deliberately
does not insert it (I-40, D-80), so the app does not show it there. The note now reads "Only you can
see this Moment." and stops.

**Where a claim cannot be checked, the fix is to say less.** No test can know what is true of another
device, so this one is guarded by a narrow assertion refusing the exact words that were wrong, and
by I-43's neighbour I-40 in the register. That is a tripwire, not a proof, and it is recorded as
such.

### Verification

- `dotnet build` / `dotnet test` - not re-run; **no backend code was changed by this part**
- `flutter analyze` - "No issues found!"
- `flutter test` - **785 passed, 0 failures** (781 before, 4 new)
- Two faults introduced on purpose and confirmed to fail the right tests
- `grep` over `lib/` confirms one remaining literal of the phrase: the constant itself

| Fault introduced | Tests that failed |
|---|---|
| `approximateBound` changed to "about two kilometres" | 6, across `published_coordinate_test.dart`, `globe_screen_test.dart` (2) and `moment_panel_test.dart` - which is what proves the screens read it |
| `maxErrorMeters` moved to 5,400 | `still describe the number they stand for`, whose message names the five screens |

### Still owed after part 12

**This pins one claim, not every claim.** The bound is the only number the product states in prose
in more than one place; the rest of what the app says about itself is still held together by review.
A claim about another device, or about a surface that does not exist yet, cannot be tested at all.

**The home radius and sensitive locations are untouched** (I-09, I-16, S-06). S-06 is approved and
blocked on I-09, which is a privacy design review and a decision the user owns - options, not an
implementation, are what is owed there, and this part did not write them.

**Everything parts 9 to 11 owed is unchanged**: the capture screen still warns from this device's
places only, no second page, one backfill a session, no reconciliation of a deletion made elsewhere
(I-42), other devices' Moments counted but not shown (I-40), Your Moment's map without filters
(I-41).

### Sensitive locations, analysed and not built, 2026-12-16 (part 13)

**Status: no code was written in this part, and none should be read into it.** S-06 is approved and
blocked on I-09, which asks what the protection strategy should be - a privacy design question the
user owns, not one to settle by implementing an answer. What this part produced is D-84: four
options, their costs, a recommendation, and an explicit `AWAITING APPROVAL`. I-09 and I-16 stay
**Open**.

This section records it because the analysis found something, not because a document was written.

### The weakness is about density, which changes the question

`PublicLocationProjector` keys its offset on the place anchor, and its own notes explain why: keyed
on the Moment, *n* Moments at one place would be *n* independent offsets around one true point, and
their mean converges on it as roughly the radius over the square root of *n*. Keying on the anchor
makes every Moment at a place publish the same point, so repetition reveals nothing.

**Two different anchors are two independent offsets again.** A user's home, their cafe, their gym
and the corner shop are four anchors within a few hundred metres, and published they are four
independent samples around that cluster - the same arithmetic one level up, giving roughly 500 m for
four and 220 m for twenty. Globe's clustering performs the averaging on an observer's behalf, which
R-04 names as "cluster centroids at high zoom" without connecting it to this.

So the exposure is a function of **how many anchors a user has published in an area**, not of
distance from any one address - and a radius around a declared home is aimed at the wrong quantity.
It removes the densest anchor and leaves the other three, while requiring the product to store the
exact home coordinate as a protection for the home coordinate.

### What D-84 recommends, and what it admits

Key the offset on a coarse deterministic **area** rather than on the anchor, so a user's nearby
places publish one shared point - the correction D-72 made at the Moment level, applied one level
up - with a per-place never-publish flag as a cheap complement. The costs are stated: a Globe marker
stops meaning "a place", cells have edges, and D-73 means points published under the old key keep
it forever.

**It also admits what it cannot know.** The input that would settle the choice is the real
distribution of anchors per user, which decides whether the cluster attack is a realistic 450 m or a
theoretical 220 m. There is no deployment and no published point, so D-84 is a judgement from the
projector's arithmetic rather than a conclusion from data, and says so.

### Verification

- **Nothing to verify, because nothing was built.** No source file changed; `flutter analyze` and
  `flutter test` were not re-run for this part, and the 785 figure from part 12 stands
- The arithmetic quoted above is the projector's own rule of thumb, applied to anchors instead of
  Moments; it was checked against the figure its notes already give (twenty Moments, about 220 m)
- The claim that nothing is built was checked rather than assumed: `grep` for a home radius or
  sensitive-location concept across `backend/src` and `mobile/lib` finds nothing

### Still owed after part 13

**The decision itself.** I-09 and I-16 remain open, and D-84 is a recommendation that has not been
accepted. Implementing it before it is accepted would be the one thing the decision log's own
preamble forbids: an assistant recommendation is never to be read as a user decision.

**Everything parts 9 to 12 owed is unchanged**, including the two that touch this one: the capture
screen warns from this device's places only, and other devices' Moments are counted but not shown
(I-40).

### A named test gap closed, 2026-12-16 (part 14)

**Status: the `AuthInterceptor` retry-once behaviour now has an end-to-end test**, which TESTING.md
has listed as a gap since the auth work. D-84 is still `AWAITING APPROVAL` and untouched, so this
part took the next thing that needed no decision.

| Side | What changed |
|---|---|
| Backend | **Nothing** |
| Device | **Nothing** - no production code changed; the interceptor is as it was |
| Device tests | `core/network/auth_interceptor_test.dart`, 7 tests over the real interceptor chain |

### What it covers, and how

A scripted `HttpClientAdapter` replaces the socket, so base URL resolution, failure mapping,
diagnostics and auth all run as in production. A 401 is renewed and replayed once, with the new
token; a second 401 on the replay is not retried again; a 500 and a 403 are passed through
untouched and renew nothing; a request with no session is refused before reaching the network. The
adapter is installed on both clients, because the replay deliberately goes out on the
unauthenticated one.

### What this part got wrong, twice, in the test rather than the code

**The adapter recorded request objects and read their headers afterwards.** The interceptor retries
by mutating the same `RequestOptions` it was given, so the recording showed the renewed token twice
and an assertion about the original request's stale token passed without being able to see it. The
header is now captured at send time.

**An assertion about concurrent renewals was removed rather than fixed.** `refreshCallCount == 1`
for three simultaneous refusals is the property that matters most, and it is not deterministically
observable through the interceptor: each refusal reaches renewal through its own asynchronous
chain, so the count depended on how many times the test pumped before releasing the gate. It would
have gone green with the single-flight removed. The controller test proves it properly by calling
`forceRefresh` three times in one event-loop turn; this file asserts instead that no request is
dropped and none is replayed with a refused token.

### Verification

- `dotnet build` / `dotnet test` - not re-run; **no backend code was changed by this part**
- `flutter analyze` - "No issues found!"
- `flutter test` - **792 passed, 0 failures** (785 before, 7 new)
- Two faults introduced on purpose and confirmed to fail the right tests; a third - removing the
  retried marker - was deliberately **not** run, because against an adapter answering 401 to
  everything it produces the infinite loop the marker prevents, and would hang the suite rather than
  fail it

### Still owed after part 14

**The remaining named test gaps**: no widget test for the diagnostics screen, no coverage
measurement, and the live Google token path, which cannot be automated and is still waiting on a
manual device sign-in (I-21).

**Everything parts 9 to 13 owed is unchanged**, including the decision D-84 asks for.

### A user's neighbourhood stops being averageable, 2026-12-16 (part 15)

**Status: D-84 was ruled on by the user - option D together with option B - and D is built.** The
published point is now keyed on the user and the privacy cell the place falls in, and computed from
the cell's centre, so every place of one user inside one cell publishes one identical point. Option
B, the per-place never-publish flag, is approved and not yet written.

| Side | What changed |
|---|---|
| Backend domain | `PublicLocationProjector` - `PrivacyCellDegrees`, `CellHalfDiagonalMeters`, a key of user + cell, a base of cell centre; `MaxPublishedErrorMeters` 1,080 m → 1,394.5 m |
| Backend domain | `MomentLocation.PublishPublicLocation` passes `UserId`, not `Id` |
| Device core | `PublishedCoordinate.maxErrorMeters` 1,080 → 1,395, rounded up on purpose |
| Backend tests | Three rewritten because the decision inverts them, three added for the cell rule |

### What the attack was, and why keying on the place did not stop it

D-72 keyed the offset on the place rather than the Moment, so repetition at *one* place reveals
nothing: a thousand Moments at home publish one point and the mean of identical points is that
point. Two *different* places were two independent offsets again, and a user's home, cafe and gym
are several anchors within a few hundred metres - published, they were independent samples around
that cluster, averaging down as roughly the radius over the square root of the count. About 500 m
for four of them, 220 m for twenty, with Globe's clustering doing the arithmetic on the observer's
behalf.

Cells collapse them. All of one user's places inside one cell publish the same point, so there is
nothing to average, which is D-72's own argument applied one level up.

### The variant that was considered and rejected mid-implementation

The offset *vector* could have been shared while each place kept its own base coordinate. The points
would stay near their own places, averaging would still leave a kilometre of error, and a Globe
marker would still mean a place - which is D's main cost avoided.

It was rejected because the differences between published points would then equal the differences
between the true ones **exactly**: the shape of a user's neighbourhood, published, and matchable
against a street layout by anyone with a map. Collapsing to one point leaks the count and nothing
else. This is recorded because it is the more attractive option until that is noticed.

### The circle on both maps got bigger, and that was the honest choice

A published point is a cell's point now, so a place in the corner of its cell is further from it than
a place at the centre: the bound carries the cell's half-diagonal as well, 1,080 m → 1,394.5 m. Both
maps draw it to scale, so the circle grew by about a third.

**Shrinking the offset disc to keep the number tidy was the alternative and would have been
dishonest** - it weakens the guarantee A-02 asks for so that a figure stays round. The phrase every
screen states is still "about a kilometre", which part 12's range test accepts with no copy change at
all; the one number that moved is the one the server reports on every answer.

### Three tests had to be rewritten, because the ruling inverts them

`TwoPlacesDoNotShareAnOffset` asserted that two anchors at one coordinate publish different points.
That is now false by design, and the honest repair was not to delete it: the concern it was written
for - no globally shared offset, and no cross-linking of two people at one cafe - is carried by
`TwoUsersAtOnePlaceDoNotShareAPoint`. `TwoPublishersOnOneKeyAgree` held the same assertion and now
asserts equality, with the reversal and its reason written on it.

`TheOffsetGoesInEveryDirection` is the interesting one. It counted how many offsets went north of
**the place**, and read 61% once the point was offset from a cell centre sitting 33 m to the south.
Nothing was wrong with the derivation; the test was measuring bearing from the wrong origin. It
measures from the cell centre now, and the old reading is recorded on it, because "61% north" looks
exactly like the correlated-angle bug the test exists to catch.

### Verification

- `dotnet build MomentPath.slnx` - 0 warnings, 0 errors
- `dotnet test MomentPath.slnx` - **980 passed** (977 before, 3 new), run twice end to end
- `flutter analyze` - "No issues found!"
- `flutter test` - **792 passed**, unchanged in count; the new bound passes part 12's range test
- Two faults introduced on purpose and confirmed to fail the right tests

| Fault introduced | Tests that failed |
|---|---|
| The point offset from the place instead of the cell centre | `TwoPlacesOfOneUserInOneCellPublishOnePoint`, `TheOffsetGoesInEveryDirection` |
| The bound left at 1,080 m, without the cell term | `ThePublishedPointStaysWithinTheStatedError`, `TheRadiusHoldsAtEveryLatitudeItIsUsedAt` at all four latitudes, `APlaceBesideTheAntimeridianPublishesAValidLongitude` |

**One flaky failure is reported rather than hidden.** In the run immediately after restoring the
first fault, `ThePublishedPointSurvivesTheColumnItIsStoredIn` failed once; two full clean runs
afterwards passed. The likely cause is the integration project being tested against a binary from
the faulted build, and it was not reproduced - but a single unexplained failure in the test that
guards the stored point is worth writing down rather than rounding to green.

### Still owed after part 15

**Option B is approved and unbuilt**: a never-publish flag on the place, checked at both publish
doors, with a control on the capture screen and the viewer.

**The cell size is a judgement nobody has measured.** 0.004 degrees holds a neighbourhood and keeps
the bound inside "about a kilometre"; the distribution of anchors per user that would justify it
still does not exist.

**Cells have edges**, so two places either side of a boundary publish independently however close
they are. Recorded as a cost before the ruling, and still one.

**Everything parts 9 to 14 owed is unchanged.**

### A place that refuses to be published, 2026-12-16 (part 16)

**Status: option B is built, so both halves of D-84 now exist.** A place carries a standing refusal
to appear on Globe. Part 15 removed the density attack for everybody by publishing one point per
user per privacy cell; this is the control for the person who wants one particular place kept off
the map whatever a cell does with it, and it is the half they can point at.

| Side | What changed |
|---|---|
| Backend domain | `MomentLocation.IsNeverPublic`, `MarkNeverPublic`, `AllowPublishing`; `PublishPublicLocation` throws while the mark stands |
| Backend application | Both publish doors refuse; `SetPlaceNeverPublicAsync` and the shared `MarkPlaceNeverPublicAsync`; `CaptureMomentRequest.PlaceNeverPublic`; `MomentFailureReason.PlaceIsNeverPublic`; `IMomentStore.ListMomentsAtLocationAsync` |
| Backend infrastructure | `MomentStore.ListMomentsAtLocationAsync`; `GlobeStore` excludes marked places; `IsNeverPublic` column, migration `MomentLocationNeverPublic` |
| Contracts and API | `MomentResponse.PlaceNeverPublic`, `SetPlaceNeverPublicRequest`, `CaptureMomentFields.PlaceNeverPublic`, `ErrorCodes.PlaceNeverPublic`, `PUT /moments/{id}/place/never-public` |
| Device | Schema 6 `place_never_public`; `Moment.placeNeverPublic`; `CapturedPlace.isNeverPublic`; `MomentsApi.setPlaceNeverPublic`; `MomentEditService.setPlaceNeverPublic`; `MomentRefusal.placeNeverPublic`; a switch on the viewer and the capture screen; `never_public_dialog.dart` |

### Six decisions were hiding inside three lines of specification

D-84 specified B as a flag, a check at both doors, and a control on two screens. Each of those
contained a choice, and the decision log now carries all six with their rejected alternatives. The
two that change what the feature *is*:

**Marking a place makes every Moment at it private.** A flag governing only future publishes is
cheaper and useless to the person most likely to use it - somebody who has just realised their home
is on Globe. Globe draws a place only where something public stands at it, so emptying the place is
what empties the marker, and that needs no exception to D-73.

**A publish at a marked place is refused, never quietly stored as private.** A silent downgrade
would show a user one visibility while the server held another. That refusal is also what makes the
device's stale copy of the mark safe: the app offers a control the server then declines, with a
reason the screen shows.

### The published point still cannot be taken back, and three surfaces say so

A place publishes once and never un-publishes (D-73). Marking it stops Globe drawing it and leaves
the coordinate on the row, so a withdrawal later re-uses that same point rather than computing a
second offset around the same truth - which is the property that makes the switch safe to toggle at
all, and it is asserted in the domain, the service and the endpoint suites.

**The dialog says it in the user's words rather than the log's**: Globe will stop showing this
place, the point it was given cannot be taken back, and turning the switch off does not make
anything public again. A product that implied the point was withdrawn would be lying about the one
thing the user cares about here.

### Where the control had to go, and the mismatch that was accepted

The flag belongs to a place; both screens that carry it are about a Moment. Marking from one
silently affects every other Moment there, including ones captured on a phone this one has never
heard from - so the copy is worded about the place throughout, and the message after a successful
mark is in the plural.

**The capture form carries the mark as well, which option B's own argument requires.** The case for
B is that marking is available at the one moment the user is standing at the place, and at a place
nothing has been captured at there is no row to address a dedicated call with. Without the form
field the control could only appear for places the device already knew, which is not the case the
flag exists for.

**A capture cannot be public and mark its place at once.** The server refuses the pair rather than
resolving it, and the capture screen stands the visibility down to Only me when the switch goes on,
so it cannot assemble the pair at all.

### Three faults, two of them in code that was already documented correctly

**The viewer asked its confirmation on every mark**, while its own doc comment said it asked only
when marking would change something already shared. The widget test written from the comment caught
it on the first run. The comment was right and the code was wrong, which is the failure a codebase
documented this heavily is most exposed to.

**The capture screen's pre-set read a stream provider nothing was listening to**, so the switch
showed off at a place the user had already marked - and since the form writes what the switch says,
that would have sent a withdrawal nobody asked for. The trap is written up on the visibility picker
a few lines away. The first repair, awaiting `.future` inside the location step, then **hung
twenty-two controller tests**: a fix is what decides whether a Moment can be saved and must never
wait on a database query for a switch. It runs alongside now, and only ever turns the switch on.

**An integration test asserted a place had left Globe from a box around Dhaka**, where this suite's
database accumulates published places across runs and Globe answers with the newest hundred (D-76).
The assertion was about capture order, not about the flag. It captures in an empty corner of the
Indian Ocean now, with the reason written on it.

### Verification

- `dotnet build MomentPath.slnx` - 0 warnings, 0 errors
- `dotnet test MomentPath.slnx` - **1,002 passed** (980 before, 22 new)
- `flutter analyze` - "No issues found!"
- `dart run build_runner build` - 223 outputs, drift regenerated for schema 6

| Suite | Before | After | Added |
|---|---|---|---|
| `MomentPath.Domain.UnitTests` | 433 | 439 | 6 |
| `MomentPath.Application.UnitTests` | 239 | 247 | 8 |
| `MomentPath.Infrastructure.UnitTests` | 125 | 125 | - |
| `MomentPath.Api.IntegrationTests` | 183 | 191 | 8 |

### Still owed after part 16

**The device's copy of a mark is only as fresh as the refresh** (D-80, I-40). A place marked on
another phone still offers Public here until the next launch or pull, and the server's refusal is
what stands between that and a publish. Closing it properly means asking the server at the moment of
the decision, on a screen built to work without a connection.

**A queued capture holds the mark optimistically.** Between the save and the upload the column is a
request rather than a fact, and the app withholds Public on the strength of it. Conservative, and
still a claim the device makes on its own.

**The cell size in option D is still a judgement nobody has measured**, and cells still have edges.
Unchanged from part 15, and unaffected by anything here.

**Everything parts 9 to 14 owed is unchanged**: no second page, one backfill a session, no
reconciliation of a deletion made elsewhere (I-42), other devices' Moments counted but not shown
(I-40), Your Moment's map without filters (I-41).

**Public media and moderation are untouched** (I-14), and still the reason the public half is not
shippable.
