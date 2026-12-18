using System.Net;

namespace InventoryDashboard.IntegrationTests.Support;

public sealed class DevelopmentAuthenticationTests
{
    [Fact]
    public async Task Protected_operations_reject_missing_and_invalid_credentials()
    {
        using var factory = new SqliteApiFactory();
        using var missingCredentials = factory.CreateUnauthenticatedClient();
        using var invalidCredentials = factory.CreateUnauthenticatedClient();
        invalidCredentials.DefaultRequestHeaders.Add("X-Manager-Id", SqliteApiFactory.TestManagerId);
        invalidCredentials.DefaultRequestHeaders.Add("X-API-Key", "incorrect");

        using var missingResponse = await missingCredentials.GetAsync("/api/v1/catalog/makes");
        using var invalidResponse = await invalidCredentials.GetAsync("/api/v1/catalog/makes");

        Assert.Equal(HttpStatusCode.Unauthorized, missingResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, invalidResponse.StatusCode);
    }

    [Fact]
    public async Task Authenticated_identity_can_access_only_its_mapped_dealership()
    {
        using var factory = new SqliteApiFactory();
        using var client = factory.CreateClient();

        using var authorized = await client.GetAsync(
            $"/api/v1/dealerships/{SqliteApiFactory.DealershipId:D}/vehicles");
        using var forbidden = await client.GetAsync(
            $"/api/v1/dealerships/{Guid.NewGuid():D}/vehicles");

        Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task Development_credentials_do_not_authenticate_outside_development()
    {
        using var factory = new SqliteApiFactory(environmentName: "Production");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            $"/api/v1/dealerships/{SqliteApiFactory.DealershipId:D}/vehicles");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
