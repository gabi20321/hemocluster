using HemoCluster.Application.Slides;
using HemoCluster.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HemoCluster.Infrastructure.Slides;

public sealed class SlideListQuery(HemoClusterDbContext db)
{
    // shortcut: only the newest slides are listed, add paging once older ones must be reachable
    private const int MaxSlides = 100;

    public async Task<IReadOnlyList<SlideListItem>> ExecuteAsync(CancellationToken cancellationToken) =>
        await db.Slides.AsNoTracking()
            .OrderByDescending(slide => slide.CreatedAt)
            .ThenBy(slide => slide.Id)
            .Take(MaxSlides)
            .Select(slide => new SlideListItem(
                slide.Id,
                slide.ExternalSampleId,
                slide.Status,
                slide.CreatedAt,
                db.Fields.Count(field => field.SlideId == slide.Id)))
            .ToListAsync(cancellationToken);
}
