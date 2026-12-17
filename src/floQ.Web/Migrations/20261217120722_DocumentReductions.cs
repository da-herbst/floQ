using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace floQ.Web.Migrations
{
    /// <inheritdoc />
    public partial class DocumentReductions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ReductionId",
                table: "DocumentEntries",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "DocumentEntries",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_DocumentEntries_Id_DocumentId",
                table: "DocumentEntries",
                columns: new[] { "Id", "DocumentId" });

            migrationBuilder.CreateTable(
                name: "DocumentReductions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DocumentId = table.Column<int>(type: "integer", nullable: false),
                    Mode = table.Column<int>(type: "integer", nullable: false),
                    Percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    FixedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    VatRate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                    Label = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentReductions", x => x.Id);
                    table.UniqueConstraint("AK_DocumentReductions_Id_DocumentId", x => new { x.Id, x.DocumentId });
                    table.CheckConstraint("CK_DocumentReductions_Mode", "(\"Mode\" = 1 AND \"Percent\" IS NOT NULL AND \"Percent\" >= 0 AND \"FixedAmount\" IS NULL) OR (\"Mode\" = 2 AND \"FixedAmount\" IS NOT NULL AND \"FixedAmount\" >= 0 AND \"Percent\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_DocumentReductions_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "Documents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DocumentReductionBases",
                columns: table => new
                {
                    ReductionId = table.Column<int>(type: "integer", nullable: false),
                    BaseEntryId = table.Column<int>(type: "integer", nullable: false),
                    DocumentId = table.Column<int>(type: "integer", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentReductionBases", x => new { x.ReductionId, x.BaseEntryId });
                    table.ForeignKey(
                        name: "FK_DocumentReductionBases_DocumentEntries_BaseEntryId_Document~",
                        columns: x => new { x.BaseEntryId, x.DocumentId },
                        principalTable: "DocumentEntries",
                        principalColumns: new[] { "Id", "DocumentId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DocumentReductionBases_DocumentReductions_ReductionId_Docum~",
                        columns: x => new { x.ReductionId, x.DocumentId },
                        principalTable: "DocumentReductions",
                        principalColumns: new[] { "Id", "DocumentId" },
                        onDelete: ReferentialAction.Cascade);
                });

            // ── Datenübernahme: Rabattzeilen des Altmodells (ParentEntryIndex = SortOrder
            // der Hauptposition, DiscountPercent = Prozent-Eingabe) werden Minderungen mit
            // genau einer Basis. Gespeicherte Beträge bleiben unverändert (Beträge eines
            // Belegs werden nie neu gerechnet); der Euro-Rabatt wird als Betrag je Einheit
            // der Basis definiert. Rabattzeilen ohne auffindbare Hauptposition werden
            // Festbeträge ohne Basis zum Satz der Zeile.
            migrationBuilder.Sql("""
                ALTER TABLE "DocumentReductions" ADD COLUMN "LegacyEntryId" integer;

                INSERT INTO "DocumentReductions"
                    ("TenantId", "DocumentId", "Mode", "Percent", "FixedAmount", "VatRate", "Label", "SortOrder", "LegacyEntryId")
                SELECT d."TenantId", d."DocumentId",
                       CASE WHEN d."DiscountPercent" IS NOT NULL AND b."Id" IS NOT NULL THEN 1 ELSE 2 END,
                       CASE WHEN d."DiscountPercent" IS NOT NULL AND b."Id" IS NOT NULL THEN ABS(d."DiscountPercent") END,
                       CASE WHEN d."DiscountPercent" IS NOT NULL AND b."Id" IS NOT NULL THEN NULL
                            WHEN b."Id" IS NOT NULL AND b."Quantity" <> 0
                                THEN ROUND(ABS(d."Quantity" * d."UnitPrice") / ABS(b."Quantity"), 2)
                            ELSE ROUND(ABS(d."Quantity" * d."UnitPrice"), 2) END,
                       CASE WHEN b."Id" IS NULL THEN d."VatRate" END,
                       NULLIF(BTRIM(d."Description"), ''),
                       d."SortOrder",
                       d."Id"
                FROM "DocumentEntries" d
                LEFT JOIN "DocumentEntries" b
                       ON b."DocumentId" = d."DocumentId"
                      AND b."SortOrder" = d."ParentEntryIndex"
                      AND b."ParentEntryIndex" IS NULL
                WHERE d."ParentEntryIndex" IS NOT NULL;

                INSERT INTO "DocumentReductionBases" ("ReductionId", "BaseEntryId", "DocumentId", "TenantId")
                SELECT r."Id", b."Id", r."DocumentId", r."TenantId"
                FROM "DocumentReductions" r
                JOIN "DocumentEntries" d ON d."Id" = r."LegacyEntryId"
                JOIN "DocumentEntries" b
                  ON b."DocumentId" = d."DocumentId"
                 AND b."SortOrder" = d."ParentEntryIndex"
                 AND b."ParentEntryIndex" IS NULL;

                UPDATE "DocumentEntries" d
                SET "Kind" = 1, "ReductionId" = r."Id"
                FROM "DocumentReductions" r
                WHERE r."LegacyEntryId" = d."Id";

                ALTER TABLE "DocumentReductions" DROP COLUMN "LegacyEntryId";
                """);

            migrationBuilder.DropColumn(
                name: "DiscountPercent",
                table: "DocumentEntries");

            migrationBuilder.DropColumn(
                name: "ParentEntryIndex",
                table: "DocumentEntries");

            // Wächter: eine Basis muss eine Leistungszeile sein (batOS trg_reduction_base_is_position).
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION fn_reduction_base_is_position() RETURNS trigger AS $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM "DocumentEntries"
                                   WHERE "Id" = NEW."BaseEntryId" AND "Kind" = 0) THEN
                        RAISE EXCEPTION 'Basis einer Minderung muss eine Leistungszeile sein (Zeile %)', NEW."BaseEntryId";
                    END IF;
                    RETURN NEW;
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER trg_reduction_base_is_position
                    BEFORE INSERT OR UPDATE ON "DocumentReductionBases"
                    FOR EACH ROW EXECUTE FUNCTION fn_reduction_base_is_position();
                """);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentEntries_ReductionId",
                table: "DocumentEntries",
                column: "ReductionId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DocumentEntries_Kind",
                table: "DocumentEntries",
                sql: "(\"Kind\" = 0 AND \"ReductionId\" IS NULL) OR (\"Kind\" = 1 AND \"ReductionId\" IS NOT NULL AND \"UnitPrice\" <= 0)");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentReductionBases_BaseEntryId_DocumentId",
                table: "DocumentReductionBases",
                columns: new[] { "BaseEntryId", "DocumentId" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentReductionBases_ReductionId_DocumentId",
                table: "DocumentReductionBases",
                columns: new[] { "ReductionId", "DocumentId" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentReductionBases_TenantId",
                table: "DocumentReductionBases",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentReductions_DocumentId",
                table: "DocumentReductions",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentReductions_TenantId",
                table: "DocumentReductions",
                column: "TenantId");

            migrationBuilder.AddForeignKey(
                name: "FK_DocumentEntries_DocumentReductions_ReductionId",
                table: "DocumentEntries",
                column: "ReductionId",
                principalTable: "DocumentReductions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rückweg ins Altmodell: Positionsrabatte (genau eine Basis) werden wieder
            // Rabattzeilen mit ParentEntryIndex = SortOrder der Basis; Gesamtrabatte und
            // Festbeträge ohne Basis haben dort keine Entsprechung und entfallen.
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_reduction_base_is_position ON "DocumentReductionBases";
                DROP FUNCTION IF EXISTS fn_reduction_base_is_position();
                """);

            migrationBuilder.AddColumn<int>(
                name: "ParentEntryIndex",
                table: "DocumentEntries",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountPercent",
                table: "DocumentEntries",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "DocumentEntries" d
                SET "ParentEntryIndex" = b."SortOrder",
                    "DiscountPercent" = CASE WHEN r."Mode" = 1 THEN r."Percent" END
                FROM "DocumentReductions" r
                JOIN "DocumentReductionBases" rb ON rb."ReductionId" = r."Id"
                JOIN "DocumentEntries" b ON b."Id" = rb."BaseEntryId"
                WHERE d."ReductionId" = r."Id"
                  AND (SELECT COUNT(*) FROM "DocumentReductionBases" x WHERE x."ReductionId" = r."Id") = 1;

                DELETE FROM "DocumentEntries" WHERE "Kind" = 1 AND "ParentEntryIndex" IS NULL;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_DocumentEntries_DocumentReductions_ReductionId",
                table: "DocumentEntries");

            migrationBuilder.DropTable(
                name: "DocumentReductionBases");

            migrationBuilder.DropTable(
                name: "DocumentReductions");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_DocumentEntries_Id_DocumentId",
                table: "DocumentEntries");

            migrationBuilder.DropIndex(
                name: "IX_DocumentEntries_ReductionId",
                table: "DocumentEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DocumentEntries_Kind",
                table: "DocumentEntries");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "DocumentEntries");

            migrationBuilder.DropColumn(
                name: "ReductionId",
                table: "DocumentEntries");
        }
    }
}
