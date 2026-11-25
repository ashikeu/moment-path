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

**Status: approved, not yet started.** No Phase 1 code has been written.

Approved scope: backend solution wiring on .NET 10; EF Core and SQL Server connectivity with
`Integrated Security`; the first migration (Users, ExternalIdentities, Sessions) honouring
A-01 to A-05; Serilog structured logging with token, secret and GPS redaction; global
exception handling with a consistent error envelope and stable error codes; API versioning;
health endpoints; rate-limiting skeleton; Flutter foundation (Riverpod, go_router shell,
Drift with the shared outbox, Dio with interceptors, design tokens, shared UX state
widgets); `--dart-define` configuration with the runtime ngrok override; an in-app
diagnostics view; a real release keystore and signing configuration; and test projects
wired with genuinely executed tests.

Acceptance: the release APK on a physical device reaches `/health/db` through ngrok against
local SQL Server, with evidence captured.
