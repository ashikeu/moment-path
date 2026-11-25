using Microsoft.AspNetCore.Diagnostics;
using MomentPath.Contracts.Common;

namespace MomentPath.Api.ErrorHandling;

/// <summary>
/// Converts any unhandled exception into the single <see cref="ApiErrorResponse"/> shape.
/// <para>
/// No exception message, type name or stack trace ever reaches the client, in any environment.
/// During development the API is exposed through a public ngrok tunnel, so "development only"
/// disclosure would in practice be internet-facing disclosure. The correlation path is the
/// trace identifier: it is returned to the client, shown on the in-app diagnostics screen, and
/// written to the server log alongside the full exception.
/// </para>
/// </summary>
public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var traceId = httpContext.TraceIdentifier;

        logger.LogError(
            exception,
            "Unhandled exception while handling {Method} {Path}. TraceId {TraceId}.",
            httpContext.Request.Method,
            httpContext.Request.Path.Value,
            traceId);

        if (httpContext.Response.HasStarted)
        {
            // The response is already on the wire; rewriting it would corrupt it. The log entry
            // above is the only remaining record, which is precisely why it is written first.
            return false;
        }

        httpContext.Response.Clear();
        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;

        var payload = ApiErrorResponse.Create(
            ErrorCodes.InternalError,
            "The request could not be completed. Quote the trace identifier when reporting this.",
            traceId);

        await httpContext.Response.WriteAsJsonAsync(payload, cancellationToken);

        return true;
    }
}
