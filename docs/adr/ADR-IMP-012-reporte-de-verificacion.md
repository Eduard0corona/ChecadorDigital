# ADR-IMP-012 · El verificador da su veredicto como `jornada-verify-report/v1`: seis pasos que siempre corren, hallazgos con código y ruta, y salida 0, 1 o 3

## Contexto

- 05 §5.7 define los seis pasos de `jornada-verify`:
  1. el SHA-256 de cada archivo contra `manifest.json`;
  2. la firma JWS;
  3. el recálculo de cada cadena;
  4. las pruebas de inclusión;
  5. la cadena de anclajes;
  6. los CSV contra las entradas.

  Pide además un reporte en es-MX y en JSON, y un código de salida distinto de 0 con la primera ruptura.
- RF-AUT-004 y SEC-009 piden que un tercero verifique sin acceso a la base. TST-045 (parte C) pide que la CLI y el verificador Python den el mismo veredicto. TST-041 pide la primera ruptura de una cadena con su trabajador y su `seq`.
- Las piezas de los pasos 1 y 2 ya existen en `Jornada.Verifier`:
  - `ManifestV1.Read` y `ManifestV1.VerifyFiles` (ADR-IMP-010);
  - `ManifestSignatureV1.Verify` y `JwksV1` (ADR-IMP-011).

  Cada una da **su** primera ruptura. Ninguna dice qué hace el verificador del paquete completo.
- Lo que el paquete normativo **no** fija, y dos verificadores necesitan para dar el mismo veredicto:
  - la forma del reporte JSON;
  - si los pasos siguen después de una ruptura, y cuándo un paso no se evalúa;
  - el orden de varios hallazgos y cuál es "la primera ruptura";
  - los códigos de salida;
  - de dónde salen las llaves que verifican la firma.
- El plan del bloque (`docs/development/blk-f1-031-verificador.md`, §3 y §4) propone las reglas. Sus `SUPUESTO` 1, 2, 3 y 5 se fijan aquí.
- `Jornada.Verifier` no tiene dependencias fuera de .NET, y el verificador Python de referencia usa solo la biblioteca estándar (ADR-IMP-003, ADR-IMP-009 a ADR-IMP-011).
- AI-01 §1.3: ante una regla que falta, se toma la opción conservadora, con `SUPUESTO:` y `PREGUNTA ABIERTA`.

## Decisión

1. **Una pieza nueva en `Jornada.Verifier`: `PackageVerifierV1.Verify(fuente, jwks, opciones)`, que devuelve un `VerifyReportV1`.**
   - **La fuente (`PackageSource`)** es abstracta: las rutas en el orden de las entradas (una ruta repetida aparece repetida) y una función que abre cada entrada por su índice. La CLI (31b) la arma desde un ZIP o una carpeta, sin las entradas de directorio del ZIP. El verificador abre cada entrada a lo más una vez.
   - **Nunca lanza una excepción por lo que trae el paquete.** Una entrada que falta, sobra, está repetida, no se puede leer o no coincide es un hallazgo. Unos bytes que no son un manifiesto o una firma también.
     - Un error de lectura de la fuente (`IOException`, `InvalidDataException`, `NotSupportedException` o `UnauthorizedAccessException`; en Python `OSError`, `RuntimeError` de una entrada cifrada, `NotImplementedError`, `BadZipFile`, `zlib.error` y `EOFError`) o un *stream* nulo son el hallazgo `UnreadableEntry`.
     - Cualquier otra excepción es una falla de la fuente y se propaga.
     - Una fuente con una ruta nula o unas opciones fuera de forma son una falla del llamador (`ArgumentException`).
   - **La biblioteca no escribe texto para personas.** El reporte lleva códigos. Los textos en es-MX y su formato son de la CLI (31b).
   - **En Python**, `verify_package(paquete, jwks)` de `jornada_ledger_ref.py` recibe un ZIP, una carpeta o una `PackageSource`, y da los mismos bytes.
2. **El reporte es `jornada-verify-report/v1`: los bytes canónicos (JCS) de un objeto.**

   ```json
   {"chainBreak":null,
    "firstBreak":{"code":"Sha256Mismatch","path":"datos/marcajes.csv","step":1},
    "package":{"folio":"0193f300-…","kid":"export-signing-v1","manifestSha256":"ee6d…","verificationCode":"K9M4-XP3D-V7Q2"},
    "spec":"jornada-verify-report/v1",
    "steps":[{"findings":[{"code":"Sha256Mismatch","path":"datos/marcajes.csv"}],"name":"files","omitted":0,"reason":null,"status":"failed","step":1},
             {"findings":[],"name":"signature","omitted":0,"reason":null,"status":"passed","step":2},
             {"findings":[],"name":"chains","omitted":0,"reason":"NotImplemented","status":"notEvaluated","step":3},
             …],
    "tool":"Jornada.Verifier/1.0.0",
    "verdict":"Mismatch"}
   ```

   - **Claves en inglés** (`SUPUESTO` 1 del plan). No lleva la hora ni rutas locales: el mismo paquete, con las mismas llaves y opciones, da los mismos bytes en cualquier máquina.
   - **`tool`** nombra la implementación que escribió el reporte: ASCII imprimible sin espacios, de 1 a 128 caracteres. La biblioteca escribe `Jornada.Verifier/{versión}`, el verificador Python `jornada_ledger_ref.py`, y la CLI se nombra a sí misma. Es el único miembro en el que dos implementaciones difieren.
   - **`package`** es lo que el verificador leyó para nombrar el paquete. Cada miembro es `null` si no lo pudo leer:
     - `folio` y `verificationCode` vienen de un `manifest.json` de versión 1;
     - `manifestSha256` (hex minúscula) es el SHA-256 de los bytes de `manifest.json`, sean lo que sean, siempre que el paquete tenga exactamente una entrada con ese nombre y se pueda leer. Es el hash que busca `/verify` (31e);
     - `kid` viene del encabezado de `manifest.jws`, una vez que el encabezado es del perfil (ADR-IMP-011).
   - **`steps`** son siempre los seis, en su orden. Cada uno lleva:
     - `step` (1 a 6) y `name` (`files`, `signature`, `chains`, `proofs`, `anchors`, `data`);
     - `status`: `passed`, `failed` (tiene hallazgos) o `notEvaluated` (le falta su insumo);
     - `reason`: solo con `notEvaluated`, y si no, `null`. Puede ser `NoKeys`, `NoManifest`, `UnsupportedVersion` o `NotImplemented`;
     - `findings` y `omitted` (punto 6).
   - **Un hallazgo** es `{"code","path"}` y nombra la ruta del paquete a la que se refiere. Solo `RowsMismatch` agrega `expected` (las `rows` del manifiesto) y `actual` (las líneas del archivo). JCS no admite sustitutos sueltos, así que una ruta que trae uno lo escribe como U+FFFD; un par de sustitutos se escribe como el carácter que forma.
   - **`verdict`** es `Intact`, `Mismatch` o `Incomplete` (punto 7).
   - **`firstBreak`** es el primer hallazgo del primer paso que falló, con su `step`, o `null`.
   - **`chainBreak`** es el primer hallazgo del paso 3, o si ese paso no falló, del paso 4, o `null`. Va aparte para que el trabajador y el `seq` de una cadena rota (TST-041) estén en el reporte aunque el paso 1 falle antes. En 31a-1 siempre es `null`.
   - **La especificación sigue abierta hasta la primera versión publicada de la CLI (31i).** 31a-2 agrega los hallazgos de las cadenas (trabajador, `seq`, `fromSeq`) y 31c-2 los del paso 6. Después de 31i, un cambio incompatible es `v2`, con vectores nuevos y otro ADR.
3. **Todos los pasos corren. Un paso solo queda sin evaluar si le falta su insumo** (`SUPUESTO` 2 del plan).
   - El paso 1 corre siempre. Las revisiones de las entradas no necesitan manifiesto; sin un `manifest.json` legible de versión 1, no hay archivos que comparar.
   - El paso 2 revisa siempre la forma de `manifest.jws`, aunque no haya llaves ni manifiesto: un token mal formado falla. Después:
     - sin un `manifest.json` legible queda `NoManifest`;
     - sin llaves queda `NoKeys`;
     - si no, verifica.
   - Los pasos 3 a 6 quedan `NotImplemented` hasta 31a-2 y 31c-2. Como todo paso sin evaluar, hacen que el veredicto sea `Incomplete` (punto 7).
4. **Hallazgos del paso 1.**
   - **De las entradas, sin leerlas:**
     - `DuplicateEntry`: una ruta aparece en más de una entrada. Ninguna de sus copias se compara: no se sabe cuál vería una persona. `VerifyFiles` lo llama `ExtraFile`;
     - `CaseCollision`: cada ruta de un grupo que solo difiere en mayúsculas ASCII (`PackageV1.FoldCase`), como `leeme.txt` junto a `LEEME.txt`. En un sistema de archivos que ignora mayúsculas, una tapa a la otra.
   - **De `manifest.json`:**
     - `MissingManifest`;
     - `DuplicateEntry`;
     - `UnreadableEntry`;
     - `TooLarge` (punto 9);
     - una fase de `ManifestV1.Read`: `ManifestNotCanonical`, `ManifestMalformed`, `ManifestNotSorted` o `ManifestInconsistent`.

     `SUPUESTO:` un manifiesto que es JSON canónico y un objeto cuyo `v` es un entero distinto de 1 no es una ruptura. Es de una versión que este verificador no conoce: el paso queda `notEvaluated` con `UnsupportedVersion`, y la salida es 3 (`SUPUESTO` 3 del plan). Un `v` que no es entero es `ManifestMalformed`.
   - **De cada archivo**, con el recorrido de `VerifyFiles` en orden ordinal, pero hasta el final y no solo hasta el primero: `MissingFile`, `ExtraFile`, `SizeMismatch`, `Sha256Mismatch` y `UnreadableEntry`. Cada archivo se lee hasta sus `bytes` más uno, nunca más.
   - **De cada `.jsonl` con `rows` cuyos bytes coinciden:**
     - `MalformedLines`: el lector estricto de `ledger/{employeeId}.jsonl` lo rechaza;
     - `RowsMismatch`: tiene otro número de líneas;
     - `TooLarge`: es más grande que el límite de memoria (punto 9).
   - **De las referencias del manifiesto** (ADR-IMP-010 §10):
     - `TemplateNotListed`: la plantilla;
     - `LedgerNotListed`: el archivo de cada cadena;
     - `BaseProofNotListed`: la prueba de cada `baseDate`;
     - `AnchorNotListed`: el anclaje de cada día de `anchors`.
   - **No entran en 31a-1:**
     - las `rows` de un `.csv`, que son del paso 6 (31c-2) y necesitan un lector RFC 4180;
     - lo que ya es de los pasos 3 a 5 (31a-2): un `.jsonl` listado sin cadena en `ledger`, un anclaje listado fuera del rango, el corte, las pruebas y los anclajes mismos.
5. **Hallazgos del paso 2:** `MissingSignature`, `DuplicateEntry`, `UnreadableEntry`, `TooLarge` y las rupturas de `ManifestSignatureV1.Verify` en su orden (ADR-IMP-011 §3): `MalformedJws`, `NotCanonicalHeader`, `UnsupportedHeader`, `MalformedSignature`, `UnknownKid`, `MalformedKey` y `BadSignature`.
   - `SUPUESTO:` `UnknownKid` y `MalformedKey` son rupturas (salida 1), como en ADR-IMP-011. Con llaves, un `kid` que el conjunto no lista quiere decir que el paquete no lo firmó una llave en la que el verificador confía.
6. **Orden y tope de los hallazgos.** Dentro de un paso:
   - se ordenan por ruta, en orden ordinal de unidades UTF-16 (como `VerifyFiles`), y en la misma ruta por el orden de los códigos de `VerifyFindingCode` (el de los puntos 4 y 5);
   - un hallazgo repetido se cuenta una vez;
   - se listan a lo más 1000, y `omitted` cuenta los demás.

   Así no se nota el orden de trabajo, ni el de las entradas del ZIP, ni el de un diccionario. `SUPUESTO:` el tope existe porque el rango de anclajes puede abarcar miles de años: el verificador guarda los primeros 1000 días sin anclaje y cuenta el resto sin guardarlo.
7. **Veredicto y códigos de salida** (`SUPUESTO` 3 del plan):

   | Código | `verdict` | Significado |
   |---|---|---|
   | 0 | `Intact` | Los seis pasos pasaron |
   | 1 | `Mismatch` | Al menos un paso falló. La CLI también da 1 si el ZIP no se puede leer (31b) |
   | 2 | — | Uso: argumentos inválidos, o una ruta que no existe. Es solo de la CLI |
   | 3 | `Incomplete` | Ningún paso falló, pero alguno quedó sin evaluar: `NoKeys`, `NoManifest`, `UnsupportedVersion` o `NotImplemented` |

   - Gana el peor veredicto: `Mismatch` sobre `Incomplete` sobre `Intact`.
   - **El veredicto es `Incomplete` mientras algún paso sea `NotImplemented`.** Un paso que esta versión todavía no implementa cuenta como cualquier paso sin evaluar. Un verificador de integridad nunca da `Intact` (0) a un paquete cuyas cadenas, pruebas y anclajes no revisó: un perito podría tomar el 0 de una versión temprana como prueba.
   - Por eso, hasta que 31a-2 y 31c-2 implementen los pasos 3 a 6, un paquete íntegro da 3, y un paquete con una ruptura en los pasos 1 o 2 sigue dando 1.
   - La primera parte que implemente el último paso que falta regenera los vectores de `verify-v1`, para que el paquete íntegro dé 0.
8. **De dónde salen las llaves** (`SUPUESTO` 5 del plan).
   - La biblioteca recibe un `JwksV1` o `null`, y nunca lee llaves del paquete: una firma que trae su propia llave no prueba nada.
   - La CLI usa el JWKS embebido, que está vacío hasta producción y se actualiza por PR después de publicar cada llave, o el que se le da con `--jwks`. `--online` (31h) baja el publicado.
   - Sin llaves (`null` o un conjunto sin entradas), el paso 2 queda `NoKeys` y la salida es 3.
9. **Límite de memoria.** `SUPUESTO:` el verificador lee completos en memoria solo `manifest.json`, `manifest.jws` y cada `.jsonl` cuyas líneas cuenta, hasta `MaxEntryBytes` (256 MiB por omisión). Uno más grande es el hallazgo `TooLarge` en su paso, que es una ruptura. Todo otro archivo se resume mientras se lee.
10. **Las mismas pruebas que las otras especificaciones (TST-045).**
    - **Vectores dorados** en `tests/Jornada.Verifier.Tests/vectors/verify-v1/verify.json`. Los genera `VerifyVectors.cs`; la prueba exige que el archivo sea exactamente lo que genera, y se regenera con `JORNADA_WRITE_VECTORS=1`.
      - El paquete es el de `package-v1/files.json`, con su `manifest.json` y un `manifest.jws` firmado con la llave de prueba v1 de `signature-v1`.
      - 53 casos quitan, agregan, reemplazan o vuelven ilegibles entradas, y dan el código de salida y los bytes exactos del reporte. El generador comprueba el código de salida y la primera ruptura de cada caso, escritos a mano.
      - Los casos cubren cada código de hallazgo y cada razón, el tope de 1000 con `omitted`, y casos de dos fallas que fijan el orden.
      - Hoy ningún caso da 0: los casos íntegros dan 3 (punto 7), y los demás dan 1 o 3. `Intact` se prueba con un reporte armado con los seis pasos aprobados, hasta que la parte que implemente el último paso regenere los vectores.
    - **C#** da cada reporte byte a byte desde memoria y desde un ZIP de `System.IO.Compression`.
    - **Python** da cada reporte desde memoria y desde un ZIP de `zipfile`, y el del paquete íntegro también desde una carpeta. Los dos escriben con `"tool":"jornada-verify-vectors"`, así que comparan bytes exactos.
    - **Pruebas de especificación:**
      - ningún byte cambiado, quitado o agregado en ninguna entrada lanza una excepción, y todos dan 1;
      - el verificador coincide con `VerifyFiles` en cada caso de `files.json`;
      - un sustituto suelto se escribe como U+FFFD;
      - cada entrada se abre una vez y un archivo se lee hasta sus `bytes` más uno;
      - el reporte rechaza escribirse fuera de su forma.

## `PREGUNTA ABIERTA`

Los `SUPUESTO` de los puntos 2 a 9 los decide el dueño. Antes de la primera versión publicada de la CLI se cambian sin migrar nada; después serían `v2`. Además de los `SUPUESTO` 1, 2, 3 y 5 del plan, son estos:

1. **`UnknownKid` y `MalformedKey` son rupturas** (punto 5). Un JWKS embebido desactualizado también daría `UnknownKid`. ¿Deben dar 3 en lugar de 1?
2. **Se listan todos los hallazgos, con tope** (punto 6). ¿Se aprueban el tope de 1000 por paso y `omitted`, o basta el primer hallazgo de cada paso?
3. **`DuplicateEntry` y `CaseCollision`** (punto 4). ¿Se aprueban como códigos propios? `CaseCollision` marca cada ruta del grupo, también la que sí está listada.
4. **`TooLarge` es una ruptura** (punto 9). ¿Se aprueba el límite de 256 MiB? ¿Un archivo más grande debe dar 3 en lugar de 1?
5. **La forma de `manifest.jws` se revisa sin llaves** (punto 3). Un token mal formado da 1 aunque no haya JWKS. ¿Se aprueba?
6. **Una versión desconocida es solo un entero `v` distinto de 1** (punto 4). Cualquier otro manifiesto que no se puede leer es una ruptura. ¿Se aprueba?
7. **U+FFFD en una ruta con un sustituto suelto** (punto 2).
8. **`manifestSha256` de cualquier contenido** (punto 2). ¿Debe ir aunque `manifest.json` no sea un manifiesto?

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Detenerse en el primer paso que falla | El perito tendría que corregir y volver a correr para ver la siguiente falla. TST-041 pide la ruptura de la cadena aunque otro paso falle antes |
| Solo la primera ruptura de cada paso, como `VerifyFiles` | Un paquete con dos archivos cambiados diría solo uno. Listar todos cuesta poco, y el orden fijo da los mismos bytes |
| Un reporte con texto en es-MX | Dos implementaciones tendrían que coincidir en cada frase. El texto es de la CLI, y el reporte se compara por bytes |
| Claves en español | Las demás especificaciones (`jornada-manifest/v1`, `jornada-anchor/v1`) usan claves en inglés. Lo pregunta el `SUPUESTO` 1 del plan |
| Incluir la hora de la verificación o la ruta del ZIP | Rompe la igualdad de bytes entre corridas y máquinas, y la ruta local puede llevar datos del perito |
| Leer el JWKS de dentro del paquete | Quien altera el paquete pondría su propia llave. Es la inyección de llave que ADR-IMP-011 ya descarta en el encabezado |
| Que `NotImplemented` no cuente para el veredicto (íntegro → 0 con solo los pasos 1 y 2) | Un perito podría tomar el 0 de una versión temprana como prueba de un paquete cuyas cadenas, pruebas y anclajes nadie revisó. La prueba de "íntegro → 0" de TST-045 espera a la parte que implemente el último paso |
| Sin tope de hallazgos | Un manifiesto con un rango de anclajes de 3.6 millones de días daría un reporte de cientos de MB |
| `ExtraFile` para una ruta repetida, como `VerifyFiles` | `DuplicateEntry` dice la causa. `ExtraFile` queda para una ruta que el manifiesto no lista |
| Salida 1 para una versión desconocida | Un paquete más nuevo no es un paquete roto: 3 dice "actualice el verificador" |

## Consecuencias

- **Positivas:**
  - la CLI, la página y el verificador Python comparten un solo veredicto, que se compara byte a byte (TST-045 parte C);
  - cada falla tiene un código y una ruta, igual en toda implementación, y el perito ve todas las de un paso en una sola corrida;
  - la CLI solo da formato. La lógica vive en la biblioteca, sin red ni disco.
- **Negativas:**
  - es una especificación más que congelar con la primera versión publicada de la CLI;
  - hasta 31c-2 ningún paquete da 0. La CLI de 31b y su prueba de integración de TST-045 verán un 3 con el paquete íntegro;
  - las dos implementaciones repiten las reglas de orden (unidades UTF-16 y el orden de los códigos) y de lectura (hasta `bytes` + 1);
  - un ZIP no se lee igual en todas partes. Python decodifica en cp437 un nombre sin la marca UTF-8, y .NET, por omisión, en UTF-8. 31b debe fijar cómo se lee (punto 7 del plan).

## Estado

Propuesto, 2026-12-12 (BLK-F1-031 parte 31a-1). Lo decide el dueño (`PREGUNTA ABIERTA` en el PR y en la nota del bloque).

## Trazabilidad

BLK-F1-031; RF-AUT-003, RF-AUT-004; SEC-009; TST-041, TST-045; 05 §5.7; 04 REP-028; D61; ADR-IMP-010 (`jornada-manifest/v1` y sus revisiones entre archivos), ADR-IMP-011 (`jornada-signature/v1` y el orden de sus rupturas).
