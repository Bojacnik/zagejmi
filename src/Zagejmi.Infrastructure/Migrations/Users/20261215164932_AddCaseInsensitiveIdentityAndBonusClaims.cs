using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zagejmi.Infrastructure.Migrations.Users;

/// <inheritdoc />
public partial class _20261215164932_AddCaseInsensitiveIdentityAndBonusClaims : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Audit S-02: user names and emails must be unique regardless of case. Rows that differ only in case cannot
        // be merged automatically (each is a real account), so stop with a clear message instead of a bare unique
        // violation. Only counts are reported, no addresses; docs/security/S-02-pre-deploy-check.sql lists the rows.
        migrationBuilder.Sql(
            """
            DO $$
            DECLARE
                user_name_duplicates integer;
                email_duplicates integer;
            BEGIN
                SELECT count(*) INTO user_name_duplicates
                FROM (SELECT 1 FROM users."Users" GROUP BY lower("UserName") HAVING count(*) > 1) d;
                SELECT count(*) INTO email_duplicates
                FROM (SELECT 1 FROM users."Users" GROUP BY lower("Email") HAVING count(*) > 1) d;

                IF user_name_duplicates > 0 OR email_duplicates > 0 THEN
                    RAISE EXCEPTION 'Zagejmi users: % user name(s) and % email(s) have case-insensitive duplicates; resolve them before migrating (see docs/security/S-02-pre-deploy-check.sql).',
                        user_name_duplicates, email_duplicates;
                END IF;
            END $$;
            """);

        migrationBuilder.Sql(
            """
            CREATE UNIQUE INDEX "IX_Users_lower_UserName" ON users."Users" (lower("UserName"));
            CREATE UNIQUE INDEX "IX_Users_lower_Email" ON users."Users" (lower("Email"));
            """);

        migrationBuilder.CreateTable(
            name: "SignUpBonusClaims",
            schema: "users",
            columns: table => new
            {
                CanonicalEmail = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                ClaimedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignUpBonusClaims", x => x.CanonicalEmail);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SignUpBonusClaims_UserId",
            schema: "users",
            table: "SignUpBonusClaims",
            column: "UserId");

        // Audit S-05: verified users have had their chance at the sign-up bonus, so their mailboxes are claimed
        // (the earliest verified account per mailbox). Same rules as CanonicalEmail.For: lowercase, drop +tag,
        // drop dots for gmail.com / googlemail.com (folded to gmail.com).
        migrationBuilder.Sql(
            """
            INSERT INTO users."SignUpBonusClaims" ("CanonicalEmail", "UserId", "ClaimedAt")
            SELECT DISTINCT ON (canonical) canonical, "Id", "EmailVerifiedAt"
            FROM (
                SELECT "Id", "EmailVerifiedAt",
                       CASE WHEN domain IN ('gmail.com', 'googlemail.com')
                            THEN replace(local, '.', '') || '@gmail.com'
                            ELSE local || '@' || domain
                       END AS canonical
                FROM (
                    SELECT "Id", "EmailVerifiedAt",
                           split_part(substring(email FROM '^(.*)@'), '+', 1) AS local,
                           substring(email FROM '@([^@]*)$') AS domain
                    FROM (SELECT "Id", "EmailVerifiedAt", lower(btrim("Email")) AS email
                          FROM users."Users"
                          WHERE "EmailVerifiedAt" IS NOT NULL AND "Email" LIKE '%@%') u
                ) parts
            ) c
            ORDER BY canonical, "EmailVerifiedAt", "Id";
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP INDEX users."IX_Users_lower_UserName";
            DROP INDEX users."IX_Users_lower_Email";
            """);

        migrationBuilder.DropTable(
            name: "SignUpBonusClaims",
            schema: "users");
    }
}
