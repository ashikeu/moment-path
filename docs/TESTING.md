# Moment Path — Testing

Last updated 2026-11-25 (Phase 1).

A rule that holds for every phase: **a test result is only recorded here after the command has
actually been run, and the real output is what gets reported.** "Tested" is never written next
to something that was merely implemented.

## 1. How to run everything

```
# Backend: 103 tests. Requires the local SQL Server instance to be running.
cd backend
dotnet test MomentPath.slnx

# Flutter: 52 tests. No external dependencies.
cd mobile
flutter analyze
flutter test
```

## 2. Backend test projects

| Project | Scope |
|---|---|
| `MomentPath.Domain.UnitTests` | Entity invariants: display-name handling, identity subject rules, session issuing, rotation and replay detection |
| `MomentPath.Application.UnitTests` | The log redaction policy |
| `MomentPath.Api.IntegrationTests` | The real application host via `WebApplicationFactory`, plus the exception handler |

Integration tests run against the **real SQL Server instance**, with nothing stubbed. If the
database is unreachable the readiness test fails, which is the correct outcome: a health test
that passes while the database is down tests nothing.

## 3. Flutter test files

| File | Scope |
|---|---|
| `test/data/local/outbox_dao_test.dart` | The shared outbox against in-memory SQLite: idempotent enqueue, single-claim, backoff schedule, terminal failure retention, crash recovery, counts |
| `test/core/network/api_failure_test.dart` | Mapping of the server error envelope, transport failures, and responses that did not come from the API |
| `test/core/network/api_environment_test.dart` | Base URL normalisation and validation |
| `test/app/navigation_state_test.dart` | Navigation, state preservation across product areas, settings layering, sync banner |

## 4. Tests that exist because a specific requirement demanded them

These are the ones worth protecting; deleting them would silently remove a guarantee.

| Requirement | Test |
|---|---|
| Exact GPS and tokens must never be logged | `SensitiveDataRedactorTests` — asserts every coordinate and credential key spelling is masked, **and** that harmless keys like `author`, `platform`, `latest` and `accuracyMeters` stay readable, since an over-broad rule would make logs useless |
| No error disclosure | `GlobalExceptionHandlerTests.Never_LeaksExceptionTextToTheClient` — throws an exception whose message contains a password, a server name and a coordinate pair, then asserts none of it reaches the response |
| Health must not leak connection details | `HealthResponse_NeverRevealsConnectionDetails` — scans the body for `Server=`, `Integrated Security`, `Password` and other fragments, because this endpoint is reachable through a public tunnel |
| Refresh-token replay must be detected | `MarkReplacedBy_RefusesSecondRotation_WhichIsTheReplaySignal` |
| Refresh tokens must be stored hashed | `Issue_RejectsHashOfWrongLength` — rejects anything that is not a 32-byte digest, so a raw or truncated token cannot be stored in that column |
| Email must never become the identity key | `Create_RejectsMissingSubject`, plus the non-unique email index in `DATABASE.md` |
| Pending data must never be silently discarded | `markFailed gives up after the attempt limit, and keeps the data` — asserts the row is retained as terminal, not deleted |
| A retry must not duplicate server state | `enqueue is idempotent on the idempotency key` |
| Two sync runs must not send the same entry | `claim refuses a second claim` |
| Queued work must survive process death | `recoverStaleInFlight returns entries abandoned by a killed process to pending` |
| Switching Moment/Path must not lose context | `keeps the Moment/Path selection after visiting another product area` |
| The error envelope must be uniform | `UnmatchedRoute_ReturnsTheStandardErrorEnvelope`, `ErrorEnvelope_IsJsonEvenForFrameworkLevelFailures` |

The navigation test is also a rehearsal for the Phase 10 feed-restoration requirement: it
exercises the same `StatefulShellRoute` branch-preservation mechanism that the Moments feed will
depend on, before any feature relies on it.

## 5. Results actually observed on 2026-11-25

```
dotnet build MomentPath.slnx   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test MomentPath.slnx    → Passed: 34  (Domain.UnitTests)
                                 Passed: 59  (Application.UnitTests)
                                 Passed: 10  (Api.IntegrationTests)
                                 Failed: 0, Total: 103
flutter analyze                → No issues found!
flutter test                   → All tests passed! (52)
```

Two defects were found by these tests rather than by inspection, and fixed:

1. `StatefulShellRoute` was missing its own `restorationScopeId` while its branches declared
   theirs. go_router asserts on this, so the entire app failed to build. Caught by the first
   navigation test.
2. `UseExceptionHandler()` requires an explicitly configured fallback. Without it the host threw
   during start-up, which the integration tests surfaced immediately.

## 6. Known gaps

- No widget test yet for the diagnostics screen, because it needs a faked HTTP layer; the
  failure-mapping logic beneath it is covered.
- No test asserting rate-limit rejection shape; the limiter is configured but a test would need
  301 requests to trigger it. Worth adding when limits become per-endpoint.
- Coverage is not measured yet. `coverlet.collector` is present on the backend test projects.

## 7. Operational note

On Windows, a `flutter test` run that is interrupted can leave a `flutter_tester.exe` process
holding `build/native_assets/windows/sqlite3.dll`, after which the next run fails with
"Flutter failed to delete file". Clear it with:

```
powershell -NoProfile -Command "Get-Process -Name flutter_tester -ErrorAction SilentlyContinue | Stop-Process -Force"
```
