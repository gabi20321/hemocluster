using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace HemoCluster.IntegrationTests;

public sealed class OperationTests(ApiFixture fixture)
{
    [Fact]
    public async Task Ready_checks_the_database_and_the_storage()
    {
        var client = fixture.CreateClient();

        Assert.Equal("""{"status":"ok","checks":{"database":"ok","storage":"ok"}}""",
            await client.GetStringAsync("/health/ready"));
        Assert.Equal("""{"status":"ok","checks":{}}""", await client.GetStringAsync("/health/live"));
    }

    [Theory]
    [InlineData("ImageStorage:ServiceUrl", "storage", "database")]
    [InlineData("ConnectionStrings:DefaultConnection", "database", "storage")]
    public async Task Ready_names_only_what_is_down_and_does_not_wait_for_it(string setting, string down, string up)
    {
        // accepts connections but never answers, which takes longer to notice than a closed port
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        await using var api = fixture.CreateApi(new()
        {
            [setting] = down == "storage"
                ? $"http://127.0.0.1:{port}"
                : $"Host=127.0.0.1;Port={port};Username=someone;Password={ApiFixture.Password}"
        });
        var client = fixture.CreateClient(api);

        var watch = Stopwatch.StartNew();
        using var ready = await client.GetAsync("/health/ready");
        watch.Stop();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        var body = await ready.Content.ReadAsStringAsync();
        Assert.Contains($"\"{down}\":\"unavailable\"", body);
        Assert.Contains($"\"{up}\":\"ok\"", body);
        Assert.DoesNotContain("127.0.0.1", body);
        Assert.DoesNotContain("Exception", body);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 5);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
    }

    [Fact]
    public async Task A_storage_that_drops_the_connection_is_reported_as_unavailable()
    {
        using var dropping = new TcpListener(IPAddress.Loopback, 0);
        dropping.Start();
        _ = DropConnectionsAsync(dropping);
        await using var api = fixture.CreateApi(new()
        {
            ["ImageStorage:ServiceUrl"] = $"http://127.0.0.1:{((IPEndPoint)dropping.LocalEndpoint).Port}"
        });
        var slide = await fixture.CreateAnalysedSlideAsync(await fixture.LoginAsync("Reviewer"));
        var client = await fixture.LoginAsync("Viewer", api);

        using var image = await client.GetAsync($"/api/v1/fields/{slide.FieldId}/image");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, image.StatusCode);
    }

    [Fact]
    public void Nothing_is_collected_without_a_collector() =>
        Assert.Null(fixture.Services.GetService<TracerProvider>());

    [Fact]
    public async Task Telemetry_describes_every_operation_and_contains_no_secrets()
    {
        var (traces, metrics) = (new ConcurrentQueue<byte[]>(), new ConcurrentQueue<byte[]>());
        await using var collector = await StartCollectorAsync(traces, metrics);
        await using var api = fixture.CreateApi(new()
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = collector.Urls.Single(),
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
            ["OTEL_SERVICE_NAME"] = "telemetry-test"
        });
        var admin = await fixture.LoginAsync("Admin", api);
        var name = (await admin.GetAsync("/api/v1/auth/me").ReadAsync(HttpStatusCode.OK)).GetProperty("username").GetString()!;
        var slide = await fixture.CreateAnalysedSlideAsync(admin);
        var image = ApiFixture.TestImage();
        await admin.UploadAsync($"{slide.SampleId}-b", image).ReadAsync(HttpStatusCode.Accepted);
        await admin.UploadAsync($"{slide.SampleId}-b", image).ReadAsync(HttpStatusCode.OK);
        var batch = await admin.PostAsJsonAsync("/api/v1/cells/batch-reclassify",
            new { cells = await admin.CellVersionsAsync(slide), newClass = "PLATELET" }).ReadAsync(HttpStatusCode.OK);
        var undo = $"/api/v1/cells/batch-reclassify/{batch.GetProperty("batchId").GetGuid()}/undo";
        await admin.PostAsJsonAsync(undo, new { cells = batch.GetProperty("cells") }).ReadAsync(HttpStatusCode.OK);
        await admin.PostAsJsonAsync(undo, new { cells = batch.GetProperty("cells") }).AssertConflictAsync("STALE_CELLS");
        await admin.GetAsync($"/api/v1/cells/{slide.CellIds[0]}/similar").ReadAsync(HttpStatusCode.OK);
        var stateHash = (await admin.GetAsync($"/api/v1/slides/{slide.Id}/integrity").ReadAsync(HttpStatusCode.OK))
            .GetProperty("stateHash").GetString();
        await admin.PostAsJsonAsync($"/api/v1/slides/{slide.Id}/sign-off", new { stateHash }).ReadAsync(HttpStatusCode.OK);
        Assert.NotEmpty(await admin.GetByteArrayAsync($"/api/v1/slides/{slide.Id}/report.pdf"));
        await admin.GetStringAsync("/api/v1/exports/active-learning");

        Assert.True(api.Services.GetRequiredService<TracerProvider>().ForceFlush(10_000));
        Assert.True(api.Services.GetRequiredService<MeterProvider>().ForceFlush(10_000));

        // the format keeps text readable, so what was sent can be searched as it is
        var (traceText, metricText) = (Text(traces), Text(metrics));
        Assert.All(
            ["upload", "similar_cells", "reclassify", "undo", "sign_off", "integrity_check", "pdf_report", "training_export"],
            operation =>
            {
                Assert.Contains(operation, traceText);
                Assert.Contains(operation, metricText);
            });
        Assert.All(["hemocluster.operation.duration", "http.server.request.duration", "db.client",
            "telemetry-test", "new", "repeated", "stale_cells", "not_signed", "valid"], text => Assert.Contains(text, metricText));
        Assert.All(["SELECT", "PUT", "telemetry-test"], text => Assert.Contains(text, traceText));

        Assert.All([ApiFixture.Password, ApiFixture.StorageSecret, "hemocluster=", "Password=", name, slide.SampleId, "0.8414"], secret =>
        {
            Assert.DoesNotContain(secret, traceText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, metricText, StringComparison.OrdinalIgnoreCase);
        });
        // an id as a metric label would create a new time series for every slide or cell
        Assert.All([slide.Id, slide.FieldId, .. slide.CellIds], id => Assert.DoesNotContain($"{id}", metricText));
    }

    // reads the request and hangs up without an answer, as a server does that is shutting down
    private static async Task DropConnectionsAsync(TcpListener listener)
    {
        try
        {
            while (true)
            {
                using var connection = await listener.AcceptTcpClientAsync();
                _ = await connection.GetStream().ReadAsync(new byte[8192]);
            }
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
        {
            // the test is over
        }
    }

    private static string Text(IEnumerable<byte[]> requests) =>
        string.Join('\n', requests.Select(Encoding.UTF8.GetString));

    private static async Task<WebApplication> StartCollectorAsync(
        ConcurrentQueue<byte[]> traces, ConcurrentQueue<byte[]> metrics)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.MapPost("/v1/{signal}", async (string signal, HttpRequest request) =>
        {
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body);
            (signal == "traces" ? traces : metrics).Enqueue(body.ToArray());
        });
        await app.StartAsync();
        return app;
    }
}
