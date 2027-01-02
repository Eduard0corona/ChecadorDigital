# BLK-F0-010 — Web base: SPA, sistema de diseño y cliente de API

> **Estado (1-dic-2026):** el bloque se cierra con la parte 10d. Fue en PR por partes:
> 1. **10a** — `packages/tokens` (la fuente única de los tokens de 09 §2.2 y §2.3, con su CSS de Tailwind y su tema de Paper generados) y `packages/i18n` (recursos es-MX y formatos de RNF-015) (§1, §2).
> 2. **10b** — `packages/api-client`: el cliente generado con Orval desde `openapi/v1.json`, el *mutator* web (cookie del BFF y `X-CSRF`), y CI que lo regenera y falla si difiere (§3).
> 3. **10c** — `apps/web` (React 19, Vite, React Router 7, Tailwind con los tokens) servida por `Jornada.Api` con CSP estricta; los primeros compuestos de `packages/ui-web`; inicio y cierre de sesión del BFF; menú por permiso sobre otros; regla de lint contra cadenas fijas (§4).
> 4. **10d** — Los compuestos restantes de 09 §2.4 que el núcleo necesita, la página de referencia con `apps/web/REFERENCE.md`, el E2E con axe y las capturas en claro y oscuro a 360 px y 1280 px (§5).

## 1. Tokens de diseño (parte 10a)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `tokens.json` | `packages/tokens` | La fuente única (09 §2.1: "`tokens.json` → genera `tailwind.css` y `paperTheme.ts`"). Contiene los colores base y los ocho estados de 09 §2.2, con sus íconos de lucide y de MaterialCommunityIcons, la tipografía por plataforma, el espaciado, los radios, los tamaños de botón y el movimiento de 09 §2.3. |
| `generated/tailwind.css` | ídem | Para la web (Tailwind v4): define las variables de cada tema (`:root` y `.dark`) con los nombres de shadcn/ui más `--status-*`, y el `@theme inline` que las vuelve utilidades (`bg-primary`, `text-status-review`, `bg-status-review-background`, `rounded-card`, `text-clock`…). |
| `generated/paperTheme.ts` | ídem | Para el móvil y el kiosco: los colores de Material Design 3 por tema, los estados, los íconos MCI, `roundness` y los radios explícitos (`radii`), el interlineado y los tamaños por plataforma. No importa React Native Paper: la app los mezcla con `MD3LightTheme` y `MD3DarkTheme`. |
| `pnpm --filter @jornada/tokens generate` | `scripts/generate.ts` | Regenera `generated/` (Node 24 con *type stripping*). Una prueba falla si alguien edita `tokens.json` y no regenera. |

### Decisiones

- **Los nombres de la web son los de shadcn/ui** (`background`, `foreground`, `primary`, `muted-foreground`, `border`, `input`, `ring`…), así los componentes copiados funcionan sin cambios. 09 §2.2 dice qué es cada uno: los campos llevan `border` (contraste no textual ≥ 3:1), que en shadcn es `--input`, y los separadores llevan `divider`, que en shadcn es `--border`.
- **SUPUESTO: `onSecondary`** (blanco en claro, `#111827` en oscuro). 09 §2.2 da el contraste del botón de salida (10.3:1, blanco sobre `secondary`), pero no nombra el color del texto. La prueba exige ≥ 4.5 en los dos temas.
- **SUPUESTO: `bodyDense` de 14 px en la web.** 09 §2.3 da "cuerpo 14–16" en la web: el cuerpo es de 16 px y las tablas densas usan 14 px. Nada baja de 12 px en la web ni de 13 dp en el móvil.
- **El contraste se prueba, no se copia.** La prueba calcula WCAG 2.x para cada par: texto ≥ 4.5 y bordes y foco ≥ 3, en los dos temas. En los estados, el contraste más bajo de los tres pares (texto sobre fondo claro, blanco sobre sólido, texto sobre fondo oscuro), redondeado a un decimal, debe ser exactamente el de la columna "Contraste mín." de 09. Si alguien transcribe mal un color, la prueba falla.
- **El radio de una tarjeta es el mismo en la web y en el móvil.** React Native Paper (MD3) no usa `roundness` tal cual: una `Card` toma 3 veces su valor y un `Button` 5 veces. Por eso `roundness` es el radio de tarjeta de 09 §2.3 dividido entre 3 (4, el valor por defecto de MD3), y los demás radios van explícitos en `radii` para que `ui-native` los aplique con `style`. Una prueba lo fija (MINOR de Eduard0corona/ChecadorDigital#77).
- **Los colores del CSS van en minúsculas y la fuente con comillas simples**, como los escribe Prettier, así el archivo generado pasa `format:check` sin excepciones.

## 2. Recursos es-MX y formatos (parte 10a)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `esMX` | `packages/i18n/src/es-MX.ts` | Las cadenas visibles (RNF-015): las etiquetas de estado de 09 §2.5 con sus claves y los textos de los estados estándar (`E-std`: error con código de soporte, sin conexión, sin permiso, fuera del plan, sesión vencida). |
| `createI18n()` | `src/i18n.ts` | Una instancia de i18next lista de inmediato (los recursos van en el *bundle*), sin escapar la interpolación (React ya escapa). Las claves están tipadas: una clave mal escrita no compila. |
| `formatDate`, `formatTime`, `formatDuration` | `src/format.ts` | Fechas dd/mm/aaaa, horas de 24 h (o de 12 h con "a. m." y "p. m."), duraciones como "2 h 05 min" (09 §2.5). Siempre en una zona IANA explícita, nunca la del dispositivo. |

### Decisiones

- **Los formatos viven en `@jornada/i18n`**, como dice 05 §15.1 ("recursos es-MX (i18next), formateadores de fecha/hora/número"), y no en `@jornada/shared`.
- **El contexto de i18next da los dos textos de `correction.status.pendingEmployee`** de 09 §2.5: "Esperando al trabajador" para RH y "Esperando tu respuesta" con `context: 'self'`.
- **La hora de 12 h se arma desde la hora, no desde el periodo del día de ICU.** Según su versión, ICU escribe "a.m." (sin espacio) o "a. m." (con un espacio normal o uno de no separación). RNF-015 pide "a. m./p. m.".
- **La zona es obligatoria, y el texto solo se acepta como instante RFC 3339 con `Z` o con desfase.** Una fecha sola (`2026-11-12`, un `LocalDate`) se leería como medianoche UTC, un día antes en México, y una hora sin zona se leería en la zona del dispositivo. Por eso las dos lanzan `RangeError`, igual que una zona desconocida (MINOR de Eduard0corona/ChecadorDigital#77). Una fecha sin hora tendrá su propio formateador cuando la API la use. El horario de verano lo resuelve `Intl`: Tijuana lo conserva y la Ciudad de México no desde 2022.
- **La regla de lint contra cadenas fijas llega con `apps/web` (10c)**, porque necesita JSX para tener qué revisar.

## 3. Cliente de la API (parte 10b)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `orval.config.ts` | `packages/api-client` | Genera desde `openapi/v1.json` (D7, ADR-017) los *hooks* de TanStack Query (05 §15.2), los tipos y los esquemas Zod, un archivo por *tag* del contrato. `pnpm --filter @jornada/api-client generate`. |
| `src/generated/**` | ídem | La salida de Orval, versionada. No se edita a mano: ESLint y Prettier la ignoran, `tsc` sí la revisa en modo estricto. |
| `webFetch`, `ApiProblem` (desde BLK-F0-011 parte 11b: `apiFetch` en `src/mutator/fetch.ts` con el transporte `webTransport` de `src/mutator/web.ts`, y `ApiProblem` en `src/mutator/problem.ts`; ver [la nota de BLK-F0-011](blk-f0-011-app-movil.md) §2) | `src/mutator/web.ts` | El `fetch` de la web: mismo origen con la cookie del BFF, `X-CSRF: 1` en los métodos que cambian algo (SEC-044), y un error `ApiProblem` con el Problem Details de 07 §1.3 cuando la respuesta no es 2xx. Da el código (`code`), si falta la sesión (`isUnauthenticated`, 401) y el código de soporte de 09 §2.5 (`supportCode`: los 8 primeros caracteres del *trace id*, en dos grupos). |
| Paso "Cliente de API al día (Orval)" | `.github/workflows/ci-frontend.yml` | Regenera el cliente y falla si difiere de lo versionado, también por archivos nuevos o borrados. |

### Decisiones

- **Las funciones devuelven el cuerpo y lanzan `ApiProblem`** (`includeHttpResponseReturnType: false`). Así React Query ve un estado de error con su código, en lugar de una unión de respuestas por estado que cada pantalla tendría que revisar.
- **El tipo del error de los *hooks* es `ApiProblem`, lo que de verdad se lanza.** El *mutator* exporta `ErrorType` y `BodyType`, que Orval lee. Así `error.problem.errors` y `error.supportCode` compilan, y `error.errors` no. Una prueba de tipos (`expectTypeOf`, que revisa `tsc`) lo fija (MAJOR de la revisión de Eduard0corona/ChecadorDigital#78).
- **Sin respuesta utilizable también es un `ApiProblem`**, con estado 0 y código `NetworkError` (`isNetworkError`). Pasa cuando no hay conexión o un proxy la corta, y cuando llega un 2xx con el JSON roto. El error original queda como `cause`. Solo la cancelación (`AbortError`) pasa tal cual, porque React Query cancela con la señal (MAJOR de la revisión de Eduard0corona/ChecadorDigital#78).
- **`react` y `@tanstack/react-query` son *peers***: los da la app. En el paquete son dependencias de desarrollo, para revisar los tipos de los *hooks* generados.
- **Orval no formatea su salida** (sin `prettier: true`): la salida queda igual en cualquier máquina, y por eso se excluye de Prettier.
- **El *mutator* del móvil (Bearer, `X-App-Version`, manejo de 426) llega con BLK-F0-011.** Los *hooks* y los esquemas son TypeScript neutro y los comparten.

## 4. La web y su host (parte 10c)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `UseJornadaSecurityHeaders` | `src/Hosts/Jornada.Api/Web/WebAppHosting.cs` | SEC-044 (05 §15.2) en **toda** respuesta del *host*, errores incluidos (se escriben al empezar la respuesta, porque el manejador de excepciones la limpia): CSP estricta sin `unsafe-inline` ni `unsafe-eval` (`default-src 'self'`, `frame-ancestors 'none'`, `base-uri 'none'`, `object-src 'none'`, `form-action 'self'`), `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY` y `Referrer-Policy: no-referrer`. |
| `UseJornadaWebApp`, `MapJornadaWebApp` | ídem | Sirven el *build* de `apps/web` desde `wwwroot`, en el mismo origen que la API y el BFF (05 §15.1). `/assets/*` lleva caché `immutable` (sus nombres traen el *hash*); `index.html` lleva `no-cache`. Cualquier ruta sin extensión que no sea de la API (`api/`, `openapi/`, sondas) responde `index.html`, de forma anónima y fuera del contrato. Una ruta de la API que no existe sigue siendo un 404 en Problem Details. |
| `apps/web` | `apps/web` | React 19, Vite 7, React Router 7, Tailwind 4 con los tokens y TanStack Query. El *build* (`pnpm --filter @jornada/web build`) escribe `src/Hosts/Jornada.Api/wwwroot`, que no se versiona; en desarrollo, Vite pasa `/api` al *host*. |
| `Shell` | `apps/web/src/app/Shell.tsx` | El marco de toda página. Si no hay sesión del BFF (401), inicia el inicio de sesión y regresa a la misma ruta. Si la sesión no se puede leer, muestra `ErrorState` con el código de soporte. Arma el menú por permiso (09 §3.5), cambia el tema (sigue al sistema hasta que la persona elige) y cierra la sesión (POST con `X-CSRF`, luego al fin de sesión del proveedor). Tiene enlace para saltar al contenido. |
| `menu`, `RequirePermission` | `apps/web/src/app/menu.ts`, `src/pages/pages.tsx` | Las secciones de 09 §3.5 con su permiso de la matriz, que debe tenerse **sobre otros** (`permissionsOverOthers` de la sesión): Asistencia (`PunchReview.View`), Personas (`Organization.View`), Periodos y nómina (`PayPeriod.View`), Reportes (`Report.View`), Autoridad (`Export.Authority`) y Configuración (`Organization.Manage`). Una sección abierta por enlace sin su permiso muestra la página informativa de 09 §2.5. |
| `packages/ui-web` | `packages/ui-web` | `Button` (de shadcn/ui, con el anillo de foco y el objetivo táctil de 48 px de los tokens), `StatusBadge` (ícono + texto con el contraste de 09 §2.2; el ícono es el que nombra `tokens.json`), `TimeWithZone` (la hora en la zona donde ocurrió, "· 09:58 hora base" si difiere), `EmptyState` y `ErrorState` (texto estándar de 09 §2.5 con código de soporte y reintento). |
| `jornada/no-literal-ui-text` | `packages/eslint-plugin` | RNF-015: reporta el texto JSX con letras y los atributos que una persona lee o escucha (`aria-label`, `title`, `placeholder`, `alt`…) escritos a mano. Aplica en `apps/web/src` y `packages/ui-web/src`, nunca en las pruebas. Junto a ella corren `react-hooks` y `jsx-a11y` (09 §8, RNF-013). |
| Paso "Build web (Vite)" | `.github/workflows/ci-frontend.yml` | Compila la web en cada PR. |

### Decisiones

- **La CSP no lleva `unsafe-inline` y la web funciona así.** React pone los estilos por el DOM (`element.style`), que CSP no controla. El *build* de Vite no deja scripts ni estilos en línea (`assetsInlineLimit: 0`). El tema se aplica en `main.tsx`, no en un script dentro de `index.html`.
- **El *fallback* solo toma rutas sin extensión** (`nonfile`) **y fuera de la API.** El enrutamiento elige el endpoint antes que los archivos estáticos, y estos no sirven nada si ya hay endpoint. Así un archivo que falta es un 404 y no la página de la app. La raíz (`/`) la sirve `UseDefaultFiles`.
- **Las fábricas de prueba tienen su propio `wwwroot` vacío.** Así, haber compilado la web en la máquina no cambia lo que responde la API en las pruebas. La sonda `/test/tenant-scope` de las pruebas de integración ahora es un endpoint: antes era un middleware al final del pipeline, y el *fallback* la habría tomado.
- **React Router 7** (05 §15.1), no la línea 8. **`@vitejs/plugin-react` 5**, porque la línea 6 exige Vite 8.
- **Tailwind 4 trae `lightningcss` (MPL-2.0).** Es transitiva, solo de compilación, y se usa sin modificar, que es la condición de 05 §3.4.1. Quedó planteada al dueño en Eduard0corona/ChecadorDigital#77.
- **Inter autoalojada** (`@fontsource-variable/inter`, OFL-1.1: 05 §3.4.1 la permite para fuentes).
- **Las secciones del menú muestran "Esta sección todavía no está lista"** hasta que llegue su bloque. El menú nunca es la barrera: la API niega los datos igual (05 §8.5).
- **Los permisos del menú se prueban contra la matriz**: una prueba lee `Permissions.cs` y exige que cada permiso del menú exista.
- **Una sección de la web de RH pide su permiso sobre otros, no solo el código.** La sesión (`/me/session`, `/bff/session`) agrega `permissionsOverOthers`: los permisos que un rol de la sesión tiene con alcance más allá de la persona (equipo, organización, tenant, centro, agregados). Un trabajador tiene `Report.View` y `Export.Authority` solo para sí mismo (`S`), así que no ve Reportes ni Autoridad de la web de RH. El jefe, con `T`, sí ve lo de su equipo, como pide 09 §3.4 (MAJOR de la revisión de Eduard0corona/ChecadorDigital#80).
- **La regla de lint revisa todo lo que se renderiza**: el texto JSX, los literales y las plantillas sin expresiones, y las dos ramas de un ternario o de `&&`, `||` y `??`, tanto en los hijos como en los atributos hablados (MINOR de la revisión de Eduard0corona/ChecadorDigital#80).

## 5. Compuestos, página de referencia y E2E (parte 10d)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `ConfirmWithReasonDialog` | `packages/ui-web/src/compounds` | Rechazos, resoluciones sin acuerdo e invalidaciones (09 §2.4): un `<dialog>` nativo modal (`showModal`), con la advertencia como descripción, motivo obligatorio con contador y botón deshabilitado hasta `minChars`. El navegador deja inerte el resto de la página, lleva el foco adentro, cierra con Escape y devuelve el foco. `onConfirm` puede ser asíncrono: el diálogo espera con el botón ocupado, no se puede cerrar mientras tanto y, si la acción falla, conserva el motivo. Un cierre del navegador sin `cancel` (en Chromium, un segundo Escape seguido) se escucha en `close`: avisa al padre, o reabre el diálogo con el motivo si la acción sigue en curso, para que el estado del padre y el del diálogo nunca se separen (MINOR de la revisión de Eduard0corona/ChecadorDigital#81). |
| `DataTable` | ídem | Tabla virtualizada (TanStack Table + `@tanstack/react-virtual`; 05 §15.2): encabezado fijo, solo las filas visibles en el DOM, `caption`, `aria-rowcount` y `aria-rowindex`, selección con el puntero, Enter o Espacio, y la fila elegida con `aria-current`. |
| `FormField`, `FormErrorSummary`, `zodResolver` | ídem | El patrón de formulario de 09 §2.5 con React Hook Form + Zod. El *resolver* de Zod es propio (unas líneas, con valores de entrada y de salida), en lugar de `@hookform/resolvers` y sus *peers*. Anida los errores como los lee React Hook Form (`errors.workday.start`, `errors.breaks[1].start`) y pone el error de todo el formulario en `errors.root`. |
| `PeriodPicker` | ídem | Día, semana o mes con ‹ ›. La semana empieza en `weekStartDay`, que viene del tenant (`week_start_day` del catálogo normativo) y nunca es una constante. Las fechas sin hora se calculan en UTC (`localDate.ts`). |
| `ScopeFilterBar` | ídem | Un `select` por dimensión, solo con las opciones del alcance que da la API (RF-REP-011). |
| Página de referencia | `apps/web/src/pages/reference`, `apps/web/REFERENCE.md` | Lista virtualizada con periodo y filtros (solo los registros de la semana del periodo, por el día de trabajo en su zona), los estados `E-std` a demanda, el detalle con rechazo y motivo (el resultado se muestra solo con su registro) y el formulario. Solo en desarrollo y en los *builds* de CI (`VITE_REFERENCE_PAGE`). |
| Paso 6 del E2E | `tests/e2e/specs/web-sign-in.spec.ts`, `.github/workflows/ci-frontend.yml` | Con la sesión real del BFF, la página de referencia en claro y oscuro, a 360 px y 1280 px: axe sin violaciones graves ni críticas y una captura de cada caso. Después abre el diálogo con motivo (foco adentro, axe, Escape) y falla si la CSP rechazó algo en línea. CI compila la web con la página y sube las capturas (artefacto `capturas-web`). |

### Decisiones

- **La página de referencia no llega a producción.** La ruta existe con `import.meta.env.DEV` o con `VITE_REFERENCE_PAGE=true`; en otro caso, `/referencia` es el 404 de la app.
- **El diálogo es un `<dialog>` nativo y no el de Radix.** El modal de Radix (`react-remove-scroll`) inyecta un `<style>` para bloquear el desplazamiento, y la CSP del *host* (sin `unsafe-inline`, SEC-044) lo rechaza. El `<dialog>` nativo da la modalidad, el foco y Escape sin estilos en línea. El fondo deja de desplazarse con una regla de la hoja de estilos de la app (`html:has(dialog[open])`). El E2E abre el diálogo y falla si la CSP rechaza algo (MAJOR de la revisión de Eduard0corona/ChecadorDigital#81).
- **La fila elegida se marca con `aria-current`, no con `aria-selected`.** Una tabla no es un *grid*, y `aria-selected` es del *grid*.
- **La regla de lint revisa también las *props* de texto de los compuestos**: `body`, `title`, `label`… y toda *prop* `…Text`, `…Label`, `…Title`, `…Message`, `…Description`. Deja pasar los valores técnicos (`variant="outline"`, una zona IANA), que no están en esa lista. Una clave de i18n (`punch.status.valid`) pasa solo como *prop* de un componente, que la traduce, y nunca en `aria-*`, `alt`, `placeholder` ni `title`, que siempre llegan al DOM; en un elemento del DOM o como hijo llegaría sin traducir y se reporta (MINOR de Eduard0corona/ChecadorDigital#80 y de Eduard0corona/ChecadorDigital#81).
- **Las exclusiones del *fallback* tienen prueba**: `POST /alive` y `POST /health` responden 405 y `GET /openapi/nothing` responde 404, nunca la página de la app (MINOR de Eduard0corona/ChecadorDigital#80).
- **Antes de subir, la página se revisó en local** con `vite preview`, la sesión simulada, Playwright y axe: cero violaciones y sin desplazamiento horizontal a 360 px.

## 5b. La caché de las páginas es de una sola época de la sesión (corrección posterior, #582)

**Qué cambia.** La web guarda en la caché de React Query lo que lee de la API, y esa caché sobrevivía a un cambio de sesión en la misma pestaña: con otra persona, otro tenant u otros permisos, las páginas seguían mostrando lo leído antes, porque las llaves de las consultas no llevan la identidad. Ahora cada **época** de la sesión tiene su propio cliente de consultas (`apps/web/src/app/protectedCache.ts`):

- **La llave de la época** (`epochKeyOf`) es el tenant, la persona y el contexto de autorización que trae `GET /bff/session`: los roles, los permisos sobre sí y los permisos sobre otros, ordenados. No cuentan la hora de inicio de sesión, los métodos ni la vigencia de la reautenticación. La sesión no trae hoy acceso asistido, suplantación, ámbitos, asignaciones ni una versión de ellos; si los trae, se agregan a la llave.
- **El almacén de la caché protegida** (`protectedCacheOf`) es uno por cliente raíz y dura lo mismo que él. Se crea junto a él en el primer uso, así que la pertenencia de la caché sobrevive a que `Shell` se desmonte (por ejemplo, en la página pública UX-132). Da el cliente de la época vigente (`clientFor`): el mismo mientras la llave es la misma y uno nuevo para otra. La primera época también empieza con un cliente nuevo, nunca el raíz: una caché sin dueño establecido no se reutiliza para datos protegidos.
- **`Shell`** sigue leyendo la sesión con el cliente raíz, que no se limpia y no se relee en ciclo, y la vuelve a leer cada vez que se monta (`refetchOnMount: 'always'`). Mientras esa lectura no llega, no dibuja las páginas, así que nunca se usa una sesión guardada de antes que para entonces puede ser de otra persona. Dibuja todo lo protegido (menú, campana y páginas) dentro de un `QueryClientProvider` con el cliente de la época, con la llave de la época como `key`: otra época es otro árbol, porque los hooks toman su cliente al montarse. Las páginas públicas siguen con el cliente raíz.
- **Al cambiar de época** (`release`, en un efecto de diseño, cuando ya se desmontó el árbol de la anterior y antes de pintar), el cliente anterior se retira:
  - Sus mutaciones pendientes pierden sus `onSuccess`, `onError` y `onSettled` de las opciones del hook. TanStack Query los llama aunque el componente ya no exista (MAJOR `5079702940`).
  - Ninguna mutación pendiente se vuelve a intentar ni empieza. `canRun` del `MutationCache` de la época, que el reintento consulta antes de cada intento, responde que no, y la regla `retry` por omisión de la época también.
  - Sus consultas se cancelan, lo que aborta la petición en vuelo con su `signal` y detiene sus reintentos, y todo lo que guardaba se olvida.
  - Una respuesta tardía solo puede escribir en ese cliente muerto, que nadie dibuja.
  - El código que sigue después de `await mutateAsync(…)` pregunta `isRetired(queryClient)` antes de un efecto global. Hoy el único que navega es `NotificationsPage`; los demás solo descartan el error.
  - Las llaves de idempotencia viven en los componentes de la época, así que nunca se reusan ni se reenvía un cuerpo bajo la sesión nueva.
  - Lo que el servidor ya aceptó pertenece a la época anterior: no se revierte ni se repite.

**Por qué.** Privacidad y seguridad: ningún dato personal de una identidad o un tenant se muestra a otro (AI-01 §4 inv. 9, SEC-003), y ninguna operación de una sesión sale con la cookie de otra. Lo pidieron la recomendación técnica del asistente autorizado por Eduardo en #581 (comentario `8166089565`), sus recomendaciones técnicas en #582 (comentarios `8166798332` y `8167508930`) y el MAJOR `5079702940` de la revisión de #582.

**Límites.**

- El cliente solo cierra la frontera cuando conoce el cambio, es decir, cuando vuelve a leer `GET /bff/session`. Una cookie sustituida sin que la web lo note (otra pestaña que inició sesión como otra persona) envía con la cookie nueva lo que la web pida antes de su siguiente lectura de la sesión. Una garantía más fuerte necesita un vínculo o una verificación de sesión del lado del servidor (por ejemplo, que cada petición lleve la época que el cliente cree y el servidor la rechace si no coincide), que es otro cambio de contrato y queda como propuesta (07 §2.1, «Vínculo del contexto de sesión», `PREGUNTA ABIERTA Q-05`).
- Un cambio de alcance que la sesión no muestra (un equipo más chico con los mismos permisos) no cambia la época. El servidor revalida cada petición y sigue siendo la autoridad de identidad y permiso.
- `canRun` es un método interno de TanStack Query 5, declarado en sus tipos. Una prueba lo cubre, así que una actualización que lo cambie se nota.
- La app móvil queda para otro PR (`apps/mobile/src/AppProviders.tsx` vacía la caché solo al pasar a `signedOut`; comentario `8166798332`).

**Pruebas.**

- `apps/web/src/app/SessionIdentity.test.tsx` (6), con UNA app y UN cliente raíz, sobre «Correcciones y disputas» (UX-072), con una persona distinta en cada _fixture_:
  - Ana lee y va a la página pública; la sesión pasa a ser Carla, de otro tenant; al volver, con la lectura de Carla detenida, ningún cambio del DOM muestra a Ana y la página vuelve a leer como Carla.
  - Ana releída igual conserva el mismo cliente, sin otra petición.
  - Beto, del mismo tenant, no ve a Ana mientras su lectura espera.
  - Ana con menos permisos sobre otros, aunque sigue en la sección: nada de lo leído antes se muestra mientras se vuelve a leer.
  - La misma persona en otro tenant.
  - Una lectura de Ana que llega tarde, después de cambiar a Beto, no deja nada en la caché de Beto ni en pantalla.
- `apps/web/src/app/protectedCache.test.ts` (6):
  - La llave: contexto ordenado, sin la hora, cada cambio de persona, tenant, roles o permisos.
  - El primer cliente nunca es el raíz.
  - El `onSuccess` tardío de una mutación retirada no escribe, no invalida y no se llama.
  - Con un transporte simulado (`fetch` bajo `apiFetch`) y un `503` reintentable detenido: el cambio de época, la respuesta y el avance de los temporizadores no sacan un segundo intento de la mutación ni de una lectura que nadie observa.
  - La respuesta tardía de una lectura no queda en ningún cliente.

Sin el cambio, las pruebas de la app fallan con el `Shell` de `main` (5 de 6) y con el de `42f7f587` (3 de 6: la página pública, el permiso reducido y la lectura tardía). Cada parte del retiro se quitó a mano y la prueba de unidad correspondiente falló: el retiro de los callbacks, `canRun`, la cancelación con la limpieza, el primer cliente igual al raíz y la llave sin el contexto.

**Pruebas ajustadas.** Las que leían o invalidaban las consultas de las páginas en el cliente raíz ahora usan `pagesClientOf(queryClient)`. La de la bandeja de RH (UX-051) espera la nueva lectura cuando cambian los permisos, porque ahora es otra época.

**Rollback:** revertir el PR. No hay datos, contrato ni servidor tocados. Al revertirlo vuelve la caché compartida entre sesiones de la misma pestaña.

## 6. Trazabilidad

| ID | Prueba(s) |
|---|---|
| 09 §2.2 (colores y estados), RNF-013 (WCAG 2.2 AA) | `packages/tokens/src/tokens.test.ts`: los colores, los contrastes declarados y el de cada estado (17 en total) |
| 09 §2.1 (`tokens.json` genera el CSS de la web y el tema del móvil) | `the generated files › are up to date with tokens.json` |
| 09 §2.3 (escalas, objetivos táctiles, movimiento) | `the scales of 09 §2.3 › …` |
| RNF-015 (es-MX, dd/mm/aaaa, 24 h y 12 h con a. m./p. m.), 09 §2.5 (etiquetas, duraciones), 05 §2.4 (instantes con zona) | `packages/i18n/src/i18n.test.ts` (11) |
| 09 §2.3 (radios iguales en web y móvil) | `the radii of 09 §2.3 › …` |
| D7, ADR-017 (cliente generado del contrato), SEC-044 (`X-CSRF`), 07 §1.3 (Problem Details), 09 §2.5 (código de soporte) | `packages/api-client/src/mutator/web.test.ts` (17, con la prueba de tipos del error y los fallos de red) y el paso de CI "Cliente de API al día (Orval)" |
| SEC-044 (CSP estricta, sin marcos, cabeceras en toda respuesta), 05 §15.1 (mismo origen), 05 §15.2 | `WebAppTests` (6 casos, incluido `SEC_044_every_answer_carries_a_strict_content_security_policy_and_is_never_framed`), `SEC_044_an_answer_of_500_carries_the_content_security_policy_too` |
| 09 §3.5 (menú por permiso sobre otros), 09 §2.5 (sin permiso, error, 404), 05 §8.2 (inicio y cierre de sesión del BFF) | `apps/web/src/app/App.test.tsx` (12), `theme.test.ts` (2), `The_permissions_over_others_are_those_a_role_of_the_session_holds_beyond_the_person_themselves`, `SEC_024_a_role_that_needs_a_second_factor_counts_only_after_it_and_the_session_says_which_count` |
| 09 §2.2, §2.4, §2.5 (compuestos) | `packages/ui-web/src/compounds/compounds.test.tsx` (17) |
| RNF-015 (ninguna cadena fija: lint) | `packages/eslint-plugin/src/no-literal-ui-text.test.js` (26) |
| 09 §2.4, §2.5 (compuestos restantes), 05 §15.2 (tabla virtualizada, RHF + Zod) | `packages/ui-web/src/compounds/more-compounds.test.tsx` (16) |
| 10 BLK-F0-010 ("página de referencia"; E2E de inicio de sesión; axe sin violaciones graves ni críticas; capturas en claro y oscuro a 360 px y 1280 px), RNF-013, TST-111 | `apps/web/src/pages/reference/ReferencePage.test.tsx` (6), paso 6 de `web-sign-in.spec.ts` y el artefacto `capturas-web` |
| 05 §16 (sondas y documento nunca son la página de la app) | `The_probes_and_the_document_are_never_the_page_of_the_app` (3 casos) |
