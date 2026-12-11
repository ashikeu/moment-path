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

    /// <summary>The first three bytes of every JPEG, which is what the store checks for.</summary>
    private static byte[] Jpeg(int length = 64)
    {
        var bytes = new byte[length];

        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        bytes[2] = 0xFF;

        return bytes;
    }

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
}
