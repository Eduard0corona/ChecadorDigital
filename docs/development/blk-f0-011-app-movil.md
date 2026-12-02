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
| `createNativeTransport` | `packages/api-client/src/mutator/native.ts` | El transporte del teléfono (*mutator* `native` de 07 §6): `Authorization: Bearer` y `X-App-Version` (`0.1.0+mobile`, 07 §1.10) al origen HTTPS de la API, sin cookies. Ante un 401 a un token pide un *refresh* y repite la misma solicitud una vez (la API la rechazó antes de hacer nada). Un token nunca sale hacia otro origen: una URL que resuelve fuera de la API se rechaza antes de enviarse. |
| `Session` | `apps/mobile/src/auth/session.ts` | La sesión (05 §8.2): el *refresh token* en el almacén seguro y el *access token* (15 min) en memoria. Un solo *refresh* a la vez para todas las solicitudes, y un 401 a un token ya reemplazado toma el nuevo sin otro *refresh*. El *refresh token* rotado se guarda antes de usar su *access token*. `invalid_grant` termina la sesión; un fallo de red no. Un cierre de sesión durante un *refresh* gana: el resultado tardío se descarta y su *refresh token* se revoca. |
| `secureTokenStore` | `apps/mobile/src/auth/tokenStore.ts` | `expo-secure-store` (Keychain / Keystore) con `WHEN_UNLOCKED_THIS_DEVICE_ONLY`: solo con el teléfono desbloqueado y nunca en un respaldo ni en otro dispositivo (SEC-039). |
| `createOidcClient` | `apps/mobile/src/auth/oidc.ts` | `jornada-mobile` contra Jornada.Identity: Authorization Code + PKCE (S256) en el navegador del sistema, con el `state` que genera y comprueba `expo-auth-session`. Pide los alcances `openid offline_access api`. En iOS la sesión del navegador es efímera. El documento de descubrimiento se lee una vez por arranque. |
| `parseAppConfig` | `apps/mobile/src/config.ts`, `app.config.ts` | `JORNADA_API_URL` y `JORNADA_ISSUER` (HTTPS) del perfil de EAS, y la redirección `https://<JORNADA_APP_LINK_HOST>/auth/callback`. Con ese *host* se generan el `intent-filter` con `autoVerify` de Android y el `associated-domains` de iOS. Sin configuración válida, la app lo dice en vez de iniciar sesión en cualquier parte. |
| Pantallas | `apps/mobile/app/index.tsx`, `src/screens/` | Inicio de sesión (un botón; contraseña, segundo factor y tenant ocurren en Jornada.Identity), sesión (`GET /me/session` con el Bearer del teléfono, que prueba todo el camino, y cerrar sesión) y actualización obligatoria (cualquier 426, RNF-028). La caché de TanStack Query se vacía cada vez que termina la sesión. |
| `singletons.js`, `check:bundle` | `apps/mobile` | Una sola copia de React y de TanStack Query, la de la app, en Metro y en Jest. pnpm le da a `@jornada/api-client` su propio `node_modules` con el React de la web, y sus *hooks* correrían contra un segundo React. `ci-mobile.yml` empaqueta Android con Metro (`expo export`, unos 25 s) y falla si el *source map* tiene más de una copia. Comprobado en local: sin la resolución, TanStack Query entra dos veces. |

### Decisiones

- **Un *mutator*, dos transportes.** Orval admite un solo *mutator* por configuración. Por eso `apiFetch` es común y el transporte se elige al arrancar. La web no cambia de comportamiento (mismas pruebas, más la de 426 y la de una cancelación sin `DOMException`, que React Native no tiene).
- **Solo se guarda el *refresh token*.** El *access token* dura 15 min y se pide de nuevo al arrancar; así el almacén guarda un solo secreto, y uno que el servidor puede revocar.
- **Los *refresh* van en serie.** Jornada.Identity no tiene tolerancia a la reutilización (`SetRefreshTokenReuseLeeway(TimeSpan.Zero)`, SEC-026): dos *refresh* concurrentes con el mismo token revocarían toda la autorización. El `SUPUESTO` de BLK-F0-006 ("los clientes serializan sus *refresh*") se cumple en `Session.refresh`.
- **Cerrar sesión revoca el *refresh token*** (`/connect/revoke`) además de borrarlo. Sin red, la sesión local termina igual.
- **Sesión efímera del navegador en iOS** (`preferEphemeralSession`): no deja la cookie de Jornada.Identity, así que el siguiente inicio de sesión pide credenciales y segundo factor. En Android, Custom Tabs comparte las cookies de Chrome; si eso importa, el cierre de sesión agregará el *end session* del servidor.
- **SUPUESTO: la redirección `jornada://auth/callback` solo en *development builds***, cuando no hay *host* de App Links (PKCE protege el código aunque otra app reclame el esquema). La variante de release solo acepta HTTPS. Para desarrollo local, el *migrator* necesita `Identity__Clients__Mobile__RedirectUris__0=jornada://auth/callback`; en los ambientes desplegados, solo la URL HTTPS del App Link.
- **SUPUESTO: `WHEN_UNLOCKED_THIS_DEVICE_ONLY`.** La sincronización en segundo plano de la cola offline (BLK-F1-014) puede necesitar `AFTER_FIRST_UNLOCK_THIS_DEVICE_ONLY`; lo decide ese bloque.
- **Llegan después:** el *refresh* con `device_assertion` y `X-Device-Id` con la vinculación del dispositivo (BLK-F1-011), la `Idempotency-Key` automática con el marcaje móvil (BLK-F1-012), y la URL de la tienda en la pantalla de actualización cuando existan las fichas.
- **Riesgo a verificar en dispositivo:** la redirección HTTPS dentro de `ASWebAuthenticationSession` depende de la versión de iOS (los *callbacks* HTTPS llegaron en iOS 17.4). En iOS 16.4–17.3 hay que comprobar en el iPhone de referencia que el App Link regresa a la app; si no, el plan B es el esquema propio con PKCE solo para esas versiones, con su `PREGUNTA ABIERTA` al dueño.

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
