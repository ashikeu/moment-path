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
