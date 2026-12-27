using System.Security.Claims;
using HemoCluster.Api.Auth;
using HemoCluster.Domain.Users;
using HemoCluster.Infrastructure.Users;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HemoCluster.Api.Endpoints;

internal sealed record UserResponse(Guid Id, string Username, UserRole Role, bool Disabled);

internal sealed record RoleRequest(UserRole? Role);

internal static class UserEndpoints
{
    public static void MapUserEndpoints(this IEndpointRouteBuilder routes)
    {
        var users = routes.MapGroup("/api/v1/users").RequireAuthorization(AuthSetup.AdminPolicy);

        users.MapGet("", GetAllAsync)
            .WithName("GetUsers");

        users.MapPut("/{id:guid}/role", SetRoleAsync)
            .WithName("SetUserRole")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Ok<IEnumerable<UserResponse>>> GetAllAsync(
        UserStore users,
        CancellationToken cancellationToken) =>
        TypedResults.Ok((await users.ListAsync(cancellationToken))
            .Select(user => new UserResponse(user.Id, user.Username, user.Role, user.DisabledAt is not null)));

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> SetRoleAsync(
        Guid id,
        RoleRequest request,
        ClaimsPrincipal user,
        UserStore users,
        CancellationToken cancellationToken)
    {
        // the json converter also accepts numbers, even ones that are no role
        if (request.Role is not { } role || !Enum.IsDefined(role))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["role"] = ["One of VIEWER, REVIEWER or ADMIN is required."]
            });
        }

        // otherwise the only admin could lock everyone out of this page
        if (id == user.ToActor().Id)
        {
            return ConflictProblems.OwnRole();
        }

        return await users.SetRoleAsync(id, role, cancellationToken)
            ? TypedResults.NoContent()
            : TypedResults.Problem($"User '{id}' was not found.", statusCode: StatusCodes.Status404NotFound);
    }
}
