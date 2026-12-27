using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace HemoCluster.Api;

/// <summary>
/// Policies for expensive endpoints. Polling, status and image endpoints have none on purpose,
/// so several open tabs never run into a limit.
/// </summary>
// shortcut: the counters live in this process, move them to a shared store when several api instances run
internal static class RateLimits
{
    public const string Login = "login";
    public const string Register = "register";
    public const string Upload = "upload";
    public const string Similar = "similar";
    public const string Export = "export";

    public static void AddRateLimits(this IServiceCollection services) => services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = (context, cancellationToken) => RejectAsync(context);

        // shortcut: behind a reverse proxy every client has the proxy address, add forwarded headers when there is one
        options.AddPolicy(Login, context => Bucket(Address(context), burst: 10, refill: TimeSpan.FromSeconds(6)));
        options.AddPolicy(Register, context => Bucket(Address(context), burst: 5, refill: TimeSpan.FromMinutes(2)));
        options.AddPolicy(Upload, context => Bucket(UserId(context), burst: 20, refill: TimeSpan.FromSeconds(3)));
        options.AddPolicy(Similar, context => Bucket(UserId(context), burst: 60, refill: TimeSpan.FromSeconds(0.5)));
        options.AddPolicy(Export, context => Bucket(UserId(context), burst: 5, refill: TimeSpan.FromSeconds(12)));
    });

    /// <param name="refill">Time until one more request is allowed.</param>
    private static RateLimitPartition<string> Bucket(string key, int burst, TimeSpan refill) =>
        RateLimitPartition.GetTokenBucketLimiter(key, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = burst,
            TokensPerPeriod = 1,
            ReplenishmentPeriod = refill
        });

    private static string Address(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "";

    private static string UserId(HttpContext context) =>
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    private static async ValueTask RejectAsync(OnRejectedContext context)
    {
        var wait = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
            ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
            : 1;
        context.HttpContext.Response.Headers.RetryAfter = wait.ToString(CultureInfo.InvariantCulture);
        await TypedResults.Problem(
            $"Too many requests. Try again in {wait} {(wait == 1 ? "second" : "seconds")}.",
            statusCode: StatusCodes.Status429TooManyRequests,
            extensions: new Dictionary<string, object?> { ["code"] = "RATE_LIMITED" }).ExecuteAsync(context.HttpContext);
    }
}
