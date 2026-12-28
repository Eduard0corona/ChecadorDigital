# 09 — UX: flujos y pantallas

> **Dueño de los IDs** `UX-###` (pantallas) y `F-##` (flujos).
> **Estado editorial:** v0.4 — sigue la versión del README (historial de cambios en README §5) · **Fecha:** 13-nov-2026.
> **Depende de:** `README.md` (decisiones D1–D21, vinculantes), `02-vision-y-requisitos.md` (RF, RNF, personas, glosario), `08-privacidad-y-seguridad.md` (PRV/SEC), `01-marco-normativo.md` (NRM). Se escribió en paralelo con `03` (reglas de negocio) y `05` (arquitectura): los valores numéricos de reglas (plazos, umbrales) que aparecen aquí son **los valores por defecto de 02**; manda `03` si difiere.
> **Para quién:** agentes de IA y personas que implementan la web React, la app Expo y la app kiosco. Cada pantalla define componentes, estados, validaciones y textos. Los textos de UI están en **español de México** y se externalizan como cadenas i18n (RNF-015).

**Cómo leer este documento:** §1–3 son reglas transversales (principios, sistema de diseño, navegación). §4 describe los flujos completos. §5 es la especificación pantalla por pantalla (la parte que se implementa). §6–8 cubren tableros, notificaciones y accesibilidad. §9 es la matriz RF → UX. §10, supuestos y preguntas.

**Etiquetas usadas:**
- **App:** `[M]` app móvil Expo (trabajador y funciones de jefe) · `[WT]` portal web del trabajador (responsivo, mismas pantallas que `[M]` salvo lo indicado) · `[W]` web de jefes, RH y administración · `[K]` app kiosco · `[SA]` consola de superadministración · `[P]` página pública.
- **Ola de entrega** (orden de 02 §6.1 y D20): `O1` núcleo de cumplimiento (ADM básico, MAR, VER GPS/QR/web/selfie-evidencia, COR, AUT, reportes básicos) · `O2` TUR, INC, NOT · `O3` VAC, AUS, HEX · `O4` REP completo, INT nómina · `O5` PLT autoservicio · `F2` Fase 2.
- `SUPUESTO-UX-##` y `PREGUNTA-UX-##` se resumen en §10.

---

## 1. Principios de UX

1. **Marcar en ≤ 2 toques y ≤ 3 s** desde que se abre la app (sin foto; ≤ 8 s con foto). Es la meta de diseño; el criterio de aceptación formal es RNF-020 (≤ 3 toques, ≤ 5 s).
2. **Sin señal no es un error:** primero se guarda en el celular y después se envía. El trabajador siempre ve que su registro quedó guardado (RF-MAR-006).
3. **Nunca rechazar en silencio:** ante una duda de verificación se muestra "Registrado — en revisión", el motivo en palabras simples y qué hacer (D18, P-4).
4. **Transparencia:** antes de pedir ubicación o cámara explicamos qué se captura, cuándo y para qué; el trabajador puede ver todo lo que se registró de él (PRV-006, PRV-017).
5. **Nada cambia sin que el trabajador lo vea:** toda corrección muestra original y propuesta; el desacuerdo queda visible como "en disputa" (D14).
6. **Gama baja primero:** sin mapas ni animaciones pesadas en la app, listas virtualizadas, imágenes ≤ 150 KB, arranque ≤ 3 s en un Android de 2 GB (RNF-016/019).
7. **Lenguaje claro:** frases cortas, "tú", verbos concretos, sin jerga ("zona de tu centro de trabajo", no "geocerca"). Siempre **icono + texto**.
8. **Accesible por defecto:** WCAG 2.2 AA, objetivos táctiles ≥ 48 dp, el estado nunca se comunica solo con color, texto escalable al 200 % (RNF-013/014).
9. **Respeto al descanso:** lo que no es urgente espera al horario laboral de quien lo recibe (RF-MOD-007, RF-NOT-007).
10. **Un estado, una palabra, un icono:** el mismo badge y el mismo texto en app, web, kiosco, PDF y exportación.

---

## 2. Sistema de diseño base

### 2.1 Librerías elegidas

| Plataforma | Elección | Complementos | Por qué (equipo backend + agentes de IA) | Descartadas |
|---|---|---|---|---|
| **Web** (`[W]`, `[WT]`, `[SA]`, `[P]`) | **shadcn/ui** (Radix UI + Tailwind CSS) | TanStack Table (tablas virtualizadas), TanStack Query (datos), React Hook Form + Zod (formularios, mismos esquemas que el cliente OpenAPI), componente Chart de shadcn (Recharts), react-day-picker con locale `es`, MapLibre GL JS + teselas PMTiles propias vía el wrapper `@jornada/map` (geocercas y mapa de marcajes; ADR-022, D45), lucide-react (iconos) | El código de cada componente **vive en el repo**: el agente lo lee y lo ajusta en lugar de adivinar una API cerrada. Radix resuelve foco, teclado y ARIA, justo lo que un equipo backend suele omitir. Los tokens son variables CSS: tema y modo oscuro sin trabajo extra. Es la librería con más ejemplos públicos: los agentes cometen menos errores. | **MUI** (tema complejo, paquete pesado); **Mantine** (buena y completa; alternativa válida si se prefiere "todo incluido", pero se perdería el modelo de componentes copiados al repo) |
| **Móvil** (`[M]`) | **React Native Paper** (Material Design 3) | @shopify/flash-list (listas en gama baja), React Hook Form + Zod, expo-camera (QR y foto), expo-location, expo-haptics, expo-notifications, expo-local-authentication, expo-image-manipulator, @expo/vector-icons (MaterialCommunityIcons) | API estable desde hace años (pocos cambios incompatibles → el código que generan los agentes funciona). Accesibilidad integrada (roles, etiquetas, tamaños táctiles). Material es familiar para la mayoría de los trabajadores (Android). No requiere compilador ni configuración extra de Babel. El tema es un objeto JS que se genera de los mismos tokens que Tailwind. | **Tamagui** (compilador y curva de aprendizaje altos); **NativeWind + gluestack** (cambios de versión frecuentes: alto riesgo de que el agente use una API desactualizada; la ventaja de compartir clases con la web no compensa) |
| **Kiosco** (`[K]`) | Mismo stack que móvil, **app separada** (`apps/kiosk`) en el mismo monorepo | react-native-qrcode-svg (QR rotativo), expo-keep-awake, expo-speech (voz opcional) | Comparte `packages/ui-native`, `packages/tokens` y `packages/api-client`; se publica como binario distinto con identidad de dispositivo (RF-ADM-016). `SUPUESTO-UX-01` | Navegador en modo kiosco (sin cola offline cifrada ni cámara fiable) |

**Estructura sugerida del monorepo:** `packages/tokens` (fuente única `tokens.json` → genera `tailwind.css` y `paperTheme.ts`) · `packages/ui-web` (componentes shadcn + compuestos propios de §2.4) · `packages/ui-native` (componentes Paper + compuestos propios) · `packages/i18n` (cadenas es-MX con claves) · `packages/api-client` (OpenAPI, D7).

### 2.2 Tokens de color

**Base** (contraste verificado con la fórmula WCAG 2.x):

| Token | Claro | Oscuro | Uso | Contraste |
|---|---|---|---|---|
| `color.primary` | `#0F4C81` | `#93C5FD` | Botón principal "Registrar entrada", enlaces | 8.9:1 (blanco sobre primario) |
| `color.onPrimary` | `#FFFFFF` | `#0B1F33` | Texto sobre primario | — |
| `color.secondary` | `#374151` | `#D1D5DB` | Botón "Registrar salida" (sólido neutro: la salida **no** es roja) | 10.3:1 |
| `color.surface` / `surfaceVariant` | `#FFFFFF` / `#F3F4F6` | `#111827` / `#1F2937` | Fondos, tarjetas | — |
| `color.text` / `textMuted` | `#111827` / `#4B5563` | `#F9FAFB` / `#9CA3AF` | Texto principal / secundario | 17.7 / 7.6 (claro); 17.0 / 7.0 (oscuro) |
| `color.border` | `#6B7280` | `#9CA3AF` | Bordes de campos (componente no textual ≥ 3:1) | 4.8:1 |
| `color.divider` | `#E5E7EB` | `#374151` | Separadores decorativos | n/a |
| `color.focus` | `#2563EB` | `#93C5FD` | Anillo de foco 2 px + 2 px de separación | ≥ 3:1 |

**Estados de marcaje, jornada y solicitudes** (componente `StatusBadge`; siempre icono + texto):

| Estado (UI) | Token | Texto / fondo claro | Sólido (texto blanco) | Texto / fondo oscuro | Icono web (lucide) | Icono móvil (MCI) | Contraste mín. |
|---|---|---|---|---|---|---|---|
| **Válido** | `status.valid` | `#166534` / `#DCFCE7` | `#15803D` | `#86EFAC` / `#052E16` | `circle-check` | `check-circle` | 5.0 |
| **En revisión** | `status.review` | `#92400E` / `#FEF3C7` | `#B45309` | `#FCD34D` / `#451A03` | `search-check` | `clipboard-search` | 5.0 |
| **En disputa** (aplicada sin acuerdo) | `status.dispute` | `#6B21A8` / `#F3E8FF` | `#7E22CE` | `#D8B4FE` / `#3B0764` | `scale` | `scale-balance` | 7.0 |
| **Pendiente de envío** (sin conexión) | `status.pending` | `#1E3A8A` / `#DBEAFE` | `#1D4ED8` | `#93C5FD` / `#172554` | `cloud-upload` | `cloud-upload` | 6.7 |
| **Invalidado** | `status.invalid` | `#374151` / `#F3F4F6` (hora tachada) | `#4B5563` | `#D1D5DB` / `#1F2937` | `ban` | `cancel` | 7.6 |
| **Corregido** (aceptado) | `status.corrected` | `#0E7490` / `#CFFAFE` | `#0E7490` | `#67E8F9` / `#083344` | `pencil-line` | `pencil-circle` | 4.8 |
| **Incompleta** (falta un marcaje) | `status.incomplete` | `#9A3412` / `#FFEDD5` | `#C2410C` | `#FDBA74` / `#431407` | `circle-alert` | `alert-circle` | 5.2 |
| **Error / rechazado** | `status.danger` | `#991B1B` / `#FEE2E2` | `#B91C1C` | `#FCA5A5` / `#450A0A` | `circle-x` | `close-circle` | 6.5 |

Regla: "En disputa" usa morado (no rojo) para distinguirlo de un error técnico; "En revisión" usa ámbar (no rojo) porque el marcaje **cuenta** provisionalmente (S-05).

### 2.3 Tipografía, espaciado, iconos, modo oscuro

- **Fuentes:** sistema en móvil y kiosco (Roboto / San Francisco: cero descarga, respeta Dynamic Type). Web: `Inter` autoalojada con respaldo `system-ui`. Horas y cifras con **números tabulares** (`font-variant-numeric: tabular-nums`; RN `fontVariant: ['tabular-nums']`).
- **Escala (móvil / web / kiosco, en px o dp):** reloj y hora del comprobante 40 / 36 / 72 · título 22 / 24 / 32 · cuerpo 16 / 14–16 / 24 · etiqueta 14 / 14 / 20 · nota 13 / 12 / 18 (nunca menor). Interlineado 1.4. Móvil: `allowFontScaling` siempre activo; `maxFontSizeMultiplier` 2.0 en cuerpo y 1.5 en el reloj grande.
- **Espaciado:** retícula de 4 (4, 8, 12, 16, 24, 32). Radios: 8 campos, 12 tarjetas, 16 botón de marcaje. Elevación mínima (bordes en lugar de sombras: mejor rendimiento en gama baja).
- **Botones de marcaje:** altura 72 dp (principal), 56 dp (secundarios); en kiosco 96 px mínimo.
- **Iconos por concepto** (mismo significado en todas las apps):

| Concepto | lucide (web) | MCI (móvil/kiosco) | Concepto | lucide | MCI |
|---|---|---|---|---|---|
| Entrada | `log-in` | `login` | Salida | `log-out` | `logout` |
| Comida | `utensils` | `silverware-fork-knife` | Pausa | `coffee` | `coffee` |
| Ubicación | `map-pin` | `map-marker` | QR | `qr-code` | `qrcode-scan` |
| Foto de evidencia | `camera` | `camera-account` | Web/IP | `monitor` | `monitor` |
| Retardo / aviso | `clock-alert` | `clock-alert-outline` | Permiso | `file-check` | `file-document-check` |
| Vacaciones | `palmtree` | `palm-tree` | Incapacidad / ausencia | `briefcase-medical` | `medical-bag` |
| Horas extra | `timer-reset` | `timer-plus` | Viaje | `plane` | `airplane` |
| Remoto | `house` | `home-account` | Corrección | `pencil-line` | `pencil-circle` |
| Convenio / documento | `file-signature` | `file-sign` | Sin conexión | `wifi-off` | `wifi-off` |

- **Modo oscuro:** opcional en `[M]`, `[WT]` y `[W]`; por defecto sigue al sistema; selector en Más (UX-041) y en el menú de usuario web. **Kiosco: tema claro fijo** (el QR siempre negro sobre blanco con zona de silencio de 4 módulos).
- **Movimiento:** transiciones ≤ 200 ms; se desactivan con "reducir movimiento"; sin Lottie ni animaciones de fondo.

### 2.4 Componentes compuestos (contratos para implementar una vez)

| Componente | Plataformas | Props clave | Comportamiento |
|---|---|---|---|
| `PunchButton` | M, WT, K | `action` (`ClockIn`/`ClockOut`/`BreakStart`/`BreakEnd`), `methodHint`, `disabled`, `onPress` | Ancho completo, 72 dp, icono + verbo; se deshabilita y muestra progreso desde el toque hasta el resultado (evita doble toque, RF-MAR-005) |
| `StatusBadge` | todas | `status` (enum de §2.2 + estados de solicitud), `size` | Icono + texto; nunca solo color; `accessibilityLabel` = texto completo |
| `TimeWithZone` | todas | `instantUtc`, `captureZone`, `referenceZone`, `format24h` | Muestra hora local; si la zona de referencia difiere añade "· 09:58 hora base" (Z6/Z7) |
| `WorkdayTimeline` | M, WT, W | `workday`, `showEvidence`, `showVersions` | Lista vertical de marcajes, pausas, correcciones (original tachado + vigente) e incidencias, con folio. La pausa imputada (RN-026) va separada de las marcadas y rotulada "Pausa imputada · no acreditada", nunca como descanso tomado. La pausa sin clasificar (RN-026) también va aparte, rotulada "Pausa sin clasificar · cálculo provisional", con su hora y las pausas del horario que deja pendientes, sin afirmar un tipo; su total es la duración real; una jornada calculada antes de conocerla no muestra nada, nunca "0 min" |
| `ReceiptCard` | M, WT, K | `receipt` | Tipo, hora grande, fecha, lugar, método, estado, folio, huella de 8 caracteres |
| `OfflineBanner` / `SyncIndicator` | M, K | `pendingCount`, `lastSyncAt`, `isOnline` | Banner persistente sin conexión; indicador con contador de pendientes que abre UX-013 |
| `PrePermissionSheet` | M | `kind` (`location`/`camera`/`notifications`), `purposeText` | Pantalla propia **antes** del diálogo del SO (PRV-006); maneja "denegado" y "denegado para siempre" (abre Configuración) |
| `LegalDocumentViewer` | M, WT, W | `document`, `version`, `hash`, `requireScrollToEnd`, `onAccept`, `onDecline` | Texto completo desplazable, versión visible, botón de descarga PDF, casilla no premarcada cuando aplica |
| `ConfirmWithReasonDialog` | todas | `title`, `minChars`, `reasonCatalog?`, `requireEvidence?`, `warningText` | Para rechazos, resoluciones sin acuerdo, invalidaciones; contador de caracteres |
| `ApprovalCard` | M, W | `request`, `context` (saldo, traslapes, historial 90 d), `allowedActions` | Aprobar en ≤ 2 toques; rechazar abre `ConfirmWithReasonDialog` |
| `EvidencePanel` | W | `punch`, `canViewSensitive` | Mapa (punto + geocerca + círculo de precisión), señales en lenguaje claro, foto bajo demanda con registro de acceso (PRV-032) |
| `PeriodPicker` | W, M | `granularity` (día/semana/mes/año), `value`, `compareWith` | Navegación ‹ › y comparativo |
| `ScopeFilterBar` | W | `dimensions` (razón social, centro, depto, equipo, grupo, modalidad, trabajador), `savedFilters` | Solo muestra opciones del alcance del usuario (RF-REP-011) |
| `KpiTile` | W, M | `label`, `value`, `delta`, `trendText`, `href` | Valor + variación en texto ("↑ 2.1 pts vs. oct") + enlace al detalle |
| `EmptyState` / `ErrorState` | todas | `icon`, `title`, `body`, `action`, `supportCode` | Ver §2.5 |
| `AttachmentPicker` | M, WT, W | `maxFiles` (5), `maxMb` (10), `accept`, `sensitivity` | Cámara con recorte o archivo; HEIC → JPG; inmutable una vez enviado (RF-AUS-008) |

### 2.5 Convenciones de estados y formularios (aplican a TODAS las pantallas)

Cada pantalla de §5 lista solo lo **específico**; lo siguiente es el comportamiento estándar (`E-std`):

| Estado | Comportamiento estándar | Texto por defecto |
|---|---|---|
| **Carga** | Esqueleto (skeleton) solo si tarda > 300 ms; nunca spinner de pantalla completa en `[M]`; si hay caché, se muestra la caché con "Actualizando…" | — |
| **Vacío** | `EmptyState` con icono, explicación y acción siguiente | Específico por pantalla |
| **Error** | `ErrorState` con botón "Reintentar" y código de soporte (id de correlación, 8 caracteres) | "Algo salió mal. Intenta de nuevo. Código: 7F3K-2QXA" |
| **Sin conexión** | `[M]`: banner `OfflineBanner`; lectura desde caché con fecha; envíos encolados solo donde se indica; el resto guarda borrador local y deshabilita "Enviar" | "Sin conexión. Te mostramos lo guardado el 12/11 a las 18:05." / "Necesitas conexión para enviar esto. Guardamos tu borrador." |
| **Sin permiso** (403 o rol) | La entrada de menú no aparece; si se llega por enlace: pantalla informativa | "No tienes acceso a esta sección. Si crees que es un error, habla con RH." |
| **Función fuera del plan** | Oculta (RF-PLT-002); por enlace directo: aviso | "Tu plan no incluye esta función. Habla con el administrador de tu empresa." |
| **Sesión vencida** | Modal que conserva el borrador | "Tu sesión terminó. Vuelve a entrar para continuar." |

**Formularios:** validación al salir del campo y al enviar; el error aparece **debajo del campo** con icono y texto; en formularios largos web, resumen de errores arriba con enlaces a cada campo. Campos obligatorios marcados con "(obligatorio)" en texto. Fechas `dd/mm/aaaa`, horas de 24 h (opción de 12 h con "a. m./p. m." en preferencias, RNF-015). Duraciones como "2 h 05 min". Los botones de envío dicen lo que hacen ("Enviar aviso", no "Aceptar"). Toda acción con efecto legal (aceptar, rechazar, resolver sin acuerdo, exportar) muestra confirmación con el resultado y un folio.

**Etiquetas de estado (claves i18n):**

| Clave | Texto | Clave | Texto |
|---|---|---|---|
| `punch.status.valid` | Válido | `request.status.pending` | Pendiente |
| `punch.status.underReview` | En revisión | `request.status.approved` | Aprobada |
| `punch.status.invalidated` | Invalidado | `request.status.rejected` | Rechazada |
| `punch.status.pendingSync` | Pendiente de envío | `request.status.cancelled` | Cancelada |
| `workday.flag.corrected` | Corregido | `request.status.expired` | Vencida |
| `workday.flag.disputed` | En disputa | `request.status.escalated` | Escalada |
| `workday.flag.incomplete` | Incompleta | `notice.status.sent` | Enviado |
| `correction.status.pendingEmployee` | Esperando tu respuesta (trabajador) / Esperando al trabajador (RH) | `notice.status.acknowledged` | Enterado |
| `correction.status.pendingApproval` | En aprobación | `notice.status.linked` | Llegada registrada |
| `correction.status.accepted` | Aceptada | `notice.status.noArrival` | Sin entrada |
| `correction.status.rejected` | No aceptada por el trabajador | `timesheet.ack.agreed` | Conforme |
| `correction.status.noResponse` | Sin respuesta | `timesheet.ack.objected` | Con objeciones |
| `correction.status.employerResolved` | Aplicada sin acuerdo (en disputa) | `timesheet.ack.noResponse` | Sin respuesta |
| `correction.status.withdrawn` | Retirada | `agreement.status.missing` | Sin convenio aceptado |

**Vocabulario para el trabajador** (evitar → usar): geocerca → "zona de tu centro de trabajo" · incidencia → "retardo", "falta", "salida temprano" · conformidad periódica → "confirmar tu semana" · `UnderReview` → "en revisión" · marcaje → "registro" (se acepta "checar" en textos de ayuda y como sinónimo en el buscador) · jornada → "tu día de trabajo" o "jornada" (ambos se entienden) · sin goce → "sin pago".

---

## 3. Mapa de navegación

### 3.1 App móvil (trabajador; funciones de jefe si tiene reportes)

```mermaid
flowchart LR
  subgraph Activacion["Activación (una vez)"]
    A1[UX-001 Código y OTP] --> A2[UX-002 Aviso de privacidad] --> A3[UX-003 Convenio] --> A4[UX-004 Permisos] --> A5[UX-005 Foto de evidencia] --> A6[UX-006 Listo]
  end
  A6 --> T1
  subgraph Tabs["Barra inferior"]
    T1[Inicio UX-010]
    T2[Historial UX-020]
    T3[Solicitudes UX-030]
    T4["Equipo UX-050 (solo jefes)"]
    T5[Más UX-041]
  end
  T1 --> U11[UX-011 Captura QR/foto] --> U12[UX-012 Resultado]
  T1 --> U13[UX-013 Pendientes de enviar]
  T2 --> U21[UX-021 Detalle de jornada] --> U22[UX-022 Corregir o justificar]
  T2 --> U24[UX-024 Resumen semanal]
  T3 --> F1[UX-031 a UX-037 Formularios] --> U38[UX-038 Detalle de solicitud]
  T4 --> E1[UX-051 Bandeja] --> E2[UX-052 Resolver]
  T4 --> E3[UX-053 Calendario] & E4[UX-054 Horas extra] & E5[UX-055 Jornada de un trabajador]
  T5 --> M1[UX-042 Mis documentos] & M2[UX-043 Privacidad y mis datos] & M3[UX-040 Notificaciones y preferencias]
  H[Campana en encabezado] --> M3
  M3 --> U23[UX-023 Corrección propuesta]
```

- **Pestañas:** máximo 5. "Equipo" aparece solo si el usuario tiene rol de jefe o delegado vigente. La campana (UX-040) está en el encabezado de todas las pestañas.
- **Enlaces profundos** (`jornada://`): `punch` (UX-010) · `history/{yyyy-mm-dd}` (UX-021) · `corrections/{id}` (UX-023) · `timesheets/{id}` (UX-024) · `requests/{id}` (UX-038) · `notices/{id}` (UX-052) · `inbox` (UX-051) · `team/today` (UX-050) · `documents` (UX-042) · `n/{notificationId}` (resuelve al destino tras autenticarse). Toda notificación push lleva solo `n/{id}` (§7).

### 3.2 Portal web del trabajador `[WT]`

Mismas pantallas que `[M]` en rutas `/mi/…`: `/mi` (UX-010), `/mi/historial` (UX-020/021/022), `/mi/correcciones/{id}` (UX-023), `/mi/semana/{id}` (UX-024), `/mi/solicitudes` (UX-030–038), `/mi/documentos` (UX-042), `/mi/privacidad` (UX-043), `/mi/notificaciones` (UX-040). Diferencias: sin modo offline (S-09), sin escaneo de QR ni foto (si la regla los exige, UX-010 muestra "Desde la computadora no puedes registrar. Usa la app o el kiosco."), menú lateral en ≥ 1024 px y barra inferior en < 768 px.

### 3.3 Kiosco `[K]`

```
UX-060 Emparejamiento (primer arranque) ──► UX-061 Espera con QR rotativo ◄──────────────┐
                                              │ "Registrar aquí (sin celular)"             │ 5 s / 20 s inactivo
                                              ▼                                            │
                                          UX-062 Identificación ─► UX-063 Confirmar + acción + foto ─► UX-064 Resultado
UX-061 ── 5 toques en el logotipo + PIN de mantenimiento ──► UX-060 (modo mantenimiento)
```

### 3.4 Web de jefes `[W]` (rol Manager / Delegate)

- **Mi equipo hoy** (UX-050) — página de inicio del jefe
- **Aprobaciones** (UX-051 → UX-052) · Delegar aprobaciones (hoja dentro de UX-051)
- **Calendario del equipo** (UX-053)
- **Horas extra** (UX-054)
- **Revisión de marcajes** (UX-071, solo si la política le da permiso de revisor)
- **Personas de mi equipo** → Jornada de un trabajador (UX-055)
- **Reportes** (UX-110, UX-111, UX-112 con alcance de su equipo)
- Mis notificaciones (UX-040) · Mi registro (enlace a `/mi`)

### 3.5 Web de RH y administración `[W]` (RH, TenantAdmin, Payroll, Auditor, DeviceAdmin; el menú se arma por permiso)

- **Inicio** — Tablero de RH (UX-070)
- **Asistencia** — Revisión de marcajes (UX-071) · Correcciones y disputas (UX-072) · Pendientes de clasificar (UX-073) · Aprobaciones de todo el alcance (UX-051 con filtro de alcance)
- **Personas** — Trabajadores y activación (UX-077) → Ficha (UX-078) → Jornada (UX-055) · Importar (UX-079) · Vacaciones (UX-080) · Calendario (UX-053)
- **Periodos y nómina** — Cierre y exportación a nómina (UX-074)
- **Reportes** — Tablero de periodo (UX-110) · Reportes (UX-111) · Mapa de marcajes (UX-112) · Descargas (UX-113)
- **Autoridad** — Exportación para la autoridad (UX-075) · Bitácora de auditoría y de exportaciones (UX-076)
- **Configuración** — Asistente (UX-090) · Razones sociales (UX-091) · Centros, geocercas e IP (UX-092) · Kioscos (UX-093) · Estructura y aprobaciones (UX-094) · Horarios, turnos y festivos (UX-095) · Políticas, grupos y catálogos (UX-096) · Convenio y aviso de privacidad (UX-097) · Roles, usuarios y acceso asistido (UX-098) · Privacidad: ARCO y retención (UX-099) · Suscripción (UX-100)
- Auditor: solo lectura de Asistencia, Reportes, Autoridad (si se le otorgó) y Bitácora; sin Configuración.
- **Dirección (`ExecutiveViewer`, D40):** solo **Tablero de periodo** (UX-110) con agregados; sin listas de personas, sin recorrido hasta trabajador o marcaje, sin mapa, sin descargas con datos personales; celdas con < 5 personas (< 10 si involucra salud) se muestran como "Grupo muy pequeño para mostrar" (04 §8.3).

### 3.6 Superadministración `[SA]` y páginas públicas `[P]`

- `[SA]` Consola de plataforma (UX-120: tenants, planes, avisos, accesos asistidos, salud) · Catálogo normativo y plantillas de exportación (UX-121).
- `[P]` Inicio de sesión (UX-130, alojado por el proveedor de identidad propio, D16) · Registro de empresa en prueba (UX-131) · Verificador de autenticidad (UX-132, sin sesión).

---

## 4. Flujos clave

Convención: cada flujo indica pantallas (`UX-###`) y requisitos. Los nombres de estado en inglés son los del glosario de 02; la UI muestra las etiquetas de §2.5.

### F-01 · Onboarding y activación del trabajador (RF-ADM-008, RF-ADM-013, RF-ADM-014, RF-VER-013, PRV-005/006)

```mermaid
flowchart TD
  A["RH invita: correo, SMS o código impreso (UX-077)"] --> B["UX-001 Abre enlace o escribe código"]
  B --> C{"¿Código válido y vigente (7 días)?"}
  C -- No --> C1["Mensaje: código vencido o incorrecto · pedir otro a RH"]
  C -- Sí --> D["UX-001 Confirma con código OTP de 6 dígitos"]
  D --> E["UX-002 Aviso de privacidad simplificado (debe verlo antes de cualquier captura)"]
  E --> F["UX-003 Convenio de registro"]
  F -- Acepta --> G["Se guarda aceptación: versión, hash, hora confiable, dispositivo, IP"]
  F -- "Ahora no" --> G2["Queda 'sin convenio aceptado' (no bloquea, D15) · recordatorios"]
  G --> H["UX-004 Explicación previa + permisos del SO (solo los que exige su regla)"]
  G2 --> H
  H --> I{"¿Su regla pide foto de evidencia?"}
  I -- Sí --> J["UX-005 Aviso de foto de evidencia y alternativa"]
  I -- No --> K
  J --> K["UX-006 Vincula el dispositivo (clave en Keystore/Secure Enclave) · desbloqueo opcional"]
  K --> L["UX-010 Inicio: puede registrar"]
```

1. El indicador muestra **"Paso n de 5"**: (1) código y OTP, (2) aviso, (3) convenio, (4) permisos y foto, (5) listo. Cumple "≤ 5 pasos" (RF-ADM-008 CA1).
2. Los permisos se piden **en contexto**: solo los que exige la regla efectiva del trabajador (p. ej., un remoto sin ubicación no ve el paso de ubicación, PRV-016). Notificaciones se pide siempre, explicando que sirven para recordatorios y respuestas.
3. Si el trabajador solo usa kiosco (sin correo ni celular), no hay activación en app; RH le entrega credencial QR o PIN (UX-078) y el aviso simplificado se muestra en el kiosco la primera vez (PRV-005).
4. **Cambio de celular:** inicia sesión en el nuevo → UX-006 en variante "cambio de dispositivo": "Tu celular anterior se desvinculará" → según política, activo de inmediato (señal `NewDevice` 24 h) o "pendiente de aprobación de RH" (RF-VER-013).
5. Versión nueva de aviso o convenio: al abrir la app aparece UX-002/UX-003 en modo "versión nueva" (PRV-007); el convenio sigue sin bloquear el marcaje.

### F-02 · Registrar entrada, salida y comida por método (RF-MAR-001..004, RF-MAR-015/016, RF-VER-001..005, RF-VER-008..011)

```mermaid
flowchart TD
  S["Toque en PunchButton (UX-010)"] --> R["Lee regla efectiva del día desde caché: canal y métodos"]
  R --> P{"¿Métodos requeridos?"}
  P -- "Ubicación" --> G["GPS en paralelo: ≤15 s, objetivo ≤50 m"]
  P -- "QR del kiosco" --> Q["UX-011 Escanear QR"]
  P -- "Foto de evidencia" --> F["UX-011 Tomar foto"]
  P -- "Ninguno (web sin IP, remoto)" --> V
  G --> V["Validación local: zona descargada, firma del QR, secuencia, duplicado de 60 s"]
  Q --> V
  F --> V
  V --> X{"¿Todo correcto?"}
  X -- Sí --> OK["Guarda local cifrado y envía · UX-012 Válido"]
  X -- "No · falla de verificación o señal de riesgo (siempre, D18)" --> RV["Guarda con motivo · UX-012 En revisión (cuenta provisionalmente)"]
  X -- "No · falla criptográfica o de integridad (firma inválida, dispositivo revocado, QR con firma falsa)" --> BL["No se crea marcaje · intento registrado · UX-012 'No se registró' + Reintentar"]
  OK --> N{"¿Hay red?"}
  RV --> N
  N -- No --> PD["Estado 'Pendiente de envío' (F-03)"]
  N -- Sí --> SV["El servidor revalida y responde estado definitivo y folio"]
```

| Método | Dónde | Lo que hace el trabajador | Toques | Meta | Fallo típico → resultado |
|---|---|---|---|---|---|
| GPS + zona del centro | `[M]` | Toca el botón; la ubicación se toma sola | 1 | ≤ 3 s (GPS caliente) | Fuera de zona → "En revisión: estabas a 250 m de la zona de tu centro"; precisión baja → `LowLocationAccuracy`; permiso denegado → UX-004 variante y método alternativo |
| Ubicación libre (viaje/campo) | `[M]` | Toca el botón | 1 | ≤ 3 s | Ubicación simulada → En revisión (`MockLocationDetected`) |
| QR rotativo del kiosco | `[M]` | Toca el botón y apunta al QR (lectura automática) | 2 | ≤ 5 s | QR caducado → En revisión (`QrTokenExpired`), con opción "Reintentar" antes de enviar; QR con firma falsa → "No se registró" |
| Foto de evidencia | `[M]`, `[K]` | Paso extra: mira a la cámara y toca "Tomar foto" | +1 | ≤ 8 s total | Sin rostro detectado → reintento; tras 2 intentos se guarda con `SelfieQualityLow` (no bloquea) |
| Kiosco compartido | `[K]` | Número + PIN (o credencial), confirma nombre, elige acción, foto si aplica | ~12 pulsaciones | ≤ 15 s | PIN incorrecto ×5 → bloqueo de 5 min; otro centro → se registra con `ForeignSite` (válido o en revisión según política; nunca se bloquea, RN-151) |
| Web (con o sin IP) | `[WT]` | Clic en el botón | 1 | ≤ 2 s | IP fuera de rango → En revisión (`IpNotAllowed`, D18); la regla no permite web → no hay botón y se indica el canal permitido |

- **Combinaciones "Y"** (p. ej., QR **y** foto): se ejecutan en secuencia en UX-011 (QR → foto) mientras el GPS se lee en paralelo desde el primer toque.
- **Comida y pausas:** misma mecánica; la regla puede no exigir verificación para pausas (RF-MAR-002 permite reglas por tipo). Si la política no exige marcar pausas, los botones no aparecen (RF-MAR-003).
- **Salida con pausa abierta:** diálogo "Terminar comida y registrar salida" (RF-MAR-002 CA2).
- **Salida antes de hora sin permiso:** UX-012 ofrece "Agregar motivo" o "Pedir permiso" (RF-INC-008 CA2).
- **Cuenta no activa:** se bloquea con "Tu cuenta no está activa. Habla con RH." y se guarda `PunchAttempt` (RF-MAR-001 CA3).

### F-03 · Marcaje sin conexión y sincronización (RF-MAR-006, RF-MAR-007, RNF-007/008)

```mermaid
sequenceDiagram
  actor T as Trabajador
  participant A as App
  participant L as Cola local cifrada
  participant S as API
  T->>A: Toca Registrar entrada sin señal
  A->>A: Captura evidencias, hora del dispositivo y reloj monotónico
  A->>L: Guarda el marcaje firmado con ClientPunchId (antes de confirmar en pantalla)
  A-->>T: UX-012 Guardado en tu celular (≤1 s) con comprobante provisional
  Note over A: UX-010 muestra el indicador "1 pendiente"
  A->>S: Al abrir la app o recuperar red, envío FIFO idempotente con reintentos
  S-->>A: Folio definitivo y estado (Válido o En revisión) con hora confiable
  A->>L: Marca enviado y borra evidencias locales
  A-->>T: Comprobante actualizado · notificación solo si quedó En revisión
```

- No hay tareas en segundo plano: la sincronización ocurre al abrir la app, al volver a primer plano y al detectar red con la app abierta (RF-MAR-007).
- Avisos de retardo y de inasistencia también se encolan (RNF-007) y conservan su hora real de creación. El resto de solicitudes guarda borrador local y pide conexión para enviar (S-09).
- Con marcajes pendientes, "Cerrar sesión" muestra "Tienes 3 registros sin enviar. Conéctate para enviarlos antes de salir." y no permite continuar (RF-MAR-006 CA3).
- Más allá de la ventana offline (72 h por defecto, configurable por empresa hasta 7 días, D25) el marcaje se acepta en revisión con `OfflineDelayExceeded` (nunca se descarta); UX-013 lo advierte antes.

### F-04 · Marcaje fuera de zona o con señal de riesgo → "en revisión" (RF-VER-011, RF-VER-012, RF-VER-014, RF-COR-002, D18)

```mermaid
flowchart TD
  A["Marcaje con fallo de verificación o RiskScore ≥ umbral"] --> B["Se registra UnderReview con motivo en lenguaje claro"]
  B --> C["Trabajador: UX-012 'Registrado — en revisión' · cuenta provisionalmente"]
  B --> D["Revisor (jefe o RH según política) recibe aviso con SLA"]
  D --> E["UX-071 Revisión: evidencia, mapa, señales, historial"]
  E -- Validar --> F["Valid · se notifica al trabajador · queda quién y cuándo"]
  E -- "Proponer invalidación" --> G["PunchCorrection PendingEmployee (F-10) · el marcaje sigue en revisión y en el cómputo"]
  G -- "Trabajador acepta" --> H["Invalidated"]
  G -- "Rechaza o no responde" --> I["RH: retirar, nueva propuesta o aplicar sin acuerdo (en disputa)"]
  J["Se aprueba viaje o excepción de modalidad de ese día"] --> K["Revalidación automática de marcajes en revisión por zona (RF-MOD-003 CA2)"] --> F
```

- El trabajador ve la **categoría** del motivo ("No pudimos confirmar tu ubicación"), nunca la heurística ni el puntaje (08 §4.6).
- Ninguna señal genera por sí sola falta, descuento ni sanción (PRV-022): en reportes el marcaje aparece "pendiente de validar".

### F-05 · Aviso de retardo (RF-INC-003, RF-INC-004, RF-NOT-001)

```mermaid
sequenceDiagram
  actor T as Trabajador
  participant A as App
  participant S as API
  actor J as Jefe directo
  T->>A: UX-031 Hora estimada 09:30 · motivo Transporte
  A->>S: Envía aviso (o lo encola sin señal)
  S-->>J: Push genérica "Tienes un aviso nuevo de tu equipo" (sin nombres)
  J->>S: Abre UX-052 · ve nombre, hora estimada y motivo · toca Enterado
  S-->>A: Estado Enterado por Mariana 08:42
  T->>A: Registra entrada 09:41
  S->>S: Liga el aviso al primer ClockIn · retardo etiquetado "avisado (estimado 09:30, +11 min)"
  S-->>J: En UX-050 el aviso muestra la llegada real
```

- Se puede enviar antes o después de la hora de entrada y hasta que marque. Si cambia la hora estimada se notifica la actualización.
- Si termina la jornada sin entrada → `NoArrival`; UX-038 sugiere "Convertir en aviso de inasistencia" o "Justificar" (RF-INC-004 CA2).
- El aviso **no elimina el retardo** (D-4); lo etiqueta.

### F-06 · Permiso para llegar tarde (RF-INC-005..007, RF-NOT-006)

```mermaid
stateDiagram-v2
  state "Pendiente" as P
  state "Escalada (sigue pendiente)" as E
  state "Aprobada" as A
  state "Aprobada con otra hora" as AO
  state "Rechazada" as R
  state "Cancelada" as C
  state "Vencida" as V
  [*] --> P: Trabajador envía UX-032
  P --> A: Jefe aprueba
  P --> AO: Jefe autoriza otra hora
  P --> R: Jefe rechaza con comentario
  P --> C: Trabajador cancela
  P --> E: Sin respuesta tras N h (antes de la hora pedida)
  E --> A
  E --> AO
  E --> R
  P --> V: Llega la hora pedida sin resolución
  E --> V
  A --> [*]: Entrada esperada = hora autorizada
  AO --> [*]: Entrada esperada = hora autorizada por el jefe
  V --> [*]: Si llega tarde hay retardo y puede justificar (UX-022)
```

- Si no cumple la anticipación mínima, UX-032 ofrece "Enviar aviso de retardo" o "Enviar como extemporánea" (si la política lo permite) (RF-INC-005 CA2).
- El jefe resuelve desde la push (abre UX-052), la bandeja (UX-051) o el correo (enlace que exige sesión). Rechazar exige comentario.
- Si se aprueba después de que llegó, el retardo se anula con historial y el trabajador ve "Tu retardo del jueves quedó cubierto por el permiso" (RF-INC-007 CA2).
- **Salida anticipada y permiso por horas** siguen el mismo diagrama con UX-032 en sus variantes (RF-INC-008/009).

### F-07 · Vacaciones (RF-VAC-003, -005..008, -011)

```mermaid
flowchart TD
  A["UX-033 Ve saldo, periodos y calendario"] --> B["UX-034 Elige fechas"]
  B --> C{"Validaciones: saldo o adelanto, anticipación, máximo, traslape propio"}
  C -- Error --> B
  C -- OK --> D{"¿Límite de ausencias del equipo?"}
  D -- "Bloquea" --> B
  D -- "Advierte o no aplica" --> E["Pendiente · saldo 'por aprobar'"]
  E --> F["Jefe UX-052 con calendario del equipo y saldo"]
  F -- Aprueba --> G["Programado · ausencias por día · sin recordatorios ni faltas"]
  F -- "Contrapropone fechas" --> H["Trabajador acepta o rechaza en UX-038"]
  H -- Acepta --> G
  H -- Rechaza --> R["Rechazada"]
  F -- "Rechaza con comentario" --> R
  G --> I{"Cancelación antes de iniciar"}
  I -- "Faltan > N días" --> J["Cancelada automática · saldo reintegrado"]
  I -- "Faltan ≤ N días" --> K["Solicitud de cancelación al jefe"]
  G --> L["Regreso anticipado: lo pide el trabajador o la empresa con aceptación del trabajador"]
```

- El traslape se muestra **sin nombres**: "2 personas de tu equipo estarán fuera esos días" (RF-VAC-005).
- El aviso del art. 81 aparece en UX-033 y como notificación: "Tienes 2 días del periodo 2025 que debes programar antes del 15/09" (RF-VAC-011).
- Si la empresa cancela vacaciones aprobadas, el trabajador debe aceptarlo en UX-038 (RF-VAC-008).

### F-08 · Ausencia o incapacidad con adjunto (RF-INC-011, RF-AUS-002..004, RF-AUS-008)

```mermaid
flowchart TD
  A["UX-035 'No voy a ir hoy' (aviso de inasistencia, se encola sin red)"] --> B["Jefe notificado · día 'avisado, pendiente de clasificar'"]
  B --> C["Trabajador sube incapacidad: folio, ramo, fechas, foto del certificado"]
  C --> D["Pendiente de validación de RH (UX-073)"]
  D -- "RH valida" --> E["Días = incapacidad · sin recordatorios ni faltas · aviso ligado"]
  D -- "Folio duplicado o ilegible" --> F["RH rechaza con comentario · trabajador corrige y vuelve a enviar"]
  B --> G["Sin resolver al cierre → aparece en 'pendientes de clasificar' (UX-073, UX-074)"]
  H["UX-035 Permiso con o sin pago"] --> I["Ruta jefe + RH (UX-052) · bolsa de días validada"] --> J["Ausencia con o sin goce, exportable"]
```

- El jefe nunca ve el tipo de incapacidad ni el documento: ve "Ausente" y "Documento adjunto (visible para RH)" (RF-AUS-008 CA2, PRV-028).

### F-09 · Horas extra: autorización previa y ratificación (RF-HEX-001..005, RF-HEX-008)

```mermaid
flowchart TD
  A1["Jefe asigna en UX-054 (uno o varios trabajadores)"] --> V
  A2["Trabajador solicita en UX-036"] --> J1["Jefe resuelve en UX-052"] --> V
  V{"¿Excede límites legales o internos?"} -- No --> OK["Autorizada · salida esperada actualizada · aviso al trabajador"]
  V -- Sí --> W["Advertencia con detalle · justificación + 2.º nivel (o bloqueo según política)"] --> OK
  M["Trabajador menor de 18"] --> BL["Bloqueado con referencia al art. 178"]
  D["Jornada cerrada con excedente > umbral sin autorización"] --> U["Overtime Unauthorized · el tiempo sigue registrado"]
  U --> R["Jefe en UX-054 'Por ratificar': total, parcial con motivo o no ratificar con comentario"]
  R --> T["Trabajador ve el resultado en UX-036 y puede comentar"]
```

### F-10 · Corrección propuesta por RH o jefe → aceptar o rechazar → "en disputa" (RF-COR-001..003, RF-COR-005, D14)

```mermaid
stateDiagram-v2
  state "Esperando al trabajador (PendingEmployee)" as PE
  state "Aceptada (Accepted)" as AC
  state "No aceptada (Rejected)" as RJ
  state "Sin respuesta (NoResponse)" as NR
  state "Aplicada sin acuerdo · en disputa (EmployerResolved)" as ER
  state "Retirada (Withdrawn)" as WD
  [*] --> PE: RH o jefe propone con motivo (UX-055, UX-071, UX-072)
  PE --> AC: Trabajador acepta en UX-023 (cambia el valor vigente)
  PE --> RJ: Trabajador rechaza con comentario y opcional otra hora
  PE --> NR: Vence el plazo (recordatorios 3 y 1 días antes)
  RJ --> WD: RH retira
  NR --> WD: RH retira
  RJ --> PE: RH hace nueva propuesta (p. ej., con la hora del trabajador)
  NR --> PE: RH hace nueva propuesta
  RJ --> ER: RH aplica sin acuerdo con justificación y evidencia
  NR --> ER: RH aplica sin acuerdo con justificación y evidencia
  AC --> [*]
  ER --> [*]: Marcado en disputa en reportes, nómina y exportación · se notifica al trabajador
  WD --> [*]
```

- **No hay aceptación tácita** (D14, S-04). El original nunca se borra: todas las vistas muestran "19:00 (corregido; original 18:00)".
- El trabajador ve la corrección en disputa en UX-021 y UX-023 con la justificación de RH y puede descargar su constancia.
- **Correcciones masivas** (RF-COR-006): UX-072 crea una corrección individual por trabajador; cada una sigue este diagrama; RH ve el avance del lote.

### F-11 · Corrección solicitada por el trabajador (RF-COR-004, RF-COR-008, RF-MAR-010)

```mermaid
flowchart TD
  A["Notificación 'No registraste tu salida' o día en UX-021"] --> B["UX-022 ¿Qué pasó? · tipo, hora, motivo, evidencia"]
  B --> C{"¿Dentro de la ventana del trabajador (30 días por defecto)?"}
  C -- No --> C1["'Ya pasó el plazo para pedir cambios desde la app. Habla con RH.'"]
  C -- Sí --> P{"¿El periodo ya se cerró?"}
  P -- No --> D["En aprobación (jefe o RH según ruta)"]
  P -- Sí --> DX["Marcada extemporánea · la aprueba RH (RN-166)"] --> D
  D -- "Aprueba sin cambios" --> E["Aceptada (origen: trabajador) · cambia el valor vigente"]
  D -- "Aprueba con otro valor" --> F["Vuelve al trabajador como corrección propuesta (UX-023, F-10)"]
  D -- "Rechaza con comentario" --> G["Rechazada · el trabajador ve el comentario"]
```

### F-12 · Resumen semanal y su confirmación (RF-COR-009, D21, D29, D37, NRM-016)

```mermaid
sequenceDiagram
  participant S as Sistema
  actor T as Trabajador
  actor R as RH / jefe
  S->>S: Cierra la semana (lunes a domingo por defecto)
  S-->>T: Dentro de las 24 h tras el cierre de la semana, en su ventana laboral: notificación genérica "Tu resumen semanal está listo"
  T->>S: UX-024 revisa totales y días
  alt Está de acuerdo
    T->>S: "Sí, estoy de acuerdo" con evidencia (usuario, hora confiable, dispositivo, IP, hash del resumen)
  else Objeta
    T->>S: Marca días y motivo
    S->>R: Crea UN solo caso para RH con los días objetados (D29) · resumen "Objetado"
    R->>T: Propone correcciones ligadas al caso (F-10) que el trabajador acepta o rechaza
  end
  S-->>T: Recordatorios antes de vencer los 5 días naturales
  S->>S: Al vencer sin respuesta queda "sin respuesta" (nunca aceptado por omisión)
```

- Periodicidad **semanal**, activada por defecto y desactivable por empresa en UX-096 (D21, D37). Se genera dentro de las 24 h posteriores al cierre de la semana laboral; el trabajador tiene **5 días naturales** desde la entrega para responder (los vencimientos dentro de su desconexión se extienden, RN-150). Una objeción crea **un solo caso** para RH (D29). **No bloquea** la nómina. (`SUPUESTO-UX-07` resuelto por D37.)

### F-13 · Viajero registrando una comisión (RF-MOD-004, RF-MOD-005, RF-MOD-009, RF-VER-003)

```mermaid
flowchart TD
  A["UX-037 Registrar viaje: fechas, destinos, zona sugerida, 'usar hora local' activado"] --> B{"¿La política exige aprobación?"}
  B -- Sí --> C["Jefe resuelve en UX-052"]
  B -- "No (informativo)" --> D
  C -- Aprueba --> D["Viaje vigente · UX-010 muestra 'De viaje: Culiacán · hora local'"]
  D --> E["Marca con ubicación libre · zona de referencia del destino · offline por horas"]
  E --> F["Sincroniza al recuperar señal (F-03) · lugar legible 'Culiacán, Sin.'"]
  E --> G["A más de X km de los destinos → señal informativa, no cambia el estado"]
  H["Viaje registrado después (≤ 7 días)"] --> I["Al aprobarse: recalcula retardos y revalida marcajes en revisión por zona"]
```

- Sin viaje registrado y marcando en otra zona, UX-012 muestra ambas horas y sugiere "¿Estás de viaje? Regístralo para que tu horario se cuente en hora local" (RF-MOD-009, PA-07).

### F-14 · Teletrabajo y desconexión (RF-MOD-006, RF-MOD-007, RF-NOT-007, NRM-050/051)

```mermaid
flowchart TD
  A["Evento que genera notificación para un trabajador"] --> B{"¿Está dentro de su jornada programada + margen?"}
  B -- Sí --> C["Se entrega"]
  B -- No --> D{"¿Es excepción crítica? (salida con jornada abierta, corrección que vence, seguridad de la cuenta)"}
  D -- Sí --> C
  D -- No --> E["Se difiere al inicio de su siguiente jornada"]
  E --> F["A quien la originó: 'Se le entregará el lun 09:00'"]
```

- El trabajador remoto marca en web o app **sin ubicación** por defecto (PRV-016); si la política activa la zona del domicilio, el jefe solo ve "fuera del domicilio declarado", sin coordenadas (RF-MOD-006 CA2).
- Si el trabajador abre la app fuera de su horario, UX-010 muestra: "Estás fuera de tu horario. Lo que tengas pendiente puede esperar a tu siguiente jornada." No hay chat ni mensajes directos en el producto.

### F-15 · Jefe: resumen diario, "Mi equipo hoy" y bandeja (RF-REP-001, RF-INC-012, RF-NOT-008)

```mermaid
flowchart LR
  A["Resumen diario 08:00 (push o correo, sin nombres)"] --> B["UX-050 Mi equipo hoy: presentes, retardos, avisos, sin registrar"]
  P["Push de aviso o solicitud"] --> C["UX-052 Detalle"] --> D["Aprobar / Enterado (2.º toque)"]
  B --> E["UX-051 Bandeja ordenada por fecha de efecto"] --> C
  B --> F["UX-055 Jornada de un trabajador"] --> G["Proponer corrección (F-10)"]
```

### F-16 · RH configura la empresa (RF-ADM-001..005, -009, -012, -016, RF-TUR-001..010, RF-VER-002/009/010, PRV-001)

```mermaid
flowchart TD
  A["UX-131 Registro o alta asistida (UX-120)"] --> B["UX-090 Asistente"]
  B --> C["Acepta contrato de encargo (DPA) · sin él no se puede invitar (PRV-001)"]
  C --> D["UX-091 Razón social: RFC, registros patronales"]
  D --> E["UX-092 Centros: domicilio, zona horaria, geocerca en mapa, rangos IP"]
  E --> F["UX-095 Horario base · festivos precargados"]
  F --> G["UX-096 Verificación por defecto y políticas"]
  G --> H["UX-079 Importar trabajadores · UX-094 jefes y rutas"]
  H --> I["UX-097 Convenio y aviso de privacidad (contacto de datos obligatorio)"]
  I --> J["UX-077 Invitar · lista 'listo para operar' al 100 %"]
  E --> K["UX-093 Emparejar kioscos del centro"]
```

### F-17 · Importación masiva de trabajadores (RF-ADM-007)

```mermaid
flowchart LR
  A["Descarga plantilla CSV"] --> B["Sube archivo"] --> C["Validación (simulación) por fila"]
  C -- "Con errores" --> D{"Decide"}
  D -- "Corregir" --> B
  D -- "Importar solo válidas" --> E
  C -- "Sin errores" --> E["Importación asíncrona e idempotente"] --> F["Resultado: altas, actualizaciones, sin cambios"] --> G["Invitar a los nuevos"]
```

### F-18 · Cierre de periodo (RF-INT-001, RF-INT-002, RF-COR-008)

```mermaid
flowchart TD
  A["UX-074 Elige razón social y periodo"] --> B["Lista de pendientes con enlaces (solicitudes, en revisión, faltas preliminares, incompletas, avisos, horas extra sin ratificar)"]
  B --> C{"¿Cerrar con pendientes?"}
  C -- "Resolver primero" --> B
  C -- "Sí (si la política lo permite)" --> D["Cierra · pendientes se exportan como 'pendiente'"]
  D --> E["Exporta a nómina con layout · vista previa y validación de claves"]
  D --> F["Cambios posteriores = ajustes extemporáneos en el siguiente periodo"]
  D --> G["Reabrir: rol autorizado + motivo"]
```

### F-19 · Reportes y exportación para la autoridad (RF-REP-002/011/012, RF-AUT-001..006)

```mermaid
sequenceDiagram
  actor R as RH / Auditor
  participant W as Web
  participant S as API
  actor I as Inspector o abogado
  R->>W: UX-075 Alcance, periodo, plantilla, motivo y referencia
  W->>S: Solicita generación asíncrona
  S-->>R: Notificación "Tu exportación está lista" (UX-113)
  R->>W: Descarga ZIP: PDF, CSV/JSON, manifiesto firmado, folio y código
  R->>I: Entrega el paquete
  I->>W: UX-132 Captura el folio o sube el manifiesto (hash calculado en su navegador)
  W-->>I: "Auténtico — generado el 03/02/2027 por Empresa X" o "No coincide"
```

### F-20 · Ejercicio de derechos ARCO (PRV-018..021, LFPDPPP arts. 22–31)

```mermaid
flowchart TD
  A["Trabajador en UX-043 'Ejercer mis derechos'"] --> C
  B["Correo del titular a soporte de Jornada"] --> B1["Se reenvía al responsable ≤ 3 días hábiles (PRV-021)"] --> C
  C["UX-099 Bandeja ARCO: folio y temporizador de 20 días"] --> D["Verificación de identidad"]
  D --> E["El sistema propone procedencia (art. 25: obligación legal → bloqueo, no borrado)"]
  E --> F["Respuesta documentada · ampliación una vez con motivo"]
  F --> G["Efectividad ≤ 15 días · el trabajador ve el estado en UX-043"]
  H["Rectificación de un registro de jornada"] --> I["Se tramita como corrección (F-10 / F-11), nunca como edición (PRV-019)"]
```

---

## 5. Especificación de pantallas

### 5.0 Índice

| ID | Pantalla | App | Rol | Ola | RF principales |
|---|---|---|---|---|---|
| UX-001 | Activación: código y verificación | M | Trabajador | O1 | ADM-008 |
| UX-002 | Aviso de privacidad | M, WT, K | Trabajador | O1 | ADM-014 |
| UX-003 | Convenio de registro de jornada | M, WT | Trabajador | O1 | ADM-013 |
| UX-004 | Permisos con explicación previa | M | Trabajador | O1 | VER-001 |
| UX-005 | Foto de evidencia: aviso y alternativa | M | Trabajador | O1 (variante biométrica F2) | VER-006/007/008 |
| UX-006 | Listo y vinculación de dispositivo | M | Trabajador | O1 | VER-013 |
| UX-010 ★ | Inicio / Marcar | M, WT | Trabajador | O1 | MAR-001..005, -016 |
| UX-011 | Captura de evidencia (QR y foto) | M | Trabajador | O1 | VER-004, VER-008 |
| UX-012 ★ | Resultado del marcaje y comprobante | M, WT | Trabajador | O1 | MAR-012, VER-011 |
| UX-013 | Pendientes de enviar | M | Trabajador | O1 | MAR-006/007 |
| UX-020 ★ | Historial | M, WT | Trabajador | O1 | MAR-013 |
| UX-021 | Detalle de jornada | M, WT | Trabajador | O1 | MAR-013, COR-007 |
| UX-022 | ¿Qué pasó este día? Corregir o justificar | M, WT | Trabajador | O1 (justificar O2) | COR-004, INC-010, AUS-007 |
| UX-023 ★ | Corrección propuesta: aceptar o rechazar | M, WT | Trabajador | O1 | COR-003, COR-005 |
| UX-024 ★ | Resumen semanal | M, WT | Trabajador | O1 | COR-009 |
| UX-030 | Solicitudes | M, WT | Trabajador | O2 | INC-012 |
| UX-031 ★ | Aviso de retardo | M, WT | Trabajador | O2 | INC-003/004 |
| UX-032 ★ | Permiso de horario (llegar tarde, salir antes, por horas) | M, WT | Trabajador | O2 | INC-005, -008, -009 |
| UX-033 ★ | Vacaciones: saldo y calendario | M, WT | Trabajador | O3 | VAC-003 |
| UX-034 | Solicitar vacaciones | M, WT | Trabajador | O3 | VAC-005, VAC-007 |
| UX-035 | Ausencias: aviso, incapacidad, permisos | M, WT | Trabajador | O2/O3 | INC-011, AUS-002..004 |
| UX-036 | Horas extra (trabajador) | M, WT | Trabajador | O3 | HEX-001..003 |
| UX-037 | Viaje o cambio de lugar de trabajo | M, WT | Trabajador | O2 | MOD-003, MOD-004 |
| UX-038 | Detalle de solicitud | M, WT | Trabajador | O2 | INC-012 |
| UX-040 | Notificaciones y preferencias | M, WT, W | Todos | O2 | NOT-002, NOT-004 |
| UX-041 | Más: perfil, horario y ayuda | M, WT | Trabajador | O1 | MOD-002, PLT-007 |
| UX-042 | Mis documentos | M, WT | Trabajador | O1 | MAR-014, VAC-010 |
| UX-043 | Privacidad y mis datos | M, WT | Trabajador | O1 | ADM-014, PRV-017/018 |
| UX-050 | Mi equipo hoy | M, W | Jefe | O2 | REP-001 |
| UX-051 ★ | Bandeja de aprobaciones | M, W | Jefe, RH | O2 | INC-012, ADM-010 |
| UX-052 | Resolver solicitud o aviso | M, W | Jefe, RH | O2 | INC-006, VAC-006 |
| UX-053 | Calendario del equipo | M, W | Jefe, RH | O3 | VAC-007, MOD-002 |
| UX-054 | Horas extra del equipo | M, W | Jefe | O3 | HEX-001..005 |
| UX-055 | Jornada de un trabajador (vista jefe/RH) | M, W | Jefe, RH, Auditor | O1 | COR-002, COR-007 |
| UX-060 | Kiosco: emparejamiento y mantenimiento | K | DeviceAdmin | O1 | ADM-016 |
| UX-061 ★ | Kiosco: espera con QR rotativo | K | — | O1 | VER-004 |
| UX-062 | Kiosco: identificación | K | Trabajador | O1 | VER-005 |
| UX-063 | Kiosco: confirmar, acción y foto | K | Trabajador | O1 | MAR-015 |
| UX-064 | Kiosco: resultado | K | Trabajador | O1 | MAR-015 |
| UX-070 ★ | Tablero de RH | W | RH, Admin | O1 (completo O4) | REP-001, REP-010 |
| UX-071 ★ | Revisión de marcajes | W | RH, jefe revisor | O1 | VER-014 |
| UX-072 | Correcciones y disputas | W | RH | O1 | COR-002, -005, -006 |
| UX-073 | Pendientes de clasificar | W | RH | O2/O3 | INC-011, AUS-002, AUS-006 |
| UX-074 | Cierre de periodo y exportación a nómina | W | RH, Payroll | O4 | INT-001..003 |
| UX-075 | Exportación para la autoridad | W | RH, Admin, Auditor | O1 | AUT-001..006 |
| UX-076 | Bitácora de auditoría y de exportaciones | W | Admin, Auditor | O1 | ADM-017, AUT-005 |
| UX-077 | Trabajadores y activación | W | RH | O1 | ADM-006, ADM-008 |
| UX-078 | Ficha del trabajador | W | RH | O1 | ADM-006, -015, MOD-001 |
| UX-079 | Importación masiva | W | RH | O1 | ADM-007 |
| UX-080 | Vacaciones (RH) | W | RH | O3 | VAC-004, -009, -010, -012 |
| UX-090 | Asistente de alta de empresa | W | Admin | O1 | ADM-001 |
| UX-091 | Razones sociales | W | Admin | O1 | ADM-002 |
| UX-092 | Centros, geocercas e IP | W | Admin | O1 | ADM-003, ADM-004, VER-009 |
| UX-093 | Kioscos | W | Admin, DeviceAdmin | O1 | ADM-016 |
| UX-094 | Estructura y rutas de aprobación | W | Admin | O1 (rutas O2) | ADM-005, -009, -010 |
| UX-095 | Horarios, turnos y festivos | W | Admin, RH | O2 | TUR-001..013 |
| UX-096 | Políticas, grupos y catálogos | W | Admin | O1 (completo O2/O3) | ADM-012, VER-010, INC-001, AUS-001 |
| UX-097 | Convenio y aviso de privacidad | W | Admin | O1 | ADM-013, ADM-014 |
| UX-098 | Roles, usuarios y acceso asistido | W | Admin | O1 | ADM-011, PLT-007 |
| UX-099 | Privacidad: ARCO y retención | W | Admin, RH | O1 | ADM-018, PRV-018..025 |
| UX-100 | Suscripción y uso | W | Admin | O5 | PLT-002..005 |
| UX-110 | Tablero de periodo | W | Jefe, RH, Admin | O4 | REP-002 |
| UX-111 | Visor de reportes | W | Jefe, RH, Payroll, Auditor | O1 (básicos) / O4 | REP-003..012 |
| UX-112 | Mapa de marcajes | W | Jefe, RH | O4 | REP-014 |
| UX-113 | Centro de descargas | W | Todos los de web | O1 | REP-012, AUT-005 |
| UX-120 | Consola de plataforma | SA | PlatformAdmin | O1 (autoservicio O5) | PLT-001..007 |
| UX-121 | Catálogo normativo y plantillas | SA | PlatformAdmin | O1 | PLT-008, AUT-006 |
| UX-130 | Inicio de sesión | P (M, W) | Todos | O1 | ADM-008, SEC |
| UX-131 | Registro de empresa (prueba) | P | Prospecto | O5 | PLT-001 |
| UX-132 | Verificador de autenticidad | P | Público | O1 | AUT-004 |

★ = incluye wireframe ASCII. **Total: 70 pantallas.**

**Leyenda de los wireframes** (el icono real es el de §2.3; en el ASCII se usa texto entre corchetes): `[v]` válido · `[?]` en revisión · `[!]` atención o incompleta · `(i)` información · `( )`/`(o)` opción de radio · `[ ]`/`[x]` casilla · `[Texto]` botón o chip · `[reloj]`, `[palma]`, `[doc]`, `[clip]` = icono del concepto · `->]` entrada · `>` navega.

**Formato de cada ficha:** App y rol · Ola · RF · Propósito · Contenido (de arriba a abajo) · Acciones · Validaciones · Estados (solo lo distinto de `E-std`, §2.5) · Microcopy · Accesibilidad · Notas de implementación.

### 5.1 App móvil y portal web del trabajador

#### UX-001 · Activación: código y verificación
- **App/rol:** `[M]` · Trabajador · **Ola:** O1 · **RF:** RF-ADM-008, RF-VER-013, RF-PLT-003
- **Propósito:** identificar al trabajador invitado y verificar que controla su correo o celular.
- **Contenido:** 1) logotipo de la empresa (del tenant) y "Paso 1 de 5"; 2) título "Activa tu cuenta"; 3) si llegó por enlace, el código ya viene lleno; si no, campo "Código de invitación" (8 caracteres, mayúsculas, sin 0/O ni 1/I) con botón "Escanear código impreso" (cámara); 4) tras validar: "Te enviamos un código a l***@correo.com" o "al celular terminado en 4821" y campo OTP de 6 dígitos; 5) "Reenviar código" (habilitado a los 60 s, con cuenta regresiva); 6) enlace "¿No es tu correo o celular? Habla con RH".
- **Acciones:** Continuar → valida código → envía OTP → valida OTP → UX-002.
- **Validaciones:** código existente, no usado y con vigencia de 7 días; OTP de 6 dígitos con 5 intentos (después, espera de 5 min); trabajador con relación laboral vigente.
- **Estados:** código vencido: "Este código ya venció. Pide uno nuevo a RH." · ya activado: "Esta cuenta ya está activa. Inicia sesión." → UX-130 · sin conexión: "Necesitas conexión para activar tu cuenta."
- **Microcopy:** "Escribe el código que te dio RH o que llegó en tu mensaje." · "Código incorrecto. Te quedan 3 intentos."
- **A11y:** campo OTP con `textContentType="oneTimeCode"` / `autoComplete="sms-otp"`; se permite pegar (WCAG 3.3.8); cada error se anuncia.
- **Notas:** el flujo usa el proveedor de identidad propio (D16) con OIDC + PKCE; el OTP vive en la página alojada (UX-130) estilizada con los mismos tokens. Enlace universal `https://…/activar/{código}` que abre la app si está instalada o la tienda si no.

#### UX-002 · Aviso de privacidad
- **App/rol:** `[M]`, `[WT]`, `[K]` (versión reducida) · Trabajador · **Ola:** O1 · **RF:** RF-ADM-014, PRV-004, PRV-005, PRV-007, PRV-036
- **Propósito:** mostrar el aviso simplificado **antes de cualquier captura** y registrar que se mostró.
- **Contenido:** 1) "Paso 2 de 5" (o etiqueta "Versión nueva" si es actualización); 2) título "Cómo usamos tus datos"; 3) resumen en viñetas con iconos, generado de la configuración: quién es el responsable (razón social y domicilio), qué datos se registran por método habilitado ("Al registrar tu entrada y salida: hora y tipo · ubicación solo en ese momento, sin seguimiento · foto de evidencia que se borra a los {N} días", con {N} = retención configurada, 90 por defecto, D27), para qué (cumplir el art. 132 fr. XXXIV LFT, nómina, incidencias), dónde se guardan (en México; las notificaciones viajan por servicios fuera de México sin tu nombre ni detalles, D22, D26), cómo ejercer tus derechos (contacto de datos, PRV-036); 4) enlace "Leer aviso completo" (abre el integral, descargable en PDF); 5) versión y fecha.
- **Acciones:** "Entendido" (registra `PrivacyNoticeShown{version}`) → UX-003.
- **Validaciones:** no hay casilla de aceptación (el marcaje no se basa en consentimiento, 08 S-04); el botón se habilita al mostrar la pantalla completa (no exige desplazarse hasta el final).
- **Estados:** sin conexión en primer uso: se usa la versión incluida en la configuración descargada; si no existe, "Necesitas conexión para continuar".
- **Microcopy:** "Tu empresa es responsable de tus datos. Jornada solo los guarda por encargo de tu empresa." · "Nunca rastreamos tu ubicación durante el día."
- **A11y:** viñetas como lista semántica; enlaces descriptivos ("Leer aviso de privacidad completo").
- **Notas:** el texto viene de `PrivacyNotice` versionado por razón social (UX-097); se guarda el hash de la versión mostrada.

#### UX-003 · Convenio de registro de jornada
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O1 · **RF:** RF-ADM-013, PRV-034, NRM-014/015, D15
- **Propósito:** obtener la aceptación individual del convenio con evidencia, sin bloquear el marcaje si no acepta.
- **Contenido:** 1) "Paso 3 de 5"; 2) título "Convenio de registro de jornada" y subtítulo "El acuerdo sobre cómo se registra tu jornada"; 3) tarjeta "En resumen" (5 puntos generados de la plantilla: cómo registras según tu modalidad, qué datos se toman, cómo se corrigen errores y que siempre te preguntaremos, que puedes consultar y descargar tu registro cuando quieras, que confirmarás tu semana); 4) `LegalDocumentViewer` con el texto completo, versión, fecha y botón "Descargar PDF"; 5) botones de igual tamaño: "Acepto el convenio" (primario) y "Ahora no" (secundario, con borde).
- **Acciones:** Acepto → reautenticación si la política la exige (biometría del celular o PIN de la app) → registra `AgreementAcceptance` (usuario, hora confiable, dispositivo, IP, hash) → confirmación "Aceptaste el convenio v3 el 13/11/2026 10:21" → UX-004. Ahora no → UX-004 y estado "sin convenio aceptado".
- **Validaciones:** "Acepto" solo se habilita después de desplazarse hasta el final del documento o abrir el PDF (`requireScrollToEnd`); se acepta la versión exacta mostrada.
- **Estados:** sin conexión: "Para aceptar necesitas conexión. Puedes hacerlo después desde Mis documentos." (se puede continuar). Versión nueva: encabezado "Tu empresa actualizó el convenio" + enlace "Ver qué cambió".
- **Microcopy:** "Si no lo aceptas, puedes seguir registrando tu jornada. Tu empresa verá que está pendiente." · "Puedes descargar lo que aceptaste cuando quieras en Mis documentos."
- **A11y:** el estado del botón deshabilitado explica por qué: "Lee el convenio hasta el final para poder aceptarlo".
- **Notas:** el texto lo publica RH en UX-097; el PDF de lo aceptado queda en UX-042. Recordatorio cada 3 días laborales mientras siga pendiente (respeta desconexión).

#### UX-004 · Permisos con explicación previa
- **App/rol:** `[M]` · Trabajador · **Ola:** O1 · **RF:** RF-VER-001, RF-MAR-011, PRV-006, PRV-014, PRV-016
- **Propósito:** explicar cada permiso del sistema operativo antes de pedirlo, solo si la regla lo necesita.
- **Contenido:** `PrePermissionSheet` en secuencia (una tarjeta por permiso): icono grande, título, 2–3 líneas de propósito, qué **no** hacemos, botón "Permitir" (abre el diálogo del SO) y enlace "Ahora no". Textos:
  - **Ubicación:** "Usamos tu ubicación solo en el momento en que registras, para confirmar que estás en la zona de tu centro. No te seguimos durante el día." → solicita "mientras se usa la app" (nunca "siempre").
  - **Cámara:** "La usamos para escanear el código QR de la entrada y, si tu empresa lo pide, para una foto de evidencia al registrar."
  - **Notificaciones:** "Te avisaremos si olvidas registrar y cuando respondan tus solicitudes. Fuera de tu horario no te molestaremos."
- **Acciones:** Permitir → diálogo del SO → siguiente tarjeta. Ahora no → siguiente tarjeta (se volverá a pedir en contexto al marcar).
- **Validaciones:** si el SO concede ubicación aproximada (iOS 14+/Android 12+), mostrar "Para validar tu registro necesitamos tu ubicación precisa" con botón "Cambiar a precisa"; si no la cambia, se registra con `ApproximateLocationOnly` (nunca bloqueo silencioso).
- **Estados:** **variante "permiso denegado al marcar"** (se abre desde UX-010): "Tu ubicación está desactivada para Jornada. Actívala en Configuración o usa otro método." + botones "Abrir configuración" y, si la regla tiene alternativa, "Usar código QR" / "Usar foto" (RF-VER-001 CA3). Denegado para siempre → solo "Abrir configuración".
- **A11y:** la tarjeta se anuncia completa antes del diálogo del SO.
- **Notas:** `expo-location` `requestForegroundPermissionsAsync` únicamente; el build no declara permisos de segundo plano (PRV-014, verificado en CI).

#### UX-005 · Foto de evidencia: aviso y alternativa
- **App/rol:** `[M]` · Trabajador · **Ola:** O1; variante biométrica `F2` · **RF:** RF-VER-008 (MVP), RF-VER-006/007 (F2 por D11), PRV-009, PRV-008..013 (F2), D27
- **Propósito:** informar que se tomará una foto como evidencia (MVP, sin reconocimiento facial) y ofrecer cómo pedir otro método.
- **Contenido (MVP):** 1) ilustración de cámara; 2) título "Foto al registrar"; 3) "Tu empresa pide una foto cada vez que registras. **Es solo evidencia: no usamos reconocimiento facial.** Solo la verá RH si hay dudas sobre un registro. Se borra a los {N} días." ({N} = retención configurada por la empresa, **90 por defecto**, rango 30–180, D27; si hay una disputa o retención por litigio se conserva mientras dure); 4) botón "Entendido"; 5) enlace "Prefiero no tomarme fotos" → formulario corto **sin justificación obligatoria** (campo de comentario opcional) que crea una solicitud a RH para asignar otro método (D27).
- **Contenido (F2, verificación facial 1:1):** consentimiento expreso **separado** (PRV-008): finalidad única, qué se captura, qué no se hace (identificar entre varias personas, inferir emociones, edad o salud), proveedor y región, retención, cómo revocar; casilla no premarcada "Doy mi consentimiento expreso…"; dos botones de **igual peso visual**: "Acepto" y "Prefiero un método alternativo" (RF-VER-006 CA1); reautenticación con OTP; PDF descargable. Menores de 18: la opción no aparece (PRV-012).
- **Acciones:** Entendido → UX-006. Solicitud de alternativa → confirmación "Enviamos tu solicitud a RH. Mientras tanto, registra como siempre."
- **Estados:** sin conexión: la solicitud de alternativa se guarda como borrador.
- **A11y:** la frase "no usamos reconocimiento facial" en negritas también para lector (énfasis semántico).
- **Notas:** en MVP no se invoca ningún servicio de rostro (RF-VER-008 CA2). La pantalla F2 se implementa en Fase 2 (D11; ADR-007 define el proveedor).

#### UX-006 · Listo y vinculación de dispositivo
- **App/rol:** `[M]` · Trabajador · **Ola:** O1 · **RF:** RF-VER-013, SEC (clave de dispositivo)
- **Propósito:** cerrar la activación vinculando el celular y ofrecer desbloqueo rápido.
- **Contenido:** 1) "Paso 5 de 5"; 2) check grande "¡Listo, Lupita!"; 3) "Este celular quedó vinculado a tu cuenta. Solo puedes registrar desde aquí."; 4) interruptor "Abrir Jornada con tu huella o rostro del celular" ("Tu huella nunca sale del celular"); 5) tarjeta "Tu horario de hoy: 09:00–18:00"; 6) botón "Ir a registrar" → UX-010.
- **Variante cambio de dispositivo:** "Ya tienes otro celular vinculado (Moto G 2022, desde 03/2026). Si continúas, ese se desvinculará." → "Continuar" → según política: "Listo" o "Tu cambio de celular espera la aprobación de RH. Mientras tanto puedes registrar; tus registros quedarán en revisión." 
- **Estados:** error al generar la clave segura (dispositivo sin hardware seguro): continuar con clave de software y señal `WeakKeyStorage` (Low, 06 §3.6.1; sin mensaje alarmante al trabajador).
- **Notas:** clave no exportable en Keystore/Secure Enclave creada aquí (módulo nativo, dev build de Expo, 08 S-07).

#### UX-010 ★ · Inicio / Marcar
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O1 · **RF:** RF-MAR-001..005, RF-MAR-008/009, RF-MAR-016, RF-VER-010, RF-MOD-005, RF-MOD-009, RF-ADM-013 CA2
- **Propósito:** ver en un vistazo el estado de la jornada y registrar con un toque.
- **Contenido (arriba → abajo):**
  1. Encabezado: "Hola, Lupita", `SyncIndicator` (nube: "Al día" / "↑ 2 pendientes" / tachada sin conexión) y campana con contador (UX-040).
  2. Un solo banner, por prioridad: sin conexión → acción requerida (corrección pendiente UX-023, resumen semanal UX-024, faltante "No registraste tu salida de ayer") → convenio pendiente (UX-003) → contexto del día ("De viaje: Tijuana · hora local", "Hoy trabajas desde casa", "Estás fuera de tu horario…").
  3. Tarjeta de estado: icono + estado grande ("Fuera de jornada" / "Trabajando desde 08:57" / "En comida desde 14:00") + tiempo transcurrido ("3 h 12 min") + horario del día ("Turno 09:00–18:00 · Comida 14:00–15:00"; "Hoy es tu día de descanso"; "Estás de vacaciones hasta el 14/11"). Con `TimeWithZone` si la zona difiere.
  4. `PunchButton` principal con la siguiente acción válida ("Registrar entrada" / "Registrar salida") y pista del método ("Con tu ubicación", "Escanea el QR de la entrada", "Con foto").
  5. Botones secundarios solo si la política exige marcar pausas: "Iniciar comida" / "Terminar comida".
  6. Accesos rápidos (cuadrícula 2×2, icono + texto, se ocultan los que no apliquen): "Voy a llegar tarde" (solo antes de la primera entrada de un día laboral), "No voy a ir hoy", "Pedir permiso", "Mis vacaciones".
  7. Último registro: "Entrada 08:57 · Válido · Folio J-7K3P-9Q2D" → UX-012 (modo comprobante).
- **Acciones:** tocar el botón principal → F-02. Tocar el indicador de sincronización → UX-013.
- **Validaciones:** solo se muestran acciones válidas de la secuencia (RF-MAR-004); mismo tipo en < 60 s → no se crea y se muestra "Ya registraste tu entrada a las 08:57" (RF-MAR-005); salida con pausa abierta → diálogo "Terminar comida y registrar salida" (RF-MAR-002 CA2); la regla no permite este canal → el botón se sustituye por "En tu centro se registra en el kiosco de la entrada" (RF-VER-010 CA1, RF-MAR-016 CA2).
- **Estados:** carga: el estado se calcula de la base local (instantáneo); "Actualizando…" discreto. Error del servidor: datos locales + "No pudimos actualizar. Datos del 13/11 08:55." Sin conexión: banner y el botón sigue activo. Sin permiso de ubicación: el botón sigue activo; al tocar, UX-004 variante. Cuenta inactiva: tarjeta roja "Tu cuenta no está activa. Habla con RH." sin botón.
- **Microcopy:** "Registrar entrada" · "Registrar salida" · "Iniciar comida" · "Terminar comida" · "Obteniendo tu ubicación… (puede tardar unos segundos)" · "Sin conexión. Puedes registrar: lo enviaremos cuando tengas señal."
- **A11y:** botón principal con `accessibilityLabel="Registrar entrada"` y `accessibilityHint="Tu turno empieza a las 9:00. Se tomará tu ubicación."`; el cambio de estado se anuncia (`announceForAccessibility`); el tiempo transcurrido no se anuncia cada minuto (solo al enfocar).
- **Notas:** fuente de verdad local (SQLite cifrado: cola + última foto del servidor); regla efectiva y geocercas del día en caché, refrescadas al abrir y al volver a primer plano; contador actualizado cada 30 s con reloj monotónico (batería); al tocar el botón se inicia la lectura de GPS de inmediato en paralelo. En `[WT]` sin cola offline: si no hay red, el botón se deshabilita con "Sin conexión. Usa la app para registrar sin internet."

```
┌──────────────────────────────────────┐
│ Hola, Lupita   [nube ok] [campana 2] │
├──────────────────────────────────────┤
│ [!] Tienes 1 corrección por revisar >│
├──────────────────────────────────────┤
│  ( ) Fuera de jornada                │
│  Turno de hoy  09:00 – 18:00         │
│  Comida        14:00 – 15:00         │
├──────────────────────────────────────┤
│ ┌──────────────────────────────────┐ │
│ │  ->]  REGISTRAR ENTRADA          │ │
│ │       Con tu ubicación           │ │
│ └──────────────────────────────────┘ │
│                                      │
│ ┌───────────────┐ ┌───────────────┐  │
│ │ [reloj] Voy a │ │ [x] No voy a  │  │
│ │ llegar tarde  │ │ ir hoy        │  │
│ └───────────────┘ └───────────────┘  │
│ ┌───────────────┐ ┌───────────────┐  │
│ │ [doc] Pedir   │ │ [palma] Mis   │  │
│ │ permiso       │ │ vacaciones    │  │
│ └───────────────┘ └───────────────┘  │
│ Último: Salida ayer 18:04 [v] Válido │
├──────────────────────────────────────┤
│ [Inicio] Historial Solicitudes  Más  │
└──────────────────────────────────────┘
```

#### UX-011 · Captura de evidencia (QR y foto)
- **App/rol:** `[M]` · Trabajador · **Ola:** O1 · **RF:** RF-VER-004, RF-VER-008, RF-VER-011, PRV-006
- **Propósito:** leer el QR rotativo del kiosco y/o tomar la foto de evidencia con el menor esfuerzo.
- **Contenido (QR):** cámara trasera a pantalla completa, marco cuadrado al centro, texto "Apunta al código de la pantalla de la entrada", botón linterna, botón "Cancelar". Lectura automática (sin botón de captura); vibración corta al leer.
- **Contenido (foto):** cámara frontal, guía ovalada, texto "Mira a la cámara", botón "Tomar foto" de 72 dp; vista previa de 1 s con "Repetir" y "Usar foto"; nota fija "Solo evidencia · sin reconocimiento facial · se borra en {N} días" ({N} = retención configurada, 90 por defecto, D27).
- **Acciones:** al leer el QR o confirmar la foto → continúa F-02 (validación) → UX-012.
- **Validaciones:** QR con formato del producto (si no: "Este código no es de Jornada"); foto solo desde la cámara de la app (sin galería); detección de rostro presente en el dispositivo: sin rostro → "No vemos tu cara. Acércate y busca buena luz."; tras 2 intentos se acepta con `SelfieQualityLow`.
- **Estados:** sin lectura en 20 s: "¿No lee? Acércate, limpia la cámara o sube el brillo." + "Usar otro método" (si la regla tiene alternativa). Cámara denegada: UX-004 variante cámara. Sin conexión: funciona igual (validación diferida).
- **A11y:** al leer el QR se anuncia "Código leído"; la cuenta regresiva de la foto también es audible.
- **Notas:** `expo-camera` con `barcodeScannerSettings={{ barcodeTypes: ['qr'] }}`; foto redimensionada a 480 px de ancho, JPEG calidad 0.6 (≤ 150 KB, RNF-019) y cifrada antes de guardarse; la detección de rostro en el dispositivo requiere módulo nativo (dev build); si no está disponible en el modelo, se omite y se marca `SelfieQualityLow` solo si la imagen es muy oscura.

#### UX-012 ★ · Resultado del marcaje y comprobante
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O1 · **RF:** RF-MAR-012, RF-MAR-002, RF-MAR-005, RF-VER-011, RF-INC-008 CA2, RF-MOD-009 CA1
- **Propósito:** confirmar sin ambigüedad qué se registró y en qué estado, y servir como comprobante consultable.
- **Contenido:** 1) icono y color del estado a todo lo ancho; 2) título por estado (ver tabla); 3) hora grande (`TimeWithZone`) y fecha; 4) `ReceiptCard`: tipo, lugar ("Dentro de la zona de Tienda Centro" / "Culiacán, Sin." / "Desde la web, red de la oficina"), métodos, estado, folio, huella de 8 caracteres; 5) solo en salida: resumen del día (bruto, pausas, neto, "posible tiempo extra: 25 min (informativo)"); 6) acciones contextuales; 7) botón "Listo".

| Estado | Título | Texto de apoyo | Acciones extra |
|---|---|---|---|
| Válido | "Entrada registrada" | — | — |
| En revisión | "Entrada registrada — en revisión" | Motivo en lenguaje claro ("No pudimos confirmar que estabas en la zona de tu centro: estabas a 250 m.") + "Cuenta para tu jornada mientras se revisa. No tienes que hacer nada." | "Agregar comentario" |
| Pendiente de envío | "Guardada en tu celular" | "Se enviará cuando tengas señal. Este es tu comprobante provisional." | "Ver pendientes" (UX-013) |
| No se registró (solo con política Bloquear) | "No pudimos registrar tu entrada" | Motivo + "Tu intento quedó guardado." | "Reintentar" · método alternativo |
| Duplicado | "Ya registraste tu entrada a las 08:57" | — | "Ver comprobante" |

- **Acciones:** salida antes de hora sin permiso → tarjeta "Saliste 60 min antes de tu horario" con "Agregar motivo" y "Pedir permiso" (UX-032). Zona distinta sin viaje → "¿Estás de viaje? Regístralo" (UX-037). "Compartir comprobante" (imagen sin coordenadas). Auto-regreso a UX-010 a los 5 s solo en estado Válido y si no hay lector de pantalla activo.
- **Estados:** modo comprobante (abierto desde historial): sin auto-regreso, muestra el historial de estados del marcaje (p. ej., "En revisión → Válido, validado por RH el 14/11").
- **Microcopy:** ver tabla. Comentario: "Explica lo que pasó (opcional, máx. 280 caracteres)".
- **A11y:** el título se anuncia al aparecer; el estado nunca depende del color (icono + palabra).
- **Notas:** "Agregar comentario" crea una nota ligada al marcaje, sin modificarlo (`SUPUESTO-UX-05`). El folio se busca en UX-071/UX-055 (RF-MAR-012 CA1). Háptica de éxito en Válido; háptica de advertencia en En revisión.

```
┌──────────────────────────────────────┐
│░░░░░░░░ [?]  EN REVISIÓN ░░░░░░░░░░░░│
│ Entrada registrada — en revisión     │
│                                      │
│            08:57                     │
│      jueves 13 de noviembre          │
├──────────────────────────────────────┤
│ No pudimos confirmar que estabas en  │
│ la zona de tu centro (a 250 m).      │
│ Cuenta para tu jornada mientras se   │
│ revisa. No tienes que hacer nada.    │
├──────────────────────────────────────┤
│ Tipo     Entrada                     │
│ Lugar    Fuera de la zona · 250 m    │
│ Método   Ubicación                   │
│ Folio    J-7K3P-9Q2D   Huella 4F9A2C1│
├──────────────────────────────────────┤
│ [ Agregar comentario ]               │
│ ┌──────────────────────────────────┐ │
│ │              LISTO               │ │
│ └──────────────────────────────────┘ │
└──────────────────────────────────────┘
```

#### UX-013 · Pendientes de enviar
- **App/rol:** `[M]` (hoja inferior) · Trabajador · **Ola:** O1 · **RF:** RF-MAR-006, RF-MAR-007, RF-INC-003 CA3, RNF-008
- **Propósito:** dar certeza de que lo guardado sin señal está a salvo y saldrá.
- **Contenido:** 1) título "Por enviar (3)"; 2) lista: icono de tipo, "Entrada · 08:57 · guardada sin señal", estado ("Esperando señal" / "Enviando…" / "Enviada"); incluye avisos de retardo/inasistencia encolados; 3) nota "Tus registros están seguros en este celular. No desinstales la app ni cierres sesión hasta que se envíen."; 4) botón "Enviar ahora".
- **Acciones:** Enviar ahora → fuerza sincronización (deshabilitado sin red, con texto "Sin señal").
- **Validaciones:** si el más antiguo supera 2/3 de la ventana offline de la empresa (72 h por defecto, hasta 7 días, D25): aviso ámbar generado de la configuración, p. ej., "Llevas 2 días sin enviar. Conéctate a una red; después de 3 días tus registros quedarán en revisión."
- **Estados:** vacío: "Todo enviado. Última sincronización: hoy 08:58." Error de envío con reintento automático: "Reintentaremos en 1 min".
- **A11y:** cada fila se lee como "Entrada de las 8:57, esperando señal".
- **Notas:** envío FIFO idempotente por `ClientPunchId`; el estado "Enviada" solo tras confirmación del servidor.

#### UX-020 ★ · Historial
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O1 · **RF:** RF-MAR-013, RF-MAR-010, PRV-017, NRM-008
- **Propósito:** revisar jornadas por día, semana y mes y detectar errores.
- **Contenido:** 1) selector segmentado "Semana | Mes" (día = detalle UX-021); 2) navegador "‹ 10–16 nov 2026 ›"; 3) resumen del periodo: trabajado vs. programado ("38 h 10 min de 46 h"), retardos (n, avisados), tiempo extra registrado, faltas, días en revisión; 4) **semana:** una fila por día con nombre y fecha, "08:57 – 18:04", total, y badges (Retardo 11 min · avisado, En revisión, Corregido, En disputa, Incompleta, Vacaciones, Descanso, Festivo); 5) **mes:** calendario con icono por día y leyenda; 6) botón "Descargar mi registro (PDF)" → UX-042.
- **Acciones:** tocar un día → UX-021. Deslizar o flechas para cambiar de periodo.
- **Validaciones:** navegación hasta el inicio de la relación laboral (dentro de la retención).
- **Estados:** sin conexión: últimos 31 días con "Actualizado al 12/11 18:05"; más atrás: "Necesitas conexión para ver fechas anteriores." Vacío (semana sin registros): "No hay registros esta semana."
- **A11y:** cada fila: "Lunes 10 de noviembre. Entrada 8:57, salida 18:04. 9 horas 7 minutos. Retardo de 11 minutos, avisado."; el calendario mensual tiene vista de lista alternativa.
- **Notas:** `FlashList`; caché de 31 días (RF-MAR-013 CA2); los marcajes pendientes de envío aparecen con su badge.

```
┌──────────────────────────────────────┐
│ Historial              [Semana| Mes] │
│   ‹  10 – 16 nov 2026  ›             │
├──────────────────────────────────────┤
│ 38 h 10 min de 46 h programadas      │
│ Retardos 1 (avisado) · Extra 25 min  │
├──────────────────────────────────────┤
│ Lun 10  08:57–18:04   9:07           │
│         [reloj] Retardo 11 min avis. │
│ Mar 11  08:50–18:00   9:10  [v]      │
│ Mié 12  08:55– ––:––        [!]      │
│         [!] Incompleta: falta salida │
│ Jue 13  08:57– …            [?]      │
│         [?] En revisión              │
│ Vie 14  [palma] Vacaciones           │
│ Sáb 15  Descanso                     │
│ Dom 16  Descanso                     │
├──────────────────────────────────────┤
│ [ Descargar mi registro (PDF) ]      │
├──────────────────────────────────────┤
│  Inicio [Historial] Solicitudes  Más │
└──────────────────────────────────────┘
```

#### UX-021 · Detalle de jornada
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O1 · **RF:** RF-MAR-013, RF-COR-001, RF-COR-007, RF-MAR-008/009, PRV-017
- **Propósito:** mostrar todo lo registrado en un día, con su evidencia y su historial de cambios.
- **Contenido:** 1) fecha de la jornada (si cruza medianoche: "Jornada del lun 10 · 22:00 a 06:00 del mar 11"); 2) estado del día y totales (bruto, pausas, neto, tipo diurna/nocturna/mixta, tiempo extra); 3) `WorkdayTimeline`: cada marcaje con hora, tipo, método, lugar, estado y folio; tramos si es jornada partida; correcciones con "Original: 18:00 (tachado) → Vigente: 19:00 · Aceptada por ti el 14/11" o "Aplicada sin tu acuerdo · en disputa" con la justificación de RH; 4) incidencias del día (retardo avisado, justificación y su estado, permiso aplicado); 5) "Lo que se registró de ti": ubicación capturada (texto "19.43260, -99.13320 · precisión 20 m"; botón "Abrir en mapas" que avisa que abrirá una app externa), foto vigente (miniatura, "se borra el 11/01/2027"); 6) "Ver historial de cambios" (todos los eventos con actor y hora); 7) botón "¿Algo está mal?" → UX-022.
- **Acciones:** ver comprobante (UX-012), historial, corregir/justificar.
- **Validaciones:** "¿Algo está mal?" deshabilitado fuera de la ventana de corrección o con periodo cerrado, con texto "Ya pasó el plazo para pedir cambios desde la app. Habla con RH." (RF-COR-008 CA2).
- **Estados:** sin conexión: disponible si está en los 31 días en caché (sin foto).
- **A11y:** los valores tachados se leen como "Original 18:00, reemplazado por 19:00".
- **Notas:** la foto se pide al servidor bajo demanda (no en caché).

#### UX-022 · ¿Qué pasó este día? Corregir o justificar
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O1 (corrección), O2 (justificación de retardo/salida), O3 (justificación de falta) · **RF:** RF-COR-004, RF-COR-008, RF-MAR-010, RF-INC-010, RF-AUS-007, RF-AUS-008
- **Propósito:** un solo punto de entrada, en lenguaje simple, para pedir correcciones y justificar incidencias.
- **Contenido:** paso 1, tarjetas de opción con icono: "Olvidé registrar mi entrada, salida o comida" · "Registré una hora equivocada" · "Hay un registro que no hice" · "Quiero justificar mi retardo / salida temprano / falta" (solo si existe la incidencia). Paso 2, formulario según la opción: tipo de registro (si falta), hora propuesta (selector de 24 h), motivo (catálogo: "Se me olvidó", "No tenía señal", "Falló la app", "Falló el kiosco", "Otro") y comentario (obligatorio con "Otro", máx. 500), `AttachmentPicker` (obligatorio si el tipo de justificación lo exige). Paso 3, revisión: "Registrado: — · Pides: Salida 18:05" y "Lo revisará: Mariana (tu jefa)".
- **Acciones:** "Enviar solicitud" → confirmación "Enviada. Te avisaremos cuando la revisen." → UX-038.
- **Validaciones:** hora dentro de la jornada lógica (no futura, no antes de la entrada si es salida, sin romper la secuencia); ventana de corrección (por defecto 30 días) y de justificación (3 días hábiles, antes del cierre); periodo cerrado → "Ese periodo ya se cerró. Habla con RH."; adjunto ≤ 10 MB, máx. 5.
- **Estados:** sin conexión: guarda borrador, "Enviar" deshabilitado con "Necesitas conexión".
- **A11y:** las tarjetas de opción son un grupo de radio con etiqueta "¿Qué pasó?".
- **Notas:** abre prellenado desde la notificación de faltante (RF-MAR-010 CA1) o desde una objeción del resumen semanal (UX-024).

#### UX-023 ★ · Corrección propuesta: aceptar o rechazar
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O1 · **RF:** RF-COR-002 CA1, RF-COR-003, RF-COR-005, RF-COR-001, D14
- **Propósito:** que el trabajador decida, informado, sobre cada cambio que la empresa propone a su registro.
- **Contenido:** 1) título "RH propone un cambio en tu registro" (o "Tu jefa propone…"); 2) fecha de la jornada; 3) comparación en dos columnas: "Registrado" vs. "Propuesto" (p. ej., "Salida: sin registro" → "Salida: 18:00"); 4) motivo, autor y fecha; evidencia adjunta si existe; 5) plazo con icono: "Responde antes del lun 17/11 (quedan 4 días)"; 6) explicación fija: "Si aceptas, este será tu registro oficial. Si no aceptas, se queda como estaba y RH verá tu respuesta. El registro original nunca se borra."; 7) dos botones del mismo tamaño: "Acepto el cambio" y "No acepto".
- **Acciones:** Acepto → reautenticación si la política la exige → confirmación "Aceptaste el cambio · 13/11 10:22 · Folio C-4M8Q". No acepto → hoja con comentario obligatorio (mín. 10 caracteres) y opcional "¿Cuál es la hora correcta?" (contrapropuesta) → "Enviaste tu respuesta a RH."
- **Validaciones:** una corrección a la vez (no existe "aceptar todas"); si hay varias, se muestran en secuencia con "1 de 3".
- **Estados:** vencida (`NoResponse`): "El plazo terminó sin tu respuesta. RH puede aplicar el cambio, pero quedará marcado como no aceptado por ti." · aplicada sin acuerdo: tarjeta morada "RH aplicó este cambio sin tu acuerdo. Queda marcado como en disputa." + justificación de RH + "Descargar constancia" · retirada: "RH retiró esta propuesta. Tu registro no cambió." · sin conexión: se puede leer; responder requiere conexión.
- **Microcopy:** ver arriba. Recordatorios: "Tienes un cambio por revisar. Vence mañana."
- **A11y:** la comparación se lee "Registrado: salida sin registro. Propuesto: salida 18:00."; los botones tienen el mismo peso visual y orden fijo (Acepto primero).
- **Notas:** se guarda evidencia (usuario, hora confiable, dispositivo, IP, hash del contenido aceptado, RF-COR-003); el hash cubre exactamente lo mostrado.

```
┌──────────────────────────────────────┐
│ ‹  Cambio propuesto                  │
├──────────────────────────────────────┤
│ RH propone un cambio en tu registro  │
│ Miércoles 12 de noviembre            │
│ ┌─────────────────┬────────────────┐ │
│ │ REGISTRADO      │ PROPUESTO      │ │
│ │ Salida          │ Salida         │ │
│ │ sin registro    │ 18:00          │ │
│ └─────────────────┴────────────────┘ │
│ Motivo: el kiosco falló de 17:55 a   │
│ 18:20. Propuso: Paty R. (RH), 13/11  │
│ [clip] Bitácora del kiosco           │
│ [plazo] Responde antes del lun 17/11 │
├──────────────────────────────────────┤
│ Si aceptas, este será tu registro    │
│ oficial. Si no, se queda como estaba │
│ y RH verá tu respuesta. El original  │
│ nunca se borra.                      │
├──────────────────────────────────────┤
│ ┌───────────────┐ ┌───────────────┐  │
│ │ ACEPTO EL     │ │  NO ACEPTO    │  │
│ │ CAMBIO        │ │               │  │
│ └───────────────┘ └───────────────┘  │
└──────────────────────────────────────┘
```

#### UX-024 ★ · Resumen semanal
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O1 · **RF:** RF-COR-009, D21, D29, D37, NRM-016
- **Propósito:** que el trabajador confirme u objete su registro de la semana (refuerzo del "registro acordado").
- **Contenido:** 1) título "Tu semana del 2 al 8 de noviembre"; 2) totales: trabajado vs. programado, tiempo extra registrado, retardos, faltas, ausencias; 3) lista compacta por día (entrada–salida, total, badges; la pausa imputada con su rótulo, RN-026); 4) avisos: "Incluye 1 registro en revisión" / "Incluye 1 cambio en disputa"; 5) pregunta "¿Estás de acuerdo con este registro?"; 6) botones de igual tamaño: "Sí, estoy de acuerdo" y "No, quiero objetar"; 7) plazo (5 días naturales desde la entrega, D37): "Responde antes del sáb 14/11. Si no respondes, quedará 'sin respuesta': nunca lo damos por aceptado."
- **Acciones:** De acuerdo → confirmación con folio. Objetar → hoja: casillas por día + motivo por día (texto, mín. 10 caracteres) → "Enviar objeción" → se crea **un solo caso** para RH con todos los días objetados (D29; visible en UX-038 como "Objeción en revisión por RH") y el resumen queda "Objetado". RH lo resuelve con correcciones que llegan a UX-023 para aceptar o rechazar.
- **Validaciones:** objeción con al menos un día marcado; la confirmación usa la versión exacta mostrada (hash).
- **Estados:** si cambió algo de la semana después de generarlo (p. ej., se aceptó una corrección), el resumen se regenera y se muestra "Actualizamos tu resumen el 12/11 porque se aceptó un cambio". Sin conexión: se puede ver; responder requiere conexión. Vencido: solo lectura con "Sin respuesta".
- **A11y:** totales como lista de pares etiqueta-valor; los botones con texto completo.
- **Notas:** generado dentro de las 24 h posteriores al cierre de la semana y entregado en la ventana laboral (respeta desconexión); periodicidad semanal fija, activable o desactivable en UX-096 (D21, D37).

```
┌──────────────────────────────────────┐
│ ‹  Tu semana del 2 al 8 de nov       │
├──────────────────────────────────────┤
│ Trabajado     46 h 10 min            │
│ Programado    46 h                   │
│ Tiempo extra  10 min                 │
│ Retardos      1 (avisado)   Faltas 0 │
├──────────────────────────────────────┤
│ Lun 2   08:58–18:02  9:04            │
│ Mar 3   09:11–18:05  8:54  avisado   │
│ Mié 4   08:55–18:00  9:05            │
│ Jue 5   08:57–18:10  9:13  [?]       │
│ Vie 6   08:50–17:44  8:54            │
│ (i) Incluye 1 registro en revisión   │
├──────────────────────────────────────┤
│ ¿Estás de acuerdo con este registro? │
│ ┌───────────────┐ ┌───────────────┐  │
│ │ SÍ, ESTOY DE  │ │ NO, QUIERO    │  │
│ │ ACUERDO       │ │ OBJETAR       │  │
│ └───────────────┘ └───────────────┘  │
│ Responde antes del sáb 14/11. Si no  │
│ respondes quedará "sin respuesta".   │
└──────────────────────────────────────┘
```

#### UX-030 · Solicitudes
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O2 · **RF:** RF-INC-012, RF-INC-001 (tipos visibles)
- **Propósito:** punto único para crear y seguir solicitudes y avisos.
- **Contenido:** 1) "Nueva" en cuadrícula de mosaicos (icono + texto, 2 columnas; solo los tipos habilitados por política y plan): Voy a llegar tarde · Permiso para llegar tarde · Salir antes · Permiso por horas · No voy a ir hoy · Vacaciones · Incapacidad o permiso · Horas extra · Viaje o comisión · Trabajar desde otro lugar · Corregir mi registro; 2) "Mis solicitudes" con filtros "Pendientes | Resueltas"; cada fila: icono del tipo, título ("Permiso para llegar tarde"), fecha de efecto ("jue 14 nov, 11:00"), `StatusBadge`.
- **Acciones:** mosaico → formulario (UX-031…UX-037, UX-022); fila → UX-038.
- **Estados:** vacío: "No tienes solicitudes. Cuando envíes una, aquí verás su estado." Sin conexión: los mosaicos de avisos siguen activos (se encolan); los demás abren con borrador y aviso de conexión.
- **A11y:** mosaicos como botones con etiqueta completa ("Pedir permiso para llegar tarde").
- **Notas:** "Corregir mi registro" abre un selector de día y luego UX-022.

#### UX-031 ★ · Aviso de retardo
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O2 · **RF:** RF-INC-003, RF-INC-004, RF-NOT-001, D-4
- **Propósito:** avisar al jefe en segundos que llegará tarde, con hora estimada y motivo, sin pedir permiso.
- **Contenido:** 1) título "Voy a llegar tarde"; 2) "Tu entrada de hoy: 09:00"; 3) "¿A qué hora crees llegar?" con chips rápidos "09:15", "09:30", "09:45", "10:00" (calculados desde el inicio del turno) y "Otra hora" (selector); 4) "¿Por qué?" chips con icono: Tráfico, Transporte, Salud, Familiar, Otro; 5) comentario opcional (máx. 280); 6) nota: "Le avisaremos a Mariana (tu jefa). Es solo un aviso: tu retardo se registrará como avisado."; 7) botón "Enviar aviso".
- **Acciones:** enviar → estado "Enviado 08:40" en la misma pantalla con "Cambiar hora estimada"; cuando el jefe responde: "Enterado por Mariana, 08:42" y su comentario si lo hay. Al registrar la entrada el aviso se liga y muestra "Llegaste 09:41 (+11 min sobre lo estimado)".
- **Validaciones:** hora estimada posterior a la hora actual y anterior al fin del turno; solo para el día de hoy (para otro día, el formulario sugiere "¿Es para otro día? Pide un permiso para llegar tarde" → UX-032); oculto si ya registró su entrada; motivo obligatorio. Si la política fija un límite informativo: "Llevas 3 avisos este mes" (no bloquea).
- **Estados:** sin conexión: "Sin señal: enviaremos tu aviso en cuanto puedas. Guardamos la hora en que lo hiciste (08:40)." Sin jefe asignado: "Tu aviso llegará a RH." Día sin turno: "Hoy no tienes horario programado."
- **A11y:** chips como grupo de radio con etiqueta; la hora seleccionada se anuncia.
- **Notas:** se encola offline (RNF-007) con su hora real; envía notificación al jefe y al delegado (§7, N-01).

```
┌──────────────────────────────────────┐
│ ‹  Voy a llegar tarde                │
├──────────────────────────────────────┤
│ Tu entrada de hoy: 09:00             │
│                                      │
│ ¿A qué hora crees llegar?            │
│ [09:15] [(09:30)] [09:45] [10:00]    │
│ [ Otra hora ]                        │
│                                      │
│ ¿Por qué?                            │
│ [Tráfico] [(Transporte)] [Salud]     │
│ [Familiar] [Otro]                    │
│                                      │
│ Comentario (opcional)                │
│ ┌──────────────────────────────────┐ │
│ │ El metro va detenido             │ │
│ └──────────────────────────────────┘ │
│ (i) Le avisaremos a Mariana (tu      │
│ jefa). Es solo un aviso: tu retardo  │
│ se registrará como avisado.          │
│ ┌──────────────────────────────────┐ │
│ │          ENVIAR AVISO            │ │
│ └──────────────────────────────────┘ │
└──────────────────────────────────────┘
```

#### UX-032 ★ · Permiso de horario (llegar tarde, salir antes, por horas)
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O2 · **RF:** RF-INC-005, RF-INC-007, RF-INC-008, RF-INC-009, RF-INC-001 CA1, RF-AUS-004 CA2
- **Propósito:** pedir con anticipación un cambio de horario de un día (o serie) que, si se aprueba, evita el retardo o la salida anticipada.
- **Contenido:** 1) selector segmentado "Llegar tarde | Salir antes | Por horas"; 2) fecha (calendario; marca descansos y festivos) + interruptor "Repetir" (cada semana el mismo día, número de semanas 1–12, con vista previa de fechas); 3) hora solicitada según tipo ("Llegaré a las…", "Saldré a las…", "De… a…"); 4) tipo de permiso (catálogo de la empresa; cada opción indica "Con pago" o "Sin pago" y si requiere documento); 5) motivo (catálogo) + comentario; 6) `AttachmentPicker` (si el tipo lo exige, se marca "(obligatorio)"); 7) resumen: "Tu turno: 09:00 · Pides llegar: 11:00 · 2 h de permiso sin pago · Lo revisará: Mariana"; 8) si es sin pago: casilla "Entiendo que este tiempo no se paga"; 9) botón "Enviar solicitud".
- **Acciones:** enviar → UX-038 en Pendiente.
- **Validaciones:** anticipación mínima (por defecto, antes del inicio del turno; puede ser 24 h): si no se cumple, error en línea "Este permiso se pide con 24 h de anticipación" con botones "Mejor enviar aviso de retardo" (→ UX-031) y, si la política lo permite, "Enviar como extemporánea"; hora dentro del turno (llegada < fin; salida > inicio; "de" < "a"); adjunto obligatorio por tipo (RF-INC-001 CA1); casilla de "sin pago" marcada; sin traslape con otra solicitud aprobada.
- **Estados:** sin conexión: borrador. Resultado con contrapropuesta: en UX-038 "Aprobado hasta las 10:00 (pediste 11:00)".
- **A11y:** el resumen se actualiza en una región `aria-live="polite"`.
- **Notas:** una serie crea una solicitud por fecha agrupadas (el jefe puede aprobarlas juntas, UX-052).

```
┌──────────────────────────────────────┐
│ ‹  Pedir permiso                     │
│ [(Llegar tarde)| Salir antes |Horas] │
├──────────────────────────────────────┤
│ Fecha            jue 14/11/2026   ▾  │
│ Repetir cada semana            [ ]   │
│ Llegaré a las              11:00  ▾  │
│ Tipo de permiso                      │
│ ( ) Cita médica IMSS · con pago ·    │
│     requiere comprobante             │
│ (o) Asunto personal · sin pago       │
│ Motivo           Trámite personal ▾  │
│ Comentario (opcional) [            ] │
│ Adjuntar (opcional)  [ + Agregar ]   │
├──────────────────────────────────────┤
│ Tu turno 09:00 · Pides llegar 11:00  │
│ 2 h de permiso sin pago              │
│ Lo revisará: Mariana                 │
│ [x] Entiendo que este tiempo no se   │
│     paga                             │
│ ┌──────────────────────────────────┐ │
│ │        ENVIAR SOLICITUD          │ │
│ └──────────────────────────────────┘ │
└──────────────────────────────────────┘
```

#### UX-033 ★ · Vacaciones: saldo y calendario
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O3 · **RF:** RF-VAC-002, RF-VAC-003, RF-VAC-004 CA2, RF-VAC-011, RF-VAC-010 (enlace)
- **Propósito:** saber cuántos días tiene, cuáles vencen y qué tiene programado.
- **Contenido:** 1) número grande "14 días disponibles"; 2) chips: "Programados 3", "Por aprobar 2", "Próximo aniversario 15/03/2027: +20 días"; 3) alerta (si aplica): "Tienes 2 días del periodo 2025 que debes programar antes del 15/09/2026"; 4) lista por periodo: "Periodo 2025 (año 3): 16 generados · 14 tomados · 2 disponibles" — orden del más antiguo al más nuevo con nota "Se usan primero los días más antiguos"; 5) calendario mensual con tus días aprobados (relleno), pendientes (contorno), festivos y descansos; 6) "Movimientos" (ajustes con motivo y autor: "+2 días · ajuste por saldo inicial · Paty R. · 05/01"); 7) botón "Solicitar vacaciones" → UX-034; 8) enlace "Mis constancias de vacaciones" → UX-042.
- **Estados:** vacío (menos de un año de antigüedad sin adelanto): "Tus primeros 12 días se generan el 15/03/2027." Sin conexión: saldo en caché con fecha.
- **A11y:** calendario con alternativa en lista ("Tus próximos días: 10 al 14 de noviembre, aprobados").
- **Notas:** los cálculos vienen del servidor (03); la app no calcula saldos.

```
┌──────────────────────────────────────┐
│ ‹  Mis vacaciones                    │
├──────────────────────────────────────┤
│        14 días disponibles           │
│ [Programados 3] [Por aprobar 2]      │
│ Próximo aniversario 15/03: +20 días  │
├──────────────────────────────────────┤
│ (!) 2 días del periodo 2025 deben    │
│ programarse antes del 15/09/2026     │
├──────────────────────────────────────┤
│ Periodo 2025 · 2 disponibles         │
│ Periodo 2026 · 12 disponibles        │
├──────────────────────────────────────┤
│        noviembre 2026                │
│  L  M  M  J  V  S  D                 │
│                    1  2              │
│  3  4  5  6  7  8  9                 │
│ [10][11]12*[13][14] 15 16            │
│  * festivo   [ ] aprobado            │
├──────────────────────────────────────┤
│ ┌──────────────────────────────────┐ │
│ │      SOLICITAR VACACIONES        │ │
│ └──────────────────────────────────┘ │
└──────────────────────────────────────┘
```

#### UX-034 · Solicitar vacaciones
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O3 · **RF:** RF-VAC-005, RF-VAC-007 CA1, RF-VAC-001 (reglas), NRM-038/039
- **Propósito:** elegir fechas y saber al instante cuántos días se descuentan y si hay conflicto.
- **Contenido:** 1) calendario de rango (toca inicio y fin) con interruptor "Días sueltos"; los días que no cuentan (descanso, festivo) se muestran atenuados con leyenda; 2) resumen vivo: "Del lun 10 al vie 14 de nov · 4 días hábiles (el 12 es festivo) · Te quedarían 10"; 3) aviso de equipo sin nombres: "2 personas de tu equipo estarán fuera esos días"; si se alcanza el límite: "Se alcanzaría el límite de ausencias de tu equipo" (advertencia o error según política); 4) recordatorio legal cuando aplique: "La ley te da derecho a disfrutar al menos 12 días seguidos de tu periodo"; 5) comentario opcional; 6) "Enviar solicitud".
- **Validaciones:** saldo suficiente o adelanto permitido (si no: "No tienes saldo suficiente. Disponibles: 3 días."), anticipación mínima, máximo de días por solicitud, sin traslape con otras ausencias o solicitudes propias, límite de equipo (bloquea o advierte).
- **Estados:** sin conexión: borrador (el cálculo requiere servidor; se muestra "Conéctate para calcular los días").
- **A11y:** selección de fechas también con campos "Desde" y "Hasta" (alternativa al calendario táctil).
- **Notas:** el cálculo de días se pide al servidor (`/vacation-requests/preview`) en cada cambio, con antirrebote de 300 ms.

#### UX-035 · Ausencias: aviso de inasistencia, incapacidad y permisos
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O2 (aviso), O3 (incapacidad y permisos) · **RF:** RF-INC-011, RF-AUS-002, RF-AUS-003, RF-AUS-004, RF-AUS-005, RF-AUS-008, PRV-028
- **Propósito:** avisar que no irá y documentar la causa con el menor esfuerzo.
- **Contenido:** paso 1, opciones: "No voy a ir hoy (aviso a mi jefe)" · "Tengo incapacidad del IMSS" · "Permiso con pago" · "Permiso sin pago" · "Licencia (paternidad, lactancia, otra)". Paso 2 según opción:
  - **Aviso:** fecha(s) (por defecto hoy), motivo (Enfermedad, Familiar, Otro), comentario. Nota: "Después podrás subir tu incapacidad o justificante."
  - **Incapacidad:** folio (validado con el formato configurado; error de duplicado del servidor: "Este folio ya está registrado"), ramo (Enfermedad general, Riesgo de trabajo, Maternidad), tipo (Inicial, Subsecuente, Recaída; si es subsecuente, elegir la inicial), fecha de inicio, días autorizados, **foto del certificado** (obligatoria, cámara con recorte). Nota fija: "Solo RH verá este documento. No escribas diagnósticos."
  - **Permiso con/sin pago:** tipo (catálogo; muestra la bolsa: "Te quedan 1 de 3 días personales este año"), fechas u horas, motivo, adjunto si el tipo lo exige; sin pago: casilla "Entiendo que estos días no se pagan".
  - **Licencia:** tipo y fechas; se envía a RH para registro (RF-AUS-005 la captura RH).
- **Acciones:** enviar → UX-038 (incapacidad: "Pendiente de validación de RH").
- **Validaciones:** máximos por tipo ("Este permiso es de máximo 3 días"), bolsa agotada (no se puede enviar), adjunto obligatorio, archivos ≤ 10 MB, máximo 5.
- **Estados:** sin conexión: solo el aviso se encola; los demás quedan como borrador.
- **A11y:** la nota de privacidad se asocia al campo de foto (`aria-describedby`).
- **Notas:** no existe campo de diagnóstico (PRV-028); los adjuntos se cifran y solo RH los abre.

#### UX-036 · Horas extra (trabajador)
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O3 · **RF:** RF-HEX-001, RF-HEX-002, RF-HEX-003, RF-HEX-008, P-3
- **Propósito:** ver horas extra asignadas, pedirlas y conocer cuáles se autorizaron o ratificaron.
- **Contenido:** pestañas: **Asignadas** (tarjeta "Mariana te asignó 2 h extra el jue 14, 18:00–20:00 · Motivo: inventario" con "Aceptar" / "No puedo" si la política pide aceptación); **Pedir** (fecha, de–a, motivo; indicador "Esta semana llevas 3 h de 9 h extra permitidas"); **Mis horas extra** (lista por semana con estado: Autorizada, Por ratificar, Ratificada 60 de 80 min, No ratificada). Nota fija: "Todo el tiempo que trabajas queda registrado, aunque no esté autorizado."
- **Validaciones:** fecha no pasada para pedir; "de" < "a"; "No puedo" exige motivo.
- **Estados:** menor de 18: en lugar del formulario, "Por ley no puedes trabajar horas extra (art. 178 LFT)." Vacío: "No tienes horas extra este mes."
- **Notas:** los límites mostrados vienen del servidor (parámetros vigentes, RF-HEX-004).

#### UX-037 · Viaje o cambio de lugar de trabajo
- **App/rol:** `[M]`, `[WT]` · Trabajador (también jefe/RH por el trabajador desde UX-078) · **Ola:** O2 · **RF:** RF-MOD-003, RF-MOD-004, RF-MOD-005, RF-MOD-009, Z4
- **Propósito:** registrar viajes y excepciones para que la verificación y la zona horaria sean correctas.
- **Contenido:** opción 1 **"Viaje o comisión"**: fecha y hora de salida y regreso; destinos (buscador de ciudad → estado → zona horaria sugerida editable, p. ej., "Tijuana, B.C. · hora del Noroeste"; agregar varios); interruptor "Usar la hora local del destino para mi horario" (activado, con explicación "Tu turno de 09:00 se contará como 09:00 en Tijuana"); motivo. Opción 2 **"Trabajar desde otro lugar"**: fecha(s), lugar (Casa, Oficina, Otro centro → lista), motivo. Resumen del efecto: "Durante el viaje podrás registrar desde cualquier lugar. Se guardará tu ubicación al registrar."
- **Validaciones:** regreso posterior a la salida; al menos un destino; retroactivo hasta 7 días ("Solo puedes registrar viajes de hasta 7 días atrás"); sin traslape con otro viaje.
- **Estados:** si es informativo (sin aprobación): "Registrado" de inmediato y banner en UX-010; si requiere aprobación: Pendiente (UX-038).
- **Notas:** la sugerencia de zona usa un catálogo local de municipios con zona IANA (sin servicio externo).

#### UX-038 · Detalle de solicitud
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O2 · **RF:** RF-INC-012 CA2, RF-INC-006 CA2, RF-INC-004, RF-VAC-006 CA2, RF-VAC-008, RF-NOT-006
- **Propósito:** seguir una solicitud o aviso y actuar sobre ella.
- **Contenido:** 1) tipo e icono, `StatusBadge`; 2) datos enviados; 3) línea de tiempo: "Enviada 13/11 08:40 → Escalada a Roberto (jefe de Mariana) 10:40 → Aprobada por Luis, por delegación de Mariana, 11:02"; 4) comentarios del aprobador; 5) para avisos de retardo: estimado vs. llegada real; para vacaciones: días descontados.
- **Acciones según estado:** Pendiente → "Cancelar solicitud" (confirmación). Aprobada sin iniciar → "Pedir cancelación". Contrapropuesta → "Aceptar nuevas fechas/hora" / "No acepto". Aviso → "Cambiar hora estimada". Incapacidad pendiente → "Agregar documento" (los adjuntos no se reemplazan). `NoArrival` → "Convertir en aviso de inasistencia" / "Justificar".
- **Estados:** sin conexión: lectura de caché; acciones deshabilitadas.
- **Notas:** cancelar en Pendiente notifica al aprobador (RF-INC-012 CA2).

#### UX-040 · Notificaciones y preferencias
- **App/rol:** `[M]`, `[WT]`, `[W]` · Todos · **Ola:** O2 · **RF:** RF-NOT-002, RF-NOT-004, RF-NOT-007, RF-NOT-008, RF-MAR-011
- **Propósito:** revisar lo que llegó y decidir por qué canal recibir cada cosa.
- **Contenido:** pestaña **Bandeja**: lista con no leídas en negritas, icono por tipo, texto completo (aquí sí con nombres y detalle, tras autenticación), hora relativa, filtro por tipo; acciones rápidas que abren la pantalla correspondiente ("Revisar", "Responder"); retención 90 días. Pestaña **Preferencias**: tabla evento × canal (Push, Correo) con interruptores; las obligatorias aparecen con candado y "Obligatoria por tu empresa"; recordatorios de entrada, salida y fin de comida (interruptor salvo que sean obligatorios); jefes y RH: "Recibir un resumen diario en lugar de avisos sueltos" + hora; "Horario silencioso" personal (jefes y RH, p. ej., 21:00–07:00); trabajadores: texto "Fuera de tu horario no te enviaremos avisos que no sean urgentes."
- **Acciones:** marcar todo como leído; abrir notificación (la marca leída).
- **Estados:** vacío: "No tienes notificaciones." Push desactivadas en el SO: tarjeta "Tienes las notificaciones apagadas. Actívalas para enterarte de respuestas y recordatorios." + "Abrir configuración".
- **A11y:** contador de la campana con etiqueta "3 notificaciones sin leer".
- **Notas:** no hay "aceptar todas" para correcciones (cada una abre UX-023).

#### UX-041 · Más: perfil, horario y ayuda
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O1 · **RF:** RF-MOD-001, RF-MOD-002 (ver calendario), RF-TUR-001 CA1, RF-VER-013, RF-PLT-007 CA2, RF-MAR-006 CA3
- **Propósito:** datos propios, horario, dispositivo, ayuda y salida.
- **Contenido:** 1) Mi información (nombre, número de empleado, razón social, centro, puesto, jefe directo; solo lectura con "¿Algún dato está mal? Habla con RH"); 2) Mi horario (semana con horas por día, modalidad vigente y calendario híbrido con iconos "Oficina / Casa" por día); 3) Mis documentos → UX-042; 4) Privacidad y mis datos → UX-043; 5) Notificaciones → UX-040; 6) Apariencia (Sistema / Claro / Oscuro; hora 24 h / 12 h); 7) Dispositivo vinculado (modelo, desde; "Cambiar de celular" con explicación de F-01 paso 4) y "Abrir con huella o rostro del celular"; 8) Ayuda: centro de ayuda y "Reportar un problema" (descripción + vista previa de lo que se adjunta automáticamente: "versión 1.4.0 · Android 11 · 0 pendientes · últimos errores"); 9) Acerca de; 10) Cerrar sesión.
- **Validaciones:** Cerrar sesión con pendientes → bloqueado con "Tienes 3 registros sin enviar…" (RF-MAR-006 CA3).
- **Notas:** el reporte de problemas no incluye datos personales innecesarios (RF-PLT-007).

#### UX-042 · Mis documentos
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O1 (constancias de vacaciones O3) · **RF:** RF-MAR-014, RF-VAC-010, RF-ADM-013, RF-ADM-014, PRV-017, NRM-008
- **Propósito:** consultar y descargar lo aceptado y los comprobantes de su registro.
- **Contenido:** 1) **Convenio de registro**: versión aceptada, fecha, "Descargar PDF"; si hay versión pendiente o nunca aceptó: botón "Revisar y aceptar" (UX-003); 2) **Aviso de privacidad**: versión vista y enlace; 3) **Constancias de vacaciones** (art. 81): lista por año con botón "Acusar recibo" (registra acuse con evidencia) y estado "Acusado el 16/03"; 4) **Constancia de mi registro de jornada**: rango de fechas (máx. 12 meses) → "Generar PDF" → "Te avisaremos cuando esté lista" → descarga con folio y código de verificación; 5) **Descargar mis registros (CSV)** para 12 meses (PRV-017); 6) consentimientos (F2: biométrico, con PDF y "Revocar").
- **Validaciones:** rango > 12 meses → "Elige un periodo de máximo 12 meses. Puedes generar varios."
- **Estados:** generación en curso con barra; fallo → reintentar.
- **Notas:** los PDF llevan código de verificación válido en UX-132 (RF-AUT-004).

#### UX-043 · Privacidad y mis datos
- **App/rol:** `[M]`, `[WT]` · Trabajador · **Ola:** O1 · **RF:** RF-ADM-014, PRV-017, PRV-018, PRV-019, PRV-036, RF-VER-006 CA2 (F2)
- **Propósito:** saber qué se registra, controlar permisos y ejercer derechos ARCO.
- **Contenido:** 1) **Qué registramos de ti** (según tus métodos): "Cada vez que registras: hora, tipo y forma de registro · Ubicación solo en ese momento (la ubicación exacta se borra a los 90 días; después solo queda si estabas dentro o fuera de la zona y la distancia aproximada, D34) · Foto de evidencia ({N} días, 90 por defecto, D27)"; 2) **Permisos del celular**: Ubicación ("Mientras usas la app"), Cámara, Notificaciones, cada uno con estado y "Cambiar en configuración"; 3) **Consentimientos** (F2); 4) **Tus derechos (ARCO)**: botones "Ver mis datos (acceso)", "Corregir un dato (rectificación)", "Pedir que se borren (cancelación)", "Oponerme a un uso (oposición)" → formulario: descripción, adjunto opcional; nota "Para corregir un registro de jornada usa 'Solicitar corrección' en tu historial"; 5) **Mis solicitudes ARCO** con estado y fecha límite; 6) contacto de datos de la empresa (PRV-036).
- **Validaciones:** descripción obligatoria (mín. 20 caracteres).
- **Microcopy:** "Tu empresa debe responderte en un máximo de 20 días y, si procede, aplicar el cambio en 15 días más." · "Algunos datos no se pueden borrar porque la ley obliga a tu empresa a conservarlos; en ese caso se bloquean."
- **Notas:** la solicitud llega a UX-099; la identidad se acredita con la sesión autenticada (más documento si RH lo pide).

### 5.2 Funciones de jefe (app móvil y web)

#### UX-050 · Mi equipo hoy
- **App/rol:** `[M]` (pestaña Equipo), `[W]` (inicio del jefe) · Jefe, delegado, supervisor · **Ola:** O2 · **RF:** RF-REP-001, RF-INC-004, RF-HEX-005, RF-VAC-007 CA2, RF-MOD-002 CA1
- **Propósito:** saber en tiempo real quién está, quién llegará tarde y quién falta, para reaccionar.
- **Contenido:** 1) selector de turno (si hay turnos: "Turno 22:00–06:00") y alcance (equipo directo / cadena completa, si se configuró); 2) contadores `KpiTile` que filtran la lista al tocarlos: Programados · Presentes (trabajando / en pausa) · Con retardo (avisado / sin aviso) · Avisaron que llegan tarde · Sin registrar (pasado inicio + tolerancia) · Ausentes justificados · De viaje · Remotos · En revisión · Alertas (horas extra o jornada por exceder); 3) lista de personas: iniciales, nombre, estado con icono, hora ("Entrada 08:57"), modalidad del día, y línea de aviso ("Aviso: llega 09:30 · transporte"); ordenada por urgencia (sin registrar → aviso pendiente → retardo → resto).
- **Acciones:** tocar persona → UX-055; tocar aviso → UX-052; en web, "Exportar lista" (CSV).
- **Estados:** vacío: "Hoy no hay nadie programado en tu equipo." Ausencias médicas se muestran como "Ausente" sin tipo.
- **A11y:** contadores con etiqueta completa ("Sin registrar: 3 personas"); la lista se actualiza sin mover el foco y anuncia solo cambios de "Sin registrar".
- **Notas:** actualización ≤ 60 s (consulta periódica cada 30 s con ETag o canal en tiempo real, lo decide 05); alcance aplicado en servidor (RF-REP-001 CA2).

#### UX-051 ★ · Bandeja de aprobaciones
- **App/rol:** `[M]`, `[W]` · Jefe, delegado; RH con alcance (reasignar y resolver, A-4) · **Ola:** O2 · **RF:** RF-INC-012, RF-INC-006, RF-VAC-006, RF-HEX-001/003, RF-COR-004, RF-MOD-003/004, RF-ADM-010, RF-NOT-006
- **Propósito:** resolver todas las solicitudes del equipo desde un solo lugar en ≤ 2 toques.
- **Contenido:** 1) filtros por tipo (chips con contador) y "Vencen hoy"; orden por fecha de efecto; 2) `ApprovalCard` por solicitud: iniciales y nombre, tipo con icono, dato clave ("Llegar 11:00 en vez de 09:00 · jue 14"), contexto en chips ("3 retardos en 90 días", "Saldo 14 días", "2 ausentes esas fechas", "Lleva 7.5 de 9 h extra"), urgencia ("Vence en 2 h", "Escalada a ti"), y botones "Aprobar" y "Rechazar"; "Ver más" → UX-052; 3) modo selección (solo tipos que lo admiten: permisos, vacaciones sin conflicto, horas extra; **nunca correcciones**) con "Aprobar seleccionadas (4)"; 4) enlace "Delegar mis aprobaciones" (hoja: delegado con buscador, desde–hasta, tipos, interruptor "Pasarle también las pendientes"); 5) RH: filtro de alcance («Centro actual del trabajador») y acción "Reasignar" (enlace que abre UX-052 con el formulario, porque pide motivo).
- **Acciones:** Aprobar → resuelto al instante con mensaje "Aprobada" y la tarjeta sale de la lista. Rechazar → `ConfirmWithReasonDialog` (comentario obligatorio). Acción fuera del horario del trabajador → aviso "Se le entregará a Diego el lun 09:00" (RF-MOD-007).
- **Validaciones:** nadie aprueba sus propias solicitudes (A-1: no aparecen); el delegado no ve sus propias solicitudes.
- **Estados:** vacío: "Todo al día. No tienes solicitudes pendientes." Sin conexión `[M]`: lectura en caché, botones deshabilitados con "Sin conexión".
- **A11y:** cada tarjeta es una región con encabezado (nombre + tipo); los botones incluyen el contexto en su etiqueta ("Aprobar permiso de Lupita para el jueves 14").
- **Notas:** aprobación por lote ejecuta una llamada por solicitud e informa resultados parciales ("3 aprobadas, 1 falló: ya había sido cancelada").
- **Filtro de alcance de RH (resolución técnica recomendada de PA-F2-004-61, opción (a), del asistente autorizado por Eduardo, comentario 8091189455 del PR #543):** es una presentación del MVP, local en el cliente, por el centro al que está adscrito **hoy** cada trabajador, y se etiqueta «Centro actual del trabajador», nunca «alcance autorizado» ni el centro del día de la solicitud: un traslado no cambia la ruta congelada ni quién decide. La API sigue aplicando el alcance a cada lectura y acción (07 API-Approvals). «Todo mi alcance» es el valor de inicio. El conjunto de personas de un centro se usa solo cuando todas sus páginas (y las de la bandeja) están completas; mientras falta alguna no se muestra un cero definitivo, «sin solicitudes» ni contadores como total. Si la lectura falla, se conserva el filtro sin tarjetas, con «Leer otra vez» y la elección explícita de «Todo mi alcance»; la bandeja nunca se amplía sola. Un cambio de centro, de permisos, de sesión o de tenant invalida el conjunto y la selección, sin copiar datos al log ni guardar listados persistentes. No se pide un permiso adicional solo para el filtro: quien no tiene los permisos para leer los centros y sus personas ve la bandeja autorizada normal. Un filtro por centro en servidor (opción (b)) queda para cuando la escala lo pida.

```
┌────────────────────────────────────────────────┐
│ Aprobaciones                        Delegar ›  │
│ [Todas 6] [Permisos 3] [Vacaciones 2] [HE 1]   │
├────────────────────────────────────────────────┤
│ LG  Lupita García · Permiso llegar tarde       │
│     Jue 14 nov · llegar 11:00 (turno 09:00)    │
│     [3 retardos/90 d] [sin pago]  Vence en 2 h │
│     [  APROBAR  ]  [ RECHAZAR ]   Ver más ›    │
├────────────────────────────────────────────────┤
│ DR  Diego Ruiz · Vacaciones                    │
│     22 – 26 dic · 4 días hábiles               │
│     [Saldo 14] [2 ausentes esas fechas]        │
│     [  APROBAR  ]  [ RECHAZAR ]   Ver más ›    │
├────────────────────────────────────────────────┤
│ RM  Ramiro Mtz · Corrección (olvidó salida)    │
│     Mié 12 nov · propone 18:05   Escalada a ti │
│     [  APROBAR  ]  [ RECHAZAR ]   Ver más ›    │
└────────────────────────────────────────────────┘
```

#### UX-052 · Resolver solicitud o aviso
- **App/rol:** `[M]`, `[W]` · Jefe, delegado, RH · **Ola:** O2 · **RF:** RF-INC-003 CA2, RF-INC-006, RF-VAC-006, RF-VAC-007, RF-COR-004, RF-INC-010, RF-AUS-007, RF-AUS-008 CA2, RF-HEX-003
- **Propósito:** decidir con el contexto completo.
- **Contenido:** 1) encabezado con persona, tipo y estado; 2) datos de la solicitud; 3) panel de contexto por tipo: **vacaciones** (mini calendario del equipo de esas fechas, saldo antes/después, aviso de límite de equipo); **permisos** (incidencias de la persona en 90 días); **horas extra** (acumulado semanal vs. límite, segundo nivel si excede); **corrección pedida por el trabajador** (registrado vs. propuesto, evidencia); **justificación** (adjuntos; los médicos aparecen como "Documento adjunto (visible para RH)" con candado); 4) línea de tiempo (creada, escalada); 5) acciones.
- **Acciones:** Aprobar · "Aprobar con otra hora" (permisos: selector de hora) o "Proponer otras fechas" (vacaciones: rango) · Rechazar (comentario obligatorio) · para correcciones: "Aprobar con otro valor" (vuelve al trabajador, F-11). **Variante aviso de retardo:** hora estimada, motivo, comentario, llegada real si ya se ligó; botones "Enterado" y "Comentar".
- **Validaciones:** contrapropuesta de hora dentro del turno y distinta de la pedida; rechazo sin comentario no se envía (RF-INC-006 CA1).
- **Estados:** ya resuelta por otra persona (p. ej., escalamiento): "Esta solicitud ya la resolvió Roberto a las 10:12." Cancelada: solo lectura, con la fecha y la hora de la cancelación y **sin atribuirla a nadie** mientras `resolution` no acredite al actor ("Esta solicitud se canceló el 15/01/2027 a las 21:30 y ya no espera una decisión."); nunca dice "por el trabajador" por deducción. Atribuirla requiere antes una causa explícita y autorizada en 07 API-Approvals (resolución del dueño del 19-dic-2026, PA-F2-004-42, opción (a)).
- **Notas:** desde un enlace de correo se exige sesión (RF-INC-006).
- **Reasignar (RH, A-4, RN-205; resolución técnica recomendada de PA-F2-004-60, opción (a), del asistente autorizado por Eduardo, comentario 8091189455 del PR #543):** en un paso pendiente, para quien tiene `Approval.Reassign`; en este corte la web solo pasa el paso a **RH del alcance** (`HrOfScope`), con el motivo obligatorio del catálogo, y dice que reasignar no decide. No ofrece elegir a una persona: la API conserva `SpecificUser`, pero la web no tiene una lista fiable de quién puede decidir por ese trabajador. Un selector de persona sería la opción (b), una lectura estrecha ligada al paso (07 API-Approvals), que no se adopta ahora.

#### UX-053 · Calendario del equipo
- **App/rol:** `[M]` (vista por día), `[W]` (cuadrícula) · Jefe, RH · **Ola:** O3 · **RF:** RF-VAC-007, RF-MOD-002, RF-MOD-004
- **Propósito:** planear cobertura y ver traslapes y modalidad del día.
- **Contenido:** web: cuadrícula personas × días (semana o mes) con celdas de icono + abreviatura: "Vac", "Perm", "Ausente", "Viaje", "Casa", "Desc", "Fest"; fila de totales por día con resaltado (borde grueso + icono) cuando se alcanza el límite de ausencias; filtros equipo/departamento/centro; leyenda fija. Móvil: lista por día ("Lun 10: 2 ausentes · 3 en casa").
- **Acciones:** tocar celda con solicitud → UX-052; "Exportar PDF".
- **Estados:** incapacidades y licencias aparecen como "Ausente" para jefes; RH ve el tipo (RF-VAC-007 CA2).
- **A11y:** la tabla tiene encabezados de fila y columna; alternativa de lista por persona.

#### UX-054 · Horas extra del equipo
- **App/rol:** `[M]`, `[W]` · Jefe · **Ola:** O3 · **RF:** RF-HEX-001, RF-HEX-002, RF-HEX-003, RF-HEX-004, RF-HEX-005, RF-HEX-008
- **Propósito:** autorizar antes y ratificar después, sin borrar tiempo trabajado.
- **Contenido:** pestañas: **Asignar** (seleccionar personas (multi), fecha, de–a, motivo; panel de validación con quién excede qué límite: "Juan: superaría 9 h extra en la semana (llevaría 10 h)"; si excede: justificación obligatoria y "Se enviará a segundo nivel: Roberto"); **Por ratificar** (lista: persona, fecha, minutos no autorizados; acciones "Ratificar todo", "Ratificar parte" (minutos + motivo), "No ratificar" (comentario); aviso fijo "El tiempo no ratificado sigue en el registro"); **Alertas** (80 % del límite semanal, jornada que superará la máxima en < 30 min, semana proyectada sobre el máximo).
- **Validaciones:** menores de 18 → la persona aparece deshabilitada con "No se pueden asignar horas extra a menores (art. 178)"; minutos ratificados ≤ minutos detectados; bloqueo o advertencia según política al exceder límites legales.
- **Estados:** vacío en Por ratificar: "No hay horas extra por ratificar."
- **Notas:** al autorizar, la salida esperada de cada trabajador se actualiza (RF-HEX-001 CA1).

#### UX-055 · Jornada de un trabajador (vista jefe/RH)
- **App/rol:** `[M]` (lectura y acciones básicas), `[W]` (completa) · Jefe, RH, Auditor (solo lectura) · **Ola:** O1 · **RF:** RF-COR-002, RF-COR-007, RF-VER-014, RF-MAR-012 CA1, RF-INC-010 CA2, PRV-032
- **Propósito:** entender un día o semana de una persona y corregir con su acuerdo.
- **Contenido:** 1) encabezado: persona, centro, horario efectivo, modalidad del día, estado de convenio ("Sin convenio aceptado" si aplica); 2) navegador por semana; buscador por folio; 3) `WorkdayTimeline` con evidencia por marcaje: método, resultado ("Dentro de la zona, 40 m"), señales en lenguaje claro; en web, mapa pequeño del punto (no en domicilios de teletrabajo: solo "dentro/fuera del domicilio declarado"); foto: botón "Ver foto" que avisa "Esta consulta queda registrada" antes de mostrarla (PRV-032); 4) correcciones e historial completo de versiones; 5) incidencias y solicitudes del día.
- **Acciones:** "Proponer corrección" (hoja: tipo — agregar marcaje faltante, cambiar hora, cambiar tipo, invalidar, reasignar fecha —, valor, motivo de catálogo + texto obligatorio, evidencia opcional, plazo por defecto 5 días; vista previa "Así lo verá Lupita" con el texto de UX-023) → `PendingEmployee`. Para marcajes en revisión: "Validar" / "Proponer invalidación". RH: "Justificar por el trabajador" (fuera de ventana, con motivo).
- **Validaciones:** sin permiso de corrección → el botón no aparece (RF-COR-002 CA2); motivo obligatorio; no se puede proponer sobre una corrección pendiente del mismo marcaje.
- **Estados:** periodo cerrado: la corrección se marca "ajuste extemporáneo" y solo RH puede proponerla (RF-COR-008).
- **Notas:** ningún botón edita o borra un marcaje (RF-MAR-017): no existen esas acciones en la UI.

### 5.3 App kiosco

Reglas comunes del kiosco: orientación horizontal (también vertical en tablets de 8"), tema claro fijo, texto mínimo de 20 px, botones ≥ 96 px de alto, sin datos personales en reposo, retroalimentación visual + sonora + háptica (RNF-014), regreso automático a UX-061 (5 s tras resultado, 20 s de inactividad en cualquier paso), `expo-keep-awake`, desplazamiento sutil del contenido cada 10 min para evitar marcas en la pantalla.

#### UX-060 · Kiosco: emparejamiento y mantenimiento
- **App/rol:** `[K]` · DeviceAdmin · **Ola:** O1 · **RF:** RF-ADM-016, SEC (identidad de dispositivo)
- **Propósito:** dar de alta la tablet en un centro y diagnosticarla sin consola.
- **Contenido (primer arranque):** "Escribe el código de emparejamiento que aparece en la web (Configuración > Kioscos)", 8 casillas grandes, teclado propio; al validar: "Kiosco registrado en: Tienda Centro · Modo: QR y estación" → UX-061. **Mantenimiento** (5 toques en el logotipo + PIN de mantenimiento): estado (en línea/sin conexión, cola pendiente "12 registros por enviar", último envío, batería, versión, centro), "Sincronizar ahora", "Probar cámara", guía "Fijar la app en pantalla" (Android: fijación de pantalla / iPadOS: Acceso Guiado) y "Desemparejar" (con PIN; si hay cola: "Hay 12 registros sin enviar. Conéctate antes de desemparejar.").
- **Validaciones:** código de un solo uso con vigencia de 10 min; PIN de mantenimiento con 5 intentos.
- **Estados:** código vencido: "El código venció. Genera otro en la web." Kiosco desactivado desde la web: pantalla completa "Este kiosco fue desactivado. Habla con TI." (no registra nada, RF-ADM-016 CA3).
- **Notas:** genera par de claves del dispositivo; sus tokens solo tienen alcance de marcaje en su centro (08 §4.7).

#### UX-061 ★ · Kiosco: espera con QR rotativo
- **App/rol:** `[K]` · — (pantalla pública) · **Ola:** O1 · **RF:** RF-VER-004, RF-MAR-015, RF-ADM-016
- **Propósito:** mostrar el QR que cambia para quien marca con su app y ofrecer la estación de marcaje a quien no tiene celular.
- **Contenido:** 1) izquierda: hora grande (HH:MM, 72 px), fecha, nombre del centro; 2) derecha: QR ≥ 300 px negro sobre blanco con zona de silencio, texto "Escanea con tu app Jornada" y barra de tiempo "Cambia en 12 s"; 3) abajo, ancho completo: botón "Registrar aquí (sin celular)" (solo en modo estación o ambos); 4) línea de estado: "● En línea" o "Sin conexión: los registros se guardan aquí y se enviarán después".
- **Acciones:** botón → UX-062. Tocar la pantalla en modo solo QR → mensaje "Usa tu app para escanear el código".
- **Estados:** sin conexión: el QR sigue rotando (se genera localmente con el secreto del kiosco) y la estación funciona con cola cifrada (RF-MAR-015 CA2). Reloj del dispositivo desfasado > 2 min respecto del servidor (última sincronización): aviso discreto para TI en la línea de estado.
- **A11y:** el botón es el elemento de mayor tamaño; contraste alto; no se usan animaciones parpadeantes.
- **Notas:** QR TOTP con HMAC, rotación configurable 15–120 s (por defecto 30 s); no muestra nombres ni conteos de personas.

```
┌──────────────────────────────────────────────────────────────┐
│  TIENDA CENTRO                                  ● En línea   │
│                                                              │
│        08:57                     ┌──────────────────┐        │
│   jueves 13 de noviembre         │ ▓▓ ▓▓▓  ▓ ▓▓▓▓ ▓ │        │
│                                  │ ▓ ▓  ▓▓▓▓ ▓  ▓▓▓ │        │
│                                  │ ▓▓▓ ▓ ▓  ▓▓ ▓ ▓▓ │        │
│                                  │ ▓ ▓▓▓▓ ▓▓ ▓▓▓  ▓ │        │
│                                  └──────────────────┘        │
│                                Escanea con tu app Jornada    │
│                                [=========---]  cambia en 12 s│
│ ┌──────────────────────────────────────────────────────────┐ │
│ │            REGISTRAR AQUÍ  (SIN CELULAR)                 │ │
│ └──────────────────────────────────────────────────────────┘ │
└──────────────────────────────────────────────────────────────┘
```

#### UX-062 · Kiosco: identificación
- **App/rol:** `[K]` · Trabajador sin celular · **Ola:** O1 · **RF:** RF-VER-005, RF-MAR-015, PRV-005
- **Propósito:** identificar a la persona con número + PIN o credencial QR.
- **Contenido:** pestañas grandes "Número y PIN" | "Mi credencial"; teclado numérico de 3×4 con teclas de 80 px, botón "Borrar" y "Continuar"; paso 1 número de empleado (visible), paso 2 PIN (puntos); en "Mi credencial", cámara frontal con marco y "Muestra tu credencial a la cámara"; botón "Cancelar" siempre visible.
- **Validaciones:** 5 intentos fallidos → bloqueo de ese trabajador por 5 min ("Demasiados intentos. Espera 5 minutos o acude con RH."); credencial revocada → "Credencial no válida, acude con RH."; trabajador de otro centro → `ForeignSite` si la política lo permite o "No puedes registrar en este centro".
- **Estados:** sin conexión: valida contra la caché de credenciales del centro (hasheadas). Primer uso de la persona en kiosco: antes de UX-063 se muestra el aviso de privacidad simplificado (UX-002 versión kiosco) con "Entendido".
- **A11y:** cada tecla emite sonido y vibración; el campo de PIN anuncia "dígito ingresado" sin decir el número.
- **Notas:** el número de empleado nunca se autocompleta ni se recuerda entre personas.

#### UX-063 · Kiosco: confirmar, acción y foto
- **App/rol:** `[K]` · Trabajador · **Ola:** O1 · **RF:** RF-MAR-015, RF-VER-008, RF-AUS-009, RF-MAR-004
- **Propósito:** confirmar identidad y registrar la acción correcta.
- **Contenido:** 1) "¿Eres Juan P.?" (nombre + inicial del apellido) con foto de perfil si existe; 2) solo las acciones válidas según el estado de su jornada, como botones de 96 px con icono ("Registrar entrada", o "Iniciar comida" y "Registrar salida"); 3) "No soy yo" (regresa a UX-062); 4) si la regla exige foto: cuenta regresiva 3-2-1 con guía ovalada, "Mira a la cámara", y miniatura de 1 s.
- **Validaciones:** si tiene ausencia registrada hoy (vacaciones, incapacidad): "Tienes vacaciones registradas hoy. ¿Registrar de todos modos?" → Sí registra con `PunchDuringAbsence` (P-4) · No regresa.
- **Estados:** sin rostro detectado: un reintento y luego se registra con `SelfieQualityLow`.
- **Notas:** no se muestran historial, saldo ni horario (privacidad en dispositivo compartido).

```
┌──────────────────────────────────────────────────────────────┐
│  ¿Eres Juan P.?                              [ No soy yo ]   │
│  ┌──────┐                                                    │
│  │ foto │   Turno 22:00 – 06:00                              │
│  └──────┘                                                    │
│ ┌──────────────────────────────────────────────────────────┐ │
│ │  ->]   REGISTRAR ENTRADA                                 │ │
│ └──────────────────────────────────────────────────────────┘ │
│  Después tomaremos una foto de evidencia (sin reconocimiento │
│  facial).                                                    │
└──────────────────────────────────────────────────────────────┘
```

#### UX-064 · Kiosco: resultado
- **App/rol:** `[K]` · Trabajador · **Ola:** O1 · **RF:** RF-MAR-015 CA1, RF-MAR-012
- **Propósito:** confirmación inequívoca a distancia y en ambientes ruidosos.
- **Contenido:** pantalla completa con color e icono del estado, texto grande "Entrada 21:56 — Juan P.", folio corto "Folio J-7K3P", "Te llegará el comprobante a tu app o correo" (si tiene), cuenta regresiva "Volviendo en 5…"; sonido distinto por resultado; voz opcional ("Entrada registrada") con expo-speech.
- **Estados:** Válido (verde) · En revisión (ámbar: "Registrado — en revisión. RH lo revisará.") · Guardado sin conexión (azul: "Guardado en este kiosco. Se enviará cuando haya internet.") · Error (rojo, solo bloqueo por política o credencial: "No se registró: …").
- **A11y:** el resultado se comunica con forma (icono), palabra, color y sonido.

### 5.4 Web de RH y administración: operación

Reglas comunes de la web administrativa: diseño funcional desde 1024 px (RNF-017); menú lateral colapsable; `ScopeFilterBar` persistente por sesión; tablas con TanStack Table (orden, columnas visibles, paginación del servidor, exportar); atajos de teclado documentados en "?" ; MFA obligatorio y cierre por inactividad de 30 min con aviso a los 28 min (08 §4.7); toda vista de dato sensible (foto, coordenadas, adjunto médico) pasa por un aviso "Esta consulta queda registrada" (PRV-032).

#### UX-070 ★ · Tablero de RH
- **App/rol:** `[W]` · RH, TenantAdmin (Auditor: lectura) · **Ola:** O1 (operación y defendibilidad), O4 (completo) · **RF:** RF-REP-001, RF-REP-010, RF-TUR-012 CA1, RF-MOD-008, RF-AUS-010, RF-HEX-005, RF-ADM-013 CA1, RF-ADM-016 CA2, NRM-014
- **Propósito:** ver de un vistazo la operación de hoy, qué tan defendible es el registro y qué tiene pendiente RH.
- **Contenido:** 1) `ScopeFilterBar` (razón social, centro, departamento) y fecha "Hoy"; 2) banner normativo cuando aplique: "34 horarios exceden 46 h, máximo vigente desde el 1-ene-2027 · Ver lista" (RF-TUR-012); 3) fila **Hoy**: Presentes/Programados, Sin registrar, Retardos, Ausentes, En revisión, Kioscos sin conexión; 4) fila **Defendibilidad del registro**: % con convenio aceptado, correcciones esperando al trabajador, en disputa, resúmenes semanales sin respuesta (semana pasada), jornadas incompletas, excesos de jornada semanal, menores con tiempo excedente (severidad alta); 5) **Pendientes de RH** (lista de trabajo con contador y SLA): marcajes en revisión, disputas por resolver, pendientes de clasificar, incapacidades por validar, ARCO por vencer, invitaciones sin activar > 3 días, alertas de teletrabajo > 40 %, faltas acumuladas; 6) **Próximo cierre**: "Quincena 1–15 nov cierra en 2 días · 12 pendientes" → UX-074.
- **Acciones:** cada mosaico y renglón abre la pantalla de destino con el filtro aplicado.
- **Estados:** vacío (tenant nuevo): "Aún no hay registros. Completa el asistente para empezar." → UX-090.
- **A11y:** cada `KpiTile` es un enlace con nombre completo ("Sin registrar hoy: 3. Ver lista"); los indicadores de severidad usan icono + palabra.
- **Notas:** el tablero del día respeta RNF-011 (p95 ≤ 2 s con 2,000 trabajadores); los conteos de defendibilidad se calculan por lotes cada 15 min con hora de cálculo visible.

```
┌──────────────────────────────────────────────────────────────────────────────┐
│ Inicio   [Razón social: Todas v] [Centro: Todos v] [Depto: Todos v]   Hoy    │
├──────────────────────────────────────────────────────────────────────────────┤
│ (!) 34 horarios exceden 46 h, máximo vigente desde 01/01/2027.  Ver lista >  │
├──────────────────────────────────────────────────────────────────────────────┤
│ HOY                                                                          │
│ [Presentes 412/440] [Sin registrar 9] [Retardos 14] [Ausentes 17] [En rev. 6]│
│ [Kioscos sin conexión 1]                                                     │
├──────────────────────────────────────────────────────────────────────────────┤
│ DEFENDIBILIDAD DEL REGISTRO                          calculado 08:45         │
│ [Convenio aceptado 96%] [Correcciones esperando 11] [En disputa 2]           │
│ [Resúmenes sin respuesta 7%] [Incompletas 5] [Exceso semanal 3] [Menores 0]  │
├──────────────────────────────────────────────────────────────────────────────┤
│ PENDIENTES DE RH                              │ PRÓXIMO CIERRE               │
│ > Marcajes en revisión ........ 6  (2 > SLA)  │ Quincena 1-15 nov            │
│ > Disputas por resolver ....... 2             │ cierra en 2 días             │
│ > Pendientes de clasificar .... 8             │ 12 pendientes                │
│ > Incapacidades por validar ... 3             │ [ Ir al cierre ]             │
│ > ARCO por vencer ............. 1  (día 16)   │                              │
│ > Invitaciones sin activar .... 30            │                              │
└──────────────────────────────────────────────────────────────────────────────┘
```

#### UX-071 ★ · Revisión de marcajes
- **App/rol:** `[W]` · RH; jefe con permiso de revisor · **Ola:** O1 · **RF:** RF-VER-014, RF-VER-012, RF-VER-011, RF-COR-002, RF-MOD-003 CA2, PRV-022, PRV-032
- **Propósito:** validar o proponer invalidar marcajes en revisión, rápido y con evidencia.
- **Contenido:** vista dividida. **Izquierda** (lista): filtros (centro, motivo/señal, fecha, riesgo Alto/Medio/Bajo, vencidos de SLA), columnas: casilla, trabajador, fecha y hora, tipo, método, motivo en lenguaje claro, riesgo (icono + palabra), antigüedad; búsqueda por folio. **Derecha** (`EvidencePanel` del seleccionado): mapa con el punto, la geocerca vigente a esa hora y el círculo de precisión; distancia al borde; foto (oculta hasta "Ver foto", con aviso de registro; junto a la foto de perfil para comparar); señales con explicación ("Ubicación simulada detectada en el celular", "Dos personas registraron desde el mismo celular en 10 min"); dispositivo; comentario del trabajador; mini historial de 14 días (patrón de horas y estados).
- **Acciones:** "Validar" (atajo V) · "Proponer invalidación" (atajo I; abre la propuesta de corrección prellenada con motivo obligatorio) · "Siguiente" (J) / "Anterior" (K) · selección múltiple → "Validar seleccionados (12)" con confirmación que muestra el conteo y los motivos incluidos.
- **Validaciones:** la invalidación siempre es una propuesta al trabajador (nunca directa); la validación masiva excluye señales de severidad alta salvo que se marquen una por una.
- **Estados:** vacío: "No hay marcajes en revisión. ¡Todo al día!" Marcaje revalidado automáticamente (viaje o excepción aprobados): sale de la lista con nota en su historial.
- **A11y:** la lista es una tabla navegable con teclado; el mapa tiene alternativa textual completa (coordenadas, distancia, precisión, geocerca); los atajos se anuncian y se pueden desactivar (WCAG 2.1.4).
- **Notas:** el revisor solo ve su alcance; cada apertura de foto o coordenadas exactas queda en bitácora (PRV-032).

```
┌──────────────────────────────────────┬───────────────────────────────────────┐
│ Revisión de marcajes (6)             │ Lupita García · Entrada jue 13 08:57  │
│ [Centro v][Motivo v][Riesgo v][Fecha]│ Motivo: fuera de la zona (250 m)      │
├──────────────────────────────────────┤ ┌───────────────────────────────────┐ │
│ [ ] L. García  13/11 08:57 Ent  Medio│ │   ( zona )      x  punto          │ │
│     Fuera de la zona · 250 m         │ │   (      )    (precisión 20 m)    │ │
│ [ ] J. Pérez   13/11 06:02 Ent  Alto │ └───────────────────────────────────┘ │
│     Ubicación simulada               │ Señales                               │
│ [ ] R. Mtz     12/11 19:40 Sal  Bajo │ - Fuera de la zona del centro (250 m) │
│     Sincronizado 3 días después      │ Foto  [ Ver foto ] (queda registrado) │
│ [ ] ...                              │ Comentario: "Estacioné en la otra     │
│                                      │ calle, el GPS tardó"                  │
│                                      │ Últimos 14 días: 13 válidos, 1 rev.   │
│ [ Validar seleccionados (0) ]        │ [ VALIDAR (V) ] [ PROPONER INVALIDAR ]│
└──────────────────────────────────────┴───────────────────────────────────────┘
```

#### UX-072 · Correcciones y disputas
- **App/rol:** `[W]` · RH (TenantAdmin) · **Ola:** O1 · **RF:** RF-COR-002, RF-COR-003 CA2, RF-COR-005, RF-COR-006, RF-COR-008, D14
- **Propósito:** dar seguimiento a todas las correcciones y resolver los desacuerdos dejando rastro.
- **Contenido:** pestañas con contador: **Esperando al trabajador** (plazo y recordatorios enviados) · **No aceptadas** (comentario y contrapropuesta del trabajador) · **Sin respuesta** · **En disputa** (aplicadas sin acuerdo) · **Solicitadas por trabajadores** (si RH es aprobador) · **Lotes**. Cada fila: trabajador, jornada, original → propuesto, autor, estado, fechas.
- **Acciones:** "Nueva corrección" (selector de trabajador y jornada → hoja de UX-055); en No aceptadas / Sin respuesta: "Retirar", "Nueva propuesta" (prellenada con la hora del trabajador si la dio), "Aplicar sin acuerdo" → diálogo con advertencia "Quedará marcada como **en disputa / no aceptada por el trabajador** en reportes, exportación a nómina y exportación para la autoridad. El trabajador recibirá tu justificación.", justificación obligatoria (mín. 30 caracteres), evidencia obligatoria (adjunto) y casilla "Entiendo las consecuencias". **Corrección masiva** (asistente): 1) selección (centro, grupo, fecha; filtro "sin entrada entre 07:00 y 07:40"); 2) plantilla (tipo, hora: "la de su turno" o fija, motivo: "Falla del kiosco de 07:00 a 07:40"); 3) vista previa (N trabajadores, excluir); 4) enviar → pestaña Lotes con avance "41 de 60 aceptadas (68 %)".
- **Validaciones:** no se permite acción masiva de aceptación ni de resolución sin acuerdo (una por una); periodo cerrado → aviso "Se registrará como ajuste extemporáneo".
- **Estados:** vacío por pestaña con texto específico ("No hay disputas.").
- **Notas:** cada corrección individual del lote sigue F-10.

#### UX-073 · Pendientes de clasificar
- **App/rol:** `[W]` · RH · **Ola:** O2 (avisos, faltas), O3 (incapacidades) · **RF:** RF-INC-011, RF-AUS-002, RF-AUS-006, RF-AUS-007, RF-AUS-009, RF-AUS-010, RF-MAR-010
- **Propósito:** resolver todo lo que impide un periodo limpio antes del cierre.
- **Contenido:** pestañas: **Faltas preliminares** (fecha, trabajador, si hubo aviso; acciones "Confirmar falta", "Clasificar como…" — permiso con/sin goce, incapacidad, vacaciones con aceptación del trabajador —, "Esperar justificación"); **Avisos de inasistencia sin clasificar** (con enlace a la incapacidad si ya se subió); **Incapacidades por validar** (folio, ramo, días, adjunto tras aviso de registro; "Validar" / "Rechazar" con comentario; alerta de folio duplicado); **Jornadas incompletas** antiguas (→ proponer corrección); **Registros durante ausencia** (`PunchDuringAbsence`: "¿regreso anticipado?" → registrar regreso o revisar); **Faltas acumuladas** (> 3 en 30 días, informativo con fechas).
- **Validaciones:** clasificar exige tipo y, si el tipo lo pide, documento.
- **Notas:** el sistema nunca convierte en falta confirmada sin acción de RH o cierre (RF-AUS-006).

#### UX-074 · Cierre de periodo y exportación a nómina
- **App/rol:** `[W]` · RH, Payroll · **Ola:** O4 · **RF:** RF-INT-001, RF-INT-002, RF-INT-003, RF-COR-008, RF-HEX-006, RF-COR-005 (marca de disputa en exportación)
- **Propósito:** cerrar el periodo con control de pendientes y entregar a nómina sin recapturar.
- **Contenido:** 1) razón social y calendario de periodos con estado (Abierto, Por cerrar, Cerrado, Reabierto); 2) **Paso 1 · Revisión**: lista de pendientes con conteos y enlaces (solicitudes pendientes, marcajes en revisión, faltas preliminares, jornadas incompletas, avisos sin clasificar, horas extra sin ratificar; informativos: correcciones pendientes, disputas, resúmenes sin respuesta); 3) **Paso 2 · Cerrar**: botón "Cerrar periodo" (si hay pendientes y la política lo permite: "Cerrar con 12 pendientes; se exportarán como 'pendiente'"); 4) **Paso 3 · Exportar a nómina**: elegir layout (CONTPAQi Nóminas, Aspel NOI, CSV genérico, propios), vista previa de 50 filas, validación ("3 tipos de incidencia sin clave de concepto: Trámite IMSS, … · Ver trabajadores afectados"), "Generar archivo" → UX-113; historial de exportaciones con archivo; 5) **Editor de layout** (panel lateral): formato (CSV, TXT ancho fijo, XLSX), columnas con orden (botones subir/bajar además de arrastrar), mapeo tipo → clave, agregación (por día / por periodo), unidades (horas decimales / hh:mm / días); copia de predefinidos; 6) "Reabrir periodo" (rol autorizado + motivo).
- **Validaciones:** no se exporta con claves sin mapear sin confirmación explícita; reapertura con motivo obligatorio.
- **Estados:** ajustes extemporáneos del periodo anterior aparecen en la vista previa con referencia al día original (RF-COR-008 CA1).
- **Notas:** la exportación incluye marcas de disputa y "no ratificado" (RF-INT-002).

#### UX-075 · Exportación para la autoridad
- **App/rol:** `[W]` · RH, TenantAdmin, Auditor con permiso · **Ola:** O1 · **RF:** RF-AUT-001, RF-AUT-002, RF-AUT-003, RF-AUT-005, RF-AUT-006, RF-ADM-013 CA3, PRV-035
- **Propósito:** generar el paquete verificable que pide un inspector o un juicio.
- **Contenido (asistente de 4 pasos):** 1) **Alcance**: razón social (obligatoria), centros (multi), trabajadores (opcional; "incluir dados de baja" activado), periodo (dentro de la retención); 2) **Contenido**: plantilla vigente ("STPS 2027 v1" o la genérica) con opción de una anterior; interruptores apagados "Incluir coordenadas exactas" e "Incluir fotos" (al activarlos se exige justificación); 3) **Motivo**: inspección, juicio, auditoría interna, solicitud del trabajador, otro + referencia (número de expediente u orden) obligatorios; 4) **Resumen**: "1,240 trabajadores · ~27,000 jornadas · 14 correcciones no aceptadas · 52 trabajadores sin convenio aceptado" y "Generar".
- **Acciones:** generar → progreso asíncrono → notificación → descarga en UX-113 (archivo conservado 7 días; enlace de descarga válido ≤ 24 h, regenerable mientras exista el archivo, D39, SEC-054) con folio, código de verificación, hash del paquete y enlace "Cómo verificar este paquete" (UX-132).
- **Validaciones:** sin motivo o referencia no se genera (RF-AUT-005 CA1); periodo fuera de retención → error con el límite.
- **Estados:** generación de > 15 min: "Te avisaremos cuando esté lista; puedes cerrar esta ventana."
- **Notas:** por defecto sin coordenadas exactas ni selfies (PRV-035); la descarga pide confirmación MFA reciente (step-up).

#### UX-076 · Bitácora de auditoría y de exportaciones
- **App/rol:** `[W]` · TenantAdmin, Auditor · **Ola:** O1 · **RF:** RF-ADM-017, RF-AUT-005, PRV-032
- **Propósito:** saber quién hizo qué, cuándo y desde dónde.
- **Contenido:** pestañas **Acciones** y **Exportaciones**; filtros actor, entidad, acción, fechas, "solo accesos a datos sensibles", "solo acceso asistido de soporte"; tabla con fila expandible: antes/después en formato legible (etiquetas de campo, no JSON crudo; JSON disponible), IP, dispositivo, motivo; "Exportar CSV".
- **Estados:** consulta de 30 días ≤ 5 s (RNF-023).
- **Notas:** solo lectura; las acciones de soporte aparecen marcadas "Acceso asistido" (RF-ADM-017 CA2).

#### UX-077 · Trabajadores y activación
- **App/rol:** `[W]` · RH · **Ola:** O1 · **RF:** RF-ADM-006, RF-ADM-008, RF-ADM-013 CA1, RF-PLT-003 CA1
- **Propósito:** encontrar y gestionar personas e impulsar la activación.
- **Contenido:** pestaña **Trabajadores**: tabla (número, nombre, centro, departamento, jefe, modalidad, cuenta: Invitado / Activo / Sin activar n días / Baja, convenio: Aceptado vN / Pendiente / Sin aceptar); filtros; acciones masivas: invitar, reenviar invitación, asignar horario, política o grupo, imprimir credenciales de kiosco (PDF con QR personal) e invitaciones impresas; botones "Nuevo trabajador" y "Importar" (UX-079). Pestaña **Activación**: embudo (invitados → abrieron → activos), lista de "sin activar > 3 días" con "Reenviar a todos (30)", avance de aceptación del convenio por razón social.
- **Validaciones:** límite del plan → "Llegaste al límite de 100 trabajadores de tu plan. Amplía tu plan para dar de alta más; quienes ya están siguen registrando." (RF-PLT-003 CA1); alta sin correo ni celular → solo kiosco, con advertencia.
- **Notas:** la invitación por SMS usa el canal de OTP (RF-NOT-001: SMS solo para activación en MVP).

#### UX-078 · Ficha del trabajador
- **App/rol:** `[W]` · RH · **Ola:** O1 · **RF:** RF-ADM-006, RF-ADM-015, RF-MOD-001, RF-MOD-002, RF-MOD-006, RF-TUR-010, RF-ADM-012 (política efectiva), RF-VER-010 CA3, RF-VER-013, RF-VER-005, RF-ADM-013, RF-VAC-009, RF-HEX-008
- **Propósito:** todo lo de una persona en un lugar, con historial por fecha efectiva.
- **Contenido (pestañas):** **Datos** (mínimos: número, nombres, apellidos, CURP opcional, correo y/o celular) · **Laboral** (razón social, centro, departamento, puesto, jefe, ingreso, antigüedad reconocida, "menor de edad hasta dd/mm/aaaa") · **Modalidad y horario** (línea de tiempo de asignaciones con vigencia; editor de patrón híbrido L–D con semanas A/B; domicilios de teletrabajo — solo RH los ve —; viajes; horario efectivo por fecha) · **Políticas** (política y regla de verificación efectivas con su origen: "Heredada de grupo Vendedores") · **Jornadas** (→ UX-055) · **Vacaciones** (saldo y ajustes) · **Ausencias** ("Registrar ausencia": incapacidad con folio, ramo, días y documento; licencias legales con tipos del catálogo normativo — maternidad, paternidad, adopción, lactancia con ajuste de jornada esperada —; permisos; lista histórica) · **Documentos y consentimientos** (versiones del convenio aceptadas con evidencia; "Registrar aceptación en papel/CCT" con documento escaneado; aviso; consentimientos F2) · **Dispositivos y kiosco** (celular vinculado, "Desvincular", aprobar cambio pendiente; credencial: reimprimir, revocar; restablecer PIN) · **Movimientos** (baja, transferencia, reingreso).
- **Acciones de baja:** diálogo con fecha efectiva y motivo, y lista de consecuencias: "Desde el 16/11 no podrá entrar a la app ni al kiosco · se desvinculará su celular · se cancelan sus solicitudes futuras · se calcularán sus vacaciones proporcionales · ¿Generar su constancia de jornada?" (RF-ADM-015).
- **Validaciones:** CURP con formato válido; número de empleado único por razón social; jefe sin ciclos; cambios con fecha efectiva (nunca sobrescribir historial).
- **Notas:** cada cambio queda en bitácora con antes/después.

#### UX-079 · Importación masiva
- **App/rol:** `[W]` · RH · **Ola:** O1 · **RF:** RF-ADM-007, RF-VAC-004, RF-TUR-010, RF-MOD-001
- **Propósito:** cargar plantillas grandes sin capturar uno por uno.
- **Contenido (asistente):** 1) tipo: Trabajadores · Saldos de vacaciones · Asignaciones de horario o modalidad; "Descargar plantilla CSV" y "Ver descripción de columnas"; 2) subir archivo (arrastrar o elegir; ≤ 20,000 filas; detección de codificación y separador); 3) validación (simulación): "500 filas · 488 válidas · 12 con errores", tabla de errores (fila, columna, valor, motivo legible: "El centro 'MTY-02' no existe"), "Descargar errores"; opciones "Importar solo las válidas" o "Corregir y volver a subir"; 4) resultado asíncrono: altas, actualizaciones, sin cambios; botón "Invitar a los 37 nuevos".
- **Validaciones:** referencias por clave (centro, departamento, jefe por número de empleado); idempotente (subir dos veces no duplica, RF-ADM-007 CA2).
- **A11y:** la zona de arrastre tiene botón equivalente (WCAG 2.5.7).

#### UX-080 · Vacaciones (RH)
- **App/rol:** `[W]` · RH · **Ola:** O3 · **RF:** RF-VAC-002 CA2, RF-VAC-004, RF-VAC-009, RF-VAC-010, RF-VAC-011, RF-VAC-012, RF-REP-008
- **Propósito:** administrar saldos, constancias anuales y vacaciones colectivas.
- **Contenido (pestañas):** **Saldos** (tabla por trabajador y periodo; filtros "por vencer en 60 días", "por prescribir"; "Ajustar" → diálogo: días ±, periodo, motivo obligatorio, adjunto opcional; los ajustes no se editan, se compensan) · **Constancias (art. 81)** (aniversarios del mes; "Generar en lote (120)"; estado de entrega y acuse por persona) · **Colectivas** (asistente: fechas, alcance centro/grupo → vista previa con lista de excepciones: sin saldo, en incapacidad o licencia → decidir por persona → crear) · **Bajas** (vacaciones proporcionales calculadas para finiquito, sin montos) · **Diferencias por antigüedad** (cuando se corrige la fecha de antigüedad: periodos pasados a ajustar).
- **Validaciones:** ajuste con motivo; colectivas sin saldo y sin adelanto → quedan en excepciones (RF-VAC-012 CA1).

### 5.5 Web de administración: configuración

#### UX-090 · Asistente de alta de empresa
- **App/rol:** `[W]` · TenantAdmin · **Ola:** O1 · **RF:** RF-ADM-001, RF-PLT-001, PRV-001, PRV-036, PRV-037
- **Propósito:** pasar de cuenta nueva a "listo para operar" en pocos días.
- **Contenido:** columna izquierda con pasos y lista "Listo para operar" (porcentaje): 1) Organización (nombre, logotipo); 2) **Contrato de encargo (DPA)** — lectura y aceptación con evidencia; hasta aceptarlo no se puede invitar trabajadores (PRV-001); 3) Razón social (UX-091); 4) Centros y geocercas (UX-092); 5) Horario base (UX-095); 6) Verificación por defecto: tarjetas por modalidad con la recomendación ("Presencial: QR en kiosco o ubicación en la zona" · "Remoto: web o app sin ubicación" · "Viajero: ubicación libre") y "Foto de evidencia" opcional; 7) Trabajadores (importar o capturar); 8) Convenio y aviso de privacidad (plantillas prellenadas; contacto de datos obligatorio); 9) Invitar.
- **Acciones:** guardar y continuar; cada paso se puede retomar.
- **Estados:** sin convenio publicado: la lista muestra "Pendiente: convenio" con "Sin convenio aceptado, el registro pierde fuerza como prueba (art. 132 fr. XXXIV)." (RF-ADM-001 CA2).
- **Notas:** valores por defecto de privacidad de PRV-037 (biometría apagada y no disponible hasta Fase 2, coordenadas 90 días según D34, fotos 90 días configurables 30–180 según D27). Incluye el control de **retención por litigio** (legal hold, MVP, D28; RF-AUT-008).

#### UX-091 · Razones sociales
- **App/rol:** `[W]` · TenantAdmin · **Ola:** O1 · **RF:** RF-ADM-002
- **Contenido:** lista con estado (activa/desactivada) y formulario: razón social, RFC (12 caracteres persona moral / 13 persona física, con validación de formato y unicidad en el tenant), régimen fiscal (opcional), domicilio fiscal, registros patronales IMSS (1..n, 11 caracteres), representante legal, logotipo para PDF.
- **Validaciones:** "RFC con formato inválido"; con trabajadores o historial → solo "Desactivar" (RF-ADM-002 CA2).

#### UX-092 · Centros, geocercas e IP
- **App/rol:** `[W]` · TenantAdmin (DeviceAdmin: lectura) · **Ola:** O1 · **RF:** RF-ADM-003, RF-ADM-004, RF-VER-002, RF-VER-009, RF-MOD-009, RF-TUR-009 CA2
- **Propósito:** definir dónde se trabaja y desde dónde se puede registrar.
- **Contenido (pestañas del centro):** **Datos** (nombre, clave, tipo: oficina, planta, tienda, CEDIS, obra; domicilio capturado como texto y ubicación con *pin* manual o coordenadas pegadas (sin autocompletado externo en el MVP, D45); zona horaria sugerida y editable con etiquetas comprensibles: "Centro (Ciudad de México)", "Pacífico (Mazatlán)", "Sonora (Hermosillo, sin horario de verano)", "Noroeste (Tijuana)", "Sureste (Cancún)", "Frontera norte con horario de verano (Ciudad Juárez, Matamoros)"; razones sociales que operan ahí; responsable) · **Zonas para registrar** (mapa MapLibre `GeofenceEditor`, ADR-022, con herramientas "Círculo" — radio 50–2,000 m con control deslizante y campo numérico — y "Polígono" — hasta 50 vértices —; varias por centro; lista con vigencia y versiones; "Simular registro aquí": clic en el mapa → "Dentro" / "Fuera, a 120 m del borde"; editor alternativo sin mapa: campos de latitud, longitud y radio, y tabla de vértices) · **Red de la oficina** (rangos CIDR IPv4/IPv6 con descripción; "Probar mi IP actual: 201.150.10.45 · coincide con 'Oficina piso 3'") · **Kioscos** (enlace a UX-093) · **Festivos locales** (enlace a UX-095).
- **Validaciones:** radio fuera de rango; polígono que se cruza a sí mismo; CIDR inválido; guardar una geocerca pide reautenticación MFA y muestra "Los registros anteriores conservan la zona con la que se evaluaron" (RF-ADM-004 CA2); radio mayor al umbral antifraude → advertencia (08 F17).
- **A11y:** todas las operaciones del mapa tienen equivalente con formulario y teclado (WCAG 2.5.7, 2.1.1).
- **Notas:** teselas de mapa del proveedor que decida 05 (`SUPUESTO-UX-09`); las solicitudes de teselas no llevan identificadores de personas.

#### UX-093 · Kioscos
- **App/rol:** `[W]` · TenantAdmin, DeviceAdmin · **Ola:** O1 · **RF:** RF-ADM-016, RF-VER-004, RF-VER-005, RF-NOT-003 CA1
- **Contenido:** tabla: nombre, centro, modo, estado (icono + "En línea" / "Sin conexión hace 17 min"), última señal, registros en cola, batería, versión; "Emparejar nuevo" (genera código de 8 caracteres con cuenta regresiva de 10 min e instrucciones con capturas); detalle del kiosco: modo (QR, estación, ambos), métodos de identificación (número + PIN, credencial, ambos), rotación del QR (15–120 s), foto requerida, PIN de mantenimiento, alerta tras N min sin señal; acciones "Rotar secreto del QR" y "Desactivar" (confirmación: "Sus códigos QR dejarán de ser válidos de inmediato y no podrá registrar nada nuevo. Lo que tenga en cola se aceptará.").
- **Estados:** vacío: "Aún no tienes kioscos. Usa cualquier tablet con cámara frontal."

#### UX-094 · Estructura y rutas de aprobación
- **App/rol:** `[W]` · TenantAdmin · **Ola:** O1 (estructura y jefes), O2 (rutas y delegación) · **RF:** RF-ADM-005, RF-ADM-009, RF-ADM-010, RF-NOT-006, sección 5.3 de 02
- **Contenido (pestañas):** **Departamentos** (árbol con agregar, renombrar y mover; cada movimiento pide fecha efectiva) · **Equipos** (nombre, responsable, miembros) · **Jefes** (tabla trabajador → jefe con asignación masiva; error de ciclo: "No se puede: Bruno ya es jefe de Ana") · **Rutas de aprobación** (por tipo de solicitud: niveles en orden — jefe directo, jefe del jefe, RH del alcance, usuario específico —; umbrales "si son más de 10 días, agregar RH"; escalamiento en horas laborables, destino y máximo de niveles; alcance tenant/razón social/grupo) · **Simulador** ("¿A quién le llegaría?": trabajador + tipo → cadena resultante con nombres) · **Delegaciones** (activas y programadas; RH puede crear en nombre de un jefe).
- **Validaciones:** sin ciclos; una ruta debe tener al menos un nivel; el escalamiento de permisos para llegar tarde debe ocurrir antes de la hora solicitada (RF-NOT-006).

#### UX-095 · Horarios, turnos y festivos
- **App/rol:** `[W]` · TenantAdmin, RH · **Ola:** O2 (horario base en O1) · **RF:** RF-TUR-001..010, RF-TUR-012, RF-TUR-013, RF-HEX-007, NRM-018..025
- **Contenido (pestañas):** **Plantillas** (tipo: fijo, flexible, sin horario; fijo: cuadrícula días × inicio/fin, tramos partidos, pausas con duración, ventana, "cuenta como tiempo trabajado" y "marcaje obligatorio", tolerancias de entrada, retardo mayor, salida anticipada y marcaje anticipado; flexible: banda de entrada, horas núcleo, horas objetivo; sin horario: horas objetivo opcionales). Validaciones en vivo junto al formulario: clasificación calculada ("Nocturna · máximo 7 h", art. 60–61), horas semanales vs. máximo del año ("48 h programadas exceden el máximo semanal de 46 h vigente en 2027" con advertencia o bloqueo según política), pausa < 30 min en jornada continua (art. 63), menos de 1 descanso por cada 6 días (art. 69); activar "la entrada anticipada no cuenta" muestra advertencia legal (art. 58). Editar una plantilla en uso pide fecha efectiva y crea versión. **Rotaciones** (secuencia de N días con fichas turno/descanso, fecha ancla, cuadrillas A/B/C/D con desfase, vista previa de 4 semanas) · **Distribución acordada** (referencia al documento: contrato, CCT o convenio) · **Asignaciones** (por trabajador, equipo, grupo o centro con vigencia; masiva por filtro o CSV; "Horario efectivo de [persona] el [fecha]"; cambio retroactivo en periodo cerrado bloqueado) · **Festivos** (calendario anual: días nacionales del catálogo — bloqueados, con fundamento —, jornadas electorales por estado, días de la empresa por razón social o centro) · **Impacto 2027** (lista de horarios que excederán el nuevo máximo 60 días antes del cambio, RF-TUR-012).
- **A11y:** la cuadrícula de horario es una tabla de campos de hora con etiquetas "Lunes, inicio".

#### UX-096 · Políticas, grupos y catálogos
- **App/rol:** `[W]` · TenantAdmin · **Ola:** O1 (verificación, asistencia básica, correcciones), O2/O3 (resto) · **RF:** RF-ADM-012, RF-VER-010, RF-VER-011, RF-VER-013, RF-INC-001, RF-AUS-001, RF-VAC-001, RF-HEX-004, RF-COR-009, RF-NOT-003, RF-MOD-007, RF-MAR-011
- **Propósito:** configurar una vez y aplicar a muchos, con herencia visible.
- **Contenido:** izquierda, árbol de niveles (Empresa → Razón social → Centro → Grupo → excepciones por trabajador) con indicador de qué nivel define cada política. Pestañas por política:
  - **Verificación:** canales permitidos (App, Kiosco, Web); constructor de métodos en filas: dentro de una fila "o", entre filas "y" (p. ej., fila 1: "QR del kiosco o Ubicación en la zona"; fila 2: "Foto de evidencia"); requisito de ubicación (No / Libre / Zona del centro); acción ante fallo por método ("En revisión (recomendado)" / "Bloquear" — deshabilitado con explicación si no hay método alternativo, RF-VER-011 CA2); ventana offline; dispositivos por trabajador y aprobación de cambio.
  - **Asistencia:** tolerancias por defecto, umbral de faltantes, recordatorios (minutos, obligatorios o silenciables), desconexión (obligatoria para teletrabajo, opcional para el resto), límite informativo de avisos.
  - **Vacaciones:** tabla (validada ≥ art. 76: "inferior al mínimo legal (12 días, art. 76)"), bloque continuo, anticipación, máximo por solicitud, adelanto, regla de traslape del equipo (máx. N o X %).
  - **Horas extra:** límites internos (≤ legales), umbral de detección (15 min), umbral de segundo nivel, aceptación del trabajador.
  - **Correcciones y confirmación:** quién propone (jefes sí/no), plazo de respuesta (5 días), ventana de solicitud (30 días), reautenticación al aceptar, resumen periódico (activado, semanal, día de generación y plazo).
  - **Notificaciones:** catálogo de eventos de §7 con destinatarios, canales por defecto, obligatoriedad y "excepción crítica de desconexión".
  - **Catálogos:** tipos de incidencia y de ausencia (tabla + formulario: requiere aprobación, ruta, con/sin goce, afecta puntualidad, adjunto obligatorio, folio obligatorio, máximo de días, bolsa anual, anticipación, visible para el trabajador, lo que ve el jefe — detalle o "Ausente" —, código de nómina); los tipos de sistema no se eliminan (RF-INC-001 CA2).
  - **Grupos:** nombre, prioridad, miembros manuales o por reglas (puesto, centro, departamento).
- **Acciones:** guardar crea versión con "Vigente desde"; antes de confirmar: "Este cambio afecta a 1,240 trabajadores" (RF-ADM-012 CA1). "Ver política efectiva de…" (buscador de persona) muestra cada valor con su origen.
- **Validaciones:** mínimos legales; Bloquear sin alternativa; regla que exige zona en un centro sin geocerca → advertencia (RF-ADM-003 CA2); biometría (F2) bloqueada sin EIPD (PRV-013) y oculta si el plan no la incluye.

#### UX-097 · Convenio y aviso de privacidad
- **App/rol:** `[W]` · TenantAdmin · **Ola:** O1 · **RF:** RF-ADM-013, RF-ADM-014, PRV-004, PRV-007, PRV-036, NRM-014, NRM-015
- **Contenido (por razón social):** **Convenio**: editor de texto con formato limitado (títulos, listas, negritas) y variables insertables (`{razon_social}`, `{metodos_por_modalidad}`, `{plazo_respuesta_correcciones}`…); lista de secciones obligatorias que se marcan al detectarse (medio electrónico, datos registrados, forma de registro por modalidad, procedimiento ante errores u omisiones, validación de correcciones, conservación, acceso del trabajador, efectos probatorios, confirmación periódica) — "Publicar" deshabilitado hasta completarlas (NRM-015); vista previa en celular; versiones; al publicar: "¿Es un cambio sustancial? Todas las personas tendrán que aceptarlo de nuevo." (PRV-007). **Avance**: % aceptado con lista de pendientes y "Enviar recordatorio"; "Registrar aceptación en papel, contrato o CCT" (por persona o lote, con documento escaneado). **Aviso de privacidad**: integral generado de la configuración (métodos, retención, subencargados, contacto de datos), editable; versión simplificada para app; contacto de datos obligatorio para publicar (PRV-036). **Consentimiento biométrico y EIPD** (F2).
- **Validaciones:** no se publica sin secciones obligatorias ni sin contacto de datos.

#### UX-098 · Roles, usuarios y acceso asistido
- **App/rol:** `[W]` · TenantAdmin · **Ola:** O1 · **RF:** RF-ADM-011, RF-PLT-007, PRV-031, SEC (MFA)
- **Contenido:** pestaña **Usuarios** (persona, roles como chips con alcance y vigencia, estado de MFA); "Asignar rol" (rol base, alcance: razón social / centro / departamento multi, vigencia — obligatoria para Auditor —); "Revisión de accesos" (reporte descargable para revisión periódica). Pestaña **Acceso asistido** (solicitudes de soporte: ticket, alcance, vigencia ≤ 72 h, solo lectura por defecto; "Aprobar" / "Rechazar"; accesos activos con "Revocar ahora").
- **Validaciones:** Auditor sin vigencia no se guarda; no se puede quitar el último TenantAdmin.

#### UX-099 · Privacidad: ARCO y retención
- **App/rol:** `[W]` · TenantAdmin, RH con permiso de datos, área legal (Auditor con permiso de legal hold) · **Ola:** O1 · **RF:** RF-ADM-018, RF-AUT-008, PRV-018, PRV-019, PRV-020, PRV-021, PRV-023, PRV-024, PRV-025, PRV-026, D17, D27, D28, D34
- **Contenido:** pestaña **Solicitudes ARCO**: bandeja (folio, titular, derecho, fecha de recepción, días restantes de 20 con icono y texto, estado: Recibida, En análisis, Ampliada, Respondida, Efectiva); detalle: verificación de identidad (lista de comprobación), propuesta del sistema por tipo de dato ("Marcajes: improcedente cancelar — art. 25, obligación legal (art. 804 LFT) — se bloquean al terminar el plazo · Fotos vencidas: procedente"), editor de respuesta con plantillas, adjuntos, "Ampliar plazo (una vez)" con motivo, "Marcar como efectiva". Alertas el día 15. Pestaña **Retención**: tabla por tipo de dato (registros de jornada y correcciones: mínimo legal bloqueado y por defecto 5 años después de la baja; coordenadas precisas 90 días (D34; rango según 06); fotos 90 días, rango 30–180 (D27); adjuntos médicos; bitácora 5 años), "En la próxima depuración: 312 fotos, 4,100 coordenadas", historial de depuraciones con constancia. Pestaña **Retención por litigio** (MVP, D28; RF-AUT-008): lista de congelamientos activos e históricos (alcance: trabajador, centro, razón social o periodo; expediente; motivo; creado por y cuándo); "Nuevo congelamiento" (alcance, expediente y motivo obligatorios, MFA reciente) y "Levantar" (motivo obligatorio); mientras esté activo, la depuración omite ese alcance —incluidas fotos y coordenadas— y la tabla de próxima depuración lo indica ("Excluidos por retención por litigio: 23 trabajadores").
- **Validaciones:** valores por debajo del mínimo se rechazan ("No puede ser menor que el mínimo legal", RF-ADM-018 CA1).

#### UX-100 · Suscripción y uso
- **App/rol:** `[W]` · TenantAdmin · **Ola:** O5 · **RF:** RF-PLT-002, RF-PLT-003, RF-PLT-004, RF-PLT-005
- **Contenido:** plan actual y funciones incluidas; uso del mes (trabajadores facturables, kioscos, centros, almacenamiento) con barras y aviso al 90 %; cambiar plan (subida inmediata, bajada al siguiente ciclo); método de pago (campos alojados por la pasarela; SPEI para anual); datos fiscales; facturas (PDF/XML); estado de la cuenta con banners: "Pago pendiente: tienes 12 días antes de la suspensión" / "Cuenta suspendida: solo lectura y exportaciones"; "Cancelar suscripción" → explica la exportación completa disponible 90 días (RF-PLT-005).
- **Notas:** los límites duros nunca impiden registrar a quienes ya existen.

### 5.6 Reportes

#### UX-110 · Tablero de periodo
- **App/rol:** `[W]` · Jefe (su equipo), RH, TenantAdmin, Auditor, Dirección (`ExecutiveViewer`, solo agregados, D40) · **Ola:** O4 · **RF:** RF-REP-002, RF-REP-011
- **Contenido y comportamiento:** ver §6 (experiencia de tableros). `PeriodPicker` (Semana | Mes | Año, con día disponible para jornadas), comparativo, `ScopeFilterBar`, fila de `KpiTile`, gráficas y tabla de desglose por dimensión; clic en un indicador → UX-111 con los mismos filtros (RF-REP-002 CA2), salvo para `ExecutiveViewer`, que no tiene recorrido al detalle y ve las celdas pequeñas suprimidas (D40). El ausentismo se muestra con **dos** indicadores: total y no justificado (D41, MET-007).

#### UX-111 · Visor de reportes
- **App/rol:** `[W]` · Jefe, RH, Payroll, Auditor · **Ola:** O1 (asistencia, calidad del registro), O4 (resto) · **RF:** RF-REP-003..RF-REP-012, RF-MOD-008, RF-COR-007
- **Contenido:** selector de reporte (Asistencia, Puntualidad y retardos, Ausentismo, Horas trabajadas vs. programadas, Horas extra, Vacaciones, Cumplimiento de jornada y descansos, Calidad y defendibilidad del registro, Teletrabajo > 40 %); filtros comunes + específicos; tabla virtualizada con primera columna fija, selector de columnas, leyenda de estados; filas con desglose → trabajador → jornada (UX-055) → marcaje y evidencia; filtros guardados ("Planta — turno noche"); zona horaria de visualización (referencia del trabajador / la mía); "Incluir dados de baja"; "Exportar" (XLSX, CSV, PDF).
- **Validaciones:** > 10,000 filas → "Generaremos el archivo en segundo plano y te avisaremos" (UX-113).
- **Notas:** fórmulas y definiciones de 04 (`MET`/`REP`); cada exportación queda en bitácora con sus filtros (RF-REP-012).

#### UX-112 · Mapa de marcajes
- **App/rol:** `[W]` · Jefe de personal de campo, RH (con permiso de ubicación) · **Ola:** O4 · **RF:** RF-REP-014, RF-MOD-006, PRV-032
- **Contenido:** solo web en el MVP (D31). Filtros (fecha, persona(s), equipo); mapa con **puntos** numerados por orden del día (1 Entrada, 2 Salida), forma y color por estado (círculo válido, triángulo en revisión, cuadrado invalidado), geocercas superpuestas; **sin líneas ni trayectos**; lista lateral equivalente (tabla con hora, tipo, lugar legible, estado) para teclado y lector de pantalla; los días de teletrabajo con zona de domicilio no muestran punto, solo "Dentro / fuera del domicilio declarado". Marcajes de hace más de 90 días ya no tienen coordenadas precisas (D34): se listan con su resultado y la distancia redondeada a 100 m, sin punto en el mapa (salvo disputa o legal hold).
- **Estados:** sin permiso de ubicación: el menú no aparece. Cada consulta queda en bitácora.

#### UX-113 · Centro de descargas
- **App/rol:** `[W]` · Usuarios de la web · **Ola:** O1 · **RF:** RF-REP-012 CA1, RF-AUT-001, RF-AUT-005, RF-MAR-014
- **Contenido:** lista de archivos asíncronos (reportes, exportaciones para la autoridad, nómina, constancias): nombre, solicitado por y cuándo, estado (En cola / Generando 45 % / Listo / Falló / Caducado), "Archivo disponible hasta el 20/11", folio y hash (botón copiar), "Descargar" (genera un enlace que caduca en ≤ 24 h; "Generar enlace nuevo" mientras el archivo exista, D39).
- **Validaciones:** descargas para la autoridad piden MFA reciente.
- **Estados:** vacío: "Aquí aparecerán los archivos que generes."

### 5.7 Superadministración

#### UX-120 · Consola de plataforma
- **App/rol:** `[SA]` · PlatformAdmin, PlatformSupport · **Ola:** O1 (alta asistida, avisos, accesos), O5 (autoservicio y facturación) · **RF:** RF-PLT-001, RF-PLT-002, RF-PLT-003, RF-PLT-005, RF-PLT-006, RF-PLT-007, PRV-003
- **Contenido (pestañas):** **Tenants** (nombre, plan, trabajadores activos, estado, salud agregada — errores de sincronización, kioscos caídos —, vencimiento de prueba; acciones: crear tenant asistido con su primer TenantAdmin, suspender, reactivar, extender prueba) · **Planes** (funciones por módulo, límites, precio por trabajador, mínimo, periodicidad) · **Avisos** (banner global o por tenant, severidad, programación) · **Accesos asistidos** (mis solicitudes por ticket con alcance y vigencia; estado de aprobación del cliente) · **Subencargados** (lista pública versionada con preaviso de 30 días).
- **Validaciones:** intentar abrir datos de trabajadores sin acceso asistido vigente → "Necesitas un acceso asistido aprobado por el cliente." (RF-PLT-006 CA2).
- **Notas:** sin datos personales de trabajadores en ninguna vista.

#### UX-121 · Catálogo normativo y plantillas de exportación
- **App/rol:** `[SA]` · PlatformAdmin · **Ola:** O1 · **RF:** RF-PLT-008, RF-AUT-006, RF-TUR-009, RF-TUR-012, RF-HEX-004, NRM-018, NRM-058
- **Contenido:** conjuntos de parámetros con línea de tiempo de vigencias (jornada máxima semanal por año, máximos diarios, límites de horas extra, tabla de vacaciones, festivos por año, licencias, retención mínima, categorías exentas, versión de disposiciones STPS); editar crea **borrador** con nota obligatoria de fuente legal → otra persona superadmin lo aprueba → publicado con vigencia y aviso a tenants; vista de diferencias. **Plantillas de exportación:** campos, orden, nombres y formato con vista previa sobre datos sintéticos.
- **Validaciones:** sin segunda aprobación no entra en vigor (RF-PLT-008 CA2); quien edita no puede aprobar.

### 5.8 Páginas públicas y acceso

#### UX-130 · Inicio de sesión
- **App/rol:** `[P]` alojada por el proveedor de identidad propio (D16), usada por `[M]`, `[WT]`, `[W]`, `[SA]` · **Ola:** O1 · **RF:** RF-ADM-008, RF-ADM-011, SEC (MFA, sesiones)
- **Contenido:** trabajadores: "Correo o celular" → código de 6 dígitos (pegar permitido, reenviar a los 60 s, "¿No te llegó? Revisa spam o pide ayuda a RH"); personal con acceso a datos de terceros: correo + contraseña + segundo factor (app autenticadora o llave de acceso/passkey), "¿Olvidaste tu contraseña?"; mensaje de bloqueo temporal tras intentos fallidos; aviso de sesión cerrada por inactividad.
- **A11y:** sin pruebas cognitivas ni CAPTCHA visual (WCAG 3.3.8); errores en texto asociado al campo; compatible con gestores de contraseñas.
- **Notas:** páginas renderizadas por el servidor con los mismos tokens; en móvil se abren en la hoja segura del sistema (OIDC + PKCE).

#### UX-131 · Registro de empresa (prueba)
- **App/rol:** `[P]` · Prospecto · **Ola:** O5 · **RF:** RF-PLT-001
- **Contenido:** nombre, correo corporativo (verificación por código), empresa, número aproximado de trabajadores, teléfono opcional; términos, aviso de privacidad propio de Jornada y contrato de encargo; interruptor "Cargar datos de ejemplo" (eliminables); "Crear cuenta" → UX-090 en < 1 min; banner posterior "Tu prueba termina en 9 días · hasta 25 trabajadores".
- **Estados:** prueba vencida: tenant en solo lectura 30 días con avisos previos (RF-PLT-001 CA2).

#### UX-132 · Verificador de autenticidad
- **App/rol:** `[P]` · Inspector, abogado, trabajador · **Ola:** O1 · **RF:** RF-AUT-004, RF-AUT-003, RF-MAR-014
- **Contenido:** campo "Folio o código de verificación" y zona "Sube el manifiesto o el paquete" (el navegador calcula el SHA-256 con Web Crypto y **solo envía la huella**: el contenido no sale del equipo); resultado: "Auténtico — generado el 03/02/2027 por Empresa X, S.A. de C.V. · 1,240 registros" o "No coincide" (sin revelar contenido; si el paquete se alteró, indica qué archivo no coincide); enlace a "Cómo verificar por tu cuenta" (algoritmo documentado y clave pública).
- **A11y:** resultado anunciado en región `aria-live`; la zona de carga tiene botón "Elegir archivo".

---

## 6. Tableros y reportes (experiencia)

El catálogo de métricas y sus fórmulas es de `04-reportes-y-metricas.md`; aquí se define cómo se ven y se recorren.

### 6.1 Selector de periodo y comparativos
- `PeriodPicker` con **Día | Semana | Mes | Año** y flechas ‹ ›. Etiquetas: "Jue 13 nov 2026" · "Semana 46 · 9–15 nov" (inicio de semana configurable, lunes por defecto) · "Noviembre 2026" · "2026".
- **Periodo en curso:** etiqueta "Datos hasta hoy 08:45" y las tasas se calculan sobre días transcurridos (nunca se compara un mes incompleto contra uno completo sin decirlo).
- **Comparar con:** "Periodo anterior" (por defecto) o "Mismo periodo del año anterior". La variación se muestra como texto + flecha: "↑ 2.1 pts vs. oct" para tasas y "↑ 12 %" para conteos. Cuando subir es malo (ausentismo, retardos, en revisión) el texto lo dice: "↑ 1.2 pts (empeoró)". El color solo refuerza.
- **Fecha de jornada:** los días se agrupan por fecha de jornada en la zona de referencia (un turno 22:00–06:00 cuenta en el día de inicio); opción "por día natural" donde 04 lo permita (RF-REP-006).

### 6.2 Filtros por estructura
- `ScopeFilterBar` arriba de todo tablero y reporte: razón social, centro, departamento, equipo, grupo de políticas, modalidad, trabajador. Solo ofrece valores del alcance del usuario; el servidor aplica el alcance de nuevo (RF-REP-011).
- Chips de filtros activos con "×"; "Limpiar"; **filtros guardados** por usuario; el estado de filtros va en la URL (compartible solo con quien tenga el mismo acceso).
- Estructura histórica por defecto ("como estaba en la fecha del dato"); interruptor "Incluir dados de baja".

### 6.3 Recorrido (drill-down) hasta la evidencia
| Nivel | Qué se ve | Pantalla |
|---|---|---|
| 0 | Indicador (`KpiTile`) con variación | UX-110 / UX-070 |
| 1 | Desglose por dimensión elegida (centro, departamento, equipo, modalidad): gráfica + tabla | UX-110 |
| 2 | Lista de personas del segmento con el indicador por persona | UX-111 |
| 3 | Persona × días del periodo (matriz de estados) | UX-111 |
| 4 | Jornada con línea de tiempo, correcciones e incidencias | UX-055 |
| 5 | Marcaje con evidencia (mapa, señales, foto bajo demanda y registrada) | UX-071 / `EvidencePanel` |

Migas de pan con los filtros vigentes en cada nivel; "Volver" conserva desplazamiento y selección.

### 6.4 Gráficas: cuál y por qué
| Pregunta | Gráfica | Por qué |
|---|---|---|
| ¿Cómo evoluciona asistencia, puntualidad o ausentismo? | Línea por periodo; comparativo como línea punteada | Muestra tendencia; dos series máximo |
| ¿Qué centro o equipo está peor? | Barras horizontales ordenadas | Nombres largos legibles; orden = ranking |
| ¿De qué se compone el ausentismo? | Barras apiladas al 100 % por tipo | Se compara composición entre periodos (sin pasteles) |
| ¿Se trabaja lo programado? | Barras agrupadas trabajado vs. programado, con diferencia en etiqueta | Comparación directa por segmento |
| ¿Nos acercamos al límite de horas extra? | Barras por semana con línea de referencia del límite vigente | El límite cambia por año (parámetro) |
| ¿A qué hora llega la gente? | Histograma de entradas en intervalos de 5 min con línea de inicio de turno y tolerancia | Revela patrones ("todos a las 09:05") que el promedio oculta |
| ¿Qué tan defendible es el registro? | Barras apiladas por estado de marcaje + mosaicos de % convenio y % de resúmenes semanales confirmados | Une calidad técnica y evidencia del acuerdo |
| Asistencia por persona y día | Matriz con icono + abreviatura por celda (no solo color) | Lectura detallada, imprimible |
| Vacaciones por vencer | Tabla ordenada por fecha límite | Es una lista de trabajo, no una tendencia |

Reglas: sin pasteles, 3D ni doble eje; cada gráfica tiene "Ver como tabla" y un resumen textual generado ("La puntualidad subió de 91.2 % a 93.4 % respecto a octubre"); paleta categórica de máximo 6 colores verificada en claro y oscuro; los estados reutilizan los tokens de §2.2; formas distintas además del color en series de estado. En `[M]` el jefe solo ve mosaicos y listas (sin gráficas complejas).

### 6.5 Tiempo real vs. periodo
- **Día en curso** (UX-050, UX-070): contadores y listas, actualización ≤ 60 s con "Actualizado hace 20 s"; sin gráficas de tendencia.
- **Periodos** (UX-110, UX-111): datos consolidados; los marcajes en revisión cuentan provisionalmente con indicador "incluye 6 pendientes de validar"; las jornadas incompletas nunca se imputan (RF-MAR-010 CA2).

### 6.6 Exportar
- Desde cualquier tablero o reporte: "Exportar" → XLSX (tipos de dato reales), CSV (UTF-8 con BOM, separador configurable) o PDF (encabezado con empresa, filtros, fecha de emisión y usuario; incluye gráficas como imagen y la tabla). Se exporta exactamente lo filtrado.
- > 10,000 filas → asíncrono con notificación; el archivo se conserva 7 días en UX-113 y cada enlace de descarga caduca en ≤ 24 h, regenerable mientras el archivo exista (D39). Cada exportación queda en bitácora con sus filtros (RF-REP-012).

---

## 7. Notificaciones

### 7.1 Reglas
1. **Sin datos personales en la push** (los servicios push están fuera de México y solo transportan contenido mínimo, D22, D26, PRV-029): título "Jornada", cuerpo genérico por tipo y carga útil `{ "nid": "<id opaco>", "type": "<código>" }`. El detalle (nombres, horas, motivos) solo se ve **dentro de la app tras autenticarse**. Lo mismo en la pantalla de bloqueo.
2. **Correo:** asunto y cuerpo genéricos con botón al detalle (exige sesión); sin nombres de terceros, motivos, horas ni coordenadas (`SUPUESTO-UX-04`). **SMS:** solo activación y OTP en el MVP (RF-NOT-001).
3. **In-app** (UX-040): texto completo, acción directa, retención 90 días.
4. **Recordatorios de marcaje:** notificaciones **locales** programadas en el dispositivo (funcionan sin red) con push de respaldo; la local se cancela al marcar; no se envían en descansos, festivos ni ausencias (RF-MAR-011).
5. **Desconexión:** cada evento es **Diferible** (se entrega al inicio de la siguiente jornada del destinatario; a quien lo originó se le informa "Se entregará el lun 09:00") o **Crítico** (inmediato). Los jefes y RH pueden fijar horario silencioso propio (RF-NOT-007).
6. **Falla de push** (token inválido) → in-app y correo según preferencias (RF-NOT-001 CA2).
7. **Obligatorias:** no se pueden desactivar en preferencias (candado en UX-040); el tenant decide cuáles en UX-096 además de las fijas por ley o evidencia (correcciones, resumen semanal, convenio, constancias, seguridad).

### 7.2 Catálogo

| ID | Evento | Destinatario | Canales por defecto | Oblig. | Desconexión | Push (visible) | In-app (detalle) |
|---|---|---|---|---|---|---|---|
| N-01 | Aviso de retardo creado o hora actualizada | Jefe y delegado | Push, in-app | No | Crítico si el turno inicia en el horario silencioso del jefe y está marcado como excepción; si no, diferible | "Tienes un aviso nuevo de tu equipo" | "Lupita García llegará a las 09:30 (transporte)." |
| N-02 | Jefe marcó "Enterado" o comentó un aviso | Trabajador | Push, in-app | No | Diferible | "Tu aviso tiene respuesta" | "Mariana marcó Enterado a las 08:42." |
| N-03 | Solicitud nueva por aprobar | Aprobador | Push, in-app, correo | No | Diferible | "Tienes una solicitud por revisar" | "Lupita pide llegar a las 11:00 el jue 14." |
| N-04 | Solicitud por vencer o escalada | Aprobador original y nuevo | Push, in-app | No | Diferible (el escalamiento de permisos se programa antes de la hora pedida) | "Una solicitud de tu equipo vence pronto" | "El permiso de Lupita para hoy 11:00 sigue sin respuesta. Se escaló a Roberto." |
| N-05 | Solicitud resuelta (aprobada, rechazada, contrapropuesta, vencida) | Solicitante | Push, in-app | No | Diferible | "Tu solicitud tiene respuesta" | "Aprobado hasta las 10:00 (pediste 11:00)." |
| N-06 | Solicitud cancelada por el trabajador | Aprobador | In-app | No | Diferible | — | "Lupita canceló su permiso del jue 14." |
| N-07 | Corrección propuesta | Trabajador | Push, in-app, correo | Sí | Diferible | "Tienes un cambio en tu registro por revisar" | "RH propone registrar tu salida del 12/11 a las 18:00. ¿Estás de acuerdo?" |
| N-08 | Recordatorio de corrección (3 y 1 días antes) | Trabajador | Push, in-app | Sí | Diferible (si el vencimiento cae en su desconexión, el plazo se extiende al fin del siguiente día laboral, RN-150) | "Un cambio en tu registro vence pronto" | "Responde antes del lun 17/11." |
| N-09 | Corrección aceptada, no aceptada o sin respuesta | Quien la propuso | In-app, correo | No | Diferible | "Hay respuesta a una corrección" | "Lupita no aceptó el cambio: 'salí a las 19:30'." |
| N-10 | Corrección aplicada sin acuerdo (en disputa) | Trabajador | Push, in-app, correo | Sí | Diferible | "Hay una actualización en tu registro" | "RH aplicó un cambio en tu registro del 12/11 sin tu acuerdo. Queda marcado como en disputa. Motivo: …" |
| N-11 | Marcaje en revisión | Revisor (jefe o RH) | In-app, resumen diario | No | Diferible | — | "Entrada de Lupita 13/11 08:57 en revisión: fuera de la zona." |
| N-12 | Marcaje revisado (validado o propuesta de invalidar) | Trabajador | Push, in-app | No | Diferible | "Tu registro fue revisado" | "Tu entrada del 13/11 quedó como Válida." |
| N-13 | Marcaje enviado sin conexión quedó en revisión | Trabajador | Push, in-app | No | Diferible | "Uno de tus registros quedó en revisión" | "Tu entrada del 10/11 se envió 3 días después y quedó en revisión." |
| N-14 | Falta un marcaje (jornada incompleta) | Trabajador; al jefe a los N días | Push, in-app | No | Diferible | "Te falta un registro" | "No registraste tu salida de hoy. Toca para solicitar la corrección." |
| N-15 | Recordatorio de entrada | Trabajador | Local + push de respaldo | Según política | Solo dentro del horario (por definición) | "¿Ya llegaste? Registra tu entrada" | — |
| N-16 | Recordatorio de salida con jornada abierta | Trabajador | Local + push | Según política | Crítico | "¿Ya terminaste? Registra tu salida" | — |
| N-17 | Recordatorio de fin de comida | Trabajador | Local | Según política | Dentro del horario | "Tu comida terminó. Registra tu regreso" | — |
| N-18 | Falta preliminar | Trabajador y jefe | Push, in-app | No | Diferible | "Hay un día sin registros" | "El mar 11/11 no tiene registros. Si fue un error o tienes justificante, avísanos." |
| N-19 | Horas extra no autorizadas detectadas | Jefe | In-app, resumen diario | No | Diferible | "Hay horas extra por revisar" | "Juan trabajó 80 min extra el 12/11 sin autorización." |
| N-20 | Horas extra asignadas | Trabajador | Push, in-app | No | Diferible | "Tienes horas extra asignadas" | "Mariana te asignó 2 h extra el jue 14, 18:00–20:00." |
| N-21 | Alerta de límites (80 % de horas extra, jornada máxima, menor con excedente) | Jefe y RH | Push, in-app | Menor: sí | Menor: crítico para RH; resto diferible | "Alerta de límites en tu equipo" | "Juan lleva 7.5 h extra esta semana (83 %)." |
| N-22 | Vacaciones sin programar o por vencer | Trabajador y jefe | In-app, correo | No | Diferible | "Tienes vacaciones por programar" | "2 días del periodo 2025 deben programarse antes del 15/09." |
| N-23 | Constancia de vacaciones disponible | Trabajador | Push, in-app | Sí | Diferible | "Tienes un documento nuevo" | "Tu constancia de vacaciones 2026 está lista. Confirma que la recibiste." |
| N-24 | Resumen semanal listo (≤ 24 h tras el cierre de la semana) y recordatorio antes de vencer los 5 días naturales (D37) | Trabajador | Push, in-app | Sí | Diferible | "Tu resumen semanal está listo" | "Revisa y confirma tu semana del 2 al 8 de nov. Tienes hasta el sáb 14/11." |
| N-25 | Convenio o aviso nuevo pendiente | Trabajador | Push, in-app | Sí | Diferible | "Tu empresa tiene un documento para ti" | "Hay una nueva versión del convenio de registro." |
| N-26 | Horario o modalidad cambiados | Trabajador | Push, in-app | No | Diferible | "Tu horario cambió" | "Desde el lun 17 tu turno es 07:00–15:00." |
| N-27 | Celular nuevo vinculado o cambio pendiente | Trabajador (y RH si requiere aprobación) | Push, correo | Sí | Crítico (seguridad) | "Se vinculó un celular nuevo a tu cuenta" | "Si no fuiste tú, avisa a RH." |
| N-28 | Kiosco sin conexión > 15 min | DeviceAdmin del centro | Push, correo | Sí | Crítico (configurable) | "Un kiosco perdió conexión" | "Kiosco Entrada (Tienda Centro) sin conexión desde 08:41." |
| N-29 | Exportación o constancia lista | Solicitante | In-app, correo | No | Diferible | "Tu archivo está listo" | "Exportación para la autoridad J-EXP-0042 lista. El enlace de descarga caduca en 24 h; puedes generar otro mientras el archivo exista (D39)." |
| N-30 | Resumen diario | Jefe, RH | Correo o push (preferencia) a la hora elegida | No | Se programa dentro de su horario | "Tu resumen de hoy está listo" | Consolidado: pendientes, retardos y faltas de ayer, en revisión, horas extra, alertas (RF-NOT-008) |
| N-31 | Incapacidad por validar, registro durante ausencia, faltas acumuladas, teletrabajo > 40 % | RH (faltas acumuladas también jefe) | In-app, resumen diario | No | Diferible | — | Texto específico por alerta |
| N-32 | Solicitud ARCO recibida o por vencer (día 15) | Contacto de datos / RH | Correo, in-app | Sí | Diferible | — | "La solicitud ARCO A-0007 vence en 5 días." |
| N-33 | Acceso asistido solicitado o por vencer | TenantAdmin | Correo, in-app | Sí | Diferible | — | "Soporte solicita acceso de lectura por 24 h (ticket 1182)." |
| N-34 | Pago fallido, prueba por vencer, límite del plan al 90 % | TenantAdmin | Correo, in-app | Sí | Diferible | — | "Tu pago no se procesó. Tienes 15 días antes de la suspensión." |
| N-35 | Objeción de un resumen semanal (un caso por resumen, D29) | RH del alcance | In-app, correo | Sí | Diferible | Correo: "Tienes un caso nuevo por revisar" | "Lupita objetó 2 días de su semana del 2 al 8 de nov (mar 3 y jue 5)." |
| N-36 | Evidencia exigida que no llegó (`EvidenceNotReceived`, D35) | Revisor (jefe o RH) | In-app, resumen diario | No | Diferible | — | "La foto de la entrada de Lupita del 10/11 no llegó; el registro quedó en revisión." |

---

## 8. Accesibilidad e inclusión

### 8.1 Objetivo y verificación
- Web: **WCAG 2.2 AA** (RNF-013) con axe en CI y `eslint-plugin-jsx-a11y`; auditoría manual con NVDA y VoiceOver antes del lanzamiento.
- Móvil y kiosco: RNF-014; lista de verificación por pantalla con TalkBack y VoiceOver; pruebas con texto al 200 %.
- Usabilidad: 5 personas por persona clave (P1–P6) con los dispositivos reales de gama baja (RNF-020).

### 8.2 Lectores de pantalla
- Todo control tiene nombre accesible en español con el contexto ("Aprobar permiso de Lupita para el jueves 14", no "Aprobar").
- Al cambiar de pantalla, el foco va al título; en diálogos, el foco queda atrapado y vuelve al disparador al cerrar.
- Resultados importantes se anuncian (`announceForAccessibility` / `aria-live="polite"`): resultado del marcaje, envío de solicitud, errores de formulario. Los contadores de tiempo no se anuncian solos.
- `StatusBadge` se lee como texto ("En revisión"), nunca solo como icono. Las horas tachadas se leen "original 18:00, reemplazado por 19:00".
- Tablas con encabezados de fila y columna; gráficas con "Ver como tabla"; mapas con alternativa textual completa.

### 8.3 Objetivos táctiles y teclado
- Móvil: ≥ 48 × 48 dp (supera los 44 pt de RNF-014) con separación de 8 dp; botón de marcaje 72 dp. Kiosco: ≥ 80 px las teclas y ≥ 96 px los botones de acción. Web: ≥ 24 × 24 px CSS como mínimo (WCAG 2.5.8), 36 px en botones de tabla.
- Web operable solo con teclado; foco visible de 2 px que no queda oculto bajo encabezados fijos (WCAG 2.4.11); todo arrastre tiene alternativa con botones (WCAG 2.5.7: editor de geocercas, orden de columnas, carga de archivos).

### 8.4 Contraste y color
- Tokens verificados (§2.2): texto ≥ 4.5:1, componentes ≥ 3:1, en claro y oscuro. El estado siempre lleva icono + palabra; en gráficas, forma además de color.

### 8.5 Texto, zoom y reflujo
- Móvil: tamaño dinámico hasta 200 % sin perder funciones (contenedores con desplazamiento, sin alturas fijas, texto que salta de línea en lugar de truncarse en datos clave).
- `[WT]`: reflujo a 320 px CSS (WCAG 1.4.10). `[W]` administrativa: funcional desde 1024 px; las tablas de datos pueden desplazarse en dos ejes (excepción de WCAG para contenido bidimensional).

### 8.6 Baja alfabetización digital
- **Icono + texto siempre**; mismos pictogramas en todas las apps (tabla de §2.3).
- Una acción principal por pantalla; frases de ≤ 15 palabras; nivel de lectura de primaria; sin siglas sin explicar; cantidades con unidad ("2 h 05 min").
- Escribir lo menos posible: chips de opciones, horas sugeridas, selectores; el comentario libre casi siempre es opcional.
- Mensajes de error que dicen qué hacer ("Acércate y busca buena luz"), nunca códigos técnicos sin explicación.
- Confirmaciones grandes con color + icono + sonido/háptica; en kiosco, voz opcional.
- Ayuda contextual "(i)" en los términos legales (convenio, resumen semanal) y videos cortos en el centro de ayuda.

### 8.7 Idioma
- Solo es-MX en el MVP (S-16), cadenas externalizadas con claves (`packages/i18n`), tuteo, sin anglicismos ("registro", no "check-in"). En documentos legales se usa "persona trabajadora". Futuro: inglés y lenguas indígenas según demanda de clientes.

### 8.8 Dispositivos compartidos y privacidad en pantalla
- **Kiosco:** sin datos personales en reposo; nombre como "Juan P."; nunca muestra historial, saldos ni horario completo; PIN oculto; regreso automático (5 s tras resultado, 20 s de inactividad); la cámara solo se activa en el paso de foto; miniatura de 1 s; se recomienda filtro de privacidad en la tablet si la fila queda detrás de la persona.
- **Celular personal o familiar:** notificaciones genéricas en la pantalla de bloqueo; bloqueo opcional de la app con la biometría del SO; captura de pantalla bloqueada en cámara de foto y en historial cuando el tenant lo active (Android `FLAG_SECURE`, 08 §4.7); cerrar sesión borra la caché (después de enviar pendientes); un celular ya vinculado a otra persona muestra "Este celular está vinculado a otra cuenta. Pide a RH que lo desvincule." al intentar activar.
- **Web:** cierre por inactividad con aviso previo y opción de extender (WCAG 2.2.1); fotos, coordenadas y adjuntos médicos se revelan bajo demanda con registro (PRV-032).

### 8.9 Conectividad y gama baja como inclusión
- Presupuestos: descarga ≤ 40 MB, arranque en frío ≤ 3 s, ≤ 5 MB de datos al mes sin fotos, foto ≤ 150 KB (RNF-016/019). Sin mapas, fuentes descargadas ni animaciones en `[M]`. Listas virtualizadas. Pantallas usables sin red (§2.5).

### 8.10 Carga cognitiva
- Navegación y ubicación de la ayuda consistentes (WCAG 3.2.3, 3.2.6); no se pide dos veces el mismo dato en un asistente (3.3.7); autenticación sin pruebas cognitivas, con pegado de códigos y llaves de acceso (3.3.8); plazos legales siempre visibles con fecha concreta, no solo "en 5 días".

---

## 9. Matriz de cobertura RF MVP → UX

Incluye los 158 RF con prioridad `MVP` en 02 (revisión del 13-nov-2026: RF-VER-006/007 pasaron a Fase 2 por D11 y se conservan abajo como referencia; RF-AUT-008 pasó a MVP por D28). "Indirecta" = el comportamiento es de servidor y la UX lo hace visible o lo garantiza por ausencia de acciones.

| RF | Pantallas | Flujo | Nota |
|---|---|---|---|
| RF-MAR-001 | UX-010, UX-011, UX-012, UX-063 | F-02 | |
| RF-MAR-002 | UX-010, UX-012 | F-02 | Resumen del día; pausa abierta |
| RF-MAR-003 | UX-010, UX-063, UX-021 | F-02 | |
| RF-MAR-004 | UX-010, UX-063, UX-021 | F-02 | Solo acciones válidas |
| RF-MAR-005 | UX-010, UX-012 | F-02 | Indirecta: mensaje de duplicado, botón bloqueado |
| RF-MAR-006 | UX-010, UX-012, UX-013, UX-041 | F-03 | |
| RF-MAR-007 | UX-013, UX-012, UX-071 | F-03 | Indirecta: hora confiable en servidor |
| RF-MAR-008 | UX-021, UX-010, UX-050 | — | |
| RF-MAR-009 | UX-021, UX-010 | — | |
| RF-MAR-010 | UX-010, UX-022, UX-073 | F-11 | N-14 |
| RF-MAR-011 | UX-040, UX-096 | F-14 | N-15..N-17 |
| RF-MAR-012 | UX-012, UX-021, UX-055, UX-071 | F-02 | |
| RF-MAR-013 | UX-020, UX-021 | — | |
| RF-MAR-014 | UX-042, UX-078, UX-113, UX-132 | F-19 | |
| RF-MAR-015 | UX-061, UX-062, UX-063, UX-064 | F-02 | |
| RF-MAR-016 | UX-010 (`[WT]`) | F-02 | |
| RF-MAR-017 | UX-021, UX-055 | F-10 | Indirecta: no existen acciones de editar o borrar |
| RF-VER-001 | UX-004, UX-010, UX-043 | F-01, F-02 | |
| RF-VER-002 | UX-092, UX-012, UX-071 | F-02, F-04 | |
| RF-VER-003 | UX-010, UX-012, UX-037 | F-13 | |
| RF-VER-004 | UX-011, UX-061, UX-093 | F-02 | |
| RF-VER-005 | UX-062, UX-078 | F-02 | |
| RF-VER-006 | UX-005 (variante F2), UX-043, UX-097 | F-01 | **Reclasificado a Fase 2 por D11**; UX especificada |
| RF-VER-007 | UX-011, UX-063, UX-071 | — | **Fase 2 por D11**; en MVP la foto es solo evidencia |
| RF-VER-008 | UX-005, UX-011, UX-063 | F-02 | |
| RF-VER-009 | UX-092, UX-010 (`[WT]`) | F-02 | |
| RF-VER-010 | UX-096, UX-078, UX-010 | F-02 | |
| RF-VER-011 | UX-012, UX-096 | F-02, F-04 | |
| RF-VER-012 | UX-071, UX-055, UX-012 | F-04 | |
| RF-VER-013 | UX-006, UX-041, UX-078 | F-01 | |
| RF-VER-014 | UX-071, UX-055 | F-04 | |
| RF-MOD-001 | UX-078, UX-079 | — | |
| RF-MOD-002 | UX-078, UX-041, UX-053, UX-050 | — | |
| RF-MOD-003 | UX-037, UX-052 | F-04 | Revalidación automática |
| RF-MOD-004 | UX-037, UX-052 | F-13 | |
| RF-MOD-005 | UX-010, UX-012 | F-13 | |
| RF-MOD-006 | UX-078, UX-055, UX-112 | F-14 | |
| RF-MOD-007 | UX-040, UX-051, UX-010, UX-096 | F-14 | |
| RF-MOD-008 | UX-070, UX-111 | — | |
| RF-MOD-009 | UX-010, UX-012, UX-037, UX-092, UX-111 | F-13 | `TimeWithZone` |
| RF-TUR-001 | UX-095, UX-041 | F-16 | |
| RF-TUR-002 | UX-095 | — | |
| RF-TUR-003 | UX-095 | — | |
| RF-TUR-004 | UX-095 | — | |
| RF-TUR-005 | UX-095, UX-021 | — | |
| RF-TUR-006 | UX-095, UX-010 | — | |
| RF-TUR-007 | UX-095, UX-096 | — | |
| RF-TUR-008 | UX-095, UX-020 | — | |
| RF-TUR-009 | UX-095, UX-121, UX-034 | — | |
| RF-TUR-010 | UX-095, UX-079, UX-078 | — | |
| RF-TUR-012 | UX-095, UX-070, UX-121 | — | |
| RF-TUR-013 | UX-095, UX-010 | — | |
| RF-INC-001 | UX-096, UX-030, UX-032 | — | |
| RF-INC-002 | UX-020, UX-021, UX-050 | F-05 | Indirecta: cálculo en 03 |
| RF-INC-003 | UX-031, UX-052, UX-038 | F-05 | Ver discrepancia D-01 (§10.3) |
| RF-INC-004 | UX-031, UX-038, UX-050, UX-021 | F-05 | |
| RF-INC-005 | UX-032 | F-06 | |
| RF-INC-006 | UX-051, UX-052 | F-06 | |
| RF-INC-007 | UX-021, UX-038 | F-06 | |
| RF-INC-008 | UX-032, UX-012 | F-06 | |
| RF-INC-009 | UX-032 | F-06 | |
| RF-INC-010 | UX-022, UX-052, UX-055 | F-11 | |
| RF-INC-011 | UX-035, UX-073 | F-08 | |
| RF-INC-012 | UX-030, UX-038, UX-051 | F-15 | |
| RF-VAC-001 | UX-096 | — | |
| RF-VAC-002 | UX-033, UX-080 | — | |
| RF-VAC-003 | UX-033 | F-07 | |
| RF-VAC-004 | UX-079, UX-080, UX-033 | — | |
| RF-VAC-005 | UX-034 | F-07 | |
| RF-VAC-006 | UX-051, UX-052 | F-07 | |
| RF-VAC-007 | UX-053, UX-034, UX-052 | F-07 | |
| RF-VAC-008 | UX-038 | F-07 | |
| RF-VAC-009 | UX-080, UX-078 | — | |
| RF-VAC-010 | UX-080, UX-042 | — | |
| RF-VAC-011 | UX-033, UX-080, UX-111 | F-07 | |
| RF-VAC-012 | UX-080 | — | |
| RF-AUS-001 | UX-096 | — | |
| RF-AUS-002 | UX-035, UX-073, UX-078 | F-08 | |
| RF-AUS-003 | UX-035, UX-052 | F-08 | |
| RF-AUS-004 | UX-035, UX-032 | F-08 | |
| RF-AUS-005 | UX-035, UX-078 | — | RH registra en la ficha |
| RF-AUS-006 | UX-073, UX-020 | F-08 | |
| RF-AUS-007 | UX-022, UX-052, UX-073 | F-11 | |
| RF-AUS-008 | UX-035, UX-022, UX-052 | F-08 | `AttachmentPicker` |
| RF-AUS-009 | UX-063, UX-073 | — | |
| RF-AUS-010 | UX-073, UX-070 | — | |
| RF-HEX-001 | UX-054, UX-036, UX-052 | F-09 | |
| RF-HEX-002 | UX-054, UX-036 | F-09 | |
| RF-HEX-003 | UX-054, UX-036 | F-09 | |
| RF-HEX-004 | UX-121, UX-096, UX-054 | F-09 | |
| RF-HEX-005 | UX-054, UX-050, UX-070 | F-09 | |
| RF-HEX-006 | UX-074, UX-111 | F-18 | Indirecta: clasificación en 03 |
| RF-HEX-007 | UX-095, UX-111, UX-074 | — | |
| RF-HEX-008 | UX-054, UX-036, UX-078 | F-09 | |
| RF-COR-001 | UX-021, UX-023, UX-055 | F-10 | |
| RF-COR-002 | UX-055, UX-071, UX-072 | F-10 | |
| RF-COR-003 | UX-023 | F-10 | |
| RF-COR-004 | UX-022, UX-052 | F-11 | |
| RF-COR-005 | UX-072, UX-023 | F-10 | |
| RF-COR-006 | UX-072 | F-10 | |
| RF-COR-007 | UX-021, UX-055 | — | |
| RF-COR-008 | UX-021, UX-022, UX-074 | F-11, F-18 | |
| RF-COR-009 | UX-024, UX-096 | F-12 | Semanal; objeción = un caso para RH (D29, D37) |
| RF-REP-001 | UX-050, UX-070 | F-15 | |
| RF-REP-002 | UX-110 | §6 | Incluye vista de `ExecutiveViewer` solo con agregados (D40) |
| RF-REP-003 | UX-111 | §6 | |
| RF-REP-004 | UX-111 | §6 | |
| RF-REP-005 | UX-111 | §6 | Dos tasas de ausentismo: total y no justificado (D41) |
| RF-REP-006 | UX-111 | §6 | |
| RF-REP-007 | UX-111 | §6 | |
| RF-REP-008 | UX-111, UX-080 | §6 | |
| RF-REP-009 | UX-111, UX-070 | §6 | |
| RF-REP-010 | UX-111, UX-070 | §6 | |
| RF-REP-011 | UX-110, UX-111 | §6 | `ScopeFilterBar` |
| RF-REP-012 | UX-111, UX-113 | §6 | |
| RF-REP-014 | UX-112 | §6 | |
| RF-NOT-001 | UX-040 | §7 | |
| RF-NOT-002 | UX-040 | §7 | |
| RF-NOT-003 | UX-096 | §7 | |
| RF-NOT-004 | UX-040 | §7 | |
| RF-NOT-005 | UX-040 | §7 | N-08, N-15..N-17, N-24, N-25 |
| RF-NOT-006 | UX-051, UX-038, UX-094 | F-06 | |
| RF-NOT-007 | UX-040, UX-051 | F-14 | |
| RF-NOT-008 | UX-040 | F-15 | N-30 |
| RF-ADM-001 | UX-090 | F-16 | |
| RF-ADM-002 | UX-091 | F-16 | |
| RF-ADM-003 | UX-092 | F-16 | |
| RF-ADM-004 | UX-092 | F-16 | |
| RF-ADM-005 | UX-094 | — | |
| RF-ADM-006 | UX-077, UX-078 | — | |
| RF-ADM-007 | UX-079 | F-17 | |
| RF-ADM-008 | UX-077, UX-001, UX-002, UX-003, UX-004, UX-005, UX-006 | F-01 | |
| RF-ADM-009 | UX-094 | — | |
| RF-ADM-010 | UX-051, UX-094 | — | |
| RF-ADM-011 | UX-098 | — | Incluye el rol `ExecutiveViewer` (D40) |
| RF-ADM-012 | UX-096, UX-078 | — | |
| RF-ADM-013 | UX-003, UX-042, UX-097, UX-078, UX-010 | F-01 | D15 |
| RF-ADM-014 | UX-002, UX-043, UX-097 | F-01 | |
| RF-ADM-015 | UX-078 | — | |
| RF-ADM-016 | UX-093, UX-060 | F-16 | |
| RF-ADM-017 | UX-076 | — | |
| RF-ADM-018 | UX-099 | — | |
| RF-AUT-001 | UX-075, UX-113 | F-19 | |
| RF-AUT-002 | UX-075 | F-19 | |
| RF-AUT-003 | UX-075, UX-113, UX-132 | F-19 | Indirecta: manifiesto en servidor |
| RF-AUT-004 | UX-132 | F-19 | |
| RF-AUT-005 | UX-075, UX-076 | F-19 | |
| RF-AUT-006 | UX-121, UX-075 | — | |
| RF-AUT-008 | UX-099 (pestaña Retención por litigio), UX-076 | — | **MVP por D28** |
| RF-INT-001 | UX-074 | F-18 | |
| RF-INT-002 | UX-074 | F-18 | |
| RF-INT-003 | UX-074 | F-18 | |
| RF-PLT-001 | UX-131, UX-120, UX-090 | F-16 | |
| RF-PLT-002 | UX-120, UX-100 | — | §2.5 "función fuera del plan" |
| RF-PLT-003 | UX-100, UX-077, UX-120 | — | |
| RF-PLT-004 | UX-100 | — | |
| RF-PLT-005 | UX-100, UX-120 | — | |
| RF-PLT-006 | UX-120 | — | |
| RF-PLT-007 | UX-041, UX-098, UX-120 | — | |
| RF-PLT-008 | UX-121 | — | |

**RF MVP no cubiertos:** ninguno. Observaciones: RF-VER-006 y RF-VER-007 están marcados `MVP` en 02, pero D11 los mueve a Fase 2; su UX queda especificada como variante F2 de UX-005 y no bloquea el MVP. Seis RF son de comportamiento de servidor con UX indirecta (RF-MAR-005, -007, -017, RF-INC-002, RF-HEX-006, RF-AUT-003).

**Fase 2 con lugar reservado en la UI:** RF-MAR-018 (marcaje asistido: entrada futura en UX-050), RF-TUR-011 (planificador: pestaña futura en UX-095), RF-REP-013 (programar reporte: botón futuro en UX-111), RF-AUT-007 (acceso de inspector: pestaña futura en UX-098), RF-AUT-008 (retención por litigio: UX-099), RF-INT-006 (SSO: UX-130).

---

## 10. Supuestos y preguntas abiertas

### 10.1 Supuestos de UX (decisiones tomadas sin confirmación)
| # | Supuesto | Impacta |
|---|---|---|
| SUPUESTO-UX-01 | El kiosco es una **app Expo separada** en el mismo monorepo, con paquetes compartidos de UI, tokens y cliente de API. | §2.1, 05 |
| SUPUESTO-UX-02 | El portal web del trabajador replica las pantallas móviles sin offline, sin QR y sin foto; si la regla exige esos métodos, la web no permite registrar y lo explica. | UX-010, RF-MAR-016 |
| SUPUESTO-UX-03 | **Resuelto por D31:** en la app móvil, el jefe tiene Mi equipo hoy, bandeja, calendario, horas extra y jornada de un trabajador **sin mapa ni fotos**; la revisión de marcajes con mapa y foto y el mapa de marcajes son solo web. | UX-050..055, UX-071, UX-112 |
| SUPUESTO-UX-04 | **Resuelto por D26 y D22:** push y correo **no llevan datos personales** (ni del destinatario ni de terceros): texto genérico y enlace; el detalle solo en la app tras autenticarse. | §7, RF-INC-003 |
| SUPUESTO-UX-05 | **Resuelto por D30:** el trabajador puede **agregar una nota** a un marcaje ya registrado (`PunchAnnotation` en 06), sin modificar el marcaje. | UX-012 |
| SUPUESTO-UX-06 | **Resuelto por D11 y D27:** en el MVP la foto de evidencia se informa (no requiere el consentimiento del art. 8, 08 §4.2) y quien no quiera tomarse fotos pide, **sin justificar**, otro método a RH. | UX-005 |
| SUPUESTO-UX-07 | ~~El resumen semanal se genera al inicio de la siguiente jornada del trabajador y tiene un plazo de respuesta de 7 días naturales.~~ **Resuelto por D37:** se genera dentro de las 24 h posteriores al cierre de la semana laboral (se entrega en la ventana laboral) y el plazo es de 5 días naturales; la objeción crea un solo caso (D29). | UX-024, F-12 |
| SUPUESTO-UX-08 | La ubicación capturada se muestra al trabajador como texto (coordenadas, precisión, lugar), sin mapa en la app; "Abrir en mapas" es opcional y avisa que usa una app externa. | UX-021 |
| SUPUESTO-UX-09 | ~~Mapas web con Leaflet y teselas de un proveedor externo (Azure Maps).~~ **RESUELTO (13-nov-2026, D45/ADR-022):** MapLibre GL JS con teselas PMTiles autohospedadas en Mexico Central; ningún proveedor externo de teselas. | UX-092, UX-071, UX-112 |
| SUPUESTO-UX-10 | Las aprobaciones se ejecutan al instante (sin "deshacer"); los errores se corrigen con las acciones de RH (A-4). | UX-051 |
| SUPUESTO-UX-11 | Hora de 24 h por defecto; etiqueta principal "Registrar entrada/salida" (RF-MAR-001) y "checar" solo como sinónimo en ayuda y búsqueda. | §2.5 |
| SUPUESTO-UX-12 | El contador de tiempo trabajado en UX-010 se actualiza cada 30 s (batería) y no se anuncia por lector de pantalla salvo al enfocarlo. | UX-010 |
| SUPUESTO-UX-13 | El primer uso del kiosco por una persona muestra el aviso de privacidad simplificado antes de registrar (PRV-005). | UX-062 |
| SUPUESTO-UX-14 | El verificador público calcula la huella del paquete en el navegador y solo envía el hash. | UX-132 |

### 10.2 Preguntas abiertas para el dueño del producto
| # | Pregunta | Recomendación | Bloquea |
|---|---|---|---|
| PREGUNTA-UX-01 | ¿Se confirma que la push al jefe por un aviso de retardo es **genérica**? | **Resuelta por D26:** sí; RF-INC-003 CA1 ya alineado en 02. | — |
| PREGUNTA-UX-02 | ¿Quien no puede o no quiere tomarse la foto de evidencia tiene derecho a un método alternativo sin justificar? | **Resuelta por D27:** sí, mediante solicitud a RH. | — |
| PREGUNTA-UX-03 | ¿El trabajador puede comentar un marcaje después de registrarlo? | **Resuelta por D30:** sí, como anotación ligada. | — |
| PREGUNTA-UX-04 | ¿La objeción del resumen semanal crea solicitudes de corrección por día o un solo caso para RH? | **Resuelta por D29:** un solo caso para RH, que lo resuelve con correcciones. | — |
| PREGUNTA-UX-05 | ¿El jefe necesita mapa y fotos en la app móvil? | **Resuelta por D31:** no en el MVP; solo web. | — |

### 10.3 Discrepancias detectadas entre documentos (para el coordinador)

> **Historial — no reabrir.** Todas las filas de esta tabla están resueltas al 13-nov-2026; el estado consolidado está en el registro global de discrepancias (README §5).

| # | Discrepancia | Qué asumió este documento |
|---|---|---|
| D-01 | RF-INC-003 CA1 (push con nombre, hora y motivo) vs. PRV-029 y la regla de residencia (push sin datos personales). | **Resuelta por D26** (02 corregido): push genérica; detalle en la app. |
| D-02 | RF-VER-006/007 marcados `MVP` en 02 vs. D11 (verificación facial en Fase 2). | **Resuelta por D11** (02 corregido): Fase 2; UX especificada como variante. |
| D-03 | RF-COR-009 (periodo por defecto = periodo de nómina) vs. D21 (semanal por defecto). | **Resuelta por D21/D37** (02 corregido): semanal. |
| D-04 | PRV-025 (retención por litigio `MVP`) vs. RF-AUT-008 (`Fase 2`). | **Resuelta por D28** (02 corregido): MVP; pestaña en UX-099. |
| D-05 | Ventana offline: 72 h (RF-MAR-006) vs. 7 días (08 §4.6, F09). | **Resuelta por D25:** 72 h por defecto, configurable hasta 7 días; textos de UX-013 generados de la configuración. |
| D-06 | Retención de fotos: hasta 90 días (RF-VER-007) vs. 60 días por defecto (08). | **Resuelta por D27:** 90 días por defecto (30–180); el texto al trabajador se genera de la configuración. |
| D-07 | Tiempo máximo de lectura GPS: 15 s (RF-VER-001) vs. 10 s (08 §4.3). | 15 s en UX-010; parámetro. |
| D-08 | Meta de marcaje del encargo (≤ 2 toques, ≤ 3 s) vs. RNF-020 (≤ 3 toques, ≤ 5 s). | La primera como meta de diseño; RNF-020 como criterio de aceptación. |

