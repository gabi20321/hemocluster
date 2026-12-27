using System.Text.Json;
using System.Text.Json.Serialization;
using HemoCluster.Api;
using HemoCluster.Api.Auth;
using HemoCluster.Api.Background;
using HemoCluster.Api.Endpoints;
using HemoCluster.Application.Storage;
using HemoCluster.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    if (context.Exception is StorageUnavailableException unavailable)
    {
        context.ProblemDetails.Detail = unavailable.Message;
        context.ProblemDetails.Extensions["code"] = "STORAGE_UNAVAILABLE";
    }
});
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHostedService<LeaseReclaimService>();
builder.Services.AddLogin();
builder.Services.AddRateLimits();
builder.Services.AddHealth();
builder.Services.AddTelemetry(builder.Configuration);

// expose the same status names as the database, so api clients and sql never disagree
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper)));

var app = builder.Build();

if (UserCommands.Handles(args))
{
    return await UserCommands.RunAsync(app.Services, args);
}

app.UseExceptionHandler(new ExceptionHandlerOptions
{
    // keep malformed or oversized requests as 4xx instead of reporting them as server errors
    StatusCodeSelector = exception => exception switch
    {
        BadHttpRequestException badRequest => badRequest.StatusCode,
        StorageUnavailableException => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError
    }
});
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseSameOriginChanges();
app.UseAuthentication();
app.UseAuthorization();
// after the login, because most limits count per user
app.UseRateLimiter();

app.MapHealth();
app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapFieldEndpoints();
app.MapSlideEndpoints();
app.MapExportEndpoints();
app.MapCellEndpoints();
app.MapMetricsEndpoints();

app.Run();
return 0;
