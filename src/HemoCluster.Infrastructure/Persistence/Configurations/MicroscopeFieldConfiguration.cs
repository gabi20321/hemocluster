using HemoCluster.Domain.Fields;
using HemoCluster.Domain.Slides;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HemoCluster.Infrastructure.Persistence.Configurations;

internal sealed class MicroscopeFieldConfiguration : IEntityTypeConfiguration<MicroscopeField>
{
    public void Configure(EntityTypeBuilder<MicroscopeField> builder)
    {
        builder.ToTable("microscope_fields");
        builder.HasKey(field => field.Id);

        builder.Property(field => field.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(field => field.SlideId).HasColumnName("slide_id");
        builder.Property(field => field.StorageKey).HasColumnName("storage_key");
        builder.Property(field => field.UmPerPixel).HasColumnName("um_per_pixel");
        builder.Property(field => field.ContentSha256).HasColumnName("content_sha256");
        builder.Property(field => field.QualityScore).HasColumnName("quality_score");
        builder.Property(field => field.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");

        builder.HasOne<Slide>().WithMany().HasForeignKey(field => field.SlideId).OnDelete(DeleteBehavior.Restrict);
    }
}
