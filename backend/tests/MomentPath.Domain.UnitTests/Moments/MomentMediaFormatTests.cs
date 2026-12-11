using MomentPath.Domain.Moments;

namespace MomentPath.Domain.UnitTests.Moments;

/// <summary>
/// Tests for the media whitelist.
/// </summary>
/// <remarks>
/// The list is short on purpose - every byte of media in this product comes from the app's own
/// camera (M-01, D-50) - so most of these assert refusals. The extension is asserted too, because
/// it becomes a real name on a real filesystem (D-53) and the only reason it is safe is that it
/// never comes from the request.
/// </remarks>
public sealed class MomentMediaFormatTests
{
    [Theory]
    [InlineData("image/jpeg", MomentMediaKind.Photo, "jpg")]
    [InlineData("video/mp4", MomentMediaKind.Video, "mp4")]
    [InlineData("IMAGE/JPEG", MomentMediaKind.Photo, "jpg")]
    [InlineData(" video/mp4 ", MomentMediaKind.Video, "mp4")]
    [InlineData("image/jpeg; charset=binary", MomentMediaKind.Photo, "jpg")]
    public void TryResolve_AcceptsWhatTheCameraProduces(
        string contentType,
        MomentMediaKind expectedKind,
        string expectedExtension)
    {
        Assert.True(MomentMediaFormat.TryResolve(contentType, out var kind, out var extension));
        Assert.Equal(expectedKind, kind);
        Assert.Equal(expectedExtension, extension);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("image/png")]
    [InlineData("image/heic")]
    [InlineData("image/gif")]
    [InlineData("image/svg+xml")]
    [InlineData("video/quicktime")]
    [InlineData("application/octet-stream")]
    [InlineData("text/html")]
    [InlineData("image/jpeg/../../x")]
    public void TryResolve_RefusesEverythingElse(string? contentType)
    {
        // Anything on this list arriving at the upload endpoint did not come from a capture, so
        // there is nothing to gain by accepting it and a file type to defend by not. image/svg+xml
        // is the sharpest case: an SVG is a document that can carry script.
        Assert.False(MomentMediaFormat.TryResolve(contentType, out _, out var extension));
        Assert.Equal(string.Empty, extension);
        Assert.False(MomentMediaFormat.IsAccepted(contentType));
    }

    [Theory]
    [InlineData(MomentMediaKind.Photo, "image/jpeg", "jpg")]
    [InlineData(MomentMediaKind.Video, "video/mp4", "mp4")]
    public void TheMappingIsTheSameInBothDirections(
        MomentMediaKind kind,
        string expectedContentType,
        string expectedExtension)
    {
        Assert.Equal(expectedContentType, MomentMediaFormat.ContentTypeFor(kind));
        Assert.Equal(expectedExtension, MomentMediaFormat.ExtensionFor(kind));

        Assert.True(MomentMediaFormat.TryResolve(expectedContentType, out var resolved, out _));
        Assert.Equal(kind, resolved);
    }

    [Fact]
    public void AnUnknownKindIsAProgrammingErrorRatherThanADefault()
    {
        // No fallback extension. A default here would write an unknown kind to disk under a name
        // that claimed it was something else.
        Assert.Throws<ArgumentOutOfRangeException>(
            () => MomentMediaFormat.ContentTypeFor((MomentMediaKind)99));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => MomentMediaFormat.ExtensionFor((MomentMediaKind)99));
    }
}
