using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace floQ.Web.Migrations
{
    /// <inheritdoc />
    public partial class ConfigurableDocumentNumbers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "TypeCode",
                table: "DocumentNumberConfigs",
                newName: "YearDigits");

            migrationBuilder.AlterColumn<string>(
                name: "Separator",
                table: "DocumentNumberConfigs",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(5)",
                oldMaxLength: 5);

            migrationBuilder.AddColumn<string>(
                name: "Prefix",
                table: "DocumentNumberConfigs",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            // Bestehende Nummernkreise behalten ihr Bild: „2026-11-0001" ist jetzt
            // Jahr + Trenner „-11-" + Zähler. YearDigits enthält hier noch den TypeCode.
            migrationBuilder.Sql("""
                UPDATE "DocumentNumberConfigs"
                SET "Separator" = "Separator" || LPAD("YearDigits"::text, 2, '0') || "Separator", "YearDigits" = 4;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Eigene Formate kennt das alte Schema nicht — zurück auf JJJJ-CC-NNNN.
            migrationBuilder.Sql("""
                UPDATE "DocumentNumberConfigs" SET "Separator" = '-', "YearDigits" = 9 + "DocumentType";
                """);

            migrationBuilder.DropColumn(
                name: "Prefix",
                table: "DocumentNumberConfigs");

            migrationBuilder.RenameColumn(
                name: "YearDigits",
                table: "DocumentNumberConfigs",
                newName: "TypeCode");

            migrationBuilder.AlterColumn<string>(
                name: "Separator",
                table: "DocumentNumberConfigs",
                type: "character varying(5)",
                maxLength: 5,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(10)",
                oldMaxLength: 10);
        }
    }
}
