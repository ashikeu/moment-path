# Moment Path — Decision Log

Durable record of significant decisions. Last updated 2026-11-25.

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
