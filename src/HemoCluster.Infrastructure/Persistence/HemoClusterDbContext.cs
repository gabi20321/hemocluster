using HemoCluster.Domain.Cells;
using HemoCluster.Domain.Fields;
using HemoCluster.Domain.Jobs;
using HemoCluster.Domain.Slides;
using HemoCluster.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace HemoCluster.Infrastructure.Persistence;

public sealed class HemoClusterDbContext(DbContextOptions<HemoClusterDbContext> options) : DbContext(options)
{
    public DbSet<Slide> Slides => Set<Slide>();
    public DbSet<MicroscopeField> Fields => Set<MicroscopeField>();
    public DbSet<ProcessingJob> Jobs => Set<ProcessingJob>();
    public DbSet<DetectedCell> Cells => Set<DetectedCell>();
    public DbSet<HitlAuditLog> AuditLogs => Set<HitlAuditLog>();
    public DbSet<SlideSignOff> SignOffs => Set<SlideSignOff>();
    public DbSet<User> Users => Set<User>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(HemoClusterDbContext).Assembly);
}
