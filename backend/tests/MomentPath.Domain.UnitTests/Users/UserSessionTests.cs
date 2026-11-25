using System.Security.Cryptography;
using MomentPath.Domain.Common;
using MomentPath.Domain.Users;

namespace MomentPath.Domain.UnitTests.Users;

public sealed class UserSessionTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    private static byte[] Hash(string token) =>
        SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));

    [Fact]
    public void Issue_StoresHashAndComputesExpiry()
    {
        var hash = Hash("refresh-token-value");

        var session = UserSession.Issue(Guid.CreateVersion7(), hash, "Pixel 8", Now, Lifetime);

        Assert.Equal(hash, session.RefreshTokenHash);
        Assert.Equal(UserSession.RefreshTokenHashLength, session.RefreshTokenHash.Length);
        Assert.Equal(Now.Add(Lifetime), session.ExpiresAt);
        Assert.Null(session.RevokedAt);
        Assert.Null(session.ReplacedBySessionId);
    }

    [Fact]
    public void Issue_RejectsHashOfWrongLength()
    {
        // Guards against someone storing the raw token, a truncated hash, or a different
        // algorithm's digest in the column reserved for SHA-256.
        var tooShort = new byte[16];

        var exception = Assert.Throws<DomainException>(
            () => UserSession.Issue(Guid.CreateVersion7(), tooShort, null, Now, Lifetime));

        Assert.Contains("SHA-256", exception.Message);
    }

    [Fact]
    public void Issue_RejectsMissingUser()
    {
        Assert.Throws<DomainException>(
            () => UserSession.Issue(Guid.Empty, Hash("t"), null, Now, Lifetime));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Issue_RejectsNonPositiveLifetime(int days)
    {
        Assert.Throws<DomainException>(() => UserSession.Issue(
            Guid.CreateVersion7(), Hash("t"), null, Now, TimeSpan.FromDays(days)));
    }

    [Fact]
    public void Issue_TruncatesOverlongDeviceLabel()
    {
        var label = new string('x', UserSession.DeviceLabelMaxLength + 20);

        var session = UserSession.Issue(
            Guid.CreateVersion7(), Hash("t"), label, Now, Lifetime);

        Assert.Equal(UserSession.DeviceLabelMaxLength, session.DeviceLabel!.Length);
    }

    [Fact]
    public void IsActiveAt_TrueWhileUnexpiredAndUntouched()
    {
        var session = UserSession.Issue(
            Guid.CreateVersion7(), Hash("t"), null, Now, Lifetime);

        Assert.True(session.IsActiveAt(Now.AddDays(1)));
    }

    [Fact]
    public void IsActiveAt_FalseOnceExpired()
    {
        var session = UserSession.Issue(
            Guid.CreateVersion7(), Hash("t"), null, Now, Lifetime);

        Assert.False(session.IsActiveAt(Now.Add(Lifetime)));
        Assert.False(session.IsActiveAt(Now.Add(Lifetime).AddTicks(1)));
    }

    [Fact]
    public void Revoke_DeactivatesAndIsIdempotent()
    {
        var session = UserSession.Issue(
            Guid.CreateVersion7(), Hash("t"), null, Now, Lifetime);

        session.Revoke(Now.AddHours(1));
        session.Revoke(Now.AddHours(5));

        Assert.Equal(Now.AddHours(1), session.RevokedAt);
        Assert.False(session.IsActiveAt(Now.AddHours(2)));
    }

    [Fact]
    public void MarkReplacedBy_RotatesAndDeactivates()
    {
        var session = UserSession.Issue(
            Guid.CreateVersion7(), Hash("t"), null, Now, Lifetime);
        var replacementId = Guid.CreateVersion7();

        session.MarkReplacedBy(replacementId, Now.AddHours(1));

        Assert.Equal(replacementId, session.ReplacedBySessionId);
        Assert.Equal(Now.AddHours(1), session.RevokedAt);
        Assert.False(session.IsActiveAt(Now.AddHours(2)));
    }

    [Fact]
    public void MarkReplacedBy_RefusesSecondRotation_WhichIsTheReplaySignal()
    {
        var session = UserSession.Issue(
            Guid.CreateVersion7(), Hash("t"), null, Now, Lifetime);

        session.MarkReplacedBy(Guid.CreateVersion7(), Now.AddHours(1));

        var exception = Assert.Throws<DomainException>(
            () => session.MarkReplacedBy(Guid.CreateVersion7(), Now.AddHours(2)));

        Assert.Contains("replay", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MarkReplacedBy_RejectsSelfReplacement()
    {
        var session = UserSession.Issue(
            Guid.CreateVersion7(), Hash("t"), null, Now, Lifetime);

        Assert.Throws<DomainException>(() => session.MarkReplacedBy(session.Id, Now));
    }

    [Fact]
    public void MarkReplacedBy_RejectsEmptyReplacement()
    {
        var session = UserSession.Issue(
            Guid.CreateVersion7(), Hash("t"), null, Now, Lifetime);

        Assert.Throws<DomainException>(() => session.MarkReplacedBy(Guid.Empty, Now));
    }
}
