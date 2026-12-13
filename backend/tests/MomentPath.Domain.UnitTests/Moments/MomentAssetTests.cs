using MomentPath.Domain.Common;
using MomentPath.Domain.Moments;

namespace MomentPath.Domain.UnitTests.Moments;

/// <summary>
/// Tests for the stored asset: the format whitelist, the size and duration bounds, and the
/// replacement rule.
/// </summary>
/// <remarks>
/// The duration check is M-03 and is the one limit a client could otherwise lie its way past, so
/// it is tested at the boundary in both directions. The storage-key checks are tripwires: the key
/// is server-generated today, and these are what will catch the day somebody adds an overload that
/// takes a filename from a request.
/// </remarks>
public sealed class MomentAssetTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    private static readonly Guid MomentId = Guid.CreateVersion7();

    private static MomentAsset Photo(string key = "2026/12/abc/one.jpg") =>
        MomentAsset.Create(
            MomentId,
            MomentMediaKind.Photo,
            key,
            2_048,
            null,
            MediaUploadVerdict.Free,
            MediaOrientation.Normal,
            Now);

    private static MomentAsset Video(TimeSpan? duration = null) =>
        MomentAsset.Create(
            MomentId,
            MomentMediaKind.Video,
            "2026/12/abc/one.mp4",
            2_048,
            duration ?? TimeSpan.FromSeconds(10),
            MediaUploadVerdict.RequiresAd,
            MediaOrientation.Normal,
            Now);

    [Fact]
    public void Create_DerivesTheContentTypeFromTheKind()
    {
        // Derived rather than stored, so a row can never claim a content type its kind
        // contradicts - and nothing a client sent ends up being served back as a header.
        Assert.Equal("image/jpeg", Photo().ContentType);
        Assert.Equal("video/mp4", Video().ContentType);
    }

    [Fact]
    public void Create_KeepsTheTierTheUploadWasChargedTo()
    {
        Assert.Equal(MediaUploadVerdict.Free, Photo().UploadTier);
        Assert.Equal(MediaUploadVerdict.RequiresAd, Video().UploadTier);
    }

    [Fact]
    public void Create_RefusesATierThatIsNotOneAnUploadCanHaveHappenedUnder()
    {
        // AtCapacity is a refusal, not a tier. An asset recording it would be an asset that was
        // never allowed to exist.
        Assert.Throws<DomainException>(() => MomentAsset.Create(
            MomentId,
            MomentMediaKind.Photo,
            "2026/12/abc/one.jpg",
            2_048,
            null,
            MediaUploadVerdict.AtCapacity,
            MediaOrientation.Normal,
            Now));
    }

    [Fact]
    public void Create_RefusesAPhotoCarryingADuration()
    {
        Assert.Throws<DomainException>(() => MomentAsset.Create(
            MomentId,
            MomentMediaKind.Photo,
            "2026/12/abc/one.jpg",
            2_048,
            TimeSpan.FromSeconds(3),
            MediaUploadVerdict.Free,
            MediaOrientation.Normal,
            Now));
    }

    [Fact]
    public void Create_RefusesAVideoWithNoDuration()
    {
        // Not defaulted to zero or waved through: an unknown duration means M-03 was not checked,
        // and a limit that is not checked is not a limit.
        Assert.Throws<DomainException>(() => MomentAsset.Create(
            MomentId,
            MomentMediaKind.Video,
            "2026/12/abc/one.mp4",
            2_048,
            null,
            MediaUploadVerdict.Free,
            MediaOrientation.Normal,
            Now));
    }

    [Fact]
    public void Create_AcceptsAVideoOfExactlyTheMaximumDuration()
    {
        var asset = Video(MomentLimits.MaxVideoDuration);

        Assert.Equal(MomentLimits.MaxVideoDuration, asset.Duration);
    }

    [Fact]
    public void Create_RefusesAVideoAMillisecondOverTheMaximum()
    {
        var exception = Assert.Throws<DomainException>(
            () => Video(MomentLimits.MaxVideoDuration + TimeSpan.FromMilliseconds(1)));

        Assert.Contains("15 seconds", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_RefusesAVideoOfNoLength()
    {
        Assert.Throws<DomainException>(() => Video(TimeSpan.Zero));
    }

    [Fact]
    public void Duration_SurvivesTheTripThroughMilliseconds()
    {
        var asset = Video(TimeSpan.FromMilliseconds(14_987));

        Assert.Equal(14_987, asset.DurationMilliseconds);
        Assert.Equal(TimeSpan.FromMilliseconds(14_987), asset.Duration);
    }

    [Fact]
    public void Create_RefusesAnEmptyFile()
    {
        Assert.Throws<DomainException>(() => MomentAsset.Create(
            MomentId,
            MomentMediaKind.Photo,
            "2026/12/abc/one.jpg",
            0,
            null,
            MediaUploadVerdict.Free,
            MediaOrientation.Normal,
            Now));
    }

    [Fact]
    public void Create_AppliesADifferentSizeCeilingToEachKind()
    {
        Assert.Equal(MomentLimits.MaxPhotoBytes, MomentAsset.MaxBytesFor(MomentMediaKind.Photo));
        Assert.Equal(MomentLimits.MaxVideoBytes, MomentAsset.MaxBytesFor(MomentMediaKind.Video));

        // A video-sized photo is refused even though the same byte count is fine for a video.
        Assert.Throws<DomainException>(() => MomentAsset.Create(
            MomentId,
            MomentMediaKind.Photo,
            "2026/12/abc/one.jpg",
            MomentLimits.MaxPhotoBytes + 1,
            null,
            MediaUploadVerdict.Free,
            MediaOrientation.Normal,
            Now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/2026/12/abc/one.jpg")]
    [InlineData("2026/../../windows/one.jpg")]
    [InlineData("2026\\12\\abc\\one.jpg")]
    [InlineData("C:/Moment_Files/one.jpg")]
    [InlineData("one.jpg:$DATA")]
    public void Create_RefusesAStorageKeyThatIsNotAPlainRelativePath(string key)
    {
        Assert.Throws<DomainException>(() => Photo(key));
    }

    [Fact]
    public void Replace_PointsAtTheNewBytesAndNamesTheOld()
    {
        var asset = Photo("2026/12/abc/one.jpg");
        var later = Now.AddMinutes(5);

        var displaced = asset.Replace(
            MomentMediaKind.Photo,
            "2026/12/abc/two.jpg",
            4_096,
            null,
            MediaUploadVerdict.RequiresAd,
            MediaOrientation.Rotate90,
            later);

        Assert.Equal("2026/12/abc/one.jpg", displaced);
        Assert.Equal("2026/12/abc/two.jpg", asset.StorageKey);

        // The replacement's own orientation, not the one it displaced. A swapped photograph was
        // taken with the phone held however it was held this time.
        Assert.Equal(MediaOrientation.Rotate90, asset.Orientation);
        Assert.Equal(4_096, asset.ByteSize);
        Assert.Equal(MediaUploadVerdict.RequiresAd, asset.UploadTier);
        Assert.Equal(later, asset.UpdatedAt);
        Assert.Equal(Now, asset.StoredAt);
    }

    [Fact]
    public void Replace_KeepsTheRowsIdentity()
    {
        var asset = Photo();
        var id = asset.Id;

        asset.Replace(
            MomentMediaKind.Photo,
            "2026/12/abc/two.jpg",
            4_096,
            null,
            MediaUploadVerdict.Free,
            MediaOrientation.Normal,
            Now);

        // The row is mutated rather than swapped, which is what keeps "one asset per Moment" true
        // at every instant instead of only between statements.
        Assert.Equal(id, asset.Id);
    }

    [Fact]
    public void Replace_RefusesToWriteOverTheFileItIsReplacing()
    {
        var asset = Photo("2026/12/abc/one.jpg");

        // A new name per stored file is what stops a half-written replacement landing on top of a
        // good photo.
        var exception = Assert.Throws<DomainException>(() => asset.Replace(
            MomentMediaKind.Photo,
            "2026/12/abc/one.jpg",
            4_096,
            null,
            MediaUploadVerdict.Free,
            MediaOrientation.Normal,
            Now));

        Assert.Contains("new key", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Replace_StillAppliesEverySizeAndDurationRule()
    {
        var asset = Photo();

        Assert.Throws<DomainException>(() => asset.Replace(
            MomentMediaKind.Video,
            "2026/12/abc/two.mp4",
            4_096,
            TimeSpan.FromMinutes(1),
            MediaUploadVerdict.Free,
            MediaOrientation.Normal,
            Now));

        Assert.Equal(MomentMediaKind.Photo, asset.Kind);
    }

    [Fact]
    public void Create_KeepsAPhotographsOrientation()
    {
        var asset = MomentAsset.Create(
            MomentId,
            MomentMediaKind.Photo,
            "2026/12/abc/one.jpg",
            2_048,
            null,
            MediaUploadVerdict.Free,
            MediaOrientation.Rotate270,
            Now);

        Assert.Equal(MediaOrientation.Rotate270, asset.Orientation);
    }

    [Fact]
    public void Create_RefusesAnOrientationOnAVideo()
    {
        // A video's rotation lives in its track's transformation matrix, which stripping metadata
        // never touches. Storing one here as well would create two places a video's rotation is
        // stated - one more than can be kept in agreement.
        Assert.Throws<DomainException>(() => MomentAsset.Create(
            MomentId,
            MomentMediaKind.Video,
            "2026/12/abc/one.mp4",
            2_048,
            TimeSpan.FromSeconds(8),
            MediaUploadVerdict.Free,
            MediaOrientation.Rotate90,
            Now));
    }

    [Fact]
    public void Create_RefusesSomethingThatIsNotAnOrientation()
    {
        Assert.Throws<DomainException>(() => MomentAsset.Create(
            MomentId,
            MomentMediaKind.Photo,
            "2026/12/abc/one.jpg",
            2_048,
            null,
            MediaUploadVerdict.Free,
            (MediaOrientation)42,
            Now));
    }
    [Fact]
    public void Create_StampsTheBytesAsStripped()
    {
        // The store is contractually required to have stripped before it returned (D-70), so a row
        // written now is a row whose file is clean. The stamp is what lets the backfill tell these
        // apart from the rows that predate stripping, which have no stamp at all (I-37).
        Assert.Equal(Now, Photo().MetadataStrippedAt);
    }

    [Fact]
    public void Replace_MovesTheStampToTheNewBytes()
    {
        var asset = Photo();
        var later = Now.AddHours(3);

        asset.Replace(
            MomentMediaKind.Photo,
            "2026/12/abc/two.jpg",
            4_096,
            null,
            MediaUploadVerdict.Free,
            MediaOrientation.Normal,
            later);

        // A different file, written under the same contract. Carrying the old stamp over would be
        // claiming the new bytes had been cleaned on the strength of the ones they displaced.
        Assert.Equal(later, asset.MetadataStrippedAt);
    }

    [Fact]
    public void RecordMetadataStripped_WritesTheNewSizeTheOrientationAndTheStamp()
    {
        var asset = MomentAsset.Create(
            MomentId,
            MomentMediaKind.Photo,
            "2026/12/abc/one.jpg",
            40_960,
            null,
            MediaUploadVerdict.Free,
            MediaOrientation.Normal,
            Now);

        var swept = Now.AddDays(2);

        asset.RecordMetadataStripped(32_768, MediaOrientation.Rotate90, swept);

        Assert.Equal(32_768, asset.ByteSize);
        Assert.Equal(MediaOrientation.Rotate90, asset.Orientation);
        Assert.Equal(swept, asset.MetadataStrippedAt);
    }

    [Fact]
    public void RecordMetadataStripped_DoesNotMoveUpdatedAt()
    {
        var asset = Photo();

        asset.RecordMetadataStripped(1_024, MediaOrientation.Rotate180, Now.AddDays(5));

        // UpdatedAt means "the user replaced the file", and a client compares against it to decide
        // whether what it holds is stale. A maintenance pass is not an edit, and marking every
        // Moment in the product as freshly updated on the day the pass ran would be a lie told to
        // every surface that reads the column.
        Assert.Equal(Now, asset.UpdatedAt);
    }

    [Fact]
    public void RecordMetadataStripped_NeverOverwritesAKnownOrientationWithNoRotation()
    {
        var asset = MomentAsset.Create(
            MomentId,
            MomentMediaKind.Photo,
            "2026/12/abc/one.jpg",
            2_048,
            null,
            MediaUploadVerdict.Free,
            MediaOrientation.Rotate270,
            Now);

        // This is the pass re-reading a file that was already stripped at ingest: there is no
        // metadata left in it, so it states nothing, and "nothing" comes back as Normal. Writing
        // that would turn a correctly recorded portrait photograph upright and show it on its side
        // - which is the exact regression stripping was built not to cause.
        asset.RecordMetadataStripped(2_048, MediaOrientation.Normal, Now.AddDays(1));

        Assert.Equal(MediaOrientation.Rotate270, asset.Orientation);
        Assert.Equal(Now.AddDays(1), asset.MetadataStrippedAt);
    }

    [Fact]
    public void RecordMetadataStripped_RefusesASizeTheCeilingDoesNotAllow()
    {
        var asset = Photo();

        // Re-validated rather than trusted. The whole point of this pass is that it is working on
        // files written before today's rules, so it is the last caller that should be believed.
        Assert.Throws<DomainException>(() =>
            asset.RecordMetadataStripped(
                MomentAsset.MaxBytesFor(MomentMediaKind.Photo) + 1,
                MediaOrientation.Normal,
                Now));
    }

    [Fact]
    public void RecordMetadataStripped_RefusesAnOrientationOnAVideo()
    {
        var video = Video();

        // A video's rotation is in its track matrix, so a pass claiming to have read one out of its
        // metadata has misunderstood something (D-70).
        Assert.Throws<DomainException>(() =>
            video.RecordMetadataStripped(2_048, MediaOrientation.Rotate90, Now));
    }
}
