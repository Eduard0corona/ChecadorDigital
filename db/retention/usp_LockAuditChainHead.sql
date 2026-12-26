-- La cabeza de la bitácora de auditoría del tenant, bloqueada hasta que termine la transacción de la operación (06 ENT-AuditChainHead, 05 §5.2; 06 §8,
-- escrituras de la tubería; ADR-IMP-015; BLK-F1-033 parte 33g-1d): lo que lee la cadena de jornada-audit/v1 (Integrity, AuditChain) antes de calcular la
-- entrada en C#. La lee con UPDLOCK, ROWLOCK y HOLDLOCK, como el contexto del módulo: dos operaciones del mismo tenant se encadenan una tras otra, y
-- HOLDLOCK bloquea también la llave mientras no existe, así que dos primeras entradas nunca crean dos cabezas. Sin la transacción de la operación el
-- candado no duraría, así que fuera de una no lee nada. Devuelve la última posición, su hash y su instante, o ninguna fila antes de la primera entrada.
-- integ.AuditChainHead tiene RLS (06 §4.2), que aplica también al usuario del certificado; además el procedimiento coteja el contexto de tenant. El
-- usuario del certificado tiene SELECT de las columnas que lee; nada más.
-- Errores: 52000 sin contexto de tenant o con otro; 52001 sin tenant; 52002 fuera de una transacción.
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_LockAuditChainHead
    @TenantId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL
        THROW 52001, N'retention.usp_LockAuditChainHead: el tenant es obligatorio.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_LockAuditChainHead: la sesión no tiene el contexto de tenant de la operación.', 1;

    IF @@TRANCOUNT = 0
        THROW 52002, N'retention.usp_LockAuditChainHead: se llama dentro de la transacción de la operación, que guarda el candado de la cabeza.', 1;

    SELECT h.LastSeq, h.LastEntryHash, h.UpdatedAtUtc
    FROM integ.AuditChainHead AS h WITH (UPDLOCK, ROWLOCK, HOLDLOCK)
    WHERE h.TenantId = @TenantId;
END;
