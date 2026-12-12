-- Row-level security por tenant (05 §4.2, 06 §4.1, ADR-002). Idempotente: Jornada.DbMigrator lo aplica después de las migraciones, dentro de la
-- transacción de db/security, y regenera la política completa por introspección, así una tabla nueva con TenantId queda cubierta sin escribir SQL.
-- Predicado sin excepción para ningún principal: sin TenantId en SESSION_CONTEXT, las tablas de negocio no devuelven filas (falla cerrado).
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF SCHEMA_ID(N'Security') IS NULL EXEC (N'CREATE SCHEMA Security AUTHORIZATION dbo;');

-- 1) La política referencia la función con SCHEMABINDING: se elimina antes de alterar la función y se vuelve a crear al final.
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'TenantIsolation' AND schema_id = SCHEMA_ID(N'Security'))
    DROP SECURITY POLICY Security.TenantIsolation;

-- 2) Predicado: el CAST de un SESSION_CONTEXT ausente es NULL y la comparación no devuelve ninguna fila.
EXEC (N'CREATE OR ALTER FUNCTION Security.fn_TenantPredicate(@TenantId uniqueidentifier)
RETURNS TABLE WITH SCHEMABINDING
AS RETURN
    SELECT 1 AS Allowed
    WHERE @TenantId = CAST(SESSION_CONTEXT(N''TenantId'') AS uniqueidentifier);');

-- 3) Un filtro y tres bloqueos para TODA tabla con columna TenantId fuera de los esquemas exentos (06 §4.2; Security y retention son de la propia
--    seguridad). Una tabla de historia (temporal o de ledger) lleva solo el filtro: SQL Server no admite predicados de bloqueo sobre ella (error
--    33510) y tampoco admite DML directo sobre ella; su lectura sí se filtra (08 §4.7). Sin tablas que cubrir no se crea la política
--    (CREATE SECURITY POLICY exige al menos un predicado).
DECLARE @body nvarchar(max), @sep nvarchar(4) = N',' + NCHAR(10);
SELECT @body = STRING_AGG(CONVERT(nvarchar(max),
         N'ADD FILTER PREDICATE Security.fn_TenantPredicate(TenantId) ON ' + q.Obj
       + CASE WHEN q.IsHistory = 1 THEN N'' ELSE
           N', ADD BLOCK PREDICATE Security.fn_TenantPredicate(TenantId) ON ' + q.Obj + N' AFTER INSERT,'
         + N' ADD BLOCK PREDICATE Security.fn_TenantPredicate(TenantId) ON ' + q.Obj + N' AFTER UPDATE,'
         + N' ADD BLOCK PREDICATE Security.fn_TenantPredicate(TenantId) ON ' + q.Obj + N' BEFORE UPDATE' END),
       @sep)
FROM (
    SELECT QUOTENAME(s.name) + N'.' + QUOTENAME(t.name) AS Obj,
           CASE WHEN t.temporal_type = 1 OR t.ledger_type = 1 THEN 1 ELSE 0 END AS IsHistory
    FROM sys.tables t
    JOIN sys.schemas s ON s.schema_id = t.schema_id
    JOIN sys.columns c ON c.object_id = t.object_id AND c.name = N'TenantId'
    WHERE s.name NOT IN (N'plat', N'identity', N'outbox', N'hangfire', N'Security', N'retention')
      AND t.is_ms_shipped = 0
) AS q;

IF @body IS NOT NULL
BEGIN
    DECLARE @sql nvarchar(max) = N'CREATE SECURITY POLICY Security.TenantIsolation ' + NCHAR(10)
        + @body + NCHAR(10) + N'WITH (STATE = ON, SCHEMABINDING = ON);';
    EXEC sys.sp_executesql @sql;
END;

COMMIT TRANSACTION;
