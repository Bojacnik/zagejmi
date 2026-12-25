using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zagejmi.Infrastructure.Migrations.Wallets;

/// <inheritdoc />
public partial class _20261225191530_AddTopUps : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "TopUps",
            schema: "wallets",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CustomerProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                Goins = table.Column<long>(type: "bigint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SessionId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                PaymentId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                PaidAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Returned = table.Column<long>(type: "bigint", nullable: false),
                Recovered = table.Column<long>(type: "bigint", nullable: false),
                ReportedDebt = table.Column<long>(type: "bigint", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TopUps", x => x.Id);
                table.CheckConstraint("CK_TopUps_Amounts", "\"Goins\" > 0 AND \"Returned\" BETWEEN 0 AND \"Goins\" AND \"Recovered\" BETWEEN 0 AND \"Goins\"");
            });

        migrationBuilder.CreateIndex(
            name: "IX_TopUps_CustomerProfileId_CreatedAt",
            schema: "wallets",
            table: "TopUps",
            columns: new[] { "CustomerProfileId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_TopUps_Debt",
            schema: "wallets",
            table: "TopUps",
            column: "CreatedAt",
            filter: "\"Returned\" > \"Recovered\"");

        migrationBuilder.CreateIndex(
            name: "IX_TopUps_Open",
            schema: "wallets",
            table: "TopUps",
            column: "CreatedAt",
            filter: "\"Status\" = 'Open'");

        migrationBuilder.CreateIndex(
            name: "IX_TopUps_PaymentId",
            schema: "wallets",
            table: "TopUps",
            column: "PaymentId",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "TopUps",
            schema: "wallets");
    }
}
