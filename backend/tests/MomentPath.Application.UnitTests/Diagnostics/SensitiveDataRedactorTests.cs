using MomentPath.Application.Diagnostics;

namespace MomentPath.Application.UnitTests.Diagnostics;

/// <summary>
/// These tests exist because a log line is the easiest way for an exact coordinate or a refresh
/// token to escape a system that is otherwise careful about them.
/// </summary>
public sealed class SensitiveDataRedactorTests
{
    [Theory]
    // Coordinates, in every casing and separator style the codebase might produce.
    [InlineData("lat")]
    [InlineData("Lat")]
    [InlineData("latitude")]
    [InlineData("Latitude")]
    [InlineData("lng")]
    [InlineData("lon")]
    [InlineData("longitude")]
    [InlineData("altitude")]
    [InlineData("coordinates")]
    [InlineData("Coordinate")]
    [InlineData("geo")]
    [InlineData("geoLocation")]
    [InlineData("home_latitude")]
    [InlineData("homeLongitude")]
    // Credentials and tokens.
    [InlineData("Authorization")]
    [InlineData("access_token")]
    [InlineData("accessToken")]
    [InlineData("X-Access-Token")]
    [InlineData("refresh_token")]
    [InlineData("id_token")]
    [InlineData("password")]
    [InlineData("clientSecret")]
    [InlineData("client-secret")]
    [InlineData("ApiKey")]
    [InlineData("api_key")]
    [InlineData("Cookie")]
    [InlineData("signature")]
    [InlineData("ConnectionString")]
    // Personal data the specification says not to log unnecessarily.
    [InlineData("email")]
    [InlineData("emailAddress")]
    [InlineData("phoneNumber")]
    [InlineData("ipAddress")]
    [InlineData("sub")]
    public void IsSensitiveKey_IdentifiesSensitiveKeys(string key)
    {
        Assert.True(SensitiveDataRedactor.IsSensitiveKey(key), $"'{key}' should be sensitive.");
    }

    [Theory]
    // These must stay readable, or logs become useless. In particular the policy must not
    // match 'lat' or 'auth' as substrings, which would swallow all of these.
    [InlineData("author")]
    [InlineData("platform")]
    [InlineData("translated")]
    [InlineData("related")]
    [InlineData("latest")]
    [InlineData("displayName")]
    [InlineData("momentId")]
    [InlineData("status")]
    [InlineData("statusCode")]
    [InlineData("elapsed")]
    [InlineData("requestPath")]
    [InlineData("accuracyMeters")]
    [InlineData("segmentCount")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void IsSensitiveKey_LeavesSafeKeysAlone(string? key)
    {
        Assert.False(SensitiveDataRedactor.IsSensitiveKey(key), $"'{key}' should not be sensitive.");
    }

    [Fact]
    public void Redact_MasksSensitiveValue()
    {
        Assert.Equal(
            SensitiveDataRedactor.Mask,
            SensitiveDataRedactor.Redact("latitude", "23.780887"));
    }

    [Fact]
    public void Redact_PassesThroughSafeValue()
    {
        Assert.Equal("42", SensitiveDataRedactor.Redact("segmentCount", "42"));
    }

    [Fact]
    public void RedactQueryString_MasksOnlySensitiveParameters()
    {
        var result = SensitiveDataRedactor.RedactQueryString(
            "?lat=23.780887&lng=90.279237&zoom=14&filter=globe");

        Assert.Equal(
            $"?lat={SensitiveDataRedactor.Mask}&lng={SensitiveDataRedactor.Mask}&zoom=14&filter=globe",
            result);
    }

    [Fact]
    public void RedactQueryString_HandlesMissingLeadingMarker()
    {
        var result = SensitiveDataRedactor.RedactQueryString("access_token=abc123&page=2");

        Assert.Equal($"access_token={SensitiveDataRedactor.Mask}&page=2", result);
    }

    [Fact]
    public void RedactQueryString_NeverLeaksTheOriginalCoordinate()
    {
        const string coordinate = "23.780887";

        var result = SensitiveDataRedactor.RedactQueryString($"?latitude={coordinate}");

        Assert.NotNull(result);
        Assert.DoesNotContain(coordinate, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("?")]
    [InlineData("?flag")]
    public void RedactQueryString_HandlesDegenerateInput(string? queryString)
    {
        Assert.Equal(queryString, SensitiveDataRedactor.RedactQueryString(queryString));
    }

    [Fact]
    public void RedactQueryString_IgnoresValuelessAndMalformedPairs()
    {
        var result = SensitiveDataRedactor.RedactQueryString("?=orphan&page=1");

        Assert.Equal("?=orphan&page=1", result);
    }
}
