using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zagejmi.Infrastructure.Migrations.Users;

/// <inheritdoc />
public partial class _20270101101649_AddAccountBans : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AccountBans",
            schema: "users",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                EmailFingerprint = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                BannedBy = table.Column<Guid>(type: "uuid", nullable: false),
                BannedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountBans", x => x.UserId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AccountBans_BannedAt",
            schema: "users",
            table: "AccountBans",
            column: "BannedAt",
            filter: "\"FinishedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_AccountBans_EmailFingerprint",
            schema: "users",
            table: "AccountBans",
            column: "EmailFingerprint");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AccountBans",
            schema: "users");
    }
}
