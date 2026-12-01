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
| `generated/paperTheme.ts` | ídem | Para el móvil y el kiosco: los colores de Material Design 3 por tema, los estados, los íconos MCI, `roundness`, el interlineado y los tamaños por plataforma. No importa React Native Paper: la app los mezcla con `MD3LightTheme` y `MD3DarkTheme`. |
| `pnpm --filter @jornada/tokens generate` | `scripts/generate.ts` | Regenera `generated/` (Node 24 con *type stripping*). Una prueba falla si alguien edita `tokens.json` y no regenera. |

### Decisiones

- **Los nombres de la web son los de shadcn/ui** (`background`, `foreground`, `primary`, `muted-foreground`, `border`, `input`, `ring`…), así los componentes copiados funcionan sin cambios. 09 §2.2 dice qué es cada uno: los campos llevan `border` (contraste no textual ≥ 3:1), que en shadcn es `--input`, y los separadores llevan `divider`, que en shadcn es `--border`.
- **SUPUESTO: `onSecondary`** (blanco en claro, `#111827` en oscuro). 09 §2.2 da el contraste del botón de salida (10.3:1, blanco sobre `secondary`), pero no nombra el color del texto. La prueba exige ≥ 4.5 en los dos temas.
- **SUPUESTO: `bodyDense` de 14 px en la web.** 09 §2.3 da "cuerpo 14–16" en la web: el cuerpo es de 16 px y las tablas densas usan 14 px. Nada baja de 12 px en la web ni de 13 dp en el móvil.
- **El contraste se prueba, no se copia.** La prueba calcula WCAG 2.x para cada par: texto ≥ 4.5 y bordes y foco ≥ 3, en los dos temas. En los estados, el contraste más bajo de los tres pares (texto sobre fondo claro, blanco sobre sólido, texto sobre fondo oscuro), redondeado a un decimal, debe ser exactamente el de la columna "Contraste mín." de 09. Si alguien transcribe mal un color, la prueba falla.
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
- **La zona es obligatoria.** Una zona desconocida o un instante inválido lanzan `RangeError`. El horario de verano lo resuelve `Intl`: Tijuana lo conserva y la Ciudad de México no desde 2022.
- **La regla de lint contra cadenas fijas llega con `apps/web` (10c)**, porque necesita JSX para tener qué revisar.

## 3. Trazabilidad

| ID | Prueba(s) |
|---|---|
| 09 §2.2 (colores y estados), RNF-013 (WCAG 2.2 AA) | `packages/tokens/src/tokens.test.ts`: los colores, los contrastes declarados y el de cada estado (16) |
| 09 §2.1 (`tokens.json` genera el CSS de la web y el tema del móvil) | `the generated files › are up to date with tokens.json` |
| 09 §2.3 (escalas, objetivos táctiles, movimiento) | `the scales of 09 §2.3 › …` |
| RNF-015 (es-MX, dd/mm/aaaa, 24 h y 12 h con a. m./p. m.), 09 §2.5 (etiquetas, duraciones) | `packages/i18n/src/i18n.test.ts` (10) |
