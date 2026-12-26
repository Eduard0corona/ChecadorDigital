-- Dónde estuvo un trabajador del tenant de la operación, solo lo que IsHeld() necesita (06 §8, adscripciones de org; resolución del dueño del
-- 22-dic-2026; ADR-IMP-015): un hold de centro de trabajo mira las adscripciones y uno de razón social las relaciones laborales. Tres resultados: el
-- trabajador (ninguna fila si no es de este tenant: IsHeld() retiene su dato), sus relaciones laborales por fecha de alta y sus adscripciones por inicio.
-- Ni la zona ni el departamento del centro, ni los equipos, grupos o jefes, ni ningún dato del trabajador además de su id. org.Employee,
-- org.Employment y org.EmployeeAssignment tienen RLS (06 §4.2), que aplica también al usuario del certificado; además el procedimiento coteja el
-- contexto de tenant y filtra por él. Sin contexto de tenant, o con uno distinto del de la operación, falla sin devolver filas. Devuelve solo las
-- columnas que IsHeld() usa, que son las únicas que el usuario del certificado puede leer.
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_GetHoldPlacements
    @TenantId uniqueidentifier,
    @EmployeeId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL OR @EmployeeId IS NULL
        THROW 52001, N'retention.usp_GetHoldPlacements: el tenant y el trabajador de la operación son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_GetHoldPlacements: la sesión no tiene el contexto de tenant de la operación.', 1;

    SELECT e.Id
    FROM org.Employee AS e
    WHERE e.TenantId = @TenantId AND e.Id = @EmployeeId;

    SELECT m.Id, m.EmployerId, m.HireDate, m.TerminationDate
    FROM org.Employment AS m
    WHERE m.TenantId = @TenantId AND m.EmployeeId = @EmployeeId
    ORDER BY m.HireDate, m.Id;

    SELECT a.WorkSiteId, a.ValidFrom, a.ValidTo
    FROM org.EmployeeAssignment AS a
    WHERE a.TenantId = @TenantId AND a.EmployeeId = @EmployeeId
    ORDER BY a.ValidFrom, a.WorkSiteId;
END;
