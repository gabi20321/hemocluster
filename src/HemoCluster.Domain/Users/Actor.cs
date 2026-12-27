namespace HemoCluster.Domain.Users;

/// <summary>The logged in user behind a change. The name is stored next to the id, so records stay readable.</summary>
public sealed record Actor(Guid Id, string Name);
