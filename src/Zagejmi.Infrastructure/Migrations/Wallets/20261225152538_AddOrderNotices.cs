using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zagejmi.Infrastructure.Migrations.Wallets;

/// <inheritdoc />
public partial class _20261225152538_AddOrderNotices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OrderNotices",
            schema: "wallets",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Recipient = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SendAfter = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrderNotices", x => x.Id);
                table.ForeignKey(
                    name: "FK_OrderNotices_Orders_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "wallets",
                    principalTable: "Orders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_OrderNotices_OrderId",
            schema: "wallets",
            table: "OrderNotices",
            column: "OrderId");

        migrationBuilder.CreateIndex(
            name: "IX_OrderNotices_SendAfter",
            schema: "wallets",
            table: "OrderNotices",
            column: "SendAfter",
            filter: "\"CompletedAt\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OrderNotices",
            schema: "wallets");
    }
}
