-- Una entrada de la bitácora de auditoría y, si la acción tuvo dirección IP, su red (06 ENT-AuditEntry y ENT-AuditEntryNetwork, 05 §5.2; 06 §8, escrituras
-- de la tubería; ADR-IMP-015; BLK-F1-033 parte 33g-1d), con los valores que la cadena de jornada-audit/v1 selló (Compliance, AuditTrail): la fila
-- reconstruye los mismos bytes. Solo acepta la entrada que la cabeza acaba de avanzar en esta transacción (retention.usp_AdvanceAuditChainHead): la misma
-- posición, el mismo hash y el mismo instante; y su hash anterior es la génesis del tenant para la posición 1, o el hash de la entrada anterior si la
-- retención todavía no la borró. La red va con su entrada o no va: el compromiso de la IP y la IP llegan juntos, con su sal y su fecha de retención (un
-- año, 08 D13). Corre solo dentro de la transacción de la operación, la que guarda el candado de la cabeza. compl.AuditEntry, compl.AuditEntryNetwork e
-- integ.AuditChainHead tienen RLS (06 §4.2), que aplica también al usuario del certificado; además el procedimiento coteja el contexto de tenant. El
-- usuario del certificado tiene INSERT en las dos tablas de la bitácora y SELECT de las columnas que lee; nada más. Devuelve el id de la entrada.
-- Errores: 52000 sin contexto de tenant o con otro; 52001 un parámetro obligatorio nulo; 52002 fuera de una transacción, una entrada que no es la que la
-- cabeza acaba de avanzar o que no sigue a la anterior, o una red incompleta o sin su compromiso.
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_RecordAuditEntry
    @TenantId uniqueidentifier,
    @Seq bigint,
    @OccurredAtUtc datetime2(3),
    @ActorUserId uniqueidentifier,
    @ActorKind varchar(16),
    @ActorRole varchar(32),
    @SupportGrantId uniqueidentifier,
    @Action varchar(64),
    @EntityType varchar(64),
    @EntityId varchar(64),
    @ScopeJson nvarchar(max),
    @ChangesJson nvarchar(max),
    @Reason nvarchar(400),
    @IpCommitment binary(32),
    @PrevHash binary(32),
    @EntryHash binary(32),
    @IpAddress varbinary(16),
    @IpSalt binary(32),
    @UserAgent nvarchar(256),
    @RetainUntilUtc datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL OR @Seq IS NULL OR @OccurredAtUtc IS NULL OR @ActorKind IS NULL OR @Action IS NULL OR @EntityType IS NULL OR @EntityId IS NULL
        OR @PrevHash IS NULL OR @EntryHash IS NULL
        THROW 52001, N'retention.usp_RecordAuditEntry: el tenant, la posición, el instante, el actor, la acción, la entidad y los dos hashes son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_RecordAuditEntry: la sesión no tiene el contexto de tenant de la operación.', 1;

    IF @@TRANCOUNT = 0
        THROW 52002, N'retention.usp_RecordAuditEntry: se llama dentro de la transacción de la operación, que guarda el candado de la cabeza.', 1;

    IF (@IpCommitment IS NULL AND (@IpAddress IS NOT NULL OR @IpSalt IS NOT NULL OR @UserAgent IS NOT NULL OR @RetainUntilUtc IS NOT NULL))
        OR (@IpCommitment IS NOT NULL AND (@IpAddress IS NULL OR @IpSalt IS NULL OR @RetainUntilUtc IS NULL))
        THROW 52002, N'retention.usp_RecordAuditEntry: la red va completa y con su compromiso, o no va.', 1;

    DECLARE @lastSeq bigint, @lastHash binary(32), @updatedAt datetime2(3);
    SELECT @lastSeq = h.LastSeq, @lastHash = h.LastEntryHash, @updatedAt = h.UpdatedAtUtc
    FROM integ.AuditChainHead AS h WITH (UPDLOCK, ROWLOCK, HOLDLOCK)
    WHERE h.TenantId = @TenantId;
    IF @lastSeq IS NULL OR @lastSeq <> @Seq OR @lastHash <> @EntryHash OR @updatedAt <> @OccurredAtUtc
        THROW 52002, N'retention.usp_RecordAuditEntry: la entrada no es la que la cabeza de la bitácora acaba de avanzar.', 1;

    DECLARE @previous binary(32);
    IF @Seq = 1
        SET @previous = HASHBYTES('SHA2_256', CONVERT(varbinary(max), 'jornada-audit/v1|genesis|' + LOWER(CONVERT(varchar(36), @TenantId))));
    ELSE
        SELECT @previous = e.EntryHash FROM compl.AuditEntry AS e WHERE e.TenantId = @TenantId AND e.Seq = @Seq - 1;
    IF @previous IS NOT NULL AND @previous <> @PrevHash
        THROW 52002, N'retention.usp_RecordAuditEntry: el hash anterior no es el de la entrada anterior.', 1;

    INSERT INTO compl.AuditEntry (TenantId, Seq, OccurredAtUtc, ActorUserId, ActorKind, ActorRole, SupportGrantId, Action, EntityType, EntityId, ScopeJson,
        ChangesJson, Reason, IpCommitment, PrevHash, EntryHash)
    VALUES (@TenantId, @Seq, @OccurredAtUtc, @ActorUserId, @ActorKind, @ActorRole, @SupportGrantId, @Action, @EntityType, @EntityId, @ScopeJson,
        @ChangesJson, @Reason, @IpCommitment, @PrevHash, @EntryHash);
    DECLARE @id bigint = CONVERT(bigint, SCOPE_IDENTITY());

    IF @IpCommitment IS NOT NULL
        INSERT INTO compl.AuditEntryNetwork (TenantId, AuditEntryId, IpAddress, IpSalt, UserAgent, RetainUntilUtc)
        VALUES (@TenantId, @id, @IpAddress, @IpSalt, @UserAgent, @RetainUntilUtc);

    SELECT @id AS Id;
END;
