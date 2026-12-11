# ADR-IMP-010 · El paquete probatorio se describe con `jornada-manifest/v1` y prueba cada día con `jornada-proof/v1`

## Contexto

- 05 §5.7 y 04 REP-028 fijan el paquete para la autoridad:
  - es un ZIP con los archivos de la plantilla, la cadena canónica de cada trabajador, los anclajes diarios, las pruebas de inclusión, la plantilla usada, un `LEEME.txt`, `manifest.json` y su firma `manifest.jws`;
  - un perito lo verifica sin acceso a nuestra base, con `jornada-verify` (BLK-F1-031) o con su propia implementación;
  - el veredicto nombra el archivo alterado (RF-AUT-003 CA1, TST-045: "se modifica un byte de `marcajes.csv`").
- 07 API-Exports da el folio (`exportId`), el código de verificación (`V7Q2-K9M4-XP3D`), el corte (`{"basis":"ChainHeadSeq","takenAt"}`) y la petición (`employerId`, `workSiteIds`, `employeeIds`, periodo, plantilla, motivo y referencia, datos sensibles). 07 API-Integrity da la prueba de un día (`GET /integrity/proofs`), con las raíces.
- `jornada-ledger/v1`, `jornada-audit/v1` y `jornada-anchor/v1` ya están en `Jornada.Verifier`, con vectores dorados y el verificador Python de referencia (ADR-IMP-003, ADR-IMP-009).
- Lo que el paquete normativo **no** fija, y un verificador independiente necesita para dar el mismo veredicto:
  - la forma del manifiesto: sus claves, sus listas y su orden, y cómo se declara qué parte de la cadena va en el paquete;
  - la forma de la prueba de un día dentro del paquete, y cómo se liga con el `anchor.json` de ese día;
  - las rutas de los archivos y la forma de `ledger/{employeeId}.jsonl`;
  - qué hace el verificador con un archivo que falta, sobra, está dos veces o no coincide, y en qué orden los revisa;
  - los límites de cada valor: largos, rangos y formas.
- La nota del bloque ([BLK-F1-030](../development/blk-f1-030-paquete-probatorio.md), §1) fija la forma. Sus `SUPUESTO` sobre los tramos de la cadena, las rutas `datos/` y el código de verificación afectan al formato y se recogen aquí.
- AI-01 §1.3: ante una regla que falta, la opción conservadora, con `SUPUESTO:` y `PREGUNTA ABIERTA`.

## Decisión

1. **Dos especificaciones hermanas en `Jornada.Verifier`, con las reglas de `jornada-anchor/v1`.**
   - Las piezas:
     - `ProofV1`: la prueba de un día;
     - `ManifestV1` y sus registros: el manifiesto;
     - `PackageV1`: las rutas y el archivo `ledger/{employeeId}.jsonl`.
   - Las reglas comunes:
     - los documentos son sus bytes canónicos (JCS), sin salto de línea final;
     - ids UUID en minúsculas, hashes en 64 dígitos hex en minúsculas;
     - días `yyyy-MM-dd`, instantes RFC 3339 en UTC con milisegundos;
     - el lector es estricto: exactamente sus claves;
     - al verificar, una prueba o un manifiesto mal formado da un veredicto, nunca una excepción.
   - Las usarán el *job* de exportación (30d) y la CLI (BLK-F1-031).
2. **La prueba de un día (`pruebas/{fecha}/{employeeId}.json`) no lleva raíces.**
   - Su forma: `{"v":1,"tenant","date","employer","leaf":{"employee","entryHash","seq"},"leafIndex","leafCount","auditPath","employerIndex","tenantLeafCount","tenantPath","anchorSha256"}`.
   - Las raíces se leen del `anchor.json` del día, que va en el paquete, así que una prueba no puede declarar una raíz distinta de la anclada.
   - `anchorSha256` liga la prueba a ese documento exacto.
   - `ProofV1.Verify` revisa en este orden y da la primera ruptura:
     1. los bytes de la prueba son canónicos y son una prueba v1 (`NotCanonical`, `MalformedProof`);
     2. el SHA-256 del anclaje es `anchorSha256` (`AnchorSha256Mismatch`);
     3. el anclaje es canónico y es un documento v1 (`AnchorNotCanonical`, `MalformedAnchor`);
     4. el tenant y el día coinciden (`WrongTenant`, `WrongDate`);
     5. el elemento `employerIndex` es la razón social de la prueba (`WrongEmployer`), con `leafCount` hojas (`LeafCountMismatch`);
     6. `tenantLeafCount` es el número de razones sociales más uno, la cabeza de la bitácora (`TenantLeafCountMismatch`);
     7. la hoja sube con `auditPath` a la raíz de su razón social (`LeafPathMismatch`);
     8. el elemento sube con `tenantPath` a `tenantRoot` (`TenantPathMismatch`).
   - **`SUPUESTO:`** el SHA-256 se compara antes de leer el anclaje: un verificador al que le dan otro `anchor.json` lo dice antes de juzgar ese documento. `tenantRoot` no se recalcula aquí; eso lo hace la cadena de anclajes (`AnchorVerifier`).
   - Los índices van de 0 y los tamaños de 1, hasta 2³¹−1, como `leafCount` en `jornada-anchor/v1`.
3. **Una prueba por día y trabajador.** **`SUPUESTO:`** si el trabajador tiene hojas bajo dos razones sociales el mismo día, la prueba del paquete es la de la hoja con el `seq` mayor: la última entrada del día.
   - Es la que une un tramo con el anterior (punto 5).
   - Por el encadenamiento, prueba también las entradas anteriores.
   - Lo confirma 30c, que arma la evidencia.
4. **`ledger/{employeeId}.jsonl`:** los bytes canónicos de cada entrada de `jornada-ledger/v1`, en orden de `seq`, cada uno terminado en `\n`.
   - No lleva `prevHash` ni `entryHash`: se recalculan desde la génesis o desde la hoja de la prueba del tramo.
   - El lector estricto rechaza:
     - una línea vacía;
     - la falta del `\n` final;
     - `\r\n`;
     - un BOM;
     - una línea que no es su forma canónica.
   - Que cada línea sea una entrada válida lo revisa la cadena, no el archivo.
5. **El manifiesto declara la parte de la cadena que va en el paquete** (el `SUPUESTO` de la nota del bloque: solo los días del periodo y los que referencian sus filas, por PRV-035).
   - `ledger[]`: `{employee, segments[{fromSeq, toSeq, baseDate}]}`.
   - Un tramo cubre días UTC completos.
   - `baseDate` es el día anterior con entradas del trabajador: su prueba va en el paquete y su hoja es la entrada `fromSeq − 1`.
   - `baseDate` es `null` solo si `fromSeq` es 1 (la génesis).
   - `cutoff.chains[]` da `{employee, seq, entryHash}` de cada cadena al corte (`basis` siempre `ChainHeadSeq`).
   - `seq` 0 es un trabajador del alcance sin entradas al corte.
   - Ningún `toSeq` pasa del `seq` de su corte, y cada cadena de `ledger` tiene su corte.
6. **Forma y límites de cada valor del manifiesto.** Los largos se cuentan en unidades UTF-16, como `nvarchar` de SQL Server y `string.Length`: un emoji cuenta 2. Un sustituto (*surrogate*) suelto no es texto.

   | Valor | Forma |
   |---|---|
   | `verificationCode` | `^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){2}$` (Crockford base32) |
   | `employer.legalName` | 1 a 254 unidades UTF-16 (06 nvc(254)) |
   | `employer.rfc` | `^[A-ZÑ&]{3,4}[0-9]{6}[A-Z0-9]{3}$` (06 `CK_Employer_Rfc`) |
   | `employer.registrations[]` | `^[A-Z0-9][0-9]{10}$` (`CK_EmployerRegistration_Number` del módulo Organization); vacía si no hay |
   | `scope.workSites[]` | ids; vacía es toda la razón social (como `workSiteIds` de la petición) |
   | `scope.employees` | `null` (todos los del alcance) o al menos un id. Una lista vacía es `Malformed`: el *job* escribe `null` cuando la petición no elige trabajadores |
   | `reason.code` | `^[A-Za-z]{1,32}$` (06 vc(32): `Inspection`, `Lawsuit`, …) |
   | `reason.reference` | 1 a 500 unidades UTF-16 (ver el `SUPUESTO` abajo) |
   | `sensitive` | `{"coordinates","selfies"}`, booleanos |
   | `template` | `code` `^[A-Za-z0-9][A-Za-z0-9-]{0,63}$` (el catálogo de 29a), `version` de 1 a 2³¹−1, `path` una ruta del paquete |
   | `ruleSetVersions[]` | ASCII imprimible sin espacios, 1 a 32 caracteres (06 vc(32)) |
   | `generatedAt`, `cutoff.takenAt` | instantes RFC 3339 en UTC con milisegundos |
   | `generatedBy` | id del usuario que pidió la exportación |
   | `generator` | la forma del `generator` de `anchor.json`: ASCII imprimible sin espacios, 1 a 48 caracteres |
   | `anchors` | `{"from","to"}`, el rango contiguo de `anclajes/{fecha}.json`, o `null` si ningún día está anclado todavía |
   | `files[]` | `{"path","sha256","bytes","rows"}`. `rows` son las filas de datos de un `.csv` o las líneas de un `.jsonl`, y `null` en los demás |
   | enteros | `seq`, `fromSeq`, `toSeq`, `bytes`, `rows` hasta 2⁵³−1, como todo entero canónico |

   - **`SUPUESTO:`** `reference` admite hasta 500 unidades UTF-16 aunque la columna y la petición admiten 120 (`MaxReferenceLength`). El formato queda más ancho que el producto, así que ampliar la columna no exige `v:2`. Hoy el *job* nunca escribe más de 120.
7. **Las listas van ordenadas y sin repetir.**
   - `registrations`, `ruleSetVersions` y `files` (por `path`): orden ordinal de unidades UTF-16. Sus valores son ASCII, así que coincide con el orden de bytes.
   - `workSites`, `employees`, `chains` y `ledger`: por id, con el texto en minúsculas (`AnchorV1.CompareIds`, como en ADR-IMP-009).
   - `segments`: por `fromSeq`, y cada tramo empieza después de que termina el anterior.
8. **El lector da el veredicto por fases.** Una implementación que recorre el documento en otro orden da la misma categoría.
   - `NotCanonical`: los bytes no son su forma canónica.
   - `Malformed`: algún valor fuera de su forma.
   - `NotSorted`: alguna lista fuera de orden o con repetidos.
   - `Inconsistent`: valores que no concuerdan entre sí:
     - `from` después de `to`, en `scope` o en `anchors`;
     - una cadena de `ledger` sin su corte;
     - un tramo que termina antes de empezar, o que pasa del corte;
     - `baseDate` presente en un tramo desde la génesis, o ausente en otro tramo;
     - `rows` presente en un archivo que no es `.csv` ni `.jsonl`, o ausente en uno que lo es.

   El escritor (`Canonicalize`) rechaza lo mismo, con `ArgumentException`.
9. **Rutas.** Una ruta del paquete cumple `^[A-Za-z0-9][A-Za-z0-9._-]*(/[A-Za-z0-9][A-Za-z0-9._-]*)*$` y tiene hasta 200 caracteres.
   - Admite mayúsculas ASCII porque el nombre normativo de las notas para el lector es `LEEME.txt` (05 §5.7, 04 REP-028, 10 BLK-F1-030).
   - Un sistema de archivos que no distingue mayúsculas (Windows, macOS) nunca debe ver dos rutas del manifiesto como un solo archivo. Por eso, con el plegado ASCII (solo `A`–`Z` a `a`–`z`, sin reglas de cultura; `PackageV1.FoldCase`):
     - ninguna ruta de `files` es `manifest.json` ni `manifest.jws` en ninguna combinación de mayúsculas (`MANIFEST.json`, `Manifest.JWS`): `Malformed`;
     - no hay dos rutas de `files` iguales sin distinguir mayúsculas (`LEEME.txt` y `leeme.txt`, `Datos/` y `datos/`): `NotSorted`, como cualquier repetido. El orden sigue siendo ordinal: `LEEME.txt` va antes de toda ruta en minúsculas.
   - `template.path` sigue la misma regla.
   - Sin `..`, sin ruta absoluta, sin `\`, sin segmentos vacíos y sin letras fuera de ASCII.
   - Las rutas:
     - `LEEME.txt`, las notas para el lector;
     - `datos/` para los archivos de la plantilla (el `SUPUESTO` de la nota del bloque: las rutas de 04 REP-028, que amplía 05 §5.7);
     - `ledger/{employeeId}.jsonl`;
     - `pruebas/{fecha}/{employeeId}.json`;
     - `anclajes/{fecha}.json`;
     - `plantilla/…`.
   - `manifest.json` y `manifest.jws` no se listan.
10. **`ManifestV1.VerifyFiles`** recorre en orden ordinal de unidades UTF-16 la unión de las rutas del manifiesto y las del paquete. Da la primera ruta y cuántos archivos coincidieron antes:
    - `MissingFile`: listada y ausente;
    - `ExtraFile`: presente y no listada, o presente dos veces;
    - `SizeMismatch`: otro tamaño;
    - `Sha256Mismatch`: otro SHA-256.

    Más reglas:
    - `manifest.json` y `manifest.jws` no se comparan, pero dos veces sobran, como cualquier ruta: un ZIP con dos entradas del mismo nombre podría mostrar una al perito y otra al verificador.
    - Las rutas se comparan exactas, sin plegar mayúsculas: en el paquete, `Manifest.json`, o `leeme.txt` junto a la `LEEME.txt` listada, sobran (`ExtraFile`).
    - Cada archivo se lee completo con SHA-256 incremental.
    - Una entrada de directorio del ZIP no es archivo: quien lista las rutas la omite.
    - Las revisiones entre archivos son de la CLI (BLK-F1-031), con estas piezas:
      - que `template.path` esté en `files`;
      - que cada cadena de `ledger` tenga su archivo;
      - que cada `baseDate` tenga su prueba;
      - que cada día de `anchors` tenga su anclaje;
      - que las filas coincidan;
      - que la cadena recalculada llegue al corte.
11. **El código de verificación** (el `SUPUESTO` de la nota del bloque) es de 12 caracteres de Crockford base32 al azar, en tres grupos de 4. No se deriva del contenido:
    - es la llave de búsqueda de `/verify` (BLK-F1-031);
    - va dentro del manifiesto que firmaría, y derivarlo de él sería circular.

    El manifiesto lo declara junto con el folio.
12. **Las mismas pruebas que las otras especificaciones (TST-044; TST-045 en su parte de formato).**
    - Vectores dorados en `tests/Jornada.Verifier.Tests/vectors/package-v1/`, generados por `PackageVectors.cs`. La prueba exige que los archivos sean exactamente lo que genera; se regeneran con `JORNADA_WRITE_VECTORS=1`.
      - `proof.json`: las 8 pruebas de los anclajes de `anchor-v1` y 87 casos con su primera ruptura, entre ellos los de dos fallas, que fijan el orden.
      - `manifest.json`: 5 manifiestos válidos (completo, mínimo, en sus límites, orden ordinal, trabajadores elegidos), todos con `LEEME.txt`, y 138 casos con su fase, entre ellos `MANIFEST.json` y `Manifest.JWS` listados y rutas que solo difieren en mayúsculas.
      - `files.json`: un paquete de 10 archivos, con `LEEME.txt`, y 25 alteraciones, entre ellas un byte de `datos/marcajes.csv`, un archivo que falta, uno que sobra, otro tamaño, duplicados, `Manifest.json`, `leeme.txt` junto a `LEEME.txt` y una ruta fuera del paquete. También 11 archivos `ledger/*.jsonl`.
    - El verificador Python de referencia los recalcula en CI sin compartir código con C#:
      - cada prueba desde las hojas;
      - cada veredicto;
      - la cadena del paquete hasta su corte.

## `PREGUNTA ABIERTA`

- Los `SUPUESTO` de los puntos 2, 3 y 6 los decide el dueño. Si elige otra lectura antes de la primera exportación en producción, se cambia sin migrar nada. Después, sería `v:2`.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| La prueba con sus raíces, como `GET /integrity/proofs` | La raíz ya está en el `anchor.json` del paquete. Una copia en la prueba podría diferir de la anclada, y el verificador tendría que decidir a cuál creerle |
| Ligar la prueba al anclaje solo por el día | Un `anchor.json` alterado del mismo día pasaría hasta la raíz. `anchorSha256` exige el documento exacto, y la cadena de anclajes lo ancla a su vez |
| La cadena completa desde la génesis | Entregaría a la autoridad marcajes de otros periodos (PRV-035). Los tramos con su prueba base dan la misma verificabilidad con solo lo necesario |
| Archivos de la plantilla en la raíz (`jornadas.csv`), como el ejemplo de 05 §5.7 | 04 REP-028 los pone en `datos/`, y así no chocan con `ledger/`, `pruebas/` ni con el manifiesto |
| Código de verificación derivado del SHA-256 del manifiesto | Sería circular (el código va en el manifiesto), y un código derivado revela algo del contenido. Al azar, solo sirve para buscar |
| Un error por campo, el primero que se encuentre | Dos verificadores que recorren en otro orden darían otro error. Las fases dan la misma categoría a cualquier implementación |
| Largos en puntos de código (el `len` de Python) | SQL Server (`nvarchar`) y .NET cuentan unidades UTF-16. Con puntos de código, un nombre con emoji cabría en el manifiesto y no en la columna |
| Ordenar las rutas del paquete por puntos de código | Difiere de UTF-16 arriba de U+FFFF. Las rutas válidas son ASCII, pero `VerifyFiles` también ordena las que sobran, que pueden ser cualquiera |
| Rutas solo en minúsculas, con `leeme.txt` | El nombre normativo es `LEEME.txt` (05 §5.7, 04 REP-028, 10 BLK-F1-030), y cambiarlo exigiría un PR de documentación. La regla de unicidad sin distinguir mayúsculas da la misma garantía: ningún sistema de archivos ve dos rutas del manifiesto como una |
| Mayúsculas sin regla de unicidad | Al extraer en un sistema que no distingue mayúsculas, `Datos/a.csv` y `datos/a.csv` serían un solo archivo y el perito vería otro contenido |
| Plegar con `ToLowerInvariant` o `casefold()` | Pliegan letras fuera de ASCII (el signo Kelvin es `k` para ellos), y otro lenguaje podría plegar distinto. El plegado solo de `A`–`Z` es el mismo en cualquier implementación |

## Consecuencias

- **Positivas:**
  - un perito verifica el paquete con dos implementaciones independientes (C# y Python, solo biblioteca estándar), archivo por archivo y día por día, sin consultar nuestra base;
  - el veredicto nombra el archivo alterado (RF-AUT-003 CA1);
  - la autoridad recibe solo la parte de la cadena del periodo, unida con pruebas a los anclajes WORM.
- **Negativas:**
  - son dos especificaciones más que mantener y congelar con la primera exportación en producción. Un cambio incompatible es `v:2`, con vectores nuevos y otro ADR;
  - las revisiones entre archivos quedan en la CLI (BLK-F1-031). Hasta entonces, las piezas se prueban por separado;
  - el vector del manifiesto es grande (cada caso lleva el manifiesto completo), a cambio de que el verificador Python no aplique parches: lee los bytes tal cual.

## Estado

Propuesto, 2026-12-11 (BLK-F1-030 parte 30a-1). Lo decide el dueño (`PREGUNTA ABIERTA` en el PR y en la nota del bloque).

## Trazabilidad

BLK-F1-030; RF-AUT-002, RF-AUT-003 (CA1), RF-AUT-006; SEC-054; NRM-012, NRM-057; PRV-035; TST-044, TST-045; 05 §5.3, §5.6, §5.7; 04 REP-028; 06 ENT-ExportJob, ENT-Employer, ENT-AuthorityExportTemplate, `CK_Employer_Rfc`; 07 API-Exports, API-Integrity; D61; ADR-IMP-002 (la librería compartida), ADR-IMP-009 (`jornada-anchor/v1`, cuyos documentos y hojas usa la prueba).
