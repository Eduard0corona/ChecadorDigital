# BLK-F1-033 — Privacidad operativa pre-piloto: ARCO manual y legal hold mínimo

> **Estado (25-dic-2026):** en curso. Fusionadas esta nota con el plan de partes alineado a D56, la parte **33a-1** (PR #371: núcleo puro del legal hold, las categorías de datos y los días hábiles, §7), la parte **33a-2** (PR #381: núcleo puro ARCO, §8) la parte **33b-1** (PR #383: esquema de retención con el legal hold y sus categorías, las corridas y la bitácora de purga, y los dos MINOR de la revisión de #381, §9) y la parte **33b-2** (PR #391: esquema ARCO, las solicitudes, sus eventos, sus resoluciones autorizadas y las corridas de la herramienta, §10) la parte **33c-1** (PR #397: el contrato por categoría, la consulta `IsHeld()` de la retención legal y el MINOR de la revisión de #391, §11) y la parte **33c-2a** (PR #404: la tubería única de los datos personales, con la forma canónica de los ids y del resultado verificable, §12) y la parte **33c-2b** (PR #407: los eventos del legal hold, el inventario de categorías por almacén y su gate, y los dos MINOR de la revisión de #404, §13) y la parte **33d** (PR #410: la API del legal hold, el permiso `LegalHold.Manage` y los cuatro MINOR de la revisión de #407, §14) y la parte **33j-3** (PR #422: la pestaña "Retención por litigio" de UX-099 en la web, su entrada desde UX-090 y los tres MINOR de la revisión de #410, §15) y la parte **33i-1a** (PR #449: la primera rebanada del acceso: el miembro `DeliverAsync` del contrato, el paquete canónico `jornada-arco-access/v1` como exportación `ArcoAccess` del motor de BLK-F1-029 y la entrega de Notifications, con el plan de las rebanadas de 33i-1, §16) y la parte **33i-1c-1** (PR #450: los handlers completos de los doce almacenes de Organization, con su acceso, y los tres MINOR de la revisión de #449, §17) y la parte **33i-1c-2** (PR #452: los handlers completos de los cuatro almacenes de Scheduling, con su acceso, §18) y la parte **33i-1d-1** (PR #454: los handlers completos de los tres almacenes de Attendance y Reporting, con su acceso, y el MINOR de la revisión de #452, §19), la parte **33i-1b-1** (PR #456: los handlers completos de los seis almacenes del marcaje de TimeTracking, con su acceso, §20) la parte **33i-1e-1** (PR #458: los handlers completos de los ocho almacenes de Compliance con actos del titular: el convenio, los consentimientos, el DPA y las solicitudes ARCO, con su acceso, §21), la parte **33i-1b-2** (PR #460: los handlers completos de los cuatro almacenes de las correcciones, las notas y las señales de riesgo de TimeTracking, con su acceso, y el MINOR de la revisión de #456, §22) y la parte **33i-1d-2a** (PR #461: el handler completo del aviso de un faltante escalado de Notifications, con su acceso, §23), y la parte **33i-1e-2a** (PR #463: los handlers completos de los cuatro almacenes de Compliance de la bitácora, su red, el legal hold y la bitácora de purga, con su acceso, y el MINOR de la revisión de #461, §24), y la parte **33i-1e-2b** (PR #464: los handlers completos de los dos almacenes de Requests, los pasos de las aprobaciones y sus notas, con su acceso, §25), y la parte **33i-1e-3** (PR #475: los handlers completos de los dos almacenes de Requests que creó BLK-F2-004 parte 4b, las delegaciones y los escalamientos de las aprobaciones, con su acceso, §27), y una corrección (PR #474: una sola entrega de acceso a la vez por solicitud ARCO, §26), y la parte **33i-1e-4** (PR #478: los handlers completos de los dos almacenes de Requests que creó BLK-F2-004 parte 4e-1, las solicitudes y sus eventos, con su acceso, §28), y la parte **33g-1a** (PR #515: el cimiento de la supresión privilegiada: el dueño dedicado del esquema `retention`, la firma y la verificación de firmas del DbMigrator con el inventario de ADR-IMP-015, y el primer procedimiento firmado, con el plan de las rebanadas de 33g-1, §29). y la parte **33g-1b** (PR #518: las lecturas de la tubería y de `IsHeld()` por cinco procedimientos firmados más y la composición, deshabilitada, del *host* de retención, con los dos seguimientos de #515 en §29, §30) y la parte **33g-1c** (PR #519: las escrituras de la operación, la bitácora de purga, el resumen de la corrida y la ejecución ARCO, por cuatro procedimientos firmados más, §31). y la parte **33g-1d** (PR #520: la bitácora de auditoría de la tubería, la cabeza, la entrada y su red, por tres procedimientos firmados más, y los dos MINOR de la revisión de #519, §32). y la parte **33g-1e** (PR #522: `Location` y `Network` de TimeTracking: sus handlers, con el acceso, y tres procedimientos firmados de supresión, uno por almacén, que omiten disputas, revisiones abiertas y lo retenido; por la corrección de la revisión 1 fallan cerrados: ninguna corrida y ningún borrado real, solo el acceso y el simulacro de una solicitud, §33). Y la parte **33g-1e2** (PR #523: los legal holds evaluados dentro de los procedimientos de supresión de ubicación y red, con la regla de `LegalHolds.Covers` y pruebas de paridad con el dominio; habilita el borrado de una solicitud ARCO; la corrida y los envíos rechazados sin trabajador siguen diferidos con BLK-F2-001, §34) y la parte **33g-1f-1** (PR #525 y #526: la frontera firmada en fallo cerrado de la red de la bitácora, §35) y la parte **33g-1f-2a** (PR #527 y #528: el retiro de la concesión directa transitoria del rol de retención en nueve de las doce tablas, §36). En este PR: la parte **33g-1f-2b** (el retiro de las tres que quedaban, con la frontera firmada en fallo cerrado de las notificaciones y el bloqueo de las notas de solicitud; el rol ya no tiene DML directo sobre ninguna tabla, §37).
>
> **Qué es** (10 BLK-F1-033): que los derechos ARCO y el congelamiento de la supresión existan **desde el primer dato personal real**, no desde GA (auditorías A-03 y A-04). Dos piezas: (1) **ARCO manual** con canal de solicitud, roles (el empleador es el responsable que resuelve; Jornada, el encargado que asiste y reenvía), verificación de identidad, `ArcoRequest` con temporizadores (PRV-018), bloqueo cuando aplica (PRV-020), bandeja mínima de RH, runbook con la matriz de 08 §4.10 y comandos supervisados `jornada-admin arco <acceso|rectificar|bloquear|suprimir|oponer>`; (2) **legal hold mínimo**: `ENT-LegalHold`, alta y levantamiento en API-Privacy-Admin con bitácora, y la verificación `IsHeld()` que **todo** proceso de supresión invoca (D28). Implementa PRV-018…021 (manual), PRV-020, PRV-025, RF-AUT-008 (mínimo), D28; `ENT-ArcoRequest`, `ENT-LegalHold`, `ENT-AuditEntry`; API-Privacy-Admin. Terminado cuando: TST-073 (con un job de supresión de prueba) y TST-098 (simulacros de los cuatro derechos, procedentes e improcedentes, con evidencia fechada); y TST-119 (a)–(g), que el PR #48 propone para 11 y asigna a este bloque, cuando #48 se fusione. Depende de BLK-F1-002 y BLK-F1-020, ya en `main`. Ningún job de supresión se habilita en producción sin este bloque, y BLK-F1-034 no abre la segunda semana del pentest sin él.
>
> **Cómo se entrega (D56, README §1.3, vinculante desde que el dueño fusionó #333 el 12-dic-2026):** se inicia de inmediato con **entrega parcial** para los almacenes que ya existen. Los criterios de selfies (BLK-F1-023), dispositivos (BLK-F1-011), ausencias e incapacidades (BLK-F2-010), notificaciones (BLK-F1-021) y los demás almacenes futuros quedan pendientes en sus bloques, y **el tratamiento integral no se declara terminado** mientras falten categorías o pruebas. Este plan sustituye al borrador de planeación del 9-dic-2026, escrito antes de D56.
>
> **Plan de partes.** Marcas: **[#48]** la ejecución definitiva (staging y producción) espera que el mecanismo del PR #48 (procedimientos de retención firmados con certificado, `EXECUTE` limitado, sin DML directo) se resuelva y lo ratifique el dueño; el desarrollo y las pruebas en CI no esperan. **[docs]** espera el PR de documentación con las claves de los plazos en el catálogo (§5, pregunta 1). **[espera X]** espera otro bloque o decisión.
>
> 1. **33a-1 — núcleo puro** (§7, PR #371): legal hold acotado por D56 (persona, centro, razón social o tenant; categorías explícitas; periodo opcional), su ciclo (`Active` → `Released`, con revisión) y la regla pura de `IsHeld()`; `DataCategory` (las 10 de 06); calendario de días hábiles. Sin esquema ni endpoints.
> 2. **33a-2 — núcleo ARCO** (§8, PR #381): los 8 estados de 06 y su máquina; los plazos de D56 como argumentos (reenvío ≤ 3 días hábiles, alerta preventiva el día hábil 15, determinación en 20, ejecución en 15 más; la ampliación se registra y se justifica, una vez y nunca automática); canales (portal del trabajador o extrabajador, RH, recibida por Jornada como encargado) con folio; la matriz de 08 §4.10 como datos: **procedencia propuesta** por categoría con su fundamento, que decide el responsable; la resolución autorizada por categoría con su SHA-256 sobre JCS; las finalidades propias de Jornada separadas de las del empleador.
> 3. **33b-1 — esquema de retención** (§9, PR #383): `compl.LegalHold` (con sus categorías), `compl.RetentionRun` y `compl.PurgeLogEntry` (append-only con borrado de retención), con RLS, clases de tabla y restricciones escritas desde el dominio de 33a-1.
> 4. **33b-2 — esquema ARCO** (§10, PR #391): `compl.ArcoRequest` (UQ por folio), `compl.ArcoRequestEvent`, `compl.ArcoResolution` y `compl.ArcoCommandRun` (append-only), con RLS.
> 5. **33c — contrato por categoría y gate de CI**, en dos partes:
>    - **33c-1** (§11, PR #397): `IPersonalDataHandler` e `IRetentionHandler` en `Compliance.Contracts.Retention` con sus firmas fijas (§2), y `ILegalHoldQueries.IsHeldAsync` (con las adscripciones de Organization; falla cerrado). Sin implementaciones en otros módulos.
>    - **33c-2**, partida en dos por tamaño (cerca de 1 500 líneas por PR): la tubería con sus pruebas sobre SQL llena una parte, y el inventario, el gate y los eventos no dependen de ella.
>      - **33c-2a** (§12, PR #404): la tubería única (`dry-run`, candado por tenant, idempotencia, `HeldSkipped`, `PurgeLogEntry`, `AuditEntry`, y el filtro de retención legal sobre `IsHeldAsync`), la forma canónica de los ids de `ItemsSha256` y la del resultado verificable (`OutputSha256`).
>      - **33c-2b** (§13, PR #407): `LegalHoldPlacedV1`/`LegalHoldReleasedV1`, el inventario de categorías por almacén (con los almacenes operativos marcados como tales) y la prueba de arquitectura que lo contrasta con los `IPersonalDataHandler` registrados.
> 6. **33d — API de legal hold** (§14, PR #410): `GET`/`POST /legal-holds` y `POST /legal-holds/{id}/release`, con reautenticación, `Idempotency-Key`, el permiso nuevo `LegalHold.Manage` en la matriz, bitácora, outbox, OpenAPI y suite de aislamiento. La revisión sigue como propuesta a 07 (§6) y no tiene endpoint.
> 7. **33e-1 — ARCO, recepción y bandeja:** `POST`/`GET /me/arco-requests`, `POST /arco-requests` (RH, y lo que recibe Jornada), `GET /arco-requests?status=&dueBefore=` y `GET /arco-requests/{id}`; el contacto `privacidad@<dominio-oficial>` configurable (§1). **[docs]**
> 8. **33e-2 — ARCO, ciclo de vida:** `verify-identity`, `extend` (con motivo), `respond` (la resolución autorizada del responsable), `mark-effected`, `reject` y el reenvío del encargado con constancia; `InvalidStateTransition`, `RequestAlreadyResolved`, `ConflictOfInterest`. **[docs]**
> 9. **33f — `ArcoDeadlineJob`:** por tenant: reenvío, alerta del día 15, vencida después del día 20 y recordatorio de ejecución; eventos sin datos personales para N-32 (la entrega llega con BLK-F1-021). **[docs]**
> 10. **33g-1 — supresión privilegiada:** procedimientos `retention.*` firmados con certificado (decisión del dueño del 29-nov-2026, nota de BLK-F0-004 §7, y PR #48) y los handlers de TimeTracking para `Location` y `Network` (omiten disputas, revisiones abiertas y lo retenido), con TST-119 (a)–(k) (11, desde #48). El dueño del esquema ya no está pendiente: es `jornada_retention_owner` (resolución del 17-dic-2026; §5, pregunta 10), y el mecanismo lo fijan las del 19 y del 22-dic-2026 y ADR-IMP-015. Partida en seis rebanadas, más una de seguimiento (§29):
>     - **33g-1a** (§29, PR #515): el dueño del esquema, la firma y la verificación del DbMigrator con el inventario, y el primer procedimiento (la cuenta del trabajador);
>     - **33g-1b** (§30, PR #518): las lecturas de la tubería y la composición del *host* de retención;
>     - **33g-1c** (§31, PR #519): las escrituras de la operación (`ArcoCommandRun`, `PurgeLogEntry`, `SummaryJson`);
>     - **33g-1d** (§32, PR #520): la bitácora (`AuditEntry`, `AuditEntryNetwork`, `AuditChainHead`);
>     - **33g-1e** (§33, PR #522): `Location` y `Network` de TimeTracking (`time.PunchLocation`, `time.PunchNetwork` y `time.RejectedSubmission`): acceso, autorización y simulacro; la supresión falla cerrada hasta 33g-1e2 y BLK-F2-001;
>     - **33g-1e2** (§34, PR #523): los legal holds dentro de los procedimientos de borrado, con paridad con el dominio, y el borrado de una solicitud ARCO de ubicación y red; la corrida y la pregunta 110 quedan con BLK-F2-001;
>     - **33g-1f-1** (§35, PR #525 y su corrección #526): la frontera firmada de la red de la bitácora (`compl.AuditEntryNetwork`) en fallo cerrado: su cancelación ARCO anticipada no procede (08 §4.10, resolución de las preguntas 115 a 117) y la supresión ARCO de `Network` termina por la tubería con la red elegible de los marcajes;
>     - **33g-1f-2a** (§36, PR #527 y #528): el retiro de la concesión directa transitoria en las nueve tablas sin consumidor del DML directo (`time.PunchLocation` y `time.PunchNetwork`, que ya van por sus procedimientos, y siete cuyos caminos fallan cerrados o no aplican); quedan `notif.Notification`, `notif.NotificationDelivery` y `compl.AuditEntryNetwork` (preguntas 118 y 120);
>     - **33g-1f-2b** (§37, este PR): el retiro final de la concesión directa (`compl.AuditEntryNetwork`, `notif.Notification` y `notif.NotificationDelivery`), la frontera firmada de las notificaciones, que rechaza las dos ramas, y el bloqueo de la cancelación de las notas de solicitud (preguntas 118 a 122, resueltas). **[#48]** para staging.
> 11. **33g-2 — TST-073** con un job de supresión de prueba (solo en pruebas) y RF-AUT-008 CA1 en su parte mínima. **[#48]** para repetirla en staging.
> 12. **33h-1 — herramienta administrativa:** `jornada-admin` como **contenedor privado en Azure** con identidad administrada y permisos mínimos, sin acceso SQL general (D56); `arco suprimir|bloquear` con tenant, alcance, folio, resolución autorizada, `dry-run`, `IsHeld()`, control de concurrencia, idempotencia, `AuditEntry` y resultado verificable (salida canónica con su SHA-256); Bicep del contenedor. **[#48]** **[espera 8c-2b]** (acceso a la red privada, decisión del dueño en BLK-F0-008).
> 13. **33h-2 — `rectificar` y `oponer`:** la propuesta de corrección de BLK-F1-019 y el cambio del método o la regla de verificación asignada. **[#48]** para staging.
> 14. **33i-1 — acceso, JSON:** el acceso de cada `IPersonalDataHandler` y el paquete `ArcoAccess` del motor de exportación (BLK-F1-029), en rebanadas por módulo (§16):
>     - **33i-1a** (§16, PR #449): el miembro `DeliverAsync` del contrato, la forma canónica `jornada-arco-access/v1`, el paquete `ArcoAccess` en el motor y la entrega de Notifications;
>     - **33i-1b-1** (§20, PR #456): TimeTracking, el marcaje (`Punch`, `PunchAttempt`, `PunchAnnotation`, `PunchStatusChange`, `EmployeePunchState` y `PunchView`); **[#48]** para la disociación de `EmployeePunchState` en staging;
>     - **33i-1b-2** (§22, PR #460): TimeTracking, las correcciones, las notas y las señales de riesgo (`PunchCorrection`, `PunchCorrectionEvent`, `PunchNote` y `RiskSignal`), con el MINOR de la revisión de #456; **[#48]** para la disociación de las notas y la supresión, el borrado y la disociación de las señales en staging;
>     - **33i-1c-1** (§17, PR #450): Organization, con los tres MINOR de la revisión de #449;
>     - **33i-1c-2** (§18, PR #452): Scheduling;
>     - **33i-1d-1** (§19, PR #454): Attendance y Reporting, con el MINOR de la revisión de #452;
>     - **33i-1d-2:** Integrity y el aviso escalado de Notifications, partida en dos porque Integrity espera la `PREGUNTA ABIERTA` 47 y el aviso no:
>       - **33i-1d-2a** (§23, PR #461): el aviso de un faltante escalado (`notif.MissingPunchEscalationNotice`, `Requests`);
>       - **33i-1d-2b:** Integrity (`integ.LedgerEntry` e `integ.ChainHead`), que espera la `PREGUNTA ABIERTA` 47;
>     - **33i-1e:** Compliance y Requests, partida por tamaño:
>       - **33i-1e-1** (§21, PR #458): los ocho almacenes de Compliance con actos del titular (el convenio, los consentimientos, el DPA y las solicitudes ARCO);
>       - **33i-1e-2:** la bitácora, el legal hold, la bitácora de purga y Requests, partida otra vez en dos por tamaño:
>         - **33i-1e-2a** (§24, PR #463): los cuatro almacenes de Compliance (`AuditEntry`, `AuditEntryNetwork`, `LegalHold` y `PurgeLogEntry`); **[#48]** para la supresión de `AuditEntryNetwork`;
>         - **33i-1e-2b** (§25, PR #464): Requests (`ApprovalStep` y `RequestNote`); **[#48]** para la supresión y la disociación de `RequestNote`;
>       - **33i-1e-3** (§27, PR #475): Requests, las dos tablas de BLK-F2-004 parte 4b (`ApprovalDelegation` y `ApprovalEscalation`), antes de que sus partes 4c y 4j escriban datos reales;
>       - **33i-1e-4** (§28, PR #478): Requests, las dos tablas de BLK-F2-004 parte 4e-1 (`Request` y `RequestEvent`), antes de que el primer subtipo (BLK-F2-005) escriba una solicitud con datos reales;
>     - **33i-1f:** Identity.
>
>     Cada rebanada escribe completos los handlers de sus almacenes (`SUPUESTO` de §16, que responde la `PREGUNTA ABIERTA` 27 sin cerrarla). `Location` y `Network` siguen en 33g-1.
> 15. **33i-2 — acceso, PDF y entrega**, y `jornada-admin arco acceso`. **[espera 29h]** (licencia de QuestPDF, D62).
> 16. **33j-1 — portal del trabajador:** UX-043 `/mi/privacidad` en web; la variante móvil va en paralelo con la app (D60).
> 17. **33j-2 — web de RH:** UX-099 "Solicitudes ARCO".
> 18. **33j-3 — web** (§15, este PR): UX-099 "Retención por litigio" (lista con filtros y cursor, detalle, "Nuevo congelamiento" y "Levantar" con reautenticación, `Idempotency-Key` e `If-Match`) y su entrada desde UX-090; deja el lugar de la pestaña "Solicitudes ARCO" de 33j-2.
> 19. **33k — runbook:** `docs/privacy/arco-manual.md` (roles, contacto configurable, responsable operativo y suplente, plantillas para el abogado, reenvío, uso de la herramienta) y `docs/privacy/evidence/`.
> 20. **33l-1 — simulacros en CI:** TST-098 (a)–(f) sobre los almacenes existentes con datos sintéticos y evidencia fechada; TST-073; registro en los gates solo de lo cubierto por completo.
> 21. **33l-2 — simulacro en staging real** antes del piloto, operado por el responsable designado (D56). **[#48]** **[espera staging]** (BLK-F0-008 8c-2b y BLK-F1-034).
>
> **Fuera del bloque** (10 y D56): búsqueda automática en todos los almacenes, supresión verificable con constancia y "eliminar mi cuenta" (BLK-F3-006, TST-074); UI completa de retención, `RetentionJob` real, bloqueo de lectura restringida (PRV-024) y disociación al vencer (BLK-F2-001); la entrega de notificaciones N-32 (BLK-F1-021); "ARCO por vencer" en UX-070; los handlers de los almacenes que aún no existen (cada bloque integra el suyo antes de usarse con datos reales, D56); la marca de retención legal en el manifiesto del paquete probatorio (BLK-F1-030); el pentest (BLK-F1-034); el texto legal de las plantillas y del aviso (abogado).

## 1. Decisiones de D56 que rigen el bloque

- **Inicio y entrega parcial.** Se construye sobre Compliance, ADR-004 y los controles SQL existentes. Cada parte declara qué categorías y almacenes cubre; el cierre (33l) dice cuáles quedan pendientes y en qué bloque, y no declara terminado el tratamiento integral.
- **Contacto:** `privacidad@<dominio-oficial>`, **configurable**; el dominio está pendiente y el código nunca lo escribe (hoy ningún archivo de `src/` lo tiene: el aviso usa la variable `{contacto_de_datos}`, `PrivacyNoticeTemplates.cs:40-42`). D58 aclara que `privacidad@` es una dirección propuesta, no una cuenta existente.
- **Responsable operativo en el piloto:** el dueño, sujeto a designación formal, con un suplente que él designe. Es operación, no código: el runbook (33k) lo nombra y la herramienta (33h-1) solo la opera la persona designada.
- **Recepción:** portal del trabajador o extrabajador y RH, con folio y verificación de identidad (08 §4.10 paso 2).
- **Plazos operativos, sujetos a dictamen:** reenvío al empleador responsable en ≤ 3 días hábiles (compromiso interno: no reinicia ni amplía el plazo legal), alerta preventiva el día hábil 15, determinación en 20 días hábiles y ejecución en 15 días hábiles más. Las ampliaciones se registran y se justifican; **nunca son automáticas**. De dónde salen los números: §4 (`SUPUESTO` 1 y 2) y §5 (pregunta 1).
- **Roles:** el empleador suele ser el responsable y Jornada el encargado; se distinguen las finalidades propias de Jornada (33a-2, §5 pregunta 9).
- **Herramienta administrativa:** contenedor privado en Azure con identidad administrada y permisos mínimos, operado por el responsable designado, sin acceso SQL general a producción. Reutiliza el mecanismo del PR #48, que debe resolverse y ratificarse **antes de la ejecución definitiva**. Cada operación lleva tenant, alcance, folio, resolución autorizada, `dry-run`, validación de retención legal, control de concurrencia, idempotencia, auditoría y resultado verificable. **El operador ejecuta la resolución del responsable; no decide la procedencia.**
- **Contrato por categoría** (`IPersonalDataHandler`) para acceso, rectificación, bloqueo, supresión o disociación, retención, retención legal y auditoría; todo módulo nuevo con datos personales lo integra antes de usarse con datos reales; un **gate de CI** contrasta el inventario de categorías con los mecanismos registrados y no sustituye pruebas reales. Su relación con `IRetentionHandler` se fija en §2.
- **Simulacros** en CI con datos sintéticos y evidencia fechada; **repetición obligatoria en staging real** antes del piloto (33l-1 y 33l-2).
- **Retención legal** limitada al alcance necesario y autorizado (persona, unidad, razón social, periodo o categoría), **nunca toda la información de una persona por defecto**; crear, revisar y levantar exige autorización y bitácora. Por eso el `SUPUESTO` 8 del borrador ("el hold cubre todas las categorías") queda **sustituido** (§4).
- **Retención:** se conserva la tabla de 08 §4.4 (registros laborales 5 años después de la baja; coordenadas 90 días por defecto salvo retención justificada, que es la disputa o la retención legal de D34; selfies 90 días configurables 30–180; IP y telemetría 1 año; cuenta activa + 90 días; PITR 35 días), pendiente de validación jurídica. Este bloque no ejecuta la retención por plazo (es de BLK-F2-001); sus plazos los usa la propuesta de procedencia de 33a-2.

## 2. El contrato por categoría: `IPersonalDataHandler` e `IRetentionHandler`

D56 deja a esta nota fijar la relación entre el contrato por categoría que pide y el `IRetentionHandler` de 05 (§9.2 y la fila PRV-023..026 de §17) y 06 §8. **Decisión:**

1. **`IRetentionHandler` conserva su nombre y su papel de 05:** es la faceta de **retención por plazo** de una categoría en un almacén: con la política vigente (`compl.RetentionPolicy`) selecciona lo vencido y lo suprime, lo disocia o lo bloquea. Es lo que recorre `RetentionJob` (BLK-F2-001).
2. **`IPersonalDataHandler` es el contrato completo por categoría y almacén, y extiende al anterior** (`IPersonalDataHandler : IRetentionHandler`). Agrega lo que pide un titular: el **acceso** (lo que recibe), la **rectificación** (cómo se corrige: evento de corrección, edición con bitácora o "no aplica" con fundamento), el **bloqueo** y la **supresión o disociación por titular** que ordena una resolución ARCO. Cada operación que no aplica a la categoría se declara como tal, con su fundamento de 08 §4.10, en lugar de omitirse.
3. **La retención legal y la auditoría no las implementa el módulo:** las pone la tubería de Compliance, igual para los dos disparadores (plazo o resolución). La tubería es la única entrada a las operaciones que escriben o entregan datos y aporta tenant (RLS) y alcance; folio o corrida; resolución autorizada o política; `dry-run` primero (cuenta sin tocar); un candado de aplicación por tenant compartido con el alta y el levantamiento de holds (control de concurrencia); idempotencia por operación, folio o corrida, categoría y almacén; el filtro de retención legal, que es la regla pura `LegalHolds.Covers` de 33a-1 evaluada con las adscripciones de Organization; `PurgeLogEntry` (con `HeldSkipped`) y `AuditEntry`; y el resultado verificable (conteos y SHA-256 de los ids afectados en forma canónica). El handler **consulta ese filtro** por cada candidato o lo traduce a su consulta, como pide 06 ENT-LegalHold ("todo `IRetentionHandler` consulta `IsHeld(...)` y omite"), y nunca decide la procedencia.
4. **Consecuencias.** (a) Un módulo registra un handler por categoría y almacén, siempre como `IPersonalDataHandler`: no hay retención sin ARCO, y registrar solo un `IRetentionHandler` lo reporta el gate. (b) La supresión por plazo y la supresión por resolución (`jornada-admin arco suprimir`) ejecutan **el mismo código** del módulo. (c) El `IPersonalDataSource` del borrador (acceso, 33i-1) se funde en `IPersonalDataHandler`: no hay un tercer contrato.
5. **Inventario y gate (D56).** Compliance publica el inventario de categorías por almacén (las 10 de `DataCategory`, cada una con sus almacenes y el bloque que los construye; tabla de abajo). Una prueba de arquitectura (33c-2) contrasta el inventario con los `IPersonalDataHandler` de los ensamblados de `src/`: toda pareja categoría-almacén con datos tiene handler o figura como pendiente con su bloque, y ningún handler declara una pareja fuera del inventario. El gate prueba que el mecanismo existe, no que funcione: eso lo prueban TST-073 y TST-098.

Forma orientativa (las firmas las fijó 33c-1, §11):

```csharp
public interface IRetentionHandler
{
    DataCategory Category { get; }
    PersonalDataStore Store { get; }                       // Sql, Blob, Device…
    Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken);
}

public interface IPersonalDataHandler : IRetentionHandler
{
    Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken);
    RectificationRoute Rectification { get; }              // CorrectionEvent, AuditedEdit, NotApplicable (con fundamento)
    Task<PersonalDataResult> BlockAsync(PersonalDataContext context, CancellationToken cancellationToken);
    Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken);
}
// Los contextos llevan tenant, titular o selección, folio o corrida, dry-run y el filtro de retención legal; la tubería escribe PurgeLogEntry y AuditEntry.
```

**Categorías y almacenes hoy** (lo que la entrega parcial cubre). Se verificó contra `main` al 12-dic-2026 en dos pasadas: tabla por tabla contra `db/security/table-classes.json`, y columna por columna en las instantáneas de los modelos EF (`*ModelSnapshot.cs`), buscando toda columna que nombre a una persona: `EmployeeId`, `UserId`, `OwnerId`/`TargetId` de tipo `Employee`, nombres, contacto, IP y dispositivo.

| Categoría | Almacenes que existen | Pendiente (bloque) |
|---|---|---|
| `TimeRecord` | `time.Punch`, `PunchAttempt`, `PunchAnnotation`, `PunchStatusChange`, `PunchCorrection`, `PunchCorrectionEvent`, `PunchNote`, `EmployeePunchState`, `PunchView` (proyección); `integ.LedgerEntry` y su `integ.ChainHead` por trabajador; `att.WorkdayRecord`, `att.MissingPunch`; `compl.AgreementAcceptance`, `ConsentEvent`, `EmployeeAgreementStatus`; la identificación de `org.Employee`; los agregados de `rep.DailyEmployeeFact` | resumen semanal y objeciones (BLK-F1-028) |
| `Requests` | `req.ApprovalStep`, `req.RequestNote` | solicitudes e incidencias (BLK-F2-004, F2-005, F2-008) |
| `Location` | `time.PunchLocation` | — |
| `Selfie` | — | BLK-F1-023 |
| `Network` | `time.PunchNetwork`, `time.RejectedSubmission` (`ClaimedEmployeeId`, `SourceIpHash`; 06 §8 la pone en IP), `compl.AuditEntryNetwork` | — |
| `RiskSignals` | `time.RiskSignal` | — |
| `HealthDocuments` | — | BLK-F2-010 |
| `Audit` | `compl.AuditEntry` | — |
| `Account` | el esquema `identity` completo (usuarios, membresías, códigos de activación, inicios de sesión, passkeys y tokens de OpenIddict), `org.Invitation`, el contacto de `org.Employee` | tokens de push y credenciales de kiosco (BLK-F1-021, BLK-F2-002) |
| `Notifications` | — | BLK-F1-021 |
| Dispositivos (06 §8, sin valor en `DataCategory`) | — | BLK-F1-011 (§6) |

Las demás tablas que nombran a una persona y no tienen fila arriba:

- **Asignaciones de Scheduling a una persona**:
  - `sched.ScheduleAssignment` con `TargetType = 'Employee'`;
  - `sched.HybridPattern` con `OwnerType = 'Employee'`;
  - `sched.WorkModeAssignment` (`EmployeeId`, la modalidad y `TeleworkAgreementRef`, la referencia al convenio de teletrabajo del art. 330-B).

  `SUPUESTO:` son parte del registro de jornada (el horario y la modalidad pactados): el handler de Scheduling (33c) las entrega en el acceso ARCO dentro de `TimeRecord`. La disociación conserva las filas seudónimas y borra `TeleworkAgreementRef`, que puede identificar a la persona.
- **Relaciones seudónimas de `org`**:
  - `Employment` (con `EmployeeNumber`), `EmployeeAssignment`, `ManagerAssignment` y `ManagerClosure`;
  - `TeamMembership` y el líder de `Team` (`LeaderEmployeeId`);
  - el responsable de `WorkSite` (`ResponsibleEmployeeId`);
  - `RoleAssignment` y `PolicyGroupMembership`.

  La disociación de 06 §8 las conserva (solo borra los datos personales de `Employee`). `SUPUESTO:` el handler de Organization (33c) las incluye en el acceso ARCO dentro de `TimeRecord`, junto con la identificación de `org.Employee`.
- **Operativas de 06 §8** (sin valor en `DataCategory`): `api.IdempotencyRecord` (24 h), `rep.ExportJob` y `rep.ExportFile` (los archivos, 7 días), `att.RecalcQueue` y el `outbox`/`inbox`. Conservan su limpieza propia y no entran a una resolución ARCO por categoría. `SUPUESTO:` 33c las lista en el inventario como operativas, para que el gate las conozca y ningún handler las reclame.
- **Columnas de atribución** de quien hizo algo en tablas de configuración o de otra persona: `CreatedByUserId`, `UpdatedByUserId`, `PublishedByUserId`, `GrantedByUserId`, `RevokedByUserId`, `AcceptedWarningsByUserId`, `LegalWarningAcceptedByUserId`, `RequestedByUserId`, `DecidedByUserId`, `FirstApprovedByUserId` y `SecondApprovedByUserId`. `SUPUESTO:` pertenecen a `Audit`. El acceso ARCO del usuario las lista, y la supresión no las borra mientras dure la bitácora (5 años, 06 §8), porque sostienen quién hizo cada acto.
- **`compl.DpaAcceptance`**: la acepta un administrador del tenant (`AcceptedByUserId`, `SignatoryName`), no un trabajador. Entra en `Account` con su cuenta.
- **El empleador persona física y su representante legal** (`org.Employer.LegalName` con `PersonType` física, `LegalRepresentativeName`; `plat.PublicVerificationRecord.EmployerLegalName`): no son datos de un trabajador. Quedan con las finalidades propias de Jornada como responsable, que siguen como `PREGUNTA ABIERTA` (§5).

## 3. Lo que ya existe y se reutiliza (verificado contra `main` en `bd04e67`)

El borrador citaba líneas que ya se movieron; estas son las vigentes.

- **Permisos:** `Retention.View`, `Retention.Manage`, `Arco.SubmitOwn`, `Arco.View`, `Arco.Resolve` en `src/BuildingBlocks/Jornada.SharedKernel/Authorization/Permissions.cs:174-189` y su matriz en `PermissionMatrix.cs:163-172` (API-Admin-Policies y API-Privacy-Admin). **No existen** `LegalHold.Manage` (06 ENT-LegalHold) ni `BlockedData.Read` (06 §8): llegan con 33d y con BLK-F2-001.
- **Acceso ARCO como exportación:** `ExportJobKind.ArcoAccess` en `src/Modules/Reporting/Jornada.Modules.Reporting/Domain/Exports/ExportJobs.cs:21` y en `Reporting.Contracts/IntegrationEvents/ExportEvents.cs:19`; Compliance usa el puerto `Reporting.Contracts.Exports` (05 §3.4).
- **Bitácora:** `IAuditTrail` (`src/BuildingBlocks/Jornada.Application/Auditing/IAuditTrail.cs`) y `compl.AuditEntry` encadenada.
- **Rol de retención:** `jornada_retention_role` (`db/security/020_roles.sql:11`) y el generador de permisos `src/Hosts/Jornada.DbMigrator/PermissionScriptBuilder.cs:22,78-87,110-118` (en las tablas Suppressible da `UPDATE` y `DELETE` directos; el modo de purga `Retention` en las append-only de vida limitada). La firma de módulo de los procedimientos `retention.*` la decidió el dueño el 29-nov-2026 (nota de BLK-F0-004 §7) y está en el PR #48. **Quién es dueño del esquema `retention` no está resuelto:** 06 §8 dice `jornada_retention_role`, pero la prueba del agente de #48 en SQL Server 2022 mostró que con ese dueño un miembro del rol puede conceder `EXECUTE` sobre un procedimiento firmado a `jornada_app_role` y alterarlo (la firma se cae, pero cambia las comprobaciones), contra "`EXECUTE` únicamente, ni concederse permisos" y TST-119 (c)/(d). #48 §4 lo deja como `PREGUNTA ABIERTA` (propuesta: un usuario sin inicio de sesión dedicado como dueño, ni `dbo` ni el rol). Ni esta nota ni el código de este bloque se apoyan en ese dueño.
- **Tablas Suppressible hoy:** `time.PunchLocation`, `time.PunchNetwork`, `time.PunchNote`, `time.EmployeePunchState`, `req.RequestNote` y `compl.AuditEntryNetwork`.
- **Puerto `Compliance.Contracts.Retention`:** ya en la lista blanca de 05 §3.4 (`tests/Jornada.ArchitectureTests/Rules/ContractWhitelist.cs:73-74` y `:97-137`); su primer tipo es `DataCategory` (33a-1).
- **Festivos:** `ILegalParameters.GetHolidaysAsync(year)` (`src/Modules/Platform/Jornada.Modules.Platform.Contracts/Regulatory/ILegalParameters.cs`), con los días de 2026 a 2030 sembrados por `db/seed/plat/010_lft_2026_05.sql`. Compliance puede consumir `Platform.Contracts` (núcleo en la lista blanca), pero hoy no lo referencia; la referencia llega con la primera parte que lea festivos (33e-1).
- **Adscripciones:** `IOrganizationQueries.GetEmployeePlacementsAsync` y `EmployeePlacements` (`Organization.Contracts/EmployeePlacements.cs`): el sujeto de `IsHeld()`.
- **Zona del tenant:** `OperatingTenant.DefaultTimeZone` (`Platform.Contracts/Tenants/OperatingTenant.cs`), para la fecha de recepción.
- **Ciclo de vida del trabajador:** `org.Employee.DataLifecycleState` (`Active`, `Blocked`, `Dissociated`; `OrganizationDbContext.cs:361`), que hoy siempre nace `Active` (nota de BLK-F1-002, línea 190).
- **Patrones de jobs:** plazo diferido como `TimeTracking/Corrections/CorrectionDeadlines.cs`; reparto por tenant con `[PlatformJob]` como `Attendance/Workdays/MissingPunchDetectionFanOut.cs` (el `DailyFactReconciliationFanOut` del borrador no existe; Reporting tiene `DailyFactReconciliationJob` y `DailyFactReconciliationSchedule`).

## 4. `SUPUESTO:` del bloque, reconciliados con D56

Numerados como en el borrador; cada parte los repite en su PR cuando los usa.

1. **Días hábiles:** lunes a viernes menos los días de descanso obligatorio nacionales del catálogo (art. 74 LFT, festivos sin estado); los días de elección local cuentan como hábiles y las federales caen en domingo. El catálogo no tiene el calendario de la autoridad de datos (LFPA art. 28 agrega el 5 de mayo y los días de cierre): contarlos como hábiles adelanta los plazos, nunca los atrasa (§7).
2. **Conteo:** el día 1 es el primer día hábil después de la fecha de recepción, sea esta hábil o no; la fecha de recepción es la de la zona del tenant, sin hora de corte. Alerta al empezar el día hábil 15; vencida al día siguiente del día 20; la ejecución cuenta sus 15 días hábiles desde la fecha de la determinación; el reenvío del encargado cuenta sus 3 días hábiles desde que Jornada recibe. Cuando la solicitud llega por correo o papel, RH captura la fecha real de recepción, que no puede ser posterior a su registro. **Los números (3, 15, 20, 15) no viven en el código:** el núcleo los recibe como argumentos y las partes que los usan en ejecución esperan las claves del catálogo (§5, pregunta 1).
3. **Ampliación:** una sola (08 §4.1, art. 31 en la numeración que cita 08), por un periodo igual al original, pedida antes de vencer, con motivo registrado; **nunca automática** (D56).
4. **Identidad:** la solicitud del portal nace `IdentityVerified` (sesión autenticada); la de correo o papel nace `Received` y RH la verifica cotejando una identificación, sin guardar copia del documento; un representante solo por RH.
5. **Resolución autorizada** (D56; "firmada" en 08 §4.10): la registra el responsable (RH o `TenantAdmin`) en `POST /arco-requests/{id}/respond` con reautenticación de ≤ 10 min y MFA; su forma canónica (JCS) y su SHA-256 quedan en la bitácora, y la herramienta exige ese hash para ejecutar.
6. **Forma extra del esquema:** `ArcoResolution`, `ArcoCommandRun` y, en `PurgeLogEntry`, `ArcoRequestId`, `RetentionRunId` opcional (una operación ARCO no es una corrida) e `ItemsSha256`; y `LegalHold.Categories` (§6).
7. **Camino privilegiado (D56):** el contenedor de la herramienta con identidad administrada solo ejecuta procedimientos `retention.*` firmados (mecanismo de #48), sin suponer quién es dueño del esquema `retention` (§5, pregunta 10); `IsHeld()` se evalúa en C# bajo el candado de aplicación por tenant que comparten el alta y el levantamiento de holds; la `AuditEntry` la escribe la aplicación después, en la misma unidad de trabajo cuando se pueda.
8. **Alcance del legal hold (sustituye al 8 del borrador, incompatible con D56):** un hold nombra **sus categorías, al menos una**, y solo cubre esas; sin categorías se rechaza, en lugar de significar "nada" (perdería datos) o "todo" (D56 lo prohíbe). Sujetos de 06: persona, centro, razón social o tenant; el centro y la razón social cubren a quien estuvo adscrito o tuvo relación laboral con ellos en los días del dato; un dato sin días propios se trata como de todos los días. El texto libre (motivo, expediente) solo va a la bitácora como digest. Detalle en §7.
9. **Permisos:** leer, `Retention.View`; crear y revisar, `LegalHold.Manage` (`TenantAdmin`; RH o Auditor solo con concesión explícita, y falla cerrado); levantar, solo `TenantAdmin` con reautenticación (07). Ver §5, pregunta 4.
10. **`IsHeld()` al suprimir es la barrera;** nada extiende hoy un `RetainUntil`.
11. **Bloqueo:** durante la fase activa solo se registra la resolución; pasada la fase activa, `DataLifecycleState = 'Blocked'` (la lectura restringida de PRV-024 es de BLK-F2-001).
12. **Rectificar** marcajes es una propuesta de corrección (PRV-019); la ficha se rectifica en UX-077 y el comando liga el cambio a la solicitud.
13. **Oponer:** cambia el método o la regla de verificación asignada a uno sin ubicación ni foto, si la política del centro lo permite (08 §4.10).
14. **Almacenes que no existen:** figuran en el inventario como pendientes con su bloque (D56, §2); la respuesta al titular dice que no hay datos de esa categoría.
15. **El paquete de acceso** se entrega al titular si tiene cuenta; si no, RH lo entrega.
16. **Actor de la herramienta:** `System` con tipo `ArcoCommand`, más la identidad administrada del contenedor y la persona designada que lo opera, en la bitácora.
17. **`jornada-admin`** es un contenedor privado en Azure (D56), no un host con acceso general a SQL.
18. **Estados en UX-099:** se mapean los 8 de 06 a los de la pantalla en 33j-2.
19. **`ConflictOfInterest`:** quien resuelve no puede ser el titular.
20. **Evidencias** fechadas en `docs/privacy/evidence/` (TST-098).
21. **UX-043 sin adjuntos** en el MVP.

## 5. `PREGUNTA ABIERTA` para el dueño

Solo lo que D56 no responde; entre paréntesis, lo que se asume mientras tanto.

1. **Claves del catálogo para los plazos ARCO.** El invariante 7 pide parámetros legales desde el catálogo versionado, y 01 §5 no tiene claves para 20, 15 ni la ampliación (LFPDPPP), ni para los compromisos internos de D56 (reenvío en 3 días hábiles y alerta el día 15), que no son ley y no encajan en los niveles F, M, S o I. ¿Se agregan como se propone en §6 y con qué nivel los de D56? (El núcleo los recibe como argumentos; 33e-1, 33e-2 y 33f esperan el PR de documentación y un set nuevo del catálogo. Recomendación: nivel `F` con fundamento "D56", porque ningún tenant los cambia.)
2. **La "unidad" del legal hold.** 06 solo ofrece el centro de trabajo; D56 dice "unidad". ¿También área o equipo? (Solo centro.)
3. **Revisión del legal hold.** ¿Cada cuánto se revisa un hold activo y es un estado o un acto? (Un acto con bitácora que no cambia el estado; sin periodicidad forzada; UX-099 muestra la última revisión desde la bitácora.)
4. **Quién crea, revisa y levanta.** 06 dice `TenantAdmin` o RH con `LegalHold.Manage`; PRV-025 agrega al Auditor con permiso; 07 solo deja levantar a `TenantAdmin`. ¿Hace falta una segunda persona (cuatro ojos) para levantar? (`SUPUESTO` 9, sin cuatro ojos.)
5. **Hold de todo el tenant.** 06 lo permite; ¿es compatible con "el alcance necesario" de D56? (Se permite, con categorías explícitas y motivo, p. ej. una inspección de toda la empresa.)
6. **Días inhábiles.** ¿Calendario del art. 74 LFT (el del catálogo) o el de la autoridad de datos (LFPA art. 28)? ¿Hay hora de corte para la recepción? (LFT y sin hora de corte: plazos más cortos.)
7. **DML directo del rol de retención en las tablas Suppressible.** BLK-F0-004 §7 se lo concede; D56 habla de "sin DML directo". ¿La ratificación de #48 lo retira? (La identidad del contenedor solo recibe `EXECUTE` sobre procedimientos firmados; la concesión de BLK-F0-004 se queda hasta que #48 diga otra cosa.) Resolución del dueño (22-dic-2026): no se habilitan purgas reales con el rol mientras conserve DML directo sobre las Suppressible (la del 19-dic-2026 ya había hecho prevalecer D56 sobre esa concesión, que queda como diferencia transitoria en 06 §8). Primero se migran consumidores y permisos, se retiran las concesiones residuales y se verifican firmas, legal hold y pruebas con el rol real; mientras tanto se permite preparar el *host* deshabilitado y hacer simulacros aislados con datos sintéticos, y la transición no acredita el piloto ni sustituye TST-073, TST-098 ni TST-119 (PR #48, 06 §8, ADR-IMP-015). Pendiente de código en 33g-1: la concesión sigue en `PermissionScriptBuilder` en `main`.
8. **Extrabajador sin cuenta vigente** (la cuenta vive hasta 90 días después de la baja). ¿RH registra su solicitud con identificación cotejada o se le da un acceso limitado al portal? (RH la registra, 08 §4.10 paso 2.)
9. **Finalidades propias de Jornada.** ¿Qué datos trata Jornada como responsable (cuentas de administradores, contacto comercial y de facturación, soporte, bitácoras de seguridad de la plataforma) y quién responde esas solicitudes? (El runbook los lista como pendientes; las responde el responsable operativo directamente, sin reenvío.)
10. **Dueño del esquema `retention`** (planteada en #48 §4, no aquí; se registra porque 33g-1, 33g-2 y TST-119 dependen de ella). 06 §8 lo da a `jornada_retention_role`, y con ese dueño un miembro del rol puede conceder `EXECUTE` y alterar los procedimientos firmados. (Nada en este bloque lo supone; 33g-1 espera la respuesta en #48. La propuesta de #48 es un usuario sin inicio de sesión dedicado.)

**Seguimiento de las resoluciones del dueño en el PR #48 (22-dic-2026).** La pregunta 10 la respondió la resolución del 17-dic-2026 (`jornada_retention_owner`, 06 §8) y la 7, las del 19 y del 22-dic-2026 (arriba). La del 22-dic-2026 también decide, para 33g-1 y las partes que usen procedimientos de `retention`:
- procedimientos firmados para actualizar `compl.RetentionRun.SummaryJson`, leer solo las adscripciones de `org` que `IsHeld()` necesita y escribir `compl.AuditEntry`, `compl.AuditEntryNetwork` e `integ.AuditChainHead`. El hash de `jornada-audit/v1` sigue en C# (ADR-IMP-003, ADR-IMP-004). La lectura y el control concurrente de la cabeza, la entrada y el avance de la cadena van en la misma transacción. Tenant y alcance se validan en los procedimientos, sin permisos generales directos, con pruebas de carreras, reversión y acceso cruzado (TST-119 (k));
- un certificado compartido solo entre procedimientos con permisos efectivos idénticos por objeto y operación, la misma finalidad, el mismo ámbito de confianza y el mismo ciclo de rotación, y certificados separados antes de ampliar privilegios si divergen;
- el inventario procedimiento–certificado–permisos en ADR-IMP-015 (`docs/adr/`), que cada PR de código completa al crear un procedimiento y que el DbMigrator comprueba en su paso de firmas (06 §9.1).

Nada de esto está en `main` todavía: `PersonalDataPipeline`, `LegalHoldQueries`, `AuditTrail` y `AuditChain` leen y escriben con EF Core, y `PermissionScriptBuilder` conserva la concesión directa sobre las Suppressible. Lo hacen los PR de código de 33g-1 y siguientes. La resolución documental no es la habilitación operativa. **Actualización (23-dic-2026):** la parte 33g-1a (§29) pone el dueño, la firma, la verificación y el inventario, con un procedimiento; los consumidores y el retiro de la concesión directa siguen pendientes en 33g-1b a 33g-1f. **Resoluciones del dueño en #515 (23-dic-2026), preguntas 107 a 109 de §29, resueltas:** 107, la concesión transitoria se congela como máximo en las doce tablas de ese día, intersecadas con las que siguen siendo Suppressible, y una tabla nueva no hereda DML directo; 108, la rotación sigue por despliegue y cada despliegue deja evidencia pública de cada certificado (huella, número de serie, versión del inventario y del migrador, procedimientos firmados); 109, códigos de error estables (52000 y 52001) probados por código, sin colisión con el catálogo del repositorio. Además, un `DENY` no cuenta como alcance. El texto de 06 §8 va en el PR normativo aparte.

## 6. Cambios a docs propuestos del bloque (PR de documentación aparte)

- **01 §5:** sección nueva "Protección de datos" con `arco_response_business_days` (20), `arco_effect_business_days` (15) y `arco_extension_max_count` (1), nivel `F`, fundamento LFPDPPP; y los compromisos de D56 `arco_processor_forward_business_days` (3) y `arco_preventive_alert_business_day` (15), con el nivel que el dueño decida (§5, pregunta 1).
- **05 §3.4 y §9.2 (y la fila PRV-023..026 de §17):** el contenido de `Compliance.Contracts.Retention` (`DataCategory`, `IPersonalDataHandler`, `IRetentionHandler`, `ILegalHoldQueries`, eventos); `IPersonalDataHandler : IRetentionHandler`; la tubería única y el gate del inventario (§2).
- **06 ENT-LegalHold:** `Categories` (conjunto no vacío de `DataCategory`, D56); periodo inclusivo en sus dos extremos; alcance inmutable; la semántica de `IsHeld(employeeId, días del dato, categoría)` con adscripción en esos días y el dato sin días propios; la revisión como acto en `AuditEntry` (`LegalHoldReviewed`, `LegalHoldReleased` en la lista de `Action`).
- **06 ENT-RetentionPolicy:** el valor `Devices` que pide la fila "Dispositivos" de 06 §8, o quitar esa fila.
- **06 ENT-ArcoRequest y ENT-PurgeLogEntry:** fecha y constancia del reenvío del encargado, motivo de la ampliación, `ArcoResolution`, `ArcoCommandRun`, y en `PurgeLogEntry` `ArcoRequestId`, `RetentionRunId` opcional e `ItemsSha256` (`SUPUESTO` 6).
- **07 API-Privacy-Admin:** `categories` obligatorio al crear un hold; `POST /legal-holds/{id}/review`; motivo obligatorio en `/extend`; el registro y la constancia del reenvío.
- **08 §4.4 (último párrafo) y PRV-025:** el hold suspende la supresión **de las categorías que nombra** en su alcance (D56), no "toda supresión"; **PRV-018:** "días hábiles" y la alerta preventiva del día 15 (D56); **PRV-021:** el reenvío es un compromiso interno que no reinicia ni amplía el plazo legal; **§4.10:** la herramienta como contenedor privado con identidad administrada y "resolución autorizada".
- **10 BLK-F1-033:** la entrega parcial de D56 y la repetición del simulacro en staging.
- **06 §8 (dueño del esquema `retention`) y TST-119:** no se proponen aquí; están en el PR #48 (§4, `PREGUNTA ABIERTA`) y este bloque sigue lo que resuelva.
- **11 TST-073:** el hold de la prueba nombra las categorías que se intentan suprimir; **TST-098:** la entrega parcial (almacenes existentes) y el simulacro en CI más su repetición en staging.
- **03 §10, 06 ENT-ArcoRequest, 07 API-Privacy-Admin y 08 §4.10 (parte 33a-2):** la máquina de estados de ARCO, la recepción y el responsable de cada solicitud, los actos que 07 no tiene y la fila de `RiskSignals` (§8).

## 7. Núcleo puro: legal hold, categorías y días hábiles (parte 33a-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Categorías de datos | `Compliance.Contracts/Retention/DataCategory.cs` | Las diez de 06 ENT-RetentionPolicy, en su orden y con sus nombres exactos (son los valores que guardarán `RetentionPolicy`, `PurgeLogEntry` y las categorías de un hold). Pública en la parte `Retention` de los contratos, la que 05 §3.4 deja consumir a todos, porque cada módulo declarará con ella lo que guarda (§2). |
| Legal hold | `Compliance/Domain/Retention/LegalHold.cs` | Tipos de alcance de 06 (`Employee`, `WorkSite`, `Employer`, `Tenant`), estados (`Active`, `Released`), el alcance (sujeto, categorías, periodo opcional), el borrador, el hold y su levantamiento, y los motivos de rechazo. |
| Reglas del hold | `Compliance/Domain/Retention/LegalHolds.cs` | `Check` da los problemas de un borrador (sin sujeto, tipo desconocido, sin categorías, categoría desconocida, periodo invertido, expediente o motivo vacío o más largo que su columna de 06). `Place` lo coloca activo, con una copia congelada de sus categorías. `DecideReview` y `DecideRelease` deciden la revisión y el levantamiento (solo de un hold activo, nunca antes de colocarlo, el levantamiento con motivo); `Release` lo levanta. `Covers` es la regla de `IsHeld()`: el hold rige en el instante (de su colocación, incluida, a su levantamiento, excluido), nombra la categoría, su periodo toca los días del dato y el sujeto es la persona, un centro o una razón social donde estuvo uno de esos días, o el tenant. `Covering` da los holds que cubren (lo que reporta un `HeldSkipped`) e `IsHeld`, si alguno cubre. |
| Días hábiles | `Compliance/Domain/Arco/BusinessCalendar.cs` | Un calendario de los años cuyos festivos se leyeron. `IsBusinessDay` (lunes a viernes, no festivo), `BusinessDayAfter(fecha, n)` (el día hábil `n` contado después de la fecha, que nunca cuenta), `BusinessDaysElapsed(fecha, hoy)` (qué día del plazo es hoy) y `DateOf(instante, zona)` (la fecha de recepción en la zona IANA del tenant). Falla cerrado fuera de sus años. |

28 pruebas nuevas en `tests/Jornada.Modules.Compliance.Tests` (146 en total): `Retention/LegalHoldsTests.cs` (17), `Retention/DataCategoryTests.cs` (1) y `Arco/BusinessCalendarTests.cs` (10). Los festivos de las pruebas son los de 2026 y 2027 de 01 §5.4, como datos de prueba.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Un hold nombra sus categorías, al menos una, y solo cubre esas** (D56; sustituye al `SUPUESTO` 8 del borrador). 06 no tiene la columna y 08 §4.4 todavía dice "toda supresión … del alcance"; por la precedencia de AGENTS.md (README > 06 > 08) rige D56, y el cambio va a §6. Un borrador sin categorías se rechaza en lugar de significar "nada" (dejaría correr la supresión y perdería datos) o "todo" (D56 lo prohíbe). Quien necesita todas las categorías las nombra: es una elección explícita y autorizada, que la UI nunca preselecciona.
- `SUPUESTO:` **Los estados son los dos de 06** (`Active`, `Released`): un hold congela desde el instante en que se coloca, sin borrador que deje los datos sin protección mientras espera. La **revisión** de D56 es un acto con bitácora que no cambia nada; un alcance distinto es un levantamiento y un hold nuevo (06: "mutable solo en estado").
- `SUPUESTO:` **El periodo del hold y los días del dato son inclusivos en sus dos extremos**, y un hold rige de su colocación (incluida) a su levantamiento (excluido). Un dato está cubierto cuando alguno de sus días cae en el periodo y, para un centro o una razón social, la persona estuvo adscrita o tuvo relación laboral con él en uno de esos días: hace falta un día que esté en los tres (`D56_a_hold_on_a_work_site_and_a_period_needs_a_day_in_both`). La relación laboral incluye su fecha de baja (`EmploymentPeriod`) y la adscripción excluye su `ValidTo` (`AdscriptionPeriod`), como en Organization.
- `SUPUESTO:` **Los días del dato son los días a los que se refiere**, en la zona de su registro (el día de un marcaje, los días de una solicitud; para una corrección, el día del marcaje que corrige). **Un dato sin días propios** (una cuenta, un documento sin fecha) se trata como de todos los días: cualquier periodo lo toca, y un centro o una razón social lo cubre si la persona estuvo ahí en algún día del periodo. Lo que no se puede ubicar fuera del alcance no se suprime.
- `SUPUESTO:` **La regla recibe a la persona como Organization la ubica en el tiempo** (`EmployeePlacements`). Si Organization no la puede ubicar en algún día del dato, un hold sobre un centro o una razón social **la retiene**. Eso pasa cuando no tiene adscripciones o relaciones laborales, o cuando ninguna cubre ese día: un hueco, o un marcaje después de la baja, que D18 nunca descarta. Lo decide la propia regla, no el llamador, y solo queda libre quien está ubicado en otro lado todos esos días. Un dato sin días propios se ubica donde la persona estuvo alguna vez. Quien no pueda resolver a la persona (un usuario que no es trabajador) trata el dato como retenido, nunca como libre (33c). Un tipo de alcance que la regla no conoce también retiene.
- `SUPUESTO:` **La regla no compara el tenant:** los holds se leen bajo RLS del tenant del dato (33c), así que un hold de otro tenant nunca llega a la regla.
- `SUPUESTO:` **Los textos libres** (expediente, motivo, motivo del levantamiento) se validan contra las columnas de 06 (120 y 400) y nunca se escriben en logs; en la bitácora solo van como digest (§4, `SUPUESTO` 8).
- `SUPUESTO:` **Días hábiles:** lunes a viernes menos los festivos que se le dan; quien construye el calendario le pasa los días de descanso obligatorio **nacionales** del catálogo (`StatutoryHoliday` sin `StateCode`) de cada año que declara. El calendario no lee el catálogo (es puro) y no tiene ningún plazo: `n` es un argumento (invariante 7). Elegir el art. 74 LFT y no el calendario de la autoridad de datos adelanta los plazos, nunca los atrasa (§4, `SUPUESTO` 1; §5, pregunta 6).
- `SUPUESTO:` **El día 1 es el primer día hábil después de la fecha de recepción**, sea esta hábil o no (recibida en sábado, domingo o festivo, el día 1 es el siguiente hábil; en viernes, el lunes), y **la fecha de recepción es la del instante en la zona IANA del tenant**, sin hora de corte (una hora de corte atrasaría todos los plazos).
- `SUPUESTO:` **El calendario falla cerrado fuera de sus años** (`InvalidOperationException`): un plazo que cruza a un año cuyos festivos no se leyeron nunca se calcula con una suposición. Los plazos de una solicitud abarcan a lo más dos años, así que bastan el de la recepción y el siguiente; un festivo fuera de los años declarados es un error de quien construye el calendario (`ArgumentException`).
- `DataCategory` va en `Compliance.Contracts.Retention`, no en `Domain/`: es una enumeración cerrada (los contratos solo llevan ids y enumeraciones) y la usarán los handlers de todos los módulos (33c). No agrega referencias ni cambia ningún `packages.lock.json`.

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| D56 (retención legal acotada: categorías explícitas, nunca todo por defecto) | `LegalHolds.Check`, `Place`, `Covers` | `LegalHoldsTests.D56_a_hold_without_categories_is_refused_instead_of_freezing_everything_or_nothing`; `D56_TST_098_d_a_hold_covers_only_the_categories_it_names`; `D56_the_categories_of_a_placed_hold_cannot_change_afterwards`; `D56_a_draft_with_its_scope_categories_case_reference_and_reason_has_no_problems` |
| D28, PRV-025 (persona, centro, razón social, periodo, con expediente) | `LegalHolds.Check`, `Covers` | `D28_a_draft_needs_a_subject_an_ordered_period_a_case_reference_and_a_reason`; `PRV_025_a_hold_on_a_person_…`, `…_on_a_work_site_…`, `…_on_a_legal_entity_…`, `…_on_the_tenant_…`; `D28_a_hold_on_a_period_covers_the_data_of_its_days_both_ends_included`; `D56_a_hold_on_a_work_site_and_a_period_needs_a_day_in_both` |
| TST-073 (parte U: nada se suprime mientras rige; el levantamiento queda registrado), RF-AUT-008 (mínimo) | `LegalHold.IsInForceAt`, `LegalHolds.Release` | `TST_073_RF_AUT_008_nothing_is_suppressed_while_the_hold_is_in_force_and_its_release_is_recorded` |
| D56 (revisar y levantar con autorización y bitácora: la parte pura) | `LegalHolds.DecideReview`, `DecideRelease` | `D56_only_an_active_hold_is_reviewed_or_released_and_a_release_needs_its_reason` |
| D28, 06 ENT-LegalHold (`IsHeld()` y lo que reporta `HeldSkipped`) | `LegalHolds.IsHeld`, `Covering` | `D28_PRV_025_IsHeld_is_true_when_any_hold_covers_and_names_the_ones_that_do_for_the_report`; `A_kind_of_scope_the_rule_does_not_know_freezes_instead_of_letting_a_suppression_through`; `D28_a_person_with_no_adscriptions_or_employments_is_held_by_a_work_site_or_legal_entity_hold_instead_of_freed`; `D28_a_datum_on_a_day_the_person_cannot_be_placed_is_held_by_a_work_site_or_legal_entity_hold` |
| 06 ENT-RetentionPolicy `DataCategory`, D56 (contrato por categoría) | `DataCategory` | `DataCategoryTests.D56_the_categories_are_exactly_the_ten_values_of_06_in_its_order` |
| PRV-018, D56 (plazos en días hábiles: día 1, alerta del día 15, determinación en 20, ejecución en 15 más) | `BusinessCalendar.BusinessDayAfter`, `BusinessDaysElapsed` | `BusinessCalendarTests.PRV_018_day_1_…`, `PRV_018_a_receipt_on_a_weekend_or_a_holiday_…`, `D56_PRV_018_the_alert_falls_on_business_day_15_…`, `D56_the_execution_counts_…`, `PRV_018_a_count_crosses_the_year_…`, `PRV_018_the_business_days_elapsed_…`, `A_holiday_on_a_weekend_changes_nothing` |
| PRV-021, D56 (reenvío en ≤ 3 días hábiles) | `BusinessCalendar.BusinessDayAfter` | `D56_PRV_021_the_forward_to_the_employer_skips_a_holiday_in_the_middle` |
| Invariantes 7 y 8 (sin constantes legales; zonas IANA, NodaTime) | `BusinessCalendar` (festivos y `n` como argumentos; `DateOf`) | `PRV_018_the_date_of_receipt_is_the_date_in_the_IANA_zone_of_the_tenant`; `The_calendar_knows_only_its_years_and_refuses_what_it_cannot_count` |

No registra requisitos en los gates (`implemented-rf.txt`, `implemented-sec.txt`): ningún RF ni PRV queda cubierto de punta a punta con un núcleo puro; TST-073 y TST-098 se acreditan en 33g-2 y 33l.

### Cambios a docs propuestos (PR de documentación aparte)

- 06 ENT-LegalHold: `Categories` y la semántica de `Covers` de esta parte (ya en §6).
- 06 ENT-RetentionPolicy: `Devices` (ya en §6).
- 01 §5: las claves de los plazos (ya en §6).

### Verificación local

Desde la raíz, con .NET 10.0.404: `dotnet restore Jornada.slnx --locked-mode`, `dotnet build Jornada.slnx -c Release --no-restore -warnaserror` (0 advertencias), `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build` (146), `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`, `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build`, `python3 .github/scripts/check-pins.py`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py` y `python3 tools/check_conventional_commits.py`.

## 8. Núcleo ARCO: estados, plazos, matriz y resolución (parte 33a-2)

Todo en `Compliance/Domain/Arco/`, `internal` y puro: sin EF, sin ASP.NET, sin reloj (el instante de cada acto y el "hoy" de las alertas son argumentos), sin almacenamiento y sin logs. Los mensajes de excepción no nombran a nadie.

| Qué | Dónde | Cómo |
|---|---|---|
| La solicitud y sus tipos | `ArcoRequest.cs` | Los derechos (`Kind` de 06), los 8 estados de 06 en su orden, los canales de 06 (`App`, `Web`, `Email`, `Paper`), quién recibe (`SubjectPortal`, `HumanResources`, `ReceivedByJornada`) y de quién son los datos (`Employer`, `Jornada`), los actos, las partes de quien actúa (titular, responsable del empleador, responsable de Jornada, Jornada como encargado, sistema), los motivos de no admisión, los problemas de la recepción y los rechazos de un acto. La solicitud es la proyección de sus eventos append-only (`ArcoRequestEvent`: acto, de qué estado a cuál, la parte, el usuario, el instante y el comentario). |
| Máquina de estados | `ArcoMachine.cs` | 19 filas (estado, acto, papel → estado; tabla de abajo). `Decide` da la fila o el rechazo con los códigos de 07: `RequestAlreadyResolved` si ya está respondida o cerrada ("primera resolución gana"), `InvalidStateTransition` antes, `Forbidden` si quien actúa no juega el papel y `ConflictOfInterest` si el responsable es el titular. Terminales: `Effected`, `Rejected`, `Withdrawn`. |
| Plazos | `ArcoTimers.cs` | `ArcoTerms` (los cuatro números de D56 como argumentos, validados), `ArcoDeadlines` (fechas en la zona del tenant), `Start`, `Extend`, `Determine` y `AlertsOn` (reenvío vencido, alerta preventiva, respuesta vencida, ejecución vencida), sobre el `BusinessCalendar` de 33a-1. |
| Folio | `ArcoFolio.cs` | `A-` y el número de la solicitud en su tenant, con al menos cuatro dígitos (`A-0007`, como el ejemplo de N-32 en 09); cabe en `Folio` vc(16). |
| Matriz de 08 §4.10 | `ArcoMatrix.cs` | Una celda por categoría de `DataCategory` y derecho (40), con la procedencia **propuesta**, la medida y el fundamento, y en algunas una condición que la cambia (disputa abierta, baja, método alternativo no permitido, registro cerrado). `Propose` aplica la celda a los hechos (`ArcoFacts`) y a la retención legal. Propone; nunca decide. |
| Resolución autorizada | `ArcoResolution.cs` | `Check` (una decisión por categoría, ejecutable y fundada), `Authorize` (la congela con quién y cuándo la autoriza), `Canonical` (JSON con ids, códigos e instantes) y `Sha256` (SHA-256 sobre JCS con `ICanonicalJson`, la única implementación del repositorio, la de `jornada-verify`, por el espacio `Ledger` de `Integrity.Contracts` que Compliance ya consume). |
| Actos | `ArcoRequests.cs` | `CheckIntake`, `Receive`, `Forward`, `VerifyIdentity`, `BeginAnalysis`, `Extend` (con motivo), `Respond` (con la resolución), `Reject`, `MarkEffected` y `Withdraw`. Cada acto da un `ArcoStep`: el rechazo, sin tocar nada, o la solicitud nueva con su evento. |

216 casos de prueba nuevos en `tests/Jornada.Modules.Compliance.Tests` (362 en total; 51 métodos, tres de ellos teorías exhaustivas): `Arco/ArcoMachineTests.cs` (79: los 8 estados × los 9 actos contra una tabla esperada escrita aparte, y 7 más), `Arco/ArcoRequestsTests.cs` (77: los 8 estados × los 8 actos sobre una solicitud real, y 13 más), `Arco/ArcoTimersTests.cs` (10), `Arco/ArcoMatrixTests.cs` (42: las 32 combinaciones de hechos, y 10 más) y `Arco/ArcoResolutionsTests.cs` (8, con un vector dorado calculado aparte). `Arco/ArcoFixture.cs` tiene la única instancia de `ArcoTerms` con los números de D56 (3, 15, 20, 15), como dato de prueba, y los festivos de 2026 y 2027 de 33a-1.

### La máquina

| Desde | Acto (papel) | Hacia |
|---|---|---|
| `Received` | reenviar (Jornada como encargado) | `Received`: solo lo que Jornada recibió para un empleador, una vez |
| `Received` | verificar identidad (responsable) | `IdentityVerified` |
| `IdentityVerified` | iniciar el análisis (responsable) | `InProgress` |
| `InProgress` | ampliar (responsable) | `Extended` |
| `InProgress`, `Extended` | responder con la resolución (responsable) | `Answered` |
| `Answered` | marcar efectuada (responsable) | `Effected` |
| `Received`, `IdentityVerified`, `InProgress`, `Extended` | no admitir (responsable) | `Rejected` |
| `Received`, `IdentityVerified`, `InProgress`, `Extended` | desistir (el titular, o el responsable que lo registra) | `Withdrawn` |

Una solicitud nace `IdentityVerified` desde el portal y `Received` por cualquier otra vía. El sistema no tiene fila. Sobre la máquina, cada acto exige un usuario y no puede ser anterior al último acto (`BeforeLastAct`). Lo que Jornada recibió para un empleador se reenvía antes de cualquier acto del responsable: hasta entonces, `NotForwardedYet`, y después `AlreadyForwarded`. Reenviar lo que no lo necesita da `ForwardNotNeeded`. La ampliación exige un motivo de hasta 1000 caracteres (`ArcoRequestEvent.Comment` de 06) y que no haya pasado el último día para responder (`ReasonMissing`, `ReasonTooLong`, `ExtensionAfterDue`). La respuesta exige una resolución que pase `Check` (`ResolutionInvalid`). La no admisión exige un motivo conocido, y "identidad no verificada" solo antes de verificarla (`IdentityAlreadyVerified`).

### Los plazos

Con los números de D56: el reenvío vence el día hábil 3 contado desde la recepción, la alerta preventiva empieza el día hábil 15, la respuesta vence el día hábil 20 (vencida desde el día siguiente) y la ejecución vence el día hábil 15 contado desde la fecha de la determinación. La ampliación vence el día hábil 20 contado desde el fin del plazo original (el día 40), con su propia alerta en su día hábil 15. Las alertas las calcula `AlertsOn` para una fecha: la preventiva y la de vencida solo mientras se espera la determinación, la de ejecución solo de una solicitud respondida, y ninguna de una cerrada. Ejemplo de las pruebas: una solicitud recibida el lunes 4 de enero de 2027 alerta el 25 y vence el 2 de febrero (el 1 es festivo); si la recibió Jornada para el empleador, se reenvía a más tardar el 7. Ampliada, vence el 2 de marzo con alerta el 23 de febrero. Respondida el 2 de febrero, se ejecuta a más tardar el 23.

### La matriz que se propone

| Categoría | Acceso | Rectificación | Cancelación | Oposición |
|---|---|---|---|---|
| `TimeRecord` | entrega | propuesta de corrección (PRV-019) | improcedente, bloqueo (obligación legal) | improcedente (lo exige la LFT) |
| `Requests` | entrega | edición con bitácora; por corrección si toca un registro cerrado | improcedente, bloqueo (obligación legal) | improcedente (relación vigente) |
| `Location`, `Network` | entrega | no aplica (dato técnico capturado) | procedente, supresión; improcedente con disputa abierta | procedente, otro método; improcedente si la política del centro no lo permite |
| `Selfie` | entrega | no aplica | procedente, supresión; improcedente con disputa abierta | procedente, otro método (D27) |
| `RiskSignals` | sin propuesta | sin propuesta | sin propuesta | sin propuesta |
| `HealthDocuments` | entrega | edición con bitácora | improcedente, bloqueo (obligación legal) | improcedente (obligación legal) |
| `Audit` | entrega | no aplica (seguridad e integridad) | improcedente (seguridad e integridad) | improcedente (seguridad e integridad) |
| `Account` | entrega | edición con bitácora | improcedente con relación vigente; tras la baja, bloqueo (obligación legal) | procedente, preferencias |
| `Notifications` | entrega | no aplica | procedente, supresión | procedente, preferencias |

Con una retención legal sobre la categoría, toda cancelación se propone improcedente con `LegalHold` entre sus fundamentos y nada se suprime (bloqueo si la celda bloqueaba). Para las finalidades propias de Jornada no hay propuesta.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La máquina sale de 08 §4.10 y de los actos de 07**, porque 03 §10 no tiene máquina para ARCO y 06 da los estados sin transiciones (tabla de arriba). `Extended` solo sale de `InProgress`, así que implica la identidad verificada, y no tiene ampliación propia: una, como 06 (`ExtendedAtUtc`, "una vez") y PRV-018.
- `SUPUESTO:` **`Rejected` es la no admisión** (identidad no verificada, solicitante sin derecho, requisitos del art. 28 incumplidos), posible hasta la respuesta. Una determinación de fondo, aunque niegue todo, es una **respuesta** fundada por categoría (TST-098 (d) y (f)). 07 no dice qué es `/reject`. Una respuesta siempre espera `/mark-effected`, aunque no ordene nada (08 §4.10 paso 6: el cierre lleva la fecha de efectividad).
- `SUPUESTO:` **El desistimiento** del titular cabe hasta la respuesta, desde el portal o registrado por el responsable. Después, el responsable ejecuta lo que resolvió. 07 no tiene el acto.
- `SUPUESTO:` **Iniciar el análisis** (`IdentityVerified` → `InProgress`) es un acto del responsable que 07 no tiene. 33e-2 decide si lo expone o lo hace al tomar la solicitud en la bandeja, siempre como acto de una persona.
- `SUPUESTO:` **Nada es automático** (D56): la parte "sistema" no juega ninguna fila, y `AlertsOn` solo informa (lo que notificará `ArcoDeadlineJob`, 33f).
- `SUPUESTO:` **Conflicto de interés** (§4, `SUPUESTO` 19): quien actúa declara todas las partes que juega ante la solicitud, y un responsable que también es el titular recibe `ConflictOfInterest`. Puede desistir como titular.
- `SUPUESTO:` **Quién recibe y de quién son los datos** son dos dimensiones nuevas, que 06 no tiene (§6). El portal es la app o la web de la sesión del titular: nombra al trabajador, lo presenta el titular y se recibe al registrarse. RH y Jornada registran un correo o un papel con la fecha real de recepción, que nunca es posterior a su registro. La fecha de recepción es la de la zona del tenant. Un representante solo llega por RH o por Jornada (§4, `SUPUESTO` 4).
- `SUPUESTO:` **Lo que Jornada recibe para un empleador** (PRV-021) lo registra Jornada como encargado y lo reenvía una vez, antes de cualquier acto del responsable. Sus plazos cuentan desde que Jornada lo recibió, porque el reenvío no reinicia ni amplía el plazo legal (D56). El titular puede desistir antes del reenvío. Jornada nunca resuelve el fondo.
- `SUPUESTO:` **Finalidades propias de Jornada** (§5, pregunta 9): la solicitud llega a Jornada, la registra y la decide el responsable que Jornada designe, y nunca se reenvía. El responsable del empleador nunca la decide, ni el de Jornada una del empleador (`Forbidden`). La matriz de 08 §4.10 es la del empleador: para estas solicitudes no propone nada (`OwnPurposeOfJornada`), y la resolución se valida igual.
- `SUPUESTO:` **Folio:** `A-` y una secuencia del tenant que asigna la persistencia (33b-2, único por tenant), con al menos cuatro dígitos; el folio no dice nada de la persona.
- `SUPUESTO:` **Los plazos son argumentos** (§4, `SUPUESTO` 2; invariante 7): `ArcoTerms` exige cada número ≥ 1, la alerta antes del fin del plazo y el reenvío dentro de él. Ningún código de producción construye `ArcoTerms` hasta que existan las claves del catálogo (§5, pregunta 1). El número de ampliaciones no es un parámetro: lo fija la máquina (06, "una vez"), así que el núcleo no usa `arco_extension_max_count` de §6.
- `SUPUESTO:` **La ampliación** es un plazo igual al original contado desde el fin del original ("por un periodo igual", art. 31 en la numeración de 08), con su alerta en su propio día hábil 15. Solo se pide mientras el plazo corre, con la fecha del acto en la zona del tenant. Solo se amplía el plazo de respuesta, lo que deja más corto el de ejecución (ver la pregunta abierta de abajo).
- `SUPUESTO:` **Filas de 08 §4.10 y categorías de 06:** "Registro de jornada" (con sus "Agregados de reportes") es `TimeRecord`; "coordenadas e IP" son `Location` y `Network`; "Fotos de evidencia" es `Selfie`; "Ausencias, incapacidades" es `HealthDocuments`; "Solicitudes" es `Requests`; "Identificación y cuenta" es `Account`; "Notificaciones" es `Notifications`; "Bitácoras" es `Audit`. Las filas sin categoría en 06 (dispositivos, datos en el teléfono, respaldos, copias del cliente, metadatos de correo) se informan en la respuesta; no las decide la matriz.
- `SUPUESTO:` **Los hechos son entradas** (los establecerá 33e-2 con los handlers de 33c): retención legal, disputa abierta, baja, si la política del centro permite otro método y si el dato toca un registro cerrado. `ArcoFacts.Unknown` falla cerrado: con hechos que nadie estableció, la matriz nunca propone una supresión, un método que el centro pudiera prohibir ni la edición de un registro cerrado. Los plazos de retención de 08 §4.4 llegan como hechos (baja, disputa, retención legal); la fecha en que vence la retención no se calcula aquí (BLK-F2-001).
- `SUPUESTO:` **Retención legal y cancelación:** con una retención legal vigente sobre la categoría, toda cancelación se propone improcedente con `LegalHold` entre sus fundamentos y sin suprimir nada, aunque la categoría no tenga fila (D28, 08 §4.4; D56 la pone sobre cada categoría que nombra). La ejecución vuelve a evaluar `IsHeld()` (33h); la propuesta solo la anticipa.
- `SUPUESTO:` **El responsable puede decidir distinto de la propuesta** (es el responsable). El núcleo solo comprueba lo que se puede ejecutar y está fundado: la medida sale de la decisión y del derecho, la categoría ofrece esa medida (columna "Ejecución manual") y una decisión improcedente lleva un fundamento legal. Ni `NoMatrixRow` ni `OwnPurposeOfJornada` cuentan como fundamento legal. Cada categoría se decide una vez y al menos una se decide. El resultado es `Granted` si todas proceden, `PartiallyGranted` si alguna y `Denied` si ninguna.
- `SUPUESTO:` **Forma canónica de la resolución (v1)**: `v`, `requestId`, `folio`, `right`, `controller`, `decidedBy`, `decidedAt` (instante UTC con milisegundos) y `decisions` (`category`, `admissibility`, `measure`, `grounds`), con las decisiones ordenadas por el nombre de su categoría y los fundamentos sin repetir y por nombre. Solo lleva ids, códigos e instantes, sin texto libre (invariante 9): nada personal en claro en lo que guarde la bitácora (§4, `SUPUESTO` 5). El SHA-256 se calcula sobre JCS con `ICanonicalJson`. El vector dorado de la prueba se calculó aparte, con otra implementación.

### `PREGUNTA ABIERTA` de esta parte (para el dueño)

1. **`RiskSignals` no tiene fila en 08 §4.10.** (La matriz no propone nada y el responsable decide. El acceso siempre se puede entregar, y la cancelación se rige por la retención legal.)
2. **¿Se amplía una vez cada plazo o una vez en total?** 08 §4.1 dice "Respuesta en 20 días y efectividad en 15 días, ampliables una vez (31)"; PRV-018 y 06 (`ExtendedAtUtc`) modelan una sola ampliación. (Una sola, del plazo de respuesta: el plazo de ejecución queda más corto.)
3. **Qué es `/reject` en 07.** (La no admisión por identidad, legitimación o requisitos, hasta la respuesta; la negativa de fondo es `/respond`.)
4. **Dónde viven las solicitudes de las finalidades propias de Jornada** (§5, pregunta 9): ¿en `compl.ArcoRequest` del tenant o en un almacén de la plataforma? (El núcleo las distingue por `Controller`; 33b-2 lo decide con la respuesta.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018, 06 ENT-ArcoRequest (los 8 estados, sus transiciones, terminales y rechazos de 07) | `ArcoMachine`, `ArcoRequests` | `ArcoMachineTests.PRV_018_every_state_against_every_act_moves_or_refuses_as_the_machine_says`; `The_states_are_the_eight_of_06_in_its_order_…`; `Effected_rejected_and_withdrawn_are_terminal_…`; `ArcoRequestsTests.PRV_018_every_act_on_a_request_in_every_state_follows_the_machine` |
| D56 (nada automático; la ampliación se registra, se justifica, una vez) | `ArcoMachine.Decide`, `ArcoRequests.Extend`, `ArcoTimers.Extend` | `D56_nothing_is_automatic_the_system_plays_no_row_and_moves_no_request`; `D56_the_term_to_answer_is_extended_at_most_once_…`; `D56_the_system_never_moves_a_request_…`; `D56_the_extension_is_recorded_with_its_reason_once_…`; `ArcoTimersTests.D56_the_extension_adds_a_term_as_long_as_the_first_…` |
| D56, PRV-018 (plazos en días hábiles: alerta del día 15, determinación en 20, ejecución en 15 más) | `ArcoTimers` | `ArcoTimersTests.D56_PRV_018_the_alert_falls_on_business_day_15_…`; `D56_PRV_018_a_request_received_on_a_weekend_…`; `D56_PRV_018_the_deadlines_cross_the_year_…`; `D56_the_execution_counts_its_15_business_days_…`; `PRV_018_TST_074_U_the_alert_starts_on_day_15_…`; `D56_an_extended_request_is_alerted_and_overdue_…` |
| D56, PRV-021 (reenvío del encargado en ≤ 3 días hábiles; Jornada no resuelve el fondo) | `ArcoRequests.Forward`, `ArcoTimers.AlertsOn` | `D56_PRV_021_the_forward_to_the_employer_skips_a_holiday_in_the_middle`; `PRV_021_a_forward_not_done_on_its_third_business_day_is_overdue_…`; `D56_PRV_021_what_Jornada_receives_for_an_employer_is_forwarded_once_…` |
| D56 (recepción por portal, RH o Jornada, con folio; verificación de identidad) | `ArcoRequests.CheckIntake`, `Receive`, `ArcoFolio` | `D56_a_request_arrives_by_the_portal_of_the_worker_by_HR_or_at_Jornada_…`; `SUPUESTO_4_the_portal_is_the_session_of_the_person_…`; `SUPUESTO_2_HR_captures_the_real_receipt_…`; `PRV_018_a_received_request_has_its_folio_…`; `D56_the_folio_is_A_and_the_number_…`; `Receiving_refuses_what_was_not_checked_without_naming_anyone` |
| D56, §5 pregunta 9 (finalidades propias de Jornada separadas) | `ArcoMachine.ResponsibleOf`, `ArcoRequests`, `ArcoMatrix.Propose` | `D56_the_responsible_of_the_employer_never_decides_a_request_of_Jornada_…`; `D56_note_question_9_…` (tres pruebas) |
| §4 `SUPUESTO` 19 (`ConflictOfInterest`) | `ArcoMachine.Decide` | `SUPUESTO_19_the_responsible_who_is_the_person_does_not_decide_…` |
| D56, 08 §4.10 (la matriz como datos: procedencia propuesta que decide el responsable) | `ArcoMatrix` | `D56_every_category_of_06_has_a_cell_for_each_of_the_four_rights`; `D56_every_proposal_of_the_matrix_is_a_decision_the_responsible_could_authorize_as_it_is`; `Fail_closed_facts_…`; `Risk_signals_have_no_row_in_08_…`; `The_account_is_not_cancelled_during_the_relation_…` |
| PRV-020 (el sistema propone improcedente para los marcajes y procedente para las selfies) | `ArcoMatrix.Propose` | `PRV_020_a_cancellation_of_an_active_worker_proposes_not_admissible_for_the_punches_and_admissible_for_the_selfies` |
| PRV-019, TST-098 (b) (rectificación por corrección) | `ArcoMatrix` | `PRV_019_TST_098_b_the_time_record_is_rectified_only_by_a_correction_…` |
| TST-098 (c)–(f) (supresión salvo disputa o retención legal; oposición), D28 (la retención legal suspende la cancelación) | `ArcoMatrix.Propose` | `TST_098_c_d_selfies_and_coordinates_are_suppressed_unless_…`; `TST_098_e_f_the_opposition_to_geolocation_or_selfie_…`; `D28_a_legal_hold_makes_every_cancellation_not_admissible_…` |
| D56, §4 `SUPUESTO` 5 (resolución autorizada por categoría con su SHA-256 sobre JCS) | `ArcoResolutions`, `ArcoRequests.Respond` | `ArcoResolutionsTests` (las 8); `D56_PRV_020_the_answer_carries_the_authorized_resolution_…` |
| Invariantes 7, 8 y 9 (plazos como argumentos; NodaTime y zona IANA; sin texto libre en la forma canónica) | `ArcoTerms`, `ArcoDeadlineContext`, `ArcoResolutions.Canonical` | `Invariant_7_the_terms_are_arguments_checked_for_sense_not_constants`; `PRV_018_a_received_request_has_its_folio_its_date_of_receipt_in_the_zone_of_the_tenant_…`; `Invariant_9_the_canonical_form_carries_ids_codes_and_instants_never_free_text` |

No registra requisitos en los gates (`implemented-rf.txt`, `implemented-sec.txt`): con un núcleo puro ningún RF ni PRV queda cubierto de punta a punta. PRV-018…021 se acreditan con 33e y 33f, y TST-098 con 33l.

### Cambios a docs propuestos (PR de documentación aparte)

- **03 §10:** la máquina de `ArcoRequest` de esta sección (estados de 06, actos de 07 y quién hace cada uno; nada automático).
- **06 ENT-ArcoRequest:** `Intake` (`SubjectPortal`, `HumanResources`, `ReceivedByJornada`) y `Controller` (`Employer`, `Jornada`); `ForwardedAtUtc` (ya en §6, con la constancia); el motivo de no admisión (`RejectionReasonCode`) junto a `OutcomeCode` y `LegalExceptionCode`; en `ArcoRequestEvent`, el acto, la parte y el usuario que actuó; "días hábiles" en `ResponseDueDate` y `EffectDueDate`.
- **07 API-Privacy-Admin:** el significado de `/reject` (no admisión, hasta la respuesta); los actos que faltan para el desistimiento (`/withdraw`, del titular y de RH), el inicio del análisis y el reenvío del encargado (este último ya en §6).
- **08 §4.10:** una fila para las señales de riesgo (`RiskSignals`); y en §4.1 y PRV-018, si la ampliación es una por plazo o una en total.
- **01 §5:** las claves de los plazos (ya en §6), sin `arco_extension_max_count` si 06 fija una ampliación.

### Verificación local

Desde la raíz, con .NET 10.0.404: `dotnet restore Jornada.slnx --locked-mode`, `dotnet build Jornada.slnx -c Release --no-restore -warnaserror` (0 advertencias), `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build` (362), `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`, `python3 .github/scripts/check-pins.py`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_banned_packages.py` y `python3 tools/check_conventional_commits.py`.

## 9. Esquema de retención (parte 33b-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Vocabulario de 06 que 33a-1 no tenía | `Compliance/Domain/Retention/PurgeLog.cs` | `RetentionRunStatus` (`Running`, `Completed`, `Failed`; `SUPUESTO`, 06 no da valores), `PurgeLogStore` (`Sql`, `Blob`, exactamente 06) y `PurgeLogAction` (`Truncated`, `Deleted`, `Dissociated`, `Blocked`, `HeldSkipped`, exactamente 06 y en su orden). |
| Vocabulario de la base | `Compliance/Persistence/RetentionVocabulary.cs` | Las longitudes de 06 (las de `CaseReference` y `Reason` son las constantes de `LegalHolds`, no números copiados), las listas de valores desde `Enum.GetNames` de los enums de 33a-1 y de `PurgeLog.cs`, y el texto de cada CHECK escrito desde esas listas. Como en `notif` (21b), cada CHECK de un estado o un tipo deja pasar un valor fuera de su vocabulario, para que lo rechace solo el CHECK del vocabulario. |
| Filas | `Compliance/Persistence/LegalHoldRecord.cs`, `RetentionRun.cs` | `LegalHoldRecord`, `LegalHoldCategory`, `RetentionRun` y `PurgeLogEntry`, todas `ITenantOwned` (filtro de EF y sello del tenant). |
| Mapeo | `Compliance/Persistence/ComplianceDbContext.cs` | Cuatro `DbSet`, claves, índices, llaves foráneas que incluyen el tenant, los CHECK desde `RetentionVocabulary` y `HasTrigger` del trigger de cada clase (EF no usa `OUTPUT` sin `INTO`). |
| Migración | `Compliance/Persistence/Migrations/20261213004457_LegalHoldsRetentionRunsAndPurgeLog.cs` | Solo *expand*: crea las cuatro tablas y no toca las existentes. La aplica `ComplianceSchemaMigration` (orden 40 de 06 §9.1), sin clase nueva en el DbMigrator. |
| Clases de tabla | `db/security/table-classes.json` | `compl.LegalHold` y `compl.RetentionRun` `ContentImmutable` con sus columnas mutables; `compl.LegalHoldCategory` `AppendOnly`; `compl.PurgeLogEntry` `AppendOnly` con `retentionDelete` (06 §5.1). RLS por introspección de `db/security/010_rls.sql`, sin SQL a mano. |
| Pruebas | `tests/Jornada.IntegrationTests/RetentionSchemaTests.cs` (8), `Support/TestDatabase.cs`, `TenantIsolationTests.cs`; `tests/Jornada.Modules.Compliance.Tests/Persistence/RetentionVocabularyTests.cs` (5) | La clasificación de las cuatro tablas en `TestDatabase.Classification` (si falta una, la compuerta del migrador falla) y `AddRetentionRowsAsync`, que siembra una fila de un tenant en cada tabla; las cuatro tablas en la lista exacta de `TenantIsolationTests`, sembradas para A y para B. |

### Esquema

- **`compl.LegalHold`** (`ContentImmutable`): `Id` uid · `TenantId` · `ScopeType` varchar(16) BIN2 · `ScopeId` uid · `PeriodFrom` date? · `PeriodTo` date? · `CaseReference` nvarchar(120) · `Reason` nvarchar(400) · `Status` varchar(16) BIN2 · `PlacedByUserId` uid · `PlacedAtUtc` datetime2(3) · `ReleasedByUserId` uid? · `ReleasedAtUtc` datetime2(3)? · `ReleaseReason` nvarchar(400)? · bloque `[C]` (`CreatedAtUtc` con `SYSUTCDATETIME()`, `CreatedByUserId`?, `UpdatedAtUtc`?, `UpdatedByUserId`?, `RowVersion`). `PK_LegalHold` (`Id`, no agrupada), `CIX_LegalHold` único agrupado `(TenantId, PlacedAtUtc, Id)` (la lista de 33d en el orden en que se colocaron), `IX_LegalHold_TenantId_Status_ScopeType_ScopeId` (el de 06, para `IsHeldAsync` de 33c) y `UQ_LegalHold_TenantId_Id` (la llave de sus categorías). CHECK: `ScopeType`, `ScopeId` (nunca el uid vacío), `TenantScope` (un hold de `Tenant` nombra a su propio tenant), `Period` (nunca invertido; un día es un periodo; cualquier extremo abierto), `CaseReference` y `Reason` (no vacíos), `Status` y `Release` (activo: nada de su levantamiento; levantado: quién, cuándo, nunca antes de colocarlo, y motivo no vacío). Mutables: `Status`, `ReleasedByUserId`, `ReleasedAtUtc`, `ReleaseReason`, `UpdatedAtUtc`, `UpdatedByUserId` (`RowVersion` lo pone SQL Server).
- **`compl.LegalHoldCategory`** (`AppendOnly`): `TenantId` · `LegalHoldId` uid · `DataCategory` varchar(32) BIN2. `PK_LegalHoldCategory` agrupada `(TenantId, LegalHoldId, DataCategory)` (cada categoría una vez por hold), `FK_LegalHoldCategory_LegalHold` `(TenantId, LegalHoldId)` → `LegalHold (TenantId, Id)`. CHECK: `DataCategory` (las diez de 06).
- **`compl.RetentionRun`** (`ContentImmutable`): `Id` uid · `TenantId` · `RunDate` date · `StartedAtUtc` datetime2(3) · `CompletedAtUtc` datetime2(3)? · `Status` varchar(16) BIN2 · `SummaryJson` nvarchar(max). `PK_RetentionRun` (`Id`, no agrupada), `CIX_RetentionRun` único agrupado `(TenantId, RunDate)` (el UQ de 06: una por tenant y día) y `UQ_RetentionRun_TenantId_Id` (la llave de su bitácora). CHECK: `Status`, `Completed` (abierta sin fin; cerrada con fin, nunca antes de su inicio) y `SummaryJson` (un objeto JSON). Mutables: `Status`, `CompletedAtUtc`, `SummaryJson`.
- **`compl.PurgeLogEntry`** (`AppendOnly`, `retentionDelete`): `Id` bigint IDENTITY · `TenantId` · `RetentionRunId` uid? · `ArcoRequestId` uid? · `DataCategory` varchar(32) BIN2 · `Store` varchar(8) BIN2 · `Action` varchar(16) BIN2 · `SubjectRef` uid? · `ItemCount` int · `ItemsSha256` binary(32) · `RecordedAtUtc` datetime2(3). `PK_PurgeLogEntry` (`Id`, no agrupada), `CIX_PurgeLogEntry` único agrupado `(TenantId, Id)` (las entradas de un tenant en el orden en que se escribieron, para volver a aplicar las purgas después de una restauración, PRV-026), `IX_PurgeLogEntry_TenantId_RetentionRunId` e `IX_PurgeLogEntry_TenantId_ArcoRequestId` (filtrados por `IS NOT NULL`), `FK_PurgeLogEntry_RetentionRun` `(TenantId, RetentionRunId)` → `RetentionRun (TenantId, Id)`. CHECK: `Origin` (exactamente una de corrida o solicitud ARCO), `DataCategory`, `Store`, `Action` e `ItemCount` (≥ 0).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Las categorías de un hold son una tabla hija**, `compl.LegalHoldCategory`, `AppendOnly` (06 no tiene la columna; §4, `SUPUESTO` 6 y 8; §6). "Al menos una" cruza filas y ningún CHECK la puede sostener: la sostienen el dominio (`LegalHolds.Check`, `CategoriesMissing`) y 33d, que escribe el hold y sus categorías en una transacción. Se recomienda que 33c trate un hold activo sin categorías como dato inconsistente: no suprime nada de su alcance (falla cerrado) y lo reporta, en lugar de leerlo como "nada" (así lo hace 33c-1, §11).
- `SUPUESTO:` **`LegalHold` es `ContentImmutable`** ("mutable solo en estado", 06): su alcance, su expediente, su motivo y su colocación nunca cambian; un alcance distinto es un levantamiento y un hold nuevo. Un CHECK no ve la fila anterior, así que volver de `Released` a `Active` (borrando el levantamiento) lo impiden el dominio (`DecideRelease` responde `AlreadyReleased`) y 33d, no el esquema.
- `SUPUESTO:` **`RetentionRun` es `ContentImmutable`** con `Status`, `CompletedAtUtc` y `SummaryJson` mutables. 06 §5.1 solo pone a `PurgeLogEntry` entre las `AppendOnly` (el encabezado de 06 que reúne a las dos dice "— AO", pero el texto marca "(AO)" solo en `PurgeLogEntry`), da a la corrida un estado y un fin opcional, y sus entradas la referencian mientras trabaja: se escribe al empezar y se cierra después. `ContentImmutable` es la clase más estricta que lo permite; su día y su inicio nunca cambian.
- `SUPUESTO:` **Los estados de una corrida son `Running`, `Completed` y `Failed`** (06 da la columna sin valores): `Running` es el único abierto, y una corrida cerrada, bien o no, dice cuándo terminó. Cómo se reintenta una corrida fallida del mismo día (sobre la misma fila, porque el UQ de 06 no admite otra) lo decide 33c-2 con BLK-F2-001.
- `SUPUESTO:` **`PurgeLogEntry` lleva desde ahora las columnas de §4, `SUPUESTO` 6:** `ArcoRequestId`, `RetentionRunId` opcional (una operación ARCO no es una corrida), con `CK_PurgeLogEntry_Origin` que exige exactamente una de las dos, e `ItemsSha256` binary(32) `NOT NULL`. Agregar después una columna `NOT NULL` sin valor por defecto a una tabla append-only con filas sería un cambio *contract* que la compuerta de *expand/contract* rechaza. La llave foránea a `compl.ArcoRequest` llega con 33b-2; la forma canónica de los ids que entran al hash la fija 33c-2.
- `SUPUESTO:` **Dos CHECK que 06 no escribe:** un hold siempre nombra su sujeto (nunca el uid vacío, como `LegalHoldProblem.ScopeMissing`) y un hold de `Tenant` nombra a su propio tenant (`ScopeId = TenantId`, como dice el tipo `LegalHoldScopeType.Tenant`). Los dos solo rechazan filas que el dominio tampoco escribe.
- **`Store` y `Action` son exactamente los de 06.** `Truncated` se conserva aunque ninguna política de 06 ENT-RetentionPolicy termine en truncar (D34), y `Store` no admite la caché ni el dispositivo, que PRV-026 y 05 §9.2 nombran como almacenes de la supresión: los dos son cambios a 06 primero (abajo y `PREGUNTA ABIERTA` 12 y 13).
- **Cuánto viven estas filas:** un hold y sus categorías, la vida del tenant (nada los purga, levantados o no); la bitácora de purga, 5 años (R-AUD), y solo la borra el rol de retención con un procedimiento firmado y `Jornada.PurgeMode = 'Retention'`; el modo `Retention` no alcanza las categorías de un hold. 06 no le da plazo a la corrida: su purga, después de la de sus entradas (`FK_PurgeLogEntry_RetentionRun`), queda para BLK-F2-001.
- **Sin datos personales en la corrida ni en la bitácora:** `SummaryJson` lleva conteos por categoría y almacén; `SubjectRef` es un seudónimo (`EmployeeId` o `PunchId`, 06) y los elementos solo su conteo y su SHA-256. El expediente, el motivo y el motivo del levantamiento de un hold son texto libre que puede llevar datos personales: nunca van a logs y la bitácora solo recibe su digest (§4, `SUPUESTO` 8).
- **Nada lee ni escribe estas tablas todavía** fuera de las pruebas: `IsHeldAsync` y la tubería son de 33c, la API de 33d. Sin endpoints, sin jobs, sin paquetes nuevos y sin registros en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`.

### `PREGUNTA ABIERTA` (continúan las de §5)

11. **Estados y clase de `RetentionRun`.** ¿`Running`, `Completed` y `Failed`, con la corrida `ContentImmutable`? (Así, `SUPUESTO` de esta parte; se proponen a 06 abajo.)
12. **`Truncated` en `PurgeLogEntry.Action`.** Ninguna política de 06 trunca (D34). ¿Se define qué trunca (p. ej. reducir la precisión de una coordenada) o se quita de 06? (Se conserva porque 06 lo lista; ningún handler lo usa todavía.)
13. **Caché y dispositivo en `PurgeLogEntry.Store`.** PRV-026 pide que la supresión cubra SQL, Blob, índices, cachés y el dispositivo, y 06 solo admite `Sql` y `Blob`. ¿Se registran la caché y el dispositivo (con `Store` más largo que vc(8) si hace falta) o la bitácora solo cuenta lo que vive en SQL y Blob? (Solo `Sql` y `Blob`, como 06; cambiarlo es un PR de documentación y un cambio *expand* del CHECK.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| D56 (un hold nombra sus categorías, cada una una vez, nunca "todo" por defecto) | `compl.LegalHoldCategory`, `RetentionVocabulary.DataCategoryCheck` | `RetentionSchemaTests.D56_a_hold_names_each_of_its_categories_once_from_the_ten_of_06_and_they_hang_only_from_a_hold_of_their_tenant`; `RetentionVocabularyTests.D56_the_values_of_the_columns_are_exactly_those_of_06_in_its_order` |
| D28, PRV-025, 06 ENT-LegalHold (sujeto, expediente y motivo; levantamiento con quién, cuándo y por qué) | `compl.LegalHold` y sus CHECK | `RetentionSchemaTests.D56_PRV_025_a_legal_hold_names_its_subject_its_case_file_and_its_reason_and_only_a_released_one_says_who_released_it_when_and_why`; `RetentionVocabularyTests.D56_every_hold_the_domain_places_or_releases_fits_the_shape_of_its_status_and_every_status_has_one`, `D56_what_the_domain_refuses_in_a_draft_the_checks_of_the_table_refuse_too` |
| PRV-023 (ejecución diaria idempotente: una corrida por tenant y día) | `compl.RetentionRun`, `CIX_RetentionRun` | `RetentionSchemaTests.PRV_023_a_retention_run_is_one_per_tenant_and_day_an_open_run_has_no_end_and_a_closed_one_has_it_never_before_its_start` |
| PRV-026, D28 (bitácora de purga sin datos personales; lo que un hold retuvo como `HeldSkipped`) | `compl.PurgeLogEntry` y sus CHECK | `RetentionSchemaTests.PRV_026_D28_a_purge_log_entry_says_what_was_done_to_a_category_in_a_store_for_exactly_one_run_or_arco_request_without_personal_data` |
| 06 §5.1, SEC-005, TST-046 (append-only; contenido inmutable; borrado de retención solo de la bitácora) | `db/security/table-classes.json`, `HasTrigger` | `RetentionSchemaTests.SEC_005_of_a_hold_only_its_release_changes_of_a_run_only_its_status_end_and_summary_and_the_categories_and_the_purge_log_are_append_only` |
| SEC-002, TST-049 (RLS en cada tabla con `TenantId`; llaves foráneas con el tenant) | RLS por introspección, FK `(TenantId, …)` | `RetentionSchemaTests.SEC_002_the_holds_the_runs_and_the_purge_log_of_a_tenant_are_invisible_and_closed_to_another_and_without_a_tenant_nothing_is_seen`; `TenantIsolationTests.SEC_002_a_select_without_where_on_every_tenant_table_returns_only_the_rows_of_the_tenant_of_the_session`, `SEC_002_without_a_tenant_in_the_session_every_tenant_table_returns_no_row`; `RlsCoverageTests.SEC_002_the_migrator_covers_every_tenant_table_with_one_filter_and_three_block_predicates` |
| 06 ENT-LegalHold, ENT-RetentionRun, ENT-PurgeLogEntry (columnas, tipos y longitudes) | migración `LegalHoldsRetentionRunsAndPurgeLog` | `RetentionSchemaTests.The_columns_of_the_retention_tables_are_those_of_06_with_their_check_constraints_and_the_trigger_of_their_class`; `RetentionVocabularyTests.Every_value_fits_its_column_and_the_lengths_of_the_free_text_are_those_the_domain_checks`, `The_check_constraints_are_written_from_the_vocabulary_and_each_lets_through_what_another_check_refuses` |
| El modelo de EF es el de sus migraciones; EF escribe y lee a través de los triggers | `ComplianceDbContext` | `MigrationsModelTests.The_model_of_each_context_is_the_one_of_its_migrations`; `RetentionSchemaTests.EF_Core_writes_a_hold_with_its_categories_and_a_run_with_its_purge_log_for_the_tenant_of_the_scope_and_another_tenant_does_not_read_them` |

No registra requisitos en los gates: PRV-023, PRV-025 y PRV-026 necesitan la tubería (33c), la API (33d) y los handlers (33g); TST-073 y TST-098 se acreditan en 33g-2 y 33l.

### Cambios a docs propuestos (PR de documentación aparte)

- **06 ENT-LegalHold:** las categorías como `compl.LegalHoldCategory` (`TenantId`, `LegalHoldId`, `DataCategory` vc(32); PK `(TenantId, LegalHoldId, DataCategory)`; FK con el tenant; AO), que concretan el `Categories` de §6; y los CHECK de sujeto no vacío y de hold de tenant sobre su propio tenant.
- **06 ENT-RetentionRun:** `Status` (`Running`, `Completed`, `Failed`), `CompletedAtUtc` obligatorio al cerrar y nunca antes de `StartedAtUtc`, y quitar el "— AO" del encabezado que comparte con `PurgeLogEntry` (`PREGUNTA ABIERTA` 11).
- **06 ENT-PurgeLogEntry:** `ArcoRequestId`, `RetentionRunId` opcional con exactamente uno de los dos e `ItemsSha256` b32 (ya en §6); qué significa `Truncated` o quitarlo (`PREGUNTA ABIERTA` 12); la caché y el dispositivo en `Store` si el dueño lo decide (`PREGUNTA ABIERTA` 13).
- **06 §5.1:** `compl.LegalHold` (mutables: `Status`, `ReleasedByUserId`, `ReleasedAtUtc`, `ReleaseReason`, `UpdatedAtUtc`, `UpdatedByUserId`) y `compl.RetentionRun` (mutables: `Status`, `CompletedAtUtc`, `SummaryJson`) en `ContentImmutable`; `compl.LegalHoldCategory` en `AppendOnly`.

### Los dos MINOR de la revisión de 33a-2 (PR #381)

- **El resultado cuenta solo las categorías a las que aplica el derecho** (hilo 4901580831, PRV-020). `ArcoResolution.Outcome` contaba un `NotApplicable` como negativa: una rectificación que seguía la matriz al pie de la letra (el registro de jornada por corrección, la ubicación "no aplica" por ser un dato técnico) salía `PartiallyGranted` y le decía a la persona que se le negó una parte. Ahora `Outcome` se calcula sobre las decisiones que no son `NotApplicable`: todas `Admissible` → `Granted`; alguna → `PartiallyGranted`; ninguna, o ninguna decisión aplicable → `Denied`. Como una respuesta en la que el derecho no aplica a ninguna categoría es una negativa, `ArcoResolutions.Check` exige fundamento (`GroundsMissing`) a cada `NotApplicable` sin fundamento cuando ninguna decisión es `Admissible`; junto a una categoría concedida, la que no aplica no lo necesita.
- `SUPUESTO:` **La fila de 08 §4.10 funda su propio "No aplica"** cuando su celda no nombra otro fundamento. De las celdas `NotApplicable` de la matriz, solo la rectificación de las notificaciones no tenía fundamento (08 §4.10 escribe "—" en su columna de excepción); las demás ya llevaban el suyo (`CapturedTechnicalDatum`, `SecurityAndIntegrity`). Sin uno, una solicitud de rectificar solo las notificaciones no se podía responder con la regla anterior. `ArcoGround.RightNotApplicableToCategory` cita la fila, la celda lo propone, y la propuesta de la matriz sigue siendo una decisión que el responsable puede autorizar tal como está (`ArcoMatrixTests.D56_every_proposal_of_the_matrix_is_a_decision_the_responsible_could_authorize_as_it_is`). Se nombra solo por su nombre en la forma canónica de la resolución; no se guarda en ninguna columna.
- **El responsable registra un retiro que llegó por correo o en papel** (hilo 4901580236). La matriz de transiciones ya permitía `Withdraw` al `EmployerResponsible` (D56: el responsable recibe por portal y por RH), pero ninguna prueba recorría esas filas. `ArcoMachineTests.SUPUESTO_a_withdrawal_received_by_mail_or_on_paper_is_registered_by_the_responsible_where_the_person_may_withdraw` compara, estado por estado, la decisión de `Decide(from, Employer, Withdraw, EmployerResponsible)` con la fila de la persona, y `ArcoRequestsTests.SUPUESTO_HR_registers_a_withdrawal_received_by_mail_or_on_paper_and_the_event_says_the_responsible_acted` comprueba que el evento dice que actuó el responsable (`ActedAs`) y quién (`By`).

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-020 (respuesta fundada; el resultado no cuenta como negativa lo que no aplica) | `ArcoResolution.Outcome`, `ArcoResolutions.Check`, `ArcoGround.RightNotApplicableToCategory` | `ArcoResolutionsTests.PRV_020_an_answer_where_the_right_applies_to_no_category_is_a_negative_one_and_is_founded`, `The_outcome_counts_only_the_categories_the_right_applies_to`, `PRV_020_a_resolution_decides_each_category_once_executable_and_founded` |
| D56 (recepción por RH: el responsable registra el retiro) | `ArcoMachine` (filas `Withdraw × EmployerResponsible`) | `ArcoMachineTests.SUPUESTO_a_withdrawal_received_by_mail_or_on_paper_is_registered_by_the_responsible_where_the_person_may_withdraw`; `ArcoRequestsTests.SUPUESTO_HR_registers_a_withdrawal_received_by_mail_or_on_paper_and_the_event_says_the_responsible_acted` |

Cambio a docs propuesto: en 08 §4.10, escribir en la columna de excepción de "Notificaciones e in-app · Rectificación" que el derecho no aplica a la categoría (hoy "—"), para que la respuesta cite la fila.

### Verificación local

Desde la raíz, con .NET 10.0.404: `dotnet restore Jornada.slnx --locked-mode`, `dotnet build Jornada.slnx -c Release --no-restore -warnaserror` (0 advertencias), `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build` (378, con las de 33a-2 y los dos MINOR), `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` (225), `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build` (42), `dotnet ef migrations has-pending-model-changes` del contexto de Compliance (sin cambios), `python3 tools/check_expand_contract.py --base origin/main --head HEAD`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_banned_packages.py`, `python3 .github/scripts/check-pins.py` y `python3 tools/check_conventional_commits.py`. `tests/Jornada.IntegrationTests` compila; sus pruebas (las 8 de `RetentionSchemaTests` y las de aislamiento) corren en CI, que tiene SQL Server en contenedor.

## 10. Esquema ARCO (parte 33b-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Vocabulario de la base | `Compliance/Persistence/ArcoVocabulary.cs` | Las longitudes de 06 (la del folio es `ArcoFolio.MaxLength` y la del motivo de la ampliación `ArcoRequests.CommentMaxLength`, no números copiados), las listas de valores desde `Enum.GetNames` de los enums de 33a-2, la forma de cada estado (`StatusShapes`: ampliación, respuesta, no admisión y cierre), las filas de los eventos (`EventRows`: la recepción de cada canal y las 19 filas de `ArcoMachine.Transitions`, con la parte que piden), las medidas de cada categoría (`CategoryMeasures`, de `ArcoMatrix.MeasuresOf`) y el texto de cada CHECK escrito desde esas listas. Como en 33b-1, cada CHECK de un estado o un tipo deja pasar un valor fuera de su vocabulario, para que lo rechace solo el CHECK del vocabulario. |
| Dominio | `Compliance/Domain/Arco/ArcoRequests.cs`, `ArcoRequest.cs` | `RegistrarOf` pasa de privado a público para que el vocabulario derive quién registra cada recepción; la documentación de `CommentMaxLength` y de `ArcoRequestEvent.Comment` dice dónde se guarda el motivo de la ampliación. Sin cambio de comportamiento. |
| Filas | `Compliance/Persistence/ArcoRequestRecord.cs` | `ArcoRequestRecord`, `ArcoRequestEventRecord`, `ArcoResolutionRecord` y `ArcoCommandRun`, todas `ITenantOwned` (filtro de EF y sello del tenant). |
| Mapeo | `Compliance/Persistence/ComplianceDbContext.cs` | Cuatro `DbSet`, claves, índices, llaves foráneas que incluyen el tenant, los CHECK desde `ArcoVocabulary` y `HasTrigger` del trigger de la solicitud; la llave foránea de `PurgeLogEntry` a la solicitud que §9 anunció. |
| Migración | `Compliance/Persistence/Migrations/20261213030916_ArcoRequestsEventsResolutionsAndCommandRuns.cs` | Solo *expand*: crea las cuatro tablas con sus índices y agrega `FK_PurgeLogEntry_ArcoRequest` a `compl.PurgeLogEntry` sin tocar sus columnas. La aplica `ComplianceSchemaMigration` (orden 40 de 06 §9.1), sin clase nueva en el DbMigrator. |
| Clases de tabla | `db/security/table-classes.json` | `compl.ArcoRequest` `ContentImmutable` con sus columnas mutables; `compl.ArcoRequestEvent`, `compl.ArcoResolution` y `compl.ArcoCommandRun` `AppendOnly`, sin `retentionDelete`. RLS por introspección de `db/security/010_rls.sql`, sin SQL a mano. |
| Pruebas | `tests/Jornada.IntegrationTests/ArcoSchemaTests.cs` (8), `RetentionSchemaTests.cs`, `Support/TestDatabase.cs`, `TenantIsolationTests.cs`; `tests/Jornada.Modules.Compliance.Tests/Persistence/ArcoVocabularyTests.cs` (7) | La clasificación de las cuatro tablas en `TestDatabase.Classification`; `AddArcoRowsAsync`, que siembra una fila de un tenant en cada tabla, y la solicitud ARCO a la que ahora apunta la entrada de purga de `AddRetentionRowsAsync`; las cuatro tablas en la lista exacta de `TenantIsolationTests`, sembradas para A y para B; en `RetentionSchemaTests`, la llave foránea rechaza la entrada de purga de una solicitud que no existe, y en `ArcoSchemaTests` la de una solicitud de otro tenant. |

### Esquema

- **`compl.ArcoRequest`** (`ContentImmutable`): `Id` uid · `TenantId` · `FolioNumber` bigint · `Folio` varchar(16) BIN2 · `Kind` varchar(16) BIN2 · `Controller` varchar(16) BIN2 · `Intake` varchar(24) BIN2 · `Channel` varchar(16) BIN2 · `SubjectEmployeeId` uid? · `RequesterIsSubject` bit · `ReceivedAtUtc` datetime2(3) · `ReceivedDate` date · `Status` varchar(24) BIN2 · `ForwardDueDate` date? · `ForwardedAtUtc` datetime2(3)? · `PreventiveAlertDate` date · `ResponseDueDate` date · `ExtendedAtUtc` datetime2(3)? · `ExtensionReason` nvarchar(1000)? · `AnsweredAtUtc` datetime2(3)? · `OutcomeCode` varchar(32) BIN2? · `EffectDueDate` date? · `RejectionReasonCode` varchar(32) BIN2? · `ClosedAtUtc` datetime2(3)? · `RequestNoteText` nvarchar(1000)? · `ResponseExportJobId` uid? · bloque `[C]`. `PK_ArcoRequest` (`Id`, no agrupada), `CIX_ArcoRequest` único agrupado `(TenantId, FolioNumber)` (la bandeja de un tenant en el orden de sus folios, 33f), `UQ_ArcoRequest_TenantId_Folio` (el UQ de 06), `IX_ArcoRequest_TenantId_Status_ResponseDueDate` (las abiertas por plazo, para `ArcoDeadlineJob` de 33g), `IX_ArcoRequest_TenantId_SubjectEmployeeId` (filtrado por `IS NOT NULL`: las de un trabajador, para el portal de 33e-2) y `UQ_ArcoRequest_TenantId_Id` (la llave de sus eventos, su resolución y la bitácora de purga). CHECK: `FolioNumber` (de 1 a `ArcoFolio.MaxNumber`), `Folio` (el de su número como lo escribe `ArcoFolio.Format`, sin blancos al final), `Kind`, `Controller`, `Intake`, `Channel`, `ChannelOfIntake` (`ArcoRequests.ChannelsOf`), `Portal` (nombra al trabajador, la presenta la persona y nace verificada), `Status`, `ReceivedDate` (la fecha de la zona del tenant, ± un día del instante), `Deadlines` (cada plazo después de la recepción; la alerta antes del fin del plazo de respuesta; el reenvío dentro de él), `Forward` (solo la que Jornada recibió para el empleador tiene día de reenvío, y se reenvía antes de cualquier acto del responsable), `Order` (recepción, reenvío, ampliación, respuesta y cierre en ese orden), `Extension`, `ExtensionReason`, `Answer`, `OutcomeCode`, `Rejection`, `RejectionReasonCode`, `Closed` y `RequestNoteText`. Mutables: `Status`, `ForwardedAtUtc`, `PreventiveAlertDate`, `ResponseDueDate`, `ExtendedAtUtc`, `ExtensionReason`, `AnsweredAtUtc`, `OutcomeCode`, `EffectDueDate`, `RejectionReasonCode`, `ClosedAtUtc`, `RequestNoteText`, `ResponseExportJobId`, `UpdatedAtUtc`, `UpdatedByUserId`.
- **`compl.ArcoRequestEvent`** (`AppendOnly`): `Id` uid · `TenantId` · `ArcoRequestId` uid · `Act` varchar(16) BIN2 · `FromStatus` varchar(24) BIN2? · `ToStatus` varchar(24) BIN2 · `ActedAs` varchar(24) BIN2 · `RecordedAtUtc` datetime2(3) · `ActorUserId` uid? · `ActorKind` varchar(16) BIN2 · `OnBehalfOfUserId` uid?. `PK_ArcoRequestEvent` (`Id`, no agrupada), `CIX_ArcoRequestEvent` único agrupado `(TenantId, ArcoRequestId, RecordedAtUtc, Id)` (la historia de una solicitud en orden), `UQ_ArcoRequestEvent_TenantId_ArcoRequestId_Act` (cada acto una vez por solicitud) y `FK_ArcoRequestEvent_ArcoRequest` `(TenantId, ArcoRequestId)`. CHECK: `Act`, `FromStatus` (nulo solo en la recepción), `ToStatus`, `ActedAs` (persona, responsable del empleador o Jornada como encargado), `Transition` (una de las 22 filas de `EventRows`; la recepción y los demás actos van en ramas separadas para que un `FromStatus` nulo no deje la condición en "desconocido", que un CHECK deja pasar), `ActorKind` (el `[E]` de 06 §1.4) y `Actor` (una persona con su usuario: `User` en su propio nombre, sin `OnBehalfOfUserId`, o `Support` siempre con `OnBehalfOfUserId`; la segunda mitad la agregó 33c-1, §11).
- **`compl.ArcoResolution`** (`AppendOnly`): `TenantId` · `ArcoRequestId` uid · `CanonicalVersion` int · `DecidedByUserId` uid · `DecidedAtUtc` datetime2(3) · `OutcomeCode` varchar(32) BIN2 · `CanonicalJson` nvarchar(max) · `ResolutionSha256` binary(32). `PK_ArcoResolution` agrupada `(TenantId, ArcoRequestId)` (una por solicitud: en 07 gana la primera resolución), `UQ_ArcoResolution_TenantId_ArcoRequestId_ResolutionSha256` (la llave de sus corridas) y `FK_ArcoResolution_ArcoRequest`. CHECK: `CanonicalVersion` (de 1 a `ArcoResolutions.CanonicalVersion`), `OutcomeCode` y `CanonicalJson` (un objeto JSON).
- **`compl.ArcoCommandRun`** (`AppendOnly`): `Id` uid · `TenantId` · `ArcoRequestId` uid · `ResolutionSha256` binary(32) · `Measure` varchar(32) BIN2 · `DataCategory` varchar(32) BIN2 · `IsDryRun` bit · `OperatorUserId` uid · `StartedAtUtc` datetime2(3) · `CompletedAtUtc` datetime2(3) · `ItemCount` int · `HeldCount` int · `OutputSha256` binary(32). `PK_ArcoCommandRun` (`Id`, no agrupada), `CIX_ArcoCommandRun` único agrupado `(TenantId, ArcoRequestId, StartedAtUtc, Id)`, `UQ_ArcoCommandRun_Execution` `(TenantId, ArcoRequestId, Measure, DataCategory)` filtrado por `IsDryRun = 0` (una ejecución por medida y categoría; las simulaciones se repiten), `IX_ArcoCommandRun_TenantId_ArcoRequestId_ResolutionSha256` y `FK_ArcoCommandRun_ArcoResolution` `(TenantId, ArcoRequestId, ResolutionSha256)` (la corrida ejecuta exactamente la resolución autorizada). CHECK: `Measure` (sin `None`), `DataCategory` (las diez de 06), `MeasureOfCategory` (una medida que 08 §4.10 ofrece para la categoría: nunca suprimir el registro de jornada ni la bitácora), `Completed` (nunca antes de su inicio) y `Counts` (≥ 0).
- **`compl.PurgeLogEntry`**: `FK_PurgeLogEntry_ArcoRequest` `(TenantId, ArcoRequestId)` → `ArcoRequest (TenantId, Id)`, la que §9 anunció.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Solo las solicitudes del empleador** (`CK_ArcoRequest_Controller` admite solo `Employer`): la pregunta 4 de §8 (§5, pregunta 9) sigue abierta, y mezclar en el tenant del empleador las solicitudes de las finalidades propias de Jornada sería incompatible con cualquier respuesta que las ponga en un almacén de la plataforma. La columna ya existe: admitirlas es ampliar `ArcoVocabulary.ControllerValues`, que amplía el CHECK y las filas de los eventos (con `JornadaResponsible`), un cambio *expand*.
- `SUPUESTO:` **`ArcoRequest` es `ContentImmutable`**, más estricta que la clase "Mutable" de 06: su folio, su recepción, su derecho, su responsable, su canal, su sujeto y el día de reenvío nunca cambian; los actos cambian solo las columnas mutables. Un CHECK no ve la fila anterior, así que volver a un estado anterior lo impiden el dominio (`ArcoMachine.Decide`) y el escritor de 33e; la historia queda en los eventos, que son append-only y no repiten actos.
- `SUPUESTO:` **El folio es `A-` y al menos cuatro dígitos, por tenant** (`ArcoFolio`, 33a-2), con su número en `FolioNumber`. El escritor de 33e-1 toma el mayor número del tenant más uno con `UPDLOCK, HOLDLOCK` en la transacción de la recepción (RLS hace que ese mayor sea el del tenant de la sesión) y el UQ es la red de seguridad. Una transacción que falla no consume número, así que no hay huecos; sin `SEQUENCE`, que sería un objeto por tenant.
- `SUPUESTO:` **Columnas que 06 no tiene**, todas del dominio de 33a-2: `FolioNumber`, `Controller`, `Intake`, `ReceivedDate` (la fecha de la recepción en la zona del tenant, desde la que cuentan los días hábiles), `ForwardDueDate` y `ForwardedAtUtc` (el reenvío del encargado, PRV-021), `PreventiveAlertDate` (D56), `ExtensionReason`, `AnsweredAtUtc`, `RejectionReasonCode` y `ClosedAtUtc`. Sin ellas, la bandeja (33f) y `ArcoDeadlineJob` (33g) tendrían que reconstruir el estado desde los eventos.
- `SUPUESTO:` **El `Comment` (SUP) que 06 da al evento se omite** de la tabla de eventos: una tabla append-only no se puede disociar (sin `UPDATE`), y el único comentario del dominio es el motivo de la ampliación, que vive en `ArcoRequest.ExtensionReason`, mutable solo para poder borrarlo (06 §5.4). Por eso `CK_ArcoRequest_ExtensionReason` admite una ampliación sin motivo (disociado) pero nunca un motivo en blanco ni sin ampliación.
- `SUPUESTO:` **El `LegalExceptionCode` de 06 se omite**: el fundamento se decide por categoría (`ArcoDecision.Grounds`) y vive en la forma canónica de la resolución; un código único por solicitud no puede decir a qué categoría se refiere.
- `SUPUESTO:` **Una resolución por solicitud**, con su forma canónica (`ArcoResolutions.Canonical`, sin texto libre: ids, folio, derecho, categorías, medidas y fundamentos) y su SHA-256 sobre JCS. SQL no recalcula el hash (JCS no existe en SQL): lo calcula el escritor de 33e y lo verifica la herramienta de 33h antes de ejecutar.
- `SUPUESTO:` **Una corrida de la herramienta es una medida sobre una categoría**, se escribe al terminar (una corrida que falla no deja fila; cómo se registra el fallo lo decide 33h) y apunta a la resolución por su hash, así que solo ejecuta lo autorizado. Cada medida se ejecuta una vez por solicitud y categoría; las simulaciones (`IsDryRun`) se repiten. `HeldCount` cuenta lo que un legal hold retuvo (D28) y `OutputSha256` es el digest de lo que tocó o entregó.
- `SUPUESTO:` **`RequestNoteText` y `ExtensionReason` son mutables solo para borrarlos** (06 §5.4: el texto libre se suprime); el esquema no impide cambiarlos por otro texto, lo impide el escritor de 33e.
- `SUPUESTO:` **Cada acto ocurre una vez por solicitud** (`UQ_ArcoRequestEvent_TenantId_ArcoRequestId_Act`): la máquina no tiene ciclos salvo el reenvío, que se queda en `Received` y el dominio permite una vez (`AlreadyForwarded`); `ArcoVocabularyTests` recorre todos los caminos.
- `SUPUESTO:` **Actúa siempre una persona con su usuario** (`User` en su propio nombre, o `Support` en nombre de alguien, con `OnBehalfOfUserId`), nunca `System` ni `Kiosk`: en D56 nada de una solicitud es automático. El CHECK de esta parte solo exigía el usuario; desde 33c-1 exige también que `User` no lleve `OnBehalfOfUserId` y que `Support` siempre lo lleve (§11).
- **La llave foránea de la bitácora de purga** se agrega a una tabla existente; nada escribe todavía `PurgeLogEntry.ArcoRequestId` (la tubería es de 33c), así que se crea con verificación sin fallar. La compuerta de *expand/contract* no marca `AddForeignKey`.
- **Cuánto viven estas filas:** 06 no da plazo a la solicitud ni a su historia; se conservan con la vida del tenant hasta que BLK-F2-001 defina su retención. Ninguna tabla ARCO tiene `retentionDelete`.
- **Sin datos personales en logs:** `RequestNoteText` y `ExtensionReason` son texto libre que puede llevar datos personales y nunca van a logs; los eventos, la resolución y las corridas solo llevan ids, vocabularios, conteos y digests.
- **Nada lee ni escribe estas tablas todavía** fuera de las pruebas: el escritor es de 33e, la bandeja de 33f, el job de 33g y la herramienta de 33h. Sin endpoints, sin jobs, sin paquetes nuevos y sin registros en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`.

### `PREGUNTA ABIERTA` (continúan las de §9)

14. **Dónde viven las solicitudes de las finalidades propias de Jornada** (§8, pregunta 4; §5, pregunta 9). (Solo las del empleador; las de Jornada se rechazan hasta la respuesta, y admitirlas en el tenant es un cambio *expand* del CHECK.)
15. **El `Comment` (SUP) del evento.** ¿Una tabla suprimible `compl.ArcoRequestNote` para los comentarios de los actos, o 06 quita la columna y el único comentario es el motivo de la ampliación? (Lo segundo, en `ArcoRequest.ExtensionReason`.)
16. **`LegalExceptionCode`.** ¿Se quita de 06 porque el fundamento vive por categoría en la resolución, o se conserva como resumen (y cuál, si hay varias categorías)? (Se omite.)
17. **Una sola ejecución por solicitud, medida y categoría.** ¿Cómo se repite una ejecución cuando se levanta un hold que retuvo elementos (`HeldCount` > 0)? (No se repite; volver a aplicar las purgas después de una restauración usa la bitácora de purga, PRV-026, no una corrida nueva. Si se decide repetir, un número de intento en el UQ es un cambio *expand*.)
18. **`ResponseExportJobId`.** ¿A qué trabajo de exportación apunta (la entrega del acceso, 33h) y con qué llave foránea? (Columna opcional de 06 sin llave foránea.)
19. **Clase de `ArcoRequest`.** ¿Se ratifica `ContentImmutable` en lugar de la "Mutable" de 06? (Así, `SUPUESTO` de esta parte.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| D56, PRV-018 (folio por tenant, recepción, plazos en días hábiles con alerta preventiva y una ampliación; cada estado con los actos que llevan a él) | `compl.ArcoRequest` y sus CHECK | `ArcoSchemaTests.D56_PRV_018_a_request_has_its_folio_its_receipt_and_its_deadlines_and_each_status_has_exactly_the_acts_that_lead_to_it`, `D56_the_folio_counts_the_requests_of_each_tenant_from_A_0001_with_the_largest_of_the_tenant_plus_one`; `ArcoVocabularyTests.D56_the_shape_of_each_status_is_exactly_what_the_acts_of_the_machine_leave`, `D56_the_folio_check_writes_the_folio_of_a_number_as_the_domain_does` |
| PRV-021, D56 (el encargado reenvía antes de cualquier acto del responsable; cada evento es un acto de la máquina por la parte que pide) | `CK_ArcoRequest_Forward`, `compl.ArcoRequestEvent`, `CK_ArcoRequestEvent_Transition` | `ArcoSchemaTests.D56_PRV_021_an_event_records_one_act_of_the_machine_by_the_part_its_row_asks_for_and_each_act_once_per_request`; `ArcoVocabularyTests.D56_PRV_021_the_events_are_the_receipts_and_the_rows_of_the_machine_and_each_act_happens_once_in_a_life` |
| PRV-020, 07, 08 §4.10 (una resolución autorizada; la herramienta ejecuta exactamente esa, con una medida que la matriz ofrece para la categoría) | `compl.ArcoResolution`, `compl.ArcoCommandRun`, `FK_ArcoCommandRun_ArcoResolution`, `CK_ArcoCommandRun_MeasureOfCategory` | `ArcoSchemaTests.D56_a_request_has_one_authorized_resolution_and_a_run_of_the_tool_executes_exactly_it_once_per_measure_and_category`; `ArcoVocabularyTests.D56_a_run_executes_on_a_category_only_a_measure_the_matrix_offers_for_it` |
| PRV-026, D28 (la bitácora de una operación ARCO nombra una solicitud de su tenant) | `FK_PurgeLogEntry_ArcoRequest` | `RetentionSchemaTests.PRV_026_D28_a_purge_log_entry_says_what_was_done_to_a_category_in_a_store_for_exactly_one_run_or_arco_request_without_personal_data`; `ArcoSchemaTests.SEC_002_the_requests_their_events_resolutions_and_runs_of_a_tenant_are_invisible_and_closed_to_another_and_without_a_tenant_nothing_is_seen` |
| 06 §5.1, SEC-005, TST-046 (contenido inmutable de la solicitud; eventos, resolución y corridas append-only) | `db/security/table-classes.json`, `HasTrigger` | `ArcoSchemaTests.SEC_005_of_a_request_only_its_acts_change_and_its_events_resolution_and_runs_are_append_only` |
| SEC-002, TST-049 (RLS en cada tabla con `TenantId`; llaves foráneas con el tenant) | RLS por introspección, FK `(TenantId, …)` | `ArcoSchemaTests.SEC_002_the_requests_their_events_resolutions_and_runs_of_a_tenant_are_invisible_and_closed_to_another_and_without_a_tenant_nothing_is_seen`; `TenantIsolationTests.SEC_002_a_select_without_where_on_every_tenant_table_returns_only_the_rows_of_the_tenant_of_the_session`, `SEC_002_without_a_tenant_in_the_session_every_tenant_table_returns_no_row`; `RlsCoverageTests.SEC_002_the_migrator_covers_every_tenant_table_with_one_filter_and_three_block_predicates` |
| 06 ENT-ArcoRequest (columnas, tipos y longitudes; vocabularios) | migración `ArcoRequestsEventsResolutionsAndCommandRuns` | `ArcoSchemaTests.The_columns_of_the_arco_tables_are_those_of_06_with_their_check_constraints_and_the_trigger_of_their_class`; `ArcoVocabularyTests.D56_the_values_of_the_columns_are_exactly_those_of_06_and_of_the_domain_in_their_order`, `Every_value_fits_its_column_and_the_lengths_of_the_free_text_are_those_the_domain_checks`, `The_check_constraints_are_written_from_the_vocabulary_and_each_lets_through_what_another_check_refuses` |
| El modelo de EF es el de sus migraciones; EF escribe y lee a través del trigger | `ComplianceDbContext` | `MigrationsModelTests.The_model_of_each_context_is_the_one_of_its_migrations`; `ArcoSchemaTests.EF_Core_writes_a_request_with_its_events_its_resolution_and_a_run_for_the_tenant_of_the_scope_and_another_tenant_does_not_read_them` |

No registra requisitos en los gates: PRV-018…021 necesitan el escritor (33e), la bandeja (33f), el job (33g) y la herramienta (33h); TST-098 se acredita en 33l.

### Cambios a docs propuestos (PR de documentación aparte)

- **06 ENT-ArcoRequest:** las columnas de esta parte (`FolioNumber`, `Controller`, `Intake`, `ReceivedDate`, `ForwardDueDate`, `ForwardedAtUtc`, `PreventiveAlertDate`, `ExtensionReason`, `AnsweredAtUtc`, `RejectionReasonCode`, `ClosedAtUtc`) con sus vocabularios; el formato del folio (`A-` y al menos cuatro dígitos, por tenant); los CHECK de forma por estado; quitar `LegalExceptionCode` (`PREGUNTA ABIERTA` 16).
- **06, eventos de la solicitud:** `Act`, `FromStatus`, `ToStatus`, `ActedAs` y el bloque `[E]`, cada acto una vez por solicitud, sin `Comment` (`PREGUNTA ABIERTA` 15).
- **06 ENT-ArcoResolution y ENT-ArcoCommandRun** (nombradas en §6): sus columnas, claves y llaves foráneas, `AppendOnly`.
- **06 ENT-PurgeLogEntry:** la llave foránea `(TenantId, ArcoRequestId)` a la solicitud.
- **06 §5.1:** `compl.ArcoRequest` en `ContentImmutable` con sus mutables (`PREGUNTA ABIERTA` 19); `compl.ArcoRequestEvent`, `compl.ArcoResolution` y `compl.ArcoCommandRun` en `AppendOnly`.

### Verificación local

Desde la raíz, con .NET 10.0.404: `dotnet build Jornada.slnx -c Release -warnaserror` (0 advertencias), `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build` (385, con las 7 de `ArcoVocabularyTests`), `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` (225), `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build` (42), `dotnet ef migrations has-pending-model-changes` del contexto de Compliance (sin cambios), `python3 tools/check_expand_contract.py --base origin/main --head HEAD`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_banned_packages.py`, `python3 .github/scripts/check-pins.py` y `python3 tools/check_conventional_commits.py`. `tests/Jornada.IntegrationTests` compila; sus pruebas (las 8 de `ArcoSchemaTests`, las de `RetentionSchemaTests` y las de aislamiento) corren en CI, que tiene SQL Server en contenedor.

## 11. Contrato por categoría e `IsHeld()` (parte 33c-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Contrato por categoría | `Compliance.Contracts/Retention/IRetentionHandler.cs` | `IRetentionHandler` (`Category`, `Store`, `ExpireAsync(RetentionContext, CancellationToken)`) e `IPersonalDataHandler : IRetentionHandler` (`Rectification`, `AccessAsync`, `BlockAsync`, `SuppressAsync`, cada una con `PersonalDataContext` y `CancellationToken`), todas `Task<PersonalDataResult>`. Las firmas que §2 dejaba orientativas. |
| Almacén y titular | `PersonalDataStore.cs`, `PersonalDataSubject.cs` | `PersonalDataMedium` (`Sql`, `Blob`: exactamente `PurgeLogEntry.Store` de 06) y `PersonalDataStore` (medio y nombre: `schema.Table` o el contenedor de Blob, validados como identificadores). `PersonalDataSubject`: el `EmployeeId`, el `UserId` o los dos, nunca ninguno. |
| Rectificación | `PersonalDataRectification.cs` | `RectificationRoute` (`CorrectionEvent`, `AuditedEdit`, `NotApplicable`) y `PersonalDataRectification`, que lleva fundamento si y solo si la ruta es `NotApplicable`. `PersonalDataGround`: los cinco fundamentos de la matriz ARCO que valen para todo dato de una categoría (`LegalObligation`, `TimeRecordRequiredByLaw`, `SecurityAndIntegrity`, `CapturedTechnicalDatum`, `RightNotApplicableToCategory`). |
| Resultado | `PersonalDataResult.cs` | `PersonalDataAction` (los cinco de `PurgeLogEntry.Action` en su orden, más `Delivered` del acceso); `PersonalDataOutcome` (acción, `SubjectRef` seudónimo, conteo ≥ 0 y SHA-256 de 32 bytes de los ids, copiado); `PersonalDataResult` (los resultados, o `NotApplicable(fundamento)`: la operación que no aplica se declara, no se omite). |
| Contextos | `RetentionContext.cs`, `PersonalDataContext.cs` | `RetentionContext`: tenant, corrida, `RetentionMeasure` (`Block`, `Dissociate`, `Delete`, los de 06 ENT-RetentionPolicy), `RetentionSelection` (`RecordedBefore(instante)` para los plazos por antigüedad, `OfSubjects(titulares)` para los que cuentan desde la baja), `dry-run` y el filtro. `PersonalDataContext`: tenant, solicitud ARCO, titular, `dry-run` y el filtro. Solo ids, enumeraciones, instantes de NodaTime y digests. |
| Consulta de retención legal | `ILegalHoldQueries.cs` | `ILegalHoldQueries.IsHeldAsync(TenantId, PersonalDataSubject, DataCategory, DateInterval?, CancellationToken)` → `ValueTask<LegalHoldVerdict>`; `ILegalHoldFilter.IsHeldAsync(PersonalDataSubject, DateInterval?, CancellationToken)`, el mismo atado a un tenant y una categoría, que la tubería de 33c-2 da al handler; `LegalHoldVerdict` (`Reason`: `NotHeld`, `CoveredByHold`, `SubjectUnresolved`; `Holds`; `IsHeld`). |
| Implementación | `Compliance/Retention/LegalHoldQueries.cs`, `LegalHoldVerdicts.cs`; `ComplianceModule.cs` | `LegalHoldQueries` abre el ámbito del tenant del dato (RLS y filtro de EF), resuelve a la persona, la ubica con `IOrganizationQueries.GetEmployeePlacementsAsync`, lee en una sentencia los holds no levantados con todas sus categorías y llama a `LegalHoldVerdicts.Evaluate`, que convierte las filas en los holds de 33a-1 y aplica `LegalHolds.Covering`. Registrada como `AddScoped<ILegalHoldQueries, LegalHoldQueries>()`. |
| MINOR de #391 | `Compliance/Persistence/ArcoVocabulary.cs`; `Migrations/20261214054030_ArcoRequestEventActorOnBehalfOf.cs` | `CK_ArcoRequestEvent_Actor` nuevo (abajo), con una migración nueva que lo quita y lo vuelve a crear (y la inversa en `Down`) y la instantánea del modelo. La migración de 33b-2 no se toca. |
| Pruebas | `tests/Jornada.Modules.Compliance.Tests/Retention/LegalHoldVerdictsTests.cs` (7), `PersonalDataContractsTests.cs` (10), `Persistence/ArcoVocabularyTests.cs`; `tests/Jornada.IntegrationTests/LegalHoldQueriesTests.cs` (3), `ArcoSchemaTests.cs` | Abajo, en la trazabilidad. |

### Cómo falla cerrado

`IsHeldAsync` responde "retenido" en lugar de dejar correr una supresión cuando:

- **La persona no se puede resolver:** el `EmployeeId` no es un trabajador del tenant (Organization devuelve `null`), o el `UserId` no tiene trabajador (`ITenantMembers.FindAsync`). Responde `SubjectUnresolved` aunque el tenant no tenga ningún hold.
- **Un hold activo no tiene categorías:** cubre todas las categorías, siempre dentro de su alcance (un hold de otra persona no retiene nada de esta).
- **Un hold nombra una categoría que el código no conoce:** igual, todas.
- **El tipo de alcance no se conoce:** cubre a todos (la rama `_ => true` de 33a-1). La comparación es estricta: `"1"` no es `WorkSite`, como `Enum.Parse` lo leería.
- **El estado no se conoce:** el hold se toma como activo.
- **El llamador está en el ámbito de otro tenant:** `TenantScope.Begin` lanza `InvalidOperationException`, y la supresión no ocurre.
- **La categoría pedida no es una de las diez:** `ArgumentOutOfRangeException`, porque ningún hold podría nombrarla y el dato nunca quedaría retenido.

Los CHECK de 33b-1 ya impiden en la base un tipo, un estado o una categoría desconocidos; solo el hold sin categorías puede existir (son filas aparte). El resto es defensa en profundidad. Lo resuelto así se reporta **sin ids ni datos personales**: el contador `legal_hold.failed_closed` con la etiqueta `status` (`subject_unresolved`, `hold_without_categories`, `category_unknown`, `scope_type_unknown`, `status_unknown`), y para un hold inconsistente un `Warning` con `EventId` 3301 que lleva solo el tipo y el conteo. Una persona sin trabajador se cuenta, pero no se escribe en el log: es normal para un administrador.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El almacén lleva su nombre**, no solo su medio, porque el inventario y el gate de D56 (33c-2) comparan tabla por tabla: un módulo con dos tablas de una categoría registra dos handlers. El nombre es un identificador validado (`schema.Table`, o un contenedor según las reglas de Blob Storage), nunca texto libre. Dispositivo y caché siguen fuera, como en `PurgeLogEntry.Store` (`PREGUNTA ABIERTA` 13).
- `SUPUESTO:` **Un solo titular para los dos tipos de dato:** el trabajador (`EmployeeId`), el usuario (`UserId`) o los dos. Cuando trae trabajador, `IsHeld()` evalúa ese trabajador aunque también traiga usuario. Con solo usuario, lo resuelve con los miembros del tenant en cualquier estado de la membresía: un extrabajador sigue siendo la misma persona.
- `SUPUESTO:` **La selección de una corrida** es por antigüedad (`RecordedBefore`, para `FixedDays`) o por titulares cuyo plazo desde la baja venció (`OfSubjects`, para `ActiveAfterTerminationDays` y `BlockedUntilYearsAfterTermination`). La calcula la tubería con la política vigente y las bajas de Organization; el handler nunca lee la política. Las medidas son las de 06 ENT-RetentionPolicy (`Block`, y luego `FinalAction` `Dissociate` o `Delete`), sin truncado.
- `SUPUESTO:` **`PersonalDataAction` repite `PurgeLogAction` y agrega `Delivered`**, que la tubería registra en la bitácora de auditoría y no en la de purga. `Truncated` se conserva por la misma razón que en 33b-1 (`PREGUNTA ABIERTA` 12).
- `SUPUESTO:` **Un handler solo declara fundamentos que valen para toda su categoría.** Los que dependen del caso (un hold, una disputa abierta, una relación laboral vigente, la política del centro) los establecen la tubería y la resolución, nunca el handler. Cada nombre es un fundamento de `ArcoGround` que puede fundar una decisión, para que la respuesta cite el mismo código; una prueba lo comprueba.
- `SUPUESTO:` **El resultado lleva el SHA-256 de los ids, no los ids.** La forma canónica de los ids que entran al hash la fija 33c-2 con la tubería (§9 lo dejaba a 33c). El contrato exige solo 32 bytes y guarda una copia.
- `SUPUESTO:` **El acceso no entrega los datos a través de este contrato todavía:** `AccessAsync` reporta lo que se entregaría (`Delivered`, conteo y digest). El canal de los datos es el motor de exportación de 33i-1, que agregará un miembro al contrato. Ningún módulo lo implementa todavía, así que agregarlo no rompe nada. **Corrección (33i-1a, §16):** cuando llegó 33i-1, Notifications ya lo implementaba (BLK-F1-021, parte 21e-1). El miembro, `DeliverAsync`, entró con la entrega de sus dos handlers.
- `SUPUESTO:` **El filtro se consulta por candidato.** 06 ENT-LegalHold permite también "traducirlo a su consulta"; esa forma de conjunto llega con el primer handler que la necesite (33g-1), como un miembro más de `ILegalHoldFilter`.
- `SUPUESTO:` **`IsHeldAsync` no recibe un instante:** evalúa ahora, con el reloj del servidor, o en la última colocación leída si es posterior. Un llamador con un instante viejo dejaría fuera un hold reciente (fallaría abierto); un reloj de este servidor atrasado respecto del que colocó el hold, también. Todo hold leído no está levantado, así que congela desde su colocación.
- `SUPUESTO:` **Los holds y sus categorías se leen en una sola sentencia** (unión externa). Un hold colocado o levantado entre dos lecturas no puede aparecer sin sus categorías, lo que lo retendría todo y lo reportaría sin razón. No se leen el expediente ni el motivo, que son texto libre.
- `SUPUESTO:` **En el Worker no se resuelve ningún usuario:** su host registra `NoTenantMembers`, así que el dato de quien solo trae `UserId` queda retenido ahí (falla cerrado). La tubería de 33c-2 resuelve al trabajador antes, o pasa el `EmployeeId` (`PREGUNTA ABIERTA` 21).
- `SUPUESTO:` **Se reporta en cada llamada**, una línea por tipo de anomalía. Una corrida que pregunta por miles de candidatos con un hold inconsistente escribiría una advertencia por candidato; la tubería de 33c-2 puede leer los holds una vez por operación y reportar una vez.
- **Sin implementaciones en otros módulos**, sin endpoints, sin jobs, sin eventos de integración, sin paquetes nuevos y sin registros en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`. Nada llama todavía a `IsHeldAsync` fuera de las pruebas. Los handlers de Organization y Scheduling que §2 anticipa los escribe la parte que los use; el inventario de 33c-2 los lista como pendientes.

### El MINOR de la revisión de 33b-2 (PR #391, hilos 4908632862 y 4908635820)

`CK_ArcoRequestEvent_Actor` solo exigía que actuara una persona con su usuario. Ahora `User` actúa en su propio nombre (`ActorUserId IS NOT NULL AND OnBehalfOfUserId IS NULL`) y `Support` siempre dice en nombre de quién (`ActorUserId IS NOT NULL AND OnBehalfOfUserId IS NOT NULL`). Un evento append-only que no dice por quién actuó el soporte quedaría así para siempre. El texto sale de `ArcoVocabulary.ActorCheck`, y lo aplica una migración nueva, `20261214054030_ArcoRequestEventActorOnBehalfOf` (`DropCheckConstraint` y `AddCheckConstraint`; `Down` vuelve al CHECK de 33b-2). Ningún código escribe todavía `compl.ArcoRequestEvent`, así que ninguna fila puede incumplirlo al crearse con verificación. `ArcoSchemaTests` suma dos casos: soporte sin `OnBehalfOfUserId`, y un usuario con él.

### `PREGUNTA ABIERTA` (continúan las de §10)

20. **`SupportGrantId` en el evento ARCO.** 06 SupportGrant dice que todas las acciones del soporte llevan `SupportGrantId` en `compl.AuditEntry`, y ENT-ArcoRequestEvent no tiene esa columna. ¿Un acto del soporte sobre una solicitud ARCO lleva su `SupportGrantId` en el evento, o basta la entrada de auditoría? (Basta la auditoría: el evento dice quién actuó y en nombre de quién. Agregar después una columna opcional es un cambio *expand*.)
21. **El dato de un usuario que no es trabajador.** Un hold se evalúa sobre el trabajador (persona, centro o razón social). Un usuario sin trabajador (un administrador; sus datos de `Account` y `Audit`) no se puede ubicar, así que hoy queda retenido siempre. ¿Se evalúa ese usuario solo contra los holds de `Tenant`, que son los únicos que pueden alcanzarlo, o se agrega un alcance `User` a 06? (Retenido, falla cerrado; lo necesitarán la retención de `Account` en BLK-F2-001 y la supresión de una cuenta en 33h. Recomendación: solo contra los holds de `Tenant`.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| D28, 06 ENT-LegalHold (`IsHeld()` antes de suprimir, con la regla de 33a-1 y las adscripciones de Organization) | `LegalHoldQueries`, `LegalHoldVerdicts` | `LegalHoldVerdictsTests.D28_a_hold_in_force_on_the_person_or_where_they_were_on_the_days_of_the_datum_holds_it_and_says_which`; `LegalHoldQueriesTests.D28_D56_a_datum_is_held_by_the_holds_in_force_of_its_tenant_that_cover_its_category_and_where_the_person_was_placed` |
| D28 (falla cerrado: persona sin resolver, hold sin categorías o con lo desconocido, otro tenant en el ámbito) | `LegalHoldVerdicts.Evaluate`, `LegalHoldQueries.IsHeldAsync` | `LegalHoldVerdictsTests.D28_a_person_who_cannot_be_resolved_is_held_even_without_any_hold_and_is_reported`, `D56_an_active_hold_without_categories_is_inconsistent_holds_every_category_of_its_scope_and_is_reported`, `D28_a_category_a_kind_of_scope_or_a_state_this_code_does_not_know_holds_instead_of_letting_the_suppression_run`, `D28_a_hold_placed_by_a_clock_ahead_of_this_server_is_in_force_from_the_moment_it_is_read`, `D28_a_category_outside_the_ten_of_06_is_refused_because_no_hold_could_ever_name_it`; `LegalHoldQueriesTests.D28_an_active_hold_without_categories_holds_every_category_of_its_scope_and_what_fails_closed_is_counted_without_ids`, `D28_a_caller_in_the_scope_of_another_tenant_is_refused_instead_of_reading_the_holds_of_either` |
| D56 (un hold cubre solo sus categorías y su periodo) | `LegalHoldVerdicts` sobre `LegalHolds.Covers` | `LegalHoldVerdictsTests.D56_a_hold_covers_only_its_categories_and_its_period_so_any_other_datum_is_free` |
| D56, §2 (contrato por categoría: almacén, titular, rectificación con fundamento, operación que no aplica declarada) | `IRetentionHandler`, `IPersonalDataHandler` y sus tipos | `PersonalDataContractsTests.D56_a_store_is_a_table_with_its_schema_or_a_container_never_free_text`, `D56_the_subject_is_a_worker_a_user_or_both_and_never_nobody`, `PRV_019_a_rectification_that_does_not_apply_says_why_and_only_it_does`, `D56_an_operation_that_does_not_apply_to_the_category_is_declared_with_its_ground_instead_of_omitted`, `D56_each_ground_a_handler_declares_is_a_ground_of_the_ARCO_matrix_that_may_found_a_decision` |
| PRV-023, PRV-020 (corrida y operación del titular con `dry-run` y filtro) | `RetentionContext`, `RetentionSelection`, `PersonalDataContext` | `PersonalDataContractsTests.PRV_023_a_run_selects_by_the_age_of_the_data_or_by_the_people_whose_term_ended_and_carries_the_filter_of_holds`, `PRV_020_an_operation_of_a_titular_names_its_request_its_titular_and_the_filter_of_holds` |
| PRV-025, PRV-026 (resultado verificable con los valores de la bitácora de 06) | `PersonalDataMedium`, `PersonalDataAction`, `PersonalDataOutcome`, `LegalHoldVerdict` | `PersonalDataContractsTests.PRV_025_the_media_and_the_actions_are_the_values_of_the_purge_log_and_the_access_adds_only_its_delivery`, `PRV_025_an_outcome_is_a_count_and_the_SHA_256_of_the_ids_and_the_handler_cannot_change_it_after_returning_it`, `D28_a_verdict_is_held_unless_no_hold_covers_the_datum_and_a_covering_one_names_its_holds` |
| SEC-002, TST-049 (los holds de otro tenant nunca llegan a la regla) | `TenantScope.Begin` en `LegalHoldQueries`, RLS de `compl` y `org` | `LegalHoldQueriesTests.D28_D56_a_datum_is_held_by_the_holds_in_force_of_its_tenant_that_cover_its_category_and_where_the_person_was_placed` |
| Invariante 9, PRV-002, SEC-047 (sin datos personales en logs ni métricas) | `[LoggerMessage]` 3301, `legal_hold.failed_closed` | `LegalHoldQueriesTests.D28_an_active_hold_without_categories_holds_every_category_of_its_scope_and_what_fails_closed_is_counted_without_ids`; reglas R8 y R9 de `Jornada.ArchitectureTests` |
| D56 (actor del evento ARCO; MINOR de #391) | `ArcoVocabulary.ActorCheck`, migración `ArcoRequestEventActorOnBehalfOf` | `ArcoVocabularyTests.The_check_constraints_are_written_from_the_vocabulary_and_each_lets_through_what_another_check_refuses`; `ArcoSchemaTests.D56_PRV_021_an_event_records_one_act_of_the_machine_by_the_part_its_row_asks_for_and_each_act_once_per_request` |

No registra requisitos en los gates: D28 y PRV-025 se acreditan cuando la tubería (33c-2), la API (33d) y los handlers (33g) los cubran de punta a punta, y TST-073 y TST-098 en 33g-2 y 33l.

### Cambios a docs propuestos (PR de documentación aparte)

- **05 §3.4 y §9.2:** las firmas de `IRetentionHandler`, `IPersonalDataHandler`, `ILegalHoldQueries` e `ILegalHoldFilter`, con sus tipos (ya anunciadas en §6).
- **06 ENT-LegalHold:** `IsHeld(...)` falla cerrado ante una persona sin resolver y un hold sin categorías, y evalúa ahora, con el reloj del servidor; el alcance de un usuario que no es trabajador (`PREGUNTA ABIERTA` 21).
- **06, eventos de la solicitud:** el bloque `[E]` con `User` en su propio nombre y `Support` siempre con `OnBehalfOfUserId`; `SupportGrantId` si el dueño lo decide (`PREGUNTA ABIERTA` 20).

### Verificación local

Desde la raíz, con .NET 10.0.404:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 402, con las 17 nuevas.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 225.
- `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build`: 42.
- `dotnet ef migrations has-pending-model-changes` del contexto de Compliance: sin cambios.
- `python3 tools/check_expand_contract.py --base origin/main --head HEAD`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_banned_packages.py`, `python3 .github/scripts/check-pins.py`, `python3 tools/check_conventional_commits.py` y `pnpm run format:check`.

`tests/Jornada.IntegrationTests` compila. Sus pruebas (las 3 de `LegalHoldQueriesTests` y los dos casos nuevos de `ArcoSchemaTests`) corren solo en CI, que tiene SQL Server en contenedor.

## 12. Tubería única de los datos personales (parte 33c-2a)

33c-2 se partió en dos por tamaño (plan, punto 5): esta parte trae la tubería, la forma canónica de los ids y del resultado, y sus pruebas; **33c-2b** trae `LegalHoldPlacedV1`/`LegalHoldReleasedV1`, el inventario de categorías por almacén y la prueba de arquitectura. Ninguna de las dos depende de la otra.

| Qué | Dónde | Cómo |
|---|---|---|
| Forma canónica de los ids | `Compliance.Contracts/Retention/PersonalDataItems.cs`; `PersonalDataOutcome.Of` en `PersonalDataResult.cs` | `PersonalDataItems.Canonical` y `Sha256` sobre ids `Guid` o llaves `bigint`; `PersonalDataOutcome.Of(acción, sujeto, ids)` cuenta los ids distintos y calcula su digest en una sola pasada. Es la forma de `PurgeLogEntry.ItemsSha256`. |
| Filtro de retención legal | `Compliance/Retention/LegalHoldFilter.cs`; `LegalHoldReason.EvaluationFailed` y `LegalHoldVerdict.Unevaluated` en `ILegalHoldQueries.cs` | `ILegalHoldFilter` atado al tenant y la categoría de la operación sobre `ILegalHoldQueries.IsHeldAsync`. Cuenta las preguntas (`Asked`) y los "retenido" (`Held`). Si la consulta falla, retiene. |
| Candado por tenant | `Compliance/Retention/RetentionLocks.cs` | `sp_getapplock` exclusivo sobre `compl.LegalHold/{tenant:N}`, dueño la transacción del comando, espera de 10 s. 33d lo tomará al colocar y levantar holds. |
| Reglas puras | `Compliance/Retention/PersonalDataOperations.cs` | `PersonalDataOperation` (`Expire`, `Access`, `Block`, `Suppress`); `Allowed` (las acciones que ordena cada operación); `Check` (los cuatro incumplimientos de `PersonalDataProblem`); `Totals`; `Output` (la salida canónica v1) y `Counts` (el resumen por almacén). |
| Tubería | `Compliance/Retention/PersonalDataPipeline.cs` | Los comandos internos `ExpirePersonalDataCommand` (una categoría de una corrida) y `ExecuteArcoMeasureCommand` (una medida de una resolución sobre una categoría), los dos con `PersonalDataReport`, y su handler `PersonalDataPipeline`. Lo registra el escaneo de `AddJornadaApplication`. |
| Pruebas | `tests/Jornada.Modules.Compliance.Tests/Retention/PersonalDataOperationsTests.cs` (4), `LegalHoldFilterTests.cs` (2); `tests/Jornada.IntegrationTests/PersonalDataPipelineTests.cs` (3) | Un handler falso de `Location` en `time.PunchLocation` en lugar de los de los módulos (33g en adelante). Los ayudantes de siembra de `LegalHoldQueriesTests` pasan a `internal` para reusarlos. |

### Qué hace una operación, en orden y en una transacción

1. **Ámbito:** el tenant del comando debe ser el del ámbito (`TenantScope`); si no, `InvalidOperationException` y no se lee nada. Todo lo demás corre bajo la RLS de ese tenant.
2. **Candado:** sin él en 10 s, `409 RetentionBusy`, sin tocar nada.
3. **Origen:**
   - Para una corrida, debe existir (`RetentionRunNotFound`) y estar `Running` (`RetentionRunClosed`), con un `SummaryJson` legible (`RetentionRunSummaryUnreadable`).
   - Para ARCO, la solicitud debe existir (`ArcoRequestNotFound`). La resolución debe ser la del hash dado, su contenido debe dar el hash guardado (JCS) y nombrar a la solicitud; si no, `ArcoResolutionMismatch`. Su decisión para la categoría debe ordenar esa medida (`Deliver`, `Block` o `Suppress`); si no, `403 ArcoMeasureNotResolved`.
4. **Idempotencia:** una ejecución real ya registrada responde `AlreadyDone` con los totales y el digest que guardó, sin llamar a ningún handler y sin otra entrada de auditoría. En ARCO se pregunta **antes** que el estado de la solicitud: una medida ejecutada responde `AlreadyDone` con su digest aunque la solicitud ya no esté `Answered` (por ejemplo, después de `mark-effected`, 33e-2). Las simulaciones se saltan este paso y siempre corren.
5. **Estado de la solicitud** (solo ARCO, cuando no hubo `AlreadyDone`): debe estar `Answered` (`ArcoRequestNotAnswered`) y tener trabajador (`ArcoSubjectUnknown`). Una simulación sobre una solicitud que ya no está `Answered` falla aquí.
6. **Handlers:** los de la categoría, en orden ordinal de su almacén, cada uno con su propio filtro. Dos handlers con el mismo almacén son un error de registro (`InvalidOperationException`).
7. **Contrato:** cada resultado pasa `Check`. Un incumplimiento lanza `InvalidOperationException` con el almacén y el incumplimiento, nunca con un id, y no se guarda nada de la operación, tampoco en una simulación.
8. **Resultado:** la salida canónica y su SHA-256 (JCS, `ICanonicalJson` de Integrity); los totales (`ItemCount` sin lo retenido y `HeldCount` con lo retenido).
9. **Bitácora de purga** (solo en ejecución real): una `PurgeLogEntry` por resultado con conteo mayor que cero, salvo `Delivered`. `Store` es el medio (`Sql`, `Blob`), como pide 06.
10. **Registro del origen:**
   - Una corrida guarda en `SummaryJson[categoría][medida]` los totales, `outputSha256` y los conteos por almacén y acción, solo en ejecución real.
   - ARCO escribe una fila `ArcoCommandRun`, real o simulada, con inicio, fin, operador, conteos y `OutputSha256`.
11. **Auditoría**, al final: `PersonalDataProcessed` o `PersonalDataSimulated` sobre `RetentionRun` o `ArcoRequest`. El alcance lleva categoría, operación, medida, `dryRun`, conteos y `outputSha256`, sin ids de personas.

### Cómo falla cerrado (D28)

- **La consulta de `IsHeld()` falla** (base de datos, tiempo de espera, una respuesta nula): el filtro responde `EvaluationFailed` (retenido). Lo cuenta en `legal_hold.failed_closed` con `status=evaluation_failed` y escribe un `Warning` (`EventId` 3302) con la categoría y la excepción, sin ids. Una cancelación no es una respuesta: se propaga y no se guarda nada.
- **La persona no se resuelve**, incluido un trabajador que nadie puede ubicar: `IsHeld()` de 33c-1 ya responde `SubjectUnresolved`. La prueba lo comprueba con un trabajador desconocido, que queda en `HeldSkipped`.
- **Un handler borra o disocia sin haber preguntado** ni una vez (`ErasedWithoutAskingTheFilter`); **le dijeron "retenido" y no reporta nada retenido** (`HeldButNotSkipped`); **reporta retenido sin que el filtro lo dijera** (`SkippedWithoutHold`); o **reporta una acción que la operación no ordena** (`ActionNotOrdered`, que incluye `Truncated`). En cualquiera de estos casos se revierte todo.
- **No se puede leer el origen** (el resumen de la corrida, la resolución o su hash): no se toca nada.
- **Simulación:** nada se borra. Los handlers reciben `DryRun` y la tubería no escribe bitácora de purga ni resumen.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Forma canónica de los ids, versión 1.** Es el arreglo JSON de los ids distintos como cadenas, en orden ordinal ascendente de su texto y escrito como lo escribe JCS (RFC 8785):
  - un `Guid` va en minúsculas con guiones (`"D"`);
  - una llave `bigint` va en decimal invariante (así, `"10"` va antes que `"9"`);
  - ningún id es `[]`;
  - el id vacío se rechaza.

  Esos caracteres nunca se escapan, así que cualquier JCS da los mismos bytes; una prueba lo compara con el JCS de `jornada-verify` y con vectores calculados fuera de .NET.
- `SUPUESTO:` **Salida canónica, versión 1** (`OutputSha256`):
  - Campos de la operación: `v`, `tenant`, `origin`, `originId`, `resolutionSha256` (solo ARCO), `operation`, `measure`, `category` y `dryRun`.
  - `stores`: cada uno con `store`, `notApplicable` (si la operación no aplica) y `outcomes`, que llevan `action`, `subjectRef` (si lo hay), `items` e `itemsSha256`.
  - Se omiten los campos nulos, no hay instantes y almacenes y resultados se ordenan. Así, repetir sobre los mismos datos da el mismo digest y el orden de los handlers no importa.

  Es la "salida canónica con su SHA-256" que 33h-1 imprime: el campo de `ArcoCommandRun` decía que la fijaba 33h, y ahora la fija esta parte.
- `SUPUESTO:` **Una operación es una categoría con una medida sobre todos los almacenes de esa categoría**, en una transacción. La idempotencia "por operación, folio o corrida, categoría y almacén" de §2 queda cubierta porque los almacenes de una operación se guardan todos o ninguno.
- `SUPUESTO:` **Idempotencia sin esquema nuevo.** Para una corrida, la marca es la entrada de la categoría y la medida en `SummaryJson`. Para ARCO, la fila `ArcoCommandRun` de ejecución, que su UQ de 33b-2 ya hace única. Sin migración.
- `SUPUESTO:` **Solo una corrida `Running` admite operaciones.** Cómo se reabre una corrida `Failed` del mismo día lo decide el dueño con BLK-F2-001 (`PREGUNTA ABIERTA` 22). Si se reabre la misma fila, el resumen hace que se salte lo ya hecho.
- `SUPUESTO:` **El candado cubre toda la operación**, también la simulación y el acceso, mientras los handlers trabajan. Una corrida larga hace esperar a la colocación de un hold (33d), y después de 10 s esta recibe `RetentionBusy`. Es el control de concurrencia que §2 pide: ningún hold se coloca ni se levanta entre `IsHeld()` y el borrado que permitió.
- `SUPUESTO:` **Para borrar o disociar hay que haber preguntado al filtro al menos una vez.** La forma de conjunto que §11 deja para 33g-1 será un miembro de `ILegalHoldFilter` que también cuente como pregunta. El bloqueo no exige preguntar, porque no pierde datos (`PREGUNTA ABIERTA` 23). El acceso ignora los holds, que congelan la supresión, no la entrega.
- `SUPUESTO:` **Qué acciones ordena cada medida:**
  - `Expire` con `Delete` solo borra, y con `Dissociate` solo disocia, como dice la política.
  - `Suppress` de una resolución borra o disocia, según 06 §8 para la categoría.
  - Las tres pueden reportar `HeldSkipped`.
- `SUPUESTO:` **Una categoría sin handlers registrados** da una operación vacía que se registra como hecha, sin tocar nada. Si debe fallar lo decide el dueño (`PREGUNTA ABIERTA` 25); 33c-2b deja el inventario listo sin conectarlo (§13).
- `SUPUESTO:` **Las simulaciones se auditan.** Una simulación ARCO lee los datos de una persona. En una corrida, son una entrada por categoría y día. `AlreadyDone` no se audita: no hizo nada.
- `SUPUESTO:` **El operador de ARCO lo pasa el comando** (`ArcoCommandRun.OperatorUserId`); el actor de la auditoría viene de `IAuditActorAccessor`. La herramienta de 33h-1 los hace coincidir.
- `SUPUESTO:` **Los holds no se cachean por operación** (la sugerencia de §11). Cada pregunta consulta. Cachearlos espera al primer handler real con volumen (33g-1).
- **Sin endpoints, jobs ni eventos**, sin paquetes nuevos, sin migraciones y sin registros en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`. Los comandos los despacharán `RetentionJob` (BLK-F2-001) y `jornada-admin` (33h-1). Rectificar y oponerse no pasan por la tubería (33h-2).

### `PREGUNTA ABIERTA` (continúan las de §11)

22. **Reabrir una corrida fallida del mismo día.** La UQ deja una corrida por tenant y día. ¿Se reabre la misma fila (`Failed` → `Running`, sin `CompletedAtUtc`) o se espera al día siguiente? (Recomendación: reabrir la misma fila. Sus entradas de purga ya la nombran, y el resumen hace que se salte lo hecho. Lo implementa BLK-F2-001.)
23. **¿El bloqueo consulta la retención legal?** Bloquear no pierde datos, así que la tubería no exige preguntar. ¿Un hold impide también bloquear (por ejemplo, porque el juzgado debe poder leer sin permiso especial), o solo suprimir? (Recomendación: solo suprimir; 06 ENT-LegalHold habla de congelar la supresión.)
24. **El borrado de un blob no se revierte.** Si un handler de `Blob` borra y luego otro handler incumple el contrato o la transacción falla, el blob queda borrado sin su `PurgeLogEntry`. ¿El handler de `Blob` marca en SQL dentro de la transacción y borra un job después de confirmar (o con *soft delete* del contenedor)? (Recomendación: sí. Lo decide BLK-F1-023 con su handler de `Selfie`.)
25. **Una categoría sin handlers.** Hoy la operación vacía se registra como hecha. ¿Debe fallar mientras el inventario (33c-2b) diga que la categoría tiene almacenes con datos sin handler? (Recomendación: sí. Una corrida no debe decir "0 borrados" de lo que nadie revisó. Sigue abierta: 33c-2b expone `PersonalDataInventory.WithoutHandler` sin conectarlo a la tubería, §13.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| D28, 06 ENT-LegalHold (todo handler pregunta `IsHeld()` y omite; falla cerrado) | `LegalHoldFilter`, `PersonalDataOperations.Check`, `PersonalDataPipeline` | `LegalHoldFilterTests.D28_the_filter_asks_for_the_tenant_and_category_of_the_operation_and_counts_the_questions_and_the_holds`, `D28_a_question_that_cannot_be_answered_holds_the_datum_and_a_cancellation_is_not_an_answer`; `PersonalDataOperationsTests.D28_each_operation_orders_only_its_actions_and_whatever_erases_or_blocks_may_keep_what_a_hold_covers`, `D28_a_handler_that_erases_without_asking_ignores_a_hold_or_invents_one_is_refused`; `PersonalDataPipelineTests.D28_a_run_counts_first_then_deletes_only_what_no_hold_covers_logs_it_with_the_digest_of_its_ids_and_never_runs_twice`, `D28_a_handler_that_erases_without_asking_IsHeld_is_refused_and_nothing_of_the_operation_is_kept` |
| PRV-025, PRV-026 (bitácora de purga con `HeldSkipped` y resultado verificable) | `PersonalDataItems`, `PersonalDataOperations.Output`, la bitácora de `PersonalDataPipeline` | `PersonalDataOperationsTests.PRV_025_the_ids_of_an_outcome_are_hashed_distinct_in_ordinal_order_as_a_JCS_array_of_strings`, `PRV_025_the_output_names_no_one_ignores_the_order_of_the_handlers_and_its_totals_separate_what_was_kept`; `PersonalDataPipelineTests.D28_a_run_counts_first_…` |
| D56, §2 punto 3 (una tubería: `dry-run`, candado por tenant compartido, idempotencia; el mismo código para plazo y resolución) | `PersonalDataPipeline`, `RetentionLocks` | Las tres de `PersonalDataPipelineTests` |
| PRV-020, 08 §4.10 (solo se ejecuta la resolución autorizada, una vez por medida y categoría) | `ExecuteArcoMeasureCommand` | `PersonalDataPipelineTests.D56_an_ARCO_measure_executes_only_the_authorized_resolution_through_the_same_handlers_once_and_records_its_simulations` |
| SEC-002 (el tenant del ámbito) | La guarda del handler; la RLS de `compl` y `org` | `PersonalDataPipelineTests.D28_a_handler_that_erases_without_asking_IsHeld_…` (operación de otro tenant) |
| Invariante 9, PRV-002 (sin datos personales en logs, métricas ni auditoría) | `[LoggerMessage]` 3302, `legal_hold.failed_closed`, alcance de la auditoría | `PersonalDataPipelineTests.D28_a_run_counts_first_…` (alcance sin personas); reglas R8 y R9 de `Jornada.ArchitectureTests` |

No registra requisitos en los gates: D28 y PRV-025 se acreditan cuando la API (33d) y los handlers (33g) los cubran de punta a punta, y TST-073 y TST-098 en 33g-2 y 33l.

### Cambios a docs propuestos (PR de documentación aparte)

- **06 ENT-PurgeLogEntry:** la forma canónica v1 de los ids de `ItemsSha256`.
- **06 ENT-RetentionRun:** la forma de `SummaryJson` (categoría, medida, totales, `outputSha256` y conteos por almacén y acción) y la regla de reapertura (`PREGUNTA ABIERTA` 22).
- **06 ENT-ArcoCommandRun (§6) y 05 §9.2:** la salida canónica v1 y su `OutputSha256`; que la tubería es la única entrada y despacha `RetentionJob` y `jornada-admin`.
- **06 ENT-LegalHold:** el filtro también falla cerrado cuando la consulta falla (`EvaluationFailed`); el candado por tenant compartido con la colocación y el levantamiento; el bloqueo y el acceso frente a un hold (`PREGUNTA ABIERTA` 23).
- **07, catálogo de errores:** `RetentionBusy`, `RetentionRunNotFound`, `RetentionRunClosed`, `RetentionRunSummaryUnreadable`, `ArcoRequestNotFound`, `ArcoRequestNotAnswered`, `ArcoSubjectUnknown`, `ArcoResolutionMismatch` y `ArcoMeasureNotResolved`, cuando 33d y 33h los expongan.

### Verificación local

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 408, con las 6 nuevas.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 225.
- `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build`: 42.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 307 (el contenedor de la API con el handler nuevo).
- `tests/Jornada.IntegrationTests` con SQL Server en Testcontainers:
  - `PersonalDataPipelineTests` (3) y `LegalHoldQueriesTests` (3): 6.
  - `TenantDataKeyStoreTests`, `RoleAssignmentTests`, `AuditTrailTests`, `MigrationsModelTests`, `ArcoSchemaTests` y `RetentionSchemaTests`: 47.
- `dotnet ef migrations has-pending-model-changes` del contexto de Compliance: sin cambios.
- `dotnet format whitespace --verify-no-changes` sobre los archivos tocados.
- `python3 tools/check_expand_contract.py --base origin/main --head HEAD`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_banned_packages.py` y `python3 .github/scripts/check-pins.py`.

## 13. Inventario por almacén, eventos del legal hold y gate (parte 33c-2b)

La segunda mitad de 33c-2 (plan, punto 5): los eventos del legal hold como contratos, el inventario de categorías por almacén de §2 como datos de Compliance y el gate de D56 que lo contrasta con los hosts y la base. Trae además los dos MINOR de la revisión de #404 (abajo). No toca la tubería: la operación vacía sigue registrándose como hecha (`PREGUNTA ABIERTA` 25, abierta).

| Qué | Dónde | Cómo |
|---|---|---|
| Eventos del legal hold | `Compliance.Contracts/IntegrationEvents/LegalHoldPlacedV1.cs`, `LegalHoldReleasedV1.cs` | `LegalHoldPlacedV1` y `LegalHoldReleasedV1` (`LegalHoldId`, `ScopeType`, `ScopeId`: los campos de 07 §5.2) y `LegalHoldScopeCode` (`Employee` = 0, `WorkSite` = 1, `Employer` = 2, `Tenant` = 3). Solo contratos: nada los publica; los emite 33d al colocar y levantar un hold. |
| Puerto de la parte de retención | `tests/Jornada.ArchitectureTests/Rules/ContractWhitelist.cs` | Los módulos que ya consumen `Compliance.Contracts.Retention` (Organization, Scheduling, TimeTracking, Requests y Reporting) consumen también los dos eventos, por su nombre completo; los demás eventos de Compliance siguen fuera de su puerto. Notifications no cambia (ya consume todos los eventos). |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | `PersonalDataInventory` (interno): `Entries`, cada pareja categoría–almacén con su estado (`Handled`; `HandlerPending`, el almacén existe y falta su handler; `StorePending`, el almacén aún no existe) y, si está pendiente, quién la cierra (un bloque de 10 o una parte de este bloque); `Operational`, los almacenes operativos de 06 §8; `WithoutTitularData`, las tablas revisadas que no guardan datos de un titular, cada una con su razón; `WithoutHandler(categoría)`, expuesta y sin conectar. Hoy ninguna pareja es `Handled`. |
| Gate de D56 | `tests/Jornada.Api.Tests/PersonalDataInventoryGate.cs`, `PersonalDataInventoryGateTests.cs`, `HostAssemblies.cs` | Compara el inventario con toda clase de los ensamblados de los hosts que implementa el contrato, con lo que registran el Worker y los módulos de la API, con los handlers que resuelve el Worker (donde corre la tubería) y la pareja que declara cada uno, con `db/security/table-classes.json` y con las instantáneas de los modelos (abajo). |
| Regla R10 | `tests/Jornada.ArchitectureTests/Rules/ArchitectureRules.PersonalDataHandlers.cs`, `FixtureTests.PersonalDataHandlers.cs`; la documentación de `IPersonalDataHandler` | Un handler lee y escribe solo por la conexión y la transacción de la unidad de trabajo de su ámbito (MINOR 2 de #404, abajo). |
| Pruebas | `tests/Jornada.Modules.Compliance.Tests/Retention/PersonalDataInventoryTests.cs` (4), `LegalHoldEventsTests.cs` (2); `tests/Jornada.Api.Tests/PersonalDataInventoryGateTests.cs` (2); `tests/Jornada.ArchitectureTests` (5); `tests/Jornada.IntegrationTests/PersonalDataPipelineTests.cs` (una nueva y una reescrita) | Abajo, en la trazabilidad. |

### Qué revisa el gate

- **Forma del inventario:** cada pareja categoría–almacén una sola vez (`org.Employee` está en `TimeRecord` y en `Account`, como dice §2); un almacén es personal, operativo o revisado sin datos de un titular, nunca dos de esos.
- **Almacenes contra la base:** una pareja `StorePending` cuya tabla ya existe se reporta (el bloque que la crea debe pasarla a `HandlerPending` o escribir su handler); una pareja que no está pendiente y cuya tabla no existe, también; igual una tabla operativa o revisada que ya no existe. **En sentido inverso, toda tabla que existe debe estar clasificada**: la de un bloque nuevo que no la clasifique rompe el gate antes de fusionarse. Las tablas salen de `table-classes.json` y, para los esquemas que este no clasifica (`plat`, `identity`, `outbox`, `hangfire`, su `$comment`), de las instantáneas `*ModelSnapshot.cs`. Hoy son 107 (84 y 23), todas clasificadas. Los contenedores de Blob no se comparan: ningún archivo del repositorio los lista.
- **Handlers:** una clase que implementa solo `IRetentionHandler`, o un registro con ese tipo de servicio (§2, punto 4 (a)); un `IPersonalDataHandler` que el Worker no resuelve (la tubería nunca lo llamaría); dos handlers con la misma pareja; un handler que reclama un almacén operativo o revisado, una pareja fuera del inventario o una pareja que el inventario no marca `Handled`; y una pareja `Handled` sin handler.
- **Que falla:** la segunda prueba arma un inventario, unas tablas y unos registros con cada forma de romperlo (ocho handlers falsos) y comprueba las 17 violaciones una por una, y que el handler que coincide con su pareja pasa.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Los eventos llevan exactamente los campos de 07 §5.2.** Las categorías y el periodo del hold quedan fuera, como en 07: quien consume pregunta `IsHeld()`, que aplica todo el alcance y falla cerrado. El sobre (`messageId`, `tenantId`, `occurredAt`) es del outbox, como en todo evento. Sin datos personales: `ScopeId` es un id (un `EmployeeId` en el alcance de una persona), como `employeeId` en los demás eventos de 07.
- `SUPUESTO:` **`scopeType` viaja como número** (`LegalHoldScopeCode`, 0 a 3), como toda enumeración de los eventos (`JsonSerializerDefaults.Web`). Los nombres son los de `ScopeType` de 06; un alcance nuevo toma un número nuevo y ninguno se renumera. Una prueba fija el JSON y los nombres contra el dominio.
- `SUPUESTO:` **Sin `AddIntegrationEventWithoutConsumer`.** Esa declaración es para un evento que algo publica sin consumidor todavía; nada publica estos. 33d los publica en la transacción del hold, bajo el candado del tenant (§12), y declara entonces sus consumidores o su falta.
- `SUPUESTO:` **El puerto de retención incluye los dos eventos por su nombre.** 05 §3.4 los cuenta en la parte de retención "consumible por todos", y 07 §5.2 los pone en `IntegrationEvents`; la lista blanca nombra los dos tipos, no el espacio de nombres, para no abrir los demás eventos de Compliance. Una prueba exige que todo módulo que consume la parte de retención consuma también los eventos.
- `SUPUESTO:` **El inventario es código interno de Compliance**, no una tabla: lo leen el gate y, cuando el dueño responda la pregunta 25, la tubería. `InternalsVisibleTo` a `Jornada.Api.Tests`, que es donde vive el gate porque necesita la composición de los hosts (la de `WorkerIntegrationEventsTests`, ahora en `HostAssemblies`).
- `SUPUESTO:` **Lo pendiente nombra quién lo cierra**, un bloque de 10 (`BLK-F1-023`) o una parte de este (`33i-1`), validado, nunca texto libre:
  - `Location` y `Network` de TimeTracking (`time.PunchLocation`, `PunchNetwork`, `RejectedSubmission`) los cierra 33g-1 (plan, punto 10).
  - `Notifications` (`notif.Notification`, `NotificationDelivery`) y `notif.DeviceToken`, BLK-F1-021.
  - Los demás almacenes que existen, 33i-1, que escribe el acceso de cada handler (§2, punto 2; `PREGUNTA ABIERTA` 27). Sus rebanadas, de 33i-1b a 33i-1f, están en §16.
  - Los almacenes futuros, el bloque que §2 nombra: BLK-F1-023 (`time.PunchEvidence` y el contenedor `selfies`), BLK-F1-028 (resumen semanal y objeciones), BLK-F2-002 (`org.KioskCredential`), BLK-F2-004, F2-005, F2-008 y F2-010 (solicitudes, incidencias, vacaciones, ausencias, incapacidades y el contenedor `attachments`).
- `SUPUESTO:` **`StorePending` lista solo lo que §2 nombra como pendiente.** Las demás tablas futuras de 06 que nombran a una persona (por ejemplo `org.ImportJob` y `org.ImportJobRow`, esta operativa según 06 §8, y `EmployeeDevice` de BLK-F1-011) no se listan: el gate obliga al bloque que crea cada una a clasificarla aquí antes de fusionarse. Los dispositivos siguen sin valor en `DataCategory` (`PREGUNTA ABIERTA` 13).
- `SUPUESTO:` **Clasificaciones nuevas**, que §2 no nombraba: `sched.ShiftOverride` y `org.PolicyValue` (un valor puede fijarse para un trabajador) son `TimeRecord`, como las demás asignaciones; la solicitud ARCO con sus eventos, su resolución y sus ejecuciones es `Requests` (06 ENT-ArcoRequest: "R-LAB del titular"); el legal hold y la bitácora de purga son `Audit` (`PREGUNTA ABIERTA` 26).
- `SUPUESTO:` **Las tablas revisadas sin datos de un titular** llevan su razón: configuración (las columnas de atribución pertenecen a `Audit`, §2), el empleador (persona física o su representante: finalidades propias de Jornada, §5), integridad (raíces, anclajes y cabezas de la cadena de auditoría, sin persona), contabilidad de la retención (`compl.LegalHoldCategory`, `RetentionRun`) y catálogos.
- `SUPUESTO:` **Un handler escribe solo por la unidad de trabajo** (D28; MINOR 2 de #404, abajo). Lo dice la documentación de `IPersonalDataHandler` y lo vigila la regla R10.
- **`WithoutHandler` está expuesta y sin conectar.** Devuelve los almacenes que existen y siguen `HandlerPending` en una categoría, que es lo que la recomendación de la pregunta 25 usaría para fallar. La tubería no la llama: la pregunta 25 sigue abierta con su recomendación sin cambios.
- **Sin endpoints, jobs ni handlers reales**, sin paquetes nuevos, sin migraciones y sin registros en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`. La API del legal hold y la emisión de los eventos son de 33d; los handlers, de 33g en adelante.

### Los dos MINOR de la revisión de 33c-2a (PR #404)

- **Idempotencia antes del estado de la solicitud** (hilo 4909755950). El código ya preguntaba por una ejecución real registrada antes de `ArcoRequestNotAnswered` y `ArcoSubjectUnknown`; §12 lo decía al revés. §12 queda con el orden real (pasos 4 y 5), y `PersonalDataPipelineTests` suma una prueba: después de `mark-effected` (la solicitud pasa a `Effected` con su evento append-only), repetir la medida responde `AlreadyDone` con el mismo digest, sin llamar al handler ni escribir nada, y una simulación falla con `ArcoRequestNotAnswered`.
- **D28 con SQL de verdad** (hilo 4909758255; queda abierto para el dueño porque toca D28). La prueba del handler que borra sin preguntar usaba un almacén en memoria. Ahora borra de verdad, por la conexión y la transacción de la unidad de trabajo de su ámbito: `DELETE` sobre seis filas de `sample.SampleRecord` (tres de una persona, dos de otra bajo un hold de `Location` y una de un trabajador que nadie ubica). La tubería lo rechaza (`ErasedWithoutAskingTheFilter`) y las seis filas siguen ahí. El contrato lo dice en la documentación de `IPersonalDataHandler`: toda operación, `ExpireAsync` incluida, lee y escribe solo por esa conexión y esa transacción (`UnitOfWorkConnection`), nunca por una conexión propia, un contexto de una fábrica u otro ámbito, porque lo escrito así sobreviviría a la reversión. La regla R10 lo detecta en el código (abajo y en el README de `Jornada.ArchitectureTests`), y sus pruebas sobre tipos de muestra prueban que reporta cada forma.

La regla R10 reporta, en toda clase que implementa `IRetentionHandler` y lo anidado en ella (lambdas, funciones locales, máquinas de estado de los métodos async):

- construir una conexión de `System.Data*` o `Microsoft.Data*`, o un `DbContext`;
- depender de una fábrica de contextos, de `IServiceScopeFactory`, de `IServiceProvider`, de `ActivatorUtilities`, de `DbDataSource` o `DbProviderFactory`, de `TransactionScope` o de `CommittableTransaction`;
- empezar, adoptar, confirmar o revertir una transacción, o marcar un punto de guardado (`Save`). `SaveChanges` del contexto de su módulo, que va en la transacción de la unidad de trabajo, no se reporta.

No ve un ayudante de otra clase, `dynamic` ni reflexión.

### `PREGUNTA ABIERTA` (continúan las de §12)

La 25 (una categoría sin handlers) sigue abierta con su recomendación sin cambios: esta parte deja `PersonalDataInventory.WithoutHandler` listo y no la conecta.

26. **Categoría y plazo de los registros ARCO, del legal hold y de la bitácora de purga.** 06 §8 no los pone en ninguna categoría. ENT-ArcoRequest dice "R-LAB del titular"; `PurgeLogEntry` dice "sin datos personales" pero lleva `SubjectRef` (un `EmployeeId` seudónimo), y `LegalHold` lleva el `ScopeId` de una persona y quién lo colocó. ¿Son `Requests` y `Audit`, como supone esta parte? (Recomendación: sí. La solicitud ARCO va con las solicitudes del titular, y su supresión solo disocia lo libre. El hold y la bitácora van con la auditoría, que se conserva 5 años porque sostiene qué se hizo y por qué.)
27. **Quién escribe los handlers de los almacenes que existen.** El inventario pone en 33i-1 los que ningún otro bloque o parte nombra: Organization, Scheduling, Attendance, Reporting, Identity, la cadena de Integrity, el resto de TimeTracking y los registros de Compliance. ¿Los escribe 33i-1 con el acceso, o cada uno en la parte que primero lo necesite (la supresión de 33h-1 o la retención de BLK-F2-001)? (Recomendación: 33i-1, completos. El acceso de D56 cubre todos los almacenes que existen, y un handler a medias no puede declarar lo que no aplica. Cambiar quién la cierra es cambiar una línea del inventario.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| D56, §2 punto 5 (inventario por almacén con lo pendiente y su bloque; los almacenes operativos marcados) | `PersonalDataInventory` | `PersonalDataInventoryTests.D56_every_category_has_its_stores_each_pair_once_and_nothing_is_handled_before_a_module_registers_a_handler`, `D56_a_store_is_personal_operational_or_reviewed_without_data_of_a_titular_never_two_of_those`, `D56_a_pending_pair_names_its_block_or_its_part_and_a_handled_one_names_none`, `D56_the_stores_without_handler_of_a_category_are_the_existing_ones_still_pending_never_the_future_ones` |
| D56, §2 puntos 4 (a) y 5 (gate: inventario contra handlers y base, en los dos sentidos) | `PersonalDataInventoryGate` | `PersonalDataInventoryGateTests.D56_every_table_and_every_handler_of_the_hosts_matches_the_inventory_of_compliance`, `D56_the_gate_fails_on_each_kind_of_break_of_the_inventory_and_passes_a_handler_that_matches_it` |
| D28, 07 §5.2, 05 §3.4 (eventos del legal hold, consumibles por todos) | `LegalHoldPlacedV1`, `LegalHoldReleasedV1`, `LegalHoldScopeCode`; `ContractWhitelist` | `LegalHoldEventsTests.D28_the_events_of_the_legal_hold_carry_exactly_the_fields_of_07_and_nothing_of_a_person`, `D28_the_scope_of_the_events_has_the_kinds_of_the_hold_with_fixed_numbers`; `RealSolutionTests.R6_every_module_that_reaches_the_retention_part_of_compliance_reaches_the_events_of_the_legal_hold_too` |
| Invariante 9, PRV-002 (eventos sin datos personales) | Los dos eventos | `RealSolutionTests.R7_integration_events_carry_only_ids_and_enumerations`; `LegalHoldEventsTests.D28_the_events_…` |
| D28 (un handler escribe solo por la unidad de trabajo; lo rechazado se revierte; MINOR 2 de #404) | Documentación de `IPersonalDataHandler`; regla R10 | `RealSolutionTests.R10_handlers_of_personal_data_use_only_the_connection_and_the_transaction_of_their_scope`; `FixtureTests.R10_reports_a_handler_that_builds_a_connection_or_a_context_of_its_own_even_inside_its_async_methods_and_lambdas`, `R10_reports_a_handler_that_takes_another_scope_a_factory_of_contexts_the_container_or_a_transaction_of_its_own`, `R10_accepts_a_handler_that_uses_the_connection_and_the_context_it_is_handed_and_ignores_what_is_not_a_handler`; `PersonalDataPipelineTests.D28_a_handler_that_erases_without_asking_IsHeld_is_refused_and_nothing_of_the_operation_is_kept` |
| PRV-020, D56 (idempotencia de una medida ARCO antes del estado; MINOR 1 de #404) | `PersonalDataPipeline` (sin cambios) | `PersonalDataPipelineTests.D56_an_executed_measure_answers_AlreadyDone_with_its_digest_even_after_its_request_is_no_longer_answered` |

No registra requisitos en los gates: D28 y PRV-025 se acreditan cuando la API (33d) y los handlers (33g) los cubran de punta a punta, y TST-073 y TST-098 en 33g-2 y 33l.

### Cambios a docs propuestos (PR de documentación aparte)

- **07 §5.2:** el tipo de `scopeType` en el cable (número de 0 a 3, con los nombres de 06 ENT-LegalHold), que los eventos no llevan categorías ni periodo, y que se publican en la transacción del hold bajo el candado del tenant.
- **05 §3.4:** que la parte de retención "consumible por todos" son `Compliance.Contracts.Retention` y los dos eventos en `Compliance.Contracts.IntegrationEvents`.
- **06 §8:** el inventario por almacén con las clasificaciones nuevas (`sched.ShiftOverride`, `org.PolicyValue`, la familia ARCO, `LegalHold` y `PurgeLogEntry`; `PREGUNTA ABIERTA` 26), y en ENT-PurgeLogEntry que `SubjectRef` es un dato seudónimo.
- **05 §9.2 y 11:** el gate de D56 (en los dos sentidos) y que un handler escribe solo por la conexión y la transacción de la unidad de trabajo.

### Verificación local

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 414, con las 6 nuevas.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 230, con las 5 nuevas.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 309, con las 2 del gate.
- `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build`: 42.
- `tests/Jornada.IntegrationTests` con SQL Server en Testcontainers:
  - `PersonalDataPipelineTests` (4) y `LegalHoldQueriesTests` (3): 7.
  - `ArcoSchemaTests`, `RetentionSchemaTests`, `MigrationsModelTests` y `AuditTrailTests`: 37.
- `dotnet ef migrations has-pending-model-changes` del contexto de Compliance: sin cambios.
- `dotnet format whitespace --verify-no-changes` sobre los archivos tocados.
- `dotnet restore Jornada.slnx --locked-mode`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_banned_packages.py --require-assets`, `python3 .github/scripts/check-pins.py`, `python3 tools/check_conventional_commits.py` y las pruebas de `tools/tests`.

## 14. API del legal hold (parte 33d)

El punto 6 del plan: colocar, listar y liberar un legal hold por API-Privacy-Admin, con el permiso nuevo `LegalHold.Manage`, la bitácora, los eventos de §13 por el outbox y la suite de aislamiento. Trae además los cuatro MINOR de la revisión de #407 (abajo). La revisión del hold no tiene endpoint: sigue como propuesta a 07 (§6).

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoints | `Compliance/Retention/LegalHoldEndpoints.cs` | `GET /legal-holds` (`LegalHolds_List`, `Retention.View`), `POST /legal-holds` (`LegalHolds_Create`, `LegalHold.Manage`, reautenticación, `Idempotency-Key`, 201 con `ETag`) y `POST /legal-holds/{legalHoldId}/release` (`LegalHolds_Release`, `Retention.Manage`, reautenticación, `Idempotency-Key` e `If-Match`). Etiqueta `API-Privacy-Admin`, `x-rf` RF-AUT-008. |
| Validación | `LegalHoldRules.cs`, `PlaceLegalHold.cs`, `ReleaseLegalHold.cs`, `ListLegalHolds.cs` | El cuerpo se lee al dominio y `LegalHolds.Check` (33a-1) dice qué falla; cada problema cae en su campo (400 `ValidationFailed`). Antes se reportan, una vez cada uno, el alcance, la categoría o el día que no vienen escritos exactamente. La liberación pasa por `LegalHolds.DecideRelease`. |
| Escritura | `PlaceLegalHoldHandler`, `ReleaseLegalHoldHandler` | En la transacción del comando y bajo el candado de los holds del tenant (`RetentionLocks`, el de la tubería de §12): el hold y sus categorías juntos; al liberar, solo las seis columnas mutables (`Status`, `ReleasedByUserId`, `ReleasedAtUtc`, `ReleaseReason`, `UpdatedAtUtc`, `UpdatedByUserId`). Después, `LegalHoldPlacedV1` o `LegalHoldReleasedV1` por el outbox y, al final, la `AuditEntry` (`LegalHoldPlaced`, `LegalHoldReleased`). |
| Permiso | `Permissions.LegalHoldManage`, `PermissionMatrix` (versión 9 → 10) | `LegalHold.Manage`: `TenantAdmin` en todo el tenant y `HrGeneralist` solo con concesión explícita. |
| Contrato | `openapi/v1.json`, `packages/api-client/src/generated` | Regenerados; sin UI web. |
| Pruebas | `tests/Jornada.Modules.Compliance.Tests/Retention/LegalHoldApiTests.cs` (24 casos); `tests/Jornada.IntegrationTests/LegalHoldEndpointsTests.cs` (5); TST-050 (`OperationFixtures`, la lista fija de `SEC_003_…`); `PermissionMatrixTests` y `PermissionMatrixTranscriptionTests` | Abajo, en la trazabilidad. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Solo las tres operaciones de 07.** No hay `GET /legal-holds/{id}`: cada elemento de la lista trae su `etag`, que es lo que pide la liberación. El `Location` del 201 apunta a la lista filtrada por el sujeto (`?scopeType=&scopeId=`). Tampoco hay `POST /legal-holds/{id}/review` (§5, pregunta 3; §6).
- `SUPUESTO:` **Quién coloca.** 06 ENT-LegalHold da el alta a `TenantAdmin` y a RH "con permiso `LegalHold.Manage`". La matriz da a RH ese permiso con la condición `ExplicitGrant`, que `IScopeResolver` no cuenta: hasta que existan las concesiones, RH no alcanza ningún sujeto y recibe 404, como el auditor sin concesión en la exportación para la autoridad. Falla cerrado y no dice qué existe. Colocar exige alcanzar todo el tenant.
- `SUPUESTO:` **El auditor queda fuera de `LegalHold.Manage`** (se desvía del `SUPUESTO` 9 del bloque). PRV-025 lo nombra "con permiso", pero 05 §8.5 y SEC-028 dicen que el auditor solo lee, y las pruebas de la matriz lo exigen para toda celda, condicionada o no. `PREGUNTA ABIERTA` 28.
- `SUPUESTO:` **Liberar es de `Retention.Manage`** (solo `TenantAdmin`, como dice 07: "ADM — reauth"). Leer es de `Retention.View` (RH y auditor en su alcance, administrador en todo el tenant), que es la fila de 07 §2.3 "API-Admin-Policies (retención) · API-Privacy-Admin (legal hold)".
- `SUPUESTO:` **Qué ve un alcance más estrecho que el tenant.** Ve los holds de los trabajadores que alcanza hoy y los de los centros y razones sociales a los que está asignado. No ve los holds de todo el tenant ni los de una unidad a la que no está asignado, aunque cubran a gente que alcanza: el hold nombra un expediente y un motivo que no son de su unidad. Con `scopeId`, un sujeto que no existe en el tenant o que no alcanza da 404 (la misma respuesta para los dos, 07 §1.3). Una concesión con condición no alcanza nada. `PREGUNTA ABIERTA` 29.
- `SUPUESTO:` **La reautenticación va en las escrituras.** La fila de 07 dice "GET · POST `/legal-holds` … reauth"; la lista se sirve sin reautenticación, como `RoleAssignments_List` en la fila de roles, y la piden la colocación y la liberación. Se propone aclararlo en 07 (abajo).
- `SUPUESTO:` **El sujeto debe ser del tenant.** Organization responde por un trabajador, un centro o una razón social; un hold de `Tenant` puede omitir `scopeId` y entonces nombra el tenant de quien llama, y si lo da, debe ser ese. Cualquier otro sujeto, de otro tenant incluido, da 404 sin escribir nada.
- `SUPUESTO:` **El texto libre se guarda sin los espacios de sus extremos**, y las longitudes de 06 (120 y 400) se miden así. En la bitácora, `caseReference`, `reason` y `releaseReason` van solo como su huella (`AuditChange.Personal`, `SUPUESTO` 8); el alcance, las categorías, el periodo y el estado van en claro.
- `SUPUESTO:` **Un hold liberado responde 409 antes de comparar el `If-Match`.** El orden es: candado, lectura (404), `DecideRelease` (409 `InvalidStateTransition` si ya se liberó o si el reloj quedara antes de la colocación) y, al final, la versión (412 `ConcurrencyConflict`). Quien liberó con una versión vieja se entera de que el hold ya no está activo, no de que cambió. Sin `If-Match`, el middleware responde 428 antes del handler.
- `SUPUESTO:` **Los instantes se redondean al milisegundo** antes de escribir, como los guarda `datetime2(3)`. Así lo que se responde es lo que queda, y una liberación inmediata nunca queda antes de su colocación (`CK_LegalHold_Release`).
- `SUPUESTO:` **Candado ocupado: 409 `RetentionBusy`**, el mismo de la tubería, sin escribir nada. El candado espera hasta 10 s; colocar y liberar lo toman antes de leer.
- `SUPUESTO:` **Los eventos se publican sin consumidor** (`AddIntegrationEventWithoutConsumer`): sus consumidores son las bibliotecas `IRetentionHandler` (07 §5.2), que llegan desde 33g. Llevan solo ids y el código del alcance (§13).
- **Sin migraciones**, sin paquetes nuevos y sin registros en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`.

### Los cuatro MINOR de la revisión de 33c-2b (PR #407)

- **Las tablas de Hangfire en el gate de D56** (hilo 4910644178). El gate no veía `hangfire`: ese esquema no tiene modelo de EF ni está en `table-classes.json`. Ahora el inventario lista sus 11 tablas como operativas (06 §8, ADR-012). Su `SUPUESTO` es que los argumentos de un job llevan ids, nunca datos de un titular. El gate las lee del script de instalación de `Hangfire.SqlServer`, el recurso incrustado que ejecuta el servidor, aplicando sus `CREATE TABLE` y `DROP TABLE` en orden. La lista de esquemas exentos sale de `RlsCoverageReader.ExemptSchemas` del migrador (`InternalsVisibleTo` a `Jornada.Api.Tests`). `SUPUESTO:` cada esquema exento nombra de dónde salen sus tablas:
  - `plat`, `identity` y `outbox`: las instantáneas de los modelos;
  - `hangfire`: el script;
  - `Security` y `retention`: ninguna, y el gate comprueba que ningún modelo ni script de `db/` cree una tabla ahí.

  Un esquema exento nuevo sin fuente rompe el gate. Controles: `hangfire.Job` está y `hangfire.Value` (que el script borra) no. Hoy son 118 tablas: 84 de `table-classes.json`, 23 de las instantáneas y 11 de Hangfire.
- **La prueba que hace fallar el gate** (hilo 4910644850). El caso de un almacén operativo que no es tabla ya no lo comparte con otro: `att.RecalcQueue` sale de las tablas. Además se repite una entrada revisada. La prueba comprueba los dos mensajes exactos ("The operational store Sql:att.RecalcQueue is not a table…" y "… is reviewed as holding no personal data of a titular more than once."), y las violaciones pasan de 17 a 19.
- **`LegalHoldScopeCode` en el puerto de retención** (hilo 4910661210). Quien guarda el `ScopeType` de `LegalHoldPlacedV1` en una variable o lo pasa a un método nombra la enumeración. La lista blanca y la prueba `R6_every_module_that_reaches_the_retention_part…` la incluyen, y fijan que es el tipo de `ScopeType`. El fixture `HoldConsumer` (en `FxR6CycleA`) la usa como parámetro, como variable y en un arreglo. Sin la enumeración en el puerto se reporta; con ella, pasa.
- **Un puerto que nombra un tipo** (hilo 4910662192). `FxR6CycleB.Contracts.Holds` tiene:
  - el registro del puerto, `FxR6HoldPlacedV1`;
  - un hermano en el mismo espacio de nombres, `FxR6HoldMovedV1`;
  - `FxR6HoldPlacedV10`, cuyo nombre solo empieza igual.

  Con `.Port("FxR6CycleA", "FxR6CycleB", "Holds.FxR6HoldPlacedV1")`, R6 acepta el registro y reporta los otros dos.

### `PREGUNTA ABIERTA` (continúan las de §13)

28. **El auditor y `LegalHold.Manage`.** PRV-025 (y el `SUPUESTO` 9 del bloque) dejan al auditor colocar un hold con permiso; 05 §8.5 y SEC-028 dicen que el auditor solo lee. ¿Puede el auditor, con una concesión explícita, colocar o revisar un hold? (Así, no: la matriz lo deja fuera. Recomendación: que no, y que PRV-025 diga "RH o `TenantAdmin`". Darle una escritura pide un ADR o una `D##` que acote SEC-028.)
29. **Qué holds ve un alcance más estrecho que el tenant.** ¿RH o el auditor asignados a un centro ven también los holds de todo el tenant o de otra unidad que cubren a gente que alcanzan? (Así, no: solo los de sus trabajadores y los de sus unidades exactas. Recomendación: mantenerlo. El hold nombra un expediente y un motivo de otra unidad, y lo que congela para su gente lo dice `IsHeld()`, no la lista.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| RF-AUT-008 (mínimo), D28, PRV-025, D56 (alta, consulta y levantamiento con categorías explícitas) | `LegalHoldEndpoints`, `PlaceLegalHoldHandler`, `ListLegalHoldsHandler`, `ReleaseLegalHoldHandler`, `LegalHoldRules` | `LegalHoldEndpointsTests.A_hold_is_placed_listed_and_released_once_with_its_events_and_an_audit_log_that_keeps_only_digests_of_its_free_text`; `LegalHoldApiTests` (24 casos: el cuerpo, la liberación, los filtros y el cursor, la vista y la versión) |
| 07 §1.3, SEC-003 (un sujeto de otro tenant o desconocido es 404; nada de otro tenant se lista ni se libera) | `LegalHoldSubjects`, filtros de EF y RLS | `LegalHoldEndpointsTests.A_hold_needs_a_known_subject_of_the_tenant_and_a_refused_one_writes_nothing`, `The_holds_of_another_tenant_are_neither_listed_nor_released`; `Tst050Tests.SEC_003_an_operation_with_ids_answers_404_to_the_ids_of_another_tenant` |
| SEC-028, SEC-029 (la matriz y los `x-roles`; RH con concesión explícita falla cerrado; el auditor solo lee) | `PermissionMatrix`, `Permissions.LegalHoldManage` | `PermissionMatrixTests.SEC_028_every_condition_of_a_cell_is_where_07_puts_it_and_nowhere_else`, `SEC_028_the_auditor_only_reads_and_never_changes_the_data_of_others`; `PermissionMatrixTranscriptionTests.Each_row_of_07_is_what_the_matrix_gives_each_column`; `Tst050Tests.SEC_029_each_role_is_refused_by_every_operation_outside_its_x_roles_and_let_through_by_the_rest`; `LegalHoldEndpointsTests.Only_the_administrator_places_and_releases_a_hold_and_each_reader_sees_the_holds_of_what_it_reaches` |
| SEC-045, invariante 9 (bitácora encadenada con solo la huella del texto libre; eventos con solo ids) | `PlaceLegalHoldHandler`, `ReleaseLegalHoldHandler` | `LegalHoldEndpointsTests.A_hold_is_placed_listed_and_released_once_…` (la cadena verifica con `AuditChainVerifier`) |
| 07 §1.4 y §1.6 (`Idempotency-Key`; `If-Match` con 428 y 412; 409 al liberar otra vez) | Metadatos de los endpoints | `LegalHoldEndpointsTests.A_hold_is_placed_listed_and_released_once_…`; `Tst050Tests.SEC_003_…` (la misma clave repite la respuesta) |
| D28, §2 punto 3 (alta y levantamiento bajo el candado de la tubería; ocupado, nada se escribe) | `RetentionLocks` | `LegalHoldEndpointsTests.Placing_and_releasing_a_hold_wait_for_the_lock_of_the_legal_holds_of_the_tenant_and_give_up_without_writing` |
| 06 §5.1 (`LegalHold` con contenido inmutable: la liberación solo cambia sus columnas) | `ReleaseLegalHoldHandler` | `LegalHoldEndpointsTests.A_hold_is_placed_listed_and_released_once_…` (la fila conserva lo colocado) |
| D56 y los MINOR de #407 (Hangfire en el gate; la prueba que falla; el puerto con la enumeración y con un tipo) | `PersonalDataInventory`, `PersonalDataInventoryGateTests`, `ContractWhitelist` | `PersonalDataInventoryGateTests.D56_every_table_and_every_handler_of_the_hosts_matches_the_inventory_of_compliance`, `D56_the_gate_fails_on_each_kind_of_break_of_the_inventory_and_passes_a_handler_that_matches_it`; `PersonalDataInventoryTests`; `RealSolutionTests.R6_every_module_that_reaches_the_retention_part_of_compliance_reaches_the_events_of_the_legal_hold_too`; `FixtureTests.R6_a_port_that_names_a_type_accepts_that_type_and_reports_a_sibling_and_a_type_whose_name_only_starts_the_same`, `R6_a_consumer_that_passes_the_enumeration_of_an_event_to_a_method_needs_the_enumeration_in_the_port` (renombrada en §15) |

No registra requisitos en los gates. RF-AUT-008 y PRV-025 se acreditan cuando los handlers (33g) cubran la supresión de punta a punta, y TST-073 en 33g-2.

### Cambios a docs propuestos (PR de documentación aparte)

- **07 API-Privacy-Admin:**
  - `categories` obligatorio (ya en §6);
  - la lista con `status`, `scopeType`, `scopeId` (que pide `scopeType`), `limit` y `cursor`, cada elemento con su `etag`, y el `Location` de la colocación;
  - `If-Match` en `/release`, con su 428 y su 412;
  - 409 `InvalidStateTransition` para un hold ya liberado, y 409 `RetentionBusy` mientras corre otra operación de retención del tenant;
  - que la reautenticación de la fila "GET · POST" es de la colocación;
  - `POST /legal-holds/{id}/review`, que sigue pendiente (§6).
- **07 §2.3:** el permiso `LegalHold.Manage` (`TenantAdmin`; RH con concesión explícita) y que liberar es de `Retention.Manage`.
- **06 ENT-AuditEntry:** `LegalHoldReleased` en la lista de `Action` (ya en §6, con `LegalHoldReviewed`).
- **07 §5.2:** que los eventos del legal hold se publican hoy sin consumidor, hasta que los `IRetentionHandler` de 33g los consuman.
- **08 PRV-025:** quién coloca un hold, según lo que responda la pregunta 28.
- **06 §8:** las tablas de Hangfire como almacenes operativos (ADR-012), con argumentos de jobs que llevan solo ids.

### Verificación local

Desde la raíz, con .NET 10.0.404, Node 22 con pnpm 10 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias; regenera `openapi/v1.json`.
- `pnpm --filter @jornada/api-client generate` y `pnpm -r typecheck`: sin errores.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 438, con las 24 nuevas.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 232, con las 2 nuevas.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 309, con la comparación del OpenAPI y las dos del gate.
- `dotnet test --project tests/Jornada.SharedKernel.Tests -c Release --no-build`: 421, con la fila nueva de la transcripción.
- `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build`: 42. `tests/Jornada.Application.Tests`: 97.
- `tests/Jornada.IntegrationTests` con SQL Server en Testcontainers, por clase (`--filter-class`):
  - `LegalHoldEndpointsTests`: 5.
  - `Tst050Tests`: 3.
  - `PersonalDataPipelineTests` (4) y `LegalHoldQueriesTests` (3): 7.
  - `RlsCoverageTests` y `MigrationsModelTests`: 23.
- `dotnet format whitespace --verify-no-changes` sobre los archivos tocados.
- `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py` y `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] API de legal hold (33d)"`.

## 15. Retención por litigio en la web (parte 33j-3)

El punto 18 del plan: la pestaña "Retención por litigio" de UX-099 sobre la API de §14, y su entrada desde UX-090. Trae además los tres MINOR de la revisión de #410 (abajo). No cambia la API, el OpenAPI ni el cliente generado, y no tiene migraciones.

| Qué | Dónde | Cómo |
|---|---|---|
| Rutas | `apps/web/src/app/App.tsx` | `/configuracion/privacidad` (`Retention.View`) abre su única pestaña; `/configuracion/privacidad/retencion-por-litigio` (`Retention.View`) y `/configuracion/privacidad/retencion-por-litigio/nuevo` (`LegalHold.Manage`). `RequirePermission` solo decide qué se muestra: quien decide es la API. |
| Entradas | `apps/web/src/app/settings.ts`, `apps/web/src/pages/assistant/AssistantPage.tsx` | Configuración → "Privacidad" (con `LegalHold.Manage`). En el asistente (UX-090, "incluye el control de retención por litigio"), una sección aparte con "Ir a retención por litigio" (con `Retention.View`), que no cuenta como paso para operar. |
| Pestañas | `apps/web/src/pages/privacy/PrivacyTabs.tsx` | "Privacidad" con sus pestañas por permiso; hoy solo "Retención por litigio". Es el lugar de "Solicitudes ARCO" (33j-2) y de "Retención" (BLK-F2-001). |
| Lista y detalle | `apps/web/src/pages/privacy/LegalHoldsPage.tsx` | `GET /legal-holds` con `status`, `scopeType`, `scopeId`, `limit` 200 y `cursor` ("Cargar más"), del más reciente al más antiguo. Los filtros van en la dirección (`?estado=activos\|levantados&alcance=trabajador\|centro\|razon-social\|organizacion&sujeto=<id>`). Columnas: alcance y su nombre; expediente y la primera línea del motivo; periodo de los datos; estado; creado (fecha, hora y quién). El detalle muestra todo lo que la lista responde de un hold, y ofrece "Levantar" y "Ver solo los congelamientos de este alcance". |
| Levantar | `LegalHoldsPage.tsx` (`Release`) | `POST /legal-holds/{id}/release` con el motivo (obligatorio, hasta 400 sin los espacios de sus extremos), `Idempotency-Key` (la misma para el mismo hold y el mismo motivo) e `If-Match` con el `etag` del elemento de la lista. |
| Nuevo congelamiento | `apps/web/src/pages/privacy/NewLegalHoldPage.tsx` | Alcance (un trabajador buscado por nombre, un centro, una razón social o toda la organización), categorías (las 10 de `DataCategory`, con su ayuda), periodo opcional, expediente (hasta 120) y motivo (hasta 400), revisados antes de enviar. `POST /legal-holds` con `Idempotency-Key`; al terminar, vuelve a la lista con un mensaje. |
| Errores | `apps/web/src/pages/privacy/legalHolds.ts` (`holdFailureOf`, `readsAgainAfter`, `fieldErrors`) | La tabla de abajo. |
| Textos | `packages/i18n/src/es-MX.ts` | `nav.privacy`, `page.settings.privacy`, `page.assistant.legalHolds`, `page.privacy` y `page.legalHolds`, con el vocabulario de 09 ("congelamiento", "Levantar"). |

Cómo se muestra cada respuesta de la API. Se colocó o se levantó solo si la API respondió 201 o 200. Lo demás dice qué pasó, y la lista se vuelve a leer cuando el hold pudo cambiar o la operación pudo aplicarse:

| Respuesta | Colocar | Levantar | Lee la lista otra vez |
|---|---|---|---|
| Sin respuesta (red) | "No sabemos si se colocó…"; reenviar usa la misma clave | "No sabemos si se levantó…"; ídem | Sí |
| 400 `ValidationFailed` | Cada problema en su campo | El motivo en su campo | No |
| 401 (reautenticación vencida) | Pide confirmar la identidad otra vez | Ídem | No |
| 403 | "No puedes colocar congelamientos" | "No puedes levantar congelamientos" | No |
| 404 | En el campo del alcance: no existe o no está en el alcance, y colocar pide alcanzar toda la organización | El hold ya no existe o no está en el alcance | Sí |
| 409 `RetentionBusy` | Otra operación de retención está en curso; intentar en unos momentos | Ídem | No |
| 409 `InvalidStateTransition` | — | Ya no está activo, o el reloj del servidor lo pondría antes de su colocación | Sí |
| 409 con `Retry-After` (la misma clave sigue en curso) | Sigue en curso | Ídem | No |
| 409 sin `Retry-After` (ya se aplicó y la respuesta se perdió) | Ya se había colocado, con el enlace a los holds de su alcance | Ya se había aplicado | Sí |
| 412 `ConcurrencyConflict` | — | Cambió desde que se leyó | Sí |
| 428 | No se pudo enviar la clave | No se pudo enviar la versión leída | Sí |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El lugar de "Solicitudes ARCO".** UX-099 tiene tres pestañas ("Solicitudes ARCO", "Retención" y "Retención por litigio"). Esta parte construye solo la tercera, bajo `/configuracion/privacidad/retencion-por-litigio`. `PrivacyTabs` las lista por permiso, y `/configuracion/privacidad` abre la única que hay. 33j-2 agrega "Solicitudes ARCO" primero, con su ruta y su permiso, y BLK-F2-001 agrega "Retención"; entonces `/configuracion/privacidad` abre la primera que la persona lee. Nada de ARCO aparece mientras no exista su API.
- `SUPUESTO:` **La entrada en Configuración pide `LegalHold.Manage`.** La ruta pide `Retention.View`, que el auditor también tiene, pero 09 §3.5 deja al auditor "sin Configuración". El administrador y RH ven "Privacidad" en Configuración; el auditor lee la pestaña solo por su dirección, sin acciones. `PREGUNTA ABIERTA` 32.
- `SUPUESTO:` **"Nuevo congelamiento" se ofrece a quien la sesión dice que tiene `LegalHold.Manage`, y la API decide.** La sesión lista ese permiso para RH sin su condición `ExplicitGrant`, que hoy no alcanza nada (§14). RH ve la acción y, si la intenta, recibe 404. El texto lo explica en el campo del alcance ("colocar un congelamiento pide alcanzar toda la organización: hoy lo hace el administrador"). "Levantar" pide `Retention.Manage`, que RH no tiene, y no se le ofrece. `PREGUNTA ABIERTA` 31.
- `SUPUESTO:` **El auditor no coloca** aunque UX-099 diga "Auditor con permiso de legal hold": la matriz lo deja fuera de `LegalHold.Manage` (§14, `PREGUNTA ABIERTA` 28). La web sigue a la API: el auditor lee la lista y el detalle y no ve acciones.
- `SUPUESTO:` **Lo que la lista muestra es lo que la API responde, y nada más.**
  - Los nombres de los sujetos salen de las listas de Organization que la persona ya lee (`useTargetNames`, como en horarios), y uno que no lee queda como "Nombre no disponible".
  - Quién colocó o levantó: `LegalHoldView` trae solo el id. El nombre sale de `GET /users` solo para quien lo lee (`Role.Manage`, el administrador). Para los demás, "Tú" o "Otra persona de la organización". `PREGUNTA ABIERTA` 33.
  - La consola y la telemetría no reciben nada de un hold.
- `SUPUESTO:` **El motivo va en la lista con el expediente**, en una sola línea, y completo en el detalle: UX-099 los pone juntos ("expediente; motivo"), y el motivo admite hasta 400 caracteres.
- `SUPUESTO:` **Sin "última revisión".** §5 (pregunta 3) supone que UX-099 la muestra desde la bitácora. La API no tiene `POST /legal-holds/{id}/review` ni la acción `LegalHoldReviewed` (§6, §14), así que no hay revisión que mostrar. La web no inventa un endpoint ni lee la bitácora para eso. Llega con la revisión (cambio propuesto a 07, abajo).
- `SUPUESTO:` **El alcance de UX-099 es el de D56.** 09 dice "trabajador, centro, razón social o periodo". En 06 y D56, el periodo no es un alcance: es opcional en cualquier hold. El cuarto alcance es "Toda la organización" (`Tenant`), y el periodo es su propia columna. Las categorías son obligatorias (D56), aunque 09 no las nombre. Se propone alinearlo en 09 (abajo).
- `SUPUESTO:` **"MFA reciente" es la reautenticación de la API** (07 §2.2): antes del formulario y antes de levantar se pide confirmar la identidad si la autenticación no es reciente. Si el servidor responde 401, se pide otra vez y nada se colocó ni se levantó.
- `SUPUESTO:` **Los sujetos incluyen lo inactivo.** La API acepta cualquier sujeto que exista en el tenant (§14), y un juicio suele ser de un extrabajador o de un centro cerrado. La búsqueda de trabajadores no filtra por estado y marca "con baja". Los centros y las razones sociales inactivos salen marcados "(inactivo)" o "(inactiva)".
- `SUPUESTO:` **Las fechas y horas son de la Ciudad de México**, como en la exportación para la autoridad: la sesión no trae zona, y la página lo dice. Los días del periodo son días civiles y se muestran tal cual.
- `SUPUESTO:` **El filtro por omisión es "Todos los estados"**: UX-099 pide "activos e históricos", y un hold levantado sigue en la lista.
- `SUPUESTO:` **Una operación cuya respuesta se perdió se reenvía con la misma clave** (`useIdempotencyKey`): la clave es la misma para el mismo borrador, o para el mismo hold y el mismo motivo. Así el reintento no coloca dos holds ni levanta dos veces, y "ya se había aplicado" lleva a ver cómo quedó.
- **Un paso más en el e2e del administrador.** `tests/e2e/specs/web-admin.spec.ts` ya recorre Configuración, roles, la exportación para la autoridad y la bitácora con axe en cada pantalla, así que la pestaña entra ahí como paso 17. Va de Configuración a "Privacidad", coloca un hold sobre la razón social de la corrida con dos categorías, lo ve activo y "Tú" en la lista, lo levanta desde el detalle y lo ve levantado. Cada pantalla pasa por axe y deja su captura. Como los pasos 15 y 16, depende de la ventana de reautenticación: pasada, comprueba que el formulario pide confirmar la identidad y que no se coloca nada, y deja una anotación. No se agregan etiquetas de requisitos al título de la prueba.
- **Sin migraciones**, sin paquetes nuevos y sin registros en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: RF-AUT-008, PRV-025 y PRV-026 esperan los handlers de 33g.

### MINOR de la revisión de #410

- **Un consumidor que nombra la enumeración solo en un local** (hilo 4913041908). `HoldConsumer` nombra `FxR6HoldScopeCode` también en las firmas de `Widen` e `IsTenant`, así que su prueba no aislaba el caso del local. Ahora hay dos pruebas:
  - La de `HoldConsumer` se renombra `R6_a_consumer_that_passes_the_enumeration_of_an_event_to_a_method_needs_the_enumeration_in_the_port`, que es lo que cubre (la trazabilidad de §14 usa ya el nombre nuevo).
  - La nueva, `R6_a_consumer_that_keeps_the_enumeration_of_an_event_only_in_a_local_needs_the_enumeration_in_the_port`, usa el fixture `HoldLocalConsumer` (en `FxR6CycleA`), que nombra la enumeración solo en un local de `CountWide`.

  La prueba comprueba antes, por reflexión sobre el ensamblado compilado en Release, que ninguna firma, campo ni propiedad de ese tipo nombra la enumeración y que sí la tiene un local del cuerpo. Así no puede pasar en vacío. Sin la enumeración en el puerto, R6 reporta `HoldLocalConsumer … uses …FxR6HoldScopeCode`; con ella, pasa. ArchUnitNET sí ve el local en Release. Se comprobó con una variante que comparaba `placed.ScopeType` sin guardarlo: comparar con un valor de la enumeración compila a un entero, en Release no quedaba ningún local de la enumeración (solo `Int32`, el enumerador y el registro) y R6 no reportaba nada. Por eso `CountWide` guarda el alcance en un local que usa dos veces.
- **Holds de trabajador y de razón social con un alcance de centro** (hilo 4913044249). `LegalHoldEndpointsTests.Only_the_administrator_places_and_releases_a_hold_and_each_reader_sees_the_holds_of_what_it_reaches` agrega:
  - un trabajador adscrito a `site` y otro a `otherSite` (con el helper nuevo `WorkerAsync`), un hold de `Employee` sobre cada uno y uno de `Employer` sobre la razón social que opera en `site`;
  - RH de todo el tenant y el auditor ven los seis;
  - RH de `site` ve solo el de su trabajador y el de `site`, no el de la razón social: un alcance de centro no alcanza ninguna razón social (`ListLegalHoldsHandler.VisibleAsync`);
  - `?scopeType=Employee&scopeId=<su trabajador>` da su hold;
  - `?scopeType=Employee&scopeId=<el otro trabajador>` y `?scopeType=Employer&scopeId=<la razón social>` dan 404 (SEC-003).

  El código ya filtraba; era un hueco de la prueba.
- **Los jobs fallidos de Hangfire no vencen solos** (hilo 4913051438). El `SUPUESTO` de `PersonalDataInventory.Operational` decía que Hangfire vence sus jobs y su estado. Eso es cierto solo para los estados finales (`Succeeded`, `Deleted`). Un job que agota sus reintentos queda `Failed`, que no es final y no tiene `ExpireAt`, y se queda en `hangfire.Job`, `hangfire.State` (con tipo, mensaje y pila de la excepción) y `hangfire.JobParameter`. Así pasa con:
  - el filtro global del Worker (`JobsServiceCollectionExtensions`: `AutomaticRetry` con 10 intentos y `OnAttemptsExceeded = Fail` por omisión);
  - los jobs que lo conservan (`RecalculateWorkdaysJob`, `GenerateExportJob` y los de Integrity).

  Los que dicen `Delete` no dejan nada. El comentario se corrige; los reintentos no cambian. `PREGUNTA ABIERTA` 30.

### `PREGUNTA ABIERTA` (continúan las de §14)

30. **Los jobs de Hangfire que fallan.** Un job que agota sus reintentos queda `Failed` para siempre en `hangfire`, con el mensaje y la pila de su excepción. Sus argumentos llevan solo ids (ADR-012), pero el mensaje de una excepción no está acotado. ¿Se les da un vencimiento? Las opciones son un filtro de estado que ponga `ExpireAt` al pasar a `Failed` (p. ej. los 7 días R-OPS del outbox, 06 §8), o `OnAttemptsExceeded = Delete` donde un fallo no necesite revisión humana. (Así: no cambia nada y el inventario lo dice. Recomendación: el filtro de estado, con un plazo de 06 §8 y la alerta del job fallido antes de que venza.)
31. **Los permisos con condición en la sesión.** La sesión lista `LegalHold.Manage` para RH sin su condición `ExplicitGrant`, que hoy no alcanza nada. La web le ofrece "Nuevo congelamiento" y la API responde 404. ¿La sesión debe omitir un permiso cuya única concesión es condicional y aún no alcanza nada, o decir su condición? (Así: la web ofrece la acción y explica el 404. Recomendación: que la sesión no lo liste mientras no haya concesiones explícitas; es un cambio de 07 y de la sesión, no de esta pantalla.)
32. **La entrada del auditor a UX-099.** UX-099 nombra al "área legal (Auditor con permiso de legal hold)", y 09 §3.5 deja al auditor "sin Configuración". Hoy el auditor lee la pestaña solo por su dirección. ¿Dónde la encuentra? (Así: sin entrada en su menú. Recomendación: "Retención por litigio" en el menú del auditor, de solo lectura, junto a Bitácora, ajustando 09 §3.5.)
33. **El nombre de quién colocó y levantó.** UX-099 pide "creado por y cuándo", y `LegalHoldView` trae solo `placedByUserId` y `releasedByUserId`. Solo el administrador lee `GET /users`; RH y el auditor ven "Tú" u "Otra persona de la organización". ¿La vista debe traer el nombre visible de quien colocó y levantó, para quien tiene `Retention.View`? (Así: sin endpoint nuevo. Recomendación: que 07 agregue los dos nombres a `LegalHoldView`.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| D28, RF-AUT-008, PRV-025, D56 (UX-099 "Retención por litigio": lista de activos e históricos con alcance, expediente, motivo, creado por y cuándo; "Nuevo congelamiento" con categorías explícitas; "Levantar" con motivo) | `LegalHoldsPage`, `NewLegalHoldPage`, `legalHolds.ts` | `LegalHolds.test.tsx` ("UX-099, the list of the legal holds", "UX-099, \"Nuevo congelamiento\"", "UX-099, \"Levantar\""); `legalHolds.test.ts` |
| UX-090 ("incluye el control de retención por litigio") y 09 §3.5 (el menú por permiso) | `AssistantPage`, `settings.ts`, `App.tsx`, `PrivacyTabs` | `LegalHolds.test.tsx` ("the way to the legal holds (09 §3.5, UX-090)") |
| TST-111, RNF-013 (axe en cada pantalla; el recorrido real contra la pila) | Las tres pantallas | `web-admin.spec.ts`, paso 17 |
| 07 §1.4, §1.6 y §2.2 (`Idempotency-Key`, `If-Match` con el `etag`, reautenticación; 409, 412 y 428) | `Release`, `NewLegalHoldPage`, `holdFailureOf` | `LegalHolds.test.tsx` (la clave, la versión y cada error); `legalHolds.test.ts` ("the failure of a placement or a release, by the answer of the API") |
| 07 §1.3, SEC-003 (un sujeto fuera del alcance es 404, igual que uno que no existe) | `ListLegalHoldsHandler` (§14); en la web, el estado "No encontramos ese alcance" | `LegalHoldEndpointsTests.Only_the_administrator_places_and_releases_a_hold_and_each_reader_sees_the_holds_of_what_it_reaches`; `LegalHolds.test.tsx` ("says that a subject of the address is not in reach (404)…", "says on the subject that a worker out of reach was not found (404)…") |
| Invariante 9 (sin datos personales en consola ni telemetría) | Las páginas no escriben en consola ni en telemetría | Revisión del código: ningún `console` ni llamada de telemetría en `apps/web/src/pages/privacy` |
| R6 y TST-089 (MINOR de #410: la enumeración solo en un local) | `HoldLocalConsumer` | `FixtureTests.R6_a_consumer_that_keeps_the_enumeration_of_an_event_only_in_a_local_needs_the_enumeration_in_the_port`, `R6_a_consumer_that_passes_the_enumeration_of_an_event_to_a_method_needs_the_enumeration_in_the_port` |
| D56 (MINOR de #410: lo que Hangfire guarda de un job fallido) | `PersonalDataInventory.Operational` (comentario) | Sin prueba nueva: no cambia el comportamiento; `PersonalDataInventoryTests` y el gate siguen en verde |

No registra requisitos en los gates: RF-AUT-008, PRV-025 y PRV-026 se acreditan cuando los handlers de 33g cubran la supresión de punta a punta.

### Pruebas

- `apps/web/src/pages/privacy/LegalHolds.test.tsx` (38). Sobre una API falsa con las respuestas de §14:
  - las entradas por permiso (administrador, RH, auditor, nómina);
  - la lista, sus filtros en la dirección, el vacío, el cursor, el detalle y el 404 de un sujeto;
  - el formulario, sus validaciones, el cuerpo y la clave enviados, y cada error;
  - la liberación con su `If-Match`, su clave y cada error;
  - el reenvío con la misma clave tras perder la respuesta, y la reautenticación antes y después (401).
- `apps/web/src/pages/privacy/legalHolds.test.ts` (22): los filtros y su ida y vuelta por la dirección, los parámetros de la API, el periodo, el mapeo de cada respuesta a su falla, cuándo se relee la lista y los errores de campo de un 400.
- `tests/e2e/specs/web-admin.spec.ts`: el paso 17 (arriba), con axe y captura en cada pantalla.
- `tests/Jornada.ArchitectureTests/FixtureTests.cs`: la prueba nueva del local (233, antes 232).
- `tests/Jornada.IntegrationTests/LegalHoldEndpointsTests.cs`: la prueba de alcances extendida (siguen 5).

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404, Node 22 con pnpm 10 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias; `openapi/v1.json` sin cambios.
- `pnpm --filter @jornada/api-client generate`: sin diferencias en `packages/api-client/src/generated`.
- `pnpm --filter @jornada/web typecheck` y `pnpm --filter @jornada/web lint`: sin errores ni advertencias.
- `pnpm --filter @jornada/web test`: 66 archivos, 1293 pruebas, entre ellas las 60 de la pestaña. `pnpm --filter @jornada/i18n test`: 12.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 438.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 233.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 310 (con el gate del inventario).
- `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build --filter-class "*LegalHoldEndpointsTests"` con SQL Server en Testcontainers: 5.
- `pnpm --filter @jornada/e2e typecheck` y `pnpm --filter @jornada/e2e lint`: sin errores. El e2e no se corrió aquí: pide la pila completa y los navegadores de Playwright, que este entorno no tiene; lo corre el job de CI `ci-frontend`.
- `dotnet format whitespace --verify-no-changes` sobre los archivos C# tocados, y `pnpm exec prettier --check` sobre los demás.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Retención por litigio en la web (33j-3)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py` y `python3 tools/check_expand_contract.py --base origin/main --head HEAD`.

Las páginas no se vieron en un navegador real: la evidencia son las pruebas de vitest con jsdom, hasta que CI corra el paso 17 del e2e.

### Cambios a docs propuestos (PR de documentación aparte)

- **09 UX-099 (pestaña "Retención por litigio"):**
  - el alcance de D56 ("trabajador, centro, razón social o toda la organización", con periodo opcional), no "o periodo";
  - las categorías obligatorias en "Nuevo congelamiento";
  - "MFA reciente" como la reautenticación de 07 §2.2;
  - quién coloca, según lo que respondan las preguntas 28 y 31;
  - la "última revisión" solo cuando exista `POST /legal-holds/{id}/review` (§6).
- **09 §3.5:** la entrada del auditor a la pestaña, de solo lectura, según lo que responda la pregunta 32; y que "Privacidad" está en Configuración para el administrador y RH.
- **09 UX-090:** que el control de retención por litigio es un enlace a UX-099, fuera de los pasos de "Listo para operar".
- **07 API-Privacy-Admin:** el nombre visible de quien colocó y levantó en `LegalHoldView` (pregunta 33); `POST /legal-holds/{id}/review` sigue pendiente (§6).
- **07 (sesión):** qué hace la sesión con un permiso de concesión condicional (pregunta 31).
- **06 §8 y ADR-012:** el vencimiento de los jobs fallidos de Hangfire (pregunta 30).

### Rollback

Revertir el commit. La web pierde la pestaña, sus rutas, sus entradas y el paso 17 del e2e. La API, los datos y los holds colocados no cambian: no hay migraciones ni cambios de contrato, y las pruebas de arquitectura e integración vuelven a su estado de §14. Los holds que el e2e colocó y levantó en una base local se quedan, levantados, como su historia: un hold nunca se borra.

## 16. Acceso ARCO en JSON (parte 33i-1a)

Es la primera rebanada del punto 14 del plan. Construye cuatro cosas:

- el miembro del contrato que entrega los datos (`DeliverAsync`);
- la forma canónica del paquete (`jornada-arco-access/v1`);
- el paquete `ArcoAccess` en el motor de exportación de BLK-F1-029;
- el acceso de los dos almacenes de Notifications.

No tiene migraciones, endpoints, cambios al OpenAPI ni paquetes nuevos. Ninguna tabla nueva, así que `db/security/table-classes.json` no cambia.

**Lo que el plan suponía y no era cierto.** El `SUPUESTO` de §11 decía que ningún módulo implementaba el contrato. Notifications lo implementa desde BLK-F1-021 (parte 21e-1) con dos handlers: `notif.Notification` y `notif.NotificationDelivery`. Agregar el miembro rompe su compilación, así que los dos entran aquí con su `DeliverAsync`. Se descartó un miembro con implementación por omisión: fallaría abierto, porque un handler que no entrega nada pasaría por un almacén sin datos.

Por eso el almacén representativo es Notifications:

- ya tiene handlers y datos reales desde BLK-F1-021;
- no toca la cadena de hashes ni ninguna tabla append-only probatoria, que es el menor riesgo;
- tiene el caso difícil del acceso: avisos que hablan del registro de otra persona.

### Las rebanadas de 33i-1

Cada rebanada pasa sus líneas del inventario de `HandlerPending 33i-1` a `Handled`, como lo exige el gate de D56. Trae pruebas unitarias de sus registros y una de integración del paquete con sus almacenes. Se busca que cada PR quede cerca de 1 500 líneas; 33i-1b puede partirse en dos.

| Rebanada | Almacenes | Notas |
|---|---|---|
| **33i-1a** (PR #449) | `notif.Notification`, `notif.NotificationDelivery` (ya `Handled`) | El contrato, la forma, el paquete en el motor y la entrega de Notifications. |
| **33i-1b-1 — TimeTracking, el marcaje** (§20, PR #456) | `time.Punch`, `PunchAttempt`, `PunchAnnotation`, `PunchStatusChange`, `EmployeePunchState`, `PunchView` (`TimeRecord`) | El centro del acceso (08 §4.10: "extracto JSON"): cada marcaje con la evidencia de su hora, también en revisión o invalidado. Se partió de 33i-1b porque sus diez almacenes pasaban de 1 500 líneas. La disociación de `EmployeePunchState` (Suppressible) sigue el camino privilegiado de 33g-1. **[#48]** para staging. |
| **33i-1b-2 — TimeTracking, correcciones, notas y señales** (§22, PR #460) | `time.PunchCorrection`, `PunchCorrectionEvent`, `PunchNote` (`TimeRecord`) y `time.RiskSignal` (`RiskSignals`) | Tiene correcciones que propone otra persona y notas de terceros: el texto ajeno se retiene con su marca, salvo el que la norma dirige al titular. La disociación de `PunchNote` (Suppressible) sigue el camino privilegiado de 33g-1, y también la supresión, el borrado y la disociación de `RiskSignal` (`PREGUNTA ABIERTA` 64). **[#48]** para staging. |
| **33i-1c-1 — Organization** (§17, PR #450) | `org.Employee` (`TimeRecord` y `Account`), `Employment`, `EmployeeAssignment`, `ManagerAssignment`, `ManagerClosure`, `TeamMembership`, `Team`, `WorkSite`, `RoleAssignment`, `PolicyGroupMembership`, `PolicyValue`, `Invitation` | La relación laboral y las adscripciones. Se partió de 33i-1c porque Organization con Scheduling pasaba de 1 500 líneas. |
| **33i-1c-2 — Scheduling** (§18, PR #452) | `sched.ScheduleAssignment`, `HybridPattern`, `WorkModeAssignment`, `ShiftOverride` | Las asignaciones de horario y de modalidad y los cambios de turno de la persona. |
| **33i-1d-1 — Attendance y Reporting** (§19, PR #454) | `att.WorkdayRecord`, `att.MissingPunch`, `rep.DailyEmployeeFact` | Lo derivado del registro (08: los agregados "como parte del acceso"). Se partió de 33i-1d porque los seis almacenes de cuatro módulos pasaban de 1 500 líneas. |
| **33i-1d-2a — el aviso escalado** (§23, PR #461) | `notif.MissingPunchEscalationNotice` (`Requests`) | El aviso de cada faltante del titular que escaló (D59), sin sus destinatarios. Se partió de 33i-1d-2 porque no espera la `PREGUNTA ABIERTA` 47. |
| **33i-1d-2b — Integrity** | `integ.LedgerEntry`, `integ.ChainHead` | Las entradas de la cadena que nombran al titular. Integrity no puede referenciar hoy la parte de retención de `Compliance.Contracts` (`PREGUNTA ABIERTA` 47). |
| **33i-1e-1 — Compliance: convenio, consentimientos, DPA y solicitudes ARCO** (§21, PR #458) | `compl.AgreementAcceptance`, `ConsentEvent`, `EmployeeAgreementStatus`, `DpaAcceptance`, `ArcoRequest`, `ArcoRequestEvent`, `ArcoResolution`, `ArcoCommandRun` | Los actos del titular que guarda Compliance. Se partió de 33i-1e porque sus catorce almacenes pasaban de 1 500 líneas. |
| **33i-1e-2a — la bitácora, el legal hold y la purga** (§24, PR #463) | `compl.AuditEntry`, `LegalHold`, `PurgeLogEntry` (`Audit`) y `compl.AuditEntryNetwork` (`Network`) | De la bitácora, 08 §4.10 da "la parte que identifica al titular": las entradas donde actuó y las que son sobre él, sin quién más actuó. Del hold, que existe y qué congela. `SUPUESTO:` se partió de 33i-1e-2 porque sus seis almacenes de dos módulos pasaban de 1 500 líneas; va primero la mitad de Compliance, que no cambia referencias ni lockfiles y fija cómo se retiene al actor (§24). **[#48]** para la supresión de `AuditEntryNetwork`. |
| **33i-1e-2b — Requests** (§25, PR #464) | `req.ApprovalStep`, `req.RequestNote` (`Requests`) | Quién decide o decidió un paso se retiene, como el actor de la bitácora (§24); el resultado y su fecha se entregan. El comentario de quien aprueba se entrega cuando responde a lo que pidió el titular (RN-187, 09 F-11), como `CorrectionResponse` en §22; otro texto ajeno se retiene (`PREGUNTA ABIERTA` 90). Requests referencia la parte de retención de `Compliance.Contracts`. **[#48]** para la supresión y la disociación de `RequestNote`. |
| **33i-1e-3 — Requests, delegaciones y escalamientos** (§27, PR #475) | `req.ApprovalDelegation`, `req.ApprovalEscalation` (`Requests`) | Las dos tablas que creó BLK-F2-004 parte 4b (#472), antes de que se escriban con datos reales (D56). De una delegación, el papel del titular y el id de su contraparte; quién la creó o cambió solo si fue él (§24). De un escalamiento, el paso, el nivel y cuándo, sin a dónde escaló (`PREGUNTA ABIERTA` 100). Tipos que no son su texto canónico fallan cerrado. Se conservan como el paso: nada se borra. |
| **33i-1e-4 — Requests, solicitudes y sus eventos** (§28, PR #478) | `req.Request`, `req.RequestEvent` (`Requests`) | Las dos tablas que creó BLK-F2-004 parte 4e-1 (#477), antes de que el primer subtipo escriba una solicitud con datos reales (D56). El titular es el beneficiario. Quién presentó, creó, cambió o actuó solo si fue él (§24, §27). La ruta congelada, el jefe por cuya delegación se decidió y lo que lleva un acto se retienen con su marca (`PREGUNTA ABIERTA` 102, 103 y 106). Una ruta o una carga que no se leen como JSON fallan cerrado. Se conservan como el paso: nada se borra. |
| **33i-1f — Identity** | `identity.User`, `TenantMembership`, `ActivationCode`, `UserClaim`, `UserLogin`, `UserPasskey`, `UserToken`, `OpenIddictAuthorizations`, `OpenIddictTokens` | Viven en `Jornada.Infrastructure`, no en un módulo; la rebanada decide dónde se registra su handler. Entrega qué existe y cuándo, nunca un secreto (hash, token o llave). |

`Location` y `Network` de TimeTracking (`time.PunchLocation`, `PunchNetwork` y `RejectedSubmission`) siguen en 33g-1, con la supresión privilegiada (plan, punto 10). Su handler trae su `DeliverAsync`.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Contrato de entrega | `Compliance.Contracts/Retention/IRetentionHandler.cs`, `PersonalDataDelivery.cs` | `IPersonalDataHandler.DeliverAsync(context, delivery)`. El handler escribe en `IPersonalDataDelivery` un `PersonalDataRecord` por elemento, con su id (el mismo que entra a `ItemsSha256`) y sus campos, y devuelve lo mismo que `AccessAsync`. Un valor (`PersonalDataValue`) es solo lo que JCS escribe exacto: nulo, texto, entero hasta ±(2^53−1), booleano, instante (UTC al milisegundo), fecha, id o grupo de campos. Nunca un número con fracción. Los nombres de campo cumplen `^[a-z][A-Za-z0-9_]{0,63}$`. |
| Ids como texto | `PersonalDataItems.cs` | `Canonical` y `Sha256` de ids de texto (hasta 128 caracteres), que digieren igual que las sobrecargas de `Guid` y `long`. Por ejemplo, el id de una entrega de Notifications es `{notificationId}/{channel}`. |
| Verificación | `PersonalDataOperations.CheckDelivery`, `PersonalDataPipeline.Of` | Lo escrito debe ser exactamente lo que el resultado cuenta y digiere; si no, `DeliveryDoesNotMatch`. `PersonalDataPipeline.Of` da los handlers de una categoría en el orden de la tubería. |
| Orden y paquete | `Compliance/Retention/ArcoAccessPackages.cs` | `RequestArcoAccessCommand` (sin endpoint todavía); `ArcoAccessOrders`, que lee la resolución autorizada; `ArcoAccessPackages` (`IArcoAccessPackages.ReadAsync` y `RecordDeliveredAsync`). |
| Puerto entre Compliance y Reporting | `Reporting.Contracts/Exports/RequestExportV1.cs`, `Compliance.Contracts/Retention/IArcoAccessPackages.cs` | `RequestExportV1(ExportId, Kind, SubjectId, RequestedByUserId)` viaja por el outbox, solo con ids y una enumeración. `IArcoAccessPackages` es lo que Reporting llama dentro del job. |
| Motor de exportación | `Reporting/Exports/ArcoAccessExports.cs`, `GenerateExportJob.cs`, `ReportingModule.cs` | `RequestExportConsumer` envía `QueueRequestedExportCommand`. `ArcoAccessExportGenerator` lee y escribe el archivo, y `CompleteArcoAccessExportCommand` lo completa. Si el host no compone Compliance, queda `UnconfiguredArcoAccessPackages`. |
| Notifications | `Notifications/Retention/NotificationAccess.cs`, `NotificationStoreHandler.cs`, `NotificationHandlers.cs` | El `DeliverAsync` de `notif.Notification` y `notif.NotificationDelivery` (abajo). |

### La forma `jornada-arco-access/v1`

El paquete es un objeto JSON en JCS (RFC 8785). El archivo son sus bytes canónicos, así que el SHA-256 del archivo es el del contenido.

- **Raíz:**
  - `schema`, `tenantId`, `arcoRequestId`, `folio`, `exportId` y `subjectEmployeeId`;
  - `resolutionSha256`, en hexadecimal;
  - `readAt`, en RFC 3339, UTC al milisegundo;
  - `complete`, `items` (el total) y `categories`.
- **Cada categoría** que la resolución autorizada ordena entregar (medida `Deliver`), en orden ordinal de su nombre:
  - `category` e `items`;
  - `outputSha256`, el del resultado verificable de la tubería (§12), el mismo que guarda `compl.ArcoCommandRun`;
  - `stores`, en orden ordinal.
- **Cada almacén** lleva `store` (por ejemplo `Sql:notif.Notification`) y uno de estos `status`:
  - `Delivered`, con `items`, `itemsSha256` (la forma de §12) y `records`. Cada registro tiene `id` y `fields`, en orden ordinal de sus ids.
  - `NotApplicable`, con su `ground` (un `ArcoGround`).
  - `HandlerPending` o `StorePending`, con `pendingIn`: la parte o el bloque que lo cierra.
- `complete` es verdadero solo si ningún almacén de esas categorías quedó pendiente.

El paquete no lleva datos de terceros, secretos ni texto libre de otra persona.

En Notifications:

- **Una notificación** lleva `eventCode`, `title`, `isCritical`, `subjectType`, `createdAt`, `deliverAfter`, `readAt`, `expiresAt` y `thirdPartyDataWithheld`. Si es sobre el registro del titular, lleva también `body` (como lo escribe su centro de notificaciones), `deepLink`, `subjectId` y `payload` (los valores de la plantilla).
- **Una entrega** (push o correo) lleva `notificationId`, `channel`, `status`, `attempts`, `providerMessageId`, `lastErrorCode` y `sentAt`. Nunca un texto, un token ni una dirección: no se guardan.

### Cómo corre y cómo falla cerrado

1. **Pedir** (`RequestArcoAccessCommand`, en el ámbito del tenant de la solicitud). `ArcoAccessOrders` lee la solicitud y su resolución autorizada, compara su SHA-256 con el que trae el comando y toma las categorías con medida `Deliver`.
   - Rechaza sin escribir nada en estos casos:
     - la solicitud no existe en el tenant: 404 `ArcoRequestNotFound`;
     - la resolución es distinta: 409 `ArcoResolutionMismatch`;
     - la resolución no ordena `Deliver`: 403 `ArcoMeasureNotResolved`;
     - la solicitud no está `Answered`: 409 `ArcoRequestNotAnswered`;
     - la solicitud no nombra a un trabajador: 409 `ArcoSubjectUnknown`;
     - el acceso ya se entregó: 409 `ArcoAccessAlreadyDelivered`.
   - Si procede, escribe tres cosas:
     - un id nuevo en `ResponseExportJobId`, una de las columnas mutables de `ArcoRequest`, con control de concurrencia;
     - `RequestExportV1`, en el outbox;
     - la entrada `ArcoAccessRequested` de la bitácora, con ids, el SHA-256 de la resolución y las categorías.
2. **Encolar** (Reporting: `RequestExportConsumer`, luego `QueueRequestedExportCommand`). Crea la `ExportJob` `ArcoAccess` con ese id; una entrega repetida no crea otra. Lleva:
   - el filtro `arcoRequestId`;
   - la caducidad de D39;
   - `ExportRequestedV1`;
   - la entrada `ExportRequested` de la bitácora.
3. **Generar** (`GenerateExportJob`, en la cola `exports`). `ArcoAccessExportGenerator` llama a `IArcoAccessPackages.ReadAsync` dentro de la lectura `SNAPSHOT` de BLK-F1-029: todos los contextos van en la misma transacción, que se revierte al final.
   - Compliance vuelve a leer la orden. La solicitud debe nombrar esta exportación; si nombra otra, `ArcoAccessExportSuperseded`.
   - Llama al `DeliverAsync` de cada handler de cada categoría y revisa cada resultado con `Check` y `CheckDelivery`.
   - Agrega como pendientes los almacenes del inventario que no tienen handler, y calcula el SHA-256 del contenido.
   - Reporting escribe los bytes JCS y exige que su SHA-256 sea el que dio Compliance antes de escribir el blob.
4. **Completar** (`CompleteArcoAccessExportCommand`, en una transacción). Escribe:
   - el archivo `acceso-arco-{exportId}.json`, como `application/json`, y su titular en `rep.ExportEmployee`;
   - el estado `Completed`, el corte `ArcoAccessReadAt`, los 7 días del archivo y `ExportCompletedV1`;
   - la entrega, con `IArcoAccessPackages.RecordDeliveredAsync`. Vuelve a comprobar que la exportación sigue vigente, que la solicitud sigue `Answered` y que no hay una entrega previa. Escribe por categoría una `compl.ArcoCommandRun` `Deliver` (la UQ de 33b-2 impide una segunda) y una entrada `PersonalDataProcessed` con `outputSha256`, `exportId` y `packageSha256`.

**Falla cerrado.** Nada se entrega a medias, y la exportación fallida borra su archivo como en BLK-F1-029:

- Una negativa de Compliance falla la exportación de inmediato con su código, por ejemplo `ArcoRequestNotAnswered` o `ArcoAccessExportSuperseded`.
- Otras fallas las reintenta el motor como cualquier otra, y al final falla con `ExportGenerationFailed`. Son estas:
  - un handler que rompe el contrato;
  - un almacén `Handled` sin handler registrado;
  - un SHA-256 que no coincide.
- Sin Compliance en el host, `UnconfiguredArcoAccessPackages` falla con `ArcoAccessNotComposed`.

Los logs del flujo llevan solo el tipo y el código; ningún id, fecha, folio ni texto del titular.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **33i-1 escribe completos los handlers de los almacenes que existen.** Es la respuesta a la `PREGUNTA ABIERTA` 27, que sigue abierta para el dueño. Se hacen por módulo, en las rebanadas b a f. Cada handler trae todas las operaciones de `IPersonalDataHandler` e `IRetentionHandler`, y declara con su fundamento lo que no aplica. Los almacenes futuros siguen en su bloque (D56). Cambiar quién cierra un almacén es cambiar su línea del inventario.
- `SUPUESTO:` **La forma del paquete y el nombre del archivo** (arriba). 07 y 08 no fijan la forma: 08 §4.10 dice "extracto JSON + PDF con folios y hashes". Es reversible mientras no se entregue a un titular real; un cambio es `v2`. El PDF es 33i-2 y espera la licencia de QuestPDF (29h, D62).
- `SUPUESTO:` **Quién lo pide y quién lo descarga.** Ningún endpoint envía `RequestArcoAccessCommand` todavía, y por eso tampoco hay autorización nueva en el API.
  - `respond` (33e-2: "acceso genera `ExportJob` `ArcoAccess`", 07) y `jornada-admin arco acceso` (33i-2) lo enviarán, y cada uno autorizará a quien lo envía.
  - La exportación se sirve como cualquier otra: solo la ven su solicitante y un `TenantAdmin` (`ExportJobs.CanSee`), bajo la RLS de `rep`, y el enlace caduca en 24 h.
  - Compliance y Reporting leen y escriben siempre en el ámbito del tenant de la solicitud. Una solicitud de otro tenant da `ArcoRequestNotFound` y no escribe nada.
- `SUPUESTO:` **Se entrega una vez por solicitud.** Una vez que se escribe la ejecución de `Deliver` (`compl.ArcoCommandRun`), el acceso ya no se vuelve a pedir: `ArcoAccessAlreadyDelivered`.
  - Una exportación que no completó (falló, se canceló o venció antes de completar) sí puede pedirse otra vez. La solicitud nombra entonces la nueva, y la anterior, si llega a completar, se rechaza con `ArcoAccessExportSuperseded` sin escribir su archivo.
  - Volver a emitir un paquete ya entregado cuyo archivo venció: `PREGUNTA ABIERTA` 34.
- `SUPUESTO:` **Un almacén pendiente nunca cuenta como "sin datos".**
  - `HandlerPending`: el almacén existe y su entrega falta.
  - `StorePending`: el almacén no existe y no guarda nada (`SUPUESTO` 14 de §4).
  - Con cualquiera de los dos, `complete` es falso: D56 no declara terminado el tratamiento integral. `PREGUNTA ABIERTA` 35.
- `SUPUESTO:` **Sin datos de terceros.** Unos avisos hablan del registro de otra persona:
  - N-09: la respuesta de un trabajador a la corrección que el titular propuso;
  - N-14 escalado: el faltante de un trabajador de su equipo.

  De esos avisos se entrega solo lo del titular: que lo recibió, cuándo, su título (que no inserta variables) y si lo leyó. Los valores, el cuerpo, el enlace y el sujeto no se entregan, y el registro lo dice (`thirdPartyDataWithheld`). Un evento que esta versión no conoce se trata igual: falla cerrado hasta que se clasifica. `PREGUNTA ABIERTA` 36.
- `SUPUESTO:` **El límite de exportaciones en curso del tenant no aplica al acceso.** Es la respuesta a un derecho con plazo legal (PRV-018). Un consumidor que la rechazara se reintentaría hasta quedar como veneno.
- `SUPUESTO:` **La retención legal no aplica al acceso.** Un hold impide borrar, no entregar al titular. D28 pide `IsHeld()` antes de suprimir, y esta parte no suprime nada.
- `SUPUESTO:` **`RequestExportV1` lleva `Kind` como número**, como toda enumeración de los eventos (`JsonSerializerDefaults.Web`). `ArcoAccess` es 0, y un tipo nuevo toma el siguiente número. Es el primer comando del puerto `Reporting.Contracts.Exports` de 05 §3.4. Compliance referencia `Reporting.Contracts`, y Reporting referencia la parte `Retention` de `Compliance.Contracts`.
- `SUPUESTO:` **`ExportCompletedV1` del acceso no avisa a nadie todavía.** Sigue sin consumidor, como en BLK-F1-029. Cuando BLK-F1-021 envíe N-`ExportReady`, el aviso irá a quien pidió la exportación, no al titular.
- **Sin migraciones**, sin paquetes nuevos y sin registros en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: PRV-018 y TST-098 esperan las rebanadas que faltan y 33l-1.

### `PREGUNTA ABIERTA` (continúan las de §15)

34. **Volver a emitir un acceso ya entregado.** El archivo dura 7 días (D39). Si el titular no lo recibió a tiempo, ¿puede el responsable pedirlo otra vez para la misma solicitud? (Así: no. Responde 409 `ArcoAccessAlreadyDelivered`, y hay que abrir otra solicitud. Recomendación: permitir una reemisión con motivo y su propia entrada de bitácora, que entregue el mismo contenido con el corte original o uno nuevo, a decidir en 07.)
35. **`complete` con almacenes que aún no existen.** El `SUPUESTO` 14 de §4 dice que la respuesta al titular dice que no hay datos de esa categoría, y el paquete nombra ese almacén `StorePending`. Cuando solo faltan almacenes `StorePending`, que no guardan nada, ¿el paquete puede decir `complete: true`? (Así: no. Recomendación: mantenerlo así, por D56, y que el PDF de 33i-2 distinga "no existe todavía" de "pendiente de entrega".)
36. **El acceso a un aviso sobre otra persona.** ¿Debe el acceso a N-09 y N-14 escalado entregar algo más del contenido, por ejemplo la fecha de la jornada de la otra persona sin su nombre? (Así: solo lo del titular. Recomendación: mantenerlo así. Lo de la otra persona se entrega en su propio acceso.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018 y 08 §4.10 (acceso: "extracto JSON"; un paquete canónico con su SHA-256; una sola entrega por solicitud, registrada en su ejecución y en la bitácora) | `ArcoAccessPackages`, `RequestArcoAccessHandler`, `ArcoAccessExportGenerator`, `CompleteArcoAccessExportHandler` | `ArcoAccessExportTests.PRV_018_the_access_of_an_answered_request_is_one_canonical_package_whose_file_has_its_SHA_256_and_is_delivered_once`; `ArcoAccessExportsTests` (10 casos) |
| 07 §1.3, SEC-003, RLS (nada de otro tenant se pide, se lee ni se registra) | `ArcoAccessOrders`, los filtros de EF y la RLS de `compl` y `rep` | `ArcoAccessExportTests.PRV_018_the_request_of_another_tenant_is_neither_asked_for_nor_read_nor_recorded` |
| D56 (entrega parcial: lo pendiente se nombra, nunca se cuenta como "sin datos"; un almacén `Handled` exige su handler) | `ArcoAccessPackages.CategoryAsync`, `PersonalDataInventory` | `ArcoAccessExportTests.PRV_018_the_access_of_…` (nodo `HandlerPending` de `Location`); `PRV_018_a_worker_without_an_account_gets_a_package_that_says_each_store_delivered_nothing` |
| D14 y 06 ENT-ArcoRequest (solo la resolución autorizada intacta ordena el acceso; la exportación anterior queda reemplazada) | `ArcoAccessOrders`, `ArcoAccessExportSuperseded` | `ArcoAccessExportTests.PRV_018_an_access_is_asked_for_only_as_the_intact_resolution_orders_it_and_only_its_last_export_delivers_it` |
| D56, §2 punto 4 (c) (el acceso entrega por el mismo contrato; lo entregado es lo que el resultado digiere; sin flotantes en la forma canónica) | `IPersonalDataHandler.DeliverAsync`, `PersonalDataValue`, `PersonalDataRecord`, `CheckDelivery` | `PersonalDataDeliveryTests` (15 casos) |
| 08 §4.10 (notificaciones: "Procede") y la protección de datos de terceros | `NotificationAccess`, `NotificationStoreHandler.DeliverAsync` | `NotificationAccessTests` (15 casos); `NotificationHandlersTests` (otro tenant y titular sin cuenta) |
| Invariante 9, PRV-002 (sin datos personales en logs ni eventos) | `RequestExportV1` (solo ids y una enumeración), `RequestExportConsumer` y los logs del flujo | `ArcoAccessExportTests.PRV_018_the_access_of_…` (los logs, con EF en `Trace`, no traen ids, fechas, folio ni texto). R7 revisa solo los espacios `IntegrationEvents`, así que `RequestExportV1`, que está en `Exports`, queda a la revisión del código. |
| 05 §3.4 (puertos: Compliance usa solo `Reporting.Contracts.Exports`; Reporting, solo la parte `Retention` de `Compliance.Contracts`; la lista blanca ya tenía los dos) | Referencias de los `.csproj` | `RealSolutionTests.R1_a_module_references_only_building_blocks_and_contracts_never_the_internals_of_another_module`, `R6_the_contract_graph_matches_the_table_and_has_no_cycles`, `R6_every_module_that_reaches_the_retention_part_of_compliance_reaches_the_events_of_the_legal_hold_too` |

El acceso no se acredita en los gates: PRV-018 (acceso) y TST-098 se acreditan cuando las rebanadas b a f y 33l-1 cubran todos los almacenes que existen.

### Pruebas

- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.cs` (4), con SQL Server en Testcontainers. Componen Platform, Organization, Compliance, Notifications y Reporting con el motor real, el outbox y un almacén de archivos en memoria:
  - **Paquete de una trabajadora.** Ana tiene tres avisos, uno propio y dos sobre otras personas, con cuatro entregas. Hay además un aviso de otro trabajador y uno en otro tenant.
    - El archivo son los bytes JCS con su SHA-256, con 7 elementos, `complete` falso y el nodo `HandlerPending` de `Location`.
    - El cuerpo propio sale exacto. N-09 sale sin los datos de la otra persona.
    - Se escriben las dos ejecuciones y la bitácora en orden: `ArcoAccessRequested`, `ExportRequested` y dos `PersonalDataProcessed` con `packageSha256`.
    - Pedirlo o registrarlo otra vez da `ArcoAccessAlreadyDelivered`. Repetir el job deja un archivo y dos ejecuciones.
    - Los logs no traen ids, fechas, texto ni folio.
  - **Otro tenant.** No se pide (`ArcoRequestNotFound`). Una exportación forjada falla sin archivo ni ejecuciones.
  - **Trabajador sin cuenta.** `complete` verdadero, 0 elementos y cada almacén `Delivered` vacío con el digest de `[]`.
  - **Orden.** La resolución distinta, la no resuelta y la inexistente se rechazan sin escribir en el outbox. La primera exportación queda reemplazada sin escribir su blob y la segunda completa. Una tercera, con la solicitud cerrada antes de generar, falla con `ArcoRequestNotAnswered`.
- `tests/Jornada.Modules.Compliance.Tests/Retention/PersonalDataDeliveryTests.cs` (15): los tipos de valor y sus límites, los ids de registro, los nombres de campo y la copia, los ids de texto digeridos como `Guid` y `long`, `CheckDelivery` y el JSON exacto de `StoreNode` y `Node`.
- `tests/Jornada.Modules.Notifications.Tests/Retention/NotificationAccessTests.cs` (15): cubre la clasificación de todo el catálogo, el aviso propio, el de otra persona (incluido un evento desconocido), la entrega y el `payload`.
- `tests/Jornada.Modules.Reporting.Tests/Exports/ArcoAccessExportsTests.cs` (10): los filtros, el nombre y el corte, los códigos de las negativas y el host sin Compliance. Comprueba que el archivo es la forma canónica leída en un `SNAPSHOT` y que un SHA-256 distinto nunca se escribe.
- `NotificationHandlersTests` (14): `DeliverAsync` con un titular sin cuenta (no escribe nada) y con otro tenant (lanza una excepción).
- Los dobles de handlers de `PersonalDataPipelineTests`, `PersonalDataInventoryGateTests` y `FixtureTests.PersonalDataHandlers` implementan el miembro nuevo.

**Mutaciones**, siete, cada una detectada y revertida (con el md5 del archivo comprobado):

1. N-09 marcado como propio: fallan 2 de `NotificationAccessTests`.
2. `CheckDelivery` sin problemas: falla 1 de `PersonalDataDeliveryTests`.
3. Sin los almacenes pendientes en el paquete: falla la prueba 1 de integración.
4. Sin la comprobación de "ya entregado" en `RecordDeliveredAsync`: falla la prueba 1.
5. El generador no compara el SHA-256: falla 1 de `ArcoAccessExportsTests`.
6. `ReadAsync` no rechaza una exportación reemplazada: falla la prueba 4. La primera vez sobrevivió, porque la completación la rechazaba igual. Se agregó la comprobación de que no se escribe el blob y ya se detecta.
7. El handler de notificaciones escribe un registro menos: falla la prueba 1.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 454.
- `dotnet test --project tests/Jornada.Modules.Notifications.Tests -c Release --no-build`: 396.
- `dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release --no-build`: 568.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 235.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 312, con el gate del inventario.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `ArcoAccessExportTests`: 4, tres corridas seguidas en verde.
  - `NotificationRetentionTests`, `PersonalDataPipelineTests`, `ExportGenerationTests`, `EvidencePackageTests`, `ReportingDailyFactTests`, `DailyFactReconciliationTests` y `CorrectionNotificationsTests`: 89.
  - `WorkdayEndToEndTests` y `Tst050Tests`: 25.
- `dotnet format whitespace --verify-no-changes` sobre los archivos C# tocados, y prettier sobre esta nota.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Acceso ARCO en JSON (33i-1a)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD` y `python3 tools/check_banned_packages.py`.

La suite completa de integración no se corrió aquí: necesita más disco del que tiene este entorno. La corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10 y PRV-018:**
  - la forma `jornada-arco-access/v1` del "extracto JSON";
  - que un almacén pendiente se nombra y `complete` es falso (pregunta 35);
  - que de los avisos sobre otra persona se entrega solo lo del titular (pregunta 36).
- **07 API-Privacy-Admin (`respond`):**
  - que el acceso crea la `ExportJob` `ArcoAccess` por `RequestExportV1`;
  - los errores `ArcoAccessAlreadyDelivered`, `ArcoAccessExportSuperseded` y `ArcoAccessNotComposed` en el catálogo;
  - la reemisión, según lo que responda la pregunta 34.
- **05 §3.4:** `RequestExportV1` como el primer comando del puerto `Reporting.Contracts.Exports`, y la parte `Retention` de `Compliance.Contracts` que Reporting consume (`IArcoAccessPackages`).
- **06 ENT-ArcoRequest:** que `ResponseExportJobId` nombra la última exportación pedida, la única que puede entregar. **06 ENT-AuditEntry:** la acción `ArcoAccessRequested`.
- **07 §5:** `RequestExportV1` en la lista de comandos y eventos, con `Kind` como número.

### Rollback

Revertir el commit. Sin migraciones, no queda nada en el esquema.

- Una `ExportJob` `ArcoAccess` que ya exista se queda como su historia. Si sigue en la cola, falla con `KindNotSupported` y su archivo vence como cualquier otro (D39).
- Las ejecuciones `Deliver` y la bitácora son append-only y se quedan.
- Ningún endpoint envía `RequestExportV1` todavía, así que fuera de las pruebas no hay ninguno. Uno pendiente en una base local sería un tipo que el worker ya no conoce: se reintenta hasta quedar como veneno.
- Notifications vuelve a su `AccessAsync` sin entrega.

## 17. Acceso ARCO de Organization (parte 33i-1c-1)

Es la rebanada 33i-1c del punto 14 del plan, partida en dos: Organization con Scheduling pasaba claramente de las 1 500 líneas por PR. Esta parte es **33i-1c-1**, Organization. Scheduling (`sched.ScheduleAssignment`, `HybridPattern`, `WorkModeAssignment` y `ShiftOverride`) queda como **33i-1c-2**, y sus cuatro líneas siguen `HandlerPending 33i-1`. Trae además los tres MINOR de la revisión de #449.

Construye dos cosas:

- los trece handlers completos de los doce almacenes de Organization (`org.Employee` tiene dos: la identificación en `TimeRecord` y el contacto en `Account`), cada uno con su acceso (`AccessAsync` y `DeliverAsync`) y todas las operaciones de `IRetentionHandler`;
- sus trece líneas del inventario, de `HandlerPending 33i-1` a `Handled`.

No tiene migraciones, endpoints, cambios al OpenAPI, tablas ni paquetes nuevos. `db/security/table-classes.json` no cambia. Organization referencia ahora `Compliance.Contracts`, solo su parte `Retention`, que la lista blanca de 05 §3.4 ya permitía.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Base de los almacenes | `Organization/Retention/OrganizationStoreHandler.cs` | Lo común: el acceso del titular en el ámbito del tenant de la operación, la rectificación por edición auditada (`ByAuditedEdit`), el bloqueo ARCO que solo registra la resolución y, por omisión, la retención de una relación seudónima de `TimeRecord` (abajo). |
| Qué se entrega de cada fila | `Organization/Retention/OrganizationAccess.cs` | Un `PersonalDataRecord` por fila del titular, campo por campo (abajo). |
| Los trece handlers | `Organization/Retention/OrganizationHandlers.cs` | Uno por categoría y almacén. Se registran como `IPersonalDataHandler` en `OrganizationModule`. |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | Once líneas de `TimeRecord` y dos de `Account` pasan a `Handled`. |
| MINOR de #449 | `Compliance/Retention/ArcoAccessPackages.cs`, `PersonalDataPipeline.cs`, `ArcoAccessExportTests.cs` | Abajo. |

### Qué entrega cada almacén

El titular es el trabajador de la solicitud (`SubjectEmployeeId`). Cada almacén entrega las filas que son suyas, con el id que entra a `ItemsSha256`. En ninguno se entrega:

- quién creó, cambió, otorgó o revocó la fila (`CreatedByUserId`, `UpdatedByUserId`, `GrantedByUserId`, `RevokedByUserId`, `LegalWarningAcceptedByUserId`): es `Audit` (§2) y llega con 33i-1e;
- el tenant ni el id del titular, que nombra el paquete;
- `RowVersion`;
- los cifrados ni los índices ciegos: CURP, RFC y NSS van en claro;
- lo que es de otra persona o de la estructura del tenant.

Los días van como fecha, los instantes en UTC al milisegundo y los ids como id.

| Almacén (categoría) | Filas del titular | Id del registro | Campos | Lo que no se entrega |
|---|---|---|---|---|
| `org.Employee` (`TimeRecord`) | La suya | Su id | `givenNames`, `familyName`, `secondFamilyName`, `displayName`, `curp`, `rfc`, `nss` (descifrados), `age16Date`, `majorityDate`, `overtimeRestricted`, `dataLifecycleState`, `blockedAt`, `dissociatedAt`, `createdAt`, `updatedAt` | Los cifrados, los índices ciegos y el contacto (que es `Account`). |
| `org.Employee` (`Account`) | La suya | Su id | `email`, `phone`, `usesKioskOnly` | — |
| `org.Employment` | Sus relaciones laborales | Id de la fila | `employerId`, `employeeNumber`, `hireDate`, `seniorityDate`, `terminationDate`, `terminationReasonCode`, `isTrustedPosition`, `payPeriodFrequency`, `createdAt`, `updatedAt` | — |
| `org.EmployeeAssignment` | Sus adscripciones | Id de la fila | `workSiteId`, `departmentId`, `position`, `validFrom`, `validTo`, `createdAt`, `updatedAt` | — |
| `org.ManagerAssignment` | Donde ella es la subordinada (`EmployeeId`) | Id de la fila | `managerEmployeeId` (solo el id del jefe), `validFrom`, `validTo`, `createdAt`, `updatedAt` | Las filas donde ella es la jefa: son la adscripción de sus subordinados (`PREGUNTA ABIERTA` 39). |
| `org.ManagerClosure` | Donde ella es la descendiente | `{ancestorEmployeeId}` | `ancestorEmployeeId`, `depth` | Las filas donde ella es la ancestra (pregunta 39). |
| `org.TeamMembership` | Sus pertenencias | `{teamId}/{validFrom}` | `teamId`, `validFrom`, `validTo`, `createdAt`, `updatedAt` | Las pertenencias de los demás. |
| `org.Team` | Los equipos que lidera (`LeaderEmployeeId`) | Id del equipo | `role` (`Leader`) y `status` | El nombre del equipo (`PREGUNTA ABIERTA` 41). |
| `org.WorkSite` | Los centros a su cargo (`ResponsibleEmployeeId`) | Id del centro | `role` (`Responsible`) y `status` | El nombre, el código, la dirección y las coordenadas del centro (pregunta 41). |
| `org.RoleAssignment` | Las del usuario de su cuenta en el tenant (cualquier estado de la membresía) y las del usuario que traiga el sujeto | Id de la fila | `role`, `scopeType`, `scopeId`, `validFrom`, `validTo`, `revokedAt`, `createdAt`, `updatedAt` | Quién otorgó o revocó. |
| `org.PolicyGroupMembership` | Sus grupos de políticas | `{policyGroupId}/{validFrom}` | `policyGroupId`, `validFrom`, `validTo`, `source`, `createdAt`, `updatedAt` | El nombre del grupo. |
| `org.PolicyValue` | Los valores fijados solo para ella (`ScopeType = 'Employee'`) | Id de la fila | `policy`, `key`, `value` (el texto JSON tal cual), `validFrom`, `validTo`, `changeReasonWithheld` (siempre `true`), `createdAt`, `updatedAt` | `ChangeReason`, texto libre de quien configuró el valor (`PREGUNTA ABIERTA` 40). Los valores de los demás niveles son la configuración del tenant. |
| `org.Invitation` (`Account`) | Sus invitaciones | Id de la fila | `channel`, `status`, `sentAt`, `expiresAt`, `activatedAt`, `reminderCount`, `createdAt`, `updatedAt` | El código de activación, ni siquiera su id (`ActivationCodeId`). |

### Retención, supresión y bloqueo: cómo falla cerrado

06 §8 da a `org` la política R-LAB (disociar al terminar la relación laboral más 5 años; la disociación borra solo los datos personales de `org.Employee`) y a la cuenta R-CTA (borrar 90 días después de que termina). La matriz ARCO de 08 §4.10 nunca ordena suprimir `TimeRecord` ni `Account` por resolución: la cancelación es improcedente y se bloquea. Por eso:

| Almacén | `SuppressAsync` (resolución) | `ExpireAsync` (plazo) | `BlockAsync` (resolución) |
|---|---|---|---|
| Relaciones seudónimas de `TimeRecord`: `EmployeeAssignment`, `ManagerAssignment`, `ManagerClosure`, `TeamMembership`, `Team`, `WorkSite`, `RoleAssignment`, `PolicyGroupMembership` | `NotApplicable(LegalObligation)` | `Dissociate`: no toca nada (la fila se conserva); `Block`: falla cerrado (BLK-F2-001); `Delete`: falla cerrado (R-LAB nunca borra) | Solo se registra la resolución |
| `org.Employee` (`TimeRecord`), `org.Employment`, `org.PolicyValue` | `NotApplicable(LegalObligation)` | `Dissociate`: falla cerrado, va por el camino privilegiado (33g-1, PR #48); `Block` y `Delete`: como arriba | Solo se registra la resolución |
| `org.Employee` (`Account`, el contacto) | Falla cerrado (camino privilegiado) | Falla cerrado: `Block` por BLK-F2-001 y lo demás por el camino privilegiado | Solo se registra la resolución |
| `org.Invitation` (`Account`) | Borra las del titular, salvo lo retenido | `Delete` de las personas que elige el job (`OfSubjects`): el mismo código que la supresión; `RecordedBefore`, `Block` y `Dissociate`: fallan cerrado | Solo se registra la resolución |

- **Falla cerrado** es lanzar una excepción con el motivo (la parte que lo cierra, sin datos personales). La tubería revierte toda la operación de la categoría y no escribe ni la bitácora de purga ni la auditoría.
- **`IsHeld()` antes de borrar (D28).** El handler de las invitaciones pregunta al filtro una vez por trabajador con invitaciones, sin días propios (una invitación no tiene días: cualquier periodo de un hold la cubre). Lo retenido sale como `HeldSkipped` y no se toca; lo demás se borra en lotes de 500 dentro de la transacción de la tubería, y un conteo distinto revierte todo.
- **Ninguna tabla append-only o probatoria se suprime por aquí.** `org.PolicyValue` es `ContentImmutable` y solo el camino privilegiado podría disociarla.
- **Consecuencia:** la retención por plazo de `Account` falla entera mientras el contacto de `org.Employee` necesite la disociación (`CK_Employee_Channel` exige quiosco o `Dissociated` sin contacto). Hoy la supresión de las invitaciones solo se alcanza llamando a su handler; la tubería la alcanzará cuando 33g-1 cierre el contacto (`PREGUNTA ABIERTA` 42).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El titular de `org` es el trabajador.** Una solicitud ARCO siempre nombra uno (`SubjectEmployeeId`). Un sujeto dado solo por usuario no encuentra nada en los almacenes del trabajador: una persona sin trabajador no tiene nada ahí. Solo `org.RoleAssignment`, cuyas filas nombran a un usuario, busca además el usuario de la cuenta del trabajador en el tenant, sea cual sea su estado.
- `SUPUESTO:` **Las relaciones de `org` son seudónimas y se conservan** (R-LAB). La disociación borra los datos personales de `org.Employee`; las relaciones quedan con sus ids, así que para ellas `Dissociate` no toca nada y nunca se borran.
- `SUPUESTO:` **El número de empleado identifica al trabajador** (08 §3 D01), así que la disociación de `org.Employment` va por el camino privilegiado con la de `org.Employee` en vez de conservar la fila tal cual (`PREGUNTA ABIERTA` 38).
- `SUPUESTO:` **Bloqueo** (§4, `SUPUESTO` 11). El bloqueo de una resolución ARCO solo registra la resolución (`compl.ArcoCommandRun`, `Block`, 0 elementos); el estado `Blocked` del trabajador lo pone el job de retención de BLK-F2-001 pasada la fase activa, que es un parámetro legal del catálogo. Un bloqueo por plazo falla cerrado hasta entonces (`PREGUNTA ABIERTA` 37).
- `SUPUESTO:` **El contacto va con la cuenta** (R-CTA) y nunca se suprime por resolución. Borrarlo por plazo exige disociar al trabajador, que solo hace el camino privilegiado: falla cerrado.
- `SUPUESTO:` **Las invitaciones se borran por personas, no por antigüedad.** R-CTA cuenta desde que termina la cuenta, no desde la invitación; el job de BLK-F2-001 elige a las personas (`OfSubjects`).
- `SUPUESTO:` **Sin datos de terceros.** Del jefe y del equipo, solo el id; del equipo que lidera y del centro a su cargo, solo el id, su papel y el estado. Las filas de sus subordinados no son suyas. El motivo de un valor de política es texto libre de otra persona y se retiene, y el registro lo dice.
- **Sin registros** en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: PRV-018 y TST-098 esperan las rebanadas que faltan y 33l-1. No se citan ids de criterios de aceptación.

### MINOR de la revisión de #449

1. **La prueba de otro tenant contaba solo en A** (`ArcoAccessExportTests`, `PRV_018_the_request_of_another_tenant_is_neither_asked_for_nor_read_nor_recorded`). `RowsAsync` recibe ahora el tenant y la prueba cuenta, en A y en B, cada uno bajo su RLS:
   - `compl.ArcoCommandRun`;
   - las entradas `ArcoAccessRequested` y `PersonalDataProcessed` de `compl.AuditEntry`;
   - los mensajes `RequestExport` de `outbox.OutboxMessage`, que no tiene RLS, por su `TenantId`.

   Además, B intenta registrar directamente la entrega de la solicitud de A (`RecordDeliveredAsync` en el ámbito de B, con dos categorías) y recibe `ArcoRequestNotFound`. La bitácora de B solo trae `ExportRequested`, el de su exportación forjada. La mutación que deja a `RecordDeliveredAsync` seguir sin la solicitud (como si corriera en B) se detecta: B intenta escribir las ejecuciones y la llave foránea compuesta a `ArcoResolution` (tenant, solicitud, SHA-256) lo impide con una `DbUpdateException` en vez de la negativa. Ninguna fila de B puede persistir: la RLS, el filtro de EF y esa llave lo impiden por separado.
2. **La "carrera" era secuencial.** El comentario de la prueba 1 y de `RecordAgainAsync` dice ahora que registra después de la primera entrega (y la detiene la lectura previa de las ejecuciones). Una prueba nueva, `PRV_018_two_completions_of_one_access_at_the_same_time_deliver_it_once_and_the_loser_ends_refused`, corre dos `CompleteArcoAccessExportCommand` de la misma generación en paralelo, con `READ_COMMITTED_SNAPSHOT` como Azure SQL (05 §11.3). Es determinista: la prueba toma un candado `TABLOCKX` sobre `compl.ArcoCommandRun`, espera a que las dos completaciones esperen ese candado (`sys.dm_exec_requests`) y lo suelta.
   - Antes, la perdedora terminaba en la `DbUpdateException` de `UQ_ArcoCommandRun_Execution`. El job la reintentaba, y el reintento encontraba la exportación completa.
   - Ahora `RecordDeliveredAsync` traduce la violación de esa UQ (2601 o 2627) a `ArcoAccessAlreadyDelivered`, el mismo código que da la lectura previa (§16). La perdedora falla con ese código, su transacción se revierte, el job borra sus propios archivos y el intento de fallar la exportación no toca nada, porque ya la completó la ganadora.
   - La prueba exige una ejecución por categoría, un `rep.ExportFile`, la exportación `Completed` y dos `PersonalDataProcessed` (las de la ganadora).
   - Desde §26, la segunda completación espera el bloqueo de la entrega de la solicitud antes de leer, y la UQ queda como segunda barrera: así se evita el interbloqueo que dejaban las dos inserciones en órdenes opuestos.
3. **`ExecuteArcoMeasureCommand` con `Access` en modo real** escribía una ejecución `Deliver` sin paquete (`AccessAsync` solo cuenta), y la solicitud ya no podía pedir el suyo (`ArcoAccessAlreadyDelivered`). Ahora se rechaza antes de leer nada con 403 `ArcoAccessOnlyByPackage`: el acceso se entrega solo con `RequestArcoAccessCommand` y su exportación. La simulación (`DryRun`) sigue permitida y se registra como tal. La prueba `PRV_018_an_access_is_delivered_only_with_its_package_and_the_pipeline_only_simulates_it` lo comprueba, y después entrega el paquete una vez.

### `PREGUNTA ABIERTA` (continúan las de §16)

37. **El bloqueo ARCO pasada la fase activa.** El `SUPUESTO` 11 de §4 dice que pasada la fase activa se marca `DataLifecycleState = 'Blocked'`. ¿Lo marca la resolución en cuanto se ejecuta, o el job de plazo de BLK-F2-001? (Así: solo se registra la resolución, y un bloqueo por plazo falla cerrado hasta BLK-F2-001. Recomendación: que lo marque BLK-F2-001, que conoce la fase activa por el catálogo legal.)
38. **El número de empleado al disociar.** ¿`retention.usp_DissociateEmployee` borra o sustituye `org.Employment.EmployeeNumber`, o lo conserva como dato laboral? (Así: la disociación de `org.Employment` falla cerrado hasta 33g-1. Recomendación: sustituirlo por un seudónimo dentro del procedimiento firmado.)
39. **Los subordinados del titular.** ¿El acceso de un jefe entrega a quién supervisa (las filas de `ManagerAssignment` y `ManagerClosure` donde es jefe o ancestro)? (Así: no, son la adscripción de otras personas. Recomendación: mantenerlo así; si se quiere, entregar solo cuántos tiene a su cargo.)
40. **El motivo de un valor de política.** ¿Se entrega `PolicyValue.ChangeReason`? (Así: no, `changeReasonWithheld`. Recomendación: mantenerlo así: lo escribió otra persona y puede nombrar a terceros.)
41. **Los nombres del equipo y del centro.** ¿Se entregan el nombre del equipo que lidera y del centro a su cargo, o de su grupo de políticas? (Así: solo el id, el papel y el estado. Recomendación: entregarlos en el PDF de 33i-2 con los catálogos del tenant, no en el registro del titular.)
42. **El contacto al vencer la cuenta.** R-CTA borra la cuenta 90 días después de que termina, pero `CK_Employee_Channel` no deja un trabajador sin contacto fuera del quiosco salvo disociado. ¿Se borra el contacto con R-CTA (y el trabajador pasa a quiosco) o espera la disociación de R-LAB? (Así: falla cerrado, y con él toda la retención por plazo de `Account`. Recomendación: que 33g-1 lo decida con #48.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018 y 08 §4.10 (acceso al registro de jornada y a la cuenta: "Procede"), D56 (un almacén `Handled` entrega por el mismo contrato) | Los trece handlers, `OrganizationAccess`, `PersonalDataInventory` | `ArcoAccessExportTests.PRV_018_the_access_delivers_what_org_holds_of_the_worker_and_nothing_of_their_managers_subordinates_teams_or_tenant_B`; `PRV_018_a_worker_without_anything_in_org_gets_each_of_its_stores_delivered_empty`; `OrganizationAccessTests` (7) |
| Protección de datos de terceros | `OrganizationAccess`, los filtros de cada handler | La prueba de integración 1 (el jefe y el equipo cambiaron; la subordinada, los nombres, el motivo y el código no salen); `OrganizationHandlersTests` (30) |
| 07 §1.3, SEC-003, RLS (nada de otro tenant) | Los filtros de EF y la RLS de `org` | La prueba de integración 1 (un rol del usuario y un valor con el id del titular en B no salen); `OrganizationRetentionTests` (la invitación de B no se toca) |
| D28 (`IsHeld()` antes de suprimir) | `InvitationHandler.EraseAsync`, `LegalHoldFilter` real | `OrganizationRetentionTests.D28_a_legal_hold_keeps_the_invitations_of_its_worker_and_the_deletion_by_term_or_by_resolution_takes_only_the_free_ones` |
| 06 §8 (R-LAB, R-CTA), §4 `SUPUESTO` 11, D56 (falla cerrado lo que no se puede hacer) | `OrganizationStoreHandler`, `BlockByTermPending`, `PrivilegedPathPending` | `OrganizationRetentionTests.What_needs_the_privileged_path_or_the_job_of_BLK_F2_001_fails_closed_through_the_pipeline_and_the_block_of_a_resolution_records_only_it`; `OrganizationHandlersTests` |
| Invariante 9, PRV-002 (sin datos personales en logs) | Los handlers no registran nada | La prueba de integración 1 (los logs, con EF en `Trace`, no traen ids, CURP, NSS, contacto ni nombres) |
| D56 (el gate: un almacén `Handled` exige su handler) | `PersonalDataInventory`, `OrganizationModule` | `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests` (Api.Tests) |
| MINOR de #449 | `ArcoAccessPackages.RecordDeliveredAsync`, `PersonalDataPipeline` | Las tres pruebas de la sección anterior |

### Pruebas

- `tests/Jornada.Modules.Organization.Tests/Retention/OrganizationAccessTests.cs` (7): los campos exactos de cada registro y lo que nunca sale (ids de atribución, el código, el motivo, los cifrados).
- `tests/Jornada.Modules.Organization.Tests/Retention/OrganizationHandlersTests.cs` (30), sin SQL: los trece pares y su rectificación, el bloqueo que no toca nada, un sujeto sin trabajador que no encuentra nada, la supresión `NotApplicable(LegalObligation)` de `TimeRecord` y la matriz de `ExpireAsync` con sus motivos.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Organization.cs` (2), con SQL Server en Testcontainers y el motor real:
  - **Ana con datos en los doce almacenes**: CURP y NSS cifrados como los escribe Organization, contacto, cuenta, su jefe cambió, su equipo cambió (y lidera uno), un centro a su cargo, un rol revocado, un grupo y un valor de política con motivo, su invitación con código. Alrededor: Bruno, sus dos jefes, Eva (a quien supervisa) y lo de cada uno; en B, un rol de su usuario y un valor con su id. El paquete trae 16 elementos (14 de `TimeRecord` y 2 de `Account`), con `complete` falso y los almacenes de los otros módulos pendientes.
  - **Un trabajador sin nada en `org`**: cada almacén de Organization `Delivered` vacío con el digest de `[]`.
- `tests/Jornada.IntegrationTests/OrganizationRetentionTests.cs` (2): el hold real sobre Ana (categoría `Account`) retiene sus invitaciones en la supresión y en el plazo, Bruno pierde las suyas y Carla, en B, no se toca; la retención por plazo de `Account` y la disociación y el bloqueo por plazo de `TimeRecord` fallan cerrado por la tubería sin escribir nada, y el bloqueo de una resolución registra solo la ejecución.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.cs`: los tres MINOR (arriba). La clase tiene ahora 8 pruebas.
- `PersonalDataInventoryTests` y `PersonalDataInventoryGateTests` reflejan las líneas nuevas. En el inventario falso del gate, lo `Handled` fuera de Notifications pasa a pendiente, porque ese host no registra sus handlers.

**Mutaciones**, seis, cada una detectada y revertida (con el md5 del archivo comprobado):

1. `ManagerAssignmentHandler` entrega también las filas donde el titular es el jefe: falla la prueba de integración 1 (17 elementos en vez de 16).
2. `InvitationHandler` ignora el veredicto del hold: falla la prueba de D28 de `OrganizationRetentionTests`.
3. El registro de la invitación lleva `activationCodeId`: falla la prueba de integración 1.
4. Sin el rechazo del acceso real en la tubería: falla la prueba del MINOR 3.
5. Sin la traducción de la UQ en `RecordDeliveredAsync`: falla la prueba de las dos completaciones (la perdedora termina en `DbUpdateException`).
6. `RecordDeliveredAsync` sigue sin la solicitud: falla la prueba de otro tenant (la llave foránea compuesta lo detiene con una `DbUpdateException`).

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.Organization.Tests -c Release --no-build`: 733.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 454.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 235.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 312, con el gate del inventario.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `ArcoAccessExportTests` (8) y `OrganizationRetentionTests` (2): tres corridas seguidas en verde.
  - Las clases que registran Organization o Compliance, cuyas composiciones se validan con `ValidateOnBuild` (los handlers nuevos solo piden servicios que Organization ya usaba: su contexto, `IFieldEncryptor` e `IEmployeeAccounts`): con las dos de arriba, 17 clases y 281 pruebas en verde en una corrida (`AuditTrailTests`, `CorrectionNotificationsTests`, `DailyFactReconciliationTests`, `LegalHoldEndpointsTests`, `LegalHoldQueriesTests`, `MissingPunchEscalationNoticeTests`, `NotificationRetentionTests`, `PersonalDataPipelineTests`, `RiskSignalAdditionTests`, `RoleAssignmentEndpointsTests`, `RoleAssignmentTests`, `ScheduleAssignmentEndpointsTests`, `StructureEndpointsTests`, `TenantDataKeyStoreTests` y `WorkdayEndToEndTests`).
- `dotnet format whitespace --verify-no-changes` sobre los archivos C# tocados, y prettier sobre esta nota.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Acceso ARCO de Organization (33i-1c-1)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD` y `python3 tools/check_banned_packages.py`.

La suite completa de integración no se corrió aquí: necesita más disco del que tiene este entorno. La corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10:** qué entrega el acceso de la relación laboral y de la cuenta, campo por campo (arriba), y lo que retiene de terceros (preguntas 39 a 41).
- **06 §8:** que R-LAB conserva las relaciones seudónimas de `org` y que la disociación de `org.Employment` y `org.PolicyValue` va por `retention.usp_DissociateEmployee` (pregunta 38); cómo convive R-CTA con `CK_Employee_Channel` (pregunta 42).
- **07 API-Privacy-Admin:** el error 403 `ArcoAccessOnlyByPackage` en el catálogo, y que `ArcoAccessAlreadyDelivered` también responde a dos completaciones simultáneas.
- **§4 `SUPUESTO` 11:** quién marca `Blocked` pasada la fase activa (pregunta 37).

### Rollback

Revertir el commit. Sin migraciones, no queda nada en el esquema.

- Las trece líneas del inventario vuelven a `HandlerPending 33i-1`. Un paquete que se genere después nombra esos almacenes como pendientes; uno ya entregado se queda como su historia.
- Ningún handler de Organization borró nada fuera de las pruebas: la tubería solo alcanza las invitaciones cuando 33g-1 cierre el contacto, y ningún job de retención corre en producción.
- Sin el MINOR 3, una ejecución real de `Access` por la tubería vuelve a ser posible; sin el MINOR 2, la perdedora de dos completaciones vuelve a reintentarse hasta encontrar la exportación completa.

## 18. Acceso ARCO de Scheduling (parte 33i-1c-2)

Es la segunda mitad de la rebanada 33i-1c del punto 14 del plan (§17): Scheduling. Construye dos cosas:

- los cuatro handlers completos de los cuatro almacenes de Scheduling, todos de `TimeRecord` (`sched.ScheduleAssignment`, `sched.HybridPattern`, `sched.WorkModeAssignment` y `sched.ShiftOverride`), cada uno con su acceso (`AccessAsync` y `DeliverAsync`) y todas las operaciones de `IRetentionHandler`;
- sus cuatro líneas del inventario, de `HandlerPending 33i-1` a `Handled`.

No tiene migraciones, endpoints, cambios al OpenAPI, tablas ni paquetes nuevos. `db/security/table-classes.json` no cambia. Scheduling referencia ahora `Compliance.Contracts`, solo su parte `Retention`, que la lista blanca de 05 §3.4 ya permitía; los `packages.lock.json` solo cambian por esa referencia de proyecto.

**Por qué la rebanada tiene sentido aunque Scheduling no borre nada.** Lo central es el acceso (PRV-018; 08 §4.10: "Procede"): el horario, la modalidad y los cambios de turno pactados son parte del registro de jornada del titular. Ninguna medida de retención de Scheduling borra hoy: la supresión no procede (la ley conserva el registro), la disociación conserva las filas seudónimas y lo que identifica a la persona en dos almacenes (`TeleworkAgreementRef` y el motivo de un cambio de turno) va por el camino privilegiado de 33g-1, que no se construye aquí. Esos dos casos fallan cerrado, como el número de empleado en 33i-1c-1.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Base de los almacenes | `Scheduling/Retention/SchedulingStoreHandler.cs` | Lo común: el acceso del titular en el ámbito del tenant de la operación, la rectificación por edición auditada (`ByAuditedEdit`), el bloqueo ARCO que solo registra la resolución, la supresión que no procede y, por omisión, la retención de una fila seudónima de `TimeRecord` (abajo). |
| Qué se entrega de cada fila | `Scheduling/Retention/SchedulingAccess.cs` | Un `PersonalDataRecord` por fila del titular, campo por campo (abajo). |
| Los cuatro handlers | `Scheduling/Retention/SchedulingHandlers.cs` | Uno por almacén. Se registran como `IPersonalDataHandler` en `SchedulingModule`; los hosts de la API y del Worker ya componen Scheduling. Solo piden el contexto del módulo. |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | Las cuatro líneas de `TimeRecord` pasan a `Handled`. |
| El mundo de prueba del acceso | `tests/Jornada.IntegrationTests/ArcoAccessExportTests.cs` | Compone ahora Scheduling con su esquema: con sus almacenes `Handled`, un acceso de `TimeRecord` sin su handler registrado falla cerrado (§16). |

### Qué entrega cada almacén

El titular es el trabajador de la solicitud (`SubjectEmployeeId`). Cada almacén entrega las filas que lo nombran a él solo, con el id de la fila, que es el que entra a `ItemsSha256`. En ninguno se entrega:

- quién creó, cambió o aprobó la fila (`CreatedByUserId`, `UpdatedByUserId`, `ApprovedByUserId`): es `Audit` (§2) y llega con 33i-1e;
- el tenant, el nivel ni el id del titular (`TargetType` y `TargetId`, `OwnerType` y `OwnerId`, `EmployeeId`), que nombra el paquete;
- `RowVersion`;
- el nombre ni el contenido de las plantillas, rotaciones, distribuciones y calendarios que la fila cita: van solo por id.

Los días van como fecha, los instantes en UTC al milisegundo, los ids como id y el JSON como su texto tal cual.

| Almacén | Filas del titular | Campos | Lo que no se entrega |
|---|---|---|---|
| `sched.ScheduleAssignment` | Los horarios asignados a él solo (`TargetType = 'Employee'` y su id en `TargetId`) | `workScheduleId`, `shiftRotationId`, `crewCode`, `workWeekDistributionId`, `validFrom`, `validTo`, `createdAt`, `updatedAt` | Las asignaciones de los niveles a los que pertenece (grupo de políticas, equipo, centro, razón social o tenant): son la configuración del tenant, compartida (`PREGUNTA ABIERTA` 43). |
| `sched.HybridPattern` | Sus calendarios híbridos (`OwnerType = 'Employee'`) | `weekPattern` (el texto JSON), `validFrom`, `validTo`, `createdAt`, `updatedAt` | El calendario de su equipo: su modalidad lo nombra solo por id (pregunta 43). |
| `sched.WorkModeAssignment` | Sus modalidades (`EmployeeId`) | `workMode`, `hybridPatternId`, `teleworkAgreementRef`, `validFrom`, `validTo`, `createdAt`, `updatedAt` | — |
| `sched.ShiftOverride` | Sus cambios de turno por fecha (`EmployeeId`) | `workdayDate`, `definition` (el texto JSON: `"Rest"` o el día de una versión de plantilla), `isHolidayWorkDesignation`, `reasonWithheld` (verdadero solo cuando hay motivo), `createdAt`, `updatedAt` | `Reason`, texto libre de quien cambió el turno (`PREGUNTA ABIERTA` 44), y `ApprovedByUserId`. |

### Retención, supresión y bloqueo: cómo falla cerrado

06 §8 da al registro de jornada, y con él a los horarios (§2), la política R-LAB (disociar al terminar la relación laboral más 5 años). El `SUPUESTO` de §2 dice que la disociación conserva las filas seudónimas y borra `TeleworkAgreementRef`, que puede identificar a la persona. La matriz ARCO de 08 §4.10 nunca ordena suprimir `TimeRecord` por resolución: la cancelación es improcedente y se bloquea. Por eso:

| Almacén | `SuppressAsync` (resolución) | `ExpireAsync` (plazo) | `BlockAsync` (resolución) |
|---|---|---|---|
| `ScheduleAssignment`, `HybridPattern` | `NotApplicable(LegalObligation)` | `Dissociate`: no toca nada (la fila seudónima se conserva); `Block`: falla cerrado (BLK-F2-001); `Delete`: falla cerrado (R-LAB nunca borra) | Solo se registra la resolución |
| `WorkModeAssignment` | `NotApplicable(LegalObligation)` | `Dissociate`: falla cerrado. `TeleworkAgreementRef` solo lo borra el camino privilegiado (33g-1, PR #48): la fila es `ContentImmutable` y esa columna no es de las mutables. `Block` y `Delete`: como arriba | Solo se registra la resolución |
| `ShiftOverride` | `NotApplicable(LegalObligation)` | `Dissociate`: falla cerrado. El motivo es la nota con datos del trabajador que la disociación de 06 §8 borra con `retention.usp_DissociateEmployee` (`PREGUNTA ABIERTA` 46). `Block` y `Delete`: como arriba | Solo se registra la resolución |

- **Falla cerrado** es lanzar una excepción con el motivo (la parte que lo cierra, sin datos personales). La tubería revierte toda la operación de la categoría y no escribe ni la bitácora de purga ni la auditoría.
- **`IsHeld()` antes de borrar (D28).** Ningún handler de Scheduling borra por la aplicación, así que ninguno pregunta al filtro: no hay nada que retener. La prueba con un hold activo sobre el titular lo comprueba: la supresión, el bloqueo y la retención por plazo no tocan ninguna fila de `sched` (cada columna, con su `RowVersion`, en A y en B) y el filtro no se consulta ni una vez. Cuando 33g-1 borre `TeleworkAgreementRef` y el motivo, deberá preguntar antes, como el handler de las invitaciones (§17).
- **Ninguna tabla probatoria se toca.** `ScheduleAssignment` y `WorkModeAssignment` son `ContentImmutable`; `HybridPattern` y `ShiftOverride` son configuración `Mutable` (06 §5.1). Ninguna se borra.
- **Consecuencia:** la disociación por plazo de `TimeRecord` ya fallaba cerrado por `org.Employee` (§17); ahora también por estos dos almacenes. El comportamiento de la tubería no cambia.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El titular de `sched` es el trabajador.** Ninguna fila de `sched` nombra a un usuario salvo como autor de un acto (`Audit`), así que un sujeto dado solo por usuario no encuentra nada y no se lee nada.
- `SUPUESTO:` **Solo las filas que nombran al titular** (§2). Las asignaciones de los niveles a los que pertenece y el calendario de su equipo son la configuración del tenant, compartida con todos en ese nivel, como el nombre de un equipo en §17. El horario efectivo de cada día (RN-040) es un cálculo, no un registro, y no se entrega aquí (pregunta 43).
- `SUPUESTO:` **`TeleworkAgreementRef` se entrega.** Es la referencia del convenio de teletrabajo del propio titular (art. 330-B), no de un tercero.
- `SUPUESTO:` **El motivo de un cambio de turno se retiene.** Es texto libre de quien cambió el turno, puede nombrar a otra persona (un cambio con un compañero) o hablar de la salud del trabajador, y la auditoría de Scheduling ya lo trata como dato personal (`PA-F2-003-13` y `SUPUESTO` 35 de BLK-F2-003). `reasonWithheld` es verdadero solo cuando hay motivo; en `org.PolicyValue`, `changeReasonWithheld` siempre lo es porque el motivo es obligatorio.
- `SUPUESTO:` **El día de un cambio de turno va como su texto JSON**, la forma canónica de la parte 3f de BLK-F2-003: el id de una versión de plantilla y el día, no el contenido de esa versión.
- `SUPUESTO:` **Rectificación por edición auditada.** RH rectifica un horario, una modalidad o un calendario asignando otro, o terminando o cambiando el vigente, por las pantallas de BLK-F1-004 y BLK-F2-003, cada acto en la bitácora; las filas `ContentImmutable` originales se conservan. Un cambio de turno todavía no tiene edición (`PA-F2-003-5`; `PREGUNTA ABIERTA` 45).
- `SUPUESTO:` **Bloqueo** (§4, `SUPUESTO` 11), como en §17: el bloqueo de una resolución ARCO solo registra la resolución, y un bloqueo por plazo falla cerrado hasta BLK-F2-001 (`PREGUNTA ABIERTA` 37).
- **Sin registros** en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: PRV-018 y TST-098 esperan las rebanadas que faltan y 33l-1. No se citan ids de criterios de aceptación.

### `PREGUNTA ABIERTA` (continúan las de §17)

43. **El horario de los niveles del titular.** ¿El acceso entrega el horario que le aplica por su grupo de políticas, equipo, centro, razón social o tenant, o su horario efectivo por día (RN-040)? (Así: no; solo las filas que lo nombran, y de lo demás solo los ids que esas filas citan. Recomendación: que el PDF de 33i-2 añada el horario efectivo de cada día del periodo, calculado con RN-040, como explicación y no como registro del titular.)
44. **El motivo de un cambio de turno.** ¿Se entrega `ShiftOverride.Reason`? (Así: no, `reasonWithheld`. Recomendación: si `PA-F2-003-13` lo vuelve un catálogo, entregar el código; mientras sea texto libre, retenerlo.)
45. **La rectificación de un cambio de turno.** Un cambio de turno no se edita ni se deshace (`PA-F2-003-5`), y hay uno por trabajador y día. ¿Cómo lo rectifica RH? (Así: se declara edición auditada, como los demás, y no tiene pantalla todavía. Recomendación: resolverlo con `PA-F2-003-5`.)
46. **La disociación del convenio y del motivo.** ¿Borra `TeleworkAgreementRef` y `ShiftOverride.Reason` el procedimiento firmado `retention.usp_DissociateEmployee` o la aplicación? `WorkModeAssignment` es `ContentImmutable` y esa columna no es mutable; `ShiftOverride` es `Mutable`, pero la disociación de R-LAB es un solo acto. (Así: las dos fallan cerrado hasta 33g-1. Recomendación: que 33g-1 las incluya en el procedimiento firmado, con `IsHeld()` antes, y que 06 §8 nombre el motivo como nota del trabajador.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018 y 08 §4.10 (acceso al registro de jornada: "Procede"), D56 (un almacén `Handled` entrega por el mismo contrato) | Los cuatro handlers, `SchedulingAccess`, `PersonalDataInventory` | `ArcoAccessExportTests.PRV_018_the_access_delivers_what_sched_holds_of_the_worker_and_nothing_of_her_teams_managers_colleagues_or_tenant_B`; `PRV_018_a_worker_without_anything_in_sched_gets_each_of_its_stores_delivered_empty`; `SchedulingAccessTests` (4) |
| Protección de datos de terceros | `SchedulingAccess`, los filtros de cada handler | La prueba de integración 1 (la jefa y el equipo cambiaron; los horarios de los niveles, de la jefa, de la subordinada y de un compañero, los nombres, el motivo y quién aprobó no salen); `SchedulingHandlersTests` (15) |
| 07 §1.3, SEC-003, RLS (nada de otro tenant) | Los filtros de EF y la RLS de `sched` | La prueba de integración 1 (una fila de cada tabla con el id del titular en B no sale); `SchedulingRetentionTests` (las filas de B no cambian) |
| D28 (`IsHeld()` antes de suprimir) | `SchedulingStoreHandler`: nada se borra, nada se pregunta | `SchedulingRetentionTests.D28_under_a_legal_hold_a_resolution_on_the_worker_erases_nothing_of_sched_and_asks_no_hold_since_nothing_of_it_is_erased` |
| 06 §8 (R-LAB), §4 `SUPUESTO` 11, D56 (falla cerrado lo que no se puede hacer) | `SchedulingStoreHandler.ExpireAsync`, `BlockByTermPending`, `PrivilegedPathPending` | `SchedulingRetentionTests.D28_under_a_legal_hold_the_retention_by_term_dissociates_the_pseudonymous_rows_as_they_are_and_fails_closed_on_the_rest`; `SchedulingHandlersTests` |
| Invariante 9, PRV-002 (sin datos personales en logs) | Los handlers no registran nada | La prueba de integración 1 (los logs, con EF en `Trace`, no traen el id del titular, su convenio, su calendario ni el motivo) |
| D56 (el gate: un almacén `Handled` exige su handler) | `PersonalDataInventory`, `SchedulingModule` | `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests` (Api.Tests) |

### Pruebas

- `tests/Jornada.Modules.Scheduling.Tests/Retention/SchedulingAccessTests.cs` (4): los campos exactos de cada registro y lo que nunca sale (quién escribió o aprobó la fila, el motivo, el titular y el tenant).
- `tests/Jornada.Modules.Scheduling.Tests/Retention/SchedulingHandlersTests.cs` (15), sin SQL: los cuatro pares y su rectificación, el bloqueo que no toca nada, un sujeto sin trabajador que no encuentra nada (y no lee), un trabajador que sí se lee de la base, la supresión `NotApplicable(LegalObligation)` sin preguntar al filtro y la matriz de `ExpireAsync` con sus motivos, por personas y por fecha.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Scheduling.cs` (2), con SQL Server en Testcontainers y el motor real, sobre el mundo de Organization de §17:
  - **Ana con datos en los cuatro almacenes**: la plantilla que tuvo con la distribución de su semana y la rotación que tiene con su cuadrilla, su calendario híbrido, dos modalidades (presencial y luego híbrida con el calendario de su equipo y su convenio) y dos cambios de turno (uno con un motivo que nombra a Bruno, aprobado por RH; un descanso sin motivo). Su jefa y su equipo cambiaron. Alrededor: los horarios de sus dos equipos, de Mérida, de su grupo de políticas y del tenant; los de Diana (su jefa), Eva (a quien supervisa) y Bruno; el calendario de su equipo y el de Bruno. En B, una fila de cada tabla con su id. El paquete trae 21 elementos de `TimeRecord` (14 de `org` y 7 de `sched`).
  - **Un trabajador sin nada en `sched`** (Carlos, el jefe que tuvo Ana): cada almacén de Scheduling `Delivered` vacío con el digest de `[]`.
- `tests/Jornada.IntegrationTests/SchedulingRetentionTests.cs` (2), con un hold activo sobre el registro de jornada de Ana y el filtro real: la supresión no procede para Ana ni para Bruno y no pregunta; el bloqueo de una resolución registra solo la ejecución; por plazo, la disociación conserva tal cual las asignaciones y los calendarios y falla cerrado en las modalidades y los cambios de turno, el bloqueo y el borrado fallan cerrado, y por la tubería la categoría falla sin escribir nada. Ninguna fila de `sched` cambia, en A ni en B.
- `ArcoAccessExportTests.cs` compone Scheduling, y la prueba de Organization acepta los almacenes de `sched` como `Delivered` (vacíos en su mundo). La clase tiene ahora 10 pruebas.
- `PersonalDataInventoryTests` refleja las líneas nuevas.

**Mutaciones**, siete, cada una detectada y revertida (con el md5 del archivo comprobado):

1. `ScheduleAssignmentHandler` sin el filtro del trabajador (todas las asignaciones `Employee`): fallan las dos pruebas de integración del acceso de `sched`.
2. El registro del cambio de turno lleva el texto del motivo: fallan `SchedulingAccessTests` y la prueba de integración 1.
3. La disociación de `WorkModeAssignment` deja de fallar cerrado: fallan `SchedulingHandlersTests` y la prueba de plazo de `SchedulingRetentionTests`.
4. La supresión dice que procede (`Of([])` en vez de `NotApplicable`): fallan `SchedulingHandlersTests` y la prueba de resolución de `SchedulingRetentionTests`.
5. El inventario vuelve a `HandlerPending 33i-1`: fallan `PersonalDataInventoryTests` y el gate de Api.Tests.
6. Sin registrar `ShiftOverrideHandler`: fallan el gate y las cuatro pruebas de acceso de `TimeRecord` (las de Organization y las de Scheduling), porque el paquete falla cerrado.
7. `HybridPatternHandler` sin el filtro del dueño: fallan las dos pruebas de integración del acceso de `sched`.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.Scheduling.Tests -c Release --no-build`: 655.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 454.
- `dotnet test --project tests/Jornada.Modules.Organization.Tests -c Release --no-build`: 733.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 235.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 312, con el gate del inventario.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `ArcoAccessExportTests` (10) y `SchedulingRetentionTests` (2): tres corridas seguidas en verde.
  - Las clases que registran Organization, Scheduling o Compliance, cuyas composiciones se validan con `ValidateOnBuild` (los handlers nuevos solo piden el contexto de Scheduling): con las dos de arriba, 22 clases y 319 pruebas en verde en una corrida (`ArcoSchemaTests`, `AuditTrailTests`, `CorrectionNotificationsTests`, `DailyFactReconciliationTests`, `LegalHoldEndpointsTests`, `LegalHoldQueriesTests`, `MissingPunchEscalationNoticeTests`, `NotificationRetentionTests`, `OrganizationRetentionTests`, `PersonalDataPipelineTests`, `RetentionSchemaTests`, `RiskSignalAdditionTests`, `RoleAssignmentEndpointsTests`, `RoleAssignmentTests`, `ScheduleAssignmentEndpointsTests`, `ShiftOverrideEndpointsTests`, `StructureEndpointsTests`, `TenantDataKeyStoreTests`, `WorkModeEndpointsTests` y `WorkdayEndToEndTests`).
- `dotnet format whitespace --verify-no-changes` sobre los archivos C# tocados, y prettier sobre esta nota.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Acceso ARCO de Scheduling (33i-1c-2)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD` y `python3 tools/check_banned_packages.py`.

La suite completa de integración no se corrió aquí: necesita más disco del que tiene este entorno. La corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10:** qué entrega el acceso del horario, la modalidad y los cambios de turno, campo por campo (arriba), y lo que retiene (preguntas 43 y 44).
- **06 §8:** que R-LAB conserva las filas seudónimas de `sched` y que la disociación borra `TeleworkAgreementRef` y el motivo de un cambio de turno con `retention.usp_DissociateEmployee` (pregunta 46); el inventario nombra el motivo como nota del trabajador.
- **BLK-F2-003 (`PA-F2-003-5` y `PA-F2-003-13`):** la rectificación de un cambio de turno y la forma del motivo (preguntas 44 y 45).

### Rollback

Revertir el commit. Sin migraciones, no queda nada en el esquema.

- Las cuatro líneas del inventario vuelven a `HandlerPending 33i-1`. Un paquete que se genere después nombra esos almacenes como pendientes; uno ya entregado se queda como su historia.
- Ningún handler de Scheduling borra nada: no hay datos que restaurar.

## 19. Acceso ARCO de Attendance y Reporting (parte 33i-1d-1)

Es la rebanada 33i-1d del punto 14 del plan, partida en dos: sus seis almacenes de cuatro módulos pasaban claramente de las 1 500 líneas por PR (solo esta mitad, con sus pruebas, ya ronda esa cifra). Esta parte es **33i-1d-1**, Attendance y Reporting. **33i-1d-2** se queda con `integ.LedgerEntry`, `integ.ChainHead` y `notif.MissingPunchEscalationNotice`, cuyas tres líneas siguen `HandlerPending 33i-1` (`PREGUNTA ABIERTA` 47). Desde §23, 33i-1d-2 se parte en 33i-1d-2a (el aviso, ya `Handled`) y 33i-1d-2b (Integrity, cuyas dos líneas siguen pendientes). Trae además el MINOR de la revisión de #452.

Construye dos cosas:

- los tres handlers completos de los tres almacenes de lo derivado del registro, todos de `TimeRecord` (`att.WorkdayRecord`, `att.MissingPunch` y `rep.DailyEmployeeFact`), cada uno con su acceso (`AccessAsync` y `DeliverAsync`) y todas las operaciones de `IRetentionHandler`;
- sus tres líneas del inventario, de `HandlerPending 33i-1` a `Handled`.

No tiene migraciones, endpoints, cambios al OpenAPI, tablas ni paquetes nuevos. `db/security/table-classes.json` no cambia. Attendance y Reporting ya referenciaban `Compliance.Contracts` (la lista blanca de 05 §3.4 da a Reporting solo su parte `Retention`), así que ningún `packages.lock.json` cambia.

**Por qué la rebanada tiene sentido aunque no borre nada.** Las tres tablas son proyecciones (06 §5.1, RN-223): el recálculo las reconstruye desde los marcajes vigentes, el horario y los valores de cada fecha, y no tienen valor probatorio propio (06 §3.7 y §3.11). 08 §4.10 dice que el acceso procede, también para los agregados ("como parte del acceso"), y que siguen al dato de origen. La ley conserva el registro de jornada, así que ninguna medida de retención de estos almacenes borra hoy.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Base de los almacenes de `att` | `Attendance/Retention/AttendanceStoreHandler.cs` | Lo común: el acceso del titular en el ámbito del tenant de la operación, la rectificación por evento de corrección (`ByCorrectionEvent`), el bloqueo ARCO que solo registra la resolución, la supresión que no procede y la retención por plazo (abajo). |
| Qué se entrega de cada fila de `att` | `Attendance/Retention/AttendanceAccess.cs` | Un `PersonalDataRecord` por fila del titular, campo por campo (abajo). |
| Los dos handlers de `att` | `Attendance/Retention/AttendanceHandlers.cs` | `WorkdayRecordHandler` y `MissingPunchHandler`. Se registran como `IPersonalDataHandler` en `AttendanceModule`. Solo piden el contexto del módulo. |
| El handler de `rep` | `Reporting/Retention/DailyEmployeeFactHandler.cs`, `ReportingAccess.cs` | El mismo contrato sobre los hechos diarios. Se registra en `ReportingModule` y solo pide el contexto del módulo. |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | Las tres líneas de `TimeRecord` pasan a `Handled`. |
| El mundo de prueba del acceso | `tests/Jornada.IntegrationTests/ArcoAccessExportTests.cs` | Compone ahora Attendance con su esquema: con sus almacenes `Handled`, un acceso de `TimeRecord` sin sus handlers registrados falla cerrado (§16). La prueba de Organization acepta los tres almacenes como `Delivered` (vacíos en su mundo). |
| MINOR de #452 | `SchedulingHandlersTests.cs`, `OrganizationHandlersTests.cs` | Abajo. |

Los hosts de la API y del Worker ya componen Attendance y Reporting, así que el gate de D56 encuentra los tres handlers sin otro cambio.

### Qué entrega cada almacén

El titular es el trabajador de la solicitud (`SubjectEmployeeId`). Cada almacén entrega las filas de su `EmployeeId`, con un id que entra a `ItemsSha256`. En ninguno se entrega:

- el tenant ni el id del titular, que nombra el paquete;
- `RowVersion`;
- quién creó o cambió un faltante (`CreatedByUserId`, `UpdatedByUserId`): es `Audit` (§2) y llega con 33i-1e;
- el nombre de la razón social, el centro, el departamento, el periodo de pago, la versión del horario, el convenio o la plantilla que la fila cita: van solo por id, como en §17.

Los días van como fecha, los instantes en UTC al milisegundo, los minutos, conteos y versiones como entero, las banderas como booleano, los ids como id y el JSON como su texto tal cual. Una columna de un bloque posterior que la fila no tiene va como nulo ("sin dato", S18).

| Almacén | Filas del titular | Id del registro | Campos | Lo que no se entrega |
|---|---|---|---|---|
| `att.WorkdayRecord` | Sus jornadas calculadas, la doble jornada incluida | `{fecha}/{ordinal}` (`2026-09-16/2`) | Las 56 columnas restantes, con su nombre en camelCase y sin el sufijo `Utc` ni `Json`: la fecha y el ordinal; la estructura por id; la zona, la modalidad y el tipo de día; la clasificación; los instantes esperados y reales; todos los minutos; las banderas de RN-031; `segments`, `calendarSplit` y `policyVersions` como texto JSON; y lo que la calculó (`calculationVersion`, `ruleSetVersion`, `revision`, `lastRecalcReason`, `calculatedAt`) | — |
| `att.MissingPunch` | Sus faltantes, abiertos o resueltos | Id de la fila | `workdayDate`, `missingType`, `detectedAt`, `status`, `escalatedAt`, `occurrenceId`, `createdAt`, `updatedAt` | Quién lo creó o cambió. El aviso de su escalamiento (`notif.MissingPunchEscalationNotice`) es de 33i-1d-2a (§23). |
| `rep.DailyEmployeeFact` | Sus días, uno por fecha | `{fecha}` (`2026-09-16`) | Las 47 columnas restantes: la versión del hecho y lo que lo calculó; la estructura por id; `managerEmployeeId`, solo el id del jefe del día; el calendario y el horario esperado; la postura ante el convenio; los minutos, las banderas y los conteos de jornadas, faltantes y marcajes | Los hechos de otras personas que la nombran como jefa. |

`segments` trae solo los marcajes del titular, por id, con su tipo, instante y estado, y los descansos, alertas y anomalías de su jornada. `policyVersions` trae las políticas del tenant y los parámetros legales con que se calculó (RN-222). Ninguno trae datos de otra persona. El hecho diario no tiene nombre, coordenadas, IP, foto, texto libre, diagnóstico ni folio (04 §2.2 y §8.1).

### Retención, supresión y bloqueo: cómo falla cerrado

06 §8 da al registro de jornada, y con él a lo que se deriva de él, la política R-LAB (activo más un año, bloqueado hasta cinco, y disociar: se borran los datos personales del trabajador y las filas seudónimas quedan). 08 §4.10 dice para los agregados: se recalculan tras una corrección, y se recalculan o disocian al suprimir lo que los origina, con el fundamento del dato de origen. La matriz ARCO nunca ordena suprimir `TimeRecord` por resolución: la cancelación es improcedente y se bloquea. Por eso los tres almacenes responden igual:

| `SuppressAsync` (resolución) | `ExpireAsync` (plazo) | `BlockAsync` (resolución) |
|---|---|---|
| `NotApplicable(LegalObligation)` | `Dissociate`: no toca nada (la fila seudónima se conserva); `Block`: falla cerrado (BLK-F2-001); `Delete`: falla cerrado (R-LAB nunca borra) | Solo se registra la resolución |

- **Falla cerrado** es lanzar una excepción con el motivo (la parte que lo cierra, sin datos personales). La tubería revierte toda la operación de la categoría y no escribe ni la bitácora de purga ni la auditoría.
- **`IsHeld()` antes de borrar (D28).** Ningún handler de esta parte borra, así que ninguno pregunta al filtro. La prueba con un hold activo sobre el titular lo comprueba: la supresión, el bloqueo y la retención por plazo no tocan ninguna fila de las tres tablas (cada columna, con su `RowVersion`, en A y en B), el filtro no se consulta ni una vez, y el acceso sigue entregando lo que el hold conserva.
- **Ninguna tabla probatoria se toca.** Las tres son `Projection`. La cadena de hashes, el anclaje y `jornada-verify` no cambian: Integrity no se toca en esta parte.
- **Consecuencia:** la disociación por plazo de `TimeRecord` sigue fallando cerrado por `org.Employee` (§17) y por dos almacenes de `sched` (§18). El comportamiento de la tubería no cambia.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Partición.** 33i-1d se parte en 33i-1d-1 (Attendance y Reporting, PR #454) y 33i-1d-2 (Integrity y el aviso escalado de Notifications), como lo prevé el encargo cuando no cabe en un PR. Desde §23, 33i-1d-2 se parte en 33i-1d-2a (el aviso) y 33i-1d-2b (Integrity).
- `SUPUESTO:` **La categoría de lo derivado es la de su origen**, `TimeRecord` (08 §4.10: "Igual que el dato de origen"). El titular es el trabajador: ninguna fila de estas tablas nombra a un usuario salvo como autor de un acto (`Audit`), así que un sujeto dado solo por usuario no encuentra nada y no se lee nada.
- `SUPUESTO:` **Solo las filas del titular** (por su `EmployeeId`). Los hechos de las personas que supervisa lo nombran como jefe (`ManagerEmployeeId`), pero son de ellas y no se entregan.
- `SUPUESTO:` **Toda la fila, tal como se guarda.** El acceso de lo derivado entrega cada columna, también los valores con que se calculó (`policyVersions`), porque explican el registro del titular y no son datos de otra persona (`PREGUNTA ABIERTA` 48).
- `SUPUESTO:` **Rectificación por evento de corrección.** El registro solo se rectifica con un evento de corrección que el trabajador acepta o rechaza (D14, PRV-019), y lo derivado se recalcula después (BLK-F1-017 parte 17c). Nadie edita una fila de estas tablas a mano. Por eso declaran `ByCorrectionEvent`, la medida `ProposeCorrection` de la matriz para `TimeRecord`, y no `ByAuditedEdit` como `org` y `sched`.
- `SUPUESTO:` **La disociación conserva lo derivado tal cual.** Las filas solo tienen ids, minutos y banderas, y los datos que identifican al trabajador se borran en `org.Employee` (§17). Recalcularlas o archivarlas al disociar (06 §8: "quedan, o se archivan") es de BLK-F2-001 o del archivado de RNF-031 (`PREGUNTA ABIERTA` 49).
- `SUPUESTO:` **Bloqueo** (§4, `SUPUESTO` 11), como en §17 y §18: el bloqueo de una resolución ARCO solo registra la resolución, y un bloqueo por plazo falla cerrado hasta BLK-F2-001 (`PREGUNTA ABIERTA` 37).
- **Sin registros** en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: PRV-018 y TST-098 esperan las rebanadas que faltan y 33l-1. No se citan ids de criterios de aceptación.

### MINOR de la revisión de #452

**La prueba del tenant de los handlers pasaba sin el ámbito.** `SchedulingHandlersTests.PRV_018_a_worker_is_read_from_the_store_under_the_tenant_of_the_request` usaba un contexto sin tenant y solo exigía una excepción cualquiera: pasaba aunque el handler no abriera `TenantScope.Begin`. `OrganizationHandlersTests` tenía el mismo hueco, y ni siquiera tenía la prueba del trabajador.

Ahora el contexto de las pruebas de handlers (Scheduling, Organization, Attendance y Reporting) se construye como en los hosts:

- un `ITenantContext` que lee `TenantScope.Current`, como `AmbientTenantContext`;
- una sonda (`DbConnectionInterceptor`) que anota el tenant del flujo donde el contexto abriría su conexión y se detiene ahí, sin llegar a ningún servidor.

Cada prueba exige que la lectura de un trabajador llegue a la conexión bajo el tenant de la solicitud. Con un ámbito de otro tenant abierto alrededor de la llamada, exige `InvalidOperationException` con "another tenant" y que no se lea nada. La prueba de un sujeto sin trabajador exige además que no se lea nada.

En Organization, la prueba nueva recorre los trece pares (con un sujeto con trabajador y usuario, para que `RoleAssignment` lea por usuario). Otra prueba nueva hace lo mismo con la supresión y el plazo de las invitaciones, que abren su propio ámbito: lo que hay que leer antes de borrar se lee bajo el tenant de la operación, y con otro tenant abierto no se lee, ni se pregunta, ni se borra nada.

### `PREGUNTA ABIERTA` (continúan las de §18)

47. **Integrity y la parte de retención de `Compliance.Contracts`.** Los handlers de `integ.LedgerEntry` e `integ.ChainHead` vivirían en Integrity, que solo referencia SharedKernel. 05 §3.4 dice dos cosas: que la parte de retención es "consumible por todos" para los `IRetentionHandler` de cada módulo, y que "Integrity no depende de ningún módulo de negocio". La lista blanca de las pruebas de arquitectura codifica la segunda (Integrity: solo SharedKernel). ¿Puede Integrity referenciar `Compliance.Contracts.Retention`? (Así: 33i-1d-2b espera; sus dos líneas siguen `HandlerPending 33i-1`, y un acceso de `TimeRecord` las nombra pendientes, nunca "sin datos". El aviso escalado salió de esta espera en 33i-1d-2a, §23. Recomendación: abrir en la lista blanca un puerto `Integrity → Compliance` solo con la parte de retención, como el de Reporting, con un ADR corto y la revisión de los CODEOWNERS de Integrity. La alternativa, un handler en Compliance que lea la cadena con el puerto `IIntegrityLedger`, rompe la regla R10 de que cada handler lee con el contexto de su módulo.)
48. **Los valores del cálculo en el acceso.** ¿Se entrega `policyVersions` (las políticas del tenant y los parámetros legales con que se calculó la jornada), o basta `ruleSetVersion`? (Así: se entrega todo, como texto JSON. Recomendación: mantenerlo; el PDF de 33i-2 puede explicarlo en vez de repetirlo por jornada.)
49. **Lo derivado al disociar.** Al disociar al trabajador por R-LAB, ¿las jornadas calculadas, los faltantes y los hechos diarios se conservan tal cual, se recalculan o se archivan? (Así: se conservan tal cual. Recomendación: conservarlos mientras solo tengan ids, y que BLK-F2-001 o el archivado de RNF-031 decidan si se archivan.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018 y 08 §4.10 (acceso al registro de jornada y a los agregados: "Procede"), D56 (un almacén `Handled` entrega por el mismo contrato) | Los tres handlers, `AttendanceAccess`, `ReportingAccess`, `PersonalDataInventory` | `ArcoAccessExportTests.PRV_018_the_access_delivers_what_att_and_rep_derive_of_the_worker_and_nothing_of_her_colleague_the_worker_she_manages_or_tenant_B`; `PRV_018_a_worker_without_anything_in_att_or_rep_gets_each_of_their_stores_delivered_empty`; `AttendanceAccessTests` (2), `ReportingAccessTests` (2) |
| Protección de datos de terceros | `AttendanceAccess`, `ReportingAccess`, el filtro por `EmployeeId` | La prueba de integración 1 (las filas de Bruno, el hecho de Eva que la nombra como jefa y quién escribió un faltante no salen) |
| 07 §1.3, SEC-003, RLS (nada de otro tenant) | Los filtros de EF, la RLS de `att` y `rep`, `TenantScope.Begin` en cada handler | La prueba de integración 1 (una fila de cada tabla con el id del titular en B no sale); las pruebas de tenant de los handlers (abajo) |
| D28 (`IsHeld()` antes de suprimir) | `AttendanceStoreHandler`, `DailyEmployeeFactHandler`: nada se borra, nada se pregunta | `ArcoAccessExportTests.D28_under_a_legal_hold_the_access_still_delivers_and_nothing_of_att_or_rep_is_suppressed_blocked_or_erased_by_term_nor_a_hold_asked` |
| 06 §8 (R-LAB), §4 `SUPUESTO` 11, D56 (falla cerrado lo que no se puede hacer) | `ExpireAsync` de los tres handlers | La prueba de D28; `AttendanceHandlersTests`, `ReportingHandlersTests` |
| Invariante 9, PRV-002 (sin datos personales en logs) | Los handlers no registran nada | La prueba de integración 1 (los logs, con EF en `Trace`, no traen el id del titular, su marcaje, su faltante ni sus segmentos) |
| D56 (el gate: un almacén `Handled` exige su handler) | `PersonalDataInventory`, `AttendanceModule`, `ReportingModule` | `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests` (Api.Tests) |
| MINOR de #452 | — | `SchedulingHandlersTests` y `OrganizationHandlersTests` (arriba) |

### Pruebas

- `tests/Jornada.Modules.Attendance.Tests/Retention/AttendanceAccessTests.cs` (2) y `tests/Jornada.Modules.Reporting.Tests/Retention/ReportingAccessTests.cs` (2): los campos exactos de cada registro, que son todas las columnas salvo las excluidas (lo comprueba la reflexión de la entidad), y lo que nunca sale (el titular, el tenant, quién escribió un faltante). Un hecho escrito antes de las columnas posteriores las entrega como nulo.
- `tests/Jornada.Modules.Attendance.Tests/Retention/AttendanceHandlersTests.cs` (9) y `tests/Jornada.Modules.Reporting.Tests/Retention/ReportingHandlersTests.cs` (6), sin SQL: los pares y su rectificación, el bloqueo que no toca nada, un sujeto sin trabajador que no encuentra nada ni lee, un trabajador que se lee bajo el tenant de la solicitud y nada con otro tenant abierto, la supresión `NotApplicable(LegalObligation)` sin preguntar al filtro y la matriz de `ExpireAsync`, por personas y por fecha, sin leer nada.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Attendance.cs` (3), con SQL Server en Testcontainers y el motor real, sobre el mundo de Organization de §17:
  - **Ana con datos en los tres almacenes**: tres jornadas (una doble el 16 y una abierta el 17), dos faltantes (uno resuelto y uno abierto y escalado, escrito por RH) y dos hechos (con Diana como jefa). Alrededor: una jornada, un faltante y un hecho de Bruno, y un hecho de Eva que nombra a Ana como jefa. En B, una fila de cada tabla con el id de Ana. El paquete trae 21 elementos de `TimeRecord` (14 de `org` y 7 de `att` y `rep`).
  - **Un trabajador sin nada en `att` ni `rep`** (Carlos): cada almacén `Delivered` vacío con el digest de `[]`.
  - **Con un hold activo sobre el registro de jornada de Ana** y el filtro real, en la transacción de la unidad de trabajo, para Ana y Bruno: la supresión no procede y no pregunta; el bloqueo solo registra la resolución; la disociación no toca nada; el bloqueo y el borrado por plazo fallan cerrado; el acceso entrega igual. Ninguna fila de las tres tablas cambia, en A ni en B.
- `SchedulingHandlersTests` (15) y `OrganizationHandlersTests` (44, antes 30): el MINOR de #452.
- `ArcoAccessExportTests.cs` compone Attendance, y la clase tiene ahora 13 pruebas. `PersonalDataInventoryTests` refleja las líneas nuevas.

**Mutaciones**, ocho, cada una detectada y revertida (con el archivo comparado contra su copia y recompilado):

1. `SchedulingStoreHandler` sin `TenantScope.Begin` en el acceso: fallan las cuatro pruebas de tenant de Scheduling (antes pasaban).
2. `OrganizationStoreHandler` sin `TenantScope.Begin` en el acceso: fallan 14 pruebas de `OrganizationHandlersTests`.
3. La supresión de las invitaciones sin su `TenantScope.Begin`: falla la prueba nueva de las invitaciones.
4. `WorkdayRecordHandler` sin el filtro del trabajador: falla la prueba de integración 1 (la jornada de Bruno sale).
5. El registro del faltante lleva quién lo creó: fallan `AttendanceAccessTests` y la prueba de integración 1.
6. `DailyEmployeeFactHandler` también por `ManagerEmployeeId`: falla la prueba de integración 1 (sale el hecho de Eva).
7. La supresión de `att` borra los faltantes del titular sin preguntar al filtro: fallan `AttendanceHandlersTests` y la prueba de D28.
8. Sin registrar `DailyEmployeeFactHandler`: falla el gate de Api.Tests.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build`: 486.
- `dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release --no-build`: 576.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 454.
- `dotnet test --project tests/Jornada.Modules.Scheduling.Tests -c Release --no-build`: 655.
- `dotnet test --project tests/Jornada.Modules.Organization.Tests -c Release --no-build`: 747.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 235.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 312, con el gate del inventario.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `ArcoAccessExportTests` (13): tres corridas seguidas en verde.
  - Las clases que registran Attendance o Reporting, cuyas composiciones se validan con `ValidateOnBuild` (los handlers nuevos solo piden el contexto de su módulo), y las de la tubería de Compliance: 15 clases y 168 pruebas en verde en una corrida (`CorrectionNotificationsTests`, `DailyFactReconciliationTests`, `EscalatedOccurrencesTests`, `EvidencePackageTests`, `ExportGenerationTests`, `MissingPunchDetectionTests`, `MissingPunchEscalationTests`, `MissingPunchTests`, `OrganizationRetentionTests`, `PersonalDataPipelineTests`, `RecalcQueueTests`, `RecalculateWorkdayTests`, `ReportingDailyFactTests`, `SchedulingRetentionTests` y `WorkdayEndToEndTests`).
- `dotnet format whitespace --verify-no-changes` sobre los archivos C# tocados. Prettier, corrido desde la raíz sobre esta nota, no la toca: `.prettierignore` deja fuera `docs/`.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Acceso ARCO de Asistencia y Reportes (33i-1d-1)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD` y `python3 tools/check_banned_packages.py`.

La suite completa de integración no se corrió aquí: necesita más disco del que tiene este entorno. La corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10:** qué entrega el acceso de la jornada calculada, los faltantes y los hechos diarios, campo por campo (arriba), y que se rectifican por un evento de corrección del registro y su recálculo.
- **05 §3.4:** si Integrity puede referenciar la parte de retención de `Compliance.Contracts` (pregunta 47), con el ADR que lo decida.
- **06 §8:** qué pasa con lo derivado al disociar (pregunta 49).

### Rollback

Revertir el commit. Sin migraciones, no queda nada en el esquema.

- Las tres líneas del inventario vuelven a `HandlerPending 33i-1`. Un paquete que se genere después nombra esos almacenes como pendientes; uno ya entregado se queda como su historia.
- Ningún handler de esta parte borra nada: no hay datos que restaurar.
- Sin el MINOR, las pruebas de tenant de Scheduling y Organization vuelven a pasar aunque un handler no abra su ámbito.

## 20. Acceso ARCO del marcaje (parte 33i-1b-1)

Es la rebanada 33i-1b del punto 14 del plan, partida en dos: sus diez almacenes pasaban claramente de las 1 500 líneas por PR (solo esta mitad, con sus pruebas, ya ronda esa cifra). Esta parte es **33i-1b-1**, el marcaje. **33i-1b-2** se queda con `time.PunchCorrection`, `time.PunchCorrectionEvent`, `time.PunchNote` y `time.RiskSignal`, cuyas cuatro líneas siguen `HandlerPending 33i-1`: un acceso de `TimeRecord` las nombra pendientes, nunca "sin datos".

Construye dos cosas:

- los seis handlers completos de los seis almacenes del marcaje, todos de `TimeRecord` (`time.Punch`, `time.PunchAttempt`, `time.PunchAnnotation`, `time.PunchStatusChange`, `time.EmployeePunchState` y `time.PunchView`), cada uno con su acceso (`AccessAsync` y `DeliverAsync`) y todas las operaciones de `IRetentionHandler`;
- sus seis líneas del inventario, de `HandlerPending 33i-1` a `Handled`.

No tiene migraciones, endpoints, cambios al OpenAPI, tablas ni paquetes nuevos. `db/security/table-classes.json` no cambia. TimeTracking referencia ahora `Compliance.Contracts`, solo por su parte `Retention` (05 §3.4: "consumible por todos"; la lista blanca de las pruebas de arquitectura ya lo permite). Esa referencia de proyecto cambia los `packages.lock.json` del módulo, de los tres hosts y de cuatro proyectos de prueba, sin ningún paquete nuevo.

**Por qué la rebanada tiene sentido aunque no borre nada.** Es el centro del acceso (PRV-018; 08 §4.10, registro de jornada: "Procede: extracto JSON + PDF con folios y hashes"): los marcajes del titular, sus intentos rechazados, sus anotaciones, los cambios de estado, el estado de su secuencia y el estado vigente de cada marcaje. La ley conserva el registro y la cadena de hashes lo hace verificable, así que ninguna medida de retención de estos almacenes borra ni cambia una fila.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Base de los almacenes | `TimeTracking/Retention/TimeTrackingStoreHandler.cs` | Lo común: el acceso del titular en el ámbito del tenant de la operación, la rectificación por evento de corrección (`ByCorrectionEvent`), el bloqueo ARCO que solo registra la resolución, la supresión que no procede y, por omisión, la retención por plazo de una fila de la cadena (abajo). |
| Qué se entrega de cada fila | `TimeTracking/Retention/TimeTrackingAccess.cs` | Un `PersonalDataRecord` por fila del titular, campo por campo (abajo). |
| Los seis handlers | `TimeTracking/Retention/TimeTrackingHandlers.cs` | `PunchHandler`, `PunchAttemptHandler`, `PunchAnnotationHandler`, `PunchStatusChangeHandler`, `EmployeePunchStateHandler` y `PunchViewHandler`. Se registran como `IPersonalDataHandler` en `TimeTrackingModule`. Solo piden el contexto del módulo. |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | Las seis líneas de `TimeRecord` pasan a `Handled`. |
| El mundo de prueba del acceso | `tests/Jornada.IntegrationTests/ArcoAccessExportTests.cs` | Compone ahora TimeTracking con su esquema: con sus almacenes `Handled`, un acceso de `TimeRecord` sin sus handlers registrados falla cerrado (§16). La prueba de Organization acepta los seis almacenes como `Delivered` (vacíos en su mundo). |

Los hosts de la API y del Worker ya componen TimeTracking, así que el gate de D56 encuentra los seis handlers sin otro cambio.

### Qué entrega cada almacén

El titular es el trabajador de la solicitud (`SubjectEmployeeId`). Cada almacén entrega las filas de su `EmployeeId`, cualquiera que sea su estado, con un id que entra a `ItemsSha256`. En ninguno se entrega:

- el tenant ni el id del titular, que nombra el paquete;
- `RowVersion`;
- quién registró un marcaje o hizo un evento de la cadena (`RecordedByUserId`, `ActorUserId`, `OnBehalfOfUserId`): suele ser otra persona (un supervisor, quien revisó, un delegado), es `Audit` (§2) y llega con 33i-1e, aunque sea el usuario del propio titular. Sí se entrega el tipo de actor (`actorKind`): dice si una persona o el sistema hizo el evento, no quién;
- el texto de una nota (`time.PunchNote`, 33i-1b-2): aquí una nota va solo por id y por su compromiso;
- el nombre de la razón social, el centro, el rango de IP permitido o la versión de la geocerca que la fila cita: van solo por id, como en §17.
- el puntaje de un marcaje ni la severidad máxima de sus señales (`InitialRiskScore`, `RiskScore`, `MaxSeverity`): 08 §4.6, "sin detalles de la heurística"; el registro dice que se retuvieron (`riskWithheld`, abajo).

Los instantes van en UTC al milisegundo, los segundos, metros y secuencias como entero, las banderas como booleano, los ids como id, los hashes y los compromisos como su texto hexadecimal en minúsculas y `methodResults` como su texto JSON tal cual. El reloj del dispositivo (`deviceWallClock`) va como texto RFC 3339 con su desfase, igual que en el comprobante, el detalle y la cadena (`RecordPunchValidator.FormatWallClock`). Una columna sin valor va como nulo.

| Almacén | Filas del titular | Id del registro | Campos | Lo que no se entrega |
|---|---|---|---|---|
| `time.Punch` | Sus marcajes, válidos, en revisión o invalidados (D18), y los que creó una corrección, en el orden de su hora | Id de la fila | Las 36 columnas restantes y una marca: la estructura por id (`employerId`, `workSiteId`); `clientPunchId`, el tipo, el descanso, el canal y `capturedOffline`; la hora con su evidencia (`trustedOccurredAt`, `trustedTimeSource`, `timeEvidenceStatus`, `receivedAt`, `deviceWallClock`, `clockSkewSeconds`, `syncDelaySeconds`, las dos zonas y si la de captura se infirió); `appVersion`, `recordedAt`, `folio` y `workMode`; la verificación (`verificationOutcome`, `methodResults`, `initialStatus`, `justificationRequired`), con el puntaje inicial retenido (`riskWithheld`, cierto solo si lo tiene); su lugar en la cadena (`ledgerSeq`, `envelopeSha256`) y sus compromisos (`commentCommitment`, `ipCommitment`, `locationCommitment`); lo que dejó la ubicación (`allowedIpRangeId`, `municipalityCode`, `geofenceResult`, `geofenceDistanceM`, `geofenceVersionId`); y `correctionId` | Quién lo registró; el puntaje inicial (`InitialRiskScore`, 08 §4.6) |
| `time.PunchAttempt` | Sus intentos que no crearon marcaje | Id de la fila | `clientPunchId`, `punchType`, `channel`, `trustedOccurredAt`, `reason`, `envelopeSha256`, `ledgerSeq`, `recordedAt`, `actorKind` | Quién lo hizo o en nombre de quién |
| `time.PunchAnnotation` | Las anotaciones de sus marcajes, en el orden de la cadena | Id de la fila | `punchId`, `noteId`, `commitment`, `ledgerSeq`, `recordedAt`, `actorKind` | Quién; el texto de la nota |
| `time.PunchStatusChange` | Los cambios de estado de sus marcajes (validación, reapertura, invalidación por una corrección), en el orden de la cadena | Id de la fila | `punchId`, `fromStatus`, `toStatus`, `reason`, `referenceId`, `noteId`, `ledgerSeq`, `recordedAt`, `actorKind` | Quién revisó; el texto de la nota |
| `time.EmployeePunchState` | Su fila única: el estado de su secuencia | El id del trabajador (como en `org.Employee`) | `lastPunchId`, `lastPunchType`, `lastTrustedOccurredAt`, `workState`, `openWorkdayExpiresAt`, `updatedAt` | — |
| `time.PunchView` | El estado vigente de cada marcaje, en el orden de su hora original | El id del marcaje que proyecta | `originalOccurredAt`, `effectiveOccurredAt`, `effectivePunchType`, `workdayDate`, `currentStatus`, `statusReasonCode`, `riskWithheld`, `isCorrected`, `isDisputed`, `openCorrectionId`, `hasEvidence`, `updatedAt` | `RowVersion`; el puntaje y la severidad máxima (`RiskScore`, `MaxSeverity`, 08 §4.6) |

**La hora de cada marcaje** nunca va sola: su fuente y el estado de su evidencia van con ella (RN-007), y el paquete no deriva nada de ellas. Un marcaje web lleva `ServerReceipt` y `ServerObserved`. El que crea una corrección lleva la hora pactada como `Unverifiable` y `UnanchoredEstimate`: el acceso nunca la presenta como certificada, y ningún campo se llama así. `methodResults` no trae coordenadas (06 ENT-Punch), y la IP y la ubicación exactas (`time.PunchNetwork` y `time.PunchLocation`) son de 33g-1: aquí solo van sus compromisos y lo que la ubicación dejó en el marcaje.

**Un marcaje en revisión** se entrega como cualquier otro, con su estado y la categoría de su motivo (`statusReasonCode`). Su puntaje (`InitialRiskScore`, `RiskScore`) y su severidad máxima (`MaxSeverity`) se retienen, y el registro lo dice (`riskWithheld`): 08 §4.6 deja ver al trabajador que su marcaje quedó "en revisión" y la categoría del motivo, "sin detalles de la heurística", y el puntaje de cada marcaje, leído sobre muchos, delata los pesos. Retenerlos se puede deshacer; entregarlos, no (`PREGUNTA ABIERTA` 50). Las señales que lo componen (`time.RiskSignal`, su código y su peso) son de 33i-1b-2.

### Retención, supresión y bloqueo: cómo falla cerrado

06 §8 da al registro de jornada la política R-LAB (activo más un año, bloqueado hasta cinco, y disociar: se borran los datos personales del trabajador y las filas seudónimas quedan). 08 §4.4 dice que la disociación conserva la cabecera seudónima de cada marcaje con su hash, para que la cadena se siga verificando. La matriz ARCO nunca ordena suprimir `TimeRecord` por resolución: la cancelación es improcedente y se bloquea. Por eso:

| Almacenes | `SuppressAsync` (resolución) | `ExpireAsync` (plazo) | `BlockAsync` (resolución) |
|---|---|---|---|
| `Punch`, `PunchAttempt`, `PunchAnnotation`, `PunchStatusChange` (la cadena, `AppendOnly`) | `NotApplicable(LegalObligation)` | `Dissociate`: `NotApplicable(SecurityAndIntegrity)`, porque la fila de la cadena no se disocia (08 §4.4); `Block`: falla cerrado (BLK-F2-001); `Delete`: falla cerrado (R-LAB nunca borra) | Solo se registra la resolución |
| `EmployeePunchState` (`Suppressible`) | `NotApplicable(LegalObligation)` | `Dissociate`: falla cerrado. Solo el rol de retención borra la fila, con la disociación del trabajador (`retention.usp_DissociateEmployee`, 06 §8), por el camino privilegiado de 33g-1 (PR #48). `Block` y `Delete`: como arriba | Solo se registra la resolución |
| `PunchView` (`Projection`) | `NotApplicable(LegalObligation)` | `Dissociate`: no toca nada (la fila seudónima se conserva, como lo derivado de §19). `Block` y `Delete`: como arriba | Solo se registra la resolución |

- **Falla cerrado** es lanzar una excepción con el motivo (la parte que lo cierra, sin datos personales). La tubería revierte toda la operación de la categoría y no escribe ni la bitácora de purga ni la auditoría.
- **`IsHeld()` antes de borrar (D28).** Ningún handler de esta parte borra, así que ninguno pregunta al filtro. La prueba con un hold activo sobre el titular lo comprueba: la supresión, el bloqueo y la retención por plazo no tocan ninguna fila de las seis tablas ni de `time.PunchNote` (cada columna, con su `RowVersion` donde la hay, en A y en B), el filtro no se consulta ni una vez, no se escribe ninguna entrada de purga, y el acceso sigue entregando lo que el hold conserva.
- **Ninguna fila probatoria se toca.** Las cuatro tablas de la cadena siguen bajo `DENY UPDATE, DELETE`; la cadena de hashes, la raíz diaria, el anclaje y `jornada-verify` no cambian. Un marcaje en revisión o invalidado no se descarta ni se oculta (D18).
- **Consecuencia:** la disociación por plazo de `TimeRecord` sigue fallando cerrado por `org.Employee` (§17), por dos almacenes de `sched` (§18) y ahora por `EmployeePunchState`. El comportamiento de la tubería no cambia.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Partición.** 33i-1b se parte en 33i-1b-1 (el marcaje, PR #456) y 33i-1b-2 (las correcciones, las notas y las señales de riesgo), como lo prevé el encargo cuando no cabe en un PR. Las correcciones y las notas traen el caso difícil (lo que propone o escribe otra persona) y se revisan mejor juntas.
- `SUPUESTO:` **Los seis almacenes son `TimeRecord`** (08 §4.10: "Registro de jornada: marcajes, cadena de hashes, correcciones"). El titular es el trabajador, así que un sujeto dado solo por usuario no encuentra nada y no se lee nada. Una fila de `time` nombra a un usuario solo como autor de un acto (`Audit`), con una excepción (corregida por la revisión de #456; §22, MINOR): los marcajes provisionales del esqueleto caminante, registrados antes de la parte 2e-4 de BLK-F1-002, guardaron el `UserId` de la persona en `time.Punch.EmployeeId`. Como la tabla es append-only, siguen ahí si se registraron en algún ambiente; ningún trabajador los encuentra y el paquete no los nombra (`PREGUNTA ABIERTA` 66).
- `SUPUESTO:` **Solo las filas del titular** (por su `EmployeeId`). Un marcaje que RH registró en su nombre es suyo. Los marcajes que él revisó como supervisor son de otras personas y no se entregan; que los revisó es `Audit` (33i-1e).
- `SUPUESTO:` **Toda la fila, menos lo de `Audit`.** Los hashes, los compromisos y el folio se entregan porque permiten al titular contrastar su marcaje con su comprobante y con la cadena (08 §4.10: "con folios y hashes"). `actorKind` se entrega porque dice si una persona revisó el marcaje, no quién.
- `SUPUESTO:` **La hora tal como se registró.** Se entrega con su fuente y el estado de su evidencia (RN-007) y nunca como certificada. `ClaimedTimeJcs` (D50) no existe todavía en el esquema: llega con el marcaje offline (BLK-F1-013), y entonces el handler lo entrega intacto, como su texto.
- `SUPUESTO:` **La disociación de la cadena no procede, con `SecurityAndIntegrity`.** La fila seudónima se queda con su hash (08 §4.4). `PersonalDataGround` no tiene un fundamento "integridad probatoria", y el más cercano es la seguridad y la integridad del servicio. El contrato no cambia (`PREGUNTA ABIERTA` 51).
- `SUPUESTO:` **`EmployeePunchState` espera al camino privilegiado.** 06 §5.1 la hace `Suppressible`: la aplicación solo la inserta y la actualiza, y la borra el rol de retención con la disociación. Su disociación falla cerrado hasta 33g-1, como los textos libres de `sched` en §18. Su supresión por resolución no procede, como el resto del registro: es el estado de su registro de jornada, que el camino del marcaje lee, y se borra con la disociación, nunca antes.
- `SUPUESTO:` **Rectificación por evento de corrección.** El registro solo se rectifica con un evento de corrección que el trabajador acepta o rechaza (D14, PRV-019) y el original nunca se toca. Una anotación del trabajador nunca modifica el marcaje (D30). Por eso los seis declaran `ByCorrectionEvent`, como lo derivado de §19.
- `SUPUESTO:` **Bloqueo** (§4, `SUPUESTO` 11), como en §17, §18 y §19: el bloqueo de una resolución ARCO solo registra la resolución, y un bloqueo por plazo falla cerrado hasta BLK-F2-001 (`PREGUNTA ABIERTA` 37).
- **Sin registros** en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: PRV-018 y TST-098 esperan las rebanadas que faltan y 33l-1. No se citan ids de criterios de aceptación.

### `PREGUNTA ABIERTA` (continúan las de §19)

50. **El puntaje de riesgo en el acceso.** 08 §4.6 dice que el trabajador ve que su marcaje quedó "en revisión" y la categoría del motivo, "sin detalles de la heurística". ¿Entrega el acceso `InitialRiskScore`, `RiskScore` y `MaxSeverity`? (Así: no se entregan; el registro dice que se retuvieron (`riskWithheld`). Son datos del titular, pero 08 §4.6 no deja ver detalles de la heurística, y el puntaje de cada marcaje, leído sobre muchos, delata los pesos; retenerlos se puede deshacer y entregarlos no. Si el dueño decide que el derecho de acceso los alcanza, basta cambiar `TimeTrackingAccess` y sus pruebas. 33i-1b-2 aplicará la misma regla a cada señal, su código y su peso; 08 §4.10 puede decirlo.)
51. **El fundamento de que la cadena no se disocie.** `PersonalDataGround` no tiene "integridad probatoria". ¿Basta `SecurityAndIntegrity`, o el contrato necesita un fundamento propio? (Así: `SecurityAndIntegrity`. Recomendación: mantenerlo mientras la matriz ARCO de 08 §4.10 no nombre otro; si lo nombra, añadirlo en un PR de Compliance con su prueba de la matriz.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018 y 08 §4.10 (acceso al registro de jornada: "Procede"), D56 (un almacén `Handled` entrega por el mismo contrato) | Los seis handlers, `TimeTrackingAccess`, `PersonalDataInventory` | `ArcoAccessExportTests.PRV_018_the_access_delivers_the_punches_of_the_worker_under_review_or_invalidated_with_the_evidence_of_their_time_and_nothing_of_a_colleague_or_tenant_B`; `PRV_018_a_worker_without_punches_gets_each_store_of_the_punch_delivered_empty`; `TimeTrackingAccessTests` (7) |
| D18 (un marcaje en revisión o invalidado no se descarta), RN-007 y D50 (la hora con su evidencia, nunca certificada) | `TimeTrackingAccess` | La prueba de integración 1 (los cuatro marcajes de Ana, con su evidencia); `TimeTrackingAccessTests` (el marcaje de una corrección) |
| Protección de datos de terceros | `TimeTrackingAccess`, el filtro por `EmployeeId` | La prueba de integración 1 (nada de Bruno, ni quién registró o revisó, ni el texto de una nota) |
| 07 §1.3, SEC-003, RLS (nada de otro tenant) | Los filtros de EF, la RLS de `time`, `TenantScope.Begin` en cada handler | La prueba de integración 1 (las filas con el id de Ana en B no salen); las pruebas de tenant de `TimeTrackingHandlersTests` |
| D28 (`IsHeld()` antes de suprimir), D14 y la cadena append-only | `TimeTrackingStoreHandler`: nada se borra ni se cambia, nada se pregunta | `ArcoAccessExportTests.D28_under_a_legal_hold_the_access_still_delivers_and_no_operation_changes_a_row_of_time_nor_asks_a_hold` |
| 06 §8 (R-LAB), 08 §4.4, §4 `SUPUESTO` 11, D56 (falla cerrado lo que no se puede hacer) | `ExpireAsync` de los seis handlers | La prueba de D28; `TimeTrackingHandlersTests` |
| Invariante 9, PRV-002 (sin datos personales en logs) | Los handlers no registran nada | La prueba de integración 1 (los logs, con EF en `Trace`, no traen el id de Ana, su usuario, sus marcajes, su folio ni su nota) |
| D56 (el gate: un almacén `Handled` exige su handler) | `PersonalDataInventory`, `TimeTrackingModule` | `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests` (Api.Tests) |

### Pruebas

- `tests/Jornada.Modules.TimeTracking.Tests/Retention/TimeTrackingAccessTests.cs` (7): los campos exactos de cada registro, en orden, que son todas las columnas salvo las excluidas (lo comprueba la reflexión de la entidad), y lo que nunca sale (el titular, el tenant, quién registró o actuó). El marcaje de una corrección lleva `UnanchoredEstimate` y ningún campo dice "certificado"; una vista invalidada se entrega igual.
- `tests/Jornada.Modules.TimeTracking.Tests/Retention/TimeTrackingHandlersTests.cs` (21), sin SQL: los seis pares y su rectificación; por cada par, el bloqueo que no toca nada, un sujeto sin trabajador que no encuentra nada ni lee, y un trabajador que se lee bajo el tenant de la solicitud y nada con otro tenant abierto (la sonda de §19); la supresión `NotApplicable(LegalObligation)` sin preguntar al filtro; y la matriz de `ExpireAsync`, por personas y por fecha, sin leer nada.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.TimeTracking.cs` (3), con SQL Server en Testcontainers y el motor real:
  - **Ana con datos en los seis almacenes**: cuatro marcajes (uno web, uno en revisión fuera de la geocerca, uno invalidado y el que creó una corrección), un intento rechazado, una anotación suya, tres cambios de estado hechos por RH (validación, reapertura con nota e invalidación por la corrección), su estado y cuatro vistas. Alrededor: un marcaje, un intento, una anotación y una nota de Bruno, y en B una fila de cada tabla con el id de Ana. El paquete trae 14 elementos de `TimeRecord`, y las correcciones y las notas salen `HandlerPending 33i-1`.
  - **Un trabajador sin marcajes** (Carlos): cada almacén `Delivered` vacío con el digest de `[]`.
  - **Con un hold activo sobre el registro de jornada de Ana** y el filtro real, para Ana y Bruno: la supresión no procede y no pregunta; el bloqueo solo registra la resolución; la disociación no procede en la cadena y no toca la vista; la de `EmployeePunchState`, el bloqueo y el borrado por plazo fallan cerrado; el acceso entrega igual. Ninguna fila de las seis tablas ni de `time.PunchNote` cambia, en A ni en B.
- `ArcoAccessExportTests.cs` compone TimeTracking, y la clase tiene ahora 16 pruebas. `PersonalDataInventoryTests` refleja las líneas nuevas y lista todas las de `time`.

**Mutaciones**, ocho, cada una detectada y revertida (con el archivo comparado contra su copia y recompilado):

1. `PunchHandler` sin el filtro del trabajador: fallan las tres pruebas de integración de esta parte (el paquete trae marcajes de otras personas, también a Carlos).
2. El registro del marcaje lleva quién lo registró (`recordedByUserId`): fallan dos pruebas de `TimeTrackingAccessTests`.
3. La supresión dice que procede (`Of([])` en vez de `NotApplicable`): falla la prueba de supresión de `TimeTrackingHandlersTests`.
4. La base sin `TenantScope.Begin` en el acceso: fallan las seis pruebas de tenant de `TimeTrackingHandlersTests`.
5. La disociación de `EmployeePunchState` no espera al camino privilegiado (`Of([])`): falla la matriz de retención de `TimeTrackingHandlersTests`.
6. `time.PunchView` vuelve a `HandlerPending 33i-1` en el inventario: falla `PersonalDataInventoryTests`.
7. Sin registrar `PunchViewHandler`: falla el gate de Api.Tests.
8. La supresión borra la vista del titular sin preguntar al filtro: falla la prueba de D28 (la instantánea de `time` cambia).

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.TimeTracking.Tests -c Release --no-build`: 503.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 454.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 235.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 312, con el gate del inventario.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `ArcoAccessExportTests` (16): tres corridas seguidas en verde antes de las mutaciones y tres más sobre el código final.
  - Las doce clases que componen TimeTracking o Compliance por su cuenta, cuyas composiciones se validan con `ValidateOnBuild` (los handlers nuevos solo piden el contexto del módulo): 238 pruebas en verde en una corrida (`AuditTrailTests`, `CorrectionNotificationsTests`, `DailyFactReconciliationTests`, `LegalHoldQueriesTests`, `OrganizationRetentionTests`, `PersonalDataPipelineTests`, `RiskSignalAdditionTests`, `RoleAssignmentTests`, `SchedulingRetentionTests`, `StructureEndpointsTests`, `TenantDataKeyStoreTests` y `WorkdayEndToEndTests`).
  - Doce clases más, en una corrida con `ArcoAccessExportTests`: 45 pruebas en verde. Diez levantan el host de la API, que compone TimeTracking con los handlers nuevos (`PunchEndpointsTests`, `PunchAnnotationTests`, `PunchAttemptTests`, `LegalHoldEndpointsTests`, `ReviewPunchTests`, `ReviewInboxTests`, `PunchReceiptStatusTests`, `ValidateBatchTests`, `CorrectionResolutionTests` y `ApprovalInboxTests`); dos tocan el esquema de las señales y la retención de las notificaciones (`RiskSignalSchemaTests` y `NotificationRetentionTests`).
- `dotnet format whitespace --verify-no-changes` sobre los archivos C# tocados. Prettier, corrido desde la raíz sobre esta nota, no la toca: `.prettierignore` deja fuera `docs/`.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Acceso ARCO de los marcajes (33i-1b-1)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD` y `python3 tools/check_banned_packages.py`.

La suite completa de integración no se corrió aquí: necesita más disco del que tiene este entorno. La corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10:** qué entrega el acceso del marcaje, campo por campo (arriba), que la hora va con su evidencia y nunca como certificada, y qué se entrega del puntaje de un marcaje en revisión (pregunta 50).
- **06 §8:** que la disociación de `EmployeePunchState` va en `retention.usp_DissociateEmployee`, y el fundamento con que la cadena no se disocia (pregunta 51).

### Rollback

Revertir el commit. Sin migraciones, no queda nada en el esquema.

- Las seis líneas del inventario vuelven a `HandlerPending 33i-1`. Un paquete que se genere después nombra esos almacenes como pendientes; uno ya entregado se queda como su historia.
- TimeTracking deja de referenciar `Compliance.Contracts`, y los `packages.lock.json` vuelven a su forma.
- Ningún handler de esta parte borra ni cambia nada: no hay datos que restaurar.

## 21. Acceso ARCO de convenios, consentimientos y solicitudes (parte 33i-1e-1)

Es la rebanada 33i-1e del punto 14 del plan, partida en dos porque sus catorce almacenes de dos módulos pasaban de 1 500 líneas por PR. Esta parte es **33i-1e-1**: los ocho almacenes de Compliance que guardan actos del titular. **33i-1e-2** se queda con la bitácora (`compl.AuditEntry` y `compl.AuditEntryNetwork`), `compl.LegalHold`, `compl.PurgeLogEntry`, `req.ApprovalStep` y `req.RequestNote`, cuyas seis líneas siguen `HandlerPending 33i-1`.

Construye dos cosas:

- los ocho handlers completos, cada uno con su acceso (`AccessAsync` y `DeliverAsync`) y todas las operaciones de `IRetentionHandler`:
  - de `TimeRecord`: `compl.AgreementAcceptance`, `compl.ConsentEvent` y `compl.EmployeeAgreementStatus`;
  - de `Requests`: `compl.ArcoRequest`, `compl.ArcoRequestEvent`, `compl.ArcoResolution` y `compl.ArcoCommandRun`;
  - de `Account`: `compl.DpaAcceptance`;
- sus ocho líneas del inventario, de `HandlerPending 33i-1` a `Handled`.

No tiene migraciones, endpoints, cambios al OpenAPI, tablas ni paquetes nuevos. `db/security/table-classes.json` no cambia. Compliance no gana referencias: los handlers viven en el propio módulo, y el del DPA lee las cuentas con `IEmployeeAccounts` de `Jornada.Infrastructure`, que Compliance ya referenciaba. Ningún `packages.lock.json` cambia.

**Por qué la rebanada tiene sentido aunque no borre nada.** Seis de las ocho tablas son append-only (06 §5.1): son la prueba de que el titular aceptó o rechazó un convenio, de su consentimiento, de un DPA y de cada paso de su trámite ARCO. `compl.ArcoRequest` es `ContentImmutable` y `compl.EmployeeAgreementStatus` es una proyección de los actos. 08 §4.10 da "Procede" al acceso de los convenios, las solicitudes y la cuenta, y su cancelación es improcedente, o un bloqueo, mientras haya que conservarlos. Ninguna medida de retención de estos almacenes borra hoy.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Base de los almacenes de `compl` | `Compliance/Retention/ComplianceStoreHandler.cs` | Lo común: el acceso del titular en el ámbito del tenant de la operación, el bloqueo ARCO que solo registra la resolución, la supresión que no procede y la retención por plazo (abajo). |
| Qué se entrega de cada fila | `Compliance/Retention/ComplianceAccess.cs` | Un `PersonalDataRecord` por fila del titular, campo por campo (abajo). |
| Los ocho handlers | `Compliance/Retention/ComplianceHandlers.cs` | Se registran como `IPersonalDataHandler` en `ComplianceModule`. Siete solo piden el contexto del módulo. El del DPA pide además `IEmployeeAccounts`, que Compliance registra con `AddEmployeeAccounts()` (idempotente, como en Organization), así que un host sin Organization también lo resuelve. |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | Las ocho líneas pasan a `Handled`. |
| El mundo de prueba del acceso | `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Compliance.cs` | Las tres pruebas de integración (abajo). La prueba de Organization acepta los almacenes de `compl` como `Delivered` (vacíos en su mundo), también el DPA en `Account`. |

Los hosts de la API y del Worker ya componen Compliance, así que el gate de D56 encuentra los ocho handlers sin otro cambio.

### Qué entrega cada almacén

El titular es el trabajador de la solicitud (`SubjectEmployeeId`). Cada almacén entrega solo sus filas, con un id que entra a `ItemsSha256`:

- los actos, la postura y los consentimientos, por su `EmployeeId`;
- las solicitudes ARCO, por su `SubjectEmployeeId`, y los eventos, las resoluciones y las corridas de esas solicitudes;
- los DPA, por el usuario que los aceptó (`AcceptedByUserId`): el usuario del sujeto, si lo trae, y el que `identity.TenantMembership` vincula al trabajador en el tenant.

En ninguno se entrega:

- el tenant ni el id del titular, que nombra el paquete;
- `RowVersion`;
- quién actuó, en nombre de quién, quién decidió o quién corrió una medida (`ActorUserId`, `OnBehalfOfUserId`, `DecidedByUserId`, `OperatorUserId`, `CreatedByUserId`, `UpdatedByUserId`). Son usuarios de otras personas, o del titular como autor de un acto, y eso es `Audit` (§2), que llega con 33i-1e-2. Sí se entrega el tipo de actor (`actorKind`): dice si actuó una persona, un quiosco o soporte, no quién.

Lo retenido lleva un campo que lo dice (`…Withheld`), verdadero solo cuando había algo que retener. Los instantes van en UTC al milisegundo, los días como fecha, los conteos y las secuencias como entero, los ids como id, los hashes y compromisos en hexadecimal en minúsculas, y las decisiones de una resolución como su texto JSON.

| Almacén | Filas del titular | Id del registro | Campos | Lo que se retiene o no se entrega |
|---|---|---|---|---|
| `compl.AgreementAcceptance` | Sus actos ante el convenio de cada razón social, por cualquier canal, en el orden de su registro | Id de la fila | `agreementVersionId`, `action`, `channel`, `contentSha256`, `deviceId`, `ipCommitment`, `reauthAt`, `evidenceAttachmentId`, `ledgerSeq`, `recordedAt`, `actorKind` | La referencia de RH a la cláusula o al papel (`externalReferenceWithheld`): texto libre que puede nombrar a otra persona, y por eso tampoco entra a la cadena. En un canal de RH (`Paper`, `Cct`, `InternalRegulation`), el compromiso de la IP de quien lo registró (`ipCommitment` nulo y `ipCommitmentWithheld`). |
| `compl.EmployeeAgreementStatus` | Su postura ante el convenio de cada razón social | Id de la razón social | `employerId`, `status`, `acceptedVersionId`, `pendingVersionId`, `updatedAt` | — |
| `compl.ConsentEvent` | Sus consentimientos, sus revocaciones y los avisos que se le mostraron | Id de la fila | `purpose`, `action`, `privacyNoticeVersionId`, `contentSha256`, `deviceId`, `ledgerSeq`, `recordedAt`, `actorKind` | — |
| `compl.DpaAcceptance` | Los DPA que aceptó su usuario para el tenant | Id de la fila | `dpaVersion`, `contentSha256`, `signatoryName`, `signatoryRole`, `recordedAt`, `actorKind` | Los DPA que aceptó otra persona. |
| `compl.ArcoRequest` | Las solicitudes sobre el titular, por folio | Id de la fila | `folio`, `folioNumber`, `kind`, `controller`, `intake`, `channel`, `requesterIsSubject`, `receivedAt`, `receivedDate`, `status`, `forwardDueDate`, `forwardedAt`, `preventiveAlertDate`, `responseDueDate`, `extendedAt`, `answeredAt`, `outcomeCode`, `effectDueDate`, `rejectionReasonCode`, `closedAt`, `requestNote`, `responseExportJobId`, `createdAt`, `updatedAt` | El motivo de la ampliación, que escribe el responsable (`extensionReasonWithheld`). La nota de una solicitud que el titular no presentó en el portal: la captura RH o Jornada, o la presentó un representante (`requestNote` nulo y `requestNoteWithheld`). |
| `compl.ArcoRequestEvent` | Los actos de la vida de esas solicitudes | Id de la fila | `arcoRequestId`, `act`, `fromStatus`, `toStatus`, `actedAs`, `recordedAt`, `actorKind` | Quién actuó. |
| `compl.ArcoResolution` | La resolución autorizada de cada una | Id de la solicitud | `canonicalVersion`, `decidedAt`, `outcomeCode`, `decisions` (las decisiones por categoría con su procedencia, medida y fundamentos, como texto JSON), `resolutionSha256` | Quién decidió (`decidedByWithheld`, siempre verdadero), y con él el resto del contenido canónico, que lo nombra. El SHA-256 se entrega, pero no se puede recalcular con lo entregado (`PREGUNTA ABIERTA` 54). Si el contenido canónico no se puede leer, el handler falla cerrado y no entrega nada. |
| `compl.ArcoCommandRun` | Las corridas de las medidas de esas solicitudes, simulaciones incluidas | Id de la fila | `arcoRequestId`, `resolutionSha256`, `measure`, `dataCategory`, `isDryRun`, `startedAt`, `completedAt`, `itemCount`, `heldCount`, `outputSha256` | Quién la corrió. |

**El acceso se ve a sí mismo.** La solicitud de acceso es una solicitud sobre el titular: sale en `Requests` con su resolución, y su `responseExportJobId` es la exportación que la entrega. Las corridas de esa entrega se escriben después de leer (§16), así que el paquete no las trae.

### Retención, supresión y bloqueo: cómo falla cerrado

06 §8 da a los actos ante el convenio y a los consentimientos la política R-LAB (disociar: las filas seudónimas quedan), a las solicitudes ARCO la R-LAB del titular, y al DPA la R-TEN (vive lo que vive el tenant). 08 §4.10 da por improcedente la cancelación de los convenios mientras corra la obligación de conservarlos, y la de las solicitudes la vuelve un bloqueo mientras sirvan de soporte. Por eso:

| Almacenes | `SuppressAsync` (resolución) | `ExpireAsync` (plazo) | `BlockAsync` (resolución) |
|---|---|---|---|
| `AgreementAcceptance`, `ConsentEvent`, `EmployeeAgreementStatus`, `ArcoRequestEvent`, `ArcoResolution`, `ArcoCommandRun` | `NotApplicable(LegalObligation)` | `Dissociate`: no toca nada (la fila seudónima se conserva); `Block`: falla cerrado (BLK-F2-001); `Delete`: falla cerrado (R-LAB nunca borra) | Solo se registra la resolución |
| `ArcoRequest` | `NotApplicable(LegalObligation)` | `Dissociate`: falla cerrado, porque la nota y el motivo de la ampliación son texto libre y su borrado va por el camino privilegiado de 33g-1, **[#48]**, como el texto libre de `sched` (§18); `Block`: falla cerrado (BLK-F2-001); `Delete`: falla cerrado | Solo se registra la resolución |
| `DpaAcceptance` | `NotApplicable(LegalObligation)` | `Dissociate` y `Delete`: `NotApplicable(LegalObligation)` (R-TEN); `Block`: falla cerrado (BLK-F2-001) | Solo se registra la resolución |

- **Falla cerrado** es lanzar una excepción con el motivo (la parte que lo cierra, sin datos personales). La tubería revierte toda la operación de la categoría y no escribe ni la bitácora de purga ni la auditoría.
- **`IsHeld()` antes de borrar (D28).** Ningún handler de esta parte borra, así que ninguno pregunta al filtro. La prueba con un hold activo sobre el titular lo comprueba: la supresión, el bloqueo y la retención por plazo no tocan ninguna fila de las ocho tablas (cada columna, con su `RowVersion` donde la hay, en A y en B), el filtro no se consulta ni una vez, `compl.PurgeLogEntry` queda vacía y el acceso sigue entregando lo que el hold conserva.
- **Ninguna tabla probatoria se toca.** Ningún handler cambia, borra ni disocia una fila append-only, y sus disparadores lo rechazarían de todos modos. La cadena de hashes (las filas de `AgreementAcceptance` y `ConsentEvent` tienen su `LedgerSeq`), el anclaje y `jornada-verify` no cambian.
- **Consecuencia:** la disociación por plazo de `Requests` falla cerrado por `compl.ArcoRequest` hasta 33g-1. La de `TimeRecord` ya fallaba cerrado por `org.Employee` (§17), y la de `Account` igual.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Partición.** 33i-1e se parte en 33i-1e-1 (los ocho almacenes de Compliance con actos del titular, PR #458) y 33i-1e-2 (la bitácora, el legal hold, la bitácora de purga y Requests), como lo prevé el encargo cuando no cabe en un PR. Requests no necesita todavía la parte de retención de `Compliance.Contracts`.
- `SUPUESTO:` **El DPA va en esta parte**, aunque su categoría sea `Account`: es un almacén de Compliance, y 33i-1f es Identity. Su titular es el usuario que lo aceptó, que se encuentra por el trabajador con `IEmployeeAccounts`, el mismo puerto que usa Organization (`PREGUNTA ABIERTA` 58).
- `SUPUESTO:` **Rectificación.** Los actos ante el convenio y los consentimientos se rectifican con un acto nuevo (aceptar o rechazar otra vez, revocar), nunca editando la fila, y la postura los sigue: declaran `ByCorrectionEvent`, como lo derivado de §19. El DPA y el trámite ARCO declaran `NotApplicable(LegalObligation)`: son la prueba de un contrato y del procedimiento mismo, y un dato equivocado se corrige con otro acto del procedimiento (`PREGUNTA ABIERTA` 58).
- `SUPUESTO:` **La supresión no procede** (`NotApplicable(LegalObligation)`) en ninguno de los ocho: son la prueba del consentimiento, de la aceptación del convenio, del DPA y del trámite ARCO (08 §4.10).
- `SUPUESTO:` **La disociación por plazo conserva las filas append-only tal cual** (`Of([])`), como lo derivado de §19: 06 §8 dice que, al disociar por R-LAB, las filas seudónimas quedan, y los datos que identifican al trabajador se borran en `org.Employee` (§17). Es distinto del `NotApplicable(SecurityAndIntegrity)` que §20 (PR #456) responde para las filas de la cadena del marcaje (`PREGUNTA ABIERTA` 56).
- `SUPUESTO:` **La disociación de una solicitud ARCO falla cerrado.** Lo único que identifica al titular en la fila, además de su id, es el texto libre (la nota y el motivo de la ampliación). 06 §5.4 deja suprimir la nota limpiándola, pero, como el texto libre de `sched` (§18), eso va por el camino privilegiado de 33g-1 (`PREGUNTA ABIERTA` 57).
- `SUPUESTO:` **Lo que escribe otra persona se retiene, con una marca:** la referencia y el compromiso de la IP de RH en un acto del titular, el motivo de la ampliación, la nota que el titular no escribió en el portal y quién decidió una resolución (`PREGUNTA ABIERTA` 52 a 55). Retener se puede deshacer; entregar no.
- `SUPUESTO:` **Las corridas de una solicitud son del titular.** 08 §4.10 (paso 5) da "la salida del comando con su hash" como evidencia de la medida, así que se entregan, sin quién las corrió.
- `SUPUESTO:` **Bloqueo** (§4, `SUPUESTO` 11), como en §17 a §19: el bloqueo de una resolución ARCO solo registra la resolución, y un bloqueo por plazo falla cerrado hasta BLK-F2-001 (`PREGUNTA ABIERTA` 37).
- **Sin registros** en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: PRV-018 y TST-098 esperan las rebanadas que faltan y 33l-1. No se citan ids de criterios de aceptación.

### `PREGUNTA ABIERTA` (continúan las de §20)

52. **La nota de una solicitud que el titular no presentó en el portal.** Cuando RH o Jornada capturan la solicitud, o la presenta un representante, la nota la escribió otra persona y puede nombrar a terceros. ¿Se entrega? (Así: se retiene, con `requestNoteWithheld`. Recomendación: mantenerlo mientras la nota sea texto libre de quien la captura; si el responsable confirma que solo transcribe lo que pidió el titular, entregarla.)
53. **El motivo de la ampliación.** Lo escribe el responsable, y PRV-018 pide una ampliación justificada. ¿Se entrega en el acceso? (Así: se retiene, con `extensionReasonWithheld`. Recomendación: entregarlo si 33e-2 le comunica el motivo al titular, porque entonces ya no es nada que se le oculte.)
54. **Quién decidió la resolución.** El contenido canónico nombra al usuario que decidió (`decidedBy`), y sin él el titular no puede recalcular el SHA-256 de su resolución. ¿Se entrega el contenido canónico completo, o basta con las decisiones y el hash? (Así: las decisiones y el hash, con `decidedByWithheld`. Recomendación: que la versión 2 del contenido canónico nombre el rol que decide y no el usuario; entonces se puede entregar entero.)
55. **Lo que RH registra en un acto del titular.** En un acto en papel, por CCT o por reglamento interior, el compromiso de la IP es el de la persona de RH que lo registró, y la referencia es texto libre. ¿Se entregan? (Así: se retienen, con su marca; el escaneo del papel sí sale, por su id. Recomendación: mantenerlo.)
56. **La disociación de las filas append-only de `compl`.** ¿Responden `Of([])` ("procede y no hay nada que tocar", 06 §8) o `NotApplicable(SecurityAndIntegrity)`, como responde §20 (PR #456) para las filas de la cadena del marcaje? (Así: `Of([])`. Recomendación: decidirlo una vez para todas las filas append-only con `LedgerSeq` y alinear la rebanada que quede distinta.)
57. **La disociación de una solicitud ARCO.** ¿La nota y el motivo de la ampliación se limpian desde la aplicación (06 §5.4 lo permite para la nota) o por el camino privilegiado de 33g-1? (Así: falla cerrado hasta 33g-1. Recomendación: el camino privilegiado, como el texto libre de `sched`.)
58. **El DPA y la rectificación de lo que es prueba de un trámite.** ¿El DPA es `Account`, con la retención del tenant (R-TEN)? ¿Se rectifican el DPA y el trámite ARCO, aunque la matriz de 08 §4.10 dé "Procede" a la cuenta y a las solicitudes? (Así: `Account` y R-TEN, y la rectificación de los dos es `NotApplicable(LegalObligation)`. Recomendación: mantenerlo. Un DPA mal firmado se corrige aceptando una versión nueva, porque 06 ENT-DpaAcceptance admite una aceptación por versión y tenant; una solicitud ARCO no se edita, y su vida queda en sus eventos.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018 y 08 §4.10 (acceso al convenio, a los consentimientos, a las solicitudes y a la cuenta: "Procede"), D56 (un almacén `Handled` entrega por el mismo contrato) | Los ocho handlers, `ComplianceAccess`, `PersonalDataInventory` | `ArcoAccessExportTests.PRV_018_the_access_delivers_the_agreements_consents_DPA_and_ARCO_requests_of_the_worker_and_nothing_of_a_colleague_HR_or_tenant_B`; `PRV_018_a_worker_without_anything_in_compl_gets_each_of_its_stores_delivered_empty`; `ComplianceAccessTests` (5) |
| Protección de datos de terceros | `ComplianceAccess`, los filtros por trabajador, por solicitud y por usuario | La prueba de integración 1 (los actos, consentimientos y DPA de un colega, la solicitud de Bruno, el texto de RH y quién actuó no salen); `ComplianceAccessTests` |
| 07 §1.3, SEC-003, RLS (nada de otro tenant) | Los filtros de EF, la RLS de `compl`, `TenantScope.Begin` en cada handler | La prueba de integración 1 (la postura, un consentimiento, un DPA y una solicitud con los ids de Ana en B no salen); las pruebas de tenant de `ComplianceHandlersTests` |
| D28 (`IsHeld()` antes de suprimir) | `ComplianceStoreHandler` y los `ExpireAsync` propios: nada se borra, nada se pregunta | `ArcoAccessExportTests.D28_under_a_legal_hold_the_access_still_delivers_and_no_operation_changes_a_row_of_compl_nor_asks_a_hold` |
| 06 §5.1 y §8 (append-only, R-LAB, R-TEN), §4 `SUPUESTO` 11, D56 (falla cerrado lo que no se puede hacer) | `ExpireAsync` de la base, de `ArcoRequestHandler` y de `DpaAcceptanceHandler` | La prueba de D28; `ComplianceHandlersTests` |
| Invariante 9, PRV-002 (sin datos personales en logs) | Los handlers no registran nada | La prueba de integración 1 (los logs no traen el id de Ana ni de su usuario, su nombre, sus folios ni la referencia de RH) |
| D56 (el gate: un almacén `Handled` exige su handler) | `PersonalDataInventory`, `ComplianceModule` | `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests` (Api.Tests) |

### Pruebas

- `tests/Jornada.Modules.Compliance.Tests/Retention/ComplianceAccessTests.cs` (5): los campos exactos de cada registro, que son todas las columnas salvo las excluidas (lo comprueba la reflexión de la entidad), lo retenido con su marca y lo que nunca sale (el titular, el tenant, quién actuó). Una resolución cuyo contenido canónico no se puede leer falla cerrado.
- `tests/Jornada.Modules.Compliance.Tests/Retention/ComplianceHandlersTests.cs` (27), sin SQL, con la sonda del tenant de §19: los pares, su estado en el inventario y su rectificación; el bloqueo que no toca nada; un sujeto sin trabajador que no encuentra nada ni lee; un trabajador que se lee bajo el tenant de la solicitud, y nada con otro tenant abierto; el DPA por el usuario del sujeto o por la cuenta del trabajador; la supresión `NotApplicable(LegalObligation)` sin preguntar al filtro, y la matriz de `ExpireAsync`, por personas y por fecha, sin leer nada.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Compliance.cs` (3), con SQL Server en Testcontainers y el motor real:
  - **Ana con datos en los ocho almacenes**: un acto rechazado en la web y otro aceptado en papel registrado por RH, su postura, el aviso que se le mostró y su consentimiento a la ubicación, el DPA que aceptó su usuario y una solicitud anterior registrada por RH (con nota, ampliación, cinco actos, resolución y dos corridas). Alrededor: los actos, la postura, el aviso y el DPA de un colega, y una solicitud sobre Bruno. En B, la postura, un consentimiento, un DPA y una solicitud con los ids de Ana. El paquete trae 17 elementos (5 de `TimeRecord`, 11 de `Requests` y 1 de `Account`), y las corridas de la entrega cuentan lo mismo.
  - **Un trabajador sin nada en `compl`** (Carla, con cuenta): cada almacén `Delivered` vacío con el digest de `[]`, salvo su propia solicitud de acceso y su resolución.
  - **Con un hold activo sobre Ana** en las tres categorías y el filtro real, en la transacción de la unidad de trabajo, para Ana y Bruno: la supresión no procede y no pregunta; el bloqueo solo registra la resolución; la disociación no toca nada (falla cerrado en `ArcoRequest`, no procede en el DPA); el bloqueo y el borrado por plazo fallan cerrado (el borrado no procede en el DPA); el acceso entrega igual. Ninguna fila de las ocho tablas cambia, en A ni en B, y `compl.PurgeLogEntry` sigue vacía.
- `ArcoAccessExportTests` tiene ahora 19 pruebas (con las tres de §20). `PersonalDataInventoryTests` refleja las líneas nuevas y exige que de `compl` solo sigan pendientes las cuatro de 33i-1e-2.

**Mutaciones**, nueve, cada una detectada y revertida (con el archivo comparado contra su copia y recompilado):

1. `ComplianceStoreHandler` sin `TenantScope.Begin` en el acceso: fallan nueve pruebas de `ComplianceHandlersTests` (los ocho pares y la del DPA).
2. El registro de un acto en papel lleva el compromiso de la IP de RH: falla `ComplianceAccessTests`.
3. La nota de una solicitud sale siempre que el solicitante es el titular, sin importar quién la capturó: falla `ComplianceAccessTests`.
4. La disociación de `compl.ArcoRequest` conserva la fila (`Of([])`) en vez de fallar cerrado: falla la prueba de la matriz de `ExpireAsync`.
5. La supresión procede sin nada que hacer (`Of([])`): falla la prueba de la supresión.
6. Sin registrar `DpaAcceptanceHandler`: falla el gate de Api.Tests.
7. `AgreementAcceptanceHandler` sin el filtro del trabajador: fallan las tres pruebas de integración (sale el acto del colega).
8. `DpaAcceptanceHandler` sin el filtro del usuario: fallan las tres pruebas de integración (sale el DPA del colega).
9. `ArcoRequestEventHandler` con los eventos de todas las solicitudes: fallan las tres pruebas de integración (salen los de Bruno).

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 486.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 235.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 312, con el gate del inventario.
- `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build`: 42.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `ArcoAccessExportTests`: 16 pruebas, tres corridas seguidas en verde; después de fusionar main (con las tres de §20), 19, en verde.
  - Las clases que componen Compliance, cuyas composiciones se validan con `ValidateOnBuild` (el handler del DPA pide `IEmployeeAccounts`, que Compliance registra): 13 clases y 93 pruebas en verde en una corrida (`ArcoSchemaTests`, `AuditTrailTests`, `CorrectionNotificationsTests`, `DailyFactReconciliationTests`, `LegalHoldQueriesTests`, `OrganizationRetentionTests`, `PersonalDataPipelineTests`, `RetentionSchemaTests`, `RiskSignalAdditionTests`, `RoleAssignmentTests`, `SchedulingRetentionTests`, `TenantDataKeyStoreTests` y `WorkdayEndToEndTests`).
  - Los hosts de la API y del Worker: 5 clases y 187 pruebas en verde en una corrida (`StructureEndpointsTests`, `LegalHoldEndpointsTests`, `AuditLogEndpointTests`, `TenantIsolationTests` y `AnchorDailyRootsJobTests`).
- `dotnet format whitespace --verify-no-changes` sobre los archivos C# tocados. Prettier, corrido desde la raíz sobre esta nota, no la toca: `.prettierignore` deja fuera `docs/`.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Acceso ARCO de convenios, consentimientos y solicitudes (33i-1e-1)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD` y `python3 tools/check_banned_packages.py`.

La suite completa de integración no se corrió aquí: necesita más disco del que tiene este entorno. La corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10:** qué entrega el acceso de los actos ante el convenio, los consentimientos, el DPA y las solicitudes ARCO, campo por campo (arriba), y qué se retiene (preguntas 52 a 55).
- **06 §8:** cómo se disocian las filas append-only con `LedgerSeq` y la solicitud ARCO (preguntas 56 y 57).
- **06 ENT-ArcoResolution:** que la versión 2 del contenido canónico nombre el rol que decide (pregunta 54).

### Rollback

Revertir el commit. Sin migraciones, no queda nada en el esquema.

- Las ocho líneas del inventario vuelven a `HandlerPending 33i-1`. Un paquete que se genere después nombra esos almacenes como pendientes; uno ya entregado se queda como su historia.
- Ningún handler de esta parte borra nada: no hay datos que restaurar.
- `AddEmployeeAccounts()` sale de Compliance; Organization lo sigue registrando en los hosts que lo componen.

## 22. Acceso ARCO de las correcciones, las notas y las señales (parte 33i-1b-2)

Es la segunda mitad de la rebanada 33i-1b del punto 14 del plan (§20). **33i-1b-1** (PR #456) entregó el marcaje. Esta parte entrega lo que propone o escribe otra persona sobre el registro del titular: las correcciones, los pasos de su vida, las notas y las señales de riesgo. Con ella, cada almacén de TimeTracking tiene su handler completo, salvo los de 33g-1 (`time.PunchLocation`, `time.PunchNetwork` y `time.RejectedSubmission`) y la selfie de BLK-F1-023. Trae además el MINOR de la revisión de #456. **La §21 es de la parte 33i-1e**, que corre en paralelo: sus `PREGUNTA ABIERTA` son de la 52 a la 59, y las de esta parte empiezan en la 60.

Construye dos cosas:

- los cuatro handlers completos de los cuatro almacenes, cada uno con su acceso (`AccessAsync` y `DeliverAsync`) y todas las operaciones de `IRetentionHandler`: tres de `TimeRecord` (`time.PunchCorrection`, `time.PunchCorrectionEvent` y `time.PunchNote`) y uno de `RiskSignals` (`time.RiskSignal`);
- sus cuatro líneas del inventario, de `HandlerPending 33i-1` a `Handled`.

No tiene migraciones, endpoints, cambios al OpenAPI, tablas, servicios ni paquetes nuevos. `db/security/table-classes.json` y los `packages.lock.json` no cambian.

**Por qué la rebanada tiene sentido aunque no borre nada.** 08 §4.10 pone las correcciones en el registro de jornada ("marcajes, cadena de hashes, correcciones"), y el acceso procede. Sin esta parte, un acceso de `TimeRecord` nombraba las correcciones y las notas como pendientes. El caso difícil está aquí: una corrección la propone casi siempre otra persona (un jefe, RH), y una nota puede ser de quien revisó o resolvió. Esta parte decide, almacén por almacén y campo por campo, qué es del titular y qué es de un tercero.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Base de los almacenes | `TimeTracking/Retention/TimeTrackingStoreHandler.cs` | `Category`, `Rectification` y `SuppressAsync` pasan a ser virtuales, para que un almacén de otra categoría (`RiskSignals`) los sobrescriba. El `SUPUESTO` de sus comentarios nombra la excepción de los marcajes del esqueleto (MINOR, abajo). Nada más cambia. |
| Qué se entrega de cada fila | `TimeTracking/Retention/TimeTrackingAccess.cs` | Un `PersonalDataRecord` por fila del titular de cada almacén nuevo, campo por campo (abajo), con tres marcas de lo retenido: `textWithheld`, `actorEvidenceWithheld` y `riskWithheld`. |
| Los cuatro handlers | `TimeTracking/Retention/TimeTrackingHandlers.cs` | `PunchCorrectionHandler`, `PunchCorrectionEventHandler`, `PunchNoteHandler` y `RiskSignalHandler`. Se registran como `IPersonalDataHandler` en `TimeTrackingModule`. Solo piden el contexto del módulo. |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | Las tres líneas de `TimeRecord` y la de `RiskSignals` pasan a `Handled`. |

Los hosts de la API y del Worker ya componen TimeTracking, así que el gate de D56 encuentra los cuatro handlers sin otro cambio.

### Qué entrega cada almacén

El titular es el trabajador de la solicitud (`SubjectEmployeeId`). Cada almacén entrega las filas de su `EmployeeId`, cualquiera que sea su estado y quienquiera que sea su autor, con un id que entra a `ItemsSha256`. Valen las reglas de §20: no se entrega el tenant, el id del titular, `RowVersion` ni quién hizo un acto (`ProposedByUserId`, `ActorUserId`, `OnBehalfOfUserId`, `AuthorUserId`: es `Audit` y llega con 33i-1e). Sí se entregan el papel del actor en una corrección (`actorRole`) y su tipo (`actorKind`), porque dicen qué parte jugó, no quién era. Los formatos son los de §20.

| Almacén | Filas del titular | Id del registro | Campos | Lo que no se entrega |
|---|---|---|---|---|
| `time.PunchCorrection` | Las correcciones de su registro, en cualquier estado: las que propuso RH o un jefe, las que él pidió o contrapropuso y las que RH resolvió sin su acuerdo. Van en el orden de su jornada | Id de la fila | 22: `workdayDate`, `kind`, `targetPunchId` (su valor original es el de `time.Punch`), `proposedPunchType`, `proposedOccurredAt` con su evidencia (`proposedTimeSource` y `proposedTimeEvidenceStatus`, abajo), `proposedWorkdayDate`, `reasonCode`, `reasonNoteId`, `origin`, `proposedAt`, `parentCorrectionId`, `batchId`, `objectionCaseId`, `isExtemporaneous`, `contentSha256`, `status`, `statusChangedAt`, `responseDueAt`, `appliedAt`, `createdPunchId` | Quién la propuso (`ProposedByUserId`) |
| `time.PunchCorrectionEvent` | Los pasos de la vida de sus correcciones (propuesta, aceptación, rechazo, contrapropuesta, falta de respuesta y resolución de RH), en el orden de la cadena | Id de la fila | 16: `correctionId`, `eventType`, `fromStatus`, `toStatus`, `actorRole`, `contentSha256`; la evidencia del acto (`deviceId`, `ipCommitment`, `reauthAt`) solo cuando actuó el titular (`AffectedEmployee`); `actorEvidenceWithheld`; `noteId`, `evidenceAttachmentId`, `evidenceNoteId`, `ledgerSeq`, `recordedAt`, `actorKind` | Quién actuó o en nombre de quién; la evidencia del acto de otro actor (`actorEvidenceWithheld` cierto si la había) |
| `time.PunchNote` | Las notas sobre sus marcajes y sus correcciones, de cualquier autor, en el orden en que se escribieron | Id de la fila | 8: `kind`, `subjectId`, `commitment`, `text` (según su tipo, abajo), `textWithheld`, `createdAt`, `retainUntil`, `suppressedAt` | La sal (`Salt`), que es el secreto de su compromiso; quién la escribió; el texto de un tipo que no se entrega |
| `time.RiskSignal` (`RiskSignals`) | Las señales de sus marcajes, en el orden en que se registraron | Id de la fila | 7: `punchId`, `reasonCategory` (la categoría del motivo que ve el trabajador, por `ReviewCategory`: `LocationNotVerified`, `TimeNotVerified`, `DeviceNotVerified`, `IdentityNotVerified`, `OutOfSequence` o `ManualReview`), `detectedBy`, `ledgerSeq` (nulo para una señal del propio marcaje), `recordedAt`, `actorKind`, `riskWithheld` (siempre cierto) | El código de la señal (`SignalCode`), su severidad, su peso, su detalle (`DetailJson`) y `ActorUserId` |

**La hora propuesta** nunca va sola (RN-007, D50): cuando la corrección trae una, `proposedTimeSource` es `Unverifiable` y `proposedTimeEvidenceStatus` es `UnanchoredEstimate`, lo mismo que `CorrectionApplier` registra en el marcaje que crea al aplicarla. Es la hora que una persona declara, sin ancla. Si no hay hora propuesta, ambos campos van nulos. Pendiente, rechazada o aplicada, ningún campo la presenta como certificada. El valor vigente (RN-162) no se deriva: el titular lo lee en `time.PunchView` (§20).

**El texto de una nota** se entrega o se retiene según su tipo (06 ENT-PunchNote). Un texto retenido lleva `textWithheld` cierto. Una nota ya suprimida por la retención no tiene texto, y entonces `textWithheld` es falso: no hay nada que retener.

| Tipo | ¿Texto? | Por qué |
|---|---|---|
| `PunchComment` y `PunchAnnotation` | Sí | Son del titular: el comentario de su marcaje y su anotación (D30). |
| `CorrectionReason` | Sí | El motivo de una corrección de su registro. Su compromiso entra en el contenido que el titular acepta o rechaza (`CorrectionLedger.Content`, RN-161), así que ya se le mostró; si él pidió la corrección, lo escribió él. |
| `CorrectionResponse` | Sí | La respuesta a una corrección: su propio rechazo o, si él la pidió, la respuesta de quien aprueba (RN-187), que va dirigida a él. |
| `EmployerResolution` | Sí | La justificación con que RH resolvió sin su acuerdo. RN-164 ordena notificársela: "notificación al trabajador con la justificación". |
| `ResolutionEvidence` | No | La evidencia de esa resolución. RN-164 notifica la justificación, no la evidencia, y la evidencia puede nombrar a terceros (un vigilante, un compañero) (`PREGUNTA ABIERTA` 61). |
| `ReviewComment` | No | El comentario de quien revisó su marcaje. 08 §4.6 deja ver la categoría del motivo "sin detalles de la heurística", y el comentario puede nombrar a terceros (`PREGUNTA ABIERTA` 62). |
| Cualquier otro | No | Un tipo nuevo se retiene hasta que se decida: falla cerrado, y la prueba de los tipos lo exige. |

**La evidencia de un acto** (RN-161: "dispositivo, IP, hash del contenido aceptado; reautenticación") se entrega cuando el acto es del titular, su aceptación o su rechazo como `AffectedEmployee`. Es su dato. Si el acto es de otro actor, como el aprobador de su solicitud o RH al resolver, su dispositivo, el compromiso de su IP y la hora de su reautenticación son de esa persona: se retienen, y `actorEvidenceWithheld` lo dice (`PREGUNTA ABIERTA` 65). El hash del contenido que cada actor vio (`contentSha256`) se entrega siempre, porque prueba qué versión se aceptó o se resolvió.

**Una señal de riesgo** se entrega como 08 §4.6 deja ver un marcaje en revisión: que existe, sobre qué marcaje y la categoría de su motivo. Se retienen el código de la señal, su severidad, su peso y lo que midió el detector, y `riskWithheld` lo dice. Es la regla que §20 aplicó al puntaje (`PREGUNTA ABIERTA` 50): leídos sobre muchos marcajes, delatan el método. `detectedBy` (`Sync` o `Async`) y `ledgerSeq` se entregan porque dicen cuándo se detectó y si la señal tiene su propia entrada en la cadena, no cómo (`PREGUNTA ABIERTA` 63). Un código fuera del catálogo, que la base rechaza, no tiene categoría y va nulo.

### Retención, supresión y bloqueo: cómo falla cerrado

| Almacenes | `SuppressAsync` (resolución) | `ExpireAsync` (plazo) | `BlockAsync` (resolución) | Rectificación |
|---|---|---|---|---|
| `PunchCorrection` (`ContentImmutable`) y `PunchCorrectionEvent` (`AppendOnly`, en la cadena) | `NotApplicable(LegalObligation)` | `Dissociate`: `NotApplicable(SecurityAndIntegrity)`, porque el contenido está en la cadena por el hash de sus eventos (08 §4.4); `Block`: falla cerrado (BLK-F2-001); `Delete`: falla cerrado (R-LAB nunca borra) | Solo se registra la resolución | `ByCorrectionEvent`: una corrección se corrige con otra (RN-160) y la original nunca se toca (D14) |
| `PunchNote` (`Suppressible`) | `NotApplicable(LegalObligation)`: la nota es parte del acto que comenta | `Dissociate`: falla cerrado. Solo el rol de retención suprime el texto y la sal con la disociación del trabajador (06 §8), mientras el compromiso se queda en la cadena; va por el camino privilegiado de 33g-1 (PR #48). `Block` y `Delete`: como arriba | Solo se registra la resolución | `ByCorrectionEvent`, como el resto del registro |
| `RiskSignal` (`AppendOnly` con borrado de retención; `RiskSignals`) | Falla cerrado hasta el camino privilegiado (33g-1, PR #48). 08 §4.10 no tiene fila para la categoría: la matriz no propone nada (`NoMatrixRow`, pregunta 1 de §8), y la resolución autorizada solo puede entregarla (`CK_ArcoCommandRun_MeasureOfCategory`) | `Delete` y `Dissociate`: fallan cerrado hasta 33g-1 (`PREGUNTA ABIERTA` 64). `Block`: falla cerrado (BLK-F2-001) | Solo se registra la resolución | `NotApplicable(CapturedTechnicalDatum)`: la señal la captura el sistema (06 §3.6.1), y el trabajador anota el marcaje (D30) |

- **Falla cerrado** tiene el mismo significado que en §20: una excepción con el motivo, sin datos personales; la tubería revierte la operación de la categoría y no escribe bitácora de purga ni auditoría.
- **`IsHeld()` antes de borrar (D28).** Ningún handler de esta parte borra, así que ninguno consulta el filtro. La prueba con un hold activo sobre las dos categorías del titular lo comprueba. La supresión, el bloqueo y la retención por plazo de los nueve almacenes de `TimeRecord` y de la señal no tocan ninguna fila de sus tablas, en A ni en B. El filtro no se consulta ni una vez, no se escribe ninguna entrada de purga, y el acceso sigue entregando lo que el hold conserva.
- **Ninguna corrección, ningún evento y ninguna señal se tocan.** Las correcciones y sus eventos son append-only: ningún handler los cambia, borra ni disocia. Las tablas siguen bajo `DENY UPDATE, DELETE` donde la norma lo pide, y la cadena de hashes, la raíz diaria, el anclaje y `jornada-verify` no cambian.
- **Consecuencia:** la disociación por plazo de `TimeRecord` sigue fallando cerrado, ahora también por `PunchNote`. Toda operación de retención sobre `RiskSignals`, salvo el bloqueo de una resolución, falla cerrado hasta 33g-1. El comportamiento de la tubería no cambia.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Las correcciones, sus eventos y las notas son `TimeRecord`** (08 §4.10: "correcciones"; las notas son parte del acto que comentan), y **la señal es `RiskSignals`**, como en el inventario de §13.
- `SUPUESTO:` **Solo las filas del titular** (por su `EmployeeId`), quienquiera que sea su autor. Una corrección que el titular propuso o aprobó como jefe sobre el registro de otra persona es de esa persona, y su intervención es `Audit` (33i-1e).
- `SUPUESTO:` **La hora propuesta, como estimación sin ancla.** Se entrega con `Unverifiable` y `UnanchoredEstimate`, como la registra `CorrectionApplier` (RN-007), y nunca como certificada. `ClaimedTimeJcs` (D50) no está en la corrección: es del marcaje offline (BLK-F1-013, §20).
- `SUPUESTO:` **El texto que escribió otra persona se retiene con su marca, salvo el que la norma dirige al titular** (tabla de arriba). Para cada tipo se tomó una sola regla: el texto es del titular (D30), o la norma se lo dirige. Se lo dirige cuando el texto entra al contenido que acepta (RN-161), cuando es la respuesta a lo que él pidió (RN-187) o cuando es la justificación que RH le notifica (RN-164; D14: sin aceptación tácita, la resolución sin su acuerdo se le explica). RN-162 no da al trabajador más que el valor vigente, y ese llega en `time.PunchView`. Retener se puede deshacer; entregar no (`PREGUNTA ABIERTA` 60 a 62).
- `SUPUESTO:` **La evidencia del acto, solo la del titular** (RN-161). `actorRole` y `contentSha256` se entregan siempre (`PREGUNTA ABIERTA` 65).
- `SUPUESTO:` **La sal nunca se entrega.** Es el secreto que protege el compromiso de la nota en la cadena (06 ENT-PunchNote). Sin ella, el titular no puede recomputar el compromiso de su propia nota (`PREGUNTA ABIERTA` 67).
- `SUPUESTO:` **La señal, solo con su categoría** (08 §4.6, la misma regla que el puntaje en §20). La base de los handlers no cambia de comportamiento: `RiskSignalHandler` sobrescribe la categoría, la rectificación, la supresión y la retención por plazo.
- `SUPUESTO:` **La señal espera al camino privilegiado.** La tabla es append-only para la aplicación, y solo el rol de retención borra una fila (06 ENT-RiskSignal). 08 §4.4 y 06 §8, en cambio, la disocian pasado un año ("el hecho encadenado permanece"). Mientras la norma no lo decida, la supresión, el borrado y la disociación fallan cerrado hasta 33g-1 (`PREGUNTA ABIERTA` 64). Esto no descarta ningún marcaje: la señal solo explica por qué uno quedó en revisión (D18).
- `SUPUESTO:` **`PunchNote` espera al camino privilegiado**, como `EmployeePunchState` en §20: es `Suppressible` (06 §5.1), y solo el rol de retención suprime su texto y su sal.
- `SUPUESTO:` **Bloqueo**, como en §17 a §20: el bloqueo de una resolución ARCO solo registra la resolución, y un bloqueo por plazo falla cerrado hasta BLK-F2-001 (`PREGUNTA ABIERTA` 37).
- **Sin registros** en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: PRV-018 y TST-098 esperan las rebanadas que faltan y 33l-1. No se citan ids de criterios de aceptación.

### MINOR de la revisión de #456

La revisión de #456 notó que el `SUPUESTO` "Los seis almacenes son `TimeRecord`" de §20 decía que ninguna fila de `time` nombra a un usuario salvo como autor de un acto. Hay una excepción. Los marcajes provisionales del esqueleto caminante, registrados antes de la parte 2e-4 de BLK-F1-002, guardaron el `UserId` de la persona en `time.Punch.EmployeeId` (`blk-f1-002-organizacion.md` §10: "Las filas viejas guardan el `UserId` en `EmployeeId`"). Como la tabla es append-only, se quedan así.

- **Se corrigió el texto**, sin cambiar el comportamiento: el `SUPUESTO` de §20 y el comentario de `TimeTrackingStoreHandler` nombran la excepción.
- **Qué pasa con esas filas.** Ningún trabajador las encuentra, porque su `EmployeeId` no es el de un expediente, y un sujeto dado por usuario no lee nada. El paquete no las nombra.
- **Por qué no se cambió el código de 33i-1b-1.** Habría que leer `time.Punch` por `UserId` y definir cómo se entregan esas filas, y eso no es trivial. La nota de BLK-F1-002 dice que en `dev` no hay datos reales (`PREGUNTA ABIERTA` 66).

### `PREGUNTA ABIERTA` (continúan las de §21, que llegan a la 58; la 59 no se usa)

60. **Los textos que se entregan.** ¿Confirma el dueño que el acceso entrega el texto del motivo de una corrección (`CorrectionReason`), de la respuesta (`CorrectionResponse`) y de la justificación de RH (`EmployerResolution`), aunque los haya escrito otra persona? (Así: se entregan. El motivo entra al contenido que el titular acepta (RN-161), la respuesta es a lo que él pidió (RN-187) y la justificación se le notifica (RN-164). Recomendación: que 08 §4.10 diga qué textos de terceros alcanza el acceso.)
61. **La evidencia de una resolución.** RN-164 pide justificación y evidencia, pero solo notifica la justificación. El detalle de la corrección (`GET /corrections/{id}`, la lectura de UX-023) ya devuelve al trabajador las dos, con la hora de reautenticación y el nombre de cada actor. ¿Entrega el acceso el texto de `ResolutionEvidence`? (Así: se retiene con su marca, porque puede nombrar a terceros, como el vigilante de la prueba. Recomendación: decidir una sola regla para la pantalla y el acceso. Si el titular tiene derecho a la evidencia en que se funda una resolución sin su acuerdo, entregarla basta con añadir el tipo en `TimeTrackingAccess` y cambiar sus pruebas.)
62. **El comentario de revisión.** ¿Entrega el acceso el texto de un `ReviewComment` sobre el marcaje del titular? (Así: se retiene con su marca, por 08 §4.6 ("sin detalles de la heurística") y porque puede nombrar a terceros. Recomendación: mantenerlo, y que 08 §4.6 diga si el comentario es parte de "la categoría del motivo".)
63. **Las señales en el acceso y en la cadena.** Es la pregunta 50 aplicada a cada señal: ¿se entrega el código, la severidad, el peso o el detalle? (Así: solo la categoría, `detectedBy` y `ledgerSeq`. Recomendación: que 08 §4.10 tenga una fila para `RiskSignals` (pregunta 1 de §8) con "procede: categoría del motivo". **33i-1d-2** debe aplicar la misma regla a la cadena del titular: el cuerpo de `PunchSignalAdded` trae la señal y su severidad, y el de `PunchRecorded` trae el campo `signals` con sus códigos. Si el acceso entrega los cuerpos de la cadena tal cual, deshace esta retención.)
64. **Borrar o disociar las señales.** 06 ENT-RiskSignal dice que solo el rol de retención borra una fila (`PurgeMode = 'Retention'`). 08 §4.4 y 06 §8 la disocian pasado un año, y "el hecho encadenado permanece". ¿Cuál vale, y procede la cancelación del titular sin fila en 08 §4.10? (Así: la supresión, el borrado y la disociación fallan cerrado hasta 33g-1. Recomendación: que 06 §8 diga "disociar" para las señales sin entrada en la cadena y "conservar seudónima" para las que la tienen, y que 33g-1 lo haga en el procedimiento firmado con `IsHeld()` antes.)
65. **La evidencia de otro actor.** El dispositivo, el compromiso de la IP y la reautenticación de quien aprueba o resuelve, ¿son del titular por estar en su registro? (Así: se retienen con su marca; el titular recibe el papel del actor y el hash que vio. El detalle de la corrección devuelve la hora de reautenticación de cada actor, pero no su dispositivo ni el compromiso de su IP, que se quedan en la cadena. Recomendación: retenerlos; son datos de otra persona, y la reautenticación de RH llega como `Audit` con 33i-1e si la matriz lo pide.)
66. **Los marcajes del esqueleto** (MINOR de #456). ¿Existen fuera de desarrollo marcajes con un `UserId` en `time.Punch.EmployeeId`? Si existen, ¿cómo se entregan o se declaran en un acceso? (Así: el acceso no los encuentra ni los nombra. Recomendación: que 33l-1, o la lista de verificación del piloto, cuente en cada ambiente fuera de `dev` los `time.Punch` cuyo `EmployeeId` no está en `org.Employee`. Si son cero, se cierra. Si no, que el acceso de un sujeto con usuario los entregue como `TimeRecord` o los declare, con su prueba.)
67. **La sal de las notas del titular.** Sin la sal, el titular no puede recomputar el compromiso de su propia nota contra la cadena. ¿Se entrega la sal de las notas cuyo texto se entrega? (Así: no se entrega ninguna. Recomendación: decidirlo con 33i-1d-2, que entregará la cadena; si se entrega, que sea solo la de los tipos de la tabla de arriba.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018 y 08 §4.10 (acceso al registro de jornada, "correcciones": "Procede"), D56 (un almacén `Handled` entrega por el mismo contrato) | Los cuatro handlers, `TimeTrackingAccess`, `PersonalDataInventory` | `ArcoAccessExportTests.PRV_018_the_access_delivers_the_punches_corrections_notes_and_signals_of_the_worker_with_the_evidence_of_their_time_and_nothing_of_a_colleague_or_tenant_B`; `PRV_018_a_worker_without_punches_gets_each_store_of_time_delivered_empty`; `TimeTrackingAccessTests` (20) |
| RN-007 y D50 (la hora propuesta con su evidencia, nunca certificada) | `TimeTrackingAccess.Record(PunchCorrection)` | `TimeTrackingAccessTests.D50_a_correction_goes_by_its_id_…`; la prueba de integración 1 |
| RN-161, RN-164, RN-187, D14 y D30 (qué texto y qué evidencia son del titular) | `DeliveredNoteKinds`, `Record(PunchCorrectionEvent)`, `Record(PunchNote)` | `TimeTrackingAccessTests.RN_161_…`, `D30_a_note_goes_with_its_text_…` (los ocho tipos), `D30_every_kind_of_note_is_decided_…`; la prueba de integración 1 |
| 08 §4.6 y D35 (la señal, solo con la categoría de su motivo) | `Record(PunchRiskSignal)`, `ReviewCategory` | `TimeTrackingAccessTests.D35_…` (2); la prueba de integración 1 (sin código, severidad, peso ni detalle) |
| Protección de datos de terceros | `TimeTrackingAccess`, el filtro por `EmployeeId` | La prueba de integración 1 (nada de Bruno; ni quién propuso, escribió o resolvió; ni la evidencia de RH; ni el texto de la revisión o de la evidencia) |
| 07 §1.3, SEC-003, RLS (nada de otro tenant) | Los filtros de EF, la RLS de `time`, `TenantScope.Begin` en la base | La prueba de integración 1 (las filas con el id de Ana en B no salen); las pruebas de tenant de `TimeTrackingHandlersTests` |
| D28 (`IsHeld()` antes de suprimir), D14 y las correcciones append-only | Ningún handler borra, cambia ni disocia | `ArcoAccessExportTests.D28_under_a_legal_hold_the_access_still_delivers_and_no_operation_changes_a_row_of_time_nor_asks_a_hold` |
| 06 §8 (R-LAB), 08 §4.4, §4 `SUPUESTO` 11, D56 (falla cerrado lo que no se puede hacer) | `ExpireAsync` y `SuppressAsync` de los cuatro handlers | La prueba de D28; `TimeTrackingHandlersTests` |
| Invariante 9, PRV-002 (sin datos personales en logs) | Los handlers no registran nada | La prueba de integración 1 (los logs, con EF en `Trace`, no traen los ids, los textos de las notas ni el nombre de un tercero) |
| D56 (el gate: un almacén `Handled` exige su handler) | `PersonalDataInventory`, `TimeTrackingModule` | `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests` (Api.Tests) |

### Pruebas

- `tests/Jornada.Modules.TimeTracking.Tests/Retention/TimeTrackingAccessTests.cs` (20, de ellas 13 nuevas). Cada registro nuevo trae sus campos exactos, en orden, y la reflexión de la entidad comprueba que son todas las columnas salvo las excluidas. Además:
  - la corrección lleva la hora propuesta como `UnanchoredEstimate`, y una que no propone hora la deja nula;
  - el evento lleva la evidencia de la aceptación de la titular y retiene la de RH con su marca;
  - una teoría sobre los ocho tipos de nota, uno de ellos desconocido, comprueba el texto o su marca y que la sal nunca sale; todo tipo del catálogo está decidido, y una nota suprimida no tiene texto ni marca;
  - la señal sale con su categoría y sin código, severidad, peso ni detalle, cada código del catálogo tiene categoría, y uno desconocido no tiene ninguna.
- `tests/Jornada.Modules.TimeTracking.Tests/Retention/TimeTrackingHandlersTests.cs` (34, de ellas 13 nuevas), sin SQL. Las teorías por par pasan de seis a diez. La rectificación de la señal es `NotApplicable(CapturedTechnicalDatum)`. Una prueba nueva comprueba que la supresión de la señal falla cerrado sin consultar el filtro. La matriz de `ExpireAsync` incluye la disociación de la nota y el borrado y la disociación de la señal, que esperan a 33g-1.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.TimeTracking.cs` (3, extendidas), con SQL Server en Testcontainers y el motor real:
  - **Ana con datos en los nueve almacenes y en sus señales.** Tiene tres correcciones: la que propuso RH y ella aceptó con su evidencia, que creó un marcaje; la que invalida uno de sus marcajes, que ella rechazó y RH resolvió con justificación y evidencia; y su contrapropuesta, que el aprobador rechazó. Además, siete eventos, ocho notas (dos de 33i-1b-1 y seis de las correcciones) y dos señales (una del marcaje en revisión y una asíncrona con detalle). Alrededor hay una corrección, un evento, una nota y una señal de Bruno, y en B una fila de cada tabla con el id de Ana. El paquete trae 34 elementos: 32 de `TimeRecord` y 2 de `RiskSignals`, cada categoría con su corrida en `compl.ArcoCommandRun`. Los textos son los de la tabla, y los de la revisión y la evidencia salen retenidos con su marca. El texto del paquete no trae nada de Bruno ni de B, ni al usuario de RH, ni "Pedro Gómez", ni el compromiso de la IP de RH, ni el nombre, la severidad o el peso de una señal. Los logs, con EF en `Trace`, no traen los ids de Ana, de sus correcciones o de su señal, ni los textos de sus notas.
  - **Un trabajador sin marcajes** (Carlos): los nueve almacenes de `TimeRecord` y el de la señal, cada uno `Delivered` vacío.
  - **Con un hold activo sobre las dos categorías de Ana** y el filtro real, para Ana y Bruno. Lo de §20 vale también para las correcciones y la nota. La supresión, el borrado y la disociación de la señal fallan cerrado (33g-1), su bloqueo por plazo también (BLK-F2-001) y su bloqueo por resolución solo se registra. El acceso entrega igual, y ninguna fila de `time` (ahora también `PunchCorrection`, `PunchCorrectionEvent` y `RiskSignal`) cambia, en A ni en B.
- `ArcoAccessExportTests.Attendance.cs`: el selector de handlers acepta la categoría. `PersonalDataInventoryTests` refleja las líneas nuevas y comprueba que `RiskSignals` tiene una sola entrada `Handled`.

**Mutaciones**, seis, cada una detectada y revertida (con el archivo comparado contra su copia y recompilado):

1. Se entrega el texto de un `ReviewComment`: falla la teoría de los tipos de nota.
2. Se entrega la evidencia de cualquier actor: falla la prueba de RN-161.
3. La categoría de la señal es su código: fallan las dos pruebas de D35.
4. La hora propuesta lleva `ServerObserved`: falla la prueba de D50.
5. La disociación de la señal no espera al camino privilegiado (`Of([])`): falla la matriz de retención de `TimeTrackingHandlersTests`.
6. `PunchNoteHandler` lee también las notas `CorrectionReason` de otros trabajadores: falla la prueba de integración 1.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.TimeTracking.Tests -c Release --no-build`: 529.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 454.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 235.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 312, con el gate del inventario.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `ArcoAccessExportTests` (16): tres corridas seguidas en verde sobre el código final, después de las mutaciones.
  - `CorrectionNotificationsTests`, `RiskSignalAdditionTests`, `WorkdayEndToEndTests` y `PersonalDataPipelineTests`, que escriben en las tablas que leen los handlers: 33 en verde. Los handlers nuevos no piden ningún servicio nuevo, así que la composición de los hosts no cambia.
- `dotnet format whitespace --verify-no-changes` sobre los archivos C# tocados. Prettier, corrido desde la raíz sobre esta nota, no la toca: `.prettierignore` deja fuera `docs/`.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Acceso ARCO de las correcciones, notas y señales (33i-1b-2)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD` y `python3 tools/check_banned_packages.py`.

La suite completa de integración no se corrió aquí: necesita más disco del que tiene este entorno. La corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10:** una fila para `RiskSignals` ("procede: categoría del motivo"), y qué entrega el acceso de las correcciones y las notas: qué textos de terceros alcanza, la evidencia del acto solo del titular y la hora propuesta como estimación (preguntas 60, 61, 63 y 65).
- **08 §4.6:** si el comentario de revisión es parte de "la categoría del motivo" (pregunta 62).
- **03 RN-164:** si la evidencia de una resolución se notifica al trabajador con su justificación (pregunta 61).
- **06 ENT-RiskSignal y §8:** borrar o disociar una señal, y quién lo hace (pregunta 64); **06 ENT-PunchNote:** qué tipos de nota son del titular y si su sal se le entrega (preguntas 60 y 67).

### Rollback

Revertir el commit. Sin migraciones, no queda nada en el esquema.

- Las cuatro líneas del inventario vuelven a `HandlerPending 33i-1`. Un paquete que se genere después nombra esos almacenes como pendientes; uno ya entregado se queda como su historia.
- La base de los handlers vuelve a sus miembros no virtuales; los seis handlers de 33i-1b-1 no cambian.
- Ningún handler de esta parte borra ni cambia nada: no hay datos que restaurar.

## 23. Acceso ARCO del aviso de un faltante escalado (parte 33i-1d-2a)

Es la rebanada 33i-1d-2 del punto 14 del plan, partida en dos: Integrity espera la `PREGUNTA ABIERTA` 47 y el aviso no, porque Notifications ya referencia `Compliance.Contracts` y ya tiene handlers desde 33i-1a. Esta parte es **33i-1d-2a**, el aviso. **33i-1d-2b** se queda con `integ.LedgerEntry` e `integ.ChainHead`, cuyas dos líneas siguen `HandlerPending 33i-1`: un acceso de `TimeRecord` las nombra pendientes, nunca "sin datos".

**Numeración.** 33i-1e-1 (PR #458) escribió §21 con las preguntas 52 a 58, y 33i-1b-2 (PR #460), que corrió en paralelo, escribió §22 con las preguntas 60 a 67. Esta sección es §23 y sus preguntas empiezan en la 70: la 59, la 68 y la 69 no se usan.

Construye dos cosas:

- el handler completo de `notif.MissingPunchEscalationNotice` (`Requests`), con su acceso (`AccessAsync` y `DeliverAsync`) y todas las operaciones de `IRetentionHandler`;
- su línea del inventario, de `HandlerPending 33i-1` a `Handled`.

No tiene migraciones, endpoints, cambios al OpenAPI, tablas ni paquetes nuevos. `db/security/table-classes.json` no cambia. Notifications ya referenciaba `Compliance.Contracts`, y el handler solo pide el contexto del módulo: ningún `packages.lock.json` cambia y ninguna composición necesita otro servicio.

**Por qué la rebanada tiene sentido aunque no borre nada.** El aviso es la historia de lo que se avisó de un faltante del titular (RN-025, D59): una fila por ocurrencia y canal, con solo ids y enumeraciones (06 ENT-MissingPunchEscalationNotice). 08 §4.10 da "Procede" al acceso de las solicitudes. 06 §8 lo pone en «Solicitudes e incidencias» (R-LAB con disociación), no en las notificaciones a 90 días, porque sin la fila la conciliación de BLK-F1-021 (parte 21g-2) volvería a avisar. Por eso ninguna medida de retención lo borra y ninguna operación cambia su estado.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Qué se entrega de cada aviso | `Notifications/Retention/NotificationAccess.cs` | `EscalationNoticeId` (`{OccurrenceId}/{Channel}`, su clave en el tenant) y `Record(MissingPunchEscalationNotice)`: un `PersonalDataRecord` por aviso, campo por campo (abajo). |
| El handler | `Notifications/Retention/NotificationHandlers.cs` | `MissingPunchEscalationNoticeHandler`, junto a los dos de la categoría `Notifications`. Reusa `NotificationAccess`, pero no hereda la base de esa categoría (`NotificationStoreHandler`): ella busca al titular por su usuario, borra a los 90 días y no rectifica; el aviso se busca por trabajador, no se borra y se rectifica por corrección. |
| Registro | `NotificationsModule.cs` | Como `IPersonalDataHandler`, con los otros dos. |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | La línea de `Requests` pasa a `Handled`, y su comentario dice que nada la borra. |
| Comentario | `Attendance/Retention/AttendanceHandlers.cs` | "(part 33i-1d-2)" pasa a "(part 33i-1d-2a)". |

Los hosts de la API y del Worker ya componen Notifications, así que el gate de D56 encuentra el handler sin otro cambio.

### Qué entrega el almacén

El titular es el trabajador del faltante (`EmployeeId`), el de la solicitud (`SubjectEmployeeId`). Se entregan todos sus avisos, en cualquier estado (pendiente, sin destinatario, entregado o cerrado), en el orden de la fecha de la jornada, la ocurrencia y el canal; el paquete los ordena después por id. Un sujeto dado solo por usuario no encuentra nada y no se lee nada: los destinatarios (el jefe o RH) no se guardan en el aviso.

| Campo | Columna | Forma | Nota |
|---|---|---|---|
| `occurrenceId` | `OccurrenceId` | id | La ocurrencia del faltante. Con el `occurrenceId` de `att.MissingPunch` (§19) enlaza el aviso con su faltante. |
| `channel` | `Channel` | texto | `Web`. |
| `missingPunchId` | `MissingPunchId` | id | La fila de Attendance al crear el aviso: el id del registro de `att.MissingPunch`. |
| `workdayDate` | `WorkdayDate` | fecha civil (`2026-09-17`) | Nunca un instante. |
| `missingType` | `MissingType` | texto | `ClockIn`, `ClockOut`, `BreakStart` o `BreakEnd`. |
| `recipientCategory` | `RecipientCategory` | texto | `Manager` o `Hr`: la pista de enrutamiento del evento, nunca quién recibió el aviso (`PREGUNTA ABIERTA` 70). |
| `status` | `Status` | texto | `Pending`, `Unroutable`, `Delivered` o `Closed`. |
| `attempts` | `Attempts` | entero | Los intentos que decidieron algo (`PREGUNTA ABIERTA` 70). |
| `lastAttemptAt` | `LastAttemptAtUtc` | instante o nulo | |
| `deliveredAt` | `DeliveredAtUtc` | instante o nulo | Solo si se entregó. |
| `closedReason` | `ClosedReason` | texto o nulo | `Resolved`, si el faltante se resolvió antes de entregarse el aviso. |
| `createdAt` | `CreatedAtUtc` | instante | |
| `updatedAt` | `UpdatedAtUtc` | instante o nulo | El último cambio de estado. |

No se entregan:

- el tenant ni el trabajador (`TenantId`, `EmployeeId`), que nombra el paquete;
- quién creó o cambió la fila (`CreatedByUserId`, `UpdatedByUserId`): es `Audit` (§2) y llega con 33i-1e. Hoy el sistema crea y cambia los avisos sin autor, pero una fila con autor tampoco lo entrega;
- `RowVersion`, el control de concurrencia, que no es dato personal;
- `IsFinal`, que no es columna: se deriva del estado.

**Sin datos de terceros.** Los destinatarios no están en la fila, y sus notificaciones (la N-14 escalada, con `SubjectType` `MissingPunchOccurrence`) son de ellos: este handler no las lee. Las notificaciones del titular salen por los handlers de 33i-1a, que tampoco entregan las ajenas. La prueba de integración lo comprueba con la notificación que el jefe recibió sobre Ana.

Los instantes van en UTC al milisegundo (06 §1: `datetime2(3)`), la fecha de la jornada como fecha civil ISO, los intentos como entero y las enumeraciones como su nombre, tal como se guardan. Una columna sin valor va como nulo.

### Retención, supresión y bloqueo: cómo falla cerrado

06 §8 da a «Solicitudes e incidencias» la política R-LAB con disociación ("notas borradas"). Para las solicitudes, la matriz ARCO de 08 §4.10 da la cancelación por improcedente, con bloqueo y la obligación legal como fundamento. Por eso:

| Operación | Qué hace | Por qué |
|---|---|---|
| `SuppressAsync` (resolución) | `NotApplicable(LegalObligation)`, sin leer ni preguntar al filtro | La cancelación de una solicitud no procede (08 §4.10). Además, sin la fila la conciliación volvería a avisar. |
| `BlockAsync` (resolución) | Solo registra la resolución (`Of([])`) | §4, `SUPUESTO` 11, como en §17 a §20. |
| `ExpireAsync` con `Dissociate` | No toca nada (`Of([])`): la fila seudónima se queda | El aviso no tiene notas ni texto libre, solo ids y enumeraciones, y lo que identifica al trabajador se borra en `org.Employee` (§17). Como no escribe, no necesita el camino privilegiado de 33g-1 (`PREGUNTA ABIERTA` 72). |
| `ExpireAsync` con `Block` | Falla cerrado (BLK-F2-001) | El estado `Blocked` llega con el plazo. |
| `ExpireAsync` con `Delete` | Falla cerrado (R-LAB nunca borra) | Y sin la fila la conciliación daría el aviso otra vez. |

- **Falla cerrado** es lanzar una excepción con el motivo (la parte que lo cierra, sin datos personales). La tubería revierte toda la operación de la categoría y no escribe ni la bitácora de purga ni la auditoría.
- **`IsHeld()` antes de borrar (D28).** El handler no borra, así que no pregunta al filtro. Lo comprueba la prueba con un hold activo sobre las solicitudes de Ana, con el filtro real de `Requests`, que sí retiene a Ana y no a Bruno:
  - la supresión, el bloqueo y la retención por plazo, por personas y por fecha, no tocan ninguna fila de `notif.MissingPunchEscalationNotice`, `notif.Notification` ni `notif.NotificationDelivery` (cada columna, con su `RowVersion`, en A y en B);
  - el filtro no se consulta ni una vez y no se escribe ninguna entrada de purga;
  - el acceso sigue entregando los dos avisos.
- **Ninguna operación cambia el aviso ni rompe la conciliación.** Ninguna escribe: el estado, los intentos y las fechas quedan como estaban. Una prueba de `MissingPunchEscalationNoticeTests` lo comprueba sobre el flujo real:
  - entrega el evento;
  - corre todas las operaciones del handler sobre el titular y sobre su jefe;
  - comprueba que el aviso sigue igual;
  - comprueba que el evento otra vez, y la entrega tal como la reintenta la conciliación (`Unchanged`), no crean un segundo aviso.
- **Consecuencia:** en `Requests`, el aviso se suma a los cuatro almacenes ARCO de 33i-1e-1 (§21, PR #458). Su disociación por plazo no toca nada; la de `compl.ArcoRequest` falla cerrado hasta 33g-1, así que la de la categoría sigue fallando cerrado, como en `main`. Ningún job de retención corre todavía, así que el comportamiento de la tubería no cambia.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Partición.** 33i-1d-2 se parte en 33i-1d-2a (el aviso, PR #461) y 33i-1d-2b (Integrity). Integrity espera la `PREGUNTA ABIERTA` 47, que decide el dueño; el aviso no depende de ella. El plan, la tabla de §16 y §19 lo dicen.
- `SUPUESTO:` **La categoría es `Requests`** (06 §8: «Solicitudes e incidencias», D59), como ya lo decía el inventario desde BLK-F1-021 parte 21g-1. El titular es el trabajador del faltante: la fila no nombra a ningún usuario salvo como autor (`Audit`), así que un sujeto dado solo por usuario no encuentra nada y no se lee nada.
- `SUPUESTO:` **Solo los avisos del titular** (por su `EmployeeId`). Los avisos de las personas a cargo de un jefe son de ellas. Que el jefe los recibió está en sus notificaciones, que 33i-1a entrega como "sobre otra persona", con los valores retenidos.
- `SUPUESTO:` **Toda la fila, menos lo de `Audit`.** La categoría de enrutamiento y los intentos se entregan: no nombran a nadie ni dejan inferir quién recibió el aviso. La categoría es la pista del evento, la entrega revalida a los destinatarios (puede acabar en RH aunque diga `Manager`), y quién es su jefe el titular ya lo recibe de `org` (§17). Los intentos solo cuentan las veces que se decidió algo (`PREGUNTA ABIERTA` 70).
- `SUPUESTO:` **Rectificación por evento de corrección.** Para las solicitudes, la matriz de 08 §4.10 da la edición con auditoría, o la corrección si toca un registro cerrado. El aviso copia la fecha y el tipo del faltante, que son el registro de la jornada: un dato inexacto se rectifica corrigiendo ese registro (D14, PRV-019), y un aviso todavía pendiente de una ocurrencia que la corrección resuelve se cierra como `Resolved`. Nadie edita un aviso a mano: es la historia de lo que se avisó. Por eso declara `ByCorrectionEvent`, como `att.MissingPunch` (§19) (`PREGUNTA ABIERTA` 71).
- `SUPUESTO:` **La disociación conserva el aviso.** No tiene notas, y 06 no dice que se borre con la disociación, a diferencia de `time.EmployeePunchState` (§20). Así que la fila seudónima se queda, como lo derivado de §19 (`PREGUNTA ABIERTA` 72). Esto responde `PA-021-30` de la nota de BLK-F1-021: el handler ya no espera, y nada borra ni disocia el aviso.
- `SUPUESTO:` **Bloqueo** (§4, `SUPUESTO` 11), como en §17 a §20: el bloqueo de una resolución ARCO solo registra la resolución, y un bloqueo por plazo falla cerrado hasta BLK-F2-001 (`PREGUNTA ABIERTA` 37).
- **Sin registros** en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: PRV-018 y TST-098 esperan las rebanadas que faltan y 33l-1. No se citan ids de criterios de aceptación.

### `PREGUNTA ABIERTA` (continúan las de §22, que llegan a la 67; la 68 y la 69 no se usan)

70. **La categoría de enrutamiento y los intentos en el acceso.** ¿Entrega el acceso `recipientCategory` (`Manager` o `Hr`) y `attempts`? (Así: se entregan. Son datos del aviso del titular y no nombran a nadie: la categoría es la pista del evento, no quién lo recibió. Recomendación: mantenerlo. Si el dueño decide que la categoría deja inferir demasiado, basta quitarla de `NotificationAccess.Record` y de sus pruebas; 08 §4.10 puede decirlo.)
71. **Cómo se rectifica el aviso.** La matriz de 08 §4.10 da a las solicitudes la edición con auditoría, o la corrección si toca un registro cerrado. ¿Declara el aviso `ByCorrectionEvent` o `ByAuditedEdit`? (Así: `ByCorrectionEvent`, porque lo que dice el aviso lo copió del registro de la jornada, y el aviso nunca se edita. Recomendación: mantenerlo; 08 §4.10 puede nombrar el aviso entre lo que se rectifica por corrección.)
72. **El aviso al disociar.** Al disociar al trabajador por R-LAB, ¿el aviso se conserva seudónimo, o lo borra `retention.usp_DissociateEmployee` como a `time.EmployeePunchState`? (Así: se conserva. Recomendación: conservarlo mientras `att.MissingPunch` conserve su ocurrencia (§19, pregunta 49), porque sin el aviso la conciliación avisaría otra vez de una ocurrencia escalada. Si 06 §8 decide borrarlo, va en el procedimiento firmado de 33g-1, en el mismo acto que el faltante.)
73. **Un índice por trabajador.** El acceso lee los avisos del titular con `EmployeeId = @worker`, y la tabla no tiene índice por `(TenantId, EmployeeId)`: su llave es la ocurrencia y su único índice es el de los reintentos. Hoy recorre los avisos del tenant, uno por ocurrencia escalada. ¿Hace falta un índice? (Así: sin índice ni migración. Recomendación: medirlo con el volumen del piloto, porque el acceso es raro y la tabla crece despacio. Si hace falta, un índice `(TenantId, EmployeeId)` en una migración _expand_ de Notifications, con su línea en 06.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018 y 08 §4.10 (acceso a las solicitudes: "Procede"), D56 (un almacén `Handled` entrega por el mismo contrato) | `MissingPunchEscalationNoticeHandler`, `NotificationAccess`, `PersonalDataInventory` | `ArcoAccessExportTests.PRV_018_the_access_delivers_the_notices_of_the_escalated_missing_punches_of_the_worker_and_nothing_of_their_recipients_her_colleague_or_tenant_B`; `PRV_018_a_worker_without_an_escalated_missing_punch_gets_the_store_of_the_notices_delivered_empty`; `NotificationAccessTests` (3 nuevas) |
| Protección de datos de terceros | `NotificationAccess`, el filtro por `EmployeeId` | La prueba de integración 1: nada del aviso de Bruno, ni de la notificación del jefe, ni de quién cambió un aviso |
| 07 §1.3, SEC-003, RLS (nada de otro tenant) | Los filtros de EF, la RLS de `notif`, `TenantScope.Begin` en el acceso | La prueba de integración 1 (el aviso con el id de Ana en B no sale); la prueba de tenant de `EscalationNoticeHandlerTests` |
| D28 (`IsHeld()` antes de suprimir), RN-025 y D59 (un aviso por ocurrencia, sin recordatorios) | El handler: nada se borra ni se cambia, nada se pregunta | `ArcoAccessExportTests.D28_under_a_legal_hold_the_access_still_delivers_and_no_notice_is_suppressed_blocked_dissociated_or_erased_by_term_nor_a_hold_asked`; `MissingPunchEscalationNoticeTests.The_ARCO_handler_of_the_notice_delivers_it_to_its_worker_and_no_operation_of_ARCO_or_of_the_term_moves_it_so_the_event_again_gives_no_second_notice` |
| 06 §8 (R-LAB con disociación), §4 `SUPUESTO` 11, D56 (falla cerrado lo que no se puede hacer) | `ExpireAsync`, `SuppressAsync` y `BlockAsync` del handler | `EscalationNoticeHandlerTests`; la prueba de D28 |
| Invariante 9, PRV-002 (sin datos personales en logs) | El handler no registra nada | La prueba de integración 1: los logs, con EF en `Trace`, no traen el id de Ana, su usuario, sus ocurrencias ni su faltante |
| D56 (el gate: un almacén `Handled` exige su handler) | `PersonalDataInventory`, `NotificationsModule` | `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests` (Api.Tests) |

### Pruebas

- `tests/Jornada.Modules.Notifications.Tests/Retention/NotificationAccessTests.cs` (3 nuevas):
  - los trece campos exactos de un aviso entregado, en orden, que son todas las columnas salvo las cinco excluidas (lo comprueba la reflexión de la entidad), con sus valores, la fecha como fecha civil y los instantes al milisegundo; ni el titular, ni el tenant, ni el autor;
  - un aviso cerrado por resuelto (sin `deliveredAt`, con `closedReason`);
  - un aviso pendiente (sin intentos ni cambios).
- `tests/Jornada.Modules.Notifications.Tests/Retention/EscalationNoticeHandlerTests.cs` (6), sin SQL, con la sonda de §19:
  - el par y su rectificación;
  - el bloqueo que no toca nada;
  - un sujeto sin trabajador que no encuentra nada ni lee;
  - un trabajador que se lee bajo el tenant de la solicitud, y nada con otro tenant abierto;
  - la supresión `NotApplicable(LegalObligation)` sin preguntar al filtro;
  - la matriz de `ExpireAsync`, por personas y por fecha, sin leer nada.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.EscalationNotice.cs` (3), con SQL Server en Testcontainers y el motor real:
  - **Ana con dos avisos:** uno entregado a su jefe en el segundo intento (cambiado por RH) y uno de RH cerrado porque su faltante se resolvió (creado por RH). Alrededor: un aviso pendiente de Bruno, la notificación que el jefe recibió sobre Ana con su push y, en B, un aviso con el id de Ana y una notificación de su usuario. El almacén sale `Delivered` con los dos avisos, campo por campo; las notificaciones de Ana salen vacías; nada de lo demás sale ni llega a un log.
  - **Un trabajador sin avisos** (Carlos): el almacén `Delivered` vacío, con el digest de `[]`.
  - **Con un hold activo sobre las solicitudes de Ana** y el filtro real, para Ana y Bruno: la supresión no procede y no pregunta; el bloqueo solo registra la resolución; la disociación no toca nada; el bloqueo y el borrado por plazo fallan cerrado; el acceso entrega igual. Ninguna fila de las tres tablas de `notif` cambia, ni en A ni en B.
- `tests/Jornada.IntegrationTests/MissingPunchEscalationNoticeTests.cs` (1 nueva): el handler en el flujo real del aviso (arriba). La clase tiene ahora 12 pruebas.
- `ArcoAccessExportTests` tiene ahora 22 pruebas, con las de #458 (19 en la rama antes de fusionar `main`). `PersonalDataInventoryTests` refleja la línea nueva (dos pruebas cambian).

**Mutaciones**, siete, cada una detectada y revertida (con el archivo comparado contra su copia y recompilado):

1. El acceso sin `TenantScope.Begin`: falla la prueba de tenant de `EscalationNoticeHandlerTests`.
2. El registro lleva quién cambió el aviso (`updatedByUserId`): falla la prueba de campos de `NotificationAccessTests`.
3. La supresión dice que procede (`Of([])` en vez de `NotApplicable`): falla la prueba de supresión de `EscalationNoticeHandlerTests`.
4. El borrado por plazo se acepta como la disociación: falla la matriz de retención de `EscalationNoticeHandlerTests`.
5. La lectura sin el filtro del trabajador (todos los avisos del tenant): falla la prueba de integración 1, con tres avisos en vez de dos.
6. La línea vuelve a `HandlerPending 33i-1` en el inventario: fallan dos pruebas de `PersonalDataInventoryTests` y el gate de Api.Tests.
7. Sin registrar el handler: falla el gate de Api.Tests.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.Notifications.Tests -c Release --no-build`: 429.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 486 con lo de #458 y #460 (454 antes de fusionar `main`).
- `dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build`: 486 (solo cambia un comentario).
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 235.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 312, con el gate del inventario.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `ArcoAccessExportTests` (19 antes de fusionar `main`): tres corridas seguidas en verde sobre el código final; tras fusionar #458 y #460, las 22 de la clase en verde junto con `MissingPunchEscalationNoticeTests`.
  - `MissingPunchEscalationNoticeTests` (12).
  - Las diez clases que componen Notifications o levantan los hosts que la registran (`CorrectionNotificationsTests`, `NotificationRetentionTests`, `StructureEndpointsTests`, `WorkdayEndToEndTests`, `MissingPunchEscalationNoticeTests`, `MissingPunchNoticeReconciliationTests`, `NotificationSchemaTests`, `PersonalDataPipelineTests`, `NotificationCenterTests` y `LegalHoldEndpointsTests`): 239 en verde en una corrida. El handler solo pide `NotificationsDbContext`, así que la corrida es una garantía de más.
- `dotnet format whitespace --verify-no-changes` sobre los archivos C# tocados. Prettier, corrido desde la raíz sobre esta nota, no la toca: `.prettierignore` deja fuera `docs/`.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Acceso ARCO del aviso de un faltante escalado (33i-1d-2a)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD` y `python3 tools/check_banned_packages.py`.

La suite completa de integración no se corrió aquí: necesita más disco del que tiene este entorno. La corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10:** qué entrega el acceso del aviso, campo por campo (arriba), si entrega la categoría de enrutamiento y los intentos (pregunta 70), y que el aviso se rectifica corrigiendo el registro de la jornada (pregunta 71).
- **06 §8 y ENT-MissingPunchEscalationNotice:** que la disociación conserva el aviso seudónimo (pregunta 72) y, si se decide, el índice por trabajador (pregunta 73).
- **Nota de BLK-F1-021:** que `PA-021-30` queda respondida por esta parte (el handler ya no espera, y nada borra ni disocia el aviso). Esta parte no la edita, como las rebanadas anteriores no editaron las notas de otros bloques.

### Rollback

Revertir el commit. Sin migraciones, no queda nada en el esquema.

- La línea del inventario vuelve a `HandlerPending 33i-1`. Un paquete que se genere después nombra el almacén como pendiente; uno ya entregado se queda como su historia.
- Ningún `packages.lock.json` cambió, así que no hay nada que devolver.
- El handler no borra ni cambia nada: no hay datos que restaurar, y la conciliación del aviso sigue igual.

## 24. Acceso ARCO de la bitácora, el legal hold y la purga (parte 33i-1e-2a)

**Numeración.** Las secciones §22 y §23 y las preguntas 60 a 67 y 70 a 73 son de los PR #460 (33i-1b-2) y #461 (33i-1d-2a), que se escribieron en paralelo con este y ya están en `main`. Esta sección es §24 y sus preguntas empiezan en la 80: las 74 a 79 no se usan.

Es la rebanada 33i-1e-2 del punto 14 del plan, partida en dos porque sus seis almacenes de dos módulos pasaban de 1 500 líneas por PR (`SUPUESTO` abajo). Esta parte es **33i-1e-2a**: los cuatro almacenes de Compliance de `Audit` y `Network`. **33i-1e-2b** se queda con `req.ApprovalStep` y `req.RequestNote`, cuyas dos líneas siguen `HandlerPending 33i-1`.

Construye tres cosas:

- los cuatro handlers completos, cada uno con su acceso (`AccessAsync` y `DeliverAsync`) y todas las operaciones de `IRetentionHandler`:
  - de `Audit`: `compl.AuditEntry`, `compl.LegalHold` y `compl.PurgeLogEntry`;
  - de `Network`: `compl.AuditEntryNetwork`;
- sus cuatro líneas del inventario, de `HandlerPending 33i-1` a `Handled`;
- en la base de §21, lo que los cuatro necesitan sin duplicarla: `SuppressAsync` pasa a ser virtual, los usuarios del titular se leen con un solo método (`UsersAsync`, que ahora usan el DPA, la bitácora y su red) y la supresión que espera el camino privilegiado falla cerrado con un solo motivo (`SuppressionPending`).

No tiene migraciones, endpoints, cambios al OpenAPI, tablas ni paquetes nuevos. `db/security/table-classes.json` no cambia. Compliance no gana referencias: la bitácora y su red leen las cuentas con `IEmployeeAccounts`, como el DPA. Ningún `packages.lock.json` cambia.

**Por qué la rebanada tiene sentido aunque no borre nada.** La bitácora es append-only y encadenada (`jornada-audit/v1`, 05 §5.2); el legal hold es el registro de un litigio o una inspección (D28) y vive lo que vive el tenant; la bitácora de purga es la prueba de cada borrado (PRV-026: se vuelve a aplicar después de restaurar). 08 §4.10 da a las bitácoras de auditoría y seguridad el acceso de "la parte que identifica al titular", ninguna rectificación y una cancelación improcedente durante su retención de seguridad. A la red (IP y agente de usuario) le da el acceso, ninguna rectificación (dato técnico capturado) y una cancelación que procede salvo disputa o legal hold, que es un borrado y va por el camino privilegiado de 33g-1.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Base de los almacenes de `compl` | `Compliance/Retention/ComplianceStoreHandler.cs` | La de §21, con `SuppressAsync` virtual, `UsersAsync` (el usuario del sujeto, si lo trae, y el que `identity.TenantMembership` vincula a su trabajador en el tenant, cualquiera que sea su estado) y `SuppressionPending`. |
| Qué se entrega de cada fila | `Compliance/Retention/ComplianceAccess.cs` | Cuatro registros nuevos, campo por campo (abajo). |
| Los cuatro handlers | `Compliance/Retention/ComplianceAuditHandlers.cs` | Se registran como `IPersonalDataHandler` en `ComplianceModule`. El del legal hold y el de la purga solo piden el contexto del módulo; la bitácora y su red piden además `IEmployeeAccounts`, que Compliance ya registra (§21). |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | Las cuatro líneas pasan a `Handled`. Las de `req` siguen pendientes, ahora para 33i-1e-2b. |
| El mundo de prueba | `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Audit.cs` (nuevo) | Las tres pruebas de integración (abajo). |

Los hosts de la API y del Worker ya componen Compliance, así que el gate de D56 encuentra los cuatro handlers sin otro cambio.

### Qué entrega cada almacén

El titular es el trabajador de la solicitud (`SubjectEmployeeId`). Sus usuarios son los de `UsersAsync`. El paquete escribe los registros de cada almacén en el orden ordinal de sus ids (§16); el orden en que los lee cada handler, que se prueba sin el paquete, va en la tabla.

| Almacén | Filas del titular | Id del registro | Campos | Lo que se retiene o no se entrega |
|---|---|---|---|---|
| `compl.AuditEntry` | Las entradas donde actuó un usuario suyo (`ActorUserId`) y las que son sobre su trabajador (`EntityType = 'Employee'` con su id: la entidad de toda acción sobre un trabajador es el trabajador, BLK-F1-003 parte 3c-3b, la misma que lee el alcance estrecho de la bitácora), por `seq` | Id de la fila (entero) | `seq`, `occurredAt`, `actorKind`, `action`, `entityType`, `titularActed`, `aboutTitular`; cuando actuó él: `actorUserId`, `actorRole`, `supportGrantId`, `ipCommitment`; cuando es sobre él: `scope` y `changes` (el JSON tal como se guarda: un campo personal solo con su digest) y `reason` (texto de catálogo) | Quién actuó, cuando no fue él: el usuario, el rol, la concesión de soporte y el compromiso de su IP (nulos y `actorWithheld`, verdadero si había algo). Lo que trata una acción suya sobre otra cosa (nulos y `contentWithheld`): puede describir a otra persona. Nunca `EntityId` (sobre él es su trabajador, que nombra el paquete; si no, se retiene con lo demás) ni los hashes de la cadena (`PrevHash`, `EntryHash`). |
| `compl.AuditEntryNetwork` | La red de las entradas donde actuó un usuario suyo, por `seq` de la entrada | Id de la entrada (el mismo de su registro en `compl.AuditEntry`) | `ipAddress` (texto canónico, ADR-004: una IPv4 mapeada en IPv6 es su IPv4), `userAgent`, `retainUntil` | La red de una entrada donde actuó otra persona, aunque sea sobre él. La sal del compromiso (`IpSalt`). |
| `compl.LegalHold` | Los holds sobre su trabajador (`ScopeType = 'Employee'`), activos o levantados, por la fecha en que se pusieron | Id del hold | `scopeType`, `periodFrom`, `periodTo`, `categories` (las de `compl.LegalHoldCategory`, como texto JSON en orden ordinal), `status`, `placedAt`, `releasedAt`, `createdAt`, `updatedAt` | La referencia del caso (`caseReferenceWithheld`), el motivo (`reasonWithheld`), quién lo puso (`placedByWithheld`, siempre verdadero) y, si se levantó, quién y por qué (`releasedByWithheld`, `releaseReasonWithheld`). Los holds de un centro, una razón social o el tenant, aunque lo cubran. |
| `compl.PurgeLogEntry` | Las entradas que nombran a su trabajador (`SubjectRef`) o que responden a una solicitud ARCO sobre él (`ArcoRequestId`), por id | Id de la fila (entero) | `retentionRunId`, `arcoRequestId`, `dataCategory`, `store`, `action`, `itemCount`, `itemsSha256`, `recordedAt` | `SubjectRef` (su id, que nombra el paquete). Las entradas de una corrida que no nombran a nadie ni responden a una solicitud suya: juntan a varias personas. |

Lo demás sigue la forma de §21: los instantes en UTC al milisegundo, los días como fecha, los conteos y las secuencias como entero, los ids como id, los hashes y compromisos en hexadecimal en minúsculas, y cada marca `…Withheld` verdadera solo cuando había algo que retener.

**El acceso no se ve a sí mismo en la bitácora.** Las entradas que escribe el trámite (`ArcoAccessRequested`, `ExportRequested`, `PersonalDataProcessed`) son de quien lo opera y su entidad es la solicitud o la exportación, no el trabajador: no salen (pregunta 80).

### Retención, supresión y bloqueo: cómo falla cerrado

06 §8 da a la bitácora y a la bitácora de purga la política R-AUD (5 años; solo `retention.usp_PurgeAuditOlderThan` y los procedimientos de retención borran), a la red de la bitácora la R-IP (un año, y solo `jornada_retention_role` borra: la aplicación solo inserta) y al legal hold la vida del tenant. Por eso:

| Almacenes | Rectificación | `SuppressAsync` (resolución) | `ExpireAsync` (plazo) | `BlockAsync` (resolución) |
|---|---|---|---|---|
| `AuditEntry`, `PurgeLogEntry` | `NotApplicable(SecurityAndIntegrity)` | `NotApplicable(SecurityAndIntegrity)` | `Dissociate`: no toca nada (las filas seudónimas se conservan y la cadena queda intacta); `Delete`: falla cerrado (33g-1, **[#48]**); `Block`: falla cerrado (BLK-F2-001) | Solo se registra la resolución |
| `LegalHold` | `NotApplicable(SecurityAndIntegrity)` | `NotApplicable(LegalObligation)` | `Dissociate` y `Delete`: `NotApplicable(LegalObligation)` (vive lo que el tenant); `Block`: falla cerrado (BLK-F2-001) | Solo se registra la resolución |
| `AuditEntryNetwork` | `NotApplicable(CapturedTechnicalDatum)` | Falla cerrado: el borrado va por los procedimientos firmados de 33g-1 (**[#48]**) | `Dissociate` y `Delete`: fallan cerrado (33g-1, **[#48]**); `Block`: falla cerrado (BLK-F2-001) | Solo se registra la resolución |

- **Falla cerrado** es lanzar una excepción con el motivo (la parte que lo cierra, sin datos personales). La tubería revierte toda la operación de la categoría y no escribe ni la bitácora de purga ni la auditoría.
- **`IsHeld()` antes de borrar (D28).** Ningún handler de esta parte borra, así que ninguno pregunta al filtro. La supresión de la red, cuando exista, la harán los procedimientos de 33g-1, que preguntan `IsHeld()` antes de borrar, como la de `time.PunchNetwork`. La prueba con un hold activo sobre el titular en `Audit` y `Network` lo comprueba: ninguna operación toca una fila de las cinco tablas (la bitácora, su red, el hold, sus categorías y la purga) ni de las corridas (cada columna, con el `RowVersion` del hold, en A y en B), el filtro no se consulta ni una vez y el acceso sigue entregando lo que el hold conserva.
- **Ninguna tabla probatoria se toca.** Ningún handler cambia, borra ni disocia una fila de la bitácora, del hold o de la purga, y sus disparadores lo rechazarían de todos modos. La cadena de la bitácora, el anclaje y `jornada-verify` no cambian.
- **Consecuencia:** la cancelación de `Network` y su retención por plazo fallan cerrado por `compl.AuditEntryNetwork` hasta 33g-1 (ya fallaban por `time.PunchNetwork` y `time.RejectedSubmission`, pendientes ahí), y el borrado por plazo de `Audit` falla cerrado hasta 33g-1.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Partición.** 33i-1e-2 se parte en 33i-1e-2a (los cuatro almacenes de Compliance, PR #463) y 33i-1e-2b (`req.ApprovalStep` y `req.RequestNote`), como lo prevé el encargo cuando no cabe en un PR. Va primero la mitad de Compliance porque: (1) todo queda en el módulo, con el mismo contexto, la misma base y `ComplianceAccess`, sin referencias nuevas ni cambios de `packages.lock.json` (Requests tendrá que referenciar `Compliance.Contracts`, como TimeTracking en #456, y eso cambia los lockfiles del módulo, de los hosts y de las pruebas); (2) fija cómo `Audit` entrega al actor (retenido si no es el titular), la regla que seguirá quien decide un paso de aprobación (`DecidedByUserId`); y (3) qué se entrega del texto de una nota depende de lo que responda §22 (#460) para las notas de terceros. La regla de arquitectura deja a Requests usar la parte de retención de `Compliance.Contracts` (`Core("Requests", …).Port("Requests", "Compliance", …)`), así que 33i-1e-2b no está bloqueada.
- `SUPUESTO:` **Qué entradas de la bitácora son del titular:** las que escribió un usuario suyo y las que son sobre su trabajador (`Employee`). Una entrada sobre otro registro suyo (un marcaje, una corrección, una aprobación, una solicitud ARCO, un hold) solo sale si él actuó (`PREGUNTA ABIERTA` 80).
- `SUPUESTO:` **Lo que §17 a §21 dejaron para `Audit`** (quién creó, cambió, aprobó, registró o decidió una fila, en sus columnas `…ByUserId`, `ActorUserId` y semejantes) se entrega como las entradas de la bitácora donde actuó un usuario suyo. Esas columnas no se leen: casi siempre nombran a otra persona, y cada acto auditable del titular ya está en la bitácora con su instante y su acción.
- `SUPUESTO:` **Quién actuó se retiene cuando no fue él**, con su rol, la concesión de soporte y el compromiso de su IP: en un equipo pequeño el rol basta para saber quién fue. El tipo de actor sí sale, como en §21. Su propio usuario y su rol sí salen cuando actuó él: son suyos, y el paquete nombra a su trabajador, no a su usuario.
- `SUPUESTO:` **Lo que trata una acción suya sobre otra cosa se retiene** (`contentWithheld`): lo que hizo como jefe sobre un colega es de ese colega. La acción, el tipo de entidad y el instante sí salen (`PREGUNTA ABIERTA` 81).
- `SUPUESTO:` **Ni los hashes de la cadena ni la sal del compromiso de la IP.** No son datos de nadie: mantienen la integridad de la bitácora. La sal, además, es la llave del compromiso que la bitácora conserva cinco años cuando la IP ya se borró (ADR-004); un paquete que la guarde junto a la IP mantiene ese compromiso reversible fuera de la base (`PREGUNTA ABIERTA` 82).
- `SUPUESTO:` **De un hold, que existe y qué congela**, nunca el caso, los motivos ni quién lo puso o levantó: son de RH o del área legal y pueden nombrar a la contraparte. Solo los holds sobre su trabajador; los de un centro, una razón social o el tenant no lo nombran (`PREGUNTA ABIERTA` 83).
- `SUPUESTO:` **De la purga, lo que lo nombra o responde a una solicitud suya** (08 §4.10, paso 5: "IDs de auditoría y de purga"). Una entrada de una corrida sin sujeto junta a varias personas y no sale (`PREGUNTA ABIERTA` 84).
- `SUPUESTO:` **Fundamentos.** La rectificación de los tres almacenes de `Audit` es `NotApplicable(SecurityAndIntegrity)`, la de la matriz de 08 §4.10 para las bitácoras; la de la red, `NotApplicable(CapturedTechnicalDatum)`. La supresión de la bitácora y de la purga es `NotApplicable(SecurityAndIntegrity)` (cancelación improcedente durante su retención de seguridad); la del hold, `NotApplicable(LegalObligation)`, porque lo que lo sostiene es el litigio (D28) y no la seguridad del servicio (`PREGUNTA ABIERTA` 86).
- `SUPUESTO:` **La disociación por plazo conserva la bitácora y la purga tal cual** (`Of([])`), como §21: sus filas son seudónimas y la cadena no se toca (`PREGUNTA ABIERTA` 56 de §21).
- `SUPUESTO:` **Bloqueo** (§4, `SUPUESTO` 11), como en §17 a §21.
- **Rendimiento.** `compl.AuditEntry` no tiene índice por `ActorUserId`: la parte "donde actuó" recorre la bitácora del tenant; la parte "sobre él" usa `IX_AuditEntry_TenantId_EntityType_EntityId`. Basta para un acceso ARCO manual; el índice va como propuesta, sin migración en el PR #463 (`PREGUNTA ABIERTA` 85).
- **Sin registros** en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: PRV-018 y TST-098 esperan las rebanadas que faltan y 33l-1. No se citan ids de criterios de aceptación.

### `PREGUNTA ABIERTA` (continúan las de §23, que llegan a la 73; las 74 a 79 no se usan)

80. **Las entradas sobre otros registros del titular.** Una corrección de su marcaje, una aprobación de su solicitud o la respuesta a su solicitud ARCO se auditan con la entidad de ese registro (`PunchCorrection`, `ApprovalStep`, `ArcoRequest`), no con `Employee`. Si actuó otra persona, hoy no salen. ¿Se entregan? (Recomendación: sí, con el actor retenido; que cada módulo dé, en una rebanada posterior, el trabajador de cada entidad suya que lo tenga, o que audite también la entidad `Employee` cuando la acción toca a un trabajador.)
81. **El contenido de las acciones del titular sobre otra cosa.** Hoy se retiene entero (`contentWithheld`). (Recomendación: una lista de entidades sin terceros, como la configuración de `Policy` o `Geofence`, cuyo contenido sí se entregue.)
82. **Los hashes de la cadena y la sal.** ¿Debe el titular poder verificar con `jornada-verify` las entradas sobre él? (Así: no salen ni los hashes ni la sal. Recomendación: entregar `entryHash` de las entradas que son suyas y sobre él, en una versión del paquete que lo documente; la sal, nunca.)
83. **Los holds que lo cubren sin nombrarlo, y avisar de un hold durante el litigio.** ¿Se entregan los holds de su centro, su razón social o el tenant? ¿Se entrega un hold activo mientras corre el litigio, o lo puede reservar el responsable? 08 §4.10 no lo dice. (Así: solo los de su trabajador, activos o levantados, sin el caso. Recomendación: que decida el responsable al resolver; mientras tanto, mantenerlo así.)
84. **Las entradas de la purga sin sujeto.** Una corrida que borra en conjunto escribe una entrada sin `SubjectRef`. (Así: no salen. Recomendación: mantenerlo; si se quiere entregar todo lo que se borró de una persona, que la corrida escriba una entrada por sujeto.)
85. **Un índice por actor en `compl.AuditEntry`.** (Recomendación: `IX_AuditEntry_TenantId_ActorUserId` con `Seq` incluido, en una migración *expand* aparte, si el acceso de un titular con mucha actividad se vuelve lento.)
86. **El fundamento de la supresión del hold.** ¿`LegalObligation` (D28: lo sostiene el litigio) o `SecurityAndIntegrity`, como el de la categoría `Audit` en la matriz? (Así: `LegalObligation`. Recomendación: mantenerlo.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018 y 08 §4.10 (de las bitácoras, "la parte que identifica al titular"; de la red, "Procede"), D56 (un almacén `Handled` entrega por el mismo contrato) | Los cuatro handlers, `ComplianceAccess`, `PersonalDataInventory` | `ArcoAccessExportTests.PRV_018_the_access_delivers_the_part_of_the_logs_that_identifies_the_worker_and_nothing_of_who_else_acted_a_colleague_or_tenant_B`; `PRV_018_a_user_reaches_only_the_entries_where_they_acted_and_a_worker_without_an_account_those_about_them_without_network`; `ComplianceAuditAccessTests` (6) |
| Protección de datos de terceros | `ComplianceAccess` (actor y contenido retenidos), los filtros por usuario, por trabajador y por solicitud | La prueba de integración 1 (el usuario, el rol, la IP, el agente, el compromiso y la sal de RH, lo que Ana hizo sobre Bruno, las entradas, holds y purgas de Bruno y de un centro, y el caso y los motivos de los holds no salen); `ComplianceAuditAccessTests` |
| 07 §1.3, SEC-003, RLS (nada de otro tenant) | Los filtros de EF, la RLS de `compl`, `TenantScope.Begin` en la base | La prueba de integración 1 (una entrada con su red, un hold y una purga con los ids de Ana en B no salen); las pruebas de tenant de `ComplianceHandlersTests` |
| D28 (`IsHeld()` antes de suprimir) | Ningún handler borra; la red falla cerrado | `ArcoAccessExportTests.D28_under_a_legal_hold_the_access_of_the_logs_still_delivers_and_no_operation_changes_a_row_nor_asks_a_hold` |
| 06 §5.1 y §8 (append-only, R-AUD, R-IP, el hold con el tenant), §4 `SUPUESTO` 11, D56 (falla cerrado lo que no se puede hacer) | `SuppressAsync` y `ExpireAsync` de los cuatro | La prueba de D28; `ComplianceHandlersTests` |
| Invariante 9, PRV-002 (sin datos personales en logs) | Los handlers no registran nada | La prueba de integración 1 (los logs no traen el id de Ana ni de su usuario, su IP, su agente, su compromiso ni su folio) |
| D56 (el gate: un almacén `Handled` exige su handler) | `PersonalDataInventory`, `ComplianceModule` | `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests` (Api.Tests) |

### Pruebas

- `tests/Jornada.Modules.Compliance.Tests/Retention/ComplianceAuditAccessTests.cs` (6, nuevo): los campos exactos de cada registro, que son todas las columnas salvo las excluidas más sus marcas (lo comprueba la reflexión de la entidad); una entrada suya sobre sí misma, una de RH sobre ella (también de soporte y del sistema), una suya sobre Bruno; la IP en su texto canónico (IPv4, IPv4 mapeada e IPv6) sin la sal; un hold activo y uno levantado; una entrada de la purga. Nunca salen el titular, el tenant, quién actuó si no fue ella, la cadena, ni el caso o los motivos de un hold.
- `tests/Jornada.Modules.Compliance.Tests/Retention/ComplianceHandlersTests.cs` (38, antes 27), sin SQL, con la sonda del tenant: los doce pares, su estado en el inventario y su rectificación; el bloqueo que no toca nada; un sujeto sin trabajador que no encuentra nada ni lee donde solo hay filas de un trabajador (el DPA, la bitácora y su red sí leen por el usuario); un trabajador que se lee bajo el tenant de la solicitud, y nada con otro tenant abierto (la prueba falla si se quita `TenantScope.Begin`); la bitácora que lee por el trabajador aunque no tenga cuenta y la red que no lee nada sin usuario; la supresión de cada par sin preguntar al filtro (la red falla cerrado), y la matriz de `ExpireAsync`, por personas y por fecha, sin leer nada.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Audit.cs` (3, nuevo), con SQL Server en Testcontainers y el motor real:
  - **Ana con datos en los cuatro almacenes**: una entrada suya sobre sí misma (con su red), una de RH sobre ella (con la red de RH), una suya sobre Bruno (con su red), una del sistema sobre ella y una suya sobre su corrección; un hold activo sobre ella en `Audit` y `Network` y uno levantado; lo que una corrida conservó de ella y lo que borró su solicitud anterior. Alrededor: una entrada de Bruno sobre sí mismo (con su red), una de RH sobre Bruno, una de RH sobre una política, una de RH sobre Carla (con su red), un hold sobre Bruno y otro sobre un centro, y de la purga la entrada de la corrida sin sujeto, la que conservó de Bruno y la que borró su solicitud. En B, una entrada del usuario de Ana sobre Ana con su red, un hold y una purga que la nombran. El paquete trae 11 elementos (9 de `Audit` y 2 de `Network`), y las corridas de la entrega cuentan lo mismo.
  - **Por el usuario y sin cuenta**: el usuario de Ana alcanza solo las entradas donde actuó y su red, ningún hold ni purga; Ana por su trabajador recibe sus holds por fecha, su purga por id y sus entradas por `seq`; Carla, sin cuenta, recibe la entrada de RH sobre ella y ninguna red.
  - **Con el hold activo sobre Ana** y el filtro real, en la transacción de la unidad de trabajo, para Ana y Bruno: la supresión no procede (la de la red falla cerrado) y no pregunta; el bloqueo solo registra la resolución; la disociación no toca nada en la bitácora y la purga, no procede en el hold y falla cerrado en la red; el borrado y el bloqueo por plazo fallan cerrado (el borrado no procede en el hold). Ninguna fila de las cinco tablas ni de las corridas cambia, en A ni en B (cada columna, con el `RowVersion` del hold), y el acceso entrega igual.
- `ArcoAccessExportTests` tiene ahora 25 pruebas, con las de #461 (22 en la rama antes de fusionar `main`). `PersonalDataInventoryTests` refleja las líneas nuevas: de `compl` ya no queda nada pendiente, y de `req` siguen las dos de 33i-1e-2b.

**Mutaciones**, siete, cada una detectada y revertida (con `git checkout` del archivo, `git status` limpio y recompilado):

1. `ComplianceAccess` entrega siempre el usuario de quien actuó (`actorUserId`), aunque no sea el titular: falla `ComplianceAuditAccessTests` (la entrada de RH sobre ella) y la prueba de integración 1 (sale el usuario de RH en el paquete de Ana).
2. `AuditEntryNetworkHandler` sin el filtro del actor: fallan las tres pruebas de integración (sale la red de RH y la de Bruno).
3. `ComplianceAccess` entrega siempre `changes`: falla `ComplianceAuditAccessTests` (la entrada suya sobre Bruno) y la prueba de integración 1 (sale lo que Ana cambió de Bruno).
4. `LegalHoldHandler` sin el filtro del trabajador: fallan las tres pruebas de integración (sale el hold sobre Bruno).
5. `PurgeLogEntryHandler` con las entradas sin sujeto: fallan las tres pruebas de integración (sale la entrada de la corrida que no nombra a nadie).
6. `ComplianceStoreHandler` sin `TenantScope.Begin`: fallan las doce variantes de la prueba del tenant de `ComplianceHandlersTests`, una por par (las cuatro nuevas y las ocho de §21).
7. `AuditEntryHandler` sin la condición del actor (solo las entradas sobre el titular): fallan las tres pruebas de integración (faltan las entradas donde actuó Ana).

Las mutaciones 2, 4, 5 y 7 cambian una consulta de EF, que las pruebas unitarias no ejecutan; las detectan las de integración.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 503 (38 de `ComplianceHandlersTests`, 6 de `ComplianceAuditAccessTests`, 5 de `ComplianceAccessTests` y 5 de `PersonalDataInventoryTests`).
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 235.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 312, con el gate del inventario.
- `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build`: 42.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `ArcoAccessExportTests`: 22 pruebas, tres corridas seguidas en verde (y dos más antes, una de ellas antes de las mutaciones). Las tres nuevas corrieron además con cada una de las siete mutaciones. Tras fusionar `main` (con #460 y #461): las 25 de la clase en verde, junto con `AuditTrailTests`, `LegalHoldQueriesTests` y `MissingPunchEscalationNoticeTests` (47 pruebas).
  - Las clases que componen Compliance, cuyas composiciones se validan con `ValidateOnBuild` (la bitácora y su red piden `IEmployeeAccounts`, que Compliance ya registra): 13 clases y 93 pruebas en verde (`ArcoSchemaTests`, `AuditTrailTests`, `CorrectionNotificationsTests`, `DailyFactReconciliationTests`, `LegalHoldQueriesTests`, `OrganizationRetentionTests`, `PersonalDataPipelineTests`, `RetentionSchemaTests`, `RiskSignalAdditionTests`, `RoleAssignmentTests`, `SchedulingRetentionTests`, `TenantDataKeyStoreTests` y `WorkdayEndToEndTests`).
  - Los hosts de la API y del Worker: 5 clases y 187 pruebas en verde (`StructureEndpointsTests`, `LegalHoldEndpointsTests`, `AuditLogEndpointTests`, `TenantIsolationTests` y `AnchorDailyRootsJobTests`).
- `dotnet format whitespace --verify-no-changes` sobre los archivos C# tocados. Prettier no toca esta nota: `.prettierignore` deja fuera `docs/`.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Acceso ARCO de la bitácora, el legal hold y la purga (33i-1e-2a)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD` y `python3 tools/check_banned_packages.py`.

La suite completa de integración no se corrió aquí: necesita más disco del que tiene este entorno. La corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10:** qué es "la parte que identifica al titular" de la bitácora, campo por campo (arriba), y qué se entrega de los holds y de la purga (preguntas 80 a 84).
- **06 ENT-AuditEntry:** el índice por actor (pregunta 85).
- **06 ENT-LegalHold y 08 §4.10:** si el titular conoce un hold activo y el fundamento de su supresión (preguntas 83 y 86).

### Rollback

Revertir el commit. Sin migraciones, no queda nada en el esquema.

- Las cuatro líneas del inventario vuelven a `HandlerPending 33i-1`. Un paquete que se genere después nombra esos almacenes como pendientes; uno ya entregado se queda como su historia.
- Ningún handler de esta parte borra nada: no hay datos que restaurar.
- `SuppressAsync` vuelve a no ser virtual y el DPA vuelve a leer sus usuarios por su cuenta; ningún otro handler cambia de comportamiento.

## 25. Acceso ARCO de los pasos de las aprobaciones y sus notas (parte 33i-1e-2b)

**Numeración.** §24 y las preguntas 80 a 86 son de 33i-1e-2a (PR #463). Esta sección es §25 y sus preguntas empiezan en la 90: las 87 a 89 no se usan.

Es la segunda mitad de la rebanada 33i-1e-2 del punto 14 del plan: `req.ApprovalStep` y `req.RequestNote`, las dos líneas que §24 dejó en `HandlerPending 33i-1`. Con esta parte, de `req` no queda nada pendiente y la rebanada 33i-1e queda completa.

Construye cuatro cosas:

- los dos handlers completos de `Requests`, cada uno con su acceso (`AccessAsync` y `DeliverAsync`) y todas las operaciones de `IRetentionHandler`;
- sus dos líneas del inventario, de `HandlerPending 33i-1` a `Handled`;
- la referencia de Requests a `Compliance.Contracts`, solo a su parte de retención, que la regla de arquitectura ya le permite (`Core("Requests", …).Port("Requests", "Compliance", …)`), con sus `packages.lock.json`;
- el proyecto de pruebas unitarias del módulo, `tests/Jornada.Modules.Requests.Tests`, con `Retention/`. Al escribir esta parte no existía; BLK-F2-004 4a (#466) lo creó a la vez con `Approvals/`, y al fusionar `main` quedaron un solo `.csproj`, un `GlobalUsings.cs`, un lockfile y una línea en `Jornada.slnx`, compartidos. CI lo corre sin otro cambio: `dotnet test --solution Jornada.slnx` corre todos los proyectos de la solución, como el de Notifications desde BLK-F1-021.

No tiene migraciones, endpoints, cambios al OpenAPI, tablas ni paquetes nuevos. `db/security/table-classes.json` no cambia. Los lockfiles cambian solo por la referencia entre proyectos:

- el de Requests suma `jornada.modules.compliance.contracts` como proyecto;
- los de los tres hosts (API, Worker y DbMigrator) y los de `Api.Tests`, `ArchitectureTests` e `IntegrationTests` suman una línea a la entrada de Requests;
- el del proyecto nuevo de pruebas resuelve los mismos paquetes, en las mismas versiones, que el de Notifications.

**Por qué la rebanada tiene sentido aunque no borre nada.** Un paso es la aprobación de algo que el trabajador pidió (hoy, una corrección de su registro, BLK-F1-019 parte 19h-1), y una nota es el texto libre de esa decisión, aparte de ella (05 §13.3). 08 §4.10 da a las solicitudes el acceso ("Procede"), la rectificación por corrección cuando tocan un registro cerrado, y una cancelación que bloquea mientras sirvan de soporte laboral. 06 §8 les da R-LAB con disociación ("notas borradas"). El acceso se puede entregar hoy; lo que borraría el texto de una nota espera el camino privilegiado de 33g-1.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Base de los almacenes de `req` | `Requests/Retention/RequestsStoreHandler.cs` (nuevo) | La categoría, la rectificación, el acceso bajo `TenantScope.Begin` del tenant de la operación, el bloqueo de una resolución y los motivos de cada falla cerrada. Resuelve al titular y a sus usuarios (abajo). |
| Qué se entrega de cada fila | `Requests/Retention/RequestsAccess.cs` (nuevo) | `Record(ApprovalStep, …)` y `Record(RequestNote, …)`: un `PersonalDataRecord` por fila, campo por campo (abajo). |
| Los dos handlers | `Requests/Retention/RequestsHandlers.cs` (nuevo) | `ApprovalStepHandler` y `RequestNoteHandler`. Solo piden `RequestsDbContext` (regla R10) e `IEmployeeAccounts`. |
| Registro | `RequestsModule.cs` | Como `IPersonalDataHandler`, con `AddEmployeeAccounts()`, que es idempotente y lee por la conexión de la unidad de trabajo. |
| Referencia | `Jornada.Modules.Requests.csproj` | `Compliance.Contracts`, e `InternalsVisibleTo` para el proyecto de pruebas nuevo. |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | Las dos líneas de `req` pasan a `Handled`. |
| Pruebas | `tests/Jornada.Modules.Requests.Tests` (nuevo), `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Requests.cs` (nuevo) | Abajo. El mundo de `ArcoAccessExportTests` compone ahora Requests, y la prueba del paquete de Compliance ve sus dos almacenes `Delivered` y vacíos en vez de pendientes. |

Los hosts de la API y del Worker ya componen Requests, así que el gate de D56 encuentra los dos handlers sin otro cambio.

### El titular y sus usuarios

El titular es el trabajador sobre quien es el paso (`SubjectEmployeeId`): el de la corrección. La nota guarda el mismo trabajador (`EmployeeId`). Un usuario aparece en `req` solo como quien pidió, decide, decidió, escribió o cambió una fila, y eso es `Audit` (§24). Por eso:

- **Un sujeto dado solo por usuario no encuentra nada y no se lee nada.** `IEmployeeAccounts` va del trabajador a su usuario, no al revés. Lo que un usuario hizo en `req` (pedir, decidir, comentar) le llega como las entradas de la bitácora donde actuó (§24).
- **Los usuarios del titular** son el del sujeto, si lo trae, y el que `identity.TenantMembership` vincula a su trabajador en el tenant, en cualquier estado (`IEmployeeAccounts.FindUserAsync`, como el DPA y la bitácora de §21 y §24). Solo sirven para saber si él pidió un paso o escribió una nota. Un trabajador sin cuenta recibe todos sus pasos y notas, con lo ajeno retenido.

### Qué entrega cada almacén

Se entregan todos los pasos del titular en cualquier estado, también los que pidió otra persona a su nombre, porque son sobre su registro. Las notas son las de sus pasos. Los handlers los leen en el orden en que se abrieron o se escribieron (`CreatedAtUtc`, luego el id), y el paquete los ordena después por id (§16).

**`req.ApprovalStep`** (el id del registro es el del paso):

| Campo | Columna | Forma | Nota |
|---|---|---|---|
| `subjectModule` | `SubjectModule` | texto | `TimeTracking`. |
| `subjectType` | `SubjectType` | texto | `PunchCorrection`. |
| `subjectId` | `SubjectId` | id | La corrección. Con su registro en `time.PunchCorrection` (§22), que entrega lo pedido con su evidencia, enlaza el paso con lo que pidió. |
| `requesterUserId` | `RequesterUserId` | id o nulo | Su usuario, solo si él pidió el paso. |
| `requesterWithheld` | — | booleano | Verdadero cuando lo pidió otra persona (RH a su nombre). |
| `level` | `Level` | entero | El nivel de la ruta. |
| `assigneeKind` | `AssigneeKind` | texto | `DirectManager`, `ManagerOfManager`, `HrOfScope` o `SpecificUser`: cómo viajó la solicitud (RN-200), nunca quién la decide (pregunta 92). |
| `assigneeWithheld` | — | booleano | Verdadero si la fila nombra a quien decide (`AssigneeEmployeeId`, `AssigneeUserId`) o a quien delegó (`DelegatedFromEmployeeId`, RN-202). Con `HrOfScope` sin delegación es falso: nadie está nombrado. |
| `status` | `Status` | texto | El resultado: `Pending`, `Approved`, `Rejected`, `Skipped`, `Cancelled` o `Superseded`. |
| `dueAt` | `DueAtUtc` | instante | El plazo del paso. |
| `escalationLevel` | `EscalationLevel` | entero | Cuántas veces escaló. |
| `decidedAt` | `DecidedAtUtc` | instante o nulo | Cuándo se decidió. |
| `decidedByWithheld` | — | booleano | Verdadero si se decidió (`DecidedByUserId`). Quien decide nunca es el titular (RN-201). |
| `changesWithheld` | — | booleano | Verdadero si se aprobó con cambios (`DecisionPayloadJson`). |
| `summaryWithheld` | — | booleano | Verdadero si el paso tiene tarjeta de la bandeja (`SummaryJson`; hoy siempre). |
| `noteId` | `NoteId` | id o nulo | La nota del comentario de la decisión: su registro en `req.RequestNote`. |
| `createdAt` | `CreatedAtUtc` | instante | |
| `updatedAt` | `UpdatedAtUtc` | instante o nulo | El último cambio de estado. |

**`req.RequestNote`** (el id del registro es el de la nota):

| Campo | Columna | Forma | Nota |
|---|---|---|---|
| `kind` | `Kind` | texto | `DecisionComment` (BLK-F1-019 parte 19h-3). |
| `subjectId` | `SubjectId` | id | El paso al que se refiere: su registro en `req.ApprovalStep`. |
| `commitment` | `Commitment` | hexadecimal en minúsculas | `HMAC-SHA256(Salt, UTF-8(Text))` (ADR-004). Se conserva tras la supresión. |
| `text` | `Text` | texto o nulo | Según la tabla de abajo. |
| `textWithheld` | — | booleano | Verdadero cuando había texto y no se entrega. |
| `createdAt` | `CreatedAtUtc` | instante | |
| `retainUntil` | `RetainUntilUtc` | instante o nulo | Cuándo la retención lo suprime. |
| `suppressedAt` | `SuppressedAtUtc` | instante o nulo | Cuándo se suprimió. Una nota suprimida no tiene texto que entregar ni que retener. |

El texto de una nota se entrega así:

| Quién la escribió | Sobre qué paso | Texto | Por qué |
|---|---|---|---|
| Un usuario del titular | Cualquiera | Se entrega | Es suyo. |
| Otra persona, `DecisionComment` | Uno que pidió el titular | Se entrega | Es la respuesta a lo que él pidió: "con un comentario para que el trabajador sepa a qué atenerse" (RF-INC-006, RN-187) y "el trabajador ve el comentario" (09 F-11). Es la regla de `CorrectionResponse` en §22. |
| Otra persona, `DecisionComment` | Uno que pidió otra persona (RH a su nombre) | Se retiene | No va dirigido a él (pregunta 90). |
| Otra persona, otro tipo | Cualquiera | Se retiene | Hoy no existe otro tipo. Uno nuevo falla cerrado: se retiene hasta que se decida. |

No se entregan:

- el tenant ni el trabajador (`TenantId`, `SubjectEmployeeId`, `EmployeeId`), que nombra el paquete;
- quién decide o decidió, ni quién delegó (`AssigneeEmployeeId`, `AssigneeUserId`, `DelegatedFromEmployeeId`, `DecidedByUserId`): son otra persona, su jefe, RH o un delegado, como el actor de la bitácora (§24). Cada uno se retiene con su marca;
- quién escribió una nota (`AuthorUserId`) ni su sal (`Salt`, como en §22, pregunta 67);
- la tarjeta de la bandeja ni los cambios de una aprobación (`SummaryJson`, `DecisionPayloadJson`), con su marca (pregunta 91);
- quién creó o cambió la fila (`CreatedByUserId`, `UpdatedByUserId`): es `Audit` (§24);
- `RowVersion`, el control de concurrencia, que no es dato personal.

Lo demás sigue la forma de §21: los instantes en UTC al milisegundo, los niveles como entero, los ids como id, el compromiso en hexadecimal en minúsculas, y cada marca `…Withheld` verdadera solo cuando había algo que retener. Nada de esto llega a un log.

### Retención, supresión y bloqueo: cómo falla cerrado

06 §5.1 hace mutable al paso ("Configuración y solicitudes") y suprimible a la nota ("como `time.PunchNote`": la aplicación solo la inserta y solo `jornada_retention_role` suprime su texto y su sal). 06 §8 da a los dos R-LAB con disociación ("notas borradas"). 08 §4.10 da a las solicitudes la cancelación por bloqueo "mientras sirvan de soporte laboral; luego se suprimen", con la obligación legal como fundamento. Por eso:

| Almacén | Rectificación | `SuppressAsync` (resolución) | `ExpireAsync` (plazo) | `BlockAsync` (resolución) |
|---|---|---|---|---|
| `req.ApprovalStep` | `ByCorrectionEvent` | `NotApplicable(LegalObligation)`, sin leer ni preguntar al filtro | `Dissociate`: no toca nada (`Of([])`; el paso no tiene texto libre y sus ids quedan seudónimos al disociar al trabajador); `Block`: falla cerrado (BLK-F2-001); `Delete`: falla cerrado (R-LAB nunca borra) | Solo se registra la resolución |
| `req.RequestNote` | `ByCorrectionEvent` | Falla cerrado: borra el texto, y eso va por los procedimientos firmados de 33g-1 (**[#48]**) | `Dissociate`: falla cerrado ("notas borradas", 33g-1, **[#48]**); `Block`: falla cerrado (BLK-F2-001); `Delete`: falla cerrado (R-LAB nunca borra la fila) | Solo se registra la resolución |

- **Falla cerrado** es lanzar una excepción con el motivo (la parte que lo cierra, sin datos personales). La tubería revierte toda la operación de la categoría y no escribe ni la bitácora de purga ni la auditoría.
- **`IsHeld()` antes de borrar (D28).** Ningún camino de esta parte borra, así que ninguno pregunta al filtro. La supresión y la disociación de la nota, cuando existan, las harán los procedimientos de 33g-1, que preguntan `IsHeld()` antes de borrar. La prueba con un hold activo sobre las solicitudes de Ana, con el filtro real de `Requests`, que sí la retiene a ella y no a Bruno, lo comprueba:
  - ninguna operación toca una fila de `req.ApprovalStep` ni de `req.RequestNote` (cada columna, con el `RowVersion` del paso, en A y en B);
  - el filtro no se consulta ni una vez y no se escribe ninguna entrada de purga;
  - el acceso sigue entregando lo que el hold conserva.
- **Ninguna fila cambia.** Ningún handler escribe: el estado de un paso, su decisión y el texto de una nota quedan como estaban, y la bandeja de aprobaciones no se entera.
- **Consecuencia:** una resolución que suprime `Requests` falla cerrado ahora por `req.RequestNote` hasta 33g-1. Antes `req` no tenía handler y la tubería no lo tocaba. Una que bloquea sigue registrando solo la resolución, que es la medida que 08 §4.10 da mientras las solicitudes soporten la relación. La disociación por plazo de la categoría ya fallaba cerrado por `compl.ArcoRequest` (§21), así que no cambia. Ningún job de retención corre todavía.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El titular es el trabajador del paso.** Un sujeto dado solo por usuario no encuentra nada y no se lee nada. Sus usuarios (el del sujeto y el de su cuenta en el tenant, en cualquier estado) solo deciden si él pidió un paso o escribió una nota (pregunta 95).
- `SUPUESTO:` **Todos sus pasos**, también los que RH pidió a su nombre, en cualquier estado: son sobre su registro. De uno que pidió otra persona, quién lo pidió se retiene.
- `SUPUESTO:` **El resultado y su fecha se entregan; quién decide o decidió, no.** El estado, el plazo, las escaladas y la fecha de la decisión son de su solicitud. Quien decide nunca es él (RN-201), y en un equipo pequeño su id basta para saber quién fue. La categoría de la ruta sí sale, como la del aviso de §23: dice cómo viajó la solicitud, y quién es su jefe ya se lo entrega `org` (§17) (pregunta 92).
- `SUPUESTO:` **La tarjeta y los cambios se retienen.** Copian valores de la corrección, que `time.PunchCorrection` ya entrega con su evidencia (§22: una hora propuesta es `UnanchoredEstimate`). Como JSON llevarían una hora sin su evidencia (RN-007, D50), y la tarjeta de un tipo de solicitud futuro puede llevar texto libre de otra persona. El paso nombra su sujeto y las marca (pregunta 91).
- `SUPUESTO:` **El texto de una nota:** el suyo, y el comentario de la decisión de un paso que él pidió (RN-187, RF-INC-006, 09 F-11), como `CorrectionResponse` en §22. Cualquier otro texto ajeno se retiene, y un tipo nuevo de nota se retiene hasta que se decida. Esto cambia lo que decía la fila de §16 ("quién decide un paso y su comentario se retienen"): la norma dirige el comentario al trabajador, y el autor sigue retenido (pregunta 90).
- `SUPUESTO:` **El compromiso de la nota se entrega; la sal y el autor, nunca**, como en §22 (pregunta 67).
- `SUPUESTO:` **Rectificación por evento de corrección** para los dos almacenes. 08 §4.10 da a las solicitudes la edición "si no afecta un registro ya cerrado; si lo afecta, por corrección". El sujeto de todo paso de hoy es una corrección del registro de la jornada, y nadie edita un paso ni una nota: el trabajador pide otra vez y un paso nuevo reemplaza al abierto (D14), como el aviso de §23 (pregunta 71).
- `SUPUESTO:` **La cancelación de un paso no procede** (`NotApplicable(LegalObligation)`): soporta el registro de la jornada (LFT art. 804), y 08 §4.10 da a las solicitudes el bloqueo mientras lo soporten, que el bloqueo de la resolución registra. El "luego se suprimen" es la disociación por plazo, que conserva el paso seudónimo porque no tiene texto.
- `SUPUESTO:` **La cancelación de una nota falla cerrado hasta 33g-1**, como lo fijan el plan (punto 14) y la fila de §16 (**[#48]** para su supresión). Suprimir una nota es borrar su texto y su sal, y eso solo lo hace el rol de retención. Es distinto de `time.PunchNote` en §22, cuya supresión no procede: el compromiso de aquella nota está en la cadena y la nota es parte del acto que comenta. La de una solicitud no está en la cadena, y 08 §4.10 dice que las solicitudes "luego se suprimen" (pregunta 96).
- `SUPUESTO:` **La disociación conserva el paso y espera 33g-1 para la nota.** El paso no tiene texto libre: sus datos personales son ids, que quedan seudónimos al disociar al trabajador en `org.Employee` (§17). "Notas borradas" (06 §8) es borrar el texto de la nota, y eso va por el procedimiento firmado.
- `SUPUESTO:` **Bloqueo** (§4, `SUPUESTO` 11), como en §17 a §24.
- `SUPUESTO:` **Un proyecto de pruebas para Requests.** El módulo no tenía cuando se escribió esta parte, y BLK-F2-004 4a creó el mismo a la vez: ahora lo comparten. Sus handlers son internos y se prueban, como los de los demás módulos, desde su propio proyecto con `InternalsVisibleTo`. Es el mismo caso de Notifications en BLK-F1-021.
- **Sin registros** en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: PRV-018 y TST-098 esperan las rebanadas que faltan y 33l-1. No se citan ids de criterios de aceptación.

### `PREGUNTA ABIERTA` (continúan las de §24, que llegan a la 86; las 87 a 89 no se usan)

90. **Los textos ajenos de las notas.** ¿Confirma el dueño que el acceso entrega el comentario de la decisión de un paso que pidió el titular, aunque lo haya escrito su jefe o RH, y que retiene el de un paso que RH pidió a su nombre? (Así: el primero se entrega y el segundo se retiene. La norma dirige el comentario a quien pidió (RN-187, RF-INC-006, 09 F-11), pero el texto puede nombrar a terceros, como `CorrectionResponse` en §22, pregunta 60. Recomendación: que 08 §4.10 diga, en una sola regla con la pregunta 60, qué textos de terceros alcanza el acceso. Si el dueño decide retenerlos todos, como decía la fila original de §16, basta con vaciar `AnswerKinds` en `RequestsAccess` y cambiar sus pruebas.)
91. **La tarjeta y los cambios de un paso.** ¿Entrega el acceso `SummaryJson` y `DecisionPayloadJson`? (Así: se retienen con su marca, porque `time.PunchCorrection` ya entrega esos valores con su evidencia. Recomendación: mantenerlo. Si se quieren entregar, que sea campo por campo y con la evidencia de cada hora, no el JSON tal cual, y revisando que la tarjeta de cada tipo de solicitud nuevo no traiga texto de terceros.)
92. **Quién decidió.** El detalle de la corrección ya le muestra al trabajador el nombre de cada actor (§22, pregunta 61). ¿Entrega el acceso quién decidió el paso, o al menos su papel? (Así: no; se entregan la categoría de la ruta y la marca. Recomendación: decidir una sola regla para la pantalla y el acceso. Mientras tanto, retener, como el actor de la bitácora de §24.)
93. **El acceso de quien aprueba.** Los pasos que un jefe decidió y los comentarios que escribió no se le entregan como suyos: un sujeto dado por usuario no encuentra nada en `req`. (Recomendación: mantenerlo. Sus actos le llegan como las entradas de la bitácora donde actuó (§24). Los textos que escribió son sobre otra persona, y entregarlos le daría datos de ella.)
94. **Índices por trabajador.** El acceso lee los pasos por `SubjectEmployeeId` y las notas por `EmployeeId`, y ninguna de las dos tablas tiene índice por trabajador: los del paso son la bandeja y el sujeto, y el agrupado de la nota es por paso. Hoy recorre los pasos y las notas del tenant. (Así: sin índice ni migración. Recomendación: medirlo con el volumen del piloto, porque el acceso es raro. Si hace falta, `(TenantId, SubjectEmployeeId)` y `(TenantId, EmployeeId)` en una migración _expand_ de Requests, con su línea en 06.)
95. **El solicitante por su usuario actual.** Si el titular pidió un paso con un usuario que ya no es el de su cuenta en el tenant (una cuenta que se volvió a crear), el paso sale con el solicitante retenido y el comentario de su decisión retenido. Esa falla es cerrada: retiene, nunca entrega lo ajeno. (Recomendación: mantenerlo. Si Identity guarda la historia de las cuentas de un trabajador, que 33i-1f la exponga y estos handlers la lean.)
96. **La cancelación de un paso y de una nota.** ¿La cancelación de un paso es `NotApplicable(LegalObligation)`, como el aviso de §23? ¿La de una nota espera 33g-1 para borrar su texto, o no procede, como `time.PunchNote` en §22? (Así: el paso no procede, porque no tiene texto que borrar y la disociación por plazo lo deja seudónimo; la nota falla cerrado hasta 33g-1, como lo fija el plan. Mientras tanto, una resolución que suprime `Requests` falla cerrado, y una que bloquea funciona. Recomendación: mantenerlo, y que 08 §4.10 diga cuándo, pasado el soporte laboral, se suprime el texto de una nota de solicitud: con la resolución o solo con la disociación por plazo.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018 y 08 §4.10 (acceso a las solicitudes: "Procede"), D56 (un almacén `Handled` entrega por el mismo contrato) | `ApprovalStepHandler`, `RequestNoteHandler`, `RequestsAccess`, `PersonalDataInventory` | `ArcoAccessExportTests.PRV_018_the_access_delivers_the_requests_of_the_worker_with_the_answers_to_her_and_nothing_of_who_decided_another_text_a_colleague_or_tenant_B`; `PRV_018_a_user_alone_finds_nothing_in_req_and_a_worker_without_an_account_gets_her_steps_with_every_text_of_someone_else_withheld`; `RequestsAccessTests` (9) |
| RN-187, RF-INC-006 y 09 F-11 (el comentario de la decisión va al trabajador) | `RequestsAccess.Record(RequestNote, …)`, `RequestNoteHandler` (los pasos que pidió) | La prueba de integración 1 (los dos comentarios a lo que pidió Ana salen; el del paso que pidió RH, no); `RequestsAccessTests` (la teoría de las notas) |
| Protección de datos de terceros | `RequestsAccess` (quien decide, decidió, delegó o escribió, la tarjeta y los cambios, retenidos), los filtros por trabajador | La prueba de integración 1 (nada del jefe, de RH, de Bruno ni de Carla; ni la tarjeta, ni los cambios, ni la sal); `RequestsAccessTests` |
| 07 §1.3, SEC-003, RLS (nada de otro tenant) | Los filtros de EF, la RLS de `req`, `TenantScope.Begin` en la base | La prueba de integración 1 (el paso y la nota con el id de Ana en B no salen); la prueba de tenant de `RequestsHandlersTests` |
| D28 (`IsHeld()` antes de suprimir) | Ningún handler borra; la nota falla cerrado | `ArcoAccessExportTests.D28_under_a_legal_hold_the_access_of_the_requests_still_delivers_and_no_operation_changes_a_row_of_req_nor_asks_a_hold` |
| 06 §5.1 y §8 (R-LAB con disociación, la nota suprimible), 08 §4.10 (cancelación con bloqueo), §4 `SUPUESTO` 11, D56 (falla cerrado lo que no se puede hacer) | `SuppressAsync`, `ExpireAsync` y `BlockAsync` de los dos | `RequestsHandlersTests`; la prueba de D28 |
| Invariante 9, PRV-002 (sin datos personales en logs) | Los handlers no registran nada | La prueba de integración 1 (los logs, con EF en `Trace`, no traen el id de Ana, su usuario, su paso ni el texto de sus notas) |
| D56 (el gate: un almacén `Handled` exige su handler) | `PersonalDataInventory`, `RequestsModule` | `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests` (Api.Tests), `RequestsHandlersTests` (el registro) |

### Pruebas

- `tests/Jornada.Modules.Requests.Tests/Retention/RequestsAccessTests.cs` (9, nuevo):
  - los dieciocho campos exactos de un paso que pidió el titular, en orden: todas las columnas salvo las doce excluidas, más las cinco marcas (lo comprueba la reflexión de la entidad), con sus valores y los instantes al milisegundo. Ni el titular, ni el tenant, ni quien decide, ni la tarjeta, ni los cambios;
  - un paso que pidió otra persona, con cada marca verdadera solo cuando había algo que retener;
  - la teoría del texto de una nota (6 casos): suya, la respuesta a lo que pidió, las dos cosas, la respuesta a lo que pidió otra persona, y un tipo futuro suyo y ajeno. Los ocho campos exactos, por la reflexión de la entidad;
  - una nota suprimida: sin texto que entregar ni retener, con su compromiso.
- `tests/Jornada.Modules.Requests.Tests/Retention/RequestsHandlersTests.cs` (10, nuevo), sin SQL, con la sonda del tenant:
  - los dos pares, su estado en el inventario y su rectificación;
  - el registro en `AddRequestsModule`, con las cuentas;
  - el bloqueo que no toca nada (×2);
  - un sujeto sin trabajador que no encuentra nada ni lee (×2);
  - un trabajador y su cuenta que se leen bajo el tenant de la solicitud, y nada con otro tenant abierto (×2). La prueba falla si se quita `TenantScope.Begin`;
  - la supresión de los dos, sin preguntar al filtro;
  - la matriz de `ExpireAsync`, por personas y por fecha, sin leer nada.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Requests.cs` (3, nuevo), con SQL Server en Testcontainers y el motor real:
  - **Ana con cuatro pasos y cinco notas:**
    - un paso rechazado por su jefe, con su comentario y una nota suprimida por la retención;
    - uno aprobado con cambios por RH, con su comentario y una escalada;
    - uno pendiente;
    - uno que RH pidió a su nombre, asignado al jefe por usuario y rechazado con su comentario, donde Ana escribió una nota.

    Alrededor: un paso de Bruno con su comentario, uno de Carla (sin cuenta) que pidió RH, y en B un paso y una nota con el id de Ana. El paquete trae 11 elementos (la solicitud, su resolución, 4 pasos y 5 notas). Cada campo y cada marca se comprueban. Nada de quien decide, de RH, de Bruno, de Carla ni de B sale ni llega a un log, y tampoco la tarjeta, los cambios ni la sal.
  - **Por el usuario y sin cuenta:** el usuario de Ana solo no encuentra nada. Ana por su trabajador recibe sus pasos y sus notas en orden. Carla, sin cuenta, recibe su paso con el solicitante retenido y el comentario de RH retenido.
  - **Con un hold activo sobre las solicitudes de Ana** y el filtro real, para Ana y Bruno (los dos en la estructura, para que el filtro los ubique):
    - la supresión del paso no procede y la de la nota falla cerrado, sin preguntar;
    - el bloqueo solo registra la resolución;
    - la disociación conserva el paso y falla cerrado en la nota;
    - el bloqueo y el borrado por plazo fallan cerrado.

    Ninguna fila de las dos tablas cambia, ni en A ni en B, y el acceso entrega igual.
- `ArcoAccessExportTests` tiene ahora 28 pruebas. La del paquete de Compliance ve los dos almacenes de `req` `Delivered` y vacíos. `PersonalDataInventoryTests` refleja las dos líneas nuevas, y de `req` ya no queda nada pendiente.

**Mutaciones**, siete, cada una detectada y revertida (con `git checkout` de `src/`, `git status` sin cambios en `src/` y recompilado; al final, la solución recompila con `-warnaserror` sin advertencias):

1. `RequestsAccess` entrega el usuario de quien decidió (`decidedByUserId`) en vez de su marca: fallan las dos pruebas de los pasos de `RequestsAccessTests` y la prueba de integración 1.
2. `RequestsAccess` entrega el texto de toda nota (`delivered = row.Text is not null`): fallan dos casos de la teoría de `RequestsAccessTests` (el comentario sobre lo que pidió otra persona y el tipo futuro ajeno) y las pruebas de integración 1 y 2 (salen el comentario del jefe sobre el paso que pidió RH y el de RH a Carla).
3. `RequestsStoreHandler` sin `TenantScope.Begin` en el acceso y en la entrega: fallan las dos variantes de la prueba del tenant de `RequestsHandlersTests`.
4. `ApprovalStepHandler` sin el filtro del trabajador: fallan las tres pruebas de integración (salen los pasos de Bruno y de Carla).
5. `RequestNoteHandler` sin el filtro del trabajador: fallan las tres pruebas de integración (salen las notas de Bruno y de Carla).
6. `RequestsModule` sin registrar `RequestNoteHandler`: fallan la prueba del registro de `RequestsHandlersTests`, el gate de Api.Tests y las tres pruebas de integración (el paquete no se arma con un almacén `Handled` sin handler).
7. `ApprovalStepHandler` toma todo paso como pedido por el titular (`requestedByTitular: true`): fallan las pruebas de integración 1 y 2 (sale el usuario de RH como solicitante).

Las mutaciones 4, 5 y 7 cambian la consulta o la lógica del handler, que las pruebas unitarias no ejecutan con SQL; las detectan las de integración.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.Requests.Tests -c Release --no-build`: 88 tras fusionar `main` con #466: las 19 de esta parte (9 de `RequestsAccessTests` y 10 de `RequestsHandlersTests`) y las 69 de `Approvals/` (BLK-F2-004 4a).
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 503.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 235.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 312, con el gate del inventario.
- `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build`: 42.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `ArcoAccessExportTests`: 28 pruebas, tres corridas seguidas en verde sobre el código final. Las tres nuevas corrieron además con cada mutación que no es solo unitaria (seis de las siete).
  - Las clases que componen Requests o usan sus tablas, cuyas composiciones se validan al construir (los handlers piden `IEmployeeAccounts`, que `AddRequestsModule` registra ahora): 8 clases y 49 pruebas en verde en una corrida (`ApprovalInboxTests`, `WorkdayEndToEndTests`, `ApprovalApplicationTests`, `ApprovalDecisionTests`, `ApprovalStepSchemaTests`, `RequestNoteSchemaTests`, `CorrectionCounterProposalTests` y `CorrectionRequestTests`).
  - Los hosts de la API y del Worker, que registran Requests: 5 clases y 187 pruebas en verde en una corrida (`StructureEndpointsTests`, `LegalHoldEndpointsTests`, `AuditLogEndpointTests`, `TenantIsolationTests` y `AnchorDailyRootsJobTests`).
- `dotnet format whitespace --verify-no-changes` sobre los archivos C# tocados. Prettier no toca esta nota: `.prettierignore` deja fuera `docs/`.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Acceso ARCO de los pasos y notas de las solicitudes (33i-1e-2b)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD` y `python3 tools/check_banned_packages.py`.

La suite completa de integración no se corrió aquí: necesita más disco del que tiene este entorno. La corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10, fila "Solicitudes":** qué entrega el acceso de un paso y de una nota, campo por campo (arriba); qué textos de terceros alcanza (pregunta 90, con la 60); si entrega quién decidió (pregunta 92); y que la cancelación de un paso no procede mientras soporte el registro, y la de una nota borra su texto (pregunta 96).
- **06 ENT-ApprovalStep y ENT-RequestNote:** los índices por trabajador, si se deciden (pregunta 94).
- **06 §8:** que "notas borradas" es suprimir el texto y la sal de `req.RequestNote` en `retention.usp_DissociateEmployee` (33g-1), y que el paso se conserva seudónimo.

### Rollback

Revertir los dos commits, salvo lo que comparten con BLK-F2-004 (abajo). Sin migraciones, no queda nada en el esquema.

- Las dos líneas del inventario vuelven a `HandlerPending 33i-1`. Un paquete que se genere después nombra esos almacenes como pendientes; uno ya entregado se queda como su historia.
- Requests deja de referenciar `Compliance.Contracts`, y sus lockfiles vuelven a su estado.
- Del proyecto de pruebas se revierte solo `Retention/`. El proyecto (`.csproj`, `GlobalUsings.cs` y lockfile), su línea en `Jornada.slnx` y la `InternalsVisibleTo` de Requests se conservan: son también de BLK-F2-004, y sin ellos `dotnet test --solution Jornada.slnx` dejaría de correr las pruebas de `Approvals/` sin que nada falle. Un `git revert` del commit de código los borraría; hay que revertir solo las rutas de esta parte.
- Ningún handler de esta parte borra ni cambia nada: no hay datos que restaurar, y la bandeja de aprobaciones sigue igual.

## 26. Una entrega de acceso a la vez por solicitud (corrección)

### Qué falló

CI de #470 (BLK-F1-027 27g-1, solo web) en `1b86286d`: el Backend falló en `ArcoAccessExportTests.PRV_018_two_completions_of_one_access_at_the_same_time_deliver_it_once_and_the_loser_ends_refused`. Una de las dos completaciones terminó en `SqlException` 1205: SQL Server la eligió como víctima de un interbloqueo en el `SaveChangesAsync` de `RecordDeliveredAsync`. La prueba esperaba `ArcoAccessAlreadyDelivered`. No es de #470: es de este bloque (la prueba vino con los MINOR de #449, §17).

### Causa

Las dos completaciones leían, con `READ_COMMITTED_SNAPSHOT`, que no había ejecuciones, y cada una insertaba las suyas, una fila por categoría, en un solo `INSERT` de EF. Cada fila toma su llave X en `UQ_ArcoCommandRun_Execution` (solicitud, medida, categoría), en el orden de las filas. EF ordena las filas de una tabla por su llave primaria, y el `Id` es un UUIDv7 del mismo milisegundo para todas las categorías: el orden depende de los bits aleatorios. Con dos categorías, la mitad de las veces las dos completaciones van en órdenes opuestos. Si las dos insertan su primera fila antes de que alguna llegue a la segunda, cada una espera la llave que la otra tiene: interbloqueo. Si van en el mismo orden, la segunda espera la primera llave y termina en 2601, que ya se traducía a `ArcoAccessAlreadyDelivered`.

Evidencia local (SQL Server 2022 en Testcontainers, una prueba temporal que no se incluye):

- Con el `TABLOCKX` de la prueba, 30 corridas seguidas, todas en verde: aquí las dos completaciones casi nunca se entrelazan, en CI sí.
- Forzando el entrelazado (la transacción de la prueba inserta y retiene las dos llaves, y la suelta cuando las dos completaciones esperan), 12 corridas: 8 interbloqueos (1205), todos cuando las dos esperaban llaves distintas, y 4 negativas limpias, todas cuando esperaban la misma. El grafo de `system_health` (`xml_deadlock_report`) muestra las dos sesiones con llaves X de `UQ_ArcoCommandRun_Execution`, en el `INSERT` de varias filas de EF.

En producción, la víctima habría reintentado con el job, y el reintento termina en `ArcoAccessAlreadyDelivered`: la entrega nunca fue doble. Pero la negativa llegaba por un error de SQL y un reintento, no por la regla.

### Qué cambió

| Pieza | Archivo | Qué hace |
|---|---|---|
| Bloqueo de la entrega | `Retention/ArcoAccessPackages.cs` (`RecordDeliveredAsync`, `LockDeliveryAsync`, `DeliveryLockResource`) | Antes de leer nada, toma `sp_getapplock` exclusivo sobre `compl.ArcoDelivery/{solicitud}`, de la transacción del llamador, con 10 s de espera. La segunda completación espera a que la primera confirme y lee sus ejecuciones: termina en `ArcoAccessAlreadyDelivered` por la lectura previa (§16). |
| Sin transacción | el mismo | Fuera de una transacción, `RecordDeliveredAsync` lanza `InvalidOperationException` antes de leer: el bloqueo no tendría transacción que lo sostenga (`sp_getapplock` devuelve -999). El contrato ya decía "en la transacción del llamador". |
| Contrato | `Compliance.Contracts/Retention/IArcoAccessPackages.cs` | Documenta que dos completaciones de una solicitud corren una tras otra y la `TimeoutException` cuando la espera se agota. |
| Segunda barrera | el mismo `ArcoAccessPackages.cs` | La traducción de 2601/2627 se queda: un escritor que no tomara el bloqueo (hoy ninguno) seguiría frenado por la UQ, con el mismo código. |

Sin migraciones, endpoints, cambios al OpenAPI ni paquetes nuevos.

### Decisiones y `SUPUESTO:`

- **Bloqueo de aplicación en lugar de ordenar las inserciones.** Ordenar las filas por categoría dependería de cómo EF y SQL Server ordenan un `INSERT` de varias filas, que ninguno garantiza. El bloqueo por solicitud es el patrón del repositorio (BLK-F1-006 6d, `RetentionLocks` de §4, `MyPrivacyNotice.LockAsync`). Serializa solo las completaciones del acceso de una misma solicitud.
- `SUPUESTO:` **`TimeoutException` cuando el bloqueo no llega en 10 s** (o la sesión pierde un interbloqueo esperándolo). No se registra nada. No es una negativa: `ArcoAccessRefusedException` fallaría la exportación para siempre. Como cualquier error que no es de la exportación, `GenerateExportJob` la reintenta y, en el último intento, la falla con `GenerationFailed`. 10 s es la espera de los demás bloqueos.
- **El nombre del bloqueo lleva solo la solicitud.** Su id es un UUIDv7 único en la base, y `sp_getapplock` se limita a la base de datos. No nombra a nadie.

### Pruebas

`tests/Jornada.IntegrationTests/ArcoAccessExportTests.cs`:

- `PRV_018_two_completions_of_one_access_at_the_same_time_deliver_it_once_and_the_loser_ends_refused`: además de lo que ya exigía, comprueba en `sys.dm_tran_locks` que, mientras esperan, una completación espera el `TABLOCKX` de la prueba (`OBJECT`) y la otra el bloqueo de la entrega (`APPLICATION`). Sin el bloqueo, las dos esperaban la tabla. La aserción es determinista; el interbloqueo no lo era.
- `PRV_018_the_unique_key_of_the_executions_still_refuses_a_delivery_that_a_writer_without_the_lock_is_recording` (nueva): la transacción de la prueba inserta, sin confirmar, la ejecución de `Location` de la solicitud. La completación toma el bloqueo, no ve esa fila y espera su llave en la UQ (`KEY`). Cuando la prueba confirma, termina en `ArcoAccessAlreadyDelivered`. No queda nada suyo: solo la fila de la prueba, ningún archivo, la exportación `Running` y ninguna `PersonalDataProcessed`.
- `RecordAgainAsync` corre ahora dentro de `IUnitOfWork.ExecuteInTransactionAsync`, como la completación. La primera prueba comprueba además que, fuera de una transacción, `RecordDeliveredAsync` lanza `InvalidOperationException`.

Mutaciones:

1. Sin el bloqueo: falla la aserción de esperas de la prueba de las dos completaciones (`OBJECT` y `OBJECT`).
2. Sin traducir 2601/2627: falla la prueba de la UQ (sale la `DbUpdateException`).
3. El bloqueo con `@LockOwner = 'Session'`: la primera completación no lo suelta al confirmar, y la segunda termina en `TimeoutException` a los 10 s. Falla la prueba de las dos completaciones.
4. El bloqueo después de las lecturas: sobrevive. Es equivalente en resultado: la segunda lee antes de esperar, inserta después de que la primera confirma y la frena la UQ, con el mismo código. Tomarlo antes de leer solo le ahorra esa inserción.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 503.
- `dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release --no-build`: 599.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 241.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 312.
- `tests/Jornada.IntegrationTests`, `--filter-class "*.ArcoAccessExportTests"`: 29 pruebas en verde en dos corridas seguidas sobre el código final; las dos de las completaciones corrieron además con cada mutación.
- Los cinco gates de `tools/` en OK.

### Cambios a docs propuestos (PR de documentación aparte)

Ninguno nuevo. Sigue la propuesta de §17 para 07 API-Privacy-Admin: `ArcoAccessAlreadyDelivered` también responde a dos completaciones simultáneas.

### Rollback

Revertir el commit de código y el de pruebas. Sin migraciones ni datos: el bloqueo vive solo mientras dura la transacción de cada completación. Sin él vuelve el interbloqueo ocasional, que el job reintenta.

## 27. Acceso ARCO de las delegaciones y los escalamientos de las aprobaciones (parte 33i-1e-3)

**Numeración.** §25 y las preguntas 90 a 96 son de 33i-1e-2b (PR #464). §26 es del PR #474, que no está en la base de esta parte. Esta sección es §27 y sus preguntas empiezan en la 97.

**Base.** Esta parte salió de la rama de BLK-F2-004 parte 4b (PR #472, `48d15233`), que crea las dos tablas. Cuando #472 se fusionó en `main` (`2d806497`), `main` se fusionó en la rama de esta parte (`5cf0189a`), sin cambiar el árbol que se verificó sobre la rama de #472.

La parte 4b de BLK-F2-004 creó `req.ApprovalDelegation` y `req.ApprovalEscalation`, sin escritor todavía, y las dejó en el inventario como `HandlerPending 33i-1` (su `SUPUESTO` 33 y su `PA-F2-004-12`). Esta parte escribe sus handlers antes de que la parte 4c escriba una delegación o la 4j un escalamiento con datos reales (D56: "antes de usarse con datos reales"). Con ella, de `req` vuelve a no quedar nada pendiente.

Construye tres cosas:

- los dos handlers completos de `Requests`, cada uno con su acceso (`AccessAsync` y `DeliverAsync`) y todas las operaciones de `IRetentionHandler`;
- una base para los almacenes de `req` que se conservan seudónimos (`PseudonymousRequestsStoreHandler`), con la supresión y la retención del paso de §25. El paso ahora deriva de ella, sin cambiar lo que hace;
- sus dos líneas del inventario, de `HandlerPending 33i-1` a `Handled`.

No tiene migraciones, endpoints, cambios al OpenAPI, tablas, paquetes ni referencias nuevas. `db/security/table-classes.json` y los `packages.lock.json` no cambian: Requests ya referencia `Compliance.Contracts` desde §25.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Base de los almacenes seudónimos | `Requests/Retention/RequestsHandlers.cs` | `PseudonymousRequestsStoreHandler`, abstracta, sobre `RequestsStoreHandler` (§25). Fija, selladas, la supresión (`NotApplicable(LegalObligation)`) y la matriz de `ExpireAsync` del paso, para que los tres almacenes no diverjan. `ApprovalStepHandler` deriva de ella; sus pruebas de §25 siguen iguales. |
| Qué se entrega de cada fila | `Requests/Retention/RequestsAccess.cs` | `Record(ApprovalDelegationRecord, …)` y `Record(ApprovalEscalationRecord)`: un `PersonalDataRecord` por fila, campo por campo (abajo). |
| Los dos handlers | `Requests/Retention/ApprovalDelegationHandlers.cs` (nuevo) | `ApprovalDelegationHandler` y `ApprovalEscalationHandler`. Solo piden `RequestsDbContext` (regla R10) e `IEmployeeAccounts`. |
| Registro | `RequestsModule.cs` | Los dos como `IPersonalDataHandler`, con alcance `Scoped`, como los de §25. |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | Las dos líneas pasan a `Handled`. |
| Pruebas | `tests/Jornada.Modules.Requests.Tests/Retention/` y `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Requests.cs` | Abajo. La prueba del paquete de Compliance ve ahora los cuatro almacenes de `req` `Delivered` y vacíos. |

Los hosts de la API y del Worker ya componen Requests, así que el gate de D56 encuentra los dos handlers sin otro cambio.

### El titular y sus usuarios

- **De una delegación,** el titular es el delegante o el delegado (`DelegatorEmployeeId`, `DelegateEmployeeId`; RN-202). La delegación es una relación entre los dos, como la de un jefe en `org.ManagerAssignment` (§17), y cada uno la recibe con su papel.
- **De un escalamiento,** el titular es el trabajador del paso que escaló (`SubjectEmployeeId` de `req.ApprovalStep`), como el paso mismo (§25). El handler lo une con su paso por la llave foránea, que incluye el tenant (`FK_ApprovalEscalation_ApprovalStep`), con los dos lados bajo el filtro de EF y la RLS de `req`. El aprobador al que escaló no es titular del escalamiento, como no lo es del paso quien lo decide (pregunta 93; aquí, pregunta 98).
- **Un sujeto dado solo por usuario no encuentra nada y no se lee nada,** como en §25. Un usuario aparece en las dos tablas solo como quien creó o cambió una delegación, que le llega por la bitácora (§24), o como el destino de un escalamiento, que es sobre la solicitud de otra persona (pregunta 98).
- **Los usuarios del titular** son los de §25 (el del sujeto y el de su cuenta en el tenant, en cualquier estado). Solo sirven para saber si él creó o cambió una delegación.

### Qué entrega cada almacén

Se entregan todas las delegaciones del titular en cualquier estado, en el orden en que empiezan (`StartDate`, luego el id), y todos los escalamientos de sus pasos en el orden en que se registraron (`RecordedAtUtc`, luego el id). El paquete los ordena después por id (§16).

**`req.ApprovalDelegation`** (el id del registro es el de la delegación):

| Campo | Columna | Forma | Nota |
|---|---|---|---|
| `role` | `DelegatorEmployeeId` o `DelegateEmployeeId` | texto | `Delegator` si el titular delega ("delegante", RN-202); `Delegate` si es el delegado. |
| `counterpartEmployeeId` | la otra de las dos | id | La otra persona: a quién dio sus pasos o de quién los decide. Solo su id (pregunta 97). |
| `startDate` | `StartDate` | fecha | Incluida (BLK-F2-004, `SUPUESTO` 30). |
| `endDate` | `EndDate` | fecha | Incluida. |
| `subjectKinds` | `SubjectKindsJson` | texto | El texto canónico guardado (`["PunchCorrection","Vacation"]`). Uno que no es canónico falla cerrado (abajo). |
| `reassignPending` | `ReassignPending` | booleano | Si mueve los pasos pendientes del delegante (RN-202). |
| `isDefault` | `IsDefault` | booleano | Tal como está guardado. Qué significa espera `PA-F2-004-11`. |
| `status` | `Status` | texto | `Active` o `Ended` (BLK-F2-004, `SUPUESTO` 29). |
| `createdAt` | `CreatedAtUtc` | instante | |
| `createdByUserId` | `CreatedByUserId` | id o nulo | Su usuario, solo si él la creó. |
| `createdByWithheld` | — | booleano | Verdadero cuando la creó otra persona (RH por un jefe, 07: "o de un jefe, por RH"; o la otra persona de la delegación). |
| `updatedAt` | `UpdatedAtUtc` | instante o nulo | El último cambio: terminarla antes (`POST /approval-delegations/{id}/end`, 07). |
| `updatedByUserId` | `UpdatedByUserId` | id o nulo | Su usuario, solo si él la cambió. |
| `updatedByWithheld` | — | booleano | Verdadero cuando la cambió otra persona. |

Son todas las columnas salvo `Id`, `TenantId` y `RowVersion`, más las dos marcas: las dos personas se vuelven el papel y la contraparte. La prueba lo comprueba con la reflexión de la entidad.

**`req.ApprovalEscalation`** (el id del registro es el del escalamiento):

| Campo | Columna | Forma | Nota |
|---|---|---|---|
| `approvalStepId` | `ApprovalStepId` | id | El paso que escaló: su registro en `req.ApprovalStep` (§25). |
| `escalationLevel` | `EscalationLevel` | entero | Cuál de sus escalamientos es. |
| `escalatedToWithheld` | — | booleano | Verdadero si la fila nombra a dónde escaló (`EscalatedToEmployeeId`, el jefe del jefe; `EscalatedToUserId`, un usuario). Con los dos nulos escaló a RH del alcance, que es un grupo (BLK-F2-004, `SUPUESTO` 28): nadie está nombrado y es falso. |
| `recordedAt` | `RecordedAtUtc` | instante | Cuándo lo registró el sistema. |
| `actorKind` | `ActorKind` | texto | `System`: el único actor que admite `CK_ApprovalEscalation_Actor`. |
| `actorWithheld` | — | booleano | Verdadero si la fila nombrara a un usuario como actor o "en nombre de" (`ActorUserId`, `OnBehalfOfUserId`). El CHECK lo impide, así que hoy siempre es falso. Si un día una persona escalara, sería un tercero y se retendría. |

Son todas las columnas salvo `Id`, `TenantId`, las dos del destino y las dos del actor, más las dos marcas (10 − 6 + 2 = 6).

No se entregan:

- el tenant ni la columna que nombra al titular, que nombra el paquete;
- quién creó o cambió una delegación cuando no fue el titular (`CreatedByUserId`, `UpdatedByUserId`): RH, un jefe o la otra persona, como el actor de la bitácora (§24). Cada uno se retiene con su marca (pregunta 99);
- a dónde escaló un paso (`EscalatedToEmployeeId`, `EscalatedToUserId`): el jefe del jefe o un usuario, como quién decide un paso en §25 (pregunta 92). Se retiene con su marca (pregunta 100);
- un usuario actor de un escalamiento (`ActorUserId`, `OnBehalfOfUserId`), que hoy no puede existir, con su marca;
- `RowVersion` de la delegación, el control de concurrencia, que no es dato personal.

Lo demás sigue la forma de §21: los días como fecha ISO, los instantes en UTC al milisegundo, el nivel como entero, los ids como id, y cada marca `…Withheld` verdadera solo cuando había algo que retener. Nada de esto llega a un log.

**Quién creó o cambió, frente a §25.** En el paso (§25) y en los actos de Compliance (§21), `CreatedByUserId` y `UpdatedByUserId` nunca se entregan, porque quien cambia un paso es su aprobador. Una delegación, en cambio, la crea o la termina casi siempre una de sus dos personas: 07 la llama "Delegaciones propias (o de un jefe, por RH)". Por eso sigue la regla del actor de la bitácora (§24): el usuario del titular se entrega cuando fue él, y el de cualquier otra persona se retiene con su marca (pregunta 99).

### Cómo falla cerrado

- **Tipos que no son su texto canónico.** `SubjectKindsJson.Read` (BLK-F2-004 parte 4b, `SUPUESTO` 32) solo lee el texto que da `SubjectKindsJson.Write`. El CHECK de la columna solo exige JSON válido que empieza con `["` y termina con `"]`, así que una fila escrita a mano, o por un error futuro, puede traer otro orden, repetidos, otra caja, un nombre desconocido o un elemento que no es cadena. `RequestsAccess` no la entrega como algo parecido ni la omite en silencio, porque el paquete diría `Delivered` sin ella. Lanza `InvalidOperationException` con un motivo sin ids ni el texto guardado. La tubería revierte la operación de la categoría, y la exportación la reintenta y al final falla con `ExportGenerationFailed`, como un handler que rompe el contrato (§16). El log del motor lleva solo el tipo de la excepción (`EventId` 2904). La prueba de integración 2 lo comprueba: no hay archivo, y el log no trae el id de la fila, de Ana, de Carla ni el texto.
- **Una fila que no es del titular** que llegara a `Record` (un handler sin su filtro): `ArgumentException`. Es defensa en profundidad; los filtros de los handlers ya la dejan fuera.
- **Otro tenant abierto en el flujo:** la base de §25 lo rechaza antes de leer nada (`TenantScope.Begin` con el tenant de la operación).

### Retención, supresión y bloqueo

06 §5.1 hace mutable la delegación ("Configuración y solicitudes"; se termina con `Status`, sin endpoint que la borre: BLK-F2-004, `SUPUESTO` 34) y append-only el escalamiento (`DENY UPDATE, DELETE` y su trigger). 06 §8 da a las solicitudes R-LAB con disociación, y 08 §4.10 les da la cancelación por bloqueo "mientras sirvan de soporte laboral". Ninguna de las dos tablas tiene texto libre: sus datos personales son ids. Por eso las dos siguen lo que §25 decidió para el paso:

| Almacén | Rectificación | `SuppressAsync` (resolución) | `ExpireAsync` (plazo) | `BlockAsync` (resolución) |
|---|---|---|---|---|
| `req.ApprovalDelegation` | `ByCorrectionEvent` | `NotApplicable(LegalObligation)`, sin leer ni preguntar al filtro | `Dissociate`: no toca nada (`Of([])`; sus ids quedan seudónimos al disociar al trabajador en `org.Employee`, §17); `Block`: falla cerrado (BLK-F2-001); `Delete`: falla cerrado (R-LAB nunca borra) | Solo se registra la resolución |
| `req.ApprovalEscalation` | `ByCorrectionEvent` | `NotApplicable(LegalObligation)`, sin leer ni preguntar al filtro | Igual. Además ninguna operación puede cambiar la fila: es append-only | Solo se registra la resolución |

- **`IsHeld()` antes de borrar (D28).** Ningún camino de esta parte borra, así que ninguno pregunta al filtro. La prueba con un hold activo sobre las solicitudes de Ana, con el filtro real de `Requests`, recorre ahora los cuatro almacenes de `req`:
  - ninguna operación toca una fila de las cuatro tablas, ni en A ni en B. Se compara cada columna, con el `RowVersion` del paso y de la delegación, y se exige que cada tabla tenga filas en cada tenant;
  - el filtro no se consulta ni una vez y no se escribe ninguna entrada de purga;
  - el acceso sigue entregando lo que el hold conserva.
- **La retención de los escalamientos** (BLK-F2-004, `SUPUESTO` 33). La tabla es `AppendOnly` sin `retentionDelete`, y su llave foránea al paso es `NO ACTION`. Como R-LAB nunca borra un paso (§25), tampoco borra sus escalamientos, y la clase no necesita `retentionDelete`. Si un día la retención borrara pasos, primero tendría que borrar sus escalamientos, con `retentionDelete` como `time.RiskSignal` y `IsHeld()` antes.
- **Consecuencia:** ninguna. Una resolución que suprime `Requests` ya fallaba cerrado por `req.RequestNote` (§25), una que bloquea sigue registrando solo la resolución, y la disociación por plazo de la categoría ya fallaba cerrado por `compl.ArcoRequest` (§21) y `req.RequestNote`. Ningún job de retención corre todavía.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El titular de una delegación es el delegante o el delegado,** y cada uno la recibe con su papel. Un sujeto dado solo por usuario no encuentra nada.
- `SUPUESTO:` **La contraparte se entrega por su id.** Es la otra persona de una relación del titular, como el jefe de `org.ManagerAssignment` en §17, y es la recomendación de `PA-F2-004-12`. El delegado sabe por quién decide ("por delegación de X", RN-202), y el delegante sabe a quién dio sus pasos. Solo el id: ni su nombre ni su usuario (pregunta 97).
- `SUPUESTO:` **Quién creó o cambió una delegación, solo si fue el titular,** como el actor de la bitácora (§24). Se aparta de §25 porque una delegación es un acto propio de sus dos personas (pregunta 99).
- `SUPUESTO:` **El titular de un escalamiento es el trabajador del paso.** El aprobador al que escaló no lo es, como no lo es del paso quien lo decide (pregunta 93). Sus actos le llegan por la bitácora, y el escalamiento es sobre la solicitud de otra persona (pregunta 98).
- `SUPUESTO:` **El destino de un escalamiento se retiene;** que escaló, cuándo y con qué nivel se entrega. Es la regla de quién decide un paso (§25, pregunta 92). La marca es falsa cuando escaló a RH del alcance, porque nadie está nombrado. No se deduce una categoría de destino: 06 no la guarda, y deducirla de qué columna está llena sería adivinar (pregunta 100).
- `SUPUESTO:` **Los tipos se entregan como su texto canónico guardado,** sin reinterpretarlo, y cualquier otro texto falla cerrado (arriba).
- `SUPUESTO:` **`IsDefault` se entrega tal como está guardado,** aunque su significado espera `PA-F2-004-11`. Es una columna de la fila del titular. Mientras tanto 4c no crea filas con `IsDefault = 1` (BLK-F2-004, `SUPUESTO` 31).
- `SUPUESTO:` **Las dos tablas se conservan como el paso:** la supresión no procede, la disociación por plazo las deja seudónimas, el bloqueo por plazo espera BLK-F2-001 y nada se borra. Las tres comparten la base `PseudonymousRequestsStoreHandler`, con esas operaciones selladas.
- `SUPUESTO:` **Rectificación por evento de corrección,** fijada para toda la categoría en la base de §25 (`ByCorrectionEvent`). Nadie edita un escalamiento, y una delegación no se edita: se termina y se crea otra (07 solo tiene `POST` y `/end`). Su corrección es esa nueva fila (pregunta 101).
- `SUPUESTO:` **Índices.** Las delegaciones se leen por los dos índices de 4b (`IX_ApprovalDelegation_Delegator` e `IX_ApprovalDelegation_Delegate`, con el tenant al frente). Los escalamientos se leen por los pasos del trabajador, que no tienen índice por trabajador (pregunta 94 de §25). No hace falta migración.
- **Sin registros** en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: PRV-018 y TST-098 esperan las rebanadas que faltan y 33l-1, y RN-202 y RN-203 esperan las partes 4c y 4j de BLK-F2-004. No se citan ids de criterios de aceptación.

### `PREGUNTA ABIERTA` (continúan las de §25, que llegan a la 96)

97. **La contraparte de una delegación.** ¿Entrega el acceso el id de la otra persona de una delegación? (Así: sí, solo el id, como el jefe en §17. Recomendación: mantenerlo. El delegado necesita saber por quién decide, y el delegante a quién dio sus pasos. Si el dueño decide retenerla, basta con cambiar `counterpartEmployeeId` por una marca en `RequestsAccess` y ajustar sus pruebas.)
98. **El acceso del aprobador al que escaló un paso.** Un jefe del jefe o un usuario al que escaló el paso de otra persona no recibe ese escalamiento como suyo. (Recomendación: mantenerlo, como la pregunta 93. Si se decide entregárselo, que sea en un almacén aparte, sin el trabajador ni su paso.)
99. **Quién creó o cambió una delegación.** ¿Se entrega el usuario del titular cuando él la creó o la terminó, como el actor de la bitácora (§24), o nunca, como en el paso (§25)? (Así: se entrega solo el suyo, y el de otra persona se retiene con su marca. Recomendación: una sola regla para las columnas `[C]` de las tablas de solicitudes en 08 §4.10.)
100. **El destino de un escalamiento para el trabajador.** ¿Ve el trabajador a quién escaló su solicitud, o al menos su categoría (el jefe del jefe, RH del alcance, un usuario)? (Así: solo la marca. Recomendación: decidirlo con la pregunta 92, una regla para la pantalla y el acceso. Si se quiere la categoría, que 06 la guarde como columna, en lugar de deducirla.)
101. **La rectificación de una delegación.** ¿Es `ByCorrectionEvent` (terminarla y crear otra), o una edición auditada mientras no haya empezado? (Así: `ByCorrectionEvent`, como toda la categoría. Recomendación: que 08 §4.10 lo diga cuando 4c defina sus comandos.)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018 y 08 §4.10 (acceso a las solicitudes: "Procede"), D56 (un almacén `Handled` entrega por el mismo contrato) | `ApprovalDelegationHandler`, `ApprovalEscalationHandler`, `RequestsAccess`, `PersonalDataInventory` | `ArcoAccessExportTests.PRV_018_the_access_delivers_her_delegations_with_her_role_and_counterpart_and_the_escalations_of_her_steps_and_nothing_of_who_created_them_where_they_went_others_or_tenant_B`; `PRV_018_a_user_alone_finds_no_delegation_nor_escalation_each_person_of_a_delegation_finds_hers_and_kinds_not_canonical_fail_the_access_closed`; `ApprovalDelegationAccessTests` (15) |
| RN-202 (delegante y delegado) y RN-203 (escalamiento por el sistema) | `RequestsAccess` (papel, contraparte, actor) | Las dos pruebas de integración nuevas; `ApprovalDelegationAccessTests` |
| Protección de datos de terceros | `RequestsAccess` (quién creó o cambió, el destino y el actor, retenidos), los filtros por persona | La prueba de integración 1 nueva (nada de RH, del jefe del jefe, de la delegación de Bruno y Carla ni del escalamiento de Bruno); `ApprovalDelegationAccessTests` |
| Integridad del dato entregado (fallar cerrado) | `RequestsAccess` (`SubjectKindsJson.Read`) | La teoría de `ApprovalDelegationAccessTests` (9 textos); la prueba de integración 2 nueva (la exportación falla con `ExportGenerationFailed`) |
| 07 §1.3, SEC-003, RLS (nada de otro tenant) | Los filtros de EF, la RLS de `req`, la unión por tenant, `TenantScope.Begin` en la base | La prueba de integración 1 nueva (la delegación y el escalamiento con el id de Ana en B no salen); la prueba de tenant de `RequestsHandlersTests` (×4) |
| D28 (`IsHeld()` antes de suprimir) | Ningún handler borra | `ArcoAccessExportTests.D28_under_a_legal_hold_the_access_of_the_requests_still_delivers_and_no_operation_changes_a_row_of_req_nor_asks_a_hold`, ahora con las cuatro tablas |
| 06 §5.1 y §8 (R-LAB con disociación, el escalamiento append-only), 08 §4.10, §4 `SUPUESTO` 11, D56 | `PseudonymousRequestsStoreHandler` | `RequestsHandlersTests`; la prueba de D28 |
| Invariante 9, PRV-002 (sin datos personales en logs) | Los handlers no registran nada; el motivo de la falla cerrada no lleva ids | Las dos pruebas de integración nuevas (los logs no traen ids de Ana, de sus filas ni el texto dañado) |
| D56 (el gate: un almacén `Handled` exige su handler) | `PersonalDataInventory`, `RequestsModule` | `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests` (Api.Tests), `RequestsHandlersTests` (el registro) |

### Pruebas

- `tests/Jornada.Modules.Requests.Tests/Retention/ApprovalDelegationAccessTests.cs` (15, nuevo):
  - los catorce campos exactos de una delegación que Ana dio y creó, en orden: todas las columnas salvo las tres excluidas, más las dos marcas (lo comprueba la reflexión de la entidad), con su papel, su contraparte, su usuario y los instantes al milisegundo;
  - una delegación a Ana que creó RH y terminó el delegante: su papel, la contraparte, los dos usuarios retenidos con su marca; y la misma vista por el delegante, que recibe su propio usuario;
  - una sin quién la creó ni la cambió: las marcas falsas;
  - una de otras dos personas: `ArgumentException`, sin ids en el mensaje;
  - la teoría de los tipos que no son canónicos (9 casos: otro orden, un espacio, repetidos, un nombre desconocido, vacío, otra caja, un número, un objeto y algo que no es JSON): `InvalidOperationException`, sin ids ni el texto en el mensaje;
  - los seis campos exactos de un escalamiento al jefe del jefe, por la reflexión de la entidad, sin el destino;
  - uno a un usuario y uno a RH del alcance, y uno con un usuario actor o "en nombre de" (que el CHECK impide): cada marca verdadera solo cuando había algo que retener, y nunca su id.
- `tests/Jornada.Modules.Requests.Tests/Retention/RequestsHandlersTests.cs` (de 10 a 16), sin SQL, con la sonda del tenant:
  - los cuatro pares, su rectificación y el registro de los cuatro handlers en `AddRequestsModule`;
  - el bloqueo que no toca nada, el sujeto sin trabajador que no lee nada y el tenant de la solicitud (×4 cada uno). La prueba del tenant falla si se quita `TenantScope.Begin`;
  - la supresión del paso, la delegación y el escalamiento, que no procede, y la de la nota, que espera 33g-1, sin preguntar al filtro;
  - la matriz de `ExpireAsync` de los cuatro, por personas y por fecha, sin leer nada.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Requests.cs` (de 3 a 5), con SQL Server en Testcontainers y el motor real. Las filas se insertan con SQL directo, como las pruebas de esquema de 4b, sobre el mundo de §25:
  - **Las delegaciones y los escalamientos de Ana:**
    - una delegación que Ana dio a Bruno y creó ella;
    - una que su jefe le dio, que creó RH y que el jefe terminó antes;
    - una de Bruno a Carla;
    - tres escalamientos de los pasos de Ana: el aprobado, a RH del alcance; el pendiente, al jefe del jefe y luego a un usuario;
    - uno del paso de Bruno;
    - en B, una delegación con el id de Ana y un escalamiento del paso de su id.

    El paquete trae 16 elementos (los 11 de §25, 2 delegaciones y 3 escalamientos). Cada campo y cada marca se comprueban, y la contraparte es Bruno en una y el jefe en la otra. Nada de RH, del usuario del jefe, del jefe del jefe ni de su usuario sale, ni de la delegación de Bruno y Carla, del escalamiento de Bruno o de B. Ningún id de Ana, de sus filas ni de sus contrapartes llega a un log.
  - **Por el usuario, por cada persona y con tipos dañados:**
    - el usuario de Ana solo no encuentra nada;
    - Ana recibe sus delegaciones y sus escalamientos en orden;
    - Bruno es el delegado de la de Ana, con quién la creó retenido, y el delegante de la suya a Carla, con su propio usuario;
    - Carla, sin cuenta, recibe la suya con quién la creó retenido.

    Después se inserta a mano una delegación a Ana con los tipos fuera de orden, que el CHECK deja pasar. Su acceso falla cerrado y el de Bruno no cambia. La exportación de Ana falla con `ExportGenerationFailed`, sin archivo y sin nada de la fila en el log.
  - **La prueba de D28** recorre los cuatro almacenes, con filas en cada tabla en A y en B. El paquete trae 16.
- `ArcoAccessExportTests` tiene ahora 30 pruebas. La del paquete de Compliance ve los cuatro almacenes de `req` `Delivered` y vacíos. `PersonalDataInventoryTests` refleja las dos líneas nuevas: de `req` ya no queda nada pendiente.

**Mutaciones**, ocho, cada una detectada y revertida. Se revirtió con `git checkout` de `src/` y se comprobó `git status` sin cambios en `src/`. Al final, la solución recompila con `-warnaserror` sin advertencias. Cada una corrió con las pruebas unitarias de Requests y las cinco de integración de `ArcoAccessExportTests.Requests.cs` (la 7 también con `Api.Tests`; la 6 es solo unitaria):

1. `RequestsAccess` entrega siempre el usuario que creó la delegación: fallan la prueba de la delegación creada por RH de `ApprovalDelegationAccessTests` y las dos de integración nuevas (sale el usuario de RH; Carla recibe el de Bruno).
2. `ApprovalDelegationHandler` sin el filtro de la persona y `RequestsAccess` sin su defensa: **entrega delegaciones de otras personas**. Fallan la prueba de la delegación de otras dos personas y tres de integración (las dos nuevas y la de D28: sale la de Bruno a Carla y el paquete trae 17 elementos). Con la defensa en su lugar, el acceso fallaría antes de entregar.
3. `ApprovalEscalationHandler` sin el filtro del trabajador del paso: fallan las mismas tres de integración (sale el escalamiento del paso de Bruno).
4. `RequestsAccess` entrega a dónde escaló un paso (`escalatedToEmployeeId`): fallan las dos pruebas de escalamientos de `ApprovalDelegationAccessTests` (los campos por la reflexión y el id ajeno) y la primera de integración nueva.
5. `RequestsAccess` acepta tipos que no son su texto canónico: fallan los nueve casos de la teoría y la segunda de integración nueva (la exportación se completa).
6. `RequestsStoreHandler` sin `TenantScope.Begin`: fallan las cuatro variantes de la prueba del tenant de `RequestsHandlersTests`, entre ellas las de la delegación y el escalamiento.
7. `RequestsModule` sin registrar `ApprovalEscalationHandler`: fallan la prueba del registro, el gate de Api.Tests y cuatro de las cinco de integración (el paquete no se arma con un almacén `Handled` sin handler).
8. `RequestsAccess` con los papeles al revés: fallan las dos pruebas de los papeles de `ApprovalDelegationAccessTests` y las dos de integración nuevas.

Las mutaciones 2 y 3 cambian la consulta del handler, que las pruebas unitarias no ejecutan con SQL; las detectan las de integración.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.Requests.Tests -c Release --no-build`: 136 (antes 115: 15 de `ApprovalDelegationAccessTests` y 6 casos más de `RequestsHandlersTests`, que pasa de 10 a 16).
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 503.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 241.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 312, con el gate del inventario.
- `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build`: 42.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `ArcoAccessExportTests`: 30 pruebas, tres corridas en verde sobre el código final: dos seguidas antes de las mutaciones y una después, con la solución recompilada. Las cinco de `ArcoAccessExportTests.Requests.cs` corrieron además con cada mutación que no es solo unitaria (siete de las ocho).
  - Las clases que componen Requests o usan sus tablas, y los hosts de la API y del Worker, que registran Requests: 15 clases y 244 pruebas en verde en una corrida (26 min). Son `ApprovalInboxTests`, `WorkdayEndToEndTests`, `ApprovalApplicationTests`, `ApprovalDecisionTests`, `ApprovalStepSchemaTests`, `RequestNoteSchemaTests`, `CorrectionCounterProposalTests`, `CorrectionRequestTests`, `ApprovalDelegationSchemaTests`, `ApprovalEscalationSchemaTests`, `StructureEndpointsTests`, `LegalHoldEndpointsTests`, `AuditLogEndpointTests`, `TenantIsolationTests` y `AnchorDailyRootsJobTests`.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 11 archivos C# tocados: sin cambios. Prettier no toca esta nota: `.prettierignore` deja fuera `docs/`.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Acceso ARCO de las delegaciones y los escalamientos (33i-1e-3)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD` y `python3 tools/check_banned_packages.py`: los cinco en OK.

La suite completa de integración no se corrió aquí: necesita más disco del que tiene este entorno. La corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10, fila "Solicitudes":** qué entrega el acceso de una delegación y de un escalamiento, campo por campo (arriba); la contraparte (pregunta 97); quién creó o cambió (pregunta 99); el destino de un escalamiento (pregunta 100); y la rectificación de una delegación (pregunta 101).
- **06 §8 (D56):** que las dos tablas son de la categoría `Requests`, se conservan seudónimas por R-LAB y nunca se borran, así que el escalamiento no necesita `retentionDelete` (BLK-F2-004, `PA-F2-004-12`).

### Rollback

Revertir los tres commits. Sin migraciones, no queda nada en el esquema.

- Las dos líneas del inventario vuelven a `HandlerPending 33i-1`. Un paquete que se genere después nombra esos almacenes como pendientes; uno ya entregado se queda como su historia.
- `ApprovalStepHandler` vuelve a declarar su supresión y su retención, que son las mismas.
- Ningún handler de esta parte borra ni cambia nada, y las dos tablas siguen sin escritor: no hay datos que restaurar.

## 28. Acceso ARCO de las solicitudes y sus eventos (parte 33i-1e-4)

**Numeración.** §27 y las preguntas 97 a 101 son de 33i-1e-3 (PR #475), y §26 es del PR #474. Esta sección es §28 y sus preguntas empiezan en la 102.

**Base.** Esta parte sale de la rama de BLK-F2-004 parte 4e-1 (PR #477, `d986275e`), que crea las dos tablas y trae `main` con #476. Cuando #477 se fusionó en `main` (`78e27195`), `main` se fusionó en la rama de esta parte (`11799555`) sin cambiar el árbol que se verificó: el árbol de `d986275e` y el de `78e27195` son el mismo.

La parte 4e-1 de BLK-F2-004 creó `req.Request` (la base de toda solicitud, sin subtipos) y `req.RequestEvent` (sus transiciones, append-only), sin escritor todavía, y las dejó en el inventario como `HandlerPending 33i-1` (su `SUPUESTO` 72). Esta parte escribe sus handlers antes de que el primer subtipo (BLK-F2-005) escriba una solicitud con datos reales (D56: "antes de usarse con datos reales"). Con ella, de `req` vuelve a no quedar nada pendiente.

Construye dos cosas:

- los dos handlers completos de `Requests`, cada uno con su acceso (`AccessAsync` y `DeliverAsync`) y todas las operaciones de `IRetentionHandler`, sobre la base seudónima de §27;
- sus dos líneas del inventario, de `HandlerPending 33i-1` a `Handled`.

No tiene migraciones, endpoints, cambios al OpenAPI, tablas, paquetes ni referencias nuevas. `db/security/table-classes.json` y los `packages.lock.json` no cambian.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Qué se entrega de cada fila | `Requests/Retention/RequestsAccess.cs` | `Record(RequestRecord, …)` y `Record(RequestEventRecord, …)`: un `PersonalDataRecord` por fila, campo por campo (abajo), y la lectura estricta de una columna JSON que decide si falla cerrado. |
| Los dos handlers | `Requests/Retention/RequestHandlers.cs` (nuevo) | `RequestHandler` y `RequestEventHandler`, los dos sobre `PseudonymousRequestsStoreHandler` (§27). Solo piden `RequestsDbContext` (regla R10) e `IEmployeeAccounts`. |
| Registro | `RequestsModule.cs` | Los dos como `IPersonalDataHandler`, con alcance `Scoped`, como los de §25 y §27. |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | Las dos líneas pasan a `Handled`. |
| Documentación de la base | `RequestsStoreHandler.cs`, `RequestsHandlers.cs` | Solo los comentarios: el titular de una solicitud y de sus eventos, y que una solicitud tampoco se edita. Ningún comportamiento cambia. |
| Pruebas | `tests/Jornada.Modules.Requests.Tests/Retention/` y `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Requests.cs` | Abajo. La prueba del paquete de Compliance ve ahora los seis almacenes de `req` `Delivered` y vacíos. |

Los hosts de la API y del Worker ya componen Requests, así que el gate de D56 encuentra los dos handlers sin otro cambio.

### El titular y sus usuarios

- **De una solicitud,** el titular es su beneficiario (`EmployeeId`; 06 ENT-Request: "beneficiario"), la haya presentado él, su jefe o RH (`Origin` `Employee`, `Manager`, `Hr`, `Collective` o `NoticeClassification`). Es la regla del paso, cuyo titular es el trabajador de su sujeto (§25). La consulta usa el índice `IX_Request_TenantId_EmployeeId_EffectiveFrom`.
- **De un evento,** el titular es el beneficiario de su solicitud, como el del escalamiento es el trabajador de su paso (§27). El handler une el evento con su solicitud por la llave foránea, que incluye el tenant (`FK_RequestEvent_Request`), con los dos lados bajo el filtro de EF y la RLS de `req`. Lee los eventos por el agrupado `CIX_RequestEvent` (tenant, solicitud, instante).
- **Quien aprueba una solicitud ajena no es su titular.** Un jefe o RH que decidió la solicitud de otra persona no recibe esa solicitud ni ese evento como suyos, como no recibe el paso (pregunta 93) ni el escalamiento (pregunta 98). Su acto le llega por la bitácora (§24).
- **Un sujeto dado solo por usuario no encuentra nada y no se lee nada,** como en §25 y §27. Un usuario aparece en las dos tablas solo como quien presentó, creó, cambió o actuó.
- **Los usuarios del titular** son los de §25 (el del sujeto y el de su cuenta en el tenant, en cualquier estado). Solo sirven para saber si él presentó, creó o cambió la solicitud, o si actuó, o se actuó en su nombre, en un evento.

### Qué entrega cada almacén

Se entregan todas las solicitudes del titular en cualquier estado, en el orden en que se presentaron (`SubmittedAtUtc`, luego el id), y todos los eventos de sus solicitudes en el orden en que se registraron (`RecordedAtUtc`, luego el id). El paquete los ordena después por id (§16).

**`req.Request`** (el id del registro es el de la solicitud):

| Campo | Columna | Forma | Nota |
|---|---|---|---|
| `requestType` | `RequestType` | texto | Uno de los siete tipos de 06. |
| `origin` | `Origin` | texto | De dónde vino: el trabajador, su jefe, RH, una colectiva o la clasificación de un aviso. |
| `requesterUserId` | `RequesterUserId` | id o nulo | Su usuario, solo si él la presentó. |
| `requesterWithheld` | — | booleano | Verdadero cuando la presentó otra persona (su jefe o RH, en su nombre). Cubre también la llave de su cliente (abajo). |
| `clientRequestId` | `ClientRequestId` | id o nulo | La llave de idempotencia de su cliente, solo si él la presentó, como `clientPunchId` del marcaje (§20) (pregunta 104). |
| `status` | `Status` | texto | Uno de los diez estados de 06. |
| `effectiveFrom` | `EffectiveFrom` | fecha | El primer día que afecta. |
| `effectiveTo` | `EffectiveTo` | fecha | El último, incluido (BLK-F2-004, `SUPUESTO` 58). |
| `submittedAt` | `SubmittedAtUtc` | instante | Por el reloj confiable del servidor. |
| `resolvedAt` | `ResolvedAtUtc` | instante o nulo | Cuándo tuvo su resolución. |
| `expiresAt` | `ExpiresAtUtc` | instante o nulo | Cuándo vence si nadie la decide. |
| `currentLevel` | `CurrentLevel` | entero | El nivel de su ruta que está abierto. |
| `routeWithheld` | — | booleano | Verdadero cuando tenía ruta: todo lo que no es el arreglo vacío que guarda una solicitud sin ruta (BLK-F2-004, `SUPUESTO` 70). La ruta nunca se entrega (abajo). |
| `reasonCode` | `ReasonCode` | texto o nulo | El código de su motivo, del catálogo del subtipo; no es texto libre. |
| `noteId` | `NoteId` | id o nulo | Su texto, que es una nota de `req.RequestNote` y entrega o retiene su propio handler (§25; pregunta 107). |
| `createdAt` | `CreatedAtUtc` | instante | |
| `createdByUserId` | `CreatedByUserId` | id o nulo | Su usuario, solo si él la creó. |
| `createdByWithheld` | — | booleano | Verdadero cuando la creó otra persona. |
| `updatedAt` | `UpdatedAtUtc` | instante o nulo | El último cambio. |
| `updatedByUserId` | `UpdatedByUserId` | id o nulo | Su usuario, solo si él la cambió (al cancelarla, por ejemplo). |
| `updatedByWithheld` | — | booleano | Verdadero cuando la cambió otra persona (quien la aprobó o la rechazó, RH). |

Son todas las columnas salvo `Id`, `TenantId`, `EmployeeId`, `RouteSnapshotJson` y `RowVersion`, más las cuatro marcas (22 − 5 + 4 = 21). La prueba lo comprueba con la reflexión de la entidad.

**`req.RequestEvent`** (el id del registro es el del evento):

| Campo | Columna | Forma | Nota |
|---|---|---|---|
| `requestId` | `RequestId` | id | Su solicitud: su registro en `req.Request`. |
| `eventType` | `EventType` | texto | Qué pasó: el envío o una fila de la máquina común (`Approved`, `Expired`, …). |
| `fromStatus` | `FromStatus` | texto o nulo | Nulo solo en el envío. |
| `toStatus` | `ToStatus` | texto | |
| `level` | `Level` | entero o nulo | El nivel que decidió un aprobador; nulo en cualquier otro evento. |
| `delegatedFromWithheld` | — | booleano | Verdadero cuando decidió el delegado de un jefe ("por delegación de X", RN-202): el jefe se retiene (pregunta 106). |
| `payloadWithheld` | — | booleano | Verdadero cuando el acto lleva algo más que su estado (`PayloadJson`; 06: "p. ej. hora autorizada distinta"), que se retiene (pregunta 103). |
| `noteId` | `NoteId` | id o nulo | Su comentario, una nota de `req.RequestNote` (pregunta 107). |
| `recordedAt` | `RecordedAtUtc` | instante | Por el reloj confiable del servidor. |
| `actorKind` | `ActorKind` | texto | `User` o `System` (el sistema solo vence una solicitud, D14). |
| `titularActed` | — | booleano | Si actuó un usuario del titular, como en la bitácora (§24). Falso para el sistema y para otra persona. |
| `actorUserId` | `ActorUserId` | id o nulo | Su usuario, solo si él actuó. |
| `actorWithheld` | — | booleano | Verdadero cuando actuó otra persona: su jefe, el delegado, RH. |
| `onBehalfOfUserId` | `OnBehalfOfUserId` | id o nulo | Su usuario, solo si se actuó en su nombre (RH que presenta por él). |
| `onBehalfOfWithheld` | — | booleano | Verdadero cuando se actuó en nombre de otra persona (el delegado, en nombre de su jefe). |

Son todas las columnas salvo `Id`, `TenantId`, `DelegatedFromEmployeeId` y `PayloadJson`, más `titularActed` y las cuatro marcas (14 − 4 + 5 = 15).

No se entregan:

- el tenant ni el beneficiario, que nombra el paquete;
- quién presentó, creó o cambió una solicitud, y quién actuó en un evento o en nombre de quién, cuando no fue un usuario del titular: su jefe, RH, el delegado o el aprobador. Es la regla del actor de la bitácora (§24) y de la delegación (§27), cada uno con su marca (pregunta 105);
- la llave del cliente de quien la presentó por él (`ClientRequestId`): es parte de su acto, y la cubre `requesterWithheld` (pregunta 104);
- la ruta congelada (`RouteSnapshotJson`): nombra a quién decide cada nivel (RN-200), y su forma es de la parte 4i (`PA-F2-004-2`). Los pasos de su sujeto ya dicen cómo viajó, cada uno con su nivel y la categoría de quién lo decide (§25) (pregunta 102);
- el jefe por cuya delegación se decidió (`DelegatedFromEmployeeId`), que nunca es el titular: nadie decide su propia solicitud (RN-201);
- lo que lleva un acto (`PayloadJson`): su forma es de cada subtipo, puede llevar una hora sin su evidencia (RN-007, D50) o las fechas que propuso un aprobador, como los cambios de un paso (§25, pregunta 91);
- `RowVersion` de la solicitud, el control de concurrencia, que no es dato personal.

Lo demás sigue la forma de §21: los días como fecha ISO, los instantes en UTC al milisegundo, el nivel como entero, los ids como id, y cada marca `…Withheld` verdadera solo cuando había algo que retener. Nada de esto llega a un log.

### Cómo falla cerrado

- **Una ruta que no se lee como JSON.** `RequestsAccess` lee `RouteSnapshotJson` con el lector estricto de `System.Text.Json`: un solo valor, sin comentarios, sin comas finales y sin una propiedad repetida en un objeto. Sin leerla no puede decir si había ruta, así que no la entrega como algo parecido ni calla la marca. Lanza `InvalidOperationException` con un motivo sin ids ni el texto guardado. El `CHECK` de la columna (`ISJSON`) deja pasar una propiedad repetida, y una fila escrita a mano, o por un error futuro, puede traerla.
- **Lo que lleva un acto y no se lee como JSON.** Igual con `PayloadJson`, aunque se retiene entero: se lee para saber que es JSON, como pide §16, y uno que no se lee falla cerrado.
- **Qué sigue.** La tubería revierte la operación de la categoría, y la exportación la reintenta y al final falla con `ExportGenerationFailed`, como un handler que rompe el contrato (§16, §27). El log del motor lleva solo el tipo de la excepción. La prueba de integración 2 lo comprueba: no hay archivo, y el log no trae el id de las filas, de Ana ni el texto.
- **Una ruta de otra forma** (un objeto, por ejemplo, si 4i la guarda así) se lee y se retiene con la marca verdadera: no falla, porque no se entrega nada de ella.
- **Otro tenant abierto en el flujo:** la base de §25 lo rechaza antes de leer nada (`TenantScope.Begin` con el tenant de la operación).

### Retención, supresión y bloqueo

06 §5.1 hace mutable la solicitud ("Configuración y solicitudes"; su estado, su nivel y su resolución cambian, y cada cambio es también un evento) y append-only el evento (`DENY UPDATE, DELETE` y su trigger). 06 §8 da a las solicitudes R-LAB con disociación ("notas borradas"), y 08 §4.10 les da la cancelación por bloqueo "mientras sirvan de soporte laboral". Ninguna de las dos tablas tiene texto libre: el texto de una solicitud y el comentario de un evento son notas de `req.RequestNote`, con su propio handler (§25). Sus datos personales son ids. Por eso las dos siguen lo que §25 decidió para el paso, por la base de §27:

| Almacén | Rectificación | `SuppressAsync` (resolución) | `ExpireAsync` (plazo) | `BlockAsync` (resolución) |
|---|---|---|---|---|
| `req.Request` | `ByCorrectionEvent` | `NotApplicable(LegalObligation)`, sin leer ni preguntar al filtro | `Dissociate`: no toca nada (`Of([])`; sus ids quedan seudónimos al disociar al trabajador en `org.Employee`, §17); `Block`: falla cerrado (BLK-F2-001); `Delete`: falla cerrado (R-LAB nunca borra) | Solo se registra la resolución |
| `req.RequestEvent` | `ByCorrectionEvent` | `NotApplicable(LegalObligation)`, sin leer ni preguntar al filtro | Igual. Además ninguna operación puede cambiar la fila: es append-only | Solo se registra la resolución |

- **`IsHeld()` antes de borrar (D28).** Ningún camino de esta parte borra, así que ninguno pregunta al filtro. La prueba con un hold activo sobre las solicitudes de Ana, con el filtro real de `Requests`, recorre ahora los seis almacenes de `req`:
  - ninguna operación toca una fila de las seis tablas, ni en A ni en B. Se compara cada columna, con el `RowVersion` del paso, de la delegación y de la solicitud, y se exige que cada tabla tenga filas en cada tenant;
  - el filtro no se consulta ni una vez y no se escribe ninguna entrada de purga;
  - el acceso sigue entregando lo que el hold conserva (25 elementos).
- **La rectificación** es `ByCorrectionEvent`, fijada para toda la categoría en la base de §25. 08 §4.10 dice "Procede si no afecta un registro ya cerrado; si lo afecta, por corrección". Una solicitud no se edita: cada cambio es un evento append-only (03 §10), y otros días son otra solicitud.
- **Consecuencia:** ninguna. Una resolución que suprime `Requests` ya fallaba cerrado por `req.RequestNote` (§25), una que bloquea sigue registrando solo la resolución, y la disociación por plazo de la categoría ya fallaba cerrado por `compl.ArcoRequest` (§21) y `req.RequestNote`. Ningún job de retención corre todavía.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El titular de una solicitud es su beneficiario,** la haya presentado quien sea, y el de un evento es el beneficiario de su solicitud. Un sujeto dado solo por usuario no encuentra nada.
- `SUPUESTO:` **Quien aprueba una solicitud ajena no la recibe como suya, ni sus eventos,** como el paso (pregunta 93) y el escalamiento (pregunta 98). La prueba de integración lo comprueba con una solicitud de Bruno que rechazó el usuario de Ana.
- `SUPUESTO:` **Quién presentó, creó, cambió o actuó, solo si fue el titular,** como el actor de la bitácora (§24) y la delegación (§27). Se aparta del paso (§25), que nunca entrega quién lo creó o cambió, porque una solicitud es un acto del titular o de alguien en su nombre (pregunta 105, que se une a la 99).
- `SUPUESTO:` **`ClientRequestId` es del acto de quien presentó la solicitud:** se entrega cuando fue el titular, como `clientPunchId` (§20), y la cubre `requesterWithheld` cuando no (pregunta 104).
- `SUPUESTO:` **La ruta congelada se retiene entera,** con una marca que dice si había ruta. Su forma es de 4i y nombra aprobadores; los pasos ya entregan el nivel y la categoría de cada decisión. Una ruta que no se lee falla cerrado (pregunta 102).
- `SUPUESTO:` **Lo que lleva un acto se retiene,** con su marca, mientras ningún subtipo fije su forma (pregunta 103).
- `SUPUESTO:` **El jefe por cuya delegación se decidió se retiene siempre;** nunca es el titular (RN-201) (pregunta 106).
- `SUPUESTO:` **`noteId` se entrega como id;** el texto lo entrega o lo retiene el handler de las notas (§25). Hoy ese handler solo reconoce como "respuesta al titular" el comentario de un paso que él pidió, así que el comentario de un evento de su solicitud se retendría (pregunta 107). Nada escribe todavía esas notas.
- `SUPUESTO:` **Las dos tablas se conservan como el paso:** la supresión no procede, la disociación por plazo las deja seudónimas, el bloqueo por plazo espera BLK-F2-001 y nada se borra. Las dos derivan de `PseudonymousRequestsStoreHandler` (§27), con esas operaciones selladas.
- **Sin registros** en `tools/gates/implemented-rf.txt` ni `implemented-sec.txt`: PRV-018 y TST-098 esperan las rebanadas que faltan y 33l-1, y RN-182 a RN-186 esperan sus subtipos. No se citan ids de criterios de aceptación.

### `PREGUNTA ABIERTA` (continúan las de §27, que llegan a la 101)

102. **La ruta congelada.** ¿Entrega el acceso la forma de la ruta (cuántos niveles y la categoría de quién decide cada uno), o se queda retenida entera? (Así: retenida, con su marca, y la forma la dan los pasos. Recomendación: cuando 4i fije su forma (`PA-F2-004-2`), entregar por nivel su número y su categoría, nunca un id, como el paso; y que la lectura estricta de `RequestsAccess` siga la forma que 4i fije, con su prueba.)
103. **Lo que lleva un acto.** ¿Qué entrega el acceso de `PayloadJson`? (Así: nada, con su marca. Recomendación: que cada subtipo (BLK-F2-005 y siguientes) lo decida al fijar su forma, campo por campo: lo del titular con la evidencia de cada hora, como la contrapropuesta de §22; lo que nombra a otra persona, retenido.)
104. **La llave del cliente.** ¿Es `ClientRequestId` dato del titular? (Así: sí cuando él presentó la solicitud, como `clientPunchId`; de quien la presentó por él, no. Recomendación: mantenerlo.)
105. **Una sola regla para quién actuó.** Con esta parte, `RequesterUserId`, las columnas `[C]` y las de `[E]` (`ActorUserId`, `OnBehalfOfUserId`) de las solicitudes siguen la regla de §24: el usuario del titular se entrega y el de otra persona se retiene. El paso nunca entrega `CreatedByUserId` ni `UpdatedByUserId`. (Recomendación: decidir una sola regla para todas las tablas de `req` en 08 §4.10, junto con la pregunta 99.)
106. **"Por delegación de X".** ¿Ve el trabajador por cuya delegación se decidió su solicitud? (Así: no; solo la marca. Recomendación: decidirlo con la pregunta 92, una sola regla para la pantalla y el acceso.)
107. **Los comentarios de las solicitudes.** El texto de una solicitud y el comentario de un evento son notas de `req.RequestNote`, pero su handler (§25) decide si responden al titular buscando el paso que nombran. (Así: hoy se retendría el comentario de quien decide su solicitud. Recomendación: que la parte que escriba la primera nota de una solicitud (4e-2 o BLK-F2-005) amplíe `RequestNoteHandler` para reconocer como respuesta el comentario de un evento de una solicitud del titular, con su prueba, antes de escribirla (D56).)

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| PRV-018 y 08 §4.10 (acceso a las solicitudes: "Procede"), D56 (un almacén `Handled` entrega por el mismo contrato) | `RequestHandler`, `RequestEventHandler`, `RequestsAccess`, `PersonalDataInventory` | `ArcoAccessExportTests.PRV_018_the_access_delivers_the_requests_she_is_the_beneficiary_of_and_their_events_and_nothing_of_who_else_filed_or_acted_the_route_a_request_she_decided_or_tenant_B`; `PRV_018_a_user_alone_finds_no_request_nor_event_each_beneficiary_finds_hers_and_a_route_or_what_an_act_carries_that_does_not_read_fail_the_access_closed`; `RequestAccessTests` (16) |
| 03 §10 y RN-182 a RN-186 (la solicitud y sus transiciones, con actor y hora confiable), D14 (el vencimiento no es aprobación) | `RequestsAccess` (estados, nivel, actor) | Las dos pruebas de integración nuevas (el evento `Expired` del sistema); `RequestAccessTests` |
| RN-201 y RN-202 (nadie decide lo suyo; "por delegación de X") | `RequestsAccess` (`delegatedFromWithheld`, `onBehalfOfWithheld`) | `RequestAccessTests`; la prueba de integración 1 nueva |
| Protección de datos de terceros | `RequestsAccess` (quién presentó, creó, cambió o actuó; la ruta; el delegante; lo que lleva un acto), los filtros por beneficiario | La prueba de integración 1 nueva (nada del jefe, de RH, del delegado, de la ruta, de la llave del cliente de RH, ni de la solicitud de Bruno que Ana rechazó); `RequestAccessTests` |
| Integridad del dato entregado (fallar cerrado) | `RequestsAccess` (lectura estricta de `RouteSnapshotJson` y `PayloadJson`) | Las dos teorías de `RequestAccessTests` (6 rutas y 4 cargas); la prueba de integración 2 nueva (la exportación falla con `ExportGenerationFailed`) |
| 07 §1.3, SEC-003, RLS (nada de otro tenant) | Los filtros de EF, la RLS de `req`, la unión por tenant, `TenantScope.Begin` en la base | La prueba de integración 1 nueva (la solicitud y el evento con el id de Ana en B no salen); la prueba de tenant de `RequestsHandlersTests` (×6) |
| D28 (`IsHeld()` antes de suprimir) | Ningún handler borra | `ArcoAccessExportTests.D28_under_a_legal_hold_the_access_of_the_requests_still_delivers_and_no_operation_changes_a_row_of_req_nor_asks_a_hold`, ahora con las seis tablas |
| 06 §5.1 y §8 (R-LAB con disociación, el evento append-only), 08 §4.10, §4 `SUPUESTO` 11, D56 | `PseudonymousRequestsStoreHandler` | `RequestsHandlersTests`; la prueba de D28 |
| Invariante 9, PRV-002 (sin datos personales en logs) | Los handlers no registran nada; el motivo de la falla cerrada no lleva ids | Las dos pruebas de integración nuevas (los logs no traen ids de Ana, de sus filas ni el texto dañado) |
| D56 (el gate: un almacén `Handled` exige su handler) | `PersonalDataInventory`, `RequestsModule` | `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests` (Api.Tests), `RequestsHandlersTests` (el registro) |

### Pruebas

- `tests/Jornada.Modules.Requests.Tests/Retention/RequestAccessTests.cs` (16, nuevo):
  - los 21 campos exactos de una vacación que Ana presentó desde su cliente, en orden: todas las columnas salvo las cinco excluidas, más las cuatro marcas (lo comprueba la reflexión de la entidad), con su usuario, su llave, la ruta retenida y quién la cambió (su jefe) retenido;
  - la misma presentada por RH sin ruta: quién la presentó, la llave del cliente de RH y quién la creó, retenidos; la ruta vacía, con la marca falsa;
  - una sin quién la creó ni la cambió: las marcas falsas; y una ruta de otra forma (un objeto), retenida;
  - la teoría de las rutas que no se leen (6 casos: vacío, sin cerrar, coma final, comentario, propiedad repetida y dos valores): `InvalidOperationException`, sin ids en el mensaje;
  - los 15 campos exactos del envío de Ana con su usuario anterior, por la reflexión de la entidad;
  - una aprobación del delegado en nombre del jefe, con lo que lleva el acto y su comentario: el delegado, el jefe y lo que lleva, retenidos;
  - un envío de RH en nombre de Ana (su usuario se entrega, RH se retiene) y un vencimiento del sistema (nada que retener);
  - la teoría de lo que lleva un acto y no se lee (4 casos): `InvalidOperationException`, sin ids en el mensaje.
- `tests/Jornada.Modules.Requests.Tests/Retention/RequestsHandlersTests.cs` (de 16 a 22), sin SQL, con la sonda del tenant:
  - los seis pares, su rectificación y el registro de los seis handlers en `AddRequestsModule`;
  - el bloqueo que no toca nada, el sujeto sin trabajador que no lee nada y el tenant de la solicitud (×6 cada uno). La prueba del tenant falla si se quita `TenantScope.Begin`;
  - la supresión del paso, la delegación, el escalamiento, la solicitud y el evento, que no procede, y la de la nota, que espera 33g-1, sin preguntar al filtro;
  - la matriz de `ExpireAsync` de los seis, por personas y por fecha, sin leer nada.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Requests.cs` (de 5 a 7), con SQL Server en Testcontainers y el motor real. Las filas se insertan con SQL directo, dentro de los `CHECK` de la máquina, como las pruebas de esquema de 4e-1, sobre el mundo de §25:
  - **Las solicitudes de Ana y sus eventos:**
    - una vacación que Ana presentó desde su cliente, con una ruta de dos niveles que nombra a su jefe y a RH, aprobada en el primer nivel por un delegado en nombre de su jefe (con lo que lleva el acto y un comentario) y en el segundo por RH;
    - un permiso que su jefe presentó por ella y que venció el sistema;
    - una incapacidad que RH capturó por ella desde su cliente, sin ruta;
    - una vacación de Bruno cuya ruta nombra a Ana, rechazada por el usuario de Ana como su aprobadora;
    - en B, una solicitud con el id de Ana y su envío.

    El paquete trae 20 elementos (los 11 de §25, 3 solicitudes y 6 eventos). Cada campo y cada marca se comprueban. Nada del jefe, de su usuario, de RH, del delegado, de la llave del cliente de RH, de lo que lleva el acto, de la solicitud de Bruno ni de B sale. Ningún id de Ana ni de sus filas llega a un log.
  - **Por el usuario, por cada beneficiario y con filas dañadas:**
    - el usuario de Ana solo no encuentra nada;
    - Ana recibe sus solicitudes y sus eventos en orden, sin la de Bruno;
    - Bruno recibe la suya, con quién la cambió (el usuario de Ana) retenido, y sus eventos, con el rechazo de Ana retenido como acto ajeno;
    - Carla no tiene solicitudes.

    Después se inserta a mano un evento de la solicitud de Bruno cuya carga repite una propiedad, y una solicitud de Ana cuya ruta repite una propiedad; `ISJSON` deja pasar las dos. El acceso de Bruno a sus eventos y el de Ana a sus solicitudes fallan cerrado, y lo demás no cambia. La exportación de Ana falla con `ExportGenerationFailed`, sin archivo y sin nada de las filas en el log.
  - **La prueba de D28** recorre los seis almacenes, con filas en cada tabla en A y en B. El paquete trae 25.
- `ArcoAccessExportTests` tiene ahora 33 pruebas. La del paquete de Compliance ve los seis almacenes de `req` `Delivered` y vacíos. `PersonalDataInventoryTests` refleja las dos líneas nuevas: de `req` ya no queda nada pendiente.

**Mutaciones**, diez, cada una detectada y revertida. Se revirtió con `git checkout` de `src/` y se comprobó `git status` sin cambios en `src/`. Al final, la solución recompila con `-warnaserror` sin advertencias. Cada una corrió con las pruebas unitarias de Requests y las siete de integración de `ArcoAccessExportTests.Requests.cs` (la 8 también con `Api.Tests`):

1. `RequestsAccess` **entrega siempre quién presentó la solicitud** (`requesterUserId`): fallan la prueba de la solicitud que presentó RH de `RequestAccessTests` y la primera de integración nueva (el permiso que presentó su jefe sale con el usuario del jefe).
2. `RequestEventHandler` sin el filtro del beneficiario: **entrega los eventos de una solicitud ajena** (la de Bruno que Ana rechazó como aprobadora). Fallan tres de integración: las dos nuevas y la de D28 (el paquete trae más de 25 elementos). Ninguna unitaria, porque la consulta solo corre con SQL.
3. `RequestsAccess` entrega la ruta congelada en lugar de su marca: **sale el id de un aprobador de la ruta**. Fallan las tres pruebas de solicitudes de `RequestAccessTests` y las dos de integración nuevas (salen el id del jefe y el de RH).
4. `RequestsAccess` entrega siempre el usuario que actuó en un evento: fallan las dos pruebas de eventos ajenos de `RequestAccessTests` y las dos de integración nuevas (sale el delegado y, en el rechazo de la solicitud de Bruno, el usuario de Ana).
5. `RequestsStoreHandler` sin `TenantScope.Begin`: fallan las seis variantes de la prueba del tenant de `RequestsHandlersTests`, entre ellas las de la solicitud y el evento. Las de integración siguen en verde porque ahí el flujo ya trae el tenant de la operación; la sonda es la que lo exige.
6. `RequestsAccess` acepta lo que lleva un acto aunque no se lea como JSON: fallan los cuatro casos de su teoría y la segunda de integración nueva (el acceso de Bruno a sus eventos ya no falla).
7. `RequestsAccess` lee el JSON aceptando propiedades repetidas: fallan los dos casos de propiedad repetida de las teorías (la ruta y la carga) y la segunda de integración nueva.
8. `RequestsModule` sin registrar `RequestEventHandler`: fallan la prueba del registro, el gate de Api.Tests y cinco de las siete de integración (el paquete no se arma con un almacén `Handled` sin handler).
9. `RequestsAccess` calla la marca del jefe por cuya delegación se decidió (`delegatedFromWithheld` siempre falso): fallan la prueba del delegado de `RequestAccessTests` y la primera de integración nueva.
10. `RequestsAccess` entrega siempre la llave del cliente (`clientRequestId`): fallan la prueba de la solicitud que presentó RH y la primera de integración nueva (sale la llave del cliente de RH).

Las mutaciones 1, 2 y 3 son las que pide la parte: entregar al usuario de RH (o del jefe) que presentó la solicitud, un evento de una solicitud ajena y el id de un aprobador de la ruta.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet restore Jornada.slnx --locked-mode`: sin cambios en los `packages.lock.json`.
- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/Jornada.Modules.Requests.Tests -c Release --no-build`: 196 (antes 174: 16 de `RequestAccessTests` y 6 casos más de `RequestsHandlersTests`, que pasa de 16 a 22).
- `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build`: 503.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 241.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build`: 313, con el gate del inventario.
- `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build`: 42.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `ArcoAccessExportTests`: 33 pruebas, tres corridas en verde sobre el código final: una antes de las mutaciones y dos seguidas después, con la solución recompilada; las dos últimas junto con `RequestSchemaTests` (5), 38 de 38 cada una. Las siete de `ArcoAccessExportTests.Requests.cs` corrieron además con cada una de las diez mutaciones.
  - Las clases que componen Requests o usan sus tablas, y los hosts de la API y del Worker, que registran Requests: 17 clases y 253 pruebas en verde en una corrida (27 min). Son `ApprovalInboxTests` y `WorkdayEndToEndTests` (que llaman a `AddRequestsModule`, como `ArcoAccessExportTests`), `ApprovalApplicationTests`, `ApprovalDecisionTests`, `ApprovalDelegationEndpointsTests`, `ApprovalDelegationSchemaTests`, `ApprovalEscalationSchemaTests`, `ApprovalManagerChangeTests`, `ApprovalStepSchemaTests`, `RequestNoteSchemaTests`, `CorrectionCounterProposalTests`, `CorrectionRequestTests`, `StructureEndpointsTests`, `LegalHoldEndpointsTests`, `AuditLogEndpointTests` (el host de la API), y `TenantIsolationTests` y `AnchorDailyRootsJobTests` (el del Worker).
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 10 archivos C# tocados: sin cambios. Prettier no toca esta nota: `.prettierignore` deja fuera `docs/`.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Acceso ARCO de las solicitudes y sus eventos (33i-1e-4)"`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py`, `python3 tools/check_expand_contract.py --base origin/main --head HEAD` (revisa la migración de 4e-1, que trae la base: 0 hallazgos) y `python3 tools/check_banned_packages.py`: los cinco en OK.

La suite completa de integración no se corrió aquí: necesita más disco del que tiene este entorno. La corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10, fila "Solicitudes":** qué entrega el acceso de una solicitud y de sus eventos, campo por campo (arriba); la ruta (pregunta 102); lo que lleva un acto (pregunta 103); la llave del cliente (pregunta 104); una sola regla para quién actuó (pregunta 105, con la 99); y "por delegación de X" (pregunta 106).
- **06 ENT-RequestEvent:** que `PayloadJson` lo define cada subtipo con su forma, y qué de él es del titular (pregunta 103).

### Rollback

Revertir los cuatro commits (el de código, el de pruebas y los dos de las notas). Sin migraciones, no queda nada en el esquema.

- Las dos líneas del inventario vuelven a `HandlerPending 33i-1`. Un paquete que se genere después nombra esos almacenes como pendientes; uno ya entregado se queda como su historia.
- Ningún handler de esta parte borra ni cambia nada, y las dos tablas siguen sin escritor: no hay datos que restaurar.
- Si BLK-F2-005 ya escribió solicitudes con datos reales, revertir esta parte las deja sin acceso, contra D56 ("antes de usarse con datos reales"): primero hay que revertir esa escritura.

## 29. Supresión privilegiada: el cimiento de los procedimientos firmados (parte 33g-1a)

**Numeración.** §28 y las preguntas 102 a 106 son de 33i-1e-4 (PR #478). Esta sección es §29 y sus preguntas empiezan en la 107.

**Base.** `main` en `738e9046` (con #517). Fuentes vinculantes: las resoluciones del dueño del 29-nov (ratificada el 12-dic), del 17, del 19 y del 22-dic-2026 en el PR #48 (`registro-de-aprobaciones.md` §3), ADR-IMP-015, 06 §8 y §9.1, y TST-119 de 11. Ninguna deja abierto algo que esta parte necesite: el dueño del esquema está resuelto (§5, pregunta 10) y el retiro de la concesión directa tiene su orden (ADR-IMP-015, punto 3).

### El plan de 33g-1 en rebanadas

33g-1 no cabe en un PR. Se parte en seis rebanadas de unas 1 000 a 1 300 líneas escritas a mano cada una. El orden sigue el punto 3 de ADR-IMP-015: primero el mecanismo, luego los consumidores y al final el retiro de la concesión directa. Ninguna rebanada habilita purgas reales, y el *host* de retención sigue deshabilitado hasta 33g-1f.

| Rebanada | Qué | TST-119 |
|---|---|---|
| **33g-1a** (PR #515) | El dueño `jornada_retention_owner` y la propiedad de `retention`. El paso de firma del DbMigrator: crea los procedimientos, genera los certificados en el despliegue, firma, desecha la clave privada y concede `EXECUTE` al rol. El paso de verificación de firmas, permisos e inventario. La copia del inventario (`db/retention/inventory.json`) y la tabla de ADR-IMP-015. El primer procedimiento, `retention.usp_FindEmployeeAccount` (la cuenta del trabajador en `identity.TenantMembership`, `PA-021-19`), todavía sin consumidor. La ayuda `CreateSignedPurgeProceduresAsync` actualizada. | (a) fuera de las Suppressible, (b), (c), (d), (g), (h) e (i) |
| **33g-1b** (§30) | Las lecturas de la tubería: `RetentionRun`, `ArcoRequest` con `ArcoResolution`, `ArcoCommandRun` (idempotencia), `LegalHold` con `LegalHoldCategory`, y las adscripciones de `org` que necesita `IsHeld()`. La composición del *host* de retención: implementaciones de `IEmployeeAccounts`, `ILegalHoldQueries` y de las adscripciones sobre los procedimientos, que solo se registran ahí. `PersonalDataPipeline` lee por ellas con el rol real. | (i) con el consumidor, (k) para las adscripciones |
| **33g-1c** | Las escrituras de la operación, en su transacción: `INSERT` en `ArcoCommandRun` y en `PurgeLogEntry` y `UPDATE` de `SummaryJson`. Validan la resolución autorizada, la medida, la operación y el tenant. | (e), (j) |
| **33g-1d** (§32, PR #520) | La bitácora: `AuditEntry`, `AuditEntryNetwork` y la cabeza `integ.AuditChainHead`. El hash de `jornada-audit/v1` sigue en C#. La lectura de la cabeza con `UPDLOCK, ROWLOCK, HOLDLOCK`, la entrada y el avance van en una transacción. Migran `AuditTrail` y `AuditChain` bajo el rol. | (k): carreras, reversión y acceso cruzado |
| **33g-1e** (§33, PR #522) | Los handlers de TimeTracking para `Location` y `Network`, con procedimientos firmados de supresión. Omiten disputas, revisiones abiertas y lo retenido (`IsHeld()` antes de suprimir, D28). Por la corrección de la revisión 1 (resolución del dueño del 24-dic-2026) fallan cerrados: la corrida da 52002 en las dos llamadas y el borrado de una solicitud da 52002; queda el acceso y el simulacro de una solicitud. | (b), (e) de autorización; la supresión, no |
| **33g-1e2** (§34, seguimiento de la revisión 1 de #522) | La cobertura de los legal holds evaluada dentro de los procedimientos de borrado de ubicación y red, bajo el mismo candado y en la misma transacción, con semántica equivalente a `LegalHolds.Covers` (adscripciones, categoría, periodo, titular desconocido, `dataDays: null`) y pruebas de paridad con el dominio, escrita sobre los candidatos para que la corrida la use igual. Habilita el borrado de una solicitud ARCO. La supresión por plazo y los envíos rechazados sin trabajador (pregunta 110, que solo se borran por plazo) esperan la política verificable de BLK-F2-001. | (b), (e) de la supresión por solicitud ARCO de ubicación y red, y las pruebas (1)–(5) de la resolución salvo los casos del corte (BLK-F2-001) |
| **33g-1f-1** | `compl.AuditEntryNetwork`: su frontera firmada con certificado propio, que hoy rechaza toda llamada, y su *handler* con la cancelación ARCO no aplicable por la retención de seguridad (08 §4.10; resolución del 25-dic-2026, preguntas 115 a 117), con lo que la supresión ARCO de `Network` termina por la tubería con la red de los marcajes (§35). La concesión directa se queda. | (e) del rechazo en la frontera; la cancelación de la red de la bitácora, no |
| **33g-1f-2** | Las demás Suppressible: `time.PunchNote`, `att.AttendanceNote`, `req.RequestNote`, `notif.Notification` con sus entregas, `org.KioskPairingCode`, `time.EmployeePunchState` y las dos de `notif` de faltantes. Migran a procedimientos firmados y después se retira la concesión directa de `PermissionScriptBuilder`; la verificación deja de esperarla en el mismo PR. Puede partirse otra vez por tamaño. | (a) sobre cualquier tabla, (f), (h) sin la diferencia transitoria |
| **33g-1f-2a** (§36) | El retiro de la concesión directa en las nueve tablas sin consumidor del DML directo: `time.PunchLocation` y `time.PunchNetwork` (ya por sus procedimientos) y `att.AttendanceNote`, `notif.MissingPunchEscalationNotice`, `notif.MissingPunchReconciliation`, `org.KioskPairingCode`, `req.RequestNote`, `time.EmployeePunchState` y `time.PunchNote` (caminos en fallo cerrado o no aplicables). Ningún procedimiento nuevo: los candidatos esperan las preguntas 116, 120 y 121 o BLK-F2-001. | (a) y (h) sobre las nueve tablas, (g) de una concesión devuelta |
| **33g-1f-2b** (§37) | El retiro final: `compl.AuditEntryNetwork` (pregunta 118), y `notif.Notification` y `notif.NotificationDelivery` con su frontera firmada `retention.usp_SuppressNotifications`, que autoriza y después rechaza las dos ramas (pregunta 120); la cancelación de `req.RequestNote` responde el bloqueo (pregunta 121). La lista queda vacía. | (a) sobre las doce tablas y (h) sin la diferencia, en parte; (e) de la frontera de las notificaciones; (f) y la supresión de las notificaciones, no |

Después siguen 33g-2 (TST-073) y las partes de §0.

### Todos los caminos a `retention` (revisión del PR)

La verificación no se limita a las concesiones sobre el esquema: revisa cada camino del catálogo por el que alguien podría ejecutar los procedimientos, cambiarlos o volver a firmarlos, o tomar su dueño, sus certificados o el rol. La misma lista está en los comentarios de `RetentionSignatureReader`.

**El cierre de principales** (revisión del PR, hilo 5029210727): los principales cuyos derechos incluyen ejecutar o cambiar `retention` son el rol, cada miembro efectivo del rol (los de `sys.database_role_members` en el momento de verificar, no solo los que declara la IaC), el dueño y los usuarios de los certificados. Cada forma de actuar como un principal o de obtener sus derechos (una concesión de clase 4 sobre él, ser su dueño, un módulo que corre como él, una clave o un certificado asociado a él, una pertenencia) se comprueba para cada principal del cierre, y también lo que poseen, porque un módulo `EXECUTE AS OWNER` podría correr como ellos. Antes, el conjunto dejaba fuera a los miembros: `IMPERSONATE`, `CONTROL` o `ALTER` sobre un miembro, o un módulo `EXECUTE AS` el miembro, no se detectaban.

**El contexto privilegiado** (revisión del PR, hilo 5029985238): `dbo`, los roles fijos de la lista (`db_owner`, `db_ddladmin`, `db_securityadmin` y `db_accessadmin`) y todos sus miembros, con los roles anidados y quien despliega, alcanzan `retention` por lo que son. Nadie puede actuar como ellos: ningún módulo corre como uno de ellos (por nombre, como `SELF` o como un `OWNER` que lo sea), ninguna clave o certificado está asociado a uno de ellos y nadie tiene una concesión de clase 4 sobre uno de ellos. Antes, un módulo de `dbo` con `EXECUTE AS OWNER` que llama al procedimiento, con `EXECUTE` a `jornada_app_role`, pasaba la verificación. Regla elegida: la pertenencia efectiva (recursiva) a los roles fijos en el momento de verificar, y no «todo `EXECUTE AS` fuera de `retention`», porque un módulo que corre como un usuario sin alcance no llega a `retention` y la verificación ya revisa lo que alcanza cualquier otro principal; los demás caminos a un contexto privilegiado (un rol anidado, un usuario de certificado o de clave en `db_owner`, un permiso de base) ya son hallazgos de la regla de pertenencia o de permisos de base. Ningún módulo del producto usa `EXECUTE AS` (revisado en `db/**` y `src/**`). Las demás clases de `sys.database_permissions` (tipos, ensamblados, colecciones de esquemas XML, Service Broker, texto completo, claves simétricas y asimétricas) no alcanzan ninguno de esos objetos. Fuera de alcance, porque no están en la base: los inicios de sesión, los permisos de servidor (en Azure SQL Database el administrador del servidor es `dbo`) y la IaC que agrega las identidades a los roles.

| Camino | Por qué llega a `retention` | Qué exige la verificación |
|---|---|---|
| Clase 0 (base) | Un permiso de la lista (`EXECUTE`, `CONTROL`, `ALTER`, `TAKE OWNERSHIP`, `ALTER ANY SCHEMA`, `ALTER ANY USER`, `ALTER ANY ROLE`, `ALTER ANY APPLICATION ROLE`, `IMPERSONATE ANY USER`, `ALTER ANY CERTIFICATE`) cubre todo objeto, esquema, principal o certificado; los que crean módulos que pueden correr como otro principal (`CREATE PROCEDURE`, `CREATE FUNCTION`, `CREATE ASSEMBLY`, `CREATE QUEUE`, `ALTER ANY DATABASE DDL TRIGGER`) dejan crear uno con `EXECUTE AS OWNER` en un esquema de `dbo`. | Ninguno, salvo a `dbo`. |
| Roles fijos | `db_owner`, `db_ddladmin`, `db_securityadmin` y `db_accessadmin` tienen permisos de la lista. | Nadie, salvo `dbo` y quien despliega. |
| Clase 1 (objeto) y 3 (esquema) | Una concesión sobre un procedimiento o sobre `retention` lo ejecuta o lo cambia. Fuera de `retention`, `ALTER`, `CONTROL` o `TAKE OWNERSHIP` sobre un esquema o un objeto cuyo dueño efectivo alcanza `retention` dejan crear o alterar un módulo que corre como ese dueño (y mover objetos a ese esquema). | Solo el `EXECUTE` del rol, procedimiento por procedimiento, nunca con `WITH GRANT OPTION`; y ninguna de esas tres concesiones, salvo a `dbo` y a quien despliega. |
| Clase 4 (principal) | `ALTER`, `CONTROL` o `TAKE OWNERSHIP` sobre el rol permiten agregarse a él; `IMPERSONATE`, `CONTROL` o `ALTER` sobre un miembro del rol, el dueño, el usuario de un certificado, `dbo` o un miembro de un rol fijo permiten actuar como ellos o cambiarlos. | Ninguna concesión sobre ningún principal del cierre ni del contexto privilegiado. (SQL Server no deja conceder `IMPERSONATE` sobre el usuario de un certificado; `CONTROL` sí.) |
| Clase 25 (certificado) | `CONTROL` o `ALTER` sobre un certificado `retention_sign_*` lo cambian o lo borran. | Ninguna concesión sobre ellos. |
| Miembros del rol | Un miembro ejecuta los procedimientos. | Solo usuarios (SQL, Windows o Entra; la identidad del *host* de retención, que agrega la IaC) que no pertenecen a ningún otro rol. Ni roles (anidados), ni roles de aplicación, grupos o usuarios de certificado, ni la identidad de otro *host*. Hoy el producto no agrega ninguno. |
| Dueños | Quien es dueño de algo lo controla. | El esquema es de `jornada_retention_owner` y ningún procedimiento tiene dueño propio; el rol y cada certificado del prefijo son de `dbo`. |
| Lo que poseen los principales del cierre | Un esquema o un módulo del dueño en otro lado encadena propiedad con los procedimientos sin permiso sobre ellos, y un módulo `EXECUTE AS OWNER` en un esquema o con dueño de un miembro corre como el miembro. | Ninguno posee esquemas, objetos, principales, certificados ni claves, salvo `retention`, que es del dueño. |
| Claves y certificados asociados a un principal | Un módulo firmado con una clave o un certificado asociado a un principal recibe sus permisos. | Ninguno asociado a un principal del cierre o del contexto privilegiado, salvo cada certificado del prefijo a su propio usuario. |
| Firmas de un certificado del prefijo fuera de `retention` | Un módulo firmado recibe los permisos del usuario del certificado. | Ninguna fuera de `retention`, y ninguna contrafirma. |
| `EXECUTE AS` | Un módulo (T-SQL, CLR o la activación de una cola) que corre como un principal del cierre o del contexto privilegiado, por nombre, como `SELF` o como `OWNER`, alcanza lo que él alcanza. | Ninguno, en ningún esquema (y en `retention` ninguno en absoluto). |
| El rol y los usuarios de certificado como receptores | Lo que tienen es lo que alcanzan. | Iguales al inventario en todas las clases, y sin roles. |

**Ni crear después un módulo que corra como el contexto privilegiado** (revisión del PR, hilo 5030814516): la regla de `EXECUTE AS` solo ve los módulos que ya existen. Por eso también es hallazgo, para cualquiera salvo `dbo` y quien despliega, `ALTER`, `CONTROL` o `TAKE OWNERSHIP` (`GRANT` o `WITH GRANT OPTION`) sobre un esquema o un objeto fuera de `retention` cuyo dueño efectivo (el del objeto o, si no tiene, el de su esquema) está en el cierre o en el contexto privilegiado, y cualquier permiso de base que cree un módulo capaz de `EXECUTE AS`. La lista de creación es la de los módulos que pueden correr como otro principal: procedimientos, funciones, ensamblados CLR, colas con activación y disparadores DDL de base; los disparadores DML necesitan `ALTER` sobre la tabla, que ya cubre la regla de clase 1. Vistas, sinónimos, tipos, valores predeterminados y reglas no corren como otro principal, así que no están. `ALTER ANY SCHEMA` ya estaba en la lista. Los roles del producto no tienen ninguno de estos permisos (revisado en `db/security/**` y `PermissionScriptBuilder`).

**La firma respeta los mismos caminos** (hilo 5029513832): antes de quitar un certificado, el paso de firma mira las concesiones sobre el certificado y sobre su usuario, su dueño y su clave privada, además de sus firmas y los permisos y roles de su usuario. Si hay algo, no lo quita y el despliegue falla con la evidencia en su lugar.

**Un `DENY` no es un alcance** (resolución del dueño del 23-dic-2026 en #515): todas las comprobaciones sobre principales que no son el rol ni los usuarios de certificado cuentan solo `GRANT` y `GRANT_WITH_GRANT_OPTION`. El rol y los usuarios de certificado se comparan con el inventario incluido el estado, así que un `DENY` a ellos es una diferencia (rompería un procedimiento), no un alcance.

El paso de firma crea cada certificado con `AUTHORIZATION dbo`. Sin eso, en producción el dueño sería `jornada_migrator`, que es `db_owner` pero no `dbo`, y la verificación lo marcaría. Las pruebas corren como `dbo`, así que ese caso no se puede mutar aquí. Sobre una base migrada por el proceso real del DbMigrator, la verificación queda limpia.

### Qué construye 33g-1a

| Qué | Dónde | Cómo |
|---|---|---|
| Dueño del esquema | `db/security/080_retention.sql` (nuevo) | Crea `jornada_retention_owner` `WITHOUT LOGIN` y le quita `CONNECT`: así ni el dueño de la base puede actuar como él (`EXECUTE AS USER` falla con 916), y sus procedimientos siguen corriendo. Crea `retention` a su nombre, o se lo transfiere. Corre en la transacción de los scripts de seguridad. |
| Primer procedimiento | `db/retention/usp_FindEmployeeAccount.sql` (nuevo) | `@TenantId` y `@EmployeeId` son obligatorios (52001). Coteja `SESSION_CONTEXT(N'TenantId')` con `@TenantId` y, si falta o es otro, falla antes de leer (52000). Filtra por los dos en SQL y devuelve `TenantId`, `EmployeeId` y `UserId`. Sin `EXECUTE AS`. |
| Inventario | `db/retention/inventory.json` (nuevo), `RetentionInventory.cs` (nuevo) | Certificados con finalidad, ámbito de confianza, rotación y permisos (por columna cuando aplica), y procedimientos con su certificado. Los permisos son del certificado, así que los procedimientos que lo comparten comparten todo por construcción (punto 4 de ADR-IMP-015). Antes de cualquier SQL se validan los nombres contra un patrón cerrado, las operaciones (solo DML; por columna solo `SELECT` o `UPDATE`), que cada procedimiento tenga su texto y un certificado listado, y que cada certificado firme algo. |
| Paso de firma | `RetentionProceduresReader.cs` (nuevo) | Es una transacción. Por cada certificado: quita sus firmas, su usuario y el certificado anterior; crea o altera los procedimientos; genera un certificado nuevo, de `dbo`, con una contraseña de `CRYPT_GEN_RANDOM` que vive solo en una variable del lote; crea su usuario sin `CONNECT`; concede exactamente los permisos del inventario; firma; quita la clave privada; concede `EXECUTE` al rol procedimiento por procedimiento. Antes de quitar un certificado mira qué se llevaría consigo (sus firmas y su usuario con sus permisos) y solo lo quita si no hay nada ajeno: uno del inventario, si firma solo procedimientos del inventario (los suyos, o uno que el inventario pasó a otro de sus certificados, que se vuelve a crear y firmar en el mismo paso) y su usuario no tiene roles ni más que los permisos de su fila o los que una fila podría conceder (DML sobre tablas, por columna solo `SELECT` o `UPDATE`, nunca `UPDATE` ni `DELETE` sobre una AppendOnly) sobre una tabla que alguna fila del inventario todavía nombra. Así una fila puede achicarse (una columna o una operación menos), pasar de columnas a la tabla entera o partirse en dos certificados sin bloquear la rotación, que vuelve a crear el usuario con exactamente la fila nueva; un permiso sobre una tabla que ninguna fila nombra es una manipulación y lo deja en su lugar (revisión del PR, hilo 5031149070). Por eso quitar una tabla entera del inventario (que ninguna fila la nombre ya) exige, antes de desplegar, quitar a mano el certificado que la tenía, en este orden: `DROP SIGNATURE`, `DROP USER` y `DROP CERTIFICATE`. Su permiso residual no se distingue de una manipulación, así que el paso no lo quita y la verificación detiene el despliegue (seguimiento de #515, parte 33g-1b). Un certificado del inventario que no se rota deja sus procedimientos sin volver a crear, así que podrían quedar con un texto anterior bajo una firma todavía válida: el paso lo informa (`NotRotated`, solo el nombre) y eso solo ya hace fallar el despliegue; uno con el prefijo `retention_sign_` que el inventario ya no lista, si firma solo en `retention` y su usuario no tiene roles, permisos de base ni `WITH GRANT OPTION`, y solo tiene lo que una fila del inventario podría conceder (DML sobre tablas, por columna solo `SELECT` o `UPDATE`), nunca `UPDATE` ni `DELETE` sobre una AppendOnly. Cada retiro queda en `MigrationReport` con el nombre del certificado; el log solo los cuenta (la regla R8 de SEC-047 no deja registrar texto sin clasificar). Tampoco quita un certificado, del inventario o retirado, si alguien tiene una concesión sobre él o sobre su usuario (`GRANT` o `WITH GRANT OPTION`), si su dueño no es `dbo` o si conserva la clave privada (revisión del PR, hilo 5029513832). Un certificado manipulado no se toca, y tampoco nada ajeno al inventario: eso lo encuentra la verificación. |
| Verificación | `RetentionSignatureReader.cs` y `RetentionSignatureException.cs` (nuevos) | Corre al final, después de la firma. Revisa el dueño: es un usuario sin inicio de sesión, no `dbo`, sin roles, sin permisos propios, y nadie tiene permisos sobre él. Revisa que `retention` solo tenga procedimientos del inventario, del dueño del esquema y sin `EXECUTE AS`. Revisa que cada uno tenga una sola firma, la de su certificado, vigente (`IS_OBJECTSIGNED`), y que no quede clave privada. Compara los permisos del usuario de cada certificado y los del rol con lo esperado (`EXECUTE` por procedimiento más la diferencia transitoria congelada en `TransitionalRetentionTables` ∩ Suppressible, pregunta 107), y revisa que ninguno de los dos pertenezca a un rol. Compara el texto de cada procedimiento desplegado (`OBJECT_DEFINITION`) con el que despliega el paso, con una normalización documentada y mínima: fin de línea, espacios al final de cada línea, líneas vacías al final y la cabecera, que SQL Server guarda como `CREATE   PROCEDURE <nombre>` (borra `OR ALTER`). Una firma válida sobre otro texto es un hallazgo. Busca concesiones sobre `retention` a otros principales o con `WITH GRANT OPTION` y certificados residuales. También busca lo que llega a `retention` desde el nivel de base sin nombrarlo (revisión del PR): un permiso de base concedido a cualquiera salvo `dbo` de una lista explícita de quince (`EXECUTE`, `CONTROL`, `ALTER`, `TAKE OWNERSHIP`, `ALTER ANY SCHEMA`, `ALTER ANY USER`, `ALTER ANY ROLE`, `ALTER ANY APPLICATION ROLE`, `IMPERSONATE ANY USER`, `ALTER ANY CERTIFICATE`, `CREATE PROCEDURE`, `CREATE FUNCTION`, `CREATE ASSEMBLY`, `CREATE QUEUE` y `ALTER ANY DATABASE DDL TRIGGER`), y la pertenencia a `db_owner`, `db_ddladmin`, `db_securityadmin` o `db_accessadmin` de cualquiera salvo `dbo` y quien despliega. El producto no concede ninguno: sus únicos permisos de base son los predeterminados de SQL Server (`CONNECT` de cada usuario y los dos `VIEW ANY COLUMN … KEY DEFINITION` de `public`), y sus únicas pertenencias son `jornada_worker_role` en `jornada_app_role` y `dbo` en `db_owner` (comprobado sobre una base migrada por el DbMigrator real). Cualquier hallazgo lanza la excepción y el proceso termina con código distinto de cero. |
| Orden del DbMigrator | `DatabaseMigrator.cs`, `MigrationRunner.cs` | Después de las semillas: firma y luego verificación (06 §9.1); la verificación suma un hallazgo por cada certificado del inventario que la firma no rotó. `MigrationReport` cuenta los procedimientos firmados, nombra los certificados retirados y trae la evidencia de cada certificado (pregunta 108); el log cuenta los dos y emite la evidencia, un evento por certificado. |
| Recursos | `Jornada.DbMigrator.csproj` | Incrusta `db/retention/*.sql` e `inventory.json`. |
| Concesión transitoria y documentación | `PermissionScriptBuilder.cs` (`TransitionalRetentionTables` y `HasTransitionalGrant`), ADR-IMP-015 (fila del inventario, consecuencias, estado) | La concesión directa del rol queda congelada en `TransitionalRetentionTables` ∩ Suppressible (pregunta 107, desde `e7bf2a3b`): una tabla Suppressible nueva no hereda DML directo y una reclasificada lo pierde. |
| Ayuda de prueba | `AppendOnlyTests.CreateSignedPurgeProceduresAsync` | Ya no crea el esquema a nombre del rol: comprueba que es de `jornada_retention_owner` y concede `EXECUTE` procedimiento por procedimiento. Antes, al ser dueño, el rol los ejecutaba todos. |

Sin migraciones de EF, endpoints, cambios al OpenAPI, tablas nuevas, paquetes ni referencias. `table-classes.json` y los `packages.lock.json` no cambian. Lo único nuevo en la base es el usuario, el esquema, el procedimiento, un certificado y su usuario, todo idempotente y expandido.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La concesión directa sobre las Suppressible se queda en esta parte, congelada** (punto siguiente). La retiran las resoluciones del 19 y del 22-dic-2026, pero «antes se migran consumidores y permisos» (ADR-IMP-015, punto 3). Hoy la usan los handlers que suprimen con DML directo, por ejemplo el de `notif.Notification`. Retirarla aquí los rompería sin reemplazo, así que va en 33g-1f. Mientras dure, la verificación la espera exactamente (06 §8 y §9.1): no se puede ampliar a otra tabla sin que el despliegue falle (mutación 12).
- **Concesión transitoria congelada (resuelto, pregunta 107, resolución del dueño del 23-dic-2026 en #515).** `PermissionScriptBuilder.TransitionalRetentionTables` es la lista explícita y revisada de las doce tablas de ese día; el rol recibe `SELECT`, `UPDATE` y `DELETE` directos solo en su intersección con las que siguen siendo Suppressible (`HasTransitionalGrant`). Una tabla Suppressible nueva no hereda DML directo. Una tabla que deja de ser Suppressible lo pierde, porque cada tabla clasificada primero le quita al rol todo permiso. La verificación espera exactamente esa intersección: un permiso residual en otra tabla es un hallazgo y el siguiente despliegue lo revoca. La lista solo se achica. Las purgas reales siguen sin habilitarse: nada en `src/` ni en `db/` fija `Jornada.PurgeMode`, solo el trigger lo lee.
- `SUPUESTO:` **Certificados generados en el despliegue y rotados en cada uno (`PerDeployment`).** 06 §8 dice: «la clave privada vive en Key Vault o se desecha tras firmar». Se elige desecharla. Así ninguna clave ni contraseña existe fuera del lote que firma: ni en el proceso, ni en logs, ni en el *pipeline*, ni en el repositorio, ni en Key Vault. Como sin clave no se puede volver a firmar, cada despliegue hace un certificado nuevo. Eso cumple «el despliegue vuelve a firmar cada procedimiento que cambió» sin decidir qué cambió, y no deja permisos de un certificado anterior. SQL Server oculta la contraseña de `CREATE CERTIFICATE` y de `ADD SIGNATURE` en las trazas. Aunque se filtrara, ya no protege nada (`pvt_key_encryption_type = 'NA'`). **Resuelto (pregunta 108, 23-dic-2026):** la rotación sigue por despliegue, y cada despliegue deja evidencia de cada certificado en `MigrationReport.Retention` y en la salida del migrador (evento 3): nombre, huella pública (`thumbprint`), número de serie (`cert_serial_number`), los procedimientos que firmó, el SHA-256 del inventario (`RetentionInventory.Sha256`) y la versión del migrador. Sin datos personales ni material privado. La verificación corre antes de declarar listo el despliegue.
- `SUPUESTO:` **La copia del inventario** (el `SUPUESTO` de ADR-IMP-015) es `db/retention/inventory.json`, más un `db/retention/<procedimiento>.sql` por procedimiento, incrustados en el DbMigrator. La tabla del ADR sigue siendo la que se revisa, y `RetentionInventoryTests` exige que las dos digan lo mismo, fila por fila.
- `SUPUESTO:` **Un procedimiento se despliega solo si existen los objetos y columnas de su certificado,** como una tabla de `table-classes.json` listada antes que su bloque. En un despliegue el DbMigrator registra todos los módulos, así que existen. La verificación solo espera los desplegados. Las bases de prueba sin `identity` no lo tienen.
- `SUPUESTO:` **La firma no repara lo ajeno al inventario:** procedimientos de más, concesiones a otros principales, delegaciones, certificados residuales manipulados o permisos de más. Así un despliegue sobre una base manipulada falla, con la evidencia en su lugar, en lugar de esconderlo (TST-119 (g)). Quitar un certificado borra sus firmas en cualquier módulo y su usuario con todo lo que tenía, así que el paso solo quita uno cuando eso no borra nada que el inventario no pudiera haber dado (fila de «Paso de firma»). Un certificado con el prefijo que firma algo fuera de `retention`, o cuyo usuario tiene un rol, un permiso de base, `WITH GRANT OPTION`, un permiso que ninguna fila podría conceder o `UPDATE`/`DELETE` sobre una AppendOnly, se queda y la verificación lo nombra. Lo mismo un certificado del inventario con una firma de más, o con un permiso que ninguna fila podría conceder o sobre una tabla que ninguna fila nombra (una fila que se achica o se parte no lo bloquea; hilo 5031149070). Quitar del inventario una tabla entera sí lo bloquea: el permiso que queda no se distingue de una manipulación, así que se quita a mano antes de desplegar (`DROP SIGNATURE`, `DROP USER` y `DROP CERTIFICATE`, en ese orden). Y lo mismo cualquiera de los dos si alguien tiene una concesión sobre el certificado (clase 25) o sobre su usuario (clase 4), solo `GRANT` o `WITH GRANT OPTION`, si su dueño no es `dbo` o si conserva la clave privada: quitarlo borraría esa manipulación y el despliegue terminaría en 0 (revisión del PR, hilo 5029513832). Nada más que el paso quite puede llevar una manipulación: nunca quita procedimientos (`CREATE OR ALTER` conserva sus concesiones y su dueño, así que una concesión sobre un procedimiento sobrevive y la verificación la encuentra), ni claves asimétricas, ni firmas que no sean del certificado que rota (una firma de más en otro módulo ya impide rotarlo). El usuario se busca por el `sid` del certificado, nunca por el nombre, así que un principal que solo comparte el nombre no se toca. Hay una excepción inevitable: una firma ajena sobre un procedimiento del inventario desaparece al recrearlo, porque `ALTER` borra las firmas. La verificación la encuentra si corre sola.
- `SUPUESTO:` **Los permisos de base que cuentan son una lista explícita** (fila de «Verificación»), no todos: `CONNECT`, `SHOWPLAN` o `VIEW DEFINITION` no ejecutan, cambian ni toman nada de `retention`, y los da SQL Server o la IaC. Un `DENY` no cuenta. `IMPERSONATE ANY USER` solo existe en Azure SQL Database (el destino del producto); SQL Server 2022, el de las pruebas, no lo reconoce, así que su prueba usa `CONTROL`. Las pertenencias se miran solo directas y solo en los cuatro roles fijos que implican lo mismo (`db_owner`, `db_ddladmin`, `db_securityadmin` y `db_accessadmin`); un rol propio con un permiso de la lista ya sale como concesión. **Quien despliega queda fuera** de la regla de pertenencia: `jornada_migrator` es `db_owner` durante la ventana de despliegue (`020_roles.sql`, BLK-F0-008) y es quien corre la verificación. Queda fuera solo de esa regla: como miembro de `db_owner` está en el contexto privilegiado, así que ningún módulo puede correr como él y nadie puede tener `IMPERSONATE`, `CONTROL` ni `ALTER` sobre él (hilo 5029985238).
- `SUPUESTO:` **El dueño no conserva `CONNECT`.** Esto es más estricto que «ningún principal recibe `IMPERSONATE`» (06 §8): cierra también la suplantación por quien tiene `CONTROL` de la base. No cambia nada para los procedimientos.
- `SUPUESTO:` **El primer procedimiento es la cuenta del trabajador.** Es de lectura, así que no consulta el legal hold ni deja `PurgeLogEntry` (06 §8, condición 1). Además, es el caso donde la firma sola no aísla filas (tabla sin RLS), que es lo que TST-119 (i) prueba. Su consumidor (`IEmployeeAccounts` en el *host* de retención) llega en 33g-1b; hasta entonces nadie lo llama. **`IsHeld()` no aplica en esta parte:** ningún procedimiento suprime.
- `SUPUESTO:` **«De solo lectura» no se comprueba en SQL:** SQL Server no expone si una clave de `SESSION_CONTEXT` es de solo lectura. Lo garantiza el *host* (05 §4.3), y ya lo prueban las pruebas de RLS.
- `SUPUESTO:` **Los errores de los procedimientos de `retention`** empiezan en 52000. Son textos fijos en español, sin datos. **Resuelto (pregunta 109, 23-dic-2026):** códigos estables, probados por código (52000 y 52001). El catálogo de números propios del repositorio (`THROW` en `db/` y `src/`) no choca con ellos: 50000 (canje de identidad, dos usos), 50001 a 50004 (semillas de `plat`), 51000 a 51006 (triggers append-only y de contenido inmutable, y los de `plat` y `org`; 51001 tiene dos significados desde antes de este PR: un set publicado de `plat` y las columnas de estado de una tabla de contenido inmutable) y 52000 a 52001 (`retention`).
- `SUPUESTO:` **El usuario del certificado lee tres columnas, no la tabla:** `TenantId` y `EmployeeId` para el filtro y `UserId` para la respuesta (06 §8: «Devuelve solo las columnas que la tubería usa»).
- Los certificados se llaman `retention_sign_<finalidad>` y su usuario se llama igual. Un certificado con ese prefijo que el inventario no lista es residual.

### `PREGUNTA ABIERTA`

107. **¿La concesión transitoria sigue a `table-classes.json` o se congela?** 06 §8 la describe «sobre cada tabla que `db/security/table-classes.json` clasifica como Suppressible» y dice que «no se extiende a otras tablas». Con la primera lectura, una tabla Suppressible nueva de otro bloque recibiría DML directo del rol durante la transición. (Se sigue la clasificación, como dice 06 y como espera TST-119 (h). Lo más conservador sería congelarla en las doce de hoy: las nuevas nacerían con procedimientos firmados. Recomendación: congelarla en 33g-1b con un PR de documentación a 06 §8.) **Resuelta por el dueño (23-dic-2026, #515):** «Congelar como máximo las doce tablas actuales de la concesión transitoria. Usar la intersección de la lista explícita revisada y las que siguen siendo Suppressible. Una nueva tabla no hereda DML directo. Retirar permisos residuales y probar altas y reclasificaciones en TST-119.» Hecho en esta parte (SUPUESTO de la concesión congelada).
108. **Rotación por despliegue o certificado en Key Vault.** Las dos caben en 06 §8. Con rotación por despliegue no hay secreto que custodiar, pero tampoco una huella estable que un auditor pueda anotar entre despliegues; el inventario solo nombra el certificado. (Rotación por despliegue. Si el dueño quiere huella estable, el paso lee la clave de Key Vault con la identidad del *pipeline* y no la desecha. Sería un cambio de 33g-1a, no del mecanismo.) **Resuelta por el dueño (23-dic-2026, #515):** rotación por despliegue, con la evidencia de cada certificado en el despliegue. Hecho en esta parte.
109. **Números y textos de error de los procedimientos.** 06 no los define. ¿Se documentan en 06 §8, por ejemplo «52000: contexto de tenant ausente o distinto», o basta con el código? (Basta con el código; se proponen en §29 para el PR de documentación.) **Resuelta por el dueño (23-dic-2026, #515):** códigos estables, probados por código; el texto de 06 §8 va en el PR normativo. Sin colisión con el catálogo del repositorio.

### Pruebas

- **`tests/Jornada.IntegrationTests/RetentionSignatureTests.cs`** (nueva, `TST-119`, 39 casos). Usan SQL Server en Testcontainers, la base migrada por el DbMigrator real y un miembro de `jornada_retention_role` con los permisos que da el despliegue:
  - **(h)** El catálogo muestra a `jornada_retention_owner` como dueño: tipo `S`, sin autenticación, no `dbo`, sin roles, sin permisos y sin nadie con permisos sobre él. Todos los objetos de `retention` son suyos. El rol tiene `EXECUTE` sobre el procedimiento más `SELECT`, `UPDATE` y `DELETE` sobre las Suppressible presentes, y nada sobre los objetos de `PA-021-19`, la bitácora ni `org`. El usuario del certificado tiene exactamente las tres columnas, sin `CONNECT`. La clave privada no está y la firma es vigente. La verificación no encuentra nada.
  - **(i) y (b)** La lectura directa de `identity.TenantMembership` da 229. Con el contexto de A, el procedimiento devuelve solo la fila de A; con `@TenantId` de B falla con 52000; sin contexto falla con 52000; sin tenant falla con 52001. Con el contexto de B y el mismo id de trabajador, solo sale la cuenta de B. Otro rol de la aplicación no lo ejecuta (229).
  - **(c) y (g)** El procedimiento alterado después de firmar (mismo texto, por la identidad de despliegue) da 229 y la verificación lo encuentra. Un procedimiento sin firma creado en `retention` y concedido al rol da 229. El DbMigrator vuelve a firmar el suyo, pero falla por el procedimiento y la concesión de más. Al quitarlos, el despliegue vuelve a pasar.
  - **(d)** El rol intenta 17 cosas y todas fallan, cada una con el número de error exacto que da SQL Server sin el permiso (15151, 3701, 262, 15517, 33268 o 1088, comprobados en SQL Server 2022; revisión del PR): delegar (`GRANT EXECUTE`, con y sin `WITH GRANT OPTION`), crear, alterar y borrar procedimientos, `DROP SIGNATURE` y `ADD SIGNATURE` (este con un certificado de prueba que conserva su clave privada y sobre el que el rol tiene `CONTROL`, así que falla por el procedimiento; como control, con `ALTER` sobre el procedimiento el mismo certificado firma), `ALTER AUTHORIZATION` del esquema y del procedimiento, `EXECUTE AS USER` del dueño, darle a su rol `CONTROL` del esquema, `SELECT` de la tabla o `IMPERSONATE` del dueño, entrar a `db_owner` o a otro rol, apagar la política de RLS y deshabilitar un trigger. Nada cambia. Concederse algo a sí mismo solo da un mensaje de SQL Server y no cambia nada, por eso los intentos van al rol.
  - **(a)** El rol no hace `UPDATE` ni `DELETE` directos en una tabla Mutable, AppendOnly, ContentImmutable ni en `identity`, con `Jornada.PurgeMode` y sin ella.
  - **(g)** Treinta y cuatro manipulaciones; cada una produce su hallazgo exacto y, al revertirla, la verificación queda limpia:
    - un permiso de más y uno de menos en el usuario del certificado;
    - el usuario del certificado en un rol;
    - un permiso de más en el rol;
    - `EXECUTE` delegado a otro rol;
    - `WITH GRANT OPTION`;
    - un permiso sobre el esquema;
    - `IMPERSONATE` sobre el dueño;
    - el dueño en un rol;
    - un certificado residual con el prefijo;
    - una firma con otro certificado;
    - `EXECUTE` de base a `jornada_app_role` (con él la aplicación ejecuta el procedimiento sin concesión sobre él; la prueba lo comprueba);
    - `CONTROL` de base a otro rol;
    - `ALTER ANY SCHEMA` con `WITH GRANT OPTION` al rol de retención;
    - `jornada_app_role` en `db_ddladmin`;
    - `ALTER` sobre `ROLE::jornada_retention_role` a `jornada_app_role`;
    - `CONTROL` sobre el certificado y `CONTROL` sobre su usuario;
    - `jornada_app_role` como miembro del rol, y un usuario que también está en `jornada_app_role`;
    - el rol de otro dueño, el certificado de otro dueño y el procedimiento con dueño propio;
    - un esquema, un procedimiento, un rol y un certificado que poseen el dueño o el rol;
    - un procedimiento de `dbo` con `EXECUTE AS` el dueño;
    - sobre un miembro del rol (hilo 5029210727): `IMPERSONATE` y `CONTROL` a `jornada_app_role`, un procedimiento de `dbo` con `EXECUTE AS` el miembro, otro `EXECUTE AS OWNER` cuyo dueño es el miembro, un esquema del miembro y un certificado cuyo usuario se agrega al rol.

    Ocho `DENY` sobre esos mismos caminos (el procedimiento, el esquema, la base, el rol, el dueño, el certificado, su usuario y un miembro del rol) dejan la verificación limpia.

    Un inventario más estrecho que la base tampoco pasa, y una delegación hace fallar a `MigrateAsync`.
  - **(g) por el camino real** (`MigrateAsync`, revisión del PR): tres certificados manipulados. Uno residual que firma un procedimiento de `dbo`, uno residual cuyo usuario puede borrar de una AppendOnly (`sample.SampleEvent`) y el del inventario con un permiso de más. En los tres el despliegue falla con un hallazgo que nombra el certificado, y después siguen el certificado y su firma o su permiso.
  - **El contexto privilegiado** (hilo 5029985238), ocho casos, cada uno revertido: el procedimiento de la revisión (`dbo.usp_Bridge`, `EXECUTE AS OWNER`, llama al procedimiento y tiene `EXECUTE` a `jornada_app_role`; la prueba comprueba que la aplicación obtiene la fila por él), `EXECUTE AS 'dbo'`, `EXECUTE AS SELF` creado por `dbo`, `EXECUTE AS` un miembro de `db_ddladmin`, `IMPERSONATE` sobre un miembro de `db_owner`, `CONTROL` sobre un usuario de un rol anidado en `db_owner` y un usuario de certificado en `db_owner`; un `DENY IMPERSONATE` sobre un miembro de `db_owner` no da el hallazgo de la concesión.
  - **Lo que lleva el certificado mismo** (`MigrateAsync`, hilo 5029513832), cinco casos: `CONTROL` sobre el certificado del inventario, `CONTROL` sobre su usuario, el certificado de otro dueño, el certificado reconstruido con la clave privada conservada y `CONTROL` sobre un certificado retirado por lo demás limpio. En los cinco el despliegue falla, la manipulación sigue después, y al deshacerla el siguiente despliegue pasa limpio (y el retirado se retira).
  - **Un certificado del inventario reconstruido** con su nombre, su usuario y sus permisos, que además firma un procedimiento de `dbo` y luego desecha la clave: la verificación lo encuentra solo por su firma fuera de `retention`, y el despliegue falla además porque la firma no lo rota (revisión del PR).
  - **Filas que se achican o se parten** (`MigrateAsync`, hilo 5031149070): una fila que pierde una columna, una que pierde una operación, una que pasa de columnas a la tabla entera y una que se parte en dos certificados rotan sin intervención, y el usuario queda con exactamente la fila nueva; un `UPDATE` residual sobre una AppendOnly que una fila todavía nombra sigue impidiendo la rotación y el despliegue falla.
  - **Procedimiento movido de certificado** (revisión del PR): con el inventario v1, `retention_sign_a` firma `usp_X` y `usp_Y`; con el v2, `usp_Y` pasa a `retention_sign_b` y cambia el texto de `usp_X`. Por `MigrateAsync`, el v2 despliega limpio: `usp_X` tiene el texto nuevo firmado por `a`, `usp_Y` está firmado por `b` y la verificación no encuentra nada.
  - **Texto comparado:** con el mismo despliegue, un inventario que solo cambia fines de línea, espacios finales y líneas vacías no da hallazgos; uno con un comentario de más en el texto da exactamente el hallazgo del texto. (Volver a firmar un texto alterado con el certificado del inventario no es posible: su clave privada ya no existe.)
  - **Crear o alterar después un módulo del contexto privilegiado** (hilo 5030814516), seis casos, cada uno revertido: `CREATE PROCEDURE` con `ALTER` sobre `SCHEMA::dbo`, `CREATE PROCEDURE` solo, `CONTROL` sobre `SCHEMA::dbo`, `ALTER` sobre un procedimiento de `dbo`, `TAKE OWNERSHIP` sobre `SCHEMA::dbo`, y un `DENY ALTER` sobre `SCHEMA::dbo` que deja la verificación limpia.
  - **Altas y reclasificaciones** (pregunta 107, por el DbMigrator, en `TransitionalRetentionGrantTests`, que no depende de la verificación de firmas y lee `sys.database_permissions`): una tabla Suppressible nueva (`sample.SampleRecord` reclasificada) no recibe DML directo del rol; `time.PunchNote` reclasificada como Mutable lo pierde y lo recupera al volver a la clasificación del producto; un `DELETE` residual en otra tabla no sobrevive al siguiente despliegue.
  - **Evidencia del despliegue** (pregunta 108): `MigrationReport.Retention` trae el SHA-256 del inventario usado, la versión del migrador y, por certificado, la huella y el número de serie que muestra `sys.certificates` y los procedimientos que firmó. La salida del proceso real lo dice con la huella nueva (cada despliegue rota) y sin clave privada.
  - **Retiro limpio:** un certificado de una fila anterior del inventario, que solo firmaba un procedimiento de `retention` (el procedimiento pasa a otro certificado), se quita con su usuario, el procedimiento queda firmado por el nuevo y `MigrationReport` lo nombra.
  - **Firma imposible:** con un texto de procedimiento inválido, el despliegue falla y la transacción revierte; la firma anterior sigue intacta.
  - **Proceso real:** el DbMigrator como proceso, con el inventario y la clasificación del producto, termina en 0 y deja el procedimiento firmado y la verificación limpia. Después de una delegación termina con código distinto de cero y lo dice en su salida.
- **`tests/Jornada.IntegrationTests/TransitionalRetentionGrantTests.cs`** (nueva, `TST-119`, 1 caso): la concesión transitoria congelada (pregunta 107), con el DbMigrator y `sys.database_permissions`, sin la verificación de firmas, para que sobreviva a un rollback de la firma (hilo 5030816644).
- **`tests/Jornada.IntegrationTests/RetentionInventoryTests.cs`** (nueva, sin SQL, 11 casos): el inventario del DbMigrator y la tabla de ADR-IMP-015 coinciden fila por fila. Cada procedimiento tiene su texto, sin `EXECUTE AS`, y un certificado con permisos. Nueve inventarios mal formados se rechazan antes de cualquier SQL; entre ellos, un nombre que intenta salirse de sus corchetes y una operación que no es DML.
- `AppendOnlyTests`: la ayuda actualizada. Siguen en verde las seis clases que la usan.

No se registran requisitos en los gates (`implemented-rf.txt`, `implemented-sec.txt`): TST-119 no está completo, y SEC-002, SEC-004 y SEC-005 tampoco se cierran aquí. Ningún nombre de prueba lleva un id de CA.

**Mutaciones**, sesenta y tres. Cada una se aplicó, corrió con `RetentionSignatureTests` y se revirtió con `git checkout`, comprobando `git status` limpio. Las doce primeras se corrieron con las 8 pruebas de entonces, la 13 a la 19 con 12 casos y la 20 a la 55 con los casos del código final (15, 16 desde la 39, 21 desde la 45, 29 desde la 51, 34 desde la 56 y 39 desde la 61; la 39 y la 40 detectadas por la prueba que ahora vive en `TransitionalRetentionGrantTests`):

1. **Sin firma** (el paso no ejecuta `ADD SIGNATURE`): fallan las 8.
2. **El esquema vuelve a ser del rol** (`080_retention.sql` con `AUTHORIZATION jornada_retention_role`): fallan las 8, porque la verificación detiene cada migración.
3. **Concesión directa restaurada** (el paso concede al rol `SELECT` sobre `identity.TenantMembership`): fallan las 8, por la misma razón.
4. **Sin la comprobación del tenant** en el procedimiento: falla la de (i) y (b) (devuelve filas sin contexto y con el tenant de B).
5. **Sin el filtro por tenant** en el procedimiento: fallan 4 (con el contexto de A sale también la cuenta de B).
6. **Sin desechar la clave privada:** fallan las 8.
7. **El dueño conserva `CONNECT`:** fallan las 8.
8. **La verificación no busca concesiones ajenas:** fallan 2, la de las manipulaciones y la del proceso real (termina en 0 con la delegación).
9. **La verificación no revisa firmas:** fallan 2, la del procedimiento alterado y la de las manipulaciones.
10. **La verificación no compara los permisos del rol:** fallan 2.
11. **Sin rotación** (no se borra el certificado anterior): fallan 3; el segundo despliegue choca con el certificado que ya existe.
12. **DML directo del rol en las tablas Mutable** (en `PermissionScriptBuilder`): fallan las 8, porque la verificación detiene cada migración (el rol tiene permisos fuera de lo esperado).
13. **Sin la guarda del retiro** (se quita todo certificado con el prefijo que el inventario no lista): fallan 2, el residual que firma en `dbo` y el que borra de una AppendOnly; el despliegue pasa limpio y la evidencia desaparece.
14. **Sin la guarda de la rotación** (se rota el certificado del inventario aunque tenga un permiso de más): falla 1, el permiso de más desaparece sin hallazgo.
15. **Sin la regla de AppendOnly en el retiro:** falla 1, el residual que borra de `sample.SampleEvent`.
16. **La verificación no mira los permisos de base** (la cláusula `class = 0` no encuentra nada): falla 1, la de las manipulaciones.
17. **Sin `db_ddladmin` en los roles fijos:** falla 1, la de las manipulaciones.
18. **El rol con `ALTER` sobre `SCHEMA::retention`** (concedido en la prueba antes de los intentos): falla 1, la de los intentos (`ALTER` y `DROP PROCEDURE` pasan). Concedido desde `PermissionScriptBuilder` lo detiene además la verificación (fallan 2).
19. **El rol con `CONTROL` sobre el procedimiento:** falla 1, la de los intentos.
20. **Rotación estricta** (un certificado del inventario solo se rota si firma únicamente sus propios procedimientos): falla 1, el procedimiento movido; el despliegue falla porque `retention_sign_a` no se rota.
21. **Sin el hallazgo de los certificados no rotados:** falla 1, el certificado reconstruido; el despliegue pasa limpio.
22. **Sin la comparación del texto:** falla 1, la del texto comparado.
23. **Rotación estricta y sin el hallazgo de no rotados:** fallan 2. El procedimiento movido lo detiene la comparación del texto (`usp_X` con el texto de v1).
24. **Las tres a la vez** (el código antes de esta revisión): fallan 3. El despliegue del v2 termina sin error y `usp_X` conserva el texto de v1, que es el escenario de la revisión.
25 a 36. **Cada cláusula de «todos los caminos» quitada:** concesiones de clase 4, de clase 25, el tipo de los miembros del rol, los miembros que están en otro rol, el dueño del rol, el dueño de los certificados, los esquemas, objetos, principales y claves que poseen, las firmas fuera de `retention` y `EXECUTE AS`. Cada una hace fallar la prueba de manipulaciones o la del certificado reconstruido.
39. **Concesión transitoria sin congelar** (todas las Suppressible): falla la de altas y reclasificaciones.
40. **Concesión transitoria sin exigir Suppressible** (solo la lista): falla la de altas y reclasificaciones.
37 y 38. **Un `DENY` cuenta como alcance** (sin el filtro de estado en las concesiones sobre `retention` y sobre sus principales): falla la prueba de manipulaciones, en sus casos `DENY`.
41. **El cierre sin los miembros del rol** (el conjunto de principales vuelve a ser el rol, el dueño y los usuarios de certificado; hilo 5029210727): falla la de manipulaciones (`IMPERSONATE` sobre el miembro no da hallazgo).
42. **`EXECUTE AS OWNER` sin resolver al dueño del módulo:** falla la de manipulaciones (el procedimiento cuyo dueño es el miembro no da hallazgo).
43. **Sin la cláusula de claves y certificados asociados a un principal del cierre:** falla la de manipulaciones.
44. **La regla de miembros compara contra el cierre completo** (en lugar del rol, el dueño y los usuarios de certificado): fallan 10 de las 16, todas las que verifican una base limpia, porque cada miembro sería un hallazgo.
45. **El paso de firma no mira las concesiones sobre el certificado** (clase 25; hilo 5029513832): fallan 2, la concesión sobre el certificado del inventario y sobre el retirado; el despliegue termina en 0 y la concesión desaparece.
46. **No mira las concesiones sobre el usuario del certificado** (clase 4): falla 1.
47. **No mira el dueño del certificado:** falla 1.
48. **No mira la clave privada:** falla 1, el certificado reconstruido con la clave.
49. **`IsRetirable` sin esas comprobaciones:** falla 1, el retirado con una concesión.
50. **`IsRotatable` sin esas comprobaciones:** fallan 4, los del certificado del inventario.
51. **El contexto privilegiado sin los miembros de los roles fijos** (solo `dbo` y los roles; hilo 5029985238): fallan 4, `IMPERSONATE` sobre un miembro de `db_owner`, `CONTROL` sobre el usuario del rol anidado, `EXECUTE AS` un miembro de `db_ddladmin` y el usuario de certificado en `db_owner`.
52. **Sin la recursión** (solo los miembros directos): falla 1, el usuario del rol anidado.
53. **Sin la cláusula de clase 4 sobre el contexto privilegiado:** fallan 2.
54. **`EXECUTE AS` solo sobre el cierre, sin el contexto privilegiado:** fallan 4, el procedimiento de la revisión, `EXECUTE AS 'dbo'`, `SELF` y el miembro de `db_ddladmin`.
55. **Claves asociadas solo al cierre:** falla 1, el usuario de certificado en `db_owner`.

56. **Sin la regla de clase 1 y 3 sobre los dueños que alcanzan `retention`** (hilo 5030814516): fallan 4, `ALTER` y `CONTROL` sobre `SCHEMA::dbo`, `ALTER` sobre el procedimiento de `dbo` y `TAKE OWNERSHIP`.
57. **Solo la clase 3:** falla 1, `ALTER` sobre el procedimiento de `dbo`.
58. **Sin `CREATE PROCEDURE` en los permisos de base:** falla 1.
59. **Un `DENY` cuenta en la regla nueva:** falla 1, el caso `DENY`.
60. **Sin `TAKE OWNERSHIP` en la regla nueva:** falla 1.

61. **Rotación estricta otra vez** (solo los permisos de la fila nueva; hilo 5031149070): fallan 4, las filas que se achican o se parten.
62. **Sin exigir que alguna fila nombre la tabla:** falla 1, el certificado del inventario con un permiso de más sobre `identity.User`, que se rota y lo borra sin hallazgo.
63. **Sin la regla de AppendOnly en lo que una fila puede conceder:** fallan 2, el `UPDATE` residual de la rotación y el residual del retiro que borra de `sample.SampleEvent`. Al correrla se vio que los dos certificados retirados de la prueba (g) conservaban su clave privada, así que desde el hilo 5029513832 los detenía esa regla y no la suya; ahora la desechan, y la 63 y quitar la guarda del retiro vuelven a fallar por su propia regla.

`dbo` se agrega al contexto aunque SQL Server ya lo lista como miembro de `db_owner`: no depende de esa fila. Por eso quitarlo no es una mutación detectable.

Las mutaciones que pide la parte son: firma quitada (1), concesión restaurada (2, 3 y 12) y comprobación del tenant quitada (4 y 5). `IsHeld()` omitido no aplica: ningún procedimiento de esta parte suprime.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet restore Jornada.slnx --locked-mode`: sin cambios en los `packages.lock.json`.
- `dotnet build Jornada.slnx -c Release --no-restore -warnaserror`: 0 errores, 0 advertencias. `openapi/v1.json` sin cambios.
- `dotnet test --project tests/<proyecto> -c Release --no-build`:
  - `Jornada.ArchitectureTests`: 241;
  - `Jornada.Api.Tests`: 315 (con el gate del inventario de datos personales);
  - `Jornada.Repo.Tests`: 42;
  - `Jornada.Modules.Compliance.Tests`: 503.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `RetentionSignatureTests` (39), `TransitionalRetentionGrantTests` (1) y `RetentionInventoryTests` (11), en verde sobre el código final;
  - las clases que usan la ayuda o el rol de retención, o que corren el DbMigrator completo: `AppendOnlyTests`, `DatabasePermissionsTests`, `RlsCoverageTests`, `ArcoSchemaTests`, `AuditTrailTests`, `PunchSchemaTests`, `RetentionSchemaTests`, `ExportSchemaTests`, `RiskSignalSchemaTests` (68 junto con `RetentionInventoryTests`), y `AttendanceEventSchemaTests`, `CorrectionExportQueriesTests`, `KioskSchemaTests`, `NotificationRetentionTests`, `NotificationSchemaTests`, `PublicVerificationRecordTests`, `RequestNoteSchemaTests`, `TenantIsolationTests`, `IdentitySchemaTests`, `SchedulingRetentionTests`, `MissingPunchEscalationNoticeTests`, `ArcoAccessExportTests` y `JobsTests` (105). Todo en verde.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 13 archivos C# tocados: sin cambios.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-033] Procedimientos firmados de retención: dueño, firma y verificación (33g-1a)"`, `check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py` y `check_expand_contract.py --base origin/main --head HEAD`: los cinco en OK.

La suite completa de integración no se corrió aquí; la corre CI.

### Cambios a docs propuestos (PR de documentación aparte)

- **06 §8:**
  - el dueño sin `CONNECT`;
  - el nombre de los certificados (`retention_sign_<finalidad>`, usuario del mismo nombre) y la rotación `PerDeployment`, con la clave privada desechada en el despliegue (pregunta 108);
  - la copia del inventario en `db/retention/inventory.json`;
  - `retention.usp_FindEmployeeAccount(@TenantId, @EmployeeId)` con sus errores estables 52000 y 52001 (pregunta 109, resuelta);
  - la concesión transitoria congelada en las doce tablas del 23-dic-2026, intersecadas con las Suppressible, sin herencia para las tablas nuevas (pregunta 107, resuelta);
  - la evidencia de cada despliegue: huella, número de serie, versión del inventario y del migrador, y procedimientos firmados (pregunta 108, resuelta);
  - que un `DENY` no cuenta como alcance, y la tabla de todos los caminos a `retention`.
- **06 §9.1:** el paso de firma, antes de la verificación, los dos después de las semillas; la verificación incluye que no quede clave privada, que no haya `EXECUTE AS` y que el usuario del certificado y el rol no pertenezcan a un rol.
- **11 TST-119 (h):** agregar que la clave privada no está y que el dueño no tiene `CONNECT`.
- **05 §4.4:** nombrar a `jornada_retention_owner` entre los principales.

### Rollback

Revertir solo los commits de la firma y la verificación (ver abajo); no hay migraciones de EF. Lo que dejó el DbMigrator en una base ya desplegada es el usuario `jornada_retention_owner`, el esquema `retention`, el procedimiento, el certificado `retention_sign_account_read` con su usuario y el `EXECUTE` del rol. Con el código anterior, un despliegue no lo toca ni lo verifica, y nadie llama al procedimiento. Se puede dejar (expandido, sin datos) o limpiar a mano en este orden: `DROP SIGNATURE`, `DROP USER` y `DROP CERTIFICATE` de `retention_sign_account_read`, luego `DROP PROCEDURE retention.usp_FindEmployeeAccount`. El esquema y su dueño pueden quedarse: el código anterior no los usa.

**La lista congelada se conserva siempre** (resolución del dueño en #515, hilo 5029210727). Esta parte congeló la concesión directa del rol en `TransitionalRetentionTables` ∩ Suppressible (pregunta 107). Revertirla entera la descongelaría: con el `PermissionScriptBuilder` anterior, una tabla que después se clasifique Suppressible volvería a recibir DML directo, contra la pregunta 107. Por eso un rollback revierte solo la firma y la verificación (`080_retention.sql`, `db/retention/`, `RetentionProceduresReader`, `RetentionSignatureReader`, `RetentionInventory` y su paso en `DatabaseMigrator`) y conserva `TransitionalRetentionTables`, `HasTransitionalGrant` y la intersección en `PermissionScriptBuilder`, con su prueba: `TransitionalRetentionGrantTests.cs` se queda, porque no usa `RetentionSignatureReader` ni el inventario, y `RetentionSignatureTests.cs` se revierte con la firma (hilo 5030816644). Revertir la firma nunca amplía permisos.

## 30. Supresión privilegiada: las lecturas de la tubería y el *host* de retención (parte 33g-1b)

Segunda rebanada de 33g-1 (§29, «El plan de 33g-1 en rebanadas»). La tubería de datos personales y `IsHeld()` leen la corrida, la solicitud ARCO con su resolución autorizada, lo ya ejecutado de una medida, los legal holds con sus categorías y las adscripciones de `org` por procedimientos firmados de `retention`, cada uno con su certificado. La composición del *host* de retención registra esas lecturas y la cuenta del trabajador por `retention.usp_FindEmployeeAccount`, y solo ella. Ese *host* sigue deshabilitado: ningún *host* desplegado la llama y no se habilita ninguna purga real (ADR-IMP-015, punto 3; resolución del dueño del 22-dic-2026). Las escrituras de la operación (33g-1c) y la bitácora (33g-1d) siguen por el contexto del módulo, así que con el rol real la tubería todavía no puede terminar una operación que escriba.

Trae también los dos seguimientos de #515 en §29: el rollback empieza por «Revertir solo los commits de la firma y la verificación» (MINOR 5031488037), y la fila «Paso de firma» y el `SUPUESTO` «La firma no repara lo ajeno al inventario» dicen que quitar una tabla entera del inventario exige quitar a mano el certificado antes de desplegar, y por qué (hilo 5031149070).

### Qué construye 33g-1b

| Pieza | Archivos | Qué hace |
|---|---|---|
| Cinco procedimientos de lectura | `db/retention/usp_GetRetentionRun.sql`, `usp_GetArcoResolution.sql`, `usp_FindArcoCommandRun.sql`, `usp_ListLegalHolds.sql`, `usp_GetHoldPlacements.sql` (nuevos) | Cada uno coteja el `SESSION_CONTEXT` con su `@TenantId` (52000) y exige sus parámetros (52001), como el de 33g-1a, y filtra por el tenant además de la RLS, que aplica también al usuario del certificado. Devuelven solo las columnas que se leen: el estado y el resumen de la corrida; el estado, el titular, la forma canónica y el SHA-256 de la resolución (una fila por solicitud); los totales y el SHA-256 de la ejecución real, nunca la de un simulacro; los holds no levantados con sus categorías, en una instrucción, sin el expediente ni el motivo; y, de `org`, si el trabajador es del tenant, sus relaciones laborales (empleador y fechas) y sus adscripciones (centro y fechas). |
| Inventario | `db/retention/inventory.json`, tabla de ADR-IMP-015 | Cinco filas y cinco certificados nuevos, `PerDeployment`, uno por procedimiento: cada uno lee tablas distintas, así que no comparten permisos efectivos y no comparten certificado (punto 4 del ADR). Permisos por columna: `SELECT` de las columnas que su procedimiento lee y de las que filtra. |
| Lecturas del módulo | `Retention/RetentionReads.cs` (nuevo), `PersonalDataPipeline.cs`, `LegalHoldQueries.cs` | `IRetentionReads` es lo que la tubería e `IsHeld()` leen. `ContextRetentionReads` lo hace con el contexto del módulo y las adscripciones de Organization, como antes, en todos los *hosts*. La tubería ya no lee la corrida con seguimiento: escribe solo su resumen, por su llave, en la transacción del comando (hasta 33g-1c, por el contexto). Si un comando anterior del mismo *scope* dejó la corrida seguida, reutiliza esa entrada y marca solo `SummaryJson` (revisión de #518, 5032655836). |
| Lecturas firmadas | `Retention/SignedRetentionReader.cs`, `Infrastructure/Persistence/RetentionProcedureReader.cs`, `Infrastructure/Identity/Accounts/SignedEmployeeAccountReader.cs` (nuevos) | Llaman a los procedimientos en la conexión y la transacción del comando, cuya sesión ya tiene el tenant; fuera de un comando fallan en lugar de abrir una conexión sin tenant. `SignedEmployeeAccountReader` contesta solo el usuario de un trabajador; el estado de una membresía y las cuentas activas, que el *host* de retención no lee, fallan cerrado. |
| Composición del *host* | `ComplianceModule.AddComplianceRetentionHost`, `AddSignedEmployeeAccounts`, `Jornada.Worker/RetentionHost.cs` (nuevo) | `RetentionHost.AddRetentionReads` reemplaza las dos lecturas sobre los módulos del Worker (05 §4.4: `jornada_retention` en el Worker, con conexión propia). `WorkerHost` no la llama. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Las adscripciones estrictamente necesarias** (resolución del 22-dic-2026) son las que `LegalHolds.Covers` mira: las relaciones laborales para un hold de razón social y las adscripciones para uno de centro, más saber si el trabajador es del tenant. No se leen la zona ni el departamento del centro, los equipos, los grupos ni los jefes. Por eso las adscripciones que devuelve `SignedRetentionReader` llevan la zona vacía, y esas adscripciones solo sirven para `IsHeld()`.
- `SUPUESTO:` **Un certificado por procedimiento.** Los cinco leen tablas distintas. Compartir uno daría a cada procedimiento las tablas de los otros, contra el punto 4 de ADR-IMP-015.
- `SUPUESTO:` **Los mismos errores que el de 33g-1a** (52000 sin contexto o con otro tenant, 52001 sin parámetros; pregunta 109). Cada mensaje nombra su procedimiento.
- `SUPUESTO:` **La conexión propia del *host* llega con su habilitación.** La composición fija qué se registra; la cadena de conexión de `jornada_retention`, sus jobs y el arranque son de 33g-1f, cuando ya no quede DML directo. Así esta parte no deja nada que pueda correr con el rol.
- `SUPUESTO:` **El filtro explícito por tenant es defensa en profundidad.** Las tablas de estos procedimientos tienen RLS. Quitar solo el filtro no cambia ninguna prueba: la RLS ya aísla, y la comprobación del contexto falla antes.

### `PREGUNTA ABIERTA`

Ninguna nueva.

### Pruebas

`tests/Jornada.IntegrationTests/RetentionReadsTests.cs` (nuevo, `[Trait("TST", "TST-119")]`, 4 casos), con los permisos que da el DbMigrator:

- **Certificados e inventario:** cada uno de los seis procedimientos está firmado por su certificado, sin clave privada, y el usuario de cada certificado tiene exactamente las columnas del inventario; el rol, solo `EXECUTE` sobre cada uno y nada sobre las nueve tablas; la verificación del migrador no encuentra nada.
- **TST-119 (b) y (k) de lectura:** como miembro del rol, la lectura directa de las nueve tablas y la escritura directa de `compl.RetentionRun` y de las tres de `org` dan 229; con el contexto de A, los ids de B no devuelven filas, el `@TenantId` de B da 52000 y la falta de parámetros 52001; sin contexto, 52000; otra identidad de la aplicación no los ejecuta (229). Las filas son las columnas esperadas, sin el hold levantado.
- **TST-119 (i) con su consumidor y `IsHeld()` con el rol real:** un inicio de sesión de `jornada_retention_role` detrás de la composición del *host*. `IsHeld()` retiene por la adscripción, no retiene fuera de ella, retiene un día sin adscripción, y no resuelve a un trabajador de B ni a uno desconocido. `IEmployeeAccounts` da el usuario del trabajador de A y no el de B; lo que no lee falla. Fuera de un comando, la lectura firmada falla. Control: con las lecturas de los demás *hosts*, el mismo rol recibe 229.
- **`IsHeld()` por lo que solo leen ciertos holds** (revisión de #518, 5032646856): un hold de razón social sobre Alfa retiene a Ana por su relación laboral y uno de otra razón social no; un hold con periodo del 10 al 20 de marzo retiene marzo y no del 1 al 9 ni del 21 al 31; un hold sin categorías retiene cualquier categoría.
- **La tubería con el rol real:** corrida desconocida, de B, ya registrada (`AlreadyDone`), con resumen ilegible y cerrada; solicitud desconocida, de B, con otra resolución, con una medida que no ordena, no respondida (un simulacro no es ejecución) y ya ejecutada (`AlreadyDone`, aunque ya no esté respondida). Control: con las lecturas de los demás *hosts*, 229.
- `PersonalDataPipelineTests`: dos operaciones reales de la misma corrida (otra medida) por el despachador de un mismo *scope* registran las dos en el resumen (revisión de #518, 5032655836). El handler falso de prueba ahora responde a la medida (`Dissociated` para disociar).
- `HostsSmokeTests` (Api.Tests): el Worker registra las lecturas del contexto; con `RetentionHost.AddRetentionReads`, las firmadas, y el contenedor se valida.

Se ajustan dos casos de `RetentionSignatureTests` que armaban un inventario con solo el primer certificado o el primer texto: ahora parten del inventario completo.

**Mutaciones** (cada una revertida; la clase de la prueba falla con el cambio y pasa sin él):

1. `usp_GetRetentionRun` sin la comprobación del contexto: falla 1 (SEC_002).
2. `usp_ListLegalHolds` sin `Status <> 'Released'`: falla 1.
3. `usp_FindArcoCommandRun` sin `IsDryRun = 0`: falla 1 (D56: el simulacro contaría como ejecución).
4. El certificado de la corrida sin la columna `SummaryJson`: fallan 2 (SEC_002 y D56: el procedimiento da 229).
5. `AddComplianceRetentionHost` sin el reemplazo: fallan 2 (D28 y D56 con 229).
6. `SignedRetentionReader` sin las adscripciones: falla 1 (D28: Bruno quedaría retenido).
7. `SignedRetentionReader` que da placements a un trabajador que no es del tenant: falla 1 (D28).
8. `SignedEmployeeAccountReader` que lee la columna del tenant en lugar del usuario: falla 1 (D28).
9. La tubería sin escribir el resumen de la corrida: falla 1 de `PersonalDataPipelineTests`.
10. `SignedRetentionReader` sin las categorías de los holds: falla 1 (D28).
11. `SignedRetentionReader` que no lee el resumen de la corrida: falla 1 (D56).
12. `SignedRetentionReader` con `EmploymentId` y `EmployerId` cruzados: falla 1 (D28).
13. `SignedRetentionReader` con `PeriodFrom` y `PeriodTo` cruzados: falla 1 (D28).
14. `SignedRetentionReader` sin `PeriodTo`: falla 1 (D28).
15. `usp_ListLegalHolds` con `JOIN` en lugar de `LEFT JOIN` (el hold sin categorías desaparece): falla 1 (D28).
16. La tubería sin reutilizar la corrida seguida: falla 1 de `PersonalDataPipelineTests` («another instance with the same key value … is already being tracked»).

### La corrida de CI cancelada de #518

La primera corrida del *backend* (`f67eb673`) se canceló al llegar a los 90 minutos del *job*, con una prueba fallida. Dos causas, ninguna de esta parte:

- **`ArcoAccessExportTests.PRV_018_the_access_delivers_…`** afirmaba que el paquete no contenía `c3c3` ni `b2b2`, las huellas falsas de los cambios de un colega. Son cuatro dígitos hexadecimales, y el paquete trae unos 110 GUID y SHA-256 (unas 900 posiciones de cuatro dígitos): la probabilidad de que aparezcan por azar es de 1.4 % por corrida para `c3c3` y 2.7 % para cualquiera de las dos, igual en `main`, que tiene la misma prueba y los mismos datos. No era una fuga: la prueba falló en la línea 113, después de comprobar que el paquete trae exactamente las entradas 1001, 1002, 1003, 1007 y 1008 (la de los cambios del colega, 1004, no) y que la entrada sobre el colega no lleva sus cambios. Ahora las huellas falsas llevan letras que no son hexadecimales (`huella-sobre-colega`, `huella-de-colega`), y la prueba sigue afirmando que no aparecen.
- **La cancelación.** No hubo una prueba colgada: las pruebas que pasan no escriben nada en el log de CI, y el *runner* de esa corrida era entre 1.4 y 4.5 veces más lento que el de `main` en proyectos que esta parte no toca (`Jornada.Modules.Compliance.Tests` 16 s contra 3.6 s, `Attendance` 65 s contra 24 s, `Verifier.Cli` 47 s contra 21 s, `Repo` 12 min 33 s contra 7 min 25 s, la compilación 2 min 30 s contra 1 min 48 s). Las pruebas de integración tardan de 40 a 44 minutos en `main`; a ese ritmo no caben en el resto del *job*. Aquí la suite entera de integración corrió dos veces con detección de pruebas largas (`-longRunning 300`): ninguna pasó de 5 minutos y todas pasaron.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias.
- `dotnet test --project tests/<proyecto> -c Release --no-build`: `Jornada.ArchitectureTests` 241, `Jornada.Api.Tests` 316, `Jornada.Repo.Tests` 42 y `Jornada.Modules.Compliance.Tests` 503.
- `tests/Jornada.IntegrationTests`, por clase (`--filter-class`), con SQL Server en Testcontainers:
  - `RetentionReadsTests`, `RetentionSignatureTests`, `RetentionInventoryTests`, `TransitionalRetentionGrantTests`, `PersonalDataPipelineTests`, `LegalHoldQueriesTests`, `OrganizationRetentionTests`, `AppendOnlyTests`, `DatabasePermissionsTests`, `RlsCoverageTests`, `ArcoSchemaTests`, `AuditTrailTests`, `PunchSchemaTests`, `RetentionSchemaTests`, `ExportSchemaTests` y `RiskSignalSchemaTests`: 121, en verde sobre el código final;
  - `AttendanceEventSchemaTests`, `CorrectionExportQueriesTests`, `KioskSchemaTests`, `NotificationRetentionTests`, `NotificationSchemaTests`, `PublicVerificationRecordTests`, `RequestNoteSchemaTests`, `TenantIsolationTests`, `IdentitySchemaTests`, `SchedulingRetentionTests`, `MissingPunchEscalationNoticeTests`, `ArcoAccessExportTests`, `JobsTests`, `ApprovalDelegationEndpointsTests`, `TimesheetCaseTransitionTests` y `CorrectionNotificationsTests`: 121.
- La suite entera de `tests/Jornada.IntegrationTests` con el *runner* de xUnit y detección de pruebas largas (`./Jornada.IntegrationTests -longRunning 300`): 1461 en 53 minutos sobre `f67eb673` con el arreglo de `PRV_018`, y 1462 en 60 minutos sobre el código final de la segunda vuelta; ninguna falló ni pasó de 5 minutos.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 15 archivos C# tocados: sin cambios.
- `check_conventional_commits.py`, `check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py` y `check_expand_contract.py`: los cinco en OK.

### Cambios a docs propuestos (PR de documentación aparte)

- **06 §8:** los cinco procedimientos de lectura con sus parámetros, las columnas que devuelven y los errores 52000 y 52001; que las adscripciones que lee `IsHeld()` son las relaciones laborales y las adscripciones (sin zona, departamento, equipos, grupos ni jefes).
- **05 §4.4:** que la composición del *host* de retención en el Worker registra las lecturas firmadas, y que su conexión llega con la habilitación.
- **11 TST-119 (k):** precisar que, para las adscripciones, la parte de lectura se prueba aquí, y la de escritura con la bitácora (33g-1d).

### Rollback

Revertir los commits de esta parte; no hay migraciones de EF. En una base ya desplegada quedan los cinco procedimientos, sus certificados con sus usuarios y el `EXECUTE` del rol. Con el código anterior, nadie los llama. Pero el inventario anterior ya no los lista: el paso de firma retira, y nombra en `MigrationReport`, un certificado limpio con el prefijo que ya no está en el inventario. Los procedimientos sin firma se quedan y la verificación los encuentra como procedimientos de más. Por eso, antes de desplegar el código anterior, se quitan a mano en este orden, por cada uno: `DROP SIGNATURE`, `DROP USER` y `DROP CERTIFICATE` de su certificado, y luego `DROP PROCEDURE`. Revertir esta parte nunca amplía permisos, y no toca la lista congelada de la pregunta 107.

## 31. Supresión privilegiada: las escrituras de la operación (parte 33g-1c)

Tercera rebanada de 33g-1 (§29, «El plan de 33g-1 en rebanadas»). La tubería de datos personales escribe la bitácora de purga de una medida, su entrada en el resumen de la corrida y el registro de la ejecución de una medida ARCO por cuatro procedimientos firmados de `retention`, en la transacción de la operación, la que guarda el candado de los legal holds del tenant (06 §8, escrituras de la tubería; TST-119 (e) y (j)). Cada procedimiento comprueba otra vez lo que la tubería ya comprobó antes de ejecutar (el tenant, la corrida abierta o la resolución autorizada, la medida, sus acciones y que la medida no se haya registrado) y escribe solo las filas de esa operación. La composición del *host* de retención registra esas escrituras, y solo ella. Ese *host* sigue deshabilitado: ningún *host* desplegado la llama y no se habilita ninguna purga real (ADR-IMP-015, punto 3). La bitácora de auditoría (33g-1d) sigue por el contexto del módulo, así que con el rol real la tubería llega ya hasta la bitácora y ahí falla (229), y la operación entera se revierte.

### Qué construye 33g-1c

| Pieza | Archivos | Qué hace |
|---|---|---|
| Cuatro procedimientos de escritura | `db/retention/usp_RecordRunPurgeLog.sql`, `usp_RecordRunSummary.sql`, `usp_RecordArcoPurgeLog.sql`, `usp_RecordArcoCommandRun.sql` (nuevos) | Cada uno coteja el contexto (52000) y sus parámetros (52001), como los de 33g-1a y 33g-1b, y exige que su transacción tenga el candado `compl.LegalHold/{tenant}` en modo exclusivo (`APPLOCK_MODE`, 52002). Los de la corrida exigen que siga en `Running`, que la medida sea de una corrida (`Delete`, `Dissociate`, `Block`) y que su entrada no esté en el resumen (52003). Los de ARCO exigen la solicitud respondida, la resolución con el SHA-256 guardado y el `requestId` de la solicitud, una sola decisión de la categoría con esa medida, y que la medida no se haya ejecutado de verdad (52003); no registran una entrega real, y una entrega no deja bitácora de purga. Las bitácoras validan cada acción contra la medida (`HeldSkipped` y lo que la medida ordena) y ponen la corrida o la solicitud, la categoría y la fecha; las filas solo traen el almacén, la acción, el seudónimo, la cuenta y el SHA-256. El resumen se compone en el procedimiento con `JSON_MODIFY` sobre la fila leída con `UPDLOCK`: agrega la medida y no toca nada más. |
| Inventario | `db/retention/inventory.json`, tabla de ADR-IMP-015 | Cuatro filas y cuatro certificados nuevos, `PerDeployment`, uno por procedimiento: cada uno tiene una operación distinta (`INSERT` en `PurgeLogEntry` con lecturas de la corrida, `UPDATE (SummaryJson)` de la corrida, `INSERT` en `ArcoCommandRun` o en `PurgeLogEntry` con lecturas de ARCO), así que no comparten permisos efectivos (punto 4 del ADR). `INSERT` es por tabla; `SELECT` y `UPDATE`, por columna. El rol no recibe nada sobre las tablas. |
| Escrituras del módulo | `Retention/RetentionWrites.cs` (nuevo), `PersonalDataPipeline.cs`, `ComplianceModule.cs` | `IRetentionWrites` es lo que la tubería escribe. `ContextRetentionWrites` lo hace con el contexto del módulo, como antes, en todos los *hosts*, y la tubería guarda el contexto. La tubería arma las líneas de la bitácora (`PurgeLogLine`) y la entrada del resumen; ya no agrega filas al contexto por su cuenta. |
| Escrituras firmadas | `Retention/SignedRetentionReader.Writes.cs` (nuevo) | Llaman a los procedimientos en la conexión y la transacción del comando; fuera de un comando fallan. La bitácora va primero: una vez registrado el resumen o la ejecución, su procedimiento rechaza volver a escribir la bitácora de la medida. Sin líneas no se llama al de la bitácora; un simulacro de la corrida no escribe nada y uno de ARCO escribe solo su ejecución. |
| Composición del *host* | `ComplianceModule.AddComplianceRetentionHost`, `Jornada.Worker/RetentionHost.cs` | `AddRetentionReads` reemplaza también las escrituras. `WorkerHost` no la llama. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Cuatro procedimientos y no uno por tabla.** La bitácora de una corrida y la de una solicitud leen tablas distintas para validar (la corrida o la solicitud con su resolución). Un solo procedimiento por tabla tendría que leer las dos y daría a cada operación los permisos de la otra.
- `SUPUESTO:` **Un error más, 52002, para «fuera de la operación»**: sin el candado, otra corrida o cerrada, solicitud no respondida, resolución no autorizada, medida que no ordena, acción que la medida no ordena. Y **52003 para «ya registrada»**, la idempotencia. Siguen la serie de la pregunta 109 (desde 52000). La tubería ya contesta antes con sus propios códigos; estos solo aparecen si alguien llama al procedimiento fuera de ella.
- `SUPUESTO:` **El procedimiento no recalcula el SHA-256 de la forma canónica.** Lo hace la tubería al ejecutar (33c-2a). El procedimiento ata la escritura a la resolución autorizada por el SHA-256 guardado, el `requestId` de la forma canónica y la llave foránea de `ArcoCommandRun`. Recalcular JCS en T-SQL duplicaría la forma canónica.
- `SUPUESTO:` **El vocabulario de acciones se repite en SQL.** Una prueba lo contrasta, acción por acción, con `PersonalDataOperations.Allowed` para las cinco operaciones que purgan.
- `SUPUESTO:` **El candado se comprueba, no se toma.** El procedimiento exige que su transacción ya lo tenga; tomarlo dentro ocultaría una operación que no lo pidió antes de leer los holds (D28).
- `SUPUESTO:` **La entrega del paquete de acceso sigue por el contexto.** `ArcoAccessPackages.RecordDeliveredAsync` registra la ejecución de `Deliver` desde la exportación (Worker y Reporting), no desde el *host* de retención, y el procedimiento de ARCO rechaza una entrega real.

### `PREGUNTA ABIERTA`

Ninguna nueva.

### Pruebas

`tests/Jornada.IntegrationTests/RetentionWritesTests.cs` (nuevo, `[Trait("TST", "TST-119")]`, 5 casos), con los permisos que da el DbMigrator. Cada llamada va como miembro del rol suplantado, en una transacción propia con el candado del tenant, como la hace la tubería:

- **TST-119 (j), escritura directa:** el rol no inserta en `compl.ArcoCommandRun` ni en `compl.PurgeLogEntry`, ni cambia `SummaryJson` (229); otra identidad de la aplicación no ejecuta los procedimientos (229).
- **TST-119 (e) y (j), ARCO:** sin el candado; con otra resolución o la de otra solicitud; con una medida o una categoría que no ordena; con dos decisiones de la categoría; una entrega real; una entrega en la bitácora; una solicitud ya no respondida; una solicitud desconocida; una acción que la medida no ordena; sin líneas; el tenant de B con el contexto de A; sin contexto; sin tenant. Nada se escribe. Una operación revertida no deja filas. Un simulacro y luego la ejecución real con su bitácora: las filas llevan la solicitud, la categoría y la fecha del procedimiento. Ya ejecutada, ni el registro ni la bitácora se repiten (52003); un simulacro sí.
- **La corrida:** sin el candado, cerrada, desconocida, una medida o una categoría que no son de una corrida, una acción que la medida no ordena, un truncado, una entrada que no es objeto, líneas que no son arreglo, el tenant de B, sin contexto. Revertida no deja nada. La bitácora y luego la entrada; registrada, no se repite ninguna (52003); otra medida y otra categoría se agregan sin cambiar lo demás, ni la otra corrida. Un resumen con una categoría escalar no se compone.
- **Las acciones:** cada procedimiento de bitácora acepta exactamente las acciones de `PersonalDataOperations.Allowed` para su operación (expirar con sus tres medidas, suprimir, bloquear).
- **La tubería en el *host* de retención:** sobre una conexión que todavía puede escribir la bitácora, la supresión ARCO y la expiración escriben las mismas filas, la misma ejecución y el mismo resumen que por el contexto, y la segunda expiración contesta `AlreadyDone`. Con un inicio de sesión real del rol, una expiración y un simulacro ARCO llegan a la bitácora de auditoría (por eso sus escrituras pasaron por los procedimientos: por el contexto, habrían fallado antes) y fallan ahí con 229; no queda nada de ninguna. Fuera de un comando, la escritura firmada falla.
- `RetentionReadsTests`: el inventario tiene diez procedimientos, y el usuario de cada certificado tiene exactamente sus columnas y sus operaciones por tabla.
- `HostsSmokeTests` (Api.Tests): el Worker registra las escrituras del contexto; con `RetentionHost.AddRetentionReads`, las firmadas.

**Mutaciones** (cada una revertida; la clase de la prueba falla con el cambio y pasa sin él):

1. `usp_RecordArcoCommandRun` sin la comprobación del candado: falla 1 (D56 de ARCO).
2. `usp_RecordRunSummary` sin la comprobación del candado: falla 1 (D28 de la corrida).
3. `usp_RecordArcoPurgeLog` sin comparar el SHA-256 de la resolución: falla 1.
4. `usp_RecordArcoCommandRun` sin comparar la medida resuelta: falla 1.
5. `usp_RecordArcoCommandRun` que acepta dos decisiones de la categoría: falla 1.
6. `usp_RecordRunSummary` sin la idempotencia: falla 1.
7. `usp_RecordRunPurgeLog` sin la idempotencia: falla 1.
8. `usp_RecordArcoCommandRun` sin la idempotencia: falla 1.
9. `usp_RecordRunPurgeLog` que acepta cualquier acción de purga: fallan 2 (la corrida y las acciones).
10. `usp_RecordArcoPurgeLog` que no acepta `Dissociated` al suprimir: fallan 2 (ARCO y las acciones).
11. `usp_RecordArcoCommandRun` que registra una entrega real: falla 1.
12. `usp_RecordArcoPurgeLog` sin exigir la solicitud respondida: falla 1.
13. `usp_RecordRunPurgeLog` sin exigir la corrida en `Running`: falla 1.
14. `usp_RecordRunSummary` que compone sobre una categoría escalar: falla 1.
15. `usp_RecordRunPurgeLog` que escribe otra categoría que la de la operación: fallan 2 (la corrida y la tubería).
16. `usp_RecordArcoCommandRun` sin la comprobación del contexto: falla 1.
17. `AddComplianceRetentionHost` sin el reemplazo de las escrituras: falla 1 (la tubería: las escrituras por el contexto fallan antes de la bitácora de auditoría), además de `HostsSmokeTests`.
18. `SignedRetentionReader` que nunca escribe la bitácora de la corrida: falla 1 (la tubería).
19. `SignedRetentionReader` que registra la ejecución ARCO antes que su bitácora: falla 1 (la tubería: el procedimiento de la bitácora ve la medida ejecutada y da 52003).
20. El certificado de la bitácora de la corrida sin `INSERT` en `PurgeLogEntry`: fallan 3.

### Comandos y evidencia

Desde la raíz, con .NET 10.0.404 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias.
- `dotnet test --project tests/<proyecto> -c Release --no-build`: `Jornada.ArchitectureTests` 241, `Jornada.Api.Tests` 316, `Jornada.Repo.Tests` 42 y `Jornada.Modules.Compliance.Tests` 503.
- `RetentionWritesTests`, `RetentionReadsTests` y `RetentionInventoryTests` por clase: 20, en verde; las 20 mutaciones corrieron sobre `RetentionWritesTests` y `RetentionReadsTests`.
- La suite entera de `tests/Jornada.IntegrationTests` con el *runner* de xUnit y detección de pruebas largas (`./Jornada.IntegrationTests -longRunning 300`): 1467 en 70 minutos; ninguna falló ni pasó de 5 minutos.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 10 archivos C# tocados: sin cambios.
- `check_conventional_commits.py`, `check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py` y `check_expand_contract.py`: los cinco en OK.

### Cambios a docs propuestos (PR de documentación aparte)

- **06 §8:** los cuatro procedimientos de escritura con sus parámetros, sus comprobaciones y los errores 52002 (fuera de la operación) y 52003 (ya registrada); que el procedimiento exige el candado del tenant en su transacción y no lo toma.
- **11 TST-119 (j):** precisar que «otra operación» incluye una acción que la medida no ordena y una entrega real.

### Rollback

Revertir los commits de esta parte; no hay migraciones de EF. En una base ya desplegada quedan los cuatro procedimientos, sus certificados con sus usuarios y el `EXECUTE` del rol; con el código anterior nadie los llama. Como en §30, antes de desplegar el código anterior se quitan a mano, por cada uno: `DROP SIGNATURE`, `DROP USER` y `DROP CERTIFICATE` de su certificado, y luego `DROP PROCEDURE`. Revertir esta parte nunca amplía permisos: el rol nunca recibió nada sobre las tablas.

## 32. Supresión privilegiada: la bitácora de auditoría de la tubería (parte 33g-1d)

Cuarta rebanada de 33g-1 (§29, «El plan de 33g-1 en rebanadas»). En el *host* de retención, la bitácora de auditoría de la tubería de datos personales ya no pasa por los contextos de los módulos: el rol `jornada_retention_role` no puede usarlos. Tres procedimientos firmados de `retention` hacen ese trabajo, en la transacción de la operación (06 §8, escrituras de la tubería; TST-119 (k)):

- uno bloquea y lee la cabeza del tenant (`integ.AuditChainHead`);
- otro la avanza a la entrada siguiente;
- el tercero escribe esa entrada con su red.

El hash de `jornada-audit/v1` sigue en C#. Los procedimientos solo aceptan la entrada que sigue a la cabeza.

Con un inicio de sesión real del rol, la tubería termina ya una operación completa: sus lecturas, sus escrituras y su bitácora. Una operación que falla después de su entrada se revierte entera.

La composición del *host* de retención registra esto, y solo ella. Ese *host* sigue deshabilitado: ningún *host* desplegado la llama y no se habilita ninguna purga real (ADR-IMP-015, punto 3).

El PR lleva también los dos MINOR de la revisión de #519.

### Qué construye 33g-1d

| Pieza | Archivos | Qué hace |
|---|---|---|
| Tres procedimientos | `db/retention/usp_LockAuditChainHead.sql`, `usp_AdvanceAuditChainHead.sql`, `usp_RecordAuditEntry.sql` (nuevos) | Los tres cotejan el contexto (52000) y sus parámetros (52001), como los anteriores. Fuera de una transacción dan 52002: sin ella, el candado de la cabeza no duraría. Los tres leen la cabeza con `UPDLOCK, ROWLOCK, HOLDLOCK`; `HOLDLOCK` bloquea también la llave mientras no existe. `usp_LockAuditChainHead` devuelve la posición, el hash y el instante de la cabeza, o nada antes de la primera entrada. `usp_AdvanceAuditChainHead` mueve la cabeza solo a la entrada que la sigue: la posición siguiente, el hash anterior igual al de la cabeza y un instante que no retrocede. La primera entrada crea la cabeza con la posición 1, y su hash anterior debe ser la génesis del tenant: SHA-256 de `jornada-audit/v1\|genesis\|<tenant>`, calculada en T-SQL. `usp_RecordAuditEntry` solo escribe la entrada a la que la cabeza acaba de avanzar (misma posición, mismo hash, mismo instante). Su hash anterior debe ser la génesis, o el hash de la entrada anterior si la retención no la ha borrado. La red va completa con su compromiso, o no va. El procedimiento devuelve el id de la entrada. |
| Inventario | `db/retention/inventory.json`, tabla de ADR-IMP-015 | Tres filas y tres certificados nuevos, `PerDeployment`, uno por procedimiento, cada uno con permisos efectivos distintos (punto 4 del ADR). Lectura de la cabeza: `SELECT` de sus columnas. Avance: lo mismo, más `INSERT` y `UPDATE (LastSeq, LastEntryHash, UpdatedAtUtc)`. Entrada: `SELECT` de la cabeza y de `TenantId, Seq, EntryHash` de la bitácora, más `INSERT` en `AuditEntry` y en `AuditEntryNetwork`. El rol no recibe nada sobre esas tablas. |
| La cabeza, en Integrity | `Ledger/AuditChainHeads.cs` y `Ledger/SignedAuditChainHeadReader.cs` (nuevos), `Ledger/AuditChain.cs`, `IntegrityModule.cs` | La cadena bloquea y mueve la cabeza a través de `IAuditChainHeads`. `ContextAuditChainHeads` lo hace con el contexto del módulo, como antes, en todos los *hosts*. `SignedAuditChainHeadReader` llama a los dos procedimientos de la cabeza. `IntegrityModule.AddIntegrityRetentionHost` (pública y nueva) hace el reemplazo. La cadena canonicaliza, calcula el hash y entrega el recibo igual que antes. |
| La entrada, en Compliance | `Auditing/AuditEntryWrites.cs` y `Retention/SignedRetentionReader.Audit.cs` (nuevos), `Auditing/AuditTrail.cs`, `ComplianceModule.cs` | `AuditTrail` escribe la entrada y su red a través de `IAuditEntryWrites`. `ContextAuditEntryWrites` lo hace con el contexto, como antes, y no deja filas seguidas. La versión firmada escribe las dos en una sola llamada. `AddComplianceRetentionHost` la registra. |
| Composición del *host* | `Jornada.Worker/RetentionHost.cs` | `AddRetentionReads` agrega `AddIntegrityRetentionHost`. `WorkerHost` no la llama. |

### Los dos MINOR de la revisión de #519

- **Hilo 5041384277, el tenant en las comprobaciones** (commit `6941a4ff`). Los casos «de B, para A» de `RetentionWritesTests` usaban ids que no existían. Ahora B tiene filas reales: una solicitud respondida con su resolución y una corrida en `Running`. Los cuatro `usp_Record*` se llaman con sus ids, con el tenant y el contexto de A. Cada uno da 52002, y B no gana ninguna fila. Las llamadas corren con RLS encendida y apagada, así que el filtro `TenantId = @TenantId` de las consultas de validación queda probado por sí solo. Los casos de ids desconocidos siguen como «una solicitud desconocida» y «una corrida desconocida».
- **Hilo 5041388669, comparaciones binarias** (commit `a62d88af`). Los cuatro `usp_Record*` comparan la categoría, la medida y la acción con `COLLATE Latin1_General_100_BIN2`:
  - los `IN` de `usp_RecordRunSummary` y `usp_RecordRunPurgeLog`;
  - los filtros `d.category = @DataCategory` y `@resolved <> @Measure` de los dos de ARCO;
  - la comprobación de la acción.

  Una grafía en minúsculas da el 52002 estable, nunca un 547 ni una fila. Hay un caso en minúsculas por procedimiento.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Tres procedimientos y no uno.** La cabeza es de Integrity y la entrada es de Compliance. Cada módulo llama al suyo, y la regla de que un módulo no ve las tablas de otro se mantiene. Además, la lectura de la cabeza no necesita escribir. Con un solo procedimiento, cada parte tendría los permisos de las otras.
- `SUPUESTO:` **La entrada repite la comprobación de la cabeza.** Si `usp_RecordAuditEntry` confiara en el avance, cualquiera que pudiera ejecutarlo escribiría una entrada que no está en la cadena. Al exigir que la cabeza ya apunte a esa posición, hash e instante, la cabeza y la bitácora no pueden divergir. Al exigir también que el hash anterior sea el de la entrada previa, una cabeza movida fuera de la cadena tampoco cuela una entrada.
- `SUPUESTO:` **La génesis se comprueba en T-SQL.** Es un SHA-256 de un texto fijo con el tenant en minúsculas (`AuditV1.Genesis`). Sin esa comprobación, la primera entrada podría empezar otra cadena. El resto del hash, la forma canónica de `jornada-audit/v1`, no se recalcula en SQL, por la misma razón que en §31.
- `SUPUESTO:` **52002 para toda entrada que no sigue a la cabeza.** Cubre otra posición, otro hash anterior, otra génesis, un instante anterior, una red incompleta y la falta de transacción. La cadena en C# nunca los provoca, porque lee la cabeza bajo el mismo candado.
- `SUPUESTO:` **`AuditEntryNetwork` se inserta por el procedimiento.** La concesión directa transitoria del rol sobre esa tabla (`SELECT`, `UPDATE`, `DELETE`, para la supresión de 33g-1e y 33g-1f) no incluye `INSERT`, y no se amplía.
- `SUPUESTO:` **`UPDLOCK` dentro del procedimiento firmado solo necesita `SELECT`.** Las pruebas de carrera con el inicio de sesión real lo confirman.

### `PREGUNTA ABIERTA`

Ninguna nueva.

### Pruebas

`tests/Jornada.IntegrationTests/RetentionAuditTests.cs` (nuevo, `[Trait("TST", "TST-119")]`, 4 casos), con los permisos que da el DbMigrator:

- **Acceso directo:** el rol, con el contexto de su tenant, no lee, no crea ni mueve la cabeza, y no inserta en `AuditEntry` ni en `AuditEntryNetwork` (229). Otra identidad de la aplicación no ejecuta los tres procedimientos (229).
- **TST-119 (k), la cadena:** se rechazan:
  - las llamadas fuera de una transacción, sin contexto, con el tenant de B o con un parámetro nulo;
  - una primera entrada en la posición 2 o con la génesis de B;
  - una entrada sin su cabeza, o con otro hash o instante que la cabeza;
  - una red sin su compromiso, o un compromiso sin su red;
  - una posición saltada, otro hash anterior, un instante anterior o una segunda primera entrada;
  - una entrada cuyo hash anterior no es el de la entrada previa, cuando el dueño movió la cabeza.

  Revertida, la operación no deja nada. Confirmada, la entrada lleva su red, y la cabeza avanza.
- **TST-119 (k), acceso cruzado:** la cabeza de B existe. Con el tenant y el contexto de A, con RLS encendida y apagada, la lectura no la ve, el avance no la sigue y la entrada de B no es cabeza de A. Nada de B cambia.
- **TST-119 (k), carreras:** cien operaciones simultáneas de dos tenants con un inicio de sesión real del rol, por la composición del *host* de retención, con *read committed snapshot*. La mitad lleva IP. Cada tenant tiene posiciones continuas del 1 al 50, instantes que crecen y 25 redes, y su bitácora se verifica con `AuditChainVerifier` contra su cabeza.
- `RetentionWritesTests`, la tubería en el *host* de retención: con el inicio de sesión real del rol, una expiración y un simulacro ARCO terminan. Una expiración que falla después de su entrada no deja nada: ni bitácora, ni resumen, ni entrada, ni avance de la cabeza. La siguiente vuelve a tomar esa posición. La bitácora entera se verifica.
- `RetentionReadsTests`: el inventario tiene 13 procedimientos. El usuario de cada certificado tiene exactamente sus columnas y sus operaciones.
- `HostsSmokeTests` (Api.Tests): el Worker registra la cabeza y la entrada del contexto; con `RetentionHost.AddRetentionReads`, las firmadas.

**Mutaciones** (cada una revertida; la clase falla con el cambio y pasa sin él):

1. `usp_RecordArcoCommandRun` sin `TenantId = @TenantId` en sus consultas de validación: falla 1 (SEC-002 de #519, con RLS apagada).
2. `usp_RecordArcoPurgeLog`, lo mismo: falla 1.
3. `usp_RecordRunPurgeLog`, lo mismo: falla 1.
4. `usp_RecordRunSummary`, lo mismo: falla 1.
5. `usp_RecordRunSummary` sin el `COLLATE` de la categoría y la medida: falla 1 (D28 de la corrida, el caso en minúsculas).
6. `usp_LockAuditChainHead` sin exigir la transacción: falla 1.
7. `usp_LockAuditChainHead` sin filtrar la cabeza por `@TenantId`: falla 1 (acceso cruzado, con RLS apagada).
8. `usp_AdvanceAuditChainHead` sin exigir la transacción: falla 1.
9. `usp_AdvanceAuditChainHead` sin filtrar la cabeza por `@TenantId`: falla 1 (acceso cruzado).
10. `usp_AdvanceAuditChainHead` sin comprobar la génesis: falla 1.
11. `usp_AdvanceAuditChainHead` sin exigir la posición 1 en la primera entrada: falla 1.
12. `usp_AdvanceAuditChainHead` sin exigir la posición siguiente: falla 1.
13. `usp_AdvanceAuditChainHead` sin comparar el hash anterior: falla 1.
14. `usp_AdvanceAuditChainHead` sin impedir un instante anterior: falla 1.
15. `usp_RecordAuditEntry` sin exigir la transacción: falla 1.
16. `usp_RecordAuditEntry` sin comprobar la cabeza: falla 1.
17. `usp_RecordAuditEntry` sin comparar el hash de la cabeza: falla 1.
18. `usp_RecordAuditEntry` sin comparar el instante de la cabeza: falla 1.
19. `usp_RecordAuditEntry` sin la coherencia de la red: falla 1.
20. `usp_RecordAuditEntry` sin el enlace con la entrada anterior: falla 1.
21. `usp_RecordAuditEntry` sin filtrar la cabeza por `@TenantId`: falla 1 (acceso cruzado).
22. `AddIntegrityRetentionHost` sin el reemplazo: fallan 2 (las carreras y la tubería con el rol real), además de `HostsSmokeTests`.
23. `AddComplianceRetentionHost` sin el reemplazo de la entrada: fallan 2, además de `HostsSmokeTests`.

Las mutaciones 15 y 21 sobrevivieron en la primera pasada, porque otra comprobación rechazaba antes las mismas llamadas. El commit `3e2f4371` agrega los casos que aíslan cada comprobación, y con él ambas se detectan.

### Comandos y evidencia

Desde la raíz, con .NET 10 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias.
- `dotnet test --project tests/<proyecto> -c Release --no-build`: `Jornada.ArchitectureTests` 241, `Jornada.Api.Tests` 316, `Jornada.Repo.Tests` 42 y `Jornada.Modules.Compliance.Tests` 503.
- `RetentionAuditTests`, `RetentionWritesTests`, `RetentionReadsTests`, `AuditTrailTests`, `AuditChainTests` y `AuditLogEndpointTests` por clase: en verde. Las 23 mutaciones corrieron sobre `RetentionAuditTests` y `RetentionWritesTests`.
- La suite entera de `tests/Jornada.IntegrationTests` (`./Jornada.IntegrationTests -longRunning 300`): 1472 en 113 minutos, sin fallos; ninguna prueba pasó de 5 minutos.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 13 archivos C# tocados: sin cambios.
- `check_conventional_commits.py`, `check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py` y `check_expand_contract.py`: los cinco en OK.

### Cambios a docs propuestos (PR de documentación aparte)

- **06 §8:** agregar los tres procedimientos de la bitácora, con sus parámetros, sus comprobaciones (la entrada que sigue a la cabeza, la génesis, la red completa) y el 52002.
- **06 ENT-AuditChainHead:** fuera de la API, la cabeza también se mueve por `retention.usp_AdvanceAuditChainHead`.
- **11 TST-119 (k):** las carreras se prueban con un inicio de sesión real del rol, y la reversión incluye la cabeza.

### Rollback

Revertir los commits de esta parte. No hay migraciones de EF. En una base ya desplegada quedan los tres procedimientos, sus certificados con sus usuarios y el `EXECUTE` del rol; con el código anterior nadie los llama. Como en §30, antes de desplegar el código anterior se quitan a mano, uno por uno: `DROP SIGNATURE`, `DROP USER` y `DROP CERTIFICATE` del certificado, y luego `DROP PROCEDURE`. El `COLLATE` de los cuatro `usp_Record*` se revierte con su commit. Revertir esta parte nunca amplía permisos.

## 33. Supresión privilegiada: `Location` y `Network` de TimeTracking (parte 33g-1e)

Quinta rebanada de 33g-1 (§29, «El plan de 33g-1 en rebanadas»). TimeTracking registra los *handlers* de sus tres almacenes de `Location` y `Network` del inventario: `time.PunchLocation` (`Location`), `time.PunchNetwork` y `time.RejectedSubmission` (`Network`). Cada uno entrega su acceso por el contexto del módulo, como los demás de `time` (§16). Su supresión y su retención por plazo borran filas solo por un procedimiento firmado de `retention`, uno por almacén, cada uno con su certificado `PerDeployment` (ADR-IMP-015, punto 4):

- `retention.usp_SuppressPunchLocations`: las coordenadas de los marcajes (06 ENT-PunchLocation: `DELETE` de la fila a los 90 días de R-GEO o por la cancelación ARCO, D34, «salvo disputa, revisión abierta o legal hold»);
- `retention.usp_SuppressPunchNetworks`: la dirección y el *user-agent* de los marcajes web (06 ENT-PunchNetwork: `DELETE` al año de R-IP, o por la cancelación);
- `retention.usp_DeleteRejectedSubmissions`: los envíos rechazados (06 ENT-RejectedSubmission: R-IP, `DELETE` de retención de una tabla append-only, que exige `Jornada.PurgeMode`).

El marcaje nunca se toca: `time.Punch` conserva sus compromisos, el resultado de la geocerca, la distancia a 100 m y el municipio (append-only). Sin la sal, los compromisos ya no se pueden cotejar con nada.

**Corrección de la revisión 1 (resolución del dueño del 24-dic-2026 en el PR #522): la supresión falla cerrada.** La revisión encontró que, en una corrida, el procedimiento solo comprobaba que existiera en `Running`: el corte `@RecordedBefore` lo daba quien llama, sin acotar (`compl.RetentionRun` no guarda ningún corte). También, que un candado y una lista de ids del llamador no acreditan que se preguntó `IsHeld()`. Ninguna de las dos cosas se puede garantizar todavía en la frontera privilegiada: la base no tiene una política de retención verificable (`compl.RetentionPolicy` llega con BLK-F2-001; ningún `RegulatoryParameterSet` ni catálogo de políticas guarda R-GEO ni R-IP, y `RetainUntilUtc` se llena con un valor por defecto informativo en `PunchLocations.cs` y `PunchNetworks.cs`), y los procedimientos no evalúan los legal holds. Por eso:

- **Corrida (los tres procedimientos):** 52002 en las dos llamadas, la lista y el borrado, con cualquier corte, en cuanto la corrida resulta válida (del tenant, en `Running`). Los *handlers* fallan cerrados antes de llamar (`SignedSuppression.TermDeferred`), simulacro incluido.
- **Solicitud ARCO (ubicación y red):** la lista sigue igual (el titular lo lee el procedimiento; el simulacro la cuenta y pregunta `IsHeld()` por trabajador). El borrado (con `@PunchIds`) da 52002 después de autorizar la solicitud y antes de leer los ids. El *handler* falla cerrado después de listar y preguntar, antes de borrar (`SignedSuppression.SuppressionDeferred`), aun cuando no hay nada libre: un éxito real con cero filas registraría la medida como ejecutada.
- El código posterior a esos `THROW` (la selección por corte, el borrado y `Jornada.PurgeMode`) se queda para 33g-1e2 y BLK-F2-001 y hoy no se alcanza con un borrado. Los permisos del inventario y de ADR-IMP-015 no cambian: siguen siendo exactamente las columnas que el texto de cada procedimiento referencia.
- **Desde la parte 33g-1e2 (§34)** el borrado de una solicitud ARCO de ubicación y red ya no falla cerrado: el procedimiento evalúa los legal holds antes de borrar. La corrida sigue igual.
- **El inventario no acredita la supresión.** `PersonalDataStoreStatus` no tiene un valor para «acceso hecho, supresión pendiente»: `Handled` nombra el *handler* registrado (que entrega el acceso y simula), no una supresión terminada, igual que `compl.AuditEntryNetwork` desde 33i-1e-2a. El comentario de `PersonalDataInventory` lo dice. TST-119 (b) y (e) de supresión y TST-073 no se acreditan con esta parte.

No se habilita ninguna purga (y, desde la corrección de la revisión 1, ni siquiera los procedimientos borran): el *host* de retención sigue sin arrancar, `WorkerHost` no lo compone, y la concesión directa transitoria del rol sobre `time.PunchLocation` y `time.PunchNetwork` se queda hasta 33g-1f (ADR-IMP-015, punto 3). `Network` sigue fallando cerrado en la tubería por `compl.AuditEntryNetwork`, cuyo *handler* espera a 33g-1f.

### Qué construye 33g-1e

| Pieza | Archivos | Qué hace |
|---|---|---|
| Tres procedimientos | `db/retention/usp_SuppressPunchLocations.sql`, `usp_SuppressPunchNetworks.sql`, `usp_DeleteRejectedSubmissions.sql` (nuevos) | Cotejan sus parámetros (52001) y el contexto (52000), y exigen la transacción con el candado de los legal holds del tenant (52002), como los anteriores. **Fallan cerrados** (corrección de la revisión 1, arriba): toda corrida y todo borrado de una solicitud dan 52002. **Autorizan la operación** (06 §8, condición 1; TST-119 (e)): una corrida del tenant en `Running`, con su fecha de corte, o una solicitud ARCO del tenant respondida cuya resolución autorizada ordena una sola vez `Suppress` para la categoría del procedimiento (52002); el titular lo lee el procedimiento de la solicitud. Una medida ya registrada (el resumen de la corrida, o una ejecución real de la medida) da 52003 al borrar. Se llaman dos veces: sin ids devuelven los candidatos (la fila y su trabajador); con ids (`@PunchIds` o `@Ids`, un arreglo JSON) borran exactamente esas filas, que deben seguir siendo candidatas (si no, 52002 y no se borra nada). **Candidata** es una fila del tenant cuyo marcaje tiene su proyección (`time.PunchView`), sin disputa (`IsDisputed = 0`), sin corrección abierta (`OpenCorrectionId IS NULL`) y con estado vigente `Valid` o `Invalidated`; un estado desconocido también la conserva. La corrida filtra por `CapturedAtUtc` antes del corte; la solicitud, por el trabajador de la proyección. Un envío rechazado es candidato si se recibió antes del corte y nombra a un trabajador (`ClaimedEmployeeId`). Fijan `Jornada.PurgeMode = 'Retention'` solo mientras borran y lo limpian aunque falle. Las comparaciones de la categoría, la medida y los estados son binarias. Cada consulta filtra por `@TenantId`, además de la RLS. |
| Inventario | `db/retention/inventory.json`, tabla de ADR-IMP-015 | Tres filas y tres certificados nuevos, uno por procedimiento, cada uno con permisos efectivos distintos. Ubicación y red: `SELECT` de las columnas de la corrida, de la solicitud, de la resolución, de las ejecuciones ARCO y de la proyección que leen, `SELECT (TenantId, PunchId, CapturedAtUtc)` y `DELETE` de su tabla. Envíos rechazados: `SELECT` de la corrida, `SELECT (Id, TenantId, ReceivedAtUtc, ClaimedEmployeeId)` y `DELETE` de la tabla. El rol solo recibe `EXECUTE`. |
| La llamada, en TimeTracking | `Retention/SignedPunchSuppressionReader.cs` (nuevo) | Llama a los procedimientos en la transacción del comando en curso (`RetentionProcedureReader`), y falla fuera de un comando. No hay camino alterno por el contexto: en cualquier *host* que no sea el de retención, la identidad no tiene `EXECUTE` (229) y la tubería revierte. |
| Los *handlers* | `Retention/TimeTrackingSuppressionHandlers.cs` (nuevo), `Retention/TimeTrackingAccess.cs`, `TimeTrackingModule.cs` | `PunchLocationHandler`, `PunchNetworkHandler` y `RejectedSubmissionHandler`. La retención por plazo (`Delete` por antigüedad) falla cerrada antes de llamar a nada, simulacro incluido. La supresión de una solicitud pide los candidatos y pregunta `IsHeld()` una vez por trabajador (D28); el simulacro reporta `Deleted` (lo que borraría) y `HeldSkipped`, y la supresión real falla cerrada antes de borrar, sin acreditar nada. El bloqueo por plazo es de BLK-F2-001 y la disociación no aplica (06 §8 borra la fila entera): ambos fallan cerrados, como la selección por personas de una corrida. El acceso entrega las coordenadas descifradas (el texto que cubre el compromiso), la dirección como texto, el *user-agent* y las marcas; nunca una sal. Rectificar no aplica: es un dato técnico capturado (`CapturedTechnicalDatum`), o una bitácora de seguridad para los envíos rechazados (`SecurityAndIntegrity`). |
| Inventario de categorías | `Compliance/Retention/PersonalDataInventory.cs` | Los tres pares pasan de `HandlerPending 33g-1` a `Handled`. |

Sin migraciones de EF, endpoints, cambios al OpenAPI, tablas nuevas, paquetes ni referencias. `table-classes.json`, `PermissionScriptBuilder` y los `packages.lock.json` no cambian.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Tres almacenes en esta parte, no dos.** El plan dice «`Location` y `Network` de TimeTracking»; el inventario empareja `Network` con `time.PunchNetwork` y `time.RejectedSubmission`, y la nota los dejaba juntos en 33g-1 (§16). `Jornada.PurgeMode` solo decide algo en `time.RejectedSubmission` (append-only con borrado de retención); en las dos Suppressible se fija igual, por la condición 1 de 06 §8.
- **`IsHeld()` en C#, para el plan y el simulacro.** La tubería y los *handlers* preguntan `IsHeld()` por trabajador bajo el candado de los legal holds del tenant. La resolución del dueño (pregunta 111) dice que eso no basta para borrar: un principal que ejecuta el procedimiento y toma el candado podría omitir el filtro. Por eso el borrado falla cerrado hasta que el procedimiento evalúe la cobertura (33g-1e2).
- `SUPUESTO:` **Se pregunta sin los días del dato** (`dataDays: null`): cualquier periodo de un hold del trabajador conserva todas sus filas de la categoría. Falla cerrado, como las notificaciones y las invitaciones.
- `SUPUESTO:` **Disputa y revisión abierta se leen de `time.PunchView`**: `IsDisputed`, `OpenCorrectionId` y el estado vigente `UnderReview`. Un marcaje sin proyección no es candidato. La red sigue la regla de la ubicación, la más conservadora: 08 §4.10 dice para las dos «procede salvo disputa o legal hold», y 06 solo nombra la revisión abierta para la ubicación.
- `SUPUESTO:` **`RetainUntilUtc` es informativo** (lo confirma la resolución del dueño): se llena con un valor por defecto al capturar y no acota nada. El máximo corte autorizado debe salir de una fecha de corrida confiable y de la política vigente por tenant y categoría (06 §8), o de una autorización inmutable por medida que el rol no pueda fabricar. Como la base todavía no tiene esa política, la corrida falla cerrada (corrección de la revisión 1); nada en el procedimiento confía en el corte que da quien llama.
- `SUPUESTO:` **La cancelación ARCO de un envío rechazado no aplica** (`NotApplicable`, `SecurityAndIntegrity`): es una bitácora de seguridad (08 §4.10, las bitácoras de auditoría y seguridad), y borrarla borraría la evidencia de un intento contra el trabajador. El año de R-IP la borra. Por eso su procedimiento no tiene parámetro de solicitud.
- **Un envío rechazado sin trabajador no se borra** por ahora: ningún envío rechazado se borra (la corrida falla cerrada). La resolución del dueño (pregunta 110) aplica R-IP también a estos, con la regla conservadora de 06 ENT-ImportJob, en 33g-1e2.
- `SUPUESTO:` **El procedimiento lee las tablas de `compl` para autorizar** (06 §8, condición 1; TST-119 (e)): `Jornada.PurgeMode` sola no autoriza nada, y quien llama no le dice al procedimiento qué titular vale sin que lo coteje. El corte no lo puede cotejar todavía, y por eso la corrida falla cerrada.
- `SUPUESTO:` **El borrado vuelve a validar cada id.** La lista y el borrado son dos llamadas para que el *handler* pregunte `IsHeld()` en medio. El borrado no confía en quien llama: cada id debe seguir siendo candidato de la misma operación, y un id ajeno falla la llamada entera.

### `PREGUNTA ABIERTA`

110. **Los envíos rechazados sin trabajador.** Resuelta por el dueño el 24-dic-2026 (PR #522): R-IP también aplica; al vencer, se borran si se acredita que ningún hold puede cubrirlos, se omiten con un hold de alcance tenant, y se posponen con alerta si un hold más estrecho podría aplicar y su alcance no se puede resolver; nunca un `EmployeeId` inventado. Mientras se implementa (33g-1e2), falla cerrado: nada se borra.
111. **`IsHeld()` dentro o fuera del procedimiento.** Resuelta por el dueño el 24-dic-2026 (PR #522): el candado y la lista de ids del llamador no bastan; la cobertura se comprueba dentro del procedimiento de borrado, bajo el mismo candado y en la misma transacción, con semántica equivalente a `LegalHolds.Covers` y pruebas de paridad. Hasta 33g-1e2 el borrado falla cerrado.
112. **El corte máximo de una corrida.** Resuelta por el dueño el 24-dic-2026 (PR #522): debe derivarse de una fecha de corrida confiable y de la política vigente por tenant y categoría, o de una autorización inmutable por medida, y validarse en las dos llamadas (52002 si se excede). Sin una política verificable en la base, la corrida falla cerrada hasta BLK-F2-001.

### Pruebas

`tests/Jornada.IntegrationTests/RetentionSuppressionTests.cs` (nuevo, `[Trait("TST", "TST-119")]`, 8 casos), con los permisos que da el DbMigrator. Tras la corrección de la revisión 1:

- **Acceso directo:** el rol, con el contexto de su tenant, no lee `time.PunchView`, `time.RejectedSubmission`, `time.Punch`, `compl.RetentionRun` ni `compl.ArcoResolution`, no borra un envío rechazado ni un marcaje, ni inserta una ubicación (229). La identidad de la API no ejecuta los tres procedimientos (229).
- **TST-119 (e):** sin tenant, sin corte o con corrida y solicitud a la vez (52001); sin contexto o con el de B (52000); sin el candado o fuera de una transacción (52002); una corrida que no existe o terminó; una solicitud que no existe, que no ordena `Suppress`, con la categoría o la medida en minúsculas, o con `Location` dos veces (52002); una ejecución real ya registrada (52003). Toda corrida válida, con su medida registrada o no, y todo borrado de una solicitud: 52002. El procedimiento de los envíos rechazados no acepta una solicitud.
- **D34, la corrida falla cerrada:** llamados directamente por el rol, en la transacción y con el candado (sin *handler* ni `IsHeld()` antes), los tres procedimientos dan 52002 al listar y al borrar con el corte de los casos, con uno generoso y con `9999-12-31`; no se borra nada, ni de A ni de B. Con `Jornada.PurgeMode` fijado a mano, el rol sigue sin borrar un envío rechazado.
- **D56, la cancelación:** la lista trae todos los marcajes libres de Ana, de cualquier fecha. Borrar uno libre de Ana, o uno de Bruno, llamando directamente con el candado: 52002. Registrada la ejecución real de `Location`, borrar da 52003; la red, su propia medida, da 52002. No se borra nada.
- **SEC-002:** B tiene filas reales, una corrida y una solicitud. Con el tenant y el contexto de A, con RLS encendida y apagada, la corrida y la solicitud de B dan 52002, la lista de una solicitud de A no trae nada de B y un id de B da 52002. Nada de B cambia.
- **La tubería en el *host* de retención**, con un inicio de sesión real del rol y TimeTracking registrado: la corrida de `Location` y de `Network`, real o simulada, falla cerrada. El simulacro de la cancelación de Ana, con sus tres marcajes libres presentes, cuenta (3, 0) y no cambia nada; el de Bruno, retenido, cuenta (0, 1). La cancelación real de Ana falla cerrada: sin bitácora de purga, sin ejecución real registrada, con el resumen de la corrida intacto; solo los dos simulacros llegan a la bitácora de auditoría, que se verifica con `AuditChainVerifier`. (Esto sustituye el simulacro que corría cuando ya no quedaba nada libre: MINOR de la revisión 1.)
- **Los *handlers* de `Network`**, llamados como la tubería, con el candado, en la transacción y con el inicio de sesión real: la corrida falla cerrada en los dos antes de llamar; el simulacro de la red de una solicitud de Bruno pregunta `IsHeld()` una vez y lo reporta retenido; la supresión real falla cerrada sin borrar. Fuera de un comando no llegan al procedimiento.
- **PRV-018, el acceso:** las coordenadas descifradas, la dirección como texto y el *user-agent* de los marcajes de Ana y sus envíos rechazados; nunca una sal ni algo de Bruno.
- `RetentionReadsTests`: el inventario tiene 16 procedimientos, y su base incluye TimeTracking para que el DbMigrator los firme todos.
- `ArcoAccessExportTests`: el paquete con `Location` y el de la bitácora con `Network` ya están completos; los almacenes de `time` se entregan vacíos.
- `TimeTrackingHandlersTests`: trece pares, sus rectificaciones, la supresión que no lee nada fuera de un comando y la cancelación que no aplica a los envíos rechazados. `PersonalDataInventoryTests` y `PersonalDataInventoryGateTests`: los tres pares, `Handled`.

**Mutaciones** (cada una revertida; la clase falla con el cambio y pasa sin él):

1. `usp_SuppressPunchLocations` sin el filtro `TenantId = @TenantId` de los candidatos: falla 1 (SEC-002, con RLS apagada).
2. `SignedSuppression` sin omitir lo retenido: fallan 2 (la tubería, que lo rechaza por contrato, y los *handlers* de `Network`).
3. `usp_SuppressPunchLocations` sin `IsDisputed = 0`: fallan 3.
4. `usp_SuppressPunchLocations` sin el `COLLATE` de la categoría de la resolución: falla 1 (la categoría en minúsculas).

Las mutaciones 1 a 3 corrieron sobre el diseño anterior a la corrección de la revisión 1. **Mutaciones de la corrección** (cada una revertida):

5. Los tres procedimientos sin el `THROW 52002` de la corrida: fallan 2 (la corrida que falla cerrada y la de los parámetros).
6. Ubicación y red sin el `THROW 52002` del borrado de una solicitud: fallan 2 (la cancelación y la de los parámetros).
7. `SignedSuppression` sin fallar cerrado en la supresión real (`if (!dryRun)`): fallan 2 (la tubería y los *handlers* de `Network`).

### Comandos y evidencia

Desde la raíz, con .NET 10 y Docker:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias.
- `dotnet test --project tests/<proyecto> -c Release --no-build`: `Jornada.ArchitectureTests` 241, `Jornada.Api.Tests` 316, `Jornada.Repo.Tests` 42, `Jornada.Modules.Compliance.Tests` 503 y `Jornada.Modules.TimeTracking.Tests` 539.
- `RetentionSuppressionTests` y `RetentionReadsTests` por clase: en verde. Las cuatro mutaciones corrieron sobre `RetentionSuppressionTests`.
- La suite entera de `tests/Jornada.IntegrationTests` (`./Jornada.IntegrationTests -longRunning 300`): 1480 en 43 minutos, 2 fallos, los dos de `ArcoAccessExportTests` que esperaban `Location` y `Network` de `time` pendientes (`complete: false`). Corregidos (el paquete ahora está completo y esos almacenes se entregan vacíos), la clase corrió entera en verde (38).
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 13 archivos C# tocados: sin cambios.
- `check_conventional_commits.py`, `check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py` y `check_expand_contract.py`: los cinco en OK.

Corrección de la revisión 1 (24-dic-2026):

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias. `dotnet format` (`whitespace`, `style` y `analyzers`) `--verify-no-changes --include` con los archivos C# tocados: sin cambios.
- `Jornada.Modules.TimeTracking.Tests` 539, `Jornada.ArchitectureTests` 241, `Jornada.Modules.Compliance.Tests` 503, `Jornada.Api.Tests` 316 y `Jornada.Repo.Tests` 42: en verde.
- Por clase: `RetentionSuppressionTests` 8, `RetentionReadsTests` 4, `RetentionWritesTests` 6, `RetentionAuditTests` 4, `ArcoAccessExportTests` 38 y `PunchAttemptTests` 2: en verde. Las mutaciones 5 a 7 corrieron sobre `RetentionSuppressionTests`.
- Los cinco gates de `tools/`: en OK.

### Cambios a docs propuestos (PR de documentación aparte)

- **06 §8:** agregar los tres procedimientos de supresión de `time`, con sus parámetros, la autorización de la operación, la definición de candidato, las dos llamadas y sus errores; que fallan cerrados hasta la política verificable (BLK-F2-001) y la evaluación de los legal holds en el procedimiento (33g-1e2), y la regla resuelta de las preguntas 110, 111 y 112.
- **06 ENT-PunchNetwork:** la supresión omite también la revisión abierta, como la ubicación.
- **06 ENT-RejectedSubmission:** R-IP aplica también a los envíos sin trabajador, con la regla conservadora de la pregunta 110; la cancelación ARCO no aplica.

### Rollback

Revertir los commits de esta parte. No hay migraciones de EF. En una base ya desplegada quedan los tres procedimientos, sus certificados con sus usuarios y el `EXECUTE` del rol; con el código anterior nadie los llama. Como en §30, antes de desplegar el código anterior se quitan a mano, uno por uno: `DROP SIGNATURE`, `DROP USER` y `DROP CERTIFICATE` del certificado, y luego `DROP PROCEDURE`. Revertir esta parte nunca amplía permisos.

## 34. Supresión privilegiada: los legal holds dentro de los procedimientos de borrado de `time` (parte 33g-1e2)

Seguimiento de la revisión 1 de #522 (§33, «Corrección de la revisión 1») y de la recomendación técnica delegada del 24-dic-2026 sobre las preguntas 110 y 111. `retention.usp_SuppressPunchLocations` y `retention.usp_SuppressPunchNetworks` ya no confían en la lista de ids de quien llama: antes de cada `DELETE`, en la misma transacción y bajo el mismo candado `compl.LegalHold/<tenant>`, evalúan la cobertura de los legal holds de los candidatos con la semántica de `LegalHolds.Covers` y `dataDays: null`. Un id de un trabajador retenido da 52002 y la llamada entera se revierte. Con eso se habilita el borrado de una solicitud ARCO de ubicación y red: los *handlers* siguen preguntando `IsHeld()` por trabajador para el plan, y borran lo libre por el procedimiento.

Lo que **no** cambia:

- **La corrida sigue fallando cerrada** (pregunta 112): 52002 en las dos llamadas de los tres procedimientos, y los *handlers* lanzan antes de llamar (`SignedSuppression.TermDeferred`). Ningún borrado por antigüedad se habilita. La evaluación de los holds se escribió sobre los candidatos, no sobre la operación, para que la corrida la use igual cuando BLK-F2-001 la habilite.
- **Los envíos rechazados** (`retention.usp_DeleteRejectedSubmissions`) no cambian: solo se borran por antigüedad, así que todo queda diferido (abajo, «La pregunta 110»).
- `Network` sigue fallando cerrado en la tubería por `compl.AuditEntryNetwork`, cuyo *handler* espera a 33g-1f; el borrado de la red se ejerce por el *handler* y por el procedimiento, no por la tubería.
- No se habilita ninguna purga real: el *host* de retención sigue sin arrancar, `WorkerHost` no lo compone y la concesión directa transitoria del rol sobre `time.PunchLocation` y `time.PunchNetwork` se queda hasta 33g-1f (ADR-IMP-015, punto 3).

### Qué construye 33g-1e2

| Pieza | Archivos | Qué hace |
|---|---|---|
| Evaluación de los holds | `db/retention/usp_SuppressPunchLocations.sql`, `usp_SuppressPunchNetworks.sql` | Quitan el `THROW 52002` del borrado de una solicitud. Después de validar que cada id elegido es candidato, calculan `@holds` (los holds del tenant en vigor para la categoría) y `@held` (los trabajadores de los candidatos que alguno alcanza, o que Organization no conoce), y si un id elegido es de un trabajador de `@held` dan 52002 sin borrar. Fijan `SET TRANSACTION ISOLATION LEVEL READ COMMITTED` al entrar: aunque quien llama abra su transacción en `SNAPSHOT`, cada lectura ve lo confirmado al empezar la instrucción (un hold colocado o un marcaje disputado antes del borrado nunca quedan fuera). |
| Inventario | `db/retention/inventory.json`, tabla de ADR-IMP-015 | Los certificados `retention_sign_location_delete` y `retention_sign_network_delete` reciben, cada uno, `SELECT` de las columnas que la evaluación lee: `compl.LegalHold` (`Id`, `TenantId`, `ScopeType`, `ScopeId`, `PeriodFrom`, `PeriodTo`, `Status`), `compl.LegalHoldCategory` (`TenantId`, `LegalHoldId`, `DataCategory`), `org.Employee` (`Id`, `TenantId`), `org.Employment` (`TenantId`, `EmployeeId`, `EmployerId`, `HireDate`, `TerminationDate`) y `org.EmployeeAssignment` (`TenantId`, `EmployeeId`, `WorkSiteId`, `ValidFrom`, `ValidTo`). Ni `PlacedAtUtc` ni `PlacedByUserId` (abajo). El ámbito de confianza dice que evalúan los legal holds de los candidatos antes de borrar. El rol sigue recibiendo solo `EXECUTE`. |
| Los *handlers* | `Retention/TimeTrackingSuppressionHandlers.cs`, `SignedPunchSuppressionReader.cs` (comentarios), `Compliance/Retention/PersonalDataInventory.cs` (comentario) | `SignedSuppression.RunAsync`: en una supresión real con filas libres llama a `DeleteAsync` con esas filas; con ninguna libre no llama. Se quita `SuppressionDeferred`. El simulacro no cambia. Si el procedimiento rechaza la llamada, la `SqlException` (52002) llega a la tubería, que revierte la operación. |

Sin migraciones de EF, endpoints, cambios al OpenAPI, tablas nuevas, paquetes ni referencias. `table-classes.json`, `PermissionScriptBuilder` y los `packages.lock.json` no cambian.

### La regla, cotejada con el C#

La resolución pide «semántica equivalente a `LegalHolds.Covers` con `dataDays: null`». Se cotejó con el código (`LegalHolds.Covers`, `LegalHoldVerdicts.Evaluate`, `LegalHoldQueries`, `LegalHoldFilter`, `usp_ListLegalHolds`, `usp_GetHoldPlacements`), no con un resumen:

- **En vigor:** el hold no está levantado (`Status <> 'Released'`, binario, el mismo filtro de `usp_ListLegalHolds`). Un estado desconocido cuenta como en vigor (`LegalHoldAnomaly.StatusUnknown`). No se compara `PlacedAtUtc`: `LegalHoldVerdicts` evalúa en `max(ahora, la colocación más reciente leída)`, así que todo hold no levantado que lee ya está en vigor. Por eso el certificado no recibe esa columna.
- **Categoría:** el hold nombra la categoría del procedimiento, o no nombra ninguna (`HoldWithoutCategories`), o nombra una desconocida (`CategoryUnknown`); las dos últimas cubren todas las categorías. Las comparaciones son binarias, como el `Ordinal` del C#. La lista de categorías conocidas repite los nombres de `DataCategory`, y una prueba la compara con el `enum`.
- **Periodo:** no vacío (`PeriodTo >= PeriodFrom` cuando hay los dos). Con `dataDays: null` cualquier periodo no vacío alcanza al dato.
- **Alcance:** `Employee`, si `ScopeId` es el trabajador. `WorkSite`: si el trabajador no tiene ninguna adscripción no vacía (`ValidTo` nulo o mayor que `ValidFrom`), o si tuvo una en ese centro que cruza el periodo (`ValidTo` exclusivo, como el `ValidTo?.PlusDays(-1)` del C#). `Employer`: igual con sus relaciones laborales (`TerminationDate` inclusivo). `Tenant`, o un tipo desconocido: siempre (`ScopeTypeUnknown`; `Tenant` no mira `ScopeId`, como el C#).
- **Titular desconocido:** un trabajador que no está en `org.Employee` del tenant queda retenido aunque no haya ningún hold (`LegalHoldVerdict.Unresolved`).
- **Falla de evaluación:** en C#, `LegalHoldFilter` retiene (`Unevaluated`); en SQL, un error en la evaluación (por ejemplo, un permiso que falta) falla la llamada, que se revierte entera.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La evaluación va en línea en cada procedimiento, no en un objeto compartido.** `retention` es de `jornada_retention_owner`. Una función en `retention` quedaría en la cadena de propiedad del procedimiento, pero sus lecturas de `compl` y de `org` la rompen (otro dueño). Los permisos de un certificado valen solo dentro del módulo firmado, no en los módulos que este llama. Así, la función tendría que firmarse o contrafirmarse por su cuenta. Eso es un tipo de objeto nuevo para el paso de firma y de verificación del DbMigrator, filas nuevas en el inventario y un certificado cuyos permisos sumarían los de todos sus consumidores. En línea, cada firma sigue aportando solo los permisos de su procedimiento (ADR-IMP-015, punto 4) y el inventario no cambia de forma. Contra la divergencia entre los dos textos: la prueba de paridad corre sobre los dos procedimientos, y otra prueba compara su lista de categorías con `DataCategory`.
- `SUPUESTO:` **Se evalúa por trabajador, con `dataDays: null`**, como preguntan los *handlers* (SUPUESTO de 33g-1e): cualquier periodo de un hold del trabajador retiene todas sus filas de la categoría. Para la corrida (BLK-F2-001) el C# podría preguntar con los días de cada fila; la resolución de la pregunta 114 lo pide para BLK-F2-001 y mantiene `dataDays: null` aquí y para ARCO.
- `SUPUESTO:` **El nivel de aislamiento lo fija el procedimiento.** Quien llama puede abrir su transacción en `SNAPSHOT`, y entonces una lectura vería la base de antes de un hold colocado entre la lista y el borrado. `SET TRANSACTION ISOLATION LEVEL READ COMMITTED` (con `READ_COMMITTED_SNAPSHOT` de la base) hace que cada instrucción vea lo confirmado al empezar, y se restablece al volver. Se probó también `READCOMMITTEDLOCK` en las lecturas de los holds: la mutación mostró que las dos cosas se cubrían una a la otra, así que se quitó la pista y quedó el nivel, que además cubre la lectura de los candidatos.
- `SUPUESTO:` **Una supresión real sin nada libre no llama al borrado y se registra como ejecutada** con lo retenido (`HeldSkipped`). La corrección de la revisión 1 lo impedía porque nada verificaba los holds en la frontera privilegiada; ahora no se borra nada y lo retenido se conserva. La medida queda ejecutada y no se repite (pregunta 17 de §5), así que lo retenido no se suprime al levantarse el hold por esta misma medida (pregunta 113, resuelta así: una sola ejecución).
- `SUPUESTO:` **El *handler* no coteja el conteo del borrado.** El procedimiento borra cada id que recibe o ninguno (valida que todos sean candidatos y comprueba que no quede ninguno antes de responder). Un cotejo en C# no tendría prueba que lo hiciera fallar.

### La pregunta 110 (envíos rechazados sin trabajador): diferida con BLK-F2-001

La regla del dueño (24-dic-2026) se registra tal cual, para implementarla con la corrida:

- R-IP (un año) aplica también al envío sin trabajador (`ClaimedEmployeeId` nulo), y al que reclama un id desconocido o inexistente: el id reclamado no es una identidad verificada.
- Al vencer, **se borra** si se acredita que ningún hold en vigor puede cubrir `Network` de ese envío.
- **Se omite** (`HeldSkipped`, sin referencia de titular) si hay un hold en vigor de alcance `Tenant` que cubre `Network` (o sin categorías, o con una desconocida).
- **Se pospone** si hay un hold en vigor más estrecho (`Employee`, `WorkSite`, `Employer` o un tipo desconocido) que podría cubrirlo y cuyo alcance no se puede resolver sin un trabajador verificado. Se pospone con un código de motivo sin datos personales (p. ej. `scope_unresolved`), con recuento verificable y alerta para revisión operativa, y se reintenta en la corrida siguiente. Nunca se inventa un `EmployeeId` ni se pasa un GUID ficticio por `PersonalDataSubject`, que exige persona o usuario: hace falta un camino explícito de alcance desconocido.
- Un hold de otra categoría no bloquea. Si sus categorías o su cobertura no se pueden determinar, falla cerrado. No hay clase de retención perpetua, ni efecto sobre `time.Punch` ni sobre la cancelación ARCO.

**Por qué no se implementa aquí:** un envío rechazado solo se borra por antigüedad, en una corrida, y la corrida falla cerrada en el procedimiento y en el *handler* hasta que BLK-F2-001 dé una política verificable (pregunta 112). La clasificación en SQL y el resultado en C# no se podrían ejercer sin habilitar el borrado por antigüedad: serían código muerto. Quedan para BLK-F2-001, junto con sus pruebas: borrar sin hold, omitir con uno de tenant y posponer con uno más estrecho, con el motivo y el recuento. Mientras tanto, nada se borra.

### Preguntas 113 y 114 (resueltas por el dueño el 24-dic-2026 en el PR #523)

113. **Volver a ejecutar una medida ARCO cuando termina la excepción.** Resuelta: **una sola ejecución por solicitud, medida y categoría; sin número de intento.** Se conserva lo que hace este PR (pregunta 17 de §5; 06 §8 y TST-119 (j)): un reenvío de la misma ejecución responde `AlreadyDone` con los mismos conteos y el mismo digest, también después de `Effected`; un intento cuya transacción revierte sí se reintenta, porque no hay ejecución consumada. Levantar un hold o resolver una disputa no autoriza por sí solo otra cancelación ARCO (la orden la emite el responsable, D56, 08 §4.10). Agregar `AttemptNumber` al UQ de `ArcoCommandRun` permitiría repetir una resolución vieja sobre datos nuevos y rompería `FindExecutionAsync`, los procedimientos de escritura y de supresión y las repeticiones; una continuación dentro del mismo folio sería una evolución normativa aparte, validada con los responsables de privacidad. La restauración PITR (PRV-026) nunca es un mecanismo de nueva supresión.
114. **Los días del dato en la corrida.** Resuelta: **para BLK-F2-001, evaluar los días de cada dato cuando su fecha y su alcance se puedan determinar; `dataDays: null` queda como respaldo que falla cerrado, no como regla permanente.** En esta parte, y para ARCO, se mantiene `dataDays: null` por trabajador mientras no haya definición, proyección y pruebas equivalentes en las dos fronteras (C# y SQL).

### Pendientes que deja la resolución de las preguntas 113 y 114 (ninguno bloquea esta parte)

- **Ejecución terminada no es supresión total.** Si todo estaba retenido, o solo se borró lo libre, la respuesta al titular y la evidencia dicen qué quedó excluido y por qué. `AlreadyDone`, `ItemCount = 0` o `HeldCount = 0` no son constancia de que todos los datos desaparecieron: los marcajes en disputa, en revisión o con una corrección abierta se excluyen al elegir los candidatos en SQL, antes del filtro de los holds, y no cuentan en `HeldCount`. Hace falta evidencia diferenciada de esos motivos y alcances, sin datos personales en los logs, **antes de acreditar la efectividad en 33h y TST-098**. Esta parte no la acredita.
- **El fin de la excepción deja un pendiente operativo.** Al levantarse el hold o terminar la disputa, el responsable tiene un pendiente que puede evaluar; si la cancelación sigue procediendo antes del plazo, se documenta una instrucción nueva, autorizada y vinculada al folio anterior, sin obligar al titular a empezar de cero y sin modificar la resolución ni los eventos anteriores. Para 33h.
- **BLK-F2-001, los días de cada dato.** La especificación fija el día o el intervalo de **cada** dato con una fuente confiable y la zona histórica aplicable (no la hora que reclama el dispositivo, ni la zona actual de una adscripción, ni una conversión de UTC a fecha sin contrato), separado del instante confiable (`CapturedAtUtc`/`ReceivedAtUtc`) y del corte autorizado (pregunta 112); si la evidencia se refiere a un día de jornada distinto del de su recepción, el día protegido no se pierde. Sin proyección, adscripción, fecha confiable o zona, se conserva con motivo y alerta verificables; un envío rechazado sin trabajador sigue la pregunta 110. El C# agrupa por trabajador **y** por intervalo real; SQL vuelve a validar por fila bajo el mismo candado y la misma transacción, sin confiar en fechas ni ids del llamador.
- **Pruebas de continuación** (de la resolución; cubiertas aquí solo en parte):
  - (a) un reenvío, también concurrente y tras levantar el hold, da el mismo digest sin otra escritura. Aquí: la repetición con el mismo `OutputSha256`; lo concurrente y tras levantar el hold quedan para 33h.
  - (b) un intento fallido que revierte se reintenta. Aquí: los ids mezclados que revierten todo; el reintento por la tubería, para 33h.
  - (c) todo retenido, parcial y bloqueo por disputa o revisión: la salida y la efectividad no afirman un borrado total. Para 33h.
  - (d) un hold por periodo, persona, centro o razón social que cruza un alta, una baja o un cambio de adscripción, la medianoche, cambios de zona, límites inclusivos, datos sin fecha o sin sujeto, con la RLS apagada. Aquí: cada alcance por trabajador y la RLS apagada; lo que depende de los días del dato, con BLK-F2-001.
  - (e) paridad SQL–dominio en los dos procedimientos y, cuando se incorporen, en los de `RejectedSubmission`; la carrera de un hold antes del `DELETE`. Aquí: los dos procedimientos y la carrera.
  - (f) tras levantar el hold, la siguiente corrida **autorizada por la política vigente**, si venció, borra solo lo elegible y no toca la evidencia original de ARCO. Con BLK-F2-001.
- TST-119 y TST-073 siguen abiertos y el *host* sigue deshabilitado hasta completar las compuertas de 06 §8 y de ADR-IMP-015. Esta parte acredita solo (b) y (e) de TST-119 en la frontera de los dos procedimientos para una solicitud ARCO; `Network` por la tubería sigue fallando cerrada hasta 33g-1f.

### Pruebas

Todas con SQL Server en Testcontainers, la base migrada y firmada por el DbMigrator real, e inicios de sesión reales de `jornada_retention_role` (`RetentionReadsTests.LoginAsync`), salvo `RetentionSuppressionTests`, que conserva su miembro sin inicio de sesión para los casos de 33g-1e.

- **`tests/Jornada.IntegrationTests/RetentionHoldParityTests.cs`** (nueva, `TST-119`, 2 casos):
  - **Paridad, por tabla:** 208 holds: 8 alcances (`Employee` de dos trabajadores, `WorkSite` de dos centros, `Employer` de dos razones sociales, `Tenant` y un tipo desconocido) × 5 juegos de categorías (`Location`, `Network`, `TimeRecord`, ninguna, una desconocida) × 5 periodos (sin periodo, el primer trimestre de 2025, desde septiembre de 2025, hasta 2024, el 1 de julio de 2025), más uno levantado por alcance. Cada uno se evalúa sobre 6 trabajadores (adscrito y empleado; otro en otro centro; uno que cambió de centro y de razón social el 1-jul-2025; uno sin adscripciones ni relaciones; uno con periodos vacíos; uno que Organization no conoce). El borrado directo de cada procedimiento (con el candado, revertido) debe rechazar como retenido exactamente cuando `ILegalHoldQueries.IsHeldAsync` (el C# del *host* de retención) dice retenido: 2 496 comparaciones, ninguna divergencia. Además, cada tipo de alcance retiene a alguien y deja libre a alguien, y 20 veredictos a mano en los bordes (`ValidTo` exclusivo, `TerminationDate` inclusivo, sin adscripciones, sin categorías, tipo desconocido, levantado).
  - **Las categorías conocidas** de cada procedimiento son exactamente las de `DataCategory`.
- **`tests/Jornada.IntegrationTests/RetentionHoldCoverageTests.cs`** (nueva, `TST-119`, 6 casos): las pruebas (1)–(5) de la resolución. `SuppressionAnswer.Held` reconoce solo el texto del `THROW` de D28 («retenido por un legal hold (D28)»), no el 52002 sin candado ni el de un id que no es candidato, que también nombran los legal holds; la prueba de los ids mezclados lo comprueba en los dos casos (MINOR de la revisión de #523). La carrera de un hold entre el listado y el borrado (también en `SNAPSHOT`) y la evaluación que falla cerrada por `DENY SELECT` recorren los dos procedimientos: quitar el `SET TRANSACTION ISOLATION LEVEL READ COMMITTED` solo de `usp_SuppressPunchNetworks` hace fallar la carrera en `SNAPSHOT` (segundo MINOR de la revisión de #523, corregido en un PR posterior).
  - (1) y (2): llamado directo con el candado y sin `IsHeld()`, un hold de `Employee`, `WorkSite`, `Employer` o `Tenant` rechaza el marcaje de Ana, solo o con otro libre, en los dos procedimientos, y no se borra nada. Además: otra categoría no retiene, un periodo en que no estaba no retiene, un tipo de alcance desconocido y un hold sin categorías retienen, y tras levantarlo el reintento borra.
  - (2), la falla de evaluación: con `DENY SELECT (DataCategory)` al usuario del certificado, el borrado falla (230) sin borrar nada, la lista sigue respondiendo, y al restituir el permiso el reintento borra.
  - (3) aislamiento: con RLS encendida y apagada, un hold de tenant de B y uno de B sobre el id de Ana no retienen nada de A, y un trabajador que solo es de B queda retenido en A (Organization no lo ubica). Nada de B cambia.
  - (5) ids mezclados: libres de Ana con uno de Bruno retenido, uno en disputa, uno de B o uno desconocido: 52002 y nada borrado. La solicitud de Bruno con su marcaje retenido: rechazada.
  - (5) carrera: la lista en la transacción con el candado, un hold escrito y confirmado por otra conexión sin el candado (el peor caso: la API lo toma y esperaría), y el borrado de lo listado en la misma transacción: retenido, también con la transacción de quien llama en `SNAPSHOT`.
  - (4) y (5) por la tubería, en el *host* de retención con TimeTracking: los simulacros de Ana (retenida por su centro, y libre tras levantarlo) y de Bruno (retenido) cuentan (0, 3), (3, 0) y (0, 1) sin cambiar nada; la supresión real borra las tres ubicaciones libres de Ana (nunca la disputada, un marcaje ni una red) y conserva la de Bruno como retenida. La repetición responde `AlreadyDone` con los mismos totales y el mismo `OutputSha256`, y una llamada directa da 52003. La bitácora de purga tiene una línea `Deleted` (3, con el SHA-256 de los ids) y una `HeldSkipped` (1); hay dos ejecuciones reales (3/0 y 0/1); la bitácora de auditoría tiene cinco entradas, sin la repetición, y verifica con `AuditChainVerifier`.
  - Lo de la prueba (3) que es del corte (corte de hoy o futuro, fila antes, en o después del vencimiento, política más larga o más corta) y el simulacro de una corrida son del camino por plazo: diferidos con BLK-F2-001.
- **`RetentionSuppressionTests`** (8 casos, ajustados):
  - el borrado de una solicitud con una lista vacía da 52001;
  - la cancelación borra un marcaje libre de la titular (y deja el modo de purga limpio), rechaza entero uno de otro titular, uno en disputa, en revisión o con una corrección abierta, solo o con uno libre, y da 52003 con la ejecución real registrada;
  - la tubería borra las tres ubicaciones libres de Ana con su bitácora y su ejecución real;
  - los *handlers* de `Network`: con un filtro que responde «libre» para Bruno retenido en la base, el procedimiento rechaza la llamada (52002) y no se borra nada; con la respuesta verdadera se reporta `HeldSkipped` sin llamar al borrado;
  - **MINOR de #522 (hilo 5049614270):** SEC-002 agrega un marcaje de B (con su proyección) con el `EmployeeId` de Ana de A; con RLS apagada, la lista de la solicitud de A no lo trae y borrarlo da 52002 (no es candidato).
- `RetentionReadsTests`, `RetentionWritesTests`, `RetentionAuditTests`, `ArcoAccessExportTests` y `RetentionInventoryTests`: sin cambios; en verde con el inventario ampliado.

No se registran requisitos en los gates (`implemented-rf.txt`, `implemented-sec.txt`). Ningún nombre de prueba lleva un id de CA.

**Mutaciones** (cada una revertida; las pruebas fallan con el cambio y pasan sin él). Sobre `usp_SuppressPunchLocations` salvo donde se indica; corrieron `RetentionHoldParityTests` y `RetentionHoldCoverageTests` (y `RetentionSuppressionTests` donde se indica):

1. Sin el `THROW` del hold: fallan 5 (la paridad y cuatro de cobertura).
2. `WorkSite` sin la rama de «sin adscripciones»: falla la paridad.
3. `WorkSite` sin cruzar el periodo: fallan 2.
4. `WorkSite` con `ValidTo` inclusivo: falla la paridad (el 1-jul-2025).
5. Sin la rama `Employer`: fallan 2.
6. `Employer` sin la rama de «sin relaciones»: falla la paridad.
7. Sin `Tenant` ni tipo desconocido: fallan 2.
8. Sin el titular desconocido: fallan 2 (la paridad y SEC-002 de cobertura).
9. `org.Employee` sin el filtro de tenant: falla SEC-002 de cobertura (RLS apagada).
10. Los holds sin el filtro de tenant: falla SEC-002 de cobertura.
11. Sin la categoría desconocida: falla la paridad.
12. Sin el hold sin categorías: falla la paridad.
13. Sin el filtro de estado (levantado): fallan 3.
14. Sin `SET TRANSACTION ISOLATION LEVEL READ COMMITTED`: falla la carrera en `SNAPSHOT`. (Con `READCOMMITTEDLOCK` en los holds, esta mutación y la de quitar la pista sobrevivían cada una: eran redundantes, y se quitó la pista.)
15. Sin `Account` en la lista de categorías conocidas: falla la prueba de las categorías.
16. `usp_SuppressPunchNetworks` sin el `THROW` del hold: fallan 5, entre ellos los *handlers* de `Network` de `RetentionSuppressionTests`.
17. `usp_SuppressPunchNetworks`, `WorkSite` sin la rama de «sin adscripciones»: falla la paridad.
18. Los candidatos sin el filtro `TenantId = @TenantId` (MINOR de #522): falla SEC-002 de `RetentionSuppressionTests`.
19. `SignedSuppression` sin la llamada al borrado: fallan 3 (las dos tuberías y los *handlers* de `Network`).
20. `SignedSuppression` sin omitir lo retenido: fallan 3.

### Comandos y evidencia

Desde la raíz, con .NET 10 y Docker (24-dic-2026):

- `dotnet build Jornada.slnx -c Release --no-restore -warnaserror`: 0 errores, 0 advertencias.
- `dotnet format` (`whitespace`, `style` y `analyzers`) `--verify-no-changes --include` con los 7 archivos C# tocados: sin cambios.
- `dotnet test --project tests/<proyecto> -c Release --no-build`: `Jornada.Modules.TimeTracking.Tests` 539, `Jornada.Modules.Compliance.Tests` 503, `Jornada.ArchitectureTests` 241, `Jornada.Api.Tests` 316 y `Jornada.Repo.Tests` 42, en verde.
- Por clase: `RetentionHoldParityTests` 2, `RetentionHoldCoverageTests` 6, `RetentionSuppressionTests` 8, `RetentionReadsTests` e `RetentionInventoryTests` (15 juntas), en verde. Las mutaciones corrieron sobre esas clases.
- La suite entera de `tests/Jornada.IntegrationTests` (`./Jornada.IntegrationTests -longRunning 300`): 1488 en 39 minutos, 0 fallos (incluye `RetentionWritesTests`, `RetentionAuditTests` y `ArcoAccessExportTests`).
- `check_banned_packages.py`, `check_rf_tests.py`, `check_sec_tests.py`, `check_expand_contract.py` y `check_conventional_commits.py` (con el título del PR): los cinco en OK.

### Cambios a docs propuestos (PR de documentación aparte)

- **06 §8:** los procedimientos de supresión de `time` evalúan los legal holds de los candidatos antes de borrar, con la regla de esta sección (en vigor, categoría, periodo, alcance, titular desconocido, `dataDays: null`), bajo el candado y en la transacción de la operación, en `READ COMMITTED`; la solicitud ARCO borra y la corrida falla cerrada hasta BLK-F2-001; los permisos de lectura de `compl.LegalHold`, `compl.LegalHoldCategory` y las adscripciones de `org` de sus certificados.
- **06 ENT-RejectedSubmission:** la regla de la pregunta 110 (arriba), para BLK-F2-001.
- **11 TST-119 / TST-073:** la paridad SQL–dominio de la evaluación de los holds como caso explícito de las pruebas negativas, y las pruebas de continuación (a)–(f) de la resolución de las preguntas 113 y 114.
- **06 §8 y 11 TST-098:** una ejecución terminada no es una supresión total; la evidencia diferenciada de lo excluido por hold, disputa, revisión o corrección abierta, y el pendiente operativo al terminar la excepción (pregunta 113).
- **06 ENT-LegalHold y la especificación de BLK-F2-001:** los días de cada dato con fuente y zona confiables, y `dataDays: null` como respaldo que falla cerrado (pregunta 114).

### Rollback

Revertir los commits de esta parte. No hay migraciones de EF. Con el código anterior, los dos procedimientos vuelven a fallar cerrados en el borrado. Pero el inventario anterior quita tablas enteras (`compl.LegalHold`, `compl.LegalHoldCategory`, `org.Employee`, `org.Employment` y `org.EmployeeAssignment`) de `retention_sign_location_delete` y `retention_sign_network_delete`, y la verificación del DbMigrator lo trata como manipulación y detiene el despliegue (§29, SUPUESTO de la firma). En una base ya desplegada, antes de desplegar el código anterior se quitan a mano, por cada uno de los dos certificados: `DROP SIGNATURE`, `DROP USER` y `DROP CERTIFICATE`. El DbMigrator los vuelve a crear con el inventario anterior. Revertir esta parte nunca amplía permisos.

## 35. Supresión privilegiada: la red de la bitácora de auditoría (parte 33g-1f-1)

Primera mitad de 33g-1f (§29, tabla de rebanadas). `compl.AuditEntryNetwork` (la dirección IP, su sal y el user-agent de una entrada de `compl.AuditEntry`) recibe su procedimiento firmado con certificado propio, `retention.usp_SuppressAuditEntryNetworks`, pero **como frontera en fallo cerrado: hoy rechaza toda llamada y no borra nada**. La primera versión de este PR (`6bb1f40c`…`61b720ab`) borraba esa red por una cancelación ARCO de `Network`; la resolución del dueño del 25-dic-2026 en el PR #525 (preguntas 115 a 117, abajo) la rechazó, y esta parte quedó así:

- **La cancelación ARCO anticipada de la red de la bitácora no procede** durante su retención de seguridad. `AuditEntryNetworkHandler.SuppressAsync` responde no aplicable con `SecurityAndIntegrity` (como `time.RejectedSubmission`, `compl.AuditEntry` y `compl.PurgeLogEntry`), no llama al procedimiento, no pregunta `IsHeld()` y no afirma ningún borrado.
- **El bloqueo está en la frontera SQL, no solo en el *handler*.** El procedimiento valida el contexto de tenant (52000), los parámetros (52001) y la transacción con el candado `compl.LegalHold/<tenant>` (52002) y después da **52002 a cualquier solicitud ARCO** antes de leer la solicitud o su resolución, aunque la resolución autorizada ordene `Suppress` de `Network` y el titular no esté retenido. El mensaje cita 08 §4.10 y no lleva datos personales ni ids. Una corrida sigue dando 52002 (preguntas 112 y 117), después de leer solo su estado.
- **El certificado no puede borrar.** Su usuario recibe solo `SELECT` de `Id`, `TenantId` y `Status` de `compl.RetentionRun`: ningún `DELETE` sobre la red, ni lectura de identity, la bitácora, las solicitudes o los holds. Cambiar el texto del procedimiento borra su firma (el DbMigrator la exige), y aun firmado no tendría con qué borrar. Una prueba concede un `DELETE` residual al usuario del certificado y comprueba que el procedimiento sigue rechazando: el rechazo es el código, no solo la falta de permiso.
- **La supresión ARCO de `Network` sí termina por la tubería** (antes de esta parte fallaba cerrada por este almacén): la red elegible de los marcajes (`time.PunchNetwork`) se borra por su propio procedimiento en la misma operación, la de un marcaje en disputa, en revisión o retenido se conserva, y la red de la bitácora y los envíos rechazados se conservan como no aplicables. La salida canónica y el reporte separan la evidencia por almacén (`notApplicable: SecurityAndIntegrity` en los dos almacenes de seguridad, `Deleted` o `HeldSkipped` en la red de los marcajes), sin datos personales en los motivos. No es una supresión total (pregunta 113).
- **La entrada, `IpCommitment`, la cadena y el anclaje nunca se tocan**, en ningún escenario.

### Resolución del dueño (25-dic-2026, PR #525): preguntas 115 a 117, resueltas como se recomendó

Recomendación técnica delegada por el dueño, vinculante para este PR, con la validación jurídica de D56 pendiente y sin habilitar tratamiento con datos reales.

- **115 — la disputa de un marcaje no se extiende a la red de la bitácora, y la red de la bitácora no se cancela antes de tiempo.** `time.PunchNetwork` es evidencia de verificación y conserva las excepciones de disputa, revisión y corrección abierta; `compl.AuditEntryNetwork` es la IP y el agente de una acción auditada (R-IP). Una disputa no congela por sí sola toda la actividad del actor; un legal hold explícito de `Network` y alcance pertinente sí la conserva. **Discrepancia normativa:** 08 §4.10 distingue la fila «Evidencia de verificación: coordenadas e IP» (cancelación «Procede salvo disputa o legal hold») de «Bitácoras de auditoría y seguridad», cuya cancelación no procede durante su retención de seguridad; ENT-AuditEntryNetwork y 06 §8 clasifican esta tabla como R-IP, no como evidencia de un marcaje. Que la fila esté separada de la cadena y sea Suppressible autoriza su borrado por plazo, pero no que una resolución genérica `Network/Suppress` quite IP de auditoría antes del año. Se conserva el tratamiento de seguridad (analogía `RejectedSubmission`), el almacén queda no aplicable a la cancelación anticipada y el borrado se bloquea en la frontera SQL. Una excepción explícita tendría que quedar resuelta por categoría y almacén, finalidad, alcance, plazo y excepciones en 08/06 y en la resolución firmada, con validación del responsable antes del piloto.
- **116 — hace falta una atribución histórica verificable** (o una invariante igual de fuerte que impida cambiar la asociación). El vínculo actual de `identity.TenantMembership` no acredita a qué persona pertenecía el `ActorUserId` en `AuditEntry.OccurredAtUtc`: da falsos negativos y, peor, si un usuario vinculado a A pasa a B, consultar o borrar por el vínculo actual entregaría o destruiría datos de A en una solicitud de B. La paridad entre dos lecturas del vínculo actual no lo resuelve. Propuesta del dueño: un `UserId` personal no reciclable, evidencia mínima y versionada del vínculo autorizado (tenant, persona/trabajador, usuario, vigencia, sin solapamientos), la misma asociación para acceso, supresión autorizada y evaluación de holds, y para los datos ya existentes sin atribución demostrable, omitir o retener con motivo auditable, sin reconstruir relaciones ni acreditar un paquete `complete:true` porque no se encontró una cuenta. No en este PR: la dependencia queda registrada para 33h/TST-098 y la especificación de identidad antes de activar; los casos ambiguos siguen en fallo cerrado.
- **117 — R-IP aplica a toda la red de la bitácora, no solo a actores con ficha.** La corrida (preguntas 112 y 114) debe partir de las filas de red del tenant, no de un `INNER JOIN` con el trabajador del actor; los actores con vínculo histórico verificable se evalúan con los holds que cubran el dato; el sistema, administradores o RH sin ficha, usuarios antiguos o relación desconocida van por un camino explícito de alcance con la regla de la pregunta 110 (omitir con un hold de tenant aplicable, posponer y alertar si uno más estrecho podría cubrir el dato y no se puede demostrar, borrar si se acredita que ninguno lo cubre), sin inventar un `EmployeeId` ni usar al trabajador sobre el que versa la acción como actor. La corrida sigue en 52002 hasta BLK-F2-001 y no se acreditan TST-073 ni TST-119 de la retención por plazo.

### Qué construye 33g-1f-1 (después de la resolución)

| Pieza | Archivos | Qué hace |
|---|---|---|
| Frontera firmada | `db/retention/usp_SuppressAuditEntryNetworks.sql` | Conserva la firma de parámetros (`@TenantId`, `@RetentionRunId` con `@RecordedBefore`, o `@ArcoRequestId`, y `@AuditEntryIds`) para el camino futuro. 52001, 52000 y 52002 de candado como los demás; luego 52002 a toda solicitud ARCO (08 §4.10, sin leer nada) y a toda corrida (52002 «no existe o terminó», o 52002 de BLK-F2-001). Lee en `READ COMMITTED`. No tiene candidatos, evaluación de holds ni `DELETE`: el código de la primera versión (candidatos por `TenantMembership`, holds en SQL y borrado) se quitó, porque codificaba la atribución por vínculo actual y el `INNER JOIN` que las preguntas 116 y 117 rechazan. |
| Inventario | `db/retention/inventory.json`, tabla de ADR-IMP-015 | Certificado `retention_sign_audit_network_guard` (renombrado desde `…_delete`, que ya no describe lo que hace), `PerDeployment`, con solo `SELECT` (`Id`, `TenantId`, `Status`) de `compl.RetentionRun`. El inventario exige al menos un permiso por certificado («un procedimiento que no necesita ninguno no necesita firma»); este es el que usa el rechazo de la corrida. El rol recibe solo `EXECUTE`. |
| El *handler* | `Compliance/Retention/ComplianceAuditHandlers.cs`, `ComplianceModule.cs`, `PersonalDataInventory.cs` (comentarios) | `AuditEntryNetworkHandler.SuppressAsync` devuelve `NotApplicable(SecurityAndIntegrity)`. El acceso (exportación) no cambia. `ExpireAsync` sigue fallando cerrado por medida (por plazo, BLK-F2-001; por personas, nunca; otra medida, no aplica). Se quitan `SignedAuditNetworkSuppressionReader` y su registro (nadie llama al procedimiento) y, como en la primera versión, `SuppressionPending` de Compliance, que ya no usa nadie. |

Sin migraciones de EF, endpoints, cambios al OpenAPI, tablas nuevas, paquetes ni referencias. `table-classes.json`, `PermissionScriptBuilder` y los `packages.lock.json` no cambian; ningún permiso se amplía (el certificado nuevo tiene menos que el de la primera versión).

### La concesión directa transitoria

`jornada_retention_role` conserva sobre `compl.AuditEntryNetwork` el `SELECT`, `UPDATE` y `DELETE` directos de la diferencia transitoria (PA-107, `TransitionalRetentionTables`), como las demás tablas de la lista, hasta el retiro coordinado de 33g-1f-2. Dicho sin rodeos: **un principal con ese rol podría borrar filas de la red con DML directo**, sin pasar por el procedimiento. Lo que lo impide hoy es que ningún código de `src/` lo hace (el *handler* no borra, el contexto de EF nunca quita estas filas, el *host* de retención no arranca y `WorkerHost` no lo compone) y que la identidad de la aplicación (`jornada_app_role`) no tiene `UPDATE` ni `DELETE` sobre la tabla (229, `AuditTrailTests`). La prueba de la tubería lo deja escrito: con un inicio de sesión real del rol, que tiene ese `DELETE`, la supresión ARCO de `Network` conserva cada fila de la red de la bitácora.

No se retira aquí, y no por comodidad:

- `AuditTrailTests` y la purga de R-AUD (`retention.usp_PurgeAuditOlderThan`, futura) borran la red antes que su entrada, por la clave foránea; quitar el `DELETE` del rol sin un camino firmado para R-AUD rompería ese orden, y ese camino es de otra parte;
- la verificación del migrador espera exactamente `TransitionalRetentionTables` ∩ Suppressible, y ADR-IMP-015 (punto 3) manda retirar la concesión en bloque al final de 33g-1f-2, con su prueba (h) sin la diferencia;
- la resolución del dueño pide «sin habilitar host ni retirar los gates pendientes de ADR-IMP-015».

Pregunta 118 (abajo) propone adelantar el retiro del `UPDATE` y `DELETE` directos de esta tabla.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Frontera firmada sin `DELETE`, en vez de conservar el procedimiento completo con un `THROW` antes del borrado.** Las dos formas impiden borrar hoy; quitar el permiso deja dos barreras (el código y la falta de permiso), quita la lectura sin RLS de `identity.TenantMembership` (pregunta 116) y no deja código muerto con la atribución por vínculo actual y el `INNER JOIN` rechazados (preguntas 116 y 117). El camino futuro, cuando 08/06, identidad y BLK-F2-001 lo permitan, se escribe de nuevo con su prueba de paridad.
- `SUPUESTO:` **Se conserva el procedimiento** (en vez de quitarlo con su certificado): la resolución lo permite («se puede completar la infraestructura firmada»), deja estable el nombre, los parámetros y los códigos, y su verificación de firma y de permisos corre en cada despliegue.
- `SUPUESTO:` **La solicitud se rechaza antes de leerla.** No hay ninguna solicitud ARCO que autorice este borrado, así que no hace falta leer ni la solicitud ni su resolución, y el mensaje no puede filtrar nada de ellas.
- `SUPUESTO:` **La ejecución de `Network/Suppress` queda registrada** (`ArcoCommandRun`) con la red de la bitácora como no aplicable. Si un día se aprueba la excepción explícita, se ejecuta con su propia resolución firmada; esta ejecución no se reabre.
- `SUPUESTO:` **`PunchNote` y `AttendanceNote` se difieren a 33g-1f-2** (sin cambios desde la primera versión).
- Se retiran los `SUPUESTO` de la primera versión sobre los holds del actor, la bitácora sin disputa y la vinculación vigente: la resolución los reemplaza.

### Preguntas abiertas

115, 116 y 117 quedan **resueltas** por el dueño (arriba). Nuevas:

118. `PREGUNTA ABIERTA:` **¿Se adelanta el retiro del `UPDATE` y `DELETE` directos del rol sobre `compl.AuditEntryNetwork`?** Hoy es la única vía SQL por la que un principal de retención podría borrar esa red (ningún código la usa). Retirarla antes de 33g-1f-2 exige un camino firmado para la purga de R-AUD, que borra la red antes que la entrada. Propuesta: retirarla junto con la purga firmada de la bitácora o en 33g-1f-2, lo que llegue primero, conservando el `SELECT` que necesite el acceso.
119. `PREGUNTA ABIERTA:` **¿Una ejecución de `Network/Suppress` con la red de la bitácora no aplicable debe impedir una ejecución posterior de la misma solicitud si se aprueba la excepción?** Hoy la ejecución queda registrada y su repetición responde `AlreadyDone`. Propuesta: sí; la excepción, si llega, va con su propia resolución firmada y su propio comando.

### Pendientes (ninguno bloquea esta parte)

- **Identidad y 33h/TST-098:** la atribución histórica verificable del actor (pregunta 116) antes de cualquier supresión o acceso que dependa de ella; los casos ambiguos siguen en fallo cerrado. El acceso de la bitácora (§24) sigue usando el vínculo actual, con la misma limitación, hasta entonces.
- **BLK-F2-001:** la corrida de R-IP de la red de la bitácora desde sus filas, con el camino explícito de los actores sin ficha (preguntas 110 y 117), su prueba (4) del dueño y TST-119 (b) y (e) de la corrida.
- **PR de documentación:** la discrepancia de 08 §4.10 y la excepción explícita, si el responsable la quiere (abajo).
- **33g-1f-2:** el retiro coordinado de la concesión directa (pregunta 118).

### Pruebas

Todas con SQL Server en Testcontainers, la base migrada y firmada por el DbMigrator real.

- **`tests/Jornada.IntegrationTests/RetentionAuditNetworkSuppressionTests.cs`** (reescrita, `TST-119`, 2 casos; los 6 de la primera versión, que afirmaban el borrado, se quitaron). El mundo es el de la primera versión: en A, Ana y Bruno con cuenta, sus entradas con red, una sin red, la de RH sobre Ana, la de la cuenta de una trabajadora que solo es de B, la de otra cuenta y la de un usuario cuya única cuenta, en B, lleva el id de Ana; en B, una entrada con red; marcajes libre y en disputa de Ana y uno de Bruno; solicitudes respondidas cuya resolución ordena `Network/Suppress`.
  - **(3) y (5) en la frontera SQL, con un miembro del rol:** la identidad de la API recibe 229; el rol no lee `compl.AuditEntry`, `identity.TenantMembership`, `compl.ArcoResolution` ni `compl.LegalHold`, no borra la entrada ni inserta red (229); 52001 por cada combinación inválida; 52000 sin contexto o con el de B; 52002 sin candado o fuera de transacción. **La solicitud de Ana, respondida, con su resolución autorizada `Network/Suppress` y sin holds: 52002 en la lista y en el borrado**, y lo mismo la de Bruno, una solo de `Location`, una de acceso, una de B y una desconocida; cada mensaje cita 08 §4.10 y no contiene los ids de los trabajadores ni de la solicitud, la dirección ni el user-agent. La corrida en curso (con corte viejo o futuro) da 52002 con BLK-F2-001 en las dos llamadas; terminada o inexistente, 52002. El usuario del certificado tiene exactamente `SELECT` de `Id`, `Status` y `TenantId` de `compl.RetentionRun`; con un `DELETE` residual concedido a mano sobre la red, la solicitud autorizada sigue en 52002. Nada borrado en A ni en B, y las entradas sembradas byte a byte.
  - **(3) por la tubería, con un inicio de sesión real del rol** en el *host* de retención con Scheduling y TimeTracking: el rol tiene el `DELETE` transitorio sobre la red (se afirma, para que el retiro de 33g-1f-2 tenga que tocar esta prueba); el simulacro y la ejecución real de Ana cuentan (1, 0), con la red de su marcaje libre `Deleted` y `compl.AuditEntryNetwork` y `time.RejectedSubmission` no aplicables con `SecurityAndIntegrity`, cada uno en su almacén; Bruno, retenido, (0, 1) con la red de la bitácora no aplicable; la repetición responde `AlreadyDone`. Quedan las siete redes de la bitácora de A y la de B (las entradas propias de Ana incluidas), la red del marcaje en disputa de Ana y la de Bruno; la bitácora de purga tiene solo las dos líneas de los marcajes; dos ejecuciones reales (1/0 y 0/1); tres entradas nuevas de auditoría que verifican con `AuditChainVerifier`; las sembradas no cambian.
- **`RetentionHoldParityTests` y `Support/SuppressionSession.cs`**: vuelven a su versión de `main` (el procedimiento ya no evalúa holds, no hay nada que comparar).
- **`ArcoAccessExportTests`** (ajustada): la supresión de `compl.AuditEntryNetwork` es no aplicable con `SecurityAndIntegrity`, como las demás bitácoras, y no pregunta holds; el vencimiento por plazo sigue fallando cerrado con su mensaje.
- **`RetentionReadsTests`** (ajustada en la primera versión, sin cambios): el inventario tiene 17 procedimientos.
- **`ComplianceHandlersTests`** (unitarias): la supresión de la red de la bitácora es no aplicable con `SecurityAndIntegrity` y no pregunta holds; los mensajes del vencimiento por medida.

No se registran requisitos en los gates (`implemented-rf.txt`, `implemented-sec.txt`). **Crédito:** solo TST-119 (e) del rechazo en la frontera firmada de este almacén (rol real, contexto, candado y rechazo de toda solicitud y corrida). Nada de la cancelación de la red de la bitácora (no existe), ni TST-119 (b) de este almacén, ni TST-073, ni TST-098, ni las pruebas (1), (2) y (4) del dueño, que necesitan la atribución histórica o la corrida.

**Mutaciones** (cada una con copia de respaldo con `cp` y revertida con `cp`; las pruebas fallan con el cambio y pasan sin él):

1. El `THROW` de la solicitud ARCO cambiado por `RETURN` en el procedimiento (la guarda clave de la frontera): falla `TST_119_e_…`.
2. `DELETE` sobre `compl.AuditEntryNetwork` agregado al certificado en el inventario: falla `TST_119_e_…` (permisos del certificado).
3. El *handler* borra la red por EF con el `DELETE` transitorio del rol y responde no aplicable: falla `PA_115_…` (quedan menos redes de la bitácora). Prueba que la concesión transitoria sí permitiría borrar y que la prueba lo detecta.
4. El *handler* «aplica» sin resultados en vez de no aplicable: fallan `PA_115_…`, `ArcoAccessExportTests.D28_…` y `ComplianceHandlersTests.PRV_020_…`.

- **Corrección del MINOR 5052049477 de la revisión de #525 (PR siguiente):** las llamadas sin el candado o fuera de una transacción, y las de una corrida que terminó o no existe, comparaban solo el 52002, que también dan el rechazo de toda solicitud (08 §4.10) y el diferimiento de BLK-F2-001. Ahora `TST_119_e_…` comprueba el mensaje de cada rama y que no sea el de la rama siguiente. Mutaciones: sin la verificación del candado y la transacción, o sin la del estado de la corrida, la prueba falla. Con esto el crédito de TST-119 (e) de este almacén cubre el candado y el estado de la corrida, como dice el párrafo del crédito.

### Comandos y evidencia

Desde la raíz, con .NET 10 y Docker (25-dic-2026):

- `dotnet build Jornada.slnx -c Release --no-restore -warnaserror`: 0 errores, 0 advertencias.
- `dotnet format Jornada.slnx --verify-no-changes --include` con los 8 archivos C# tocados: sin cambios.
- `dotnet test tests/<proyecto> -c Release --no-build`: `Jornada.Modules.Compliance.Tests` 503, `Jornada.Modules.TimeTracking.Tests` 539, `Jornada.ArchitectureTests` 241, `Jornada.Api.Tests` 316 y `Jornada.Repo.Tests` 42, en verde.
- Por clase (`-class Retention*`, `ArcoAccessExport*`, `PersonalData*`, `AuditTrailTests`, `TransitionalRetentionGrantTests`, `DatabasePermissionsTests`): 143, en verde; `RetentionAuditNetworkSuppressionTests` 2.
- La suite entera de `tests/Jornada.IntegrationTests` (`./Jornada.IntegrationTests -longRunning 300`): 1490 en 34 minutos, 0 fallos.
- `check_banned_packages.py`, `check_rf_tests.py`, `check_sec_tests.py`, `check_expand_contract.py --base 18f93725` y `check_conventional_commits.py` (con el título nuevo del PR): los cinco en OK.

### Cambios a docs propuestos (PR de documentación aparte)

- **08 §4.10:** aclarar que la fila «Evidencia de verificación: coordenadas e IP» es la red de los marcajes (`time.PunchNetwork`) y que la red de la bitácora (`compl.AuditEntryNetwork`) y los envíos rechazados son «Bitácoras de auditoría y seguridad»: su cancelación no procede durante su retención; o, si el responsable quiere una excepción para cancelar antes la red separada de la bitácora, escribirla por categoría y almacén, finalidad, alcance, plazo y excepciones, con su resolución firmada y su validación antes del piloto.
- **06 ENT-AuditEntryNetwork y §8:** R-IP por plazo desde las filas de red, con el camino explícito de los actores sin ficha (preguntas 110 y 117); la cancelación anticipada no aplica salvo la excepción de 08; su procedimiento firmado hoy rechaza toda llamada.
- **06 ENT-TenantMembership y la especificación de identidad:** `UserId` personal no reciclable y evidencia versionada del vínculo autorizado por tenant, persona/trabajador, usuario y vigencia (pregunta 116), y la regla de los datos sin atribución demostrable.
- **11 TST-119 y TST-098:** el rechazo de la frontera en (e); la atribución histórica como precondición de TST-098 para la bitácora.

### Rollback

Revertir los commits de esta parte. No hay migraciones de EF. Con el código de `main`, el *handler* vuelve a fallar cerrado y la supresión ARCO de `Network` vuelve a fallar por `compl.AuditEntryNetwork`. En una base ya desplegada quedan el procedimiento, su certificado con su usuario y el `EXECUTE` del rol; con el código anterior nadie lo llama, pero el inventario anterior ya no lo lista. Como en §30, antes de desplegar el código anterior se quitan a mano `DROP SIGNATURE`, `DROP USER` y `DROP CERTIFICATE` de `retention_sign_audit_network_guard`, y luego `DROP PROCEDURE retention.usp_SuppressAuditEntryNetworks`. Volver a la primera versión de este PR (que borraba) no es un rollback válido: contradice la resolución del 25-dic-2026. La concesión directa transitoria no cambió: revertir esta parte nunca amplía permisos.

## 36. Supresión privilegiada: el retiro parcial de la concesión directa transitoria (parte 33g-1f-2a)

**Numeración.** §35 y las preguntas 115 a 119 son de 33g-1f-1 (PR #525, con la corrección de #526). Esta sección es §36 y sus preguntas empiezan en la 120.

**Base.** `main` en `bbef0dc3` (con #526). Fuentes: la resolución del dueño del 23-dic-2026 en #515 (PA-107: la lista de `TransitionalRetentionTables` solo se achica), ADR-IMP-015 (punto 3: antes de habilitar purgas reales se migran consumidores y permisos y se retiran las concesiones residuales), 06 §8 (la diferencia transitoria), 08 §4.4 y §4.10, TST-119 de 11, y las resoluciones del 24-dic-2026 (preguntas 110 a 114) y del 25-dic-2026 (preguntas 115 a 117).

Primera rebanada de 33g-1f-2. `jornada_retention_role` tenía `SELECT`, `UPDATE` y `DELETE` directos sobre las doce tablas de la lista congelada. **Esta parte retira nueve y deja tres**: las que todavía tienen un consumidor del DML directo. No crea procedimientos ni cambia *handlers*, y el *host* de retención sigue deshabilitado.

### Inventario de los consumidores (revisado en `src/` y `tests/` sobre `bbef0dc3`)

«Consumidor» es código que usa el DML directo del rol sobre la tabla: un *handler* que borra o actualiza con el contexto de EF bajo una conexión del rol, un procedimiento que dependa del permiso de quien llama, o la verificación del migrador. El acceso (exportación) no cuenta: corre con la identidad de la aplicación, y con el rol fallaría de todos modos, porque el rol no lee `time.Punch` ni las demás tablas append-only con las que se une.

| Tabla | Camino de retención en `src/` | Uso en `tests/` antes de esta parte | Decisión |
|---|---|---|---|
| `att.AttendanceNote` | `AttendanceNoteHandler`: la cancelación no aplica (la nota es parte del acto, como el resto del registro); la disociación por plazo lanza (vía privilegiada pendiente); el bloqueo es de BLK-F2-001. No escribe. | `AttendanceEventSchemaTests` mostraba el `UPDATE` directo del rol | **Se retira** |
| `compl.AuditEntryNetwork` | `AuditEntryNetworkHandler` no borra (33g-1f-1); la frontera firmada rechaza todo. La purga de R-AUD (futura) borra la red antes que la entrada. | `AuditTrailTests` (la purga de R-AUD con el rol), `RetentionAuditNetworkSuppressionTests` (afirma el `DELETE`) | **Se queda** (pregunta 118, sin resolver) |
| `notif.MissingPunchEscalationNotice` | `MissingPunchEscalationNoticeHandler`: la cancelación no aplica (obligación legal); la disociación no toca nada (solo ids); el bloqueo lanza. No escribe. | `NotificationSchemaTests` mostraba el `DELETE` directo | **Se retira** |
| `notif.MissingPunchReconciliation` | Sin *handler* (almacén operativo sin datos personales); la borra `retention.usp_PurgeTenant`, que no existe (`PA-021-33`). | `NotificationSchemaTests` mostraba el `DELETE` directo | **Se retira** |
| `notif.Notification` | `NotificationRecordsHandler.EraseAsync` borra con `ExecuteDeleteAsync` en la supresión y en el plazo | `NotificationRetentionTests` (con un inicio de sesión real del rol, la supresión por usuario y por plazo borran) | **Se queda** (pregunta 120) |
| `notif.NotificationDelivery` | El mismo *handler* borra las entregas antes que su notificación (FK) | Igual que la anterior | **Se queda** (pregunta 120) |
| `org.KioskPairingCode` | Sin *handler* (sin datos del titular, `PersonalDataInventory`); ningún job quita los códigos (R-OPS, 7 días). | `KioskSchemaTests` mostraba el `DELETE` directo | **Se retira** |
| `req.RequestNote` | `RequestNoteHandler`: la cancelación y la disociación lanzan (vía privilegiada pendiente); el bloqueo es de BLK-F2-001. No escribe. | `RequestNoteSchemaTests` mostraba el `UPDATE` directo | **Se retira** |
| `time.EmployeePunchState` | `EmployeePunchStateHandler`: la cancelación no aplica; la disociación lanza; el bloqueo es de BLK-F2-001. No escribe. | `PunchSchemaTests` mostraba el `DELETE` directo | **Se retira** |
| `time.PunchLocation` | `PunchLocationHandler` borra solo por `retention.usp_SuppressPunchLocations`, cuyo certificado trae el `SELECT` y el `DELETE` (33g-1e, 33g-1e2). | `PunchSchemaTests` mostraba el `DELETE` directo | **Se retira** |
| `time.PunchNetwork` | `PunchNetworkHandler` borra solo por `retention.usp_SuppressPunchNetworks` (33g-1e, 33g-1e2). | `PunchSchemaTests` mostraba el `DELETE` directo | **Se retira** |
| `time.PunchNote` | `PunchNoteHandler`: la cancelación no aplica; la disociación lanza; el bloqueo es de BLK-F2-001. No escribe. | `PunchSchemaTests` no; `CorrectionExportQueriesTests` usaba el `UPDATE` del rol para simular la supresión | **Se retira** |

La verificación del migrador (`RetentionSignatureReader`) no lista tablas: deriva lo que espera del rol de `PermissionScriptBuilder.HasTransitionalGrant` (lista ∩ Suppressible). Por eso deja de esperar las nueve en el mismo cambio, sin tocar su código, y una concesión retirada que alguien devuelva a mano es un hallazgo que detiene el despliegue (probado).

Ningún camino habilitado se rompe. Los de las tablas retiradas o fallan cerrados hoy (y siguen igual) o van por procedimientos firmados, que no dependen de la concesión del rol: la firma rompe la cadena de propiedad y el certificado trae sus permisos. `RetentionSuppressionTests` y `RetentionHoldCoverageTests` lo comprueban con un inicio de sesión real del rol.

### Qué construye 33g-1f-2a

| Pieza | Archivos | Qué hace |
|---|---|---|
| La lista | `src/Hosts/Jornada.DbMigrator/PermissionScriptBuilder.cs` | `TransitionalRetentionTables` queda en `compl.AuditEntryNetwork`, `notif.Notification` y `notif.NotificationDelivery`, con el motivo de cada salida en sus comentarios. Como cada despliegue revoca antes todo lo del rol sobre cada tabla clasificada, el siguiente despliegue quita las nueve concesiones. |
| La prueba del retiro | `tests/Jornada.IntegrationTests/TransitionalRetentionGrantTests.cs` | Caso nuevo (abajo) y el caso de PA-107 movido a `notif.Notification` como tabla de control. |
| Las pruebas de esquema | `PunchSchemaTests`, `KioskSchemaTests`, `NotificationSchemaTests`, `AttendanceEventSchemaTests`, `RequestNoteSchemaTests`, `CorrectionExportQueriesTests`, `RetentionSignatureTests`, `RetentionSuppressionTests` | Donde mostraban el DML directo del rol, ahora muestran 229 en `SELECT`, `UPDATE` y `DELETE` y que nada cambió. La forma de la supresión (la restricción `CK_*_Suppression`, el texto y la sal juntos, el compromiso que se queda) se sigue probando con el dueño de la base, como la escribirá un procedimiento firmado. `CorrectionExportQueriesTests` simula la supresión de las notas igual. |

Sin migraciones de EF, endpoints, cambios al OpenAPI, procedimientos, certificados, tablas nuevas, paquetes ni referencias. `table-classes.json`, `db/retention/inventory.json` y los `packages.lock.json` no cambian. Solo se quitan permisos.

### Por qué no se movió otro grupo a procedimientos firmados (punto 3 del encargo)

Se revisaron los candidatos con la clasificación de 06 §8 y 08 §4.10:

- **`notif.Notification` con sus entregas** (cancelación «Procede», 08 §4.10). Es el único grupo con un consumidor del DML directo. Pero su supresión por solicitud ARCO encuentra las notificaciones del trabajador por el usuario de su cuenta **actual** (`IRecipientQueries.FindUserOfWorkerAsync` sobre `identity.TenantMembership`), y pregunta los holds por esa misma atribución. Eso es lo que la resolución de la pregunta 116 prohíbe: no se atribuyen datos históricos por el vínculo actual. La rama por plazo espera BLK-F2-001 (preguntas 112 y 117). Un procedimiento firmado hoy fallaría cerrado en las dos ramas, como la frontera de 33g-1f-1, y dejaría de borrar en un camino que ahora sí borra con el rol, aunque ese camino no esté habilitado. Ese cambio de comportamiento se le pregunta al dueño (pregunta 120); no se infiere aquí.
- **`req.RequestNote`**: 08 §4.10, «Solicitudes», dice «Bloqueo mientras sirvan de soporte laboral; luego se suprimen». No dice que la cancelación anticipada borre el texto, que es lo que supone el *handler* desde 33i-1e-2b. No se construye un camino que borre por una lectura genérica («no inferir una excepción de una decisión genérica», resolución del 25-dic-2026). Queda en la pregunta 121.
- **`time.PunchNote`, `att.AttendanceNote`, `time.EmployeePunchState`**: la cancelación no aplica (forman parte del registro, LFT art. 804). Su único camino es la disociación por plazo (R-LAB), que espera BLK-F2-001 y `retention.usp_DissociateEmployee`.
- **`org.KioskPairingCode`, `notif.MissingPunchReconciliation`, `notif.MissingPunchEscalationNotice`**: no tienen camino ARCO que borre (sin datos del titular, o con la cancelación improcedente); sus purgas (R-OPS, la del tenant) no tienen job.

Ninguno sirve para una rebanada coherente sin una resolución del dueño, así que esta parte se queda en el retiro.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Una tabla sin consumidor del DML directo sale de la lista sin esperar su procedimiento firmado.** PA-107 dice que la lista solo se achica y pone como ejemplo de salida que el consumidor pase a un procedimiento firmado; ADR-IMP-015 (punto 3) pide retirar las concesiones residuales antes de habilitar. Quitar un permiso que nadie usa es la opción más conservadora: el camino futuro de cada tabla se escribe firmado y con su certificado (pregunta 122).
- `SUPUESTO:` **Se retira también el `SELECT`**, no solo `UPDATE` y `DELETE`. Ningún código lee esas tablas con el rol: el acceso corre con la identidad de la aplicación, y los procedimientos leen con su certificado.
- `SUPUESTO:` **Las pruebas de esquema que mostraban el DML directo del rol pasan a mostrar 229.** La forma de la supresión se sigue probando con el dueño de la base. Esas pruebas no acreditaban ningún camino del producto: eran la demostración de la concesión.
- **Nombres de las pruebas (corregido tras #527, hilo 5052989002).** En #527 se mantuvieron, con el `SUPUESTO` de que seguían siendo ciertos porque el rol actúa por sus procedimientos firmados. Eso solo vale para `time.PunchLocation` y `time.PunchNetwork`. En cinco tablas sin procedimiento, el nombre prometía un camino de supresión del rol que no existe (11, TST-090), y esas cinco pruebas se renombraron a la forma `…_the_retention_role_has_no_direct_dml_…`: `AttendanceEventSchemaTests.SEC_005_…`, `RequestNoteSchemaTests.SEC_005_…`, `KioskSchemaTests.The_application_writes_kiosks_…` y las dos de `NotificationSchemaTests` (aviso escalado y reconciliación). Se conserva el prefijo `SEC_005_` que leen los gates. `NotificationSchemaTests.SEC_005_of_a_notification_…_only_the_retention_role_deletes` no cambia, porque `notif.Notification` conserva la concesión. Las tablas de trazabilidad de las notas de BLK-F1-019 y BLK-F1-024 citan los nombres nuevos.
- **`compl.AuditEntryNetwork` se queda** hasta que el dueño resuelva la pregunta 118 (sin cambios desde §35).

### Preguntas abiertas

118 y 119 siguen abiertas (§35). Nuevas:

120. `PREGUNTA ABIERTA:` **¿Se pasan `notif.Notification` y `notif.NotificationDelivery` a una frontera firmada en fallo cerrado, aunque hoy el *handler* borre con el rol?** La supresión por solicitud ARCO atribuye las notificaciones al trabajador por el vínculo actual de `identity.TenantMembership`, que la resolución de la pregunta 116 rechaza, y la rama por plazo espera BLK-F2-001. Propuesta: en 33g-1f-2b, un procedimiento firmado con certificado propio que valide el tenant, los parámetros, el candado y la transacción y rechace con 52002 las dos ramas (la ARCO hasta la atribución histórica de identidad y 33h/TST-098; la corrida hasta BLK-F2-001). El *handler* fallaría cerrado en vez de borrar, y con eso se retiran las dos concesiones. Mientras tanto se quedan, documentadas aquí.
121. `PREGUNTA ABIERTA:` **¿La cancelación ARCO de `req.RequestNote` borra el texto de inmediato o bloquea hasta que deje de servir de soporte laboral?** 08 §4.10 («Solicitudes») dice «Bloqueo mientras sirvan de soporte laboral; luego se suprimen»; el *handler* de 33i-1e-2b supone que la cancelación borra el texto, y hoy falla cerrado. Propuesta: bloqueo mientras sirva de soporte (la supresión llega con el plazo de BLK-F2-001); el *handler* respondería el bloqueo y el procedimiento firmado de la nota sería el de la disociación por plazo.
122. `PREGUNTA ABIERTA:` **¿Se confirma que una tabla sin consumidor del DML directo puede salir de `TransitionalRetentionTables` antes de que exista su procedimiento firmado?** Es la lectura de esta parte (`SUPUESTO` de arriba). Si el dueño la rechaza, revertir esta parte devuelve las concesiones; ningún camino habilitado depende de ellas.

### Pendientes

- **33g-1f-2b:** las dos de `notif` (pregunta 120) y `compl.AuditEntryNetwork` (pregunta 118), y con ellas el retiro de lo que queda de la concesión directa; después, TST-119 (a), (f) y (h) sin la diferencia transitoria.
- **BLK-F2-001:** la disociación por plazo de las notas y del estado del marcaje (`retention.usp_DissociateEmployee`), la purga de los códigos de emparejamiento (R-OPS) y la del tenant (`PA-021-33`), cada una firmada.
- **Identidad y 33h/TST-098:** la atribución histórica de las notificaciones (pregunta 116), antes de su supresión por solicitud.

### Pruebas

Todas con SQL Server en Testcontainers, la base migrada por el DbMigrator real.

- **`TransitionalRetentionGrantTests.SEC_004_the_retired_transitional_grants_are_gone_for_a_real_login_of_the_role_and_its_signed_procedures_still_run`** (nueva, `TST-119`). En una base con todos los módulos de las doce tablas:
  - la lista es exactamente las tres;
  - el catálogo da al rol, fuera de `EXECUTE`, exactamente los nueve permisos de esas tres;
  - con la base como la dejó el migrador, la verificación no tiene hallazgos; con un `GRANT DELETE ON time.PunchLocation` devuelto a mano, tiene el hallazgo del rol;
  - con un inicio de sesión real del rol y el contexto del tenant, `SELECT`, `UPDATE` y `DELETE` sobre cada una de las nueve tablas retiradas dan 229;
  - el `DELETE` de control sobre las tres que se quedan funciona, y `retention.usp_FindEmployeeAccount` corre para el mismo inicio de sesión.
- **`TransitionalRetentionGrantTests.SEC_004_a_new_suppressible_table_…`** (ajustada): la tabla de control es `notif.Notification`, y `time.PunchNote`, Suppressible y fuera de la lista, no tiene DML directo.
- **`RetentionSignatureTests.SEC_004_retention_belongs_…`** (ajustada): en su base, las Suppressible con concesión son las dos de `notif`, y el rol no tiene nada sobre `time.PunchLocation`, `time.PunchNetwork`, `time.PunchNote`, `time.EmployeePunchState` ni `notif.MissingPunchEscalationNotice`.
- **`RetentionSuppressionTests.SEC_004_the_role_reaches_…`** (ajustada, TST-119 (j)): el rol recibe 229 en `SELECT`, `UPDATE` y `DELETE` directos de `time.PunchLocation` y `time.PunchNetwork`. Los procedimientos son el único camino.
- **Pruebas de esquema** (ajustadas, arriba): 229 para el rol y nada borrado.

No se registran requisitos en los gates. **Crédito, parcial y por tabla:**

- TST-119 (a), solo para las nueve Suppressible retiradas: con un inicio de sesión real, el `UPDATE` y el `DELETE` directos del rol (y su `SELECT`) dan 229;
- TST-119 (g), para una concesión retirada que se devuelve a mano: la verificación del migrador la encuentra;
- TST-119 (h), con la diferencia transitoria reducida a tres tablas: el catálogo muestra exactamente esos nueve permisos además de `EXECUTE`.

**No** se acreditan (a) «sobre cualquiera», (f) ni (h) sin la diferencia transitoria, porque quedan tres tablas con DML directo. Tampoco la supresión de ningún almacén nuevo, TST-073 ni TST-098.

**Mutaciones** (copia de respaldo con `cp`, reversión con `cp` y verificación con `cmp`; cada una se compila y se corre contra las clases indicadas):

| # | Mutación en `PermissionScriptBuilder` | Resultado |
|---|---|---|
| 1 | `time.PunchLocation` vuelve a la lista | Fallan `TransitionalRetentionGrantTests.SEC_004_the_retired_…`, `PunchSchemaTests.D34_the_location_…` y `RetentionSuppressionTests.SEC_004_the_role_reaches_…` (3 de 18) |
| 2 | `org.KioskPairingCode` vuelve a la lista | Fallan `TransitionalRetentionGrantTests.SEC_004_the_retired_…` y `KioskSchemaTests.The_application_writes_kiosks_…` (2 de 10) |
| 3 | `notif.Notification` sale de la lista (un retiro de más, que rompería un camino que borra) | Fallan los dos casos de `TransitionalRetentionGrantTests` y `NotificationRetentionTests.Under_the_retention_role_…` (3 de 7): retirar de más rompe el camino que borra con el rol, y las pruebas lo detectan |
| 4 | `HasTransitionalGrant` ignora la lista (toda Suppressible recibe la concesión) | Fallan los dos casos de `TransitionalRetentionGrantTests` y `RetentionSignatureTests.SEC_004_retention_belongs_…` (3 de 41) |

### Comandos y evidencia

Desde la raíz, con .NET 10 y Docker (25-dic-2026):

```text
dotnet build Jornada.slnx -c Release -warnaserror                -> Build succeeded, 0 Warning(s), 0 Error(s)
dotnet format Jornada.slnx --verify-no-changes --include <10 archivos C# tocados> -> sin cambios
dotnet test tests/Jornada.Modules.Compliance.Tests -c Release --no-build  -> 503/503
dotnet test tests/Jornada.ArchitectureTests -c Release --no-build         -> 241/241
dotnet test tests/Jornada.Repo.Tests -c Release --no-build                -> 42/42
Jornada.IntegrationTests -class TransitionalRetentionGrantTests           -> Total: 2, Failed: 0
Jornada.IntegrationTests -class Retention* -class DatabasePermissions* -class AuditTrail* -class PersonalData*
  -class ArcoAccessExport* -class NotificationRetention* -class AppendOnly* -class RlsCoverage*
  -class PunchSchemaTests -class KioskSchemaTests -class NotificationSchemaTests -class AttendanceEventSchemaTests
  -class RequestNoteSchemaTests -class CorrectionExportQueriesTests -class TransitionalRetentionGrantTests
  -class OrganizationRetentionTests -class SchedulingRetentionTests      -> Total: 205, Failed: 0
./Jornada.IntegrationTests -longRunning 300 (suite entera de integración) -> Total: 1491, Failed: 0 (2474 s)
python3 tools/check_banned_packages.py     -> OK (279 archivos de dependencias)
python3 tools/check_rf_tests.py            -> OK (TST-090, 25 RF)
python3 tools/check_sec_tests.py           -> OK (TST-093, 24 requisitos)
python3 tools/check_expand_contract.py --base origin/main --head HEAD -> OK (0 migraciones)
python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "<título>" -> OK
```

### Cambios a docs propuestos (PR de documentación aparte)

- **06 §8 (diferencia transitoria):** que la concesión directa del rol queda en `compl.AuditEntryNetwork`, `notif.Notification` y `notif.NotificationDelivery` y por qué; que una tabla sin consumidor la pierde (pregunta 122).
- **08 §4.10, «Solicitudes»:** aclarar si la cancelación de las notas de una solicitud es un bloqueo hasta el plazo o una supresión inmediata (pregunta 121).
- **08 §4.10, «Notificaciones e in-app»:** que la supresión por solicitud exige la atribución histórica del destinatario (pregunta 116), no el vínculo actual de la cuenta.
- **11 TST-119:** (a) y (h) sobre las tablas retiradas con un inicio de sesión real; (a) «sobre cualquiera», (f) y (h) sin la diferencia solo cuando la lista quede vacía.

### Rollback

Revertir los commits de esta parte. No hay migraciones de EF ni objetos nuevos. El siguiente despliegue con el código anterior vuelve a conceder `SELECT`, `UPDATE` y `DELETE` al rol sobre las nueve tablas, y su verificación los vuelve a esperar. Revertir amplía permisos, así que solo se hace si el dueño rechaza la pregunta 122. Desplegar el código nuevo sobre una base con las concesiones las quita en el mismo despliegue. Una base desplegada con este código y migrada después por el código anterior queda igual que antes de esta parte.

## 37. Supresión privilegiada: el retiro final de la concesión directa transitoria (parte 33g-1f-2b)

**Numeración.** §36 y las preguntas 120 a 122 son de 33g-1f-2a (PR #527, con el seguimiento de #528). Esta sección es §37; no abre preguntas nuevas (la siguiente sería la 123).

**Base.** `main` en `f2acf0a9` (con #528). Fuentes: las recomendaciones técnicas delegadas del 25-dic-2026 que resuelven las preguntas 118 y 119 ([#525](https://github.com/Eduard0corona/ChecadorDigital/pull/525#issuecomment-8055122155)) y 120 a 122 ([#527](https://github.com/Eduard0corona/ChecadorDigital/pull/527#issuecomment-8058880566)), y la nota de trazabilidad del dueño en #529. Además: PA-107 (#515), ADR-IMP-015 (punto 3), 06 §8, 08 §4.4 y §4.10, TST-046 y TST-119 de 11, y las resoluciones de las preguntas 110 a 117.

**Estado implementado frente a la recomendación.** Lo que sigue es lo que hace el código de esta parte. La recomendación pide además cosas que esta parte **no** construye, porque dependen de lo que todavía no existe: el borrado firmado de las notificaciones (la atribución histórica de identidad y 33h/TST-098; la política de BLK-F2-001; los holds dentro del procedimiento, preguntas 111 y 114), la purga de R-AUD y la validación legal de D56, que sigue pendiente. Ningún *host* se habilita y no se tocan los documentos normativos.

Segunda y última rebanada de 33g-1f-2. `jornada_retention_role` tenía `SELECT`, `UPDATE` y `DELETE` directos sobre tres tablas. **Esta parte las retira y deja vacía la lista congelada**: el rol solo tiene `EXECUTE`, procedimiento por procedimiento.

### Inventario de los consumidores (revisado en `src/` y `tests/` sobre `f2acf0a9`)

| Tabla | Consumidor del DML directo antes de esta parte | Qué pasa ahora | Decisión |
|---|---|---|---|
| `compl.AuditEntryNetwork` | Ninguno en `src/`: `AuditEntryNetworkHandler` no borra y la frontera de 33g-1f-1 rechaza todo. En `tests/`, `AuditTrailTests` (TST-046) borraba la red con el rol antes de la ayuda firmada de purga, y `RetentionAuditNetworkSuppressionTests` afirmaba el `DELETE`. | TST-046 prueba el 229 del rol y la llave foránea y la cabeza con dos procedimientos firmados **de prueba**, marcados como estructurales. | **Se retira** (pregunta 118) |
| `notif.Notification` | `NotificationRecordsHandler.EraseAsync` borraba entregas y notificaciones con `ExecuteDeleteAsync`, tras encontrar al usuario por el vínculo actual de la cuenta. | Los dos *handlers* llaman a `retention.usp_SuppressNotifications` antes de leer nada, que rechaza. Se quitó el borrado de EF. | **Se retira** (pregunta 120) |
| `notif.NotificationDelivery` | El mismo *handler*; el de las entregas devolvía un resultado vacío. | El *handler* de las entregas llama él mismo a la frontera: ningún resultado vacío oculta el rechazo de la otra tabla. | **Se retira** (pregunta 120) |

La verificación del migrador (`RetentionSignatureReader`) sigue derivando lo que espera de `PermissionScriptBuilder.HasTransitionalGrant`, así que con la lista vacía no espera DML directo sobre ninguna tabla. Se conservó la lista como conjunto vacío congelado y el verificador estricto: una concesión devuelta a mano sobre cualquier tabla es un hallazgo que detiene el despliegue, y el siguiente despliegue la revoca (probado con el estado N-1 y un segundo despliegue idempotente).

### Qué construye 33g-1f-2b

| Pieza | Archivos | Qué hace |
|---|---|---|
| La frontera de las notificaciones | `db/retention/usp_SuppressNotifications.sql`, `db/retention/inventory.json`, ADR-IMP-015 | Procedimiento firmado con su certificado `retention_sign_notification_guard` (`PerDeployment`): `SELECT` por columnas de `compl.RetentionRun` (`Id`, `TenantId`, `Status`), `compl.ArcoRequest` (`Id`, `TenantId`, `Status`) y `compl.ArcoResolution` (`TenantId`, `ArcoRequestId`, `CanonicalJson`). Nada sobre `notif`, identity, la bitácora ni los holds. Orden: parámetros (52001), contexto de tenant (52000), transacción y candado de los legal holds del tenant (52002). La rama ARCO valida que la solicitud exista en el tenant con su resolución autorizada, que la resolución ordene una sola vez `Notifications`/`Suppress` y que la solicitud esté respondida, y después rechaza hasta la atribución histórica del destinatario. La rama de la corrida valida que exista y esté en curso, y después rechaza hasta BLK-F2-001. Cada caso tiene su 52002 con su mensaje, sin datos personales ni ids. |
| La lectura de la frontera | `src/Modules/Notifications/.../Retention/SignedNotificationSuppressionReader.cs`, `NotificationsModule.cs` | Llama al procedimiento en la transacción del comando (`RetentionProcedureReader.Command`) y nunca devuelve: si el procedimiento terminara sin rechazar, lanza, de modo que ningún camino responde `Deleted`, `AlreadyDone`, un conteo ni un resultado vacío. |
| Los *handlers* | `NotificationStoreHandler.cs`, `NotificationHandlers.cs` | `SuppressAsync` y `ExpireAsync` de los dos almacenes llaman a la frontera primero, simulacro incluido, antes de cualquier lectura de EF, del vínculo actual (`IRecipientQueries`) o de los holds. La medida distinta de `Delete` sigue rechazándose antes. El acceso y la entrega no cambian. |
| La concesión | `PermissionScriptBuilder.cs`, `RetentionSignatureReader.cs` (comentarios) | `TransitionalRetentionTables` queda vacía. |
| La nota de solicitud | `RequestsHandlers.cs`, `RequestsStoreHandler.cs` | `RequestNoteHandler.SuppressAsync` responde `NotApplicable(LegalObligation)`, el contrato que ya usan los demás almacenes de solicitudes: la cancelación no procede mientras la nota sirva de soporte laboral y el bloqueo de la resolución lo registra. Sin lecturas ni holds. Se quitó el `SuppressionPending` que ya nadie usaba. |
| Comentarios | `usp_SuppressAuditEntryNetworks.sql`, `Notification.cs`, `NotificationDelivery.cs` | Ya no dicen que el rol borra directamente. |

Sin migraciones de EF, endpoints, cambios al OpenAPI, tablas, paquetes ni referencias. `table-classes.json` y los `packages.lock.json` no cambian. El inventario crece de 17 a 18 procedimientos.

### Decisiones y `SUPUESTO:`

- **Pregunta 118, aplicada.** El rol real recibe 229 en `UPDATE` y `DELETE` de la red, con y sin `Jornada.PurgeMode`, y también en `SELECT`. TST-046 prueba la llave foránea (547 al purgar una entrada con red) y la cabeza que queda con dos procedimientos firmados que solo crea la prueba (`AppendOnlyTests.CreateSignedPurgeProceduresAsync`, uno por tabla). Su comentario dice que son estructurales y no acreditan la purga de R-AUD. `RetentionAuditNetworkSuppressionTests` afirma que el rol no tiene nada sobre la tabla; el `DELETE` que concede a mano al usuario del certificado en su caso negativo no es un permiso del despliegue. R-AUD no se habilita.
- **Pregunta 119, sin cambio de código.** La ejecución original sigue inmutable e idempotente (PA 113, 33g-1f-1): `PA_115_…` ya prueba que repetir `Network/Suppress` devuelve `AlreadyDone` con el mismo resultado. Una excepción futura será otra operación con su propia autorización.
- **Pregunta 120, aplicada.** `SUPUESTO:` **la frontera autoriza antes de diferir.** Así «operación sin autorización» se distingue de «diferida», y la solicitud válida tiene su propio 52002, como pide la resolución.
- `SUPUESTO:` **una corrida se acepta con o sin fecha de corte.** La selección por personas (`OfSubjects`) no trae corte, y también debe llegar a la frontera en vez de dar un 52001 engañoso. Una solicitud con fecha de corte sí es 52001.
- `SUPUESTO:` **el parámetro `@NotificationIds` existe y no se usa.** Fija la firma del procedimiento para cuando borre; hoy, con ids o sin ellos, la respuesta es la misma.
- `SUPUESTO:` **la frontera no lee `compl.ArcoCommandRun` ni coteja el SHA-256 de la resolución.** Lo hace la tubería antes de llamar a los *handlers*; leerlo aquí daría más privilegio al certificado sin cambiar la respuesta, que es un rechazo.
- `SUPUESTO:` **se quitó el borrado con EF** en vez de dejarlo inalcanzable, como en 33g-1f-1. Cuando la supresión se habilite, irá dentro del procedimiento firmado (entregas antes que su notificación, misma transacción, holds bajo el candado).
- `SUPUESTO:` **el acceso sigue usando el vínculo actual de la cuenta**, con la identidad de la aplicación, y no se acredita exhaustivo (pregunta 116). La pregunta 120 pide mantenerlo aparte.
- **Pregunta 121, aplicada.** `SUPUESTO:` **el bloqueo se responde con `NotApplicable(LegalObligation)`**, el contrato existente de «la cancelación no procede; el bloqueo de la resolución lo registra». No hay un valor nuevo de contrato ni un bloqueo simulado: hoy la única capacidad es registrar la resolución. El texto, la sal y el compromiso se conservan; la supresión llega con la disociación firmada por plazo (BLK-F2-001), y una excepción para una nota sin soporte laboral exige una norma verificable.
- **Pregunta 122, aplicada.** Se mantiene #527, y la lista llega a vacía en esta parte. No se registran requisitos nuevos en los *gates*.
- **Nombres de las pruebas.** Se renombraron las que el retiro vuelve falsas y se conservaron los prefijos que leen los *gates*:
  - `AuditTrailTests.SEC_005_an_audit_entry_is_append_only_and_the_retention_role_has_no_direct_dml_on_its_network`;
  - `NotificationSchemaTests.SEC_005_of_a_notification_only_its_read_mark_and_the_status_of_its_deliveries_change_and_the_retention_role_has_no_direct_dml_on_them`;
  - `RequestsHandlersTests.PRV_020_the_cancellation_of_a_step_a_note_a_delegation_an_escalation_a_request_or_its_event_does_not_apply_while_it_supports_the_record_and_none_asks_a_hold`;
  - `TransitionalRetentionGrantTests.SEC_004_no_suppressible_table_gets_direct_dml_and_a_grant_given_back_by_hand_is_revoked_by_the_next_deployment`;
  - `MissingPunchEscalationNoticeTests.When_the_notifications_go_at_their_term_the_notice_stays_so_the_event_again_gives_no_second_notice_and_the_handler_deletes_nothing_without_its_boundary`.

  Los mensajes «only the retention role deletes …» de `KioskSchemaTests`, `NotificationSchemaTests`, `PunchSchemaTests`, `AppendOnlyTests` y los comentarios de `AttendanceEventSchemaTests` dicen ahora que el rol no tiene DML directo. Las tablas de trazabilidad de las notas de BLK-F1-003 y BLK-F1-021 citan los nombres nuevos.

### Preguntas abiertas

Ninguna nueva. Las preguntas 118 a 122 quedan resueltas por las recomendaciones delegadas citadas arriba. Siguen abiertas fuera de esta parte la atribución histórica (pregunta 116, identidad y 33h/TST-098) y la política de BLK-F2-001 (preguntas 110, 112 y 117).

### Pendientes

- **Identidad, 33h/TST-098 y BLK-F2-001:** el borrado firmado de las notificaciones y sus entregas. Necesita la atribución histórica, el corte autorizado, los holds revalidados dentro del procedimiento bajo el mismo candado (preguntas 111 y 114) y resultados por almacén sin doble conteo.
- **BLK-F2-001:** la purga de R-AUD por su camino firmado (la red antes que la entrada), la disociación por plazo de las notas y del estado del marcaje, la purga de los códigos de emparejamiento y la del tenant.
- **33g-2:** TST-073. **Validación legal de D56:** pendiente.

### Pruebas

Todas las de integración corren con SQL Server en Testcontainers, sobre la base migrada por el DbMigrator real.

- **`NotificationRetentionTests`** (reescrita, `TST-119`), con un inicio de sesión real del rol:
  - `TST_119_e_the_signed_boundary_refuses_both_branches_…`:
    - 229 para la identidad de la aplicación;
    - 52001 en cada combinación inválida y 52000 sin contexto o con el de B;
    - 52002 de candado sin el candado o sin transacción;
    - 52002 de autorización para una solicitud desconocida, una de B, una que solo ordena `Location`, un acceso y una solicitud cerrada;
    - 52002 diferido para la solicitud válida, con ids y sin ellos, y sin ids ni datos personales en el mensaje;
    - 52002 diferido para la corrida en curso (con corte, sin corte, con ids y con un corte lejano) y 52002 de estado para una corrida terminada o inexistente.

    Cada respuesta contiene su mensaje y ninguno de los otros. El catálogo del certificado tiene exactamente sus nueve columnas. Con un `DELETE` residual concedido a mano al certificado, la frontera rechaza igual. Las filas de A y B quedan intactas.
  - `SEC_004_a_real_login_of_the_retention_role_has_no_direct_dml_on_the_notifications_…`: 229 en `SELECT`, `UPDATE` y `DELETE` de las dos tablas, con y sin `Jornada.PurgeMode`.
  - `PA_120_through_the_pipeline_with_a_real_login_…`: por la tubería (`ExecuteArcoMeasureCommand` y `ExpirePersonalDataCommand`), simulacro y real, con los *recipients* reales de Organization. La respuesta es el 52002 de la frontera, no el 229 de `identity.TenantMembership`, así que el vínculo actual nunca se alcanza. Un reintento tras la reversión responde igual. No quedan ejecución, `PurgeLogEntry`, entrada de bitácora ni cambio del resumen de la corrida, y las filas de A y B quedan intactas.
  - `PA_120_each_store_asks_the_boundary_itself_…`: cada *handler*, en la unidad de trabajo con el candado, con un `IRecipientQueries` y unos holds que registran lo que se les pregunta. Supresión, plazo por edad y por personas, simulacro y real: el 52002 de su rama. Sin el candado, el de candado. Nunca se pregunta por la cuenta ni por un hold.
  - `The_access_still_delivers_…`: el acceso de las dos tablas sigue entregando, con un hold incluido.
- **`NotificationHandlersTests`** (Notifications): fuera de un comando, la supresión y el plazo de los dos almacenes (simulacro y real, por trabajador, por usuario y por edad) fallan antes de preguntar la cuenta o un hold. El acceso y la entrega de un trabajador sin cuenta siguen vacíos.
- **`AuditTrailTests.SEC_005_…_no_direct_dml_on_its_network`** (TST-046, arriba) y **`RetentionAuditNetworkSuppressionTests.PA_115_…`** (el rol sin nada sobre la tabla).
- **`TransitionalRetentionGrantTests`**: la lista vacía; ninguna Suppressible, nueva o reclasificada, recibe DML directo; el estado N-1 (los tres permisos en las dos tablas de `notif`) y una concesión residual en otra tabla desaparecen con el despliegue, y un segundo despliegue es idempotente; el catálogo del rol no tiene nada fuera de `EXECUTE`; la verificación encuentra una concesión devuelta en `time.PunchLocation`, `compl.AuditEntryNetwork`, `notif.Notification` o `notif.NotificationDelivery`; 229 en las doce tablas para un inicio de sesión real, y `usp_FindEmployeeAccount` sigue corriendo.
- **`RetentionSignatureTests`**, **`RetentionReadsTests`** (18 procedimientos, cada certificado con sus columnas exactas), **`NotificationSchemaTests`**, **`KioskSchemaTests`** (229 y mensajes).
- **`MissingPunchEscalationNoticeTests.When_the_notifications_go_at_their_term_the_notice_stays_…`** (renombrada de `The_term_of_90_days_deletes_…`, que dependía del borrado con EF): el *handler* falla cerrado y la notificación queda; el borrado al plazo lo escribe el dueño de la base en la prueba, no un camino del producto, y el aviso se queda sin un segundo aviso.
- **`RequestsHandlersTests.PRV_020_…`** (Requests) y **`ArcoAccessExportTests.Requests`**: la cancelación de la nota responde `NotApplicable(LegalObligation)`, simulacro o real, con hold o sin él, sin leer filas ni preguntar holds.

**Crédito, solo en parte:**

- TST-119 (a) sobre las doce tablas de PA-107, con un inicio de sesión real;
- TST-119 (h) sin la diferencia transitoria: el catálogo del rol sin nada fuera de `EXECUTE`;
- TST-119 (e) de la frontera de las notificaciones: el rechazo con el 52002 de cada rama.

**No** se acreditan:

- TST-119 (f), ni (a) y (h) para tablas futuras;
- la supresión de las notificaciones ni la purga de R-AUD;
- TST-073 ni TST-098;
- TST-046 como purga real.

**Mutaciones** (copia de respaldo con `cp`, reversión con `cp` y verificación con `cmp`; cada una se compila con `-warnaserror` y se corre contra las clases indicadas):

| # | Mutación | Resultado |
|---|---|---|
| 1 | La rama ARCO de `usp_SuppressNotifications` devuelve (`RETURN`) en vez de lanzar el diferido | Fallan `TST_119_e_…` y los dos `PA_120_…` (3 de 5) |
| 2 | La rama de la corrida no lanza su diferido | Fallan `TST_119_e_…` y los dos `PA_120_…` (3 de 5) |
| 3 | Se quita la comprobación del candado y la transacción | Fallan `TST_119_e_…` y `PA_120_each_store_…` (2 de 5) |
| 4 | Se quita la autorización de la resolución (la orden única de `Notifications`/`Suppress`) | Falla `TST_119_e_…` (1 de 5) |
| 5 | El certificado recibe `DELETE` sobre `notif.Notification` en el inventario | Falla `TST_119_e_…` (catálogo exacto) |
| 6 | `notif.Notification` vuelve a la lista | Fallan `NotificationSchemaTests.SEC_005_…`, `RetentionSignatureTests.SEC_004_retention_belongs_…`, `NotificationRetentionTests.SEC_004_…` y los dos de `TransitionalRetentionGrantTests` (5 de 55) |
| 7 | `compl.AuditEntryNetwork` vuelve a la lista | Fallan `AuditTrailTests.SEC_005_…`, `RetentionAuditNetworkSuppressionTests.PA_115_…` y los dos de `TransitionalRetentionGrantTests` (4 de 11) |
| 8 | La supresión del *handler* no llama a la frontera y devuelve un resultado vacío | Fallan 2 de `NotificationHandlersTests` y los dos `PA_120_…` |
| 9 | La cancelación de la nota devuelve `PersonalDataResult.Of()` (vacío) | Fallan `RequestsHandlersTests.PRV_020_…` y `ArcoAccessExportTests.D28_under_a_legal_hold_…` |

### Comandos y evidencia

Desde la raíz, con .NET 10 y Docker (25-dic-2026):

```text
dotnet restore Jornada.slnx --locked-mode                                   -> OK
dotnet build Jornada.slnx -c Release --no-restore -warnaserror              -> Build succeeded, 0 Warning(s), 0 Error(s)
dotnet format Jornada.slnx --verify-no-changes --include <25 archivos C# tocados> -> sin cambios
dotnet test --project tests/<proyecto> -c Release --no-build (todas las suites unitarias):
  Notifications 443/443, Requests 232/232, Compliance 503/503, Architecture 241/241, Repo 42/42, Api 316/316,
  Application 97, Attendance 656, Organization 750, Platform 477, Reporting 606, Scheduling 655, TimeTracking 539,
  ServiceDefaults 479, SharedKernel 425, Verifier 122, Verifier.Cli 178                            -> 0 fallas
Jornada.IntegrationTests -class NotificationRetentionTests                 -> Total: 5, Failed: 0
Jornada.IntegrationTests -class NotificationRetentionTests -class AuditTrailTests -class RetentionAuditNetworkSuppressionTests
  -class TransitionalRetentionGrantTests -class RetentionSignatureTests -class RetentionReadsTests -class KioskSchemaTests
  -class NotificationSchemaTests -class ArcoAccessExportTests                -> Total: 114, Failed: 0
./Jornada.IntegrationTests -longRunning 300 (suite entera de integración)  -> Total: 1491, Failed: 1 (2015 s): MissingPunchEscalationNoticeTests.The_term_of_90_days_deletes_…,
  que dependía del borrado por plazo con EF; reescrita y vuelta a correr:
Jornada.IntegrationTests -class MissingPunchEscalationNoticeTests -class TransitionalRetentionGrantTests -class PunchSchemaTests
  -class AttendanceEventSchemaTests -class AppendOnlyTests                    -> Total: 35, Failed: 0
python3 tools/check_banned_packages.py     -> OK (279 archivos de dependencias)
python3 tools/check_rf_tests.py            -> OK (TST-090, 25 RF)
python3 tools/check_sec_tests.py           -> OK (TST-093, 24 requisitos)
python3 tools/check_expand_contract.py --base origin/main --head HEAD -> OK (0 migraciones)
python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "<título>" -> OK
```

### Cambios a docs propuestos (PR de documentación aparte)

- **06 §8 (diferencia transitoria):** que terminó; el rol solo tiene `EXECUTE` y cada capacidad nueva entra por el inventario de procedimientos con permisos mínimos por columna y operación.
- **08 §4.10, «Notificaciones e in-app»:** que la supresión por solicitud exige la atribución histórica del destinatario, no el vínculo actual, y que hoy falla cerrada.
- **08 §4.10, «Solicitudes»:** que la cancelación de una nota es un bloqueo mientras sirva de soporte laboral (pregunta 121).
- **11 TST-046:** que la purga de R-AUD irá por un camino firmado y que el rol no tiene DML directo sobre la red. **11 TST-119:** (a) y (h) sin la diferencia ya se pueden probar sobre la lista vacía.

### Rollback

Revertir los commits de esta parte. No hay migraciones de EF.

- **Antes de desplegar el código anterior en una base ya desplegada:** el migrador nunca quita lo que no está en su inventario, y la verificación detendría el despliegue por el procedimiento que sobra. Como en §30 y §35, se quitan a mano `DROP SIGNATURE`, `DROP USER` y `DROP CERTIFICATE` de `retention_sign_notification_guard`, y luego `DROP PROCEDURE retention.usp_SuppressNotifications`.
- **Qué deja el despliegue con el código anterior:** vuelve a conceder al rol `SELECT`, `UPDATE` y `DELETE` sobre las tres tablas, que su verificación vuelve a esperar. Los *handlers* vuelven a borrar con EF, aunque el *host* siga apagado.
- **Por qué no conviene:** revertir amplía permisos, y la pregunta 122 pide no ampliar permisos como rollback.
- **Alternativa recomendada:** corregir hacia adelante. Si la frontera misma fallara, basta con quitarla del inventario (y de la base, a mano, como arriba) y dejar la lista vacía: los *handlers* seguirían fallando cerrados, porque no encontrarían el procedimiento.
- **Despliegues mezclados:** desplegar el código nuevo sobre una base con las concesiones las quita en el mismo despliegue.
