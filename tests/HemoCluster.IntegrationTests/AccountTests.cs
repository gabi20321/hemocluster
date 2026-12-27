using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HemoCluster.IntegrationTests;

public sealed class AccountTests(ApiFixture fixture)
{
    // who may call what; a new endpoint fails the test below until it is listed here
    private static readonly Dictionary<string, string> LowestRole = new()
    {
        ["GET /health/live"] = "",
        ["GET /health/ready"] = "",
        ["POST /api/v1/auth/login"] = "",
        ["POST /api/v1/auth/register"] = "",
        ["GET /api/v1/auth/me"] = "Viewer",
        ["GET /api/v1/slides"] = "Viewer",
        ["GET /api/v1/slides/{id:guid}/status"] = "Viewer",
        ["GET /api/v1/slides/{id:guid}/summary"] = "Viewer",
        ["GET /api/v1/slides/{id:guid}/integrity"] = "Viewer",
        ["GET /api/v1/fields/{id:guid}/cells"] = "Viewer",
        ["GET /api/v1/fields/{id:guid}/image"] = "Viewer",
        ["GET /api/v1/cells/{id:guid}/similar"] = "Viewer",
        ["GET /api/v1/metrics/models"] = "Viewer",
        ["POST /api/v1/fields"] = "Reviewer",
        ["POST /api/v1/cells/batch-reclassify"] = "Reviewer",
        ["POST /api/v1/cells/batch-reclassify/{batchId:guid}/undo"] = "Reviewer",
        ["GET /api/v1/slides/{id:guid}/report.pdf"] = "Reviewer",
        ["GET /api/v1/exports/active-learning"] = "Reviewer",
        ["POST /api/v1/slides/{id:guid}/sign-off"] = "Admin",
        ["GET /api/v1/users"] = "Admin",
        ["PUT /api/v1/users/{id:guid}/role"] = "Admin",
        // last, because it ends the login that the other calls use
        ["POST /api/v1/auth/logout"] = "Viewer"
    };

    [Fact]
    public async Task Sign_up_always_creates_a_viewer()
    {
        var client = fixture.CreateClient();
        var username = $"new-{Guid.NewGuid():N}";

        var session = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { username, password = ApiFixture.Password, role = "ADMIN" }).ReadAsync(HttpStatusCode.Created);

        Assert.Equal("VIEWER", session.GetProperty("role").GetString());
        await using var connection = fixture.Database.CreateConnection();
        Assert.Equal("VIEWER", await connection.QuerySingleAsync<string>(
            "SELECT role FROM users WHERE username = @username", new { username }));
        // the sign-up is also the login
        Assert.Equal(username, (await client.GetAsync("/api/v1/auth/me").ReadAsync(HttpStatusCode.OK))
            .GetProperty("username").GetString());
    }

    [Fact]
    public async Task A_taken_name_is_a_conflict_even_when_everyone_asks_at_once()
    {
        var name = $"twice-{Guid.NewGuid():N}";
        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(n => fixture.CreateClient().PostAsJsonAsync(
            "/api/v1/auth/register",
            new { username = n % 2 == 0 ? name : name.ToUpperInvariant(), password = $"{ApiFixture.Password}-{n}" })));

        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.Created);
        await Task.WhenAll(answers.Where(answer => answer.StatusCode != HttpStatusCode.Created)
            .Select(answer => Task.FromResult(answer).AssertConflictAsync("USERNAME_TAKEN")));
        await using var connection = fixture.Database.CreateConnection();
        Assert.Equal(1, await connection.QuerySingleAsync<int>(
            "SELECT count(*) FROM users WHERE lower(username) = @name", new { name }));
    }

    [Fact]
    public async Task Every_endpoint_accepts_only_the_roles_it_should()
    {
        var routes = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(endpoint =>
                (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                    .Select(method => $"{method} /{endpoint.RoutePattern.RawText!.Trim('/')}"));
        Assert.Equal(LowestRole.Keys.Order(), routes.Distinct().Order());

        string[] roles = ["", "Viewer", "Reviewer", "Admin"];
        await Task.WhenAll(roles.Select(async role =>
        {
            var client = role == "" ? fixture.CreateClient() : await fixture.LoginAsync(role);
            foreach (var (route, lowest) in LowestRole)
            {
                var parts = route.Split(' ');
                var path = parts[1].Replace("{id:guid}", $"{Guid.NewGuid()}").Replace("{batchId:guid}", $"{Guid.NewGuid()}");
                using var request = new HttpRequestMessage(new HttpMethod(parts[0]), path);
                if (parts[0] != "GET")
                {
                    // the upload only accepts forms, and anything else is refused before the role is checked
                    request.Content = path == "/api/v1/fields"
                        ? new MultipartFormDataContent { { new StringContent(""), "externalSampleId" } }
                        : JsonContent.Create(new { });
                }

                using var response = await client.SendAsync(request);

                var allowed = Array.IndexOf(roles, role) >= Array.IndexOf(roles, lowest);
                var refusal = role == "" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
                // an empty login is also refused with 401, but by the login itself
                var isLogin = path.EndsWith("/login", StringComparison.Ordinal);
                Assert.True(isLogin || allowed != (response.StatusCode == refusal),
                    $"{route} as '{role}': {response.StatusCode}");
            }
        }));
    }

    [Fact]
    public async Task A_promotion_applies_at_once_and_nobody_changes_their_own_role()
    {
        var admin = await fixture.LoginAsync("Admin");
        var person = await fixture.LoginAsync("Viewer");
        var name = (await person.GetAsync("/api/v1/auth/me").ReadAsync(HttpStatusCode.OK)).GetProperty("username").GetString();
        var own = (await admin.GetAsync("/api/v1/auth/me").ReadAsync(HttpStatusCode.OK)).GetProperty("username").GetString();
        var users = await admin.GetAsync("/api/v1/users").ReadAsync(HttpStatusCode.OK);
        Assert.DoesNotContain("password", users.GetRawText(), StringComparison.OrdinalIgnoreCase);
        string Id(string? username) => users.EnumerateArray()
            .Single(user => user.GetProperty("username").GetString() == username).GetProperty("id").GetString()!;

        await person.GetAsync("/api/v1/exports/active-learning").ReadAsync(HttpStatusCode.Forbidden);
        await admin.PutAsJsonAsync($"/api/v1/users/{Id(name)}/role", new { role = "REVIEWER" })
            .ReadAsync(HttpStatusCode.NoContent);

        Assert.Equal(HttpStatusCode.OK, (await person.GetAsync("/api/v1/exports/active-learning")).StatusCode);
        await admin.PutAsJsonAsync($"/api/v1/users/{Id(own)}/role", new { role = "VIEWER" }).AssertConflictAsync("OWN_ROLE");
    }

    [Fact]
    public async Task Too_many_logins_from_one_address_are_refused_and_others_are_not()
    {
        var attacker = fixture.CreateClient();
        var guess = new { username = "nobody", password = "wrong-password" };
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await attacker.PostAsJsonAsync("/api/v1/auth/login", guess).ReadAsync(HttpStatusCode.Unauthorized);
        }

        using var refused = await attacker.PostAsJsonAsync("/api/v1/auth/login", guess);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.InRange(refused.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 6);
        Assert.Equal("RATE_LIMITED",
            (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        await fixture.CreateClient().PostAsJsonAsync("/api/v1/auth/login", guess).ReadAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Polling_is_never_limited_even_after_the_same_user_reached_another_limit()
    {
        var reviewer = await fixture.LoginAsync("Reviewer");
        var slide = await fixture.CreateAnalysedSlideAsync(reviewer);
        for (var download = 0; download < 5; download++)
        {
            Assert.Equal(HttpStatusCode.OK, (await reviewer.GetAsync("/api/v1/exports/active-learning")).StatusCode);
        }

        await reviewer.GetAsync($"/api/v1/slides/{slide.Id}/report.pdf").ReadAsync(HttpStatusCode.TooManyRequests);

        // three open tabs for one minute, each asking every 3 seconds, sent without the waiting
        string[] polled = ["/api/v1/slides", $"/api/v1/slides/{slide.Id}/status", $"/api/v1/slides/{slide.Id}/summary"];
        for (var round = 0; round < 20; round++)
        {
            var answers = await Task.WhenAll(polled.SelectMany(path => Enumerable.Repeat(path, 3)).Select(reviewer.GetAsync));
            Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.StatusCode));
        }
    }
}
