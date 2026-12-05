# BLK-F1-008 — Web de administración de la organización

> **Estado (5-dic-2026):** completo. Las partes 8a, 8b, 8c-1, 8c-2, 8d, 8e-1, 8e-2, 8e-3, 8f-1, 8f-2, 8f-3, 8f-4, 8f-5, 8g-1, 8g-2, 8g-3 y 8h están fusionadas (Eduard0corona/ChecadorDigital#174, Eduard0corona/ChecadorDigital#176, Eduard0corona/ChecadorDigital#177, Eduard0corona/ChecadorDigital#178, Eduard0corona/ChecadorDigital#179, Eduard0corona/ChecadorDigital#180, Eduard0corona/ChecadorDigital#181, Eduard0corona/ChecadorDigital#182, Eduard0corona/ChecadorDigital#183, Eduard0corona/ChecadorDigital#184, Eduard0corona/ChecadorDigital#185, Eduard0corona/ChecadorDigital#186, Eduard0corona/ChecadorDigital#187, Eduard0corona/ChecadorDigital#188, Eduard0corona/ChecadorDigital#189, Eduard0corona/ChecadorDigital#190 y Eduard0corona/ChecadorDigital#191); la 8i es este PR y cierra el bloque.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-007. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-007.
>
> El bloque (10 BLK-F1-008) busca "que RH configure la empresa sin soporte": las pantallas de UX-090, UX-091, UX-092, UX-094, UX-077, UX-078 y UX-098 sobre la API de BLK-F1-002, BLK-F1-004 y BLK-F1-005, con la página de referencia de BLK-F0-010. Se entrega en partes, cada una en su PR:
>
> 1. **8a** (Eduard0corona/ChecadorDigital#174; §1): los textos con selectores tipados (`enableSelector: 'optimize'`), para que el catálogo crezca con las pantallas del bloque.
> 2. **8b** (Eduard0corona/ChecadorDigital#176; §2): la página de Configuración y el menú por permiso; `/personas` pide `Organization.Manage`, como `GET /employees`.
> 3. **8c**: UX-091, en dos PR:
>    - **8c-1** (Eduard0corona/ChecadorDigital#177; §3): las razones sociales, su alta, su cambio y su desactivación (RF-ADM-002 CA1 y CA2);
>    - **8c-2** (Eduard0corona/ChecadorDigital#178; §4): los registros patronales del IMSS de cada una.
> 4. **8d** (Eduard0corona/ChecadorDigital#179; §5): UX-092, los datos y la zona de un centro con sus razones sociales (RF-ADM-003 CA1), y el enlace a su "Red de la oficina".
> 5. **8e**: UX-094, en tres PR:
>    - **8e-1** (Eduard0corona/ChecadorDigital#180; §6): el árbol de áreas, su alta, su cambio, su movimiento y su desactivación (RF-ADM-005);
>    - **8e-2** (Eduard0corona/ChecadorDigital#181; §7): los equipos con su responsable y sus miembros con vigencia (RF-ADM-005, D38);
>    - **8e-3** (Eduard0corona/ChecadorDigital#182; §8): los jefes directos con vigencia e historial (RF-ADM-009, el ciclo).
> 6. **8f**: los trabajadores, en cinco PR:
>    - **8f-1** (Eduard0corona/ChecadorDigital#183; §9): UX-077, la lista y el alta (RF-ADM-006 CA1 y CA2);
>    - **8f-2** (Eduard0corona/ChecadorDigital#184; §10): UX-078, la ficha con sus pestañas Datos y Laboral (esta solo lee);
>    - **8f-3** (Eduard0corona/ChecadorDigital#185; §11): en Laboral, el historial de adscripciones y el cambio de adscripción con fecha efectiva (`POST /employees/{employeeId}/assignments`);
>    - **8f-4** (Eduard0corona/ChecadorDigital#186; §12): la pestaña Movimientos y la baja con sus consecuencias (RF-ADM-015);
>    - **8f-5** (Eduard0corona/ChecadorDigital#187; §13): en Movimientos, la transferencia a otra razón social y el reingreso (RF-ADM-015).
> 7. **8g**: los roles, en tres PR:
>    - **8g-1** (Eduard0corona/ChecadorDigital#188; §14): `GET /users` con las personas del tenant, su estado, su MFA, su trabajador vinculado y sus roles vigentes o programados;
>    - **8g-2** (Eduard0corona/ChecadorDigital#189; §15): UX-098, la pestaña Usuarios con los roles como chips y la ficha de una persona con su historial;
>    - **8g-3** (Eduard0corona/ChecadorDigital#190; §16): UX-098, asignar un rol con alcance y vigencia y revocarlo (RF-ADM-011).
> 8. **8h** (Eduard0corona/ChecadorDigital#191; §17): UX-090, el asistente mínimo con la lista del cliente (RF-ADM-001 CA2). Invitar espera a BLK-F1-009.
> 9. **8i** (este PR; §18): la siembra de un administrador, la E2E "crear razón social → centro → trabajador → asignar jefe y rol" con axe y las capturas; cierra el bloque.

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
- **La red de la oficina tiene su propia pantalla.** En 09 es una pestaña de los centros (UX-092); la parte 8d explica por qué sigue aparte.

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
| La lista | `EmployerRegistrationsPage` en `/configuracion/razones-sociales/:employerId/registros-patronales` | Muestra el número, el centro de trabajo (o "Toda la razón social") y el estado, por páginas, con `Organization.View`. El nombre del centro sale de `GET /work-sites`; si el centro ya no está en la lista, dice "Centro no disponible" y no muestra el identificador. Mientras los centros se leen dice "Cargando el centro…", y si su lectura falla dice "Centro sin leer" y un aviso ofrece reintentar (MINOR de Eduard0corona/ChecadorDigital#178, corregido en 8d). Con `Employer.Manage` aparecen "Agregar registro patronal" y "Desactivar" en los activos. Una razón social inactiva no ofrece agregar y dice por qué. |
| El alta | `NewEmployerRegistrationPage` en `…/registros-patronales/nuevo` | Pide `Employer.Manage`. Captura el número en mayúsculas y valida que tenga la forma que acepta la API: 11 caracteres, el primero una letra o un dígito y los otros diez dígitos. El centro es opcional, y la lista ofrece solo los centros activos donde opera la razón social, porque la API rechaza cualquier otro. Va con su `Idempotency-Key`. Un 409 `DuplicateRegistrationNumber` se muestra en el número; el error de la API sobre el centro, en el centro; y un 409 `ReferenceInactive` dice que la razón social o el centro están desactivados y vuelve a leer los dos, para que el formulario y la lista dejen de ofrecerlos (MINOR de Eduard0corona/ChecadorDigital#178, corregido en 8d). Si el centro elegido ya no se ofrece al releerlos, el formulario lo quita también de lo que envía y lo dice en el campo: la pantalla muestra "Toda la razón social" y eso es lo que se manda. |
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

## 5. Los centros de trabajo (parte 8d)

UX-092 (RF-ADM-003) registra cada centro de trabajo con su nombre, su clave, su tipo, su domicilio, su zona IANA (sugerida y editable) y las razones sociales que operan ahí (n:m). La API es la de BLK-F1-002 (07 API-Admin-Organization): `GET` y `POST /work-sites`, `GET` y `PUT /work-sites/{workSiteId}`, y `POST /work-sites/{workSiteId}/deactivate`.

| Qué | Dónde | Cómo |
|---|---|---|
| La lista | `WorkSitesPage` en `/configuracion/centros` | Muestra el nombre, la clave, el tipo, la zona, las razones sociales y el estado, por páginas, con los activos y los inactivos. La lee quien tiene `Organization.View`. Los nombres de las razones sociales salen de `GET /employers`; una que ya no está en esa lista dice "Razón social no disponible" y no muestra el identificador. Mientras se leen dice "Cargando la razón social…", y si su lectura falla dice "Razón social sin leer" y un aviso ofrece reintentar. Quien tiene `Organization.Manage` (RH y el administrador, 07: "ADM, HR") ve además "Nuevo centro de trabajo", "Editar" y, en los activos, "Desactivar". |
| El alta y el cambio | `WorkSiteFormPage` en `/nuevo` y `/:workSiteId/editar` | Pide `Organization.Manage`. Los campos son el nombre, la clave, el tipo, el domicilio, la zona horaria y las razones sociales (al menos una). La clave aplica la regla de la API: de 1 a 32 mayúsculas, dígitos, `-` o `_`, y empieza con letra o dígito; el formulario la pasa a mayúsculas y no envía una que no cumple. El alta lleva su `Idempotency-Key` y el cambio el `If-Match` con la ETag leída. Si la API responde 409 `DuplicateWorkSiteCode`, el error se muestra en la clave; si responde 400, cada error va en su campo, también los del domicilio; un 409 `ReferenceInactive` muestra un aviso y vuelve a leer las razones sociales, y un 412 avisa del cambio y ofrece recargar. Las casillas de las razones sociales son un grupo controlado: cada una agrega o quita solo la suya, así que una razón social del centro sin casilla (en una página que no se leyó o que falló) se conserva y el `PUT` no cierra su vínculo. Cuando todas están leídas, una elegida que ya no se ofrece (se desactivó) sale de lo que se envía y el campo lo dice. |
| La zona (CA1) | `suggestedZone` en `site.ts` | La primera opción, "La sugerida por la entidad", muestra la zona que la API va a guardar para la entidad elegida (Sonora → `America/Hermosillo`) y envía `timeZone: null`, porque la sugerencia la hace la API (`MexicanTimeZones.Suggest`). La tabla de la web repite la de la API entidad por entidad, solo para mostrarla. Las otras opciones son las 12 zonas de México con su región y su nombre IANA. Una zona elegida se envía tal cual, y al cambiar un centro el formulario empieza con la que tiene. |
| Las razones sociales | `WorkSiteFormPage` | Una casilla por razón social activa. También aparecen, marcadas, las inactivas que el centro ya tenía, con "(desactivada)", para que guardar no las quite. |
| La desactivación | El panel de `WorkSitesPage` | Explica que un centro nunca se elimina y que conserva su historial, y desactiva con el `If-Match` de la lista. Con 412 o 404 avisa y vuelve a leer la lista; con 403 muestra que la persona no puede hacerlo. La pantalla no tiene "eliminar", porque la API no tiene `DELETE`. |
| La red de la oficina | `WorkSitesPage`, `NewAllowedIpRangePage` | Quien tiene `AllowedIpRange.Manage` ve en cada centro activo "Agregar red de la oficina". Ese enlace abre el alta de un rango con el centro ya elegido (`/configuracion/red/nueva?centro=…`). |
| El domicilio | `address.tsx` | Los campos del domicilio, sus reglas y sus textos (`address` en `es-MX.ts`) salen del formulario de la razón social a un componente que usan los dos formularios. El domicilio fiscal de la razón social no cambia. |
| Las zonas | `geo.zones` en `es-MX.ts` | La región de cada una de las 12 zonas de México. |
| Configuración | `settings.ts` | Centros de trabajo va después de Razones sociales, con `Organization.Manage`, en el orden de 09 §3.5. |

### Decisiones y `SUPUESTO:` (parte 8d)

- `SUPUESTO:` **La red de la oficina sigue en su propia pantalla y no es una pestaña del centro** (09 UX-092). Los centros los cambian RH y el administrador, pero la red pide otro permiso (`AllowedIpRange.Manage`, solo el administrador), y un rango puede valer para toda la organización. Cada centro lleva a su red con un enlace.
- `SUPUESTO:` **Las etiquetas de las zonas** usan la región de cada zona en `zone1970.tab`, en español y con el nombre IANA entre paréntesis. 09 UX-092 da seis etiquetas de ejemplo, pero México tiene 12 zonas. La propuesta va abajo.
- **El mapa, la ubicación y la clave INEGI del municipio llegan con BLK-F1-010,** junto con las geocercas (ver "Decisiones del bloque"). Mientras, el alta los envía vacíos y el cambio conserva los que el centro ya tenía.
- `SUPUESTO:` **Las razones sociales se leen todas** (todas las páginas de `GET /employers`), como los centros en 8c-2: la misma lista da los nombres de la tabla y las opciones del formulario.
- **RF-ADM-003 todavía no se registra en el gate.** Su CA1 ya tiene prueba en la API (BLK-F1-002) y en la web (esta parte). Su CA2, advertir al guardar una regla que exige geocerca en un centro que no la tiene, necesita las geocercas de BLK-F1-010, y ese bloque lo registra.
- **El responsable del centro no entra:** la API de BLK-F1-002 no lo tiene (ver "Decisiones del bloque").

### Trazabilidad (parte 8d)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-003 CA1 (un domicilio en Hermosillo sugiere `America/Hermosillo`) | `suggestedZone`, `WorkSiteFormPage` | `WorkSites.test.tsx`: `RF_ADM_003_CA1_an_address_in_sonora_suggests_america_hermosillo_and_the_api_keeps_it` (con Sonora la opción dice `America/Hermosillo`, el alta manda el borrador exacto con `timeZone: null` y la lista muestra la zona que guardó la API). Además: cada entidad tiene una zona de México; una zona elegida se envía tal cual. |
| RF-ADM-003 (nombre, clave, tipo, domicilio, razones sociales n:m) | `WorkSiteFormPage`, `isValidSiteCode` | `WorkSites.test.tsx`: solo se ofrecen las razones sociales activas y se pide al menos una; una clave mal formada no se envía; la clave tomada, el error de la API en el domicilio y la referencia inactiva se muestran donde corresponde; el cambio va con `If-Match` y conserva la zona, la ubicación, el municipio y la razón social inactiva; un 412 avisa y recarga; y la tabla de `isValidSiteCode`. |
| 07 (lectura con `Organization.View`, escritura con `Organization.Manage`; un centro solo se desactiva) | `App.tsx`, `WorkSitesPage` | `WorkSites.test.tsx`: la lista con sus columnas y "Razón social no disponible", sin escrituras para el auditor; el formulario le muestra "Sin acceso"; la desactivación manda `POST …/deactivate` con `If-Match` y nunca `DELETE`; un 412 vuelve a leer la lista. |
| 09 UX-092 (Red de la oficina del centro) | `WorkSitesPage`, `NewAllowedIpRangePage` | `WorkSites.test.tsx`: el administrador tiene el enlace en los centros activos y RH no lo tiene. `OfficeNetwork.test.tsx`: el alta empieza con el centro del enlace. |
| 09 §3.5 (Configuración) | `settings.ts` | `WorkSites.test.tsx`: la página de Configuración ofrece Centros de trabajo a RH. `App.test.tsx`: el orden de las pantallas de RH y del administrador. |
| Los 2 MINOR de Eduard0corona/ChecadorDigital#178 (los nombres sin leer y la caché tras `ReferenceInactive`), y lo mismo en los centros | `EmployerRegistrationsPage`, `NewEmployerRegistrationPage`, `WorkSitesPage`, `WorkSiteFormPage` | `EmployerRegistrations.test.tsx` y `WorkSites.test.tsx`: con `GET /work-sites` o `GET /employers` en 500 la tabla dice "… sin leer" (nunca "no disponible"), el aviso ofrece reintentar y al reintentar aparecen los nombres; tras un 409 `ReferenceInactive` la web vuelve a pedir la razón social y los centros (registros) o las razones sociales (centros). |
| Los 2 MAJOR y el MINOR de la revisión de Eduard0corona/ChecadorDigital#179 (lo desactivado sale del valor del formulario; una razón social sin casilla se conserva) | `NewEmployerRegistrationPage`, `WorkSiteFormPage` | `EmployerRegistrations.test.tsx`: el centro desactivado deja el `<select>` y el campo lo dice, y el segundo envío lleva `workSiteId: null`. `WorkSites.test.tsx`: la razón social desactivada sale del segundo envío y el campo lo dice; con la segunda página de razones sociales fallida, marcar otra casilla conserva la que no tiene casilla. |

## 6. Las áreas (parte 8e-1)

UX-094 (RF-ADM-005) muestra la estructura de la organización. Su primera pestaña es el árbol de departamentos, donde se agrega, se renombra y se mueve cada uno. En la API y en la pantalla se llaman áreas. La API es la de BLK-F1-002 (07 API-Admin-Organization): `GET` y `POST /departments`, `GET` y `PUT /departments/{departmentId}`, `POST …/move` y `POST …/deactivate`.

| Qué | Dónde | Cómo |
|---|---|---|
| La pantalla | `DepartmentsPage` en `/configuracion/estructura` | "Estructura", con su sección "Áreas". La lee quien tiene `Organization.View`. Los equipos son su otra pestaña (8e-2, §7) y los jefes llegan con 8e-3. |
| El árbol | `buildTree` en `department.ts` | Lee todas las áreas (todas las páginas de `GET /departments`) y pone cada una debajo de su padre, en el orden de la API (por nombre), como listas anidadas. Cada área muestra su clave y, si está inactiva, "Desactivada". Un área cuyo padre no está en la lista se muestra como principal. |
| Las acciones | `DepartmentsPage` | Quien tiene `Organization.Manage` (RH y el administrador, 07: "ADM, HR") ve "Nueva área", que crea un área principal, y en cada área "Editar"; en las activas, además, "Agregar debajo", "Mover" y "Desactivar". RH solo cambia las áreas de su alcance y las que cuelgan de ellas: la API responde 403 a las demás, y la pantalla dice que el área está fuera de su alcance. |
| El alta | `DepartmentFormPage` en `/configuracion/estructura/areas/nueva` | Pide `Organization.Manage`. Los campos son el nombre, la clave y el área de arriba. La clave aplica la regla de la API: el formulario la pasa a mayúsculas y no envía una que no cumple. El área de arriba se elige entre las activas, cada una con su ruta ("Dirección general › Ventas"), o se deja en "Ninguna" para un área principal. "Agregar debajo" la deja elegida (`?padre=`). El alta va con su `Idempotency-Key`. Si la API responde 409 `DuplicateDepartmentCode`, el error va en la clave; un 400 va en su campo (por ejemplo, un árbol de más de 10 niveles, en el área de arriba); un 409 `ReferenceInactive` dice, en el área de arriba, que está desactivada; y un 409 `DepartmentTreeBusy` pide intentar de nuevo. |
| El cambio | `DepartmentFormPage` en `…/areas/:departmentId/editar` | Cambia solo la clave y el nombre, con el `If-Match` de la ETag leída: en 07, `PUT` cambia la clave y el nombre, y `/move` cambia el lugar. Un 412 avisa del cambio y ofrece recargar; un 403 dice que el área está fuera del alcance. |
| El movimiento | El panel `Move` de `DepartmentsPage` | Pide la nueva área de arriba entre las activas, sin el área misma ni las que cuelgan de ella, o "Ninguna" para dejarla como principal. Dice que el área se lleva todas las que cuelgan de ella y que el cambio aplica desde hoy. Va con `If-Match`. Si la API rechaza el área de arriba (400, por ejemplo con más de 10 niveles), el error se muestra en el campo. Un 409 `ReferenceInactive` (el área de arriba se desactivó) se dice en el campo y vuelve a leer el árbol; si el área elegida ya no se ofrece, el campo muestra "Ninguna" y eso es lo que se envía después, nunca el área desactivada. Con 412 o 404 avisa y vuelve a leer el árbol; también avisa con `DepartmentTreeBusy` y con 403. |
| La desactivación | El panel `Deactivate` de `DepartmentsPage` | Explica que un área nunca se elimina, que conserva su historial y que ya no se le agregan áreas debajo. Si el área tiene áreas activas debajo, el panel lo dice y no ofrece desactivar. Si la API encuentra una que se agregó en el intervalo (409 `DepartmentHasActiveChildren`), lo dice y vuelve a leer el árbol. Va con `If-Match`. La pantalla no tiene "eliminar", porque la API no tiene `DELETE`. |
| Configuración | `settings.ts` | Estructura va después de Red de la oficina, con `Organization.Manage`, en el orden de 09 §3.5. |

### Decisiones y `SUPUESTO:` (parte 8e-1)

- `SUPUESTO:` **El movimiento aplica hoy y no pide fecha.** 09 UX-094 dice que cada movimiento pide fecha efectiva, pero `/move` solo lleva `parentId`. Según la nota de BLK-F1-002 (§2), el movimiento con fecha llega cuando los reportes guarden la historia del árbol. Mientras tanto, el panel dice que el cambio aplica desde hoy.
- **El lugar de un área solo cambia con "Mover",** no en el formulario. Así el formulario y la API separan lo mismo: `PUT` cambia la clave y el nombre, y `/move` el lugar.
- `SUPUESTO:` **El árbol son listas anidadas, no un `role="tree"`.** Un lector de pantalla anuncia cada nivel y cuántos elementos tiene, y cada acción es un enlace o un botón con el nombre del área. Un árbol ARIA pide su propio manejo del teclado (flechas, expandir y contraer), y aquí no se contrae ningún nivel.
- `SUPUESTO:` **Las áreas se leen todas,** como los centros en 8c-2: el árbol necesita a todos los padres.
- **RF-ADM-005 todavía no se registra en el gate.** Su CA1 (un trabajador que pasó de Ventas a Marketing el 1-mar aparece en Ventas en los reportes de febrero) depende de la adscripción con vigencia y de los reportes, como dice la nota de BLK-F1-002.

### Trazabilidad (parte 8e-1)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-005 (el árbol de áreas) | `buildTree`, `flatten`, `subtreeOf`, `DepartmentsPage` | `Departments.test.tsx`: `RF_ADM_005_shows_each_department_under_its_parent_with_its_code_and_without_the_writes_to_whoever_only_reads_them` (las principales en orden, cada área dentro de su padre, la clave y "Desactivada", sin acciones para el auditor); el árbol con la ruta de cada área, el subárbol, el padre desconocido y un ciclo que no se repite; la tabla de `isValidDepartmentCode`. |
| RF-ADM-005 (agregar, renombrar y mover; sin borrar) | `DepartmentFormPage`, `Move`, `Deactivate` | `RF_ADM_005_adds_a_department_under_the_one_whose_row_led_there` (el área de arriba elegida, las opciones con su ruta, el borrador exacto con su llave y el área nueva en su lugar); el alta como principal; una clave mal formada no se envía; la clave tomada, el árbol demasiado profundo y el área de arriba inactiva en su campo, y el árbol ocupado; el cambio con `If-Match` sin el área de arriba; un 412 recarga y un 403 dice que está fuera del alcance; `RF_ADM_005_moves_a_department_with_all_that_hangs_from_it_and_never_under_itself` (sin el área ni las de abajo, `If-Match`, el subárbol en su nuevo lugar); el movimiento a principal y el rechazo de la API en el campo; un área de arriba que se desactivó deja el campo y el siguiente movimiento va con lo que muestra; un 412 vuelve a leer el árbol; `RF_ADM_005_deactivates_a_department_with_its_etag_and_never_deletes_it`; un área con áreas activas debajo no se ofrece y el 409 de la API se dice. |
| 07 (`Organization.View` para leer, `Organization.Manage` para escribir) | `App.tsx`, `DepartmentsPage` | `Departments.test.tsx`: el auditor ve el árbol sin acciones y el formulario le muestra "Sin acceso". |
| 09 §3.5 (Configuración) | `settings.ts` | `Departments.test.tsx`: la página de Configuración ofrece Estructura a RH. `App.test.tsx`: el orden de las pantallas de RH y del administrador. |
| El MINOR de Eduard0corona/ChecadorDigital#179 (el centro de `?centro=` entra al formulario solo si se ofrece) | `NewAllowedIpRangePage` | `OfficeNetwork.test.tsx`: con un `?centro=` que no está entre los centros activos, el campo queda en "Elige un centro", la validación pide uno y no sale nada; el que se elige después es el que se envía. |

## 7. Los equipos (parte 8e-2)

UX-094 tiene una pestaña **Equipos** con "nombre, responsable, miembros". RF-ADM-005 los define como equipos transversales con responsable: un trabajador puede estar en varios a la vez (D38), y el responsable no sustituye al jefe directo. La API es la de BLK-F1-002 (07 API-Admin-Organization): `GET` y `POST /teams`, `GET` y `PUT /teams/{teamId}`, y `GET` y `POST /teams/{teamId}/members` con `POST …/members/{employeeId}/end`.

| Qué | Dónde | Cómo |
|---|---|---|
| Las pestañas | `StructureTabs` | "Áreas" y "Equipos" en Estructura, como las de Horarios y Políticas. Las dos se leen con `Organization.View`. |
| La lista | `TeamsPage` en `/configuracion/estructura/equipos` | Los equipos por nombre, por páginas, con su responsable y su estado. Leer los nombres de los trabajadores pide `Organization.Manage` (07: `GET /employees`). Por eso quien solo tiene `Organization.View` ve "Asignado" y no el nombre. Quien tiene `Organization.Manage` ve el nombre, que se lee del resumen de la lista de trabajadores con `useTargetNames` (nunca `GET /employees/{id}`), y en cada equipo "Miembros" y "Editar", además de "Nuevo equipo". La pantalla no tiene desactivar ni eliminar, porque la API no tiene esas operaciones para un equipo. |
| El alta y el cambio | `TeamFormPage` en `…/equipos/nuevo` y `…/equipos/:teamId/editar` | Piden `Organization.Manage`. Los campos son el nombre y el responsable. El responsable puede quedar en "Sin responsable", en el que el equipo ya tiene ("Ana López, responsable actual") o en una persona activa que se busca por nombre o número con `WorkerSearch`, el mismo buscador de los miembros de un grupo de políticas. El alta va con su `Idempotency-Key` y el cambio con el `If-Match` de la ETag leída. La API responde así: un 412 avisa del cambio y ofrece recargar; un 409 `InvalidStateTransition` dice en el campo del responsable que la persona está dada de baja; un 404 lo dice en el mismo campo, porque un equipo nunca se borra y el único otro dato que la API busca es el responsable nuevo; y un 403 dice que el equipo o la persona están fuera del alcance (crear un equipo pide alcance sobre todo el tenant). |
| Los miembros | `TeamMembersPage` en `…/equipos/:teamId/miembros` | Pide `Organization.Manage`, como `GET /teams/{id}/members`. Muestra las membresías vigentes y las pasadas, con el primer día, el último, el estado ("Por empezar", "Vigente" o "Terminada") y "Terminar" en las vigentes. Un equipo inactivo no ofrece "Agregar trabajador". |
| Agregar y terminar | `AddTeamMemberPage` y `EndTeamMemberPage` | Igual que en los grupos de políticas (BLK-F1-005 5g-4). Agregar busca a la persona y pide el primer día, que por defecto es hoy según el reloj del servidor. Va con su `Idempotency-Key`. Un 409 `EffectiveDateConflict` va en el campo de la fecha, y `InvalidStateTransition`, `ReferenceInactive`, 403 y 404 se dicen con palabras. Terminar pide el último día y la API guarda el primer día fuera (`validTo`). La membresía queda en el historial (D38). |
| Lo compartido | `PolicyGroupMembersPage` | Las páginas de los equipos usan `membershipStatus`, `membersStateOf` (antes privada, ahora exportada), `WorkerSearch` y `serverToday` de los grupos de políticas. |

### Decisiones y `SUPUESTO:` (parte 8e-2)

- `SUPUESTO:` **Quien solo lee la estructura no ve el nombre del responsable.** 07 da los nombres de los trabajadores solo con `Organization.Manage`. Con `Organization.View`, el auditor y soporte ven que el equipo tiene responsable ("Asignado"), no quién es. Una lectura nueva de nombres para `Organization.View` sería un cambio a 07.
- **El responsable no tiene que ser miembro** (07 `TeamDraft`). La ayuda del campo lo dice. El responsable que el equipo ya tiene se puede conservar aunque esté dado de baja, porque la API solo revisa a un responsable nuevo.
- **El nombre del responsable viaja en la fila, no en las columnas.** Los nombres llegan después que los equipos. Si las columnas cambiaran con ellos, la tabla volvería a montar cada celda, incluido el enlace que la persona está por pulsar.
- `SUPUESTO:` **Las páginas de miembros copian las de los grupos de políticas** y comparten sus piezas. Una sola página para las dos APIs pediría pasar los textos y las llamadas como parámetros. Se puede unificar si llega un tercer tipo de membresía.

### Trazabilidad (parte 8e-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-005 (los equipos con responsable) | `TeamsPage`, `StructureTabs` | `Teams.test.tsx`: `RF_ADM_005_lists_each_team_with_its_leader_and_its_state_and_without_the_writes_or_the_names_of_workers_to_whoever_only_reads_them` (sin responsable, "Asignado", el estado inactivo, sin acciones y sin leer trabajadores); RH ve el nombre del responsable, "Miembros" y "Editar"; Equipos es una pestaña de Estructura junto a Áreas, con `aria-current`; la lista vacía. |
| RF-ADM-005 (crear y cambiar un equipo) | `TeamFormPage` | `RF_ADM_005_creates_a_team_with_a_leader_found_by_name_with_its_Idempotency_Key` (el borrador exacto, la llave y la búsqueda solo en los resúmenes de activos); el alta sin responsable; sin nombre no se envía; el cambio conserva al responsable actual con `If-Match`; quitar al responsable; la baja y el 404 del responsable nuevo en su campo; un 412 vuelve a leer el equipo; un 403 dice el alcance. |
| RF-ADM-005 y D38 (miembros con vigencia, en varios equipos) | `TeamMembersPage`, `AddTeamMemberPage`, `EndTeamMemberPage` | Las membresías con sus días y su estado, desde la lista de equipos; el equipo inactivo no ofrece agregar; agregar desde hoy con su llave y el mensaje en la lista; `EffectiveDateConflict` en la fecha y el equipo inactivo con palabras; terminar en el último día (la API recibe el día siguiente) con su llave; sin membresía vigente lo dice. |
| 07 (`Organization.View` para leer, `Organization.Manage` para escribir y para los miembros) | `App.tsx` | `Teams.test.tsx`: el formulario y los miembros muestran "Sin acceso" al auditor, que no lee `/members`. |
| El MINOR de Eduard0corona/ChecadorDigital#180 (WCAG 2.2, 2.5.3: el nombre accesible empieza con el texto visible) | `DepartmentsPage` | `Departments.test.tsx`: el enlace "Agregar debajo" se llama "Agregar debajo de Ventas", así que el control por voz lo encuentra por lo que muestra. |

## 8. Los jefes directos (parte 8e-3)

UX-094 tiene una pestaña **Jefes** con una "tabla trabajador → jefe con asignación masiva" y el error de ciclo "No se puede: Bruno ya es jefe de Ana". RF-ADM-009 pide un solo jefe directo vigente por trabajador, con historial (D38), y que la cadena nunca cierre un ciclo (CA1): si B es jefe de A, A no puede ser jefe de B. Quien no tiene jefe envía sus solicitudes a RH. La API es la de BLK-F1-002 (07 API-Admin-Organization): `GET` y `POST /employees/{employeeId}/manager`, con HR y ADM (`Organization.Manage`). El `POST` cierra la asignación anterior el día antes de la nueva y detecta los ciclos.

| Qué | Dónde | Cómo |
|---|---|---|
| La pestaña | `StructureTabs` | "Jefes" aparece junto a "Áreas" y "Equipos" solo para quien tiene `Organization.Manage` sobre otros, porque leer los jefes es leer a los trabajadores. La ruta `/configuracion/estructura/jefes` pide el mismo permiso: al auditor le muestra "Sin acceso" sin pedir nada a la API. |
| El trabajador | `ManagersPage` | La persona busca al trabajador por nombre o número con `WorkerSearch` (solo los resúmenes de los activos, nunca `GET /employees/{id}`). La página dice quién es el jefe vigente y desde qué día, o que no tiene y que sus solicitudes van a RH. La tabla muestra los jefes anteriores con su primer día, su último día y su estado. Si un jefe está fuera del alcance de la persona, la API no da su nombre (`managerDisplayName` nulo), y la página dice "Fuera de tu alcance" sin nombrarlo. |
| El cambio | `AssignForm` | La persona busca al nuevo jefe con un segundo `WorkerSearch`, con sus propias etiquetas ("Buscar al nuevo jefe"), y elige el primer día, que por defecto es hoy según el reloj del servidor. El formulario rechaza sin enviar a la misma persona, al jefe vigente y un día posterior a hoy. Lo demás lo decide la API: un 422 `ManagerCycleDetected` va en el campo del jefe con los dos nombres ("No se puede: Beto Ruiz ya es jefe de Ana López…"); un 409 `EffectiveDateConflict` va en el de la fecha; un 409 `ManagerTreeBusy` pide intentar de nuevo en unos segundos; y un 403, un 404 o un 409 `InvalidStateTransition` se dicen con palabras. Ante una respuesta que dependa del historial (el 422 `ManagerCycleDetected` y los 409 `InvalidStateTransition` y `EffectiveDateConflict`), la página vuelve a leer el historial del trabajador, porque otra persona pudo cambiarlo mientras la página mostraba uno anterior. El cambio va con su `Idempotency-Key`, que cubre al trabajador, al jefe y al día: un reintento del mismo cambio lleva la misma llave y otro cambio lleva otra. Al guardar, la página vuelve a leer el historial y lo dice con un mensaje de estado. |
| Lo compartido | `WorkerSearch`, `membershipStatus` | `WorkerSearch` acepta `labels` para nombrar la búsqueda y sus resultados cuando una página tiene dos. El estado de cada jefe usa `membershipStatus` de los grupos de políticas. |

### Decisiones y `SUPUESTO:` (parte 8e-3)

- `SUPUESTO:` **Un trabajador a la vez.** La API no tiene una lista de los jefes de todos los trabajadores ni una asignación masiva, así que la pestaña no puede mostrar la tabla trabajador → jefe de UX-094: se busca a una persona y se ven sus jefes. Queda como propuesta (abajo).
- `SUPUESTO:` **El cambio va hoy o antes.** La API rechaza un día futuro (`EffectiveDateConflict`), así que el formulario ya no lo envía, y la ayuda del campo dice que un cambio para un día futuro se registra ese día.
- **Un 409 `InvalidStateTransition` no afirma una causa** (MINOR de Eduard0corona/ChecadorDigital#182). La API lo responde cuando el trabajador o el jefe está dado de baja, cuando la persona elegida ya es el jefe vigente y cuando otra persona acaba de abrir la fila del trabajador. El mensaje nombra esas posibilidades, y el historial actualizado muestra cuál fue.
- **El ciclo se dice con nombres.** El mensaje sigue el de UX-094 con los nombres que la persona eligió. Agrega "directo o en la cadena de jefes", porque la API también lo rechaza cuando el trabajador es jefe del jefe del nuevo jefe.

### Trazabilidad (parte 8e-3)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-009 CA1 (el ciclo) | `AssignForm` | `Managers.test.tsx`: `RF_ADM_009_CA1_refuses_as_manager_of_a_worker_someone_the_worker_already_manages_and_says_why` (Beto es jefe de Ana; asignar a Ana como jefa de Beto muestra el mensaje con los dos nombres y no cambia nada). |
| RF-ADM-009 y D38 (un jefe vigente con historial; sin jefe va a RH) | `ManagersPage` | El jefe vigente con su primer día, el anterior con su último día y "Terminada", el jefe fuera del alcance sin nombre; sin jefe dice que va a RH; el jefe vigente fuera del alcance; la página lee solo los resúmenes y `/manager`. |
| 07 `POST /employees/{employeeId}/manager` | `AssignForm` | El cambio desde hoy con el borrador exacto y su llave, y el historial que termina al anterior; el reintento con la misma llave y otro cambio con otra; la misma persona, el jefe vigente, sin jefe y un día futuro no se envían; `EffectiveDateConflict`, `ManagerTreeBusy`, 403 e `InvalidStateTransition` con palabras; tras el 409 de una lista vieja (otra persona ya asignó ese jefe), el mensaje no afirma una baja y la página muestra el jefe vigente; el ciclo y el día rechazado vuelven a leer el historial, y `ManagerTreeBusy` no. |
| 07 (`Organization.Manage` para leer y cambiar jefes) | `App.tsx`, `StructureTabs` | "Jefes" es una pestaña de Estructura para RH, con `aria-current`; el auditor no la ve, y la ruta le muestra "Sin acceso" sin leer `/manager`. |

## 9. Los trabajadores (parte 8f-1)

UX-077 es la sección **Personas**: una tabla de trabajadores con filtros, "Nuevo trabajador" y, en otra pestaña, la activación. RF-ADM-006 pide los datos mínimos de un trabajador: número, nombres, apellidos, CURP opcional, correo o celular, razón social, centro, área, puesto, ingreso, antigüedad y los días en que cumple 16 y 18 si aún no los cumple (D36). Sus dos CA: sin correo ni celular se permite solo con canal kiosco y se advierte (CA1), y un número de empleado repetido en la razón social se rechaza (CA2). La API es la de BLK-F1-002 (07 API-Admin-Organization): `GET /employees` con `search`, `status` y `workSiteId`, y `POST /employees` con la persona, la relación laboral y la adscripción, ambos con `Organization.Manage` (HR y ADM).

| Qué | Dónde | Cómo |
|---|---|---|
| La lista | `PeoplePage` en `/personas` | La entrada del menú ya pedía `Organization.Manage` (8b); la ruta muestra la tabla en lugar de "Esta sección todavía no está lista". Muestra los trabajadores del alcance de la persona por apellido, por páginas, con su número, nombre, centro, área, puesto, cómo marca ("App y kiosco" o "Solo kiosco") y su situación. Los nombres del centro y del área salen de `GET /work-sites` y `GET /departments`. Viajan en la fila y no en las columnas, para que la tabla no vuelva a montar sus celdas cuando llegan. Un centro o un área que ya no está en la lista dice "no disponible", sin mostrar el identificador. Mientras los nombres se leen dice "Cargando…", y si su lectura falla dice "Sin leer" y un aviso ofrece reintentar, como en los centros (8d). |
| Los filtros | `PeoplePage` | La búsqueda por el inicio de un nombre o apellido, o por el número completo (`search`; la API nunca busca la CURP, el RFC ni el NSS, que no viajan en la URL). La situación: "Vigentes" por defecto, "De baja" o "Todos" (sin `status`). Y el centro (`workSiteId`). Sin resultados, la página dice que no hay trabajadores vigentes o que nadie coincide con los filtros. |
| El alta | `NewPersonPage` en `/personas/nuevo` | Pide `Organization.Manage`. Agrupa los campos en datos personales, contacto, menor de edad, relación laboral y adscripción. La razón social se elige entre las activas. El centro, entre los activos donde opera esa razón social, porque la API rechaza otro (409 `EmployerNotAtWorkSite`, O-3), y elegir otra razón social vacía el centro. El área se elige del árbol de áreas activas, con su ruta ("Operaciones › Almacén"). El ingreso empieza en hoy según el reloj del servidor y la periodicidad en "Semanal". Va con su `Idempotency-Key`. Al registrar, vuelve a la lista con un mensaje, que en un trabajador solo de kiosco lo repite. |
| CA1 (sin correo ni celular) | `NewPersonPage` | Mientras no hay correo ni celular, el formulario muestra la advertencia ("no podrá activar la app ni recibir avisos: solo marcará en un kiosco") y la casilla "Solo marcará en un kiosco". Sin marcarla no se envía. El celular cuenta como lo lee el esquema (`phoneOf`, sin espacios, guiones, puntos ni paréntesis): uno de solo signos no es celular y la casilla sigue a la vista. Con correo o celular la casilla desaparece y el borrador lleva `usesKioskOnly: false`, porque la API rechaza las dos cosas juntas. |
| CA2 y lo demás que decide la API | `NewPersonPage` | `DuplicateEmployeeNumber` va en el número, `DuplicateEmployeeCurp` en la CURP (con la indicación del reingreso) y `EmployerNotAtWorkSite` en el centro. Un 400 se reparte por campo según la ruta (`person.`, `employment.`, `assignment.`; `person.displayName` va con el primer apellido) y lo que no tiene campo queda en los mensajes. `ReferenceInactive` y 404 dicen que algo se desactivó o ya no existe, y vuelven a leer las razones sociales, los centros y las áreas. Lo elegido que al releerlas ya no se ofrece sale también del formulario y su campo lo dice (`useLeaveGoneChoice` en `app/choices.ts`), así que el siguiente envío nunca repite la razón social, el centro o el área desactivados. Un 403 dice que está fuera del alcance. |
| Las reglas compartidas | `person.ts` | `isValidCurp` es la regla de la API (`EmployeeVocabulary.IsCurp`): la forma de RENAPO, una fecha que exista con el siglo del carácter 17 y el dígito verificador. `isValidEmployeeNumber` y `isValidPhone` también son las de la API. `phoneOf` quita espacios, guiones, puntos y paréntesis, y a diez dígitos les antepone +52. El correo se revisa sin rigor (`isPlausibleEmail`), porque la API lo vuelve a revisar con su parser y su error llega al campo. |

### Decisiones y `SUPUESTO:` (parte 8f-1)

- `SUPUESTO:` **La tabla muestra lo que da el resumen de la API.** UX-077 pide también el jefe, la modalidad, la cuenta (invitado, activo, sin activar) y el convenio de cada trabajador. El resumen de `GET /employees` no los trae, y leerlos uno por uno haría una consulta por fila. La cuenta y el convenio llegan con BLK-F1-009 y con el bloque del convenio. El jefe y la modalidad quedan como propuesta (abajo).
- `SUPUESTO:` **Sin acciones masivas, sin "Importar" y sin la pestaña Activación.** Invitar, reenviar e imprimir credenciales son de BLK-F1-009. Importar es UX-079, que no está en este bloque. Asignar horario, política o grupo a varios ya se hace desde Horarios y Políticas.
- **El alta no pide el RFC, el NSS ni la restricción de horas extra.** UX-078 pone en los datos mínimos solo la CURP. La restricción de horas extra es un dato sensible (06: embarazo o lactancia, art. 166), así que el borrador la manda en `null` (la API guarda `false`). Los tres van en la ficha (8f-2).
- **Los días de 16 y 18 años se piden solo para quien aún no los cumple** (D36): el formulario rechaza un día que ya pasó, uno de 16 sin el de 18 y uno de 18 que no va después del de 16. La API los vuelve a revisar con el día de la zona del centro.
- `SUPUESTO:` **El límite de trabajadores del plan (RF-PLT-003 CA1) no se muestra.** La API todavía no lo aplica. Cuando lo haga, su error se dirá en el formulario.

### Trazabilidad (parte 8f-1)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-006 (la lista y los filtros) | `PeoplePage` | `People.test.tsx`: `RF_ADM_006_lists_the_current_workers_with_their_number_work_site_department_position_and_how_they_mark` (las celdas, "Sin dato", "Centro no disponible", "Solo kiosco", solo vigentes por defecto, solo los resúmenes); los filtros de situación, centro y búsqueda por número, con sus parámetros; vacío y sin coincidencias; con `GET /work-sites` en 500 la tabla dice "Sin leer" y reintentar trae los nombres; la página siguiente con su cursor; el auditor ve "Sin acceso" sin leer `/employees`. |
| RF-ADM-006 (el alta) | `NewPersonPage`, `person.ts` | `RF_ADM_006_registers_a_worker_with_their_relation_and_adscription_with_its_Idempotency_Key` (el borrador exacto: CURP y número en mayúsculas, celular en E.164, los centros de la razón social y el árbol de áreas); los campos obligatorios y los mal formados no se envían; el día de 18 ya pasado y la antigüedad después del ingreso; la CURP repetida, el centro rechazado y los errores 400 por campo y en los mensajes; `ReferenceInactive` vuelve a leer las opciones, y el centro que se desactivó sale del campo con su aviso y no se vuelve a enviar; 403; las tablas de `isValidCurp` (los casos de la API), `phoneOf` e `isValidEmployeeNumber`. |
| RF-ADM-006 CA1 | `NewPersonPage` | `RF_ADM_006_CA1_registers_a_worker_without_email_nor_phone_only_after_confirming_the_kiosk_and_warns_why` (la advertencia, sin confirmar no se envía, confirmado va con `usesKioskOnly: true` y el mensaje lo repite); con correo la casilla desaparece y va `false`. |
| RF-ADM-006 CA2 | `NewPersonPage` | `RF_ADM_006_CA2_says_in_its_field_that_the_employee_number_is_already_used_in_the_employer` (el 409 en el campo del número, con el foco ahí y sin salir del formulario). |
| 07 (`Organization.Manage` para leer y registrar trabajadores) | `App.tsx` | El auditor ve "Sin acceso" en la lista y en el alta. |

## 10. La ficha del trabajador (parte 8f-2)

UX-078 reúne "todo lo de una persona en un lugar, con historial por fecha efectiva" en pestañas. Esta parte trae las dos primeras: **Datos** y **Laboral**. La API es la de BLK-F1-002 (07 API-Admin-Organization): `GET /employees/{employeeId}`, `PUT /employees/{employeeId}` con `If-Match`, y `GET /employees/{employeeId}/manager`.

| Qué | Dónde | Cómo |
|---|---|---|
| La ficha | `PersonPage` en `/personas/:employeeId` (Datos) y `/personas/:employeeId/laboral` (Laboral) | Pide `Organization.Manage`, como la lista. Se abre desde el nombre de cada fila de Personas. El encabezado dice el nombre corto, el número y la situación. Las pestañas son enlaces (`NavLink`) dentro de una navegación con nombre ("Secciones de la ficha"), así que cada una tiene su dirección y el botón Atrás funciona. Con 404 dice que el trabajador no existe; con 403, que está fuera del alcance; con otro error, ofrece reintentar. |
| Datos | `PersonDataForm` | Los datos de la persona: nombres, apellidos, nombre corto, correo, celular, CURP, RFC, NSS, los días en que cumple 16 y 18, y la restricción de horas extra. Comparte las reglas del alta (`personFields.ts`: forma de la CURP, celular en E.164, kiosco de CA1, días de menor). El RFC es el de una persona física (13 caracteres, la regla de la API) y el NSS lleva 11 dígitos. `PUT` reemplaza la persona entera, así que el borrador lleva todos los campos; un campo vacío va en `null`. Guarda con `If-Match` y la ETag leída; con éxito, la ficha toma la versión guardada (y su ETag nueva) y la lista se vuelve a leer. Con 412 avisa que alguien cambió al trabajador y ofrece recargar. `DuplicateEmployeeCurp` va en la CURP; un 400 se reparte por campo; 404 y 403 se dicen en su lugar. |
| CA1 al editar (sin correo ni celular) | `PersonDataForm`, `KioskConfirmation` | Igual que en el alta: quitar el correo y el celular (o dejar en el celular solo signos, que `phoneOf` vacía, como en el esquema) muestra la advertencia y la casilla "Solo marcará en un kiosco", y sin marcarla no se envía. `KioskConfirmation` es el mismo componente en los dos formularios. |
| Los días de menor al editar | `personFields.ts` | Un día que el trabajador ya tiene se conserva aunque ya pasó (la API acepta el guardado sin cambio, `MinorDatesPassed`); uno nuevo o cambiado debe ir después de hoy. |
| Laboral | `PersonWork` | Solo lee. La relación laboral: razón social, número, ingreso, antigüedad reconocida, periodicidad, puesto de confianza y, si hay baja, el último día laborado; si es menor, "Menor de edad: cumple 18 el dd/mm/aaaa" (D36). La adscripción de hoy: centro, área, puesto y desde qué día. Y el jefe directo vigente (D38), con el enlace "Cambiar en Jefes" a la pestaña de 8e-3. Los nombres de la razón social, el centro y el área se leen cada uno con su `GET`; mientras llegan dicen "Cargando…", y si una lectura falla dicen "No se pudo leer" con un botón que vuelve a leer solo ese dato. |

### Decisiones y `SUPUESTO:` (parte 8f-2)

- `SUPUESTO:` **Las otras pestañas de UX-078 llegan con sus bloques.** Modalidad y horario, Jornadas, Vacaciones, Ausencias, Documentos y consentimientos, y Dispositivos y kiosco dependen de pantallas y API de bloques posteriores. La política efectiva de un trabajador ya se consulta en Políticas (5g-5). Movimientos es la 8f-4.
- `SUPUESTO:` **El nombre corto se muestra vacío cuando es el que la API pone por defecto** ("nombres y primer apellido"). Así, guardar sin tocarlo manda `null` y la API lo vuelve a calcular si cambian los nombres; uno escrito a mano se conserva.
- **El RFC, el NSS y la restricción de horas extra van en Datos**, como dijo 8f-1: el alta no los pide. La restricción es un dato sensible (06: embarazo o lactancia, art. 166) y va en su propio grupo, con su explicación.
- **Laboral no cambia nada todavía.** El cambio de adscripción con fecha efectiva (8f-3) y los movimientos (8f-4) cierran un periodo y abren otro, nunca sobrescriben (UX-078, "cambios con fecha efectiva"). El jefe se cambia en Jefes (8e-3), que ya lo hace con vigencia.
- **Cada nombre de Laboral se lee por su identificador**, no de las listas completas: la ficha muestra tres nombres y una lista de razones sociales, centros o áreas sería leer de más.

### Trazabilidad (parte 8f-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-006 (los datos de la persona, con historial) | `PersonPage`, `PersonDataForm`, `personFields.ts` | `PersonRecord.test.tsx`: la ficha se abre desde la lista; guarda con `If-Match` el borrador exacto (celular en E.164, nombre corto en `null`, RFC, NSS y restricción de horas extra) y el siguiente guardado va con la ETag nueva; un RFC, un NSS o una CURP mal formados no se envían; un día de menor guardado se conserva y uno nuevo que no va después de hoy se rechaza; 412 avisa y recarga; la CURP repetida en su campo y un 400 por campo; 404 y 403; la tabla de `isValidNss`. |
| RF-ADM-006 CA1 (al editar) | `PersonDataForm`, `KioskConfirmation` | `RF_ADM_006_CA1_asks_to_confirm_the_kiosk_when_the_email_and_the_phone_are_removed`; `RF_ADM_006_CA1_still_asks_about_the_kiosk_when_an_edited_phone_has_signs_alone`. |
| UX-078 Laboral (D36, D38) | `PersonWork` | `PersonRecord.test.tsx`: la relación laboral, la adscripción de hoy y el jefe vigente con el enlace a Jefes; la baja con su último día, sin jefe y sin área; un nombre que no se pudo leer ofrece volver a leer solo ese dato. |
| 07 (`Organization.Manage` para la ficha) | `App.tsx` | El auditor ve "Sin acceso" sin leer `/employees`. |

## 11. El historial y el cambio de adscripción (parte 8f-3)

UX-078 pide "cambios con fecha efectiva (nunca sobrescribir historial)". Esta parte agrega a Laboral el historial de adscripciones y el cambio de adscripción. La API es la de BLK-F1-002 (07 API-Admin-Organization): `GET` y `POST /employees/{employeeId}/assignments`. El `POST` cierra la adscripción abierta el día anterior al nuevo (su `validTo` es el nuevo `validFrom`, exclusivo) y abre la nueva; ninguna se reescribe.

| Qué | Dónde | Cómo |
|---|---|---|
| El historial | `AssignmentHistory` en `PersonWork` | Una tabla bajo la adscripción de hoy, con su `caption` ("Adscripciones de Ana López con los días de cada una"): desde, último día (el día antes del `validTo` exclusivo, o "Sin fin"), centro, área, puesto y situación ("Por empezar", "Vigente" o "Terminada", según el día de hoy en la zona IANA del centro de esa fila, con el reloj del servidor: la zona con la que la API decide la adscripción de hoy, así que cerca de la medianoche el historial y la adscripción de arriba no se contradicen). Los nombres del centro y del área se leen por su identificador, como en 8f-2. Mientras llega dice "Cargando…"; si la lectura falla, ofrece reintentar. |
| El enlace | `PersonWork` | "Cambiar adscripción" aparece con un trabajador activo que tiene relación laboral, adscripción de hoy y una adscripción abierta en el historial. La baja cierra la abierta en cuanto se registra (`TerminateAsync`), aunque el último día laborado todavía no llegue, así que a quien tiene una baja programada o ya salió no se le ofrece (8f-4). |
| El cambio | `AssignmentChangePage` en `/personas/:employeeId/laboral/adscripcion` | Pide `Organization.Manage`. Parte de la adscripción abierta (la del historial sin `validTo`, que puede ser una que todavía no empieza) y pide desde qué día, el centro, el área y el puesto. El día debe ir después del primer día de la abierta (07: `EffectiveDateConflict`); puede ser un día que todavía no llega. La regla de no ir después del último día laborado es defensiva, igual que en `ReassignAsync`: con una baja registrada ya no hay adscripción abierta que cambiar. Una adscripción igual a la abierta no se envía. El centro se elige entre los activos donde opera la razón social del trabajador (O-3: la API responde `EmployerNotAtWorkSite` a otro) y el área entre las activas, con su ruta. Los `<select>` muestran el valor del formulario aunque sus opciones lleguen después, así que la pantalla y el envío coinciden. Va con su `Idempotency-Key`. Con éxito vuelve a Laboral, dice desde qué día cambió y vuelve a leer la ficha, el historial y la lista de Personas. |
| Los errores | `AssignmentChangePage` | `EffectiveDateConflict` va en el día y vuelve a leer el historial (otra persona pudo cambiarlo). Si lo cambió, la abierta es otra y el formulario se vuelve a montar para ella; lo que la persona escribió y el aviso del día se conservan, porque la página los guarda fuera del formulario. `EmployerNotAtWorkSite` va en el centro. `ReferenceInactive` lo dice arriba y vuelve a leer centros y áreas; el que ya no se ofrece sale del formulario y su campo lo dice (`useLeaveGoneChoice`). Un 400 va por campo; 404 dice que el trabajador no existe y 403 que está fuera del alcance. |
| Sin adscripción abierta | `AssignmentChangePage` | A un trabajador dado de baja, sin relación laboral o sin adscripción abierta, la página le dice que no hay adscripción vigente que cambiar y no ofrece el formulario. |

### Decisiones y `SUPUESTO:` (parte 8f-3)

- **El cambio parte de la adscripción abierta, no de la de hoy.** Si ya hay un cambio programado, el siguiente va después de ese: es lo que la API acepta, y así el historial se lee en orden.
- `SUPUESTO:` **El historial se lee entero en una tabla**, sin páginas: 07 lo devuelve completo (`AssignmentHistory`) y un trabajador tiene pocas adscripciones.
- **El jefe directo no se cambia aquí:** tiene su propia vigencia en Jefes (8e-3, D38), y la razón social solo cambia con una transferencia (8f-5).
- **"Hoy" sigue el reloj del servidor**, nunca el del navegador. La situación de cada fila del historial usa la zona del centro de esa fila, como la API (invariante 8, como señaló la revisión); mientras se lee el centro dice "Cargando…" y, si no se puede leer, usa la zona del navegador. El día que el formulario propone es el del servidor (`serverToday`), como en Jefes y en Políticas; la API lo vuelve a revisar.

### Trazabilidad (parte 8f-3)

| Requisito | Código | Prueba |
|---|---|---|
| UX-078 (cambios con fecha efectiva; el historial no se sobrescribe) | `AssignmentChangePage`, `AssignmentHistory` | `PersonRecord.test.tsx`: el cambio de centro y puesto desde un día que todavía no llega, con su llave y el borrador exacto; el historial muestra la vigente cerrada el día anterior y la nueva "Por empezar"; a las 05:30 UTC del 6-dic, en un centro de Monterrey, la que empieza ese día sigue "Por empezar" y la anterior "Vigente"; un día que no va después del primero de la vigente y una adscripción igual no se envían. |
| O-3 y RF-ADM-006 (el centro donde opera la razón social) | `AssignmentChangePage` | `PersonRecord.test.tsx`: solo los centros activos de la razón social del trabajador; `EmployerNotAtWorkSite` en el centro. |
| Los errores de la API | `AssignmentChangePage` | `PersonRecord.test.tsx`: `EffectiveDateConflict` en el día y el historial se vuelve a leer; si otra persona cambió el historial, el formulario conserva el centro, el puesto y el aviso del día; un 400 por campo; 403 fuera del alcance; tras `ReferenceInactive` el centro desactivado sale del formulario, el campo lo dice y el siguiente envío lleva el que se eligió. |
| La baja y el permiso | `PersonWork`, `AssignmentChangePage`, `App.tsx` | `PersonRecord.test.tsx`: sin enlace para un trabajador dado de baja ni para uno con la baja programada (su adscripción ya está cerrada), y su página dice que no hay adscripción que cambiar; el auditor ve "Sin acceso" sin leer `/employees`. |

## 12. La baja (parte 8f-4)

UX-078 pone en **Movimientos** la baja, la transferencia y el reingreso, y pide para la baja "diálogo con fecha efectiva y motivo, y lista de consecuencias" (RF-ADM-015). Esta parte trae la pestaña y la baja; la transferencia y el reingreso son la 8f-5. La API es la de BLK-F1-002 (§5): `POST /employees/{employeeId}/terminate` con el último día laborado y el motivo.

| Qué | Dónde | Cómo |
|---|---|---|
| La pestaña | `PersonMoves` en `/personas/:employeeId/movimientos` | La tercera pestaña de la ficha, con `Organization.Manage`. Con una relación vigente explica la baja y ofrece "Dar de baja". Con una relación cerrada dice el último día laborado y el motivo; mientras la API todavía cuenta al trabajador activo, dice que la baja está programada (el trabajador sigue activo hasta ese día en la zona de su centro, BLK-F1-002 §5). Lo decide el estado que da la API, no el día del navegador (MINOR 4811221335 de Eduard0corona/ChecadorDigital#186, en la parte 8f-5). Una relación que cerró una transferencia dice "Transferencia a otra razón social". |
| La baja | `TerminationPage` en `…/movimientos/baja` | Pide el último día laborado y el motivo. El día va el del ingreso o el del inicio de la adscripción sin fin, o después (07: `EffectiveDateConflict`; el historial no se reescribe), y puede ser un día que todavía no llega. El motivo es uno del catálogo de la API (`TerminationReasons`): Renuncia, Despido, Mutuo acuerdo, Fin de contrato por tiempo u obra determinados, Jubilación o pensión, Fallecimiento u Otro; la pantalla dice que es una categoría para reportes, no la calificación legal. Va con su `Idempotency-Key`. Con éxito vuelve a Movimientos, dice el último día y vuelve a leer todo lo que la baja cambia: el trabajador, la lista, sus adscripciones, los jefes y los equipos. |
| Las consecuencias | `Consequences` | Antes de enviar, y con los días del último día elegido: desde el día siguiente ya no marca (RF-ADM-015 CA1, `GetPunchContext`); su adscripción, sus equipos, sus grupos de políticas y su jefe directo terminan ese día; una entrada programada a un equipo o a un grupo después de ese día se descarta, porque nunca aplicó (`EndMembershipsAsync`); quienes lo tienen como jefe se quedan sin jefe desde el día siguiente y hay que asignarles otro en Jefes; sus datos, sus marcajes y el historial de lo que ya aplicó se conservan; y una baja registrada no se mueve ni se repite. Los grupos de políticas y las entradas descartadas se agregaron en la parte 8f-5 (MINOR 4811216945 de Eduard0corona/ChecadorDigital#186). |
| Los errores | `TerminationPage` | `EffectiveDateConflict` va en el día y vuelve a leer las adscripciones. `InvalidStateTransition` dice que alguien registró la baja mientras tanto. `ManagerTreeBusy` pide intentar de nuevo. Un 400 va por campo; 404 dice que el trabajador no existe y 403 que está fuera del alcance. A un trabajador que ya tiene baja, o sin relación laboral, la página se lo dice y no ofrece el formulario. |

### Decisiones y `SUPUESTO:` (parte 8f-4)

- `SUPUESTO:` **La lista de consecuencias dice solo lo que el sistema hace hoy.** UX-078 también lista la entrada a la app y al kiosco, el celular que se desvincula, las solicitudes futuras que se cancelan, las vacaciones proporcionales y la constancia de jornada. Llegan con sus bloques (BLK-F1-002 §5: identidad y dispositivos desde BLK-F1-009, F2 y los reportes), y cada uno agrega su línea cuando exista. Decir hoy que pasan sería falso. Cambio a docs propuesto.
- **La baja es una página, no un diálogo.** UX-078 dice "diálogo"; la página da el mismo paso (día, motivo y consecuencias antes de confirmar) con su dirección y el botón Atrás, como el cambio de adscripción. El botón de enviar es el de acción destructiva.
- **El día no viene propuesto.** El último día laborado tiene efecto legal: la persona lo escribe, y las consecuencias aparecen con sus días hasta que el día es válido.
- **El día más temprano es el ingreso o el inicio de la adscripción sin fin, el más tardío de los dos.** Es lo que la API acepta; un cambio de adscripción programado nunca se borra (BLK-F1-002 §5).
- `SUPUESTO:` **Corregir o cancelar una baja queda fuera**, como en la API (BLK-F1-002 §5: "queda para cuando una pantalla lo pida"). La pantalla lo advierte antes de enviar.
- **RF-ADM-015 todavía no se registra en el gate:** su CA1 se prueba en el marcaje (BLK-F1-002 2e-4) y su CA2 necesita las exportaciones (BLK-F1-029). Ninguna prueba lleva el prefijo `RF_ADM_015_CAn_`.

### Trazabilidad (parte 8f-4)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-015 (la baja con fecha y motivo) | `TerminationPage`, `PersonMoves` | `PersonRecord.test.tsx`: la baja desde Movimientos con su llave y el borrador exacto, las consecuencias con sus días, y la ficha que vuelve a leerse como "Baja" con el día y el motivo; una baja futura queda programada y el trabajador sigue vigente; un día antes de la adscripción sin fin y una baja sin motivo no se envían. |
| UX-078 (lista de consecuencias) | `Consequences` | `PersonRecord.test.tsx`: sin día dice que se elija; con día, las seis líneas con el día siguiente y el último día. |
| Los errores de la API | `TerminationPage` | `PersonRecord.test.tsx`: `EffectiveDateConflict` en el día y las adscripciones se vuelven a leer; `ManagerTreeBusy`; un 400 por campo; `InvalidStateTransition`; 403 fuera del alcance. |
| La baja ya registrada y el permiso | `PersonMoves`, `TerminationPage`, `App.tsx` | `PersonRecord.test.tsx`: el último día y el motivo sin "Dar de baja", y su página dice que ya tiene baja; la relación cerrada por una transferencia; el auditor ve "Sin acceso" sin leer `/employees`. A las 05:30 UTC del 6-dic, con el último día el 5-dic, la pestaña dice "baja programada" si la API cuenta al trabajador activo y "Último día laborado" si no (parte 8f-5). |

## 13. La transferencia y el reingreso (parte 8f-5)

UX-078 completa **Movimientos** con la transferencia y el reingreso (RF-ADM-015: "Reingreso: nueva `Employment` ligada al mismo trabajador (RH decide la antigüedad). Transferencia de razón social o centro con fecha efectiva"). La API es la de BLK-F1-002 (§5): `POST /employees/{employeeId}/transfer` y `POST /employees/{employeeId}/rehire`.

| Qué | Dónde | Cómo |
|---|---|---|
| Movimientos | `PersonMoves` | Con una relación vigente ofrece la baja y "Transferir a otra razón social"; el texto manda a "Cambiar adscripción" (Laboral) para un cambio de centro, área o puesto. Con una relación cerrada, también con baja programada, dice el último día y el motivo y ofrece "Registrar reingreso". |
| La transferencia | `TransferPage` en `…/movimientos/transferencia` | Dice la razón social de hoy y pide la fecha efectiva, la razón social nueva (las otras activas), el número de empleado, si conserva la antigüedad, la periodicidad, el puesto de confianza y la adscripción nueva (los centros activos de la razón social elegida, el área y el puesto). La fecha va después del primer día de la adscripción vigente (07: `EffectiveDateConflict`). La relación de hoy termina el día anterior con el motivo "Transferencia a otra razón social" (O-1). |
| El reingreso | `RehirePage` en `…/movimientos/reingreso` | Dice el último día laborado y pide la fecha de reingreso (después de ese día), la razón social (cualquiera activa), el número, la antigüedad reconocida (opcional, no después del reingreso), la periodicidad, el puesto de confianza y la adscripción. Propone lo de antes cuando sigue disponible: la razón social, el número, la periodicidad, el puesto de confianza, el centro, el área y el puesto de la última adscripción. |
| Al guardar | `MoveForm` | Va con su `Idempotency-Key`. Con éxito vuelve a Movimientos, dice desde qué día y vuelve a leer al trabajador, la lista, las adscripciones y los jefes. |
| Los errores | `MoveForm` | `DuplicateEmployeeNumber` va en el número y `EmployerNotAtWorkSite` en el centro. `EffectiveDateConflict` va en la fecha y vuelve a leer al trabajador y sus adscripciones. `InvalidStateTransition` dice que alguien registró otro movimiento mientras tanto. `ReferenceInactive` y 404 vuelven a leer las razones sociales, los centros y las áreas, y lo que se desactivó sale del formulario con su mensaje. Un 400 va por campo (`employment.*`, `assignment.*` o el campo de la transferencia), y 403 dice que está fuera del alcance. |

### Decisiones y `SUPUESTO:` (parte 8f-5)

- **La transferencia es a otra razón social.** A la misma razón social, la API la trata como un cambio de adscripción y rechaza los campos de la relación; ese cambio ya vive en Laboral (8f-3). La pantalla no ofrece la razón social de hoy y manda a "Cambiar adscripción". Cambio a docs propuesto.
- **La antigüedad de una transferencia no tiene valor por defecto.** RF-ADM-015 dice que RH decide la antigüedad, y 06 dice que la relación nueva conserva la `SeniorityDate` "si RH lo indica". La API la pide (400 `keepSeniority`), y la pantalla también: dos opciones sin ninguna marcada.
- **La antigüedad de un reingreso es opcional.** Vacía, cuenta desde el reingreso, como en la API (`seniorityDate` nulo). RH escribe un día anterior cuando reconoce la de antes.
- **La fecha viene propuesta:** hoy, o el primer día que la API acepta si hoy no lo es. Así lo hace el cambio de adscripción. La baja no propone su día porque desde el siguiente el trabajador ya no marca; una transferencia o un reingreso abren una relación y la persona revisa la fecha en el mismo formulario.
- **Una baja programada permite el reingreso y no la transferencia**, como la API: la relación ya tiene fecha de término, y un regreso es un reingreso (BLK-F1-002 §5).
- **Las listas se leen completas antes del formulario**, como en la baja y en el cambio de adscripción. Así lo propuesto (la razón social, el centro y el área de antes) se ofrece solo si sigue activo, y un `<select>` nunca muestra un valor sin su opción.
- **RF-ADM-015 todavía no se registra en el gate** (§12): su CA2 necesita las exportaciones (BLK-F1-029).

### Trazabilidad (parte 8f-5)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-015 (la transferencia con fecha efectiva) | `TransferPage`, `MoveForm`, `PersonMoves` | `PersonRecord.test.tsx`: la transferencia desde Movimientos solo a otra razón social activa, con los centros de la elegida, sin enviar hasta que RH decide la antigüedad, con su llave y el borrador exacto; la ficha vuelve a leerse con la relación nueva vigente; una fecha que no va después de la adscripción vigente, sin razón social, centro ni antigüedad, no se envía. |
| RF-ADM-015 (el reingreso; RH decide la antigüedad) | `RehirePage`, `MoveForm`, `PersonMoves` | `PersonRecord.test.tsx`: el reingreso desde Movimientos con lo de antes propuesto, la antigüedad reconocida, su llave y el borrador exacto, y la ficha que vuelve a leerse como "Vigente"; un reingreso el último día laborado y una antigüedad posterior al reingreso no se envían; una baja programada ofrece el reingreso. |
| Los errores de la API | `MoveForm` | `PersonRecord.test.tsx`: en la transferencia, el número repetido, el centro de otra razón social, `EffectiveDateConflict` con las adscripciones vueltas a leer, un 400 de `keepSeniority` e `InvalidStateTransition`; en el reingreso, `EffectiveDateConflict`, los 400 con `employment.*` y `assignment.*`, `ReferenceInactive` con las listas vueltas a leer, e `InvalidStateTransition`. |
| Cada movimiento con su estado, y el permiso | `MovePage`, `App.tsx` | `PersonRecord.test.tsx`: la transferencia de una relación cerrada y el reingreso de una vigente se rechazan sin formulario, y Movimientos no los ofrece; sin otra razón social activa la transferencia lo dice; el auditor ve "Sin acceso" en las dos sin leer `/employees`. |

## 14. Las personas del tenant para los roles (parte 8g-1)

UX-098 (Roles y usuarios) pide la pestaña **Usuarios**: cada persona con sus roles como chips con alcance y vigencia, y el estado de su MFA (RF-ADM-011). La API de roles (`/role-assignments`, BLK-F1-002 2e-2) nombra a una persona solo por su `userId`, y la API no tenía cómo listar a las personas del tenant ni sus roles de una vez: las cuentas viven en el esquema `identity`, que solo escribe `jornada_identity` y del que la API leía solo las membresías (05 §4.4). Esta parte agrega esa lectura y solo toca el backend y el cliente generado; la pantalla llega en 8g-2.

| Qué | Dónde | Cómo |
|---|---|---|
| La vista | `identity.TenantMemberDirectory` (migración `TenantMemberDirectory`, `TenantMemberDirectoryEntry`) | Une `TenantMembership` con `User`. Da solo el tenant, la persona, su nombre visible, el estado de su membresía, su trabajador vinculado y si su cuenta tiene un segundo factor (`TwoFactorEnabled` o una passkey en `UserPasskey`). Nunca da el correo, el celular, la contraseña, el sello de seguridad ni las llaves. |
| El permiso en la base | `db/security/050_identity.sql` | `jornada_app_role` recibe solo `SELECT` sobre la vista. La vista y las tablas tienen el mismo dueño, así que el encadenamiento de propiedad le deja leerla sin `SELECT` sobre `User` ni `UserPasskey`. Leer esas tablas sigue negado (229), igual que escribir a través de la vista. El Worker también la lee, porque `jornada_worker_role` es miembro de `jornada_app_role` (`020_roles.sql`: el Worker hace todo lo que hace la API), y tampoco lee `User`. |
| El puerto | `ITenantMembers.FindAsync` y `ListAsync` (`TenantMembers` en Jornada.Api) | Filtran por el tenant del alcance, porque `identity` no tiene RLS (06 §4.2). La búsqueda toma el inicio del nombre o el de una de sus palabras, y un comodín de `LIKE` cuenta como un carácter más. El orden es por nombre y luego por id, con el cursor de nombre (`NameCursor`). |
| Los roles de cada persona | `UserViews.RolesAsync` | Una consulta por página a `org.RoleAssignment` (con RLS) trae las asignaciones vigentes o programadas de las personas de la página: no revocadas, sin último día o con uno de hoy en adelante. Van en `roles` con la misma vista de `/role-assignments`. Las terminadas y las revocadas quedan solo en `/role-assignments`, para la revisión de accesos. |
| Los endpoints | `GET /users` y `GET /users/{userId}` (`UserEndpoints`, API-Admin-Policies) | Piden `Role.Manage`, como `/role-assignments` (ADM). Los parámetros son `search`, `status` (Invited, Active, Suspended o Revoked), `limit` y `cursor`. Sin `status` vienen todas las personas, también quien salió, para la revisión de accesos. Una persona que nunca perteneció al tenant da 404 (07 §2.4). |
| El cliente | `packages/api-client` | Orval regenera `usersList`, `usersGet` y sus esquemas (`UserView`, `UserPage`). |

### Decisiones y `SUPUESTO:` (parte 8g-1)

- `SUPUESTO:` **07 no tiene `/users`.** Es la lectura que UX-098 necesita para nombrar a las personas de `/role-assignments`. Queda propuesta para API-Admin-Policies con `UserView` (`id`, `displayName`, `status`, `hasMfa`, `employeeId`, `roles`).
- `SUPUESTO:` **La API lee una vista de `identity`.** 05 §4.4 dice que la API lee solo las membresías. La vista da lo mínimo para administrar roles, nunca el contacto ni las credenciales, y su permiso es solo de lectura. Queda propuesta para 05 §4.4.
- **El nombre es el de la cuenta** (`identity.User.DisplayName`), uno por persona en todos sus tenants. El del trabajador vive en su ficha, y quien no es trabajador (un auditor externo) también tiene cuenta.
- **Los roles vigentes y programados van en la persona.** UX-098 los muestra como chips en la tabla, y leerlos con `GET /role-assignments?userId=` haría una consulta por fila. El historial completo sigue en `/role-assignments`.
- **Quien salió sigue en la lista**, con su estado: la revisión de accesos de UX-098 necesita nombrar a quien tuvo un rol.
- **El gate expand/contract lee `ToView`.** La entidad de la vista es la primera del repo sobre una vista (`ToTable((string)null)` y `ToView`), y `tools/check_expand_contract.py` no la conocía: su autoprueba exige que cada snapshot real se lea sin llamadas desconocidas. Ahora guarda las columnas de esa entidad con el nombre de la vista, como si fuera una tabla: un contract que nombre la vista sigue cubierto. Las columnas de las tablas que la vista lee las sigue desde la 8g-2 (§15). Prueba: `test_an_entity_on_a_view_keeps_its_columns_under_the_view`.

### Trazabilidad (parte 8g-1)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-011 (las personas a quienes se asigna un rol, con su MFA) | `ListUsersHandler`, `GetUserHandler`, `TenantMembers` | `UserEndpointsTests`: `RF_ADM_011_the_administrator_of_the_roles_lists_the_people_of_the_tenant_by_name_never_their_contact`. Cubre el orden por nombre y la ausencia de la persona de otro tenant. Revisa los campos exactos, sin correo ni celular, el trabajador vinculado, el segundo factor y los roles: el vigente y el programado sí, el terminado y el revocado no. También la búsqueda por inicio de palabra, el comodín, el filtro de estado, el cursor y sus filtros, los 400, quien salió con su nombre y el 404 de otro tenant. |
| 07 (`Role.Manage` para leer a las personas) | `UserEndpoints` | `Only_who_manages_the_roles_lists_the_people`: RH y el trabajador reciben 403, también sobre su propia fila. |
| SEC-004 y 05 §4.4 (la API lee lo mínimo de `identity`) | la vista, `050_identity.sql` | `IdentitySchemaTests`: `SEC_004_only_the_identity_role_writes_the_schema_and_the_api_reads_just_the_memberships_and_the_directory` (la API lee la vista y no `User`, `UserPasskey` ni la escritura; el Worker la hereda de la API y tampoco lee `User`), y `The_directory_of_a_tenant_gives_the_name_the_membership_the_employee_and_the_second_factor_never_the_contact` (las columnas exactas y el segundo factor por app o por passkey). |
| TST-050 (aislamiento y matriz de roles) | `OperationFixtures` | `Users_List` y `Users_Get`. |

## 15. Los roles y los usuarios (parte 8g-2)

UX-098 (Roles y usuarios) tiene la pestaña **Usuarios**: cada persona con sus roles como chips con alcance y vigencia, y el estado de su segundo factor (RF-ADM-011). Esta parte trae esa pestaña y la ficha de roles de una persona, solo para leer; asignar y revocar son la 8g-3. La API es la de 8g-1 (`GET /users` y `GET /users/{userId}`) y la de BLK-F1-002 2e-2 (`GET /role-assignments?userId=`).

| Qué | Dónde | Cómo |
|---|---|---|
| La entrada | `settings.ts`, `App.tsx` | "Roles y usuarios" aparece en Configuración solo para quien tiene `Role.Manage` (el administrador), como pide la API. Las rutas `/configuracion/roles` y `/configuracion/roles/:userId` piden el mismo permiso: a RH le muestran "Sin acceso" sin pedir nada a la API. |
| Usuarios | `UsersPage` | Una tabla con la persona (enlace a su ficha), sus roles como chips, el estado de su cuenta y su segundo factor ("Activo" o "Sin segundo factor"). Busca por el inicio del nombre o de una de sus palabras y filtra por estado ("Activas" por defecto, "Invitadas", "Suspendidas", "Revocadas" o "Todas"). Lee por páginas de 200 con "Ver más personas". Sin personas o sin coincidencias lo dice con su propio texto. |
| Los chips | `RoleChips` | Cada chip dice el rol, su alcance y, si los acotan, sus días: "Nómina · Toda la organización · desde el 01/01/2027" para uno programado, o "… · hasta el 31/12/2026" para uno con último día. Cada chip es texto plano, así que un lector de pantalla lo lee completo. Sin roles dice "Sin roles". |
| El alcance en palabras | `useScopeLabel` (`roles.ts`) | "Toda la organización", "Sus propios registros", o el tipo y el nombre de la unidad ("Centro Planta Monterrey", "Área Almacén"). Las razones sociales, los centros, las áreas y los equipos se leen completos, activos e inactivos, porque un rol puede conservar una unidad que se desactivó. Mientras llegan, el nombre dice "cargando…"; si una lectura falla, dice "sin leer" y la página ofrece reintentar; si la unidad no aparece, dice "no disponible". Nunca muestra un identificador. |
| La ficha de roles | `UserRolesPage` | Con un enlace de regreso a Usuarios. Dice el estado de la cuenta, el segundo factor y el trabajador vinculado, con "Ver su ficha de trabajador" solo para quien tiene `Organization.Manage` sobre otros. Muestra los roles vigentes y programados como chips y el **historial de roles**: todas las asignaciones de `GET /role-assignments?userId=`, también las terminadas y las revocadas, de la más reciente a la más antigua, con su rol, alcance, primer día, último día y estado ("Revocado el dd/mm/aaaa", con el día de la revocación en la zona de los roles). Una persona que no pertenece al tenant da 404, y la página lo dice. |

### Decisiones y `SUPUESTO:` (parte 8g-2)

- `SUPUESTO:` **Usuarios y roles en una sola entrada.** UX-098 nombra la sección "Roles y usuarios" con la pestaña Usuarios. Las otras pestañas que menciona (la matriz de permisos por rol y la revisión de accesos) quedan para después; el historial de cada persona ya da lo que la revisión de accesos necesita de una persona.
- **El día de la revocación se muestra en la zona de los roles** (America/Mexico_City, `AssignedRolesReader.ValidityZone`), la misma con la que la API decide si un rol está vigente. Así "Revocado el" coincide con el estado.
- **El historial se ordena en la web.** `/role-assignments` no promete un orden; la ficha las ordena por primer día y luego por id, de la más reciente a la más antigua.
- **La ficha solo lee.** Asignar con alcance y vigencia y revocar piden reautenticación y llegan con la 8g-3.
- **El gate expand/contract sigue las columnas que lee una vista** (MINOR de la revisión de Eduard0corona/ChecadorDigital#188). Leer `ToView` volvió verificables los contracts de `identity`, pero el gate no veía que la vista lee `User.DisplayName`, `User.TwoFactorEnabled` y `UserPasskey`: su SQL está en una migración, que la búsqueda de SQL escrito a mano no lee, y la vista no tiene `SCHEMABINDING`. Ahora, para cada vista que mapea un snapshot de la base, el gate toma su definición vigente (el último `CREATE [OR ALTER] VIEW` en las migraciones de la base, fuera de `Down()`) y la trata como SQL escrito a mano: un `DropColumn` o un `DropTable` de lo que nombra no pasa como contract. Prueba: `test_a_contract_fails_while_a_view_the_base_maps_still_reads_it`.
- **El cursor de `/users` se prueba con homónimos** (MINOR de la revisión de Eduard0corona/ChecadorDigital#188). Tres personas con el mismo nombre, recorridas de una en una: cada corte cae entre dos nombres iguales, y la unión de las páginas trae a cada una una sola vez, en el orden de `uniqueidentifier` de SQL Server. La misma prueba fija que un rol cuyo último día es hoy sigue siendo un chip, y que uno que terminó ayer ya es historial.

### Trazabilidad (parte 8g-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-011 (las personas con sus roles y su segundo factor) | `UsersPage`, `RoleChips`, `useScopeLabel` | `Roles.test.tsx`: `RF_ADM_011_lists_the_people_with_their_roles_as_chips_with_their_scope_and_days_and_their_second_factor`; los filtros con sus parámetros; vacío y sin coincidencias; un nombre que no se pudo leer y reintentar; la página siguiente. |
| RF-ADM-011 (el historial de una persona) | `UserRolesPage` | `RF_ADM_011_shows_the_roles_of_a_person_and_their_history_with_the_ended_and_the_revoked_ones`; sin trabajador y sin roles; el 404. |
| 07 (`Role.Manage` para leer los roles) | `settings.ts`, `App.tsx` | El administrador ve la entrada en Configuración; RH no la ve y recibe "Sin acceso" sin pedir nada a la API. |
| RF-ADM-011 (las páginas de personas y el último día de un rol) | `TenantMembers.ListAsync`, `UserViews.RolesAsync` | `UserEndpointsTests.RF_ADM_011_the_pages_go_past_people_with_the_same_name_by_their_id_and_a_role_that_ends_today_is_still_a_chip` (integración). |
| 11 §5.5 punto 3 (expand/contract) | `tools/check_expand_contract.py` (`mapped_views`, `view_definitions`, `view_uses`) | `test_a_contract_fails_while_a_view_the_base_maps_still_reads_it` (autoprueba de los gates). |

## 16. Asignar y revocar roles (parte 8g-3)

UX-098 cierra con los cambios: asignar un rol a una persona con su alcance y su vigencia, y revocarlo (RF-ADM-011). La API es la de BLK-F1-002 2e-2 (07 API-Admin-Policies): `POST /role-assignments` y `POST /role-assignments/{assignmentId}/revoke`, los dos con `Idempotency-Key` y con una autenticación reciente (`x-reauth`, 05 §8.3).

| Qué | Dónde | Cómo |
|---|---|---|
| Asignar | `AssignRoleForm` en la ficha de roles (`UserRolesPage`) | La persona elige el rol; el alcance ofrece solo los que ese rol toma (`ROLE_SCOPES`, el espejo de `RoleAssignmentRules.Scopes`), y un rol con un solo alcance (Administrador, Trabajador) lo toma solo. Si el alcance nombra una unidad, pide la razón social, el centro, el área (con su ruta) o el equipo, solo entre los activos. El primer día es hoy por defecto y no va antes de hoy en la zona de los roles (`rolesToday`); el último es opcional, salvo para el auditor (05 §8.5), y no va antes del primero. Va con su `Idempotency-Key`. Con éxito, la página dice "Asignaste Nómina · Toda la organización a Beto Ruiz" (y "desde el…" si es programado), vuelve a leer a la persona, su historial y la lista, y el formulario empieza de nuevo. |
| Revocar | `RevokeRole` | El historial tiene "Revocar" en cada asignación vigente o programada (con el rol y el alcance en su nombre accesible). El botón abre una confirmación que toma el foco: "¿Revocar RH · Centro Planta Norte?", con lo que pasa ("desde este momento deja de dar acceso, digan lo que digan sus fechas; queda en el historial"). Confirmar envía la revocación con su `Idempotency-Key`; con éxito, la página lo dice y vuelve a leer. |
| La reautenticación | `ReauthNotice` (de la red de la oficina, con los textos de los roles) | Sin una autenticación reciente (`useRecentAuthentication`, con el reloj del servidor), el formulario y la confirmación muestran "Confirma tu identidad para cambiar roles" y el botón que vuelve a esta página después de confirmar. Si la API responde 401 `ReauthenticationRequired`, el aviso dice que venció y que no se cambió nada. |
| Los errores | `AssignRoleForm`, `RevokeRole` | 409 `RoleAssignmentsBusy`: otro cambio de roles está en curso, que intente en unos segundos. Al asignar, 409 `EffectiveDateConflict` va en el primer día ("ya tiene ese rol con ese alcance en alguno de esos días, o el primer día ya pasó") y vuelve a leer los roles; 404 dice que la persona ya no pertenece o la unidad ya no existe, y vuelve a leer las unidades; un 400 va por campo. Al revocar, 409 `InvalidStateTransition` dice que ya está revocada o terminó (y, si es de administrador, que puede ser el último vigente con acceso), y 404 que ya no existe; los dos vuelven a leer el historial. 403 se dice en su lugar. |
| Quien salió | `UserRolesPage` | A una persona con la membresía revocada no se le ofrece el formulario: la API responde 404, porque nunca volverá a entrar. Su historial y la revocación de lo que aún tuviera siguen a la vista. |

### Decisiones y `SUPUESTO:` (parte 8g-3)

- **Los alcances de cada rol se repiten en la web** (`ROLE_SCOPES`) para no ofrecer lo que la API rechaza. Si 02 §5.2 cambia, cambian los dos; la API decide de todos modos (400 por campo).
- **"Hoy" para un rol es el día en America/Mexico_City** con el reloj del servidor, la zona con la que la API decide la vigencia. Así el formulario no propone un día que la API rechace por la hora del navegador.
- **El aviso de reautenticación se comparte** con la red de la oficina: el mismo componente con otros textos, en lugar de una tercera copia.
- `SUPUESTO:` **El mensaje del último administrador no se separa** del de "ya revocada": la API responde el mismo `InvalidStateTransition` a los dos. Para un rol de administrador la página menciona las dos causas, sin afirmar cuál fue.
- **Sin acciones masivas ni plantillas de roles:** UX-098 no las pide para el MVP; un rol a la vez deja claro el alcance y la vigencia de cada uno.
- **Un rol programado que también termina muestra sus dos días** (MINOR de la revisión de Eduard0corona/ChecadorDigital#189). El chip decía solo "desde el…", así que un auditor del 10 de enero al 10 de febrero parecía un acceso sin fin hasta abrir el historial. Ahora dice "del 10/01/2027 al 10/02/2027" (`RoleChips`, `page.roles.chip.between`).
- **El gate no da por revisada una vista que no pudo leer** (MINOR de la revisión de Eduard0corona/ChecadorDigital#189). La definición de una vista son ahora todos los literales del método que la crea, así que un SQL partido con `+` cuenta completo. Una vista que un snapshot de la base mapea, pero cuya definición no está en literales dentro de `Up` o de un auxiliar (en una constante o con el nombre interpolado), deja todo contract como NO VERIFICABLE, porque el gate no sabe qué columnas lee.
- **Una operación que salió bien olvida su llave si el formulario sigue en la página** (MAJOR de la revisión de este PR). La llave se guardaba por cuerpo, así que asignar un rol, revocarlo y asignarlo igual el mismo día reusaba la llave, la API repetía su 201 guardado (24 h) y la página decía "Asignaste…" sin crear nada. `useIdempotencyKey` tiene ahora un `reset()`, y lo llaman los formularios que no salen de la página después del éxito: asignar un rol y cambiar de jefe directo. Los demás navegan, y la revocación y la baja de un registro patronal desmontan su componente.

### Trazabilidad (parte 8g-3)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-011 (asignar con alcance y vigencia) | `AssignRoleForm`, `roles.ts` | `Roles.test.tsx`: `RF_ADM_011_assigns_a_role_with_its_scope_and_days_with_a_recent_authentication_and_its_Idempotency_Key` (los alcances que ofrece RH, solo el centro activo, el borrador exacto, la llave, el mensaje y la persona leída de nuevo); un rol programado sin unidad ni último día; solo los alcances de cada rol, la unidad, el primer día desde hoy, el último día del auditor y que no vaya antes del primero. |
| RF-ADM-011 (revocar, el historial se conserva) | `RevokeRole`, `UserRolesPage` | `RF_ADM_011_revokes_a_role_after_confirming_it_and_keeps_it_in_the_history` (la confirmación con el foco, la llave, el mensaje y el historial leído de nuevo); "Revocar" solo en lo vigente o programado; la revocación rechazada (ya revocada, el último administrador) vuelve a leer el historial. |
| 07 §2.2 `x-reauth` y 05 §8.3 | `ReauthNotice` | Sin autenticación reciente se pide confirmar la identidad, de vuelta a la misma página, y no se ofrece confirmar la revocación; el 401 dice que venció y que no se cambió nada. |
| 07 (los errores de `/role-assignments`) | `AssignRoleForm` | `RoleAssignmentsBusy`, `EffectiveDateConflict` y 404, con los roles leídos de nuevo; a quien salió no se le ofrece el formulario. |
| UX-098 (chips con alcance y vigencia) | `RoleChips` | `Roles.test.tsx`: un rol programado que también termina muestra sus dos días; uno sin último día, solo el primero. |
| 07 §1.4 (`Idempotency-Key`, una por operación) | `useIdempotencyKey` (`reset`), `AssignRoleForm`, `ManagersPage` | `idempotency.test.ts` (la misma llave para el mismo cuerpo, otra para otro cuerpo, y otra para el mismo cuerpo después de `reset`); `Roles.test.tsx`: asignar, revocar y volver a asignar el mismo rol manda dos llaves distintas. |
| 11 §5.5 punto 3 (expand/contract) | `tools/check_expand_contract.py` (`view_definitions`) | `test_a_contract_fails_while_a_view_the_base_maps_still_reads_it` (el SQL partido con `+`) y `test_a_view_whose_definition_the_gate_cannot_read_leaves_every_contract_unverifiable` (en una constante, interpolada y en línea). |

## 17. El asistente mínimo (parte 8h)

UX-090 en su versión mínima (10 BLK-F1-008: "razón social → centro → horario base → invitar"; RF-ADM-001 "mínimo"): una pantalla que dice qué falta para operar y lleva a la pantalla de cada paso. No agrega API: la lista se arma en el cliente con lo que la API ya tiene.

| Qué | Dónde | Cómo |
|---|---|---|
| La entrada | `settings.ts`, `App.tsx` (`/configuracion/asistente`) | Es la primera pantalla de Configuración, en el orden de 09 §3.5, con "Lo mínimo para empezar a registrar jornadas y lo que todavía falta". La ofrece y la abre `Employer.Manage`, que solo tiene el administrador: UX-090 es del TenantAdmin y su primer paso, la razón social, solo él lo da. A RH la ruta le dice "Sin acceso". |
| La lista "Listo para operar" | `AssistantPage` | Los cinco puntos mínimos de RF-ADM-001: una razón social, un centro de trabajo, un horario base, el convenio publicado y los trabajadores invitados. Arriba, el porcentaje con una barra de progreso ("40% · 2 de 5"). Cada punto dice su estado con icono y palabra (Listo, Pendiente) y lleva a su pantalla: al alta si falta ("Agregar una razón social") y a la lista si ya está ("Ver las razones sociales"). |
| Lo que cuenta | `useAnyActive`, `useAnyActiveSchedule` | Una razón social y un centro cuentan si hay uno activo: `GET /employers?status=Active&limit=1` y `GET /work-sites?status=Active&limit=1`. Un horario cuenta si hay una plantilla activa: `GET /work-schedules` no filtra por estado, así que se leen sus páginas hasta encontrar una o acabar. Lo inactivo no cuenta. |
| El convenio (RF-ADM-001 CA2) | `AssistantPage` | Siempre "Pendiente: convenio", con "Sin convenio aceptado, el registro pierde fuerza como prueba (art. 132 fr. XXXIV)". El convenio llega con BLK-F1-020 y hoy no hay API que lo lea, así que nunca se da por publicado. |
| Los trabajadores invitados | `AssistantPage` | Siempre pendiente: invitar llega con BLK-F1-009. Mientras, el punto lleva a capturar un trabajador en Personas. |
| Retomar un paso | las llaves de las consultas | Las consultas usan la llave de la lista de cada pantalla, así que al guardar una razón social, un centro o un horario la pantalla las invalida, y el asistente las vuelve a leer al regresar. El avance queda donde cada paso lo guarda; no hay un estado aparte del asistente. |
| Los errores | `Step` | Una lista que no se pudo leer dice "No se pudo revisar", no cuenta como hecha y ofrece "Reintentar". |

### Decisiones y `SUPUESTO:` (parte 8h)

- `SUPUESTO:` **El avance se deduce de los datos.** RF-ADM-001 pide "guarda el avance". En lugar de una tabla del asistente, la lista lee lo que existe; así un paso hecho desde su pantalla, sin pasar por el asistente, también cuenta, y nada se desincroniza.
- **Lo que no tiene API no se da por hecho.** El convenio y las invitaciones quedan pendientes, y el porcentaje hoy llega al 60% como máximo. Es lo correcto: sin convenio ni invitaciones la empresa no está lista para operar (RF-ADM-001 CA2).
- **El resto de los pasos de UX-090 espera a sus bloques:** la organización con su logotipo (la API no lo tiene, como dicen las decisiones del bloque), el contrato de encargo (DPA, PRV-001), el convenio y el aviso de privacidad (BLK-F1-020), la verificación por defecto y los valores de privacidad de PRV-037, la importación y la invitación (BLK-F1-009), y la retención por litigio (BLK-F1-033). Cada uno entra en la lista cuando exista su pantalla.
- **RF-ADM-001 no se registra en `tools/gates/implemented-rf.txt`.** CA2 tiene su prueba, pero CA1 (invitar a 85 trabajadores de un CSV y llegar al 100%) necesita BLK-F1-009. Se registra cuando ese bloque cierre el CA1.
- **Después del alta asistida no se redirige al asistente.** RF-PLT-001 CA1 lo pide para el registro por autoservicio (UX-131), que no es de este bloque. El administrador lo encuentra primero en Configuración.
- **El gate no da por leída una vista que solo pudo leer en parte** (MINOR de la revisión de Eduard0corona/ChecadorDigital#190). Los literales unidos por `+` se juntan sin separador, como en `_string`, así que un literal partido a media palabra (`"SELECT Leg" + "acyCode"`) cuenta como `LegacyCode`. Si el método que crea la vista tiene una cadena interpolada con huecos (`$"… {Columns} …"`) o un `+` junto a algo que no es un literal (`"… " + Columns + " …"`), la vista queda sin leer y todo contract sale NO VERIFICABLE (`_method_text`).
- **Una vista redefinida de una forma que el gate no lee deja de contar con su definición anterior** (MINOR de la revisión de Eduard0corona/ChecadorDigital#190). Si una migración posterior a la de la definición leída nombra la vista fuera de `Down()` (en una constante o con el nombre interpolado), la definición leída ya no es la vigente: la vista queda sin leer y todo contract sale NO VERIFICABLE. El gate busca también el nombre de cada vista mapeada en las migraciones, no solo la palabra `VIEW`.

### Trazabilidad (parte 8h)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-001 CA2 (la lista dice "pendiente: convenio" y advierte el impacto en el valor probatorio) | `AssistantPage` | `Assistant.test.tsx`: `RF_ADM_001_CA2_the_list_says_the_agreement_is_pending_and_warns_what_the_record_loses_as_evidence` (los cinco puntos en orden con su enlace, el aviso del convenio, 0 de 5, y que solo pregunta por una razón social y un centro activos). |
| RF-ADM-001 (la lista mínima, guardar el avance) | `useAnyActive`, `useAnyActiveSchedule` | Cuenta una razón social activa y un horario activo de una página posterior, nunca un centro inactivo (40%, 2 de 5); retoma un paso: lo que guardó su pantalla aparece al regresar; una lista que falla no cuenta y se vuelve a leer. |
| 09 §3.5 (Configuración, por permiso) y UX-090 (del TenantAdmin) | `settings.ts`, `App.tsx` | Es la primera pantalla que Configuración le ofrece al administrador; a RH no se le ofrece y la ruta le dice "Sin acceso". `App.test.tsx`: el orden de las pantallas del administrador. |
| 11 §5.5 punto 3 (expand/contract) | `tools/check_expand_contract.py` (`_method_text`, `view_definitions`) | `test_a_view_whose_definition_the_gate_cannot_read_leaves_every_contract_unverifiable`: los huecos de una cadena interpolada y la concatenación con una constante dejan la vista NO VERIFICABLE; el literal partido a media palabra se lee junto y el contract falla. |
| 11 §5.5 punto 3 (la definición vigente de una vista) | `tools/check_expand_contract.py` (`view_definitions`) | `test_a_view_redefined_out_of_sight_after_an_inline_definition_leaves_every_contract_unverifiable`: en línea y después en una constante o con el nombre interpolado sale NO VERIFICABLE; en línea y después en línea cuenta la nueva; una redefinición solo en `Down()` no cuenta. |

## 18. La prueba E2E del administrador (parte 8i)

El "terminado cuando" de 10 BLK-F1-008: la E2E de Playwright "crear razón social → centro → trabajador → asignar jefe y rol", con axe en cada pantalla (TST-111) y las capturas en el PR. Corre en el job `e2e` de `ci-frontend.yml` contra `Jornada.Identity` y `Jornada.Api` reales, como la del marcaje web. No agrega API ni pantallas.

| Qué | Dónde | Cómo |
|---|---|---|
| La siembra | `tests/Jornada.E2E.Seed` | Además de la cuenta del trabajador, crea la del administrador: `TenantAdmin` sobre el tenant (alcance `Tenant`), sin trabajador vinculado y sin segundo factor, como la deja el alta asistida (RF-PLT-001). También crea una cuenta sin contraseña ni roles, "Cuenta sin rol E2E", a la que el administrador asigna uno; nunca inicia sesión. Al volver a correr borra las tres cuentas, con sus roles y con los que dieron (`UserId = @user OR GrantedByUserId = @user`). |
| CI | `ci-frontend.yml` | `E2E_ADMIN_EMAIL` y `E2E_TARGET_EMAIL` (de `example.test`) y una contraseña del administrador generada en cada corrida y enmascarada, como las demás. El paso "Cuentas de la prueba" se las pasa a la siembra. |
| La prueba | `tests/e2e/specs/web-admin.spec.ts` | 1) Inicio de sesión con la contraseña y alta de la app autenticadora (SEC-024). 2) El asistente desde Configuración: 2 de 5, por la razón social y el centro que dejó la siembra, y el convenio pendiente con su aviso (RF-ADM-001 CA2). 3) Una razón social moral con su RFC y su domicilio fiscal (RF-ADM-002). 4) Un centro de esa razón social, con la zona que sugiere su entidad (RF-ADM-003). 5) Un trabajador de esa razón social en ese centro, sin correo ni celular, después de confirmar el kiosco (RF-ADM-006 CA1). 6) Ese trabajador queda como jefe directo del trabajador de la siembra desde hoy (RF-ADM-009). 7) El rol RH sobre toda la organización para la cuenta sin rol, dentro de la ventana de la autenticación reciente del paso 1 (RF-ADM-011, 05 §8.3). Pasa axe en cada pantalla y deja una captura de cada una en `test-results/screenshots/admin-*.png`. |
| Ayudas compartidas | `tests/e2e/support/identity.ts` | `required`, `escape`, `signInWithPassword` y `enrolAuthenticator`. La prueba del marcaje web usa las tres primeras en lugar de sus copias locales. |

### Decisiones (parte 8i)

- **Datos nuevos en cada corrida.** La razón social, el RFC, la clave del centro, el nombre y el número del trabajador llevan letras al azar. En CI la base es nueva en cada corrida, pero en local se conservan los datos anteriores (06: lo registrado no se borra), y un RFC o una clave repetidos detendrían la prueba.
- **El trabajador de la siembra recibe al jefe; no es el jefe.** Tener jefe directo no cambia sus roles ni lo que ve en `/mi`, así que la prueba del marcaje web sigue igual corra antes o después.
- **La persona del rol no es la del marcaje.** Si el administrador le asignara RH al trabajador de la siembra, su inicio dejaría de llevarlo a `/mi` y la prueba del marcaje dependería del orden de los archivos. Por eso la siembra crea una cuenta solo para recibir el rol.
- **El horario base no se crea en esta prueba.** El "terminado cuando" no lo pide, la pantalla de horarios (UX-095) ya tiene sus pruebas de BLK-F1-004, y el asistente se revisa con lo que ya hay: 2 de 5.
- **Lo que axe encontró en la web real se corrige aquí.** En la lista de centros, el enlace visible "Agregar red de la oficina" se llamaba "Agregar una red de la oficina a {centro}" para los lectores de pantalla. WCAG 2.5.3 (axe `label-content-name-mismatch`, grave) pide que el nombre accesible contenga el texto visible, para que quien usa control por voz pueda decir lo que ve. Ahora se llama "Agregar red de la oficina a {centro}".
- **Un minuto no alcanza.** Siete pantallas con axe y captura pasan del minuto de `playwright.config.ts`; esta prueba pide tres (`test.setTimeout(180_000)`). Sigue con un solo navegador (`workers: 1`).
- **El gate solo da por leída una vista si cada `Sql(...)` del método recibe literales** (MINOR de la revisión de Eduard0corona/ChecadorDigital#191). La regla de `_string` se aplica a la llamada: cada `<receiver>.Sql(...)` recibe un literal o varios unidos por `+`, y ningún literal con `VIEW` queda fuera de esos argumentos. Así no cuentan como leídos `string.Concat`, `string.Format`, `.Replace`, una variable, un `StringBuilder` ni un auxiliar con más parámetros que recibe el `CREATE VIEW`; la vista queda sin leer y todo contract sale NO VERIFICABLE (`_method_text`).

### Trazabilidad (parte 8i)

| Requisito | Código | Prueba |
|---|---|---|
| 10 BLK-F1-008 "terminado cuando" (E2E crear razón social → centro → trabajador → asignar jefe y rol; axe; capturas en el PR) | `web-admin.spec.ts`, `Jornada.E2E.Seed`, `ci-frontend.yml` | La E2E del administrador en el job `e2e`; las capturas suben con el artefacto `capturas-web`. |
| SEC-024 (segundo factor de toda cuenta con contraseña) | `support/identity.ts` (`enrolAuthenticator`) | El administrador sin segundo factor da de alta la app antes de tener sesión, y la sesión lleva `pwd`, `otp` y `mfa`. |
| TST-111 (axe en la E2E web) | `support/axe.ts` | Sin violaciones graves ni críticas en el asistente, los tres formularios con sus listas al guardar, Jefes y la ficha de roles. |
| RF-ADM-001 CA2, RF-ADM-002, RF-ADM-003, RF-ADM-006 CA1, RF-ADM-009 y RF-ADM-011, de punta a punta | las pantallas de las partes 8c a 8h | Cada paso de la E2E con su mensaje de éxito. Sus pruebas unitarias siguen siendo las de cada parte. |
| 11 §5.5 punto 3 (expand/contract) | `tools/check_expand_contract.py` (`_method_text`) | `test_a_view_whose_definition_the_gate_cannot_read_leaves_every_contract_unverifiable`: `string.Concat`, `string.Format`, una variable, una constante después de la definición en línea en el mismo `Up` y un `CREATE VIEW` que se pasa a un auxiliar dejan la vista NO VERIFICABLE. |

## Cambios a docs propuestos

- **05 §15.1 (i18n):** decir que las llaves se escriben con selectores tipados (`enableSelector: 'optimize'`) y que un mapa de etiquetas guarda `keyFromSelector`.
- **09 UX-092 (zona horaria):** dar la etiqueta de cada una de las 12 zonas de México, no solo seis ejemplos. La web usa hoy la región de cada zona en `zone1970.tab` con el nombre IANA entre paréntesis (8d).
- **09 UX-094 (Departamentos):** decir que, mientras los reportes no guarden la historia del árbol, mover un área aplica desde hoy y no pide fecha (8e-1; BLK-F1-002 ya lo propuso para 07).
- **09 UX-094 (Jefes) y 07:** una lectura de los jefes vigentes de varios trabajadores (por área, equipo o página de la lista) para la tabla trabajador → jefe, y una asignación masiva que acepte o rechace cada fila por separado. Mientras no existan, la pestaña trabaja con un trabajador a la vez (8e-3).
- **09 UX-078 (Acciones de baja):** decir que la lista de consecuencias muestra solo las que ya existen, y que cada bloque agrega la suya (la entrada a la app y al kiosco, el celular, las solicitudes futuras, las vacaciones proporcionales y la constancia de jornada) (8f-4).
- **09 UX-078 (Movimientos):** decir que la transferencia es a otra razón social, y que un cambio de centro, área o puesto en la misma razón social es el cambio de adscripción de Laboral (8f-5).
- **07 `EmployeeSummary` (UX-077):** agregar el jefe directo vigente y la modalidad del día al resumen de `GET /employees` (o una lectura por página), para que la tabla de Personas los muestre sin una consulta por fila (8f-1).
- **07 API-Admin-Policies (UX-098):** agregar `GET /users` y `GET /users/{userId}` con `UserView` (`id`, `displayName`, `status`, `hasMfa`, `employeeId` y `roles`, las asignaciones vigentes o programadas), `Role.Manage`, búsqueda por el inicio del nombre o de una palabra, `status` y cursor. Nunca el correo ni el celular (8g-1).
- **05 §4.4 (accesos de la API a `identity`):** decir que la API lee, además de las membresías, la vista `identity.TenantMemberDirectory` con solo `SELECT`: el nombre visible, el estado de la membresía, el trabajador vinculado y si hay segundo factor (8g-1).
