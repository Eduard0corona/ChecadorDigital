-- El registro de la ejecución de una medida de una solicitud ARCO (06 §8, escrituras de la tubería de datos personales, PA-021-19; ADR-IMP-015;
-- BLK-F1-033 parte 33g-1c): una fila de compl.ArcoCommandRun, real o de un simulacro, solo para la operación que la llama. Corre dentro de la transacción
-- de la operación, la que guarda el candado de los legal holds del tenant (RetentionLocks): sin ese candado no escribe nada. Comprueba lo que la tubería
-- comprobó antes de ejecutar (D56): la resolución es la autorizada de la solicitud (su SHA-256 y la solicitud que nombra), la resolución ordena esa medida
-- para esa categoría (una sola decisión), una ejecución real de la medida no se repite (idempotencia), la solicitud está respondida y una entrega real no se
-- registra aquí (el acceso se entrega solo con su paquete). compl.ArcoRequest, compl.ArcoResolution y compl.ArcoCommandRun tienen RLS (06 §4.2), que aplica
-- también al usuario del certificado; además el procedimiento coteja el contexto de tenant. El usuario del certificado tiene INSERT en compl.ArcoCommandRun y
-- SELECT de las columnas que lee; nada más.
-- Errores: 52000 sin contexto de tenant o con otro; 52001 un parámetro obligatorio nulo; 52002 fuera de la operación (sin su candado, otra solicitud, una
-- resolución que no es la autorizada, una medida que no ordena, una solicitud no respondida o una entrega real); 52003 la medida ya se ejecutó.
-- Las comparaciones de la categoría, la medida y la acción son binarias (COLLATE Latin1_General_100_BIN2, revisión de #519): «location» no es
-- «Location» y da 52002, nunca una fila con otra grafía ni un error de restricción.
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_RecordArcoCommandRun
    @TenantId uniqueidentifier,
    @Id uniqueidentifier,
    @ArcoRequestId uniqueidentifier,
    @ResolutionSha256 binary(32),
    @Measure varchar(32),
    @DataCategory varchar(32),
    @IsDryRun bit,
    @OperatorUserId uniqueidentifier,
    @StartedAtUtc datetime2(3),
    @CompletedAtUtc datetime2(3),
    @ItemCount int,
    @HeldCount int,
    @OutputSha256 binary(32)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL OR @Id IS NULL OR @ArcoRequestId IS NULL OR @ResolutionSha256 IS NULL OR @Measure IS NULL OR @DataCategory IS NULL
        OR @IsDryRun IS NULL OR @OperatorUserId IS NULL OR @StartedAtUtc IS NULL OR @CompletedAtUtc IS NULL OR @ItemCount IS NULL OR @HeldCount IS NULL
        OR @OutputSha256 IS NULL
        THROW 52001, N'retention.usp_RecordArcoCommandRun: todos los datos de la ejecución son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_RecordArcoCommandRun: la sesión no tiene el contexto de tenant de la operación.', 1;

    IF @@TRANCOUNT = 0
        OR APPLOCK_MODE(N'public', N'compl.LegalHold/' + LOWER(REPLACE(CONVERT(nchar(36), @TenantId), N'-', N'')), N'Transaction') <> N'Exclusive'
        THROW 52002, N'retention.usp_RecordArcoCommandRun: se llama dentro de la transacción de la operación, con el candado de los legal holds del tenant.', 1;

    DECLARE @status varchar(16), @authorized binary(32), @canonical nvarchar(max);
    SELECT @status = a.Status FROM compl.ArcoRequest AS a WHERE a.TenantId = @TenantId AND a.Id = @ArcoRequestId;
    SELECT @authorized = s.ResolutionSha256, @canonical = s.CanonicalJson
    FROM compl.ArcoResolution AS s
    WHERE s.TenantId = @TenantId AND s.ArcoRequestId = @ArcoRequestId;
    IF @status IS NULL OR @authorized IS NULL OR @authorized <> @ResolutionSha256 OR ISJSON(@canonical) <> 1
        OR TRY_CAST(JSON_VALUE(@canonical, N'$.requestId') AS uniqueidentifier) IS NULL
        OR TRY_CAST(JSON_VALUE(@canonical, N'$.requestId') AS uniqueidentifier) <> @ArcoRequestId
        THROW 52002, N'retention.usp_RecordArcoCommandRun: la resolución no es la resolución autorizada de esta solicitud.', 1;

    DECLARE @decisions int, @resolved varchar(32);
    SELECT @decisions = COUNT(*), @resolved = MAX(d.measure)
    FROM OPENJSON(@canonical, N'$.decisions') WITH (category varchar(32) '$.category', measure varchar(32) '$.measure') AS d
    WHERE d.category COLLATE Latin1_General_100_BIN2 = @DataCategory;
    IF @decisions <> 1 OR @resolved IS NULL OR @resolved COLLATE Latin1_General_100_BIN2 <> @Measure
        THROW 52002, N'retention.usp_RecordArcoCommandRun: la resolución autorizada no ordena esa medida para esa categoría.', 1;

    IF @IsDryRun = 0 AND EXISTS (
        SELECT 1 FROM compl.ArcoCommandRun AS c
        WHERE c.TenantId = @TenantId AND c.ArcoRequestId = @ArcoRequestId AND c.Measure = @Measure AND c.DataCategory = @DataCategory AND c.IsDryRun = 0)
        THROW 52003, N'retention.usp_RecordArcoCommandRun: la medida ya se ejecutó para esa categoría.', 1;

    IF @status <> 'Answered'
        THROW 52002, N'retention.usp_RecordArcoCommandRun: la solicitud no está respondida: solo se ejecuta su resolución autorizada.', 1;

    IF @IsDryRun = 0 AND @Measure COLLATE Latin1_General_100_BIN2 = 'Deliver'
        THROW 52002, N'retention.usp_RecordArcoCommandRun: una entrega real se registra solo con su paquete.', 1;

    INSERT INTO compl.ArcoCommandRun (Id, TenantId, ArcoRequestId, ResolutionSha256, Measure, DataCategory, IsDryRun, OperatorUserId, StartedAtUtc,
        CompletedAtUtc, ItemCount, HeldCount, OutputSha256)
    VALUES (@Id, @TenantId, @ArcoRequestId, @ResolutionSha256, @Measure, @DataCategory, @IsDryRun, @OperatorUserId, @StartedAtUtc, @CompletedAtUtc,
        @ItemCount, @HeldCount, @OutputSha256);
END;
