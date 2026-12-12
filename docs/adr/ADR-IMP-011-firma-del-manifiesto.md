# ADR-IMP-011 · El manifiesto se firma con `jornada-signature/v1`: JWS ES256 con la carga separada y un JWKS de llaves P-256

## Contexto

- 05 §5.7, 04 REP-028 y 10 BLK-F1-030 ponen en el paquete probatorio `manifest.jws`, la firma de `manifest.json`:
  - "JWS ES256 con llave de Key Vault";
  - la llave es EC P-256 y se llama `export-signing-v{n}`;
  - la firma es remota y la llave nunca se exporta;
  - el JWKS se sirve en `https://verify.jornada.mx/.well-known/jwks.json` (07, SEC-054).
- 07 API-Exports devuelve `"manifestKid":"export-signing-v1"`.
- RF-AUT-003 CA2 pide que una firma que no corresponde se detecte. RF-AUT-004 pide un algoritmo documentado para que la verificación sea independiente (por ejemplo, con OpenSSL). TST-045 pide la verificación del paquete.
- `jornada-manifest/v1` (ADR-IMP-010) fija los bytes de `manifest.json`. Su `SUPUESTO` sobre el código de verificación ya cuenta con que el manifiesto se firma.
- Lo que el paquete normativo **no** fija, y un verificador independiente necesita para dar el mismo veredicto:
  - **del token:**
    - la serialización del JWS y dónde va la carga;
    - el encabezado exacto;
    - qué entra en la firma;
    - la forma de la firma;
    - la forma del `kid`;
  - **del JWKS:**
    - qué JWKS se acepta;
    - qué entrada es una llave;
  - **del verificador:** en qué orden revisa y qué veredicto da a cada falla.
- `Jornada.Verifier` no tiene dependencias fuera de .NET, y el verificador Python de referencia usa solo la biblioteca estándar (ADR-IMP-003, ADR-IMP-009, ADR-IMP-010). La biblioteca estándar de Python no trae ECDSA.
- AI-01 §1.3: ante una regla que falta, se toma la opción conservadora, con `SUPUESTO:` y `PREGUNTA ABIERTA`.

## Decisión

1. **Una especificación nueva en `Jornada.Verifier`, `jornada-signature/v1`.**
   - Sus piezas:
     - `ManifestSignatureV1`: el archivo `manifest.jws`, su escritor, su lector y su verificación;
     - `JwksV1` y `JwkV1`: el JWKS y sus llaves.
   - Al verificar, unos bytes mal formados dan un veredicto, nunca una excepción.
   - La usarán el *job* de exportación (30d), el endpoint del JWKS (30b) y la CLI (BLK-F1-031).
   - Se congela con la primera exportación en producción, como `jornada-manifest/v1`. Después, un cambio incompatible exige `v2`, vectores nuevos y otro ADR.
2. **`manifest.jws` es un JWS compacto con la carga separada** (RFC 7515 §7.1 y apéndice F).
   - **Forma del archivo:** `BASE64URL(encabezado) ".." BASE64URL(firma)` en ASCII, sin salto de línea final. La carga son los bytes exactos de `manifest.json`, que ya va en el paquete.
   - **Encabezado protegido:** la forma canónica (JCS) de exactamente `{"alg":"ES256","kid":"export-signing-v{n}"}`. Sus bytes dependen solo del `kid`. Para `export-signing-v1` es `eyJhbGciOiJFUzI1NiIsImtpZCI6ImV4cG9ydC1zaWduaW5nLXYxIn0`.
   - **`kid`:** `^export-signing-v[1-9][0-9]{0,8}$`. Es el nombre de la llave de 05 §5.7 con su versión, como `manifestKid` de 07, y la versión no lleva ceros a la izquierda. La llave nunca va en el token (`jwk`, `jku`, `x5u`, `x5c`): se busca por `kid` en el JWKS publicado.
   - **Entrada de la firma:** la de RFC 7515 §5.1, `ASCII(BASE64URL(encabezado) "." BASE64URL(manifest.json))`. No es la carga sin codificar de RFC 7797. ES256 firma su SHA-256 (`SigningDigest`), que es lo que recibe la operación `sign` de Key Vault.
   - **Firma:** ES256 (RFC 7518 §3.4), ECDSA sobre P-256 con SHA-256. Son los 64 bytes `r ‖ s` (IEEE P1363) que devuelve Key Vault, con `r` y `s` en [1, n−1].
   - **base64url estricto:**
     - sin relleno;
     - solo `A–Z a–z 0–9 - _`;
     - ningún segmento con una longitud de la forma 4k+1;
     - ceros en los bits que el último carácter lleva de más (RFC 4648 §3.5).

     Así, cada firma tiene un solo archivo.
   - **`SUPUESTO:` sin `typ` ni `cty`.** La separación de tipos viene de las llaves (RFC 8725 §3.12): la familia `export-signing` solo firma manifiestos de `jornada-manifest`, y otro documento firmado tendría su propia familia de llaves. Un encabezado de dos miembros fijos tiene una sola forma por `kid`.
   - **`SUPUESTO:` la carga va siempre separada.** El paquete ya lleva `manifest.json`, y una copia dentro del token podría diferir de él. Un segmento de en medio con contenido es `MalformedJws`.
   - **`SUPUESTO:` una `s` alta se acepta.** Key Vault no normaliza `s`, y ECDSA (FIPS 186-4) acepta las dos. La maleabilidad no importa aquí: quien la usa obtiene otro `manifest.jws` del mismo manifiesto, y ningún hash del paquete ni de `rep.ExportJob` (`ManifestSha256`) cubre `manifest.jws`.
3. **`ManifestSignatureV1.Verify(jws, manifest, jwks)` revisa en este orden y da la primera ruptura:**
   1. los bytes son `BASE64URL(encabezado) ".." BASE64URL(firma)` en base64url estricto, con el segmento de en medio vacío (`MalformedJws`);
   2. el encabezado es su propia forma canónica (`NotCanonicalHeader`);
   3. el encabezado es exactamente `{"alg":"ES256","kid":"export-signing-v{n}"}` (`UnsupportedHeader`). Aquí caen otro `alg` (`none`, `HS256`…), otro miembro (`typ`, `crit`, `b64`, `jwk`…) y un `kid` fuera de su forma;
   4. la firma tiene 64 bytes, con `r` y `s` en [1, n−1] (`MalformedSignature`); una firma en DER es más larga;
   5. el JWKS tiene una entrada con ese `kid` (`UnknownKid`);
   6. esa entrada es exactamente una llave del perfil (`MalformedKey`);
   7. ECDSA verifica la firma sobre la entrada de la firma con esa llave (`BadSignature`).

   Más reglas:
   - El veredicto lleva el `kid` a partir del paso 4.
   - `Parse` hace los pasos 1 a 4 y lanza `SignatureFormatException` con la ruptura.
   - `Canonicalize` rechaza con `ArgumentException` un `kid` o una firma fuera de forma.
   - **`SUPUESTO:`** primero va la forma del token, luego la llave y al final la criptografía. `MalformedSignature` va antes de `UnknownKid` porque la forma de la firma se juzga sin el JWKS.
   - **`SUPUESTO:`** la firma no juzga el manifiesto. Cualquier carga es una carga, incluso una vacía, y `ManifestV1.Read` la lee aparte.
4. **El escritor del JWKS** (`JwksV1.Create`, `Canonicalize`) da los bytes canónicos de `{"keys":[…]}`.
   - Cada llave se escribe como `{"alg":"ES256","crv":"P-256","kid","kty":"EC","use":"sig","x","y"}`, y las llaves van ordenadas por `kid` en orden ordinal.
   - Rechaza con `ArgumentException` una llave fuera del perfil y dos llaves con el mismo `kid`.
   - **`SUPUESTO:`** toda llave que firmó un paquete sigue publicada, así que un paquete firmado con v1 se verifica después de rotar a v2. Revocar una llave comprometida queda fuera de `v1`.
5. **El lector del JWKS** (`JwksV1.Read`, que nunca lanza; `Parse`, que lanza `JwksFormatException`).
   - Es tolerante donde RFC 7517 lo pide: cualquier espacio y orden, miembros que no conoce y entradas de otro tipo.
   - Es estricto donde un verificador necesita una sola respuesta. Da el primer error, en este orden:
     1. los bytes son JSON bajo las restricciones de la forma canónica (05 §5.3), con cualquier espacio y orden (`InvalidJson`). Esas restricciones son UTF-8 sin BOM, sin miembros repetidos, sin fracciones, enteros hasta ±(2⁵³−1), nombres ASCII y hasta 64 niveles;
     2. son un objeto cuyo `keys` es un arreglo de objetos (`Malformed`). Los demás miembros del conjunto se ignoran;
     3. no hay dos entradas con el mismo `kid`, sean lo que sean (`DuplicateKid`). Los `kid` se comparan como texto ordinal, ya sin escapes.
   - Las entradas:
     - una entrada sin `kid` de texto se ignora;
     - una entrada con `kid` se lista (`Kids`);
     - una entrada listada es llave (`Keys`) solo si es exactamente una llave del perfil:
       - su `kid` tiene la forma del punto 2;
       - sus miembros son `kty`, `crv`, `kid`, `x` e `y`, más `alg` y `use` si están, y ningún otro;
       - `kty` es `EC`, `crv` es `P-256`, `alg` es `ES256` y `use` es `sig`;
       - `x` e `y` son 32 bytes cada uno en base64url estricto, menores que p y un punto de la curva. Con cofactor 1, ese punto ya está en el grupo;
     - una entrada listada que no es llave solo importa cuando una firma nombra su `kid`: entonces es `MalformedKey`, nunca otra llave.
   - **`SUPUESTO:`** las restricciones de la forma canónica valen también para el JWKS. Así, Python y C# leen los mismos números y los mismos nombres, y nunca eligen distinto entre dos miembros repetidos.
   - **`SUPUESTO:`** una entrada que no es objeto invalida todo el conjunto (`Malformed`). RFC 7517 no dice qué hacer con ella.
   - **`SUPUESTO:`** el lector es más estricto que RFC 7517 §4.5. Un `kid` repetido entre cualquier par de entradas invalida todo el conjunto (`DuplicateKid`), aunque las entradas sean de otro `kty`: si no, dos verificadores podrían elegir llaves distintas para el mismo `kid`.
   - **`SUPUESTO:`** una llave con miembros de más (`d`, `key_ops`, `x5c`, `ext`…) deja de ser llave. Por ejemplo, una llave privada publicada por error no se usa, y una firma que la nombra es `MalformedKey`.
6. **La criptografía.**
   - **En C#:** `ECDsa` de .NET (`ECCurve.NamedCurves.nistP256`, `VerifyData` con `IeeeP1363FixedFieldConcatenation`), sin paquetes nuevos. `P256.IsPoint` revisa por su cuenta que las coordenadas sean menores que p y estén en la curva, para no depender de lo que valide cada plataforma.
   - **En Python:** el verificador de referencia implementa P-256 con aritmética entera de la biblioteca estándar:
     - las constantes de SEC 2;
     - suma afín y multiplicación escalar;
     - la verificación de FIPS 186-4 §6.4.2.

     Antes de leer los vectores se comprueba contra valores publicados:
     - G es un punto de orden n;
     - la llave pública U de RFC 6979 A.2.5 está en la curva;
     - las firmas de `sample` y `test` verifican, también con n − s;
     - esas firmas no verifican sobre el otro mensaje.
7. **Las mismas pruebas que las otras especificaciones (TST-044; TST-045 en su parte de formato).**
   - **Vectores dorados** en `tests/Jornada.Verifier.Tests/vectors/signature-v1/`. Los genera `SignatureVectors.cs`; la prueba exige que los archivos sean exactamente lo que genera, y se regeneran con `JORNADA_WRITE_VECTORS=1`.
     - `signature.json`:
       - el JWKS publicado (`export-signing-v1` y `export-signing-v2`);
       - 8 manifiestos: los 5 válidos de `package-v1`, uno con un byte cambiado (RF-AUT-003 CA2), uno con salto de línea final y uno vacío;
       - 110 casos con su ruptura y su `kid`: 12 válidos (rotación, `s` alta y baja, JWKS con espacios y en otro orden), 18 `MalformedJws`, 8 `NotCanonicalHeader`, 26 `UnsupportedHeader`, 12 `MalformedSignature`, 6 `UnknownKid`, 14 `MalformedKey` y 14 `BadSignature`. Entre ellos hay casos de dos fallas, que fijan el orden.
     - `jwks.json`: 68 conjuntos con su error, sus llaves y sus `kid`: 41 válidos, 12 `InvalidJson`, 10 `Malformed` y 5 `DuplicateKid`.
   - **Firmas deterministas** (RFC 6979, HMAC-DRBG con SHA-256):
     - el firmante vive solo en el proyecto de pruebas (`DeterministicEcdsa.cs`) y se prueba contra RFC 6979 A.2.5;
     - las llaves de prueba se derivan de etiquetas, y ningún escalar privado aparece en los vectores;
     - el generador comprueba cada veredicto con `ManifestSignatureV1.Verify`, las firmas válidas también con `ECDsa` de la plataforma, y que haya una `s` alta y una baja entre las válidas.
   - **Pruebas de especificación:**
     - el encabezado y la entrada de la firma, byte a byte;
     - el flujo de Key Vault con llaves de la plataforma: `SignHash` sobre `SigningDigest`;
     - las constantes de la curva contra las de .NET;
     - que `Verify` nunca lance, con bits cambiados, prefijos y bytes al azar.
   - **El verificador Python** recalcula cada veredicto en CI sin compartir código con C#.

## `PREGUNTA ABIERTA`

Los `SUPUESTO` de los puntos 2 a 5 los decide el dueño. Si elige otra lectura antes de la primera exportación en producción, se cambia sin migrar nada; después sería `v2`. Son estos:

1. **Sin `typ`** (punto 2). ¿Se prefiere `"typ":"jornada-manifest+jws"` (RFC 8725 §3.11) aunque la familia de llaves ya separe los tipos?
2. **La forma del `kid`** (punto 2). ¿Basta `export-signing-v{n}` con el número de versión nuestro, o el `kid` debe llevar la versión de Key Vault?
3. **La carga separada obligatoria** (punto 2). ¿Se admite también la carga adjunta?
4. **`s` alta** (punto 2). ¿Se acepta, o se normaliza al firmar y se rechaza al verificar?
5. **El orden de los veredictos** (punto 3), con `MalformedSignature` antes de `UnknownKid`.
6. **Que la firma no juzgue el manifiesto** (punto 3).
7. **Toda llave que firmó sigue publicada** (punto 4). ¿Cómo se revoca una llave comprometida? Toca a 30b y a BLK-F1-031.
8. **Las restricciones de la forma canónica en el JWKS** (punto 5).
9. **Una entrada que no es objeto invalida el conjunto** (punto 5).
10. **`kid` repetido entre entradas de cualquier `kty`** (punto 5).
11. **Una llave con miembros de más no es llave** (punto 5).

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| JWS con la carga adjunta | El paquete ya lleva `manifest.json`, así que el manifiesto iría dos veces y las dos copias podrían diferir. 05 §5.7 nombra los dos archivos |
| Carga sin codificar (RFC 7797, `"b64":false`) | Exige `crit`, y muchas bibliotecas JOSE no la soportan. Con la entrada estándar, cualquier biblioteca JWS que admita la carga separada verifica la firma. Con OpenSSL basta pasar `r ‖ s` a DER (RF-AUT-004) |
| Firmar el SHA-256 del manifiesto en lugar de sus bytes | Sería un formato propio. Con JWS estándar, la carga es el manifiesto y ES256 ya lo resume con SHA-256, que es lo que firma Key Vault |
| Un encabezado con `typ`, `cty` u otros miembros admitidos | Cada miembro opcional es otra forma del mismo token y otra regla que dos verificadores deben compartir. La familia de llaves ya separa el tipo |
| Admitir `jwk`, `jku`, `x5u` o `x5c` en el encabezado | Es la inyección de llave clásica: la firma traería su propia llave. La llave sale solo del JWKS publicado |
| Firma en DER, como la de OpenSSL | ES256 en JWS es `r ‖ s` de 64 bytes (RFC 7518 §3.4), y Key Vault la da así. Una firma DER es `MalformedSignature` |
| Rechazar una `s` alta (*low-S*) | Key Vault no normaliza `s`, así que la mitad de sus firmas se rechazaría. La maleabilidad no cambia lo que se prueba |
| Un lector del JWKS que acepte cualquier JSON | Dos parsers pueden leer distinto los números grandes, los miembros repetidos o los nombres con escapes. Las restricciones de la forma canónica dan una sola lectura |
| Rechazar todo el JWKS si una entrada no es del perfil | RFC 7517 §5 pide ignorar los `kty` que no se entienden, y el JWKS podría publicar llaves de otros usos. Solo importa la entrada que la firma nombra |
| Elegir la primera de dos entradas con el mismo `kid` | Otro verificador podría elegir la segunda. Un `kid` repetido invalida el conjunto |
| ECDSA de un paquete NuGet (BouncyCastle) o de un paquete de Python (`cryptography`) | Serían dependencias nuevas (ADR, revisión de licencia), y el verificador de referencia es solo biblioteca estándar. `ECDsa` de .NET basta, y P-256 en Python son unas decenas de líneas comprobadas con RFC 6979 |
| Vectores con firmas al azar | No serían reproducibles: el generador daría otros bytes en cada corrida. RFC 6979 da las mismas firmas con las mismas llaves |

## Consecuencias

- **Positivas:**
  - un perito verifica la firma del paquete con dos implementaciones independientes (C# y Python, solo biblioteca estándar) o con cualquier biblioteca JWS. Le basta el JWKS publicado (RF-AUT-003 CA2, RF-AUT-004);
  - cada falla tiene un veredicto con nombre, el mismo en toda implementación;
  - la firma no depende de una biblioteca JOSE: son unas líneas sobre `ECDsa`, y Key Vault firma el resumen sin exportar la llave (30b).
- **Negativas:**
  - es una especificación más que mantener y congelar con la primera exportación en producción;
  - el verificador Python lleva su propia aritmética de P-256. Solo verifica (no hay secretos, así que no necesita tiempo constante), y la prueban RFC 6979 A.2.5 y los vectores;
  - el lector del JWKS es más estricto que RFC 7517 en dos puntos: los `kid` repetidos y las entradas que no son objetos.

## Estado

Propuesto, 2026-12-11 (BLK-F1-030 parte 30a-2). Lo decide el dueño (`PREGUNTA ABIERTA` en el PR y en la nota del bloque).

## Trazabilidad

BLK-F1-030; RF-AUT-003 (CA2), RF-AUT-004; SEC-054; TST-044, TST-045; 05 §5.3, §5.7; 04 REP-028; 07 API-Exports (`manifestKid`), API-PublicVerify (`/.well-known/jwks.json`); D61; ADR-IMP-010 (`jornada-manifest/v1`, cuyos bytes son la carga).
