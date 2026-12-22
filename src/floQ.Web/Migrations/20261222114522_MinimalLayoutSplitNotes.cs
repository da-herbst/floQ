using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace floQ.Web.Migrations
{
    /// <inheritdoc />
    public partial class MinimalLayoutSplitNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Der Block „Notes" (Steuerhinweis, Zahlungsziel, Bank) wird in drei Blöcke geteilt.
            // Gespeicherte Positionen so umrechnen, dass der Druck gleich bleibt:
            // Zeilenhöhe = Schriftgröße × 1,35; der Hinweis bricht unter 110 mm auf zwei Zeilen um.
            migrationBuilder.Sql("""
                INSERT INTO "BillingLayoutItems"
                    ("TenantId", "Template", "Key", "Label", "Group", "IsVisible", "Top", "Left", "Width", "FontSize", "SortOrder")
                SELECT "TenantId", 1, 'Payment', 'Zahlungsziel', "Group", TRUE,
                       LEAST(292, ROUND((COALESCE("Top", 260) + COALESCE("FontSize", 7.8) * 25.4 / 72
                           * (1.35 * CASE WHEN COALESCE("Width", 80) >= 110 THEN 1 ELSE 2 END))::numeric, 1)),
                       "Left", "Width", "FontSize", "SortOrder"
                FROM "BillingLayoutItems" WHERE "Template" = 1 AND "Key" = 'Notes';
                """);
            migrationBuilder.Sql("""
                INSERT INTO "BillingLayoutItems"
                    ("TenantId", "Template", "Key", "Label", "Group", "IsVisible", "Top", "Left", "Width", "FontSize", "SortOrder")
                SELECT "TenantId", 1, 'Bank', 'Bankverbindung', "Group", TRUE,
                       LEAST(292, ROUND((COALESCE("Top", 260) + COALESCE("FontSize", 7.8) * 25.4 / 72
                           * (1.35 * CASE WHEN COALESCE("Width", 80) >= 110 THEN 2 ELSE 3 END + 0.95))::numeric, 1)),
                       "Left", "Width", "FontSize", "SortOrder"
                FROM "BillingLayoutItems" WHERE "Template" = 1 AND "Key" = 'Notes';
                """);
            migrationBuilder.Sql("""
                UPDATE "BillingLayoutItems" SET "Key" = 'TaxNote', "Label" = 'Steuerhinweis'
                WHERE "Template" = 1 AND "Key" = 'Notes';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM "BillingLayoutItems" WHERE "Template" = 1 AND "Key" IN ('Payment', 'Bank');
                UPDATE "BillingLayoutItems" SET "Key" = 'Notes', "Label" = 'Hinweise und Bank'
                WHERE "Template" = 1 AND "Key" = 'TaxNote';
                """);
        }
    }
}
