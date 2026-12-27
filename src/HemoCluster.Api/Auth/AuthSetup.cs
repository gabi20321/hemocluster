using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using HemoCluster.Domain.Users;
using HemoCluster.Infrastructure.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;

namespace HemoCluster.Api.Auth;

internal static class AuthSetup
{
    public const string ReviewerPolicy = "Reviewer";
    public const string AdminPolicy = "Admin";

    private const string PasswordStampClaim = "password_stamp";

    public static void AddLogin(this IServiceCollection services)
    {
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.Cookie.Name = "hemocluster";
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.Events.OnValidatePrincipal = RefreshUserAsync;
            // the default is a redirect to a login page, which an api does not have
            options.Events.OnRedirectToLogin = context =>
                RefuseAsync(context.HttpContext, StatusCodes.Status401Unauthorized, "Log in to continue.");
            options.Events.OnRedirectToAccessDenied = context =>
                RefuseAsync(context.HttpContext, StatusCodes.Status403Forbidden, "Your account is not allowed to do this.");
        });

        services.AddAuthorizationBuilder()
            // applies to every endpoint that says nothing else, so a new one is never open by accident
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(ReviewerPolicy, policy => policy.RequireRole(nameof(UserRole.Reviewer), nameof(UserRole.Admin)))
            .AddPolicy(AdminPolicy, policy => policy.RequireRole(nameof(UserRole.Admin)));
    }

    /// <summary>
    /// Refuses changes sent by pages of other origins. The cookie alone does not stop them,
    /// because to a browser every port of localhost is the same site.
    /// </summary>
    public static void UseSameOriginChanges(this IApplicationBuilder app) => app.Use((context, next) =>
        IsSafe(context.Request)
            ? next(context)
            : RefuseAsync(context, StatusCodes.Status403Forbidden, "Changes from other sites are not accepted."));

    public static ClaimsPrincipal ToPrincipal(this User user) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role.ToString()),
            new Claim(PasswordStampClaim, PasswordStamp(user))
        ],
        CookieAuthenticationDefaults.AuthenticationScheme));

    public static Actor ToActor(this ClaimsPrincipal principal) => new(
        Guid.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!),
        principal.FindFirstValue(ClaimTypes.Name)!);

    // asks the database on every request, so a disabled user, new role or new password applies at once
    private static async Task RefreshUserAsync(CookieValidatePrincipalContext context)
    {
        var users = context.HttpContext.RequestServices.GetRequiredService<UserStore>();
        var user = await users.FindAsync(context.Principal!.ToActor().Id, context.HttpContext.RequestAborted);

        if (user is { DisabledAt: null }
            && context.Principal!.FindFirstValue(PasswordStampClaim) == PasswordStamp(user))
        {
            context.ReplacePrincipal(user.ToPrincipal());
            return;
        }

        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync();
    }

    private static string PasswordStamp(User user) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user.PasswordHash)));

    private static bool IsSafe(HttpRequest request)
    {
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method))
        {
            return true;
        }

        // set by the browser itself, and still correct behind a proxy that changes the host
        if (request.Headers["Sec-Fetch-Site"].ToString() is { Length: > 0 } site)
        {
            return site is "same-origin" or "none";
        }

        // older browsers send only the origin, and tools such as curl send neither
        return request.Headers.Origin.ToString() is not { Length: > 0 } origin
            || (Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.Authority == request.Host.Value);
    }

    private static Task RefuseAsync(HttpContext context, int status, string detail) =>
        TypedResults.Problem(detail, statusCode: status).ExecuteAsync(context);
}
