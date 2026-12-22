using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace floQ.Web.Migrations
{
    /// <inheritdoc />
    public partial class MinimalLayoutEditor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BillingLayoutItems_TenantId_Key_DocumentType",
                table: "BillingLayoutItems");

            migrationBuilder.AddColumn<int>(
                name: "Template",
                table: "BillingLayoutItems",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Text",
                table: "BillingLayoutItems",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_BillingLayoutItems_TenantId_Template_Key_DocumentType",
                table: "BillingLayoutItems",
                columns: new[] { "TenantId", "Template", "Key", "DocumentType" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Zeilen des Layouts „Minimal" kennt das alte Schema nicht.
            migrationBuilder.Sql("""DELETE FROM "BillingLayoutItems" WHERE "Template" = 1;""");

            migrationBuilder.DropIndex(
                name: "IX_BillingLayoutItems_TenantId_Template_Key_DocumentType",
                table: "BillingLayoutItems");

            migrationBuilder.DropColumn(
                name: "Template",
                table: "BillingLayoutItems");

            migrationBuilder.DropColumn(
                name: "Text",
                table: "BillingLayoutItems");

            migrationBuilder.CreateIndex(
                name: "IX_BillingLayoutItems_TenantId_Key_DocumentType",
                table: "BillingLayoutItems",
                columns: new[] { "TenantId", "Key", "DocumentType" },
                unique: true);
        }
    }
}
