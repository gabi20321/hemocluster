using HemoCluster.Domain.Cells;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HemoCluster.Infrastructure.Persistence.Configurations;

internal sealed class HitlAuditLogConfiguration : IEntityTypeConfiguration<HitlAuditLog>
{
    public void Configure(EntityTypeBuilder<HitlAuditLog> builder)
    {
        builder.ToTable("hitl_audit_logs");
        builder.HasKey(log => log.Id);

        builder.Property(log => log.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(log => log.BatchId).HasColumnName("batch_id");
        builder.Property(log => log.CellId).HasColumnName("cell_id");
        builder.Property(log => log.PreviousClass).HasColumnName("previous_class");
        builder.Property(log => log.NewClass).HasColumnName("new_class");
        builder.Property(log => log.ReviewedBy).HasColumnName("reviewed_by");
        builder.Property(log => log.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(log => log.RevertsBatchId).HasColumnName("reverts_batch_id");
        builder.Property(log => log.ReviewerId).HasColumnName("reviewer_id");

        builder.HasOne<DetectedCell>().WithMany().HasForeignKey(log => log.CellId).OnDelete(DeleteBehavior.Restrict);
    }
}
