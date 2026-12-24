-- El registro de una medida en el resumen de una corrida de retención (06 §8, escrituras de la tubería de datos personales, PA-021-19; ADR-IMP-015;
-- BLK-F1-033 parte 33g-1c): agrega a SummaryJson la entrada de la categoría y la medida, y nada más. Las demás entradas se conservan como estaban: el
-- procedimiento compone el resumen nuevo, nunca lo recibe entero. Corre dentro de la transacción de la operación, la que guarda el candado de los legal
-- holds del tenant (RetentionLocks): sin ese candado no escribe nada. La corrida es del tenant y sigue abierta, la categoría y la medida son de una corrida,
-- la entrada de la categoría es un objeto si ya existe y la de la medida todavía no existe (idempotencia: una medida registrada no se repite). La fila se
-- lee con UPDLOCK, así que dos llamadas no componen el resumen sobre la misma lectura. compl.RetentionRun tiene RLS (06 §4.2), que aplica también al
-- usuario del certificado; además el procedimiento coteja el contexto de tenant. El usuario del certificado tiene UPDATE de SummaryJson y SELECT de las
-- columnas que lee; nada más.
-- Errores: 52000 sin contexto de tenant o con otro; 52001 un parámetro obligatorio nulo o una entrada que no es un objeto JSON; 52002 fuera de la
-- operación (sin su candado, otra corrida, cerrada, otra categoría u otra medida, o un resumen que no se puede componer); 52003 la medida ya está registrada.
-- Las comparaciones de la categoría, la medida y la acción son binarias (COLLATE Latin1_General_100_BIN2, revisión de #519): «location» no es
-- «Location» y da 52002, nunca una fila con otra grafía ni un error de restricción.
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_RecordRunSummary
    @TenantId uniqueidentifier,
    @RetentionRunId uniqueidentifier,
    @DataCategory varchar(32),
    @Measure varchar(16),
    @Entry nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL OR @RetentionRunId IS NULL OR @DataCategory IS NULL OR @Measure IS NULL OR @Entry IS NULL
        THROW 52001, N'retention.usp_RecordRunSummary: el tenant, la corrida, la categoría, la medida y la entrada de la operación son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_RecordRunSummary: la sesión no tiene el contexto de tenant de la operación.', 1;

    IF @@TRANCOUNT = 0
        OR APPLOCK_MODE(N'public', N'compl.LegalHold/' + LOWER(REPLACE(CONVERT(nchar(36), @TenantId), N'-', N'')), N'Transaction') <> N'Exclusive'
        THROW 52002, N'retention.usp_RecordRunSummary: se llama dentro de la transacción de la operación, con el candado de los legal holds del tenant.', 1;

    IF @DataCategory COLLATE Latin1_General_100_BIN2 NOT IN ('TimeRecord', 'Requests', 'Location', 'Selfie', 'Network', 'RiskSignals', 'HealthDocuments', 'Audit', 'Account', 'Notifications')
        OR @Measure COLLATE Latin1_General_100_BIN2 NOT IN ('Block', 'Dissociate', 'Delete')
        THROW 52002, N'retention.usp_RecordRunSummary: la categoría o la medida no son de una corrida de retención.', 1;

    IF ISJSON(@Entry) <> 1 OR LEFT(LTRIM(@Entry), 1) <> N'{'
        THROW 52001, N'retention.usp_RecordRunSummary: la entrada es un objeto JSON.', 1;

    DECLARE @status varchar(16), @summary nvarchar(max);
    SELECT @status = r.Status, @summary = r.SummaryJson
    FROM compl.RetentionRun AS r WITH (UPDLOCK, ROWLOCK)
    WHERE r.TenantId = @TenantId AND r.Id = @RetentionRunId;
    IF @status IS NULL OR @status <> 'Running'
        THROW 52002, N'retention.usp_RecordRunSummary: la corrida no existe en esta organización o ya terminó.', 1;

    DECLARE @categoryPath nvarchar(80) = N'$."' + @DataCategory + N'"';
    DECLARE @measurePath nvarchar(100) = @categoryPath + N'."' + @Measure + N'"';
    IF ISJSON(@summary) <> 1 OR LEFT(LTRIM(@summary), 1) <> N'{' OR JSON_VALUE(@summary, @categoryPath) IS NOT NULL
        THROW 52002, N'retention.usp_RecordRunSummary: el resumen de la corrida no se puede componer: no se toca hasta revisarlo.', 1;

    IF JSON_QUERY(@summary, @measurePath) IS NOT NULL OR JSON_VALUE(@summary, @measurePath) IS NOT NULL
        THROW 52003, N'retention.usp_RecordRunSummary: la medida ya está registrada en el resumen de la corrida.', 1;

    IF JSON_QUERY(@summary, @categoryPath) IS NULL
        SET @summary = JSON_MODIFY(@summary, @categoryPath, JSON_QUERY(N'{}'));

    SET @summary = JSON_MODIFY(@summary, @measurePath, JSON_QUERY(@Entry));

    UPDATE compl.RetentionRun
    SET SummaryJson = @summary
    WHERE TenantId = @TenantId AND Id = @RetentionRunId;
END;
