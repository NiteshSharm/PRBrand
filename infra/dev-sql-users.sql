-- Run once against sqldb-aibrand-swc-dev as a member of erio-dev-sql-admins.
-- Use Microsoft Entra authentication from a machine that can reach the private SQL endpoint.
-- Safe to rerun: principals and role memberships are checked before changes.

IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'id-aibrand-swc-api-dev')
    EXEC(N'CREATE USER [id-aibrand-swc-api-dev] FROM EXTERNAL PROVIDER');
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'id-aibrand-swc-worker-dev')
    EXEC(N'CREATE USER [id-aibrand-swc-worker-dev] FROM EXTERNAL PROVIDER');
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'id-aibrand-swc-migration-dev')
    EXEC(N'CREATE USER [id-aibrand-swc-migration-dev] FROM EXTERNAL PROVIDER');

IF COALESCE(IS_ROLEMEMBER(N'db_datareader', N'id-aibrand-swc-api-dev'), 0) <> 1
    ALTER ROLE db_datareader ADD MEMBER [id-aibrand-swc-api-dev];
IF COALESCE(IS_ROLEMEMBER(N'db_datawriter', N'id-aibrand-swc-api-dev'), 0) <> 1
    ALTER ROLE db_datawriter ADD MEMBER [id-aibrand-swc-api-dev];
IF COALESCE(IS_ROLEMEMBER(N'db_datareader', N'id-aibrand-swc-worker-dev'), 0) <> 1
    ALTER ROLE db_datareader ADD MEMBER [id-aibrand-swc-worker-dev];
IF COALESCE(IS_ROLEMEMBER(N'db_datawriter', N'id-aibrand-swc-worker-dev'), 0) <> 1
    ALTER ROLE db_datawriter ADD MEMBER [id-aibrand-swc-worker-dev];
IF COALESCE(IS_ROLEMEMBER(N'db_owner', N'id-aibrand-swc-migration-dev'), 0) <> 1
    ALTER ROLE db_owner ADD MEMBER [id-aibrand-swc-migration-dev];

SELECT dp.name AS principal_name, role.name AS role_name
FROM sys.database_role_members AS drm
JOIN sys.database_principals AS dp ON dp.principal_id = drm.member_principal_id
JOIN sys.database_principals AS role ON role.principal_id = drm.role_principal_id
WHERE dp.name IN (N'id-aibrand-swc-api-dev', N'id-aibrand-swc-worker-dev', N'id-aibrand-swc-migration-dev')
ORDER BY dp.name, role.name;
