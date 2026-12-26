-- La bitácora de purga de una medida de una solicitud ARCO (06 §8, escrituras de la tubería de datos personales, PA-021-19; ADR-IMP-015; BLK-F1-033 parte
-- 33g-1c): una fila de compl.PurgeLogEntry por cada resultado que tocó o retuvo algo, solo para la operación que la llama. Corre dentro de la transacción
-- de la operación, la que guarda el candado de los legal holds del tenant (RetentionLocks): sin ese candado no escribe nada. Comprueba lo que la tubería
-- comprobó antes de ejecutar (D56): la resolución es la autorizada de la solicitud (su SHA-256 y la solicitud que nombra), ordena esa medida para esa
-- categoría (una sola decisión), la medida suprime o bloquea (una entrega no deja bitácora de purga), todavía no se ejecutó de verdad (idempotencia) y la
-- solicitud está respondida; cada acción es una de las que esa medida ordena (PersonalDataOperations.Allowed): las retenidas se registran como HeldSkipped.
-- La solicitud, la categoría y la fecha las pone el procedimiento, nunca las filas. Las tablas tienen RLS (06 §4.2), que aplica también al usuario del
-- certificado; además el procedimiento coteja el contexto de tenant. El usuario del certificado tiene INSERT en la bitácora y SELECT de las columnas que
-- lee; nada más.
-- Errores: 52000 sin contexto de tenant o con otro; 52001 un parámetro obligatorio nulo o sin filas; 52002 fuera de la operación (sin su candado, otra
-- solicitud, una resolución que no es la autorizada, una medida que no ordena o que no purga, una solicitud no respondida o una acción que la medida no
-- ordena); 52003 la medida ya se ejecutó.
-- Las comparaciones de la categoría, la medida y la acción son binarias (COLLATE Latin1_General_100_BIN2, revisión de #519): «location» no es
-- «Location» y da 52002, nunca una fila con otra grafía ni un error de restricción.
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_RecordArcoPurgeLog
    @TenantId uniqueidentifier,
    @ArcoRequestId uniqueidentifier,
    @ResolutionSha256 binary(32),
    @Measure varchar(32),
    @DataCategory varchar(32),
    @RecordedAtUtc datetime2(3),
    @Entries nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL OR @ArcoRequestId IS NULL OR @ResolutionSha256 IS NULL OR @Measure IS NULL OR @DataCategory IS NULL OR @RecordedAtUtc IS NULL
        OR @Entries IS NULL
        THROW 52001, N'retention.usp_RecordArcoPurgeLog: el tenant, la solicitud, la resolución, la medida, la categoría, la fecha y las filas son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_RecordArcoPurgeLog: la sesión no tiene el contexto de tenant de la operación.', 1;

    IF @@TRANCOUNT = 0
        OR APPLOCK_MODE(N'public', N'compl.LegalHold/' + LOWER(REPLACE(CONVERT(nchar(36), @TenantId), N'-', N'')), N'Transaction') <> N'Exclusive'
        THROW 52002, N'retention.usp_RecordArcoPurgeLog: se llama dentro de la transacción de la operación, con el candado de los legal holds del tenant.', 1;

    DECLARE @status varchar(16), @authorized binary(32), @canonical nvarchar(max);
    SELECT @status = a.Status FROM compl.ArcoRequest AS a WHERE a.TenantId = @TenantId AND a.Id = @ArcoRequestId;
    SELECT @authorized = s.ResolutionSha256, @canonical = s.CanonicalJson
    FROM compl.ArcoResolution AS s
    WHERE s.TenantId = @TenantId AND s.ArcoRequestId = @ArcoRequestId;
    IF @status IS NULL OR @authorized IS NULL OR @authorized <> @ResolutionSha256 OR ISJSON(@canonical) <> 1
        OR TRY_CAST(JSON_VALUE(@canonical, N'$.requestId') AS uniqueidentifier) IS NULL
        OR TRY_CAST(JSON_VALUE(@canonical, N'$.requestId') AS uniqueidentifier) <> @ArcoRequestId
        THROW 52002, N'retention.usp_RecordArcoPurgeLog: la resolución no es la resolución autorizada de esta solicitud.', 1;

    DECLARE @decisions int, @resolved varchar(32);
    SELECT @decisions = COUNT(*), @resolved = MAX(d.measure)
    FROM OPENJSON(@canonical, N'$.decisions') WITH (category varchar(32) '$.category', measure varchar(32) '$.measure') AS d
    WHERE d.category COLLATE Latin1_General_100_BIN2 = @DataCategory;
    IF @decisions <> 1 OR @resolved IS NULL OR @resolved COLLATE Latin1_General_100_BIN2 <> @Measure OR @Measure COLLATE Latin1_General_100_BIN2 NOT IN ('Suppress', 'Block')
        THROW 52002, N'retention.usp_RecordArcoPurgeLog: la resolución autorizada no ordena esa medida de supresión o bloqueo para esa categoría.', 1;

    IF EXISTS (
        SELECT 1 FROM compl.ArcoCommandRun AS c
        WHERE c.TenantId = @TenantId AND c.ArcoRequestId = @ArcoRequestId AND c.Measure = @Measure AND c.DataCategory = @DataCategory AND c.IsDryRun = 0)
        THROW 52003, N'retention.usp_RecordArcoPurgeLog: la medida ya se ejecutó para esa categoría.', 1;

    IF @status <> 'Answered'
        THROW 52002, N'retention.usp_RecordArcoPurgeLog: la solicitud no está respondida: solo se ejecuta su resolución autorizada.', 1;

    IF ISJSON(@Entries) <> 1 OR LEFT(LTRIM(@Entries), 1) <> N'['
        THROW 52001, N'retention.usp_RecordArcoPurgeLog: las filas son un arreglo JSON.', 1;

    DECLARE @rows TABLE (Store varchar(8), Action varchar(16), SubjectRef uniqueidentifier, ItemCount int, ItemsSha256 binary(32));
    INSERT INTO @rows (Store, Action, SubjectRef, ItemCount, ItemsSha256)
    SELECT e.store, e.action, e.subjectRef, e.itemCount, CONVERT(binary(32), e.itemsSha256, 2)
    FROM OPENJSON(@Entries) WITH (store varchar(8) '$.store', action varchar(16) '$.action', subjectRef uniqueidentifier '$.subjectRef',
        itemCount int '$.itemCount', itemsSha256 char(64) '$.itemsSha256') AS e;

    IF NOT EXISTS (SELECT 1 FROM @rows)
        THROW 52001, N'retention.usp_RecordArcoPurgeLog: sin filas no hay nada que registrar.', 1;

    IF EXISTS (
        SELECT 1 FROM @rows AS e
        WHERE e.Action IS NULL
            OR e.Action COLLATE Latin1_General_100_BIN2 NOT IN ('HeldSkipped', CASE @Measure COLLATE Latin1_General_100_BIN2 WHEN 'Block' THEN 'Blocked' ELSE 'Deleted' END, CASE @Measure COLLATE Latin1_General_100_BIN2 WHEN 'Block' THEN 'Blocked' ELSE 'Dissociated' END))
        THROW 52002, N'retention.usp_RecordArcoPurgeLog: una fila registra una acción que la medida no ordena.', 1;

    INSERT INTO compl.PurgeLogEntry (TenantId, RetentionRunId, ArcoRequestId, DataCategory, Store, Action, SubjectRef, ItemCount, ItemsSha256, RecordedAtUtc)
    SELECT @TenantId, NULL, @ArcoRequestId, @DataCategory, e.Store, e.Action, e.SubjectRef, e.ItemCount, e.ItemsSha256, @RecordedAtUtc
    FROM @rows AS e;
END;
