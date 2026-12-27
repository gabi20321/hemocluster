using System.Text.Json;
using System.Text.Json.Serialization;
using HemoCluster.Api.Background;
using HemoCluster.Api.Endpoints;
using HemoCluster.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment.ContentRootPath);
builder.Services.AddHostedService<LeaseReclaimService>();

// expose the same status names as the database, so api clients and sql never disagree
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper)));

var app = builder.Build();

app.UseExceptionHandler(new ExceptionHandlerOptions
{
    // keep malformed or oversized requests as 4xx instead of reporting them as server errors
    StatusCodeSelector = exception => exception is BadHttpRequestException badRequest
        ? badRequest.StatusCode
        : StatusCodes.Status500InternalServerError
});
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapFieldEndpoints();
app.MapSlideEndpoints();
app.MapCellEndpoints();
app.MapMetricsEndpoints();

app.Run();
