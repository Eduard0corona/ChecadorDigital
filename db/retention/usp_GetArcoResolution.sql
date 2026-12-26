-- La solicitud ARCO de la operación y su resolución autorizada (06 §8, acceso de la tubería de datos personales, PA-021-19; ADR-IMP-015): el estado y el
-- titular de la solicitud, y la forma canónica de la resolución con su SHA-256, lo que la tubería coteja antes de ejecutar una medida. Una fila por
-- solicitud; las columnas de la resolución son NULL mientras no la tenga. compl.ArcoRequest y compl.ArcoResolution tienen RLS (06 §4.2), que aplica
-- también al usuario del certificado; además el procedimiento coteja el contexto de tenant y filtra por él. Sin contexto de tenant, o con uno distinto
-- del de la operación, falla sin devolver filas. Devuelve solo las columnas que la tubería usa, que son las únicas que el usuario del certificado puede leer.
-- Un solo lote: CREATE OR ALTER debe ser su primera instrucción. Cambiarlo borra su firma; el DbMigrator lo vuelve a firmar y verifica la firma.
CREATE OR ALTER PROCEDURE retention.usp_GetArcoResolution
    @TenantId uniqueidentifier,
    @ArcoRequestId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TenantId IS NULL OR @ArcoRequestId IS NULL
        THROW 52001, N'retention.usp_GetArcoResolution: el tenant y la solicitud de la operación son obligatorios.', 1;

    DECLARE @context uniqueidentifier = TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
    IF @context IS NULL OR @context <> @TenantId
        THROW 52000, N'retention.usp_GetArcoResolution: la sesión no tiene el contexto de tenant de la operación.', 1;

    SELECT r.Status, r.SubjectEmployeeId, s.ResolutionSha256, s.CanonicalJson
    FROM compl.ArcoRequest AS r
    LEFT JOIN compl.ArcoResolution AS s ON s.TenantId = r.TenantId AND s.ArcoRequestId = r.Id
    WHERE r.TenantId = @TenantId AND r.Id = @ArcoRequestId;
END;
