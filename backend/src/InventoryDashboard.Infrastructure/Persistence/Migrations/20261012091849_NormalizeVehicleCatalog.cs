using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InventoryDashboard.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeVehicleCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Makes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    NormalizedName = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Makes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Models",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    MakeId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    NormalizedName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Models", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Models_Makes_MakeId",
                        column: x => x.MakeId,
                        principalTable: "Makes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddColumn<Guid>(
                name: "ModelId",
                table: "Vehicles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.Sql(
                """
                WITH RankedMakes AS (
                    SELECT
                        UPPER(TRIM("Make")) AS NormalizedName,
                        TRIM("Make") AS Name,
                        ROW_NUMBER() OVER (
                            PARTITION BY UPPER(TRIM("Make"))
                            ORDER BY TRIM("Make") COLLATE NOCASE, TRIM("Make") COLLATE BINARY
                        ) AS Preference
                    FROM "Vehicles"
                ),
                CanonicalMakes AS (
                    SELECT Name, NormalizedName
                    FROM RankedMakes
                    WHERE Preference = 1
                )
                INSERT INTO "Makes" ("Id", "Name", "NormalizedName")
                SELECT
                    printf('00000000-0000-0000-0000-%012d', ROW_NUMBER() OVER (ORDER BY NormalizedName)),
                    Name,
                    NormalizedName
                FROM CanonicalMakes
                ORDER BY NormalizedName;

                WITH RankedModels AS (
                    SELECT
                        UPPER(TRIM("Make")) AS NormalizedMake,
                        UPPER(TRIM("Model")) AS NormalizedName,
                        TRIM("Model") AS Name,
                        ROW_NUMBER() OVER (
                            PARTITION BY UPPER(TRIM("Make")), UPPER(TRIM("Model"))
                            ORDER BY TRIM("Model") COLLATE NOCASE, TRIM("Model") COLLATE BINARY
                        ) AS Preference
                    FROM "Vehicles"
                ),
                CanonicalModels AS (
                    SELECT NormalizedMake, Name, NormalizedName
                    FROM RankedModels
                    WHERE Preference = 1
                )
                INSERT INTO "Models" ("Id", "MakeId", "Name", "NormalizedName")
                SELECT
                    printf('00000000-0000-0000-0000-%012d', ROW_NUMBER() OVER (ORDER BY CanonicalModels.NormalizedMake, CanonicalModels.NormalizedName)),
                    Makes.Id,
                    CanonicalModels.Name,
                    CanonicalModels.NormalizedName
                FROM CanonicalModels
                JOIN "Makes" ON Makes.NormalizedName = CanonicalModels.NormalizedMake
                ORDER BY CanonicalModels.NormalizedMake, CanonicalModels.NormalizedName;

                UPDATE "Vehicles"
                SET "ModelId" = (
                    SELECT Models.Id
                    FROM "Models" AS Models
                    JOIN "Makes" AS Makes ON Makes.Id = Models.MakeId
                    WHERE Makes.NormalizedName = UPPER(TRIM(Vehicles.Make))
                      AND Models.NormalizedName = UPPER(TRIM(Vehicles.Model))
                );
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "ModelId",
                table: "Vehicles",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_DealershipId_Make_Model_ModelYear",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "Make",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "Model",
                table: "Vehicles");

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_ArrivalDate",
                table: "Vehicles",
                column: "ArrivalDate");

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_ModelId_ModelYear",
                table: "Vehicles",
                columns: new[] { "ModelId", "ModelYear" });

            migrationBuilder.CreateIndex(
                name: "IX_Makes_NormalizedName",
                table: "Makes",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Models_MakeId_NormalizedName",
                table: "Models",
                columns: new[] { "MakeId", "NormalizedName" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Vehicles_Models_ModelId",
                table: "Vehicles",
                column: "ModelId",
                principalTable: "Models",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Vehicles_Models_ModelId",
                table: "Vehicles");

            migrationBuilder.DropTable(
                name: "Models");

            migrationBuilder.DropTable(
                name: "Makes");

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_ArrivalDate",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_ModelId_ModelYear",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "ModelId",
                table: "Vehicles");

            migrationBuilder.AddColumn<string>(
                name: "Make",
                table: "Vehicles",
                type: "TEXT",
                maxLength: 80,
                nullable: false,
                defaultValue: "",
                collation: "NOCASE");

            migrationBuilder.AddColumn<string>(
                name: "Model",
                table: "Vehicles",
                type: "TEXT",
                maxLength: 100,
                nullable: false,
                defaultValue: "",
                collation: "NOCASE");

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_DealershipId_Make_Model_ModelYear",
                table: "Vehicles",
                columns: new[] { "DealershipId", "Make", "Model", "ModelYear" });
        }
    }
}
