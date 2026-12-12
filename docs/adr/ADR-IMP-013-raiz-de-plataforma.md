# ADR-IMP-013 · La raíz de plataforma diaria se escribe con `jornada-platform-anchor/v1`

## Contexto

- 05 §5.6 recomienda una **raíz de plataforma**: "Merkle de `(tenantId hasheado, anchorSha256)` publicado en `https://verify.jornada.mx/anchors/platform/{date}` como testigo público (sin datos personales)". Es opcional, y "el insumo natural para un sello RFC 3161 único diario (§5.10)".
- 05 §5.10 deja como "opción de bajo costo a evaluar" sellar esa raíz con una TSA RFC 3161 desde el MVP (`ITimestampAuthority.StampAsync(byte[] sha256, …)`), y 05 Q-05 pregunta si se adelanta. Sigue siendo Fase 2: esta parte no sella nada.
- 07 (API-PublicVerify, línea 808) lista `GET https://verify.jornada.mx/anchors/platform/{date}`: "Raíz de plataforma diaria (testigo público, solo hashes)", anónimo. 07 no define la forma JSON de la respuesta ni una ruta para la prueba de un tenant.
- 06 ENT-AnchorReceipt guarda el recibo de un sello, con `EmployerId` nulo para "`tenantRoot` o raíz de plataforma", pero la tabla lleva `TenantId`, y una raíz de plataforma no tiene tenant.
- 05 A-01: el dominio `verify.` todavía es un marcador.
- La nota del bloque (BLK-F1-031 §4) ya fija dos `SUPUESTO`:
  - el 20, la hoja `{"anchorSha256","tenant"}` con el tenant hasheado, el orden por ese hash, el documento encadenado aunque no haya tenants, y que un tenant sin anclaje ese día no entra;
  - el 21, que se publica la prueba de cada tenant y no la lista de hojas, para no revelar cuántos clientes hay.
- Lo que el paquete **no** fija, y un verificador independiente necesita para dar los mismos bytes:
  - el texto exacto que se hashea por tenant;
  - el orden de las hojas y la raíz de un día sin tenants;
  - las claves del documento, si lleva el número de hojas y el `prev…` del primer día;
  - la forma de la prueba y el orden de sus revisiones;
  - cómo se liga la prueba con el `anchor.json` que trae el paquete probatorio (el paso 7 de `jornada-verify --online`, parte 31h).
- `jornada-anchor/v1` (ADR-IMP-009) y `jornada-proof/v1` (ADR-IMP-010) ya resuelven las mismas preguntas para el anclaje de un tenant. Esta especificación las sigue en todo lo que aplica.
- AI-01 §1.3: ante una regla que falta, la opción conservadora, con `SUPUESTO:` y `PREGUNTA ABIERTA`.

## Decisión

1. **Una especificación hermana, `jornada-platform-anchor/v1`, en `Jornada.Verifier`**, para la hoja, el árbol, el documento, el archivo de hojas y la prueba:
   - `PlatformAnchorV1`: la génesis, el hash del tenant, el orden, la raíz y el archivo de hojas;
   - `PlatformLeafV1`, `PlatformDocumentV1` y `PlatformProofV1`: la hoja, `platform.json` y la prueba de un tenant;
   - `PlatformAnchorVerifier`: la cadena de documentos.

   Reusa `MerkleTree`, `Jcs` y las reglas de forma de `AnchorV1`. No agrega paquetes NuGet ni de Python. Esta parte no trae *job*, endpoint, SQL ni almacenamiento; eso es de 31g-2.
2. **El tenant de una hoja es un hash de su id:** `SHA-256(UTF-8("jornada-platform-anchor/v1|tenant|" + tenantId))`, con el id como UUID en minúsculas, el mismo texto que `anchor.json` lleva en `tenant`. No lleva sal: quien tiene un `anchor.json` lo calcula, y el documento público nunca nombra un tenant.
3. **La hoja es la forma canónica de `{"anchorSha256","tenant"}`,** con los dos hashes en hex minúscula, y su hash es `SHA-256(0x00 ‖ UTF-8(JCS(hoja)))`. `anchorSha256` es el SHA-256 de los bytes del `anchor.json` del tenant ese día, tal como los guarda el blob.
4. **Una hoja por tenant con anclaje ese día, ordenadas por el hash del tenant**, byte a byte, que es el orden ordinal de su texto en hex minúscula. Un tenant repetido es un error del constructor. Un tenant sin `anchor.json` ese día no entra.
5. **El árbol es el de RFC 6962 §2.1** (`MerkleTree`), y la raíz de un día sin tenants es la del árbol vacío, `SHA-256("")`.
6. **El documento `platform.json` es JCS con exactamente siete claves:** `v` (1), `date` (`yyyy-MM-dd`, el día UTC de los anclajes que contiene), `basis` (`"UTC"`), `prevPlatformSha256`, `root`, `generatedAt` (RFC 3339 en UTC con milisegundos) y `generator` (ASCII imprimible sin espacios, de 1 a 48 caracteres). Se escribe todos los días, también sin tenants. `platformSha256` es el SHA-256 de sus bytes. Ejemplo (el 16 de los vectores, con cinco tenants):

   ```json
   {"basis":"UTC","date":"2027-01-16","generatedAt":"2027-01-17T00:40:09.135Z","generator":"Jornada.Worker/1.0.0","prevPlatformSha256":"2caef8d203becb91e538a3b55174ce94a21e893bbafbb359357fb10e651d5555","root":"450f15a8cf8c08c42ab1fc49e9a281ac0e8fc0ea1bc7fd7ddfbb8f2b3ef4fc09","v":1}
   ```
7. **El documento no lleva el número de hojas** (`SUPUESTO`). La pregunta 21 del bloque busca no revelar cuántos clientes hay, y la cadena no lo necesita: cada documento se liga al anterior por `prevPlatformSha256`. El lector rechaza un documento con `leafCount`. Lo que esto implica está en el punto 10 y en `PREGUNTA ABIERTA` 1.
8. **Una génesis para la plataforma:** el `prevPlatformSha256` del primer documento es `SHA-256(UTF-8("jornada-platform-anchor/v1|genesis"))`. Nombra la especificación, así que nunca coincide con la génesis de un tenant (`jornada-anchor/v1|genesis|…`), y no nombra un tenant porque hay una sola cadena.
9. **El archivo de hojas** es la forma canónica de cada hoja, en el orden del árbol, cada una terminada en `\n`; está vacío en un día sin tenants. Se guarda junto al documento y **no se publica**: con él se recalcula `root` sin consultar nada más. Su lector exige líneas canónicas, ordenadas y sin repetir un tenant.
10. **La prueba de un tenant** es la forma canónica de `{"v":1,"date","tenant","anchorSha256","leafIndex","leafCount","auditPath":[…],"platformSha256"}`:
    - con el vocabulario de `jornada-proof/v1` (`leafIndex`, `leafCount`, `auditPath`);
    - sin la raíz: nombra el documento de su día por `platformSha256`, y la raíz se lee de ese documento, igual que `jornada-proof/v1` nombra su `anchor.json`;
    - con el hash del tenant, nunca el id;
    - con `leafCount`, que RFC 9162 §2.1.3.2 necesita para recorrer el camino. Como el documento no lo lleva, nadie lo compara: un camino que llega a la raíz prueba que la hoja está en el árbol (los prefijos de RFC 6962 impiden que un nodo pase por hoja), pero el tamaño que da la prueba no es un dato que la plataforma haya comprometido. La prueba del índice 2 de un árbol de 5 también verifica con `leafCount` 6, 7 u 8, y no con 4 ni con 9 (los vectores fijan 4, 6, 8 y 9).

    Ejemplo (el tenant `0193c1c4-1111-…` el 16):

    ```json
    {"anchorSha256":"bf92245c8d68a5f8f3a4b97668fa4cc22326c6e17fe5186c196b245db6f25127","auditPath":["a40a3105d6ffefe0c2c82dddb43aeb013b8c72945fb3395db1e1c0154445470a","d7effd81d6de6c1c1abfae3469177f998356d25eccae3e7b49a5496a2f3dc572","5b516dbfbf62d188ef98832f50c0f7f2ce85dd80e4ba66f1a04b7806ae3bbfeb"],"date":"2027-01-16","leafCount":5,"leafIndex":2,"platformSha256":"e8109ea79feb092004e692fa95b86e2760e1297b4407fe1ff567d80217e02662","tenant":"9f3f20c9b6dc764a72bc0ea7712b7941f9d67a2b8aef5dd84755e5c03ef6c257","v":1}
    ```

    Es lo que serviría `GET /anchors/platform/{fecha}/tenants/{hash}` (31g-2), una ruta que 07 no tiene y que se propone en un PR de documentación.
11. **La verificación de una prueba revisa, en orden, y la primera falla es el veredicto** (`PlatformProofBreak`). La de la prueba sola (`Verify`) hace los pasos 1 y 4. El enlace (`VerifyAnchor`), que es el paso 7 de `--online`, hace los cuatro con los bytes del `anchor.json` del paquete y el tenant del manifiesto:
    1. la prueba es canónica y de la versión 1: `NotCanonical`, `MalformedProof`;
    2. es la prueba de ese tenant: `WrongTenant`;
    3. el anclaje: su SHA-256 es el `anchorSha256` de la prueba, es canónico, es un documento de `jornada-anchor/v1`, es de ese tenant y del día de la prueba: `AnchorSha256Mismatch`, `AnchorNotCanonical`, `MalformedAnchor`, `AnchorWrongTenant`, `AnchorWrongDate`;
    4. el documento: su SHA-256 es `platformSha256`, es canónico y de la versión 1, es del día de la prueba, y la hoja con su camino da su `root`: `PlatformSha256Mismatch`, `PlatformNotCanonical`, `MalformedPlatform`, `WrongDate`, `PathMismatch`.

    Revisar el tenant y el día del propio anclaje detecta una plataforma deshonesta que ligue el hash de A al anclaje de B, o al anclaje de A del día anterior. El enlace no recorre la cadena del tenant ni la de la plataforma: eso lo hacen `AnchorVerifier` y `PlatformAnchorVerifier`. Ninguna verificación lanza una excepción, sean cuales sean los bytes.
12. **El verificador de la cadena revisa, en orden:** forma canónica, documento válido, día esperado (sin huecos ni repetidos), enlace `prevPlatformSha256` y, cuando está el archivo de hojas, que se pueda leer y dé `root`. La primera ruptura detiene la verificación: `NotCanonical`, `MalformedPlatform`, `DayGap`, `PrevPlatformMismatch`, `MalformedLeaves` o `RootMismatch`. Como en ADR-IMP-009:
    - un rango puede empezar después de un día ya confiable (`fromDate` + `previousPlatformSha256`);
    - `throughDate` exige que la cadena llegue hasta ese día;
    - ningún día sigue a 9999-12-31.

    Sin las hojas, la `root` de un documento solo la ata el enlace del día siguiente o una prueba: una `root` cambiada en el último documento de un rango no se ve (un caso válido de los vectores lo fija).
13. **Rutas propuestas, sin constantes en la librería.** `AnchorV1` no tiene rutas (las del tenant viven en `AnchorBlobPaths`, de Infrastructure), así que esta especificación tampoco. Para 31g-2 se proponen `anchors/v1/platform/{yyyy}/{MM}/{dd}/platform.json` y `…/leaves.jsonl.gz`, en el contenedor WORM de los anclajes. El segmento `platform` no puede chocar con un tenant, cuyo segmento es un UUID.
14. **Las mismas pruebas que `jornada-anchor/v1` (TST-043 sin almacenamiento, TST-044):**
    - vectores dorados en `tests/Jornada.Verifier.Tests/vectors/platform-anchor-v1/`, que genera `PlatformAnchorVectors.cs` con el veredicto de cada caso escrito a mano:
      - `chain.json`: cuatro días de la plataforma, con 0, 1, 5 y 4 tenants (el 16, un árbol que no es potencia de 2). El tenant `0193c1c4-1111-…` usa los anclajes reales de `anchor-v1`, y los otros seis, anclajes encadenados desde su génesis. Cada día lleva sus hojas, el archivo de hojas, la raíz, el documento y la prueba de cada tenant;
      - `broken.json`: 55 cadenas, cada una con su primera ruptura o su validez;
      - `proof.json`: 64 pruebas contra un documento y 31 enlaces con su anclaje, cada uno con su primera ruptura o su validez;
    - el verificador Python de referencia los recalcula en CI con su propia implementación. Las dos implementaciones no comparten código.

## `PREGUNTA ABIERTA`

Los `SUPUESTO` de este ADR los decide el dueño; son el 20 y el 21 de la nota del bloque, y del 88 al 98 de su §14. Antes del primer `platform.json` en producción se cambian sin migrar nada; después serían `v:2`.

1. **El número de hojas** (puntos 7 y 10). El documento no lo lleva, pero cada tenant que recibe su prueba lo conoce (y el largo del camino lo acota), y el tamaño de una prueba no está comprometido. ¿Se publica `leafCount` en el documento, se deja fuera (esta decisión), o se rellena el árbol hasta un tamaño fijo para que ni el documento ni la prueba lo revelen?
2. **El hash del tenant sin sal** (punto 2). ¿Se aprueba? Con una sal secreta, un tercero no podría comprobar que la prueba es de su tenant.
3. **"Solo hashes"** (punto 6). 07 describe la respuesta como "solo hashes", y el documento lleva además `date`, `basis`, `generatedAt` y `generator`, ninguno personal. ¿Se aprueba, o el documento debe llevar solo `date`, `prevPlatformSha256` y `root`?
4. **La génesis no nombra el ambiente** (punto 8). Desarrollo, `staging` y producción empiezan su cadena con la misma génesis. ¿Se agrega el ambiente al texto, o basta que cada uno tenga su contenedor y su dominio?
5. **Una hoja por tenant solo se comprueba con el archivo de hojas** (puntos 4 y 9). Una plataforma deshonesta podría poner dos hojas con el hash de un tenant y dar a cada anclaje su prueba válida. ¿Se publica algo más para que un tercero lo compruebe (las hojas vecinas en la prueba, o el archivo de hojas a un auditor)?
6. **La forma de la prueba y su ruta** (punto 10). ¿Se aprueban para 07, con la ruta `GET /anchors/platform/{fecha}/tenants/{hash}`?
7. **Las rutas del blob** (punto 13). ¿`anchors/v1/platform/…`, o un prefijo propio?
8. **Qué sella el RFC 3161 de Fase 2.** Este ADR propone `platformSha256`, no `root`. ¿Se aprueba? ¿Y dónde va el recibo, si ENT-AnchorReceipt exige `TenantId`?

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| `leafCount` en el documento | Revela cada día cuántos tenants anclaron, que es lo que la pregunta 21 del bloque quiere ocultar. Queda como `PREGUNTA ABIERTA` 1 |
| Publicar la lista de hojas o el archivo de hojas | Revela el número de clientes y el `anchorSha256` de cada uno. La prueba por tenant basta para que cada uno se verifique |
| El id del tenant en claro en la hoja | 05 §5.6 dice "tenantId hasheado" y "sin datos personales". El id de un tenant tampoco es público |
| Un HMAC con un secreto de la plataforma en lugar del hash | Un tercero con el `anchor.json` no podría comprobar que la prueba es de ese tenant (`WrongTenant`) |
| Ordenar las hojas por el id del tenant | El orden revelaría el id. Con el hash, la posición no dice nada del id |
| La raíz en la prueba, como `GET /integrity/proofs` | Una prueba podría declarar una raíz distinta de la publicada. Con `platformSha256` la raíz siempre se lee del documento, como en `jornada-proof/v1` |
| `treeSize` y `path`, como RFC 9162 | `jornada-proof/v1` ya usa `leafIndex`, `leafCount` y `auditPath`. Un solo vocabulario en el paquete |
| `prevPlatformSha256` del primer documento en ceros o nulo | Un caso especial más en el verificador. La génesis con nombre sigue el patrón de las otras cadenas |
| No escribir el documento de un día sin tenants | Un día faltante no se distinguiría de uno borrado, y la cadena tendría huecos legítimos. `jornada-anchor/v1` también escribe un día sin actividad |
| Constantes de ruta en la librería | `AnchorV1` no las tiene; las rutas son de Infrastructure. Se agregan con el *job* de 31g-2 |

## Consecuencias

- **Positivas:**
  - un tercero comprueba, con dos implementaciones independientes (C# y Python, solo biblioteca estándar), que el `anchor.json` de un paquete estaba en el testigo público de su día, sin que el documento público nombre un tenant ni diga cuántos hay;
  - un anclaje reescrito con su cadena interna coherente, que la verificación sin red no detecta, rompe el enlace con la raíz de plataforma (31h, paso 7);
  - borrar, reescribir o saltarse un día de la plataforma rompe su cadena en ese día, aunque no haya tenants;
  - `platformSha256` es el hash único diario que 05 §5.10 quiere sellar: un solo sello RFC 3161 en Fase 2 cubre la raíz, el día y la cadena de todos los tenants. Esta parte no lo construye; Q-05 de 05 sigue abierta.
- **Negativas:**
  - es una especificación más que mantener y congelar con su primer documento en producción. Un cambio incompatible es `v:2`, con rutas `anchors/v2/platform/…`, vectores nuevos y otro ADR;
  - la ruta de la prueba por tenant es una propuesta para 07, y la forma JSON de `GET /anchors/platform/{date}` también: 31g-2 no las construye hasta que el PR de documentación las apruebe, o las construye como dice 07 y deja la diferencia anotada;
  - el recibo del sello de Fase 2 no cabe en ENT-AnchorReceipt tal como está, porque lleva `TenantId`;
  - sin el archivo de hojas, nadie fuera de la plataforma comprueba que un tenant tenga una sola hoja (`PREGUNTA ABIERTA` 5);
  - los `SUPUESTO` de este ADR se proponen para 05 §5.6 y 07 en un PR de documentación.

## Estado

Propuesto, 2026-12-12 (BLK-F1-031 parte 31g-1). Lo decide el dueño (`PREGUNTA ABIERTA` en el PR y en la nota del bloque). La parte 31g-2 lo usa: escribe el documento y el archivo de hojas en las rutas del punto 13 y sirve el documento en `GET /anchors/platform/{date}`; la ruta de la prueba (punto 10) espera esta decisión y llega con 31g-3 (§15 de la nota del bloque).

## Trazabilidad

BLK-F1-031; SEC-007; SEC-009; RF-AUT-004 (el modo `--online` de 31h, no esta parte); TST-043, TST-044; 05 §5.6, §5.7, §5.10, Q-05 y A-01; 06 ENT-AnchorReceipt; 07 API-PublicVerify (`GET /anchors/platform/{date}`); D61; ADR-IMP-009 (`jornada-anchor/v1`, cuyo `anchorSha256` es la hoja), ADR-IMP-010 (`jornada-proof/v1`, el modelo de la prueba), ADR-IMP-012 (el reporte, al que 31h agregará el paso 7).
