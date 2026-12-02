using System.Text;
using System.Threading.RateLimiting;
using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MomentPath.Api;
using MomentPath.Api.Diagnostics;
using MomentPath.Api.ErrorHandling;
using MomentPath.Application;
using MomentPath.Application.Authentication;
using MomentPath.Application.Diagnostics;
using MomentPath.Contracts.Common;
using MomentPath.Infrastructure;
using Serilog;
using Serilog.Events;

// A bootstrap logger so that failures during startup itself are not silent. Replaced below by
// the fully configured logger once configuration and services are available.
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, configuration) => configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext());

    builder.Services.AddApplication();
    builder.Services.AddInfrastructure(builder.Configuration);

    // Enums travel as names rather than numbers, but that is declared on each contract enum
    // with [JsonConverter] and [JsonStringEnumMemberName] instead of being configured here.
    //
    // A global converter was tried first and was wrong in a way worth recording: it changed what
    // the API sends without changing the generated OpenAPI document, which went on describing
    // every enum as an integer. A published contract that disagrees with the traffic is worse
    // than either format on its own. Declaring the wire value on the member fixes both at once,
    // because the schema is derived from the type's own serialisation metadata.
    builder.Services.AddControllers();

    // Model validation failures are returned in the same envelope as every other error.
    builder.Services.Configure<ApiBehaviorOptions>(options =>
    {
        options.InvalidModelStateResponseFactory = ApiErrorResults.InvalidModelState;
    });

    builder.Services
        .AddApiVersioning(options =>
        {
            options.DefaultApiVersion = new ApiVersion(1, 0);
            options.AssumeDefaultVersionWhenUnspecified = false;
            options.ReportApiVersions = true;
            options.ApiVersionReader = new UrlSegmentApiVersionReader();
        })
        .AddMvc()
        .AddApiExplorer(options =>
        {
            options.GroupNameFormat = "'v'VVV";
            options.SubstituteApiVersionInUrl = true;
        })
        // Registers the OpenAPI services that understand API versions, rather than the
        // version-unaware Services.AddOpenApi().
        .AddOpenApi();

    builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

    // A last-resort fallback for the case where GlobalExceptionHandler itself cannot complete.
    // The middleware requires one to be configured, and configuring it explicitly keeps the
    // error envelope consistent instead of falling back to RFC 7807 ProblemDetails, which would
    // give clients a second error shape to parse.
    builder.Services.AddExceptionHandler(options =>
    {
        options.ExceptionHandler = async httpContext =>
        {
            if (httpContext.Response.HasStarted)
            {
                return;
            }

            httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
            httpContext.Response.ContentType = "application/json; charset=utf-8";

            await httpContext.Response.WriteAsJsonAsync(
                ApiErrorResults.ForStatusCode(
                    StatusCodes.Status500InternalServerError,
                    httpContext.TraceIdentifier));
        };
    });

    // ngrok terminates TLS and forwards over plain HTTP to localhost, so without this the app
    // believes every request arrived unencrypted and generates http:// links.
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

        // The tunnel endpoint is not a known address, so the default allow-list would reject it.
        // Acceptable because the listener is bound to localhost and is only reachable through
        // the tunnel we started ourselves. This must be revisited before any real deployment.
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });

    var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
        ?? throw new InvalidOperationException(
            $"Configuration section '{JwtOptions.SectionName}' is missing. The API cannot issue " +
            "or validate sessions without it.");

    builder.Services
        .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            // Claim names stay exactly as issued. The default inbound mapping rewrites `sub` to a
            // long WS-Federation URI, which makes the claim we read depend on framework
            // behaviour rather than on what we put in the token.
            options.MapInboundClaims = false;

            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwtOptions.Issuer,
                ValidateAudience = true,
                ValidAudience = jwtOptions.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
                ValidateLifetime = true,

                // The default five minutes is far too generous for a 15-minute token: it would
                // keep an expired access token working for a third of its lifetime again.
                ClockSkew = TimeSpan.FromSeconds(30),

                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                NameClaimType = JwtRegisteredClaimNames.Sub,
            };

            options.Events = new JwtBearerEvents
            {
                OnAuthenticationFailed = context =>
                {
                    // Logged without the token itself. A failed validation is routine (expiry),
                    // so this is a warning rather than an error.
                    Log.Warning(
                        "Access token rejected on {Path}: {Reason}",
                        context.HttpContext.Request.Path.Value,
                        context.Exception.GetType().Name);

                    return Task.CompletedTask;
                },
            };
        });

    builder.Services.AddAuthorization();

    var rateLimits = builder.Configuration
        .GetSection(RateLimitOptions.SectionName)
        .Get<RateLimitOptions>() ?? new RateLimitOptions();

    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

        options.AddPolicy(RateLimitPolicies.Authentication, context =>
            RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = rateLimits.AuthenticationPermitLimit,
                    Window = rateLimits.AuthenticationWindow,
                    QueueLimit = 0,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                }));

        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            var partitionKey = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

            return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ =>
                new FixedWindowRateLimiterOptions
                {
                    PermitLimit = rateLimits.GlobalPermitLimit,
                    Window = rateLimits.GlobalWindow,
                    QueueLimit = 0,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                });
        });

        options.OnRejected = async (context, cancellationToken) =>
        {
            var traceId = context.HttpContext.TraceIdentifier;

            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            {
                context.HttpContext.Response.Headers.RetryAfter =
                    ((int)retryAfter.TotalSeconds).ToString();
            }

            await context.HttpContext.Response.WriteAsJsonAsync(
                ApiErrorResults.ForStatusCode(StatusCodes.Status429TooManyRequests, traceId),
                cancellationToken);
        };
    });

    var app = builder.Build();

    app.UseForwardedHeaders();

    app.UseSerilogRequestLogging(options =>
    {
        options.MessageTemplate =
            "{RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0} ms";

        // Log level is lowered for health polling so that the diagnostics screen refreshing
        // every few seconds does not bury real entries.
        options.GetLevel = (httpContext, _, exception) =>
        {
            if (exception is not null || httpContext.Response.StatusCode >= 500)
            {
                return LogEventLevel.Error;
            }

            if (httpContext.Request.Path.StartsWithSegments("/health"))
            {
                return LogEventLevel.Debug;
            }

            return httpContext.Response.StatusCode >= 400
                ? LogEventLevel.Warning
                : LogEventLevel.Information;
        };

        options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
        {
            // Query strings are redacted rather than dropped, so a log line still shows which
            // request was made. Headers are never enriched at all: that is where bearer tokens
            // live. See SensitiveDataRedactor for the policy.
            diagnosticContext.Set(
                "QueryString",
                SensitiveDataRedactor.RedactQueryString(httpContext.Request.QueryString.Value));

            diagnosticContext.Set("TraceId", httpContext.TraceIdentifier);
        };
    });

    app.UseExceptionHandler();

    // Gives the envelope to responses that never reach a controller: unmatched routes, wrong
    // methods, and framework-level 401 or 403 results.
    app.UseStatusCodePages(async statusCodeContext =>
    {
        var httpContext = statusCodeContext.HttpContext;

        httpContext.Response.ContentType = "application/json; charset=utf-8";

        await httpContext.Response.WriteAsJsonAsync(
            ApiErrorResults.ForStatusCode(
                httpContext.Response.StatusCode,
                httpContext.TraceIdentifier));
    });

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi().WithDocumentPerVersion();
    }

    // Deliberately no HTTPS redirection: the device reaches this API over the ngrok tunnel,
    // which already provides TLS and forwards plain HTTP to localhost. A redirect here would
    // bounce the device to an https://localhost URL that does not exist on the phone.
    app.UseAuthentication();
    app.UseAuthorization();

    app.UseRateLimiter();

    app.MapControllers();

    // Liveness: is the process up. Never touches the database, so it stays usable as a tunnel
    // check even while SQL Server is down.
    app.MapHealthChecks("/health/live", new()
    {
        Predicate = _ => false,
        ResponseWriter = HealthResponseWriter.WriteAsync,
    }).DisableRateLimiting();

    // Readiness: can the API actually reach SQL Server.
    app.MapHealthChecks("/health/db", new()
    {
        Predicate = check => check.Tags.Contains("db"),
        ResponseWriter = HealthResponseWriter.WriteAsync,
    }).DisableRateLimiting();

    Log.Information(
        "Moment Path API starting in {Environment}",
        app.Environment.EnvironmentName);

    app.Run();
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    Log.Fatal(exception, "Moment Path API terminated unexpectedly during startup.");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

/// <summary>
/// Exposed so that the integration test project can construct the real application host with
/// <c>WebApplicationFactory</c>. A top-level-statement program has no public type otherwise.
/// </summary>
public partial class Program;
