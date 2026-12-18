using InventoryDashboard.Domain.Actions;
using InventoryDashboard.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace InventoryDashboard.Infrastructure.Persistence;

public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public DbSet<Dealership> Dealerships => Set<Dealership>();
    public DbSet<Make> Makes => Set<Make>();
    public DbSet<Model> Models => Set<Model>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<ActionHistoryEntry> ActionHistory => Set<ActionHistoryEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InventoryDbContext).Assembly);
    }
}
