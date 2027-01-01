using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Zagejmi.Infrastructure.Migrations.Wallets;

/// <inheritdoc />
public partial class _20261231082638_AddPayouts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Payouts",
            schema: "wallets",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                PlayerProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                Goins = table.Column<long>(type: "bigint", nullable: false),
                FromBonus = table.Column<long>(type: "bigint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ProtectedAccount = table.Column<string>(type: "text", nullable: true),
                AccountEnding = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                Number = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                RejectReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                HandledByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                NotifiedStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                Version = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Payouts", x => x.Id);
                table.CheckConstraint("CK_Payouts_Amounts", "\"Goins\" >= 500 AND \"FromBonus\" BETWEEN 0 AND \"Goins\"");
            });

        migrationBuilder.CreateIndex(
            name: "IX_Payouts_Number",
            schema: "wallets",
            table: "Payouts",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Payouts_Open",
            schema: "wallets",
            table: "Payouts",
            column: "PlayerProfileId",
            unique: true,
            filter: "\"Status\" IN ('Requested', 'Sending')");

        migrationBuilder.CreateIndex(
            name: "IX_Payouts_PlayerProfileId_CreatedAt",
            schema: "wallets",
            table: "Payouts",
            columns: new[] { "PlayerProfileId", "CreatedAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Payouts",
            schema: "wallets");
    }
}
