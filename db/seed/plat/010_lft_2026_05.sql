-- Catálogo normativo inicial (BLK-F1-001; 01 §5, 06 ENT-RegulatoryParameterSet y ENT-RegulatoryParameter, 06 §9.2): el set LFT-2026-05 con cada fila de 01 §5
-- transcrita literalmente. Idempotente por ParameterSet.Code (06 §9.1): crea el set entero si no existe y, si existe, solo comprueba que sigue siendo lo que se
-- publicó. Nunca escribe en un set publicado: si esta semilla cambia después de publicarse, el despliegue falla, porque corregir el catálogo es un set nuevo con
-- otro código (RN-222, reproducibilidad).
--   * Vigencia [ValidFrom, ValidTo) de RN-222: el "Hasta" inclusivo de 01 §5 se guarda como el día siguiente (48 h hasta 2026-12-31 -> ValidTo 2027-01-01).
--   * SUPUESTO: "—" en "Desde" (vigente desde su fundamento) se guarda como 1970-01-01, antes de cualquier fecha que maneje el producto.
--   * SUPUESTO: el set se publica sin aprobadores: su aprobación es la revisión del dueño en el PR del bloque (G2) y el registro de aprobaciones del paquete
--     normativo. La doble aprobación de plataforma (RN-222, RF-PLT-008 CA2) aplica a todo set que se cree después (BLK-F1-001 parte 1b).
--   * Las reglas de festivos del art. 74 (01 §5.4) son filas holiday.* con su regla en JSON (RN-048); las fechas, en 020_statutory_holidays.sql.
-- Generado desde la tabla de 01 §5; una prueba de integración comprueba las claves que el producto usa (TST-079) y los festivos contra sus reglas.
SET XACT_ABORT ON;

-- Sin el esquema del catálogo (una base sin la migración de plat) no se hace nada.
IF OBJECT_ID(N'plat.RegulatoryParameter', N'U') IS NULL RETURN;

DECLARE @SetCode varchar(64) = 'LFT-2026-05';
DECLARE @Seed TABLE (
    [Key] varchar(96) COLLATE Latin1_General_100_BIN2 NOT NULL,
    ValueJson nvarchar(max) NOT NULL,
    ValidFrom date NOT NULL,
    ValidTo date NULL,
    [Level] varchar(1) COLLATE Latin1_General_100_BIN2 NOT NULL,
    ImprovementDirection varchar(8) COLLATE Latin1_General_100_BIN2 NULL,
    LegalBasis nvarchar(200) NOT NULL,
    SourceRef nvarchar(400) NOT NULL);

INSERT INTO @Seed ([Key], ValueJson, ValidFrom, ValidTo, [Level], ImprovementDirection, LegalBasis, SourceRef) VALUES
        (N'weekly_max_ordinary_hours', N'48', '2026-01-01', '2027-01-01', 'M', N'Lower', N'LFT 59; T2', N'01 §5.1'),
        (N'weekly_max_ordinary_hours', N'46', '2027-01-01', '2028-01-01', 'M', N'Lower', N'LFT 59; T2', N'01 §5.1'),
        (N'weekly_max_ordinary_hours', N'44', '2028-01-01', '2029-01-01', 'M', N'Lower', N'LFT 59; T2', N'01 §5.1'),
        (N'weekly_max_ordinary_hours', N'42', '2029-01-01', '2030-01-01', 'M', N'Lower', N'LFT 59; T2', N'01 §5.1'),
        (N'weekly_max_ordinary_hours', N'40', '2030-01-01', NULL, 'M', N'Lower', N'LFT 59; T2', N'01 §5.1'),
        (N'daily_max_hours.day', N'8', '1970-01-01', NULL, 'M', N'Lower', N'LFT 61', N'01 §5.1'),
        (N'daily_max_hours.night', N'7', '1970-01-01', NULL, 'M', N'Lower', N'LFT 61', N'01 §5.1'),
        (N'daily_max_hours.mixed', N'7.5', '1970-01-01', NULL, 'M', N'Lower', N'LFT 61', N'01 §5.1'),
        (N'shift_window.day', N'{"from":"06:00","to":"20:00"}', '1970-01-01', NULL, 'F', NULL, N'LFT 60', N'01 §5.1'),
        (N'shift_window.night', N'{"from":"20:00","to":"06:00"}', '1970-01-01', NULL, 'F', NULL, N'LFT 60', N'01 §5.1'),
        (N'mixed_night_threshold_hours', N'3.5', '1970-01-01', NULL, 'F', NULL, N'LFT 60', N'01 §5.1'),
        (N'max_total_daily_hours', N'12', '2026-05-01', NULL, 'F', NULL, N'LFT 68', N'01 §5.1'),
        (N'min_break_continuous_shift_minutes', N'30', '1970-01-01', NULL, 'M', N'Higher', N'LFT 63', N'01 §5.1'),
        (N'break_counts_if_cannot_leave', N'true', '1970-01-01', NULL, 'F', NULL, N'LFT 64', N'01 §5.1'),
        (N'weekly_rest_days_per_6_worked', N'1', '1970-01-01', NULL, 'M', N'Higher', N'LFT 69', N'01 §5.1'),
        (N'sunday_premium_min_pct', N'25', '1970-01-01', NULL, 'M', N'Higher', N'LFT 71', N'01 §5.1'),
        (N'rest_day_work_additional_multiplier', N'2.0', '1970-01-01', NULL, 'M', N'Higher', N'LFT 73', N'01 §5.1'),
        (N'holiday_work_additional_multiplier', N'2.0', '1970-01-01', NULL, 'M', N'Higher', N'LFT 75', N'01 §5.1'),
        (N'overtime_double_weekly_cap_hours', N'9', '2026-01-01', '2027-01-01', 'F', N'Lower', N'LFT 66; T4', N'01 §5.1'),
        (N'overtime_double_weekly_cap_hours', N'9', '2027-01-01', '2028-01-01', 'F', N'Lower', N'LFT 66; T4', N'01 §5.1'),
        (N'overtime_double_weekly_cap_hours', N'10', '2028-01-01', '2029-01-01', 'F', N'Lower', N'LFT 66; T4', N'01 §5.1'),
        (N'overtime_double_weekly_cap_hours', N'11', '2029-01-01', '2030-01-01', 'F', N'Lower', N'LFT 66; T4', N'01 §5.1'),
        (N'overtime_double_weekly_cap_hours', N'12', '2030-01-01', NULL, 'F', N'Lower', N'LFT 66; T4', N'01 §5.1'),
        (N'overtime_max_hours_per_day', N'3', '1970-01-01', '2026-05-01', 'F', NULL, N'LFT 66 (texto anterior)', N'01 §5.1'),
        (N'overtime_max_hours_per_day', N'4', '2026-05-01', NULL, 'F', NULL, N'LFT 66', N'01 §5.1'),
        (N'overtime_max_days_per_week', N'3', '1970-01-01', '2026-05-01', 'F', NULL, N'LFT 66 (texto anterior)', N'01 §5.1'),
        (N'overtime_max_days_per_week', N'4', '2026-05-01', NULL, 'F', NULL, N'LFT 66', N'01 §5.1'),
        (N'overtime_triple_weekly_cap_hours', N'null', '1970-01-01', '2026-05-01', 'F', N'Lower', N'LFT 68 (texto anterior)', N'01 §5.1'),
        (N'overtime_triple_weekly_cap_hours', N'4', '2026-05-01', NULL, 'F', N'Lower', N'LFT 68', N'01 §5.1'),
        (N'overtime_double_additional_pct', N'100', '1970-01-01', NULL, 'M', N'Higher', N'LFT 66', N'01 §5.1'),
        (N'overtime_triple_additional_pct', N'200', '1970-01-01', NULL, 'M', N'Higher', N'LFT 68', N'01 §5.1'),
        (N'emergency_extension_pay_multiplier', N'1.0', '1970-01-01', NULL, 'M', N'Higher', N'LFT 65, 67', N'01 §5.1'),
        (N'overtime_aggregation', N'{"period":"weekly","payBy":"fullHour","keepMinutes":true}', '1970-01-01', NULL, 'F', NULL, N'CT 107/2018', N'01 §5.1'),
        (N'overtime_burden_threshold_weekly_hours', N'9', '1970-01-01', NULL, 'I', NULL, N'LFT 784 fr. VIII', N'01 §5.1'),
        (N'minors_overtime_allowed', N'false', '1970-01-01', NULL, 'F', NULL, N'LFT 5 fr. IV, 178', N'01 §5.1'),
        (N'minors_u16_daily_max_hours', N'6', '1970-01-01', NULL, 'F', NULL, N'LFT 177', N'01 §5.1'),
        (N'minors_u16_max_period_hours', N'3', '1970-01-01', NULL, 'F', NULL, N'LFT 177', N'01 §5.1'),
        (N'minors_u16_min_rest_hours', N'1', '1970-01-01', NULL, 'F', NULL, N'LFT 177', N'01 §5.1'),
        (N'minors_sunday_holiday_work_allowed', N'false', '1970-01-01', NULL, 'F', NULL, N'LFT 178', N'01 §5.1'),
        (N'week_start_day', N'"Monday"', '1970-01-01', NULL, 'M', N'None', N'SUPUESTO (01 §5.1)', N'01 §5.1'),
        (N'week_crossing_rule', N'"most_favorable"', '1970-01-01', NULL, 'M', N'None', N'LFT 18; SUPUESTO (01 §5.1)', N'01 §5.1'),
        (N'vacation_days_by_seniority', N'{"1":12,"2":14,"3":16,"4":18,"5":20,"6-10":22,"11-15":24,"16-20":26,"21-25":28,"26-30":30,"31-35":32,"thereafter":{"everyYears":5,"addDays":2}}', '2023-01-01', NULL, 'M', N'Higher', N'LFT 76', N'01 §5.2'),
        (N'vacation_min_days_minors_u18', N'18', '1970-01-01', NULL, 'M', N'Higher', N'LFT 179', N'01 §5.2'),
        (N'vacation_min_continuous_days', N'12', '2023-01-01', NULL, 'M', N'Higher', N'LFT 78', N'01 §5.2'),
        (N'vacation_grant_window_months', N'6', '1970-01-01', NULL, 'M', N'Lower', N'LFT 81', N'01 §5.2'),
        (N'vacation_premium_min_pct', N'25', '1970-01-01', NULL, 'M', N'Higher', N'LFT 80', N'01 §5.2'),
        (N'vacation_annual_certificate_required', N'true', '1970-01-01', NULL, 'F', NULL, N'LFT 81', N'01 §5.2'),
        (N'labor_claim_prescription_years', N'1', '1970-01-01', NULL, 'I', NULL, N'LFT 516', N'01 §5.2'),
        (N'maternity_weeks.prenatal', N'6', '1970-01-01', NULL, 'M', N'Higher', N'LFT 170 fr. II', N'01 §5.2'),
        (N'maternity_weeks.postnatal', N'6', '1970-01-01', NULL, 'M', N'Higher', N'LFT 170 fr. II', N'01 §5.2'),
        (N'maternity_transferable_prenatal_weeks_max', N'4', '1970-01-01', NULL, 'F', NULL, N'LFT 170 fr. II', N'01 §5.2'),
        (N'maternity_postnatal_extended_weeks_max', N'8', '1970-01-01', NULL, 'M', N'Higher', N'LFT 170 fr. II', N'01 §5.2'),
        (N'maternity_extension_pay', N'{"payPct":50,"maxDays":60}', '1970-01-01', NULL, 'M', N'None', N'LFT 170 fr. V', N'01 §5.2'),
        (N'adoption_maternal_leave_weeks', N'6', '1970-01-01', NULL, 'M', N'Higher', N'LFT 170 fr. II Bis', N'01 §5.2'),
        (N'paternity_leave_working_days', N'5', '1970-01-01', NULL, 'M', N'Higher', N'LFT 132 fr. XXVII Bis', N'01 §5.2'),
        (N'lactation_max_months', N'6', '1970-01-01', NULL, 'M', N'Higher', N'LFT 170 fr. IV', N'01 §5.2'),
        (N'lactation_mode', N'{"options":[{"breaks":2,"minutesEach":30},{"shortenWorkdayMinutes":60}]}', '1970-01-01', NULL, 'M', N'None', N'LFT 170 fr. IV', N'01 §5.2'),
        (N'oncology_leave', N'{"maxDaysPerLeave":28,"maxDaysIn3Years":364,"childUnderAge":16,"imssSubsidyPct":60}', '1970-01-01', NULL, 'I', NULL, N'LSS 140 Bis; LFT 170 Bis', N'01 §5.2'),
        (N'imss_subsidy.general_illness', N'{"pct":60,"fromDay":4}', '1970-01-01', NULL, 'I', NULL, N'LSS [F25]', N'01 §5.2'),
        (N'imss_subsidy.work_risk', N'{"pct":100,"fromDay":1}', '1970-01-01', NULL, 'I', NULL, N'LSS [F25]', N'01 §5.2'),
        (N'imss_subsidy.maternity', N'{"pct":100,"daysBefore":42,"daysAfter":42,"minWeeksContributedIn12Months":30}', '1970-01-01', NULL, 'I', NULL, N'LSS [F25]', N'01 §5.2'),
        (N'unjustified_absence_rescission_threshold', N'{"moreThanAbsences":3,"withinDays":30}', '1970-01-01', NULL, 'F', NULL, N'LFT 47 fr. X', N'01 §5.2'),
        (N'disciplinary_suspension_max_days', N'8', '1970-01-01', NULL, 'F', NULL, N'LFT 423 fr. X', N'01 §5.2'),
        (N'worker_fines_allowed', N'false', '1970-01-01', NULL, 'F', NULL, N'LFT 107', N'01 §5.2'),
        (N'punctuality_policy', N'{"hasLegalValue":false,"companyPolicyTiedTo":"RIT"}', '1970-01-01', NULL, 'M', N'None', N'LFT 422–425', N'01 §5.2'),
        (N'telework_threshold_pct', N'{"greaterThan":40}', '1970-01-01', NULL, 'F', NULL, N'LFT 330-A', N'01 §5.2'),
        (N'telework_camera_mic_supervision', N'"extraordinary_or_by_nature_of_the_job"', '1970-01-01', NULL, 'F', NULL, N'LFT 330-I', N'01 §5.2'),
        (N'retention_min_labor', N'{"lastYearOfRelationship":true,"yearsAfterTermination":1}', '1970-01-01', NULL, 'F', NULL, N'LFT 804', N'01 §5.2'),
        (N'retention_default_years', N'5', '1970-01-01', NULL, 'M', N'Higher', N'LSS 15 fr. II; D17', N'01 §5.2'),
        (N'nom151_certificate_validity_years', N'{"atLeast":10,"renewable":true}', '1970-01-01', NULL, 'I', NULL, N'NOM-151', N'01 §5.2'),
        (N'fine_registration_uma', N'{"min":250,"max":5000,"perAffectedWorker":true}', '2026-05-01', NULL, 'I', NULL, N'LFT 994 fr. IV Bis; 992', N'01 §5.3'),
        (N'fine_hours_rest_vacation_uma', N'{"min":50,"max":250}', '1970-01-01', NULL, 'I', NULL, N'LFT 994 fr. I', N'01 §5.3'),
        (N'fine_residual_uma', N'{"min":50,"max":5000}', '1970-01-01', NULL, 'I', NULL, N'LFT 1002', N'01 §5.3'),
        (N'fine_inspection_refusal_uma', N'{"min":250,"max":5000}', '1970-01-01', NULL, 'I', NULL, N'LFT 1004-A', N'01 §5.3'),
        (N'fine_reincidence_multiplier', N'{"multiplier":2,"samePreceptWithinYears":2}', '1970-01-01', NULL, 'I', NULL, N'LFT 992', N'01 §5.3'),
        (N'uma_daily_mxn', N'117.31', '2026-02-01', '2027-02-01', 'I', NULL, N'INEGI, DOF 9-ene-2026 [F19]', N'01 §5.3'),
        (N'stps_rules_version', N'null', '1970-01-01', NULL, 'S', NULL, N'LFT 132 fr. XXXIV; T5', N'01 §5.3'),
        (N'registration_mandatory_from', N'"2027-01-01"', '1970-01-01', NULL, 'S', NULL, N'T5; SUPUESTO', N'01 §5.3'),
        (N'registration_size_band_schedule', N'null', '1970-01-01', NULL, 'S', NULL, N'[F9][F10]', N'01 §5.3'),
        (N'registration_exemptions', N'null', '1970-01-01', NULL, 'S', NULL, N'LFT 132 fr. XXXIV 2º párr.', N'01 §5.3'),
        (N'registration_min_fields', N'["start","end"]', '2026-05-01', NULL, 'S', NULL, N'LFT 132 fr. XXXIV', N'01 §5.3'),
        (N'registration_grace_period_days', N'null', '1970-01-01', NULL, 'S', NULL, N'[F12] (no verificado)', N'01 §5.3'),
        (N'authority_export_format', N'null', '1970-01-01', NULL, 'S', NULL, N'LFT 132 fr. XXXIV', N'01 §5.3'),
        (N'holiday.new_year', N'{"rule":"Fixed","month":1,"day":1}', '1970-01-01', NULL, 'F', NULL, N'LFT 74 fr. I', N'01 §5.4'),
        (N'holiday.constitution', N'{"rule":"NthWeekday","month":2,"weekday":"Monday","n":1}', '1970-01-01', NULL, 'F', NULL, N'LFT 74 fr. II', N'01 §5.4'),
        (N'holiday.benito_juarez', N'{"rule":"NthWeekday","month":3,"weekday":"Monday","n":3}', '1970-01-01', NULL, 'F', NULL, N'LFT 74 fr. III', N'01 §5.4'),
        (N'holiday.labor_day', N'{"rule":"Fixed","month":5,"day":1}', '1970-01-01', NULL, 'F', NULL, N'LFT 74 fr. IV', N'01 §5.4'),
        (N'holiday.independence', N'{"rule":"Fixed","month":9,"day":16}', '1970-01-01', NULL, 'F', NULL, N'LFT 74 fr. V', N'01 §5.4'),
        (N'holiday.revolution', N'{"rule":"NthWeekday","month":11,"weekday":"Monday","n":3}', '1970-01-01', NULL, 'F', NULL, N'LFT 74 fr. VI', N'01 §5.4'),
        (N'holiday.executive_transfer', N'{"rule":"Sexennial","month":10,"day":1,"fromYear":2024}', '2024-09-30', NULL, 'F', NULL, N'LFT 74 fr. VII', N'01 §5.4'),
        (N'holiday.christmas', N'{"rule":"Fixed","month":12,"day":25}', '1970-01-01', NULL, 'F', NULL, N'LFT 74 fr. VIII', N'01 §5.4'),
        (N'holiday.election', N'{"rule":"Election"}', '1970-01-01', NULL, 'F', NULL, N'LFT 74 fr. IX', N'01 §5.4');

DECLARE @SetId uniqueidentifier = (SELECT Id FROM plat.RegulatoryParameterSet WHERE Code = @SetCode);
IF @SetId IS NOT NULL
BEGIN
    IF EXISTS (SELECT [Key], ValueJson, ValidFrom, ValidTo, [Level], ImprovementDirection, LegalBasis, SourceRef FROM @Seed
               EXCEPT SELECT [Key], ValueJson, ValidFrom, ValidTo, [Level], ImprovementDirection, LegalBasis, SourceRef FROM plat.RegulatoryParameter WHERE ParameterSetId = @SetId)
       OR EXISTS (SELECT [Key], ValueJson, ValidFrom, ValidTo, [Level], ImprovementDirection, LegalBasis, SourceRef FROM plat.RegulatoryParameter WHERE ParameterSetId = @SetId
                  EXCEPT SELECT [Key], ValueJson, ValidFrom, ValidTo, [Level], ImprovementDirection, LegalBasis, SourceRef FROM @Seed)
        THROW 50001, N'El set LFT-2026-05 ya está publicado y no coincide con su semilla: un cambio del catálogo es un set nuevo con otro código (RN-222).', 1;

    RETURN;
END;

SET @SetId = NEWID();
INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, PublishedAtUtc)
VALUES (@SetId, @SetCode,
        N'Catálogo inicial del paquete normativo v0.4 (01 §5): LFT con la reforma del DOF 1-may-2026, tabla de vacaciones de 2023, UMA 2026 y parámetros STPS pendientes',
        N'docs/normative/v0.4/specs/01-marco-normativo.md §5; DOF 1-may-2026', 'Published', SYSUTCDATETIME());

INSERT INTO plat.RegulatoryParameter (Id, ParameterSetId, [Key], ValueJson, ValidFrom, ValidTo, [Level], ImprovementDirection, LegalBasis, SourceRef)
SELECT NEWID(), @SetId, [Key], ValueJson, ValidFrom, ValidTo, [Level], ImprovementDirection, LegalBasis, SourceRef FROM @Seed;
