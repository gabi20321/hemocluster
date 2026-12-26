using HemoCluster.Application.Fields;
using HemoCluster.Application.Storage;
using HemoCluster.Domain.Fields;
using HemoCluster.Domain.Jobs;
using HemoCluster.Domain.Slides;
using HemoCluster.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HemoCluster.Infrastructure.Fields;

public sealed class UploadFieldHandler(
    HemoClusterDbContext db,
    IImageStorage storage,
    ILogger<UploadFieldHandler> logger)
{
    public async Task<UploadFieldResult> HandleAsync(UploadFieldCommand command, CancellationToken cancellationToken)
    {
        var fieldId = Guid.CreateVersion7();
        var storageKey = $"fields/{fieldId:N}{command.FileExtension}";

        await storage.SaveAsync(storageKey, command.Content, cancellationToken);

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var slide = await GetOrCreateLockedSlideAsync(command.ExternalSampleId, cancellationToken);
            slide.AcceptNewField();

            var job = new ProcessingJob(fieldId);
            db.Fields.Add(new MicroscopeField(fieldId, slide.Id, storageKey, command.UmPerPixel));
            db.Jobs.Add(job);

            await db.SaveChangesAsync(cancellationToken);
            // a client disconnect here must not leave the commit outcome unknown
            await transaction.CommitAsync(CancellationToken.None);

            return new UploadFieldResult(slide.Id, fieldId, job.Id);
        }
        catch
        {
            await DeleteOrphanAsync(storageKey);
            throw;
        }
    }

    // the upsert resolves concurrent first uploads and locks the row, so status changes cannot interleave
    private async Task<Slide> GetOrCreateLockedSlideAsync(string externalSampleId, CancellationToken cancellationToken)
    {
        var slides = await db.Slides
            .FromSql($"""
                INSERT INTO slides (id, external_sample_id)
                VALUES ({Guid.CreateVersion7()}, {externalSampleId})
                ON CONFLICT (external_sample_id) DO UPDATE SET updated_at = now()
                RETURNING *
                """)
            .ToListAsync(cancellationToken);

        return slides.Single();
    }

    private async Task DeleteOrphanAsync(string storageKey)
    {
        try
        {
            await storage.DeleteAsync(storageKey, CancellationToken.None);
        }
        catch (Exception exception)
        {
            // swallow so the caller still sees the original database error
            logger.LogError(exception, "Could not delete orphan image {StorageKey}", storageKey);
        }
    }
}
