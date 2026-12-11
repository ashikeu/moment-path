# Moment Path — Requirements Traceability

Last updated 2026-12-11 (Phase 5).

**Status vocabulary:** Proposed · Pending Approval · Approved · Implemented ·
Partially Implemented · Tested · Verified · Deferred · Blocked · Rejected.

Phases 0 to 3 are complete. A row says **Verified** only when a command was actually run and
its output seen; a row that is built but untested, or built but unproven on a device, says so
instead of borrowing the stronger word.

---

## Legend for the columns

- **Req** — requirement identifier used across the documentation set.
- **Architecture** — where the design lives once written.
- **Implementation** — code location once written.
- **Tests** — the test that proves it, once executed.
- **Status** — the single most accurate label from the vocabulary above.

---

## Foundation

| Req | Requirement | Architecture | Implementation | Tests | Status |
|---|---|---|---|---|---|
| F-01 | Flutter project exists, analyses and tests clean | ARCHITECTURE 3 | `mobile/` | `flutter analyze`, `flutter test` | **Verified** 2026-11-25 |
| F-02 | Backend solution exists and builds clean | ARCHITECTURE 2.1 | `backend/` | `dotnet build` | **Verified** 2026-11-25 |
| F-03 | Durable documentation and decision records | this document set | `docs/` | n/a | **Implemented** 2026-11-25 |
| F-04 | SQL Server connectivity from the API | DATABASE 1 | `InfrastructureServiceCollectionExtensions`, `MomentPathDbContext` | `Readiness_ReachesSqlServer` (real instance) | **Verified** 2026-11-25 |
| F-05 | Structured logging with token, secret and GPS redaction | API 3, DECISION D-13/D-14 | `SensitiveDataRedactor`, Serilog config | `SensitiveDataRedactorTests` (59 cases) | **Verified** 2026-11-25 |
| F-06 | Consistent error envelope and stable error codes | API 3 | `ApiError`, `ErrorCodes`, `GlobalExceptionHandler`, `ApiErrorResults` | `UnmatchedRoute_ReturnsTheStandardErrorEnvelope`, `GlobalExceptionHandlerTests` | **Verified** 2026-11-25 |
| F-07 | API versioning | API 1 | `Program.cs`, `PingController` | `Ping_ReturnsTheVersionedContract`, `Ping_RejectsAnUnknownApiVersion` | **Verified** 2026-11-25 |
| F-08 | Shared offline outbox and synchronisation infrastructure | ARCHITECTURE 3.3, DATABASE 5 | `OutboxEntries`, `OutboxDao` | `outbox_dao_test.dart` (17 tests) | **Verified** 2026-11-25 |
| F-09 | Release-APK configuration and runtime base-URL override | ARCHITECTURE 4, D-06 | `AppConfig`, `ApiEnvironment`, `DeveloperSettingsScreen` | `api_environment_test.dart`, `developer settings reports the address actually in use` | **Implemented and tested**; device confirmation outstanding |
| F-10 | In-app diagnostics view | ARCHITECTURE 4 | `DiagnosticsScreen` | none yet — needs a faked HTTP layer | **Implemented**, not tested |
| F-11 | Rate limiting | API 4 | `Program.cs` global limiter | none — would need 301 requests | **Implemented**, not tested |
| F-12 | Design system and all seven UX states | ARCHITECTURE 3.1 | `tokens.dart`, `app_theme.dart`, `state_views.dart` | sync banner cases in `navigation_state_test.dart` | **Partially tested** |
| F-13 | Navigation with per-area state preservation | ARCHITECTURE 3.2 | `app_router.dart`, `AppShell` | `navigation_state_test.dart` (12 tests) | **Verified** 2026-11-25 |
| F-14 | Release signing configuration | DECISION D-18 | `android/build.gradle.kts`, `key.properties.example` | release APK build | **Blocked** on I-19 — wired, no keystore |

## Authentication and identity

| Req | Requirement | Architecture | Implementation | Tests | Status |
|---|---|---|---|---|---|
| A-01 | Google Sign-In is the only authentication method | AUTHENTICATION 1 | `AuthController`, `SignInScreen`, `AuthController.cs` | `a signed-out user is sent to the sign-in screen` | **Verified** 2026-11-25 |
| A-02 | No password, forgot-password or reset-password flows anywhere | AUTHENTICATION 1 | no such code exists | `the sign-in screen offers only Google` — asserts absence of every such affordance and of any text input | **Verified** 2026-11-25 |
| A-03 | Backend independently verifies Google ID tokens: signature, issuer, audience, expiry, subject | AUTHENTICATION 3 | `GoogleIdTokenVerifier` using `GoogleJsonWebSignature.ValidateAsync` with explicit audience | `SignIn_RejectsEveryKindOfBadToken` (7 rejection classes), `SignIn_RejectsATokenGoogleDoesNotVerify` | **Implemented and tested through the abstraction**; the live Google path awaits manual device sign-in (I-21) |
| A-04 | Google `sub` is the identity key, never email | AUTHENTICATION 4, DATABASE 3 | `ExternalIdentity`, unique index on (Provider, Subject), non-unique email index, `AuthenticationStore.LinkOrGetExistingAsync` | `ReturningSignIn_TreatsADifferentSubjectAsADifferentPerson`, `SignIn_ConcurrentFirstTimeRequestsCreateExactlyOneAccount` | **Verified** 2026-11-25 |
| A-05 | Backend issues its own session: short JWT plus hashed opaque refresh token, rotation, reuse detection, revocation | AUTHENTICATION 5–6 | `JwtTokenService`, `AuthenticationService`, `UserSession` | `UserSessionTests`, `AuthenticationServiceTests` (rotation, replay, expiry), `AuthenticationEndpointTests` | **Verified** 2026-11-25 |
| A-07 | Session tokens stored in platform secure storage, never alongside ordinary settings | AUTHENTICATION 10 | `TokenStore` on `flutter_secure_storage` | `auth_tokens_test.dart`, `auth_controller_test.dart` restore cases | **Verified** 2026-11-25 |
| A-08 | Device must never refresh twice in parallel (server treats reuse as theft) | AUTHENTICATION 6 | `AuthController.forceRefresh` single-flight | `concurrent renewals send the refresh token exactly once` | **Verified** 2026-11-25 |
| A-09 | Authentication endpoints rate limited separately from the rest | API 4, AUTHENTICATION 8 | `RateLimitOptions`, `RateLimitPolicies.Authentication` | `Authentication_RejectsBeyondItsLimitWithTheStandardEnvelope`, `HealthEndpointsAreExemptFromThrottling` | **Verified** 2026-11-25 |
| A-06 | Release keystore SHA-1 registered for Google OAuth | DECISION D-18 | signing config wired | release APK inspected with `apksigner` | **Blocked** on I-19 — fingerprint mismatch |

## Your Path — tracking and journeys

| Req | Requirement | Architecture | Implementation | Tests | Status |
|---|---|---|---|---|---|
| P-01 | Tracking only after explicit activation, never silently | LOCATION_TRACKING 1 | `TrackingRecorder.start` is reachable only from the Start button. **Corrected 2026-12-02:** this row previously said `autoRunOnBoot` is false, which D-40 reversed on 2026-11-27. The guarantee is now the guard in `TrackingTaskHandler.onStart`, which stops a service that starts with no open journey, plus the package refusing to restart a deliberately stopped service | `opens not recording, with nothing recorded`, `ignores fixes when no journey is open`, `a service started with no open journey stops instead of recording`, `a journey the user stopped is never resumed` | **Verified** 2026-12-02 |
| P-02 | Onboarding explains permissions, battery and privacy; home location confirmed by the user | LOCATION_TRACKING 9 | `PathPanel` permission states and the profile picker's battery wording | `path_panel_test.dart` (8 tests, one per state) | **Partially implemented.** The permission and battery halves are built and tested; home-location confirmation moves to Phase 8 with I-16 and I-09 |
| P-03 | Best-effort background tracking with adaptive, battery-conscious sampling | LOCATION_TRACKING 2, 4, 8 | `GeolocatorLocationSource`, `TrackingProfile`, `ForegroundTrackingServiceHost`, `BackgroundReadiness` | `location_filter_test.dart` profile cases; `background_survival_test.dart` readiness group | **Implemented to the limit of what the platform allows** (D-40, D-41), with the remaining limits stated on screen. **Not verified on a device** (I-24). Battery cost unmeasured (I-25) |
| P-04 | Explicit start, pause, resume, stop, plus status surfaces | LOCATION_TRACKING 6 | `TrackingRecorder`, `TrackingController`, `JourneysController` | `tracking_recorder_test.dart` lifecycle groups; `Lifecycle_PauseResumeAndCompleteAreIdempotent` | **Verified** 2026-11-26 |
| P-05 | Offline recording with queue, retry, de-duplication and recovery | ARCHITECTURE 3.3, LOCATION_TRACKING 7 | `OutboxWorker`, `trackingOutboxHandlers`, `TrackingPayloads` | `outbox_worker_test.dart` (13 tests), `tracking_sync_handlers_test.dart` (12 tests) | **Verified** 2026-11-26 |
| P-06 | Location validation pipeline: accuracy, drift, duplicates, impossible speed, out-of-order, invalid coordinates | ARCHITECTURE 2.4, LOCATION_TRACKING 4 | `LocationFilter`, `RawLocationPoint.Create` | `location_filter_test.dart` (13 tests), `RawLocationPointTests` | **Verified** 2026-11-26 |
| P-07 | Raw GPS data preserved and recoverable despite simplification | ARCHITECTURE 2.4, LOCATION_TRACKING 3 | `RawLocationPoints` and `location_fixes`, both append-only; `ExclusionReason` beside each fix | `Create_KeepsAnExcludedFixRatherThanDiscardingIt`, `an excluded fix is stored with its original values but shapes nothing`, `an excluded fix is still synchronised` | **Verified** 2026-11-26 |
| P-08 | Gaps modelled explicitly and never bridged into continuous routes | ARCHITECTURE 2.4, LOCATION_TRACKING 5, JOURNEY_VISUALISATION 2 | Recording: `TrackingGap`, `tracking_gaps`, six reasons. Rendering: `JourneyRoute` splits a route at every recorded gap and the wire contract carries separate segments, so a client is never handed one list it could join (D-45); `JourneyMap` emits one `Polyline` per segment | `TrackingGapTests`, `Gaps_AreStoredAsRowsAndClosedOnTheSecondReport`, the `interruptions` group, `Build_SplitsAtAGapInsteadOfBridgingIt`, `Route_SplitsAtAGapAndNeverBridgesIt`, `no polyline contains points from two segments` | **Verified end to end** 2026-12-02 |
| P-09 | Journey visualisation: multiple lines, Single Line mode, colours, date and time filters, details | JOURNEY_VISUALISATION 1-5 | `JourneyMap` (one polyline per segment, per-journey colours, Single Line mode, gap and endpoint markers), `JourneyHistoryScreen` (preset and custom date filters), `JourneyDetailScreen` (route, statistics, every interruption listed), `GET /journeys/{id}/route`, `from`/`to` on `GET /journeys` | `journey_map_test.dart` (16), `journey_history_screen_test.dart` (17), `journey_detail_screen_test.dart` (20), `journey_filter_test.dart` (19), `JourneyRouteEndpointTests` (19) | **Implemented and tested** 2026-12-02. Not yet seen on a device (I-24); tile provider still open (I-10) |
| P-10 | Journey statistics mathematically valid, never estimated-as-measured | LOCATION_TRACKING 3, 9, JOURNEY_VISUALISATION 3 | `JourneyRouteStatistics` is the authoritative figure: gap-aware distance, recorded time as the sum of segments, average over recorded time only, device-reported top speed never derived from two fixes, and every unknown absent rather than zero (D-46). Simplification cannot touch any of it (D-44). The running total on `Journey` is still shown in the list, prefixed with a tilde | `JourneyRouteTests` (22), `JourneyRouteServiceTests` (21, including `SimplificationNeverChangesTheDistance` and `StatisticsDisagreeWithTheRunningTotalWhenAGapWasBridged`), `GeoTests`, `tracking_formats_test.dart` | **Verified** 2026-12-02 |
| P-11 | Recovery across reboot, process death, permission revocation, GPS loss | LOCATION_TRACKING 5, 6, 8 | `TrackingRecorder.adoptOpenJourney`, `reportUnavailable`, `tick`, `TrackingTaskHandler.shouldStopImmediately` | `restart recovery` group (6 tests), `interruptions` group (6 tests), `background_survival_test.dart` restart group (4 tests) | **Implemented and tested in logic; the device behaviour is I-24.** Recording resumes after a reboot by requirement (D-40), guarded so a stopped journey never resumes, and the outage is always recorded as a gap |

## Your Moment — capture and lifecycle

| Req | Requirement | Architecture | Implementation | Tests | Status |
|---|---|---|---|---|---|
| M-01 | In-app camera only; no gallery or file import | DECISION D-50 | `MomentMediaFormat` accepts `image/jpeg` and `video/mp4` only and the server chooses the extension (D-60); `MomentService.CaptureAsync` takes **one** upload and there is no batch path | `MomentMediaFormatTests` (18), `Capture_RefusesAnythingTheCameraDoesNotProduce` | **Partially implemented** 2026-12-11. The server-side half of "no import" is a whitelist of exactly what the app's own camera produces, plus the absence of any multi-upload entry point. The absence of a picker in the app is still to be built and reviewed for |
| M-02 | 2 free photos per location, maximum 5, extra by rewarded ads, **enforced server-side** | DECISIONS D-49, D-63 | `MomentLocation` holds the counters; `MomentService.ChargeAndStoreAsync` applies them, and the nine-cell anchor lookup lives in the service so the rule is testable without a database | `MomentLocationTests` (26), `GeoGridTests` (13), `MomentServiceTests` - `TheAllowanceSequence_...`, `TheUserSequence_FillTheFreeTierDeleteOne...`, `Capture_SearchesNineCells...`, `ARefusedUploadDoesNotCharge...` | **Implemented and tested through the application tier** 2026-12-11. **This row's earlier summary was wrong and is corrected here:** there is no visit model and nothing resets - the free tier is spent once per place (D-49, corrected 2026-12-02). Not yet persisted or reachable over HTTP |
| M-03 | Video maximum 15 seconds, 3 rewarded ads for the entitlement, enforced server-side | DECISIONS D-60, D-64 | `Mp4Duration` reads the length from the file's own `moov/mvhd` header; `MomentAsset` refuses a video with no duration or one a millisecond over 15 s; `MomentService` refuses and deletes an over-long file | `Mp4DurationTests` (27, of which 18 are files it must refuse), `MomentAssetTests` (22), `AVideoWhoseLengthCannotBeReadIsRefusedRatherThanStored`, `AnAdIsNeverSpentOnAFileThatIsThenRefused` | **The duration limit is implemented and enforced from the file itself** 2026-12-11 - not from the request, which would have been a client-side limit with a server-shaped hole in it. **The "3 rewarded ads for the entitlement" half is unreconciled with D-49 and is I-36**; a video is currently charged as an upload like any other |
| M-04 | Text Moments with location and timestamp | DECISIONS D-51, D-52, D-57 | `MomentText` (grapheme counting, normalisation), `Moment` (location and both timestamps required) | `MomentTextTests` (27) including the seven measured Dart fixtures, `MomentTests` (40) | **Implemented in the domain and tested** 2026-12-11. I-29 is closed: a text Moment carries a location like any other. The live counter in the app is not built |
| M-05 | Authoritative metadata stored server-side, not only in EXIF; capture time distinct from server-received time | DECISION D-58 | `Moments.CapturedAt` (device, never overwritten) and `.ReceivedAt` (server), plus accuracy, the mock-provider flag, and the asset's server-measured byte size and duration | `MomentTests.Create_KeepsBothTimestampsSeparately`, the skew-boundary tests, `Save_CountsTheBytesItselfRatherThanBelievingTheStream` | **Implemented and persisted** 2026-12-11. Every figure on a stored asset is the server's own measurement rather than a value the client reported |
| M-06 | EXIF and sensitive metadata stripped before public distribution | — | **Not built, and the current state is stated rather than implied:** the media store writes the uploaded JPEG bytes through unchanged, so a stored original keeps whatever EXIF the camera wrote - including its GPS tags | — | **Not implemented** 2026-12-11. Nothing is distributed publicly yet, so nothing leaks today: there is no public surface, no feed and no CDN. The stripping belongs on the distribution path, which is built with Globe (Phase 8), and **it must be in place before any Moment is readable by anybody but its owner**. The exact coordinates are already stored separately on the row, so stripping the file's metadata costs the product nothing |
| M-07 | Full Moment lifecycle including deletion propagated across storage, feeds, maps, caches and CDN | DECISIONS D-63, D-64 | `MomentService.DeleteAsync`, `RemoveMediaAsync`, `RemoveTextAsync`: the row commits first and the bytes go after, the cascade removes the asset row, and `FileSystemMediaStore.DeleteAsync` tolerates bytes that are already gone | `Delete_RemovesTheMomentItsBytesAndItsStoredSlot`, `Delete_SurvivesStorageRefusingToDeleteTheFile`, `Delete_OfSomethingAlreadyGoneIsNotAnError` | **Implemented for the Moment, its bytes and the location's stored count** 2026-12-11. Feeds, maps and a CDN do not exist yet. An orphan sweep is still owed, for the process that dies between writing a file and committing its row |
| M-08 | Offline capture with upload queue, resumption and honest status reporting | ARCHITECTURE 3.3 | `ClientMomentId` on every Moment, with capture idempotent on it: a retry resolves to the Moment the first attempt created and the re-sent bytes are discarded | `Capture_OfTheSameIdentifierTwiceStoresOneMomentAndChargesOnce`, `AConcurrentWriteIsReportedAsRetryable...` | **Server half implemented** 2026-12-11. The device's queue, its resumption and its status reporting are the Flutter work and are not built |

## Privacy and security

| Req | Requirement | Architecture | Implementation | Tests | Status |
|---|---|---|---|---|---|
| S-01 | Three privacy levels: Public/Globe, Only Earth Mate, Only Me | ARCHITECTURE 2.2 | `MomentVisibility` stored on every Moment; `ChangeVisibilityAsync` is not frozen by the edit rule (D-59, I-34) | `MomentTests.Create_RefusesAVisibilityThatIsNotOneOfTheThree`, `ChangeVisibility_IsAllowedAfterTheUserHasLeft` | **Stored, not yet enforced** 2026-12-11. The value is recorded and validated; no surface reads it, because no shared or public surface exists until Phases 8 and 9. There is deliberately no projection type and no public coordinate yet (D-58) |
| S-02 | Public location approximated to about one kilometre and **stable** across reads | ARCHITECTURE 2.3 | — | repeated-read stability test | Pending Approval (A-02) |
| S-03 | Exact GPS never exposed through any public surface, including media, thumbnails, notifications, logs, caches and analytics | ARCHITECTURE 2.2 | — | serialization leak tests across every public endpoint | Pending Approval (A-01) |
| S-04 | Privacy enforced server-side, never by frontend filtering | ARCHITECTURE 2.2 | — | direct-endpoint authorization tests | Approved, not implemented |
| S-05 | Private media protected by authorized retrieval | DECISION D-53 | `MomentService.OpenMediaAsync` - media is read through the service after the query has scoped it to its owner, never from a static path; the storage key cannot be derived from a Moment identifier (D-61) | `OpenMedia_OfAnotherUsersMomentIsNotFound`, `OpenMedia_ReportsMissingBytesHonestlyRatherThanCrashing` | **Implemented in the application tier** 2026-12-11. The HTTP endpoint that calls it does not exist yet |
| S-06 | Sensitive locations such as home and workplace protected beyond a plain radius rule | — | — | privacy design review | Approved, blocked on I-09 |
| S-07 | Secrets, tokens and coordinates never logged | ARCHITECTURE 4 | — | log redaction tests | Approved, not implemented |
| S-08 | Input validation, SQL injection protection, rate limiting, abuse prevention | — | — | security test suite | Approved, not implemented |

## Globe, Earth Mate, Feed, Monetisation

| Req | Requirement | Architecture | Implementation | Tests | Status |
|---|---|---|---|---|---|
| G-01 | Globe shows public Moments only, with clustering and filters | — | — | spatial query and privacy tests | Approved, not implemented |
| G-02 | Favourite (never "Bookmark"), Comment, Report, Block, Hide, all server-enforced | — | — | interaction integrity tests | Approved, not implemented |
| G-03 | Interaction integrity: duplicate prevention, accurate counts, rate limiting | — | — | concurrency and duplicate tests | Approved, not implemented |
| E-01 | Earth Mate request lifecycle: request, accept, reject, cancel, remove, block | — | — | state transition tests | Approved, not implemented |
| E-02 | Only authorized relationships reach Only Earth Mate content, enforced on every surface | — | — | authorization tests | Approved, not implemented |
| FD-01 | Unified mixed feed with no map, filters All / Earth Mate / Globe / My Moments | — | — | feed tests | Approved, not implemented |
| FD-02 | Cursor pagination, infinite scroll, duplicate prevention, full UX states | — | — | pagination tests | Approved, not implemented |
| FD-03 | **Feed position, filter and pagination survive Image Viewer and Video Player navigation** | ARCHITECTURE 3.2 | — | explicit state restoration test | Approved, not implemented |
| R-01 | Rewarded ads verified server-side; client callbacks never trusted | DECISION D-62 | `IRewardedAdEntitlement`, asked by the allowance code. **No method takes a parameter a client could fill in.** The only implementation, `NoRewardedAdProvider`, refuses everything and logs each refusal | `TheAllowanceSequence_...` (refused without an entitlement, accepted with one), `AnAdIsNeverSpentOnAFileThatIsThenRefused` | **The seam is implemented and the bypass is tested closed** 2026-12-11; the provider itself is still blocked on I-12. Until then an ad-gated upload is refused, which is the honest behaviour rather than a stub |
| R-02 | Entitlement integrity: idempotent grants, duplicate reward prevention, audit | — | — | idempotency tests | Approved, not implemented |

## Operations

| Req | Requirement | Architecture | Implementation | Tests | Status |
|---|---|---|---|---|---|
| O-01 | Media stored outside SQL Server behind an `IMediaStore` abstraction | ARCHITECTURE 1, DECISIONS D-53, D-61, D-64 | `FileSystemMediaStore` under a configured root defaulting to `C:\Moment_Files`; `IMediaStore` is told the kind of media and nothing else and invents the key itself, so no caller passes a path, a filename or an extension | `FileSystemMediaStoreTests` (24) against a real temporary directory | **Implemented for development** 2026-12-11. The database holds metadata and a relative key; the bytes are on disk. An object store and CDN remain I-11, and are a new implementation of this interface rather than a rewrite |
| O-02 | Map provider licensed for production use | — | — | licensing review | Approved, blocked on I-10 |
| O-03 | Migration strategy that never silently alters a deployed schema | DATABASE 4 | Three migrations, each additive and reviewed before being applied; the integration suite migrates its own database on start-up, so a migration that does not apply cleanly fails the suite | `20261211161306_MomentSchema` applied to `MomentPath` and `MomentPath_Tests`, then verified with `sqlcmd` against `sys.tables` and the migration history | **Followed, not yet automated** 2026-12-11. Nothing migrates on API start-up, which is deliberate: a server that alters a schema because somebody restarted it is the failure this requirement names |
| O-04 | Crash reporting, health checks, monitoring, privacy-conscious diagnostics | — | — | health endpoint tests | Approved, not implemented |
| O-05 | Deployment, backup, restore and recovery plan | — | — | restore rehearsal | Deferred to Phase 14 |
