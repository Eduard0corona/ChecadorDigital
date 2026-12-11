# BLK-F1-030 — Paquete probatorio para la autoridad

> **Estado (11-dic-2026):** plan; 30a-1 (§1) en su PR.
>
> **Qué es:** el ZIP de 05 §5.7 y 04 REP-028 que un perito verifica sin acceso a nuestra base: los archivos de la plantilla, la cadena canónica de cada trabajador, los anclajes diarios y las pruebas de inclusión, la plantilla usada y un manifiesto firmado con una llave de Key Vault (RF-AUT-002, RF-AUT-003, SEC-054, NRM-012, NRM-057). Depende de BLK-F1-029 (el motor de exportación y sus CSV) y de BLK-F1-015 (los anclajes y las pruebas), los dos en `main`.
>
> **Por qué ahora:** la resolución del dueño del 10 de diciembre de 2026 (§8, D61, propuesta en [#333](https://github.com/Eduard0corona/ChecadorDigital/pull/333)) pone el paquete probatorio después del anclaje. Como en BLK-F1-015, D61 solo adelanta el orden: el bloque ya está en el plan (10 BLK-F1-030) y en la especificación vigente (05 §5.7, 04 REP-028, 07 API-Exports e API-Integrity).
>
> **Bloque de CODEOWNERS.** Las especificaciones nuevas `jornada-manifest/v1` y `jornada-proof/v1` se congelan con la primera exportación en producción, como `jornada-anchor/v1`: después, un cambio incompatible exige `v:2`, vectores nuevos y un ADR.
>
> El bloque se entrega en partes, cada una en su PR:
>
> 1. **30a-1** (§1): las especificaciones `jornada-manifest/v1` (el manifiesto) y `jornada-proof/v1` (la prueba de inclusión de un día) en `Jornada.Verifier`, con sus vectores dorados, el verificador Python de referencia y [ADR-IMP-010](../adr/ADR-IMP-010-forma-del-paquete-probatorio.md) (propuesto).
> 2. **30a-2**: la firma `manifest.jws` (JWS ES256 con la carga separada, RFC 7515 apéndice F) y el JWKS: verificación en C# y en Python (P-256 con la biblioteca estándar), con vectores.
> 3. **30b**: la firma con Key Vault (`export-signing-v{n}`, firma remota sin exportar la llave), un firmante local para `Development` y las pruebas, `GET /.well-known/jwks.json` anónimo en `Jornada.Api` (el gateway ya manda `verify.` a la Api) y la llave en Bicep.
> 4. **30c**: el contrato de evidencia de Integrity: los segmentos de la cadena de un trabajador por días UTC hasta el corte, la prueba de cada día y los documentos `anchor.json` leídos de WORM. La arista Reporting → Integrity deja de ser transversal (05 §3.4, el `SUPUESTO` de `ContractWhitelist`).
> 5. **30d**: el ZIP en el job de la cola `exports`: `datos/` con los archivos de la plantilla, `ledger/`, `anclajes/`, `pruebas/`, `plantilla/`, `LEEME.txt`, `manifest.json` y `manifest.jws`; un solo `rep.ExportFile` (el ZIP), y `ManifestSha256`, `ManifestKid` y `VerificationCode` en `rep.ExportJob`. Reproducible con el mismo corte (TST-080, parte) y RF-AUT-003 CA1/CA2 en C#.
> 6. **30e**: `datos/correcciones.csv` con sus secciones, entre ellas las no aceptadas (RN-164, TST-026 en su parte de exportación), desde un contrato nuevo de TimeTracking.
> 7. **30f**: `datos/convenios.csv` (RN-168, TST-040 en su parte de exportación). Su fuente está por decidir (ver `SUPUESTO` abajo).
> 8. **30g**: cierre: registros de los gates (RF-AUT-003, SEC-054), trazabilidad y lo que queda en espera.
>
> **En espera, fuera de este plan:**
>
> - `reporte.pdf`, `integridad.pdf` y `convenios/{id}-v{n}.pdf`: esperan la revisión G2b de la licencia de QuestPDF (29h; resolución §9.1).
> - `datos/resumenes.csv`: espera el resumen semanal (BLK-F1-028). `datos/ausencias.csv` e `incidencias.csv`: esperan su fuente (Fase 2).
> - `zipPassword` (el cifrado opcional de SEC-054): `System.IO.Compression` no cifra; necesita una biblioteca con revisión de licencia. La API lo sigue admitiendo e ignorando (29e-1).
> - La retención por litigio en el manifiesto (D28): llega con el *legal hold* (BLK-F1-033).
> - `plat.PublicVerificationRecord`, `/verify` y la CLI: BLK-F1-031.
>
> **Decisiones tomadas con `SUPUESTO:` que se llevan como `PREGUNTA ABIERTA` en los PR de sus partes:**
>
> - **Qué parte de la cadena va en el paquete.** Solo los días UTC del periodo (con un día de margen a cada lado por la zona de referencia) y los días de las entradas que referencian las filas del paquete fuera de ese rango (una corrección aceptada después del periodo, la aceptación del convenio), hasta el corte. La cadena completa desde la génesis entregaría a la autoridad marcajes de otros periodos (PRV-035). Cada tramo empieza en el primer `seq` de un día y se une con la prueba del día anterior con entradas: la hoja de esa prueba es la entrada previa del tramo (o la génesis si el tramo empieza en `seq` 1). Los anclajes van completos y contiguos del primer al último día del paquete (solo hashes), para que la cadena de anclajes se verifique en todo el rango.
> - **Rutas.** Las de 04 REP-028, que amplía 05 §5.7: los archivos de la plantilla van en `datos/` (`datos/jornadas.csv`, no `jornadas.csv`).
> - **`correcciones.csv` y `convenios.csv` son archivos del paquete, no conjuntos de la plantilla.** Son evidencia con columnas fijas (04 REP-028), como `ledger/`; la plantilla (RF-AUT-006) da el formato de los datos que pide la autoridad.
> - **Fuente de `convenios.csv`.** 05 §3.4 solo deja a Reporting la parte `Retention` de `Compliance.Contracts`. Hay dos caminos: leer las aceptaciones de la cadena del trabajador (Integrity ya es transversal para Reporting y la aceptación tiene su entrada) o proponer en un PR de documentación que Reporting consuma las consultas del convenio. Se decide en 30f.
> - **Código de verificación.** 12 caracteres de Crockford base32 al azar en grupos de 4 (`V7Q2-K9M4-XP3D`, 07), no derivados del contenido: es la llave de búsqueda de `/verify` (BLK-F1-031), y el manifiesto lo declara junto con el folio.

## 1. Las especificaciones `jornada-proof/v1` y `jornada-manifest/v1` (parte 30a-1)

Las dos viven en `Jornada.Verifier`, la biblioteca que también usará la CLI de BLK-F1-031, y siguen las reglas de `jornada-anchor/v1`: los documentos son sus bytes canónicos (JCS, 05 §5.3), sin espacios ni salto de línea final; ids UUID en minúsculas; hashes en 64 dígitos hex en minúsculas; días `yyyy-MM-dd`; instantes RFC 3339 en UTC con milisegundos; el lector es estricto (exactamente sus claves) y una prueba o un manifiesto mal formado da un veredicto, nunca una excepción, al verificar.

### `jornada-proof/v1`: `pruebas/{fecha}/{employeeId}.json`

`{"v":1,"tenant","date","employer","leaf":{"employee","entryHash","seq"},"leafIndex","leafCount","auditPath":[…],"employerIndex","tenantLeafCount","tenantPath":[…],"anchorSha256"}`. Es la prueba de 15f-2 (`GET /integrity/proofs`) sin las raíces: las raíces se leen del `anchor.json` del día, que va en el paquete, y así una prueba no puede declarar una raíz distinta de la anclada. `leaf` es la hoja de `jornada-anchor/v1` (la última entrada del trabajador en ese día UTC, bajo esa razón social).

`ProofV1.Verify(proof, anchorBytes)` revisa, en este orden, y da la primera ruptura:

1. `anchorBytes` son un documento canónico de `jornada-anchor/v1` y su SHA-256 es `anchorSha256`;
2. el tenant y el día del documento son los de la prueba;
3. el elemento `employerIndex` del documento es la razón social de la prueba, con `leafCount` hojas, y `tenantLeafCount` es el número de razones sociales más uno (la cabeza de bitácora);
4. `MerkleTree.VerifyInclusion` de la hoja con `auditPath` da la raíz de esa razón social;
5. `MerkleTree.VerifyInclusion` del elemento con `tenantPath` da el `tenantRoot` del documento.

### Cadena de un trabajador: `ledger/{employeeId}.jsonl`

Los bytes canónicos de cada entrada de `jornada-ledger/v1`, uno por línea terminada en `\n`, en orden de `seq`. No lleva `prevHash` ni `entryHash`: se recalculan. Puede tener tramos (ver el `SUPUESTO` del plan): el manifiesto los declara.

### `jornada-manifest/v1`: `manifest.json`

`{"v":1,"kind":"AuthorityExport","folio","verificationCode","tenant","employer":{"id","legalName","rfc","registrations":[…]},"scope":{"from","to","workSites":[…],"employees":[…]|null},"reason":{"code","reference"},"sensitive":{"coordinates","selfies"},"template":{"code","version","path"},"ruleSetVersions":[…],"generatedAt","generatedBy","generator","cutoff":{"basis":"ChainHeadSeq","takenAt","chains":[{"employee","seq","entryHash"}]},"ledger":[{"employee","segments":[{"fromSeq","toSeq","baseDate"}]}],"anchors":{"from","to"}|null,"files":[{"path","sha256","bytes","rows"}]}`.

- `folio` es el `exportId`; `verificationCode` tiene la forma `^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){2}$` (Crockford base32).
- `generatedBy` es el id del usuario que la pidió; `generator`, la versión del sistema, con la forma del `generator` de `anchor.json`.
- Las listas van ordenadas y sin repetir: `registrations` y `ruleSetVersions` por texto ordinal, `workSites`, `employees`, `chains` y `ledger` por id (`AnchorV1.CompareIds`), `segments` por `fromSeq` sin traslaparse, `files` por `path` ordinal y sin dos rutas iguales sin distinguir mayúsculas (ver abajo).
- Un tramo cubre días UTC completos de la cadena: `baseDate` es el día anterior con entradas del trabajador, cuya prueba va en el paquete y cuya hoja es la entrada `fromSeq − 1`; es `null` solo si `fromSeq` es 1 (la génesis). Ningún `toSeq` pasa del `seq` del corte del trabajador.
- `anchors` es el rango contiguo de días con `anclajes/{fecha}.json` en el paquete, o `null` si ningún día está anclado todavía.
- `files` lista cada archivo del ZIP salvo `manifest.json` y `manifest.jws`: ruta relativa (`^[A-Za-z0-9][A-Za-z0-9._-]*(/[A-Za-z0-9][A-Za-z0-9._-]*)*$`, hasta 200 caracteres), SHA-256, tamaño en bytes y filas (`rows`: las filas de datos de un CSV, las líneas de un JSONL, `null` en los demás). `template.path` sigue la misma regla de ruta.
- Las rutas admiten mayúsculas ASCII porque el nombre normativo de las notas para el lector es `LEEME.txt` (05 §5.7, 04 REP-028). Para que un sistema de archivos que no distingue mayúsculas nunca vea dos rutas del manifiesto como un solo archivo, con el plegado ASCII (solo `A`–`Z` a `a`–`z`, sin reglas de cultura): ninguna ruta de `files` es `manifest.json` ni `manifest.jws` en ninguna combinación de mayúsculas (`Malformed`), y no hay dos rutas iguales sin distinguir mayúsculas, como `LEEME.txt` y `leeme.txt` (`NotSorted`, como cualquier repetido). El orden sigue siendo ordinal.

`ManifestV1.VerifyFiles(manifest, packagePaths, open)` compara cada archivo del paquete con el manifiesto y da el primer archivo que falta, sobra o no coincide en tamaño o en SHA-256 (RF-AUT-003 CA1: el veredicto nombra el archivo). Compara las rutas exactas: `Manifest.json`, o `leeme.txt` junto a la `LEEME.txt` listada, sobran. La firma (`manifest.jws`) es de 30a-2, y el recálculo de las cadenas, las pruebas y los anclajes de todo el paquete, de la CLI (BLK-F1-031), con estas piezas.
