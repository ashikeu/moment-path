# Moment Path — Database

Last updated 2026-11-25 (Phase 1).

## 1. Server and connection

- **Microsoft SQL Server 2022 Standard Edition**, build 16.0.1000.6, default instance
  `MSSQLSERVER` on localhost. Database name `MomentPath`.
- The instance reports `IsIntegratedSecurityOnly = 1`, so SQL logins are disabled. The
  development connection string uses `Integrated Security=true` (decision D-05), which also
  means no password exists in the repository to leak.
- `Encrypt=true;TrustServerCertificate=true` because Microsoft.Data.SqlClient encrypts by
  default and the local instance uses a self-signed certificate.
- `EnableRetryOnFailure(3 attempts, max 5s)`: transient faults are expected on a laptop that
  sleeps, and will be expected again against any hosted database later.
- Migration history is kept in `__MomentPathMigrationsHistory` rather than the default
  `__EFMigrationsHistory`, so the table is obviously ours in a shared instance.

**Open item:** the instance is at original RTM build with no cumulative update applied
(risk R-05). Acceptable for local development; must be patched before any non-local deployment.

## 2. Conventions

| Concern | Decision | Reason |
|---|---|---|
| Primary keys | `uniqueidentifier`, generated in the domain with `Guid.CreateVersion7()` | Version 7 GUIDs are time-ordered, so clustered-index inserts stay sequential instead of fragmenting pages. Generating them in the domain means an entity is valid before it reaches the database. |
| Timestamps | `datetimeoffset` via .NET `DateTimeOffset` | A journey product cannot treat local time and UTC as interchangeable, and capture time must be distinguishable from server-received time. Offsets are preserved rather than discarded. |
| Enums | Stored as `int` with an explicit conversion | Stable under renaming of the C# member. |
| Hashes | `binary(32)` | A SHA-256 digest is always 32 bytes; fixed-length binary indexes smaller and compares faster than hex or base64 text. |
| Deletion | Lifecycle state, not immediate row removal, for accounts | Lets the approved account-lifecycle work process deletion properly instead of destroying referenced data mid-request. |
| Integrity | Enforced by constraints and unique indexes, not only application code | Required by the specification; application-only checks lose to concurrency. |

## 3. Schema as of Phase 1

Only identity and session tables exist. Location, Moment, media, privacy, relationship and
entitlement tables are added by their own approved phases, so the schema grows with verified
requirements rather than being guessed in advance.

### Users

| Column | Type | Notes |
|---|---|---|
| Id | uniqueidentifier | PK, not database-generated |
| DisplayName | nvarchar(80) | required |
| Email | nvarchar(320) | nullable, **profile data only** |
| AvatarUrl | nvarchar(2048) | nullable |
| Status | int | Active / Suspended / PendingDeletion |
| CreatedAt, LastSeenAt | datetimeoffset | required |

Indexes: `IX_Users_Email` (**not unique**), `IX_Users_Status`.

The email index is deliberately non-unique. Email is never an identity key, because a Google
account's address can change; uniqueness belongs on the provider subject instead.

### ExternalIdentities

| Column | Type | Notes |
|---|---|---|
| Id | uniqueidentifier | PK |
| UserId | uniqueidentifier | FK → Users, cascade delete |
| Provider | int | Google = 1 |
| Subject | nvarchar(255) | the provider's stable `sub` claim |
| CreatedAt, LastAuthenticatedAt | datetimeoffset | required |

Indexes: **`UX_ExternalIdentities_Provider_Subject` (unique)**, `IX_ExternalIdentities_UserId`.

That unique index is what actually prevents duplicate accounts when the same Google subject
signs in twice concurrently for the first time. Application-level checking would race.

### UserSessions

| Column | Type | Notes |
|---|---|---|
| Id | uniqueidentifier | PK |
| UserId | uniqueidentifier | FK → Users, cascade delete |
| RefreshTokenHash | binary(32) | SHA-256 of the refresh token. **The token itself is never stored.** |
| DeviceLabel | nvarchar(120) | nullable |
| CreatedAt, ExpiresAt | datetimeoffset | required |
| RevokedAt | datetimeoffset | nullable |
| ReplacedBySessionId | uniqueidentifier | nullable, rotation chain |

Indexes: **`UX_UserSessions_RefreshTokenHash` (unique)**,
`IX_UserSessions_UserId_ExpiresAt`.

Two deliberate choices:

- **Only the hash is stored.** A database disclosure therefore yields no usable refresh tokens.
- **No IP address is recorded.** The specification requires minimising personal data, and a
  device label is enough for the session management a later phase may add.

`ReplacedBySessionId` implements rotation with replay detection: presenting a refresh token that
has already been rotated is evidence of theft, and the domain refuses it rather than quietly
issuing another session.

## 4. Migrations

- Migrations live in `MomentPath.Infrastructure/Persistence/Migrations`; the API project is the
  startup project.

```
dotnet ef migrations add <Name> --project src/MomentPath.Infrastructure --startup-project src/MomentPath.Api --output-dir Persistence/Migrations
dotnet ef database update   --project src/MomentPath.Infrastructure --startup-project src/MomentPath.Api
dotnet ef migrations script --project src/MomentPath.Infrastructure --startup-project src/MomentPath.Api
```

- Applied so far: `20261125155647_InitialIdentitySchema`.
- The schema is **never** altered by hand, and `EnsureCreated` is not used anywhere: it produces
  a database with no migration history, which cannot then be migrated.
- Review the generated script before applying a migration to anything that holds real data.

## 5. On-device database (SQLite via Drift)

Separate from SQL Server and never a replacement for it. Schema version 1:

- **`app_settings`** — key/value device settings. Currently holds the API base URL override.
  Non-sensitive values only; authentication tokens will go to platform secure storage.
- **`outbox_entries`** — the single shared queue for everything owed to the server: location
  batches, Moment creations, media uploads. Columns: unique `idempotency_key`, `operation_type`,
  `payload`, `attempt_count`, `status` (pending / inFlight / terminal), `created_at`,
  `next_attempt_at`, `last_error_code`.

Two rules this table exists to enforce: a retry can never duplicate server state, because the
idempotency key is generated once and reused; and queued data is never silently dropped, because
a permanent failure moves to `terminal` and is retained for reporting rather than deleted. Only
`last_error_code` is persisted, never an error message, so nothing sensitive from a server
response is written to disk.
