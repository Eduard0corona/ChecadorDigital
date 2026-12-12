# ADR-IMP-009 · El anclaje diario se escribe con `jornada-anchor/v1`

## Contexto

- 05 §5.6 y ADR-003 (decisiones 4 y 5) fijan el anclaje diario:
  - el lote es el día **UTC** de `recordedAt`;
  - hay una hoja por par razón social–trabajador con actividad: `SHA-256(0x00 ‖ UTF-8(JCS({"employee","seq","entryHash"})))`, con el último `seq` del día;
  - el árbol es el de RFC 6962 §2.1, con las hojas ordenadas por `employee`; el árbol vacío es `SHA-256("")`;
  - el documento `anchor.json` es JCS, con las claves `v`, `tenant`, `date`, `basis`, `prevAnchorSha256`, `employers[{employer,leafCount,root}]`, `audit{seq,entryHash}`, `tenantRoot`, `generatedAt` y `generator`;
  - `tenantRoot` es el Merkle de "las raíces de razón social más la cabeza de la bitácora", y `prevAnchorSha256` encadena los documentos;
  - se escribe un documento aunque no haya actividad;
  - las rutas son `anchors/v1/{tenantId}/{yyyy}/{MM}/{dd}/anchor.json` y `…/leaves/{employerId}.jsonl.gz`.
- 06 guarda la copia de búsqueda: `integ.DailyAnchor` (con `AuditSeq`, `AuditEntryHash` y `Generator` vc(48)) e `integ.DailyMerkleRoot` (con `LeafCount`, `MerkleRoot` y `LeavesSha256`).
- 07 API-Integrity escribe "todos los hashes en hex minúscula", y la `leaf` de `GET /integrity/proofs` es exactamente el objeto de la hoja.
- Lo que el paquete **no** fija, y un verificador independiente necesita para dar los mismos bytes:
  - cómo se escribe un hash dentro de la hoja y del documento;
  - qué hashea el árbol del tenant por cada razón social y por la cabeza de la bitácora: ¿solo la raíz, o el elemento completo?;
  - el orden de las razones sociales en `employers`;
  - el `prevAnchorSha256` del primer documento de un tenant;
  - la cabeza de la bitácora de un tenant que todavía no tiene entradas;
  - la precisión de `generatedAt` (el ejemplo de 05 no lleva milisegundos; las demás horas canónicas sí);
  - los bytes del archivo de hojas sobre los que se calcula `LeavesSha256`;
  - el orden de los ids. Un `uniqueidentifier` de SQL Server se ordena por su último grupo, no por su texto.
- `jornada-ledger/v1` y `jornada-audit/v1` quedaron congeladas (RT-04, ADR-IMP-003). El anclaje es otro objeto y no las toca.
- AI-01 §1.3: ante una regla que falta, la opción conservadora, con `SUPUESTO:` y `PREGUNTA ABIERTA`.

## Decisión

1. **Una especificación hermana, `jornada-anchor/v1`, en la misma librería (`src/Tools/Jornada.Verifier`).** La usan el *worker* que escribe el documento (15d), el job que lo verifica (15e), la API de pruebas (15f) y `jornada-verify` (BLK-F1-031).
   - `MerkleTree`: RFC 6962 §2.1 (MTH y PATH) y la verificación de inclusión de RFC 9162 §2.1.3.2.
   - `AnchorV1`: la hoja, el elemento de cada razón social, la cabeza de la bitácora, el árbol del tenant y el archivo de hojas.
   - `AnchorDocumentV1`: el documento.
   - `AnchorVerifier`: la cadena de documentos.
2. **Los hashes van en hex minúscula** (64 dígitos), en la hoja, en el documento y en el archivo de hojas. Es el formato de la API (07) y de `ipCommitment` en `jornada-audit/v1`.
3. **Las hojas del árbol del tenant son las formas canónicas de cada elemento**, no las raíces sueltas:
   - una hoja por razón social, con los datos `JCS({"employer","leafCount","root"})`, en el orden de `employers`;
   - y al final la cabeza de la bitácora, con los datos `JCS({"entryHash","seq"})`.

   Así `tenantRoot` compromete también a qué razón social pertenece cada raíz, cuántas hojas tiene su árbol y qué `seq` tiene la cabeza. El árbol del tenant siempre tiene al menos una hoja (la cabeza), así que la raíz de un día sin actividad es el hash de esa hoja, nunca `SHA-256("")`.
4. **Los ids se ordenan por su texto canónico** (UUID en minúsculas, comparación ordinal), tanto los trabajadores de un árbol como las razones sociales del documento. Quien construye el árbol ordena en memoria con `AnchorV1.CompareIds`, nunca con un `ORDER BY` sobre la columna. Una razón social aparece una sola vez, y solo si tuvo entradas ese día. Un trabajador tiene una sola hoja por razón social.
5. **Génesis por tenant:** el `prevAnchorSha256` del primer documento es `SHA-256(UTF-8("jornada-anchor/v1|genesis|" + tenantId))`. Nombra la especificación, como las génesis de las otras dos cadenas, así que un documento de un tenant nunca encadena con otro.
6. **Cabeza de la bitácora sin entradas:** `seq` 0 con la génesis de `jornada-audit/v1` del tenant, igual que su `integ.AuditChainHead` antes de la primera entrada.
7. **`generatedAt` con milisegundos en UTC** (`yyyy-MM-ddTHH:mm:ss.fffZ`), el mismo formato que `recordedAt` y `occurredAt` en las otras dos especificaciones. `generator` es ASCII imprimible sin espacios, de 1 a 48 caracteres (vc(48) de 06).
8. **Archivo de hojas:** la forma canónica de cada hoja, en el orden del árbol, cada una terminada en salto de línea (`\n`). `LeavesSha256` es el SHA-256 de esos bytes **sin comprimir**, así que no depende del compresor ni de su nivel.
9. **El verificador revisa, en orden:** forma canónica, documento válido, tenant, día esperado (sin huecos ni repetidos), enlace `prevAnchorSha256`, `tenantRoot` y, cuando hay archivos de hojas, que cubran exactamente las razones sociales del documento y den su `leafCount` y su `root`. La primera ruptura detiene la verificación: `NotCanonical`, `MalformedAnchor`, `WrongTenant`, `DayGap`, `PrevAnchorMismatch`, `TenantRootMismatch`, `MalformedLeaves` o `EmployerRootMismatch`. Un rango puede empezar después de un día ya confiable (`fromDate` + `previousAnchorSha256`), y `throughDate` exige que la cadena llegue hasta ese día. Ningún día sigue a 9999-12-31, el último que un documento puede llevar: un documento después de él es `DayGap` en 9999-12-31, y ese día cubre cualquier `throughDate`.
10. **Las mismas pruebas que las otras dos cadenas (TST-043 sin almacenamiento, TST-044):**
    - vectores dorados en `tests/Jornada.Verifier.Tests/vectors/anchor-v1/`:
      - `merkle.json`: las 8 hojas de la implementación de referencia de Certificate Transparency, con sus raíces y sus *audit paths* para tamaños de 1 a 8, y 9 pruebas alteradas. La raíz de 8 hojas es la publicada: `5dc9da79…4604328`;
      - `chain.json`: 3 días de un tenant, con sus pruebas y sus archivos de hojas. Un trabajador aparece bajo dos razones sociales, el segundo día no tiene actividad y el primero tiene la bitácora en su génesis;
      - `broken.json`: 51 casos, cada uno con su primera ruptura o su validez (incluido el último día representable, 9999-12-31, después del cual ningún documento es válido);
    - el verificador Python de referencia los recalcula en CI con su propia implementación. Las dos implementaciones no comparten código.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Las raíces sueltas como hojas del árbol del tenant (`SHA-256(0x00 ‖ root)`) | No compromete el id ni el tamaño de cada árbol: se podría cambiar el `employer` o el `leafCount` del documento sin cambiar `tenantRoot`, y la cabeza de la bitácora entraría sin su `seq` |
| Hashes en base64url, como `EnvelopeSha256` del sobre | 07 escribe "todos los hashes en hex minúscula" en API-Integrity, que es donde un tercero los ve |
| Ordenar con `Guid.CompareTo` o con `ORDER BY` en SQL | El orden de SQL Server compara primero el último grupo. Un verificador en otro lenguaje ordena el texto, y con otro orden obtendría otro árbol |
| `prevAnchorSha256` del primer documento en ceros o nulo | Una cadena podría empezar en cualquier tenant, y un nulo agrega un caso especial al verificador. La génesis con nombre sigue el patrón de las otras dos cadenas |
| `generatedAt` sin milisegundos, como el ejemplo de 05 | Sería el único instante canónico con otra precisión. El ejemplo de 05 es ilustrativo, y la propuesta de ajuste va a 05 en un PR de documentación |
| `LeavesSha256` sobre el `.gz` | Dos compresores, o dos niveles del mismo, dan bytes distintos con las mismas hojas. Sobre los bytes sin comprimir, cualquiera recalcula el hash |

## Consecuencias

- **Positivas:**
  - un tercero recalcula cada raíz, cada documento y cada enlace con dos implementaciones independientes (C# y Python, solo biblioteca estándar), igual que con la cadena de jornada;
  - una prueba de inclusión (`GET /integrity/proofs`) sube de la hoja a la raíz de la razón social y de ahí a `tenantRoot`, sin consultar nada más que el documento WORM;
  - borrar, reescribir o saltarse un día rompe la cadena en ese día, aunque no haya habido actividad.
- **Negativas:**
  - es una especificación más que mantener y congelar. Un cambio incompatible es `v:2`, con rutas `anchors/v2/…`, vectores nuevos y otro ADR;
  - el *worker* tiene que ordenar los ids en memoria. Con el tamaño esperado (miles de hojas por razón social y día) no es un problema;
  - los SUPUESTO de este ADR se proponen para 05 §5.6 en un PR de documentación. Si el dueño elige otra lectura antes del primer anclaje en producción, se cambia sin migrar nada; después, sería `v:2`.

## Estado

Propuesto, 2026-12-11 (BLK-F1-015 parte 15a). Lo decide el dueño (`PREGUNTA ABIERTA` en el PR y en la nota del bloque).

## Trazabilidad

BLK-F1-015; SEC-007; SEC-009; SEC-045; RNF-026; TST-041, TST-042, TST-043, TST-044; ADR-003 (decisiones 4 y 5); 05 §5.6, §5.7; 06 ENT-DailyAnchor, ENT-DailyMerkleRoot, ENT-AuditChainHead; 07 API-Integrity; D61 (resolución del dueño del 10-dic-2026, propuesta en el PR de documentación de D54–D63; solo adelanta el orden del bloque); ADR-IMP-002 (la librería compartida), ADR-IMP-003 (`jornada-audit/v1`, cuya cabeza entra en el documento).
