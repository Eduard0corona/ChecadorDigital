-- Si una cuenta debe entrar con segundo factor, para Jornada.Identity (SEC-024, 05 §4.4 y §8.3; BLK-F1-009 parte 9d-2). Idempotente.
-- SEC-024 exige MFA a quien tiene un rol con datos de otros (02 §5.2: los roles con RequiresMfa de plat.Role, y el jefe directo, derivado de la cadena de
-- mando). Esos roles viven en org, que Identity no lee: 05 §4.4 le da "SELECT sobre vistas mínimas de org vía procedimiento", y este es ese procedimiento.
--   Responde una fila con RequiresMfa (bit) y nada más: nunca qué roles ni en qué tenant.
--   Pide MFA (1), salvo que la cuenta sea solo de trabajador en todas sus membresías activas:
--     * sin membresías activas, o con una sin trabajador vinculado (personal de RH o de plataforma, o una cuenta que aún no se activa), pide MFA;
--     * en cada tenant de una membresía activa, pide MFA si la persona tiene una asignación de rol sin revocar y vigente cuyo rol no sea uno de plat.Role
--       con RequiresMfa = 0 (un código desconocido cuenta como que lo exige), o si su trabajador tiene un subordinado directo (org.ManagerClosure, Depth 1).
--   Vigente: ValidTo nulo o desde un día antes de la fecha UTC de @AtUtc. El día de más cubre cualquier zona de México sin leer la del tenant: una
--   asignación que venció ayer puede pedir MFA unas horas de más, nunca de menos. Una que empieza en el futuro ya lo pide.
--   El predicado de RLS no exceptúa a nadie (010_rls.sql): fija el TenantId de cada membresía en SESSION_CONTEXT para leer org y lo borra antes de terminar,
--   también si falla. Corre con los permisos del dueño por la cadena de propiedad (identity, org y plat son del mismo dueño); Identity solo puede
--   ejecutarlo, nunca leer org.RoleAssignment ni org.ManagerClosure.
--   Vive aquí y no en una migración porque une tres esquemas de migraciones distintas: db/security corre después de todas (06 §9.1).
--   Sin las tablas de org (una base de pruebas solo de identidad), el procedimiento pide MFA a todas las cuentas, como antes de esta parte; cuando org
--   existe, la siguiente corrida de db/security lo reemplaza por el completo.
--   Los códigos se comparan exactos: org.RoleAssignment.Role tiene intercalación binaria y plat.Role.Code la de la base, así que la comparación fija
--   Latin1_General_100_BIN2 (sin ella SQL Server no puede resolver el conflicto). Un código escrito con otras mayúsculas no coincide y pide MFA.
--   Cuando llegue la delegación de aprobaciones (rol derivado Delegate, 02 §5.2), este procedimiento también la cuenta.
--   jornada_app_role y jornada_worker_role no lo ejecutan: la API carga los roles con su propio tenant (AssignedRolesReader).
IF OBJECT_ID(N'[identity].TenantMembership', N'U') IS NOT NULL
BEGIN
    IF OBJECT_ID(N'org.RoleAssignment', N'U') IS NOT NULL AND OBJECT_ID(N'org.ManagerClosure', N'U') IS NOT NULL AND OBJECT_ID(N'plat.Role', N'U') IS NOT NULL
        EXEC (N'CREATE OR ALTER PROCEDURE [identity].AccountRequiresMfa
    @UserId uniqueidentifier,
    @AtUtc datetime2
AS
BEGIN
    SET NOCOUNT ON;

    IF NOT EXISTS (SELECT 1 FROM [identity].TenantMembership WHERE UserId = @UserId AND Status = ''Active'')
       OR EXISTS (SELECT 1 FROM [identity].TenantMembership WHERE UserId = @UserId AND Status = ''Active'' AND EmployeeId IS NULL)
    BEGIN
        SELECT CAST(1 AS bit) AS RequiresMfa;
        RETURN;
    END;

    DECLARE @Since date = DATEADD(day, -1, CAST(@AtUtc AS date));
    DECLARE @RequiresMfa bit = 0, @TenantId uniqueidentifier, @EmployeeId uniqueidentifier;
    DECLARE memberships CURSOR LOCAL FAST_FORWARD FOR
        SELECT TenantId, EmployeeId FROM [identity].TenantMembership WHERE UserId = @UserId AND Status = ''Active'';

    BEGIN TRY
        OPEN memberships;
        FETCH NEXT FROM memberships INTO @TenantId, @EmployeeId;
        WHILE @@FETCH_STATUS = 0 AND @RequiresMfa = 0
        BEGIN
            EXEC sys.sp_set_session_context @key = N''TenantId'', @value = @TenantId;

            IF EXISTS (SELECT 1
                       FROM org.RoleAssignment AS a
                       WHERE a.UserId = @UserId AND a.RevokedAtUtc IS NULL AND (a.ValidTo IS NULL OR a.ValidTo >= @Since)
                         AND NOT EXISTS (SELECT 1 FROM plat.Role AS r WHERE r.Code COLLATE Latin1_General_100_BIN2 = a.Role AND r.RequiresMfa = 0))
               OR EXISTS (SELECT 1 FROM org.ManagerClosure AS c WHERE c.AncestorEmployeeId = @EmployeeId AND c.Depth = 1)
                SET @RequiresMfa = 1;

            FETCH NEXT FROM memberships INTO @TenantId, @EmployeeId;
        END;

        CLOSE memberships;
        DEALLOCATE memberships;
        EXEC sys.sp_set_session_context @key = N''TenantId'', @value = NULL;
    END TRY
    BEGIN CATCH
        EXEC sys.sp_set_session_context @key = N''TenantId'', @value = NULL;
        THROW;
    END CATCH;

    SELECT @RequiresMfa AS RequiresMfa;
END;');
    ELSE
        EXEC (N'CREATE OR ALTER PROCEDURE [identity].AccountRequiresMfa
    @UserId uniqueidentifier,
    @AtUtc datetime2
AS
BEGIN
    SET NOCOUNT ON;
    SELECT CAST(1 AS bit) AS RequiresMfa;
END;');

    EXEC (N'GRANT EXECUTE ON [identity].AccountRequiresMfa TO jornada_identity_role;');
END;
