# BLK-F1-030 — Paquete probatorio para la autoridad

> **Estado (11-dic-2026):** 30a-1 (§1, [#351](https://github.com/Eduard0corona/ChecadorDigital/pull/351)), 30a-2 (§2, [#352](https://github.com/Eduard0corona/ChecadorDigital/pull/352)) y 30b (§3, [#353](https://github.com/Eduard0corona/ChecadorDigital/pull/353)) fusionadas; 30c (§4) en su PR.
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
> - **Fuente de `convenios.csv`.** 05 §3.4 solo deja a Reporting la parte `Retention` de `Compliance.Contracts`. Hay dos caminos: leer las aceptaciones de la cadena del trabajador (la aceptación tiene su entrada; desde 30c, Reporting llega a Integrity solo por los puertos `Ledger` y `Evidence`, ver §4) o proponer en un PR de documentación que Reporting consuma las consultas del convenio. Se decide en 30f.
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
