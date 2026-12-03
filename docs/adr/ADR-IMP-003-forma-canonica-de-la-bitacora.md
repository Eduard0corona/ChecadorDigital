# ADR-IMP-003 · La bitácora de auditoría se encadena con `jornada-audit/v1`

## Contexto

- 05 §5.2 dice que la bitácora `AuditEntry` tiene "su propia cadena por tenant (mismo algoritmo)". SEC-045 la pide append-only, con cadena de hashes y anclada a diario. 05 §5.6 pone su cabeza en cada `anchor.json` (`"audit":{"seq","entryHash"}`), y 06 la guarda en `integ.DailyAnchor` (`AuditSeq`, `AuditEntryHash`).
- 06 ENT-AuditEntry fija las columnas de `compl.AuditEntry`: `Seq`, `OccurredAtUtc`, el actor (`ActorKind`, `ActorUserId`, `ActorRole`, `SupportGrantId`), `Action`, `EntityType`, `EntityId`, `ScopeJson`, `ChangesJson`, `Reason`, `IpCommitment`, `PrevHash` y `EntryHash`. 06 ENT-AuditChainHead fija su cabeza por tenant (`LastSeq`, `LastEntryHash`).
- Lo que el paquete **no** fija:
  - **la forma canónica de una entrada de la bitácora.** El sobre de `jornada-ledger/v1` (06 §5.3) lleva `employer`, `employee`, `type`, `source` y `body`, que la bitácora no tiene;
  - **su génesis.** La de `jornada-ledger/v1` nombra a un trabajador, y la bitácora es una por tenant;
  - **dónde viven sus bytes.** `integ.LedgerEntry` guarda `CanonicalBytes`; `compl.AuditEntry` no tiene esa columna.
- `jornada-ledger/v1` queda congelada con BLK-F1-003 (RT-04). Agregarle un segundo sobre la cambiaría después de congelada, y un verificador de esa versión tendría que aceptar dos formas de entrada.
- AI-01 §1.3: ante una regla que falta, la opción conservadora, con `SUPUESTO:` y `PREGUNTA ABIERTA`.

## Decisión

1. **Una especificación hermana, `jornada-audit/v1`, en la misma librería (`src/Tools/Jornada.Verifier`).**
   - Usa el mismo algoritmo: `entryHash = SHA-256(prevHash ‖ UTF-8(JCS(entry)))`, con la misma forma canónica restringida (05 §5.3), los mismos 32 bytes y las mismas rupturas (`ChainBreak`).
   - Lo único propio es el sobre y la génesis.
2. **Génesis por tenant:** `SHA-256(UTF-8("jornada-audit/v1|genesis|" + tenantId))`, con el UUID en minúsculas.
   - Nombra la especificación, igual que la de `jornada-ledger/v1`. Así una entrada de una cadena nunca verifica en la otra.
   - `integ.AuditChainHead` no tiene columna `GenesisHash`: la génesis se recalcula a partir del tenant.
3. **Sobre:** `{"v":1,"tenant","seq","occurredAt","actor":{"kind","user","role","supportGrant"},"action","entity":{"type","id"},"scope","changes","reason","ipCommitment"}`.
   - Cada clave es una columna de 06, así que los bytes se **reconstruyen desde la fila** (`AuditEntryV1.Canonicalize`) y la tabla no guarda copia de ellos.
   - `scope` y `changes` son el JSON de `ScopeJson` y `ChangesJson`: un objeto o `null` y un arreglo o `null`. El verificador no los interpreta.
   - `ipCommitment` va en hex minúscula, el mismo formato que los hashes en la API.
   - Los nombres y el id de la entidad tienen la forma y el largo de su columna. El tipo de actor tiene hasta 16 caracteres; el rol, hasta 32; la acción y el tipo de entidad, hasta 64. El id de la entidad es ASCII imprimible sin espacios, de 1 a 64 caracteres.
   - La IP nunca entra a la cadena: solo su compromiso. La IP vive en `compl.AuditEntryNetwork` y se borra al año (08 D13).
4. **Mismas pruebas que la cadena de jornada (TST-044):**
   - vectores dorados en `tests/Jornada.Verifier.Tests/vectors/audit-v1/`: una bitácora de 5 entradas y 47 casos (12 rupturas, 32 sobres inválidos, la bitácora intacta, un rango y la bitácora sin cabeza), cada uno con su primera ruptura o su validez;
   - el verificador Python de referencia los recalcula en CI con su propia implementación del sobre;
   - el paso de CI elige la especificación por el campo `spec` de los vectores.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Meter la bitácora en `jornada-ledger/v1` (un `type` más con un `employee` vacío o el tenant como trabajador) | Cambia una especificación congelada, rompe la regla de que `employee` es un UUID de trabajador y mezcla dos cadenas que 05 §5.2 separa |
| Guardar los bytes canónicos en una columna nueva de `compl.AuditEntry` | 06 no la tiene. Las columnas ya son todo el contenido: con el sobre igual a la fila, un cambio en cualquier columna rompe el hash sin duplicar datos. Si el dueño la prefiere, es una columna aditiva |
| Hashear las columnas concatenadas, sin JCS | Sería otro algoritmo, y 05 §5.2 dice "mismo algoritmo". Además, `ScopeJson` y `ChangesJson` dependerían de cómo la base escribe el JSON |
| Génesis sin nombre de especificación (`SHA-256(tenantId)`) | Una entrada de jornada y una de bitácora podrían compartir un punto de partida. Con el nombre, cada cadena tiene un dominio propio |

## Consecuencias

- **Positivas:**
  - la bitácora se verifica con la misma librería, las mismas rupturas y el mismo recorrido que la cadena de jornada (`ChainWalk`, compartido);
  - una purga de R-AUD (`retention.usp_PurgeAuditOlderThan`, que conserva la cabeza anclada) se verifica con el rango `fromSeq` + `previousEntryHash`, igual que un rango de la cadena de jornada;
  - el acceso asistido (RF-ADM-017 CA2) queda en los bytes: `actor.kind = "Support"` con su `supportGrant`. Borrarlo rompe el hash.
- **Negativas:**
  - es una especificación más que mantener y congelar. Un cambio incompatible es `v:2`, con vectores nuevos y otro ADR;
  - reconstruir los bytes exige que `ScopeJson` y `ChangesJson` vuelvan de la base con los mismos valores. Por eso se guardan como texto canónico y se vuelven a canonizar al leer (parte 3c-2);
  - `jornada-verify` (BLK-F1-031) tendrá que leer la bitácora del paquete de exportación si el dueño la incluye.

## Estado

Propuesto, 2026-12-03 (BLK-F1-003 parte 3c-1). Lo decide el dueño (`PREGUNTA ABIERTA` en el PR y en la nota del bloque). La forma canónica de la bitácora va como propuesta para 05 §5.2 y 06 §5.3, en un PR de documentación.

## Trazabilidad

BLK-F1-003; SEC-045; RF-ADM-017 (CA1, CA2); RNF-023; TST-044; 05 §5.2, §5.3, §5.6; 06 ENT-AuditEntry, ENT-AuditChainHead, ENT-AuditEntryNetwork; 08 D13; RT-04; ADR-IMP-002 (la librería que comparten el escritor y el verificador).
