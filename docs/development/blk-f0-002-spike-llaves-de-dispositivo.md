# BLK-F0-002 — Spike: llaves de dispositivo, reloj monotónico, cola cifrada y atestación

> **Actualización (integración con `main`, 21-nov-2026):** D52 retiró el escáner de licencias del CI y CodeQL. Donde este documento, el ADR-021 o los comentarios de `packages/device-keys` hablen de `check_licenses.py` o de `tools/licenses/policy.json`, es histórico. La excepción de licencia de `lightningcss` y `lightningcss-*` 1.33.0 (MPL-2.0, herramienta de *build* transitiva de `@expo/metro-config`, sin modificar y sin redistribuir; autorizada por el dueño el 2026-11-14) queda **declarada en la descripción del PR**: 05 §3.4.1 permite MPL-2.0 con condición (sin modificar los archivos MPL). El gate de paquetes prohibidos es ahora `tools/check_banned_packages.py`. La pregunta abierta de la licencia de Play Integrity (Gradle) sigue vigente: ahora se resuelve en el PR que la declara, no con un gate.


Nota de implementación del bloque (10 §3.1; AI-01 §5). Tamaño L, timebox 5 días hábiles, carril móvil, depende de BLK-F0-001. Fecha: 14-nov-2026. Paquete normativo: v0.4 (`docs/normative/**` no se tocó: `git diff -- docs/normative` vacío y `VALIDATION_OK`). Implementa en lo que se puede hacer **sin teléfonos** SEC-011, SEC-012, SEC-014, SEC-015 y SEC-039 (como prueba de concepto; véase la sección 6).

> **Estado del bloque: entregado en lo que no depende de dispositivos; el criterio de terminado de 10 §3.1 NO se cumple todavía.** Faltan los teléfonos: tabla por dispositivo, 100 firmas de un teléfono real verificadas por .NET, reposo de 2 h, reinicio real, Key Attestation, Play Integrity y App Attest. El veredicto del ADR-021 es **PENDIENTE DE EJECUCIÓN (no-go por falta de evidencia)**. El procedimiento completo para correrlo en los teléfonos del dueño está en [`blk-f0-002-guia-de-dispositivos.md`](blk-f0-002-guia-de-dispositivos.md).

## 1. Qué se entregó

| Alcance de 10 §3.1 | Archivos |
|---|---|
| Módulo nativo `@jornada/device-keys` (Expo Modules API): `generateKey` (P-256 no exportable, StrongBox → TEE → software; Secure Enclave), `sign` (DER), `getPublicKeyJwk`, `keyStorageLevel`, `monotonicNs`, `bootId`, Key Attestation, Play Integrity (solicitud estándar con `requestHash`), App Attest | `packages/device-keys/android/**` (Kotlin, 10 archivos de producción + 4 de pruebas JVM + 1 instrumentada), `packages/device-keys/ios/**` (Swift, 9 archivos + 4 de pruebas XCTest en `ios/Tests/`, con 4 enlaces simbólicos a los fuentes), `docs/android-notes.md` y `docs/ios-notes.md` (cada API nativa, por qué, nivel de API, qué no se verificó) |
| API TypeScript con validación estricta de argumentos y de respuestas nativas, JCS restringido, DER, base64url, reloj (aritmética), `signEnvelope`, `deriveAttestationBinding`, errores sin datos personales | `packages/device-keys/src/**` (15 archivos) y `src/__tests__/` (13 archivos, 289 pruebas) |
| Cola SQLCipher (`expo-sqlite`, `useSQLCipher`, guarda `PRAGMA cipher_version`) | helpers en `packages/device-keys/src/sqlcipher.ts`; prueba T4 y configuración en el arnés |
| App de pruebas (_development build_ con EAS) que corre T1 a T5, exporta resultados y vectores y los resume | `packages/device-keys/example/**` (`App.tsx`, `src/core`, `src/harness`, `scripts/summarize-results.mjs`, `eas.json`, `app.config.ts`, 57 pruebas de Vitest) |
| pnpm + Metro en el monorepo | `pnpm-workspace.yaml` (el arnés es miembro del _workspace_ y el catálogo fija Expo SDK 58), `.npmrc` (resultado de `node-linker`), `eslint.config.mjs` y `.prettierignore` (rutas exactas de los proyectos nativos) |
| Interoperabilidad .NET: verifica 100 firmas con JCS (DER frente a P1363 fijado) y rechaza las alteradas | `tests/Jornada.DeviceKeys.Interop.Tests/**` (xUnit v3; verificador de referencia local: `RestrictedJcs`, `Es256Verifier`, `EnvelopeSignatureVerifier`; 233 pruebas, 5 omitidas por diseño) |
| Vectores dorados de firma de sobres | `tests/vectors/envelope-v1/{synthetic.json,README.md,check_jcs_with_python.py}` (100 positivos y 23 negativos; lectores .NET, TypeScript y Python) |
| ADR-021 con tabla por dispositivo, formato de firma, regla go/no-go, cuota de Play Integrity | [`docs/adr/ADR-021-resultado-del-spike-de-llaves-de-dispositivo.md`](../adr/ADR-021-resultado-del-spike-de-llaves-de-dispositivo.md) — tablas vacías, veredicto pendiente |
| Guía para ejecutar el spike en los teléfonos | [`blk-f0-002-guia-de-dispositivos.md`](blk-f0-002-guia-de-dispositivos.md) |
| Excepción de licencia autorizada por el dueño | `tools/licenses/policy.json` (`lightningcss` y `lightningcss-*`, 1.33.0, MPL-2.0, fecha 2026-11-14) |

El código del spike es **reutilizable** como base de BLK-F1 salvo lo que declara la tabla "Declaración de reutilizable" de `packages/device-keys/README.md` (el arnés `example/` y el verificador .NET de referencia son desechables; el módulo nativo no lo es, pero no debe darse por bueno hasta el _go_).

## 2. Cómo se hizo

Un solo bloque, en una rama apilada sobre la de BLK-F0-001 (`blk/f0-002-spike-llaves-dispositivo` sobre `ccr-b1e803b8-0ejy4q`) y con un PR aparte, porque 10 §4 pide un bloque por PR. Cinco agentes con propiedad disjunta de archivos y un contrato de interfaz fijo (formato de los vectores, API TypeScript, códigos de error) construyeron las partes: (1) el proyecto .NET y los vectores, (2) el paquete TypeScript y el _workspace_, (3) el módulo Android, (4) el módulo iOS, (5) el arnés, Metro/pnpm, SQLCipher y la guía. Después:

1. **Primera revisión** (4 revisores independientes: conformidad con el plan y AI-01, criptografía y seguridad, código nativo, y verificación de punta a punta en copia limpia): sin BLOCKER; 3 MAJOR y ~20 MINOR.
   - **MAJOR:** (a) faltaba el ADR-021 (lo escribe el integrador); (b) los errores del JCS de referencia en .NET repetían valores del sobre (coordenadas, enteros, claves) en `Message` y `Detail`, contra el invariante 9; (c) nada fijaba cómo se construyen `requestHash` (Play Integrity) y `clientDataHash` (App Attest) a partir del JCS del sobre y el arnés usaba un payload ficticio y un hash aleatorio.
   - **MINOR principales:** código de error fuera del contrato en Android (`ERR_DEVICE_KEYS_INTERNAL`) frente a `E_SIGN_FAILED` en iOS para las mismas fallas del almacén; Android aceptaba mensaje vacío y opciones desconocidas; el arnés marcaba como problema la subestimación `StrongBox → TEE` en Android 9–11; la prueba de "100 firmas de dispositivo" se satisfacía con un archivo autodeclarado; `ENABLE_PREHASH_SIGNING` amplía las autorizaciones de la llave; identificadores internos de los implementadores citados en documentos; ignores de ESLint y Prettier demasiado amplios.
2. **Ronda de corrección** (3 agentes de archivos disjuntos) con decisiones del integrador fijadas de antemano: `E_KEYSTORE_FAILURE` como décimo código nativo común; `requestHash` y `clientDataHash` = base64url sin relleno de los 32 bytes de `envelopeSha256` (43 caracteres) con un helper y sus pruebas en las tres plataformas; `ENABLE_PREHASH_SIGNING` se queda en `true` con advertencia en tres sitios; tolerancia de T1 a la subestimación de nivel en API < 31; los errores de .NET llevan solo `Kind` y `Path`.
3. **Segunda revisión** (2 verificadores independientes: copia limpia con todo el CI y las compilaciones nativas, y revisión del diff con mutantes): **0 BLOCKER y 0 MAJOR**, 10 MINOR (algunos repetidos). Corregidos aquí: cifras viejas y permisos en la guía, texto de proceso en las notas nativas, una etiqueta interna en un comentario de .NET, la lista de códigos de Swift sin prueba de enumeración completa (ahora `CaseIterable` y un mutante la falla), y el cableado de T5 sin prueba (ahora se ejecutan `runPlayIntegrity` y `runAppAttest` con un módulo nativo falso y se comprueba que los hashes salen del `envelopeSha256`; el mutante "hash aleatorio" falla las 3 pruebas). Quedan documentados, sin corregir en este bloque: ruta de .NET con nombres de clave con forma de identificador (BLK-F1-003 debe comparar contra las claves del esquema), comparación estructural (por búsqueda de bytes) de la llave de la hoja de Key Attestation (la validación real es del servidor, BLK-F1) y la cadena de suministro nativa fuera de los _gates_.

## 3. Trazabilidad

| ID | Archivo(s) | Prueba(s) o evidencia |
|---|---|---|
| ADR-005 §1 (llave P-256 no exportable, atestación) | `android/**`, `ios/**`, `src/api.ts` | Kotlin: compila con Gradle y 28 pruebas JVM; Swift: 40 XCTest en Linux (parte independiente de plataforma); **hardware: pendiente** |
| ADR-005 §2 y 07 §4.3 (firma ECDSA sobre JCS, DER) | `src/jcs.ts`, `src/envelope.ts`, `src/der.ts`, `tests/Jornada.DeviceKeys.Interop.Tests/**` | 100 positivos y 23 negativos en .NET, TypeScript y Python; fuzz diferencial de JCS (~1,500 documentos y 20,000 en la verificación) y mutación de ~437,000 firmas sin una codificación alternativa que verifique |
| ADR-005 §3 y 05 §6.1 (reloj monotónico incluye el reposo, `bootId`) | `src/clock.ts`, `MonotonicClock.swift`, `DeviceClock.kt` | aritmética con _snapshots_ sintéticos; **2 h de reposo y reinicio real: pendiente** |
| ADR-005 §4 y SEC-039 (SQLCipher y guarda `cipher_version`) | `src/sqlcipher.ts`, arnés T4 | banderas del _plugin_ en `gradle.properties` y `Podfile.properties.json`; **archivo cifrado en teléfono: pendiente** |
| SEC-015 (atestación; el marcaje nunca se bloquea) | `src/attestation-binding.ts`, módulos nativos, arnés T5 | helper probado contra 100 vectores y contra `SHA-256("abc")`; cableado de T5 probado con módulo falso; **Key Attestation, Play Integrity y App Attest reales: pendiente** |
| Invariante 9 (sin datos personales en errores) | `src/errors.ts`, `RestrictedJcs.cs`, mensajes Kotlin y Swift | pruebas en TypeScript y en .NET (11 pruebas fallan con el verificador de antes de corregir); mensajes nativos solo con texto fijo y códigos |
| D6, D18 (nunca descartar un marcaje real) | ADR-021 §1 y §7 | las firmas con `s` alta se aceptan; ninguna ruta del módulo descarta un marcaje (revisado por dos verificadores) |
| ADR-017 / 05 §15.1 (Expo SDK 58, `node-linker`) | `pnpm-workspace.yaml`, `.npmrc` | `expo export` Android (722 módulos) e iOS (724), `expo prebuild`, Gradle con autolinking; resultado: **`hoisted` no hace falta** |

## 4. Verificación ejecutada (14-nov-2026, sobre el árbol final)

Toolchain: .NET SDK 10.0.404, Node 22.23.4 (el repo pide 24; el aviso de motor es del contenedor), pnpm 10.28.0, Python 3.13, Swift 6.4.2, Gradle 9.4.1 con AGP 9.2.1 y Kotlin 2.2.x.

| Comando | Resultado |
|---|---|
| `dotnet restore Jornada.slnx` · `dotnet build Jornada.slnx -c Release --no-restore -warnaserror` | OK; 0 advertencias, 0 errores |
| `dotnet test --solution Jornada.slnx -c Release --no-build` | 233 en total: 228 pasan, 0 fallan, **5 omitidas por diseño** (4 `Real_device_vector_files_*`, sin archivos de teléfono, con el motivo visible; y el regenerador de vectores) |
| `pnpm install --frozen-lockfile` · `pnpm -r typecheck` · `pnpm -r lint` (`--max-warnings 0`) · `pnpm run format:check` | OK |
| `pnpm -r test` | `shared` 1; `device-keys` 289 pasan y 1 omitida (la de archivos de teléfono real); `example` 57 |
| `python3 tools/check_licenses.py --ecosystem npm` / `nuget` | OK: 567 paquetes npm (solo `lightningcss` y `lightningcss-linux-x64-gnu`, MPL-2.0, por excepción) y 23 NuGet |
| `python3 tools/check_banned_packages.py` · `check_rf_tests.py` · `check_sec_tests.py` | OK (los registros de TST-090/093 siguen vacíos, con aviso) |
| `python3 -m unittest discover -s tools/tests -p "test_*.py"` | 147 pruebas OK |
| `python3 docs/normative/v0.4/tools/validate_contracts.py` · `check_doc_version.py` | `VALIDATION_OK` · 0 hallazgos |
| `python3 -I tests/vectors/envelope-v1/check_jcs_with_python.py` | 100 positivos y 23 negativos coinciden |
| Kotlin con Gradle real (en copia, `expo prebuild` del arnés): `compileDebugKotlin`, `testDebugUnitTest`, `compileDebugAndroidTestKotlin`, `lintDebug` | verde; 28 pruebas JVM; Lint 0 errores y 1 aviso (`androidx.annotation` 1.9.1 a propósito) |
| Swift: `swiftc -parse` de los 9 archivos y `swift test` en `ios/Tests/` | 40 XCTest, 0 fallas (con swift-crypto en Linux; la parte que usa CryptoKit, Security, DeviceCheck y ExpoModulesCore **no se compila aquí**) |
| `expo export --platform android` e `ios`; `expo prebuild` | OK sin advertencias |

**Pruebas negativas** (en copias): alterar un carácter del sobre o de la firma de `synthetic.json`, o sustituir la llave pública, hace fallar .NET y TypeScript (Python, que solo valida JCS y SHA-256, falla cuando cambia el sobre); un archivo `device-android-*.json` simulado con `node:crypto` (100 firmas DER, 8 negativos) pasa .NET y TypeScript, y con 99 firmas, con 4 negativos, sin llave distinta o con la llave del sintético falla; mutantes de .NET (quitar la redacción de `Detail`), de TypeScript (hexadecimal en lugar de base64url, aceptar mayúsculas), de Kotlin (11.º código, quitar `min = 1`, aceptar opciones desconocidas) y de Swift (11.º código) son detectados por las pruebas.

### No verificado (límites de este entorno)

- **Todo lo que depende de hardware o servicios reales:** StrongBox, TEE y Secure Enclave y el nivel que reporta cada modelo; que `sign` devuelva DER en un teléfono (solo se verificó con la JVM, `node:crypto` y swift-crypto); `signDigest` por nivel; Key Attestation contra la raíz de Google; Play Integrity (token, cuota, vinculación); App Attest; reloj tras 2 h de reposo y reinicio real; SQLCipher compilado por EAS y el archivo en un teléfono; que la app arranque, y los _builds_ de EAS.
- **El código Swift de `DeviceKeyStore`, `DeviceKeysOperations`, `AppAttest`, `MonotonicClock` y `JornadaDeviceKeysModule` nunca se compiló** (no hay Xcode): solo `swiftc -parse` y tipado contra _stubs_; los 14 flujos del almacén con Keychain en memoria se corrieron antes de cambiar los códigos de error y no se repitieron. La primera compilación de iOS ocurre en EAS.
- Que Expo convierta en ejecución las opciones de JS a `Map<String, Any?>` en `generateKey` de Android (si falla, aparece en T1 en la primera llamada); que `@noble/hashes` y `BigInt` corran en Hermes (solo se empaquetaron con Metro); `:app:compileDebugKotlin` y `assembleDebug` tras los últimos cambios (el C++ de React Native es muy lento); las pruebas instrumentadas de Android; Windows y macOS (todo en Linux).

## 5. Dependencias nuevas (licencia permisiva y justificación)

| Dependencia | Versión | Licencia | Justificación |
|---|---|---|---|
| `expo`, `expo-modules-core`, `react-native`, `react` | 58.0.23, 58.0.30, 0.88.1 (exacta), 19.3.0 (exacta) | MIT | Expo SDK 58 y RN 0.88 (ADR-017, 05 §15.1). `react` y `react-native` van fijados porque el _renderer_ de RN 0.88.1 exige React 19.3.0 (con 19.3.1 falla en ejecución). `expo` 58.0.25 y `expo-modules-core` 58.1.0 siguen dentro de la cuarentena de 3 días de pnpm |
| `expo-sqlite`, `expo-secure-store`, `expo-crypto`, `expo-file-system`, `expo-clipboard`, `expo-sharing`, `expo-constants`, `expo-dev-client`, `@types/react` | rangos de `bundledNativeModules.json` de SDK 58 | MIT | Solo el arnés (`packages/device-keys/example`); cada una justificada en su README. `expo-sqlite` con SQLCipher (05 §6.3); `expo-dev-client` porque ADR-005 exige _development build_ y no Expo Go |
| `@noble/hashes` | 2.4.0 | MIT | SHA-256 en JavaScript que funciona igual en Hermes y Node (sin dependencias, con _provenance_ de npm); reemplazable por `deps.sha256` |
| `lightningcss` y `lightningcss-*` (transitiva de `@expo/metro-config`) | 1.33.0 | **MPL-2.0** | **Excepción autorizada por el dueño en esta sesión** (2026-11-14), solo para estos dos nombres y esta versión: herramienta de _build_, sin modificar y sin redistribuir dentro de la app. Cualquier otra licencia no permisiva sería una `PREGUNTA ABIERTA`, no una excepción |
| `xunit.v3`, `Shouldly` | ya centralizados | Apache-2.0, BSD-3-Clause | Sin paquetes NuGet nuevos |
| Gradle: `com.google.android.play:integrity` 1.6.0 (+ `play-services-basement` 18.9.0, `play-services-tasks` 18.2.0, `core-common` 2.0.4) | fijadas exactas | **No permisiva** (Play Integrity API ToS; Android SDK License) | **`PREGUNTA ABIERTA` (sección 7):** sin alternativa permisiva; no se registró ninguna excepción |
| Gradle (solo pruebas): `junit` 4.13.2 (EPL-1.0) y `hamcrest-core` 1.3 (BSD) | | EPL-1.0 / BSD | `PREGUNTA ABIERTA` (sección 7) |
| SwiftPM (solo pruebas en Linux): `swift-crypto` 5.1.1 y `swift-asn1` 1.7.4 | exactas | Apache-2.0 | Nunca se enlazan en la app (el _podspec_ compila solo `ios/*.swift`) |

## 6. `SUPUESTO:` principales

- **El spike se entrega sin evidencia de dispositivo** (decisión del dueño en esta sesión): se construye y verifica todo lo independiente del teléfono, se declara lo no compilado o no probado y el veredicto queda pendiente.
- **Rama y PR:** rama apilada sobre la de BLK-F0-001 con PR aparte; la base del PR es esa rama y se cambia a `main` cuando se fusione el PR #1.
- **ADR-021 con ese número y no `ADR-IMP-###`:** el número lo reservó la normativa (05 §24) y el plan lo cita por nombre; excepción anotada en `docs/adr/README.md`.
- **Ruta de los vectores:** `tests/vectors/envelope-v1/` (la normativa nombra tres: 07 §4.3, 11 §3 y esta); se unifica al crear el proyecto del verificador (BLK-F1-003).
- **Firmas con `s` alta: se aceptan.** DER confirmado del lado servidor; en dispositivo, pendiente.
- **`sign(mensaje)` es la ruta de producción** (07 §4.3), no `sign(sha256)` como dice el plan; `signDigest` es solo experimental. **SEC-012/014/015/039 no se registran en `tools/gates/implemented-sec.txt`** hasta que haya evidencia de dispositivo (se registrarán con evidencia fechada en `docs/security/evidence/`).
- **`requestHash` y `clientDataHash`** = base64url sin relleno de los 32 bytes de `envelopeSha256` (43 caracteres); la atestación inicial de App Attest se ata a un reto del servidor.
- **Regla _go/no-go_ y matriz mínima** (≥ 2 Android físicos, uno de gama baja sin StrongBox, y ≥ 1 iPhone): propuesta de la guía (sección 10), por confirmar por el dueño al aceptar el ADR.
- **Identificador del arnés** `mx.jornada.devicekeys.spike`, distinto a propósito de los definitivos `mx.jornada.app` y `mx.jornada.kiosk` (05 §15.1).
- **Caída a TEE ante cualquier falla de StrongBox** (el contrato decía solo `StrongBoxUnavailableException`); `getKeyStorageLevel` puede subestimar StrongBox como TEE en Android 9–11.
- **Android SDK instalado aquí para compilar:** se aceptaron las licencias del SDK de Android **en este contenedor desechable** (`cmdline-tools` 23.0, `platforms;android-37.0`, `build-tools;37.0.0`; AGP bajó además NDK 27.1.12297006 y CMake 3.22.1), siempre fuera del repositorio.
- **`expo-device` no se usó** (arrastra `ua-parser-js` 0.7.41, que no pasa `trustPolicy: no-downgrade`, y no se autorizó `trustPolicyExclude`): el modelo de Android sale de `Platform.constants` y en iOS lo escribe el dueño.

## 7. `PREGUNTA ABIERTA:` para el dueño

1. **Licencia de Play Integrity (Gradle):** `com.google.android.play:integrity` y sus transitivas tienen licencia no permisiva y `check_licenses.py` solo cubre NuGet y npm. ADR-005 y SEC-015 la exigen y no hay alternativa permisiva: ¿se acepta con una excepción explícita? Igual con JUnit 4.13.2 (EPL-1.0, solo pruebas). Antes de pasar a producto hace falta verificación de dependencias de Gradle (`verification-metadata.xml`) y un _gate_ para Gradle y SwiftPM.
2. **Ejecutar la guía en los teléfonos antes del 4-dic** y completar las tablas A y B del ADR-021; confirmar la regla _go/no-go_ y la matriz mínima.
3. **¿Se prueba App Attest y Play Integrity con los identificadores definitivos y las cuentas del dueño?** (el App ID y la vinculación de Play Console dependen del identificador; cuenta de Google Play con D-U-N-S).
4. **App Review y las señales de tiempo de arranque:** Apple clasifica `systemUptime` y `mach_absolute_time` como "System boot time" (razón requerida); el módulo no usa esas llamadas, pero 05 §6.2 envía `monotonicNs` y `bootId` al servidor. Confirmar con TestFlight antes de BLK-F1.
5. **Cuestionario de cifrado de Apple y declaración de exportación** (SQLCipher y ECDSA son criptografía), antes del piloto.
6. **`node-forge` (`BSD-3-Clause OR GPL-2.0`)** pasa por la regla "OR con una alternativa permisiva": ¿se confirma ese criterio? **`trustPolicyExclude` para `ua-parser-js` 0.7.41** si se quiere `expo-device`: ¿se autoriza?
7. **Plan gratuito de EAS** (cuota y cola) y si EAS sincroniza la capacidad de App Attest del App ID (si no, activarla a mano).
8. **Raíces de Key Attestation** y longitud de cadena por fabricante: confirmar con la documentación vigente cuando BLK-F1 valide la cadena.
9. **Llaves huérfanas tras reinstalar en iOS** (el Keychain puede conservarlas) y `keyId` de App Attest por instalación o por empleado: lo decide BLK-F1.
10. **Conectar `check_jcs_with_python.py` al CI** y extender `.gitattributes` con `tests/vectors/** -text` (hoy solo cubre la ruta del verificador): decisión del dueño, no se hizo.

## 8. Cambios propuestos a la documentación (no aplicados; van en un PR de documentación aparte)

Los siete cambios están en el ADR-021, sección "Cambios propuestos al paquete normativo" (ruta de los vectores en 07 §4.3; `sign(mensaje)` y la codificación de `requestHash`/`clientDataHash` en 05 §6.1 y 07 §4.3; resultado de `node-linker` en ADR-017 y 05 §15.1; `E_KEYSTORE_FAILURE` y los códigos solo de TypeScript; fila de ADR-021 en 05 §24; riesgo de App Review y llaves huérfanas; regla _go/no-go_ en 10).

## 9. Acciones que solo puede hacer el dueño

1. Revisar y marcar como listo el PR (el bloque entra como borrador); cuando se fusione el PR #1, cambiar la base de este PR a `main`.
2. Construir la app de pruebas con EAS (cuenta de Expo, cuentas de Apple Developer y de Google Play), instalarla en los teléfonos de la matriz y correr T1 a T5, el reposo de 2 h, el reinicio y la hora manipulada; exportar los `device-*.json` a `tests/vectors/envelope-v1/` y correr `dotnet test` y `pnpm --filter @jornada/device-keys test`.
3. Completar las tablas A y B del ADR-021, decidir _go_, _go con degradación_ o _no-go_ y, si es _no-go_, activar las salidas (a), (b) o (c) de 10 §3.1.
4. Resolver las preguntas abiertas de la sección 7 y, si se acepta el ADR-021, agregar la fila en `registro-de-aprobaciones.md` y abrir el PR de documentación de la sección 8.
