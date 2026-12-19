using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaksAppWeb.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAreaTree : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ParentId",
                table: "ClassificationValues",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PlanItemAreas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PlanItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    ClassificationValueId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanItemAreas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanItemAreas_ClassificationValues_ClassificationValueId",
                        column: x => x.ClassificationValueId,
                        principalTable: "ClassificationValues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PlanItemAreas_PlanItems_PlanItemId",
                        column: x => x.PlanItemId,
                        principalTable: "PlanItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClassificationValues_ParentId",
                table: "ClassificationValues",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanItemAreas_ClassificationValueId",
                table: "PlanItemAreas",
                column: "ClassificationValueId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanItemAreas_PlanItemId_ClassificationValueId",
                table: "PlanItemAreas",
                columns: new[] { "PlanItemId", "ClassificationValueId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ClassificationValues_ClassificationValues_ParentId",
                table: "ClassificationValues",
                column: "ParentId",
                principalTable: "ClassificationValues",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // --- Data: the initial Område tree, the macro value folded into its folder, plan items' Område text moved ---

            // 1. Seed the tree. Existing values with the same name are kept (and only get their parent); missing ones are added.
            (string Name, string? Parent)[] tree =
            [
                ("Fellesarealer", null), ("Kjeller", "Fellesarealer"), ("Loft", "Fellesarealer"), ("Portrom", "Fellesarealer"),
                ("Oppganger", "Fellesarealer"), ("Trapperom", "Oppganger"),
                ("Bakgård", "Fellesarealer"), ("Søppelskur", "Bakgård"), ("Sykkelskur", "Bakgård"), ("Vaktmesterbod", "Bakgård"),
                ("Bygningen utvendig", null), ("Tak", "Bygningen utvendig"), ("Fasade", "Bygningen utvendig"),
                ("Leiligheter", null), ("Balkonger", "Leiligheter"),
                ("Fortau", null), ("Eksternt", null),
            ];
            foreach (var (name, parent) in tree)
            {
                migrationBuilder.Sql($"""
                    INSERT INTO "ClassificationValues" ("Dimension", "Name", "SortOrder", "IsActive")
                    SELECT 'area', '{name}', COALESCE((SELECT MAX("SortOrder") FROM "ClassificationValues" WHERE "Dimension" = 'area'), 0) + 1, 1
                    WHERE NOT EXISTS (SELECT 1 FROM "ClassificationValues" WHERE "Dimension" = 'area' AND "Name" = '{name}' COLLATE NOCASE);
                    """);
                if (parent is not null)
                    migrationBuilder.Sql($"""
                        UPDATE "ClassificationValues"
                        SET "ParentId" = (SELECT "Id" FROM "ClassificationValues" WHERE "Dimension" = 'area' AND "Name" = '{parent}' COLLATE NOCASE)
                        WHERE "Dimension" = 'area' AND "Name" = '{name}' COLLATE NOCASE AND "ParentId" IS NULL;
                        """);
            }

            // 2. "Fellesareal" and "Fellesareal (alt!)" both meant the top-level macro: events move to the Fellesarealer folder.
            foreach (var legacy in new[] { "Fellesareal", "Fellesareal (alt!)" })
            {
                var target = "(SELECT \"Id\" FROM \"ClassificationValues\" WHERE \"Dimension\" = 'area' AND \"Name\" = 'Fellesarealer' COLLATE NOCASE)";
                var from = $"(SELECT \"Id\" FROM \"ClassificationValues\" WHERE \"Dimension\" = 'area' AND \"Name\" = '{legacy}' COLLATE NOCASE)";
                migrationBuilder.Sql($"UPDATE OR IGNORE \"CaseEventClassifications\" SET \"ClassificationValueId\" = {target} WHERE \"ClassificationValueId\" = {from};");
                migrationBuilder.Sql($"DELETE FROM \"CaseEventClassifications\" WHERE \"ClassificationValueId\" = {from};"); // already had the folder
                migrationBuilder.Sql($"DELETE FROM \"ClassificationValues\" WHERE \"Dimension\" = 'area' AND \"Name\" = '{legacy}' COLLATE NOCASE;");
            }

            // 3. Plan items: the old single Område text becomes a link (a value is created at top level when it is not in the list yet).
            const string legacyNames = "('Fellesareal', 'Fellesareal (alt!)')";
            migrationBuilder.Sql($"""
                INSERT INTO "ClassificationValues" ("Dimension", "Name", "SortOrder", "IsActive")
                SELECT 'area', TRIM("Area"), COALESCE((SELECT MAX("SortOrder") FROM "ClassificationValues" WHERE "Dimension" = 'area'), 0) + 1, 1
                FROM "PlanItems"
                WHERE TRIM(COALESCE("Area", '')) <> '' AND TRIM("Area") COLLATE NOCASE NOT IN {legacyNames}
                  AND NOT EXISTS (SELECT 1 FROM "ClassificationValues" v WHERE v."Dimension" = 'area' AND v."Name" = TRIM("PlanItems"."Area") COLLATE NOCASE)
                GROUP BY TRIM("Area") COLLATE NOCASE;
                """);
            migrationBuilder.Sql($"""
                INSERT INTO "PlanItemAreas" ("PlanItemId", "ClassificationValueId")
                SELECT p."Id", v."Id"
                FROM "PlanItems" p
                JOIN "ClassificationValues" v ON v."Dimension" = 'area'
                  AND v."Name" = CASE WHEN TRIM(p."Area") COLLATE NOCASE IN {legacyNames} THEN 'Fellesarealer' ELSE TRIM(p."Area") END COLLATE NOCASE
                WHERE TRIM(COALESCE(p."Area", '')) <> '';
                """);

            migrationBuilder.DropColumn(
                name: "Area",
                table: "PlanItems");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Area",
                table: "PlanItems",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            // Only the first Område survives the way back (the old model had one).
            migrationBuilder.Sql("""
                UPDATE "PlanItems" SET "Area" = (
                    SELECT v."Name" FROM "PlanItemAreas" a JOIN "ClassificationValues" v ON v."Id" = a."ClassificationValueId"
                    WHERE a."PlanItemId" = "PlanItems"."Id" ORDER BY a."Id" LIMIT 1);
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_ClassificationValues_ClassificationValues_ParentId",
                table: "ClassificationValues");

            migrationBuilder.DropTable(
                name: "PlanItemAreas");

            migrationBuilder.DropIndex(
                name: "IX_ClassificationValues_ParentId",
                table: "ClassificationValues");

            migrationBuilder.DropColumn(
                name: "ParentId",
                table: "ClassificationValues");
        }
    }
}
