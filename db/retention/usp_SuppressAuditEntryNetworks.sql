-- La frontera firmada de la supresión de la red de la bitácora de auditoría (06 ENT-AuditEntryNetwork y §8; ADR-IMP-015; BLK-F1-033 parte 33g-1f-1):
-- HOY RECHAZA TODA LLAMADA y no borra nada. compl.AuditEntryNetwork (la dirección, su sal y el user-agent de una acción auditada) es R-IP de la bitácora
-- de auditoría y seguridad, no evidencia de verificación de un marcaje: 08 §4.10 separa «Evidencia de verificación: coordenadas e IP» de «Bitácoras de
-- auditoría y seguridad», cuya cancelación no procede durante su retención de seguridad. Resolución del dueño del 25-dic-2026 en el PR #525 (preguntas
-- 115 a 117): una resolución genérica Network/Suppress no autoriza borrar antes del año la red de la bitácora; el bloqueo va en esta frontera SQL, no
-- solo en el handler, y la red de los marcajes (time.PunchNetwork) se suprime por su propio procedimiento en la misma operación.
-- FALLA CERRADO PARA LA SOLICITUD ARCO: cualquier llamada con @ArcoRequestId da 52002 antes de leer la solicitud, su resolución, las cuentas o la red,
-- aunque la resolución autorizada ordene Suppress para Network. Una excepción explícita (categoría y almacén, finalidad, alcance, plazo y excepciones)
-- tendría que quedar en 08/06 y en la resolución firmada, con validación del responsable, y una atribución histórica verificable del actor (pregunta 116):
-- el vínculo actual de identity.TenantMembership no prueba a quién pertenecía el usuario cuando actuó.
-- FALLA CERRADO PARA LA CORRIDA (resolución del dueño del 24-dic-2026 en el PR #522, pregunta 112, y del 25-dic-2026, pregunta 117): una corrida que existe
-- y está en Running da 52002, porque la base no tiene todavía una política de retención verificable con que acotar el corte que da quien llama
-- (compl.RetentionPolicy llega con BLK-F2-001); esa corrida partirá de las filas de red del tenant, con un camino explícito para los actores sin ficha
-- (pregunta 110), no de un INNER JOIN con el trabajador del actor.
-- El usuario del certificado solo puede leer el estado de las corridas de su tenant (compl.RetentionRun con RLS): no tiene DELETE sobre
-- compl.AuditEntryNetwork ni lee identity, la bitácora, las solicitudes o los holds, así que ni un cambio de este texto (que además borra la firma) le daría
-- con qué borrar. Desde la parte 33g-1f-2b (pregunta 118, resolución delegada del 25-dic-2026 en el PR #525) el rol tampoco tiene DML directo sobre la
-- tabla: la concesión transitoria (PermissionScriptBuilder.TransitionalRetentionTables, PA-107) se retiró, y la purga futura de R-AUD irá por su propio
-- camino firmado, la red antes que su entrada en la misma transacción.
-- Errores: 52000 sin contexto de tenant o con otro; 52001 un parámetro obligatorio nulo o una combinación que no es una corrida ni una solicitud; 52002
-- fuera de la operación (sin su candado), cualquier solicitud ARCO, o cualquier corrida (que no existe, terminó, o mientras falla cerrado). Los mensajes no
-- llevan datos personales ni ids. Las comparaciones del estado son binarias (COLLATE Latin1_General_100_BIN2).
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

    -- Pregunta 115: la cancelación ARCO anticipada de la red de la bitácora no procede durante su retención de seguridad (08 §4.10), cualquiera que sea la
    -- resolución. Antes de leer nada de la solicitud.
    IF @ArcoRequestId IS NOT NULL
        THROW 52002, N'retention.usp_SuppressAuditEntryNetworks: la red de la bitácora de auditoría y seguridad no se cancela antes de su retención (08 §4.10); una resolución Network/Suppress no la autoriza.', 1;

    DECLARE @runStatus varchar(16);
    SELECT @runStatus = r.Status
    FROM compl.RetentionRun AS r
    WHERE r.TenantId = @TenantId AND r.Id = @RetentionRunId;
    IF @runStatus IS NULL OR @runStatus COLLATE Latin1_General_100_BIN2 <> 'Running'
        THROW 52002, N'retention.usp_SuppressAuditEntryNetworks: la corrida no existe en esta organización o ya terminó.', 1;

    -- Preguntas 112 y 117: sin una política verificable en la base, ninguna corrida acota su corte (BLK-F2-001).
    THROW 52002, N'retention.usp_SuppressAuditEntryNetworks: la supresión por plazo está diferida hasta que la base tenga la política de retención vigente (BLK-F2-001).', 1;
END;
