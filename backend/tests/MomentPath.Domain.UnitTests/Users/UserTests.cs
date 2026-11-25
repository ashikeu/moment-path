using MomentPath.Domain.Common;
using MomentPath.Domain.Users;

namespace MomentPath.Domain.UnitTests.Users;

public sealed class UserTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_TrimsDisplayName()
    {
        var user = User.Create("  Bikash  ", "a@example.com", null, Now);

        Assert.Equal("Bikash", user.DisplayName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Create_RejectsMissingDisplayName(string? displayName)
    {
        var exception = Assert.Throws<DomainException>(
            () => User.Create(displayName!, null, null, Now));

        Assert.Contains("display name", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Create_TruncatesOverlongDisplayName()
    {
        var longName = new string('x', User.DisplayNameMaxLength + 50);

        var user = User.Create(longName, null, null, Now);

        Assert.Equal(User.DisplayNameMaxLength, user.DisplayName.Length);
    }

    [Fact]
    public void Create_RejectsOverlongEmail()
    {
        var longEmail = new string('x', User.EmailMaxLength + 1);

        Assert.Throws<DomainException>(() => User.Create("Bikash", longEmail, null, Now));
    }

    [Fact]
    public void Create_DropsOverlongAvatarRatherThanFailing()
    {
        var longUrl = new string('x', User.AvatarUrlMaxLength + 1);

        var user = User.Create("Bikash", null, longUrl, Now);

        Assert.Null(user.AvatarUrl);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_NormalisesBlankEmailToNull(string email)
    {
        var user = User.Create("Bikash", email, null, Now);

        Assert.Null(user.Email);
    }

    [Fact]
    public void Create_StartsActiveAndSeenAtCreation()
    {
        var user = User.Create("Bikash", null, null, Now);

        Assert.Equal(UserStatus.Active, user.Status);
        Assert.True(user.CanAuthenticate);
        Assert.Equal(Now, user.CreatedAt);
        Assert.Equal(Now, user.LastSeenAt);
    }

    [Fact]
    public void Create_ProducesSortableIdentifiers()
    {
        // Version 7 GUIDs are time-ordered, which keeps clustered index inserts sequential
        // instead of scattering them across pages.
        var first = User.Create("One", null, null, Now);
        var second = User.Create("Two", null, null, Now);

        Assert.NotEqual(Guid.Empty, first.Id);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(7, first.Id.Version);
    }

    [Fact]
    public void RecordSeen_MovesForwardOnly()
    {
        var user = User.Create("Bikash", null, null, Now);
        var later = Now.AddHours(2);

        user.RecordSeen(later);
        user.RecordSeen(Now.AddHours(-5));

        Assert.Equal(later, user.LastSeenAt);
    }

    [Fact]
    public void UpdateProfileFromProvider_RefreshesProviderOwnedFields()
    {
        var user = User.Create("Old Name", "old@example.com", null, Now);

        user.UpdateProfileFromProvider("New Name", "new@example.com", "https://cdn/a.png");

        Assert.Equal("New Name", user.DisplayName);
        Assert.Equal("new@example.com", user.Email);
        Assert.Equal("https://cdn/a.png", user.AvatarUrl);
    }

    [Fact]
    public void UpdateProfileFromProvider_KeepsExistingValuesWhenProviderSendsNothing()
    {
        var user = User.Create("Bikash", "a@example.com", "https://cdn/a.png", Now);

        user.UpdateProfileFromProvider("  ", null, null);

        Assert.Equal("Bikash", user.DisplayName);
        Assert.Equal("a@example.com", user.Email);
        Assert.Equal("https://cdn/a.png", user.AvatarUrl);
    }
}
