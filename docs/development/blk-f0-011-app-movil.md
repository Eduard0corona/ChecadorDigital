# BLK-F0-011 — App móvil base

> **Estado (2-dic-2026):** en curso, en PR por partes.
> 1. **11a** (Eduard0corona/ChecadorDigital#95): `apps/mobile` con Expo SDK 58, Expo Router, React Native Paper con el tema de `@jornada/tokens`, los textos de `@jornada/i18n`, la configuración nativa endurecida, los perfiles de EAS, OTA preparada y apagada, el ayudante de `FLAG_SECURE`, y `ci-mobile.yml` con typecheck, Jest y la verificación estática de permisos de TST-077 (§1).
> 2. **11b** (este PR): inicio de sesión Code + PKCE (`expo-auth-session`, `expo-web-browser`) contra el cliente `jornada-mobile` con App/Universal Links, tokens en `expo-secure-store`, el transporte móvil del cliente de la API (Bearer, `X-App-Version`, un *refresh* ante 401, manejo de `426`), las pantallas de inicio de sesión, de sesión y de actualización obligatoria, y el *bundle* de Metro en CI (§2).
> 3. **Parte con dispositivos** (espera al dueño): el *development build* en un Android de gama baja y un iPhone, el build de EAS `preview` y el humo de Maestro en emulador Android con la etiqueta `build`, la integración del módulo `@jornada/device-keys` del spike (BLK-F0-002) y el arranque en frío medido (§3).

## 1. La app y su configuración (parte 11a)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Catálogo `mobile` | `pnpm-workspace.yaml` | Las versiones de Expo SDK 58 (`expo ~58.1.0`, React 19.3.0, React Native 0.88.1, los módulos de Expo, Paper, Jest con `jest-expo`). Un catálogo con nombre, aparte del de la web: React Native fija su versión de React y no debe arrastrar a la web. Todas MIT. |
| `app.config.ts` | `apps/mobile` | La configuración de Expo en TypeScript. iOS 16.4 y Android 9 (API 28) como mínimos (RNF-016); `allowBackup: false`, R8 con *shrink* de recursos, sin tráfico en claro en release (SEC-041); permisos bloqueados (ubicación en segundo plano, servicio en primer plano de ubicación, micrófono, ventana superpuesta y almacenamiento compartido); App Transport Security estricto en la variante de release; `runtimeVersion: fingerprint`. |
| OTA (EAS Update) | `app.config.ts` | Preparada y apagada (05 §15.3): con `JORNADA_UPDATES_URL` se enciende y exige la firma de código (`certs/certificate.pem`, `rsa-v1_5-sha256`); la llave privada nunca entra al repositorio. Sin la URL, `updates.enabled` es `false`. |
| `eas.json` | `apps/mobile` | Perfiles `development` (*development client*, distribución interna), `preview` (APK interna, canal `pilot`) y `production` (canal `production`, versión remota con incremento). `preview` y `production` fijan `APP_VARIANT=production`, la variante que CI verifica. |
| `app/_layout.tsx`, `app/index.tsx` | `apps/mobile/app` | Expo Router con `SafeAreaProvider`, i18next y `PaperProvider` con el tema que sigue al sistema (09 §2.3); la primera pantalla dice qué es la app y que el inicio de sesión llega pronto (sin cadenas fijas: la regla `jornada/no-literal-ui-text` cubre `app/` y `src/`). |
| `src/theme.ts` | `apps/mobile/src` | `MD3LightTheme` y `MD3DarkTheme` con `paperColors` y `roundness` de `@jornada/tokens/paperTheme` (09 §2.2-§2.3). |
| `src/useSecureScreen.ts` | ídem | El ayudante de `FLAG_SECURE` (SEC-039, SEC-041; 05 §15.3): marca segura la pantalla que lo llama mientras está montada (`expo-screen-capture`). Lo usarán la selfie y el historial cuando lleguen sus bloques. |
| `scripts/permissions.ts`, `scripts/check-permissions.mts` | `apps/mobile/scripts` | TST-077 (PRV-014, NRM-051, RF-VER-001 CA1) y SEC-041 (base) sin dispositivo: `expo config --type introspect --json` corre todos los *config plugins* sin generar `android/` ni `ios/` y deja el `AndroidManifest.xml` y el `Info.plist` resueltos; el *script* falla si hay un permiso de Android fuera de la lista permitida (`INTERNET`, `VIBRATE`), ubicación "siempre" o micrófono en iOS, `UIBackgroundModes` de ubicación o audio, respaldo permitido, o tráfico en claro en release. |
| `ci-mobile.yml` | `.github/workflows` | El check `Mobile (typecheck, Jest, permisos TST-077)` de 11 §5.1 ("PR móvil", bloquea merge, ≤ 10 min sin build): install filtrado a `@jornada/mobile...` → typecheck → Jest → `check:permissions`. El typecheck, el lint y Jest de la app también corren con el workspace en CI Frontend. |

### Decisiones

- **Continuous Native Generation**: `android/` e `ios/` no se versionan (`.gitignore`); los genera `expo prebuild` en EAS a partir de `app.config.ts` y los *config plugins*. Así la configuración nativa revisada en el PR es la que llega al binario, y la verificación de permisos corre sobre ella.
- **La verificación de permisos es una lista permitida, no solo una lista prohibida.** `android.permissions: []` no quita lo que la plantilla de Expo declara (el almacenamiento compartido, `SYSTEM_ALERT_WINDOW`), así que esos van en `blockedPermissions` (Expo los marca con `tools:node="remove"`), y cualquier permiso nuevo que traiga un módulo hace fallar CI hasta que se agrega a `ALLOWED_ANDROID_PERMISSIONS` con su justificación en el PR. La lista prohibida de TST-077 se reporta aparte con su mensaje propio.
- **`VIBRATE` está permitido**: es un permiso normal, sin datos personales, que declara la plantilla de Expo; servirá de retroalimentación al marcar (UX-010).
- **ATS estricto solo en la variante de release.** El *development build* conserva el valor de Expo para cargar el *bundle* de Metro por HTTP en la red local; la variante `production` (la de `preview` y `production` en EAS, y la que verifica CI) fija `NSAllowsArbitraryLoads: false` y `usesCleartextTraffic: false`.
- **Sin Expo Go**: SQLCipher y `@jornada/device-keys` son nativos, así que la app corre en *development builds* (D6, 05 §15.3); `pnpm --filter @jornada/mobile start` abre Metro para el *development client*.
- **Jest con `jest-expo`** y React Native Testing Library 14 (su `render` es asíncrono); las globales de Jest se importan de `@jest/globals`, y `react-native-safe-area-context` usa su *mock* oficial.
- **`@parcel/watcher` en `ignoredBuiltDependencies`**: lo arrastra Metro y su *script* de instalación solo compila un binario opcional; Metro funciona sin él (con `strictDepBuilds`, una dependencia con *script* sin decidir rompe el install).
- **SUPUESTO: `mx.jornada.app`** como `bundleIdentifier` de iOS y `package` de Android, hasta que el dueño registre las apps en las tiendas. Cambiarlo después de publicar es imposible sin una app nueva, así que se confirma antes del primer build de tienda.
- **iOS 16.4 y Android API 28** como mínimos. RNF-016 (`SUPUESTO:` "iOS 16+ y Android 9 (API 28)+, a validar contra el SDK de Expo elegido") queda validado así: el SDK 58 exige iOS 16.4 (`expo-modules-core`), de modo que iOS 16.0–16.3 quedan fuera; Android 9 se mantiene (React Native 0.88 pide API 24). Cambio a docs propuesto: precisar RNF-016 a "iOS 16.4+" en un PR de documentación.

## 2. Inicio de sesión y cliente de la API (parte 11b)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `apiFetch`, `setApiTransport` | `packages/api-client/src/mutator/fetch.ts` | El *mutator* que llaman todas las funciones generadas por Orval, igual en cada plataforma (07 §6, "*mutators* por plataforma"): método, `Accept`, `ApiProblem` (07 §1.3) y el cuerpo. Lo que cambia por plataforma es el **transporte**: el de la web es el de siempre (`webTransport`: mismo origen, cookie del BFF, `X-CSRF`), y la app pone el suyo al arrancar. `ApiProblem` vive en `problem.ts` y ahora sabe de `isUpgradeRequired` (426). |
| `createNativeTransport` | `packages/api-client/src/mutator/native.ts` | El transporte del teléfono (*mutator* `native` de 07 §6): `Authorization: Bearer` y `X-App-Version` (`0.1.0+mobile`, 07 §1.10) al origen HTTPS de la API, sin cookies. Ante un 401 que rechaza el token (`code: "Unauthenticated"` o `WWW-Authenticate: Bearer error="invalid_token"`) pide un *refresh* y repite la misma solicitud una vez. Cualquier otro 401 (`ReauthenticationRequired`, `MfaRequired`) llega a la app tal cual, porque un token renovado conserva `auth_time` y `amr`. Un token nunca sale hacia otro origen: una URL que resuelve fuera de la API se rechaza antes de enviarse. |
| `Session` | `apps/mobile/src/auth/session.ts` | La sesión (05 §8.2): el *refresh token* en el almacén seguro y el *access token* (15 min) en memoria. Un solo *refresh* a la vez para todas las solicitudes, y un 401 a un token ya reemplazado toma el nuevo sin otro *refresh*. El *refresh token* rotado se guarda antes de usar su *access token*; si el almacén falla dos veces (Keychain con el teléfono bloqueado, Keystore), se conserva en memoria y se vuelve a escribir en el siguiente uso, nunca se vuelve al ya canjeado. `invalid_grant` termina la sesión; un fallo de red no. Un cierre de sesión durante un *refresh* gana: el resultado tardío se descarta y su *refresh token* se revoca. |
| `secureTokenStore` | `apps/mobile/src/auth/tokenStore.ts` | `expo-secure-store` (Keychain / Keystore) con `WHEN_UNLOCKED_THIS_DEVICE_ONLY`: solo con el teléfono desbloqueado y nunca en un respaldo ni en otro dispositivo (SEC-039). |
| `createOidcClient` | `apps/mobile/src/auth/oidc.ts` | `jornada-mobile` contra Jornada.Identity: Authorization Code + PKCE (S256) en el navegador del sistema, con el `state` que genera y comprueba `expo-auth-session`. Pide los alcances `openid offline_access api`. En iOS la sesión del navegador es efímera. El documento de descubrimiento se lee una vez por arranque. |
| `parseAppConfig` | `apps/mobile/src/config.ts`, `app.config.ts` | `JORNADA_API_URL` y `JORNADA_ISSUER` (HTTPS) del perfil de EAS, y la redirección `https://<JORNADA_APP_LINK_HOST>/auth/callback`. Con ese *host* se generan el `intent-filter` con `autoVerify` de Android y el `associated-domains` de iOS. Sin configuración válida, la app lo dice en vez de iniciar sesión en cualquier parte. |
| Pantallas | `apps/mobile/app/index.tsx`, `src/screens/` | Inicio de sesión (un botón; contraseña, segundo factor y tenant ocurren en Jornada.Identity), sesión (`GET /me/session` con el Bearer del teléfono, que prueba todo el camino, y cerrar sesión) y actualización obligatoria (cualquier 426, RNF-028). La caché de TanStack Query se vacía cada vez que termina la sesión. |
| `singletons.js`, `check:bundle` | `apps/mobile` | Una sola copia de React y de TanStack Query, la de la app, en Metro y en Jest. pnpm le da a `@jornada/api-client` su propio `node_modules` con el React de la web, y sus *hooks* correrían contra un segundo React. `ci-mobile.yml` empaqueta Android con Metro (`expo export`, unos 25 s) y falla si el *source map* tiene más de una copia. Comprobado en local: sin la resolución, TanStack Query entra dos veces. |

### Decisiones

- **Un *mutator*, dos transportes.** Orval admite un solo *mutator* por configuración. Por eso `apiFetch` es común y el transporte se elige al arrancar. La web no cambia de comportamiento (mismas pruebas, más la de 426 y la de una cancelación sin `DOMException`, que React Native no tiene).
- **Solo se guarda el *refresh token*.** El *access token* dura 15 min y se pide de nuevo al arrancar; así el almacén guarda un solo secreto, y uno que el servidor puede revocar.
- **Los *refresh* van en serie.** Jornada.Identity no tiene tolerancia a la reutilización (`SetRefreshTokenReuseLeeway(TimeSpan.Zero)`, SEC-026): dos *refresh* concurrentes con el mismo token revocarían toda la autorización. El `SUPUESTO` de BLK-F0-006 ("los clientes serializan sus *refresh*") se cumple en `Session.refresh`.
- **Un token rotado nunca se descarta** (MAJOR de Eduard0corona/ChecadorDigital#97): cuando llega el nuevo, OpenIddict ya canjeó el anterior, y mandarlo otra vez revocaría toda la autorización. Las escrituras y el borrado del almacén van en orden, y cada escritura guarda el token vigente cuando corre. Si la app se cierra antes de poder escribirlo, el siguiente arranque tendrá que iniciar sesión otra vez: es el único caso que queda.
- **SUPUESTO: tras un 401 que rechaza el token se repite la solicitud, también POST, PATCH y DELETE**, aunque 07 §6 reintenta solo métodos idempotentes: ese 401 lo produce la autenticación antes de que corra el *endpoint*, así que la primera solicitud no hizo nada. Los reintentos por red siguen siendo del llamador (TanStack Query solo reintenta lecturas). MINOR de #97.
- **Cerrar sesión revoca el *refresh token*** (`/connect/revoke`) además de borrarlo. Sin red, la sesión local termina igual.
- **Sesión efímera del navegador en iOS** (`preferEphemeralSession`): no deja la cookie de Jornada.Identity, así que el siguiente inicio de sesión pide credenciales y segundo factor. En Android, Custom Tabs comparte las cookies de Chrome; si eso importa, el cierre de sesión agregará el *end session* del servidor.
- **SUPUESTO: la redirección `jornada://auth/callback` solo en *development builds***, cuando no hay *host* de App Links (PKCE protege el código aunque otra app reclame el esquema). La variante de release solo acepta HTTPS. Para desarrollo local, el *migrator* necesita `Identity__Clients__Mobile__RedirectUris__0=jornada://auth/callback`; en los ambientes desplegados, solo la URL HTTPS del App Link.
- **SUPUESTO: `WHEN_UNLOCKED_THIS_DEVICE_ONLY`.** La sincronización en segundo plano de la cola offline (BLK-F1-014) puede necesitar `AFTER_FIRST_UNLOCK_THIS_DEVICE_ONLY`; lo decide ese bloque.
- **Llegan después:** el *refresh* con `device_assertion` y `X-Device-Id` con la vinculación del dispositivo (BLK-F1-011), la `Idempotency-Key` automática con el marcaje móvil (BLK-F1-012), y la URL de la tienda en la pantalla de actualización cuando existan las fichas.
- **Riesgo a verificar en dispositivo:** la redirección HTTPS dentro de `ASWebAuthenticationSession` depende de la versión de iOS (los *callbacks* HTTPS llegaron en iOS 17.4). En iOS 16.4–17.3 hay que comprobar en el iPhone de referencia que el App Link regresa a la app; si no, el plan B es el esquema propio con PKCE solo para esas versiones, con su `PREGUNTA ABIERTA` al dueño.

## 2b. Épocas de la sesión en la app (corrección posterior)

**Qué cambia.** Antes, la app vaciaba su caché solo al pasar a `signedOut`, y `Session.#set('signedIn')` no avisaba cuando el estado anterior también era `signedIn`. Por eso un inicio de sesión de otra persona o de otro tenant sin pasar por `signedOut` conservaba la caché anterior. Ahora la sesión tiene una **época local observable** y cada época tiene su propia caché:

- **`Session.epoch`** (`src/auth/session.ts`) cambia antes de admitir una autenticación nueva, en `signIn`, apenas llegan los tokens. También cambia cuando la sesión termina (salida o expiración) y cuando el servidor dice otra identidad (`restart`). Avisa a sus oyentes aunque el estado siga en `signedIn`. **No** cambia cuando el token solo rota, ni con un inicio de sesión cancelado. El refresco tardío de una sesión anterior ya lo descartaba `#generation`, y no toca la época nueva.
- **Una caché por época** (`src/epochs.ts`, `src/queryClient.ts`):
  - `createEpochStore` da un `QueryClient` nuevo a cada época, nunca el de las pantallas sin sesión, y el mismo mientras dura.
  - `AppProviders` dibuja las pantallas de una sesión dentro de un `QueryClientProvider` con el cliente de su época y la época como `key`. Otra época es otro árbol, sin el estado de pantalla de la anterior.
  - Las pantallas sin sesión siguen con el cliente de los servicios.
- **Al terminar una época**, cuando ya se desmontaron sus pantallas, su cliente se retira (`retireClient`). Es el mismo diseño de la web en #582 (`docs/development/blk-f0-010-web-base.md` §5b):
  - sus mutaciones pendientes pierden sus callbacks de hook y no se reintentan ni empiezan (`EpochMutationCache.canRun`), y la regla de reintento por omisión tampoco reintenta;
  - sus lecturas se cancelan y su caché se olvida;
  - la app no tiene hoy efectos globales (navegación tras `await mutateAsync`, avisos) que cercar; `isRetired(client)` queda para el código que los agregue;
  - lo que el servidor ya aceptó pertenece a esa época: no se revierte ni se repite.
- **La identidad la da el servidor** (`IdentityGate` en `src/AppProviders.tsx`):
  - Las pantallas de una época esperan `GET /me/session` y se atan a la identidad que dice el servidor: tenant, persona, roles y permisos (`identityOf`), nunca datos del teléfono.
  - Si la misma época lee después otra identidad (un refresco que trae otro tenant o permisos), la frontera se cierra (`restart`: otra época) y se verifica de nuevo.
  - Si no se puede leer la identidad, no se muestra nada de la sesión, solo el error con su código de soporte, «Reintentar» y «Cerrar sesión».
  - Una lectura posterior rechazada por el servidor (401, 403 u otro 4xx) también deja de mostrar la sesión, aunque antes hubiera una respuesta. Una lectura que falla por la red, por un 429 o por un 5xx es transitoria y conserva las pantallas, como en la regla de la web (comentario `8170225241`).
  - La actualización obligatoria (426) pasa.

- **El transporte del teléfono también respeta la época** (`sessionTransport` en `src/services.ts`, opción `epoch` de `createNativeTransport` en `packages/api-client/src/mutator/native.ts`; comentario `8170225241`). Cada petición queda ligada a la época en la que se admite, y se comprueba en tres momentos:
  - después de leer el token, antes de salir: si la época cambió, no sale; es una cancelación (`AbortError`);
  - cuando llega un 401, antes de cualquier refresco: si la época cambió, la app ve el 401;
  - después del refresco, antes de volver a enviarla.

  Así, una mutación de A cuyo 401 llega después de que B inició sesión nunca se refresca ni se vuelve a enviar con el token de B. Antes del cambio sí pasaba: `Session.refresh(refused)` devolvía el token vigente de B y el transporte reenviaba la petición. La prueba lo mostró antes de la corrección. El refresco legítimo de la misma sesión sigue igual: una sola vez y la misma petición otra vez. Sin `epoch`, el transporte se porta como antes, y la web no lo usa.

**Por qué.** SEC-003 y AI-01 §4 inv. 9 son invariantes: ningún dato de una persona o un tenant bajo otro, aunque hoy la app no ofrezca cambio de cuenta ni de tenant. Lo pidieron las recomendaciones técnicas del asistente autorizado por Eduardo: comentario `8166798332` (la parte móvil, en este PR aparte), comentario `8167508930` (cerrar también los reintentos de la época anterior) y comentario `8170225241` (el reintento del transporte tras un 401 y el verificador después de una relectura).

**Cola de marcajes sin conexión (D18, RN-007).** En `main` la app todavía no tiene marcaje ni cola: el marcaje en línea llega con BLK-F1-012 y la cola cliente con BLK-F1-014. Nada de este PR descarta ni repite un marcaje. La recomendación técnica del asistente autorizado por Eduardo (comentario `8170225241`) fija las reglas pendientes para 012 y 014. Solo se anotan aquí, no se implementan:

- **La cola es cifrada y durable** (SQLCipher verificado; D18, RN-007, 05 §6.3, 10 BLK-F1-014), distinta de la caché de pantalla y de sus épocas efímeras.
- **Cada sobre firmado conserva lo que tenía al capturarse:** el tenant, el sujeto (el trabajador acreditado), el dispositivo con su llave, el vínculo vigente, el `deviceSeq` y su idempotencia. El dueño del sobre no se infiere de la sesión que sincroniza, y la evidencia no cambia al cambiar de sesión.
- **Solo la misma identidad acreditada drena sus propios lotes,** en el ámbito y el dispositivo autorizados. Se conservan las reglas del servidor de BLK-F1-013: identidad a la captura, revocación posterior, FIFO y rechazos.
- **El kiosco es otra frontera:** su identidad de dispositivo y su autorización de sincronización son distintas, y nunca se reutiliza la sesión de un trabajador para otros.
- **Cerrar la sesión con pendientes sigue bloqueado** (10).
- **Si una expiración, una revocación o un cambio forzado lo impone,** se protege la cola y se bloquea su exposición y su sincronización bajo otra identidad. Los pendientes se conservan, con una ruta de recuperación o soporte según la política aprobada.
- **Nunca hay borrado automático, nueva firma ni reenvío cruzado.** «Nunca descartar por un cambio de sesión» no significa retención indefinida, ni saltarse la retención, ARCO o los rechazos normativos, ni garantizar que el servidor lo acepte.
- **La interfaz confirma un marcaje solo después de guardarlo de forma durable.** Mantiene el estado incierto y la deduplicación, sin fabricar hora ni recibo.
- **Pruebas pendientes:**
  - sin conexión al arrancar con una identidad ya acreditada y un vínculo válido; sin identidad o sin vínculo, la captura se niega;
  - A captura y pierde la sesión, B no ve ni drena lo de A, A vuelve y reanuda FIFO sin duplicados;
  - reinicio, o almacén no disponible;
  - expiración, revocación y traslado;
  - dos tenants;
  - respuesta perdida;
  - sincronización concurrente.
- **Riesgo con el modo sin conexión:** hoy `IdentityGate` exige `GET /me/session` antes de mostrar la sesión. 012 y 014 deben diseñar una frontera sin conexión mínima y acreditada (la identidad acreditada antes y su vínculo vigente) que no convierta `IdentityGate` en un atajo ni obligue a tener red en cada captura.

**Límites.**

- El teléfono solo cierra la frontera cuando conoce el cambio: un inicio de sesión, una salida, una expiración o una lectura de `GET /me/session` con otra identidad. Una garantía más fuerte requiere el vínculo de sesión del lado del servidor del comentario `8168195806`, que queda como propuesta de contrato aparte (07, 05 y 08) y no se implementa aquí. En la app corresponde a su contexto de Bearer y dispositivo, no a la cookie y el `X-CSRF` de la web: la identidad y el permiso los decide el servidor, con transición de versiones de autorización, error tipado, rechazo sin efecto y nunca un reenvío bajo otra identidad (comentario `8170225241`).
- Un cambio de alcance que la sesión no muestra lo revalida el servidor en cada petición.
- `canRun` es interno de TanStack Query 5 (declarado en sus tipos) y una prueba lo cubre.

**Pruebas.**

- `__tests__/session.test.ts` (+5): otra persona sin pasar por `signedOut` (época nueva, oyentes avisados, sus tokens); un inicio de sesión cancelado conserva época y sesión; la rotación del token conserva la época; un refresco tardío de la sesión anterior no toca la nueva y se revoca; la expiración y `restart` cambian la época. Una prueba existente ahora registra estado y época.
- `__tests__/app.test.tsx` (+4):
  - otra persona sin `signedOut`: caché nueva y la anterior retirada y vacía;
  - la misma persona en otro tenant dentro de la misma época: la frontera se cierra, la época avanza y se verifica de nuevo;
  - la rotación del token conserva el cliente y no relee;
  - una lectura pendiente al cerrar sesión: su cliente queda retirado y la respuesta tardía no queda en ninguna caché.
- `__tests__/transport.test.ts` (4), con el transporte real de la librería (`sessionTransport`) y una red simulada:
  - una mutación de A con su 401 detenido, B inicia sesión, se suelta el 401: la app ve el 401 y no sale ninguna petición con el token de B;
  - una petición de A cuyo token se leyó antes de que B iniciara sesión no sale;
  - control: el refresco normal de A sigue enviando una vez más con el token nuevo;
  - la salida o la expiración con el 401 detenido no reenvían.

  Sin el cambio de `native.ts`, fallan las dos primeras: la mutación de A se reenviaba con el token de B y respondía 200.
- `packages/api-client/src/mutator/native.test.ts` (+3): con `epoch`, un 401 que llega en otra época no refresca ni reenvía; una época que cambia durante el refresco no reenvía y una que cambia al leer el token no envía; una época que se mantiene refresca y reenvía como antes.
- `__tests__/app.test.tsx`, el verificador después de una relectura (4 casos): un 403 o un 401 que no es del token ocultan la sesión; un 503 o un 429 la conservan. Sin el cambio, fallan los dos rechazos.
- `__tests__/epochs.test.ts` (5):
  - la identidad y su orden;
  - el almacén y `bind`;
  - una mutación retirada no llama su `onSuccess` ni escribe;
  - con el transporte del teléfono y una red simulada, un fallo reintentable detenido, el cambio de época y los temporizadores no sacan otro intento ni de la mutación ni de la lectura.
- Cada parte se quitó a mano y fallaron pruebas: la época en `signIn` (3), el retiro al cerrar sesión (1), el `restart` del verificador (1), el retiro de callbacks (1), `canRun` (1), y la cancelación con la limpieza (3).

**Rollback:** revertir el PR. No toca datos, contrato ni servidor. Al revertirlo vuelve la caché que solo se vacía al pasar a `signedOut`.

## 3. Lo que espera al dueño

- **Cuentas**: Apple Developer, Google Play Console y el proyecto de EAS con su *token* (secreto del repositorio para el build `preview`), y el certificado de firma de OTA (la llave privada queda con el dueño).
- **Dispositivos**: un Android de gama baja y un iPhone de referencia para instalar el *development build* y medir el arranque en frío (meta ≤ 3 s, RNF-016).
- **El spike (BLK-F0-002)**: el módulo `@jornada/device-keys` que esta app integra sin usarlo aún.
- **Los App Links**: el dominio de la app (`JORNADA_APP_LINK_HOST`) con `/.well-known/assetlinks.json` (huella SHA-256 del certificado de firma de Android) y `apple-app-site-association` (Team ID de Apple) para `/auth/callback`, y esa URL en `Identity:Clients:Mobile:RedirectUris` de cada ambiente.
- **El *ruleset* de `main`**: agregar el check `Mobile (typecheck, Jest, permisos TST-077)` a los requeridos tras su primera corrida ([ajustes del repositorio](ajustes-del-repositorio.md)).

## 4. Trazabilidad

| ID | Dónde |
|---|---|
| D6, 05 §15.3, 09 §2.1 (móvil) | `apps/mobile`: Expo SDK 58, *development builds*, Expo Router, Paper con los tokens, i18n, EAS, OTA preparada |
| PRV-014, TST-077 (parte estática), NRM-051, RF-VER-001 CA1 | `scripts/permissions.ts`, `check-permissions.mts`, `ci-mobile.yml`, `__tests__/permissions.test.ts` |
| SEC-041 (base) | `allowBackup: false`, R8 y *shrink*, sin tráfico en claro ni cargas arbitrarias en release, verificado por `check:permissions` |
| SEC-039 (base) | `useSecureScreen` (`FLAG_SECURE`); el *refresh token* en SecureStore con `WHEN_UNLOCKED_THIS_DEVICE_ONLY` (`tokenStore.ts`, `__tests__/tokenStore.test.ts`) |
| 05 §8.2 (móvil: Code + PKCE en el navegador del sistema, rotación), SEC-026 (un uso por *refresh token*) | `src/auth/oidc.ts`, `src/auth/session.ts` (`__tests__/oidc.test.ts`, `__tests__/session.test.ts`) |
| 07 §6 (*mutator* `native`: Bearer, `X-App-Version`), 07 §1.10, RNF-028 (426) | `packages/api-client/src/mutator/native.ts`, `fetch.ts` (`native.test.ts`, `web.test.ts`), `src/queryClient.ts` y `UpdateRequiredScreen` (`__tests__/app.test.tsx`) |
| RNF-016 (arranque) | Mínimos iOS 16.4 y Android API 28; la medición en dispositivo espera la parte con dispositivos |
