using HemoCluster.Application.Cells;
using HemoCluster.Domain.Cells;
using HemoCluster.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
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
        return new BatchReclassifyResult(
            batchId, command.NewClass, await CommitAsync(transaction, cells, cancellationToken));
    }

    /// <summary>Restores every cell of a batch and logs the reversal; the original entries stay untouched.</summary>
    public async Task<BatchUndoResult> UndoAsync(BatchUndoCommand command, CancellationToken cancellationToken)
    {
        var batchId = Guid.CreateVersion7();
        var expectedVersions = command.Cells.ToDictionary(cell => cell.Id, cell => cell.Version);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entries = await db.AuditLogs.AsNoTracking()
            .Where(log => log.BatchId == command.BatchId && log.RevertsBatchId == null)
            .ToDictionaryAsync(log => log.CellId, cancellationToken);
        if (entries.Count == 0)
        {
            throw new BatchNotFoundException(command.BatchId);
        }

        var cellIds = entries.Keys.ToArray();
        await LockOpenSlidesAsync(cellIds, cancellationToken);

        var cells = await db.Cells.Where(cell => cellIds.Contains(cell.Id)).ToListAsync(cancellationToken);
        // a cell the client left out counts as changed, so a batch is never undone in part
        var stale = cells
            .Where(cell => !expectedVersions.TryGetValue(cell.Id, out var version) || version != cell.Version)
            .Select(cell => cell.Id).ToList();
        if (stale.Count > 0)
        {
            throw new StaleCellsException(stale);
        }

        // unchanged versions prove this batch came last, so every other review still in effect came before it
        var reviewedBefore = await db.AuditLogs
            .Where(log => cellIds.Contains(log.CellId)
                && log.BatchId != command.BatchId
                && log.RevertsBatchId == null
                && !db.AuditLogs.Any(undo => undo.RevertsBatchId == log.BatchId))
            .Select(log => log.CellId)
            .ToHashSetAsync(cancellationToken);

        db.AuditLogs.AddRange(cells.Select(cell =>
            cell.Undo(entries[cell.Id], reviewedBefore.Contains(cell.Id), command.ReviewedBy, batchId)));
        return new BatchUndoResult(
            batchId, command.BatchId, await CommitAsync(transaction, cells, cancellationToken));
    }

    private async Task<IReadOnlyList<CellVersion>> CommitAsync(
        IDbContextTransaction transaction, List<DetectedCell> cells, CancellationToken cancellationToken)
    {
        // confirming a class changes no value, but it must still give the cell a new version
        cells.ForEach(cell => db.Entry(cell).Property(entry => entry.FinalClass).IsModified = true);
        await SaveAsync(cancellationToken);
        // a client disconnect here must not leave the commit outcome unknown
        await transaction.CommitAsync(CancellationToken.None);

        await RefreshMetricsAsync();

        return [.. cells.Select(cell => new CellVersion(cell.Id, cell.Version))];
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
            throw new StaleCellsException(
                [.. exception.Entries.Select(entry => entry.Entity).OfType<DetectedCell>().Select(cell => cell.Id)]);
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
