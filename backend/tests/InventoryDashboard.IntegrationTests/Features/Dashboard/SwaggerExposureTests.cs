using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using InventoryDashboard.IntegrationTests.Support;

namespace InventoryDashboard.IntegrationTests.Features.Dashboard;

public sealed class SwaggerExposureTests
{
    [Fact]
    public async Task Development_exposes_swagger_ui_and_generated_openapi_document_only()
    {
        using var developmentFactory = new SqliteApiFactory(environmentName: Environments.Development);
        using var developmentClient = developmentFactory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await developmentClient.GetAsync("/swagger")).StatusCode);
        using var openApiResponse = await developmentClient.GetAsync("/openapi/v1.json");
        var openApiBody = await openApiResponse.Content.ReadAsStringAsync();
        Assert.True(openApiResponse.IsSuccessStatusCode, openApiBody);
        using var document = JsonDocument.Parse(openApiBody);
        var root = document.RootElement;
        var schemes = root.GetProperty("components").GetProperty("securitySchemes");
        Assert.Equal("X-Manager-Id", schemes.GetProperty("DevelopmentManager").GetProperty("name").GetString());
        Assert.Equal("X-API-Key", schemes.GetProperty("DevelopmentApiKey").GetProperty("name").GetString());

        var paths = root.GetProperty("paths");
        var scopedVehicles = paths.GetProperty("/api/v1/dealerships/{dealershipId}/vehicles");
        var listOperation = scopedVehicles.GetProperty("get");
        var vehicleListSecurity = listOperation.GetProperty("security")[0];
        Assert.True(vehicleListSecurity.TryGetProperty("DevelopmentManager", out _));
        Assert.True(vehicleListSecurity.TryGetProperty("DevelopmentApiKey", out _));
        var pageSize = listOperation.GetProperty("parameters").EnumerateArray()
            .Single(parameter => string.Equals(
                parameter.GetProperty("name").GetString(), "pageSize", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(100, pageSize.GetProperty("schema").GetProperty("maximum").GetInt32());
        Assert.True(listOperation.GetProperty("responses").GetProperty("401")
            .GetProperty("content").TryGetProperty("application/problem+json", out _));
        Assert.False(paths.GetProperty("/health/live").GetProperty("get").TryGetProperty("security", out _));
        var readinessOperation = paths.GetProperty("/health/ready").GetProperty("get");
        Assert.False(readinessOperation.TryGetProperty("security", out _));
        Assert.True(readinessOperation.GetProperty("responses").TryGetProperty("503", out _));

        var requiredRoutes = new[]
        {
            "/health/live",
            "/health/ready",
            "/metrics",
            "/api/v1/catalog/makes",
            "/api/v1/catalog/makes/{makeId}/models",
            "/api/v1/dealerships/{dealershipId}/vehicles",
            "/api/v1/dealerships/{dealershipId}/vehicles/{id}",
            "/api/v1/dealerships/{dealershipId}/vehicles/import",
            "/api/v1/dealerships/{dealershipId}/inventory/aging",
            "/api/v1/dealerships/{dealershipId}/inventory/summary",
            "/api/v1/dealerships/{dealershipId}/inventory/action-priorities",
            "/api/v1/dealerships/{dealershipId}/vehicles/{vehicleId}/actions",
            "/api/v1/vehicles",
            "/api/v1/vehicles/{id}",
            "/api/v1/vehicles/import",
            "/api/v1/vehicles/{vehicleId}/actions",
            "/api/v1/dashboard/summary"
        };
        foreach (var route in requiredRoutes)
        {
            Assert.True(paths.TryGetProperty(route, out _), $"Generated OpenAPI is missing {route}.");
        }

        var publicRoutes = new HashSet<string>(StringComparer.Ordinal)
        {
            "/health/live",
            "/health/ready",
            "/metrics"
        };
        foreach (var path in paths.EnumerateObject())
        {
            foreach (var method in path.Value.EnumerateObject())
            {
                if (method.Name is not ("get" or "post" or "put" or "delete" or "patch"))
                {
                    continue;
                }

                if (!publicRoutes.Contains(path.Name))
                {
                    Assert.True(
                        method.Value.TryGetProperty("security", out var security) && security.GetArrayLength() > 0,
                        $"Protected operation {method.Name.ToUpperInvariant()} {path.Name} is missing authorization metadata.");
                }

                if (path.Name.Contains("{dealershipId}", StringComparison.Ordinal))
                {
                    Assert.Contains(method.Value.GetProperty("parameters").EnumerateArray(), parameter =>
                        parameter.GetProperty("name").GetString() == "dealershipId" &&
                        parameter.GetProperty("in").GetString() == "path");
                }
            }
        }

        var actionPost = paths
            .GetProperty("/api/v1/dealerships/{dealershipId}/vehicles/{vehicleId}/actions")
            .GetProperty("post");
        var idempotencyHeader = actionPost.GetProperty("parameters").EnumerateArray().Single(parameter =>
            parameter.GetProperty("name").GetString() == "Idempotency-Key" &&
            parameter.GetProperty("in").GetString() == "header");
        Assert.Equal(128, idempotencyHeader.GetProperty("schema").GetProperty("maxLength").GetInt32());
        Assert.True(paths
            .GetProperty("/api/v1/dealerships/{dealershipId}/vehicles/import")
            .GetProperty("post")
            .GetProperty("requestBody")
            .GetProperty("content")
            .TryGetProperty("multipart/form-data", out _));
        Assert.Contains("5 MiB", paths
            .GetProperty("/api/v1/dealerships/{dealershipId}/vehicles/import")
            .GetProperty("post")
            .GetProperty("description").GetString());
        var actionPriorities = paths
            .GetProperty("/api/v1/dealerships/{dealershipId}/inventory/action-priorities")
            .GetProperty("get");
        Assert.Equal(
            "ActionPriorityListDto",
            actionPriorities.GetProperty("responses").GetProperty("200")
                .GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").GetProperty("$ref").GetString()?.Split('/').Last());
        var priorityLimit = actionPriorities.GetProperty("parameters").EnumerateArray()
            .Single(parameter => parameter.GetProperty("name").GetString() == "limit");
        Assert.Equal(3, priorityLimit.GetProperty("schema").GetProperty("minimum").GetInt32());
        Assert.Equal(5, priorityLimit.GetProperty("schema").GetProperty("maximum").GetInt32());

        using var productionFactory = new SqliteApiFactory(environmentName: Environments.Production);
        using var productionClient = productionFactory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await productionClient.GetAsync("/swagger")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await productionClient.GetAsync("/openapi/v1.json")).StatusCode);
    }
}
