namespace HemoCluster.Application.Slides;

public enum IntegrityStatus
{
    NotSigned,
    Valid,
    Mismatch
}

/// <param name="StateHash">Hash of the slide as it is now. A sign-off has to send it back, so nobody signs a state they did not see.</param>
/// <param name="SignedHash">Null when not signed, or when a signed off slide lost its signature.</param>
public sealed record SlideIntegrity(
    IntegrityStatus Status,
    string StateHash,
    string? SignedHash,
    string? SignedBy,
    DateTimeOffset? SignedAt,
    int CellCount,
    int ReviewedCellCount);
