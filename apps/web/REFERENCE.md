# La página de referencia de la web

`/referencia` reúne los patrones que copia cada pantalla de la web (10 BLK-F0-010: "que los agentes construyan pantallas copiando patrones, no
inventándolos"). Usa datos de ejemplo y solo existe en desarrollo (`pnpm --filter @jornada/web dev`) y en los _builds_ de CI
(`VITE_REFERENCE_PAGE=true`). El _build_ de producción no la incluye.

Código: [`src/pages/reference/ReferencePage.tsx`](src/pages/reference/ReferencePage.tsx). Datos de ejemplo:
[`src/pages/reference/sample.ts`](src/pages/reference/sample.ts). Pruebas: [`ReferencePage.test.tsx`](src/pages/reference/ReferencePage.test.tsx)
y, de punta a punta con axe y capturas, el paso 6 de [`tests/e2e/specs/web-sign-in.spec.ts`](../../tests/e2e/specs/web-sign-in.spec.ts).

## Cómo se arma una pantalla

1. **Una ruta bajo el marco** (`src/app/App.tsx`). El `Shell` ya resuelve la sesión del BFF, el menú por permiso, el tema y el cierre de sesión. La
   página lee la sesión con `useSession()`. Si la sección pide un permiso **sobre otros** (09 §3.5), envuélvela en `RequirePermission` y agrégala a
   `src/app/menu.ts`. El menú nunca es la barrera: la API niega los datos igual (05 §8.5).
2. **Los datos, con los _hooks_ generados** de `@jornada/api-client` (TanStack Query). No escribas `fetch` a mano. El error es siempre un
   `ApiProblem`: `isUnauthenticated` (401), `isNetworkError` (estado 0), `code` y `supportCode`. En la página de referencia los datos son de ejemplo,
   así que el estado se elige con los botones de radio.
3. **Los estados estándar de 09 §2.5 (`E-std`)**:
   - **carga**: un esqueleto con `aria-busy` y "Actualizando…", y solo si tarda más de 300 ms;
   - **vacío**: `EmptyState` con ícono, por qué y qué hacer;
   - **error**: `ErrorState` con "Reintentar" y el código de soporte (`ApiProblem.supportCode`);
   - **sin permiso**: la página informativa de `RequirePermission`.
4. **Ningún texto en el código** (RNF-015). Todo sale de `@jornada/i18n` con `t('…')`. La regla `jornada/no-literal-ui-text` revisa el texto JSX y
   las _props_ que una persona lee: `aria-label`, `title`, `placeholder`, `alt`, `label`, `body` y toda _prop_ `…Text`, `…Label`, `…Title`,
   `…Message`, `…Description`. Al crear un compuesto, nombra así sus _props_ de texto para que la regla las revise.

## Los patrones

| Patrón              | Compuesto (`@jornada/ui-web`)                                     | Qué cuidar                                                                                                                                                                                                                                                                                                                                                                                               |
| ------------------- | ----------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Lista larga         | `DataTable` (TanStack Table + virtualización)                     | Dale un `caption` (su nombre accesible). Solo se pintan las filas visibles. La fila elegida se marca con `aria-current`, y se elige con el puntero, Enter o Espacio. Las columnas de horas usan `TimeWithZone` y las de estado, `StatusBadge`.                                                                                                                                                           |
| Periodo             | `PeriodPicker`                                                    | Día, semana o mes, con ‹ ›. La semana empieza en el día que dice el tenant (`week_start_day` del catálogo normativo): nunca una constante.                                                                                                                                                                                                                                                               |
| Filtros por alcance | `ScopeFilterBar`                                                  | Ofrece solo las opciones del alcance de la persona, que da la API (RF-REP-011). "Todos" por omisión.                                                                                                                                                                                                                                                                                                     |
| Detalle             | una `<dl>` con `StatusBadge` y `TimeWithZone`                     | La hora siempre en la zona donde ocurrió, con "· 09:58 hora base" si difiere de la de referencia.                                                                                                                                                                                                                                                                                                        |
| Acción con motivo   | `ConfirmWithReasonDialog` (un `<dialog>` nativo)                  | Para rechazos, resoluciones sin acuerdo e invalidaciones. El botón dice el verbo ("Rechazar"), queda deshabilitado hasta que el motivo alcanza `minChars` y muestra el contador. Si `onConfirm` devuelve una promesa, el diálogo la espera, no se cierra mientras tanto y conserva el motivo si falla. Al terminar, se confirma con el resultado y un folio (`role="status"`), solo junto a su registro. |
| Formulario          | `FormField`, `FormErrorSummary`, `zodResolver` y `controlClasses` | React Hook Form + Zod: se valida al salir del campo y al enviar (`mode: 'onTouched'`). El error aparece debajo del campo, con ícono, ligado al control (`aria-describedby`, `aria-invalid`). Los campos obligatorios dicen "(obligatorio)" en texto. Arriba va el resumen con enlaces a cada campo. Los mensajes de Zod salen de i18n. El botón dice lo que hace ("Enviar aviso").                       |
| Estado              | `StatusBadge`                                                     | Siempre ícono + texto (nunca solo color), con el contraste de 09 §2.2. La etiqueta por omisión es la de 09 §2.5, y `label` acepta otra clave del mismo color.                                                                                                                                                                                                                                            |

## Accesibilidad y estilo

- **Tokens, no colores sueltos**: `bg-primary`, `text-muted-foreground`, `text-status-review`, `rounded-card`, `text-title`, `min-h-touch`… salen
  de `@jornada/tokens` (09 §2.2 y §2.3) y tienen modo oscuro.
- **Foco visible** de 2 px con 2 px de separación en todo lo que lo recibe. Objetivos táctiles de al menos 48 px.
- **Encabezados en orden**: un `h1` por página y un `h2` por sección, con `aria-labelledby`.
- **CSP sin `unsafe-inline`** (SEC-044): nada de `<script>` ni de `style="…"` en el HTML, y ninguna librería que inyecte `<style>` (por eso el diálogo es un `<dialog>` nativo y no el modal de Radix). Los estilos que necesitan un valor van por la _prop_ `style` de React, que se aplica por el DOM.
- **Las capturas** (claro y oscuro, a 360 px y 1280 px) las sube CI en el artefacto `capturas-web` del job `E2E web`.
