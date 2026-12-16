# Moment Path — Testing

Last updated 2026-12-16 (Phase 8, part 16).

A rule that holds for every phase: **a test result is only recorded here after the command has
actually been run, and the real output is what gets reported.** "Tested" is never written next
to something that was merely implemented.

## 1. How to run everything

```
# Backend: 1,002 tests. Requires the local SQL Server instance to be running.
# Integration tests use a separate MomentPath_Tests database and migrate it themselves.
cd backend
dotnet test MomentPath.slnx

# Flutter: 814 tests. No external dependencies.
cd mobile
flutter analyze
flutter test
```

## 2. Backend test projects

| Project | Scope |
|---|---|
| `MomentPath.Domain.UnitTests` | Entity invariants: display-name handling, identity subject rules, session issuing, rotation and replay detection; the journey state machine, raw-point validation, gap rules and the distance arithmetic; and from Phase 4, route segmentation (where a line breaks and where it must not), the authoritative statistics, and the simplifier including its cost bound; and from Phase 5, the Moment aggregate and the allowance anchor - the counters, the nine-cell invariant, grapheme counting against measured Dart fixtures, and the still-at-the-place rule |
| `MomentPath.Application.UnitTests` | The log redaction policy, the full session lifecycle (sign-in, rotation, replay, expiry, sign-out), journey ingestion (idempotency, partial batch acceptance, ownership scoping), and from Phase 5 the Moment service: the allowance end to end, retried captures, what a refused upload leaves behind, and the editing rule |
| `MomentPath.Infrastructure.UnitTests` | New in Phase 5. The media store against a real temporary directory - the size ceiling applied mid-copy, format verification, path containment, what is on disk after a refusal - the MP4 duration reader, which is mostly malformed files it must refuse, from part 9 the two metadata strippers: that a JPEG comes out without its EXIF and with its compressed image untouched, that an MP4's location atom is zeroed without one byte moving, and that both refuse a file they cannot take apart rather than storing it half-cleaned; and from part 10 the maintenance half of the store - walking the root, re-stripping a stored file, clearing a leftover rewrite, and refusing an orphan key that does not resolve inside the root |
| `MomentPath.Api.IntegrationTests` | The real application host via `WebApplicationFactory`, the exception handler, and the journey endpoints end to end against real SQL Server including the idempotency indexes; and from Phase 4, the route endpoint - ownership scoping enforced by the query, ordering when points come back out of the database rather than a list, and the published OpenAPI document; and from Phase 5, the eleven Moment endpoints - the allowance over HTTP, multipart capture and its idempotency, the authorised media read, the editing rule, ownership scoping against a second real account, and the published multipart contract |

Integration tests run against the **real SQL Server instance**, with nothing stubbed. If the
database is unreachable the readiness test fails, which is the correct outcome: a health test
that passes while the database is down tests nothing.

## 3. Flutter test files

From Phase 5, `test/features/moments/` holds the capture data tier - the text contract with the
server, the draft rules, the on-device store, the media store, the capture service and the two
outbox handlers - and, from part 7, the capture controller, the capture screen and Your Moment's
list.


| File | Scope |
|---|---|
| `test/data/local/outbox_dao_test.dart` | The shared outbox against in-memory SQLite: idempotent enqueue, single-claim, backoff schedule, terminal failure retention, crash recovery, counts |
| `test/core/network/api_failure_test.dart` | Mapping of the server error envelope, transport failures, and responses that did not come from the API |
| `test/core/network/api_environment_test.dart` | Base URL normalisation and validation |
| `test/app/navigation_state_test.dart` | Navigation, state preservation across product areas, settings layering, sync banner |
| `test/app/auth_gate_test.dart` | The auth gate, the sign-in screen offering only Google, diagnostics reachable before sign-in, profile and sign-out confirmation |
| `test/features/auth/auth_controller_test.dart` | Session restore, sign-in outcomes, single-flight renewal, refusal handling |
| `test/features/auth/auth_tokens_test.dart` | Token expiry margins and serialisation |
| `test/data/local/schema_migration_test.dart` | Every upgrade path, each against a real database file of that version: the tracking tables added, an existing setting and a queued outbox entry surviving with their instants intact, timestamps keeping their precision and offset, and one test per later step - the orientation (4), the published point (5) and the never-public mark (6), each asserting that the rows already captured arrive intact and that the new column is writable |
| `test/features/tracking/location_filter_test.dart` | The quality pipeline: check order, per-profile accuracy ceilings, the teleport rule and its uncertainty allowance, mock locations, out-of-order fixes |
| `test/features/tracking/tracking_dao_test.dart` | The on-device store: counters, distance accumulation, duplicate fixes, excluded fixes kept intact, one open gap at a time, queue flags, cascade delete |
| `test/features/tracking/tracking_recorder_test.dart` | The recorder: start, pause, resume, stop, batching thresholds, gap detection by elapsed time, stream faults and retry, restart recovery, snapshot emission |
| `test/features/tracking/tracking_sync_handlers_test.dart` | Which failures are worth retrying and which are not, plus recording what the server refused |
| `test/core/formatting/app_formats_test.dart` | Distance and duration formatting, including never rendering negative time |
| `test/features/tracking/path_panel_test.dart` | Your Path in each permission state, and what it says in each |
| `test/features/moments/moment_capture_controller_test.dart` | The capture rules: the fix, the allowance, the 15-second cap, retake, no camera at all, and what is on the disk after a save |
| `test/features/moments/moment_capture_screen_test.dart` | The capture screen: **no picker**, the allowance before the shutter, the grapheme counter, the controls on screen without scrolling, and from part 16 marking a place before it exists - the switch pre-set from a place already marked, the visibility stood down so the refused pair cannot be assembled, and the mark surviving the save onto the row |
| `test/features/moments/moment_panel_test.dart` | Your Moment's list: the three sync states told apart, an unknown refusal code shown rather than hidden, deletion confirmed first |
| `test/features/moments/moment_editability_test.dart` | **D-52 on the device**, against the server's own fixtures and verdicts |
| `test/features/moments/moment_edit_service_test.dart` | The edit path: refused before sending, the row written from the server's answer, no file left pointing nowhere |
| `test/features/moments/moment_viewer_screen_test.dart` | The viewer: what each verdict says, which controls are frozen, the replacement camera, deletion from anywhere, and from part 16 the never-public switch - Public withheld with its reason on the same screen, the confirmation asked only when something already shared would change, and the refusal a stale device gets |
| `test/services/sync/outbox_worker_test.dart` | Delivery: strict ordering with a halt on retryable failure, stepping over terminal entries, the attempt limit, crash recovery, single-flight runs |
| `test/features/tracking/background_survival_test.dart` | Surviving a restart: the guard that stops a service started with no open journey, a journey resuming into itself with the lost time as a gap, a stopped journey never resuming, and the readiness checklist in each state including that it states its own limits |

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
| A retry must not duplicate server state | `enqueue is idempotent on the idempotency key`, plus `Append_StoresPointsAndReportsARetryAsDuplicates`, which re-sends a real batch through the real unique index |
| Tracking history must never be fabricated | `RegisterStoredPoint_DoesNotLetALatePointStretchTheRunningDistance` and `adopts an open journey and records the time that was missed` — a restart records a gap rather than resuming as though nothing happened |
| A gap must be a record, not an inference | `Gaps_AreStoredAsRowsAndClosedOnTheSecondReport` — the gap is stored open, closed by a second report, and remains one gap rather than two |
| A stop must not be rewritten by a retry | `Complete_KeepsTheFirstEndTimeOnARetry`, and the same assertion over the wire in `Lifecycle_PauseResumeAndCompleteAreIdempotent` |
| One account must never reach another's journeys | `OneAccountCannotSeeOrTouchAnotherAccountsJourney` — read, append, pause and list all refuse, with 404 rather than 403, and the owner still has the journey afterwards |
| Journey responses must carry no coordinates | `ExactCoordinatesAreNeverEchoedByTheJourneyContracts` — serialises the list and detail payloads and asserts the stored latitude and longitude appear in neither |
| Queued data must survive a schema upgrade | `a queued schema-1 outbox entry survives with its timestamps intact` |
| Recorded fixes must not be stranded by the queue | `Append_AcceptsPointsThatArriveAfterTheJourneyWasStopped` — the late-arrival window exists because the worker steps over terminal entries, and both halves are tested |
| Best-effort tracking must not be shown as continuous | `warns that foreground-only permission will produce gaps` and `reports a device with no location support as unavailable` |
| The published contract must match the traffic | `OpenApiDocument_DescribesEnumsWithTheValuesActuallySent` with `Enums_TravelAsNamesNotNumbers` - one pins the generated schema, the other pins a real response, and the pair exists because the two disagreed once |
| A reboot must never resume a journey the user stopped | `a service started with no open journey stops instead of recording` and `a journey the user stopped is never resumed` - the guard that makes `autoRunOnBoot: true` safe |
| A resumed journey must not be presented as continuous | `a journey open across a restart resumes, with the lost time kept as a gap` - asserts the gap spans the whole outage and closes at the first new fix |
| Background reliability must not be overclaimed | `states the limits even when everything is in place` - asserts the force-stop, autostart-manager and device-off caveats are on screen even with every checklist item green |
| The heartbeat must not outlive the journey | `a service that refuses to start is reported, not hidden` - disposes the tree while recording, so a leaked periodic timer fails the test |
| Two sync runs must not send the same entry | `claim refuses a second claim` |
| Queued work must survive process death | `recoverStaleInFlight returns entries abandoned by a killed process to pending` |
| Switching Moment/Path must not lose context | `keeps the Moment/Path selection after visiting another product area` |
| The error envelope must be uniform | `UnmatchedRoute_ReturnsTheStandardErrorEnvelope`, `ErrorEnvelope_IsJsonEvenForFrameworkLevelFailures` |
| Google Sign-In must be the only method | `the sign-in screen offers only Google` asserts that no password, email, sign-up or forgot-password text exists, and that there is no text input at all |
| Email must never be the identity key | `ReturningSignIn_TreatsADifferentSubjectAsADifferentPerson`: same email, different subject, two accounts |
| Concurrent first sign-ins must not duplicate an account | `SignIn_ConcurrentFirstTimeRequestsCreateExactlyOneAccount`: five parallel requests, one account |
| A replayed refresh token must kill the whole family | `Refresh_ReplayingARotatedTokenInvalidatesTheWholeFamily` asserts the legitimate newer token dies too |
| The device must never refresh twice in parallel | `concurrent renewals send the refresh token exactly once`. Without it a burst of 401s would revoke the account its own sessions |
| Sign-out must not be an oracle | `SignOut_AnswersIdenticallyForAnUnknownToken`: 204 either way |
| A rejected token must leak no reason | `SignIn_RejectsATokenGoogleDoesNotVerify` asserts the response mentions neither signature nor stub |
| The ID token must never be echoed back | `SignIn_NeverEchoesTheIdTokenBack` |
| An unsigned or foreign-signed JWT must be refused | `CurrentUser_RejectsATokenSignedWithTheWrongKey` |
| Rate limiting must actually reject, in the standard envelope | `Authentication_RejectsBeyondItsLimitWithTheStandardEnvelope` |
| Health checks must stay usable under throttling | `HealthEndpointsAreExemptFromThrottling` |

The navigation test is also a rehearsal for the Phase 10 feed-restoration requirement: it
exercises the same `StatefulShellRoute` branch-preservation mechanism that the Moments feed will
depend on, before any feature relies on it.

## 5. Results actually observed on 2026-11-25

```
dotnet build MomentPath.slnx   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test MomentPath.slnx    → Passed: 34  (Domain.UnitTests)
                                 Passed: 84  (Application.UnitTests)
                                 Passed: 30  (Api.IntegrationTests)
                                 Failed: 0, Total: 148
flutter analyze                → No issues found!
flutter test                   → All tests passed! (81)

Phase 1 figures, for comparison: 103 backend, 52 Flutter.
```

Two defects were found by these tests rather than by inspection, and fixed:

1. `StatefulShellRoute` was missing its own `restorationScopeId` while its branches declared
   theirs. go_router asserts on this, so the entire app failed to build. Caught by the first
   navigation test.
2. `UseExceptionHandler()` requires an explicitly configured fallback. Without it the host threw
   during start-up, which the integration tests surfaced immediately.

### Defects the Phase 2 tests found

1. The integration suite throttled itself. The authentication limiter is tight by design and
   the suite exceeded it. Fixed by making limits configuration-driven, which also made the
   limiter testable for the first time.
2. Two test classes started two hosts in parallel, both migrating the same test database.
   Fixed with a shared collection fixture, so the schema is migrated once per run.
3. One single-flight assertion was wrong, not the code: the launch-time renewal already owned
   the in-flight refresh, so the three calls under test correctly joined it. The test now
   starts from a usable access token.

## 6. Known gaps

- No widget test yet for the diagnostics screen, because it needs a faked HTTP layer; the
  failure-mapping logic beneath it is covered.
- **The live Google token verification path is not covered.** Exercising
  `GoogleJsonWebSignature.ValidateAsync` would require tokens signed by Google private keys.
  The integration suite substitutes only the verifier; everything else is production code.
  This path is covered by manual sign-in on a device, and is not recorded as verified until
  that has actually been done.
- ~~No end-to-end test of the `AuthInterceptor` retry-once behaviour.~~ **Closed 2026-12-16
  (part 14)**: `core/network/auth_interceptor_test.dart` drives the real interceptor chain through a
  scripted `HttpClientAdapter`. The renewal *count* under concurrency is still covered only at the
  controller, for the reason given in that file and below - it is not deterministically observable
  through the interceptor.
- Coverage is not measured yet. `coverlet.collector` is present on the backend test projects.

## 7. Operational note

On Windows, a `flutter test` run that is interrupted can leave a `flutter_tester.exe` process
holding `build/native_assets/windows/sqlite3.dll`, after which the next run fails with
"Flutter failed to delete file". Clear it with:

```
powershell -NoProfile -Command "Get-Process -Name flutter_tester -ErrorAction SilentlyContinue | Stop-Process -Force"
```

### Results actually observed on 2026-12-16 (Phase 8, part 16)

```
dotnet build MomentPath.slnx   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test MomentPath.slnx    → 1,002 total, 0 failures (980 before, 22 new)
flutter analyze                → No issues found!
flutter test                   → All tests passed!  814 tests (792 before, 22 new)
```

| File | Tests | What it is really about |
|---|---|---|
| `Moments/MomentLocationTests.cs` | +6 | That the domain itself refuses a marked place, that the stored point survives the mark, and that withdrawing re-uses that point instead of computing a second one |
| `Moments/MomentServiceTests.cs` | +8 | Both doors refused; the cascade to `OnlyMe`; that a refused capture spends no allowance and writes no bytes; the public-and-marked contradiction; another account's place reported as not found |
| `MomentEndpointTests.cs` | +8 | The same over HTTP, plus the one that matters most: a published place leaves Globe when marked, and its point is still reported to its owner, unmoved |
| `moment_viewer_screen_test.dart` | +7 | Public withheld with its reason beside it; asked only when something shared would change; the refusal message naming the repair |
| `moment_capture_screen_test.dart` | +6 | The switch pre-set from a place already marked, the visibility stood down, and the mark surviving the save onto the row |
| `moment_place_test.dart`, `moment_edit_service_test.dart`, `moment_sync_handlers_test.dart`, `schema_migration_test.dart` | +9 | One row marks the whole place; the answer written back rather than the request; the mark sent from the row when the queue drains; schema 5 → 6 keeping a public Moment unmarked |

#### What the tests caught, in the order they caught it

Three faults, recorded because two of them were in code whose own comments were already correct: the
viewer asked its confirmation unconditionally while documenting that it did not; the capture
screen's pre-set read a `StreamProvider` nothing was listening to, and the first repair for that
hung twenty-two controller tests by making a location fix wait on a database query; and an
integration test asserted a place had left Globe from a box around Dhaka, where this suite's own
accumulated rows decide what the newest hundred are. See `PROJECT_PROGRESS.md` part 16.

### Results actually observed on 2026-12-16 (Phase 8, part 15)

```
dotnet build MomentPath.slnx   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test MomentPath.slnx    → 980 total, 0 failures (977 before, 3 new), run twice
flutter analyze                → No issues found!
flutter test                   → All tests passed!  792 tests (count unchanged)
```

| File | Tests | What it is really about |
|---|---|---|
| `Privacy/PublicLocationProjectorTests.cs` | 20 (+3, 2 rewritten) | That one user's nearby places publish one point, and that cells are independent of each other |
| `Privacy/PublicLocationOptionsTests.cs` | 1 rewritten | Two anchor rows at one coordinate now agree, where they had to differ |
| `PublicLocationTests.cs` | 1 rewritten | The stored point recomputed from the owner, since the anchor's identity left the key |

### Three tests asserted the opposite of the approved decision

This is the part worth reading. D-84's ruling inverts a property that three tests existed to pin, and
the repair was not to delete them.

`TwoPlacesDoNotShareAnOffset` demanded two anchors at one coordinate publish different points -
false by design once a cell decides the point. The concern it was written for, though, is untouched:
no globally shared offset, and no cross-linking of two people who capture at one cafe. It is now
`TwoUsersAtOnePlaceDoNotShareAPoint` and asserts exactly that. `TwoPublishersOnOneKeyAgree` carried
the same assertion and now asserts equality, with the reversal and its reason written on it.

**`TheOffsetGoesInEveryDirection` is the one to learn from.** It counted how many offsets landed
north of *the place*, and read 61% north once the point was offset from a cell centre sitting 33 m
south of it. The derivation was fine; the test was measuring bearing from the wrong origin. "61%
north" is also precisely what the correlated-angle bug this test exists to catch looks like, so the
old reading is recorded in the test rather than quietly corrected.

| Fault introduced on purpose | Tests that failed |
|---|---|
| The point offset from the place rather than the cell centre | `TwoPlacesOfOneUserInOneCellPublishOnePoint`, `TheOffsetGoesInEveryDirection` |
| The bound left at 1,080 m, without the cell term | `ThePublishedPointStaysWithinTheStatedError`, `TheRadiusHoldsAtEveryLatitudeItIsUsedAt` at all four latitudes, `APlaceBesideTheAntimeridianPublishesAValidLongitude` |

The second fault is why the bound is asserted from **all four corners** of a cell by the new
`ThePointStaysInsideTheStatedErrorFromEveryCornerOfItsCell`, rather than from its centre: the centre
is the one place in a cell where the old bound would still have held.

### One flaky failure, reported rather than rounded to green

In the run immediately after the first fault was reverted,
`ThePublishedPointSurvivesTheColumnItIsStoredIn` failed once. Two complete runs afterwards passed,
and the likely cause is the integration project being exercised against a binary from the faulted
build before it rebuilt. It was **not** reproduced and is not understood with certainty. A single
unexplained failure in the test that guards the stored published point is worth a paragraph rather
than silence.

### Results actually observed on 2026-12-16 (Phase 8, part 14)

```
dotnet build / dotnet test     → not re-run; no backend code changed by this part
flutter analyze                → No issues found!
flutter test                   → All tests passed!  792 tests (7 new)
```

| File | Tests | What it is really about |
|---|---|---|
| `core/network/auth_interceptor_test.dart` | 7 (new) | That a 401 is renewed and replayed exactly once, and that nothing else is |

### No mock-HTTP package, and none needed

Dio's own seam is `httpClientAdapter`, so a scripted adapter replaces the socket and leaves the
whole interceptor chain - base URL, failure mapping, diagnostics, auth - running as it does in
production. The adapter is installed on **both** clients, because the retry is deliberately issued
on the unauthenticated `dioProvider` rather than back through the authenticated one; faking only one
would leave the replay trying to open a real socket and fail for a reason unrelated to the test.

### A test that passed while describing something that never happened

The adapter first recorded `RequestOptions` and read the `Authorization` header off them afterwards.
The interceptor retries by mutating `err.requestOptions` - the same object the adapter was handed
for the first attempt - so the recorded list showed the renewed token **twice**, and the assertion
that the original request carried the stale one passed against a list that could not distinguish
them. The header is now snapshotted at send time. A recording test that holds a mutable object is
recording the end state, not the sequence.

### The assertion that was removed for being a scheduler report

`refreshCallCount == 1` for three concurrent refusals is the property that matters most - the server
rotates the refresh token on every use and treats a reused one as theft - and it is **not** asserted
here. Through the interceptor, each refusal reaches renewal via its own chain of asynchronous
handlers, so whether the second arrives before the first renewal completes depends on microtask
scheduling. The assertion passed or failed with the number of pumps before the gate was released,
and would have gone green with the single-flight removed as readily as with it present.

`auth_controller_test.dart`'s "three callers share one renewal" proves it properly, by calling
`forceRefresh` three times in one event-loop turn. This file asserts what does hold deterministically
at its level: no request is dropped, and none is replayed with a token the server has already
refused.

| Fault introduced on purpose | Tests that failed |
|---|---|
| The replay sent with the refused token instead of the renewed one | `is renewed once and the request is replayed with the new token`, `all come back, and every replay carries the renewed token` |
| Renewal triggered on any status but 404, rather than only on 401 | `a 403 is not a 401, and is not retried`, `a 500 is passed through untouched and renews nothing` |

**The obvious third fault was not run: removing the retried marker.** With the adapter answering 401
to everything, that produces the infinite refresh-and-retry loop the marker exists to prevent, and
the test would hang rather than fail. `does not retry a second time when the renewed token is
refused too` asserts the request count directly instead, which is the same guarantee without hanging
the suite to prove it.

### Part 13 ran no tests, and that is the honest entry

Part 13 wrote D-84 - options for the sensitive-location strategy (I-09, I-16) - and no code. No
source file changed, so `flutter analyze` and `flutter test` were not re-run and the figures below
from part 12 stand unaltered. A test result is only recorded here after the command has actually
been run, which is the rule this file opens with, and a part that changed nothing has nothing to
record.

### Results actually observed on 2026-12-16 (Phase 8, part 12)

```
dotnet build / dotnet test     → not re-run; no backend code changed by this part
flutter analyze                → No issues found!
flutter test                   → All tests passed!  785 tests (4 new)
```

| File | Tests | What it is really about |
|---|---|---|
| `core/privacy/published_coordinate_test.dart` | 4 (new) | That the words five screens use still describe the number they stand for |

### A test whose job is to fail in the future

There is nothing to compute in `published_coordinate_test.dart`. It holds `maxErrorMeters` to the
range the phrase "about a kilometre" can honestly describe, and its failure message names the five
screens that say it: the first-publish dialog, the viewer's disclosure, the public place sheet,
Globe's empty state and `CapturedPlace.whatGlobeShows`. If the server's `MaxPublishedErrorMeters`
ever moves, the test says which sentences need rewriting instead of the screens quietly lying.

**A shared constant nothing reads is the same bug with more indirection**, so that the five screens
really do read it was verified by changing the phrase rather than by looking at the imports:

| Fault introduced on purpose | Tests that failed |
|---|---|
| `approximateBound` changed to "about two kilometres" | `are the ones the screens actually interpolate`, `the sheet states the approximation before it lists anything`, `a sparse view says what the circles mean`, `a public place says what Globe shows of it`, and two more - six in all, across three features |
| `maxErrorMeters` moved to 5,400 | `still describe the number they stand for` |

### The assertion that is only a tripwire, and says so

`expect(find.textContaining('you sign in to'), findsNothing)` refuses one sentence: the one part 10
wrote into the "only me" note, claiming a Moment is visible on any device the user signs in to. That
is true of the account and false of the product, because the refresh counts a Moment captured on
another device and does not insert it (I-40).

**No test can know what is true of another device**, so this is a regression test for an exact
wording rather than a check of the claim. It is recorded here as narrow on purpose: the real guard
is that the claim was removed rather than reworded, and what remains - "Only you can see this
Moment." - makes no assertion that needs checking.

### Results actually observed on 2026-12-16 (Phase 8, part 11)

```
dotnet build / dotnet test     → not re-run; no backend code changed by this part
flutter analyze                → No issues found!
flutter test                   → All tests passed!  781 tests (14 new)
```

| File | Tests | What it is really about |
|---|---|---|
| `published_disclosure_test.dart` | 19 (+6) | Asking the first-publish question of a position, including at the radius boundary |
| `moment_capture_screen_test.dart` | 28 (+8) | That the screen asks, asks once, and asks whenever it cannot be sure |
| `support/widget_tree_harness.dart` | - | One copy of a wrapper that existed twice and was missing a `finally` in one of them |

### The part where twenty unrelated tests went red

The capture screen started watching the device's places, which is a drift query stream. Cancelling
one posts a zero-duration `Timer` (`StreamQueryStore.markAsClosed`), and if the `ProviderScope` is
unmounted only by the framework's own end-of-test frame, that timer is created with no pump left to
run it: `flutter_test` fails the test for a pending timer, and **every test after it in the file
reports "did not complete"**. Twenty capture tests, none of them about publishing, failed together.

**The wrapper that fixes it had been written twice already.** `moment_panel_test.dart` had it with a
paragraph of explanation; `moment_viewer_screen_test.dart` had copied it **without the `finally`**,
so a failing assertion in that file would have taken the rest of the file down in the same
unreadable way - a bug sitting in the test harness, waiting for a red test to reveal it. Both now
delegate to `widgetTreeTest` in `support/widget_tree_harness.dart`.

**The harness file is not named `_test.dart`, and that was learned here too.** `flutter test` runs
every file under `test/` matching `*_test.dart`, so the first name made the runner load a library
with no `main()` and report a failure naming a file that contains no tests.

| Fault introduced on purpose | Tests that failed |
|---|---|
| The place-matching radius widened by 200 m | `a published place further off than the radius does not count`, `a published place beyond the radius is a different place` |
| The first place found taken rather than the nearest | `the nearest place decides, not the first in the list` |
| `_hasAgreedToPublish` removed, so every toggle re-asks | `the question is asked once, not on every toggle` |
| `place == null` resolved toward silence instead of toward asking | 4 capture tests, including `a place this device has never captured at is asked about` |

### Why the fourth fault is the one to keep in mind

`return place == null || place.publicPoint == null` becomes `place != null && ...` by deleting four
characters, and it reads just as sensibly: "a place with no point would be a first publish". What it
actually does is stop asking about any position the device has never captured at - every genuinely
new place, which is the entire population the warning exists for. It is the capture-screen twin of
part 10's discarded dialog answer: a privacy control that is present, looks right, and does nothing.

### A boundary asserted at the boundary

`a place exactly on the radius counts as this place` pins the comparison as inclusive, matching
`CapturedPlace.group` and the server's anchor rule. One rule with three readers is one rule that can
disagree with itself at the edge, and the edge is where nobody looks.

### Results actually observed on 2026-12-16 (Phase 8, part 10)

```
dotnet build / dotnet test     → not re-run; no backend code changed by this part
flutter analyze                → No issues found!
flutter test                   → All tests passed!  767 tests (25 new)
flutter test test/features/moments/published_disclosure_test.dart
     + moment_viewer_screen_test.dart
                               → 47, 0 failures, run after each fault was reverted
```

**The baseline was measured, not quoted.** 742 is what `flutter test` reported at `fbe1fab` with
this part's work stashed, rather than the figure part 9 recorded - the arithmetic that gives "23
new" is then between two numbers from the same machine on the same day.

| File | Tests | What it is really about |
|---|---|---|
| `published_disclosure_test.dart` | 13 (new) | The four states, and that two of them cross what a reader expects |
| `moment_viewer_screen_test.dart` | 47 (+10) | What the screen says about each state, and who gets asked before publishing |
| `moment_capture_screen_test.dart` | 20 (+2) | That the note under the visibility control is true of the level selected |

### The test that caught a real bug in this part

`declining changes nothing at all` is the reason this part is not shipping a confirmation that
confirms nothing. As first written, `_choose` awaited the dialog and then called `setVisibility`
regardless of the answer, so "Keep it private" published the Moment. The code analysed clean and the
dialog looked correct by hand.

**The test asserts the stored row and the recorded API calls, not the dialog.** A test that checked
the dialog closed would have passed. What makes a confirmation real is that refusing it changes
nothing, so that is the assertion - `visibilityOf('m-1')` is still `onlyMe` and `api.editCalls` is
empty.

| Fault introduced on purpose | Tests that failed |
|---|---|
| The dialog's answer discarded (the bug as originally written) | `declining changes nothing at all` |
| `wouldPublishForTheFirstTime` reading `visibility` instead of the point | `a place that has already published is not asked about again`, `a place that has published would not`, `it is asked of the point and not of the visibility` |
| `publicAwaitingPoint` collapsed into `neverPublished` | `a public Moment whose point has not arrived says that, not nothing`, `public with no point is waiting to be told, not unpublished`, `half a point is no point` |
| The capture screen's old note restored for `public` | `choosing Public says it goes on Globe, not that nobody can see it` |

### A false sentence found above the other publish control

Reading the capture screen to write I-43 turned up copy that had quietly become untrue: "Sharing
surfaces arrive in a later phase. Until then, Earth Mate and Public Moments are stored with that
setting but are still only visible to you." It was correct when written, in a build where neither
shared level had a surface. Globe has been a routed tab since part 3.

So the screen was telling a user that a public Moment was visible only to them, immediately above the
control that publishes it - and `the sharing levels are offered but not overpromised` was holding
that sentence in place with a comment explaining why it was honest. The note is now per level: Globe
and its approximated point for `public`, the unchanged promise for `earthMate` (E-02, still true),
and what "only me" means for the default. **The test that pinned the stale copy is why this is worth
recording**: a test can preserve a statement that has stopped being true, and nothing about it will
fail.

### Two tests that assert an absence, for two different reasons

`no coordinate is printed in any of those states` searches the rendered text for `23.81` and `90.41`
and requires neither - the same rule the facts block has followed since Phase 5, extended to the
published point, because an approximated coordinate is still a coordinate and a screenshot is a
share.

`a private Moment at a place nothing was ever published from says nothing` requires the banner to be
absent on the ordinary Moment. Without it, the honest way to write this feature is a notice on every
Moment in the product, which is noise that teaches nobody anything - and the absence also pins the
layout decision, since the gap below the banner belongs to the banner rather than to the list.

### An offset fixture that does not round its own input

The published point in these tests is `momentLatitude + 740 / 111320`, and the assertion is `739 m`.
A degree of latitude is not exactly 111,320 m, so the geodesic distance the code returns is not the
number the arithmetic was aiming at. The test asserts what `Geo.distanceMeters` actually returns for
that pair; a fixture that rounded its input to make the figure come out even would be asserting the
wrong thing twice and would hide a real change in the distance function.

### Results actually observed on 2026-12-15 (Phase 8, part 9)

```
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test                    → 977 total, 0 failures (none new; no backend code changed)
flutter analyze                → No issues found!
flutter test                   → All tests passed!  742 tests (28 new), in 72s
flutter test test/features/moments
  (after each fault reverted)  → 298, 0 failures
```

**1,719 tests across the project.** The 28 new ones are the device asking the server what it knows
(D-80):

| File | Tests | What it is really about |
|---|---|---|
| `moment_refresh_service_test.dart` | 19 (new) | What a refresh writes, and the three things it refuses to touch |
| `moment_panel_test.dart` | 40 (+9) | That the rows never wait for the network, and the pull has somewhere to happen |

### The one test that is about data loss

`a row the server did not mention is kept exactly as it was` is the reason the refresh is safe to run
at all. The list endpoint answers with the newest hundred, so a Moment's absence from the answer
means "older than the hundredth" far more often than "deleted"; a sync that read silence as a deletion
would delete every Moment past the hundredth for every user who has that many. The test captures a
Moment, syncs it, has the server answer with nothing at all, and then requires the row, its caption
and its sync time to be untouched.

**It is asserted directly rather than by fault injection**, unlike the three below, because the fault
that would break it is the *absence* of code rather than a line of it - there is no deletion to
comment out. A test that passes whether or not anybody ever writes that deletion is exactly what is
wanted here.

| Fault introduced on purpose | Tests that failed |
|---|---|
| The synced/queued/refused guard removed | `a queued Moment is left to the outbox, even when the server names it`, `a refused Moment keeps its refusal and its text` |
| `_pathToKeep` returning the local path whatever the server described | `a file replaced on another device is dropped rather than shown`, `a video whose length differs is a different video` |
| `EmptyView` outside a scroll view | `a pull works with nothing on the device at all`, `a pull that fails says so, where the silent one does not` |

### A widget test that reached the network failed in one arbitrary place

Making the panel watch the refresh made it build the real `MomentsApi`, which reaches the auth
interceptor and the secure storage behind it - and in a widget test that channel has no
implementation. Exactly **one** of the thirty-one existing panel tests failed, with a
`MissingPluginException` about `flutter_secure_storage` and a stack trace naming the auth controller:
whichever test happened to pump long enough for the asynchronous token read to land. The rest passed
because they pumped twice and finished first.

**A failure that lands in one arbitrary test is worse than one that lands in all of them**, because
the test it picks has nothing to do with the change. `pumpPanel` now overrides the Moments API in
every test in the file, with that reason written on the field rather than in a commit message - a
panel test has no business on a network in any case.

### Three faults, and what makes this set different

The faults introduced here are all *omissions of restraint* rather than wrong arithmetic: writing
where the code should not write, trusting a file it should distrust, laying out a widget that refuses
a gesture. That is the shape of this whole part - a feature whose correctness is mostly in what it
declines to do - and it is why the tests are organised as "what it refuses to touch" rather than by
method.

### Results actually observed on 2026-12-15 (Phase 8, part 8)

```
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test                    → 977 total, 0 failures (30 new)
flutter analyze                → No issues found!
flutter test                   → All tests passed!  714 tests (41 new), in 71s
flutter test test/features/globe test/features/moments
  (x2 further runs)            → 383, 0 failures each time
```

**1,691 tests across the project.** The 71 new ones are Globe's filters (G-01, D-79):

| File | Tests | What it is really about |
|---|---|---|
| `GlobeFilterTests.cs` | 12 (new) | That the predicate the domain states is the one the database runs |
| `GlobeServiceTests.cs` | 21 (+6) | That one filter reaches both queries, and buys no wider box |
| `GlobeEndpointTests.cs` | 46 (+12) | The filters over HTTP, and the centroid that is still an approximation |
| `globe_filter_test.dart` | 17 (new) | The boundary between what the user chose and what a request carries |
| `globe_providers_test.dart` | 20 (+8) | That the count and the list are asked the same question, once |
| `globe_filter_bar_test.dart` | 6 (new) | Two chips that report a choice and hold no state of their own |
| `globe_screen_test.dart` | 21 (+10) | What an empty view is allowed to claim |

### The test that earns its place by failing on two different faults

`AFilteredCentroidIsThePlacesPublishedPointAndNotItsCapture` narrows a window until one Moment
survives, over a box **twelve degrees wide** - one the point query refuses outright, which is the
whole point of the test - and then asserts that the cell's centroid is that place's published point,
is more than a metre from the capture, and is within the published error of it.

| Fault introduced on purpose | Tests that failed |
|---|---|
| The cluster query asking unfiltered while the Moment query filtered | `ACountAndAListAgreeUnderOneFilter`, `AFilteredCentroidIsThePlacesPublishedPointAndNotItsCapture` |
| The centroid averaging `Location.Latitude` rather than `PublicLatitude` | the cluster tests from parts 4 and 5, **and** `AFilteredCentroidIsThePlacesPublishedPointAndNotItsCapture` |
| The window resolved once per API call rather than once per fetch | `the count and the list are asked with one and the same filter` |

The older cluster tests do not fail on the first fault, because they assert things that stay true of
a filter applied to one query only. That is the gap the new one was written into.

### The window is the isolation, which is stronger than a coordinate

Every other test in `GlobeEndpointTests` captures at 13 December 2026, so the filter tests capture
somewhere in 2019 - **a window nothing else in the shared test database is in**, whatever coordinate
another run happened to pick. That is what lets them draw a box twelve degrees wide and still assert
exact counts, which no amount of picking empty ocean would have allowed. The past rather than the
future, because a capture more than 24 hours ahead of server time is refused and nothing bounds how
long ago a Moment may have been captured.

### One run failed one test, and the test was never identified

**Recorded because it happened, not because it was understood.** One full backend run failed a single
integration test; the run's output was not captured, and the next seven runs - three of the
integration suite, four of everything - were clean. There is no honest way to name the test after the
fact.

What the failure prompted was an audit of the new tests for the one defect this suite keeps producing,
and it found one by construction. `AFilteredCentroidIsThePlacesPublishedPointAndNotItsCapture`
asserted an exact count of 2 over a box **twelve degrees wide** inside a window **an hour** wide. The
window is what keeps every other run's Moments out of a box that size, and an hour is a target: five
filter captures a run, scattered at random over a year, in a database that persists between runs - the
odds of a collision start near zero and grow with every run, which is precisely the shape of part 7's
flake. The two captures are now **one tick** apart and the window is two ticks wide, which cannot be
collided with.

The other new assertions were checked against the same question and are sound: they either name their
own Moment by a unique caption, or compare the two endpoints against each other, where a neighbour
affects both sides equally.

### A clock that lies, so a test can tell

The window is resolved once per fetch and handed to both requests. With `DateTime.now()` the two
resolutions differ by microseconds, so an assertion that they match passes by luck on a fast machine
and proves nothing. `globeClockProvider` lets a test install a clock that moves **an hour** per read;
resolving twice then fails deterministically, which was confirmed by doing it.

### Two defects in the tests themselves

1. **A second `GlobeScreen` pumped over the first leaves a Riverpod dispose timer pending**, and the
   test fails with a stack trace about timers rather than about anything it asserted. One test
   compared the filtered and unfiltered chip rows by pumping two screens; it is now two tests, with
   the reason written where the next person will try it. Part 6 hit the same trap from the other
   direction, with a drift stream's close timer.
2. **`Semantics(label:)` annotates rather than replaces.** Wrapped round a row of icon, text and
   arrow, it left each chip as three nodes - "Past week" and two unnamed icons - and
   `find.bySemanticsLabel('When: Past week')` found nothing. `excludeSemantics: true` makes the chip
   one node that names its dimension, which is what the label existed for.

### Results actually observed on 2026-12-14 (Phase 8, part 7)

```
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test (x3 consecutively) → 947 total, 0 failures (8 new)
flutter analyze                → No issues found!
flutter test                   → All tests passed!  673 tests (34 new), in 63s
flutter test test/features/moments test/data/local
  (x2 further runs)            → 295, 0 failures each time
```

**1,620 tests across the project.** The 42 new ones close I-39 (D-78):

| File | Tests | What it is really about |
|---|---|---|
| `MomentEndpointTests.cs` | 53 (+8) | The owner being told, including both leak guards |
| `public_point_test.dart` | 7 (new) | Reading the field, and that half a point is no point |
| `moment_place_test.dart` | 19 (+6) | "Is public" and "has published" being different questions |
| `moment_map_test.dart` | 19 (+6) | The two circles, the line, and the camera that holds both |
| `moment_panel_test.dart` | 31 (+4) | The four states a place can be in, and the three sentences |
| `moment_dao_test.dart` | 19 (+5) | The one field that is never written as null |
| `moment_sync_handlers_test.dart` | 17 (+2) | The upload's answer being where the point arrives |
| `moment_edit_service_test.dart` | 20 (+2) | The visibility change being the other place it arrives |
| `schema_migration_test.dart` | 8 (+2) | Schema 5, and the full schema-1-to-5 path |

### Two guards on one leak, shaped differently on purpose

Reporting the real coordinate as the published point was introduced deliberately. **Only two of the
eight new server tests failed**, and that is the design rather than a weakness - the other six assert
things that stay true of a leaked coordinate (every Moment at one place still reports the same point,
two places still differ, a withdrawn Moment still reports one).

| Guard | The question it asks |
|---|---|
| `ThePublicPointIsTheApproximationAndNotTheCapture` | Does the reported point *look* like an approximation - different from the capture, rounded to three places, inside the radius it reports? |
| `WhatTheOwnerIsToldIsExactlyWhatGlobeShows` | Is it *the* approximation - the same pair of numbers a stranger is served, fetched from Globe and compared? |

A response that echoed the real coordinate fails both. A response that invented a *different*
approximation - a recomputation, say - would fail only the second, which is why the second exists.

### The migration bound, proved load-bearing again

Removing `from >= 3` from the schema-5 step fails **five** migration tests with
`duplicate column name: public_latitude`. `createTable` builds the table from the class as it stands
today, so a device arriving from schema 1 or 2 already has every later column. Schema 4 found this
the hard way; schema 5 was written with the bound from the start, and part 7 added a schema-1-to-5
test that captures, confirms and reads back every column from every step - because "each step works"
is still not the same statement as "the sequence works".

### A flake that had been there for days, and how it surfaced

`AMediaMomentSaysSoWithoutOfferingAWayToFetchIt` asserted its box held exactly one Moment with media.
Its location is random within a four-degree patch and **the test database persists between runs**, so
two runs picking points within a tenth of a degree of each other break it. It failed once in several
full-suite runs - which is exactly how a flake of this kind announces itself, and why part 4's rule
about running the suite more than once keeps earning its place.

Fixed the way part 4 fixed its sibling: the capture now carries a unique caption and the assertion
selects on it, so the claim is about *this* Moment rather than about everything in a shared patch of
ocean. A new test in this part had the same defect in a stronger form - it captured at the same anchor
as every other test in its file, where published points accumulate until the Globe query truncates -
and now captures at a point chosen at random from the whole world. The suite then ran clean three
times in a row.

### Results actually observed on 2026-12-14 (Phase 8, part 6)

```
flutter analyze                → No issues found!
flutter test                   → All tests passed!  639 tests (36 new), in 68s
flutter test test/features/moments test/features/globe
  (x2 further runs)            → 310, 0 failures each time
```

**1,578 tests across the project.** The 36 new ones are Your Moment's map (M-09, D-77):

| File | Tests | What it is really about |
|---|---|---|
| `moment_place_test.dart` | 13 (new) | The device replaying D-49: the radius boundary, and that the *oldest* capture decides where a place is |
| `moment_map_test.dart` | 13 (new) | That this map draws the truth - the group is called "the opposite of Globe" |
| `moment_panel_test.dart` | 27 (+10) | The toggle, the sheet, and that a pin holding one Moment opens it directly |

### The test that stops two maps becoming one

`GlobeMap` and `MomentMap` share a tile source, a failure tracker, an attribution badge and an
offline panel, and disagree about every choice that touches a coordinate (D-77). The shared half will
keep growing, so the disagreement is asserted rather than left to a doc comment:

```dart
expect(radii, [6, 65]);                                   // the two fixes' own accuracies
expect(radii, isNot(contains(PublicPlace.publishedErrorMeters)));
```

The second line is the one that matters. It names the specific way these two could silently become
one map - this one starting to draw the manufactured 1,080 m uncertainty instead of the measured one -
and it fails on the change that would do it.

### Three testing problems this part found, two of them in the harness

| Symptom | Cause |
|---|---|
| Eleven tests reported "did not complete", eight minutes of stall | `panelTest` unmounted the tree *after* the body, so one throwing assertion left a drift stream's close timer pending and every test after it inherited it. The unmount is now in a `finally` |
| A test hung until its ten-minute timeout | `pumpAndSettle` never returns once a map is in the tree: the tile layer keeps scheduling frames for tiles a test will never be given. The map group waits out a fixed 400 ms for the sheet transition instead |
| A regression test passed with the bug reintroduced | It asserted what was *drawn*, and in a fixed 400x600 box the markers are on screen whatever the camera did. Rewritten to assert `MapOptions.initialCenter`, and confirmed to fail when the bug is put back |

The third is the one worth remembering. The bug was that a user with all their Moments at one place
opened on the null island - a fit over a single coordinate is a fit over a rectangle of zero size and
moves nothing, so the camera stayed on an `initialCenter` set only for the no-places case. The panel
tests caught it; the widget test *claimed* to and did not, which is worse than not having one.

### Results actually observed on 2026-12-14 (Phase 8, part 5)

```
flutter analyze                → No issues found!
flutter test                   → All tests passed!  603 tests (72 new), in 55s
flutter test test/features/globe
  (x3 further runs)            → 72, 0 failures each time
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test                    → 939 total, 0 failures (the server is untouched)
```

**1,542 tests across the project.** The 72 new ones are the Globe map (G-01, D-76):

| File | Tests | What it is really about |
|---|---|---|
| `globe_lattice_test.dart` | 9 | That no viewport asks a question the server will refuse |
| `globe_area_test.dart` | 10 | The camera as a rectangle: the wrap, the Mercator clamp, the span limit |
| `globe_models_test.dart` | 18 | Tolerant parsing, and the grouping that turns Moments into places |
| `globe_providers_test.dart` | 12 | Which query is asked, and which is not - the central rule of this part |
| `globe_map_test.dart` | 12 | That nothing is drawn as a point, and a count is not a place |
| `globe_screen_test.dart` | 11 | What the screen says it is showing, in every state it can be in |

The provider tests are the ones to read. `FakeGlobeApi` records `clusterCalls` and `momentCalls`
precisely so a test can assert **what was asked and what was not**: a wide view asks only for counts,
a busy narrow view asks only for counts, a sparse narrow view asks for both, and a response that
comes back truncated when the counts said it would fit falls back to the counts rather than drawing a
map that is missing Moments and looks finished.

### The client's lattice against the server's, and then deliberately broken

`GlobeLattice` (Dart) and `GlobeGrid` (C#) are one lattice written twice, and a drift between them
appears to a user as an empty map with no explanation rather than as a failure.

A throwaway Dart test emitted 404 camera rectangles - spans from 0.002 to 359 degrees, random
centres, the whole world, the widest box the Moment query accepts, and four antimeridian crossings -
each with the zoom the client would ask for and the cell count it computed. A throwaway xUnit test
fed the same rectangles to `GlobeBounds.Create` and `GlobeGrid.CellsWithin`.

```
404 cases → every cell count matched exactly
          → every rectangle accepted by GlobeBounds.Create
          → no view over the 1,024-cell cap
```

Then the Dart `cellSizeAt` was changed from `180 / 2^zoom` to `360 / 2^zoom` and the cross-check
failed, which is how it is known to have had teeth. Both tests were deleted afterwards: the result is
a proof about today's arithmetic, not a fixture either suite can keep. **If the server's lattice ever
changes, this is the check to run again.**

### Three test-harness problems that were product problems

| What the test complained about | What it had actually found |
|---|---|
| A timer still pending at teardown | Riverpod's automatic retry, hammering a public endpoint from every device showing a failed Globe |
| The strip said "Looking for public Moments" over a failed request | A failure arrives as a loading state *carrying* an error, so a type test on `AsyncError` misses it |
| A pre-set camera kept being overwritten | `onMapReady` published the pre-fit camera, so opening the tab made two requests, the first for nowhere |

None of the three was fixed in the test. The second time this phase that a test complaining about
something small named something real.

### One existing test changed

`navigation_state_test.dart` asserted the Globe placeholder's "Nothing to discover yet" to prove the
shell had left the Moment/Path area. It now asserts the Moment/Path screen is gone, which is what the
test is about: Globe is a live map and what it says depends on what its request did.

### Results actually observed on 2026-12-14 (Phase 8, part 4)

```
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test (x4 consecutively) → Passed:   418  (Domain.UnitTests)
                                 Passed:   233  (Application.UnitTests)
                                 Passed:   125  (Infrastructure.UnitTests)
                                 Passed:   163  (Api.IntegrationTests)
                                 939 total, 0 failures (53 new)
flutter test                   → 531, 0 failures (unchanged; the device is untouched)
```

Run four times in a row rather than once, following the rule part 3 arrived at the hard way, and
`GlobeEndpointTests` three further times on its own - because one of the new tests passed on its
first run and failed on its second, which is exactly what a single green run cannot tell you.

**1,470 tests across the project.** The 53 new ones are Globe's clustering (G-01, D-75):

| File | Tests | What it is really about |
|---|---|---|
| `GlobeGridTests.cs` | 30 (new) | The lattice: the derived zoom range, the closed edge, the wrap, and that no box falls between the two queries |
| `GlobeBoundsTests.cs` | 16 (+1) | The antimeridian, and that a world-wide rectangle is now a rectangle |
| `GlobeServiceTests.cs` | 15 (+7) | Two brakes with different shapes: a capped answer, and a refused question |
| `GlobeEndpointTests.cs` | 34 (+15) | The whole surface over the real host, including both leak tests |

### The cluster tests that would fail if the lattice leaked

The same discipline as part 3, applied to a query with two chances to leak rather than one - the
filter decides which rows are counted, and the cell assignment decides where the count is drawn.
Both leaks were introduced on purpose:

| Leak introduced | Tests that failed |
|---|---|
| Cells and centroids computed from `MomentLocation.Latitude` | `APublicMomentIsCountedInTheCellOfItsPublishedPoint`, `ManyMomentsAtOnePlaceAreOneClusterStandingOnOnePoint`, `TheExactCoordinateNeverAppearsInAClusterResponse` |
| Bounds compared against `MomentLocation.Latitude` | `ACellAroundTheRealCoordinateCountsNothing`, `ACellAroundThePublishedPointCountsIt`, part 3's two box tests, and two more whose premises stop holding |

What the first row does **not** break is the point of keeping them separate: a cell drawn around a
capture still counts nothing, because the filter was still correct and the row was never selected.
The filter and the projection are different leaks, so they are tested by different tests.

### A test that passed, then failed, and what replaced it

`APrivateMomentIsCountedNowhere` asserted that a tenth-of-a-degree box around a private capture
returned no clusters at all. It passed, and failed on the next run. The suite's coordinates are
random within one stretch of empty ocean and the test database persists between runs, so a box that
size eventually contains a stranger's published point - and a cluster carries no caption to filter
on, so the marker trick the rest of this class uses does not apply.

Replaced by `OnlyThePublicMomentsAtAPlaceAreCounted`, which captures a public, a private and an
Earth Mate Moment at one place and asserts the cell around its published point counts exactly one.
That is a stronger claim - it catches a join and a filter written in the wrong order, which the
original could not - and it does not care who else is on the map.

### Seventeen passing tests that did not test the thing

The first version of `GlobeEndpointTests` had seventeen tests, all green, and **not one of them
would have failed if the bounding box had filtered on the real coordinate instead of the published
one** - which is the single property the whole surface rests on, and the one that lets a client
binary-search a home address in about forty requests by halving the box.

Every box in those tests was drawn wide enough to contain both coordinates, because the published
point can be a kilometre away in an unknown direction and a test that wants to find its Moment has
to allow for that. A wide box contains the true point too, so both versions of the query pass.

The fix was two tests that draw a box about 220 m across: one around the capture, asserting the
Moment is **absent**, and one around the published point, asserting it is **present**. They need the
two coordinates to be far enough apart for such a box to exist, so a helper tries fresh places until
the offset clears 500 m - a 75% chance each, so ten attempts fail about once in a million runs, and
the helper throws rather than quietly weakening the assertion.

Then the leak was introduced on purpose - the four comparisons switched to the real columns - and the
suite re-run: **exactly those two failed and the other seventeen passed.** That is the only evidence
that a test of this kind works, and it took four minutes.

### A cast in a projection is a cast in SQL

`PublicLocationTests.ReadPlaceAsync` projected `(decimal?)location.PublicLatitude` to read the stored
point "as the column holds it". LINQ to Entities translates that to `CAST(... AS decimal(18,2))` -
SQL's default decimal, not the column's `decimal(6,3)` - so every read silently lost the third
decimal place.

The symptom was a published point measuring up to 1,720 m from its capture against a stated bound of
1,080 m, intermittently, in one test. Most of a day went into the write path on that evidence: the
EF configuration was changed, a second configuration was tried, and a 200,000-sample model of the
projector was built to find a worst case that did not exist. `SELECT TOP 5 PublicLatitude FROM
MomentLocations` ended it in one line - the stored values were `23.757`, correct to three places all
along - and the production change made on the wrong diagnosis was reverted.

Two things worth keeping from that. **Read the storage before accusing the writer**: one direct query
would have redirected the whole investigation at the start. And **`ThePublishedPointSurvivesTheColumnItIsStoredIn`
asserted a tautology** - that the stored value equalled itself rounded to three places, which a
two-place value satisfies perfectly - so it passed throughout. It now recomputes the point from the
anchor and the configured key and demands exact equality, which no reshaped value can satisfy.

### Three hosts that stopped starting

Adding four start-up tests took this suite from three self-configuring hosts to seven, and unrelated
tests began failing with `The logger is already frozen` from Serilog's bootstrap logger. The cause
was not the host count: `PublicLocationStartUpTests` had been written **outside**
`ApiIntegrationCollection`, so it built hosts in parallel with the collection - which is precisely
what that collection exists to prevent, as its own documentation says.

The first fix handed back a fresh bootstrap logger before each host built, which papered over a
race rather than removing it, and was deleted once the cause was found. The real fix is one
attribute. Four factories also each configured their own hosts, so every newly required setting
broke three of them; the shared minimum now lives in `MomentPathApiFactory.ApplyRequiredSettings`.

### Results actually observed on 2026-12-13 (Phase 8, part 2)

```
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test                    → Passed:   372  (Domain.UnitTests)
                                 Passed:   218  (Application.UnitTests)
                                 Passed:   125  (Infrastructure.UnitTests)
                                 Passed:   129  (Api.IntegrationTests)
                                 844 total, 0 failures (23 new)
flutter test                   → unchanged: 531, 0 failures (the device is untouched)
```

**1,375 tests across the project.** The new ones are the key and the publishing seam (I-38, D-73):

| File | Tests | What it is really about |
|---|---|---|
| `PublicLocationOptionsTests.cs` | 8 | Every way a key is refused, and that none of them echoes it |
| `MomentServiceTests.cs` | +6 | When a place publishes, and when it must not forget |
| `PublicLocationTests.cs` | 5 | The point as SQL Server actually holds it |
| `PublicLocationStartUpTests.cs` | 4 | That a host without a usable key will not start |

`AHostGivenAUsableKeyStarts` is the control, and it is there on purpose: without it the three
refusal tests above it would pass equally well against a host that could not start for any reason at
all.

### The test that wrote itself, and the duplication it exposed

Three integration hosts stopped starting the moment the key became required - 117 of them had
already done this in part 1 for the migration, and now `RateLimitEndpointTests` and
`ScheduledMediaMaintenanceTests` did it for configuration, each throwing
`OptionsValidationException` before a single test ran.

That is `ValidateOnStart` doing exactly its job, and the refusal tests were written straight from the
observed behaviour rather than from a guess about it. But four factories configuring their own hosts
means every future required setting breaks three of them, so the shared minimum moved into
`MomentPathApiFactory.ApplyRequiredSettings`, which all four now call. The misconfigured factory
calls it too and then overwrites the one setting it is varying - so those tests cannot pass because
some unrelated requirement happened to be missing.

### The assertion with a lower bound as well as an upper one

`Capture_OfAPublicMomentStoresAnApproximatedPointForThePlace` asserts the stored point is **more
than one metre** from the true coordinate as well as within the stated error. The upper bound is the
obvious half; the lower bound is the one that catches a publish that silently stored the real
coordinate, which is the failure that matters and the one an "is it approximately right?" assertion
would wave straight through.

### Results actually observed on 2026-12-13 (Phase 8, part 1)

```
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test                    → Passed:   372  (Domain.UnitTests)
                                 Passed:   204  (Application.UnitTests)
                                 Passed:   125  (Infrastructure.UnitTests)
                                 Passed:   120  (Api.IntegrationTests)
                                 821 total, 0 failures (39 new)
flutter test                   → unchanged: 531, 0 failures (the device is untouched)
```

**1,352 tests across the project.** The new ones are the public coordinate (A-02, D-72):

| File | Tests | What it is really about |
|---|---|---|
| `PublicLocationProjectorTests.cs` | 24 | Mostly what an observer cannot learn from the output |
| `PublicCoordinateTests.cs` | 9 | That there is no way to make one that keeps full precision |
| `MomentLocationTests.cs` | +6 | Computed once, frozen, and the allowance untouched |

**The test to read first is `ManyMomentsAtOnePlacePublishOneUnchangingPoint`.** It is the only one
here that would have failed against the design as written, and the failure it prevents is a home
address. Every other test in the file - the radius, the determinism, the validation, the
antimeridian, the poles - passes just as happily when the offset is keyed on the Moment instead of
the place, which is the version that averages back to the truth (D-72).

### A test that asserts a statistical property, and why it earns its place

`ThePublishedPointIsNotHuddledAroundTheTruth` samples four thousand places and asserts that between
20% and 31% of published points land inside half the radius, with the median between 600 m and
810 m. Distributional assertions are usually a bad idea in a unit suite - they are slow, they are
approximate, and they fail for reasons unrelated to the change in front of you.

This one is kept because the bug it catches is otherwise invisible. Offsetting uniformly over a disc
requires scaling the radius by the **square root** of the derived value; scaling by the value itself
is the natural thing to write, it is one character shorter, and it produces points that are all
still inside the radius, still deterministic, still unbiased in direction. Every other test in the
file passes. The only visible symptom is that the published point has quietly become a much better
estimate of the true one - half the points inside half the radius instead of a quarter - which is to
say the privacy guarantee is weaker than the number it advertises. The thresholds were checked
against the broken form: it yields 0.50 and 500 m, failing both assertions decisively rather than
marginally.

The sample counts are chosen so the whole file runs in under 100 ms. Nothing here touches I/O.

### What the suite caught before a human did, in this part

Adding three mapped properties to `MomentLocation` without a migration broke **117 of the 120
integration tests at once**, every one of them with
`PendingModelChangesWarning: The model for context 'MomentPathDbContext' has pending changes`.
Including the ones that never touch the database - `Liveness_ReportsHealthyWithoutTouchingTheDatabase`
fails too, because the test host migrates on start-up and the host never starts.

That is the guard doing exactly what it was configured to do (O-03), and it is worth recording how
*loud* it is: the failure is not a subtle wrong answer in the one test that reads the new column, it
is the entire integration suite refusing to run. A schema drift cannot reach a deployed database
through this suite, because nothing downstream of the drift gets to pass.

### Results actually observed on 2026-12-13 (Phase 5, part 10)

```
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test                    → Passed:   333  (Domain.UnitTests)
                                 Passed:   204  (Application.UnitTests)
                                 Passed:   125  (Infrastructure.UnitTests)
                                 Passed:   120  (Api.IntegrationTests)
                                 782 total, 0 failures (45 new)
flutter test                   → unchanged: 531, 0 failures (the device is untouched)
```

**1,313 tests across the project.** The new ones are the two maintenance passes (I-37, D-71):

| File | Tests | What it is really about |
|---|---|---|
| `MediaMaintenanceServiceTests.cs` | 16 | Mostly what the passes refuse to do |
| `FileSystemMediaMaintenanceTests.cs` | 15 | What is on the disk afterwards, against real bytes |
| `MomentAssetTests.cs` | +7 | The stamp, and the two values a pass must not move |
| `MediaMaintenanceTests.cs` | 6 | The whole path over the real host, SQL Server and a real disk |
| `ScheduledMediaMaintenanceTests.cs` | 1 | That the schedule runs at all |

Three of the service tests are the ones to read first, and all three are about refusal: the sweep
spares a file inside the grace period, the sweep deletes nothing when the database reports no keys
at all, and a strip never writes an orientation of `Normal` over one already known. This is the only
code in the product that deletes a file nobody asked it to.

### A test that had endorsed the bug

The stripping pass was written to ask repeatedly for "the oldest outstanding rows" and to stop when
a batch made no progress, and there was a unit test asserting exactly that. It passed.

It was wrong, and the integration suite showed it on the first run: a row that cannot be stripped
stays unstamped, so it stays outstanding, so it stays oldest, so **a full batch of them hides
everything behind it for ever.** The test database holds asset rows from every previous run whose
files are long gone - the media root is disposable and the database is not - and fifty of those rows
stalled the pass before it reached the row the test had planted. The same shape arrives in
production after a restore or a lost volume.

The lesson is not "write integration tests". It is that **the unit test and the code were written
with the same mistaken idea in mind**, so the test could only confirm it. What caught it was a test
written against a world nobody had arranged: a database somebody else's runs had filled.

The fix - keyset pagination on `(StoredAt, Id)`, with the cursor advancing before anything can fail
- made the "no progress" guard unnecessary, and it was deleted. The simpler design was the correct
one.

### Assertions that are deliberately "at least one"

`MediaMaintenanceTests` asserts `result.Stripped >= 1` rather than `== 1`, and the imprecision is
deliberate. The test database persists between runs and the media root does not, so a pass
legitimately reports dozens of missing files alongside the single row a test planted. Tightening
those assertions would mean either wiping the database between runs - losing the very condition that
found the defect above - or asserting something that is not true.

### The one thing the suite had to switch back on

The whole integration suite sets `MediaMaintenance:Enabled` to false, because a sweep running on a
timer against the same media root the suite writes to and deletes out of would be worse than an
untested sweep. Every other maintenance test therefore drives the passes by hand.

That left the background service's own loop never executed anywhere - an inverted `Enabled` check or
a first tick that threw would have shipped looking tested. `ScheduledMediaMaintenanceTests` starts a
separate host with the schedule live, no startup delay and its own media root, plants a backdated
orphan, and polls for up to 30 seconds for it to disappear. Polled rather than slept through,
because the first tick happens on start-up and a fixed sleep would be either flaky or slow.

### Results actually observed on 2026-12-13 (Phase 5, part 9)

```
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test                    → Passed:   326  (Domain.UnitTests)
                                 Passed:   188  (Application.UnitTests)
                                 Passed:   110  (Infrastructure.UnitTests)
                                 Passed:   113  (Api.IntegrationTests)
                                 737 total, 0 failures (101 new)
flutter analyze                → No issues found!
flutter test                   → All tests passed!  531 tests (14 new), in 53s
```

**1,268 tests across the project.** The new ones are metadata stripping (M-06, D-70):

| File | Tests | What it is really about |
|---|---|---|
| `JpegMetadataTests.cs` | 35 | That the picture survives exactly and the metadata does not; 6 of the 23 methods are files it must refuse |
| `Mp4MetadataTests.cs` | 17 | That not one byte moves, and that `mdat` is never walked into |
| `MediaOrientationTests.cs` | 32 | That the numbers are EXIF's numbers, and nonsense reads as silence |
| `FileSystemMediaStoreTests.cs` | +7 | What is actually on disk afterwards, and what a refusal leaves behind |
| `MomentAssetTests.cs` | +3 | That a video may not carry an orientation |
| `MomentServiceTests.cs` | +2 | That the service does not drop the value on its way to the row |
| `MomentEndpointTests.cs` | +5 | Including the one end-to-end test: a coordinate goes in, and the served bytes come back without it |
| `media_orientation_test.dart` | 10 | The wire, the row, and a stored number no enum has |
| `moment_viewer_screen_test.dart` | +2 | That a downloaded photograph is turned, and an unrotated one is not wrapped |
| `moment_sync_handlers_test.dart` | +1 | That the row records what the server rescued |
| `schema_migration_test.dart` | +1 | The schema-3 upgrade, which is the test the next item is about |

`Media_IsServedWithoutTheMetadataItArrivedWith` is the one to read first. It is the only test that
covers the whole path - upload, strip, store, serve, through the real endpoint against real SQL
Server and a real disk - and it is the one that fails if any later feature starts serving the bytes
from somewhere else.

### The migration bug that only the *old* paths could catch

Four tests failed at once, and all four were migrations the change had nothing to do with: schema 1
to current, schema 2 to current, and the two upgrades that run both steps. The schema-4 path - the
new one - passed.

Drift's `createTable` builds a table from the class as it stands *today*, so the schema-3 step hands
a device arriving from schema 1 or 2 a `captured_moments` that already has `media_orientation` in
it. The schema-4 step then tried to add the column again, SQLite refused with "duplicate column
name", and the whole upgrade failed - which on a real device means the app does not open.

**This is the entire argument for testing each upgrade path rather than each upgrade step.** "Each
step works" and "the sequence works" are different statements, and this bug lived only in the gap
between them. A schema-3 fixture and a 3-to-4 upgrade test now exist beside the schema-1 and
schema-2 ones, built the same way: create everything with the current code, capture a real Moment
through the real DAO, then drop the one column the newer schema added.

### Real JPEG bytes are needed sooner than expected

`Image.memory` resolves its bytes through the platform codec, so a test that hands it filler throws
"Invalid image data" **while the widget is being built**, and a *malformed* PNG gets further still,
failing only when a frame is painted - the harder version of the same mistake. The viewer tests
therefore use a real two-by-one PNG, generated with correct CRCs rather than copied, and two pixels
wide so that a rotation has something to do.

### Results actually observed on 2026-12-12 (Phase 5, part 8)

```
flutter analyze                → No issues found!
flutter test                   → All tests passed!  517 tests (55 new), in 50s
dotnet test                    → unchanged: 636, 0 failures
```

**1,153 tests across the project.** The 55 new ones are the viewer and the edit path:

| File | Tests | What it is really about |
|---|---|---|
| `moment_editability_test.dart` | 14 | **The second cross-stack contract**, after the grapheme counter |
| `moment_edit_service_test.dart` | 18 | A refused edit leaving nothing half-applied |
| `moment_viewer_screen_test.dart` | 22 | That a frozen control is explained rather than merely dead |
| `moment_panel_test.dart` | +1 | A tile opening its own Moment |

`moment_editability_test.dart` is the one to read first, for the same reason `moment_text_test.dart`
was: it is half of an agreement rather than a test of one file. It uses **the same coordinates, the
same northward offsets and the same expected verdicts as `MomentTests.EvaluateEditLocation_*` on the
server**, including both inclusive boundaries - exactly 100 m away is permitted, and a fix accurate
to exactly 100 m is still good enough. If either side moves, the other fails.

### A third trap: real file I/O never completes under the fake clock

The replacement-upload test tapped its button and **nothing happened** - no error, no exception, no
failed expectation except the one at the end. The upload path checks the file exists, measures it
against the size ceiling and then adopts it, which is three real filesystem calls, and under
`flutter_test`'s fake async those futures never complete.

The rule, now stated generally: **if the code under test touches the disk, the pump has to happen
inside `tester.runAsync`.** Part 7 hit the same thing with `Image.file` and wrote it down as a note
about images; it is not about images. It is about real I/O, and the symptom - a tap that silently
does nothing - is far harder to read than a failure.

### Results actually observed on 2026-12-12 (Phase 5, part 7)

```
flutter analyze                → No issues found!
flutter test                   → All tests passed!  462 tests (59 new), in 41s
dotnet test                    → unchanged: 636, 0 failures
                                 (291 domain, 186 application, 51 infrastructure, 108 API)
```

**1,098 tests across the project.** The 59 new ones are the camera and the screens:

| File | Tests | What it is really about |
|---|---|---|
| `moment_capture_controller_test.dart` | 25 | The rules: the cap stops itself, no camera is not fatal, no fix is |
| `moment_capture_screen_test.dart` | 18 | **That there is no picker**, and that the controls are reachable |
| `moment_panel_test.dart` | 16 | Never showing a queued Moment as saved |

### Two testing traps this part walked into, both worth knowing before the next screen

**1. The default widget-test surface is 800x600, which is a shape no phone has.** It is wider than
it is tall, and that is exactly the shape that hides a layout fault on a screen built around a
camera preview: a full-width 3:4 preview is short on a landscape surface and taller than the screen
on a portrait one. The capture tests now set a phone-shaped surface (1080x2340 at 2.625) and reset
it in teardown, and one test asserts that the shutter and the save button are inside it without
scrolling.

The *way* the fault presented is the lesson. A `ListView` does not build what is off screen, so
eleven tests failed with "could not find caption" and "found 0 widgets with key save-moment" -
**a missing widget and an unreachable widget look identical to a finder.** The quick fix, a bigger
test surface, would have turned all eleven green and left the screen unusable on a phone.

**2. Cancelling a drift query stream posts a zero-duration `Timer`, and it can take a whole file
down.** If a `ProviderScope` watching a drift stream is only unmounted by the framework's own
end-of-test frame, the timer is created with no pump left to run it: `flutter_test` fails that test
for a pending timer and **every later test in the file reports "did not complete"** after a long
stall. This is what made `flutter test` appear to hang for twenty minutes.

Two ways out, both now in use:

* **Override the provider** with a plain `Stream.value`, where the test has no business touching
  the database. `navigation_state_test.dart` already did this for the outbox counts, with a comment
  explaining the trap, and now does it for the captured Moments too - which is how two
  **pre-existing** navigation tests came to fail the moment `MomentPanel` replaced its placeholder.
* **Take the tree down inside the test**, where the list itself is the thing under test:
  `pumpWidget(SizedBox.shrink())` then `pump(Duration(milliseconds: 1))`. The duration is required -
  `pump()` with no argument schedules a frame without advancing the fake clock and leaves a
  zero-duration timer exactly as pending as it was. In `moment_panel_test.dart` this is a wrapper
  every test goes through rather than a line each one remembers, because a test that forgets it
  does not just fail itself.

**A third, smaller one:** `scrollUntilVisible` insists on exactly one `Scrollable` and a screen with
a `TextField` has two, since the field carries its own. Name the one a user would drag.

**And a real file read needs real time.** `Image.file` resolves its bytes off a real disk, so the
widget has to be *built inside* `tester.runAsync` for the read to complete at all - otherwise the
error builder never runs and the test asserts against a frame the user never sees. **This turned
out to be narrower than the real rule**, which part 8 found the hard way: it is not about images, it
is about any code under test that touches the disk.

### Results actually observed on 2026-12-11 (Phase 5, part 6)

```
flutter analyze                → No issues found!
flutter test                   → All tests passed!  403 tests (77 new)
dotnet test                    → unchanged: 636, 0 failures
```

**1,039 tests across the project.** The 77 new ones are the device's Moment data tier:

| File | Tests | What it is really about |
|---|---|---|
| `moment_text_test.dart` | 17 | **The grapheme contract with the server**, fixture for fixture |
| `moment_draft_test.dart` | 10 | The checks the device applies before anything is written |
| `moment_dao_test.dart` | 14 | Row and queue entry together; a refusal kept, not discarded |
| `moment_capture_service_test.dart` | 10 | What is on the disk afterwards, against a real directory |
| `moment_sync_handlers_test.dart` | 14 | Which failures are retried, and which the user is told about |
| `moment_media_store_test.dart` | 10 | Files moved, named, replaced and removed |
| `schema_migration_test.dart` | +2 | Schema 3, from schema 2 **and** from schema 1 |

`moment_text_test.dart` is the one to read first, because it is half of a cross-stack agreement
rather than a test of one file: the same fixtures with the same expected numbers appear in
`MomentTextTests` on the server. If either side's counting moves, the other side fails.

The schema-2 fixture is **constructed rather than copied**: the current code creates everything,
data is recorded through the real DAO, then the Moment table and the version marker are taken back
out. A hand-copied `CREATE TABLE` would drift away from what schema 2 actually meant; this cannot.
Schema 1 is still written out literally, because its outbox columns had different types and it
cannot be built by removing things from the current schema.

**One test here previously proved nothing, and that is worth recording.** The orphaned-file test
forced a failure by closing the database underneath the service - and drift did not fail, so the
capture succeeded and the assertion about cleanup was never reached. It now uses a store whose
write throws. A test that passes for the wrong reason is worse than no test, because it is a claim
nobody will re-check.

### Results actually observed on 2026-12-11 (Phase 5, part 5)

```
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test                    → Passed: 291  (Domain.UnitTests)
                                 Passed: 186  (Application.UnitTests)
                                 Passed:  51  (Infrastructure.UnitTests)
                                 Passed: 108  (Api.IntegrationTests)   ← 40 new
                                 Failed: 0, Total: 636
```

**40 integration tests for the Moment endpoints**, against the real host, the real service, real
SQL Server and real files on a real disk. Each signs in a fresh account, because the allowance is
per user and per place: two tests sharing an account would charge each other's uploads and fail in
an order-dependent way that would take an afternoon to understand.

What they cover that a unit test cannot: the free tier being spent over HTTP and then refusing a
third upload with `rewarded_ad_required`; a retry of one capture resolving to the first Moment with
its second set of bytes discarded; a second Moment at one place at one instant refused by the
unique index's rule; a swap charged like an upload; a removal that frees the slot without refunding
the free upload; a PNG wearing a JPEG's content type refused as unreadable; a 60-second MP4 refused
on the length the server measured from the file; an edit from a kilometre away refused as outside
the radius; an edit whose fix is too vague to place anybody refused rather than permitted; text and
visibility changed from anywhere; a stranger getting 404 from the detail, media and delete routes;
and the published OpenAPI document describing capture as `multipart/form-data` and not
`application/json`.

**One test found a rule rather than a bug.** A list test dated two Moments two days apart in the
future and was refused as clock skew - the ≤24 h rule working exactly as intended. Recorded because
a test fixture that has to be legal is a sign the rule reaches far enough.

### Results actually observed on 2026-12-11 (Phase 5, part 4)

```
dotnet restore                 → no NU1903 advisories (three were found and fixed; see D-65)
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test                    → Passed: 291  (Domain.UnitTests)
                                 Passed: 186  (Application.UnitTests)
                                 Passed:  51  (Infrastructure.UnitTests)   ← new project
                                 Passed:  68  (Api.IntegrationTests)
                                 Failed: 0, Total: 596
dotnet ef database update      → Done. 20261211161306_MomentSchema applied to MomentPath
sqlcmd (verification)          → MomentLocations, Moments, MomentAssets present with the
                                 expected unique indexes; migration history shows three rows
```

**A fourth suite, `MomentPath.Infrastructure.UnitTests`**, because the media store and the MP4
duration reader need no database and the integration suite requires SQL Server. It runs against a
**real temporary directory**, one per test, rather than an abstraction over the filesystem: almost
everything worth testing there is about what is left on disk, and a fake filesystem would make all
of it pass without being true.

The API suite also now points `MediaStorage:RootPath` at a disposable directory. The default root
is a real path on this machine, and a test suite must never write into it - or delete out of it.

**What the 51 are about.** `Mp4DurationTests` (27) is mostly refusals: 18 of its cases are files it
must not read a duration out of, because it is a hand-written parser of attacker-controlled input.
`FileSystemMediaStoreTests` (24) is mostly about what is on disk afterwards - a refused upload
leaving an empty directory, a key that cannot escape the root, a ceiling applied while copying
rather than after, and a date shard that does not move when the same instant arrives from another
time zone.

### Results actually observed on 2026-12-11 (Phase 5, part 3)

```
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test                    → Passed: 291  (Domain.UnitTests)
                                 Passed: 186  (Application.UnitTests)
                                 Passed:  68  (Api.IntegrationTests)
                                 Failed: 0, Total: 545
```

New in part 3: `MomentServiceTests` (58), on a `FakeMomentStore` and a `FakeMediaStore`. Both fakes
model the behaviour the service depends on rather than the easiest thing that compiles: the store
enforces the unique index on the device identifier and returns location candidates **by grid cell
only**, never applying the radius, and the media store reads the stream it is given and records
every key it was asked to delete. A fake that answered "the location near here" would make every
test of the hybrid lookup pass without the lookup existing.

Seven of those 58 failed on the first run, and all seven were faults in the tests rather than in the
service: a request helper that built a Moment carrying nothing, two captures at one place sharing a
timestamp and so hitting the duplicate rule, and two assertions that expected an empty media store
while the earlier free photos were still - correctly - in it.

### Results actually observed on 2026-12-11 (Phase 5, part 2)

```
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test                    → Passed: 291  (Domain.UnitTests)
                                 Passed: 128  (Application.UnitTests)
                                 Passed:  68  (Api.IntegrationTests)
                                 Failed: 0, Total: 487
```

The Flutter suites were not re-run: nothing on the device side changed in part 2. Phase 5 has added
146 backend tests so far - 61 in part 1 and 85 in part 2 - all of them in the domain, because that
is all of the phase that exists.

New in part 2: `MomentTests` (40), `MomentAssetTests` (22), `MomentMediaFormatTests` (18), and five
more in `MomentLocationTests` for the replacement path.

**What those 85 are mostly about.** The ones worth naming are the ones a plausible implementation
gets wrong while still looking correct: an edit permitted by a fix accurate to 400 m, which cannot
place anyone inside a 100 m circle; a replacement refused for capacity when a replacement is
precisely what frees a slot; a video stored with no duration, which is M-03 not enforced; a
replacement written over the file it replaces; and `image/svg+xml` accepted as an image.

### Results actually observed on 2026-12-02 (Phase 4)

```
dotnet build                   → Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test                    → Passed: 145  (Domain.UnitTests)
                                 Passed: 128  (Application.UnitTests)
                                 Passed:  68  (Api.IntegrationTests)
                                 Failed: 0, Total: 341
flutter analyze                → No issues found!
flutter test                   → All tests passed! (293)

Phase 3 figures, for comparison: 260 backend, 208 Flutter.
```

New in Phase 4: 81 backend tests (41 domain, 21 application, 19 integration) and 85 Flutter tests.

**What the Phase 4 tests are mostly about.** Almost none of them check layout or arithmetic. They
check claims: that a gap is never bridged, that simplification cannot move a measurement, that an
unknown is reported as unknown rather than as zero, and that a figure is not quietly derived from
the server's clock. Each of those is a property a plausible implementation gets wrong while still
producing a map that looks perfectly fine.

Three are worth naming because the mistake they forbid is the tempting one:

- `no polyline contains points from two segments` - flattening a journey into one point list draws
  a tidier line and asserts a route nobody recorded.
- `SimplificationNeverChangesTheDistance` - reads one journey at four tolerances and asserts one
  distance. Measuring the line you are about to draw looks tidier and shortens every journey.
- `StatisticsDisagreeWithTheRunningTotalWhenAGapWasBridged` - asserts the two figures *differ*,
  pinning the gap-aware distance as intended behaviour rather than letting the difference drift
  into a bug report.

### Defects the Phase 4 tests found

1. **Douglas-Peucker could burn twenty seconds on a read endpoint.** A test built from 20,000
   fixes shaped as the algorithm's worst case - each point on the opposite side of its own chord,
   so almost none can be discarded - took about twenty seconds, and took the whole domain suite
   from 0.5 s to 22 s with it. The fix was not a smaller test: the input is now strided down to at
   most 6,000 points before the recursion runs (D-44), the same case completes in well under a
   second, and three tests pin the bound, the even sampling and the response time. Shrinking the
   fixture would have hidden a real cost in a real endpoint.
2. **The route parser could be killed by a map literal.** `JourneyRoute.fromJson` cast nested
   objects with `as Map<String, dynamic>`, which throws on a `Map<dynamic, dynamic>` - what a Dart
   literal or a value rebuilt from a cache produces. Every other read in that file tolerates input
   it did not expect, so this was the single place a whole journey screen could be lost to a type.
   Found by a widget test passing `const {}`, and fixed with one safe reader used everywhere.
3. **A test fixture that was internally inconsistent.** The two-segment route fixture reported ten
   minutes of recording for two ten-minute stretches, which made an assertion match the wrong row
   by coincidence. Corrected in the fixture rather than worked around in the assertion.

### Verified over a real socket

As in Phase 3, the endpoints were probed over an actual HTTP connection rather than only
in process:

| Request | Actual response |
|---|---|
| `GET /api/v1/journeys/abc/route` with no token | `401` `{"error":{"code":"unauthenticated",...}}` |
| `GET .../route?simplifyToleranceMeters=-5` with no token | `401` — the gate is the attribute, not the payload, as in Phase 3 |
| `GET /api/v1/journeys?from=...&to=...` with no token | `401` |
| `GET /openapi/v1.json` | the route path is published; `RoutePointResponse` carries `at`/`lat`/`lon`/`acc`; `from` and `to` are `date-time`; gap reasons are names, not integers |

An **authenticated** socket probe is still not possible without a device sign-in (I-21), because
only the test host substitutes Google's verifier. The integration suite is therefore the
authenticated evidence, running the real host with every other component in production form.
