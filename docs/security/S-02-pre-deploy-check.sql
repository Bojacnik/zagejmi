-- Audit S-02 pre-deploy check. Run against production before deploying the users migration
-- AddCaseInsensitiveIdentityAndBonusClaims. It must return no rows; otherwise the migration stops at startup.
-- Rows returned are real accounts that differ only in letter case: resolve them by hand (rename the user name,
-- or contact the owner of the e-mail) before deploying.

SELECT 'UserName' AS "Column", lower("UserName") AS "Value", array_agg("Id" ORDER BY "Id") AS "UserIds"
FROM users."Users"
GROUP BY lower("UserName")
HAVING count(*) > 1
UNION ALL
SELECT 'Email', lower("Email"), array_agg("Id" ORDER BY "Id")
FROM users."Users"
GROUP BY lower("Email")
HAVING count(*) > 1;

-- Informational: legacy user names containing @ (no longer allowed). They can still sign in only by e-mail; a user
-- name equal to someone else's e-mail no longer affects that person's login.
SELECT "Id", "UserName" FROM users."Users" WHERE "UserName" LIKE '%@%';
