using System.Diagnostics;

namespace InventoryDashboard.Api.Diagnostics;

public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-ID";
    private const int MaximumLength = 128;

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = GetOrCreate(context);
        var traceId = Activity.Current?.TraceId.ToString();
        if (traceId is not null)
        {
            context.Response.Headers["X-Trace-ID"] = traceId;
        }

        var scopeProperties = new Dictionary<string, object> { ["CorrelationId"] = correlationId };
        if (traceId is not null)
        {
            scopeProperties["TraceId"] = traceId;
        }

        using (logger.BeginScope(scopeProperties))
        {
            await next(context);
        }
    }

    public static string GetOrCreate(HttpContext context)
    {
        var correlationId = context.Response.Headers[HeaderName].FirstOrDefault();
        if (!IsValid(correlationId))
        {
            var requestedId = context.Request.Headers[HeaderName].Count == 1
                ? context.Request.Headers[HeaderName].ToString()
                : null;
            correlationId = IsValid(requestedId) ? requestedId : Guid.NewGuid().ToString("N");
            context.Response.Headers[HeaderName] = correlationId;
        }

        return correlationId!;
    }

    private static bool IsValid(string? value) =>
        !string.IsNullOrEmpty(value) &&
        value.Length <= MaximumLength &&
        value.All(character =>
            char.IsAsciiLetterOrDigit(character) ||
            character is '-' or '_' or '.');
}
