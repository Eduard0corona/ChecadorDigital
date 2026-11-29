-- Roles de base de datos de las identidades de la aplicación (05 §4.4, SEC-004). Idempotente. Los permisos por tabla los genera Jornada.DbMigrator
-- desde db/security/table-classes.json (06 §5.1): nunca un GRANT de UPDATE o DELETE a nivel de esquema. Los usuarios contenidos de Entra
-- (jornada_api, jornada_worker, jornada_identity, jornada_retention, jornada_reader) los crea y agrega a estos roles la IaC de cada entorno
-- (BLK-F0-008); jornada_migrator es db_owner solo en la ventana de despliegue. Ningún rol recibe DDL ni ALTER ANY SECURITY POLICY.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF DATABASE_PRINCIPAL_ID(N'jornada_app_role') IS NULL EXEC (N'CREATE ROLE jornada_app_role AUTHORIZATION dbo;');             -- Api y Worker
IF DATABASE_PRINCIPAL_ID(N'jornada_worker_role') IS NULL EXEC (N'CREATE ROLE jornada_worker_role AUTHORIZATION dbo;');       -- Worker: + outbox y hangfire
IF DATABASE_PRINCIPAL_ID(N'jornada_identity_role') IS NULL EXEC (N'CREATE ROLE jornada_identity_role AUTHORIZATION dbo;');   -- Identity: esquema identity
IF DATABASE_PRINCIPAL_ID(N'jornada_retention_role') IS NULL EXEC (N'CREATE ROLE jornada_retention_role AUTHORIZATION dbo;'); -- Retención y baja de tenant
IF DATABASE_PRINCIPAL_ID(N'jornada_reader_role') IS NULL EXEC (N'CREATE ROLE jornada_reader_role AUTHORIZATION dbo;');       -- Reportes y exportaciones

-- El Worker hace todo lo que hace el Api.
IF NOT EXISTS (SELECT 1 FROM sys.database_role_members
               WHERE role_principal_id = DATABASE_PRINCIPAL_ID(N'jornada_app_role') AND member_principal_id = DATABASE_PRINCIPAL_ID(N'jornada_worker_role'))
    ALTER ROLE jornada_app_role ADD MEMBER jornada_worker_role;

COMMIT TRANSACTION;
