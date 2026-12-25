-- La supresión de la dirección, su sal y el user-agent de las entradas de la bitácora de auditoría (06 ENT-AuditEntryNetwork y §8: DELETE de la fila
-- al año de R-IP, o por la cancelación ARCO del titular, 08 §4.10 «procede salvo disputa o legal hold»; ADR-IMP-015; BLK-F1-033 parte 33g-1f-1). Se
-- llama dos veces en la transacción de la operación, la que guarda el candado de los legal holds del tenant (RetentionLocks): sin @AuditEntryIds
-- devuelve los candidatos (la entrada y su trabajador), para que el handler pregunte IsHeld() (D28); con @AuditEntryIds borra exactamente esas filas,
-- que deben seguir siendo candidatas. Nunca toca compl.AuditEntry ni integ.AuditChainHead (append-only y encadenadas con jornada-audit/v1): la entrada
-- conserva su IpCommitment, que es lo que cubre su hash; sin la sal, el compromiso ya no se puede cotejar con ninguna dirección (ADR-004), y la cadena,
-- el anclaje y jornada-verify no cambian.
-- La operación la autoriza el procedimiento, no quien llama (06 §8, condición 1; TST-119 (e)): una corrida del tenant en Running cuyo resumen todavía no
-- registra Network/Delete, con su fecha de corte; o una solicitud ARCO del tenant, respondida, con su resolución autorizada que ordena una sola vez
-- Suppress para Network y que todavía no se ejecutó de verdad. El titular de la solicitud lo lee el procedimiento, nunca quien llama.
-- FALLA CERRADO PARA LA CORRIDA (resolución del dueño del 24-dic-2026 en el PR #522, pregunta 112): una corrida da 52002 en las dos llamadas, porque la
-- base no tiene todavía una política de retención verificable con que acotar el corte que da quien llama (compl.RetentionPolicy llega con BLK-F2-001).
-- El código de la corrida posterior a ese THROW queda para esa parte y hoy no se alcanza.
-- CANDIDATA es la red de una entrada del tenant donde actuó el usuario que identity.TenantMembership vincula al trabajador titular en el tenant,
-- cualquiera que sea su estado: la misma regla con que el acceso entrega esta red (parte 33i-1e-2a, §24 de la nota). La red de una entrada donde actuó
-- otra persona es de esa persona, aunque la entrada sea sobre el titular, y nunca es candidata. Una entrada no tiene disputa ni revisión: solo la
-- detienen los legal holds (SUPUESTO de la parte 33g-1f-1).
-- LOS LEGAL HOLDS SE EVALÚAN AQUÍ DENTRO (D28; resolución del dueño, pregunta 111; regla de la parte 33g-1e2): antes de borrar, en la misma transacción
-- y con el mismo candado, el procedimiento calcula qué trabajadores de los candidatos están retenidos para Network, con la regla de LegalHolds.Covers del
-- dominio con dataDays: null (la que usan los handlers): un hold está en vigor si no está levantado (Status <> 'Released'; un estado desconocido cuenta
-- como en vigor), cubre Network si la nombra, si no nombra ninguna categoría o si nombra una desconocida, y su periodo no está vacío; y su alcance
-- alcanza al trabajador: Employee, si es él; WorkSite, si no tiene ninguna adscripción no vacía o tuvo una en ese centro que cruza el periodo (ValidTo
-- exclusivo); Employer, igual con sus relaciones laborales (TerminationDate inclusivo); Tenant, o un tipo de alcance desconocido, siempre. Un trabajador
-- que no es de org.Employee del tenant está retenido aunque no haya holds (IsHeld() no lo puede ubicar). Si un id elegido es de un trabajador retenido,
-- 52002 y no se borra nada: la lista de quien llama no se cree. Las pruebas de paridad (RetentionHoldParityTests) comparan esta evaluación con la de C#
-- caso por caso. Se lee en READ COMMITTED aunque quien llama abra su transacción en SNAPSHOT: un hold confirmado antes del borrado siempre se ve.
-- Fija Jornada.PurgeMode = 'Retention' solo mientras borra (06 §8) y lo limpia aunque falle. Las tablas de compl, org y time tienen RLS (06 §4.2), que
-- aplica también al usuario del certificado; identity.TenantMembership no la tiene, y el procedimiento filtra cada consulta por @TenantId. El usuario del
-- certificado tiene DELETE en compl.AuditEntryNetwork y SELECT de las columnas que lee; nada más.
-- Errores: 52000 sin contexto de tenant o con otro; 52001 un parámetro obligatorio nulo, una combinación que no es una corrida ni una solicitud, o ids que
-- no son un arreglo JSON de ids enteros; 52002 fuera de la operación (sin su candado, cualquier corrida mientras falla cerrado, una corrida que no existe o
-- terminó, una solicitud que no existe, no respondida, sin resolución autorizada, que no ordena Suppress para Network, un id que no es candidato, o un id
-- de un trabajador retenido por un legal hold); 52003 la medida ya está registrada.
-- Las comparaciones de la categoría, la medida y el estado son binarias (COLLATE Latin1_General_100_BIN2): «network» no es «Network».
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_SuppressAuditEntryNetworks
    @TenantId uniqueidentifier,
    @RetentionRunId uniqueidentifier = NULL,
    @RecordedBefore datetime2(3) = NULL,
    @ArcoRequestId uniqueidentifier = NULL,
    @AuditEntryIds nvarchar(max) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Cada lectura ve lo confirmado al empezar la instrucción, aunque quien llama haya abierto su transacción en SNAPSHOT: un hold colocado antes del
    -- borrado nunca queda fuera (el nivel se restablece al volver).
    SET TRANSACTION ISOLATION LEVEL READ COMMITTED;

    IF @TenantId IS NULL
        OR (@RetentionRunId IS NULL AND @ArcoRequestId IS NULL)
        OR (@RetentionRunId IS NOT NULL AND (@ArcoRequestId IS NOT NULL OR @RecordedBefore IS NULL))
        OR (@ArcoRequestId IS NOT NULL AND @RecordedBefore IS NOT NULL)
        THROW 52001, N'retention.usp_SuppressAuditEntryNetworks: el tenant y una corrida con su fecha de corte, o una solicitud ARCO, son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_SuppressAuditEntryNetworks: la sesión no tiene el contexto de tenant de la operación.', 1;

    IF @@TRANCOUNT = 0
        OR APPLOCK_MODE(N'public', N'compl.LegalHold/' + LOWER(REPLACE(CONVERT(nchar(36), @TenantId), N'-', N'')), N'Transaction') <> N'Exclusive'
        THROW 52002, N'retention.usp_SuppressAuditEntryNetworks: se llama dentro de la transacción de la operación, con el candado de los legal holds del tenant.', 1;

    DECLARE @subject uniqueidentifier;
    IF @RetentionRunId IS NOT NULL
    BEGIN
        DECLARE @runStatus varchar(16), @summary nvarchar(max);
        SELECT @runStatus = r.Status, @summary = r.SummaryJson
        FROM compl.RetentionRun AS r
        WHERE r.TenantId = @TenantId AND r.Id = @RetentionRunId;
        IF @runStatus IS NULL OR @runStatus COLLATE Latin1_General_100_BIN2 <> 'Running'
            THROW 52002, N'retention.usp_SuppressAuditEntryNetworks: la corrida no existe en esta organización o ya terminó.', 1;

        -- Falla cerrado: sin una política verificable en la base, ninguna corrida acota su corte (BLK-F2-001).
        THROW 52002, N'retention.usp_SuppressAuditEntryNetworks: la supresión por plazo está diferida hasta que la base tenga la política de retención vigente (BLK-F2-001).', 1;

        IF @AuditEntryIds IS NOT NULL
            AND (JSON_QUERY(@summary, N'$."Network"."Delete"') IS NOT NULL OR JSON_VALUE(@summary, N'$."Network"."Delete"') IS NOT NULL)
            THROW 52003, N'retention.usp_SuppressAuditEntryNetworks: la medida ya está registrada en el resumen de la corrida.', 1;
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
            THROW 52002, N'retention.usp_SuppressAuditEntryNetworks: la solicitud no existe en esta organización o no tiene su resolución autorizada.', 1;

        DECLARE @decisions int, @resolved varchar(32);
        SELECT @decisions = COUNT(*), @resolved = MAX(d.measure)
        FROM OPENJSON(@canonical, N'$.decisions') WITH (category varchar(32) '$.category', measure varchar(32) '$.measure') AS d
        WHERE d.category COLLATE Latin1_General_100_BIN2 = 'Network';
        IF @decisions <> 1 OR @resolved IS NULL OR @resolved COLLATE Latin1_General_100_BIN2 <> 'Suppress'
            THROW 52002, N'retention.usp_SuppressAuditEntryNetworks: la resolución autorizada no ordena una sola vez la supresión de Network.', 1;

        IF @AuditEntryIds IS NOT NULL AND EXISTS (
            SELECT 1 FROM compl.ArcoCommandRun AS c
            WHERE c.TenantId = @TenantId AND c.ArcoRequestId = @ArcoRequestId AND c.Measure = 'Suppress' AND c.DataCategory = 'Network' AND c.IsDryRun = 0)
            THROW 52003, N'retention.usp_SuppressAuditEntryNetworks: la supresión de Network ya se ejecutó para esa solicitud.', 1;

        IF @requestStatus COLLATE Latin1_General_100_BIN2 <> 'Answered' OR @subject IS NULL
            THROW 52002, N'retention.usp_SuppressAuditEntryNetworks: la solicitud no está respondida o no identifica a un trabajador.', 1;
    END;

    -- La red de las entradas donde actuó el usuario del trabajador en el tenant (identity.TenantMembership: un usuario por tenant y un trabajador por
    -- usuario, así que cada entrada da a lo más una fila). La corrida, cuando BLK-F2-001 la habilite, lee el trabajador del actor de la misma manera.
    DECLARE @candidates TABLE (AuditEntryId bigint NOT NULL PRIMARY KEY, EmployeeId uniqueidentifier NOT NULL);
    INSERT INTO @candidates (AuditEntryId, EmployeeId)
    SELECT n.AuditEntryId, m.EmployeeId
    FROM compl.AuditEntryNetwork AS n
    JOIN compl.AuditEntry AS e ON e.TenantId = n.TenantId AND e.Id = n.AuditEntryId
    JOIN [identity].TenantMembership AS m ON m.TenantId = @TenantId AND m.UserId = e.ActorUserId AND m.EmployeeId IS NOT NULL
    WHERE n.TenantId = @TenantId
        AND e.TenantId = @TenantId
        AND ((@RetentionRunId IS NOT NULL AND e.OccurredAtUtc < @RecordedBefore) OR (@RetentionRunId IS NULL AND m.EmployeeId = @subject));

    IF @AuditEntryIds IS NULL
    BEGIN
        SELECT c.AuditEntryId, c.EmployeeId FROM @candidates AS c ORDER BY c.EmployeeId, c.AuditEntryId;
        RETURN;
    END;

    IF ISJSON(@AuditEntryIds) <> 1 OR LEFT(LTRIM(@AuditEntryIds), 1) <> N'['
        THROW 52001, N'retention.usp_SuppressAuditEntryNetworks: las entradas a suprimir son un arreglo JSON de ids enteros.', 1;

    DECLARE @chosen TABLE (AuditEntryId bigint NULL);
    INSERT INTO @chosen (AuditEntryId)
    SELECT DISTINCT CASE WHEN j.type = 2 THEN TRY_CAST(j.value AS bigint) END FROM OPENJSON(@AuditEntryIds) AS j;
    IF NOT EXISTS (SELECT 1 FROM @chosen) OR EXISTS (SELECT 1 FROM @chosen AS c WHERE c.AuditEntryId IS NULL)
        THROW 52001, N'retention.usp_SuppressAuditEntryNetworks: las entradas a suprimir son un arreglo JSON de ids enteros, al menos uno.', 1;

    IF EXISTS (SELECT 1 FROM @chosen AS c WHERE NOT EXISTS (SELECT 1 FROM @candidates AS d WHERE d.AuditEntryId = c.AuditEntryId))
        THROW 52002, N'retention.usp_SuppressAuditEntryNetworks: una entrada no es candidata de esta operación (otro tenant, otro titular, o donde actuó otra persona).', 1;

    -- D28 (pregunta 111): los trabajadores de los candidatos que un legal hold en vigor retiene para Network, con la regla de LegalHolds.Covers y
    -- dataDays: null (arriba). Se evalúa sobre los candidatos, no sobre la operación, para que la corrida la use igual cuando BLK-F2-001 la habilite.
    DECLARE @holds TABLE (
        Id uniqueidentifier NOT NULL PRIMARY KEY,
        ScopeType varchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL,
        ScopeId uniqueidentifier NOT NULL,
        PeriodFrom date NULL,
        PeriodTo date NULL);
    INSERT INTO @holds (Id, ScopeType, ScopeId, PeriodFrom, PeriodTo)
    SELECT h.Id, h.ScopeType, h.ScopeId, h.PeriodFrom, h.PeriodTo
    FROM compl.LegalHold AS h
    WHERE h.TenantId = @TenantId
        AND h.Status COLLATE Latin1_General_100_BIN2 <> 'Released'
        AND (h.PeriodFrom IS NULL OR h.PeriodTo IS NULL OR h.PeriodTo >= h.PeriodFrom)
        AND (NOT EXISTS (
                SELECT 1 FROM compl.LegalHoldCategory AS c
                WHERE c.TenantId = @TenantId AND c.LegalHoldId = h.Id)
            OR EXISTS (
                SELECT 1 FROM compl.LegalHoldCategory AS c
                WHERE c.TenantId = @TenantId AND c.LegalHoldId = h.Id
                    AND (c.DataCategory COLLATE Latin1_General_100_BIN2 = 'Network'
                        OR c.DataCategory COLLATE Latin1_General_100_BIN2 NOT IN (
                            'TimeRecord', 'Requests', 'Location', 'Selfie', 'Network', 'RiskSignals', 'HealthDocuments', 'Audit', 'Account', 'Notifications'))));

    DECLARE @held TABLE (EmployeeId uniqueidentifier NOT NULL PRIMARY KEY);
    INSERT INTO @held (EmployeeId)
    SELECT s.EmployeeId
    FROM (SELECT DISTINCT d.EmployeeId FROM @candidates AS d) AS s
    WHERE NOT EXISTS (SELECT 1 FROM org.Employee AS e WHERE e.TenantId = @TenantId AND e.Id = s.EmployeeId)
        OR EXISTS (
            SELECT 1 FROM @holds AS h
            WHERE (h.ScopeType = 'Employee' AND h.ScopeId = s.EmployeeId)
                OR (h.ScopeType = 'WorkSite' AND (
                    NOT EXISTS (
                        SELECT 1 FROM org.EmployeeAssignment AS a
                        WHERE a.TenantId = @TenantId AND a.EmployeeId = s.EmployeeId AND (a.ValidTo IS NULL OR a.ValidTo > a.ValidFrom))
                    OR EXISTS (
                        SELECT 1 FROM org.EmployeeAssignment AS a
                        WHERE a.TenantId = @TenantId AND a.EmployeeId = s.EmployeeId AND a.WorkSiteId = h.ScopeId
                            AND (a.ValidTo IS NULL OR a.ValidTo > a.ValidFrom)
                            AND (h.PeriodTo IS NULL OR h.PeriodTo >= a.ValidFrom)
                            AND (a.ValidTo IS NULL OR h.PeriodFrom IS NULL OR a.ValidTo > h.PeriodFrom))))
                OR (h.ScopeType = 'Employer' AND (
                    NOT EXISTS (
                        SELECT 1 FROM org.Employment AS m
                        WHERE m.TenantId = @TenantId AND m.EmployeeId = s.EmployeeId AND (m.TerminationDate IS NULL OR m.TerminationDate >= m.HireDate))
                    OR EXISTS (
                        SELECT 1 FROM org.Employment AS m
                        WHERE m.TenantId = @TenantId AND m.EmployeeId = s.EmployeeId AND m.EmployerId = h.ScopeId
                            AND (m.TerminationDate IS NULL OR m.TerminationDate >= m.HireDate)
                            AND (h.PeriodTo IS NULL OR h.PeriodTo >= m.HireDate)
                            AND (m.TerminationDate IS NULL OR h.PeriodFrom IS NULL OR m.TerminationDate >= h.PeriodFrom))))
                OR h.ScopeType NOT IN ('Employee', 'WorkSite', 'Employer'));

    IF EXISTS (SELECT 1 FROM @chosen AS c JOIN @candidates AS d ON d.AuditEntryId = c.AuditEntryId JOIN @held AS h ON h.EmployeeId = d.EmployeeId)
        THROW 52002, N'retention.usp_SuppressAuditEntryNetworks: una entrada elegida es de un trabajador retenido por un legal hold (D28): no se suprime nada.', 1;

    DECLARE @count int = (SELECT COUNT(*) FROM @chosen);
    EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = N'Retention';
    BEGIN TRY
        DELETE n
        FROM compl.AuditEntryNetwork AS n
        JOIN @chosen AS c ON c.AuditEntryId = n.AuditEntryId
        WHERE n.TenantId = @TenantId;

        IF EXISTS (SELECT 1 FROM compl.AuditEntryNetwork AS n JOIN @chosen AS c ON c.AuditEntryId = n.AuditEntryId WHERE n.TenantId = @TenantId)
            THROW 52002, N'retention.usp_SuppressAuditEntryNetworks: no se suprimió cada entrada elegida.', 1;

        EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = NULL;
    END TRY
    BEGIN CATCH
        EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = NULL;
        THROW;
    END CATCH;

    SELECT @count AS Deleted;
END;
