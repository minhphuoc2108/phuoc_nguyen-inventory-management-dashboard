using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using System.Diagnostics;
using InventoryDashboard.Api.Diagnostics;
using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Infrastructure.Persistence;

namespace InventoryDashboard.Api;

public sealed class ApiExceptionHandler(
    ILogger<ApiExceptionHandler> logger,
    ApiTelemetry telemetry) : IExceptionHandler
{
    private static readonly JsonSerializerOptions WebJsonSerializerOptions = new(JsonSerializerDefaults.Web);

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var correlationId = CorrelationIdMiddleware.GetOrCreate(httpContext);
        var traceId = Activity.Current?.TraceId.ToString()
            ?? httpContext.Response.Headers["X-Trace-ID"].ToString();

        if (SqliteFailureDetector.IsBusy(exception))
        {
            telemetry.RecordSqliteBusyFailure();
        }

        if (exception is ApplicationFailure applicationFailure)
        {
            var result = applicationFailure.ToResult();
            httpContext.Response.StatusCode = result.StatusCode ?? StatusCodes.Status500InternalServerError;
            httpContext.Response.ContentType = "application/problem+json";
            if (result.Value is ProblemDetails applicationProblem)
            {
                applicationProblem.Instance = httpContext.Request.Path;
                applicationProblem.Extensions["correlationId"] =
                    httpContext.Response.Headers["X-Correlation-ID"].ToString();
                applicationProblem.Extensions["traceId"] = traceId;
            }

            await JsonSerializer.SerializeAsync(
                httpContext.Response.Body,
                result.Value,
                WebJsonSerializerOptions,
                cancellationToken);
            return true;
        }

        logger.LogError(
            exception,
            "Unhandled request failure for {Method} {Path}; correlationId={CorrelationId}; traceId={TraceId}",
            httpContext.Request.Method,
            httpContext.Request.Path,
            correlationId,
            traceId);

        var isPayloadTooLarge = exception is BadHttpRequestException
        {
            StatusCode: StatusCodes.Status413PayloadTooLarge
        };
        var problem = new ProblemDetails
        {
            Status = isPayloadTooLarge
                ? StatusCodes.Status413PayloadTooLarge
                : StatusCodes.Status500InternalServerError,
            Title = isPayloadTooLarge
                ? "The request exceeds the configured size limit."
                : "The request could not be completed.",
            Detail = isPayloadTooLarge
                ? "Reduce the upload size and try again."
                : "An unexpected error occurred. Use the correlation ID when requesting support.",
            Instance = httpContext.Request.Path
        };
        problem.Extensions["code"] = isPayloadTooLarge ? "request_too_large" : "unexpected_error";
        problem.Extensions["correlationId"] = httpContext.Response.Headers["X-Correlation-ID"].ToString();
        problem.Extensions["traceId"] = traceId;

        httpContext.Response.StatusCode = problem.Status.Value;
        httpContext.Response.ContentType = "application/problem+json";
        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
        return true;
    }
}
