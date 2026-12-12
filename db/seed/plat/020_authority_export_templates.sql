-- Plantilla del formato propio de la exportación para la autoridad (BLK-F1-029 parte 29c; RN-242, RF-AUT-006; 06 §9.2: "plantilla de autoridad
-- JORNADA-PROPIA v1 (authority_export_format = null)"). Con authority_export_format = null, la exportación se genera con esta plantilla; una plantilla
-- de la STPS se publica después sin desplegar código. Idempotente por (Code, Version) (06 §9.1): crea la versión si no existe (como borrador, y la
-- publica: el trigger de 060_platform.sql solo deja nacer borradores) y, si existe, nunca escribe en ella: solo comprueba que sigue siendo lo que se
-- publicó, exacto (SHA-256 del texto). Si esta semilla cambia después de publicarse, el despliegue falla, porque cambiar la plantilla es una versión nueva.
--   * Tres archivos CSV (UTF-8 con BOM, 05 §11.4): jornadas, marcajes y trabajadores (incluidos los dados de baja, RF-AUT-001 CA1), con encabezados en
--     español y los campos del vocabulario de Platform.Contracts/Exports/ExportVocabulary.cs. Una prueba unitaria la lee con el lector de plantillas.
--   * SUPUESTO: vigente desde 1970-01-01, como los parámetros sin fecha de la semilla del catálogo, y unida al set LFT-2026-05, el que la declara con
--     authority_export_format = null.
--   * SUPUESTO: la latitud y la longitud van como columnas que quedan vacías salvo que la solicitud las incluya con justificación (PRV-035,
--     RF-AUT-002 CA2), para que el archivo tenga la misma forma con o sin ellas.
SET XACT_ABORT ON;

-- Sin el esquema del catálogo (una base sin la migración de plat) no se hace nada.
IF OBJECT_ID(N'plat.AuthorityExportTemplate', N'U') IS NULL RETURN;

DECLARE @Code varchar(64) = 'JORNADA-PROPIA';
DECLARE @Version int = 1;
DECLARE @ValidFrom date = '1970-01-01';
DECLARE @SetCode varchar(64) = 'LFT-2026-05';
DECLARE @Definition nvarchar(max) = N'{
  "schema": "jornada-export-template/v1",
  "files": [
    {
      "name": "jornadas", "dataset": "workdays", "format": "csv",
      "columns": [
        {"field": "employer.legalName", "header": "Razón social"},
        {"field": "employer.rfc", "header": "RFC del patrón"},
        {"field": "employer.registrationNumber", "header": "Registro patronal"},
        {"field": "workSite.code", "header": "Clave del centro de trabajo"},
        {"field": "workSite.name", "header": "Centro de trabajo"},
        {"field": "employee.number", "header": "Número de trabajador"},
        {"field": "employee.name", "header": "Nombre del trabajador"},
        {"field": "workday.date", "header": "Fecha de la jornada"},
        {"field": "workday.referenceTimeZone", "header": "Zona horaria de referencia"},
        {"field": "workday.start", "header": "Inicio (hora de referencia)"},
        {"field": "workday.end", "header": "Fin (hora de referencia)"},
        {"field": "workday.startLocal", "header": "Inicio (hora local)"},
        {"field": "workday.endLocal", "header": "Fin (hora local)"},
        {"field": "workday.workMode", "header": "Modalidad"},
        {"field": "workday.dayKind", "header": "Tipo de día"},
        {"field": "workday.scheduledMinutes", "header": "Minutos programados"},
        {"field": "workday.effectiveMinutes", "header": "Minutos efectivos"},
        {"field": "workday.computableBreakMinutes", "header": "Minutos de pausa computable"},
        {"field": "workday.nonComputableBreakMinutes", "header": "Minutos de pausa no computable"},
        {"field": "workday.ordinaryMinutes", "header": "Minutos ordinarios"},
        {"field": "workday.excessOverAgreedMinutes", "header": "Minutos sobre la jornada pactada"},
        {"field": "workday.excessOverLegalMinutes", "header": "Minutos sobre el máximo legal"},
        {"field": "workday.restDayWorkMinutes", "header": "Minutos en día de descanso"},
        {"field": "workday.holidayWorkMinutes", "header": "Minutos en día de descanso obligatorio"},
        {"field": "workday.flags", "header": "Señales"},
        {"field": "workday.exempt", "header": "Exento", "format": "si-no"},
        {"field": "workday.noAgreement", "header": "Sin convenio aceptado", "format": "si-no"}
      ]
    },
    {
      "name": "marcajes", "dataset": "punches", "format": "csv",
      "columns": [
        {"field": "employer.rfc", "header": "RFC del patrón"},
        {"field": "employer.registrationNumber", "header": "Registro patronal"},
        {"field": "workSite.code", "header": "Clave del centro de trabajo"},
        {"field": "employee.number", "header": "Número de trabajador"},
        {"field": "employee.name", "header": "Nombre del trabajador"},
        {"field": "punch.folio", "header": "Folio"},
        {"field": "punch.workdayDate", "header": "Fecha de la jornada"},
        {"field": "punch.type", "header": "Tipo de marcaje"},
        {"field": "punch.breakType", "header": "Tipo de pausa"},
        {"field": "punch.at", "header": "Hora (de referencia)"},
        {"field": "punch.atLocal", "header": "Hora (local de la captura)"},
        {"field": "punch.captureTimeZone", "header": "Zona horaria de la captura"},
        {"field": "punch.timeSource", "header": "Fuente de la hora"},
        {"field": "punch.timeEvidenceStatus", "header": "Estado de la evidencia de la hora"},
        {"field": "punch.deviceClock", "header": "Hora declarada por el dispositivo"},
        {"field": "punch.capturedOffline", "header": "Capturado sin conexión", "format": "si-no"},
        {"field": "punch.receivedAt", "header": "Recibido por el servidor"},
        {"field": "punch.channel", "header": "Canal"},
        {"field": "punch.verificationOutcome", "header": "Resultado de la verificación"},
        {"field": "punch.status", "header": "Estado"},
        {"field": "punch.corrected", "header": "Corregido", "format": "si-no"},
        {"field": "punch.disputed", "header": "En disputa", "format": "si-no"},
        {"field": "punch.municipalityCode", "header": "Municipio (clave INEGI)"},
        {"field": "punch.geofenceResult", "header": "Resultado de la geocerca"},
        {"field": "punch.latitude", "header": "Latitud"},
        {"field": "punch.longitude", "header": "Longitud"}
      ]
    },
    {
      "name": "trabajadores", "dataset": "employees", "format": "csv",
      "columns": [
        {"field": "employer.legalName", "header": "Razón social"},
        {"field": "employer.rfc", "header": "RFC del patrón"},
        {"field": "employer.registrationNumber", "header": "Registro patronal"},
        {"field": "workSite.code", "header": "Clave del centro de trabajo"},
        {"field": "workSite.name", "header": "Centro de trabajo"},
        {"field": "employee.number", "header": "Número de trabajador"},
        {"field": "employee.name", "header": "Nombre del trabajador"},
        {"field": "employment.start", "header": "Inicio de la relación laboral"},
        {"field": "employment.end", "header": "Fin de la relación laboral"},
        {"field": "assignment.start", "header": "Inicio de la adscripción"},
        {"field": "assignment.end", "header": "Fin de la adscripción"}
      ]
    }
  ]
}';

IF EXISTS (SELECT 1 FROM plat.AuthorityExportTemplate WHERE Code = @Code AND Version = @Version)
BEGIN
    -- Publicada o ya retirada (la plataforma puede retirarla al publicar otra versión), pero siempre lo mismo que se sembró.
    IF NOT EXISTS (SELECT 1
                   FROM plat.AuthorityExportTemplate AS template
                   JOIN plat.RegulatoryParameterSet AS parameterSet ON parameterSet.Id = template.ParameterSetId
                   WHERE template.Code = @Code AND template.Version = @Version
                     AND HASHBYTES('SHA2_256', template.DefinitionJson) = HASHBYTES('SHA2_256', @Definition)
                     AND template.ValidFrom = @ValidFrom AND template.ValidTo IS NULL
                     AND template.Status IN ('Published', 'Retired')
                     AND parameterSet.Code = @SetCode)
        THROW 50003, N'La plantilla JORNADA-PROPIA v1 ya existe y no coincide con su semilla: un cambio de la plantilla es una versión nueva (RN-242).', 1;

    RETURN;
END;

DECLARE @SetId uniqueidentifier = (SELECT Id FROM plat.RegulatoryParameterSet WHERE Code = @SetCode AND Status = 'Published');
IF @SetId IS NULL
    THROW 50004, N'La plantilla JORNADA-PROPIA v1 necesita el set LFT-2026-05 publicado (db/seed/plat/010_lft_2026_05.sql corre antes).', 1;

DECLARE @Id uniqueidentifier = NEWID();
INSERT INTO plat.AuthorityExportTemplate (Id, Code, Version, DefinitionJson, ValidFrom, ValidTo, Status, ParameterSetId)
VALUES (@Id, @Code, @Version, @Definition, @ValidFrom, NULL, 'Draft', @SetId);
UPDATE plat.AuthorityExportTemplate SET Status = 'Published' WHERE Id = @Id;
