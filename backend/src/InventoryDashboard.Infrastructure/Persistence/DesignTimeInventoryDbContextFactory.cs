using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace InventoryDashboard.Infrastructure.Persistence;

public sealed class DesignTimeInventoryDbContextFactory : IDesignTimeDbContextFactory<InventoryDbContext>
{
    public InventoryDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite(
                "Data Source=inventory-dashboard.db",
                sqlite => sqlite.MigrationsAssembly(typeof(InventoryDbContext).Assembly.FullName))
            .Options;

        return new InventoryDbContext(options);
    }
}
