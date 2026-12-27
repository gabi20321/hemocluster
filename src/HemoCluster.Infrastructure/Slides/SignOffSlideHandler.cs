using HemoCluster.Application.Slides;
using HemoCluster.Domain.Slides;
using HemoCluster.Domain.Users;
using HemoCluster.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HemoCluster.Infrastructure.Slides;

public sealed class SignOffSlideHandler(HemoClusterDbContext db)
{
    /// <summary>Returns null when the slide does not exist.</summary>
    /// <param name="seenHash">Hash of the state the signer checked, so a later change is never signed unseen.</param>
    public async Task<SlideIntegrity?> HandleAsync(
        Guid slideId, string seenHash, Actor signer, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // reviews, undos and uploads take the same lock, so none of them can change the slide while it is signed
        var slide = (await db.Slides
            .FromSql($"SELECT * FROM slides WHERE id = {slideId} FOR UPDATE")
            .ToListAsync(cancellationToken)).SingleOrDefault();
        if (slide is null)
        {
            return null;
        }

        // postgres keeps microseconds, and the hash must match the stored time
        var now = DateTime.UtcNow;
        var signedAt = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
        slide.SignOff(signedAt);

        var state = (await SlideState.LoadAsync(transaction.GetDbTransaction(), slideId, cancellationToken))!;
        if (state.Cells.Count == 0)
        {
            throw new SlideNotReadyException(slide.ExternalSampleId, "it has no analysed cells.");
        }

        if (state.Fields.Any(field => field.ContentSha256 is null))
        {
            throw new SlideNotReadyException(
                slide.ExternalSampleId, "an older image has no recorded hash yet. Run migrate_images.py first.");
        }

        if (state.ComputeHash() != seenHash)
        {
            throw new SlideChangedException(slide.ExternalSampleId);
        }

        var hash = (state with
        {
            Slide = state.Slide with { Status = "SIGNED_OFF" },
            Signature = new SlideState.SignatureRow("", signer.Id, signer.Name, signedAt)
        }).ComputeHash();

        db.SignOffs.Add(new SlideSignOff(slideId, hash, SlideState.FormatVersion, signer, signedAt));
        await db.SaveChangesAsync(cancellationToken);
        // a client disconnect here must not leave the commit outcome unknown
        await transaction.CommitAsync(CancellationToken.None);

        return new SlideIntegrity(
            IntegrityStatus.Valid, hash, hash, signer.Name, signedAt,
            state.Cells.Count, state.Cells.Count(cell => cell.FinalClass is not null));
    }
}
