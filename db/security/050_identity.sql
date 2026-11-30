-- Permisos del esquema identity (05 §4.4, 06 §3.2; D16). El esquema está exento de RLS y de la clasificación de table-classes.json (06 §4.2): guarda las
-- cuentas, las membresías (solo IDs) y los almacenes de OpenIddict. Idempotente; las tablas las crea la migración de JornadaIdentityDbContext antes de
-- db/security (06 §9.1). El nombre del esquema va entre corchetes: IDENTITY es palabra reservada de T-SQL.
--   jornada_identity_role (Jornada.Identity): DML en el esquema identity. SUPUESTO: GRANT a nivel de esquema, excepción a 06 §5.1 («sin GRANT a nivel de
--   esquema para UPDATE/DELETE»), porque las tablas de ASP.NET Core Identity y de OpenIddict son de sus bibliotecas (como hangfire, 040_hangfire.sql) y la
--   regla es para las tablas de negocio clasificadas. El historial de migraciones del esquema es del migrador: un DENY de objeto (sin GRANT de columna que
--   lo anule) le quita al host todo acceso a él; si no, un host comprometido podría borrar o falsear filas y romper o saltarse una migración.
--   jornada_app_role (Api): solo SELECT de TenantMembership (GET /me/tenants, 07 API-Session; SUPUESTO: 05 §4.4 no lo lista); nada más del esquema.
IF SCHEMA_ID(N'identity') IS NOT NULL
    GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::[identity] TO jornada_identity_role;

IF OBJECT_ID(N'[identity].__EFMigrationsHistory', N'U') IS NOT NULL
    DENY SELECT, INSERT, UPDATE, DELETE ON [identity].__EFMigrationsHistory TO jornada_identity_role;

IF OBJECT_ID(N'[identity].TenantMembership', N'U') IS NOT NULL
    GRANT SELECT ON [identity].TenantMembership TO jornada_app_role;
