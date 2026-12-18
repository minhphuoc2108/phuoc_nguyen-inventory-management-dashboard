using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InventoryDashboard.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDealershipQueryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Vehicles_ArrivalDate",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_IsActive_ArrivalDate",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_ModelId_ModelYear",
                table: "Vehicles");

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_DealershipId_IsActive_ArrivalDate_Id",
                table: "Vehicles",
                columns: new[] { "DealershipId", "IsActive", "ArrivalDate", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_DealershipId_ModelId_ModelYear",
                table: "Vehicles",
                columns: new[] { "DealershipId", "ModelId", "ModelYear" });

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_ModelId",
                table: "Vehicles",
                column: "ModelId");

            migrationBuilder.CreateIndex(
                name: "IX_ActionHistory_VehicleId_RecordedAtUtc_Id",
                table: "ActionHistory",
                columns: new[] { "VehicleId", "RecordedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Vehicles_DealershipId_IsActive_ArrivalDate_Id",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_DealershipId_ModelId_ModelYear",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_ModelId",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_ActionHistory_VehicleId_RecordedAtUtc_Id",
                table: "ActionHistory");

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_ArrivalDate",
                table: "Vehicles",
                column: "ArrivalDate");

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_IsActive_ArrivalDate",
                table: "Vehicles",
                columns: new[] { "IsActive", "ArrivalDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_ModelId_ModelYear",
                table: "Vehicles",
                columns: new[] { "ModelId", "ModelYear" });
        }
    }
}
