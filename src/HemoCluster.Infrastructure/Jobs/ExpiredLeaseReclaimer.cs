using Dapper;
using Npgsql;

namespace HemoCluster.Infrastructure.Jobs;

public sealed record ReclaimedJob(Guid Id, string Status, int Attempts);

public sealed class ExpiredLeaseReclaimer(NpgsqlDataSource dataSource)
{
    // slides are locked before jobs, the same order the worker uses when it finishes a job
    private const string LockSlidesSql = """
        SELECT id FROM slides
        WHERE id IN (
            SELECT f.slide_id
            FROM processing_jobs j
            JOIN microscope_fields f ON f.id = j.field_id
            WHERE j.status = 'PROCESSING' AND j.locked_until < now())
        ORDER BY id
        FOR UPDATE
        """;

    // attempts stays unchanged because the worker increments it on every claim
    private const string ReclaimSql = """
        UPDATE processing_jobs j
        SET status = CASE WHEN j.attempts >= j.max_attempts THEN 'DEAD_LETTER' ELSE 'QUEUED' END,
            finished_at = CASE WHEN j.attempts >= j.max_attempts THEN now() END,
            locked_until = NULL,
            error_message = 'the worker stopped responding before finishing this job'
        FROM microscope_fields f
        WHERE f.id = j.field_id
          AND f.slide_id = ANY (@slideIds)
          AND j.status = 'PROCESSING' AND j.locked_until < now()
        RETURNING j.id AS Id, j.status AS Status, j.attempts AS Attempts
        """;

    // a dead letter can be the last open job of a slide, which then has to move on to review
    private const string ReleaseSlidesSql = """
        UPDATE slides s
        SET status = 'REVIEW_REQUIRED', updated_at = now()
        WHERE s.id = ANY (@slideIds) AND s.status IN ('QUEUED', 'PROCESSING')
          AND NOT EXISTS (
              SELECT 1
              FROM processing_jobs j
              JOIN microscope_fields f ON f.id = j.field_id
              WHERE f.slide_id = s.id AND j.status IN ('QUEUED', 'PROCESSING'))
        """;

    public async Task<IReadOnlyList<ReclaimedJob>> ExecuteAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        CommandDefinition Command(string sql, object? parameters = null) => new(
            sql, parameters, transaction, cancellationToken: cancellationToken);

        var slideIds = (await connection.QueryAsync<Guid>(Command(LockSlidesSql))).ToArray();
        if (slideIds.Length == 0)
        {
            return [];
        }

        var jobs = (await connection.QueryAsync<ReclaimedJob>(Command(ReclaimSql, new { slideIds }))).AsList();
        await connection.ExecuteAsync(Command(ReleaseSlidesSql, new { slideIds }));
        await transaction.CommitAsync(cancellationToken);

        return jobs;
    }
}
