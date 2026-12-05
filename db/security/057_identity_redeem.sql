-- El canje del código de activación, para Jornada.Identity (05 §8.4, 07 §5.2 MembershipActivatedV1; ADR-IMP-005; BLK-F1-009 parte 9d-3). Idempotente.
-- Identity crea la cuenta y la membresía con su trabajador en una transacción, y en ella misma llama a este procedimiento, que:
--   * marca el código como canjeado con un UPDATE condicionado (sin canjear, sin revocar y sin vencer a @AtUtc): de dos activaciones con el mismo boleto,
--     solo una lo logra, y la otra revierte su cuenta;
--   * exige que la cuenta ya tenga la membresía activa del tenant del código con el trabajador del código (no se puede canjear para otra persona);
--   * publica MembershipActivatedV1 (userId, employeeId) en outbox.OutboxMessage con el TenantId del código, para que Organization pase la invitación a
--     Activated (07 §5.2). El cuerpo lo arma el procedimiento con los ids del código: Identity no elige ni el tipo ni el contenido del mensaje.
--   Responde una fila con Redeemed (bit): 0 si el código ya no está abierto. Fuera de una transacción falla, porque el canje y la cuenta van juntos.
--   05 §4.4 da a Identity DML solo en el esquema identity: no recibe INSERT sobre outbox, solo EXECUTE sobre este procedimiento, que escribe con los
--   permisos del dueño (identity y outbox son del mismo dueño). Tampoco puede marcar RedeemedAtUtc por su cuenta: 050_identity.sql le deja en
--   ActivationCode solo el UPDATE de Attempts, así que este procedimiento es el único canje. Vive aquí y no en una migración porque une dos esquemas de migraciones distintas (06 §9.1).
IF OBJECT_ID(N'[identity].ActivationCode', N'U') IS NOT NULL
   AND OBJECT_ID(N'[identity].TenantMembership', N'U') IS NOT NULL
   AND OBJECT_ID(N'outbox.OutboxMessage', N'U') IS NOT NULL
BEGIN
    EXEC (N'CREATE OR ALTER PROCEDURE [identity].RedeemActivationCode
    @ActivationCodeId uniqueidentifier,
    @UserId uniqueidentifier,
    @AtUtc datetime2(3),
    @MessageId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 50000, N''The redemption runs in the transaction that creates the account and its membership.'', 1;

    DECLARE @TenantId uniqueidentifier, @EmployeeId uniqueidentifier;
    UPDATE [identity].ActivationCode
       SET RedeemedAtUtc = @AtUtc, @TenantId = TenantId, @EmployeeId = EmployeeId
     WHERE Id = @ActivationCodeId AND RedeemedAtUtc IS NULL AND RevokedAtUtc IS NULL AND ExpiresAtUtc > @AtUtc;
    IF @@ROWCOUNT = 0
    BEGIN
        SELECT CAST(0 AS bit) AS Redeemed;
        RETURN;
    END;

    IF NOT EXISTS (SELECT 1 FROM [identity].TenantMembership
                   WHERE UserId = @UserId AND TenantId = @TenantId AND EmployeeId = @EmployeeId AND Status = ''Active'')
        THROW 50000, N''The account has no active membership as the worker of the code.'', 1;

    INSERT INTO outbox.OutboxMessage (MessageId, TenantId, Type, PayloadJson, OccurredAtUtc, AvailableAtUtc, Attempts)
    VALUES (
        @MessageId,
        @TenantId,
        N''MembershipActivatedV1'',
        (SELECT LOWER(CONVERT(char(36), @UserId)) AS userId, LOWER(CONVERT(char(36), @EmployeeId)) AS employeeId FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
        @AtUtc,
        @AtUtc,
        0);

    SELECT CAST(1 AS bit) AS Redeemed;
END;');

    EXEC (N'GRANT EXECUTE ON [identity].RedeemActivationCode TO jornada_identity_role;');
END;
