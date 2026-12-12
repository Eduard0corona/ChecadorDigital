# BLK-F1-026 — Bandeja de revisión web (web)

> **Estado (12-dic-2026):** en curso. Parte 26a (la lista de UX-071 con sus filtros, §1) en este PR.
>
> El bloque (10 BLK-F1-026) da UX-071 "Revisión de marcajes" en la web: la lista con filtros, el `EvidencePanel` (punto, geocerca y círculo de precisión; selfie bajo demanda con reautenticación y registro de acceso; señales en lenguaje claro; historial reciente), la validación en lote, "Proponer invalidación", el indicador de SLA y la alternativa tabular al mapa. Implementa RF-VER-014, RN-170, PRV-032, D31 y UX-071 sobre ENT-PunchView, ENT-PunchEvidence y ENT-PunchLocation, con API-PunchReviews y API-Punches (evidencia). Terminado cuando RF-VER-014 CA1/CA2 pasen de punta a punta, axe no reporte violaciones y el acceso a la selfie quede registrado y visible en la bitácora.
>
> **Por qué empieza ahora.** 10 hace depender el bloque de BLK-F1-018, BLK-F1-019 y BLK-F1-023. D60 (README §1.3, ratificada) dice que las capacidades de web y backend no esperan a la app; BLK-F1-023 (selfie) solo hace falta para la selfie del `EvidencePanel`. El PR de documentación [#334](https://github.com/Eduard0corona/ChecadorDigital/pull/334) lo escribe como "BLK-F1-026 (sin la selfie del EvidencePanel)": **propuesto, pendiente del dueño**. Mientras tanto se construye todo menos la selfie (parte 26i, bloqueada por BLK-F1-023).

## Lo que ya existe y lo que agrega este bloque

| Viene de | Qué ya está | Qué agrega 026 |
|---|---|---|
| BLK-F1-018 (18a–18f) | `time.RiskSignal` y sus señales síncronas y asíncronas; `POST /punches/{punchId}/validate` y `/reopen-review` (18c-1); la bandeja `GET /punch-reviews` con `status`, `severity`, `signal`, `workSiteId`, `from`, `to`, `limit` y `cursor`, `PunchReview.View`, por severidad y antigüedad, sin coordenadas ni fotos (18c-2); `POST /punch-reviews/validate-batch` de 1 a 50 (18c-3). RF-VER-014 sin registrar (CA1 necesita la notificación de BLK-F1-021). | La pantalla de todo eso. Ningún endpoint de lectura de la lista falta. |
| BLK-F1-019 (19f-2) | `POST /punches/{punchId}/request-invalidation` (`Correction.Propose`, `Idempotency-Key`, motivo de catálogo y texto ≤ 1000, 201 con `Location`; 409 si el marcaje ya no está en revisión). | "Proponer invalidación" (atajo I) con su diálogo de motivo. |
| BLK-F1-010 | `@jornada/map` (MapLibre y PMTiles por la API propia, CSP `worker-src 'self'`, sin teselas de terceros, TST-097), alternativas tabulares (WCAG 2.5.7) y `time.PunchLocation` cifrada (punto, precisión, simulada, aproximada, distancia al borde a 10 m, retención de 90 días). `GET /punches/{id}` da solo `{method, result}` de cada método. | La lectura de la ubicación exacta (`GET /punches/{punchId}/location`), que no existe, y su mapa con alternativa tabular. |
| BLK-F0-007 | `Punch.ViewLocation` y `Punch.ViewSelfie` en la matriz con la condición `+ grant` (`SensitiveDataGrant`), que hoy **no alcanza a nadie** (falla cerrada); `RequireRecentAuthentication()`. | La concesión `org.SensitiveDataGrant` y el registro `SensitiveDataAccessed` (PRV-032), si el dueño los asigna aquí (DD-1). |
| Web | La entrada "Asistencia" del menú (`PunchReview.View`) abría la página "próximamente". | UX-071. |

## Plan de partes

Cada parte se fusiona sola y deja la web usable. Ninguna toca `docs/normative/**`.

1. **26a — web: la lista con sus filtros** (§1, este PR): UX-071 izquierda de solo lectura sobre `GET /punch-reviews`: trabajador y folio, fecha y hora en la zona de referencia (con "(estimada)", RN-007), tipo, método, motivo en lenguaje claro, riesgo con icono y palabra, antigüedad; filtros de riesgo, motivo, centro y fechas; "Cargar más". Sin backend, sin OpenAPI. No bloqueada.
2. **26b — web: el detalle sin ubicación exacta**: el `EvidencePanel` a la derecha con lo que la API ya da a quien revisa: las señales explicadas, el resultado de cada método, el canal y si fue sin conexión (`GET /punches/{punchId}`), la nota del trabajador (`GET /punches/{punchId}/annotations`, D30) y el mini historial de 14 días (`GET /punches?employeeId=&from=&to=`, `Punch.View`); "Validar" (atajo V) y "Siguiente"/"Anterior" (J/K), atajos anunciados y desactivables (WCAG 2.1.4); la búsqueda por folio (`GET /punches?folio=`, RF-MAR-012 CA1). No bloqueada; ver PREGUNTA ABIERTA 3, 4 y 6.
3. **26c — backend: concesiones de datos sensibles**: `org.SensitiveDataGrant` (06 ENT-SensitiveDataGrant: usuario, categoría `Selfie`/`Location`/`HealthDocument`, vigencia, quién la dio; única por tenant, usuario y categoría) con RLS, y `GET/POST /sensitive-data-grants` y `POST /{id}/revoke` (ADM con reautenticación, K, PRV-032), auditados; el resolvedor de alcance evalúa `+ grant` con ella. **Bloqueada por DD-1.**
4. **26d — backend: `GET /punches/{punchId}/location`**: `Punch.ViewLocation` con la concesión vigente, reautenticación ≤ 10 min (07 §2.2), solo web (`x-clients: [web]`, el móvil recibe 403), `SensitiveDataAccessed` en la bitácora en la misma transacción (PRV-032: quién, qué, cuándo, motivo), sin coordenadas en logs ni telemetría; responde punto, precisión, simulada, aproximada, distancia al borde y la geometría de la versión de la geocerca vigente a esa hora; 404 fuera de alcance y tras la supresión; aislamiento entre tenants. **Depende de 26c**; PREGUNTA ABIERTA 1 y 2.
5. **26e — web: el mapa del `EvidencePanel`**: detrás de "Ver ubicación exacta", con aviso de que la apertura queda en bitácora y reautenticación cuando haga falta: el punto, la geocerca de esa hora y el círculo de precisión en `@jornada/map`, con su alternativa tabular completa (coordenadas, distancia, precisión, geocerca) y ninguna solicitud a terceros (TST-097). **Depende de 26d.**
6. **26f — web: validación en lote**: la casilla por fila, "Validar seleccionados (N)" con confirmación que muestra el conteo y los motivos incluidos, sobre `POST /punch-reviews/validate-batch` (1–50); los de riesgo Alto quedan fuera salvo que se marquen uno por uno (UX-071). No bloqueada.
7. **26g — web: "Proponer invalidación"**: el diálogo con motivo obligatorio sobre `POST /punches/{punchId}/request-invalidation` (RN-170: es una propuesta al trabajador; el marcaje sigue en revisión y en el cómputo). No bloqueada.
8. **26h — indicador de SLA y filtro "vencidos de SLA"**: `statusSince` contra `P.Reports.review_sla_hours` (48, 04 S-08). **Bloqueada por DD-2** (horas laborables y quién lee la política).
9. **26i — selfie bajo demanda**: "Ver foto" con aviso, reautenticación y `SensitiveDataAccessed`, junto a la foto de perfil, sobre `GET /punches/{punchId}/selfie`. **Bloqueada por BLK-F1-023** (D60; #334 propuesto, pendiente del dueño) y por 26c.
10. **26j — cierre**: RF-VER-014 CA1 y CA2 de punta a punta (Playwright), axe en UX-071, trazabilidad, registro de RF-VER-014 y PRV-032 en los gates solo con todos sus CA cubiertos, y cambios a docs consolidados. CA1 ("se notifica al trabajador") **espera a BLK-F1-021**; "acceso a selfie registrado y visible en bitácora" espera a 26i.

**Decisiones del dueño pendientes (`PREGUNTA ABIERTA`), con lo que se asume mientras tanto:**

- **DD-1 (bloquea 26c, 26d, 26e y 26i):** `org.SensitiveDataGrant` y `/sensitive-data-grants` (06, 07 §2.2 y §4) no están en ningún bloque de 10, y sin ellos `+ grant` no alcanza a nadie: ni RH ni el administrador pueden ver una coordenada. ¿Se construyen en 026 (parte 26c), en BLK-F1-023 con la selfie, o en otro bloque? Mientras tanto 026 avanza con las partes que no muestran datos sensibles.
- **DD-2 (bloquea 26h):** el SLA de revisión (`P.Reports.review_sla_hours`, 48) dice "laborables" (04 S-08). ¿Horas naturales, horas del horario del revisor o días hábiles del calendario del tenant? ¿Y quién la lee: el jefe no tiene `Policy.View`? Se propone que la bandeja devuelva el vencimiento ya calculado.

## 1. La lista de UX-071 con sus filtros (parte 26a)

Solo web: ningún endpoint, esquema, migración ni cambio de OpenAPI o del cliente generado. La lista lee `GET /punch-reviews` de 18c-2 tal como está.

| Qué | Dónde | Cómo |
|---|---|---|
| Ruta | `apps/web/src/app/App.tsx` | La sección "Asistencia" del menú (09 §3.5: "Asistencia — Revisión de marcajes (UX-071) · …") abre `PunchReviewsPage`. La ruta sigue pidiendo `PunchReview.View` como antes; la API decide de todos modos (403 → "Sin acceso"). |
| Página | `apps/web/src/pages/reviews/PunchReviewsPage.tsx` | Título, propósito, filtros, estado (`role="status"`, cuántos se muestran y si hay más), tabla simple con encabezados (09 §8.2: navegable con teclado, `caption` y encabezado de fila con el trabajador y el folio), nota de la zona horaria y "Cargar más" con `aria-busy`. El riesgo es icono + palabra (09 §2.4, principio 8); el icono es decorativo. |
| Lógica | `apps/web/src/pages/reviews/punchReviews.ts` | El catálogo de señales de 06 §3.6.1 en su orden (el mismo que `RiskSignalVocabulary.Codes`), las severidades de RN-143, las categorías de 07 `StatusReasonCategory`, los filtros (`ReviewFilters`) y su consulta (siempre `status=UnderReview`, página de 50), las reglas que la API responde con 400 (fechas de negocio 1970-01-02…9999-12-30, "hasta" no antes de "desde"), los textos de cada columna y la antigüedad. |
| Textos | `packages/i18n/src/es-MX.ts` | `riskSignal` (una frase por señal del catálogo, una palabra por severidad, una por categoría, y "Otra señal de riesgo" para un nombre que la web no conoce) y `page.punchReviews`. El vacío es el de UX-071: "No hay marcajes en revisión. ¡Todo al día!". |
| Pruebas | `apps/web/src/pages/reviews/PunchReviews.test.tsx`, `punchReviews.test.ts` | Componente contra una API falsa: menú y permiso, primera página y su consulta, columnas y orden de la API, hora "(estimada)", señales desconocidas y marcaje sin señales, vacío y vacío filtrado, "Cargar más" con cursor, filtros juntos y limpiar, error de fechas con foco y sin solicitud, jefe sin filtro de centro y sin `GET /work-sites`, 404 de centro, 403 y código de soporte. Unitarias: cada señal con frase propia, severidades, antigüedad, reglas y consulta. |

**Privacidad (conservadora):**

- La lista muestra lo que 18c-2 ya decidió que ve quien revisa: nombre, folio, hora, tipo, métodos, señales por su código y riesgo. **Ninguna coordenada, distancia exacta ni foto** llega a esta página (D31): la API no las devuelve aquí y la web no las pide.
- El alcance lo pone la API (`PunchReview.View`: MGR T, HR O, ADM A, AUD O; 05 §4.6) con RLS; la web solo oculta lo que la persona no puede usar (la entrada del menú, el filtro de centro), nunca es la barrera.
- Los filtros viven en el estado de la página, no en la dirección (como la bitácora, SEC-047), y la página no escribe nada en `localStorage`, logs ni telemetría.

**Trazabilidad de 26a:** RF-VER-014 (Descripción: "Lista filtrable por centro, motivo, fecha y riesgo"; sin CA completo: CA1 y CA2 son las acciones de 26b/26g y la notificación de BLK-F1-021), RF-VER-012 ("motivo en lenguaje claro"), RN-143 (severidades), RN-007 (Presentación: "(estimada)"), RN-002 (zona de referencia), D31, UX-071 (izquierda: filtros sin "vencidos de SLA", columnas sin casilla; vacío), 09 §2.4 principio 8 y §8.2, 07 API-PunchReviews `PunchReviews_List`. Las pruebas usan `RF_VER_014_…` sin `CA`, y RF-VER-014 no se agrega a `tools/gates/implemented-rf.txt`.

**`SUPUESTO` de 26a:**

- `SUPUESTO:` "Asistencia" abre UX-071, el primer elemento de su sección en 09 §3.5; UX-072, UX-073 y UX-051 con filtro de alcance llegarán como pestañas o subrutas cuando existan.
- `SUPUESTO:` las frases de las señales. 09 da solo dos ejemplos; el de `SharedDevice` dice "en 10 min", pero la ventana no tiene política todavía (03 §12.3), así que la frase dice "en poco tiempo". El trabajador nunca las ve: él ve la categoría (RN-143).
- `SUPUESTO:` el filtro de riesgo ofrece Alto, Medio y Bajo (UX-071) y uno a la vez; el de motivo, una señal a la vez. La API acepta varias; la web lo amplía cuando alguien lo pida.
- `SUPUESTO:` el motivo es la categoría del estado (07 `StatusReasonCategory`: un método fallido, una revisión reabierta) seguida de las señales, y la categoría se omite cuando una señal ya la dice ("Ubicación simulada…" basta para "No se confirmó la ubicación"). Sin señales, el riesgo es "Sin señales"; un nombre de señal o una categoría que la web no conoce nunca se muestra como código ("Otra señal de riesgo").
- `SUPUESTO:` la antigüedad es la del marcaje (como en 18c-2), por el reloj del servidor: minutos bajo una hora, horas bajo dos días y luego días. No se refresca sola; se relee al aplicar filtros.
- `SUPUESTO:` el filtro de centro solo aparece para quien lee el catálogo (`Organization.View`); el jefe filtra por lo demás y la API ya limita su bandeja a su equipo (como los reportes, 32g-3).
- `SUPUESTO:` página de 50 (la de 07 §1.5) y "Cargar más"; la lista no se relee sola mientras se revisa, para no mover las filas bajo la persona.

## `PREGUNTA ABIERTA` del bloque

1. 07 §2.3 da la evidencia de ubicación a AUD con `O R + grant`, pero la fila de `GET /punches/{punchId}/location` dice "EMP (propio), HR, ADM (grant)" sin AUD, y no trae esquema de respuesta. ¿El auditor la ve con concesión? Se propone seguir la matriz y que el esquema sea el de la parte 26d.
2. "Solo web" (`x-clients: [web]`): ¿cómo distingue la API una solicitud de la web (cookie de la BFF frente a token de la app)? ¿Y la vista de sus propias coordenadas por el trabajador queda también en la bitácora de PRV-032?
3. El jefe no tiene evidencia (07 §2.3: MGR —) pero UX-071 lo cuenta entre los revisores. Se asume que ve el motivo y el resultado de los métodos, nunca el punto exacto ni la foto. La distancia redondeada a 100 m que D34 conserva (`time.Punch.GeofenceDistanceM`) no está en ninguna respuesta (`PunchDetail` da solo `{method, result}`): ¿se agrega a `GET /punches/{punchId}` para quien revisa (cambio de 07) o solo llega con la ubicación de 26d?
4. El "dispositivo" del `EvidencePanel` no está en `PunchDetail`. ¿Qué se muestra (modelo, plataforma, vinculado desde) y con qué endpoint?
5. "Validar" individual: ¿UX-071 pide confirmación para uno solo, o solo para el lote?
6. ¿La búsqueda por folio de UX-071 es de 026 o de BLK-F1-027 (RF-MAR-012 "búsqueda por folio para RH")? La API ya existe; se propone hacerla en 26b.

## Cambios a docs propuestos (solo propuestas; van en un PR de documentación)

- **10:** asignar ENT-SensitiveDataGrant y `/sensitive-data-grants` a un bloque (DD-1), y escribir la dependencia de BLK-F1-023 como "solo la selfie del `EvidencePanel`" (lo que propone #334).
- **07:** la distancia redondeada a 100 m (D34) en `PunchDetail` para quien revisa, si el dueño la quiere fuera de la concesión (PREGUNTA ABIERTA 3).
- **07:** el esquema de respuesta de `GET /punches/{punchId}/location` y de `/selfie`, y alinear su fila con la matriz de §2.3 sobre AUD (PREGUNTA ABIERTA 1); decir cómo se reconoce un cliente web para `x-clients`.
- **09 UX-071:** el ejemplo "Dos personas registraron desde el mismo celular en 10 min" depende de una ventana que no es política todavía; o se agrega la política o el ejemplo dice "en poco tiempo".
- **04 S-08 / 03:** definir "48 h laborables" del SLA de revisión (DD-2).
- **09:** un catálogo de frases para las señales de 06 §3.6.1 (hoy viven solo en `es-MX.ts`).

## Rollback

26a es solo web y de lectura: revertir el commit devuelve la sección "Asistencia" a la página "próximamente". No hay migración, datos ni contrato que deshacer.
