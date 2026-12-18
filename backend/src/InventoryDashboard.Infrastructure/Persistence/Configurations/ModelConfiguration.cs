using InventoryDashboard.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryDashboard.Infrastructure.Persistence.Configurations;

public sealed class ModelConfiguration : IEntityTypeConfiguration<Model>
{
    public void Configure(EntityTypeBuilder<Model> builder)
    {
        builder.HasKey(model => model.Id);
        builder.Property(model => model.Name).HasMaxLength(100).IsRequired();
        builder.Property(model => model.NormalizedName).HasMaxLength(100).IsRequired();
        builder.HasIndex(model => new { model.MakeId, model.NormalizedName }).IsUnique();
        builder.HasOne(model => model.Make)
            .WithMany(make => make.Models)
            .HasForeignKey(model => model.MakeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
