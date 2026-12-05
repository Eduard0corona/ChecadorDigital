# BLK-F1-008 — Web de administración de la organización

> **Estado (5-dic-2026):** en curso. La parte 8a está fusionada (Eduard0corona/ChecadorDigital#174); la 8b está en este PR.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-007. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-007.
>
> El bloque (10 BLK-F1-008) busca "que RH configure la empresa sin soporte": las pantallas de UX-090, UX-091, UX-092, UX-094, UX-077, UX-078 y UX-098 sobre la API de BLK-F1-002, BLK-F1-004 y BLK-F1-005, con la página de referencia de BLK-F0-010. Se entrega en partes, cada una en su PR:
>
> 1. **8a** (Eduard0corona/ChecadorDigital#174; §1): los textos con selectores tipados (`enableSelector: 'optimize'`), para que el catálogo crezca con las pantallas del bloque.
> 2. **8b** (este PR; §2): la página de Configuración y el menú por permiso; `/personas` pide `Organization.Manage`, como `GET /employees`.
> 3. **8c**: UX-091, las razones sociales con sus registros patronales (RF-ADM-002 CA1 y CA2).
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

## Cambios a docs propuestos

- **05 §15.1 (i18n):** decir que las llaves se escriben con selectores tipados (`enableSelector: 'optimize'`) y que un mapa de etiquetas guarda `keyFromSelector`.
