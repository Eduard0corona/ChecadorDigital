-- Lo ya ejecutado de una medida de una solicitud ARCO sobre una categoría (06 §8, acceso de la tubería de datos personales, PA-021-19; ADR-IMP-015): la
-- ejecución real (nunca un simulacro) con sus totales y el SHA-256 de su salida, lo que la tubería devuelve en lugar de ejecutar la medida otra vez
-- (idempotencia). compl.ArcoCommandRun tiene RLS (06 §4.2), que aplica también al usuario del certificado; además el procedimiento coteja el contexto de
-- tenant y filtra por él. Sin contexto de tenant, o con uno distinto del de la operación, falla sin devolver filas. Devuelve solo las columnas que la
-- tubería usa, que son las únicas que el usuario del certificado puede leer. El registro de la ejecución es de otro procedimiento (parte 33g-1c).
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_FindArcoCommandRun
    @TenantId uniqueidentifier,
    @ArcoRequestId uniqueidentifier,
    @Measure varchar(32),
    @DataCategory varchar(32)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL OR @ArcoRequestId IS NULL OR @Measure IS NULL OR @DataCategory IS NULL
        THROW 52001, N'retention.usp_FindArcoCommandRun: el tenant, la solicitud, la medida y la categoría de la operación son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_FindArcoCommandRun: la sesión no tiene el contexto de tenant de la operación.', 1;

    SELECT c.ItemCount, c.HeldCount, c.OutputSha256
    FROM compl.ArcoCommandRun AS c
    WHERE c.TenantId = @TenantId AND c.ArcoRequestId = @ArcoRequestId AND c.Measure = @Measure AND c.DataCategory = @DataCategory AND c.IsDryRun = 0;
END;
