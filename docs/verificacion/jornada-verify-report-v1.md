# `jornada-verify-report/v1`: el reporte de la verificación

> **Estado:** versión 1 **pendiente de aprobación del dueño** ([ADR-IMP-012](../adr/ADR-IMP-012-reporte-de-verificacion.md), Propuesto), y **todavía abierta**: el paso 6 (BLK-F1-031 parte 31c-2) le agregará hallazgos. Se congela con la primera versión publicada de la CLI; después, un cambio incompatible es `v2`.

`jornada-verify --json` y `python3 -I jornada_ledger_ref.py verify` escriben el resultado de verificar un paquete como un solo objeto JSON canónico, más un `\n`. No lleva la hora ni rutas locales: el mismo paquete con las mismas llaves da los mismos bytes en cualquier máquina. Las dos implementaciones dan exactamente los mismos bytes **salvo el valor de `tool`**.

## 1. Forma

Los bytes canónicos ([JCS restringido](jornada-ledger-v1.md#1-forma-canónica-jcs-restringido)) de un objeto con estas claves:

| Clave | Qué es |
|---|---|
| `spec` | `"jornada-verify-report/v1"` |
| `tool` | quién escribió el reporte, ASCII imprimible sin espacios de 1 a 128 caracteres: `jornada-verify/{versión}` (la CLI), `jornada_ledger_ref.py` (Python), `Jornada.Verifier/{versión}` (la biblioteca) o `jornada-verify-vectors` (los vectores) |
| `package` | `{"folio","kid","manifestSha256","verificationCode"}`, cada uno `null` si no se pudo leer. `manifestSha256` es el SHA-256 de los bytes de `manifest.json`, sean lo que sean, si el paquete tiene exactamente una entrada con ese nombre |
| `steps` | siempre los seis pasos, en orden (sección 2) |
| `verdict` | `Intact`, `Mismatch` o `Incomplete` |
| `firstBreak` | el primer hallazgo del primer paso que falló, con su `step`, o `null` |
| `chainBreak` | la ruptura de una cadena del paso 3 (con `employee`, `seq` y `fromSeq`), aunque el paso 1 falle antes; si no hay, el primer hallazgo del paso 3, o el del paso 4; si no, `null` |
| `anchorStart` | `{"date","prevAnchorSha256"}`: el primer día de anclajes del paquete y el enlace con el día anterior que el paso 5 **acepta sin comprobarlo** (sin red, nada en el paquete lo prueba). `null` si no hay rango |

Cada paso es `{"step","name","status","reason","findings","omitted"}`:

- `step` de 1 a 6 y `name`: `files`, `signature`, `chains`, `proofs`, `anchors`, `data`.
- `status`: `passed`, `failed` (tiene hallazgos) o `notEvaluated` (le falta su insumo).
- `reason`: con `notEvaluated`, `NoKeys`, `NoManifest`, `UnsupportedVersion`, `NotImplemented` o `NoAnchors`; si no, `null`.
- `findings`: hasta 1000 hallazgos `{"code","path"}`, ordenados por ruta (unidades UTF-16) y código; `omitted` cuenta los demás. `RowsMismatch` agrega `expected` y `actual`; una ruptura de cadena agrega `employee`, `seq` y `fromSeq` (la entrada cambiada es una de `fromSeq…seq`).

## 2. Los seis pasos

| Paso | `name` | Qué revisa | Algunos códigos |
|---|---|---|---|
| 1 | `files` | Cada archivo contra `manifest.json` ([`jornada-manifest/v1`](jornada-manifest-v1.md)); entradas repetidas o que solo difieren en mayúsculas; las referencias del manifiesto | `MissingManifest`, `ManifestNotCanonical`, `MissingFile`, `ExtraFile`, `SizeMismatch`, `Sha256Mismatch`, `DuplicateEntry`, `CaseCollision`, `RowsMismatch` |
| 2 | `signature` | `manifest.jws` contra `manifest.json` con las llaves dadas ([`jornada-signature/v1`](jornada-signature-v1.md)) | `MissingSignature`, `MalformedJws`, `UnknownKid`, `BadSignature` |
| 3 | `chains` | Cada tramo de cada cadena de `ledger/` desde la génesis o la hoja de su día base, contra la hoja de cada prueba y el corte ([`jornada-ledger/v1`](jornada-ledger-v1.md)) | `MissingBase`, `BaseNotLeaf`, `MissingEntries`, `MalformedEntry`, `WrongChain`, `SeqMismatch`, `LeafMismatch`, `CutoffMismatch`, `ExtraEntries` |
| 4 | `proofs` | Cada prueba contra el anclaje de su día ([`jornada-proof/v1`](jornada-proof-v1.md)) | `MissingAnchor`, `WrongEmployee`, `AnchorSha256Mismatch`, `LeafPathMismatch`, `TenantPathMismatch` |
| 5 | `anchors` | La cadena de anclajes del rango ([`jornada-anchor/v1`](jornada-anchor-v1.md)), desde `anchorStart` | `DayGap`, `PrevAnchorMismatch`, `TenantRootMismatch` |
| 6 | `data` | Los datos de `datos/` contra las entradas | Aún no existe: siempre `notEvaluated` con `NotImplemented` |

Todos los pasos corren aunque uno falle. Los pasos 3 a 5 leen lo que trae el paquete, coincida o no con el manifiesto, así que un archivo cambiado y no firmado de nuevo da `Sha256Mismatch` en el paso 1 y, en `chainBreak`, el trabajador y el `seq` de la cadena rota. La lista completa de códigos y su orden está en el ADR, puntos 4 a 9.

## 3. Veredicto y código de salida

| Código | `verdict` | Significado |
|---|---|---|
| 0 | `Intact` | Los seis pasos pasaron |
| 1 | `Mismatch` | Al menos un paso falló. También 1, **sin reporte**, si el archivo no es un ZIP que se pueda leer |
| 2 | — | Uso: argumentos inválidos, un JWKS o un paquete que no existe o no se puede leer, o una tubería en lugar de un archivo. No hay reporte |
| 3 | `Incomplete` | Ningún paso falló, pero alguno quedó sin evaluar (`NoKeys`, `NoManifest`, `UnsupportedVersion`, `NotImplemented`, `NoAnchors`) |

Gana el peor: `Mismatch` sobre `Incomplete` sobre `Intact`. Mientras el paso 6 sea `NotImplemented`, **un paquete íntegro da 3, nunca 0**: un verificador de integridad no da "íntegro" a lo que no revisó.

## 4. Ejemplo resuelto

El paquete dorado `tramos.zip` íntegro, verificado con el JWKS de prueba ([`vectors/verify-v1/packages.json`](../../tests/Jornada.Verifier.Tests/vectors/verify-v1/packages.json), caso "tramos: intact, with the published keys"), código 3:

```json
{"anchorStart":{"date":"2027-03-01","prevAnchorSha256":"8cfe852e23f436e70b7c01846b32b4375f0da3f28705f439cf5f30e88625baba"},"chainBreak":null,"firstBreak":null,"package":{"folio":"0199e000-0000-7000-8000-0000000e0d01","kid":"export-signing-v1","manifestSha256":"6ac017ccd885f4c5b985ad6f097b35c0e869ce3a2a101bc7b756f48afed0b625","verificationCode":"7KD2-M9QX-4HTV"},"spec":"jornada-verify-report/v1","steps":[{"findings":[],"name":"files","omitted":0,"reason":null,"status":"passed","step":1},{"findings":[],"name":"signature","omitted":0,"reason":null,"status":"passed","step":2},{"findings":[],"name":"chains","omitted":0,"reason":null,"status":"passed","step":3},{"findings":[],"name":"proofs","omitted":0,"reason":null,"status":"passed","step":4},{"findings":[],"name":"anchors","omitted":0,"reason":null,"status":"passed","step":5},{"findings":[],"name":"data","omitted":0,"reason":"NotImplemented","status":"notEvaluated","step":6}],"tool":"jornada-verify-vectors","verdict":"Incomplete"}
```

Son 992 bytes, con el `tool` de los vectores. `jornada-verify --json` da el mismo reporte con `"tool":"jornada-verify/1.0.0"`: 990 bytes, más el `\n`, y el verificador Python con `"tool":"jornada_ledger_ref.py"`. Con un byte cambiado en `datos/marcajes.csv`, el paso 1 da `failed` con `{"code":"Sha256Mismatch","path":"datos/marcajes.csv"}`, `firstBreak` es `{"code":"Sha256Mismatch","path":"datos/marcajes.csv","step":1}`, el veredicto es `Mismatch` y el código 1.

## 5. Cómo se lee el paquete

- Un ZIP se lee con un lector propio, con las mismas reglas en C# y en Python (ADR-IMP-012 punto 14): solo Stored o Deflate, sin cifrado, con el CRC-32 revisado, nombres en UTF-8 con su marca o en cp437. Un archivo que rompe las reglas del ZIP no es un paquete (1, sin reporte); una entrada que las rompe es `UnreadableEntry`.
- Una carpeta se lee con todos sus archivos, también los ocultos; un enlace simbólico nunca se sigue.
- Cada entrada se lee una vez, hasta 256 MiB en memoria; una más grande es `TooLarge`.
- El JWKS nunca sale del paquete: `--jwks`, o el que trae la herramienta (hoy vacío, así que el paso 2 queda `NoKeys`).

## Vectores

- [`vectors/verify-v1/verify.json`](../../tests/Jornada.Verifier.Tests/vectors/verify-v1/verify.json): un paquete coherente y 95 casos con su código de salida y los bytes exactos de su reporte.
- [`vectors/verify-v1/packages.json`](../../tests/Jornada.Verifier.Tests/vectors/verify-v1/packages.json) y [`vectors/verify-v1/packages/`](../../tests/Jornada.Verifier.Tests/vectors/verify-v1/packages/): tres paquetes que escribe el escritor real (`tramos.zip`, `sin-prueba.zip`, `segunda-razon-social.zip`) y 21 casos sobre ellos.

En los vectores `tool` es `jornada-verify-vectors`. `python3 -I jornada_ledger_ref.py check-vectors vectors/verify-v1` los recalcula.

## Implementaciones y decisiones

- C#: [`PackageVerifierV1.cs`](../../src/Tools/Jornada.Verifier/PackageVerifierV1.cs), [`VerifyReportV1.cs`](../../src/Tools/Jornada.Verifier/VerifyReportV1.cs), [`PackageZip.cs`](../../src/Tools/Jornada.Verifier/PackageZip.cs) y la CLI en [`src/Tools/Jornada.Verifier.Cli/`](../../src/Tools/Jornada.Verifier.Cli/).
- Python: `verify_package` y el comando `verify` de [`jornada_ledger_ref.py`](../../tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py).
- Decisión: [ADR-IMP-012](../adr/ADR-IMP-012-reporte-de-verificacion.md); 05 §5.7.
