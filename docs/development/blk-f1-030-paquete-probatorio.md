# BLK-F1-030 — Paquete probatorio para la autoridad

> **Estado (14-dic-2026):** 30a-1 (§1, [#351](https://github.com/Eduard0corona/ChecadorDigital/pull/351)), 30a-2 (§2, [#352](https://github.com/Eduard0corona/ChecadorDigital/pull/352)), 30b (§3, [#353](https://github.com/Eduard0corona/ChecadorDigital/pull/353)), 30c (§4, [#354](https://github.com/Eduard0corona/ChecadorDigital/pull/354)), 30d-1 (§5, [#355](https://github.com/Eduard0corona/ChecadorDigital/pull/355)), 30d-2 (§6, [#356](https://github.com/Eduard0corona/ChecadorDigital/pull/356)), 30e (§7, [#357](https://github.com/Eduard0corona/ChecadorDigital/pull/357)), los MINOR de la revisión de #357 (§8, [#359](https://github.com/Eduard0corona/ChecadorDigital/pull/359)) y 30f (§9, [#435](https://github.com/Eduard0corona/ChecadorDigital/pull/435)) fusionadas; la corrección de la revisión de #435 (30f-2, §9) en su PR.
>
> **Qué es:** el ZIP de 05 §5.7 y 04 REP-028 que un perito verifica sin acceso a nuestra base: los archivos de la plantilla, la cadena canónica de cada trabajador, los anclajes diarios y las pruebas de inclusión, la plantilla usada y un manifiesto firmado con una llave de Key Vault (RF-AUT-002, RF-AUT-003, SEC-054, NRM-012, NRM-057). Depende de BLK-F1-029 (el motor de exportación y sus CSV) y de BLK-F1-015 (los anclajes y las pruebas), los dos en `main`.
>
> **Por qué ahora:** la resolución del dueño del 10 de diciembre de 2026 (§8, D61, propuesta en [#333](https://github.com/Eduard0corona/ChecadorDigital/pull/333)) pone el paquete probatorio después del anclaje. Como en BLK-F1-015, D61 solo adelanta el orden: el bloque ya está en el plan (10 BLK-F1-030) y en la especificación vigente (05 §5.7, 04 REP-028, 07 API-Exports e API-Integrity).
>
> **Bloque de CODEOWNERS.** Las especificaciones nuevas `jornada-manifest/v1`, `jornada-proof/v1` y `jornada-signature/v1` se congelan con la primera exportación en producción, como `jornada-anchor/v1`: después, un cambio incompatible exige `v:2`, vectores nuevos y un ADR.
>
> El bloque se entrega en partes, cada una en su PR:
>
> 1. **30a-1** (§1): las especificaciones `jornada-manifest/v1` (el manifiesto) y `jornada-proof/v1` (la prueba de inclusión de un día) en `Jornada.Verifier`, con sus vectores dorados, el verificador Python de referencia y [ADR-IMP-010](../adr/ADR-IMP-010-forma-del-paquete-probatorio.md) (propuesto).
> 2. **30a-2** (§2): la especificación `jornada-signature/v1`: la firma `manifest.jws` (JWS ES256 con la carga separada, RFC 7515 apéndice F) y el JWKS, en `Jornada.Verifier` y en el verificador Python (P-256 con la biblioteca estándar), con sus vectores dorados y [ADR-IMP-011](../adr/ADR-IMP-011-firma-del-manifiesto.md) (propuesto).
> 3. **30b**: la firma con Key Vault (`export-signing-v{n}`, firma remota sin exportar la llave), un firmante local para `Development` y las pruebas, `GET /.well-known/jwks.json` anónimo en `Jornada.Api` (el gateway ya manda `verify.` a la Api) y la llave en Bicep.
> 4. **30c**: el contrato de evidencia de Integrity: los segmentos de la cadena de un trabajador por días UTC hasta el corte, la prueba de cada día y los documentos `anchor.json` leídos de WORM. La arista Reporting → Integrity deja de ser transversal (05 §3.4, el `SUPUESTO` de `ContractWhitelist`).
> 5. **30d**: el ZIP en el job de la cola `exports`: `datos/` con los archivos de la plantilla, `ledger/`, `anclajes/`, `pruebas/`, `plantilla/`, `LEEME.txt`, `manifest.json` y `manifest.jws`; un solo `rep.ExportFile` (el ZIP), y `ManifestSha256`, `ManifestKid` y `VerificationCode` en `rep.ExportJob`. Reproducible con el mismo corte (TST-080, parte) y RF-AUT-003 CA1/CA2 en C#.
> 6. **30e**: `datos/correcciones.csv` con sus secciones, entre ellas las no aceptadas (RN-164, TST-026 en su parte de exportación), desde un contrato nuevo de TimeTracking.
> 7. **30f** (§9): `datos/convenios.csv` (RN-168, TST-040 en su parte de exportación), desde las entradas `AgreementAccepted` de la cadena de cada trabajador, con un contrato nuevo de Integrity (`IAgreementEvidence`).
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
> - **Fuente de `convenios.csv`.** 05 §3.4 solo deja a Reporting la parte `Retention` de `Compliance.Contracts`. Hay dos caminos: leer las aceptaciones de la cadena del trabajador (la aceptación tiene su entrada; desde 30c, Reporting llega a Integrity solo por los puertos `Ledger` y `Evidence`, ver §4) o proponer en un PR de documentación que Reporting consuma las consultas del convenio. Se decide en 30f. **Decidido en 30f (§9):** la cadena del trabajador, con un contrato nuevo en el puerto `Evidence` (`IAgreementEvidence`); la cadena no da el número de la versión ni si después se publicó otra, que quedan como `PREGUNTA ABIERTA`.
> - **Código de verificación.** 12 caracteres de Crockford base32 al azar en grupos de 4 (`V7Q2-K9M4-XP3D`, 07), no derivados del contenido: es la llave de búsqueda de `/verify` (BLK-F1-031), y el manifiesto lo declara junto con el folio.

## 1. Las especificaciones `jornada-proof/v1` y `jornada-manifest/v1` (parte 30a-1)

Las dos viven en `Jornada.Verifier`, la biblioteca que también usará la CLI de BLK-F1-031, y siguen las reglas de `jornada-anchor/v1`: los documentos son sus bytes canónicos (JCS, 05 §5.3), sin espacios ni salto de línea final; ids UUID en minúsculas; hashes en 64 dígitos hex en minúsculas; días `yyyy-MM-dd`; instantes RFC 3339 en UTC con milisegundos; el lector es estricto (exactamente sus claves) y una prueba o un manifiesto mal formado da un veredicto, nunca una excepción, al verificar.

### `jornada-proof/v1`: `pruebas/{fecha}/{employeeId}.json`

`{"v":1,"tenant","date","employer","leaf":{"employee","entryHash","seq"},"leafIndex","leafCount","auditPath":[…],"employerIndex","tenantLeafCount","tenantPath":[…],"anchorSha256"}`. Es la prueba de 15f-2 (`GET /integrity/proofs`) sin las raíces: las raíces se leen del `anchor.json` del día, que va en el paquete, y así una prueba no puede declarar una raíz distinta de la anclada. `leaf` es la hoja de `jornada-anchor/v1` (la última entrada del trabajador en ese día UTC, bajo esa razón social).

`ProofV1.Verify` revisa, en este orden (el de ADR-IMP-010 §2), y da la primera ruptura:

1. los bytes de la prueba son canónicos (`NotCanonical`) y son una prueba v1 (`MalformedProof`); este paso es de la sobrecarga que recibe los bytes de la prueba;
2. el SHA-256 de `anchorBytes` es `anchorSha256` (`AnchorSha256Mismatch`);
3. el anclaje es canónico (`AnchorNotCanonical`) y es un documento de `jornada-anchor/v1` (`MalformedAnchor`);
4. el tenant y el día del documento son los de la prueba (`WrongTenant`, `WrongDate`);
5. el elemento `employerIndex` del documento es la razón social de la prueba (`WrongEmployer`), con `leafCount` hojas (`LeafCountMismatch`);
6. `tenantLeafCount` es el número de razones sociales más uno, la cabeza de la bitácora (`TenantLeafCountMismatch`);
7. `MerkleTree.VerifyInclusion` de la hoja con `auditPath` da la raíz de esa razón social (`LeafPathMismatch`);
8. `MerkleTree.VerifyInclusion` del elemento con `tenantPath` da el `tenantRoot` del documento (`TenantPathMismatch`).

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

`ManifestV1.VerifyFiles(manifest, packagePaths, open)` compara cada archivo del paquete con el manifiesto y da el primer archivo que falta, sobra o no coincide en tamaño o en SHA-256 (RF-AUT-003 CA1: el veredicto nombra el archivo). Compara las rutas exactas: `Manifest.json`, o `leeme.txt` junto a la `LEEME.txt` listada, sobran. La firma (`manifest.jws`) es de 30a-2 (§2), y el recálculo de las cadenas, las pruebas y los anclajes de todo el paquete, de la CLI (BLK-F1-031), con estas piezas.

## 2. La firma `manifest.jws` y el JWKS: `jornada-signature/v1` (parte 30a-2)

Vive en `Jornada.Verifier` con las otras especificaciones (`ManifestSignatureV1`, `JwksV1`, `JwkV1`) y la fija [ADR-IMP-011](../adr/ADR-IMP-011-firma-del-manifiesto.md) (propuesto). Usa `ECDsa` de .NET, sin paquetes nuevos, y revisa por su cuenta que cada llave sea un punto de P-256. Firmar con Key Vault, el firmante local y servir el JWKS son de 30b.

### `manifest.jws`

- Es un JWS en serialización compacta con la carga separada (RFC 7515 §7.1 y apéndice F): `BASE64URL(encabezado) ".." BASE64URL(firma)` en ASCII, sin salto de línea final. La carga son los bytes exactos de `manifest.json`, que ya va en el paquete.
- El encabezado protegido es la forma canónica (JCS) de exactamente `{"alg":"ES256","kid":"export-signing-v{n}"}`, así que sus bytes solo dependen del `kid`. Para `export-signing-v1` es `eyJhbGciOiJFUzI1NiIsImtpZCI6ImV4cG9ydC1zaWduaW5nLXYxIn0`.
- El `kid` es el nombre de la llave de 05 §5.7 con su versión, como `manifestKid` de 07 API-Exports: `^export-signing-v[1-9][0-9]{0,8}$`, la versión sin ceros a la izquierda.
- La llave nunca va en el token: `jwk`, `jku`, `x5u` y `x5c` son miembros fuera del perfil. Es la de ese `kid` en el JWKS publicado.
- La entrada de la firma es la de RFC 7515 §5.1: `ASCII(BASE64URL(encabezado) "." BASE64URL(manifest.json))`. Nunca es la carga sin codificar de RFC 7797 (sin `b64`). ES256 firma su SHA-256 (`SigningDigest`), que es lo que recibe la operación `sign` de Key Vault.
- La firma es ES256 (RFC 7518 §3.4): ECDSA sobre P-256 con SHA-256, como los 64 bytes `r ‖ s` (IEEE P1363) que devuelve Key Vault, con `r` y `s` en [1, n−1]. Verifican tanto una `s` alta como una baja: Key Vault no normaliza `s`.
- El base64url es estricto, para que cada firma tenga un solo archivo:
  - sin relleno `=`;
  - solo `A–Z a–z 0–9 - _`;
  - ningún segmento con una longitud de la forma 4k+1;
  - ceros en los bits que el último carácter lleva de más.

`ManifestSignatureV1.Verify(jws, manifest, jwks)` revisa, en este orden (el de ADR-IMP-011 §3), y da la primera ruptura:

1. los bytes son `BASE64URL(encabezado) ".." BASE64URL(firma)` en base64url estricto, con el segmento de en medio vacío (`MalformedJws`);
2. el encabezado es su propia forma canónica (`NotCanonicalHeader`);
3. el encabezado es exactamente `{"alg":"ES256","kid":"export-signing-v{n}"}` (`UnsupportedHeader`): otro `alg` (`none`, `HS256`…), otro miembro (`typ`, `crit`, `b64`, `jwk`…) o un `kid` fuera de su forma;
4. la firma tiene 64 bytes, con `r` y `s` en [1, n−1] (`MalformedSignature`); una firma en DER es más larga;
5. el JWKS tiene una entrada con ese `kid` (`UnknownKid`);
6. esa entrada es exactamente una llave del perfil (`MalformedKey`);
7. ECDSA verifica la firma sobre la entrada de la firma con esa llave (`BadSignature`).

Más reglas:

- `Verify` nunca lanza una excepción, sean cuales sean los bytes.
- El veredicto lleva el `kid` a partir del paso 4, cuando el encabezado ya es del perfil.
- `Parse` hace los pasos 1 a 4 y lanza `SignatureFormatException` con la ruptura. La sobrecarga de `Verify` que recibe un `ManifestSignatureV1` empieza en el paso 3: el `kid` y luego la firma.
- `Canonicalize` rechaza con `ArgumentException` un `kid` o una firma fuera de forma.
- La firma no juzga el manifiesto: cualquier carga es una carga, y `ManifestV1.Read` la lee aparte.

### El JWKS (`/.well-known/jwks.json`, 07)

- **El escritor** (`JwksV1.Create`, `Canonicalize`) da los bytes canónicos de `{"keys":[…]}`, con cada llave como `{"alg":"ES256","crv":"P-256","kid","kty":"EC","use":"sig","x","y"}` y las llaves ordenadas por `kid` en orden ordinal.
  - Rechaza con `ArgumentException` una llave fuera del perfil o dos con el mismo `kid`.
  - Toda llave que firmó un paquete sigue publicada.
- **El lector** (`JwksV1.Read`, que nunca lanza; `Parse`, que lanza `JwksFormatException`) es tolerante donde RFC 7517 lo pide: cualquier espacio y orden, miembros que no conoce, entradas de otro tipo. Es estricto donde un verificador necesita una sola respuesta. Da el primer error, en este orden:
  1. los bytes son JSON bajo las restricciones de la forma canónica (05 §5.3), con cualquier espacio y orden (`InvalidJson`). Esas restricciones son: UTF-8 sin BOM, sin miembros repetidos, sin fracciones, enteros hasta ±(2⁵³−1), nombres ASCII y hasta 64 niveles;
  2. son un objeto cuyo `keys` es un arreglo de objetos (`Malformed`). Los demás miembros del conjunto se ignoran;
  3. no hay dos entradas con el mismo `kid` (texto ordinal, ya sin escapes), sean lo que sean (`DuplicateKid`).
- **Las entradas:**
  - una entrada sin `kid` de texto se ignora;
  - una entrada con `kid` se lista (`Kids`);
  - una entrada listada es llave (`Keys`) solo si es exactamente una llave del perfil:
    - el `kid` tiene la forma de arriba;
    - los miembros son `kty`, `crv`, `kid`, `x` e `y`, más `alg` y `use` si están, y ningún otro (`d`, `key_ops`, `x5c`…);
    - `kty` es `EC`, `crv` es `P-256`, `alg` es `ES256` y `use` es `sig`;
    - `x` e `y` son 32 bytes cada uno en base64url estricto, menores que p y un punto de la curva (con cofactor 1, ya en el grupo);
  - una entrada listada que no es llave solo importa cuando una firma nombra su `kid`: entonces es `MalformedKey`, nunca otra llave.

### Vectores y verificador de referencia

- Los vectores dorados están en `tests/Jornada.Verifier.Tests/vectors/signature-v1/`. Los genera `SignatureVectors.cs` y se regeneran con `JORNADA_WRITE_VECTORS=1`.
  - **`signature.json`:**
    - el JWKS publicado (`export-signing-v1` y `export-signing-v2`);
    - 8 manifiestos: los 5 válidos de `package-v1`, uno con un byte cambiado, uno con salto de línea final y uno vacío;
    - 110 casos con su ruptura y su `kid`, incluidos casos con dos fallas que fijan el orden:

      | Veredicto | Casos | Incluye |
      |---|---|---|
      | válido | 12 | rotación a v2, `s` alta y baja, JWKS con espacios u otro orden |
      | `MalformedJws` | 18 | |
      | `NotCanonicalHeader` | 8 | |
      | `UnsupportedHeader` | 26 | |
      | `MalformedSignature` | 12 | |
      | `UnknownKid` | 6 | |
      | `MalformedKey` | 14 | |
      | `BadSignature` | 14 | |
  - **`jwks.json`:** 68 conjuntos con su error, sus llaves y sus `kid`: 41 válidos, 12 `InvalidJson`, 10 `Malformed` y 5 `DuplicateKid`.
- **Las firmas de los vectores son deterministas (RFC 6979).**
  - El firmante solo vive en el proyecto de pruebas (`DeterministicEcdsa.cs`) y se prueba contra las respuestas de RFC 6979 A.2.5.
  - Las llaves de prueba se derivan de etiquetas (`jornada-test-export-signing-v1`…), y ningún escalar privado aparece en los vectores.
  - El generador comprueba cada veredicto con `ManifestSignatureV1.Verify`, y las firmas válidas también con `ECDsa` de la plataforma.
- **El verificador Python** (`jornada_ledger_ref.py`, solo biblioteca estándar):
  - implementa P-256 con aritmética entera: suma afín, multiplicación escalar y la verificación ECDSA de FIPS 186-4 §6.4.2;
  - antes de leer los vectores, se comprueba contra RFC 6979 A.2.5;
  - recalcula cada veredicto sin compartir código con C#.
- **Los vectores atrapan las revisiones que faltan.**
  - Una copia del verificador Python que no revisa que la llave esté en la curva falla 7 casos.
  - Una que no revisa el rango de `s` se cae con `s = n`. Si además reduce `s` módulo n, falla 4 casos.

### `SUPUESTO:` de esta parte

Cada uno lleva su `PREGUNTA ABIERTA` en el PR y en ADR-IMP-011.

- **Sin `typ`.** El encabezado solo lleva `alg` y `kid`. La separación de tipos viene de las llaves (RFC 8725 §3.12): la familia `export-signing` solo firma manifiestos, y otro documento firmado tendría su propia familia.
- **La carga va siempre separada.** Un segmento de en medio con contenido es `MalformedJws`.
- **Orden de los veredictos:** primero la forma del token, luego la llave y al final la criptografía. `MalformedSignature` va antes de `UnknownKid`, porque la forma de la firma se juzga sin el JWKS.
- **`s` alta se acepta.**
- **El JWKS es más estricto que RFC 7517 §4.5 con los `kid` repetidos.** Un `kid` repetido entre cualquier par de entradas invalida todo el conjunto, aunque las entradas sean de otro `kty`.
- **Una entrada que no es objeto invalida el conjunto** (`Malformed`).
- **Una llave con miembros de más deja de ser llave.** Por ejemplo, una llave privada publicada por error, con `d`, no se usa.
- **Toda llave que firmó sigue publicada.** La revocación de una llave comprometida queda fuera de `v1`.

## 3. La firma con Key Vault y `GET /.well-known/jwks.json` (parte 30b)

Los puertos viven en `Jornada.Infrastructure.Exports`, que ahora referencia `Jornada.Verifier` (la biblioteca solo depende de .NET y las reglas de arquitectura ya lo permiten). El Worker firma y la Api publica. El job de la cola `exports` los usa en 30d: un módulo que nombre `ManifestSignatureV1` o `JwksV1` necesitará su excepción en `ModuleLibraries`, como Integrity.

### Los puertos y la configuración

- **`IManifestSigner.SignAsync(manifest)`** da un `ManifestSignatureV1`: firma `SigningDigest(kid, manifest)` con la llave activa y, antes de devolverla, la verifica con `ManifestSignatureV1.Verify` y el JWKS que se publica. Si no verifica lanza `CryptographicException` con el `kid` y la ruptura, y no se escribe ningún `manifest.jws`.
- **`IManifestKeySet.GetAsync()`** da el `JwksV1` con todas las llaves publicadas.
- **La configuración** (`Exports:Signing`, `ValidateOnStart`):
  - `KeyVaultUri`: el Key Vault de las llaves, con la misma regla que `Encryption:KeyVaultUri` (https y solo la raíz);
  - `PublishedKeys`: los `kid` que se publican, cada uno de la forma de `jornada-signature/v1` y ninguno dos veces;
  - `ActiveKey`: el `kid` que firma, que debe estar en `PublishedKeys`. Un manifiesto nunca se firma con una llave que el JWKS no publica.
- **El registro.** `AddJornadaManifestKeys` (la Api, solo `IManifestKeySet`) y `AddJornadaManifestSigning` (el Worker, los dos puertos sobre la misma instancia).
- **La guardia es la de la KEK (ADR-004).** Con `KeyVaultUri`, las llaves son las de Key Vault con la identidad administrada de la app (`AZURE_CLIENT_ID`). Sin él, `Development` usa llaves locales y cualquier otro entorno no arranca.

### Key Vault (`KeyVaultManifestKeys`)

- **Una llave por `kid`, con su nombre:** `export-signing-v1`, EC P-256, solo `sign` y `verify`, no exportable. La crea Bicep.
- **La firma es remota.** `CryptographyClient.SignAsync(ES256, digest)` con el id versionado de la llave que se publicó; la parte privada nunca sale de Key Vault (08).
- **La parte pública** se lee con `KeyClient.GetKeyAsync` y se convierte en un `JwkV1`. Si una llave publicada está fuera de forma, falla la lectura de todas (`CryptographicException`) y no se publica ni se firma nada hasta corregirla:
  - una llave que no es EC P-256 (`EC` o `EC-HSM`), porque no firma ES256;
  - una llave exportable;
  - una llave con más de una versión: una versión nueva cambiaría la llave pública de un `kid` ya publicado y los paquetes que firmó dejarían de verificar.

  Una llave que no existe o que Key Vault no deja leer falla igual, con el error de Key Vault.
- **Caché de 5 minutos** (`CacheLifetime`, con `IClock`): el JWKS y el id versionado de la activa. Un solo lector a la vez; una avalancha de peticiones nunca llega a Key Vault.
- **Sin logs.** Las excepciones llevan el `kid` y la causa, nunca material de llaves ni firmas.

### Llaves locales (`LocalManifestKeys`)

- Una `ECDsa` P-256 en memoria por cada `kid` publicado, nueva en cada proceso. Lo que firma un proceso no verifica con las llaves de otro.
- Solo `Development` (y las pruebas que la construyen). Sin nombres configurados, firma y publica `export-signing-v1`.

### Rotación

1. Agregar `export-signing-v{n+1}` a `exportSigningKids` en `infra/main.bicep` y desplegar. Key Vault la crea y las dos apps la publican.
2. Esperar al menos 10 minutos: los 5 de la caché de la Api más los 5 de `max-age`. Así, quien lea el JWKS ya tiene la llave nueva cuando aparece el primer paquete firmado con ella.
3. Cambiar `exportSigningActiveKid` y desplegar. El Worker firma los paquetes nuevos con ella.
4. Nunca quitar de la lista ni borrar una llave que firmó, ni crearle una versión nueva desde el portal (la app la rechaza y deja de publicar el JWKS). Por eso la llave no tiene `rotationPolicy` y `infra/ps-rule.yaml` excluye `Azure.KeyVault.AutoRotationPolicy`.

Azure solo crea la primera versión de una llave: un despliegue posterior no la cambia. La infraestructura se despliega antes que la imagen de 30b, porque sin `Exports__Signing__KeyVaultUri` ni la Api ni el Worker arrancan.

### El endpoint (`JwksEndpoint`)

- `GET /.well-known/jwks.json` en `Jornada.Api`, fuera de `/api/v1` y anónimo (`AllowAnonymous`, sin permiso). No lee la sesión ni el tenant y no toca SQL.
- El cuerpo es `JwksV1.Canonicalize()` con `Content-Type: application/jwk-set+json` (RFC 7517 §8.5.1) y `Cache-Control: public, max-age=300`, sin `Set-Cookie`, y con los encabezados de seguridad de siempre.
- Una petición con cookies recibe `Cache-Control: no-store`. El endpoint corre después de la autenticación, como todos, y la sesión del BFF puede renovar su cookie en cualquier respuesta (expiración deslizante, tokens renovados). Una caché compartida nunca debe guardar esa respuesta. Un verificador no manda cookies.
- Otro método da 405.

### Infraestructura

- `infra/modules/keyvault.bicep` crea las llaves de `exportSigningKids` (EC, P-256, `sign` y `verify`, sin *release policy*, así que no son exportables).
- `infra/modules/appservice.bicep` da `Exports__Signing__KeyVaultUri`, `Exports__Signing__ActiveKey` y `Exports__Signing__PublishedKeys__{i}` a la Api (`publishesSigningKeys`) y al Worker (`signsManifests`). Identity no los recibe.
- **Roles: ninguno nuevo.** Las dos apps ya son *Key Vault Crypto User* del vault por las KEK. Ese rol cubre `keys/read` (la parte pública y la lista de versiones) y `keys/sign/action`, y no da `keys/create` ni `keys/delete`. La llave no es exportable para nadie.
  - El rol cubre todo el vault: la Api también podría firmar. No hay un rol más estrecho que le sirva, porque la Api necesita *Crypto User* para las KEK.

### Pruebas

- **`ManifestSigningTests`** (`Jornada.IntegrationTests`, 10 casos, Key Vault simulado en memoria):
  - la firma local verifica con el JWKS publicado;
  - rotación local y en Key Vault: lo firmado con la llave anterior sigue verificando;
  - Key Vault firma el *digest* con la versión que publica y se lee una vez por caché;
  - se rechaza una firma que no verifica: de otra llave, con un bit cambiado, en DER o vacía;
  - no se publica ni se usa una llave RSA, P-384, con dos versiones, exportable o inexistente;
  - la validación de la configuración, que detiene el host al arrancar;
  - la guardia fuera de `Development`.
- **`JwksEndpointTests`** (`Jornada.Api.Tests`, 15 casos):
  - 200 con el tipo, la caché y el cuerpo canónico, que verifica una firma de las llaves del host;
  - sin `Set-Cookie`, y sin sesión ni tenant;
  - `no-store` con cookies;
  - 405 para `POST`, `PUT`, `DELETE` y `PATCH`;
  - anónimo y fuera del documento OpenAPI;
  - en `Production`, las llaves de Key Vault, y la Api no arranca sin el vault o con un `ActiveKey` fuera de forma o sin publicar.
- **`HostsSmokeTests`:** el Worker registra `IManifestSigner`.

### `SUPUESTO:` de esta parte

Cada uno lleva su `PREGUNTA ABIERTA` en el PR.

- **Una llave de Key Vault por `kid`, con una sola versión.** El número de versión de `export-signing-v{n}` es el nuestro, no el de Key Vault, y rotar es crear un nombre nuevo. Responde por ahora a la pregunta 2 de ADR-IMP-011.
- **El Worker firma y la Api solo publica.** Las dos leen la misma configuración.
- **Caché de 5 minutos en la Api y `max-age=300`.** Una llave nueva tarda hasta 10 minutos en llegar a quien ya leyó el JWKS. Por eso la rotación publica antes de activar.
- **El JWKS responde en todos los hosts de la Api, no solo en `verify.`.** Las llaves son públicas, y un filtro por host dependería de los dominios de 05 A-01, que son marcadores.
- **Fuera del documento OpenAPI.** El documento describe `/api/v1`, el fragmento de 07 no lista esta ruta, y la forma de la respuesta la fijan RFC 7517 y `jornada-signature/v1`.
- **Sin política de *rate limit* propia.** 07 §1.7 no le asigna ninguna (`auth-sensitive` es de `/verify`). El WAF limita por IP (SEC-055) y la respuesta sale de la caché.
- **Sin CORS.** El verificador de BLK-F1-031 y la CLI no corren en el navegador de otro origen; si alguno lo hiciera, el JWKS necesitaría `Access-Control-Allow-Origin: *`.
- **`Exports:Signing:KeyVaultUri` es un valor aparte de `Encryption:KeyVaultUri`**, aunque en Azure apunten al mismo vault. Así las llaves de firma pueden mudarse sin tocar las KEK.
- **En `Development`, sin nombres configurados, se firma con `export-signing-v1` y llaves nuevas en cada arranque.**
- **La revocación sigue fuera** (pregunta 7 de ADR-IMP-011). Hoy, deshabilitar o borrar una llave en Key Vault hace fallar la lectura de todas: deja de publicarse el JWKS completo, no solo esa llave. Cómo se marca una llave comprometida se decide con BLK-F1-031.

## 4. El contrato de evidencia de Integrity (parte 30c)

Integrity es dueño de la cadena, de los anclajes y de las pruebas, así que da a Reporting todo lo que el paquete lleva de ellos con un contrato nuevo: `IIntegrityEvidence`, en `Jornada.Modules.Integrity.Contracts.Evidence`. Lo implementa `IntegrityEvidence` en el módulo, y `AddIntegrityModule` lo registra. Lee `anchor.json` de WORM con el `IAnchorBlobStore` del host (`Anchors:ContainerUri`). Nadie lo llama todavía: el ZIP, el manifiesto y la llamada desde Reporting son de 30d.

### Las cuatro llamadas

Una exportación las hace en este orden. Todas leen en el tenant del scope (RLS y filtros de EF), no bloquean nada y se suman a la lectura `SNAPSHOT` del job.

> **30e cambia el orden:** `GetChainsAsync` sigue primero, pero el paquete lee las pruebas antes que el ledger, porque la hoja del día base es el hash del que parte cada tramo. Ninguna llamada guarda estado para la siguiente; el contrato ahora lo dice (ver §7).

1. **`GetChainsAsync(days, chains)`** recibe una página de hasta 200 cadenas (`MaxChains`, igual que `IIntegrityLedger.MaxChainHeads`).
   - **Entrada:** `EvidenceDays(From, To)` son los días UTC del periodo con el margen, que pone quien llama. Cada `ChainEvidenceRequest(Employee, Cut, ReferencedSeqs)` lleva el corte del trabajador y los `seq` que referencian las filas del paquete.
   - **Salida:** un `ChainEvidence` por cadena, ordenadas por `AnchorV1.CompareIds` (el orden del manifiesto). Cada uno trae:
     - `Segments` (`FromSeq`, `ToSeq`, `BaseDate`): los `ledger[].segments` del manifiesto;
     - `ProvenDays` (`Date`, `LeafSeq`): los días con prueba;
     - `UnprovenDays`: los días con entradas en un tramo pero sin prueba.
2. **`ReadLedgerAsync(chain)`** da las líneas de `ledger/{employeeId}.jsonl`: los bytes canónicos de cada entrada de los tramos, en orden de `seq`.
   - Lee páginas de 1,000 entradas y verifica cada página con `ChainVerifier` antes de darla:
     - `seq` continuo;
     - cada `prevHash` es el hash anterior;
     - cada `entryHash` se recalcula;
     - los bytes son canónicos;
     - la entrada es de este tenant y de este trabajador.
   - Cada tramo arranca del `entryHash` de la entrada `fromSeq − 1`, o de la génesis.
   - Un tramo que termina en el corte termina en el hash del corte.
3. **`ReadProofsAsync(chains)`** recibe todas las cadenas de la exportación y da los bytes de `pruebas/{fecha}/{employeeId}.json` de cada día con prueba, por día y luego por trabajador.
   - Por día lee una sola vez:
     - las filas del índice, en lecturas de 31 días;
     - las hojas del día, con la misma consulta del anclaje (`DailyLeaves`);
     - el árbol de cada razón social que hace falta.
   - Cada ruta sale de `MerkleLevels` en O(log n) y se comprueba con `MerkleTree.VerifyInclusion` del verificador. `MerkleTree.AuditPath` recalcula el árbol para cada hoja.
4. **`GetAnchorsAsync(days, chains)`** da el `anchor.json` de cada día del rango contiguo de anclajes del paquete (`EvidenceAnchors(From, To, Days)`, el `anchors` del manifiesto), o `null` si ningún día del paquete está anclado.

### Reglas de los tramos

- **Días que entran:** los días de `[From, To]` con entradas hasta el corte, y el día UTC completo de cada `seq` referenciado. Un `seq` referenciado dentro del periodo no agrega nada. Uno fuera de `1..corte` es `ArgumentException`.
- **Forma de cada tramo:** cada día que entra va de su primera entrada a la última que no pasa del corte. Los días que se tocan o se enciman se unen (`desde ≤ hasta + 1`), así que los tramos quedan por `fromSeq` y sin traslaparse. Ningún `toSeq` pasa del corte.
- **La base:** la entrada `fromSeq − 1` es la base del tramo si es la hoja de un día anclado, es decir, la última entrada del trabajador ese día. Si no lo es, el tramo toma también ese día completo. Eso pasa cuando el día aún no está anclado o cuando un reloj atrasado dejó una entrada posterior en ese día. Se repite hasta que la base sea una hoja anclada o la génesis. `BaseDate` es el día UTC de la entrada `fromSeq − 1`, y es `null` solo cuando `fromSeq` es 1.
- **`ProvenDays`:** los días base (con hoja `fromSeq − 1`) y los días que entran, están anclados y cuya hoja (su última entrada) no pasa del corte. Un día tiene una sola hoja por trabajador, porque un día base nunca es un día de un tramo.
- **`UnprovenDays`:** los demás días que entran. Son los días después del último día anclado y el día que el corte atraviesa. El resultado los dice explícitamente (ver `SUPUESTO`).
- **Lecturas:** el plan lee por rondas y en lote para toda la página: los días del periodo, el día de los `seq` referenciados y el día de cada base con las entradas de ese día. Las lecturas no crecen con el número de trabajadores (`EvidencePlannerTests` lo cuenta). Lee solo el trabajador, el `seq` y el `recordedAt` de cada entrada, nunca sus bytes.

### Pruebas

- **Cómo se construyen:** igual que 15f-2 (`GET /integrity/proofs`). La hoja del trabajador es su última entrada del día UTC, bajo la razón social de esa entrada.
- **Dos razones sociales el mismo día** (dos hojas): la prueba es la de mayor `seq`. Con esto 30c confirma el `SUPUESTO` del punto 3 de ADR-IMP-010.
- **Código compartido con 15f-2:** `ReadProofHandler` y la evidencia usan `AnchoredDay`. La respuesta de 15f-2 no cambia y sus pruebas pasan.
- **Qué se comprueba antes de dar una prueba:**
  - el `tenantRoot` se recalcula con las raíces del índice más la cabeza de la bitácora;
  - la raíz de la razón social se recalcula con las hojas del libro;
  - la hoja es el `LeafSeq` del plan.

### Anclajes

- **Rango:** del mínimo al máximo de `From`, `To`, los `ProvenDays` y los `UnprovenDays`, recortado a los días anclados del tenant. Entran los días pedidos aunque no tengan entradas, y los días base.
- **Lectura y comprobación:** cada blob se lee una vez de WORM y pasa las comprobaciones de `VerifyIntegrityJob` (`Indexed`):
  - su SHA-256 es el `AnchorSha256` de su fila;
  - es el documento canónico de este tenant y este día;
  - está encadenado al día anterior (a la génesis del tenant en su primer día anclado);
  - dice lo mismo que la fila y sus raíces.
- **Resultado:** como las pruebas salen del mismo índice, cada prueba verifica contra estos bytes.

### Fallas

- **`EvidenceIntegrityException`** (con `Day`, `Employee` y `Seq`; el mensaje nombra a lo más el día y el `seq`, nunca al trabajador) en estos casos:
  - falta una entrada hasta el corte;
  - una cadena no encadena;
  - el último hash no es el del corte;
  - el índice de anclajes se salta un día;
  - un día ya no da su `tenantRoot`;
  - el libro ya no da la raíz anclada de una razón social;
  - una hoja no es la del plan;
  - un blob de WORM falta o no es el que su fila indexa.
- **`ArgumentException`:** una petición mal formada (más de 200 cadenas, un trabajador repetido, un corte fuera de forma, `From > To`, tramos que no vienen de `GetChainsAsync`).
- **`InvalidOperationException`:** una llamada sin scope de tenant, o anclajes por leer sin almacén WORM.

### Arquitectura

- En `ContractWhitelist.Official`, la arista Reporting → Integrity deja de ser transversal. Ahora es el puerto `Ledger, Evidence`: el corte de la exportación y la evidencia del paquete.
- Del `SUPUESTO / PREGUNTA ABIERTA` solo queda la parte de Organization ("bitácora"), que sigue transversal.
- Se actualizaron `RealSolutionTests` (R6) y el README de `Jornada.ArchitectureTests`.
- Esto afecta el `SUPUESTO` "Fuente de `convenios.csv`" del plan: Reporting ya no ve todo `Integrity.Contracts`. Leer las aceptaciones de la cadena en 30f tendría que pasar por el puerto (`IIntegrityLedger.GetFactAsync` o un tipo nuevo en `Evidence`).
- Sin paquetes NuGet nuevos y sin migraciones.

### Pruebas automatizadas

- **`EvidencePlannerTests`** (11, sin base de datos; cadenas en memoria):
  - un tramo desde la génesis;
  - una base que salta un día sin entradas;
  - un `seq` referenciado como segundo tramo, o unido al primero;
  - el corte;
  - la cola sin anclar, la base sobre un día sin anclar y nada anclado;
  - dos casos de desfase de reloj;
  - el orden del manifiesto y un trabajador sin entradas;
  - el número de lecturas, igual con 1 que con 200 cadenas;
  - el determinismo;
  - una entrada faltante, sin el id en el mensaje;
  - la validación de la petición.
- **`IntegrityEvidenceTests`** (4, SQL Server 2022 y Azurite, con `AnchorDailyRootsJob`): todo se verifica con `Jornada.Verifier` solo.
  - Las comprobaciones:
    - cada `anchor.json` encadenado al anterior;
    - cada prueba con `ProofV1.Verify` contra el anclaje de su día;
    - cada tramo recalculado línea por línea (tras pasar por `PackageV1.LedgerLines` y `ParseLedgerLines`) desde la hoja de su prueba base o la génesis;
    - las hojas de los días con prueba;
    - el hash del corte.
  - Los casos:
    - un periodo con un día sin entradas;
    - un `seq` referenciado que abre un segundo tramo extendido sobre un día sin anclar;
    - un trabajador sin entradas;
    - dos razones sociales el mismo día;
    - desfase de reloj;
    - dos corridas con bytes idénticos (TST-080);
    - la génesis, el corte y la cola sin anclar;
    - días sin entradas y `anchors` en `null`;
    - el aislamiento entre tenants (el mismo id de trabajador en B; el corte de A pedido en B es una falla, nunca los bytes de A; sin scope no se lee);
    - un `anchor.json` reemplazado y uno borrado en WORM;
    - una entrada nueva en un día ya anclado, que detiene las pruebas de ese día.

### `SUPUESTO:` de esta parte

Cada uno lleva su `PREGUNTA ABIERTA` en el PR.

- **Dos razones sociales en un día:** la prueba es la de la última entrada del día (mayor `seq`). Confirma el punto 3 de ADR-IMP-010, como 15f-2.
- **Días con entradas y sin prueba (`UnprovenDays`):** son los días después del último día anclado y el día que atraviesa el corte. Sus entradas van en el paquete, ligadas por la cadena a la prueba base y, si el tramo termina en el corte, al hash del corte que declara el manifiesto firmado. Ninguna hora de esos días queda certificada por un anclaje. Alternativa: esperar al anclaje o dejarlos fuera.
- **Extensión hacia atrás:** si la entrada anterior a un tramo no es la hoja anclada de su día, el tramo toma días completos hacia atrás. Eso pasa con un día sin anclar o con un desfase de reloj. Agrega entradas fuera del periodo, en contra de la minimización de PRV-035. Sin ningún día anclado llega hasta la génesis. Alternativa: fallar.
- **Rango de anclajes:** incluye los días pedidos aunque no tengan entradas, y los días base, aunque estén lejos del periodo.
- **Falla en vez de paquete:** una falla de integridad detiene la evidencia con `EvidenceIntegrityException`; nunca sale un paquete que no verifica. Qué hace el job (estado y código de error de la exportación, alerta) se decide en 30d.
- **Entradas de un día que no entra:** con desfase de reloj, una entrada de otro día puede quedar dentro del rango de `seq` de un tramo. Va en el tramo sin prueba de su día.
- **Fuente de las pruebas:** las pruebas se arman con el índice de SQL y el libro, y los anclajes se dan solo si WORM dice lo mismo que el índice. Si WORM y SQL no coinciden, es una falla; no se elige uno de los dos.
- **El id del trabajador va solo en `Employee`,** no en el mensaje de la excepción, porque Hangfire guarda los mensajes.
- **Hueco en el índice de anclajes:** si el índice se salta un día, `GetChainsAsync` falla aunque el hueco no toque el paquete. Una cadena de anclajes rota no se exporta.
- **Lectura del periodo:** usa `IX_LedgerEntry_TenantId_RecordedAtUtc` y recorre el rango de días del tenant una vez por página de 200 trabajadores. No hay índice nuevo para no agregar una migración. Si la medición de RNF-012 lo pide, el índice sería `(TenantId, EmployeeId, RecordedAtUtc)`.

## 5. El paquete ZIP (parte 30d-1)

30d va en dos partes. 30d-1 escribe el paquete completo a un `Stream` y lo prueba de punta a punta. 30d-2 lo conecta al job de la cola `exports` (`GenerateExportJob`), que hasta entonces sigue escribiendo los CSV sueltos de 29g-3. El escritor es `EvidencePackageWriter`, en `Jornada.Modules.Reporting.Exports`. Todavía no se registra en DI: registrarlo pide `IIntegrityEvidence` e `IManifestSigner` en la composición del Worker y de `ExportGenerationTests`, y eso es de 30d-2.

### Qué hace el escritor

- **Entrada.** `EvidencePackageRequest.For(job, plantilla, plan, código)`:
  - el folio es `ExportJob.Id`;
  - el motivo y la referencia son los de la exportación (sin ellos, `ExportGenerationException` con `FiltersUnreadable`);
  - `RequestedByUserId` es quien la pidió;
  - lleva la versión de la plantilla y el `AuthorityExportPlan`.

  El código de verificación lo genera `VerificationCodes.New()`: 12 caracteres al azar (`RandomNumberGenerator`) del alfabeto Crockford base32 (`0-9` y `A-Z` sin `I`, `L`, `O`, `U`), en grupos de 4. `WriteAsync` rechaza un código fuera de esa forma (`ArgumentException`).
- **Una sola lectura `SNAPSHOT`** (`ISnapshotReader`, 05 §11.4). Dentro de ella, en este orden:
  1. Una lectura del reloj da el instante del corte.
  2. Se escriben `LEEME.txt` y `plantilla/{id}.json`.
  3. `AuthorityExportGenerator` escribe cada archivo de la plantilla directo en su entrada `datos/{archivo}`: el `ExportFileOpener` abre una entrada del ZIP en vez de un blob. El generador también lee el corte. Ahora da además el `EmployerProfile` que leyó y los `RuleSetVersion` de las jornadas que escribió.
  4. Las cuatro llamadas de `IIntegrityEvidence`, en el orden de su contrato (§4):
     - `GetChainsAsync`, por páginas de 200 cadenas del corte (`MaxChains`), en orden `AnchorV1.CompareIds`. `EvidenceDays` es el periodo con un día UTC de margen a cada lado, y `ReferencedSeqs` va vacío (ver `SUPUESTO`).
     - `ReadLedgerAsync`, para cada cadena con tramos. Cada línea se escribe como la escribe `PackageV1.LedgerLines`, y su SHA-256 se calcula al pasar. Si el número de líneas no es el de los tramos, es `InvalidOperationException`.
     - `ReadProofsAsync`, con todas las cadenas.
     - `GetAnchorsAsync`.
- **Después de la lectura**, ya sin transacción:
  - el manifiesto (`ManifestV1.Canonicalize()`);
  - la firma de esos bytes exactos (`IManifestSigner.SignAsync`);
  - las entradas `manifest.json` y `manifest.jws`;
  - el cierre del ZIP.
- **Resultado (`WrittenEvidencePackage`):** lo que 30d-2 guarda en `rep.ExportJob` y `rep.ExportFile`:
  - el instante del corte y el corte;
  - las filas de `datos/`;
  - el SHA-256 de `manifest.json` y el `kid` que lo firmó;
  - el código de verificación;
  - el SHA-256 y el tamaño del ZIP;
  - el número de entradas.
- **Fallas.** Una falla se propaga tal cual: `EvidenceIntegrityException`, un error de una fuente o de `ExportGenerationException`, `CryptographicException` del firmante o la cancelación. El ZIP queda sin su registro final, y ningún lector lo abre. Nunca sale un paquete parcial que parezca completo. No se registra nada personal.

### Orden de las entradas

> **30e cambia este orden:** `pruebas/` va antes de `ledger/`, y `datos/correcciones.csv` va después de `ledger/` y antes de `anclajes/` (ver §7).

1. `LEEME.txt`: UTF-8 con BOM y CR LF, en es-MX. Contiene el folio, el código, el periodo, el motivo y la referencia (en una línea), qué es el paquete, su contenido, los cuatro pasos de la verificación (con `/.well-known/jwks.json` del sitio de verificación) y la nota de alcance probatorio: las horas sin conexión son estimaciones, y los días sin prueba lo dicen.
2. `plantilla/{id de la versión}.json`: la forma canónica (JCS) de la definición, con `"schema":"jornada-export-template/v1"`.
3. `datos/…`: los archivos de la plantilla, en su orden.
4. `ledger/{employeeId}.jsonl`: uno por cadena con tramos, por `CompareIds`.
5. `pruebas/{fecha}/{employeeId}.json`: por día y luego por trabajador, en el orden de Integrity.
6. `anclajes/{fecha}.json`: por día.
7. `manifest.json`.
8. `manifest.jws`.

### El ZIP determinista (`PackageZipWriter`)

- **Por qué no `ZipArchive`.** Sus bytes dependen del sistema operativo. En Linux anota el host en "version made by" (`0x0314`) y los permisos de Unix en los atributos externos (`0x81A40000`).
- **Cada entrada** lleva:
  - un encabezado local versión 2.0, con el bit 3 (los tamaños y el CRC-32 se conocen al final), Deflate y sin campo extra ni comentario;
  - sus bytes comprimidos por `DeflateStream` con zlib nivel 6;
  - un *data descriptor* con su firma, su CRC-32 (`ZipCrc32`, propio) y sus tamaños.
- **El directorio central** repite cada entrada como hecha en MS-DOS: versión 20, atributos externos 0 y sin comentario.
- **La fecha de cada entrada** es el instante del corte en UTC como fecha y hora MS-DOS, al segundo par.
- **Zip64** aparece solo donde los campos clásicos no alcanzan:
  - los registros finales, con 65,535 entradas o más o con el directorio después de 4 GiB;
  - el extra `0x0001`, en una entrada cuyo encabezado local empieza después de 4 GiB.

  Una entrada de 4 GiB o más se rechaza, porque su encabezado local se escribe antes de conocer su tamaño.
- **Solo avanza.** El escritor nunca pide la posición ni la longitud del flujo: sirve la subida por bloques a Blob. El SHA-256 y el tamaño del ZIP se calculan al pasar (`ExportFileStream`). El *flush* de quien escribe una entrada (un `StreamWriter` al terminar) no vacía el compresor, así que los bytes no dependen de cuándo se vacía.
- **Rutas y entradas.** Las rutas son las de `PackageV1.IsPath`, distintas aun sin distinguir mayúsculas. Solo hay una entrada abierta a la vez.
- **Una falla rompe el escritor.** Una escritura que falla, o una entrada que se desecha sin `CommitAsync`, impide escribir nada más. `FinishAsync`, el único que escribe el directorio y el registro final, se niega.
- **Resultado (TST-080).** Los mismos hechos, el mismo corte, la misma petición y el mismo instante dan los mismos bytes en cada entrada y en el ZIP, salvo `manifest.jws`: ECDSA firma con un *nonce* al azar, y las dos firmas verifican. Otro instante cambia solo `generatedAt`, `cutoff.takenAt` y la fecha de las entradas.

### De dónde sale cada campo del manifiesto

| Campo | Fuente |
|---|---|
| `folio` | `ExportJob.Id` |
| `verificationCode` | La petición (en 30d-2, `VerificationCodes.New()`, que se guarda en `ExportJob.VerificationCode`) |
| `tenant` | `ITenantContext` del scope |
| `employer` | El `EmployerProfile` que leyó el generador (Organization): id, razón social y RFC. `registrations`: los números sin centro de trabajo o de un centro del alcance (todos si el alcance no nombra ninguno), vigentes o no, en orden ordinal y sin repetir |
| `scope` | El plan: las fechas, los centros (por `CompareIds`) y los trabajadores (`null` si la petición no nombra ninguno) |
| `reason` | `ExportJob.ReasonCode` y `Reference` |
| `sensitive` | `coordinates`: la petición las incluyó y una columna de la plantilla es sensible (`ExportVocabulary`). `selfies`: `false` |
| `template` | Código y versión de la plantilla, y la ruta `plantilla/{id}.json` |
| `ruleSetVersions` | Los `RuleSetVersion` de las jornadas escritas en `datos/`, en orden ordinal y sin repetir |
| `generatedAt`, `cutoff.takenAt` | La única lectura del reloj (`LedgerV1.FormatInstant`, al milisegundo, UTC) |
| `generatedBy` | `ExportJob.RequestedByUserId` |
| `generator` | `Jornada.Worker/{mayor.menor.build}`, la versión del ensamblado de Reporting |
| `cutoff.chains` | El corte que leyó el generador (`IIntegrityLedger.GetChainHeadsAsync`), por `CompareIds` |
| `ledger` | Los `Segments` de cada `ChainEvidence` con tramos |
| `anchors` | `From` y `To` de `EvidenceAnchors`, o `null` |
| `files` | Cada entrada salvo `manifest.json` y `manifest.jws`: ruta, SHA-256, tamaño y filas (las filas de un CSV sin el encabezado y las líneas de `ledger/`; `null` para las demás), en orden ordinal |

### Arquitectura

- **`Jornada.Modules.Reporting` referencia `Jornada.Verifier`.** Lo usa para `ManifestV1`, `PackageV1`, `ManifestSignatureV1`, `LedgerV1.FormatInstant` y `FormatId`, y `AnchorV1.CompareIds`.
  - Es la excepción más estrecha de la regla 1: `ModuleLibraries["Reporting"] = ["Jornada.Verifier"]`, como la de Integrity.
  - Está documentada como punto 4 de [ADR-IMP-002](../adr/ADR-IMP-002-referencias-del-modulo-integrity.md).
  - `RealSolutionTests` exige exactamente las dos excepciones. `FixtureTests` comprueba que `Reporting` puede referenciarla, que `Reporting.Contracts` no puede, y que `Reporting` no puede referenciar ningún otro proyecto de `src/Tools` (`Jornada.Verifier.Tests`).
  - Lo que Reporting lee de Integrity sigue pasando solo por los puertos `Ledger` y `Evidence` (`ContractWhitelist`).
- Sin paquetes NuGet nuevos (`System.IO.Compression` es de la BCL) y sin migraciones.

### Pruebas

- **`Jornada.Modules.Reporting.Tests`** (19 casos, sin base de datos):
  - **`PackageZipWriterTests`:**
    - el CRC-32 de zlib;
    - un paquete escrito a un flujo que solo avanza, que `ZipArchive` lee con sus entradas en orden, sus bytes, su fecha, atributos 0, Deflate y "made by" 20;
    - mismos bytes con el mismo instante y solo otras fechas con otro;
    - 65,537 entradas, con los registros Zip64;
    - rutas inválidas, repetidas sin distinguir mayúsculas, dos entradas abiertas y un año fuera de MS-DOS;
    - una entrada desechada, una escritura que falla y un escritor sin terminar, que dejan algo que ningún lector abre y que ya no acepta nada.
  - **`EvidencePackageContentTests`:** el código de verificación (forma, azar y alfabeto completo), la plantilla canónica, `LEEME.txt` (BOM, CR LF, contenido, referencia en una línea, determinista) y el nombre de cada motivo.
  - **`EvidencePackageManifestTests`:**
    - cada campo desde su fuente, con cada lista en su orden y sin repetir;
    - un trabajador sin tramos que está en `cutoff` y no en `ledger`;
    - el filtro de los registros patronales;
    - la ida y vuelta con `ManifestV1.Read`;
    - las coordenadas solo cuando un archivo las lleva, y los trabajadores nombrados;
    - una petición sin referencia.
- **`EvidencePackageTests`** (`Jornada.IntegrationTests`, 6 casos). Corren sobre SQL Server 2022 y Azurite, con la cadena real de Integrity anclada por `AnchorDailyRootsJob`, los dobles de 29f para `datos/` y `LocalManifestKeys` como firmante. Cada paquete se verifica solo con `Jornada.Verifier`, desde los bytes del ZIP que lee `System.IO.Compression`:
  - **Las comprobaciones:**
    - `ManifestV1.Read` (canónico y válido);
    - `ManifestV1.VerifyFiles` sobre las entradas;
    - `ManifestSignatureV1.Verify` con el JWKS publicado, leído de sus bytes;
    - los anclajes del rango encadenados;
    - cada prueba con `ProofV1.Verify` contra su archivo de `anclajes/`;
    - cada tramo recalculado desde la hoja de su prueba base o la génesis, con sus filas;
    - las hojas de los días con prueba y el hash del corte.
  - **Los casos:**
    - el paquete de un periodo: el orden de las entradas y cada campo del manifiesto; Beto está en `cutoff` sin archivo de `ledger/`, y Carla, sin cadena, no está en `cutoff`;
    - dos escrituras con el mismo instante dan los mismos bytes, también a un flujo que solo avanza (con un firmante que firma cada manifiesto una vez); con las llaves mismas, todas las entradas salvo la firma son iguales; una hora después, solo cambia la generación (TST-080);
    - `RF_AUT_003_CA1`: un byte cambiado en `datos/marcajes.csv`, con el paquete vuelto a comprimir, da `Sha256Mismatch` y nombra el archivo; también se nombran un archivo que falta y uno que sobra (TST-045);
    - `RF_AUT_003_CA2`: la firma verifica con las llaves publicadas; un manifiesto que cubre el CSV alterado, o con otra referencia, da `BadSignature`, y otra llave con el mismo `kid` también;
    - un `anchor.json` reemplazado en WORM y una entrada reescrita por el dueño de la base detienen el paquete con `EvidenceIntegrityException` (con `Day`, o con `Employee` y `Seq`, sin el id en el mensaje); lo escrito no abre como ZIP, y con el anclaje de vuelta el paquete verifica;
    - el aislamiento entre tenants: B, con el id de Ana, solo da su cadena desde su génesis, sus pruebas y sus anclajes; una prueba de B no verifica contra un anclaje de A; sin scope de tenant no se lee ni se escribe nada.
- **`IntegrityEvidenceTests`** (2 casos nuevos, SEC-006), sobre las dos ramas de verificación de `ReadLedgerAsync`:
  - un corte cuyo hash no es el de su entrada;
  - una entrada guardada que ya no encadena (reescrita por el dueño con el trigger deshabilitado para la sentencia, sin tocar el `DENY UPDATE` del rol de la aplicación).

  Las dos dan `EvidenceIntegrityException` con `Employee`, `Seq` y `Day` exactos, y sin el id en el mensaje.

### Lo que hace 30d-2

- Registrar `EvidencePackageWriter` en `AddReportingWorker` (junto a `AuthorityExportGenerator`, con el almacén) y componer `IIntegrityEvidence` e `IManifestSigner` en el Worker, en `ExportGenerationTests` y en `HostsSmokeTests`.
- En `GenerateExportJob`:
  - generar el código con `VerificationCodes.New()`;
  - armar `EvidencePackageRequest.For(...)`;
  - abrir una sola subida `application/zip` y escribir con `WriteAsync`;
  - hacer *commit* y escribir un `rep.ExportFile` con el SHA-256 y el tamaño del ZIP.
- Guardar `ManifestSha256`, `ManifestKid` y `VerificationCode` en `rep.ExportJob` (ampliar `CompleteExportGenerationCommand`), con `CutoffJson` del `TakenAt` y el corte del resultado.
- Decidir el código de error de una `EvidenceIntegrityException` (sin reintento y con alerta) y de un manifiesto que no se puede escribir (`ArgumentException`, `CryptographicException`).
- Ajustar `ExportCompletedV1`, si hace falta.
- Definir el nombre y el tipo de la descarga.
- Ajustar las aserciones de `ExportGenerationTests` (un solo archivo).

### `SUPUESTO:` de esta parte

Cada uno lleva su `PREGUNTA ABIERTA` en el PR.

- **`ReferencedSeqs` vacío.** Ninguna fila del paquete referencia todavía una entrada fuera del periodo; las correcciones y los convenios llegan en 30e y 30f.
- **Trabajadores sin tramos.** Un trabajador del corte sin entradas en los días de la evidencia está en `cutoff.chains`, pero no en `ledger` y sin archivo de `ledger/`. Una cadena de `ledger` tiene al menos un tramo.
- **Trabajadores sin cadena.** Uno sin cadena todavía no está en `cutoff.chains`: no se declara un `seq` 0.
- **Un solo instante.** Una lectura del reloj da `cutoff.takenAt`, `generatedAt` y la fecha MS-DOS de cada entrada, en UTC.
- **La plantilla.** Su ruta usa el id de la versión (`plantilla/{id}.json`), y su contenido es la forma canónica de la definición (`jornada-export-template/v1`, un nombre nuestro).
- **`LEEME.txt`.** Lleva folio, código, periodo, motivo y referencia (los mismos valores del manifiesto, sin nombres ni RFC), en UTF-8 con BOM y CR LF, y nombra `/.well-known/jwks.json` sin dominio (05 A-01 tiene dominios de marcador).
- **Registros patronales.** Se declaran vigentes o no: el perfil no dice cuándo terminó uno.
- **`selfies` es `false`.** Ningún archivo lleva selfies (REP-028, "sin fotos" por omisión).
- **`coordinates`.** Sale de la petición y de las columnas de la plantilla, no de los valores escritos.
- **`ruleSetVersions` vacío** cuando la plantilla no tiene archivo de jornadas.
- **`generator`.** Es la versión del ensamblado de Reporting con el nombre `Jornada.Worker`, como el `generator` de `anchor.json`.
- **Entradas de 4 GiB o más se rechazan.** Ningún archivo de una exportación llega a ese tamaño.
- **Límites del determinismo.** La identidad byte a byte del ZIP depende de la zlib que trae .NET (zlib-ng, el mismo *runtime* y plataforma) y excluye `manifest.jws`, porque ECDSA firma al azar. El manifiesto declara los bytes sin comprimir, así que la verificación no depende de eso.
- **La excepción de `ModuleLibraries` para Reporting** (punto 4 de ADR-IMP-002) la decide el dueño con el ADR.

## 6. El job genera el paquete (parte 30d-2)

Con 30d-2, el job de la cola `exports` (`GenerateExportJob`) deja de escribir los CSV sueltos de 29g-3. Cada exportación para la autoridad es un solo archivo: el paquete de §5, escrito por `EvidencePackageWriter` y verificable solo con `Jornada.Verifier`.

### Qué cambia en el job

- **Composición.** `AddReportingWorker` registra `EvidencePackageWriter` junto a `AuthorityExportGenerator`, solo cuando hay almacén (`Exports:ContainerUri`). El Worker ya componía `IIntegrityEvidence` (`AddIntegrityModule`) e `IManifestSigner` (`AddJornadaManifestSigning`, 30b). Una prueba nueva de `HostsSmokeTests` construye el Worker con el contenedor configurado: `Development` valida todo el grafo al construir.
- **El flujo de un intento** (`ProduceAsync`):
  1. la plantilla y el plan, como en 29g-3;
  2. un código nuevo en cada intento (`VerificationCodes.New()`) y `EvidencePackageRequest.For(job, plantilla, plan, código)`;
  3. una sola subida `application/zip` en `NewPath(job)`; su ruta entra en la lista de borrado antes de empezar;
  4. `EvidencePackageWriter.WriteAsync` escribe el ZIP en la subida, y el *commit* llega solo con el ZIP completo (una subida sin *commit* no deja blob);
  5. `CompleteExportGenerationCommand` con un solo `StoredExportFile` (nombre, ruta, `application/zip`, SHA-256 y tamaño del ZIP), las filas de `datos/`, el `CutoffJson` del `TakenAt` y el corte del resultado, `ManifestSha256`, `ManifestKid` y `VerificationCode`.
- **El job ya no llama al generador ni lee el reloj** (sale `IClock` de su constructor): el instante del corte es el único que lee el escritor.
- **Sin cambios** en lo demás de 29g-3: los reintentos, la generación que otra toma de vuelta, la completación cuya respuesta se pierde y el borrado de lo que dejó un intento fallido.
- **El nombre del archivo** es `paquete-probatorio-{folio}.zip`, con el folio en minúsculas como en el manifiesto y en `LEEME.txt` (59 caracteres; cumple `CK_ExportFile_FileName`). No lleva nada personal.
- **La completación valida** lo que guarda del manifiesto: un SHA-256 de 32 bytes, un `kid` `export-signing-v{n}` (`ManifestSignatureV1.IsKid`, hasta 64 caracteres) y un código de verificación válido. Si no, es `ArgumentException`: un error del código, no de quien pidió la exportación.

### Códigos de error

06 y 07 no nombran el caso de la evidencia que no verifica. El código nuevo sigue la forma de los demás de `ExportGenerationErrors`.

| Falla | `ErrorCode` | ¿Reintento? |
|---|---|---|
| `ExportGenerationException` (la plantilla, los filtros, el empleador…) | su código, como en 29g-3 | no |
| `EvidenceIntegrityException`: una cadena, una prueba o un `anchor.json` de WORM que no se sostiene (SEC-006, SEC-007) | `ExportEvidenceIntegrity` (nuevo) | no: un incidente de integridad no se cura solo |
| `ArgumentException` del escritor (un manifiesto fuera de la forma de `jornada-manifest/v1`) | `ExportGenerationFailed`, de inmediato | no: los mismos hechos fallan igual |
| `CryptographicException` del firmante (Key Vault) | `ExportGenerationFailed` en el último intento | sí, como una fuente |
| SQL, el almacén, WORM inaccesible | `ExportGenerationFailed` en el último intento | sí |
| El worker se detiene (cancelación) | ninguno: la exportación queda `Running` | Hangfire la corre al reiniciar |

- **La alerta.** `ExportEvidenceIntegrity` se registra en `Critical` (`EventId` 2909) con el día UTC y el `seq` del hallazgo, como los hallazgos de `VerifyIntegrityJob` (alerta P1, RNF-026).
- **El trabajador nunca sale.** El de `EvidenceIntegrityException.Employee` no llega al log, ni a la fila (el `ErrorCode` es fijo), ni a Hangfire (el job termina sin excepción).
- **SEC-047 R8.** El día va como texto `yyyy-MM-dd` y está en `ReviewedLogParameters`, como el `anchorDate` de Integrity. El `seq` es un entero.

### Lo que se guarda

- **`rep.ExportJob`:**
  - `Completed`, con `CompletedAtUtc` y `ExpiresAtUtc` (7 días);
  - `RowCount`: las filas de `datos/`;
  - `CutoffJson`: el instante y el corte del manifiesto;
  - `ManifestSha256`: el SHA-256 de `manifest.json`, los bytes firmados;
  - `ManifestKid`: la llave que lo firmó;
  - `VerificationCode`: el del manifiesto y de `LEEME.txt`.

  Las tres columnas del manifiesto ya eran mutables en `db/security/table-classes.json`: no hay migración.
- **`rep.ExportFile`:** una sola fila, el ZIP, con su SHA-256 y su tamaño.
- **API y web.** `GET /api/v1/exports/{id}` ya exponía `verificationCode`, `manifestSha256` (hex) y `manifestKid`, y la lista de archivos. La descarga sirve el ZIP como `application/zip` con su nombre. No cambian la API, el fragmento OpenAPI ni la web: la página de descargas lista los archivos sin suponer sus nombres.
- **`ExportCompletedV1`** no cambia: 07 §5.2 fija `exportId`, `kind` y `status`.

### Una corrección del escritor de 30d-1

La prueba nueva de cancelación (abajo) encontró un caso donde la falla no se propagaba tal cual:

- **El caso.** Una escritura de una entrada falla (una cancelación o el almacén) mientras el `StreamWriter` del CSV guarda una línea. El `StreamWriter`, al desecharse, la vacía en la entrada rota, y la entrada responde con `InvalidOperationException`. Esa excepción tapaba la original.
- **El efecto en el job.** Si el worker se detenía durante un CSV en el último intento, la exportación fallaba con `ExportGenerationFailed` en vez de quedar `Running`.
- **El cambio.** Después de que falla una escritura de la entrada abierta, lo que se le sigue escribiendo no va a ningún lado y no lanza. El *commit* de la entrada, otra entrada y el registro final se siguen rechazando.

`PackageZipWriter` es de 30d-1 (#355). Si se prefiere, el cambio puede pasar a ese PR.

### Pruebas

- **`Jornada.Modules.Reporting.Tests`:**
  - `PackageZipWriterTests` (2 casos nuevos):
    - una escritura que falla bajo un `StreamWriter` con BOM sigue siendo la falla que se propaga, y la entrada y el paquete se siguen rechazando;
    - un paquete con `manifest.json` y `manifest.jws` no es un ZIP hasta `FinishAsync`, si se desecha antes o si el almacén falla al escribir el directorio.
  - `EvidenceDouble` (en `ExportSources`): la evidencia de cadenas sin tramos para `ExportGenerationTests`, cuyo libro mayor es un doble sin entradas.
- **`ExportGenerationTests`** (14 casos, 1 nuevo):
  - un solo archivo `paquete-probatorio-{folio}.zip` con el SHA-256, el tamaño y el tipo de su fila;
  - el manifiesto declara el folio, el tenant y el código guardado; el `kid` y el SHA-256 de `manifest.json` son los guardados, y la firma verifica;
  - RF-AUT-001 CA1 y RF-AUT-002 CA1 y CA2 se leen de `datos/` dentro del ZIP;
  - el caso nuevo: el worker se detiene mientras se firma el manifiesto, en el último intento; la exportación queda `Running`, sin archivo ni blob ni evento, y al reiniciar se completa.
- **`EvidencePackageTests`** (2 casos nuevos, de la revisión de #355):
  - un firmante que lanza `CryptographicException`: la misma instancia se propaga, lo escrito no abre como ZIP y no hay entrada `manifest.json` ni `manifest.jws`;
  - una cancelación después del encabezado de `datos/jornadas.csv` (dentro de la lectura) y otra durante la firma (después de la lectura): `OperationCanceledException` con el token cancelado, y lo escrito no abre como ZIP.
- **`EvidencePackageTests.Job.cs`** (5 casos). Corren el job real como lo corre Hangfire, con Reporting y su Worker, la evidencia real de Integrity, `LocalManifestKeys` y un contenedor de exportaciones propio en Azurite. El ZIP se baja del contenedor y se verifica solo con `Jornada.Verifier`:
  - la exportación se completa con un archivo y guarda su manifiesto: `ManifestSha256` es el SHA-256 de `manifest.json` del ZIP, el `kid` y el código son los del manifiesto, y el `CutoffJson` es el corte de las cadenas reales;
  - `RF_AUT_003_CA1`: un byte cambiado en cada CSV del ZIP guardado da `Sha256Mismatch` y nombra ese CSV;
  - `RF_AUT_003_CA2`: el manifiesto guardado verifica con las llaves publicadas y con el `kid` de la exportación; otro código, o un CSV cambiado junto con su hash, da `BadSignature`;
  - TST-080 (parte): dos exportaciones de la misma petición con el mismo corte tienen las mismas entradas y los mismos bytes en `datos/`, `ledger/`, `pruebas/`, `anclajes/` y `plantilla/`; cada `LEEME.txt` es el de su folio y su código, y los manifiestos son iguales salvo el folio, el código, `generatedAt`, `cutoff.takenAt` y la entrada de `LEEME.txt` en `files`;
  - un `anchor.json` reemplazado en WORM y una entrada reescrita: cada intento, aun no siendo el último, falla con `ExportEvidenceIntegrity` y sin reintento, sin archivo, blob, manifiesto ni código, con `ExportCompletedV1` `Failed`, su alerta `Critical` y ningún log con el id de un trabajador.
- **`StructureEndpointsTests` (`RF_AUT_006_CA1`).** El job dentro de la Api compone el escritor y el firmante sobre las llaves que publica la Api. La exportación lista el ZIP. El enlace lo descarga como `application/zip` con su nombre, `datos/jornadas.csv` tiene el formato de "STPS-prueba", el manifiesto nombra la plantilla y el folio, y su firma verifica con `/.well-known/jwks.json`.
- **`HostsSmokeTests`** (1 caso nuevo): el Worker con `Exports:ContainerUri` compone `GenerateExportJob`, `EvidencePackageWriter`, `IIntegrityEvidence` e `IManifestSigner`.

### Lo que queda

- **RF-AUT-003 en el registro de gates.** Queda para 30g, como dice el plan de arriba. Su descripción pide además el PDF con folio y código (espera QuestPDF), y su CA1 habla de la verificación de RF-AUT-004 (BLK-F1-031). Las pruebas `RF_AUT_003_CA1` y `RF_AUT_003_CA2` del job ya existen.
- **30e y 30f:** `datos/correcciones.csv` y `datos/convenios.csv`, y con ellos `ReferencedSeqs`.

### `SUPUESTO:` de esta parte

Cada uno lleva su `PREGUNTA ABIERTA` en el PR.

- **Nombre del archivo.** `paquete-probatorio-{folio}.zip`. 07 da `jornada-export-2027H1.zip` solo como ejemplo.
- **`ExportEvidenceIntegrity`.** Es un código nuevo, porque 06 y 07 no lo nombran.
- **La alerta es solo un log `Critical`.** No hay métrica ni evento. Reporting no publica el `IntegrityMismatchDetectedV1` de Integrity, que además lleva `EmployeeId`; `VerifyIntegrityJob` lo emite cuando verifica el día.
- **`EvidenceIntegrityException` no se reintenta.**
- **`ArgumentException` del escritor** falla la exportación de inmediato con `ExportGenerationFailed`.
- **`CryptographicException` del firmante se reintenta,** porque un operador puede arreglar las llaves de Key Vault dentro de los reintentos.
- **Un código nuevo en cada intento.** Solo se guarda el del paquete que completa.
- **"Metadatos de generación" (TST-080).** Además del folio, el código y el instante, incluyen `LEEME.txt` y su hash en `files`, porque las notas nombran el folio y el código.
- **Escrituras inertes después de una falla** (la corrección de `PackageZipWriter`).
- **La evidencia de `ExportGenerationTests` es un doble sin tramos.** La evidencia real se prueba en `EvidencePackageTests`.

## 7. `correcciones.csv` (parte 30e)

`datos/correcciones.csv` es la bitácora de toda corrección del periodo, con su sección de 04 REP-028, incluidas las no aceptadas (RN-164, RF-COR-005 CA2, TST-026 en su parte de exportación). Cada fila lleva el `seq` y el `entryHash` de las entradas de la cadena del trabajador que la respaldan, y esas entradas viajan en `ledger/` aunque caigan fuera del periodo. Lleva dos textos: el motivo y la justificación de la resolución del patrón. No hay migración: el contrato solo lee tablas que ya existen.

### El contrato de TimeTracking

- **`ICorrectionExportQueries.GetCorrectionsForExportAsync(employees, workdays, statuses)`**, en `TimeTracking.Contracts`. Es un contrato aparte de `ITimeTrackingQueries` para no romper sus dobles. La arista Reporting → TimeTracking es Core y admite cualquier tipo de `TimeTracking.Contracts`: no cambia `ContractWhitelist` ni R6 de `RealSolutionTests`.
- **Qué devuelve.** Las correcciones de una página de hasta `MaxEmployees` = 200 trabajadores distintos (con más, `ArgumentOutOfRangeException` antes de leer) cuyo `WorkdayDate`, o el `ProposedWorkdayDate` de una reasignación, cae en el periodo, en los estados pedidos. Por cada una:
  - lo que REP-028 escribe: tipo, origen, estado, padre, motivo (código, texto y compromiso), quién y cuándo la propuso, plazo, cuándo se aplicó y el valor propuesto;
  - el marcaje que corrige, como se registró (tipo, hora, `seq` de su `PunchRecorded`) y como está vigente (tipo, hora, estado, jornada de `PunchView`); el de un `AddPunch` aplicado es el que creó;
  - `ApplicationSeq`, la entrada que la aplicó: el `PunchRecorded` del marcaje que creó un `AddPunch`, o el `PunchStatusChanged` (`InvalidatedByCorrection`) de una invalidación. Un cambio de hora, de tipo o una reasignación no escriben una entrada propia: su aplicación es el evento que la aceptó o la resolvió;
  - sus eventos por `seq`: tipo, estados, rol, autor, a nombre de quién, instante, `seq`, `ContentSha256` y los compromisos de su nota y su evidencia, en base64url sin relleno, como los escribe la cadena; el evento `EmployerResolved` lleva además el texto de su justificación.
- **Solo los dos textos que nombra REP-028.** `Reason` (la nota `CorrectionReason` de la propuesta) y `Justification` (la nota `EmployerResolution` de una resolución, RN-164; `null` en cualquier otro evento) son `NoteTextForExport(Text)`: el texto tal como se escribió, o `null` cuando la retención lo suprimió (`Suppressed`). Una nota nunca tiene texto vacío (`CK_PunchNote_Text`), así que `null` significa suprimido y nada más (`CK_PunchNote_Suppression`). El compromiso sigue igual en los dos casos.
- **Los demás textos no se leen.** La respuesta del trabajador (`CorrectionResponse`), un `ReviewComment` y la evidencia (`ResolutionEvidence`) solo llegan por su compromiso. La consulta de textos pide `Id` y `Text` solo de las notas de los motivos y de las justificaciones, filtradas además por `Kind` (`CorrectionReason` o `EmployerResolution`): la columna `Text` de ninguna otra nota sale de la base. Ningún texto va a logs ni a mensajes de excepción.
- **Cómo lee.** Seis lecturas sin seguimiento, sea cual sea el número de trabajadores, cada lista como un solo parámetro (`OPENJSON`): correcciones, eventos, marcajes con su vista, cambios de estado de las invalidaciones aplicadas, compromisos de las notas y textos del motivo y de la justificación. Bajo el filtro de EF y RLS del tenant del alcance (sin tenant no devuelve nada) y dentro de la lectura `SNAPSHOT` de quien llama. Una resolución sin justificación, o una nota de motivo o de justificación que falta, es `InvalidOperationException` (un invariante roto de la base).
- **Orden.** Por la posición del trabajador en la página, luego por jornada, por cuándo se propuso y por id; los eventos por `seq`.

### Columnas y secciones

- **Secciones, en el orden de REP-028:** `aceptada` (`Accepted`), `no_aceptada_resuelta_por_empleador` (`EmployerResolved`), `rechazada` (`Rejected`), `sin_respuesta` (`NoResponse`), `pendiente` (`PendingEmployee` y `PendingApproval`) y `retirada` (`Withdrawn`). Una corrección va en la sección de su estado vigente: la rechazada que RH resolvió va en `no_aceptada_resuelta_por_empleador`, con su rechazo entre sus eventos.
- **Una fila por evento** (la bitácora de RF-COR-007), con las columnas de la corrección repetidas. Una corrección sin eventos tendría una fila con las celdas del evento vacías.
- **Las 48 columnas:** `seccion`, `correccion_id`, `correccion_padre_id`, `trabajador_id`, `numero_trabajador`, `fecha_jornada`, `zona_referencia`, `tipo`, `origen`, `estado`, `motivo`, `motivo_texto`, `motivo_suprimido`, `motivo_compromiso`, `propuesta_por`, `propuesta_en`, `plazo_respuesta`, `aplicada_en`, `marcaje_id`, `marcaje_folio`, `original_tipo`, `original_hora`, `original_seq`, `original_entry_hash`, `propuesto_tipo`, `propuesto_hora`, `propuesto_fecha_jornada`, `vigente_tipo`, `vigente_hora`, `vigente_estado`, `vigente_fecha_jornada`, `aplicacion_seq`, `aplicacion_entry_hash`, `evento_id`, `evento`, `evento_estado_anterior`, `evento_estado`, `evento_rol`, `evento_autor`, `evento_en_nombre_de`, `evento_en`, `evento_seq`, `evento_entry_hash`, `evento_contenido_sha256`, `nota_compromiso`, `justificacion_texto`, `justificacion_suprimida`, `evidencia_compromiso`.
- **Los textos.** `motivo_texto` en todas las filas de la corrección; `justificacion_texto` solo en la fila de su evento `EmployerResolved`. Un texto que la retención suprimió va vacío, con `motivo_suprimido` o `justificacion_suprimida` en `true`; si no, `false`. `justificacion_suprimida` va vacía en las filas de los demás eventos, que no tienen justificación. La respuesta del trabajador y la evidencia van solo en `nota_compromiso` y `evidencia_compromiso`.
- **Los hashes.** Cada `*_entry_hash` es el `entryHash` de la entrada de su `*_seq`, en hexadecimal en minúsculas, como los escriben el manifiesto (`cutoff.chains[].entryHash`) y `anchor.json`. Va vacío cuando su `seq` va vacío.
- **Formato.** El de `CsvExportWriter`: UTF-8 con BOM, CR LF, RFC 4180 y separador `,`. Los instantes en ISO 8601 con el desplazamiento de `zona_referencia`; las fechas en ISO 8601; los ids en minúsculas con guiones; los códigos, los nombres de 06; los booleanos `true`/`false`, como un sí/no de la plantilla sin formato. El texto que escribió una persona (`numero_trabajador`, `motivo_texto`, `justificacion_texto`) lleva la misma defensa contra fórmulas que los archivos de la plantilla (un apóstrofo delante de `=`, `+`, `-`, `@`, tabulador o retorno de carro) y se entrecomilla si lleva una coma, una comilla o un salto de línea. Los valores en base64url (`motivo_compromiso`, `evento_contenido_sha256`, `nota_compromiso`, `evidencia_compromiso`) también la llevan, porque ese alfabeto incluye `-`: el apóstrofo no es parte del valor, y se quita para compararlo con la cadena (§8). Los `*_entry_hash` no la llevan: el hexadecimal no puede empezar una fórmula.
- **Qué corrección entra** (REP-028: "solo sus días bajo ese patrón"):
  - la que toca un marcaje del patrón de la exportación, en un centro que alcanza, con su jornada o la propuesta en el periodo;
  - un `AddPunch` aún sin marcaje, del patrón con que se encadenó su propuesta, por la adscripción del trabajador a la hora propuesta, en un centro alcanzado (§8; antes, por la adscripción del día de la jornada);
  - la zona es la del marcaje (`ReferenceTimeZone`) o la de esa adscripción.
- **El archivo se escribe siempre**, con solo el encabezado si no hay correcciones. Va después de `ledger/` y antes de `anclajes/`; su entrada en `files[]` del manifiesto lleva `rows`, y `RowCount` de la exportación suma sus filas.
- **Nombre reservado.** Una plantilla con un archivo llamado `correcciones` se rechaza antes de leer o escribir nada, con el código nuevo `ExportTemplateFileReserved`. `ErrorCode` no tiene lista cerrada en la base: no hay migración.

### Cómo llegan los `seq` y sus hashes al archivo

El escritor lee todo dentro de la misma lectura `SNAPSHOT`, en este orden:

1. `AuthorityExportGenerator` escribe los archivos de la plantilla y devuelve además la población de su primera pasada (`GeneratedAuthorityExport.Workers`).
2. El escritor lee las correcciones de esos trabajadores, una pasada por sección y página de 200, y las guarda en memoria con su trabajador y su zona (las que la exportación no incluye se descartan).
3. Junta por trabajador los `seq` de sus eventos, el del marcaje que corrige y el de la entrada que la aplicó. Si uno pasa del corte de su cadena, o su trabajador no tiene corte, el paquete falla (`InvalidOperationException`): solo podría venir de otro momento que el del corte.
4. `GetChainsAsync` con esos `seq` como `ChainEvidenceRequest.ReferencedSeqs`. Integrity agrega el día UTC completo de cada uno a los tramos (parte 30c), y el escritor comprueba que cada uno quedó dentro de un tramo.
5. `ReadProofsAsync` escribe `pruebas/`. De las cadenas con `seq` referenciados, el escritor lee la hoja de la prueba del día base de cada tramo que no empieza en la génesis (`ProofV1.Parse`). Esa hoja debe ser de ese trabajador y de la entrada `fromSeq − 1`; si no, es `InvalidOperationException`.
6. `ReadLedgerAsync` escribe `ledger/`, cadena por cadena. En las cadenas con `seq` referenciados, el escritor recalcula el `entryHash` de cada línea al pasar, como `jornada-verify` (`LedgerV1.EntryHash`): desde la génesis (`LedgerV1.Genesis`) o desde la hoja de su día base. Guarda los de los `seq` referenciados, y comprueba que el tramo que termina en el corte termina en el hash del corte. Las líneas son las que Integrity ya verificó (§4), así que el hash es el mismo que recalcula el verificador en el paso 3 de `LEEME.txt`.
7. Escribe `datos/correcciones.csv`. Un `seq` referenciado sin hash guardado es `InvalidOperationException`.
8. `GetAnchorsAsync` escribe `anclajes/`.

Así, una resolución de hoy sobre una jornada de la semana pasada, o el marcaje de las 18:00 de Ciudad de México (00:00 UTC del día siguiente al margen) que toca una reasignación, quedan en `ledger/` con su base anclada o desde la génesis, con su hash en la fila. El verificador los recalcula hasta el corte.

El contrato `IIntegrityEvidence` decía "en este orden" para las cuatro llamadas. Ahora dice que `GetChainsAsync` va primero y las otras tres en cualquier orden: `IntegrityEvidence` no guarda estado entre llamadas, y ninguna depende de otra.

`LEEME.txt` cambia en dos partes:

- **El paso 5 de "Cómo verificar":** cada `evento_seq`, `original_seq` y `aplicacion_seq` está en un tramo de `ledger/{trabajador_id}.jsonl`, y su `*_entry_hash` (en hexadecimal) es el de esa entrada recalculado en el paso 3. La entrada de un `evento_seq` tiene por `source` el `evento_id`, y la de un `original_seq`, el `marcaje_id`. Aclara que `jornada-verify` y el verificador Python hacen los pasos 1 a 4; el 5 se hace con los archivos.
- **La sección nueva "Textos de las correcciones":**
  - el paquete lleva el motivo y la justificación como texto;
  - la respuesta del trabajador y la evidencia van solo como compromiso;
  - un texto suprimido va vacío, con su columna `*_suprimido(a)` en `true`, y un texto no suprimido nunca va vacío;
  - la sal no va en el paquete, así que un texto no se puede comprobar contra su compromiso;
  - el apóstrofo de la defensa contra fórmulas.

### Qué hace el job con una `InvalidOperationException` del escritor

Lo revisé y no lo cambié. `GenerateExportJob` atrapa por separado:

- `ArgumentException` del escritor, y la convierte en `ExportGenerationException`;
- `ExportGenerationException`;
- `EvidenceIntegrityException`, que es `ExportEvidenceIntegrity` con un log P1.

Las tres fallan de inmediato. Cualquier otra excepción cae en el `catch` genérico, `InvalidOperationException` incluida. Ese `catch` registra el reintento, borra los blobs y relanza. Hangfire reintenta (`AutomaticRetry`, 3 veces, a los 60, 300 y 900 s), y en el último intento la exportación falla con `ExportGenerationFailed`.

Los invariantes internos del paquete son deterministas: el mismo corte da la misma falla. Entonces los tres reintentos se gastan, aunque no hacen daño: cada intento borra lo escrito, y el resultado final es el mismo código. Estos invariantes son:

- un `seq` después del corte;
- un `seq` fuera de los tramos;
- la hoja de una prueba que no es la base;
- una cadena que no termina en su corte;
- un hash que falta;
- una corrección de un trabajador que no se pidió.

Atrapar toda `InvalidOperationException` sería un error: `SqlClient` la lanza también por fallas transitorias (por ejemplo, el agotamiento del pool), que sí deben reintentarse. Para fallar de inmediato habría que crear un tipo propio, por ejemplo `ExportPackageInvariantException`. El escritor lo lanzaría en estos casos, y el job lo atraparía junto a `ArgumentException`, con su código y un log P1 como `ExportEvidenceIntegrity`. No es un cambio de una línea, así que queda como propuesta para la revisión.

### El MINOR de la revisión de #356

- **El problema.** La validación de `CompleteExportGenerationCommand` no tenía prueba, y su `ArgumentException` caía en el `catch (Exception)` del envío de la compleción: `HoldsFilesAsync` daba falso, se relanzaba y Hangfire reintentaba tres veces el mismo paquete rechazado.
- **El cambio.** `CompleteExportGenerationHandler` lanza `ExportCompletionRefusedException` (deriva de `ArgumentException`) antes de leer la fila, por un SHA-256 que no es de 32 bytes, un `kid` fuera de `export-signing-v{n}` o un código fuera de su forma. `GenerateExportJob` la atrapa antes del `catch` genérico y la convierte en `ExportGenerationException`: la exportación falla de inmediato con `ExportGenerationFailed`, sin reintento, y se borra el paquete ya subido. Cualquier otra falla de la compleción sigue el camino de una respuesta perdida (`HoldsFilesAsync`).
- **Un hallazgo.** Un `kid` como `foo` que da el firmante ya lo rechaza antes `ManifestSignatureV1.Canonicalize()` en el escritor, y también falla de inmediato. El cambio cubre el camino del manejador: la prueba de job lo ejerce con un despachador que altera el `kid` de la compleción.

### Pruebas

- **`Jornada.Modules.Reporting.Tests`:**
  - `CorrectionsExportFileTests` (22 casos):
    - las 48 columnas, únicas, cada `*_entry_hash` junto a su `*_seq`, solo `motivo_texto` y `justificacion_texto` como textos, y solo ellos y `numero_trabajador` con defensa contra fórmulas;
    - las secciones en el orden de REP-028, con cada estado de RN-187 en una sola;
    - `RF_COR_005_CA2`: la resuelta por el empleador va en `no_aceptada_resuelta_por_empleador`, una fila por evento con su rechazo, el marcaje original, el propuesto y el vigente en la hora de su zona; el motivo y la justificación como texto (esta solo en su evento), y el comentario del rechazo y la evidencia solo como compromiso;
    - un motivo y una justificación suprimidos: vacíos, con `true` en su columna y el compromiso intacto;
    - el `entryHash` de cada `seq` en hexadecimal en minúsculas: solo se piden los `seq` referenciados, van vacíos sin `seq`, y uno que falta detiene el archivo;
    - un motivo y una justificación con `=1+1`, `+52…`, `-HYPERLINK(…)`, `@SUMA(…)`, una coma, comillas, `\n` y `\r\n`, con el escritor real: el apóstrofo, el entrecomillado RFC 4180 y la lectura de vuelta sin mover columnas;
    - cada estado no aplicado en su sección, con el vigente igual al registrado y sin aplicación;
    - un `AddPunch` aplicado y una corrección sin eventos;
    - el archivo vacío con su encabezado, el escape RFC 4180 y la defensa del número con el escritor real;
    - la regla de inclusión: otro patrón, un centro no alcanzado, una reasignación hacia o desde el periodo, y la adscripción de un `AddPunch` sin marcaje.
  - `CorrectionsDouble` en `ExportSources`: el doble del contrato, que valida el límite de 200 y registra cada lectura.
  - `EvidencePackageContentTests`: el paso 5 de `LEEME.txt` con los hashes, y la sección de los textos (suprimidos, sin sal).
- **`CorrectionExportQueriesTests`** (3 casos, nuevos). Corren sobre SQL Server real, con correcciones hechas por la API "en el presente" (la resolución pide una autenticación reciente):
  - cada estado de RN-187 con su marcaje registrado y vigente, su aplicación (`AddPunch` e invalidación), sus eventos con la entrada de la cadena cuyo `source` es el evento, el compromiso del motivo igual al de la cadena, el texto del motivo de cada una y el de la justificación solo en el evento `EmployerResolved`, y nunca el texto del rechazo ni de la evidencia;
  - el periodo (una reasignación desde fuera entra; los eventos posteriores no traen una corrección), los estados pedidos, la página de 200 (un repetido cuenta una vez, 201 se rechaza); ni el tenant B ni una lectura sin tenant ven nada;
  - la retención (como `jornada_retention_role`) suprime el motivo de una corrección y la justificación de la resolución: llegan con `Text` nulo y `Suppressed`, con el mismo compromiso, y los demás motivos siguen con su texto.
- **`EvidencePackageTests`** (4 casos nuevos; el primero y el del job ahora esperan `pruebas/` antes de `ledger/` y `datos/correcciones.csv` después, con su encabezado, `Entries` 19, y el `RF_AUT_003_CA1` del job también lo altera):
  - `RF_COR_005_CA2` de punta a punta: las correcciones reales de TimeTracking y la cadena real anclada por `AnchorDailyRootsJob` (un aceptado, un resuelto por el empleador, un rechazado, uno sin respuesta, tres pendientes y un retirado). Se verifica con `Jornada.Verifier` solo:
    - el orden pruebas, ledger, correcciones, anclajes;
    - cada `seq` del CSV está en un tramo recalculado hasta el corte, con el `source` de su evento o marcaje;
    - cada `*_entry_hash` es el hash que se recalcula de `ledger/` para su `seq`;
    - el texto del motivo en cada fila y la justificación solo en la de la resolución, nunca el del rechazo ni el de la evidencia;
    - el marcaje que toca la reasignación y la resolución de hoy quedan fuera del periodo ±1 día y aun así en sus tramos;
    - un byte cambiado en `datos/correcciones.csv` da `Sha256Mismatch` con su nombre;
  - con los dobles, un tramo que no empieza en la génesis: el ledger de Ana va de `seq` 3 a 8, con la hoja de D0 (su `seq` 2) como base, y los hashes de las filas son los que se recalculan desde esa hoja;
  - con los dobles: un `seq` referenciado antes del margen lleva la cadena a la génesis (`[(1, 8, null)]`, con los hashes desde la génesis), una corrección de otro patrón no entra, y un `seq` después del corte detiene el paquete y lo escrito no abre como ZIP;
  - una plantilla con un archivo `correcciones` se rechaza con `ExportTemplateFileReserved` sin leer ni escribir nada.
- **`ExportGenerationTests`** (2 casos nuevos, 3 ejecuciones, del MINOR): la compleción con un SHA-256 de 31 bytes, el `kid` `foo` o un código inválido se rechaza y la fila queda `Running` sin cambios; un paquete cuyo `kid` está fuera de forma (del firmante o de la compleción) falla de inmediato con `ExportGenerationFailed`, sin reintento y sin blob.

### Lo que queda

- **RF-COR-005 no entra al registro de gates.** Su CA1 (la resolución y la marca de disputa) es de BLK-F1-019 y BLK-F1-022; la prueba `RF_COR_005_CA2` ya existe para cuando se registre.
- **La sección "correcciones no aceptadas" destacada en `reporte.pdf`** espera QuestPDF, como el resto del PDF.
- **El SHA-256 de un adjunto de evidencia** espera los adjuntos (BLK-F2-010, `PA-019-2`). Hoy la evidencia es un texto con su compromiso.
- **Un tipo propio para los invariantes del paquete**, para que el job no los reintente (ver arriba).
- **30f:** `datos/convenios.csv` agrega sus propios `seq` referenciados.

### `SUPUESTO:` de esta parte

Cada uno lleva su `PREGUNTA ABIERTA` en el PR.

- **Motivo y justificación como texto; la respuesta y la evidencia, solo como compromiso.** El motivo y la justificación son contenido de la corrección que REP-028 nombra, no "comentarios libres" de la regla de minimización. La respuesta del trabajador y la evidencia van solo como compromiso. `PREGUNTA ABIERTA`: ¿Confirmas que el texto del motivo y de la justificación va por defecto en `correcciones.csv`, y que la respuesta del trabajador y el texto de la evidencia quedan fuera salvo una opción con justificación (como las coordenadas, RF-AUT-002 CA2)?
- **Sin la sal de los compromisos.** El paquete lleva el texto y el compromiso, pero no la sal, así que la autoridad no puede comprobar con el paquete que el texto es el comprometido en la cadena. `PREGUNTA ABIERTA`: ¿incluir la sal para que la autoridad compruebe el texto contra el compromiso de la cadena?
- **Suprimido se distingue de vacío con columnas explícitas**: `motivo_suprimido` y `justificacion_suprimida` (`true`/`false`), y no con un texto vacío junto a su compromiso. Una nota nunca tiene texto vacío, pero la columna lo dice sin que el lector tenga que saberlo; `LEEME.txt` lo explica.
- **El `entryHash` en hexadecimal en minúsculas**, como el manifiesto y `anchor.json`, y no en base64url como los compromisos de la cadena: es el mismo valor que el verificador recalcula y que el manifiesto declara en el corte. Va en una columna junto a cada `seq`, que se queda.
- **El nuevo orden de las entradas:** `LEEME.txt`, `plantilla/`, `datos/` de la plantilla, `pruebas/`, `ledger/`, `datos/correcciones.csv`, `anclajes/`, `manifest.json` y `manifest.jws`. Las pruebas van antes del ledger porque la hoja del día base es el hash del que parte cada tramo, y `correcciones.csv` va después porque escribe los hashes que el ledger da. Sigue siendo determinista (TST-080): el mismo corte da los mismos bytes. Las correcciones se guardan en memoria entre su lectura y su escritura; son las de la población y el periodo de una exportación.
- **Las personas por su id de usuario** (`propuesta_por`, `evento_autor`, `evento_en_nombre_de`), sin nombre; el trabajador, por su id y su número.
- **Las secciones como columna** de un solo archivo, en el orden de REP-028, con una fila por evento.
- **La regla de inclusión** de arriba: la jornada, o la propuesta por una reasignación, en el periodo; una corrección propuesta en el periodo para una jornada de fuera no entra.
- **El archivo se escribe aunque esté vacío**, para que su ausencia nunca signifique nada.
- **`pendiente` reúne `PendingEmployee` y `PendingApproval`**; la columna `estado` los distingue.
- **El separador es `,`**, no el de la plantilla: el archivo no es de la plantilla.
- **Los códigos son los nombres de 06** (`ChangeTime`, `Accepted`, `AffectedEmployee`), sin traducir.
- **Los instantes en la zona de referencia del marcaje** (o de la adscripción), con su desplazamiento y la columna `zona_referencia`; no en la zona de captura.
- **`aplicacion_seq` vacío** en un cambio de hora, de tipo o una reasignación aplicados: no escriben entrada propia; los aplica el evento que los aceptó o resolvió.
- **El nombre reservado `correcciones`** y su código `ExportTemplateFileReserved`.
- **Sin columna del SHA-256 de un adjunto** hasta BLK-F2-010.
- **"Un marcaje fuera del periodo ±1 día"** de TST-026 se prueba con el marcaje de las 18:00 que toca la reasignación (su entrada cae en el día UTC siguiente al margen) y con los eventos que respondieron días después.

## 8. Los MINOR de la revisión de #357

La revisión de 30e dejó dos MINOR. Se corrigen en esta rama, con pruebas. No hay migración, paquete nuevo ni cambio en el contrato de TimeTracking.

### El patrón de un `AddPunch` sin aplicar

- **El problema.** Un `AddPunch` sin aplicar (pendiente, rechazado, sin respuesta, retirado o resuelto sin aceptación) no tiene marcaje. `CorrectionsExportFile.Zone` tomaba su patrón y su zona de la adscripción del trabajador el día de la jornada. Pero `CorrectionWindow` lo registra con el patrón y la adscripción de la hora propuesta (`GetPunchContextAsync`), y ese patrón es el `employerId` de su entrada `CorrectionProposed` (`CorrectionAnswers.EmployerAsync`).
- **El caso.** Relación con A hasta X−1 y con B desde X. Un `AddPunch` de la jornada X−1 propone las 06:00 de X (turno nocturno). Se registró bajo B. El paquete de A lo incluía, con su `motivo_texto`, aunque la cadena lo tiene bajo B. El de B lo omitía, porque ninguna relación con B cubre X−1. Una corrección no aceptada faltaba en el paquete del patrón que la registró (REP-028, D14), y su `zona_referencia` podía no ser la de la propuesta.
- **El cambio.**
  - `CorrectionsExportFile.PlacedByProposal` dice si una corrección no tiene marcaje: ni el que corrige ni el que creó. Solo un `AddPunch` sin aplicar.
  - Para cada una, el escritor lee la entrada de su primer evento con `IIntegrityLedger.GetFactAsync`, dentro de la misma lectura `SNAPSHOT`. Debe ser `CorrectionProposed` con el evento como `source`; si no, es `InvalidOperationException`. Su `employerId` es el patrón de la corrección.
  - `Zone` recibe ese patrón. La corrección entra si es el de la exportación, si su jornada cae en el periodo y si la adscripción a la hora propuesta es de un centro alcanzado. La zona es la de esa adscripción.
  - La adscripción a la hora propuesta es la última que empezó a más tardar en la fecha de ese instante, en su propia zona, como la lee `GetPunchContextAsync` (ver `SUPUESTO`).
  - El número del trabajador sigue siendo el de su relación el día de la jornada, o el de su última relación con el patrón si ninguna cubre ese día (en el caso de arriba, el de B).
- **Por qué de la cadena y no de la estructura vigente.** `GetPunchContextAsync` a la hora propuesta da hoy el mismo patrón. Pero una baja o un cambio de patrón con fecha pasada lo movería, o dejaría la corrección sin patrón y fuera de todo paquete (el motivo de `EmployerAsync`, revisión de 19d). La cadena no cambia, y la fila coincide con la línea de la propuesta en `ledger/`, que lleva `employer`. Es una lectura por llave por cada `AddPunch` sin aplicar. Reporting ya usa el puerto `Ledger` de Integrity (§4): no cambia `ContractWhitelist`.
- **Lo que no cambia.** Una corrección con marcaje sigue el patrón y el centro de su marcaje: `CorrectionWindow` toma el patrón de la propuesta del marcaje que corrige, y un `AddPunch` aplicado trae el marcaje que creó, con el patrón de su propuesta (`CorrectionApplier.PlaceAsync` lo exige). No tienen el mismo error.
- **La selección no cambia.** TimeTracking elige por la jornada (o la jornada propuesta de una reasignación) en el periodo, y la población son los trabajadores con una relación con el patrón que toca el periodo. En el caso de arriba, un periodo de B que incluye X−1 y X tiene a la trabajadora y la corrección. Un periodo de B que empieza en X no la tiene: su jornada, X−1, queda fuera. Es lo mismo que pasa con ese `AddPunch` ya aplicado y con un marcaje bajo B de la jornada X−1 en `marcajes.csv`. Ampliar solo la selección de las correcciones haría que una corrección pendiente entrara y, al aplicarse, saliera. Queda como `SUPUESTO` con su pregunta.

### La defensa contra fórmulas de los valores en base64url

- **El problema.** La nota de §7 decía que los compromisos y los hashes no necesitan la defensa porque "su alfabeto no ejecuta nada". Es cierto para los `*_entry_hash` en hexadecimal, pero no para base64url: su alfabeto incluye `-`, uno de los prefijos que defiende `CsvExportWriter.Cell` (`=`, `+`, `-`, `@`, tabulador y retorno de carro). Cerca de uno de cada 64 compromisos empieza con `-`, y una hoja de cálculo muestra `#NAME?`.
- **El cambio.** `CorrectionsExportFile.Guarded` (antes `Text`) marca también `motivo_compromiso`, `evento_contenido_sha256`, `nota_compromiso` y `evidencia_compromiso`, con la misma defensa que `numero_trabajador`, `motivo_texto` y `justificacion_texto`. Los `*_entry_hash` siguen igual.
- **`LEEME.txt`.** La sección "TEXTOS DE LAS CORRECCIONES" dice que en `datos/correcciones.csv` también lleva el apóstrofo un valor en base64url que empieza con `-`, que el apóstrofo no es parte del valor, que para comparar un compromiso con la cadena se quita el apóstrofo inicial y que los `*_entry_hash` nunca lo llevan.
- **El paquete.** El archivo que se hashea es el escrito, con el apóstrofo, así que la verificación de archivos no cambia. Solo cambian los bytes de un paquete con algún valor que empieza con `-`.

### Pruebas

- **`CorrectionsExportFileTests`** (26 casos, 4 nuevos):
  - las columnas con defensa: los tres textos y los cuatro valores en base64url, nunca un hash en hexadecimal;
  - un valor en base64url que empieza con `-` lleva el apóstrofo en las cuatro columnas, y uno que empieza con una letra o con `_` va tal cual, con el escritor real; el `evento_entry_hash` de la misma fila va tal cual;
  - el archivo con un número `=1+1` y un compromiso `-cmVhc29u`: los dos con apóstrofo;
  - el caso de A hasta X−1 y B desde X: el `AddPunch` pendiente de la jornada X−1 propuesto a las 06:00 de X, encadenado con B, está en la exportación de B, en la zona de su adscripción a esa hora (Tijuana, `-08:00`) y con el número de B, y no en la de A, aunque la relación y la adscripción de A cubren X−1. Un periodo de B que empieza en X no lo tiene;
  - la regla de inclusión de un `AddPunch` sin aplicar: el patrón de su propuesta decide, un centro no alcanzado o una jornada fuera del periodo lo dejan fuera, un fin de la relación y de la adscripción registrado después no lo deja sin lugar, y sin patrón de propuesta o sin hora propuesta es `ArgumentException`. Una corrección con marcaje no lo necesita.
- **`EvidencePackageContentTests`:** la frase nueva de `LEEME.txt` sobre el apóstrofo.
- **`EvidencePackageTests`** (1 caso nuevo), con la cadena real anclada: Ana con el patrón del mundo hasta D3 y con otro desde D4. Su propuesta, encadenada hoy con el patrón nuevo (`seq` 9), es de un `AddPunch` de la jornada D3 a las 06:00 de D4. El paquete del patrón del mundo (D2 a D4) no la tiene, ni su entrada en `ledger/`. El del patrón nuevo (D2 a D4, en otro centro) la tiene, en la zona de su adscripción y con su número, y el `evento_entry_hash` es el que el verificador recalcula de `ledger/`. Los dos paquetes verifican con `Jornada.Verifier` solo.

### Lo que queda

- **Los registros bajo un patrón con una jornada anterior a la relación.** Un marcaje o una corrección (aplicada o no) bajo B de la jornada X−1, cuando la relación con B empieza en X, solo entra en un paquete de B cuyo periodo incluya X−1 y algún día desde X. Con periodos que cortan en el cambio de patrón, no entra en ninguno. Es de la población del generador (por relación) y de la regla por jornada, igual para `marcajes.csv`, `jornadas.csv` y `correcciones.csv`. Ver la pregunta abajo.

### `SUPUESTO:` de esta parte

Cada uno lleva su `PREGUNTA ABIERTA` en el PR.

- **El patrón de un `AddPunch` sin aplicar es el de su entrada `CorrectionProposed`**, leído de la cadena, y no el que la estructura vigente da a la hora propuesta. Coinciden salvo un cambio con fecha pasada. `PREGUNTA ABIERTA`: ¿confirmas que el patrón registrado en la cadena decide, aunque la estructura se haya corregido después?
- **La adscripción de un `AddPunch` sin aplicar es la última que empezó a más tardar en la fecha de la hora propuesta, en su zona, sin contar su fin.** La exportación solo ve las adscripciones dentro del periodo: la que sigue puede quedar fuera de vista, y un fin registrado después de la propuesta no debe dejarla sin lugar. `PREGUNTA ABIERTA`: ¿está bien usar esa adscripción, o la corrección debería quedar fuera cuando su adscripción terminó antes de la hora propuesta?
- **El día de una corrección sigue siendo su jornada**, también para un `AddPunch` cuya hora propuesta cae en otra relación: la selección no se amplía. `PREGUNTA ABIERTA`: ¿debe la población de una exportación incluir a quien tiene registros bajo el patrón con una jornada anterior a su relación (por ejemplo, desde un día antes del alta), para marcajes, jornadas y correcciones por igual?

## 9. `convenios.csv` (parte 30f)

`datos/convenios.csv` lleva los actos de cada trabajador de la exportación sobre el convenio de registro del patrón (04 REP-028: "Aceptaciones (versión, hash del documento, fecha, canal, `entryHash`)"; RN-168, RN-189; TST-040 en su parte de exportación). La fuente es la cadena del trabajador: las entradas `AgreementAccepted` (06 §5.3), leídas de sus bytes canónicos. Cada fila lleva el `seq` y el `entryHash` de su entrada, y esa entrada viaja en `ledger/` aunque caiga fuera del periodo, como en 30e. No hay migración ni paquete nuevo, y `jornada-manifest/v1`, `jornada-proof/v1` y `jornada-signature/v1` no cambian: el archivo es uno más de `datos/` en `files[]`.

### El contrato de Integrity

- **`IAgreementEvidence.GetAgreementActsAsync(employer, chains)`**, en `Integrity.Contracts/Evidence`. Es un contrato aparte de `IIntegrityEvidence` para no romper sus dobles. Reporting ya llega a Integrity por el puerto `Ledger, Evidence` (§4): no cambia `ContractWhitelist` ni R6 de `RealSolutionTests`.
- **Qué devuelve.** Las entradas `AgreementAccepted` de una página de hasta `MaxEmployees` = 200 trabajadores, cada uno con el corte de su cadena (`ChainCut`). Solo las del patrón de la exportación (`employerId` de la entrada) y con `seq` hasta el corte de su cadena. Por cada una (`ChainedAgreementAct`):
  - `seq`, `recordedAt` y el `entryHash` guardado;
  - el `source` de la entrada (el id del acto, 06 ENT-AgreementAcceptance);
  - del cuerpo: `agreementVersionId`, `action`, `channel` y `contentSha256`.
  
  Nada del dispositivo ni de la dirección (`deviceId`, `ipCommitment`): siguen en las líneas de `ledger/` (PRV-035).
- **Cómo lee.** Una sola consulta por página, sin rastreo: los trabajadores van en un solo parámetro de lista (`EF.Parameter(...).Contains`, un `OPENJSON`, como 30e), filtrados por tipo, patrón y el `seq` máximo de la página; el corte de cada cadena se aplica después en memoria. Bajo RLS y el filtro de EF del tenant, sin bloquear, dentro de la lectura `SNAPSHOT` del escritor. El orden es el del manifiesto (texto canónico del id del trabajador, `AnchorV1.CompareIds`) y luego `seq`.
- **Lo que comprueba de cada entrada.** El hash guardado es el que dan sus bytes y su `prevHash` (`LedgerV1.EntryHash`). Sus bytes (`LedgerEntryV1.Parse`) dicen el tenant, el trabajador, el patrón, el `seq`, el tipo, el `source` y el `recordedAt` de su fila. Su cuerpo es el de un acto: un UUID en minúsculas, `action` y `channel` de 1 a 32 letras, y `contentSha256` en base64url de 32 bytes. Si algo falla, es `EvidenceIntegrityException` (SEC-006) con el día, el trabajador y el `seq` en sus propiedades, no en el mensaje. Un trabajador repetido no puede llegar (es un diccionario); más de 200 o un corte con `LastSeq` < 1 es `ArgumentException`; sin tenant, `InvalidOperationException`.
- **Sin índice nuevo.** Los trabajadores y el tipo caen en la llave de la tabla (`TenantId, EmployeeId, Seq`) o en `UQ_LedgerEntry_TenantId_EntryType_SourceId`, y un trabajador tiene pocas de estas entradas. Si RNF-012 lo pide, el índice sería `(TenantId, EntryType, EmployeeId)` (`SUPUESTO`).
- **Registro.** `IntegrityModule` lo registra como `Scoped`; `HostsSmokeTests` comprueba que el host de trabajos lo resuelve.

### Columnas y secciones

- **Las 12 columnas:** `seccion`, `trabajador_id`, `numero_trabajador`, `zona_referencia`, `acto_id`, `version_convenio_id`, `accion`, `canal`, `contenido_sha256`, `registrado_en`, `seq`, `entry_hash`.
- **Secciones:**
  - `anterior_al_periodo`: el último acto anterior al primer día del periodo. Si ese acto es un rechazo, también la última aceptación anterior: los registros del periodo siguen ligados a la última versión aceptada (RN-168).
  - `en_el_periodo`: cada acto del periodo hasta el corte.
  - `sin_convenio`: un trabajador de la exportación sin ningún acto antes del fin del periodo (o solo con actos después de él) lleva una sola fila, con su id y su número y las demás celdas vacías. Quien solo rechazó lleva las filas de sus rechazos, no una `sin_convenio`.
  
  Un acto después del periodo no cambia lo que estuvo vigente en él y queda fuera. Un acto es anterior, del periodo o posterior por la fecha de su instante en la zona de referencia del trabajador.
- **Una fila por acto**, por trabajador en el orden de la población (el de `trabajadores.csv`) y luego por `seq`.
- **Los códigos** son los que escribe el cuerpo de la entrada (`Accepted`, `Declined`; `App`, `Web`, `Paper`, `Cct`, `InternalRegulation`), sin traducir, como en 30e.
- **Los hashes.** `contenido_sha256` (el SHA-256 del texto de la versión) y `entry_hash` en hexadecimal en minúsculas, como el manifiesto y `anchor.json`; en la cadena, `contentSha256` está en base64url.
- **`registrado_en`** es el `recordedAt` de la entrada (la hora del servidor, al milisegundo) en ISO 8601 con el desplazamiento de `zona_referencia`.
- **La zona y el número del trabajador.** La zona es la de la adscripción que la exportación ve y que había empezado a más tardar en la fecha del acto (en su propia zona), la última; si el acto es anterior a todas, la más antigua; si no ve ninguna, `America/Mexico_City`. El número es el de su relación en la fecha del acto (`NumberOn`). La fila `sin_convenio` lleva el número al fin del periodo y la zona vacía.
- **Formato.** El de `CsvExportWriter`: UTF-8 con BOM, CR LF, RFC 4180 y separador `,`. Solo `numero_trabajador` es texto que escribió una persona y lleva la defensa contra fórmulas. Lo demás es un id, un código de letras, una fecha o hexadecimal, que no puede empezar una fórmula.
- **El archivo se escribe siempre**, con una fila por trabajador como mínimo. Va después de `datos/correcciones.csv` y antes de `anclajes/`. Su entrada en `files[]` lleva `rows`, y `RowCount` de la exportación (y `RecordCount` del registro público de 31d) suma sus filas.
- **Nombre reservado.** Una plantilla con un archivo llamado `convenios` se rechaza con `ExportTemplateFileReserved`, como `correcciones`.

### Cómo llegan los `seq` y sus hashes al archivo

El escritor de 30e cambia en cuatro puntos, dentro de la misma lectura `SNAPSHOT`:

1. Después de leer las correcciones, lee los actos de los trabajadores de la población que tienen cadena en el corte, en páginas de 200, con el patrón de la exportación. Un acto de un trabajador que no pidió es `InvalidOperationException`. `AgreementsExportFile.Select` elige los de cada trabajador y los guarda en memoria con su sección y su zona.
2. Sus `seq` se suman a los de las correcciones (`recomputed`, antes `corrected`) y van a `ChainEvidenceRequest.ReferencedSeqs`. Integrity agrega el día UTC completo de cada uno a los tramos, y el escritor comprueba, como en 30e, que cada uno quedó en un tramo y no pasa del corte.
3. Al escribir `ledger/`, el escritor recalcula el `entryHash` de cada línea de esas cadenas, desde la génesis o desde la hoja del día base, y guarda los de los `seq` referenciados.
4. Después de `datos/correcciones.csv` escribe `datos/convenios.csv`. Cada fila escribe el hash que Integrity leyó con el acto, solo si es igual al recalculado de `ledger/`. Si no, o si falta, es `InvalidOperationException` y lo escrito no abre como ZIP.

Así, la aceptación de hace un año de una trabajadora queda en `ledger/` con su día completo y su base anclada (o desde la génesis), con su hash en la fila, y el verificador la recalcula hasta el corte.

`LEEME.txt` cambia en tres partes:

- **"Contenido":** `datos/` lleva también `convenios.csv`.
- **El paso 5 de "Cómo verificar":** cada `seq` de `datos/convenios.csv` está en un tramo de `ledger/{trabajador_id}.jsonl`, su `entry_hash` es el de esa entrada, y la entrada es de `type` `AgreementAccepted`, tiene por `source` el `acto_id` y su `body` dice la `version_convenio_id`, la `accion`, el `canal` y el `contenido_sha256` (en base64url) de la fila. El paso 5 se hace con `datos/correcciones.csv`, `datos/convenios.csv` y `ledger/`.
- **La sección nueva "Convenios de registro":** qué actos lleva cada sección, la fila `sin_convenio`, que `registrado_en` es la hora del servidor en la zona de referencia, que `contenido_sha256` es el del texto de la versión, y que el paquete no lleva el número de la versión, si después se publicó otra, ni la referencia que RH registró con un papel, porque la cadena no los registra.

### Los vectores dorados de 31b-2

`tramos.zip`, `sin-prueba.zip` y `segunda-razon-social.zip` (`tests/Jornada.Verifier.Tests/vectors/verify-v1/packages/`) los escribe el escritor real, así que ahora llevan `datos/convenios.csv`. El mundo dorado no tiene actos sobre el convenio: el archivo lleva una fila `sin_convenio` por trabajador. Se regeneraron con `JORNADA_WRITE_VECTORS=1` (la prueba de integración `TST_045` y luego `Jornada.Verifier.Tests` para `packages.json`):

| Vector | Bytes antes | Bytes ahora | Entradas antes | Entradas ahora |
|---|---:|---:|---:|---:|
| `tramos.zip` | 15036 | 15885 | 22 | 23 |
| `sin-prueba.zip` | 11971 | 12821 | 17 | 18 |
| `segunda-razon-social.zip` | 11747 | 12597 | 17 | 18 |

Los veredictos no cambian. Las guías de `docs/verificacion/` que citan los bytes de `tramos.zip` se actualizaron con los comandos corridos de nuevo sobre el vector nuevo: `como-verificar.md` (el SHA-256 del ZIP, `ee5e7748…3d66d82`, el del manifiesto, `8926b267…40b7295`, la línea `datos/convenios.csv: OK` y el paso 5), `jornada-manifest-v1.md` (4608 bytes) y `jornada-verify-report-v1.md` (`manifestSha256`). La nota de BLK-F1-031 (`blk-f1-031-verificador.md`, 31b-2) conserva los tamaños de entonces.

La siembra de E2E de 31f (#433, `tests/Jornada.E2E.Seed/Program.cs`) registra el código `7KD2-M9QX-4HTV` de `tramos.zip` en `plat.PublicVerificationRecord` con el `ManifestSha256` de su manifiesto, como lo haría el job de exportación. Al ganar `datos/convenios.csv`, el manifiesto cambia de `6ac017cc…afed0b625` a `8926b267…40b7295`, y la siembra lleva ahora el nuevo. Su `RecordCount` sigue en 6: son las filas de `datos/marcajes.csv`, como lo decidió 31f.

Este PR también corrige, en la nota de BLK-F1-031 §17, el MINOR 4919380664 de la segunda revisión de #433: las cifras de pruebas de 31f después de su corrección (200 nuevas, `VerifyPage.test.tsx` con 19, y 1,626 pruebas con Node 24 en CI).

### Pruebas

- **`Jornada.Modules.Reporting.Tests`:**
  - `AgreementsExportFileTests` (9 casos, 13 ejecuciones, nuevos):
    - las 12 columnas, únicas, sin `deviceId` ni `ipCommitment`, y solo `numero_trabajador` con defensa;
    - el último acto anterior al periodo y cada acto del periodo, por `seq`, ninguno más antiguo ni posterior;
    - un rechazo como último acto anterior lleva también la última aceptación anterior; solo rechazos, solo esos;
    - sin actos, o solo después del periodo: una fila `sin_convenio` con el trabajador y su número;
    - cada canal (`App`, `Web`, `Paper`, `Cct`, `InternalRegulation`) tal como lo registra la cadena, los hashes en hexadecimal en minúsculas y la hora con el desplazamiento de su zona;
    - la frontera del periodo por la fecha en la zona de referencia: las 05:30 UTC del primer día son las 23:30 del día anterior en Monterrey (anterior al periodo), las 05:30 UTC del día siguiente al último son las 23:30 del último (del periodo) y las 06:30 UTC, las 00:30 del día siguiente (fuera);
    - la zona y el número del acto, los de la relación y la adscripción a esa fecha (un trabajador que cambió de centro), la adscripción más antigua para un acto anterior a todas, y `America/Mexico_City` sin adscripción;
    - un acto de otro trabajador es `ArgumentException`;
    - el archivo con el escritor real: BOM, CR LF, un número `=1+1` con apóstrofo, un número con coma entrecomillado, y la lectura de vuelta sin mover columnas.
  - `AgreementsDouble` en `ExportSources`: el doble del contrato, que valida el límite de 200 y registra cada lectura.
  - `EvidencePackageContentTests`: "Contenido", el paso 5 con `convenios.csv` y la sección "Convenios de registro".
- **`AgreementEvidenceTests`** (3 casos, nuevos), sobre SQL Server real, con los actos encadenados con el cuerpo que escribe Compliance (`AnswerAgreementHandler.Body`):
  - los actos del patrón hasta el corte de cada cadena, con su entrada tal como la registra la cadena (`entryHash`, `recordedAt`, id, versión, acción, canal y hash del texto); ni los de otro patrón, ni los de Dora (con actos, pero fuera de la página), ni uno después del corte de su cadena aunque otra cadena de la página tenga un corte mayor (probado desde 30f-2, ver abajo); una página vacía no lee nada;
  - el tenant B, con un trabajador con el id de Ana y su propio acto, solo ve el suyo; sin tenant es `InvalidOperationException`; 201 trabajadores o un corte en `seq` 0 son `ArgumentException`;
  - una entrada reescrita por el dueño de la base (el disparador *append-only* desactivado en la instrucción: un `Declined` que dice `Accepted`) es `EvidenceIntegrityException` con su trabajador, `seq` y día, sin el id en el mensaje; un acto anterior se sigue leyendo; un cuerpo con un hash de 16 bytes también la lanza.
- **`EvidencePackageTests`** (2 casos nuevos), con la cadena real anclada por `AnchorDailyRootsJob`:
  - el paquete de D2 a D4 en Monterrey: Ana con v1 aceptada en la app y v2 rechazada en la web en D0 (antes del margen), un acto de otro patrón en D3, v2 aceptada en papel ante RH en D3, v3 rechazada en D4 y v3 aceptada en D7 (después del periodo); Beto con v1 en D0 y v2 en D1; Carla sin cadena. Las filas son Ana 1, 3, 9 y 12, Beto 3 y Carla `sin_convenio`. Los actos de D0 llevan el ledger de Ana a la génesis (`(1, 13, null)`) y el de Beto empieza en su `seq` 3 sobre la hoja de D0. Se verifica con `Jornada.Verifier` solo: el orden de las entradas, `rows` del manifiesto, `RowCount`, el paso 5 de `LEEME.txt` fila por fila contra la línea de `ledger/` (tipo, `source`, patrón, versión, acción, canal, hash del texto y `entry_hash` recalculado), nada de `deviceId` ni `ipCommitment` en el CSV, y un byte cambiado en `datos/convenios.csv` da `Sha256Mismatch` con su nombre;
  - un acto cuyo hash no es el que recalcula el ledger del paquete (un doble que envuelve el contrato real y cambia un byte) detiene el paquete con `InvalidOperationException`, y lo escrito no abre como ZIP.
  - Los casos existentes ahora esperan `datos/convenios.csv` después de `datos/correcciones.csv`, sus filas `sin_convenio` y `RowCount` con ellas (12 en el de 30d-1, `Entries` 20); el `RF_AUT_003_CA1` del job también altera `convenios.csv`; el caso del nombre reservado es una teoría con `correcciones` y `convenios`.
- **`StructureEndpointsTests`** (1 caso nuevo): por la API real, una trabajadora rechaza y luego acepta v1 en la web, y RH registra su aceptación de v2 en papel. `IAgreementEvidence` lee del host de la API los tres actos con los ids, versiones, acciones, canales y `seq` que guardan Compliance y la cadena.
- **`ExportGenerationTests`:** el paquete del job lleva las filas `sin_convenio` de sus dos trabajadores, leídas en una sola página de dos cadenas; `RowCount` y `RecordCount` son 8 (antes 6), y la medición de RNF-012 cuenta una fila más (la `sin_convenio` de su trabajador).
- **`HostsSmokeTests`:** `IAgreementEvidence` se resuelve en el host de trabajos.

### Comandos y evidencia

Sobre `deb2374` (rama `blk/f1-030-convenios-csv`), el 14-dic-2026:

```text
dotnet build Jornada.slnx -c Release -warnaserror                       0 advertencias, 0 errores
dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release  558 correctas (545 en main; +13 de AgreementsExportFileTests)
dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release 438 correctas
dotnet test --project tests/Jornada.ArchitectureTests -c Release        233 correctas
dotnet test --project tests/Jornada.Verifier.Tests -c Release           122 correctas (con los vectores regenerados)
dotnet test --project tests/Jornada.Verifier.Cli.Tests -c Release       178 correctas, 2 omitidas (permisos de Unix como root)
dotnet test --project tests/Jornada.Api.Tests -c Release \
  --filter-class Jornada.Api.Tests.HostsSmokeTests                      10 correctas
dotnet test --project tests/Jornada.IntegrationTests -c Release --filter-class …
  AgreementEvidenceTests                                                3 correctas (nuevas)
  EvidencePackageTests                                                  28 correctas (25 en main; +2 casos y +1 ejecución de la teoría del nombre reservado)
  ExportGenerationTests                                                 19 correctas
  IntegrityEvidenceTests                                                6 correctas
  StructureEndpointsTests (--filter-method: el caso nuevo y
    RF_AUT_006_CA1, que genera el paquete con el host real)             2 correctas
python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py \
  check-vectors tests/Jornada.Verifier.Tests/vectors/{v1,audit-v1,anchor-v1,package-v1,signature-v1,verify-v1,platform-anchor-v1}
                                                                        OK los siete
python3 tools/check_rf_tests.py                                         OK (TST-090, 25 RF)
python3 tools/check_sec_tests.py                                        OK (TST-093, 24 requisitos)
python3 tools/check_banned_packages.py                                  OK (276 archivos)
python3 tools/check_expand_contract.py --base origin/main --head HEAD   OK (0 migraciones)
python3 tools/check_conventional_commits.py --base origin/main --head HEAD \
  --pr-title "[BLK-F1-030] convenios.csv en el paquete probatorio (30f)"
                                                                        OK (1 commit)
dotnet format whitespace Jornada.slnx --verify-no-changes \
  --include <los 21 .cs tocados>                                        sin cambios
```

Después de fusionar `main` en `dde358f` (con 31f, #433) en la rama, con la siembra actualizada:

```text
dotnet build Jornada.slnx -c Release -warnaserror                       0 advertencias, 0 errores
pnpm --filter @jornada/web exec vitest run src/pages/verify             199 de 200 con Node 22; falla el caso de los bytes después del
                                                                        Deflate, como en 31f (con Node 24, el de CI, pasa)
```

No hay proyecto de pruebas unitarias de Integrity: su código se prueba en `Jornada.IntegrationTests` contra SQL Server real (`AgreementEvidenceTests`, `IntegrityEvidenceTests`).

**Mutaciones a mano**, cada una compilada y corrida sola y luego revertida (con el archivo tocado de nuevo para que MSBuild lo recompile):

| Mutación | Prueba | Resultado |
|---|---|---|
| M0: el escritor no escribe `datos/convenios.csv` | `The_package_has_the_acts_on_the_agreement_…` | Falla: después de `correcciones.csv` viene `anclajes/2027-03-01.json` |
| M1: los `seq` de los actos no van a `ReferencedSeqs` ni a la captura de hashes | la misma | Falla: `InvalidOperationException` "The hash of an act on the agreement is not the one the ledger of the package gives for its entry." |
| M2: sin la regla del rechazo (la última aceptación anterior) | `When_the_last_act_before_the_period_is_a_decline_…` y la del paquete | Fallan las dos: falta la fila de la aceptación (`seq` 4 en la unitaria, `seq` 1 de Ana en el paquete) |
| M3: la consulta sin el filtro `EmployerId == employer` | `The_acts_on_the_agreement_of_the_employer_come_up_to_the_cut_…` y la del paquete | Fallan las dos: la comprobación de cada entrada contra el patrón pedido lanza `EvidenceIntegrityException` por el acto del otro patrón (`seq` 5 y 8) |
| M4: el escritor no compara el hash del acto con el recalculado de `ledger/` | `An_act_whose_hash_is_not_the_one_the_ledger_of_the_package_recomputes_stops_the_package` | Falla: "should throw `InvalidOperationException` but did not"; la del paquete sigue correcta |

### Corrección de la revisión de #435 (30f-2)

**MINOR 4919974476: el corte de cada cadena no se probaba.** La aserción "un acto después del corte de su cadena no se da, aunque otra cadena de la página tenga un corte mayor" pedía a Ana cortada en 3 con Beto en su cabeza, pero Beto tenía una sola entrada: su corte (1) era menor que el de Ana. La consulta filtra por el `seq` máximo de la página (`entry.Seq <= last`, aquí 3), así que el acto 6 de Ana no salía de SQL y el filtro en memoria de cada cadena (`rows.Where(row => row.Seq <= chains[row.EmployeeId].LastSeq)`) no se ejercía. En el tenant A ninguna cadena, salvo la de Ana, pasaba del `seq` 1. Solo cambia `AgreementEvidenceTests`; el código no cambia.

- **El mundo:** Beto suma cuatro marcajes (D2 y D3) y, como su `seq` 6, v2 aceptada en la app (D3) sobre E1. Ana y Beto tienen un acto en el `seq` 6. Ninguna otra clase usa este mundo.
- **Las aserciones del corte**, las dos con 6 como `seq` máximo de la página:
  - Ana cortada en 3 y Beto en su cabeza: `(Ana, 2)`, `(Ana, 3)`, `(Beto, 1)`, `(Beto, 6)`. El 6 de Ana no llega y el de Beto sí;
  - nueva, al revés: Ana en su cabeza y Beto cortado en 5: `(Ana, 2)`, `(Ana, 3)`, `(Ana, 6)`, `(Beto, 1)`.
- **Lo que el mundo obliga a cambiar:** la página completa de E1 lleva también `(Beto, 6)`, y cada acto se compara con el recibo y el acto de su propia cadena (antes, Beto siempre con su `seq` 1). El cuerpo malformado de la tercera prueba es ahora el `seq` 7 de Beto (antes 2). Las demás aserciones no cambian.
- **Mutación a mano** (`rows.Where(...)` → `rows` en `AgreementEvidence.cs`, compilada, corrida y revertida):
  - con la prueba de 30f: pasan las 3 de `AgreementEvidenceTests`. Es el hueco del hallazgo;
  - con esta prueba: falla `The_acts_on_the_agreement_of_the_employer_come_up_to_the_cut_of_each_chain_with_their_entry_as_the_chain_records_it` en la aserción de Ana cortada en 3: "should be `[(…a1, 2), (…a1, 3), (…a2, 1), (…a2, 6)]` but was `[(…a1, 2), (…a1, 3), (…a1, 6), (…a2, 1), (…a2, 6)]`";
  - con solo la aserción al revés: falla la misma prueba, con `(…a2, 6)` de más.

Sobre `main` en `4ed054c` con este cambio (rama `blk/f1-030-corte-por-cadena`), el 14-dic-2026:

```text
dotnet build Jornada.slnx -c Release -warnaserror                       0 advertencias, 0 errores
dotnet test --project tests/Jornada.IntegrationTests -c Release --filter …
  "FullyQualifiedName~AgreementEvidenceTests"                           3 correctas
  "FullyQualifiedName~EvidencePackageTests|FullyQualifiedName~ExportGenerationTests"
                                                                        47 correctas (28 + 19, como en 30f; no usan este mundo)
python3 tools/check_rf_tests.py                                         OK (TST-090, 25 RF)
python3 tools/check_sec_tests.py                                        OK (TST-093, 24 requisitos)
python3 tools/check_banned_packages.py                                  OK (276 archivos)
python3 tools/check_expand_contract.py --base origin/main --head HEAD   OK (0 migraciones)
python3 tools/check_conventional_commits.py --base origin/main --head HEAD \
  --pr-title "[BLK-F1-030] El corte de cada cadena en la prueba de los actos (30f-2)"
                                                                        OK (1 commit)
dotnet format whitespace Jornada.slnx --verify-no-changes \
  --include tests/Jornada.IntegrationTests/AgreementEvidenceTests.cs    sin cambios
```

### Lo que queda

- **TST-040 y RF-AUT-003 no se acreditan aquí.** Ninguna prueba lleva `TST_040` ni `RF_…_CA…` en el nombre (solo el rasgo `TST-040`), y `tools/gates/implemented-rf.txt` e `implemented-sec.txt` no cambian: es de 30g.
- **El número de la versión y `convenios/{id}-v{n}.pdf`.** La cadena no lleva el número de la versión, y el PDF espera además la revisión de QuestPDF (29h). Ver las preguntas abajo.
- **Si al cierre del periodo había una versión posterior sin aceptar** (`PendingReacceptance`, `NewerVersionPending`): la cadena registra los actos, no las publicaciones.
- **La referencia que RH registra con un papel** (texto libre) queda solo en Compliance.
- **Un índice `(TenantId, EntryType, EmployeeId)`**, si la medición de RNF-012 lo pide (hoy no hay migración).
- **Los invariantes nuevos del paquete** (un acto de un trabajador que no se pidió, un hash de un acto que no es el que recalcula `ledger/`) son `InvalidOperationException`, como los de 30e, y el job los reintenta tres veces antes de fallar. El tipo propio que propone §7 los cubriría también.

### `SUPUESTO:` de esta parte

Cada uno lleva su `PREGUNTA ABIERTA` en el PR.

- **La fuente es la cadena del trabajador**, no `Compliance.Contracts`: 05 §3.4 solo deja a Reporting la parte `Retention`, y la entrada `AgreementAccepted` tiene todo lo que nombra REP-028 salvo el número de la versión (versión por su id, hash del texto, fecha, canal y `entryHash`). `PREGUNTA ABIERTA`: ¿confirmas la cadena como fuente, o prefieres un PR de documentación que deje a Reporting leer las consultas del convenio de Compliance (el número de la versión, la referencia de RH y las versiones posteriores)?
- **La "versión" de REP-028 es el id de la versión** (`version_convenio_id`) con el SHA-256 de su texto (`contenido_sha256`), sin el número. `PREGUNTA ABIERTA`: ¿basta, o el número es requisito? Si lo es, se puede leer de Compliance (con la pregunta de arriba) o agregarlo al cuerpo de `AgreementAccepted` (un cambio de 06 que solo tendrían los actos nuevos).
- **El archivo no dice si al cierre del periodo había una versión posterior sin aceptar.** `PREGUNTA ABIERTA`: ¿debe decirlo (por ejemplo, con una columna de estado al fin del periodo), aunque eso exija leer las publicaciones de Compliance?
- **Qué actos entran (minimización, PRV-035):** el último acto anterior al periodo; la última aceptación anterior cuando ese acto es un rechazo (la regla del rechazo no estaba en el encargo: sin ella, el archivo de quien aceptó v1 y rechazó v2 no diría bajo qué versión empezó el periodo); cada acto del periodo hasta el corte; ninguno posterior al periodo, aunque sea anterior al corte. `PREGUNTA ABIERTA`: ¿confirmas esta selección, o la autoridad debe ver toda la historia de actos hasta el corte?
- **La fila `sin_convenio`.** Un trabajador sin ningún acto antes del fin del periodo lleva una fila con su id y su número, sin zona. Quien solo rechazó lleva sus rechazos, sin esa fila: el rechazo ya dice que no aceptó. `PREGUNTA ABIERTA`: ¿están bien los nombres de las secciones (`anterior_al_periodo`, `en_el_periodo`, `sin_convenio`) y que un trabajador que solo rechazó no lleve también `sin_convenio`?
- **La zona y el número de un acto** son los del trabajador en la fecha del acto: la adscripción que la exportación ve y que había empezado en esa fecha (la más antigua si el acto es anterior a todas; `America/Mexico_City` sin adscripción), y la relación de esa fecha. La exportación solo ve las relaciones que tocan el periodo y las adscripciones que lo tocan, así que un acto de hace un año toma la adscripción más antigua que ve; su número es el de la relación que lo cubre (la última, si ninguna). `PREGUNTA ABIERTA`: ¿aceptable, o la zona de un acto anterior al periodo debe ser siempre la de la adscripción vigente al inicio del periodo?
- **Solo los actos del patrón de la exportación** (el `employerId` de la entrada); un acto del mismo trabajador sobre el convenio de otro patrón no tiene fila ni se referencia (su entrada solo viaja en `ledger/` si cae en los días del paquete, como cualquier otra).
- **`RowCount` y `RecordCount` suman las filas de `convenios.csv`**, como las de `correcciones.csv`: el registro público (31d) muestra ese número en `/verify`. `PREGUNTA ABIERTA`: ¿debe ese número contar solo los archivos de la plantilla?
- **Sin `deviceId` ni `ipCommitment`** en el CSV (decisión del encargo, minimización); siguen en `ledger/`.
- **Los códigos sin traducir, los hashes en hexadecimal, el separador `,` y el archivo escrito siempre**, como `correcciones.csv`.
- **El nombre reservado `convenios`**, con el código `ExportTemplateFileReserved` de 30e.
- **Sin índice nuevo** (ver arriba).

### Cambios a documentos normativos que se proponen (no se tocan en este PR)

- **04 REP-028:** describir las columnas y las secciones de `datos/convenios.csv` como §7 lo hizo para `correcciones.csv`, y decir que la "versión" es el id de la versión con el hash de su texto (o el número, según la respuesta).
- **05 §5.7:** que `convenios.csv` referencia entradas `AgreementAccepted` que viajan en `ledger/` aunque caigan fuera del periodo, como las de las correcciones.
- **05 §3.4:** solo si el dueño prefiere leer el convenio de Compliance (primera pregunta).
