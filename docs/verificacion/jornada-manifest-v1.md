# `jornada-manifest/v1`: el manifiesto del paquete

> **Estado:** versión 1 **pendiente de aprobación del dueño** ([ADR-IMP-010](../adr/ADR-IMP-010-forma-del-paquete-probatorio.md), Propuesto). Antes de la primera exportación en producción se puede cambiar sin migrar nada; después, un cambio incompatible es `v:2`.

`manifest.json` describe el paquete probatorio: para quién y por qué se generó, qué parte de cada cadena trae, el corte y **el SHA-256 de cada archivo**. Es lo que firma `manifest.jws` ([`jornada-signature/v1`](jornada-signature-v1.md)), así que la firma cubre, a través de los hashes, cada byte del paquete.

## 1. Forma

Los bytes canónicos ([JCS restringido](jornada-ledger-v1.md#1-forma-canónica-jcs-restringido)) de un objeto con **exactamente** estas claves, sin salto de línea final. Ids en UUID en minúsculas, hashes en 64 dígitos hex en minúsculas, días `yyyy-MM-dd`, instantes en UTC con milisegundos.

| Clave | Forma |
|---|---|
| `v` | `1` |
| `kind` | `"AuthorityExport"` |
| `folio` | el id de la exportación |
| `verificationCode` | 12 caracteres de base32 de Crockford en tres grupos: `^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){2}$`. Al azar, no derivado del contenido |
| `tenant` | id |
| `employer` | `{"id","legalName","rfc","registrations"}`: `legalName` de 1 a 254 unidades UTF-16; `rfc` `^[A-ZÑ&]{3,4}[0-9]{6}[A-Z0-9]{3}$`; `registrations` registros patronales `^[A-Z0-9][0-9]{10}$`, ordenados, vacía si no hay |
| `scope` | `{"from","to","workSites","employees"}`: el periodo, los centros (vacía es toda la razón social) y los trabajadores (`null` es todos; nunca vacía) |
| `reason` | `{"code","reference"}`: `code` `^[A-Za-z]{1,32}$`; `reference` de 1 a 500 unidades UTF-16 |
| `sensitive` | `{"coordinates","selfies"}`, booleanos |
| `template` | `{"code","version","path"}`: `code` `^[A-Za-z0-9][A-Za-z0-9-]{0,63}$`, `version` de 1 a 2³¹−1, `path` una ruta del paquete que está en `files` |
| `ruleSetVersions` | ASCII imprimible sin espacios, de 1 a 32 caracteres, ordenadas |
| `generatedAt` | cuándo se generó |
| `generatedBy` | id del usuario que lo pidió |
| `generator` | `^[!-~]{1,48}$`, como el de `anchor.json` |
| `cutoff` | `{"basis":"ChainHeadSeq","takenAt","chains":[{"employee","entryHash","seq"}]}`: el `seq` y el hash de cada cadena al empezar; `seq` 0 es un trabajador sin entradas |
| `ledger` | `[{"employee","segments":[{"fromSeq","toSeq","baseDate"}]}]`: los tramos de cada cadena que trae `ledger/{trabajador}.jsonl` |
| `anchors` | `{"from","to"}`, el rango contiguo de `anclajes/{fecha}.json`, o `null` |
| `files` | `[{"path","sha256","bytes","rows"}]`: cada archivo del paquete salvo `manifest.json` y `manifest.jws`. `rows` son las filas de datos de un `.csv` o las líneas de un `.jsonl`, y `null` en los demás |

Los enteros (`seq`, `fromSeq`, `toSeq`, `bytes`, `rows`) llegan hasta 2⁵³−1.

**Tramos.** Un tramo cubre días UTC completos. `baseDate` es el día anterior con entradas del trabajador: su prueba va en el paquete y su hoja es la entrada `fromSeq − 1`. `baseDate` es `null` solo si `fromSeq` es 1 (la génesis). Ningún `toSeq` pasa del `seq` del corte.

**Orden.** `registrations`, `ruleSetVersions` y `files` (por `path`) en orden ordinal; `workSites`, `employees`, `chains` y `ledger` por el texto del id; `segments` por `fromSeq`, sin traslaparse. Ninguna lista repite un valor.

**Rutas.** `^[A-Za-z0-9][A-Za-z0-9._-]*(/[A-Za-z0-9][A-Za-z0-9._-]*)*$`, hasta 200 caracteres: sin `..`, sin `\`, sin ruta absoluta y solo ASCII. Dos rutas no pueden ser iguales sin distinguir mayúsculas ASCII (`LEEME.txt` y `leeme.txt`), y ninguna es `manifest.json` ni `manifest.jws` en ninguna combinación de mayúsculas. Las del paquete: `LEEME.txt`, `datos/…`, `ledger/{trabajador}.jsonl`, `pruebas/{fecha}/{trabajador}.json`, `anclajes/{fecha}.json` y `plantilla/…`.

## 2. Leer y comparar

El lector da el veredicto por fases, sobre todo el manifiesto, así que dos implementaciones que lo recorren en otro orden dan la misma categoría:

1. `NotCanonical`: los bytes no son su forma canónica.
2. `Malformed`: algún valor fuera de su forma.
3. `NotSorted`: alguna lista fuera de orden o con repetidos.
4. `Inconsistent`: valores que no concuerdan: `from` después de `to` (en `scope` o en `anchors`), una cadena de `ledger` sin su corte, un tramo que termina antes de empezar o que pasa del corte, `baseDate` presente en un tramo desde la génesis o ausente en otro, y `rows` presente en un archivo que no es `.csv` ni `.jsonl` o ausente en uno que lo es.

Después, cada archivo se compara con su entrada de `files`, en orden ordinal de la unión de las rutas: `MissingFile` (listado y ausente), `ExtraFile` (presente y no listado, o presente dos veces), `SizeMismatch` y `Sha256Mismatch`. Las rutas se comparan exactas. Esto es el paso 1 del reporte ([`jornada-verify-report/v1`](jornada-verify-report-v1.md)), y se puede hacer a mano con `sha256sum` ([`como-verificar.md`](como-verificar.md#c-a-mano)).

## 3. Ejemplo resuelto

El manifiesto `minimal` de [`vectors/package-v1/manifest.json`](../../tests/Jornada.Verifier.Tests/vectors/package-v1/manifest.json), 1035 bytes:

```json
{"anchors":null,"cutoff":{"basis":"ChainHeadSeq","chains":[],"takenAt":"2027-07-01T00:00:00.000Z"},"employer":{"id":"0193c1c5-0000-7000-8000-000000000001","legalName":"B","registrations":[],"rfc":"XAXX010101000"},"files":[{"bytes":1,"path":"LEEME.txt","rows":null,"sha256":"6e340b9cffb37a989ca544e6bb780a2c78901d3fb33738768511a30617afa01d"},{"bytes":0,"path":"plantilla/stps-2027-v3.json","rows":null,"sha256":"e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"}],"folio":"0193f300-0000-7000-8000-000000000031","generatedAt":"2027-07-01T00:00:00.000Z","generatedBy":"0193c1e0-0001-7000-8000-000000000001","generator":"J","kind":"AuthorityExport","ledger":[],"reason":{"code":"Other","reference":"-"},"ruleSetVersions":[],"scope":{"employees":null,"from":"2027-01-01","to":"2027-06-30","workSites":[]},"sensitive":{"coordinates":true,"selfies":true},"template":{"code":"STPS-2027","path":"plantilla/stps-2027-v3.json","version":3},"tenant":"0193c1c4-1111-7000-8000-000000000001","v":1,"verificationCode":"0000-0000-0000"}
```

- Sus claves van en orden ordinal, sin espacios, y `files` va ordenado por `path` (`LEEME.txt` antes que `plantilla/…`: las mayúsculas van antes).
- `LEEME.txt` es un solo byte `0x00`: su SHA-256 es `6e340b9c…a01d`. La plantilla está vacía: `e3b0c442…b855`, el SHA-256 de cero bytes.
- El SHA-256 de los 1035 bytes es `c64bb50b0d41b75b62f1f2df5dbcbc606cd9edd8eb084af9957be865b5dccbde`. Es lo que el reporte llama `manifestSha256`; la firma de este manifiesto está en el ejemplo de [`jornada-signature/v1`](jornada-signature-v1.md#3-ejemplo-resuelto).

Un manifiesto real, el del paquete dorado `tramos.zip`, tiene 4480 bytes y SHA-256 `6ac017ccd885f4c5b985ad6f097b35c0e869ce3a2a101bc7b756f48afed0b625`; por ejemplo, su entrada `{"bytes":2265,"path":"datos/marcajes.csv","rows":6,"sha256":"490914538e100dd1b8a01e3055b2a0bc16f82c32e6a7a33d2b5a01d4858e639f"}`.

## Vectores

- [`vectors/package-v1/manifest.json`](../../tests/Jornada.Verifier.Tests/vectors/package-v1/manifest.json): 5 manifiestos válidos (completo, mínimo, en sus límites, orden ordinal, trabajadores elegidos) y 138 casos con su fase.
- [`vectors/package-v1/files.json`](../../tests/Jornada.Verifier.Tests/vectors/package-v1/files.json): un paquete de 10 archivos y 25 alteraciones con su primera falla, y 11 archivos `ledger/*.jsonl`.
- Los paquetes dorados del escritor real: [`vectors/verify-v1/packages/`](../../tests/Jornada.Verifier.Tests/vectors/verify-v1/packages/).

`python3 -I jornada_ledger_ref.py check-vectors vectors/package-v1` los recalcula.

## Implementaciones y decisiones

- C#: [`ManifestV1.cs`](../../src/Tools/Jornada.Verifier/ManifestV1.cs) y [`PackageV1.cs`](../../src/Tools/Jornada.Verifier/PackageV1.cs).
- Python: [`jornada_ledger_ref.py`](../../tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py).
- Decisión: [ADR-IMP-010](../adr/ADR-IMP-010-forma-del-paquete-probatorio.md), puntos 4 a 11; 05 §5.7 y 04 REP-028.
