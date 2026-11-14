# ADR-003 — Cadena de hashes por trabajador, raíz Merkle diaria por razón social y anclaje WORM; Ledger tables descartadas en el MVP

> **Metadatos de decisión (D46):** estado **Aceptado** · `decisionOwner`: dueño del producto · `decisionId`: D13 · `principle`: aprobado · `mechanism`: aprobado (cadena de hashes + anclaje diario WORM; NOM-151 en Fase 2) · `approvedScope`: Cadena de hashes y anclaje diario WORM en el MVP; NOM-151 como add-on de Fase 2. Algoritmo y granularidad: detalle técnico de este ADR · `acceptedAt`: 2026-11-13 · `approvalRef`: `../registro-de-aprobaciones.md` §1 (aprobado en sesión; firma pendiente, D49)

## Contexto

- El registro hace prueba plena si fue **acordado** (LFT 132 fr. XXXIV). Ante un perito (836-D) hay que demostrar integridad, fecha cierta y trazabilidad de las correcciones (01 §3.10, NRM-009..012).
- D13 decide para el MVP una cadena de hashes propia con anclaje diario en Blob WORM, y deja la NOM-151 para Fase 2.
- 08 §4.5 evaluó las Ledger tables de Azure SQL: impiden borrar historial y hacer TRUNCATE, no se pueden revertir y chocan con la supresión (LFPDPPP art. 10) y con la baja de tenants.
- La ventana pico concentra 25,000 trabajadores de un tenant en 15 minutos (02 §9).

## Decisión

1. **Eventos append-only** (`time.Punch`, `PunchStatusChange`, `PunchCorrectionEvent`, `AgreementAcceptance`, `TimesheetAcknowledgement`, `AuditEntry`, `integ.LedgerEntry`…): `DENY UPDATE/DELETE`, triggers `INSTEAD OF` y auditoría SQL de DML con alerta.
2. **Especificación `jornada-ledger/v1`:** JSON canónico RFC 8785 restringido (sin floats, claves ASCII, enteros seguros). `entryHash = SHA-256(prevHash ‖ UTF-8(JCS(entry)))`, con génesis por (tenant, trabajador). La cadena registra marcajes, intentos, cambios de estado, señales, correcciones (propuesta, respuesta, resolución), conformidades, aceptaciones de convenio y consentimientos. Lo derivado (`WorkdayRecord`) no entra.
3. **Una cadena por (tenant, trabajador):** se serializa por trabajador con `UPDLOCK` sobre `integ.ChainHead` y una clave única `(TenantId, EmployeeId, Seq)`. Como bitácora aparte, `AuditEntry` tiene una cadena por tenant.
4. **Raíz diaria:** el día es el UTC de `recordedAt`. Las hojas, una por cada par (razón social, trabajador) con actividad, contienen el último `seq` y su `entryHash`. El árbol sigue RFC 6962 §2.1, con prefijos de dominio 0x00/0x01. Un documento `anchor.json` por tenant y día incluye las raíces por razón social, la cabeza de la bitácora, `tenantRoot` y `prevAnchorSha256`, que encadena los anclajes.
5. **Anclaje WORM:** una cuenta de Storage ZRS separada, en un grupo de recursos con lock, con política de inmutabilidad por tiempo **bloqueada** de 10 años (extensible). Solo la identidad del Worker escribe. El DBA y los operadores no tienen rol de escritura.
6. **Verificación:** `VerifyIntegrityJob` corre a diario (todo lo nuevo, más un recorrido completo semanal) y la auditoría SQL alerta de forma continua. `jornada-verify` es una CLI abierta (MIT) que funciona offline y online. Hay una página pública `/verify` y un verificador Python de referencia con vectores dorados en CI.
7. **Ledger tables:** **no se usan en el MVP.** `integ.LedgerEntry` se diseña compatible (solo datos seudónimos, solo columnas nuevas que acepten nulos, tipos admitidos) para el spike de Fase 2 (SEC-010).
8. **Gancho NOM-151:** `ITimestampAuthority` sella la raíz diaria (por razón social o por tenant) en Fase 2. Al PSC solo sale el hash.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Cadena por (tenant, día) | Contención en el pico (una fila serializa todo el tenant); exportar a un trabajador exige incluir hashes de terceros |
| Ledger tables para todo | Imposible suprimir o hacer baja de tenant; sin vuelta atrás; fricción con EF y DACPAC; el digest no se verifica fuera sin el motor |
| Azure Confidential Ledger para los digests | Disponibilidad en Mexico Central no verificada; otra dependencia; el WORM de Blob cumple el objetivo |
| Blockchain pública | Costo, volatilidad, percepción y un aporte legal dudoso; un sello RFC 3161 o NOM-151 es el estándar mexicano |
| NOM-151 por marcaje | Costo prohibitivo; la raíz diaria da fecha cierta a todos los eventos del día |

## Consecuencias

- **Positivas:** un perito verifica sin acceso a la base. La manipulación por RH, por el DBA o con una base restaurada se detecta e indica la primera ruptura. La cadena es compatible con la disociación (ADR-004). Exportar un solo trabajador no expone a otros.
- **Negativas:** una lectura con bloqueo y dos escrituras extra por hecho. La canonicalización es una especificación que no puede cambiar sin versión. Los anclajes acumulan unos 550,000 blobs pequeños al año en el año 3. Las hojas WORM conservan UUIDs seudónimos aun después de disociar, lo que debe declararse.
- **Riesgo residual:** la colusión de un operador con permisos sobre la cuenta WORM y sobre la base. Se mitiga con separación de funciones, PIM y alertas, y en Fase 2 con un testigo externo (RFC 3161 o NOM-151).

## Estado

**Aceptado** — 13-nov-2026 · v0.2 · actor: dueño del producto · decisión D13 (NOM-151 como add-on de Fase 2).

## Trazabilidad

D13, D14; NRM-009, NRM-010, NRM-012, NRM-013, NRM-017; SEC-005, SEC-006, SEC-007, SEC-008, SEC-009, SEC-010; RNF-023, RNF-026; RF-MAR-017, RF-AUT-003, RF-AUT-004; 08 §4.5; 05 §5.
