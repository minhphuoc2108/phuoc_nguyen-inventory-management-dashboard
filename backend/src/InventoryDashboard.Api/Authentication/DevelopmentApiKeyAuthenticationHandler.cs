using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace InventoryDashboard.Api.Authentication;

public sealed class DevelopmentApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration,
    IHostEnvironment environment)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DevelopmentApiKey";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!environment.IsDevelopment())
        {
            return Task.FromResult(AuthenticateResult.Fail("Development authentication is disabled."));
        }

        var managerId = Request.Headers["X-Manager-Id"].ToString();
        var suppliedApiKey = Request.Headers["X-API-Key"].ToString();
        if (string.IsNullOrWhiteSpace(managerId) || string.IsNullOrWhiteSpace(suppliedApiKey))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var identities = configuration
            .GetSection("Authentication:Development:Identities")
            .Get<DevelopmentIdentity[]>() ?? [];
        var identity = identities.FirstOrDefault(candidate =>
            string.Equals(candidate.ManagerId, managerId, StringComparison.Ordinal));
        if (identity is null || string.IsNullOrWhiteSpace(identity.ApiKey) ||
            !KeysMatch(suppliedApiKey, identity.ApiKey))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid development credentials."));
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, identity.ManagerId),
            new(ClaimTypes.Name, identity.ManagerId)
        };
        claims.AddRange(identity.DealershipIds
            .Distinct()
            .Select(dealershipId => new Claim(DevelopmentClaims.DealershipAccess, dealershipId.ToString("D"))));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        var ticket = new AuthenticationTicket(principal, SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    private static bool KeysMatch(string supplied, string configured)
    {
        var suppliedHash = SHA256.HashData(Encoding.UTF8.GetBytes(supplied));
        var configuredHash = SHA256.HashData(Encoding.UTF8.GetBytes(configured));
        return CryptographicOperations.FixedTimeEquals(suppliedHash, configuredHash);
    }
}

public sealed class DevelopmentIdentity
{
    public string ManagerId { get; init; } = string.Empty;
    public string ApiKey { get; init; } = string.Empty;
    public Guid[] DealershipIds { get; init; } = [];
}

public static class DevelopmentClaims
{
    public const string DealershipAccess = "dealership_access";

    public static bool CanAccessDealership(this ClaimsPrincipal principal, Guid dealershipId) =>
        principal.HasClaim(DealershipAccess, dealershipId.ToString("D"));

    public static bool TryResolveDealership(
        this ClaimsPrincipal principal,
        Guid? requestedDealershipId,
        out Guid dealershipId)
    {
        if (requestedDealershipId is Guid requested)
        {
            dealershipId = requested;
            return principal.CanAccessDealership(requested);
        }

        var authorizedDealerships = principal.FindAll(DealershipAccess)
            .Select(claim => Guid.TryParse(claim.Value, out var id) ? id : (Guid?)null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .Take(2)
            .ToArray();
        if (authorizedDealerships.Length == 1)
        {
            dealershipId = authorizedDealerships[0];
            return true;
        }

        dealershipId = Guid.Empty;
        return false;
    }
}
