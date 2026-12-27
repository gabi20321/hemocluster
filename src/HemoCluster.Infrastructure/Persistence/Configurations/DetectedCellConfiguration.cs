using HemoCluster.Domain.Cells;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HemoCluster.Infrastructure.Persistence.Configurations;

// maps only what a review needs, so embeddings are never loaded; the worker inserts the rows
internal sealed class DetectedCellConfiguration : IEntityTypeConfiguration<DetectedCell>
{
    public void Configure(EntityTypeBuilder<DetectedCell> builder)
    {
        builder.ToTable("detected_cells");
        builder.HasKey(cell => cell.Id);

        builder.Property(cell => cell.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(cell => cell.PredictedClass).HasColumnName("predicted_class");
        builder.Property(cell => cell.FinalClass).HasColumnName("final_class");
        // npgsql maps a uint row version to the xmin system column
        builder.Property(cell => cell.Version).IsRowVersion();
    }
}
