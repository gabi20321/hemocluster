using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using HemoCluster.IntegrationTests;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

// one database, one storage and one api for all test classes, which run at the same time.
// every test makes its own users and slides, so they do not affect each other
[assembly: AssemblyFixture(typeof(ApiFixture))]

namespace HemoCluster.IntegrationTests;

/// <summary>The real api, on a new database and storage that are deleted after the run.</summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string Password = "only-for-these-tests";
    public const string StorageSecret = "storage-secret-only-for-these-tests";

    private const string StorageUser = "integration-tests";
    private const string Bucket = "test-images";

    private static readonly string Root = FindRoot();

    private readonly PostgreSqlContainer _postgres =
        new PostgreSqlBuilder(ComposeImage("pgvector/pgvector")).Build();

    private readonly IContainer _minio = new ContainerBuilder(ComposeImage("pgsty/minio"))
        .WithCommand("server", "/data")
        .WithEnvironment("MINIO_ROOT_USER", StorageUser)
        .WithEnvironment("MINIO_ROOT_PASSWORD", StorageSecret)
        .WithPortBinding(9000, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
            request => request.ForPort(9000).ForPath("/minio/health/ready")))
        .Build();

    private WebApplicationFactory<Program>? _api;
    private int _lastAddress;

    public IServiceProvider Services => _api!.Services;

    public NpgsqlDataSource Database => Services.GetRequiredService<NpgsqlDataSource>();

    public string ConnectionString => _postgres.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _minio.StartAsync());
        await Task.WhenAll(
            RunSqlFileAsync("postgres", "infra/init.sql"),
            RunAsync(_minio, "sh", "-c",
                "mc alias set store http://127.0.0.1:9000 \"$MINIO_ROOT_USER\" \"$MINIO_ROOT_PASSWORD\""
                + $" && mc mb store/{Bucket}"));

        _api = CreateApi([]);
        // appsettings.json names the developer database, so make sure that no test can ever reach it
        Assert.Equal(new Uri($"tcp://{_postgres.Hostname}:{_postgres.GetMappedPublicPort(5432)}"),
            new Uri(Database.CreateConnection().DataSource));
    }

    public async ValueTask DisposeAsync()
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _minio.DisposeAsync().AsTask());
    }

    /// <summary>Another copy of the api with some settings changed, for tests that would disturb the shared one.</summary>
    public WebApplicationFactory<Program> CreateApi(Dictionary<string, string> changes)
    {
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:DefaultConnection"] = ConnectionString,
            ["ImageStorage:ServiceUrl"] = $"http://{_minio.Hostname}:{_minio.GetMappedPublicPort(9000)}",
            ["ImageStorage:Bucket"] = Bucket,
            ["ImageStorage:AccessKey"] = StorageUser,
            ["ImageStorage:SecretKey"] = StorageSecret,
            // a collector configured on this computer must not receive test data
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "",
            ["Logging:LogLevel:Default"] = "None"
        };
        foreach (var (key, value) in changes)
        {
            settings[key] = value;
        }

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // user secrets are only read in Development
            builder.UseEnvironment("IntegrationTests");
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter, ClientAddress>());
        });
    }

    /// <summary>A browser of its own: no login yet, and an own address, because sign-in is limited per address.</summary>
    public HttpClient CreateClient(WebApplicationFactory<Program>? api = null)
    {
        var client = (api ?? _api!).CreateClient();
        var number = Interlocked.Increment(ref _lastAddress);
        client.DefaultRequestHeaders.Add(ClientAddress.Header, $"10.0.{number / 250}.{(number % 250) + 1}");
        return client;
    }

    /// <summary>Signs up a new user, gives them the role directly in the database and returns their browser.</summary>
    public async Task<HttpClient> LoginAsync(string role, WebApplicationFactory<Program>? api = null)
    {
        var client = CreateClient(api);
        var username = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}";
        await client.PostAsJsonAsync("/api/v1/auth/register", new { username, password = Password })
            .ReadAsync(HttpStatusCode.Created);
        await using var connection = Database.CreateConnection();
        await connection.ExecuteAsync(
            "UPDATE users SET role = @role WHERE username = @username", new { role = role.ToUpperInvariant(), username });
        return client;
    }

    /// <summary>
    /// Uploads an image and writes cells for it, as the worker would after the analysis.
    /// The classes and vectors are made up and exist only in the test database.
    /// </summary>
    public async Task<TestSlide> CreateAnalysedSlideAsync(HttpClient reviewer, int cells = 4)
    {
        var sampleId = $"test-{Guid.NewGuid():N}";
        var upload = await reviewer.UploadAsync(sampleId, TestImage()).ReadAsync(HttpStatusCode.Accepted);
        var slideId = upload.GetProperty("slideId").GetGuid();
        var fieldId = upload.GetProperty("fieldId").GetGuid();

        await using var connection = Database.CreateConnection();
        await connection.ExecuteAsync(
            """
            INSERT INTO detected_cells (field_id, bbox_x, bbox_y, bbox_w, bbox_h, area_um2, circularity, nc_ratio,
                                        predicted_class, confidence, model_version, embedding)
            SELECT @fieldId, n * 20, 10, 15, 15, 80 + n, 0.9, 0.4, 'RBC', 0.75, 'made-up-for-tests',
                   (SELECT array_agg(sin(n * i))::real[]::vector FROM generate_series(1, 512) i)
            FROM generate_series(1, @cells) n;
            UPDATE processing_jobs SET status = 'DONE', finished_at = now() WHERE field_id = @fieldId;
            UPDATE slides SET status = 'REVIEW_REQUIRED' WHERE id = @slideId;
            """,
            new { slideId, fieldId, cells });
        var ids = await connection.QueryAsync<Guid>(
            "SELECT id FROM detected_cells WHERE field_id = @fieldId ORDER BY bbox_x", new { fieldId });
        return new TestSlide(sampleId, slideId, fieldId, [.. ids]);
    }

    /// <summary>The api only looks at the signature of an image, so random bytes after it make each one unique.</summary>
    public static byte[] TestImage() =>
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Guid.NewGuid().ToByteArray()];

    public async Task RunSqlFileAsync(string database, string path)
    {
        var target = $"/tmp/{Guid.NewGuid():N}.sql";
        await _postgres.CopyAsync(await File.ReadAllBytesAsync(Path.Combine(Root, path)), target);
        await RunAsync(_postgres, "psql", "-q", "-v", "ON_ERROR_STOP=1",
            "-U", PostgreSqlBuilder.DefaultUsername, "-d", database, "-f", target);
    }

    public static IEnumerable<string> Migrations() =>
        Directory.GetFiles(Path.Combine(Root, "infra", "migrations"), "*.sql").Order(StringComparer.Ordinal)
            .Select(path => Path.GetRelativePath(Root, path));

    private static async Task RunAsync(IContainer container, params string[] command)
    {
        var result = await container.ExecAsync(command);
        Assert.True(result.ExitCode == 0, $"{command[0]} failed: {result.Stderr}");
    }

    // read from the compose file, so the tests always use the same versions as the real setup
    private static string ComposeImage(string name) =>
        Regex.Match(File.ReadAllText(Path.Combine(Root, "docker-compose.yml")), $@"{Regex.Escape(name)}:\S+").Value;

    // from the source file, so it also works when the build output is somewhere else
    private static string FindRoot([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));

    private sealed class ClientAddress : IStartupFilter
    {
        public const string Header = "X-Test-Address";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                context.Connection.RemoteIpAddress =
                    IPAddress.TryParse(context.Request.Headers[Header], out var address) ? address : IPAddress.Loopback;
                return following(context);
            });
            next(app);
        };
    }
}

public sealed record TestSlide(string SampleId, Guid Id, Guid FieldId, Guid[] CellIds);

internal static class HttpExtensions
{
    public static Task<HttpResponseMessage> UploadAsync(
        this HttpClient client, string sampleId, byte[] image, string umPerPixel = "0.1")
    {
        var file = new ByteArrayContent(image);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return client.PostAsync("/api/v1/fields", new MultipartFormDataContent
        {
            { new StringContent(sampleId), "externalSampleId" },
            { new StringContent(umPerPixel), "umPerPixel" },
            { file, "file", "field.png" }
        });
    }

    /// <summary>The cells with the versions they have now, as the web page sends them.</summary>
    public static async Task<object[]> CellVersionsAsync(this HttpClient client, TestSlide slide)
    {
        var field = await client.GetAsync($"/api/v1/fields/{slide.FieldId}/cells").ReadAsync(HttpStatusCode.OK);
        return
        [
            .. field.GetProperty("cells").EnumerateArray().Select(cell => new
            {
                id = cell.GetProperty("id").GetGuid(),
                version = cell.GetProperty("version").GetUInt32()
            })
        ];
    }

    /// <summary>Checks the status and returns the json body, if there is one.</summary>
    public static async Task<JsonElement> ReadAsync(this Task<HttpResponseMessage> request, HttpStatusCode expected)
    {
        using var response = await request;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"expected {expected}, got {response.StatusCode}: {body}");
        return body == "" ? default : JsonSerializer.Deserialize<JsonElement>(body);
    }

    public static async Task AssertConflictAsync(this Task<HttpResponseMessage> request, string code) =>
        Assert.Equal(code, (await request.ReadAsync(HttpStatusCode.Conflict)).GetProperty("code").GetString());
}
