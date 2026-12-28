-- La procedencia de los efectos de una importación es un hecho histórico, no estado mutable (06 ENT-ImportJob, Procedencia de los efectos; P-09,
-- opción A, aprobada por el dueño el 28-dic-2026; BLK-F1-009 parte 9g-3b-2). Condición (2): la inmutabilidad se impone en la frontera SQL, también para
-- el rol de la aplicación, y no solo en el código:
--   * SourceImportJobId de org.Employee, org.Employment y org.EmployeeAssignment se escribe solo en el INSERT del alta importada: un UPDATE no lo cambia,
--     no lo anula, no lo restablece ni lo asigna a una fila previa (52010). Cambiar el Id de una fila cuenta como cambiarla;
--   * ImportJob.ProvenanceVersion (la cobertura, condición 6) se fija una sola vez, en el compare-and-set de la admisión (Validated → Committing), y
--     después no cambia ni vuelve a NULL (52011);
--   * un INSERT de un ImportJob con ProvenanceVersion no nula también da 52011: la cobertura nace solo en la admisión (revisión 8139477909 de #566);
--   * el DELETE no se mira: la purga de un ImportJob o la retención de un trabajador siguen sus propias reglas.
-- Despliegue (revisión 8139477909): estos triggers se instalan solo después de que todos los escritores (API y Worker) corran el modelo que declara
-- HasTrigger en las cuatro tablas (#566), porque EF sin esa declaración usa OUTPUT, que SQL Server rechaza en una tabla con triggers. La barrera se
-- comprueba con la versión desplegada, no con Imports:Enabled. Rollback: se corrige hacia adelante; si alguna vez hiciera falta el Down de
-- ImportProvenance (solo antes de cualquier marca o cobertura), primero se retiran estos triggers. Cada trigger exige además que su columna exista
-- (COL_LENGTH), así que un esquema sin la migración no los crea.
-- Cada caso de NULL se escribe explícito: con la lógica de tres valores, NOT (i = d OR ambos NULL) da UNKNOWN cuando solo uno es NULL y no detecta
-- que se anuló o que se asignó a una fila previa.
-- Idempotente; las tablas las crea la migración de OrganizationDbContext antes de db/security (06 §9.1), y sin ellas no se hace nada. EF declara los
-- triggers (HasTrigger) para guardar sin OUTPUT, que SQL Server rechaza en una tabla con triggers.
IF OBJECT_ID(N'org.Employee', N'U') IS NOT NULL AND COL_LENGTH(N'org.Employee', N'SourceImportJobId') IS NOT NULL
BEGIN
    EXEC (N'CREATE OR ALTER TRIGGER org.TR_Employee_SourceImportJobId ON org.Employee AFTER UPDATE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1
               FROM deleted AS d
               LEFT JOIN inserted AS i ON i.Id = d.Id
               WHERE i.Id IS NULL
                  OR (i.SourceImportJobId IS NULL AND d.SourceImportJobId IS NOT NULL)
                  OR (i.SourceImportJobId IS NOT NULL AND d.SourceImportJobId IS NULL)
                  OR i.SourceImportJobId <> d.SourceImportJobId)
        THROW 52010, N''La procedencia de una fila importada no cambia: SourceImportJobId se fija solo al crearla (06 ENT-ImportJob, Procedencia de los efectos).'', 1;
END;');
END;

IF OBJECT_ID(N'org.Employment', N'U') IS NOT NULL AND COL_LENGTH(N'org.Employment', N'SourceImportJobId') IS NOT NULL
BEGIN
    EXEC (N'CREATE OR ALTER TRIGGER org.TR_Employment_SourceImportJobId ON org.Employment AFTER UPDATE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1
               FROM deleted AS d
               LEFT JOIN inserted AS i ON i.Id = d.Id
               WHERE i.Id IS NULL
                  OR (i.SourceImportJobId IS NULL AND d.SourceImportJobId IS NOT NULL)
                  OR (i.SourceImportJobId IS NOT NULL AND d.SourceImportJobId IS NULL)
                  OR i.SourceImportJobId <> d.SourceImportJobId)
        THROW 52010, N''La procedencia de una fila importada no cambia: SourceImportJobId se fija solo al crearla (06 ENT-ImportJob, Procedencia de los efectos).'', 1;
END;');
END;

IF OBJECT_ID(N'org.EmployeeAssignment', N'U') IS NOT NULL AND COL_LENGTH(N'org.EmployeeAssignment', N'SourceImportJobId') IS NOT NULL
BEGIN
    EXEC (N'CREATE OR ALTER TRIGGER org.TR_EmployeeAssignment_SourceImportJobId ON org.EmployeeAssignment AFTER UPDATE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1
               FROM deleted AS d
               LEFT JOIN inserted AS i ON i.Id = d.Id
               WHERE i.Id IS NULL
                  OR (i.SourceImportJobId IS NULL AND d.SourceImportJobId IS NOT NULL)
                  OR (i.SourceImportJobId IS NOT NULL AND d.SourceImportJobId IS NULL)
                  OR i.SourceImportJobId <> d.SourceImportJobId)
        THROW 52010, N''La procedencia de una fila importada no cambia: SourceImportJobId se fija solo al crearla (06 ENT-ImportJob, Procedencia de los efectos).'', 1;
END;');
END;

IF OBJECT_ID(N'org.ImportJob', N'U') IS NOT NULL AND COL_LENGTH(N'org.ImportJob', N'ProvenanceVersion') IS NOT NULL
BEGIN
    EXEC (N'CREATE OR ALTER TRIGGER org.TR_ImportJob_ProvenanceVersion ON org.ImportJob AFTER INSERT, UPDATE AS
BEGIN
    SET NOCOUNT ON;
    -- Un INSERT (sin fila en deleted) con cobertura: la cobertura nace solo en la admisión.
    IF NOT EXISTS (SELECT 1 FROM deleted) AND EXISTS (SELECT 1 FROM inserted WHERE ProvenanceVersion IS NOT NULL)
        THROW 52011, N''La cobertura de procedencia de una importación se fija una sola vez, en su admisión (06 ENT-ImportJob, Procedencia de los efectos).'', 1;
    -- Una cobertura ya fijada que cambia o vuelve a NULL (o cuyo Id desaparece), o una cobertura nueva fuera de la admisión.
    IF EXISTS (SELECT 1
               FROM deleted AS d
               LEFT JOIN inserted AS i ON i.Id = d.Id
               WHERE (d.ProvenanceVersion IS NOT NULL AND (i.Id IS NULL OR i.ProvenanceVersion IS NULL OR i.ProvenanceVersion <> d.ProvenanceVersion))
                  OR (d.ProvenanceVersion IS NULL AND i.ProvenanceVersion IS NOT NULL
                      AND NOT (d.Status = N''Validated'' AND i.Status = N''Committing'')))
        THROW 52011, N''La cobertura de procedencia de una importación se fija una sola vez, en su admisión (06 ENT-ImportJob, Procedencia de los efectos).'', 1;
END;');
END;
