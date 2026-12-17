-- Un código de emparejamiento de kiosco se canjea una sola vez (06 ENT-KioskPairingCode: «10 min, un uso»; BLK-F1-024 parte 24b, MINOR de la revisión de
-- #396). La tabla es Suppressible en table-classes.json: jornada_app_role (y jornada_worker_role, su miembro) la inserta y actualiza solo UsedAtUtc, el
-- canje; el rol de retención la borra (R-OPS 7 días). Un permiso de columna no distingue el primer canje de reescribir uno hecho, así que la base, y no
-- solo el UPDATE … WHERE UsedAtUtc IS NULL del canje (24c), sostiene el «un uso»:
--   * una vez escrito, UsedAtUtc no cambia a otro instante ni vuelve a NULL (51006), para nadie, el dueño de la base incluido, como los triggers de
--     060_platform.sql. Cambiar el Id de un código canjeado cuenta como quitarle el canje (su Id ya no tiene ese instante);
--   * el primer canje (de NULL a un instante dentro de la vida del código, CK_KioskPairingCode_UsedAtUtc) pasa, y escribir el mismo instante no cambia
--     nada y también pasa;
--   * el DELETE no se mira: la retención borra los códigos que ya no se pueden canjear.
-- Idempotente; la tabla la crea la migración de OrganizationDbContext antes de db/security (06 §9.1), y sin ella no se hace nada. EF declara el trigger
-- (HasTrigger) para guardar sin OUTPUT, que SQL Server rechaza en una tabla con triggers.
IF OBJECT_ID(N'org.KioskPairingCode', N'U') IS NOT NULL
BEGIN
    EXEC (N'CREATE OR ALTER TRIGGER org.TR_KioskPairingCode_SingleUse ON org.KioskPairingCode AFTER UPDATE AS
BEGIN
    SET NOCOUNT ON;
    -- Una fila ya canjeada cuya fila nueva con el mismo Id no tiene el mismo instante: otro instante, NULL o ninguna fila con ese Id.
    IF EXISTS (SELECT 1
               FROM deleted AS d
               LEFT JOIN inserted AS i ON i.Id = d.Id
               WHERE d.UsedAtUtc IS NOT NULL
                 AND (i.UsedAtUtc IS NULL OR i.UsedAtUtc <> d.UsedAtUtc))
        THROW 51006, N''Un código de emparejamiento de kiosco se canjea una sola vez: su UsedAtUtc no cambia ni vuelve a NULL una vez escrito (06 ENT-KioskPairingCode).'', 1;
END;');
END;
