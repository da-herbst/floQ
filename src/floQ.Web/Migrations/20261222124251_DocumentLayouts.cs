using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace floQ.Web.Migrations
{
    /// <inheritdoc />
    public partial class DocumentLayouts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BillingLayoutItems_TenantId_Template_Key_DocumentType",
                table: "BillingLayoutItems");

            migrationBuilder.RenameColumn(
                name: "DocumentTemplate",
                table: "CompanyProfiles",
                newName: "DefaultLayoutId");

            migrationBuilder.RenameColumn(
                name: "Template",
                table: "BillingLayoutItems",
                newName: "LayoutId");

            migrationBuilder.AddColumn<int>(
                name: "LayoutId",
                table: "Documents",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DocumentLayouts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Template = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentLayouts", x => x.Id);
                });

            // Jeder Tenant bekommt beide bisherigen Layouts als Zeile. Die umbenannten Spalten enthalten
            // hier noch die Druckvorlage (0 = klassisch, 1 = Minimal) und werden auf die neuen Ids
            // umgeschlüsselt; fertige Belege behalten ausdrücklich ihr bisheriges Layout.
            migrationBuilder.Sql("""
                INSERT INTO "DocumentLayouts" ("TenantId", "Name", "Template", "CreatedAtUtc", "UpdatedAtUtc")
                SELECT t."TenantId", v.name, v.template, now(), now()
                FROM (SELECT "TenantId" FROM "CompanyProfiles" UNION SELECT "TenantId" FROM "BillingLayoutItems") t
                CROSS JOIN (VALUES ('Klassisch', 0), ('Minimal', 1)) AS v(name, template);

                UPDATE "CompanyProfiles" p SET "DefaultLayoutId" = l."Id"
                FROM "DocumentLayouts" l WHERE l."TenantId" = p."TenantId" AND l."Template" = p."DefaultLayoutId";

                UPDATE "BillingLayoutItems" i SET "LayoutId" = l."Id"
                FROM "DocumentLayouts" l WHERE l."TenantId" = i."TenantId" AND l."Template" = i."LayoutId";

                UPDATE "Documents" d SET "LayoutId" = p."DefaultLayoutId"
                FROM "CompanyProfiles" p WHERE p."TenantId" = d."TenantId" AND d."Status" <> 0;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Documents_LayoutId",
                table: "Documents",
                column: "LayoutId");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyProfiles_DefaultLayoutId",
                table: "CompanyProfiles",
                column: "DefaultLayoutId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingLayoutItems_LayoutId_Key_DocumentType",
                table: "BillingLayoutItems",
                columns: new[] { "LayoutId", "Key", "DocumentType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLayouts_TenantId",
                table: "DocumentLayouts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLayouts_TenantId_Name",
                table: "DocumentLayouts",
                columns: new[] { "TenantId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_BillingLayoutItems_DocumentLayouts_LayoutId",
                table: "BillingLayoutItems",
                column: "LayoutId",
                principalTable: "DocumentLayouts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_CompanyProfiles_DocumentLayouts_DefaultLayoutId",
                table: "CompanyProfiles",
                column: "DefaultLayoutId",
                principalTable: "DocumentLayouts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Documents_DocumentLayouts_LayoutId",
                table: "Documents",
                column: "LayoutId",
                principalTable: "DocumentLayouts",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BillingLayoutItems_DocumentLayouts_LayoutId",
                table: "BillingLayoutItems");

            migrationBuilder.DropForeignKey(
                name: "FK_CompanyProfiles_DocumentLayouts_DefaultLayoutId",
                table: "CompanyProfiles");

            migrationBuilder.DropForeignKey(
                name: "FK_Documents_DocumentLayouts_LayoutId",
                table: "Documents");

            // Das alte Schema kennt je Tenant nur ein gestaltbares Layout: das Standard-Layout, sonst das älteste.
            migrationBuilder.Sql("""
                DELETE FROM "BillingLayoutItems" i USING "DocumentLayouts" l
                WHERE l."Id" = i."LayoutId" AND l."Template" = 1 AND l."Id" <> (
                    SELECT k."Id" FROM "DocumentLayouts" k
                    LEFT JOIN "CompanyProfiles" p ON p."DefaultLayoutId" = k."Id"
                    WHERE k."TenantId" = l."TenantId" AND k."Template" = 1
                    ORDER BY (p."Id" IS NULL), k."Id" LIMIT 1);

                DROP INDEX "IX_BillingLayoutItems_LayoutId_Key_DocumentType";

                UPDATE "BillingLayoutItems" i SET "LayoutId" = l."Template"
                FROM "DocumentLayouts" l WHERE l."Id" = i."LayoutId";

                UPDATE "CompanyProfiles" p SET "DefaultLayoutId" = l."Template"
                FROM "DocumentLayouts" l WHERE l."Id" = p."DefaultLayoutId";
                """);

            migrationBuilder.DropTable(
                name: "DocumentLayouts");

            migrationBuilder.DropIndex(
                name: "IX_Documents_LayoutId",
                table: "Documents");

            migrationBuilder.DropIndex(
                name: "IX_CompanyProfiles_DefaultLayoutId",
                table: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "LayoutId",
                table: "Documents");

            migrationBuilder.RenameColumn(
                name: "DefaultLayoutId",
                table: "CompanyProfiles",
                newName: "DocumentTemplate");

            migrationBuilder.RenameColumn(
                name: "LayoutId",
                table: "BillingLayoutItems",
                newName: "Template");

            migrationBuilder.CreateIndex(
                name: "IX_BillingLayoutItems_TenantId_Template_Key_DocumentType",
                table: "BillingLayoutItems",
                columns: new[] { "TenantId", "Template", "Key", "DocumentType" },
                unique: true);
        }
    }
}
