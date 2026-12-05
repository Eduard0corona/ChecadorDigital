# BLK-F1-008 — Web de administración de la organización

> **Estado (5-dic-2026):** en curso. Las partes 8a, 8b y 8c-1 están fusionadas (Eduard0corona/ChecadorDigital#174, Eduard0corona/ChecadorDigital#176 y Eduard0corona/ChecadorDigital#177); la 8c-2 está en este PR.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-007. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-007.
>
> El bloque (10 BLK-F1-008) busca "que RH configure la empresa sin soporte": las pantallas de UX-090, UX-091, UX-092, UX-094, UX-077, UX-078 y UX-098 sobre la API de BLK-F1-002, BLK-F1-004 y BLK-F1-005, con la página de referencia de BLK-F0-010. Se entrega en partes, cada una en su PR:
>
> 1. **8a** (Eduard0corona/ChecadorDigital#174; §1): los textos con selectores tipados (`enableSelector: 'optimize'`), para que el catálogo crezca con las pantallas del bloque.
> 2. **8b** (Eduard0corona/ChecadorDigital#176; §2): la página de Configuración y el menú por permiso; `/personas` pide `Organization.Manage`, como `GET /employees`.
> 3. **8c**: UX-091, en dos PR:
>    - **8c-1** (Eduard0corona/ChecadorDigital#177; §3): las razones sociales, su alta, su cambio y su desactivación (RF-ADM-002 CA1 y CA2);
>    - **8c-2** (este PR; §4): los registros patronales del IMSS de cada una.
> 4. **8d**: UX-092, los datos y la zona de un centro con sus razones sociales (RF-ADM-003 CA1), y el enlace a su "Red de la oficina".
> 5. **8e**: UX-094, el árbol de áreas, los equipos con sus miembros y los jefes directos (RF-ADM-005, el ciclo de RF-ADM-009).
> 6. **8f**: los trabajadores, en dos PR:
>    - **8f-1**: UX-077, la lista y el alta (RF-ADM-006 CA1 y CA2);
>    - **8f-2**: UX-078, la ficha.
> 7. **8g**: los roles, en dos PR:
>    - **8g-1**: `GET /users` con las personas del tenant, su estado, su MFA y su trabajador vinculado;
>    - **8g-2**: UX-098, roles y usuarios (RF-ADM-011).
> 8. **8h**: UX-090, el asistente mínimo con la lista del cliente (RF-ADM-001 CA2). Invitar espera a BLK-F1-009.
> 9. **8i**: la siembra de un administrador, la E2E "crear razón social → centro → trabajador → asignar jefe y rol" con axe y las capturas; cierra el bloque.

## Decisiones del bloque

Valen para todas las partes; cada una se aplica en la parte que la usa.

- **Lo que 10 deja fuera del bloque sigue fuera:** el mapa de un centro (BLK-F1-010), las rutas de aprobación (F2) y el acceso asistido (F3).
- **Tampoco entran**, porque la API de BLK-F1-002 no los tiene: el logotipo de la organización, el responsable de un centro y mover un área con fecha efectiva. Cada uno queda como propuesta en la parte que lo encuentre.
- **La UI nunca es la barrera.** El menú y los botones siguen el permiso de `/me/session`; la API vuelve a comprobarlo con su alcance y RLS.

## 1. Textos con selectores tipados (parte 8a)

BLK-F1-007 dejó anotado el riesgo en su nota: con las llaves escritas como cadenas, `t` arma la unión de todas las llaves del catálogo (unas 690), y con unas 24 llaves más aparecía "Type instantiation is excessively deep and possibly infinite" (TS2589) en el primer ayudante que devuelve una cadena de `t`. Este bloque agrega cientos de textos, así que esta parte cambia la forma de escribir las llaves antes de agregarlos.

| Qué | Dónde | Cómo |
|---|---|---|
| El tipo | `packages/i18n/src/types.ts` | `enableSelector: 'optimize'` en `CustomTypeOptions` de i18next. `t` recibe un selector, `t(($) => $.punch.status.valid)`, y comprueba la llave y sus variables donde se usa, sin armar la unión de todas las llaves. |
| Las llamadas | web, `ui-web` y la app | Las 606 llamadas a `t('a.b')` pasaron a `t(($) => $.a.b)` con un *codemod* sobre el AST de TypeScript; una llave armada con una variable, `` t(`a.${x}.b`) ``, pasó a `t(($) => $.a[x].b)`. Ningún texto cambió. |
| Las etiquetas en mapas | `menu.ts`, `StatusBadge`, `PunchButton`, `PunchPanel`, `PunchReceipt`, `RegulatoryCatalogPage`, `NewAllowedIpRangePage` | Un mapa guarda `keyFromSelector(($) => $.punch.status.valid)` de i18next, de tipo `SelectorKey`, y la pasa a `t`. En tiempo de ejecución es la misma llave con puntos. `NavKey` y `StatusLabelKey` son ahora `SelectorKey`. |
| La regla de la página de referencia | `apps/web/REFERENCE.md` | Describe el selector y `keyFromSelector`. |

### Decisiones y `SUPUESTO:` (parte 8a)

- `SUPUESTO:` **Selectores y no *namespaces*.** BLK-F1-007 propuso las dos salidas. Separar el catálogo en *namespaces* divide la unión pero no la quita: cada pantalla grande volvería a toparse con el límite. Además cambia cómo se cargan los recursos en la web, la app y el kiosco. La documentación de los tipos de i18next indica `'optimize'` para catálogos muy grandes. No cambia los recursos ni lo que ve la persona.
- **La llave sigue tipada.** Una llave que no existe no compila, y una variable que falta o sobra tampoco. La prueba de `@jornada/i18n` lo deja escrito con `@ts-expect-error`, junto con la lectura de una llave guardada con `keyFromSelector`.
- **El contexto y los plurales siguen igual.** Los tipos de i18next advierten que `'optimize'` no procesa las variantes de contexto. La única llave con contexto (`correction.status.pendingEmployee`, con `context: 'self'`) se lee igual, y su prueba lo comprueba; los plurales (`_other`) también.
- **La llave inexistente en tiempo de ejecución** responde con la llave misma, como antes. No hay un cambio de comportamiento que probar en las pantallas: las pruebas de la web y de la app pasan sin cambios en lo que esperan.
- **Comprobado en local con el catálogo más grande:** con 1,500 llaves sintéticas además de las 674 actuales, la web y la app compilan (`tsc --noEmit`) sin TS2589. La prueba no se guarda en el repositorio.

### Trazabilidad (parte 8a)

| Requisito | Código | Prueba |
|---|---|---|
| RNF-015 (ningún texto en el código, llaves tipadas), 05 §15.1 | `packages/i18n/src/types.ts`, las llamadas a `t` de web, `ui-web` y la app | `i18n.test.ts`: la llave inexistente y la variable equivocada no compilan (`@ts-expect-error`), y `keyFromSelector` da la llave con puntos que `t` lee con sus variables. Las suites de `ui-web` (44), la web (251, más la prueba de RN-023 de la fila siguiente: 252) y la app (60) pasan sin cambios en lo que esperan. |
| RN-023 en la web (MINOR de Eduard0corona/ChecadorDigital#173) | `PunchPanel` (la guarda `lost === null`) | `PunchPanel.test.tsx`: con una entrada cuya respuesta se perdió y una regla que ahora pide foto en la entrada, el botón sigue habilitado y el reintento manda el mismo `clientPunchId`. |

## 2. La página de Configuración y el menú (parte 8b)

09 §3.5 agrupa las pantallas de administración en una sección, **Configuración**, y dice que "el menú se arma por permiso" y que el auditor no tiene Configuración. Hasta BLK-F1-007, cada pantalla de configuración tenía su propia entrada en el menú, y Configuración era una página vacía.

| Qué | Dónde | Cómo |
|---|---|---|
| Las pantallas | `apps/web/src/app/settings.ts` | Las pantallas de configuración que existen, en el orden de 09 §3.5: Red de la oficina, Horarios y Políticas. Cada una tiene su descripción y el permiso que la cambia: `AllowedIpRange.Manage` la red, `Policy.Manage` los horarios y `Policy.Configure` las políticas (cada escritura de esa pantalla lo pide: las reglas, los grupos y sus miembros, y los valores; solo lo tiene el administrador). Las de este bloque se agregan con su parte. |
| La página | `SettingsPage` en `/configuracion` | Un enlace por pantalla que la persona configura, con para qué sirve. |
| El menú | `menu.ts` | Una sola entrada, Configuración, para quien tiene alguno de los permisos de sus pantallas sobre otros; se marca como actual dentro de cualquiera de ellas. Las entradas sueltas de Horarios, Políticas y Red de la oficina se quitan. Una entrada puede pedir uno de varios permisos (`holdsAny`), y `RequirePermission` también. |
| Personas | `menu.ts` | Pide `Organization.Manage`, el permiso de `GET /employees` (RH y el administrador). Con `Organization.View`, el auditor y soporte veían una sección cuya lista la API responde con 403. |
| Las rutas | `App.tsx` | Cada pantalla conserva su ruta y el permiso con que se lee: `Policy.View` los horarios y las políticas, `AllowedIpRange.Manage` la red. La página de Configuración pide alguno de los permisos de sus pantallas. |

### Decisiones y `SUPUESTO:` (parte 8b)

- `SUPUESTO:` **Configuración es para quien configura.** La página y la entrada del menú se arman con el permiso que cambia cada pantalla, no con el que la lee. Así cumplen 09 §3.5 ("Auditor: … sin Configuración"), aunque el auditor y soporte leen horarios y políticas con `Policy.View`. Por la misma regla, RH tiene Horarios (los cambia con `Policy.Manage`) pero no Políticas, que solo lee: cada escritura de esa pantalla pide `Policy.Configure`, que solo tiene el administrador (como señaló la revisión). Un enlace directo les sigue abriendo la pantalla en solo lectura, porque la ruta pide el permiso de lectura y la API decide de todos modos.
- **Una pantalla que no existe no se ofrece.** La página no muestra "próximamente": cada parte agrega su pantalla cuando llega.
- **La red de la oficina tiene su propia pantalla.** En 09 es una pestaña de los centros (UX-092); la parte de los centros (8d) decide si sigue aparte.

### Trazabilidad (parte 8b)

| Requisito | Código | Prueba |
|---|---|---|
| 09 §3.5 (Configuración, el menú por permiso, el auditor sin Configuración) | `settings.ts`, `SettingsPage`, `menu.ts` | `App.test.tsx`: RH ve Personas y Configuración, y la página le ofrece Horarios con su descripción, no Políticas, que solo lee; el administrador ve las tres pantallas en orden; el auditor no ve Personas ni Configuración, y `/configuracion` le muestra "Sin acceso"; todos los permisos del menú y de las pantallas son de la matriz. `Schedules.test.tsx`, `VerificationRules.test.tsx` y `OfficeNetwork.test.tsx`: la página de Configuración ofrece su pantalla a quien la cambia. |
| 07 API-Admin-Organization (`GET /employees` con `Organization.Manage`) | `menu.ts` (`/personas`) | `App.test.tsx`: con `Organization.View` no aparece Personas. |

## 3. Las razones sociales (parte 8c-1)

UX-091 (RF-ADM-002) muestra las razones sociales del tenant. Para cada una se registra su RFC, régimen fiscal, domicilio fiscal y representante legal. Una razón social con historial no se elimina: se desactiva. La API es la de BLK-F1-002 (07 API-Admin-Organization): `GET` y `POST /employers`, `GET` y `PUT /employers/{employerId}`, y `POST /employers/{employerId}/deactivate`.

| Qué | Dónde | Cómo |
|---|---|---|
| La lista | `EmployersPage` en `/configuracion/razones-sociales` | Razón social, RFC, tipo de persona, jurisdicción y estado, por páginas (`cursor`), con las activas y las inactivas. La lee quien tiene `Organization.View`. Quien tiene `Employer.Manage` (el administrador) ve además "Nueva razón social", "Editar" y, en las activas, "Desactivar". |
| El alta y el cambio | `EmployerFormPage` en `/nueva` y `/:employerId/editar` | Pide `Employer.Manage`. Campos: razón social, tipo de persona, RFC, régimen fiscal (opcional, tres dígitos), representante legal, jurisdicción y el domicilio fiscal (calle, número exterior e interior, colonia, código postal, municipio, localidad y entidad). El alta lleva su `Idempotency-Key` y el cambio el `If-Match` con la ETag leída. |
| El RFC (CA1) | `isValidRfc` en `employer.ts` | Aplica la misma regla que la API (`Rfc.IsValid`): tres letras para una persona moral o cuatro para una física (la Ñ y el & cuentan como letras), una fecha AAMMDD que existe en el siglo XX o en el XXI y una homoclave de tres letras o dígitos. El formulario lo pasa a mayúsculas y no envía un RFC que no cumple. Si la API responde de todos modos con un error del campo, o con 409 `DuplicateEmployerRfc`, el error se muestra junto al RFC. |
| La desactivación (CA2) | El panel de `EmployersPage` | Explica que una razón social nunca se elimina, que conserva sus trabajadores, sus registros y su historial, y que ya no se le agregan centros ni registros patronales. Desactiva con el `If-Match` de la lista. Con 412 o 404 avisa y vuelve a leer la lista; con 403 muestra que la persona no puede hacerlo. La pantalla no tiene "eliminar", porque la API no tiene `DELETE`. |
| Las entidades | `geo.states` en `es-MX.ts` | Los nombres de las 32 entidades por su clave del INEGI ("01" a "32"), que es lo que guarda la API (`stateCode`). |
| Configuración | `settings.ts` | Razones sociales es la primera pantalla, con `Employer.Manage`, en el orden de 09 §3.5. |

### Decisiones y `SUPUESTO:` (parte 8c-1)

- `SUPUESTO:` **El tamaño de la empresa y el código SCIAN no se muestran.** La API los guarda, pero ni UX-091 ni RF-ADM-002 los piden. Al cambiar una razón social, el formulario devuelve los valores que leyó, para no borrarlos. En el alta van vacíos.
- `SUPUESTO:` **Valores por defecto:** el alta empieza con persona moral y jurisdicción federal. La persona puede cambiar los dos antes de guardar.
- **El dígito verificador del RFC no se recalcula,** como tampoco lo hace la API: lo verifica el SAT.
- **Los registros patronales llegan en 8c-2,** con su propia lista dentro de cada razón social. Esa parte registra RF-ADM-002 en `tools/gates/implemented-rf.txt`. Sus dos CA ya tienen prueba en la API (BLK-F1-002) y en la web (esta parte), pero el RF también pide los registros patronales.
- **El logotipo para PDF no entra:** la API de BLK-F1-002 no lo tiene (ver "Decisiones del bloque").

### Trazabilidad (parte 8c-1)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-002 CA1 (un RFC con formato inválido no se guarda) | `isValidRfc`, el esquema de `EmployerFormPage` | `Employers.test.tsx`: `RF_ADM_002_CA1_an_rfc_with_an_invalid_format_is_not_saved` (un RFC inválido muestra su error y no hay `POST`), la tabla de `isValidRfc` (personas morales y físicas, Ñ y &, fechas que no existen, homoclave) y el error del RFC que da la API o el 409 `DuplicateEmployerRfc` se muestran en su campo. |
| RF-ADM-002 CA2 (una razón social solo se desactiva) | `EmployersPage` (panel de desactivación) | `RF_ADM_002_CA2_an_employer_is_only_deactivated_never_deleted`: no hay acción de eliminar, y desactivar manda `POST …/deactivate` con `If-Match`. Un 412 vuelve a leer la lista. |
| 07 (`Employer.Manage` para escribir, `Organization.View` para leer) | `App.tsx`, `EmployersPage` | RH ve la lista sin acciones y el formulario le muestra "Sin acceso". El administrador da de alta con el borrador exacto y su `Idempotency-Key`, y cambia con `If-Match` conservando el tamaño y el SCIAN. Un 412 al guardar avisa del cambio y ofrece recargar. |
| 09 §3.5 (Configuración) | `settings.ts` | `Employers.test.tsx`: la página de Configuración ofrece Razones sociales al administrador. `App.test.tsx`: a RH le ofrece solo Horarios. |

## 4. Los registros patronales (parte 8c-2)

RF-ADM-002 pide que cada razón social tenga sus registros patronales del IMSS (1..n). La API de BLK-F1-002 los tiene en `GET` y `POST /employers/{employerId}/registrations` y en `POST …/registrations/{registrationId}/deactivate`. Un registro no se edita: solo se agrega o se desactiva.

| Qué | Dónde | Cómo |
|---|---|---|
| El enlace | `EmployersPage` | Cada razón social tiene en la lista el enlace "Registros patronales", también para quien solo lee. |
| La lista | `EmployerRegistrationsPage` en `/configuracion/razones-sociales/:employerId/registros-patronales` | Muestra el número, el centro de trabajo (o "Toda la razón social") y el estado, por páginas, con `Organization.View`. El nombre del centro sale de `GET /work-sites`; si el centro ya no está en la lista, dice "Centro no disponible" y no muestra el identificador. Con `Employer.Manage` aparecen "Agregar registro patronal" y "Desactivar" en los activos. Una razón social inactiva no ofrece agregar y dice por qué. |
| El alta | `NewEmployerRegistrationPage` en `…/registros-patronales/nuevo` | Pide `Employer.Manage`. Captura el número en mayúsculas y valida que tenga la forma que acepta la API: 11 caracteres, el primero una letra o un dígito y los otros diez dígitos. El centro es opcional, y la lista ofrece solo los centros activos donde opera la razón social, porque la API rechaza cualquier otro. Va con su `Idempotency-Key`. Un 409 `DuplicateRegistrationNumber` se muestra en el número; el error de la API sobre el centro, en el centro; y un 409 `ReferenceInactive` dice que la razón social o el centro están desactivados. |
| La desactivación | El panel de `EmployerRegistrationsPage` | Explica que un registro nunca se elimina y desactiva con su `Idempotency-Key`. La API no pide `If-Match` (07: `K`), porque un registro no tiene nada que editar. Con 404 avisa y vuelve a leer la lista. |
| El gate | `tools/gates/implemented-rf.txt` | Registra RF-ADM-002, con los dos CA probados en la API y en la web. |

### Decisiones y `SUPUESTO:` (parte 8c-2)

- `SUPUESTO:` **Los registros tienen su propia página y no van dentro del formulario de la razón social.** Se agregan y se desactivan uno por uno, sin la ETag de la razón social. Mezclarlos con el `PUT` de la razón social obligaría a guardar dos cosas con un solo botón.
- `SUPUESTO:` **Los centros se leen todos** (todas las páginas de `GET /work-sites`, de 200 en 200). La misma lista da el nombre del centro de cada registro y las opciones del formulario. Se supone que un tenant tiene pocos centros; con muchos, la lectura completa se cambiaría por una búsqueda.
- **El dígito verificador del registro no se recalcula,** como tampoco lo hace la API: lo verifica el IMSS.

### Trazabilidad (parte 8c-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-002 (registros patronales IMSS 1..n; con historial no se elimina) | `EmployerRegistrationsPage`, `NewEmployerRegistrationPage`, `isValidRegistrationNumber` | `EmployerRegistrations.test.tsx`: la lista con el centro, "Toda la razón social" y "Centro no disponible", sin escrituras para RH; el estado vacío y el alta solo para el administrador; la razón social inactiva no ofrece agregar; la desactivación manda `POST …/deactivate` con `Idempotency-Key` y nunca `DELETE`; un 404 vuelve a leer la lista; el formulario no se abre a RH; el alta manda el borrador exacto (número en mayúsculas, centro o `null`) con su llave y solo ofrece los centros activos de la razón social; un número mal formado no se envía; el número tomado, el centro rechazado y la razón social inactiva se muestran donde corresponde; y la tabla de `isValidRegistrationNumber`. |
| RF-ADM-002 en el gate TST-090 | `tools/gates/implemented-rf.txt` | `check_rf_tests.py`: 2/2 CA con prueba nombrada. |

## Cambios a docs propuestos

- **05 §15.1 (i18n):** decir que las llaves se escriben con selectores tipados (`enableSelector: 'optimize'`) y que un mapa de etiquetas guarda `keyFromSelector`.
