# Vectores dorados de la firma del sobre de marcaje (`envelope-v1`)

Vectores de prueba de BLK-F0-002 (spike de llaves de dispositivo). Cada archivo `*.json` de esta carpeta contiene sobres de marcaje (05 §6.2) con su forma canónica JCS, el SHA-256 de esa forma y la firma ECDSA P-256 con SHA-256 en DER (07 §4.3). Sirven para tres cosas:

1. **Probar en .NET** que una firma producida por Android Keystore o por el Secure Enclave verifica en el servidor (proyecto `tests/Jornada.DeviceKeys.Interop.Tests`).
2. **Fijar el contrato** del JCS restringido y del formato de firma para que .NET, TypeScript y Python lo implementen igual.
3. **Reutilizarse** como vectores dorados del verificador definitivo (BLK-F1-003 y BLK-F1-006) y de la app en CI (`packages/device-keys`, 07 §4.3).

> Los sobres son 100 % ficticios: UUID v7 inventados, ninguna persona, lugar de trabajo ni dispositivo real. Nunca agregues datos personales reales a estos archivos.

## Decisiones que estos vectores fijan

| Decisión | Valor | Dónde se prueba |
|---|---|---|
| Algoritmo | ECDSA P-256 con SHA-256 (`ES256`) sobre `UTF-8(JCS(envelope))`. La única función de firma es `sign(mensaje)`: el módulo aplica SHA-256 una sola vez, por dentro, y firma esos bytes (la variante experimental con digest ya calculado se retiró de la API por resolución del dueño, PR #3 punto 2) | `Es256VerifierTests` |
| Formato de firma | **DER (ASN.1 X9.62 / RFC 3279)**, `SEQUENCE { INTEGER r, INTEGER s }`, en **base64url sin relleno**. **No** se adopta IEEE P1363 | `Es256VerifierTests`, vectores `signature-p1363` |
| Evidencia del formato | Android Keystore (`SHA256withECDSA`) y CryptoKit (`derRepresentation`) producen DER de forma nativa; .NET verifica con `DSASignatureFormat.Rfc3279DerSequence` sin convertir. Lo de Android y iOS **se confirma con los vectores `source = "device"`**, no con este archivo sintético | README y ADR-021 |
| Firma estricta | Se rechaza P1363 de 64 bytes, bytes sobrantes tras la secuencia, longitud BER (forma larga o indefinida), enteros no mínimos o negativos, `r` o `s` fuera de `[1, n-1]`, relleno `=`, alfabeto estándar de base64, espacios y texto no canónico | `Es256VerifierTests` |
| `s` alta | **Se acepta.** Para toda firma válida `(r, s)`, `(r, n - s)` también lo es y ni Android ni el Secure Enclave normalizan `s`; rechazarlas descartaría casi la mitad de las firmas legítimas. Es inocuo: el hash del sobre (`envelopeSha256`) no cubre la firma y la idempotencia no depende de sus bytes. `SUPUESTO:` pendiente de confirmar en ADR-021 | `Es256VerifierTests` (firma de RFC 6979 con `s` alta natural) |
| Orden de los miembros del sobre | **Irrelevante.** El servidor reconstruye `JCS(envelope)` del JSON recibido (07 §4.3), así que un sobre reenviado con otro orden y la firma original sigue siendo válido. Los vectores `…-reordered-keys` están escritos con los miembros en orden inverso | `EnvelopeSignatureTests`, vectores `reordered-keys` |
| JCS restringido (05 §5.3) | Claves ASCII; valores `string`, entero seguro (\|n\| ≤ 2^53−1), booleano, `null`, objeto, arreglo. Sin flotantes, sin `-0`, sin claves duplicadas, sin sustitutos UTF-16 sueltos. Claves ordenadas por unidad de código UTF-16; escape mínimo (`"`, `\` y U+0000..U+001F: formas cortas `\b \t \n \f \r`, el resto `\u00xx` en hexadecimal minúscula); todo lo demás va literal en UTF-8, incluidos `< > &`, U+007F, U+2028, U+2029 y los caracteres no ASCII. Coincide con `json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False)` | `JcsConformanceTests`, `check_jcs_with_python.py` |
| Enlace de la atestación con el sobre | El sobre ya tiene `envelopeSha256` (SHA-256 de `UTF-8(JCS(envelope))`, 32 bytes, 64 hexadecimales en minúsculas). `clientDataHash` (App Attest, una aserción por marcaje) y `requestHash` (Play Integrity, solicitud estándar por marcaje) se derivan de **ese mismo digest** y se escriben **igual**: base64url **sin relleno** de los 32 bytes, es decir 43 caracteres ASCII sin `=`, `+` ni `/` (cumple el límite de 500 bytes de `requestHash`). Hay una sola codificación; la hexadecimal no se usa para esto en ningún lado. La atestación inicial de App Attest (`attestKey`) se ata a un reto del servidor, no a un sobre, y queda fuera de esta regla | `AttestationBindingTests` (cada vector positivo, más respuestas conocidas calculadas con Python: SHA-256(`abc`) → `ungWv48Bz-pBQUDeXa4iI7ADYaOWF3qctBD_YfIAFa0`) |
| Errores sin datos personales | Un error del JCS o del verificador lleva solo el `Kind` y el `Path` (por ejemplo `FloatingPointNumber at $.evidence.location.lat`), nunca un valor del sobre (coordenadas, enteros, comentarios) ni el mensaje del analizador de JSON, que cita el carácter y las claves. Cuando el problema es la **clave** (no ASCII, duplicada, con sustituto suelto) el `Path` es el del objeto que la contiene. Un nombre de clave solo aparece en el `Path` si parece un identificador (`[A-Za-z0-9_]`, hasta 64 caracteres); cualquier otro se sustituye por `<key>`. Mismo principio que `JcsError` de `packages/device-keys/src/jcs.ts` (solo `Kind` y `Path`; invariante 9 de CLAUDE.md), con un `Path` **más estricto** en .NET (véase el `SUPUESTO` al final) | `JcsConformanceTests` y `EnvelopeSignatureTests` (`HostileEnvelopes.cs`) |

## Esquema de un archivo

```json
{
  "format": "jornada-envelope-signature-vectors/v1",
  "source": "synthetic",
  "generator": "texto libre: qué lo produjo",
  "createdAt": "2026-11-14T09:10:26Z",
  "device": {
    "platform": "synthetic",
    "model": "dotnet-ecdsa-ephemeral",
    "osVersion": "n/a",
    "keyStorageLevel": "Synthetic",
    "appVersion": "n/a"
  },
  "publicKeyJwk": { "kty": "EC", "crv": "P-256", "x": "…", "y": "…" },
  "signatureFormat": "DER",
  "vectors": [
    {
      "id": "v001-clockin-online",
      "envelope": { "v": 1, "…": "…" },
      "jcs": "{\"appVersion\":\"…\"}",
      "jcsSha256": "64 caracteres hexadecimales en minúsculas",
      "signature": "base64url sin relleno de la firma DER"
    }
  ],
  "negative": [
    {
      "id": "n01-envelope-byte-altered",
      "kind": "envelope-byte-altered",
      "envelope": { "…": "…" },
      "signature": "…",
      "publicKeyJwk": { "…": "opcional: otra llave distinta de la del archivo" },
      "expect": "invalid"
    }
  ]
}
```

| Campo | Regla |
|---|---|
| `format` | Siempre `jornada-envelope-signature-vectors/v1`. |
| `source` | `synthetic` (firmado por una llave efímera de .NET) o `device` (exportado de un teléfono real). |
| `generator` | Texto libre: qué herramienta y versión produjo el archivo. |
| `createdAt` | RFC 3339 en UTC (`2026-11-14T09:10:26Z`). |
| `device.platform` | `synthetic`, `android` o `ios`. `synthetic` ⇔ `source = synthetic`. |
| `device.keyStorageLevel` | `StrongBox`, `TEE`, `SecureEnclave`, `Software` o `Synthetic` (solo en sintéticos). Android no reporta `SecureEnclave` ni iOS `StrongBox`/`TEE`. |
| `device.model`, `osVersion`, `appVersion` | Cadenas no vacías (`n/a` en sintéticos). |
| `publicKeyJwk` | Solo la llave **pública**, `{kty:"EC", crv:"P-256", x, y}` con coordenadas de 32 bytes en base64url sin relleno. Nunca el miembro `d`. |
| `signatureFormat` | Siempre `DER`. |
| `vectors[]` | Firmas que **deben verificar**: `envelope` (objeto), `jcs` (el JCS esperado), `jcsSha256` (SHA-256 de `UTF-8(jcs)`, hexadecimal en minúsculas) y `signature`. Los `id` son únicos. |
| `negative[]` | Casos que **no deben verificar**: `kind` (clasificación), `envelope`, `signature` (puede ser cadena vacía), `publicKeyJwk` opcional (sustituye la llave del archivo) y `expect: "invalid"`. |

`expect: "invalid"` significa "cualquier resultado distinto de `Valid`". Para los `kind` que genera el archivo sintético, la prueba exige además el estado exacto de la tabla siguiente (`VectorExpectations`), de modo que un problema de firma nunca se confunda con uno de llave o de sobre. Un `kind` que no esté en la tabla (por ejemplo, uno que invente el harness del teléfono) solo debe no verificar.

### Negativos del archivo sintético

| `kind` | Qué se altera | Estado esperado |
|---|---|---|
| `envelope-byte-altered` | un carácter del `employeeId` | `InvalidSignature` |
| `envelope-field-added` | un miembro extra en el sobre | `InvalidSignature` |
| `envelope-field-removed` | se quita `comment` | `InvalidSignature` |
| `envelope-timestamp-shifted` | un dígito de `time.deviceWallClock` (fechar hacia atrás o adelante) | `InvalidSignature` |
| `signature-bit-flipped` | un bit de `r` | `InvalidSignature` |
| `signature-other-key` | la firma es genuina pero se verifica con otra llave | `InvalidSignature` |
| `signature-swapped-from-other-envelope` | firma de otro sobre | `InvalidSignature` |
| `signature-p1363` | `r‖s` de 64 bytes (el formato no adoptado) | `MalformedSignature` |
| `signature-der-trailing-bytes` | un byte `0x00` tras la secuencia | `MalformedSignature` |
| `signature-empty` | cadena vacía | `MalformedSignature` |
| `signature-base64-padding` | base64url con `=` | `MalformedSignature` |
| `signature-standard-base64-alphabet` | `+` y `/` en lugar de `-` y `_` | `MalformedSignature` |
| `signature-whitespace` | salto de línea al final | `MalformedSignature` |
| `signature-ber-long-form-length` | longitud BER `81 LL` | `MalformedSignature` |
| `signature-der-non-minimal-integer` | `r` con un `00` sobrante | `MalformedSignature` |
| `signature-s-equals-order` | `s = n` | `MalformedSignature` |
| `signature-r-zero` | `r = 0` | `MalformedSignature` |
| `signature-truncated` | 3 bytes menos | `MalformedSignature` |
| `envelope-contains-float` | `accuracyM: 12.5` | `MalformedEnvelope` |
| `envelope-integer-out-of-safe-range` | `deviceSeq: 9007199254740993` | `MalformedEnvelope` |
| `envelope-non-ascii-key` | clave `señal` | `MalformedEnvelope` |
| `key-point-not-on-curve` | `y` alterada en la llave | `MalformedKey` |
| `key-wrong-curve` | `crv: "P-384"` | `MalformedKey` |

Los casos de llave con el escalar privado `d`, de sobres con claves duplicadas o con sustitutos sueltos no se guardan aquí (un JSON no puede declarar dos veces la misma clave de forma portable, y los archivos nunca llevan `d`): se prueban en memoria en `EcP256PublicKeyTests` y `JcsConformanceTests`.

## Sintéticos y de dispositivo

| | `source = "synthetic"` | `source = "device"` |
|---|---|---|
| Quién firma | Una llave P-256 **efímera** generada en .NET | La llave no exportable del teléfono (`@jornada/device-keys`: StrongBox, TEE o Secure Enclave) |
| Qué prueba | El canonicalizador y el verificador de .NET, y el contrato compartido | Que la firma **nativa** (Android/iOS) verifica en .NET: la interoperabilidad que pide BLK-F0-002 |
| ¿Cuenta para el go/no-go? | **No** | **Sí**, si el archivo cumple la compuerta de abajo (≥ 100 vectores válidos, ≥ 5 negativos, una copia alterada de cada vector rechazada y una llave pública que ningún otro archivo usa) |
| Nombre de archivo | `synthetic.json` | `device-<platform>-<modelo-slug>-<AAAAMMDD>.json` (por ejemplo `device-android-pixel-8-20261201.json`) |
| Cómo se obtiene | Se generó **una vez** y es golden (ver más abajo) | Lo exporta el harness del spike desde el teléfono |

### Compuerta de un archivo de dispositivo

Un archivo con `source = "device"` no se acepta por su propia palabra: un sintético renombrado como dispositivo y sin negativos no debe bastar. Las pruebas `Real_device_vector_files_*` de `GoldenVectorTests` (.NET) exigen, **por cada archivo de dispositivo**, lo siguiente (el lado TypeScript, `packages/device-keys/src/__tests__/vectors.test.ts`, repite al menos los umbrales de 100 firmas y de 5 negativos):

| Exigencia | Prueba en .NET |
|---|---|
| **≥ 100 firmas válidas** que verifican con la llave del archivo | `Real_device_vector_files_provide_at_least_100_valid_signatures_each` |
| **≥ 5 negativos** (mismo umbral que el lado TypeScript) | `Real_device_vector_files_carry_at_least_5_negative_vectors_each` |
| **Mutación en memoria de cada vector**: se cambia un carácter del sobre (el primero del primer valor de texto que empieza por letra o dígito ASCII) y, aparte, un bit de `r` de la firma, y el verificador debe responder `InvalidSignature` (no "mal formado"). Así "rechaza una alterada" se prueba con la firma que produjo el teléfono, no solo con los negativos que el archivo declara de sí mismo | `Real_device_vector_files_reject_a_tampered_copy_of_every_vector_signed_by_the_phone` |
| **`publicKeyJwk` distinto por archivo**: dos archivos con la misma llave son un dispositivo contado dos veces. `SUPUESTO:` la comparación incluye también los sintéticos, de modo que `synthetic.json` renombrado como dispositivo falla | `Real_device_vector_files_use_a_distinct_public_key_each` |

La misma mutación en memoria se ejecuta siempre sobre `synthetic.json` (`Tampering_a_synthetic_vector_in_memory_is_rejected_…`), así que esa lógica no queda sin ejercitar mientras no haya teléfono. Estas cuatro exigencias se validaron con archivos de dispositivo **simulados**, derivados del sintético en una copia fuera del repositorio (nunca se commitea un `device-*.json` simulado): con 100 válidos y ≥ 5 negativos pasa; con 99 falla; sin negativos o con 4 falla; con la misma llave en dos archivos, o con `synthetic.json` renombrado, falla.

Mientras no exista ningún archivo `device-*.json`, las **cuatro** pruebas anteriores aparecen **omitidas** (no pasan en silencio), cada una con el motivo "There are no real-device vectors yet" (los textos de aserción, omisión y error de las pruebas de C# están en inglés por la convención del repositorio). Esa omisión es la señal de que el criterio de 100 firmas **sigue sin cumplirse**.

## Cómo agregar vectores reales del teléfono

1. Corre el harness del spike (`packages/device-keys`) en el teléfono y exporta el JSON con el esquema de arriba: `source: "device"`, `device.platform`, modelo, versión del sistema, nivel de almacenamiento real de la llave y al menos 100 vectores positivos firmados por la llave del dispositivo. El `publicKeyJwk` es el que devuelve `getPublicKeyJwk`.
2. Copia el archivo a esta carpeta con el nombre `device-<platform>-<modelo-slug>-<AAAAMMDD>.json` (minúsculas, sin acentos; el `<platform>` del nombre debe coincidir con `device.platform`).
3. Corre `dotnet test --solution Jornada.slnx -c Release` (o `dotnet test --project tests/Jornada.DeviceKeys.Interop.Tests/Jornada.DeviceKeys.Interop.Tests.csproj -c Release`). Las pruebas descubren el archivo por glob; no hay que registrarlo en ningún lado.
4. Verifica que las cuatro omisiones desaparecieron y que el archivo pasa: esquema, JCS recalculado igual al del archivo, `jcsSha256`, el enlace `requestHash`/`clientDataHash` de cada vector, las 100 firmas válidas, al menos 5 negativos, la mutación en memoria de cada vector (`InvalidSignature`) y una llave pública distinta de la de cualquier otro archivo.
5. Opcional: `python3 -I tests/vectors/envelope-v1/check_jcs_with_python.py` repite la comprobación del JCS con la biblioteca estándar de Python.
6. Un archivo por dispositivo físico. El veredicto de ADR-021 cita la tabla de dispositivos que resulta de estos archivos (≥ 2 Android, uno de gama baja sin StrongBox, ≥ 1 iPhone).

Nunca copies un archivo que contenga el miembro `d` ni un bloque PEM: una prueba lo detecta y falla.

## Por qué la llave privada sintética no se guarda

La llave que firma `synthetic.json` se genera en memoria al crear el archivo y se descarta al terminar el generador. Solo se guarda su llave **pública** (JWK), que es lo único que necesita quien verifica. Razones:

- Una privada en el repositorio es un secreto en el repositorio (AGENTS.md y `.gitignore` lo prohíben), aunque sea "de prueba".
- Los vectores no necesitan que nadie vuelva a firmar: una firma es un valor fijo que se verifica con la pública.
- Así ninguna herramienta ni prueba puede, por descuido, usarla para firmar algo que parezca legítimo.

Consecuencia: `synthetic.json` no se puede "refrescar" parcialmente. Regenerarlo cambia la llave y **todas** las firmas, por lo que es un cambio de golden que el PR debe justificar (por ejemplo, un `v: 2` del sobre). El generador es una prueba explícita que además exige la variable de entorno:

```bash
JORNADA_REGENERATE_VECTORS=1 dotnet test --project tests/Jornada.DeviceKeys.Interop.Tests/Jornada.DeviceKeys.Interop.Tests.csproj \
  -c Release --explicit only --filter-method "*Regenerate_synthetic_envelope_vectors*"
```

Los sobres se generan con un generador pseudoaleatorio de algoritmo fijo (SplitMix64) y semilla fija, así que son reproducibles; solo cambian la llave, las firmas y `createdAt`. El propio generador comprueba su salida con el verificador antes de escribir (los 100 positivos verifican y cada negativo falla con el estado de la tabla anterior).

## Verificación cruzada independiente

`check_jcs_with_python.py` recalcula con `json.dumps(sort_keys=True, separators=(",", ":"), ensure_ascii=False)` el JCS de cada vector y lo compara con el campo `jcs`; comprueba también `jcsSha256`, que el `jcs` es un punto fijo, y que los negativos `envelope-*` fuera del dominio también lo estén para Python. Usa solo la biblioteca estándar, salida `0` (todo coincide) o `1` (diferencias o imposibilidad de verificar; falla cerrado) y mensajes en español. No verifica firmas (la biblioteca estándar no trae ECDSA). **No está conectado al CI**; lo decide el integrador.

```bash
python3 -I tests/vectors/envelope-v1/check_jcs_with_python.py
```

## Reutilización y ubicación

- **BLK-F1-003** aporta `Jornada.Verifier.Jcs.Canonicalize` y **BLK-F1-006** el `EnvelopeSignatureVerifier` definitivos; ambos deben pasar **estos mismos vectores**. La implementación de este spike (`tests/Jornada.DeviceKeys.Interop.Tests/Reference/`) es solo de referencia y local: no es la del producto.
- Esos dos bloques deben conservar además dos reglas que estas pruebas ya fijan: (1) un error del canonicalizador o del verificador lleva solo `Kind` y `Path`, nunca un valor del sobre (ver la fila "Errores sin datos personales"; `RejectedSubmission` y los registros de diagnóstico usan ese texto), y (2) `clientDataHash` y `requestHash` salen del mismo `envelopeSha256` con la codificación única de la fila "Enlace de la atestación con el sobre". `SUPUESTO:` el `Path` de la contraparte TypeScript (`jcs.ts`) escribe tal cual los nombres de clave ASCII; la referencia .NET sustituye por `<key>` los que no parecen un identificador. Coinciden para todas las claves reales del sobre; la diferencia solo aparece con claves hostiles.
- `SUPUESTO:` 07 §4.3 ubica los vectores en `tests/Jornada.Verifier.Tests/vectors/envelope-v1/`. Mientras ese proyecto no exista, viven aquí, en `tests/vectors/envelope-v1/`. Al crear el proyecto del verificador se mueve la carpeta completa (y se ajusta `VectorFile.RelativeDirectory` en las pruebas).
- La app ejecuta los mismos archivos en CI desde `packages/device-keys` (07 §4.3); el esquema es deliberadamente simple (JSON plano, firmas en base64url) para que TypeScript lo lea sin dependencias.
- `SUPUESTO:` `.gitattributes` fija `-text` solo para `tests/Jornada.Verifier.Tests/vectors/**`. Los archivos de esta carpeta no dependen de los fines de línea (el `jcs` es una cadena JSON escapada y `eol=lf` ya normaliza el resto), pero cuando se mueva la carpeta conviene que quede cubierta por esa regla.
