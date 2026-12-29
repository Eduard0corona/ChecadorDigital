# Arnés de dispositivos de `@jornada/device-keys` (spike BLK-F0-002)

App Expo mínima, para _development build_ (no corre en Expo Go), que ejercita el módulo nativo `@jornada/device-keys` en teléfonos reales y exporta evidencia. **No es un producto**: sin estilos ni textos finales, sin telemetría, sin datos personales. Es código **descartable** (véase la declaración de reutilización en `../README.md`).

La guía paso a paso para el dueño (cuentas, comandos de EAS, procedimiento de cada prueba, tabla de resultados y regla de _go/no-go_) está en [`docs/development/blk-f0-002-guia-de-dispositivos.md`](../../../docs/development/blk-f0-002-guia-de-dispositivos.md).

## Qué hace cada sección de la pantalla

| Sección   | Qué ejecuta                                                                                                                                                                                                                                                                                                                       | Qué deja en el JSON de resultados                                                                                                                                        |
| --------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| T1        | `generateKey` con _challenge_ de atestación, idempotencia, `requireHardware: true` (ruta sin hardware seguro, `E_NO_SECURE_HARDWARE`) y llave sin StrongBox                                                                                                                                                                       | Nivel de almacenamiento, JWK pública, tiempo de generación, nivel TEE en un teléfono con StrongBox, `consistency.levelUnderstated` (Android 9 a 11, limitación conocida) |
| T1b       | `hasKey` de las llaves de T1 y T2 tras reinstalar la app (¿sobreviven al Keychain?)                                                                                                                                                                                                                                               | Qué llaves de una corrida anterior existen                                                                                                                               |
| T2        | 100 sobres ficticios firmados con `signEnvelope` (ruta de producción), ≥ 5 negativos generados en el teléfono y exportación del archivo `device-<plataforma>-<modelo>-<AAAAMMDD>.json` en el formato exacto de `tests/vectors/envelope-v1/`                                                                                       | p50 y p95 de la firma; en Android, la Key Attestation de la llave que firma (`artifacts.t2KeyAttestation`)                                                               |
| T3        | "Iniciar" guarda un `ClockSnapshot` en SecureStore; "Comparar" aplica `compareMonotonicWithWallClock` (criterio: tras 2 h en reposo, diferencia ≤ 2 s) y detecta reinicio por `bootId` o regresión del contador                                                                                                                   | Cada comparación (se acumulan), veredicto, `rebootDetectedEver`                                                                                                          |
| T4        | `expo-sqlite` con SQLCipher: llave aleatoria de 256 bits en SecureStore, `PRAGMA cipher_version`, 25 filas con `withTransactionAsync`, inspección del archivo (sin cabecera SQLite ni texto en claro), apertura sin llave y con llave equivocada, y un control sin llave                                                          | Versión de SQLCipher, bytes iniciales del archivo, errores de SQLite                                                                                                     |
| T5a / T5b | Android: Key Attestation (cadena exportada, hoja primero; comprueba por búsqueda de bytes que la hoja trae el _challenge_ y la llave pública de `getPublicKeyJwk`) y Play Integrity (solicitud estándar con el `requestHash` derivado del `envelopeSha256` de un sobre real firmado; pide el número del proyecto de Google Cloud) | Longitud de la cadena, tiempos; la cadena y el token van en `artifacts`                                                                                                  |
| T5c       | iOS: App Attest (`generateKey`, `attestKey` con un _challenge_ de servidor **simulado**, `generateAssertion` con el `clientDataHash` derivado del `envelopeSha256` de un sobre real firmado)                                                                                                                                      | Tiempos y tamaños; los objetos van en `artifacts`                                                                                                                        |

El estado de cada prueba es `pass`, `fail`, `inconclusive`, `info` o `unsupported`. T2 y T5 quedan en `info`: la verificación de las firmas y de las atestaciones **no** la hace el teléfono (sería evidencia no independiente), la hacen `dotnet test` y el servidor de BLK-F1.

## Estructura

```text
example/
  index.ts, App.tsx          pantalla única
  app.config.ts, eas.json    identificador propio del spike (SUPUESTO), App Attest, SQLCipher, permisos bloqueados, perfiles de EAS
  metro.config.js            getDefaultConfig(__dirname): Expo detecta el monorepo solo
  src/core/                  lógica pura (sin React Native ni Expo): sobres ficticios, negativos, formato del archivo de
                             vectores, veredicto del reloj, estadísticas, evidencia de atestación y comprobaciones de la
                             hoja de Key Attestation. Se prueba con Vitest en Node
  src/harness/               lo que toca el teléfono: T1..T5, archivos, portapapeles, compartir; attestation-envelope.ts
                             firma el sobre al que se ata la atestación de T5
  scripts/summarize-results.mjs   JSON de resultados a filas de las tablas de la guía
  test/                      Vitest (56 pruebas) de src/core, del cableado de T5 y del script
```

`android/` e `ios/` **no se versionan**: los genera `expo prebuild` a partir de `app.config.ts` y están en `.gitignore`.

## Comandos (desde la raíz del repositorio)

```bash
pnpm install --frozen-lockfile
pnpm --filter @jornada/device-keys-example typecheck
pnpm --filter @jornada/device-keys-example lint
pnpm --filter @jornada/device-keys-example test
# Empaquetado de JavaScript (funciona en Linux; es la validación de Metro + pnpm del bloque)
pnpm --filter @jornada/device-keys-example exec expo export --platform android --output-dir /tmp/jornada-export-android
pnpm --filter @jornada/device-keys-example exec expo export --platform ios --output-dir /tmp/jornada-export-ios
```

## Dependencias y por qué

Todas están en el catálogo de `pnpm-workspace.yaml` (versiones de `bundledNativeModules.json` de Expo SDK 58), todas con licencia MIT y ninguna ejecuta _scripts_ de instalación.

| Dependencia                                          | Para qué                                                                                                                                   | Alternativa descartada                                              |
| ---------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------ | ------------------------------------------------------------------- |
| `@jornada/device-keys`                               | El módulo que se prueba (enlace del _workspace_)                                                                                           | —                                                                   |
| `expo`, `expo-modules-core`, `react`, `react-native` | Base del SDK 58 (ADR-017)                                                                                                                  | —                                                                   |
| `expo-dev-client`                                    | _Development build_ con módulos nativos propios (05 §6.1: no Expo Go)                                                                      | Expo Go: no carga código nativo propio                              |
| `expo-sqlite`                                        | Cola local con SQLCipher (05 §6.3), opción `useSQLCipher: true` del _config plugin_                                                        | `op-sqlite` y otros: fuera del alcance (ADR-005 fija `expo-sqlite`) |
| `expo-secure-store`                                  | Llave aleatoria de 256 bits de SQLCipher (Keychain `WHEN_UNLOCKED_THIS_DEVICE_ONLY`) y el inicio de T3                                     | `AsyncStorage`: no cifra (SEC-039)                                  |
| `expo-crypto`                                        | Bytes aleatorios del CSPRNG nativo (llave de SQLCipher, _challenges_, UUID ficticios): Hermes no trae `crypto.getRandomValues` garantizado | `Math.random`: no es criptográfico                                  |
| `expo-file-system`                                   | Escribir el archivo de vectores y el de resultados, y leer los bytes del archivo de SQLCipher para comprobar que está cifrado              | —                                                                   |
| `expo-clipboard`                                     | Copiar el JSON de resultados para pegarlo en la computadora                                                                                | —                                                                   |
| `expo-sharing`                                       | Hoja de compartir del sistema para sacar el archivo de vectores con su nombre exacto (AirDrop, Drive, correo)                              | Cable USB y `adb pull`: exige herramientas nativas                  |
| `expo-constants`                                     | Versión de la app (`device.appVersion` del archivo de vectores)                                                                            | —                                                                   |
| `@noble/hashes`                                      | SHA-256 en JavaScript (_challenges_ de App Attest); ya lo usa `@jornada/device-keys`                                                       | `expo-crypto.digest` (asíncrono, mismo resultado)                   |
| `@types/react` (desarrollo)                          | Tipos que exige `react-native` 0.88                                                                                                        | —                                                                   |

**Descartado a propósito:** `expo-device` (modelo y versión del sistema). Arrastra `ua-parser-js@^0.7.33`, que hoy resuelve a 0.7.41, y esa versión **falla** la política `trustPolicy: no-downgrade` de `pnpm-workspace.yaml` (una versión anterior tenía _provenance_ y esta no). El dueño resolvió (PR #3, punto 6) que **no** se agrega un `trustPolicyExclude` genérico: se prefiere una versión segura, una alternativa o evitar `expo-device`. El arnés lo evita: en Android el modelo sale de `Platform.constants`; en iOS el dueño escribe el modelo en la pantalla (va en el nombre del archivo). `ua-parser-js` no está en `pnpm-lock.yaml`. El análisis (0.7.42 con _provenance_, 2.x AGPL) está en la nota del spike, `docs/development/blk-f0-002-spike-llaves-de-dispositivo.md`.
