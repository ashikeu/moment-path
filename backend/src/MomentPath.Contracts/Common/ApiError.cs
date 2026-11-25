namespace MomentPath.Contracts.Common;

/// <summary>
/// A single field-level problem. Used only for validation failures.
/// </summary>
/// <param name="Field">The request field the problem applies to, in camelCase.</param>
/// <param name="Message">A diagnostic description of the problem.</param>
public sealed record ApiErrorDetail(string Field, string Message);

/// <summary>
/// The body of every non-success response from the Moment Path API.
/// <para>
/// One shape for every failure means the Flutter client needs exactly one error path, and
/// <see cref="Code"/> gives it something stable to branch on. <see cref="TraceId"/> correlates
/// a user-visible failure with the server log entry without exposing any internal detail.
/// </para>
/// </summary>
public sealed class ApiError
{
    /// <summary>A stable code from <see cref="ErrorCodes"/>.</summary>
    public required string Code { get; init; }

    /// <summary>
    /// A diagnostic message. Never contains exception text, stack traces, connection strings,
    /// tokens or coordinates.
    /// </summary>
    public required string Message { get; init; }

    /// <summary>Correlates this response with the server-side log entry.</summary>
    public string? TraceId { get; init; }

    /// <summary>Populated only for <see cref="ErrorCodes.ValidationFailed"/>.</summary>
    public IReadOnlyList<ApiErrorDetail>? Details { get; init; }
}

/// <summary>
/// Envelope wrapper so that error payloads are never confused with success payloads, even by a
/// client that ignores the status code.
/// </summary>
public sealed class ApiErrorResponse
{
    public required ApiError Error { get; init; }

    public static ApiErrorResponse Create(
        string code,
        string message,
        string? traceId = null,
        IReadOnlyList<ApiErrorDetail>? details = null) =>
        new()
        {
            Error = new ApiError
            {
                Code = code,
                Message = message,
                TraceId = traceId,
                Details = details,
            },
        };
}
