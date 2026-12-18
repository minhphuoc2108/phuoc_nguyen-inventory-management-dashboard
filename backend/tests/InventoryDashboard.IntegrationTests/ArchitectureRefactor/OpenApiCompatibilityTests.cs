using System.Net;
using System.Text.Json;
using InventoryDashboard.IntegrationTests.Support;

namespace InventoryDashboard.IntegrationTests.ArchitectureRefactor;

public sealed class OpenApiCompatibilityTests
{
    [Fact]
    public async Task Development_openapi_preserves_routes_schemas_methods_and_authentication_metadata()
    {
        using var factory = new SqliteApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var paths = root.GetProperty("paths");

        AssertOperation(paths, "/api/v1/vehicles", "get");
        AssertOperation(paths, "/api/v1/vehicles", "post");
        AssertOperation(paths, "/api/v1/vehicles/{id}", "get");
        AssertOperation(paths, "/api/v1/vehicles/{id}", "put");
        AssertOperation(paths, "/api/v1/vehicles/{id}", "delete");
        AssertOperation(paths, "/api/v1/vehicles/import", "post");
        AssertOperation(paths, "/api/v1/vehicles/{vehicleId}/actions", "get");
        AssertOperation(paths, "/api/v1/vehicles/{vehicleId}/actions", "post");
        AssertOperation(paths, "/api/v1/dashboard/summary", "get");

        var requestSchema = root.GetProperty("components").GetProperty("schemas")
            .GetProperty("VehicleWriteRequest");
        Assert.Contains("vin", requestSchema.GetProperty("required").EnumerateArray()
            .Select(value => value.GetString()));
        var protectedOperation = paths.GetProperty("/api/v1/vehicles").GetProperty("get");
        Assert.True(protectedOperation.TryGetProperty("security", out var security));
        Assert.NotEmpty(security.EnumerateArray());
        Assert.Equal("X-Manager-Id", root.GetProperty("components").GetProperty("securitySchemes")
            .GetProperty("DevelopmentManager").GetProperty("name").GetString());
        Assert.Equal("X-API-Key", root.GetProperty("components").GetProperty("securitySchemes")
            .GetProperty("DevelopmentApiKey").GetProperty("name").GetString());

        var responses = protectedOperation.GetProperty("responses");
        var responseHeaders = responses.GetProperty("200").GetProperty("headers");
        Assert.True(responseHeaders.TryGetProperty("X-Correlation-ID", out _));
        Assert.True(responseHeaders.TryGetProperty("X-Trace-ID", out _));
        Assert.True(root.GetProperty("components").GetProperty("schemas")
            .GetProperty("ProblemDetails").GetProperty("properties").TryGetProperty("traceId", out _));
    }

    private static void AssertOperation(JsonElement paths, string path, string method)
    {
        Assert.True(paths.TryGetProperty(path, out var operations), $"OpenAPI path {path} is missing.");
        Assert.True(operations.TryGetProperty(method, out _), $"OpenAPI operation {method} {path} is missing.");
    }
}
