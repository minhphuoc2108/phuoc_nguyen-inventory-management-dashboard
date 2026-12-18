using InventoryDashboard.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryDashboard.Infrastructure.Persistence.Configurations;

public sealed class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    public void Configure(EntityTypeBuilder<Vehicle> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Vin).HasMaxLength(17).UseCollation("NOCASE").IsRequired();
        builder.Property(x => x.StockNumber).HasMaxLength(40).UseCollation("NOCASE");
        builder.Property(x => x.VehicleType)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_Vehicles_VehicleType",
            "\"VehicleType\" IN ('Sedan', 'SUV', 'Truck', 'Van', 'Coupe', 'Wagon', 'Other')"));
        builder.Property(x => x.ArrivalDate).HasColumnType("TEXT");
        builder.Property(x => x.AskingPriceMinorUnits).IsRequired();
        builder.HasIndex(x => new { x.DealershipId, x.Vin }).IsUnique();
        builder.HasIndex(x => new { x.DealershipId, x.IsActive, x.ArrivalDate, x.Id });
        builder.HasIndex(x => new { x.DealershipId, x.ModelId, x.ModelYear });
        builder.HasOne(x => x.Dealership)
            .WithMany(x => x.Vehicles)
            .HasForeignKey(x => x.DealershipId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Model)
            .WithMany(model => model.Vehicles)
            .HasForeignKey(x => x.ModelId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
