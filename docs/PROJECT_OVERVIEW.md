# Moment Path — Project Overview

**Status of this document:** living. Last updated 2026-12-02 (Phase 4).

## 1. What Moment Path is

A location-aware personal journey, memory, social discovery and exploration platform. Its
identity is the binding of **real place + real time + recorded journey + user-controlled
privacy**. It is explicitly *not* a generic CRUD app and *not* a generic social network.

Three concentric circles of experience:

1. **Private truth** — Your Path (actually recorded journeys) and Your Moment (memories
   captured in-place via the in-app camera only).
2. **Chosen sharing** — Earth Mate, a gated mutual relationship system.
3. **Public discovery** — Globe, where location is deliberately degraded (~1 km) so
   discovery never costs a user their safety.

## 2. Approved technology stack (non-negotiable without explicit user approval)

| Layer | Technology |
|---|---|
| Mobile | Flutter / Dart, Android-first, iOS-extendable |
| Backend | ASP.NET Core Web API, C# |
| Primary database | Microsoft SQL Server |
| Mobile local store | SQLite (never a replacement for SQL Server) |
| Maps | OpenStreetMap-based (provider pending evaluation — see OPEN_ISSUES) |

**Excluded:** Angular (absolutely). No substitution of Flutter, ASP.NET Core or SQL Server
without explicit user approval.

## 3. Product areas

- **Your Moment and Path** (combined default experience)
- **Moments** (feed — no map)
- **Globe** (public discovery map)
- **Earth Mate** (relationships)
- **Profile**
- **Settings and privacy**

## 4. Approved product rules (summary — authoritative source is the user specification)

**Authentication:** Google Sign-In only. No password/email auth, no forgot/reset password,
no other providers. Backend independently verifies Google ID tokens and issues its own
session. Google `sub` is the identity key, never email.

**Your Path:** tracking begins only on explicit user activation; history is never
reconstructed or fabricated; background tracking is best-effort; explicit
start/pause/resume/stop; offline-first with queue, retry and de-duplication; raw GPS data
preserved alongside derived routes; **tracking gaps are shown as gaps, never bridged**.

**Your Moment:** in-app camera only (**no gallery/file import**); 2 free photos per
location, maximum 5; extra photos via rewarded ads; video maximum 15 seconds; 3 rewarded
ads for the video entitlement; text Moments supported. All limits enforced server-side.

**Privacy:** every Moment is Public/Globe, Only Earth Mate, or Only Me. Public location is
approximated within ~1 km and is **stable** across reads. Enforcement is server-side across
API responses, maps, clusters, search, feed, media, thumbnails, comments, notifications,
caches and CDN.

**Globe:** public Moments only. Favourite (never "Bookmark"), Comment, Report, Block, Hide.
All integrity enforced server-side.

**Moments feed:** mixed media, no map. Filters All / Earth Mate / Globe / My Moments.
Latest-first, cursor pagination, infinite scroll. Dedicated Image Viewer and Video Player.
**Feed position, filter and pagination state must survive viewer navigation** — explicitly
tested.

**Rewarded ads:** server-side reward verification mandatory. Client callbacks are never
trusted as proof of entitlement.

**Media:** stored outside SQL Server. EXIF and sensitive metadata stripped before public
distribution. Exact GPS never exposed through any public surface.

## 5. Current development environment (verified 2026-11-25 by execution)

| Component | Verified |
|---|---|
| Flutter | 3.47.9 stable (2026-10-29), Dart 3.13.7 |
| Android | SDK build-tools 36.0.0, platform android-37.1, compileSdk 36, minSdk 24, targetSdk 36 |
| Android build | AGP 9.1.0, Kotlin 2.4.0, Gradle 9.3.1, JDK 17.0.12 |
| .NET | SDK 10.0.404 (also 10.0.402, 8.0.204, 3.1.426 present) |
| SQL Server | 2022 Standard Edition, build 16.0.1000.6 (RTM), instance `MSSQLSERVER`, **Windows Authentication only** |
| Tunnelling | ngrok 3.39.11 |
| Other | adb 1.0.41, git 2.42.0 |

**Development deployment model (user-stated):** release APK installed on a physical Android
device, reaching a localhost ASP.NET Core API through an ngrok tunnel, backed by the local
SQL Server instance.

## 6. Repository layout

```
D:\bikash project\
  mobile/      Flutter app (package: moment_path, applicationId: com.softechlimited.moment_path_app)
  backend/     MomentPath.slnx — 5 source projects + 3 test projects
  docs/        this documentation set
```

## 7. Documentation set

| Document | Purpose |
|---|---|
| `PROJECT_OVERVIEW.md` | this file — product, stack, environment, rules |
| `ARCHITECTURE.md` | proposed/approved architecture for both tiers |
| `PROJECT_DECISION_LOG.md` | durable record of significant decisions and their approval state |
| `OPEN_ISSUES_AND_REQUIREMENTS.md` | unresolved issues, gaps, assumptions, pending approvals |
| `REQUIREMENTS_TRACEABILITY.md` | requirement → architecture → implementation → test → status |
| `PROJECT_PROGRESS.md` | phase-by-phase actual progress with evidence |

Written during Phase 1, because there is now real implementation to describe:

| Document | Purpose |
|---|---|
| `API.md` | versioning, response and error contract, rate limiting, tunnel and TLS handling |
| `DATABASE.md` | SQL Server conventions, current schema, migrations, on-device SQLite schema |
| `TESTING.md` | how to run the suites, what each test protects, actual observed results |
| `AUTHENTICATION.md` | the Google sign-in flow, session model, rotation and replay handling, secrets and Android OAuth configuration |
| `LOCATION_TRACKING.md` | written in Phase 3: the quality pipeline, the three profiles, how gaps are recorded, batching and queue ordering, the two isolates, and what is still unverified |
| `JOURNEY_VISUALISATION.md` | written in Phase 4: how a journey becomes a line on a map, why a gap is never bridged in rendering, which figures are measurements and which are not, simplification and its cost bound, and the map tile question |

The remaining feature documents (`OFFLINE_SYNC.md`, `PRIVACY_AND_SECURITY.md`, `DEPLOYMENT.md`,
`COSTS.md`, `LIMITATIONS.md`) are created as their phases begin, so that no document contains
speculative content presented as fact. Synchronisation is covered inside
`LOCATION_TRACKING.md` for now, because the outbox has exactly one producer; it gets its own
document when Moment capture becomes the second.
