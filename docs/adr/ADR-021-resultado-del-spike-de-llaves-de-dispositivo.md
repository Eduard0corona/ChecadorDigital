# ADR-021 — Resultado del spike de llaves de dispositivo (BLK-F0-002)

> **Metadatos de decisión (D46):** estado **Propuesto, veredicto PENDIENTE DE EJECUCIÓN** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: aprobado — D6 (marcaje sin conexión en Expo), ADR-005 · `mechanism`: **propuesto** (formato de firma, reloj monotónico, enlace de la atestación con el sobre, política de Play Integrity) · `approvedScope`: solo el principio · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `docs/normative/v0.4/registro-de-aprobaciones.md`).

> **Nota sobre el número y la carpeta.** El número ADR-021 está reservado por el paquete normativo (05 §24; 10 §3.1, BLK-F0-002 lo entrega) y el plan y los bloques siguientes (BLK-F1-003, BLK-F1-006, BLK-F1-013) lo citan por ese nombre. Por eso este archivo se llama `ADR-021-…` y no `ADR-IMP-###-…` como pide la convención de `docs/adr/README.md` para las decisiones de implementación. Es la única excepción. El paquete normativo **no se tocó**: la fila "ADR-021 _(reservado)_" de 05 §24 sigue diciendo "Por escribir" y su actualización va como cambio de documentación aparte (sección «Cambios propuestos al paquete normativo»).

> **Actualización del 12-dic-2026 (resolución delegada del dueño sobre las preguntas abiertas del PR #3).** El dueño resolvió los nueve puntos abiertos del spike. Este ADR **conserva su identificador y su estado** (Propuesto, veredicto pendiente) hasta que haya evidencia de dispositivo y ratificación; las precisiones de esa resolución se recogen aquí **como propuesta**, no como aceptación: formato de firma y retiro de `signDigest` (§1 y §2), regla _go/no-go_, matriz y reprogramación (§6), raíces de Key Attestation (§11), identidad del dispositivo, identificadores, cuentas y Apple (§14), y cadena de suministro nativa (Consecuencias). Ningún SEC ni el criterio de terminado se acreditan con esta actualización.

## Resumen

El spike construyó todo lo que se puede construir y verificar **sin un teléfono**: el módulo nativo `@jornada/device-keys` (Kotlin y Swift, **no probado en hardware**), la API TypeScript, la app de pruebas, la cola SQLCipher, el verificador .NET de referencia y los vectores dorados sintéticos. **Falta la mitad que solo se mide en dispositivos físicos:** la tabla por dispositivo (sección «Tabla por dispositivo»), los 100 vectores firmados por un teléfono real, el reposo de 2 h, el reinicio real y las atestaciones de Google y Apple.

**Veredicto: PENDIENTE DE EJECUCIÓN. Mientras no haya evidencia se trata como _no-go_** (regla de la sección 6): afirmar un _go_ sin teléfonos sería declarar algo que no se verificó. La fecha del plan para decidir era el **4 de diciembre de 2026** y pasó sin ejecución: **el veredicto vigente es NO-GO por falta de ejecución, no un fallo técnico demostrado** (resolución del dueño, 12-dic-2026). La prueba se reprograma sin bloquear los carriles web y backend (D60); la nueva fecha la fija el dueño. El procedimiento para ejecutarlo está en [`docs/development/blk-f0-002-guia-de-dispositivos.md`](../development/blk-f0-002-guia-de-dispositivos.md).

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
- **DER no es JOSE.** La firma es un DER de X9.62 en base64url, no la forma `r‖s` de JWS (RFC 7518 §3.4): el sobre usa su protocolo propio (`{envelope, signature}` con el JCS reconstruido por el servidor), no un JWS compacto. Resolución del dueño, punto 2.
- **Firmas con `s` alta: se aceptan** si la verificación criptográfica y el DER estricto son válidos (resolución del dueño, punto 2). Para toda firma válida `(r, s)`, `(r, n − s)` también lo es; Android Keystore y el Secure Enclave no normalizan `s`; rechazarlas descartaría cerca de la mitad de las firmas legítimas y contradice el invariante de no descartar un marcaje real. Es inocuo porque **la identidad y la idempotencia de un marcaje no dependen de los bytes de la firma**: `envelopeSha256` no cubre la firma y RN-023 compara `(TenantId, ClientPunchId)`, trabajador, dispositivo y ese hash. Lo prueban `PunchIdempotencyTests` (referencia local de RN-023, sin miembro de firma): la gemela de `s` alta, una segunda firma con otro _nonce_ y un sobre reordenado con la firma recodificada son **reintentos del mismo marcaje**; un DER no estricto (cero inicial redundante) se rechaza antes de consultar la idempotencia; contenido distinto con el mismo `ClientPunchId` es conflicto sin datos del original. En TypeScript, `envelope.test.ts` cubre la gemela de `s` alta y el rechazo del DER no estricto.
- **El orden de los miembros del sobre recibido es irrelevante:** el servidor reconstruye el JCS.
- **JWK de la llave pública:** `x` e `y` de **exactamente 32 bytes** en base64url; se rechaza cualquier miembro `d` (escalar privado); `alg`, si está, debe ser `ES256`, y `use`, si está, `sig`; se toleran metadatos como `kid`. Orden de evaluación determinista: llave, luego formato de firma, luego criptografía; un sobre fuera de perfil gana sobre una firma mal formada.
- Los errores del verificador y del canonicalizador llevan solo el tipo y la ruta del problema, **nunca valores del sobre** (coordenadas, enteros, comentarios): el sobre contiene datos personales (invariante 9). Límite que queda: la ruta puede incluir el nombre de una clave que el cliente haya elegido con forma de identificador (la referencia .NET sustituye por `<key>` los demás; la de TypeScript escribe cualquier clave ASCII). **BLK-F1-003 debe comparar cada clave con las del esquema del sobre, no con su forma, antes de escribir una ruta en `RejectedSubmission` o en un registro.**

### 2. Qué se firma: solo `sign(mensaje)`

- La única función de firma es `sign(message)`: ES256 sobre los bytes UTF-8 de `JCS(envelope)`, con SHA-256 aplicado **exactamente una vez, dentro del módulo** (`SHA256withECDSA` en Android, `signature(for: Data)` de CryptoKit en iOS), DER estricto y base64url sin relleno, como dice 07 §4.3 (aprobado técnicamente por el dueño el 12-dic-2026, punto 2). El plan escribe `sign(sha256)`; su redacción se alinea en el PR de documentación (sección «Cambios propuestos al paquete normativo»).
- **Este ADR no adopta la variante con digest ya calculado.** Por eso `signDigest` (que existía solo para medir esa variante) **se retiró** de la API pública de TypeScript, de los módulos de Android e iOS y del arnés; la columna `signDigest` de la tabla A desaparece. Con ella se fue `ENABLE_PREHASH_SIGNING`: las llaves de Android solo autorizan `DIGEST_SHA256` (privilegio mínimo; su atestación ya no muestra `DIGEST_NONE`), lo comprueba la prueba instrumentada, y una prueba de SwiftPM comprueba que no hay doble hash. Los vectores dorados y las pruebas de firmas alteradas se conservan sin cambios.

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
- **Riesgo de App Review (abierto, con dirección del dueño; §14):** Apple clasifica `systemUptime` y `mach_absolute_time` como "System boot time" dentro de las _APIs de razón requerida_ y las razones admitidas prohíben enviar esa información fuera del dispositivo; el módulo no usa esas llamadas, pero 05 §6.2 envía `monotonicNs` y `bootId` al servidor. Hay que validarlo con App Review y TestFlight, revisar el _Privacy Manifest_ y las API de razón requerida **incluidas las transitivas**, y minimizar `monotonicNs`/`bootId` al uso antifraude; no se inventa ninguna declaración. Propuesto como riesgo nuevo del plan (sección «Cambios propuestos al paquete normativo»).

### 6. Regla _go/no-go_ y matriz mínima (propuesta con las precisiones del dueño del 12-dic-2026)

El plan no define con precisión qué cuenta como _go_. El dueño aprobó los criterios C1 a C7 y la matriz mínima con las precisiones de abajo; quedan aquí **como propuesta** hasta aceptar este ADR. **Matriz mínima:** ≥ 2 Android físicos, uno de gama baja **sin** StrongBox, y ≥ 1 iPhone físico.

| ID | Criterio (por dispositivo salvo que se diga otra cosa) |
|---|---|
| C1 | Tras 2 h en reposo, el delta monotónico coincide con el reloj de pared ± 2 s |
| C2 | Un reinicio real se detecta (`bootId` o regresión del contador) |
| C3 | .NET verifica las 100 firmas del dispositivo (DER) y rechaza las alteradas; TypeScript coincide |
| C4 | El archivo SQLCipher no se abre sin llave ni con llave equivocada, no tiene la cabecera SQLite ni texto en claro |
| C5 | El camino sin hardware seguro (`WeakKeyStorage`) queda documentado con evidencia (`Software` y/o `E_NO_SECURE_HARDWARE`, sin llave residual), **acreditado en un dispositivo o clase sin hardware seguro** |
| C6 | **Al menos un Android y un iPhone** con llave **de hardware** (`StrongBox`/`TEE` y `SecureEnclave`) que firma DER |
| C7 | Key Attestation, Play Integrity y App Attest producen artefactos que BLK-F1 podrá validar. **Informativo para el spike; obligatorio antes de producto donde lo exija un SEC** (SEC-015) |

- **NO-GO:** cualquier criterio C1 a C4 no cumplido, **incluido C2 (reinicio)**, en cualquier dispositivo de la matriz; o C6 sin acreditar en una plataforma; o falta de ejecución.
- **GO:** C1 a C4 en todos los dispositivos de la matriz, C6 en todos (cada uno con llave de hardware) y C5 acreditado en un dispositivo o clase sin hardware seguro.
- **GO con degradación:** solo con C1 a C4 aprobados en todos, C6 acreditado por plataforma, C5 documentado, y la clase sin llave de hardware operando con `WeakKeyStorage` y la ventana offline de 24 h conforme a ADR y política (D25/RR-12). **Nunca** se simula una atestación exitosa (D60).
- **Estado al 12-dic-2026:** la fecha del 4-dic pasó sin ejecución. **NO-GO por falta de ejecución, no un fallo técnico demostrado.** Se reprograma la prueba sin bloquear los carriles web y backend (D60); la fecha nueva la fija el dueño, que aprovisiona cuentas y dispositivos y ejecuta la guía. Ninguna evidencia de hardware se declara sin artefactos reales.
- **Salidas ante un _no-go_ técnico** (cuando se ejecute y falle), en este orden: (a) evaluar primero módulos OSS con licencia permisiva (deben pasar **este mismo arnés y estos mismos vectores**); (b) contratar hasta 40 h de un especialista nativo y (c) la degradación general (llave de software con `WeakKeyStorage` y ventana de 24 h para todos) **requieren autorización específica del dueño o un ADR**. No se autoriza ningún gasto en este ADR.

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

El módulo solo comprueba que la hoja lleve la extensión `1.3.6.1.4.1.11129.2.1.17`; **la cadena la valida el servidor**, nunca el teléfono. Según la página de Android consultada el 2026-11-14, la lista de raíces de Google cambia (una raíz nueva empieza a firmar cadenas en 2026 y los dispositivos que salen con Android 16 solo admiten _Remote Key Provisioning_, con certificados de vigencia más corta): el servidor debe tratar la lista de raíces como **actualizable sin desplegar código**, revisar el estado de revocación y comparar la llave pública de la hoja con la `publicKeyJwk` del vector. **Resolución del dueño (punto 7), como requisito para BLK-F1:** las raíces se toman de las fuentes oficiales vigentes con un plan de rotación y de revocación (nunca confianza fija en el código sin forma de actualizarla); se verifica el _challenge_ del servidor y el vínculo de la llave con el dispositivo y el tenant; **no** se supone una longitud de cadena fija (varía por fabricante y con _Remote Key Provisioning_).

### 12. Vectores dorados

- **Sintéticos (hechos):** `tests/vectors/envelope-v1/synthetic.json` — 100 sobres ficticios firmados con una llave efímera de .NET (incluidos 8 con el orden de claves invertido, 12 con emoji fuera del plano básico y 7 con `monotonicNs` mayor que 2^53), 23 negativos de 23 tipos (P1363, firma alterada, llave sustituida, flotante, claves duplicadas, etc.) y tres lectores: .NET (xUnit v3), TypeScript (Vitest con `node:crypto`) y Python (biblioteca estándar). Alterar un byte del sobre o de la firma hace fallar los tres. Se regeneran con `JORNADA_REGENERATE_VECTORS=1` (la prueba explícita no escribe nada sin esa variable).
- **De dispositivo (pendientes):** cada teléfono exporta `device-<plataforma>-<modelo>-<fecha>.json` a la misma carpeta. Las pruebas exigen por archivo: ≥ 100 firmas válidas, ≥ 5 negativos que no verifiquen, una `publicKeyJwk` distinta de la de los demás archivos, y que cada vector alterado en memoria (un carácter del sobre, un bit de `r`) deje de verificar. Mientras no exista ningún archivo `source = "device"`, la prueba de .NET y la de Vitest **se omiten con motivo visible**: el criterio C3 sigue sin cumplirse.
- **Ruta (`SUPUESTO`):** la normativa nombra tres rutas distintas: `tests/Jornada.Verifier.Tests/vectors/envelope-v1/` (07 §4.3), `tests/golden/device-signatures/` (11 §3) y la usada aquí, `tests/vectors/envelope-v1/`. Se eligió la última porque el proyecto del verificador aún no existe; al crearse BLK-F1-003 se mueve la carpeta y se ajusta `VectorFile.RelativeDirectory`. Va como cambio de documentación (sección «Cambios propuestos al paquete normativo») para unificar.
- La implementación de referencia de .NET (`RestrictedJcs`, `Es256Verifier`, `EnvelopeSignatureVerifier`) es **local al spike**: BLK-F1-003 y BLK-F1-006 aportan las definitivas y deben pasar estos mismos vectores.

### 13. Monorepo: pnpm y Metro

Resultado de la `PREGUNTA ABIERTA` de ADR-017 / 05 §15.1 ("`node-linker=hoisted` si Metro lo requiere"): con el enlazador **aislado** (por omisión de pnpm) funcionan, en la app de pruebas dentro del _workspace_, `expo export --platform android` y `--platform ios`, `expo prebuild` y la compilación Gradle con el autolinking de Expo SDK 58 / Metro 0.87. **`hoisted` no hizo falta y no se habilitó.** Tres controles negativos mostraron que tampoco hace falta declarar `@babel/runtime` en los paquetes del _workspace_. Se vuelve a validar cuando existan `apps/mobile` y `apps/kiosk`. Pines de SDK 58: `react` 19.3.0 y `react-native` 0.88.1 exactos (los de `bundledNativeModules.json`; con `react` 19.3.1 el renderer de `react-native` 0.88.1 falla en ejecución). Toolchain nativo verificado: Gradle 9.4.1, AGP 9.2.1, Kotlin 2.2.x, `compileSdk` 37.

### 14. Identidad del dispositivo, identificadores, cuentas y Apple (propuesta; resolución del dueño, puntos 4, 5, 7 y 8)

- **Identidad del dispositivo (para BLK-F1):** identidad de instalación y registro de dispositivo, con revocación y reenrolamiento trazables; las identidades de empleado y de tenant van aparte. El `keyId` de App Attest es **por instalación o registro**, no por empleado como identidad de dispositivo. **No se recuperan ni se reasocian automáticamente** llaves antiguas del Keychain tras reinstalar o cambiar de cuenta: una instalación nueva se enrola de nuevo. Se prueban reinstalación, baja, rotación y pérdida, siempre con verificación del servidor (guía de dispositivos, T1b y lista de iPhone de `ios-notes.md`). El módulo sigue sin borrar llaves por su cuenta (idempotencia del contrato); quién lo hace lo define BLK-F1.
- **Identificadores y cuentas:** primero con el arnés separado (`mx.jornada.devicekeys.spike`) y después, **obligatoriamente**, con los identificadores definitivos `mx.jornada.app` / `mx.jornada.kiosk` que correspondan, en cuentas de la organización (Google Play, Google Cloud, Apple Developer, EAS) que aprovisiona el dueño, en entornos de prueba. No se reutilizan credenciales de producción ni se exponen secretos (Key Vault, invariante 11).
- **EAS:** solo el plan gratuito si basta; se verifica la cuota real y que la capacidad App Attest quede habilitada en el App ID (a mano si EAS no la sincroniza). Ningún plan de pago está autorizado.
- **Apple:** validar App Review, _Privacy Manifest_ y API de razón requerida (incluidas las transitivas), TestFlight y el tratamiento minimizado de `monotonicNs`/`bootId` (§5). El cuestionario de cifrado y exportación (SQLCipher, ECDSA) lo revisa el responsable legal o comercial antes del piloto. No se inventan declaraciones ni se afirman exenciones.

## Tabla por dispositivo (_pendiente de ejecución_)

Se completa con el JSON de resultados de cada teléfono (guía de dispositivos §8, que indica de qué ruta del JSON sale cada celda). **Estas tablas están vacías a propósito: ningún dato de esta tabla se obtuvo en este spike.**

### Tabla A: llaves y firma

| Modelo | Sistema | Nivel de la llave (`generateKey`) | Nivel sin StrongBox | `generateKey` (ms) | `sign` p50 / p95 (ms) | `requireHardware: true` | 100 firmas verificadas (.NET y TypeScript) | Observaciones |
|---|---|---|---|---|---|---|---|---|
| _Android 1 (≥ 1 con StrongBox)_ | | | | | | | PENDIENTE | |
| _Android 2 (gama baja, sin StrongBox)_ | | | | | | | PENDIENTE | |
| _iPhone 1_ | | | | | | | PENDIENTE | |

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
| Firmar un digest ya calculado (`sign(sha256)`, la antigua `signDigest`) | Amplía las autorizaciones de la llave (`DIGEST_NONE`) y de su atestación, y no está demostrado que StrongBox/TEE/Secure Enclave lo admitan. No se adopta y se retiró de la API (resolución del dueño, 12-dic-2026). |
| `requestHash`/`clientDataHash` en hexadecimal (64 caracteres) | Dos codificaciones para el mismo digest llevan a divergencias entre cliente y servidor; base64url de 43 caracteres es la forma que ya usa el resto del contrato. |
| Reloj `systemUptime` (iOS) o `nanoTime` (Android) | No cuentan el reposo profundo (ADR-005 §3). |
| Depender de `node-linker=hoisted` | No hizo falta; el enlazador aislado funciona y es más estricto con las dependencias fantasma. |
| Módulo OSS existente para llaves en hardware | Es la salida (a) del plan ante un _no-go_ técnico y la primera que se evalúa; se evalúa solo si los teléfonos lo dictan, con licencia permisiva y pasando este mismo arnés. |
| Normalizar o usar los bytes de la firma en la identidad del marcaje | Haría de la maleabilidad de ECDSA un duplicado: la gemela de `s` alta o una nueva firma del mismo sobre parecerían otro marcaje. La identidad es la de RN-023 (§1). |

## Consecuencias

- **Positivas:** el contrato criptográfico del marcaje (formato, qué se firma, enlace de la atestación, errores) queda fijado y con vectores contra los que se prueban .NET, TypeScript y Python; BLK-F1 arranca con un verificador de referencia y con el módulo y el arnés ya escritos; el criterio de terminado está definido de forma medible.
- **Negativas y riesgos abiertos:** el módulo **nunca se compiló** con Xcode ni se ejecutó en hardware; si el primer _build_ de iOS o el primer teléfono lo desmienten, se corrige en `packages/device-keys/{android,ios}/`. Hasta que se cumplan los criterios de la sección 6 la decisión es _no-go_ y BLK-F1 no debe dar por bueno el módulo. El plazo del 4-dic pasó sin ejecución (NO-GO por falta de ejecución); la nueva fecha, las cuentas y los teléfonos son del dueño.
- **Cadena de suministro nativa (resolución del dueño, punto 1).** Con D52 no hay escáner de licencias en CI: cada dependencia se revisa en el PR con versión, licencia, obligaciones y aprobación (D62). El dueño **aprobó la integración técnica y una excepción acotada** para el SDK oficial `com.google.android.play:integrity` 1.6.0 y sus transitivas necesarias (Play Integrity API Terms of Service; Android Software Development Kit License; Play Core SDK Terms of Service), **condicionada** a identificar versión, términos exactos, obligaciones y compatibilidad con la distribución y la privacidad antes de pasar a producto (D60, D62); no se aceptan contratos ni gastos automáticamente. JUnit 4.13.2 (EPL-1.0) queda aprobado técnicamente **solo para pruebas**, sin redistribuirse en el producto. El inventario de Gradle y SwiftPM con versiones fijadas, SHA-256 y obligaciones, el procedimiento exacto para `gradle/verification-metadata.xml` (**pendiente**: no se pudo generar en este entorno) y `Package.resolved` (**pendiente**), y la propuesta de una compuerta verificable de dependencias compatible con D52 están en la nota del spike (`docs/development/blk-f0-002-spike-llaves-de-dispositivo.md`, sección 5).
- **Excepción de licencia npm** (declarada en el PR; antes en `tools/licenses/policy.json`, retirado por D52): `lightningcss` y `lightningcss-*` (MPL-2.0, versión exacta 1.33.0, fecha de revisión 2026-11-14), herramienta de _build_ transitiva de `@expo/metro-config`, sin modificar y sin redistribuir dentro de la app; autorizada por el dueño. Se mantiene **sin ampliarla**. `node-forge` 1.4.4 (herramienta de `@expo/cli`, no va en la app): la expresión exacta de su `package.json` es `(BSD-3-Clause OR GPL-2.0)` y su `LICENSE` ofrece las dos; se usa la alternativa BSD-3-Clause y se conserva el aviso ("Copyright (c) 2010, Digital Bazaar, Inc."), como pidió el dueño (punto 6). `ua-parser-js` 0.7.41 (de `expo-device`) **no** recibe `trustPolicyExclude`: el arnés evita `expo-device` y el paquete no está en `pnpm-lock.yaml`.

## Estado

**Propuesto — pendiente de ejecución en dispositivos (14-nov-2026; precisiones del dueño recogidas como propuesta el 12-dic-2026).** Pasa a _Aceptado_ cuando el dueño complete las tablas A y B, el veredicto sea _go_ o _go con degradación_ según la sección 6, y agregue la fila de aprobación en `registro-de-aprobaciones.md`. Hasta entonces el veredicto vigente es **_no-go_ por falta de ejecución** (no un fallo técnico demostrado).

## Cambios propuestos al paquete normativo (no aplicados; van en un PR de documentación aparte)

1. 07 §4.3: alinear la ruta de los vectores (hoy `tests/Jornada.Verifier.Tests/vectors/envelope-v1/`; 11 §3 dice `tests/golden/device-signatures/`; el spike usa `tests/vectors/envelope-v1/`) y fijar el esquema de los archivos de dispositivo.
2. 05 §6.1 y 10 BLK-F0-002: `sign()` recibe el **mensaje** (JCS en UTF-8) y aplica SHA-256 una sola vez adentro; no hay variante con digest. 07 §4.3: DER estricto (no JOSE), `s` alta aceptada, identidad e idempotencia sin los bytes de la firma (RN-023). Fijar la codificación de `requestHash`/`clientDataHash` (sección 4) en 07 §4.3 y 05 §6.1.
3. ADR-017 y 05 §15.1: registrar el resultado de `node-linker` (sección 13) y los pines de SDK 58.
4. 05 §6.1: documentar los tres códigos solo de TypeScript y `E_KEYSTORE_FAILURE`; precisar la limitación de `KeyInfo` en API < 31, que `bootId` de iOS puede cambiar sin reinicio, que la lista de raíces de Key Attestation es actualizable y que los _development builds_ necesitan Metro al arrancar (usar un _build_ con JavaScript incluido, como el perfil `preview` de EAS, para el reposo y el reinicio).
5. 05 §24: cambiar la fila de ADR-021 de "Por escribir" a "Propuesto" una vez aceptado este ADR.
6. 10 / 08 y modelo de amenazas (antes de producto): riesgo de App Review por las señales de tiempo de arranque (sección 5); identidad del dispositivo, `keyId` de App Attest por instalación, llaves huérfanas sin reasociación automática y raíces de Key Attestation actualizables (secciones 11 y 14).
7. 10 BLK-F0-002: escribir la regla _go/no-go_ con las precisiones del dueño y la matriz mínima (sección 6) en lugar de dejar "Terminado cuando" como única definición.

## Trazabilidad

D6, D18, D25, D50, D52, D60, D62; ADR-005, ADR-015, ADR-017; RN-023 (identidad e idempotencia del marcaje, §1); RF-MAR-005, RF-MAR-006, RF-MAR-007; RNF-007, RNF-008; SEC-011, SEC-012, SEC-014, SEC-015, SEC-039; RN-007 (solo como contexto: lo implementa BLK-F1-006); RT-05; 05 §5.3, §6.1–§6.6, §15.1; 07 §4.3; 10 §3.1 BLK-F0-002; BLK-F1-003, BLK-F1-006, BLK-F1-013 (consumen estos vectores).
