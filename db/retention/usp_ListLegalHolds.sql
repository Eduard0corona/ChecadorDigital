-- Los legal holds del tenant de la operación que no están levantados, con sus categorías (06 §8, acceso de la tubería de datos personales, PA-021-19;
-- ADR-IMP-015): lo que IsHeld() lee antes de cada supresión (D28). Una fila por hold y categoría, en el orden en que se colocaron, en una sola instrucción:
-- un hold colocado o levantado entretanto se lee entero o no se lee. Un hold sin categorías sale con DataCategory NULL (IsHeld() lo retiene todo). Ni el
-- expediente ni el motivo (texto libre) se leen. compl.LegalHold y compl.LegalHoldCategory tienen RLS (06 §4.2), que aplica también al usuario del
-- certificado; además el procedimiento coteja el contexto de tenant y filtra por él. Sin contexto de tenant, o con uno distinto del de la operación, falla
-- sin devolver filas. Devuelve solo las columnas que IsHeld() usa, que son las únicas que el usuario del certificado puede leer.
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_ListLegalHolds
    @TenantId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL
        THROW 52001, N'retention.usp_ListLegalHolds: el tenant de la operación es obligatorio.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_ListLegalHolds: la sesión no tiene el contexto de tenant de la operación.', 1;

    SELECT h.Id, h.ScopeType, h.ScopeId, h.PeriodFrom, h.PeriodTo, h.Status, h.PlacedByUserId, h.PlacedAtUtc, c.DataCategory
    FROM compl.LegalHold AS h
    LEFT JOIN compl.LegalHoldCategory AS c ON c.TenantId = h.TenantId AND c.LegalHoldId = h.Id
    WHERE h.TenantId = @TenantId AND h.Status <> 'Released'
    ORDER BY h.PlacedAtUtc, h.Id;
END;
