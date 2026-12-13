using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MomentPath.Application.Moments;
using MomentPath.Domain.Moments;
using MomentPath.Infrastructure.Media;

namespace MomentPath.Infrastructure.UnitTests.Media;

/// <summary>
/// Tests for the maintenance half of the media store, against a real directory (I-37).
/// </summary>
/// <remarks>
/// <para>
/// A real directory for the same reason the rest of this suite uses one: everything here is about
/// what is actually on a disk afterwards. Whether a stray rewrite is cleared, whether a walk
/// reports a path in the form a row would hold it, whether a second strip of the same file leaves
/// it alone - none of those can be shown against a fake filesystem.
/// </para>
/// <para>
/// <strong>The strip is driven by the real parsers over real bytes</strong>, which is the point of
/// testing it here rather than in the application suite: the pass upstream is told what came of a
/// file, and this is where that answer is actually produced.
/// </para>
/// </remarks>
public sealed class FileSystemMediaMaintenanceTests : IDisposable
{
    private static readonly DateTimeOffset ReceivedAt =
        new(2026, 12, 13, 10, 30, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "moment-path-maintenance-tests",
        Guid.CreateVersion7().ToString("N"));

    private FileSystemMediaStore CreateStore() =>
        new(
            Options.Create(new MediaStorageOptions { RootPath = _root }),
            NullLogger<FileSystemMediaStore>.Instance);

    /// <summary>Writes a file directly under the root, as a pre-stripping upload would have been.</summary>
    private string PlantFile(string relativeKey, byte[] bytes)
    {
        var path = Path.Combine(_root, relativeKey.Replace('/', Path.DirectorySeparatorChar));

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);

        return path;
    }

    private static void AssertAbsent(byte[] file, byte[] run) =>
        Assert.DoesNotContain(
            Enumerable.Range(0, Math.Max(0, file.Length - run.Length + 1)),
            start => file.AsSpan(start, run.Length).SequenceEqual(run));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Enumerate_ReportsNothingWhenNothingHasBeenStored()
    {
        // The root does not exist until something is written. Not an error, and deliberately not
        // created here: the write path makes the directories it needs.
        var files = await CreateStore().EnumerateAsync(CancellationToken.None).ToListAsync();

        Assert.Empty(files);
    }

    [Fact]
    public async Task Enumerate_ReportsThePathInTheFormARowHoldsIt()
    {
        var store = CreateStore();

        using var content = new MemoryStream(JpegBuilder.Whole(256));

        var stored = await store.SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None);

        var files = await store.EnumerateAsync(CancellationToken.None).ToListAsync();

        // The comparison that decides whether a file gets deleted is between this and a stored
        // key, so the two have to be the same string for the same file - forward slashes included.
        var found = Assert.Single(files);

        Assert.Equal(stored.StorageKey, found.StorageKey);
        Assert.Equal(stored.ByteSize, found.ByteSize);
    }

    [Fact]
    public async Task Enumerate_FindsAStrayRewriteLeftBesideAPhotograph()
    {
        PlantFile("2026/01/02/photo.jpg", JpegBuilder.Whole(128));
        PlantFile("2026/01/02/photo.jpg.clean", JpegBuilder.Whole(128));

        var files = await CreateStore().EnumerateAsync(CancellationToken.None).ToListAsync();

        // It is reported like any other file, and because its name is not a key any row holds, the
        // ordinary orphan rule is what removes it. No special case anywhere.
        Assert.Contains(files, file => file.StorageKey == "2026/01/02/photo.jpg.clean");
    }

    [Fact]
    public async Task Restrip_RemovesMetadataAndReportsTheOrientationItRescued()
    {
        var withExif = JpegBuilder.Whole(
            512,
            JpegBuilder.Concat(
                JpegBuilder.Jfif(),
                JpegBuilder.Exif(6)));

        var path = PlantFile("2026/01/02/old.jpg", withExif);

        // The state a row written before D-70 is in: the file still has everything the camera
        // wrote, and the orientation it states is nowhere in the database.
        Assert.Contains(JpegBuilder.PrivateMarker, File.ReadAllBytes(path));

        var result = await CreateStore().RestripAsync(
            MomentMediaKind.Photo,
            "2026/01/02/old.jpg",
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(MediaOrientation.Rotate90, result.OrientationFound);

        var onDisk = File.ReadAllBytes(path);

        AssertAbsent(onDisk, JpegBuilder.PrivateMarker);
        Assert.Equal(onDisk.Length, result.ByteSize);
        Assert.True(result.ByteSize < withExif.Length);
    }

    [Fact]
    public async Task Restrip_OfAFileThatWasAlreadyStrippedChangesNothingAndClaimsNoOrientation()
    {
        // The case that makes the pass safe to re-run, and the reason the domain refuses to write
        // a "Normal" back: a clean file states nothing, and nothing must not overwrite a known
        // orientation.
        var path = PlantFile("2026/01/02/clean.jpg", JpegBuilder.Whole(256));

        var before = File.ReadAllBytes(path);

        var result = await CreateStore().RestripAsync(
            MomentMediaKind.Photo,
            "2026/01/02/clean.jpg",
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(MediaOrientation.Normal, result.OrientationFound);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Restrip_ClearsALeftoverRewriteRatherThanFailingOnItForEver()
    {
        var path = PlantFile(
            "2026/01/02/photo.jpg",
            JpegBuilder.Whole(512, JpegBuilder.Exif(8)));

        // What a process that died mid-strip leaves behind. The rewrite is created with
        // FileMode.CreateNew, so without clearing this the retry fails on this one file for ever -
        // and the sweep that would eventually remove it runs after the strip, not before.
        var stray = PlantFile("2026/01/02/photo.jpg.clean", [0x00]);

        var result = await CreateStore().RestripAsync(
            MomentMediaKind.Photo,
            "2026/01/02/photo.jpg",
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(MediaOrientation.Rotate270, result.OrientationFound);
        Assert.False(File.Exists(stray));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Restrip_NeutralisesAVideosLocationWithoutMovingAByte()
    {
        var video = Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.Box("moov", Mp4Builder.Concat(
                Mp4Builder.MovieHeaderVersion0(1_000, 8_000),
                Mp4Builder.UserData())));

        var path = PlantFile("2026/01/02/old.mp4", video);

        var result = await CreateStore().RestripAsync(
            MomentMediaKind.Video,
            "2026/01/02/old.mp4",
            CancellationToken.None);

        Assert.NotNull(result);

        var onDisk = File.ReadAllBytes(path);

        AssertAbsent(onDisk, Mp4Builder.PrivateMarker);

        // The length is the whole trick: the sample tables locate every frame by absolute offset,
        // so a video that got shorter is a video that no longer plays (D-70).
        Assert.Equal(video.Length, onDisk.Length);
        Assert.Equal(video.Length, result.ByteSize);

        // And a video never carries an orientation, because its rotation is in the track matrix.
        Assert.Equal(MediaOrientation.Normal, result.OrientationFound);
    }

    [Fact]
    public async Task Restrip_ReportsAMissingFileAsNullRatherThanThrowing()
    {
        // A row pointing at bytes that are not there: the exact inverse of an orphan, and a real
        // state the pass has to report rather than crash on.
        var result = await CreateStore().RestripAsync(
            MomentMediaKind.Photo,
            "2026/01/02/never-existed.jpg",
            CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task Restrip_RefusesAFileItCannotTakeApartAndLeavesItExactlyAsItWas()
    {
        // A JPEG signature with nothing parseable behind it. It is refused rather than stored half
        // cleaned, which is the strict reading of M-06 - and the bytes are untouched, so the next
        // run sees the same file rather than a worse one.
        var bytes = JpegBuilder.Concat(JpegBuilder.Soi(), [0x01, 0x02, 0x03, 0x04]);
        var path = PlantFile("2026/01/02/broken.jpg", bytes);

        await Assert.ThrowsAsync<MediaUnreadableException>(() =>
            CreateStore().RestripAsync(
                MomentMediaKind.Photo,
                "2026/01/02/broken.jpg",
                CancellationToken.None));

        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task DeleteOrphan_RemovesTheFile()
    {
        var path = PlantFile("2026/01/02/orphan.jpg", JpegBuilder.Whole(128));

        await CreateStore().DeleteOrphanAsync("2026/01/02/orphan.jpg", CancellationToken.None);

        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task DeleteOrphan_OfSomethingAlreadyGoneIsNotAnError()
    {
        // Every caller of this is a sweep, and a sweep that throws because somebody deleted their
        // Moment a moment earlier is a sweep that abandons the rest of the storage.
        await CreateStore().DeleteOrphanAsync("2026/01/02/absent.jpg", CancellationToken.None);
    }

    [Theory]
    [InlineData("../outside.jpg")]
    [InlineData("2026/../../outside.jpg")]
    [InlineData("/rooted.jpg")]
    [InlineData("")]
    public async Task DeleteOrphan_RefusesAKeyThatDoesNotStayInsideTheRoot(string key)
    {
        // This matters more here than anywhere else in the store: it is the one deletion whose key
        // came from walking a disk rather than from a row, so it is the one that must not be
        // talked into resolving somewhere else.
        await Assert.ThrowsAsync<ArgumentException>(() =>
            CreateStore().DeleteOrphanAsync(key, CancellationToken.None));
    }
}
