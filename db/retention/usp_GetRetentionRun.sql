-- La corrida de retención de la operación (06 §8, acceso de la tubería de datos personales, PA-021-19; ADR-IMP-015): su estado y su resumen, lo que la
-- tubería lee antes de tocar un dato (una corrida que no existe, terminada o con un resumen ilegible no ejecuta nada). compl.RetentionRun tiene RLS
-- (06 §4.2), que aplica también al usuario del certificado; además el procedimiento coteja el contexto de tenant y filtra por él. Sin contexto de tenant,
-- o con uno distinto del de la operación, falla sin devolver filas. Devuelve solo las columnas que la tubería usa, que son las únicas que el usuario del
-- certificado puede leer. La escritura del resumen es de otro procedimiento y de otro certificado (parte 33g-1c).
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_GetRetentionRun
    @TenantId uniqueidentifier,
    @RetentionRunId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL OR @RetentionRunId IS NULL
        THROW 52001, N'retention.usp_GetRetentionRun: el tenant y la corrida de la operación son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_GetRetentionRun: la sesión no tiene el contexto de tenant de la operación.', 1;

    SELECT r.Status, r.SummaryJson
    FROM compl.RetentionRun AS r
    WHERE r.TenantId = @TenantId AND r.Id = @RetentionRunId;
END;
