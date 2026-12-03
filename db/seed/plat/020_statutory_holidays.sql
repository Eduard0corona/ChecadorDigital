-- Días de descanso obligatorio del art. 74 de 2026 a 2030 (BLK-F1-001; RN-048, 01 §5.4, 06 ENT-StatutoryHoliday y §9.2), del set LFT-2026-05. Como la semilla
-- del set: los inserta si el set todavía no tiene días y, si los tiene, solo comprueba que son estos (un cambio es un set nuevo; de cada año, clave y entidad
-- cuentan los días del set publicado al último). Las fechas salen de las reglas holiday.* del set (una prueba de integración lo comprueba año por año); las
-- jornadas electorales federales ordinarias (dom 6-jun-2027 y dom 2-jun-2030) se publican con IsElection = 1, activables por quien labore ese día, y deben
-- verificarse con el INE; las locales se cargan por entidad cuando se publiquen. Los años siguientes los publica la plataforma (BLK-F1-001 parte 1b).
SET XACT_ABORT ON;

-- Sin el esquema del catálogo (una base sin la migración de plat) no se hace nada.
IF OBJECT_ID(N'plat.StatutoryHoliday', N'U') IS NULL RETURN;

DECLARE @SetId uniqueidentifier = (SELECT Id FROM plat.RegulatoryParameterSet WHERE Code = 'LFT-2026-05');
DECLARE @Seed TABLE (
    HolidayDate date NOT NULL,
    [Key] varchar(48) COLLATE Latin1_General_100_BIN2 NOT NULL,
    LegalBasis nvarchar(200) NOT NULL,
    IsElection bit NOT NULL);

INSERT INTO @Seed (HolidayDate, [Key], LegalBasis, IsElection) VALUES
        ('2026-01-01', 'holiday.new_year', N'LFT 74 fr. I', 0),
        ('2026-02-02', 'holiday.constitution', N'LFT 74 fr. II', 0),
        ('2026-03-16', 'holiday.benito_juarez', N'LFT 74 fr. III', 0),
        ('2026-05-01', 'holiday.labor_day', N'LFT 74 fr. IV', 0),
        ('2026-09-16', 'holiday.independence', N'LFT 74 fr. V', 0),
        ('2026-11-16', 'holiday.revolution', N'LFT 74 fr. VI', 0),
        ('2026-12-25', 'holiday.christmas', N'LFT 74 fr. VIII', 0),
        ('2027-01-01', 'holiday.new_year', N'LFT 74 fr. I', 0),
        ('2027-02-01', 'holiday.constitution', N'LFT 74 fr. II', 0),
        ('2027-03-15', 'holiday.benito_juarez', N'LFT 74 fr. III', 0),
        ('2027-05-01', 'holiday.labor_day', N'LFT 74 fr. IV', 0),
        ('2027-06-06', 'holiday.election', N'LFT 74 fr. IX; elección federal ordinaria (verificar con el INE)', 1),
        ('2027-09-16', 'holiday.independence', N'LFT 74 fr. V', 0),
        ('2027-11-15', 'holiday.revolution', N'LFT 74 fr. VI', 0),
        ('2027-12-25', 'holiday.christmas', N'LFT 74 fr. VIII', 0),
        ('2028-01-01', 'holiday.new_year', N'LFT 74 fr. I', 0),
        ('2028-02-07', 'holiday.constitution', N'LFT 74 fr. II', 0),
        ('2028-03-20', 'holiday.benito_juarez', N'LFT 74 fr. III', 0),
        ('2028-05-01', 'holiday.labor_day', N'LFT 74 fr. IV', 0),
        ('2028-09-16', 'holiday.independence', N'LFT 74 fr. V', 0),
        ('2028-11-20', 'holiday.revolution', N'LFT 74 fr. VI', 0),
        ('2028-12-25', 'holiday.christmas', N'LFT 74 fr. VIII', 0),
        ('2029-01-01', 'holiday.new_year', N'LFT 74 fr. I', 0),
        ('2029-02-05', 'holiday.constitution', N'LFT 74 fr. II', 0),
        ('2029-03-19', 'holiday.benito_juarez', N'LFT 74 fr. III', 0),
        ('2029-05-01', 'holiday.labor_day', N'LFT 74 fr. IV', 0),
        ('2029-09-16', 'holiday.independence', N'LFT 74 fr. V', 0),
        ('2029-11-19', 'holiday.revolution', N'LFT 74 fr. VI', 0),
        ('2029-12-25', 'holiday.christmas', N'LFT 74 fr. VIII', 0),
        ('2030-01-01', 'holiday.new_year', N'LFT 74 fr. I', 0),
        ('2030-02-04', 'holiday.constitution', N'LFT 74 fr. II', 0),
        ('2030-03-18', 'holiday.benito_juarez', N'LFT 74 fr. III', 0),
        ('2030-05-01', 'holiday.labor_day', N'LFT 74 fr. IV', 0),
        ('2030-06-02', 'holiday.election', N'LFT 74 fr. IX; elección federal ordinaria (verificar con el INE)', 1),
        ('2030-09-16', 'holiday.independence', N'LFT 74 fr. V', 0),
        ('2030-10-01', 'holiday.executive_transfer', N'LFT 74 fr. VII', 0),
        ('2030-11-18', 'holiday.revolution', N'LFT 74 fr. VI', 0),
        ('2030-12-25', 'holiday.christmas', N'LFT 74 fr. VIII', 0);

IF EXISTS (SELECT 1 FROM plat.StatutoryHoliday WHERE ParameterSetId = @SetId)
BEGIN
    IF EXISTS (SELECT HolidayDate, [Key], IsElection, LegalBasis FROM @Seed
               EXCEPT SELECT HolidayDate, [Key], IsElection, LegalBasis FROM plat.StatutoryHoliday WHERE ParameterSetId = @SetId AND Scope = 'National' AND StateCode IS NULL)
       OR EXISTS (SELECT HolidayDate, [Key], IsElection, LegalBasis FROM plat.StatutoryHoliday WHERE ParameterSetId = @SetId
                  EXCEPT SELECT HolidayDate, [Key], IsElection, LegalBasis FROM @Seed)
        THROW 50002, N'Los días de descanso del set LFT-2026-05 ya están publicados y no coinciden con su semilla: un cambio es un set nuevo (RN-222).', 1;

    RETURN;
END;

INSERT INTO plat.StatutoryHoliday (Id, HolidayDate, [Key], Scope, StateCode, IsElection, LegalBasis, ParameterSetId)
SELECT NEWID(), HolidayDate, [Key], 'National', NULL, IsElection, LegalBasis, @SetId FROM @Seed;
