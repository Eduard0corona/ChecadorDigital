# Notas del módulo nativo Android de `@jornada/device-keys`

Spike de BLK-F0-002 (`10-plan-de-implementacion.md`, ADR-005, `05-arquitectura.md` §6.1 a §6.5, `07-api.md` §4.3). Este documento describe el código Kotlin de `packages/device-keys/android/`: qué API de Android usa y por qué, qué se espera de cada nivel de almacenamiento de llaves, y qué **no** se ha podido verificar sin un teléfono.

> **Estado honesto.** El código está escrito y revisado contra la documentación oficial y contra el código fuente real de `expo-modules-core` 58.0.30, pero **no se ha ejecutado en ningún dispositivo**. Lo que depende de hardware real (StrongBox, TEE, Key Attestation contra una raíz de Google, Play Integrity, reposo de 2 h, reinicio) está implementado y listo para correr, y está listado en la sección 2 como no verificado. Nada de este documento afirma que algo funcione en un teléfono.

Documentación oficial consultada el **2026-11-14** (fecha del entorno de trabajo). Entre paréntesis, la fecha "Last updated" que mostraba cada página ese día.

## 1. Archivos

| Archivo (bajo `packages/device-keys/android/`)                                      | Qué contiene                                                                                                                                                                                                                                                                |
| ----------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `build.gradle`                                                                      | Plantilla de módulo Expo de SDK 58 (`expo-module-gradle-plugin`), namespace `com.jornada.devicekeys`, dependencia `com.google.android.play:integrity:1.6.0`, `canBePublished false`.                                                                                        |
| `src/main/AndroidManifest.xml`                                                      | Vacío: ningún permiso.                                                                                                                                                                                                                                                      |
| `src/main/java/com/jornada/devicekeys/DeviceKeysModule.kt`                          | Definición del módulo Expo `JornadaDeviceKeys`: todas las funciones del contrato, el paso a `Dispatchers.IO` y la conversión de errores a `CodedException`.                                                                                                                 |
| `DeviceKeyStore.kt`                                                                 | Android Keystore: generación con StrongBox y TEE, nivel real con `KeyInfo`, firma DER, Key Attestation.                                                                                                                                                                     |
| `PlayIntegrityClient.kt`                                                            | Play Integrity, solicitud estándar (`prepareIntegrityToken` y `request`).                                                                                                                                                                                                   |
| `DeviceClock.kt`                                                                    | `elapsedRealtimeNanos`, `BOOT_COUNT` y la lectura conjunta.                                                                                                                                                                                                                 |
| `Arguments.kt`, `Base64Codec.kt`, `DerEcdsa.kt`, `EcJwk.kt`, `DeviceKeysFailure.kt` | Piezas de Kotlin puro (sin Android) para poder probarlas en la JVM: validación de argumentos (incluidas las opciones de `generateKey` y el mensaje no vacío de `sign`), base64url estricto, verificación estructural de DER, JWK y la lista cerrada de 10 códigos de error. |
| `Records.kt`                                                                        | El objeto de opciones de `requestIntegrityToken`. Las opciones de `generateKey` **no** son un `Record` (sección 10, "Validación de argumentos").                                                                                                                            |
| `src/test/.../*Test.kt`                                                             | 27 pruebas JUnit de la JVM sobre las piezas de Kotlin puro (`ArgumentsTest`, `Base64CodecTest`, `DerEcdsaAndJwkTest`, `ErrorCodesTest`).                                                                                                                                    |
| `src/androidTest/.../DeviceKeyStoreInstrumentedTest.kt`                             | Pruebas instrumentadas **opcionales** que usan el Keystore real (sección 12).                                                                                                                                                                                               |

El contrato de la API (nombres, formas, códigos de error) es el de `src/types.ts` y `src/errors.ts`. El contrato tiene 10 códigos nativos, incluido el código común `E_KEYSTORE_FAILURE` (sección 10).

## 2. Qué se verificó aquí y qué no

### Verificado con compiladores sueltos (Linux, sin Android SDK ni teléfono)

| Qué                                                       | Cómo                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                    |
| --------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Las pruebas JVM de las piezas de Kotlin puro pasan        | Compiladas con `kotlin-compiler-embeddable` 2.2.21 y ejecutadas con `JUnitCore` (JUnit 4.13.2). Comparan contra la implementación EC de la propia JVM: DER frente a P1363, coordenadas JWK de 32 bytes que reconstruyen una llave que verifica una firma, vectores de RFC 4648. Se comprobó con tres mutantes que las pruebas los detectan. Esta verificación con compiladores sueltos es previa a la de Gradle y no se repitió con el código final: la vigente es la de Gradle (siguiente subsección). |
| El código principal compila sin errores ni advertencias   | `kotlinc` 2.2.21 con `-Werror -Wextra` contra `android-all` de Robolectric (API 34), los `classes.jar` reales de `play-services-tasks` 18.2.0, `play-services-basement` 18.9.0 e `integrity` 1.6.0 (Google Maven), `kotlinx-coroutines` 1.10.2 y **stubs** de `expo-modules-core` que copian las firmas del código fuente real.                                                                                                                                                                         |
| La prueba instrumentada compila                           | Mismo comando, con acceso "amigo" a los `internal` del módulo.                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| Las firmas de Android y de Play Integrity son las que usé | `javap` sobre `android-all` y sobre el AAR de Play Integrity 1.6.0. Los niveles de API de `KeyGenParameterSpec`, `KeyInfo`, `KeyProperties`, `StrongBoxUnavailableException`, `KeyStoreException`, `SystemClock` y `Settings.Global` se leyeron en la referencia oficial; los del proveedor `AndroidKeyStore` (18) y de los algoritmos de `Signature` (23) vienen de la documentación de Keystore y no se releyeron.                                                                                    |
| `build.gradle` y el manifiesto tienen sintaxis válida     | Análisis con el `GroovyShell` de Gradle 8.14.3 y como XML. **No** se evaluó con Gradle real: AGP necesita el Android SDK.                                                                                                                                                                                                                                                                                                                                                                               |

Los stubs de Expo sólo comprueban que mis llamadas encajan con las firmas que copié. La verificación definitiva es la compilación con Gradle y el `expo-modules-core` real, que se hizo después (siguiente subsección).

### Verificado con Gradle real (2026-11-14)

El proyecto Android que genera `expo prebuild` del arnés (`packages/device-keys/example`), en una copia fuera del repositorio, compila el módulo con el Gradle 9.4.1 del _wrapper_, AGP 9.2.1, Kotlin 2.2.x, compileSdk 37 y `expo-modules-core` 58.0.30 reales (no los _stubs_). Comandos (con `-Pkotlin.compiler.execution.strategy=in-process`, véase `docs/development/blk-f0-002-guia-de-dispositivos.md` sección 11):

| Tarea de Gradle                                      | Resultado                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     |
| ---------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `:jornada-device-keys:compileDebugKotlin`            | Éxito, sin ningún `w:` ni `e:` del módulo (los avisos que imprime son de `expo-modules-core`). No hizo falta cambiar el Kotlin para compilar contra Expo: las firmas que usé coinciden con las reales, incluida la de `Map<String, Any?>?` como argumento de `AsyncFunction`.                                                                                                                                                                                                                                                                                                                                                 |
| `:jornada-device-keys:testDebugUnitTest`             | 28 pruebas, 0 fallas (`ArgumentsTest` 15, `Base64CodecTest` 4, `DerEcdsaAndJwkTest` 4, `ErrorCodesTest` 5). Cubren la validación de `sign` y de las opciones de `generateKey`, la lista cerrada de códigos, DER, JWK y base64url. **12-dic-2026**, tras retirar `signDigest`: 27 pruebas, 0 fallas (`ArgumentsTest` 14), con Gradle 8.14.3 y Kotlin 2.2.20 en un proyecto JVM aparte que compila los mismos archivos de Kotlin puro (con un sustituto de `describeFailure`, que vive en `DeviceKeyStore.kt`); `DeviceKeyStore.kt`, `DeviceKeysModule.kt` y la prueba instrumentada **no** se compilaron (no hay Android SDK). |
| `:jornada-device-keys:compileDebugAndroidTestKotlin` | Éxito.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                        |
| `:jornada-device-keys:lintDebug`                     | **0 errores**, 1 aviso (`GradleDependency`: hay `androidx.annotation` 1.11.0 y se usa 1.9.1 a propósito). Al ejecutarlo por primera vez encontró 3 errores en `DeviceKeyStore.kt` (`NewApi`: `StrongBoxCompat` y su llamada requieren API 28 sin una comprobación de `SDK_INT` que Lint vea; `WrongConstant`: `setDigests(*digests)` con arreglo), corregidos con una comprobación explícita y constantes escritas a mano.                                                                                                                                                                                                    |
| `:app:compileDebugKotlin`                            | Éxito el 2026-11-14 con una versión anterior del módulo (la app del arnés compila con el módulo autolinked; `expo-modules-autolinking resolve` lista `com.jornada.devicekeys.DeviceKeysModule`). **No se repitió** después de agregar `E_KEYSTORE_FAILURE` y la validación de opciones; las cuatro tareas del módulo de arriba sí se ejecutaron con el código final.                                                                                                                                                                                                                                                          |

No se compiló `assembleDebug` completo ni se ejecutó nada en un teléfono.

### NO verificado (requiere hardware o servicios reales)

- Que StrongBox exista, genere la llave y firme en un modelo concreto, y cuánto tarda.
- Que el TEE se reporte como `TEE` y que `KeyInfo.securityLevel` devuelva lo esperado en cada fabricante.
- Que la cadena de Key Attestation llegue a una raíz de Google, lleve el _challenge_ y tenga el nivel de seguridad esperado (eso lo valida el servidor, no el teléfono).
- Que `Signature.sign()` devuelva DER en todos los proveedores de Keystore (se comprobó que **no** se puede devolver otra cosa: `DerEcdsa` lo verifica antes de responder).
- Play Integrity: que el proyecto de nube, la vinculación, el tiempo de _warm-up_ y la cuota se comporten como dice la documentación.
- `Settings.Global.BOOT_COUNT` en fabricantes que lo oculten, y que `elapsedRealtimeNanos` siga la hora de pared ± 2 s tras 2 h de reposo.
- Un reinicio real (el contador de arranques cambia).
- El comportamiento de `StrongBoxUnavailableException` y de las excepciones de fabricantes en StrongBox (se cae a TEE ante cualquier falla, ver la sección 4.1).
- Rendimiento y bloqueos del hilo de módulos de Expo con StrongBox (se usa `Dispatchers.IO`, no medido).
- Que, en ejecución, Expo convierta el objeto de opciones de JavaScript de `generateKey` en `Map<String, Any?>` con las claves desconocidas y los valores `null` o `undefined` como lo supone `Arguments.generateKeyOptions`. Se leyó el código fuente de `MapTypeConverter` y de `AnyTypeConverter` de `expo-modules-core` 58.0.30 y el módulo compila, pero no se ejecutó en un teléfono.
- Que cada falla real del Keystore (`KeyStoreException`, `ProviderException`, un Keystore bloqueado por el fabricante) salga con el código esperado de la sección 10: el mapeo se probó con excepciones sintéticas en la JVM y no con un Keystore que falle.

## 3. API de Android usadas, por qué y nivel de API mínimo

`minSdk` del módulo: **24**. Es el de React Native 0.88.1 (`react-native/gradle/libs.versions.toml`: `minSdk = "24"`, `targetSdk = "36"`, `compileSdk = "37"`) y el valor por omisión del plugin de Gradle de Expo. Todo lo que sube de ese nivel va protegido con una comprobación de `Build.VERSION.SDK_INT` y aislado en objetos privados (`StrongBoxCompat`, `KeyStoreErrorCompat`) para que el módulo cargue en API 24 sin referenciar clases que no existen.

| API de Android                                                                                   | Se usa en                            | Por qué                                                                                                                                            | API mínima                         |
| ------------------------------------------------------------------------------------------------ | ------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------- |
| `KeyStore.getInstance("AndroidKeyStore")`                                                        | todo `DeviceKeyStore`                | Es el almacén de llaves no exportables. Alias: `jornada.devicekey.` + alias del llamador (contrato).                                               | 18 (EC desde 23)                   |
| `KeyPairGenerator` EC + `KeyGenParameterSpec(PURPOSE_SIGN)`                                      | `generateKey`                        | Par EC P-256 que sólo sirve para firmar.                                                                                                           | 23                                 |
| `ECGenParameterSpec("secp256r1")`                                                                | `generateKey`                        | Curva P-256.                                                                                                                                       | 23                                 |
| `setDigests(DIGEST_SHA256)`                                                                      | `generateKey`                        | Sólo SHA-256, lo único que necesita `sign` (privilegio mínimo, sección 6). Nunca `DIGEST_NONE`.                                                    | 23                                 |
| `setUserAuthenticationRequired(false)`                                                           | `generateKey`                        | El marcaje no debe fallar por el sensor ni por la pantalla de bloqueo (05 §6.1). No se exige biometría.                                            | 23                                 |
| `setAttestationChallenge(bytes)`                                                                 | `generateKey`                        | Pide a Keystore la cadena de Key Attestation con el _challenge_ del servidor.                                                                      | 24                                 |
| `setIsStrongBoxBacked(true)`, `StrongBoxUnavailableException`                                    | `generateKey`                        | Intento de StrongBox antes del TEE.                                                                                                                | 28                                 |
| `KeyFactory(...).getKeySpec(key, KeyInfo)`, `KeyInfo.getDigests()`                               | `levelOf`, prueba instrumentada      | Lee las propiedades reales de la llave (no las solicitadas).                                                                                       | 23                                 |
| `KeyInfo.getSecurityLevel()` y `KeyProperties.SECURITY_LEVEL_*`                                  | `levelOf`                            | Nivel **real** de almacenamiento.                                                                                                                  | 31                                 |
| `KeyInfo.isInsideSecureHardware()` (obsoleto desde 31)                                           | `levelOf` antes de API 31            | Sólo distingue hardware de software.                                                                                                               | 23                                 |
| `Signature("SHA256withECDSA")`                                                                   | `sign`                               | ES256: Android calcula SHA-256 y Keystore firma. La salida de Java ya es DER (X9.62, RFC 3279).                                                    | 23                                 |
| `KeyStore.getCertificateChain` + `X509Certificate.getExtensionValue("1.3.6.1.4.1.11129.2.1.17")` | `getKeyAttestation`                  | Cadena de atestación (hoja primero) y comprobación de que la hoja trae la extensión de atestación, es decir, que la llave se creó con _challenge_. | 24 (con `setAttestationChallenge`) |
| `android.security.KeyStoreException.getNumericErrorCode()` / `isTransientFailure()`              | `describeFailure`                    | Código numérico en los mensajes de error, para diagnosticar sin copiar texto del framework.                                                        | 33                                 |
| `SystemClock.elapsedRealtimeNanos()`                                                             | `getMonotonicNs`, `getClockSnapshot` | Nanosegundos desde el arranque **incluyendo el reposo profundo** (documentación oficial: "includes deep sleep").                                   | 17                                 |
| `Settings.Global.BOOT_COUNT`                                                                     | `getBootId`, `getClockSnapshot`      | Contador de arranques: cambia tras un reinicio.                                                                                                    | 24                                 |
| `StandardIntegrityManager` (`com.google.android.play:integrity:1.6.0`)                           | `requestIntegrityToken`              | Play Integrity, solicitud estándar. El AAR declara `minSdkVersion 23`.                                                                             | 23                                 |

**Prohibido a propósito** en `DeviceClock`: `System.nanoTime()`, `SystemClock.uptimeMillis()` y `currentThreadTimeMillis()` (se detienen en reposo profundo y romperían la estimación de 05 §6.5).

## 4. StrongBox, TEE y Software

### 4.1 Orden de intentos de `generateKey`

1. Si `preferStrongBox` (por omisión `true`) y la API es 28 o superior: se intenta la llave con `setIsStrongBoxBacked(true)`.
2. Si falla, **o** si no se prefería StrongBox: se intenta sin `setIsStrongBoxBacked`, que usa el TEE si el dispositivo lo tiene y, si no, el Keystore por software.
3. En cada nivel la llave se pide sólo con `DIGEST_SHA256` (sección 6); ya no hay reintento por digests.
4. Si ningún intento sirve: `E_KEY_GENERATION_FAILED`, con los nombres de clase de la excepción y, en API 33+, el código numérico de `KeyStoreException`. Nunca el texto del framework.

`SUPUESTO:` el contrato dice "fallback ordenado a TEE ante `StrongBoxUnavailableException`". El módulo cae a TEE ante **cualquier** `GeneralSecurityException` o `ProviderException` del intento de StrongBox, porque `preferStrongBox` es una preferencia y un StrongBox inestable de un fabricante no debe impedir la vinculación. El nivel que se devuelve es siempre el real y `requireHardware` sigue en pie. Si el dueño quiere el comportamiento estricto, es una línea en `generatePair`.

La documentación oficial (Keystore, 2026-10-23) advierte que StrongBox es "slower, more resource-constrained, and supports fewer concurrent operations". Por eso el trabajo se hace en `Dispatchers.IO` y no en la cola compartida de módulos de Expo. No medido en dispositivo.

### 4.2 Cómo se refleja en `keyStorageLevel`

| `KeyInfo` (API 31 y superior)                                           | `keyStorageLevel`                                  | Nota                              |
| ----------------------------------------------------------------------- | -------------------------------------------------- | --------------------------------- |
| `SECURITY_LEVEL_STRONGBOX`                                              | `StrongBox`                                        |                                   |
| `SECURITY_LEVEL_TRUSTED_ENVIRONMENT`                                    | `TEE`                                              |                                   |
| `SECURITY_LEVEL_UNKNOWN_SECURE` (en hardware seguro, nivel desconocido) | `TEE`                                              | Subestima antes que sobreestimar. |
| `SECURITY_LEVEL_SOFTWARE`                                               | `Software`                                         |                                   |
| `SECURITY_LEVEL_UNKNOWN`                                                | según `isInsideSecureHardware`: `TEE` o `Software` |                                   |

Antes de API 31, `KeyInfo` sólo dice `isInsideSecureHardware`. Entonces:

- `generateKey` devuelve `StrongBox` si la llave se creó en el intento de StrongBox (es exacto: Keystore habría lanzado `StrongBoxUnavailableException` si no), y `TEE` si fue en el segundo.
- `getKeyStorageLevel` y la rama "ya existía" de `generateKey` devuelven `TEE` para cualquier llave en hardware, **aunque sea StrongBox**. Es una subestimación conservadora y sólo afecta a dispositivos con StrongBox en Android 9 a 11 (API 28 a 30).

**Limitación conocida (Android 9 a 11).** El módulo **no persiste** el nivel con el que se creó la llave (ni en `SharedPreferences` ni en otro lado): sería estado que se puede desincronizar del Keystore (una restauración, un borrado desde fuera). Consecuencias:

- `generateKey` y `getKeyStorageLevel` pueden decir cosas distintas sobre la misma llave en esos dispositivos. No es una falla del módulo.
- **El arnés lo tolera.** T1 (`example/src/harness/t1-key.ts`), con API < 31 y `generateKey` diciendo `StrongBox`, acepta `TEE` de `getKeyStorageLevel` y lo registra como `levelUnderstated` en lugar de un problema. La prueba instrumentada de esta carpeta hace lo mismo.
- **La fuente de verdad del nivel es `attestationSecurityLevel` de la atestación** (sección 7), que valida el servidor. El nivel que informa el teléfono es una pista de la app, no evidencia.

### 4.3 `requireHardware`

- Con `requireHardware: true`, si el resultado es `Software`, la llave **se borra** y se rechaza con `E_NO_SECURE_HARDWARE`. En Android no se puede saber de antemano si la llave quedará en software (hay que crearla y leer `KeyInfo`), así que "no crea llave" significa que no queda ninguna: `hasKey` devuelve `false` después.
- Si el alias **ya existe** con nivel `Software` y se pide `requireHardware`, también se rechaza con `E_NO_SECURE_HARDWARE` y la llave existente **no se toca**. `SUPUESTO:` no se devuelve una llave débil a quien exigió hardware. Una llave existente con otro _challenge_ de atestación requiere `deleteKey` y `generateKey`: `created: false` devuelve la llave tal como se creó.

### 4.4 Software y la señal `WeakKeyStorage`

En Android, `Software` significa una llave del `AndroidKeyStore` **sin** respaldo de hardware seguro (típico de gama baja sin TEE certificado y de emuladores). Sigue sin ser exportable por la API, pero no tiene la garantía de aislamiento por hardware.

Este módulo **no emite** la señal: sólo informa `keyStorageLevel: "Software"`. Lo demás es del servidor y de la app, según los documentos:

- El servidor guarda `KeyStorage = Software` al vincular (`POST /api/v1/devices`) y, al procesar cada marcaje de ese dispositivo, emite `WeakKeyStorage` (severidad `Low`, `DetectedBy = Sync`, 06 §3.6.1).
- La ventana offline con llave de software es de **24 h** (05 §6.6, RR-12), frente a las 72 h por omisión.
- Ruta de último recurso del plan (10, BLK-F0-002): llave de software con `WeakKeyStorage` y ventana de 24 h **para todos**, si el veredicto es _no-go_.

Para que el camino quede documentado con evidencia, el spike debe probar al menos un Android sin StrongBox (de preferencia uno de gama baja) y registrar qué nivel devuelve.

## 5. Firma ES256 en DER

- `sign(alias, messageBase64Url)` es la **firma de producción**: el módulo calcula el SHA-256 **adentro** y firma ES256 sobre los bytes UTF-8 de `JCS(envelope)` (07 §4.3). `Signature.getInstance("SHA256withECDSA")` calcula el SHA-256 y Keystore firma. El resultado es el DER `SEQUENCE { INTEGER r, INTEGER s }` (X9.62 / RFC 3279) en base64url **sin relleno**. Se aceptan las firmas con `s` alta: el módulo no las normaliza y 07 §4.3 no exige forma baja.
- **Nunca P1363.** `Signature.sign()` de Java devuelve DER (la variante P1363 es un algoritmo distinto, `SHA256withECDSAinP1363Format`, que no se usa). Aun así, `DerEcdsa.isCanonicalP256Signature` verifica la estructura antes de responder y, si no es DER canónico de P-256, rechaza con `E_SIGN_FAILED`. La capa TypeScript repite la comprobación (`src/der.ts`).
- Tope del mensaje: de 1 byte a 1 MiB (el mismo `min: 1` y `MAX_SIGN_MESSAGE_BYTES` de `src/validation.ts`). Un mensaje vacío se rechaza con `E_INVALID_ARGUMENT`, como hacen Swift y la capa TypeScript (`Arguments.signMessage`).
- .NET lo verifica con `DSASignatureFormat.Rfc3279DerSequence`. La interoperabilidad real (100 firmas de un teléfono) es el criterio de terminado del bloque y **no está verificada**.

## 6. Una sola ruta de firma: sin `signDigest` ni `DIGEST_NONE`

Resolución del dueño sobre el PR #3 (punto 2), recogida como propuesta en el ADR-021 §2: la firma es ES256 sobre `UTF-8(JCS(envelope))`, con SHA-256 aplicado **una sola vez dentro del módulo** (`sign(mensaje)`, `SHA256withECDSA`), DER estricto y base64url sin relleno.

- La variante experimental `signDigest` (firmar con `NONEwithECDSA` un digest ya calculado) **se retiró** de la API pública, del módulo y del arnés. Con ella se fueron `ENABLE_PREHASH_SIGNING`, el reintento por digests de `generatePair` y el código `E_UNSUPPORTED` por falta de `DIGEST_NONE`.
- Las llaves nuevas sólo autorizan `DIGEST_SHA256` (privilegio mínimo): su Key Attestation ya no mostrará el digest `NONE`. La prueba instrumentada `theKeyAuthorizesSha256OnlySoNoPrecomputedDigestCanBeSigned` lo comprueba leyendo `KeyInfo.getDigests()`.
- **Llaves creadas antes en un teléfono de pruebas** con la versión anterior del arnés pueden traer `DIGEST_NONE`; antes de medir hay que borrarlas (`deleteKey` o desinstalar la app). No hay llaves de producción.

## 7. Key Attestation

Flujo: el servidor entrega un _challenge_ (1 a 128 bytes; se pasa en base64url) → `generateKey(alias, { attestationChallenge })` → `getKeyAttestation(alias)` → la app manda `certificateChain` en `POST /api/v1/devices`.

- `getKeyAttestation` devuelve los certificados X.509 en DER, **base64 estándar con relleno**, hoja primero, tal cual los entrega `KeyStore.getCertificateChain`.
- Si la llave se creó sin _challenge_, la hoja es un certificado autofirmado sin la extensión `1.3.6.1.4.1.11129.2.1.17` y se rechaza con `E_ATTESTATION_FAILED`. Un alias inexistente da `E_KEY_NOT_FOUND`.
- **El teléfono no valida la cadena.** La documentación oficial (Key Attestation, 2026-07-09) dice que la validación se hace en un servidor de confianza, no en el mismo dispositivo. El módulo sólo comprueba que la extensión exista. Lo que debe validar el servidor (BLK-F1-0xx, 05 §6.1): cadena hasta una raíz de Google, estado de revocación, _challenge_ igual al emitido, `attestationSecurityLevel` y `keymasterSecurityLevel`.
- Nota para el servidor, según esa misma página: hay una raíz nueva que empieza a firmar cadenas el 1 de febrero de 2026, y en dispositivos que salen con Android 16 sólo se admite Remote Key Provisioning, con certificados de vigencia más corta que se deben validar. La lista de raíces debe poder actualizarse sin desplegar el código.
- `SUPUESTO:` el límite de 128 bytes del _challenge_ viene de `src/validation.ts` (marcado allí como `SUPUESTO`). La página de `setAttestationChallenge` consultada no fija un máximo.
- En dispositivos sin atestación de hardware, la documentación dice que la cadena termina en un certificado no confiable: `getKeyAttestation` la devuelve igual (tiene la extensión) y el servidor decide.

## 8. Reloj monotónico y `bootId`

- `getMonotonicNs`: `SystemClock.elapsedRealtimeNanos()` como cadena decimal. Debe **incluir el reposo profundo**. La documentación oficial (referencia de `SystemClock`, 2026-08-03) dice "Returns nanoseconds since boot, including time spent in sleep". Una cadena porque pasa de 2^53 a los 104 días de encendido.
- `getBootId`: `Settings.Global.BOOT_COUNT` ("Boot count since the device starts running API level 24"), como cadena decimal. Estable mientras no haya reinicio. Si el dispositivo no expone el ajuste: `E_UNSUPPORTED`. `PREGUNTA ABIERTA:` no se inventó un sustituto (por ejemplo derivar algo de la hora de pared, que cambia con el NTP y rompería "estable mientras no haya reinicio"). La regla "monotónico actual menor que el último guardado implica reinicio" (05 §6.1) sigue protegiendo en ese caso.
- `getClockSnapshot`: lee primero `bootId` (puede costar una ida y vuelta al proveedor de ajustes), y **después**, una tras otra, el reloj monotónico y la hora de pared, para que entre las dos haya el menor desfase posible. `wallClockEpochMs` viaja como número (doble) y es exacto hasta el año 285,616.
- La prueba de "reposo 2 h ± 2 s" y la de reinicio son del harness en un teléfono real y **no están verificadas**.

## 9. Play Integrity: solicitud estándar, requestHash y cuota

Fuentes oficiales, consultadas el 2026-11-14:

- Solicitud estándar: <https://developer.android.com/google/play/integrity/standard> (Last updated 2026-10-23)
- Configuración y límites: <https://developer.android.com/google/play/integrity/setup> (2026-11-13)
- Visión general: <https://developer.android.com/google/play/integrity/overview> (2026-11-13)
- Códigos de error: <https://developer.android.com/google/play/integrity/error-codes> (2026-11-13)
- Pruebas de respuestas: <https://developer.android.com/google/play/integrity/additional-tools> (2026-11-13)
- Versión de la biblioteca: Google Maven `com.google.android.play:integrity`, `latest` y `release` = **1.6.0** (`lastUpdated` 2025-11-20), la misma que muestra la página de configuración. Se descargó el AAR y se inspeccionó con `javap`. Su `minSdkVersion` es 23.

### 9.1 Flujo (lo que dice la documentación hoy)

1. **Preparar el proveedor de tokens (una vez).** `IntegrityManagerFactory.createStandard(context)` y `prepareIntegrityToken(PrepareIntegrityTokenRequest.builder().setCloudProjectNumber(n))`. "Your app holds the integrity token provider in memory". Se hace en el arranque o en segundo plano, **antes** de necesitar el veredicto.
2. **Pedir el token (bajo demanda).** `provider.request(StandardIntegrityTokenRequest.builder().setRequestHash(hash))`. Devuelve un token firmado y cifrado.
3. **El backend lo descifra** llamando a `playintegrity.googleapis.com/v1/PACKAGE_NAME:decodeIntegrityToken` con una cuenta de servicio del proyecto de nube vinculado (_scope_ `playintegrity`). El veredicto **no** se descifra ni se interpreta en la app.

Lo que implementa `PlayIntegrityClient`:

- Guarda en memoria el **proveedor** (no tokens ni veredictos: SEC-015 pide no cachear veredictos, y la documentación recomienda "Avoid caching integrity verdicts"). Cada llamada a `requestIntegrityToken` produce un token nuevo.
- Si el proveedor expira, la solicitud falla con `INTEGRITY_TOKEN_PROVIDER_INVALID` (-19); el módulo prepara uno nuevo **una vez** y reintenta. Si dos llamadas fallan a la vez, la segunda reutiliza el proveedor que ya renovó la primera.
- Cualquier falla de la API se rechaza como `E_INTEGRITY_FAILED` con el **nombre y el número** del error de Play (por ejemplo `TOO_MANY_REQUESTS (code -8)`), nunca el texto de la excepción, el token ni el `requestHash`.

### 9.2 `requestHash`

- Une el token a **la solicitud concreta** que se protege. Sin él, el token sólo queda ligado al dispositivo y permite ataques de reutilización (documentación de la solicitud estándar).
- Debe ser un digest de los parámetros relevantes de la solicitud, nunca datos sensibles en claro: Google y la app lo ven. La documentación lo dice dos veces ("Never put any sensitive information as plain-text into the requestHash argument").
- Longitud: la página de la solicitud estándar dice "maximum length of 500 bytes"; la página de códigos de error dice "must be less than 500 characters" (`REQUEST_HASH_TOO_LONG`, -17). Las dos páginas no coinciden. El módulo rechaza más de 500 bytes en UTF-8 (`E_INVALID_ARGUMENT`); el digest de abajo (43 caracteres ASCII) cumple las dos lecturas con mucho margen.
- **Codificación única (enlace con el sobre).** `requestHash` se deriva del mismo `envelopeSha256` que se firma: el SHA-256 de los bytes UTF-8 de `JCS(envelope)` (32 bytes) en **base64url sin relleno**, 43 caracteres ASCII. Es la misma codificación que usa `clientDataHash` de App Attest (en iOS, la entrada de `appAttestGenerateAssertion` son esos mismos 32 bytes en base64url, `ios-notes.md` sección 7, punto 12). No se usa hexadecimal en ningún lado. Así el servidor puede atar el veredicto de Play Integrity al sobre firmado: recalcula `envelopeSha256` del sobre recibido, lo codifica igual y lo compara con el `requestHash` del veredicto.
- **Quién lo calcula.** Este módulo **no** calcula el `requestHash`: lo recibe ya codificado y sólo lo valida (no vacío, hasta 500 bytes). El helper de la capa TypeScript del paquete es quien lo deriva de `envelopeSha256`.
- Los _standard requests_ "are automatically protected against replay attacks": si el backend descifra el **mismo token** otra vez, los veredictos llegan vacíos o `UNEVALUATED`. El backend debe descifrar cada token una sola vez.

### 9.3 Cuota y límites

Lo que dice la documentación oficial hoy (configuración y visión general):

| Concepto                                                | Valor                                                                                                                                                                                                                                                                                       |
| ------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Límite diario por omisión                               | **10,000** solicitudes totales por día, ligadas al **número de proyecto de nube**, "across all installs".                                                                                                                                                                                   |
| "Token requests" (en el dispositivo)                    | 10,000 por día, **compartidas entre solicitudes clásicas y _preparaciones_ de token estándar**.                                                                                                                                                                                             |
| "Token decryptions on Google's servers" (en el backend) | 10,000 por día, compartidas entre clásicas y estándar.                                                                                                                                                                                                                                      |
| Preparaciones del proveedor                             | Máximo **5 por minuto por instancia de la app**.                                                                                                                                                                                                                                            |
| Cómo pedir un aumento                                   | La app debe estar disponible en Google Play (además de otros canales), el proyecto de nube debe estar **vinculado** a la app en Play Console, hay que haber implementado reintentos correctos y se llena el formulario de solicitud. Las solicitudes de proyectos sin vincular se rechazan. |
| Plazo del aumento                                       | "Processing requests can take up to a week". Recomiendan alertas de cuota en Cloud Console y subir volúmenes muy altos de forma gradual.                                                                                                                                                    |
| Aplica a                                                | Generación del token en el dispositivo y descifrado en el servidor.                                                                                                                                                                                                                         |
| Error al excederla                                      | `TOO_MANY_REQUESTS` (-8): "throttled, or your app has exceeded its daily request quota". Resolución: reintento con retroceso exponencial y pedir el aumento.                                                                                                                                |

Consecuencias para el diseño (propuesta, no verificada contra consumo real):

- Cada vinculación de dispositivo cuesta al menos una preparación y un descifrado. Si la app preparara en cada arranque en frío, 1,000 usuarios con 3 arranques al día ya gastan 3,000 de las 10,000. Por eso el módulo **no** prepara por su cuenta: prepara en la primera solicitud y reutiliza el proveedor hasta que Google diga que expiró. `SUPUESTO:` se interpreta "token requests = preparaciones" por la nota de la tabla; la visión general habla de "total requests". Hay que confirmarlo con el consumo del proyecto de nube durante el piloto.
- Antes del piloto: vincular el proyecto de nube en Play Console y mandar la solicitud de aumento (tarda hasta una semana). Se pueden vincular hasta **5** proyectos por app (la documentación lo recomienda para separar pruebas y producción): uno por ambiente.
- Poner alertas de cuota en Cloud Console desde el primer día.
- El ADR-021 debe fijar la política: cuándo se prepara (propuesta: al vincular y bajo demanda en operaciones sensibles) y qué hace el servidor cuando recibe `TOO_MANY_REQUESTS` (propuesta: marcaje y vinculación **no se bloquean**; se registra `DeviceIntegrityFailed` con severidad configurable, SEC-015).

### 9.4 Requisitos y latencia

- Un **proyecto de Google Cloud** con la API habilitada (obligatorio para toda integración).
- Una **cuenta de Google Play (Play Console)** y el proyecto **vinculado** a la app (Protected with Play, Play Integrity API, "Link Cloud project"): sin vincular no hay opciones adicionales, pruebas de respuestas ni aumento de cuota. El plan ya pide dar de alta esa cuenta el día 1 (10, BLK-F0-001; requiere D-U-N-S).
- Dispositivo con **Google Play** y Play services al día. Los errores `API_NOT_AVAILABLE` (-1), `PLAY_STORE_NOT_FOUND` (-2), `PLAY_SERVICES_NOT_FOUND` (-6), `PLAY_STORE_VERSION_OUTDATED` (-14) y `PLAY_SERVICES_VERSION_OUTDATED` (-15) apuntan a eso.
- **Identificador de la app.** Los definitivos son `mx.jornada.app` y `mx.jornada.kiosk` (05 §15.1). El arnés usa a propósito uno distinto, `mx.jornada.devicekeys.spike`, para que una compilación del spike no se confunda con una de producto; eso es un `SUPUESTO:`. La vinculación del proyecto de Google Cloud en Play Console depende del nombre del paquete, así que lo que se aprenda con el del spike no se transfiere al definitivo. `PREGUNTA ABIERTA:` ¿Play Integrity del spike debe probarse con el identificador definitivo y las cuentas del dueño?
- ¿App publicada o en pista de pruebas? La documentación consultada **no** exige una pista de pruebas para obtener un token. Sí condiciona los **veredictos**: `LICENSED` y `PLAY_RECOGNIZED` sólo se dan si la app se instaló desde Google Play y la versión es conocida por Google Play; una compilación de desarrollo instalada por USB recibirá `UNLICENSED` o `UNRECOGNIZED_VERSION` (según la tabla de veredictos). Para ensayar respuestas distintas, Play Console ofrece "Testing" (con `testingDetails.isTestingResponse`). `PREGUNTA ABIERTA:` no se probó con un _development build_ qué responde exactamente la API; hay que verlo en el teléfono y distinguir "token emitido" de "veredicto bueno".
- **Latencia** (documentación): el _warm-up_ tarda "a few seconds" típicamente y la mayoría "under 10s"; recomiendan un _timeout_ de **1 minuto**. La solicitud del token, "a few hundred milliseconds on average". `requestIntegrityToken` no impone un _timeout_ propio: el de la aplicación debe ser de al menos 60 s en la primera llamada.

## 10. Errores y qué no se filtra

Todos los errores son `CodedException` con `code` exacto del contrato, una **lista cerrada de 10 códigos** (`DecoratedException` de Expo conserva el `code` y antepone "Call to function ... has been rejected."). El módulo no rechaza nunca con un código fuera de la lista: `ErrorCodesTest` lo comprueba. Los mensajes sólo llevan texto fijo, **nombres** de argumentos, nombres de clase de excepciones, números de error de Android y de Play. Nunca: material de llave, firmas, _challenges_, tokens, `requestHash`, alias ni datos personales.

| Código                    | Cuándo                                                                                                                                                                                                                                                                       |
| ------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `E_INVALID_ARGUMENT`      | Alias fuera de `[A-Za-z0-9][A-Za-z0-9._-]{0,63}`, base64url que no es estricto, tamaños (incluido un mensaje vacío en `sign`), opciones desconocidas o con el tipo equivocado en `generateKey`, `cloudProjectNumber`, `requestHash`.                                         |
| `E_KEY_NOT_FOUND`         | El alias no existe (`getPublicKeyJwk`, `getKeyStorageLevel`, `sign`, `getKeyAttestation`).                                                                                                                                                                                   |
| `E_NO_SECURE_HARDWARE`    | `requireHardware` y el resultado es `Software` (sección 4.3).                                                                                                                                                                                                                |
| `E_UNSUPPORTED`           | `getBootId` sin `BOOT_COUNT` o sin permiso para leerlo; el contexto de Android no está disponible en una función de reloj (ver abajo).                                                                                                                                       |
| `E_UNSUPPORTED_PLATFORM`  | Las cuatro funciones de App Attest, **incluida** `appAttestIsSupported` (la capa TypeScript así lo espera: rechaza en Android, no devuelve `false`).                                                                                                                         |
| `E_ATTESTATION_FAILED`    | La llave se creó sin _challenge_ o la cadena no se pudo leer.                                                                                                                                                                                                                |
| `E_INTEGRITY_FAILED`      | Cualquier falla de Play Integrity, incluido el contexto de Android no disponible.                                                                                                                                                                                            |
| `E_SIGN_FAILED`           | Falla de la firma (también si el Keystore falla al leer la llave en `sign`), o el proveedor devolvió algo que no es DER.                                                                                                                                                     |
| `E_KEY_GENERATION_FAILED` | Ningún intento de generación sirvió, o el Keystore falló durante `generateKey`.                                                                                                                                                                                              |
| `E_KEYSTORE_FAILURE`      | El Android Keystore falló al **consultar, leer o borrar** una llave: `hasKey`, `deleteKey`, `getPublicKeyJwk`, `getKeyStorageLevel`. **No** se usa en `sign` ni en `generateKey`, que conservan `E_SIGN_FAILED` y `E_KEY_GENERATION_FAILED` aunque la causa sea el Keystore. |

**Código común `E_KEYSTORE_FAILURE`.** Un código propio fuera del contrato habría llegado a TypeScript como `E_UNKNOWN_NATIVE_ERROR`; por eso las fallas del Keystore al consultar, leer o borrar usan este código común. Se agregó a `NATIVE_ERROR_CODES` (`src/errors.ts`), a `ErrorCodes.kt` y a `DeviceKeysErrorCode` de Swift, y significa lo mismo en las dos plataformas (el Keychain de iOS usa el mismo código para las mismas cuatro funciones). Un Keystore que falla en `hasKey` ya no se ve distinto según la plataforma. El ADR-021 debe registrar el código.

**Qué código sale cuando nadie esperaba la excepción.** Cada función corre dentro de `coded` con el código de **su** operación como respaldo (`DeviceKeysModule`): `generateKey` `E_KEY_GENERATION_FAILED`; `sign` `E_SIGN_FAILED`; `hasKey`, `deleteKey`, `getPublicKeyJwk` y `getKeyStorageLevel` `E_KEYSTORE_FAILURE`; `getKeyAttestation` `E_ATTESTATION_FAILED`; `requestIntegrityToken` `E_INTEGRITY_FAILED`; las funciones de reloj `E_UNSUPPORTED`. El mensaje sólo trae los nombres de clase de la cadena de causas.

**Contexto de Android ausente.** `appContext.reactContext` es nulo sólo cuando la instancia de React se está destruyendo. El contrato no tiene un código propio para eso y no se inventó uno: en `requestIntegrityToken` sale `E_INTEGRITY_FAILED` (la operación no pudo hacerse) y en las funciones de reloj `E_UNSUPPORTED`.

**Fallas de reloj.** Todas son `E_UNSUPPORTED` en las dos plataformas (en iOS, `MonotonicClock` ya lo hacía): la app trata cualquier falla de reloj como "sin ancla utilizable" (`HasUsableAnchor` falso, RN-007), así que no hay un código aparte para "se pudo leer" frente a "el dispositivo no lo da". En Android incluye un `SecurityException` al leer `BOOT_COUNT` (antes salía con el código interno).

**Validación de argumentos (paridad con Swift y con `src/validation.ts`).** Android rechaza con `E_INVALID_ARGUMENT` un mensaje vacío en `sign` (`Arguments.signMessage`, `min = 1`) y las opciones desconocidas de `generateKey`. Para lo segundo, `generateKey` recibe las opciones como `Map<String, Any?>?` y las valida en `Arguments.generateKeyOptions`, igual que Swift: un `Record` de Expo sólo lee las propiedades que declara y descartaría en silencio una opción desconocida. A través de los _wrappers_ de TypeScript no se nota (ya validan lo mismo); importa para quien llame al módulo nativo directamente, que es el motivo de la validación nativa.

## 11. Suposiciones y preguntas abiertas (resumen)

- `SUPUESTO:` `canBePublished false` en `build.gradle` (el paquete es privado y lo compila la app).
- `SUPUESTO:` caída a TEE ante cualquier falla de StrongBox (sección 4.1).
- `SUPUESTO:` una llave existente con nivel `Software` no se devuelve a quien exige hardware (sección 4.3).
- `SUPUESTO:` 128 bytes máximo de _challenge_ (heredado de `src/validation.ts`).
- `SUPUESTO:` "token requests" de la cuota = preparaciones del proveedor estándar (sección 9.3).
- `SUPUESTO:` el arnés usa el identificador `mx.jornada.devicekeys.spike` a propósito, distinto de los definitivos `mx.jornada.app` y `mx.jornada.kiosk` (05 §15.1), para no confundir una compilación del spike con una de producto (sección 9.4). La prueba con los definitivos es obligatoria después (punto siguiente).
- `SUPUESTO:` un contexto de Android ausente y cualquier falla de reloj salen como `E_UNSUPPORTED` (`E_INTEGRITY_FAILED` en `requestIntegrityToken`), porque el contrato no tiene un código propio para eso (sección 10).
- **Licencia de `com.google.android.play:integrity` (punto 1 del dueño, en curso).** Su POM declara "Play Integrity API Terms of Service" (<https://developer.android.com/google/play/integrity/overview#tos>), que no es una licencia de código abierto de la lista de 05 §3.4.1, y sus transitivas tampoco: `play-services-basement` 18.9.0 y `play-services-tasks` 18.2.0 declaran "Android Software Development Kit License", y `core-common` 2.0.4 "Play Core Software Development Kit Terms of Service". ADR-005 y SEC-015 exigen Play Integrity y no hay alternativa abierta. Con D52 no hay escáner de licencias en CI: la revisión es por dependencia en el PR. El inventario (versiones, licencias o términos, obligaciones y SHA-256) está en la nota del spike, `docs/development/blk-f0-002-spike-llaves-de-dispositivo.md`; la aceptación de esos términos sigue siendo del dueño.
- JUnit 4.13.2 (EPL-1.0) y `hamcrest-core` 1.3 (BSD) son dependencias **sólo de pruebas** (`testImplementation` y `androidTestImplementation`), nunca entran a la app; el propio `expo-modules-core` 58.2.0 las usa igual. Inventariadas en la nota del spike.
- **Identificadores y cuentas (resuelto por el dueño, punto 8 del PR #3):** primero se prueba con el arnés separado (`mx.jornada.devicekeys.spike`) y después, de forma **obligatoria**, con los identificadores definitivos `mx.jornada.app` / `mx.jornada.kiosk`, en cuentas de la organización (Google Play Console, Google Cloud, Apple Developer, EAS) que provee el dueño. No se reutilizan credenciales de producción. La vinculación del proyecto de Google Cloud en Play Console depende del nombre del paquete (sección 9.4).
- **Cadena de suministro de Gradle (punto 1 del dueño).** Las versiones directas están fijadas en `build.gradle` (exactas, sin rangos ni `+`). **Pendiente:** `gradle/verification-metadata.xml` con las sumas SHA-256 de todo el grafo; no se pudo generar en este entorno (el módulo sólo compila dentro del proyecto que genera `expo prebuild`, que no se versiona, y no hay Android SDK). El procedimiento exacto y la propuesta de un _gate_ compatible con D52 están en la nota del spike.
- `PREGUNTA ABIERTA:` `bootId` sin `BOOT_COUNT` (sección 8). La limitación de `StrongBox` en API 28 a 30 ya **no** es una pregunta: es una limitación conocida con la atestación como fuente de verdad (sección 4.2).
- `PREGUNTA ABIERTA:` el nombre del proyecto de Gradle (para `connectedAndroidTest`) lo decide el _autolinking_. Se asume `:jornada-device-keys` (el nombre npm sin el _scope_); se verifica con `./gradlew projects` en el proyecto de la app.

## 12. Cómo validar en teléfono

1. **Harness** (vía principal): el del spike de BLK-F0-002 (JavaScript, fuera de `android/`), con un _development build_ de EAS. Dispositivos mínimos del plan: al menos 2 Android, uno de gama baja sin StrongBox.
2. **Pruebas instrumentadas opcionales** (más rápidas, sin JavaScript), con el teléfono conectado: `./gradlew :jornada-device-keys:connectedDebugAndroidTest` desde la carpeta `android/` de la app. Después: `adb logcat -d -s JornadaDeviceKeysTest JornadaDeviceKeys`. Imprimen por dispositivo, sin datos sensibles:
   - `generateKey: level=…, sdk=…`
   - `digests: level=…, digests=SHA-256`
   - `requireHardware: deviceLevel=…`
   - `attestation: chainLength=…`
3. **Pruebas JVM** de las piezas de Kotlin puro (27 pruebas): `./gradlew :jornada-device-keys:testDebugUnitTest`.
4. Completar en el ADR-021 la tabla por dispositivo: modelo, versión de Android, nivel real, longitud de la cadena de atestación, tiempo de `generateKey` y resultado de la prueba de reposo.

En un emulador sin hardware seguro el nivel será `Software`: las pruebas pasan, y eso **no** es evidencia de StrongBox, TEE ni de atestación contra una raíz de Google.
