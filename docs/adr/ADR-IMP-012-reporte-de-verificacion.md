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
- Las de los pasos 3 a 5 también existen, pero no recorren un paquete:
  - `LedgerV1.Genesis` y `EntryHash`, `LedgerEntryV1.Parse` y `PackageV1.ParseLedgerLines`. `ChainVerifier` recorre entradas **guardadas**, con su `entryHash`; las líneas del paquete no lo llevan;
  - `ProofV1.Verify(prueba, anclaje)` (ADR-IMP-010);
  - `AnchorVerifier.Verify`, con la sobrecarga de rango (`fromDate`, `previousAnchorSha256`; ADR-IMP-009).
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
   - **La fuente (`PackageSource`)** es abstracta: las rutas en el orden de las entradas (una ruta repetida aparece repetida) y una función que abre cada entrada por su índice. `PackageSource.FromZip` y `PackageSource.FromDirectory` la arman desde un ZIP o una carpeta, sin las entradas de directorio del ZIP (punto 14); la CLI (31b-1) las usa. El verificador abre cada entrada a lo más una vez, también una más grande que el límite de memoria, y no guarda sus bytes después de usarlos (punto 12).
   - **Nunca lanza una excepción por lo que trae el paquete.** Una entrada que falta, sobra, está repetida, no se puede leer o no coincide es un hallazgo. Unos bytes que no son un manifiesto o una firma también.
     - Un error de lectura de la fuente (`IOException`, `InvalidDataException`, `NotSupportedException` o `UnauthorizedAccessException`; en Python `OSError`, `ZipFormatError` de una entrada que rompe una regla del punto 14, `zlib.error`, `EOFError`, y `RuntimeError`, `NotImplementedError` y `BadZipFile` de otra fuente) o un *stream* nulo son el hallazgo `UnreadableEntry`.
     - Cualquier otra excepción es una falla de la fuente y se propaga.
     - Una fuente con una ruta nula o unas opciones fuera de forma son una falla del llamador (`ArgumentException`).
   - **La biblioteca no escribe texto para personas.** El reporte lleva códigos. Los textos en es-MX y su formato son de la CLI (31b-1).
   - **En Python**, `verify_package(paquete, jwks)` de `jornada_ledger_ref.py` recibe un ZIP, una carpeta o una `PackageSource`, y da los mismos bytes.
     - Lee el ZIP con su propio lector (`zip_source`, punto 14), no con `zipfile`.
     - Su comando `verify <paquete> [--jwks <archivo>] [--json]` sale con 2 si el JWKS o la ruta del paquete no existe o no se puede leer, y con 1 si el archivo no es un ZIP (punto 10). Una entrada que no se puede leer **dentro** del paquete sigue siendo un hallazgo del reporte.
2. **El reporte es `jornada-verify-report/v1`: los bytes canónicos (JCS) de un objeto.**

   ```json
   {"anchorStart":{"date":"2027-01-14","prevAnchorSha256":"c327…"},
    "chainBreak":{"code":"LeafMismatch","employee":"0193c1d0-…","fromSeq":3,"path":"ledger/0193c1d0-….jsonl","seq":6,"step":3},
    "firstBreak":{"code":"Sha256Mismatch","path":"ledger/0193c1d0-….jsonl","step":1},
    "package":{"folio":"0193f300-…","kid":"export-signing-v1","manifestSha256":"ee6d…","verificationCode":"K9M4-XP3D-V7Q2"},
    "spec":"jornada-verify-report/v1",
    "steps":[{"findings":[{"code":"Sha256Mismatch","path":"ledger/0193c1d0-….jsonl"}],"name":"files","omitted":0,"reason":null,"status":"failed","step":1},
             {"findings":[],"name":"signature","omitted":0,"reason":null,"status":"passed","step":2},
             {"findings":[{"code":"LeafMismatch","employee":"0193c1d0-…","fromSeq":3,"path":"ledger/0193c1d0-….jsonl","seq":6}],"name":"chains",…,"status":"failed","step":3},
             …,
             {"findings":[],"name":"data","omitted":0,"reason":"NotImplemented","status":"notEvaluated","step":6}],
    "tool":"Jornada.Verifier/1.0.0",
    "verdict":"Mismatch"}
   ```

   - **Claves en inglés** (`SUPUESTO` 1 del plan). No lleva la hora ni rutas locales: el mismo paquete, con las mismas llaves y opciones, da los mismos bytes en cualquier máquina.
   - **`tool`** nombra la implementación que escribió el reporte: ASCII imprimible sin espacios, de 1 a 128 caracteres. La biblioteca escribe `Jornada.Verifier/{versión}`, el verificador Python `jornada_ledger_ref.py`, y la CLI `jornada-verify/{versión}`. Es el único miembro en el que dos implementaciones difieren.
   - **`package`** es lo que el verificador leyó para nombrar el paquete. Cada miembro es `null` si no lo pudo leer:
     - `folio` y `verificationCode` vienen de un `manifest.json` de versión 1;
     - `manifestSha256` (hex minúscula) es el SHA-256 de los bytes de `manifest.json`, sean lo que sean, siempre que el paquete tenga exactamente una entrada con ese nombre y se pueda leer. Es el hash que busca `/verify` (31e);
     - `kid` viene del encabezado de `manifest.jws`, una vez que el encabezado es del perfil (ADR-IMP-011).
   - **`steps`** son siempre los seis, en su orden. Cada uno lleva:
     - `step` (1 a 6) y `name` (`files`, `signature`, `chains`, `proofs`, `anchors`, `data`);
     - `status`: `passed`, `failed` (tiene hallazgos) o `notEvaluated` (le falta su insumo);
     - `reason`: solo con `notEvaluated`, y si no, `null`. Puede ser `NoKeys`, `NoManifest`, `UnsupportedVersion`, `NotImplemented` o `NoAnchors`;
     - `findings` y `omitted` (punto 9).
   - **Un hallazgo** es `{"code","path"}` y nombra la ruta del paquete a la que se refiere.
     - `RowsMismatch` agrega `expected` (las `rows` del manifiesto) y `actual` (las líneas del archivo).
     - Una ruptura de una cadena (paso 3) agrega `employee`, `seq` y `fromSeq` (punto 6), y su ruta es `ledger/{employeeId}.jsonl`. Ningún otro hallazgo los lleva.
     - JCS no admite sustitutos sueltos, así que una ruta que trae uno lo escribe como U+FFFD; un par de sustitutos se escribe como el carácter que forma.
   - **`verdict`** es `Intact`, `Mismatch` o `Incomplete` (punto 10).
   - **`anchorStart`** es el punto de partida que el paso 5 acepta sin comprobarlo (`SUPUESTO` 6 del plan): `{"date","prevAnchorSha256"}`, el primer día de `anchors` y el `prevAnchorSha256` de su documento. Es `null` si el manifiesto no tiene rango o ese documento no se puede leer como un anclaje de `jornada-anchor/v1`. Solo `--online` (31h) lo liga al testigo público.
   - **`firstBreak`** es el primer hallazgo del primer paso que falló, con su `step`, o `null`.
   - **`chainBreak`** es el primer hallazgo del paso 3 que nombra a un trabajador (la ruptura de una cadena, con `employee`, `seq` y `fromSeq`). Si el paso 3 no tiene ninguno, es su primer hallazgo (un `UnexpectedFile` de `ledger/`); si ese paso no falló, el primero del paso 4; si no, `null`.
     - Va aparte para que el trabajador, el `seq` y el `fromSeq` de una cadena rota (TST-041) estén en el reporte aunque el paso 1 falle antes, y aunque un archivo de `ledger/` que no es de ninguna cadena se ordene antes que ella en el paso 3 (desde la revisión de 31a-2).
     - Solo cuentan los hallazgos listados: si más de 1000 de esos archivos se ordenan antes de toda cadena rota, la ruptura queda entre los `omitted`.
   - **La especificación sigue abierta hasta la primera versión publicada de la CLI (31i).** 31a-2 agregó los hallazgos de las cadenas (`employee`, `seq`, `fromSeq`) y `anchorStart`; 31c-2 agrega los del paso 6. Después de 31i, un cambio incompatible es `v2`, con vectores nuevos y otro ADR.
3. **Todos los pasos corren. Un paso solo queda sin evaluar si le falta su insumo** (`SUPUESTO` 2 del plan).
   - El paso 1 corre siempre. Las revisiones de las entradas no necesitan manifiesto; sin un `manifest.json` legible de versión 1, no hay archivos que comparar.
   - El paso 2 revisa siempre la forma de `manifest.jws`, aunque no haya llaves ni manifiesto: un token mal formado falla. Después:
     - sin un `manifest.json` legible queda `NoManifest`;
     - sin llaves queda `NoKeys`;
     - si no, verifica.
   - Los pasos 3 a 5 corren con un `manifest.json` de versión 1. Sin él quedan `NoManifest`, o `UnsupportedVersion` si es de otra versión.
   - El paso 5 queda `NoAnchors` si el manifiesto no tiene rango de anclajes (`anchors: null`) y no lista archivos en `anclajes/`.
   - El paso 6 queda `NotImplemented` hasta 31c-2. Como todo paso sin evaluar, hace que el veredicto sea `Incomplete` (punto 10).
4. **Hallazgos del paso 1.**
   - **De las entradas, sin leerlas:**
     - `DuplicateEntry`: una ruta aparece en más de una entrada. Ninguna de sus copias se compara: no se sabe cuál vería una persona. `VerifyFiles` lo llama `ExtraFile`;
     - `CaseCollision`: cada ruta de un grupo que solo difiere en mayúsculas ASCII (`PackageV1.FoldCase`), como `leeme.txt` junto a `LEEME.txt`. En un sistema de archivos que ignora mayúsculas, una tapa a la otra.
   - **De `manifest.json`:**
     - `MissingManifest`;
     - `DuplicateEntry`;
     - `UnreadableEntry`;
     - `TooLarge` (punto 12);
     - una fase de `ManifestV1.Read`: `ManifestNotCanonical`, `ManifestMalformed`, `ManifestNotSorted` o `ManifestInconsistent`.

     `SUPUESTO:` un manifiesto que es JSON canónico y un objeto cuyo `v` es un entero distinto de 1 no es una ruptura. Es de una versión que este verificador no conoce: el paso queda `notEvaluated` con `UnsupportedVersion`, y la salida es 3 (`SUPUESTO` 3 del plan). Un `v` que no es entero es `ManifestMalformed`.
   - **De cada archivo**, con el recorrido de `VerifyFiles` en orden ordinal, pero hasta el final y no solo hasta el primero: `MissingFile`, `ExtraFile`, `SizeMismatch`, `Sha256Mismatch` y `UnreadableEntry`. Cada archivo se compara hasta sus `bytes` más uno, nunca más; el de una cadena, una prueba o un anclaje, en la misma lectura que lo lee completo para los pasos 3 a 5 (punto 12).
   - **De cada `.jsonl` con `rows` cuyos bytes coinciden:**
     - `MalformedLines`: el lector estricto de `ledger/{employeeId}.jsonl` lo rechaza;
     - `RowsMismatch`: tiene otro número de líneas;
     - `TooLarge`: es más grande que el límite de memoria (punto 12).
   - **De las referencias del manifiesto** (ADR-IMP-010 §10):
     - `TemplateNotListed`: la plantilla;
     - `LedgerNotListed`: el archivo de cada cadena;
     - `BaseProofNotListed`: la prueba de cada `baseDate`;
     - `AnchorNotListed`: el anclaje de cada día de `anchors`.
   - **No entran en el paso 1:**
     - las `rows` de un `.csv`, que son del paso 6 (31c-2) y necesitan un lector RFC 4180;
     - lo que es de los pasos 3 a 5 (puntos 6 a 8): un archivo listado en `ledger/`, `pruebas/` o `anclajes/` que no es de una cadena, de un día o del rango, el corte, las pruebas y los anclajes mismos.
5. **Hallazgos del paso 2:** `MissingSignature`, `DuplicateEntry`, `UnreadableEntry`, `TooLarge` y las rupturas de `ManifestSignatureV1.Verify` en su orden (ADR-IMP-011 §3): `MalformedJws`, `NotCanonicalHeader`, `UnsupportedHeader`, `MalformedSignature`, `UnknownKid`, `MalformedKey` y `BadSignature`.
   - `SUPUESTO:` `UnknownKid` y `MalformedKey` son rupturas (salida 1), como en ADR-IMP-011. Con llaves, un `kid` que el conjunto no lista quiere decir que el paquete no lo firmó una llave en la que el verificador confía.
6. **Hallazgos del paso 3: cada cadena de `manifest.ledger`, hasta su primera ruptura** (31a-2; §3 del plan).
   - **Los pasos 3 a 5 leen lo que trae el paquete, coincida o no con el manifiesto.** El paso 1 dice si coincide. Así, un archivo cambiado y no firmado de nuevo da `Sha256Mismatch` en el paso 1 y, en `chainBreak`, el trabajador y el `seq` de la cadena rota (TST-041).
   - **Una ruptura de una cadena es `{employee, seq, fromSeq, code}`.**
     - `seq` es donde se detecta.
     - `fromSeq` es el primer `seq` después del último punto de control que coincidió; al empezar, el primero del tramo. La entrada cambiada es una de `fromSeq…seq`.
     - Una línea no lleva su hash, así que una línea cambiada solo se ve en el siguiente punto de control. En las rupturas de forma o de lugar, `fromSeq = seq`.
   - **El recorrido**, tramo por tramo de `segments`:
     - el tramo empieza en la génesis (`fromSeq` 1) o en la hoja de la prueba de su `baseDate`, que debe ser la entrada `fromSeq − 1` del mismo trabajador;
     - cada línea es una entrada del tenant del manifiesto y de la cadena, con el `seq` de su lugar; su hash se recalcula (`LedgerV1.EntryHash`);
     - los puntos de control son la hoja de cada prueba del trabajador que está en el paquete (listada en `pruebas/` o la de un `baseDate`) y, en el `seq` del corte, el `entryHash` de `cutoff.chains`.
   - **Códigos**, en el orden en que se revisan:
     - el archivo de la cadena: `MissingFile`, `DuplicateEntry`, `UnreadableEntry`, `TooLarge` o `MalformedLines`, en el primer `seq` de la cadena;
     - `MissingBase`: la prueba del `baseDate` no está una sola vez, no se puede leer o no es una prueba canónica;
     - `BaseNotLeaf`: su hoja no es la entrada `fromSeq − 1` del trabajador;
     - `MissingEntries`: el archivo se acaba antes del último `seq` de los tramos (`seq` es el primero que falta);
     - `MalformedEntry`, `WrongChain` (otro tenant u otro trabajador) y `SeqMismatch` (una línea quitada, repetida o movida), como en `ChainVerifier`;
     - `LeafMismatch`: el hash recalculado no es la hoja de un día probado;
     - `CutoffMismatch`: no es el hash del corte;
     - `ExtraEntries`: sobran líneas después del último tramo (`seq` es el último `seq` de los tramos).
   - **`UnexpectedFile`:** un archivo listado en `ledger/` que no es el de una cadena de `ledger`.
   - Una cadena del corte sin cadena en `ledger` no se recorre.
7. **Hallazgos del paso 4: cada prueba, hasta su primera ruptura.**
   - Se revisan las pruebas listadas con la ruta `pruebas/{fecha}/{employeeId}.json` y la de cada `baseDate`, listada o no, por ruta.
   - **Códigos**, en el orden en que se revisan:
     - la entrada: `MissingFile`, `DuplicateEntry`, `UnreadableEntry` o `TooLarge`;
     - `ProofNotCanonical` y `MalformedProof`;
     - `WrongTenant`: no es del tenant del manifiesto;
     - `WrongDate`: no es del día de su ruta;
     - `WrongEmployee`: su hoja no es del trabajador de su ruta;
     - `MissingAnchor`: el día está fuera de `anchors`, o `anclajes/{fecha}.json` no está una sola vez o no se puede leer;
     - las rupturas de `ProofV1.Verify` en su orden: `AnchorSha256Mismatch`, `AnchorNotCanonical`, `MalformedAnchor`, `WrongTenant`, `WrongDate`, `WrongEmployer`, `LeafCountMismatch`, `TenantLeafCountMismatch`, `LeafPathMismatch` y `TenantPathMismatch`.
   - **`UnexpectedFile`:** un archivo listado en `pruebas/` sin la ruta de un día y un trabajador.
8. **Hallazgos del paso 5: la cadena de anclajes del rango, hasta su primera ruptura.**
   - `AnchorVerifier.Verify` de rango, desde el primer día de `anchors` y desde el `prevAnchorSha256` de su documento (`anchorStart`), hasta el último día.
   - **Códigos**, en el día donde se rompe: `AnchorNotCanonical`, `MalformedAnchor`, `WrongTenant`, `DayGap` (el documento de un día falta o es de otro día), `PrevAnchorMismatch` (un documento reescrito) y `TenantRootMismatch`. Un documento repetido, ilegible o demasiado grande es su propio código en ese día.
   - **`UnexpectedFile`:** un archivo listado en `anclajes/` que no es el anclaje de un día del rango.
   - Sin rango y sin esos archivos, el paso queda `NoAnchors` (punto 3).
9. **Orden y tope de los hallazgos.** Dentro de un paso:
   - se ordenan por ruta, en orden ordinal de unidades UTF-16 (como `VerifyFiles`), y en la misma ruta por el orden de los códigos de `VerifyFindingCode` (el de los puntos 4 a 8);
   - los pasos 3 a 5 tienen a lo más un hallazgo por ruta, así que su orden es el de las rutas: las cadenas por trabajador (`AnchorV1.CompareIds`, que es el orden de sus rutas), y las pruebas y los anclajes por día;
   - un hallazgo repetido se cuenta una vez;
   - se listan a lo más 1000, y `omitted` cuenta los demás.

   Así no se nota el orden de trabajo, ni el de las entradas del ZIP, ni el de un diccionario. `SUPUESTO:` el tope existe porque el rango de anclajes puede abarcar miles de años: el verificador guarda los primeros 1000 días sin anclaje y cuenta el resto sin guardarlo.
10. **Veredicto y códigos de salida** (`SUPUESTO` 3 del plan):

    | Código | `verdict` | Significado |
    |---|---|---|
    | 0 | `Intact` | Los seis pasos pasaron |
    | 1 | `Mismatch` | Al menos un paso falló. La CLI también da 1, sin reporte, si el archivo no es un ZIP que se pueda leer (punto 14) |
    | 2 | — | Uso: argumentos inválidos, o un JWKS o una ruta del paquete que no existe o no se puede leer, o un paquete que no es un archivo en el que se pueda hacer `Seek` (una tubería; desde 31b-2). Es solo de la CLI |
    | 3 | `Incomplete` | Ningún paso falló, pero alguno quedó sin evaluar: `NoKeys`, `NoManifest`, `UnsupportedVersion`, `NotImplemented` o `NoAnchors` |

    - Gana el peor veredicto: `Mismatch` sobre `Incomplete` sobre `Intact`.
    - **El veredicto es `Incomplete` mientras algún paso sea `NotImplemented`.** Un paso que esta versión todavía no implementa cuenta como cualquier paso sin evaluar. Un verificador de integridad nunca da `Intact` (0) a un paquete cuyas cadenas, pruebas y anclajes no revisó: un perito podría tomar el 0 de una versión temprana como prueba.
    - Por eso, hasta que 31c-2 implemente el paso 6, un paquete íntegro da 3, y un paquete con una ruptura en los pasos 1 a 5 da 1.
    - La primera parte que implemente el último paso que falta regenera los vectores de `verify-v1`, para que el paquete íntegro dé 0.
11. **De dónde salen las llaves** (`SUPUESTO` 5 del plan).
    - La biblioteca recibe un `JwksV1` o `null`, y nunca lee llaves del paquete: una firma que trae su propia llave no prueba nada.
    - La CLI usa el JWKS embebido, que está vacío hasta producción y se actualiza por PR después de publicar cada llave, o el que se le da con `--jwks`. `--online` (31h) baja el publicado.
    - Sin llaves (`null` o un conjunto sin entradas), el paso 2 queda `NoKeys` y la salida es 3.
12. **Límite de memoria y una sola lectura** (SEC-009). `SUPUESTO:` el verificador lee completos en memoria, hasta `MaxEntryBytes` (256 MiB por omisión), solo:
    - `manifest.json` y `manifest.jws`;
    - cada `.jsonl` cuyas líneas cuenta;
    - los archivos de los pasos 3 a 5: el de cada cadena, cada prueba y cada anclaje del rango.

    Uno más grande es el hallazgo `TooLarge` en su paso, que es una ruptura. Cada entrada se abre una sola vez, también una más grande que el límite: el archivo de una cadena, una prueba o un anclaje se compara (paso 1, hasta sus `bytes` más uno) en la misma lectura que lo lee completo, así que los pasos 1 y 3 a 5 juzgan los mismos bytes. Todo otro archivo se resume mientras se lee, hasta sus `bytes` más uno.

    **Una falla de lectura después de esa ventana** (desde 31b-1, por la revisión de #360). Si la lectura completa falla después de los `bytes` más uno del archivo (por ejemplo, una entrada de ZIP más larga que lo listado y dañada al final), el paso 1 da su comparación (`SizeMismatch`), lo mismo que daría ese archivo en `datos/`, y el paso que lo lee completo da `UnreadableEntry`. Una falla dentro de la ventana es `UnreadableEntry` en los dos.

    **La memoria no crece con el número de entradas** (desde la revisión de 31a-2). Ningún paso guarda los bytes de una entrada para otro: se sueltan en cuanto se usan. El orden de lectura lo permite:
    1. `manifest.json` y `manifest.jws`;
    2. los anclajes del rango, día por día, cada uno con las pruebas de su día, que se comprueban contra él mientras está en memoria. De una prueba solo se guardan su hoja (un punto de control del paso 3) y su hallazgo. Después, los días que el paso 5 no alcanzó y tienen pruebas o un anclaje listado;
    3. el archivo de cada cadena, que el paso 1 compara y el paso 3 recorre en la misma lectura. Sus líneas se cuentan y se recorren sin hacer una lista de ellas;
    4. todo otro archivo. Un `.jsonl` con `rows` se guarda, hasta el límite, solo mientras se cuentan sus líneas.

    En todo momento el verificador guarda los bytes de a lo más dos entradas (`manifest.json` y `manifest.jws`, o un anclaje y una prueba de su día), los búferes de leer y analizar la entrada en curso (unas cuantas veces su tamaño), el manifiesto analizado y unos pocos valores por ruta (la hoja de cada prueba y los hallazgos). El pico queda acotado por un múltiplo pequeño de `MaxEntryBytes`, más lo proporcional al manifiesto, sin importar cuántas entradas traiga el paquete. Un paquete hostil con miles de cadenas de 256 MiB que se comprimen a unos KB cada una ya no agota la memoria. Lo prueba `PackageVerifierMemoryTests` (punto 13). El verificador Python sigue el mismo orden y la misma lectura única, pero su memoria no se prueba: solo sus bytes.

13. **Las mismas pruebas que las otras especificaciones (TST-045).**
    - **Vectores dorados** en `tests/Jornada.Verifier.Tests/vectors/verify-v1/verify.json`. Los genera `VerifyVectors.cs`; la prueba exige que el archivo sea exactamente lo que genera, y se regenera con `JORNADA_WRITE_VECTORS=1`.
      - El paquete es coherente y de un solo tenant (`VerifyPackage.cs`, desde 31a-2): una cadena desde su génesis, otra desde la hoja de su día base, una cadena solo del corte, sus pruebas y cuatro anclajes con hojas de otros trabajadores y de otra razón social. Lleva su `manifest.json` y un `manifest.jws` firmado con la llave de prueba v1 de `signature-v1`.
      - 95 casos quitan, agregan, reemplazan o vuelven ilegibles entradas, y dan el código de salida y los bytes exactos del reporte. El generador comprueba el código de salida, `firstBreak` y `chainBreak` (con su `seq` y su `fromSeq`) de cada caso, escritos a mano.
      - Los casos cubren cada código de hallazgo y cada razón, el tope de 1000 con `omitted`, y casos de dos fallas que fijan el orden. Uno fija `chainBreak` con un `UnexpectedFile` de `ledger/` ordenado antes de la cadena rota (punto 2); otro, lo que hoy da la cola de un tramo después de su último día probado (`PREGUNTA ABIERTA` 12).
      - Hoy ningún caso da 0: los casos íntegros dan 3 (punto 10), y los demás dan 1 o 3 (85 y 10). `Intact` se prueba con un reporte armado con los seis pasos aprobados, hasta que 31c-2 regenere los vectores.
    - **C#** da cada reporte byte a byte desde memoria y desde un ZIP de `System.IO.Compression`.
    - **Python** da cada reporte desde memoria y desde un ZIP escrito con `zipfile` y leído con `zip_source` (punto 14), y el del paquete íntegro también desde una carpeta. Los dos escriben con `"tool":"jornada-verify-vectors"`, así que comparan bytes exactos. `check-vectors` también corre el comando `verify` sobre un ZIP íntegro (3), un JWKS o un paquete que no existe (2) y un archivo que no es un ZIP (1), y cada caso de las reglas del punto 14. Desde 31b-2 corre también un FIFO (2); desde la revisión de #362, `/dev/null` (1, sin reporte), los dos solo donde la plataforma los tiene, y un *stream* sin `Seek` (2, cerrado y sin reporte).
    - **La CLI** (`tests/Jornada.Verifier.Cli.Tests`, desde 31b-1) da con `--json` el reporte de los vectores con su `tool`, y el mismo reporte, código y stderr que `verify --json` de Python sobre casos de los vectores y sobre cada caso de las reglas del punto 14, que las dos implementaciones arman igual byte a byte.
    - **Pruebas de especificación:**
      - ningún byte cambiado, quitado o agregado en ninguna entrada lanza una excepción, y todos dan 1;
      - el verificador coincide con `VerifyFiles` en cada caso de `files.json`;
      - un sustituto suelto se escribe como U+FFFD;
      - cada entrada se abre una vez y un archivo se lee hasta sus `bytes` más uno;
      - `chainBreak` es la ruptura de una cadena aunque un `UnexpectedFile` de `ledger/` vaya antes en el paso 3, y ese `UnexpectedFile` si no hay ruptura;
      - un paquete íntegro pasa los pasos 1 a 5 y da 3 mientras el paso 6 sea `NotImplemented`;
      - una lectura que falla después de los `bytes` más uno de un archivo de `ledger/` da `SizeMismatch` en el paso 1 y `UnreadableEntry` en el 3, y dentro de esa ventana `UnreadableEntry` en los dos (punto 12; también en Python);
      - el reporte rechaza escribirse fuera de su forma, también una ruptura de cadena sin todos sus campos o con `fromSeq` fuera de `1…seq`.
    - **Memoria** (`PackageVerifierMemoryTests`, SEC-009; punto 12): un paquete de seis cadenas, seis pruebas y tres anclajes de 4 MiB cada uno, cuyos bytes la fuente genera mientras se leen, se verifica midiendo el montículo administrado alcanzable cada vez que el verificador abre una entrada. Antes de una cadena o un anclaje no guarda los bytes de ninguna entrada, y antes de una prueba solo los del anclaje de su día; con un límite menor que esas entradas (todas `TooLarge`), ninguna. Cada entrada se abre una vez. La prueba corre sola, en su propia colección, y primero verifica el paquete una vez para que los búferes que el runtime guarda en su *pool* compartido no se cuenten como del verificador. Con la caché de bytes anterior falla.
    - **Paquetes dorados del escritor real** (desde 31b-2; `SUPUESTO` 55 y 56 de la nota del bloque). `vectors/verify-v1/packages/` guarda tres ZIP que escribe `EvidencePackageWriter` sobre SQL Server y Azurite, con ids fijos, un reloj fijo y la firma determinista de la llave v1: dos tramos de una cadena (desde el génesis y desde la hoja de un día base), días sin anclaje con un tramo que termina antes del corte, y dos razones sociales. Su prueba de integración los regenera con `JORNADA_WRITE_VECTORS=1` y, en una corrida normal, compara sus entradas (no los bytes del ZIP). `packages.json` (de `PackageCaseVectors.cs`) tiene 21 casos sobre ellos, con su código y los bytes de su reporte, que C# (`PackageCaseGoldenVectorTests`) y Python (`check-vectors`) dan igual leyendo cada ZIP con su propio lector; la CLI da el de cada paquete íntegro con su `tool`, el mismo que Python.
    - **Integración:** `EvidencePackageTests` corre `PackageVerifierV1` sobre cada ZIP del escritor real y exige los pasos 1 a 5 aprobados, además de su propia verificación, que queda como segundo testigo. Desde 31b-2 corre la CLI (`dotnet Jornada.Verifier.Cli.dll`) y `python3 -I jornada_ledger_ref.py verify --json` como **procesos**, que deben dar el mismo reporte salvo `tool` (`SUPUESTO` 57):
      - TST-045: el ZIP que guarda el job, íntegro (3 hasta 31c-2) y con un byte cambiado en `datos/marcajes.csv` (1, `Sha256Mismatch` en esa ruta);
      - TST-041: treinta días anclados en los que el DBA cambia `occurredAt` de una entrada y de su marcaje. La exportación honesta se niega (`ExportEvidenceIntegrity`); el paquete de un generador comprometido (la evidencia sin comprobar y una llave de prueba) da 1 con `chainBreak` en el trabajador, el `seq` y el tramo. Con las llaves de la plataforma, ese paquete da 1 con `firstBreak` `UnknownKid` (paso 2) y la misma `chainBreak`, igual en la CLI y en Python (revisión de #362). El paquete de antes del cambio sigue sin ruptura.

14. **Cómo se lee un ZIP o una carpeta** (31b-1; `SUPUESTO` 41 a 44 y 47 de la nota del bloque). C# (`PackageZip`, detrás de `PackageSource.FromZip`) y Python (`zip_source`) leen la estructura del ZIP por su cuenta, con las mismas reglas, y solo usan el *inflate* de su biblioteca base. `ZipArchive` (.NET 10) no revisa el CRC-32, da los bytes cifrados de una entrada cifrada, no compara el nombre local, decodifica en UTF-8 un nombre sin la marca y acepta Deflate64; `zipfile` decodifica ese nombre en cp437, usa el campo 0x7075 y acepta bzip2 y LZMA. Con ellos, el mismo ZIP daría reportes distintos.
    - **El archivo.** Si rompe una de estas reglas, no es un ZIP: la CLI y `verify` dan 1, sin reporte, porque no hay paquete que nombrar.
      - El registro final termina exactamente al final del archivo (el último lugar con su firma y con un comentario que llega al final), en un solo disco.
      - Un localizador Zip64 apunta a un registro Zip64 que termina exactamente en el localizador, y cada valor del registro final es el suyo o su marcador; un marcador sin localizador rompe la regla.
      - El directorio central termina donde empieza el registro final (o el Zip64) y trae exactamente los registros que anuncia. Los campos extra se llenan exactamente; el Zip64 aparece a lo más una vez y trae los valores que su registro marca. El disco de cada entrada es 0.
      - Un nombre con la marca UTF-8 (bit 11) es UTF-8 estricto; sin ella, cp437. Un nombre que termina en `/` es un directorio y no se lista.
    - **Una entrada.** Si rompe una de estas reglas, se lista y es `UnreadableEntry` al abrirla o leerla.
      - Los bits 0 (cifrado), 5 y 6 en cero, en el directorio central y en el encabezado local.
      - Stored (0) o Deflate (8), el mismo en el encabezado local; Stored con el mismo tamaño comprimido y sin comprimir.
      - Sin el campo 0x7075. El encabezado local con su firma y exactamente los bytes del nombre, y los datos antes del directorio central.
      - Su *stream* da a lo más su tamaño sin comprimir. Si los datos se acaban antes, están dañados. La lectura después del último byte revisa que no haya más datos y el CRC-32, así que ese error llega después de dar todos los bytes, con cualquier tamaño de lectura. Los bytes comprimidos que sobran después del bloque final se ignoran. Un Deflate dañado puede verse en otro punto en `DeflateStream` y en `zlib`; las dos implementaciones dan 1.
      - Solo se infla lo que se pide: una bomba de descompresión no pasa del límite del punto 12.
    - **Una carpeta** (`PackageSource.FromDirectory`, `directory_source`): todos los archivos, también los ocultos, en orden ordinal de unidades UTF-16; un enlace simbólico es una entrada que no se puede abrir y nunca se sigue; una carpeta que no se puede listar es un error de la fuente, y la CLI da 2.
    - **La CLI** solo da formato: lee los argumentos, el JWKS (embebido o `--jwks`) y el paquete, corre `PackageVerifierV1` y escribe el reporte canónico (`--json`) o el texto en es-MX, en UTF-8 y con LF. Su `tool` es `jornada-verify/{versión}`. `--online` da 3 hasta 31h.
    - **Una tubería no es un paquete** (desde 31b-2, por la revisión de #361; `SUPUESTO` 51). El ZIP se lee desde su final, así que la CLI solo lee un archivo en el que se pueda hacer `Seek`. .NET no distingue un FIFO de un archivo antes de abrirlo, y abrirlo espera a un escritor: la CLI lo abre en un hilo propio, espera hasta 10 s y cierra lo que se abra después. Un FIFO sin escritor (al plazo) y un *stream* sin `Seek` (`<(…)`, `/dev/stdin` desde una tubería) dan 2, sin reporte. Python no abre un FIFO ni un *socket* y revisa `seekable()`: también 2. Un dispositivo en el que se puede hacer `Seek` (`/dev/null`) se lee como archivo.

## `PREGUNTA ABIERTA`

Los `SUPUESTO` de los puntos 2 a 12 y 14 los decide el dueño. Antes de la primera versión publicada de la CLI se cambian sin migrar nada; después serían `v2`. Además de los `SUPUESTO` 1, 2, 3 y 5 del plan, son estos:

1. **`UnknownKid` y `MalformedKey` son rupturas** (punto 5). Un JWKS embebido desactualizado también daría `UnknownKid`. ¿Deben dar 3 en lugar de 1?
2. **Se listan todos los hallazgos, con tope** (punto 9). ¿Se aprueban el tope de 1000 por paso y `omitted`, o basta el primer hallazgo de cada paso?
3. **`DuplicateEntry` y `CaseCollision`** (punto 4). ¿Se aprueban como códigos propios? `CaseCollision` marca cada ruta del grupo, también la que sí está listada.
4. **`TooLarge` es una ruptura** (punto 12). ¿Se aprueba el límite de 256 MiB? ¿Un archivo más grande debe dar 3 en lugar de 1?
5. **La forma de `manifest.jws` se revisa sin llaves** (punto 3). Un token mal formado da 1 aunque no haya JWKS. ¿Se aprueba?
6. **Una versión desconocida es solo un entero `v` distinto de 1** (punto 4). Cualquier otro manifiesto que no se puede leer es una ruptura. ¿Se aprueba?
7. **U+FFFD en una ruta con un sustituto suelto** (punto 2).
8. **`manifestSha256` de cualquier contenido** (punto 2). ¿Debe ir aunque `manifest.json` no sea un manifiesto?

Desde 31a-2 (`SUPUESTO` 32 a 40 de la nota del bloque):

9. **Una ruptura por cadena, por prueba y en la cadena de anclajes** (puntos 6 a 8). Lo que sigue a la primera ruptura no se revisa. ¿Se aprueba?
10. **Los puntos de control** (punto 6). La hoja de toda prueba del trabajador que está en el paquete cuenta, aunque el paso 4 la rechace. ¿Se aprueba?
11. **Los nombres de las rupturas del paso 3** (punto 6): `MissingEntries`, `ExtraEntries`, `MissingBase`, `BaseNotLeaf`, `LeafMismatch` y `CutoffMismatch`. ¿Se aprueban?
12. **El corte solo se compara si un tramo llega a él** (punto 6). Las entradas después del último punto de control de un tramo que termina antes del corte no se comprueban; solo las protege la firma. El escritor honesto produce ese caso (un periodo que termina en un día aún no anclado). Antes de que el paso 6 permita el 0: ¿el reporte nombra ese tramo sin cambiar el veredicto, da 3, o se exige que cada tramo termine en un punto de control? Un caso de `verify-v1` fija lo que pasa hoy: B con el tramo 3 a 6, la hoja de su `seq` 5 probada, el corte en el `seq` 7 (fuera del paquete) y el `seq` 6 cambiado y firmado de nuevo da 3, sin `chainBreak`. La decisión lo regenera.
13. **Los pasos 3 a 5 leen lo que trae el paquete** (puntos 6 y 12), coincida o no con el manifiesto, y leen completos sus archivos. ¿Se aprueba?
14. **`NoAnchors`** (punto 3). Un paquete sin anclajes todavía da 3, nunca 0. ¿Se aprueba?
15. **El anclaje de una prueba debe estar en el rango, y `UnexpectedFile`** (puntos 6 a 8). ¿Se aprueba?
16. **`anchorStart` en el reporte** (punto 2). ¿Debe la CLI decirlo en su texto aunque el paso 5 pase?
17. **No se exige una prueba por cada día con entradas** (punto 7). ¿Se exige? Sería una revisión más de ADR-IMP-010 §10.

Desde 31b-1 (`SUPUESTO` 41 a 50 de la nota del bloque):

18. **Un lector de ZIP propio en C# y en Python** (punto 14). ¿Se aprueba mantener los dos, o basta `ZipArchive` en la CLI y que el reporte de un ZIP raro difiera?
19. **Nombres sin la marca UTF-8 en cp437** (punto 14). Un nombre no ASCII sin la marca nunca coincide con el manifiesto: da `ExtraFile` y `MissingFile`. ¿Debe ser `UnreadableEntry`?
20. **Qué entradas son `UnreadableEntry`** (punto 14): cifradas, con los bits 5 o 6, con otro método, con el campo 0x7075, con un encabezado local distinto, dañadas, más cortas o con otro CRC-32. ¿Se aprueba?
21. **Un archivo especial de una carpeta** (FIFO, *socket*) se abre como archivo, y un FIFO sin escritor detiene la lectura (punto 14). ¿Debe ser `UnreadableEntry` sin abrirse?
22. **`--online` da 3 hasta 31h** (punto 14). ¿Debe ser un error de uso (2)?
23. **El texto de la CLI**: UTF-8 y LF en todo sistema, los caracteres de control de una ruta escritos como `\u{XXXX}` y 20 hallazgos por paso. ¿Se aprueba? ¿En Windows debe escribir CRLF?
24. **Un archivo que no es un ZIP da 1 sin reporte**, también con `--json` (puntos 10 y 14). ¿Debe haber un reporte con un hallazgo del archivo? Cambiaría la especificación.
25. **`FromZip` y `FromDirectory` son públicas en la biblioteca** (puntos 1 y 14). ¿Se aprueba, o la lectura debe vivir solo en la CLI?
26. **Las opciones de la CLI**: cada una va una vez, `--version` y `--ayuda` van solas y `--` termina las opciones. ¿Se aprueba?
27. **El `tool` de la CLI** es `jornada-verify/{versión}` con la versión del ensamblado (hoy 1.0.0). ¿Debe ser la de la publicación (31i)?

Desde 31b-2 (`SUPUESTO` 51, 56 y 57 de la nota del bloque):

28. **Una tubería da 2** (puntos 10 y 14), con 10 s de plazo para abrirla. ¿Se aprueba, o la CLI debe copiar una tubería a memoria, hasta un límite, para aceptar `jornada-verify <(…)`? Un FIFO dentro de una carpeta sigue en la pregunta 21.
29. **21 casos sobre los paquetes dorados** (punto 13), no los 95 de `verify.json`: los de forma se quedan en el paquete sintético. ¿Se aprueba, o deben repetirse sobre los dorados todos los que apliquen?
30. **La CLI como proceso es el ensamblado compilado** (punto 13), no el *dotnet tool* ni un binario de un solo archivo, que son de 31i. ¿Debe la integración instalar también el *dotnet tool* desde un `.nupkg` local, sin publicarlo?

Desde 31c-1 (`SUPUESTO` 60 y 65 de la nota del bloque), lo que leerá el paso 6 en `datos/`:

31. **El separador de `workday.entryHashes`** es `|`, el de las banderas. Un hash en hexadecimal no lo contiene, y un CSV cuyo separador es `|` entrecomilla la celda: el paso 6 lee la celda con RFC 4180 y después la parte. ¿Se aprueba, o se prefiere `;` o un espacio?
32. **La celda lleva solo el hash**, sin el `seq` que `correcciones.csv` sí lleva. Una referencia que no coincide con ningún hash recalculado da `UnknownEntryHash` con archivo, fila y columna, pero sin `seq`, así que la ruptura de la cadena sigue cayendo en el siguiente punto de control. ¿Se agregan `punch.ledgerSeq` y `workday.ledgerSeqs` al vocabulario para que el paso 6 ponga la ruptura en el `seq` exacto?

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Detenerse en el primer paso que falla | El perito tendría que corregir y volver a correr para ver la siguiente falla. TST-041 pide la ruptura de la cadena aunque otro paso falle antes |
| Solo la primera ruptura de cada paso, como `VerifyFiles` | Un paquete con dos archivos cambiados diría solo uno. Listar todos cuesta poco, y el orden fijo da los mismos bytes |
| Un reporte con texto en es-MX | Dos implementaciones tendrían que coincidir en cada frase. El texto es de la CLI, y el reporte se compara por bytes |
| Claves en español | Las demás especificaciones (`jornada-manifest/v1`, `jornada-anchor/v1`) usan claves en inglés. Lo pregunta el `SUPUESTO` 1 del plan |
| Incluir la hora de la verificación o la ruta del ZIP | Rompe la igualdad de bytes entre corridas y máquinas, y la ruta local puede llevar datos del perito |
| Leer el JWKS de dentro del paquete | Quien altera el paquete pondría su propia llave. Es la inyección de llave que ADR-IMP-011 ya descarta en el encabezado |
| Que `NotImplemented` no cuente para el veredicto (íntegro → 0 con solo los pasos 1 a 5) | Un perito podría tomar el 0 de una versión temprana como prueba de un paquete cuyos CSV nadie revisó. La prueba de "íntegro → 0" de TST-045 espera a 31c-2, que implementa el último paso |
| Recorrer las cadenas solo si su archivo coincide con el manifiesto | Un archivo cambiado sin firmar de nuevo daría solo `Sha256Mismatch`, sin trabajador ni `seq`. TST-041 los pide aunque el paso 1 falle |
| Que una línea cambiada se reporte en su propio `seq` | Las líneas no llevan su hash: solo un punto de control la delata. `fromSeq…seq` dice el tramo sin inventar una precisión que el paquete no tiene. 31c-1 agrega referencias por entrada en `datos/` |
| Seguir después de la primera ruptura de una cadena | Una línea quitada desplaza todas las siguientes y daría cientos de hallazgos que dicen lo mismo |
| Sin tope de hallazgos | Un manifiesto con un rango de anclajes de 3.6 millones de días daría un reporte de cientos de MB |
| `ExtraFile` para una ruta repetida, como `VerifyFiles` | `DuplicateEntry` dice la causa. `ExtraFile` queda para una ruta que el manifiesto no lista |
| Salida 1 para una versión desconocida | Un paquete más nuevo no es un paquete roto: 3 dice "actualice el verificador" |
| Guardar los bytes de cada cadena, prueba y anclaje toda la corrida, para que cada paso los tome cuando los necesite (31a-2 antes de su revisión) | Un paquete hostil, con miles de cadenas de 256 MiB que se comprimen a unos KB, agotaría la memoria. Leer en el orden del punto 12 da los mismos reportes con los bytes de a lo más dos entradas |
| Volver a leer una entrada cuando otro paso la necesita | Entre dos lecturas la fuente puede dar otros bytes (una carpeta que cambia), y los pasos juzgarían bytes distintos |
| Mover el `UnexpectedFile` de `ledger/` al paso 1, para que `chainBreak` siga siendo el primer hallazgo del paso 3 | Separaría ese archivo de los de `pruebas/` y `anclajes/`, que son de su paso (puntos 6 a 8), y cambiaría reportes ya fijados. Basta que `chainBreak` busque el primer hallazgo que nombra a un trabajador |
| Leer el ZIP con `ZipArchive` en la CLI y con `zipfile` en Python (31b-1) | Deciden distinto el CRC, una entrada cifrada (.NET da sus bytes cifrados), el nombre local, los métodos y los nombres sin la marca UTF-8, y su API no deja aplicar las reglas por fuera. El mismo ZIP daría dos reportes |
| Que un ZIP que no se puede leer dé un reporte con un hallazgo | No hay paquete que nombrar, y el reporte tendría un hallazgo sin ruta. La salida 1 y el motivo en stderr bastan (`PREGUNTA ABIERTA` 24) |
| Que una falla después de los `bytes` más uno haga ilegible el archivo también para el paso 1 (31a-2 antes de la revisión de #360) | El mismo archivo daba `SizeMismatch` en `datos/` y `UnreadableEntry` en `ledger/`: el paso 1 dependía de que otro paso siguiera leyendo |

## Consecuencias

- **Positivas:**
  - la CLI, la página y el verificador Python comparten un solo veredicto, que se compara byte a byte (TST-045 parte C);
  - cada falla tiene un código y una ruta, igual en toda implementación, y el perito ve todas las de un paso en una sola corrida;
  - la CLI solo da formato. La lógica vive en la biblioteca, sin red; solo lee el disco cuando se le da una carpeta (`FromDirectory`).
- **Negativas:**
  - es una especificación más que congelar con la primera versión publicada de la CLI;
  - hasta 31c-2 ningún paquete da 0. La CLI de 31b-1 y la prueba de integración de TST-045 de 31b-2 ven un 3 con el paquete íntegro;
  - las dos implementaciones repiten las reglas de orden (unidades UTF-16 y el orden de los códigos), de lectura (hasta `bytes` + 1, o completo para los pasos 3 a 5, en el orden del punto 12) y del recorrido de las cadenas;
  - los pasos 3 a 5 leen completos el archivo de cada cadena, cada prueba y cada anclaje: un paquete con una cadena de más de 256 MiB da `TooLarge`;
  - un ZIP no se lee igual en todas partes, así que las dos implementaciones mantienen su propio lector con las reglas del punto 14 (31b-1). Un ZIP que otra herramienta abre puede no ser un paquete para `jornada-verify`, por ejemplo uno cifrado o con bzip2.

## Estado

Propuesto, 2026-12-12 (BLK-F1-031 parte 31a-1; los pasos 3 a 5, `anchorStart` y los campos de una ruptura de cadena, parte 31a-2; la memoria acotada del punto 12 y la regla de `chainBreak` del punto 2, revisión de 31a-2; la lectura del ZIP y de la carpeta del punto 14 y la falla después de la ventana del punto 12, parte 31b-1; una tubería en los puntos 10 y 14, y los paquetes dorados y las pruebas de integración del punto 13, parte 31b-2; las `PREGUNTA ABIERTA` 31 y 32 sobre las referencias de `datos/` que leerá el paso 6, y los casos de Python y de TST-041 del punto 13 por la revisión de #362, parte 31c-1). Lo decide el dueño (`PREGUNTA ABIERTA` en el PR y en la nota del bloque).

## Trazabilidad

BLK-F1-031; RF-AUT-003, RF-AUT-004; SEC-009; TST-041, TST-045; 05 §5.7; 04 REP-028; D61; ADR-IMP-009 (`jornada-anchor/v1` y su cadena), ADR-IMP-010 (`jornada-manifest/v1`, `jornada-proof/v1` y sus revisiones entre archivos), ADR-IMP-011 (`jornada-signature/v1` y el orden de sus rupturas).
