using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace InventoryDashboard.Infrastructure.Workflows;

public sealed class MakeCatalog(InventoryDbContext dbContext)
{
    public async Task<IReadOnlyList<MakeOptionDto>> ListAsync(CancellationToken cancellationToken)
    {
        var makes = await dbContext.Makes.AsNoTracking()
            .Select(make => new MakeOptionDto(make.Id, make.Name))
            .ToListAsync(cancellationToken);
        return makes.OrderBy(make => make.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(make => make.Name, StringComparer.Ordinal)
            .ToArray();
    }
}
