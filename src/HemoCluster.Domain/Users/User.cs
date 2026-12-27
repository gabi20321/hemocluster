namespace HemoCluster.Domain.Users;

public sealed class User
{
    private User() { }

    public Guid Id { get; private set; }
    public string Username { get; private set; } = null!;
    public string PasswordHash { get; private set; } = null!;
    public UserRole Role { get; private set; }
    public DateTimeOffset? DisabledAt { get; private set; }
}
