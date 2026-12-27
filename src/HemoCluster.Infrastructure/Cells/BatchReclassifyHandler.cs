using HemoCluster.Application.Cells;
using HemoCluster.Domain.Cells;
using HemoCluster.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HemoCluster.Infrastructure.Cells;

public sealed class BatchReclassifyHandler(HemoClusterDbContext db, ILogger<BatchReclassifyHandler> logger)
{
    public async Task<BatchReclassifyResult> HandleAsync(
        BatchReclassifyCommand command, CancellationToken cancellationToken)
    {
        var batchId = Guid.CreateVersion7();
        var expectedVersions = command.Cells.ToDictionary(cell => cell.Id, cell => cell.Version);
        var cellIds = expectedVersions.Keys.ToArray();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockOpenSlidesAsync(cellIds, cancellationToken);

        var cells = await db.Cells.Where(cell => cellIds.Contains(cell.Id)).ToListAsync(cancellationToken);
        if (cells.Count != cellIds.Length)
        {
            throw new CellsNotFoundException(cellIds.Except(cells.Select(cell => cell.Id)));
        }

        var stale = cells.Where(cell => cell.Version != expectedVersions[cell.Id]).Select(cell => cell.Id).ToList();
        if (stale.Count > 0)
        {
            throw new StaleCellsException(stale);
        }

        db.AuditLogs.AddRange(cells.Select(cell => cell.Review(command.NewClass, command.ReviewedBy, batchId)));
        await SaveAsync(cancellationToken);
        // a client disconnect here must not leave the commit outcome unknown
        await transaction.CommitAsync(CancellationToken.None);

        await RefreshMetricsAsync();

        return new BatchReclassifyResult(
            batchId, command.NewClass, [.. cells.Select(cell => new CellVersion(cell.Id, cell.Version))]);
    }

    // the lock keeps a slide from being signed off mid-review; a fixed order prevents deadlocks between batches
    private async Task LockOpenSlidesAsync(Guid[] cellIds, CancellationToken cancellationToken)
    {
        var slides = await db.Slides
            .FromSql($"""
                SELECT * FROM slides
                WHERE id IN (
                    SELECT f.slide_id
                    FROM detected_cells c
                    JOIN microscope_fields f ON f.id = c.field_id
                    WHERE c.id = ANY ({cellIds}))
                ORDER BY id
                FOR UPDATE
                """)
            .ToListAsync(cancellationToken);

        slides.ForEach(slide => slide.EnsureNotSignedOff());
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new StaleCellsException(exception.Entries.Select(entry => entry.Entity).OfType<DetectedCell>()
                .Select(cell => cell.Id));
        }
    }

    private async Task RefreshMetricsAsync()
    {
        try
        {
            // shortcut: every batch rescans all reviewed cells, move the refresh to a timer once it slows reviews down
            await db.Database.ExecuteSqlAsync(
                $"REFRESH MATERIALIZED VIEW CONCURRENTLY mv_model_metrics", CancellationToken.None);
        }
        catch (Exception exception)
        {
            // the review is already committed, so stale metrics must not report it as failed
            logger.LogError(exception, "Could not refresh model metrics, they stay stale until the next review");
        }
    }
}
