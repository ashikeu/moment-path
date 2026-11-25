# Moment Path — Project Progress

Only work that has actually been executed and verified is recorded here.
Last updated 2026-11-25.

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

## Phase 3 — Location Tracking Foundation

**Status: not started.** Awaiting approval.
