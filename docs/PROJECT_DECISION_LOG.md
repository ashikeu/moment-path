# Moment Path — Decision Log

Durable record of significant decisions. Last updated 2026-12-16.

**Approval states used in this file:**
`USER-APPROVED` · `AWAITING APPROVAL` (assistant recommendation, not yet decided) ·
`ASSUMPTION` · `TEMPORARY` · `DEFERRED` · `REJECTED`

An assistant recommendation is **never** to be read as a user decision.

---

## D-01 — Project scaffolding ownership and layout
- **Date:** 2026-11-25
- **Status:** `USER-APPROVED`
- **Context:** `D:\bikash project` was completely empty; neither project had been provided.
- **Decision:** The assistant scaffolds both projects into `D:\bikash project` as `mobile/`
  (Flutter) and `backend/` (ASP.NET Core), plus `docs/`, and initialises a local git repository.
- **Implementation status:** Implemented 2026-11-25.
- **Verification:** `flutter analyze` → no issues; `flutter test` → 1/1 passed;
  `dotnet build MomentPath.slnx` → 0 warnings, 0 errors.
- **Revisit:** no.

## D-04 — Flutter foundation stack
- **Date:** 2026-11-25
- **Status:** `USER-APPROVED`
- **Decision:** Riverpod (state + DI), go_router with `StatefulShellRoute` (navigation,
  per-tab state preservation, deep links), Drift/SQLite (local store + sync outbox),
  Dio (HTTP with interceptors for auth refresh, retry, idempotency).
- **Reason:** `keepAlive` providers plus per-branch navigators map directly onto the
  mandatory feed-state-restoration requirement; Drift gives typed queries and real
  migrations for the offline outbox.
- **Alternatives considered:** BLoC (equally valid, ~2x boilerplate across ~15 features);
  sqflite (hand-rolled SQL), Hive (not relational), Isar (maintenance risk).
- **Affected components:** entire Flutter application.
- **Implementation status:** Not yet implemented — packages are added in Phase 1.
- **Revisit:** no, unless a concrete blocker appears.

## D-02 — Backend target framework: .NET 10 (LTS)
- **Date raised:** 2026-11-25 · **Initial user selection:** `net8.0` · **Assistant objection
  raised and accepted the same day** · **Final decision: `net10.0`**
- **Status:** `USER-APPROVED` 2026-11-25. No retargeting was required, since the scaffold was
  already `net10.0`. The objection history below is preserved deliberately, so the reasoning
  survives into future development conversations.
- **Context:** SDKs 10.0.404, 10.0.402, 8.0.204 and 3.1.426 are installed locally.
- **The objection — verified lifecycle evidence:**
  - **.NET 8 reached end of support on 10 November 2026**, fifteen days before this entry.
    It receives no further security fixes and no technical support. Final build: 8.0.34.
  - .NET 9 (STS) ended support on the same date. Final build: 9.0.23.
  - **.NET 10 is the current LTS, supported to 14 November 2028.**
  - .NET 11 (STS, released November 2026) is also available but is short-term support.
  - Source: Microsoft .NET Blog, "`.NET 8 and .NET 9 will reach End of Support on November
    10, 2026`", plus corroborating lifecycle trackers.
- **Why this matters for Moment Path specifically:** the approved specification requires
  evaluation of "current supported .NET versions, security, maintainability, and lifecycle"
  (section 18) and names "dependency vulnerabilities" as a security requirement (section 21).
  Starting a multi-phase, long-term project on a framework that stopped receiving security
  patches two weeks ago conflicts directly with both. Any CVE found in ASP.NET Core 8 from
  now on will never be patched.
- **Recommendation:** target `net10.0` (LTS). If a specific hosting constraint requires
  .NET 8, that constraint should be identified first, because it will also block deployment.
- **Trade-off acknowledged:** .NET 8 has a larger body of third-party samples and tutorials.
- **Cost / risk of each path:** .NET 10 — none identified. .NET 8 — permanent unpatched
  security exposure for the life of the product.
- **Outcome:** the user reviewed the lifecycle evidence and selected `net10.0`. Conditional
  risk R-11 (permanently unpatched framework) therefore does **not** apply and is closed as
  not-applicable.
- **Revisit:** not before November 2028.

## D-03 — Backend solution shape: modular monolith, 5 + 3 projects
- **Date:** 2026-11-25
- **Status:** `USER-APPROVED` 2026-11-25 (user delegated the choice to the assistant;
  the scaffolded layout stands)
- **Decision:** `MomentPath.Domain`, `MomentPath.Application`,
  `MomentPath.Infrastructure`, `MomentPath.Contracts`, `MomentPath.Api`, plus
  `Domain.UnitTests`, `Application.UnitTests`, `Api.IntegrationTests`. Feature modules live
  as folders inside Application/Infrastructure, not as separate assemblies.
- **Reason:** satisfies the approved "modular monolith, no premature microservices"
  direction while keeping clean seams. Avoids repository-per-entity, mediator buses and
  other abstraction the specification warns against.
- **Reversibility:** high at this stage; low once features are written against it.

## D-05 — Local database authentication: Integrated Security
- **Date:** 2026-11-25
- **Status:** `USER-APPROVED` 2026-11-25. Implemented in Phase 1.
- **Context:** The local SQL Server instance reports `IsIntegratedSecurityOnly = 1`, i.e.
  SQL logins are currently disabled.
- **Recommendation:** development connection string uses `Integrated Security=true`, so no
  password is ever stored in the repository. Any future deployment uses a dedicated
  least-privilege SQL login supplied via environment configuration.
- **Alternative:** enable SQL Server mixed-mode authentication and create a SQL login.
- **Security note:** Integrated Security is the safer development option precisely because
  there is no secret to leak.

## D-06 — Release-APK configuration strategy
- **Date:** 2026-11-25
- **Status:** `USER-APPROVED` 2026-11-25. Implemented in Phase 1.
- **Problem:** ngrok issues a new public URL on each restart (free tier), and a release APK
  cannot be reconfigured at runtime the way a debug build can.
- **Recommendation:** compile-time API base URL via `--dart-define`, **plus** a hidden
  developer settings screen that accepts a pasted ngrok URL at runtime and persists it, so
  the device does not need a rebuild when the tunnel changes. Requests send a
  `ngrok-skip-browser-warning` header defensively.
- **Alternative:** rebuild the APK on every tunnel change (slow), or a paid ngrok static
  domain (cost, but removes the problem entirely).

## D-07 — Version control
- **Date:** 2026-11-25
- **Status:** `USER-APPROVED` (included in D-01)
- **Decision:** local git repository at the workspace root with a combined
  .NET/Flutter/Android `.gitignore` that excludes keystores, `key.properties`,
  `google-services.json`, local appsettings and `.env` files. No remote until the user
  chooses one.
- **Implementation status:** Implemented 2026-11-25.

## D-08 — Android application identifier
- **Date:** 2026-11-25
- **Status:** `USER-APPROVED`
- **Decision:** `com.softechlimited.moment_path_app`
- **Why it is significant:** the applicationId is permanent once registered with Google
  OAuth and published to the Play Store. It cannot be changed afterwards without creating a
  different app listing and breaking existing installs.
- **Implementation status:** Implemented 2026-11-25 — Android `namespace` and
  `applicationId` updated, Kotlin package directory moved to
  `app/src/main/kotlin/com/softechlimited/moment_path_app/`, old `com/momentpath` tree
  removed, no stale references remain.
- **Verification:** release APK build (see `PROJECT_PROGRESS.md`).
- **Revisit:** no — treat as frozen.

## D-09 — Google OAuth client identity
- **Date:** 2026-11-25
- **Status:** `USER-APPROVED` (value supplied by the user)
- **Web client ID (used as `serverClientId` on Android and as the token audience the backend
  verifies):**
  `317773376438-6ccc1v16risuv59e2omcuohq5sd0eqmb.apps.googleusercontent.com`
- **How it is used:**
  - Flutter passes it as `serverClientId` so that Google returns an ID token intended for
    the backend rather than only for the app.
  - The backend validates every incoming ID token against this value as the expected
    `aud`, alongside issuer, signature, expiry and `sub` checks.
  - `sub` remains the identity key. Email is never the identity key.
- **Not a secret:** an OAuth client ID is public by design and is embedded in the shipped
  APK. It is not treated as a credential. The corresponding client **secret**, if one
  exists, is never needed by this architecture and must never enter the repository.
- **Still outstanding before Phase 2 (see I-18):** an **Android** OAuth client must exist in
  the same Google Cloud project, registered with package name
  `com.softechlimited.moment_path_app` and the SHA-1 fingerprints of both the debug and the
  release keystores. Without it, sign-in fails on device even though the web client ID is
  correct.
- **Configuration location:** backend `appsettings` under `GoogleAuth:ClientId`; Flutter via
  `--dart-define`. Both are placed in Phase 2, not earlier.

---

## Architectural positions — all USER-APPROVED 2026-11-25

Approved as a set by the user on 2026-11-25. See `ARCHITECTURE.md` for the full reasoning
behind each. A-01, A-02 and A-03 are binding on the first database migration.

| ID | Position | Status |
|---|---|---|
| A-01 | Privacy by type: separate `OwnerMomentDto` / `MateMomentDto` / `PublicMomentDto`, so exact coordinates are not a member of any publicly reachable contract | `USER-APPROVED` 2026-11-25 |
| A-02 | Public coordinates computed once from `HMAC(serverSecret, momentId)` and stored immutably, to defeat repeated-read triangulation | `USER-APPROVED` 2026-11-25 |
| A-03 | Three-tier location data: `RawLocationPoints` (append-only, exact) → `TrackPoints` (validated) → `JourneySegments` (derived); gaps are explicit rows | `USER-APPROVED` 2026-11-25 |
| A-04 | Hybrid data access: EF Core for writes/ordinary reads, hand-written SQL for spatial/clustering/feed queries | `USER-APPROVED` 2026-11-25 |
| A-05 | Session model: short-lived JWT access token + opaque refresh token stored hashed, with rotation, reuse detection and per-device revocation | `USER-APPROVED` 2026-11-25 |
| A-06 | Roadmap adjustments: shared offline/sync infrastructure built in Phase 1; Media (P6) merged with Your Moment (P5); server-side entitlement enforcement in P5; Moment Map (P7) folded into Globe (P8) | `USER-APPROVED` 2026-11-25 |

---

## Phase 1 implementation decisions

Routine, low-risk and reversible engineering choices made under section 30.3 of the
specification. Recorded for traceability rather than because they need approval. Anything with
material privacy, security, cost or architectural consequence was raised separately above.

### D-10 — `DateTimeOffset` and `datetimeoffset` for all timestamps
- **Status:** `TEMPORARY-FREE ENGINEERING DECISION` (reversible, but costly later)
- A journey and memory product cannot treat local time and UTC as interchangeable, and the
  specification requires capture time to stay distinguishable from server-received time.
  Offsets are preserved rather than discarded at the boundary.

### D-11 — Version 7 GUIDs as primary keys, generated in the domain
- **Status:** engineering decision
- Version 7 GUIDs are time-ordered, so clustered index inserts stay sequential instead of
  fragmenting pages. Generating them in the domain means an entity is valid before it reaches
  the database, which matters for the offline-first paths added later.

### D-12 — Exact package versions, no floating ranges
- **Status:** engineering decision
- The first attempt at adding packages resolved to the 11.x line, which requires `net11.0` and
  failed against `net10.0`. Floating ranges would reintroduce that failure silently on another
  machine or in CI, so every backend package reference is an exact version.

### D-13 — No IP addresses stored or logged
- **Status:** engineering decision, privacy-motivated
- `UserSessions` records an optional device label and no IP address. The specification requires
  minimising personal data, and a label is sufficient for the session management a later phase
  may add. Client IP is used transiently for rate-limit partitioning and is never persisted.

### D-14 — No exception detail in API responses, in any environment
- **Status:** engineering decision, security-motivated
- Development is published through a public ngrok tunnel, so "development only" disclosure would
  in practice be internet-facing. Correlation is by trace identifier instead: returned to the
  client, shown on the diagnostics screen, and written to the server log with the exception.

### D-15 — HTTPS redirection disabled; forwarded-headers allow-list cleared
- **Status:** `TEMPORARY` — development accommodation, must be revisited before deployment
- ngrok terminates TLS and forwards plain HTTP to localhost. A redirect would bounce the device
  to an `https://localhost` URL that does not exist on the phone. Clearing the known-proxy list
  is required because the tunnel endpoint is not a known address. Both are safe only because the
  listener is bound to localhost behind a tunnel we start ourselves.

### D-16 — Device settings stored in Drift rather than a preferences package
- **Status:** engineering decision
- The local database is already the local source of truth, so a key-value table avoids an extra
  dependency. Authentication tokens are explicitly **not** settings and will use platform secure
  storage in Phase 2.

### D-17 — One shared outbox, built in Phase 1
- **Status:** implements approved position A-06
- Location batches, Moment creations and media uploads all queue in `outbox_entries`. Retry,
  backoff, idempotency, single-claim and terminal-failure retention are therefore implemented
  and tested once rather than per feature.

### D-18 — Release signing wired, keystore deliberately not created
- **Status:** `BLOCKED` on I-19
- `android/key.properties` drives the release signing config, is git-ignored, and has a
  committed template. When absent, the release build falls back to the debug key so the project
  still builds on a fresh checkout.
- **No keystore was generated.** The fingerprint registered for Google OAuth
  (`58:C9:2F:40:BB:02:B9:3D:BA:72:EF:F3:F2:6A:C6:F5:53:28:BC:A1`) matches no keystore on this
  machine, and creating a new one would have invalidated that registration.

### D-19 — Register the debug keystore fingerprint for development sign-in
- **Date:** 2026-11-25
- **Status:** `USER-APPROVED`
- **Decision:** add an Android OAuth client for package `com.softechlimited.moment_path_app`
  with SHA-1 `53:4A:BC:03:AC:FA:CE:F9:89:EB:60:82:67:73:8B:8A:E8:46:A7:B1`, the debug keystore
  that actually signs current builds. The pre-existing `58:C9:2F:40:…` registration is left in
  place; it is harmless, and may correspond to a keystore elsewhere or to Play App Signing.
- **Context:** Google Cloud allows several Android OAuth clients for the same package, one per
  fingerprint, so development and release keys coexist without conflict.
- **Security note:** the debug keystore is shared by every Android developer tool on this machine
  and is not secret. Registering it is normal for development but means anyone with a debug-signed
  build of the same package name could obtain tokens for this OAuth client. Acceptable while the
  app is pre-release; the debug client should be removed before public release.
- **Consequence:** a real release keystore is still required before publishing — tracked as I-20.

---

## Phase 2 implementation decisions

Engineering choices made under section 30.3 while implementing approved scope. Recorded for
traceability. Anything with material security or privacy consequence is spelled out, because
these are the decisions most worth re-examining later.

### D-20 — Access token lifetime 15 minutes, refresh token 30 days
- **Status:** engineering decision, configurable
- Short access tokens limit the damage from a captured one, while the revocable refresh token
  carries the long-lived part of the session. Both are configuration, not constants.

### D-21 — Access tokens carry only identifiers
- **Status:** engineering decision, privacy-motivated
- The JWT contains the user id, the session id and a `jti`. No email, no display name, no
  location. A JWT is readable by anyone holding it, so every extra claim is data published to
  the device and to anything that intercepts it.

### D-22 — Replay of a rotated refresh token revokes every session for that user
- **Status:** engineering decision, security-motivated
- Presenting an already-rotated token means it was captured, because the legitimate client holds
  the newer one. At that moment attacker and victim cannot be told apart, so the whole family is
  revoked and the user signs in again. Reported as `session_revoked` rather than a distinct code,
  so a caller holding a stolen token is not told the theft was detected.

### D-23 — Device-side renewal is single-flight
- **Status:** engineering decision, follows directly from D-22
- Because the server treats reuse as theft, two parallel refreshes from the same device would
  revoke the account its own sessions. One shared future prevents it, and a test drives three
  concurrent renewals to prove the token is sent once.

### D-24 — Sign-out is idempotent and silent about unknown tokens
- **Status:** engineering decision, security-motivated
- Always 204. Reporting whether the token existed would turn sign-out into an oracle for testing
  whether a captured refresh token is still live.

### D-25 — Rate limits moved from constants to configuration
- **Status:** engineering decision
- Discovered while testing: the integration suite exceeded its own authentication limiter. The
  right limit depends on deployment and on how many users share an egress IP, and the suite needs
  to drive the limiter deliberately. Constants would have meant either a flaky suite or an
  untested limiter; the limiter now has tests for both the allowed and the rejected path.

### D-26 — Developer tools reachable while signed out
- **Status:** engineering decision, fixes a latent deadlock
- The diagnostics and server-address screens are allowed by the router when signed out. If the
  API is unreachable, sign-in is exactly what fails, so gating the screen that fixes the server
  address behind a successful sign-in would have locked the developer out of the fix.

### D-27 — Kotlin incremental compilation disabled
- **Status:** `TEMPORARY` workaround, tracked as I-22
- The Kotlin compiler fails reproducibly on this machine while closing its incremental caches for
  `google_sign_in_android`. It survives a clean, a cache delete and a Gradle daemon stop, so it is
  not stale state. `kotlin.incremental=false` in `android/gradle.properties`, with the reason in a
  comment there. Only plugin modules compile Kotlin, so the cost is a few seconds per build.

### D-28 — Separate test database, migrated by the test host
- **Status:** engineering decision
- Integration tests run against `MomentPath_Tests` rather than the development database, and the
  host migrates it on start-up. Tests therefore never write rows into the database being used for
  development, and the schema under test is always current.

### D-29 — Background location stack: geolocator + flutter_foreground_task (free)
- **Date:** 2026-11-25
- **Status:** `USER-APPROVED` (resolves I-06)
- **Decision:** `geolocator` 14.1.2 for location fixes, `flutter_foreground_task` 11.0.3 for the
  Android `location` foreground service. No paid licence.
- **Why this is the accuracy-maximising free choice:** geolocator calls
  `FusedLocationProviderClient`, falling back to `LocationManager` when Play Services is absent.
  That is the same platform API the paid alternative uses, so **per-fix accuracy is equivalent**.
  Accuracy on Android is set by the OS provider, the requested priority and the distance and
  interval filters, not by the Dart wrapper.
- **What is genuinely given up versus the paid option:** continuity, not accuracy. The paid
  package bundles motion and stop detection, aggressive reboot restart, mitigations for
  manufacturer battery killers, and its own persistence and HTTP queue. The approved
  architecture already supplies the last of those: the shared outbox built in Phase 1.
- **Residual risk, accepted:** tracking continuity on aggressive OEM builds will be worse than
  the paid option. This is consistent with the approved specification, which requires best-effort
  tracking, explicit gap modelling, and no claim that Android guarantees uninterrupted tracking.
  It must not be presented to users as continuous recording.
- **Verified before deciding:** both packages resolve against Flutter 3.47.9;
  flutter_foreground_task declares minSdk 21 against the project minSdk 24; it exposes
  `ForegroundServiceTypes.location`, `autoRunOnBoot` and `allowWakeLock`; geolocator exposes
  `LocationAccuracy`, `distanceFilter`, `intervalDuration` and `forceLocationManager`.
- **Open technical risk (R-12):** geolocator must be exercised inside the foreground service
  isolate. If plugin registration there proves unreliable, the fallback is `fl_location`, written
  by the same author as flutter_foreground_task for exactly that isolate. To be settled by a
  device test at the start of Phase 3, before the tracking pipeline is built on top of it.

### D-30 — Android foreground service requirements, taken from the official documentation
- **Date:** 2026-11-25
- **Status:** verified research, not a discretionary decision
- Confirmed against developer.android.com rather than secondary sources:
  - A `location` foreground service requires `FOREGROUND_SERVICE`,
    `FOREGROUND_SERVICE_LOCATION`, `android:foregroundServiceType="location"`, and
    `FOREGROUND_SERVICE_TYPE_LOCATION` passed to `startForeground()`.
  - The user must have location services enabled and have granted `ACCESS_FINE_LOCATION` or
    `ACCESS_COARSE_LOCATION`.
  - **`ACCESS_BACKGROUND_LOCATION` is required to create a location foreground service while the
    app is in the background.** With it, the service may access location at all times.
  - Android 15 blocks `BOOT_COMPLETED` receivers from launching `dataSync`, `camera`,
    `mediaPlayback`, `phoneCall`, `mediaProjection` and `microphone` services. **`location` is
    not on that list**, but the documentation does not explicitly permit it either, so
    reboot-resume must be confirmed on a real device rather than assumed.
  - Neither Android 15 nor Android 16 introduces changes aimed at location foreground services.
  - Targeting Android 14 or higher requires declaring the foreground service type in the Play
    Console. Google Play policy also reviews all foreground service types, and geofencing ceases
    to be an approved use of a location foreground service in future policy; to re-check before
    release.
- Supersedes assumption AS-02, which is now resolved.

### D-31 - A reboot is handled as a recorded gap, not as resumed recording
- **Date:** 2026-11-26
- **Status:** `REVERSED 2026-11-27` by D-40. Kept here because the reasoning was wrong in an
  instructive way, and because the gap-recording half of it survived.
- **Decision as taken:** `autoRunOnBoot` was **false**. A reboot did not resume recording; the
  time since the last fix was written as an `appRestarted` gap when the app next opened.
- **Why it was taken:** resuming recording the user did not ask for was treated as recording
  without consent. It also sidestepped R-13: whether a `location` foreground service may start
  from `BOOT_COMPLETED` is undocumented, and a design that does not depend on the answer needs
  no answer.
- **Why it was wrong:** the consent argument confused two different things. A user who started a
  journey and never stopped it **has** asked for it to continue; treating a power cycle as
  withdrawal of that request is the assistant's inference, not the user's instruction. Avoiding
  R-13 was convenient rather than correct: it meant the product silently did less than the
  platform allows.

### D-32 - The recorder owns no timers; time is delivered to it
- **Date:** 2026-11-26
- **Status:** implemented
- **Decision:** `TrackingRecorder` contains no `Timer`. Elapsed time arrives through `tick()`,
  called by the foreground service's repeating event in production, by a heartbeat in the app
  while a journey is open, and directly by tests.
- **Why:** three rules depend on elapsed time rather than on a fix arriving - gap detection,
  batch flushing, and retrying a faulted location stream - and a fix arriving is precisely what
  may have stopped happening. With timers inside, none of those rules could be tested except by
  waiting minutes in real time, which means in practice they would not be tested at all. There
  are 37 recorder tests because of this decision.
- **Second effect:** the heartbeat exists only while a journey is open. A timer firing forever
  on an idle screen would burn battery for nothing, and would also mean the app never reaches a
  settled state - which no widget test can wait for.

### D-33 - `LocationSource` is an interface, and the isolate question is confined to it
- **Date:** 2026-11-26
- **Status:** implemented
- **Decision:** all fix collection goes through a `LocationSource` interface, with
  `GeolocatorLocationSource` as the only production implementation.
- **Why:** R-12 asks whether `geolocator` registers reliably inside the Android
  foreground-service isolate, and only a device answers it. Writing the quality pipeline, the
  recorder, the local store, the outbox and the whole user interface against an interface means
  that if the answer is no, the replacement is one implementation of one interface -
  `fl_location`, written by the author of `flutter_foreground_task` for that isolate - and not a
  rewrite. It also makes every rule above the interface testable without a GPS.

### D-34 - The outbox sends in strict order and halts on a retryable failure
- **Date:** 2026-11-26
- **Status:** implemented
- **Decision:** a drain sends due entries oldest-first and stops at the first failure that will
  be retried. It steps over an entry that has been given up on.
- **Why halt:** operations on one journey are causally ordered. Sending a later operation after
  an earlier one failed would tell the server that a journey stopped before it heard that it
  started.
- **Why step over a terminal entry:** an entry that will never succeed would otherwise freeze
  the queue forever.
- **The consequence, accepted deliberately:** stepping over a terminal entry means real recorded
  points can arrive after the journey was stopped. The server therefore accepts points up to 15
  minutes past the end time and reports anything beyond that as rejected, by device identifier,
  rather than refusing the batch. Without that window, one skipped batch would strand real data
  in a dead queue entry.
- **Retryability is decided per handler**, because it depends on what the operation means: a 409
  on a batch of points is two writes racing on the idempotency index and a retry succeeds, while
  the same 409 on pausing a stopped journey never will.

### D-35 - The raw location tier keeps full double precision, against A-04's decimal default
- **Date:** 2026-11-26
- **Status:** implemented, and a deliberate deviation
- **Decision:** `RawLocationPoints.Latitude` and `.Longitude` are SQL `float`, not
  `decimal(9,6)`. A-04's decimal choice still stands for the derived and public tiers.
- **Why:** `decimal(9,6)` rounds to roughly 0.11 m, which is far below GPS accuracy and
  therefore invisible - and that is exactly what makes it the wrong default for the one table the
  architecture declares append-only and exact. A silent, undetectable alteration of immutable
  data is worse than a visible one.
- **Cost:** 8 bytes per coordinate instead of 5, and no exact decimal comparison on this table.
  Nothing filters the raw tier by coordinate; the derived tiers will, and they keep decimal.

### D-36 - On-device timestamps are stored as ISO-8601 text
- **Date:** 2026-11-26
- **Status:** implemented
- **Decision:** `storeDateTimeAsText: true` on the Drift database, with a migration converting
  the Phase 1 outbox columns.
- **Why:** drift's default stores `millisecondsSinceEpoch ~/ 1000` and returns a **local**
  value. That discards sub-second precision - the accuracy-first profile samples every seven
  seconds, so this is a real loss in the append-only tier - and loses the UTC flag on read. The
  second half matters more than it sounds: this is an app about travelling between places, and a
  device whose time zone changes mid-journey would read back its own earlier fixes reinterpreted
  against a different offset.
- **Cost:** a schema migration, written and tested against a real schema-1 database file. No
  device can actually hold an affected row, since nothing before this phase ever enqueued
  anything, but "no rows exist" is an argument rather than a guarantee.

### D-37 - Contract enums are declared separately from domain enums and travel as names
- **Date:** 2026-11-26
- **Status:** implemented
- **Decision:** `MomentPath.Contracts.Tracking` declares its own `JourneyStateDto`,
  `TrackingGapReasonDto` and `LocationExclusionReasonDto`, mapped to the domain enums with
  exhaustive switches. All enums serialise as camelCase names.
- **Why:** the wire format is a published contract that devices in the field branch on. A number
  silently changes meaning the day a value is inserted into an enum, and a shared enum silently
  changes the contract the day a domain concept is renamed. The exhaustive switch turns a future
  divergence into a compile error instead of a wrong value on a phone.
- **Cost:** about thirty lines of mapping that look redundant today, and are the point.
- **Corrected during the phase.** This was first implemented as a global
  `JsonStringEnumConverter` on the MVC JSON options, which changed what the API sends without
  changing the generated OpenAPI document - the document went on describing every enum as an
  integer. A published contract that contradicts the traffic is worse than either format alone.
  The wire value is now declared on the member with `[JsonStringEnumMemberName]`, which fixes
  both at once because the schema is derived from the type's own serialisation metadata, and
  `OpenApiDocument_DescribesEnumsWithTheValuesActuallySent` asserts that it stays that way. The
  global converter was removed: a safety net that makes the traffic right and the document wrong
  is not a safety net.

### D-38 - The service isolate records and queues but never sends
- **Date:** 2026-11-26
- **Status:** implemented
- **Decision:** `TrackingTaskHandler` builds its own database connection and recorder inside the
  foreground-service isolate, and does not attempt to drain the outbox. Delivery happens in the
  app.
- **Why:** sending needs the session tokens and the whole HTTP stack, which would mean
  duplicating the network layer and secure storage access in a second isolate. The outbox is
  durable, so nothing is lost by waiting: the data reaches the server when the app is next
  alive. One writer per concern also keeps the two isolates from contending over the same rows.
- **What this costs:** a journey recorded entirely in the background does not reach the server
  until the app is opened. Acceptable, and visible to the user as a pending count.
- **Open risk R-14:** two isolates writing one SQLite database still has to be confirmed under
  real concurrency, as part of the I-23 device spike.

### D-39 - I-16, the home-radius default, moves from Phase 3 to Phase 8
- **Date:** 2026-11-26
- **Status:** `NEEDS-USER-CONFIRMATION`
- **Decision:** the home-area protection setting is not implemented in Phase 3.
- **Why:** Phase 3 records journeys and shares nothing. There is no public surface, no Earth
  Mate projection and no map from which a home address could leak, so a radius implemented now
  would be an untested setting guarding nothing - and its default would be chosen without the
  sensitive-location design work (I-09) that should inform it. Both belong together in Phase 8.
- **What to watch:** if any sharing surface arrives before Phase 8, this moves with it.

### D-40 - Recording survives a reboot, an app update and the app being closed
- **Date:** 2026-11-27
- **Status:** `USER-APPROVED` - the user set the requirement directly: tracking must not be
  killed by a device restart or by any state of the app, with location being switched off as the
  one acceptable interruption. Supersedes D-31.
- **Decision:** `autoRunOnBoot: true`, `autoRunOnMyPackageReplaced: true`, `allowWakeLock: true`,
  `stopWithTask: false`, `allowAutoRestart: true`. The app also asks for the
  battery-optimisation exemption and the notification permission, and shows a readiness
  checklist for the conditions it cannot set itself.
- **Why this does not reintroduce recording without consent**, which was D-31's objection: the
  package's reboot receiver refuses to restart a service that was stopped through `stopService`,
  so pressing Stop means a reboot resumes nothing. `TrackingTaskHandler.onStart` adds a second
  check against the database and stops the service immediately if no journey is open. Both the
  service's own intent and the recorded state must agree that a journey is open.
- **What is now promised, and what is not.** Everything the platform permits is done. Three
  things remain outside any app's control, and the user interface says so in those words:
  - a **force stop** from Android settings, after which the system withholds `BOOT_COMPLETED`
    from the app until it is launched manually;
  - **manufacturer autostart managers** (Xiaomi, Oppo, Vivo, Huawei, some Samsung), which expose
    no interface for an app to ask;
  - the **device being switched off**, during which nothing can be observed.
- **The gap stays either way.** The time a device was off is recorded as an `appRestarted` gap
  and the notification says "Recording resumed" rather than implying continuity. This is the one
  part of D-31 that was right and is kept: a journey may resume, but the hole in it is never
  filled in.
- **R-13 is now load-bearing rather than designed around.** Android 15's documented list of
  foreground-service types that a `BOOT_COMPLETED` receiver may not start excludes `location`
  (D-30), so this is permitted by omission rather than by statement. The package catches
  `ForegroundServiceStartNotAllowedException` if the system refuses. It must be confirmed on a
  device (I-24).

### D-41 - The battery-optimisation exemption is requested, and its absence is shown
- **Date:** 2026-11-27
- **Status:** implemented
- **Decision:** the app checks `isIgnoringBatteryOptimizations`, offers the system dialog, falls
  back to the settings screen when the dialog is refused, and reports the result in a readiness
  checklist on Your Path. The notification permission is treated the same way and is requested
  before a journey starts.
- **Why:** of everything inside an app's reach, this is what most decides whether a long
  recording survives. Without the exemption the system is free to stop the service in deep Doze,
  and on several manufacturers' builds it will.
- **Why it is a checklist and not a single reassuring line:** each item has a different fix and
  three of them need the user to act. The checklist also states the limits even when every item
  is satisfied, because a row of green ticks with no caveat would be exactly the overclaim the
  approved rules forbid.

### D-42 - The derived geometry tier is computed on read, not stored
- **Date:** 2026-12-02
- **Status:** implemented
- **Decision:** `JourneySegments` and `TrackPoints` from A-03 exist as `JourneyRoute`, built from
  the raw tier on every read of `GET /api/v1/journeys/{id}/route`. No table, no migration, no
  cached geometry.
- **Why:** a segment is a pure function of the accepted fixes and the recorded gaps, and *both of
  those keep arriving after a journey is stopped*. Offline recording syncs late, a retried batch
  lands out of order, and a gap is sent twice - once when it opens and again when it closes. A
  stored segment row would be stale the moment any of that landed, so the real choice was between
  recomputing a cheap figure and inventing cache invalidation for it.
- **What this is consistent with:** the same reasoning that kept Phase 3 from adding a `geography`
  column and a spatial index. A stored derived tier nothing needed yet would have been speculative
  work, and here it would also have been wrong.
- **When this changes:** when a read is measured to be too slow, or when a query needs to filter
  on geometry rather than return it - Globe in Phase 8 is the likely trigger. The shape of the
  response does not change if the storage does, because the contract is the segments, not the
  rows.

### D-43 - Map tiles come from one configured source, and the default is development-only
- **Date:** 2026-12-02
- **Status:** implemented, and **I-10 remains open**
- **Decision:** rendering uses `flutter_map` (8.4.0) against raster tiles named in exactly one
  place, `MapTileSource`. The default is OpenStreetMap's standard tile server, marked
  `isProductionReady: false`.
- **Why a provider was not chosen now:** I-10 is a cost and licensing question, and nothing in
  this phase can answer it. What this phase needed was to draw a real map so the rendering rules
  could be tested at all.
- **Why this is safe to defer:** every screen draws through `MapTileSource`, so settling I-10 is a
  value and an attribution string rather than a change to any screen. A provider needing a key
  reads it from the same dart-define mechanism as the API base URL (D-06), not from the repo.
- **Why the public OSM servers are acceptable here and nowhere else:** they run on donated
  capacity and their usage policy does not permit an app to depend on them. The development
  deployment is one physical device against one developer's machine, which is within what the
  policy tolerates. `flutter_map` prints this same warning on every map it builds, which is
  recorded here as independent confirmation rather than a nuisance to suppress.
- **Two obligations are met in the widget, not per screen:** the ODbL attribution is rendered by
  `JourneyMap` on every map, and the User-Agent carries the application id. It carries nothing
  identifying the person using the app, and nothing that does may be added to it.
- **The limitation is on screen.** The history map states that its tiles are not fit for release.
  A build that quietly used donated capacity is how that becomes a production dependency by
  accident.

### D-44 - Simplification is bounded by a stride before Douglas-Peucker runs
- **Date:** 2026-12-02
- **Status:** implemented
- **Decision:** `RouteSimplifier` strides its input down to at most 6,000 points before running
  Ramer-Douglas-Peucker.
- **Why, and this came from a measurement rather than a worry:** Douglas-Peucker is about
  O(n log n) on the smooth routes walking produces, but its worst case is quadratic, reached when
  a route alternates either side of its own chord so that nearly every point must be kept. A test
  built from 20,000 such fixes - roughly a day of accuracy-first sampling in poor conditions -
  took about **twenty seconds**. That is not an amount of processor time a read endpoint may
  spend, however unusual the shape that causes it. With the stride in place the same input
  completes in well under a second, and a test asserts it.
- **What is given up:** striding can drop a sharp corner that Douglas-Peucker would have kept, so
  journeys above the bound lose some shape. That is the stated trade for a predictable response
  time. 6,000 is far more than a phone screen can resolve - a route drawn across 1,000 pixels
  cannot show more than about 1,000 vertices - so the loss is invisible in practice.
- **What it cannot affect:** nothing that is a measurement. Distance, duration and speed are
  computed from the full accepted set before any thinning runs, and the endpoints of every segment
  always survive.

### D-45 - A line breaks only where a gap was recorded, never on a time threshold
- **Date:** 2026-12-02
- **Status:** implemented
- **Decision:** `JourneyRoute` splits a route between two consecutive fixes if and only if a
  recorded gap overlaps the interval between them. A long, quiet stretch with no gap row is drawn
  as one line.
- **Why not also split on a large time or distance delta:** because that would invent gaps the
  recorder never observed. The battery-first profile legitimately samples minutes apart, and
  turning that into a gap would report an interruption that did not happen. An invented gap is as
  dishonest as a bridged one, and the recorder already opens a real gap whenever silence exceeds
  the profile's threshold - so a long silence with no gap row means recording genuinely continued.
- **Why the test is an overlap and not a containment:** a paused journey opens a gap immediately
  after one fix and closes it immediately before the next, so a gap's interval routinely touches
  the fixes either side rather than sitting strictly between them. A containment test would miss
  exactly the commonest gap there is. A still-open gap is treated as extending forever, so
  anything recorded after it starts a new segment.

### D-46 - The authoritative distance is gap-aware, and is lower than the running total
- **Date:** 2026-12-02
- **Status:** implemented
- **Decision:** `JourneyRouteStatistics.DistanceMeters` is the sum of the per-segment distances
  and excludes the straight line across every gap. It supersedes `Journey.DistanceMeters` wherever
  a figure is shown to the user, and the two are allowed to disagree.
- **Why they disagree, which is the part worth recording:** the running total on the journey row
  accumulates as batches arrive. At the moment a fix lands, the recorder cannot know that the
  silence before it was a gap, so it adds the displacement anyway. The route figure is computed
  later with every gap known, so it is **normally the smaller of the two** - and it is the correct
  one, because the ground across a gap was never observed being travelled.
- **How the difference is handled rather than hidden:** the history list shows the running total
  prefixed with a tilde, and the detail screen shows the authoritative figure with the
  qualifications that belong to it. A test asserts the inequality rather than asserting the two
  agree, so the difference is pinned as intended behaviour instead of drifting into a bug.
- **What is still approximate, and is always said on screen:** a polyline between samples is
  shorter than the path actually walked. That is a property of sampling, not a defect, and the
  detail screen states it for every journey rather than only when the error is large.

### D-47 - The history map draws at most twelve journeys, and says so
- **Date:** 2026-12-02
- **Status:** implemented
- **Decision:** the history map draws the twelve most recent journeys in the current window. The
  list below it is not capped.
- **Why a cap at all:** each journey is a separate route request. "All time" for a user with a
  year of recording would otherwise fire hundreds of requests at once and then try to draw the
  result on a phone.
- **Why it is stated on screen:** a map that silently drew twelve of forty would be read as all
  forty. The screen names the number drawn and the number listed, which is the same rule the
  readiness card follows - a limitation the user can see is not a limitation that misleads them.

### D-48 - Journey history is read from the server, and the device list stays
- **Date:** 2026-12-02
- **Status:** implemented
- **Decision:** the history and detail screens read from the API. The plain list on Your Path
  continues to read the device's own store.
- **Why both:** they answer different questions. The server holds the gap-aware geometry and the
  authoritative statistics, which the device cannot compute for journeys it has finished syncing
  and pruned. The device holds everything recorded, including what has not been sent yet, and
  works with no network at all.
- **The consequence is stated rather than hidden:** a journey still waiting in the outbox has not
  reached the server, so it is not in the history screen yet. The empty-window state says so in
  those words, because a missing journey the user knows they recorded is exactly the moment trust
  in the recording is lost.

### D-49 - "One location" is a 100 m anchor, and the free allowance is spent once per place
- **Date:** 2026-12-02 (corrected the same day - see *What was recorded wrongly first* below)
- **Status:** `USER-APPROVED` - resolves I-07, open since Phase 0
- **The user's rule, across two messages:**
  1. "upto max limit user allowed for same location with timstamp but same time same date at the
     same location user not allowed to take photos/video - user will be allowed as a revisitor. you
     can add a small radius to detect same location"
  2. "after crossing free limit every upload photo/video should add ads as mentioned before **even
     user revisit same place** - first free limit then ads."
- **Decision, stated precisely enough to implement:**
  - **Same location** is within **100 m** of a location anchor. The first capture at a place creates
    the anchor; later captures inside the radius join it. Candidates are found by reading the nine
    surrounding grid cells and then applying the radius test, so there is no boundary cliff and no
    spatial index is needed.
  - **Per location, for as long as the account exists:** the first **2** photo or video uploads are
    free; uploads **3, 4 and 5** each require a rewarded ad; a **6th is refused**. The maximum of 5
    is a hard ceiling, not an ad-gated one.
  - **Revisiting resets nothing.** A revisitor may keep adding - which is what "will be allowed as
    a revisitor" grants - but every upload past the free two costs an ad, however many times and
    over however many days they return.
  - **Two uploads at the same location with the same timestamp are a duplicate** and are refused.
    That is what "same time same date at the same location user not allowed" rules out.
- **What a revisit produces, clarified by the user:** "i meant revisitor as another new moment for
  same location if user revisit same place." So a revisit does **not** add media to the existing
  Moment - it creates **a new Moment at the same location**. The location is the long-lived thing
  that holds the allowance; a Moment is one occasion at it. Several Moments can therefore share one
  location anchor, and together they draw on that one anchor's budget of 5.
- **What this makes the model, end to end:**

  ```
  LocationAnchor (100 m)  ── budget: 2 free media, then 3 ad-gated, hard stop at 5
      ├── Moment (first visit)    photo / video / text + timestamp
      ├── Moment (second visit)   ...
      └── Moment (third visit)    ...
  ```

  Text Moments sit outside the budget entirely and cost nothing (D-52), so a user whose five media
  slots at a place are spent can still record text there for as long as they keep returning.
- **The ceiling is a count of what is stored; the free tier is a count of uploads.** This was
  flagged as an assumption and the user settled it: "if user cross free limit and then remove photo
  and reupload then cost ads." Removing and reuploading is therefore *permitted*, which only makes
  sense if the ceiling tracks stored media, and it *costs an ad*, which means removal does not
  refund the free tier. So two counters, with different rules:

  | Counter | Scope | Goes up | Goes down |
  |---|---|---|---|
  | `freeUploadsUsed` | per location | on each of the first 2 uploads | **never** |
  | `storedMediaCount` | per location | on every upload | on every delete |

  An upload is allowed while `storedMediaCount < 5`, and costs an ad once `freeUploadsUsed` has
  reached 2. The consequence the user described directly: delete a photo after the free tier is
  spent, upload again, and the new upload costs an ad.
- **Why this is the humane reading and not a loophole:** if the ceiling counted upload *events*,
  three replacements of one photo would close a place permanently - a trap, and one the user would
  only discover by falling into it. Counting stored media instead means a place holds at most five
  photos at a time while a user who keeps changing their mind pays an ad each time rather than
  being locked out. The free tier never refills, so nothing is given away.
- **What was recorded wrongly first, and why it matters that it was caught before any code:** this
  entry originally read the allowance as resetting **per visit**, with a visit defined as the same
  place on the same local calendar date. The user's second message settles it the other way - the
  free tier is spent once per place and never refills. The error came from over-reading "user will
  be allowed as a revisitor" as *granted a fresh allowance*, when it means *not blocked from adding
  more*. The assistant had flagged the per-visit reading as its own choice rather than the user's,
  which is why one sentence from the user was enough to correct it and why no schema had been built
  on it.
- **The rule is now simpler than the thing it replaced.** There is no visit, no session window and
  no day boundary: a location has an allowance and a count, and that is all. The midnight edge case
  the per-visit reading needed to document does not exist.
- **What the free tier means commercially, stated plainly:** a user who photographs the same place
  across a year still sees an ad for every shot after the second. That is the user's deliberate
  choice - "first free limit then ads" - and it is a stronger monetisation position than the
  per-visit reading would have been.
- **What this does not pretend to be.** A determined user with a spoofed GPS can obtain extra free
  photos whatever the rule is, because the coordinates come from the device. `IsMocked` is already
  recorded on every raw fix and can be refused, but this rule is judged on fairness to honest users,
  not as an anti-fraud boundary. Treating it as one would be over-engineering.

### D-50 - Capture is one photo at a time, through the app's camera, with a retake step
- **Date:** 2026-12-02
- **Status:** `USER-APPROVED` - confirms and sharpens M-01
- **The user's rule, verbatim:** "User can upload 1 photo at a time. I mentioned that user will
  user our app's camera then capture and if image perfect to user then upload or retake so here no
  chance to select photo from gallery."
- **Decision:** the capture flow is **camera → preview → upload or retake**. One photo per upload.
  There is no multi-select anywhere in the product, no batch upload endpoint, and no gallery or
  file picker of any kind.
- **What follows for the contract:** the media upload endpoint accepts exactly one photo. A batch
  endpoint is not a future optimisation to leave room for; it would be a way to bypass a
  per-capture limit check, which is the thing D-49 exists to enforce.
- **What follows for a retake:** a retaken photo is **discarded before anything is written**. It
  never reaches the local store, the outbox or the limit count. A user who retakes four times has
  used none of their allowance, because they captured nothing they kept.
- **Why no gallery is a correctness rule and not a preference:** the product's identity is real
  place and real time. A gallery import carries whatever EXIF it likes and could place a photo
  anywhere, at any time, which would make every location-based claim in the product unfalsifiable.
  This is why M-01 is enforced by the **absence of a picker** and tested by code review for one.

### D-51 - Text Moments: 2,000 grapheme clusters, plain text, no auto-linking
- **Date:** 2026-12-02
- **Status:** `USER-APPROVED` - the user accepted the recommendation and reserved the right to
  change it. Resolves I-08
- **Decision:**
  - **Limit: 2,000 grapheme clusters**, enforced server-side, with a live counter in the app.
  - **Counted in grapheme clusters, identically on both sides.** Not bytes and not UTF-16 code
    units.
  - **Plain text.** Newlines are preserved; nothing else is markup.
  - **No auto-linking**, at capture or at render, on any surface.
  - **Normalised on input:** Unicode to NFC, control characters stripped, runs of blank lines
    collapsed, trimmed, and refused if empty after trimming.
- **Why 2,000:** it holds several paragraphs of a real memory, stores inline in SQL Server without
  pushing the row off-page, truncates cleanly in a mixed-media feed, and is a figure an ordinary
  user will never reach. That last property is what is wanted from a limit whose job is to stop
  abuse rather than to shape writing.
- **Why grapheme clusters, and this matters more here than it would elsewhere:** the product is
  built for Bengali users. A **byte** limit gives Bengali roughly a third of the room English gets,
  which is quietly discriminatory. **UTF-16 code units** - what Dart's `String.length` and
  `nvarchar` both count - cut Bengali conjuncts and emoji mid-sequence, producing broken glyphs
  exactly at the boundary. Graphemes are what a person counts as a character.
- **The failure this prevents:** a client counting one way and a server counting another produces
  text that looks fine and is rejected on submit. Phase 3's contract-enum work exists to stop the
  same class of disagreement, and the counting unit belongs in the contract for the same reason.
- **Why plain text, which is a security decision and not a styling one:** public text Moments
  appear on Globe, so this is attacker-controlled content on a public surface. Plain text has no
  sanitisation surface in any renderer, including ones not written yet. Limited Markdown would mean
  **links**, and a clickable link on a public Moment is a spam and phishing vector that pulls the
  moderation workload (I-14) forward before there is anyone to do it.
- **Why "no auto-linking" is stated separately:** feed renderers commonly linkify URLs at display
  time. Without an explicit prohibition, "plain text" quietly becomes a phishing surface without
  anybody having decided to allow links.

### The three narrow questions raised against D-49 and D-51, all now answered
Raised on 2026-12-02 and answered by the user the same day, before any of Phase 5 was built:

- **Does the video entitlement reset on a revisit?** **No.** Answered within the corrected D-49:
  the free tier is spent once per place, and every upload past it costs an ad however often the
  user returns. There is no visit model left for it to reset against.
- **May a text Moment be recorded with no location?** **No** - a text Moment carries a location
  like any other. See D-52.
- **Does a text Moment cost an ad?** **No.** Ads gate media, which is what costs storage and
  bandwidth. See D-52, including the one phrase in the user's wording that was read rather than
  confirmed.

### D-52 - A Moment may be edited only while the user is still at its place
- **Date:** 2026-12-02
- **Status:** `USER-APPROVED` - resolves I-29 and I-30
- **The user's rule, verbatim:** "text will have location too, user can edit text change
  photo/video and reupload with ads if user staying in same location after crossing the same
  location radius user can remove photo/video/text but user can not edit text or reupload for that
  moment. and there should add any ads in text moment."
- **Decision:**
  - **A text Moment carries a location**, like every other Moment. I-29 is answered: location is
    required, not optional.
  - **While the user is inside the Moment's 100 m radius:** they may edit the text, replace the
    photo or video, and reupload. A replaced photo or video **costs a rewarded ad**, under the same
    allowance as a new upload (D-49).
  - **Once the user has left the radius:** the Moment is frozen. They may **delete** its photo,
    video or text, and nothing else. No text edit, no reupload.
  - **A text Moment carries no ads.** Ads gate media, which is what costs storage and bandwidth;
    typing does not.
- **Why this rule is better than it first looks, and it is the user's design not ours.** It makes
  editability a function of *being there*, which is the product's whole identity - real place, real
  time - expressed as a permission rather than as a slogan. A Moment can be fixed while it is still
  being made, and becomes a record the moment the user walks away. It also removes a whole class of
  abuse without a policy: nobody can rewrite last year's Moment into something else, because they
  are no longer standing where it happened.
- **Why deletion stays available forever:** deleting is not rewriting. Keeping deletion unrestricted
  is what M-07 requires and what any defensible privacy position requires; freezing *edits* protects
  the record, while freezing *deletion* would trap a user with content they regret.
- **The ads-on-text wording is now confirmed, not assumed.** "and there should add any ads in text
  moment" was read as *no* ads, flagged to the user as a reading rather than a fact, and the user
  confirmed it: "i meant should not add ads for text moment. text moment is free." Text Moments are
  free and unlimited by the media allowance.
- **What still has to be decided when this is built:** how "still at the place" is evaluated. The
  check needs a current fix, which may be stale, absent or inaccurate. The honest default is that
  **editing is refused when the app cannot establish where the user is now** - an edit permitted on
  a missing fix would be an edit permitted anywhere.

### D-53 - Media is stored on the local filesystem, under one configured root
- **Date:** 2026-12-02
- **Status:** `USER-APPROVED` - resolves I-11 for development
- **The user's rule, verbatim:** "backend should save image/video in C:\Moment_Files this path, you
  can add subfolders if needed or you can rename root folder too if needed."
- **Decision:** media is written to the filesystem behind `IMediaStore`, with the root read from
  configuration and defaulting to `C:\Moment_Files`. Layout:

  ```
  C:\Moment_Files\{yyyy}\{MM}\{momentId}\{assetId}.{ext}
  ```

- **Why nothing in that path comes from the client.** Every component is server-generated: the date
  is the server's **receipt** date, the identifiers are GUIDs. Two reasons, and both are the kind of
  thing that is cheap now and expensive later:
  - A device-supplied capture time cannot be trusted to be sane - the raw tier already allows 24
    hours of clock skew - and a device that reports 1970 or 3000 would otherwise create a directory
    to match.
  - A path assembled from client strings is a path-traversal bug. There is no client string in it,
    so there is nothing to escape.
- **Why date-sharded, and one folder per Moment:** the date keeps any single directory small enough
  to list and enumerate, which a flat folder of a hundred thousand files is not. A folder per Moment
  makes deletion a single recursive delete, which is exactly what M-07 (deletion propagated across
  storage) needs - and the alternative, hunting for a Moment's assets among its neighbours, is how
  orphaned media accumulates.
- **No user identifier in the path**, so a path that leaks does not say whose it is, and filenames
  are GUIDs rather than anything guessable. **Media is never served from a static path** - it is
  served through the API, which authorises the request first.
- **This satisfies the approved rule that media is stored outside SQL Server.** The database holds
  the metadata and the relative path; the bytes are on disk.
- **This is a development decision, and the abstraction is the point.** `IMediaStore` is what makes
  object storage and a CDN (still I-11 for release) a new implementation rather than a rewrite, in
  the same way `MapTileSource` holds the tile question in one place (D-43).

### D-54 - Free OpenStreetMap raster tiles, no cache, and no map at all when offline
- **Date:** 2026-12-02
- **Status:** `USER-APPROVED` and **implemented**. The release source is still to be chosen (I-10)
- **The user's rule, verbatim:** "use https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png this type
  of url for now with visual contribution and do not need cache map, if user use this app during
  offline then do not load map just inform user that he/she has no internet"
- **Decision:**
  - **Provider:** OpenStreetMap's public raster tiles. No paid provider, now or at release.
  - **URL:** `https://tile.openstreetmap.org/{z}/{x}/{y}.png` - the single-host form, **not** the
    `{s}.` form that was specified. See below.
  - **Attribution:** visible on every map, rendered by `JourneyMap` itself so it cannot be left off
    one screen.
  - **No cache.** Nothing is stored on the device, which the tile policy requires anyway.
  - **Offline:** no tiles are requested and **no map is drawn**. The map area is replaced by a panel
    saying the map needs a connection and that recorded journeys are unaffected.
- **Why the URL is the single-host form, against what was literally specified.** The subdomain form
  was implemented first, and `flutter_map` rejected it on sight, in its own words: *"Avoid using
  subdomains with the OpenStreetMap public tile server. Support may become slow or be removed in
  future"* (openstreetmap/operations issue 737). The subdomains are a pre-HTTP/2 sharding trick that
  buys nothing today. Dropping `{s}` serves **the same tiles from the same provider under the same
  licence**, so nothing the user asked for is lost - only a URL form that is being retired. The
  specified form is kept in the code as `openStreetMapRasterSubdomains`, with a test pinning it, so
  reversing this is one line. **This deviation is reported to the user rather than left in a file.**
- **Why "no map when offline" is better than a map that fails.** With no cache there is nothing to
  draw offline, and a tile loader left to fail produces a grid of grey holes with a route floating
  on it. That reads as a broken screen, not an absent one. The offline state is therefore explicit:
  `JourneyMap(isOffline: true)` draws no `FlutterMap` at all, asserted by a test.
- **How offline is detected, without a new dependency.** By branching on `ApiFailureKind.network`
  or `timeout` from the journey read that already happened. The journey data and the tiles travel
  over the same network, so a read that failed for want of a network path is the same answer a
  connectivity package would give - with no second source of truth to disagree with it. A `server`
  failure is deliberately **not** treated as offline, because telling a user to check their network
  when the server returned a 500 sends them looking in the wrong place. Both are tested.
- **The panel says two things, because they are two different facts:** the map needs the internet,
  **and** the recorded journeys are safe and unaffected. A user who sees a missing map will assume
  the worse of the two unless told otherwise.
- **What is still open (I-10).** The OSM Foundation's Tile Usage Policy does not permit an app to
  rely on `tile.openstreetmap.org` in production, however free it is - verified against the policy,
  not recalled. "For now" is exactly the right framing and is the user's own. The free, OSM-based
  release routes remain **OpenFreeMap** (no key, no stated request limit, but vector tiles, so it
  needs a vector renderer, and its commercial terms need reading) or **self-hosting**. The source
  stays marked `isProductionReady: false` and the history screen keeps saying so.
- **No cache also closes I-31 for now**, in the user's favour: the feature the policy forbids is one
  the user has said they do not want.

### D-55 - A tile that fails while online is reported with a typed code and logged
- **Date:** 2026-12-02
- **Status:** `USER-APPROVED` and implemented
- **The user's rule, verbatim:** "should not load any content if offline and if failed to load map
  tile during online then add proper error widget to show user and according to error we will work
  on that issue thats why should store error logs too with our own predefined(for now you can add
  from your prefference) error type and code to specify error."
- **Decision:** `MapTileErrorKind` is a closed taxonomy, each member carrying a stable `code`, a
  message fit to show a user, and whether retrying could plausibly work:

  | Code | Means | Retry offered |
  |---|---|---|
  | `map_tile_network` | no network path, while the app believed it was online | yes |
  | `map_tile_timeout` | connected, tile did not arrive in time | yes |
  | `map_tile_not_found` | 404/410 - usually past the zoom the source serves | **no** |
  | `map_tile_rate_limited` | 429 - the tile server is refusing our volume | yes |
  | `map_tile_forbidden` | 403 - rejected User-Agent or a policy block | **no** |
  | `map_tile_server_error` | 5xx from the tile server | yes |
  | `map_tile_decode_failed` | bytes arrived but were not an image | yes |
  | `map_tile_unknown` | nothing recognisable | yes |

- **Why a taxonomy and not a message:** the point of recording these is to be able to act on them.
  A 429 and a dead socket look identical to a user and need completely different responses from us.
  A stable code can be quoted in a report and branched on; prose can be neither.
- **Two of these exist because of I-10.** `map_tile_rate_limited` and `map_tile_forbidden` are what
  the OpenStreetMap servers return when their usage policy is being enforced against us. They are
  the signal that the free development source has stopped being acceptable, so they must be visible
  at a glance rather than lumped into a generic failure.
- **Why a retry is withheld for 403 and 404:** neither fixes itself, and a button that cannot work
  teaches people to distrust buttons.
- **The threshold, and why there is one:** one failed tile is ordinary - a dropped packet while
  panning - and surfacing it would make a working map feel broken. The banner appears at **4
  failures within 15 seconds**. The rule is a static predicate,
  `JourneyMap.isTileFailureRunSignificant`, precisely so it can be tested: a widget test cannot
  make real tiles fail on demand, and a threshold exercised only by chance is one nobody has
  checked.
- **The banner sits over the map, not in place of it.** The route and the statistics are still
  correct when only the backdrop is missing, and replacing the whole map would throw away what the
  user came for in order to report a problem with the scenery. It names the failure, shows the code,
  and says the journey is unaffected.
- **What the log keeps, and what it refuses to keep.** `MapTileErrorLog` is in memory, bounded by
  `AppConfig.diagnosticsLogCapacity` and newest-first, mirroring the API call log, and it is
  surfaced on the diagnostics screen. It records the time, the kind, the HTTP status and the **zoom
  level**. It has **no field for the tile's `x` and `y`**, because those identify a square of the
  Earth: a log of failed tiles would be a log of where the user was looking, and the diagnostics
  screen is something a user may screenshot and send to someone. The existing API log already
  refuses to retain query strings for the same reason. Having no field is stronger than remembering
  not to fill one in.
- **Why bounded, specifically:** a map that cannot reach its tiles fails once per tile, repeatedly,
  for as long as the user keeps panning. Unbounded, that is a memory leak driven by a network fault.
- **Why not persisted:** a tile failure is interesting only while the session that produced it is
  being investigated, and writing a record of where someone looked to disk is a worse trade than
  losing it on restart.

### D-56 - Offline shows no content; recording continues and syncs in the background
- **Date:** 2026-12-02
- **Status:** `USER-APPROVED` - states a principle the implementation already followed
- **The user's rule, verbatim:** "in offline mode we just tracking location and not showing any
  context and we upload recorder data when user connected to the internet and this happened in
  background."
- **Decision:** offline, the app shows **no content** - no map, no stale journey list, no partial
  figures. What continues is **recording**: the foreground service keeps sampling, the local store
  keeps writing, and the outbox delivers everything once a connection returns, in the background
  and without the user being asked to do anything.
- **Why showing nothing is the right answer rather than a limitation:** every figure on these
  screens is computed on the server from the full stored set, and the device cannot reproduce them.
  A cached list or a half-drawn map would be showing numbers that may already be wrong, which is
  worse than showing none - and this product's rules forbid presenting an approximation as a
  measurement.
- **What the user is told instead:** that the map needs a connection, **and** that recorded journeys
  are safe and unaffected. Two separate facts, both stated, because someone looking at a missing map
  will assume the worse of them unless told otherwise.
- **This was already how Phase 3 behaved**; D-56 records it as a rule so a later phase does not
  "improve" the offline experience by caching content into it.

### D-57 - The server counts graphemes the way the Flutter client does, not the way .NET does
- **Date:** 2026-12-02
- **Status:** implemented. **Found by a test, and the fix was measured rather than reasoned**
- **The problem.** D-51 fixed the text limit at 2,000 **grapheme clusters** and required that client
  and server count identically, because a mismatch means text that the app says fits is rejected on
  submit. The obvious implementations disagree:

  | | `ক্ষ` (one Bengali conjunct) |
  |---|---|
  | .NET `StringInfo.GetTextElementEnumerator` | **2** |
  | Dart `characters` (used by the app) | **1** |

  `StringInfo` implements the older text-element rules, which break after a virama. Dart implements
  Unicode 15.1, whose rule **GB9c** keeps an Indic conjunct together.
- **Why this was not a curiosity.** Bengali text is conjunct-heavy. Left alone, a Bengali user would
  be shown "1 character" per conjunct by the app and charged 2 by the server, so conjunct-heavy
  text would be refused at roughly **half** the stated limit. That is exactly the discrimination
  D-51 fixed the counting unit to prevent - reintroduced one layer down, where nobody would look
  for it.
- **Decision: the server follows the client.** The user's count is the one that has to be true, so
  `MomentText.CountGraphemes` merges clusters joined by a virama on top of `StringInfo`. The linker
  set is Unicode 15.1's `InCB=Linker` - Devanagari, Bengali, Gurmukhi, Gujarati, Oriya, Telugu,
  Kannada, Malayalam. Tamil is deliberately absent, because its virama is not a linker under that
  rule.
- **The join is conditional, and that was the second bug.** A first version merged across a virama
  unconditionally, which made `ক্ ক` two characters instead of three - one stray virama would have
  merged two words into a single character. Unicode joins a linker only to a following
  **consonant**, so the implementation requires the next element to begin with a letter.
- **Every figure here was measured against the client, not reasoned about.** A throwaway Dart test
  was run to get the real numbers before the C# was changed, and again to settle the edge cases:

  | Input | Dart | Server |
  |---|---|---|
  | `ক্ষ` conjunct | 1 | 1 |
  | `ক্ষ্ম` chain of two viramas | 1 | 1 |
  | `ক্` trailing virama | 1 | 1 |
  | `ক্ ক` virama, space, consonant | 3 | 3 |
  | `ক্7` virama then digit | 2 | 2 |
  | Family emoji (ZWJ sequence) | 1 | 1 |
  | `আমার সোনার বাংলা` | 10 | 10 |

- **What remains a risk, stated rather than hidden.** Two independent Unicode implementations are
  not guaranteed to agree forever: Dart's will track newer Unicode versions, and .NET's legacy
  rules will not. The table above is a set of fixtures in `MomentTextTests`, so a divergence fails
  a test rather than reaching a user - but only for the cases listed. Tracked as **I-32**.
- **The approximation that is knowingly imperfect.** `InCB=Consonant` is a large Unicode table that
  .NET does not expose, so "begins with a letter" stands in for it. That separates a consonant from
  the space, digit and punctuation cases that actually occur and were checked. A script where it
  diverges would show up in the fixtures.

### D-58 - A Moment is one occasion at a place, carrying text, one file, or both - and never nothing
- **Date:** 2026-12-11
- **Status:** implemented. Derived from D-49, D-50 and D-52 rather than adding to them
- **Decision, which is the shape of the aggregate:**
  - A Moment belongs to exactly one location anchor and carries **at most one** photo or video,
    plus optional text. At least one of the two must be present.
  - A second capture at the same place is **a second Moment**, not a second file on the first.
- **Why one file per Moment and not a collection.** D-50 makes a capture one photo, and D-49 makes a
  revisit a new Moment at the same anchor. So the only way a Moment could hold several files is if
  something imported them, which M-01 forbids. Modelling it as a collection would cost nothing
  today and would eventually be the way five photos end up on one Moment - at which point the
  per-location ceiling of five has been satisfied in the code and broken in fact. It is a one-to-one
  relationship with a unique index behind it.
- **Why "never nothing" is an invariant and not a validation.** A Moment with no text and no file is
  a row recording that a user stood somewhere, which is not a memory and is not something this
  product claims to collect. It is enforced at construction, which is possible only because the
  bytes arrive as a `MomentMediaDraft` and the Moment builds its own asset row - a two-step
  "create then attach" would have made the invariant a rule somebody has to remember.
- **The consequence, which is a product rule in its own right:** removing the only thing in a
  Moment is refused, and the user is told to delete the Moment instead. Silently deleting the
  Moment on their behalf would be a surprise; leaving an empty row would be a lie.
- **Two timestamps, kept apart (M-05).** `CapturedAt` is the device's, because only the device saw
  the capture happen, and it is never overwritten. `ReceivedAt` is the server's, and it is what the
  storage path is built from (D-53). A capture more than 24 hours ahead of server time is refused
  outright, the same rule and the same window the raw location tier applies (AS-04).
- **The allowance is not on the Moment.** It stays on `MomentLocation`, which outlives any Moment,
  because several Moments at one place share one budget of five (D-49). Nothing about the Moment
  counts anything.
- **What is deliberately absent.** No soft-delete column and no `State`: nothing yet reads a deleted
  Moment, and a deleted-but-present row is how a deletion fails to propagate (M-07). No public
  approximated coordinate either - A-02 says it is computed at publish time and stored immutably,
  and there is no public surface until Globe, so computing one now would store a value nothing can
  read against a secret nothing has chosen. Public Moments created before Globe exists will need
  that value backfilled, which is a migration rather than a redesign.

### D-59 - "Still at the place" means within 100 m of the Moment, proved by a fix good enough to say so
- **Date:** 2026-12-11
- **Status:** implemented. Settles the question D-52 left open
- **The question D-52 left:** editing is permitted only while the user is still inside the Moment's
  radius, and "the check needs a current fix, which may be stale, absent or inaccurate."
- **Decision - four outcomes, not a boolean:**

  | Outcome | When | What the user is told |
  |---|---|---|
  | Permitted | inside the radius, with a usable fix | the editing controls are available |
  | `OutsideRadius` | a good fix, too far away | "you have left the place; you can still delete it" |
  | `FixTooInaccurate` | a real fix whose accuracy is worse than 100 m | "your location is not precise enough right now" |
  | `InvalidFix` | not usable numbers at all | a bug, reported as one |

  **No fix at all is refused one tier up**, where the absence is visible. An edit permitted on a
  missing fix is an edit permitted anywhere, which is the whole rule gone.
- **The radius is measured from the Moment, not from the anchor.** The anchor is where the user
  first captured something nearby and can be a full 100 m from this Moment, so measuring from it
  would permit edits up to 200 m from where the thing actually happened. "Still at the place" means
  still where *this* happened. It is the stricter of the two readings and the one the user's words
  say.
- **A fix vaguer than the radius establishes nothing, so it is refused.** A fix accurate to 400 m
  cannot place anybody inside a 100 m circle, however close its coordinates happen to be.
  Accepting it would make the rule enforceable only against users whose phones happen to know
  where they are - the opposite of a rule. The boundary is inclusive: accuracy of exactly 100 m is
  the worst fix that still means something, and urban fixes sit near it.
- **Visibility is not frozen by the edit rule, and that is a reading rather than a stated rule
  (I-34).** What D-52 freezes is the record - the text and the file - so that nobody can rewrite
  last year's Moment into something it was not. Visibility is a privacy control, not part of the
  record: a user who shared something and walked away must be able to unshare it from wherever they
  are, and freezing that would trap them with a published Moment they regret. Publishing an old
  Moment from elsewhere remains possible and is not a falsification, because its place and time are
  still what they were.
- **Deletion is never location-checked**, which D-52 already settled and which a test asserts from
  5 km away.

### D-60 - Two accepted media formats, server-chosen extensions, and a duration read from the file
- **Date:** 2026-12-11
- **Status:** implemented in the domain. The duration reader itself is part of the media tier
- **Decision:**
  - The upload whitelist is **`image/jpeg` and `video/mp4`**, and nothing else.
  - The **file extension is chosen by the server** from the resolved kind, never taken from the
    request.
  - A video's **duration is read from the file's own container**, never from the request body.
  - Size ceilings: **12 MiB** for a photo, **64 MiB** for a video.
- **Why a whitelist of two.** Every byte of media in this product comes from the app's own camera
  (M-01, D-50), and that camera produces JPEG and MP4. Anything else arriving at the endpoint did
  not come from a capture, so there is nothing to gain by accepting it and a file format to defend
  by not. `image/svg+xml` is the sharpest example of what the list keeps out: an SVG is a document
  that can carry script, and it would be stored as an image and served as one.
- **Why the extension is not the client's.** It becomes a real name on a real filesystem (D-53). A
  client-supplied extension is how a stored file becomes something other than a stored file, and
  never using one is stronger than escaping one. The content type is likewise derived from the kind
  when serving, so a row can never claim a type its kind contradicts.
- **Why the duration cannot come from the request, which is the point of this entry.** M-03 is a
  **server-side** limit. A duration taken from the client's claim is not a server-side limit - it
  is a client-side limit with a server-shaped hole in it, and the hole is exactly the one that lets
  a ten-minute video be stored as "15 seconds". MP4 states its duration in its own `mvhd` header, so
  the server can read it from the bytes it has just received without a transcoder or a new
  dependency. The domain already refuses a video with no duration rather than defaulting it to
  zero, so there is no path that stores a video nobody measured.
- **The size ceilings are engineering's, not the user's, and are recorded as such (I-35).** No
  approved rule bounds a file's size, but something must: an unbounded upload endpoint is a way to
  fill a disk, and media is already expected to be the dominant running cost (R-06). 12 MiB is
  about twice a full-quality 12-megapixel JPEG. 64 MiB accepts 15 seconds of 1080p30 (around 30 MB)
  and refuses 15 seconds of 4K (around 90 MB), which means **the app must cap its own capture
  resolution** rather than let a user discover the limit after recording.
- **A replacement is written under a new filename, which refines D-53 without contradicting it.**
  D-53's layout named the file after the asset. The asset row keeps its identity across a
  replacement - that is what keeps "one file per Moment" true at every instant rather than only
  between statements - so a per-file identifier is used for the name instead:
  `{yyyy}/{MM}/{momentId}/{fileId}.{ext}`. Every component is still server-generated, and a
  half-written replacement can no longer land on top of the photo it was replacing.
- **The order of a replacement is fixed, and the domain enforces it by having no other order.**
  `MomentAsset.Replace` returns the storage key it displaced rather than deleting anything: the row
  is committed first, and only then are the old bytes removed. The reverse order means a failed
  commit leaves a Moment pointing at a file that no longer exists. One is a broken Moment; the
  other is a file nobody points at, which a sweep can find.

### D-61 - Nothing hands `IMediaStore` a path, and the stored layout loses its per-Moment folder
- **Date:** 2026-12-11
- **Status:** implemented in the application tier. Refines D-53, which it does not contradict
- **Decision:**
  - `IMediaStore.SaveAsync` is told **the kind of media and nothing else**. It invents the key. No
    caller passes a path, a filename or an extension, and `OpenReadAsync` and `DeleteAsync` take
    only a key the store itself produced.
  - The layout becomes `{yyyy}/{MM}/{dd}/{fileId}.{ext}`, where `fileId` is a fresh GUID **per
    stored file** and the date is the server's receipt date.
- **Why the per-Moment folder is gone, and why that is a simplification rather than a loss.** D-53
  put each Moment's assets in their own folder so that M-07's deletion would be one recursive
  delete. D-58 then settled that **a Moment carries at most one file**, which makes that folder a
  directory containing exactly one thing: deleting the file by its key already is a single delete.
  The folder was solving a problem that no longer exists.
- **Why it had to go anyway, which is the stronger reason.** The bytes are written **before** the
  Moment row exists - they have to be, because the byte count and a video's duration are the
  server's own measurements and the row records them (D-60). A path containing the Moment's
  identifier would therefore need that identifier before the Moment was created, which means
  either the service generating entity identities or a second move-the-file step. Both are worse
  than a path that does not need it.
- **And it is better for one more reason that was not the motive.** A storage key that cannot be
  derived from a Moment identifier is a key a leaked identifier does not expose. D-53 already
  wanted unguessable filenames and required media to be served through the API rather than from a
  static path; this makes the two independent of each other.
- **The day shard rather than the month.** Same reasoning as D-53's date shard - keeping a
  directory small enough to enumerate - one level finer, because a flat month of a user base's
  uploads is the sort of directory that is fine until it is not.
- **Every component is still server-generated**, which is the property D-53 exists to protect:
  there is no client string in a stored path, so there is nothing to escape.

### D-62 - No request can claim a rewarded ad, because there is no field for it
- **Date:** 2026-12-11
- **Status:** implemented. Narrows nothing and decides nothing about the provider, which is I-12
- **Decision:** whether an ad-gated upload may proceed is asked of `IRewardedAdEntitlement`, and
  **no method in the Moment service takes a parameter a client could fill in**. The only
  implementation until Phase 11 is `NoRewardedAdProvider`, which answers no to everything and logs
  each refusal at warning level.
- **Why an interface with a refusing implementation, rather than a `bool` passed down.** The
  approved rules require server-side verification and forbid treating a client callback as proof
  (R-09). A boolean parameter would satisfy that rule exactly until somebody wired it to a request
  body, which is the sort of change that looks like plumbing in a diff. Having no parameter means
  there is nothing to wire.
- **Why refusing is the correct behaviour and not a stub.** No provider has been chosen, so there
  is nothing the server can verify an ad against, and the honest answer to "has this user earned an
  extra upload?" is no. The alternative - accepting the client's word until Phase 11 - is free
  photos for anybody who sends `adWatched: true`, found by whoever notices first.
- **What it costs, stated plainly:** until Phase 11, a user who spends their two free uploads at a
  place cannot upload a third there, and is told it needs a rewarded ad. That is a real limitation
  of the prototype and the right one: the missing provider is visible as a refused upload rather
  than invisible as a free one.
- **The warning log is the signal.** Every refusal is a user who hit the free limit and could not
  get past it, which is the measurement that says when the ad work has become urgent.

### D-63 - Two orderings in capture, both chosen against the user's disadvantage
- **Date:** 2026-12-11
- **Status:** implemented and tested
- **The orderings, and what each one prevents:**

  | Order | Why |
  |---|---|
  | Ceiling → bytes → **ad last** | A video refused for running over 15 seconds never costs somebody the ad they sat through |
  | Row committed → **bytes deleted after** | A failed commit leaves a file nobody points at, rather than a Moment pointing at a file that is gone |

- **Why the ad is taken last, in full.** The size and the duration are the server's own
  measurements, so they are not known until the file has arrived (D-60). Consuming the entitlement
  before the write would mean an upload refused for being too long, too large or unreadable had
  already spent the ad - the user watched it and got nothing. Consuming it afterwards costs
  **bandwidth on an upload that is then deleted**, and that cost is only paid by a client that did
  not ask what the upload would cost first, which is what the allowance preview exists for. A
  wasted upload is recoverable; a wasted ad is not.
- **The ceiling is still checked first**, because no ad lifts it and there is no reason to accept
  bytes that cannot be stored under any circumstances.
- **Why the bytes go last.** Deleting first and committing second means a failed commit leaves a
  Moment whose photo has been deleted - a broken Moment, visible to its owner, unfixable. The
  other order leaves an orphaned file, which is invisible and which a sweep can find. The domain
  enforces this by having no other option: `MomentAsset.Replace` and `Moment.RemoveMedia`
  **return** the displaced storage key instead of deleting anything.
- **A cleanup never becomes the failure.** Every delete on a cleanup path is best-effort: a failure
  is logged and the orphan is left. A user who asked for a Moment to be gone, and whose Moment is
  gone, is not told the deletion failed because a file handle was busy.
- **The duplicate rule is applied to every Moment, not only to media ones.** D-49 refuses two
  uploads at the same location with the same timestamp, and names photos and videos. This
  implementation refuses **any** second Moment at the same anchor with the same capture instant,
  because a second Moment at the same place at the same instant is a double submission whatever it
  carries - and a retry of a real capture never reaches that check, since it is resolved by its own
  device identifier first. A user who genuinely wants two Moments one after another gets them: the
  timestamps differ.
- **The anchor lookup picks the nearest when more than one qualifies.** Two anchors 150 m apart
  both cover the ground between them, and a point there is genuinely at both. Nearest is
  deterministic and is the one a person would point at; taking the first row returned would make
  the answer depend on the query plan.
- **The nine-cell lookup lives in the service, not in a query.** The rule that hands out free tiers
  is therefore testable without a database, and a test asserts that an anchor on the far side of a
  cell boundary is still found - the failure that would silently create a second anchor metres from
  the first and silently hand out a second free tier.

### D-64 - The media store verifies the bytes, measures them, and never trusts a path
- **Date:** 2026-12-11
- **Status:** implemented and tested. The implementation D-60 and D-61 called for
- **What the filesystem media store does that a plain file copy would not:**
  - **Counts the bytes while writing** and stops at the ceiling mid-stream. `Content-Length` is a
    claim: a client can understate it and a chunked upload has none. Buffering the upload to
    measure it first would turn an oversized file from a refusal into a memory problem.
  - **Checks that the bytes begin the way the declared format must begin** - the JPEG
    start-of-image marker, or an MP4's `ftyp` box at offset 4. The whitelist in
    `MomentMediaFormat` checks a *declaration*; this checks the *content*. A product that only
    does the first stores whatever anybody sends under whichever of the two names they prefer, and
    `image/svg+xml` renamed to `image/jpeg` is a document that can carry script.
  - **Reads a video's duration out of its own container**, which is what makes M-03 a server-side
    limit rather than a client-side one with a server-shaped hole in it.
  - **Deletes whatever it wrote before any refusal leaves the method**, so a rejected upload never
    leaves a file behind.
  - **Resolves every key and refuses anything outside the root**, checking the *resolved* path
    rather than the text of the key, because the resolved form is the only one that cannot be
    talked around.
- **Why a hand-written MP4 reader rather than a library or a transcoder.** The duration is two
  numbers in a header: a timescale and a tick count, inside `moov/mvhd`. Reading them needs no
  dependency, no native binary and no decoding of a single frame of video, and the alternative -
  shelling out to ffprobe - adds an external process to the upload path and a binary to deploy.
- **It is also a hand-written parser of attacker-controlled input, which is the classic shape of a
  bad afternoon**, so it is written as such: no recursion beyond the one level it needs, a bound on
  how many boxes it will walk, every declared length checked against what remains of the file, and
  nothing allocated to a size the file chooses. A file it cannot make sense of is reported as
  unreadable rather than guessed at. Of its 27 tests, 18 are files it must
  refuse - a box shorter than its own header, a box claiming to end past the end of the file, a
  timescale of zero, the "duration unknown" sentinel, two thousand tiny boxes, a truncated file -
  and 9 are durations it must read.
- **Measuring is separate from judging, on purpose.** The store reports a 60-second video without
  complaint; the service refuses it and deletes it. That separation is what lets the rewarded ad be
  consumed after the file has been measured (D-63), so a video refused for running long never costs
  somebody the ad they watched.
- **`FileMode.CreateNew`, never overwrite.** The key is a fresh GUID, so a collision cannot happen;
  if one ever did, overwriting would destroy somebody's photo.
- **A new test project, `MomentPath.Infrastructure.UnitTests`**, because none of this needs a
  database and the existing integration suite requires SQL Server. It runs against a real temporary
  directory rather than an abstraction over the filesystem: almost everything worth testing here is
  about what is left on disk, and a fake filesystem would make all of it pass without being true.

### D-65 - Two vulnerable transitive packages are pinned, and the pins say why
- **Date:** 2026-12-11
- **Status:** implemented. Found by NuGet's own audit, which a fresh restore surfaced
- **What was found.** A restore of the solution reported three high-severity advisories against
  packages nothing in this project references directly:

  | Package | Version | Advisory | Arrives under |
  |---|---|---|---|
  | `Microsoft.Bcl.Cryptography` | 10.0.2 | GHSA-jhxf-6qff-p2jg | `Microsoft.IdentityModel.Tokens`, via both the JWT path and EF's SQL Server provider |
  | `System.Text.Json` | 11.0.0 | GHSA-jhxf-6qff-p2jg, GHSA-mr7c-36pq-2g89 | `Microsoft.Extensions.DependencyModel`, via EF's design-time package and Serilog's configuration reader |

- **Decision:** pin each vulnerable leaf directly - `Microsoft.Bcl.Cryptography` 10.0.16 in
  `MomentPath.Infrastructure`, `System.Text.Json` 11.0.1 in `MomentPath.Api` - which is the remedy
  NuGet's audit itself asks for. A restore is now clean of all three.
- **Why pin the leaf rather than raise the parents.** Four separate dependency paths lead to
  `Microsoft.Bcl.Cryptography`, through packages this project does not choose the versions of.
  Pinning the leaf closes every path at once; chasing the parents means raising packages for a
  reason unrelated to what they do, and missing one.
- **Both pins carry a comment saying what they are for and when they go**, because a version
  constraint with no explanation is one nobody dares remove. They go when those packages ship a
  graph that does not need them.
- **This was not introduced by any work here.** It was invisible because the projects were already
  restored, and NU1903 is reported at restore time: adding a project forced a fresh restore and the
  advisories appeared. Worth recording as a lesson about this project's warning count - **0
  warnings on an incremental build is not the same as 0 warnings on a clean one.** AS-01 already
  says package versions must be re-verified at the moment of each decision; this is the same point
  about a decision nobody made.

### D-66 - The Moment endpoints: a multipart capture, codes a client can act on, and no URL for a file
- **Date:** 2026-12-11
- **Status:** implemented and tested end to end against real SQL Server and a real disk
- **The routes**, all owner-scoped from the access token, all addressed by the device's own
  identifier:

  | Route | What it is for |
  |---|---|
  | `GET /api/v1/moments/allowance?latitude=&longitude=` | what the next upload here would cost |
  | `POST /api/v1/moments` | capture: multipart, 201 the first time and 200 for a retry |
  | `GET /api/v1/moments` | the owner's Moments, newest capture first, optional window |
  | `GET /api/v1/moments/{id}` | one Moment |
  | `GET /api/v1/moments/{id}/media` | the bytes, through the API |
  | `PUT /api/v1/moments/{id}/text` | rewrite the caption - needs a fix (D-52) |
  | `DELETE /api/v1/moments/{id}/text` | remove the caption - no fix needed |
  | `PUT /api/v1/moments/{id}/media` | add or swap the file - needs a fix |
  | `DELETE /api/v1/moments/{id}/media` | remove the file - no fix needed |
  | `PUT /api/v1/moments/{id}/visibility` | who may see it - never location-checked (D-59) |
  | `DELETE /api/v1/moments/{id}` | delete it - always allowed, 204 |

- **Capture is a multipart form, not JSON.** Base64 in a JSON body inflates every upload by a third
  and forces the whole of it into memory before a single field can be checked. The scalar fields
  are a contract type the Flutter client can mirror; the file is a separate parameter because
  `IFormFile` lives in ASP.NET Core and the contracts assembly deliberately depends on nothing.
- **`[RequestSizeLimit]` and `[RequestFormLimits]` are on both upload routes, and the default would
  have been wrong in a way nothing would have explained.** Kestrel's own request-body ceiling is
  30 MB - well under this product's 64 MiB video ceiling - so without them a long video would be
  cut off before any handler saw it: a bare 413 with no code, no message, and nothing in the log to
  say which limit had been reached. The limit is set above the domain's so that an oversized file is
  refused by the rule that knows why, with a code the client can act on, rather than by a transport
  limit that cannot tell a 65 MiB video from a 65 MiB photo.
- **Eight new error codes, because the client has to do something different for each.** A single
  `conflict` would make that impossible: needing an ad opens an ad, being at capacity offers a swap,
  having walked away explains why the edit button did nothing, a file too long asks for a shorter
  one. A product that returned one code for all four would have to guess, in front of the user.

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

- **Why 403 and not 402 for an ad.** 402 Payment Required is tempting and was rejected: watching an
  ad is not a payment, 402 carries payment semantics that some intermediaries and client libraries
  act on, and the thing a client must branch on is the code rather than the status. 403 says
  accurately that the request is not permitted as it stands, and the code says what would change
  that.
- **Media has no URL.** The response describes the file - kind, content type, byte size, duration,
  which tier paid for it - and carries no storage key and no link. The bytes are read through
  `GET /{id}/media`, after the query has already scoped the row to its owner (D-53), so there is no
  path to keep, forward or walk by guessing, and nothing to leak if a response is cached somewhere
  it should not be. That response is marked `no-store, private` for the same reason, and its
  content type comes from the stored kind rather than from anything a client uploaded.
- **A Moment belonging to another account is 404, not 403**, the rule the journey endpoints already
  follow: a 403 would confirm that an identifier is in use.
- **The allowance endpoint is advice, not a permit.** A client should ask it - the worst moment to
  learn that an upload needs an ad is once the photo has been taken - but nothing in the capture
  path consults the answer. Every limit is re-decided server-side on the request that would spend
  it.
- **40 integration tests**, against real SQL Server and real files: the free tier being spent and
  then refusing a third upload, a retry resolving to the first Moment with its bytes discarded, a
  swap charged like an upload, a removal that frees a slot without refunding a free upload, a PNG
  wearing a JPEG's content type, a 60-second video refused on the length the server measured, an
  edit from a kilometre away, an edit with a fix too vague to place anybody, text removed from
  anywhere, visibility changed from anywhere, a stranger receiving 404 for all of it, and the
  published OpenAPI document actually describing capture as `multipart/form-data`.
- **A test found a rule rather than a bug**, which is worth recording: a list test dated two
  Moments two days apart in the future and was refused as clock skew. The ≤24 h rule was doing
  exactly what it is for. The fixture now dates them in the past.

### D-67 - The device captures first and sends later, and the text counter is a contract
- **Date:** 2026-12-11
- **Status:** implemented and tested. The Flutter data tier for Moment capture; the camera and the
  screens are still to come
- **Capture is local-first, and the service that performs it never touches the network.** A
  `MomentCaptureService.capture` call writes a row and an outbox entry and returns; the outbox
  delivers whenever it can. That is what makes capturing in a cellar with no signal the ordinary
  path rather than an error case, and it is why the result type is named for what actually
  happened - the Moment is **on this device**, which is not the same claim as "saved".
- **The order of operations was the part worth arguing about.** The file is moved out of the
  camera's temporary directory *before* the row is written, because a row pointing at a file that
  is not there loses the user's photograph, while a file no row points at only wastes bytes. That
  trade is only defensible if the second case is cleaned up, so a failed write deletes the file it
  adopted, and a test asserts the directory is empty afterwards.
- **Media lives in the app's documents directory, never a cache directory.** The system may empty
  a cache whenever it wants space, and a queued Moment whose file has been emptied away is lost
  data - the one outcome the approved rules forbid outright. The cost is storage the app has to
  account for, which is why every deletion path is paired with a row.
- **A queued Moment's payload holds its identifier and nothing else**, which is the opposite of
  what the tracking payloads do, and the difference is deliberate. A location batch is frozen at
  enqueue time because re-reading later would quietly include fixes recorded after the batch was
  formed. A Moment is a single row the user can still correct while it waits, so the handler reads
  it at send time: freezing it would upload a caption the user had already fixed. It also keeps
  coordinates and captions out of a second table.
- **Only capture and deletion are queueable.** Editing text or swapping a file is refused by the
  server once the user has left the place (D-52), so a queued edit delivered an hour later from
  somewhere else would be refused anyway - queueing it would manufacture a failure and report it
  late. Those are interactive calls that fail immediately and visibly. **A visibility change is
  also interactive**, even though the server does not location-check it: queueing "make this
  private" would mean telling somebody their Moment is private while it is still public on the
  server, and that is not a lie this product should be able to tell.
- **A refusal is written on the row and never retried.** The eight product codes (D-66) all mean
  the user has to do something: watch an ad, delete something at that place, go back, retake. A
  queue that retried those for a day would spend a day's battery discovering the same thing and
  never tell anybody. Everything that is a property of the connection, the server's health or an
  expired session is retried, and the photograph waits.
- **A refused Moment keeps its file.** A photograph refused because the place is full is still the
  user's photograph; they may delete something there and try again, or keep it as text alone.
  Nothing on the device deletes a capture because the server said no.
- **The grapheme counter is one half of a contract, and the tests say so.** The limit is 2,000
  grapheme clusters, the server counts them the way Dart's `characters` package counts them
  (D-57), and the same fixtures with the same expected numbers now exist on **both** sides -
  `MomentTextTests` on the server and `moment_text_test.dart` on the device. If either moves, the
  other fails. Without that, a counter saying "fits" is followed by a rejection on submit, and the
  first person to find out is a user with a Bengali keyboard.
- **The one divergence is stated rather than hidden: the device does not apply Unicode NFC
  normalisation.** The server does. Dart has no normaliser in its core libraries and a correct one
  is a large table, not twenty lines, so it is left out rather than approximated. The consequence
  is bounded: for text in a decomposed form the server may store a string that differs byte for
  byte and may count a different number of graphemes. Both are legitimate readings of the same
  visible text, the server's is authoritative, and the gap is only reachable by text no mobile
  keyboard produces. Recorded as R-17 rather than treated as done.
- **Normalisation runs on submit, not while somebody is typing.** Rewriting text in the middle of
  being written - eating a blank line, moving a cursor - is a worse experience than a counter that
  settles by one or two when the Moment is saved.
- **The limits are duplicated on the device, and the duplication is labelled.** A client that
  asked the server what the limits are would need a round trip before it could draw a text field,
  which is exactly the moment a phone is least likely to have a connection. So the figures are
  copied, the file says plainly that they are a copy, and the authority stays on the server where
  nobody holding the phone can edit it.
- **Schema 3 adds one table**, `captured_moments`, purely additively. Delivery state is **not**
  duplicated on it: attempts, backoff and terminal failure belong to the outbox, which implements
  them once for every feature. The row carries only `isQueued` (handed over, not delivered),
  `syncedAt` (set when the server confirms) and `serverRefusalCode`.
- **The upgrade is tested from schema 1 as well as from schema 2**, because a device that has not
  been opened since Phase 1 runs both steps in one go, and "each step works" is not the same
  statement as "the sequence works". The schema-2 fixture is *constructed* - the current code
  creates everything, data is recorded through the real DAO, then the Moment table and the version
  marker are taken back out - so it cannot drift from what schema 2 meant the way a hand-copied
  `CREATE TABLE` would. Schema 1 is still written out literally, because its outbox columns had
  different types and it cannot be built by removing things.
- **The outbox worker's composition moved out of the tracking feature** into
  `services/sync/outbox_providers.dart`. It is shared infrastructure - one queue, one retry
  policy, one definition of a terminal failure - and leaving it inside one feature's provider file
  is how a second feature's handler ends up unregistered and a queue ends up holding entries
  nothing can send.
- **A column could not be called `text`.** Drift's own column builder is `Table.text()`, and a
  field of that name shadows it and breaks every other column in the table. The getter is
  `momentText` with `.named('text')`, so the SQL column still matches the server's field name.
  Worth recording because the failure mode was a silent one: code generation produced an empty
  database class rather than an error, and the first real signal was four unrelated "undefined
  name" errors.


---

### D-68 - The capture screen keeps M-01 by omission, pins its own controls, and says what an upload will cost
- **Date:** 2026-12-12
- **Status:** implemented and tested. The camera, the capture screen and Your Moment's list;
  the viewer and the edit path are still to come
- **The camera-only rule is kept by the absence of a picker, and that absence is asserted.** M-01
  forbids gallery and file import, and **the server cannot enforce it**: a photograph taken on this
  phone and one chosen from its gallery are the same JPEG, byte for byte. So this is the one
  requirement in the project held by something not being written, which makes a comment the wrong
  instrument. Two tests look for a gallery button, a file button, a "Choose", an "Upload", four
  plausible icons and an "import", and pass by finding none of them. The day somebody adds a
  picker, those fail with the requirement's name attached.
- **The camera sits behind an interface, and the interface hands back a widget.** That is an odd
  shape for something called a service and it is the honest one: the plugin's preview is a platform
  view only it can build, and an interface returning a texture id would leak everything and hide
  nothing. The reason for the seam is not test convenience - it is that **no test can open a real
  camera**, so a screen written directly against the plugin would be a screen with no tests at all,
  including no test of the fifteen-second cap, the retake path, or what happens when there is no
  camera. `PluginMomentCamera` holds the lifecycle and decides nothing; every product rule lives
  above it.
- **Capture resolution is capped at `ResolutionPreset.medium`, which is I-35 arriving as a product
  decision.** The ceilings are 12 MiB a photo and 64 MiB a video; a modern sensor at full resolution
  can exceed both, and a user who discovers that after the moment has passed has lost it. A smaller
  frame also uploads on the connection a phone outdoors actually has.
- **The fifteen-second limit is enforced by stopping, not by refusing.** The app stops the recording
  itself at the limit and shows a countdown rather than a stopwatch, because the limit is the thing
  the user has to plan around. Letting it run and refusing the clip afterwards throws away a
  recording of something that has already happened, and no retake brings that back. The server still
  measures the file's own container (D-60) and its answer is the one M-03 is applied to; the app's
  figure is its own stopwatch, so the review screen says "about 7.4 seconds" rather than claiming a
  measurement it did not make.
- **The allowance is shown before the shutter, in four states rather than two.** Free uploads left,
  an ad needed, the place full, and **not known**. The last is the one that needed deciding: the
  allowance is advice (D-66) and nothing in the capture path consults it, so a failed request leaves
  the screen saying the figure is unconfirmed and inviting the capture anyway. It neither asserts a
  number nobody gave it nor withholds the camera over a number that decides nothing. For the same
  reason the failure is caught **broadly rather than as `ApiFailure`**: nothing about a figure the
  screen only displays should be able to stop a capture, and a narrower catch meant a bug in that
  one call took the camera down with it.
- **The ad state tells the truth about the prototype.** There is no rewarded-ad provider (I-12), so
  the banner says both free uploads are used, ads are not available in this build, a photo here will
  be refused - **and a written Moment will not**. "Watch an ad" with no ad to watch would be worse
  than saying nothing.
- **A refused camera permission leads to app settings.** Android does not ask twice once somebody
  has chosen "don't allow", so a screen whose only answer is a retry button is a screen with no
  answer: it was a dead end, and a comment claimed otherwise. The banner now opens the app's
  settings page, reusing the tracking tier's `openAppSettings` - which opens *the app's* page and is
  not specific to location. The retry button stays where retrying can work, which is a camera
  another app had taken; a device with no camera will not grow one and is offered text instead.
- **No camera and no fix are not the same kind of failure, and the screen treats them differently.**
  Without a camera, text alone is still a Moment (M-04) and the screen says what is missing and
  keeps working. Without a location fix, **nothing can be saved at all** - a Moment records where it
  happened, and storing one at 0,0 or at the last known place would be a fabrication. One is a
  reduced screen; the other is a refusal.
- **The controls are pinned below the scroll view, and that is a correction.** With them at the end
  of one long `ListView`, a preview tall enough to frame a photograph in put the shutter at
  y = 1,376 on an 800x600 surface: the first thing a user had to do on the capture screen was scroll
  down to find out how to capture. Controls now sit outside the scroll view where nothing above can
  move them, the preview has a height ceiling so the picture and the caption are visible together,
  and a test asserts both controls are on a phone-shaped screen without scrolling.
- **The list shows this device's captures, not the server's.** A Moment is the user's whether or not
  the upload has happened, and a list of only what the server confirmed would make a Moment captured
  on a train vanish until the train reached a city. Which obliges it to say where each one stands
  (M-08), so three states are shown and told apart - confirmed, on this device and waiting, and
  refused with a reason - and the save button reads **"Save on this device"**, because that is the
  promise being made. **A refusal code this build does not recognise is shown with the code rather
  than hidden**, since a Moment that did not upload and cannot say why is still something its owner
  is entitled to see; swallowing it would leave a tile saying "waiting" for ever.
- **Deletion asks first.** It is the one operation the rules allow from anywhere at any time (D-52),
  which makes it the one operation a mis-tap can complete. A dialog is cheap; the photograph is not.
- **Capture is a child route of the Moment and Path branch, not a top-level push.** A top-level push
  covers the shell and disposes the branch, which would reset Your Path and its recording state
  while somebody takes a photograph - and recording a journey while capturing a Moment is the
  product's central case, not an edge one.
- **Video capture is built while I-36 is still open, and the argument for that is specific.** The
  unreconciled question is whether a video is an ordinary upload under D-49 or carries M-03's own
  three-ad entitlement. The two readings **agree completely inside the free tier**, and outside it
  **neither is reachable**, because no ad provider exists and so no upload past the free two
  succeeds under either answer. The divergence becomes real the day an ad provider is chosen, and
  not before. Building the capture surface therefore pre-empts nothing; the charging question stays
  open where it belongs.

---

### D-69 - The viewer makes D-52 legible, and an edit is written from the server's answer
- **Date:** 2026-12-12
- **Status:** implemented and tested. The viewer, the edit path, and the replacement camera
- **The device mirrors the server's edit verdict rather than guessing from a boolean.**
  `MomentEditability` repeats `Moment.EvaluateEditLocation` step for step - invalid numbers, then a
  fix vaguer than the radius, then the distance, with both boundaries inclusive at 100 m - and the
  device's tests use the server's own fixtures and expected verdicts. It decides nothing: the server
  re-decides on the request. It exists because **a control that is live when the edit will be
  refused is a control that lies**, and "the button does nothing" is the worst available explanation
  of a rule this unusual.
- **There is a fifth verdict the server does not have: no fix at all.** The server refuses a missing
  fix one tier up, where the absence is visible in the request. On the device it is an ordinary
  state - indoors, or a permission withdrawn since the capture - and it reads completely differently
  to a user than being told they are in the wrong place. One is a wait; the other is a refusal.
- **"Check again" is offered on every refusal except having walked away.** A fresh fix can change
  the answer when the current one is vague or absent, and cannot possibly change it for somebody
  5 km away. Offering it there would be a small lie, and the screen would be inviting the user to
  tap something that can only fail.
- **Only two controls are frozen, and the screen draws that line explicitly.** Rewriting the words
  and replacing the file need the user to be there. Removing the words, removing the file, changing
  who can see it, and deleting all stay available from anywhere - because removing is not rewriting
  (D-52), visibility is a privacy control rather than part of the record (D-59, I-34), and deletion
  is never location-checked. A single "frozen" state covering all six would have been simpler and
  would have trapped users with content they regret.
- **Deletion is the only action on this screen that works with no connection, and it says so.**
  Every edit is interactive by decision (D-67), so offline none of them work. That is a real
  limitation of the design and the dialog states it, rather than leaving a user to discover it as a
  spinner that never ends.
- **An edit writes the row from the server's answer, nulls included.** The response is the Moment as
  the server now holds it, and `applyServerState` sets every field from it - text, visibility, media
  kind, size, duration - rather than only what was asked for. **The nulls are the reason the method
  exists:** a removed caption must come back as absent, and a column left alone by an "only write
  what changed" update is how a Moment keeps showing words its owner deleted. The row can never
  carry a path with no media or media with no path, because both are derived from one answer in one
  place.
- **The displaced file is deleted after the row is written** - D-63's ordering, for D-63's reason.
  The other order can leave a Moment whose photo has been deleted: broken, visible to its owner and
  unfixable. This order can leave a file nothing points at, which a sweep can find.
- **A replacement uploads first and adopts the local file afterwards, which is the opposite of
  capture and right for the opposite reason.** In capture the device is the only place the
  photograph exists, so the file is secured before the row is written. In a replacement the server
  has the bytes as soon as the request succeeds, so the local copy is a cache: if adopting it fails,
  the row has no local copy and the viewer offers to download it.
- **A row can outlive its file, and the viewer says so precisely.** Clearing the app's storage does
  it; so does restoring a backup. "Missing" would be wrong - the bytes are in the account - so the
  screen says this device no longer has the file and offers to fetch it.
- **The local checks before a replacement reuse `MomentDraftRules`.** A replacement really is a
  draft taken here and now: same coordinates, same text limit, same video limit. A second set of
  local checks would be a second place for those limits to be wrong. The file's size is measured
  **before** the upload rather than after, because the server's refusal arrives at the end of
  however long the upload took, on a connection the user is standing outdoors with.
- **A failure that is not an `ApiFailure` is caught too, and that is a correction.** The edit path
  originally caught only the failure shape the interceptors produce, so anything else propagated
  into the widget tree - a red error page over somebody's photograph. It now reports "this change
  did not happen, try again" for anything at all. Same lesson as D-68's allowance catch: **a narrow
  catch around something the user is looking at is a decision to crash on the unanticipated.**
- **The exact coordinates are never rendered as numbers**, and a test asserts their absence. A
  screenshot of this screen is a share, the coordinates are the most sensitive field on the row
  (A-01), and nothing a user does with six decimal places is worth that. The screen says where it
  happened is stored with the Moment and shown to nobody else at that precision.
- **Video playback is not built here.** The viewer states that playback arrives with the Moments
  feed (Phase 10) and shows the clip's length as the *server* measured it, which is the figure M-03
  was applied to. A half-built player would be a worse answer than a straight one.
- **`NoticeBanner` moved into the design system on its second use**, not its first. Two screens now
  explain the same kinds of rule, and a second copy of the banner is how two screens come to
  explain one rule in two shapes.

### D-70 - Metadata is destroyed on the way in, and the orientation is rescued from it first
- **Date:** 2026-12-13
- **Status:** implemented and tested. M-06 for both formats, on ingest, with a column where the
  orientation tag used to be
- **Stripping happens on arrival rather than on distribution, and that is the whole decision.**
  M-06 says "before public distribution", which reads as a transformation on the way out. Doing it
  that way keeps the original on disk for ever and puts the obligation on every reader: a cache, a
  CDN, a thumbnailer, a debug endpoint or a feature nobody has written yet can each serve the
  unstripped bytes by forgetting to ask. Stripping on ingest means **no stored byte in this product
  has ever had metadata in it**, so there is no code path that can leak it, including the ones that
  do not exist yet. What is given up is the owner's own EXIF, and it costs nothing here: the capture
  time, the coordinate, the accuracy and the duration are already columns, recorded from the request
  and from the container rather than from a file's headers, so the EXIF was never the product's
  source for any of them.
- **Nothing is re-encoded, and no image decoder runs over an uploaded file.** A JPEG is marker
  segments wrapped around one block of entropy-coded data, so removing the metadata is a copy that
  skips some ranges: no generation loss, no colour shift, and - the part that matters most - no
  decoder in the ingest path. Running one over attacker-controlled bytes to strip a tag would trade
  a privacy problem for a memory-safety one.
- **An MP4's metadata is overwritten in place rather than removed.** Its sample tables locate every
  frame by absolute offset from the start of the file, so deleting bytes anywhere before the media
  data produces a file of plausible length and correct structure that plays nothing. Each `udta`,
  `meta` and `uuid` box therefore keeps its exact size and position, is renamed `free` - the
  format's own word for ignorable padding - and is zeroed. The coordinate is gone from the disk
  rather than merely unreferenced, every offset stays true, and the cost is a few hundred bytes of
  padding. Rewriting the offset tables is what a real remuxer does; it is also far more machinery to
  get wrong, and getting it wrong corrupts a user's video irreversibly.
- **`mdat` is never descended into**, and the container whitelist is why. The four bytes `udta`
  occur inside compressed video by coincidence constantly, and a walker that treated media data as a
  box tree would eventually "neutralise" a run of frames - the one outcome worse than leaving
  metadata in place.
- **The orientation is read before the EXIF is destroyed, and kept as a column.** A phone camera
  does not rotate its pixels: it writes them in sensor order and records a tag saying which way up
  it was held. Dropping that tag without replacing it leaves **every portrait photograph in the
  product displayed on its side**, which is the kind of regression that makes a privacy measure look
  like a bug and get reverted. The column is strictly better than keeping the tag: the one piece of
  metadata the product needs travels as a typed value every surface can reason about, while the file
  keeps no APP1 segment at all - and "we strip everything except the bit we need" is a sentence that
  invites the next exception.
- **The numbers are EXIF's own 1-8**, so the column can be compared against any original tag without
  a mapping table that could be wrong in one direction, and the four mirrored values are carried
  faithfully rather than flattened: a mirror selfie shown unmirrored is wrong in a way its owner can
  see. On the device the wire contract uses names - `rotate90`, not `6` - because the client is
  being told what to do, not handed a number from a specification it has no other reason to know.
- **A video may not carry an orientation, and the domain refuses one.** A video's rotation lives in
  its track matrix inside `moov/trak/tkhd`, which is part of how it decodes rather than a metadata
  tag, so stripping never removes it and nothing needs to carry it. Storing one anyway would create
  two places a video's rotation could be stated, which is one more than can be kept in agreement.
- **A file that cannot be taken apart is refused, not stored.** This is the strict reading of M-06
  and it is deliberate: a file whose structure nobody could walk is a file nobody can promise to
  have cleaned, and storing it on the grounds that it is probably fine is how the guarantee becomes
  a hope. The refusal deletes the bytes like any other, and no ad is spent on it. One consequence is
  named rather than hidden: **a JPEG with a valid signature and an unparseable body was accepted
  before this and is refused now.**
- **The stored byte size is now the size after stripping**, which is what a client will actually
  download and what the disk actually holds - routinely tens of kilobytes smaller than what the
  device sent, and far more when the camera embedded a thumbnail.
- **`MomentMediaDraft.Orientation` deliberately has no default**, and that is a correction rather
  than a preference. It had one briefly, and in that time the service dropped the value: the call
  site simply did not pass it, compiled cleanly, and stored every photograph as "no rotation". A
  sideways photograph is not an error anything can detect at runtime, so compile time is the only
  place it is catchable.
- **The device migration's lower bound is not decoration.** Drift's `createTable` builds a table from
  the class as it stands today, so a device upgrading from schema 1 or 2 is handed the new column by
  the schema-3 step, and the schema-4 step then tried to add it a second time - a duplicate-column
  error that failed the whole upgrade. The schema-4 path alone passed; every older path broke. The
  migration tests for the older paths are what caught it, which is the argument for having them.
- **Two things are owed and are not forgotten.** Assets written before this existed still have their
  EXIF inside the file - the migration's default of 1 states that rather than implying it - and need
  a one-off pass that strips them and writes the orientation it finds; it is not in the migration
  because a migration should not rewrite megabytes of media inside a transaction. And a **video's
  own rotation is not handled anywhere**: it survives stripping by design, and nothing yet plays a
  video back (Phase 10).

### D-71 - The two maintenance passes, and the age test that makes one of them safe
- **Date:** 2026-12-13
- **Status:** implemented and tested. I-37 closed; the orphan sweep owed since part 4 is built
- **Two passes, one class, because they are the same question asked in both directions.** A row
  with no clean file and a file with no row are the two ways the disk and the database can
  disagree. A pass that knew about only one of them would keep finding evidence of the other and
  have nowhere to put it.
- **A background service rather than a migration, an endpoint or a script.** A migration must not
  read and rewrite megabytes of media inside a transaction. An endpoint would be a way for a
  request to start unbounded work, and would need an authorisation story for an operation no user
  performs. A script is a thing somebody has to remember to run - and the orphan sweep is not a
  one-off, because a process can die between writing a file and committing its row on any day.
- **`MetadataStrippedAt` exists because no other column can answer "has this file ever been
  cleaned?"** A photograph that genuinely needs no rotation and a row that predates stripping both
  read as orientation `Normal`. Without somewhere to record the difference, "every stored file has
  had its metadata destroyed" is a sentence nobody can check, and the backfill could neither resume
  after a failure nor ever be declared finished. Null means the file predates stripping, which is
  exactly the set the pass has to find.
- **It is set by the row rather than reported by the store, and that is deliberate.** A store
  asserting "I stripped this" is a claim, not a measurement, and a field for a self-assertion is
  ceremony. What is actually being recorded is which side of D-70 a row was written on, and the row
  knows that without being told.
- **A strip never writes an orientation of `Normal` back, and this is the subtlest rule in the
  part.** A file with no metadata left states nothing, and nothing must not overwrite something
  known. The case is real: a file stored after D-70 was already stripped at ingest, so a pass over
  it finds nothing - and writing that would turn a photograph correctly recorded as `Rotate90`
  upright and show it on its side. Because the column's default is `Normal`, writing `Normal` can
  only ever be a no-op or a destruction, so it is simply never done.
- **`UpdatedAt` deliberately does not move when a pass strips a file.** That column means "the user
  replaced the file" and is what a client compares against to decide whether what it holds is
  stale. A maintenance pass is not an edit, and marking every Moment in the product as freshly
  updated on the day the pass ran would be a lie told to every surface that reads it.
- **The age test is the only thing standing between the sweep and somebody's photograph.** A file
  is written before the row that points at it is committed - deliberately, because the reverse is a
  row promising bytes nobody wrote (D-63) - so during every upload there is a window in which a
  live file has no row. An hour by default, which is orders of magnitude longer than that window.
  The cost of being generous is that an orphan survives an hour longer than it had to; the cost of
  being tight is deleting a photograph somebody is mid-upload. Those are not comparable, so the
  figure is not a compromise between them. The options floor is five minutes, because a grace
  period a test could set to zero is one a deployment could set to zero.
- **An empty set of known keys aborts the sweep.** "No row points at any file" reads two ways from
  inside the sweep: a product with no media, or a database that answered wrongly. One of those
  readings ends with every photograph in the product deleted, so neither is acted on. The walk
  continues only so the log can say how many files were spared.
- **Every deletion is logged individually, by key, size and write time.** A sweep that deletes
  somebody's bytes and reports only a count leaves nothing to investigate if it was ever wrong.
- **The stripping pass pages forward with a cursor, and this was a defect found by a test rather
  than by thinking.** It was first written to ask repeatedly for "the oldest outstanding rows" and
  to stop when a batch made no progress. But a row whose file cannot be stripped stays unstamped,
  so it stays outstanding, so it stays oldest - and a full batch of such rows hides everything
  behind it for ever. The integration suite demonstrated it immediately: its test database holds
  asset rows from every previous run, whose files are long gone, and fifty of them stalled the pass
  before it reached the row the test had planted. In production the same shape arrives after a
  restore or a lost volume. Keyset pagination on `(StoredAt, Id)` fixes it, and the "no progress"
  guard then becomes unnecessary, because the pass always moves forward. **The simpler design was
  also the correct one, and only the test knew.**
- **Keyset rather than `Skip`**, because the set being paged shrinks as the pass works: a stamped
  row leaves the filter, so every success would shift an offset-based page and skip whatever moved
  into the gap.
- **A file that cannot be cleaned is never stamped**, and is logged as an error naming the asset.
  Stamping it to stop the log repeating would record that a file had been cleaned when it still
  carries whatever the camera wrote. The cost is that such a row is retried once per pass for ever,
  which is the correct cost: it is a real outstanding exposure and the log is where a human sees it.
- **The storage's own failures are caught per asset, not just the parser's.** One locked file
  throwing out of the loop would abandon the whole backlog behind it, which is the opposite of what
  a pass over files nobody can clean is for.
- **A stray `.clean` file needs no rule of its own.** It is what a photograph is rewritten under
  before being moved over the original, and its name is not a storage key, so no row can point at
  it and the ordinary orphan rule removes it. The strip also clears a leftover one before retrying,
  because `FileMode.CreateNew` would otherwise fail on that one file for ever and the sweep that
  would remove it runs afterwards, not before.
- **`IMediaMaintenance` is a second interface rather than three more methods on `IMediaStore`.**
  The request path needs write, read and delete; reconciliation needs walking and rewriting, and an
  implementation can serve every request in the product without either. Putting enumeration on the
  request-path seam would oblige the object store still open for release (I-11) to implement a
  listing no request ever calls.
- **`IMediaMaintenanceStore` is separate from `IMomentStore` for a sharper reason.** Every method on
  that one takes a user, which is not an accident of its design - it is how ownership scoping is
  enforced, because a query that cannot be written without a user cannot accidentally be written
  without one. The maintenance pass is the one legitimate caller that spans every account, and it
  says so by needing a different interface rather than by passing a user it does not have. It also
  reads no Moment, caption, coordinate or user: a pass that joined to Moments would be holding
  somebody's location data to decide whether a file had been cleaned.
- **The suite turns the schedule off, so one test turns it back on.** Every other test drives the
  passes by hand, which left the background service's own loop never executed - an inverted
  `Enabled` check or a first tick that threw would have shipped looking tested. One host starts with
  the schedule live and no startup delay, plants a backdated orphan, and waits for it to disappear.

### D-72 - The public point belongs to the place, because a point per Moment averages away

**Status: decided and implemented, 2026-12-13 (Phase 8, part 1). Corrects A-02 as written.**

A-02 specifies the published coordinate as a deterministic offset derived from
`HMAC(serverSecret, momentId)`, placing it within about a kilometre of the truth, computed at
publish time and stored immutably. Everything in that sentence is kept except the key.

**Keyed on the Moment, the scheme leaks the place it is protecting.** Each Moment at one place gets
its own independent offset around the same true point, and the mean of n independent offsets
converges on that point with the error falling as the radius over the square root of n. Twenty
public Moments captured at home locate it to about 220 m; a hundred to about 100 m. That is a home
address, arrived at with arithmetic a spreadsheet can do.

The attack needs no privileged access and no cleverness, because publishing those points *is*
Globe's purpose - and worse, **Globe's clustering performs the averaging on the observer's behalf**.
A cluster of a user's Moments at one place renders at its centroid, which is the mean this
paragraph is about. R-04 already named "cluster centroids at high zoom" as a leakage surface
without anyone connecting it to the coordinate scheme that would feed it.

**Keyed on the location anchor, there is nothing to average.** Every Moment at one place publishes
the identical point, so the thousandth read tells an observer exactly what the first did: somewhere
within a kilometre of here. The product already had the right object - the anchor is its own notion
of a place (D-49) and commonly carries several Moments - so this is a smaller change than it sounds,
and it is also why the column lives on `MomentLocations` rather than in the `MomentPublicLocation`
table A-02 names.

**What was considered and rejected.** Snapping to a published grid would also defeat averaging, and
would hand an observer the cell boundaries, so the true point is somewhere in a *known* box rather
than somewhere in an unknown disc. Re-randomising per request is strictly worse than per Moment and
was already rejected by A-02 for this same reason, one step short of the conclusion.

**What this does not fix, stated rather than discovered later:**

- If the server secret leaks, every published point reverses to its true one. That is what makes it
  a secret rather than a parameter, and it is why the publish date is stored: it is the only record
  of which key a given point came from, and therefore the only basis for a future rotation.
- Anchors belong to a user, so two people capturing at one place publish two different points. That
  keeps the public surface from cross-linking them, at the cost of one real place appearing twice
  on the map. The privacy reading wins.
- A place visited once still publishes a point within a kilometre of it. That is the protection the
  approved rules ask for; sensitive-location handling beyond it remains I-09 and S-06.

**Two engineering figures, not product ones** (as with the media ceilings, I-35): the radius is
1,000 m, read literally from "approximately one kilometre", and the stored precision is three
decimal places. Six places - what A-03 names for the public tier - would state a precision of about
0.11 m for a value that is a kilometre out. The column is `decimal(6,3)` so that the database
itself cannot hold a fourth place, which means an exact coordinate written there by some future
mapping is rounded away rather than published.

### D-73 - The public-location key: base64, checked at start-up, and never un-published

**Status: decided and implemented, 2026-12-13 (Phase 8, part 2). Closes I-38.**

D-72 settled what the published point is derived from. This settles where the key comes from and
when a place acquires a point. Three decisions, each a departure from the obvious thing.

**The key is base64, where the signing key is a plain string.** The JWT key's precedent
(`Jwt:SigningKey`, a `[Required]` `[MinLength(32)]` string from user-secrets) is otherwise followed
exactly, and the one change is deliberate: a free-text setting invites a passphrase, and a
memorable passphrase carries perhaps forty bits of entropy however long it runs. Forty bits is
searchable, and this is the one key in the product where a successful search yields real people's
homes. Requiring base64 makes thirty-two random bytes the obvious thing to supply because it is the
only convenient thing to supply - `openssl rand -base64 32`.

The length rule is written on the *decoded* bytes, not on the string. A `MinLength(32)` on the
setting counts base64 characters, which is a different number, and the case it waves through is
exactly the one worth catching: forty characters of base64 is twenty-eight bytes of key. There is a
test for that case alone.

**Both failures land at start-up, never at a publish.** `ValidateDataAnnotations` says the setting
is present, a validator says it is a key, and both run under `ValidateOnStart`. The alternative is a
host that starts cheerfully and discovers the problem when a user makes something public - where the
honest outcomes are "done" and "refused", and the one on offer would be a stored row that looks
published with nowhere to be drawn. A refusal never echoes the value it refused: a misconfigured
secret is still a secret, and a start-up failure lands in whatever collects logs (S-07). Neither
does the options object itself, which renders `Secret = <redacted>` - because options objects reach
logs by accident, through a captured scope or a diagnostics page or an exception interpolating the
thing it failed on.

**Nothing ever un-publishes a point, and this is the subtle one.** A place acquires its point when
something there first becomes public - at capture, or when a private Moment is opened up later,
which is the commoner route. It would seem tidy for the last public Moment going private to clear
the point again. It is the opposite of tidy: the next publish would then compute a *second* offset
around the same place, and two samples of a disc narrow the truth to where the two discs overlap.
Forgetting the point is the one operation that reintroduces precisely the averaging D-72 exists to
prevent.

So the columns mean **"this place has published at least once, ever"**, which is weaker than it
looks and is the only meaning that is safe. Two consequences follow and are written down because
they are easy to get wrong later: Globe's query must be driven by public *Moments* and join to these
columns only for the coordinate - a query starting from these columns would publish places whose
Moments have all since been made private - and a place whose Moments are all private still carries
an approximated point, which is not a leak, because an approximated point with nothing attached to
it identifies nothing.

**Rotation is not a migration.** Every point already published came from the key in force at the
time and keeps its value; rotating changes only what the next place to publish gets. Moving stored
points would be worse than leaving them: tiles, clusters and caches would disagree, and the
before-and-after pair for one place would narrow the truth to where two discs overlap - the same
arithmetic as above, arrived at from the other direction.

### D-74 - Globe filters on the published coordinate, and refuses the world

**Status: decided and implemented, 2026-12-13 (Phase 8, part 3).**

The first query in this product that is not scoped to the caller. Four decisions.

**The bounding box is tested against the published coordinate, not the real one.** This is the
whole of it. A box test against the true coordinate answers "is this Moment's real location inside
this rectangle?" - and a client chooses the rectangle, so it can halve the box and ask again, and
arrive at a home address in about forty requests. Every response would stay perfectly approximated
the entire time; the *filter* would be the leak, not the payload. So the point the query filters on
and the point it returns are the same point, and `MomentLocation.Latitude` is not read anywhere on
this path.

That property cannot be checked by reading the code, because the wrong version looks right. It is
pinned by two integration tests that draw a box tight enough to contain one coordinate and not the
other - one asserting the Moment is absent from a box around its capture, one asserting it is
present in a box around its published point. Swapping the comparisons to the real columns fails
exactly those two and nothing else, which was verified by doing it.

**A box wider than ten degrees on either axis is refused rather than truncated.** Partly cost - an
unbounded box is "send me every public Moment on Earth" - but mainly honesty. Without clustering, a
wide box must return some capped subset, and a map drawing forty Moments where there are forty
thousand is a map that lies about how busy a place is. A refusal tells the client to zoom in; a
truncated answer tells it nothing and looks correct. Ten degrees is an engineering figure, like the
media ceilings (I-35).

**Within an allowed box, a view that was cut off says so.** The store is asked for one row more
than the cap so that "exactly a full page" and "more than a page" are different answers without a
second query, and the response carries `truncated`. Same reasoning as above at a smaller scale: a
cut-off view is indistinguishable from a quiet area unless it is labelled.

**The two axes are treated differently.** A box whose north edge is below its south edge is not a
rectangle in any projection, so it is refused. A box whose west edge is east of its east edge is an
ordinary box crossing the antimeridian - a map centred on Fiji has exactly that - and is honoured,
with the longitude test inverted and the width measured the way the box runs. Refused rather than
swapped, following the journey history's rule that answering a different question than the one asked
is worse than answering nothing.

**What the public contract does not carry, each absence load-bearing:** no exact coordinate (there
is no field, so a future mapping cannot fill one in by accident); no accuracy and no mocked flag,
because an accuracy of 4 m beside an approximated point says the underlying reading was precise,
which is information about the truth smuggled in next to the value meant to hide it; no author,
because there is no public profile yet and the safest author field is none, which also stops this
surface linking a person's places together; and no way to fetch the media, because the file is safe
to serve - its metadata was destroyed on ingest (D-70) - but a public media surface needs the
moderation policy behind it (I-14). A Globe without photographs is a weaker product; a Globe that
serves photographs nobody can report is a worse one.

**Indexes, now that a query exists to shape them** (A-04). `IX_MomentLocations_PublicLatitude_PublicLongitude`
filtered to published places, and `IX_Moments_Visibility_CapturedAt` filtered to public Moments. Both
filters matter more than the indexes: most Moments are private and most places have never published,
so unfiltered indexes would be mostly rows this surface can never return, paid for on every write.
Still no `geography` column - a rectangle over two decimal columns is a range seek, and geography
earns its place when the query stops being a rectangle.

---

### D-75 - Globe clusters on a world lattice, and the averaging is safe only because of D-72

**Status: decided and implemented, 2026-12-14 (Phase 8, part 4).**

The query that makes a whole-world view possible. It is also the query D-72 was written about, and
that is the first thing to settle.

**Clustering averages published points, which is the operation that would have leaked - and here it
adds no sample.** A cluster renders at the mean of the points inside it, and the mean of repeated
samples of one truth converges on that truth. Under A-02 as originally written, with a point per
Moment, every cell holding several Moments at one place would have handed an observer a better
estimate of that place than any single response contained, and would have recomputed it at every
zoom. Keyed on the place (D-72), the points in a cell belong to distinct places and each was
computed once and frozen, so there is nothing for a mean to converge on. Stated at its strongest:
**every average this grid computes is one an observer could already compute from the point query's
own responses**, because the points it averages are exactly the points that query returns.
Clustering grants no capability that the surface did not already grant.

The residual, written down because it is the part that is not zero: an anchor belongs to one user
(D-49), so two people whose homes are the same house publish two independent points about one truth,
and the mean of two is 1/root-2 of the error of one. That is about 700 m rather than 1 km, it
requires knowing that the two anchors are the same house, and it is available from the point query
without any clustering at all. A popular venue converges further as more people publish there, which
is the one case where converging is harmless, because a venue is not private.

It follows that `GlobeGrid` is the file that would become the leak if the public point ever went
back to being per-Moment. The argument is written there as well as here, because that is the join
R-04 and A-02 failed to make the first time.

**A lattice fixed to the world, not distance-based clustering and not a lattice fixed to the
request.** Supercluster-style agglomeration depends on the order points arrive and on which points
are in the set, so panning a map by a pixel reshuffles the clusters and two people looking at one
city see different ones. A lattice anchored at the south-west corner of the world gives one answer
per cell per zoom, for everybody, forever. Anchoring it to the box instead - to make cells square on
screen at the box's own latitude, say - would be a different lattice on every pan, which is the same
defect wearing a grid's clothes.

**Cells are square in degrees, which is not square on a Mercator screen.** A cell appears about 1.7
times taller than wide in London and worse further north. The exact Mercator lattice was declined
because it needs a logarithm and a tangent per row inside a `GROUP BY`, and because a client cannot
reproduce the cell edges from the response without repeating that arithmetic in the same precision.
A degree lattice has edges two multiplications away, each cluster carries its cell's bounds, and a
client that wants square markers draws them square at the centroid.

**The zoom range is derived, not chosen.** A cell at the finest zoom is still wider than the step
between two published coordinates; one zoom finer is not. Below that point every cell holds at most
one distinct published value, so the count is "how many Moments at this one place" and the centroid
is that place's point - which the point query already returns, with the Moments attached.
`GlobeGrid.MaxZoom` is computed from `PublicCoordinate.DecimalPlaces` rather than written down, so
publishing to four places one day would move it without anybody remembering that the two were
related. It is 17 today, where a cell is about 152 m.

**The cluster query brakes on the question; the point query brakes on the answer.** "How many public
Moments are in this box?" is only answerable by looking, so that query returns a capped page and
admits it was cut. "How many cells does this box touch at this zoom?" is arithmetic on the request,
so a request covering more than 1,024 cells is refused before the database is touched and everything
else is answered in full. **There is therefore no `truncated` flag on a cluster response, and its
absence is a promise**: every cell with anything in it is returned, and a client never has to wonder
whether the counts it is drawing are all of them. Returning the thousand largest clusters instead
would understate every sparse corner of the view, which is the same lie as a truncated list.

1,024 is about twice what a correct client asks for - clusters 64 px apart over a 1080 by 1920 screen
want roughly 500 cells - so a request for tens of thousands is a client asking for a lattice finer
than its own screen, which is a bug or an abuse rather than a view. The world is available up to
zoom 4, a 32 by 16 lattice, which is about what a globe view draws.

**The two limits overlap by construction, and it is asserted.** Every box the point query accepts
can be clustered at some zoom, every box it refuses can be clustered at some zoom, and the widest box
it accepts still clusters down to zoom 9 - cells of a few tens of kilometres, a useful map rather
than a formality. If the two rules had left a gap, a client would have found a zoom at which the map
simply stopped.

**What a cluster carries, and what it does not.** The centroid, the count of Moments, and the cell -
indices for a key that survives a pan, bounds for the rectangle to ask about next. No author and no
count of places: a place is one person's notion of one of their own haunts, so counting places would
begin to describe who is in a cell rather than what is. The centroid is no more precise than the
points it averages and is not a location - a cluster of two places renders where neither of them is,
which is what a cluster marker means on any map.

**The span limit moved out of `GlobeBounds.Create` and into the query that has it.** It was never a
property of a rectangle; it was a property of the one query that had to answer without clustering.
Two things now ask about boxes, and a cell's own bounds are a rectangle too - 180 degrees wide at the
coarsest zoom, which a span-checking constructor would have refused to describe.

**EF Core, including for the aggregate.** A-04 named clustering as the likely place hand-written SQL
would start; it was not. The generated `GROUP BY FLOOR(...)` over the filtered index is the plan
hand-written SQL would have asked for, and a string would have moved the lattice's arithmetic out of
C# - where `GlobeGrid` defines it once and the domain tests check it - into a place where the two
definitions could drift apart silently. SQL will earn its place at a stored aggregate that avoids
scanning the box at all, which is a different change.

---

### D-76 - Globe asks the cheap question first, and draws no coordinate as a point

**Context.** Part 4 left the client with two endpoints and no guidance about which to call. The
obvious rule is a zoom threshold - counts when zoomed out, Moments when zoomed in - and the obvious
rendering is a marker per Moment. Both are wrong, for different reasons, and the second is wrong in a
way that undoes the whole of D-72.

**The query is chosen by the answer to a cheaper question, not by the zoom.** The cluster query is
asked first, always; the Moment query is asked only when the counts say the answer will be complete
*and* the box is inside the point query's span limit. A zoom threshold fails on density: a city block
at street zoom can hold four hundred public Moments and a county at the same zoom can hold none, so
the threshold asks for Moments in the first case and is given a hundred of them with `truncated:
true`. **Globe never draws a partial map**, so that flag has to be handled regardless - and handling
it means falling back to counts after a wasted round trip. Asking the cheap question first is the
same fallback, arrived at before the waste rather than after it. The flag is still honoured, as a net
under the client's own copy of the server's cap.

**Approximation is drawn as area, not as a point.** A place is a circle of 1,080 m - the 1 km offset
disc plus the slack three decimal places add - with a small marker at its centre, measured in metres
on the ground rather than pixels on the screen. In pixels the circle would shrink as the user zoomed
in, which is backwards: the uncertainty is a kilometre at every zoom, and it has to become visible
precisely when the user has zoomed in far enough to mistake a marker for an address. The idiom is
borrowed deliberately from GPS accuracy, which users already read as "somewhere in here".

**A cluster gets a banded bubble and no circle.** A radius proportional to the count would claim a
precision nobody can read by eye and would make a popular city a disc covering the screen; four bands
and a magnitude label past a thousand say what a count can honestly say. No circle at all, because a
centroid is the mean of several points each already a kilometre wide, and there is no radius that
would mean anything. Tapping one moves the camera to that cell's own bounds - the only movement a
count justifies.

**Moments are grouped into places before anything is drawn.** D-72 guarantees every Moment at a place
shares one published coordinate, so forty Moments drawn individually are forty identical circles
stacked exactly on top of each other: a map that looks like one Moment and cannot be tapped apart.
The surface therefore counts Moments and places separately and says both, because a user told only
"forty Moments" would go looking for the other thirty-nine.

**Riverpod's automatic retry is switched off for the view provider.** The default retries a failed
provider on an exponential curve. On a public, unauthenticated, read-everyone's-data endpoint that
means every device looking at a failed Globe retrying in step - the herd a rate limit exists to stop -
and panning the map refetches anyway, so the screen already has a retry the user can see and control.
Passing `retry: null` does not switch it off; null means "unspecified" and falls through to the
container's default. A callback returning no delay does.

**The lattice is now defined twice and was checked against itself.** `GlobeLattice` (Dart) and
`GlobeGrid` (C#) compute the same cell indices and counts, and a drift between them shows up as an
empty map with no explanation. 404 camera rectangles were emitted from the client's rule and fed to
the server's grid: every cell count matched exactly, every rectangle was accepted, and none exceeded
the 1,024-cell cap. Breaking the Dart cell size on purpose failed the check. Both throwaway tests
were deleted afterwards - the result is a proof about today's arithmetic, not a suite fixture. If the
server's lattice ever changes, this is the check to run again.

**Consequences.** One extra request in the sparse case. A client that cannot be made to ask a
question the server will refuse. No state in which some of the Moments in an area are shown as though
they were all of them. And no pixel on this surface that asserts a position.

See also [D-72](#d-72---the-public-point-belongs-to-the-place-because-a-point-per-moment-averages-away),
[D-74](#d-74---globe-filters-on-the-published-coordinate-and-refuses-the-world),
[D-75](#d-75---globe-clusters-on-a-world-lattice-and-the-averaging-is-safe-only-because-of-d-72).

---

### D-77 - Your own map draws the truth, and is written as the inverse of Globe

**Context.** Phase 7 (Moment Map) is folded into Phase 8 (A-06) because both maps sit on the same
spatial machinery. Having built the public one first, the temptation on the private one is to reuse
its widget: the same place markers, the same circle, the same grouping, one `isPublic` flag deciding
whether to approximate. That would be the wrong reuse, and the right one is harder to see.

**The user's own Moments are drawn exactly.** At the fix the phone recorded, with the accuracy that
fix reported, with a pin - a pin asserts a position, and here the position is asserted. Approximating
a user's own captures to the user would be a privacy measure protecting somebody from themselves, and
it would break the only question the map exists to answer: *where was I?*

**So the two maps agree on nothing that touches a coordinate**, and each disagreement has the same
cause:

| | Globe | Your Moment |
|---|---|---|
| the point | published, ~1 km off, frozen | the GPS fix |
| the circle | constant 1,080 m - manufactured uncertainty | the fix's accuracy - measured uncertainty |
| the marker | never a pin | a pin |
| offline | nothing to draw | the Moments are local; only the backdrop is missing |
| camera movement | a request | nothing |

They share the tile source, the failure tracker, the attribution badge and the offline panel - the
chrome, which has no opinion about coordinates. The shared part will keep growing, so the contrast is
held by a test group named after it, including one that asserts the drawn radii are the fixes' own
accuracies *and* that neither equals `PublicPlace.publishedErrorMeters`.

**The device groups captures into places by replaying D-49.** Oldest capture first, seeding a place
from each capture not already within `MomentLimits.sameLocationRadiusMeters` of one - the server's own
algorithm, because the server's anchor is created by the first capture and never moves. Grouping at
all is necessary rather than cosmetic: the free tier is two media per place and the ceiling five, so
Moments cluster at a handful of coordinates by design and drawing them individually makes a café into
five overlapping markers that cannot be tapped apart. A capture inside two radii joins the nearer.

**This is a second implementation of a server rule, which this project otherwise refuses.** It is
unavoidable here - the phone must draw its map on a train - and the mitigations are stated rather than
assumed: the rule is one constant both sides read, the boundary is tested on both sides, the file says
twice that it is for drawing only, and every allowance decision still goes to `GET /moments/allowance`.
The known divergences are written down: the server matches through grid cells first, so a capture near
a cell boundary can group differently; and the device sees only its own rows, so a place filled from
another phone looks empty.

**The map loads every row with no limit.** A list may stop at fifty because a list is scrolled and the
user can see there is more; a map has no scroll bar, so a limit leaves places off with nothing to
indicate it. The scaling answer, when it is needed, is a bounds query against the camera - Globe's
shape - not a limit.

**What the owner still cannot see, and should.** A public place's sheet says Globe shows an
approximated point up to a kilometre away, and cannot say where, because the point is
`HMAC(serverSecret, locationId)` and the key is deliberately not on the device (D-73). The owner is
entitled to that figure: it is derived from their own coordinate and shown to strangers. Reporting it
on the owner's own `MomentResponse` and drawing both circles at once is the next thing this map wants,
and it would teach A-02 better than any settings screen.

**Consequences.** Two maps that cannot be collapsed into one without a test failing. A map that works
with no connection, because its data never left the phone. And a map whose pins say whether a Moment
reached the server, because M-08's rule holds on every surface, not only in the list.

See also [D-49](#d-49---one-location-is-a-100-m-anchor-and-the-free-allowance-is-spent-once-per-place),
[D-72](#d-72---the-public-point-belongs-to-the-place-because-a-point-per-moment-averages-away),
[D-76](#d-76---globe-asks-the-cheap-question-first-and-draws-no-coordinate-as-a-point).

---

### D-78 - The owner is told what Globe published about them, and the map draws both circles

**Context.** I-39, raised at the end of part 6. `MomentResponse` carried exact coordinates and
nothing about the approximation published from them, so the only person who could not see a
published point was the person it described. The point is `HMAC(serverSecret, locationId)` and the
key is deliberately off the device (D-73), so the client cannot derive it; only the server can say.

**The response carries the approximation alongside the exact coordinate.** `publicPoint` on the
owner's own Moment: latitude, longitude, radius and the time the *place* published. Everywhere else
in this product that pairing would be the breach A-01 exists to prevent. Here the recipient is the
person both numbers describe, and the pair answers a question only they can ask. **A user who cannot
see what was published cannot judge whether to publish again** - that is the whole argument.

**It is reported whenever the place has one, not when the Moment is public.** A place publishes the
first time anything at it becomes public and never un-publishes (D-73), so a Moment made private
again still has a point standing behind it. Gating the field on current visibility would hide exactly
the case an owner would most want to know about. The surface says it in those words: *nothing here is
public now, but this place was published once and Globe still shows it.*

**The radius is the server's figure, not the client's.** The device draws a circle from it, and two
copies of 1,080 would be a number waiting to disagree with itself. The client keeps a fallback for an
older row or a newer server, and an integration test asserts the server reports exactly
`PublicLocationProjector.MaxPublishedErrorMeters`.

**The map draws both circles and a line between them.** The small one is the fix's own accuracy; the
large one is the published error, centred up to a kilometre away. At street zoom they do not overlap
at all, which is the point: a user can see that the approximation is an approximation rather than a
rounding, and no settings screen explains A-02 as well as the picture does. The line exists because
two places within a kilometre of each other make the pairing unguessable otherwise, and a kilometre
is the scale this feature works at. The camera opens on both, or half the explanation is off-screen.

**The offset the sheet quotes is the real one for that place.** Not "up to a kilometre", which is
what a stranger can be told - the actual distance, which is the figure only an owner can ever have.

**The published point is the one field never written as null.** `applyServerState` sets every column
from the server's answer *including* its nulls, because a caption or a file the owner deleted must
come back as absent (Phase 5, and load-bearing). A published point cannot be deleted, so "the server
did not mention one" means the place has never published; writing null would be the app forgetting a
disclosure that still stands. Both write-back paths use `Value.absent()`.

**Schema 5 is additive, nullable and has no backfill**, bounded below at schema 3 for the reason
schema 4 discovered: `createTable` hands a device arriving from an older schema every column at once,
so an unbounded `addColumn` fails the whole upgrade. Removing the bound fails five migration tests.
There is no backfill because the point is the server's to compute - a public Moment from before this
build simply draws no published circle until something about it is next confirmed, which is the honest
rendering of "this device has not been told".

**`core/privacy/published_coordinate.dart`.** Globe reads the published error to draw other people's
places; Your Moment now reads it to draw what Globe published about the user's own. Two features, so
it moves to `core/` under the rule part 5 wrote down, and `PublicPlace.publishedErrorMeters` becomes
an alias.

**Consequences.** The approximation is now checkable rather than merely asserted: an owner can see
that every Moment at their place shares one point (D-72) and that the point never moves (D-73),
instead of being asked to believe both. And there is one more surface that would have to be got wrong
for an exact coordinate to escape - which is why the two tests guarding it are shaped differently from
each other, one asking whether the point looks like an approximation and one asking whether it is the
same one Globe serves.

See also [D-72](#d-72---the-public-point-belongs-to-the-place-because-a-point-per-moment-averages-away),
[D-73](#d-73---the-public-location-key-base64-checked-at-start-up-and-never-un-published),
[D-77](#d-77---your-own-map-draws-the-truth-and-is-written-as-the-inverse-of-globe).

### D-79 - Globe's filters, and why a filter is safe where a box is not

**Context.** G-01 names filters alongside clustering and there were none, on either endpoint, since
part 3. The question that had to be answered before writing any was whether a filter is a new leakage
surface, because the box filter already is one and is written the way it is to contain it.

**A filter narrows a set; a box narrows a coordinate.** That sentence is the whole decision. A
rectangle is a question *about a position*: a client free to choose the box and have it tested
against the real coordinate halves it forty times and arrives at a home address, which is why
`GlobeBounds` tests against the published point and nothing else (D-74). Capture time and media kind
are not positions. No sequence of answers about them converges on one, however the windows are
chosen, so there is no analogous attack to contain.

**A single place's published point does become readable at any zoom, and that is a disclosure rather
than a leak.** Narrow a window until one Moment survives in a cell and the centroid is exactly one
place's published point - including at zooms where the point query refuses the box outright. The
point is public by construction: it is what `GET /globe/moments` returns for that place, every time.
The protection was never that the point is hard to obtain; it is the kilometre of offset, and no
question asked through a filter changes the offset.

**It is only safe because the offset is keyed on the place (D-72).** Under A-02 as originally
written - an independent offset per Moment - filters would have been the attack rather than a
feature. A window that isolates one Moment at a time at one place yields a fresh independent sample
of the same truth on each request, and the cluster query computes the running mean on the observer's
behalf, converging on the capture as the radius over the root of n. D-72 corrected the keying before
any filter existed; this is the first thing that would have exploited it had it not been corrected,
which is recorded here because the join between the two is the kind nobody makes twice.

**One predicate, applied to both queries, in the store.** Globe's client asks for counts first and
asks for Moments only when the count says the answer will be complete. A filter honoured by one query
and not the other breaks that protocol at its hinge: the client decides from an unfiltered count and
then draws a filtered list. So `GlobeStore.PublicMomentsIn` takes the filter and both queries are
built from it, and the controller maps the query string once for both endpoints. Structural rather
than a matching pair of implementations - introducing the divergence on purpose fails two tests.

**A filter never relaxes either brake.** The span limit and the cell cap are applied before the
filter is looked at, so "the box is too wide, but I only want the last hour of it" is refused exactly
as the unfiltered request is. A refusal here is about the shape of the question and never about what
the answer would have been; a limit that gave way to a narrow enough filter would make the refusal a
function of the data, and probing for the filter that is accepted would be a way of measuring how
busy a box is from an endpoint whose answers are supposed to be all it tells anybody.

**Both window edges are inclusive, as the box is on all four sides.** A Moment on a boundary is shown
in both adjacent windows at worst and is never dropped. Half-open windows tile exactly and lose a
Moment whenever a client computes a boundary a tick out, and a Moment missing from a map is invisible
in a way a Moment shown twice is not.

**A window given the wrong way round is refused, and the journey list is not the precedent.** That
one answers the same mistake with an empty list. The difference is what an empty answer claims: a user
looking at their own journeys and seeing none knows what they have, while an empty Globe says nothing
has been shared publicly in this part of the world, which is a claim about everybody else. This
surface already carries a truncation flag because a misleading emptiness is its characteristic
failure.

**No migration.** `IX_Moments_Visibility_CapturedAt`, added for the Moment query's ordering, leads on
visibility and then capture time, which is a seek for exactly this range; the media filter reaches the
asset table through its unique index on the Moment. The stored aggregate Globe will eventually need is
still the unfiltered whole-world count, and is a different change.

**On the device: named windows, resolved once per fetch.** The user picks "the past week", not a pair
of dates - a discovery map is browsed rather than searched, and a calendar is the right control for
the user's own history, where they are looking for a day they remember. A named window is relative, so
`GlobeFilter.resolve` fixes it to an instant **once per fetch**, at the top of the view provider.
Resolved inside each call, the Moment request's floor would be a round trip later than the count
request's and a Moment captured in between would fall through the gap; resolved when the chip was
tapped, a map left open for an hour would be asking about the wrong hour.

**The filter outlives the screen because the chips always show it.** Part 6 made the Moment/Path view
choice widget state, on the argument that state outliving its screen surprises a user who returns. The
rule behind that argument is not "state must not outlive the screen" but *state the user cannot see
must not*, and the bar names both halves on every frame, including when neither is filtering anything.

**An empty filtered view is not allowed to claim the world is empty.** "No public Moments here" is a
claim about everybody else's behaviour and it is false the instant anything is being filtered out. The
strip says that nothing here *matches*, names what was asked for, and points at the filter rather than
the zoom - the same discipline as the truncation flag, applied to the other way this map could lie
about a quiet area. A view that found something says its figures are filtered, so a count that is
quoted carries the condition it was counted under.

**Consequences.** The two endpoints now have a second thing they must agree about, which is the cost;
the benefit is that the agreement is structural at both ends - one predicate on the server, one
resolved filter on the device. Nothing about the published coordinate changed, and the privacy
property is pinned by a test that narrows a window to one Moment over a twelve-degree box and asserts
the centroid is the approximation rather than the capture.

See also [D-72](#d-72---the-public-point-belongs-to-the-place-because-a-point-per-moment-averages-away),
[D-74](#d-74---globe-filters-on-the-published-coordinate-and-refuses-the-world),
[D-75](#d-75---globe-clusters-on-a-world-lattice-and-the-averaging-is-safe-only-because-of-d-72),
[D-76](#d-76---globe-asks-the-cheap-question-first-and-draws-no-coordinate-as-a-point).

---

### D-80 - The device asks what the server knows, and never deletes because the server was quiet

**Context.** Part 7 gave a Moment's owner the point Globe published about their place, and named the
gap it left in the same breath: the device is only ever *told* a published point, on an upload's
confirmation or an edit's answer, and cannot derive one because the key is deliberately not on the
phone (D-73). Two kinds of Moment therefore had no point and no way to get one - a Moment captured
before that field existed, and a Moment whose place published after the last time anything about it
was confirmed. `MomentsApi.list` had existed since part 2 with no caller.

**A refresh writes onto rows this device already holds, and nothing else.** The server is asked for
the newest hundred Moments; each one that matches a local row brings that row up to date, and
everything else about the answer is counted rather than acted on. Three rules follow, and the first
is the only one that could lose a user's data.

**Silence is never a deletion.** `GET /api/v1/moments` answers with the newest hundred
(`MaxMomentListLimit`), so a Moment's absence from the answer overwhelmingly means "older than the
hundredth" rather than "deleted". A sync that read silence as a deletion would, for every user with
more than a hundred Moments, delete the rest of them - the single most destructive mistake available
in this feature. It has a test of its own rather than a comment, because a comment does not fail.

**A Moment the server knows and this device does not is counted, not inserted.** Usually the user's
other phone's capture. Showing it is the better product and is what would close I-40, but the local
table means *this device's captures*, and a row with no capture behind it changes what every reader
of that table is looking at: which places the map groups, which rows the outbox watches, what
"unsynced" means, and what clearing a device's storage then costs. That is a decision with its own
consequences rather than a line of code, so the panel states the number instead - a limitation put in
front of the user rather than written down where nobody reads it, because a map that quietly omits
another phone's captures reads as "I was never there".

**A row the outbox is still working on is left alone.** The refresh touches only rows that are
already synced, unqueued and unrefused. If the server names a Moment this device still thinks is
queued, the upload landed and its confirmation was lost - and the outbox's own retry resolves that
idempotently (D-66) *and* clears the queue entry, which a refresh cannot. Two writers to one row's
delivery state is how a state machine acquires a bug that only appears on a bad connection. It also
makes the file rule below safe by construction: an unsynced row's file is the only copy there is, and
an unsynced row is never touched here.

**A local file the server no longer describes is a cache, and is evicted.** Writing the server's new
byte size onto a row whose path still points at the photograph it replaced gives a viewer every
reason to show the wrong picture confidently, so when kind, size and duration do not all match what
the row was last told, the path is cleared and the bytes are deleted. The comparison is between two
of the *server's* own figures - `mediaByteSize` has always been the size after the server stripped
the metadata (M-06), which is smaller than the bytes on this disk - so it asks "has the server's file
changed", which is the only question that means anything. Nothing is lost: the server holds the
current file, and the viewer already fetches bytes for a row that has none, which is what a restored
backup leaves behind. The row is written before the file is deleted, the ordering D-63 settled for
the same reason - this order can leave a file nothing points at, which a sweep can find, while the
other can leave a row pointing at bytes that are gone, which its owner can see and nobody can fix.

**One page, and deliberately no second pagination mechanism.** The report says when the answer was
full, so the limit is surfaced rather than hidden. Walking further back with the date filter would be
the second cursor in a product that has already decided to build one properly, once, for the feed
(FD-02) - and walking by capture time has its own trap, where two Moments sharing an instant at a
page boundary either repeat forever or vanish depending on which way the comparison leans, which
would then have to be got right twice.

**Once a session, plus a pull, and never in front of the rows.** The refresh is a `FutureProvider`,
so watching it is what runs it and `ref.invalidate` is the whole of pull-to-refresh; it is kept alive
rather than auto-disposed, because a request per tab switch is a request nobody asked for on a surface
whose whole point is that it works from SQLite. It is not retried on a curve: a failure leaves the
rows exactly as correct as they were, and the user's pull is the retry. The pull is on the list only -
a map is dragged, and a downward drag is how a user pans north.

**Only the explicit question gets an answer when it fails.** The automatic refresh is silent, because
a user who did not ask does not need to be told that a backfill they never knew about did not happen.
A pull is a question, and a question deserves an answer even when the answer is "not now".

**No backend change, and that was checked rather than assumed.** The list endpoint already carries
the published point, and part 7 already pinned it with a test that compares the capture response, the
detail read and the list entry - written because "the detail and list queries each had to be told to
load the place". The server side of this part was built before the client needed it.

**Consequences.** A published point now reaches a device that was never told one, which was the point.
The device has a second writer to Moment rows, confined by rule three to rows the first writer has
finished with. I-40 is unchanged as a decision but is now visible to the user rather than only in this
file.

See also [D-63](#d-63---two-orderings-in-capture-both-chosen-against-the-users-disadvantage),
[D-66](#d-66---the-moment-endpoints-a-multipart-capture-codes-a-client-can-act-on-and-no-url-for-a-file),
[D-73](#d-73---the-public-location-key-base64-checked-at-start-up-and-never-un-published),
[D-78](#d-78---the-owner-is-told-what-globe-published-about-them-and-the-map-draws-both-circles).

---

### D-81 - The viewer says what Globe published, and asks once about the one act with no undo

**Context.** Part 7 gave the owner their published point and part 6 drew it on Your Moment's map;
part 7 also put the real offset in the place sheet. All of that is on a map, and the control that
publishes a Moment is not: it is the visibility selector on the viewer, which a user can reach, use
and leave without ever opening a map. So the product had reached the state where the *consequence*
of publishing was explained thoroughly in one place and the *decision* was taken in another.

**Where a Moment stands with Globe is four states, not a boolean.** `PublishedDisclosure` names
them: nothing here has ever been public; it is public and the point has not reached this device; it
is public and the point is known; it is private now and the place published before. A reader
expects two of those and the other two are ordinary - a Moment captured offline has no point yet,
because the device is only ever *told* one (D-73, D-80), and a place never un-publishes, so making
a Moment private leaves the disclosure standing. Both were worth a named state rather than a
rendering of `visibility`, because collapsing either is how a screen comes to tell its owner
something false about their own data, and three of the four are things only the owner can ever be
told (I-39, D-78).

**The real offset, not the stated bound.** A stranger can infer "up to about a kilometre"; the
owner is told that theirs is 739 m. The distance is between two numbers the owner already holds, so
computing it reveals nothing to anybody else - the same argument D-78 made for showing the point at
all, applied to the one figure that makes the guarantee checkable rather than believable. The
coordinate itself is still never printed as digits, the rule the facts block has followed since
Phase 5: a screenshot of this screen is a share, and an approximated coordinate is still a
coordinate.

**The confirmation is asked of the place's point, never of the Moment's visibility.** A place
acquires its approximated point the first time something at it becomes public and never loses it
(D-72, D-73). The *first* public Moment at a place is therefore a permanent disclosure about a
location, and the second - and every later one - discloses nothing that is not already disclosed.
Asking every time would be asking about something that is not happening, and would train the user
to dismiss the one question that mattered. So the predicate is "does this row have a point", which
is also why it lives next to the four states rather than inside the widget.

**Over-warning is the error worth having, and the device will sometimes commit it.** The point is
carried per row, so a place another phone published at has no point here until a refresh brings one
(I-40, D-80) - and this screen will then ask "first time?" about a place that has in fact already
published. That is the harmless direction. The other way round, a user is told nothing before the
one act they cannot take back, so the stale answer is allowed to stand rather than being traded for
a network call the screen does not otherwise need.

**The dialog names what is permanent and what is not, in that order.** The place gets a point; the
point never moves or goes away, even if this Moment is made private or deleted; and who can see
this Moment is still the user's to change at any time. The last line carries as much weight as the
first - a warning that reads as "this is forever" when the *Moment* is not forever would stop
someone doing a thing they are expressly allowed to undo - and it is pinned by a test for exactly
that reason.

**Unsharing is never confirmed.** I-34 settled that a user who cannot unshare from where they are
is trapped with a published Moment they regret, so a dialog on the way out would be asking
permission to undo something. Declining the publish dialog is likewise not a choice of "only me":
it is the absence of a choice, so the selector springs back to what the Moment already was and
nothing is sent. That is one `return` in the handler and a test, because the version that awaited
the answer and then published anyway analysed clean, passed every other test in the file, and is the
most plausible way this feature ships broken.

**The capture screen's note was false and is now true per level.** It said that Earth Mate and
public Moments were "stored with that setting but are still only visible to you", which was correct
in a build where neither shared level had a surface and became false when Globe shipped as a tab in
part 3 - directly above the other control that publishes. It now states Globe and the approximated
point for public, the unchanged promise for Earth Mate (E-02), and what "only me" means for the
default. The *confirmation* is not there yet and is filed as I-43, because the capture screen cannot
ask the viewer's question: there is no row, so whether this place has already published has to come
from the places the device holds rather than from a point a row carries.

**Consequences.** The explanation of an irreversible disclosure is now adjacent to the control that
performs it, and reaches a user who never opens a map. Nothing about the published coordinate, the
key, or the server changed: the four states are read from fields the row already carried, and the
offset from two numbers already on the device.

See also [D-72](#d-72---the-public-point-belongs-to-the-place-because-a-point-per-moment-averages-away),
[D-73](#d-73---the-public-location-key-base64-checked-at-start-up-and-never-un-published),
[D-78](#d-78---the-owner-is-told-what-globe-published-about-them-and-the-map-draws-both-circles),
[D-80](#d-80---the-device-asks-what-the-server-knows-and-never-deletes-because-the-server-was-quiet).

---

### D-82 - The capture screen asks the same question of a position, because there is no row to ask it of

**Context.** D-81 put the first-publish confirmation on the Moment viewer and filed I-43 against
itself: the capture screen can set a Moment public before it is ever saved, and nothing asked there.
That is arguably the more common path, since it is where a user who means to share decides to.

**The viewer's predicate cannot be reused, because it reads a column.**
`wouldPublishForTheFirstTime` asks whether a row has a published point. On the way in there is no
row - the point is written when the server confirms the upload - so the question has to be asked of
the only things the capture screen holds: where the device is standing, and what this device has
captured before. `wouldPublishForTheFirstTimeAt` finds the place a capture at this position would
join, by the radius rule `CapturedPlace.group` replays and the server anchors with (D-49), and asks
whether *that place* has a point. One rule, now three readers, and the boundary case is tested at
the edge rather than assumed.

**Every uncertainty in that answer resolves toward asking.** A fix that has not arrived, a places
stream that has not produced its first list, a place another phone published at before a refresh
brought the point (I-40) - each of them means the device cannot say, and each one asks. The
inversion of that predicate is a real fault, not a hypothetical: made deliberately, it silences the
question for a place the device has never seen, which is every genuinely new place.

**The fix's accuracy deliberately does not widen the search.** It is tempting, since a vague fix
might be anywhere within its circle - but matching a place is what *silences* the question, so
inflating the radius by the accuracy would convert an uncertain position into a reason not to warn.
The radius stays the product's one radius and the uncertainty keeps pointing at over-warning.

**Asked once per capture, not once per toggle.** The agreement lives in the picker's own state, so
a user who agrees and then cycles through the three levels while writing a caption is not asked
again. It belongs to the screen's visit rather than to the Moment, which is why it is not in the
capture state and dies with the screen. Re-asking would be the thing D-81 refused to do.

**One dialog, shared, in `first_publish_dialog.dart`.** The viewer carried the copy inline and the
capture screen would have been the second place to hold the most consequential sentence in the
product. Part 10 shipped a note on this very screen that had been true when written and false for a
week; two copies of privacy copy is two copies that will eventually disagree, and the stale half is
the one nobody is looking at.

**Consequences.** Both controls that can publish a place now ask before the first one, and I-43 is
closed. The capture screen reads the device's places, which is a drift stream it did not have - see
the test note below, because that is where the cost landed.

See also [D-49](#d-49---one-location-is-a-100-m-anchor-and-the-free-allowance-is-spent-once-per-place),
[D-72](#d-72---the-public-point-belongs-to-the-place-because-a-point-per-moment-averages-away),
[D-81](#d-81---the-viewer-says-what-globe-published-and-asks-once-about-the-one-act-with-no-undo).

---

### D-83 - What the product says about itself is pinned to what it does

**Context.** Three parts running have turned up a statement the app made about itself that had
quietly stopped being true. Part 10 found "Public Moments are still only visible to you", correct
when written and false from the day Globe became a tab. Part 11 found the same staleness in the
S-01 traceability row. Part 10 then *introduced* one of its own, in the sentence it wrote while
fixing the first. That is a pattern rather than three accidents, and the common shape is a claim
written next to a fact, with nothing connecting the two.

**The bound is said in one place and quoted everywhere else.** Five surfaces told the user "about a
kilometre" - the first-publish dialog, the viewer's disclosure, the public place sheet, Globe's
empty state and `CapturedPlace.whatGlobeShows` - each as its own literal, none of them referring to
`PublishedCoordinate.maxErrorMeters`, which is the number they were all describing. A change to the
server's `MaxPublishedErrorMeters` would have left five screens stating a bound the product no
longer had, with nothing failing. `approximateBound` is now the one string and the five interpolate
it; that the wiring is real rather than nominal was checked by changing the phrase and watching six
widget tests across three features fail.

**The words stay words, and the number is held to them.** Generating "about two kilometres" from
2,160 is a number-to-words problem nobody should solve in a privacy string, and "1.08 km" is not
what the sentence should say. So the phrase is written, and a test pins `maxErrorMeters` to the
range the phrase can honestly describe - 750 m to 1,500 m - with a failure message naming the five
screens. Change the bound beyond that and the test says, in words, which sentences now need
rewriting.

**One claim was removed rather than rewritten.** "Only you can see this Moment, on this device and
on any other you sign in to" was written in part 10. It is true of the *account* and false of the
*product*: the refresh counts a Moment captured on another device and deliberately does not insert
it (I-40, D-80), so the app does not show it there. The note now says "Only you can see this
Moment." and stops. Where a claim cannot be checked, the fix is to say less, not to say it more
carefully.

**What this does not do.** No test can know what is true of another device, so that sentence is
guarded only by a narrow assertion refusing the exact words that were wrong, plus I-40 in the
register. A tripwire is not a proof, and the honest statement is that this part makes one class of
drift fail loudly and leaves the rest to review.

See also [D-72](#d-72---the-public-point-belongs-to-the-place-because-a-point-per-moment-averages-away),
[D-78](#d-78---the-owner-is-told-what-globe-published-about-them-and-the-map-draws-both-circles),
[D-81](#d-81---the-viewer-says-what-globe-published-and-asks-once-about-the-one-act-with-no-undo),
[D-82](#d-82---the-capture-screen-asks-the-same-question-of-a-position-because-there-is-no-row-to-ask-it-of).

---

## D-84 - Sensitive locations: options for I-09 and I-16

- **Date:** 2026-12-16
- **Status:** **`USER-APPROVED` 2026-12-16 - option D together with option B.** Written as
  `AWAITING APPROVAL` in part 13 and ruled on by the user in part 15, unchanged in substance. The
  options below are kept as they were written, because a decision log that edits away the
  alternatives records a conclusion rather than a decision.
- **Implemented:** **D in part 15** (`PublicLocationProjector` keys on user and privacy cell) and
  **B in part 16** (`MomentLocation.IsNeverPublic`, both publish doors, both screens). Both halves
  of the approved decision are now built; what is still owed is below and is smaller than it was.
- **Context:** S-06 ("sensitive locations such as home and workplace protected beyond a plain radius
  rule") is approved and blocked on I-09, which asks what the strategy should be. I-16 asks a
  narrower question - the home radius's default value, and whether the user can change it. Nothing
  is built: there is no `home`, no radius and no sensitive-place concept anywhere in `backend/src`
  or `mobile/lib`. The register has carried both since Phase 3, re-targeted to Phase 8.

### What the product already does, and the gap that is left

`PublicLocationProjector` keys its offset on the **place anchor**, not on the Moment. Its own notes
record why: keyed on the Moment, every Moment at one place would get an independent offset around
the same true point, and the mean of *n* independent offsets converges on that point with the error
falling as roughly the radius over the square root of *n* - "twenty public Moments taken at home
would locate it to about 220 m". Keying on the anchor makes every Moment at one place publish the
same point, so repetition reveals nothing.

**That correction protects a place. It does not protect a neighbourhood.** Two *different* anchors
are two different HMAC inputs, so their offsets are independent again - and a user's home, their
café, their gym and the corner shop are four anchors within a few hundred metres of each other.
Published, they are four independent samples around that cluster, and the same arithmetic applies
one level up: four gives roughly 500 m, nine roughly 330 m, twenty roughly 220 m. The attack needs
no cleverness, and Globe's clustering again performs the averaging on the observer's behalf.

**This is the concrete content of I-09's "radius alone is a known weakness", and it reframes I-16.**
The exposure is a function of *density of published anchors*, not of distance from any one address,
so a radius around a declared home is aimed at the wrong quantity: it removes the single densest
anchor and leaves the other three.

### The options

**A. A radius around a declared home, enforced server-side.** What the original requirement said.
- *For:* simple, explicable, and it does remove the most-captured anchor.
- *Against:* it requires storing the user's exact home coordinate - the product would hold, as a
  protection, precisely the datum it is protecting. It leaves the surrounding anchors, which is the
  gap above. A hole in Globe is itself a signal: an area a user captures in and never publishes from
  is visible as an absence. And one radius cannot be right for a home, a workplace, a clinic and a
  shelter at once.
- *I-16 under this option:* a default has to be chosen and justified, and no value is defensible
  from anything the product knows today.

**B. Places marked never-public, using the anchors that already exist.** The user marks a place,
not a coordinate or a radius; both publish doors check the flag.
- *For:* stores no new location - an anchor is already a row. Marking is available at capture time,
  which is the one moment the user is standing at the place. It composes with parts 10 to 12: the
  first-publish question already exists at both doors, and this is the standing answer to it.
- *Against:* covers only places the user has captured at and thought to mark, and does nothing
  about density. Protection the user has to remember to ask for protects the people who were already
  careful.
- *I-16 under this option:* dissolves. There is no radius to default.

**C. A cap on how many anchors may publish within an area.** Refuse the *n*th first-publish inside
some cell.
- *For:* aims at the actual quantity - density - and stores nothing new.
- *Against:* the cap is as unjustifiable as a radius default, and the refusal arrives at a moment
  the user will experience as arbitrary ("why not this one?"). Explaining it honestly means
  explaining the averaging attack in a dialog.

**D. One published point per *area*, not per anchor - the same correction applied one level up.**
Recommended. The HMAC input becomes a coarse deterministic cell containing the anchor rather than
the anchor itself, so every place of one user within that cell publishes the *same* point.
- *For:* it removes the attack rather than hiding from it. *n* nearby anchors become one point, and
  the mean of *n* identical points is that point - the exact argument the projector already makes
  about Moments at one place, applied to places in one area. It needs no home declaration, no
  radius, no user action and no new stored location, and D-73's "never moves" still holds, because
  a cell is deterministic.
- *Against:* it changes what a Globe marker means. Four places become one, so a count that read
  "four places" now reads "one", and the public place sheet's text needs rewriting. It is a change
  to the projector's key, which means existing published points keep their old value while new ones
  use the new rule - two schemes coexisting, which needs its own decision. And a cell has edges: two
  anchors either side of a boundary publish independently, so the protection is uneven in a way a
  radius is not.
- *I-16 under this option:* dissolves, and is better answered by the cell's size.

### What was decided, and what the implementation found

**D + B, as recommended.** Part 15 implements D. The offset is now keyed on
`HMAC(secret, userId || cellLatitudeIndex || cellLongitudeIndex)` and applied to the **centre of the
cell** rather than to the place, so every place of one user inside one cell publishes one identical
point. `PrivacyCellDegrees` is 0.004, about 445 m of latitude - deliberately not `GeoGrid`'s
0.001, which is four times finer and exists to narrow a lookup rather than to decide anything.

**A variant was considered during implementation and rejected.** The offset vector could have been
shared while each place kept its own base coordinate: the points would then stay near their own
places, and averaging would yield the cluster's centroid *plus* the shared offset, which is still a
kilometre of protection. It also preserves what a Globe marker means, which is D's main cost. It was
rejected because the differences between the published points would equal the differences between
the true ones exactly - the shape of a user's neighbourhood, published, and matchable against a
street layout. Collapsing to one point leaks the count and nothing else.

**The bound had to grow, and growing it was the honest option.** A published point is now a cell's
point, so the distance from a place in the corner of its cell carries the cell's half-diagonal as
well: `MaxPublishedErrorMeters` went from 1,080 m to about 1,394.5 m (1 km offset + 315 m + 80 m
rounding). Both maps draw that circle to scale, so the circle grew. The alternative - shrinking the
offset disc to keep the figure tidy - would have weakened the guarantee A-02 actually asks for in
order to keep a number looking round. The phrase every screen states is still "about a kilometre",
which part 12's range test (750-1,500 m) accepts without a copy change.

**Points published before cells keep their old point.** `MomentLocation.PublishPublicLocation`
returns a stored point if there is one (D-73), so nothing is recomputed and nothing moves. Two
schemes therefore coexist, exactly as this entry warned; the maximum above remains true of both,
because the older scheme's error is strictly smaller.

**Three tests had to be rewritten, because the decision inverts what they asserted.**
`TwoPlacesDoNotShareAnOffset` demanded that two anchors at one coordinate publish different points,
which is now false by design; it is now `TwoUsersAtOnePlaceDoNotShareAPoint`, which carries the
concern it was written for - no globally shared offset, and no cross-linking of two people at one
cafe. `TwoPublishersOnOneKeyAgree` had the same assertion and now asserts equality.
`TheOffsetGoesInEveryDirection` measured direction from the place and read 61% north once the point
was offset from the cell centre 33 m south of it; it measures from the centre now.

### Recommendation, and what is not known

**D, with B as a cheap complement** - D removes the density attack for everybody without asking
anything of the user, and B gives a user who wants a specific place kept off Globe a way to say so.
A and C are not recommended: A protects the wrong quantity while storing the sensitive datum, and C
refuses the user's action for a reason that cannot be stated kindly.

**What would settle this is a measurement nobody can take yet.** The right input is the real
distribution of anchors per user - how many places a typical user has within a few hundred metres,
which decides whether the cluster attack is a realistic 450 m or a theoretical 220 m. There are no
users and no published points, so this entry is a judgement from the projector's arithmetic rather
than a conclusion from data, and it should be revisited against real usage before Phase 9 ships
anything that depends on it.

**Two things are worth deciding separately from the strategy.** Whether a hole in the map is
acceptable at all, which is a product question A and B both raise and D avoids; and whether existing
published points are migrated if the key changes, which D-73 says they cannot be - so choosing D
means accepting that points published before it keep their per-anchor offsets forever.

- **Affected components if approved:** `PublicLocationProjector` (D), `MomentService` at both publish
  doors (A, B, C), `MomentLocation` (B), a new user-level setting (A), the capture screen and the
  viewer (B), the public place sheet's copy and Globe's counts (D).
- **Implementation status:** **D implemented in part 15** - 980 backend tests and 792 device tests
  green, with the bound asserted from all four corners of a cell. **B implemented in part 16** - see
  `PROJECT_PROGRESS.md` for the counts and the faults introduced to check the tests.

### How option B was built, and the six choices it turned out to contain (part 16)

The entry above specified B in three lines - a flag, a check at both doors, a control on two
screens - and each of those hid a decision. They were put to the user as options and settled
together on 2026-12-16; what follows is what was chosen and why, because the reasoning is the part
a later reader will need.

**1. A mark makes every Moment at the place private, rather than governing only future publishes.**
The alternative was forward-only, which is cheaper and useless to the person most likely to reach
for this control: somebody who has just realised their home is on Globe. Globe draws a place only
where something public stands at it, so emptying the place of public Moments is what empties the
marker - and that is achievable without touching D-73. `OnlyMe` rather than `EarthMate`, because
stepping down to a sharing tier nobody chose would be the server answering a question it was not
asked. **What it cannot do is withdraw the published point**, and every surface says so rather than
implying otherwise.

**2. The mark rides on `MomentResponse`, carried per Moment, with the server authoritative.** A
place has no identifier a client may quote, so a place-level field has nowhere else to go - the
same constraint `publicPoint` already lives under. The alternative, asking the server at the moment
of the decision, would be a network call on a capture screen deliberately built to work without
one. **Answering from the device's own place grouping was rejected outright**: I-40 already records
that the grouping is a second implementation of D-49 with two known divergences, and privacy
enforcement must not rest on the copy known to disagree. The cost is the staleness D-80 already
documents - a place marked on another phone is unmarked here until the next refresh - and it is
survivable only because the server refuses independently (choice 5).

**3. The control is on both Moment screens, worded about the place.** The mismatch is real and is
accepted: the flag belongs to a place, and both screens are about a Moment, so marking from one
silently affects every other Moment there - including ones captured on a device this one has never
heard from. The place sheet on Your Moment's map would have been the tidier home and is the wrong
one, because nobody is standing at their home when looking at a map of it.

**4. It is a switch beside the visibility control, not a third button in the first-publish dialog.**
A button there would catch the user at exactly the right moment and would turn the one sentence in
this product that must stay reviewable into a settings screen. Part 12 exists because privacy copy
kept in two places disagreed with itself; this keeps `confirmFirstPublish` to one question.

**5. A publish at a marked place is refused, never silently stored as private.** A silent downgrade
would show a user the visibility they asked for while the server held another, which is the one
failure mode this product must not have. It gets its own code, `place_never_public`, because the
repair is specific and is not the user's to guess. The refusal is also what makes choice 2's
staleness safe: a device whose copy of the mark is out of date offers a control the server then
declines **with a reason the screen shows**, rather than publishing.

**6. A hole in the map is accepted.** An area a user captures in and never publishes from is
visible as an absence. Option D avoids this and options A and B both create it; the user ruled that
a control they can point at is worth an inference a stranger might draw.

### Two things the implementation added that the options did not name

**The capture form takes the mark, which option B's own argument requires.** The case for B is that
marking is available at the one moment the user is standing at the place - and at a place nothing
has been captured at there is no row to address a dedicated call with. Without the form field the
control could only ever appear for places the device already knew, which is not the case the flag
exists for. A first capture at home is.

**A capture that is public *and* marks its place is refused rather than resolved.** Honouring the
visibility would publish a place the user asked to keep off Globe; honouring the mark would store a
Moment they marked public as private. Neither is the server's to choose, so the pair is a 400 - and
the capture screen stands the visibility down to `OnlyMe` when the switch goes on, so it cannot
assemble the pair in the first place.

### What part 16 got wrong

**The viewer asked its confirmation unconditionally**, while its own doc comment said it asked only
when marking would change something already shared. The widget test written from the comment caught
it on the first run. It is recorded because the comment was right and the code was wrong, which is
the failure mode a codebase documented this heavily is most exposed to.

**The capture screen's pre-set read a stream provider nothing was listening to.** `ref.read` on an
idle `StreamProvider` has no value, so the switch showed off at a place the user had already
marked - and the form writes what the switch says, so that would have sent a withdrawal nobody
asked for. The fix is `await ref.read(...future)`, which subscribes and waits for the first
emission. **The trap was already written up on the visibility picker a few lines away**, which is
where it should have been read from.

**An integration test asserted that a place had left Globe, from a box around Dhaka.** Globe answers
with the newest hundred Moments in a box (D-76) and that suite's database accumulates published
places at one coordinate across runs, so the assertion was about capture order rather than about
the flag. It captures in an empty corner of the Indian Ocean now.

### Still owed under this decision

**The mark is answered from this device's rows, so it is as stale as the refresh** (D-80, I-40). A
place marked on another phone still offers the Public control here until the next launch or pull,
and the server's refusal is what stands between that and a publish. Closing it properly means
asking the server at the moment of the decision, which is a network call on a screen built to work
without one.

**A capture holds the mark optimistically before the server has agreed.** Between the save and the
upload, the column is a request rather than a fact, and the app withholds the Public control on the
strength of it. That is the conservative direction and it is still a claim the device is making on
its own.

**Nothing withdraws a published point, and no surface pretends to.** A user who marks a place that
has published is told the point stays on record. That is honest and it is not what they asked for,
and D-73 is why they cannot have it.

**The cell size is a judgement and has never been measured.** 0.004 degrees was chosen to hold the
handful of places a person has around one neighbourhood while keeping the bound inside "about a
kilometre". The input that would justify it - the real distribution of anchors per user - still does
not exist, and this entry still says so.

**Cells have edges.** Two places either side of a boundary publish independently however close they
are, so the protection is uneven in a way a radius would not be. That was recorded as a cost before
the decision and remains one after it.

See also [D-49](#d-49---one-location-is-a-100-m-anchor-and-the-free-allowance-is-spent-once-per-place),
[D-72](#d-72---the-public-point-belongs-to-the-place-because-a-point-per-moment-averages-away),
[D-73](#d-73---the-public-location-key-base64-checked-at-start-up-and-never-un-published).
