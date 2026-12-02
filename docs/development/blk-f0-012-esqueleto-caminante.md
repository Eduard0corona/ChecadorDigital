# BLK-F0-012 · Esqueleto caminante: marcaje web mínimo de punta a punta

Plan: [10 §3.1, BLK-F0-012](../normative/v0.4/specs/10-plan-de-implementacion.md). Demuestra todas las capas juntas (web → API → SQL con RLS → despliegue → telemetría) antes de construir el dominio. Depende de BLK-F0-005, BLK-F0-007, BLK-F0-009 y BLK-F0-010.

"Terminado cuando" (10): E2E verde en CI y contra `dev`; prueba de aislamiento sobre `Punch`; despliegue automático tras merge.

Lo que necesita Azure (E2E contra `dev` y despliegue automático) espera la suscripción y cd-backend (BLK-F0-009). El resto se construye por partes:

| Parte | Qué | Estado |
|---|---|---|
| 12a-0 | Los módulos mapean sus endpoints sin conocer el host: la traducción de `Result` a Problem Details y los metadatos del contrato pasan a `Jornada.Infrastructure.Http` | Fusionado (Eduard0corona/ChecadorDigital#91) |
| 12a-1 | `time.Punch` provisional *append-only* con RLS, `POST /api/v1/punches` en línea sin verificación, `GET /api/v1/me/punches` y la prueba de aislamiento | Fusionado (Eduard0corona/ChecadorDigital#92) |
| 12a-2 | La siembra de desarrollo (la cuenta de E2E con el rol de trabajador), la página web con `PunchButton` y la prueba E2E en CI | Este PR |
| 12b | E2E contra `dev`, despliegue automático y la traza en Application Insights | Pendiente: Azure y BLK-F0-009 |

## Parte 12a-0

### El problema

`TimeTrackingModule.MapTimeTrackingEndpoints` existe desde BLK-F0-003 para que cada módulo mapee sus propios endpoints (05 §3.3: Minimal APIs agrupadas por módulo). Pero dos piezas que todo endpoint necesita estaban dentro de `Jornada.Api`, que un módulo no puede referenciar (05 §3.4, regla 1 de las pruebas de arquitectura):
- la traducción de un `Result` a la respuesta (`ToHttpResult`, `ToProblem`), que escribe el Problem Details con el código estable de 07 §1.3;
- `ContractExtensions`, los metadatos `x-rf` y `x-sec` que la prueba del documento OpenAPI exige en cada operación.

### La decisión

- **`Jornada.Infrastructure.Http`** (la capa de adaptadores, que los módulos sí pueden usar) recibe:
  - `ResultHttpExtensions` (`ToHttpResult`, `ToProblem`);
  - `ErrorResult`, el `IResult` de un error;
  - `IErrorResponseWriter`, quien escribe el error;
  - el registro `ContractExtensions`.
- **El Problem Details lo sigue escribiendo el host.** `ErrorResult` pide el `IErrorResponseWriter` registrado, y Jornada.Api registra `ProblemErrorResponseWriter`, que usa el mismo `ProblemResult`, `ProblemMapping` y normalizador de siempre. Sin un escritor registrado, un error falla con 500 en lugar de salir con una forma que el contrato no conoce.
- **`Jornada.Infrastructure` lleva el framework de ASP.NET Core**, igual que los módulos. Con eso sobra su referencia a `Microsoft.Extensions.Hosting.Abstractions`, que ya viene en el framework.
- **No es un building block nuevo.** 05 §3.4 solo admite SharedKernel, Application e Infrastructure en las referencias de un módulo, y el adaptador HTTP cabe en Infrastructure.

### Consecuencias

- `Jornada.DbMigrator` y la siembra de E2E heredan el framework de ASP.NET Core por su referencia a Infrastructure: sus contenedores (cd-backend) usan la imagen base de ASP.NET Core, como los demás hosts.
- `src/Modules/README.md` explica cómo un módulo declara y responde sus endpoints.

## Parte 12a-1

### Qué entrega

- **`time.Punch` provisional** (módulo TimeTracking, migración `InitialProvisionalPunch`):
  - Usa los nombres y el significado de 06 ENT-Punch, pero solo las columnas que el esqueleto puede llenar. La razón social, el centro, el folio, la verificación y el ledger necesitan BLK-F1-002, BLK-F1-003 y BLK-F1-005.
  - Clave primaria no agrupada, índice agrupado único `CIX_Punch (TenantId, EmployeeId, TrustedOccurredAtUtc, Id)` y `UQ_Punch_TenantId_ClientPunchId`, ambos con `FILLFACTOR = 90`, como en 06.
  - Las restricciones `CHECK` limitan la tabla a lo que el esqueleto registra: canal `Web`, en línea, hora `ServerReceipt` observada por el servidor (`ServerObserved`) e igual a la recepción. Ninguna fila puede presentar una hora estimada como observada (RN-007).
  - Clase `AppendOnly` en `db/security/table-classes.json`: `DENY UPDATE, DELETE` y el trigger. La RLS la cubre el migrador por introspección (filtro y tres bloqueos).
- **`POST /api/v1/punches`** (`Punch.Record`):
  - El sobre web de 07 §4 ("Web": sin dispositivo ni firma, el trabajador sale de la sesión y el reloj del navegador solo se guarda).
  - Responde 201 `Accepted`, 200 `Duplicate` con el marcaje original, 409 `ClientPunchIdConflict` sin datos del original (RN-023) y 400 con los campos inválidos.
  - La hora oficial es la recepción en el servidor, en UTC al milisegundo (RN-007, SEC-011).
  - Dos solicitudes simultáneas con la misma clave registran un solo marcaje: la que pierde la carrera choca con la UQ, EF vuelve a su *savepoint* y la solicitud responde con el marcaje de la otra (o 409 si es de otro trabajador).
  - `appVersion` solo admite ASCII imprimible: la columna es `varchar(32)` (06), y un carácter fuera de su página de códigos se guardaría cambiado, así que el reintento del mismo sobre ya no coincidiría.
- **`GET /api/v1/me/punches`** (`Punch.ViewOwn`):
  - Los marcajes propios, del más reciente al más antiguo.
  - Filtros `fromInstant` (incluido) y `toInstant` (excluido) sobre la hora oficial.
  - Páginas de 1 a 200 (50 por omisión) con cursor por llave, en el orden del índice agrupado.
  - Cada marcaje trae `local.captureTime`, la hora oficial en la zona IANA de captura (NodaTime, TZDB).
- **Pruebas**:
  - `PunchEndpointsTests`: el registro web con la hora del servidor, el duplicado y el conflicto por cada columna del sobre, la validación, las páginas, el aislamiento entre tenants y entre personas, y el *append-only*.
  - La carrera, forzada en cada corrida: con *Read Committed Snapshot* (activo por omisión en Azure SQL Database, 05 §11.3; las bases de prueba lo activan con `readCommittedSnapshot`), otra transacción inserta la misma clave sin confirmar. La búsqueda del handler no la ve, su inserción espera en la UQ y choca al confirmar la otra.
  - `TenantIsolationTests` (TST-049) incluye `time.Punch`.
  - TST-050 cubre las dos operaciones. Para una clave que acuña el cliente (`clientPunchId`), la suite de aislamiento comprueba que la clave que otro tenant ya usó está libre en el tenant del token: un marcaje nuevo, no el del otro tenant ni un 409 que revele que existe.

### Decisiones y `SUPUESTO:`

- **El trabajador es la persona** (`SUPUESTO:` hasta BLK-F1-002): `EmployeeId` guarda el valor del `UserId` de quien marca. No hay `org.Employee` todavía, y `IEmployeeScopeFilter` sigue cerrado. Nadie más que la persona puede leer esos marcajes: no hay endpoint de lectura de otros.
- **Solo el canal web.** Un sobre con `signature` responde 400: no hay dispositivos registrados con los que verificarlo (BLK-F1-011, BLK-F1-013), y 422 `PunchRejected` con `RejectedSubmission` llegan con BLK-F1-006.
- **El sobre del esqueleto rechaza (400) cualquier miembro que no guarda**: `evidence`, `comment`, `segmentKind`, `deviceId`, `employeeId`, `deviceSeq`, el resto de `time` o cualquier otro (`JsonUnmappedMemberHandling.Disallow`). Ignorarlos aceptaría con 201 algo que luego se pierde. El esqueleto no tiene verificación (10, "sin verificación"), y el texto libre y las coordenadas van en tablas suprimibles que crea BLK-F1-006.
- **RN-023 sin `EnvelopeSha256`.** El sobre web no tiene firma ni dispositivo, y como rechaza todo miembro que no guarda, lo que acepta son exactamente las columnas que guarda. Por eso comparar el trabajador y esas columnas (con el desplazamiento del reloj, no solo el instante) equivale a comparar el sobre. El hash del JCS llega con BLK-F1-003 y BLK-F1-006.
- **Sin `Location`** en el 201: `GET /punches/{punchId}` no existe hasta BLK-F1-006.
- **`x-rf` vacío**: el esqueleto todavía no cumple ningún criterio de aceptación de RF-MAR-001 ni de RF-MAR-013 (verificación, estado, comprobante, caché offline). BLK-F1-006 y BLK-F1-007 los declaran con las pruebas de sus CA (TST-090).
- **Respuesta parcial de `PunchSummary`.** Sin `status`, `verification`, `folio`, `fingerprint`, `workSite` ni la zona de referencia de `local`: el esqueleto no puede calcularlos sin inventarlos. En particular, la huella son los primeros caracteres del `entryHash` de la cadena (BLK-F1-003).

### Qué reemplaza BLK-F1-006

- La tabla `time.Punch` provisional. En el esquema definitivo, varias columnas que hoy no existen son `NOT NULL`: `EmployerId`, `WorkSiteId`, `Folio`, `LedgerSeq`, entre otras. BLK-F1-006 decide entre migrar las filas o eliminar la tabla en un PR *contract* (`check_expand_contract.py`). Las filas solo pueden venir de `dev` y de las pruebas: fuera de `dev` nadie tiene el rol de trabajador hasta que BLK-F1-002 dé de alta organizaciones.
- `RecordPunchCommand`, `RecordPunchValidator`, `RecordPunchHandler`, `ListMyPunchesQuery`, sus DTO y `PunchEndpoints`, por la tubería de 05 §7.1.
- Los esquemas `PunchSubmission`, `PunchEnvelope`, `EnvelopeTime`, `PunchSubmissionResult`, `PunchSummary`, `TimeBound`, `LocalTimes` y `PunchPage` crecen hasta los de 07; el cliente generado (`packages/api-client`) se regenera.

## Parte 12a-2

### Qué entrega

- **`PunchButton`** (`@jornada/ui-web`), el compuesto de 09 §2.4:
  - ancho completo, icono y verbo con los iconos de 09 §2.3 (entrada `log-in`, salida `log-out`, comida `utensils`; el fin de la comida, `coffee`);
  - 72 px la acción principal y 56 px la secundaria (tokens `punch` y `punch-secondary`), con el radio de 16 px;
  - deshabilitado con "Registrando…" y `aria-busy` desde el toque hasta el resultado, así que un segundo toque no envía nada (RF-MAR-005).
- **El inicio de la web** muestra, a quien puede marcar (`Punch.Record` en `session.permissions`), el panel de UX-010 hasta donde llega el esqueleto:
  - el estado del día ("Fuera de jornada", "Trabajando desde 09:02", "En comida desde 14:00"), tomado del **último marcaje sin cortar en la medianoche** (`GET /me/punches?limit=1`), así que un turno nocturno sigue ofreciendo su salida;
  - solo las acciones válidas de la secuencia (RF-MAR-004): la principal con `PunchButton` y, trabajando, "Iniciar comida" como secundaria;
  - los marcajes de hoy, con la hora oficial del servidor en la zona de captura (`TimeWithZone`);
  - el resultado en una región viva ("Listo: Entrada a las 09:02.").
  La API rechaza el marcaje a quien no tiene el permiso: la página nunca es la barrera.
- **La web nunca registra dos veces el mismo marcaje** (RN-023, RF-MAR-005):
  - `clientPunchId` es un UUIDv7 que se genera una vez por toque.
  - Si la respuesta se pierde (la red, o un 5xx de un *gateway* o un balanceador que cortó la respuesta después de que la API guardó el marcaje), se reintenta con el mismo sobre. Si todos los intentos fallan, el único botón que se muestra es el de ese marcaje, y vuelve a enviar ese mismo sobre: si la primera solicitud había llegado, el servidor responde con el original.
  - Si una lectura posterior trae un marcaje con la clave del sobre perdido (por ejemplo, al volver la red), ese marcaje se da por registrado y se vuelven a ofrecer las acciones de la secuencia: el panel nunca se queda sin un botón habilitado.
  - Los botones quedan deshabilitados desde el toque hasta que se vuelve a leer el estado. Después de la respuesta, la caché se actualiza con el marcaje aceptado, así que nunca se ofrecen las acciones del estado anterior.
  - Un marcaje del mismo tipo dentro de la ventana de RN-023 después de otro aceptado no se envía: "Ya registraste tu entrada a las 09:02".
  - Un 4xx solo dice que su propia solicitud no registró nada. Si un intento anterior del mismo sobre pudo haber llegado (red o 5xx), el sobre se conserva como perdido. Solo un 4xx a un sobre que ningún intento pudo dejar en el servidor se avisa sin prometer reintento, con el código de soporte, y permite que el siguiente toque genere una clave nueva.
  - Después de un error se vuelven a leer las listas, así que un marcaje perdido que sí llegó se ve como registrado sin otro toque.
- **El sobre web** (`apps/web/src/app/punch.ts`):
  - `deviceWallClock` va en la única forma que acepta la API: milisegundos y `±HH:mm`.
  - `captureTz` es la zona IANA del navegador.
  - "Iniciar comida" manda `BreakStart` con `breakType: Meal`.
- **La siembra de E2E** (`tests/Jornada.E2E.Seed`) da a la cuenta de prueba el rol `Employee` con alcance `Self` en su tenant (`org.RoleAssignment`). Al recrearla, primero borra sus roles. Sus marcajes se quedan, porque `time.Punch` es *append-only*, y la cuenta nueva no los ve porque es otro trabajador.
- **La prueba E2E** (`web-sign-in.spec.ts`, paso 8): después del segundo inicio de sesión, la cuenta marca su entrada desde el inicio y la ve en la lista de hoy. Comprueba que `GET /me/punches` trae un solo marcaje con hora `ServerReceipt` en `America/Mexico_City`. La página pasa axe antes y después, y la captura `marcaje-web.png` queda para el PR.
  - El reloj del navegador va tres horas atrás (`page.clock`), porque en CI el navegador, el runner y la API comparten reloj. Así, la hora oficial a segundos del clic solo puede venir de la recepción en el servidor (RN-007, D50). La página debe mostrar exactamente esa hora en `America/Mexico_City`, en el aviso y en "Trabajando desde".

### Decisiones y `SUPUESTO:`

- **El panel vive en el inicio, no en una sección del menú.** El menú de 09 §3.5 es de la web de quienes administran a otros (`permissionsOverOthers`), y el portal del trabajador (UX-010/UX-012 en `[WT]`) llega con BLK-F1-007.
- **Sin pausa obligatoria ni diálogo de "terminar comida y registrar salida"** (RF-MAR-002 CA2): con la comida abierta, la única acción es terminarla. La política de pausas llega con BLK-F1-005.
- **`appVersion` es `web`.** La versión del *build* llega con el despliegue (12b, BLK-F0-009).
- **La ventana de RN-023 es de 60 s** (`SUPUESTO:`, el valor por omisión de `Attendance.duplicate_window_seconds` en 03 §12.3), hasta que BLK-F1-005 sirva la política efectiva. Se mide con el reloj monotónico del navegador (`performance.now()`) desde la respuesta aceptada: una corrección del reloj de pared no la alarga.

### Qué reemplaza BLK-F1-007

`PunchPanel` y el sobre web de `punch.ts` se reemplazan cuando el portal del trabajador traiga la verificación web+IP, el estado de la jornada desde la API y el comprobante (UX-012). `PunchButton` se queda: es el compuesto de 09 §2.4.
