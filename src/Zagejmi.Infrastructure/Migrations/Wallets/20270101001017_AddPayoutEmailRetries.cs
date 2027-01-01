using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zagejmi.Infrastructure.Migrations.Wallets;

/// <inheritdoc />
public partial class _20270101001017_AddPayoutEmailRetries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "NotifyAfter",
            schema: "wallets",
            table: "Payouts",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "NotifyFailures",
            schema: "wallets",
            table: "Payouts",
            type: "integer",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "NotifyAfter",
            schema: "wallets",
            table: "Payouts");

        migrationBuilder.DropColumn(
            name: "NotifyFailures",
            schema: "wallets",
            table: "Payouts");
    }
}
