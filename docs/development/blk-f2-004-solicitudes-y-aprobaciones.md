# BLK-F2-004 — Solicitudes, aprobaciones y bandeja (Requests)

> **Estado (19-dic-2026):** en curso. En `main`: la parte **4a** (#466: esta nota con el plan de partes y el núcleo puro de RN-200…206, §2), la parte **4b** (#472: el esquema de delegaciones y escalamientos, §3), la parte **4d-1** (#473: el cambio de jefe con pasos pendientes, `ManagerChangedV1` y su consumidor en Requests, §4; la reasignación por RH (`POST /approvals/{stepId}/reassign`) queda para **4d-2**) la parte **4c-1** (#476: la API de delegaciones, §5, con los cuatro MINOR de la revisión de #472) y la parte **4e-1** (#477: la base de las solicitudes, sus eventos y la máquina de estados común, §6, con los dos MINOR de la segunda revisión de #476). También están #478 (BLK-F1-033 33i-1e-4: los handlers ARCO de `req.Request` y `req.RequestEvent`), la parte **4e-2a** (#479: las lecturas de API-Requests, §7), la parte **4e-2b** (#482: cancelar y revocar, `POST /requests/{requestId}/cancel` y `POST /requests/{requestId}/revoke`, §8) y la parte **4d-2** (#483: reasignar un paso con `POST /approvals/{stepId}/reassign`, y el paso de un usuario nombrado en su bandeja y en su decisión, §9). También están la parte **4g-1** (#484: la pestaña "Delegaciones" en la web, con la lista y el término y la prueba que pidió la revisión de #483, §10), la parte **4f-1a** (#486: la bandeja de aprobaciones en la web, de solo lectura, §11), la parte **4f-1b** (#487: aprobar y rechazar desde la tarjeta de la bandeja, §11), la parte **4f-2** (#488: el detalle de un paso en la API, `GET /approvals/{stepId}`, §12), la parte **4g-2** (#489: el alta de una delegación en la web, §10, con la prueba que pidió la revisión de #488), la parte **4f-3a-1** (#490: el detalle de un paso en la web, de solo lectura, §12) y la parte **4f-3a-2** (#492: decidir desde el detalle, §12). En #493: las correcciones de los dos MINOR de la revisión de #492 (§12, "Correcciones de la revisión de #492"). La parte **4f-3b-1** (#498: "Aprobar con otro valor" una corrección desde el detalle, §12) y el PR de documentación de las decisiones del dueño (#497, fusionado el 23-dic-2026). **Actualización (25-dic-2026):** la parte **4h-1** (las rutas configurables sin API: esquema, lectura canónica, validación, siembra y ruta más específica, §13, #532). La parte **4h-2a** (#534) (`/approval-routes`: la lista, la versión 1 y las versiones siguientes, con el MINOR 5054822198 de la revisión de #532, §13 "API de las rutas"). Las demás están planeadas en §1. **Actualización (25-dic-2026, 4h-2b):** 4h-2a (#534) y 4h-2b-1 (#536, `approval-preview` y la zona del tenant) están en `main`, y después la parte **4h-2b-2** (#538, §13, "La siembra en los tenants que existen y `dueAt` anulable"), con el MINOR 5057023497 de la revisión de #536. **Actualización (26-dic-2026, 4h-2b-3a):** la parte **4h-2b-3a** (#539) (§13, "El alta de un tenant: aprovisionamiento durable y `TenantCreatedV1`"), con el MINOR 5057973249 de la revisión de #538. **Actualización (26-dic-2026, 4h-2b-3b):** la parte **4h-2b-3b** (#540) (§13, "Las rutas listas: *readiness*, el preview, la versión 1 del tenant y los huecos"). **Actualización (26-dic-2026, 4f-3b-2):** en este PR, la parte **4f-3b-2** (§12, "El alcance de RH, reasignar, el contexto y la línea de tiempo"), que cierra 4f en la web. **Actualización (30-dic-2026, 4i-1):** en este PR, la parte **4i-1** (§20, "La ruta congelada al abrir un flujo"): `req.ApprovalRouteSnapshot` y la congelación en `OpenApprovalConsumer`, detrás de un interruptor apagado por defecto.
>
> **Qué es** (10 BLK-F2-004): el motor único de solicitudes con rutas, delegación y escalamiento. Módulo `Requests`: `Request` base, `ApprovalStep` como puerto de aprobaciones de ADR-020 (`OpenApprovalV1`/`ApprovalDecidedV1`, `IApprovalSubjectProvider`) para correcciones, extra, justificaciones, excepciones de modalidad y viajes; rutas por política (02 §5.3); RN-200…206 (aprobador, conflicto de interés A-1, delegación, escalamiento en horas laborables con `EscalateRequestJob`, cadena, cambio de jefe con pendientes y acciones masivas); bandeja unificada web (UX-051, UX-052) y móvil con "Mi equipo hoy" sin mapas ni fotos (UX-050 móvil, D31); rutas de aprobación en UX-094. Implementa RF-INC-012, RF-ADM-009 (rutas) y RF-ADM-010; `ENT-Request`, `ENT-ApprovalRoute`, `ENT-ApprovalStep`, `ENT-ApprovalDelegation`, `ENT-RequestEvent`; API-Approvals, API-Requests y API-Team.
>
> **Por qué ahora:** 10 lo pone en el paso 4 (motor laboral), después de BLK-F2-003 y del núcleo web de BLK-F1-021, ya en `main`, y sus dependencias (BLK-F1-021 y BLK-F1-002) también lo están. BLK-F2-005, BLK-F2-010 y BLK-F2-011 dependen de este bloque.
>
> **Terminado cuando:** TST-035; TST-008 (la parte de escalamiento, junto con BLK-F2-005); aprobar en ≤ 2 toques desde la notificación (RNF-020). Ninguna se acredita en 4a, 4b, 4d-1, 4c-1, 4e-1, 4e-2a, 4e-2b, 4d-2, 4g-1, 4f-1a, 4f-1b, 4f-2, 4g-2, 4f-3a-1, 4f-3a-2, 4f-3b-1, 4h-1, 4h-2a, 4h-2b-1, 4h-2b-2, 4h-2b-3a, 4h-2b-3b, 4f-3b-2 ni 4i-1.
>
> **Decisiones del dueño (19-dic-2026), antes de 4h, 4i y 4j** (comentario 7861321693 del PR #493; texto normativo en el PR de documentación `docs/blk-f2-004-aprobaciones`): `PA-F2-004-1` = (a), `PA-F2-004-2` = tabla `req.ApprovalRouteSnapshot`, `PA-F2-004-3` = (a), `PA-F2-004-4` = contrato acotado del calendario del aprobador y `PA-F2-004-42` = (a) (§15). #493 queda acotado al arreglo de #492.
>
> **Decisiones del dueño (22-dic-2026), para 4h, 4i y 4j** (comentario 7971177124 del PR #497, el mismo PR de documentación): `PA-F2-004-43` = (c), `PA-F2-004-44` = solo niveles obligatorios, `PA-F2-004-45` = horario de la persona o respaldo S-18 en la zona del tenant y `PA-F2-004-46` = una fila por reasignación de RN-205 (§15). Después, en el mismo PR (comentario 7971775441), `PA-F2-004-49` = (a): el respaldo de RH como grupo o de quien no tiene expediente aplica solo los festivos nacionales (§15). Luego (comentario 7972567771), `PA-F2-004-50` = (a): conjunto de niveles cerrado, con la brecha de configuración de RF-ADM-009 registrada y el aviso sin escalamiento de `MedicalLeave` (§15).
>
> **Decisión del dueño (26-dic-2026), para 4h-2b-3 y 4i** (comentario 8080231414 del PR #538): `PA-F2-004-58` = (b), un evento durable de aprovisionamiento con el job de cada hora como conciliación, y una compuerta de despliegue de 4i, separada de la de la siembra, antes de escribir un `DueAtUtc` nulo (§1 y §15).
>
> **Resolución técnica (26-dic-2026), para 4i** (comentario 8085909962 del PR #540, recomendación del asistente autorizado por Eduardo): `PA-F2-004-59` = (c), un inventario verificable de solo lectura por ambiente antes de habilitar 4i, con (b) como contención mientras no se resuelva un caso real; 4h-2b-3b se queda con la detección sin reparación (§15).
>
> **Marcas del plan:** **[docs]** espera un PR de documentación (la parte puede empezar con su `SUPUESTO`, salvo que diga lo contrario); **[dueño]** espera una decisión del dueño; **[espera X]** espera otro bloque o parte. Por D60, lo móvil va en paralelo con la app y no detiene lo demás.
>
> **Fuera del bloque:** los subtipos de `Request` y sus reglas (permisos en BLK-F2-005, vacaciones en BLK-F2-008 y BLK-F2-009, ausencias en BLK-F2-010, extra en BLK-F2-011), sus proveedores del puerto y sus pantallas de solicitud; la entrega de las notificaciones (BLK-F1-021 y BLK-F2-007); la validación de marcajes en revisión (BLK-F1-026), que RN-206 cita pero no es un paso de aprobación.

## 0. Punto de partida: lo que hereda de 19h

BLK-F1-019 construyó en la parte 19h (#269 a #273) una rebanada mínima del puerto de ADR-020 porque el dueño la eligió (`PA-019-1` = a). Su nota (`blk-f1-019-correcciones.md` §14) deja en este bloque la ruta multinivel, la delegación, el escalamiento y las rutas configurables. ADR-020 sigue "Propuesto"; por D46 se implementa como está, y ninguna parte de este plan cambia sus mensajes.

| Tema | Ya en `main` (19h) | Lo que agrega este bloque |
|---|---|---|
| Puerto | `OpenApprovalV1`, `CancelApprovalV1`, `ApprovalDecidedV1` (con `Final`), `IApprovalSubjectProvider` e `IApprovalSubjectValidator` en `Requests.Contracts.Approvals`. TimeTracking aplica solo las decisiones finales. | `Final = false` en los niveles intermedios, que el contrato ya prevé (4i). `ApprovalStepOpenedV1` y `ApprovalEscalatedV1`, que ADR-020 y 07 §5.2 ya nombran (4i y 4j). |
| Ruta | Un solo nivel: `ApprovalRoute.FirstLevel` con `P.Correction.employee_request_approver` (jefe directo o RH, A-2, RN-161). | El núcleo puro de la ruta congelada (4a); `req.ApprovalRoute` y `/approval-routes` (4h); la ruta multinivel en el puerto (4i). `ApprovalRoute` queda igual y una prueba fija que el núcleo da lo mismo para una ruta de un nivel. |
| Vencimiento | `ApprovalRoute.DecisionWindow`: 48 h naturales, constante con `SUPUESTO`. Nada escala; `dueAt` solo ordena la bandeja. | La regla de RN-203 por ruta, con reloj natural o laborable en la zona del aprobador (4a), y `EscalateRequestJob` (4j), que reemplaza la constante. |
| Esquema | `req.ApprovalStep` con todas las columnas de 06 (`DelegatedFromEmployeeId`, `EscalationLevel`, `Skipped` y `Superseded` en el `CHECK`) y `req.RequestNote`. | `req.ApprovalDelegation` y `req.ApprovalEscalation` (4b), `req.ApprovalRoute` (4h), `req.Request` y `req.RequestEvent` (4e). |
| Decisión | `DecideApproval`: 403 `ConflictOfInterest` cuando decide el propio trabajador; RH de su alcance decide cualquier paso (A-4). | `ApprovalAuthority` (4a): delegado, delegante, destino de un escalamiento, aprobadores distintos y el solicitante; se conecta en 4c y 4i. |
| Bandeja | `GET /approvals/inbox`; RH ve todos los pasos de su alcance; `escalated=true` no da nada. | "Por delegación de X" (4c), pasos escalados (4j), web (4f) y móvil (4m). |
| Cambio de jefe | El paso del jefe anterior no se reasigna (`SUPUESTO` de 19h-2, MINOR de #269). | RN-205 con `ManagerChangedV1` (4d-1, §4) y `/approvals/{stepId}/reassign` (4d-2). |

## 1. Plan por partes

Cada parte es un PR que se puede fusionar por sí solo, de unas 1 500 líneas como máximo (sin contar los lockfiles). El orden es núcleo → esquema → API → web, y **lo que espera una decisión va al final** (4h en adelante). Ninguna parte necesita una referencia nueva entre módulos: la regla de arquitectura ya permite a Requests consumir `Platform`, `Organization` y `Scheduling` (05 §3.4, `ContractWhitelist`).

1. **4a — nota y núcleo puro** (#466, §2).
   - Implementa: la ruta congelada con umbrales y su aprobador por nivel (RN-200, A-2), el conflicto de interés en todos sus casos (RN-201, A-1, A-4), la delegación (RN-202), el escalamiento en horas laborables (RN-203), la cadena (RN-204), el cambio de jefe sobre los niveles pendientes (RN-205) y qué admite un lote (RN-206). Sin esquema, endpoints, jobs ni EF.
   - Bloqueo: ninguno.
   - Tamaño: unas 1 960 líneas sin el lockfile (980 de código, 780 de pruebas y esta nota), más que la medida del plan, porque el encargo pidió el núcleo de las siete reglas junto. Si la revisión lo prefiere, se parte en 4a-1 (rutas, conflicto, cadena y lote) y 4a-2 (delegación y escalamiento, unas 800 líneas con sus pruebas).
2. **4b — esquema de delegaciones y escalamientos** (#472, §3).
   - Implementa: `req.ApprovalDelegation` (CK delegante ≠ delegado, `SubjectKindsJson`, `ReassignPending`, `IsDefault`, `Status`) y `req.ApprovalEscalation` (append-only, `DENY UPDATE/DELETE`), con RLS, clases de tabla, auditoría y la migración (expand). La forma canónica de `SubjectKindsJson` desde `RouteSubjectKind`.
   - Bloqueo: ninguno. El destino "RH del alcance" de un escalamiento se guarda con los dos ids nulos (`SUPUESTO` 28, `PA-F2-004-8`).
3. **4c — delegaciones: API y aplicación al paso de un nivel.** Se parte en dos PR por tamaño.
   - **4c-1** (#476, §5): `GET/POST /approval-delegations` y su fin anticipado (`POST /{id}/end`), sin traslapes por delegante y tipo, con alcance, `Idempotency-Key`, `ETag`, auditoría y los casos de TST-050; también los cuatro MINOR de #472. 07 no define el cuerpo, la respuesta ni los errores: `SUPUESTO` 49 a 51 y `PA-F2-004-16`.
   - **4c-2:** `ApprovalDelegations.Apply` en `OpenApprovalConsumer` y en la reubicación de 4d-1 (`SUPUESTO` 42); `Reassign` al crear una delegación con `ReassignPending`; `ApprovalAuthority` en `DecideApproval` (delegado, delegante, conflicto); "por delegación de X" en la bandeja y en la decisión; el aviso al delegado y al equipo (RF-ADM-010) y el rol `Delegate` (`PA-F2-004-17`). Cubre la mitad (a) de CP-35 con el paso de un nivel de hoy.
   - Bloqueo: ninguno para 4c-1. 4c-2: **[docs]** `PA-F2-004-17`. La activación de la delegación por defecto al aprobarse las vacaciones del jefe **[espera BLK-F2-008]**. `PA-F2-004-5` y `PA-F2-004-6` se siguen con su elección conservadora.
4. **4d — cambio de jefe con pendientes y reasignación** (RN-205, A-4). Se parte en dos PR por tamaño: las dos mitades juntas pasaban de 1 500 líneas.
   - **4d-1** (#473, §4): `ManagerChangedV1` de 07 §5.2 en `Organization.Contracts`, publicado por el cambio de jefe, y su consumidor en Requests, que aplica `ApprovalRoutes.AfterManagerChange` a los pasos pendientes del trabajador con `Superseded` y el paso nuevo. Cubre la mitad (b) de CP-35 con el paso de un nivel de hoy. `PA-F2-004-9` se sigue con su elección conservadora.
   - **4d-2** (#483, §9): `POST /approvals/{stepId}/reassign` para RH de su alcance y ADM (A-4), con un código de motivo, `Idempotency-Key`, el conflicto de RN-201 y registro; el paso de un `SpecificUser` en la bandeja y en la decisión de su usuario, que 19h no muestra. 07 no define el cuerpo ni la respuesta: `SUPUESTO` 47 y 91 a 95, `PA-F2-004-15` y `PA-F2-004-30`.
   - Tamaño de 4d-2, contra `main` (`9c66740e`, con #482): unas 1 380 líneas agregadas sin lo generado (499 de código, un tercio en comentarios, descripciones del contrato y líneas en blanco; 697 de pruebas, 113 de ellas las dos que trae de la revisión de #482; y 185 de esta nota), más lo generado: 266 de `openapi/v1.json` y 156 del cliente; 65 borradas. Sin migración.
   - Bloqueo: ninguno. `PA-F2-004-15` se sigue con la opción (b) que pidió el encargo y `PA-F2-004-30` con la conservadora; las dos siguen abiertas.
5. **4e — `Request` base, `RequestEvent` y API-Requests genérica.** Se parte en dos PR por tamaño: juntas pasaban de 1 500 líneas.
   - **4e-1** (#477, §6): `req.Request` (TPT, sin subtipos) y `req.RequestEvent` (append-only) con sus `CHECK` escritos desde la máquina de estados común de 03 §10, que es una función pura (`RequestMachine`), y las dos tablas en el inventario de D56 como `HandlerPending 33i-1`.
   - **4e-2:** los endpoints comunes de API-Requests. Se parte otra vez en dos PR por tamaño: las cinco operaciones con sus pruebas pasaban de 1 500 líneas.
     - **4e-2a** (#479, §7): `GET /me/requests`, `GET /requests` y `GET /requests/{requestId}` con alcance, filtros, cursor, `ETag` y los casos de TST-050; también los dos MINOR de la revisión de #477.
     - **4e-2b** (#482, §8): `POST /requests/{requestId}/cancel` y `POST /requests/{requestId}/revoke` con dos permisos nuevos, alcance, `Idempotency-Key`, `If-Match`, el evento, la proyección, la auditoría, el motivo de la revocación en la línea de tiempo y en el acceso ARCO, y los casos de TST-050. El aviso al aprobador (RF-INC-012 CA2) pasa a 4n (`SUPUESTO` 84).
   - Tamaño de 4e-1: unas 1 900 líneas sin la migración generada (850 de código, más de la mitad en comentarios y líneas en blanco; 890 de pruebas y 170 de esta nota). Pasa de la medida por las pruebas, que el encargo pide exhaustivas; si la revisión lo prefiere, la máquina pura y sus pruebas unitarias se pueden separar del esquema.
   - Tamaño de 4e-2a: unas 1 200 líneas sin lo generado (unas 660 de código, más de la mitad en comentarios y descripciones del contrato; unas 400 de pruebas y unas 140 de esta nota), más lo generado: 739 de `openapi/v1.json`, 710 del cliente y 711 de la migración.
   - Tamaño de 4e-2b, contra `main` tras #479 (`93b75a4a`): unas 1 280 líneas agregadas sin lo generado (502 de código, más de la mitad en comentarios y descripciones del contrato; 571 de pruebas, con las tres que pidió la revisión de #479, y unas 200 de esta nota), más lo generado: 409 de `openapi/v1.json` y 268 del cliente. Sin migración.
   - Bloqueo: ninguno para 4e-1, 4e-2a ni 4e-2b. En 4e-2b, `PA-F2-004-20` se sigue con su elección conservadora, y `PA-F2-004-25` y `PA-F2-004-26` con la opción que eligió el dueño en el encargo (`SUPUESTO` 79, 80 y 82); las dos siguen abiertas. Los handlers ARCO de las dos tablas (#478, 33i-1e-4 de BLK-F1-033) se fusionan antes que esta parte, la primera que escribe `req.RequestEvent` (D56).
6. **4f — bandeja y detalle en la web** (UX-051, UX-052). Se parte en siete PR: la bandeja con sus decisiones pasaba de 1 500 líneas, el detalle necesita antes una lectura de la API que no existe, el detalle con su decisión también pasaba de 1 500, y lo que falta del detalle también.
   - **4f-1a** (§11): "Aprobaciones" en el menú para quien tiene `Approval.Decide` sobre otros; la bandeja con todas sus páginas en el orden de la API, los filtros por tipo y "Vencen hoy" con sus contadores, y una tarjeta por paso (iniciales, nombre y tipo, el dato clave de la corrección, el contexto que 07 define, la urgencia y "Escalada a ti"), de solo lectura y con un aviso. `SUPUESTO` 103 a 110.
   - **4f-1b** (§11): "Aprobar" y "Rechazar" (con comentario obligatorio) desde la tarjeta, con `If-Match` e `Idempotency-Key`, el texto de cada respuesta de la API y el foco cuando una tarjeta sale; quita el aviso. Sin modo selección (4l), sin "Ver más" (4f-3) y sin "Delegar mis aprobaciones" (4g-2). `SUPUESTO` 111 a 113.
   - **4f-2** (§12): `GET /approvals/{stepId}` en la API: el paso con los mismos datos que la bandeja, su estado, cuándo empezó a esperar y, si ya no está pendiente, quién lo resolvió y cuándo (UX-052: "ya la resolvió Roberto a las 10:12"), sin el comentario. Lo lee quien lo vería en su bandeja, con la misma regla, y nunca su trabajador; el contexto de cada tipo llega con su tipo. Backend, contrato y cliente. `SUPUESTO` 114 a 117.
   - **4f-3a-1** (§12): el detalle UX-052 en la web, de solo lectura, con "Ver más" en cada tarjeta: la persona, el tipo y el estado en palabras, el dato y el contexto de la tarjeta, cuándo empezó a esperar y, si ya no espera, quién lo resolvió y cuándo; el 404, la sesión vencida y el error con "Reintentar"; el foco de ida y de vuelta. Un paso pendiente lleva a su tarjeta para decidirlo. `SUPUESTO` 125 a 130 y `PA-F2-004-42`.
   - **4f-3a-2** (§12): "Aprobar" y "Rechazar" desde el detalle, con la lógica de la tarjeta de 4f-1b compartida, el 409 que dice quién lo resolvió y el borrador del rechazo. En el recorrido E2E, RH rechaza desde el detalle. `SUPUESTO` 131 a 133.
   - **4f-3b-1** (§12): "Aprobar con otro valor" para una corrección que pidió el trabajador (`changes`, RN-187), desde el detalle: un formulario con el valor que propone quien aprueba, revisado como lo revisa la API, con la hora en la zona de la jornada. `SUPUESTO` 134 a 137, `PA-F2-004-47` y `PA-F2-004-48`.
   - **4f-3b-2** (§12): el filtro de alcance de RH y su reasignación (A-4, la operación de 4d-2, `PA-F2-004-40`); el panel de contexto por tipo y la línea de tiempo completa. El filtro es por el centro al que está adscrita hoy cada persona; "Reasignar" pasa un paso pendiente a RH del alcance con un motivo del catálogo, desde el detalle y desde un enlace de la tarjeta; el panel de una corrección lee la corrección y su registro (registrado y vigente contra lo propuesto, con la evidencia de su hora y el motivo con su texto); la línea de tiempo junta los pasos de la corrección con los del paso. `SUPUESTO` 183 a 187, `PA-F2-004-60` y `PA-F2-004-61`.
   - Tamaño de 4f-1a, contra #484 (`7133e260`): unas 1 000 líneas agregadas, sin generados (471 de código: 257 de la página, 137 de sus funciones, 61 de textos y 16 de la ruta y el menú; 386 de pruebas, 23 de ellas del recorrido E2E; y unas 145 de esta nota), y 22 borradas. Sin cambios en la API, el contrato, el cliente ni la base. 4f-1b sumará unas 850 (la decisión en la página y en sus funciones, con sus textos, unas 400, y sus pruebas, unas 350).
   - Tamaño de 4f-1b, contra `main` con 4f-1a (`65e460f1`, que también tiene #485): unas 1 065 líneas agregadas, sin generados (515 de código: 371 de la página, 99 de sus funciones, 44 de textos y 1 de la ruta; 459 de pruebas; y 91 de esta nota), y 46 borradas, sobre todo el aviso de solo lectura y lo que cambia en las pruebas y los textos de 4f-1a. Sin cambios en la API, el contrato, el cliente, la base ni el recorrido E2E. Juntas, 4f-1a y 4f-1b suman unas 2 070 líneas: por eso son dos PR.
   - Tamaño de 4f-2, contra `main` con 4f-1b (`4a4020db`): unas 970 líneas agregadas sin lo generado (311 de código: 168 del handler y su respuesta, 82 de la regla compartida, 50 del endpoint, 9 de la bandeja y 2 de un comentario de TimeTracking, más de un tercio en comentarios y líneas en blanco; 480 de pruebas: 151 unitarias, 324 de integración y 5 de TST-050; y unas 175 de esta nota), más lo generado: 258 de `openapi/v1.json` y 211 del cliente; 36 borradas en código y pruebas, y 22 en esta nota. Sin migración.
   - Tamaño de 4f-3a-1, contra `main` con 4g-2 (`dfe00119`): 1 045 líneas agregadas, sin generados (403 de código: 182 de la página del detalle, 114 de sus funciones, 96 de la bandeja ("Ver más", el foco de vuelta y el dato de la tarjeta, que pasa a un componente compartido) y 11 de la ruta; 42 de textos; 461 de pruebas; 18 del recorrido E2E; y 121 de esta nota), y 63 borradas, casi todas del dato de la tarjeta que se mueve y de los botones que cambian de sangría. Sin cambios en la API, el contrato, el cliente ni la base. 4f-3a-2 sumará unas 1 100 (la lógica de la decisión, que sale de la bandeja para compartirse, unas 270 de ellas movidas; los botones del detalle y sus textos; y sus pruebas).
   - Tamaño de 4f-3a-2, contra `main` con 4f-3a-1 (`1b0bfa05`, #490): 1 049 líneas agregadas, sin generados (531 de código: 289 de `decision.tsx`, 173 del detalle, 54 de la bandeja y 15 de sus funciones, y de ellas unas 270 son la lógica de la decisión que sale de la bandeja; 11 de textos; 381 de pruebas; 35 del recorrido E2E; y 91 de esta nota), y 313 borradas: 227 de la bandeja, por lo que pasa a `decision.tsx`; 19 del recorrido E2E, que ya no rechaza por la API; y lo que cambia en el detalle, sus pruebas, sus textos y esta nota. Sin cambios en la API, el contrato, el cliente ni la base.
   - Tamaño de 4f-3b-1, contra la rama de #493 (`6a583128`): 1 275 líneas agregadas, sin generados (549 de código: 287 del formulario, 144 de sus funciones, 68 del detalle, 31 de `decision.tsx` y 19 de `approvals.ts`; 24 de textos; 590 de pruebas; y 112 de esta nota), y 32 borradas. Sin cambios en la API, el contrato, el cliente, la base ni el recorrido E2E.
   - Tamaño de 4f-3b-2, contra `main` (`531cc191`, con #540): 2 099 líneas agregadas sin esta nota, sin generados (977 de código: 359 de `reassign.tsx`, 275 de `StepContext.tsx`, 142 del detalle, 153 de la bandeja, 47 de sus funciones y 1 de `CorrectionPage.tsx`; 84 de textos; 1 038 de pruebas: 949 de `ApprovalHr.test.tsx` y 89 de `approvals.test.ts`), más unas 130 de esta nota, y 17 borradas. Pasa de las 1 500 por las pruebas, que cubren cada respuesta de la reasignación y, tras `PA-F2-004-61`, las páginas, los errores y los cambios de sesión del filtro; si la revisión lo prefiere, el panel y la línea de tiempo (`StepContext.tsx` con sus pruebas, unas 450) se pueden separar del alcance y la reasignación. Sin cambios en la API, el contrato, el cliente, la base ni el recorrido E2E.
   - Bloqueo: ninguno para 4f-1a ni 4f-1b, que usan lo de 19h, 4c y 4d; `PA-F2-004-34` a `PA-F2-004-37` se siguen con la opción (a). Ninguno para 4f-2, que solo lee; `PA-F2-004-38` a `PA-F2-004-40` se siguen con la opción (a). Ninguno para 4f-3a-1, que usa 4f-2; `PA-F2-004-42` se sigue con la opción (a). Ninguno para 4f-3a-2, que usa 4f-3a-1 (#490). Ninguno para 4f-3b-1, que usa 4f-3a-2 y la API de 19h tal como está; `PA-F2-004-47` y `PA-F2-004-48` se siguen con la opción (a). Ninguno para 4f-3b-2, que usa 4f-3b-1 y, tal como están, la reasignación de 4d-2, el detalle de 4f-2, la lectura de una corrección y de un registro, y la de los centros y las personas; `PA-F2-004-40` se sigue con la opción (a), y `PA-F2-004-60` y `PA-F2-004-61` quedan resueltas con la (a) por el asistente autorizado por el dueño (comentario 8091189455).
7. **4g — delegaciones en la web** (UX-094, pestaña "Delegaciones"). Se parte en dos PR por tamaño: con el alta, la parte pasaba de 1 500 líneas.
   - **4g-1** (§10): la pestaña en Estructura para quien tiene `Approval.Decide` sobre otros; la lista de las delegaciones que da la API (todas sus páginas: las programadas y las vigentes, y las demás si se piden) con sus días, tipos, pendientes y fase; y el término anticipado con confirmación, `If-Match` e `Idempotency-Key`. Mientras 4c-2 no llegue, avisa que las delegaciones aún no se aplican. `SUPUESTO` 96 a 102.
   - **4g-2** (§10): el alta (`POST /approval-delegations`), propia o de un jefe del alcance, con la validación del cliente como espejo de la de la API, los 400 en su campo, el traslape y la relación laboral (409), el 403, el 404, la sesión y la misma llave en un reintento. Busca personas con `GET /employees`, que pide `Organization.Manage`, así que es de RH y ADM (`PA-F2-004-32`). `SUPUESTO` 118 a 124.
   - Tamaño de 4g-1, contra `main` (`d7efe8ba`, con #483): unas 1 330 líneas agregadas, sin generados (603 de código: 414 de la página, 89 de sus funciones, 78 de textos y 22 de la ruta y la pestaña; 563 de pruebas, 46 de ellas la que pidió la revisión de #483; y unas 165 de esta nota), y 23 borradas. Sin cambios en la API, el contrato, el cliente ni la base. 4g-2 sumará unas 900 (la página del alta, unas 450 con sus textos, y sus pruebas).
   - Tamaño de 4g-2, contra `main` con 4f-2 (`1e763908`): 1 453 líneas agregadas, sin generados (638 de código: 540 de la página del alta, unas 60 de ellas comentarios y líneas en blanco, 55 de la lista y su botón, 32 de sus funciones y 11 de la ruta; 51 de textos; 573 de pruebas, 3 de ellas las que pidió la revisión de #488 y 21 la de #489; 56 del recorrido E2E; y 135 de esta nota), y 27 borradas. Sin cambios en la API, el contrato, el cliente ni la base. Pasa de las 900 estimadas por las pruebas de cada respuesta y el paso del E2E, y queda bajo 1 500.
   - Bloqueo: ninguno para 4g-1, que usa 4c-1; `PA-F2-004-31` y `PA-F2-004-33` se siguen con la opción (a). Ninguno para 4g-2, que usa 4c-1 y la búsqueda de personas de la web; `PA-F2-004-32` y `PA-F2-004-41` se siguen con la opción (a). 4c-2 quita el aviso de las dos páginas.
8. **4h — rutas configurables** (RF-ADM-009). Se parte en dos PR por tamaño (`SUPUESTO` 138).
   - Implementa: `req.ApprovalRoute` con su vigencia, la lectura y forma canónica de `LevelsJson` y `EscalationJson` hacia `RouteDefinition` y `EscalationRule`, `/approval-routes` (API-Admin-Policies) con su validación (como máximo el número de escalamientos de RN-203), la ruta más específica por alcance (`PolicyGroup` > `Employer` > `Tenant`) y `GET /employees/{id}/approval-preview`.
   - **4h-1** (§13): la tabla con su RLS, su clase y su migración; la forma canónica; `NoticeOnly`; las clases de nivel cerradas con la referencia de `PunchCorrection` y los opcionales; la validación de `EscalationJson`; la siembra de los doce `SubjectKind` como servicio; la ruta más específica. Sin API ni conexión con la apertura de un flujo (4i). `SUPUESTO` 138 a 146 y `PA-F2-004-52`.
   - **4h-2:** se parte otra vez en dos PR por tamaño (`SUPUESTO` 147):
     - **4h-2a** (§13, "API de las rutas"): `/approval-routes` (`GET`, `POST` y `PUT /{routeId}`) con sus versiones, el traslape, el usuario del tenant y `appliesAfterCutover`; los casos de TST-050; el MINOR 5054822198 de la revisión de #532 (los límites del texto canónico en `RouteRules.Validate`). `SUPUESTO` 147 a 156, `PA-F2-004-53` y `PA-F2-004-54`.
     - **4h-2b:** se parte otra vez en dos PR (`SUPUESTO` 157):
       - **4h-2b-1** (§13, "¿A quién llegaría? y la zona del tenant"): `GET /employees/{id}/approval-preview`; el contrato `ITenantTimeZones` de `Platform.Contracts` y el primer día de una versión en `Tenant.DefaultTimeZone`, con fallo cerrado (resolución de `PA-F2-004-54`); los MINOR 5056545152, 5056651193 y 5056651419 de la revisión de #534; el caso de TST-050. `SUPUESTO` 157 a 164, `PA-F2-004-55` a `PA-F2-004-57` (resueltas por el dueño, opción (a), y aplicadas en esta misma parte: §13).
       - **4h-2b-2** (§13, "La siembra en los tenants que existen y `dueAt` anulable"): el job por tenant que siembra las rutas por defecto en los tenants en operación (`SeedApprovalRoutesFanOut` cada hora y `SeedApprovalRoutesJob` con su `TenantId`), desde la fecha de alta del tenant en su zona (`ITenantTimeZones.FindCreatedAtAsync`, nuevo en `Platform.Contracts`, y `TenantCalendar.CreatedOnAsync`); `ALTER COLUMN DueAtUtc NULL` (migración `ApprovalStepDueAtNullable`, solo _expand_) con los lectores que ya lo aceptan (la bandeja, el detalle, la reasignación y el acceso ARCO), `dueAt` anulable en `openapi/v1.json`, el cliente regenerado y la web ("Sin vencimiento"); el MINOR 5057023497 de la revisión de #536. Nada escribe todavía un `DueAtUtc` nulo (4i). `SUPUESTO` 165 a 170 y `PA-F2-004-58`.
       - **4h-2b-3:** la siembra al dar de alta un tenant (06 §9.3), que implementa la opción (b) según la resolución del dueño de `PA-F2-004-58` (§15, 26-dic-2026). Se parte en dos PR (`SUPUESTO` 171):
         - **4h-2b-3a** (§13, "El alta de un tenant: aprovisionamiento durable y `TenantCreatedV1`"): el estado durable del aprovisionamiento (`plat.TenantProvisioning`, una fila pendiente escrita en la transacción de `plat.Tenant`; migración `AddTenantProvisioning`, solo _expand_); el paso de aprovisionamiento en el alcance del tenant nuevo (`ProvisionTenantJob`, con su `TenantId`), que en una transacción marca la fila hecha y escribe `TenantCreatedV1` (`Platform.Contracts`, solo el id) en el outbox, sin un `IOutbox` sin tenant ni cambiar el tenant de la unidad de trabajo de `CreateTenantHandler`; la retoma idempotente (`ProvisionTenantsFanOut`, `[PlatformJob]`, cada minuto, el único que lo encola: nunca un *enqueue* *best effort* después del *commit*); el consumidor en Requests (`TenantCreatedConsumer`) con el `TenantScope` de la envoltura, la verificación del id del payload (otro tenant: nada se escribe), su propio contexto, e Inbox y siembra insert-only en una transacción; el job de cada hora de 4h-2b-2, sin cambios, como conciliación; el MINOR 5057973249 de la revisión de #538. Pruebas: *rollback* sin evento ni estado pendiente; caída tras el alta global antes de aprovisionar; caída tras el *commit* del outbox antes de la entrega; duplicado (mismo id e id distinto) y dos consumidores; carrera evento y job; tenant cruzado; suspendido y reactivado; zona inválida; alta cerca de medianoche; tipo ya configurado. `SUPUESTO` 171 a 177. No acredita RF-ADM-009.
         - **4h-2b-3b** (§13, "Las rutas listas: *readiness*, el preview, la versión 1 del tenant y los huecos"): lo que la resolución pide y 4h-2b-3a no trajo. La compuerta de *readiness* como puerto de Requests (`IApprovalRoutesReadiness`: los doce tipos con su ruta de alcance `Tenant` vigente en una fecha, derivado de `req.ApprovalRoute`) con su contrato para 4i (la fecha original de creación del sujeto en la zona del tenant; si no está lista, "aprovisionamiento pendiente" recuperable, sin ruta inventada ni expediente congelado), sin cambiar `OpenApprovalConsumer`; `approval-preview` nunca siembra y dice `RoutesNotProvisioned` cuando el tenant no está listo; 409 `ApprovalRoutesNotProvisioned` para una versión 1 de alcance `Tenant` posterior a la fecha de alta antes de sembrar, que también cierra la carrera con el administrador; el aviso 1916 de los huecos que ya existan, sin repararlos; la prueba de la recurrencia que alerta y se registra en un arranque posterior. `SUPUESTO` 178 a 182 y `PA-F2-004-59` (resuelta: (c) antes de 4i, §15). No acredita RF-ADM-009.
       - Tamaño de 4h-2b-2, contra `main` (`b58fff32`, con #536): ver §13, "La siembra en los tenants que existen y `dueAt` anulable".
       - Tamaño de 4h-2b-1, contra `main` (`7c46e05f`, con #534): unas 715 líneas agregadas en `src/` y `tests/` (348 de código: 214 de `approval-preview`, 40 de `TenantCalendar`, 33 del contrato de Platform y su implementación, 29 del endpoint y 32 del escritor, el catálogo, los módulos y el proyecto; 367 de pruebas: 239 de integración de `ApprovalPreviewTests`, 78 unitarias de `TenantCalendarTests`, 41 de TST-050 y 9 de los MINOR y la fila del tenant), unas 115 de esta nota, y lo generado: 291 de `openapi/v1.json`, unas 300 del cliente y 19 de los `packages.lock.json`. Se queda lejos de las 1 500, pero 4h-2b-2 no cabría "claramente" debajo: la siembra necesita un evento o un job por tenant (Platform no consume módulos) y la fecha de alta del tenant, y `dueAt` anulable toca la web (`SUPUESTO` 157).
     - Tamaño de 4h-2a, contra `main` (`55113976`): unas 1 540 líneas agregadas en `src/` y `tests/` (995 de código: 826 de los comandos, validadores y handlers, 113 de los endpoints, 52 del MINOR en `RouteJson` y `RouteRules` y 8 del módulo; 557 de pruebas: 288 de integración, 74 de TST-050 y 195 unitarias), unas 200 de esta nota, y lo generado: unas 770 de `openapi/v1.json` y 660 del cliente. Pasa de las 1 500 por las pruebas; 4h-2b queda aparte porque trae una migración, un job y un contrato nuevo entre módulos.
   - Tamaño de 4h-1, contra `main` (`07d49c8b`): unas 1 680 líneas agregadas sin lo generado (971 de código: 274 de `RouteJson`, 214 de `RouteRules`, 118 de `RouteConfiguration`, 88 de `RouteDefaults`, 104 del servicio, 51 del registro, 51 de `NoticeOnly`, 49 del contexto y 22 del vocabulario, el módulo, el inventario y las clases; 579 de pruebas; y unas 130 de esta nota), más lo generado: 79 de la migración, 750 de su _Designer_ y 103 del _snapshot_. Pasa de las 1 500 por las pruebas de la forma canónica y de la tabla.
   - Bloqueo: ninguno para 4h-1. El PR de documentación de las resoluciones del 19 y 22-dic-2026 se fusionó (#497, `8ef3ceb6`, 23-dic-2026), con `PA-F2-004-1`…`4`, `42`…`46`, `49` y `50` resueltas; 4h-1 las verificó contra el texto normativo (03 RN-200, RN-203 y RN-204; 06 ENT-ApprovalRoute, ENT-ApprovalStep y §9.3; 07 `/approval-routes` y `approval-preview`). 4h-2 **[espera 4h-1]**.
9. **4i — ruta multinivel en el puerto.**
   - Implementa: `OpenApprovalConsumer` congela la ruta con `ApprovalRoutes.Freeze` (y la reevalúa con una contrapropuesta, RN-204); `DecideApproval` sigue `ApprovalChain.AfterDecision`: abre el siguiente nivel con `Final = false` o termina; `ApprovalStepOpenedV1`; `Approval.require_distinct_approvers` desde `Organization.Contracts`, como ya se lee `employee_request_approver`.
   - Bloqueo: **[espera 4h]** (4h-1 y 4h-2). El PR de documentación que traía `PA-F2-004-2`, `PA-F2-004-43` y `PA-F2-004-46` ya se fusionó (#497).
   - **Partes** (L; `SUPUESTO` 196): cada una deja el interruptor `Approvals:FreezeRoutes` apagado y no cambia lo que hace 19h hasta que se encienda.
     - **4i-1** (§20): la tabla `req.ApprovalRouteSnapshot` (append-only, RLS, clase, handler ARCO de D56) y las columnas `FlowInstanceId` y `RouteRevision` de `req.ApprovalStep` (migración solo _expand_); con el interruptor, `OpenApprovalConsumer` consulta `IApprovalRoutesReadiness` con la fecha original, congela con `ApprovalRoutes.Freeze` solo los niveles obligatorios (antes de la marca del corte) y abre el paso con la instancia y la revisión 0; `CorrectionPolicies` da el `org.PolicyValue` aplicado.
     - **4i-2:** la revisión `ManagerChanged` de RN-205 en `ManagerChangedConsumer` y en la reasignación manual (una fila más con `CauseMessageId`, en la misma transacción que reemplaza el paso), la comparación de la revisión al decidir, el relleno idempotente por tenant (`Backfilled` y `BackfilledReassignment`) y `Approval.require_distinct_approvers` desde `Organization.Contracts`.
     - **4i-3:** el avance de varios niveles en `DecideApproval` (`ApprovalChain.AfterDecision`, `Final = false`, el siguiente nivel con su delegación, `ApprovalStepOpenedV1`), la lectura de la marca `ApprovalsV2CutoverCompletedAtUtc` de `plat.FeatureFlag` (los opcionales después de la marca) y la congelación otra vez de RN-204 con una contrapropuesta.
     - **Fuera de 4i-1 a 4i-3:** habilitar `NoticeOnly` y `MedicalLeave` (pasos con `DueAtUtc` nulo) solo tras la versión compatible de respaldo y la prueba de reversión en staging (compuerta de abajo).
   - **Compuerta de despliegue de 4i: `DueAtUtc` nulo** (nota del dueño en el comentario 8080231414 de #538; separada de la compuerta de siembra y *readiness* de 4h-2b-3; no bloquea el _expand_ de 4h-2b-2). Que N-1 pueda seguir escribiendo `DueAtUtc` no prueba que pueda leer un nulo. Antes de que algo escriba un paso `NoticeOnly` sin vencimiento: verificar el *swap* o la retirada de todos los lectores N-1 (API, Worker y jobs, exportes ARCO, la web, los clientes generados y cualquier otro consumidor) y probar cursores antiguos y nuevos y lecturas durante versiones mixtas. Si no hay compatibilidad, la escritura de nulos se queda deshabilitada hasta actualizar los lectores. En un *rollback* después de haberlos producido, se conserva el esquema anulable y lectores compatibles: nunca se inventa un plazo para rellenarlos ni se vuelve a `NOT NULL` sin una estrategia explícita.
   - **Compuerta de 4i: inventario de rutas** (resolución de `PA-F2-004-59`, comentario 8085909962 de #540, §15). Antes de habilitar 4i, en cada ambiente: la evidencia del inventario de solo lectura de los doce tipos por tenant (ausencia, hueco inicial, huecos o traslapes entre versiones, cobertura actual y futura, textos canónicos y flujos pendientes fuera de cobertura) y la resolución de los casos que bloquearían la apertura. Con un caso real, la contención de (b): "aprovisionamiento pendiente" con la fecha original, reintentos acotados, alerta a operación y retoma explícita e idempotente, sin ruta sustitutiva. La 1916 es una señal, no el inventario.
10. **4j — escalamiento** (RN-203, RF-NOT-006).
    - Implementa: `EscalateRequestJob` (Hangfire, diferido por paso, cola `notifications`, 05 §9.2) con `ApprovalEscalations.Evaluate`; el calendario del aprobador por la interfaz acotada de `Scheduling.Contracts` (PA-F2-004-4, nunca `ISchedulingQueries`), con los festivos que le aplican según RN-048 (nacionales, de su razón social o de su centro); para RH del alcance como grupo o un aprobador sin expediente, el respaldo S-18 en `Tenant.DefaultTimeZone`, con solo los festivos nacionales y el valor de la clave a nivel tenant (PA-F2-004-45, PA-F2-004-49); `req.ApprovalEscalation`, `ApprovalEscalatedV1` y la notificación (`INotificationRequests`); el filtro `escalated` de la bandeja; reemplaza la ventana natural de 48 h de 19h por la regla de la ruta en los pasos que abre 4i; los pasos `Backfilled` conservan el comportamiento de 19h y 4j no los escala (06 ENT-ApprovalStep).
    - Bloqueo: **[espera 4h]**. El PR de documentación que traía `PA-F2-004-3` (resuelta: horas efectivas del horario del aprobador, opción (a)), `PA-F2-004-4` (resuelta: ADR-020 §2 y 05 §3.4 precisados antes de introducir la dependencia), `PA-F2-004-45` y `PA-F2-004-49` ya se fusionó (#497). La fila del permiso de CP-08 **[espera BLK-F2-005]**.
11. **4k — rutas en la web** (UX-094: editor y simulador con `approval-preview`).
    - Bloqueo: **[espera 4h]**.
12. **4l — aprobación en lote** (RN-206, RF-INC-012): `POST /approvals/batch-approve` con `BatchApproval.Admits` y la acción en la bandeja web.
    - Bloqueo: **[espera BLK-F2-005]** (el primer sujeto que admite lote; hoy solo hay correcciones, que nunca lo admiten). `PA-F2-004-7` se sigue con la lista de 07.
13. **4m — móvil:** UX-050 "Mi equipo hoy" sin mapas ni fotos (D31) y la bandeja móvil, con aprobar en ≤ 2 toques desde la notificación (RNF-020).
    - Bloqueo: **[espera app]** (D60: en paralelo, no detiene lo demás).
14. **4n — cierre:** TST-035, TST-008 (parte de escalamiento, con BLK-F2-005), RNF-020, el aviso al aprobador de una solicitud cancelada (RF-INC-012 CA2, N-06 de 09 §7.2; `SUPUESTO` 84) y el registro de RF-INC-012, RF-ADM-009 y RF-ADM-010 en `tools/gates/implemented-rf.txt` solo con sus CA cubiertos de punta a punta.

## 2. Núcleo puro de rutas, delegación y escalamiento (parte 4a)

Todo vive en `src/Modules/Requests/Jornada.Modules.Requests/Domain/Approvals/`, es `internal` y no lee nada: el organigrama, la política, las delegaciones, las horas laborables, los festivos, los plazos y el "ahora" llegan como argumentos. No hay una sola cifra de RN-203 en `src/`: las 48 h, las 2 h, los 60 min y el horario de 09:00 a 18:00 solo aparecen en las pruebas. El código de 19h no cambia.

| Qué | Dónde | Cómo |
|---|---|---|
| Personas y vocabulario | `ApprovalParties.cs` (`ApproverKind`, `RouteSubjectKind`, `Party`, `Assignment`, `ConflictSet`, `OrgChart`, `RouteContext`) | `ApproverKind` y `StepStatus` tienen los nombres de las columnas de 06 (`RequestsVocabulary`); `RouteSubjectKind`, los tipos de `SubjectKind` de `ENT-ApprovalRoute`. Una persona es su usuario, su expediente o ambos, y dos son la misma si comparten cualquiera. `Assignment` es lo que espera un paso: el tipo, la persona (nula para RH del alcance, que es un grupo) y el delegante. `ConflictSet` es el trabajador y el solicitante. |
| Ruta congelada (RN-200, RN-204) | `ApprovalRoutes.cs` (`ApproverSpec`, `RouteThreshold`, `RouteLevel`, `RouteDefinition`, `FrozenRoute`, `ApprovalRoutes.Freeze`) | La ruta tiene niveles 1…n y el primero no tiene condición. `Freeze` toma los niveles cuyo umbral se cumple con los datos del sujeto al crearlo (`{"days":{"gt":10}}` → `RouteThreshold("days", 10)`), los numera otra vez desde 1 y resuelve cada aprobador en orden con el organigrama de la fecha de creación. |
| Aprobador y conflicto (RN-201, A-1, A-2) | `ApprovalRoutes.Resolve`, `Climb` y `MayDecide` | `DirectManager` empieza en el jefe directo y `ManagerOfManager` en el jefe de este. Quien no puede decidir (el trabajador, el solicitante o, con `require_distinct_approvers`, el aprobador de un nivel anterior) pasa el nivel a su jefe, y así hacia arriba. Sobre el último jefe o en un ciclo del organigrama, el nivel va a RH del alcance. Un `SpecificUser` en conflicto también va a RH. Ningún nivel queda sin aprobador. |
| Cambio de jefe (RN-205) | `ApprovalRoutes.AfterManagerChange` | Resuelve otra vez, en orden y con el organigrama desde la fecha del cambio, el nivel pendiente y todos los siguientes, igual que `Freeze`: los que salen de la cadena de jefes se mueven con ella y un nivel de usuario específico se compara otra vez con los aprobadores anteriores, así que con `require_distinct_approvers` pasa a RH si ese usuario es el nuevo jefe y lo recupera si deja de serlo (RN-201 (3), MAJOR de la revisión de #466); los niveles decididos conservan su validez y los de RH no cambian. Quien ya decidió un nivel cuenta para los aprobadores distintos. Si el nuevo jefe es el solicitante, sube (RN-201). |
| Delegación (RN-202, RN-201 (2), A-3) | `ApprovalDelegations.cs` (`ApprovalDelegation`, `ApprovalDelegations.Apply` y `Reassign`) | Una delegación va a otra persona, entre dos fechas incluidas, para uno o más tipos. `Apply` da el paso al delegado mientras la delegación cubre al aprobador, el tipo y el día, con `DelegatedFrom`; si el delegado no puede decidir, el paso sube al jefe del delegante (o a RH). Un paso delegado no se vuelve a delegar. `Reassign` mueve un paso pendiente solo con `ReassignPending`. |
| Escalamiento (RN-203, D14) | `ApprovalEscalations.cs` (`EscalationRule`, `WeeklyBusinessHours`, `BusinessTime`, `ApprovalEscalations.Evaluate`) | La regla trae el plazo, el reloj (natural o laborable), los destinos en orden y, para un permiso, la anticipación al inicio: `max(desde, min(vence, inicio − anticipación))`. El reloj laborable cuenta solo dentro de las horas del aprobador en su zona IANA, sin sus festivos, y el vencimiento siempre cae dentro de un tramo o en su final. `Evaluate` da lo que necesita `EscalateRequestJob`: no está pendiente, todavía no vence, escala a quién (resuelto como un nivel) y cuándo vuelve a vencer, o ya no hay destino. Nunca decide. |
| Cadena y autoridad (RN-204, A-4, D14) | `ApprovalChain.cs` (`StepStatus`, `ApprovalChain`, `ApprovalAuthority`, `BatchApproval`) | Solo un paso pendiente cambia: una persona lo aprueba o lo rechaza; el sistema solo lo cancela o lo reemplaza. Un rechazo termina la cadena en cualquier nivel; la aprobación del último la termina aprobada (`Final`); otra aprobación abre el siguiente nivel. `ApprovalAuthority.Check` dice qué papel tiene alguien en un paso (aprobador, delegado vigente, delegante, destino de un escalamiento o RH del alcance) y lo rechaza con `ConflictOfInterest` si es el trabajador, el solicitante o un aprobador anterior, sea cual sea su papel. |
| Lote (RN-206) | `BatchApproval.Admits` | Permisos (llegar tarde, salida anticipada, por horas), vacaciones sin conflicto y extra (previa o ratificación). Nunca una corrección, una justificación, una licencia, una incapacidad, una excepción de modalidad ni un viaje. |
| Proyecto de pruebas | `tests/Jornada.Modules.Requests.Tests` (en `Jornada.slnx`), `InternalsVisibleTo` en el módulo | xUnit v3 y Shouldly, como los demás proyectos de pruebas; sin paquetes nuevos. `FakeClock` es un `IClock` de NodaTime escrito en la prueba (NodaTime.Testing no está en el repositorio). |

**Pruebas** (`tests/Jornada.Modules.Requests.Tests/Approvals/`, 69 casos, sin SQL):

- `ApprovalRoutesTests` (18): el jefe directo de la fecha de creación; los umbrales (12, 10 y sin el dato) y la numeración; sin jefe y jefe sin jefe → RH; el jefe solicitante sube; la misma persona en dos niveles con la política encendida y apagada; conflicto en todos los niveles → RH en cada uno; un ciclo del organigrama → RH; la validación de una ruta; CP-35 (b): dos pendientes con el jefe A pasan a B y la tercera sigue en RH con la aprobación de A; quien decidió un nivel por delegación no decide el siguiente después del cambio; el nuevo jefe solicitante sube; la paridad con `ApprovalRoute.FirstLevel` de 19h (4 casos) y con los vocabularios de las columnas.
- `ApprovalDelegationsTests` (12): CP-35 (a): "Luis, por delegación de Mariana"; la solicitud de Luis sube al jefe de Mariana o a RH sin él; el delegado que ya decidió un nivel; la vigencia el día antes, el primero, el último, el día después, otro tipo y terminada (6 casos); sin encadenar; `ReassignPending`; la validación.
- `ApprovalEscalationsTests` (18): fin de semana y paso abierto en sábado; un festivo de la fecha (16-nov-2026); Tijuana a través del cambio de horario del 8-mar-2026; un tramo sobre el cambio cuenta 3 h en marzo y 5 h en noviembre; un oráculo que cuenta minuto a minuto ~950 aperturas con ventanas de 1, 4, 9 y 48 h (el vencimiento siempre es un día hábil, sin festivo, entre 09:01 y 18:00); horas que se acaban o vienen en desorden; CP-08 con `FakeClock` (09:00 al jefe del jefe, 10:00 a RH, a las 11:00 ya no hay destino y nada decide); el permiso pedido con menos de la anticipación; un paso cerrado no escala (5 estados); el destino que no agrega a nadie se salta; el escalamiento nunca va al solicitante ni a quien decidió un nivel anterior; el siguiente vencimiento en la zona del nuevo destino; la validación.
- `ApprovalChainTests` (21): RN-204; D14 con las 72 transiciones posibles (solo 4 se permiten); quién decide; el trabajador como aprobador, delegado, delegante, destino o RH, y el solicitante, siempre `ConflictOfInterest`; el delegado vigente y vencido y el delegante; el destino de un escalamiento y el aprobador original; aprobadores distintos; RN-206 con los 12 tipos (13 casos) y el número de tipos que admite un lote.

**Mutaciones manuales** (cada una aplicada sobre el código, con su prueba en rojo, y revertida con `git checkout`; 68 pruebas en cada corrida):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | `ApprovalAuthority` ignora el conflicto: **alguien aprueba lo suyo** | 2 |
| M2 | El reloj laborable cuenta desde la apertura aunque caiga fuera de un tramo: **escala en hora no laborable** | 5 |
| M3 | Los festivos no se descuentan | 2 |
| M4 | `require_distinct_approvers` se ignora al resolver | 5 |
| M5 | Un paso delegado se vuelve a delegar (encadenar) | 1 |
| M6 | El delegado decide aunque tenga conflicto | 2 |
| M7 | El sistema puede aprobar un paso pendiente (aceptación tácita) | 2 |
| M8 | El último día de la delegación queda fuera | 1 |
| M9 | El escalamiento repite al aprobador que ya tiene el paso | 1 |
| M10 | El cambio de jefe vuelve a resolver los niveles decididos | 2 |
| M11 | La anticipación de un permiso escala antes de abrir el paso | 1 |
| M12 | El conflicto solo mira al trabajador, no al solicitante | 6 |
| M13 | El reloj laborable cuenta como natural | 4 |
| M14 | Un lote admite correcciones | 2 |
| M15 | El escalamiento ignora a quien decidió un nivel anterior | 1 |
| M16 | El cambio de jefe ignora a quien decidió un nivel anterior | 1 |
| M17 | `AfterManagerChange` vuelve a resolver solo los niveles de la cadena de jefes (el MAJOR de la revisión de #466; 69 pruebas) | 1 |

**Sin acreditar:** RN-200…206, TST-035 y TST-008 no se completan aquí: el núcleo no guarda, no publica ni escala nada. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, ninguna prueba lleva un id de CA ni un `Trait` de TST, y las pruebas se nombran por su regla (`RN_201_…`).

## 3. Esquema de delegaciones y escalamientos (parte 4b)

Solo esquema y persistencia: las dos tablas de `req` que 06 define para RN-202 y RN-203, sus registros internos de EF, la forma canónica de `SubjectKindsJson` y sus líneas del inventario de datos personales. No hay endpoints, jobs, consumidores ni cambios al OpenAPI, y nada escribe todavía en las tablas: las delegaciones llegan con 4c y los escalamientos con 4j. El núcleo de 4a no cambia; `SubjectKindsJson` es un archivo nuevo a su lado.

| Qué | Dónde | Cómo |
|---|---|---|
| `req.ApprovalDelegation` (06 ENT-ApprovalDelegation, RN-202) | `Persistence/ApprovalDelegationRecord.cs`, `RequestsDbContext.ConfigureApprovalDelegation` | Las columnas de 06: `Id` (PK agrupada), el bloque `[C]` (`TenantId`, `CreatedAtUtc` con `SYSUTCDATETIME()`, `CreatedByUserId`, `UpdatedAtUtc`, `UpdatedByUserId`, `RowVersion`), `DelegatorEmployeeId`, `DelegateEmployeeId`, `StartDate` y `EndDate` (`date`), `SubjectKindsJson` (`nvarchar(max)`), `ReassignPending` e `IsDefault` (`bit`) y `Status` (`varchar(16)` con colación binaria, `Active` por defecto). CHECK: `CK_ApprovalDelegation_NotSelf` (delegante ≠ delegado, el "CK distinto" de 06), `CK_ApprovalDelegation_Dates` (`EndDate >= StartDate`), `CK_ApprovalDelegation_Status` (`Active`, `Ended`) y `CK_ApprovalDelegation_SubjectKindsJson` (`ISJSON` y un texto que empieza con `["` y termina con `"]`: un arreglo JSON no vacío cuyo primer y último elemento son cadenas; no mira los de en medio ni que cada cadena sea un tipo, SUPUESTO 32). Índices: `IX_ApprovalDelegation_Delegator` e `IX_ApprovalDelegation_Delegate`, `(TenantId, persona, StartDate) INCLUDE (EndDate, Status)`: las delegaciones de un jefe al abrir un paso y las de un delegado en la bandeja y la decisión (4c). |
| `req.ApprovalEscalation` (06 ENT-ApprovalEscalation, RN-203) | `Persistence/ApprovalEscalationRecord.cs`, `RequestsDbContext.ConfigureApprovalEscalation` | El bloque `[E]` (`TenantId`, `RecordedAtUtc`, `ActorUserId`, `ActorKind`, `OnBehalfOfUserId`) y las columnas de 06: `Id` (PK no agrupada), `ApprovalStepId`, `EscalationLevel` (`tinyint`), `EscalatedToEmployeeId` y `EscalatedToUserId` (nulos los dos: RH del alcance, `SUPUESTO` 28). CHECK: `CK_ApprovalEscalation_EscalationLevel` (≥ 1) y `CK_ApprovalEscalation_Actor` (solo `System`, sin usuario ni "en nombre de"). `CIX_ApprovalEscalation`, único y agrupado, `(TenantId, ApprovalStepId, EscalationLevel)`. `FK_ApprovalEscalation_ApprovalStep` sobre `(TenantId, ApprovalStepId)` hacia `UQ_ApprovalStep_TenantId_Id`, la llave alterna nueva del paso. EF declara `TR_ApprovalEscalation_AppendOnly` (`HasTrigger`) y guarda sin `OUTPUT`. |
| Clases de tabla | `db/security/table-classes.json`, `TestDatabase.Classification` | `req.ApprovalDelegation` es `Mutable` (06 §5.1, "Configuración y solicitudes": DML completo, sin borrado lógico). `req.ApprovalEscalation` es `AppendOnly` (06 §5.1 la nombra): `SELECT, INSERT`, `DENY UPDATE, DELETE` y el trigger `INSTEAD OF UPDATE, DELETE` que genera el migrador. |
| RLS | `db/security/010_rls.sql` (sin cambios), `TenantDbContext` | La política cubre las dos tablas por introspección (tienen `TenantId`): filtro y los tres predicados de bloqueo. EF les pone el filtro de tenant por ser `ITenantOwned`, y `TenantStampingInterceptor` escribe el tenant. Ningún `IgnoreQueryFilters`. |
| Vocabulario | `Persistence/RequestsVocabulary.cs` | `DelegationActive`, `DelegationEnded`, `DelegationStatuses` y `SystemActor`. Los CHECK se arman desde aquí. |
| Migración | `Persistence/Migrations/20261218072413_ApprovalDelegationsAndEscalations.cs` (`internal`) | Solo _expand_: `AddUniqueConstraint` en `req.ApprovalStep`, dos `CreateTable` y tres `CreateIndex`. Su `Down` borra las dos tablas y la llave alterna. El _snapshot_ pasa a `ProductVersion` 10.0.16, como los de los demás módulos. |
| Forma canónica de los tipos | `Domain/Approvals/SubjectKindsJson.cs` | `Write`: los nombres exactos de `RouteSubjectKind`, una vez cada uno y en orden ordinal (`["LateArrivalPermission","Vacation"]`); rechaza un conjunto vacío y un valor fuera del enum. `Read`: solo el texto canónico; cualquier otro (otro orden, espacios, otra caja, repetidos, escapes, vacío, un nombre desconocido o algo que no es un arreglo de cadenas) da `null`. Puro, sin EF. |
| Inventario (D56) | `Compliance/Retention/PersonalDataInventory.cs` | Las dos tablas en la categoría `Requests`, `HandlerPending 33i-1` (`SUPUESTO` 33). Salen de la línea `Future` de BLK-F2-004, donde quedan `req.Request` y `req.RequestEvent`. **Actualización:** la parte 33i-1e-3 de BLK-F1-033 (§27 de su nota) escribe sus handlers y las pasa a `Handled`. |

**El inventario y #464.** La parte 33i-1e-2b de BLK-F1-033 (#464, `eed69762`) se fusionó mientras se construía esta parte y dejó en `main` el patrón: los almacenes de `req` con handler (`req.ApprovalStep`, `req.RequestNote`) son `Handled` y los registra Requests (`Requests/Retention`); su prueba esperaba `req` sin pendientes. Esta parte se rehízo sobre ella. Las dos tablas nuevas nombran personas (el delegante, el delegado, el destino de un escalamiento y, por su paso, el trabajador), pero no tienen handler: quedan `HandlerPending 33i-1`, y `PersonalDataInventoryTests` espera exactamente esas dos líneas pendientes en `req`. El gate de D56 (`Api.Tests`) lo permite, porque un almacén que existe solo puede estar `Handled` o `HandlerPending`. **Actualización:** la parte 33i-1e-3 de BLK-F1-033 (§27 de su nota), hecha sobre la rama de esta parte, escribe los dos handlers en `Requests/Retention`, pasa las dos líneas a `Handled`, y `PersonalDataInventoryTests` vuelve a esperar `req` sin pendientes.

**Pruebas:**

- `SubjectKindsJsonTests` (27: 4 hechos y una teoría de 23 casos; `tests/Jornada.Modules.Requests.Tests/Approvals/`): el orden y los repetidos; los 12 nombres literales en orden ordinal, que no es el del enum; las 4 095 combinaciones no vacías de ida y vuelta, cada texto distinto y con la forma del CHECK; `Write` rechaza un conjunto vacío, un valor fuera del enum y nulo; `Read` rechaza nulo y 23 textos no canónicos. `Jornada.Modules.Requests.Tests` pasa de 88 a 115.
- `ApprovalDelegationSchemaTests` (4, SQL Server en Testcontainers): las 5 formas aceptadas y 8 rechazadas con 547 (la misma persona, fechas al revés, un estado fuera del vocabulario o el de las fechas, tipos que no son JSON, vacíos, un objeto o un número), los nombres de los CHECK y de los índices, sin trigger, y su clase en `table-classes.json` igual a la de las pruebas; el rol de la aplicación la registra y la termina antes (`Ended`), y su `RowVersion` cambia; RLS: A no escribe una delegación de B ni mueve la suya a B (33504), B no la ve, no la termina ni la borra (0 filas) y sin contexto no se ve nada; EF la guarda con los tipos canónicos bajo el filtro de tenant (`[TenantId] = @…` en su SQL), la relee, la termina con otro `RowVersion`, y B no la lee.
- `ApprovalEscalationSchemaTests` (4): 3 formas aceptadas (al jefe del jefe, a RH con los dos nulos, a un usuario); rechazadas con 547: el nivel 0, un actor `User`, el sistema con usuario o "en nombre de", un actor fuera de 06, un paso que no existe y un paso de otro tenant; un nivel repetido con 2601; los nombres de los CHECK, de la llave foránea y sus columnas (`TenantId`, `ApprovalStepId`), el trigger igual al que declara EF y su clase; `jornada_app_role` y `jornada_worker_role` insertan y leen, y `UPDATE` y `DELETE` les dan 229; al dueño de la base, 51000, y las filas siguen como se escribieron; RLS: A no escribe una escalada de B ni sobre un paso de B (33504), B no ve ni escribe las de A, y sin contexto no se ve nada; EF escribe dos escaladas de un paso y las relee en A, y B no ve ninguna.
- En verde y sin cambios: `ApprovalStepSchemaTests` (3), `ApprovalInboxTests` (5), `ApprovalDecisionTests` (4), `ApprovalApplicationTests` (5), `ArcoAccessExportTests` (28, con la parte de Requests de #464), `RlsCoverageTests` (9), `AppendOnlyTests` (8), `DatabasePermissionsTests` (2), `MigrationsModelTests` (14); `Jornada.Modules.Compliance.Tests` (503), `Jornada.Api.Tests` (312, con el gate de D56) y `Jornada.ArchitectureTests` (241).

**Mutaciones manuales** (cada una aplicada, con su prueba en rojo, y revertida):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | Sin `CK_ApprovalDelegation_NotSelf` en la migración: **alguien se delega a sí mismo** | 1 de 4 (`ApprovalDelegationSchemaTests`) |
| M2 | `req.ApprovalEscalation` como `Mutable` en `table-classes.json`: **el producto despliega la tabla sin `DENY` ni trigger** | 1 de 4 (`ApprovalEscalationSchemaTests`, la clase del producto) |
| M3 | `req.ApprovalEscalation` como `Mutable` en la clasificación de las pruebas: la base de la prueba sin `DENY` ni trigger | 2 de 4 (`UPDATE` sin 229 y sin trigger) |
| M4 | `req.ApprovalDelegation` fuera de la política de RLS (`010_rls.sql`) | 4 de 4 (`ApprovalDelegationSchemaTests`: el gate de cobertura del migrador rechaza la base) y 1 de 9 (`RlsCoverageTests`) |
| M5 | `SubjectKindsJson.Write` en el orden del enum, no en el ordinal | 2 de 27 |
| M6 | `SubjectKindsJson.Read` acepta un texto que no es el canónico | 4 de 27 |
| M7 | Sin `CK_ApprovalEscalation_Actor`: una persona escala | 1 de 4 |
| M8 | Sin `HasTrigger` en la configuración de EF | 1 de 4 |
| M9 | La llave foránea de la escalada solo por `ApprovalStepId`: **una escalada de A cuelga de un paso de B** | 1 de 4 |

**Sin acreditar:** RN-202 y RN-203 no se completan aquí: nada escribe ni lee todavía las tablas. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`; las pruebas nuevas no llevan id de CA ni `Trait` de TST, y se nombran por su regla (`RN_202_…`, `RN_203_…`) o por el requisito de seguridad que ya está registrado (`SEC_002_…`, `SEC_005_…`).

**Lo que no se cierra aquí:** los handlers de las dos tablas (`SUPUESTO` 33, `PA-F2-004-12`; los escribe la parte 33i-1e-3 de BLK-F1-033, §27 de su nota) y el significado de `IsDefault` (`SUPUESTO` 31, `PA-F2-004-11`).

## 4. Cambio de jefe con pasos pendientes (parte 4d-1)

RN-205 sobre los pasos de un nivel de 19h: cuando un trabajador cambia de jefe directo, cada paso pendiente cuyo aprobador sale de la cadena de jefes pasa al nuevo jefe. El paso viejo queda `Superseded` (nadie lo decidió) y uno nuevo del mismo nivel espera al nuevo aprobador. Los pasos decididos, cancelados o de un usuario nombrado no cambian. La reasignación manual por RH es 4d-2 (§1).

| Qué | Dónde | Cómo |
|---|---|---|
| Evento | `Organization.Contracts/IntegrationEvents/ManagerChangedV1.cs` | `ManagerChangedV1(EmployeeId, EffectiveDate, ChangedFields)` de 07 §5.2: el trabajador, el primer día con el nuevo jefe y los campos que cambiaron, como la enumeración `ManagerAssignmentField` (hoy solo `ManagerEmployeeId`). Lleva los nombres de los campos y nunca sus valores (05 §3.5): ni el jefe anterior ni el nuevo. La regla 7 de arquitectura no admite texto en un evento (`SUPUESTO` 39). |
| Publicación | `Employees/Managers.cs` (`AssignManagerHandler`) | Se publica con `IOutbox` en la transacción de `POST /employees/{id}/manager`, después de guardar y antes de la auditoría. Un cambio rechazado (el mismo jefe, una fecha que traslapa o posterior a hoy, un ciclo) no publica nada, porque la unidad de trabajo descarta el outbox de un resultado fallido. La baja de un jefe no publica (`SUPUESTO` 45). |
| Consumidor | `Approvals/ManagerChange.cs` (`ManagerChangedConsumer`, registrado en `AddRequestsWorker`) | Ignora un cambio que no toca `ManagerEmployeeId`. Si lo toca, envía `RerouteAfterManagerChangeCommand`, que se une a la transacción de la entrega y la hace fallar si falla, para que se reintente. El tenant es el del mensaje (`TenantScope` del transporte, como en todos los consumidores): filtro de EF y RLS. |
| Reubicación | `RerouteAfterManagerChangeHandler` | Lee los pasos `Pending` del trabajador. Arma el organigrama vigente al entregar (`SUPUESTO` 40): el jefe directo y, mientras el alcanzado no pueda decidir, el de arriba. Lee la política del día del cambio. Toma el candado de cada sujeto en orden (`RequestsLocks`, como `OpenApprovalConsumer` y `CancelApprovalConsumer`) y lo vuelve a leer: si ya no está pendiente, lo deja. Si el aprobador cambia, guarda primero el viejo como `Superseded` (el índice único filtrado admite un solo paso pendiente por sujeto) y después agrega el nuevo con el mismo sujeto, nivel, tarjeta, solicitante, `DueAtUtc` y `EscalationLevel` (`PA-F2-004-9`), sin delegación (`SUPUESTO` 42). Registra `ApprovalStepReassigned` como sistema, con el sujeto, el trabajador, el paso nuevo, la causa `ManagerChanged`, el día y los cambios de `Status`, `AssigneeKind` y `AssigneeEmployeeId`. Solo ids y códigos. |
| Nivel y aprobador del paso | `PendingStepRoutes` (`SpecOf`, `AssignmentOf`, `AfterManagerChange`) | Lee el nivel de la ruta de un paso de 19h (`SUPUESTO` 41) y aplica `ApprovalRoutes.AfterManagerChange` de 4a a una ruta de un nivel, sin niveles decididos antes. El resultado es nulo cuando el aprobador es la misma persona (o RH, y sigue siendo RH). Un paso delegado sigue igual mientras su delegante sea el jefe que da la cadena. |
| Bandeja y decisión | Sin cambios (19h) | `GET /approvals/inbox` solo lista pasos `Pending` y `DecideApproval` responde 409 `RequestAlreadyResolved` a cualquier paso que no lo esté: un paso `Superseded` no se ve ni se decide. El nuevo lo ve y lo decide el nuevo jefe; `ApprovalDecidedV1` lleva el id del paso nuevo y el mismo sujeto, que es lo que aplica TimeTracking. |
| Vocabulario | `RequestsVocabulary.Superseded` | La constante del estado que ya admitía el `CHECK` de 19h. El texto del `CHECK` no cambia y no hay migración. |

**Pruebas:**

- `tests/Jornada.Modules.Requests.Tests/Approvals/PendingStepRoutesTests.cs` (12 casos, sin SQL):
  - el paso del jefe pasa al nuevo y no se mueve si ya está con el jefe vigente, sea cual sea la política;
  - `SUPUESTO` 25: el paso de RH sin jefe pasa al nuevo jefe si la política lo manda al jefe, y se queda en RH por política, sin política o sin jefe;
  - el paso del jefe va a RH si el trabajador se queda sin jefe;
  - el usuario nombrado nunca se mueve;
  - un paso que subió al jefe del jefe es un nivel del jefe directo;
  - el paso delegado por el jefe vigente se queda, y el del jefe anterior pasa al nuevo sin la delegación;
  - la lectura de las columnas;
  - la paridad con `ApprovalRoute.FirstLevel` de 19h (4 casos: con el mismo organigrama nada se mueve);
  - el consumidor envía el comando con el trabajador y el día, ignora un cambio de otros campos y hace fallar la entrega si el comando falla.
- `tests/Jornada.IntegrationTests/ApprovalManagerChangeTests.cs` (2 casos, SQL Server con Testcontainers):
  - Un trabajador con jefe A, una corrección pendiente y cuatro pasos más del mismo trabajador: uno escalado una vez con otro vencimiento, uno de un usuario nombrado, uno aprobado y uno cancelado. Al cambiar a B: los dos pendientes del jefe quedan `Superseded` y sus reemplazos esperan a B con el vencimiento y el nivel de escalamiento de antes, la tarjeta y el solicitante. Los otros tres no cambian. Hay dos entradas de auditoría del sistema con sus campos. B ve los dos en la bandeja, y A, que ya no es jefe de nadie, no tiene bandeja (403). RH del alcance recibe 409 `RequestAlreadyResolved` en el paso viejo, y B aprueba el nuevo.
  - `SUPUESTO` 25 de punta a punta: un trabajador sin jefe tiene el paso en RH y recibe su primer jefe. El mismo evento, entregado primero en el tenant B (que tiene un paso falsificado del mismo trabajador), no mueve nada en ninguno de los dos. Entregado en su tenant, el paso pasa al jefe con su vencimiento. Entregado otra vez, no hace nada: dos filas y una entrada de auditoría. El paso de B nunca cambia.
- `StructureEndpointsTests.Managers.cs` (1 caso): cada cambio publica un `ManagerChangedV1` con el trabajador, el día y `[0]`, sin el jefe. El mismo jefe, una fecha que traslapa, una fecha posterior a hoy y un ciclo no publican nada.
- `WorkerIntegrationEventsTests` (1 caso): solo Requests consume el evento en el worker, y no está declarado sin consumidor (ADR-IMP-008).

**Mutaciones manuales** (cada una aplicada, con al menos una prueba en rojo, y revertida con `git checkout`):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | **El paso viejo no queda `Superseded`** (queda `Cancelled`) | 2 de `ApprovalManagerChangeTests` |
| M2 | **El paso nuevo no conserva su vencimiento** (ahora + 48 h) | 2 de `ApprovalManagerChangeTests` |
| M3 | **El consumidor no corre en el tenant del mensaje** (otro `TenantScope` alrededor del comando): la entrega falla y nada se mueve | 2 de `ApprovalManagerChangeTests` |
| M4 | **Se publica el evento sin cambio de jefe** (también uno para el jefe, cuyo jefe no cambió) | 1 de `StructureEndpointsTests` |
| M5 | Se reemplaza el paso aunque el aprobador sea el mismo | 5 de `PendingStepRoutesTests` |
| M6 | Se ignora la política para un paso de RH (cualquier política lo manda al jefe) | 2 de `PendingStepRoutesTests` |
| M7 | El paso nuevo no conserva su nivel de escalamiento | 1 de `ApprovalManagerChangeTests` |
| M8 | El consumidor ignora los campos que cambiaron | 1 de `PendingStepRoutesTests` |
| M9 | Los pasos pendientes se leen sin el filtro de tenant de EF (`IgnoreQueryFilters`; RLS los seguiría aislando) | 1 de `Jornada.ArchitectureTests` (R11) |

**Inventario D56:** no hay tabla nueva ni dato personal nuevo. Los pasos nuevos son filas de `req.ApprovalStep`, que el inventario ya tiene (`ApprovalStepHandler`), y el evento solo lleva ids, un día y una enumeración.

**Sin acreditar:** RN-205 y TST-035 (CP-35) no se cierran. Falta la notificación (4i), la ruta multinivel (4i) y la reasignación por RH (4d-2). Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas se nombran por su regla (`RN_205_…`), sin ids de CA.

## 5. Delegaciones: API (parte 4c-1)

La API de 07 para las delegaciones de RN-202, sin aplicarlas todavía: `GET /approval-delegations`, `POST /approval-delegations` y `POST /approval-delegations/{id}/end`. Una delegación creada aquí queda en `req.ApprovalDelegation` y llega al paquete de acceso de sus dos personas (33i-1e-3), pero todavía no cambia quién decide un paso: eso es 4c-2 (§1). Este PR cierra también los cuatro MINOR de la revisión de #472 (4b).

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoints | `Approvals/ApprovalDelegationEndpoints.cs` (mapeados en `RequestsModule.MapRequestsEndpoints`) | Grupo `API-Approvals`, `Approval.Decide` en las tres (07 §2.3: "bandeja, decisiones y delegaciones"), así que `x-roles` es `MGR, HR, ADM`, como la bandeja. `x-rf` vacío (RF-ADM-010 se acredita en 4n) y `x-sec` SEC-002, SEC-003, SEC-028 y SEC-029. La creación pide `Idempotency-Key` y devuelve 201 con `Location` y `ETag`. El fin pide `Idempotency-Key` (07: `K`) e `If-Match` (07 §1.6) y devuelve 200 con el `ETag` nuevo. La lista entra en la política `read` de 07 §1.7 (por usuario), como las lecturas de 07 que se tocan; las escrituras siguen sin política, como el resto de API-Approvals, hasta que exista `tenant-write`. El cliente de la API (`packages/api-client/src/generated`) se regenera con Orval. |
| Cuerpo y vista | `Approvals/ApprovalDelegationCommands.cs` (`ApprovalDelegationDraft`, `ApprovalDelegationView`, `ApprovalDelegationPage`) | 07 no los define (`SUPUESTO` 49). Cuerpo: `delegatorEmployeeId` (vacío: el propio expediente), `delegateEmployeeId`, `startDate`, `endDate`, `subjectKinds` y `reassignPending`. Un miembro desconocido, como `isDefault`, da 400. Vista: `id`, `delegator` y `delegate` (id y nombre), los dos días, los tipos en orden ordinal, `reassignPending`, `status` (`Active` o `Ended`) y `etag`. |
| Validación | `CreateApprovalDelegationValidator`, `ApprovalDelegationRules` | 400 con el campo: fechas `AAAA-MM-DD` exactas, el último día igual o posterior al primero, al menos un tipo por su nombre exacto (sin números ni otra caja; los repetidos cuentan una vez), un delegado distinto del delegante. |
| Alcance | `ApprovalDelegationRules.ReachesAsync` | El jefe llega a las suyas (permiso de equipo y su propio expediente). RH llega a las de los jefes de sus unidades, y ADM a todas. El filtro de alcance lee los empleados del tenant, así que un jefe de otro tenant tampoco se alcanza: 404. El delegado no necesita estar al alcance, pero tiene que existir en el tenant (404) (`SUPUESTO` 50). |
| Creación | `CreateApprovalDelegationHandler` | En orden: el jefe a tu alcance y el delegado en el tenant (404); los dos con relación laboral vigente (409 `InvalidStateTransition`); el primer día hoy o después en la zona del centro de trabajo del jefe (`SUPUESTO` 30 y 52; 400 `startDate`); el candado `req.ApprovalDelegation/{tenant}/{jefe}` (`sp_getapplock` de la transacción, como `RequestsLocks`); el traslape (409 `ApprovalDelegationOverlap`, `SUPUESTO` 51 y 54). Después, la fila `Active` con `IsDefault = 0` (`SUPUESTO` 31), los tipos de `SubjectKindsJson.Write`, `ReassignPending` como llegó (`SUPUESTO` 55), `CreatedByUserId`, y la auditoría al final. |
| Traslape | `ApprovalDelegations.Overlaps` (puro) | Otra delegación `Active` del mismo jefe que comparte un día (los dos extremos cuentan) y un tipo. Una terminada no choca. Si una fila guardada no tiene sus tipos en texto canónico, cuenta como si tuviera todos: el traslape falla cerrado (`SUPUESTO` 54). |
| Fin | `EndApprovalDelegationHandler`, `ApprovalDelegations.MayEnd` (puro) | 404 si no existe o está fuera del alcance (el delegado no la termina). 409 `InvalidStateTransition` si ya terminó o su último día ya pasó en la zona del jefe (sin relación vigente, la de referencia del país). 412 si `If-Match` no es la versión vigente o si otra escritura llega entre la lectura y el guardado. La fila pasa a `Ended` y conserva sus días (`SUPUESTO` 53). |
| Lista | `ListApprovalDelegationsHandler` | Las que la persona da o recibe y, como RH, las de los jefes de sus unidades; ADM, todas. Activas, programadas, pasadas y terminadas, de la de primer día más reciente a la más antigua y después por id, con `limit` (1 a 200) y `cursor` (`NameCursor`). Sin filtros (`SUPUESTO` 49). Los nombres se leen de Organization en llamadas de hasta 200 ids. |
| Auditoría | `IAuditTrail` | `ApprovalDelegationCreated` (cambios de `Status`, `StartDate`, `EndDate`, `SubjectKinds` y `ReassignPending`) y `ApprovalDelegationEnded` (cambio de `Status`), con `EntityType` `ApprovalDelegation`. El alcance lleva los ids del jefe y del delegado y nunca un nombre (`SUPUESTO` 34). No hay logs, eventos ni avisos (`SUPUESTO` 56). |
| TST-050 | `Tst050/OperationFixtures.cs`, `Tst050Tests.cs` | Los tres casos nuevos con sus datos: dos trabajadores vigentes para crear (la misma llave para los mismos ids) y una delegación sembrada para terminarla (`If-Match` y la misma llave). La creación y el fin entran en la suite de aislamiento (SEC-003) y las tres en la matriz de roles (SEC-029). |

**Los cuatro MINOR de #472:**

| Hilo | Qué | Arreglo |
|---|---|---|
| 4975378236 | `SubjectKindsJson.Read` lanzaba `InvalidOperationException` con un sustituto suelto escapado (`["\uD800"]`) y `ArgumentException` con uno crudo | Atrapa las dos y da `null`. `ValueEquals` también lanza con un sustituto suelto, así que no sirve. Tres casos nuevos en `SubjectKindsJsonTests` (dos escapados en la teoría y un hecho con los crudos, que la teoría no puede llevar). |
| 4975380726 | `SUPUESTO` 32 y la fila de §3 decían que el CHECK garantiza "un arreglo de cadenas" | Ahora dicen lo que garantiza: JSON válido que empieza con `["` y termina con `"]`, es decir, un arreglo no vacío cuyo primer y último elemento son cadenas, sin mirar los de en medio ni que cada cadena sea un tipo. También se corrigieron los comentarios de `RequestsDbContext` y la misma frase en la nota de BLK-F1-033. El esquema no cambia. |
| 4975916335 | Ningún caso aislaba la mitad `ISJSON` del CHECK | `N'["Vacation"x"]'` en `ApprovalDelegationSchemaTests`: pasa el `LIKE` y solo `ISJSON` lo detiene. |
| 4976273023 | Ninguna prueba fijaba que `Status` y `ActorKind` distinguen mayúsculas (`Latin1_General_100_BIN2`) | `'active'` en `ApprovalDelegationSchemaTests` y `'system'` en `ApprovalEscalationSchemaTests` se rechazan con 547, como en `IdentitySchemaTests`. |

**Pruebas:**

- `tests/Jornada.Modules.Requests.Tests/Approvals/ApprovalDelegationRulesTests.cs` (7, sin SQL):
  - el traslape con los dos extremos incluidos, un día antes o después, otro tipo, una terminada y otro jefe;
  - el fin, hasta el último día y una sola vez;
  - una fila con tipos no canónicos cuenta como todos, y su vista falla;
  - el cuerpo, con 16 casos rechazados por campo;
  - el alcance: el jefe solo las suyas, RH las de los jefes de sus unidades, ADM todas, nada sin permiso;
  - el nombre del candado;
  - el cursor, incluido uno hecho a mano con el año 0, que NodaTime lee como fecha ISO válida pero no cabe en `DateOnly`: se descarta (400 `cursor`, no 500).
- `SubjectKindsJsonTests`: 30 (27 + 3 del MINOR). `Jornada.Modules.Requests.Tests` pasa de 148 a 158.
- `tests/Jornada.IntegrationTests/ApprovalDelegationEndpointsTests.cs` (6, SQL Server en Testcontainers, tokens reales y un reloj fijo el 15-ene-2027 a las 09:00 de Ciudad de México, salvo en la prueba de la zona):
  - `RN_202_…`: un jefe sin llave recibe 428. Con llave crea (201, `Location`, `ETag`, los tipos una vez en orden). La misma llave devuelve la misma delegación. La fila no es por defecto y guarda los tipos canónicos y quién la creó. Un traslape da 409 `ApprovalDelegationOverlap` y otro tipo en los mismos días se acepta. Los 400 por campo, incluido `isDefault`. La lista va de la más reciente a la más antigua. El fin da 428 sin llave o sin `If-Match` y 412 con otra versión, termina una vez (409 después) y conserva los días. Una terminada ya no choca. Las cuatro entradas de auditoría llevan solo ids y códigos, sin nombres.
  - `SEC_028_…`: RH de la unidad del jefe crea por él y la ve. RH de otra unidad y otro jefe reciben 404 y no la ven ni la terminan. El delegado la ve pero no la termina. Un trabajador recibe 403 al crear y al listar. Un delegado que no existe da 404, y uno contratado el año siguiente, 409. RH la termina.
  - `SEC_003_…`: ADM de A no lista ni termina la delegación de B, y un jefe o un delegado de B da 404 en cualquier combinación. La fila de B no cambia.
  - `RN_202_…` (concurrencia): dos delegaciones que se traslapan, enviadas a la vez, dan un 201 y un 409, y queda una sola.
  - `RN_202_…` (la zona): el reloj se mueve cerca de la medianoche, donde la fecha UTC y la de Ciudad de México difieren. A las 21:00 del 15 de enero (el 16 en UTC) el 15 todavía es hoy (201) y el 14 ya pasó (400); a las 23:30 del 14 (el 15 en UTC) el 14 es hoy (201) y el 13, no. Así la prueba distingue la zona del centro de trabajo del jefe (`SUPUESTO` 52) de UTC (MINOR de la revisión de #476).
  - `D56_…`: el handler de 33i-1e-3 entrega la delegación creada por la API al jefe (`Delegator`, con el delegado y quién la creó) y al delegado (`Delegate`, con quién la creó retenido).
- `ApprovalDelegationSchemaTests` (+2 casos rechazados) y `ApprovalEscalationSchemaTests` (+1): los MINOR.
- `Tst050Tests` (3): con los tres casos nuevos.
- En verde y sin cambios: `ApprovalInboxTests`, `ApprovalDecisionTests`, `ApprovalApplicationTests`, `ApprovalManagerChangeTests`, `ArcoAccessExportTests`, `MigrationsModelTests` y `RlsCoverageTests` (82 casos junto con las tres clases de arriba); `Jornada.Modules.Compliance.Tests` (503), `Jornada.ArchitectureTests` (241), `Jornada.Api.Tests` (313, con el gate de OpenAPI y el de D56) y `Jornada.Repo.Tests` (42).

**Mutaciones manuales** (cada una aplicada, con su prueba en rojo, y revertida con `git checkout`):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | **La lista quita el filtro de tenant de EF** (`IgnoreQueryFilters`; RLS la seguiría aislando) | 1 de `Jornada.ArchitectureTests` (R11) |
| M2 | **ADM alcanza a cualquier jefe sin leer los empleados del tenant** | 1 de `ApprovalDelegationEndpointsTests` (`SEC_003`) |
| M3 | **Sin comprobar que el delegado es del tenant** | 2 (`SEC_003`, `SEC_028`) |
| M4 | **La creación con otro permiso** (`Punch.Record`, que tiene el trabajador) | 1 (`SEC_028`: el trabajador ya no recibe 403) |
| M5 | **Cualquiera con permiso de equipo alcanza a cualquier jefe** | 1 (`SEC_028`) |
| M6 | **Sin la validación del traslape** | 2 (`RN_202`, los dos) |
| M7 | Sin el candado del jefe | 1 (`RN_202` de concurrencia; depende de la carrera, en rojo en la corrida) |
| M8 | El primer día puede ser ayer | 1 (`RN_202`) |
| M8b | El primer día se compara con la fecha UTC y no con la del centro de trabajo del jefe | 1 (`RN_202` de la zona) |
| M9 | El fin no compara `If-Match` | 1 (`RN_202`) |
| M10 | Una terminada se termina otra vez | 1 (`RN_202`) |
| M11 | La fila se guarda como delegación por defecto | 1 (`RN_202`) |
| M12 | El fin no escribe la auditoría | 2 (`RN_202`, `SEC_028`) |
| M13 | El traslape sin los extremos | 2 de `ApprovalDelegationRulesTests` |
| m1 | `Read` solo atrapa `JsonException` | 1 de `SubjectKindsJsonTests` |
| m2 | `Read` lee la cadena sin atrapar `InvalidOperationException` | 2 de `SubjectKindsJsonTests` |
| m3 | El CHECK de los tipos sin `ISJSON` (en la migración) | 1 de `ApprovalDelegationSchemaTests` |
| m4 | `Status` sin colación binaria, en la migración / en el modelo (`UseCollation`) | 1 / 5 (`ApprovalDelegationSchemaTests` y `MigrationsModelTests`) |
| m5 | `ActorKind` sin colación binaria (en la migración) | 1 de `ApprovalEscalationSchemaTests` |

Una mutación sobrevivió: quitar la comprobación de que el jefe existe en el tenant. Era redundante, porque el filtro de alcance ya lee los empleados del tenant, así que se quitó del código (`refactor`) y M2 prueba la que queda.

**Inventario D56:** no hay tabla ni dato personal nuevo. Las filas que crea la API son de `req.ApprovalDelegation`, cuyo handler ya existe (33i-1e-3), y la prueba `D56_…` lo comprueba de punta a punta.

**Lo que queda para 4c-2:**

- `ApprovalDelegations.Apply` en `OpenApprovalConsumer` y en la reubicación de 4d-1 (`SUPUESTO` 42).
- `Reassign` de los pasos pendientes al crear una delegación con `ReassignPending`.
- `ApprovalAuthority` en `DecideApproval` y "por delegación de X" en la bandeja y la decisión.
- El rol `Delegate` derivado de `req.ApprovalDelegation` vigente, como dice 07 §2.2. Hasta entonces, un delegado que no es jefe no tiene `Approval.Decide`: recibe 403 en la lista y no decide nada.
- El aviso al delegado y al equipo (RF-ADM-010).

La delegación por defecto sigue esperando a BLK-F2-008 (`PA-F2-004-11`).

**Sin acreditar:** RF-ADM-010, RN-202 y TST-035 no se cierran aquí. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas se nombran por su regla (`RN_202_…`, `SEC_028_…`, `SEC_003_…`, `D56_…`), sin ids de CA.

## 6. `Request` base, `RequestEvent` y máquina común (parte 4e-1)

La base de toda solicitud de 06 (`req.Request`, TPT sin subtipos) y sus eventos (`req.RequestEvent`, append-only), con la máquina de estados común de 03 §10 como función pura. Nada escribe estas tablas todavía: el primer subtipo llega con BLK-F2-005, y la API genérica de API-Requests es 4e-2 (§1). El encargo pedía las dos mitades juntas, pero pasaban de 1 500 líneas, así que se corta donde el encargo lo prevé: esquema, máquina pura e inventario.

| Qué | Dónde | Cómo |
|---|---|---|
| Máquina | `Domain/Requests/RequestMachine.cs` | `RequestMachine.Decide(tipo, estado, acto, partes, hechos)` devuelve la fila que aplica o el motivo del rechazo, sin leer ni escribir nada. Tiene 19 filas (RN-182 a RN-186, RN-108, RN-122), cada una con sus tipos, el estado de origen, el acto, el papel, la condición, el evento y el estado destino. También dice con qué estado nace cada tipo (`Openings`, `SUPUESTO` 61), qué estados puede tener (`StatusesOf`) y cuáles son terminales o ya tienen resolución (`IsTerminal`, `IsResolved`). |
| Quién | `RequestRole`, `RequestParts`, `RequestFacts` | Cuatro papeles: el trabajador (el beneficiario, `EmployeeId`), el aprobador (quien puede decidir el paso abierto, como dice `ApprovalAuthority`), RH del alcance (o ADM) y el sistema. Una persona puede tener varios a la vez, y además ser quien la presentó. Quien llama calcula las partes y los hechos: el último nivel, si ya empezó y si se cancela sin aprobación (`SUPUESTO` 62, 63 y 65). |
| Rechazos | `RequestRefusal` | Los códigos de 07 §1.3, en este orden: `RequestAlreadyResolved` o `InvalidStateTransition` (409) si no hay fila para el estado; `Forbidden` (403) si la persona no tiene el papel; `ConflictOfInterest` (403, RN-201) si todas sus filas son sobre algo propio; `InvalidStateTransition` si no se cumple la condición (`SUPUESTO` 66 y 67). |
| D14 | `RequestMachine.Transitions`, `CK_RequestEvent_Actor` | El sistema solo vence una solicitud que espera (`Pending` y `CounterProposed` → `Expired`, `SUPUESTO` 59). Ninguna fila suya aprueba, rechaza, valida ni resuelve una cancelación, y la base lo repite: un evento del sistema solo puede ser `Expired`. |
| `req.Request` | `Persistence/RequestRecord.cs`, `RequestsDbContext.ConfigureRequest`, migración `RequestsAndEvents` | Las columnas de 06 con `[C]` y `RowVersion`, y `varchar` con colación binaria. `Origin` es vc(24) (`SUPUESTO` 57). PK `Id` no agrupada y llave alterna `UQ_Request_TenantId_Id` agrupada (06 §1.4: el tenant primero), que es también la de los eventos. `IX_Request_TenantId_EmployeeId_EffectiveFrom` e `IX_Request_TenantId_Status_ExpiresAtUtc` filtrado a `Pending`, los de 06. `UQ_Request_TenantId_ClientRequestId` filtrado a no nulo (06: UQ por tenant) (`SUPUESTO` 71). |
| Sus `CHECK` | `Persistence/RequestChecks.cs` | `CK_Request_RequestType`, `_Origin` y `_Status` (los vocabularios); `_StatusOfType` (un estado de su tipo: un permiso nunca se valida, una incapacidad nunca está pendiente); `_EffectiveDates` (`SUPUESTO` 58); `_Resolution` (`ResolvedAtUtc` existe solo si el estado tiene resolución, `SUPUESTO` 68); `_CurrentLevel` (una pendiente espera en el nivel 1 o más) y `_RouteSnapshotJson` (`ISJSON`, `SUPUESTO` 70). Cada `CHECK` deja pasar lo que está fuera de su vocabulario, y así lo rechaza el del vocabulario: cada uno rechaza justo lo que rompe su propia regla, como `ArcoVocabulary`. |
| `req.RequestEvent` | `Persistence/RequestEventRecord.cs`, `RequestsDbContext.ConfigureRequestEvent` | Las columnas de 06 con el bloque `[E]`. `RecordedAtUtc` no tiene valor por defecto. PK no agrupada y `CIX_RequestEvent` agrupado y único `(TenantId, RequestId, RecordedAtUtc, Id)`. `FK_RequestEvent_Request` va de `(TenantId, RequestId)` a `UQ_Request_TenantId_Id` (`NO ACTION`), y EF declara el trigger `TR_RequestEvent_AppendOnly`. |
| Sus `CHECK` | `RequestChecks` | `CK_RequestEvent_EventType`, `_FromStatus` y `_ToStatus` (los vocabularios, `SUPUESTO` 60). `_Transition`: el evento es el envío (de nada a un estado de `Openings`) o una fila de la máquina con sus dos estados. `_ActorKind`: `User` o `System`. `_Actor`: el sistema solo registra `Expired`, sin usuario ni "en nombre de", y una persona registra todo lo demás con su usuario (`SUPUESTO` 69). `_Level` y `_DelegatedFrom`: en 4e-1 se escribieron por tipo de evento de aprobador, y así dejaban pasar un `Rejected` de RH desde `PendingValidation` (RN-185) con nivel o delegación (MINOR de la revisión de #477); desde la migración `RequestEventApproverRows` (§7) solo los admiten las filas de aprobador de la máquina, por el par evento y estado de origen, desde el nivel 1. `_PayloadJson`. |
| Clases de tabla | `db/security/table-classes.json`, `TestDatabase.Classification` | `req.Request` es `Mutable` (06 §5.1, "Configuración y solicitudes") y `req.RequestEvent` es `AppendOnly` (06 §5.1 la nombra): `SELECT, INSERT`, `DENY UPDATE, DELETE` y el trigger `INSTEAD OF UPDATE, DELETE` que genera el migrador. |
| RLS y EF | `TenantDbContext`, `db/security/010_rls.sql` | Las dos tablas tienen `TenantId`, así que entran por introspección en la política de RLS con `SESSION_CONTEXT` y en el filtro de EF (`ITenantOwned`). Nada usa `IgnoreQueryFilters`. |
| Inventario (D56) | `Compliance/Retention/PersonalDataInventory.cs` | Las dos tablas salen de la línea `Future` de BLK-F2-004 y quedan en `Requests` como `HandlerPending 33i-1` (`SUPUESTO` 72). **Sus handlers ARCO tienen que llegar antes que el primer subtipo** (BLK-F2-005), que será lo primero que escriba una solicitud con datos reales. **Actualización:** la parte 33i-1e-4 de BLK-F1-033 (§28 de su nota) escribe sus handlers y las pasa a `Handled`, antes del primer subtipo. |

**Contra 06, 07 y 03.** Las columnas, los valores de `RequestType` y `Status`, los dos índices, la UQ de `ClientRequestId` y la clase de cada tabla son los de 06. Las diferencias:

- `Origin` vc(24) en vez de vc(16), porque `NoticeClassification` no cabe (`SUPUESTO` 57, `PA-F2-004-18`).
- Los valores de `EventType`, que 06 no da (`SUPUESTO` 60).
- `ActorKind` sin `Kiosk` ni `Support` (`SUPUESTO` 69, `PA-F2-004-22`).

De 03 §10 la máquina toma las filas de RN-182 a RN-186, RN-108 y RN-122. Lo que 03 no dice está en los `SUPUESTO` 59 a 66. La única diferencia con 07 es de alcance: `/cancel` dice "EMP, HR" y 03 solo pone al trabajador (`SUPUESTO` 63, `PA-F2-004-20`). No se cambió 06, 07 ni 03; las propuestas están en §17.

**Lo que 4e-1 no hace:** endpoints, comandos, el job de vencimiento, eventos de integración, subtipos, adjuntos, el `ApprovalStep` ligado a una `Request`, la web y los handlers ARCO de las dos tablas.

**Pruebas:**

- `tests/Jornada.Modules.Requests.Tests/Requests/RequestMachineTests.cs` (13, sin SQL):
  - las filas de la máquina por tipo son las de 03 §10, escritas aparte en la prueba;
  - una prueba exhaustiva recorre todos los tipos, estados, actos, conjuntos de partes y hechos (7 × 10 × 12 × 32 × 8 = 215 040 casos) y compara cada respuesta con lo que dicen esas filas: la fila admitida o el código de 07, y que toda fila se alcanza;
  - casos nombrados por su regla: `D14_…` (el sistema solo vence, y nadie aprueba ni rechaza por silencio), `RN_204_…` (niveles), `RN_201_…` (propia, presentada, RH que es el trabajador), `RN_182_…` (cancelar antes de la hora y revocar; desde 4e-2b, revocar antes de la fecha), `RN_108_…` (sin y con aprobación, ya empezada), `RN_184_…` (contrapropuesta), `RN_122_…` (incapacidad);
  - ya resuelta frente a acto inválido; los estados de cada tipo y con cuál nace; terminales y resueltos; los tipos de solicitud son los primeros tipos de ruta (`RouteSubjectKind`) con el mismo nombre.
- `RequestChecksTests` (3): que cada valor cabe en su columna (y que `Origin` necesita más de 16), las filas de eventos que usan los `CHECK`, y que el sistema solo registra `Expired` y solo un aprobador lleva nivel o delegación. `Jornada.Modules.Requests.Tests` pasa de 158 a 174 (158 + 13 + 3).
- `tests/Jornada.IntegrationTests/RequestSchemaTests.cs` (5, SQL Server en Testcontainers):
  - `RN_182_…`: `req.Request` acepta cada tipo en cada estado que puede tener (37 filas) y una de un día, la clave del cliente y el origen más largo. Rechaza con 547 otros 14 casos: vocabularios, otra caja, estado de otro tipo, fechas al revés, resolución de más o de menos, nivel 0 pendiente y ruta que no es JSON. La clave del cliente repetida da 2601. También fija los nombres de los `CHECK`, los índices (agrupado, únicos y filtrados) y la clase.
  - `D14_…`: `req.RequestEvent` acepta cada fila de `EventRows`, una aprobación por delegación con nota y carga, y un envío "en nombre de" otro usuario (06 §1.4). Rechaza con 547 otros 24 casos: otra transición, el sistema que aprueba, rechaza, valida o envía, una persona que vence, el sistema con usuario, `Kiosk`, otra caja, nivel o delegación fuera de un acto de aprobador, nivel 0, carga que no es JSON, una solicitud que no existe y una de otro tenant (la llave foránea lleva el tenant). También fija los nombres de `CHECK`, la llave foránea, los índices y el trigger, que es el que EF declara, y que `req.Request` no tiene trigger.
  - `SEC_005_…`: `jornada_app_role` y `jornada_worker_role` insertan un evento y cambian la solicitud (`Mutable`), pero reciben 229 al actualizar o borrar un evento, y el trigger detiene incluso al dueño de la base (51000).
  - `SEC_002_…`: escribir una solicitud o un evento de otro tenant da 33504. B no ve ni cambia lo de A, y sin `SESSION_CONTEXT` no se ve nada.
  - `EF_Core_…`: el filtro de tenant está en las dos consultas. EF escribe una solicitud con su envío y la aprueba. Una segunda copia con la versión vieja recibe `DbUpdateConcurrencyException` (el 412 de 07 §1.6: la primera resolución gana). B no lee nada.
- `PersonalDataInventoryTests`: espera exactamente las dos líneas pendientes de `req`.
- En verde y sin cambios: `MigrationsModelTests`, `RlsCoverageTests`, `AppendOnlyTests`, `DatabasePermissionsTests`, `TenantIsolationTests`, `ApprovalStepSchemaTests`, `ApprovalDelegationSchemaTests`, `ApprovalEscalationSchemaTests` y `RequestNoteSchemaTests` (55 casos junto con `RequestSchemaTests`); `Tst050Tests`, `ApprovalInboxTests`, `ApprovalDecisionTests`, `ApprovalApplicationTests`, `ApprovalManagerChangeTests`, `ApprovalDelegationEndpointsTests` y `ArcoAccessExportTests` (54 casos); `Jornada.Modules.Compliance.Tests` (503), `Jornada.ArchitectureTests` (241), `Jornada.Api.Tests` (313, con el gate de OpenAPI y el de D56) y `Jornada.Repo.Tests` (42). `openapi/v1.json` no cambia, y `Tst050Tests` no tiene operaciones nuevas.

**Mutaciones manuales** (cada una aplicada, con su prueba en rojo, y revertida con `git checkout`):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | **El vencimiento de una pendiente la aprueba** (D14, en la máquina) | 5: 4 de `RequestMachineTests` (filas, exhaustiva, `D14_…`, estados) y 1 de `RequestChecksTests` |
| M2 | **Un aprobador decide lo que presentó** (sin la segunda mitad del conflicto, RN-201) | 2 de `RequestMachineTests` (exhaustiva, `RN_201_…`) |
| M3 | **La cancelación sin aprobación ignora el plazo de RN-108** | 2 de `RequestMachineTests` (exhaustiva, `RN_108_…`) |
| M4 | **El sistema registra cualquier evento** (`CK_RequestEvent_Actor` sin la lista del sistema, en la migración) | 1 de `RequestSchemaTests` (`D14_…`) |
| M5 | **La llave foránea de los eventos sin el tenant** (solo `RequestId` → `Id`, en la migración) | 1 (`D14_…`: el evento de una solicitud de otro tenant se acepta) |
| M6 | **`req.RequestEvent` como `Mutable`** (en `table-classes.json` y en `TestDatabase`) | 2 (`SEC_005_…`: el `UPDATE` pasa; `D14_…`: la clase y el trigger) |
| M7 | **`req.Request` sin clase de tabla** (en los dos) | 6: las 5 de `RequestSchemaTests` (el migrador no crea la base) y 1 de `RlsCoverageTests` (el gate del migrador sale con error) |
| M8 | **Sin las dos tablas en el inventario** (D56) | 1 de `Jornada.Modules.Compliance.Tests` y 2 del gate de D56 en `Jornada.Api.Tests` |
| M9 | **Un permiso puede quedar `Validated`** (`CK_Request_StatusOfType`, en la migración) | 1 (`RN_182_…`) |

Ninguna mutación sobrevivió.

**Lo que quedaba para 4e-2** (las lecturas están en 4e-2a, §7; cancelar y revocar, en 4e-2b):

- `GET /me/requests` (`Request.View` del trabajador) y `GET /requests` (equipo, alcance de RH, tenant de ADM, nómina, auditoría y soporte de solo lectura), con filtros, cursor y la política `read` de 07 §1.7.
- `GET /requests/{requestId}` para los involucrados (UX-038).
- `POST /requests/{requestId}/cancel` (trabajador o RH, `SUPUESTO` 63) y `POST /requests/{requestId}/revoke` (RH), con `Idempotency-Key`, `If-Match`, el evento, la auditoría y TST-050.
- `openapi/v1.json` y el cliente de Orval.

El job de vencimiento llega con el primer subtipo que vence (BLK-F2-005). Los handlers ARCO ya existen: los escribió la parte 33i-1e-4 de BLK-F1-033 (§28 de su nota), antes que él.

**Sin acreditar:** RF-INC-012, RN-182 a RN-186 y TST-035 no se cierran aquí. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas se nombran por su regla (`RN_182_…`, `D14_…`, `SEC_005_…`, `SEC_002_…`), sin ids de CA.

**Base:** la rama salió de la de 4c-1 (#476, `8fe3dad7`). Antes de abrir este PR se le fusionó la cabeza de esa rama con los dos MINOR de la segunda revisión de #476 (`46553e05` y `c29e7311`, en `6fc3a403`). Cuando #476 se fusionó en `main` (`fb795935`), `main` se fusionó aquí (`afb524dc`) sin cambiar el árbol que se verificó.

## 7. API-Requests: las lecturas (parte 4e-2a)

Las tres lecturas comunes de API-Requests sobre `req.Request` y `req.RequestEvent` de 4e-1. El encargo pedía las cinco operaciones de 4e-2 juntas, con los dos MINOR de #477, pero pasaban de 1 500 líneas. Se corta donde el encargo lo prevé: **4e-2a son las lecturas**, y cancelar y revocar quedan para **4e-2b**. Nada escribe todavía una solicitud, así que las pruebas siembran las filas por SQL respetando sus `CHECK`.

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoints | `Requests/RequestEndpoints.cs`, en `RequestsModule.MapRequestsEndpoints` | `GET /api/v1/me/requests` (`Requests_ListMine`), `GET /api/v1/requests` (`Requests_List`) y `GET /api/v1/requests/{requestId}` (`Requests_Get`), con la etiqueta `API-Requests`. Los tres piden `Request.View` (`SUPUESTO` 73) y usan la política `read` de 07 §1.7. `x-roles` sale de la matriz: EMP, MGR, HR, ADM, PAY, AUD y SUP. `x-sec` es SEC-002, SEC-003, SEC-028 y SEC-029, y `x-rf` va vacío: RF-INC-012 se acredita en 4n. |
| Listas | `Requests/ListRequests.cs` | `type` y `status` son repetibles y llevan los valores exactos de 06 (otro caso o un número da 400). En `/requests`, `employeeId` fuera del alcance o que no existe da 404 (07 §2.3), y el UUID vacío da 400 (MINOR de la revisión de #479: antes daba 500); además, `from` y `to` (`AAAA-MM-DD`, incluidos) dejan las solicitudes cuyos días de efecto tocan el rango (`SUPUESTO` 74). El orden es la fecha de efecto más reciente primero y luego el id. El cursor es `NameCursor` con el primer día y el id de la última fila, atado a la lista y a sus filtros en forma canónica (`SUPUESTO` 75); el año 0 da 400. Una persona sin expediente recibe una lista vacía. |
| Resumen | `RequestSummary` | `id`, `type`, `employee` (`id` y `displayName`), `origin`, `status`, `effectiveFrom`, `effectiveTo`, `submittedAt`, `resolvedAt`, `expiresAt`, `currentLevel` y `etag`. No lleva motivo, nota ni carga (`SUPUESTO` 76). |
| Detalle | `Requests/GetRequest.cs` | Lo lee quien alcanza al trabajador con `Request.View` (`SUPUESTO` 77); fuera de ese alcance, de otro tenant o si no existe, 404 con el mismo cuerpo. Trae el resumen, `requestedBy` (el nombre de quien la presentó) y `timeline`: los eventos de `req.RequestEvent` por `RecordedAtUtc` e id, cada uno con `eventType`, `fromStatus`, `toStatus`, `level`, `recordedAt`, `actorKind`, `actor` y `onBehalfOf` (nombres) y `delegatedFrom` (`id` y `displayName` del jefe). Devuelve su `ETag`, que será el `If-Match` de 4e-2b. No trae el motivo, la ruta congelada, los pasos, el contexto del aprobador, la carga ni los textos (`SUPUESTO` 76, `PA-F2-004-24`). |
| Nombres | `RequestLists.NamesAsync`, `ITenantMembers.FindManyAsync` | Los trabajadores y el jefe que delegó, por `IOrganizationQueries.GetEmployeeDisplayNamesAsync` en llamadas de 200; las personas que actuaron, por su membresía. Es `null` para quien ya no está (`SUPUESTO` 78). |
| Contrato y cliente | `openapi/v1.json`, `packages/api-client` | Se regeneran (Orval: `hooks/api-requests`, `zod/api-requests` y siete modelos). |
| TST-050 | `Tst050/OperationFixtures.cs`, `Tst050Tests` | `Requests_ListMine` no tiene ids. `Requests_List` (`employeeId`) y `Requests_Get` (`requestId`) siembran un trabajador vigente y una vacación pendiente suya (`RequestRowAsync`). |
| MINOR 1 de #477 | `RequestChecks.ApproverRows`, migración `20261218141539_RequestEventApproverRows` | `CK_RequestEvent_Level` y `CK_RequestEvent_DelegatedFrom` admiten nivel y delegación solo en las filas de aprobador de la máquina, por el par `(EventType, FromStatus)`. Así un `Rejected` de RH desde `PendingValidation` (RN-185) ya no pasa con nivel ni con delegación. La migración es nueva (no se tocó la de 4e-1): borra y vuelve a crear los dos `CHECK`, y su `Down` deja los de 4e-1. Es compatible con N-1 porque el código de `main` no escribe `req.RequestEvent` (la tabla está vacía en todos los ambientes) y porque la regla nueva es la que la máquina ya cumplía. `check_expand_contract.py` revisa 1 migración: 0 hallazgos. |
| MINOR 2 de #477 | §6 y §16 | `RequestMachineTests` tiene 13 pruebas, no 12, y `Jornada.Modules.Requests.Tests` tenía 158 antes de 4e-1, no 159 (158 + 13 + 3 = 174). |

**Contra 07.** De las cinco operaciones de API-Requests, aquí están las tres de lectura. Las diferencias:

- La lista de 07 nombra "EMP / MGR, HR, ADM, PAY, AUD". `x-roles` agrega SUP, porque la matriz de 07 §2.3 le da R en API-Requests (`SUPUESTO` 73).
- "Involucrados" se lee como el alcance de `Request.View`, igual que el detalle de una corrección (19i-1) (`SUPUESTO` 77).
- El detalle de 07 trae "ruta congelada, pasos, contexto y línea de tiempo". Aquí solo hay línea de tiempo, porque la forma de la ruta es de 4i (`PA-F2-004-2`), ninguna solicitud abre pasos todavía y el contexto es de los subtipos (`PA-F2-004-24`).
- Los filtros son los de la fila más `limit` y `cursor` (07 §1.5). Los errores son los de 07 §1.3: 400 `ValidationFailed`, 404 `NotFound`, 403 sin `Request.View` y 429 por la política `read`.

No se cambió 07; las propuestas están en §17.

**Pruebas:**

- `tests/Jornada.Modules.Requests.Tests/Requests/RequestListsTests.cs` (4, sin SQL): los filtros con los valores exactos de 06, varios a la vez y sin repetir lo enviado en el mensaje; el rango (en orden, `AAAA-MM-DD` exacto, el año 0 da 400); la página de 1 a 200 y el cursor de la misma lista con los mismos filtros (en otro orden vale; otro estado, otro trabajador, otro `to` u otra lista dan 400, y también un cursor hecho a mano con el año 0); el resumen de una fila en el texto de 07, sin motivo, nota ni carga.
- `RequestChecksTests` (+1, 4 en total): `RN_185_…`: un `Rejected` es fila de aprobador desde `Pending` y de RH desde `PendingValidation`; solo la primera está en `ApproverRows`, y los dos `CHECK` nombran el par. `Jornada.Modules.Requests.Tests` pasa de 174 a 179.
- `tests/Jornada.IntegrationTests/RequestEndpointsTests.cs` (2, SQL Server en Testcontainers, tokens reales y roles de `org.RoleAssignment`):
  - `SEC_028_…`: el trabajador lista lo suyo en las dos listas y recibe 404 con otro trabajador; el jefe ve su equipo, y RH su centro de trabajo; quien no tiene `Request.View` recibe 403. El administrador ve todo el tenant y nunca la solicitud del tenant B (ni por su id). También cubre los filtros (tipo, estados, rango, trabajador), las páginas de uno con el cursor, y el 400 al cambiar los filtros, al llevar el cursor a la otra lista o con valores fuera de 06, un rango al revés, el año 0, el UUID vacío como `employeeId` o un límite de 201.
  - `SEC_003_…`: el detalle de una vacación que RH presentó por la trabajadora y aprobaron el jefe (nivel 1) y Luis por delegación del jefe (nivel 2). Trae el `ETag` igual al `etag`, no trae el motivo sembrado y muestra la línea de tiempo del evento más antiguo al más reciente, con nombres ("Rosa de RH" en nombre de "Ana"; "Luis", por delegación del jefe). El jefe y RH del centro lo ven; otro trabajador, RH de otro centro y un id que no existe reciben el mismo 404. Una solicitud sin eventos tiene la línea vacía.
- `RequestSchemaTests` (+2 casos en `D14_…`, ahora 26 rechazos): RH rechaza una incapacidad desde `PendingValidation` con nivel 1, o con delegación, y recibe 547.
- `Tst050Tests` (3 pruebas): la matriz de roles y el aislamiento llaman las tres operaciones nuevas; la lista de operaciones con ids suma `Requests_List` y `Requests_Get`.
- En verde antes de fusionar #478: `MigrationsModelTests`, `RlsCoverageTests`, `AppendOnlyTests`, `DatabasePermissionsTests`, `ApprovalInboxTests`, `ApprovalDecisionTests`, `ApprovalApplicationTests`, `ApprovalManagerChangeTests` y `ApprovalDelegationEndpointsTests`; `Jornada.Modules.Compliance.Tests` (503), `Jornada.ArchitectureTests` (241), `Jornada.Api.Tests` (313, con el gate de OpenAPI y el de D56, que entonces veía las dos tablas en `HandlerPending`) y `Jornada.Repo.Tests` (42); el cliente de la API (typecheck, lint y 61 pruebas) y el typecheck de la web. De esa misma corrida son las cifras de `Jornada.Modules.Requests.Tests` (de 174 a 179).
- Desde la fusión de #478 (`3b19b40c`), las dos tablas están `Handled` en el inventario de D56 (MINOR de la revisión de #479). En verde tras la fusión: `Jornada.Modules.Requests.Tests` (201, con los handlers ARCO de #478), `Jornada.Modules.Compliance.Tests` (503), `Jornada.Api.Tests` (313, con el gate de D56 sobre las dos tablas `Handled`), `Jornada.ArchitectureTests` (241) y 66 pruebas de integración en `RequestEndpointsTests`, `ArcoAccessExportTests`, `RequestSchemaTests`, `Tst050Tests`, `MigrationsModelTests` y `RlsCoverageTests`.

**Mutaciones manuales** (cada una aplicada, con su prueba en rojo, y revertida con `git checkout`):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | **La lista sin el filtro del alcance** (`workers.Contains`) | 1 (`SEC_028_…`: el jefe ve al otro trabajador) |
| M2 | **El detalle con el alcance de todo el tenant** (sin `query.Scope`) | 1 (`SEC_003_…`: otro trabajador lo ve) |
| M3 | **`employeeId` fuera del alcance** (sin `IncludesAsync`) | 1 (`SEC_028_…`: 200 en vez de 404) |
| M4 | **`GET /requests` con `Request.Manage`** (otro permiso) | 1 (`SEC_028_…`: el trabajador recibe 403) |
| M5 | **El cursor sin el estado en sus filtros** | 1 de `RequestListsTests` |
| M6 | **`IgnoreQueryFilters` en el detalle** (el filtro del tenant) | 1 de `Jornada.ArchitectureTests` (regla 11). `RequestEndpointsTests` sigue en verde porque RLS sigue cerrando el tenant B: es la defensa en profundidad de SEC-002 y SEC-003 |
| M7 | **El orden por fecha de efecto ascendente** | 1 (`SEC_028_…`) |
| M8 | **`from` por el primer día en vez de por los días de efecto** | 1 (`SEC_028_…`) |
| M9 | **La línea de tiempo del más reciente al más antiguo** | 1 (`SEC_003_…`) |
| M10 | **La migración del MINOR 1 sin cambios** (su `Up` igual a su `Down`) | 1 de `RequestSchemaTests` (`D14_…`) |

Ninguna mutación sobrevivió.

**Lo que queda para 4e-2b** (hecho en §8, salvo el aviso al aprobador, que pasa a 4n por `SUPUESTO` 84):

- `POST /requests/{requestId}/cancel`, con el trabajador según el estado y RH solo una pendiente (`SUPUESTO` 62 y 63, `PA-F2-004-20`), y `POST /requests/{requestId}/revoke` de RH con su motivo. Las dos llevan `Idempotency-Key`, `If-Match` (el `etag` del detalle; 428 sin él y 412 si cambió), el evento en `req.RequestEvent` con su actor y la proyección en `req.Request`, la auditoría (solo ids y códigos), el aviso al aprobador por el outbox, sin datos personales en el mensaje (RF-INC-012 CA2), y los casos de TST-050.
- El permiso de cada una (`PA-F2-004-25`), dónde vive el motivo de la revocación (`PA-F2-004-26`) y los hechos de la máquina: si ya empezó, contado desde el primer día de efecto en la zona del centro de trabajo del trabajador; y si se cancela sin aprobación, que en RN-108 lee `P.Vacation.auto_cancel_min_days_before`, un parámetro que hoy solo conoce el catálogo de Organization (`PA-F2-004-26`).
- El cliente regenerado y las mutaciones de `If-Match`, la transición inválida y el conflicto de interés.

**Sin acreditar:** RF-INC-012 y TST-035 no se cierran aquí. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas se nombran por su regla (`SEC_028_…`, `SEC_003_…`, `RN_185_…`), sin ids de CA.

**Base:** la rama sale de `main` en `78e27195` (#477). Va después del PR de BLK-F1-033 33i-1e-4 (#478: los handlers ARCO de `req.Request` y `req.RequestEvent`, D56), que se fusionó antes, como `3b19b40c`. Esta parte solo lee, así que D56 no exigía ese orden; 4e-2b, que escribe, sí. `main` se fusionó luego en esta rama, con un solo conflicto en esta nota: el `SUPUESTO` 72, que 33i-1e-4 actualiza, quedaba junto a los 73 a 78 de aquí, y se conservaron los dos. Después entró #480 (BLK-F0-003, `9b0a1a6f`), que se fusionó aquí sin conflictos: su prueba del UUID vacío en TST-050 recorre también las tres operaciones de esta parte, y pasa. Este PR no toca el inventario, sus pruebas ni `Requests/Retention`.

## 8. API-Requests: cancelar y revocar (parte 4e-2b)

Las dos operaciones que escriben de API-Requests, sobre `req.Request` y `req.RequestEvent` de 4e-1 y con la máquina común (`RequestMachine`). Es la primera parte que escribe `req.RequestEvent`, así que por D56 va después de los handlers ARCO de las dos tablas (#478) y de las lecturas (#479), que la rama ya trae. Ningún subtipo presenta todavía una solicitud, así que las pruebas siembran las filas por SQL respetando sus `CHECK`.

| Qué | Dónde | Cómo |
|---|---|---|
| Permisos | `Permissions.cs`, `PermissionMatrix.cs` (versión 11) | `Request.Cancel`: EMP (S) y HR (O); `Request.Revoke`: HR (O). Son las filas de `/cancel` ("EMP, HR") y `/revoke` ("HR") de 07, como `PunchReview.Reopen` en BLK-F1-018. ADM no tiene ninguno de los dos (`SUPUESTO` 79). `x-roles` sale de la matriz: EMP y HR en `/cancel`, HR en `/revoke`. `PermissionMatrixTranscriptionTests` agrega los dos a la fila de API-Requests (sus celdas no cambian) y los nombra en las celdas acotadas. |
| Endpoints | `Requests/RequestEndpoints.cs` | `POST /api/v1/requests/{requestId}/cancel` (`Requests_Cancel`, sin cuerpo) y `POST /api/v1/requests/{requestId}/revoke` (`Requests_Revoke`, cuerpo `{ "reasonCode": "…" }`). Las dos piden `Idempotency-Key` (428 sin ella; la misma llave repite la misma respuesta, 07 §1.4) e `If-Match` con el `etag` del detalle (428 sin él y 412 `ConcurrencyConflict` con otra versión, 07 §1.6). `x-sec` es SEC-002, SEC-003, SEC-028 y SEC-029, y `x-rf` va vacío. Responden 200 con la vista de la transición y su `ETag` (`SUPUESTO` 87). |
| Decisión | `Domain/Requests/RequestWithdrawals.cs` | `RequestWithdrawals.Decide` llama a `RequestMachine.Decide` con los hechos que calcula quien llama, y rechaza además la cancelación de una vacación o una licencia aprobadas (`SUPUESTO` 82). |
| Handler | `Requests/WithdrawRequest.cs` | Lee la solicitud; si no existe o el alcance del permiso del acto no alcanza a su trabajador, 404 (`SUPUESTO` 81). Calcula las partes (trabajador, solicitante y RH) y, solo al cancelar o revocar una aprobada, si ya empezó (`SUPUESTO` 83). Responde a cada rechazo de la máquina con su código de 07 §1.3; después compara `If-Match` con `RowVersion`. Escribe el evento y la proyección en una sola transacción, y la auditoría al final (`SUPUESTO` 85, 86 y 89). |
| Motivo | `RequestRevocationReasons` | Un catálogo cerrado (`OperationalNeed`, `WorkerRequest`, `ApprovedInError`, `Other`), con el nombre exacto; otro valor da 400 en `reasonCode`, y el mensaje nunca repite lo enviado. Se guarda como `{"reasonCode":"…"}` en `PayloadJson` del evento `Revoked`, sin texto libre (`SUPUESTO` 80). |
| Línea de tiempo y ARCO | `GetRequest.cs`, `Retention/RequestsAccess.cs` | El detalle agrega `reasonCode` a cada evento: solo tiene valor en un `Revoked` cuya carga es exactamente esa forma. El acceso ARCO entrega el campo `reasonCode` con la misma regla, y entonces `payloadWithheld` es falso. Cualquier otra carga sigue retenida con su marca, y una que no se lee como JSON estricto sigue haciendo fallar el acceso (`SUPUESTO` 88). |
| Contrato y cliente | `openapi/v1.json`, `packages/api-client` | Se regeneran con Orval: dos hooks y dos esquemas zod en `api-requests`, los modelos `RequestRevokeBody` y `RequestWithdrawalView`, y `reasonCode` en `RequestEventView`. |
| TST-050 | `Tst050/OperationFixtures.cs`, `Tst050Tests` | `Requests_Cancel` siembra una vacación pendiente con su `etag`. El aislamiento la llama como el trabajador (S, el primer rol de `x-roles`) sobre una solicitud suya (`SeedOwned`, `CallerIsAWorker`). `Requests_Revoke` siembra un permiso aprobado con su `etag`. Las dos repiten la llave para los mismos ids (`IfMatchSameKey`), así que la segunda credencial recibe la primera respuesta. La lista de operaciones con ids suma las dos. |

**Contra 07.** Están las dos operaciones restantes de API-Requests. Las diferencias:

- 07 no da el cuerpo de `/cancel` ni la respuesta de ninguna de las dos. `/cancel` no lleva cuerpo, y las dos responden la transición con su `etag` (`SUPUESTO` 87).
- 07 dice "con motivo" en `/revoke`. Aquí es un código de catálogo, sin texto libre (`SUPUESTO` 80, `PA-F2-004-26`).
- Los roles son los de las dos filas de 07, sin ADM, aunque la matriz de 07 §2.3 le da A en API-Requests (`SUPUESTO` 79, `PA-F2-004-25`).
- Los errores son los de 07 §1.3:
  - 400 `ValidationFailed` (el motivo);
  - 403 `Forbidden`, sin el permiso o cuando la máquina no da el acto a ninguna parte de la persona;
  - 403 `ConflictOfInterest` (RN-201);
  - 404 `NotFound`;
  - 409 `InvalidStateTransition` y `RequestAlreadyResolved`;
  - 412 `ConcurrencyConflict`;
  - 422 `IdempotencyKeyReused`;
  - 428 `IdempotencyKeyRequired` y `PreconditionRequired`.
- No hay aviso al aprobador (RF-INC-012 CA2; `SUPUESTO` 84).

No se cambió 07; las propuestas están en §17.

**Pruebas:**

- `tests/Jornada.Modules.Requests.Tests/Requests/RequestWithdrawalsTests.cs` (9, sin SQL):
  - el trabajador y RH cancelan una pendiente de cada tipo con ruta, y RH también la suya;
  - el trabajador cancela un permiso aprobado solo antes de que empiece, y RH nunca una aprobada (`Forbidden`);
  - una vacación o una licencia aprobadas dan `InvalidStateTransition`, aunque la máquina las admitiría, con aprobación o sin ella;
  - una solicitud cancelada, rechazada o vencida da `RequestAlreadyResolved`, igual que una extra aprobada (`SUPUESTO` 64) o una `CancellationRequested`; una contrapropuesta y una incapacidad dan `InvalidStateTransition`;
  - RH revoca un permiso aprobado antes de que empiece, pero no uno que ya empezó (RN-182), nunca el suyo (`ConflictOfInterest`), y no revoca una pendiente ni una vacación;
  - cada rechazo da su tipo y su código de 07 §1.3;
  - el validador pide un código del catálogo por su nombre exacto, sin repetir lo enviado, y la cancelación no lleva motivo;
  - el motivo se escribe con una sola propiedad y solo se lee de vuelta de un `Revoked` con exactamente esa forma (otro evento, otra propiedad, otro código, otro tipo de valor, un arreglo, una propiedad repetida o un JSON roto dan `null`);
  - el tipo y el estado de la fila se leen por su nombre exacto, y uno dañado falla.
- `RequestAccessTests` (+1 prueba y +6 casos): el campo nuevo `reasonCode` en la lista exacta de campos del evento. Un `Revoked` con exactamente `{"reasonCode":"OperationalNeed"}` entrega el código y no retiene la carga (RH sigue retenido). Cualquier otra forma, o la forma exacta en otro evento, queda retenida y sin código. Una propiedad repetida hace fallar el acceso. `Jornada.Modules.Requests.Tests` pasa de 201 a 217.
- `PermissionMatrixTranscriptionTests` (+2 casos): `Request.Cancel` es de "Employee HrGeneralist" y `Request.Revoke` de "HrGeneralist". `Jornada.SharedKernel.Tests` pasa de 423 a 425.
- `tests/Jornada.IntegrationTests/RequestEndpointsTests.cs` (+3, ahora 5; SQL Server en Testcontainers, tokens reales, roles de `org.RoleAssignment` y el reloj a las 09:00 del 1 de marzo de 2027 en la Ciudad de México):
  - `SEC_028_…_cancel_…`:
    - sin llave o sin `If-Match`, 428, y con otra versión, 412, sin que nada cambie;
    - el trabajador cancela su vacación pendiente: queda `Cancelled` con `ResolvedAtUtc` a la hora del reloj, `UpdatedByUserId` suyo y el nivel que tenía; el evento `Cancelled` es de `User`, con su usuario y sin carga, nivel, "en nombre de", delegación ni nota; el `ETag` es nuevo y se ve en la línea de tiempo;
    - la misma llave repite la respuesta (`Idempotent-Replayed: true`), y otra llave da 409 `RequestAlreadyResolved`;
    - RH del centro cancela una licencia pendiente y recibe 403 ante un permiso aprobado;
    - el trabajador cancela su permiso de mañana, pero no el de hoy, ni una vacación aprobada (409 `InvalidStateTransition`), ni uno rechazado (409 `RequestAlreadyResolved`);
    - el jefe y el administrador, sin `Request.Cancel`, reciben 403; otro trabajador, RH de otro centro, un id del tenant B y uno que no existe, 404;
    - la bitácora tiene una entrada por cancelación, con los ids, el tipo, el evento y el estado, sin motivo y sin nombres.
  - `SEC_028_HR_revokes_…`:
    - un texto libre, o ningún motivo, da 400 sin repetir lo enviado; sin llave o sin `If-Match`, 428; con otra versión, 412;
    - el trabajador y el jefe, sin `Request.Revoke`, reciben 403, y RH de otro centro 404;
    - RH revoca un permiso por horas de mañana: queda `Cancelled` con un evento `Revoked` cuya carga es exactamente `{"reasonCode":"OperationalNeed"}`; la trabajadora ve el código en su línea de tiempo; la misma llave repite la respuesta y otra revocación da 409 `RequestAlreadyResolved`;
    - el permiso de llegada tarde de hoy da 409 `InvalidStateTransition` y sigue `Approved` (RN-182: "antes de la fecha o con recálculo", `SUPUESTO` 83);
    - un permiso pendiente y una vacación aprobada dan 409;
    - RH que también es trabajador del tenant no revoca su propio permiso (403 `ConflictOfInterest`, RN-201), y sí cancela su propia solicitud pendiente;
    - la bitácora tiene la revocación con el código como motivo y la cancelación sin él.
  - `The_cursor_walks_…` (MINOR de la revisión de #479, sobre las lecturas de 4e-2a): cuatro solicitudes del mismo primer día, de dos trabajadores, entre una que empieza después y otra antes, con ids que .NET y SQL Server ordenan al revés. Con páginas de una y el cursor hasta el final salen todas, una sola vez, en el orden de `ORDER BY EffectiveFrom DESC, Id DESC` leído de SQL Server. Así corre contra SQL Server la rama del keyset de `ListRequests.cs` que desempata por `Id`, que el recorrido de `SEC_028_…` de las listas no alcanzaba porque sus solicitudes empiezan en días distintos.
  - `SEC_028_…` de las listas (los dos MINOR de la segunda revisión de #479, sobre 4e-2a): `?from=2027-03-10&to=2027-03-10` devuelve el permiso de llegada tarde que empieza justo ese día, porque `to` es inclusivo (`SUPUESTO` 74), y la última página de `?limit=2` trae `nextCursor` nulo, sin pedir una página vacía de más (07 §1.5).
- `ArcoAccessExportTests` (`ArcoAccessExportTests.Requests.cs`): `reasonCode` en la lista de campos de un evento, y nulo en el `LevelApproved` sembrado, cuya carga sigue retenida.
- `Tst050Tests` (4 pruebas, con la del UUID vacío que trajo #480): la matriz de roles, el aislamiento y el UUID vacío llaman las dos operaciones nuevas.
- En verde, además: `RequestSchemaTests`, `MigrationsModelTests`, `RlsCoverageTests`, `AppendOnlyTests`, `DatabasePermissionsTests`, `ApprovalInboxTests`, `ApprovalDecisionTests`, `ApprovalApplicationTests`, `ApprovalManagerChangeTests` y `ApprovalDelegationEndpointsTests`; `Jornada.Modules.Compliance.Tests` (503), `Jornada.ArchitectureTests` (241), `Jornada.Api.Tests` (313, con el gate de OpenAPI y el de D56), `Jornada.Repo.Tests` (42), `Jornada.Modules.Platform.Tests` (477) y `Jornada.Application.Tests` (97); el cliente de la API (typecheck, lint y 61 pruebas) y el typecheck de la web.

**Mutaciones manuales** (cada una aplicada, con su prueba en rojo, y revertida con `git checkout`):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | **Sin el alcance**: el handler no pregunta si el alcance del permiso del acto alcanza al trabajador de la solicitud | 3: los dos `SEC_028_…` de `RequestEndpointsTests` y `SEC_029_…` de `Tst050Tests` |
| M2 | **`/revoke` con `Request.Cancel`** en sus metadatos | 2: `SEC_028_HR_revokes_…` y `SEC_003_…` de `Tst050Tests` |
| M3 | **ADM con `Request.Revoke`** (A) en la matriz | 1 de `PermissionMatrixTranscriptionTests` (la celda acotada de `Request.Revoke`) |
| M4 | **Sin conflicto de interés**: al revocar, solo cuenta la parte de RH | 1 (`SEC_028_HR_revokes_…`) |
| M5 | **`If-Match` sin comparar** con `RowVersion` (solo se lee) | 2 (los dos `SEC_028_…`) |
| M6 | **La transición inválida**: la base deja cancelar una vacación o una licencia aprobadas cuando la máquina pide aprobación (`NotStartedWithApproval`) | 1 unitaria (`An_approved_vacation_or_leave_…`) y, corrida aparte, 1 de integración (`SEC_028_…_cancel_…`) |
| M7 | **`IgnoreQueryFilters`** al leer la solicitud (el filtro del tenant) | 1 de `Jornada.ArchitectureTests` (regla 11). Como en M6 de §7, RLS sigue cerrando el tenant B en la base |
| M8 | **El permiso empieza al día siguiente** de su primer día (`>` en vez de `>=`) | 2 (`SEC_028_…_cancel_…` y `SEC_028_HR_revokes_…`) |
| M9 | **El motivo se lee de una carga con más propiedades** (sin exigir una sola) | 2 unitarias: `The_reason_is_written_…` y un caso de `PRV_018_any_other_payload_…` |
| M10 | **Sin el desempate del cursor** de `GET /requests` (solo `EffectiveFrom < …`; código de 4e-2a) | 1 (`The_cursor_walks_…`: salen tres de seis). El `SEC_028_…` de las listas sigue en verde: es el hueco que señaló la revisión de #479 |
| M11 | **El desempate al revés** (`row.Id > after.Id`) | 1 (`The_cursor_walks_…`: salen tres de seis) |
| M12 | **`to` exclusivo** (`row.EffectiveFrom < last` en `ListRequests.cs`; código de 4e-2a) | 1 (`SEC_028_…` de las listas, en `from=to=2027-03-10`). Antes seguía en verde: es el primer hueco que señaló la segunda revisión de #479 |
| M13 | **Cursor en una página justa** (`page.Count >= size` en `PageAsync`; código de 4e-2a) | 2: `SEC_028_…` de las listas (`nextCursor` en la última página) y `The_cursor_walks_…`. Antes solo caía la segunda: es el otro hueco que señaló esa revisión |
| M14 | **Revocar sin guarda** (`RequestGuard.None` en la fila de RH, como en la primera versión) | 5: 4 unitarias (dos de `RequestMachineTests` con la tabla de 03 §10, `RN_182_…` y la de `RequestWithdrawalsTests`) y `SEC_028_HR_revokes_…` |
| M15 | **El handler solo pregunta si empezó al cancelar** (como en la primera versión) | 1 (`SEC_028_HR_revokes_…`: el permiso de hoy se revoca) |

Ninguna mutación sobrevivió.

**Sin acreditar:** RF-INC-012 y TST-035 no se cierran aquí, porque falta el aviso al aprobador de RF-INC-012 CA2 (`SUPUESTO` 84). Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas se nombran por su regla (`SEC_028_…`, `PRV_018_…`), sin ids de CA.

**Base:** la rama sale de 4e-2a (#479) en `91a1c7fd`, que ya trae fusionado #478 (BLK-F1-033 33i-1e-4: los handlers ARCO de `req.Request` y `req.RequestEvent`). Por D56 este PR, que escribe `req.RequestEvent`, se fusiona después de los dos. Luego se fusionaron aquí la cabeza de #479 (`d98fdbb2`, que trae #480, BLK-F0-003) sin conflictos y `main` tras #479 (`93b75a4a`). En esta última, el árbol de `main` era idéntico al de `d98fdbb2`; los choques del _squash_ se resolvieron con el lado de esta rama, y el árbol no cambió. El tamaño se mide contra `93b75a4a`.

## 9. Reasignar un paso (parte 4d-2)

La reasignación manual de A-4 y RN-205: RH de su alcance o un administrador pasa un paso pendiente a RH del alcance o a un usuario de la empresa que decide aprobaciones de ese trabajador, con un código de motivo. Usa la misma mecánica que el cambio de jefe de 4d-1 (§4): el paso viejo queda `Superseded`, nadie lo decide (D14), y uno nuevo del mismo nivel espera al nuevo aprobador con el mismo vencimiento. También cierra lo que 19h no hacía: el paso de un usuario nombrado (`SpecificUser`) aparece en su bandeja y ese usuario lo decide.

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Approvals/ApprovalEndpoints.cs` | `POST /api/v1/approvals/{stepId}/reassign` (`Approvals_Reassign`) con `Approval.Reassign`. La matriz ya lo tenía (HR con alcance O y ADM con alcance A), así que `x-roles` es `HR, ADM`, como la fila de 07, y no cambia la matriz. Pide `Idempotency-Key`: sin ella da 428, y la misma llave repite la respuesta con `Idempotent-Replayed: true`. `If-Match` es opcional, como en la decisión. `x-sec` es SEC-002, SEC-003, SEC-028 y SEC-029; `x-rf` va vacío. Responde 200 con el paso nuevo y su `ETag` (`SUPUESTO` 47). |
| Núcleo | `Domain/Approvals/ApprovalReassignments.cs` | `ApprovalReassignments.Check` es una función pura. Recibe el estado del paso, a quién espera, el destino, el conflicto del sujeto, quién reasigna y si el destino decide. Rechaza en este orden: quién reasigna está en conflicto, el paso ya no está pendiente (`ApprovalChain.Allows` hacia `Superseded` por el sistema), el destino está en conflicto, es el mismo aprobador, o es un usuario que no decide. Un destino que no sea RH del alcance o un usuario, o que venga con delegación, es un error de programación. `ApprovalReassignmentReasons` es el catálogo cerrado del motivo. |
| Handler | `Approvals/ReassignApproval.cs` | Valida el cuerpo (400) y lee el paso: si no existe o el alcance de `Approval.Reassign` no llega a su trabajador, 404. Después resuelve el destino. Un usuario que no es miembro activo del tenant da 404; si lo es, se revisa si tiene `Approval.Decide` con un alcance que llegue al trabajador del paso (SEC-028), con el alcance de jefe de la empresa (`IManagerReachPolicy`). Luego toma el candado del sujeto (`RequestsLocks`, como 4d-1), vuelve a leer el paso, aplica `Check` y compara `If-Match`. Reemplaza el paso con `PendingStepReplacement` y deja la auditoría al final (`SUPUESTO` 91 a 95). |
| Reemplazo compartido | `Approvals/ManagerChange.cs` (`PendingStepReplacement`) | El `SupersedeAsync` privado de 4d-1 pasa a ser un helper que también usa la reasignación. Recibe quien actúa: `null` para el sistema, que deja las columnas como 4d-1, o la persona, que queda en `UpdatedByUserId` del viejo y en `CreatedByUserId` del nuevo. Un `SpecificUser` guarda su usuario y, si lo tiene, su expediente. |
| Bandeja | `Approvals/ApprovalInbox.cs` | Suma los pasos `SpecificUser` cuyo `AssigneeUserId` es la persona, por asignación, como los pasos de un delegado; su alcance se revisó al reasignar (`SUPUESTO` 92 y 93). Ya no termina vacía cuando la persona no es jefe ni RH: un usuario nombrado no necesita ninguno de los dos. |
| Decisión | `Approvals/DecideApproval.cs` | `ReachesAsync` admite al usuario de un paso `SpecificUser` antes de mirar el equipo y las unidades. El conflicto (403 si es el trabajador) y el resto de la decisión no cambian. |
| Contrato y cliente | `openapi/v1.json`, `packages/api-client` | Se regeneran con Orval: un hook y un esquema zod en `api-approvals`, y los modelos `ApprovalReassignRequest` (`userId` opcional) y `ApprovalReassignmentView`. |
| TST-050 | `Tst050/OperationFixtures.cs`, `Tst050Tests` | `Approvals_Reassign` siembra el paso de RH de `Approvals_Approve` y un miembro del tenant con `TenantAdmin` (`userId`, un id del cuerpo), y repite la llave para los mismos ids (`SameKey`). La lista de operaciones con ids suma la nueva. En la prueba mixta, el paso propio ya reemplazado con el `userId` del tenant B da 404, porque el destino se resuelve antes que el estado (`SUPUESTO` 91). |

**Contra 07.** La fila es "Reasignar a otro aprobador con motivo | HR, ADM | K | A-4, RN-205", y la operación la cumple. Lo que 07 no dice:

- 07 no da el cuerpo, la respuesta ni los errores (`SUPUESTO` 47, `PA-F2-004-15`).
- El motivo es un código de catálogo, sin texto libre (la opción (b) de `PA-F2-004-15`). Se guarda en el `Reason` de la auditoría, así que no hay migración ni cambio en el inventario de D56.
- Los errores son los de 07 §1.3:
  - 400 `ValidationFailed`;
  - 403 `Forbidden` sin el permiso, y `ConflictOfInterest` (RN-201);
  - 404 `NotFound`;
  - 409 `InvalidStateTransition`;
  - 412 `ConcurrencyConflict`;
  - 422 `IdempotencyKeyReused`;
  - 428 `IdempotencyKeyRequired`.
- No hay aviso al nuevo aprobador ni al anterior: llega con `ApprovalStepOpenedV1` en 4i (`SUPUESTO` 42).

No se cambió 07; las propuestas están en §17.

**Pruebas:**

- `tests/Jornada.Modules.Requests.Tests/Approvals/ApprovalReassignmentsTests.cs` (11, sin SQL):
  - RH pasa un paso pendiente a RH o a un usuario que decide, también uno delegado de vuelta a su delegante, y a un usuario sin expediente;
  - RN-201: nadie reasigna un paso sobre sí mismo ni uno que pidió, ni lo pasa al trabajador o al solicitante, por usuario o por expediente;
  - D14: solo un paso pendiente se reasigna, para todos los demás estados, y solo el sistema reemplaza, nunca aprueba ni rechaza;
  - se rechaza el aprobador al que ya espera: RH a RH, el jefe por su nombre, el delegado de un paso delegado, el mismo usuario;
  - un usuario que no decide da `TargetMayNotDecide`, y RH del alcance siempre decide;
  - los rechazos van en su orden;
  - un destino que no es RH ni un usuario, o que viene con delegación, lanza;
  - cada rechazo da su código de 07 §1.3;
  - el catálogo se compara por el nombre exacto;
  - el validador revisa el cuerpo, sin repetir lo enviado.

  `Jornada.Modules.Requests.Tests` pasa de 217 a 228.
- `tests/Jornada.IntegrationTests/ApprovalReassignTests.cs` (4, sobre SQL Server en Testcontainers, con tokens reales y roles de `org.RoleAssignment`):
  - `RN_205_HR_gives_the_step_…_and_decides_it`:
    - RH del centro pasa a RH del alcance el paso del jefe de una corrección, con el `etag` de la bandeja.
    - El viejo queda `Superseded` con `UpdatedByUserId` de RH y sin decisión. El nuevo es `HrOfScope` con `CreatedByUserId` de RH y conserva sujeto, nivel, vencimiento, nivel de escalamiento y tarjeta. La respuesta es exacta y el `ETag` es la versión del nuevo.
    - La misma llave repite la respuesta (`Idempotent-Replayed: true`) y no crea otra fila.
    - No se publica ningún evento y la corrección sigue `PendingApproval`. El jefe ya no lo ve (404 al decidirlo) y RH sí.
    - Hay una entrada `ApprovalStepReassigned` de RH, con el alcance exacto, los cuatro cambios y `ApproverUnavailable` en `Reason`.
    - Después, un administrador devuelve el paso, sin `If-Match`, al jefe por su nombre, porque su equipo llega al trabajador: queda `SpecificUser` con su usuario y su expediente. El jefe, que tras la primera reasignación ya no lo veía ni lo decidía, ahora lo tiene en su bandeja como suyo y lo aprueba con su `etag`; sin la cláusula de `SpecificUser`, la bandeja y la decisión del jefe solo miran sus pasos de `DirectManager`. `ApprovalDecidedV1` sale con su usuario, y la segunda entrada lleva `WrongApprover`.
  - `RN_201_…`: RH que también es trabajador no reasigna un paso suyo, ni a un colega. Otra persona de RH no se lo pasa al trabajador, aunque decide como RH. Las dos llamadas dan 403 `ConflictOfInterest`, sin cambios ni auditoría.
  - `RN_205_a_step_that_no_longer_waits_…`:
    - 400 en cada campo del cuerpo, también con un miembro desconocido, y 428 sin llave;
    - 409 de RH a RH;
    - 404 para un usuario que no existe y para uno solo del tenant B;
    - 409 para otro trabajador, para un miembro sin roles y para RH de otro centro, que decide aprobaciones pero no de este trabajador (SEC-028);
    - 412 con otra versión;
    - después de una reasignación, 409 en el paso reemplazado, en el nuevo hacia el mismo usuario, y en uno aprobado y uno cancelado, que siguen igual. Hay una sola entrada de auditoría.
  - `SEC_028_…`: RH de otro centro, un paso que no existe y un paso del tenant B sobre el mismo trabajador dan 404, también para el administrador, y el paso del tenant B no cambia. El jefe y el trabajador, sin `Approval.Reassign`, reciben 403. El administrador sí reasigna (A).
- `Tst050Tests` (4 pruebas): la matriz de roles, el aislamiento y el UUID vacío llaman la operación nueva.
- `tests/Jornada.IntegrationTests/RequestEndpointsTests.cs` (de 5 a 7): las dos pruebas que pidieron los MINOR de la revisión de #482 (4e-2b, §8), sobre su código, que esta parte no cambia:
  - `A_permission_starts_on_its_first_day_in_the_zone_of_the_work_site_in_force_or_in_the_reference_zone_without_one_never_in_UTC`: a las 01:00 UTC del 2 de marzo, un trabajador sin centro vigente (contratado el 5) todavía cancela su permiso aprobado del 2, porque en la zona de referencia es el 1, y no el del 1. A las 07:00 UTC, uno de un centro de Tijuana (UTC−8 hasta su horario de verano) cancela el del 2, que en Ciudad de México y en UTC ya empezó, y no el del 1 (`SUPUESTO` 83).
  - `A_cancellation_that_another_change_of_the_request_overtakes_after_its_If_Match_answers_412_and_writes_nothing`: otra transacción cambia la fila de la solicitud sin confirmar; la cancelación lee la versión anterior (con `READ_COMMITTED_SNAPSHOT`, como Azure SQL), pasa `If-Match` y espera para escribir. La prueba confirma la otra transacción cuando ve a la API bloqueada por ella (`sys.dm_exec_requests`). La cancelación da 412 `ConcurrencyConflict`, sin evento ni entrada de auditoría, y vuelve a leer y cancela (`SUPUESTO` 86). Sin la versión por fila, la lectura esperaría y el 412 vendría de `If-Match`, no de la carrera.
- También en verde, sin cambios en sus pruebas:
  - `ApprovalInboxTests` (5), `ApprovalDecisionTests` (4), `ApprovalManagerChangeTests` (2; sus helpers de pasos pasan a `internal` para reusarlos) y `ApprovalDelegationEndpointsTests` (6);
  - `Jornada.Api.Tests` (313, con el gate de OpenAPI y el de D56) y `Jornada.ArchitectureTests` (241);
  - el cliente de la API (typecheck, lint y 61 pruebas) y el typecheck de la web.

**Mutaciones manuales.** Cada una se aplicó, dejó al menos una prueba en rojo y se revirtió con `git checkout`:

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | **Sin alcance**: el handler no pregunta si el alcance de `Approval.Reassign` llega al trabajador | 1 (`SEC_028_…`) |
| M2 | **Sin conflicto de interés**: ni para quien reasigna ni para el destino | 3 unitarias (las dos `RN_201_…` y la del orden) y 1 de integración (`RN_201_…`) |
| M3 | **Paso no pendiente aceptado** | 2 unitarias (`D14_…` y la del orden) y 1 de integración (`RN_205_a_step_that_no_longer_waits_…`) |
| M4 | **Reasignar decide**: el paso viejo queda `Approved` por quien reasigna | 1 (`RN_205_HR_gives_the_step_…`) |
| M5 | **El `SpecificUser` fuera de la bandeja** | 1 (`RN_205_HR_gives_the_step_…`); `ApprovalInboxTests` sigue en verde |
| M6 | **El `SpecificUser` no decide su paso** | 1 (`RN_205_HR_gives_the_step_…`) |
| M7 | **El destino no necesita `Approval.Decide`** | 1 (`RN_205_a_step_that_no_longer_waits_…`) |
| M8 | **El destino no necesita ser miembro activo** (un usuario desconocido o del tenant B llega a la revisión del permiso) | 1 de `ApprovalReassignTests` y `SEC_003_…` de `Tst050Tests` (la prueba mixta) |
| M9 | **`If-Match` sin comparar** | 1 (`RN_205_a_step_that_no_longer_waits_…`) |
| M10 | **El motivo fuera de la bitácora** (`Reason` nulo) | 1 (`RN_205_HR_gives_the_step_…`) |
| M11 | **El mismo aprobador aceptado** | 2 unitarias y 1 de integración (`RN_205_a_step_that_no_longer_waits_…`) |
| M12 | **Motivo libre**: cualquier texto pasa como código | 2 unitarias (catálogo y validador) y 1 de integración (`RN_205_a_step_that_no_longer_waits_…`) |
| M13 | **El alcance del destino no se revisa**: basta `Approval.Decide` en cualquier alcance, y RH de otro centro recibe el paso | 1 (`RN_205_a_step_that_no_longer_waits_…`) |
| M14 | De 4e-2b: **sin centro vigente, el día se toma en UTC** (`now.InUtc()` en lugar de la zona de referencia) | 1 (`A_permission_starts_…`) |
| M15 | De 4e-2b: **el centro vigente se ignora** (siempre la zona de referencia) | 1 (`A_permission_starts_…`) |
| M16 | De 4e-2b: **sin `catch` de `DbUpdateConcurrencyException`** (la carrera da 500) | 1 (`A_cancellation_that_another_change_…`) |

Ninguna mutación sobrevivió.

**Inventario D56:** no hay tabla, columna ni dato personal nuevo. Los pasos nuevos son filas de `req.ApprovalStep`, que el inventario ya tiene, y el motivo es un código en el `Reason` de la auditoría.

**Sin acreditar:** RN-205, A-4 y TST-035 (CP-35) no se cierran. Faltan el aviso (4i), la ruta multinivel (4i) y la reasignación en la web (4f). Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas se nombran por su regla (`RN_205_…`, `RN_201_…`, `SEC_028_…`, `D14_…`), sin ids de CA.

**Base:** la rama salió de 4e-2b en `0d3b1092` (§8), que va antes por D56 y por la matriz. 4e-2b es la primera parte que escribe `req.RequestEvent`, después de sus handlers ARCO, y sube la versión de la matriz. Esta parte agrega una operación a la lista de TST-050 que 4e-2b también toca. Después se fusionó la cabeza de #482 (`dafaad92`, con la corrección del MAJOR de RN-182) y, al fusionarse #482, `main`.

## 10. Delegaciones en la web (parte 4g)

La pestaña "Delegaciones" de UX-094 (RN-202, RF-ADM-010) sobre la API de 4c-1 (§5). Se parte en dos PR por tamaño (§1): **4g-1** (#484) trae la pestaña, la lista y el término anticipado; **4g-2**, el alta (al final de esta sección). Las dos solo cambian la web y sus textos: ni la API, ni `openapi/v1.json`, ni el cliente, ni la base.

| Qué | Dónde | Cómo |
|---|---|---|
| Ruta y pestaña | `apps/web/src/app/App.tsx`, `pages/structure/StructureTabs.tsx` | `configuracion/estructura/delegaciones` con `RequirePermission` de `Approval.Decide`, el permiso de las tres operaciones (`SUPUESTO` 50). La pestaña sale para quien lo tiene sobre otros (`useHoldsOverOthers`), como "Jefes" con `Organization.Manage`. Las cuatro pestañas pasan a otro renglón en una ventana angosta en vez de mover la página de lado (09 §8.5, WCAG 1.4.10). La API decide de todos modos (`SUPUESTO` 99). |
| Lista | `pages/structure/delegation.ts` (`useAllDelegations`, `delegationPhase`), `DelegationsPage.tsx` | Lee todas las páginas de `GET /approval-delegations` (200 por página, con `usePages`) y muestra las programadas y las vigentes. Una casilla agrega las concluidas y las terminadas (`SUPUESTO` 98). Cada fila dice quién delega y quién aprueba en su lugar ("Sin nombre" si la API no da nombre), "Del … al …" con las fechas locales tal como llegan, los tipos en palabras (`SUPUESTO` 96), si pasan las pendientes y el estado (`SUPUESTO` 97). |
| Término | `DelegationsPage.tsx` | "Terminar", en cada fila abierta, abre la confirmación (09 §2.5). `POST /approval-delegations/{id}/end` lleva `If-Match` con el `etag` de la lista e `Idempotency-Key` por delegación y `etag` (`useIdempotencyKey`). Lo que hace con cada respuesta está en `SUPUESTO` 100. |
| Foco y anuncios | `DelegationsPage.tsx` | El resultado se dice en una región `status` que recibe el foco; un rechazo, en una `alert` (`SUPUESTO` 101). |
| Textos | `packages/i18n/src/es-MX.ts` | `page.structure.tabs.delegations` y `page.structure.delegations`: la lista, las cuatro fases, los doce tipos, la sesión y el término. Los del alta llegan con 4g-2. |

**Contra 07 y 09.** La pestaña usa las dos operaciones de 4c-1 que le tocan, tal como están. Lo que no dicen:

- La lista no tiene filtros ni orden por estado: la web lee todas las páginas y filtra (`SUPUESTO` 98, `PA-F2-004-16`).
- Ninguna de las tres operaciones lleva `x-reauth`: un 401 es una sesión terminada, y la página ofrece volver a entrar (`SUPUESTO` 100).
- UX-094 vive en Configuración > Estructura, cuyo menú pide `Organization.Manage`: un jefe llega a la pestaña solo por su dirección (`PA-F2-004-31`).
- 4c-2 todavía no está en `main`: la página avisa que las delegaciones aún no se aplican (`SUPUESTO` 102, `PA-F2-004-33`).

No se cambiaron 07 ni 09; las propuestas están en §17.

**Pruebas:** `apps/web/src/pages/structure/Delegations.test.tsx` (17). Montan la app con su router y su cliente de consultas contra un `fetch` falso de la API, que pagina con un cursor y termina una delegación solo con el `etag` vigente:

- la lista:
  - lee las cinco páginas (de una en una) y muestra la programada y las dos vigentes, también la que empieza hoy y la que termina hoy, con sus celdas exactas: los tipos en el orden de `RouteSubjectKind` y uno desconocido por su nombre al final, "Sin nombre", "También las pendientes" o "Solo las nuevas", y "Terminar";
  - con la casilla, la concluida y la terminada, sin "Terminar";
  - las dos listas vacías;
- la pestaña y la ruta:
  - para RH, la pestaña está marcada como actual;
  - un jefe sin `Organization.View` lee la lista;
  - quien solo lee la estructura no ve la pestaña y, en la dirección, recibe "Sin acceso" sin que se pida la lista;
  - la lista con 401 pide volver a entrar, y con error, "Reintentar" la vuelve a leer con el foco en el título de la sección;
- el término:
  - confirma, manda `If-Match` y una llave UUID, dice el resultado con el foco en él y vuelve a leer la lista;
  - "Cancelar" no manda nada y devuelve el foco a su botón;
  - tras una respuesta perdida o un 409 `Conflict` con `Retry-After`, "Intentar de nuevo" manda la misma llave y el mismo `If-Match` con el foco en el resultado, y el término siguiente usa otra llave;
  - 412, 409 `InvalidStateTransition`, 404, 403 y 422 dicen su motivo (el último con el código de soporte), no ofrecen reintento, vuelven a leer la lista solo los tres primeros, y el intento siguiente, con el mismo cuerpo, usa otra llave;
  - un 409 `Conflict` sin `Retry-After` dice que ya se había terminado y vuelve a leer la lista;
  - un 401 pide volver a entrar, sin reintento.

También en verde, sin cambios: las demás pruebas de la web (typecheck, lint y la suite completa) y las de `@jornada/i18n`, que revisan las palabras prohibidas en los textos.

**Mutaciones manuales.** Cada una se aplicó, dejó al menos una prueba en rojo y se revirtió con `git checkout`:

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | **Todo abierto**: `isOpen` es verdadero para cualquier fase | 2 (`shows the open delegations…` y `ends it after the confirmation…`) |
| M2 | **Una que empieza hoy es programada** (`>=` en vez de `>`) | 1 (`shows the open delegations…`) |
| M3 | **Una que termina hoy está concluida** (`<=` en vez de `<`) | 1 (`shows the open delegations…`) |
| M4 | **Sin `If-Match`** | 3 (`ends it after the confirmation…` y las dos `sends it again with the same key…`) |
| M5 | **La llave sigue después de un rechazo** | 5 (las cinco `says why a … did not end it…`) |
| M6 | **Sin reintento** para una respuesta perdida o en curso | 2 (`sends it again with the same key…`) |
| M7 | **Llave nueva en cualquier error**, también perdida o en curso | 2 (`sends it again with the same key…`) |
| M8 | **La lista no se vuelve a leer** tras 412, 409 o 404 | 3 (`says why a 412/409/404…`) |
| M9 | **La lista se vuelve a leer siempre**, también tras 403 y 422 | 2 (`says why a 403/422…`) |
| M10 | **Sin "ya se había terminado"**: el 409 `Conflict` sin `Retry-After` cae en "No se pudo terminar" | 1 (`says it had ended already…`) |
| M11 | **Sin "sigue en curso"**: el 409 con `Retry-After` cae en "No se pudo terminar" | 1 (`sends it again … still running…`) |
| M12 | **El 401 del término como un rechazo más** | 1 (`asks to sign in again when the session ended…`) |
| M13 | **"Intentar de nuevo" no mueve el foco** antes de irse | 2 (`sends it again with the same key…`) |
| M14 | **"Cancelar" también lleva el foco al resultado** | 1 (`ends nothing when the confirmation is cancelled…`) |
| M15 | **Sin foco en el resultado** tras una respuesta | 6 (`ends it after the confirmation…` y las cinco `says why a …`) |
| M16 | **"Reintentar" de la lista no mueve el foco** | 1 (`reads the list again from its error…`) |
| M17 | **La pestaña para todos** | 1 (`is neither a section nor a page…`) |
| M18 | **La ruta con `Organization.View`** en vez de `Approval.Decide` | 2 (`shows the open delegations…`, con el jefe, y `is neither a section nor a page…`) |
| M19 | **Los tipos en el orden en que llegan** | 1 (`shows the open delegations…`) |
| M20 | **Sin "Sin nombre"** | 3 (`shows the open delegations…` y las dos `sends it again with the same key…`) |
| M21 | **La lista no se vuelve a leer tras terminar** | 1 (`ends it after the confirmation…`) |
| M22 | **Sin código de soporte** en "No se pudo terminar" | 1 (`says why a 422…`) |
| M23 | **La casilla no muestra las demás** | 1 (`shows the open delegations…`) |
| M24 | **El 401 de la lista como un error más** | 1 (`asks to sign in again when the session of the list ended`) |

Ninguna mutación sobrevivió.

**De la revisión de #483 (4d-2).** Su MINOR pedía la prueba de la carrera entre una decisión y una reasignación (`SUPUESTO` 95): la decisión no toma el candado del sujeto, así que solo las separan el `RowVersion` del paso y el `catch` de `DbUpdateConcurrencyException` en `ReassignApprovalHandler`. La trae esta parte, porque 4d-2 ya estaba fusionado, en `ApprovalReassignTests.RN_203_a_decision_that_lands_while_a_reassignment_waits_to_save_wins_…`:

- La base usa `READ_COMMITTED_SNAPSHOT`, como Azure SQL.
- Una transacción abierta aprueba el paso.
- La reasignación, con el `etag` vigente, lee la versión pendiente, pasa sus revisiones y `If-Match`, y espera a reemplazarlo (`WaitUntilBlockedAsync`, que ahora comparte `RequestEndpointsTests`).
- Al confirmarse la decisión, responde 409 `InvalidStateTransition`. Queda un solo paso, `Approved` por quien decidió, sin paso nuevo y sin `ApprovalStepReassigned` en la bitácora.

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M25 | De 4d-2: el `catch` no atrapa `DbUpdateConcurrencyException` | 1 (`RN_203_a_decision_that_lands_…`: 500 en vez de 409) |
| M26 | De 4d-2: `SupersedeAsync` reemplaza el paso con `ExecuteUpdate` sin `RowVersion` | 1 (`RN_203_a_decision_that_lands_…`: 200, y el paso aprobado queda `Superseded` con uno nuevo `Pending`) |

**Sin acreditar:** RF-ADM-010 se acredita en 4n (§1): faltan el alta en la web (4g-2), la aplicación de la delegación y su aviso (4c-2). Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas no llevan ids de CA.

### El alta (4g-2)

Una página para registrar una delegación (RN-202, RF-ADM-010) con `POST /approval-delegations` de 4c-1 (§5), y "Nueva delegación" en la pestaña. Solo cambian la web, sus textos, sus pruebas y el recorrido E2E: ni la API, ni `openapi/v1.json`, ni el cliente, ni la base.

| Qué | Dónde | Cómo |
|---|---|---|
| Ruta y botón | `apps/web/src/app/App.tsx`, `pages/structure/DelegationsPage.tsx` | `configuracion/estructura/delegaciones/nueva` con `RequireAll` de `Approval.Decide` y `Organization.Manage`, porque buscar personas pide el segundo (`PA-F2-004-32`, opción (a)). "Nueva delegación" sale junto al título de la lista para quien tiene `Organization.Manage` sobre otros. La API decide de todos modos (`SUPUESTO` 118). |
| Campos | `pages/structure/NewDelegationPage.tsx` | De quién son las aprobaciones ("Las mías" o "Las de un jefe de mi alcance", con su búsqueda), quién aprueba en su lugar (búsqueda), primer y último día, los doce tipos y "Pasarle también las pendientes". Las dos búsquedas son `WorkerSearch` (`GET /employees`). Los valores de inicio y el cuerpo están en `SUPUESTO` 119. |
| Validación | `NewDelegationPage.tsx` | Repite la de la API y nada más: los campos obligatorios, otra persona como delegado, el último día no antes del primero y al menos un tipo. "Hoy o después" lo decide la API (`SUPUESTO` 120). Cada error va bajo su campo y en el resumen, con el foco en el primero. |
| Respuestas y llave | `NewDelegationPage.tsx`, con `app/idempotency.ts` sin cambios | Una `Idempotency-Key` por cuerpo, como el término de 4g-1. Lo que hace con cada respuesta está en `SUPUESTO` 121. |
| Foco y anuncios | `NewDelegationPage.tsx`, `DelegationsPage.tsx`, `delegation.ts` | El alta vuelve a la lista con su resultado en el estado de la navegación, y la lista lo dice en su región `status`, que recibe el foco. Un rechazo se dice en una `alert` junto al resultado del formulario (`SUPUESTO` 122). |
| Textos | `packages/i18n/src/es-MX.ts` | En `page.structure.delegations`: `add`, `created`, `createdBefore`, `resultLabel` y `form` (los campos, sus ayudas y errores, el envío y los rechazos). Sale `end.resultLabel`: la región de la lista ahora se llama "Resultado del último cambio". |
| E2E | `tests/e2e/specs/web-admin.spec.ts` | Después de Estructura > Jefes, axe (TST-111) revisa la lista de delegaciones, el formulario vacío, con sus errores y lleno, y la lista con la delegación registrada. |

**Contra 07 y 09.** El alta usa `POST /approval-delegations` tal como está. Lo que no dicen o no cuadra:

- 07 no da una búsqueda de las personas que deciden. La web usa `GET /employees`, que pide `Organization.Manage`, así que un jefe que no es de RH no registra desde la web (`PA-F2-004-32`).
- La API acepta como delegado cualquier expediente del tenant, pero la búsqueda solo da los del alcance de quien registra (`SUPUESTO` 119).
- 09 §2.5 pide conservar el borrador cuando la sesión vence, y el alta no lo guarda (`SUPUESTO` 123, `PA-F2-004-41`).
- UX-094 no lista los campos del alta: la página sigue el cuerpo de 07 (`SUPUESTO` 119).

No se cambiaron 07 ni 09; las propuestas están en §17.

**Pruebas de 4g-2:** `apps/web/src/pages/structure/NewDelegation.test.tsx` (19). Usan un `fetch` falso de la API como el de 4g-1, que además busca personas y registra una delegación. Una respuesta se puede perder o quedar en espera:

- el formulario:
  - RH lo abre desde la lista, con el primer día en hoy;
  - un jefe sin `Organization.Manage` no ve el botón y, en la dirección, recibe "Sin acceso" sin que se pida nada;
  - vacío, dice "Revisa 4 campos:", pone cada error bajo su campo con el foco en el primero, y no manda nada;
  - el jefe como su propio delegado y un último día antes del primero dan "Revisa 2 campos:";
- el alta:
  - las propias mandan el cuerpo exacto, con `delegatorEmployeeId` nulo, los tipos en el orden de `RouteSubjectKind` y una llave UUID, y vuelven a la lista, que lo dice con el foco;
  - las de un jefe del alcance mandan su id;
  - el jefe elegido antes de pasar a "Las mías" se olvida: al volver, la búsqueda está vacía, el resumen dice "Revisa 1 campo:" y no se manda nada (revisión de #489);
  - un 400 pone cada error en su campo, con el foco en el primero de la página, y el intento siguiente usa otra llave;
  - el error del expediente propio va en "¿De quién son las aprobaciones?";
  - el traslape, la falta de relación laboral, 404, 403 y 422 dicen su motivo (el último con el código de soporte) con el foco en el resultado, no ofrecen reintento, y el intento siguiente usa otra llave;
  - tras una respuesta perdida, un 500 o un 409 `Conflict` con `Retry-After`, "Intentar de nuevo" manda el mismo cuerpo con la misma llave. Mientras se manda, el resultado tiene el foco, dice "Registrando la delegación…" y ya no hay `alert`;
  - un 409 `Conflict` sin `Retry-After` vuelve a la lista, que dice que ya se había registrado;
  - un 401 pide volver a entrar, sin reintento.

`Delegations.test.tsx` sigue con 17: solo cambia el nombre de la región del resultado. El recorrido E2E registra una delegación de "Viaje o comisión" de mañana a pasado mañana, que no toca los pasos siguientes.

También en verde, sin cambios: las demás pruebas de la web (typecheck, lint y la suite completa) y las de `@jornada/i18n`, que revisan las palabras prohibidas en los textos.

**Mutaciones de 4g-2.** Cada una se aplicó, dejó al menos una prueba en rojo y se revirtió con `git checkout`:

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M86 | **La ruta solo con `Approval.Decide`** | 1 (`is neither offered nor opened to a manager…`) |
| M87 | **El botón con `Approval.Decide`** en vez de `Organization.Manage` | 1 (`is neither offered nor opened to a manager…`) |
| M88 | **"Las mías" manda el id del jefe buscado** en vez de nulo | 5 (`sends the own approvals…`, `places the error of the own record…` y las tres `sends it again with the same key…`) |
| M89 | **Mandar otra vez no borra el rechazo anterior** | 3 (`sends it again with the same key…`) |
| M90 | **Sin revisar que el delegado no sea el jefe** | 1 (`refuses the manager as their own delegate…`) |
| M91 | **Sin revisar que el último día no vaya antes del primero** | 1 (`refuses the manager as their own delegate…`) |
| M92 | **Sin revisar que haya un tipo** | 1 (`says what is missing under each field…`) |
| M93 | **Los errores de un 400 en el orden en que llegan** | 1 (`places each error of a 400…`) |
| M94 | **El error del expediente propio en el campo del jefe**, que no está a la vista | 1 (`places the error of the own record…`) |
| M95 | **La llave sigue después de un rechazo** | 5 (las cinco `says why … did not register it…`) |
| M96 | **La llave sigue después de un 400** | 1 (`places each error of a 400…`) |
| M97 | **Llave nueva en cualquier error**, también perdida o en curso | 3 (`sends it again with the same key…`) |
| M98 | **Sin reintento** | 3 (`sends it again with the same key…`) |
| M99 | **Sin el traslape**: el 409 cae en "No se pudo registrar la delegación" | 1 (`says why an overlap…`) |
| M100 | **Sin la relación laboral**: el 409 `InvalidStateTransition` cae en lo mismo | 1 (`says why a person without a labour relation…`) |
| M101 | **Sin código de soporte** tras un 5xx | 1 (`sends it again … when the API failed…`) |
| M102 | **Sin código de soporte** en "No se pudo registrar la delegación" | 1 (`says why a 422…`) |
| M103 | **El 401 como un rechazo más** | 1 (`asks to sign in again…`) |
| M104 | **Sin "ya se había registrado"**: el 409 `Conflict` sin `Retry-After` cae en un rechazo | 1 (`goes back to the list when it had been registered already…`) |
| M105 | **Sin foco en el resultado** tras una respuesta | 9 (`asks to sign in again…`, las cinco `says why …` y las tres `sends it again…`) |
| M106 | **"Intentar de nuevo" no mueve el foco** antes de irse | 3 (`sends it again with the same key…`) |
| M107 | **La lista no lleva el foco a su resultado** al volver | 6 (las seis que vuelven a la lista) |
| M108 | **La lista no dice el alta** al volver | 6 (las seis que vuelven a la lista) |
| M109 | **La lista no dice "ya se había registrado"** | 1 (`goes back to the list when it had been registered already…`) |
| M110 | **"Las mías" ya marcada** al abrir | 1 (`says what is missing under each field…`) |
| M111 | **El primer día vacío** al abrir | 16 (`is offered from the list…` y las que no escriben el primer día) |
| M112 | **Las pendientes nunca pasan** (`reassignPending` siempre falso) | 1 (`sends the own approvals…`) |
| M113 | **Sin "Registrando la delegación…"** | 3 (`sends it again with the same key…`) |
| M114 | **Un 201 no vuelve a la lista** | 5 (`sends the own approvals…`, `sends the approvals of a manager…` y las tres `sends it again…`) |
| M115 | **El jefe elegido sigue guardado tras pasar a "Las mías"** y se manda al volver, sin verse | 1 (`forgets the manager chosen before "Las mías"…`; revisión de #489) |

Ninguna de la tabla sobrevivió. Una primera M89, mandar los tipos en el orden en que se marcan, dejó todo en verde: es equivalente, porque react-hook-form ya da las casillas marcadas en el orden de la página. La prueba del cuerpo exacto marca "Vacaciones" antes que "Permiso para llegar tarde" y fija el orden. Se cambió por la M89 de la tabla, con una línea más en las pruebas del reintento.

**Sin acreditar:** RF-ADM-010 se acredita en 4n (§1): falta la aplicación de la delegación y su aviso (4c-2). Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas no llevan ids de CA.

## 11. Bandeja en la web (parte 4f-1)

UX-051 "Bandeja de aprobaciones" (RN-200, RN-203; RF-INC-012) sobre la API de 19h, que no cambia. 4f-1 se parte en dos PR por tamaño (§1): **4f-1a** trae la ruta, el menú y la bandeja de solo lectura con sus filtros y sus tarjetas (`GET /approvals/inbox`); **4f-1b**, en este PR, "Aprobar" y "Rechazar" desde la tarjeta (`POST /approvals/{stepId}/approve` y `/reject`). Solo cambian la web, sus textos y el recorrido E2E: ni la API, ni `openapi/v1.json`, ni el cliente, ni la base.

| Qué | Dónde | Cómo |
|---|---|---|
| Ruta y menú | `apps/web/src/app/menu.ts`, `App.tsx` | `/aprobaciones`, generada desde el menú con `RequirePermission` de `Approval.Decide`. La entrada "Aprobaciones" va tras "Mi equipo hoy" (09 §3.4) para quien tiene el permiso sobre otros: el jefe, RH y ADM (`SUPUESTO` 109). La API decide de todos modos. |
| Bandeja | `pages/approvals/approvals.ts` (`useInbox`), `ApprovalsPage.tsx` | Lee todas las páginas (200 por página, `usePages`) en el orden de la API. Los filtros son botones con `aria-pressed`: "Todas", "Correcciones" y "Otras" (solo si hay alguna) en el grupo "Filtrar por tipo", y "Vencen hoy". Cada uno lleva el número de tarjetas que dejaría a la vista junto con el otro filtro (`SUPUESTO` 103 y 104). Estados: cargando, error con "Reintentar" (el foco va al título de la lista, que se queda), sesión vencida, "Todo al día. No tienes solicitudes pendientes." y "No hay solicitudes con estos filtros". |
| Tarjeta | `ApprovalsPage.tsx` (`ApprovalCard`), `approvals.ts` (`correctionCardOf`, `urgencyOf`, `contextTexts`) | Una región por paso con su título "Nombre · Tipo" (nivel 3) y las iniciales. Muestra el dato clave de la corrección (`SUPUESTO` 106), el contexto (`SUPUESTO` 107), la urgencia y "Escalada a ti" (`SUPUESTO` 104 y 108). El `summary` se lee con un esquema de zod: el que no lo cumple da la tarjeta genérica (`SUPUESTO` 105). |
| Aviso | `ApprovalsPage.tsx` | En 4f-1a, mientras 4f-1b no llegaba, la página decía que por ahora solo muestra las solicitudes (`SUPUESTO` 110). 4f-1b lo quita. |
| Textos | `packages/i18n/src/es-MX.ts` | `nav.approvals` y `page.approvals`. Reusa los de `page.corrections` (qué cambia, "Vigente:", "Propuesto:", extemporánea) y los motivos de `correction.reason`. Los de la decisión llegan con 4f-1b (abajo). |
| Recorrido E2E | `tests/e2e/specs/web-admin.spec.ts`, paso 19 | El administrador abre "Aprobaciones" desde el menú; la bandeja responde 200 y muestra "Todo al día" o los filtros, con axe y captura a 360 y 1280. |

**Contra 07 y 09.** La bandeja usa `GET /approvals/inbox` tal como está. Lo que no dicen o no cuadra:

- UX-051 ordena "por fecha de efecto"; la bandeja no la trae, así que queda el orden de la API, por vencimiento (`SUPUESTO` 103, `PA-F2-004-34`).
- "Vencen hoy" es el `dueToday` de la API: las próximas 24 horas, no el día natural (`SUPUESTO` 104, `PA-F2-004-35`).
- `delegatedFrom` llega sin nombre, así que "por delegación de X" no se muestra (`SUPUESTO` 108).
- El contexto llega vacío, y `escalated` es falso hasta 4j. La tarjeta los mostrará cuando lleguen, sin otro cambio.
- La API no tiene la lectura de un paso: "Ver más" y el detalle UX-052 esperan 4f-2.

No se cambiaron 07 ni 09; las propuestas están en §17.

**Pruebas de 4f-1a:** `apps/web/src/pages/approvals/Approvals.test.tsx` (6) monta la app con su router y su cliente de consultas contra un `fetch` falso de la API, que pagina con un cursor. `approvals.test.ts` (8) prueba las funciones.

- la bandeja:
  - lee las tres páginas (de dos en dos) y muestra las cinco tarjetas en el orden de la API, cada una como región con su título, y el aviso de solo lectura;
  - la de Lupita lleva su día, qué cambia, "Vigente: Salida 18:05 → Propuesto: Salida 18:00 (estimada)", su motivo, "3 retardos en 90 días" (sin el código desconocido), "Venció hace 40 min" y "Escalada a ti";
  - la de Beto agrega un registro, es extemporánea y "Vence en 2 h 00 min"; la de una persona sin nombre dice "Sin nombre" y "Vence el 04/03/2099 a las 12:00";
  - otro tipo y una corrección con un día que no existe muestran el texto genérico;
  - los filtros con sus contadores, combinados, y el estado sin resultados; "Todo al día", sin filtros;
- la ruta: la entrada del menú es para el jefe; quien no tiene el permiso no ve la entrada, recibe "Sin acceso" en la dirección y no se pide la bandeja;
- los errores: un 401 pide volver a entrar; con otro error, "Reintentar" vuelve a leer la bandeja con el foco en el título de la lista;
- las funciones: los cinco tramos de la urgencia con sus bordes, una fecha que no es fecha, "Vencen hoy" en su borde y con una vencida hace una semana, y el contexto (cuentas válidas, negativas o con decimales, y un código desconocido).

También en verde, sin cambios: las demás pruebas de la web (typecheck, lint y la suite completa, salvo la de `zip.test.ts`, que falla con Node 22, §18) y las de `@jornada/i18n`, que revisan las palabras prohibidas en los textos. El paso 19 del E2E corre en CI; aquí se revisan su tipo y su lint.

**Mutaciones manuales de 4f-1a.** Cada una se aplicó, compiló (`tsc --noEmit`), dejó al menos una prueba en rojo y se revirtió con `git checkout`:

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M27 | **Contadores sin el otro filtro** | 1 (`filters by type and by "Vencen hoy"…`) |
| M28 | **"Vencen hoy" sin las vencidas** | 2 (`filters by type and by "Vencen hoy"…` y `is due today within the next 24 hours…`) |
| M29 | **El contexto sin revisar su cuenta** | 1 (`shows only the codes 07 defines…`) |
| M30 | **El contexto no se muestra** | 1 (`shows each step of every page…`) |
| M31 | **"Vence en" también a 24 h exactas** (`<=` en vez de `<`) | 1 (`86400000 ms from now reads "Vence el 15/01/2027 a las 12:00"`) |
| M32 | **"Venció hace" redondea hacia arriba** | 1 (`shows each step of every page…`: 41 min en vez de 40) |
| M33 | **El vencimiento en UTC** en vez de la zona de referencia | 3 (`shows each step of every page…` y los dos bordes de 24 h de la urgencia) |
| M34 | **Un día que no existe se lee** (sin `validDate`) | 1 (`shows each step of every page…`) |
| M35 | **La entrada del menú y la ruta con `Organization.View`** en vez de `Approval.Decide` | 9 (las seis de la página, con el jefe, y tres del menú en `App.test.tsx`) |
| M36 | **"Reintentar" de la bandeja no mueve el foco** | 1 (`reads the inbox again from its error…`) |
| M37 | **El 401 de la bandeja como un error más** | 1 (`asks to sign in again when the session of the inbox ended`) |
| M38 | **Las tarjetas en otro orden** que el de la API | 2 (`shows each step of every page…` y `filters by type…`) |
| M39 | **Sin "Escalada a ti"** | 1 (`shows each step of every page…`) |
| M40 | **Sin "Todo al día"** | 1 (`says everything is up to date…`) |
| M41 | **La hora vigente como estimada** | 1 (`shows each step of every page…`) |
| M42 | **Solo la primera página** de la bandeja | 1 (`shows each step of every page…`) |
| M43 | **Sin el aviso de solo lectura** | 1 (`shows each step of every page…`) |
| M44 | **Sin el filtro "Otras"** | 1 (`filters by type and by "Vencen hoy"…`) |

Ninguna mutación sobrevivió.

**La decisión (4f-1b).** "Aprobar" y "Rechazar" en cada tarjeta que la web sabe leer, según `allowedActions`; la página quita el aviso de solo lectura.

| Qué | Dónde | Cómo |
|---|---|---|
| Decidir | `ApprovalsPage.tsx`, `approvals.ts` (`decisionFailure`, `keepsAttempt`, `readsAgain`, `leaves`) | "Aprobar" (si `allowedActions` trae `Approve`) en un toque, sin comentario. "Rechazar" (si trae `Reject`) abre `ConfirmWithReasonDialog` con el comentario obligatorio, recortado, de 1 a 1 000 caracteres. Los dos mandan `If-Match` con el `etag` de la bandeja e `Idempotency-Key` por paso, `etag`, acción y comentario (`useIdempotencyKey`). Sus nombres dicen de quién y qué día ("Aprobar la corrección de Lupita García del jueves 14/01/2027"). Una tarjeta genérica no tiene botones (`SUPUESTO` 105). Qué hace cada respuesta, en `SUPUESTO` 111. |
| Borrador del rechazo | `ApprovalsPage.tsx`, `approvals.ts` (`REJECT_DRAFT`, `keptRejectionOf`) | Un rechazo que recibe 401 guarda su paso y su comentario en esta pestaña (`app/drafts.ts`, como las correcciones de 22e) y lo dice; al volver, "Rechazar" se abre otra vez con el comentario, sin enviar, si el paso sigue en la bandeja y se puede rechazar; si no, se olvida sin mostrarlo (`SUPUESTO` 113). |
| Foco y anuncios | `ApprovalsPage.tsx` | El resultado, en una región `status`; un rechazo, también en una `alert`; el foco, a la tarjeta siguiente o al título de la lista (`SUPUESTO` 112). |
| Textos | `packages/i18n/src/es-MX.ts` | `page.approvals.card` (los botones y sus nombres), `reject`, `result`, `refused`, `retry` y `draft`. |

Contra 07: `allowedActions` trae siempre las tres acciones, y la tarjeta ofrece "Aprobar" y "Rechazar"; "Aprobar con otro valor" es del detalle (4f-3). Sin la lectura de un paso (4f-2), un 409 `RequestAlreadyResolved` dice "Esta solicitud ya se resolvió o se canceló", sin el nombre ni la hora de UX-052: la API responde lo mismo a un paso cancelado porque se retiró su solicitud y a uno que resolvió quien lee tras una respuesta perdida, así que la página no lo atribuye a otra persona (revisión de #487).

**Pruebas de 4f-1b:** `Approvals.test.tsx` pasa a 27 y `approvals.test.ts` a 30, con el mismo `fetch` falso, que ahora decide un paso solo con su `etag` vigente:

- en la bandeja, los botones de Lupita con sus nombres, "una persona sin nombre" en los de Carla, ningún botón en las dos tarjetas genéricas, y solo las acciones que la API permite;
- aprobar manda `If-Match`, una llave UUID y `{ "comment": null, "changes": null }`, dice "Aprobada: …", saca la tarjeta, pasa el foco al título de la siguiente y vuelve a leer la bandeja;
- la tarjeta sale en cuanto llega la respuesta, también si la bandeja leída otra vez falla;
- rechazar pide el comentario (el botón no sirve vacío) y lo manda recortado; dice "Rechazada: …" y, sin más tarjetas, lleva el foco al título de la lista y muestra "Todo al día";
- tras una respuesta perdida o un 409 `Conflict` con `Retry-After`, "Intentar de nuevo" manda la misma llave y el mismo comentario, y la decisión siguiente usa otra llave;
- 409 `RequestAlreadyResolved`, 404, 412, 403 `ConflictOfInterest`, 403, 422 con su `detail` y 422 `IdempotencyKeyReused` (con el código de soporte) dicen su motivo sin reintento, y el intento siguiente usa otra llave. Con los dos primeros, la tarjeta sale y el foco pasa a la siguiente;
- un reintento rechazado deja el foco en el título de su tarjeta;
- un 412 vuelve a leer la bandeja;
- un 409 `Conflict` sin `Retry-After` dice que ya se había registrado, y la tarjeta sale;
- un 401 pide volver a entrar, sin reintento, y la tarjeta se queda; al aprobar no guarda nada;
- un rechazo que recibe 401 guarda su paso y su comentario recortado, y lo dice;
- un comentario guardado abre otra vez "Rechazar" de su paso con él, sin enviar nada, y sale del navegador en cuanto se lee; rechazar manda ese comentario;
- un comentario guardado de un paso que ya no está en la bandeja, o que ya no se puede rechazar, se olvida sin abrir nada;
- la lectura de cada respuesta de una decisión, y la de un rechazo guardado (paso y comentario de 1 a 1 000 caracteres), en `approvals.test.ts`.

**Mutaciones de 4f-1b**, con las mismas reglas:

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M45 | **Sin `If-Match`** | 5 (`approves with one tap…`, `takes the card out at once…` y 3 más) |
| M46 | **La llave sigue tras un rechazo** | 5 (`says why a 412 decided nothing…`, `says why a 403 ConflictOfInterest decided nothing…` y 3 más) |
| M47 | **Llave nueva tras cualquier error** | 2 (`sends it again with the same key when its answer was lost…` y `…when its first request is still running…`) |
| M48 | **Sin "Intentar de nuevo"** | 3 (`sends it again with the same key when its answer was lost…`, `…when its first request is still running…` y `keeps the focus on its card when the retry is refused…`) |
| M49 | **La tarjeta no sale al aprobar o rechazar** (solo con la bandeja leída otra vez) | 1 (`takes the card out at once…`) |
| M50 | **La bandeja no se vuelve a leer tras un rechazo** | 1 (`reads the inbox again after a refusal that may have changed it`) |
| M51 | **Ya resuelta o fuera del alcance, la tarjeta se queda** | 3 (`says why a 409 RequestAlreadyResolved decided nothing…`, `says why a 404 decided nothing…` y `asks to sign in again when the session ended…`) |
| M52 | **Sin "ya se había registrado"** (el 409 `Conflict` sin `Retry-After` como un rechazo más) | 2 (`says it had been decided already when its answer was lost…` y `reads a 409 Conflict (Retry-After: null) as applied`) |
| M53 | **El 401 de una decisión como un rechazo más** | 2 (`asks to sign in again when the session ended…` y `reads a 401 Unauthorized (Retry-After: null) as session`) |
| M54 | **Sin foco tras salir una tarjeta** | 6 (`approves with one tap…`, `rejects with its mandatory comment…` y 4 más) |
| M55 | **El foco siempre al título de la lista** | 5 (`approves with one tap…`, `sends it again with the same key when its answer was lost…` y 3 más) |
| M56 | **"Intentar de nuevo" no lleva el foco a su tarjeta** | 1 (`keeps the focus on its card when the retry is refused…`) |
| M57 | **Rechazar sin comentario** | 1 (`rejects with its mandatory comment…`) |
| M58 | **Acciones en una tarjeta que la web no lee** | 1 (`shows each step of every page as a card in the order of the API…`) |
| M59 | **Acciones sin ver `allowedActions`** | 1 (`offers only the actions the API allows`) |
| M60 | **`ConflictOfInterest` como falta de permiso** | 2 (`says why a 403 ConflictOfInterest decided nothing…` y `reads a 403 ConflictOfInterest (Retry-After: null) as ownRecord`) |
| M61 | **Un 422 sin su `detail`** | 1 (`says why a 422 with its detail decided nothing…`) |
| M62 | **Sin código de soporte** | 1 (`says why a 422 IdempotencyKeyReused decided nothing…`) |
| M63 | **El 401 de un rechazo no guarda el comentario** (solo al aprobar) | 1 (`keeps the comment of a rejection refused because the session ended…`) |
| M64 | **El comentario guardado no vuelve a abrir "Rechazar"** | 1 (`opens "Rechazar" again with the comment kept…`) |
| M65 | **El borrador se queda en el navegador tras leerlo** | 3 (`opens "Rechazar" again with the comment kept…` y los dos de `forgets without showing it a kept rejection…`) |
| M66 | **Se abre sin ver si el paso se puede rechazar** | 1 (`forgets without showing it a kept rejection whose step can no longer be rejected`) |
| M67 | **Sin tope del comentario guardado** | 1 (`reads a comment over 1,000 characters`) |

Ninguna mutación sobrevivió.

**Sin acreditar:** RF-INC-012 se acredita en 4n (§1). Faltan el detalle (4f-2 y 4f-3), el aviso de una solicitud cancelada (`SUPUESTO` 84), el lote (4l) y la bandeja móvil con RNF-020 (4m). Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas no llevan ids de CA.

## 12. Detalle de un paso: API y web (partes 4f-2 y 4f-3a)

La lectura de un paso que UX-052 necesita y la bandeja no da: `GET /api/v1/approvals/{stepId}`, la fila de 07 "Detalle y contexto por tipo (saldo, calendario, incidencias en 90 días, acumulado de extra) | Asignado, HR | — | UX-052". Da el paso con los mismos datos que la bandeja, su estado y cuándo empezó a esperar; si ya no está pendiente, también quién lo resolvió y cuándo ("Esta solicitud ya la resolvió Roberto a las 10:12"). Solo lee: sin migración, sin tablas nuevas (D56) y sin cambios en la matriz. La web lo usará en 4f-3.

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Approvals/ApprovalEndpoints.cs` | `GET /api/v1/approvals/{stepId}` (`Approvals_Get`) con `Approval.Decide` y el mismo `IScopeResolver` que la bandeja, así que `x-roles` es `MGR, HR, ADM`. Usa la cuota `read`, como `Requests_Get`. `x-sec` es SEC-002, SEC-003, SEC-028 y SEC-029; `x-rf` va vacío, porque 07 solo lo traza a UX-052. Responde 200 con el detalle y su `ETag`, 304 con `If-None-Match` (`SUPUESTO` 116), y 404 `NotFound` si el paso no existe, es de otro tenant o no está al alcance de quien lee. Sin `Approval.Decide`, 403 antes de leer nada. |
| Quién lo ve | `Approvals/ApprovalVisibility.cs` | La regla de la bandeja pasa a una clase que comparten las dos lecturas: el jefe al que está asignado (con alcance T o A), el usuario de un paso `SpecificUser`, y RH cuyo alcance llega al trabajador; nunca el trabajador del que trata (RN-201). La bandeja la aplica a los pasos pendientes; el detalle, a cualquier estado (`SUPUESTO` 114). Es una sola consulta de SQL, sin `IgnoreQueryFilters`. |
| Handler | `Approvals/GetApprovalStep.cs` | Lee el paso con esa regla; sin él, 404, no 403, porque fuera del alcance el paso no existe para quien lee (07 §2.3), como en la decisión. Lee el nombre del trabajador como la bandeja (`IOrganizationQueries`) y el de quien lo resolvió con `ITenantMembers`. Arma el detalle con `ApprovalInboxHandler.Item`, así que la tarjeta, el contexto, el vencimiento, la delegación y el `etag` son los de la bandeja. Un paso que ya no espera no ofrece acciones ni lote. |
| Resolución | `GetApprovalStep.cs` (`ResolvedBy`, `Resolution`) | `resolution` es nulo mientras el paso espera. Después trae `at`, `by`, `byYou` y `withChanges` (`SUPUESTO` 115), y nunca el comentario de la decisión ni el motivo de una reasignación. |
| Bandeja | `Approvals/ApprovalInbox.cs`, `ApprovalEndpoints.cs` | No cambia lo que hace: lee la regla compartida, y `Matches` acepta una etiqueta débil o fuerte en `If-None-Match` (comparación débil de 07 §1.6), para la página y para el paso. |
| Contrato y cliente | `openapi/v1.json`, `packages/api-client` | Se regeneran: la operación, los esquemas `ApprovalStepDetail` y `ApprovalResolution`, y un hook y un esquema zod en `api-approvals`. |
| TST-050 | `Tst050/OperationFixtures.cs`, `Tst050Tests` | `Approvals_Get` siembra el paso de RH de `Approvals_Approve`. La lista de operaciones con ids la suma antes de `Approvals_Approve`, en el orden del documento. |
| Un comentario de TimeTracking | `Corrections/CorrectionApprovalSubject.cs` | Decía que el texto del motivo de una corrección lo daría el detalle. Ahora dice que está en `GET /corrections/{correctionId}` y que el detalle da la misma tarjeta, también sin texto. |

**La respuesta** (`ApprovalStepDetail`) lleva, en este orden:

- los campos del elemento de la bandeja, con los mismos valores: `stepId`, `subjectType`, `subjectId`, `level`, `employee` (`id`, `displayName`, `initials`), `summary`, `context`, `dueAt`, `escalated`, `delegatedFrom`, `allowedActions`, `batchApprovable` y `etag`;
- `status`, el de 06 ENT-ApprovalStep: `Pending`, `Approved`, `Rejected`, `Cancelled`, `Superseded` o `Skipped`;
- `openedAt`, cuándo empezó a esperar el paso (07 `Instant`);
- `resolution`, nulo mientras espera; si no, `{ "at", "by", "byYou", "withChanges" }`. Por ejemplo, `{ "at": "2027-01-16T03:30:00.000Z", "by": "Roberto Ruiz", "byYou": false, "withChanges": false }` para un paso que aprobó su jefe, leído por RH.

Un paso resuelto da `allowedActions: []` y `batchApprovable: false`.

**Contra 07 y 09.** La fila de 07 se cumple para el paso de una corrección, el único tipo que existe hoy. Lo que no dicen o no cuadra:

- 07 no da la respuesta ni los errores (`SUPUESTO` 114 a 116).
- "Asignado, HR": el asignado es el jefe o el usuario al que espera el paso, también el delegado de un paso delegado; 09 UX-052 dice "Jefe, delegado, RH". 07 no dice si un paso que ya no espera se lee, ni quién (`SUPUESTO` 114, `PA-F2-004-38`).
- El contexto por tipo (saldo, calendario, incidencias en 90 días, acumulado de extra) llega con cada tipo; el de una corrección es el de la bandeja, vacío (`SUPUESTO` 117, `PA-F2-004-39`).
- La línea de tiempo de UX-052 ("creada, escalada"): `openedAt` es cuándo empezó a esperar el paso, no cuándo se creó la solicitud, y los escalamientos llegan con 4j (`SUPUESTO` 115 y 117).
- "Cancelada por el trabajador: solo lectura" es `status: "Cancelled"`, sin acciones.
- `allowedActions` no trae `Reassign` para RH, que 4f-3 necesita (`PA-F2-004-40`).

No se cambiaron 07 ni 09; las propuestas están en §17.

**Pruebas:**

- `tests/Jornada.Modules.Requests.Tests/Approvals/ApprovalStepDetailTests.cs` (4, sin SQL):
  - un paso pendiente es su elemento de la bandeja con su estado, sus acciones y sin resolución, con la forma exacta del JSON;
  - un paso decidido dice quién lo decidió y cuándo, si fue con cambios y si fue quien lee, y no ofrece nada más;
  - un paso cancelado o reemplazado no lo decidió nadie: dice cuándo dejó de esperar y, si lo reemplazó una reasignación, quién la hizo; uno reemplazado por un cambio de jefe no nombra a nadie; una fila sin la hora da `at` nulo;
  - el `etag` de un paso o de una página responde `If-None-Match` con la comparación débil, también en una lista y con `*`.

  `Jornada.Modules.Requests.Tests` pasa de 228 a 232.
- `tests/Jornada.IntegrationTests/ApprovalDetailTests.cs` (4, sobre SQL Server en Testcontainers, con tokens reales y roles de `org.RoleAssignment`):
  - `RN_200_the_manager_and_HR_of_the_scope_read_the_step_…`:
    - el jefe lee el paso de una corrección con cada campo de su bandeja, igual; con `Pending`, su `openedAt`, sin resolución y con el `ETag` igual al `etag` de la bandeja y a la versión de la fila;
    - RH del centro lee lo mismo; RH de otro centro, un id desconocido y el UUID vacío dan 404 `NotFound` sin `ETag`; el trabajador, sin `Approval.Decide`, 403;
    - `If-None-Match` con la etiqueta, débil o en una lista, da 304 sin cuerpo y con el mismo `ETag`; otra etiqueta da 200;
    - el jefe aprueba con un comentario; RH lee `Approved`, sin acciones, con una versión nueva y `{ "at": "2027-01-16T03:30:00.000Z", "by": "Roberto Ruiz", "byYou": false, "withChanges": false }`, sin el comentario y con la tarjeta de antes; el jefe lee `byYou: true`, y su etiqueta vieja ya no da 304.
  - `RN_205_a_reassigned_step_tells_its_former_manager_and_HR_…`:
    - RH pasa el paso del jefe a RH del alcance; el jefe sigue leyendo el viejo, `Superseded`, sin acciones, con `by: "Ana Torres"`, la hora de la fila y el `ETag` de su versión, sin el motivo; RH lo lee con `byYou: true`;
    - RH lee el paso nuevo, pendiente; el jefe, que ya no lo tiene en su bandeja, recibe 404;
    - el trabajador reemplaza la solicitud: el paso nuevo queda `Cancelled`, sin acciones, con `by` nulo y la hora de la fila, y el paso de la solicitud nueva espera al jefe.
  - `SEC_028_the_worker_never_reads_a_step_about_themselves_…`:
    - una persona de RH que también es trabajadora de su centro no tiene en su bandeja el paso sobre sí misma, y su detalle da 404 (no el 403 de la decisión); otra persona de RH del centro lo lee y RH de otro centro no;
    - un paso de un trabajador dado al delegado de su jefe (RN-202): el delegado lo lee con `delegatedFrom`, como su bandeja lo muestra, y el jefe que delegó no lo lee (404) ni lo tiene en su bandeja hasta 4c-2 (`SUPUESTO` 114; revisión de #488).
  - `SEC_003_a_step_of_another_tenant_is_not_found_…`: el administrador del tenant A lee el paso de A; el del tenant B, con alcance de todo su tenant, recibe 404; un paso del tenant B sobre el mismo trabajador da 404 al administrador y a RH de A.
- `Tst050Tests` (4 pruebas): la matriz de roles, el aislamiento y el UUID vacío llaman la operación nueva.
- También en verde, sin cambios en sus pruebas:
  - `ApprovalInboxTests` (5), `ApprovalDecisionTests` (4), `ApprovalReassignTests` (5), `ApprovalManagerChangeTests` (2) y `ApprovalDelegationEndpointsTests` (6);
  - `Jornada.Api.Tests` (313, con el gate de OpenAPI) y `Jornada.ArchitectureTests` (241);
  - el cliente de la API (typecheck, lint y 61 pruebas) y el typecheck de la web.

**Mutaciones manuales de 4f-2.** Cada una se aplicó sobre lo confirmado, compiló, dejó al menos una prueba en rojo y se revirtió con `git checkout`:

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M68 | **Sin la cláusula de RH** en `ApprovalVisibility` | 4 de integración (las cuatro de `ApprovalDetailTests`) |
| M69 | **Sin excluir al trabajador del paso** (RN-201) | 1 (`SEC_028_the_worker_never_reads_…`) |
| M70 | **`resolution` también en un paso pendiente** | 1 unitaria (`RN_200_a_pending_step_…`) y 2 de integración (`RN_200_…` y `RN_205_…`) |
| M71 | **Acciones en un paso ya resuelto** | 2 unitarias (`RN_203_…` y `D14_…`) y 2 de integración (`RN_200_…` y `RN_205_…`) |
| M72 | **Sin 304**: el detalle no mira `If-None-Match` | 1 (`RN_200_the_manager_and_HR_…`) |
| M73 | **`If-None-Match` con comparación fuerte** (una etiqueta con `W/` no coincide) | 1 unitaria (`The_etag_of_a_step_or_a_page_…`) y 1 de integración (`RN_200_…`) |
| M74 | **`byYou` siempre falso** | 2 unitarias (`RN_203_…` y `D14_…`) y 2 de integración (`RN_200_…` y `RN_205_…`) |
| M75 | **Un paso reemplazado no dice quién lo reasignó** | 1 unitaria (`D14_…`) y 1 de integración (`RN_205_…`) |
| M76 | **El detalle solo lee pasos pendientes** | 2 de integración (`RN_200_…` y `RN_205_…`) |
| M77 | **Sin la cláusula de `SpecificUser`** en la regla compartida | 1 de `ApprovalReassignTests` (`RN_205_HR_gives_the_step_…`, en la bandeja y la decisión); `ApprovalDetailTests` sigue en verde, porque no tiene un paso `SpecificUser` |
| M78 | **Sin la cláusula del jefe asignado** | 3 de integración (`RN_200_…`, `RN_205_…` y `SEC_028_…`) |
| M79 | **`withChanges` siempre falso** | 1 unitaria (`RN_203_…`); la integración aprueba sin cambios y sigue en verde |
| M80 | **`at` desde `CreatedAtUtc`** | 2 unitarias (`RN_203_…` y `D14_…`) y 2 de integración (`RN_200_…` y `RN_205_…`) |
| M81 | **`IgnoreQueryFilters`** en la lectura del paso | 1 de arquitectura (`R11_no_code_of_src_drops_the_tenant_filter_of_ef_core`); `ApprovalDetailTests` sigue en verde, porque RLS también separa los tenants |
| M82 | **Un `ETag` débil**, distinto del `etag` de la bandeja | 1 unitaria (`RN_200_a_pending_step_…`) y 2 de integración (`RN_200_…` y `RN_205_…`) |
| M83 | **Sin `delegatedFrom`** | 1 (`SEC_028_…`, el paso del delegado) |
| M84 | **Sin el nombre del trabajador** | 1 (`RN_200_the_manager_and_HR_…`) |
| M85 | **El jefe que delegó lee el paso de su delegado** (`ApprovalVisibility` también con `DelegatedFromEmployeeId`), en la bandeja y en el detalle | 1 (`SEC_028_…`, el paso del delegado; agregado con 4g-2 por la revisión de #488) |

Ninguna mutación sobrevivió.

**Inventario D56:** no hay tabla, columna ni dato personal nuevo. El detalle lee `req.ApprovalStep` y los nombres que la bandeja ya lee; no escribe nada ni deja registro en la bitácora.

**Sin acreditar:** RF-INC-012 y los RF de UX-052 se acreditan en 4n y con sus tipos: faltan la web del detalle (4f-3) y el contexto de cada tipo. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas se nombran por su regla (`RN_200_…`, `RN_205_…`, `SEC_028_…`, `SEC_003_…`, `D14_…`), sin ids de CA.

**Base:** la rama salió de 4f-1b en `a4d7168d` (§11) y después recibió la cabeza de #487 (`6617f0ad`, que ya traía `main` en `65e460f1`, con #486 y #485) y luego `main` en `4a4020db`, con #487 ya fusionado (su árbol es el de `6617f0ad`). Esta parte no toca la web.

### Detalle en la web, de solo lectura (parte 4f-3a-1)

UX-052 "Resolver solicitud o aviso" en la web, sobre `GET /approvals/{stepId}` de 4f-2, que no cambia. 4f-3a se parte en dos PR por tamaño (§1): **4f-3a-1** trae "Ver más" y el detalle de solo lectura; **4f-3a-2**, abajo, trae "Aprobar" y "Rechazar" desde el detalle. Solo cambian la web, sus textos y el paso 13 del recorrido E2E: ni la API, ni `openapi/v1.json`, ni el cliente, ni la base.

| Qué | Dónde | Cómo |
|---|---|---|
| Ruta | `apps/web/src/app/App.tsx` | `aprobaciones/:stepId`, con `RequirePermission` de `Approval.Decide`, como la bandeja (`SUPUESTO` 125). |
| "Ver más" | `pages/approvals/ApprovalsPage.tsx` (`ApprovalCard`), `approvals.ts` (`stepPath`) | Un enlace en cada tarjeta, también en la genérica, junto a sus acciones. Su nombre dice de qué es. |
| Detalle | `ApprovalStepPage.tsx`, `approvals.ts` (`stepBadge`, `openedText`, `resolutionText`) | Lee el paso con `useApprovalsGet`. Muestra el título "Nombre · Tipo" (nivel 1), el estado con su palabra, quién lo resolvió y cuándo, y "Datos de la solicitud": el dato y el contexto de la tarjeta (`StepDatum`, que sale de la tarjeta para que las dos lo compartan), cuándo empezó a esperar, la urgencia y "Escalada a ti" (`SUPUESTO` 126 y 127). |
| Estados | `ApprovalStepPage.tsx` | Cargando, 404, sesión vencida y error con "Reintentar" y el código de soporte (`SUPUESTO` 129). Un paso pendiente lleva a su tarjeta en la bandeja (`SUPUESTO` 130). |
| Volver | `ApprovalStepPage.tsx`, `ApprovalsPage.tsx`, `approvals.ts` (`approvalFromOf`) | "Volver a la bandeja" e "Ir a su tarjeta" dicen de qué paso vienen. La bandeja se vuelve a leer y lleva el foco a esa tarjeta, o al título de la lista si ya no está (`SUPUESTO` 128). |
| Textos | `packages/i18n/src/es-MX.ts`, `approvals.ts` (`sessionTexts`) | `page.approvals.card.more`, `moreLabel` y `moreOther`, y `page.approvals.detail`. El aviso de sesión vencida es el de la bandeja, ahora compartido. |

**Contra 07 y 09.** El detalle usa `GET /approvals/{stepId}` tal como está. Lo que no dicen o no cuadra:

- UX-052 dice "a las 10:12"; el detalle agrega la fecha, porque un paso puede llevar días resuelto (`SUPUESTO` 127).
- "Cancelada por el trabajador": la API no da la causa de una cancelación, así que el detalle no la dice (`PA-F2-004-42`).
- 09 §2.5 no tiene palabra para un paso `Superseded` ni `Skipped`: el detalle dice "Reasignada" y "Omitida" (`SUPUESTO` 126).
- Lo demás de UX-052 llega después: aprobar y rechazar desde el detalle (4f-3a-2), y "Aprobar con otro valor", "Reasignar", el panel de contexto por tipo y la línea de tiempo (4f-3b).

No se cambiaron 07 ni 09; las propuestas están en §17.

**Pruebas:** `apps/web/src/pages/approvals/ApprovalStep.test.tsx` (16) monta la app con su router contra un `fetch` falso de la API, como `Approvals.test.tsx`. `approvals.test.ts` pasa de 30 a 44. Las 27 de `Approvals.test.tsx` siguen en verde, sin cambios.

- un paso pendiente: su título, "Pendiente", el dato, el contexto, "Empezó a esperar una decisión el 14/01/2027 a las 18:00.", "Venció hace 40 min" y "Escalada a ti", sin botones, con el texto que lleva a la bandeja;
- siete pasos que ya no esperan: resuelto por otra persona, por quien lee y con cambios, rechazado por alguien que ya no es miembro, reasignado por el sistema y por RH, cancelado (con una lista de acciones que no se cree) y cancelado sin hora. Cada uno lleva su etiqueta y su texto, sin urgencia ni acciones, y no nombra a nadie sin `by`;
- un 404 no dice si el paso existe; un 401 pide volver a entrar; un 403 da su código de soporte, y "Reintentar" lleva el foco al título; sin `Approval.Decide`, "Sin acceso" y no se pide el paso;
- "Ver más" (también el de la tarjeta genérica) abre el detalle con el foco en su título, y "Volver a la bandeja" vuelve a leer la bandeja y lleva el foco a la tarjeta;
- "Ir a su tarjeta" lleva el foco a la tarjeta en la bandeja, con sus botones;
- si el paso se resolvió mientras se veía, al volver el foco va al título de la lista;
- una segunda lectura que falla esconde el paso leído antes, y "Reintentar" lo vuelve a leer;
- las funciones: el texto de la resolución (un paso pendiente, uno omitido, un estado desconocido, una hora que no es hora y una resolución nula), la etiqueta de cuatro estados, `approvalFromOf` y `stepPath`.

**Recorrido E2E:** en el paso 13 de `web-jornada.spec.ts`, RH abre el detalle del paso pendiente de la contrapropuesta (su título, "Pendiente" e "Ir a su tarjeta") y, después de rechazarlo por la API, lo abre otra vez ("Rechazada", "Ya la resolviste tú el …" y sin "Ir a su tarjeta"), con axe (TST-111) y captura a 360 y 1 280 px las dos veces. Sigue decidiendo por la API hasta 4f-3a-2, porque el detalle todavía no decide (`SUPUESTO` 130). La bandeja del administrador en `web-admin.spec.ts` (paso 19) sigue vacía; no se inventan datos.

**Mutaciones manuales de 4f-3a-1.** Cada una se aplicó sobre lo confirmado, dejó al menos una prueba en rojo y se revirtió con `git checkout`:

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M116 | **`byYou` ignorado** | 1 (`says who resolved a step resolved by whoever reads it…`) |
| M117 | **Sin `by` se nombra a alguien** | 3 (`…rejected by someone who is no longer a member…`, `…passed to another person by the system…` y `says nobody without a resolution`) |
| M118 | **Una cancelación nombra a quien la API da** | 2 (las dos de un paso cancelado) |
| M119 | **"Ir a su tarjeta" sin mirar el estado** | 1 (`…cancelled and when, and offers nothing`) |
| M120 | **El 404 como un error más** | 1 (`says it found no step…`) |
| M121 | **El 401 como un error más** | 1 (`asks to sign in again…`) |
| M122 | **Lo leído antes sigue a la vista tras un error** | 1 (`hides what it read before…`) |
| M123 | **El título no toma el foco** | 3 (`reads the step again from its error…` y 2 más) |
| M124 | **El nombre de "Ver más" al revés** | 3 (`opens the page of a step from its card…` y 2 más) |
| M125 | **De vuelta, el foco siempre al título de la lista** | 2 (`…gives the focus back to the card` y `sends a step that waits to its card…`) |
| M126 | **De vuelta, el foco no espera la nueva lectura** | 1 (`gives the focus to the title of the list…`) |
| M127 | **De vuelta, el foco no se mueve** | 3 (`…gives the focus back to the card` y 2 más) |
| M128 | **"Volver a la bandeja" no dice de qué paso** | 2 (`…gives the focus back to the card` y `gives the focus to the title of the list…`) |
| M129 | **"Ir a su tarjeta" no dice de qué paso** | 1 (`sends a step that waits to its card…`) |
| M130 | **"Reasignada" con la palabra de una cancelación** | 3 (los dos pasos reasignados y `shows the status Superseded…`) |
| M131 | **Las fechas y horas en UTC** | 9 (`shows a pending step…`, seis de los pasos resueltos y 2 de las funciones) |
| M132 | **La ruta del paso sin codificar** | 1 (`puts the id of a step in its address`) |
| M133 | **Una vuelta sin paso cuenta** | 1 (`reads an empty step`) |
| M134 | **Sin "Se aprobó con cambios"** | 1 (`…resolved by whoever reads it, with changes…`) |
| M135 | **La urgencia de un paso que ya no espera** | 7 (los siete pasos resueltos) |
| M136 | **"Escalada a ti" en un paso que ya no espera** | 7 (los siete pasos resueltos) |
| M137 | **El estado sin su etiqueta** | 8 (`shows a pending step…` y los siete pasos resueltos) |

Ninguna mutación sobrevivió.

**Sin acreditar:** RF-INC-012 y los RF de UX-052 se acreditan en 4n y con sus tipos. Faltan decidir desde el detalle (4f-3a-2; `SUPUESTO` 130 lo deja incompleto hasta entonces) y lo de 4f-3b. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas no llevan ids de CA.

**Base:** la rama sale de `main` con 4g-2 (`dfe00119`, #489).

### Decidir desde el detalle (parte 4f-3a-2)

"Aprobar" y "Rechazar" en el detalle de un paso que espera, en lugar de "Ir a su tarjeta" (`SUPUESTO` 130). Usa `POST /approvals/{stepId}/approve` y `/reject` tal como están. Solo cambian la web, sus textos y el paso 13 del recorrido E2E: ni la API, ni `openapi/v1.json`, ni el cliente, ni la base.

| Qué | Dónde | Cómo |
|---|---|---|
| La decisión compartida | `pages/approvals/decision.tsx`, `approvals.ts` (`DecidableStep`, `subjectOf`) | Sale de la bandeja sin cambiar lo que hace: `useDecision` (`If-Match`, `Idempotency-Key`, el borrador tras un 401 y el resultado), `useKeptRejection`, `DecisionRefusal` y `RejectDialog`. La bandeja conserva lo suyo: la tarjeta que sale, la nueva lectura y el foco. |
| Decidir | `ApprovalStepPage.tsx` | Los botones, con los nombres de la tarjeta, solo si el paso espera, la web lee su tarjeta y `allowedActions` los trae. Tras cualquier respuesta, el detalle vuelve a leer el paso (`SUPUESTO` 131). |
| Foco y anuncios | `ApprovalStepPage.tsx` | El resultado, en una región `status` con nombre; mientras se manda, "Registrando tu decisión…"; el foco, al resultado (`SUPUESTO` 132). |
| Borrador | `decision.tsx` (`useKeptRejection`), `ApprovalStepPage.tsx` | El de la bandeja; el detalle solo toma el de su paso (`SUPUESTO` 133). |
| Textos | `packages/i18n/src/es-MX.ts` | `page.approvals.detail`: `sending`, `applied` y `refused`. Salen `decideInInbox` y `toCard`. |
| Recorrido E2E | `tests/e2e/specs/web-jornada.spec.ts`, paso 13 | RH rechaza la contrapropuesta desde el detalle, en lugar de hacerlo por la API. |

**Contra 07 y 09.** UX-052 pide "Aprobar" y "Rechazar (motivo obligatorio)": están, con la lógica de la tarjeta. Un 409 `RequestAlreadyResolved` dice quién resolvió el paso, ya leído otra vez, como pide UX-052; 4f-1b no podía, porque no tenía la lectura de un paso. "Aprobar con otro valor" y "Reasignar" son de 4f-3b.

**Pruebas:** `ApprovalStep.test.tsx` pasa de 16 a 31. Su `fetch` falso ahora decide un paso solo con su `etag` vigente, como la API, y puede retener una respuesta. Las de 4f-3a-1 siguen, salvo "Ir a su tarjeta", que ya no existe; la del paso pendiente ahora pide los dos botones. Las 27 de `Approvals.test.tsx` siguen en verde, sin cambios, también con la decisión compartida.

- aprobar manda `If-Match`, una llave UUID y `{ "comment": null, "changes": null }`, vuelve a leer el paso, dice "Aprobada: …" con el foco en el resultado y muestra "Ya la resolviste tú…" sin botones;
- rechazar manda el comentario recortado;
- tras una respuesta perdida o un 409 `Conflict` con `Retry-After`, "Intentar de nuevo" manda la misma llave y el mismo comentario, con el foco en el resultado;
- mientras se manda otra vez, el resultado dice "Registrando tu decisión…" con el foco y los botones ocupados;
- un 412 vuelve a leer el paso, y el intento siguiente usa otra llave;
- un 409 `RequestAlreadyResolved` vuelve a leer el paso y dice "Esta solicitud ya la resolvió Roberto Ruiz el …";
- un 404 (que vuelve a leer), un 403 `ConflictOfInterest` y un 422 `IdempotencyKeyReused` con su código dicen su motivo, sin reintento;
- un 409 `Conflict` sin `Retry-After` dice que ya se había registrado y vuelve a leer el paso;
- un rechazo que recibe 401 guarda su comentario y lo dice; al volver, "Rechazar" se abre con él, sin enviar; se olvida si el paso ya no espera, aunque su lista de acciones diga otra cosa; el de otro paso se queda;
- después de aprobar desde el detalle, "Volver a la bandeja" lleva el foco al título de la lista, porque la tarjeta ya no está.

**Recorrido E2E:** en el paso 13 de `web-jornada.spec.ts`, RH ya no rechaza la contrapropuesta por la API: lo hace desde el detalle, con el mismo comentario. Abre el paso pendiente (su título, "Pendiente", "Aprobar" y "Rechazar"), abre "Rechazar", escribe el comentario y lo envía. La API responde 200; el resultado dice "Rechazada: la corrección de Persona Disputa E2E del …"; y el detalle, leído otra vez, dice "Rechazada" y "Ya la resolviste tú el …", sin botones. Hay axe (TST-111) y captura a 360 y 1 280 px del paso pendiente (con recarga), del diálogo con el comentario y del paso resuelto (sin recarga, con el resultado a la vista). Lo que sigue no cambia: Jornada.Worker aplica el rechazo a la corrección (`Rejected`). Es la primera vez que el recorrido decide desde la web, con `If-Match` e `Idempotency-Key`, contra la API real; la bandeja del administrador (paso 19) sigue vacía. La cabecera del archivo ya no dice que RH rechaza por la API.

**Mutaciones manuales de 4f-3a-2**, con las mismas reglas:

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M138 | **`If-Match` con `*`** | 14 (8 del detalle, como `approves with If-Match…`, y 6 de la bandeja) |
| M139 | **La llave sigue tras una respuesta final** | 6 (`reads the step again after a 412…` y 5 de la bandeja) |
| M140 | **Llave nueva tras cualquier error** | 4 (las dos del detalle `sends it again with the same key…` y las dos de la bandeja) |
| M141 | **Sin volver a leer el paso tras decidir** | 7 (`approves with If-Match…`, `…after a 409 RequestAlreadyResolved…` y 5 más) |
| M142 | **El foco no va al resultado** | 4 (`approves with If-Match…`, las dos de `sends it again…` y `…after a 409 RequestAlreadyResolved…`) |
| M143 | **El 409 no dice quién lo resolvió** | 1 (`…after a 409 RequestAlreadyResolved and says who resolved it`) |
| M144 | **El 404 de la decisión con el texto de la bandeja** | 1 (`says why a 404 decided nothing`) |
| M145 | **El 412 con el texto de la bandeja** | 1 (`reads the step again after a 412…`) |
| M146 | **Botones sin mirar el estado** | 1 (`…cancelled and when, and offers nothing`) |
| M147 | **Sin "Registrando tu decisión…"** | 1 (`says the decision is on its way…`) |
| M148 | **"Intentar de nuevo" no deja el foco en el resultado** | 1 (`says the decision is on its way…`) |
| M149 | **El detalle toma el borrador de otro paso** | 1 (`leaves the comment kept for another step to the inbox`) |
| M150 | **El borrador se abre en un paso que ya no espera** | 1 (`forgets without showing it a comment kept for its step…`) |
| M151 | **Un rechazo que recibe 401 no guarda el comentario** | 2 (la del detalle y la de la bandeja) |
| M152 | **La decisión compartida no avisa a la bandeja que empieza** (`onStart`) | 6 de la bandeja (`approves with one tap…` y 5 más) |
| M153 | **Al decidir se borra el borrador de cualquier paso** (lo que había antes de la revisión de #492) | 1 (`keeps the comment kept for another step when its own step is decided`) |
| M154 | **Al decidir no se borra ningún borrador** | 1 (`forgets the comment it kept for its step once that step is decided again`) |

Ninguna de estas sobrevivió. Una primera versión marcaba la bandeja como vieja después de decidir en el detalle (`invalidateQueries`); su mutación sobrevivió, porque la bandeja nunca se guarda como fresca (`staleTime` 0) y se vuelve a leer al volver. Ese código se quitó antes de este PR, y la prueba `gives the focus to the title of the list once the step was decided from its page` cubre la vuelta.

**Sin acreditar:** RF-INC-012 y los RF de UX-052 se acreditan en 4n y con sus tipos. Falta lo de 4f-3b. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas no llevan ids de CA.

**Base:** la rama salió de 4f-3a-1 (`96712769`). Cuando #490 se fusionó en `main` (`1b0bfa05`, con el mismo árbol), la rama se rebasó sobre `main` sin conflictos; solo cambiaron el Estado, esta línea, la base del tamaño y la de los comandos.

**Correcciones de la revisión de #492** (los dos MINOR, en un PR propio sobre `main` con #492, `0036cc60`):

- `decision.tsx` (`useDecision`, `onMutate`) borraba el borrador del rechazo de cualquier paso al empezar una decisión. En la bandeja no importaba, porque `useKeptRejection()` ya lo había tomado; en el detalle, aprobar un paso perdía el comentario de otro que el detalle deja para la bandeja (`SUPUESTO` 133). Ahora solo se borra el del paso que se decide. Dos pruebas nuevas en `ApprovalStep.test.tsx` (de 31 a 33): `keeps the comment kept for another step when its own step is decided` y `forgets the comment it kept for its step once that step is decided again`. Mutaciones M153 y M154.
- El `SUPUESTO` 131 nombraba el texto de la bandeja para dos respuestas que el detalle dice con los suyos: el 409 `RequestAlreadyResolved` cuya lectura sigue pendiente (`detail.refused.resolved`) y el 409 `Conflict` sin `Retry-After` (`detail.applied`). Ya los nombra.

### Aprobar con otro valor (parte 4f-3b-1)

"Aprobar con otro valor" en el detalle de un paso de una corrección que pidió el trabajador (09 UX-052, F-11; RN-187). Quien aprueba propone otro valor; la API retira la solicitud y crea con ese valor una corrección `PendingEmployee` ligada, que el trabajador acepta o rechaza (D14). Usa `POST /approvals/{stepId}/approve` con `changes` y `GET /employees/{employeeId}/workdays/{workdayDate}` tal como están. Solo cambian la web y sus textos: ni la API, ni `openapi/v1.json`, ni el cliente, ni la base, ni el recorrido E2E.

| Qué | Dónde | Cómo |
|---|---|---|
| La acción | `ApprovalStepPage.tsx` | "Aprobar con otro valor", entre "Aprobar" y "Rechazar", con el nombre de la persona y del día. Abre el formulario debajo de los botones y dice si está abierto (`aria-expanded`). Solo si el paso espera, `allowedActions` trae `ApproveWithChanges` y el tipo de corrección tiene un valor que proponer (`SUPUESTO` 134). |
| El formulario | `CounterProposal.tsx` | El título toma el foco. Un `fieldset` con su `legend` y los campos del tipo, con `FormField`, `FormErrorSummary` y los textos de la propuesta de RH (UX-055). Empieza con lo pedido (`SUPUESTO` 135). "Aprobar con este valor" y "Cancelar". |
| La zona | `CounterProposal.tsx` | Para una hora, lee el día del trabajador y toma la zona que el día trae (`knownZoneOf`, nunca `zoneOf`, que cae en la de la Ciudad de México); mientras tanto no muestra ninguna hora, y si no puede leerlo, o el día no trae zona, no deja proponer una (`SUPUESTO` 136). |
| Las revisiones | `counterProposal.ts` | Funciones puras: qué tipos admiten otro valor, qué campos lleva cada uno, con qué valores empieza, qué `changes` manda y qué revisa antes de mandar, como la API (`CorrectionApprovalValidator`). Usan las de la propuesta de RH (`corrections/proposal.ts`). |
| La decisión | `decision.tsx`, `approvals.ts` | `Attempt` gana la acción `ApproveWithChanges` con sus `changes`, que entran en la llave. El 400 y el 422 `CorrectionInvalidSequence` tienen su propio texto (`SUPUESTO` 137). |
| Textos | `packages/i18n/src/es-MX.ts` | `page.approvals.detail.counter`, `result.approvedWithChanges` y `refused.sequence`. |

**Contra 07 y 09.** 07 manda la contrapropuesta de una corrección como `changes: {"proposed": {…}}` (API-Approvals) y dice que la corrección pedida por el trabajador se aprueba desde la bandeja (API-Corrections); el `stepId` es el del paso, y el cuerpo es el que la API ya lee. UX-052 pide la acción "para correcciones" y la validación "distinta de la pedida": están. "Dentro del turno" no se revisa en una corrección (`SUPUESTO` 135). 07 dice que la respuesta trae el estado del sujeto y `deliveryDeferredUntil`; la de la API no los trae, así que la web no los dice (`PA-F2-004-48`).

**Pruebas:** `ApprovalStep.test.tsx` pasa de 33 a 49; `approvals.test.ts`, de 44 a 47; `counterProposal.test.ts` es nueva, con 14. Las 27 de `Approvals.test.tsx` siguen en verde, sin cambios. El `fetch` falso del detalle ahora contesta el día del trabajador y marca `withChanges` cuando la decisión trae `changes`.

- aprobar con otra hora abre el formulario con el foco en su título, lee el día, empieza con la hora pedida en la zona de la jornada, manda `If-Match`, una llave UUID y `{"comment": null, "changes": {"proposed": {"punchType": null, "occurredAt": "…", "workdayDate": null}}}`, dice "Aprobada con otro valor: …" con el foco en el resultado, y el detalle leído otra vez dice "Se aprobó con cambios." sin formulario ni botones;
- la hora se escribe en la zona de la jornada (Tijuana), no en la del navegador ni en la de la Ciudad de México;
- otro tipo y otra jornada se mandan sin leer el día;
- no se ofrece sin `ApproveWithChanges`, en una invalidación ni en una tarjeta que la web no lee;
- lo mismo que se pidió no se manda: el resumen de errores y el campo (con `aria-invalid` y `aria-describedby`) lo dicen, y el foco va al campo;
- "Cancelar" cierra sin mandar y devuelve el foco al botón;
- tras una respuesta perdida, "Intentar de nuevo" manda la misma llave y el mismo cuerpo; otro valor lleva otra llave;
- un 400 dice el mensaje del campo que da la API, y un 422 `CorrectionInvalidSequence` su texto; el formulario se queda con su valor;
- un 409 `RequestAlreadyResolved` cierra el formulario aunque la nueva lectura todavía diga pendiente;
- si el día no se lee, no se ofrece ninguna hora; "Leer otra vez" lo lee otra vez;
- en `counterProposal.test.ts`: los campos de cada tipo, los valores de inicio, los `changes` (la hora como instante de la zona) y cada revisión, también una hora que no existe en Tijuana el 14 de marzo de 2027, por el cambio de horario, y la hora pedida que se repite el 7 de noviembre de 2027, que se manda igual mientras no se cambie (revisión de #498);
- en `approvals.test.ts`: el 400 es `invalid`, el 422 `CorrectionInvalidSequence` es `sequence`, y `problemText` da los mensajes de los campos o el `detail`.

**Mutaciones manuales de 4f-3b-1**, con las mismas reglas:

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M155 | **La acción sin mirar `ApproveWithChanges`** (con `Approve`) | 1 (`is not offered when the API does not allow it`) |
| M156 | **Sin `changes`** (`changes: null` en la aprobación) | 5 (`approves with another time…`, `writes the time in the zone of the workday…`, las dos de `approves with another type/day…` y `sends another counterproposal with a new key…`) |
| M157 | **La llave sin `changes`** | 1 (`sends another counterproposal with a new key, after an answer that was lost`) |
| M158 | **El foco no va al resultado** de una contrapropuesta | 4 (`approves with another time…`, `sends the same counterproposal again…` y las dos de `says why a 400/422…`) |
| M159 | **Sin la revisión de "lo mismo que se pidió"** | 2 (`checks the value before sending it…` y `refuses what the person asked for…`) |
| M160 | **La hora en la zona de la Ciudad de México**, no en la del día | 1 (`writes the time in the zone of the workday…`) |
| M161 | **El 400 no es `invalid`** | 2 (`says why a 400 with the field of the counterproposal…` y `reads a 400 ValidationFailed… as invalid`) |
| M162 | **"Cancelar" no devuelve el foco** | 1 (`closes without sending and gives the focus back to its button`) |
| M163 | **El título del formulario no toma el foco** | 1 (`approves with another time…`) |
| M164 | **El formulario sigue abierto tras un 409 `RequestAlreadyResolved`** | 1 (`closes at once when the API says the step is no longer the person's…`) |

Ninguna sobrevivió. M164 sobrevivía con las primeras pruebas, porque el detalle leído otra vez ya no espera y esconde el formulario; la prueba `closes at once…` se agregó para cubrir que se cierra con la respuesta, sin esperar esa lectura.

**Sin acreditar:** RF-INC-012, RF-COR-002 a RF-COR-005 y los RF de UX-052 se acreditan en 4n y con sus tipos. Falta lo de 4f-3b-2. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas no llevan ids de CA.

**Base:** `main` con #493 (`3c7588f5`). Las preguntas de esta parte son `PA-F2-004-47` y `PA-F2-004-48`: del 43 al 46 los usa el PR de documentación #497.

### El alcance de RH, reasignar, el contexto y la línea de tiempo (parte 4f-3b-2)

Lo que faltaba de UX-051 y UX-052 en la web: para RH, el filtro de alcance y "Reasignar" (A-4, RN-205; la operación de 4d-2, §9); para todos, el panel de contexto por tipo y la línea de tiempo completa. Usa tal como están `POST /approvals/{stepId}/reassign` (4d-2), `GET /approvals/{stepId}` (4f-2), `GET /corrections/{correctionId}`, `GET /punches/{punchId}`, `GET /work-sites` y `GET /employees`. Solo cambian la web y sus textos: ni la API, ni `openapi/v1.json`, ni el cliente, ni la base, ni el recorrido E2E.

| Qué | Dónde | Cómo |
|---|---|---|
| Filtro de alcance | `ApprovalsPage.tsx` (`Count`), `approvals.ts` (`SCOPE_FILTER_PERMISSIONS`, `useSitePeople`) | "Centro actual del trabajador", con "Todo mi alcance" y los centros por nombre (`useWorkSiteOptions` de UX-071), para quien tiene `Approval.Reassign`, `Organization.View` y `Organization.Manage` sobre otros. Un centro lee todas las páginas de sus personas y deja solo sus pasos; los contadores cuentan sobre lo que deja. Mientras falta una página de la bandeja o de las personas, no muestra tarjetas del centro, los contadores dicen "…" ("contando") y no dice que no hay solicitudes. Si la lectura falla, el filtro se queda, sin tarjetas, con una `alert`, "Leer otra vez" y "Ver todo mi alcance". Perder los permisos, otra persona u otro tenant olvidan el centro, y las personas leídas se guardan bajo el tenant y la persona (`SUPUESTO` 183, `PA-F2-004-61` resuelta). |
| "Reasignar" en la tarjeta | `ApprovalsPage.tsx` (`ApprovalCard`), `approvals.ts` (`reassignFromOf`) | Para quien tiene `Approval.Reassign`, un enlace "Reasignar" con el nombre de la persona, que abre el detalle con el formulario abierto (`SUPUESTO` 184). |
| "Reasignar" en el detalle | `reassign.tsx` (`useReassign`, `ReassignForm`, `ReassignRefusal`, `reassignFailure`), `ApprovalStepPage.tsx` | En un paso pendiente, para quien tiene `Approval.Reassign` (`PA-F2-004-40`, opción (a)), aunque la web no lea su tarjeta. El formulario dice que pasa a RH del alcance (`PA-F2-004-60`) y pide el motivo del catálogo; manda `If-Match` e `Idempotency-Key`. Su resultado va en su propia región `status`, que toma el foco; el paso se vuelve a leer y un enlace lleva al nuevo (`SUPUESTO` 185). |
| Panel de contexto | `StepContext.tsx` (`useStepSubject`, `StepContextPanel`), `corrections/CorrectionPage.tsx` (`evidenceOf`, ahora exportada) | Una corrección, con `Correction.View`: registrado, vigente y propuesto (`Values` de UX-072, con la evidencia de su registro con `Punch.View`), el motivo con su texto y "Ver la corrección completa". Sin el permiso, un 404, otro error u otro tipo: lo dice, sin inventar nada (`SUPUESTO` 186). |
| Línea de tiempo | `StepContext.tsx` (`timelineOf`, `StepTimeline`) | Los pasos de la corrección y los del paso (empezó a esperar, "Se escaló" sin hora, cómo dejó de esperar), en el orden de su hora (`SUPUESTO` 187). |
| Textos | `packages/i18n/src/es-MX.ts` | `page.approvals.filters` (el centro), `page.approvals.detail.context`, `.timeline` y `.reassign`. |

**Contra 07 y 09.** UX-051 pide para RH "filtro de alcance y acción Reasignar" y UX-052 el panel de contexto por tipo y la línea de tiempo ("creada, escalada"): están, con estas diferencias:

- 09 no dice por qué filtra el filtro de alcance y la bandeja no trae el centro: es por el centro de hoy, en el navegador (`SUPUESTO` 183, `PA-F2-004-61`).
- "Reasignar" está en el detalle; la tarjeta lleva a él, porque pide un motivo. Desde la web solo se pasa a RH del alcance (`SUPUESTO` 184, `PA-F2-004-60`).
- `allowedActions` no dice si quien lee puede reasignar: la web lo ofrece con el permiso de la sesión y la API decide (`PA-F2-004-40`, opción (a)).
- El panel de contexto solo existe para una corrección, el único tipo de hoy: "registrado vs. propuesto, evidencia". Los demás llegan con su tipo (`SUPUESTO` 117 y 186).
- "Escalada" no tiene hora hasta 4j (`SUPUESTO` 187).

No se cambiaron 07 ni 09; las propuestas están en §17.

**Pruebas:** `apps/web/src/pages/approvals/ApprovalHr.test.tsx` es nueva, con 22; monta la app con su router contra una API falsa que reasigna como la API (con el `etag` vigente, el paso viejo queda `Superseded` y uno nuevo espera a RH; si no, 412) y contesta la corrección, su registro, los centros y sus personas. `approvals.test.ts` pasa de 50 a 66. Las de `ApprovalStep.test.tsx` (49), `Approvals.test.tsx` (27) y `counterProposal.test.ts` (14) siguen en verde, sin cambios.

- el panel de una corrección: registrado y propuesto ("(estimada)"), el motivo con su texto y el enlace a la corrección; la línea de tiempo con "Solicitada por el trabajador" (quién, cuándo y su evidencia), "Empezó a esperar una decisión (nivel 1)" y "Se escaló", en ese orden;
- un paso aprobado termina su línea de tiempo con "Se aprobó", quién y cuándo, y no ofrece "Reasignar";
- un jefe sin `Correction.View` no pide la corrección y el panel lo dice; tampoco ve "Reasignar". Otro tipo dice que no tiene contexto, no pide nada y sí ofrece "Reasignar";
- una corrección que no se pudo leer ofrece "Leer otra vez", y una fuera del alcance (404) lo dice sin reintento;
- reasignar: el formulario toma el foco; sin motivo no se manda y el error toma el foco; con motivo manda `{"assignee": "HrOfScope", "reasonCode": "WrongApprover", "userId": null}`, `If-Match` y una llave UUID, dice "Reasignada: …" con el foco en su resultado, vuelve a leer el paso ("Pasaste tú esta solicitud a otra persona…", sin botones) y enlaza el paso nuevo;
- tras una respuesta perdida, "Intentar de nuevo" manda la misma llave; un 403 `ConflictOfInterest` deja el formulario abierto sin reintento, y lo siguiente lleva otra llave;
- un 409 `InvalidStateTransition` cierra el formulario, lo dice y vuelve a leer, con el foco en el resultado; un 412 lo dice y vuelve a leer;
- "Cancelar" cierra sin mandar y devuelve el foco al botón;
- "Reasignar" de una tarjeta abre el detalle con el formulario y su título con el foco; no está en las tarjetas de un jefe;
- seguir «Ver la solicitud reasignada» muestra el paso nuevo sin el resultado ni los formularios del anterior, con el foco en su título (MAJOR 5060044634);
- el filtro (`PA-F2-004-61`): los centros por nombre; uno deja solo sus tarjetas, con `workSiteId` en la lectura y sus contadores; "Todo mi alcance" las vuelve a mostrar. Si la lectura de otro centro falla, con uno ya elegido, el filtro se queda sin tarjetas, con la `alert`, "Leer otra vez" y "Ver todo mi alcance". Con la segunda página de la bandeja retenida, el centro cuyo único paso está en ella no muestra tarjetas, ni da contadores ("…"), ni dice que no hay solicitudes; las personas de un centro se leen por todas sus páginas; un cambio de adscripción se sigue al volver a leer; quitar `Organization.Manage` quita el filtro y olvida el centro, y devolverlo empieza en "Todo mi alcance"; otro tenant olvida el centro y no usa las personas que leyó el anterior; un jefe no lo ve y no se piden centros ni personas;
- en `approvals.test.ts`: cada respuesta de la reasignación (13), cuándo se abre el formulario desde la tarjeta, el orden de la línea de tiempo con una línea sin hora, y "Tú" en quién resolvió.

**Mutaciones manuales de 4f-3b-2.** Cada una se aplicó sobre lo confirmado, dejó al menos una prueba en rojo y se revirtió con `git checkout`:

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M165 | **Sin filtro de alcance** (el centro no filtra) | 2 (las dos del filtro que eligen un centro) |
| M166 | **Si la lectura del centro falla, se muestra todo el alcance** (lo anterior a `PA-F2-004-61`) | 2 (`keeps the filter when the people of a site cannot be read…` y `shows the whole scope when it is chosen…`) |
| M167 | **Reasignar con `If-Match: *`** | 2 (`passes a step to HR of the scope…` y `sends it again with the same key…`) |
| M168 | **Llave nueva tras una respuesta perdida** | 1 (`sends it again with the same key…`) |
| M169 | **La reasignación no vuelve a leer el paso** | 3 (`passes a step to HR of the scope…`, `…409 InvalidStateTransition…` y `…changed meanwhile…`) |
| M170 | **Sin motivo obligatorio** | 1 (`passes a step to HR of the scope…`) |
| M171 | **Sin "Se escaló" en la línea de tiempo** | 2 (`shows what was recorded…` y `reads no correction without Correction.View…`) |
| M172 | **La línea de tiempo sin los pasos de la corrección** | 3 (`shows what was recorded…`, `ends the timeline…` y `puts every line in the order of its time…`) |
| M173 | **La línea de tiempo sin ordenar** | 1 (`puts every line in the order of its time…`) |
| M174 | **"Reasignar" sin `Approval.Reassign`** | 1 (`reads no correction without Correction.View…`, el jefe) |
| M175 | **La corrección se lee sin `Correction.View`** | 1 (`reads no correction without Correction.View…`) |
| M176 | **El enlace de la tarjeta no abre el formulario** | 1 (`opens from "Reasignar" on a card…`) |
| M177 | **La reasignación no lleva el foco a su resultado** | 2 (`passes a step to HR of the scope…` y `…409 InvalidStateTransition…`) |
| M178 | **El 409 `InvalidStateTransition` como un error más** | 2 (`…409 InvalidStateTransition…` y su lectura en `approvals.test.ts`) |
| M179 | **El detalle sin `key` por paso** (MAJOR 5060044634) | 1 (`passes a step to HR of the scope…`, que sigue el enlace) |
| M180 | **Los contadores sin la marca de "contando"** | 2 (`keeps the filter…` y `gives no counter as a total…`) |
| M181 | **Otra persona u otro tenant no olvidan el centro** | 1 (`forgets the site chosen, and the people read, for another tenant or person`) |
| M182 | **Perder los permisos no olvida el centro** | 1 (`forgets the site chosen when the permissions of the filter are taken away`) |
| M183 | **Las personas del centro sin el tenant y la persona en su llave** | 1 (`…for another tenant or person`) |
| M184 | **"No hay solicitudes con estos filtros" sin esperar a leer todo** | 2 (`keeps the filter…` y `gives no counter as a total…`) |
| M185 | **Completo sin esperar las páginas de la bandeja** | 1 (`gives no counter as a total…`) |

Ninguna sobrevivió.

**Inventario D56:** no hay tabla, columna ni dato personal nuevo. La web no guarda nada en el navegador: el filtro guarda en memoria los ids de las personas del centro, y la reasignación no deja borrador. Nada va a registros ni telemetría.

**Sin acreditar:** RF-INC-012, RF-COR-004 y los RF de UX-051 y UX-052 se acreditan en 4n y con sus tipos; A-4 y RN-205 siguen sin cerrarse (faltan el aviso de 4i y la ruta multinivel). Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y las pruebas no llevan ids de CA.

**Base:** `main` con #540 (`531cc191`). Las preguntas de esta parte son `PA-F2-004-60` y `PA-F2-004-61`, después de la 59 de 4h-2b-3b; los `SUPUESTO`, del 183 al 187.

## 13. Rutas configurables: esquema, lectura canónica, validación, siembra y resolución (parte 4h-1)

**Por qué se parte 4h.** 4h (RF-ADM-009) junta la tabla con sus vigencias, la forma canónica de `LevelsJson` y `EscalationJson`, la validación de las clases de nivel, la siembra de los doce `SubjectKind`, la ruta más específica por alcance, `/approval-routes`, `GET /employees/{id}/approval-preview` y el `ALTER COLUMN DueAtUtc NULL` con `dueAt` anulable en `openapi/v1.json` y los clientes. Junto pasaba de 1 500 líneas, así que se parte en dos PR (`SUPUESTO` 138):

- **4h-1** (este PR): todo lo que no tiene API. `req.ApprovalRoute` con su vigencia, RLS y EF; la lectura y escritura canónica hacia `RouteConfiguration`, `RouteDefinition` y `EscalationRule`; el modo `NoticeOnly`; las clases de nivel cerradas (`PA-F2-004-50`) con la referencia de `PunchCorrection` (`PA-F2-004-43`) y los opcionales de `PA-F2-004-44`; la validación de `EscalationJson` (como máximo dos escalamientos de RN-203, `NoticeOnly` solo en `MedicalLeave`); la siembra idempotente de los doce `SubjectKind` como servicio; y la ruta más específica (`PolicyGroup` > `Employer` > `Tenant`).
- **4h-2:** `/approval-routes` (`GET`, `POST`, `PUT /{id}` con versión nueva, cierre de la anterior, vigencias sin traslape, el `userId` de un `SpecificUser` del tenant y `appliesAfterCutover: true` antes de la marca del corte), `GET /employees/{id}/approval-preview`, quién llama a la siembra (el alta de un tenant y un job idempotente por tenant para los que ya existen, con el contexto de tenant en cada uno), el `ALTER COLUMN DueAtUtc NULL` de `req.ApprovalStep` con `dueAt` anulable en los tres esquemas de aprobaciones de `openapi/v1.json` y los clientes regenerados, y el contrato y TST-050.

Nada se conecta a la apertura de un flujo: según el plan (§1, 4i), `OpenApprovalConsumer` congela la ruta con `ApprovalRoutes.Freeze` en 4i. El código de 19h no cambia y ningún paso nace `NoticeOnly`.

| Qué | Dónde | Cómo |
|---|---|---|
| `req.ApprovalRoute` (06 ENT-ApprovalRoute) | `Persistence/ApprovalRouteRecord.cs`, `RequestsDbContext.ConfigureApprovalRoute` | Las columnas de 06 y el bloque `[C]`: `SubjectKind` vc(32) y `ScopeType` vc(16) con colación binaria, `ScopeId` (nulo solo en `Tenant`), `LevelsJson`, `EscalationJson`, `Version`, `ValidFrom` y `ValidTo` (`date`, `[ValidFrom, ValidTo)`). CHECK: los doce tipos, los tres alcances, `ScopeId` según el alcance, `Version >= 1`, `ValidTo > ValidFrom`, `LevelsJson` arreglo de objetos (`ISJSON` y `LIKE N'[[]{%}]'`) y `EscalationJson` objeto (`ISJSON(…, OBJECT)`). Índices únicos por tipo y alcance (sin el filtro que EF agrega a una columna anulable, para que el tenant también cuente): uno por `Version` (el UQ de 06), uno por `ValidFrom` y uno filtrado de la versión abierta (`ValidTo IS NULL`). Que dos versiones no se traslapen lo cuida la aplicación en 4h-2, que cierra la anterior en la misma transacción (`SUPUESTO` 145). |
| Clase y RLS | `db/security/table-classes.json`, `TestDatabase.Classification`, `010_rls.sql` (sin cambios) | `ContentImmutable` con `ValidTo`, `UpdatedAtUtc` y `UpdatedByUserId` como columnas mutables, como `org.PolicyValue` (06 §5.1). EF declara `TR_ApprovalRoute_ContentImmutable`. La política de RLS la cubre por introspección (tiene `TenantId`), EF le pone el filtro de tenant y `TenantStampingInterceptor` escribe el tenant. Ningún `IgnoreQueryFilters`. |
| Inventario (D56) | `Compliance/Retention/PersonalDataInventory.cs` | `Configuration` entre las tablas sin datos de un titular (`SUPUESTO` 145). |
| Migración | `Persistence/Migrations/20261225112935_ApprovalRoutes.cs` (`internal`) | Solo _expand_: `CreateTable` y tres `CreateIndex`; su `Down` borra la tabla. |
| Forma canónica | `Domain/Approvals/RouteJson.cs` | `WriteLevels` y `WriteEscalation` dan un texto por valor (el orden de las propiedades de 06, sin espacios) y `ReadLevels` y `ReadEscalation` solo leen ese texto: otro orden, espacios, otra caja, propiedades de más o de menos, un umbral no entero, un `userId` en mayúsculas, una ventana como `"PT60M"` o una anticipación como `"PT1H"` dan `null`, nunca una excepción (`SUPUESTO` 140). Cada duración tiene la forma que 06 le da a su campo: `window` en horas (`PT48H`) y `leadBeforeStart` en minutos (`PT60M`), así que se lee tal cual el ejemplo de 06. `PolicyReference` lleva `"policy"`; `NoticeOnly` es `{"mode":"NoticeOnly","notify":"HrOfScope"}`. |
| Configuración de una ruta | `Domain/Approvals/RouteConfiguration.cs` | `LevelAssignee` (los cuatro de `ApproverKind` más `PolicyReference`), `ConfiguredLevel`, `RouteScopeType` y `RouteConfiguration` con `ToDefinition`, que da la `RouteDefinition` de 4a con la referencia resuelta por quien congela (`SUPUESTO` 139). |
| `NoticeOnly` | `Domain/Approvals/ApprovalEscalations.cs` | `EscalationMode` y `EscalationRule.NoticeOnly(notify)`: sin plazo, reloj, destinos ni anticipación; `DueAfter` da `null` (nada vence) y `ApprovalEscalations.Evaluate` no encuentra destino (`SUPUESTO` 146). El constructor de 4a sigue siendo el de `Escalation`, con plazo positivo. |
| Clases de nivel y validación | `Domain/Approvals/RouteRules.cs` | Por tipo, los niveles obligatorios de 02 §5.3 en orden y sin `when` (jefe y RH en `Leave`, RH en `MedicalLeave`, la referencia a `Correction.employee_request_approver` en `PunchCorrection`, el jefe directo en los demás) y, como mucho, el opcional de `PA-F2-004-44` en el nivel siguiente, con su `assignee` (RH en `Justification` y `Vacation`; jefe del jefe, RH o usuario específico en `Overtime` y `OvertimeRatification`) y un umbral entero del catálogo de su tipo (`SUPUESTO` 141). Todo lo demás es una `RouteViolation` con su campo (`levels[2]`, `escalation.mode`…): un nivel fuera de las dos clases, un obligatorio que falta, cambia de `assignee` o lleva `when`, la referencia fuera del nivel 1 de `PunchCorrection`, `NoticeOnly` fuera de `MedicalLeave` o `Escalation` en ella, un plazo no positivo, de 0 o más de `MaxEscalations` (2, RN-203) destinos o repetidos o fuera de `ManagerOfManager` y `HrOfScope`, y una anticipación negativa o fuera de los tres permisos (`SUPUESTO` 142). |
| Siembra | `Domain/Approvals/RouteDefaults.cs`, `Approvals/ApprovalRouteCatalog.SeedDefaultsAsync` | Las doce rutas de alcance `Tenant` con sus niveles obligatorios y los plazos, relojes, destinos y anticipaciones de RN-203; `MedicalLeave` con `NoticeOnly`. El servicio inserta, como versión 1 desde la fecha que recibe y sin fin, la ruta de cada tipo que no tiene ninguna versión de alcance `Tenant`, y no toca las demás: volver a correrla no cambia nada (`SUPUESTO` 143). |
| Ruta más específica | `RouteScopes.MostSpecific` (en `RouteDefaults.cs`), `ApprovalRouteCatalog.FindAsync` | De las versiones del tipo vigentes en la fecha de creación, la de un grupo de políticas del trabajador, si no la de su razón social y si no la del tenant; entre varios grupos, la prioridad más alta y luego el id menor, como RN-220. `FindAsync` recibe `EmployeePlacements` (el contrato de Organization) y falla cerrado si la fila elegida no tiene los textos canónicos (`SUPUESTO` 144). |

**Pruebas:**

- `RouteJsonTests` (44, `tests/Jornada.Modules.Requests.Tests/Approvals/`): los textos de 06 de ida y vuelta (un umbral, un usuario específico y la referencia de `PunchCorrection`); las dos formas de `EscalationJson`, con la anticipación como `PT60M` y el aviso que nunca vence; los ejemplos literales de 06 (el de `EscalationJson` y el de un permiso con `"leadBeforeStart":"PT60M"`) leídos y reescritos igual; cinco ventanas y cuatro anticipaciones; 17 textos de niveles y 14 de escalamiento que no son canónicos (entre ellos `"leadBeforeStart":"PT1H"`); lo que nunca se escribe.
- `RouteRulesTests` (8): las doce rutas sembradas pasan la validación, solo con niveles obligatorios, y sus textos (`Leave` con jefe y RH sin `when`, `MedicalLeave` con `NoticeOnly`, `PunchCorrection` con la referencia, los plazos de RN-203); un opcional solo con un umbral del catálogo (y el de `Justification`, que no tiene, nunca se activa); fuera de las dos clases y los obligatorios que faltan, cambian o llevan `when` (`PA-F2-004-50`); la referencia solo en el nivel 1 de `PunchCorrection` y resuelta al congelar; `NoticeOnly` solo en `MedicalLeave` y ningún plazo en ella; como máximo dos escalamientos sin repetir y la anticipación solo en los tres permisos; RF-ADM-009 CA2 en la parte pura (12 días pasan por el jefe y RH, 10 solo por el jefe); la precedencia `PolicyGroup` > `Employer` > `Tenant`, la prioridad, el desempate y que la ruta de otra razón social o de otro grupo no aplica. `Jornada.Modules.Requests.Tests` pasa de 232 a 284.
- `ApprovalRouteSchemaTests` (4, SQL Server en Testcontainers): 5 formas aceptadas y 11 rechazadas con 547, los tres índices únicos con 2601, los nombres de los CHECK, el trigger igual al que declara EF y la clase igual en el producto y en las pruebas; el rol de la aplicación cierra una versión (`ValidTo`, `UpdatedAtUtc`, `UpdatedByUserId`), y cambiar sus niveles, su escalamiento, su inicio o su versión le da 230, borrarla 229, y al dueño de la base el trigger le da 51001; RLS: A no escribe una ruta de B (33504), B no la ve, no la escribe ni la cierra, y sin contexto no se ve nada; la siembra en A inserta 11 (A ya tenía su ruta de vacaciones, que se conserva), otra vez 0, y en B 12, con los textos de `RouteDefaults`, la fecha recibida y sin autor; el filtro de EF (`[TenantId] = @…`); `FindAsync` da la ruta de la razón social mientras la del grupo no está vigente, la del grupo desde su fecha, la del tenant a quien no pertenece a ninguno, ninguna antes de la fecha de la siembra, y en B nunca las de A; y el texto sembrado de `LateArrivalPermission`, literal, con `"leadBeforeStart":"PT60M"`.
- En verde y sin cambios (122 casos en las clases de integración que tocan `req`): `MigrationsModelTests`, `RlsCoverageTests`, `AppendOnlyTests`, `DatabasePermissionsTests`, `RetentionInventoryTests`, `ApprovalStepSchemaTests`, `ApprovalDelegationSchemaTests`, `ApprovalEscalationSchemaTests`, `ApprovalInboxTests`, `ApprovalDecisionTests`, `ApprovalManagerChangeTests`, `ApprovalReassignTests`, `ApprovalDetailTests`, `ApprovalApplicationTests` y `ArcoAccessExportTests`; `Jornada.Api.Tests` (316, con el gate de D56), `Jornada.ArchitectureTests` (241), `Jornada.Modules.Compliance.Tests` (503) y `Jornada.Repo.Tests` (42).

**Mutaciones manuales** (cada una con copia de respaldo, aplicada, con su prueba en rojo, restaurada y comparada con `cmp`):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | `req.ApprovalRoute` fuera de la política de RLS (`010_rls.sql`): **una ruta sin aislamiento de tenant** | 4 de 4 (`ApprovalRouteSchemaTests`: el gate de cobertura del migrador rechaza la base) y 1 de 9 (`RlsCoverageTests`) |
| M2 | La ruta menos específica gana (`OrderBy` en lugar de `OrderByDescending` del alcance) | 1 de 8 (`RouteRulesTests`, la precedencia) |
| M3a | Sin el tope de `MaxEscalations` (solo él) | 0: mutante equivalente. Con dos destinos posibles y sin repetidos, un tercero siempre es un repetido; el tope queda como la regla explícita de RN-203 |
| M3b | Sin el tope ni el rechazo de los repetidos: **un tercer escalamiento** | 1 de 8 |
| M4 | Sin el rechazo de `NoticeOnly` fuera de `MedicalLeave`: **un tipo con plazo de RN-203 sin escalamiento** | 1 de 8 |
| M5 | La siembra inserta las doce rutas aunque el tenant ya tenga la suya: **sobrescribe o duplica** | 1 de 4 (`ApprovalRouteSchemaTests`) |
| M6 | La lectura acepta un texto que no es el canónico | 9 de 37 (`RouteJsonTests`) |
| M8a | La anticipación se lee con la forma de la ventana (acepta `PT1H` y rechaza el `PT60M` de 06) | 2 de 44 (`RouteJsonTests`, el ejemplo literal de 06) |
| M8b | La anticipación se escribe `PT1H` | 3 (2 de `RouteJsonTests` y 1 de `RouteRulesTests`, el texto sembrado) |
| M7 | La referencia de `PunchCorrection` admite otro primer aprobador | 1 de 8 |

**Sin acreditar:** RF-ADM-009 no se acredita (06: la siembra no lo acredita; faltan la API y la vista "¿a quién llegaría?", y queda la brecha de configuración de `ManagerOfManager` y `SpecificUser` de `PA-F2-004-50`), ni RN-200, RN-203 o RN-204 de punta a punta: nada abre todavía un flujo con estas rutas. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`; las pruebas no llevan id de CA ni `Trait` de TST, y se nombran por su regla (`RN_200_…`, `PA_F2_004_44_…`, `RF_ADM_009_CA2_…` solo en la parte pura) o por el requisito de seguridad ya registrado (`SEC_002_…`).

**Limitación registrada (06, «Sin umbral aplicable»):** el catálogo de `Justification` no tiene un dato aplicable, así que su RH opcional no se puede activar (`SUPUESTO` 141, `PA-F2-004-52`).

### API de las rutas (parte 4h-2a)

**Qué entra.** `/approval-routes` de 07 API-Admin-Policies (fila "ADM", K en el alta, E en la versión nueva) sobre la tabla de 4h-1, y el MINOR 5054822198 de la revisión de #532. Queda para 4h-2b: `approval-preview`, quién llama a la siembra y el `ALTER COLUMN DueAtUtc NULL` (`SUPUESTO` 147). Nada se conecta todavía a la apertura de un flujo (4i): una ruta guardada aquí no cambia ningún paso.

| Qué | Dónde | Cómo |
|---|---|---|
| MINOR 5054822198 (#532) | `Domain/Approvals/RouteJson.cs`, `Domain/Approvals/RouteRules.cs` | `RouteRules.Validate` rechazaba solo lo que la regla de negocio prohíbe, y `RouteJson` podía no escribir (o no leer de vuelta) lo que pasaba: un umbral mayor que `int.MaxValue`, una ventana con segundos o de más de 999 999 horas, una anticipación con segundos o de más de 999 999 minutos. Ahora los límites viven en `RouteJson` (`IsWritableThreshold`, `IsWritableWindow`, `IsWritableLead` y `MaxDurationComponent`), el escritor lanza `ArgumentException` fuera de ellos y la validación los aplica antes, con su campo (`levels[i].when`, `escalation.window`, `escalation.leadBeforeStart`). Toda ruta que la validación acepta se escribe y se lee de vuelta igual (`SUPUESTO` 156). |
| Contrato | `Approvals/ApprovalRouteEndpoints.cs` | `GET /api/v1/approval-routes` (`ApprovalRoutes_List`; filtros `subjectKind`, `scopeType`, `scopeId`, `date`; cursor y `limit` de 07 §1.5), `POST /api/v1/approval-routes` (`ApprovalRoutes_Create`, `Idempotency-Key`, 201 con `Location` y `ETag`) y `PUT /api/v1/approval-routes/{routeId}` (`ApprovalRoutes_CreateVersion`, `If-Match`, 200 con `ETag`). Las tres con `Policy.Configure` (solo ADM, `SUPUESTO` 151), `x-sec` SEC-002, SEC-003, SEC-028 y SEC-029, sin `x-rf` (RF-ADM-009 no se acredita) y textos en español. |
| Forma del cuerpo y de la respuesta | `Approvals/ApprovalRouteCommands.cs` (`ApprovalRouteDraft`, `ApprovalRouteVersionDraft`, `ApprovalRouteLevel`, `ApprovalRouteEscalation`, `ApprovalRouteView`, `ApprovalRoutePage`) | Los niveles y el escalamiento van como objetos con la forma de 06 ENT-ApprovalRoute (no como texto); los vocabularios por su nombre exacto; un miembro desconocido es 400. La respuesta da la versión con sus niveles y su escalamiento ya canónicos (`PT2880M` vuelve como `PT48H`, `PT1H` de anticipación como `PT60M`), su vigencia `[validFrom, validTo)`, `appliesAfterCutover`, `note` y `etag` (`SUPUESTO` 148 y 152). |
| Validación | `ApprovalRouteRules.Read`, `CreateApprovalRouteValidator`, `CreateApprovalRouteVersionValidator` | Primero la forma (cada campo con su ruta: `levels[1].assignee`, `escalation.window`…), luego `RouteRules.Validate` de 4h-1 con el tipo del cuerpo o, en una versión nueva, el de la serie. El alcance y su id: `Tenant` sin `scopeId`, `Employer` y `PolicyGroup` con él. `validFrom` en formato `AAAA-MM-DD` y desde mañana en toda zona de México (`SUPUESTO` 149). |
| Alta (versión 1) | `ApprovalRouteWriter` | La razón social o el grupo del tenant (404 si no, por `IOrganizationQueries`); el `userId` de un `SpecificUser` miembro activo del tenant (404 si no, por `ITenantMembers`); un candado de aplicación por tipo y alcance (`sp_getapplock`); si la serie ya tiene una versión, 409 `ApprovalRouteExists` (`SUPUESTO` 150). |
| Versión nueva | `ApprovalRouteWriter` | La versión del path del tenant (404 si no); bajo el mismo candado, debe ser la última de su serie (409 `InvalidStateTransition`); repetir exactamente la última sobre su propio id (mismo inicio y mismos textos) la devuelve sin escribir nada, pero repetir un `PUT` sobre la anterior da 409 (no es idempotencia de reintento, `SUPUESTO` 150); `If-Match` contra la última (412 `ConcurrencyConflict`); su inicio después del de la última y no antes de su fin (409 `EffectiveDateConflict`). Cierra la última (`ValidTo`, `UpdatedAtUtc`, `UpdatedByUserId`, las únicas columnas mutables de 4h-1) e inserta `Version + 1` en la misma transacción. Una carrera que pasa el candado choca con un índice único (2601/2627 → 409) o con la versión de fila (412). |
| `appliesAfterCutover` | `ApprovalRouteRules.View` | `true` con su `note` en toda versión que activa un nivel opcional: la marca del corte (`plat.FeatureFlag`) todavía no existe, así que ninguna versión opcional aplica a un flujo antes de ella (06 ENT-ApprovalRoute, `SUPUESTO` 152). |
| Lista | `ListApprovalRoutesHandler` | Todas las versiones (la historia), por tipo, alcance, primer día e id; con `date`, las vigentes ese día; un `scopeId` que no es una razón social o un grupo del tenant es 404 (SEC-003), y con `scopeType=Tenant` es 400 (`SUPUESTO` 153). |
| Auditoría | `ApprovalRouteRules.Created`, `ApprovalRouteWriter.SaveAsync` | `ApprovalRouteEnded` (la versión cerrada, con su `ValidTo`) y `ApprovalRouteCreated` (tipo, alcance, id del alcance, versión, inicio y los dos textos canónicos), con ids y códigos, sin nombres (`SUPUESTO` 154). |

**Pruebas:**

- `RouteRulesTests` (+1): una ruta en los límites del texto canónico (umbrales 0 e `int.MaxValue`, ventana `PT999999H59M`, anticipación `PT999999M`) pasa la validación, se escribe y se lee igual; un paso más allá (`int.MaxValue + 1`, 1 000 000 horas, 90 segundos, 1 000 000 minutos, 30 segundos) la validación lo rechaza con su campo y el escritor lanza; el lector no acepta `PT1000000H`.
- `ApprovalRouteRulesTests` (5, nueva): la forma canónica de la respuesta; los errores de forma por campo (vocabulario, `level` faltante o no entero, `when` sin `gt`, duraciones que no son ISO 8601 o `"PT"`, `userId` fuera de `SpecificUser`); los errores de `RouteRules` con su campo; el primer día con instantes de Cancún y Tijuana alrededor de la medianoche; la vista con `appliesAfterCutover` y su nota, y que un texto no canónico en la base falla cerrado. `Jornada.Modules.Requests.Tests` pasa de 284 a 290.
- `ApprovalRouteEndpointsTests` (2, SQL Server en Testcontainers, tokens reales): el administrador crea la versión 1 (428 sin clave, la misma clave da la misma versión, los textos canónicos en la base, `CreatedByUserId`), 409 `ApprovalRouteExists`, 400 con inicio hoy; la versión siguiente (428 sin `If-Match`, 412 con uno viejo, 409 `EffectiveDateConflict`, 400 de una clase de nivel), su cierre en la base (solo `ValidTo` y su sello), `appliesAfterCutover` con la nota, 409 `InvalidStateTransition` en una versión vieja y la repetición sin cambios; la ruta del tenant y un `SpecificUser` del tenant; 404 con un usuario de otro tenant, una razón social, un grupo o una ruta inexistentes; 400 en su campo (la licencia sin RH, `NoticeOnly` fuera de `MedicalLeave`, un tercer escalamiento, una ventana con segundos, un umbral mayor que `int.MaxValue`, un alcance sin id, un miembro desconocido); la lista, sus filtros, sus páginas y su 404/400 de `scopeId`; la auditoría (cinco entradas en orden, con el actor y sin nombres). La segunda: RH y un trabajador reciben 403 en las tres operaciones; el administrador de A no ve ni versiona la ruta de B (404), su alta es una versión 1 propia y la de B queda intacta.
- TST-050 (`Tst050Tests`, 4 casos sobre todo el documento): las tres operaciones con su fixture (`ApprovalRoutes_List` filtra por una razón social sembrada; `ApprovalRoutes_Create` nombra la razón social y un miembro en `levels[].userId`; `ApprovalRoutes_CreateVersion` repite una versión sembrada con su miembro), en la lista de operaciones con ids; 404 con los ids de otro tenant, el UUID vacío nunca es 500, y cada rol fuera de `x-roles` recibe 403.
- En verde y sin cambios: `Jornada.Api.Tests` (319, con `OpenApiDocumentTests`), `Jornada.ArchitectureTests` (241) y la suite de integración completa (ver §18).

**Mutaciones manuales** (cada una con copia de respaldo, aplicada, con su prueba en rojo, restaurada y comparada con `cmp`):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | El umbral vuelve a la regla de 4h-1 (entero ≥ 0, sin tope): **un umbral que el texto canónico no escribe** | 2 de 290 (`RouteRulesTests`, los límites; `ApprovalRouteRulesTests`, los campos) |
| M2 | Sin el límite de la ventana | 2 de 290 |
| M3 | Sin el límite de la anticipación | 1 de 290 (`RouteRulesTests`, los límites) |
| M4 | Los vocabularios con `Enum.TryParse` (números y combinaciones de banderas) | 1 de 290 (`ApprovalRouteRulesTests`, la forma) |
| M5 | El primer día es hoy: **una versión que cambia la ruta del día en curso** | 1 de 2 (`ApprovalRouteEndpointsTests`) |
| M6 | `If-Match` solo tiene que ser un etag, no el de la última versión: **se pierde una versión concurrente** | 1 de 2 |
| M7 | El alta acepta una serie que ya existe: **una segunda versión 1** | 1 de 2 |
| M8 | Sin exigir que la versión nueva empiece después de la última: **dos versiones el mismo día** | 1 de 2 |
| M9 | Una versión nueva sobre una que no es la última | 1 de 2 |
| M10 | Sin verificar que el `SpecificUser` es miembro activo del tenant: **un aprobador de otro tenant** | 2 de 6 (`ApprovalRouteEndpointsTests` y `Tst050Tests`, SEC-003) |
| M11 | La lista sin verificar el `scopeId`: **200 con un id de otro tenant** | 2 de 6 (`ApprovalRouteEndpointsTests` y `Tst050Tests`, SEC-003) |
| M12 | La versión nueva no cierra la anterior: **dos versiones abiertas** | 1 de 2 (el índice de la versión abierta da 409 en lugar de 200) |
| M13 | La lista con `Policy.View`: **RH lee las rutas** | 1 de 2 (`SEC_028_…`) |

**Sin acreditar:** RF-ADM-009 sigue sin acreditarse (faltan la vista "¿a quién llegaría?" de 4h-2b, la conexión con la apertura de un flujo de 4i y la brecha de configuración de `PA-F2-004-50`). Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`; las pruebas se nombran por su regla (`RN_200_…`) o por el requisito de seguridad ya registrado (`SEC_028_…`).

### ¿A quién llegaría? y la zona del tenant (parte 4h-2b-1)

**Qué entra.** `GET /employees/{employeeId}/approval-preview?subjectKind=` de 07 API-Approvals ("HR, ADM"), la zona del tenant para las fechas de las rutas (resolución de `PA-F2-004-54`) y los tres MINOR de la revisión de #534. Queda para 4h-2b-2: quién llama a la siembra y el `ALTER COLUMN DueAtUtc NULL` (`SUPUESTO` 157). Nada se conecta todavía a la apertura de un flujo (4i): el preview dice a quién llegaría una solicitud, no abre ninguna.

| Qué | Dónde | Cómo |
|---|---|---|
| Zona del tenant (contrato) | `Platform.Contracts/Tenants/ITenantTimeZones.cs`, `Platform/Tenants/TenantTimeZones.cs`, `PlatformModule`, `Jornada.Modules.Requests.csproj` | `FindDefaultTimeZoneAsync(tenant)` lee `plat.Tenant.DefaultTimeZone` por el id del tenant del alcance, con el contexto del alcance (se une a la transacción del comando). `plat.Tenant` no tiene tenant propio (06 §4.2). Requests referencia `Platform.Contracts`, que la regla 6 de 05 §3.4 deja a todo módulo; `ContractWhitelist` ya tenía la arista `Requests → Platform` (`SUPUESTO` 158). |
| Fecha del tenant | `Approvals/TenantCalendar.cs` | `ZoneAsync` falla cerrado (`InvalidOperationException`, que `GlobalExceptionHandler` responde con 500 `InternalError` en `application/problem+json`, sin escribir ni responder nada) si la zona falta, está vacía, no es de `MexicoTimeZones.All` o no está en la base de zonas, como valida el alta de un tenant; `Today` y `FirstDay` (`fecha(now en la zona) + 1 día`). Nunca UTC, la zona del servidor, la del centro ni la del cliente (`SUPUESTO` 158, resolución de `PA-F2-004-57`). Señal propia para operación: `EventId` 1911 (`Error`, `[LoggerMessage]`), con solo el motivo acotado `TenantZoneProblem` (`Absent`: sin fila, vacía o en blanco; `Invalid`: no es de México o no está en la base de zonas); nunca el valor leído, el tenant ni su nombre (D26, SEC-047 R8). Una falla al leer la zona (SQL, un *timeout*) sube tal cual, sin esa señal. |
| Primer día de una versión | `ApprovalRouteWriter.SaveAsync` | Lee la zona antes del candado de la serie y calcula el primer día dentro de él, con el `IClock` del servidor (`SUPUESTO` 159). Sustituye "mañana en toda zona de México" (`SUPUESTO` 149); los textos del contrato dicen "en la zona de la organización". |
| Contrato | `Approvals/ApprovalRouteEndpoints.cs` | `ApprovalPreview_Get`, etiqueta `API-Approvals`, `Approval.Reassign` (HR O, ADM A: exactamente los roles de la fila, `SUPUESTO` 160, resolución de `PA-F2-004-55`), `x-sec` SEC-002, SEC-003, SEC-028 y SEC-029, sin `x-rf`, límite de lectura y textos en español. La descripción dice que es una vista potencial, que solo recibe trabajador y `subjectKind`, qué trae `configured.when` (el dato `days` o `minutes`, el comparador `gt` y el valor), `assumedToApply`, los códigos de `assumptions`, que `route` nulo no es un error de configuración y el 500 sin efectos de una zona no válida. |
| Respuesta | `Approvals/ApprovalPreview.cs` (`ApprovalPreviewView`, `ApprovalPreviewRoute`, `ApprovalPreviewLevel`, `ApprovalPreviewApprover`, `ApprovalPreviewAssumption`, `ApprovalPreviewAssumptions`) | `potential` (siempre `true`: vista potencial, no predicción exacta) y `assumptions` (`[{code, text}]`, resolución de `PA-F2-004-56`), `employeeId`, `subjectKind`, `date` y `timeZone` (hoy en la zona del tenant), `route` (id, versión, alcance, vigencia, `appliesAfterCutover` y `note`; sin `etag`), `levels` (cada uno con `configured`, en la forma de 06, `assumedToApply` y `approver`: `kind`, `employeeId`, `userId` y `displayName`) y `escalation`. `assumedToApply` es `true` solo en un nivel con `when`. Cada código de `assumptions` sale solo cuando aplica a la ruta resuelta: `ConditionalLevelsAssumedToApply` (algún nivel condicional), `ConditionalLevelMayChangeLaterApprover` (un nivel condicional seguido de otro; con el catálogo de hoy el único opcional es el último, así que aún no sale), `DelegationsNotApplied` (RN-202) y `DistinctApproversProvisional` (con toda ruta) y `CutoverNotAsserted` (con `appliesAfterCutover`). Sin versión vigente: 200 con `route` nulo, `levels` y `assumptions` vacíos y `potential` en `true` (`SUPUESTO` 163). |
| Resolución | `GetApprovalPreviewHandler` | 404 si el trabajador no es del tenant o está fuera del alcance de `Approval.Reassign` (07 §2.3, SEC-003, SEC-028); 400 sin `subjectKind` o con uno que no es de la ruta. La versión vigente hoy en la zona del tenant y la más específica que alcanza al trabajador (`ApprovalRouteCatalog.FindAsync`, 4h-1); cada nivel con `ApprovalRoutes.Freeze` de 4a, con la cadena de jefes vigente (A-1, A-2), el conflicto de interés (RN-201 (1) y (3)) y la referencia de `PunchCorrection` con `Correction.employee_request_approver` de hoy, como 19h (`SUPUESTO` 161 y 162). El alcance se revisa antes de leer la zona: un trabajador que no existe para quien pregunta es 404 aunque la zona no sea válida. No escribe nada; solo registra la señal 1911 de una zona no válida. |
| MINOR 5056545152 (#534) | §16 | La fila de 4h-2a cita 06 §5.1 (`ContentImmutable`) en lugar de D14 para "una versión nueva nunca reescribe la anterior". |
| MINOR 5056651193 (#534) | `ApprovalRouteEndpointsTests` | Los bordes del filtro `date` de la lista: el primer día de la segunda versión ya no es de la primera (`date=2027-02-01` → la segunda) y el primero de la primera sí (`date=2027-01-16` → la primera). |
| MINOR 5056651419 (#534) | `Tst050/OperationFixtures.cs` | `RouteUser`, `RouteLevels`, `RouteEscalation` y `ApprovalRouteAsync` pasan arriba del `/// <summary>` de `DelegationDay`, que vuelve a quedar pegado a su miembro. |

**Pruebas:**

- `TenantCalendarTests` (3, nueva, `tests/Jornada.Modules.Requests.Tests/Approvals/`): a las 05:30 UTC del 15 el primer día es el 15 en Ciudad de México y en Tijuana y el 16 en Cancún, nunca el de UTC; el último instante del 14 y el primero del 15; la medianoche de Tijuana antes y después de su cambio de horario del 14-mar-2027 (con UTC-8 fijo seguiría siendo el 14); siete zonas ausentes o inválidas (nula, vacía, `UTC`, `Etc/GMT+6`, `America/Chicago`, otra caja, una inexistente) y un alcance sin tenant fallan cerrado; (4, resolución de `PA-F2-004-57`) nula, vacía y en blanco dan `EventId` 1911 con `Absent`, y `Etc/GMT+6`, `America/Chicago` y `Mars/Olympus` con `Invalid`, con solo el motivo entre sus valores y sin la zona ni el tenant en el mensaje; una zona válida no registra nada y una falla al leerla (`TimeoutException`) sube sin la señal. `ApprovalPreviewAssumptionsTests` (1, nueva): cada código solo cuando aplica, incluido `ConditionalLevelMayChangeLaterApprover` con un nivel condicional seguido de otro. `ApprovalRouteRulesTests` pierde el caso del primer día "en toda zona de México". `Jornada.Modules.Requests.Tests` queda en 295 (290 en `main`; los casos de las teorías cuentan por separado).
- `ApprovalPreviewTests` (3, nueva, SQL Server en Testcontainers, tokens reales): (1) a las 23:30 del 15 en Ciudad de México el preview da el 15 y la versión de la razón social que termina el 16, con el jefe directo y su nombre, RH del alcance como grupo y el umbral del nivel condicional; `potential` en `true`, `assumedToApply` `[false, true]` y `assumptions` `ConditionalLevelsAssumedToApply`, `DelegationsNotApplied`, `DistinctApproversProvisional` y `CutoverNotAsserted`, cada una con su texto; la versión de un solo nivel, `[false]` y solo las dos generales; las horas extra con `{"minutes":{"gt":120}}`; sin ruta, `assumptions` vacío y `potential` en `true`; al cruzar la medianoche del tenant, la versión programada; con el tenant en Cancún (y el centro en Ciudad de México), el 16; el jefe del jefe; un `SpecificUser` que ya resuelve el nivel 1 pasa a RH (RN-201 (3)); la referencia de `PunchCorrection` resuelta al jefe; un tipo sin ruta; 400 sin tipo o con otra caja; 404 con un id inexistente, de otro tenant o el UUID vacío y para RH de otro centro, 200 para RH del centro y 403 para el trabajador; y todo eso sin una versión, una entrada de auditoría ni un mensaje del outbox nuevos. (2) El escritor: con el tenant en Ciudad de México el 15 no es primer día y el 16 sí; en Cancún el 16 no y el 17 sí; dos `PUT` simultáneos de la misma serie dan 200 y 409, nunca 500. (3, resolución de `PA-F2-004-57`) Con la zona ausente (sin fila de `plat.Tenant`: la columna es `NOT NULL`), vacía, `Etc/GMT+6`, `America/Chicago` y `Mars/Olympus`: el `POST`, el `PUT` sobre la versión vigente y el preview dan 500 `application/problem+json` con `code` `InternalError`; un id inexistente y un trabajador de otro tenant siguen en 404; al final, ninguna versión nueva, la vigente sin cerrar, y ni auditoría ni outbox nuevos.
- `ApprovalRouteEndpointsTests` (2, sin casos nuevos): los bordes de `date` del MINOR y la fila de `plat.Tenant` de A, que las escrituras necesitan ahora.
- TST-050 (`Tst050Tests`, 4 casos sobre todo el documento): `ApprovalPreview_Get` con su fixture (un trabajador sembrado y `subjectKind=Vacation`), en la lista de operaciones con ids; las fixtures de las tres escrituras de rutas agregan la fila del tenant con su zona (`SUPUESTO` 164).
- En verde y sin cambios: `Jornada.Api.Tests` (319, con `OpenApiDocumentTests`), `Jornada.ArchitectureTests` (241), `Jornada.Modules.Platform.Tests` (477), `Jornada.SharedKernel.Tests` (425), `Jornada.Repo.Tests` (42), y `ApprovalRouteSchemaTests`, `DatabasePermissionsTests` y `RlsCoverageTests` (19 casos con `Tst050Tests`).
- De las pruebas que pide la resolución de `PA-F2-004-54`: UTC en otro día local, centros y tenant en zonas distintas, medianoche y cambio de horario, antes y después del límite, primer día estricto, versión programada aún no vigente, `approval-preview` al cruzar medianoche, zona ausente y dos `PUT` simultáneos están arriba; el traslape y "nunca acortar una vigencia que ya estuvo efectiva" siguen cubiertos por `ApprovalRouteEndpointsTests` (409 `EffectiveDateConflict` y el cierre solo desde mañana). La apertura al cruzar medianoche y la ruta congelada intacta son de 4i: todavía nada abre un flujo.

**Mutaciones manuales** (cada una aplicada sobre una copia de respaldo, con su prueba en rojo, y restaurada; M1 a M5, con las 2 pruebas de `ApprovalPreviewTests` de entonces; M6 a M8, de la aplicación de `PA-F2-004-55` a `PA-F2-004-57`):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | El escritor vuelve a la regla de 4h-2a (la fecha más adelantada de México): **una versión que no empieza mañana en el tenant** | 1 de 2 (`ApprovalPreviewTests`, el escritor) |
| M2 | El preview toma la fecha de UTC: **la versión de otro día** | 1 de 2 |
| M3 | El preview sin el alcance de `Approval.Reassign`: **RH ve a quién llegaría la solicitud de alguien fuera de su alcance** | 1 de 2 |
| M4 | `require_distinct_approvers` falso: **la misma persona en dos niveles** | 1 de 2 |
| M5 | Se acepta cualquier zona de la base de zonas (sin `MexicoTimeZones.All`): **una fecha en una zona que no es la del tenant** | 2 de 2 |
| M6 | `assumedToApply` siempre `false`: **un nivel condicional presentado como seguro** | 1 de 3 (`ApprovalPreviewTests`, el preview) |
| M7 | `potential` en `false` y sin `assumptions`: **la vista potencial presentada como predicción** | 1 de 3 |
| M8 | La señal 1911 registra también la zona leída: **un dato del tenant en el registro** | 1 de 295 de `Jornada.Modules.Requests.Tests` (`TenantCalendarTests`, la señal 1911) |

**Sin acreditar:** RF-ADM-009 sigue sin acreditarse: faltan la conexión con la apertura de un flujo (4i), el simulador de la web (4k) y la brecha de configuración de `PA-F2-004-50`. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`; las pruebas se nombran por su regla (`RF_ADM_009_…` solo en el nombre del caso del preview, sin id de CA, y `PA_F2_004_54_…`).

### La siembra en los tenants que existen y `dueAt` anulable (parte 4h-2b-2)

**Qué entra.** Quién llama a la siembra de las rutas por defecto en los tenants que ya existen (06 ENT-ApprovalRoute «Rutas iniciales»: "la misma siembra idempotente corre en los tenants existentes"), con su fecha de alta en la zona del tenant; el `ALTER COLUMN DueAtUtc NULL` de `req.ApprovalStep` con los lectores que ya aceptan un paso sin vencimiento (06 ENT-ApprovalStep: "también en los lectores y los Workers"), `dueAt` anulable en `openapi/v1.json`, el cliente regenerado y la web; y el MINOR 5057023497 de la revisión de #536. Queda para **4h-2b-3** la siembra al dar de alta un tenant (06 §9.3): Platform no llama a los módulos (05 §3.4, regla 6), y el evento de integración que la dispararía no se puede escribir hoy, porque `CreateTenantHandler` corre sin tenant en el alcance y el outbox exige uno (`OutboxBuffer`: "every outbox message belongs to one tenant"); hace falta el aprovisionamiento en el alcance del tenant nuevo que 06 §9.3 llama `TenantProvisioningService` (`SUPUESTO` 165, `PA-F2-004-58`). Mientras tanto, el job de cada hora siembra también a un tenant recién creado. Nada escribe todavía un `DueAtUtc` nulo: `OpenApprovalConsumer` sigue poniendo la ventana de 19h, y el primer paso `NoticeOnly` llega con 4i (`SUPUESTO` 168).

| Qué | Dónde | Cómo |
|---|---|---|
| Fecha de alta (contrato) | `Platform.Contracts/Tenants/ITenantTimeZones.cs` (`FindCreatedAtAsync`), `Platform/Tenants/TenantTimeZones.cs` | El instante de `plat.Tenant.CreatedAtUtc` por el id del tenant del alcance, o nulo sin fila; con el contexto del alcance, como la zona. Un método más del contrato angosto de 4h-2b-1, sin otro consumidor que Requests (`SUPUESTO` 166). |
| Primer día de la siembra | `Approvals/TenantCalendar.cs` (`CreatedOnAsync`) | La fecha de ese instante en la zona del tenant (`ZoneAsync`, con su fallo cerrado y la señal 1911); sin fila, falla cerrado. Nunca UTC ni la zona del servidor (`SUPUESTO` 166). |
| Job por tenant | `Approvals/SeedApprovalRoutesJob.cs` (`SeedApprovalRoutesJob`) | `RunAsync(TenantId, …)`: `TenantJobFilter` abre el `TenantScope` de su argumento, así que solo lee y escribe las rutas de ese tenant, con el filtro de EF y RLS. Llama a `ApprovalRouteCatalog.SeedDefaultsAsync` de 4h-1 con `CreatedOnAsync`: inserta como versión 1, sin fin y sin autor, la ruta de cada tipo sin ninguna versión de alcance `Tenant`, y no cierra, reescribe ni sobrescribe ninguna (06). Reintentos de Hangfire: 3. Registra solo cuántas insertó (`EventId` 1912, un entero; nunca el tenant, la zona ni una fecha). Dos siembras a la vez las separa el índice único (2601) y el reintento completa (`SUPUESTO` 167). |
| Fan-out y horario | `SeedApprovalRoutesFanOut` (`[PlatformJob]`), `SeedApprovalRoutesSchedule`, `RequestsModule.AddRequestsWorker`, `WorkerHost` | Cada hora en el minuto 23 (UTC), cola `maintenance`: un `SeedApprovalRoutesJob` por tenant en operación (`ITenantDirectory.ListOperatingAsync`: `Trial`, `Active` y `Grace`), con su `TenantId`. Solo en el worker; la API no lo registra. La falla al registrarlo da `EventId` 1913 con el tipo de la excepción (revisado en `ReviewedLogParameters`), como los demás horarios (`SUPUESTO` 167). |
| Migración | `Persistence/Migrations/20261225232745_ApprovalStepDueAtNullable.cs` (`internal`) | Solo _expand_: `AlterColumn` de `req.ApprovalStep.DueAtUtc` a `datetime2(3) NULL` (el generador de SQL Server de EF quita y vuelve a crear los dos índices filtrados que la incluyen, `IX_ApprovalStep_AssigneeUser` e `IX_ApprovalStep_AssigneeEmployee`). Relajar `NOT NULL` es aditivo para `check_expand_contract.py`; el código N-1 sigue escribiendo una fecha y nada escribe un nulo todavía. |
| Bandeja | `Approvals/ApprovalInbox.cs` | `dueAt` nulo solo en un paso `NoticeOnly` (07): `dueToday` lo excluye (una comparación con nulo es falsa) y el orden es primero los pasos con fecha por su fecha y su id, y después los que no tienen, por `CreatedAtUtc` y su id (07: "los nulos al final … y entre ellos por `createdAt`"). El cursor guarda los *ticks* de `DueAtUtc` como antes, o `n` y los de `CreatedAtUtc` en un paso sin fecha: un cursor de N-1 se sigue leyendo (`SUPUESTO` 168). |
| Detalle, reasignación y ARCO | `GetApprovalStep.cs`, `ReassignApproval.cs`; `Retention/RequestsAccess.cs` (sin cambios) | `dueAt` es `string?` en `ApprovalStepDetail` y `ApprovalReassignmentView`: nulo, nunca una fecha inventada. El reemplazo de 4d-1 y 4d-2 copia el nulo. El acceso ARCO ya escribía `dueAt` con un `DateTime?`. |
| Contrato y cliente | `openapi/v1.json`, `packages/api-client` | `dueAt` sigue obligatorio y pasa a `["null","string"]` en `ApprovalInboxItem`, `ApprovalStepDetail` y `ApprovalReassignmentView` (los tres esquemas de 07); el cliente regenerado (`string \| null` y `zod.string().nullable()`). |
| Web | `apps/web/src/pages/approvals/approvals.ts`, `packages/i18n/src/es-MX.ts` | `urgencyOf` da "Sin vencimiento" (`page.approvals.card.due.none`), nunca en rojo, y `isDueSoon` es falso: la tarjeta y el detalle lo muestran como texto, y "Vencen hoy" no lo cuenta (`SUPUESTO` 169). |
| MINOR 5057863254 (#538) | `tests/Jornada.IntegrationTests/SeedApprovalRoutesJobTests.cs` (`SeedJobsInStorage`) | Que B no tenga rutas después de detener el servidor no prueba que el fan-out lo excluya: su job podría quedar encolado sin correr. La prueba de Hangfire afirma además que en el almacenamiento (encolados en cualquier cola, tomados, en proceso, programados, terminados y fallidos) hay exactamente un `SeedApprovalRoutesJob`, el que corrió, con `TenantA` como argumento. Es la única prueba con el `ITenantDirectory` real. |
| MINOR 5057023497 (#536) | `tests/Jornada.IntegrationTests/ApprovalPreviewTests.cs` | El jefe y el jefe del jefe se llaman distinto (`UPDATE org.Employee SET DisplayName`), así que el nombre de otro nivel o del trabajador pone la prueba en rojo; `Level()` devuelve también el `userId`, y una ruta de la razón social con un `SpecificUser` que no resuelve ningún nivel anterior (un miembro sin expediente) se resuelve a él, con su `userId` y su nombre (`SUPUESTO` 170). |

**Pruebas:**

- `SeedApprovalRoutesScheduleTests` (3, nueva, `tests/Jornada.Modules.Requests.Tests/Approvals/`): el fan-out encola un `SeedApprovalRoutesJob` por tenant en operación en la cola `maintenance`, con su tenant como argumento; el fan-out es `[PlatformJob]` y el job no, y su `RunAsync` lleva exactamente un `TenantId`; el horario (`23 * * * *`, `Etc/UTC`, `maintenance`); solo `AddRequestsWorker` registra el job, el fan-out y el horario. `TenantCalendarTests` (+1): la fecha de alta a las 05:30 UTC del 1-mar-2026 es el 28-feb en Ciudad de México y en Tijuana y el 1-mar en Cancún; sin fecha de alta, con una zona inválida o sin tenant, falla cerrado. `RequestsAccessTests` (sin casos nuevos): un paso sin `DueAtUtc` da `dueAt` nulo. `Jornada.Modules.Requests.Tests` pasa de 295 a 299.
- `SeedApprovalRoutesJobTests` (2, nueva, SQL Server en Testcontainers): (1) sin tenant en el alcance el job falla y no escribe; en A, que ya tiene dos versiones de su ruta de vacaciones (la primera cerrada) y una ruta de razón social de horas extra, inserta las 11 que faltan (también horas extra: una ruta de razón social no es del tenant), como versión 1, desde el 28-feb (la fecha de alta en Ciudad de México, no el 1-mar de UTC), sin fin ni autor y con los textos de `RouteDefaults`; las tres versiones previas quedan idénticas (inicio, fin, textos y sello); otra corrida inserta 0 y no cambia nada; B con `Etc/GMT+6` falla cerrado sin escribir y, con Cancún, inserta 12 desde el 1-mar sin tocar las de A. (2) Con el servidor de Hangfire: el worker registra el horario (minuto 23, `Etc/UTC`, `maintenance`); al dispararlo, el job de A (en operación) corre en `maintenance`, con su tenant, y termina `Succeeded` dentro de él (12 rutas); en todo el almacenamiento de Hangfire hay exactamente un `SeedApprovalRoutesJob`, con `TenantA` como argumento (MINOR 5057863254 de #538); B, suspendido, no se siembra. Siguen siendo 2 casos.
- `ApprovalInboxTests` (+1): dos pasos con fecha y dos sin ella (escritos con SQL, como los abrirá 4i): la bandeja da primero los de fecha por su fecha y luego los demás por su creación; `dueToday=true` deja solo el que vence en una hora; en páginas de uno, el cursor cruza del último con fecha a los sin fecha y entre ellos; el elemento y el detalle traen `"dueAt": null`.
- `ApprovalPreviewTests` (3, sin casos nuevos): el MINOR de arriba, con los nombres de cada nivel (`Julia Jefa Directa`, `Mario Jefe Del Jefe`) y el `SpecificUser` `Nora Especialista`, con su `userId`.
- Web (`apps/web`, vitest): `approvals.test.ts` (+1: "Sin vencimiento", ni vencido ni de hoy), `Approvals.test.tsx` (+1: la tarjeta sin vencimiento, sin rojo, fuera de "Vencen hoy 1") y `ApprovalStep.test.tsx` (+1: el detalle pendiente sin vencimiento, con sus acciones). Las 4 suites de `src/pages/approvals` pasan de 137 a 140.
- En verde y sin cambios: `Jornada.Api.Tests` (319, con `OpenApiDocumentTests`), `Jornada.ArchitectureTests` (241, con SEC-047 R8 y la entrada revisada de 1913), `Jornada.Modules.Platform.Tests` (477), `Jornada.SharedKernel.Tests` (425) y `Jornada.Repo.Tests` (42); en integración, 312 casos de 47 clases (todas las `Approval*`, los `*SchemaTests`, `MigrationsModelTests`, `RlsCoverageTests`, `DatabasePermissionsTests`, `AppendOnlyTests`, `OutboxTests`, `OutboxPermissionsTests`, `TenantEndpointsTests`, `TenantIsolationTests`, `ArcoAccessExportTests`, `RetentionInventoryTests`, `WorkdayEndToEndTests` y las dos nuevas) y `Tst050Tests` (4).

**Mutaciones manuales** (cada una con copia de respaldo, aplicada, con su prueba en rojo, restaurada y comparada con `cmp`):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | La fecha de alta se toma en UTC: **rutas que empiezan un día después en un tenant de Ciudad de México** | 1 de 299 (`TenantCalendarTests`) y 1 de 2 (`SeedApprovalRoutesJobTests`) |
| M2 | La siembra inserta los doce tipos aunque el tenant ya tenga la suya: **sin idempotencia, una segunda versión 1** | 1 de 2 (`SeedApprovalRoutesJobTests`) |
| M3a | El job se marca `[PlatformJob]` | 1 de 299 (`SeedApprovalRoutesScheduleTests`); 0 de 2 en integración: mutante equivalente en ejecución, porque `TenantJobFilter` abre el alcance de un argumento `TenantId` aunque la clase lleve la marca |
| M3b | El job recibe un `Guid` en lugar de un `TenantId`: **`TenantJobFilter` no abre el alcance del tenant** | 1 de 2 (`SeedApprovalRoutesJobTests`, Hangfire: el job no termina `Succeeded`) y 1 de 299 (`SeedApprovalRoutesScheduleTests`) |
| M4 | La bandeja pone primero los pasos sin fecha | 1 de 6 (`ApprovalInboxTests`) |
| M5 | Tras un paso con fecha, el cursor no incluye los que no tienen: **pasos que nunca llegan a una página** | 1 de 6 |
| M6 | `dueToday` incluye los pasos sin fecha: **un aviso presentado como "vence hoy"** | 1 de 6 |
| M7 | Un paso sin vencimiento se muestra como vencido (`overdue: true`) | 3 de 140 (las tres suites de `src/pages/approvals`) |
| M8 | Un paso sin vencimiento cuenta en "Vencen hoy" | 2 de 140 |
| M9 | Sin texto para un paso sin vencimiento (`urgencyOf` da `null`) | 3 de 140 |
| M10 | El preview da a todos los niveles el nombre del primer empleado: **un nombre de otro nivel** (con los nombres iguales de #536, esta mutación pasaba) | 1 de 3 (`ApprovalPreviewTests`) |
| M11 | El aprobador `SpecificUser` sin su `userId` | 1 de 3 |
| M12 | `TenantDirectory.Operating` incluye `Suspended`: **el fan-out encola también al tenant suspendido** (MINOR 5057863254 de #538) | 1 de 2 (`SeedApprovalRoutesJobTests`, la de Hangfire: "should have single item"). Sin la aserción nueva, en esta corrida también caía por las rutas de B, pero solo porque su job alcanzó a correr antes de detener el servidor |

**Sin acreditar:** RF-ADM-009 sigue sin acreditarse (faltan la conexión con la apertura de un flujo de 4i, el simulador de 4k y la brecha de configuración de `PA-F2-004-50`; 06: sembrar no lo acredita). La siembra al dar de alta un tenant (06 §9.3) queda para 4h-2b-3, y un paso `NoticeOnly` (`MedicalLeave`) sigue sin poder nacer: la versión compatible de respaldo y la marca del corte son de 4i (06 ENT-ApprovalRoute, «Corte de 19h a 4i»). Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`.

**Tamaño de 4h-2b-2,** contra `main` (`b58fff32`): unas 740 líneas agregadas a mano en `src/` y `tests/` (223 de código: 130 del job, el fan-out y el horario, 53 de la bandeja, 21 del contrato de Platform y su implementación, 14 de `TenantCalendar` y 5 del paso, el detalle, la reasignación, el módulo y el worker; 516 de pruebas: 294 de `SeedApprovalRoutesJobTests`, 108 de `SeedApprovalRoutesScheduleTests`, 59 de la bandeja, 25 del MINOR y 30 de las unitarias y la lista revisada), 46 de la web (9 de código y textos, 37 de pruebas), esta nota, y lo generado: la migración (43, su _Designer_ de 750 y una línea del _snapshot_), 12 de `openapi/v1.json` y 9 del cliente. Queda bajo 1 500 sin el evento del alta, que necesita el aprovisionamiento en el alcance del tenant nuevo (4h-2b-3).

### El alta de un tenant: aprovisionamiento durable y `TenantCreatedV1` (parte 4h-2b-3a)

**Qué entra.** La siembra de las rutas por defecto al dar de alta un tenant (06 §9.3: `TenantProvisioningService`, "transacción en el alcance del tenant nuevo"; 06 ENT-ApprovalRoute «Rutas iniciales»), con la opción (b) que el dueño eligió para `PA-F2-004-58` (§15, comentario 8080231414 de #538): un evento durable de aprovisionamiento con el job de cada hora como conciliación. Platform no llama a Requests (05 §3.4, regla 6): el alta deja un estado pendiente durable y un paso en el alcance del tenant nuevo escribe `TenantCreatedV1` en el outbox, que Requests consume. Y el MINOR 5057973249 de la revisión de #538 (la línea de estado de esta nota). Queda para **4h-2b-3b** (§1, `SUPUESTO` 171): la compuerta de *readiness* o el resultado "aprovisionamiento pendiente", `OpenApprovalV1` pendiente con su fecha original, impedir una versión 1 de alcance `Tenant` con `ValidFrom` futuro antes de sembrar y detectar los huecos, la carrera con el administrador y la prueba de la recurrencia que alerta. El *commit* del outbox acredita que se pidió sembrar, no que las rutas estén listas.

| Qué | Dónde | Cómo |
|---|---|---|
| Estado durable | `Platform/Persistence/TenantProvisioningRecord.cs`, `PlatformDbContext` (`TenantProvisioning`), migración `20261226013147_AddTenantProvisioning` (`internal`), `db/security/060_platform.sql` | `plat.TenantProvisioning`: una fila por tenant (`Id`, la llave del tenant con su llave foránea a `plat.Tenant`; `RequestedAtUtc`; `CompletedAtUtc`, nulo mientras está pendiente) y el índice filtrado de las pendientes. Esquema `plat`, sin RLS (06 §4.2), como `plat.Tenant`: la API lee e inserta y el worker además actualiza solo `CompletedAtUtc`; nadie borra. Solo _expand_: una tabla nueva; los tenants anteriores no tienen fila (`SUPUESTO` 172). En el inventario de D56 como `Bookkeeping`. |
| El alta | `Platform/Tenants/CreateTenant.cs` (`CreateTenantHandler`) | Agrega la fila pendiente junto con `plat.Tenant`, en el mismo `SaveChanges` y la transacción del comando, con el instante del alta. Sigue sin tenant en el alcance y sin evento: no fuerza un `IOutbox` sin tenant ni cambia el tenant de su unidad de trabajo. Un comando que se revierte no deja ni el tenant ni su fila. |
| El paso en el alcance del tenant | `Platform/Tenants/TenantProvisioning.cs` (`ProvisionTenantJob`) | `RunAsync(TenantId, …)`: `TenantJobFilter` abre el `TenantScope` de su argumento (y el paso se niega si el alcance es otro). En una transacción de la unidad de trabajo, con el tenant nuevo en la sesión, un `UPDATE` condicional marca hecha la fila si está pendiente y el tenant está en operación, y solo entonces agrega `TenantCreatedV1(TenantId)` al outbox: el evento se escribe si y solo si el paso queda hecho, una vez. Otra corrida, su reintento o una a la vez no encuentran qué marcar y no escriben nada. Sin entrada de auditoría: el tenant nuevo aún no tiene cabeza de cadena (06 §9.3) y el paso no cambia datos del tenant (`SUPUESTO` 173). Registra solo el hecho (`EventId` 4361, sin parámetros). Reintentos de Hangfire: 3. |
| Retoma | `ProvisionTenantsFanOut` (`[PlatformJob]`), `ProvisionTenantsSchedule`, `PlatformModule.AddPlatformWorker` | Cada minuto (UTC), cola `default`: un `ProvisionTenantJob` por fila pendiente de un tenant en operación, con su `TenantId`. Es el único que encola el paso: si el proceso cae entre el alta y el paso, la fila sigue pendiente y la siguiente corrida la toma; nunca un *enqueue* *best effort* después del *commit*. Solo en el worker. La falla al registrarlo da `EventId` 4362 con el tipo de la excepción (revisado en `ReviewedLogParameters`). Un tenant `Suspended` se queda pendiente hasta que vuelve a operar (`SUPUESTO` 174). |
| Evento | `Platform.Contracts/IntegrationEvents/TenantCreatedV1.cs` | Versionado, solo el id del tenant (PRV-002, regla 7 de 05 §3.4), el mismo que el de la envoltura (`SUPUESTO` 175). Consumido solo por Requests (`WorkerIntegrationEventsTests`), así que no se declara sin consumidor. |
| Consumidor | `Requests/Approvals/TenantCreatedConsumer.cs`, `RequestsModule.AddRequestsWorker` | El worker lo corre en el `TenantScope` de la envoltura, con un alcance de DI propio y la transacción que registra la entrega en el Inbox. Si el id del payload no es el de la envoltura, no escribe nada en ninguno y registra el hecho (`EventId` 1915). Si coincide, la misma siembra que `SeedApprovalRoutesJob`: `TenantCalendar.CreatedOnAsync` (la fecha de alta en la zona del tenant, con su fallo cerrado y la señal 1911) y `ApprovalRouteCatalog.SeedDefaultsAsync` (insert-only: un tipo con alguna versión de alcance `Tenant` se omite) con el contexto del módulo; Inbox y siembra se confirman juntos. Registra solo cuántas insertó (`EventId` 1914). Un duplicado con el mismo id lo descarta el Inbox; uno con otro id, el job de cada hora o una versión de la API a la vez los separan los índices únicos: el que pierde falla con 2601, su transacción (con su registro del Inbox) se revierte y el reintento del despachador inserta lo que falte, nada (`SUPUESTO` 176). |
| Conciliación | `SeedApprovalRoutesJob`, `SeedApprovalRoutesSchedule` (sin cambios de comportamiento) | Se queda cada hora: tenants anteriores a esta parte, siembras que fallaron, tenants que vuelven a operar y tenants creados por una API N-1 durante el despliegue (`SUPUESTO` 177). Solo cambia su comentario. |
| MINOR 5057973249 (#538) | Esta nota, línea de estado | «En este PR, la parte **4h-2a**» pasa a «La parte **4h-2a** (#534)», y queda un solo «en este PR», el de 4h-2b-3a. |

**Pruebas:**

- `TenantProvisioningScheduleTests` (3, nueva, `tests/Jornada.Modules.Platform.Tests/Tenants/`): el horario (`* * * * *`, `Etc/UTC`, `default`, el fan-out); el fan-out es `[PlatformJob]` y el paso no, y su `RunAsync` lleva exactamente un `TenantId`; solo `AddPlatformWorker` registra el paso, el fan-out y el horario. `Jornada.Modules.Platform.Tests` pasa de 477 a 480.
- `WorkerIntegrationEventsTests` (+1): `TenantCreatedV1` se publica, lo consume solo Requests y no se declara sin consumidor. `Jornada.Api.Tests` pasa de 319 a 320.
- `TenantProvisioningTests` (9, nueva, SQL Server en Testcontainers), con el comando del alta real (sin HTTP) a las 05:30 UTC del 1-mar-2026:

| # | Caso | Qué afirma |
|---|---|---|
| 1 | *Rollback* del alta | El alta escribe la fila pendiente con el instante del alta y ningún evento; un alta cuya transacción se revierte después de que el handler escribió (un participante del *commit* falla) no deja tenant, fila ni evento. |
| 2 | Caída tras el alta global, antes del paso | El fan-out encuentra los dos tenants pendientes (y no uno anterior a esta parte, sin fila); sin alcance o en el alcance de otro tenant, el paso se niega y no escribe; el paso escribe un `TenantCreatedV1` con el tenant en la envoltura y en el payload, y marca la fila; otra corrida no hace nada; dos pasos a la vez: uno lo hace; al final el fan-out no encola nada. |
| 3 | Caída tras el *commit* del outbox, antes de la entrega; medianoche; tipo configurado; duplicados | Sin entrega, nada sembrado; entregado después: 11 rutas en Ciudad de México desde el 28-feb (la fecha de alta en su zona, no el 1-mar de UTC ni el día de la entrega), versión 1, sin fin ni autor, y la ruta de vacaciones que el tenant ya tenía, idéntica; 12 en Cancún desde el 1-mar. El mismo mensaje otra vez (Inbox: una sola fila) y otro evento con otro id: nada cambia en ninguno. Los registros dicen cuántas, nunca el tenant ni la zona. |
| 4 | Dos consumidores y el job a la vez | Dos entregas con ids distintos y el job de cada hora en paralelo: las que fallan solo pueden fallar por llave duplicada (o víctima de *deadlock*) y su reintento pasa; al final, 12 rutas, una versión 1 por tipo. |
| 5 | Tenant cruzado | Un `TenantCreatedV1` de B en el outbox de A: ni A ni B tienen rutas, un aviso, sin ids en los registros. |
| 6 | Suspendido y reactivado | Suspendido: el fan-out no lo encola y su paso no hace nada (sigue pendiente, sin evento); activo otra vez: se aprovisiona y solo él se siembra, desde su fecha de alta; el otro tenant, pendiente, sigue sin rutas. |
| 7 | Zona inválida | `Etc/GMT+6`: Platform escribe el evento (no lee la zona); la entrega falla cerrada (`InvalidOperationException`, sin rutas, sin fila en el Inbox, 1 intento); con `America/Cancun`, el reintento siembra 12 desde el 1-mar. |
| 8 | Hangfire | El worker registra el fan-out (cada minuto, `Etc/UTC`, `default`); al dispararlo, el paso del tenant pendiente corre en `default` con su `TenantId` y termina `Succeeded`; hay un evento y la fila queda hecha. |
| 9 | Permisos (SEC-002) | Sin `TenantId` ni predicados de RLS; la API inserta y lee, y no marca, reescribe ni borra; el worker marca (`CompletedAtUtc`) y nada más (230 en otra columna, 229 al borrar); una fila por tenant (2627) y solo de un tenant de `plat.Tenant` (547); identidad, retención y lector, nada. |

- En verde y sin cambios: `Jornada.ArchitectureTests` (241, con SEC-047 R8 y la entrada revisada de 4362), `Jornada.Modules.Requests.Tests` (299), `Jornada.Modules.Compliance.Tests` (503, con el inventario de D56) y `Jornada.Repo.Tests` (42); en integración, 155 casos de 21 clases (`TenantProvisioningTests`, `SeedApprovalRoutesJobTests`, `ApprovalRouteEndpointsTests`, `ApprovalRouteSchemaTests`, `ApprovalPreviewTests`, `ApprovalInboxTests`, `ApprovalManagerChangeTests`, `TenantEndpointsTests`, `TenantIsolationTests`, `TenantScopeTests`, `TenantDbContextTests`, `MigrationsModelTests`, `RlsCoverageTests`, `DatabasePermissionsTests`, `RetentionInventoryTests`, `OutboxTests`, `OutboxPermissionsTests`, `PublicVerificationRecordTests`, `RegulatoryCatalogTests`, `AppendOnlyTests` y `JobsTests`).

**Mutaciones manuales** (cada una con copia de respaldo, aplicada, con su prueba en rojo, restaurada y comparada con `cmp`; contra las 9 de `TenantProvisioningTests`):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | El alta no escribe la fila pendiente: **un tenant que nunca se aprovisiona** | 7 de 9 (todas las que crean un tenant con el comando) |
| M2 | El paso marca la fila aunque ya esté hecha: **un segundo `TenantCreatedV1`** | 1 de 9 (caso 2) |
| M3 | El fan-out encola también las filas hechas | 1 de 9 (caso 2) |
| M4 | El consumidor no compara el tenant del payload con el de la envoltura: **siembra en A con un evento que nombra a B** | 1 de 9 (caso 5) |
| M5 | El consumidor siembra desde el día de la entrega en la zona del tenant, no desde la fecha de alta | 4 de 9 (casos 3, 4, 6 y 7) |
| M6 | El paso no exige un tenant en operación: **un tenant suspendido se aprovisiona** | 1 de 9 (caso 6) |
| M7 | El paso corre aunque el alcance sea de otro tenant: **aprovisiona el tenant del alcance con el argumento de otro** | 1 de 9 (caso 2) |

**Sin acreditar:** RF-ADM-009 sigue sin acreditarse (faltan la conexión con la apertura de un flujo de 4i, el simulador de 4k, la brecha de configuración de `PA-F2-004-50` y lo de 4h-2b-3b; 06: sembrar no lo acredita). Los demás pasos de 06 §9.3 (tipos de ausencia, valores de política, regla de verificación, `RetentionPolicy`, DEK y `integ.AuditChainHead`) no se tocan: su módulo puede consumir el mismo `TenantCreatedV1` cuando llegue su bloque. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`.

**Tamaño de 4h-2b-3a,** contra `main` (`4c610b7e`): unas 1 100 líneas agregadas a mano en `src/`, `tests/` y `db/` (324 de código: 169 del paso, la retoma y su horario, 57 del consumidor, 17 del evento, 38 del estado y su modelo, 12 de permisos, 9 del inventario y el resto de registro y comentarios; 771 de pruebas: 680 de `TenantProvisioningTests`, 73 de `TenantProvisioningScheduleTests`, 18 de `WorkerIntegrationEventsTests` y `ReviewedLogParameters`), más 755 generadas por `dotnet ef` (la migración, de la que se editaron la visibilidad y su comentario, su `Designer` y la instantánea). Por debajo de las 1 200 de 10 §4.1 en lo escrito a mano; las pruebas son la mayor parte porque cubren cada caída y carrera que pide la resolución.

**Rollback de 4h-2b-3a:** §19.

### Las rutas listas: *readiness*, el preview, la versión 1 del tenant y los huecos (parte 4h-2b-3b)

**Qué entra.** Lo que la resolución del dueño de `PA-F2-004-58` (§15, comentario 8080231414 de #538) pide y 4h-2b-3a no trajo: "la disponibilidad es distinta del envío del evento". Una señal consultable, por tenant, de que las rutas están listas (la compuerta de *readiness* que 4i consultará antes de abrir un flujo); `approval-preview` nunca siembra y nunca presenta como configurado a un tenant que no está listo; la API ya no permite una versión 1 de alcance `Tenant` con `ValidFrom` posterior a la fecha de alta antes de sembrar (el hueco que el reintento no repara), lo que también cierra la carrera con el administrador; el job de cada hora detecta y alerta los huecos que ya existan, sin reescribir nada; y la prueba de que la recurrencia se registra o alerta y recupera su registro cuando falla. Nada cambia en `OpenApprovalConsumer`: no consulta el catálogo hasta 4i, así que la regla de `OpenApprovalV1` pendiente (su fecha original de creación en la zona del tenant) queda como obligación de 4i, con el contrato del puerto (`SUPUESTO` 178). No acredita RF-ADM-009.

| Qué | Dónde | Cómo |
|---|---|---|
| *Readiness* (puerto) | `Approvals/ApprovalRoutesReadiness.cs` (`IApprovalRoutesReadiness`, `ApprovalRoutesReadiness`, `ApprovalRoutesCoverage`), `RequestsModule.AddRequestsModule` | `CoverageAsync(fecha)`: los tipos de `RouteDefaults.All` (los doce) sin una versión de alcance `Tenant` vigente esa fecha (`[ValidFrom, ValidTo)`); `Ready` si no falta ninguno. Se deriva de `req.ApprovalRoute` del tenant del alcance (filtro de EF y RLS), no de `plat.TenantProvisioning` ni del Inbox: un `CompletedAtUtc` o una entrega dicen que se pidió sembrar, no que las rutas existan. Solo cuenta el alcance `Tenant`: una ruta de razón social o de grupo no alcanza a los demás trabajadores (`SUPUESTO` 178). `GapsAsync(fecha de alta)`: los tipos cuya primera versión de alcance `Tenant` empieza después de la fecha de alta. Solo lee. Registrado en la API y en el worker. |
| Contrato para 4i | El comentario de `IApprovalRoutesReadiness` y `SUPUESTO` 178 | Antes de congelar una ruta, 4i llama `CoverageAsync` con la fecha **original** de creación del sujeto en la zona del tenant (nunca la del consumidor). Si no está lista: resultado recuperable "aprovisionamiento pendiente", la entrega se reintenta después con la misma fecha; no abre pasos, no congela ni inventa una ruta, no elige una menos específica y no deja el expediente congelado. |
| Preview | `Approvals/ApprovalPreview.cs` (`ApprovalPreviewAssumptions.RoutesNotProvisioned`, `GetApprovalPreviewHandler`), descripción en `ApprovalRouteEndpoints.cs` | Si el tenant no está listo hoy (en su zona), `assumptions` trae primero `RoutesNotProvisioned` ("aprovisionamiento pendiente"), con o sin ruta; sin ruta, es lo único que trae. El cambio menos invasivo: el mismo arreglo `{code, text}` de 4h-2b-1, sin campos nuevos (`SUPUESTO` 179). Sigue sin escribir nada: ni siembra, ni versiones, ni auditoría, ni outbox. |
| Versión 1 del tenant | `Approvals/ApprovalRouteCommands.cs` (`ApprovalRouteWriter.SaveAsync`, `ApprovalRouteRules.RoutesNotProvisioned`), descripción del `POST` | Bajo el candado de la serie: sin ninguna versión de alcance `Tenant` del tipo y con `validFrom` posterior a la fecha de alta en la zona del tenant (`TenantCalendar.CreatedOnAsync`, con su fallo cerrado), 409 `ApprovalRoutesNotProvisioned` sin escribir. Como el primer día es mañana o después, es toda versión 1 de alcance `Tenant` antes de sembrar; después de sembrar ya era 409 `ApprovalRouteExists`. La versión 1 del tenant solo la escribe la siembra, desde la fecha de alta, y el administrador la versiona con `PUT`. Las rutas de razón social y de grupo no cambian (`SUPUESTO` 180). |
| Carrera con el administrador | La misma regla | El administrador nunca escribe la versión 1 del tenant: con la siembra a la vez, su `POST` da 409 (`ApprovalRoutesNotProvisioned` o `ApprovalRouteExists`, según quién llegue primero) y la serie es la de la siembra. |
| Huecos | `Approvals/SeedApprovalRoutesJob.cs` (`SeedAsync`, `EventId` 1916) | Después de sembrar, cada corrida de cada hora pide `GapsAsync` con la fecha de alta y da un aviso por tipo con hueco (`Warning`, solo el nombre del tipo, una enumeración; nunca el tenant, la fecha ni un id). No inserta, cierra ni reescribe nada, y nada elige una ruta menos específica: la remediación es explícita (`SUPUESTO` 181, `PA-F2-004-59`). |
| Recurrencia | `SeedApprovalRoutesSchedule` (1913) y `ProvisionTenantsSchedule` (4362), sin cambios | Lo que ya existía: si `AddOrUpdate` falla, el worker arranca igual y registra un error con solo el tipo de la excepción; el siguiente arranque la registra (Hangfire trata el mismo id como el mismo trabajo). Faltaba la prueba, que esta parte agrega; una cancelación no se traga como falla de registro (`SUPUESTO` 182). |

**Pruebas:**

- `SeedApprovalRoutesScheduleTests` (+1) y `TenantProvisioningScheduleTests` (+1): con el almacén de Hangfire que no responde, el arranque no falla, no registra nada y deja un solo error 1913 (o 4362) con `TimeoutException` y sin el mensaje de la excepción; un arranque posterior registra `seed-approval-routes` (o `provision-tenants`) con su fan-out y no registra nada más; una cancelación sube. `Jornada.Modules.Requests.Tests` pasa de 299 a 300 y `Jornada.Modules.Platform.Tests` de 480 a 481.
- `ApprovalRoutesReadinessTests` (2, nueva, SQL Server en Testcontainers): (1) sin rutas, ningún día está listo (faltan los doce) y no hay huecos; con una ruta de vacaciones del tenant desde el 10-ene-2027 (posterior a la fecha de alta, 28-feb-2026 en Ciudad de México) y una de razón social de horas extra, sigue sin estar listo; la siembra inserta 11 y da un solo aviso 1916 con `SubjectKind = Vacation` como único dato (sin el tenant); la ruta de vacaciones queda idéntica (no se repara); listo desde el 10-ene, falta `Vacation` en los días del hueco y faltan los doce antes de la fecha de alta; otra corrida inserta 0 y vuelve a avisar; B no ve las rutas de A y, sembrado, está listo desde su fecha de alta sin avisos. (2) Con la API real (reloj a las 09:00 del 15-ene-2027): sin rutas, el preview da `route` nulo y solo `RoutesNotProvisioned` (con "aprovisionamiento pendiente") y no escribe nada; con una ruta de razón social, la muestra y sigue diciendo `RoutesNotProvisioned` primero; un `POST` de versión 1 de alcance `Tenant` desde el 16-ene da 409 `ApprovalRoutesNotProvisioned` sin versión ni auditoría, y uno de razón social sigue dando 201; el `POST` y la siembra a la vez: 409 y una sola versión de `Justification`, la sembrada, desde el 28-feb y sin autor; ya listo, el preview no lo dice y el `POST` da `ApprovalRouteExists`.
- Ajustadas a la regla nueva: `ApprovalRouteEndpointsTests` (2: la versión 1 del tenant da 409 `ApprovalRoutesNotProvisioned` y se escribe como la siembra; la de horas extra con usuario pasa a razón social; la ruta de B no hace "lista" a A, y la sembrada de A toma su versión 2 con `PUT`), `ApprovalPreviewTests` (3: el tenant con cuatro rutas no está listo y el preview lo dice; el primer día de una versión se prueba con `PUT` sobre las sembradas; la versión vigente del caso de zona inválida se escribe como la siembra) y el registro del puerto en `SeedApprovalRoutesJobTests` y `TenantProvisioningTests`.
- En verde y sin cambios: `Jornada.ArchitectureTests` (241, con SEC-047 R8: 1916 lleva una enumeración, sin entrada revisada), `Jornada.Api.Tests` (320, con `OpenApiDocumentTests`), `Jornada.Modules.Compliance.Tests` (503) y `Jornada.Repo.Tests` (42); en integración, 130 casos de 17 clases (`ApprovalRoutesReadinessTests`, `ApprovalRouteEndpointsTests`, `ApprovalRouteSchemaTests`, `ApprovalPreviewTests`, `SeedApprovalRoutesJobTests`, `TenantProvisioningTests`, `MunicipalitiesJobTests`, `AnonymizerNetworksTests`, `ApprovalInboxTests`, `ApprovalManagerChangeTests`, `TenantEndpointsTests`, `MigrationsModelTests`, `RlsCoverageTests`, `DatabasePermissionsTests`, `OutboxTests`, `JobsTests` y `Tst050Tests`); `@jornada/api-client` (typecheck y 61 pruebas) y el typecheck de `apps/web`. Ningún servicio alojado nuevo: las listas de `GetServices<IHostedService>()` de `MunicipalitiesJobTests` y `AnonymizerNetworksTests` no cambian.

**Mutaciones manuales** (cada una con copia de respaldo, aplicada, con su prueba en rojo, restaurada y comparada con `cmp`):

| # | Mutación | Pruebas en rojo |
|---|---|---|
| M1 | Sin la regla de la versión 1 del tenant: **el administrador crea un hueco antes de sembrar** | 3 de 7 (`ApprovalRoutesReadinessTests` (2) y los 2 de `ApprovalRouteEndpointsTests`) |
| M2 | El preview nunca dice `RoutesNotProvisioned`: **un tenant no listo se presenta como configurado** | 2 de 5 (`ApprovalRoutesReadinessTests` (2) y `ApprovalPreviewTests` (1)) |
| M3 | La cobertura cuenta cualquier alcance: **una ruta de razón social hace "listo" al tenant** | 1 de 2 (`ApprovalRoutesReadinessTests` (1)) |
| M4 | La cobertura ignora `ValidFrom`: **los días del hueco se dan por cubiertos** | 1 de 2 (1) |
| M5 | La siembra no avisa los huecos | 1 de 2 (1) |
| M6 | Un hueco se compara con `>=`: **una serie sembrada en su fecha de alta se avisa como hueco** | 1 de 2 (1) |
| M7a / M7b | El horario no registra 1913 / 4362 al fallar | 1 de 300 / 1 de 481 |
| M8 / M9 | El horario se traga la cancelación (1913) / no atrapa la falla (4362): **un arranque que falla o que no se puede cancelar** | 1 de 300 / 1 de 481 |

**Sin acreditar:** RF-ADM-009 sigue sin acreditarse (faltan la conexión con la apertura de un flujo de 4i, que consultará la *readiness* con la fecha original, el simulador de 4k y la brecha de configuración de `PA-F2-004-50`; 06: sembrar no lo acredita). Un hueco existente no se remedia aquí: por la resolución de `PA-F2-004-59` (§15), antes de habilitar 4i va el inventario de solo lectura por ambiente y la resolución de los casos que bloquearían la apertura. Nada se registra en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`.

**Tamaño de 4h-2b-3b,** contra `main` (`29136e01`): unas 640 líneas agregadas a mano en `src/` y `tests/` (159 de código: 86 del puerto, 24 del aviso de los huecos, 21 del preview, 17 de la regla de la versión 1, 8 de las descripciones y 3 del registro; 483 de pruebas: 321 de `ApprovalRoutesReadinessTests`, 102 de las dos de la recurrencia y 60 de las clases ajustadas), esta nota, y lo generado: 2 líneas cambiadas de `openapi/v1.json` y 9 del cliente (solo descripciones). Sin migración ni contrato nuevo entre módulos.

**Rollback de 4h-2b-3b:** §19.

## 14. `SUPUESTO`

1. `SUPUESTO:` **el núcleo es puro y recibe todo como argumento** (organigrama de la fecha, política, delegaciones, horas laborables, festivos, plazos, "ahora"). Así los números de RN-203 y el horario por defecto nunca son constantes de `src/`, y 4h y 4j deciden de dónde salen (`PA-F2-004-1`).
2. `SUPUESTO:` **`ApproverKind` y `StepStatus` usan los nombres de las columnas de 06**, y una prueba lo fija contra `RequestsVocabulary`. `RouteSubjectKind` usa los valores de `SubjectKind` de `ENT-ApprovalRoute`; el mapa desde `ApprovalSubjectKind` del puerto crece cuando crece el puerto.
3. `SUPUESTO:` **un nivel con umbral aplica cuando el dato del sujeto lo supera, y un sujeto sin ese dato recibe el nivel.** Una aprobación de más nunca decide sola; una de menos podría dejar pasar lo que la ruta quería detener. Una ruta que nombra un dato que su tipo no tiene se rechaza al guardarla (4h).
4. `SUPUESTO:` **los niveles que aplican se numeran otra vez desde 1**, para que el nivel del paso sea el que cuenta la cadena (RN-204).
5. `SUPUESTO:` **el primer nivel de una ruta no tiene condición:** una ruta cuyas condiciones fallaran todas dejaría el sujeto aprobado por nadie, y D14 lo prohíbe.
6. `SUPUESTO:` **dos partes son la misma persona si comparten usuario o expediente.** Quien congela la ruta pasa el usuario del solicitante y su expediente cuando lo tiene; un solicitante conocido solo por su usuario no se reconoce como el jefe que el organigrama da por expediente al congelar, pero `ApprovalAuthority` sí lo detiene al decidir, porque quien decide llega con los dos.
7. `SUPUESTO:` **un nivel sin aprobador válido sube por la cadena de jefes (A-1) y, sobre el último o en un ciclo, va a RH del alcance (A-2)**, que es un grupo: lo decide cualquier persona de RH del alcance que no tenga conflicto (A-4, RN-201 (4)). Nunca queda un nivel sin aprobador.
8. `SUPUESTO:` **el jefe directo del trabajador se registra como `DirectManager` y cualquier jefe arriba de él como `ManagerOfManager`**, también cuando un nivel `DirectManager` sube por conflicto: 06 no tiene un tipo para "el jefe del jefe del jefe".
9. `SUPUESTO:` **un `SpecificUser` en conflicto pasa el nivel a RH del alcance**: una persona que la ruta nombra no tiene "nivel de arriba" en la cadena del trabajador.
10. `SUPUESTO:` **para `require_distinct_approvers` cuentan los aprobadores de los niveles anteriores de la ruta congelada y quienes de hecho los decidieron** (un delegado, un destino de un escalamiento o una persona de RH). Dos niveles de RH no se resuelven a la misma persona porque RH es un grupo; `ApprovalAuthority` impide que la misma persona de RH decida los dos.
11. `SUPUESTO:` **la delegación se aplica cuando se abre cada paso** (el primero al crear el sujeto, el siguiente al aprobarse el anterior), con la fecha de ese día en la zona del aprobador: dice quién actúa durante una ausencia, no quién es el aprobador, que la ruta congelada conserva (RN-200). Los pasos ya abiertos solo se mueven con `ReassignPending` (`PA-F2-004-5`).
12. `SUPUESTO:` **un delegado que no puede decidir (el trabajador, el solicitante o un aprobador anterior con la política encendida) pasa el paso al jefe del delegante**, y desde ahí sube como cualquier nivel (RN-201 (2), RF-ADM-010 CA2); sin jefe, a RH.
13. `SUPUESTO:` **una delegación da un solo salto:** un paso delegado no se delega otra vez, y el jefe que lo recibe porque el delegado no podía decidirlo tampoco aplica sus delegaciones ("una delegación no se encadena").
14. `SUPUESTO:` **dos delegaciones del mismo delegante que cubren el mismo tipo y día se rechazan al guardarlas (4c);** si llegaran a existir, gana la que empieza antes y, a igual fecha, la de menor id.
15. `SUPUESTO:` **el delegante conserva la facultad mientras el paso está delegado, y el delegado decide solo mientras la delegación cubre el día de la decisión.** Un paso delegado cuya delegación terminó lo decide el delegante (o RH); si además vuelve al delegante, lo decide 4c (`PA-F2-004-6`).
16. `SUPUESTO:` **"48 h laborables" son 48 horas contadas dentro de las horas laborables del aprobador** (con L–V 09:00–18:00, cinco días y un tercio), la lectura literal de RN-203. 19h leyó "dos días hábiles" (una solicitud del viernes a las 17:00 vencería el martes) (`PA-F2-004-3`). **Confirmado por el dueño (19-dic-2026, `PA-F2-004-3` = (a)):** 03 RN-203 lo dice así y da el ejemplo del viernes 8-ene-2027 a las 17:00, que escala el lunes 18-ene-2027 a las 11:00; la nota de BLK-F1-019 (19h) se alineó.
17. `SUPUESTO:` **las horas laborables las da quien llama:** el horario del aprobador en su zona o, sin horario, L–V 09:00–18:00 sin los festivos de su centro (RN-203, S-18). Desde la resolución del 19-dic-2026, el respaldo es la política `Approval.fallback_business_hours` (03 §12.3) y los festivos son los que le aplican al aprobador; para RH como grupo o un aprobador sin expediente, solo los nacionales (`PA-F2-004-49`). El núcleo recibe la semana, los tramos y los festivos, y no conoce el 09:00 ni el 18:00.
18. `SUPUESTO:` **un tramo que cruza un cambio de horario cuenta las horas reales que tiene:** una hora local que no existe se recorre hacia adelante y una repetida toma el primer desfase (`Resolvers.LenientResolver`). El vencimiento siempre cae dentro de un tramo o en su final, y un paso abierto fuera de horario empieza a contar en el siguiente tramo.
19. `SUPUESTO:` **el siguiente escalamiento cuenta el plazo otra vez desde el vencimiento anterior, en las horas laborables del nuevo destino.**
20. `SUPUESTO:` **para un permiso, el paso vence en `max(apertura, min(apertura + plazo, inicio − anticipación))`:** si se pide con menos de la anticipación, escala al pedirse. El segundo escalamiento vence con la misma fórmula desde el primero, así que en CP-08 va a RH a las 10:00 (RN-203 no dice cuándo, `PA-F2-004-10`).
21. `SUPUESTO:` **un destino que no agrega a nadie se salta por el siguiente** (el aprobador que ya tiene el paso, o uno al que ya escaló, como RH para un trabajador sin jefe). El destino se resuelve como un nivel: nunca es el trabajador, el solicitante ni, con la política encendida, quien decidió un nivel anterior.
22. `SUPUESTO:` **el número máximo de escalamientos es el número de destinos de la regla** (RN-203: dos como máximo); que ninguna ruta tenga más lo valida 4h al guardarla.
23. `SUPUESTO:` **vencer nunca decide (D14):** solo una persona aprueba o rechaza un paso; el sistema solo lo cancela (el sujeto ya no espera: `CancelApprovalV1`, una solicitud cancelada o `Expired`) o lo reemplaza (una reasignación). `Expired` es un estado de la solicitud (BLK-F2-005), nunca una decisión del paso.
24. `SUPUESTO:` **la decisión final es la de `ApprovalDecidedV1.Final`:** un rechazo en cualquier nivel o la aprobación del último. No cambia el contrato; TimeTracking ya ignora las decisiones que no son finales.
25. `SUPUESTO:` **RN-205 se aplica por la especificación del nivel, no por su resultado:** un nivel `DirectManager` que fue a RH porque el trabajador no tenía jefe (A-2) pasa al nuevo jefe. Quien llama compara el nivel pendiente antes y después y, si cambió, reemplaza su paso por uno nuevo con sus propias delegaciones (4d).
26. `SUPUESTO:` **un lote sigue la lista de 07**, más estrecha que RN-206: permisos, vacaciones sin conflicto y extra. Las licencias (`Leave`, que también incluye licencias legales y suspensiones), las incapacidades, las justificaciones con o sin adjunto médico, las excepciones de modalidad y los viajes van uno por uno (`PA-F2-004-7`).
27. `SUPUESTO:` **RH del alcance decide cualquier paso de su alcance (A-4), siempre que no tenga conflicto**; el conflicto se revisa antes que cualquier papel (aprobador, delegado, delegante, destino o RH).
28. `SUPUESTO:` (para 4b) **un escalamiento a RH del alcance se guarda en `req.ApprovalEscalation` con `EscalatedToEmployeeId` y `EscalatedToUserId` nulos**, porque RH es un grupo (`PA-F2-004-8`).
29. `SUPUESTO:` (4b) **`Status` de una delegación es `Active` o `Ended`.** 06 nombra la columna sin valores. Programada, vigente o vencida salen de las fechas, no del estado. Terminarla antes (`POST /approval-delegations/{id}/end`, 07) la deja en `Ended` con sus fechas planeadas; `UpdatedAtUtc` y `UpdatedByUserId`, y la auditoría de 4c, dicen cuándo y quién. Es el estado que lee el núcleo de 4a (`ApprovalDelegation.Ended`).
30. `SUPUESTO:` (4b) **las dos fechas se incluyen y `EndDate >= StartDate`**: una delegación de un día es válida. No sigue el `ValidTo` exclusivo de 06 §1.4, porque 06 nombra `StartDate` y `EndDate` y RN-202 dice "desde, hasta" (como en 4a; propuesta en §17).
31. `SUPUESTO:` (4b) **`IsDefault` y `ReassignPending` se guardan como 06 los da**, `bit` sin un CHECK que los relacione. Qué es una delegación por defecto queda abierto (`PA-F2-004-11`). Mientras tanto 4c no crea filas con `IsDefault = 1` ni las aplica de otro modo, y su activación al aprobarse las vacaciones del jefe espera BLK-F2-008, como ya dice el plan.
32. `SUPUESTO:` (4b) **la forma canónica de `SubjectKindsJson` es un arreglo no vacío de los nombres exactos de `RouteSubjectKind`, sin repetidos y en orden ordinal**, no en el del enum: agregar un tipo no cambia ningún texto guardado ni cómo se compara. La lectura es estricta: un texto que no es el canónico da `null`, y quien lo lea (4c) lo trata como un dato dañado y falla cerrado, sin aplicar la delegación a medias. El CHECK de la tabla solo garantiza un texto JSON válido (`ISJSON`) que empieza con `["` y termina con `"]` (el `LIKE N'[[]"%"]'`), es decir, un arreglo no vacío cuyo primer y último elemento son cadenas: no mira los elementos de en medio (`["Leave",1,"Vacation"]` pasa) ni que cada cadena sea un tipo (`[""]` y `["vacation"]` pasan). Un CHECK no puede leer cada elemento, el único que escribe la columna es `SubjectKindsJson.Write` y lo demás lo rechaza la lectura.
33. `SUPUESTO:` (4b) **las dos tablas son de la categoría `Requests` con `HandlerPending 33i-1`.** Sus handlers los escribe una rebanada de 33i-1 posterior a 33i-1e-2b (por ejemplo 33i-1e-3), en `Requests/Retention` sobre `RequestsStoreHandler`, como los de #464, antes de que 4c escriba una delegación o 4j un escalamiento con datos reales (D56: "antes de usarse con datos reales"). Mientras tanto las tablas están vacías. Esa rebanada decide también la retención de los escalamientos: la tabla es `AppendOnly` sin `retentionDelete`, así que si la retención llega a borrar pasos, primero tendrá que borrar sus escalamientos (la llave foránea es `NO ACTION`) y su clase necesitará `retentionDelete`, como `time.RiskSignal` (`PA-F2-004-12`). **Actualización (BLK-F1-033 parte 33i-1e-3, §27 de su nota):** los handlers existen ya, en `Requests/Retention` sobre `RequestsStoreHandler`, y las dos líneas están `Handled`. Las dos tablas se conservan como el paso: la supresión no procede, la disociación por plazo las deja seudónimas, el bloqueo por plazo espera BLK-F2-001 y nada se borra. Como R-LAB nunca borra un paso, tampoco sus escalamientos, y la clase `AppendOnly` no necesita `retentionDelete`.
34. `SUPUESTO:` (4b) **la auditoría de una delegación es su bloque `[C]` y su `RowVersion`** (el ETag de 07). Las entradas de `compl.AuditEntry` las escribe 4c con sus comandos. Como tabla `Mutable` no se borra de forma lógica: se termina con `Status` (06 §5.1).
35. `SUPUESTO:` (4b) **un escalamiento siempre lo escribe el sistema** (`CK_ApprovalEscalation_Actor`, como `time.RiskSignal`): RN-203 escala cuando vence el plazo, nunca a pedido de una persona, y la reasignación de RH (RN-205, 4d) no es un escalamiento. `RecordedAtUtc` no tiene valor por defecto: lo escribe el job con `IClock`.
36. `SUPUESTO:` (4b) **`EscalationLevel` es 1 o más, sin máximo en la base.** El "máximo 2" de RN-203 es el número de destinos de la ruta (`SUPUESTO` 22), y sus números siguen abiertos (`PA-F2-004-1`): lo valida 4h al guardar una ruta y lo respeta 4j al escribir. El `EscalationLevel` del paso (0 sin escalar) es el del último escalamiento.
37. `SUPUESTO:` (4b) **un nivel de un paso escala una sola vez** (`CIX_ApprovalEscalation`, único y agrupado por tenant, paso y nivel): si el job corre dos veces, la segunda fila da 2601, y leer los escalamientos de un paso es un solo rango. No hay índice por `EscalatedTo…` todavía: el filtro `escalated` de la bandeja es de 4j, que agrega su índice con su consulta si hace falta.
38. `SUPUESTO:` (4b) **la llave foránea del escalamiento incluye el tenant**: `(TenantId, ApprovalStepId)` hacia `UQ_ApprovalStep_TenantId_Id`, una llave alterna nueva del paso (_expand_, `AddUniqueConstraint`), como en `compl` y `org.Kiosk` (MINOR de #120). Una llave foránea se revisa sin RLS, así que una sobre el id solo dejaría colgar un escalamiento de un tenant de un paso de otro (M9). La delegación no tiene llaves foráneas: sus personas son de `org.Employee`, en otro módulo, como el trabajador y el aprobador de `req.ApprovalStep`.

Los `SUPUESTO` 29 a 38 y las preguntas `PA-F2-004-11` y `PA-F2-004-12` son de la parte 4b (#472); 4d sigue después para no repetir números.

39. `SUPUESTO:` (4d) **los "nombres de campo" de `ManagerChangedV1` son una enumeración** (`ManagerAssignmentField`, que en el JSON va como número), porque la regla 7 de arquitectura no admite texto en un evento (05 §3.5, PRV-002). Hoy el único campo es `ManagerEmployeeId`.
40. `SUPUESTO:` (4d) **el consumidor usa el organigrama vigente al entregar, no el del día del cambio.** Un cambio nunca es para un día posterior (Organization lo rechaza), así que el organigrama vigente ya lo incluye, y dos cambios entregados en cualquier orden terminan con el último jefe. El día del cambio solo sirve para leer la política (`SUPUESTO` 41).
41. `SUPUESTO:` (4d) **hasta que se guarde la ruta congelada (`PA-F2-004-2`, 4i), el nivel de un paso se lee del paso:**
    - el de un jefe (`DirectManager`, o `ManagerOfManager` que subió desde él, A-1) es un nivel del jefe directo;
    - el de un usuario nombrado es un nivel de ese usuario;
    - el de RH es un nivel del jefe directo que fue a RH porque no había jefe (A-2, `SUPUESTO` 25) si ese día `Correction.employee_request_approver` del trabajador manda al jefe, y un nivel de RH si no.

    Se usa la política del día del cambio, no la de la fecha en que se congeló la ruta (`PA-F2-004-13`).
42. `SUPUESTO:` (4d) **el paso nuevo no lleva delegación hasta 4c** (`ApprovalDelegations.Apply`), **y nadie recibe un aviso hasta `ApprovalStepOpenedV1` (4i).** RN-205 pide avisar a los dos jefes y al trabajador. Mientras tanto, el nuevo jefe ve el paso en su bandeja y el anterior deja de verlo.
43. `SUPUESTO:` (4d) **un paso se reemplaza solo si cambia la persona.** Si el nuevo cálculo da la misma persona (o RH otra vez), el paso se queda, aunque su tipo pasara de `DirectManager` a `ManagerOfManager`. Así, una entrega repetida o un evento viejo no mueven nada. Un paso delegado se queda mientras su delegante sea el jefe que da la cadena.
44. `SUPUESTO:` (4d) **solo se revisan los pasos del trabajador cuyo jefe cambió**, no los de quienes dependen de él con un nivel `ManagerOfManager`. 19h solo abre pasos de un nivel, y un paso del jefe del jefe solo aparece si el jefe directo está en conflicto, lo que no pasa mientras el solicitante sea el trabajador. Con la ruta multinivel (4i) ese caso se revisa.
45. `SUPUESTO:` (4d) **solo publica el cambio de jefe (`POST /employees/{id}/manager`).** La baja de un jefe termina las asignaciones de quienes dependen de él (`ManagerTree.EndAsync`), pero no les da un jefe nuevo. Sus pasos pendientes se quedan con el jefe dado de baja hasta que RH los resuelva (A-4) o los reasigne (4d-2) (`PA-F2-004-14`).
46. `SUPUESTO:` (4d) **al reubicar, el solicitante se reconoce solo por su usuario**, porque el paso no guarda su expediente (`SUPUESTO` 6): un nuevo jefe que fuera el solicitante sin ser el trabajador no se detecta. En esta versión el solicitante de una corrección siempre es el trabajador, y `DecideApproval` le impide decidir sobre lo suyo.
47. `SUPUESTO:` (4d-2) **el contrato de `POST /approvals/{stepId}/reassign`, que 07 no define** (`PA-F2-004-15`):
    - el cuerpo es `{"assignee":"HrOfScope","reasonCode":"…"}` o `{"assignee":"SpecificUser","userId":"…","reasonCode":"…"}`. Con `SpecificUser`, `userId` es obligatorio y nunca el UUID vacío; con `HrOfScope` no va. Cualquier otro miembro, u otro valor de `assignee`, da 400, y los mensajes nunca repiten lo enviado;
    - el motivo es obligatorio: `reasonCode`, un código de un catálogo cerrado (`ApproverUnavailable`, `WrongApprover`, `ApproverConflict`, `Other`) con su nombre exacto y sin texto libre, que se guarda en el `Reason` de la auditoría (la opción (b) de `PA-F2-004-15`). No hay migración ni cambio en el inventario de D56;
    - la respuesta es 200 con el paso nuevo, como en la decisión: `stepId`, `supersededStepId`, `subjectType`, `subjectId`, `level`, `assignee`, `userId`, `status` (`Pending`), `dueAt`, `reassignedAt` (07 `Instant`) y `etag`, más la cabecera `ETag`;
    - el paso viejo queda `Superseded` y el nuevo conserva su vencimiento y su nivel de escalamiento (`PA-F2-004-9`), sin delegación (`SUPUESTO` 42);
    - el destino nunca es el trabajador ni el solicitante, y nadie reasigna un paso sobre su propio registro o que pidió: 403 `ConflictOfInterest` (RN-201);
    - un paso que ya no está pendiente da 409 `InvalidStateTransition`, igual que el mismo aprobador y un usuario que no decide aprobaciones de ese trabajador (`SUPUESTO` 92);
    - reasignar nunca decide (D14).
48. `SUPUESTO:` (4d) **un `OpenApprovalV1` de un sujeto creado antes del día del cambio, entregado después de que se reubicaron los pasos, abre el paso con el jefe de la fecha de creación** (RN-200), y ese paso ya no se reubica. Hace falta que la entrega se retrase de un día a otro, porque el organigrama se lee por día local y el cambio vale desde su primer día. RH del alcance lo puede decidir (A-4), y 4d-2 lo puede reasignar.

Los `SUPUESTO` 39 a 48 y las preguntas `PA-F2-004-13` a `PA-F2-004-15` son de 4d; 4c-1 sigue después.

49. `SUPUESTO:` (4c-1) **el cuerpo y la respuesta de `/approval-delegations`, que 07 no define** (`PA-F2-004-16`):
    - crear: `{"delegatorEmployeeId":"…","delegateEmployeeId":"…","startDate":"AAAA-MM-DD","endDate":"AAAA-MM-DD","subjectKinds":["Vacation"],"reassignPending":false}`, con los nombres de 06. Sin `delegatorEmployeeId`, la delegación es del expediente de quien la crea. `isDefault`, `status` o cualquier otro miembro dan 400 (`SUPUESTO` 31);
    - la vista: `id`, `delegator` y `delegate` (`id` y `displayName`), `startDate`, `endDate`, `subjectKinds` en orden ordinal, `reassignPending`, `status` (`Active` o `Ended`, `SUPUESTO` 29) y `etag`. Programada, vigente o vencida salen de las fechas;
    - la lista es una página `{"items":[…],"nextCursor":…}` sin filtros, de la de primer día más reciente a la más antigua;
    - terminar no lleva cuerpo y devuelve la vista con el `ETag` nuevo.
50. `SUPUESTO:` (4c-1) **quién:**
    - Las tres operaciones piden `Approval.Decide`, el permiso de 07 §2.3 para "bandeja, decisiones y delegaciones". Por eso `x-roles` es `MGR, HR, ADM` y no solo el `MGR, HR` de la fila de 07: en la matriz, ADM tiene alcance de tenant.
    - El jefe crea y termina las suyas (su permiso de equipo y su propio expediente). RH, las de los jefes adscritos a sus unidades, y ADM, todas. Fuera del alcance, 404, sin decir si existe la delegación o el jefe.
    - El delegado no tiene que estar al alcance de quien crea, porque RN-202 permite "otro jefe o RH", pero tiene que existir en el tenant (404). Ve la delegación en la lista y no la termina.
    - No se revisa que el delegante tenga equipo: la delegación de quien no es jefe no aplica a ningún paso.
51. `SUPUESTO:` (4c-1) **los errores que 07 no nombra** (`PA-F2-004-16`):
    - un traslape es 409 con un código nuevo, `ApprovalDelegationOverlap`, que 07 §1.3 no tiene;
    - un jefe o un delegado sin relación laboral vigente es 409 `InvalidStateTransition`, y también terminar una delegación terminada o vencida (07 §1.3: una transición que el estado no admite).
52. `SUPUESTO:` (4c-1) **"hoy" es el día del centro de trabajo vigente del delegante**, en su zona (`SUPUESTO` 30). Se lee con `GetPunchContextAsync`, como la hora de un marcaje. El primer día es hoy o después, porque una delegación no cambia el pasado (400 `startDate`), y no hay un largo máximo. Al terminar, si el delegante ya no tiene relación vigente, se usa la zona de referencia del país (`America/Mexico_City`, 03 §12): la delegación de alguien que se fue también se puede terminar.
53. `SUPUESTO:` (4c-1) **terminar** (`POST /{id}/end`) deja `Status = Ended` y conserva `StartDate` y `EndDate` (`SUPUESTO` 29). Una programada que se termina queda cancelada; una vigente deja de aplicarse a los pasos que se abran después (4c-2). Una terminada, o una cuyo último día ya pasó, da 409, porque su fin ya ocurrió. Los pasos ya delegados no se mueven (`PA-F2-004-6`, sin cambios).
54. `SUPUESTO:` (4c-1) **el traslape** se busca solo entre las filas `Active` del mismo delegante que comparten un día y un tipo. Una `Ended` no cuenta, aunque sus fechas sigan, porque ya no aplica.
    - Una fila con `SubjectKindsJson` no canónico (`SUPUESTO` 32) cuenta como si tuviera todos los tipos: el traslape falla cerrado. Su vista también falla, en vez de mostrar tipos inventados. Por la API nunca se escribe una así.
    - Dos creaciones simultáneas del mismo delegante se ordenan con un candado de aplicación por delegante (`sp_getapplock` de la transacción, como `RequestsLocks`), porque un índice único no expresa un traslape de fechas.
55. `SUPUESTO:` (4c-1) **`ReassignPending` se guarda como llegó** y todavía no mueve pasos: pasar los pendientes del delegante al delegado (`Reassign`) es de 4c-2.
56. `SUPUESTO:` (4c-1) **sin avisos ni eventos.** Crear o terminar una delegación no escribe en el outbox ni manda avisos (el aviso al delegado y al equipo de RF-ADM-010 es de 4c-2), y no escribe nada en los logs. La auditoría lleva solo ids y códigos (`SUPUESTO` 34). Terminar pide `Idempotency-Key`, por la `K` de la fila de 07, además de `If-Match` (07 §1.6); la misma llave repite la respuesta.
57. `SUPUESTO:` (4e-1) **`Origin` es vc(24), no el vc(16) de 06.** `NoticeClassification`, uno de los valores que 06 le da, tiene 20 caracteres y no cabe. Se agranda la columna en vez de abreviar el valor (`PA-F2-004-18`).
58. `SUPUESTO:` (4e-1) **`EffectiveFrom` y `EffectiveTo` se incluyen los dos**, en la zona de referencia del trabajador, y `EffectiveTo >= EffectiveFrom` (`CK_Request_EffectiveDates`). Una solicitud de un día tiene las dos fechas iguales, como una delegación (`SUPUESTO` 30).
59. `SUPUESTO:` (4e-1) **una contrapropuesta sin respuesta vence** (`CounterProposed` → `Expired`, por el sistema), como una solicitud pendiente: nunca se aprueba ni se rechaza por silencio (D14). 03 RN-184 no lo dice, y cuándo vence lo decide el subtipo (BLK-F2-009). Una cancelación pedida (`CancellationRequested`) no tiene transición del sistema: sigue aprobada hasta que el jefe la decide (`PA-F2-004-19`).
60. `SUPUESTO:` (4e-1) **los valores de `EventType`**, que 06 no da, son `Submitted` y uno por fila de la máquina: `LevelApproved`, `Approved`, `Rejected`, `Cancelled`, `Expired`, `CounterProposed`, `CounterProposalAccepted`, `CounterProposalRejected`, `CancellationRequested`, `CancellationApproved`, `CancellationRejected`, `Revoked`, `Validated` y `Superseded`.
    - `FromStatus` es nulo solo en el envío.
    - `Level` y `DelegatedFromEmployeeId` solo van en los eventos de un aprobador.
    - Los actos que no cambian el estado son de sus subtipos: el regreso anticipado y la cancelación por la empresa de RN-184 (que dejan `Approved`), o la "otra hora" autorizada de RN-182 (`PayloadJson`). Cada subtipo agregará su evento y ampliará el `CHECK`. Quitar y volver a crear un `CHECK` no es un cambio _contract_ para `check_expand_contract.py`.
61. `SUPUESTO:` (4e-1) **con qué estado nace cada tipo** (`RequestMachine.Openings`):
    - `Pending`, todos los que tienen ruta (todos menos la incapacidad);
    - `Approved`, una vacación (las colectivas de RN-111) y una extra (la asignación directa de RN-186);
    - `PendingValidation`, una incapacidad que envía el trabajador, y `Validated`, una que captura RH (RN-122).

    Qué origen abre qué estado lo decide cada subtipo. La aceptación de una extra asignada por el trabajador, "opcional por política" en RN-186, no tiene estado en la máquina común (`PA-F2-004-21`).
62. `SUPUESTO:` (4e-1) **el trabajador es el beneficiario** (`EmployeeId`), aunque otra persona presente la solicitud por él (`RequesterUserId`, con `Origin` `Manager` o `Hr`). El trabajador cancela y responde una contrapropuesta. Haberla presentado no da derecho a cancelarla: RH la cancela como RH, y un jefe no la cancela (`PA-F2-004-20`).
63. `SUPUESTO:` (4e-1) **RH del alcance (y ADM, con alcance de tenant en 07 §2.3)**:
    - cancela una solicitud pendiente (07 `/cancel`: "EMP, HR");
    - revoca un permiso aprobado (RN-182, 07 `/revoke`);
    - valida, rechaza o reemplaza una incapacidad (RN-122, RN-185).

    No cancela una solicitud aprobada: la "cancelación por la empresa con aceptación" de RN-184 es otro flujo, del subtipo (`PA-F2-004-20`).
64. `SUPUESTO:` (4e-1) **una extra aprobada no se cancela en la máquina común.** RN-186 no tiene esa fila, así que `Cancel` sobre una extra aprobada da `RequestAlreadyResolved` (`PA-F2-004-21`).
65. `SUPUESTO:` (4e-1) **quien llama calcula los hechos** (`RequestFacts`):
    - si el nivel abierto es el último de la ruta congelada;
    - si ya empezó lo que pide (la hora autorizada de un permiso o el primer día de una ausencia);
    - si se cancela sin aprobación según RN-108 (`inicio − ahora ≥ P.Vacation.auto_cancel_min_days_before`), con el valor que el subtipo lee de la política vigente, nunca una constante.

    Una licencia (`Leave`) sigue la misma regla, porque RN-185 le da "el mismo ciclo que RN-184" (`PA-F2-004-23`). Las demás validaciones de 03 (anticipación, saldo, traslapes, comentario obligatorio) son de los subtipos.
66. `SUPUESTO:` (4e-1) **el conflicto de interés de la máquina** (RN-201):
    - nadie decide sobre su propia solicitud, ni como aprobador ni como RH al revocar, validar, rechazar o reemplazar;
    - un aprobador nunca decide lo que presentó él (03: "≠ solicitante"), en ninguno de sus actos: aprobar, rechazar, contraproponer o resolver una cancelación;
    - cancelar no es decidir: RH que es el trabajador retira su propia solicitud como trabajador.

    El resto de RN-201 (la cadena, A-1, A-4) sigue en `ApprovalAuthority` (4a), y la máquina recibe sus partes.
67. `SUPUESTO:` (4e-1) **el orden de los rechazos** (07 §1.3):
    1. Sin fila para el estado: `RequestAlreadyResolved` (409) si la solicitud ya tuvo su resolución y su tipo admite el acto en otro estado ("la primera resolución gana"); si no, `InvalidStateTransition` (409).
    2. Con fila, pero la persona no tiene el papel: `Forbidden` (403).
    3. Todas sus filas son sobre algo propio: `ConflictOfInterest` (403).
    4. Tiene el papel, pero no se cumple la condición (el último nivel, que no haya empezado): `InvalidStateTransition`.

    4e-2 decide si a alguien fuera del alcance se le responde 404 en vez de 403, como en las delegaciones (`SUPUESTO` 50).
68. `SUPUESTO:` (4e-1) **`ResolvedAtUtc` es la hora de la resolución vigente.** La tiene una solicitud aprobada, validada o terminal, y también una `CancellationRequested`, que sigue aprobada mientras se decide. No la tiene una pendiente, contrapropuesta o pendiente de validación (`CK_Request_Resolution`). Cada resolución la vuelve a escribir (al cancelar una aprobada, queda la hora de la cancelación), y la historia completa está en los eventos. `CurrentLevel` es el nivel abierto mientras la solicitud está pendiente, desde 1 (`CK_Request_CurrentLevel`). En otro estado guarda el último nivel que tuvo, o 0 si nunca tuvo ruta.
69. `SUPUESTO:` (4e-1) **`ActorKind` de un evento es `User` o `System`.** 06 §1.4 admite también `Kiosk` y `Support` en el bloque `[E]`, pero nadie solicita ni decide desde un kiosco, y soporte solo lee API-Requests (07 §2.3, SUP R). El sistema registra solo el vencimiento, sin usuario ni "en nombre de"; una persona registra todo lo demás con su usuario (`CK_RequestEvent_Actor`). Así la base también cuida D14 (`PA-F2-004-22`).
70. `SUPUESTO:` (4e-1) **`RouteSnapshotJson` solo se comprueba con `ISJSON`**, porque su forma es de 4i (`PA-F2-004-2`). Una solicitud sin ruta (una incapacidad, o una que nace aprobada) guarda `[]`.
71. `SUPUESTO:` (4e-1) **el diseño físico:**
    - El índice agrupado de `req.Request` es `UQ_Request_TenantId_Id` (06 §1.4: el tenant primero). Es también la llave a la que apuntan los eventos con su tenant, porque una llave foránea se comprueba sin RLS (como `UQ_ApprovalStep_TenantId_Id`, MINOR de #120).
    - El de `req.RequestEvent` es `CIX_RequestEvent`, que también sirve a su llave foránea.
    - `NoteId` no tiene llave foránea, como en `req.ApprovalStep`.
    - `SubmittedAtUtc` y `RecordedAtUtc` no tienen valor por defecto: los pone la aplicación con la hora confiable del servidor (NodaTime).
    - El índice de vencimiento de 06 solo cubre `Pending`, aunque una contrapropuesta también vence (`SUPUESTO` 59, `PA-F2-004-19`).
72. `SUPUESTO:` (4e-1) **las dos tablas son de la categoría `Requests` con `HandlerPending 33i-1`**, como las de 4b (`SUPUESTO` 33): nombran al trabajador, a quien presentó la solicitud y a quien actuó. Sus handlers los escribe una rebanada de 33i-1 de BLK-F1-033, en `Requests/Retention` sobre `RequestsStoreHandler`, **antes de que el primer subtipo (BLK-F2-005) escriba una solicitud con datos reales** (D56). Mientras tanto, las tablas están vacías. **Actualización (BLK-F1-033 parte 33i-1e-4, §28 de su nota):** los handlers existen ya, en `Requests/Retention` sobre `RequestsStoreHandler`, y las dos líneas están `Handled`. El titular de una solicitud y de sus eventos es su beneficiario (`EmployeeId`). Quién la presentó, la creó o la cambió y quién actuó en un evento se entregan solo si fue el titular; la ruta congelada, el jefe por cuya delegación se decidió y el `PayloadJson` se retienen con su marca, y una ruta o un `PayloadJson` que no se leen como JSON hacen fallar el acceso cerrado. Las dos tablas se conservan como el paso: la supresión no procede, la disociación por plazo las deja seudónimas, el bloqueo por plazo espera BLK-F2-001 y nada se borra.
73. `SUPUESTO:` (4e-2a) **las tres lecturas piden `Request.View`.** Es el único permiso de lectura de la fila de 07 §2.3 (S · T · O · A · O R · O R · R). `GET /me/requests` lista las solicitudes del expediente de la persona, y `GET /requests` las de su alcance; un trabajador que llama la segunda ve solo las suyas (S), como en las listas de correcciones (19i-2). `x-roles` sale de la matriz, así que incluye a SUP, que la matriz deja leer y la fila de 07 no nombra. `x-rf` va vacío: los CA de RF-INC-012 son de la bandeja y de la cancelación, y se acreditan en 4n.
74. `SUPUESTO:` (4e-2a) **el orden y el rango.**
    - El orden es la fecha de efecto más reciente primero (`EffectiveFrom` y luego el id, de mayor a menor), por RF-INC-012 ("orden por fecha de efecto") y para que UX-030 muestre arriba lo próximo y lo reciente. La bandeja del aprobador tiene su propio orden (19h).
    - `from` y `to` dejan las solicitudes cuyos días de efecto tocan el rango (`EffectiveTo ≥ from` y `EffectiveFrom ≤ to`): una vacación del 1 al 10 sale en una lista desde el 5. Los dos son días `AAAA-MM-DD` incluidos (07 §1.5), sin zona, como las columnas.
75. `SUPUESTO:` (4e-2a) **los filtros y el cursor.**
    - `type` y `status` se repiten (`type=Vacation&type=Leave`) y llevan los nombres exactos de 06: otro caso, un número o un tipo que no es de una solicitud (una corrección) dan 400, y el mensaje nunca repite lo enviado.
    - El cursor guarda el primer día de efecto y el id de la última fila, junto con los filtros en forma canónica (sin repetir y en orden). Un cursor de la otra lista, o con otros filtros, da 400, como en las correcciones. Un cursor hecho a mano con el año 0 también da 400, y no 500 (el MINOR de #476).
    - `limit` va de 1 a 200, y sin él la página es de 50 (07 §1.5).
76. `SUPUESTO:` (4e-2a) **lo que muestra cada lectura.**
    - La lista no muestra el motivo, la nota ni la carga: el motivo de una incapacidad o de una licencia puede ser un dato de salud, y nómina y auditoría leen la lista de todo su alcance.
    - El detalle muestra la línea de tiempo con nombres. Tampoco muestra el código del motivo: su catálogo es de cada subtipo, que decide también quién lo ve (un jefe que aprueba lo necesita; nómina y auditoría tal vez no). No muestra los textos libres (la nota de la solicitud y el comentario de un evento), cuyo tipo de nota todavía no existe (`CK_RequestNote_Kind` solo admite `DecisionComment`), ni la carga de un evento, cuya forma es de cada subtipo.
    - Tampoco muestra la ruta congelada, cuya forma es de 4i (`PA-F2-004-2`), ni los pasos, porque ninguna solicitud abre uno todavía, ni el contexto del aprobador, que es de los subtipos. Llegan con las partes que los escriben (`PA-F2-004-24`).
77. `SUPUESTO:` (4e-2a) **"Involucrados" (07, el detalle) es quien alcanza al trabajador con `Request.View`**: el trabajador sus solicitudes, el jefe su equipo, RH, nómina y auditoría su alcance, ADM todo el tenant y soporte con su acceso de lectura. Es la misma lectura que el detalle de una corrección (19i-1). Fuera de ese alcance la solicitud no existe para quien llama: 404, igual que un id que no existe o de otro tenant (07 §2.3). Esto responde, para las lecturas, la duda de `SUPUESTO` 67 sobre 404 o 403. Quien la presentó y ya no la alcanza (RH que cambió de unidad), o un delegado sin equipo, no la ven; el asignado de un paso de la solicitud se agregará cuando las solicitudes abran pasos (4i, `PA-F2-004-24`).
78. `SUPUESTO:` (4e-2a) **los nombres de la línea de tiempo.** Las personas que actuaron (actor, "en nombre de", quien presentó la solicitud) van solo por el nombre que muestra el tenant, sin su id de usuario. El trabajador y el jefe que delegó van con su id de expediente y su nombre, como en las delegaciones. Una persona que ya no está en el tenant sale con `null`, nunca con un error. Las lecturas no escriben auditoría, como el resto de las lecturas de 07.
79. `SUPUESTO:` (4e-2b) **los permisos de cancelar y revocar** (`PA-F2-004-25`, opción (a)): `Request.Cancel` del trabajador (S) y de RH (O), y `Request.Revoke` de RH (O), como las filas de `/cancel` ("EMP, HR") y `/revoke` ("HR") de 07, con la versión 11 de la matriz. ADM no tiene ninguno de los dos porque esas filas no lo nombran, aunque la matriz de 07 §2.3 le da A en API-Requests y la recomendación de `PA-F2-004-25` lo incluía. Esto corrige "y ADM" en `SUPUESTO` 63. El jefe tampoco los tiene: recibe 403 por el permiso, antes de la máquina. `Request.SubmitOwn` ya no dice que cancela.
80. `SUPUESTO:` (4e-2b) **el motivo de una revocación es un código de un catálogo cerrado** (`PA-F2-004-26`, la elección conservadora). 03 y 06 no tienen ese catálogo, así que es corto, del código y no del tenant (`PA-F2-004-28`):
    - `OperationalNeed`: la operación necesita al trabajador en ese tiempo;
    - `WorkerRequest`: el trabajador lo pidió cuando ya no podía cancelarlo;
    - `ApprovedInError`: se aprobó por error;
    - `Other`.

    Se guarda como `{"reasonCode":"…"}` en `PayloadJson` del evento `Revoked`, sin texto libre (ni nota ni tipo de nota nuevo), y va en `Reason` de la bitácora.
81. `SUPUESTO:` (4e-2b) **404 fuera del alcance del permiso del acto, y las partes.** Una solicitud que el alcance de `Request.Cancel` o `Request.Revoke` no alcanza, una de otro tenant y una que no existe dan el mismo 404, como en las lecturas (`SUPUESTO` 77). Esto responde, para las escrituras, la duda de `SUPUESTO` 67. Dentro del alcance, la persona juega estas partes:
    - el trabajador, si su expediente es el de la solicitud;
    - el solicitante, si la presentó;
    - RH, si sus unidades (o todo el tenant) alcanzan al trabajador.

    Nunca es aprobador: ninguna solicitud abre pasos todavía (4i), y un aprobador no cancela ni revoca. Un 403 de la máquina (`Forbidden`: RH ante una aprobada) solo le llega a quien ya alcanza la solicitud.
82. `SUPUESTO:` (4e-2b) **una vacación o una licencia aprobadas no se cancelan en la base** (`PA-F2-004-26`). Dan 409 `InvalidStateTransition`, con aprobación o sin ella, hasta que su subtipo (BLK-F2-008 y BLK-F2-010) lea `P.Vacation.auto_cancel_min_days_before` de la política vigente y reintegre los días; nunca con una constante. Lo demás sigue a la máquina:
    - una contrapropuesta no se cancela, porque el trabajador la acepta o la rechaza;
    - una extra aprobada da `RequestAlreadyResolved` (`SUPUESTO` 64);
    - RH no cancela una aprobada (`SUPUESTO` 63).
83. `SUPUESTO:` (4e-2b) **cuándo empieza un permiso** (`PA-F2-004-27`). RN-182 habla de la hora autorizada, que es del subtipo (BLK-F2-005). Mientras llega, un permiso empieza al inicio de su primer día (`EffectiveFrom`, 00:00):
    - en la zona del centro de trabajo vigente del trabajador (`IOrganizationQueries.GetPunchContextAsync`, como el "hoy" de 4c-1);
    - o en la zona de referencia de 03 §12, si no tiene relación laboral vigente.

    Así, el día del permiso ya no se cancela ni se revoca. Es la lectura conservadora: rechaza de más, pero nunca deja cancelar ni revocar algo que ya empezó. Solo se calcula al cancelar o revocar una aprobada, las dos filas con esa condición:
    - RN-182 deja al trabajador cancelar "antes de la hora autorizada";
    - y a RH revocar "antes de la fecha o con recálculo". El recálculo de lo que ya pasó es de BLK-F2-005, así que mientras llega un permiso que ya empezó no se revoca (409 `InvalidStateTransition`).

    La primera versión de 4e-2b dejaba revocarlo sin recálculo; lo corrigió el MAJOR de la revisión de #482.
84. `SUPUESTO:` (4e-2b) **todavía no hay aviso al aprobador.** RF-INC-012 CA2 pide avisarle cuando el trabajador cancela, y 09 §7.2 tiene el evento N-06 ("Solicitud cancelada por el trabajador → Aprobador, In-app"). Pero:
    - el catálogo del código (`NotificationEventCode`) no tiene N-06;
    - `Requests.Contracts` no publica ningún evento de solicitud;
    - ninguna solicitud tiene aprobador todavía, porque sus pasos llegan en 4i.

    No se inventa el evento. El aviso queda para 4n, con N-06 en el catálogo y el aprobador del paso abierto (`PA-F2-004-29`), y RF-INC-012 no se acredita.
85. `SUPUESTO:` (4e-2b) **lo que escribe cada acto.**
    - En `req.RequestEvent` (append-only), un evento `Cancelled` o `Revoked` desde el estado vigente a `Cancelled`. Su `ActorKind` es `User`, con el usuario de quien actúa. No lleva nivel, delegación, nota ni "en nombre de": nadie actúa por otro al cancelar o revocar, porque la delegación es de los aprobadores.
    - En `req.Request`, la proyección: `Status`, `ResolvedAtUtc` con la hora del evento (`SUPUESTO` 68), `UpdatedAtUtc` y `UpdatedByUserId`. `CurrentLevel`, `ExpiresAtUtc`, `ReasonCode` y la ruta no cambian.

    El evento original nunca se toca: la historia está en los eventos.
86. `SUPUESTO:` (4e-2b) **el orden de las respuestas:** 404 por el alcance, luego la decisión de la máquina (409 o 403), luego `If-Match` (412) y, al final, la escritura. Así, quien trae una versión vieja de una solicitud ya resuelta recibe `RequestAlreadyResolved`, que dice más que un 412. Una escritura concurrente entre la lectura y el guardado da 412 por `RowVersion`. La validación del cuerpo (400) va antes que todo, en el pipeline.
87. `SUPUESTO:` (4e-2b) **la respuesta** es 200 con `requestId`, `eventType`, `fromStatus`, `status`, `recordedAt` (07 `Instant`) y `etag`, más el mismo `ETag` en la cabecera, como una decisión de 19h o el fin de una delegación de 4c-1. 07 no define la respuesta. La línea de tiempo se ve al leer otra vez el detalle.
88. `SUPUESTO:` (4e-2b) **quién ve el motivo de una revocación.** Corrige `SUPUESTO` 76 solo para ese evento. El detalle muestra `reasonCode` en un evento `Revoked` cuya carga es exactamente `{"reasonCode":"…"}` con un código del catálogo, y el acceso ARCO lo entrega con la misma regla: la persona titular tiene derecho a saber por qué le quitaron un permiso, y es un código cerrado, sin datos de salud. Lo ven todos los que leen el detalle (`Request.View`, `SUPUESTO` 77). Cualquier otra carga sigue fuera del detalle y retenida en el acceso con su marca, y una que no se lee como JSON estricto hace fallar el acceso, como antes.
89. `SUPUESTO:` (4e-2b) **la bitácora:** `RequestCancelled` o `RequestRevoked` sobre `Request`, con su id, el alcance (`employeeId`, `requestType`, `eventType`), el cambio de `Status` y, en la revocación, el código del motivo en `Reason`. Nunca nombres ni texto libre.
90. `SUPUESTO:` (4e-2b) **cancelar una pendiente no toca pasos**, porque ninguna solicitud abre uno todavía. Cuando 4i abra los pasos de las solicitudes, cancelar o revocar tendrá que cancelar el paso abierto en la misma transacción, como `CancelApprovalV1` en 19h-2.

Los `SUPUESTO` 91 a 95 y la pregunta `PA-F2-004-30` son de 4d-2; el `SUPUESTO` 47, de 4d, se reescribió con lo que 4d-2 implementa.

91. `SUPUESTO:` (4d-2) **quién y en qué orden se responde.**
    - Reasigna quien tiene `Approval.Reassign`: RH sobre los trabajadores de sus unidades (O) y el administrador sobre todo el tenant (A). Sin el permiso, 403. El jefe decide, pero no reasigna.
    - El orden:
      1. 400 por el cuerpo, en el pipeline.
      2. 404 si el paso no existe o el alcance no llega a su trabajador (SEC-028, 07 §2.3).
      3. 404 si el usuario de destino no es miembro activo del tenant, sea de otro tenant o de ninguno.
      4. Bajo el candado del sujeto, 403 `ConflictOfInterest` para quien reasigna.
      5. 409 si el paso ya no está pendiente.
      6. 403 `ConflictOfInterest` para el destino.
      7. 409 si es el mismo aprobador o un usuario que no decide aprobaciones de ese trabajador.
      8. 412 por `If-Match`.
    - El destino se resuelve antes que el estado del paso. Así, un `userId` de otro tenant da 404 también sobre un paso propio ya reemplazado (la prueba mixta de TST-050).
92. `SUPUESTO:` (4d-2) **a quién se reasigna** (`PA-F2-004-30`).
    - A RH del alcance (un grupo) o a un usuario activo del tenant que tenga `Approval.Decide` en alguno de sus roles vigentes con un alcance que llegue al trabajador del paso (SEC-028: rol y alcance, con denegación por defecto): su jefe, si el alcance de jefe de la empresa lo incluye (`IManagerReachPolicy`; hoy, los reportes directos), RH de sus unidades o un administrador. Así nadie recibe en su bandeja la tarjeta de alguien fuera de su alcance. El permiso se cuenta como en una sesión con segundo factor, porque todos los roles que lo tienen lo piden (SEC-024).
    - Un usuario sin el permiso, o cuyo alcance no llega al trabajador, da 409 `InvalidStateTransition`: el paso nunca sería suyo. Es el mismo criterio que `SUPUESTO` 51 usa para un delegado sin relación vigente: un estado que no admite la transición.
    - Nunca se reasigna a un jefe de la cadena por su tipo (`DirectManager`, `ManagerOfManager`), porque eso es la reubicación automática de RN-205 (4d-1), ni por delegación. A un jefe se le nombra como usuario.
    - El paso de un `SpecificUser` guarda el usuario y, si lo tiene, su expediente. Con el expediente, `CK_ApprovalStep_NotOwnSubject` también impide en la base que el trabajador sea su propio aprobador.
    - El mismo aprobador da 409: RH a RH, el jefe por su nombre, el delegado de un paso delegado (`SUPUESTO` 43) o el mismo usuario.
93. `SUPUESTO:` (4d-2) **el paso de un usuario nombrado es suyo**: entra en su bandeja y él lo decide por su usuario, no por su equipo ni por sus unidades. Su alcance se revisa al reasignar (`SUPUESTO` 92) y no en cada lectura, como el paso de un delegado (RN-202): si después lo pierde, el paso lo sigue esperando hasta que RH lo reasigne o lo decida. RH del alcance lo sigue viendo y lo puede decidir (A-4).
    - Un paso que RH manda a RH puede volver a moverse con un `ManagerChangedV1` posterior, si la política del trabajador manda al jefe (`SUPUESTO` 25 y 41).
    - Un paso de un `SpecificUser` nunca se mueve por un cambio de jefe (4d-1).
94. `SUPUESTO:` (4d-2) **`If-Match` es opcional**, como en la decisión de 19h-3 en la misma API: sin él se usa la versión vigente, y con otra versión da 412 `ConcurrencyConflict`. `Idempotency-Key` es obligatoria (la `K` de 07): sin ella da 428, y la misma llave repite la respuesta con `Idempotent-Replayed: true`.
95. `SUPUESTO:` (4d-2) **lo que escribe**, en una sola transacción y bajo el candado del sujeto (`RequestsLocks`):
    - el paso viejo queda `Superseded`, con `UpdatedByUserId` de quien reasigna;
    - el nuevo, con `CreatedByUserId` de quien reasigna;
    - en la bitácora, `ApprovalStepReassigned` sobre el paso viejo, con el usuario como actor; el alcance (`subjectType`, `subjectId`, `employeeId`, `replacementStepId` y `cause` = `Reassign`); los cambios de `Status`, `AssigneeKind`, `AssigneeEmployeeId` y `AssigneeUserId`; y el código del motivo en `Reason`. Solo ids y códigos.

    No escribe en el outbox: ni `ApprovalDecidedV1` (D14) ni un aviso, que llega con `ApprovalStepOpenedV1` en 4i (`SUPUESTO` 42). La decisión no toma el candado: si llega entre la lectura y el guardado, gana (RN-203), y la reasignación da 409 por `RowVersion`.

96. `SUPUESTO:` (4g-1) **los tipos de una delegación son los doce nombres de `RouteSubjectKind`** (06 ENT-ApprovalRoute `SubjectKind`), que la web repite en ese orden con sus palabras en es-MX, porque 07 no da la lista ni el contrato la enumera (`subjectKinds` es un arreglo de texto). Un tipo que la API agregue y la web no conozca se muestra por su nombre, al final, y 4g-2 nunca lo ofrece.
97. `SUPUESTO:` (4g-1) **la fase de una delegación sale de su estado y de sus fechas**, comparadas como texto con hoy por el reloj del servidor en la zona del navegador:
    - `Ended` es "Terminada";
    - `Active` es "Programada" si su primer día es posterior a hoy, "Concluida" si su último día es anterior, y "Vigente" en otro caso, también el primer y el último día;
    - otro estado se muestra tal como llega y no se termina.

    Las fechas de la API están en la zona del centro de trabajo del jefe (`SUPUESTO` 52). Cerca de la medianoche, una fila puede mostrar la fase del día de al lado; si la página ofrece terminar una que ya concluyó, la API da 409 y la página lo dice.
98. `SUPUESTO:` (4g-1) **la lista se lee completa y se filtra en el navegador.** `GET /approval-delegations` no tiene filtros (`SUPUESTO` 49, `PA-F2-004-16`): la página pide todas sus páginas de 200 y muestra las programadas y las vigentes, que son las "activas y programadas" de UX-094 y las únicas que se pueden terminar. Con la casilla, también las concluidas y las terminadas, en el orden de la API. Un filtro de la API ahorraría leer las pasadas.
99. `SUPUESTO:` (4g-1) **la pestaña y su ruta piden `Approval.Decide` sobre otros**, el permiso de las tres operaciones (`SUPUESTO` 50): la tienen el jefe y el delegado (equipo), RH (sus unidades) y ADM. La página muestra todo lo que la API responde y ofrece "Terminar" en cada fila abierta, también al delegado, a quien la API responde 404 (`SUPUESTO` 50); la página lo dice y vuelve a leer la lista. Quien solo lee la estructura no ve la pestaña y, en la dirección, recibe "Sin acceso" sin que se pida la lista. La interfaz nunca es la barrera.
100. `SUPUESTO:` (4g-1) **qué hace el término con cada respuesta** (07 §1.4 y §1.6). La llave es una por delegación y `etag`:
     - 200: dice "Se terminó…", olvida la llave y vuelve a leer la lista;
     - sin respuesta, o un 5xx: no se sabe si se terminó. Conserva la llave, vuelve a leer la lista y ofrece "Intentar de nuevo" con la misma llave y el mismo `If-Match`;
     - 409 `Conflict` con `Retry-After` (la primera sigue en curso): conserva la llave y ofrece "Intentar de nuevo", sin volver a leer;
     - 409 `Conflict` sin `Retry-After` (ya se hizo y su respuesta no se guardó): dice que ya se había terminado, olvida la llave y vuelve a leer la lista. Nunca lo reintenta;
     - 412, 409 `InvalidStateTransition` y 404: dicen su motivo, olvidan la llave y vuelven a leer la lista;
     - 403 dice que no hay permiso, y cualquier otro 4xx, que no se pudo, con el código de soporte. Los dos olvidan la llave;
     - 401: estas operaciones no llevan `x-reauth`, así que es una sesión terminada, y la página ofrece volver a entrar.
101. `SUPUESTO:` (4g-1) **el foco** (WCAG 2.4.3 y 4.1.3):
     - la confirmación se cierra con cualquier respuesta, y el foco pasa al resultado, una región `status` con nombre que siempre está en la página, porque la fila y su botón pueden ya no estar;
     - un rechazo se dice además en una `alert`;
     - "Intentar de nuevo" lleva el foco al resultado antes de desaparecer con el error que reintenta;
     - "Cancelar" devuelve el foco al botón que abrió la confirmación;
     - "Reintentar" de una lista que falló lleva el foco al título de la sección, porque el error se va con su botón.
102. `SUPUESTO:` (4g-1) **mientras 4c-2 no esté en `main`, la pestaña avisa** "Por ahora las delegaciones quedan registradas, pero aún no cambian quién recibe las solicitudes ni pasan las pendientes" (`SUPUESTO` 55). La columna "Pendientes" dice lo que se registró ("También las pendientes" o "Solo las nuevas"), no lo que se movió. 4c-2 quita el aviso (`PA-F2-004-33`).
103. `SUPUESTO:` (4f-1a) **Los filtros y sus contadores trabajan sobre lo leído.** La página lee todas las páginas de `GET /approvals/inbox` y filtra en el cliente, sin mandar `subjectType` ni `dueToday`: los contadores salen de una sola lectura (07 no da totales) y no hay una lectura por filtro. Cada contador cuenta lo que su filtro dejaría a la vista junto con el otro. El orden es el de la API (`dueAt` y luego el id: arriba la que escala antes); UX-051 pide "orden por fecha de efecto", que la bandeja no trae (`PA-F2-004-34`).
104. `SUPUESTO:` (4f-1a) **"Vencen hoy" y la urgencia.**
     - "Vencen hoy" es lo que la API llama `dueToday`: los pasos que escalan en las próximas 24 horas por el reloj del servidor, también los ya vencidos (`PA-F2-004-35`). Una nota bajo los filtros lo dice.
     - La urgencia: a menos de un día, cuánto falta ("Vence en 2 h 05 min") o cuánto pasó ("Venció hace 40 min"); más lejos, la fecha y la hora en la zona de referencia (`America/Mexico_City`), como las demás listas de RH.
     - El reloj es el del servidor (`serverNow`). La página lo vuelve a leer cada minuto, y la urgencia no está en una región viva, así que no se anuncia (09 §8.2).
105. `SUPUESTO:` (4f-1a) **Una tarjeta que la web no sabe leer muestra un texto genérico**, y la página nunca falla por ella. Es un `subjectType` distinto de `PunchCorrection`, o un `summary` de corrección con otra forma o con un día que no existe. Muestra el nombre, el tipo ("Otra solicitud"), el texto y la urgencia, y su filtro es "Otras", que solo aparece si hay alguna. En 4f-1b no ofrece acciones: nadie decide lo que la página no puede mostrar.
106. `SUPUESTO:` (4f-1a) **La tarjeta de una corrección** dice:
     - el día de la jornada con su día de la semana y qué cambia;
     - "Vigente: … → Propuesto: …" en la hora de pared de la jornada, como la da la API (`referenceTime`), nunca pasada por la zona del navegador, con la fecha si es otro día;
     - la hora propuesta, siempre "(estimada)" (D50), y la vigente como quedó: la tarjeta no dice si fue estimada, y una nota bajo la lista lo explica, como en UX-072;
     - el motivo del catálogo y, si corrige un periodo cerrado, que se registra como ajuste extemporáneo.
107. `SUPUESTO:` (4f-1a) **El contexto solo muestra los códigos que 07 define** (hoy `LateArrivals90Days`), cada uno con un entero no negativo. Cualquier otro código o valor se omite, sin fallar. La API todavía lo manda vacío.
108. `SUPUESTO:` (4f-1a) **"Por delegación de X" no se muestra.** `delegatedFrom` trae solo el id del jefe, sin nombre, y la web no puede leer el nombre de alguien fuera de su alcance. Se propone que la bandeja lo traiga (§17). "Escalada a ti" sale siempre que `escalated` es verdadero (`PA-F2-004-36`); la API no lo da hasta 4j.
109. `SUPUESTO:` (4f-1a) **La ruta es `/aprobaciones`, con una entrada propia en el menú tras "Mi equipo hoy"** (09 §3.4), para quien tiene `Approval.Decide` sobre otros. 09 §3.5 también pone la bandeja de RH bajo Asistencia (`PA-F2-004-37`). La interfaz no es la barrera: la API responde 404 fuera del alcance y 403 sin el permiso.
110. `SUPUESTO:` (4f-1a) **Mientras 4f-1b no llegue, la bandeja es de solo lectura y lo avisa**: "Por ahora esta bandeja solo muestra las solicitudes: aprobarlas y rechazarlas desde aquí llega en una próxima versión". Tampoco trae, ni en 4f-1b:
     - "Ver más", "Aprobar con otro valor", el filtro de alcance y "Reasignar" de RH, que llegan con el detalle (4f-3);
     - el modo selección, de 4l: hoy solo hay correcciones, que nunca van en lote (RN-206);
     - "Delegar mis aprobaciones", de 4g-2;
     - la actualización sola: la bandeja no usa `If-None-Match` ni se lee cada tanto, sino al entrar y con "Reintentar".

     **Actualización (4f-1b):** el aviso sale y la tarjeta ofrece "Aprobar" y "Rechazar" (`SUPUESTO` 111 a 113); lo demás de esta lista sigue fuera.
111. `SUPUESTO:` (4f-1b) **Qué hace una decisión con cada respuesta** (07 API-Approvals, §1.4 y §1.6). La llave es una por paso, `etag`, acción y comentario:
     - 200: dice "Aprobada: la corrección de … del …" o "Rechazada: …", saca la tarjeta, olvida la llave y vuelve a leer la bandeja;
     - sin respuesta, o un 5xx: no se sabe si se registró. Conserva la llave, vuelve a leer la bandeja y ofrece "Intentar de nuevo" con la misma llave, el mismo `If-Match` y el mismo comentario;
     - 409 `Conflict` con `Retry-After` (la primera sigue en curso): conserva la llave y ofrece "Intentar de nuevo", sin volver a leer;
     - 409 `Conflict` sin `Retry-After` (ya se registró y su respuesta no se guardó): dice que ya se había registrado, saca la tarjeta, olvida la llave y vuelve a leer. Nunca lo reintenta;
     - 409 `RequestAlreadyResolved` ("Esta solicitud ya se resolvió o se canceló") y 404 (cancelada o fuera del alcance): sacan la tarjeta, olvidan la llave y vuelven a leer;
     - 412: dice que la solicitud cambió, olvida la llave y vuelve a leer; la tarjeta se queda con su `etag` nuevo;
     - 403 `ConflictOfInterest` y otro 403 dicen su motivo. Un 422 dice el `detail` de la API (por ejemplo, la relación laboral del trabajador). Cualquier otro 4xx, también 422 `IdempotencyKeyReused`, dice que no se pudo, con el código de soporte. Todos olvidan la llave;
     - 401: estas operaciones no llevan `x-reauth`, así que es una sesión terminada. La página ofrece volver a entrar, y la tarjeta se queda.

     Actualización (4f-3b-1): la llave también lleva los `changes` de "Aprobar con otro valor". Un 400 ya no dice "no se pudo" con el código de soporte: como un 422, dice lo que da la API, los mensajes de sus campos o su `detail` (`SUPUESTO` 137). En la bandeja, un 400 solo llegaría con un cuerpo que la web no debería mandar.
112. `SUPUESTO:` (4f-1b) **El foco** (WCAG 2.4.3 y 4.1.3). A diferencia de 4g-1, no va al resultado: la bandeja sigue, y quien decide pasa a la solicitud siguiente.
     - El resultado se dice en una región `status` con nombre que siempre está en la página, y un rechazo, además, en una `alert`.
     - Cuando la tarjeta decidida sale, el foco pasa al título de la que toma su lugar o, si era la última, al título de la lista; nunca al `body`. Si el foco ya está en otro control, no se mueve.
     - "Intentar de nuevo" lleva el foco al título de su tarjeta antes de irse con el error que reintenta.
     - "Cancelar" en el diálogo de "Rechazar" devuelve el foco a su botón.
     - Mientras una decisión está en curso, los botones de las tarjetas no hacen nada (`aria-disabled`), pero conservan el foco.
113. `SUPUESTO:` (4f-1b) **El comentario de un rechazo que recibe 401 se guarda para volver a entrar** (09 §2 "Sesión vencida": el borrador se conserva), con `app/drafts.ts`, como "No acepto" y "Aplicar sin acuerdo" de las correcciones (22e): en `sessionStorage`, por persona y empresa, hasta 15 minutos.
     - Guarda el paso (su id) y el comentario recortado, con un solo nombre para la página (`approval.reject`): una decisión va a la vez. La página dice si lo guardó o si el navegador no lo dejó.
     - Al volver, se lee una vez y sale del navegador. Cuando toda la bandeja se leyó, "Rechazar" de ese paso se abre con el comentario y dice que todavía no se envía. Si el paso ya no está en la bandeja, o ya no se puede rechazar, se olvida sin mostrar nada, como en las correcciones.
     - Una decisión nueva borra el que hubiera. Aprobar no guarda nada: no lleva texto.
     - El diálogo se cierra con cualquier respuesta. Tras una respuesta perdida, "Intentar de nuevo" manda el mismo comentario sin abrir el diálogo.
114. `SUPUESTO:` (4f-2) **Quién lee un paso: la regla de la bandeja sobre la fila tal como está, en cualquier estado** (`ApprovalVisibility`):
     - el jefe al que espera o esperaba el paso, si tiene `Approval.Decide` con alcance de equipo o de todo el tenant, y el delegado de un paso delegado, que es su asignado (RN-202); el usuario de un paso `SpecificUser`; y RH cuyo alcance llega hoy al trabajador;
     - nunca el trabajador del que trata (RN-201): recibe 404, no el 403 de la decisión, porque para él el paso no existe. El solicitante no se excluye aparte, como en la bandeja; en una corrección es el mismo trabajador;
     - un paso que ya no espera conserva su asignado: el jefe que lo decidió lo sigue leyendo, y también el jefe de un paso que RH reasignó o que pasó a otro por un cambio de jefe (RN-205), sin acciones. El jefe que delegó no lee el paso de su delegado hasta 4c-2, como en su bandeja (`PA-F2-004-38`);
     - fuera de esto, un paso de otro tenant, un id desconocido y el UUID vacío dan el mismo 404 `NotFound`, como la decisión y la reasignación.
115. `SUPUESTO:` (4f-2) **Qué dice la resolución y cuándo se abrió el paso** (UX-052: "ya la resolvió Roberto a las 10:12"):
     - `at` es la decisión de un paso aprobado o rechazado (`DecidedAtUtc`, por el reloj confiable del servidor), o el cambio de la fila de uno cancelado, reemplazado u omitido (`UpdatedAtUtc`); es nulo si la fila no la guarda;
     - `by` es el nombre que el tenant muestra de quien lo decidió o, en un paso `Superseded`, de quien lo reasignó (4d-2, `UpdatedByUserId`). Es nulo para el sistema (la cancelación de su sujeto con `CancelApprovalV1`, un cambio de jefe de 4d-1) y para quien ya no es miembro: nunca nombra a otra persona;
     - `byYou` dice si quien lo resolvió es quien lee; `withChanges`, si se aprobó con `changes` (RN-187), sin sus valores, que quedan en el sujeto;
     - nunca trae el comentario de la decisión, que queda en `req.RequestNote`, ni el código de motivo de una reasignación, que queda en la bitácora. Un paso reemplazado no enlaza al que lo reemplazó, porque no hay columna (§17);
     - `openedAt` es `CreatedAtUtc` del paso: cuándo empezó a esperar, que en un reemplazo es la reasignación o el cambio de jefe. La "creada" de la línea de tiempo de UX-052 es la fecha de la solicitud, que da su propio módulo (para una corrección, `GET /corrections/{correctionId}`).
116. `SUPUESTO:` (4f-2) **El `ETag` del detalle es la versión del paso, el mismo `etag` de la bandeja**, fuerte, para el `If-Match` de la decisión y de la reasignación. Con `If-None-Match` la comparación es débil (07 §1.6): la etiqueta con `W/` o sin él, en una lista o `*` da 304 sin cuerpo y con el mismo `ETag`. Los nombres del trabajador y de quien lo resolvió no cambian la etiqueta, como en la bandeja: un 304 conserva los que el cliente ya tiene. Un 404 no lleva `ETag`.
117. `SUPUESTO:` (4f-2) **El contexto es el de la bandeja, y no se inventa el de ningún tipo.** Hoy solo hay correcciones, con el contexto vacío y una tarjeta sin texto libre (05 §3.4). Los demás tipos llegan con sus proveedores del puerto, cada uno con sus entradas `{ "code", "value" }` en el mismo `context` y su tarjeta en `summary`:
     - permisos (BLK-F2-005): las incidencias de la persona en 90 días (`LateArrivals90Days`, ya en 07);
     - vacaciones (BLK-F2-008 y BLK-F2-009): el saldo antes y después, y el calendario del equipo en esas fechas;
     - horas extra (BLK-F2-011): el acumulado semanal contra el límite.

     Los escalamientos de la línea de tiempo (`req.ApprovalEscalation`) llegan con 4j; hoy el detalle da `dueAt` y `escalated`. Si un contexto cambia sin que cambie el paso, la etiqueta no lo cubre (`PA-F2-004-39`).
118. `SUPUESTO:` (4g-2) **El alta es de RH y ADM** (`PA-F2-004-32`, opción (a)). Su ruta pide `Approval.Decide`, el permiso de la operación (`SUPUESTO` 50), y `Organization.Manage`, el de buscar personas (`GET /employees`). "Nueva delegación" sale en la lista para quien tiene `Organization.Manage` sobre otros. Un jefe sin ese permiso no ve el botón y, en la dirección, recibe "Sin acceso". La interfaz no es la barrera: la API responde 404 por un jefe fuera del alcance (SEC-028).
119. `SUPUESTO:` (4g-2) **Los campos, sus valores de inicio y el cuerpo:**
     - "¿De quién son las aprobaciones?" empieza sin marcar: quien registra elige "Las mías" o "Las de un jefe de mi alcance". Delegar por error las aprobaciones de otra persona cuesta más que un clic.
     - "Las mías" manda `delegatorEmployeeId` nulo, y la API usa el expediente de la sesión. Al elegirla se olvida el jefe que se había buscado: su búsqueda sale de la página, y al volver a "Las de un jefe de mi alcance" se elige de nuevo, así que nunca se manda un jefe que no se ve (revisión de #489). Si la persona no tiene expediente, la API responde 400 en ese campo, y la página lo pone en "¿De quién son las aprobaciones?".
     - Las dos búsquedas son la de la web (`GET /employees` con `status=Active`), con el alcance de `Organization.Manage` de quien registra. La del jefe da cualquier trabajador activo, no solo jefes, porque la API no lo pide (§5). La del delegado da solo personas del alcance de quien registra, aunque la API acepta cualquier expediente del tenant y RN-202 permite "otro jefe o RH".
     - El primer día empieza en hoy por el reloj del servidor (`serverToday`), y el último, vacío. Las dos fechas van tal como se escriben, sin zona.
     - Los tipos empiezan sin marcar y van en el orden de `RouteSubjectKind` (`SUPUESTO` 96). "Pasarle también las pendientes" empieza sin marcar.
120. `SUPUESTO:` (4g-2) **La validación del cliente repite la de la API y nada más:** cada campo obligatorio, el delegado distinto del jefe buscado, el último día no antes del primero y al menos un tipo. Con "Las mías", la web no conoce el expediente propio, y la API revisa que el delegado sea otra persona. "Hoy o después" tampoco se revisa en el cliente: depende de la zona del centro de trabajo del jefe (`SUPUESTO` 52), y la API responde 400 en `startDate`, que la página pone en "Primer día".
121. `SUPUESTO:` (4g-2) **Qué hace el alta con cada respuesta** (07 §1.3 y §1.4). La llave es una por cuerpo, así que cambiar un campo también toma otra:
     - 201: vuelve a la lista, que dice "Se registró la delegación de … en …" y se vuelve a leer;
     - 400: pone cada error en su campo, en el orden de la página, y en el resumen. Un campo que la página no conoce va bajo el formulario. Olvida la llave;
     - sin respuesta, o un 5xx: no se sabe si se registró. Conserva la llave y ofrece "Intentar de nuevo" con el mismo cuerpo; el 5xx, con el código de soporte;
     - 409 `Conflict` con `Retry-After` (la primera sigue en curso): conserva la llave y ofrece "Intentar de nuevo";
     - 409 `Conflict` sin `Retry-After` (ya se registró y su respuesta no se guardó): vuelve a la lista, que dice que ya se había registrado. Nunca lo reintenta;
     - 409 `ApprovalDelegationOverlap`, 409 `InvalidStateTransition` (sin relación laboral vigente), 404 (el jefe fuera del alcance o un delegado que no existe) y 403: dicen su motivo y olvidan la llave;
     - cualquier otro 4xx, también 422 `IdempotencyKeyReused`: dice "No se pudo registrar la delegación", con el código de soporte, y olvida la llave;
     - 401: la operación no lleva `x-reauth`, así que es una sesión terminada. La página ofrece volver a entrar y olvida la llave.
122. `SUPUESTO:` (4g-2) **El foco** (WCAG 2.4.3 y 4.1.3), como en 4g-1 (`SUPUESTO` 101):
     - los errores del cliente y los de un 400 llevan el foco al primer campo con error;
     - el resultado del formulario es una región `status` con nombre que siempre está en la página. Mientras se manda, dice "Registrando la delegación…". Un rechazo se dice además en una `alert`, y el foco va al resultado;
     - "Intentar de nuevo" lleva el foco al resultado antes de irse con el error que reintenta;
     - al volver, la lista lleva el foco a su resultado. Esa región se llama ahora "Resultado del último cambio", porque dice el alta y el término.
123. `SUPUESTO:` (4g-2) **El alta no guarda su borrador tras un 401** (`PA-F2-004-41`). 09 §2.5 pide un "Modal que conserva el borrador", y 4f-1b guarda el comentario de un rechazo (`SUPUESTO` 113). El alta lleva los ids y los nombres de dos personas, que no se dejan en el navegador sin una decisión, y se vuelve a llenar en poco tiempo.
124. `SUPUESTO:` (4g-2) **El formulario también avisa que las delegaciones aún no se aplican** (`SUPUESTO` 102), con el mismo texto de la lista. 4c-2 quita el aviso de las dos páginas.
125. `SUPUESTO:` (4f-3a-1) **El detalle es una ruta hija de la bandeja, con su mismo permiso.** `/aprobaciones/{stepId}` pide `Approval.Decide`, como la bandeja (`SUPUESTO` 109), y el id va solo en la dirección. La API decide quién lee el paso (`SUPUESTO` 114). "Ver más" va en cada tarjeta, también en la genérica, y su nombre dice de qué es: "Ver más de la corrección de Lupita García del jueves 14/01/2027" o "Ver más de la solicitud de Diego Mora".
126. `SUPUESTO:` (4f-3a-1) **Qué muestra el detalle:**
     - el título "Nombre · Tipo" (nivel 1), con las iniciales;
     - el estado como etiqueta con su palabra (09 §2.2): "Pendiente", "Aprobada", "Rechazada", "Cancelada", "Reasignada" para `Superseded` y "Omitida" para `Skipped`, que 09 §2.5 no nombra. Un estado que la web no conoce dice "Ya no está pendiente";
     - el dato y el contexto de la tarjeta, con el mismo componente, y cuándo empezó a esperar;
     - la urgencia y "Escalada a ti", solo mientras el paso espera;
     - las horas de la corrección en la zona de la jornada, y las demás en la de la Ciudad de México. La página lo dice.
127. `SUPUESTO:` (4f-3a-1) **Quién lo resolvió y cuándo** (UX-052: "Esta solicitud ya la resolvió Roberto a las 10:12"):
     - la hora va con su fecha ("el 15/01/2027 a las 21:30"), en la zona de la Ciudad de México: un paso puede llevar días resuelto, y la hora sola no dice el día;
     - el nombre sale solo de `resolution.by`. Sin él (el sistema, D14, o alguien que ya no es miembro), el texto no nombra a nadie. Con `byYou`, dice "Ya la resolviste tú";
     - un paso cancelado nunca nombra a nadie ni dice "por el trabajador", porque la API no da la causa (`PA-F2-004-42`). Uno reasignado dice quién lo pasó a otra persona, si la API lo nombra;
     - con `withChanges`, dice "Se aprobó con cambios."; los valores quedan en el sujeto (4f-3b);
     - un paso que ya no espera no ofrece nada, diga lo que diga `allowedActions`.
128. `SUPUESTO:` (4f-3a-1) **El foco** (WCAG 2.4.3, 09 §8.2):
     - al abrir el detalle, va al título si nada más lo tiene; también después de "Reintentar";
     - "Volver a la bandeja" e "Ir a su tarjeta" llevan el paso en el estado de la navegación. La bandeja se vuelve a leer y, ya leída toda, el foco va al título de esa tarjeta, o al título de la lista si la tarjeta ya no está;
     - el botón Atrás del navegador no lleva ese estado: el foco queda donde lo deja el navegador.
129. `SUPUESTO:` (4f-3a-1) **Los errores de la lectura:** un 404 dice "No encontramos esta solicitud o ya no está a tu alcance", sin decir si no existe o si está fuera del alcance (07 §2.3). Un 401 pide volver a entrar. Cualquier otro ofrece "Reintentar" con el código de soporte. Una lectura que falla esconde lo leído antes: un paso resuelto mientras tanto no debe verse pendiente.
130. `SUPUESTO:` (4f-3a-1) **El detalle todavía no decide** (incompleto hasta 4f-3a-2; nunca se acredita así). Un paso pendiente que la web sabe leer, y que la API deja aprobar o rechazar, dice "Por ahora, esta solicitud se aprueba o se rechaza desde la bandeja." con el enlace "Ir a su tarjeta", que lleva el foco a su tarjeta. 4f-3a-2 lo cambia por "Aprobar" y "Rechazar".
131. `SUPUESTO:` (4f-3a-2) **La decisión desde el detalle es la de la tarjeta.** `useDecision` (`decision.tsx`) sale de la bandeja, y las dos páginas la comparten: `If-Match` con el `etag` leído, la misma llave tras una respuesta perdida o una primera petición en curso, y otra llave tras cualquier otra respuesta (`SUPUESTO` 111). Los botones salen solo si el paso espera, la web lee su tarjeta y `allowedActions` los trae. Tras cualquier respuesta, el detalle vuelve a leer el paso y se queda en su página, donde se leen el resultado y el estado nuevo; la bandeja se vuelve a leer al volver (`SUPUESTO` 128). Cada respuesta se dice con las palabras del detalle:
     - 409 `RequestAlreadyResolved`: "No se registró tu decisión." y quién lo resolvió y cuándo, ya leído otra vez (`SUPUESTO` 127). Si el paso leído todavía dice pendiente, "No se registró tu decisión: esta solicitud ya se resolvió o se canceló.", sin nombre;
     - 412: "La solicitud cambió mientras la veías. Ya está actualizada: revísala y vuelve a decidir.";
     - 404: "No se registró tu decisión: esta solicitud ya no está a tu alcance o se canceló.";
     - 409 `Conflict` sin `Retry-After` (la decisión ya se había registrado): "Tu decisión ya se había registrado. La solicitud está actualizada.";
     - las demás, con los textos de la bandeja (4f-1b).
132. `SUPUESTO:` (4f-3a-2) **El foco tras decidir** (WCAG 2.4.3 y 4.1.3), como en 4g-2 (`SUPUESTO` 122):
     - el resultado es una región `status` con nombre ("Resultado de tu decisión") que siempre está en la página. Mientras se manda, dice "Registrando tu decisión…";
     - tras cada respuesta, el foco va al resultado, después de que el diálogo de "Rechazar" se cierra y devuelve el foco a su botón. Una decisión que no se registró se dice además en una `alert`;
     - "Intentar de nuevo" lleva el foco al resultado antes de irse con el error que reintenta.
133. `SUPUESTO:` (4f-3a-2) **El borrador del rechazo es el de la bandeja** (`approval.reject`, `SUPUESTO` 113). Un 401 al rechazar desde el detalle guarda el paso y el comentario. Al volver, el detalle solo toma el de su paso: lo abre otra vez en "Rechazar", sin enviar, si el paso sigue pendiente y se puede rechazar; si no, lo olvida sin mostrarlo. El de otro paso se queda para la bandeja. Al decidir, solo se borra el borrador del paso que se decide (`useDecision`, `onMutate`): aprobar un paso desde su detalle no pierde el comentario guardado de otro (MINOR de la revisión de #492).

134. `SUPUESTO:` (4f-3b-1) **Dónde está "Aprobar con otro valor".** Solo en el detalle de un paso, entre "Aprobar" y "Rechazar"; no en la tarjeta de la bandeja. UX-052 la pone en el detalle, el formulario necesita espacio y leer la zona de la jornada, y la bandeja sigue siendo de un toque. Su nombre dice de quién y qué día: "Aprobar con otro valor la corrección de Lupita García del jueves 14/01/2027". Sale solo si:
     - el paso espera y la web lee su tarjeta de corrección;
     - `allowedActions` trae `ApproveWithChanges`. La API decide; la interfaz no es la barrera;
     - el tipo de corrección tiene un valor que proponer: agregar un registro, cambiar la hora, cambiar el tipo o pasar a otra jornada. Una invalidación no lleva valores (la API responde 400), así que no se ofrece.

     La web no revisa que la corrección la haya pedido el trabajador: 07 (API-Corrections) dice que esa es la que se aprueba desde la bandeja, y la propuesta de RH va directo al trabajador, sin paso.
135. `SUPUESTO:` (4f-3b-1) **El formulario de la contrapropuesta:**
     - empieza con lo que pidió la persona, para cambiar solo lo que no es correcto. Una hora de un día que no está entre el anterior y el siguiente de la jornada empieza vacía;
     - pide los valores de su tipo, con los textos de la propuesta de RH (UX-055): tipo y hora para agregar un registro; día y hora para cambiar la hora; el tipo para cambiar el tipo; y la jornada (la anterior o la siguiente) para pasar a otra;
     - revisa lo mismo que la API antes de mandar: cada valor de su tipo; una hora que existe en la zona de la jornada y no está adelante del reloj del servidor; un valor distinto del vigente; y un valor distinto de lo pedido ("Es lo mismo que pidió la persona…"), que se dice en el último campo del tipo;
     - "dentro del turno" (09 UX-052) no se revisa: la API no lo pide en una corrección, y una hora fuera del turno puede ser justo lo que se corrige. El orden de los registros lo revisa la API (`SUPUESTO` 137);
     - manda solo los valores de su tipo; los demás van en `null`;
     - no lleva comentario. La contrapropuesta conserva el motivo de la solicitud, y el trabajador no vería un comentario de quien aprueba;
     - la hora propuesta siempre es estimada (D50). El campo lo dice: "Siempre se mostrará como estimada".
136. `SUPUESTO:` (4f-3b-1) **La zona de la hora.** La tarjeta da las horas con su desfase, pero no la zona de la jornada (`PA-F2-004-47`). Para proponer una hora, el formulario lee el día del trabajador (`GET /employees/{employeeId}/workdays/{workdayDate}`, con `Punch.View`), como la propuesta de RH, y toma la zona que el día trae (`knownZoneOf`): la de la jornada o la de sus registros. Así:
     - mientras lee, dice "Leyendo la zona horaria de la jornada…" y no muestra ninguna hora;
     - si no puede leerlo (por ejemplo, quien decide no tiene `Punch.View`, o hay un error), dice que desde aquí no se puede proponer otra hora, con el código de soporte, "Leer otra vez" y "Cancelar". "Aprobar" y "Rechazar" siguen. Un 401 pide volver a entrar;
     - si el día no trae zona (no tiene jornada ni registros, como un `AddPunch` en un día sin checadas), dice que no se sabe su zona y que desde aquí no se puede proponer otra hora, con "Cancelar". No toma la de la Ciudad de México: la hora se escribiría y convertiría en una zona que puede no ser la de la jornada (D50; revisión de #498). "Aprobar" y "Rechazar" siguen;
     - cambiar el tipo o la jornada no lee el día.
     - mientras el formulario dice la hora pedida, se manda ese mismo instante. En la hora que se repite al terminar el horario de verano, la hora del reloj nombra solo la primera de las dos, y la pedida puede ser la segunda: convertirla otra vez la movería una hora sin que nadie la tocara (D50; revisión de #498). Una hora que escribe quien aprueba es el instante que su reloj nombra en la zona (`counterInstant`).
137. `SUPUESTO:` (4f-3b-1) **Qué hace con cada respuesta.** Lo mismo que "Aprobar" desde el detalle (`SUPUESTO` 111 y 131), con estos cambios:
     - la llave lleva también los `changes`: la misma contrapropuesta, tras una respuesta perdida, va con la misma llave, y otro valor lleva otra;
     - 200: "Aprobada con otro valor: la corrección de … del …. Ahora la persona decide si acepta tu valor.", con el foco en el resultado (`SUPUESTO` 132). El detalle, leído otra vez, dice "Se aprobó con cambios." (`SUPUESTO` 127);
     - el formulario se cierra con una decisión registrada, o cuando el paso ya no es de quien lee (409 `RequestAlreadyResolved` o 404), sin esperar la nueva lectura. Con cualquier otra respuesta se queda abierto con sus valores, para mandarlos otra vez o corregirlos;
     - 400 (la contrapropuesta no cabe, `changes.proposed.*`): dice los mensajes de sus campos que da la API, o su `detail`;
     - 422 `CorrectionInvalidSequence`: "No se registró tu decisión: con ese valor, un registro de la jornada queda fuera de orden. Revisa el valor que propones.";
     - 401: como "Aprobar", no guarda nada. La página ofrece volver a entrar, y el formulario se vuelve a llenar (como el alta, `SUPUESTO` 123);
     - `deliveryDeferredUntil` (07, RN-150) no se dice: la respuesta de la API no lo trae (`PA-F2-004-48`);
     - "Cancelar" cierra sin mandar nada y devuelve el foco a "Aprobar con otro valor". Al abrir, el foco va al título del formulario (09 §8.2).
138. `SUPUESTO:` (4h-1) **4h se parte en 4h-1 y 4h-2** (§13). La migración de 4h-1 solo crea la tabla; el `ALTER COLUMN DueAtUtc NULL` de `req.ApprovalStep` y `dueAt` anulable en `openapi/v1.json` van en 4h-2 con la API, porque hasta entonces nada crea un paso `NoticeOnly` y la columna no necesita relajarse (06 ENT-ApprovalStep: ningún paso `NoticeOnly` nace antes del corte).
139. `SUPUESTO:` (4h-1) **`PolicyReference` es un vocabulario aparte (`LevelAssignee`), no un valor de `ApproverKind`**, que es el de `ApprovalStep.AssigneeKind`: un paso nunca espera una referencia. `RouteConfiguration.ToDefinition` la reemplaza por lo que dice la clave, que quien congela (4i) resuelve con el criterio de 19h (`ApprovalRoute.FirstLevel`); 4i guarda además el `Id` de la `org.PolicyValue` aplicada y su valor (`PA-F2-004-43`).
140. `SUPUESTO:` (4h-1) **Los textos canónicos.** Las propiedades en el orden de los ejemplos de 06 y sin espacios. Cada duración tiene la forma que 06 le da a su campo: `window` en horas (`PT48H`, el ejemplo de 06) y `leadBeforeStart` en minutos enteros (`PT60M`, como 06 escribe la anticipación de RN-203; `PT0M` si fuera cero), así que el texto de 06 se lee tal cual y `"PT1H"` en `leadBeforeStart` o `"PT60M"` en `window` no son canónicos. Lo que 06 no fija y se supone: una ventana que no es de horas enteras agrega sus minutos después de las horas (`PT1H30M`); un umbral es un entero ≥ 0; un `userId` es el id en minúsculas con guiones; `leadBeforeStart` siempre aparece en un `Escalation`, nulo si no hay. La lectura de la columna es estricta; la API de 4h-2 normaliza lo que recibe y escribe el texto canónico.
141. `SUPUESTO:` (4h-1) **El catálogo de umbrales** (06: "el catálogo lo define 4h"): `days` en `Vacation` (los días pedidos, RF-ADM-009 CA2) y `minutes` en `Overtime` y `OvertimeRatification` (los minutos de extra). `Justification` no tiene un dato aplicable todavía: su RH opcional no se puede activar y queda la limitación registrada (§13, `PA-F2-004-52`). Ningún otro tipo tiene opcional, así que no necesita catálogo.
142. `SUPUESTO:` (4h-1) **Lo que la validación no restringe.** El reloj (`Natural` o `Business`) y el orden de los destinos se pueden configurar en cualquier tipo con escalamiento: RN-203 da los valores iniciales, y su límite al guardar es el número de escalamientos. `MedicalLeave` lleva siempre `NoticeOnly` a RH del alcance: un `Escalation` en ella inventaría un plazo que RN-203 no tiene. Los destinos son solo `ManagerOfManager` y `HrOfScope` (06), de 1 a 2 y sin repetir.
143. `SUPUESTO:` (4h-1) **La siembra.** Los valores de RN-203 están en `RouteDefaults` como datos iniciales que la siembra escribe una vez; nada los vuelve a leer para decidir (06: los números viven solo en `EscalationJson`). El servicio recibe la fecha de inicio (la de alta del tenant en su zona, 06) y corre en el contexto del tenant de quien lo llama; dos siembras del mismo tenant a la vez las separa el índice único de la versión (la segunda falla con 2601 sin escribir nada y otra corrida la completa). Quién la llama, al dar de alta un tenant y para los que ya existen, es de 4h-2. Las rutas sembradas no tienen autor (`CreatedByUserId` nulo).
144. `SUPUESTO:` (4h-1) **La ruta más específica**, como RN-220 resuelve una clave (`PolicyResolution`): entre varios grupos del trabajador, la prioridad más alta y luego el id menor; la razón social es la de la relación laboral vigente en la fecha; un tenant sin ninguna versión vigente da `null` y quien llama decide (4i no abre el flujo sin ruta). Una fila con textos que no son canónicos hace fallar la lectura, nunca se lee como algo parecido.
145. `SUPUESTO:` (4h-1) **La tabla.** `ContentImmutable` como `org.PolicyValue` (06 §5.1), con tres índices únicos (versión, inicio y versión abierta) por tipo y alcance; el traslape de vigencias lo revisa la aplicación al guardar (4h-2), como en las políticas. Va en el inventario como `Configuration`: un nivel `SpecificUser` nombra a quien decide, como una asignación de rol, nunca datos del titular de una solicitud.
146. `SUPUESTO:` (4h-1) **`NoticeOnly` en el núcleo.** `EscalationRule.NoticeOnly` no tiene plazo (`Window` cero), reloj, destinos ni anticipación; `DueAfter` da `null` (el paso no vence, `DueAtUtc` nulo) y `ApprovalEscalations.Evaluate` no encuentra destino. Ningún paso `NoticeOnly` se crea hasta el corte de 19h a 4i y la versión compatible de respaldo (06 ENT-ApprovalRoute).

147. `SUPUESTO:` (4h-2a) **4h-2 se parte en 4h-2a y 4h-2b** (§1). 4h-2a lleva `/approval-routes` y el MINOR de #532; 4h-2b, `approval-preview`, quién llama a la siembra y el `ALTER COLUMN DueAtUtc NULL`. La siembra al dar de alta un tenant necesita su zona y su fecha de alta, que Requests todavía no lee (no consume `Platform.Contracts` para eso), y el `ALTER` solo hace falta cuando algo crea un paso `NoticeOnly` (4i); juntos pasaban de 1 500 líneas.
148. `SUPUESTO:` (4h-2a) **La forma del cuerpo.** 07 da el recurso, el rol, K y E, pero no el cuerpo. El alta lleva `subjectKind`, `scopeType`, `scopeId`, `validFrom`, `levels` y `escalation`; una versión nueva solo `validFrom`, `levels` y `escalation`, porque el tipo y el alcance son los de su serie. `levels` y `escalation` van como objetos con la forma de 06 (no como texto JSON) y vuelven en su forma canónica; los vocabularios solo por su nombre exacto (ni números ni combinaciones de banderas); un miembro desconocido es 400. `PUT /approval-routes/{routeId}` crea la versión siguiente: nunca reescribe la del path, que es inmutable (06, `ContentImmutable`).
149. `SUPUESTO:` (4h-2a; confirmado para 4h-2a por el dueño, `PA-F2-004-54`: la zona del tenant es el objetivo de 4h-2b; **sustituido en 4h-2b-1** por la zona del tenant, `SUPUESTO` 158 y 159) **El primer día de una versión es mañana en toda zona de México** (la fecha local más adelantada de `MexicoTimeZones` más un día). Una versión nunca aplica hacia atrás ni al día en curso, en el que ya pudieron abrirse flujos con la ruta anterior (06: la ruta vigente en la fecha de creación); la zona del tenant no está en Requests (`PA-F2-004-54`).
150. `SUPUESTO:` (4h-2a) **Los códigos de error.** `ApprovalRouteExists` (409, nuevo) cuando el alta nombra un tipo y un alcance que ya tienen una serie: una versión siguiente es `PUT`, nunca una segunda versión 1. `InvalidStateTransition` (409) cuando el `PUT` nombra una versión que no es la última; `EffectiveDateConflict` (409) cuando el inicio no queda después del de la última o cae antes de su fin; `ConcurrencyConflict` (412) cuando `If-Match` no es el de la última. Un `PUT` sobre la última versión **con su propio id** y el mismo contenido la devuelve sin escribir; no es idempotencia de reintento: si se pierde la respuesta de un `PUT` que sí creó la versión siguiente, repetirlo sobre la anterior da 409 `InvalidStateTransition` y el cliente relee la lista (el `PUT` no lleva `Idempotency-Key`, 07: E; revisión 5056529001).
151. `SUPUESTO:` (4h-2a; confirmado por el dueño, `PA-F2-004-53` (a)) **Solo ADM lee y escribe las rutas** (`Policy.Configure`), como dice la fila de 07; `Policy.View` (RH, AUD, SUP) no basta. RH verá a quién llegaría una solicitud con `approval-preview` en 4h-2b (`PA-F2-004-53`).
152. `SUPUESTO:` (4h-2a) **`appliesAfterCutover` y `note` se calculan al leer**, no se guardan: `true`, con la nota, en toda versión que activa un nivel opcional (06: antes de la marca del corte el opcional se guarda y aplica solo a los flujos posteriores al corte), y `false` sin nota en las demás. La marca (`Approvals.v2_cutover_completed` en `plat.FeatureFlag`) todavía no existe; cuando exista, solo cambia este cálculo.
153. `SUPUESTO:` (4h-2a) **La lista** da todas las versiones (la historia que 06 conserva), en el orden tipo, alcance, primer día e id, con el cursor de 07 §1.5; `date` filtra las vigentes ese día (`[validFrom, validTo)`). Un `scopeId` que no es una razón social o un grupo del tenant (o no del alcance que dice `scopeType`) es 404, como cualquier id de otro tenant (SEC-003); con `scopeType=Tenant` es 400.
154. `SUPUESTO:` (4h-2a) **La auditoría** de una versión nueva: `ApprovalRouteEnded` de la anterior (su `ValidTo`) y `ApprovalRouteCreated` de la nueva (tipo, alcance y su id, versión, inicio y los dos textos canónicos). El único dato de una persona que puede llevar un texto es el `userId` de un `SpecificUser`, que es un id; ningún nombre.
155. `SUPUESTO:` (4h-2a) **Un candado por serie** (`sp_getapplock` sobre `req.ApprovalRoute/{tenant}/{tipo}/{alcance}/{id}`) ordena las escrituras de una misma serie: dos altas o dos versiones simultáneas no se traslapan. Los índices únicos de 4h-1 y la versión de fila siguen como red: un choque es 409 o 412, nunca 500.
156. `SUPUESTO:` (4h-2a, MINOR 5054822198 de #532) **Los límites del texto canónico**: un umbral es un entero de 0 a `int.MaxValue`; la ventana, minutos enteros con a lo más 999 999 horas; la anticipación, minutos enteros, a lo más 999 999. Son los que el lector de 4h-1 ya aceptaba (componentes de hasta seis dígitos); la validación los aplica para que toda ruta aceptada se escriba y se lea igual.
157. `SUPUESTO:` (4h-2b-1) **4h-2b se parte en 4h-2b-1 y 4h-2b-2** (§1). 4h-2b-1 lleva `approval-preview`, la zona del tenant y los MINOR de #534 (unas 715 líneas de `src/` y `tests/`); 4h-2b-2, quién llama a la siembra y el `ALTER COLUMN DueAtUtc NULL`. La siembra al dar de alta un tenant no cabe en Platform, que no consume módulos (05 §3.4, regla 6): necesita un evento de integración o un job por tenant, y la fecha de alta del tenant, que ningún contrato da todavía; `dueAt` anulable cambia tres esquemas, el cliente y la web que lo lee. Junto no quedaba claramente bajo 1 500.
158. `SUPUESTO:` (4h-2b-1, resolución de `PA-F2-004-54`) **La zona del tenant viene de `ITenantTimeZones`** (`Platform.Contracts`), un contrato nuevo y angosto: el id IANA que guarda `plat.Tenant.DefaultTimeZone`, leído por el id del tenant del alcance (nunca de un encabezado o del cuerpo). Requests la acepta solo si es una zona de México (`MexicoTimeZones.All`) que la base de zonas conoce, como valida el alta de un tenant. Ausente, vacía o cualquier otra falla cerrada: una excepción que el *pipeline* (`GlobalExceptionHandler`) responde con 500 `InternalError` en `application/problem+json`, sin escribir nada ni responder con una fecha adivinada, y sin un código nuevo de 07 §1.3 (resolución de `PA-F2-004-57`, (a)); para operación, `EventId` 1911 con solo el motivo (`Absent` o `Invalid`), nunca la zona, el tenant ni su nombre, y distinto de una falla al leerla, que no lo emite. La tabla tiene `DEFAULT 'America/Mexico_City'` y la columna es `NOT NULL`, así que en la práctica solo un dato dañado o un tenant sin fila lo dispara. Sustituye la parte de la zona del `SUPUESTO` 149.
159. `SUPUESTO:` (4h-2b-1) **El primer día de una versión** es `fecha(now en Tenant.DefaultTimeZone) + 1 día`, con `now` del `IClock` del servidor leído dentro del candado de la serie (`SUPUESTO` 155), justo antes de comparar. La zona se lee una vez por escritura, antes del candado: un cambio de zona del tenant a la mitad de una escritura no tiene un orden definido con ella, y la escritura usa la que leyó. Nunca hoy ni hacia atrás: cerrar la versión anterior sigue sin quitarle un día en el que ya estuvo vigente.
160. `SUPUESTO:` (4h-2b-1) **`approval-preview` se lee con `Approval.Reassign`**, el permiso de la fila API-Approvals que tienen exactamente RH (O) y el administrador (A), los roles que 07 da a la operación, con el alcance de trabajadores: fuera de él, 404 (07 §2.3). No se agrega un permiso a la matriz ni cambia ningún rol (resolución de `PA-F2-004-55`, (a)): el 404 llega antes de resolver la ruta o revelar un nombre. Un permiso de lectura propio (`Approval.Preview`) solo llegaría cuando un actor necesite el preview sin reasignar; hoy no. Como pidió la resolución de `PA-F2-004-53`, RH ve el efecto de las rutas solo para los trabajadores que puede consultar.
161. `SUPUESTO:` (4h-2b-1) **La fecha del preview** es hoy en la zona del tenant (la misma de `SUPUESTO` 158), la fecha de creación de una solicitud hecha ahora (06: la versión vigente en la fecha de creación). La respuesta la da en `date` con su `timeZone`, para que quien la lee sepa qué versión se resolvió.
162. `SUPUESTO:` (4h-2b-1) **Cómo resuelve el preview cada nivel**, con `ApprovalRoutes.Freeze` de 4a: quien pide es el propio trabajador; un nivel condicional se muestra con su umbral y se resuelve como si aplicara, con `assumedToApply` en `true` (no hay una solicitud con sus datos, y `RouteThreshold.HoldsFor` da el nivel cuando falta el dato, nunca lo toma como cero; resolución de `PA-F2-004-56`, (a): la entrada sigue siendo trabajador y `subjectKind`, nunca datos de una solicitud); la referencia de `PunchCorrection`, con `Correction.employee_request_approver` de hoy y el criterio de 19h (`direct_manager` o RH); `require_distinct_approvers` vale `true`, el valor del catálogo, hasta que 4i lo lea de `Organization.Contracts` (`DistinctApproversProvisional`); las delegaciones no se aplican (4c-2, RN-202, `DelegationsNotApplied`); la cadena de jefes es la vigente ahora (`GetDirectManagerAsync`), con a lo más tantos eslabones como niveles más dos; un `SpecificUser` lleva su expediente (`ITenantMembers.GetEmployeeAsync`), para que el trabajador nombrado como uno quede en conflicto y un jefe nombrado como uno cuente una sola vez.
163. `SUPUESTO:` (4h-2b-1) **La forma de la respuesta** (07 no la da): una vista potencial, no una predicción exacta (resolución de `PA-F2-004-56`): `potential` siempre `true`, `assumptions` con un `code` estable y un `text` corto en español, cada uno solo cuando aplica, y `assumedToApply` por nivel; `appliesAfterCutover` no afirma que el nivel opcional ya esté activo (`CutoverNotAsserted`). La versión que aplica sin su `etag` (sirve para escribir, y el preview es de RH), cada nivel tal como está configurado (con el `userId` de un `SpecificUser`, que es un id) y a quién llegaría, con el nombre que pide UX-094 ("cadena resultante con nombres"), solo para quien alcanza al trabajador y nunca en un registro. RH del alcance es un grupo: sin persona ni nombre. Sin versión vigente (un tenant sin sembrar), 200 con `route` nulo y `levels` y `assumptions` vacíos: no es un error de configuración de la zona, y el 404 es solo del trabajador.
164. `SUPUESTO:` (4h-2b-1) **Las pruebas siembran la fila de `plat.Tenant`**: los tenants de las pruebas no la tienen salvo que una la agregue (`TestDatabase.AddTenantAsync`), y escribir una versión o leer el preview la necesitan ahora. `ApprovalRouteEndpointsTests` y las fixtures de TST-050 de las rutas y del preview la agregan si falta, en la zona por defecto.
165. `SUPUESTO:` (4h-2b-2) **4h-2b-2 lleva el job de los tenants que existen y `dueAt` anulable; la siembra al dar de alta un tenant va en 4h-2b-3** (§1). Platform no consume módulos (05 §3.4, regla 6), así que el alta solo puede avisar con un evento de integración, y el outbox exige un tenant en el alcance (05 §4.3) que `CreateTenantHandler`, una operación de la plataforma, no tiene. Escribirlo pide el paso de aprovisionamiento en el alcance del tenant nuevo de 06 §9.3 (`TenantProvisioningService`, que tampoco existe para los tipos de ausencia, los valores de política ni la cabeza de la cadena de auditoría), que no es de este bloque decidir a la pasada (`PA-F2-004-58`). Mientras tanto el job de cada hora siembra al tenant nuevo dentro de la hora, desde su fecha de alta.
166. `SUPUESTO:` (4h-2b-2) **El primer día de las rutas sembradas** es la fecha de `plat.Tenant.CreatedAtUtc` en la zona que el tenant tiene hoy (06: "la fecha de alta del tenant (`plat.Tenant.CreatedAtUtc` en su zona)"); nadie guarda la zona del día del alta. La zona y la fecha de alta llegan por `ITenantTimeZones` (`FindCreatedAtAsync`, un método más del contrato de 4h-2b-1) y se validan como en `SUPUESTO` 158: una zona ausente o inválida, o un tenant sin fila, falla cerrado sin escribir (el job se reintenta y la siguiente hora vuelve a intentar). Como ningún tipo sembrado tenía una versión de alcance `Tenant`, empezar en la fecha de alta no reescribe ninguna versión vigente y cubre los `OpenApprovalV1` creados antes de la siembra (06); la regla de "mañana" (`SUPUESTO` 159) es de una versión nueva por la API, no de la siembra.
167. `SUPUESTO:` (4h-2b-2) **El job.** Cada hora en el minuto 23 (UTC), cola `maintenance` (05 §9.2, "Limpiezas" y mantenimiento), para los tenants en operación (`Trial`, `Active` y `Grace`), como los demás jobs por tenant; un tenant suspendido o en cierre se siembra cuando vuelve a operar, con la misma fecha de alta. La hora no cambia qué versión aplica a un sujeto, porque las rutas empiezan en la fecha de alta; una corrida por tenant es una lectura de los tipos que ya tiene. Dos siembras de un tenant a la vez (el job y su reintento, o una versión 1 de alcance `Tenant` escrita por la API en el mismo momento) las separan los índices únicos de 4h-1: la que pierde falla con 2601 sin escribir y su reintento, o la hora siguiente, inserta lo que falte. Cuando llegue la siembra del alta (4h-2b-3), el job puede pasar a diario como conciliación.
168. `SUPUESTO:` (4h-2b-2) **`DueAtUtc` anulable antes de que algo escriba un nulo.** La columna se relaja y los lectores (la bandeja, el detalle, la reasignación, el reemplazo del cambio de jefe y el acceso ARCO) ya aceptan un paso sin vencimiento, como pide 06 ENT-ApprovalStep antes de crear uno; ningún escritor produce un nulo hasta 4i (`OpenApprovalConsumer` sigue con la ventana de 19h). La bandeja ordena los pasos sin fecha al final, por `CreatedAtUtc` y luego por id (07), y su cursor marca con `n` la creación de un paso sin fecha; uno de N-1 (solo dígitos) se sigue leyendo. `dueToday` nunca incluye un paso sin fecha.
169. `SUPUESTO:` (4h-2b-2) **La web dice "Sin vencimiento"** en la tarjeta y en el detalle de un paso pendiente sin `dueAt`, como texto (sin rojo, nunca "Venció"), y "Vencen hoy" no lo cuenta: un aviso no vence ni escala (06, `NoticeOnly`). Un paso resuelto no muestra vencimiento, como antes.
170. `SUPUESTO:` (4h-2b-2, MINOR 5057023497 de #536) **El `SpecificUser` de la prueba es un miembro sin expediente**, nombrado en una ruta de la razón social que se agrega después de comprobar la del tenant; su nombre sale del directorio de miembros (`ITenantMembers.FindManyAsync`) y su `employeeId` es nulo.
171. `SUPUESTO:` (4h-2b-3a) **4h-2b-3 se parte en 4h-2b-3a y 4h-2b-3b** (§1). 4h-2b-3a lleva lo durable: el estado pendiente del alta, el paso en el alcance del tenant con `TenantCreatedV1`, la retoma y el consumidor. 4h-2b-3b lleva la compuerta de *readiness* (o el resultado "aprovisionamiento pendiente"), `OpenApprovalV1` pendiente con su fecha original, impedir una versión 1 de alcance `Tenant` con `ValidFrom` futuro antes de sembrar con la detección de huecos y la prueba de la recurrencia que alerta. Mientras tanto, nada abre flujos (4i), así que un tenant nuevo sin rutas durante el minuto del paso y la entrega no cambia ninguna decisión.
172. `SUPUESTO:` (4h-2b-3a) **El estado pendiente es una tabla nueva, no una columna de `plat.Tenant`.** `plat.TenantProvisioning` (una fila por tenant, la llave es la del tenant con el nombre `Id`). Una columna anulable en `plat.Tenant` dejaría pendientes a los tenants que ya existen y les mandaría un `TenantCreatedV1` falso al desplegar, o pediría un *backfill* en la misma migración; con la tabla, solo los tenants creados por esta API tienen fila, y los anteriores los cubre el job de cada hora. La columna se llama `Id` y no `TenantId` porque el esquema `plat` está exento de RLS (06 §4.2) y la lista normativa de las tablas exentas con `TenantId` (la que `RlsCoverageTests` lee) no cambia en un PR de código. Sin un `CHECK` de `CompletedAtUtc >= RequestedAtUtc`: los relojes de la API y del worker pueden diferir, y un `CHECK` así bloquearía el paso para siempre. Para 06 §9.3 / ENT-Tenant en §17.
173. `SUPUESTO:` (4h-2b-3a) **El paso no escribe auditoría ni corre como comando.** Usa la unidad de trabajo directo, como los jobs del worker, porque no cambia datos del tenant (marca su propio aprovisionamiento) y el tenant nuevo aún no tiene cabeza de cadena (06 §9.3 crea `integ.AuditChainHead` en el mismo aprovisionamiento, en otro bloque). Lo reclama un `UPDATE` condicional (pendiente y en operación) en la transacción del outbox: idempotente y seguro a la vez, sin bloqueos explícitos.
174. `SUPUESTO:` (4h-2b-3a) **Solo se aprovisiona un tenant en operación** (`Trial`, `Active`, `Grace`, `TenantDirectory.Operating`), como todo job por tenant. Un tenant `Suspended` antes del paso se queda pendiente y se aprovisiona cuando vuelve a operar, con su fecha de alta; uno en cierre no se aprovisiona nunca. La retoma corre cada minuto (UTC, cola `default`): es el único que encola el paso, sin un *enqueue* *best effort* después del *commit* del alta (la resolución lo permite como acelerador, nunca como único mecanismo; se omite para no tener dos caminos). Un minuto de espera no cambia nada mientras nada abre flujos.
175. `SUPUESTO:` (4h-2b-3a) **`TenantCreatedV1` lleva solo el `TenantId`**, el mismo que el de la envoltura, y el consumidor los compara: si difieren, no escribe nada en ninguno y registra el hecho con un aviso (`EventId` 1915, sin ids), y la entrega se da por consumida. Reintentar no lo arregla (el mensaje es el mismo) y envenenarlo no protege más; el patrón de descarte es el de los otros consumidores (`CancelApprovalConsumer`), y el job de cada hora siembra el tenant de verdad. Ni el nombre ni la zona del tenant viajan: el consumidor los lee de `ITenantTimeZones` en su alcance.
176. `SUPUESTO:` (4h-2b-3a) **Una carrera se resuelve con los índices únicos y el reintento de la entrega.** El consumidor no atrapa el 2601: su transacción, con su registro del Inbox, se revierte y el despachador reintenta la entrega, que ya no inserta nada (los tipos con alguna versión de alcance `Tenant` se omiten). El job de cada hora, por su lado, lo trata como ya en 4h-2b-2. Una zona inválida falla igual, cerrada, con la señal 1911, hasta que se corrija o el mensaje se envenene tras sus intentos; el job de cada hora sigue intentándolo.
177. `SUPUESTO:` (4h-2b-3a) **Despliegue N-1.** La migración es solo _expand_ y la API N-1 no conoce la tabla: un tenant creado por una API N-1 mientras el worker ya es N no tiene fila ni evento, y lo siembra el job de cada hora, sin cambios (la conciliación que pide la resolución). Un worker N-1 con una API N deja filas pendientes que el worker N toma al llegar; el `TenantCreatedV1` solo lo escribe el worker N, que también lo consume.
178. `SUPUESTO:` (4h-2b-3b) **La *readiness* es la cobertura de alcance `Tenant` de los doce tipos en una fecha, y la consulta 4i.** Se deriva de `req.ApprovalRoute` (`IApprovalRoutesReadiness.CoverageAsync`): lista para una fecha si cada tipo de `RouteDefaults.All` tiene una versión de alcance `Tenant` vigente ese día. No se lee `plat.TenantProvisioning` (es de Platform, y un paso hecho solo dice que se escribió el evento) ni el Inbox (una entrega dice que se pidió sembrar). Solo el alcance `Tenant` cuenta, porque es el que alcanza a todo trabajador; una ruta de razón social o de grupo no cubre a los demás. Se elige la compuerta, no la *readiness* eventual: 4i, antes de congelar una ruta, llama `CoverageAsync` con la fecha **original** de creación del sujeto en la zona del tenant (no la del consumidor ni la de la entrega); si no está lista, el resultado es "aprovisionamiento pendiente" recuperable: la entrega se reintenta después con la misma fecha, sin abrir un paso, sin congelar ni inventar una ruta y sin elegir una menos específica. Como hoy nada abre flujos con el catálogo, no hay prueba de `OpenApprovalV1` pendiente: es una obligación de 4i, con sus pruebas (la fecha original cerca de la medianoche, el reintento que termina al quedar lista y un sujeto con fecha en un hueco, que no se resuelve reintentando: `PA-F2-004-59`). Para 06 ENT-ApprovalRoute y 07 en §17.
179. `SUPUESTO:` (4h-2b-3b) **El preview dice `RoutesNotProvisioned` en `assumptions`.** Es el cambio menos invasivo de 07: el mismo arreglo `{code, text}` de 4h-2b-1, cuyos códigos ya eran una lista abierta y estable; sin campo nuevo ni otro estado HTTP (sigue siendo 200: una vista potencial, no un error). Va primero, para el tenant entero (algún tipo sin su ruta de alcance `Tenant` vigente hoy, en la zona del tenant), con o sin ruta: una ruta de razón social que sí aplica no hace "configurado" a un tenant que no está listo. Sin ruta, `assumptions` ya no siempre está vacío: trae solo ese código cuando aplica. El preview sigue sin escribir: no siembra, no versiona, no audita ni escribe en el outbox (`ApprovalRoutesReadinessTests` y `ApprovalPreviewTests` lo comparan antes y después). Cambia la descripción de la operación en `openapi/v1.json` y el cliente regenerado; para 07 en §17.
180. `SUPUESTO:` (4h-2b-3b) **Antes de sembrar, ninguna versión 1 de alcance `Tenant` por la API.** La regla es la de la resolución: sin ninguna versión de alcance `Tenant` del tipo y con `validFrom` posterior a la fecha de alta en la zona del tenant, 409 `ApprovalRoutesNotProvisioned` (nuevo, propuesto en 07 §1.3; 409 como `ApprovalRouteExists`: un conflicto con el estado que se resuelve más tarde, no un cuerpo inválido). Como el primer día es mañana o después (`PA-F2-004-54`), son todas: la versión 1 del tenant es siempre la de la siembra, desde la fecha de alta (06 «Rutas iniciales»), y el administrador la cambia con `PUT`. Se compara con la fecha de alta y no "con el tenant sin sembrar" para que la regla siga siendo la del hueco si algún día cambia la del primer día. Sin fecha de alta o con una zona inválida falla cerrado (500, señal 1911), como el resto del comando. Las rutas de razón social y de grupo no cambian. La carrera con el administrador desaparece: el administrador nunca escribe la versión 1 del tenant, así que la siembra (evento, job o reintento) no puede encontrarse con una serie que no sea la suya.
181. `SUPUESTO:` (4h-2b-3b) **Los huecos los detecta el job de cada hora y no se reparan solos.** Un hueco es un tipo cuya primera versión de alcance `Tenant` empieza después de la fecha de alta (06 «Rutas iniciales»: la siembra insert-only omite el tipo). Solo pudo nacer antes de esta parte (un `POST` de 4h-2a antes de que el job sembrara). Cada corrida, después de sembrar, da un aviso por tipo (`EventId` 1916, `Warning`, con solo el nombre del tipo, una enumeración; sin el tenant, fechas ni ids, D26), que operaciones puede alertar; el consumidor de `TenantCreatedV1` no lo revisa (un tenant nuevo no puede tener un hueco desde esta parte). Nada se inserta, se cierra ni se reescribe, y nada elige una ruta menos específica en su lugar: cómo se remedia es `PA-F2-004-59`, resuelta (§15): inventario antes de 4i y reparación histórica solo como excepción autorizada caso por caso. `GapsAsync` detecta solo el **hueco inicial** (`min(ValidFrom)` > fecha de alta): no demuestra la cobertura histórica completa (huecos o traslapes entre versiones, cobertura actual y futura), que es del inventario. 1916 es una señal, no ese inventario ni una reparación, y no gana identificadores. Los días del hueco no están listos (`CoverageAsync`), así que 4i los trata como "aprovisionamiento pendiente", nunca con otra ruta.
182. `SUPUESTO:` (4h-2b-3b) **La recurrencia que falla al registrarse.** Lo que ya existía se queda: `SeedApprovalRoutesSchedule` y `ProvisionTenantsSchedule` atrapan la falla de `AddOrUpdate` (el almacén de Hangfire es SQL), registran un error (1913 y 4362) con solo el tipo de la excepción, y el worker arranca; el siguiente arranque de cualquier instancia vuelve a registrar el mismo id. No se agrega un reintento dentro del proceso: el error es la alerta, y mientras tanto nada se pierde (las filas de `plat.TenantProvisioning` siguen pendientes y la siembra de cada hora se pone al día en su siguiente corrida). Esta parte agrega las pruebas: el error con el tipo y sin el mensaje, el registro en un arranque posterior y que una cancelación no se trague.
183. `SUPUESTO:` (4f-3b-2) **El filtro de alcance de RH es por el centro al que está adscrita hoy cada persona, y es de presentación** (UX-051 "RH: filtro de alcance", 09 §3.5 "UX-051 con filtro de alcance"; `PA-F2-004-61`, opción (a)):
     - lo ve quien tiene sobre otros `Approval.Reassign` (RH y ADM, A-4), `Organization.View` (la lista de centros, `GET /work-sites`) y `Organization.Manage` (las personas de un centro, `GET /employees?workSiteId=…`); un jefe no lo ve y no se pide nada;
     - se llama "Centro actual del trabajador", no "alcance autorizado" ni el centro del día de la solicitud: un traslado no cambia la ruta congelada ni quién decide (`PA-F2-004-61`);
     - "Todo mi alcance" es el valor de inicio y deja la bandeja como la da la API. Un centro lee todas las páginas de sus personas y deja solo los pasos cuyo `employee.id` está en ellas; el conjunto se usa solo cuando sus páginas están completas. De la lectura solo se guardan los ids (`EmployeeSummary`, sin CURP, RFC ni NSS), en memoria y bajo el tenant y la persona de la sesión. Los contadores de los demás filtros cuentan sobre lo que el centro deja;
     - mientras falta una página de la bandeja o de las personas del centro, no se muestra ninguna tarjeta como si fuera del centro, los contadores dicen "…" y no se dice que no hay solicitudes (un `status` dice qué se lee). Si la lectura de las personas falla, el filtro se queda, sin tarjetas, con una `alert`, "Leer otra vez" y "Ver todo mi alcance": la bandeja nunca se amplía sola a todo el alcance (la preferencia de `PA-F2-004-61`). La bandeja no tiene acciones de lote; cada decisión es de una tarjeta visible;
     - perder `Approval.Reassign`, `Organization.View` u `Organization.Manage`, otra persona u otro tenant olvidan el centro elegido; quien no tiene los tres permisos ve la bandeja autorizada normal, sin pedir ninguno más;
     - es "hoy": un paso de alguien que cambió de centro sale en su centro de hoy, y uno de alguien sin centro vigente solo en "Todo mi alcance". La lista de centros es la del tenant; uno fuera del alcance de RH no deja ninguna tarjeta, porque `GET /employees` ya responde con el alcance de quien lee;
     - la API decide lo que cada quien ve y decide (SEC-028): el filtro nunca muestra un paso que la bandeja no dio.
184. `SUPUESTO:` (4f-3b-2) **"Reasignar" pasa el paso a RH del alcance, desde el detalle** (A-4, RN-205; 07 `POST /approvals/{stepId}/reassign` de 4d-2; `PA-F2-004-40` y `PA-F2-004-60`, opción (a)):
     - se ofrece en un paso pendiente a quien tiene `Approval.Reassign` sobre otros, sin mirar si la web lee su tarjeta: la API decide (404 fuera del alcance, 403 `ConflictOfInterest`, 409). En la tarjeta de la bandeja es un enlace que abre el detalle con el formulario abierto, porque reasignar pide un motivo y la tarjeta se queda en ≤ 2 toques para decidir (UX-051, RNF-020);
     - el único destino es RH del alcance (`assignee` = `HrOfScope`, `userId` nulo). La web no tiene cómo elegir a una persona que decida aprobaciones de ese trabajador: `GET /users` es solo de ADM (`Role.Manage`) y no dice quién llega al trabajador, así que ofrecerlo daría personas que la API rechaza con 409 (`PA-F2-004-60`);
     - el motivo es obligatorio y empieza sin marcar: los cuatro códigos del catálogo (`ApproverUnavailable`, `WrongApprover`, `ApproverConflict`, `Other`) con sus palabras en es-MX, sin texto libre (la opción (b) de `PA-F2-004-15`). Sin motivo no se manda nada, y el error toma el foco;
     - el formulario dice a quién pasa y que reasignar no decide (D14): quien la esperaba ya no podrá decidirla.
185. `SUPUESTO:` (4f-3b-2) **Qué hace "Reasignar" con cada respuesta** (07 §1.3 y §1.4, `SUPUESTO` 91):
     - manda `If-Match` con el `etag` del detalle e `Idempotency-Key` por paso, `etag` y motivo;
     - 200: dice "Reasignada: …" en su propia región `status`, que toma el foco; vuelve a leer el paso, que ya dice que se pasó a otra persona y no ofrece nada, y un enlace lleva al paso nuevo (`stepId` de la respuesta);
     - sin respuesta, un 5xx o 409 `Conflict` con `Retry-After`: conserva la llave y ofrece "Intentar de nuevo"; un 409 `Conflict` sin `Retry-After` dice que ya se había registrado y vuelve a leer;
     - 404, 409 `InvalidStateTransition` (ya no espera, ya espera a RH, o el destino no decide) y 412: dicen su motivo, olvidan la llave y vuelven a leer; los dos primeros cierran el formulario;
     - 403 `ConflictOfInterest`, otro 403 y 400 dicen su motivo, con el formulario abierto; cualquier otro, también 422 `IdempotencyKeyReused`, dice que no se pudo, con el código de soporte;
     - 401: la operación no lleva `x-reauth`, así que es una sesión terminada; ofrece volver a entrar. No guarda borrador: solo hay un motivo de catálogo que elegir otra vez.
186. `SUPUESTO:` (4f-3b-2) **El panel de contexto por tipo** (UX-052 §3; `SUPUESTO` 117):
     - una corrección (`PunchCorrection`, cuyo `subjectId` es la corrección, ADR-020) se lee con `GET /corrections/{correctionId}` para quien tiene `Correction.View` sobre otros (el jefe de su equipo, RH y ADM de su alcance). Muestra "registrado vs. propuesto" como UX-072 (`Values`: registrado, vigente y propuesto, con la evidencia de la hora registrada desde `GET /punches/{punchId}` si tiene `Punch.View`, y nunca una hora como cierta antes de saberla, D50), el motivo con su texto (o "texto suprimido") y el enlace a la corrección completa;
     - sin el permiso, el panel lo dice y no se pide la corrección; un 404 dice que no está a su alcance (un usuario nombrado puede decidir un paso cuya corrección no lee, `SUPUESTO` 93); otro error ofrece "Leer otra vez";
     - otro tipo dice que la web aún no muestra su contexto: el de cada uno llega con su tipo, y la página nunca lo inventa. Las cuentas de 07 (`context`) siguen junto al dato de la tarjeta.
187. `SUPUESTO:` (4f-3b-2) **La línea de tiempo completa** (UX-052 §4, "creada, escalada"; `SUPUESTO` 115):
     - junta los pasos de la corrección, cuando se lee (desde "Solicitada por el trabajador", la "creada" de UX-052, con quién, cuándo, el comentario y la evidencia), con los del paso: cuándo empezó a esperar y su nivel, "Se escaló" si `escalated` (sin hora: los escalamientos llegan con 4j) y cómo dejó de esperar ("Se aprobó", "Pasó a otra persona", …), con quién (o "Tú") y cuándo, sin repetir la frase de la resolución;
     - en el orden de su hora, de la más antigua a la más reciente; "Se escaló" va justo después de que el paso empezó a esperar, y una línea sin hora va al final, en su orden;
     - las horas, en la zona de la Ciudad de México, como en la página de la corrección. Un paso de otro tipo solo tiene las líneas del paso.

188. `SUPUESTO:` (4i-1) **Un paso lleva su instancia y su revisión juntas o ninguna** (`CK_ApprovalStep_FlowInstance`), y las refiere con su tenant (`FK_ApprovalStep_ApprovalRouteSnapshot` sobre el UQ `(TenantId, FlowInstanceId, Revision)` de 06, que es el índice agrupado de la tabla). 06 nombra las columnas y la llave, no el `CHECK`; un paso con una sola de las dos no diría a qué revisión pertenece. Un paso de 19h, de un `req.Request` o abierto con el interruptor apagado las deja nulas, y SQL Server no revisa una llave con una columna nula.
189. `SUPUESTO:` (4i-1) **La forma de `RouteJson`** (`FrozenRouteJson.Write`, la que tomará `Request.RouteSnapshotJson`; 06 solo dice "los niveles que aplican, numerados otra vez, con el tipo de aprobador y el id de la persona resuelta, y la regla de escalamiento"): `{"levels":[{"level":1,"route":…,"policy":{"key":…,"valueId":…,"value":…},"assignee":…,"employeeId":…,"userId":…}],"escalation":{…},"optionalLevelsDeferred":true}`, sin espacios y en ese orden. `route` es lo que el nivel dice después de resolver la referencia (lo que RN-205 vuelve a resolver: un nivel `DirectManager` que fue a RH porque no había jefe, A-2, sigue siendo del jefe) y `assignee` con los dos ids a quién se resolvió (RH del alcance sin ids); `routeUserId` solo en un nivel `SpecificUser`; `policy` solo en el nivel de la referencia (RN-161, `PA-F2-004-43`): la clave, el `org.PolicyValue` aplicado (nulo con el valor por defecto de 03 §12.3) y su valor (nulo si el trabajador no tenía ubicación ese día, y entonces RH, como 19h); `escalation` es el texto canónico de `EscalationJson`. Solo ids y enumeraciones. Sin lector todavía (4i-2 lo necesita para RN-205).
190. `SUPUESTO:` (4i-1) **El interruptor es un valor del ambiente** (`Approvals:FreezeRoutes`, App Settings, 05 §18.5), como `Notifications:Email:Enabled`, no una fila de `plat.FeatureFlag`, que no existe todavía; apagado por defecto en todos los ambientes y sin secreto. Apagado, `OpenApprovalConsumer` hace exactamente lo de 19h: no consulta la *readiness* ni el catálogo y no escribe ninguna ruta congelada. Es distinto de la marca del corte de 06 (`ApprovalsV2CutoverCompletedAtUtc`), que 4i-1 no lee: siempre congela como "antes de la marca".
191. `SUPUESTO:` (4i-1) **"Aprovisionamiento pendiente" es una entrega que falla sin escribir nada** (contrato de `IApprovalRoutesReadiness`, resolución de `PA-F2-004-59`). La transacción se revierte con su registro del Inbox, el mensaje sigue en el outbox (durable) con su `OccurredAtUtc`, y el despachador lo reintenta con su espera exponencial (de 1 s a 5 min) hasta 10 intentos; después queda *poison* con la alerta 4102, y la retoma explícita e idempotente es devolverle intentos (operación, por *runbook*): el Inbox y la búsqueda del paso del sujeto impiden un segundo paso. Ninguna entrega se marca procesada sin su continuación. El registro distingue la espera transitoria (1917, `Warning`: algún tipo sin ninguna versión de alcance `Tenant`, que la siembra todavía puede escribir) del hueco persistente (1918, `Error`: hay series, pero ninguna cubre la fecha; reintentar no lo arregla), sin parámetros (D26). El despachador registra 4101 con el tipo de la excepción, cuyo mensaje no lleva datos. Como 10 intentos duran unos 8,5 minutos (esperas de 1+2+…+256 s = 511 s, más el sondeo; `OutboxDispatcherOptions`) y la siembra de cada hora puede tardar más, un tenant sin sembrar envenena el mensaje: por eso el interruptor espera el inventario (`PA-F2-004-62`).
192. `SUPUESTO:` (4i-1) **La fecha de la ruta es la de creación del sujeto en la zona del tenant**: el instante de la envoltura, que el módulo escribe en la transacción que crea el sujeto y que cada reintento conserva (`TenantCalendar.Today` con `Tenant.DefaultTimeZone`, fallo cerrado 1911), nunca la de la entrega. Con ella se consulta la *readiness* y se elige la versión más específica (`ApprovalRouteCatalog.FindAsync`). La referencia de `PunchCorrection` se resuelve con el criterio de 19h, sin cambios (RN-161: el valor de la clave en la fecha del sujeto, `effectiveFrom`, y el jefe directo en el instante de la envoltura), así que encenderlo no cambia a quién llega un paso; solo agrega la evidencia. El paso vence a las 48 h naturales de 19h hasta que 4j lea la regla congelada.
193. `SUPUESTO:` (4i-1) **Antes de la marca, solo niveles obligatorios y un solo nivel.** `RouteFreezing.BeforeCutover` toma los primeros niveles del conjunto cerrado de su tipo (`RouteRules.MandatoryLevels`, sin `when`) y falla cerrado si la versión no empieza con ellos; un opcional configurado se queda en la versión y no se aplica (`"optionalLevelsDeferred": true`). El consumidor no abre un flujo de más de un nivel (`Leave`) ni uno sin escalamiento (`NoticeOnly`, cuyo paso tendría `DueAtUtc` nulo): la entrega falla cerrada. Hoy el puerto solo admite `PunchCorrection`, de un nivel y con escalamiento, así que nunca ocurre. Con un nivel, `require_distinct_approvers` no tiene con quién comparar: se pasa `true`, el valor del catálogo, y 4i-2 lo lee de `Organization.Contracts`.
194. `SUPUESTO:` (4i-1) **El titular de una ruta congelada es el trabajador de su sujeto** (D56, 06 §8 «Solicitudes e incidencias»), como el de un paso; 06 no le da columna del trabajador, así que el handler la encuentra por los pasos de su instancia, que la misma transacción escribe. Se entrega sin la ruta (nombra a los aprobadores, como la de un `req.Request`) y sin el mensaje de su causa (un id técnico de otro módulo), cada uno con su marca; se conserva como el paso (`PseudonymousRequestsStoreHandler`). El acceso de un paso suma `flowInstanceId` y `routeRevision`. `CorrectionPolicies` (`Organization.Contracts`) gana `EmployeeRequestApproverValueId`, opcional y fuera de la igualdad (dice de dónde viene el valor, no cuál es): la "versión de la política" que 03 RN-161 pide guardar.
195. `SUPUESTO:` (4i-1) **Con el interruptor encendido, un cambio de jefe o una reasignación todavía crean el paso nuevo sin instancia** (`PendingStepReplacement` de 4d-1 y 4d-2, sin cambios), justo el caso que el relleno de 4i-2 cubre con `BackfilledReassignment`. Por eso el interruptor no se enciende en ningún ambiente antes de 4i-2.
196. `SUPUESTO:` (4i-1) **4i se parte en tres PR** (§1, item 9) porque junto pasaba de 1 500 líneas: la tabla con la apertura (4i-1), la resolución otra vez de RN-205 con el relleno (4i-2) y el avance de varios niveles con la marca del corte (4i-3). 4i-1 va primero porque las otras dos escriben revisiones de la tabla que crea.

## 15. `PREGUNTA ABIERTA`

1. `PREGUNTA ABIERTA (PA-F2-004-1):` **¿Dónde viven las rutas por defecto de 02 §5.3 y los números de RN-203** (plazos, relojes, destinos, el máximo de 2 escalamientos, las 2 h y los 60 min del permiso) **y el horario por defecto de S-18** (L–V 09:00–18:00)? No son parámetros legales (`RegulatoryParameterSet`), pero no pueden ser constantes. Opciones: (a, recomendada) filas de `req.ApprovalRoute` de alcance `Tenant` que se crean al dar de alta el tenant y se editan con `/approval-routes`, con el horario por defecto como una clave nueva del catálogo de políticas; (b) claves `Approval.*` del catálogo de políticas (03 §12) con sus valores por defecto, que las rutas pueden sobrescribir; (c) las dos. Bloquea 4h y, por ella, 4i, 4j y 4k. **Resuelta por el dueño (19-dic-2026):** opción (a). Las rutas iniciales de 02 §5.3 son filas de `req.ApprovalRoute` de alcance `Tenant`, sembradas de forma idempotente en altas y tenants existentes sin sobrescribir ajustes, con reglas y vigencias versionadas y `LevelsJson` y `EscalationJson` validados en servidor con los límites de RN-203 (máximo dos escalamientos); el horario de respaldo de S-18 va en políticas (`Approval.fallback_business_hours`), sin dos configuraciones del mismo valor (06 ENT-ApprovalRoute, 03 §12.3).
2. `PREGUNTA ABIERTA (PA-F2-004-2):` **¿Dónde se guarda la ruta congelada de un sujeto del puerto?** 06 solo tiene `RouteSnapshotJson` en `req.Request`, y una corrección, una extra o una justificación no tienen `Request`. Opciones: (a) una tabla `req.ApprovalRouteSnapshot` por sujeto, append-only; (b) `RouteSnapshotJson` en `req.ApprovalStep`; (c) crear todos los pasos al abrir el sujeto, con un estado nuevo "en espera". Recomendada: (a), porque la ruta es del sujeto, no de un paso, y no cambia el vocabulario de estados. Bloquea 4i. **Resuelta por el dueño (19-dic-2026):** opción (a). Un sujeto del puerto sin `req.Request` guarda su ruta resuelta y su versión al abrir en `req.ApprovalRouteSnapshot`, append-only, por tenant, tipo, sujeto e instancia del flujo; una solicitud sigue con `RouteSnapshotJson`, sin segunda fuente. La evidencia no cambia con la configuración, y al decidir se revalida siempre la autorización efectiva (06 ENT-ApprovalRouteSnapshot, 03 RN-200).
3. `PREGUNTA ABIERTA (PA-F2-004-3):` **¿Qué son "48 h laborables"?** (a, la que sigue el núcleo) 48 horas dentro de las horas laborables del aprobador; (b) dos días hábiles (48 h que solo corren en días hábiles), como leyó 19h. Con (b), una corrección del viernes a las 17:00 escala el martes a las 17:00; con (a), el lunes de la semana siguiente. Afecta los números de 4j, no el núcleo, que soporta los dos con otra función de horas. **Resuelta por el dueño (19-dic-2026):** opción (a), conforme a RN-203. Se acumulan horas efectivas del horario del aprobador en su zona IANA, sin festivos aplicables; sin horario, el respaldo L–V 09:00–18:00 de S-18; los relojes naturales se mantienen donde RN-203 los exige. Se alinea 19h y se prueban fines de semana, festivos y jornada parcial (03 RN-203, 11 INV-14).
4. `PREGUNTA ABIERTA (PA-F2-004-4):` **ADR-020 §2 dice que Requests nunca referencia "el resto de `Scheduling.Contracts` para aprobar"**, y 05 §3.4 (y `ContractWhitelist`) le permiten consumir `Scheduling`. Las horas laborables y los festivos del aprobador no son información del sujeto: ¿cabe leerlos con `ISchedulingQueries`? Elección conservadora para 4j: sí, solo del aprobador y nunca del sujeto. **Resuelta por el dueño (19-dic-2026):** se precisan ADR-020 §2 y 05 §3.4 antes de introducir la dependencia: solo la consulta del calendario del aprobador, por un contrato acotado y nunca con datos del sujeto, que siguen llegando por el puerto. TST-089 verifica `ContractWhitelist` y la ausencia de ciclos; como `ISchedulingQueries.GetDayContextAsync` da la modalidad, la zona y el horario de cualquier trabajador, 4j aísla la operación en una interfaz específica de `Scheduling.Contracts`.
5. `PREGUNTA ABIERTA (PA-F2-004-5):` **¿La delegación se aplica al abrir cada paso o al congelar la ruta del sujeto?** El núcleo la aplica al abrir cada paso (`SUPUESTO` 11).
6. `PREGUNTA ABIERTA (PA-F2-004-6):` **¿Qué pasa con los pasos delegados cuando la delegación termina?** Elección conservadora (4c): se quedan como están y los decide el delegante o RH; la alternativa es reemplazarlos por pasos del delegante.
7. `PREGUNTA ABIERTA (PA-F2-004-7):` **¿Un lote admite permisos con o sin goce y justificaciones sin adjunto médico?** RN-206 permite "permisos" sin decir si incluye los permisos con o sin goce, y solo prohíbe las justificaciones con adjunto médico; 07 dice "solo permisos, vacaciones sin conflicto y extra; **nunca** correcciones ni justificaciones médicas". El núcleo sigue la lista más estrecha (`SUPUESTO` 26).
8. `PREGUNTA ABIERTA (PA-F2-004-8):` **¿Cómo se registra en `req.ApprovalEscalation` un escalamiento a RH del alcance?** 06 solo tiene `EscalatedToEmployeeId` y `EscalatedToUserId`. Elección conservadora: los dos nulos (`SUPUESTO` 28); la alternativa es una columna `EscalatedToKind` con el vocabulario de `AssigneeKind`.
9. `PREGUNTA ABIERTA (PA-F2-004-9):` **Cuando RN-205 reasigna un paso, ¿el paso nuevo conserva su vencimiento y su nivel de escalamiento?** Elección conservadora (4d): sí, para que el trabajador no pierda tiempo por un cambio que no pidió.
10. `PREGUNTA ABIERTA (PA-F2-004-10):` **¿Cuándo vence el segundo escalamiento de un permiso?** RN-203 da un solo plazo (`min(creación + 2 h, inicio solicitado − 60 min)`) y dos destinos. El núcleo aplica la misma fórmula desde el primer escalamiento (`SUPUESTO` 20).
11. `PREGUNTA ABIERTA (PA-F2-004-11):` **¿Qué es una delegación por defecto (`IsDefault`)?** RN-202: "si el jefe tiene delegado por defecto, la delegación se activa sola al aprobarse sus vacaciones"; 06 da `StartDate` y `EndDate` sin `?`. Opciones: (a) una fila plantilla con `IsDefault = 1`, de la que BLK-F2-008 crea una delegación fechada por cada vacación aprobada; (b) la fila fechada que BLK-F2-008 crea al aprobar las vacaciones, marcada con `IsDefault = 1` para decir de dónde vino, con el delegado por defecto guardado aparte (una preferencia del jefe). Recomendada: (b), porque toda fila tiene fechas reales y `Apply` las lee igual; con (a), cada lector tendría que excluir la plantilla y sus fechas no significarían nada. Elección conservadora mientras tanto: `SUPUESTO` 31.
12. `PREGUNTA ABIERTA (PA-F2-004-12):` **¿Quién escribe los handlers de `req.ApprovalDelegation` y `req.ApprovalEscalation`, y qué entrega su acceso?** Elección (`SUPUESTO` 33): una rebanada de 33i-1 de BLK-F1-033 antes de que 4c y 4j escriban datos reales; la alternativa es que los escriban 4c y 4j con sus primeras filas. Para el acceso, recomendación: al delegante, sus delegaciones con su delegado; al delegado, las que recibió con su delegante; al trabajador, los escalamientos de sus pasos sin el destino, como 33i-1e-2b retiene quién decide un paso (pregunta 92 de la nota de BLK-F1-033). **Actualización:** la parte 33i-1e-3 de BLK-F1-033 (§27 de su nota) escribió los handlers antes de 4c y 4j, con esa recomendación: al delegante y al delegado, cada delegación con su papel y el id de la otra persona (y quién la creó o cambió solo si fue el titular); al trabajador, los escalamientos de sus pasos sin el destino. Lo que queda abierto pasa a las preguntas 97 a 101 de esa nota.

Las preguntas 11 y 12 son de 4b (#472).

13. `PREGUNTA ABIERTA (PA-F2-004-13):` **¿Con qué política se lee el nivel de un paso de RH de 19h al reubicarlo?** (a, la que sigue 4d-1) la del día del cambio; (b) la de la fecha del sujeto, que guardará la ruta congelada (`PA-F2-004-2`). Solo difieren si el tenant cambió `Correction.employee_request_approver` entre la solicitud y el cambio de jefe.
14. `PREGUNTA ABIERTA (PA-F2-004-14):` **¿La baja de un jefe reubica los pasos pendientes de quienes dependían de él?** RN-205 habla de "un nuevo ManagerAssignment", y la baja termina las asignaciones sin crear otras (D38): los pasos se quedan con quien se fue. Opciones: (a, la conservadora de 4d-1) no se mueven, y RH del alcance los decide (A-4) o los reasigna (4d-2); (b) Organization publica también el fin de la asignación y los pasos van a RH (A-2) desde el día de la baja.
15. `PREGUNTA ABIERTA (PA-F2-004-15):` (para 4d-2) **¿Cómo se guarda el motivo de una reasignación?** 07 solo dice "con motivo". Opciones: (a, recomendada) texto libre en `req.RequestNote` con un tipo nuevo (`ReassignmentReason`), como el comentario de una decisión, lo que cambia `CK_RequestNote_Kind` (migración expand) y el inventario D56; (b) un código de catálogo en `Reason` de la auditoría, sin texto libre.

    **Elección en 4d-2** (la conservadora del encargo): (b). El código es de un catálogo cerrado (`ApproverUnavailable`, `WrongApprover`, `ApproverConflict`, `Other`), va en `reasonCode` y se guarda en el `Reason` de la auditoría, sin migración ni cambio del inventario (`SUPUESTO` 47). Sigue abierta: falta confirmar si basta un código o hace falta texto libre (a), y de quién es el catálogo, como en `PA-F2-004-28`.

Las preguntas 13 a 15 son de 4d.

16. `PREGUNTA ABIERTA (PA-F2-004-16):` (4c-1) **¿Cuál es el contrato de `/approval-delegations`?** 07 da la ruta, los roles y la `K`, pero no el cuerpo, la respuesta ni los errores. 4c-1 sigue los `SUPUESTO` 49 a 51: los nombres de 06, una vista con `etag`, el código nuevo `ApprovalDelegationOverlap` (409) para un traslape e `InvalidStateTransition` (409) para terminar lo que ya terminó. Falta confirmar también si la lista lleva filtros (por estado o por persona) y si la fila de 07 incluye a ADM, como su matriz de §2.3.
17. `PREGUNTA ABIERTA (PA-F2-004-17):` (para 4c-2) **¿Dónde se deriva el rol `Delegate`?** 07 §2.2 lo deriva de una `req.ApprovalDelegation` vigente y la matriz de 07 §2.3 le da la columna MGR, pero los roles derivados los lee Organization (`AssignedRolesReader`), que no puede consumir Requests (05 §3.4). Hasta que se derive, un delegado sin equipo no tiene `Approval.Decide`: recibe 403 en la lista y no podrá decidir los pasos delegados. Opciones:
    - (a, recomendada) una fuente de roles derivados por módulo, que el host compone con la de Organization, sin una referencia nueva entre módulos;
    - (b) que la bandeja y la decisión autoricen al delegado por el paso (es su asignado) y no por un rol;
    - (c) un contrato de Requests que consuma Organization, lo que cambia 05 §3.4.
18. `PREGUNTA ABIERTA (PA-F2-004-18):` (4e-1) **¿De qué largo es `Origin`?** 06 ENT-Request le da vc(16) y el valor `NoticeClassification`, que tiene 20 caracteres. 4e-1 usa vc(24) (`SUPUESTO` 57). Opciones: (a, recomendada) vc(24) en 06; (b) un valor más corto, como `Notice`, que también cambia el glosario.
19. `PREGUNTA ABIERTA (PA-F2-004-19):` (para BLK-F2-009) **¿Vence una contrapropuesta sin respuesta, y cuándo? ¿Qué pasa con una `CancellationRequested` que nadie decide antes del inicio?** 03 RN-184 no lo dice. Elección conservadora (`SUPUESTO` 59): la contrapropuesta vence como una pendiente (`Expired`), y la cancelación pedida no tiene transición del sistema (sigue aprobada hasta que el jefe la decide; nunca se cancela por silencio, D14). Si la contrapropuesta vence, el índice de vencimiento de 06, filtrado a `Pending`, tendría que incluir `CounterProposed`.
20. `PREGUNTA ABIERTA (PA-F2-004-20):` (para 4e-2) **¿Quién cancela?** 03 §10 solo pone al trabajador, y 07 `/cancel` dice "EMP, HR". ¿RH cancela solo una pendiente, o también una aprobada (vacación, licencia, extra)? ¿El jefe que la presentó por el trabajador (`Origin` `Manager`) puede retirarla? Elección conservadora (`SUPUESTO` 62 y 63): el trabajador, según el estado; RH, solo una pendiente, y un permiso aprobado lo revoca; nadie más.
21. `PREGUNTA ABIERTA (PA-F2-004-21):` (para BLK-F2-011) **¿Se cancela una extra aprobada? ¿Dónde vive la aceptación de una extra asignada por el trabajador** ("opcional por política", RN-186)? Elección conservadora: ninguna de las dos está en la máquina común (`SUPUESTO` 61 y 64), y BLK-F2-011 agregará la fila o el estado con su `CHECK`.
22. `PREGUNTA ABIERTA (PA-F2-004-22):` (4e-1) **¿Un evento de solicitud puede ser de `Kiosk` o de `Support`?** 06 §1.4 los admite en `[E]`. Elección: no (`SUPUESTO` 69).
23. `PREGUNTA ABIERTA (PA-F2-004-23):` (para BLK-F2-010) **¿Qué parámetro decide si una licencia se cancela sin aprobación?** RN-185 le da a `LeaveRequest` "el mismo ciclo que RN-184", pero RN-108 lee `P.Vacation.auto_cancel_min_days_before`. Elección: la máquina recibe el hecho ya calculado (`SUPUESTO` 65), y el subtipo decide qué parámetro lee, nunca una constante.
24. `PREGUNTA ABIERTA (PA-F2-004-24):` (4e-2a, para 4i y los subtipos) **¿Qué trae el detalle de una solicitud además de la línea de tiempo, y quién más lo ve?** 07 dice "ruta congelada, pasos, contexto y línea de tiempo" para los "Involucrados", sin la forma. Elección conservadora (`SUPUESTO` 76 y 77): solo el resumen y la línea de tiempo con nombres, para quien alcanza al trabajador con `Request.View`. Falta decidir:
    - la forma de la ruta congelada (`PA-F2-004-2`) y de cada paso en el detalle;
    - el contexto del aprobador (saldo, calendario del equipo e incidencias de 90 días, RF-INC-012), que leen otros módulos;
    - si el asignado de un paso fuera del alcance (un delegado, un `SpecificUser`) también es "involucrado";
    - quién ve el motivo (su código puede decir algo de la salud del trabajador, RN-185) y si el comentario de una decisión se muestra al trabajador, con qué tipo de nota.
25. `PREGUNTA ABIERTA (PA-F2-004-25):` (para 4e-2b) **¿Con qué permiso se cancela y se revoca?** 07 dice "EMP, HR" para `/cancel` y "HR" para `/revoke`, pero ningún permiso de la matriz tiene esos roles: `Request.SubmitOwn` es solo del trabajador y `Request.Manage` también es del jefe. Opciones:
    - (a, recomendada) dos permisos nuevos con esas filas, `Request.Cancel` (S EMP, O HR, A ADM) y `Request.Revoke` (O HR, A ADM), con la versión de la matriz y su prueba de transcripción, como `PunchReview.Reopen` en BLK-F1-018;
    - (b) `Request.SubmitOwn` para el trabajador y `Request.Manage` para RH, con la parte de la máquina como barrera, de modo que el jefe recibe 403 `Forbidden`. Pero el contrato publicaría MGR en `x-roles`.

    **Elección en 4e-2b** (la del dueño en el encargo): (a), sin ADM, porque las filas de 07 no lo nombran (`SUPUESTO` 79). Sigue abierta: falta confirmar si ADM cancela y revoca, como su A en la matriz de 07 §2.3, y escribir los dos permisos en 07 §2.3.
26. `PREGUNTA ABIERTA (PA-F2-004-26):` (para 4e-2b) **¿Dónde vive el motivo de una revocación, y de dónde sale el plazo de RN-108 en una cancelación genérica?** 07 dice "con motivo", pero no si es un código o texto libre. Un texto necesita otro tipo de nota en `req.RequestNote` (ampliar `CK_RequestNote_Kind`, y que el handler ARCO de 33i-1 lo entregue). El plazo de RN-108 es `P.Vacation.auto_cancel_min_days_before`, que solo conoce el catálogo de políticas de Organization; ningún contrato lo expone, y cancelar una vacación o una licencia aprobada además reintegra días, que es del subtipo. Elección conservadora para 4e-2b:
    - el motivo de una revocación es un código de un catálogo cerrado en `PayloadJson` del evento, sin texto libre;
    - la cancelación genérica de una aprobada cubre solo los permisos (RN-182, antes de su inicio);
    - en una vacación o una licencia aprobada responde 409 `InvalidStateTransition` hasta que su subtipo (BLK-F2-008 y BLK-F2-010) lea el parámetro y reintegre los días, nunca con una constante.

    **Elección en 4e-2b** (la del dueño en el encargo): la conservadora, con el catálogo de `SUPUESTO` 80 y el 409 de `SUPUESTO` 82. Sigue abierta, junto con `PA-F2-004-28`.
27. `PREGUNTA ABIERTA (PA-F2-004-27):` (4e-2b, para BLK-F2-005) **¿Cuándo empieza un permiso, para cancelarlo o revocarlo** (RN-182)? Opciones:
    - (a, la que sigue 4e-2b) al inicio de su primer día en la zona del centro de trabajo (`SUPUESTO` 83);
    - (b) a la hora autorizada que guarda el subtipo;
    - (c) a la hora autorizada menos un margen de la política.

    Con (b) o (c), BLK-F2-005 calcula el hecho y la máquina no cambia.
28. `PREGUNTA ABIERTA (PA-F2-004-28):` (4e-2b) **¿De quién es el catálogo de motivos de una revocación?** Opciones:
    - (a, la que sigue 4e-2b) un catálogo cerrado del código, escrito en 03 RN-182 o en 06 (`SUPUESTO` 80);
    - (b) un catálogo por tenant, en el catálogo de políticas;
    - (c) el código más una nota opcional de texto libre: un tipo nuevo en `req.RequestNote` (`CK_RequestNote_Kind`), que el handler ARCO de 33i-1 entregue o retenga.

    También falta confirmar que el titular ve el código (`SUPUESTO` 88).
29. `PREGUNTA ABIERTA (PA-F2-004-29):` (4e-2b, para 4n) **¿Quién recibe un aviso cuando se cancela o se revoca una solicitud?** 09 §7.2 (N-06) y RF-INC-012 CA2 solo nombran la cancelación del trabajador, con aviso al aprobador. Falta decidir si avisa también:
    - cuando RH cancela una pendiente (al trabajador o al aprobador);
    - cuando RH revoca un permiso (al trabajador).

    Elección conservadora para 4n: solo la cancelación del trabajador avisa al aprobador, y lo demás espera a que 09 agregue el evento (`SUPUESTO` 84).
30. `PREGUNTA ABIERTA (PA-F2-004-30):` (4d-2) **¿A quién se puede reasignar un paso?** A-4 dice "reasignar" sin decir a quién. Opciones:
    - (a) RH del alcance o cualquier usuario activo del tenant con `Approval.Decide`, aunque su alcance no llegue al trabajador. Ese usuario vería en su bandeja la tarjeta y el nombre de un trabajador fuera de su alcance, lo que SEC-028 no admite sin una decisión;
    - (b, la que sigue 4d-2) solo una persona cuyo alcance de `Approval.Decide` llegue al trabajador al reasignar: su jefe, RH de sus unidades o un administrador; otro jefe de la cadena, solo si el alcance de jefe de la empresa llega a toda la cadena (`SUPUESTO` 92 y 93);
    - (c) cualquier miembro, autorizado por el paso y no por un rol, como la opción (b) de `PA-F2-004-17`.

    También falta confirmar si reasignar a RH un paso que ya está en RH debe dar 409 o no hacer nada, y si ADM, que la fila de 07 nombra, reasigna en todo el tenant.

31. `PREGUNTA ABIERTA (PA-F2-004-31):` (4g-1) **¿Por dónde llega un jefe a sus delegaciones?** UX-094 está en Configuración > Estructura, cuyo menú pide `Organization.Manage`. Un jefe con `Approval.Decide` sobre su equipo tiene la pestaña, pero llega a ella solo por su dirección. Opciones:
    - (a, la que sigue 4g-1) la pestaña para quien tiene `Approval.Decide` sobre otros, sin cambiar el menú;
    - (b) el menú también lleva a Estructura con `Approval.Decide`;
    - (c) el jefe delega desde su bandeja (UX-051, 4f: "Delegar mis aprobaciones"), y la pestaña de UX-094 queda para RH y ADM.
32. `PREGUNTA ABIERTA (PA-F2-004-32):` (para 4g-2) **¿Cómo elige un jefe a su delegado?** El alta necesita buscar personas, y `GET /employees` pide `Organization.Manage`, que el jefe no tiene. RN-202 permite delegar en "otro jefe o RH", que no son del equipo del jefe. Opciones:
    - (a, la que seguiría 4g-2) el alta solo para RH y ADM, también para las delegaciones propias de una persona de RH que es jefe;
    - (b) una búsqueda nueva de las personas que deciden aprobaciones en el alcance del jefe, en API-Approvals **[docs]**;
    - (c) el jefe elige entre su equipo y sus pares (API-Team), sin RH.
33. `PREGUNTA ABIERTA (PA-F2-004-33):` (4g-1) **¿Se muestra la pestaña antes de 4c-2?** Hoy las delegaciones se registran y no se aplican. Opciones:
    - (a, la que sigue 4g-1) mostrarla con el aviso de `SUPUESTO` 102, para ver y terminar las que la API ya guardó;
    - (b) esconderla hasta 4c-2.
34. `PREGUNTA ABIERTA (PA-F2-004-34):` (4f-1a) **¿En qué orden va la bandeja?** UX-051 dice "orden por fecha de efecto", pero la API ordena por `dueAt` (la que escala antes) y no trae la fecha de efecto. Opciones:
    - (a, la que sigue 4f-1a) el orden de la API, por vencimiento;
    - (b) la bandeja trae la fecha de efecto de cada tipo y la API ordena por ella **[docs]**;
    - (c) 09 cambia a "orden por vencimiento".
35. `PREGUNTA ABIERTA (PA-F2-004-35):` (4f-1a) **¿Qué es "Vencen hoy"?** Opciones:
    - (a, la que sigue 4f-1a) lo que la API llama `dueToday`: las que escalan en las próximas 24 horas, también las vencidas;
    - (b) las que escalan antes de que termine el día natural en la zona de quien aprueba;
    - (c) como (a), sin las vencidas, que tendrían su propio filtro.
36. `PREGUNTA ABIERTA (PA-F2-004-36):` (4f-1a) **¿"Escalada a ti" también cuando RH ve un paso escalado a otra persona?** `escalated` es `EscalationLevel > 0` y no dice a quién. Opciones:
    - (a, la que sigue 4f-1a) mostrarlo siempre que `escalated` sea verdadero;
    - (b) la API dice si el paso se escaló a quien lee la bandeja **[docs]**, y para los demás la tarjeta dice "Escalada".
37. `PREGUNTA ABIERTA (PA-F2-004-37):` (4f-1a) **¿Dónde está "Aprobaciones" en el menú de RH?** 09 §3.4 la pone tras "Mi equipo hoy", y 09 §3.5 la pone bajo Asistencia. Opciones:
    - (a, la que sigue 4f-1a) una sola entrada tras "Mi equipo hoy", para todos;
    - (b) para RH, dentro de Asistencia, junto a "Correcciones y disputas".
38. `PREGUNTA ABIERTA (PA-F2-004-38):` (4f-2) **¿Quién lee un paso que ya no espera?** 07 dice "Asignado, HR" y UX-052 muestra una solicitud ya resuelta, pero ninguno dice qué pasa con quien dejó de ser el asignado. Opciones:
    - (a, la que sigue 4f-2) la regla de la bandeja sobre la fila: su asignado de entonces y RH de su alcance de hoy. El jefe anterior de un paso reasignado o pasado a otro por un cambio de jefe lo sigue leyendo, con quién lo reasignó (`SUPUESTO` 114);
    - (b) como (a), pero un paso `Superseded` solo para RH: el jefe anterior recibe 404;
    - (c) solo los pasos pendientes: uno resuelto da 404, y la web dice "ya se resolvió o se canceló" sin nombre ni hora, como en 4f-1b.

    También falta decidir si el jefe que delegó lee el paso de su delegado (con 4c-2), y si un solicitante distinto del trabajador queda fuera, como en la decisión (A-1).

39. `PREGUNTA ABIERTA (PA-F2-004-39):` (para los tipos con contexto) **¿Qué cubre la etiqueta del detalle cuando el contexto cambia por su cuenta?** El saldo, el calendario o el acumulado de extra cambian sin que cambie el paso. Opciones:
    - (a, la que sigue 4f-2) solo la versión del paso, como en la bandeja: el cliente vuelve a leer sin `If-None-Match` cuando necesita el contexto al día;
    - (b) un hash débil del paso y de su contexto, como la etiqueta de una página de la bandeja;
    - (c) el contexto en una lectura aparte por tipo, con su propia etiqueta **[docs]**.
40. `PREGUNTA ABIERTA (PA-F2-004-40):` (para 4f-3) **¿El detalle dice si quien lee puede reasignar?** `allowedActions` es el de la bandeja (las tres decisiones), y 4f-3 ofrece "Reasignar" a RH (A-4). Opciones:
    - (a, la que sigue 4f-2) no: la web lo ofrece con `Approval.Reassign` de la sesión, y la API decide al reasignar;
    - (b) `allowedActions` suma `Reassign` cuando el alcance de `Approval.Reassign` de quien lee llega al trabajador **[docs]**.
41. `PREGUNTA ABIERTA (PA-F2-004-41):` (4g-2) **¿El alta conserva su borrador cuando la sesión vence?** 09 §2.5 pide un "Modal que conserva el borrador". 4f-1b guarda el comentario de un rechazo con `app/drafts.ts` (`SUPUESTO` 113), pero el alta lleva los ids y los nombres de dos personas. Opciones:
    - (a, la que sigue 4g-2) no guardarlo: la página ofrece volver a entrar, y el formulario se vuelve a llenar (`SUPUESTO` 123);
    - (b) guardarlo con `app/drafts.ts`, en `sessionStorage`, por persona y empresa, hasta 15 minutos, y llenar el formulario al volver.
42. `PREGUNTA ABIERTA (PA-F2-004-42):` (4f-3a-1) **¿El detalle dice quién canceló un paso?** UX-052 dice "Cancelada por el trabajador: solo lectura", pero `resolution` no da la causa: un paso se cancela porque el trabajador retiró o reemplazó su solicitud, o porque la cerró otra persona o el sistema. Opciones:
    - (a, la que sigue 4f-3a-1) no decirlo: "Esta solicitud se canceló el … y ya no espera una decisión" (`SUPUESTO` 127);
    - (b) que `resolution` traiga la causa de una cancelación y el detalle la diga **[docs]**.

    **Resuelta por el dueño (19-dic-2026):** opción (a). El detalle muestra la cancelación y su fecha sin atribuirla al trabajador cuando `resolution` no acredita al actor, y UX-052 se alinea; una atribución futura requerirá una causa explícita y autorizada en 07 (09 UX-052, 07 API-Approvals).
43. `PREGUNTA ABIERTA (PA-F2-004-43):` (para 4h, de la resolución del 19-dic-2026) **¿Cómo conviven la ruta de `PunchCorrection` y `Correction.employee_request_approver`?** Las dos dirían quién aprueba primero una corrección pedida por el trabajador (02 §5.3: "Jefe directo o RH (configurable)"; RN-161), y el dueño pidió evitar dos configuraciones independientes del mismo valor. Opciones: (a) la ruta lo guarda y la clave de política se retira con una migración de los valores de cada tenant; (b) la clave sigue siendo la única fuente de ese nivel y la ruta de `PunchCorrection` solo guarda su escalamiento; (c) la ruta guarda un nivel que remite a la clave. Elección conservadora mientras tanto: (b), que no cambia lo que 19h ya decide **[dueño]** **[docs]**.

    **Resolución del dueño (22-dic-2026):** opción (c). El nivel 1 de `PunchCorrection` remite a `Correction.employee_request_approver` con una referencia tipada (06: `PolicyReference`), y la clave sigue siendo la única fuente del valor (RN-161). La ruta define el escalamiento y no copia ni permite otra elección del primer aprobador. Se resuelve al abrir con el criterio de 19h, y la ruta congelada guarda la versión de la política y el resultado; un cambio posterior de la política no modifica el expediente. Se sustituye la excepción de `LevelsJson` vacío (03 RN-161, RN-200 y §12.3; 06 ENT-ApprovalRoute y ENT-ApprovalRouteSnapshot; 07 `/approval-routes`). **Pendiente de código (4h y 4i):** en `main`, `ApprovalRoute.FirstLevel` (19h) ya resuelve con ese criterio, pero `CorrectionPolicies` (`Organization.Contracts`) no da el `Id` de la `org.PolicyValue` aplicada y `ApproverKind` (4a) no conoce la referencia. 4h agrega la referencia y su validación, y 4i guarda la versión y el resultado al congelar.
44. `PREGUNTA ABIERTA (PA-F2-004-44):` (para 4h) **¿La siembra incluye los niveles opcionales de 02 §5.3?** "Jefe directo (+ RH opcional)" en justificaciones y vacaciones y "(+ 2.º nivel si supera un umbral)" en extra no dicen si el nivel opcional nace encendido ni, para la extra, con qué umbral. Elección conservadora: sembrar solo los niveles obligatorios y que el tenant agregue los opcionales con `/approval-routes` **[dueño]**.

    **Resolución del dueño (22-dic-2026):** se siembran solo los niveles obligatorios. El RH opcional y el 2.º nivel de extra quedan desactivados hasta una configuración explícita con umbral, unidad y vigencia validados; no hay umbral global. Se prueban el alta repetida y que las rutas personalizadas se conservan (06 ENT-ApprovalRoute y §9.3, 07 `/approval-routes`, 10 «Terminado cuando»). **Precisión del dueño (22-dic-2026, comentario de revisión 5025398334 del PR #497, sobre el MAJOR de la revisión automática):** un nivel se clasifica por su `SubjectKind` y por la ruta obligatoria de 02 §5.3, nunca solo por `level >= 2`. En `Leave`, jefe y RH son obligatorios e incondicionales, y la siembra pasa sin `when`. Los opcionales de esta resolución (RH en justificación y en vacaciones, 2.º nivel de extra) exigen activación explícita con umbral, unidad y vigencia válidos; si el catálogo del tipo no tiene un umbral aplicable, el nivel queda desactivado y se registra la limitación, sin inventar unidades ni habilitarlo siempre (06 ENT-ApprovalRoute, «Clase de nivel»; 07 `/approval-routes`; 10 «Terminado cuando»: la siembra de `Leave` y el rechazo del opcional incompleto). **Pendiente de código (4h):** `RouteThreshold` (4a) guarda el dato y el número; 4h valida que el dato sea del catálogo del tipo, con su unidad, valida la clase de cada nivel y, si un tipo con nivel opcional no tiene umbral aplicable en su catálogo, registra aquí la limitación. `SUPUESTO` (revisión del PR #497, comentario 5025781703): antes de la marca del corte de 19h a 4i (`ApprovalsV2CutoverCompletedAtUtc`, fila global de `plat.FeatureFlag`), 4h acepta activar un opcional y responde `appliesAfterCutover: true`, y 4i congela solo los obligatorios (06 ENT-ApprovalRoute, «Corte de 19h a 4i»).
45. `PREGUNTA ABIERTA (PA-F2-004-45):` (para 4j) **¿Qué calendario cuenta el plazo cuando quien espera no tiene expediente o es RH del alcance (un grupo)?** RN-203 habla del horario del aprobador "en su zona", y un usuario sin expediente o un grupo no tienen zona ni festivos propios. También falta decir si un descanso dentro del horario del aprobador cuenta como hora efectiva. Elección conservadora: el respaldo de `Approval.fallback_business_hours` en la zona por defecto del tenant (`plat.Tenant.DefaultTimeZone`), sin contar los festivos del art. 74 (`plat.StatutoryHoliday`), y los descansos no cuentan **[dueño]** **[docs]**.

    **Resolución del dueño (22-dic-2026):** una persona usa su horario efectivo y su zona IANA. RH del alcance como grupo, o un aprobador sin expediente, usa el respaldo S-18 en `Tenant.DefaultTimeZone`: L–V 09:00–18:00, sin los festivos aplicables y sin las pausas no computables declaradas explícitamente. No se descuenta una pausa inexistente ni se resta dos veces. Con el respaldo sin pausas ni festivos, 24 h laborables desde el viernes a las 17:00 vencen el miércoles a las 14:00. Los plazos naturales siguen donde RN-203 los prevé (03 RN-203, §12.3, S-18; 11 INV-14; 10 «Terminado cuando»: cambio de zona, festivo y pausa). `SUPUESTO:` las pausas del respaldo se declaran en `breaks` de `Approval.fallback_business_hours`, vacío por defecto. Qué festivos aplican a un grupo o a quien no tiene expediente lo resolvió después `PA-F2-004-49` (solo los nacionales). **Pendiente de código (4j):** el núcleo `ApprovalEscalations` (4a) ya recibe de quien llama la semana, los tramos y los festivos; 4j arma ese calendario con estas reglas.
46. `PREGUNTA ABIERTA (PA-F2-004-46):` (para 4i, de la revisión del PR de documentación de la resolución del 19-dic-2026) **¿Dónde queda la ruta que RN-205 vuelve a resolver en un sujeto del puerto?** `req.ApprovalRouteSnapshot` es append-only y guarda las personas resueltas, y `ApprovalRoutes.AfterManagerChange` devuelve una ruta nueva al cambiar el jefe. Elección conservadora (`SUPUESTO` en 06 `ENT-ApprovalRouteSnapshot`): una fila nueva con la misma `FlowInstanceId`, `Revision` + 1 y `Cause = 'ManagerChanged'`; la vigente es la de mayor `Revision`. La alternativa es que `RouteJson` no guarde personas y que estas vivan solo en `ApprovalStep` **[dueño]**.

    **Resolución del dueño (22-dic-2026):** confirma la elección conservadora. Cada reasignación de RN-205 agrega una fila append-only con la misma `FlowInstanceId`, `Revision` creciente, `Cause = 'ManagerChanged'` y la evidencia del cambio (06: `CauseMessageId`, `CauseEffectiveDate`). Es única por tenant, instancia y revisión, la actualización se serializa y el evento se deduplica. Solo se resuelven los niveles pendientes y los pasos resueltos se conservan; la revisión vigente es la mayor confirmada, y al decidir se revalidan el alcance y la revisión. Sigue separada de `req.Request` (03 RN-200 y RN-205, 06 ENT-ApprovalRouteSnapshot, 07 API-Approvals). **Pendiente de código (4i):** en `main`, `RerouteAfterManagerChangeCommand` (4d-1) reemplaza los pasos pendientes sin escribir ninguna fila de ruta congelada, porque la tabla aún no existe, y la decisión solo revisa el estado del paso (un paso `Superseded` ya responde 409 `RequestAlreadyResolved`). 4i crea la tabla, agrega la fila en la misma transacción y compara la revisión al decidir. `SUPUESTO` (revisión del PR #497, comentario 5025673440): durante las versiones mezcladas, un paso del puerto que una instancia de 19h crea entre la primera y la segunda corrida del relleno de 4i no tiene `FlowInstanceId` ni `RouteRevision`; se decide con la revalidación de RN-200 y RN-201 (asignación, alcance, delegación, conflicto de interés, `Pending`) sin comparar revisión. **Corregido (revisión 5025708361):** no es cierto que ningún `ManagerChangedV1` pueda haberlo reasignado: solo el consumidor nuevo de 4i espera al relleno, y el de 19h (`RerouteAfterManagerChangeHandler`, `ManagerChange.cs`) y la reasignación manual de 19h (`ReassignApproval.cs`) usan `PendingStepReplacement.SupersedeAsync`, que reemplaza cualquier paso `Pending` sin instancia ni fila de ruta congelada, también en un sujeto que ya tiene instancia. `SUPUESTO`: cada corrida del relleno cubre también esos pasos y agrega a la instancia la revisión siguiente con `Cause = 'BackfilledReassignment'` y `CauseMessageId` nulo. **Corregido (revisión 5025751783):** esa revisión no se arma con los pasos existentes (en un flujo abierto por 4i los niveles siguientes aún no tienen paso, porque `ApprovalChain.AfterDecision` abre cada nivel al decidir el anterior, y se perdería RH): copia completo el `RouteJson` de la revisión anterior (niveles futuros, escalamiento, referencia de `PunchCorrection` con la versión de la política, `ApprovalRouteId` y `RouteVersion`), solo cambia el aprobador del nivel reasignado, como una `ManagerChanged`, y se marca `"reconstructed": true` sin desactivar el escalamiento; solo la revisión 0 `Backfilled` de un flujo de 19h se arma con los pasos. Un paso sin instancia decidido antes de la corrida sigue con la ruta de la revisión mayor de la instancia del sujeto, si la tiene. **Corte de 19h a 4i (revisión 5025781703, `SUPUESTO`):** 19h siempre publica `ApprovalDecidedV1` con `Final: true` (`DecideApproval.cs`), así que mientras pueda correr una instancia de 19h, 4i congela las rutas solo con sus niveles obligatorios (`"optionalLevelsDeferred": true`) y no abre flujos de más de un nivel; `Leave`, la única ruta sembrada con dos niveles obligatorios, no abre flujos hasta la marca `ApprovalsV2CutoverCompletedAtUtc`, que el despliegue registra en `plat.FeatureFlag` (global) al parar la última instancia de 19h y terminar la última corrida del relleno. Después de la marca, los flujos nuevos llevan sus opcionales y los anteriores no ganan niveles. **Versión compatible de respaldo (resolución del dueño del 23-dic-2026, comentario 7973669882 del PR #497):** «Para resolver las dos observaciones de compatibilidad, mantener ADR-018 §4 y el RTO ≤ 15 min. No introducir una excepción de recuperación sin plazo. 19h exige DueAtUtc no nulo en ApprovalStep, bandeja y ARCO. Bloquear toda creación de NoticeOnly/MedicalLeave hasta que tanto la versión activa como la de reversión sean compatibles, también en los lectores y los workers. Preparar y probar una versión compatible de respaldo antes de activar la marca. Tras la activación, el swap inverso debe ir a esa versión compatible, nunca al binario 19h original que falla con nulos. Quitar la marca por sí solo no convierte los datos. Si el respaldo compatible no está listo, no activar. Documentar la secuencia y probar reversión con un NoticeOnly pendiente, bandeja, ARCO y RTO en staging. Mantener esto como requisito verificable de implementación, sin acreditar la prueba operativa en este PR documental.» Sustituye el *swap* prohibido a 19h, el retiro de la marca con flujos en pausa y la `PREGUNTA ABIERTA` PA-F2-004-51 que se habían propuesto en la revisión (comentarios 5025819513, 5025960999 y 5025961797). Secuencia: (1) desplegar 4i; (2) preparar y probar en staging la versión compatible de respaldo (varios niveles y `DueAtUtc` nulo en `ApprovalStep`, la bandeja, ARCO, los lectores y los Workers); (3) activar la marca; (4) solo entonces habilitar `NoticeOnly`, `MedicalLeave` y los flujos de varios niveles (05 §18, 06 ENT-ApprovalRoute y ENT-ApprovalStep, 07 API-Approvals, 10 «Terminado cuando»). **Pendiente de implementación (4i):** la versión de respaldo y la prueba de reversión en staging con un `NoticeOnly` pendiente, la bandeja, ARCO y RTO ≤ 15 min; este PR no las acredita. Esa revisión es reconstruida, no observada, y no se acredita como `ManagerChanged` (la evidencia son los pasos `Superseded` y nuevo y su auditoría). El relleno se repite hasta que no corre ninguna instancia de 19h y no queda ningún paso del puerto `Pending` sin instancia, y después se reprocesan los mensajes fallidos de `ManagerChangedV1` (06 ENT-ApprovalStep y ENT-ApprovalRouteSnapshot, 07 API-Approvals, 03 RN-205, 10 «Terminado cuando»).
47. `PREGUNTA ABIERTA (PA-F2-004-47):` (4f-3b-1) **¿La tarjeta de una corrección trae la zona de su jornada?** Trae las horas con su desfase, pero no la zona IANA (como `PA-022-10`). Sin ella, la web no sabe qué instante es una hora que se escribe, y lee el día del trabajador, que pide `Punch.View`. Opciones:
    - (a, la que sigue 4f-3b-1) leer el día del trabajador; quien no puede leerlo, o lee un día sin zona, no propone otra hora (`SUPUESTO` 136);
    - (b) la tarjeta de la bandeja y del detalle trae la zona de la jornada (`referenceTimeZone`) **[docs]**, y cualquiera que decida el paso propone una hora.
48. `PREGUNTA ABIERTA (PA-F2-004-48):` (4f-3b-1) **¿La respuesta de una aprobación trae el estado del sujeto y `deliveryDeferredUntil`?** 07 lo dice ("paso actualizado + estado del sujeto; aviso de entrega diferida si el trabajador está en desconexión", RN-150), pero la API devuelve solo el paso (`ApprovalDecisionView`, con `withChanges`). Opciones:
    - (a, la que sigue 4f-3b-1) no decirlo: el resultado dice que ahora la persona decide si acepta el valor (`SUPUESTO` 137);
    - (b) la API agrega el estado del sujeto y `deliveryDeferredUntil` cuando el trabajador está en desconexión, y la web dice cuándo le llega **[docs]**.
49. `PREGUNTA ABIERTA (PA-F2-004-49):` (para 4j, de la resolución del 22-dic-2026) **¿Qué festivos aplican al respaldo de RH del alcance como grupo, o de un aprobador sin expediente?** RN-048 dice que un festivo aplica a un trabajador si es nacional o coincide con su razón social o su centro vigente, y un grupo o un usuario sin expediente no tienen ninguno de los dos. Opciones: (a) solo los nacionales; (b) también los de la razón social o el centro del alcance de RH; (c) los del trabajador del sujeto. Elección conservadora mientras tanto: (a), que no alarga el plazo con un festivo que quizá no aplica **[dueño]**.

    **Resolución del dueño (22-dic-2026, comentario 7971775441 del PR #497), opción (a):** para RH del alcance como grupo o un aprobador sin expediente, el respaldo S-18 aplica únicamente los festivos nacionales, en `Tenant.DefaultTimeZone`, de lunes a viernes de 09:00 a 18:00, y solo descuenta las pausas no computables declaradas, sin doble descuento. El calendario es estable para el mismo grupo y no depende de la razón social ni del centro del solicitante. Una persona con expediente mantiene su horario, su zona y sus festivos según RN-048. Un calendario propio del grupo requeriría una regla explícita posterior (03 RN-203, §12.3 y S-18; 11 INV-14; 10 «Terminado cuando»: un festivo nacional detiene el cómputo, uno local del solicitante no lo altera y dos solicitantes de centros distintos reciben el mismo vencimiento para el mismo grupo y la misma hora de inicio). `SUPUESTO:` «nacionales» son las fechas de `plat.StatutoryHoliday` con `Scope = 'National'`; no cuentan las jornadas electorales locales (`State`) ni los calendarios de `sched.HolidayCalendar`, tampoco uno de alcance `Tenant`. **Pendiente de código (4j):** quien arma el calendario del respaldo de un grupo lee solo esas fechas, sin consultar el centro ni la razón social del sujeto.

50. `PREGUNTA ABIERTA (PA-F2-004-50):` (para 4h, de la revisión de `15b195a6` del PR #497, comentario 5025474643) **¿Qué pasa con un nivel que no es obligatorio (02 §5.3) ni opcional (PA-F2-004-44), y puede un tenant quitar o cambiar un nivel obligatorio?** RF-ADM-009 permite configurar niveles de jefe directo, jefe del jefe, RH del alcance y usuario específico por tipo y alcance, pero la resolución del 22-dic-2026 cierra los opcionales a los de PA-44 y prohíbe un «siempre» por omisión. Opciones: (a) conjunto cerrado: se rechaza todo nivel fuera de las dos clases, y los obligatorios no se quitan ni cambian de `assignee`; (b) tercera clase «adicional», que sigue la regla de los opcionales (activación explícita con `when`, unidad y vigencia); (c) un nivel adicional sin `when` se acepta. `SUPUESTO:` conservador hasta la respuesta: (a), en 06 ENT-ApprovalRoute («Fuera de las dos clases») y en la validación de 4h.

    **Resolución del dueño (22-dic-2026, comentario 7972567771 del PR #497), opción (a):** «Para esta entrega documental mantendría la opción (a) como límite de validación de las clases ya especificadas. Rechazar niveles sin regla y la eliminación o sustitución de los obligatorios. Respetar la referencia de PunchCorrection, las opciones explícitas de PA-44 y las reglas de resolución, delegación y reasignación A-1…A-4. El escalamiento de RN-203 tampoco añade un nivel de aprobación. Hay una salvedad importante para 4h. 02 §5.3 describe valores por defecto configurables, y RF-ADM-009 y RN-200 contemplan ManagerOfManager y SpecificUser. Documentar en qué rutas se pueden usar o dejar registrada la brecha de configuración antes de implementar 4h. No dar por cumplido RF-ADM-009 solo por sembrar los valores predeterminados. En MedicalLeave, mantener el aviso a RH de 02 §5.3 sin inventar un plazo de escalamiento ausente de RN-203. Distinguir explícitamente en el contrato entre aviso sin escalamiento y escalamiento con ventana positiva.» Cómo queda (03 RN-203; 06 ENT-ApprovalRoute, ENT-ApprovalStep y §9.3; 07 `/approval-routes`; 10 BLK-F2-004, siembra y «Terminado cuando»):
    - **Conjunto cerrado:** el `SUPUESTO` conservador pasa a regla; un nivel fuera de las dos clases, o una versión que quita, sustituye o cambia de `assignee` un obligatorio, responde `400 ValidationFailed`. A-1…A-4 actúan sobre los pasos de una ruta válida, y el escalamiento de RN-203 notifica sin agregar un nivel.
    - **Dónde caben `ManagerOfManager` y `SpecificUser` como nivel:** solo en el 2.º nivel opcional de `Overtime` y `OvertimeRatification`, cuyo `assignee` no fijan 02 §5.3 ni PA-44 (`SUPUESTO:` `ManagerOfManager`, `HrOfScope` o `SpecificUser`, con su `when`). El RH opcional de justificación y vacaciones es siempre `HrOfScope`, y `ManagerOfManager` es además destino de escalamiento, que no es un nivel. **Brecha de configuración registrada:** un nivel adicional con esos `assignee` en otra ruta no es configurable en esta entrega, así que la siembra **no acredita RF-ADM-009**; nada se registra en `tools/gates/implemented-rf.txt` por ella.
    - **`MedicalLeave`:** se siembra con RH del alcance como único nivel (validación documental) y `EscalationJson` `{"mode":"NoticeOnly","notify":"HrOfScope"}`, sin `window`: conserva el aviso a RH de 02 §5.3, sin plazo ni escalamiento, y su paso no vence (`DueAtUtc` nulo). Los demás tipos llevan `"mode":"Escalation"` con `window` > 0. `NoticeOnly` en un tipo con fila en RN-203 se rechaza.

    **Pendiente de código (4h):** `ApprovalRoute` y su validación (4a) no conocen `mode`; 4h lo agrega con la siembra de los doce `SubjectKind`, el rechazo de `NoticeOnly` fuera de `MedicalLeave` y de una ventana nula, cero o negativa, y `DueAtUtc` nula para el paso `NoticeOnly`: en `main` ya existe no nula (`Persistence/ApprovalStep.cs`, migración `20261207165004_ApprovalSteps`), así que 4h la relaja con `ALTER COLUMN … NULL`; el mismo PR de código hace `dueAt` anulable en `openapi/v1.json` (raíz del repositorio) en los tres esquemas de aprobaciones que hoy lo exigen y regenera los clientes, con `dueToday` sin los nulos y los nulos al final de la bandeja (07 API-Approvals; `SUPUESTO`, revisión 5025860833). Las solicitudes de incapacidad llegan con BLK-F2-010.

52. `PREGUNTA ABIERTA (PA-F2-004-52):` (de 4h-1; el número 51 se usó en la revisión del PR #497 y se retiró) **¿Qué dato del sujeto activa el RH opcional de una justificación, y en qué unidad se mide el 2.º nivel de extra?** PA-F2-004-44 nombra el RH opcional de `Justification`, pero su sujeto (BLK-F2-005) no define todavía un dato numérico, y 06 pide que, sin un dato aplicable, el nivel quede desactivado y se registre la limitación. Para la extra, 4h-1 eligió `minutes`. Opciones:
    - (a, la que sigue 4h-1) `Justification` sin catálogo (su opcional no se activa) y `minutes` para la extra (`SUPUESTO` 141);
    - (b) `days` (días de falta justificados) o `minutes` (minutos de retardo) en `Justification`, cuando BLK-F2-005 los defina **[docs]**;
    - (c) `hours` para la extra **[docs]**.

53. `PREGUNTA ABIERTA (PA-F2-004-53):` (de 4h-2a) **¿RH y auditoría leen `/approval-routes`?** 07 da la fila a "ADM" y 4h-2a la sigue (`SUPUESTO` 151). Opciones: (a) solo ADM, y RH ve el efecto con `approval-preview` (4h-2b); (b) `GET` con `Policy.View` (RH, AUD, SUP) y la escritura solo ADM, como `/policies`. Recomendación: (b), si el dueño quiere que RH revise la configuración sin pedírsela al administrador; cambiaría la fila de 07 y la matriz.

    **Resolución del dueño (25-dic-2026, comentario 8073872175 del PR #534), opción (a):** se conserva `GET`, `POST` y `PUT /approval-routes` solo para ADM con `Policy.Configure`, como dice la fila de 07. La lista devuelve la historia completa, los niveles por razón social o grupo y el `userId` de los `SpecificUser`, así que el permiso no se pasa a RH, AUD ni SUP sin definir su alcance y su proyección. RH ve el efecto en `approval-preview` (4h-2b), solo para trabajadores que puede consultar, y auditoría usa la ruta congelada y los cambios con sus permisos actuales. Si después se autoriza más lectura, va en un `GET` aparte con permiso y alcance explícitos, que filtre series y datos identificadores; se actualizan la matriz, 07, los fixtures, la UI (sin acciones de escritura) y las pruebas de RH, AUD y SUP, ids cruzados, filtros, cursores e historia. Nunca se reutiliza `Policy.View` en silencio: denegación por defecto y `Policy.Configure` para toda escritura. No es una decisión nueva de privacidad.
54. `PREGUNTA ABIERTA (PA-F2-004-54):` (de 4h-2a) **¿Desde qué día puede empezar una versión?** 4h-2a exige mañana en toda zona de México (`SUPUESTO` 149). Opciones: (a) así; (b) mañana en la zona del tenant, cuando Requests la lea; (c) permitir hoy para los flujos que se abran después. Recomendación: (a), que nunca cambia la ruta de un flujo ya abierto ni depende de la zona.

    **Resolución del dueño (25-dic-2026, comentario 8073872175 del PR #534):** (a) para 4h-2a; (b) como objetivo cuando 4h-2b lea la zona IANA del tenant. 06 ENT-ApprovalRoute «Versiones y vigencias» fija la vigencia en la zona del tenant. Con el contrato de Platform: `firstDay = fecha(now en Tenant.DefaultTimeZone) + 1 día`, calculado al escribir dentro del candado de la serie con el reloj del servidor; la misma zona para `approval-preview` y para la resolución efectiva. Nunca UTC, la zona del servidor, la del centro ni la del cliente. Si la zona falta o no es válida, la versión nueva falla cerrada (mientras no exista el contrato, se queda el límite más estricto de hoy). Nunca hoy ni retroactivo: (c) metería una transición dentro del día que `[desde, hasta)` no representa. Los flujos abiertos conservan su ruta congelada aunque cambien la política, la zona o el jefe; nunca se mueve `ValidFrom` ni se versiona hacia atrás. Pruebas de 4h-2b: UTC en otro día local, centros y tenant en zonas distintas, medianoche y cambio de horario, antes y después del límite, primer día estricto, traslape, versión programada aún no vigente, `approval-preview` y apertura al cruzar medianoche, ruta congelada intacta, zona ausente y dos `PUT` concurrentes; nunca acortar una vigencia que ya estuvo efectiva. Si 4h-2b no incorpora el contrato de zona, se conserva (a) explícitamente y no se acredita como zona del tenant.

    **Aplicada en 4h-2b-1** (§13): (b) con el contrato `ITenantTimeZones` de `Platform.Contracts`; el escritor y `approval-preview` usan la misma zona, y una zona ausente o inválida falla cerrada (`SUPUESTO` 158 y 159). La resolución efectiva al abrir un flujo, la ruta congelada intacta y la apertura al cruzar medianoche quedan para 4i.
55. `PREGUNTA ABIERTA (PA-F2-004-55):` (de 4h-2b-1) **¿Con qué permiso se lee `approval-preview`?** 07 da la operación a "HR, ADM" sin nombrar el permiso. 4h-2b-1 usa `Approval.Reassign` (`SUPUESTO` 160). Opciones: (a) así: los mismos roles y alcance, sin cambiar la matriz; (b) un permiso de lectura nuevo (p. ej. `Approval.Preview`, HR O y ADM A) en la fila API-Approvals, que separa leer de reasignar y cambia `PermissionMatrix`, 07 §2.3 y la sincronización de `plat.RolePermission`. Recomendación: (a) para el MVP; (b) si el dueño quiere dar el preview a alguien que no reasigna.

    **Resuelta por el dueño (25-dic-2026): (a).** Se queda `Approval.Reassign` con su alcance y el 404 antes de resolver o revelar nombres de otro tenant o fuera de alcance; `Approval.Preview` solo cuando un actor necesite el preview sin reasignar. Aplicada en 4h-2b-1 sin cambio de código, de roles ni de la matriz (`SUPUESTO` 160).
56. `PREGUNTA ABIERTA (PA-F2-004-56):` (de 4h-2b-1) **¿Cómo muestra el preview un nivel condicional?** 07 solo recibe `subjectKind`. Opciones: (a) con su umbral, resuelto como si aplicara (`SUPUESTO` 162); (b) recibir los datos del sujeto (`days`, `minutes`) y omitir los niveles cuyo umbral no se cumple, como RN-204 al congelar, lo que cambia la firma de 07. Recomendación: (a); (b) si el simulador de 4k lo pide.

    **Resuelta por el dueño (25-dic-2026): (a).** Entrada: trabajador y `subjectKind`; umbrales visibles y niveles condicionales resueltos como si aplicaran, con la respuesta explícita como vista potencial. Aplicada en 4h-2b-1: `potential`, `assumptions` y `assumedToApply` (`SUPUESTO` 162 y 163).
57. `PREGUNTA ABIERTA (PA-F2-004-57):` (de 4h-2b-1) **¿Con qué respuesta falla cerrada una escritura o un preview sin zona válida del tenant?** Hoy es un 500 sin efecto (`SUPUESTO` 158). Opciones: (a) así: es un dato dañado (la columna tiene `DEFAULT` y el alta la valida) que debe verse como un error del servidor; (b) un 409 o 503 con un código nuevo de 07 §1.3 (p. ej. `TenantTimeZoneUnavailable`). Recomendación: (a).

    **Resuelta por el dueño (25-dic-2026): (a).** 500 `InternalError` sin efectos ni código público nuevo, con una señal operativa propia y acotada, sin la zona ni datos personales; 404 para un trabajador no visible aunque la zona sea inválida. Aplicada en 4h-2b-1: `EventId` 1911 en `TenantCalendar` (`SUPUESTO` 158).

58. `PREGUNTA ABIERTA (PA-F2-004-58):` (de 4h-2b-2) **¿Cómo se siembran las rutas al dar de alta un tenant?** 06 §9.3 las pone en `TenantProvisioningService`, "en el alcance del tenant nuevo", que no existe: `CreateTenantHandler` escribe `plat.Tenant` sin tenant en el alcance, y el outbox no admite un mensaje sin tenant. Opciones: (a) solo el job de cada hora de 4h-2b-2 (el tenant nuevo tiene sus rutas dentro de la hora, desde su fecha de alta, así que ninguna versión aplica distinto); (b) un paso de aprovisionamiento en el alcance del tenant nuevo, en la misma transacción del alta, que escriba un evento `TenantCreatedV1` (solo el id) en el outbox, y un consumidor en Requests que llame a la misma siembra; el job queda como conciliación (4h-2b-3); (c) que Platform llame a un contrato de siembra de Requests, lo que la regla 6 de 05 §3.4 prohíbe. Recomendación: (b), que sirve también a los tipos de ausencia, los valores de política y la cabeza de la cadena de auditoría de 06 §9.3; (a) mientras tanto.

    **Resuelta por el dueño (26-dic-2026): (b)** (comentario 8080231414 de #538), con el job de cada hora como respaldo; no (c), por 05 §3.4 regla 6. Se implementa en 4h-2b-3 (§1) con estos requisitos (la parte durable, en 4h-2b-3a: §13 "El alta de un tenant" y `SUPUESTO` 171 a 177; la compuerta, `OpenApprovalV1` pendiente, la versión con `ValidFrom` futuro y la recurrencia que alerta, en 4h-2b-3b: §13 "Las rutas listas", `SUPUESTO` 178 a 182 y `PA-F2-004-59`; `OpenApprovalV1` pendiente con su fecha original queda como obligación de 4i, `SUPUESTO` 178):
    - Un evento durable `TenantCreatedV1` (o de aprovisionamiento inequívoco, versionado, solo ids y metadatos), emitido en la transacción del paso persistido de aprovisionamiento en el alcance del tenant nuevo; sin forzar un `IOutbox` sin tenant ni cambiar arbitrariamente el tenant de la unidad de trabajo de `CreateTenantHandler`.
    - La transición entre el alta global y ese paso es recuperable: registro durable de tareas o estado de aprovisionamiento pendiente y retoma idempotente si el proceso cae entre ambos; no un *enqueue* *best effort* después del *commit*.
    - El consumidor en Requests abre el `TenantScope` de la envoltura (verifica cualquier id del payload), trabaja con su propio contexto y confirma Inbox y siembra en la misma transacción. Duplicados con otro id de evento y la concurrencia con el job o el administrador siguen seguros por identidad de negocio e índices, además del Inbox.
    - `ApprovalRouteCatalog.SeedDefaultsAsync` sigue insert-only: fecha de alta en la zona válida, omite cualquier serie existente y preserva versiones y ajustes.
    - La disponibilidad es distinta del envío: el *commit* del outbox acredita que se pidió sembrar, no que las rutas estén listas, y el job de cada hora no garantiza un máximo de una hora. Antes de 4i, una compuerta de *readiness* verificable para las operaciones que dependen de rutas, hasta que la siembra termine y haya cobertura efectiva de los tipos obligatorios; o, si se decide *readiness* eventual, un resultado recuperable "aprovisionamiento pendiente" documentado en 06/07 con su mecanismo de retoma, sin abrir ni congelar un expediente con una ruta inventada ni dejar una solicitud atrapada.
    - Un `OpenApprovalV1` pendiente usa su fecha original de creación en la zona del tenant, no la del consumidor.
    - `GET approval-preview` nunca siembra ni presenta un tenant no listo como configuración completa.
    - Impedir que antes de sembrar se cree una versión 1 de alcance `Tenant` con `ValidFrom` futuro (el catálogo omitiría el tipo y quedaría un hueco de vigencia que el reintento no repara); un hueco ya existente se detecta, se alerta y se remedia explícitamente, sin reescribir historia ni elegir por conveniencia una ruta menos específica.
    - `seed-approval-routes` se queda como conciliación de tenants existentes, fallos y reactivaciones, no como el único camino del alta.
    - Validar: *rollback* sin evento; caída tras el alta global antes de aprovisionar; caída tras el *commit* del outbox antes de la entrega; duplicado y dos consumidores; carrera evento, job y administrador; tenant cruzado; suspendido y reactivado; zona inválida; alta cerca de medianoche; tipo ya configurado y hueco futuro; ninguna operación parcial antes de *readiness*; la recurrencia se registra o alerta y recupera su registro cuando falla; solo se encolan tenants en operación (MINOR 5057863254, atendido en 4h-2b-2).
    - No se acredita RF-ADM-009 en ese corte.

    La misma resolución trae la compuerta de despliegue de 4i para `DueAtUtc` nulo, separada de esta (§1, 4i).
59. `PREGUNTA ABIERTA (PA-F2-004-59):` (de 4h-2b-3b) **¿Cómo se remedia un hueco de vigencia que ya existe?** Un tipo cuya primera versión de alcance `Tenant` empieza después de la fecha de alta (una versión 1 escrita por la API de 4h-2a antes de que el job sembrara) deja sin ruta los días entre ambas fechas; la siembra insert-only no lo repara y desde 4h-2b-3b el job lo avisa (1916). La resolución de `PA-F2-004-58` pide remediarlo explícitamente, sin reescribir historia ni elegir una ruta menos específica, pero no dice cómo. Opciones: (a) un procedimiento de operaciones, aprobado caso por caso, que inserte para ese tipo una versión de alcance `Tenant` que cubra exactamente `[fecha de alta, inicio de la primera)` con la ruta por defecto, sin tocar las existentes (pide un número de versión que no choque con la 1, o una regla de versión que lo admita: un cambio de 06); (b) dejar el hueco y que 4i trate los sujetos con fecha en él como "aprovisionamiento pendiente" hasta que RH los resuelva de otro modo; (c) no hacer nada antes de 4i y decidir con los datos de la detección. Recomendación: correr la detección en cada ambiente antes de desplegar 4i (la alerta de 1916); si no hay huecos, la pregunta se cierra sin cambios; si los hay, (a) con un PR de documentación para 06.

    **Resuelta (26-dic-2026): (c), con (b) como contención** (comentario 8085909962 de #540, recomendación técnica del asistente autorizado por Eduardo, revisado `c923953e` sobre `29136e01`). No se diseña ahora una inserción retroactiva genérica ni se cambia la numeración de versiones: no está demostrado que el problema exista en datos reales. 06 ENT-ApprovalRoute («Rutas iniciales», «Versiones y vigencias») exige la versión 1 desde el alta, intervalos semiabiertos, versiones 1, 2, … y no reescribir una versión; RN-200/204 congelan la ruta de la fecha original de creación, y una versión 1 futura no prueba qué regla regía antes. 4h-2b-3b se queda con la detección sin reparación. Para 4i:
    - **Antes de habilitar 4i**, un inventario de **solo lectura** por ambiente, por tenant en su alcance (incluidos los suspendidos, antes de reactivarlos), con la fecha de alta en una zona válida y los doce tipos: ausencia total (sembrable), hueco inicial `[alta, primer ValidFrom)`, huecos o traslapes entre versiones, falta de cobertura actual o futura (intervalos, no solo conteos), textos canónicos y cualquier fecha de creación de un flujo pendiente que caiga fuera de cobertura. Se registra el resultado vacío o las cantidades y la evidencia del control; el detalle para diagnosticar casos reales queda en una vista o runbook operativo autorizado, nunca en 1916 (sin identificadores ni datos de trabajadores).
    - **Sin casos:** `PA-F2-004-59` se cierra sin migración. Con datos solo sintéticos y desechables se corrige el fixture o el entorno de pruebas; no se limpian datos reales ni se supone que todos los ambientes son desechables.
    - **Con un caso real:** se documenta tenant, serie e intervalo, y si hay aperturas, decisiones, snapshots, mensajes pendientes, configuraciones o evidencias, o un corte, que impidan una corrección inocua. Mientras tanto (contención), 4i deja el sujeto en "aprovisionamiento pendiente" con su fecha original: sin abrir un paso, sin congelar una ruta sustitutiva, sin cambiar la fecha ni ocultar que un hueco persistente no se resuelve reintentando. Distingue la espera transitoria del error de configuración persistente, con reintentos acotados, alerta a operación y una retoma explícita e idempotente; no marca una entrega como procesada sin guardar de forma durable su continuación. No acredita cobertura por una ruta de `Employer` o `PolicyGroup` ni por el evento de alta, y no bloquea fechas ya cubiertas por un hueco puramente histórico, salvo que la compuerta de despliegue no se haya satisfecho.
    - **Reparación histórica**, solo si hace falta: excepción separada, revisada y autorizada caso por caso, con una propuesta a 06/RN-200 antes de ejecutarla; identidad y versiones preservadas (sin renumerar, borrar ni modificar `ValidFrom`, snapshots ni decisiones), intervalo exacto sin traslape, fundamento verificable de la regla insertada (no los defaults de hoy por conveniencia), actor, motivo y bitácora, simulación, transacción serializada con la serie, CAS y pruebas (replay, fallo y *rollback*, concurrencia, otras series y tenants intactos, fronteras y decisiones pendientes). Esta resolución no aprueba modificar datos reales.
    - **Compromiso de 4i:** la evidencia del inventario y la resolución de los casos que bloquearían la apertura, además de la compuerta de `DueAtUtc` anulable de 06 «Corte de 19h a 4i». Solo un hueco real que exija una decisión histórica o irreversible vuelve al dueño.

60. `PREGUNTA ABIERTA (PA-F2-004-60):` (4f-3b-2) **¿A quién elige RH al reasignar desde la web?** 4d-2 admite RH del alcance o un usuario cuyo `Approval.Decide` llegue al trabajador (`SUPUESTO` 92), pero la web no tiene cómo buscar a esas personas: `GET /users` es solo de ADM y no dice quién llega al trabajador, y `GET /employees` da expedientes, no usuarios. Opciones:
    - (a, la que sigue 4f-3b-2) desde la web, solo RH del alcance; un usuario nombrado sigue siendo posible por la API (`SUPUESTO` 184);
    - (b) una lectura nueva en API-Approvals de las personas que pueden decidir un paso (o los pasos de un trabajador), con su alcance revisado como en la reasignación **[docs]**, y la web la ofrece a RH y ADM;
    - (c) `GET /users` para ADM, con el 409 de la API cuando la persona no llega al trabajador.
61. `PREGUNTA ABIERTA (PA-F2-004-61):` (4f-3b-2) **¿Qué es el "filtro de alcance" de RH en la bandeja?** 09 UX-051 y §3.5 lo nombran sin decir por qué filtra, y la bandeja no trae el centro ni la unidad del trabajador ni acepta un filtro. Opciones:
    - (a, la que sigue 4f-3b-2) por el centro al que está adscrita hoy cada persona, con `GET /work-sites` y `GET /employees?workSiteId=…`, en el navegador (`SUPUESTO` 183);
    - (b) un parámetro `workSiteId` (o de unidad) en `GET /approvals/inbox`, o el centro en cada elemento **[docs]**, para no leer las personas del centro;
    - (c) "Asignadas a mí" contra "Todo mi alcance", que pide que la bandeja diga a quién espera cada paso **[docs]**.

    **Resolución técnica recomendada (asistente autorizado por Eduardo, comentario 8091189455 de #543, sobre `61dea001`):** `PA-F2-004-60`, (a): desde la web solo `HrOfScope` en este corte; la API conserva `SpecificUser`, sin `GET /users` ni `GET /employees` como lista de aprobadores. Si luego se elige persona, (b): un endpoint estrecho por `stepId` con `Approval.Reassign`, el paso pendiente y el trabajador visible, candidatos con `Approval.Decide` vigente en su alcance, sin el propio ni conflictos de RN-201, solo id y nombre, y el POST revalida; nunca de otro tenant. `PA-F2-004-61`, (a): filtro local por el centro actual, etiquetado "Centro actual del trabajador"; el conjunto se usa solo completo; sin cero ni totales mientras se lee; ante un error, el filtro se queda sin tarjetas hasta reintentar o elegir "Todo mi alcance"; los cambios de centro, permisos, sesión o tenant invalidan el conjunto; sin pedir `Organization.Manage` de más. (b) en servidor si el costo o la escala lo piden, sin truncar ni ampliar datos. Aplicado en 4f-3b-2 (`SUPUESTO` 183 y 184, §12); se formalizan en 09 y 07 (§17); no se acreditan RF ni se implementa API nueva.

62. `PREGUNTA ABIERTA (PA-F2-004-62):` (4i-1) **¿Basta el reintento del outbox como contención de "aprovisionamiento pendiente"?** La resolución de `PA-F2-004-59` pide reintentos acotados, alerta a operación y una retoma explícita e idempotente, sin marcar la entrega procesada sin su continuación. 4i-1 lo cumple con el outbox (`SUPUESTO` 191): 10 intentos en unos 8,5 minutos (511 s de esperas más el sondeo), *poison* con la alerta 4102 y la retoma devolviéndole intentos. Opciones:
    - (a, la que sigue 4i-1) el outbox y un *runbook* de retoma; con el inventario sin casos, no debería pasar en operación;
    - (b) una fila durable de apertura pendiente en `req` (tenant, sujeto, fecha original, intentos, causa), escrita con el Inbox en la misma transacción, y un job por tenant que la reintenta y alerta: no depende de los ~8,5 minutos del outbox ni de operar el outbox **[docs]** (06, tabla nueva);
    - (c) una espera más larga para este mensaje en el despachador.
    Recomendación: (a) mientras el interruptor siga apagado; (b) si el inventario encuentra un caso real.
63. `PREGUNTA ABIERTA (PA-F2-004-63):` (4i-1) **¿La *readiness* que detiene la apertura es la de los doce tipos o la del tipo del sujeto?** El contrato de 4h-2b-3b (`SUPUESTO` 178) es la cobertura de los doce, así que una corrección espera aunque solo falte, por ejemplo, la ruta de vacaciones. (a, la que sigue 4i-1) los doce, como el contrato: un tenant listo es uno sembrado entero; (b) solo el tipo del sujeto, que abre antes pero acepta un tenant a medio sembrar.

## 16. Trazabilidad por parte

| Parte | RF y CA | RN, A, D | Entidades y API | Pruebas |
|---|---|---|---|---|
| 4a | — (sin API ni efecto: RF-INC-012, RF-ADM-009 y RF-ADM-010 se acreditan en 4n) | RN-200, RN-201 (1)–(4), RN-202, RN-203, RN-204, RN-205, RN-206; A-1…A-4; D14, D38; RN-161 (paridad con 19h); CP-08 y CP-35 en su parte pura | — (la forma de `LevelsJson`, `EscalationJson`, `ENT-ApprovalDelegation`, `ENT-ApprovalEscalation` y los estados de `ENT-ApprovalStep`) | `ApprovalRoutesTests`, `ApprovalDelegationsTests`, `ApprovalEscalationsTests`, `ApprovalChainTests` (68, §2) |
| 4b | — (sin API: RF-ADM-010 se acredita en 4n) | RN-202, RN-203 (su registro); A-3; D14 (un escalamiento nunca decide y no se cambia); D56 (inventario); SEC-002 (RLS); SEC-005 (append-only) | 06 ENT-ApprovalDelegation, ENT-ApprovalEscalation, la llave alterna de ENT-ApprovalStep; 06 §5.1 y §5.2; la forma de `SubjectKindsJson` | `SubjectKindsJsonTests` (27), `ApprovalDelegationSchemaTests` (4), `ApprovalEscalationSchemaTests` (4), `PersonalDataInventoryTests` (§3) |
| 4d-1 | — (el cambio de jefe de RF-ADM-009 ya existe; aquí solo publica) | RN-205, RN-200, RN-201, A-2, A-4, D14, D38; CP-35 (b) con el paso de un nivel; `PA-F2-004-9` | 07 §5.2 `ManagerChangedV1`; `ENT-ApprovalStep` (`Superseded`); 06 ENT-AuditEntry (`ApprovalStepReassigned`) | `PendingStepRoutesTests` (12), `ApprovalManagerChangeTests` (2), `StructureEndpointsTests` (1), `WorkerIntegrationEventsTests` (1) (§4) |
| 4c-1 | — (RF-ADM-010 se acredita en 4n: aquí no hay avisos ni se aplica la delegación) | RN-202 (alta, traslape y fin); D56 (la API escribe la tabla cuyos handlers son de 33i-1e-3); SEC-002, SEC-003, SEC-028, SEC-029; los cuatro MINOR de #472 | 07 API-Approvals `GET` y `POST /approval-delegations`, `POST /approval-delegations/{id}/end`; 06 ENT-ApprovalDelegation; 06 ENT-AuditEntry (`ApprovalDelegationCreated`, `ApprovalDelegationEnded`) | `ApprovalDelegationRulesTests` (7), `ApprovalDelegationEndpointsTests` (5), `SubjectKindsJsonTests` (30), `ApprovalDelegationSchemaTests` y `ApprovalEscalationSchemaTests` (+3 casos), `Tst050Tests` (§5) |
| 4e-1 | — (sin API: RF-INC-012 se acredita en 4n) | RN-182, RN-183, RN-184, RN-185, RN-186, RN-108, RN-111 y RN-122 (sus filas y con qué estado nace cada tipo); RN-201 (conflicto en la máquina); RN-204 (niveles); D14 (el sistema solo vence, también en la base); D56 (inventario); SEC-002 (RLS); SEC-005 (append-only) | 06 ENT-Request, ENT-RequestEvent; 06 §1.4, §5.1 y §5.2; los códigos de 07 §1.3 | `RequestMachineTests` (13), `RequestChecksTests` (3), `RequestSchemaTests` (5), `PersonalDataInventoryTests` (§6) |
| 4e-2a | — (RF-INC-012 se acredita en 4n: sus CA son de la bandeja y de la cancelación) | SEC-002 (RLS), SEC-003 (404 con ids de otro tenant), SEC-028 (alcance de `Request.View`; 404 fuera de él, 07 §2.3), SEC-029 (TST-050); 07 §1.5 (cursor y filtros), §1.6 (`ETag`) y §1.7 (`read`); el MINOR de #477: RN-185 y D14 en `CK_RequestEvent_Level` y `_DelegatedFrom` | 07 API-Requests `GET /me/requests`, `GET /requests`, `GET /requests/{requestId}`; 06 ENT-Request y ENT-RequestEvent (lectura) | `RequestListsTests` (4), `RequestEndpointsTests` (2), `RequestChecksTests` (+1), `RequestSchemaTests` (+2 casos), `Tst050Tests` (3 operaciones nuevas) (§7) |
| 4e-2b | — (RF-INC-012 se acredita en 4n: falta el aviso al aprobador de su CA2, `SUPUESTO` 84) | RN-182, RN-183, RN-184 y RN-185 (quién cancela y revoca, y cuándo), RN-108 (la base no cancela una vacación ni una licencia aprobadas), RN-201 (RH no revoca la suya), D14 (ninguna transición del sistema); D56 (escribe `req.RequestEvent` después de #478; `reasonCode` en el acceso, PRV-018); SEC-002, SEC-003, SEC-028 (404 fuera del alcance del permiso), SEC-029 (TST-050); 07 §1.3, §1.4 (`Idempotency-Key`) y §1.6 (`If-Match`); `PA-F2-004-25` y `PA-F2-004-26` | 07 API-Requests `POST /requests/{requestId}/cancel` y `POST /requests/{requestId}/revoke`; 07 §2.3 (`Request.Cancel`, `Request.Revoke`); 06 ENT-Request (proyección), ENT-RequestEvent (`Cancelled`, `Revoked`), ENT-AuditEntry (`RequestCancelled`, `RequestRevoked`) | `RequestWithdrawalsTests` (9), `RequestAccessTests` (+1 y +6 casos), `PermissionMatrixTranscriptionTests` (+2 casos), `RequestEndpointsTests` (+2), `ArcoAccessExportTests` (lista de campos), `Tst050Tests` (2 operaciones nuevas) (§8) |
| 4d-2 | — (RF-INC-012 se acredita en 4n: la reasignación en la web es de 4f y el aviso de 4i) | A-4 y RN-205 (reasignación manual por RH o ADM), RN-201 (ni quien reasigna ni el destino en conflicto), RN-203 (la primera decisión gana sobre una reasignación concurrente), D14 (reasignar nunca decide); SEC-002, SEC-003, SEC-028 (404 fuera del alcance de `Approval.Reassign`), SEC-029 (TST-050); 07 §1.3, §1.4 (`Idempotency-Key`) y §1.6 (`If-Match` opcional); `PA-F2-004-9`, `PA-F2-004-15` (b) y `PA-F2-004-30` | 07 API-Approvals `POST /approvals/{stepId}/reassign`, `GET /approvals/inbox` y la decisión (el paso de un `SpecificUser`); 07 §2.3 (`Approval.Reassign`, sin cambios en la matriz); 06 ENT-ApprovalStep (`Superseded`, `SpecificUser`), ENT-AuditEntry (`ApprovalStepReassigned` con la causa `Reassign` y el motivo en `Reason`) | `ApprovalReassignmentsTests` (11), `ApprovalReassignTests` (4), `Tst050Tests` (1 operación nueva) (§9) |
| 4g-1 | — (RF-ADM-010 se acredita en 4n: faltan el alta en la web, de 4g-2, y la aplicación de la delegación con su aviso, de 4c-2) | RN-202 (ver y terminar una delegación); SEC-028 (la API decide el alcance; la interfaz no es la barrera); 07 §1.4 (`Idempotency-Key`), §1.5 (cursor) y §1.6 (`If-Match`); 09 §2.5 (confirmación, sesión vencida y código de soporte) y §8.5; WCAG 2.4.3 y 4.1.3; `PA-F2-004-16`, `PA-F2-004-31` y `PA-F2-004-33` | UX-094 (pestaña "Delegaciones"); 07 API-Approvals `GET /approval-delegations` y `POST /approval-delegations/{id}/end`, sin cambios; de 4d-2, RN-203 (la decisión gana a una reasignación en curso, `SUPUESTO` 95) | `Delegations.test.tsx` (17) y `ApprovalReassignTests` (1 nueva) (§10) |
| 4f-1a | — (RF-INC-012 se acredita en 4n: faltan la decisión desde la web, de 4f-1b, el detalle, de 4f-2 y 4f-3, el aviso al aprobador, el lote de 4l y la bandeja móvil de 4m) | RN-200 (lo que ve cada quien lo dice la API), RN-203 (el vencimiento y el escalamiento de cada paso); D50 (la hora propuesta, siempre estimada); SEC-028 (la interfaz no es la barrera); 07 §1.5 (cursor); 09 §2.4 (`ApprovalCard`), §2.5 (estados vacío, de error y de sesión vencida), §8.2 y §8.10; WCAG 2.4.3 y 4.1.2; `PA-F2-004-34` a `PA-F2-004-37` | UX-051; 07 API-Approvals `GET /approvals/inbox`, sin cambios | `Approvals.test.tsx` (6), `approvals.test.ts` (8) y el paso 19 de `web-admin.spec.ts` (§11) |
| 4f-1b | — (RF-INC-012 se acredita en 4n: faltan el detalle, de 4f-2 y 4f-3, el aviso al aprobador, el lote de 4l y la bandeja móvil de 4m) | RN-200 y RN-201 (quién decide lo dice la API; 403 `ConflictOfInterest`), RN-203 (la primera decisión gana: 409 `RequestAlreadyResolved`), RN-206 (sin lote para las correcciones); D14 (aprobar y rechazar son actos de una persona); SEC-028 (la interfaz no es la barrera); 07 §1.4 (`Idempotency-Key`) y §1.6 (`If-Match`); 09 §2.5 (confirmación con motivo, sesión vencida y código de soporte), §8.2; WCAG 2.4.3 y 4.1.3 | UX-051; 07 API-Approvals `POST /approvals/{stepId}/approve` y `POST /approvals/{stepId}/reject`, sin cambios | `Approvals.test.tsx` (27), `approvals.test.ts` (30) (§11) |
| 4f-2 | — (RF-INC-012 y los RF de UX-052 se acreditan en 4n y con sus tipos: faltan la web del detalle, de 4f-3, y el contexto de cada tipo) | RN-200 (quién ve un paso, con la regla de la bandeja), RN-201 (el trabajador nunca lo lee: 404), RN-202 (el delegado lo lee como su bandeja), RN-203 (su vencimiento), RN-205 y A-4 (un paso reemplazado dice quién lo reasignó), RN-187 (`withChanges`), D14 (cancelado o reemplazado por el sistema, sin persona); SEC-002, SEC-003, SEC-028 (404 fuera del alcance de `Approval.Decide`), SEC-029 (TST-050); 07 §1.6 (`ETag` e `If-None-Match`) y §1.7 (`read`); `PA-F2-004-38` a `PA-F2-004-40` | UX-052; 07 API-Approvals `GET /approvals/{stepId}`, y `GET /approvals/inbox` con la regla compartida, sin cambios; 06 ENT-ApprovalStep (lectura) | `ApprovalStepDetailTests` (4), `ApprovalDetailTests` (4), `Tst050Tests` (1 operación nueva) (§12) |
| 4g-2 | — (RF-ADM-010 se acredita en 4n: falta la aplicación de la delegación con su aviso, de 4c-2) | RN-202 (el alta, propia o de un jefe del alcance; el traslape y la relación laboral los decide la API); SEC-028 (la API decide el alcance; la interfaz no es la barrera); 07 §1.3 y §1.4 (`Idempotency-Key`); 09 §2.5 (formulario, errores por campo, sesión vencida y código de soporte); WCAG 2.4.3, 3.3.1, 3.3.3 y 4.1.3; TST-111 (axe); `PA-F2-004-32` y `PA-F2-004-41` | UX-094 ("Nueva delegación"); 07 API-Approvals `POST /approval-delegations` y `GET /employees`, sin cambios | `NewDelegation.test.tsx` (19), `Delegations.test.tsx` (17) y el paso de las delegaciones en `web-admin.spec.ts` (§10) |
| 4f-3a-1 | — (RF-INC-012 y los RF de UX-052 se acreditan en 4n y con sus tipos: faltan decidir desde el detalle, de 4f-3a-2, y lo de 4f-3b) | RN-200 (lo que ve cada quien lo dice la API), RN-203 (el vencimiento, solo mientras espera), RN-205 y A-4 (un paso reasignado dice quién lo pasó), RN-187 (`withChanges`), D14 (lo que cerró el sistema no nombra a nadie); D50 (la hora propuesta, siempre estimada); SEC-028 (404 sin decir cuál; la interfaz no es la barrera); 09 §2.2, §2.5 y §8.2; WCAG 1.4.1 y 2.4.3; `PA-F2-004-42` | UX-052 (de solo lectura) y "Ver más" de UX-051; 07 API-Approvals `GET /approvals/{stepId}` y `GET /approvals/inbox`, sin cambios | `ApprovalStep.test.tsx` (16), `approvals.test.ts` (44) (§12) |
| 4f-3a-2 | — (RF-INC-012 y los RF de UX-052 se acreditan en 4n y con sus tipos: falta lo de 4f-3b) | RN-200 y RN-201 (quién decide lo dice la API; 403 `ConflictOfInterest`), RN-203 (la primera decisión gana: el 409 dice quién lo resolvió); D14 (aprobar y rechazar son actos de una persona); SEC-028 (la interfaz no es la barrera); 07 §1.4 (`Idempotency-Key`) y §1.6 (`If-Match`); 09 §2.5 (confirmación con motivo, sesión vencida y código de soporte) y §8.2; WCAG 2.4.3 y 4.1.3 | UX-052 ("Aprobar" y "Rechazar"); 07 API-Approvals `POST /approvals/{stepId}/approve` y `/reject`, y `GET /approvals/{stepId}`, sin cambios | `ApprovalStep.test.tsx` (31), `Approvals.test.tsx` (27, sin cambios) y el paso 13 de `web-jornada.spec.ts` (§12) |
| 4f-3b-1 | — (RF-INC-012, RF-COR-002 a RF-COR-005 y los RF de UX-052 se acreditan en 4n y con sus tipos: falta lo de 4f-3b-2) | RN-187 (aprobar con cambios: la solicitud se retira y nace una `PendingEmployee` ligada), RN-160 y RN-022 (el orden de los registros lo revisa la API), RN-007 y D50 (la hora propuesta, siempre estimada), D14 (nada se aplica hasta que el trabajador acepta); SEC-028 (la interfaz no es la barrera); 07 §1.3, §1.4 (`Idempotency-Key`) y §1.6 (`If-Match`); 09 §2.5 (formulario, errores por campo y sesión vencida) y §8.2; WCAG 1.3.1, 2.4.3, 3.3.1, 3.3.3 y 4.1.3; `PA-F2-004-47` y `PA-F2-004-48` | UX-052 ("Aprobar con otro valor", F-11); 07 API-Approvals `POST /approvals/{stepId}/approve` con `changes`, y API-Team `GET /employees/{employeeId}/workdays/{workdayDate}`, sin cambios | `ApprovalStep.test.tsx` (49), `approvals.test.ts` (47), `counterProposal.test.ts` (14), `Approvals.test.tsx` (27, sin cambios) (§12) |
| 4f-3b-2 | — (RF-INC-012, RF-COR-004 y los RF de UX-051 y UX-052 se acreditan en 4n y con sus tipos; A-4 y RN-205 esperan el aviso y la ruta multinivel de 4i) | A-4 y RN-205 (reasignar a RH del alcance con motivo, desde la web), RN-201 (403 `ConflictOfInterest` lo dice la API), RN-203 (la primera decisión gana: 409), D14 (reasignar nunca decide); RN-007 y D50 (ninguna hora registrada como cierta antes de su evidencia); SEC-028 (el filtro y "Reasignar" son de presentación; la API decide); 07 §1.3, §1.4 (`Idempotency-Key`) y §1.6 (`If-Match`); 09 §2.5 y §8.2; WCAG 1.3.1, 2.4.3, 3.3.1 y 4.1.3; `PA-F2-004-40`, `PA-F2-004-60` y `PA-F2-004-61` | UX-051 ("RH: filtro de alcance y acción Reasignar") y UX-052 (panel de contexto por tipo y línea de tiempo); 07 API-Approvals `POST /approvals/{stepId}/reassign` y `GET /approvals/{stepId}`, API-Corrections `GET /corrections/{correctionId}`, `GET /punches/{punchId}`, API-Admin-Organization `GET /work-sites` y `GET /employees`, sin cambios | `ApprovalHr.test.tsx` (22), `approvals.test.ts` (66), `ApprovalStep.test.tsx` (49), `Approvals.test.tsx` (27) y `counterProposal.test.ts` (14), sin cambios en estas tres (§12) |
| 4h-1 | — (RF-ADM-009 no se acredita: faltan la API, la vista "¿a quién llegaría?" y la brecha de configuración de `PA-F2-004-50`; la siembra no lo acredita, 06) | RN-200 (alcance y versión vigente), RN-203 (límites al guardar: dos escalamientos, `NoticeOnly` solo en `MedicalLeave`), RN-204 (umbrales, RF-ADM-009 CA2 en la parte pura), RN-161 (`PolicyReference`); `PA-F2-004-43`, `PA-F2-004-44`, `PA-F2-004-50`; D56 (inventario); SEC-002 (RLS); 06 §5.1 (`ContentImmutable`) | 06 ENT-ApprovalRoute (`LevelsJson`, `EscalationJson`, versiones y vigencias, siembra, «Clase de nivel» y «Validación en servidor»), §5.1 y §9.3 | `RouteJsonTests` (44), `RouteRulesTests` (8), `ApprovalRouteSchemaTests` (4) (§13) |
| 4h-2a | — (RF-ADM-009 no se acredita: faltan `approval-preview` de 4h-2b, la conexión con la apertura de un flujo de 4i y la brecha de configuración de `PA-F2-004-50`) | RN-200 (alcance, versiones y vigencia de la ruta), RN-203 (límites al guardar), `PA-F2-004-43`, `44` y `50` (las clases que valida 4h-1); 06 §5.1 (`ContentImmutable`: una versión nueva nunca reescribe la anterior); SEC-002 (RLS), SEC-003 (404 con ids de otro tenant), SEC-028 (solo ADM), SEC-029 (TST-050); el MINOR 5054822198 de #532 | 07 API-Admin-Policies `/approval-routes` (`GET`, `POST`, `PUT /{routeId}`); 06 ENT-ApprovalRoute (versiones, `appliesAfterCutover`), ENT-AuditEntry | `RouteRulesTests` (+1), `ApprovalRouteRulesTests` (5), `ApprovalRouteEndpointsTests` (2), TST-050 (`Tst050Tests`, 3 fixtures nuevas) |
| 4h-2b-1 | — (RF-ADM-009 no se acredita: faltan la conexión con la apertura de un flujo de 4i, el simulador de la web de 4k y la brecha de configuración de `PA-F2-004-50`) | RN-200 (la versión vigente en la fecha de creación, en la zona del tenant; la más específica; el jefe vigente), RN-201 (1) y (3), A-1, A-2, RN-161 (`PolicyReference`); la resolución de `PA-F2-004-54`; 06 §5.1 (nada de una versión vigente se reescribe); SEC-002, SEC-003, SEC-028 (alcance de `Approval.Reassign`), SEC-029; las resoluciones de `PA-F2-004-55` a `PA-F2-004-57`; RN-202 (delegaciones no aplicadas, dicho en la respuesta); los MINOR 5056545152, 5056651193 y 5056651419 de #534 | 07 API-Approvals `GET /employees/{employeeId}/approval-preview`; 06 ENT-ApprovalRoute («Versiones y vigencias»), ENT-Tenant (`DefaultTimeZone`, §10.1); `Platform.Contracts` (`ITenantTimeZones`) | `TenantCalendarTests` (4), `ApprovalPreviewAssumptionsTests` (1), `ApprovalPreviewTests` (3), `ApprovalRouteEndpointsTests` (bordes de `date`), TST-050 (`Tst050Tests`, 1 fixture nueva) (§13) |
| 4h-2b-2 | — (RF-ADM-009 no se acredita: faltan la conexión con la apertura de un flujo de 4i, el simulador de 4k y la brecha de configuración de `PA-F2-004-50`; sembrar no lo acredita, 06) | RN-200 (la siembra idempotente de las rutas por defecto, como versión 1 desde la fecha de alta en la zona del tenant); RN-203 (`NoticeOnly`: un paso sin vencimiento no vence ni aparece en "vencen hoy"); D14 y 06 §5.1 (la siembra no cierra ni reescribe una versión); SEC-002 (RLS y `TenantScope` en el job), D26 (sin datos del tenant en los registros); el MINOR 5057023497 de #536 | 06 ENT-ApprovalRoute («Rutas iniciales»), ENT-ApprovalStep (`DueAtUtc` nulo, lectores compatibles), ENT-Tenant (`CreatedAtUtc`, `DefaultTimeZone`), §9.3 (en parte); 07 API-Approvals (`dueAt` nulo, orden y `dueToday`); 05 §9.2 (jobs por tenant); `Platform.Contracts` (`ITenantTimeZones.FindCreatedAtAsync`) | `SeedApprovalRoutesScheduleTests` (3), `TenantCalendarTests` (+1), `SeedApprovalRoutesJobTests` (2), `ApprovalInboxTests` (+1), `ApprovalPreviewTests` (MINOR), web (+3) (§13) |
| 4h-2b-3a | — (RF-ADM-009 no se acredita: faltan lo de 4h-2b-3b, la conexión con la apertura de un flujo de 4i, el simulador de 4k y la brecha de configuración de `PA-F2-004-50`; sembrar no lo acredita, 06) | RN-200 (la siembra al dar de alta, como versión 1 desde la fecha de alta en la zona del tenant); la resolución de `PA-F2-004-58`, opción (b), en su parte durable; D14 y 06 §5.1 (insert-only); SEC-002 (`plat` sin RLS con permisos por rol; `TenantScope` del paso y de la entrega; el payload contra la envoltura), SEC-047 y D26 (sin datos del tenant en registros ni eventos), PRV-002; ADR-IMP-008 (evento consumido); el MINOR 5057973249 de #538 | 06 ENT-Tenant y §9.3 (`plat.TenantProvisioning`, el paso en el alcance del tenant nuevo); 07 §5.2 (`TenantCreatedV1`); 05 §9.2 (`provision-tenants`, `ProvisionTenantJob`); ENT-ApprovalRoute («Rutas iniciales») | `TenantProvisioningTests` (9), `TenantProvisioningScheduleTests` (3), `WorkerIntegrationEventsTests` (+1) (§13) |
| 4h-2b-3b | — (RF-ADM-009 no se acredita: faltan la conexión con la apertura de un flujo de 4i, que consultará la *readiness*, el simulador de 4k, la brecha de configuración de `PA-F2-004-50` y el inventario de `PA-F2-004-59` antes de 4i; sembrar no lo acredita, 06) | RN-200 (la versión vigente en la fecha de creación, en la zona del tenant; sin una ruta menos específica por conveniencia); la resolución de `PA-F2-004-58` en su parte de disponibilidad (compuerta de *readiness*, preview que no siembra, sin versión 1 del tenant con `ValidFrom` futuro antes de sembrar, huecos detectados y alertados, recurrencia que alerta y se registra); D14 y 06 §5.1 (nada se reescribe); SEC-002 (RLS del puerto), SEC-047 y D26 (1916 con solo el tipo) | 06 ENT-ApprovalRoute («Rutas iniciales», «Versiones y vigencias»), §9.3; 07 API-Admin-Policies `POST /approval-routes` (`ApprovalRoutesNotProvisioned`) y API-Approvals `approval-preview` (`RoutesNotProvisioned`); 05 §9.2 (`seed-approval-routes`, `provision-tenants`) | `ApprovalRoutesReadinessTests` (2), `SeedApprovalRoutesScheduleTests` (+1), `TenantProvisioningScheduleTests` (+1), `ApprovalRouteEndpointsTests` y `ApprovalPreviewTests` (ajustadas) (§13) |
| 4i-1 | — (RF-ADM-009 no se acredita: faltan RN-205 y el relleno de 4i-2, el avance de varios niveles de 4i-3, el simulador de 4k y la brecha de `PA-F2-004-50`; con el interruptor apagado nada cambia) | RN-200 (la ruta de la fecha de creación, congelada con su versión), RN-161 y `PA-F2-004-43` (la versión de la política y el resultado), RN-201 (1) y A-1, A-2; 06 «Corte de 19h a 4i» (solo obligatorios, un nivel, sin `DueAtUtc` nulo); `PA-F2-004-2`, `PA-F2-004-58` y `PA-F2-004-59` (contención); D26 (1917 y 1918 sin datos); D56; SEC-002 (RLS); SEC-005 (append-only) | 06 ENT-ApprovalRouteSnapshot y las columnas de expansión de ENT-ApprovalStep; `Organization.Contracts` `CorrectionPolicies` | `RouteFreezingTests` (7), `ApprovalDelegationAccessTests` (+1), `RequestsAccessTests` y `RequestsHandlersTests` (ajustadas), `PersonalDataInventoryTests` (ajustada); `ApprovalRouteSnapshotTests` (3, integración) |

## 17. Cambios a docs propuestos

Solo son propuestas. Van en un PR de documentación aparte, con `validate_contracts.py --update-manifest`, y no forman parte de este PR. **Actualización (19-dic-2026):** las de `PA-F2-004-1`, `PA-F2-004-2`, `PA-F2-004-3`, `PA-F2-004-4` y `PA-F2-004-42`, que el dueño resolvió ese día, las lleva el PR de documentación `docs/blk-f2-004-aprobaciones` (marcadas abajo); las demás siguen siendo propuestas. **Actualización (22-dic-2026):** las de `PA-F2-004-43` a `PA-F2-004-46`, `PA-F2-004-49` y `PA-F2-004-50`, que el dueño resolvió ese día, las lleva el mismo PR de documentación.

- 03 RN-203: definir "48 h laborables" (`PA-F2-004-3`), cuándo vence el segundo escalamiento de un permiso (`PA-F2-004-10`) y que el máximo de escalamientos es el número de destinos de la ruta. **En el PR de la resolución del 19-dic-2026:** "48 h laborables" y el máximo de dos escalamientos validado en servidor (06 `EscalationJson`: de 0 a 2 destinos; desde la revisión del PR #497, comentario 5025782336, `SUPUESTO`: de 1 a 2 en `"mode":"Escalation"`, y la única forma sin escalamiento es `NoticeOnly`, solo en `MedicalLeave`); `PA-F2-004-10` sigue como propuesta.
- 03 §12 o 06 `ENT-ApprovalRoute`: dónde viven las rutas por defecto, los números de RN-203 y el horario por defecto de S-18 (`PA-F2-004-1`). **En el PR de la resolución del 19-dic-2026** (06 ENT-ApprovalRoute y §9.3, 03 RN-203, §12.3 y S-18).
- 06 `ENT-ApprovalRoute`: la forma de un nivel `SpecificUser` (`{"level":3,"assignee":"SpecificUser","userId":"…"}`), que el primer nivel no lleva `when`, que los niveles que aplican se numeran otra vez y la forma de `EscalationJson` (por ejemplo `{"window":"PT48H","clock":"Business","destinations":["ManagerOfManager","HrOfScope"],"leadBeforeStart":null}`). **En el PR de la resolución del 19-dic-2026.**
- 06: dónde se guarda la ruta congelada de un sujeto del puerto (`PA-F2-004-2`). **En el PR de la resolución del 19-dic-2026** (06 ENT-ApprovalRouteSnapshot y §5.1, 03 RN-200, 07 API-Approvals, ADR-020 §3).
- 06 `ENT-ApprovalEscalation`: el destino RH del alcance (`PA-F2-004-8`); que su actor es siempre el sistema, que un nivel de un paso escala una vez y que su llave foránea al paso incluye el tenant (`UQ_ApprovalStep_TenantId_Id`).
- 06 `ENT-ApprovalDelegation`: los valores de `Status` (`Active`, `Ended`) y que programada o vigente salen de las fechas; qué es `IsDefault` (`PA-F2-004-11`); que `SubjectKindsJson` es un arreglo no vacío de nombres de `SubjectKind`, sin repetidos y en orden ordinal; sus dos índices por persona y fecha.
- 06, encabezado de `ENT-ApprovalDelegation` y `ENT-ApprovalEscalation` "(AO)": aclarar que solo el escalamiento es append-only, como dice 06 §5.1; la delegación es `Mutable` (tiene `[C]` y `POST /{id}/end`).
- 06 §8 (D56): las dos tablas en la categoría `Requests` y quién escribe sus handlers (`PA-F2-004-12`).
- 06 `ENT-ApprovalDelegation`: que `StartDate` y `EndDate` se incluyen las dos y están en la zona del delegante, y que no se traslapan dos delegaciones del mismo delegante para el mismo tipo.
- 02 §5.3 y 03 RN-203: alinear los destinos (02 escala el permiso solo al jefe del jefe y RN-203 agrega RH; la incapacidad y la licencia legal de 02 avisan a RH y no están en RN-203). **La parte de la incapacidad, resuelta por el dueño el 22-dic-2026 (`PA-F2-004-50`), en el PR de la resolución:** aviso a RH sin plazo ni escalamiento (03 RN-203; 06 `EscalationJson` `NoticeOnly`); la de los destinos del permiso sigue como propuesta.
- ADR-020 §2: aclarar que Requests puede leer de `Scheduling.Contracts` las horas laborables y los festivos del aprobador (`PA-F2-004-4`). **En el PR de la resolución del 19-dic-2026** (ADR-020 §2 y §6, 05 §3.4, 11 TST-089).
- 07 API-Approvals: alinear la lista de `batch-approve` con RN-206 (`PA-F2-004-7`).
- 03 §12.3 y 06 `ENT-ApprovalRoute`: la convivencia de la ruta de `PunchCorrection` con `Correction.employee_request_approver` (`PA-F2-004-43`), los niveles opcionales de la siembra (`PA-F2-004-44`) y el calendario de quien no tiene expediente o es RH del alcance (`PA-F2-004-45`), de la resolución del 19-dic-2026. **Resueltas por el dueño el 22-dic-2026, en el PR de la resolución** (03 RN-161, RN-203, §12.3 y S-18; 06 ENT-ApprovalRoute y §9.3; 07 `/approval-routes`).
- 06 `ENT-ApprovalRouteSnapshot`: la ruta que RN-205 vuelve a resolver (`PA-F2-004-46`). **Resuelta por el dueño el 22-dic-2026, en el PR de la resolución** (06 ENT-ApprovalRouteSnapshot, 03 RN-200 y RN-205, 07 API-Approvals).
- 03 RN-048 o RN-203: qué festivos aplican al respaldo de RH del alcance como grupo o de un aprobador sin expediente (`PA-F2-004-49`). **Resuelta por el dueño el 22-dic-2026 (opción (a)), en el PR de la resolución** (03 RN-203, §12.3 y S-18; 10 BLK-F2-004; 11 INV-14).
- 07 §5.2 `ManagerChangedV1`: los campos cambiados como enumeración (`ManagerAssignmentField`), no como texto (`SUPUESTO` 39).
- 07 API-Approvals `reassign`: el cuerpo con `reasonCode` y su catálogo, la respuesta, los errores y su orden, y que `If-Match` es opcional como en la decisión (`SUPUESTO` 47, 91 y 94, `PA-F2-004-15`); a quién se reasigna (`SUPUESTO` 92, `PA-F2-004-30`).
- 07 API-Approvals, bandeja y decisión: que el paso de un `SpecificUser` está en la bandeja de su usuario y lo decide él por asignación, con su alcance revisado al reasignar (`SUPUESTO` 92 y 93).
- 03 A-4 y RN-205: que la reasignación manual reemplaza el paso (`Superseded`) sin decidirlo y conserva su vencimiento, y que no avisa hasta 4i (`SUPUESTO` 95).
- 03 RN-205: que el paso nuevo conserva el vencimiento y el nivel de escalamiento (`PA-F2-004-9`), que un paso de RH porque no había jefe pasa al primero (`SUPUESTO` 25) y qué pasa con la baja de un jefe (`PA-F2-004-14`).
- 06 `ENT-ApprovalStep`: que un paso `Superseded` y su reemplazo se relacionan por el sujeto y por la auditoría (`ApprovalStepReassigned`), sin columna, o una columna `ReplacesStepId` si se quiere el enlace en la tabla.
- 07 API-Approvals `/approval-delegations`: el cuerpo, la vista, la lista y los errores (`SUPUESTO` 49 a 51, `PA-F2-004-16`); el código `ApprovalDelegationOverlap` en 07 §1.3; ADM en la fila, como en la matriz de §2.3.
- 03 RN-202: que el primer día es hoy o después en la zona del delegante, y que terminar una programada la cancela y una vencida no se termina (`SUPUESTO` 52 y 53).
- 07 §2.2: dónde y cómo se deriva `Delegate` de `req.ApprovalDelegation` sin que Organization consuma Requests (`PA-F2-004-17`).
- 06 ENT-Request: `Origin` vc(24) (`PA-F2-004-18`); que `EffectiveFrom` y `EffectiveTo` se incluyen las dos (`SUPUESTO` 58); qué significa `ResolvedAtUtc` y `CurrentLevel` fuera de `Pending` (`SUPUESTO` 68); la llave alterna `(TenantId, Id)` a la que apuntan los eventos (`SUPUESTO` 71); el índice de vencimiento con `CounterProposed` si una contrapropuesta vence (`PA-F2-004-19`).
- 06 ENT-RequestEvent: los valores de `EventType` y que `FromStatus` es nulo solo en el envío (`SUPUESTO` 60); que `Level` y `DelegatedFromEmployeeId` son de las filas de aprobador (el par evento y estado de origen: un `Rejected` de RH desde `PendingValidation` no los lleva); que su actor es `User` o `System` y el sistema solo vence (`SUPUESTO` 69, `PA-F2-004-22`); que su llave foránea incluye el tenant.
- 03 §10: si una contrapropuesta vence y qué pasa con una cancelación pedida al llegar el inicio (`PA-F2-004-19`); quién cancela (`PA-F2-004-20`); si se cancela una extra aprobada y la aceptación de una asignada (`PA-F2-004-21`); qué parámetro de RN-108 usa una licencia (`PA-F2-004-23`); con qué estado nace cada tipo (`SUPUESTO` 61).
- 07 API-Requests `/cancel`: RH cancela solo una solicitud pendiente, o también una aprobada (`PA-F2-004-20`).
- 06 §8 (D56): `req.Request` y `req.RequestEvent` en la categoría `Requests`, y que sus handlers llegan antes que el primer subtipo (`SUPUESTO` 72).
- 07 API-Requests, las lecturas: `type` y `status` repetibles con los valores de 06, el orden por fecha de efecto, que `from` y `to` tocan los días de efecto, el resumen y el cursor (`SUPUESTO` 73 a 75); que "Involucrados" es el alcance de `Request.View` (`SUPUESTO` 77); SUP en la fila de la lista, como en la matriz de 07 §2.3; qué trae el detalle, en qué forma y para quién (el motivo, la ruta congelada, los pasos y el contexto, `PA-F2-004-24`).
- 07 API-Requests `/cancel` y `/revoke`: con qué permiso (`PA-F2-004-25`), y el cuerpo de la revocación con su motivo (`PA-F2-004-26`); y 03 RN-108: de dónde lee una cancelación genérica su plazo (`PA-F2-004-26`).
- 07 §2.3: los permisos `Request.Cancel` (S EMP, O HR) y `Request.Revoke` (O HR) en la fila de API-Requests, y si ADM los tiene (`SUPUESTO` 79, `PA-F2-004-25`).
- 07 API-Requests `/cancel` y `/revoke`: la respuesta (`SUPUESTO` 87); el cuerpo `{ "reasonCode" }` con su catálogo (`SUPUESTO` 80, `PA-F2-004-28`); el 404 fuera del alcance del permiso y el orden de los errores (`SUPUESTO` 81 y 86); que la base no cancela una vacación ni una licencia aprobadas (`SUPUESTO` 82).
- 03 RN-182: cuándo empieza un permiso para cancelarlo o revocarlo (`PA-F2-004-27`) y el catálogo de motivos de una revocación (`PA-F2-004-28`).
- 06 ENT-RequestEvent: la forma de `PayloadJson` en un `Revoked` (`{"reasonCode":"…"}`, `SUPUESTO` 80), y 08 §4.10: que el acceso entrega ese código al titular (`SUPUESTO` 88).
- 09 §7.2: quién recibe un aviso cuando RH cancela o revoca (`PA-F2-004-29`).
- 07 API-Approvals `GET /approval-delegations`: un filtro por fase (las abiertas, o `status` y fechas), para que UX-094 no lea las pasadas (`SUPUESTO` 98, `PA-F2-004-16`); y `subjectKinds` como enumeración de `RouteSubjectKind` en el contrato, para que la web tome los nombres del cliente generado (`SUPUESTO` 96).
- 09 UX-094 y el menú de Configuración: quién ve la pestaña "Delegaciones" y por dónde llega un jefe (`PA-F2-004-31`); si un jefe delega desde UX-094 o desde UX-051 y cómo busca a su delegado (`PA-F2-004-32`).
- 09 UX-094: las fases de la lista (Programada, Vigente, Concluida y Terminada) y que empieza con las abiertas (`SUPUESTO` 97 y 98).
- 07 API-Approvals `GET /approvals/inbox`: el nombre de quien delegó junto a `delegatedFrom`, para "por delegación de X" (`SUPUESTO` 108); la fecha de efecto y el orden por ella, o 09 UX-051 con el orden por vencimiento (`PA-F2-004-34`); `subjectType` como enumeración de `RouteSubjectKind` en el contrato; los códigos del contexto de cada tipo (`SUPUESTO` 107); qué es `dueToday` (`PA-F2-004-35`); si `escalated` dice a quién se escaló (`PA-F2-004-36`); y, en la tarjeta de una corrección, si la hora vigente fue estimada (`SUPUESTO` 106).
- 09 UX-051: qué es "Vencen hoy" y cómo se dice la urgencia (`SUPUESTO` 104); que una tarjeta de un tipo que la web no conoce no ofrece acciones (`SUPUESTO` 105); y dónde está "Aprobaciones" en el menú de RH (`PA-F2-004-37`).
- 07 API-Approvals `GET /approvals/{stepId}`: la respuesta (los campos de la bandeja con `status`, `openedAt` y `resolution`), los errores (404 fuera del alcance de `Approval.Decide`, también para el trabajador del paso, y 403 sin el permiso), el `ETag` y `If-None-Match` (`SUPUESTO` 114 a 116); quién lee un paso que ya no espera, y que el delegado es "Asignado" (`PA-F2-004-38`); los códigos del contexto de cada tipo y qué cubre la etiqueta (`SUPUESTO` 117, `PA-F2-004-39`); si `allowedActions` trae `Reassign` (`PA-F2-004-40`).
- 09 UX-052: qué es "creada" en la línea de tiempo (la solicitud o el paso), y qué dice la pantalla cuando el paso lo cerró el sistema o una reasignación ("Esta solicitud se canceló a las 10:12", "La reasignó Ana a las 10:12"), no solo cuando lo resolvió otra persona (`SUPUESTO` 115).
- 07 API-Approvals: una búsqueda de las personas que deciden aprobaciones en el alcance de un jefe, para que el jefe registre sus delegaciones desde la web (`PA-F2-004-32`); y si el delegado puede ser cualquier expediente del tenant o solo uno del alcance de quien registra (`SUPUESTO` 119).
- 09 UX-094: los campos del alta, sus valores de inicio y qué se dice con cada respuesta (`SUPUESTO` 119 a 122); y 09 §2.5: si un formulario con datos de otras personas conserva su borrador cuando la sesión vence (`PA-F2-004-41`).
- 09 §2.2 y §2.5: la palabra de un paso `Superseded` ("Reasignada") y `Skipped` ("Omitida") (`SUPUESTO` 126); y 09 UX-052: que la hora de la resolución lleva su fecha (`SUPUESTO` 127).
- 07 API-Approvals `GET /approvals/{stepId}`: la causa de una cancelación en `resolution`, para "Cancelada por el trabajador" de UX-052 (`PA-F2-004-42`). **Resuelta con la opción (a), en el PR de la resolución del 19-dic-2026:** sin causa; 09 UX-052 muestra la cancelación con su fecha y sin atribuirla, y 07 exige una causa explícita y autorizada para atribuirla en el futuro.
- 09 UX-052: qué dice el detalle cuando una decisión no se registra (el 409 con quién resolvió el paso, el 412 y el 404) y que se queda en su página tras decidir (`SUPUESTO` 131).
- 07 API-Approvals, la tarjeta de una corrección en la bandeja y en el detalle: la zona de la jornada (`referenceTimeZone`), para proponer una hora sin leer el día del trabajador (`PA-F2-004-47`).
- 07 API-Approvals `POST /approvals/{stepId}/approve`: alinear la respuesta con lo que la API devuelve (el paso con `withChanges`), o agregar el estado del sujeto y `deliveryDeferredUntil` (`PA-F2-004-48`); y, para una corrección, la forma estricta de `changes` (`{"proposed": {"punchType", "occurredAt", "workdayDate"}}`, solo los valores del tipo, sin comentario para el trabajador) y sus errores: 400 por campo (`changes.proposed.*`) y 422 `CorrectionInvalidSequence` (`SUPUESTO` 135 y 137).
- 09 UX-052: que "Aprobar con otro valor" está en el detalle y no en la tarjeta, que se ofrece solo para los tipos con un valor (no en una invalidación), que empieza con lo pedido y que "dentro del turno" aplica a "Aprobar con otra hora" de un permiso, no a una corrección (`SUPUESTO` 134 y 135).
- 06 ENT-ApprovalRoute: completar, sin cambiar lo que ya dice (`window` en horas, `leadBeforeStart` en minutos), el texto canónico de una ventana que no es de horas enteras (`PT1H30M`), de un umbral (entero ≥ 0) y del orden de las propiedades, y que `leadBeforeStart` aparece nulo en un `Escalation` sin anticipación (`SUPUESTO` 140).
- 06 ENT-ApprovalRoute: el catálogo de umbrales (`days` en `Vacation`, `minutes` en `Overtime` y `OvertimeRatification`) y la limitación de `Justification` sin dato aplicable (`SUPUESTO` 141, `PA-F2-004-52`); que `MedicalLeave` solo admite `NoticeOnly` y que el reloj no se restringe por tipo (`SUPUESTO` 142).
- 06 ENT-ApprovalRoute: los índices únicos por inicio y por versión abierta, además del de la versión, y la categoría del inventario de D56 (`SUPUESTO` 145).

- 07 API-Admin-Policies `/approval-routes` (de 4h-2a): el cuerpo del alta y de la versión nueva, la respuesta con `appliesAfterCutover`, `note` y `etag`, los filtros de la lista y los errores (`ApprovalRouteExists`, `EffectiveDateConflict`, `InvalidStateTransition`, `ConcurrencyConflict`), y el nuevo código `ApprovalRouteExists` en 07 §1.3 (`SUPUESTO` 148, 150 y 153); que `PUT /{routeId}` crea la versión siguiente y no reescribe la del path, y que sin `Idempotency-Key` repetirlo tras una respuesta perdida da 409 y el cliente relee la lista (revisión 5056529001).
- 06 ENT-ApprovalRoute (de 4h-2a): el primer día de una versión (mañana en toda zona de México en 4h-2a; mañana en `Tenant.DefaultTimeZone` con fallo cerrado si falta, como objetivo de 4h-2b, resolución de `PA-F2-004-54`), que la lectura de `/approval-routes` es solo de ADM y una lectura de RH, AUD o SUP requiere un `GET` aparte con alcance y proyección (resolución de `PA-F2-004-53`), que `appliesAfterCutover` se calcula al leer (`SUPUESTO` 152) y los límites del texto canónico (`SUPUESTO` 156).
- 07 API-Approvals `approval-preview` (de 4h-2b-1): la forma de la respuesta, con `date` y `timeZone` en la zona del tenant y `route` nulo sin versión vigente, `potential`, `assumptions` y `assumedToApply` (`SUPUESTO` 161 a 163), el permiso (`Approval.Reassign`, resolución de `PA-F2-004-55`) y el nivel condicional (resolución de `PA-F2-004-56`); en 06 ENT-ApprovalRoute, que la zona del tenant de «Versiones y vigencias» se lee de `plat.Tenant.DefaultTimeZone` con fallo cerrado en 500 `InternalError` y la señal 1911 (`SUPUESTO` 158 y 159, resolución de `PA-F2-004-57`); y en 05 §3.4, el contrato `ITenantTimeZones` entre lo que `Platform.Contracts` da a los módulos.
- 06 ENT-ApprovalRoute y §9.3 (de 4h-2b-2): que la siembra en los tenants existentes la corre un job por tenant cada hora (`SeedApprovalRoutesJob`, cola `maintenance`) con la fecha de alta en la zona actual del tenant y fallo cerrado (`SUPUESTO` 166 y 167), y que la del alta espera el aprovisionamiento en el alcance del tenant nuevo (`PA-F2-004-58`); en 06 ENT-ApprovalStep, que la columna ya es anulable y los lectores la aceptan desde 4h-2b-2, y el cursor de la bandeja (`SUPUESTO` 168); en 05 §9.2, el job nuevo en el catálogo de jobs; y en 05 §3.4, `FindCreatedAtAsync` en `ITenantTimeZones`.
- 06 ENT-Tenant y §9.3 (de 4h-2b-3a): la tabla `plat.TenantProvisioning` (una fila por tenant creado, pendiente hasta el paso; sin RLS, permisos por rol), que el alta la escribe en su transacción y que el paso en el alcance del tenant nuevo la marca y escribe `TenantCreatedV1` en el outbox en una transacción, con la retoma cada minuto y solo en tenants en operación (`SUPUESTO` 172 a 174); en 07 §5.2, `TenantCreatedV1` (Platform → Requests, solo el `TenantId`, que el consumidor compara con la envoltura; `SUPUESTO` 175); en 05 §9.2, `provision-tenants` (`[PlatformJob]`, `* * * * *`, `default`) y `ProvisionTenantJob` (por tenant); y en 06 ENT-ApprovalRoute, que la siembra del alta la hace el consumidor de Requests y el job de cada hora queda como conciliación (`SUPUESTO` 176 y 177).
- 06 ENT-ApprovalRoute y §9.3, y 07 (de 4h-2b-3b): que las rutas de un tenant están listas para una fecha cuando cada tipo de la lista tiene una versión de alcance `Tenant` vigente ese día, y que la apertura de un flujo (4i) consulta esa cobertura con la fecha original de creación del sujeto en la zona del tenant y, si no está lista, da "aprovisionamiento pendiente" recuperable, con reintento y la misma fecha, sin ruta inventada ni menos específica (`SUPUESTO` 178); en 07 API-Approvals `approval-preview`, el código `RoutesNotProvisioned` en `assumptions`, primero y con o sin ruta, y que la operación nunca siembra (`SUPUESTO` 179); en 07 API-Admin-Policies `POST /approval-routes` y 07 §1.3, el código nuevo `ApprovalRoutesNotProvisioned` (409) para una versión 1 de alcance `Tenant` que empezaría después de la fecha de alta, y que la versión 1 del tenant es siempre la de la siembra (`SUPUESTO` 180); en 06 ENT-ApprovalRoute, que un hueco de vigencia existente se detecta y avisa (1916) sin repararse (`SUPUESTO` 181), y la resolución de `PA-F2-004-59` (§15: el inventario de solo lectura antes de 4i, la contención y la reparación histórica solo como excepción autorizada con propuesta a 06/RN-200). El fragmento OpenAPI normativo no se toca: solo cambian descripciones de `openapi/v1.json`.
- 09 UX-051 y §3.5 (de 4f-3b-2, `PA-F2-004-61` resuelta (a)): el "filtro de alcance" de RH es "Centro actual del trabajador" (el centro de hoy, no el del día de la solicitud, y no cambia quién decide); se usa solo con las personas del centro completas; sin cero ni totales mientras se lee; ante un error, se queda sin tarjetas hasta reintentar o elegir "Todo mi alcance"; los cambios de permisos, sesión o tenant lo olvidan; "Reasignar" se abre desde la tarjeta en el detalle, porque pide un motivo (`SUPUESTO` 183 y 184). 07 API-Approvals `GET /approvals/inbox`, si el costo o la escala lo piden: un filtro por centro en servidor o una proyección mínima del centro, con índice, paginación y la autoridad de `Approval.Inbox` (`PA-F2-004-61`, opción (b)).
- 07 API-Approvals (de 4f-3b-2, `PA-F2-004-60` resuelta (a)): desde la web solo `HrOfScope`; si luego se elige persona, un endpoint estrecho por `stepId` (`Approval.Reassign`, paso pendiente, trabajador visible, candidatos con `Approval.Decide` vigente en su alcance, sin el propio ni conflictos de RN-201, solo id y nombre; el POST revalida); y 09 UX-052: el panel de una corrección ("registrado vs. propuesto, evidencia") y que la línea de tiempo junta los pasos de la solicitud con los del paso, con "Escalada" sin hora hasta 4j (`SUPUESTO` 186 y 187).
- 06 ENT-ApprovalRouteSnapshot (de 4i-1): la forma de `RouteJson` (`SUPUESTO` 189), el bloque `[E]` con un actor siempre del sistema (`CK_ApprovalRouteSnapshot_Actor`), el `CHECK` de `RouteJson` como objeto, el UQ de tres columnas como índice agrupado y el índice por sujeto; y en ENT-ApprovalStep el `CHECK` de "las dos o ninguna" de `FlowInstanceId` y `RouteRevision` (`SUPUESTO` 188). Que `Request.RouteSnapshotJson` tomará la misma forma.
- 06 ENT-ApprovalRoute y 07 (de 4i-1): que "aprovisionamiento pendiente" es una entrega que falla sin escribir y se reintenta con la fecha original, con las señales 1917 (transitoria) y 1918 (hueco) y la retoma del *poison* (`SUPUESTO` 191, `PA-F2-004-62`); que la *readiness* que detiene la apertura es la de los doce tipos (`PA-F2-004-63`).
- 05 §18.5 (de 4i-1): el valor del ambiente `Approvals:FreezeRoutes`, apagado por defecto, y que no se enciende antes de 4i-2 ni sin la evidencia del inventario de `PA-F2-004-59` (`SUPUESTO` 190 y 195).
- 06 §8 (de 4i-1): `req.ApprovalRouteSnapshot` en «Solicitudes e incidencias» del inventario de D56, con su titular por los pasos de su instancia (`SUPUESTO` 194).

## 18. Cómo se valida

```bash
dotnet restore Jornada.slnx --locked-mode
dotnet build Jornada.slnx -c Release --no-restore -warnaserror
dotnet test --project tests/Jornada.Modules.Requests.Tests -c Release --no-build
dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build
dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build
python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py && python3 tools/check_banned_packages.py
python3 tools/check_expand_contract.py --base origin/main --head HEAD
# 4b: también Compliance y el gate de D56, y las clases de integración que tocan req (Docker)
dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build
dotnet test --project tests/Jornada.Api.Tests -c Release --no-build
for c in ApprovalDelegationSchemaTests ApprovalEscalationSchemaTests ApprovalStepSchemaTests ApprovalInboxTests ApprovalDecisionTests \
  ApprovalApplicationTests ArcoAccessExportTests RlsCoverageTests AppendOnlyTests DatabasePermissionsTests MigrationsModelTests; do
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.$c"
done
```

La parte 4a no toca SQL ni la composición de los hosts: no tiene pruebas de integración, y las de 19h (`ApprovalInboxTests`, `ApprovalDecisionTests`, `ApprovalApplicationTests`) no cambian porque el código que prueban no cambia.

La parte 4b sí toca SQL: sus dos clases de integración corren sobre SQL Server en Testcontainers, y las de 19h y del acceso ARCO se corren porque la migración agrega una llave alterna a `req.ApprovalStep`. `openapi/v1.json` no cambia.

La parte 4d-1 agrega, con Docker, las pruebas de integración por clase (nunca la suite completa) y las de Api.Tests y Organization:

```bash
dotnet test --project tests/Jornada.Modules.Organization.Tests -c Release --no-build
dotnet test --project tests/Jornada.Api.Tests -c Release --no-build
dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.ApprovalManagerChangeTests"
dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.ApprovalInboxTests"
dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.ApprovalDecisionTests"
dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.ApprovalApplicationTests"
dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-method "*.StructureEndpointsTests.RN_205_*"
```

La parte 4c-1 agrega endpoints: `openapi/v1.json` se regenera al compilar `Jornada.Api` (CI falla si difiere del versionado), el cliente de la API se regenera con Orval (`pnpm --filter @jornada/api-client generate`, y CI falla si difiere) y TST-050 corre con sus casos nuevos. Con Docker, por clase:

```bash
dotnet test --project tests/Jornada.Modules.Requests.Tests -c Release --no-build
dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build
dotnet test --project tests/Jornada.Api.Tests -c Release --no-build
for c in ApprovalDelegationEndpointsTests Tst050Tests ApprovalDelegationSchemaTests ApprovalEscalationSchemaTests ApprovalInboxTests ApprovalDecisionTests \
  ApprovalApplicationTests ApprovalManagerChangeTests ArcoAccessExportTests MigrationsModelTests RlsCoverageTests; do
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.$c"
done
```

La parte 4e-1 toca SQL, pero no la API: `openapi/v1.json` no cambia y TST-050 no tiene operaciones nuevas. Con Docker, por clase (nunca la suite completa):

```bash
dotnet test --project tests/Jornada.Modules.Requests.Tests -c Release --no-build
dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build
dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build
dotnet test --project tests/Jornada.Api.Tests -c Release --no-build
dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build
for c in RequestSchemaTests MigrationsModelTests RlsCoverageTests AppendOnlyTests DatabasePermissionsTests TenantIsolationTests ApprovalStepSchemaTests \
  ApprovalDelegationSchemaTests ApprovalEscalationSchemaTests RequestNoteSchemaTests Tst050Tests ApprovalInboxTests ApprovalDecisionTests \
  ApprovalApplicationTests ApprovalManagerChangeTests ApprovalDelegationEndpointsTests ArcoAccessExportTests; do
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.$c"
done
python3 tools/check_expand_contract.py --base origin/main --head HEAD
```

La parte 4e-2a agrega tres lecturas y una migración (el MINOR de #477): `openapi/v1.json` se regenera al compilar `Jornada.Api`, el cliente con Orval y TST-050 llama las tres operaciones. Con Docker, por clase (nunca la suite completa):

```bash
pnpm install --frozen-lockfile --offline && pnpm --filter @jornada/api-client generate
pnpm --filter @jornada/api-client typecheck && pnpm --filter @jornada/api-client lint && pnpm --filter @jornada/api-client test
pnpm --filter @jornada/web typecheck
dotnet test --project tests/Jornada.Modules.Requests.Tests -c Release --no-build
dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build
dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build
dotnet test --project tests/Jornada.Api.Tests -c Release --no-build
dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build
for c in RequestEndpointsTests RequestSchemaTests MigrationsModelTests RlsCoverageTests AppendOnlyTests DatabasePermissionsTests Tst050Tests \
  ApprovalInboxTests ApprovalDecisionTests ApprovalApplicationTests ApprovalManagerChangeTests ApprovalDelegationEndpointsTests; do
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.$c"
done
python3 tools/check_expand_contract.py --base origin/main --head HEAD
```

La parte 4e-2b agrega dos operaciones que escriben y dos permisos: `openapi/v1.json` se regenera al compilar `Jornada.Api`, el cliente con Orval, TST-050 llama las dos operaciones y la matriz pasa a la versión 11 (el migrador sincroniza `plat.RolePermission`; no hay migración). Con Docker, por clase (nunca la suite completa):

```bash
pnpm install --frozen-lockfile --offline && pnpm --filter @jornada/api-client generate
pnpm --filter @jornada/api-client typecheck && pnpm --filter @jornada/api-client lint && pnpm --filter @jornada/api-client test
pnpm --filter @jornada/web typecheck
dotnet test --project tests/Jornada.Modules.Requests.Tests -c Release --no-build
dotnet test --project tests/Jornada.SharedKernel.Tests -c Release --no-build
dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build
dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build
dotnet test --project tests/Jornada.Api.Tests -c Release --no-build
dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build
dotnet test --project tests/Jornada.Modules.Platform.Tests -c Release --no-build
dotnet test --project tests/Jornada.Application.Tests -c Release --no-build
for c in RequestEndpointsTests RequestSchemaTests MigrationsModelTests RlsCoverageTests AppendOnlyTests DatabasePermissionsTests Tst050Tests \
  ArcoAccessExportTests ApprovalInboxTests ApprovalDecisionTests ApprovalApplicationTests ApprovalManagerChangeTests ApprovalDelegationEndpointsTests; do
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.$c"
done
python3 tools/check_expand_contract.py --base origin/main --head HEAD
```

La parte 4d-2 agrega una operación que escribe y no tiene migración: `openapi/v1.json` se regenera al compilar `Jornada.Api`, el cliente con Orval, TST-050 llama la operación nueva y la matriz no cambia. Con Docker, por clase (nunca la suite completa):

```bash
pnpm install --frozen-lockfile --offline && pnpm --filter @jornada/api-client generate
pnpm --filter @jornada/api-client typecheck && pnpm --filter @jornada/api-client lint && pnpm --filter @jornada/api-client test
pnpm --filter @jornada/web typecheck
dotnet test --project tests/Jornada.Modules.Requests.Tests -c Release --no-build
dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build
dotnet test --project tests/Jornada.Api.Tests -c Release --no-build
for c in ApprovalReassignTests Tst050Tests ApprovalInboxTests ApprovalDecisionTests ApprovalManagerChangeTests ApprovalDelegationEndpointsTests; do
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.$c"
done
python3 tools/check_expand_contract.py --base 0d3b1092 --head HEAD
```

La parte 4g-1 solo cambia la web y sus textos, sin API, contrato, cliente ni migración:

```bash
pnpm install --frozen-lockfile --offline
pnpm --filter @jornada/web typecheck && pnpm --filter @jornada/web lint && pnpm --filter @jornada/web test
pnpm --filter @jornada/i18n typecheck && pnpm --filter @jornada/i18n test
npx --no-install prettier --check apps/web/src/app/App.tsx apps/web/src/pages/structure packages/i18n/src/es-MX.ts docs/development/blk-f2-004-solicitudes-y-aprobaciones.md
python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py && python3 tools/check_banned_packages.py
```

Las partes 4f-1a y 4f-1b solo cambian la web y sus textos, y 4f-1a también el recorrido E2E, sin API, contrato, cliente ni migración. Con Node 22, `src/pages/verify/zip.test.ts > Deflate with bytes after its end` falla siempre (el repositorio pide Node 24); es la única que se ignora. El paso 19 del E2E necesita la API, Identity y la base, así que corre en CI:

```bash
pnpm install --frozen-lockfile --offline
pnpm --filter @jornada/web typecheck && pnpm --filter @jornada/web lint && pnpm --filter @jornada/web test
pnpm --filter @jornada/i18n typecheck && pnpm --filter @jornada/i18n lint && pnpm --filter @jornada/i18n test
pnpm --filter @jornada/e2e typecheck && pnpm --filter @jornada/e2e lint
npx --no-install prettier --check apps/web/src/app apps/web/src/pages/approvals packages/i18n/src/es-MX.ts tests/e2e/specs/web-admin.spec.ts docs/development/blk-f2-004-solicitudes-y-aprobaciones.md
python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py && python3 tools/check_banned_packages.py
```

La parte 4f-2 agrega una lectura, sin migración: `openapi/v1.json` se regenera al compilar `Jornada.Api`, el cliente con Orval, TST-050 llama la operación nueva y la matriz no cambia. Con Docker, por clase (nunca la suite completa):

```bash
dotnet build Jornada.slnx -c Release -warnaserror
pnpm install --frozen-lockfile --offline && pnpm --filter @jornada/api-client generate
pnpm --filter @jornada/api-client typecheck && pnpm --filter @jornada/api-client lint && pnpm --filter @jornada/api-client test
pnpm --filter web run typecheck
dotnet test --project tests/Jornada.Modules.Requests.Tests -c Release --no-build
dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build
dotnet test --project tests/Jornada.Api.Tests -c Release --no-build
for c in ApprovalDetailTests Tst050Tests ApprovalInboxTests ApprovalDecisionTests ApprovalReassignTests ApprovalManagerChangeTests \
  ApprovalDelegationEndpointsTests; do
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.$c"
done
dotnet format whitespace Jornada.slnx --verify-no-changes --include $(git diff --name-only a4d7168d..HEAD -- '*.cs')
npx --no-install prettier --check docs/development/blk-f2-004-solicitudes-y-aprobaciones.md
python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F2-004] Detalle de un paso de aprobación en la API (4f-2)"
python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py && python3 tools/check_banned_packages.py
python3 tools/check_expand_contract.py --base origin/main --head HEAD
```

Resultado en esta rama: la compilación, sin advertencias; `Jornada.Modules.Requests.Tests` 232, `Jornada.ArchitectureTests` 241 y `Jornada.Api.Tests` 313; de integración, `ApprovalDetailTests` 4, `Tst050Tests` 4, `ApprovalInboxTests` 5, `ApprovalDecisionTests` 4, `ApprovalReassignTests` 5, `ApprovalManagerChangeTests` 2 y `ApprovalDelegationEndpointsTests` 6; el cliente (typecheck, lint y 61 pruebas) y el typecheck de la web; el formato, prettier y los cinco gates. Todo en verde.

La parte 4g-2 solo cambia la web, sus textos y el recorrido E2E, sin API, contrato, cliente ni migración. Con Node 22, `zip.test.ts > Deflate with bytes after its end` falla siempre (el repositorio pide Node 24). El paso de las delegaciones del E2E necesita la API, Identity y la base, así que corre en CI:

```bash
pnpm install --frozen-lockfile --offline
pnpm --filter @jornada/web typecheck && pnpm --filter @jornada/web lint && pnpm --filter @jornada/web test
pnpm --filter @jornada/i18n typecheck && pnpm --filter @jornada/i18n lint && pnpm --filter @jornada/i18n test
pnpm --filter @jornada/e2e typecheck && pnpm --filter @jornada/e2e lint
npx --no-install prettier --check apps/web/src/app/App.tsx apps/web/src/pages/structure packages/i18n/src/es-MX.ts tests/e2e/specs/web-admin.spec.ts \
  docs/development/blk-f2-004-solicitudes-y-aprobaciones.md
python3 tools/check_conventional_commits.py --base b95cd4fb --head HEAD --pr-title "[BLK-F2-004] Alta de una delegación en la web (4g-2)"
python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py && python3 tools/check_banned_packages.py
```

Resultado en esta rama: el typecheck y el lint de la web; `pages/structure` 100 pruebas (19 de `NewDelegation.test.tsx` y 17 de `Delegations.test.tsx`) y `pages/approvals` 57; la suite de la web, 1 913 en verde y 1 en rojo, la de `zip.test.ts` con Node 22; `@jornada/i18n` (typecheck, lint y 12 pruebas); el typecheck y el lint de `@jornada/e2e`; prettier y los cuatro gates. El E2E no corrió aquí: necesita todos los hosts del recorrido (SQL Server, el migrador, Identity, la API, el Worker y la siembra de `Jornada.E2E.Seed`), como en `ci-frontend.yml`, y corre en CI.

La parte 4f-3a-1 solo cambia la web, sus textos y el paso 13 del recorrido E2E, sin API, contrato, cliente ni migración. Con Node 22, `zip.test.ts > Deflate with bytes after its end` falla siempre (el repositorio pide Node 24):

```bash
pnpm install --frozen-lockfile --offline
pnpm --filter @jornada/web typecheck && pnpm --filter @jornada/web lint && pnpm --filter @jornada/web test
pnpm --filter @jornada/i18n typecheck && pnpm --filter @jornada/i18n lint && pnpm --filter @jornada/i18n test
pnpm --filter @jornada/e2e typecheck && pnpm --filter @jornada/e2e lint
npx --no-install prettier --check apps/web/src/app/App.tsx apps/web/src/pages/approvals packages/i18n/src/es-MX.ts \
  tests/e2e/specs/web-jornada.spec.ts docs/development/blk-f2-004-solicitudes-y-aprobaciones.md
python3 tools/check_conventional_commits.py --base dfe00119 --head HEAD \
  --pr-title "[BLK-F2-004] Detalle de solo lectura de un paso de aprobación en la web (4f-3a-1)"
python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py && python3 tools/check_banned_packages.py
```

Resultado en esta rama: el typecheck y el lint de la web; `pages/approvals` 87 pruebas (16 de `ApprovalStep.test.tsx`, 44 de `approvals.test.ts` y 27 de `Approvals.test.tsx`); la suite de la web, 1 944 en verde y 1 en rojo, la de `zip.test.ts` con Node 22; `@jornada/i18n` (typecheck, lint y 12 pruebas); el typecheck y el lint de `@jornada/e2e`; prettier y los cuatro gates. El E2E no corrió aquí: necesita todos los hosts del recorrido (SQL Server, el migrador, Identity, la API, el Worker y la siembra de `Jornada.E2E.Seed`), como en `ci-frontend.yml`, y corre en CI.

La parte 4f-3a-2 también solo cambia la web, sus textos y el paso 13 del recorrido E2E, sin API, contrato, cliente ni migración. Los mismos comandos, con su base y su título:

```bash
pnpm --filter @jornada/web typecheck && pnpm --filter @jornada/web lint && pnpm --filter @jornada/web test
pnpm --filter @jornada/i18n typecheck && pnpm --filter @jornada/i18n lint && pnpm --filter @jornada/i18n test
pnpm --filter @jornada/e2e typecheck && pnpm --filter @jornada/e2e lint
npx --no-install prettier --check apps/web/src/pages/approvals packages/i18n/src/es-MX.ts tests/e2e/specs/web-jornada.spec.ts \
  docs/development/blk-f2-004-solicitudes-y-aprobaciones.md
python3 tools/check_conventional_commits.py --base origin/main --head HEAD \
  --pr-title "[BLK-F2-004] Decidir desde el detalle de un paso en la web (4f-3a-2)"
python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py && python3 tools/check_banned_packages.py
```

Resultado en esta rama: el typecheck y el lint de la web; `pages/approvals` 102 pruebas (31 de `ApprovalStep.test.tsx`, 44 de `approvals.test.ts` y 27 de `Approvals.test.tsx`); la suite de la web, 1 959 en verde y 1 en rojo, la de `zip.test.ts` con Node 22; `@jornada/i18n` (typecheck, lint y 12 pruebas); el typecheck y el lint de `@jornada/e2e`; prettier y los cuatro gates. El E2E no corrió aquí: necesita todos los hosts del recorrido (SQL Server, el migrador, Identity, la API, el Worker y la siembra de `Jornada.E2E.Seed`), como en `ci-frontend.yml`, y corre en CI.

La parte 4f-3b-1 solo cambia la web y sus textos, sin API, contrato, cliente, migración ni recorrido E2E. Con Node 22, `zip.test.ts > Deflate with bytes after its end` falla siempre (el repositorio pide Node 24):

```bash
pnpm --filter @jornada/web typecheck && pnpm --filter @jornada/web lint && pnpm --filter @jornada/web test
pnpm --filter @jornada/i18n typecheck && pnpm --filter @jornada/i18n lint && pnpm --filter @jornada/i18n test
npx --no-install prettier --check apps/web/src/pages/approvals packages/i18n/src/es-MX.ts docs/development/blk-f2-004-solicitudes-y-aprobaciones.md
python3 tools/check_conventional_commits.py --base origin/main --head HEAD \
  --pr-title "[BLK-F2-004] Aprobar con otro valor una corrección en la web (4f-3b-1)"
python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py && python3 tools/check_banned_packages.py
```

Resultado en esta rama: el typecheck y el lint de la web; `pages/approvals` 137 pruebas (49 de `ApprovalStep.test.tsx`, 47 de `approvals.test.ts`, 27 de `Approvals.test.tsx` y 14 de `counterProposal.test.ts`); la suite de la web, 1 992 en verde y 1 en rojo, la de `zip.test.ts` con Node 22; `@jornada/i18n` (typecheck, lint y 12 pruebas); prettier y los cuatro gates. El recorrido E2E no cambia en esta parte.

**4h-1** (contra `main` en `07d49c8b`; Docker para las de integración):

```bash
export PATH=$HOME/.dotnet:$PATH
dotnet restore Jornada.slnx
dotnet build Jornada.slnx -c Release --no-restore -warnaserror
dotnet format Jornada.slnx --verify-no-changes --no-restore --include <archivos .cs tocados, sin las migraciones>
for p in Jornada.Modules.Requests.Tests Jornada.Api.Tests Jornada.ArchitectureTests Jornada.Modules.Compliance.Tests Jornada.Repo.Tests; do
  dotnet test --project tests/$p -c Release --no-build
done
dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- \
  --filter-class Jornada.IntegrationTests.ApprovalRouteSchemaTests --filter-class Jornada.IntegrationTests.MigrationsModelTests \
  --filter-class Jornada.IntegrationTests.RlsCoverageTests --filter-class Jornada.IntegrationTests.AppendOnlyTests \
  --filter-class Jornada.IntegrationTests.DatabasePermissionsTests --filter-class Jornada.IntegrationTests.RetentionInventoryTests \
  --filter-class Jornada.IntegrationTests.ApprovalStepSchemaTests --filter-class Jornada.IntegrationTests.ApprovalDelegationSchemaTests \
  --filter-class Jornada.IntegrationTests.ApprovalEscalationSchemaTests --filter-class Jornada.IntegrationTests.ApprovalInboxTests \
  --filter-class Jornada.IntegrationTests.ApprovalDecisionTests --filter-class Jornada.IntegrationTests.ApprovalManagerChangeTests \
  --filter-class Jornada.IntegrationTests.ApprovalReassignTests --filter-class Jornada.IntegrationTests.ApprovalDetailTests \
  --filter-class Jornada.IntegrationTests.ApprovalApplicationTests --filter-class Jornada.IntegrationTests.ArcoAccessExportTests
python3 tools/check_banned_packages.py && python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py
python3 tools/check_expand_contract.py --base origin/main --head HEAD
python3 tools/check_conventional_commits.py --base origin/main --head HEAD
```

Resultado en esta rama: la compilación sin advertencias; `dotnet format` sin cambios en los archivos tocados (este PR ordena los `using` de `RequestsDbContext.cs`, que ya venían desordenados en `main`); `Jornada.Modules.Requests.Tests` 284, `Jornada.Api.Tests` 316, `Jornada.ArchitectureTests` 241, `Jornada.Modules.Compliance.Tests` 503 y `Jornada.Repo.Tests` 42; las 16 clases de integración, 122 casos; los gates sin hallazgos (una migración nueva, solo _expand_). Sin cambios en la web, el contrato ni los clientes.

**4h-2a** (contra `main` en `55113976`; Docker para las de integración):

```bash
export PATH=$HOME/.dotnet:$PATH
dotnet restore Jornada.slnx --locked-mode
dotnet build Jornada.slnx -c Release --no-restore -warnaserror   # regenera openapi/v1.json
dotnet format Jornada.slnx --verify-no-changes --no-restore --include <archivos .cs tocados>
for p in Jornada.Modules.Requests.Tests Jornada.Api.Tests Jornada.ArchitectureTests; do
  dotnet test --project tests/$p -c Release --no-build
done
dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build
pnpm install --frozen-lockfile && pnpm --filter @jornada/api-client generate
pnpm -r typecheck && pnpm -r lint && pnpm run format:check && pnpm -r test
python3 tools/check_banned_packages.py && python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py
python3 tools/check_expand_contract.py --base origin/main --head HEAD
python3 tools/check_conventional_commits.py --base origin/main --head HEAD
python3 -m pytest -q tools/tests
python3 docs/normative/v0.4/tools/validate_contracts.py
```

Resultado en esta rama: la compilación sin advertencias; `dotnet format` sin cambios en los archivos tocados (en toda la solución reporta el orden de `using` y un `RS0030` en archivos que este PR no toca, igual que en `main`); `Jornada.Modules.Requests.Tests` 290, `Jornada.Api.Tests` 319 (con `OpenApiDocumentTests`), `Jornada.ArchitectureTests` 241; la integración completa 1 522 de 1 523, y el caso que falló (`AuditChainTests`, un error de transporte de SQL Server mientras otra compilación corría en paralelo) pasó al repetirlo junto con `ApprovalRouteEndpointsTests` y `Tst050Tests` (15 de 15); el cliente regenerado sin diferencias al repetir, `typecheck`, `lint` y `format:check` limpios, `@jornada/api-client` 61; en `apps/web`, 1 998 de 1 999: falla `src/pages/verify/zip.test.ts` ("Deflate with bytes after its end"), que este PR no toca y depende del `zlib` de Node (aquí 22.23; el repositorio pide 24); los gates de `tools/` en verde, `tools/tests` 193 y `VALIDATION_OK`.

**4h-2b-1** (contra `main` en `7c46e05f`; Docker para las de integración; Node 24 para el cliente):

```bash
export PATH=$HOME/.dotnet:$PATH
dotnet restore Jornada.slnx --locked-mode
dotnet build Jornada.slnx -c Release --no-restore -warnaserror   # regenera openapi/v1.json
dotnet format Jornada.slnx --verify-no-changes --no-restore
for p in Jornada.Modules.Requests.Tests Jornada.Api.Tests Jornada.ArchitectureTests Jornada.Modules.Platform.Tests Jornada.SharedKernel.Tests Jornada.Repo.Tests; do
  dotnet test --project tests/$p -c Release --no-build
done
dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- \
  --filter-class Jornada.IntegrationTests.ApprovalPreviewTests --filter-class Jornada.IntegrationTests.ApprovalRouteEndpointsTests \
  --filter-class Jornada.IntegrationTests.Tst050.Tst050Tests --filter-class Jornada.IntegrationTests.ApprovalRouteSchemaTests \
  --filter-class Jornada.IntegrationTests.DatabasePermissionsTests --filter-class Jornada.IntegrationTests.RlsCoverageTests
pnpm install --frozen-lockfile && pnpm --filter @jornada/api-client generate
pnpm -r typecheck && pnpm run format:check && pnpm --filter @jornada/api-client lint && pnpm --filter @jornada/api-client test
python3 tools/check_banned_packages.py --require-assets && python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py
python3 tools/check_expand_contract.py --base origin/main --head HEAD
python3 tools/check_conventional_commits.py --base origin/main --head HEAD
```

Resultado en esta rama: la compilación sin advertencias ni errores; `restore --locked-mode` limpio con los `packages.lock.json` actualizados por la referencia nueva; `dotnet format` sin hallazgos en los archivos tocados (en toda la solución reporta 232, el orden de `using` y un `RS0030`, en archivos que este PR no toca); `Jornada.Modules.Requests.Tests` 295, `Jornada.Api.Tests` 319 (con `OpenApiDocumentTests`), `Jornada.ArchitectureTests` 241 (con SEC-047 R8: el motivo de la señal 1911 es una enumeración), `Jornada.Modules.Platform.Tests` 477, `Jornada.SharedKernel.Tests` 425 y `Jornada.Repo.Tests` 42; integración: `ApprovalPreviewTests` y `ApprovalRouteEndpointsTests` 4 de 4, y `Tst050Tests`, `ApprovalRouteSchemaTests`, `DatabasePermissionsTests` y `RlsCoverageTests` 19 de 19; con la aplicación de `PA-F2-004-55` a `PA-F2-004-57`, `ApprovalPreviewTests`, `ApprovalRouteEndpointsTests`, `ApprovalRouteSchemaTests` y `Tst050Tests` 13 de 13 (`ApprovalPreviewTests` 3); el cliente regenerado, `typecheck` de todo el espacio de trabajo, `format:check`, el `lint` y las 61 pruebas de `@jornada/api-client` limpios; los gates de `tools/` en verde. La suite de integración completa no se corrió en esta parte.

**4h-2b-2** (contra `main` en `b58fff32`; Docker para las de integración):

```bash
export PATH=$HOME/.dotnet:$PATH
dotnet restore Jornada.slnx
dotnet build Jornada.slnx -c Release --no-restore -warnaserror   # regenera openapi/v1.json
dotnet ef migrations add ApprovalStepDueAtNullable --project src/Modules/Requests/Jornada.Modules.Requests \
  --startup-project tests/Jornada.IntegrationTests --context RequestsDbContext --output-dir Persistence/Migrations --configuration Release   # luego internal
dotnet format Jornada.slnx --verify-no-changes --no-restore --include <archivos .cs tocados>
for p in Jornada.Modules.Requests.Tests Jornada.Modules.Platform.Tests Jornada.Api.Tests Jornada.ArchitectureTests Jornada.SharedKernel.Tests Jornada.Repo.Tests; do
  dotnet test --project tests/$p -c Release --no-build
done
dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class Jornada.IntegrationTests.SeedApprovalRoutesJobTests \
  --filter-class Jornada.IntegrationTests.ApprovalInboxTests --filter-class Jornada.IntegrationTests.ApprovalPreviewTests ...   # las 47 clases de §13
dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class Jornada.IntegrationTests.Tst050.Tst050Tests
pnpm install --frozen-lockfile && pnpm --filter @jornada/api-client generate
pnpm -r typecheck && pnpm -r lint && pnpm run format:check && pnpm --filter @jornada/api-client test && pnpm --filter web exec vitest run
python3 tools/check_banned_packages.py --require-assets && python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py
python3 tools/check_expand_contract.py --base origin/main --head HEAD
python3 tools/check_conventional_commits.py --base origin/main --head HEAD
```

Resultado en esta rama: la compilación sin advertencias ni errores; `dotnet format` sin hallazgos en los 17 archivos `.cs` tocados (sin las migraciones generadas); `Jornada.Modules.Requests.Tests` 299, `Jornada.Modules.Platform.Tests` 477, `Jornada.Api.Tests` 319 (con `OpenApiDocumentTests`), `Jornada.ArchitectureTests` 241, `Jornada.SharedKernel.Tests` 425 y `Jornada.Repo.Tests` 42; integración: 312 de 312 en las 47 clases de §13 y `Tst050Tests` 4 de 4; el cliente regenerado, `typecheck` y `lint` de todo el espacio de trabajo y `format:check` limpios; `@jornada/api-client` 61; en `apps/web`, 2 001 de 2 002: falla `src/pages/verify/zip.test.ts` ("Deflate with bytes after its end"), que este PR no toca y depende del `zlib` de Node (aquí 22.23; el repositorio pide 24), como en 4h-2a; los gates de `tools/` en verde (`check_expand_contract.py`: el `AlterColumn` a `NULL` es aditivo). La suite de integración completa no se corrió en esta parte.

Con el MINOR 5057863254 de #538: la compilación de la solución sin advertencias ni errores, `dotnet format` sin hallazgos en `SeedApprovalRoutesJobTests.cs`, `SeedApprovalRoutesJobTests` 2 de 2 y la mutación M12 en rojo (§13).

**4h-2b-3a** (contra `main` en `4c610b7e`; Docker para las de integración):

```bash
export PATH=$HOME/.dotnet:$PATH
dotnet restore Jornada.slnx --locked-mode
dotnet build Jornada.slnx -c Release --no-restore -warnaserror
dotnet ef migrations add AddTenantProvisioning --project src/Modules/Platform/Jornada.Modules.Platform \
  --startup-project tests/Jornada.IntegrationTests --context PlatformDbContext --output-dir Persistence/Migrations --configuration Release   # luego internal
dotnet format <proyecto> --verify-no-changes --no-restore --include <archivos .cs tocados>
for p in Jornada.Modules.Platform.Tests Jornada.Modules.Requests.Tests Jornada.Modules.Compliance.Tests Jornada.Api.Tests Jornada.ArchitectureTests Jornada.Repo.Tests; do
  dotnet test --project tests/$p -c Release --no-build
done
dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class Jornada.IntegrationTests.TenantProvisioningTests \
  --filter-class Jornada.IntegrationTests.SeedApprovalRoutesJobTests ...   # las 21 clases de §13
python3 tools/check_banned_packages.py --require-assets && python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py
python3 tools/check_expand_contract.py --base origin/main --head HEAD
python3 tools/check_conventional_commits.py --base origin/main --head HEAD
```

Resultado en esta rama: la compilación sin advertencias ni errores; `dotnet format` sin hallazgos en los archivos `.cs` tocados (sin las migraciones generadas; en los proyectos completos de Compliance, de integración y de la API reporta hallazgos en archivos que este PR no toca); `Jornada.Modules.Platform.Tests` 480, `Jornada.Modules.Requests.Tests` 299, `Jornada.Modules.Compliance.Tests` 503, `Jornada.Api.Tests` 320, `Jornada.ArchitectureTests` 241 y `Jornada.Repo.Tests` 42; integración: 155 de 155 en las 21 clases de §13 (`TenantProvisioningTests` 9 de 9) y las 7 mutaciones en rojo; los gates de `tools/` en verde (`check_expand_contract.py`: la tabla nueva es aditiva). La suite de integración completa y la web no se corrieron en esta parte (la web no cambia).

**4h-2b-3b** (contra `main` en `29136e01`; Docker para las de integración; Node 24 para el cliente):

```bash
export PATH=$HOME/.dotnet:$PATH
dotnet build Jornada.slnx -warnaserror                      # regenera openapi/v1.json
dotnet format Jornada.slnx --verify-no-changes --include <archivos .cs tocados>
for p in Jornada.Modules.Requests.Tests Jornada.Modules.Platform.Tests Jornada.Modules.Compliance.Tests Jornada.Api.Tests Jornada.ArchitectureTests Jornada.Repo.Tests; do
  dotnet test --project tests/$p --no-build
done
dotnet test --project tests/Jornada.IntegrationTests --no-build --filter-class Jornada.IntegrationTests.ApprovalRoutesReadinessTests ...   # las 17 clases de §13
PATH=/opt/node24/bin:$PATH pnpm install --frozen-lockfile && pnpm --filter @jornada/api-client generate
pnpm --filter @jornada/api-client typecheck && pnpm --filter @jornada/api-client test && pnpm --filter web typecheck
python3 tools/check_banned_packages.py && python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py
python3 tools/check_conventional_commits.py --base origin/main --head HEAD
```

Resultado en esta rama: la compilación de la solución sin advertencias ni errores; `dotnet format` sin hallazgos en los archivos `.cs` tocados; `Jornada.Modules.Requests.Tests` 300, `Jornada.Modules.Platform.Tests` 481, `Jornada.Modules.Compliance.Tests` 503, `Jornada.Api.Tests` 320, `Jornada.ArchitectureTests` 241 y `Jornada.Repo.Tests` 42; integración: 130 de 130 en las 17 clases de §13 (`ApprovalRoutesReadinessTests` 2 de 2) y las mutaciones de §13 en rojo; el cliente regenerado (solo descripciones) con su typecheck y sus 61 pruebas, y el typecheck de la web; los gates de `tools/` en verde (sin migración: `check_expand_contract.py` no tiene qué revisar). La suite de integración completa y las pruebas de la web no se corrieron (la web no cambia).

## 19. Rollback

- **4a:** revertir el PR. No hay migración, endpoint, job ni mensaje: nada en tiempo de ejecución usa todavía el núcleo, y el proyecto de pruebas sale de la solución con él.
- **4b:** las tablas están vacías y nada en tiempo de ejecución las usa. Si la migración no se aplicó en ningún ambiente, revertir el PR. Si ya se aplicó, revertir solo el código y dejar la migración y las dos líneas de `db/security/table-classes.json`: el código N-1 no conoce las tablas (_expand_), y una tabla en la base que `table-classes.json` no clasifica hace fallar el gate del migrador. Quitarlas de verdad es una migración nueva con `DropTable` y `DropUniqueConstraint` y la marca `// expand-contract: contract after …`, y después las dos líneas de clase y las dos del inventario.
- **4d-1:** revertir el PR. No hay migración ni endpoint, y el estado `Superseded` ya estaba en el `CHECK` de 19h, así que los pasos reemplazados se quedan como están: el reemplazo es el paso pendiente de su sujeto y se decide como cualquier otro. Los `ManagerChangedV1` que sigan en el outbox sin entregar quedan desconocidos para el worker y se reintentan hasta envenenarse; para evitarlo, se entregan antes de desplegar la reversión o se declara el evento sin consumidor (`AddIntegrationEventWithoutConsumer`) mientras se vacía.
- **4c-1:** revertir el PR. No hay migración. Las delegaciones que la API haya creado se quedan en `req.ApprovalDelegation`: nada las aplica hasta 4c-2, y los handlers de 33i-1e-3 las siguen entregando en el acceso ARCO. Sus entradas de auditoría se quedan (append-only). `openapi/v1.json`, el cliente de la API y los casos de TST-050 vuelven con la reversión. Los MINOR solo cambian la lectura de `SubjectKindsJson` (que vuelve a lanzar con un sustituto suelto, sin dañar nada), pruebas y textos.
- **4e-1:** las dos tablas están vacías y nada en tiempo de ejecución las usa. Si la migración no se aplicó en ningún ambiente, revertir el PR. Si ya se aplicó, revertir solo el código y dejar la migración, las dos líneas de `db/security/table-classes.json` y las dos del inventario: una tabla en la base que `table-classes.json` no clasifica hace fallar el gate del migrador, y el gate de D56 no admite una línea `Future` (`StorePending`) de una tabla que ya existe. Quitarlas de verdad es una migración nueva con `DropTable` (primero `req.RequestEvent`, por su llave foránea) y la marca `// expand-contract: contract after …`, y después las líneas de clase y de inventario.
- **4e-2a:** revertir el PR. Las lecturas no escriben nada, y `openapi/v1.json`, el cliente de la API y los casos de TST-050 vuelven con la reversión. La migración `RequestEventApproverRows` solo estrecha dos `CHECK` de una tabla vacía: si ya se aplicó, se puede dejar (el código N-1 no escribe `req.RequestEvent`, y la regla nueva es la que la máquina de 4e-1 ya cumple), o deshacer con una migración nueva que vuelva a los `CHECK` de 4e-1, como su `Down`.
- **4e-2b:** revertir el PR. No hay migración. La matriz vuelve a la versión 10 y el migrador vuelve a sincronizar `plat.RolePermission`, así que nadie conserva `Request.Cancel` ni `Request.Revoke`. Las cancelaciones y revocaciones ya escritas se quedan: sus eventos en `req.RequestEvent` y sus entradas de auditoría son append-only, y la proyección en `req.Request` sigue siendo la que la máquina dejó. El código N-1 las lee sin cambios, salvo que el acceso ARCO vuelve a retener la carga `{"reasonCode":"…"}` de un `Revoked` con su marca, y el detalle deja de mostrar el código. `openapi/v1.json`, el cliente de la API y los casos de TST-050 vuelven con la reversión.
- **4d-2:** revertir el PR. No hay migración y la matriz no cambia. Los pasos ya reasignados se quedan: el viejo `Superseded` y el nuevo pendiente, que el código N-1 sigue leyendo y decidiendo como cualquier otro. Un paso de RH lo decide RH del alcance (A-4). Un paso `SpecificUser` vuelve a no verse en la bandeja de su usuario ni a poder decidirlo él, y solo RH del alcance o el administrador lo resuelven, como en 19h. Las entradas `ApprovalStepReassigned` se quedan (append-only). `openapi/v1.json`, el cliente de la API y el caso de TST-050 vuelven con la reversión.
- **4g-1:** revertir el PR. Solo cambia la web: la pestaña, su ruta, sus textos y sus pruebas. Las delegaciones que se terminaron desde la web se quedan terminadas, con su auditoría (append-only), como si se hubieran terminado por la API, y se siguen leyendo y terminando por ella.
- **4f-1a:** revertir el PR. Solo cambia la web: la entrada del menú, la página, sus textos, sus pruebas y el paso 19 del recorrido E2E. La página solo lee la bandeja, así que no deja nada que deshacer.
- **4f-1b:** revertir el PR. Vuelve la bandeja de solo lectura de 4f-1a, con su aviso. Las decisiones tomadas desde la web se quedan, con su auditoría y su efecto en el sujeto (la corrección aplicada o rechazada), como si se hubieran tomado por la API, y se siguen tomando por ella. Un comentario guardado por un 401 vive solo en la pestaña de quien lo escribió y se va en 15 minutos o al cerrarla; sin 4f-1b nadie lo lee.
- **4f-2:** revertir el PR. Solo lee: no hay migración, la matriz no cambia y no escribe nada. La bandeja vuelve a su regla propia, con el mismo comportamiento. `openapi/v1.json`, el cliente de la API y el caso de TST-050 vuelven con la reversión. Si 4f-3a-1 ya se fusionó, se revierte antes, porque su detalle lee esta operación.
- **4g-2:** revertir el PR. Solo cambia la web: la página del alta, su ruta, el botón de la lista, sus textos, sus pruebas y el paso del recorrido E2E. Las delegaciones registradas desde la web se quedan, con su auditoría (append-only), como si se hubieran registrado por la API, y se siguen leyendo y terminando desde la pestaña de 4g-1. La región de la lista vuelve a llamarse "Resultado de terminar la delegación".
- **4f-3a-1:** revertir el PR. Solo cambia la web: la ruta del detalle, su página, "Ver más" y el foco de vuelta en la bandeja, sus textos, sus pruebas y el detalle en el paso 13 del recorrido E2E. Solo lee, así que no deja nada que deshacer. Si 4f-3a-2 ya se fusionó, se revierte antes, porque decide desde esta página.
- **4f-3a-2:** revertir el PR. Vuelve el detalle de solo lectura de 4f-3a-1, con "Ir a su tarjeta", y la bandeja con su propia lógica de decisión, que hace lo mismo. Las decisiones tomadas desde el detalle se quedan, con su auditoría y su efecto en el sujeto, como si se hubieran tomado desde la bandeja. Un comentario guardado por un 401 vive solo en la pestaña de quien lo escribió y se va en 15 minutos; la bandeja de 4f-1b lo sigue leyendo. El paso 13 del recorrido E2E vuelve a rechazar por la API, con "Ir a su tarjeta" en el detalle.
- **Correcciones de #492:** revertir el PR. Vuelve a borrarse el borrador de cualquier paso al decidir, y el `SUPUESTO` 131 vuelve a su texto anterior. No hay datos que deshacer: el borrador vive solo en la pestaña y se va en 15 minutos.
- **4f-3b-1:** revertir el PR. Solo cambia la web: el botón y el formulario del detalle, sus funciones, la decisión compartida, sus textos y sus pruebas. Vuelve el detalle de 4f-3a-2, con "Aprobar" y "Rechazar". Las contrapropuestas mandadas desde la web se quedan: la solicitud retirada, la corrección `PendingEmployee` ligada y su auditoría, como si se hubieran mandado por la API; el trabajador la sigue aceptando o rechazando. En la bandeja, un 400 vuelve a decir "no se pudo" con el código de soporte.
- **4h-1:** la tabla nace vacía y nada en tiempo de ejecución la usa: ningún host llama todavía a la siembra ni a la resolución, y el código de 19h no cambió. Si la migración no se aplicó en ningún ambiente, revertir el PR. Si ya se aplicó, revertir solo el código y dejar la migración, la línea de `db/security/table-classes.json` y la del inventario: una tabla en la base que `table-classes.json` no clasifica hace fallar el gate del migrador, y el gate de D56 pide clasificarla (_expand_; el código N-1 no la conoce). Para quitarla del todo, una migración nueva que la borre, con las dos líneas, en otro PR.
- **4h-2a:** revertir el PR. No hay migración ni cambio de la matriz. Las versiones que la API haya creado o cerrado se quedan en `req.ApprovalRoute` (contenido inmutable): nada las lee todavía para abrir un flujo (4i), y el código N-1 solo las lee con `ApprovalRouteCatalog.FindAsync`, que las acepta porque son canónicas. Sus entradas de auditoría se quedan (append-only). `openapi/v1.json`, el cliente de la API y los casos de TST-050 vuelven con la reversión. El MINOR solo estrecha la validación, que nadie usaba fuera de esta API.
- **4h-2b-1:** revertir el PR. No hay migración ni cambio de la matriz. El preview solo lee. Las versiones escritas con el primer día en la zona del tenant se quedan (contenido inmutable) y el código N-1 las lee igual: a lo más, una empezó un día antes de lo que la regla de 4h-2a habría pedido en otra zona de México, nunca hoy ni hacia atrás en la del tenant. `openapi/v1.json`, el cliente de la API, los `packages.lock.json` y el caso de TST-050 vuelven con la reversión; `ITenantTimeZones` no tiene otro consumidor.
- **4h-2b-2:** revertir el código. El trabajo recurrente `seed-approval-routes` queda registrado en el almacén de Hangfire sin su clase, así que se quita con `RemoveIfExists("seed-approval-routes")` o desde el panel de Hangfire; las rutas que sembró se quedan en `req.ApprovalRoute` (contenido inmutable): el código N-1 las lee igual, porque son las mismas que sembraría la siembra de 4h-1 con la fecha de alta. `ITenantTimeZones.FindCreatedAtAsync` no tiene otro consumidor. La migración, si ya se aplicó, se deja: la columna anulable no estorba al código N-1 mientras nada escriba un nulo (nada lo hace antes de 4i); volver a `NOT NULL` sería un _contract_ en otro PR, solo si no hay filas nulas. `openapi/v1.json`, el cliente, el texto "Sin vencimiento" y las pruebas vuelven con la reversión.
- **4h-2b-3a:** revertir el código. El trabajo recurrente `provision-tenants` queda registrado en el almacén de Hangfire sin su clase, así que se quita con `RemoveIfExists("provision-tenants")` o desde el panel. Los `TenantCreatedV1` que sigan en el outbox sin entregar quedan desconocidos para el worker N-1 y se reintentan hasta envenenarse; para evitarlo, se entregan antes de desplegar la reversión (el paso corre cada minuto y la entrega es inmediata) o se declara el evento sin consumidor mientras se vacía. Las rutas que sembró se quedan en `req.ApprovalRoute` (contenido inmutable): son las mismas que sembraría el job de cada hora, que sigue cubriendo los tenants nuevos. La migración, si ya se aplicó, se deja con su bloque de `060_platform.sql` y su línea del inventario: el código N-1 no conoce la tabla (_expand_); quitarla es una migración nueva con `DropTable` y la marca `// expand-contract: contract after …`, con el bloque y la línea, en otro PR.
- **4h-2b-3b:** revertir el PR. No hay migración, tabla, job ni evento nuevos: el puerto solo lee, el aviso 1916 desaparece y el preview vuelve a dar `assumptions` vacío sin ruta. Vuelve a poder crearse por la API una versión 1 de alcance `Tenant` antes de sembrar (el hueco de `SUPUESTO` 180); si se revierte, el job de cada hora sigue sembrando, y conviene revertir antes 4i si ya consulta el puerto. `openapi/v1.json` y el cliente vuelven con la reversión (solo descripciones).
- **4i-1:** con el interruptor apagado (el valor por defecto) nada en tiempo de ejecución escribe la tabla ni las columnas nuevas, así que revertir el código basta y la migración se queda (solo _expand_; el código N-1 no las conoce), con su línea de `db/security/table-classes.json` y la del inventario: una tabla que `table-classes.json` no clasifica hace fallar el gate del migrador. Si algún ambiente lo encendió: primero apagarlo (los mensajes pendientes se abren entonces como 19h, sin ruta congelada); las rutas congeladas y los pasos con instancia se quedan (append-only; el código N-1 lee y decide esos pasos sin mirar las columnas nuevas, y el acceso ARCO N-1 no entrega la tabla, que conviene revertir junto con su handler solo si no hay filas reales). Ningún paso lleva `DueAtUtc` nulo, así que la compuerta de `DueAtUtc` no se toca. `CorrectionPolicies` vuelve sin su campo opcional, que solo leía 4i-1. Quitar la tabla de verdad es una migración nueva de _contract_ en un PR posterior.

## 20. La ruta congelada al abrir un flujo (parte 4i-1)

**Qué entra** (§1, item 9; `SUPUESTO` 196). La primera de las tres partes de 4i: dónde se guarda la ruta congelada de un sujeto del puerto (resolución de `PA-F2-004-2`) y su escritura al abrir el flujo, con la compuerta de *readiness* de 4h-2b-3b y la contención de `PA-F2-004-59`, detrás de un interruptor apagado por defecto. Apagado, `OpenApprovalConsumer` hace lo de 19h sin cambios (las pruebas de 19h siguen igual). Encendido, a quién llega el paso tampoco cambia: se agrega la evidencia de con qué ruta y versión se abrió.

| Qué | Dónde | Cómo |
|---|---|---|
| Tabla | `Persistence/ApprovalRouteSnapshotRecord.cs`, `RequestsDbContext.ConfigureApprovalRouteSnapshot`, migración `20261230005651_ApprovalRouteSnapshots` (`internal`) | Las columnas de 06 con el bloque `[E]`; los `CHECK` que 06 escribe (versión de la ruta con sus dos columnas o ninguna, las cuatro causas, las columnas de la causa por `Cause`), `RouteJson` objeto y actor del sistema; los tres UQ de 06 (el de `(TenantId, FlowInstanceId, Revision)` agrupado, el filtrado de la apertura y el de `CauseMessageId`) y un índice por sujeto. `AppendOnly` (`db/security/table-classes.json`, `TR_ApprovalRouteSnapshot_AppendOnly`); RLS por introspección (tiene `TenantId`) y el filtro de EF. Solo _expand_: una tabla y dos columnas anulables con su `CHECK` y su llave (`SUPUESTO` 188). |
| Paso | `Persistence/ApprovalStep.cs` | `FlowInstanceId` y `RouteRevision`, nulas en lo que no abre 4i-1. |
| Congelar | `Domain/Approvals/FrozenRouteJson.cs` (`RouteFreezing.BeforeCutover`, `FrozenRouteJson.Write`, `PolicyReferenceValue`) | Solo los niveles obligatorios, con `ApprovalRoutes.Freeze` de 4a; el texto canónico de `SUPUESTO` 189. Puro. |
| Apertura | `Approvals/OpenApprovalConsumer.cs` (`FreezeAsync`, 1917, 1918), `Approvals/ApprovalFlowOptions.cs`, `RequestsModule.AddRequestsWorker` | Con `Approvals:FreezeRoutes`: la fecha de creación en la zona del tenant, la *readiness* (si no, "aprovisionamiento pendiente", `SUPUESTO` 191), la versión más específica, la referencia con el criterio de 19h, la ruta congelada (revisión 0, `Opened`) y el paso con su instancia, en la transacción de la entrega. Nunca más de un nivel ni `NoticeOnly` (`SUPUESTO` 192 y 193). |
| Versión de la política | `Organization.Contracts/CorrectionPolicies.cs`, `Organization/Policies/CorrectionPolicyValues.cs` | `EmployeeRequestApproverValueId`, el `org.PolicyValue` que fija la clave (nulo con el valor por defecto). |
| ARCO (D56) | `Retention/RequestsHandlers.cs` (`ApprovalRouteSnapshotHandler`), `RequestsAccess.Record`, `PersonalDataInventory` | `Handled` en `Requests` desde esta parte, antes de que un ambiente lo encienda (`SUPUESTO` 194). |

**Compuertas.**

- **`DueAtUtc` nulo:** nada de 4i-1 escribe un nulo; una ruta `NoticeOnly` nunca abre (falla cerrada). La compuerta sigue igual, para la parte que habilite `NoticeOnly` y `MedicalLeave`.
- **Inventario de rutas** (`PA-F2-004-59`): 4i-1 no la satisface ni la necesita apagado. El interruptor no se enciende en un ambiente sin la evidencia del inventario de solo lectura de ese ambiente y sin 4i-2 (`SUPUESTO` 195). Esta parte no despliega nada ni usa credenciales.
- **Corte de 19h a 4i:** congela siempre como antes de la marca; no la lee.

**Pruebas.**

- `RouteFreezingTests` (7, nueva, unitaria): la ruta de una corrección con el jefe y la versión de la política, literal; sin jefe o con la clave en RH, RH del alcance con lo que la ruta pedía; un jefe que es quien pide sube (RN-201, A-1); un opcional activado no se aplica y `Leave` conserva sus dos obligatorios; lo que no empieza con los obligatorios o una referencia sin su valor se rechaza; el texto de un usuario específico y del aviso sin escalamiento; el interruptor apagado por defecto.
- `ApprovalDelegationAccessTests` (+1): lo que entrega el acceso de una ruta congelada, sin la ruta. `RequestsAccessTests` y `RequestsHandlersTests` (el paso entrega su instancia y su revisión; siete handlers). `PersonalDataInventoryTests` (la línea nueva). `Jornada.Modules.Requests.Tests` pasa de 303 a 311.
- `ApprovalRouteSnapshotTests` (3, nueva, SQL Server en Testcontainers; aquí solo compila): (1) las formas de 06 y 8 rechazadas con 547, el UQ con 2627, la llave del paso por revisión y por tenant y el `CHECK` de las dos columnas, el trigger y la clase; (2) los dos roles insertan y no actualizan ni borran (229), el dueño tampoco (51000), A no escribe una de B (33504) y ni B ni una conexión sin contexto la ven; (3) de punta a punta con la API real: sin sembrar, las dos aperturas esperan (1917, sin escribir, sin procesar); con las series desde el 16-ene, la corrección del 15 sigue esperando (1918) aunque el reloj ya sea el 17, y la del 17 se congela con la versión sembrada y el jefe, y su paso lleva la instancia y la revisión 0; el mismo mensaje otra vez y en el outbox de B no agregan nada; el acceso de Ana entrega su ruta y el de Bruno nada; apagado, la del 15 se abre como 19h (RH, sin instancia, vence a las 48 h de su envoltura). Ningún registro lleva parámetros.
- En verde y sin cambios: `Jornada.ArchitectureTests` (241), `Jornada.Api.Tests` (320, con el gate de D56), `Jornada.Modules.Compliance.Tests` (503), `Jornada.Modules.Organization.Tests` (789) y `Jornada.Repo.Tests` (42); `dotnet build -warnaserror`, `dotnet format` y los gates de `tools/` (`check_expand_contract`, `check_rf_tests`, `check_sec_tests`, `check_banned_packages`).

**Sin acreditar:** RF-ADM-009, RN-200 de punta a punta y RN-205 (§16). Nada en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`.

**Tamaño de 4i-1,** contra `main` (`e7ea05bc`): unas 1 130 líneas agregadas a mano en `src/`, `tests/` y `db/` (unas 620 de código: 166 del consumidor, 135 de la congelación y su texto, 65 de la fila, 67 del contexto, 74 del acceso y su handler, 40 del interruptor, 38 de Organization y el resto de vocabulario, registro, clase e inventario; unas 510 de pruebas: 336 de integración y 175 unitarias), unas 60 de esta nota y lo generado por `dotnet ef`: 150 de la migración (solo se editaron la visibilidad y su comentario), 893 de su `Designer` y la instantánea. Sin cambios en la API, el contrato, el cliente ni la web.

**Rollback de 4i-1:** §19.
