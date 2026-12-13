using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MomentPath.Application.Moments;
using MomentPath.Domain.Moments;
using MomentPath.Infrastructure.Media;

namespace MomentPath.Infrastructure.UnitTests.Media;

/// <summary>
/// Tests for the filesystem media store, against a real directory.
/// </summary>
/// <remarks>
/// A real temporary directory rather than an abstraction over the filesystem, because almost
/// everything worth testing here is about what is left on disk: a refused upload leaving no file,
/// a key that cannot escape the root, a size ceiling applied while copying rather than afterwards.
/// A fake filesystem would make all of those pass without being true.
/// </remarks>
public sealed class FileSystemMediaStoreTests : IDisposable
{
    private static readonly DateTimeOffset ReceivedAt =
        new(2026, 12, 11, 10, 30, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "moment-path-media-tests",
        Guid.CreateVersion7().ToString("N"));

    private FileSystemMediaStore CreateStore() =>
        new(
            Options.Create(new MediaStorageOptions { RootPath = _root }),
            NullLogger<FileSystemMediaStore>.Instance);

    /// <summary>
    /// A complete JPEG of a given length, carrying no metadata.
    /// </summary>
    /// <remarks>
    /// <strong>This used to be three bytes and a buffer of zeroes, and that stopped being enough
    /// when the store started stripping metadata (M-06).</strong> A signature check only reads the
    /// first three bytes; a stripper has to take the whole file apart, and it refuses one it cannot
    /// - deliberately, because a file nobody could parse is a file nobody can promise to have
    /// cleaned. So the fixture is now a real marker sequence. It carries no metadata, which is what
    /// lets these tests go on asserting that the bytes written are the bytes that arrived.
    /// </remarks>
    private static byte[] Jpeg(int length = 64) => JpegBuilder.Whole(length);

    /// <summary>
    /// Asserts a byte run is nowhere in a file.
    /// </summary>
    /// <remarks>
    /// Stronger than checking that a named tag was cleared, and that is the point: it shows the
    /// whole segment went, including the parts nobody enumerated - the embedded thumbnail, the
    /// serial number, the second copy of the timestamp.
    /// </remarks>
    private static void AssertAbsent(byte[] file, byte[] run) =>
        Assert.True(
            file.AsSpan().IndexOf(run) < 0,
            "Those bytes were still in the stored file.");

    private string PathFor(string storageKey) =>
        Path.Combine(_root, storageKey.Replace('/', Path.DirectorySeparatorChar));

    private IEnumerable<string> EveryStoredFile() =>
        Directory.Exists(_root)
            ? Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
            : [];

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Save_WritesThePhotoAndReportsWhatItWrote()
    {
        using var content = new MemoryStream(Jpeg(1_234));

        var stored = await CreateStore().SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None);

        Assert.Equal(1_234, stored.ByteSize);
        Assert.Null(stored.Duration);
        Assert.True(File.Exists(PathFor(stored.StorageKey)));
    }

    [Fact]
    public async Task Save_ShardsByTheServersReceiptDateAndNamesTheFileItself()
    {
        using var content = new MemoryStream(Jpeg());

        var stored = await CreateStore().SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None);

        // D-61: every component is the server's - the date, the identifier and the extension.
        // There is no client string in the path, so there is nothing to escape.
        Assert.StartsWith("2026/12/11/", stored.StorageKey, StringComparison.Ordinal);
        Assert.EndsWith(".jpg", stored.StorageKey, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_UsesTheReceiptDateEvenWhenTheDeviceIsInAnotherTimeZone()
    {
        using var content = new MemoryStream(Jpeg());

        // The same instant, expressed six hours east. The shard must not move, or two requests at
        // one moment would land in two days depending on who was asking.
        var stored = await CreateStore().SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt.ToOffset(TimeSpan.FromHours(6)),
            CancellationToken.None);

        Assert.StartsWith("2026/12/11/", stored.StorageKey, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_NeverReusesAKey()
    {
        var store = CreateStore();
        var keys = new List<string>();

        for (var i = 0; i < 5; i++)
        {
            using var content = new MemoryStream(Jpeg());

            keys.Add((await store.SaveAsync(
                MomentMediaKind.Photo,
                content,
                ReceivedAt,
                CancellationToken.None)).StorageKey);
        }

        // The contract a replacement depends on: a new file never lands on the one it replaces.
        Assert.Equal(5, keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task Save_CountsTheBytesItselfRatherThanBelievingTheStream()
    {
        using var content = new MemoryStream(Jpeg(4_096));

        var stored = await CreateStore().SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None);

        Assert.Equal(4_096, stored.ByteSize);
        Assert.Equal(4_096, new FileInfo(PathFor(stored.StorageKey)).Length);
    }

    [Fact]
    public async Task Save_RefusesAPhotoOverTheCeilingAndLeavesNothingBehind()
    {
        using var content = new MemoryStream(Jpeg((int)MomentLimits.MaxPhotoBytes + 1));

        await Assert.ThrowsAsync<MediaTooLargeException>(() => CreateStore().SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None));

        Assert.Empty(EveryStoredFile());
    }

    [Fact]
    public async Task Save_StopsReadingAtTheCeilingRatherThanBufferingTheWholeUpload()
    {
        // A stream that would hand over a gigabyte if asked. The refusal must come from the count
        // reaching the ceiling, not from the upload ending, or an oversized upload is a memory
        // problem rather than a refusal.
        using var content = new EndlessJpegStream();

        await Assert.ThrowsAsync<MediaTooLargeException>(() => CreateStore().SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None));

        // A loose bound on purpose: the copy buffer is rented from a pool, which may hand back a
        // larger array than was asked for. What it proves is that the read stopped near the
        // ceiling rather than draining a stream that never ends.
        Assert.True(content.BytesRead <= MomentLimits.MaxPhotoBytes + 1_048_576);
        Assert.Empty(EveryStoredFile());
    }

    [Fact]
    public async Task Save_AppliesTheVideoCeilingToVideosAndThePhotoCeilingToPhotos()
    {
        // A file that is fine as a video and refused as a photo, which is the point of having two
        // ceilings rather than one.
        var length = (int)MomentLimits.MaxPhotoBytes + 1_024;

        using var asPhoto = new MemoryStream(Jpeg(length));

        await Assert.ThrowsAsync<MediaTooLargeException>(() => CreateStore().SaveAsync(
            MomentMediaKind.Photo,
            asPhoto,
            ReceivedAt,
            CancellationToken.None));

        using var asVideo = new MemoryStream(Mp4Builder.Concat(
            Mp4Builder.WithDuration(1_000, 14_000),
            new byte[length]));

        var stored = await CreateStore().SaveAsync(
            MomentMediaKind.Video,
            asVideo,
            ReceivedAt,
            CancellationToken.None);

        Assert.True(stored.ByteSize > MomentLimits.MaxPhotoBytes);
    }

    [Fact]
    public async Task Save_RefusesAnEmptyUpload()
    {
        using var content = new MemoryStream([]);

        await Assert.ThrowsAsync<MediaUnreadableException>(() => CreateStore().SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None));

        Assert.Empty(EveryStoredFile());
    }

    [Fact]
    public async Task Save_RefusesBytesThatAreNotTheFormatTheyWereDeclaredAs()
    {
        // A PNG, declared as a photo. The whitelist checks a declaration; this checks the
        // content, and a product that only does the first stores whatever anybody sends under
        // whichever name they prefer.
        using var content = new MemoryStream([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        await Assert.ThrowsAsync<MediaUnreadableException>(() => CreateStore().SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None));

        Assert.Empty(EveryStoredFile());
    }

    [Fact]
    public async Task Save_RefusesAVideoThatIsNotAnMp4()
    {
        using var content = new MemoryStream(Jpeg(256));

        await Assert.ThrowsAsync<MediaUnreadableException>(() => CreateStore().SaveAsync(
            MomentMediaKind.Video,
            content,
            ReceivedAt,
            CancellationToken.None));

        Assert.Empty(EveryStoredFile());
    }

    [Fact]
    public async Task Save_ReadsAVideosDurationFromTheFile()
    {
        using var content = new MemoryStream(Mp4Builder.WithDuration(1_000, 14_500));

        var stored = await CreateStore().SaveAsync(
            MomentMediaKind.Video,
            content,
            ReceivedAt,
            CancellationToken.None);

        // M-03 is enforced on this number, so it has to come from here and not from a request.
        Assert.Equal(14.5, stored.Duration!.Value.TotalSeconds, 3);
        Assert.EndsWith(".mp4", stored.StorageKey, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_RefusesAnMp4ThatDoesNotStateItsLength()
    {
        // Refused rather than stored with an unknown duration: a video nobody could measure
        // cannot be held to the 15-second limit, which makes it a hole rather than a video.
        using var content = new MemoryStream(Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.Box("mdat", new byte[128])));

        await Assert.ThrowsAsync<MediaUnreadableException>(() => CreateStore().SaveAsync(
            MomentMediaKind.Video,
            content,
            ReceivedAt,
            CancellationToken.None));

        Assert.Empty(EveryStoredFile());
    }

    [Fact]
    public async Task Save_StoresAnOverLongVideoAndLeavesTheRefusalToTheCaller()
    {
        // The 15-second limit is not applied here, on purpose: this class measures, and the
        // service decides and then deletes (D-63). An ad is never spent on a file that is then
        // refused, and that ordering only works if measuring is separate from judging.
        using var content = new MemoryStream(Mp4Builder.WithDuration(1_000, 60_000));

        var stored = await CreateStore().SaveAsync(
            MomentMediaKind.Video,
            content,
            ReceivedAt,
            CancellationToken.None);

        Assert.Equal(60, stored.Duration!.Value.TotalSeconds, 3);
        Assert.Single(EveryStoredFile());
    }

    [Fact]
    public async Task OpenRead_ReturnsTheBytesThatWereWritten()
    {
        using var content = new MemoryStream(Jpeg(512));

        var store = CreateStore();

        var stored = await store.SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None);

        await using var read = await store.OpenReadAsync(
            stored.StorageKey,
            CancellationToken.None);

        Assert.NotNull(read);

        using var buffer = new MemoryStream();
        await read!.CopyToAsync(buffer, CancellationToken.None);

        Assert.Equal(512, buffer.Length);
    }

    [Fact]
    public async Task OpenRead_ReturnsNothingForAKeyThatIsNotThere()
    {
        Assert.Null(await CreateStore().OpenReadAsync(
            "2026/12/11/not-a-real-file.jpg",
            CancellationToken.None));
    }

    [Theory]
    [InlineData("../../../windows/win.ini")]
    [InlineData("2026/../../../etc/passwd")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("")]
    public async Task OpenRead_RefusesAKeyThatWouldLeaveTheRoot(string key)
    {
        // These keys cannot occur: every key is generated by this class. The check is here because
        // the cost of being wrong about that is arbitrary file access, and because a later caller -
        // a repair tool, a sweep, an import - may be less careful. It is applied to the resolved
        // path, which is the only form that cannot be talked around.
        Assert.Null(await CreateStore().OpenReadAsync(key, CancellationToken.None));
    }

    [Fact]
    public async Task Delete_RemovesTheFile()
    {
        using var content = new MemoryStream(Jpeg());

        var store = CreateStore();

        var stored = await store.SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None);

        await store.DeleteAsync(stored.StorageKey, CancellationToken.None);

        Assert.Empty(EveryStoredFile());
    }

    [Fact]
    public async Task Delete_OfSomethingAlreadyGoneIsNotAnError()
    {
        var store = CreateStore();

        // Every caller of this is a cleanup path, and a cleanup that throws because the tidying
        // was already done is worse than no cleanup at all.
        await store.DeleteAsync("2026/12/11/never-existed.jpg", CancellationToken.None);
        await store.DeleteAsync("1999/01/01/no-such-directory.jpg", CancellationToken.None);
    }

    [Fact]
    public async Task Delete_RefusesAKeyThatWouldLeaveTheRoot()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => CreateStore().DeleteAsync(
            "../../../something-important.txt",
            CancellationToken.None));
    }

    /// <summary>A stream of JPEG bytes that never ends, for testing the ceiling.</summary>
    private sealed class EndlessJpegStream : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => BytesRead;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (BytesRead == 0 && buffer.Length >= 3)
            {
                buffer[0] = 0xFF;
                buffer[1] = 0xD8;
                buffer[2] = 0xFF;
            }

            BytesRead += buffer.Length;

            return buffer.Length;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task Save_StripsAPhotographsMetadataBeforeItIsReachable()
    {
        var store = CreateStore();
        var withExif = JpegBuilder.Whole(0, JpegBuilder.Exif(6));

        using var content = new MemoryStream(withExif);

        var stored = await store.SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None);

        var onDisk = await File.ReadAllBytesAsync(PathFor(stored.StorageKey));

        // The end-to-end property of M-06, asserted against the disk rather than against a return
        // value: by the time anything can point at this file, the coordinate is not in it.
        AssertAbsent(onDisk, JpegBuilder.PrivateMarker);

        Assert.True(onDisk.Length < withExif.Length);
    }

    [Fact]
    public async Task Save_ReportsTheStrippedSizeRatherThanWhatArrived()
    {
        var store = CreateStore();
        var withExif = JpegBuilder.Whole(0, JpegBuilder.Exif(6));

        using var content = new MemoryStream(withExif);

        var stored = await store.SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None);

        // The size that matters is the one on the disk and on the wire, not the one the client
        // sent. A row holding the pre-strip size would be wrong about every photograph.
        Assert.Equal(new FileInfo(PathFor(stored.StorageKey)).Length, stored.ByteSize);
        Assert.True(stored.ByteSize < withExif.Length);
    }

    [Fact]
    public async Task Save_RescuesTheOrientationOutOfTheMetadataItDestroys()
    {
        var store = CreateStore();

        using var content = new MemoryStream(JpegBuilder.Whole(0, JpegBuilder.Exif(6)));

        var stored = await store.SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None);

        // Without this the stripping would be correct and every portrait photograph in the
        // product would be displayed on its side.
        Assert.Equal(MediaOrientation.Rotate90, stored.Orientation);
    }

    [Fact]
    public async Task Save_ReportsNoRotationForAPhotographThatSaidNothing()
    {
        var store = CreateStore();

        using var content = new MemoryStream(Jpeg());

        var stored = await store.SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None);

        Assert.Equal(MediaOrientation.Normal, stored.Orientation);
    }

    [Fact]
    public async Task Save_StripsAVideosLocationWithoutMovingAByte()
    {
        var store = CreateStore();
        var withLocation = Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.Box(
                "moov",
                Mp4Builder.Concat(
                    Mp4Builder.MovieHeaderVersion0(1_000, 10_000),
                    Mp4Builder.UserData())));

        using var content = new MemoryStream(withLocation);

        var stored = await store.SaveAsync(
            MomentMediaKind.Video,
            content,
            ReceivedAt,
            CancellationToken.None);

        var onDisk = await File.ReadAllBytesAsync(PathFor(stored.StorageKey));

        // A video carries the coordinate too, in a user-data atom most people do not know is
        // there. And the length is unchanged on purpose: the sample tables locate frames by
        // absolute offset, so shortening the file would produce a video that plays nothing.
        AssertAbsent(onDisk, Mp4Builder.PrivateMarker);

        Assert.Equal(withLocation.Length, onDisk.Length);
        Assert.Equal(withLocation.Length, stored.ByteSize);
        Assert.Equal(TimeSpan.FromSeconds(10), stored.Duration);
    }

    [Fact]
    public async Task Save_RefusesAPhotographItCannotTakeApart()
    {
        var store = CreateStore();

        // A JPEG signature and then nothing that parses. It passes the signature check and fails
        // the strip, which is the strict reading of M-06: a file whose metadata nobody could read
        // is not a file we can promise to have cleaned.
        using var content = new MemoryStream([0xFF, 0xD8, 0xFF, 0x11, 0x22, 0x33]);

        await Assert.ThrowsAsync<MediaUnreadableException>(() => store.SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None));

        // And it leaves nothing behind - neither the rejected upload nor the half-written clean
        // copy beside it.
        Assert.Empty(EveryStoredFile());
    }

    [Fact]
    public async Task Save_LeavesNoTemporaryFileBesideAPhotographItAccepted()
    {
        var store = CreateStore();

        using var content = new MemoryStream(JpegBuilder.Whole(0, JpegBuilder.Exif(3)));

        await store.SaveAsync(
            MomentMediaKind.Photo,
            content,
            ReceivedAt,
            CancellationToken.None);

        // The strip writes beside the original and moves over it, so a leftover `.clean` file
        // would be an orphan created by a success - the worst kind, because nothing reports it.
        Assert.Single(EveryStoredFile());
        Assert.DoesNotContain(EveryStoredFile(), path => path.EndsWith(".clean", StringComparison.Ordinal));
    }
}
