using HemoCluster.Application.Storage;
using HemoCluster.Infrastructure.Cells;
using HemoCluster.Infrastructure.Fields;
using HemoCluster.Infrastructure.Jobs;
using HemoCluster.Infrastructure.Metrics;
using HemoCluster.Infrastructure.Persistence;
using HemoCluster.Infrastructure.Slides;
using HemoCluster.Infrastructure.Storage;
using HemoCluster.Infrastructure.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace HemoCluster.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = Require(configuration, "ConnectionStrings:DefaultConnection");
        // read here, so a missing value stops the start instead of the first upload
        var imageStorage = new ImageStorageOptions
        {
            ServiceUrl = Require(configuration, "ImageStorage:ServiceUrl"),
            Bucket = Require(configuration, "ImageStorage:Bucket"),
            AccessKey = Require(configuration, "ImageStorage:AccessKey"),
            SecretKey = Require(configuration, "ImageStorage:SecretKey")
        };

        // ef core and dapper share one connection pool
        // named, because the default name is the connection string and telemetry includes the name
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString) { Name = "hemocluster" }.Build());
        services.AddDbContext<HemoClusterDbContext>((provider, options) =>
            options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>()));

        services.AddSingleton(Options.Create(imageStorage));
        services.AddSingleton<IImageStorage, S3ImageStorage>();

        services.AddScoped<UploadFieldHandler>();
        services.AddScoped<SlideListQuery>();
        services.AddScoped<SlideStatusQuery>();
        services.AddScoped<SlideSummaryQuery>();
        services.AddScoped<SlideIntegrityQuery>();
        services.AddScoped<SignOffSlideHandler>();
        services.AddScoped<SlideReportQuery>();
        services.AddScoped<TrainingCellsQuery>();
        services.AddScoped<SimilarCellsQuery>();
        services.AddScoped<FieldCellsQuery>();
        services.AddScoped<FieldImageQuery>();
        services.AddScoped<BatchReclassifyHandler>();
        services.AddScoped<ModelMetricsQuery>();
        services.AddScoped<UserStore>();
        services.AddSingleton<ExpiredLeaseReclaimer>();

        return services;
    }

    private static string Require(IConfiguration configuration, string key) =>
        configuration[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Missing configuration value '{key}'.");
}
