using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace InventoryDashboard.Infrastructure.Persistence.Adapters;

public sealed class VehicleCatalogResolver(InventoryDbContext dbContext)
{
    public async Task<Model> ResolveModelAsync(string makeName, string modelName, CancellationToken cancellationToken)
    {
        var makeDisplayName = makeName.Trim();
        var modelDisplayName = modelName.Trim();
        var makeKey = CatalogName.Normalize(makeDisplayName);
        var modelKey = CatalogName.Normalize(modelDisplayName);

        var make = dbContext.Makes.Local.FirstOrDefault(candidate => candidate.NormalizedName == makeKey)
            ?? await dbContext.Makes.SingleOrDefaultAsync(candidate => candidate.NormalizedName == makeKey, cancellationToken);
        if (make is null)
        {
            make = Make.Create(makeDisplayName);
            dbContext.Makes.Add(make);
        }

        var model = dbContext.Models.Local.FirstOrDefault(candidate =>
            candidate.MakeId == make.Id && candidate.NormalizedName == modelKey);
        if (model is null && dbContext.Entry(make).State != EntityState.Added)
        {
            model = await dbContext.Models.SingleOrDefaultAsync(candidate =>
                candidate.MakeId == make.Id && candidate.NormalizedName == modelKey, cancellationToken);
        }

        if (model is not null)
        {
            return model;
        }

        model = Model.Create(make, modelDisplayName);
        dbContext.Models.Add(model);
        return model;
    }
}
