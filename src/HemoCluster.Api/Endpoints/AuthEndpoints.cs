using System.Security.Claims;
using HemoCluster.Api.Auth;
using HemoCluster.Domain.Users;
using HemoCluster.Infrastructure.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HemoCluster.Api.Endpoints;

internal sealed record LoginRequest(string? Username, string? Password);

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

    private static SignOutHttpResult Logout() => TypedResults.SignOut();

    private static Ok<SessionResponse> GetSession(ClaimsPrincipal user) => TypedResults.Ok(new SessionResponse(
        user.ToActor().Name, Enum.Parse<UserRole>(user.FindFirstValue(ClaimTypes.Role)!)));
}
