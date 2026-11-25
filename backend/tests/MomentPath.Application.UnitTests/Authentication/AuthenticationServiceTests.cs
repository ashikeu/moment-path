using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MomentPath.Application.Authentication;
using MomentPath.Domain.Users;
using MomentPath.Infrastructure.Authentication;

namespace MomentPath.Application.UnitTests.Authentication;

/// <summary>
/// Session lifecycle tests.
/// </summary>
/// <remarks>
/// The real <see cref="JwtTokenService"/> is used rather than a fake, because the hashing and
/// rotation behaviour under test is partly its responsibility: a faked token service could make
/// replay detection appear to work when it does not.
/// </remarks>
public sealed class AuthenticationServiceTests
{
    private const string GoogleSubject = "117550000000000000000";

    private readonly FakeGoogleIdTokenVerifier _verifier = new();
    private readonly FakeAuthenticationStore _store = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));

    private readonly JwtOptions _jwtOptions = new()
    {
        Issuer = "moment-path-api",
        Audience = "moment-path-app",
        SigningKey = "test-signing-key-that-is-long-enough-for-hmac-sha256",
        AccessTokenMinutes = 15,
        RefreshTokenDays = 30,
    };

    private AuthenticationService CreateService()
    {
        var options = Options.Create(_jwtOptions);

        return new AuthenticationService(
            _verifier,
            new JwtTokenService(options, _time),
            _store,
            _time,
            options,
            NullLogger<AuthenticationService>.Instance);
    }

    private void GoogleReturns(
        string subject = GoogleSubject,
        string? email = "user@example.com",
        string? name = "Test User",
        string? avatar = "https://cdn.example.com/a.png")
    {
        _verifier.Identity = new VerifiedGoogleIdentity(subject, email, name, avatar);
        _verifier.RejectWith = null;
    }

    // ---------------------------------------------------------------- first-time sign-in

    [Fact]
    public async Task FirstSignIn_CreatesTheAccountAndIssuesASession()
    {
        GoogleReturns();
        var service = CreateService();

        var result = await service.SignInWithGoogleAsync("id-token", "Pixel 8", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.True(result.Session!.IsNewAccount);
        Assert.Equal("Test User", result.Session.User.DisplayName);
        Assert.Equal("user@example.com", result.Session.User.Email);
        Assert.Single(_store.Users);
        Assert.Single(_store.Sessions);
    }

    [Fact]
    public async Task FirstSignIn_FallsBackToEmailWhenGoogleSendsNoName()
    {
        GoogleReturns(name: null);
        var service = CreateService();

        var result = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("user@example.com", result.Session!.User.DisplayName);
    }

    [Fact]
    public async Task FirstSignIn_StoresOnlyTheHashOfTheRefreshToken()
    {
        GoogleReturns();
        var service = CreateService();

        var result = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);

        var stored = _store.Sessions.Single();
        var plaintextBytes = System.Text.Encoding.UTF8.GetBytes(result.Session!.RefreshTokenValue);

        Assert.Equal(UserSession.RefreshTokenHashLength, stored.RefreshTokenHash.Length);
        Assert.False(
            stored.RefreshTokenHash.SequenceEqual(plaintextBytes),
            "The refresh token itself must never be stored.");
    }

    [Fact]
    public async Task FirstSignIn_IssuesAnAccessTokenThatExpiresOnSchedule()
    {
        GoogleReturns();
        var service = CreateService();

        var result = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);

        Assert.Equal(
            _time.GetUtcNow().AddMinutes(15),
            result.Session!.AccessToken.ExpiresAt);

        Assert.Equal(
            _time.GetUtcNow().AddDays(30),
            result.Session.RefreshTokenExpiresAt);
    }

    // ---------------------------------------------------------------- returning sign-in

    [Fact]
    public async Task ReturningSignIn_ReusesTheAccountRatherThanCreatingAnother()
    {
        GoogleReturns();
        var service = CreateService();

        var first = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);
        var second = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);

        Assert.True(first.Session!.IsNewAccount);
        Assert.False(second.Session!.IsNewAccount);
        Assert.Equal(first.Session.User.Id, second.Session.User.Id);
        Assert.Single(_store.Users);
    }

    [Fact]
    public async Task ReturningSignIn_RefreshesTheProfileFieldsGoogleOwns()
    {
        GoogleReturns(name: "Old Name", email: "old@example.com");
        var service = CreateService();
        await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);

        GoogleReturns(name: "New Name", email: "new@example.com", avatar: "https://cdn/new.png");
        var result = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);

        Assert.Equal("New Name", result.Session!.User.DisplayName);
        Assert.Equal("new@example.com", result.Session.User.Email);
        Assert.Equal("https://cdn/new.png", result.Session.User.AvatarUrl);
    }

    [Fact]
    public async Task ReturningSignIn_TreatsADifferentSubjectAsADifferentPerson()
    {
        GoogleReturns(subject: "subject-one", email: "shared@example.com");
        var service = CreateService();
        await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);

        // Same email address, different Google subject. Email is not identity, so this must
        // create a second account rather than hijacking the first.
        GoogleReturns(subject: "subject-two", email: "shared@example.com");
        var second = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);

        Assert.True(second.Session!.IsNewAccount);
        Assert.Equal(2, _store.Users.Count);
    }

    [Fact]
    public async Task FirstSignIn_LosingTheCreateRaceUsesTheExistingAccount()
    {
        GoogleReturns();
        var service = CreateService();

        var now = _time.GetUtcNow();
        var winnerUser = User.Create("Winner", "user@example.com", null, now);
        var winnerIdentity = ExternalIdentity.Create(
            winnerUser.Id, ExternalIdentityProvider.Google, GoogleSubject, now);

        _store.ConcurrentWinner = () => (winnerUser, winnerIdentity);

        var result = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.False(result.Session!.IsNewAccount);
        Assert.Equal(winnerUser.Id, result.Session.User.Id);
        Assert.Single(_store.Users);
    }

    // ---------------------------------------------------------------- rejected tokens

    [Theory]
    [InlineData(GoogleTokenRejection.Malformed)]
    [InlineData(GoogleTokenRejection.InvalidSignature)]
    [InlineData(GoogleTokenRejection.Expired)]
    [InlineData(GoogleTokenRejection.WrongAudience)]
    [InlineData(GoogleTokenRejection.WrongIssuer)]
    [InlineData(GoogleTokenRejection.MissingSubject)]
    [InlineData(GoogleTokenRejection.VerificationUnavailable)]
    public async Task SignIn_RejectsEveryKindOfBadToken(GoogleTokenRejection reason)
    {
        _verifier.RejectWith = reason;
        var service = CreateService();

        var result = await service.SignInWithGoogleAsync("bad-token", null, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(AuthFailureReason.InvalidGoogleToken, result.FailureReason);

        // Nothing is created or persisted for a rejected token.
        Assert.Empty(_store.Users);
        Assert.Empty(_store.Sessions);
        Assert.Equal(0, _store.SaveChangesCallCount);
    }

    [Fact]
    public async Task SignIn_RefusesASuspendedAccount()
    {
        var now = _time.GetUtcNow();
        var user = User.Create("Suspended", "s@example.com", null, now);
        var identity = ExternalIdentity.Create(
            user.Id, ExternalIdentityProvider.Google, GoogleSubject, now);

        // Forced by reflection: there is no suspension flow yet (that arrives with the account
        // lifecycle work in Phase 12), and inventing a domain method now would be unapproved
        // scope. The behaviour under test is that CanAuthenticate is honoured, not how a user
        // comes to be suspended.
        typeof(User).GetProperty(nameof(User.Status))!.SetValue(user, UserStatus.Suspended);

        _store.Seed(user, identity);
        GoogleReturns();

        var result = await CreateService().SignInWithGoogleAsync(
            "id-token", null, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(AuthFailureReason.AccountNotActive, result.FailureReason);
        Assert.Empty(_store.Sessions);
    }

    // ---------------------------------------------------------------- refresh and rotation

    [Fact]
    public async Task Refresh_RotatesToANewTokenAndInvalidatesTheOldOne()
    {
        GoogleReturns();
        var service = CreateService();
        var signIn = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);
        var originalRefresh = signIn.Session!.RefreshTokenValue;

        _time.Advance(TimeSpan.FromMinutes(20));

        var refreshed = await service.RefreshAsync(originalRefresh, null, CancellationToken.None);

        Assert.True(refreshed.Succeeded);
        Assert.NotEqual(originalRefresh, refreshed.Session!.RefreshTokenValue);
        Assert.NotEqual(signIn.Session.SessionId, refreshed.Session.SessionId);

        var oldSession = _store.Sessions.Single(s => s.Id == signIn.Session.SessionId);
        Assert.Equal(refreshed.Session.SessionId, oldSession.ReplacedBySessionId);
        Assert.NotNull(oldSession.RevokedAt);
    }

    [Fact]
    public async Task Refresh_RejectsAnUnknownToken()
    {
        var result = await CreateService().RefreshAsync(
            "not-a-real-refresh-token", null, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(AuthFailureReason.InvalidRefreshToken, result.FailureReason);
    }

    [Fact]
    public async Task Refresh_ReplayingARotatedTokenRevokesEverySession()
    {
        GoogleReturns();
        var service = CreateService();
        var signIn = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);
        var stolen = signIn.Session!.RefreshTokenValue;

        var rotated = await service.RefreshAsync(stolen, null, CancellationToken.None);
        Assert.True(rotated.Succeeded);

        // The attacker presents the token they captured before rotation.
        var replay = await service.RefreshAsync(stolen, null, CancellationToken.None);

        Assert.False(replay.Succeeded);
        Assert.Equal(AuthFailureReason.RefreshTokenReplayed, replay.FailureReason);

        // The legitimate client's newer session is revoked too. We cannot tell victim from
        // attacker, so the whole family goes and the user signs in again.
        Assert.All(_store.Sessions, session => Assert.NotNull(session.RevokedAt));

        var afterRevocation = await service.RefreshAsync(
            rotated.Session!.RefreshTokenValue, null, CancellationToken.None);

        Assert.False(afterRevocation.Succeeded);
        Assert.Equal(AuthFailureReason.SessionRevoked, afterRevocation.FailureReason);
    }

    [Fact]
    public async Task Refresh_RejectsAnExpiredSession()
    {
        GoogleReturns();
        var service = CreateService();
        var signIn = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);

        _time.Advance(TimeSpan.FromDays(31));

        var result = await service.RefreshAsync(
            signIn.Session!.RefreshTokenValue, null, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(AuthFailureReason.SessionExpired, result.FailureReason);
    }

    [Fact]
    public async Task Refresh_CarriesTheDeviceLabelForward()
    {
        GoogleReturns();
        var service = CreateService();
        var signIn = await service.SignInWithGoogleAsync("id-token", "Pixel 8", CancellationToken.None);

        var refreshed = await service.RefreshAsync(
            signIn.Session!.RefreshTokenValue, null, CancellationToken.None);

        var newSession = _store.Sessions.Single(s => s.Id == refreshed.Session!.SessionId);
        Assert.Equal("Pixel 8", newSession.DeviceLabel);
    }

    // ---------------------------------------------------------------- sign-out

    [Fact]
    public async Task SignOut_RevokesTheSessionSoRefreshStopsWorking()
    {
        GoogleReturns();
        var service = CreateService();
        var signIn = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);
        var refreshToken = signIn.Session!.RefreshTokenValue;

        await service.SignOutAsync(refreshToken, CancellationToken.None);

        var result = await service.RefreshAsync(refreshToken, null, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(AuthFailureReason.SessionRevoked, result.FailureReason);
    }

    [Fact]
    public async Task SignOut_IsSilentAboutUnknownTokens()
    {
        // Must not reveal whether a token existed: that would make sign-out an oracle for
        // testing captured refresh tokens.
        var service = CreateService();

        await service.SignOutAsync("never-issued", CancellationToken.None);

        Assert.Equal(0, _store.SaveChangesCallCount);
    }

    [Fact]
    public async Task SignOut_IsIdempotent()
    {
        GoogleReturns();
        var service = CreateService();
        var signIn = await service.SignInWithGoogleAsync("id-token", null, CancellationToken.None);

        await service.SignOutAsync(signIn.Session!.RefreshTokenValue, CancellationToken.None);
        await service.SignOutAsync(signIn.Session.RefreshTokenValue, CancellationToken.None);

        Assert.Single(_store.Sessions);
        Assert.NotNull(_store.Sessions.Single().RevokedAt);
    }

    [Fact]
    public async Task SignOut_LeavesOtherDevicesSignedIn()
    {
        GoogleReturns();
        var service = CreateService();

        var phone = await service.SignInWithGoogleAsync("id-token", "Phone", CancellationToken.None);
        var tablet = await service.SignInWithGoogleAsync("id-token", "Tablet", CancellationToken.None);

        await service.SignOutAsync(phone.Session!.RefreshTokenValue, CancellationToken.None);

        var tabletStillWorks = await service.RefreshAsync(
            tablet.Session!.RefreshTokenValue, null, CancellationToken.None);

        Assert.True(tabletStillWorks.Succeeded);
    }
}
