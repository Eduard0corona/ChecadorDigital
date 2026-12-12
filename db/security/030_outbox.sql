-- Permisos del esquema outbox (05 §4.4, §9.1; ADR-011). El esquema está exento de RLS y de la clasificación de table-classes.json (06 §4.2): sus tablas
-- guardan solo IDs y metadatos. Idempotente; las tablas las crea la migración de OutboxDbContext antes de db/security (06 §9.1), y sin ellas no se hace nada.
--   jornada_app_role (Api; el Worker es miembro): INSERT y SELECT de OutboxMessage (IOutbox escribe en la transacción del comando).
--   jornada_worker_role: UPDATE solo de las columnas de estado de OutboxMessage (el despachador) y SELECT, INSERT de InboxMessage (la idempotencia de los
--   consumidores). Nadie recibe DELETE: la limpieza de más de 7 días llega con su job.
IF OBJECT_ID(N'outbox.OutboxMessage', N'U') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON outbox.OutboxMessage TO jornada_app_role;
    GRANT UPDATE (ProcessedAtUtc, Attempts, AvailableAtUtc, LastError) ON outbox.OutboxMessage TO jornada_worker_role;
END;

IF OBJECT_ID(N'outbox.InboxMessage', N'U') IS NOT NULL
    GRANT SELECT, INSERT ON outbox.InboxMessage TO jornada_worker_role;
