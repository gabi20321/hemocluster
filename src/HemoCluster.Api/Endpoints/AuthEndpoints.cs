using System.Security.Claims;
using HemoCluster.Api.Auth;
using HemoCluster.Domain.Users;
using HemoCluster.Infrastructure.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HemoCluster.Api.Endpoints;

internal sealed record LoginRequest(string? Username, string? Password);

// has no role on purpose, so a role that a client sends is ignored
internal sealed record RegisterRequest(string? Username, string? Password);

internal sealed record SessionResponse(string Username, UserRole Role);

internal static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/api/v1/auth/login", LoginAsync)
            .WithName("Login")
            .AllowAnonymous()
            .RequireRateLimiting(RateLimits.Login)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        routes.MapPost("/api/v1/auth/register", RegisterAsync)
            .WithName("Register")
            .AllowAnonymous()
            .RequireRateLimiting(RateLimits.Register)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        routes.MapPost("/api/v1/auth/logout", Logout)
            .WithName("Logout");

        routes.MapGet("/api/v1/auth/me", GetSession)
            .WithName("GetSession")
            .ProducesProblem(StatusCodes.Status401Unauthorized);
    }

    private static async Task<Results<Ok<SessionResponse>, ProblemHttpResult>> LoginAsync(
        LoginRequest request,
        UserStore users,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var username = request.Username?.Trim() ?? "";
        var password = request.Password ?? "";
        var user = UserCommands.IsValidUsername(username)
            ? await users.FindByNameAsync(username, cancellationToken)
            : null;

        // one answer for every reason, so it does not reveal which names exist or are disabled
        if (password.Length > Passwords.MaxLength || !Passwords.Verify(user, password) || user!.DisabledAt is not null)
        {
            return TypedResults.Problem(
                "The username or password is incorrect.", statusCode: StatusCodes.Status401Unauthorized);
        }

        await context.SignInAsync(user.ToPrincipal());
        return TypedResults.Ok(new SessionResponse(user.Username, user.Role));
    }

    private static async Task<Results<Created<SessionResponse>, ValidationProblem, ProblemHttpResult>> RegisterAsync(
        RegisterRequest request,
        UserStore users,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var username = request.Username?.Trim() ?? "";
        var password = request.Password ?? "";
        var errors = Validate(username, password);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        // always the lowest role, an admin decides who gets more
        var user = await users.CreateAsync(username, Passwords.Hash(password), UserRole.Viewer, cancellationToken);
        if (user is null)
        {
            return ConflictProblems.UsernameTaken(username);
        }

        await context.SignInAsync(user.ToPrincipal());
        return TypedResults.Created("/api/v1/auth/me", new SessionResponse(user.Username, user.Role));
    }

    private static Dictionary<string, string[]> Validate(string username, string password)
    {
        var errors = new Dictionary<string, string[]>();

        // plain ascii only, so nobody can register a name that looks like the name of another reviewer
        if (username.Length is < 3 or > 64
            || !username.All(character => char.IsAsciiLetterOrDigit(character) || "._-@".Contains(character)))
        {
            errors["username"] = ["The username needs 3 to 64 letters, digits or . _ - @"];
        }

        if (password.Length is < Passwords.MinLength or > Passwords.MaxLength)
        {
            errors["password"] = [$"The password needs {Passwords.MinLength} to {Passwords.MaxLength} characters."];
        }
        else if (password.Equals(username, StringComparison.OrdinalIgnoreCase))
        {
            errors["password"] = ["The password must be different from the username."];
        }

        return errors;
    }

    private static SignOutHttpResult Logout() => TypedResults.SignOut();

    private static Ok<SessionResponse> GetSession(ClaimsPrincipal user) => TypedResults.Ok(new SessionResponse(
        user.ToActor().Name, Enum.Parse<UserRole>(user.FindFirstValue(ClaimTypes.Role)!)));
}
