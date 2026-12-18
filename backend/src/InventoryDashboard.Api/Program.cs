using InventoryDashboard.Api;
using InventoryDashboard.Api.Authentication;
using InventoryDashboard.Api.Diagnostics;
using InventoryDashboard.Infrastructure;
using InventoryDashboard.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using System.Diagnostics;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.Configure(options =>
    options.ActivityTrackingOptions =
        ActivityTrackingOptions.TraceId |
        ActivityTrackingOptions.SpanId |
        ActivityTrackingOptions.ParentId);
var configuredOtlpEndpoint = builder.Configuration["OpenTelemetry:Otlp:Endpoint"]
    ?? builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
Uri? otlpEndpoint = null;
if (!string.IsNullOrWhiteSpace(configuredOtlpEndpoint))
{
    if (!Uri.TryCreate(configuredOtlpEndpoint, UriKind.Absolute, out otlpEndpoint) ||
        otlpEndpoint.Scheme is not ("http" or "https"))
    {
        throw new InvalidOperationException(
            "OpenTelemetry OTLP endpoint must be an absolute HTTP or HTTPS URL.");
    }
}

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("inventory-dashboard-api"))
    .WithTracing(tracing =>
    {
        tracing
            .AddAspNetCoreInstrumentation()
            .AddEntityFrameworkCoreInstrumentation();

        if (builder.Configuration.GetValue<bool>("OpenTelemetry:Tracing:ConsoleExporter"))
        {
            tracing.AddConsoleExporter();
        }

        if (otlpEndpoint is not null)
        {
            tracing.AddOtlpExporter(options => options.Endpoint = otlpEndpoint);
        }
    });

builder.Services.AddControllers();
builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var errors = context.ModelState
            .Where(entry => entry.Value?.Errors.Count > 0)
            .GroupBy(entry => JsonNamingPolicy.CamelCase.ConvertName(entry.Key))
            .ToDictionary(
                group => group.Key,
                group => group.SelectMany(entry => entry.Value!.Errors)
                    .Select(error => string.IsNullOrWhiteSpace(error.ErrorMessage)
                        ? "The supplied value is invalid."
                        : error.ErrorMessage)
                    .ToArray());
        var problem = new ValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "One or more fields are invalid.",
            Instance = context.HttpContext.Request.Path
        };
        problem.Extensions["code"] = "validation_error";
        problem.Extensions["correlationId"] =
            context.HttpContext.Response.Headers["X-Correlation-ID"].ToString();
        problem.Extensions["traceId"] = Activity.Current?.TraceId.ToString()
            ?? context.HttpContext.Response.Headers["X-Trace-ID"].ToString();
        return new BadRequestObjectResult(problem)
        {
            ContentTypes = { "application/problem+json" }
        };
    };
});
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        var components = document.Components ?? new OpenApiComponents();
        document.Components = components;
        components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
        components.SecuritySchemes["DevelopmentManager"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = "X-Manager-Id",
            Description = "Development-only manager identity header."
        };
        components.SecuritySchemes["DevelopmentApiKey"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = "X-API-Key",
            Description = "Development-only API key header."
        };
        components.Schemas["ProblemDetails"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["type"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uri-reference" },
                ["title"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                ["detail"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["instance"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uri-reference" },
                ["code"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["correlationId"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["traceId"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["errors"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    AdditionalProperties = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Array,
                        Items = new OpenApiSchema { Type = JsonSchemaType.String }
                    }
                }
            }
        };
        return Task.CompletedTask;
    });
    options.AddOperationTransformer((operation, context, _) =>
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var isCsvImport = metadata.OfType<ConsumesAttribute>()
            .Any(attribute => attribute.ContentTypes.Contains("multipart/form-data", StringComparer.OrdinalIgnoreCase));
        if (isCsvImport)
        {
            operation.Description =
                "UTF-8 CSV, maximum 5 MiB and 1,000 data rows. The entire batch is validated and committed atomically.";
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["multipart/form-data"] = new OpenApiMediaType
                    {
                        Schema = new OpenApiSchema
                        {
                            Type = JsonSchemaType.Object,
                            Required = new HashSet<string> { "file" },
                            Properties = new Dictionary<string, IOpenApiSchema>
                            {
                                ["file"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" }
                            }
                        }
                    }
                }
            };
        }

        if (metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any())
        {
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("DevelopmentManager", context.Document)] = [],
                [new OpenApiSecuritySchemeReference("DevelopmentApiKey", context.Document)] = []
            });
            var responses = operation.Responses ?? new OpenApiResponses();
            operation.Responses = responses;
            responses.TryAdd("401", new OpenApiResponse
            {
                Description = "Manager authentication is required."
            });
            responses.TryAdd("403", new OpenApiResponse
            {
                Description = "The manager is not authorized for the requested dealership."
            });
        }

        var operationResponses = operation.Responses ?? new OpenApiResponses();
        operation.Responses = operationResponses;
        foreach (var statusCode in new[] { "400", "401", "403", "404", "409", "413" })
        {
            if (operationResponses.TryGetValue(statusCode, out var response))
            {
                operationResponses[statusCode] = new OpenApiResponse
                {
                    Description = response.Description,
                    Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["application/problem+json"] = new OpenApiMediaType
                        {
                            Schema = new OpenApiSchemaReference("ProblemDetails", context.Document)
                        }
                    }
                };
            }
        }

        foreach (var response in operationResponses.Values.OfType<OpenApiResponse>())
        {
            response.Headers ??= new Dictionary<string, IOpenApiHeader>();
            response.Headers["X-Correlation-ID"] = new OpenApiHeader
            {
                Description = "Request correlation identifier.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String }
            };
            response.Headers["X-Trace-ID"] = new OpenApiHeader
            {
                Description = "W3C trace identifier for this request.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String }
            };
        }

        return Task.CompletedTask;
    });
});
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddSingleton<ApiTelemetry>();
builder.Services.AddAuthentication(DevelopmentApiKeyAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, DevelopmentApiKeyAuthenticationHandler>(
        DevelopmentApiKeyAuthenticationHandler.SchemeName,
        _ => { });
builder.Services.AddAuthorization();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseMiddleware<CorrelationIdMiddleware>();
app.Use(async (context, next) =>
{
    var startedAt = Stopwatch.GetTimestamp();
    context.Response.OnStarting(() =>
    {
        var responseTraceId = Activity.Current?.TraceId.ToString();
        if (responseTraceId is not null)
        {
            context.Response.Headers["X-Trace-ID"] = responseTraceId;
        }

        return Task.CompletedTask;
    });

    try
    {
        await next();
    }
    finally
    {
        var elapsedMilliseconds = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
        var traceId = Activity.Current?.TraceId.ToString();
        var telemetry = context.RequestServices.GetRequiredService<ApiTelemetry>();
        telemetry.RecordRequest(context.Request.Method, context.Response.StatusCode, elapsedMilliseconds);
        app.Logger.LogInformation(
            "HTTP {Method} {Path} responded with {StatusCode} in {ElapsedMilliseconds:F3} ms; correlationId={CorrelationId}; traceId={TraceId}",
            context.Request.Method,
            context.Request.Path,
            context.Response.StatusCode,
            elapsedMilliseconds,
            CorrelationIdMiddleware.GetOrCreate(context),
            traceId);
    }
});
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/health/live", () => Results.Ok(new { status = "Healthy" }))
    .AllowAnonymous()
    .WithTags("Health")
    .WithSummary("Check whether the API process is alive.")
    .Produces(StatusCodes.Status200OK);
app.MapGet("/health/ready", async (
    Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckService healthChecks,
    CancellationToken cancellationToken) =>
{
    var report = await healthChecks.CheckHealthAsync(
        check => check.Name == "database",
        cancellationToken);
    return report.Status == Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy
        ? Results.Ok(new { status = "Ready" })
        : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
})
    .AllowAnonymous()
    .WithTags("Health")
    .WithSummary("Check whether the API and database are ready.")
    .Produces(StatusCodes.Status200OK)
    .Produces(StatusCodes.Status503ServiceUnavailable);
app.MapGet("/metrics", async (HttpContext context, ApiTelemetry telemetry) =>
{
    context.Response.ContentType = "text/plain; version=0.0.4; charset=utf-8";
    await context.Response.WriteAsync(telemetry.RenderPrometheusMetrics());
})
    .WithTags("Health")
    .WithSummary("Read process-local HTTP and SQLite busy-failure metrics.")
    .Produces(StatusCodes.Status200OK, contentType: "text/plain");
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options =>
        options.SwaggerEndpoint("/openapi/v1.json", "Intelligent Inventory Dashboard API v1"));
}

app.MapControllers();

await app.Services.InitializeInfrastructureAsync();

app.Run();

public partial class Program;
