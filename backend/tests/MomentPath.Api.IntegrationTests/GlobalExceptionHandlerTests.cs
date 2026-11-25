using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging.Abstractions;
using MomentPath.Api.ErrorHandling;
using MomentPath.Contracts.Common;

namespace MomentPath.Api.IntegrationTests;

public sealed class GlobalExceptionHandlerTests
{
    private const string SecretInExceptionMessage =
        "Login failed for user sa, password Hunter2, Server=localhost at 23.780887,90.279237";

    private static (HttpContext Context, MemoryStream Body) CreateContext()
    {
        var body = new MemoryStream();

        var context = new DefaultHttpContext
        {
            TraceIdentifier = "trace-id-for-test",
        };

        context.Request.Method = "GET";
        context.Request.Path = "/api/v1/ping";
        context.Response.Body = body;

        return (context, body);
    }

    private static async Task<string> ReadBodyAsync(MemoryStream body)
    {
        body.Position = 0;
        using var reader = new StreamReader(body, leaveOpen: true);
        return await reader.ReadToEndAsync();
    }

    [Fact]
    public async Task Handles_UnhandledException_AsTheStandardEnvelope()
    {
        var (context, body) = CreateContext();
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance);

        var handled = await handler.TryHandleAsync(
            context, new InvalidOperationException("boom"), CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);

        var payload = JsonSerializer.Deserialize<ApiErrorResponse>(
            await ReadBodyAsync(body), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(payload);
        Assert.Equal(ErrorCodes.InternalError, payload.Error.Code);
        Assert.Equal("trace-id-for-test", payload.Error.TraceId);
        Assert.Null(payload.Error.Details);
    }

    [Fact]
    public async Task Never_LeaksExceptionTextToTheClient()
    {
        // The development API is exposed through a public ngrok tunnel, so exception text in a
        // response is internet-facing disclosure. Exception messages routinely contain
        // credentials, server names and, in this product, coordinates.
        var (context, body) = CreateContext();
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance);

        await handler.TryHandleAsync(
            context,
            new InvalidOperationException(SecretInExceptionMessage),
            CancellationToken.None);

        var responseBody = await ReadBodyAsync(body);

        foreach (var forbidden in new[]
                 {
                     "Hunter2", "Server=localhost", "23.780887", "90.279237",
                     "Login failed", "InvalidOperationException",
                 })
        {
            Assert.DoesNotContain(forbidden, responseBody, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Declines_WhenTheResponseHasAlreadyStarted()
    {
        // Rewriting a response that is already on the wire would corrupt it, so the handler
        // must report that it did not handle the exception.
        var (context, _) = CreateContext();
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance);

        context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());

        var handled = await handler.TryHandleAsync(
            context, new InvalidOperationException("boom"), CancellationToken.None);

        Assert.False(handled);
    }

    private sealed class StartedResponseFeature : IHttpResponseFeature
    {
        public int StatusCode { get; set; } = StatusCodes.Status200OK;

        public string? ReasonPhrase { get; set; }

        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();

        public Stream Body { get; set; } = Stream.Null;

        public bool HasStarted => true;

        public void OnStarting(Func<object, Task> callback, object state)
        {
        }

        public void OnCompleted(Func<object, Task> callback, object state)
        {
        }
    }
}
