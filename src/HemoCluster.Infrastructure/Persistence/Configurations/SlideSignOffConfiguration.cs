using HemoCluster.Domain.Slides;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HemoCluster.Infrastructure.Persistence.Configurations;

internal sealed class SlideSignOffConfiguration : IEntityTypeConfiguration<SlideSignOff>
{
    public void Configure(EntityTypeBuilder<SlideSignOff> builder)
    {
        builder.ToTable("slide_sign_offs");
        builder.HasKey(signOff => signOff.SlideId);

        builder.Property(signOff => signOff.SlideId).HasColumnName("slide_id").ValueGeneratedNever();
        builder.Property(signOff => signOff.StateSha256).HasColumnName("state_sha256");
        builder.Property(signOff => signOff.FormatVersion).HasColumnName("format_version");
        builder.Property(signOff => signOff.SignedById).HasColumnName("signed_by_id");
        builder.Property(signOff => signOff.SignedBy).HasColumnName("signed_by");
        builder.Property(signOff => signOff.SignedAt).HasColumnName("signed_at");
    }
}
