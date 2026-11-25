# Moment Path — Open Issues and Requirements Register

Last updated 2026-11-25 (Phase 0). Nothing in this file is an approved decision.

**Priority:** P1 blocks the current phase · P2 needed before its target phase ·
P3 can safely wait.

---

## Open — needs a user decision

| ID | Issue | Category | Priority | Target phase | Recommendation | Status |
|---|---|---|---|---|---|---|
| ~~I-01~~ | Backend target framework | Security / Platform | — | — | — | **Resolved 2026-11-25** — `net10.0` (LTS to 14 Nov 2028). Initial selection of `net8.0` was withdrawn after end-of-support evidence was presented (D-02). R-11 closed as not applicable |
| I-21 | **Manual device sign-in has not been performed.** The live `GoogleJsonWebSignature.ValidateAsync` path cannot be covered by automated tests, since that would need tokens signed by Google private keys. It is the one part of Phase 2 resting on a manual check. Requires the Android OAuth client from I-18 to be registered first. | Auth | **P1 — closes Phase 2** | Phase 2 | Install the built APK, register the Android OAuth client, sign in, confirm `/users/me` returns the profile | Open |
| I-22 | **Kotlin incremental compilation disabled as a workaround.** `kotlin.incremental=false` in `android/gradle.properties`. The Kotlin compiler fails reproducibly on this machine while closing its incremental caches for `google_sign_in_android`; it survives a clean, a cache delete and a Gradle daemon stop. Cost is a few seconds per build, since only plugin modules compile Kotlin. | Build | P3 | Revisit on a Kotlin or AGP upgrade | Keep the workaround and the comment explaining it; remove once a toolchain upgrade fixes it | Open — workaround in place |
| I-20 | **A real release keystore is still required before any Play Store release.** The app is currently signed with the Android debug key, which is not publishable. The keystore must be created once, backed up, and its SHA-1 registered as an additional Android OAuth client. If the keystore is ever lost, the published app can never be updated again. | Release | P2 | Before first release (Phase 14 at the latest) | Create it when a release is actually planned, not before, so there is one key with one backup rather than several abandoned ones | Open |
| ~~I-19~~ | OAuth fingerprint mismatch | Auth | — | — | — | **Resolved 2026-11-25** — the registered `58:C9:2F:40:…` matches no keystore on this machine; the user chose to additionally register the debug fingerprint `53:4A:BC:03:AC:FA:CE:F9:89:EB:60:82:67:73:8B:8A:E8:46:A7:B1` that actually signs current builds. Superseded by I-20 for the release key. |
| I-18 | **Android OAuth client not yet confirmed.** The supplied web client ID is correct for `serverClientId` and backend audience, but an Android OAuth client registered with package `com.softechlimited.moment_path_app` plus debug **and** release SHA-1 fingerprints must also exist in the same Google Cloud project. Debug fingerprint is already known: `53:4A:BC:03:AC:FA:CE:F9:89:EB:60:82:67:73:8B:8A:E8:46:A7:B1` | Auth | P1 | Before Phase 2 | Register the debug fingerprint now; create the release keystore in Phase 1 and register its fingerprint before Phase 2 begins | Open (D-09, R-02, R-03) |
| ~~I-02~~ | Backend solution shape | Architecture | — | — | — | **Resolved 2026-11-25** — user delegated the choice; scaffolded layout approved (D-03) |
| ~~I-03~~ | Final Android `applicationId` | Platform | — | — | — | **Resolved 2026-11-25** — `com.softechlimited.moment_path_app`, implemented and frozen (D-08) |
| ~~I-04~~ | Local database authentication method | Security | — | — | — | **Resolved 2026-11-25** — `Integrated Security=true` for development (D-05) |
| ~~I-05~~ | Release-APK / ngrok configuration strategy | DevEx | — | — | — | **Resolved 2026-11-25** — `--dart-define` plus runtime developer override (D-06) |
| I-06 | Background location package choice carries a **paid licence** for Android release builds (`flutter_background_geolocation`) versus a free do-it-yourself foreground-service stack | Cost / Reliability | P2 | Before Phase 3 | Decide with budget in mind; the paid option is materially more reliable | Open — research done, not decided |
| I-07 | What counts as one location for the 2-free / 5-maximum photo rule: exact point, snapped grid cell, or radius cluster | Product | P2 | Phase 5 | Needs a definition from the user; affects schema and server-side enforcement | Open |
| I-08 | Text Moment length limit and formatting policy undefined | Product | P2 | Phase 5 | Propose a limit at Phase 5 | Open |
| I-09 | Sensitive-location protection strategy beyond a simple home radius | Privacy | P2 | Phase 5 / 8 | Radius alone is a known weakness; design options at that phase | Open |
| I-10 | Map tile provider, licensing and pricing | Cost / Legal | P2 | Phase 4 | Public OSM tile servers are **not usable** in production; evaluate paid providers or self-hosting | Open — research started |
| I-11 | Object storage and CDN provider and pricing | Cost | P2 | Phase 5 / 6 | Abstract behind `IMediaStore`; decide at that phase against current pricing | Open |
| I-12 | Rewarded-ad provider and its server-side verification mechanism | Monetisation | P3 | Phase 11 | A provider without server-side verification is disqualified | Open |
| I-13 | Push notification provider | Infrastructure | P3 | Phase 12 | Decide at that phase | Open |
| I-14 | Moderation policy, report categories, review workflow, and who performs review | Policy / Ops | P3 | Phase 8 | Public content creates an unbounded human workload and needs a realistic plan | Open |
| I-15 | Account deletion, data export and retention scope for the MVP | Legal / Privacy | P3 | Phase 12 | Architecture will support it; MVP inclusion is a decision for the user | Open |
| I-16 | Home-radius default value and whether it is user-configurable | Product | P2 | Phase 3 | Propose at Phase 3 | Open |
| I-17 | Journey replay / playback scope (classified MVP Optional) | Product | P3 | Phase 4 | Recommend deferring until the core Path experience is verified | Open |

## Technical risks being tracked

| ID | Risk | Impact | Mitigation |
|---|---|---|---|
| R-01 | Android background location cannot be guaranteed — OEM battery managers (Xiaomi, Oppo, Vivo, Huawei, Samsung), Doze, app-standby, reboot | Journey data loss, user distrust | Best-effort tracking, explicit gap modelling, honest in-app status, never bridge gaps, documented limitations |
| R-02 | Google Sign-In fails in a release APK unless the SHA-1 of the key that **actually signed it** is registered on an Android OAuth client | Phase 2 blocked by a confusing silent failure | Resolved for now by registering the debug fingerprint (I-19). The fingerprint must be re-checked with `apksigner verify --print-certs` whenever the signing key changes, because the failure mode is a silent sign-in cancellation rather than an error |
| R-03 | The scaffolded release build signs with the **debug** key — **confirmed by inspecting the built APK**: signer DN is `C=US, O=Android, CN=Android Debug`, SHA-1 `534abc03acfacef989eb608267738b8ae846a7b1` | Cannot ship; causes SHA-1 confusion during Google Sign-In setup | Create a real release signing configuration and keystore in Phase 1, before Phase 2 auth work |
| R-04 | Exact-GPS leakage through indirect surfaces: thumbnails, EXIF, cluster centroids at high zoom, notification payloads, logs, caches | Severe privacy breach | Privacy-by-type contracts (A-01), stored immutable public coordinates (A-02), serialization-level leak tests, log redaction |
| R-05 | Local SQL Server is at the **original RTM build 16.0.1000.6** with no cumulative update applied | Known-vulnerability exposure | Acceptable for local development; apply the latest CU before any non-local deployment |
| R-06 | Media storage and egress is likely the dominant running cost, while rewarded-ad revenue is unpredictable | Financial | Measure real media sizes early; make no revenue projections |
| R-07 | SQL Server production licensing cost (Standard Edition) | Financial | Evaluate at Phase 14 against the actual deployment model |
| R-08 | ngrok free tier rotates the public URL on every restart | Development friction | D-06 runtime override, or a paid static domain |
| R-09 | Rewarded-ad fraud if verification is anything less than server-authoritative | Revenue and abuse | Server-side verification only, idempotent reward grants, audit records |
| R-10 | Single-developer throughput across 14 phases | Schedule | Dependency-ordered roadmap, no speculative work, phase gates |
| ~~R-11~~ | Unpatched framework exposure from targeting .NET 8 | — | **Closed not-applicable 2026-11-25** — `net10.0` selected (D-02), so the exposure never materialised |

## Assumptions (not approved facts)

| ID | Assumption | How it will be confirmed |
|---|---|---|
| AS-01 | Package versions and provider pricing quoted anywhere in these documents must be re-verified at the moment of each decision | Resolve against the real project, and read vendor pricing pages directly |
| AS-02 | Android 15 / 16 foreground-service-type and boot-start requirements are not yet verified | Read the Android developer documentation directly before Phase 3 |
| AS-03 | `minSdk 24` (the Flutter default) is adequate for Credential Manager, camera and background location | Confirm against the floor declared by each chosen package in Phases 1, 2 and 3 |
