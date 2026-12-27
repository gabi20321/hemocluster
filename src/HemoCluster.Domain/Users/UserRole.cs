namespace HemoCluster.Domain.Users;

/// <summary>Each role can do everything the one before it can.</summary>
public enum UserRole
{
    Viewer,
    Reviewer,
    Admin
}
