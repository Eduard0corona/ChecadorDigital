-- Permisos del esquema hangfire (05 §4.4: jornada_worker = jornada_api + hangfire, outbox; ADR-012). El esquema está exento de RLS y de la clasificación de
-- table-classes.json (06 §4.2) y no guarda datos personales (argumentos de los jobs: solo IDs). Lo instala el DbMigrator antes de db/security
-- (HangfireSchemaMigration); sin él no se hace nada. SUPUESTO: GRANT a nivel de esquema, porque el almacenamiento de Hangfire es una caja negra de
-- infraestructura con sus propias tablas, y la regla «nunca a nivel de esquema» de 06 §5.1 es para las tablas de negocio. Solo el Worker: la API no
-- encola jobs todavía.
IF SCHEMA_ID(N'hangfire') IS NOT NULL
    GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::hangfire TO jornada_worker_role;
