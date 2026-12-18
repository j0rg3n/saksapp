using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaksAppWeb.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAvvikTiltakFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "ClosedAt",
                table: "CaseEvents",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ClosedAtIsEstimate",
                table: "CaseEvents",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ClosedByUserId",
                table: "CaseEvents",
                type: "TEXT",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsRecurring",
                table: "CaseEvents",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ProposedSolutions",
                table: "CaseEvents",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "CaseEvents",
                type: "TEXT",
                maxLength: 10,
                nullable: true);

            // Every avvik that exists before this migration is still open until someone closes it.
            migrationBuilder.Sql("UPDATE \"CaseEvents\" SET \"Status\" = 'open' WHERE \"Category\" = 'avvik';");

            migrationBuilder.CreateTable(
                name: "CaseEventRelations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AvvikEventId = table.Column<int>(type: "INTEGER", nullable: false),
                    TiltakEventId = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "TEXT", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CaseEventRelations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CaseEventRelations_CaseEvents_AvvikEventId",
                        column: x => x.AvvikEventId,
                        principalTable: "CaseEvents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CaseEventRelations_CaseEvents_TiltakEventId",
                        column: x => x.TiltakEventId,
                        principalTable: "CaseEvents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClassificationValues",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Dimension = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassificationValues", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CaseEventClassifications",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CaseEventId = table.Column<int>(type: "INTEGER", nullable: false),
                    ClassificationValueId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CaseEventClassifications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CaseEventClassifications_CaseEvents_CaseEventId",
                        column: x => x.CaseEventId,
                        principalTable: "CaseEvents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CaseEventClassifications_ClassificationValues_ClassificationValueId",
                        column: x => x.ClassificationValueId,
                        principalTable: "ClassificationValues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CaseEventClassifications_CaseEventId_ClassificationValueId",
                table: "CaseEventClassifications",
                columns: new[] { "CaseEventId", "ClassificationValueId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CaseEventClassifications_ClassificationValueId",
                table: "CaseEventClassifications",
                column: "ClassificationValueId");

            migrationBuilder.CreateIndex(
                name: "IX_CaseEventRelations_AvvikEventId_TiltakEventId",
                table: "CaseEventRelations",
                columns: new[] { "AvvikEventId", "TiltakEventId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CaseEventRelations_TiltakEventId",
                table: "CaseEventRelations",
                column: "TiltakEventId");

            migrationBuilder.CreateIndex(
                name: "IX_ClassificationValues_Dimension_Name",
                table: "ClassificationValues",
                columns: new[] { "Dimension", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CaseEventClassifications");

            migrationBuilder.DropTable(
                name: "CaseEventRelations");

            migrationBuilder.DropTable(
                name: "ClassificationValues");

            migrationBuilder.DropColumn(
                name: "ClosedAt",
                table: "CaseEvents");

            migrationBuilder.DropColumn(
                name: "ClosedAtIsEstimate",
                table: "CaseEvents");

            migrationBuilder.DropColumn(
                name: "ClosedByUserId",
                table: "CaseEvents");

            migrationBuilder.DropColumn(
                name: "IsRecurring",
                table: "CaseEvents");

            migrationBuilder.DropColumn(
                name: "ProposedSolutions",
                table: "CaseEvents");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "CaseEvents");
        }
    }
}
