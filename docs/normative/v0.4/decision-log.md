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
- **2026-12-17 — Dueño del esquema `retention` (resolución del dueño en el PR #48).**
  - *Contexto:* la `PREGUNTA ABIERTA` anotada el 14-dic-2026 en 06 §8 y en Pendientes: con `jornada_retention_role` como dueño del esquema, el rol podía dar `GRANT EXECUTE` sobre un procedimiento firmado a otro principal y hacer `ALTER PROCEDURE` para cambiar sus validaciones (tenant, `IsHeld()` de D28, folio de D56), lo que contradice el límite de ejecución de TST-119 (c) y (d).
  - *Opción elegida:* el esquema y sus procedimientos son de `jornada_retention_owner`, usuario dedicado `WITHOUT LOGIN`, distinto de `dbo`, del dueño de las tablas de negocio y de las identidades de ejecución y despliegue. `jornada_retention_role` recibe solo `EXECUTE` procedimiento por procedimiento, sin delegación, `ALTER`, `CONTROL`, `IMPERSONATE` ni DML general, más el acceso acotado de `PA-021-19` (06 §8). Se conserva la firma de módulo con permisos mínimos, sin `EXECUTE AS OWNER`; la firma se verifica después de cada modificación y el despliegue se detiene si no se puede restablecer.
  - *Decide:* el dueño, sin `D##` nueva (registro §3).
  - *Implementación:* 05 §4.4, 06 §8 y TST-119 (pruebas con el rol real: no delega la ejecución ni modifica procedimientos, y un módulo sin firma no alcanza datos privilegiados). El PR de código de BLK-F1-033 actualiza la ayuda de prueba `CreateSignedPurgeProceduresAsync` (10). D56 y ADR-004 no cambian.
- **2026-12-19 — Procedimientos firmados para toda la supresión y para `PA-021-19` (resolución técnica del dueño en el PR #48).**
  - *Contexto:* las cinco `PREGUNTA ABIERTA` que dejó en el PR la aplicación de la resolución del 17-dic-2026: el DML directo del rol en las tablas Suppressible frente a «sin DML directo» de D56; los objetos de la tubería de datos personales fuera de la lista de `PA-021-19` (`ArcoResolution`, `ArcoCommandRun`, `LegalHoldCategory`) y el `INSERT` directo en `PurgeLogEntry`; `identity.TenantMembership` sin RLS; dónde y con qué ADR se implementa; y la verificación de la firma en el orden del DbMigrator.
  - *Opción elegida:* se conserva `jornada_retention_owner` `WITHOUT LOGIN`. D56 prevalece sobre la excepción de 05 §4.4 y 06 §5.1: toda supresión, también la de las Suppressible, pasa por procedimientos firmados como objetivo, y la concesión directa que aún da `PermissionScriptBuilder` queda como diferencia transitoria documentada hasta migrar consumidores y permisos de forma coordinada. El acceso de `PA-021-19` ya no se concede directo: va por procedimientos firmados, con las escrituras en `ArcoCommandRun` y `PurgeLogEntry` dentro de la transacción de la operación, sin `INSERT` general ni acceso a tablas completas. `TenantMembership` se lee con un procedimiento que exige el contexto del tenant, lo coteja con el de la operación y filtra en SQL. Cada firma aporta solo los permisos de su procedimiento, y el DbMigrator las verifica en un paso propio que detiene el despliegue si falla.
  - *Decide:* el dueño, sin `D##` nueva (registro §3).
  - *Implementación:* 05 §4.4, 06 §4.2, §5.1, §8 y §9.1, TST-119 (alteración, firma ausente, delegación, `TenantMembership` y escrituras sin `INSERT` general, con el rol real antes de la ejecución definitiva) y BLK-F1-033 (10), que entrega un ADR de implementación vinculado a D56 y ADR-004 antes del primer *host* operativo, con el *host* deshabilitado hasta completar permisos y pruebas. El PR #48 lleva solo la especificación; la migración y la evidencia van en los PR de código de BLK-F1-033. D56 y ADR-004 no cambian.

## Pendientes

- **Dictamen legal** (README §4.1, preguntas 1–10): horas extra contra jornada pactada, prueba plena con aceptación electrónica, triples, prima dominical en turnos que cruzan medianoche, incapacidad durante vacaciones, traslado de viajeros, art. 784 fr. VIII, clasificación de destinos de custodia (D47), excepción de correo (D42) y convenio de registro.
- **Firma** de `registro-de-aprobaciones.md`.
- **Resolución del 10-dic-2026, pendientes del dueño:** dictamen sobre RN-026, RN-027 y RN-071 (H-001, README §4.1 pregunta 11), que sigue pendiente y es condición de liberación del cálculo laboral afectado con datos reales (gate F1 → Piloto, 10 §5.3), no del desarrollo ni de las pruebas sintéticas; reabrir o no D52 para un SAST determinista y confirmar que el repositorio público es intencional (H-009, README §4.2 pregunta 12); ratificar ADR-004 y ADR-011 (H-008); anotar en `registro-de-aprobaciones.md` la fecha efectiva de ratificación de D54–D63 (la de la fusión de su PR; la fusión no sustituye la firma, el dictamen, la aceptación contractual ni la autorización de gastos); dominio oficial, responsable y suplente de privacidad, cuentas de ACS, Twilio, Google Play, Google Cloud, Apple y EAS, staging de Azure y licencias (QuestPDF, Play Integrity, driver nativo).
- **Alineación normativa de D54–D63** en PR de documentación aparte: 02/10/12 (cierre parcial de reportes, API-Timesheets, `ExecutiveViewer`, desacoplamiento web/móvil y orden del plan), 07 y ADR (importación por la API, `POST /exports/reports`, `MissingPunchEscalatedV1`), y 03 (RN-026, RN-027 y RN-071, H-001). **Prioridad en este backlog:** BLK-F2-011 (horas extra) se adelanta con P0 (H-002); el catálogo legal versionado de 01 §5.1 no acredita por sí solo el motor de horas extra. **Gate de alineación** (10 §5.1): ningún PR de código implementa un cambio incompatible con la especificación vigente hasta que se fusione el PR normativo correspondiente; lo incompleto se admite sin acreditarlo.
- **Coordinación de PR normativos:** #332 (H-006) y #333 (D54–D63) se coordinan: al fusionar uno, la rama del otro se actualiza con `main`, se regeneran `MANIFEST.json` y `CHECKSUMS_SHA256.txt` y se repiten las validaciones (`VALIDATION_OK`). #332 se fusionó primero (`712226b`, corrige 08 §4.5 por H-006): la rama de #333 se actualizó con `main` después de esa fusión, con el manifiesto y los checksums regenerados y las validaciones repetidas. Los PR de documentación normativa los fusiona solo el dueño. El PR #48 quedó resuelto el 12-dic-2026; el dueño del esquema `retention`, el 17-dic-2026, y el alcance de los procedimientos firmados, el 19-dic-2026 (Anotaciones); la ejecución definitiva de los procedimientos de retención sigue sujeta a D56 y BLK-F1-033.
- **Preguntas de producto** (README §4.2): empresas piloto, plan gratuito y precios, tenants suspendidos, kioscos revocados, horas semanales y presupuesto. El proveedor de SMS quedó resuelto en parte (D58: Twilio condicionado y canal deshabilitado hasta aprovisionarlo) y la retención de coordenadas resuelta (D56).
- **Punto de control STPS** (D44, 10 §2.8): al publicarse las disposiciones generales.

## Cómo registrar una decisión nueva

1. Anotarla aquí con fecha, contexto, opción elegida y quién decide.
2. Si la confirma el dueño, agregar la fila en `registro-de-aprobaciones.md`.
3. Incorporarla al README como `D##` (o como ADR) en un PR de documentación y regenerar el manifiesto (`tools/validate_contracts.py --update-manifest`).
