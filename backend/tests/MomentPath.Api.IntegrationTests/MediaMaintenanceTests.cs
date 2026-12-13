using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MomentPath.Application.Authentication;
using MomentPath.Application.Moments;
using MomentPath.Contracts.Authentication;
using MomentPath.Contracts.Moments;
using MomentPath.Domain.Moments;
using MomentPath.Infrastructure;
using MomentPath.Infrastructure.Persistence;

namespace MomentPath.Api.IntegrationTests;

/// <summary>
/// The two maintenance passes end to end: real host, real SQL Server, real files (I-37).
/// </summary>
/// <remarks>
/// <para>
/// <strong>The backlog these tests describe cannot be created through the API, and that is the
/// point.</strong> Capture strips on the way in (D-70), so nothing uploaded today is ever
/// unstripped. The state the pass exists for - a row with no stripping stamp, pointing at a file
/// that still has its EXIF - belongs to rows written before stripping existed, so each test
/// manufactures it the only way it can occur: by putting the metadata back on the stored file and
/// clearing the stamp in the database, which is exactly what the migration left behind.
/// </para>
/// <para>
/// The scheduled background service is off for the whole suite. These tests drive the passes
/// directly, because a sweep running on a timer against the same media root the suite is writing to
/// would be the one thing worse than an untested sweep.
/// </para>
/// <para>
/// <strong>These assertions are deliberately "at least one" rather than exact.</strong> The test
/// database persists between runs and the media root does not, so it holds asset rows from every
/// previous run whose files are long gone - and the migration marked every one of them as needing
/// stripping. A pass therefore legitimately reports dozens of missing files alongside the one row
/// a test planted. That is not noise to be tidied away: **it is what found the defect this pass was
/// first written with**, which stopped on exactly such a batch and never reached anything behind it.
/// </para>
/// </remarks>
[Collection(ApiIntegrationCollection.Name)]
public sealed class MediaMaintenanceTests(MomentPathApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly DateTimeOffset CapturedAt =
        new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    private const double Latitude = 23.8103;

    private const double Longitude = 90.4125;

    private static string NewClientId() => $"id-{Guid.CreateVersion7():N}";

    private async Task<HttpClient> ArrangeSignedInClientAsync()
    {
        var idToken = $"stub-id-token-{Guid.CreateVersion7():N}";

        factory.GoogleVerifier.Accept(
            idToken,
            new VerifiedGoogleIdentity(
                $"test-subject-{Guid.CreateVersion7():N}",
                $"user-{Guid.CreateVersion7():N}@example.com",
                "Moment User",
                null));

        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/google",
            new GoogleSignInRequest { IdToken = idToken, DeviceLabel = "Integration Test" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var session = await response.Content.ReadFromJsonAsync<AuthSessionResponse>(JsonOptions);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", session!.AccessToken);

        return client;
    }

    /// <summary>Captures one photograph and returns the Moment the server stored.</summary>
    private static async Task<MomentResponse> CaptureAsync(HttpClient client, byte[] media)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(NewClientId()), "ClientMomentId" },
            { new StringContent(CapturedAt.ToString("o")), "CapturedAt" },
            { new StringContent(Latitude.ToString(System.Globalization.CultureInfo.InvariantCulture)), "Latitude" },
            { new StringContent(Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture)), "Longitude" },
            { new StringContent("8"), "AccuracyMeters" },
            { new StringContent("onlyMe"), "Visibility" },
        };

        var file = new ByteArrayContent(media);

        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "Media", "capture.jpg");

        var response = await client.PostAsync("/api/v1/moments", form);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions))!;
    }

    /// <summary>
    /// Puts a stored file back into the state a pre-stripping upload left it in.
    /// </summary>
    /// <remarks>
    /// Writes metadata-bearing bytes over the stored file and clears the row's stamp, which is the
    /// pair of facts that defines the backlog: the bytes still carry what the camera wrote, and
    /// nothing has ever claimed otherwise about them.
    /// </remarks>
    private async Task<Guid> MakeUnstrippedAsync(string storageKey, byte[] bytes)
    {
        File.WriteAllBytes(PathFor(storageKey), bytes);

        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<MomentPathDbContext>();

        var asset = await db.MomentAssets.SingleAsync(a => a.StorageKey == storageKey);

        await db.MomentAssets
            .Where(a => a.Id == asset.Id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(a => a.MetadataStrippedAt, (DateTimeOffset?)null)
                .SetProperty(a => a.ByteSize, bytes.LongLength));

        return asset.Id;
    }

    private static string PathFor(string storageKey) => Path.Combine(
        MomentPathApiFactory.MediaRoot,
        storageKey.Replace('/', Path.DirectorySeparatorChar));

    private async Task<MomentAsset> ReadAssetAsync(Guid assetId)
    {
        using var scope = factory.Services.CreateScope();

        return await scope.ServiceProvider
            .GetRequiredService<MomentPathDbContext>()
            .MomentAssets
            .AsNoTracking()
            .SingleAsync(asset => asset.Id == assetId);
    }

    private async Task<T> RunAsync<T>(Func<MediaMaintenanceService, Task<T>> pass)
    {
        using var scope = factory.Services.CreateScope();

        return await pass(scope.ServiceProvider.GetRequiredService<MediaMaintenanceService>());
    }

    [Fact]
    public async Task StrippingPass_CleansAFileStoredBeforeStrippingExistedAndRecordsItsOrientation()
    {
        var client = await ArrangeSignedInClientAsync();
        var moment = await CaptureAsync(client, TestMedia.Jpeg(2_000));

        var key = await StorageKeyAsync(moment.ClientMomentId);

        // Back to how a Phase 5 upload was stored: EXIF intact, orientation stated only in the
        // file, nothing in the database claiming it was ever cleaned.
        var withExif = TestMedia.JpegWithExif(orientation: 6);
        var assetId = await MakeUnstrippedAsync(key, withExif);

        Assert.Contains(TestMedia.PrivateMarker, File.ReadAllBytes(PathFor(key)));

        var result = await RunAsync(service =>
            service.StripStoredMediaAsync(CancellationToken.None));

        Assert.True(result.Stripped >= 1, result.ToString());

        var onDisk = File.ReadAllBytes(PathFor(key));

        // The coordinate the camera wrote is gone from the disk...
        Assert.DoesNotContain(
            Enumerable.Range(0, Math.Max(0, onDisk.Length - TestMedia.PrivateMarker.Length + 1)),
            start => onDisk.AsSpan(start, TestMedia.PrivateMarker.Length)
                .SequenceEqual(TestMedia.PrivateMarker));

        var asset = await ReadAssetAsync(assetId);

        // ...the one thing the product needed from it is now a column...
        Assert.Equal(MediaOrientation.Rotate90, asset.Orientation);

        // ...the row describes the file that is actually there...
        Assert.Equal(onDisk.LongLength, asset.ByteSize);

        // ...and it will never be examined again.
        Assert.NotNull(asset.MetadataStrippedAt);
    }

    [Fact]
    public async Task StrippingPass_IsSafeToRunTwiceAndDoesNotFlattenAnOrientationItAlreadyFound()
    {
        var client = await ArrangeSignedInClientAsync();
        var moment = await CaptureAsync(client, TestMedia.Jpeg(2_000));

        var key = await StorageKeyAsync(moment.ClientMomentId);
        var assetId = await MakeUnstrippedAsync(key, TestMedia.JpegWithExif(orientation: 8));

        await RunAsync(service => service.StripStoredMediaAsync(CancellationToken.None));

        var afterFirst = await ReadAssetAsync(assetId);

        Assert.Equal(MediaOrientation.Rotate270, afterFirst.Orientation);

        // A second pass does not pick this row up at all, because it is stamped. But if anything
        // ever did strip it again, the file now states nothing - and "nothing" must not be written
        // over a known rotation, or a correct portrait photograph ends up on its side.
        await RunAsync(service => service.StripStoredMediaAsync(CancellationToken.None));

        var afterSecond = await ReadAssetAsync(assetId);

        Assert.Equal(MediaOrientation.Rotate270, afterSecond.Orientation);
        Assert.Equal(afterFirst.MetadataStrippedAt, afterSecond.MetadataStrippedAt);
    }

    [Fact]
    public async Task StrippingPass_LeavesAStoredFileItCannotParseUnstamped()
    {
        var client = await ArrangeSignedInClientAsync();
        var moment = await CaptureAsync(client, TestMedia.Jpeg(2_000));

        var key = await StorageKeyAsync(moment.ClientMomentId);

        // A signature with nothing behind it. Capture would refuse this today; it did not before
        // stripping existed, so the backlog can contain one.
        var assetId = await MakeUnstrippedAsync(key, [0xFF, 0xD8, 0xFF, 0x11, 0x22, 0x33]);

        var result = await RunAsync(service =>
            service.StripStoredMediaAsync(CancellationToken.None));

        Assert.True(result.Unreadable >= 1);
        Assert.False(result.Clean);

        // Still unstamped, because it still carries whatever the camera wrote. Stamping it to stop
        // the log repeating would be recording something untrue about somebody's photograph.
        Assert.Null((await ReadAssetAsync(assetId)).MetadataStrippedAt);
    }

    [Fact]
    public async Task OrphanSweep_DeletesAFileNoRowPointsAtAndKeepsEveryFileThatHasOne()
    {
        var client = await ArrangeSignedInClientAsync();
        var moment = await CaptureAsync(client, TestMedia.Jpeg(2_000));

        var key = await StorageKeyAsync(moment.ClientMomentId);

        // A file nobody points at, backdated past the grace period - which is what a process dying
        // between writing a file and committing its row leaves behind.
        var orphan = Path.Combine(
            Path.GetDirectoryName(PathFor(key))!,
            $"{Guid.CreateVersion7():N}.jpg");

        File.WriteAllBytes(orphan, TestMedia.Jpeg(1_024));
        File.SetLastWriteTimeUtc(orphan, DateTime.UtcNow.AddDays(-2));

        var result = await RunAsync(service => service.SweepOrphansAsync(CancellationToken.None));

        Assert.True(result.Deleted >= 1);
        Assert.False(File.Exists(orphan));

        // And the Moment that was actually captured is untouched, bytes and row alike.
        Assert.True(File.Exists(PathFor(key)));

        var still = await client.GetAsync($"/api/v1/moments/{moment.ClientMomentId}/media");

        Assert.Equal(HttpStatusCode.OK, still.StatusCode);
    }

    [Fact]
    public async Task OrphanSweep_SparesAFileWrittenTooRecentlyToJudge()
    {
        var client = await ArrangeSignedInClientAsync();
        var moment = await CaptureAsync(client, TestMedia.Jpeg(2_000));

        var key = await StorageKeyAsync(moment.ClientMomentId);

        // Written now and pointed at by nothing: indistinguishable, from the sweep's position,
        // from an upload whose row has not committed yet. The file is written before the row by
        // design (D-63), so this window exists on every single upload.
        var inFlight = Path.Combine(
            Path.GetDirectoryName(PathFor(key))!,
            $"{Guid.CreateVersion7():N}.jpg");

        File.WriteAllBytes(inFlight, TestMedia.Jpeg(1_024));

        var result = await RunAsync(service => service.SweepOrphansAsync(CancellationToken.None));

        Assert.True(result.TooYoungToJudge >= 1);
        Assert.True(File.Exists(inFlight));
    }

    [Fact]
    public async Task OrphanSweep_DeletesAStrayRewriteLeftBesideAStoredPhotograph()
    {
        var client = await ArrangeSignedInClientAsync();
        var moment = await CaptureAsync(client, TestMedia.Jpeg(2_000));

        var key = await StorageKeyAsync(moment.ClientMomentId);

        // What a process that died part way through stripping leaves. Its name is not a storage
        // key, so no row can hold it, so the ordinary orphan rule removes it with no special case.
        var stray = PathFor(key) + ".clean";

        File.WriteAllBytes(stray, TestMedia.Jpeg(512));
        File.SetLastWriteTimeUtc(stray, DateTime.UtcNow.AddDays(-2));

        await RunAsync(service => service.SweepOrphansAsync(CancellationToken.None));

        Assert.False(File.Exists(stray));
        Assert.True(File.Exists(PathFor(key)));
    }

    /// <summary>The storage key the server chose for a Moment's file.</summary>
    /// <remarks>
    /// Read from the database rather than from the response, because the response deliberately
    /// carries no URL or path for media (D-66) - the client is given an endpoint, never a location.
    /// </remarks>
    private async Task<string> StorageKeyAsync(string clientMomentId)
    {
        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<MomentPathDbContext>();

        return await db.Moments
            .Where(moment => moment.ClientMomentId == clientMomentId)
            .Select(moment => moment.Media!.StorageKey)
            .SingleAsync();
    }
}

/// <summary>
/// A host with the maintenance schedule actually switched on, and no startup delay.
/// </summary>
/// <remarks>
/// <para>
/// It exists because the rest of the suite turns the schedule off, which leaves one thing nobody
/// had ever executed: the background service's own loop. Everything in
/// <see cref="MediaMaintenanceTests"/> drives the two passes by hand, so an inverted
/// <c>Enabled</c> check, a delay that never elapses or a service that threw on its first tick would
/// all have shipped looking tested.
/// </para>
/// <para>
/// Its own media root, separate from the rest of the suite's, because this one has a real sweep
/// running against it on a timer.
/// </para>
/// </remarks>
internal sealed class ScheduledMaintenanceApiFactory : WebApplicationFactory<Program>
{
    public static readonly string MediaRoot = Path.Combine(
        Path.GetTempPath(),
        "moment-path-scheduled-maintenance",
        Guid.CreateVersion7().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting(
            $"ConnectionStrings:{InfrastructureServiceCollectionExtensions.ConnectionStringName}",
            MomentPathApiFactory.TestConnectionString);

        builder.UseSetting("Jwt:SigningKey", "integration-test-signing-key-long-enough-for-hs256");
        builder.UseSetting("Jwt:Issuer", "moment-path-api");
        builder.UseSetting("Jwt:Audience", "moment-path-app");
        builder.UseSetting("GoogleAuth:ClientId", "test-client-id.apps.googleusercontent.com");
        builder.UseSetting("MediaStorage:RootPath", MediaRoot);

        builder.UseSetting("MediaMaintenance:Enabled", "true");
        builder.UseSetting("MediaMaintenance:StartupDelay", "00:00:00");
        builder.UseSetting("MediaMaintenance:Interval", "00:01:00");

        // Five minutes is the shortest the options allow, and the orphan this test plants is
        // backdated well past it. The floor is deliberate: a grace period a test could set to zero
        // is a grace period a deployment could set to zero.
        builder.UseSetting("MediaMaintenance:OrphanGracePeriod", "00:05:00");
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);

        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<MomentPathDbContext>().Database.Migrate();

        return host;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing && Directory.Exists(MediaRoot))
        {
            Directory.Delete(MediaRoot, recursive: true);
        }
    }
}

/// <summary>Proves the scheduled passes actually run, rather than merely being registered.</summary>
/// <remarks>
/// In the same collection as the rest of the integration suite so it never runs beside them: it
/// shares the test database, and it has a sweep of its own walking a disk.
/// </remarks>
[Collection(ApiIntegrationCollection.Name)]
public sealed class ScheduledMediaMaintenanceTests
{
    [Fact]
    public async Task TheBackgroundServiceRunsASweepWithoutBeingAsked()
    {
        using var factory = new ScheduledMaintenanceApiFactory();

        // Forces the host to start, which is what starts the hosted service.
        using var client = factory.CreateClient();

        var directory = Path.Combine(ScheduledMaintenanceApiFactory.MediaRoot, "2026", "01", "02");

        Directory.CreateDirectory(directory);

        var orphan = Path.Combine(directory, $"{Guid.CreateVersion7():N}.jpg");

        File.WriteAllBytes(orphan, TestMedia.Jpeg(1_024));
        File.SetLastWriteTimeUtc(orphan, DateTime.UtcNow.AddDays(-2));

        // Polled rather than slept through: the first tick happens on start-up with no delay, so
        // this normally passes on the first or second look, and a fixed sleep would be either
        // flaky or slow.
        var deadline = DateTime.UtcNow.AddSeconds(30);

        while (File.Exists(orphan) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(250);
        }

        Assert.False(
            File.Exists(orphan),
            "The scheduled sweep did not run within 30 seconds of the host starting.");
    }
}
