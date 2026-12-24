-- El avance de la cabeza de la bitácora de auditoría del tenant a la entrada que la cadena acaba de calcular (06 ENT-AuditChainHead, 05 §5.2; 06 §8,
-- escrituras de la tubería; ADR-IMP-015; BLK-F1-033 parte 33g-1d). El hash de jornada-audit/v1 se calcula en C# (Integrity, AuditChain); el procedimiento
-- solo acepta la entrada que sigue a la cabeza: la posición siguiente, el hash anterior igual al de la cabeza y un instante que no retrocede. La primera
-- entrada crea la cabeza con la posición 1 y exige como hash anterior la génesis del tenant, SHA-256 de «jornada-audit/v1|genesis|<tenant en minúsculas>».
-- Así ninguna escritura bifurca la cadena ni salta una posición. Lee la cabeza con UPDLOCK, ROWLOCK y HOLDLOCK (la misma que bloqueó
-- retention.usp_LockAuditChainHead) y corre solo dentro de la transacción de la operación, donde también se escribe la entrada. integ.AuditChainHead tiene
-- RLS (06 §4.2), que aplica también al usuario del certificado; además el procedimiento coteja el contexto de tenant. El usuario del certificado tiene
-- INSERT en la cabeza, UPDATE de las tres columnas que avanzan y SELECT de las que lee; nada más.
-- Errores: 52000 sin contexto de tenant o con otro; 52001 un parámetro obligatorio nulo; 52002 fuera de una transacción, o una entrada que no sigue a la
-- cabeza (otra posición, otro hash anterior, otra génesis o un instante anterior).
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_AdvanceAuditChainHead
    @TenantId uniqueidentifier,
    @Seq bigint,
    @PrevHash binary(32),
    @EntryHash binary(32),
    @OccurredAtUtc datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL OR @Seq IS NULL OR @PrevHash IS NULL OR @EntryHash IS NULL OR @OccurredAtUtc IS NULL
        THROW 52001, N'retention.usp_AdvanceAuditChainHead: el tenant, la posición, los dos hashes y el instante son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_AdvanceAuditChainHead: la sesión no tiene el contexto de tenant de la operación.', 1;

    IF @@TRANCOUNT = 0
        THROW 52002, N'retention.usp_AdvanceAuditChainHead: se llama dentro de la transacción de la operación, que guarda el candado de la cabeza.', 1;

    DECLARE @lastSeq bigint, @lastHash binary(32), @updatedAt datetime2(3);
    SELECT @lastSeq = h.LastSeq, @lastHash = h.LastEntryHash, @updatedAt = h.UpdatedAtUtc
    FROM integ.AuditChainHead AS h WITH (UPDLOCK, ROWLOCK, HOLDLOCK)
    WHERE h.TenantId = @TenantId;

    IF @lastSeq IS NULL
    BEGIN
        IF @Seq <> 1
            OR @PrevHash <> HASHBYTES('SHA2_256', CONVERT(varbinary(max), 'jornada-audit/v1|genesis|' + LOWER(CONVERT(varchar(36), @TenantId))))
            THROW 52002, N'retention.usp_AdvanceAuditChainHead: la primera entrada del tenant tiene la posición 1 y sigue a su génesis.', 1;

        INSERT INTO integ.AuditChainHead (TenantId, LastSeq, LastEntryHash, UpdatedAtUtc)
        VALUES (@TenantId, @Seq, @EntryHash, @OccurredAtUtc);
        RETURN;
    END;

    IF @Seq <> @lastSeq + 1 OR @PrevHash <> @lastHash OR @OccurredAtUtc < @updatedAt
        THROW 52002, N'retention.usp_AdvanceAuditChainHead: la entrada no sigue a la cabeza (posición, hash anterior o instante).', 1;

    UPDATE integ.AuditChainHead
    SET LastSeq = @Seq, LastEntryHash = @EntryHash, UpdatedAtUtc = @OccurredAtUtc
    WHERE TenantId = @TenantId;
END;
