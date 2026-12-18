using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaksAppWeb.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPlanItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlanItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Code = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Area = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Facility = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Title = table.Column<string>(type: "TEXT", nullable: false),
                    MeasureType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    PerformedBy = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    Trigger = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Priority = table.Column<int>(type: "INTEGER", nullable: true),
                    SuggestedSupplier = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Comment = table.Column<string>(type: "TEXT", nullable: true),
                    LastPerformedYear = table.Column<int>(type: "INTEGER", nullable: true),
                    IntervalCount = table.Column<int>(type: "INTEGER", nullable: true),
                    IntervalUnit = table.Column<string>(type: "TEXT", maxLength: 10, nullable: true),
                    NextYear = table.Column<int>(type: "INTEGER", nullable: true),
                    CostPerTime = table.Column<decimal>(type: "TEXT", precision: 12, scale: 2, nullable: true),
                    CostBasis = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    RiskRef = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    DeletedByUserId = table.Column<string>(type: "TEXT", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlanSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PriceYear = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlanItemDependencies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PlanItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    DependsOnPlanItemId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanItemDependencies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanItemDependencies_PlanItems_DependsOnPlanItemId",
                        column: x => x.DependsOnPlanItemId,
                        principalTable: "PlanItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PlanItemDependencies_PlanItems_PlanItemId",
                        column: x => x.PlanItemId,
                        principalTable: "PlanItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlanItemDependencies_DependsOnPlanItemId",
                table: "PlanItemDependencies",
                column: "DependsOnPlanItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanItemDependencies_PlanItemId_DependsOnPlanItemId",
                table: "PlanItemDependencies",
                columns: new[] { "PlanItemId", "DependsOnPlanItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanItems_Code",
                table: "PlanItems",
                column: "Code",
                unique: true,
                filter: "\"IsDeleted\" = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlanItemDependencies");

            migrationBuilder.DropTable(
                name: "PlanSettings");

            migrationBuilder.DropTable(
                name: "PlanItems");
        }
    }
}
