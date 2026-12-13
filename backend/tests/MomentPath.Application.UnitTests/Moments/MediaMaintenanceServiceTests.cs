using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MomentPath.Application.Moments;
using MomentPath.Domain.Moments;

namespace MomentPath.Application.UnitTests.Moments;

/// <summary>
/// Tests for the two passes that reconcile stored media against the rows describing it (I-37).
/// </summary>
/// <remarks>
/// <para>
/// Three of these are about refusing to act rather than about acting, and they are the ones to read
/// first: the sweep spares a file inside the grace period, spares everything when the database
/// claims no keys at all, and the stripping pass stops rather than looping on a file it cannot
/// clean. This is the only code in the product that deletes a file nobody asked it to, so what it
/// declines to do is more load-bearing than what it does.
/// </para>
/// <para>
/// The passes never see bytes - the storage is asked to strip a file and reports what came of it -
/// so the fake holds sizes and outcomes. The parsers are tested against real bytes in the
/// infrastructure suite.
/// </para>
/// </remarks>
public sealed class MediaMaintenanceServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeMediaMaintenance _media = new();
    private readonly FakeMediaMaintenanceStore _store = new();
    private readonly FakeTimeProvider _time = new(Now);
    private readonly MediaMaintenanceOptions _options = new();

    private MediaMaintenanceService Service => new(
        _store,
        _media,
        _time,
        Options.Create(_options),
        NullLogger<MediaMaintenanceService>.Instance);

    /// <summary>
    /// An asset as the migration left it: stored, but with no stripping stamp.
    /// </summary>
    /// <remarks>
    /// <strong>Reflection, because the domain deliberately offers no way to build one.</strong>
    /// Every asset created or replaced through <see cref="MomentAsset"/> is stamped, because the
    /// store is required to have stripped the bytes before it returns (D-70). An unstamped row can
    /// only come from one place - the migration that added the column to rows written before
    /// stripping existed - and that is exactly the state these tests have to reproduce. A factory
    /// on the domain for making one would be a way to write a row that lies about its file.
    /// </remarks>
    private MomentAsset UnstrippedPhoto(
        string storageKey,
        long byteSize = 40_960,
        MediaOrientation orientation = MediaOrientation.Normal,
        DateTimeOffset? storedAt = null)
    {
        var asset = MomentAsset.Create(
            Guid.CreateVersion7(),
            MomentMediaKind.Photo,
            storageKey,
            byteSize,
            null,
            MediaUploadVerdict.Free,
            orientation,
            storedAt ?? Now.AddMonths(-1));

        typeof(MomentAsset)
            .GetProperty(nameof(MomentAsset.MetadataStrippedAt), BindingFlags.Public | BindingFlags.Instance)!
            .SetValue(asset, null);

        _store.Assets.Add(asset);

        return asset;
    }

    [Fact]
    public async Task Strip_CleansTheBacklogAndStampsEveryRowItCleaned()
    {
        var first = UnstrippedPhoto("2026/01/02/a.jpg", 40_960, storedAt: Now.AddMonths(-3));
        var second = UnstrippedPhoto("2026/01/02/b.jpg", 20_480, storedAt: Now.AddMonths(-2));

        _media.PutStrippable("2026/01/02/a.jpg", 40_960, 32_768, MediaOrientation.Rotate90);
        _media.PutStrippable("2026/01/02/b.jpg", 20_480, 20_000);

        var result = await Service.StripStoredMediaAsync(CancellationToken.None);

        Assert.Equal(2, result.Examined);
        Assert.Equal(2, result.Stripped);
        Assert.Equal(8_192 + 480, result.BytesRemoved);
        Assert.True(result.Clean);

        Assert.Equal(Now, first.MetadataStrippedAt);
        Assert.Equal(MediaOrientation.Rotate90, first.Orientation);
        Assert.Equal(32_768, first.ByteSize);

        Assert.Equal(Now, second.MetadataStrippedAt);
    }

    [Fact]
    public async Task Strip_TakesTheOldestExposureFirst()
    {
        UnstrippedPhoto("2026/01/02/newer.jpg", storedAt: Now.AddDays(-1));
        UnstrippedPhoto("2026/01/02/oldest.jpg", storedAt: Now.AddYears(-1));

        _media.PutStrippable("2026/01/02/newer.jpg", 40_960, 40_000);
        _media.PutStrippable("2026/01/02/oldest.jpg", 40_960, 40_000);

        _options.StrippingBatchSize = 1;

        await Service.StripStoredMediaAsync(CancellationToken.None);

        // Oldest first, because a pass that is interrupted should have made progress on the
        // longest-standing exposure rather than on whatever happened to sort first.
        Assert.Equal("2026/01/02/oldest.jpg", _media.Restripped[0]);
    }

    [Fact]
    public async Task Strip_WorksThroughMoreThanOneBatch()
    {
        for (var index = 0; index < 5; index++)
        {
            var key = $"2026/01/02/{index}.jpg";

            UnstrippedPhoto(key, storedAt: Now.AddDays(-index));
            _media.PutStrippable(key, 40_960, 40_000);
        }

        _options.StrippingBatchSize = 2;

        var result = await Service.StripStoredMediaAsync(CancellationToken.None);

        Assert.Equal(5, result.Stripped);

        // Three batches of work plus the empty one that ends it, and a commit per batch rather
        // than one at the end: a long backlog whose progress is only recorded on the run that
        // manages to finish is a backlog that never visibly shrinks.
        Assert.Equal(4, _store.ListCalls);
        Assert.Equal(3, _store.SaveCount);
    }

    [Fact]
    public async Task Strip_LeavesAFileItCannotParseUnstamped()
    {
        var asset = UnstrippedPhoto("2026/01/02/broken.jpg");

        _media.Put("2026/01/02/broken.jpg", new FakeMediaMaintenance.FakeFile(
            40_960,
            DateTimeOffset.UnixEpoch,
            40_960,
            MediaOrientation.Normal,
            Unparseable: true));

        var result = await Service.StripStoredMediaAsync(CancellationToken.None);

        Assert.Equal(1, result.Unreadable);
        Assert.Equal(0, result.Stripped);
        Assert.False(result.Clean);

        // The important half: it is still null. Stamping it to stop the log repeating would be
        // recording that a file had been cleaned when it still carries whatever the camera wrote.
        Assert.Null(asset.MetadataStrippedAt);
    }

    [Fact]
    public async Task Strip_TerminatesWhenNothingInTheBacklogCanBeCleaned()
    {
        // A row that cannot be stripped stays unstamped, so it stays outstanding, so it stays
        // oldest. Before the cursor existed, asking repeatedly for "the oldest outstanding rows"
        // read this same batch until the process died.
        for (var index = 0; index < 3; index++)
        {
            var key = $"2026/01/02/broken-{index}.jpg";

            UnstrippedPhoto(key, storedAt: Now.AddDays(-index));
            _media.Put(key, new FakeMediaMaintenance.FakeFile(
                40_960,
                DateTimeOffset.UnixEpoch,
                40_960,
                MediaOrientation.Normal,
                Unparseable: true));
        }

        _options.StrippingBatchSize = 3;

        var result = await Service.StripStoredMediaAsync(CancellationToken.None);

        Assert.Equal(3, result.Examined);
        Assert.Equal(3, result.Unreadable);

        // Each file was attempted once and once only.
        Assert.Equal(3, _media.Restripped.Count);
    }

    [Fact]
    public async Task Strip_IsNotBlockedByAnEarlierBatchItCannotCleanAtAll()
    {
        // **This is the one the integration suite found.** A full batch of rows pointing at files
        // that are not there - which is what a test database holding rows from previous runs looks
        // like, and what a restore or a lost volume looks like in production - sat at the head of
        // the queue and hid everything behind it. The clean row was never reached.
        for (var index = 0; index < 2; index++)
        {
            UnstrippedPhoto($"2026/01/02/gone-{index}.jpg", storedAt: Now.AddYears(-1).AddDays(index));
        }

        UnstrippedPhoto("2026/01/02/strippable.jpg", storedAt: Now.AddDays(-1));
        _media.PutStrippable("2026/01/02/strippable.jpg", 40_960, 32_768, MediaOrientation.Rotate180);

        _options.StrippingBatchSize = 2;

        var result = await Service.StripStoredMediaAsync(CancellationToken.None);

        Assert.Equal(2, result.Missing);
        Assert.Equal(1, result.Stripped);
        Assert.Equal(3, result.Examined);
    }

    [Fact]
    public async Task Strip_AttemptsEveryOutstandingRowExactlyOncePerPass()
    {
        // The cursor moves before anything can fail, so a row is passed whatever its outcome. The
        // cost of an unfixable row is therefore one attempt per pass rather than a pass that never
        // ends.
        UnstrippedPhoto("2026/01/02/a.jpg", storedAt: Now.AddDays(-3));
        UnstrippedPhoto("2026/01/02/b.jpg", storedAt: Now.AddDays(-2));

        _media.PutStrippable("2026/01/02/a.jpg", 40_960, 40_000);

        await Service.StripStoredMediaAsync(CancellationToken.None);

        Assert.Equal(["2026/01/02/a.jpg", "2026/01/02/b.jpg"], _media.Restripped);
    }

    [Fact]
    public async Task Strip_ReportsARowPointingAtNothingWithoutStampingIt()
    {
        var asset = UnstrippedPhoto("2026/01/02/gone.jpg");

        // Nothing is put on the storage, so the file is simply not there. The exact inverse of an
        // orphan, and a real state rather than a failure.
        var result = await Service.StripStoredMediaAsync(CancellationToken.None);

        Assert.Equal(1, result.Missing);
        Assert.Equal(0, result.Stripped);
        Assert.Null(asset.MetadataStrippedAt);
    }

    [Fact]
    public async Task Strip_DoesNothingWhenThereIsNoBacklog()
    {
        var result = await Service.StripStoredMediaAsync(CancellationToken.None);

        Assert.Equal(0, result.Examined);
        Assert.True(result.Clean);
        Assert.Empty(_media.Restripped);
    }

    [Fact]
    public async Task Sweep_DeletesAFileNoRowPointsAt()
    {
        UnstrippedPhoto("2026/01/02/kept.jpg");

        _media.PutStrippable("2026/01/02/kept.jpg", 2_048, 2_048);
        _media.PutStrippable(
            "2026/01/02/orphan.jpg",
            4_096,
            4_096,
            writtenAt: Now.AddDays(-1));

        var result = await Service.SweepOrphansAsync(CancellationToken.None);

        Assert.Equal(2, result.FilesSeen);
        Assert.Equal(1, result.Deleted);
        Assert.Equal(4_096, result.BytesFreed);
        Assert.Equal(["2026/01/02/orphan.jpg"], _media.Deleted);
        Assert.True(_media.Contains("2026/01/02/kept.jpg"));
    }

    [Fact]
    public async Task Sweep_SparesAFileYoungerThanTheGracePeriod()
    {
        UnstrippedPhoto("2026/01/02/kept.jpg");
        _media.PutStrippable("2026/01/02/kept.jpg", 2_048, 2_048);

        // A file written a minute ago with no row is almost certainly an upload whose row has not
        // committed yet: the file is written first, deliberately, because the reverse would be a
        // row promising bytes nobody wrote (D-63). Without the age test this sweep would
        // eventually delete somebody's photograph mid-upload.
        _media.PutStrippable(
            "2026/01/02/in-flight.jpg",
            4_096,
            4_096,
            writtenAt: Now.AddMinutes(-1));

        var result = await Service.SweepOrphansAsync(CancellationToken.None);

        Assert.Equal(1, result.TooYoungToJudge);
        Assert.Equal(0, result.Deleted);
        Assert.Empty(_media.Deleted);
    }

    [Fact]
    public async Task Sweep_DeletesTheFileExactlyAtTheEdgeOfTheGracePeriod()
    {
        UnstrippedPhoto("2026/01/02/kept.jpg");
        _media.PutStrippable("2026/01/02/kept.jpg", 2_048, 2_048);

        // Tested at the boundary in both directions, because the boundary is the whole mechanism.
        _media.PutStrippable(
            "2026/01/02/old.jpg",
            4_096,
            4_096,
            writtenAt: Now - _options.OrphanGracePeriod);

        var result = await Service.SweepOrphansAsync(CancellationToken.None);

        Assert.Equal(1, result.Deleted);
    }

    [Fact]
    public async Task Sweep_DeletesAStrayRewriteLeftByAProcessThatDiedMidStrip()
    {
        UnstrippedPhoto("2026/01/02/photo.jpg");
        _media.PutStrippable("2026/01/02/photo.jpg", 2_048, 2_048);

        // A `.clean` file is what a photograph is rewritten under before it is moved over the
        // original. It is not a storage key, so no row can point at it, so the ordinary orphan rule
        // catches it with no special case - which is why there is no special case.
        _media.PutStrippable(
            "2026/01/02/photo.jpg.clean",
            2_048,
            2_048,
            writtenAt: Now.AddDays(-2));

        var result = await Service.SweepOrphansAsync(CancellationToken.None);

        Assert.Equal(["2026/01/02/photo.jpg.clean"], _media.Deleted);
        Assert.Equal(1, result.Deleted);
    }

    [Fact]
    public async Task Sweep_DeletesNothingWhenNoRowReferencesAnyFileAtAll()
    {
        // From here, "no row points at any file" reads two ways: a product with no media in it, or
        // a database that answered wrongly. One of those two readings ends with every photograph in
        // the product deleted, so neither is acted on.
        _media.PutStrippable("2026/01/02/a.jpg", 2_048, 2_048, writtenAt: Now.AddYears(-1));
        _media.PutStrippable("2026/01/02/b.jpg", 2_048, 2_048, writtenAt: Now.AddYears(-1));

        var result = await Service.SweepOrphansAsync(CancellationToken.None);

        Assert.Equal(2, result.FilesSeen);
        Assert.Equal(0, result.Deleted);
        Assert.Empty(_media.Deleted);
    }

    [Fact]
    public async Task Sweep_MatchesAKeyWithoutRegardToCase()
    {
        // The comparison decides whether a file is deleted, and on Windows a case difference the
        // disk considers the same file would otherwise read as an orphan.
        UnstrippedPhoto("2026/01/02/Mixed.JPG");
        _media.PutStrippable("2026/01/02/mixed.jpg", 2_048, 2_048, writtenAt: Now.AddYears(-1));

        var result = await Service.SweepOrphansAsync(CancellationToken.None);

        Assert.Equal(0, result.Deleted);
        Assert.Empty(_media.Deleted);
    }

    [Fact]
    public async Task Sweep_LetsAStorageFailurePropagateRatherThanDeletingOnPartialInformation()
    {
        UnstrippedPhoto("2026/01/02/kept.jpg");
        _media.PutStrippable("2026/01/02/kept.jpg", 2_048, 2_048);
        _media.FailEnumeration = true;

        // The caller is a background service that logs and reschedules. Swallowing it here would
        // mean a sweep that walked half the storage reported success, and "half the storage" is
        // not a set anything should be deleted on the strength of.
        await Assert.ThrowsAsync<IOException>(
            () => Service.SweepOrphansAsync(CancellationToken.None));

        Assert.Empty(_media.Deleted);
    }
}
