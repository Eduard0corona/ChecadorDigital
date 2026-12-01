# BLK-F0-010 — Web base: SPA, sistema de diseño y cliente de API

> **Estado (1-dic-2026):** el bloque va en PR por partes:
> 1. **10a** — `packages/tokens` (la fuente única de los tokens de 09 §2.2 y §2.3, con su CSS de Tailwind y su tema de Paper generados) y `packages/i18n` (recursos es-MX y formatos de RNF-015) (§1, §2).
> 2. **10b** — `packages/api-client`: el cliente generado con Orval desde `openapi/v1.json`, el *mutator* web (cookie del BFF y `X-CSRF`), y CI que lo regenera y falla si difiere.
> 3. **10c** — `apps/web` (React 19, Vite, React Router 7, Tailwind con los tokens, shadcn/ui) servida por `Jornada.Api` con CSP estricta; `packages/ui-web` con los compuestos de 09 §2.4 que el núcleo necesita; inicio y cierre de sesión del BFF; menú por permiso; regla de lint contra cadenas fijas.
> 4. **10d** — La página de referencia (lista, detalle, formulario y estados `E-std`) con `apps/web/REFERENCE.md`, E2E con Playwright y axe, y las capturas en claro y oscuro a 360 px y 1280 px.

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
| `webFetch`, `ApiProblem` | `src/mutator/web.ts` | El `fetch` de la web: mismo origen con la cookie del BFF, `X-CSRF: 1` en los métodos que cambian algo (SEC-044), y un error `ApiProblem` con el Problem Details de 07 §1.3 cuando la respuesta no es 2xx. Da el código (`code`), si falta la sesión (`isUnauthenticated`, 401) y el código de soporte de 09 §2.5 (`supportCode`: los 8 primeros caracteres del *trace id*, en dos grupos). |
| Paso "Cliente de API al día (Orval)" | `.github/workflows/ci-frontend.yml` | Regenera el cliente y falla si difiere de lo versionado, también por archivos nuevos o borrados. |

### Decisiones

- **Las funciones devuelven el cuerpo y lanzan `ApiProblem`** (`includeHttpResponseReturnType: false`). Así React Query ve un estado de error con su código, en lugar de una unión de respuestas por estado que cada pantalla tendría que revisar.
- **El tipo del error de los *hooks* es `ApiProblem`, lo que de verdad se lanza.** El *mutator* exporta `ErrorType` y `BodyType`, que Orval lee. Así `error.problem.errors` y `error.supportCode` compilan, y `error.errors` no. Una prueba de tipos (`expectTypeOf`, que revisa `tsc`) lo fija (MAJOR de la revisión de Eduard0corona/ChecadorDigital#78).
- **Sin respuesta utilizable también es un `ApiProblem`**, con estado 0 y código `NetworkError` (`isNetworkError`). Pasa cuando no hay conexión o un proxy la corta, y cuando llega un 2xx con el JSON roto. El error original queda como `cause`. Solo la cancelación (`AbortError`) pasa tal cual, porque React Query cancela con la señal (MAJOR de la revisión de Eduard0corona/ChecadorDigital#78).
- **`react` y `@tanstack/react-query` son *peers***: los da la app. En el paquete son dependencias de desarrollo, para revisar los tipos de los *hooks* generados.
- **Orval no formatea su salida** (sin `prettier: true`): la salida queda igual en cualquier máquina, y por eso se excluye de Prettier.
- **El *mutator* del móvil (Bearer, `X-App-Version`, manejo de 426) llega con BLK-F0-011.** Los *hooks* y los esquemas son TypeScript neutro y los comparten.

## 4. Trazabilidad

| ID | Prueba(s) |
|---|---|
| 09 §2.2 (colores y estados), RNF-013 (WCAG 2.2 AA) | `packages/tokens/src/tokens.test.ts`: los colores, los contrastes declarados y el de cada estado (17 en total) |
| 09 §2.1 (`tokens.json` genera el CSS de la web y el tema del móvil) | `the generated files › are up to date with tokens.json` |
| 09 §2.3 (escalas, objetivos táctiles, movimiento) | `the scales of 09 §2.3 › …` |
| RNF-015 (es-MX, dd/mm/aaaa, 24 h y 12 h con a. m./p. m.), 09 §2.5 (etiquetas, duraciones), 05 §2.4 (instantes con zona) | `packages/i18n/src/i18n.test.ts` (11) |
| 09 §2.3 (radios iguales en web y móvil) | `the radii of 09 §2.3 › …` |
| D7, ADR-017 (cliente generado del contrato), SEC-044 (`X-CSRF`), 07 §1.3 (Problem Details), 09 §2.5 (código de soporte) | `packages/api-client/src/mutator/web.test.ts` (17, con la prueba de tipos del error y los fallos de red) y el paso de CI "Cliente de API al día (Orval)" |
