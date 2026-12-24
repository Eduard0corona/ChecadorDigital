-- La supresión de la dirección y el user-agent de los marcajes web (06 ENT-PunchNetwork y §8: DELETE de la fila al año de R-IP, o por la cancelación
-- ARCO del titular, 08 §4.10 «procede salvo disputa o legal hold»; ADR-IMP-015; BLK-F1-033 parte 33g-1e). Se llama dos veces en la transacción de la
-- operación, la que guarda el candado de los legal holds del tenant (RetentionLocks): sin @PunchIds devuelve los candidatos (el marcaje y su trabajador),
-- para que el handler pregunte IsHeld() por cada trabajador (D28); con @PunchIds borra exactamente esas filas, que deben seguir siendo candidatas. Nunca
-- toca time.Punch: su IpCommitment se queda (append-only) y, sin la sal, ya no se puede cotejar con ninguna dirección.
-- La operación la autoriza el procedimiento, no quien llama (06 §8, condición 1; TST-119 (e)): una corrida del tenant en Running cuyo resumen todavía no
-- registra Network/Delete, con su fecha de corte; o una solicitud ARCO del tenant, respondida, con su resolución autorizada que ordena una sola vez
-- Suppress para Network y que todavía no se ejecutó de verdad. El titular de la solicitud lo lee el procedimiento, nunca quien llama.
-- FALLA CERRADO (corrección de la revisión 1, resolución del dueño del 24-dic-2026 en el PR #522): una corrida da 52002 en las dos llamadas, porque la
-- base no tiene todavía una política de retención verificable con que acotar el corte que da quien llama (compl.RetentionPolicy llega con BLK-F2-001);
-- y el borrado de una solicitud (con @PunchIds) da 52002, porque la cobertura de los legal holds todavía no se evalúa aquí dentro (parte 33g-1e2). La
-- lista de una solicitud sigue (el simulacro la cuenta). El código posterior a esos THROW queda para esas partes y hoy no se alcanza con un borrado.
-- Candidata es una fila del tenant cuyo marcaje tiene su proyección, no está en disputa, no está en revisión y no tiene una corrección abierta: el
-- estado vigente debe ser Valid o Invalidated (comparación binaria), así que un estado desconocido también la conserva (SUPUESTO de la parte 33g-1e: la
-- red sigue la regla de la ubicación, la más conservadora).
-- Fija Jornada.PurgeMode = 'Retention' solo mientras borra (06 §8) y lo limpia aunque falle. Las tablas tienen RLS (06 §4.2), que aplica también al
-- usuario del certificado; además el procedimiento filtra cada consulta por @TenantId. El usuario del certificado tiene DELETE en time.PunchNetwork y
-- SELECT de las columnas que lee; nada más.
-- Errores: 52000 sin contexto de tenant o con otro; 52001 un parámetro obligatorio nulo, una combinación que no es una corrida ni una solicitud, o ids que
-- no son un arreglo JSON de ids; 52002 fuera de la operación (sin su candado, cualquier corrida mientras falla cerrado, un borrado de una solicitud
-- mientras falla cerrado, una corrida que no existe o terminó, una solicitud que no existe, no
-- respondida, sin resolución autorizada, que no ordena Suppress para Network, o un id que no es candidato); 52003 la medida ya está registrada.
-- Las comparaciones de la categoría, la medida y el estado son binarias (COLLATE Latin1_General_100_BIN2): «network» no es «Network».
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_SuppressPunchNetworks
    @TenantId uniqueidentifier,
    @RetentionRunId uniqueidentifier = NULL,
    @RecordedBefore datetime2(3) = NULL,
    @ArcoRequestId uniqueidentifier = NULL,
    @PunchIds nvarchar(max) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL
        OR (@RetentionRunId IS NULL AND @ArcoRequestId IS NULL)
        OR (@RetentionRunId IS NOT NULL AND (@ArcoRequestId IS NOT NULL OR @RecordedBefore IS NULL))
        OR (@ArcoRequestId IS NOT NULL AND @RecordedBefore IS NOT NULL)
        THROW 52001, N'retention.usp_SuppressPunchNetworks: el tenant y una corrida con su fecha de corte, o una solicitud ARCO, son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_SuppressPunchNetworks: la sesión no tiene el contexto de tenant de la operación.', 1;

    IF @@TRANCOUNT = 0
        OR APPLOCK_MODE(N'public', N'compl.LegalHold/' + LOWER(REPLACE(CONVERT(nchar(36), @TenantId), N'-', N'')), N'Transaction') <> N'Exclusive'
        THROW 52002, N'retention.usp_SuppressPunchNetworks: se llama dentro de la transacción de la operación, con el candado de los legal holds del tenant.', 1;

    DECLARE @subject uniqueidentifier;
    IF @RetentionRunId IS NOT NULL
    BEGIN
        DECLARE @runStatus varchar(16), @summary nvarchar(max);
        SELECT @runStatus = r.Status, @summary = r.SummaryJson
        FROM compl.RetentionRun AS r
        WHERE r.TenantId = @TenantId AND r.Id = @RetentionRunId;
        IF @runStatus IS NULL OR @runStatus COLLATE Latin1_General_100_BIN2 <> 'Running'
            THROW 52002, N'retention.usp_SuppressPunchNetworks: la corrida no existe en esta organización o ya terminó.', 1;

        -- Falla cerrado: sin una política verificable en la base, ninguna corrida acota su corte (BLK-F2-001).
        THROW 52002, N'retention.usp_SuppressPunchNetworks: la supresión por plazo está diferida hasta que la base tenga la política de retención vigente (BLK-F2-001).', 1;

        IF @PunchIds IS NOT NULL
            AND (JSON_QUERY(@summary, N'$."Network"."Delete"') IS NOT NULL OR JSON_VALUE(@summary, N'$."Network"."Delete"') IS NOT NULL)
            THROW 52003, N'retention.usp_SuppressPunchNetworks: la medida ya está registrada en el resumen de la corrida.', 1;
    END
    ELSE
    BEGIN
        DECLARE @requestStatus varchar(16), @canonical nvarchar(max);
        SELECT @requestStatus = a.Status, @subject = a.SubjectEmployeeId
        FROM compl.ArcoRequest AS a
        WHERE a.TenantId = @TenantId AND a.Id = @ArcoRequestId;
        SELECT @canonical = s.CanonicalJson
        FROM compl.ArcoResolution AS s
        WHERE s.TenantId = @TenantId AND s.ArcoRequestId = @ArcoRequestId;
        IF @requestStatus IS NULL OR @canonical IS NULL OR ISJSON(@canonical) <> 1
            OR TRY_CAST(JSON_VALUE(@canonical, N'$.requestId') AS uniqueidentifier) IS NULL
            OR TRY_CAST(JSON_VALUE(@canonical, N'$.requestId') AS uniqueidentifier) <> @ArcoRequestId
            THROW 52002, N'retention.usp_SuppressPunchNetworks: la solicitud no existe en esta organización o no tiene su resolución autorizada.', 1;

        DECLARE @decisions int, @resolved varchar(32);
        SELECT @decisions = COUNT(*), @resolved = MAX(d.measure)
        FROM OPENJSON(@canonical, N'$.decisions') WITH (category varchar(32) '$.category', measure varchar(32) '$.measure') AS d
        WHERE d.category COLLATE Latin1_General_100_BIN2 = 'Network';
        IF @decisions <> 1 OR @resolved IS NULL OR @resolved COLLATE Latin1_General_100_BIN2 <> 'Suppress'
            THROW 52002, N'retention.usp_SuppressPunchNetworks: la resolución autorizada no ordena una sola vez la supresión de Network.', 1;

        IF @PunchIds IS NOT NULL AND EXISTS (
            SELECT 1 FROM compl.ArcoCommandRun AS c
            WHERE c.TenantId = @TenantId AND c.ArcoRequestId = @ArcoRequestId AND c.Measure = 'Suppress' AND c.DataCategory = 'Network' AND c.IsDryRun = 0)
            THROW 52003, N'retention.usp_SuppressPunchNetworks: la supresión de Network ya se ejecutó para esa solicitud.', 1;

        IF @requestStatus COLLATE Latin1_General_100_BIN2 <> 'Answered' OR @subject IS NULL
            THROW 52002, N'retention.usp_SuppressPunchNetworks: la solicitud no está respondida o no identifica a un trabajador.', 1;

        -- Falla cerrado: el borrado espera a que la cobertura de los legal holds se evalúe en este procedimiento (parte 33g-1e2).
        IF @PunchIds IS NOT NULL
            THROW 52002, N'retention.usp_SuppressPunchNetworks: el borrado está diferido hasta que el procedimiento evalúe los legal holds (parte 33g-1e2).', 1;
    END;

    DECLARE @candidates TABLE (PunchId uniqueidentifier NOT NULL PRIMARY KEY, EmployeeId uniqueidentifier NOT NULL);
    INSERT INTO @candidates (PunchId, EmployeeId)
    SELECT l.PunchId, v.EmployeeId
    FROM [time].PunchNetwork AS l
    JOIN [time].PunchView AS v ON v.TenantId = l.TenantId AND v.PunchId = l.PunchId
    WHERE l.TenantId = @TenantId
        AND ((@RetentionRunId IS NOT NULL AND l.CapturedAtUtc < @RecordedBefore) OR (@RetentionRunId IS NULL AND v.EmployeeId = @subject))
        AND v.IsDisputed = 0
        AND v.OpenCorrectionId IS NULL
        AND v.CurrentStatus COLLATE Latin1_General_100_BIN2 IN ('Valid', 'Invalidated');

    IF @PunchIds IS NULL
    BEGIN
        SELECT c.PunchId, c.EmployeeId FROM @candidates AS c ORDER BY c.EmployeeId, c.PunchId;
        RETURN;
    END;

    IF ISJSON(@PunchIds) <> 1 OR LEFT(LTRIM(@PunchIds), 1) <> N'['
        THROW 52001, N'retention.usp_SuppressPunchNetworks: los marcajes a suprimir son un arreglo JSON de ids.', 1;

    DECLARE @chosen TABLE (PunchId uniqueidentifier NULL);
    INSERT INTO @chosen (PunchId) SELECT DISTINCT TRY_CAST(j.value AS uniqueidentifier) FROM OPENJSON(@PunchIds) AS j;
    IF NOT EXISTS (SELECT 1 FROM @chosen) OR EXISTS (SELECT 1 FROM @chosen AS c WHERE c.PunchId IS NULL)
        THROW 52001, N'retention.usp_SuppressPunchNetworks: los marcajes a suprimir son un arreglo JSON de ids, al menos uno.', 1;

    IF EXISTS (SELECT 1 FROM @chosen AS c WHERE NOT EXISTS (SELECT 1 FROM @candidates AS d WHERE d.PunchId = c.PunchId))
        THROW 52002, N'retention.usp_SuppressPunchNetworks: un marcaje no es candidato de esta operación (otro tenant, otro titular, en disputa, en revisión o con una corrección abierta).', 1;

    DECLARE @count int = (SELECT COUNT(*) FROM @chosen);
    EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = N'Retention';
    BEGIN TRY
        DELETE l
        FROM [time].PunchNetwork AS l
        JOIN @chosen AS c ON c.PunchId = l.PunchId
        WHERE l.TenantId = @TenantId;

        IF EXISTS (SELECT 1 FROM [time].PunchNetwork AS l JOIN @chosen AS c ON c.PunchId = l.PunchId WHERE l.TenantId = @TenantId)
            THROW 52002, N'retention.usp_SuppressPunchNetworks: no se suprimió cada marcaje elegido.', 1;

        EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = NULL;
    END TRY
    BEGIN CATCH
        EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = NULL;
        THROW;
    END CATCH;

    SELECT @count AS Deleted;
END;
