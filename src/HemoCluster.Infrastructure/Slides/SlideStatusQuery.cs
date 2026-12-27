using HemoCluster.Application.Slides;
using HemoCluster.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HemoCluster.Infrastructure.Slides;

public sealed class SlideStatusQuery(HemoClusterDbContext db)
{
    public async Task<SlideStatusResponse?> ExecuteAsync(Guid slideId, CancellationToken cancellationToken)
    {
        var slide = await db.Slides.AsNoTracking()
            .SingleOrDefaultAsync(slide => slide.Id == slideId, cancellationToken);

        if (slide is null)
        {
            return null;
        }

        var fields = await (
            from field in db.Fields
            join job in db.Jobs on field.Id equals job.FieldId
            where field.SlideId == slideId
            orderby job.CreatedAt, job.Id
            select new FieldJobStatus(
                field.Id, job.Id, job.Status, job.Attempts, field.QualityScore, job.ErrorMessage))
            .ToListAsync(cancellationToken);

        var signOff = await db.SignOffs.AsNoTracking()
            .SingleOrDefaultAsync(signOff => signOff.SlideId == slideId, cancellationToken);

        return new SlideStatusResponse(
            slide.Id, slide.ExternalSampleId, slide.Status, slide.CreatedAt, slide.UpdatedAt,
            signOff?.SignedBy, signOff?.SignedAt, fields);
    }
}
