-- Permisos del esquema identity (05 §4.4, 06 §3.2; D16). El esquema está exento de RLS y de la clasificación de table-classes.json (06 §4.2): guarda las
-- cuentas, las membresías (solo IDs) y los almacenes de OpenIddict. Idempotente; las tablas las crea la migración de JornadaIdentityDbContext antes de
-- db/security (06 §9.1). El nombre del esquema va entre corchetes: IDENTITY es palabra reservada de T-SQL.
--   jornada_identity_role (Jornada.Identity): DML en el esquema identity. SUPUESTO: GRANT a nivel de esquema, excepción a 06 §5.1 («sin GRANT a nivel de
--   esquema para UPDATE/DELETE»), porque las tablas de ASP.NET Core Identity y de OpenIddict son de sus bibliotecas (como hangfire, 040_hangfire.sql) y la
--   regla es para las tablas de negocio clasificadas. El historial de migraciones del esquema es del migrador: un DENY de objeto (sin GRANT de columna que
--   lo anule) le quita al host todo acceso a él; si no, un host comprometido podría borrar o falsear filas y romper o saltarse una migración.
--   jornada_app_role (Api): solo SELECT de TenantMembership (GET /me/tenants, 07 API-Session; SUPUESTO: 05 §4.4 no lo lista) y de la vista
--   TenantMemberDirectory (GET /users, UX-098: el nombre, el estado de la membresía, el trabajador vinculado y si la cuenta tiene segundo factor;
--   SUPUESTO: 05 §4.4 tampoco la lista, BLK-F1-008 8g-1) y lo que sigue de ActivationCode; nada más del esquema, ni [identity].[User] (correo,
--   celular, contraseña y llaves). La vista y sus tablas son del mismo dueño, así que la cadena de propiedad le deja leer la vista sin permiso sobre
--   las tablas.
--   jornada_app_role y ActivationCode (06 ENT-ActivationCode: «lo inserta jornada_api con INSERT + UPDATE (RevokedAtUtc)», BLK-F1-009 9a): INSERT de la
--   fila y UPDATE solo de RevokedAtUtc, para revocar los códigos abiertos de un trabajador al emitirle otro o al cancelar su invitación. SUPUESTO: el
--   UPDATE filtra por Id o por (TenantId, EmployeeId) y por los códigos que siguen abiertos, y SQL Server exige SELECT de las columnas del WHERE; se
--   concede solo de Id, TenantId, EmployeeId, RedeemedAtUtc y RevokedAtUtc. Nunca de CodeHash ni de Attempts: la Api no compara códigos ni cuenta
--   intentos (eso es de Identity), y el mapeo de EF no genera valores en la base, así que el INSERT no lee nada de vuelta.
--   jornada_worker_role hereda estos permisos porque es miembro de jornada_app_role (020_roles.sql).
--   jornada_identity_role y ActivationCode (SEC-004, SEC-027; BLK-F1-009 9d-1): el GRANT del esquema se recorta a lo que Identity necesita, leer el
--   código por su hash y contar sus intentos (UPDATE solo de Attempts). Sin INSERT ni DELETE y sin UPDATE de ninguna otra columna: un host comprometido no
--   puede crear un código, ni reabrir uno vencido, canjeado o revocado, ni cambiar su trabajador o su tenant, y así tampoco puede usar
--   [identity].ActivationContact (055) para leer el contacto de un trabajador que no tenga un código abierto emitido por la Api. El canje lo hará un
--   procedimiento con permisos del dueño. DENY por columna (gana al GRANT del esquema) y no un DENY de tabla con GRANT de Attempts: que un GRANT de
--   columna anule un DENY de tabla es una excepción de SQL Server que quita el modo de cumplimiento de criterios comunes. Lista cerrada de columnas: una columna nueva quedaría con el UPDATE del esquema, y la prueba SEC-004 de ActivationCodeSchemaTests
--   exige que Attempts sea la única que Identity puede actualizar.
IF SCHEMA_ID(N'identity') IS NOT NULL
    GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::[identity] TO jornada_identity_role;

IF OBJECT_ID(N'[identity].__EFMigrationsHistory', N'U') IS NOT NULL
    DENY SELECT, INSERT, UPDATE, DELETE ON [identity].__EFMigrationsHistory TO jornada_identity_role;

IF OBJECT_ID(N'[identity].TenantMembership', N'U') IS NOT NULL
    GRANT SELECT ON [identity].TenantMembership TO jornada_app_role;

IF OBJECT_ID(N'[identity].TenantMemberDirectory', N'V') IS NOT NULL
    GRANT SELECT ON [identity].TenantMemberDirectory TO jornada_app_role;

IF OBJECT_ID(N'[identity].ActivationCode', N'U') IS NOT NULL
BEGIN
    GRANT INSERT ON [identity].ActivationCode TO jornada_app_role;
    GRANT SELECT ON [identity].ActivationCode (Id, TenantId, EmployeeId, RedeemedAtUtc, RevokedAtUtc) TO jornada_app_role;
    GRANT UPDATE ON [identity].ActivationCode (RevokedAtUtc) TO jornada_app_role;
    DENY INSERT, DELETE ON [identity].ActivationCode TO jornada_identity_role;
    DENY UPDATE ON [identity].ActivationCode (Id, TenantId, EmployeeId, CodeHash, Channel, ExpiresAtUtc, RedeemedAtUtc, RevokedAtUtc) TO jornada_identity_role;
END
