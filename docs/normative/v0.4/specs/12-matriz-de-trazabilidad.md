# 12 — Matriz de trazabilidad

> **Generada** con `python3 tools/build_matrix.py --write specs/12-matriz-de-trazabilidad.md` (desde la raíz del paquete) el **2026-12-26 23:48 UTC** y revisada a mano (§5).
> **Fuente:** las referencias reales escritas en 01–11 y `docs/adr/` (no se infiere nada que no esté escrito). Verificación de IDs: `python3 tools/check_refs.py` → 1108 IDs definidos, 0 duplicados, 0 referencias rotas.
> **Vinculante:** README D1–D63. Este documento no define IDs nuevos: si una celda está mal, se corrige el documento dueño y se regenera.

## 1. Cómo leerla

> **Cobertura documental, no implementada (auditoría A-11).** Esta matriz solo comprueba que los documentos se citan entre sí: que cada requisito tiene un bloque y una prueba **asignados**. No demuestra que el código exista, que las pruebas estén automatizadas ni que pasen, ni acredita cumplimiento legal. La cobertura implementada (pruebas verdes por gate, `check_rf_tests.py`, `check_sec_tests.py`, cobertura de código y puntaje de mutación) se reporta aparte desde CI (11 §5.2.1).

- **Vínculo:** dos IDs están ligados si la sección que define a uno (encabezado, fila de tabla o viñeta en su documento dueño) menciona al otro, en cualquier dirección. Los rangos (`RF-MAR-001…005`) y listas (`RN-023, 024`) se expanden; solo cuentan IDs que existen.
- **Tabla §2 (por NRM):** `RF` y `RN` ligados directamente al NRM; `ENT / API`, `BLK` y `TST` ligados al NRM **o** a cualquiera de sus RF y RN (los `TST` también a través de los `CP` de 03 §15). Entre paréntesis, cuántos más hay (`(+3)`): la lista completa se obtiene con el script.
- **Tabla §3 (por SEC/PRV del MVP):** mecanismo y sección de 05 §17, bloques de 10 y pruebas de 11 que citan el requisito.
- **§4 Cobertura:** listas que deben estar vacías o justificadas; **§5** notas de la revisión manual. Se regenera al cambiar cualquier documento (sugerido: paso de CI de documentación).
- Prioridad (`Prior.`) tomada de 01; `MVP` incluye las filas "MVP / Fase 2".

## 2. NRM → RF → RN → ENT/API → BLK → TST

| NRM | Prior. | RF | RN | ENT / API | BLK | TST |
|---|---|---|---|---|---|---|
| NRM-001 | MVP | RF-MAR-001, RF-MAR-002 | RN-027, RN-029 | ENT-PayrollExportLayout, ENT-Punch, ENT-PunchAttempt, ENT-WorkdayRecord · API-Punches | BLK-F1-006, BLK-F1-012, BLK-F1-016, BLK-F2-011 | TST-001 |
| NRM-002 | MVP | RF-TUR-013 | RN-044, RN-241 | ENT-RegistrationExemption, ENT-WorkdayRecord · API-Admin-Organization | BLK-F1-001, BLK-F1-004, BLK-F1-016, BLK-F3-005, BLK-F3-012 | TST-037 |
| NRM-003 | MVP | RF-MAR-003, RF-MAR-009, RF-TUR-006 | RN-022, RN-026, RN-027 | ENT-Punch, ENT-TimesheetObjectionCase, ENT-TimesheetObjectionCaseLink, ENT-WorkSchedule, ENT-WorkScheduleVersion (+1) · API-Admin-Policies, API-Punches | BLK-F1-004, BLK-F1-006, BLK-F1-012, BLK-F1-016, BLK-F1-017, BLK-F2-011 | TST-001, TST-031, TST-038, TST-068, TST-070, TST-099 |
| NRM-004 | MVP | RF-ADM-003, RF-MAR-001, RF-MAR-002, RF-MAR-006, RF-MAR-007, RF-MOD-009 | RN-001, RN-007, RN-008 | ENT-EmployeeDevice, ENT-Punch, ENT-PunchAttempt, ENT-WorkSite · API-Admin-Organization, API-Devices, API-Notices (+3) | BLK-F1-002, BLK-F1-004, BLK-F1-006, BLK-F1-008, BLK-F1-010, BLK-F1-012 (+3) | TST-028, TST-030, TST-056, TST-057, TST-058, TST-078 (+2) |
| NRM-005 | MVP | RF-INT-008, RF-MAR-001, RF-MAR-015, RF-MAR-016, RF-MAR-018, RF-VER-002 (+2) | RN-001 | ENT-Punch, ENT-PunchAttempt, ENT-PunchNetwork, ENT-VerificationRule · API-Admin-Policies, API-Geofences, API-Me (+1) | BLK-F1-005, BLK-F1-006, BLK-F1-007, BLK-F1-010, BLK-F1-012, BLK-F1-016 (+3) | TST-062, TST-078, TST-090 |
| NRM-006 | MVP | RF-MAR-008 | RN-004 | ENT-Punch, ENT-PunchView, ENT-WorkdayRecord · — | BLK-F1-016, BLK-F1-017 | TST-001, TST-078 |
| NRM-007 | MVP | RF-AUS-006, RF-COR-004, RF-MAR-004, RF-MAR-010 | RN-022, RN-025 | ENT-MissingPunch, ENT-MissingPunchEscalationNotice, ENT-MissingPunchReconciliation, ENT-Punch, ENT-WorkdayRecord · API-Corrections | BLK-F1-006, BLK-F1-012, BLK-F1-016, BLK-F1-017, BLK-F1-019, BLK-F1-021 (+2) | TST-031, TST-068, TST-070, TST-099 |
| NRM-008 | MVP | RF-MAR-012, RF-MAR-013, RF-MAR-014 | — | ENT-ExportFile, ENT-ExportJob, ENT-Punch · API-Exports, API-Me, API-Metrics (+2) | BLK-F1-006, BLK-F1-027, BLK-F1-031 | TST-090 |
| NRM-009 | MVP | RF-COR-001, RF-MAR-017 | — | ENT-Punch · API-Corrections, API-Punches | BLK-F1-003, BLK-F1-006, BLK-F1-019 | TST-041, TST-046 |
| NRM-010 | MVP | RF-AUT-002, RF-COR-001, RF-COR-002, RF-COR-003, RF-COR-004, RF-COR-005 (+2) | RN-020, RN-160, RN-162 | ENT-CorrectionBatch, ENT-ExportFile, ENT-ExportJob, ENT-PunchCorrection, ENT-PunchCorrectionOperationOutcome (+1) · API-Corrections, API-Exports, API-Timesheets | BLK-F1-016, BLK-F1-019, BLK-F1-022, BLK-F1-029, BLK-F1-030, BLK-F2-012 (+1) | TST-026, TST-067, TST-068, TST-070, TST-080, TST-089 (+1) |
| NRM-011 | MVP | RF-ADM-017, RF-COR-007 | — | ENT-AuditEntry · API-Admin-Policies, API-Corrections, API-Me | BLK-F1-003, BLK-F1-019, BLK-F1-022, BLK-F1-029 | TST-090 |
| NRM-012 | MVP | RF-AUT-003, RF-AUT-004, RF-MAR-012, RF-MAR-017 | — | ENT-ExportFile, ENT-ExportJob, ENT-PublicVerificationRecord, ENT-Punch · API-Exports, API-Integrity, API-PublicVerify (+1) | BLK-F1-003, BLK-F1-006, BLK-F1-015, BLK-F1-027, BLK-F1-030, BLK-F1-031 | TST-041, TST-044, TST-045, TST-090 |
| NRM-013 | Fase 2 | RF-AUT-003 | — | ENT-ExportFile, ENT-ExportJob · API-Exports | BLK-F1-030, BLK-F4-002 | TST-045 |
| NRM-014 | MVP | RF-ADM-013, RF-AUT-002, RF-REP-010 | RN-168, RN-189 | ENT-AgreementAcceptance, ENT-EmployeeAgreementStatus, ENT-ExportFile, ENT-ExportJob, ENT-TimeRecordingAgreement (+1) · API-Admin-Policies, API-Agreement, API-Exports (+4) | BLK-F1-020, BLK-F1-028, BLK-F1-029, BLK-F1-030, BLK-F1-032 | TST-040, TST-069, TST-080, TST-091 |
| NRM-015 | MVP | RF-ADM-013 | RN-168, RN-189 | ENT-AgreementAcceptance, ENT-EmployeeAgreementStatus, ENT-TimeRecordingAgreement, ENT-TimeRecordingAgreementVersion · API-Admin-Policies, API-Agreement, API-Privacy | BLK-F1-020, BLK-F1-030 | TST-040, TST-069 |
| NRM-016 | MVP | RF-COR-009, RF-REP-010 | RN-169 | ENT-AttendanceEvent, ENT-AttendanceNote, ENT-PolicyValue, ENT-Timesheet, ENT-TimesheetObjectionCase (+4) · API-Corrections, API-Metrics, API-Reports (+1) | BLK-F1-028, BLK-F1-032 | TST-028, TST-070, TST-084, TST-091 |
| NRM-017 | Fase 2 | — | — | — | BLK-F4-005 | — |
| NRM-018 | MVP | RF-PLT-008, RF-TUR-001, RF-TUR-010, RF-TUR-012 | RN-222 | ENT-PolicyValue, ENT-RegulatoryParameterSet, ENT-ScheduleAssignment, ENT-WorkSchedule, ENT-WorkScheduleVersion (+1) · API-Admin-Policies, API-Platform, API-SupportAccess | BLK-F1-001, BLK-F1-004 | TST-036, TST-079, TST-090 |
| NRM-019 | MVP | RF-MAR-008, RF-TUR-005 | RN-045 | ENT-Punch, ENT-WorkSchedule, ENT-WorkScheduleVersion, ENT-WorkdayRecord · API-Admin-Policies | BLK-F1-004, BLK-F1-016, BLK-F1-017 | TST-001, TST-002, TST-003 |
| NRM-020 | MVP | RF-REP-006, RF-REP-009, RF-TUR-001, RF-TUR-002, RF-TUR-003, RF-TUR-004 (+2) | RN-046, RN-047, RN-080, RN-081, RN-082 | ENT-WeeklyEmployeeFact, ENT-WorkSchedule, ENT-WorkScheduleVersion, ENT-WorkWeekDistribution, ENT-WorkdayRecord (+1) · API-Admin-Policies, API-Metrics, API-Overtime (+1) | BLK-F1-001, BLK-F1-004, BLK-F1-016, BLK-F1-032, BLK-F2-003, BLK-F2-011 (+1) | TST-001, TST-002, TST-003, TST-016, TST-017, TST-018 (+2) |
| NRM-021 | MVP | RF-TUR-002 | RN-047, RN-080 | ENT-WorkSchedule, ENT-WorkScheduleVersion, ENT-WorkWeekDistribution, ENT-WorkdayRecord · API-Admin-Policies | BLK-F1-004, BLK-F2-003, BLK-F2-011 | TST-001, TST-003, TST-016, TST-017 |
| NRM-022 | MVP | RF-MAR-003, RF-REP-009, RF-TUR-006 | RN-026, RN-028, RN-047 | ENT-ComplianceAlert, ENT-Punch, ENT-TimesheetObjectionCase, ENT-TimesheetObjectionCaseLink, ENT-WeeklyEmployeeFact (+3) · API-Admin-Policies, API-Metrics, API-Punches (+1) | BLK-F1-004, BLK-F1-006, BLK-F1-012, BLK-F1-016, BLK-F2-003, BLK-F2-011 (+1) | TST-001, TST-016, TST-038 |
| NRM-023 | MVP | RF-HEX-004, RF-HEX-005, RF-REP-009 | RN-085 | ENT-ComplianceAlert, ENT-WeeklyEmployeeFact, ENT-WorkweekRecord · API-Metrics, API-Overtime, API-Reports | BLK-F2-011, BLK-F3-004 | TST-011, TST-012, TST-013, TST-014, TST-016, TST-018 (+1) |
| NRM-024 | MVP | RF-HEX-008, RF-REP-009 | RN-046, RN-047, RN-051 | ENT-Employee, ENT-WeeklyEmployeeFact, ENT-WorkSchedule, ENT-WorkScheduleVersion, ENT-WorkdayRecord · API-Admin-Policies, API-Metrics, API-Reports | BLK-F1-004, BLK-F1-016, BLK-F2-003, BLK-F2-011, BLK-F3-004 | TST-002, TST-015, TST-016, TST-088 |
| NRM-025 | MVP | RF-TUR-012 | RN-006, RN-081 | ENT-WorkdayRecord, ENT-WorkweekRecord · API-Overtime | BLK-F1-001, BLK-F2-011 | TST-016, TST-017 |
| NRM-026 | MVP | RF-HEX-001, RF-HEX-002, RF-HEX-003 | RN-071, RN-080, RN-086 | ENT-Employee, ENT-OvertimeRecord, ENT-OvertimeRequest, ENT-PolicyValue, ENT-WorkWeekDistribution (+1) · API-Overtime, API-Requests | BLK-F2-005, BLK-F2-011 | TST-001, TST-003, TST-015, TST-017, TST-092 |
| NRM-027 | MVP | RF-HEX-006 | RN-083 | ENT-WorkweekRecord · API-Overtime | BLK-F2-011 | TST-011, TST-013 |
| NRM-028 | MVP | RF-HEX-004, RF-HEX-006, RF-REP-007 | RN-082, RN-084 | ENT-WeeklyEmployeeFact, ENT-WorkdayRecord, ENT-WorkweekRecord · API-Metrics, API-Overtime, API-Reports | BLK-F2-011, BLK-F3-004 | TST-011, TST-012, TST-015, TST-018, TST-091 |
| NRM-029 | MVP | RF-HEX-004, RF-HEX-005, RF-REP-009 | RN-085 | ENT-ComplianceAlert, ENT-WeeklyEmployeeFact, ENT-WorkweekRecord · API-Metrics, API-Overtime, API-Reports | BLK-F2-011, BLK-F3-004 | TST-011, TST-012, TST-013, TST-014, TST-016, TST-018 (+1) |
| NRM-030 | MVP | RF-HEX-001, RF-HEX-004, RF-HEX-008 | RN-051, RN-086 | ENT-Employee, ENT-OvertimeRecord, ENT-OvertimeRequest · API-Requests | BLK-F2-003, BLK-F2-011 | TST-015, TST-088, TST-092 |
| NRM-031 | MVP | RF-HEX-006 | RN-089 | ENT-EmergencyExtension · API-Overtime | BLK-F2-011 | TST-092 |
| NRM-032 | MVP | RF-HEX-006, RF-INT-002, RF-REP-007 | RN-084, RN-090 | ENT-ExportFile, ENT-ExportJob, ENT-PayrollExportLayout, ENT-WeeklyEmployeeFact, ENT-WorkweekRecord · API-Admin-Policies, API-Exports, API-Metrics (+2) | BLK-F2-011, BLK-F3-002, BLK-F3-004 | TST-011, TST-012, TST-015, TST-091 |
| NRM-033 | MVP | RF-HEX-007, RF-REP-009, RF-TUR-003, RF-TUR-008 | RN-041, RN-047, RN-050 | ENT-ComplianceAlert, ENT-ShiftOverride, ENT-WeeklyEmployeeFact, ENT-WorkSchedule, ENT-WorkScheduleVersion (+1) · API-Admin-Policies, API-Metrics, API-Reports | BLK-F1-004, BLK-F2-003, BLK-F2-011, BLK-F3-004 | TST-016, TST-018, TST-019, TST-090 |
| NRM-034 | MVP | RF-HEX-007, RF-TUR-008 | RN-049 | ENT-WorkdayRecord · — | BLK-F1-004, BLK-F2-003, BLK-F2-011 | TST-019 |
| NRM-035 | MVP | RF-TUR-009 | RN-041, RN-048 | ENT-HolidayCalendar, ENT-ShiftOverride, ENT-StatutoryHoliday, ENT-WorkdayRecord · API-Admin-Policies, API-Platform, API-SupportAccess | BLK-F1-001, BLK-F1-004, BLK-F2-003, BLK-F2-004 | TST-018, TST-019 |
| NRM-036 | MVP | RF-HEX-007, RF-TUR-009 | RN-049 | ENT-HolidayCalendar, ENT-WorkdayRecord · API-Admin-Policies | BLK-F1-004, BLK-F2-003, BLK-F2-011 | TST-019 |
| NRM-037 | MVP | RF-VAC-001, RF-VAC-002 | RN-101 | ENT-VacationEntitlementPeriod · — | BLK-F2-008 | TST-020 |
| NRM-038 | MVP | RF-VAC-005, RF-VAC-012 | RN-104, RN-121 | ENT-Absence, ENT-LeaveRequest, ENT-VacationRequest · API-Requests, API-Vacations | BLK-F2-008, BLK-F2-009, BLK-F2-010 | TST-020, TST-090 |
| NRM-039 | MVP | RF-VAC-001, RF-VAC-005, RF-VAC-006 | RN-106 | ENT-VacationRequest · API-Vacations | BLK-F2-008, BLK-F2-009 | TST-020, TST-090 |
| NRM-040 | MVP | RF-REP-008, RF-VAC-003, RF-VAC-011 | RN-102 | ENT-VacationEntitlementPeriod · API-Metrics, API-Reports, API-Vacations | BLK-F2-008, BLK-F2-009, BLK-F3-004 | TST-090, TST-091 |
| NRM-041 | MVP | RF-REP-008, RF-VAC-010 | RN-110 | ENT-VacationStatement · API-Metrics, API-Reports, API-Vacations | BLK-F2-008, BLK-F2-009, BLK-F3-004 | TST-090, TST-091 |
| NRM-042 | MVP | RF-VAC-009 | RN-109, RN-112 | — · API-Vacations | BLK-F2-008 | TST-022 |
| NRM-043 | MVP | RF-AUS-001, RF-AUS-003, RF-AUS-004, RF-AUS-005 | RN-120, RN-121, RN-123 | ENT-Absence, ENT-AbsenceType, ENT-LeaveRequest · API-Admin-Policies, API-Requests | BLK-F2-010 | TST-023, TST-038, TST-090 |
| NRM-044 | MVP | RF-AUS-002, RF-AUS-009 | RN-120, RN-122 | ENT-AbsenceType, ENT-LeaveRequest, ENT-MedicalLeave · API-Admin-Policies, API-Requests, API-Team | BLK-F2-010 | TST-021 |
| NRM-045 | MVP | RF-AUS-005 | RN-063, RN-120, RN-123 | ENT-AbsenceType, ENT-Incident, ENT-LeaveRequest, ENT-WorkdayRecord · API-Admin-Policies, API-Requests | BLK-F2-005, BLK-F2-010 | TST-009, TST-023, TST-038 |
| NRM-046 | MVP | RF-AUS-006, RF-AUS-007, RF-AUS-010, RF-INC-004, RF-INC-011, RF-REP-003 | RN-120, RN-124, RN-126 | ENT-AbsenceType, ENT-ComplianceAlert, ENT-LeaveRequest, ENT-PunchAttempt, ENT-UnjustifiedAbsence · API-Admin-Policies, API-Metrics, API-Notices (+2) | BLK-F1-032, BLK-F2-005, BLK-F2-010 | TST-005, TST-024, TST-025, TST-090, TST-091 |
| NRM-047 | MVP | RF-INC-001, RF-INC-002, RF-INC-003, RF-INC-005, RF-INC-008, RF-INC-009 (+4) | RN-061, RN-062, RN-070 | ENT-Incident, ENT-WorkSchedule, ENT-WorkScheduleVersion, ENT-WorkdayRecord · API-Admin-Policies, API-Metrics, API-Notices (+2) | BLK-F2-003, BLK-F2-005, BLK-F3-004, BLK-F4-006 | TST-004, TST-090, TST-091 |
| NRM-048 | MVP | RF-AUS-004, RF-INC-001, RF-INC-007, RF-INC-008, RF-INC-013, RF-INT-002 | RN-062, RN-070, RN-127 | ENT-ExportFile, ENT-ExportJob, ENT-Incident, ENT-LeaveRequest, ENT-PayrollExportLayout (+1) · API-Admin-Policies, API-Exports, API-Requests | BLK-F2-005, BLK-F2-010, BLK-F3-002, BLK-F4-006 | TST-039, TST-090 |
| NRM-049 | MVP | RF-MOD-001, RF-MOD-002, RF-MOD-003, RF-MOD-006, RF-MOD-008 | RN-140, RN-146 | ENT-ComplianceAlert, ENT-HybridPattern, ENT-Punch, ENT-TeleworkLocation, ENT-WorkModeAssignment (+1) · API-Admin-Policies | BLK-F1-004, BLK-F1-016, BLK-F2-006 | TST-034, TST-090 |
| NRM-050 | MVP | RF-MAR-011, RF-MOD-007, RF-NOT-005, RF-NOT-007 | RN-150 | ENT-Notification, ENT-Punch, ENT-Timesheet · API-Approvals, API-Notifications | BLK-F2-007 | TST-033, TST-090 |
| NRM-051 | MVP | RF-MOD-006, RF-VER-001, RF-VER-010 | RN-147 | ENT-TeleworkLocation, ENT-VerificationRule · API-Admin-Policies, API-Me | BLK-F1-004, BLK-F1-005, BLK-F1-010, BLK-F1-012, BLK-F2-006 | TST-077, TST-090 |
| NRM-052 | Fase 2 | RF-MOD-008 | — | — | BLK-F2-006, BLK-F4-006 | — |
| NRM-053 | MVP | RF-MAR-006, RF-MOD-004, RF-MOD-005, RF-VER-003 | RN-130, RN-147, RN-148 | ENT-BusinessTrip, ENT-Punch · API-Admin-Policies, API-Devices, API-Sync | BLK-F1-010, BLK-F1-013, BLK-F1-014, BLK-F2-006, BLK-F2-010 | TST-029, TST-057, TST-061, TST-090 |
| NRM-054 | Futuro | — | RN-241 | ENT-RegistrationExemption · API-Admin-Organization | BLK-F1-001, BLK-F1-016, BLK-F3-005, BLK-F3-012 | TST-037 |
| NRM-055 | MVP | RF-ADM-015, RF-ADM-018, RF-AUT-008 | — | ENT-CustodyExportTarget, ENT-Employment, ENT-LegalHold, ENT-PurgeLogEntry, ENT-RetentionPolicy (+1) · API-Admin-Organization, API-Admin-Policies, API-Exports (+1) | BLK-F1-002, BLK-F1-033, BLK-F2-001, BLK-F2-008, BLK-F3-013 | TST-072, TST-073, TST-080, TST-100 |
| NRM-056 | MVP | RF-ADM-015, RF-PLT-005 | — | ENT-CustodyExportTarget, ENT-Employment, ENT-Tenant · API-Admin-Organization, API-Exports, API-Platform (+1) | BLK-F1-002, BLK-F2-008, BLK-F3-006, BLK-F3-013 | TST-080, TST-090, TST-100 |
| NRM-057 | MVP | RF-AUT-001, RF-AUT-002 | RN-242 | ENT-AuthorityExportTemplate, ENT-CustodyExportTarget, ENT-EmployeeAssignment, ENT-ExportFile, ENT-ExportJob · API-Exports | BLK-F1-001, BLK-F1-029, BLK-F1-030, BLK-F3-005, BLK-F3-012 | TST-080 |
| NRM-058 | MVP | RF-AUT-006, RF-PLT-008, RF-TUR-013 | RN-240, RN-242, RN-243 | ENT-AuthorityExportTemplate, ENT-Employer, ENT-RegulatoryParameterSet, ENT-Tenant · API-Admin-Policies, API-Exports, API-Platform (+1) | BLK-F1-001, BLK-F1-004, BLK-F1-029, BLK-F3-005, BLK-F3-012 | TST-037, TST-079, TST-080 |
| NRM-059 | Fase 2 | — | — | — | BLK-F3-005, BLK-F4-006 | — |
| NRM-060 | MVP / Fase 2 | RF-ADM-011, RF-AUT-007 | — | ENT-RoleAssignment · API-Admin-Policies | BLK-F1-002, BLK-F1-008, BLK-F4-005 | TST-090 |

## 3. SEC/PRV del MVP → mecanismo en 05 → BLK → TST

| ID | Mecanismo en 05 (§) | BLK | TST |
|---|---|---|---|
| PRV-001 | Guardia `DpaAccepted` en comandos de invitación/alta (409 `DpaNotAccepted`) (§3.5) | BLK-F1-020 | TST-093 |
| PRV-002 | Telemetría con redacción y prueba automática del esquema de eventos; eventos de integración solo con IDs (§3.5, 16) | BLK-F0-003 | TST-076, TST-088 |
| PRV-003 | Inventario de subencargados versionado; Azure Policy *Allowed locations* = `mexicocentral` (+ `global` solo p… (§19.1, 18.2) | BLK-F0-008 | TST-093 |
| PRV-004 | Módulo Compliance: plantillas versionadas (aviso, convenio), generación de PDF, eventos PrivacyNoticeShown… (§3.2, 5.2) | BLK-F1-020 | TST-093 |
| PRV-005 | Módulo Compliance: plantillas versionadas (aviso, convenio), generación de PDF, eventos PrivacyNoticeShown… (§3.2, 5.2) | BLK-F1-020 | TST-093 |
| PRV-006 | Módulo Compliance: plantillas versionadas (aviso, convenio), generación de PDF, eventos PrivacyNoticeShown… (§3.2, 5.2) | BLK-F1-020 | TST-093 |
| PRV-007 | Módulo Compliance: plantillas versionadas (aviso, convenio), generación de PDF, eventos PrivacyNoticeShown… (§3.2, 5.2) | BLK-F1-020 | TST-093 |
| PRV-009 | Biometría apagada en MVP; selfie sin procesamiento biométrico (regla de arquitectura); IFaceVerificationProv… (§7.5) | BLK-F4-001 | TST-093 |
| PRV-014 | Sin permisos de ubicación en segundo plano; verificación estática en el pipeline de EAS (§7.2) | BLK-F0-011, BLK-F1-025 | TST-077 |
| PRV-015 | time.PunchLocation cifrada con RetainUntilUtc; borrado a 90 días (D34) y destrucción de la sal; en Punch… (§5.3, 7.2, 13.3) | BLK-F1-010, BLK-F2-001 | TST-071, TST-083 |
| PRV-016 | Defaults de política del tenant nuevo en `Platform`/`Organization` (§—) | BLK-F1-005 | TST-093 |
| PRV-017 | Historial y constancia PDF del trabajador desde las mismas fuentes que la exportación (§11.4) | BLK-F1-027 | TST-093 |
| PRV-018 | Bandeja ARCO con temporizadores (jobs diferidos) en `Compliance` (§9.2) | BLK-F1-033, BLK-F3-006 | TST-074, TST-098 |
| PRV-019 | Rectificación solo por `PunchCorrection` (§5.2) | BLK-F1-019, BLK-F1-033, BLK-F3-006 | TST-068, TST-098 |
| PRV-020 | Bandeja ARCO con temporizadores (jobs diferidos) en `Compliance` (§9.2) | BLK-F1-033, BLK-F3-006 | TST-074, TST-098 |
| PRV-021 | Bandeja ARCO con temporizadores (jobs diferidos) en `Compliance` (§9.2) | BLK-F1-033, BLK-F3-006 | TST-093, TST-098 |
| PRV-022 | Señales nunca sancionan; `UnderReview` provisional; decisión humana registrada (§7.1) | BLK-F1-018 | TST-066 |
| PRV-023 | `RetentionJob` con un `IRetentionHandler` por módulo y almacén (SQL, Blob, caché, dispositivo vía sync), esta… (§9.2, 13.3) | BLK-F2-001 | TST-071 |
| PRV-024 | `RetentionJob` con un `IRetentionHandler` por módulo y almacén (SQL, Blob, caché, dispositivo vía sync), esta… (§9.2, 13.3) | BLK-F2-001 | TST-093 |
| PRV-025 | `RetentionJob` con un `IRetentionHandler` por módulo y almacén (SQL, Blob, caché, dispositivo vía sync), esta… (§9.2, 13.3) | BLK-F1-033, BLK-F2-001 | TST-073 |
| PRV-026 | `RetentionJob` con un `IRetentionHandler` por módulo y almacén (SQL, Blob, caché, dispositivo vía sync), esta… (§9.2, 13.3) | BLK-F3-006 | TST-072, TST-098 |
| PRV-027 | `TenantOffboardingJob` + `usp_PurgeTenant` + crypto-shredding de la KEK del tenant (§5.8) | BLK-F3-006 | TST-093 |
| PRV-028 | Sin campo de diagnóstico; adjuntos cifrados con permiso solo RH (§13.5) | BLK-F2-010 | TST-093 |
| PRV-029 | Plantillas con clasificación de variables y prueba de contrato (§10.3) | BLK-F1-021 | TST-075 |
| PRV-030 | Inventario de subencargados versionado; Azure Policy *Allowed locations* = `mexicocentral` (+ `global` solo p… (§19.1, 18.2) | BLK-F0-008 | TST-093, TST-097 |
| PRV-031 | `SupportAccessGrant` con caducidad y auditoría visible al tenant (§8.5) | BLK-F3-007 | TST-093 |
| PRV-032 | Evento `SensitiveDataAccessed` en cada vista de selfie, coordenadas, adjunto o exportación (§7.5) | BLK-F1-023, BLK-F1-026 | TST-093, TST-120 |
| PRV-033 | Runbook de vulneraciones (≤ 24 h al responsable) (§19.4) | BLK-F1-034, BLK-F3-006, BLK-F3-010 | TST-093 |
| PRV-034 | Módulo Compliance: plantillas versionadas (aviso, convenio), generación de PDF, eventos PrivacyNoticeShown… (§3.2, 5.2) | BLK-F1-020 | TST-069 |
| PRV-035 | Plantilla de exportación minimizada por defecto; inclusión de coordenadas/selfies con motivo y bitácora (§11.4) | BLK-F1-029 | TST-080, TST-086 |
| PRV-036 | Módulo Compliance: plantillas versionadas (aviso, convenio), generación de PDF, eventos PrivacyNoticeShown… (§3.2, 5.2) | BLK-F1-020 | TST-093 |
| PRV-037 | Defaults de política del tenant nuevo en `Platform`/`Organization` (§—) | BLK-F1-005 | TST-093 |
| SEC-001 | `docs/security/threat-model.md` revisado por release mayor (checklist en la plantilla de release) (§18.5) | BLK-F1-034, BLK-F3-010 | TST-093 |
| SEC-002 | RLS con `SESSION_CONTEXT` read-only, filtro + bloqueo, prueba de cobertura (§4.2) | BLK-F0-004 | TST-048, TST-049, TST-051, TST-119 |
| SEC-003 | Filtros EF + suite de aislamiento generada del OpenAPI (§4.5) | BLK-F0-007 | TST-050 |
| SEC-004 | Principales `jornada_api/identity/worker/retention/reader/migrator` con identidades administradas (§4.4) | BLK-F0-004 | TST-093, TST-119 |
| SEC-005 | `DENY` + triggers `INSTEAD OF` + auditoría SQL en tablas probatorias (§5.2) | BLK-F0-004, BLK-F1-003 | TST-046, TST-119 |
| SEC-006 | Cadena SHA-256 por trabajador, JCS, `seq` único, inserción serializada por trabajador (§5.3–5.5) | BLK-F1-003 | TST-041, TST-047 |
| SEC-007 | Raíz Merkle diaria por razón social en cuenta WORM separada con política bloqueada (§5.6) | BLK-F1-015 | TST-042, TST-043 |
| SEC-009 | `VerifyIntegrityJob`, `jornada-verify` (offline/online), página `/verify` (§5.7) | BLK-F1-015, BLK-F1-031 | TST-041 |
| SEC-011 | `receivedAt`, `deviceWallClock`, `trustedOccurredAt` + fuente y desfase (§6.5) | BLK-F1-006, BLK-F1-013 | TST-093 |
| SEC-012 | Llave P-256 no exportable por instalación; firma ECDSA del sobre JCS (§6.1–6.2) | BLK-F0-002, BLK-F1-011, BLK-F1-013 | TST-054 |
| SEC-013 | `clientPunchId` único, `deviceSeq`, ventana offline (§6.4) | BLK-F1-006, BLK-F1-013 | TST-055, TST-094, TST-095 |
| SEC-014 | Reloj monotónico con reposo + `bootId`; `lastSync` autenticado con `timeToken` del servidor; señales de hora (§6.5) | BLK-F0-002, BLK-F1-013 | TST-056, TST-096 |
| SEC-015 | Key Attestation, Play Integrity (`requestHash`), App Attest; veredictos como señales sin caché (§6.1, 7.1) | BLK-F0-002, BLK-F1-011 | TST-065, TST-096 |
| SEC-016 | `mocked`/`isMock`, heurísticas servidor (velocidad, precisión, repetición, IP) (§7.1–7.2) | BLK-F1-010 | TST-061 |
| SEC-017 | QR HMAC estilo TOTP, ventana ±1, variante QR del trabajador (§7.3) | BLK-F1-024 | TST-062 |
| SEC-018 | Emparejamiento de un solo uso, `private_key_jwt`, alcance `kiosk:punch`, revocación, latido (§7.4) | BLK-F1-024, BLK-F2-002 | TST-054, TST-063 |
| SEC-020 | `ForwardedHeaders` solo de la subred del Application Gateway; CIDR por centro; ASN local (§7.6) | BLK-F1-007 | TST-064 |
| SEC-021 | Tubería de verificación, catálogo de señales con severidad configurable, `Reject` solo criptográfico (§7.1) | BLK-F1-018 | TST-082 |
| SEC-022 | Vinculación con atestación, límite de dispositivos, `SharedDevice` (§6.1, 7.1) | BLK-F1-011 | TST-065 |
| SEC-023 | Code+PKCE, OTP/contraseña con verificación de filtradas, passkeys (§8.2–8.4) | BLK-F0-006 | TST-093 |
| SEC-024 | MFA obligatoria (TOTP/passkeys) + reautenticación ≤ 10 min (§8.3) | BLK-F0-006 | TST-081 |
| SEC-026 | Access 15 min, refresh con rotación + reutilización revoca familia, refresh ligado a dispositivo, inactividad… (§8.2) | BLK-F0-006, BLK-F1-011 | TST-093 |
| SEC-027 | Rate limit por IP/cuenta, OTP ≤ 5 intentos y 5 min, mensajes genéricos (§8.4, 14) | BLK-F0-006, BLK-F1-009 | TST-093 |
| SEC-028 | Permisos + `ScopeAuthorizationHandler` + tablas de cierre; denegación por defecto (§4.6, 8.5) | BLK-F0-007, BLK-F1-002 | TST-050 |
| SEC-029 | Pruebas generadas desde `PermissionMatrix` × OpenAPI (§8.5) | BLK-F0-007 | TST-050, TST-081 |
| SEC-030 | PIM/JIT para Azure y BD, break-glass con alerta, sin acceso directo en operación normal (§4.4, 18) | BLK-F0-008, BLK-F3-007 | TST-093 |
| SEC-031 | Política TLS de Application Gateway (TLS 1.2 mínimo, 1.3 preferido), HSTS con preload, `Encrypt=True` (§18.3) | BLK-F0-006 | TST-093 |
| SEC-032 | TDE y SSE por defecto, auditados con Azure Policy (§18.2) | BLK-F0-008 | TST-093 |
| SEC-034 | Cifrado de sobre AES-256-GCM, DEK por tenant-año, KEK en Key Vault, índices ciegos (§5.8, 13.5) | BLK-F1-002 | TST-093 |
| SEC-035 | Contenedores privados, solo Entra ID, sin SAS ni Shared Key; imágenes subidas y servidas por la API con permi… (§7.5, 13.5) | BLK-F1-023 | TST-093, TST-120 |
| SEC-036 | Key Vault RBAC, soft delete, purge protection, private endpoint, rotación anual de KEK (§18.3) | BLK-F0-008 | TST-093 |
| SEC-037 | Identidades administradas, OIDC de GitHub a Azure, secret scanning + push protection, cero secretos en apps (§18.4) | BLK-F0-001 | TST-093 |
| SEC-038 | Private endpoints para SQL, Storage y Key Vault (Service Bus no se usa en MVP); WAF_v2 con OWASP CRS (§2.2, 18.3) | BLK-F0-008 | TST-093 |
| SEC-039 | SQLCipher + SecureStore; selfies offline en la base cifrada; borrado tras `acked` (§6.3) | BLK-F0-002, BLK-F0-011, BLK-F1-014 | TST-059 |
| SEC-041 | Hermes, sin modo debug, R8, `allowBackup=false`, MobSF en CI (§15.3, 18.4) | BLK-F0-011, BLK-F1-025 | TST-093 |
| SEC-042 | Checklists ASVS 5.0 L2 y MASVS v2 L1+RESILIENCE en el repo (§18.5) | BLK-F1-034, BLK-F3-010 | TST-110 |
| SEC-043 | DTOs explícitos, límites de tamaño, verificación de tipo y del perfil cerrado del JPEG (estructural), elimina… (§7.5, 14) | BLK-F1-023 | TST-093, TST-120 |
| SEC-044 | CSP estricta, cookies `__Host-` `SameSite=Strict`, `X-CSRF`, antiforgery (§8.2, 15.2) | BLK-F0-010 | TST-093 |
| SEC-045 | `AuditEntry` append-only con cadena por tenant, anclada diariamente (§5.6, 13.3) | BLK-F1-003 | TST-093 |
| SEC-046 | Defender for Cloud + alertas de exportación masiva, accesos sensibles, RLS, `Reject`, JIT (§16) | BLK-F3-010 | TST-093 |
| SEC-047 | Redacción por clasificación, HMAC de IDs, sin cuerpos ni parámetros SQL (§16) | BLK-F0-003 | TST-076 |
| SEC-048 | SQL General Purpose ZR (Hyperscale tras migración, ADR-019), PITR 35 días con backups ZRS, simulacro trimestr… (§19) | BLK-F1-034, BLK-F3-009 | TST-108 |
| SEC-050 | Dependabot, agentes IA (D52), Trivy (contenedores), PSRule (Bicep), ZAP en staging, licencias por PR (D52) (§18.4) | BLK-F0-001, BLK-F0-009, BLK-F3-010 | TST-109 |
| SEC-051 | Pentest externo antes de GA con alcance multi-tenant, offline y kiosco (§18.5) | BLK-F1-034, BLK-F3-010 | TST-110 |
| SEC-052 | Runbooks de incidente (fuga entre tenants, kiosco comprometido, filtración de selfies, ruptura de integridad) (§19.4) | BLK-F1-034, BLK-F3-010 | TST-093 |
| SEC-053 | Ramas protegidas, imágenes con *artifact attestations* de GitHub, EAS firmado, entornos sin datos productivos (§18.4) | BLK-F0-001, BLK-F0-009, BLK-F1-025 | TST-093 |
| SEC-054 | Manifiesto con SHA-256 por archivo + JWS ES256 con llave de Key Vault; enlace de descarga ≤ 24 h regenerable… (§5.7, 11.4) | BLK-F1-029, BLK-F1-030 | TST-045, TST-086 |
| SEC-055 | Rate limiting por tenant/usuario/dispositivo/kiosco con prioridades; pruebas de carga; cuota de Play Integrit… (§14, 20) | BLK-F1-011 | TST-093 |
| SEC-058 | Proceso de personal (fuera de la arquitectura) (§—) | — | TST-093 |
| SEC-059 | Inventario de residencia (§19.1) + salidas de `az` adjuntas en `infra/residency/` antes de desplegar prod (§19.1) | BLK-F0-008 | TST-093 |
| SEC-060 | Instrucción verificable + validación de destino en proxy de salida (anti-SSRF/DNS rebinding), cifrado con lla… (§19.5) | BLK-F3-013 | TST-100 |

## 4. Cobertura

| Lista | Resultado | Justificación |
|---|---|---|
| RF MVP sin bloque asignado (158 RF MVP) | **vacía** | — |
| RF MVP sin prueba | **vacía** | Los RF sin caso específico se verifican con TST-090 (aceptación por CA, gate en CI); los de reportes con TST-091 |
| NRM MVP sin RF (55 NRM MVP) | **vacía** | — |
| SEC/PRV MVP sin mecanismo en 05 (83 SEC/PRV MVP) | **vacía** | — |
| SEC/PRV MVP sin bloque (adicional) | SEC-058 | SEC-058 es un control de personal (contratación, capacitación, baja de accesos) fuera del software: 05 §17 lo declara así; su evidencia es documental (TST-093). |

## 5. Revisión manual (13-nov-2026)

- **Generación por reglas:** la columna `ENT / API` incluye entidades y grupos ligados a cualquier RN o RF del NRM; por eso aparecen vínculos indirectos legítimos pero amplios (p. ej. `ENT-PayrollExportLayout` en NRM-001 por la regla de redondeo RN-029). Se dejaron así para no ocultar dependencias; la lista completa por bloque está en 10 §3.7.
- **NRM sin RN** (NRM-008, 009, 011, 012, 055, 056, 060): son requisitos de integridad, conservación o acceso sin cálculo de jornada; los cubren mecanismos de 05 (§5, §8, §9.2), entidades de 06 y pruebas de integridad/privacidad (TST-041…047, 071…074). No es un hueco.
- **NRM de Fase 2/Futuro** (NRM-013, 017, 052, 054, 059) pueden no tener RF, RN o TST: su bloque está en F4 o en el backlog de 10 §3.5.
- **Pruebas genéricas:** TST-090 (aceptación por CA de RF), TST-093 (D/C/E de SEC/PRV) y TST-091 (métricas contra datos dorados) cierran la cobertura de RF y SEC/PRV sin caso específico; son *gates* verificables en CI (`tools/check_rf_tests.py`, `tools/check_sec_tests.py`, a crear en BLK-F0-001), no comodines: un RF o SEC/PRV listado ahí sin prueba nombrada rompe el gate.
- **Trazas que dependen de otros documentos:** las celdas `RF` dependen de la columna "Traza" de 02 y las `RN` de 03 §14; si cambian, se regenera este archivo.

