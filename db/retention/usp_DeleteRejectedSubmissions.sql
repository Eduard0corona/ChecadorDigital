-- El borrado por plazo de los envíos rechazados (06 ENT-RejectedSubmission y §8: R-IP, un año, DELETE; ADR-IMP-015; BLK-F1-033 parte 33g-1e). La tabla
-- es append-only con borrado de retención (06 §5.1, §5.2): su trigger solo deja pasar un DELETE de un miembro de jornada_retention_role con
-- Jornada.PurgeMode = 'Retention', que este procedimiento fija solo mientras borra y limpia aunque falle. Se llama dos veces en la transacción de la
-- operación, la que guarda el candado de los legal holds del tenant (RetentionLocks): sin @Ids devuelve los candidatos (el envío y el trabajador que dice
-- ser), para que el handler pregunte IsHeld() por cada trabajador (D28); con @Ids borra exactamente esos envíos, que deben seguir siendo candidatos.
-- Solo una corrida lo autoriza (la cancelación ARCO no aplica a una bitácora de seguridad: SUPUESTO de la parte 33g-1e): una corrida del tenant en Running
-- cuyo resumen todavía no registra Network/Delete, con su fecha de corte. Candidato es un envío del tenant recibido antes del corte y atribuido a un
-- trabajador (ClaimedEmployeeId); uno sin trabajador no se puede preguntar a IsHeld(), así que se conserva (SUPUESTO de la parte 33g-1e).
-- FALLA CERRADO (corrección de la revisión 1, resolución del dueño del 24-dic-2026 en el PR #522): toda llamada con una corrida válida da 52002, porque
-- la base no tiene todavía una política de retención verificable con que acotar el corte que da quien llama (BLK-F2-001), ni este procedimiento evalúa
-- los legal holds (parte 33g-1e2). El código posterior al THROW queda para esas partes y hoy no se alcanza.
-- Las tablas tienen RLS (06 §4.2), que aplica también al usuario del certificado; además el procedimiento filtra cada consulta por @TenantId. El usuario
-- del certificado tiene DELETE en time.RejectedSubmission y SELECT de las columnas que lee; nada más.
-- Errores: 52000 sin contexto de tenant o con otro; 52001 un parámetro obligatorio nulo o ids que no son un arreglo JSON de ids; 52002 fuera de la
-- operación (sin su candado, una corrida que no existe o terminó, cualquier corrida mientras falla cerrado, o un id que no es candidato); 52003 la
-- medida ya está registrada.
-- La comparación del estado de la corrida es binaria (COLLATE Latin1_General_100_BIN2).
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_DeleteRejectedSubmissions
    @TenantId uniqueidentifier,
    @RetentionRunId uniqueidentifier = NULL,
    @RecordedBefore datetime2(3) = NULL,
    @Ids nvarchar(max) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL OR @RetentionRunId IS NULL OR @RecordedBefore IS NULL
        THROW 52001, N'retention.usp_DeleteRejectedSubmissions: el tenant, la corrida y su fecha de corte son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_DeleteRejectedSubmissions: la sesión no tiene el contexto de tenant de la operación.', 1;

    IF @@TRANCOUNT = 0
        OR APPLOCK_MODE(N'public', N'compl.LegalHold/' + LOWER(REPLACE(CONVERT(nchar(36), @TenantId), N'-', N'')), N'Transaction') <> N'Exclusive'
        THROW 52002, N'retention.usp_DeleteRejectedSubmissions: se llama dentro de la transacción de la operación, con el candado de los legal holds del tenant.', 1;

    DECLARE @runStatus varchar(16), @summary nvarchar(max);
    SELECT @runStatus = r.Status, @summary = r.SummaryJson
    FROM compl.RetentionRun AS r
    WHERE r.TenantId = @TenantId AND r.Id = @RetentionRunId;
    IF @runStatus IS NULL OR @runStatus COLLATE Latin1_General_100_BIN2 <> 'Running'
        THROW 52002, N'retention.usp_DeleteRejectedSubmissions: la corrida no existe en esta organización o ya terminó.', 1;

    -- Falla cerrado: sin una política verificable en la base ni los legal holds evaluados aquí (BLK-F2-001, parte 33g-1e2).
    THROW 52002, N'retention.usp_DeleteRejectedSubmissions: el borrado por plazo está diferido hasta la política de retención vigente (BLK-F2-001) y la evaluación de los legal holds en el procedimiento (parte 33g-1e2).', 1;

    IF @Ids IS NOT NULL
        AND (JSON_QUERY(@summary, N'$."Network"."Delete"') IS NOT NULL OR JSON_VALUE(@summary, N'$."Network"."Delete"') IS NOT NULL)
        THROW 52003, N'retention.usp_DeleteRejectedSubmissions: la medida ya está registrada en el resumen de la corrida.', 1;

    DECLARE @candidates TABLE (Id uniqueidentifier NOT NULL PRIMARY KEY, EmployeeId uniqueidentifier NOT NULL);
    INSERT INTO @candidates (Id, EmployeeId)
    SELECT s.Id, s.ClaimedEmployeeId
    FROM [time].RejectedSubmission AS s
    WHERE s.TenantId = @TenantId AND s.ReceivedAtUtc < @RecordedBefore AND s.ClaimedEmployeeId IS NOT NULL;

    IF @Ids IS NULL
    BEGIN
        SELECT c.Id, c.EmployeeId FROM @candidates AS c ORDER BY c.EmployeeId, c.Id;
        RETURN;
    END;

    IF ISJSON(@Ids) <> 1 OR LEFT(LTRIM(@Ids), 1) <> N'['
        THROW 52001, N'retention.usp_DeleteRejectedSubmissions: los envíos a borrar son un arreglo JSON de ids.', 1;

    DECLARE @chosen TABLE (Id uniqueidentifier NULL);
    INSERT INTO @chosen (Id) SELECT DISTINCT TRY_CAST(j.value AS uniqueidentifier) FROM OPENJSON(@Ids) AS j;
    IF NOT EXISTS (SELECT 1 FROM @chosen) OR EXISTS (SELECT 1 FROM @chosen AS c WHERE c.Id IS NULL)
        THROW 52001, N'retention.usp_DeleteRejectedSubmissions: los envíos a borrar son un arreglo JSON de ids, al menos uno.', 1;

    IF EXISTS (SELECT 1 FROM @chosen AS c WHERE NOT EXISTS (SELECT 1 FROM @candidates AS d WHERE d.Id = c.Id))
        THROW 52002, N'retention.usp_DeleteRejectedSubmissions: un envío no es candidato de esta operación (otro tenant, posterior al corte o sin trabajador).', 1;

    DECLARE @count int = (SELECT COUNT(*) FROM @chosen);
    EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = N'Retention';
    BEGIN TRY
        DELETE s
        FROM [time].RejectedSubmission AS s
        JOIN @chosen AS c ON c.Id = s.Id
        WHERE s.TenantId = @TenantId;

        IF EXISTS (SELECT 1 FROM [time].RejectedSubmission AS s JOIN @chosen AS c ON c.Id = s.Id WHERE s.TenantId = @TenantId)
            THROW 52002, N'retention.usp_DeleteRejectedSubmissions: no se borró cada envío elegido.', 1;

        EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = NULL;
    END TRY
    BEGIN CATCH
        EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = NULL;
        THROW;
    END CATCH;

    SELECT @count AS Deleted;
END;
