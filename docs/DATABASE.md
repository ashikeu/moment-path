# Moment Path — Database

Last updated 2026-12-15 (Phase 8, part 8).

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

## 3. Schema as of Phase 5

Identity and session tables (Phase 1) plus the journey, raw location and tracking-gap tables
(Phase 3). Moment, media, privacy, relationship and entitlement tables are added by their own
approved phases, so the schema grows with verified requirements rather than being guessed in
advance.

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

### Journeys

| Column | Type | Notes |
|---|---|---|
| Id | uniqueidentifier | PK |
| UserId | uniqueidentifier | FK to Users, cascade delete |
| ClientJourneyId | nvarchar(64) | **the device-generated handle**, and what the API is addressed by |
| ProfileName | nvarchar(32) | which tracking profile was active |
| StartedAt | datetimeoffset | device clock, when the user pressed start |
| EndedAt | datetimeoffset | nullable; null while the journey is open |
| State | int | Recording = 1, Paused = 2, Completed = 3 |
| PointCount, AcceptedPointCount, GapCount | int | |
| DistanceMeters | float | running **approximation**, see below |
| LastAcceptedAt | datetimeoffset | nullable |
| LastAcceptedLatitude, LastAcceptedLongitude | float | nullable; the distance accumulator |
| CreatedAt, UpdatedAt | datetimeoffset | server clock |

Indexes: **UX_Journeys_UserId_ClientJourneyId (unique)**,
IX_Journeys_UserId_StartedAt (StartedAt descending).

The unique index is what makes the whole synchronisation path idempotent: the device may retry a
start it never received a response to, and two sync runs can be in flight at once.
Check-then-insert would create two journeys for one walk.

DistanceMeters counts only fixes that arrive in time order after the previous one. Points that
sync late, out of order, do not contribute. The authoritative route length is computed from the
raw points when the derived geometry tier is built, which is one of the reasons the raw tier is
append-only.

### RawLocationPoints

The append-only bottom tier of the approved three-tier location model (A-03). Nothing in the
application updates or deletes a row here.

| Column | Type | Notes |
|---|---|---|
| Id | uniqueidentifier | PK |
| JourneyId | uniqueidentifier | FK to Journeys, cascade delete |
| UserId | uniqueidentifier | plain indexed column, **no FK** - see below |
| ClientPointId | nvarchar(64) | the device identifier that makes sync idempotent |
| RecordedAt | datetimeoffset | the **device's** timestamp, never overwritten with server time |
| Latitude, Longitude | float | see below |
| AccuracyMeters | float | required |
| AltitudeMeters, SpeedMetersPerSecond, HeadingDegrees | float | nullable; absent when the platform reported none |
| IsMocked | bit | the platform flagged a mock provider |
| ExclusionReason | int | nullable; null means usable for route geometry |
| ReceivedAt | datetimeoffset | server clock, for diagnosing sync delay |

Indexes: **UX_RawLocationPoints_UserId_ClientPointId (unique)**,
IX_RawLocationPoints_JourneyId_RecordedAt, IX_RawLocationPoints_UserId.

Three choices worth stating plainly:

- **Coordinates are float, not decimal(9,6).** A-04 calls for decimal coordinate columns and
  that still holds for the derived and public tiers, where coordinates are filtered and
  compared. It is deliberately not applied here: decimal(9,6) would silently round every fix on
  the way in. The rounding is below GPS accuracy and therefore invisible, which is exactly what
  makes it the wrong default for the one table declared immutable.
- **UserId carries no foreign key.** A second cascade path to Users - one through Journeys and
  one direct - is something SQL Server refuses outright. The column is denormalised because the
  idempotency index is per user and every read is owner-scoped, so the owner has to be on the
  row rather than reachable only through a join. Deleting a user still removes these rows,
  through the journey.
- **An excluded fix is stored, not discarded**, with its original coordinates and timestamp.
  ExclusionReason records the judgement the device's quality pipeline reached without acting on
  it, which is what lets a route that looks wrong be explained afterwards.

### TrackingGaps

| Column | Type | Notes |
|---|---|---|
| Id | uniqueidentifier | PK |
| JourneyId | uniqueidentifier | FK to Journeys, cascade delete |
| UserId | uniqueidentifier | plain indexed column, no FK, same reason as above |
| ClientGapId | nvarchar(64) | device identifier |
| StartedAt | datetimeoffset | required |
| EndedAt | datetimeoffset | nullable; null while the gap is still open |
| Reason | int | Unknown = 0 ... NoFixAvailable = 6 |
| ReceivedAt | datetimeoffset | server clock |

Indexes: **UX_TrackingGaps_UserId_ClientGapId (unique)**,
IX_TrackingGaps_JourneyId_StartedAt, IX_TrackingGaps_UserId.

A gap is a **row, not an inference**, because the approved rules require gaps to be shown as gaps
and never bridged - and absent rows cannot be told apart from rows that have not synchronised
yet. A renderer joining the points either side of a missing hour would draw a line the user
never walked.

The unique index exists because a gap is normally reported twice: once when it opens and again
when it closes. The second report has to update the first rather than create a second gap over
the same minutes.

### MomentLocations

The place a user has captured at, and the allowance that belongs to it (D-49). It outlives every
Moment at it, because the free tier is spent once per place and never refills.

| Column | Type | Notes |
|---|---|---|
| Id | uniqueidentifier | PK |
| UserId | uniqueidentifier | FK to Users, cascade delete |
| Latitude, Longitude | float | the first capture that created the anchor. **Never re-centred** |
| GridCellKey | nvarchar(32) | a search hint, never a membership rule |
| FreeUploadsUsed | int | rises on the first 2 uploads here. **Never falls** |
| StoredMediaCount | int | rises on every upload, falls on every delete |
| PublicLatitude, PublicLongitude | decimal(6,3) | null until something here is made public. The approximated point Globe may show (A-02, D-72), and since part 7 the one figure the **owner** is also told about their own place (D-78) |
| PublicLocationPublishedAt | datetimeoffset | null, or when the public point was computed. Written once; a place never un-publishes (D-73), so these three are **set from null exactly once and never cleared** |
| IsNeverPublic | bit, not null, default 0 | the owner's standing refusal to let this place appear on Globe (D-84, option B, S-06). Checked at both publish doors and by the domain itself |
| CreatedAt, UpdatedAt | datetimeoffset | server clock |

Index: IX_MomentLocations_UserId_GridCellKey.

- **`IsNeverPublic` is the one column here that is not nullable and carries a default**, and the
  contrast with the three public columns above is deliberate. A null public coordinate means "this
  place has never published", which is a fact worth distinguishing. A null here would have only one
  honest reading - "nobody has said" - and that reading is identical to `false`: a place whose owner
  has never touched the control is a place that may publish. Writing it as `false` says so once, in
  the schema, rather than leaving every reader to decide what a null means about somebody's privacy.
  It is also what made the migration additive over every place already recorded.
- **Marking a place does not clear its published point**, and nothing ever will (D-73). What the
  mark achieves at a place that has already published is that Globe stops drawing it, because
  Globe's query is driven by public Moments and marking makes every Moment there `OnlyMe`. The
  coordinate stays on the row, and a later withdrawal re-uses it rather than computing a second
  offset around the same truth.

- **The index is not unique, deliberately.** One cell is about 111 m across, so it may legitimately
  hold two anchors more than 100 m apart. A unique index here would merge two different places into
  one allowance and charge an ad where a free upload was owed. Membership is decided by distance
  (D-49), and the cell only narrows the search to nine rows.
- **Coordinates are float** for the reason the raw tier gives (D-35): this is a recorded coordinate,
  and it is the centre of the circle that decides what a free upload is worth.
- **The public columns are `decimal(6,3)`, and the narrow type is a privacy control rather than a
  storage decision.** The value is approximate by construction and rounded to three places before
  it is stored, so a column that can hold a fourth place can only hold a mistake. Narrowed to
  exactly the scale the value has, an exact coordinate written here by some future mapping is
  rounded away by SQL Server instead of published: the wrong code still runs, and still does not
  leak. This is also A-03's division holding - `float` where a coordinate was recorded, fixed
  precision where it was derived.
- **Null means this place has never published, and that is load-bearing.** No default, and no
  backfill, ever: a point here is derived from the server secret, so backfilling would publish an
  approximation of every place the product has ever recorded, private ones included. Places get a
  public point one at a time, when something at them is made public.
- **The public point belongs to the place, not to the Moment** (D-72). Every Moment at one anchor
  publishes the same point, which is what stops an observer averaging many published points back to
  the true one. It is why these columns are on this table rather than beside each Moment.
- **Indexed from Phase 8 part 3, once the query existed to shape the index** (A-04).
  `IX_MomentLocations_PublicLatitude_PublicLongitude`, latitude first because that is the order
  Globe filters in, and filtered to `PublicLatitude IS NOT NULL` so it holds only places that have
  published rather than every anchor on record. Its partner on the other table is
  `IX_Moments_Visibility_CapturedAt`, filtered to public Moments.
- **The filters are worth more than the indexes.** Most Moments are private and most places have
  never published, so unfiltered versions of both would be mostly rows the public surface can never
  return - and would be paid for on every write to either table.
- **Part 8's capture-window filter needed no migration** (D-79), and the reason is a coincidence worth
  naming: `IX_Moments_Visibility_CapturedAt` was built for the Moment query's *ordering*, and leading
  on visibility and then capture time makes it a seek for a capture range as well. The media filter
  reaches `MomentAssets` through its existing unique index on `MomentId`. **No column, no index and no
  migration was added for filters** - which is also why the stored aggregate Globe will eventually need
  is still about the unfiltered whole-world count and not about these.
- **Still no `geography` column and no spatial index.** A rectangle over two decimal columns is a
  range seek, which these serve. Geography earns its place when the query stops being a rectangle: a
  radius, a distance ordering, a polygon. Three phases have now declined to add one.
- **The anchor does not move.** A re-centring anchor would let a sequence of captures each within
  100 m of the last walk one allowance down a street.

### Moments

One occasion at a place: text, one file, or both, and never neither (D-58).

| Column | Type | Notes |
|---|---|---|
| Id | uniqueidentifier | PK |
| UserId | uniqueidentifier | plain indexed column, **no FK** - same reason as RawLocationPoints |
| LocationId | uniqueidentifier | FK to MomentLocations, cascade delete |
| ClientMomentId | nvarchar(64) | the device identifier that makes capture idempotent |
| CapturedAt | datetimeoffset | the **device's** timestamp, never overwritten |
| ReceivedAt | datetimeoffset | server clock. The storage path is built from this (D-61) |
| Latitude, Longitude | float | exact, owner-only, never on a public contract (A-01) |
| AccuracyMeters | float | how much the coordinates are worth |
| IsMocked | bit | recorded, not acted on |
| Visibility | int | OnlyMe = 1, EarthMate = 2, Public = 3 |
| Text | nvarchar(max) | see below |
| TextGraphemeLength | int | the count the limit is expressed in (D-51, D-57) |
| CreatedAt, UpdatedAt | datetimeoffset | server clock |

Indexes: **UX_Moments_UserId_ClientMomentId (unique)**,
**UX_Moments_LocationId_CapturedAt (unique)**, IX_Moments_UserId_CapturedAt (descending).

- **Text is nvarchar(max), and the obvious choice would have been wrong.** The promised limit is
  2,000 **grapheme clusters**, and a grapheme can be many UTF-16 code units - 2,000 family emoji
  are over 40,000 of them. Any `nvarchar(n)` would be a second, invisible limit refusing text the
  stated rule allows, which is the failure D-51 exists to prevent, one layer further down. SQL
  Server still stores ordinary text inline and only pays for off-page storage when the text is
  pathological.
- **UX_Moments_LocationId_CapturedAt enforces D-49's duplicate rule in the database.** Two Moments
  at one anchor with the same capture instant are one capture sent twice. The service checks first,
  so a user gets a clear refusal rather than a constraint error; the index is what holds when two
  requests check at the same moment.
- **No soft-delete column and no public coordinate.** Nothing yet reads a deleted Moment, and a
  deleted-but-present row is how a deletion fails to propagate (M-07). A-02's approximated public
  coordinate is computed at publish time against a server secret and stored immutably - there is no
  public surface until Globe, so one computed now would be a value nothing can read derived from a
  secret nobody has chosen. Public Moments created before Globe exists need it backfilled, which is
  a migration rather than a redesign (D-58).

### MomentAssets

Where a Moment's photo or video is. **The bytes are never in SQL Server.**

| Column | Type | Notes |
|---|---|---|
| Id | uniqueidentifier | PK |
| MomentId | uniqueidentifier | FK to Moments, cascade delete, **unique** |
| Kind | int | Photo = 1, Video = 2 |
| StorageKey | nvarchar(256) | `{yyyy}/{MM}/{dd}/{fileId}.{ext}`, relative to the media root |
| ByteSize | bigint | counted by the server while writing, never read from a header |
| DurationMilliseconds | int | null for a photo; read from the MP4 container (D-60) |
| UploadTier | int | Free = 1 or RequiresAd = 2: which tier paid for this file |
| Orientation | int | EXIF's own numbering, 1-8, default 1 ("no rotation"); read out of the file's metadata before that metadata was destroyed (M-06) |
| MetadataStrippedAt | datetimeoffset NULL | When the stored bytes went through the stripper. **Null means never**, which is the backlog (D-71) |
| StoredAt, UpdatedAt | datetimeoffset | `UpdatedAt` moves when the file is replaced, and deliberately not when a maintenance pass strips it |

Indexes: **UX_MomentAssets_MomentId (unique)** and
**IX_MomentAssets_MetadataStrippedAt**, filtered to `MetadataStrippedAt IS NULL`.

- **One asset per Moment, enforced by the index** and not only by the navigation being singular
  (D-58). A replacement mutates this row rather than inserting a second one, so the constraint
  holds at every instant rather than only between statements.
- **ContentType is not a column.** It is derived from `Kind`, so a row cannot claim a content type
  its kind contradicts and nothing a client sent is served back as a header.
- **The cascade deletes the row, not the file.** A cascade cannot delete a file; the service deletes
  the bytes itself, after the commit (D-63). Arranging the code so that it looks as though the
  database might is how orphaned media accumulates.
- **Orientation is a column because the file no longer carries it.** Every stored photograph has
  had its metadata stripped on arrival (M-06, D-70), which takes the EXIF orientation tag out along
  with the GPS coordinate it sat beside. A phone camera does not rotate its pixels - it writes them
  in sensor order and records which way up it was held - so without this column every portrait
  photograph in the product would be served lying on its side. The numbers are EXIF's own 1-8 so the
  column can be compared against any original tag without a mapping table, and they are persisted
  and may never be renumbered.
- **It is always 1 for a video**, and the domain refuses anything else. A video's rotation lives in
  its track matrix inside `moov/trak/tkhd`, which is part of how the video decodes rather than a
  metadata tag, so stripping never removes it and storing it here would create a second place a
  video's rotation could be stated.
- **The default of 1 is for the rows that already existed.** Every asset written before stripping
  existed still has its EXIF inside the file, so its real orientation is in there rather than in
  this column. `MediaMaintenanceService` strips those files and writes back what it finds (D-71);
  the migration deliberately does not, because a migration should not be rewriting megabytes of
  media inside a transaction.
- **`MetadataStrippedAt` answers the one question the other columns cannot: has this file ever been
  cleaned?** A photograph that genuinely needs no rotation and a row written before stripping
  existed both read as `Orientation = 1`, so without this column "every stored file has had its
  metadata destroyed" is a claim nobody can check. Null is therefore meaningful rather than missing:
  it is the set the backfill has to find, which is why there is no default and why the index over it
  is filtered to the nulls - it holds only the backlog and empties as the pass works through it.
- **A file nobody could strip stays null for ever**, deliberately. Stamping it to stop the log
  repeating would record that a file had been cleaned while it still carries whatever the camera
  wrote.
- **`UpdatedAt` does not move when a pass strips a file.** It means "the user replaced the file" and
  is what a client compares against to decide whether what it holds is stale. Marking every Moment
  in the product as freshly updated on the day a maintenance pass ran would be a lie told to every
  surface that reads it.

### Not in this schema yet

No geography column and no spatial index. A-04 describes a persisted computed geography column
for spatial work, and it belongs to the phase that actually runs a spatial query - route
Globe, in Phase 8. An index nothing queries is speculative work.

**Phase 5 added three tables and one migration**, `20261211161306_MomentSchema`, applied to both
the development database and the test database. There is still no geography column and no spatial
index: the anchor lookup is an equality match on nine string keys against
`IX_MomentLocations_UserId_GridCellKey`, which is the entire reason the grid exists.

**Phase 4 added no tables, columns or migrations.** Journey visualisation reads the raw tier
through the existing `IX_RawLocationPoints_JourneyId_RecordedAt` index - which Phase 3 added for
exactly this read - and computes its geometry in memory (D-42). The derived tier having no storage
is a decision, not an omission: segments are a function of fixes and gaps that both keep arriving
after a journey is stopped, so a stored row would be stale the moment a late batch landed.

## 4. Migrations

- Migrations live in `MomentPath.Infrastructure/Persistence/Migrations`; the API project is the
  startup project.

```
dotnet ef migrations add <Name> --project src/MomentPath.Infrastructure --startup-project src/MomentPath.Api --output-dir Persistence/Migrations
dotnet ef database update   --project src/MomentPath.Infrastructure --startup-project src/MomentPath.Api
dotnet ef migrations script --project src/MomentPath.Infrastructure --startup-project src/MomentPath.Api
```

- Applied so far: `20261125155647_InitialIdentitySchema`, `20261126160402_TrackingSchema`.
- The schema is **never** altered by hand, and `EnsureCreated` is not used anywhere: it produces
  a database with no migration history, which cannot then be migrated.
- Review the generated script before applying a migration to anything that holds real data.

## 5. On-device database (SQLite via Drift)

Separate from SQL Server and never a replacement for it. **Schema version 6.**

| Version | Added | Phase |
|---|---|---|
| 1 | settings and the outbox, with integer timestamps | 1 |
| 2 | ISO-8601 text timestamps; the tracking tables | 3 |
| 3 | `captured_moments` | 5 |
| 4 | `media_orientation` | 5 |
| 5 | `public_latitude`, `public_longitude`, `public_published_at` | 8 (part 7) |
| 6 | `place_never_public` | 8 (part 16) |

**Every step from 3 onward is bounded below as well as above**, which is not a stylistic
preference. `createTable` builds a table from the class as it stands *today*, so the step that
creates `captured_moments` hands a device arriving from schema 1 or 2 every later column at once -
and an unbounded `addColumn` then adds a column that is already there, which SQLite refuses and
which fails the whole upgrade. Schema 4 shipped that bug and schema 5 was written with the bound
from the start; removing it fails five migration tests with `duplicate column name`.

**Schema 6 sprang the same trap a third time, in the test fixtures rather than the migration.** The
step itself was written with its bound; what broke was that every pre-schema-6 fixture is built by
today's `createTable` and therefore already held `place_never_public`, so the upgrade's `ADD COLUMN`
was a duplicate. The fixtures now drop it, as they already dropped the schema-5 columns, and the
lesson is written in both places.

- **`app_settings`** - key/value device settings. Holds the API base URL override and the
  selected tracking profile. Non-sensitive values only; authentication tokens live in platform
  secure storage.
- **`outbox_entries`** - the single shared queue for everything owed to the server: location
  batches, journey lifecycle operations, and later Moment creations and media uploads. Columns:
  unique `idempotency_key`, `operation_type`, `payload`, `attempt_count`, `status`
  (pending / inFlight / terminal), `created_at`, `next_attempt_at`, `last_error_code`.
- **`journeys`** - `client_journey_id` as the primary key, with the same counters as the server
  keeps. There is deliberately **no server id column**: a journey that has not synchronised yet
  is not a lesser journey, and a nullable server id would invite code that treats it as one.
- **`location_fixes`** - raw fixes exactly as sampled, keyed by `client_point_id`. Carries
  `exclusion_reason` (the device's own judgement), `is_queued` (handed to the outbox, which
  means queued for delivery and not delivered) and `server_rejection_reason` (the server
  accepted the batch but would not store this fix).
- **`tracking_gaps`** - `client_gap_id` as the primary key. `is_queued` is reset to false when a
  gap closes, so the close is sent as well as the open.
- **`captured_moments`** - `client_moment_id` as the primary key, the capture's own coordinate and
  accuracy, its visibility, text, media kind and local file path, `is_queued`, `synced_at`,
  `refusal_code`, `media_orientation`, the three published-point columns below (schema 5), and
  `place_never_public` (schema 6). There is no server id column, for the same reason `journeys` has
  none.

#### The three published-point columns

`public_latitude`, `public_longitude` and `public_published_at` hold **what Globe tells everybody
else** about this Moment's place: the approximated point the server derived from the exact
coordinate in the same row (A-02, D-72). All three are nullable and there is **no backfill**, because
the point is the server's to compute - the key is deliberately not on the device (D-73) - so a row
that has never had a server answer simply has no point, and the map draws no published circle rather
than a guess.

**They are the only columns `applyServerState` will not write as null.** Everything else there is set
from the server's answer including its nulls, because a caption or a file the owner deleted has to
come back as absent. A published point cannot be deleted - a place publishes once and never
un-publishes - so a silent server means "never published", and writing null would be this device
forgetting a disclosure that still stands. Both write-back paths use `Value.absent()`, and the DAO
tests hold the sequences that would otherwise lose it.

#### `place_never_public`, which is the same shape and the opposite rule

It caches a fact about the place, like the three above, and for the same reason: the device has no
place table, so a place is whatever its Moments say it is. `CapturedPlace.isNeverPublic` reads it as
set when **any** row at the place says so, which makes a row captured offline or stored before the
mark harmless.

**It is written in both directions, unlike the point.** A published point can only ever appear, so
absent-when-the-server-is-silent is the only safe reading of it. This mark can be withdrawn, so a
stale `true` left in place would hide a control the user has since given back to themselves. Null
from a caller means "no answer to write" - an older server, or a path that does not read the
response - and not `false`.

**It is also the one column on this table that holds a request before it holds an answer.** A
capture carries the mark the user chose, written at `enqueueCapture` time and sent when the outbox
drains, because the queue carries only the identifier (D-66). So between the save and the upload the
column is a claim rather than a fact, and the upload's answer overwrites it. Holding it
optimistically errs in the safe direction: the app withholds the Public control at a place it
believes is marked, and a capture that never reaches the server is a place nothing was published
from anyway.

Indexes are created explicitly, on both the fresh-install and the upgrade path so they provably
match: `idx_location_fixes_journey_recorded`, `idx_location_fixes_queued`,
`idx_tracking_gaps_journey_started`.

`PRAGMA foreign_keys = ON` is set in `beforeOpen`. Without it SQLite ignores the cascade declared
on the fix and gap tables, and deleting a journey would leave its points behind as unreachable
rows still occupying the device.

Two rules the outbox exists to enforce: a retry can never duplicate server state, because the
idempotency key is generated once and reused; and queued data is never silently dropped, because
a permanent failure moves to `terminal` and is retained for reporting rather than deleted. Only
`last_error_code` is persisted, never an error message, so nothing sensitive from a server
response is written to disk.

### Timestamps are stored as ISO-8601 text

`storeDateTimeAsText: true`, which is a data-integrity choice rather than a stylistic one.
Drift's default stores a datetime as `millisecondsSinceEpoch ~/ 1000` and returns a **local**
value:

- Sub-second precision is discarded. Fixes seven seconds apart on the accuracy-first profile are
  the finest data this app collects, and truncation is a silent loss in the one table declared
  append-only and exact.
- The UTC flag is lost on read. This is an app about travelling between places; a device whose
  time zone changes mid-journey would read back its own earlier fixes reinterpreted against a
  different offset.

### The schema 1 to 2 upgrade

Schema 1 wrote the two outbox timestamp columns as integers and schema 2 reads text, so the
upgrade rewrites them with `strftime` over `unixepoch` for any row whose `typeof` is still
`integer`, with an explicit `Z` suffix so the text is read back as UTC rather than reinterpreted
against the device's current offset.

In practice no device can hold such a row - nothing in Phase 1 or Phase 2 ever enqueued
anything, and Phase 3 is the first producer. That is an argument, not a guarantee, and the
approved rules forbid discarding queued data, so the conversion is written and tested rather
than assumed away. `test/data/local/schema_migration_test.dart` builds a real schema-1 database
file with a queued entry and a stored setting, opens it with the current code, and asserts that
both survive with the instant intact. Opening the database is what runs the migration, which is
why the schema-1 state has to be constructed underneath drift rather than through it.
