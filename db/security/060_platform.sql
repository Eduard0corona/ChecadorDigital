-- Permisos del catálogo normativo del esquema plat (BLK-F1-001; 06 ENT-RegulatoryParameterSet, -Parameter, -StatutoryHoliday, -AuthorityExportTemplate).
-- El esquema está exento de RLS y de la clasificación de table-classes.json (06 §4.2): no tiene tenant. Idempotente; las tablas las crea la migración de
-- PlatformDbContext antes de db/security (06 §9.1), y sin ellas no se hace nada.
--   jornada_app_role (Api; el Worker es miembro): solo SELECT. ILegalParameters lee los sets publicados; nadie de la aplicación cambia el catálogo todavía.
--   La doble aprobación de plataforma (BLK-F1-001 parte 1b) agrega aquí lo que necesite: el INSERT de un set y de sus filas, y el UPDATE de sus columnas de
--   estado. Una fila publicada nunca recibe UPDATE ni DELETE (RN-222: un resultado guarda la versión con la que se calculó).
IF OBJECT_ID(N'plat.RegulatoryParameterSet', N'U') IS NOT NULL
    GRANT SELECT ON plat.RegulatoryParameterSet TO jornada_app_role;

IF OBJECT_ID(N'plat.RegulatoryParameter', N'U') IS NOT NULL
    GRANT SELECT ON plat.RegulatoryParameter TO jornada_app_role;

IF OBJECT_ID(N'plat.StatutoryHoliday', N'U') IS NOT NULL
    GRANT SELECT ON plat.StatutoryHoliday TO jornada_app_role;

IF OBJECT_ID(N'plat.AuthorityExportTemplate', N'U') IS NOT NULL
    GRANT SELECT ON plat.AuthorityExportTemplate TO jornada_app_role;
