# Decision log

Las decisiones y su texto completo viven en `README.md` §1.3 (D1–D63); el alcance aprobado por el dueño, en `registro-de-aprobaciones.md`; las decisiones técnicas, en `docs/adr/`. Este archivo es el índice de estado y el lugar donde se anotan las decisiones nuevas antes de incorporarlas al README.

## Estado al 2026-12-12

| Tipo | Decisiones | Estado |
|---|---|---|
| Confirmadas por el dueño (aprobadas en sesión; firma pendiente, D49) | D1–D6, D8, D10–D14, D22–D24, D42–D44, D47, D48, D51–D63 (D54–D63: resolución del 10-dic-2026, entregada el 11-dic-2026; ratificación técnica al fusionar su PR, con fecha efectiva aparte) | Vinculantes; se reabren solo con ADR nuevo |
| Del coordinador | D7, D9, D15–D21, D25–D41, D45, D46, D49, D50 | Provisionales; se siguen, pero pueden reabrirse |
| ADR *Aceptado* | ADR-003, ADR-007, ADR-013, ADR-018, ADR-019 | Implementan decisiones del dueño |
| ADR *Propuesto* | El resto (principio aprobado o no, mecanismo propuesto) | Se siguen; pueden reabrirse sin ADR nuevo |
| ADR *Reemplazado* | ADR-010 (por ADR-019) | Historial |

## Anotaciones

- **2026-11-29 — Permisos de los procedimientos de retención.**
  - *Contexto:* 05 §4.4 pide que sobre append-only se actúe solo mediante procedimiento, y 06 §8 hace los procedimientos propiedad del rol, sin `EXECUTE AS OWNER`. Con dueños distintos, quien llama necesitaría DML directo en cada tabla (revisión de BLK-F0-004, #47).
  - *Opción elegida:* firma de módulo con certificado.
  - *Decide:* el dueño, en sesión (registro §3).
  - *Implementación:* el generador de BLK-F0-004 no da DML directo al rol fuera de las Suppressible. Los procedimientos firmados llegan con el bloque de retención.
- **2026-12-12 — PR #48 resuelto (resolución delegada del dueño).**
  - *Decide:* el dueño aprueba técnicamente los cambios normativos de BLK-F0-004 y ratifica la firma de módulo del 29-nov-2026, sin `D##` nueva (registro §3).
  - *Condiciones:* 06 §8 (tenant y alcance, legal hold, autorización y folio, auditoría; `Jornada.PurgeMode` no es autorización; volver a firmar al desplegar, clave privada protegida y sin secretos en logs; compuerta del DbMigrator que falla cerrada), 06 §4.2 (tablas de historia) y las pruebas negativas de TST-119.
  - *Sin cambio:* D56 y ADR-004. Los requisitos de ARCO y legal hold de D56 y la prueba real en staging siguen en BLK-F1-033; no se ejecutan purgas reales con esta aprobación.

## Pendientes

- **Dictamen legal** (README §4.1, preguntas 1–10): horas extra contra jornada pactada, prueba plena con aceptación electrónica, triples, prima dominical en turnos que cruzan medianoche, incapacidad durante vacaciones, traslado de viajeros, art. 784 fr. VIII, clasificación de destinos de custodia (D47), excepción de correo (D42) y convenio de registro.
- **Firma** de `registro-de-aprobaciones.md`.
- **Resolución del 10-dic-2026, pendientes del dueño:** dictamen sobre RN-026, RN-027 y RN-071 (H-001, README §4.1 pregunta 11), que sigue pendiente y es condición de liberación del cálculo laboral afectado con datos reales (gate F1 → Piloto, 10 §5.3), no del desarrollo ni de las pruebas sintéticas; reabrir o no D52 para un SAST determinista y confirmar que el repositorio público es intencional (H-009, README §4.2 pregunta 12); ratificar ADR-004 y ADR-011 (H-008); anotar en `registro-de-aprobaciones.md` la fecha efectiva de ratificación de D54–D63 (la de la fusión de su PR; la fusión no sustituye la firma, el dictamen, la aceptación contractual ni la autorización de gastos); dominio oficial, responsable y suplente de privacidad, cuentas de ACS, Twilio, Google Play, Google Cloud, Apple y EAS, staging de Azure y licencias (QuestPDF, Play Integrity, driver nativo).
- **Alineación normativa de D54–D63** en PR de documentación aparte: 02/10/12 (cierre parcial de reportes, API-Timesheets, `ExecutiveViewer`, desacoplamiento web/móvil y orden del plan), 07 y ADR (importación por la API, `POST /exports/reports`, `MissingPunchEscalatedV1`), y 03 (RN-026, RN-027 y RN-071, H-001). **Prioridad en este backlog:** BLK-F2-011 (horas extra) se adelanta con P0 (H-002); el catálogo legal versionado de 01 §5.1 no acredita por sí solo el motor de horas extra. **Gate de alineación** (10 §5.1): ningún PR de código implementa un cambio incompatible con la especificación vigente hasta que se fusione el PR normativo correspondiente; lo incompleto se admite sin acreditarlo.
- **Coordinación de PR normativos:** #332 (H-006) y #333 (D54–D63) se coordinan: al fusionar uno, la rama del otro se actualiza con `main`, se regeneran `MANIFEST.json` y `CHECKSUMS_SHA256.txt` y se repiten las validaciones (`VALIDATION_OK`). #332 se fusionó primero (`712226b`, corrige 08 §4.5 por H-006): la rama de #333 se actualizó con `main` después de esa fusión, con el manifiesto y los checksums regenerados y las validaciones repetidas. Los PR de documentación normativa los fusiona solo el dueño. El PR #48 quedó resuelto el 12-dic-2026 (Anotaciones); la ejecución definitiva de los procedimientos de retención sigue sujeta a D56 y BLK-F1-033.
- **Propiedad del esquema `retention`** (revisión del PR #48; decide el dueño antes del primer procedimiento real de BLK-F1-033): 06 §8 hace los procedimientos de `retention` propiedad de `jornada_retention_role`, pero el dueño de un esquema puede dar `GRANT EXECUTE` sobre un procedimiento firmado a otro principal y hacer `ALTER PROCEDURE` para cambiar sus validaciones (tenant, `IsHeld()` de D28, folio de D56). Con el rol como dueño del esquema no se cumplen «`EXECUTE` únicamente sobre los procedimientos autorizados» (06 §8, registro §3) ni TST-119 (c) y (d). La resolución del 12-dic-2026 sobre el PR #48 no la decidió; queda pendiente y BLK-F1-033 no crea procedimientos reales hasta que se decida.
- **Preguntas de producto** (README §4.2): empresas piloto, plan gratuito y precios, tenants suspendidos, kioscos revocados, horas semanales y presupuesto. El proveedor de SMS quedó resuelto en parte (D58: Twilio condicionado y canal deshabilitado hasta aprovisionarlo) y la retención de coordenadas resuelta (D56).
- **Punto de control STPS** (D44, 10 §2.8): al publicarse las disposiciones generales.

## Cómo registrar una decisión nueva

1. Anotarla aquí con fecha, contexto, opción elegida y quién decide.
2. Si la confirma el dueño, agregar la fila en `registro-de-aprobaciones.md`.
3. Incorporarla al README como `D##` (o como ADR) en un PR de documentación y regenerar el manifiesto (`tools/validate_contracts.py --update-manifest`).
