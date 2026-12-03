-- Permisos y protección del catálogo normativo del esquema plat (BLK-F1-001; 06 ENT-RegulatoryParameterSet, -Parameter, -StatutoryHoliday,
-- -AuthorityExportTemplate). El esquema está exento de RLS y de la clasificación de table-classes.json (06 §4.2): no tiene tenant. Idempotente; las tablas
-- las crea la migración de PlatformDbContext antes de db/security (06 §9.1), y sin ellas no se hace nada.
--   jornada_app_role (Api; el Worker es miembro): lee el catálogo (ILegalParameters) y escribe lo que necesita la doble aprobación de plataforma (RF-PLT-008,
--   RN-243): el alta de un set y de sus filas, y el UPDATE solo de las columnas de estado del set. Nunca UPDATE ni DELETE de una fila del catálogo.
--   Los triggers protegen la versión publicada aun frente al dueño de la base (RN-222: un resultado guarda la versión con la que se calculó): un set
--   publicado no cambia ni se borra, y sus filas solo se agregan, cambian o quitan mientras el set es borrador ('Draft').
IF OBJECT_ID(N'plat.RegulatoryParameterSet', N'U') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON plat.RegulatoryParameterSet TO jornada_app_role;
    GRANT UPDATE (Status, FirstApprovedByUserId, SecondApprovedByUserId, PublishedAtUtc) ON plat.RegulatoryParameterSet TO jornada_app_role;
    EXEC (N'CREATE OR ALTER TRIGGER plat.TR_RegulatoryParameterSet_Published ON plat.RegulatoryParameterSet AFTER UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM deleted WHERE Status = ''Published'')
        THROW 51001, N''Un set publicado del catálogo no cambia ni se borra: una corrección es un set nuevo (RN-222).'', 1;
END;');
END;

IF OBJECT_ID(N'plat.RegulatoryParameter', N'U') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON plat.RegulatoryParameter TO jornada_app_role;
    EXEC (N'CREATE OR ALTER TRIGGER plat.TR_RegulatoryParameter_DraftOnly ON plat.RegulatoryParameter AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1
               FROM (SELECT ParameterSetId FROM inserted UNION ALL SELECT ParameterSetId FROM deleted) AS changed
               JOIN plat.RegulatoryParameterSet AS parameterSet ON parameterSet.Id = changed.ParameterSetId
               WHERE parameterSet.Status <> ''Draft'')
        THROW 51002, N''Las filas de un set solo cambian mientras es borrador: un set aprobado o publicado no cambia (RN-222).'', 1;
END;');
END;

IF OBJECT_ID(N'plat.StatutoryHoliday', N'U') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON plat.StatutoryHoliday TO jornada_app_role;
    EXEC (N'CREATE OR ALTER TRIGGER plat.TR_StatutoryHoliday_DraftOnly ON plat.StatutoryHoliday AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1
               FROM (SELECT ParameterSetId FROM inserted UNION ALL SELECT ParameterSetId FROM deleted) AS changed
               JOIN plat.RegulatoryParameterSet AS parameterSet ON parameterSet.Id = changed.ParameterSetId
               WHERE parameterSet.Status <> ''Draft'')
        THROW 51002, N''Los días de un set solo cambian mientras es borrador: un set aprobado o publicado no cambia (RN-222).'', 1;
END;');
END;

IF OBJECT_ID(N'plat.AuthorityExportTemplate', N'U') IS NOT NULL
    GRANT SELECT ON plat.AuthorityExportTemplate TO jornada_app_role;
