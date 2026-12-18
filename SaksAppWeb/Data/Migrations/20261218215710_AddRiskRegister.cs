using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaksAppWeb.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRiskRegister : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RiskItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Code = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    CategoryId = table.Column<int>(type: "INTEGER", nullable: true),
                    Facility = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Barriers = table.Column<string>(type: "TEXT", nullable: true),
                    Documentation = table.Column<string>(type: "TEXT", nullable: true),
                    Probability = table.Column<int>(type: "INTEGER", nullable: true),
                    Consequence = table.Column<int>(type: "INTEGER", nullable: true),
                    ActionsToConsider = table.Column<string>(type: "TEXT", nullable: true),
                    Responsible = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Deadline = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Source = table.Column<string>(type: "TEXT", nullable: true),
                    LastAssessed = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Comment = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    DeletedByUserId = table.Column<string>(type: "TEXT", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RiskItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RiskItems_ClassificationValues_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "ClassificationValues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlanItemRisks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PlanItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    RiskItemId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanItemRisks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanItemRisks_PlanItems_PlanItemId",
                        column: x => x.PlanItemId,
                        principalTable: "PlanItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlanItemRisks_RiskItems_RiskItemId",
                        column: x => x.RiskItemId,
                        principalTable: "RiskItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RiskAreas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    RiskItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    ClassificationValueId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RiskAreas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RiskAreas_ClassificationValues_ClassificationValueId",
                        column: x => x.ClassificationValueId,
                        principalTable: "ClassificationValues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RiskAreas_RiskItems_RiskItemId",
                        column: x => x.RiskItemId,
                        principalTable: "RiskItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlanItemRisks_PlanItemId_RiskItemId",
                table: "PlanItemRisks",
                columns: new[] { "PlanItemId", "RiskItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanItemRisks_RiskItemId",
                table: "PlanItemRisks",
                column: "RiskItemId");

            migrationBuilder.CreateIndex(
                name: "IX_RiskAreas_ClassificationValueId",
                table: "RiskAreas",
                column: "ClassificationValueId");

            migrationBuilder.CreateIndex(
                name: "IX_RiskAreas_RiskItemId_ClassificationValueId",
                table: "RiskAreas",
                columns: new[] { "RiskItemId", "ClassificationValueId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RiskItems_CategoryId",
                table: "RiskItems",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_RiskItems_Code",
                table: "RiskItems",
                column: "Code",
                unique: true,
                filter: "\"IsDeleted\" = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlanItemRisks");

            migrationBuilder.DropTable(
                name: "RiskAreas");

            migrationBuilder.DropTable(
                name: "RiskItems");
        }
    }
}
