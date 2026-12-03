# BLK-F1-003 — Cadena de hashes por trabajador y bitácora encadenada

> **Estado (3-dic-2026):** en curso. La parte 3a (este PR) está lista.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 y BLK-F1-002. Los bloques de F1 se integran en serie, en el orden de 10 §3.
>
> **Bloque de CODEOWNERS.** La especificación `jornada-ledger/v1` queda **congelada** con este bloque (10 BLK-F1-003, RT-04). Cualquier cambio posterior exige `v:2`, vectores nuevos y un ADR.
>
> El bloque se entrega en partes, cada una en su PR:
>
> 1. **3a** (este PR): la librería `Jornada.Verifier` (JCS restringido, génesis, `entryHash`, huella de 8 caracteres, sobre de la entrada v1 y verificación de una cadena), los vectores dorados de `tests/Jornada.Verifier.Tests/vectors/v1/` y el verificador Python de referencia en CI (TST-044; §1).
> 2. **3b**: el módulo `Integrity` con `integ.ChainHead` e `integ.LedgerEntry` (06 §10.3). Incluye:
>    - `IIntegrityLedger.AppendAsync` en `Integrity.Contracts`, dentro de la transacción de `IUnitOfWork` con el bloqueo de 05 §5.5;
>    - RLS y append-only (TST-046);
>    - la consulta de la cadena de un trabajador;
>    - TST-047 (200 marcajes simultáneos de un trabajador);
>    - el CA de SEC-006 (10,000 entradas en la base; se altera un byte y el verificador da la posición exacta).
> 3. **3c**: `compl.AuditEntry` y su red (`compl.AuditEntryNetwork`), con su propia cadena por tenant (`integ.AuditChainHead`). Incluye:
>    - el *decorator* de auditoría de 05 §5.8 (actor, rol, alcance, IP, dispositivo, antes y después enmascarados) en lugar de `LoggingAuditSink`;
>    - `GET /audit-entries` (ADM, HR(R), AUD(R));
>    - RNF-023 (consulta de 30 días ≤ 5 s con datos sintéticos).
>
> Fuera del bloque (10 BLK-F1-003): el anclaje diario (BLK-F1-015), la CLI empaquetada `jornada-verify` (BLK-F1-031) y la pantalla de la bitácora (BLK-F1-029).

## 1. Librería canónica y vectores dorados (parte 3a)

| Qué | Dónde | Cómo |
|---|---|---|
| Proyecto sin dependencias de la plataforma | `src/Tools/Jornada.Verifier/Jornada.Verifier.csproj` | Solo la biblioteca base de .NET (`System.Text.Json`, `System.Security.Cryptography`): ningún paquete y ningún proyecto de la solución. Lo reutilizan el módulo `Integrity` (3b) y la CLI (BLK-F1-031). `LedgerSpecificationTests.The_library_depends_on_nothing_of_the_platform` revisa sus referencias. |
| JCS restringido (05 §5.3) | `Jcs.cs` (`Jcs.Canonicalize`, `Jcs.IsCanonical`) | Valida primero que el texto sea UTF-8 y luego lo parsea. Escribe las claves ordenadas por ordinal, sin espacios, con los escapes de RFC 8785 (`\"`, `\\`, `\b`, `\f`, `\n`, `\r`, `\t` y `\u00xx` en minúsculas para el resto de los controles) y el resto de los caracteres tal cual. Rechaza con un `CanonicalJsonError` las claves que no son ASCII, las claves repetidas, los sustitutos sueltos, los números con punto o exponente (`NotAnInteger`) y los enteros fuera de ±(2⁵³−1) (`UnsafeInteger`). Un valor construido en memoria se revisa antes de escribirlo, con una lista cerrada, para que la escritura no lo cambie sin avisar: solo nodos (`JsonObject`, `JsonArray`), valores leídos de un `JsonElement` y los primitivos `string`, `char`, `bool` y enteros. Un `double`, `float`, `decimal` o `Half` es `NotAnInteger` aunque no tenga decimales; una cadena con un sustituto suelto es `LoneSurrogate` (el codificador por omisión escribiría U+FFFD y la entrada sellaría otro texto); cualquier otro objeto de .NET envuelto en un `JsonValue` (un DTO, una colección, un `Guid`) es `ArgumentException`, porque su texto sería el que decida el serializador. `LedgerEntryV1.Canonicalize` revisa el `body` antes de clonarlo, porque clonar ya lo escribe. Admite hasta `Jcs.MaxDepth` = 64 niveles de objetos o arreglos anidados, contando el exterior (el sobre es el nivel 1 y su `body` el 2); un texto o un valor en memoria más profundo es `InvalidJson`. |
| Génesis, `entryHash` y huella (05 §5.3, §5.5) | `LedgerV1.cs` | `Genesis(tenant, employee)` = SHA-256 de `"jornada-ledger/v1|genesis|" + tenant + "|" + employee` (UUID en minúsculas). `EntryHash(prev, bytes)` = SHA-256(`prev` ‖ bytes), con `prev` de 32 bytes exactos. `Fingerprint(entryHash)` = los primeros 40 bits en base32 de Crockford (8 caracteres, `^[0-9A-HJKMNP-TV-Z]{8}$`). |
| Sobre de la entrada v1 | `LedgerEntryV1.cs` | `Canonicalize(…)` arma `{v, tenant, employer, employee, seq, type, source, recordedAt, body}` con los ids en minúsculas y `recordedAt` en UTC con milisegundos. `Parse(bytes)` exige exactamente esas nueve claves: `v = 1`, UUID en minúsculas, `seq ≥ 1`, un `type` de 1 a 32 caracteres alfanuméricos que empieza con letra, un instante RFC 3339 en UTC con milisegundos y un `body` que es objeto. Las expresiones regulares cierran con `\z`, nunca con `$`: en .NET, `$` también coincide antes de un `\n` final, y el verificador Python (`re.fullmatch`) lo rechaza. `LedgerEntryTypes.V1` nombra los once tipos de 05 §5.2. |
| Verificación de una cadena | `ChainVerifier.cs` | `Verify(tenant, employee, entries, head?)` recorre la cadena desde la génesis. La sobrecarga de rango empieza en un `seq` con el `entryHash` anterior. Cada entrada se revisa en este orden: `seq` continuo, `prevHash` igual al hash anterior, `entryHash` recalculado, bytes canónicos, sobre v1, tenant y trabajador de la cadena, `seq` interno igual al de la fila. La primera falla da `BrokenAtSeq` y su `ChainBreak`. Con la cabeza declarada (`integ.ChainHead`) también se detecta una cola borrada (`SeqGap`) o una cola reescrita con la cabeza intacta (`HeadMismatch`). |
| Vectores dorados (TST-044) | `tests/Jornada.Verifier.Tests/vectors/v1/` | `jcs.json`: 12 textos válidos con su forma canónica (uno con 64 niveles de anidamiento) y 15 inválidos con su razón (uno con 65 niveles y un entero de 5,000 dígitos); uno no es UTF-8 y va en hexadecimal (`inputHex`). `chain.json`: una cadena de 6 entradas con un traslado a otra razón social en la quinta, con génesis, bytes, hashes y huellas. `broken.json`: 28 cadenas alteradas (un byte cambiado, un hash sobrescrito, una entrada borrada, la cola borrada, la cola reescrita, un empalme de otro trabajador y uno de otro tenant, un rango…), cada una con la posición y la razón de su ruptura. 15 son sobres canónicos que no son v1 (sin `employer`, una clave de más, `v` 2, `seq` 0 o de texto, un UUID en mayúsculas, un `\n` final en un id, en `type` o en `recordedAt`, un 30 de febrero, un `body` arreglo…): así las dos implementaciones contrastan todas las reglas del sobre, no solo la de C#. |
| Verificador Python de referencia | `tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py` | Solo la biblioteca estándar, unas 260 líneas y ningún código compartido con C#. Canoniza con `json.dumps(sort_keys=True, separators=(",", ":"), ensure_ascii=False)` más las restricciones de 05 §5.3 y el límite de 64 niveles. Como C#, valida primero la sintaxis de todo el texto y después las restricciones; un entero con más dígitos que 2⁵³−1 es `UnsafeInteger` antes de convertirlo (Python rechaza más de 4,300 dígitos con otro error). `check-vectors <dir>` recalcula los tres archivos. |
| CI | `.github/workflows/ci-backend.yml` | El paso "Verificador Python de jornada-ledger/v1" corre `python3 -I … check-vectors`. La implementación C# comprueba los mismos vectores en el paso de pruebas (`GoldenVectorTests`). Un cambio de serialización (orden de claves, un número con punto, otra zona) rompe a las dos. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **la huella de 8 caracteres usa el base32 de Crockford.** 05 §5.5 dice "los primeros 8 caracteres base32 de `entryHash`" sin nombrar el alfabeto. Crockford es el del código corto del tenant (BLK-F1-002 §11): sin `I`, `L`, `O` ni `U`, se dicta y se teclea sin confusiones. Los 8 caracteres son los primeros 40 bits del hash. Una huella del comprobante (RF-MAR-012) no se puede reconstruir con el base32 de RFC 4648, así que el alfabeto queda congelado con `v1`.
- **3b propondrá que `Integrity` referencie `Jornada.Application` y `Jornada.Infrastructure`, con un ADR.** Esta parte no toca el módulo. La fila de `Integrity` en 05 §3.4 dice "— (solo SharedKernel)", en la columna "Puede consumir contratos de". La regla 1 de arquitectura permite a todo módulo esas dos referencias, y 05 §3.5 pide que el `DbContext` de `Integrity` se enliste con `Database.UseTransaction` en la transacción del comando. Eso exige la conexión compartida de `Jornada.Infrastructure`. `src/Modules/README.md` registra hoy el `SUPUESTO:` conservador de no agregarlas, y su `PREGUNTA ABIERTA` prevé este momento ("si hace falta, el cambio a la fila de la tabla se propone en un PR de documentación"). No cambia ningún dato, permiso ni aislamiento: es una convención de arquitectura reversible. 3b la formaliza con un ADR propuesto en `docs/adr/` y con la propuesta de §2, y el dueño decide.
- **El verificador nunca rechaza un `type` desconocido.** Verificar es comprobar la integridad: una entrada de un tipo que esta versión no conoce sigue encadenada y su hash se puede recalcular. La forma del `type` sí se revisa. El escritor (`IIntegrityLedger.AppendAsync`, 3b) solo acepta los tipos de `LedgerEntryTypes.V1`.
- **`recordedAt` se trunca a milisegundos, sin redondear.** Así el instante canónico nunca queda después del registro real, y C# y Python dan el mismo texto.
- **Las razones de error y de ruptura son nombres estables** (`CanonicalJsonError`, `ChainBreak`). Los vectores y el verificador Python usan los mismos nombres, y la CLI (BLK-F1-031) los mostrará al perito. La razón está especificada para un texto con una sola violación (ver abajo).
- `SUPUESTO:` **`CODEOWNERS` cubre `src/Tools/Jornada.Verifier/` y `tests/Jornada.Verifier.Tests/`.** Así se resuelve la pregunta abierta de BLK-F0-001 en el sentido más protector: cambiar la librería, los vectores o el verificador Python cambia lo que un perito verifica. El dueño puede quitarlos.
- **El anidamiento máximo es de 64 niveles** (el límite por omisión de `System.Text.Json`, ahora explícito en C# y en Python). 05 §5.3 no fija ninguno; sin él, un `body` de 65 niveles era `NotCanonical` para C# y válido para Python. Ningún cuerpo de 06 §5.3 pasa de 4 niveles.
- **Con varias violaciones en un texto, la razón no está especificada**: puede ser cualquiera de ellas. Por ejemplo, `{"a":1,"a":1.5}` da `DuplicateKey` en C# y `NotAnInteger` en Python, porque C# revisa al escribir y Python al leer. La razón cambia, el veredicto no: el texto se rechaza y la entrada es `NotCanonical` en los dos. Fijar una precedencia obligaría a que cada implementación independiente replique el orden interno de la otra, sin que cambie lo que se prueba; por eso cada vector inválido tiene una sola violación. La única precedencia fijada es `InvalidJson` (sintaxis o anidamiento) sobre todas las demás.
- **`IsCanonical` exige los bytes exactos.** Una entrada guardada con otro orden de claves o con espacios rompe la cadena (`NotCanonical`) aunque su hash coincida, porque un perito con otra implementación de JCS calcularía otro hash.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 05 §5.5: la huella del comprobante es base32 de Crockford sobre los primeros 40 bits de `entryHash`.
- 05 §5.3: `recordedAt` se trunca a milisegundos; el verificador acepta tipos desconocidos y el escritor no; el anidamiento máximo es de 64 niveles.

## 2. Cambios a docs propuestos del bloque

- 05 §3.4: aclarar que la fila de `Integrity` ("— (solo SharedKernel)") se refiere a los contratos de otros módulos; `Integrity` usa `Jornada.Application` y `Jornada.Infrastructure` como todo módulo (regla 1 y 05 §3.5).

## 3. Trazabilidad

| ID | Implementación | Prueba |
|---|---|---|
| TST-044 (vectores dorados e implementación independiente) | `Jornada.Verifier`, `vectors/v1/`, `jornada_ledger_ref.py`, paso de CI | `GoldenVectorTests.TST_044_the_canonical_form_of_each_valid_text_is_the_one_of_the_vectors_and_each_invalid_text_is_refused_for_its_reason`, `…TST_044_each_entry_of_the_chain_has_the_bytes_hashes_and_fingerprint_of_the_vectors_and_the_chain_holds_up_to_its_head`, y el paso "Verificador Python de jornada-ledger/v1" |
| SEC-006 (el verificador da la entrada y la posición exactas; parte de 3a) | `ChainVerifier.Verify` | `GoldenVectorTests.TST_044_SEC_006_each_altered_chain_of_the_vectors_breaks_at_the_entry_and_for_the_reason_the_vectors_name` (28 casos). El CA con 10,000 entradas en la base llega con 3b. |
| 05 §5.3 (JCS restringido, génesis, `entryHash`, sobre) | `Jcs`, `LedgerV1`, `LedgerEntryV1` | `LedgerSpecificationTests` (lista cerrada de valores en memoria: números, sustitutos sueltos y objetos de .NET, orden de los miembros, sobre de ida y vuelta, 13 sobres inválidos, anidamiento de 64 contra 65 niveles, génesis y hash, huella, cadena vacía, dependencias) |
| RT-04 (especificación congelada) | `LedgerV1.Specification`, `LedgerV1.Version` | Los vectores fijan bytes y hashes: cambiarlos rompe C# y Python |
