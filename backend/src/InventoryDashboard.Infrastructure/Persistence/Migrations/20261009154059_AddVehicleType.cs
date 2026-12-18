using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InventoryDashboard.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VehicleType",
                table: "Vehicles",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "Other");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Vehicles_VehicleType",
                table: "Vehicles",
                sql: "\"VehicleType\" IN ('Sedan', 'SUV', 'Truck', 'Van', 'Coupe', 'Wagon', 'Other')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Vehicles_VehicleType",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "VehicleType",
                table: "Vehicles");
        }
    }
}
