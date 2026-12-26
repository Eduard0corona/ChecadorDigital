-- La frontera firmada de la supresión de las notificaciones y sus entregas (06 ENT-Notification, ENT-NotificationDelivery y §8; ADR-IMP-015; BLK-F1-033
-- parte 33g-1f-2b): HOY RECHAZA TODA LLAMADA y no borra nada. Recomendación técnica delegada del dueño del 25-dic-2026 en el PR #527 (pregunta 120): una
-- sola frontera para el par padre/hijo (notif.Notification y notif.NotificationDelivery), con certificado propio de mínimo privilegio, sin DELETE ni
-- UPDATE ni lectura del contenido de las dos tablas mientras no pueda suprimir; el handler la llama antes de leer candidatos por EF o por el vínculo actual
-- de la cuenta, también en el simulacro, y falla cerrado.
-- 08 §4.10 dice que la cancelación de las notificaciones procede: el bloqueo es técnico y temporal, no una improcedencia. FALLA CERRADO PARA LA SOLICITUD
-- ARCO hasta que haya una atribución histórica verificable del destinatario (pregunta 116; identidad y 33h/TST-098): el vínculo actual de
-- identity.TenantMembership no acredita a quién pertenecía el usuario cuando se le notificó. FALLA CERRADO PARA LA CORRIDA hasta que la base tenga la
-- política de retención vigente con que acotar el corte (preguntas 112 y 117; compl.RetentionPolicy llega con BLK-F2-001).
-- Antes de rechazar una rama valida la operación según el contrato, para que el rechazo de una operación no autorizada se distinga del diferimiento:
-- una solicitud del tenant, respondida, con su resolución autorizada que ordena una sola vez Suppress para Notifications; o una corrida del tenant en
-- Running. El usuario del certificado solo lee el estado de la corrida, el estado de la solicitud y su resolución autorizada (compl con RLS): no tiene
-- DELETE, UPDATE ni SELECT sobre notif, ni lee identity, la bitácora o los holds, así que ni un cambio de este texto (que además borra la firma) le daría
-- con qué borrar o leer las notificaciones.
-- Una corrida se acepta con su fecha de corte (la selección por antigüedad, R-NOT de 90 días) o sin ella (la selección por personas): ninguna de las dos
-- llega hoy más allá del rechazo.
-- Errores: 52000 sin contexto de tenant o con otro; 52001 un parámetro obligatorio nulo o una combinación que no es una corrida ni una solicitud; 52002
-- fuera de la operación (sin su candado), una operación no autorizada (una corrida que no existe o terminó; una solicitud que no existe, sin resolución
-- autorizada, que no ordena Suppress para Notifications o no está respondida), y, con mensajes propios, la solicitud válida (diferida hasta la
-- atribución histórica) y la corrida en curso (diferida hasta BLK-F2-001). Los mensajes no llevan datos personales ni ids. Las comparaciones de la
-- categoría, la medida y el estado son binarias (COLLATE Latin1_General_100_BIN2): «notifications» no es «Notifications».
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_SuppressNotifications
    @TenantId uniqueidentifier,
    @RetentionRunId uniqueidentifier = NULL,
    @RecordedBefore datetime2(3) = NULL,
    @ArcoRequestId uniqueidentifier = NULL,
    @NotificationIds nvarchar(max) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL READ COMMITTED;

    IF @TenantId IS NULL
        OR (@RetentionRunId IS NULL AND @ArcoRequestId IS NULL)
        OR (@RetentionRunId IS NOT NULL AND @ArcoRequestId IS NOT NULL)
        OR (@ArcoRequestId IS NOT NULL AND @RecordedBefore IS NOT NULL)
        THROW 52001, N'retention.usp_SuppressNotifications: el tenant y una corrida, o una solicitud ARCO sin fecha de corte, son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_SuppressNotifications: la sesión no tiene el contexto de tenant de la operación.', 1;

    IF @@TRANCOUNT = 0
        OR APPLOCK_MODE(N'public', N'compl.LegalHold/' + LOWER(REPLACE(CONVERT(nchar(36), @TenantId), N'-', N'')), N'Transaction') <> N'Exclusive'
        THROW 52002, N'retention.usp_SuppressNotifications: se llama dentro de la transacción de la operación, con el candado de los legal holds del tenant.', 1;

    IF @ArcoRequestId IS NOT NULL
    BEGIN
        DECLARE @requestStatus varchar(16), @canonical nvarchar(max);
        SELECT @requestStatus = a.Status
        FROM compl.ArcoRequest AS a
        WHERE a.TenantId = @TenantId AND a.Id = @ArcoRequestId;
        SELECT @canonical = s.CanonicalJson
        FROM compl.ArcoResolution AS s
        WHERE s.TenantId = @TenantId AND s.ArcoRequestId = @ArcoRequestId;
        IF @requestStatus IS NULL OR @canonical IS NULL OR ISJSON(@canonical) <> 1
            OR TRY_CAST(JSON_VALUE(@canonical, N'$.requestId') AS uniqueidentifier) IS NULL
            OR TRY_CAST(JSON_VALUE(@canonical, N'$.requestId') AS uniqueidentifier) <> @ArcoRequestId
            THROW 52002, N'retention.usp_SuppressNotifications: la solicitud no existe en esta organización o no tiene su resolución autorizada.', 1;

        DECLARE @decisions int, @resolved varchar(32);
        SELECT @decisions = COUNT(*), @resolved = MAX(d.measure)
        FROM OPENJSON(@canonical, N'$.decisions') WITH (category varchar(32) '$.category', measure varchar(32) '$.measure') AS d
        WHERE d.category COLLATE Latin1_General_100_BIN2 = 'Notifications';
        IF @decisions <> 1 OR @resolved IS NULL OR @resolved COLLATE Latin1_General_100_BIN2 <> 'Suppress'
            THROW 52002, N'retention.usp_SuppressNotifications: la resolución autorizada no ordena una sola vez la supresión de Notifications.', 1;

        IF @requestStatus COLLATE Latin1_General_100_BIN2 <> 'Answered'
            THROW 52002, N'retention.usp_SuppressNotifications: la solicitud no está respondida.', 1;

        -- Pregunta 120 (y 116): la cancelación procede (08 §4.10), pero sin una atribución histórica verificable del destinatario no se sabe qué
        -- notificaciones eran del titular cuando se enviaron.
        THROW 52002, N'retention.usp_SuppressNotifications: la cancelación de las notificaciones por solicitud está diferida hasta la atribución histórica verificable del destinatario (identidad, 33h/TST-098); el vínculo actual de la cuenta no la acredita.', 1;
    END;

    DECLARE @runStatus varchar(16);
    SELECT @runStatus = r.Status
    FROM compl.RetentionRun AS r
    WHERE r.TenantId = @TenantId AND r.Id = @RetentionRunId;
    IF @runStatus IS NULL OR @runStatus COLLATE Latin1_General_100_BIN2 <> 'Running'
        THROW 52002, N'retention.usp_SuppressNotifications: la corrida no existe en esta organización o ya terminó.', 1;

    -- Preguntas 112, 117 y 120: sin una política verificable en la base, ninguna corrida acota su corte (BLK-F2-001).
    THROW 52002, N'retention.usp_SuppressNotifications: la supresión por plazo de las notificaciones está diferida hasta que la base tenga la política de retención vigente (BLK-F2-001).', 1;
END;
