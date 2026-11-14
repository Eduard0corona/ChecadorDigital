# BLK-F0-002: guía de pruebas en dispositivos reales

Spike de llaves de dispositivo, reloj monotónico, cola cifrada y atestación (`10-plan-de-implementacion.md`, bloque BLK-F0-002; ADR-005; `05-arquitectura.md` §6.1 a §6.5; `07-api.md` §4.3). Esta guía es para **el dueño** y no supone experiencia con desarrollo nativo: todo se hace con comandos de terminal que se copian y pegan, y con una app de pruebas (el _arnés_) que se instala en los teléfonos.

**Qué resulta de esta guía:** la tabla por dispositivo, el veredicto _go/no-go_, el formato de firma confirmado en dispositivo, los vectores dorados de teléfonos reales y los datos de cuota de Play Integrity. Todo eso alimenta el **ADR-021 "Resultado del spike de llaves de dispositivo"** (número reservado en `05-arquitectura.md` §24).

> **Estado honesto.** El código de este bloque se escribió y se probó en un entorno de nube Linux **sin teléfonos, sin emuladores con hardware seguro y sin Xcode**. Lo que depende de hardware real (StrongBox, TEE, Secure Enclave, Key Attestation real, Play Integrity, App Attest, el reposo de 2 h, un reinicio real) **no está verificado**: está implementado y listo para correr, y esta guía dice cómo correrlo. La sección 1 separa lo verificado de lo que no. Hasta que los dispositivos corran las pruebas, el criterio "100 firmas verificadas" **no se cumple** y el ADR-021 no puede decir _go_.

## Contenido

1. [Qué se verificó ya y qué falta](#1-qué-se-verificó-ya-y-qué-falta)
2. [Prerrequisitos](#2-prerrequisitos)
3. [Construir la app de pruebas con EAS](#3-construir-la-app-de-pruebas-con-eas)
4. [Instalar y abrir la app](#4-instalar-y-abrir-la-app)
5. [Procedimiento de cada prueba (T1 a T5)](#5-procedimiento-de-cada-prueba-t1-a-t5)
6. [Reposo de 2 h, reinicio y reloj manipulado](#6-reposo-de-2-h-reinicio-y-reloj-manipulado)
7. [Exportar los vectores y verificarlos con .NET](#7-exportar-los-vectores-y-verificarlos-con-net)
8. [Plantilla de resultados por dispositivo](#8-plantilla-de-resultados-por-dispositivo)
9. [Riesgos](#9-riesgos)
10. [Regla de decisión _go/no-go_](#10-regla-de-decisión-gono-go)
11. [Metro y pnpm: lo que se validó](#11-metro-y-pnpm-lo-que-se-validó)
12. [Solución de problemas](#12-solución-de-problemas)
13. [Supuestos y preguntas abiertas](#13-supuestos-y-preguntas-abiertas)

## 1. Qué se verificó ya y qué falta

### Verificado en el entorno de desarrollo (2026-11-14, Linux)

| Qué                                                                                                             | Cómo se comprobó                                                                                                                                                                                                                  |
| --------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| La capa TypeScript, el JCS, el DER y el reloj (aritmética)                                                      | Vitest: `pnpm --filter @jornada/device-keys test` (con un módulo nativo **falso** que firma con `node:crypto`)                                                                                                                    |
| Los vectores dorados sintéticos verifican en TypeScript, .NET y Python sobre los mismos bytes                   | `src/__tests__/vectors.test.ts`, `dotnet test` del proyecto `Jornada.DeviceKeys.Interop.Tests` y `check_jcs_with_python.py`                                                                                                       |
| El arnés genera un archivo de vectores en el formato exacto y .NET, TypeScript y Python lo aceptan              | Prueba de humo con una llave de `node:crypto` (no un teléfono): 100 positivos y 12 negativos aceptados; el archivo se borró después. Los negativos del teléfono tienen el estado exacto que espera .NET (`InvalidSignature` o `MalformedSignature`) |
| Metro y pnpm en el monorepo (enlazador aislado, sin `node-linker=hoisted`)                                      | `expo export` para Android e iOS, sección 11                                                                                                                                                                                      |
| `expo prebuild` deja las banderas de SQLCipher y el _entitlement_ de App Attest                                 | `gradle.properties`, `Podfile.properties.json` y `.entitlements` generados                                                                                                                                                        |
| El módulo Kotlin **compila** con Gradle, AGP 9.2.1 y `expo-modules-core` 58.0.30 reales, y 28 pruebas JVM pasan | `./gradlew :jornada-device-keys:compileDebugKotlin`, `testDebugUnitTest`, `compileDebugAndroidTestKotlin`, `lintDebug` (0 errores) y `:app:compileDebugKotlin` (la app con el módulo autolinked); sección 11                      |

### NO verificado (requiere los teléfonos)

Llaves en StrongBox, TEE y Secure Enclave y el nivel real que reporta cada modelo · que `sign` devuelva DER en dispositivo y que .NET verifique las 100 firmas de un teléfono · `signDigest` por nivel · Key Attestation real contra la raíz de Google · Play Integrity (token, cuota, vinculación) · App Attest · el reloj monotónico tras 2 h de reposo profundo y un reinicio real · SQLCipher compilado por EAS y el archivo cifrado en un teléfono · que la app arranque. **El módulo Swift no se compiló** (no hay Xcode; la parte independiente de la plataforma se verificó con `swiftc` en Linux: véase `packages/device-keys/docs/ios-notes.md` sección 2): la primera compilación de iOS ocurre en EAS y puede traer errores de compilación que hay que corregir.

## 2. Prerrequisitos

### 2.1 Computadora (macOS, Linux o Windows con WSL)

- Node 24, pnpm 10 y .NET SDK 10.0.404 o posterior de la banda 10.0.4xx (los pide el repositorio; véase `convenciones.md` §5).
- El repositorio clonado y las dependencias instaladas, desde la raíz:

```bash
pnpm install --frozen-lockfile
```

- Para que las herramientas no envíen telemetría: `export EXPO_NO_TELEMETRY=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 TESTINGPLATFORM_TELEMETRY_OPTOUT=1`.

### 2.2 Cuenta de Expo y EAS

1. Crea una cuenta gratuita en <https://expo.dev>. El plan gratuito tiene una cuota mensual de compilaciones y una cola más lenta (`PREGUNTA ABIERTA:` verifica la cuota vigente en <https://expo.dev/pricing>; este spike necesita pocas compilaciones: una por plataforma y alguna repetición).
2. Instala el CLI de EAS **fuera del repositorio**, una sola vez (versión mínima que pide `eas.json`: 16; al 2026-11-14 la última publicada es 27.10.0):

```bash
npm install --global eas-cli
eas --version
```

### 2.3 Android: dispositivos físicos

- **Al menos 2 teléfonos Android físicos**, y **uno de ellos de gama baja que no tenga StrongBox** (el plan lo exige: el camino sin hardware seguro debe quedar documentado). No necesitas saber de antemano qué trae cada uno: la propia app lo dice. La prueba T1 muestra el nivel de la llave (`StrongBox`, `TEE` o `Software`) y, aparte, el nivel que se obtiene **sin** intentar StrongBox.
- Una versión de Android reciente en al menos uno (el módulo declara API mínima 24). Anota la versión de cada uno.
- No hace falta depuración USB: el APK de EAS se instala descargándolo en el teléfono.
- Un emulador de Android Studio es opcional: sirve para ver la ruta `Software` (`E_NO_SECURE_HARDWARE`), **no** como evidencia de StrongBox ni de atestación.

### 2.4 iOS: iPhone físico y cuenta de pago

- **Al menos 1 iPhone físico** (el Secure Enclave y App Attest no existen en el simulador).
- **Cuenta de Apple Developer de pago** (verifica el precio vigente en <https://developer.apple.com/programs/>). Se necesita para firmar una compilación de distribución interna (_ad hoc_) y para el App ID con la capacidad App Attest.
- El iPhone **registrado** en la cuenta (se hace con `eas device:create`, sección 3.3).
- **App Attest:** el App ID `mx.jornada.devicekeys.spike` debe tener la capacidad _App Attest_. EAS sincroniza muchas capacidades al compilar; `SUPUESTO:` no se verificó que sincronice esta. Si T5c falla con un error de _entitlement_, entra a <https://developer.apple.com/account> > _Certificates, Identifiers & Profiles_ > _Identifiers_ > el App ID > _Capabilities_, activa **App Attest** y vuelve a compilar.
- Modo desarrollador del iPhone (iOS 16 o posterior): _Ajustes > Privacidad y seguridad > Modo desarrollador_. Si la opción no aparece, instala primero la app por el enlace de EAS y vuelve a mirar.
- `SUPUESTO:` el arnés usa a propósito un identificador **distinto** de los de producto (`mx.jornada.devicekeys.spike`, el mismo para iOS y Android) para no confundir una compilación del spike con una de producto. Los definitivos ya están fijados en `05-arquitectura.md` §15.1: `mx.jornada.app` y `mx.jornada.kiosk`. Si prefieres otro identificador para el spike, cámbialo en `packages/device-keys/example/app.config.ts` (una sola constante, `IDENTIFIER`).
- `PREGUNTA ABIERTA:` ¿App Attest y Play Integrity del spike deben probarse con el identificador **definitivo** y las cuentas del dueño? El App ID de Apple (con la capacidad App Attest) y la vinculación del proyecto de Google Cloud en Play Console dependen del identificador, así que lo que se aprenda con el identificador del spike no se transfiere automáticamente al de producto.

### 2.5 Play Integrity (opcional en el spike, obligatorio antes del piloto)

Solo para la prueba T5b. Los requisitos y los límites de cuota están explicados en `packages/device-keys/docs/android-notes.md` sección 9; en resumen:

- Un **proyecto de Google Cloud** con la API _Play Integrity_ habilitada; necesitas su **número de proyecto** (solo dígitos).
- Una cuenta de **Google Play Console** (el plan pide darla de alta el día 1, requiere D-U-N-S) y el proyecto **vinculado** a la app. Sin vincular no hay pruebas de respuestas ni aumento de cuota.
- Un teléfono con Google Play y Play services al día.
- Límites de la documentación (2026-11-14): **10,000** solicitudes por día por proyecto de nube, compartidas entre instalaciones; máximo **5 preparaciones por minuto** por instancia de la app. La solicitud de aumento exige que la app esté en Google Play y tarda hasta una semana.
- Una compilación instalada por APK **no** es una instalación de Google Play: el token se emite, pero los veredictos de licencia (`LICENSED`, `PLAY_RECOGNIZED`) no serán buenos. En T5b basta ver que el token se emite, cuánto tarda y qué error da; decodificar el veredicto requiere el backend (BLK-F1).

## 3. Construir la app de pruebas con EAS

Todos los comandos se corren **dentro de la carpeta del arnés** (`packages/device-keys/example`), salvo que se diga otra cosa.

### 3.1 Una sola vez: iniciar sesión y crear el proyecto de EAS

```bash
cd packages/device-keys/example
eas login
eas init
```

`eas init` crea el proyecto en tu cuenta de Expo y muestra su identificador (`projectId`, **no es un secreto**). Como la configuración es dinámica (`app.config.ts`), EAS no puede escribirlo solo: agrega el bloque `extra` en `app.config.ts`, junto a `plugins`:

```ts
  extra: { eas: { projectId: '<el id que mostró eas init>' } },
```

Haz commit de ese cambio en tu rama del spike.

### 3.2 Qué perfil usar

`eas.json` define tres perfiles:

| Perfil                  | Qué es                                                         | Cuándo usarlo                                                                                                                                                                                                                                                                                                                  |
| ----------------------- | -------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `preview`               | Distribución interna, **con el JavaScript incluido** en la app | **Recomendado para todas las pruebas, sobre todo T3.** La app arranca sin computadora: es lo que necesitas para el reposo de 2 h y el reinicio (con un _development build_, tras reiniciar el teléfono la app pide conectarse a Metro, que tendría que estar corriendo en tu computadora). `SUPUESTO:` se espera que se comporte igual que el de desarrollo; no se verificó. |
| `development`           | _Development build_ (cliente de desarrollo), distribución interna | Para depurar: se conecta a Metro (`pnpm --filter @jornada/device-keys-example start`, misma red Wi-Fi) y recarga el JavaScript sin recompilar.                                                                                                                                                                              |
| `development-simulator` | _Development build_ para el simulador de iOS                   | Solo con un Mac; sirve para ver `Software` y `E_NO_SECURE_HARDWARE` en iOS (`appAttestIsSupported` da `false`).                                                                                                                                                                                                              |

### 3.3 Android

```bash
eas build --platform android --profile preview
```

EAS genera la llave de firma del APK por ti (acepta cuando lo pregunte). Al terminar muestra un enlace y un código QR: ábrelo **en el teléfono**, descarga el APK y permite instalar apps de orígenes desconocidos para el navegador cuando Android lo pida. Repite la instalación en cada teléfono Android.

### 3.4 iOS

```bash
eas device:create          # muestra un enlace o QR: ábrelo en el iPhone para registrarlo
eas build --platform ios --profile preview
```

EAS pide tus credenciales de Apple Developer (usuario, contraseña y verificación en dos pasos) y crea el App ID, el certificado y el perfil de aprovisionamiento por ti. Al terminar, abre el enlace en el iPhone registrado e instala la app (si pregunta, confía en el perfil de desarrollador en _Ajustes > General > VPN y administración de dispositivos_).

Para el simulador (solo Mac): `eas build --platform ios --profile development-simulator`, y descarga el resultado con `eas build:run`.

### 3.5 Construir sin EAS (opcional)

Con Android Studio o Xcode puedes compilar en tu computadora (`pnpm --filter @jornada/device-keys-example exec expo run:android --device` o `run:ios --device`). Exige la cadena de herramientas nativa completa y **no se verificó en este spike**. Los directorios `android/` e `ios/` que genera `expo prebuild` están en `.gitignore`: no se versionan.

## 4. Instalar y abrir la app

La app se llama _Jornada Device Keys Spike_ y muestra una pantalla única con una sección por prueba. Al abrirla:

1. Revisa la línea de arriba: plataforma, versión del sistema y versión de la app.
2. **Campo "Modelo":** en Android viene rellenado (fabricante y modelo); en iOS **escríbelo** (por ejemplo `iPhone 15 Pro`). Este texto forma el nombre del archivo de vectores (`device-<plataforma>-<modelo>-<AAAAMMDD>.json`), así que usa el modelo comercial. Si pruebas dos teléfonos del mismo modelo el mismo día, agrega una letra (`Pixel 8 B`) para que los archivos no se sobrescriban.
3. Los resultados se guardan solos en el teléfono (sobreviven al cierre de la app y a un reinicio). _Reiniciar resultados_ los borra (no borra llaves ni archivos exportados).

La app **no solicita permisos en tiempo de ejecución**, no usa la red (salvo Play Integrity y, en las compilaciones de desarrollo, la conexión a Metro) y no envía telemetría. El manifiesto de Android que genera `expo prebuild` parte de los permisos por defecto de Expo; el arnés **bloquea** con `android.blockedPermissions` en `app.config.ts` los tres que no necesita (`READ_EXTERNAL_STORAGE`, `WRITE_EXTERNAL_STORAGE` y `SYSTEM_ALERT_WINDOW`) y desactiva las copias de respaldo (`android.allowBackup: false`: la app guarda una base SQLCipher y los resultados). Se comprobó con `expo prebuild` y compilando el manifiesto combinado con Gradle (2026-11-14): el APK del perfil `preview` declara `INTERNET`, `VIBRATE`, `USE_BIOMETRIC` y `USE_FINGERPRINT` (estos dos los declara `expo-secure-store`; son permisos normales que no se piden al usuario) y el permiso propio de receptores dinámicos de AndroidX. El bloqueo **no alcanza a las compilaciones de desarrollo** (perfil `development`): el manifiesto de depuración de `expo-dev-client` vuelve a declarar `SYSTEM_ALERT_WINDOW` y agrega `ACCESS_NETWORK_STATE`, `CHANGE_WIFI_MULTICAST_STATE` y `ACCESS_LOCAL_NETWORK` y permite tráfico sin cifrar hacia Metro. Por eso las pruebas de reposo y reinicio usan el perfil `preview`.

## 5. Procedimiento de cada prueba (T1 a T5)

Cada prueba termina con un estado y una línea de resumen. `pass` y `fail` dicen si se cumplió el criterio **en ese teléfono**; un `fail` es **evidencia para el _go/no-go_**, no un error de la app. `info` es una medición sin criterio automático. Corre las pruebas en este orden por teléfono.

### T1: la llave

1. Pulsa **Ejecutar T1**.
2. Éxito: estado `pass`. Anota el **nivel** (`StrongBox`, `TEE`, `SecureEnclave` o `Software`), el tiempo de `generateKey` y el nivel que se obtiene **sin StrongBox** (en un teléfono con StrongBox, este segundo dato muestra el TEE).
3. La prueba comprueba, además: que una segunda llamada es idempotente, que `getKeyStorageLevel`, `getPublicKeyJwk` y `hasKey` coinciden, y la **ruta sin hardware seguro** (`requireHardware: true`): en un teléfono con hardware crea la llave; en uno **sin** hardware rechaza con `E_NO_SECURE_HARDWARE` y **no deja ninguna llave** (`keyLeftBehind: false`). Un teléfono que reporta `Software` es la ruta `WeakKeyStorage` (05 §6.1, ventana offline de 24 h, 08 RR-12): ese resultado es la documentación con evidencia que pide el plan.
4. **Limitación conocida, Android 9 a 11 (API < 31):** `KeyInfo` no distingue StrongBox de TEE antes de la API 31, así que `getKeyStorageLevel` puede decir `TEE` para una llave que `generateKey` creó en StrongBox. T1 **no** lo toma como falla: lo acepta y lo registra como `tests.t1.data.consistency.levelUnderstated: true` (solo cuando la API es menor que 31 y la llave se creó en StrongBox). El nivel que vale es el de `generateKey` (`tests.t1.data.default.keyStorageLevel`; T2 también lo usa en el archivo de vectores) y la fuente de verdad es el `attestationSecurityLevel` de la Key Attestation, que valida el servidor en BLK-F1. El módulo no guarda estado para corregirlo.
5. **T1b, llaves de una instalación previa (recomendado en iOS):** con T1 ya ejecutada, **desinstala la app y vuelve a instalarla** (misma compilación), y **antes** de pulsar T1 pulsa **T1b: comprobar llaves de una instalación previa**. Anota si `spike-t1` o `spike-t2` siguen existiendo. En Android se espera que **no** (las llaves del Keystore pertenecen a la app y se borran al desinstalar); en iOS el Keychain puede conservar elementos de una instalación anterior, y si la llave sobrevive BLK-F1 tiene que decidir qué hacer con llaves huérfanas (`ios-notes.md` §12, punto 3). T1 y T2 llaman a `deleteKey` antes de `generateKey` justamente por eso.

### T2: 100 firmas y exportación de vectores

1. Pulsa **Firmar 100 sobres y exportar** (si no escribiste el modelo, el botón está apagado).
2. La app firma 100 sobres **ficticios** por el camino de producción (`signEnvelope`: JCS, UTF-8, ES256 nativo, DER), arma ≥ 5 negativos (sobre alterado, firma alterada, otra llave, P1363, truncada, vacía...) y prueba `signDigest`, que es **experimental**: el camino de producción es `sign`.
3. Estado esperado: **`info`**. Es a propósito: el teléfono **no** verifica sus propias firmas (no sería evidencia independiente). El criterio se cumple cuando la sección 7 pasa en la computadora.
4. Anota los tiempos p50 y p95 de la firma y si `signDigest` se admite (la sección 7 verifica además que su firma sea válida).
5. **Evidencia de hardware de la llave que firma (Android):** la llave de T2 se crea con un _challenge_ de atestación y, al terminar, el arnés exporta su cadena de Key Attestation en `artifacts.t2KeyAttestation` (con el _challenge_ y la llave pública) y deja `tests.t2.data.keyAttestation` (`chainLength`, `leafContainsChallenge`, `leafContainsPublicKey`). **No** va dentro del archivo de vectores: ese archivo se sube al repositorio y el material de atestación no (sección T5). El servidor de BLK-F1 comprobará que la hoja atesta exactamente la `publicKeyJwk` del archivo de vectores y leerá el nivel de seguridad; mientras no exista, `device.keyStorageLevel` del archivo es un autoinforme del módulo. En iOS no hay Key Attestation (App Attest, T5c, es por instalación): el resultado lo deja escrito (`available: false`).
6. Pulsa **Compartir archivo de vectores** y mándalo a tu computadora (AirDrop, Drive, correo a ti mismo). **No lo edites.**

### T3: reloj monotónico

Véase la sección 6. Resumen: **Iniciar**, dejar el teléfono en reposo 2 h, **Comparar**; después reiniciar y **Comparar** otra vez.

### T4: cola cifrada (SQLCipher)

1. Pulsa **Ejecutar T4**.
2. Éxito: estado `pass`. La prueba abre la base con una llave aleatoria de 256 bits guardada en SecureStore (Keychain `WHEN_UNLOCKED_THIS_DEVICE_ONLY` en iOS), verifica `PRAGMA cipher_version`, escribe 25 filas con `withTransactionAsync`, cierra, y **lee el archivo**: no debe empezar con `SQLite format 3` ni contener el texto de las filas; abrirla **sin llave** y con una llave **equivocada** debe fallar (`file is not a database`), y con la llave correcta debe leer las 25 filas. Un _control_ sin llave debe mostrar la cabecera SQLite en claro (así se ve que la comprobación distingue los dos casos).
3. Anota la versión de SQLCipher. Si T4 dice que SQLCipher **no está disponible**, el plugin no se aplicó al compilar (véase la sección 12): es un `fail` grave, porque sin SQLCipher `PRAGMA key` no falla y la cola quedaría **sin cifrar** (05 §6.3).

### T5: atestación

| Plataforma | Botón                       | Qué produce y cómo leerlo                                                                                                                                                                                                                                                        |
| ---------- | --------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Android    | **Ejecutar Key Attestation** (T5a) | Crea una llave nueva con un _challenge_ aleatorio y exporta la cadena de certificados (hoja primero). Esperado: `info` con cadena de **2 o más** certificados y "challenge and public key found in the leaf": el arnés busca los bytes del _challenge_ y el punto `04 \|\| x \|\| y` de `getPublicKeyJwk` dentro de la hoja (búsqueda de bytes, **no** análisis X.509 ni validación). Una cadena de 1 certificado indica llave sin atestación respaldada por hardware: anótalo. Comparar el `SubjectPublicKeyInfo` de la hoja con la JWK, validar la cadena contra la raíz de Google y leer el nivel de seguridad es del **servidor** (BLK-F1). |
| Android    | **Ejecutar Play Integrity** (T5b)  | Escribe el número del proyecto de Google Cloud. El arnés arma **un sobre real** (el mismo constructor de T2), lo firma con `signEnvelope`, deriva el `requestHash` de su `envelopeSha256` (base64url sin relleno de los 32 bytes, 43 caracteres) y pide el token con él. Esperado: `info` con el tamaño del token y el tiempo (la primera vez puede tardar varios segundos; la documentación recomienda un _timeout_ de 1 minuto). Si falla, el resumen trae el código de Play (por ejemplo `API_NOT_AVAILABLE`): también es evidencia. |
| iOS        | **Ejecutar App Attest** (T5c)      | Genera la llave, la atesta (`attestKey`) con el SHA-256 de un _challenge_ **de servidor simulado** (el arnés no tiene servidor: es el único lugar donde un valor aleatorio sustituye datos del servidor) y genera una _assertion_ cuyo `clientDataHash` se deriva del `envelopeSha256` de un sobre real firmado. Esperado: `info` con los tamaños. En el simulador `appAttestIsSupported` da `false`: es `fail` a propósito.                                                                                |

**Cómo se ata la atestación al sobre.** El sobre ya tiene `envelopeSha256` (SHA-256 de los bytes UTF-8 de `JCS(envelope)`, hexadecimal en minúsculas). `requestHash` (Play Integrity) y `clientDataHash` (_assertion_ de App Attest) son **el mismo valor**: base64url sin relleno de esos 32 bytes (43 caracteres), calculado por `deriveAttestationBinding` de `@jornada/device-keys`; no se usa hexadecimal en ningún lado. El servidor recalcula `JCS(envelope)` del JSON que recibió (07 §4.3), aplica la misma función y compara con `requestDetails.requestHash` del veredicto o con el `clientDataHash` que firma la _assertion_. Los artefactos exportados traen el sobre, su JCS, su `envelopeSha256`, la firma DER y la llave pública (`artifacts.playIntegrity.signedEnvelope`, `artifacts.appAttest.assertion.signedEnvelope`) y un texto `derivation` que lo explica. La atestación **inicial** de App Attest (`attestKey`) se ata a un _challenge_ del servidor, no a un sobre.

La cadena de atestación, el token y los objetos de App Attest quedan en la sección `artifacts` del JSON de resultados, para que BLK-F1 los valide en el servidor. **No los subas al repositorio** (el token de Play Integrity es de un solo uso y los objetos de App Attest están ligados a esa instalación).

Inspección manual opcional de la cadena en tu computadora (en una carpeta **fuera** del repositorio):

```bash
python3 - <<'PY'
import base64, json
cadena = json.load(open("resultados.json"))["artifacts"]["keyAttestation"]["certificateChainBase64Der"]
for i, certificado in enumerate(cadena):
    open(f"cert{i}.der", "wb").write(base64.b64decode(certificado))
PY
openssl x509 -inform der -in cert0.der -noout -subject -issuer
```

### Exportar los resultados de cada teléfono

Al terminar cada teléfono: **Copiar resultados (JSON)** (y pégalo en un archivo `resultados-<modelo>-<fecha>.json` **fuera del repositorio**) o **Compartir resultados (archivo)**. Con ese archivo, y con el de vectores, obtén las filas de las tablas de la sección 8:

```bash
node packages/device-keys/example/scripts/summarize-results.mjs resultados.json tests/vectors/envelope-v1/device-android-pixel-8-20261201.json
```

El script imprime el estado de cada prueba, **verifica en la computadora la firma de `signDigest`** (si el teléfono dijo que la admite) y escribe las filas para las tablas A y B. No escribe nada ni envía nada.

## 6. Reposo de 2 h, reinicio y reloj manipulado

Es el criterio de `10-plan-de-implementacion.md`: _con el teléfono en reposo 2 h, el delta monotónico coincide con el reloj de pared ± 2 s; un reinicio se detecta_. Usa el perfil `preview` (la app arranca sin Metro).

### 6.1 Prueba de reposo de 2 h

1. Con la app abierta, sección T3, pulsa **Iniciar (guardar reloj)**. Verifica que muestra "Inicio guardado" con el `boot`, el monotónico y la hora. El inicio queda en SecureStore: sobrevive al cierre de la app.
2. **Bloquea el teléfono y déjalo en reposo 2 h**: quieto, pantalla apagada, **desconectado del cargador**, con la red habilitada como siempre (Wi-Fi o datos), sin abrir la app. En Android el reposo profundo (_Doze_) solo entra con el teléfono quieto y desconectado: si lo conectas al cargador, la prueba **no** cubre el caso que importa. Pon una alarma de 2 h en otro aparato.
3. Pasadas las 2 h: desbloquea, abre la app y pulsa **Comparar**.
4. **Éxito:** el resumen empieza con `PASS` y la diferencia es **≤ 2,000 ms**. Anota los **minutos transcurridos** y la **diferencia en ms**. Una comparación antes de 2 h sale `Inconclusive, less than 2 h at rest`: no cuenta. Cada comparación queda registrada (puedes comparar a los 30 min, 1 h y 2 h en el mismo ciclo).
5. En iOS, SecureStore con `WHEN_UNLOCKED_THIS_DEVICE_ONLY` solo se lee con el teléfono desbloqueado: desbloquea primero.
6. Si la diferencia excede 2 s: **no repitas de inmediato.** Anota el modelo, el sistema, el modo de ahorro de batería y la diferencia, y consulta `packages/device-keys/docs/android-notes.md` §8 o `ios-notes.md` §8: es un resultado de _no-go_ para ese teléfono y hay que entender por qué (por ejemplo, un fabricante con un reloj que no cuenta el reposo).

### 6.2 Reinicio

1. Con el inicio de 6.1 todavía guardado (**no** pulses Iniciar otra vez), **apaga y enciende el teléfono**.
2. Desbloquéalo, abre la app y pulsa **Comparar**.
3. **Éxito:** el resumen dice `Reboot detected`, con `boot id changed` y/o `counter regressed`, y el JSON de T3 tiene `rebootDetectedEver: true`. Anota si cambió el `boot id` (Android: `BOOT_COUNT`; iOS: derivado de `kern.boottime`) y si el contador retrocedió.

### 6.3 Reloj manipulado (SEC-014, opcional pero recomendado)

1. Pulsa **Iniciar** (empieza un ciclo nuevo: reemplaza el inicio anterior; hazlo **después** de 6.1 y 6.2).
2. Desactiva la hora automática y atrasa el reloj del teléfono 1 h.
3. Pulsa **Comparar**: el resultado esperado es `FAIL ... SEC-014`: el reloj de pared se movió 1 h y el monotónico no, con una diferencia cercana a −3,600,000 ms. Esa "falla" demuestra que el monotónico no se deja engañar. En iOS puede además aparecer `Reboot detected` si el `bootId`, que se deriva del reloj de pared, cambió: anota cuál de los dos ocurrió.
4. **Vuelve a activar la hora automática.**

## 7. Exportar los vectores y verificarlos con .NET

1. Copia el archivo exportado a `tests/vectors/envelope-v1/` **con el nombre exacto** que mostró la app (`device-<android|ios>-<modelo>-<AAAAMMDD>.json`; si el sistema agregó " (1)" o cambió la extensión, renómbralo). No lo edites: el JSON incluye solo la llave **pública** (nunca el miembro `d`) y datos 100 % ficticios.
2. Desde la raíz del repositorio, verifica en .NET (Windows: usa la misma línea en PowerShell, sin `export`):

```bash
export TESTINGPLATFORM_TELEMETRY_OPTOUT=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet test --project tests/Jornada.DeviceKeys.Interop.Tests/Jornada.DeviceKeys.Interop.Tests.csproj -c Release
```

   Esperado: **0 fallas**; el archivo pasa el esquema, el JCS recalculado coincide, las 100 firmas verifican y cada negativo falla con el estado correcto. Las **cuatro omisiones visibles** `Real_device_vector_files_*` (su motivo, en inglés, empieza con "There are no real-device vectors yet") desaparecen; queda solo la omisión del generador de vectores sintéticos, que es normal. Cada archivo de teléfono debe traer al menos 5 negativos y una llave pública que ningún otro archivo use; además, .NET altera en memoria cada vector del teléfono (un carácter del sobre y un bit de `r`) y exige que deje de verificar.
3. Verifica en TypeScript con la misma lectura de los mismos archivos:

```bash
pnpm --filter @jornada/device-keys test
```

   Esperado: 0 fallas y la omisión de "al menos 100 firmas de dispositivo" desaparece.
4. Opcional, el JCS con la biblioteca estándar de Python: `python3 -I tests/vectors/envelope-v1/check_jcs_with_python.py`.
5. Verifica `signDigest` y obtén las filas de la tabla (sección 5, "Exportar los resultados").
6. Un archivo por teléfono físico. Súbelos en una rama de bloque con el commit `test(BLK-F0-002): add device signature vectors for <modelo>` (los _commits_ llevan el ID del bloque, `convenciones.md` §2; `/tests/vectors/` tiene al dueño como `CODEOWNER`).
7. Si .NET **rechaza** una firma de un teléfono real: **no borres el vector.** Es el resultado más importante del spike (formato DER o P1363, coordenadas del JWK de 31 o 33 bytes, JCS distinto en Hermes). Guarda el archivo, anota qué `id` falló y con qué estado, y repórtalo: decide el formato de firma de ADR-021.

## 8. Plantilla de resultados por dispositivo

Una fila por teléfono. Los valores salen del JSON de resultados (el script de la sección 5 los extrae). Copia estas tablas al ADR-021 y complétalas.

### Tabla A: llaves y firma

| Modelo | Sistema | Nivel de la llave (`generateKey`) | Nivel sin StrongBox | `generateKey` (ms) | `sign` p50 / p95 (ms) | `requireHardware: true` | 100 firmas verificadas (.NET y TypeScript) | `signDigest` | Observaciones |
| ------ | ------- | --------------------------------- | ------------------- | ------------------ | --------------------- | ----------------------- | ------------------------------------------ | ------------ | ------------- |
|        |         |                                   |                     |                    |                       |                         | sí / no (cuántas)                          |              |               |

### Tabla B: reloj, SQLCipher y atestación

| Modelo | Delta monotónico a 2 h (ms, minutos reales) | Reinicio detectado | Hora manipulada (SEC-014) | SQLCipher (versión y resultado) | Atestación (cadena de certificados / App Attest) | Play Integrity (token, ms, error) | Observaciones |
| ------ | ------------------------------------------- | ------------------ | ------------------------- | ------------------------------- | ------------------------------------------------ | --------------------------------- | ------------- |
|        |                                             | sí / no            | FAIL esperado / otro      |                                 |                                                  |                                   |               |

### De dónde sale cada celda del JSON de resultados

| Celda                                               | Ruta en el JSON                                                                                              |
| --------------------------------------------------- | ------------------------------------------------------------------------------------------------------------ |
| Nivel de la llave, tiempo, nivel sin StrongBox      | `tests.t1.data.default.keyStorageLevel`, `.generateKeyMs`, `tests.t1.data.withoutStrongBox.keyStorageLevel`; `tests.t1.data.consistency.levelUnderstated` (Android 9 a 11) |
| `requireHardware: true` y ruta sin hardware seguro  | `tests.t1.data.requireHardware` (`outcome`, `code`, `keyLeftBehind`), `tests.t1.data.weakKeyStoragePath`     |
| Llave que sobrevive a la reinstalación             | `tests.t1b.data` (`t1KeyExists`, `t2KeyExists`)                                                              |
| Latencia de la firma, `signDigest`                  | `tests.t2.data.signLatencyMs` (`p50Ms`, `p95Ms`), `tests.t2.data.signDigest`                                 |
| 100 firmas verificadas                              | **No** está en el JSON: es el resultado de la sección 7                                                      |
| Delta monotónico, reinicio                          | `tests.t3.data.comparisons[]` (`differenceMs`, `elapsedWallMinutes`, `verdict`), `tests.t3.data.rebootDetectedEver` |
| SQLCipher                                           | `tests.t4.data` (`cipherVersion`, `file`, `openWithoutKey`, `openWithWrongKey`, `openWithRightKey`)          |
| Atestación                                          | `tests.t5a.data` (`chainLength`, `leafContainsChallenge`, `leafContainsPublicKey`), `tests.t5c.data`; objetos en `artifacts` (`keyAttestation`, `t2KeyAttestation`, `appAttest`) |
| Play Integrity                                      | `tests.t5b.data` (`durationMs`, `tokenLength`, `requestHash`, `envelopeSha256`, `error`)                     |

### Cuota de Play Integrity (decisión pendiente para ADR-021)

Registra en el ADR: el tiempo de la primera solicitud (_warm-up_) y de las siguientes, el número de proyecto usado **sin** incluirlo en el repositorio, el límite diario que muestra Cloud Console, y la política propuesta en `android-notes.md` §9.3 (cuándo se prepara el proveedor; qué hace el servidor ante `TOO_MANY_REQUESTS`).

## 9. Riesgos

| Riesgo                                                                                                                                   | Efecto                                                                                      | Mitigación y dónde se mide                                                                                                       |
| ---------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------- |
| StrongBox lento o inestable en algunos fabricantes (RT-05)                                                                               | Marcaje lento o falla al generar                                                            | El módulo cae a TEE ante cualquier falla de StrongBox; se mide `generateKey` y `sign` (p50/p95) por nivel (T1, T2)               |
| `sign` devuelve algo que no es DER, o el JWK trae coordenadas de 31 o 33 bytes                                                           | .NET rechaza las firmas                                                                     | La capa TypeScript y `DerEcdsa` rechazan antes de enviar; .NET es el juez (sección 7)                                            |
| `signDigest` no se admite en algún nivel                                                                                                 | Ninguno: es experimental                                                                    | Solo se reporta por nivel; el camino de producción es `sign`. En Android, mientras se mide `signDigest` las llaves se crean con `DIGEST_NONE` además de `DIGEST_SHA256`, lo que amplía lo que la llave y su atestación autorizan: **antes de BLK-F1 se apaga** (`ENABLE_PREHASH_SIGNING = false`) salvo que el ADR-021 adopte `signDigest` (privilegio mínimo) |
| El reloj monotónico no cuenta el reposo profundo en algún fabricante, o `bootId` falla                                                   | Estimación de hora errónea (RN-007, SEC-014)                                                | T3 con 2 h de reposo real; la regresión del contador detecta el reinicio aunque `bootId` falle (05 §6.1)                         |
| iOS: `bootId` se deriva del reloj de pared                                                                                               | Mover el reloj puede parecer reinicio                                                       | 6.3 lo mide; la regla "contador actual < guardado" no se engaña moviendo el reloj                                                |
| iOS: la llave del Secure Enclave o del Keychain sobrevive a la reinstalación (`ios-notes.md` sección 6 y sección 12 punto 3)                                        | Llaves huérfanas tras reinstalar                                                            | T1b (sección 5): `hasKey` tras reinstalar; el arnés llama a `deleteKey` antes de `generateKey`                                   |
| iOS: la lectura del reloj podría tratarse como "API de razón requerida" (`ios-notes.md` sección 12 punto 1)                                                 | Riesgo de revisión de App Store                                                             | Confirmar con TestFlight antes de BLK-F1 (fuera de este spike)                                                                   |
| SQLCipher no queda compilado en el build de EAS                                                                                          | La cola quedaría **sin cifrar**                                                             | T4 falla cerrado (`PRAGMA cipher_version` y archivo en disco)                                                                    |
| Key Attestation: raíces de Google, longitud de la cadena y nivel de seguridad cambian por fabricante                                     | El servidor no podría validar algunos teléfonos                                             | T5a exporta la cadena; la validación es de BLK-F1. `PREGUNTA ABIERTA:` confirmar las raíces vigentes en la documentación de Android |
| Play Integrity: cuota de 10,000 al día por proyecto, vinculación, veredictos malos en instalaciones fuera de Google Play                 | Vinculación o marcaje con señal de integridad degradada, o bloqueos si no se diseña con cuidado | T5b; política en `android-notes.md` §9.3: el marcaje **nunca** se bloquea por la atestación (SEC-015)                            |
| App Attest: la llave es por instalación y el `keyId` no se recupera; el entorno `development` no valida contra producción                | Vinculación fallida si el servidor mezcla entornos                                          | `ios-notes.md` §9; el servidor debe distinguir `appattestsandbox`                                                                |
| Cumplimiento de exportación: SQLCipher y ECDSA son criptografía                                                                          | Preguntas de cumplimiento en TestFlight y App Store                                         | `PREGUNTA ABIERTA:` el dueño responde el cuestionario de cifrado de Apple y la declaración de exportación antes del piloto       |
| El _build_ `preview` (JavaScript incluido, Hermes) se comporta distinto del de desarrollo                                                | Resultados no transferibles                                                                 | Repetir T2 y T4 en el de desarrollo si algo sorprende                                                                            |
| Plan gratuito de EAS: cuota y cola                                                                                                       | Retraso                                                                                     | Pocas compilaciones; reservar días de colchón antes del 4-dic                                                                    |
| `@noble/hashes` en Hermes (SHA-256 en JavaScript, `BigInt`)                                                                              | Lentitud o falla                                                                            | T2 mide el tiempo; se compila con Metro (verificado), no se ejecutó en teléfono                                                  |
| El módulo Swift nunca se compiló con Xcode                                                                                               | Errores de compilación en el primer build de iOS                                            | Corregirlos en `packages/device-keys/ios/` y repetir; revisar el registro de EAS                                                 |

**Lo que el arnés no cubre** (lista de `ios-notes.md` sección 11 y de `android-notes.md` sección 12): la firma **antes del primer desbloqueo** tras un reinicio (una app en primer plano no puede correr con el teléfono bloqueado), la reinstalación de la misma llave en Android más allá de T1b, y las pruebas instrumentadas de Android (`connectedDebugAndroidTest`, que necesitan el teléfono por USB y Android Studio: véase `android-notes.md` sección 12). Si algo de eso importa para el ADR-021, se agrega como prueba aparte.

## 10. Regla de decisión _go/no-go_

El plan fija la fecha y las salidas (`10-plan-de-implementacion.md`, BLK-F0-002, "Riesgos y notas"): _si es **no-go** al **4-dic**: (a) evaluar módulos OSS existentes con licencia permisiva para llaves en hardware, (b) contratar ≤ 40 h de un especialista nativo, (c) último recurso: llave de software con `WeakKeyStorage` y ventana offline de 24 h para todos (degradación aceptada por ADR)_. Los criterios salen de "Terminado cuando" del mismo bloque.

`SUPUESTO:` el plan no define con precisión qué cuenta como _go_; esta es la regla propuesta, por confirmar por el dueño al aceptar el ADR-021.

**Matriz mínima de dispositivos** (plan): ≥ 2 Android, uno de gama baja **sin** StrongBox, y ≥ 1 iPhone, todos físicos.

| ID | Criterio (por dispositivo salvo que se diga otra cosa)                                                                                        | Cómo se mide                      |
| -- | --------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------- |
| C1 | Con el teléfono en reposo 2 h, el delta monotónico coincide con el reloj de pared ± 2 s                                                       | T3, sección 6.1                   |
| C2 | Un reinicio real se detecta (`bootId` o regresión del contador)                                                                               | T3, sección 6.2                   |
| C3 | .NET verifica las 100 firmas del dispositivo (formato DER) y rechaza las alteradas; TypeScript coincide                                       | Sección 7                         |
| C4 | El archivo SQLCipher no se abre sin llave ni con llave equivocada, no tiene la cabecera SQLite ni texto en claro                              | T4                                |
| C5 | El camino sin hardware seguro (`WeakKeyStorage`) queda documentado con evidencia (`Software` y/o `E_NO_SECURE_HARDWARE`, sin llave residual)  | T1 en el gama baja, o en emulador |
| C6 | Hay al menos un Android y un iPhone con llave **de hardware** (`StrongBox`/`TEE` y `SecureEnclave`) que firma DER                             | T1 y T2                           |
| C7 | Informativo: Key Attestation, Play Integrity y App Attest producen artefactos que BLK-F1 podrá validar                                         | T5                                |

| Resultado                  | Condición                                                                                                                                                            | Qué sigue                                                                                                                                              |
| -------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------ |
| **GO**                     | C1 a C6 se cumplen en todos los dispositivos de la matriz mínima                                                                                                     | ADR-021 con el formato de firma confirmado (DER), la tabla y las decisiones de Play Integrity; el código del spike se reutiliza (véase `../../packages/device-keys/README.md`) |
| **GO con degradación**     | C1 a C4 se cumplen en todos y C6 se cumple en al menos un Android y un iPhone, pero **algún** dispositivo de gama baja solo tiene llave `Software` (C5 documentado)   | ADR-021 acepta `WeakKeyStorage` para esa clase de dispositivos (ventana offline de 24 h con llave de software: `05-arquitectura.md` §6.6 y `08` RR-12; D25 fija la ventana general)                                                    |
| **NO-GO**                  | Falla C1, C3 o C4 en cualquier plataforma; o C6 falla en **todos** los dispositivos de una plataforma; o al 4-dic no hay evidencia de C1 a C6 en la matriz mínima     | Opciones **a**, **b**, **c** del plan, en ese orden. (a) Criterio de aceptación de un módulo OSS: licencia permisiva (`tools/licenses/policy.json`), mantenimiento activo y que pase **este mismo arnés y los mismos vectores**. (b) Hasta 40 h de un especialista nativo con este arnés como prueba de aceptación. (c) Último recurso, con ADR |

La falta de evidencia cuenta como _no-go_ hasta completar la matriz: un _go_ sin teléfonos sería afirmar algo que no se verificó.

## 11. Metro y pnpm: lo que se validó

Alcance del bloque: _pnpm + Metro en monorepo_ (ADR-017 dice "`node-linker=hoisted` si Metro lo requiere (se valida en el spike)"). **Resultado: no lo requiere; se queda el enlazador aislado por defecto.** Todo con Expo SDK 58 (`expo` 58.0.23, Metro 0.87, `@expo/metro-config` 58.0.21), pnpm 10.28 y Node 24, en Linux, el 2026-11-14.

| Comprobación                                                                                          | Comando                                                                                                                                            | Resultado                                                                                                                                                                        |
| ----------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Empaquetado de JavaScript, Android                                                                    | `pnpm --filter @jornada/device-keys-example exec expo export --platform android`                                                                   | Éxito: 722 módulos, paquete Hermes de 1.9 MB                                                                                                                                     |
| Empaquetado de JavaScript, iOS                                                                        | `... expo export --platform ios`                                                                                                                   | Éxito: 724 módulos, 1.9 MB                                                                                                                                                       |
| Generación de los proyectos nativos                                                                   | `... expo prebuild --no-install --platform android` e `ios`                                                                                        | Éxito. `gradle.properties` trae `expo.sqlite.useSQLCipher=true`; `Podfile.properties.json` trae `"expo.sqlite.useSQLCipher": "true"`; el `.entitlements` trae `com.apple.developer.devicecheck.appattest-environment` |
| Autolinking del módulo propio                                                                         | `./gradlew projects` en `android/` y `expo-modules-autolinking resolve --platform android\|apple --json`                                            | `:jornada-device-keys` apunta a `packages/device-keys/android` (clase `com.jornada.devicekeys.DeviceKeysModule`); en Apple, pod `JornadaDeviceKeys` y clase `JornadaDeviceKeysModule` |
| Compilación del Kotlin                                                                                | `./gradlew :jornada-device-keys:compileDebugKotlin` (y `testDebugUnitTest`, `compileDebugAndroidTestKotlin`, `lintDebug`, `:app:compileDebugKotlin`) | Éxito: 28 pruebas JVM, Lint con 0 errores (después de corregir 3 hallazgos, párrafo siguiente), y la app compila con el módulo autolinked; detalle en "Compilación del módulo Android" más abajo |

**Por qué funciona sin configuración extra:** `getDefaultConfig(__dirname)` de Expo detecta el monorepo: agrega `<app>/node_modules` y `<raíz>/node_modules` a las rutas de resolución de Metro y vigila los paquetes del _workspace_; Metro sigue los enlaces simbólicos que crea el enlazador aislado de pnpm; y el autolinking descubre `@jornada/device-keys` por el enlace del _workspace_ (`"@jornada/device-keys": "workspace:*"`). Por eso `metro.config.js` solo tiene `getDefaultConfig(__dirname)`. Los comandos de `expo` necesitan `EXPO_OFFLINE=1` si no hay red (evitan consultar `api.expo.dev`).

**`@babel/runtime`:** una prueba anterior del spike (Metro suelto, fuera de una app) falló por `@babel/runtime/helpers/asyncToGenerator`. Dentro de la app real no ocurre: `babel-preset-expo` para Hermes deja `async`/`await` nativo y no importa ayudantes de `@babel/runtime` (el paquete exportado no contiene `asyncToGenerator`). Se quitó el enlace de `@babel/runtime` del paquete y de la app, por separado y juntos, y `expo export` siguió funcionando: por eso **no es dependencia** (se quitó de `packages/device-keys/package.json`, del arnés y del catálogo).

**Compilación del módulo Android.** Se instaló un Android SDK mínimo en una carpeta temporal del contenedor desechable (herramientas de línea de comandos 23.0, `platforms;android-37.0`, `build-tools;37.0.0`; AGP descargó solo CMake y NDK al correr `lintDebug`) con `ANDROID_HOME` y `GRADLE_USER_HOME` fuera del repositorio, y se aceptó la licencia del SDK de Android al instalar los paquetes (necesario para compilar; contenedor desechable). El proyecto generado por `expo prebuild` exige **Gradle 9.4.1** (AGP 9.2.1), que el _wrapper_ descarga: no sirve el Gradle 8.14 del equipo. Detalle práctico: con `JAVA_TOOL_OPTIONS` definido (como en este entorno) el daemon de Kotlin imprime un aviso y Gradle cae al compilador "sin daemon" con errores ruidosos; `-Pkotlin.compiler.execution.strategy=in-process` lo evita. Android Lint encontró 3 errores en `DeviceKeyStore.kt` (`NewApi` por `StrongBoxCompat` sin una comprobación de `SDK_INT` visible, y `WrongConstant` por `setDigests(*digests)`); eran falsos positivos de ejecución, pero se corrigieron sin cambiar el comportamiento (comprobación explícita de `SDK_INT >= P` y constantes escritas a mano), y Lint quedó en 0 errores y 1 aviso (hay `androidx.annotation` 1.11.0; se mantiene 1.9.1 a propósito, la misma que `expo-modules-core`). No se compiló `assembleDebug` completo (compila C++ de React Native con NDK); `lintDebug` sí compiló el C++ de `expo-modules-core` (por eso bajó NDK y CMake).

## 12. Solución de problemas

| Síntoma                                                                      | Causa probable y qué hacer                                                                                                                                                                         |
| ---------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `eas build` dice que falta el `projectId`                                    | No hiciste el paso 3.1: `eas init` y agrega `extra.eas.projectId` a `app.config.ts`.                                                                                                                |
| El APK no se instala                                                         | Permite instalar apps de orígenes desconocidos para el navegador (Ajustes de Android). Si dice que el paquete está en conflicto, desinstala una versión anterior.                                   |
| iOS no deja abrir la app                                                     | Activa el Modo desarrollador y confía en el perfil (sección 2.4); verifica que el iPhone esté registrado con `eas device:create` **antes** de compilar.                                              |
| T4 dice "SQLCipher is NOT available"                                         | El plugin no se aplicó: revisa que `app.config.ts` tenga `['expo-sqlite', { useSQLCipher: true }]` y recompila (no basta recargar JavaScript). Confírmalo con `expo prebuild` (sección 11).        |
| T5c: error de _entitlement_ o `appAttestIsSupported` en `false` en un iPhone | Activa la capacidad App Attest del App ID (sección 2.4) y recompila; en simulador da `false` siempre.                                                                                              |
| T5b: `API_NOT_AVAILABLE` o `PLAY_STORE_NOT_FOUND`                            | El teléfono no tiene Google Play o Play services al día. Anótalo.                                                                                                                                   |
| T5b: `TOO_MANY_REQUESTS`                                                     | Más de 5 preparaciones por minuto, o cuota agotada: espera y reintenta con retroceso.                                                                                                              |
| T3 no puede leer el inicio guardado                                          | En iOS desbloquea el teléfono primero. Si SecureStore falla en Android tras restaurar una copia de seguridad, pulsa Iniciar otra vez.                                                              |
| El archivo de vectores no aparece en .NET                                    | El nombre no cumple `device-<android\|ios>-<modelo>-<AAAAMMDD>.json`, o el archivo no está en `tests/vectors/envelope-v1/`. La prueba de .NET dice qué problema de esquema encontró.            |
| `dotnet test` falla en un vector de un teléfono real                         | Véase 7, punto 7. No lo borres.                                                                                                                                                                     |
| `expo` intenta salir a la red y se cuelga                                    | `EXPO_OFFLINE=1`, y `EXPO_NO_TELEMETRY=1` para no enviar telemetría.                                                                                                                                |

## 13. Supuestos y preguntas abiertas

- `SUPUESTO:` el arnés usa el identificador `mx.jornada.devicekeys.spike` (distinto de los de producto a propósito, para no confundir compilaciones); los definitivos son `mx.jornada.app` y `mx.jornada.kiosk` (`05-arquitectura.md` §15.1). La `PREGUNTA ABIERTA:` sobre probar App Attest y Play Integrity con el identificador definitivo está en la sección 2.4.
- `SUPUESTO:` Ciudad de México en UTC-6 todo el año (sin horario de verano desde 2022) para los sobres ficticios; solo afecta al texto de `deviceWallClock` de los vectores.
- `SUPUESTO:` **la firma de producción es `sign(mensaje)`**, no `sign(sha256)` como dice el plan (10 §3.1, 05 §6.1): el módulo calcula el SHA-256 adentro y firma ES256 sobre los bytes UTF-8 de `JCS(envelope)` (07-api.md §4.3, firma DER). `signDigest(digest)` es **experimental** y solo mide la variante con digest ya calculado que menciona el plan; si el ADR-021 no la adopta, se retira. Las firmas con `s` alta se aceptan.
- `SUPUESTO:` **SEC-012, SEC-014, SEC-015 y SEC-039 NO se registran en `tools/gates/implemented-sec.txt`** hasta que haya evidencia de dispositivo: este spike es prueba de concepto (el plan dice "prueba de concepto" y no hay teléfonos en el entorno de desarrollo), y registrarlos haría que la compuerta TST-093 diera por implementado algo que no está verificado. Se registran (con evidencia fechada en `docs/security/evidence/`) cuando las pruebas de dispositivo de este documento se corran.
- `SUPUESTO:` en Android 9 a 11, `getKeyStorageLevel` puede decir `TEE` para una llave creada en StrongBox (sección T1, limitación conocida); no se persiste estado para corregirlo y la fuente de verdad es el `attestationSecurityLevel` de la atestación.
- `SUPUESTO:` el perfil `preview` (JavaScript incluido) se comporta igual que el de desarrollo; no se verificó.
- `SUPUESTO:` EAS usa su versión de Node por omisión y la de pnpm del campo `packageManager`; `eas.json` no fija `node`. Si la compilación falla por la versión de Node, fija `"node": "<versión 24.x>"` en el perfil.
- `SUPUESTO:` la regla _go/no-go_ de la sección 10 es una propuesta.
- `PREGUNTA ABIERTA:` ¿se acepta el modelo en iOS escrito a mano? Se descartó `expo-device` porque arrastra `ua-parser-js@0.7.41`, que falla la política `trustPolicy: no-downgrade` de `pnpm-workspace.yaml`; relajarla (`trustPolicyExclude`) es decisión del dueño.
- `PREGUNTA ABIERTA:` ¿el cuestionario de cifrado de Apple y la declaración de exportación para SQLCipher/ECDSA? (sección 9).
- `PREGUNTA ABIERTA:` ¿la regla de `s` alta de ECDSA (se acepta: README de los vectores, tabla "Decisiones que estos vectores fijan") se confirma en ADR-021 con las firmas de los teléfonos? Android y el Secure Enclave no normalizan `s`; los vectores reales muestran cuántas firmas tienen `s` alta.
