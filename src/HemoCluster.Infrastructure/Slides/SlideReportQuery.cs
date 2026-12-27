using System.Data;
using Npgsql;

namespace HemoCluster.Infrastructure.Slides;

public sealed record SlideReport(string ExternalSampleId, byte[] Pdf);

public sealed class SlideReportQuery(NpgsqlDataSource dataSource)
{
    /// <summary>Returns null when the slide does not exist.</summary>
    public async Task<SlideReport?> ExecuteAsync(Guid slideId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        // one snapshot, so the counts, the reviews and the signature describe the same moment
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);

        if (await SlideState.LoadAsync(transaction, slideId, cancellationToken) is not { } state)
        {
            return null;
        }

        var summary = (await SlideSummaryQuery.LoadAsync(transaction, slideId, cancellationToken))!;

        return new SlideReport(
            state.Slide.ExternalSampleId,
            SlideReportDocument.Create(state, summary, SlideIntegrityQuery.Check(state), DateTime.UtcNow));
    }
}
