using System.Data;
using HemoCluster.Application.Slides;
using Npgsql;

namespace HemoCluster.Infrastructure.Slides;

public sealed class SlideIntegrityQuery(NpgsqlDataSource dataSource)
{
    public async Task<SlideIntegrity?> ExecuteAsync(Guid slideId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        // one snapshot, so a review saved in between cannot look like tampering
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);

        return await SlideState.LoadAsync(transaction, slideId, cancellationToken) is { } state
            ? Check(state)
            : null;
    }

    internal static SlideIntegrity Check(SlideState state)
    {
        var hash = state.ComputeHash();
        var signature = state.Signature;
        var status = signature is not null
            ? signature.StateSha256 == hash ? IntegrityStatus.Valid : IntegrityStatus.Mismatch
            // a signed off slide without a signature has lost it
            : state.Slide.Status == "SIGNED_OFF" ? IntegrityStatus.Mismatch : IntegrityStatus.NotSigned;

        return new SlideIntegrity(
            status, hash, signature?.StateSha256, signature?.SignedBy, signature?.SignedAt,
            state.Cells.Count, state.Cells.Count(cell => cell.FinalClass is not null));
    }
}
