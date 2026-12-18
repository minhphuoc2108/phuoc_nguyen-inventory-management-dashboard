using InventoryDashboard.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryDashboard.Infrastructure.Persistence.Configurations;

public sealed class MakeConfiguration : IEntityTypeConfiguration<Make>
{
    public void Configure(EntityTypeBuilder<Make> builder)
    {
        builder.HasKey(make => make.Id);
        builder.Property(make => make.Name).HasMaxLength(80).IsRequired();
        builder.Property(make => make.NormalizedName).HasMaxLength(80).IsRequired();
        builder.HasIndex(make => make.NormalizedName).IsUnique();
    }
}
