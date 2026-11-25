using MomentPath.Domain.Common;
using MomentPath.Domain.Users;

namespace MomentPath.Domain.UnitTests.Users;

public sealed class ExternalIdentityTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_StoresProviderSubject()
    {
        var userId = Guid.CreateVersion7();

        var identity = ExternalIdentity.Create(
            userId, ExternalIdentityProvider.Google, "  117550000000000000000  ", Now);

        Assert.Equal(userId, identity.UserId);
        Assert.Equal(ExternalIdentityProvider.Google, identity.Provider);
        Assert.Equal("117550000000000000000", identity.Subject);
        Assert.Equal(Now, identity.CreatedAt);
        Assert.Equal(Now, identity.LastAuthenticatedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Create_RejectsMissingSubject(string? subject)
    {
        // Without a subject there is no identity at all: email must never be used as the
        // fallback key, because a Google account's email address can change.
        Assert.Throws<DomainException>(() => ExternalIdentity.Create(
            Guid.CreateVersion7(), ExternalIdentityProvider.Google, subject!, Now));
    }

    [Fact]
    public void Create_RejectsMissingUser()
    {
        Assert.Throws<DomainException>(() => ExternalIdentity.Create(
            Guid.Empty, ExternalIdentityProvider.Google, "subject", Now));
    }

    [Fact]
    public void Create_RejectsOverlongSubject()
    {
        var subject = new string('9', ExternalIdentity.SubjectMaxLength + 1);

        Assert.Throws<DomainException>(() => ExternalIdentity.Create(
            Guid.CreateVersion7(), ExternalIdentityProvider.Google, subject, Now));
    }

    [Fact]
    public void RecordAuthentication_MovesForwardOnly()
    {
        var identity = ExternalIdentity.Create(
            Guid.CreateVersion7(), ExternalIdentityProvider.Google, "subject", Now);
        var later = Now.AddDays(3);

        identity.RecordAuthentication(later);
        identity.RecordAuthentication(Now.AddDays(-1));

        Assert.Equal(later, identity.LastAuthenticatedAt);
    }
}
