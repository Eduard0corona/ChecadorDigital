# `jornada-platform-anchor/v1`: la raíz de plataforma diaria

> **Estado:** versión 1 **pendiente de aprobación del dueño** ([ADR-IMP-013](../adr/ADR-IMP-013-raiz-de-plataforma.md), Propuesto). El código que escribe `platform.json` cada día y la ruta pública que lo sirve (`GET /anchors/platform/{fecha}`) ya existen, pero el dominio público no está definido y aún no se ha publicado ningún documento en producción. Tampoco existen todavía la ruta de la prueba de un tenant ni `jornada-verify --online`, que lo consultará. Antes del primer documento en producción se puede cambiar sin migrar nada; después, un cambio incompatible es `v:2`.

Cada día, un solo documento público resume los `anchor.json` de todos los tenants que anclaron ese día, sin nombrar a ninguno ni decir cuántos son. Con la prueba de su tenant, el dueño de un paquete comprueba que el `anchor.json` de su paquete estaba en ese testigo público: un anclaje reescrito después, aunque su cadena interna sea coherente, ya no liga con la raíz publicada.

## 1. Hojas y árbol

- **Hash del tenant:** `SHA-256(UTF-8("jornada-platform-anchor/v1|tenant|" + tenant))`, con el UUID en minúsculas (el mismo texto que el `tenant` de `anchor.json`). Sin sal: quien tiene el `anchor.json` lo calcula.
- **Hoja:** la forma canónica de `{"anchorSha256","tenant"}`, con `tenant` como ese hash y `anchorSha256` el SHA-256 de los bytes del `anchor.json` del tenant ese día. Su hash es `SHA-256(0x00 ‖ hoja)`.
- **Una hoja por tenant con anclaje ese día**, ordenadas por el hash del tenant (orden ordinal del texto hex). Un tenant sin anclaje ese día no entra.
- **Árbol:** el de RFC 6962 §2.1 ([`jornada-anchor/v1`](jornada-anchor-v1.md#1-árboles-de-merkle-rfc-6962-21)). Un día sin tenants tiene la raíz del árbol vacío, `SHA-256("")`.
- **Archivo de hojas:** cada hoja canónica terminada en `\n`, en el orden del árbol; vacío en un día sin tenants. **No se publica**: revelaría cuántos tenants hay.

## 2. El documento `platform.json`

Los bytes canónicos de un objeto con **exactamente** siete claves:

| Clave | Forma |
|---|---|
| `v` | `1` |
| `date` | el día UTC de los anclajes que contiene |
| `basis` | `"UTC"` |
| `prevPlatformSha256` | SHA-256 de los bytes del documento del día anterior. El del primero es la génesis, `SHA-256(UTF-8("jornada-platform-anchor/v1|genesis"))` = `8986628a6795959ffe2d8eea09eb085813d911cc4e41f5f70ca8471e785ee752` |
| `root` | la raíz del árbol |
| `generatedAt` | instante en UTC con milisegundos |
| `generator` | `^[!-~]{1,48}$` |

No lleva el número de hojas (el lector rechaza un `leafCount`). Se escribe todos los días, también sin tenants. `platformSha256` es el SHA-256 de sus bytes.

## 3. La prueba de un tenant

Los bytes canónicos de `{"v":1,"date","tenant","anchorSha256","leafIndex","leafCount","auditPath","platformSha256"}`, con `tenant` como el hash, nunca el id, y sin la raíz: la raíz se lee del documento que nombra `platformSha256`.

`leafCount` hace falta para recorrer el camino, pero el documento no lo compromete: un camino que llega a la raíz prueba que la hoja está en el árbol, no cuántas hojas tiene.

**Verificar** (`PlatformProofBreak`), en orden; la prueba sola hace los pasos 1 y 4, y el enlace con el `anchor.json` del paquete y el tenant del manifiesto hace los cuatro:

1. `NotCanonical`, `MalformedProof`: la prueba no es canónica o no es v1.
2. `WrongTenant`: no es la prueba de ese tenant (su hash no coincide).
3. El anclaje: `AnchorSha256Mismatch`, `AnchorNotCanonical`, `MalformedAnchor`, `AnchorWrongTenant`, `AnchorWrongDate`.
4. El documento: `PlatformSha256Mismatch`, `PlatformNotCanonical`, `MalformedPlatform`, `WrongDate`, y `PathMismatch` si la hoja con su camino no da `root`.

**La cadena de documentos** (`PlatformAnchorBreak`): `NotCanonical`, `MalformedPlatform`, `DayGap`, `PrevPlatformMismatch` y, con el archivo de hojas, `MalformedLeaves` y `RootMismatch`.

## 4. Ejemplo resuelto

El 15 de enero de 2027 de [`vectors/platform-anchor-v1/chain.json`](../../tests/Jornada.Verifier.Tests/vectors/platform-anchor-v1/chain.json), con un solo tenant, `0193c1c4-1111-7000-8000-000000000001`:

- Su hash, el SHA-256 de `jornada-platform-anchor/v1|tenant|0193c1c4-1111-7000-8000-000000000001`, es `9f3f20c9b6dc764a72bc0ea7712b7941f9d67a2b8aef5dd84755e5c03ef6c257`.
- El SHA-256 de su `anchor.json` de ese día es `cbb1f5f1842c63d1304d9373f03cfea772fa8d2984ed0c3f9f03d4ccc4893fec`.
- La hoja:

  ```json
  {"anchorSha256":"cbb1f5f1842c63d1304d9373f03cfea772fa8d2984ed0c3f9f03d4ccc4893fec","tenant":"9f3f20c9b6dc764a72bc0ea7712b7941f9d67a2b8aef5dd84755e5c03ef6c257"}
  ```

  Su hash, y la raíz del árbol de una hoja, es `e3a4daf14c5d3b66cc6631200d08a41a31fd6c327437346e8c5bfeac43a66a3b`. El archivo de hojas es esa línea más `\n`, con SHA-256 `ed30ecb7a5f5170f2a9fdef0adc042a1a3ea9993f25cf7e1ff935ad74e2477da`.
- El documento, que sigue al del día 14 (sin tenants, con la raíz `e3b0c442…b855` y SHA-256 `004970337c37e118698ac7e7d63b8999c6ea6ee4ecfbe946256f7605bf30481e`):

  ```json
  {"basis":"UTC","date":"2027-01-15","generatedAt":"2027-01-16T00:40:08.118Z","generator":"Jornada.Worker/1.0.0","prevPlatformSha256":"004970337c37e118698ac7e7d63b8999c6ea6ee4ecfbe946256f7605bf30481e","root":"e3a4daf14c5d3b66cc6631200d08a41a31fd6c327437346e8c5bfeac43a66a3b","v":1}
  ```

  Su SHA-256 es `2caef8d203becb91e538a3b55174ce94a21e893bbafbb359357fb10e651d5555`.
- La prueba del tenant:

  ```json
  {"anchorSha256":"cbb1f5f1842c63d1304d9373f03cfea772fa8d2984ed0c3f9f03d4ccc4893fec","auditPath":[],"date":"2027-01-15","leafCount":1,"leafIndex":0,"platformSha256":"2caef8d203becb91e538a3b55174ce94a21e893bbafbb359357fb10e651d5555","tenant":"9f3f20c9b6dc764a72bc0ea7712b7941f9d67a2b8aef5dd84755e5c03ef6c257","v":1}
  ```

El ADR trae otro ejemplo, el día 16 con cinco tenants y un camino de tres hashes.

## Vectores

- [`vectors/platform-anchor-v1/chain.json`](../../tests/Jornada.Verifier.Tests/vectors/platform-anchor-v1/chain.json): cuatro días con 0, 1, 5 y 4 tenants, con sus hojas, archivos de hojas, raíces, documentos y la prueba de cada tenant.
- [`vectors/platform-anchor-v1/broken.json`](../../tests/Jornada.Verifier.Tests/vectors/platform-anchor-v1/broken.json): 55 cadenas con su primera ruptura o su validez.
- [`vectors/platform-anchor-v1/proof.json`](../../tests/Jornada.Verifier.Tests/vectors/platform-anchor-v1/proof.json): 64 pruebas contra un documento y 31 enlaces con su anclaje.

`python3 -I jornada_ledger_ref.py check-vectors vectors/platform-anchor-v1` los recalcula.

## Implementaciones y decisiones

- C#: [`PlatformAnchorV1.cs`](../../src/Tools/Jornada.Verifier/PlatformAnchorV1.cs), [`PlatformProofV1.cs`](../../src/Tools/Jornada.Verifier/PlatformProofV1.cs) y [`PlatformAnchorVerifier.cs`](../../src/Tools/Jornada.Verifier/PlatformAnchorVerifier.cs).
- Python: [`jornada_ledger_ref.py`](../../tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py).
- Decisión: [ADR-IMP-013](../adr/ADR-IMP-013-raiz-de-plataforma.md); 05 §5.6 y §5.10.
