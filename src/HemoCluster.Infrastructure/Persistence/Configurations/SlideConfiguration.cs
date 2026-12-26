using HemoCluster.Domain.Slides;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HemoCluster.Infrastructure.Persistence.Configurations;

internal sealed class SlideConfiguration : IEntityTypeConfiguration<Slide>
{
    public void Configure(EntityTypeBuilder<Slide> builder)
    {
        builder.ToTable("slides");
        builder.HasKey(slide => slide.Id);
        builder.HasIndex(slide => slide.ExternalSampleId).IsUnique();

        builder.Property(slide => slide.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(slide => slide.ExternalSampleId).HasColumnName("external_sample_id");
        builder.Property(slide => slide.Status).HasColumnName("status")
            .HasConversion(new UpperSnakeEnumConverter<SlideStatus>());
        builder.Property(slide => slide.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(slide => slide.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
    }
}
