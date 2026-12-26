-- La cuenta de un trabajador en el tenant de la operación (06 §8, acceso de la tubería de datos personales, PA-021-19; ADR-IMP-015): lo que la
-- tubería lee para encontrar al usuario de un titular. identity.TenantMembership no tiene RLS (06 §4.2): la firma da la lectura de la tabla de todos
-- los tenants, así que el aislamiento lo ponen la comprobación del contexto y el filtro de abajo. Sin contexto de tenant, o con uno distinto del de la
-- operación, falla sin devolver filas. Devuelve solo las columnas que la tubería usa, que son las únicas que el usuario del certificado puede leer.
-- El contexto de solo lectura lo garantiza el host autorizado (05 §4.3): SQL Server no expone si una clave de SESSION_CONTEXT es de solo lectura.
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_FindEmployeeAccount
    @TenantId uniqueidentifier,
    @EmployeeId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL OR @EmployeeId IS NULL
        THROW 52001, N'retention.usp_FindEmployeeAccount: el tenant y el trabajador de la operación son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_FindEmployeeAccount: la sesión no tiene el contexto de tenant de la operación.', 1;

    SELECT m.TenantId, m.EmployeeId, m.UserId
    FROM [identity].TenantMembership AS m
    WHERE m.TenantId = @TenantId AND m.EmployeeId = @EmployeeId;
END;
