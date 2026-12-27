using System.Security.Cryptography;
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
    /// <summary>
    /// Uploading the same image at the same scale to the same slide again returns the existing field,
    /// so a retry never creates a second one.
    /// </summary>
    public async Task<UploadFieldResult> HandleAsync(UploadFieldCommand command, CancellationToken cancellationToken)
    {
        var contentSha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(command.Content, cancellationToken));
        command.Content.Position = 0;

        // answers most retries without storing the image again
        var known = await FindUploadedAsync(command, contentSha256, cancellationToken);
        var imageRestored = false;
        if (known is not null)
        {
            // the content is the same, so this repairs the field without changing it
            if (!await storage.ExistsAsync(known.StorageKey, cancellationToken))
            {
                await storage.SaveAsync(known.StorageKey, command.Content, cancellationToken);
                logger.LogWarning("Restored missing image {StorageKey} from a repeated upload", known.StorageKey);
                imageRestored = true;
            }

            if (!known.NeedsNewJob)
            {
                return known.ToResult() with { ImageRestored = imageRestored };
            }
        }

        var fieldId = Guid.CreateVersion7();
        var storageKey = $"fields/{fieldId:N}{command.FileExtension}";
        var mustKeepImage = false;

        // a known field already has its image, only its job has to run again
        if (known is null)
        {
            await storage.SaveAsync(storageKey, command.Content, cancellationToken);
        }

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var slide = await GetOrCreateLockedSlideAsync(command.ExternalSampleId, cancellationToken);

            // look again under the slide lock, since a simultaneous upload may have finished first
            var existing = await FindUploadedAsync(command, contentSha256, cancellationToken);
            if (existing is { NeedsNewJob: false })
            {
                await transaction.RollbackAsync(CancellationToken.None);
                await DeleteUnusedAsync(storageKey);
                return existing.ToResult();
            }

            slide.AcceptNewField();

            var job = new ProcessingJob(existing?.FieldId ?? fieldId);
            db.Jobs.Add(job);
            if (existing is null)
            {
                db.Fields.Add(new MicroscopeField(fieldId, slide.Id, storageKey, command.UmPerPixel, contentSha256));
            }

            await db.SaveChangesAsync(cancellationToken);
            // when the connection drops during the commit, the field may exist, so its image must stay
            mustKeepImage = existing is null;
            // a client disconnect here must not leave the commit outcome unknown
            await transaction.CommitAsync(CancellationToken.None);

            if (existing is not null)
            {
                await DeleteUnusedAsync(storageKey);
            }

            return new UploadFieldResult(slide.Id, job.FieldId, job.Id, AlreadyUploaded: false)
            {
                ImageRestored = imageRestored
            };
        }
        catch when (!mustKeepImage)
        {
            await DeleteUnusedAsync(storageKey);
            throw;
        }
    }

    private Task<UploadedField?> FindUploadedAsync(
        UploadFieldCommand command, string contentSha256, CancellationToken cancellationToken) =>
        (from slide in db.Slides
         join field in db.Fields on slide.Id equals field.SlideId
         join job in db.Jobs on field.Id equals job.FieldId
         where slide.ExternalSampleId == command.ExternalSampleId
             && field.ContentSha256 == contentSha256
             && field.UmPerPixel == command.UmPerPixel
         // a field can have several jobs, and the last one is current
         orderby job.CreatedAt descending, job.Id descending
         select new UploadedField(slide.Id, field.Id, job.Id, field.StorageKey, job.Status, job.ErrorMessage))
        .FirstOrDefaultAsync(cancellationToken);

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

    private async Task DeleteUnusedAsync(string storageKey)
    {
        try
        {
            await storage.DeleteAsync(storageKey, CancellationToken.None);
        }
        catch (Exception exception)
        {
            // swallow so the caller still sees the original result or error
            logger.LogError(exception, "Could not delete unused image {StorageKey}", storageKey);
        }
    }

    private sealed record UploadedField(
        Guid SlideId, Guid FieldId, Guid JobId, string StorageKey, JobStatus JobStatus, string? ErrorMessage)
    {
        // set by image_loader.py in the worker
        private const string MissingImageError = "image file is missing";

        // other failures would only repeat, because the image is still the same
        public bool NeedsNewJob =>
            JobStatus == JobStatus.DeadLetter
            || (JobStatus == JobStatus.Failed && ErrorMessage == MissingImageError);

        public UploadFieldResult ToResult() => new(SlideId, FieldId, JobId, AlreadyUploaded: true);
    }
}
