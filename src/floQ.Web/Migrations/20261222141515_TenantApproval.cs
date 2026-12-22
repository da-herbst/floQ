using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace floQ.Web.Migrations
{
    /// <inheritdoc />
    public partial class TenantApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "EmailVerifiedAtUtc",
                table: "Users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovedAtUtc",
                table: "Tenants",
                type: "timestamp with time zone",
                nullable: true);

            // Bestand läuft weiter: vorhandene Mandanten gelten als freigeschaltet, ihre
            // User als bestätigt. Wer doch warten soll, entscheidet OPS beim nächsten Sync.
            migrationBuilder.Sql("""
                UPDATE "Tenants" SET "ApprovedAtUtc" = now();
                UPDATE "Users" SET "EmailVerifiedAtUtc" = now()
                WHERE "Id" IN (SELECT "UserId" FROM "UserTenants");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EmailVerifiedAtUtc",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ApprovedAtUtc",
                table: "Tenants");
        }
    }
}
