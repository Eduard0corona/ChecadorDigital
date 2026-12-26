-- La bitácora de purga de una medida de una corrida de retención (06 §8, escrituras de la tubería de datos personales, PA-021-19; ADR-IMP-015; BLK-F1-033
-- parte 33g-1c): una fila de compl.PurgeLogEntry por cada resultado que tocó o retuvo algo, solo para la operación que la llama. Corre dentro de la
-- transacción de la operación, la que guarda el candado de los legal holds del tenant (RetentionLocks): sin ese candado no escribe nada. La corrida es del
-- tenant y sigue abierta, la medida es una de las de una corrida y todavía no está en su resumen (idempotencia: una medida registrada no se repite), y cada
-- acción es una de las que esa medida ordena (PersonalDataOperations.Allowed): las retenidas se registran como HeldSkipped. La categoría, la corrida y la
-- fecha las pone el procedimiento, nunca las filas. compl.PurgeLogEntry y compl.RetentionRun tienen RLS (06 §4.2), que aplica también al usuario del
-- certificado; además el procedimiento coteja el contexto de tenant. El usuario del certificado tiene INSERT en la bitácora y SELECT de las columnas de la
-- corrida que lee; nada más.
-- Errores: 52000 sin contexto de tenant o con otro; 52001 un parámetro obligatorio nulo o sin filas; 52002 fuera de la operación (sin su candado, otra
-- corrida, cerrada, otra medida, otra categoría o una acción que la medida no ordena); 52003 la medida ya está registrada.
-- Las comparaciones de la categoría, la medida y la acción son binarias (COLLATE Latin1_General_100_BIN2, revisión de #519): «location» no es
-- «Location» y da 52002, nunca una fila con otra grafía ni un error de restricción.
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_RecordRunPurgeLog
    @TenantId uniqueidentifier,
    @RetentionRunId uniqueidentifier,
    @DataCategory varchar(32),
    @Measure varchar(16),
    @RecordedAtUtc datetime2(3),
    @Entries nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL OR @RetentionRunId IS NULL OR @DataCategory IS NULL OR @Measure IS NULL OR @RecordedAtUtc IS NULL OR @Entries IS NULL
        THROW 52001, N'retention.usp_RecordRunPurgeLog: el tenant, la corrida, la categoría, la medida, la fecha y las filas de la operación son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_RecordRunPurgeLog: la sesión no tiene el contexto de tenant de la operación.', 1;

    IF @@TRANCOUNT = 0
        OR APPLOCK_MODE(N'public', N'compl.LegalHold/' + LOWER(REPLACE(CONVERT(nchar(36), @TenantId), N'-', N'')), N'Transaction') <> N'Exclusive'
        THROW 52002, N'retention.usp_RecordRunPurgeLog: se llama dentro de la transacción de la operación, con el candado de los legal holds del tenant.', 1;

    IF @DataCategory COLLATE Latin1_General_100_BIN2 NOT IN ('TimeRecord', 'Requests', 'Location', 'Selfie', 'Network', 'RiskSignals', 'HealthDocuments', 'Audit', 'Account', 'Notifications')
        OR @Measure COLLATE Latin1_General_100_BIN2 NOT IN ('Block', 'Dissociate', 'Delete')
        THROW 52002, N'retention.usp_RecordRunPurgeLog: la categoría o la medida no son de una corrida de retención.', 1;

    DECLARE @status varchar(16), @summary nvarchar(max);
    SELECT @status = r.Status, @summary = r.SummaryJson
    FROM compl.RetentionRun AS r
    WHERE r.TenantId = @TenantId AND r.Id = @RetentionRunId;
    IF @status IS NULL OR @status <> 'Running'
        THROW 52002, N'retention.usp_RecordRunPurgeLog: la corrida no existe en esta organización o ya terminó.', 1;

    IF JSON_QUERY(@summary, N'$."' + @DataCategory + N'"."' + @Measure + N'"') IS NOT NULL
        OR JSON_VALUE(@summary, N'$."' + @DataCategory + N'"."' + @Measure + N'"') IS NOT NULL
        THROW 52003, N'retention.usp_RecordRunPurgeLog: la medida ya está registrada en el resumen de la corrida.', 1;

    IF ISJSON(@Entries) <> 1 OR LEFT(LTRIM(@Entries), 1) <> N'['
        THROW 52001, N'retention.usp_RecordRunPurgeLog: las filas son un arreglo JSON.', 1;

    DECLARE @rows TABLE (Store varchar(8), Action varchar(16), SubjectRef uniqueidentifier, ItemCount int, ItemsSha256 binary(32));
    INSERT INTO @rows (Store, Action, SubjectRef, ItemCount, ItemsSha256)
    SELECT e.store, e.action, e.subjectRef, e.itemCount, CONVERT(binary(32), e.itemsSha256, 2)
    FROM OPENJSON(@Entries) WITH (store varchar(8) '$.store', action varchar(16) '$.action', subjectRef uniqueidentifier '$.subjectRef',
        itemCount int '$.itemCount', itemsSha256 char(64) '$.itemsSha256') AS e;

    IF NOT EXISTS (SELECT 1 FROM @rows)
        THROW 52001, N'retention.usp_RecordRunPurgeLog: sin filas no hay nada que registrar.', 1;

    IF EXISTS (
        SELECT 1 FROM @rows AS e
        WHERE e.Action IS NULL
            OR e.Action COLLATE Latin1_General_100_BIN2 NOT IN ('HeldSkipped', CASE @Measure COLLATE Latin1_General_100_BIN2 WHEN 'Delete' THEN 'Deleted' WHEN 'Dissociate' THEN 'Dissociated' ELSE 'Blocked' END))
        THROW 52002, N'retention.usp_RecordRunPurgeLog: una fila registra una acción que la medida no ordena.', 1;

    INSERT INTO compl.PurgeLogEntry (TenantId, RetentionRunId, ArcoRequestId, DataCategory, Store, Action, SubjectRef, ItemCount, ItemsSha256, RecordedAtUtc)
    SELECT @TenantId, @RetentionRunId, NULL, @DataCategory, e.Store, e.Action, e.SubjectRef, e.ItemCount, e.ItemsSha256, @RecordedAtUtc
    FROM @rows AS e;
END;
