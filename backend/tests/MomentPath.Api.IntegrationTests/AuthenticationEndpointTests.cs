using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MomentPath.Application.Authentication;
using MomentPath.Contracts.Authentication;
using MomentPath.Contracts.Common;

namespace MomentPath.Api.IntegrationTests;

/// <summary>
/// End-to-end authentication tests against the real host and real SQL Server. Only Google's own
/// token verification is substituted; see <see cref="StubGoogleIdTokenVerifier"/>.
/// </summary>
[Collection(ApiIntegrationCollection.Name)]
public sealed class AuthenticationEndpointTests(MomentPathApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Every test uses a fresh Google subject, so the suite needs no teardown and tests cannot
    /// interfere with one another through shared account state.
    /// </summary>
    private static string NewSubject() => $"test-subject-{Guid.CreateVersion7():N}";

    private (HttpClient Client, string IdToken) ArrangeGoogleUser(
        string? email = null,
        string? name = "Integration User")
    {
        var idToken = $"stub-id-token-{Guid.CreateVersion7():N}";

        factory.GoogleVerifier.Accept(
            idToken,
            new VerifiedGoogleIdentity(
                NewSubject(),
                email ?? $"user-{Guid.CreateVersion7():N}@example.com",
                name,
                "https://cdn.example.com/avatar.png"));

        return (factory.CreateClient(), idToken);
    }

    private async Task<AuthSessionResponse> SignInAsync(
        HttpClient client,
        string idToken,
        string? deviceLabel = "Integration Test")
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/google",
            new GoogleSignInRequest { IdToken = idToken, DeviceLabel = deviceLabel });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var session = await response.Content.ReadFromJsonAsync<AuthSessionResponse>(JsonOptions);

        Assert.NotNull(session);

        return session;
    }

    // ---------------------------------------------------------------- sign-in

    [Fact]
    public async Task SignIn_CreatesAnAccountAndReturnsAUsableSession()
    {
        var (client, idToken) = ArrangeGoogleUser();

        var session = await SignInAsync(client, idToken);

        Assert.True(session.IsNewAccount);
        Assert.NotEqual(Guid.Empty, session.User.Id);
        Assert.False(string.IsNullOrWhiteSpace(session.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(session.RefreshToken));
        Assert.True(session.AccessTokenExpiresAt > DateTimeOffset.UtcNow);
        Assert.True(session.RefreshTokenExpiresAt > session.AccessTokenExpiresAt);
    }

    [Fact]
    public async Task SignIn_SecondTimeReusesTheSameAccount()
    {
        var (client, idToken) = ArrangeGoogleUser();

        var first = await SignInAsync(client, idToken);
        var second = await SignInAsync(client, idToken);

        Assert.True(first.IsNewAccount);
        Assert.False(second.IsNewAccount);
        Assert.Equal(first.User.Id, second.User.Id);
        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
    }

    [Fact]
    public async Task SignIn_RejectsATokenGoogleDoesNotVerify()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/google",
            new GoogleSignInRequest { IdToken = "a-token-that-was-never-issued" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.Unauthenticated, error.Error.Code);

        // The client is told only that authentication failed. Why it failed stays in the log.
        Assert.DoesNotContain("signature", error.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stub", error.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SignIn_RejectsAMissingIdTokenAsValidation()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/google",
            new GoogleSignInRequest { IdToken = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.ValidationFailed, error.Error.Code);
        Assert.NotNull(error.Error.Details);
        Assert.Contains(error.Error.Details!, detail => detail.Field == "idToken");
    }

    [Fact]
    public async Task SignIn_NeverEchoesTheIdTokenBack()
    {
        var (client, idToken) = ArrangeGoogleUser();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/google",
            new GoogleSignInRequest { IdToken = idToken });

        var body = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain(idToken, body);
    }

    // ---------------------------------------------------------------- authorized access

    [Fact]
    public async Task CurrentUser_RequiresAnAccessToken()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/users/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.Unauthenticated, error.Error.Code);
    }

    [Fact]
    public async Task CurrentUser_ReturnsTheOwnersProfile()
    {
        var (client, idToken) = ArrangeGoogleUser(name: "Profile Owner");
        var session = await SignInAsync(client, idToken);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", session.AccessToken);

        var response = await client.GetAsync("/api/v1/users/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var profile = await response.Content.ReadFromJsonAsync<UserProfileResponse>(JsonOptions);

        Assert.NotNull(profile);
        Assert.Equal(session.User.Id, profile.Id);
        Assert.Equal("Profile Owner", profile.DisplayName);
    }

    [Theory]
    [InlineData("not-a-jwt")]
    [InlineData("eyJhbGciOiJub25lIn0.eyJzdWIiOiIxMjMifQ.")]
    [InlineData("")]
    public async Task CurrentUser_RejectsAnUnusableBearerToken(string token)
    {
        using var client = factory.CreateClient();

        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"Bearer {token}");

        var response = await client.GetAsync("/api/v1/users/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CurrentUser_RejectsATokenSignedWithTheWrongKey()
    {
        // An unsigned or foreign-signed token must never be accepted, which is the failure mode
        // of hand-rolled JWT validation.
        using var client = factory.CreateClient();

        const string foreignToken =
            "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9." +
            "eyJzdWIiOiIwMTkzMDAwMC0wMDAwLTcwMDAtODAwMC0wMDAwMDAwMDAwMDAiLCJtcF9zaWQiOiIwMTkzMDAw" +
            "MC0wMDAwLTcwMDAtODAwMC0wMDAwMDAwMDAwMDEiLCJpc3MiOiJtb21lbnQtcGF0aC1hcGkiLCJhdWQiOiJt" +
            "b21lbnQtcGF0aC1hcHAiLCJleHAiOjQ4NjQ2NDc2MDB9." +
            "ZmFrZS1zaWduYXR1cmUtdGhhdC1zaG91bGQtbm90LXZhbGlkYXRl";

        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"Bearer {foreignToken}");

        var response = await client.GetAsync("/api/v1/users/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---------------------------------------------------------------- refresh and rotation

    [Fact]
    public async Task Refresh_ReturnsANewSessionAndRetiresTheOldToken()
    {
        var (client, idToken) = ArrangeGoogleUser();
        var session = await SignInAsync(client, idToken);

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshSessionRequest { RefreshToken = session.RefreshToken });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var refreshed = await response.Content.ReadFromJsonAsync<AuthSessionResponse>(JsonOptions);

        Assert.NotNull(refreshed);
        Assert.NotEqual(session.RefreshToken, refreshed.RefreshToken);
        Assert.Equal(session.User.Id, refreshed.User.Id);
        Assert.False(refreshed.IsNewAccount);
    }

    [Fact]
    public async Task Refresh_RejectsAnUnknownToken()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshSessionRequest { RefreshToken = "this-token-was-never-issued-at-all" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_ReplayingARotatedTokenInvalidatesTheWholeFamily()
    {
        var (client, idToken) = ArrangeGoogleUser();
        var session = await SignInAsync(client, idToken);

        var rotated = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshSessionRequest { RefreshToken = session.RefreshToken });

        var newSession = await rotated.Content.ReadFromJsonAsync<AuthSessionResponse>(JsonOptions);
        Assert.NotNull(newSession);

        // Replay the pre-rotation token, as a thief holding a captured copy would.
        var replay = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshSessionRequest { RefreshToken = session.RefreshToken });

        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        var replayError = await replay.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);
        Assert.Equal(ErrorCodes.SessionRevoked, replayError!.Error.Code);

        // And the legitimate newer token is dead too: we cannot tell victim from attacker.
        var afterRevocation = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshSessionRequest { RefreshToken = newSession.RefreshToken });

        Assert.Equal(HttpStatusCode.Unauthorized, afterRevocation.StatusCode);
    }

    // ---------------------------------------------------------------- sign-out

    [Fact]
    public async Task SignOut_RevokesTheSession()
    {
        var (client, idToken) = ArrangeGoogleUser();
        var session = await SignInAsync(client, idToken);

        var signOut = await client.PostAsJsonAsync(
            "/api/v1/auth/signout",
            new SignOutRequest { RefreshToken = session.RefreshToken });

        Assert.Equal(HttpStatusCode.NoContent, signOut.StatusCode);

        var refreshAfter = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshSessionRequest { RefreshToken = session.RefreshToken });

        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfter.StatusCode);
    }

    [Fact]
    public async Task SignOut_AnswersIdenticallyForAnUnknownToken()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/signout",
            new SignOutRequest { RefreshToken = "a-refresh-token-that-does-not-exist" });

        // Must not become an oracle for probing which refresh tokens are valid.
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task SignOut_DoesNotAffectAnotherDevice()
    {
        var (client, idToken) = ArrangeGoogleUser();

        var phone = await SignInAsync(client, idToken, "Phone");
        var tablet = await SignInAsync(client, idToken, "Tablet");

        await client.PostAsJsonAsync(
            "/api/v1/auth/signout",
            new SignOutRequest { RefreshToken = phone.RefreshToken });

        var tabletRefresh = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshSessionRequest { RefreshToken = tablet.RefreshToken });

        Assert.Equal(HttpStatusCode.OK, tabletRefresh.StatusCode);
    }

    // ---------------------------------------------------------------- concurrency

    [Fact]
    public async Task SignIn_ConcurrentFirstTimeRequestsCreateExactlyOneAccount()
    {
        // The real guarantee here is the unique index on (Provider, Subject). An
        // application-level check-then-insert would let two of these through.
        var (client, idToken) = ArrangeGoogleUser();

        var requests = Enumerable.Range(0, 5).Select(_ => client.PostAsJsonAsync(
            "/api/v1/auth/google",
            new GoogleSignInRequest { IdToken = idToken, DeviceLabel = "Race" }));

        var responses = await Task.WhenAll(requests);

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));

        var sessions = await Task.WhenAll(responses.Select(
            response => response.Content.ReadFromJsonAsync<AuthSessionResponse>(JsonOptions)));

        var distinctUserIds = sessions.Select(session => session!.User.Id).Distinct().ToList();

        Assert.Single(distinctUserIds);
        Assert.Equal(1, sessions.Count(session => session!.IsNewAccount));
    }
}
