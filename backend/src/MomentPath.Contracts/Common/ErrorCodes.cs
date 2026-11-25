namespace MomentPath.Contracts.Common;

/// <summary>
/// The stable error codes returned by the Moment Path API.
/// <para>
/// These strings are part of the public API contract. Clients branch on them, so a code may be
/// added but never renamed or repurposed. Human-readable messages may change freely; codes may
/// not. Error messages are for diagnostics and are not assumed to be user-presentable text.
/// </para>
/// </summary>
public static class ErrorCodes
{
    // Request-shape problems.
    public const string ValidationFailed = "validation_failed";
    public const string MalformedRequest = "malformed_request";
    public const string UnsupportedApiVersion = "unsupported_api_version";

    // Authentication and authorisation.
    public const string Unauthenticated = "unauthenticated";
    public const string SessionExpired = "session_expired";
    public const string SessionRevoked = "session_revoked";
    public const string Forbidden = "forbidden";

    // Resources.
    public const string NotFound = "not_found";
    public const string Conflict = "conflict";

    // Throttling.
    public const string RateLimited = "rate_limited";

    // Server side.
    public const string InternalError = "internal_error";
    public const string DependencyUnavailable = "dependency_unavailable";
}
