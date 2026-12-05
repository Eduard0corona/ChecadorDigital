-- Permisos del esquema identity (05 §4.4, 06 §3.2; D16). El esquema está exento de RLS y de la clasificación de table-classes.json (06 §4.2): guarda las
-- cuentas, las membresías (solo IDs) y los almacenes de OpenIddict. Idempotente; las tablas las crea la migración de JornadaIdentityDbContext antes de
-- db/security (06 §9.1). El nombre del esquema va entre corchetes: IDENTITY es palabra reservada de T-SQL.
--   jornada_identity_role (Jornada.Identity): DML en el esquema identity. SUPUESTO: GRANT a nivel de esquema, excepción a 06 §5.1 («sin GRANT a nivel de
--   esquema para UPDATE/DELETE»), porque las tablas de ASP.NET Core Identity y de OpenIddict son de sus bibliotecas (como hangfire, 040_hangfire.sql) y la
--   regla es para las tablas de negocio clasificadas. El historial de migraciones del esquema es del migrador: un DENY de objeto (sin GRANT de columna que
--   lo anule) le quita al host todo acceso a él; si no, un host comprometido podría borrar o falsear filas y romper o saltarse una migración.
--   jornada_app_role (Api): solo SELECT de TenantMembership (GET /me/tenants, 07 API-Session; SUPUESTO: 05 §4.4 no lo lista) y de la vista
--   TenantMemberDirectory (GET /users, UX-098: el nombre, el estado de la membresía, el trabajador vinculado y si la cuenta tiene segundo factor;
--   SUPUESTO: 05 §4.4 tampoco la lista, BLK-F1-008 8g-1); nada más del esquema, ni [identity].[User] (correo, celular, contraseña y llaves). La vista
--   y sus tablas son del mismo dueño, así que la cadena de propiedad le deja leer la vista sin permiso sobre las tablas.
--   jornada_worker_role hereda estas lecturas porque es miembro de jornada_app_role (020_roles.sql).
IF SCHEMA_ID(N'identity') IS NOT NULL
    GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::[identity] TO jornada_identity_role;

IF OBJECT_ID(N'[identity].__EFMigrationsHistory', N'U') IS NOT NULL
    DENY SELECT, INSERT, UPDATE, DELETE ON [identity].__EFMigrationsHistory TO jornada_identity_role;

IF OBJECT_ID(N'[identity].TenantMembership', N'U') IS NOT NULL
    GRANT SELECT ON [identity].TenantMembership TO jornada_app_role;

IF OBJECT_ID(N'[identity].TenantMemberDirectory', N'V') IS NOT NULL
    GRANT SELECT ON [identity].TenantMemberDirectory TO jornada_app_role;
