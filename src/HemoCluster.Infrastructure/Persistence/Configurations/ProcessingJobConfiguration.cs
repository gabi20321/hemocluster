using HemoCluster.Domain.Fields;
using HemoCluster.Domain.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HemoCluster.Infrastructure.Persistence.Configurations;

internal sealed class ProcessingJobConfiguration : IEntityTypeConfiguration<ProcessingJob>
{
    public void Configure(EntityTypeBuilder<ProcessingJob> builder)
    {
        builder.ToTable("processing_jobs");
        builder.HasKey(job => job.Id);

        builder.Property(job => job.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(job => job.FieldId).HasColumnName("field_id");
        builder.Property(job => job.Status).HasColumnName("status")
            .HasConversion(new UpperSnakeEnumConverter<JobStatus>());
        builder.Property(job => job.Attempts).HasColumnName("attempts");
        // unset on insert, so the retry limit stays defined once in the sql schema
        builder.Property(job => job.MaxAttempts).HasColumnName("max_attempts").ValueGeneratedOnAdd();
        builder.Property(job => job.LockedUntil).HasColumnName("locked_until");
        builder.Property(job => job.ErrorMessage).HasColumnName("error_message");
        builder.Property(job => job.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        builder.Property(job => job.FinishedAt).HasColumnName("finished_at");

        // without this relationship ef could insert the job before its field and break the fk
        builder.HasOne<MicroscopeField>().WithMany().HasForeignKey(job => job.FieldId).OnDelete(DeleteBehavior.Restrict);
    }
}
