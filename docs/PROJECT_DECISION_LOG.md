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
