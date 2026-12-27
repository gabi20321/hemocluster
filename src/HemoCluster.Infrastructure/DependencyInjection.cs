using HemoCluster.Application.Storage;
using HemoCluster.Infrastructure.Cells;
using HemoCluster.Infrastructure.Fields;
using HemoCluster.Infrastructure.Jobs;
using HemoCluster.Infrastructure.Metrics;
using HemoCluster.Infrastructure.Persistence;
using HemoCluster.Infrastructure.Slides;
using HemoCluster.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HemoCluster.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        string contentRootPath)
    {
        var connectionString = Require(configuration, "ConnectionStrings:DefaultConnection");
        var storageRoot = Require(configuration, "ImageStorage:RootPath");

        // ef core and dapper share one connection pool
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddDbContext<HemoClusterDbContext>((provider, options) =>
            options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>()));

        // resolve against the content root so uploads do not depend on the launch directory
        services.Configure<ImageStorageOptions>(options =>
            options.RootPath = Path.GetFullPath(storageRoot, contentRootPath));
        services.AddSingleton<IImageStorage, LocalDiskImageStorage>();

        services.AddScoped<UploadFieldHandler>();
        services.AddScoped<SlideListQuery>();
        services.AddScoped<SlideStatusQuery>();
        services.AddScoped<SlideSummaryQuery>();
        services.AddScoped<SimilarCellsQuery>();
        services.AddScoped<FieldCellsQuery>();
        services.AddScoped<FieldImageQuery>();
        services.AddScoped<BatchReclassifyHandler>();
        services.AddScoped<ModelMetricsQuery>();
        services.AddSingleton<ExpiredLeaseReclaimer>();

        return services;
    }

    private static string Require(IConfiguration configuration, string key) =>
        configuration[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Missing configuration value '{key}'.");
}
