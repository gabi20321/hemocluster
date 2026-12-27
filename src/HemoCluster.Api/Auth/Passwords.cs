using HemoCluster.Domain.Users;
using Microsoft.AspNetCore.Identity;

namespace HemoCluster.Api.Auth;

internal static class Passwords
{
    public const int MinLength = 12;
    public const int MaxLength = 256;

    private static readonly PasswordHasher<User> Hasher = new();
    private static readonly string UnknownUserHash = Hash(Guid.NewGuid().ToString());

    public static string Hash(string password) => Hasher.HashPassword(null!, password);

    /// <summary>Takes equally long for an unknown user, so the time does not reveal which names exist.</summary>
    public static bool Verify(User? user, string password) =>
        Hasher.VerifyHashedPassword(null!, user?.PasswordHash ?? UnknownUserHash, password)
            != PasswordVerificationResult.Failed
        && user is not null;
}
