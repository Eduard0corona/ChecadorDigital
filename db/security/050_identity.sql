-- Permisos del esquema identity (05 §4.4, 06 §3.2; D16). El esquema está exento de RLS y de la clasificación de table-classes.json (06 §4.2): guarda las
-- cuentas, las membresías (solo IDs) y los almacenes de OpenIddict. Idempotente; las tablas las crea la migración de JornadaIdentityDbContext antes de
-- db/security (06 §9.1). El nombre del esquema va entre corchetes: IDENTITY es palabra reservada de T-SQL.
--   jornada_identity_role (Jornada.Identity): DML en el esquema identity. GRANT a nivel de esquema porque las tablas de ASP.NET Core Identity y de OpenIddict
--   son de sus bibliotecas (como hangfire); la regla «nunca a nivel de esquema» de 06 §5.1 es para las tablas de negocio clasificadas.
--   jornada_app_role (Api): solo SELECT de TenantMembership (GET /me/tenants, 07 API-Session; SUPUESTO: 05 §4.4 no lo lista); nada más del esquema.
IF SCHEMA_ID(N'identity') IS NOT NULL
    GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::[identity] TO jornada_identity_role;

IF OBJECT_ID(N'[identity].TenantMembership', N'U') IS NOT NULL
    GRANT SELECT ON [identity].TenantMembership TO jornada_app_role;
