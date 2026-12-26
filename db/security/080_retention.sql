-- Dueño del esquema retention (06 §8; resolución del dueño del 17-dic-2026 en el PR #48; ADR-IMP-015). Idempotente.
-- jornada_retention_owner es un usuario dedicado WITHOUT LOGIN, distinto de dbo, del dueño de las tablas de negocio y de las identidades de ejecución
-- y de despliegue. No pertenece a ningún rol, nadie recibe IMPERSONATE sobre él y no conserva CONNECT: ni siquiera el dueño de la base puede actuar
-- como él (EXECUTE AS USER falla con el error 916), y sus procedimientos siguen corriendo porque la ejecución de un módulo no lo exige. Como el dueño
-- de los procedimientos y el de las tablas son distintos, la cadena de propiedad se rompe y cada procedimiento alcanza las tablas solo por su firma
-- (Jornada.DbMigrator, RetentionProceduresReader). Los procedimientos, sus certificados y el EXECUTE del rol los pone ese paso, no este script.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF DATABASE_PRINCIPAL_ID(N'jornada_retention_owner') IS NULL EXEC (N'CREATE USER jornada_retention_owner WITHOUT LOGIN;');
REVOKE CONNECT FROM jornada_retention_owner;

IF SCHEMA_ID(N'retention') IS NULL
    EXEC (N'CREATE SCHEMA retention AUTHORIZATION jornada_retention_owner;');
ELSE IF (SELECT principal_id FROM sys.schemas WHERE name = N'retention') <> DATABASE_PRINCIPAL_ID(N'jornada_retention_owner')
    ALTER AUTHORIZATION ON SCHEMA::retention TO jornada_retention_owner;

COMMIT TRANSACTION;
