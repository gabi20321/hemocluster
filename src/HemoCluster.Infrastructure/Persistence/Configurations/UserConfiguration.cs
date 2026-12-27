using HemoCluster.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HemoCluster.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");
        builder.HasKey(user => user.Id);

        builder.Property(user => user.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(user => user.Username).HasColumnName("username");
        builder.Property(user => user.PasswordHash).HasColumnName("password_hash");
        builder.Property(user => user.Role).HasColumnName("role")
            .HasConversion(new UpperSnakeEnumConverter<UserRole>());
        builder.Property(user => user.DisabledAt).HasColumnName("disabled_at");
    }
}
