using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace InventoryDashboard.Infrastructure.Workflows;

public sealed class ModelCatalog(InventoryDbContext dbContext)
{
    public async Task<IReadOnlyList<ModelOptionDto>?> ListAsync(Guid makeId, CancellationToken cancellationToken)
    {
        if (!await dbContext.Makes.AsNoTracking().AnyAsync(make => make.Id == makeId, cancellationToken))
        {
            return null;
        }

        var models = await dbContext.Models.AsNoTracking()
            .Where(model => model.MakeId == makeId)
            .Select(model => new ModelOptionDto(model.Id, model.MakeId, model.Name))
            .ToListAsync(cancellationToken);
        return models.OrderBy(model => model.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(model => model.Name, StringComparer.Ordinal)
            .ToArray();
    }
}
