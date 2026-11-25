using Microsoft.AspNetCore.Mvc;
using MomentPath.Contracts.Common;

namespace MomentPath.Api.ErrorHandling;

/// <summary>
/// Builds the <see cref="ApiErrorResponse"/> payloads used by the framework-level failure paths:
/// model validation, rate limiting, and status codes that never reach a controller (404 for an
/// unmatched route, 401, 403, 405). Keeping them here is what makes the envelope consistent
/// across the whole surface rather than only where application code runs.
/// </summary>
public static class ApiErrorResults
{
    /// <summary>
    /// Translates model-state failures into the envelope, with one detail entry per field.
    /// </summary>
    public static IActionResult InvalidModelState(ActionContext context)
    {
        var details = context.ModelState
            .Where(entry => entry.Value is { Errors.Count: > 0 })
            .SelectMany(entry => entry.Value!.Errors.Select(error => new ApiErrorDetail(
                ToCamelCase(entry.Key),
                string.IsNullOrWhiteSpace(error.ErrorMessage)
                    ? "The value is not valid."
                    : error.ErrorMessage)))
            .ToList();

        var payload = ApiErrorResponse.Create(
            ErrorCodes.ValidationFailed,
            "The request contains invalid values.",
            context.HttpContext.TraceIdentifier,
            details);

        return new BadRequestObjectResult(payload);
    }

    /// <summary>Maps a bare status code to the envelope, for responses with no body.</summary>
    public static ApiErrorResponse ForStatusCode(int statusCode, string traceId) => statusCode switch
    {
        StatusCodes.Status400BadRequest => ApiErrorResponse.Create(
            ErrorCodes.MalformedRequest, "The request could not be understood.", traceId),

        StatusCodes.Status401Unauthorized => ApiErrorResponse.Create(
            ErrorCodes.Unauthenticated, "Authentication is required.", traceId),

        StatusCodes.Status403Forbidden => ApiErrorResponse.Create(
            ErrorCodes.Forbidden, "This account may not perform that action.", traceId),

        StatusCodes.Status404NotFound => ApiErrorResponse.Create(
            ErrorCodes.NotFound, "The requested resource does not exist.", traceId),

        StatusCodes.Status405MethodNotAllowed => ApiErrorResponse.Create(
            ErrorCodes.MalformedRequest, "That method is not supported for this resource.", traceId),

        StatusCodes.Status429TooManyRequests => ApiErrorResponse.Create(
            ErrorCodes.RateLimited, "Too many requests. Retry after a short delay.", traceId),

        StatusCodes.Status503ServiceUnavailable => ApiErrorResponse.Create(
            ErrorCodes.DependencyUnavailable, "A required dependency is unavailable.", traceId),

        _ => ApiErrorResponse.Create(
            ErrorCodes.InternalError, "The request could not be completed.", traceId),
    };

    private static string ToCamelCase(string value)
    {
        if (string.IsNullOrEmpty(value) || char.IsLower(value[0]))
        {
            return value;
        }

        return string.Concat(char.ToLowerInvariant(value[0]), value[1..]);
    }
}
