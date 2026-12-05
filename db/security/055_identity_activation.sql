-- El contacto del trabajador de un código de activación abierto, para Jornada.Identity (05 §4.4 y §8.4; ADR-IMP-005; BLK-F1-009 parte 9d-1). Idempotente.
-- Identity nunca lee org: 05 §4.4 le da "SELECT sobre vistas mínimas de org vía procedimiento", y este es ese procedimiento.
--   Responde solo por un código sin canjear, sin revocar y sin vencer a @AtUtc: el nombre, el correo y el celular del trabajador, y si tiene una relación
--   laboral abierta. Un código cerrado o desconocido no devuelve filas, igual que un trabajador solo de kiosco o disociado.
--   El predicado de RLS no exceptúa a nadie (010_rls.sql), así que fija el TenantId del código en SESSION_CONTEXT para leer org y lo borra antes de terminar,
--   también si falla. Corre con los permisos del dueño por la cadena de propiedad (los esquemas identity y org son del mismo dueño); Identity solo puede
--   ejecutarlo, nunca leer org.Employee ni org.Employment.
--   Vive aquí y no en una migración porque une dos esquemas de migraciones distintas: db/security corre después de todas (06 §9.1). Sin las tres tablas no se
--   crea (una base de pruebas solo de identidad).
--   jornada_app_role y jornada_worker_role no lo ejecutan: la API ya lee org con su propio tenant, y el código de activación es asunto de Identity.
IF OBJECT_ID(N'[identity].ActivationCode', N'U') IS NOT NULL AND OBJECT_ID(N'org.Employee', N'U') IS NOT NULL AND OBJECT_ID(N'org.Employment', N'U') IS NOT NULL
BEGIN
    EXEC (N'CREATE OR ALTER PROCEDURE [identity].ActivationContact
    @ActivationCodeId uniqueidentifier,
    @AtUtc datetime2
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @TenantId uniqueidentifier, @EmployeeId uniqueidentifier;
    SELECT @TenantId = TenantId, @EmployeeId = EmployeeId
    FROM [identity].ActivationCode
    WHERE Id = @ActivationCodeId AND RedeemedAtUtc IS NULL AND RevokedAtUtc IS NULL AND ExpiresAtUtc > @AtUtc;

    IF @TenantId IS NULL
        RETURN;

    BEGIN TRY
        EXEC sys.sp_set_session_context @key = N''TenantId'', @value = @TenantId;

        SELECT
            e.DisplayName,
            e.Email,
            e.Phone,
            CAST(CASE WHEN EXISTS (SELECT 1 FROM org.Employment AS m WHERE m.EmployeeId = e.Id AND m.TerminationDate IS NULL) THEN 1 ELSE 0 END AS bit)
                AS IsEmployed
        FROM org.Employee AS e
        WHERE e.Id = @EmployeeId AND e.UsesKioskOnly = 0 AND e.DataLifecycleState = ''Active'';

        EXEC sys.sp_set_session_context @key = N''TenantId'', @value = NULL;
    END TRY
    BEGIN CATCH
        EXEC sys.sp_set_session_context @key = N''TenantId'', @value = NULL;
        THROW;
    END CATCH;
END;');

    EXEC (N'GRANT EXECUTE ON [identity].ActivationContact TO jornada_identity_role;');
END;
