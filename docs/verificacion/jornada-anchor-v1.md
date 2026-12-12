# `jornada-anchor/v1`: el anclaje diario

> **Estado:** versión 1 **pendiente de aprobación del dueño** ([ADR-IMP-009](../adr/ADR-IMP-009-forma-del-anclaje-diario.md), Propuesto). Antes del primer `anchor.json` en producción se puede cambiar sin migrar nada; después, un cambio incompatible es `v:2`.

Cada día UTC, la plataforma resume las cadenas de un tenant en un documento, `anchor.json`, y lo guarda en almacenamiento inmutable (WORM). El documento compromete la última entrada del día de cada trabajador con actividad (por razón social) y la cabeza de la bitácora, y se encadena con el del día anterior. En el paquete probatorio va como `anclajes/{fecha}.json`.

## 1. Árboles de Merkle (RFC 6962 §2.1)

- **Hoja:** `SHA-256(0x00 ‖ datos)`.
- **Nodo:** `SHA-256(0x01 ‖ izquierdo ‖ derecho)`, con los dos hashes como 32 bytes.
- **Raíz de n hojas** (MTH): con k la mayor potencia de 2 menor que n, `SHA-256(0x01 ‖ MTH(primeras k) ‖ MTH(las demás))`. Una hoja sola es su propia raíz; el árbol vacío es `SHA-256("")` = `e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855`.
- **Camino de auditoría** (PATH) y su verificación: RFC 6962 §2.1.1 y RFC 9162 §2.1.3.2, con índices desde 0.

Con las hojas de referencia de Certificate Transparency ([`vectors/anchor-v1/merkle.json`](../../tests/Jornada.Verifier.Tests/vectors/anchor-v1/merkle.json)): la hoja vacía da `6e340b9cffb37a989ca544e6bb780a2c78901d3fb33738768511a30617afa01d` (`SHA-256(0x00)`), las dos primeras (vacía y `00`) dan `fac54203e7cc696cf0dfcb42c92a1d9dbaf70ad9e621f4bd8d98662f00e3c125`, y las 8 dan la raíz publicada, `5dc9da79a70659a9ad559cb701ded9a2ab9d823aad2f4960cfe370eff4604328`.

## 2. Árbol de cada razón social

- Una hoja por trabajador con entradas ese día bajo esa razón social. Sus datos son la forma canónica de `{"employee","entryHash","seq"}`: la **última** entrada del día UTC (por `recordedAt`) de ese trabajador bajo esa razón social.
- Las hojas van ordenadas por el texto del id del trabajador (UUID en minúsculas, orden ordinal), nunca por el orden de una columna de la base.
- **Archivo de hojas:** la forma canónica de cada hoja, en ese orden, cada una terminada en `\n`. `leavesSha256` es el SHA-256 de esos bytes sin comprimir. No va en el paquete: la plataforma lo guarda junto al documento.

## 3. Árbol del tenant

Sus hojas son, en este orden:

1. una por razón social con actividad, con los datos `JCS({"employer","leafCount","root"})`, en el orden de `employers` (por el texto del id);
2. al final, la cabeza de la bitácora, con los datos `JCS({"entryHash","seq"})`. Sin entradas en la bitácora, la cabeza es `seq` 0 con la génesis de [`jornada-audit/v1`](jornada-audit-v1.md).

Su raíz es `tenantRoot`. Siempre tiene al menos una hoja (la cabeza), así que la raíz de un día sin actividad es el hash de esa hoja, nunca `SHA-256("")`.

## 4. El documento `anchor.json`

Los bytes canónicos de un objeto con **exactamente** estas claves, sin salto de línea final:

| Clave | Forma |
|---|---|
| `v` | `1` |
| `tenant` | UUID en minúsculas |
| `date` | el día UTC, `yyyy-MM-dd` |
| `basis` | `"UTC"` |
| `prevAnchorSha256` | SHA-256 de los bytes del documento del día anterior; el del primer día es la génesis |
| `employers` | `[{"employer","leafCount","root"}]`, ordenado por `employer` y sin repetir; `leafCount` de 1 a 2³¹−1. Vacío si nadie tuvo actividad |
| `audit` | `{"entryHash","seq"}`, la cabeza de la bitácora |
| `tenantRoot` | la raíz del árbol del tenant |
| `generatedAt` | instante en UTC con milisegundos |
| `generator` | ASCII imprimible sin espacios, `^[!-~]{1,48}$` |

Todo hash va en 64 dígitos hex en minúsculas. **Génesis del tenant:** `SHA-256(UTF-8("jornada-anchor/v1|genesis|" + tenant))`. `anchorSha256` es el SHA-256 de los bytes del documento.

## 5. Ejemplo resuelto

El 17 de enero de 2027 del tenant `0193c1c4-1111-7000-8000-000000000001` ([`vectors/anchor-v1/chain.json`](../../tests/Jornada.Verifier.Tests/vectors/anchor-v1/chain.json)). Una razón social tuvo actividad, con una sola hoja:

```json
{"employee":"0193c1d0-000a-7000-8000-000000000002","entryHash":"122c597083bd438b7f6d72af75d025948899647711b806bdd2cd82fa69713db3","seq":6}
```

- Su hash, `SHA-256(0x00 ‖ esos bytes)`, es la raíz de la razón social: `78e90faf84810da90ec6f2f51dc89861c555d88bf91b503880becb7efee12783`. El archivo de hojas son esos bytes más `\n`, y su `leavesSha256` es `d469912b25933a17c78ba51ed8ddc4bf0d683a50d9fab0d47bc83800f17f0817`.
- La hoja de la razón social en el árbol del tenant: los datos `{"employer":"0193c1c5-0000-7000-8000-000000000001","leafCount":1,"root":"78e90faf…2783"}` dan `2fce5ec3ef9d7fe6ea849adbea099804cd4be22c9da6d72267dd5b55f5bbab96`.
- La cabeza de la bitácora: `{"entryHash":"e59ccc3d5409f3d89d4a2002dc895f7da10a1c69865624694c74692a7d281fc2","seq":9}` da `1a51ca1a346dbf61e39ef3f894ef98b12f1fe12621bfe9a2eb9dd5cb461b7ea7`.
- `tenantRoot = SHA-256(0x01 ‖ 2fce5ec3…ab96 ‖ 1a51ca1a…7ea7)` = `3597c4150529373be7dcff954191ea5378ba762033c377d1d1c12e0e854728a0`.

El documento:

```json
{"audit":{"entryHash":"e59ccc3d5409f3d89d4a2002dc895f7da10a1c69865624694c74692a7d281fc2","seq":9},"basis":"UTC","date":"2027-01-17","employers":[{"employer":"0193c1c5-0000-7000-8000-000000000001","leafCount":1,"root":"78e90faf84810da90ec6f2f51dc89861c555d88bf91b503880becb7efee12783"}],"generatedAt":"2027-01-18T00:11:59.999Z","generator":"Jornada.Worker/1.0.0","prevAnchorSha256":"bf92245c8d68a5f8f3a4b97668fa4cc22326c6e17fe5186c196b245db6f25127","tenant":"0193c1c4-1111-7000-8000-000000000001","tenantRoot":"3597c4150529373be7dcff954191ea5378ba762033c377d1d1c12e0e854728a0","v":1}
```

Su SHA-256, `58888338af5229ecdf2a983ddae3c24e7a48661739903ba66caf9cc114ce2225`, es el `anchorSha256` que nombran las pruebas de ese día. La génesis de este tenant (el `prevAnchorSha256` de su primer día) es `3839547e541762c555b0759281627cd56a01c396dbadb2edc8b5ac6627e61421`.

## 6. Verificar la cadena de anclajes

Día por día, la primera falla detiene la verificación (`AnchorBreak`):

1. `NotCanonical`: los bytes no son su forma canónica.
2. `MalformedAnchor`: no es un documento v1.
3. `WrongTenant`: es de otro tenant.
4. `DayGap`: no es el día que sigue al anterior (un día falta, se repite o está fuera de orden), o la cadena termina antes del último día esperado. Ningún día sigue a 9999-12-31.
5. `PrevAnchorMismatch`: `prevAnchorSha256` no es el SHA-256 del documento anterior (o la génesis).
6. `TenantRootMismatch`: `tenantRoot` no es la raíz de sus razones sociales y su cabeza.
7. Con los archivos de hojas: `MalformedLeaves` (un archivo no son líneas de hojas canónicas ordenadas por trabajador) y `EmployerRootMismatch` (las hojas de una razón social no dan su `leafCount` y su `root`, o los archivos no son exactamente los de las razones sociales del documento).

Un rango puede empezar después de un día ya confiable, con su fecha y el `prevAnchorSha256` aceptado. Es lo que hace el paso 5 del reporte con el primer día del paquete (`anchorStart`): sin red, ese enlace con el día anterior se acepta sin comprobarlo ([`jornada-verify-report/v1`](jornada-verify-report-v1.md)).

## Vectores

- [`vectors/anchor-v1/merkle.json`](../../tests/Jornada.Verifier.Tests/vectors/anchor-v1/merkle.json): las 8 hojas de Certificate Transparency, sus raíces y caminos de 1 a 8 hojas, y pruebas alteradas.
- [`vectors/anchor-v1/chain.json`](../../tests/Jornada.Verifier.Tests/vectors/anchor-v1/chain.json): 3 días de un tenant, con sus hojas, archivos de hojas, documentos y pruebas.
- [`vectors/anchor-v1/broken.json`](../../tests/Jornada.Verifier.Tests/vectors/anchor-v1/broken.json): 51 casos, cada uno con su primera ruptura o su validez.

`python3 -I jornada_ledger_ref.py check-vectors vectors/anchor-v1` los recalcula.

## Implementaciones y decisiones

- C#: [`MerkleTree.cs`](../../src/Tools/Jornada.Verifier/MerkleTree.cs), [`AnchorV1.cs`](../../src/Tools/Jornada.Verifier/AnchorV1.cs), [`AnchorDocumentV1.cs`](../../src/Tools/Jornada.Verifier/AnchorDocumentV1.cs), [`AnchorVerifier.cs`](../../src/Tools/Jornada.Verifier/AnchorVerifier.cs).
- Python: [`jornada_ledger_ref.py`](../../tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py).
- Decisión: [ADR-IMP-009](../adr/ADR-IMP-009-forma-del-anclaje-diario.md); 05 §5.6 y ADR-003 del paquete normativo.
