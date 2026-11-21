# @jornada/device-keys

Llaves de dispositivo, firma de marcajes, atestación y reloj monotónico para el marcaje sin conexión de Checador Digital (`05-arquitectura.md` §6.1 y §6.2, ADR-005, `07-api.md` §4.3).

> **Este paquete es un SPIKE de BLK-F0-002.** Su propósito es demostrar en dispositivos reales que la firma sin conexión y la hora confiable funcionan, y decidir _go/no-go_ en el ADR-021. La capa TypeScript de este paquete está probada con un módulo nativo **falso**; **nada de lo que depende de hardware real está verificado** (véase [Límites](#límites)).

## Qué contiene

| Parte                            | Dónde                                         | Estado en este spike                                                       |
| -------------------------------- | --------------------------------------------- | -------------------------------------------------------------------------- |
| API TypeScript (este README)     | `src/`                                        | Probada con un módulo nativo falso; sin verificar en dispositivo           |
| Módulo nativo Android (Kotlin)   | `android/` (paquete `com.jornada.devicekeys`) | Sin verificar en dispositivo                                               |
| Módulo nativo iOS (Swift)        | `ios/` (módulo `JornadaDeviceKeysModule`)     | Sin verificar en dispositivo                                               |
| App de arnés para el dispositivo | `example/`                                    | Lista para correr en teléfonos; la corrida real es manual                  |
| Configuración de autolinking     | `expo-module.config.json`                     | Descubierta por `expo-modules-autolinking` (véase `node-linker` más abajo) |

Sin paso de compilación: `package.json` exporta `src/index.ts` directamente, igual que `packages/shared`, y Metro compila el código fuente. Requiere un _development build_: **no funciona en Expo Go ni en web** (el módulo nativo no existe ahí y las funciones rechazan con `E_NATIVE_MODULE_UNAVAILABLE`).

## API

Todas las funciones son `async` (devuelven `Promise` y nunca lanzan de forma síncrona). Todo binario viaja en **base64url sin relleno**, salvo los certificados de Key Attestation (base64 estándar con relleno, DER).

| Función                                                                                                                             | Qué hace                                                                                                                                                                                                                                                           |
| ----------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `generateKey(alias, { attestationChallenge?, preferStrongBox = true, requireHardware = false })`                                    | Crea un par EC P-256 **no exportable**, sin pedir biometría para firmar. Idempotente: si el alias existe devuelve la llave existente con `created: false`.                                                                                                         |
| `hasKey(alias)` / `deleteKey(alias)`                                                                                                | Existencia y borrado (el borrado es idempotente).                                                                                                                                                                                                                  |
| `getPublicKeyJwk(alias)`                                                                                                            | JWK `{ kty: "EC", crv: "P-256", x, y }` (`E_KEY_NOT_FOUND` si no existe).                                                                                                                                                                                          |
| `getKeyStorageLevel(alias)`                                                                                                         | `"StrongBox" \| "TEE" \| "SecureEnclave" \| "Software"`. `Software` es la ruta `WeakKeyStorage` (05 §6.1, 08 RR-12).                                                                                                                                               |
| `sign(alias, messageBase64Url)`                                                                                                     | ES256: ECDSA P-256 con SHA-256. El mensaje son los bytes UTF-8 de `JCS(envelope)`; el módulo calcula el SHA-256 y devuelve la firma **DER** en base64url. Nunca devuelve P1363.                                                                                    |
| `signDigest(alias, digestBase64Url)`                                                                                                | **EXPERIMENTAL.** Firma un digest SHA-256 de 32 bytes ya calculado. Si el hardware no lo admite: `E_UNSUPPORTED`. El camino de producción es `sign`.                                                                                                               |
| `getKeyAttestation(alias)`                                                                                                          | Solo Android. Cadena de certificados de Key Attestation (hoja primero), con el _challenge_ dado al crear la llave. iOS: `E_UNSUPPORTED_PLATFORM`.                                                                                                                  |
| `requestIntegrityToken({ requestHash, cloudProjectNumber })`                                                                        | Solo Android. Play Integrity, **solicitud estándar** con `requestHash` (texto de hasta 500 bytes).                                                                                                                                                                 |
| `appAttestIsSupported()` / `appAttestGenerateKey()` / `appAttestAttestKey(keyId, hash)` / `appAttestGenerateAssertion(keyId, hash)` | Solo iOS. App Attest. `hash` es el SHA-256 (32 bytes, base64url) de los datos del cliente. Android: `E_UNSUPPORTED_PLATFORM`.                                                                                                                                      |
| `getMonotonicNs()` / `getBootId()` / `getClockSnapshot()`                                                                           | Reloj monotónico **que incluye el reposo profundo**, identificador de arranque y reloj de pared leídos juntos. `monotonicNs` es una **cadena** decimal (supera 2^53 tras ~104 días).                                                                               |
| `signEnvelope(alias, envelope, deps?)`                                                                                              | `JCS(envelope)` → UTF-8 → `sign` → `{ envelope, signature, jcs, envelopeSha256 }`.                                                                                                                                                                                 |
| `deriveAttestationBinding(envelopeSha256)`                                                                                          | Función **pura**. De `envelopeSha256` (hexadecimal, 64 caracteres) deriva `{ requestHash, clientDataHash }`: el mismo valor, base64url sin relleno de los 32 bytes (43 caracteres). Véase [Atadura de la atestación al sobre](#atadura-de-la-atestación-al-sobre). |

Además se exportan: `deriveAttestationBinding`, `canonicalizeJcs`, `encodeBase64Url` / `decodeBase64Url`, `parseDerEcdsaSignature`, las funciones de reloj (`detectReboot`, `compareMonotonicWithWallClock`, ...), `assertSqlCipherAvailable` / `isPlainSqliteHeader`, `DeviceKeysError` y `setNativeModuleForTesting`.

### Ejemplo

```ts
import { generateKey, signEnvelope, getClockSnapshot } from '@jornada/device-keys';

// Al vincular el dispositivo (el servidor entrega el challenge de atestación, en base64url).
const { publicKeyJwk, keyStorageLevel, created } = await generateKey('primary', {
  attestationChallenge,
  requireHardware: false, // true: rechaza con E_NO_SECURE_HARDWARE en lugar de crear una llave de software
});

// Al marcar: los tiempos salen de una sola lectura del reloj.
const clock = await getClockSnapshot(); // { monotonicNs: "812345678901234", bootId: "57", wallClockEpochMs }

// `envelope` sigue 05 §6.2 (coordenadas y monotonicNs como STRING; sin flotantes).
const signed = await signEnvelope('primary', envelope);
// signed.envelope        copia exacta de lo que se firmó: envíe ESTE objeto
// signed.signature       DER en base64url sin relleno
// signed.envelopeSha256  SHA-256 en hexadecimal minúsculas de UTF-8(JCS(envelope))
await api.post('/sync/punches', {
  items: [{ envelope: signed.envelope, signature: signed.signature }],
});
```

### Errores

Todo falla con `DeviceKeysError`, que tiene `code`. Los códigos del contrato nativo son: `E_INVALID_ARGUMENT`, `E_KEY_NOT_FOUND`, `E_NO_SECURE_HARDWARE`, `E_UNSUPPORTED`, `E_UNSUPPORTED_PLATFORM`, `E_ATTESTATION_FAILED`, `E_INTEGRITY_FAILED`, `E_SIGN_FAILED`, `E_KEY_GENERATION_FAILED`, `E_KEYSTORE_FAILURE` (10 códigos). `E_KEYSTORE_FAILURE` es "el almacén de llaves de la plataforma (Android Keystore / Keychain de iOS) falló al consultar, leer o borrar una llave"; **no** se usa en `sign` (que conserva `E_SIGN_FAILED`) ni en `generateKey` (`E_KEY_GENERATION_FAILED`). La capa TypeScript agrega tres que **no** vienen del módulo nativo:

- `E_NATIVE_MODULE_UNAVAILABLE`: el módulo `JornadaDeviceKeys` no está enlazado (Expo Go, web, o un binario sin el módulo).
- `E_INVALID_NATIVE_RESPONSE`: el módulo nativo respondió algo que rompe el contrato (por ejemplo, una firma que no es DER).
- `E_UNKNOWN_NATIVE_ERROR`: falla nativa fuera del contrato. Su mensaje es genérico y el error original queda solo en `cause` (no registrar `cause` en producción).

Los mensajes de error nunca incluyen material de llave, tokens ni datos personales; los errores de JCS nombran la **ruta** del valor (`$.evidence.location.accuracyM`), nunca el valor.

## Formato de firma y JCS (decisión de BLK-F0-002)

- **Ruta de producción: `sign(mensaje)`.** El módulo calcula el SHA-256 **adentro** y firma ES256 sobre los bytes UTF-8 de `JCS(envelope)` (`07-api.md` §4.3). **SUPUESTO:** el plan dice `sign(sha256)` (10 §3.1, 05 §6.1), pero `sign(mensaje)` es compatible con 07 §4.3 y no obliga a la llave a aceptar `DIGEST_NONE`. `signDigest(digest32)` es **experimental** y solo mide la variante con digest ya calculado que menciona el plan; si el ADR-021 no la adopta, se retira. Las firmas con `s` alta se aceptan (README de `tests/vectors/envelope-v1`, tabla "Decisiones que estos vectores fijan").
- **Firma:** ECDSA P-256 con SHA-256 sobre `UTF-8(JCS(envelope))`, en **DER** (ASN.1 `SEQUENCE { r, s }`, X9.62 / RFC 3279) y base64url sin relleno, como dice `07-api.md` §4.3. Android (`SHA256withECDSA`) entrega DER, CryptoKit ofrece `derRepresentation` y .NET lo verifica con `DSASignatureFormat.Rfc3279DerSequence`; el spike lo confirma con vectores de dispositivo, que **aún no existen** (véase [Límites](#límites)). **No se adopta IEEE P1363.** La capa TypeScript rechaza cualquier firma que no sea DER canónico de P-256 (`parseDerEcdsaSignature`).
- **JCS restringido** (RFC 8785 limitado, 05 §5.3): claves ASCII; valores cadena, entero seguro (|n| ≤ 2^53−1), booleano, `null`, objeto y arreglo. **Sin flotantes**, sin `-0`, sin `NaN`/`Infinity`, sin `undefined`/función/`bigint`/`Date`, sin sustitutos UTF-16 sueltos. Claves ordenadas por unidad de código UTF-16. Escape mínimo (solo `"`, `\` y los controles U+0000..U+001F, en forma corta o `\u00xx` en minúsculas); todo lo demás va literal en UTF-8. En ese dominio coincide con `json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False)` de Python.
- Un objeto JavaScript no puede tener claves duplicadas, así que "sin claves duplicadas" se cumple por construcción; solo debe imponerlo quien analice **texto** JSON (este paquete no lo hace).
- `signEnvelope` devuelve una **copia** del sobre reconstruida desde el JCS firmado. Se envía ese objeto, no el original: así lo enviado y lo firmado no pueden divergir.

## Atestación atada al sobre (decisión de BLK-F0-002)

El sobre ya tiene un digest: `envelopeSha256` = SHA-256 de los bytes UTF-8 de `JCS(envelope)`, en hexadecimal minúsculas (64 caracteres). **Las dos entradas de la atestación por marcaje se derivan de ESE mismo digest y con UNA sola codificación** (base64url sin relleno de los 32 bytes, 43 caracteres ASCII; no se usa hexadecimal en ningún lado):

| Plataforma | Entrada                                                                                | Valor                                                                             |
| ---------- | -------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------- |
| Android    | `requestHash` de la solicitud estándar de Play Integrity (límite: 500 bytes; 43 caben) | `deriveAttestationBinding(envelopeSha256).requestHash`                            |
| iOS        | `clientDataHash` de la _assertion_ de App Attest, una por marcaje                      | `deriveAttestationBinding(envelopeSha256).clientDataHash` (igual que el anterior) |

El servidor recalcula `JCS(envelope)` del JSON que recibió (07 §4.3), aplica el mismo SHA-256 y la misma función, y compara con `requestDetails.requestHash` del veredicto o con el `clientDataHash` que firma la _assertion_: un token o una _assertion_ que no se hizo para ESE sobre no coincide. La entrada es estricta (hexadecimal minúsculas de 64 caracteres; cualquier otra cosa falla con `E_INVALID_ARGUMENT` y un mensaje que no repite el valor). La prueba compara, para **cada** vector positivo de `tests/vectors/envelope-v1/*.json`, con una derivación independiente hecha con `node:crypto`, y usa el vector conocido SHA-256("abc") → `ungWv48Bz-pBQUDeXa4iI7ADYaOWF3qctBD_YfIAFa0`.

**Fuera de esta función:** la atestación **inicial** de App Attest (`appAttestAttestKey`, una por instalación) se ata a un _challenge_ del servidor, no a un sobre; su `clientDataHash` es el SHA-256 de ese _challenge_. El arnés (`example/`) simula ese _challenge_ porque no tiene servidor.

## Reloj monotónico

`src/clock.ts` son funciones puras sobre `ClockSnapshot { monotonicNs, bootId, wallClockEpochMs }`; no hay `Date.now()` oculto (ESLint lo prohíbe en `src/`). El monotónico es una cadena decimal y se calcula con `BigInt`.

- `detectReboot(prev, cur)`: `true` si cambia `bootId` **o** el monotónico actual es **menor** que el último guardado (05 §6.1). En iOS el `bootId` deriva del reloj de pared, por eso la regresión del contador es la comprobación que no se engaña moviendo el reloj.
- `compareMonotonicWithWallClock(start, end, toleranceMs = 2000)`: es el criterio "con el teléfono en reposo 2 h, el delta monotónico coincide con el reloj de pared ± 2 s". Devuelve `differenceMs = wallDeltaMs − monotonicDeltaMs` (con signo). Si hubo reinicio, `withinTolerance` es `false` y `rebootDetected` es `true`.
- **Este paquete no calcula la hora de un marcaje.** RN-007 (`HasUsableAnchor`, `timeToken`, 14 días, `receivedAt`, `min(·, receivedAt)`) es de BLK-F1-006 y la estimación la hace el **servidor**. El paquete solo expone `monotonicNs` y `bootId` (AI-01 §4.6). `cp30AnchorArithmetic` de `src/clock.ts` reproduce la aritmética del caso CP-30 de `03-reglas-de-negocio.md` (ancla 08:00:00 + delta monotónico de 2 h = 10:00:00; sesgo de 1,800 s; con reinicio, no verificable) **solo para las pruebas unitarias**: está marcada `@internal`, **no se exporta** desde `index.ts` y su resultado se llama `anchorPlusDeltaEpochMs` a propósito (no es una hora confiable ni certificada).

## SQLCipher

`assertSqlCipherAvailable(db)` ejecuta `PRAGMA cipher_version` y lanza `SqlCipherUnavailableError` si no hay versión: sin SQLCipher compilado, `PRAGMA key` no falla y la base queda **sin cifrar** (05 §6.3). También falla cerrado si la consulta misma falla. `isPlainSqliteHeader(bytes)` es `true` si los primeros 16 bytes son `"SQLite format 3\0"`; un archivo cifrado con SQLCipher no debe tenerlos. El paquete no importa `expo-sqlite`: `db` es cualquier objeto con `getFirstAsync(source)`.

## Cómo se prueba

Desde la raíz del repositorio (Node 24, pnpm 10):

```bash
pnpm install --frozen-lockfile
pnpm --filter @jornada/device-keys typecheck
pnpm --filter @jornada/device-keys lint
pnpm --filter @jornada/device-keys test
```

Las pruebas de Vitest (`src/__tests__/`) no necesitan teléfono. Un módulo nativo **falso** (`fake-native.ts`) firma con llaves P-256 reales de `node:crypto`, de modo que se verifica que la capa TypeScript envía los bytes correctos y valida argumentos, resultados y errores. `expo-modules-core` se sustituye por un resguardo (`vitest.config.ts`) porque importa `react-native`.

| Área                  | Qué demuestran las pruebas                                                                                                                                                                                                                                    |
| --------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `jcs`                 | Valores de oro producidos con Python; un segundo oráculo independiente sobre 500 documentos generados; rechazos (flotantes, enteros fuera de rango, `-0`, claves no ASCII, sustitutos sueltos, no JSON).                                                      |
| `base64url`, `utf8`   | Estricto: sin relleno, sin alfabeto estándar, forma canónica; coincide con Node.                                                                                                                                                                              |
| `der`                 | Firmas DER reales de OpenSSL aceptadas; P1363 real y casos malformados rechazados.                                                                                                                                                                            |
| `clock`               | Reinicio, regresión del contador, tolerancia de ±2 s (incluyente), precisión sobre 2^53 ns y CP-30.                                                                                                                                                           |
| `sqlcipher`           | Con dobles de base de datos: versión presente, ausente, malformada y consulta que falla.                                                                                                                                                                      |
| `attestation-binding` | `requestHash` y `clientDataHash` derivados de `envelopeSha256` para cada vector positivo de `tests/vectors/envelope-v1`, contra `node:crypto`; vector conocido de SHA-256("abc"); entradas inválidas (mayúsculas, 63 y 65 caracteres, no hexadecimal, vacío). |
| `api`, `envelope`     | Validación de argumentos, mapeo de errores, que `sign` reciba el base64url del UTF-8 del JCS, y que la firma DER verifique con la llave pública y falle con un sobre alterado.                                                                                |
| `vectors`             | Interoperabilidad: JCS y SHA-256 recalculados, firmas DER de `tests/vectors/envelope-v1/*.json` verificadas con `node:crypto`, negativos rechazados.                                                                                                          |

`src/__tests__/vectors.test.ts` lee `tests/vectors/envelope-v1/*.json` (los vectores sintéticos de .NET y, cuando existan, los exportados de teléfonos reales por el arnés `example/`), recalcula el JCS y su SHA-256 con el canonicalizador de este paquete, **verifica con `node:crypto`** la firma DER de cada vector positivo y comprueba que cada negativo **no** verifica: es la prueba de interoperabilidad TypeScript ↔ .NET ↔ Python sobre los mismos bytes. Mientras no haya archivos `device-*.json`, la comprobación de las 100 firmas de dispositivo aparece **omitida** (igual que en .NET): el criterio sigue sin cumplirse.

## Declaración de reutilizable (para BLK-F1-0xx)

El plan pide declarar si el código del spike es reutilizable. Declaración honesta, **condicionada al veredicto _go/no-go_ del ADR-021**: si el veredicto es _no-go_ y se adopta el plan B (otro módulo OSS, un especialista nativo o llave de software con `WeakKeyStorage`), la forma de `generateKey`/`sign` puede cambiar y la capa TypeScript se adapta.

| Pieza                                                                                               | Veredicto                      | Nota                                                                                                                                                                                                                                                                                                                                |
| --------------------------------------------------------------------------------------------------- | ------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `jcs.ts`, `base64url.ts`, `utf8.ts`, `der.ts`                                                       | **Reutilizable** tal cual      | Puras, sin dependencias de plataforma, con pruebas de conformidad. Las usará `packages/offline-queue`.                                                                                                                                                                                                                              |
| `errors.ts`, `validation.ts`, `api.ts`, `native.ts`, `types.ts`                                     | **Reutilizable** con ajustes   | La forma depende del contrato nativo y del veredicto; los límites (alias, 128 bytes de _challenge_) son `SUPUESTO:` por confirmar en dispositivo.                                                                                                                                                                                   |
| `envelope.ts` (`signEnvelope`)                                                                      | **Reutilizable**               | Es el camino de producción; el sobre concreto (`PunchEnvelope`) lo define BLK-F1-0xx.                                                                                                                                                                                                                                               |
| `clock.ts`: `detectReboot`, `monotonicDeltaNs`, `compareMonotonicWithWallClock`, `parseMonotonicNs` | **Reutilizable**               | Aritmética de 05 §6.1.                                                                                                                                                                                                                                                                                                              |
| `clock.ts`: `cp30AnchorArithmetic` (interna, no exportada)                                          | **Descartable**                | Solo aritmética de ejemplo de CP-30 para las pruebas; BLK-F1-006 implementa RN-007 completo (en el servidor, con la tabla de decisión).                                                                                                                                                                                             |
| `attestation-binding.ts` (`deriveAttestationBinding`)                                               | **Reutilizable** tal cual      | Pura. Fija la codificación única de `requestHash` y `clientDataHash` a partir de `envelopeSha256`; el servidor de BLK-F1 debe usar la misma derivación.                                                                                                                                                                             |
| `sqlcipher.ts`                                                                                      | **Reutilizable**               | La guarda de arranque de la cola (05 §6.3).                                                                                                                                                                                                                                                                                         |
| `signDigest`                                                                                        | **Descartable / experimental** | Existe para medir si cada nivel (StrongBox, TEE, Secure Enclave) admite firmar un digest prehasheado. El camino de producción es `sign(mensaje)`.                                                                                                                                                                                   |
| Módulo Android: `ENABLE_PREHASH_SIGNING` (`DeviceKeyStore.kt`)                                      | **Apagar antes de BLK-F1**     | Está en `true` durante el spike para poder medir `signDigest` por nivel, pero entonces toda llave nueva se crea con `DIGEST_NONE` además de `DIGEST_SHA256`, lo que **amplía lo que la llave y su atestación autorizan** (privilegio mínimo). **Antes de BLK-F1 debe ponerse en `false`** salvo que el ADR-021 adopte `signDigest`. |
| `setNativeModuleForTesting`, `__tests__/fake-native.ts`, el resguardo de `expo-modules-core`        | **Reutilizable como utilería** | Para las pruebas de `offline-queue`.                                                                                                                                                                                                                                                                                                |
| App `example/` (arnés)                                                                              | **Descartable**                | Instrumento del spike; no se publica.                                                                                                                                                                                                                                                                                               |

## Dependencias

- `@noble/hashes` 2.x (MIT, sin dependencias, con _provenance_ de npm): SHA-256 en JavaScript para `envelopeSha256`, porque Hermes no trae `crypto.subtle` de forma garantizada y así el resultado es igual en Hermes y en Node. Solo se importa `sha2.js`. **SUPUESTO:** funciona en Hermes (se compila con Metro para Android e iOS; no se ejecutó en un teléfono).
- Pares: `expo`, `expo-modules-core`, `react-native` (SDK 58 de ADR-017); versiones en el catálogo de `pnpm-workspace.yaml`.

## Decisión: `node-linker` (resuelta en BLK-F0-002)

`ADR-017` y `05` §15.1 dicen "`node-linker=hoisted` si Metro lo requiere (validar en el spike)". **No hace falta: se queda el enlazador aislado por defecto de pnpm.** Evidencia (2026-11-14, Expo SDK 58, Metro 0.87, pnpm 10.28, Linux), con la app de arnés `example/` como miembro del _workspace_ y **sin** `node-linker=hoisted`:

- `expo export --platform android` y `--platform ios` terminan bien (717 y 719 módulos, paquete Hermes de 1.9 MB) y el paquete contiene el código de `@jornada/device-keys` y de la app.
- `expo prebuild --no-install` genera `android/` e `ios/`; el _plugin_ de SQLCipher deja `expo.sqlite.useSQLCipher=true` en `gradle.properties` y `"expo.sqlite.useSQLCipher": "true"` en `Podfile.properties.json`, y el _entitlement_ de App Attest queda en el `.entitlements`.
- El autolinking encuentra el paquete a través del enlace simbólico del _workspace_ (`:jornada-device-keys` en Gradle apunta a `packages/device-keys/android`), y Gradle compila el Kotlin con el módulo real de Expo (véase `docs/android-notes.md`).
- Por qué funciona sin configuración: `getDefaultConfig(__dirname)` de Expo detecta el monorepo (agrega `<app>/node_modules` y `<raíz>/node_modules` a las rutas de resolución y vigila los paquetes del _workspace_), y Metro sigue los enlaces simbólicos. `metro.config.js` del arnés no agrega nada más.
- **`@babel/runtime` no es dependencia.** Una prueba anterior de este spike (Metro suelto, sin la app) falló por `@babel/runtime/helpers/asyncToGenerator`; dentro de la app real no ocurre: `babel-preset-expo` para Hermes no transforma `async`/`await` ni importa ayudantes de `@babel/runtime` (el paquete exportado no contiene ninguna referencia a `asyncToGenerator`). Se comprobó quitando el enlace de `@babel/runtime` del paquete y de la app, por separado y juntos: `expo export` siguió funcionando. Por eso se quitó de `dependencies` y del catálogo.
- **No verificado:** que la app arranque en un teléfono (no hay teléfonos) ni el empaquetado de `apps/mobile` y `apps/kiosk` (aún no existen): al crearlos conviene repetir `expo export` y, solo si Metro no resuelve un paquete, probar `node-linker=hoisted` (línea comentada en `.npmrc`).

## Límites

**Nada de lo siguiente se pudo verificar en el entorno de desarrollo** (Linux en la nube, sin teléfonos, sin emuladores con hardware seguro y sin Xcode). Está implementado en la capa TypeScript y listo para ejecutarse en el arnés `example/`, pero **no hay evidencia de que funcione en dispositivo**:

- Llaves en StrongBox, TEE y Secure Enclave, y el nivel de almacenamiento que reporta cada dispositivo.
- Que `sign` devuelva DER en dispositivo y que .NET verifique ≥ 100 firmas de un teléfono real (los vectores `source: "device"`).
- Key Attestation real (cadena hasta la raíz de Google), Play Integrity (cuota incluida) y App Attest.
- `signDigest`: si cada nivel de hardware admite firmar un digest prehasheado.
- El reloj monotónico tras 2 h en reposo profundo, y la detección de un reinicio real.
- SQLCipher con `expo-sqlite` compilado, y que el archivo cifrado no tenga la cabecera de SQLite.
- Que `@noble/hashes` corra en Hermes (solo se verificó que Metro lo empaqueta).

**Limitación conocida (Android 9 a 11, API < 31):** `KeyInfo` no distingue StrongBox de TEE antes de la API 31, así que `getKeyStorageLevel` puede decir `TEE` para una llave que `generateKey` creó en StrongBox. No se persiste estado; el arnés lo tolera (T1 lo registra como `consistency.levelUnderstated`) y la fuente de verdad del nivel es el `attestationSecurityLevel` de la Key Attestation, que valida el servidor.

**Atestación, lo que falta del lado del servidor (BLK-F1):** el arnés solo hace comprobaciones estructurales por búsqueda de bytes (el _challenge_ y el punto `04 ‖ x ‖ y` de `getPublicKeyJwk` aparecen en la hoja). No hay un analizador X.509 en este paquete: comparar el `SubjectPublicKeyInfo` de la hoja con la JWK, validar la cadena hasta las raíces de Google y leer el nivel de seguridad de la extensión es tarea del servidor.

`SUPUESTO:` **SEC-012, SEC-014, SEC-015 y SEC-039 NO se registran en `tools/gates/implemented-sec.txt`** hasta que haya evidencia de dispositivo: este spike es prueba de concepto y registrarlos haría que la compuerta TST-093 diera por implementado algo que no está verificado en teléfonos. Se registran, con evidencia fechada en `docs/security/evidence/`, cuando se corran las pruebas de dispositivo de `docs/development/blk-f0-002-guia-de-dispositivos.md`.

`SUPUESTO:` los códigos `E_NATIVE_MODULE_UNAVAILABLE`, `E_INVALID_NATIVE_RESPONSE` y `E_UNKNOWN_NATIVE_ERROR` son solo de la capa TypeScript y no forman parte del contrato nativo de BLK-F0-002; es la opción más conservadora (un módulo mal enlazado o una respuesta inválida fallan de forma explícita en lugar de pasar).

`PREGUNTA ABIERTA:` ¿el límite de 128 bytes del _challenge_ de atestación (documentado para `KeyGenParameterSpec.Builder#setAttestationChallenge`) y el alfabeto del alias (`[A-Za-z0-9._-]`, 1 a 64) deben fijarse en el contrato o relajarse según lo que se vea en los dispositivos? Mientras tanto se usan los valores conservadores.
