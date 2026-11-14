# ADR-021 — Resultado del spike de llaves de dispositivo (BLK-F0-002)

> **Metadatos de decisión (D46):** estado **Propuesto, veredicto PENDIENTE DE EJECUCIÓN** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: aprobado — D6 (marcaje sin conexión en Expo), ADR-005 · `mechanism`: **propuesto** (formato de firma, reloj monotónico, enlace de la atestación con el sobre, política de Play Integrity) · `approvedScope`: solo el principio · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `docs/normative/v0.4/registro-de-aprobaciones.md`).

> **Nota sobre el número y la carpeta.** El número ADR-021 está reservado por el paquete normativo (05 §24; 10 §3.1, BLK-F0-002 lo entrega) y el plan y los bloques siguientes (BLK-F1-003, BLK-F1-006, BLK-F1-013) lo citan por ese nombre. Por eso este archivo se llama `ADR-021-…` y no `ADR-IMP-###-…` como pide la convención de `docs/adr/README.md` para las decisiones de implementación. Es la única excepción. El paquete normativo **no se tocó**: la fila "ADR-021 _(reservado)_" de 05 §24 sigue diciendo "Por escribir" y su actualización va como cambio de documentación aparte (sección «Cambios propuestos al paquete normativo»).

## Resumen

El spike construyó todo lo que se puede construir y verificar **sin un teléfono**: el módulo nativo `@jornada/device-keys` (Kotlin y Swift, **no probado en hardware**), la API TypeScript, la app de pruebas, la cola SQLCipher, el verificador .NET de referencia y los vectores dorados sintéticos. **Falta la mitad que solo se mide en dispositivos físicos:** la tabla por dispositivo (sección «Tabla por dispositivo»), los 100 vectores firmados por un teléfono real, el reposo de 2 h, el reinicio real y las atestaciones de Google y Apple.

**Veredicto: PENDIENTE DE EJECUCIÓN. Mientras no haya evidencia se trata como _no-go_** (regla de la sección 6): afirmar un _go_ sin teléfonos sería declarar algo que no se verificó. La fecha del plan para decidir es el **4 de diciembre de 2026**; el procedimiento para ejecutarlo está en [`docs/development/blk-f0-002-guia-de-dispositivos.md`](../development/blk-f0-002-guia-de-dispositivos.md).

## Contexto

- ADR-005 fija que cada marcaje offline lleva una firma ECDSA P-256 con SHA-256 hecha con una llave de hardware no exportable, una hora confiable derivada de un reloj monotónico que **cuenta el reposo**, y una cola cifrada con SQLCipher. Los tres riesgos técnicos (RT-05) solo se resuelven con código nativo en teléfonos reales.
- 07 §4.3 ya fija que la firma viaja en **DER** (base64url sin relleno) y que el servidor reconstruye `JCS(envelope)` del JSON recibido. 05 §6.2 define el sobre y 05 §5.3 el perfil restringido de JCS.
- BLK-F1-003 y BLK-F1-006 construirán el canonicalizador y el verificador definitivos y necesitan vectores dorados contra los que probarse.

## Decisión

Cada punto dice qué se decide, cómo se verificó aquí y qué **no** se pudo verificar.

### 1. Formato de firma: DER (confirmado del lado del servidor; en dispositivo, pendiente)

- La firma es ECDSA P-256 con SHA-256 sobre los bytes UTF-8 de `JCS(envelope)`, codificada como `SEQUENCE { INTEGER r, INTEGER s }` en DER (ASN.1, RFC 3279) y luego en base64url **sin relleno**. **No** se adopta IEEE P1363.
- Verificado (Linux, .NET 10): la BCL firma y verifica con `DSASignatureFormat.Rfc3279DerSequence` y rechaza P1363; el verificador de referencia del proyecto `tests/Jornada.DeviceKeys.Interop.Tests` rechaza además cualquier codificación alternativa (bytes sobrantes, longitud BER, enteros no mínimos, `r`/`s` fuera de rango, relleno `=`, alfabeto estándar de base64). Un ataque por mutación de cientos de miles de candidatos sobre firmas reales no encontró una codificación alternativa que verifique. La capa TypeScript y los módulos Kotlin y Swift rechazan antes de responder una firma que no sea DER canónica.
- **No verificado:** que Android Keystore (`SHA256withECDSA`) y CryptoKit/Secure Enclave (`derRepresentation`) devuelvan DER en teléfonos reales. Es lo que dice su documentación; lo prueban únicamente los archivos `source = "device"` (sección 12). Hasta entonces, "DER confirmado" vale solo para el lado .NET.
- **Firmas con `s` alta: se aceptan.** Para toda firma válida `(r, s)`, `(r, n − s)` también lo es; Android Keystore y el Secure Enclave no normalizan `s`; rechazarlas descartaría cerca de la mitad de las firmas legítimas y contradice el invariante de no descartar un marcaje real. Es inocuo: `envelopeSha256` no cubre la firma y la idempotencia es por `(TenantId, ClientPunchId)` más ese hash.
- **El orden de los miembros del sobre recibido es irrelevante:** el servidor reconstruye el JCS.
- **JWK de la llave pública:** `x` e `y` de **exactamente 32 bytes** en base64url; se rechaza cualquier miembro `d` (escalar privado); `alg`, si está, debe ser `ES256`, y `use`, si está, `sig`; se toleran metadatos como `kid`. Orden de evaluación determinista: llave, luego formato de firma, luego criptografía; un sobre fuera de perfil gana sobre una firma mal formada.
- Los errores del verificador y del canonicalizador llevan solo el tipo y la ruta del problema, **nunca valores del sobre** (coordenadas, enteros, comentarios): el sobre contiene datos personales (invariante 9). Límite que queda: la ruta puede incluir el nombre de una clave que el cliente haya elegido con forma de identificador (la referencia .NET sustituye por `<key>` los demás; la de TypeScript escribe cualquier clave ASCII). **BLK-F1-003 debe comparar cada clave con las del esquema del sobre, no con su forma, antes de escribir una ruta en `RejectedSubmission` o en un registro.**

### 2. Qué se firma: `sign(mensaje)` en producción; `signDigest` solo experimental

- La ruta de producción es `sign(message)`: el módulo calcula SHA-256 **adentro** y firma el JCS completo, como dice 07 §4.3. El plan escribe `sign(sha256)`; esa variante (`signDigest(digest32)`, `NONEwithECDSA`) se implementó únicamente para **medir** si StrongBox, TEE y Secure Enclave la admiten (columna `signDigest` de la tabla A) y no debe usarse en producción hasta que esa medición y este ADR la adopten.
- En Android las llaves del spike se crean con `DIGEST_SHA256` **y** `DIGEST_NONE` (`ENABLE_PREHASH_SIGNING = true`) para poder medir `signDigest`. Eso amplía las autorizaciones de la llave y de su atestación más allá de lo que usa `sign()`. **Antes de BLK-F1 debe ponerse en `false`, salvo que este ADR adopte `signDigest`** (privilegio mínimo). Está anotado junto a la constante, en el README del paquete y en `android-notes.md`.

### 3. JCS restringido

Perfil de 05 §5.3 llevado a una regla exacta (documentada en `tests/vectors/envelope-v1/README.md`): claves ASCII ordenadas por unidad de código UTF-16; valores `string`, entero seguro (|n| ≤ 2^53−1), booleano, `null`, objeto y arreglo; **sin** flotantes (`1E2` se rechaza aunque valga 100), sin `-0`, sin claves duplicadas, sin sustitutos UTF-16 sueltos; escape mínimo con `\u00xx` en hexadecimal minúscula. Coincide byte a byte con `json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False)`. Las coordenadas y `monotonicNs` (puede pasar de 2^53) viajan como cadenas, como ya fija 05 §6.2.

Verificado: .NET, TypeScript y Python (biblioteca estándar) producen el mismo JCS para los 100 sobres sintéticos y coinciden con un fuzz diferencial de ~1,500 documentos aleatorios; los tres rechazan lo mismo fuera de perfil. Diferencias conocidas y no explotables: el límite de profundidad (.NET 64, TypeScript 32, Python sin límite; el sobre real mide 4 niveles) y que TypeScript nunca parsea texto (no distingue `1.0` ni claves duplicadas). **BLK-F1-003 debe fijar un solo límite de profundidad.**

### 4. Enlace de la atestación con el sobre

- `clientDataHash` (assertion de App Attest por marcaje) y `requestHash` (solicitud estándar de Play Integrity por marcaje) se derivan del **mismo** digest de 32 bytes del sobre, `envelopeSha256 = SHA-256(UTF-8(JCS(envelope)))`, y se codifican igual: **base64url sin relleno de esos 32 bytes (43 caracteres ASCII)**. No se usa hexadecimal en ningún lado; 43 caracteres cumplen el límite de 500 bytes de `requestHash`. Así el servidor puede atar el veredicto o la assertion al sobre firmado.
- La **atestación inicial** de App Attest (`attestKey`, al vincular) se ata a un reto del servidor, no a un sobre.
- Un helper puro de TypeScript calcula ambos valores y se prueba contra los 100 vectores y contra una derivación independiente en .NET y `node:crypto` (`SHA-256("abc")` → `ungWv48Bz-pBQUDeXa4iI7ADYaOWF3qctBD_YfIAFa0`).
- **Pendiente de dispositivo:** que Play Integrity y App Attest acepten esos valores y devuelvan un veredicto atado a ellos (T5).

### 5. Reloj monotónico y `bootId`

- Android: `SystemClock.elapsedRealtimeNanos()` (incluye el reposo profundo); `bootId` = `Settings.Global.BOOT_COUNT`. iOS: `clock_gettime_nsec_np(CLOCK_MONOTONIC_RAW)` (se toma de 05 §6.1 que cuenta el reposo; **no** `systemUptime` ni `mach_absolute_time`); `bootId` = `tv_sec` de `sysctl kern.boottime`.
- **Regla de reinicio:** "monotónico actual < último guardado ⇒ hubo un reinicio", aunque `bootId` falle o no exista. En iOS `bootId` puede cambiar sin reinicio si el reloj de pared da un salto; solo baja la confianza. Si en algún fabricante Android no existe `BOOT_COUNT`, el módulo rechaza con `E_UNSUPPORTED` y no se inventa un sustituto basado en la hora de pared (`PREGUNTA ABIERTA`: confirmarlo con los teléfonos).
- **No verificado:** que el delta monotónico coincida con el reloj de pared ± 2 s tras 2 h de reposo, y la detección de un reinicio real. Solo se probó la aritmética con _snapshots_ sintéticos. La decisión de qué hora se confía (`HasUsableAnchor`, RN-007) **no** es de este bloque (BLK-F1-006).
- **Riesgo de App Review (`PREGUNTA ABIERTA`, sin resolver):** Apple clasifica `systemUptime` y `mach_absolute_time` como "System boot time" dentro de las _APIs de razón requerida_ y las razones admitidas prohíben enviar esa información fuera del dispositivo; el módulo no usa esas llamadas, pero 05 §6.2 envía `monotonicNs` y `bootId` al servidor. Confirmarlo con TestFlight antes de BLK-F1. Propuesto como riesgo nuevo del plan (sección «Cambios propuestos al paquete normativo»).

### 6. Regla _go/no-go_ y matriz mínima (`SUPUESTO`, por confirmar por el dueño al aceptar)

El plan no define con precisión qué cuenta como _go_; se propone la regla de la sección 10 de la guía de dispositivos. **Matriz mínima** (plan): ≥ 2 Android físicos, uno de gama baja **sin** StrongBox, y ≥ 1 iPhone físico.

| ID | Criterio (por dispositivo salvo que se diga otra cosa) |
|---|---|
| C1 | Tras 2 h en reposo, el delta monotónico coincide con el reloj de pared ± 2 s |
| C2 | Un reinicio real se detecta (`bootId` o regresión del contador) |
| C3 | .NET verifica las 100 firmas del dispositivo (DER) y rechaza las alteradas; TypeScript coincide |
| C4 | El archivo SQLCipher no se abre sin llave ni con llave equivocada, no tiene la cabecera SQLite ni texto en claro |
| C5 | El camino sin hardware seguro (`WeakKeyStorage`) queda documentado con evidencia (`Software` y/o `E_NO_SECURE_HARDWARE`, sin llave residual) |
| C6 | Al menos un Android y un iPhone con llave **de hardware** (`StrongBox`/`TEE` y `SecureEnclave`) que firma DER |
| C7 | Informativo: Key Attestation, Play Integrity y App Attest producen artefactos que BLK-F1 podrá validar |

- **GO:** C1 a C6 en todos los dispositivos de la matriz. **GO con degradación:** C1 a C4 en todos y C6 en al menos un Android y un iPhone, pero algún gama baja solo tiene llave `Software` (C5 documentado): se acepta `WeakKeyStorage` para esa clase (ventana offline de 24 h, D25/RR-12). **NO-GO:** falla C1, C3 o C4 en cualquier plataforma, o C6 falla en todos los dispositivos de una plataforma, o al 4-dic no hay evidencia de C1 a C6.
- Salidas del plan ante un _no-go_, en ese orden: (a) evaluar módulos OSS con licencia permisiva (deben pasar **este mismo arnés y estos mismos vectores**); (b) hasta 40 h de un especialista nativo; (c) último recurso: llave de software con `WeakKeyStorage` y ventana de 24 h para todos, con ADR.

### 7. `WeakKeyStorage` (camino sin hardware seguro)

- Android: `generateKey` intenta StrongBox y cae a TEE ante **cualquier** falla de StrongBox (preferencia, no obligación); el nivel devuelto es siempre el real. Con `requireHardware: true` y una llave que quedaría en software, el módulo la borra y rechaza con `E_NO_SECURE_HARDWARE` sin dejar llave residual; con `requireHardware: false` devuelve `Software`. iOS: Secure Enclave si está disponible; si lo está pero la creación falla, se rechaza con `E_KEY_GENERATION_FAILED` y **no** se degrada en silencio a software.
- En Android 9 a 11 (API < 31) `KeyInfo` no distingue StrongBox de TEE después de crear la llave: `generateKey` devuelve el nivel exacto, pero `getKeyStorageLevel` puede decir `TEE` para una llave creada en StrongBox. El arnés lo tolera y lo registra; **la fuente de verdad del nivel es `attestationSecurityLevel` de la atestación**, que valida el servidor.
- **No verificado:** el comportamiento real en un gama baja sin StrongBox (C5); falta ejecutar T1 en esos dispositivos.

### 8. Cola cifrada (SQLCipher)

`expo-sqlite` con el _config plugin_ `useSQLCipher`, llave aleatoria de 256 bits en `expo-secure-store`, y guarda `PRAGMA cipher_version`: si no devuelve una versión, la app se niega a operar offline (falla cerrado). No se usa `withExclusiveTransactionAsync` con SQLCipher. Verificado: las banderas del _plugin_ aparecen en el `gradle.properties` y el `Podfile.properties.json` generados por `expo prebuild`; la lógica con dobles de base de datos. **No verificado:** SQLCipher realmente compilado por EAS, `cipher_version` real y que el archivo en disco no tenga la cabecera `SQLite format 3` (T4, criterio C4).

### 9. Contrato de errores del módulo

Diez códigos nativos (los nueve del contrato original más `E_KEYSTORE_FAILURE`) y tres exclusivos de la capa TypeScript:

- Nativos: `E_INVALID_ARGUMENT`, `E_KEY_NOT_FOUND`, `E_NO_SECURE_HARDWARE`, `E_UNSUPPORTED`, `E_UNSUPPORTED_PLATFORM`, `E_ATTESTATION_FAILED`, `E_INTEGRITY_FAILED`, `E_SIGN_FAILED`, `E_KEY_GENERATION_FAILED`, **`E_KEYSTORE_FAILURE`** (nuevo: el almacén de llaves de la plataforma —Android Keystore o Keychain— falló al consultar, leer o borrar una llave; **no** se usa para `sign` ni `generateKey`).
- Solo en TypeScript: `E_NATIVE_MODULE_UNAVAILABLE`, `E_INVALID_NATIVE_RESPONSE`, `E_UNKNOWN_NATIVE_ERROR` (un fallo fuera de contrato muestra un mensaje genérico; el original queda solo en `cause`, que no debe registrarse).
- Android y iOS validan igual los argumentos (mensaje no vacío en `sign`, opciones desconocidas rechazadas), de modo que quien llame al módulo sin pasar por TypeScript obtiene el mismo comportamiento.

### 10. Play Integrity: cuota y política (según la documentación de Google consultada el 2026-11-14; **no verificado contra consumo real**)

- Límite por omisión: **10,000** solicitudes por día por **número de proyecto de nube** (compartidas entre todas las instalaciones; las _preparaciones_ del proveedor estándar y las solicitudes clásicas cuentan juntas) y 10,000 descifrados por día en el servidor; máximo **5 preparaciones por minuto** por instancia de la app. Un aumento solo se concede con la app disponible en Google Play y el proyecto **vinculado** en Play Console, y puede tardar hasta una semana. Se pueden vincular hasta 5 proyectos por app: uno por ambiente.
- **Política propuesta:** el módulo **no** prepara el proveedor por su cuenta: lo hace en la primera solicitud y lo reutiliza en memoria hasta que Google diga que expiró (`INTEGRITY_TOKEN_PROVIDER_INVALID`). Preparar al vincular y bajo demanda; vincular el proyecto en Play Console y pedir el aumento **antes del piloto**; alertas de cuota desde el primer día. Ante `TOO_MANY_REQUESTS` el servidor **no bloquea** ni el marcaje ni la vinculación: registra la señal `DeviceIntegrityFailed` con la severidad configurable (SEC-015).
- `requestHash` ≤ 500 bytes UTF-8 (sección 4). El número de proyecto de nube **no** se guarda en el repositorio.
- **Pendiente de dispositivo:** el tiempo de _warm-up_ (la documentación dice "unos segundos", la mayoría bajo 10 s; _timeout_ recomendado de 1 min), qué responde la API a un _development build_ instalado por USB (token emitido frente a veredicto `UNLICENSED` / `UNRECOGNIZED_VERSION`), y el límite diario que muestra Cloud Console. Las cifras de esta sección se vuelven a confirmar con esas pruebas.

### 11. Key Attestation (para BLK-F1)

El módulo solo comprueba que la hoja lleve la extensión `1.3.6.1.4.1.11129.2.1.17`; **la cadena la valida el servidor**, nunca el teléfono. Según la página de Android consultada el 2026-11-14, la lista de raíces de Google cambia (una raíz nueva empieza a firmar cadenas en 2026 y los dispositivos que salen con Android 16 solo admiten _Remote Key Provisioning_, con certificados de vigencia más corta): el servidor debe tratar la lista de raíces como **actualizable sin desplegar código**, revisar el estado de revocación y comparar la llave pública de la hoja con la `publicKeyJwk` del vector. `PREGUNTA ABIERTA:` confirmar las raíces vigentes y la longitud de la cadena por fabricante cuando BLK-F1 valide.

### 12. Vectores dorados

- **Sintéticos (hechos):** `tests/vectors/envelope-v1/synthetic.json` — 100 sobres ficticios firmados con una llave efímera de .NET (incluidos 8 con el orden de claves invertido, 12 con emoji fuera del plano básico y 7 con `monotonicNs` mayor que 2^53), 23 negativos de 23 tipos (P1363, firma alterada, llave sustituida, flotante, claves duplicadas, etc.) y tres lectores: .NET (xUnit v3), TypeScript (Vitest con `node:crypto`) y Python (biblioteca estándar). Alterar un byte del sobre o de la firma hace fallar los tres. Se regeneran con `JORNADA_REGENERATE_VECTORS=1` (la prueba explícita no escribe nada sin esa variable).
- **De dispositivo (pendientes):** cada teléfono exporta `device-<plataforma>-<modelo>-<fecha>.json` a la misma carpeta. Las pruebas exigen por archivo: ≥ 100 firmas válidas, ≥ 5 negativos que no verifiquen, una `publicKeyJwk` distinta de la de los demás archivos, y que cada vector alterado en memoria (un carácter del sobre, un bit de `r`) deje de verificar. Mientras no exista ningún archivo `source = "device"`, la prueba de .NET y la de Vitest **se omiten con motivo visible**: el criterio C3 sigue sin cumplirse.
- **Ruta (`SUPUESTO`):** la normativa nombra tres rutas distintas: `tests/Jornada.Verifier.Tests/vectors/envelope-v1/` (07 §4.3), `tests/golden/device-signatures/` (11 §3) y la usada aquí, `tests/vectors/envelope-v1/`. Se eligió la última porque el proyecto del verificador aún no existe; al crearse BLK-F1-003 se mueve la carpeta y se ajusta `VectorFile.RelativeDirectory`. Va como cambio de documentación (sección «Cambios propuestos al paquete normativo») para unificar.
- La implementación de referencia de .NET (`RestrictedJcs`, `Es256Verifier`, `EnvelopeSignatureVerifier`) es **local al spike**: BLK-F1-003 y BLK-F1-006 aportan las definitivas y deben pasar estos mismos vectores.

### 13. Monorepo: pnpm y Metro

Resultado de la `PREGUNTA ABIERTA` de ADR-017 / 05 §15.1 ("`node-linker=hoisted` si Metro lo requiere"): con el enlazador **aislado** (por omisión de pnpm) funcionan, en la app de pruebas dentro del _workspace_, `expo export --platform android` y `--platform ios`, `expo prebuild` y la compilación Gradle con el autolinking de Expo SDK 58 / Metro 0.87. **`hoisted` no hizo falta y no se habilitó.** Tres controles negativos mostraron que tampoco hace falta declarar `@babel/runtime` en los paquetes del _workspace_. Se vuelve a validar cuando existan `apps/mobile` y `apps/kiosk`. Pines de SDK 58: `react` 19.3.0 y `react-native` 0.88.1 exactos (los de `bundledNativeModules.json`; con `react` 19.3.1 el renderer de `react-native` 0.88.1 falla en ejecución). Toolchain nativo verificado: Gradle 9.4.1, AGP 9.2.1, Kotlin 2.2.x, `compileSdk` 37.

## Tabla por dispositivo (_pendiente de ejecución_)

Se completa con el JSON de resultados de cada teléfono (guía de dispositivos §8, que indica de qué ruta del JSON sale cada celda). **Estas tablas están vacías a propósito: ningún dato de esta tabla se obtuvo en este spike.**

### Tabla A: llaves y firma

| Modelo | Sistema | Nivel de la llave (`generateKey`) | Nivel sin StrongBox | `generateKey` (ms) | `sign` p50 / p95 (ms) | `requireHardware: true` | 100 firmas verificadas (.NET y TypeScript) | `signDigest` | Observaciones |
|---|---|---|---|---|---|---|---|---|---|
| _Android 1 (≥ 1 con StrongBox)_ | | | | | | | PENDIENTE | | |
| _Android 2 (gama baja, sin StrongBox)_ | | | | | | | PENDIENTE | | |
| _iPhone 1_ | | | | | | | PENDIENTE | | |

### Tabla B: reloj, SQLCipher y atestación

| Modelo | Delta monotónico a 2 h (ms, minutos reales) | Reinicio detectado | Hora manipulada (SEC-014) | SQLCipher (versión y resultado) | Atestación (cadena / App Attest) | Play Integrity (token, ms, error) | Observaciones |
|---|---|---|---|---|---|---|---|
| _Android 1_ | | | | | | | PENDIENTE |
| _Android 2 (gama baja)_ | | | | | | | PENDIENTE |
| _iPhone 1_ | | | | | | | PENDIENTE |

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Firma IEEE P1363 (64 bytes, `r‖s`) | Obliga a convertir en el cliente; Android Keystore y CryptoKit devuelven DER de forma nativa y 07 §4.3 ya lo fija. El verificador de referencia la rechaza a propósito. |
| Normalizar `s` baja y rechazar `s` alta | Ni Android Keystore ni el Secure Enclave lo hacen; exigirlo en el cliente añade código sin cerrar ningún ataque real (la firma no entra en la idempotencia) y rechazar descartaría marcajes reales. |
| Firmar un digest ya calculado (`sign(sha256)`) en producción | Amplía las autorizaciones de la llave (`DIGEST_NONE`) y de su atestación, y no está demostrado que StrongBox/TEE/Secure Enclave lo admitan; se mide pero no se adopta. |
| `requestHash`/`clientDataHash` en hexadecimal (64 caracteres) | Dos codificaciones para el mismo digest llevan a divergencias entre cliente y servidor; base64url de 43 caracteres es la forma que ya usa el resto del contrato. |
| Reloj `systemUptime` (iOS) o `nanoTime` (Android) | No cuentan el reposo profundo (ADR-005 §3). |
| Depender de `node-linker=hoisted` | No hizo falta; el enlazador aislado funciona y es más estricto con las dependencias fantasma. |
| Módulo OSS existente para llaves en hardware | Es la salida (a) del plan ante un _no-go_; se evalúa solo si los teléfonos lo dictan, con licencia permisiva y pasando este mismo arnés. |

## Consecuencias

- **Positivas:** el contrato criptográfico del marcaje (formato, qué se firma, enlace de la atestación, errores) queda fijado y con vectores contra los que se prueban .NET, TypeScript y Python; BLK-F1 arranca con un verificador de referencia y con el módulo y el arnés ya escritos; el criterio de terminado está definido de forma medible.
- **Negativas y riesgos abiertos:** el módulo **nunca se compiló** con Xcode ni se ejecutó en hardware; si el primer _build_ de iOS o el primer teléfono lo desmienten, se corrige en `packages/device-keys/{android,ios}/`. Hasta que se cumplan C1 a C6 la decisión es _no-go_ y BLK-F1 no debe dar por bueno el módulo. El plazo (4-dic) y la disponibilidad de los teléfonos son del dueño.
- **Cadena de suministro nativa fuera de los _gates_:** `tools/check_licenses.py` solo cubre NuGet y npm. Las dependencias de Gradle (`com.google.android.play:integrity:1.6.0` y sus transitivas, con licencia "Play Integrity API Terms of Service" y "Android Software Development Kit License", **no permisiva**; JUnit 4.13.2 EPL-1.0 solo en pruebas) y de SwiftPM (`swift-crypto` y `swift-asn1`, Apache-2.0, solo para pruebas en Linux; `Package.resolved` ignorado) no se revisan ni se bloquean (no hay `gradle/verification-metadata.xml`). `PREGUNTA ABIERTA` para el dueño: ADR-005 y SEC-015 exigen Play Integrity y no hay alternativa permisiva, así que hace falta una decisión explícita (no se registró ninguna excepción). Antes de que el módulo pase a producto: verificación de dependencias de Gradle y un _gate_ para Gradle y SwiftPM.
- **Excepción de licencia npm registrada** (`tools/licenses/policy.json`): `lightningcss` y `lightningcss-*` (MPL-2.0, versión exacta 1.33.0, fecha de revisión 2026-11-14), herramienta de _build_ transitiva de `@expo/metro-config`, sin modificar y sin redistribuir dentro de la app; autorizada por el dueño en esta sesión. Cualquier otra licencia no permisiva es una `PREGUNTA ABIERTA`, no una excepción. `node-forge` (`BSD-3-Clause OR GPL-2.0`) pasa por la regla "OR con una alternativa permisiva": confirmar el criterio.

## Estado

**Propuesto — pendiente de ejecución en dispositivos (14-nov-2026).** Pasa a _Aceptado_ cuando el dueño complete las tablas A y B, el veredicto sea _go_ o _go con degradación_, y agregue la fila de aprobación en `registro-de-aprobaciones.md`. Hasta entonces el veredicto vigente es _no-go por falta de evidencia_.

## Cambios propuestos al paquete normativo (no aplicados; van en un PR de documentación aparte)

1. 07 §4.3: alinear la ruta de los vectores (hoy `tests/Jornada.Verifier.Tests/vectors/envelope-v1/`; 11 §3 dice `tests/golden/device-signatures/`; el spike usa `tests/vectors/envelope-v1/`) y fijar el esquema de los archivos de dispositivo.
2. 05 §6.1 y 10 BLK-F0-002: aclarar que `sign()` recibe el **mensaje** (JCS en UTF-8) y calcula SHA-256 adentro; `signDigest` es experimental. Fijar la codificación de `requestHash`/`clientDataHash` (sección 4) en 07 §4.3 y 05 §6.1.
3. ADR-017 y 05 §15.1: registrar el resultado de `node-linker` (sección 13) y los pines de SDK 58.
4. 05 §6.1: documentar los tres códigos solo de TypeScript y `E_KEYSTORE_FAILURE`; precisar la limitación de `KeyInfo` en API < 31, que `bootId` de iOS puede cambiar sin reinicio, que la lista de raíces de Key Attestation es actualizable y que los _development builds_ necesitan Metro al arrancar (usar un _build_ con JavaScript incluido, como el perfil `preview` de EAS, para el reposo y el reinicio).
5. 05 §24: cambiar la fila de ADR-021 de "Por escribir" a "Propuesto" una vez aceptado este ADR.
6. 10 / 08: agregar el riesgo de App Review por las señales de tiempo de arranque (sección 5) y la política de llaves huérfanas tras reinstalar en iOS (el Keychain puede conservarlas: a confirmar en teléfono) para BLK-F1.
7. 10 BLK-F0-002: escribir la regla _go/no-go_ y la matriz mínima (sección 6) en lugar de dejar "Terminado cuando" como única definición.

## Trazabilidad

D6, D18, D25, D50; ADR-005, ADR-015, ADR-017; RF-MAR-005, RF-MAR-006, RF-MAR-007; RNF-007, RNF-008; SEC-011, SEC-012, SEC-014, SEC-015, SEC-039; RN-007 (solo como contexto: lo implementa BLK-F1-006); RT-05; 05 §5.3, §6.1–§6.6, §15.1; 07 §4.3; 10 §3.1 BLK-F0-002; BLK-F1-003, BLK-F1-006, BLK-F1-013 (consumen estos vectores).
