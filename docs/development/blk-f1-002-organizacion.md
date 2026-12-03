# BLK-F1-002 — Estructura organizacional, trabajadores y alcance

> **Estado (3-dic-2026):** en curso. Las partes 2a (Eduard0corona/ChecadorDigital#102), 2b (Eduard0corona/ChecadorDigital#103, con sus MINOR en Eduard0corona/ChecadorDigital#104) 2c (Eduard0corona/ChecadorDigital#105), 2d-1 (Eduard0corona/ChecadorDigital#106) y 2d-2 (Eduard0corona/ChecadorDigital#107) están fusionadas, y la 2d-3 (este PR) está lista; siguen 2e y 2f.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001. Lo que falta de F0 depende del dueño: la suscripción de Azure para `dev` y `staging`, el spike BLK-F0-002, las cuentas de Apple y Google y la etiqueta de docs. Los bloques de F1 se integran en serie, en el orden de 10 §3.
>
> El bloque se entrega en partes, cada una en su PR:
>
> 1. **2a** (Eduard0corona/ChecadorDigital#102): razones sociales, registros patronales IMSS y centros de trabajo (`/employers`, `/employers/{id}/registrations`, `/work-sites`), con la concurrencia de 07 §1.6 (`ETag` e `If-Match`) para toda la API (§1).
> 2. **2b** (Eduard0corona/ChecadorDigital#103): áreas (árbol con tabla de cierre, movimiento y desactivación) y equipos (§2). El responsable y los miembros de un equipo llegan en 2d, con los trabajadores.
> 3. **2c** (Eduard0corona/ChecadorDigital#105): cifrado de sobre de los datos personales (06 §6): `IFieldEncryptor`, `compl.TenantDataKey` (una DEK por tenant y año, envuelta con la KEK de Key Vault) e índices ciegos para buscar CURP, RFC y NSS (§3). Las columnas cifradas llegan en 2d, con los trabajadores.
> 4. **2d**, en tres PR:
>    - **2d-1** (Eduard0corona/ChecadorDigital#106): `Employee`, `Employment` y `EmployeeAssignment`. Cubre alta con datos mínimos, ficha con CURP, RFC y NSS cifrados, búsqueda y cambios de adscripción con fecha efectiva (RF-ADM-006 CA1/CA2, SEC-034; §4).
>    - **2d-2** (Eduard0corona/ChecadorDigital#107): baja, reingreso y traslado de razón social o centro (RF-ADM-015), y el estado `Active`/`Terminated` en la ficha, la lista y su filtro `status=` (§5).
>    - **2d-3** (este PR): el responsable y los miembros de los equipos con vigencia (un trabajador puede estar en varios equipos, D38), y la baja que cierra sus equipos (§6).
> 5. **2e**: jefe directo (`ManagerAssignment` y su cierre), `/role-assignments`, el filtro de alcance real (`OrganizationScopeFilter` con `EXISTS` sobre los cierres; hoy siempre responde falso), `IOrganizationQueries.GetPunchContext`, TST-085 y la parte de traslado de TST-080.
> 6. **2f**: `plat.Tenant`, el alta asistida del tenant y su primer administrador. Pregunta de diseño abierta: la API no escribe usuarios de identidad, y la activación de 05 §8.4 es de BLK-F1-009.
>
> El aviso a los tenants de una versión del catálogo publicada (pendiente de BLK-F1-001) llega con `plat.Tenant` en 2f.

## 1. Razones sociales, registros patronales y centros (parte 2a)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `org.Employer`, `org.EmployerRegistration`, `org.WorkSite`, `org.WorkSiteEmployer` | `Persistence/StructureRecords.cs`, `OrganizationDbContext`, migración `Structure` | Las entidades de 06 §3.3 con el DDL de §10.1: `CHECK` del tipo de persona, del patrón del RFC por tipo, de la jurisdicción, del estado, del patrón del registro patronal, del tipo de centro, de las coordenadas dentro de México y del JSON de los domicilios; claves únicas por tenant (`UQ_Employer_TenantId_Rfc`, `UQ_EmployerRegistration_TenantId_RegistrationNumber`, `UQ_WorkSite_TenantId_Code`); columnas `[C]` con `RowVersion`. Las cuatro son `Mutable` en `db/security/table-classes.json` y quedan bajo RLS por la introspección de `010_rls.sql`. |
| `EntityTags`, `IfMatchMiddleware`, `EntityTagOperationTransformer` | `Jornada.Infrastructure/Http`, `Jornada.Api/Concurrency`, `Jornada.Api/OpenApi` | 07 §1.6 para toda la API: un endpoint declara `ReturnsEntityTag()` (su respuesta lleva `ETag: "<RowVersion en base64url>"`) o `RequireIfMatch()` (además exige `If-Match`). Sin la cabecera, el middleware responde 428 `PreconditionRequired` antes del handler; el handler compara la versión y responde 412 `ConcurrencyConflict` si cambió. El documento OpenAPI declara la cabecera `ETag`, el parámetro `If-Match` obligatorio y sus 412 y 428. `ErrorType.PreconditionFailed` se agregó a `SharedKernel` con su código del catálogo de 07 §1.3. |
| `Employer.Manage` | `Permissions`, `PermissionMatrix` (versión 2) | El permiso de escribir razones sociales y registros patronales: solo `TenantAdmin` (07: "ADM (HR R)"). La fila de API-Admin-Organization de 07 §2.3 no cambia; el permiso divide su escritura entre ADM (razones sociales) y ADM + HR con alcance (centros). |
| `/employers` | `Structure/Employers.cs`, `StructureEndpoints` | Lista por nombre con cursor, alta (`Idempotency-Key`), lectura, `PUT` completo y `/deactivate` (los dos con `If-Match`). El validador revisa el RFC (`Rfc`), el domicilio fiscal (`PostalAddress`), el régimen fiscal, la banda de tamaño, el SCIAN y la jurisdicción. Un RFC repetido es 409 `DuplicateEmployerRfc`. |
| `/employers/{id}/registrations` | `Structure/EmployerRegistrations.cs` | Lista, alta y `/deactivate`. Una razón social inactiva no recibe registros (409 `ReferenceInactive`). Un registro de un centro exige que la razón social opere en ese centro. Un número repetido es 409 `DuplicateRegistrationNumber`. |
| `/work-sites` | `Structure/WorkSites.cs` | Lista por nombre (filtro por estado y por razón social), alta, lectura, `PUT` y `/deactivate`. Sin `timeZone`, el centro toma la zona sugerida por su entidad (`MexicanTimeZones`, RF-ADM-003 CA1). Las razones sociales del cuerpo son las que operan ahí desde hoy: una nueva empieza hoy y una que ya no aparece termina hoy, en la zona del centro. Una clave repetida es 409 `DuplicateWorkSiteCode`. |
| Pruebas | `Jornada.Modules.Organization.Tests` (nuevo), `Jornada.Api.Tests/EntityTagTests`, `Jornada.IntegrationTests/StructureEndpointsTests`, `Tst050` | Ver §2. |

### Decisiones

- **Leer la estructura es de todo el tenant con `Organization.View`** (HR, ADM, AUD y SUP). La estructura no tiene datos de trabajadores, y RH la necesita completa para ubicar a la gente.
  - SUPUESTO: también los registros patronales, aunque 07 los lista solo para ADM, porque la relación laboral de 2d nombra uno y RH la captura. Cambio a docs propuesto.
- **Escribir un centro es de `Organization.Manage` acotado por el alcance de quien llama** (07 §2.3: "ADM, HR (O)").
  - Alcanzan un centro: el tenant completo, el centro mismo o una razón social que opera ahí. Un área o un equipo no alcanzan un centro, porque su gente trabaja en varios.
  - Agregar o quitar una razón social de un centro exige alcanzar esa razón social (o el centro).
  - Fuera de alcance responde 403 `Forbidden` (recurso visible, acción no permitida, 07 §1.3), antes de comparar la versión.
- **Una referencia que no existe o que es de otro tenant es 404, esté en la ruta, en la consulta o en el cuerpo** (07 §1.3). Así lo exige también la suite de aislamiento de TST-050 (SEC-003).
- **Los códigos 409 nuevos siguen el estilo de `DuplicateEmployeeNumber`:** `DuplicateEmployerRfc`, `DuplicateRegistrationNumber`, `DuplicateWorkSiteCode` y `ReferenceInactive`. Cambio a docs propuesto para el catálogo de 07 §1.3.
- **La concurrencia:**
  - La versión se compara al leer y otra vez en el `UPDATE` (`RowVersion` es el token de concurrencia de EF), así que un cambio que llega entre la lectura y el guardado también es 412.
  - Un `PUT` con los mismos datos no escribe nada: la versión que tiene el cliente sigue siendo la vigente.
  - Las razones sociales son parte de la vista de un centro, así que cambiarlas mueve la versión del centro.
  - Un `If-Match` débil (`W/`), una lista o `*` nunca coinciden: `*` anularía la comprobación.
  - **Desactivar algo ya inactivo responde 200 sin comparar la versión** (RFC 9110 §13.1.1: una petición ya aplicada puede responder éxito). Un reintento, o dos personas que desactivan a la vez, reciben la misma respuesta.
  - La desactivación de un registro patronal no lleva `If-Match`, porque 07 lo marca solo con `K`.
- **Las vistas llevan su `etag` también en el cuerpo,** como el ejemplo de 07 (`"etag": "\"AAAAAAAAB9E\""`), para que una fila de una lista se pueda editar sin otra lectura.
- **RF-ADM-002 CA2:** no hay `DELETE` (405). Desactivar conserva los datos y el historial, y de una razón social o un centro inactivos no cuelga nada nuevo. Que una razón social con trabajadores solo se pueda desactivar se vuelve a probar en 2d, con trabajadores.
- **SUPUESTO: el dígito verificador del RFC no se recalcula.** Lo verifica el SAT, y el RFC genérico `XAXX010101000` no pasaría. Sí se exige una fecha que exista, con cualquier siglo para el año de dos dígitos. Lo mismo para el registro patronal: 11 caracteres, una letra o dígito y diez dígitos, sin dígito verificador.
- **SUPUESTO: la zona sugerida es la de la mayor parte de la entidad** (zone1970.tab). Los municipios fronterizos con horario de EE. UU. (`America/Matamoros`, `America/Ciudad_Juarez`, `America/Ojinaga`) y Bahía de Banderas (`America/Bahia_Banderas`) reciben la de su entidad hasta que llegue `plat.Municipality` con la zona de cada municipio. Es un dato geográfico, no un parámetro legal (AI-01 §4, invariante 7). RH puede elegir otra zona, pero solo una de México.
- **SUPUESTO: una razón social que vuelve a un centro reabre su fila** (la clave de `WorkSiteEmployer` es el par, 06), y el hueco no queda. Una que se quita el mismo día en que se agregó nunca operó ahí: su fila se borra.
- **SUPUESTO: `RegistrationMandatoryFrom` queda nulo** hasta que se publique un instrumento de la STPS. El recálculo al publicarse llega con el aviso a los tenants (2f).
- **Las listas se paginan por (nombre, id)** con la intercalación de la columna, igual en el `ORDER BY` y en la comparación del cursor; 50 por página, máximo 200. Los registros de una razón social se paginan por (número, id) (MINOR de Eduard0corona/ChecadorDigital#102, corregido en 2b).
- **El cursor guarda los filtros de su consulta** (07 §1.5): uno que se reusa con otros filtros, o sin alguno, responde 400.
  - `SUPUESTO:` no va firmado con una HMAC del servidor. La API todavía no tiene una llave propia para eso (de Key Vault, o Data Protection con llaves persistidas). Un cursor armado a mano no alcanza nada que la consulta no permita: el filtro de tenant, RLS y el alcance aplican a cada página, y el nombre y el id solo dicen dónde empieza. Cambio a docs propuesto.
- **El representante legal es dato de la empresa para sus documentos.** No se registra en bitácoras: la auditoría solo guarda el tipo de comando y su resultado.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 07 §2.3 y API-Admin-Organization: el permiso `Employer.Manage` (solo ADM) y que los registros patronales los lea `Organization.View`.
- 07 §1.3: `DuplicateEmployerRfc`, `DuplicateRegistrationNumber`, `DuplicateWorkSiteCode` y `ReferenceInactive`.
- 07 API-Admin-Organization: la zona sugerida por entidad cuando falta `timeZone`, y las razones sociales de un centro como lista en su cuerpo (desde hoy y hasta hoy).

## 2. Áreas y equipos (parte 2b)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `org.Department`, `org.DepartmentClosure`, `org.Team` | `Persistence/StructureRecords.cs`, `OrganizationDbContext`, migración `DepartmentsAndTeams` | Las entidades de 06 ENT-Department y ENT-Team. El área tiene padre (FK a sí misma), clave única por tenant (`UQ_Department_TenantId_Code`) y estado. El cierre guarda cada par (ancestro, descendiente) con su distancia: cada área es su propio ancestro a distancia 0, y `CK_DepartmentClosure_Depth` limita la distancia a 10. Las tres son `Mutable` y quedan bajo RLS. |
| `/departments` | `Structure/Departments.cs`, `StructureEndpoints.Tree.cs` | Lista por nombre con el padre de cada una (arma el árbol), alta como raíz o debajo de un área activa, lectura, `PUT` de clave y nombre, `/move` y `/deactivate` (los tres con `If-Match`). Una clave repetida es 409 `DuplicateDepartmentCode`. |
| `/teams` | `Structure/Teams.cs` | Lista por nombre, alta, lectura y `PUT` con `If-Match`. Un equipo da alcance de consulta, no autoridad de aprobación (D38). |
| Bloqueo del árbol | `DepartmentRules.LockTreeAsync` | `sp_getapplock` exclusivo por tenant hasta el fin de la transacción del comando. Lo toman el alta, el movimiento y la desactivación de un área. |

### Decisiones

- **Mover un área mueve su subárbol.** Las filas del cierre que van de sus ancestros anteriores a su subárbol se borran. Cada ancestro del padre nuevo (el padre incluido) recibe una fila hacia cada nodo del subárbol. Las filas dentro del subárbol no cambian.
  - Un área no queda debajo de sí misma ni de sus descendientes: 400 en `parentId`.
  - Tampoco pasa de 10 niveles bajo una raíz, contando la altura de su subárbol: 400 en `parentId`.
  - No se mueve debajo de un área inactiva: 409 `ReferenceInactive`.
  - Moverla adonde ya está no escribe nada: su versión no cambia.
- **`SUPUESTO:` el movimiento aplica hoy.** El árbol de `org` es el vigente. Un movimiento con fecha pasada o futura necesita la historia del árbol que guardan los reportes (`rep.DepartmentClosure` con vigencia, 06 ENT-ReportDimension, proyectada por eventos), y llega con ellos. Por eso el cuerpo de `/move` solo lleva `parentId`; agregar la fecha después no rompe a ningún cliente. RF-ADM-005 CA1 (un trabajador que pasó de Ventas a Marketing aparece en Ventas en los reportes de febrero) depende de la adscripción con vigencia (2d) y de esos reportes. Cambio a docs propuesto.
- **Dos cambios del árbol a la vez se serializan con un bloqueo por tenant.** Sin él, mover A debajo de B y B debajo de A al mismo tiempo pasaría las dos revisiones de ciclo y cerraría uno. También podría quedar el cierre de un nodo con los ancestros de un lugar que dejó, o un padre inactivo con un hijo activo. Con el bloqueo cada comando lee lo que confirmó el anterior. Renombrar no toca el árbol y no lo toma.
  - Un comando que espera el bloqueo más de 10 s responde 409 `DepartmentTreeBusy`, sin tocar el árbol: el cliente puede reenviarlo (MINOR de Eduard0corona/ChecadorDigital#103, que antes daba 500).
- **Desactivar un área exige que no tenga áreas activas debajo:** 409 `DepartmentHasActiveChildren`. No se desactiva en cascada. La revisión de trabajadores adscritos llega en 2d. Desactivar una inactiva responde 200 sin comparar la versión, como en 2a. No hay `DELETE` (405).
- **Alcance:**
  - Un área de alcance cubre su subárbol (05 §4.6). RH con alcance en un área cambia esa área y sus descendientes. Da de alta áreas debajo de ellas, y mueve dentro de su subárbol.
  - Una raíz, o un movimiento a la raíz, es de todo el tenant.
  - Una razón social, un centro o un equipo no alcanzan un área: el árbol los cruza.
  - En equipos, RH con alcance en un equipo cambia ese equipo.
  - `SUPUESTO:` dar de alta un equipo es de todo el tenant, porque el equipo cruza el árbol.
- **El equipo de 2b es su nombre y su estado.** El responsable (`LeaderEmployeeId`) y los miembros con vigencia nombran trabajadores, que llegan en 2d con su FK. 07 no lista desactivar un equipo: no hay ruta para eso (cambio a docs propuesto).
- **Lo que pidió la revisión de Eduard0corona/ChecadorDigital#102 (cinco MINOR), corregido aquí:**
  - El cursor guarda los filtros, y los registros patronales se paginan.
  - Un centro inactivo no recibe razones sociales nuevas: 409 `ReferenceInactive`.
  - `NarrowedCells` fija quién tiene `Employer.Manage` y `Organization.Manage`.
  - Las pruebas comprueban el desempate por id página por página, el cierre de un vínculo con historia y su reapertura.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 07 §1.3: `DuplicateDepartmentCode`, `DepartmentHasActiveChildren` y `DepartmentTreeBusy`.
- 07 API-Admin-Organization `/departments`: `/move` aplica hoy, con `{ parentId }` (null para la raíz), hasta que los reportes guarden la historia del árbol.
- 07 API-Admin-Organization `/teams`: `POST /{id}/deactivate`, como las demás piezas de la estructura.
- 07 §1.5: el cursor guarda los filtros; su firma HMAC espera una llave propia de la API.

## 3. Cifrado de sobre (parte 2c)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `IFieldEncryptor`, `EncryptedColumn` | `Jornada.Infrastructure/Encryption` | Llamadas explícitas, sin convertidores de EF Core (06 §6). Cifra con AES-256-GCM en el formato `0x01 ‖ keyYear(2) ‖ keyVersion(2) ‖ nonce(12) ‖ ciphertext ‖ tag(16)`, con AAD `tenantId|esquema.tabla|columna|rowId`. El índice ciego es `HMAC-SHA256(K_idx, valor normalizado)` con `K_idx = HKDF-SHA256(DEK de índice, "blind-index|esquema.tabla|columna")`. El tenant es el del ámbito, el mismo que ve RLS; sin ámbito, todo lanza. `EncryptedColumn` solo acepta identificadores simples, así que un nombre nunca trae los separadores de la AAD. |
| `IKeyRing`, `KeyRing` | `Jornada.Infrastructure/Encryption` | 06 ENT-TenantDataKey: "inserción por `IKeyRing`". Guarda en memoria las DEK desenvueltas durante 1 h por (tenant, año, versión) (ADR-004), así que Key Vault recibe una llamada por llave, instancia y hora. La primera vez que un año necesita su llave crea una DEK aleatoria, la envuelve, comprueba que se desenvuelve igual y la confirma en el store. Si otra instancia guardó primero la del mismo año, usa esa. |
| `KeyVaultKeyEncryptionKeys` | `Jornada.Infrastructure/Encryption` | La KEK `tenant-{id sin guiones}` de Key Vault (RSA, ADR-004). Envuelve con RSA-OAEP-256 y la versión vigente, que nombra la respuesta y se guarda en `KekKeyVersion`. Desenvuelve en el vault con esa versión, y la valida antes de armar la URL, porque viene de la base. Entra con la identidad administrada de la app (`AZURE_CLIENT_ID`, rol `Key Vault Crypto User` de BLK-F0-008). La llave privada no sale del vault. |
| `LocalKeyEncryptionKeys` | `Jornada.Infrastructure/Encryption` | Solo Development y pruebas: la KEK de cada tenant se deriva con HKDF de una llave raíz del proceso y envuelve con AES-256-GCM. La versión es una huella de la raíz: una DEK envuelta con otra raíz falla con un error claro. |
| `AddJornadaEncryption` | `EncryptionServiceCollectionExtensions`, `Jornada.Api/Program.cs` | Con `Encryption:KeyVaultUri` (https y sin ruta) usa Key Vault. Sin él, solo Development usa KEK locales; cualquier otro entorno no arranca. |
| `compl.TenantDataKey` | `Jornada.Modules.Compliance`: `ComplianceDbContext`, migración `InitialTenantDataKey`, `SqlTenantDataKeyStore`; `ComplianceSchemaMigration` (orden 40 de 06 §9.1) | 06 ENT-TenantDataKey: PK `(TenantId, KeyYear, KeyVersion)`, `WrappedDek` vb(512), `KekKeyVersion` vc(64), `Algorithm` vc(16) con `CHECK` a `A256GCM`, `CreatedAtUtc` y `RetiredAtUtc`. `AppendOnly` en `table-classes.json`, como dice 06 ("solo `SELECT`; inserción por `IKeyRing`"): la app lee e inserta, y nunca actualiza ni borra. Queda bajo RLS por la introspección de `010_rls.sql`. Es la primera tabla del esquema `compl`. |
| `StandaloneTenantDbContextOptions<T>` | `Jornada.Infrastructure/Persistence`, `AddStandaloneTenantDbContextOptions` | Un contexto de módulo con conexión propia, fuera de la unidad de trabajo, con los mismos interceptores (tenant en la sesión y estampado). Cada `SaveChanges` confirma solo. |
| Infraestructura | `infra/modules/appservice.bicep`, `infra/main.bicep` | `Encryption__KeyVaultUri` (de `keyVault.outputs.uri`) en la app de la Api. El Worker lo recibe en 2d-1 (§4). |
| Paquetes | `Directory.Packages.props` | `Azure.Security.KeyVault.Keys` 4.10.2 (MIT). `Azure.Identity` sube de 1.17.1, transitiva por SqlClient, a 1.21.0 directa (MIT): es la fachada que reenvía las credenciales a `Azure.Core` 1.60.0, que ya estaba fijado. Con la 1.17.1, `ManagedIdentityCredential` existía en los dos ensamblados (CS0433). SqlClient, compilado contra 1.17.1, resuelve los mismos tipos por el reenvío. |

### Decisiones

- **La DEK se confirma en su propia conexión antes de que un valor la use.**
  - Si se creara dentro de la transacción del comando y el comando se revirtiera, la DEK quedaría en caché sin fila. Un valor ya entregado (a otro sistema, a un log de auditoría, a una respuesta) sería ilegible para siempre.
  - Por eso el store abre un contexto propio (`StandaloneTenantDbContextOptions`) en cada llamada, con el tenant del ámbito en la sesión.
  - Tampoco espera a la transacción del comando, porque esta nunca toca `compl.TenantDataKey`.
  - El store solo trabaja en el tenant de su ámbito: llamarlo con otro lanza.
- **Una DEK nueva se comprueba antes de guardarse:** se desenvuelve y se compara con la original. Una envoltura rota perdería todo lo que cifre en cuanto saliera de la caché.
- **Las DEK de la caché no se ponen en ceros al vencer.**
  - Un valor que se esté cifrando en ese instante usaría una llave en ceros, y lo que escribiera se perdería.
  - Siguen en la memoria del proceso, como toda llave en uso. Las vencidas salen de la caché a lo más cada hora.
- **`SUPUESTO:` el año de la DEK es el año calendario en UTC.** 06 dice "nueva DEK cada año calendario" sin zona. La frontera solo decide qué llave cifra los valores nuevos: los de los dos años se siguen leyendo con su `keyYear`. El 31 de diciembre a las 18:00 de Ciudad de México ya cifra con la del año siguiente.
- **`SUPUESTO:` la "columna" del índice ciego es el nombre calificado de la columna del índice** (`esquema.tabla|columna`, como en la AAD), así que dos tablas con una columna del mismo nombre no comparten llave de índice. HKDF-SHA256 va sin sal. Cambio a docs propuesto.
- **La DEK de índice (`KeyYear = 0`) nunca descifra:** un valor cuyo encabezado nombra el año 0 se rechaza.
- **2c solo crea la versión 1 de cada año, y la app no actualiza ninguna llave.** Un `UPDATE` de `WrappedDek` dejaría ilegible para siempre lo cifrado con esa DEK en cuanto saliera de la caché: la fila es la única copia de la llave. Re-envolver con la KEK nueva (rotación anual, 06 §6) y retirar una DEK llegan con su job, con un permiso propio y su decisión registrada. Si la versión 1 de un año estuviera retirada, el anillo lanza en lugar de inventar otra versión.
- **La KEK de un tenant se crea con el tenant (2f), no aquí.**
  - Hoy un tenant sin KEK en Key Vault falla al cifrar (404 del vault), y nada lo crea a escondidas.
  - Pregunta de diseño para 2f: la identidad de la Api solo tiene `Key Vault Crypto User`, que no crea llaves. ¿Quién crea la KEK en el alta: un rol de plataforma con `Crypto Officer`, un paso de operación o el *runbook* del alta asistida?
- **En Development las KEK son locales y efímeras, salvo que se configure `Encryption:LocalRootKey`** (32 bytes en base64) en los *user secrets*, para que los datos de una base local sobrevivan a un reinicio. No hay ninguna llave en el repositorio: los secretos solo viven en Key Vault (AI-01 §4, invariante 11). CI, las pruebas y el E2E usan la efímera.
- **SEC-034 se registra en `tools/gates/implemented-sec.txt` con 2d**, cuando existan las columnas cifradas de `org.Employee`, con la prueba `SEC_034_…` del caso de 08 (un DBA con `SELECT` solo ve texto cifrado). 2c entrega el mecanismo y sus pruebas.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 06 §6: la columna de `K_idx` es el nombre calificado `esquema.tabla|columna` de la columna del índice, con HKDF-SHA256 sin sal; el año de la DEK es el año calendario en UTC.
- 06 ENT-TenantDataKey y §5.1: listar `compl.TenantDataKey` como `AppendOnly` en la tabla de clases, y decir quién re-envuelve en la rotación anual (§6) y con qué permiso (un rol propio del job, no el de la app).
- 05 §5.8 u 08 §3: las KEK locales de Development (sin Key Vault) y `Encryption:LocalRootKey`.
- 05 o 10 BLK-F1-002: quién crea la KEK de un tenant en el alta (pregunta de 2f).

## 4. Trabajadores, relación laboral y adscripción (parte 2d-1)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `org.Employee` | `EmployeeRecords.cs`, `OrganizationDbContext.ConfigureEmployees`, migración `EmployeesAndEmployments` | 06 ENT-Employee: nombres, contacto, `UsesKioskOnly`, `Age16Date` y `MajorityDate` (D36), `OvertimeRestricted`, `DataLifecycleState` y los pares `{Curp,Rfc,Nss}Cipher` vb(128) y `…BlindIndex` b(32). Restricciones: `CK_Employee_Channel` (RF-ADM-006 CA1: solo kiosco exactamente cuando no hay correo ni celular; uno disociado no tiene ninguno), `CK_Employee_MinorDates` (el día de 18 va después del de 16), `CK_Employee_{Curp,Rfc,Nss}Pair` (un valor y su índice llegan y se van juntos) y `CK_Employee_DataLifecycleState`. IX `(TenantId, FamilyName, GivenNames)` y UQ filtrado `(TenantId, CurpBlindIndex)`. |
| `org.Employment` | ídem | 06 ENT-Employment. `EmployeeNumber` es vc(32) con intercalación binaria, porque el kiosco lo compara exacto. UQ filtrado `(TenantId, EmployerId, EmployeeNumber) WHERE TerminationDate IS NULL` (RF-ADM-006 CA2) y UQ filtrado `(TenantId, EmployeeId) WHERE TerminationDate IS NULL`, que garantiza una sola relación vigente (O-1). `CK` de la baja (≥ ingreso) y de la periodicidad. IX `(TenantId, EmployeeId, HireDate)`. |
| `org.EmployeeAssignment` | ídem | 06 ENT-EmployeeAssignment: vigencia semiabierta `[ValidFrom, ValidTo)` (06 §1.4). UQ `(TenantId, EmployeeId, ValidFrom)` INCLUDE `(ValidTo, WorkSiteId, DepartmentId)`, UQ filtrado de la fila abierta (a lo más una), `CK` de la vigencia e IX `(TenantId, WorkSiteId, ValidFrom)`. |
| Clases | `table-classes.json`, `TestDatabase.Classification` | Las tres son `Mutable` (06 §5.1: ENT-Employee "Mutable"; la adscripción es configuración con historial). Quedan bajo RLS por la introspección de `010_rls.sql`. |
| `/employees`, `/employees/{id}`, `/employees/{id}/assignments` | `Employees/EmployeeEndpoints.cs`, `Employees.cs` | `Employees_List` (`?search=&workSiteId=&limit=&cursor=`), `Employees_Create` (con `Idempotency-Key`, 201 con `ETag`), `Employees_Get`, `Employees_Update` (con `If-Match`), `EmployeeAssignments_List` y `EmployeeAssignments_Create` (con `Idempotency-Key`). Todas con `Organization.Manage` (07: "HR, ADM") y el alcance del que llama. |
| Forma de los datos | `EmployeeVocabulary`, `EmployeeRules` | La CURP con la forma de RENAPO, una fecha que exista y su dígito verificador. El RFC de persona física (el `Rfc` de 2a), el NSS de 11 dígitos, el celular en E.164 y un solo correo tal como se escribe. El número de empleado en mayúsculas, dígitos y `-_./`. Los mensajes nunca repiten el valor, porque es un dato personal. |
| Hosts | `Jornada.Worker/WorkerHost.cs`, `infra/modules/appservice.bicep` | El Worker registra los mismos módulos que la Api, y su contenedor valida todo el grafo al arrancar. Ahora que Organización tiene *handlers* que cifran, el Worker también registra `AddJornadaEncryption` y recibe `Encryption__KeyVaultUri` (`usesTenantKeys: true`). Su identidad ya tenía `Key Vault Crypto User` (BLK-F0-008). |
| Cifrado | `EmployeeData.SealAsync` y `RevealAsync` | CURP, RFC y NSS con el `IFieldEncryptor` de 2c, con el id de la fila nueva en la AAD antes del `INSERT`. Ningún valor llega en claro a SQL (SEC-034). Un `PUT` que repite un identificador conserva su texto cifrado: el mismo índice ciego es el mismo valor. Así nada se vuelve a cifrar y la versión no cambia. |

### Decisiones

- **Leer un trabajador también exige `Organization.Manage`.** 07 lista `/employees` para "HR, ADM": el auditor y soporte no leen la ficha de RH. Sus vistas llegan con los reportes de sus bloques, con los datos que cada reporte necesita.
- **La búsqueda es el inicio de un nombre o apellido, o un número de empleado completo; nunca una CURP, un RFC ni un NSS.**
  - `url.query` ya se filtra de la telemetría (`TelemetryTagFilterProcessor`) y los *access logs* de ASP.NET están apagados. Aun así, un identificador oficial en la URL pasaría por el WAF, los proxies y el historial del navegador.
  - La búsqueda exacta por CURP con el índice ciego queda para cuando una pantalla la pida, con el valor en el cuerpo de un `POST`. Cambio a docs propuesto.
- **Las fechas de 16 y 18 años se guardan solo si la persona aún no los cumple** (RN-051: "nulas si ya los cumplió al darse de alta", D36). El "hoy" es el de la zona del centro de adscripción, y una fecha de hoy o anterior se rechaza (400). En un `PUT` solo se revisa la fecha que cambia: si la persona ya cumplió 18, repetir sus datos sigue aplicando. La limpieza de esas fechas vencidas llega con la retención de menores.
- **El filtro `status=` de 07 llega en 2d-2, con la baja** (§5).
- **`SUPUESTO:` la razón social debe operar hoy en el centro de la adscripción, sea cual sea su fecha** (O-3). Los vínculos de un centro empiezan el día en que se registró (2a). Un trabajador que entró hace años y se captura al arrancar el tenant nunca encontraría a su razón social en el centro en su fecha de ingreso.
- **Una sola relación vigente por trabajador también es un índice único filtrado.** 06 la pide "validación en dominio". El índice además cubre dos altas simultáneas, que una validación en el dominio no ve. Cambio a docs propuesto.
- **Un cambio de adscripción toma el candado del trabajador** (`UPDLOCK` sobre `org.Employee`, 06 §1.4). Dos cambios simultáneos nunca dejan dos filas abiertas.
  - La fecha efectiva va después del inicio de la adscripción vigente, que cierra con `ValidTo = validFrom`, y dentro de la relación laboral.
  - El historial no se reescribe: no hay cambio retroactivo antes de la vigente ni corrección de una fila cerrada.
  - Una fecha futura programa el cambio, y la ficha sigue mostrando la adscripción actual hasta ese día.
- **La ficha muestra la adscripción de hoy en la zona de su centro**, o la primera si el trabajador aún no empieza. La lista usa el mismo instante para todas sus filas.
- **El alcance de una alta son las unidades** (07 §2.3, `O`): el tenant completo, la razón social, el centro o un área de su alcance que sea el área de la adscripción o una de sus ancestras. Un equipo no alcanza a un trabajador nuevo, porque sus miembros llegan de uno en uno.
- **`SUPUESTO` hasta 2e: un alcance menor que el tenant no lee ni cambia a ningún trabajador.** El alcance sobre un trabajador ya registrado (quién está adscrito hoy a qué unidad) llega con el `OrganizationScopeFilter` real. Hoy responde falso: falla cerrado, así que RH con alcance de centro da de alta en su centro pero recibe 403 al leer.
- **Desactivar una razón social, un centro o un área con trabajadores sigue permitido** (RF-ADM-002 CA2: solo se desactiva). Sus trabajadores conservan la adscripción vigente, y nadie nuevo se adscribe a ella (409 `ReferenceInactive`). Esto cierra lo que 2b dejó pendiente para 2d.
- **Un CURP repetido en el tenant es 409 `DuplicateEmployeeCurp`** (UQ filtrado del índice ciego). Si la persona regresa, se le da reingreso (RF-ADM-015, 2d-2), no una segunda alta. El código no está en 07 §1.3; cambio a docs propuesto.
- **`EmployerNotAtWorkSite` y `EffectiveDateConflict` son códigos 409 nuevos.** El primero dice que la razón social no opera en el centro; el segundo, que una fecha efectiva reescribiría el historial. Cambio a docs propuesto.
- **06 ENT-Employee pide la columna `KeyVersion`, que no se agrega.**
  - El encabezado de cada valor cifrado ya nombra su DEK (`keyYear ‖ keyVersion`, 2c).
  - CURP, RFC y NSS de una misma fila pueden usar llaves de años distintos, porque un `PUT` solo vuelve a cifrar el que cambió.
  - Una columna por fila duplicaría el dato y podría contradecirlo. Cambio a docs propuesto.
- **`ProfilePhotoBlobPath` llega con el kiosco**, y el bloqueo y la disociación de `DataLifecycleState` con la retención (BLK-F1-033). Hoy todo trabajador nace `Active`.
- **`SUPUESTO:` la guardia `DpaNotAccepted` de PRV-001 llega con BLK-F1-020**, que crea `compl.DpaAcceptance` (10 §3). Hasta entonces ningún tenant está en producción: el alta asistida es de 2f y la compuerta F0→F1 sigue abierta. El alta de 2d-1 no la revisa.
- **RF-ADM-006 y SEC-034 se registran en `tools/gates/`.** Las pruebas de RF-ADM-006 CA1/CA2 y la del caso de SEC-034 ya existen. El jefe directo vigente (2e), la baja (2d-2), la modalidad, el horario y los grupos de RF-ADM-006 llegan con sus partes y bloques.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 06 ENT-Employee: quitar `KeyVersion` (el encabezado de cada valor nombra su DEK) y decir que `ProfilePhotoBlobPath` llega con el kiosco.
- 06 ENT-Employment: la relación vigente única también como UQ filtrado `(TenantId, EmployeeId) WHERE TerminationDate IS NULL`; `EmployeeNumber` en mayúsculas, dígitos y `-_./` con intercalación binaria.
- 07 §1.3: agregar `DuplicateEmployeeCurp`, `EmployerNotAtWorkSite` y `EffectiveDateConflict` (409).
- 07 `/employees`: `search` busca el inicio de un nombre o un número completo, nunca un identificador oficial. La búsqueda exacta por CURP, si se necesita, va en el cuerpo de un `POST`.
- 07 §2.3 y 10 BLK-F1-002: la razón social opera hoy en el centro de una adscripción (`SUPUESTO` de O-3 para altas con fecha pasada).

## 5. Baja, reingreso y traslado (parte 2d-2)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `POST /employees/{id}/terminate` | `EmploymentChanges.cs` (`TerminateEmployeeHandler`) | Baja con el último día laborado y un motivo. Cierra la relación ese día (`TerminationDate`, `TerminationReasonCode`) y la adscripción vigente al día siguiente (`ValidTo = último día + 1`). Desde entonces el trabajador no tiene relación vigente (RF-ADM-015 CA1). |
| `POST /employees/{id}/rehire` | `RehireEmployeeHandler` | Reingreso: una `Employment` nueva del mismo trabajador, después de su último día, con su adscripción desde el nuevo ingreso. Las mismas revisiones que un alta: unidades activas y de su alcance, razón social que opera en el centro y número libre. La antigüedad la decide RH (RN-100): el nuevo ingreso, o un día anterior en `seniorityDate`. |
| `POST /employees/{id}/transfer` | `TransferEmployeeHandler` | Con otra razón social (O-1), la relación vigente termina el día anterior a la fecha efectiva (motivo `EmployerTransfer`) y empieza otra ese día, con su adscripción. `keepSeniority` dice si conserva la antigüedad (06: "si RH lo indica"). El número, la periodicidad y el puesto de confianza siguen como hoy si no se dan. Con la misma razón social solo cambia la adscripción, igual que `POST /assignments`, aunque la razón social esté inactiva (nadie nuevo entra en ella). |
| `status` | `EmployeeData.TodayAsync`, `EmployeeStatusFilter` | La ficha y cada fila de la lista dicen `Active` o `Terminated`, y la lista filtra con `?status=`. `Terminated`: la última adscripción del trabajador terminó antes de hoy en la zona de su centro. Solo una baja deja cerrada la última, porque un cambio de adscripción o un traslado siempre abren otra. |
| `CK_Employment_TerminationReason` | `OrganizationDbContext`, migración `EmploymentTerminationReason` | Una relación cerrada dice por qué y una abierta no tiene motivo. El motivo es uno del catálogo o el de un traslado. El `CHECK` pide `TerminationReasonCode IS NOT NULL` en su propio término: `NULL IN (...)` da UNKNOWN y un `CHECK` solo rechaza FALSE. |
| Candado y ayudantes | `EmploymentMoves` | Los cuatro cambios (adscripción, baja, reingreso, traslado) toman el candado del trabajador (`UPDLOCK` sobre `org.Employee`) y comparten las revisiones. `ChangeAssignmentHandler` ahora revisa las unidades antes que las fechas, así que un id ajeno siempre es 404. |

### Decisiones

- **La baja va el día de inicio de la adscripción vigente o después.** Un cambio de adscripción programado después del último día nunca se borra (el historial no se reescribe). RH da la baja ese día o más tarde (409 `EffectiveDateConflict`). Cancelar un cambio programado que aún no empieza queda para cuando una pantalla lo pida. Cambio a docs propuesto.
- **Una baja con fecha futura programa la salida.** El trabajador sigue `Active` hasta su último día. Una baja ya registrada no se repite ni se mueve: otra baja, un traslado o un cambio de adscripción → 409 `InvalidStateTransition` o `EffectiveDateConflict`. Corregir una baja mal capturada queda para cuando una pantalla lo pida.
- **El número de empleado se ocupa mientras dura la relación, no solo mientras no tenga último día** (RF-ADM-006 CA2; el kiosco identifica por él, 07 §4.2). Una baja programada o un traslado que aún no entra en vigor dejan la relación con `TerminationDate` futura: su número sigue ocupado para cualquier relación de la misma razón social que empiece ese día o antes. El dominio lo revisa (`TerminationDate IS NULL OR TerminationDate >= inicio de la nueva`) en el alta, el reingreso y el traslado. El UQ filtrado de 06 (`TerminationDate IS NULL`) sigue como segunda barrera de las relaciones abiertas.
- **`SUPUESTO:` el catálogo de motivos** es `Resignation`, `Dismissal`, `MutualAgreement`, `EndOfTerm`, `Retirement`, `Death` y `Other`: las causas de la LFT en categorías llanas (art. 53, renuncia y despido), más `EmployerTransfer`, que escribe el sistema. 06 da la columna sin catálogo. El motivo es una categoría para reportes, nunca la calificación legal de un despido. Cambio a docs propuesto.
- **Lo que la baja dispara en otros módulos llega con sus bloques**, a partir de la relación que terminó:
  - el marcaje bloqueado desde el día siguiente (RF-MAR-001 CA3) lo lee `IOrganizationQueries.GetPunchContext` (2e);
  - la revocación de accesos y la desvinculación de dispositivos, con Identidad y dispositivos (BLK-F1-009 y siguientes);
  - las solicitudes futuras canceladas y las vacaciones proporcionales, con F2 (10 §3: "No incluye: vacaciones proporcionales");
  - la constancia de jornada, con los reportes.
  No hay eventos de integración todavía (`EmployeeTerminatedV1`, `EmployeeTransferredV1` de 07): se publican cuando exista el primer consumidor, para no fijar su forma sin uso.
- **Un reingreso no reabre la relación anterior, y un traslado no es una baja.** El reingreso exige que la última relación ya tenga fecha de término y empiece después de ella. El traslado exige una relación vigente sin fecha de término. Un regreso es reingreso, no traslado (409 `InvalidStateTransition`).
- **El traslado a otra razón social exige `keepSeniority`.** Es una decisión de RH (06: "con la misma SeniorityDate si RH lo indica"), así que la API no la supone. Con la misma razón social, `employeeNumber`, `keepSeniority`, `payPeriodFrequency` e `isTrustedPosition` se rechazan (400), porque se ignorarían.
- **El traslado empieza después del inicio de la adscripción vigente**, así que el día anterior siempre queda bajo la razón social anterior (CK de `Employment`). Las jornadas de noviembre quedan bajo A y las de diciembre bajo B: la base de RF-ADM-015 CA2, cuya prueba es la exportación de BLK-F1-029. Aquí se prueba la relación vigente de cada día.
- **El estado depende de la zona de cada centro**, igual que la adscripción de hoy. El filtro en SQL agrupa los centros del tenant por su "hoy": a cualquier instante las zonas de la Tierra (UTC−12 a UTC+14) dan a lo más tres fechas. Así basta un predicado de tres ramas, sin traer a los trabajadores a memoria. Entre la ficha y la lista no hay diferencias.
- **`Active` incluye a quien empieza después:** un alta o un reingreso con fecha futura. Sin `status`, la lista trae a todos.
- **`SUPUESTO` hasta 2e: el alcance sobre un trabajador dado de baja.** Hoy, como en 2d-1, solo el alcance del tenant completo lo lee o lo cambia. El `OrganizationScopeFilter` real decidirá si cuenta su última adscripción.
- **RF-ADM-015 aún no se registra en `tools/gates/`.** CA1 (el marcaje del 16-nov se bloquea) necesita `GetPunchContext` y el marcaje que lo consulte (2e), y CA2 (las jornadas en las exportaciones) necesita la exportación de BLK-F1-029. Aquí se prueba la base de los dos: la ficha del día 16 y la relación vigente de cada día. Ninguna prueba de este PR lleva el prefijo `RF_ADM_015_CAn_`, para que TST-090 no los dé por cubiertos antes de tiempo.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 06 ENT-Employment: el catálogo de `TerminationReasonCode` y `CK_Employment_TerminationReason`. El traslado escribe `EmployerTransfer` en la relación que cierra.
- 07 `/terminate`, `/rehire`, `/transfer`: los cuerpos (`TerminationDraft`, `RehireDraft`, `TransferDraft`) y la respuesta (`EmploymentChangeView`). Con la misma razón social, `/transfer` es un cambio de adscripción. `keepSeniority` es obligatorio al cambiar de razón social.
- 07 `/employees`: `status` vale `Active` o `Terminated`, por la zona del centro de cada trabajador, y aparece en la ficha y en cada fila.
- 07 §1.3: `InvalidStateTransition` también para la baja de quien ya salió, el reingreso de quien sigue trabajando y el traslado de quien salió.
- 03 o 06 §1.4: una baja no borra un cambio de adscripción programado; va el día de su inicio o después.

## 6. Responsable y miembros de equipos (parte 2d-3)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `org.TeamMembership`, `Team.LeaderEmployeeId` | `Persistence/EmployeeRecords.cs`, `OrganizationDbContext.ConfigureTeamMembers`, migración `TeamMembersAndLeader` | La membresía de 06 ENT-Team: PK `(TenantId, TeamId, EmployeeId, ValidFrom)`, `ValidTo` exclusivo, `CK_TeamMembership_Validity`, `IX (TenantId, EmployeeId, ValidFrom) INCLUDE (TeamId, ValidTo)` y un UQ filtrado de la membresía abierta del par. El responsable es una FK nullable a `org.Employee`. La tabla es `Mutable` (06 §5.1): RLS por introspección, como las demás de `org`. |
| `GET /teams/{id}/members` | `Employees/TeamMembers.cs` (`ListTeamMembersHandler`) | Las membresías del equipo, terminadas incluidas: por apellido y nombre del trabajador, luego su historial en orden, con cursor. Solo aparecen los trabajadores del alcance de quien consulta (como la lista de trabajadores), así que pide `Organization.Manage`. Un cursor de otro equipo → 400. |
| `POST /teams/{id}/members` | `AddTeamMemberHandler` | Un trabajador entra al equipo desde `validFrom`. Bajo el candado del trabajador, revisa: el equipo existe y está activo (404, 409 `ReferenceInactive`); el trabajador existe (404); quien llama alcanza al equipo y al trabajador (403); el trabajador no tiene baja (409 `InvalidStateTransition`) y trabaja sin interrupción desde `validFrom` (409 `EffectiveDateConflict`); no hay una membresía abierta del par (409 `InvalidStateTransition`) ni una que termine después del nuevo inicio (409 `EffectiveDateConflict`). |
| `POST /teams/{id}/members/{employeeId}/end` | `EndTeamMemberHandler` | Termina la membresía abierta del par. `validTo` es el primer día fuera del equipo y va después de su inicio (409 `EffectiveDateConflict`). Sin membresía abierta → 409 `InvalidStateTransition`. |
| Responsable en `POST`/`PUT /teams` | `TeamMembers.LeaderRefusalAsync`, `CreateTeamHandler`, `UpdateTeamHandler` | `leaderEmployeeId` es opcional. Debe ser un trabajador que exista (404), esté en el alcance (403) y no tenga baja (409 `InvalidStateTransition`). Un `PUT` que repite el responsable que el equipo ya tiene no lo vuelve a revisar, y uno sin responsable lo quita. |
| La baja cierra los equipos | `TerminateEmployeeHandler.EndMembershipsAsync` | Ninguna membresía cubre un día sin relación. Una abierta, o con un fin programado después del último día, termina el día siguiente al último día. Una que empezaría después, abierta o con su fin, se elimina, porque nunca aplicó a un día de la relación. Una que terminó antes queda como estaba. |

### Decisiones

- **`[validFrom, validTo)` como la adscripción.** El `CHECK` de 06 (`ValidTo > ValidFrom`) obliga a un fin exclusivo: con uno inclusivo, una membresía de un día no cabría. `end` pide el primer día fuera, igual que un cambio de adscripción cierra la anterior en su `validFrom`.
- **Nunca dos veces en el mismo equipo** (06 §1.4: "sin solapamiento del mismo par, validación en dominio"). La revisión corre bajo el candado del trabajador, que la baja también toma, así que no hay carrera entre agregar a alguien a un equipo y darlo de baja. El UQ filtrado de la membresía abierta y la PK son la segunda barrera (una carrera responde 409, nunca 500).
- **Un miembro trabaja en los días de su membresía.** `validFrom` va el día del ingreso de la relación vigente o después. Si una relación anterior la cerró un traslado a otra razón social (O-1), cuenta desde el ingreso de esa, porque la persona siguió trabajando. Una baja interrumpe: los días antes del reingreso no son de un miembro (409 `EffectiveDateConflict`).
- **Agregar a alguien no amplía el alcance de nadie.** Quien llama debe alcanzar al equipo (el tenant completo o ese equipo) y, además, ya tener al trabajador en su alcance. Así, un RH con alcance de equipo no puede meter a otra persona en su equipo para verla. Mientras el filtro de alcance real no llegue (2e), solo el tenant completo agrega o termina membresías.
- **`SUPUESTO:` el responsable no tiene que ser miembro.** 06 no lo pide, y RF-ADM-005 solo dice "con responsable". El responsable no sustituye al jefe directo (D38): las aprobaciones salen de `ManagerAssignment` (2e). El alcance por equipo sale de un `RoleAssignment` con `ScopeType = Team`, nunca de ser responsable.
- **`SUPUESTO:` quien sale sigue como responsable** hasta que RH nombre a otro, porque el responsable es un dato del equipo, no un acceso. Nadie dado de baja se nombra de nuevo.
- **La baja termina los equipos, y un reingreso no los devuelve.** Toda membresía que pase del último día, abierta o con un fin programado, termina el día siguiente; una que empezaría después se elimina. A diferencia de un cambio de adscripción programado, que la baja nunca borra (§5), una membresía sin relación laboral no tiene sentido. Además, `org.TeamMembership` es `Mutable` y no forma parte de la evidencia append-only (marcajes, correcciones, cadena, auditoría). El traslado no toca los equipos: es la misma persona.
- **Sin eventos todavía.** La proyección a `rep.EmployeeTeamBridge` (04 §2.5, 06 §9) llega con los reportes. El evento se publica cuando exista su consumidor.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 06 ENT-Team: `ValidTo` exclusivo; el UQ filtrado `UQ_TeamMembership_TenantId_TeamId_EmployeeId_Open`; `[C]` en `TeamMembership`; `FK_Team_Leader`.
- 07 `/teams`: `/members` es `GET` (lista con historial, `Organization.Manage`), `POST` (entrar desde `validFrom`) y `POST /members/{employeeId}/end` (salir desde `validTo`). Los cuerpos son `TeamMemberDraft` y `TeamMemberEnd`, y la respuesta es `TeamMemberView`. `TeamDraft` y `TeamView` llevan `leaderEmployeeId`.
- 07 §1.3: `InvalidStateTransition` también para entrar a un equipo donde ya se está, salir de uno donde no se está, o nombrar responsable o miembro a quien tiene baja.
- 03 o 06 §1.4: la baja termina las membresías de equipo y elimina las que empezarían después; el reingreso no las devuelve.

## 7. Trazabilidad

| ID | Dónde | Pruebas |
|---|---|---|
| RF-ADM-002 CA1 (RFC con formato inválido no se guarda) | `Rfc`, `EmployerRules`, `CK_Employer_Rfc` | `RfcTests.RF_ADM_002_CA1_…`, `StructureEndpointsTests.RF_ADM_002_CA1_an_rfc_with_an_invalid_format_is_not_saved` (mes 13, 30 de febrero, minúsculas, longitud, tipo de persona cruzado, año no bisiesto; RFC repetido → 409; RH → 403) |
| RF-ADM-002 CA2 (solo se desactiva) | Sin `DELETE`; `/deactivate` de razón social y registro | `StructureEndpointsTests.RF_ADM_002_CA2_…` (`DELETE` → 405, 428 sin `If-Match`, 412 con otra versión, inactiva conserva datos e historial, nada nuevo cuelga de ella) |
| RF-ADM-003 CA1 (zona sugerida) | `MexicanTimeZones`, `WorkSiteRules.Zone` | `AddressAndZoneTests.RF_ADM_003_CA1_…`, `StructureEndpointsTests.RF_ADM_003_CA1_an_address_in_hermosillo_suggests_america_hermosillo` (zona elegida se respeta, zona fuera de México → 400, `PUT` sin zona la sugiere otra vez) |
| 07 §1.6 (`ETag`, `If-Match`, 412, 428) | `EntityTags`, `IfMatchMiddleware`, `StructureWrites.Expect` | `EntityTagTests`, `StructureRulesTests.A_change_applies_only_to_the_version_its_if_match_names`, `StructureEndpointsTests.A_change_is_applied_only_on_the_version_the_client_read_…` |
| 07 §2.3 "HR (O)" (alcance de RH en centros) | `StructureWrites.Reaches`, `MayLink` | `StructureRulesTests.A_scope_reaches_a_work_site_…`, `StructureEndpointsTests.Human_resources_change_the_work_sites_of_their_scope_only_and_read_all_of_them` |
| O-3 (razones sociales de un centro con vigencia) | `WorkSiteEmployer`, `UpdateWorkSiteHandler` | `StructureEndpointsTests.The_employers_of_a_work_site_start_and_stop_today_…` (borrado del mismo día; cierre de un vínculo con historia con la API a las 20:00 de Ciudad de México, que ya es el día siguiente en UTC; reapertura; centro inactivo → 409) |
| SEC-029, SEC-003 | `Organization.View`, `Organization.Manage`, `Employer.Manage`; RLS de `org` | `Tst050Tests` (matriz de roles y 404 entre tenants: las 13 operaciones de 2a, las 10 de 2b, las 6 de 2d-1, las 3 de 2d-2 y las 3 de 2d-3, también con un id del cuerpo o de la consulta de otro tenant; desde 2d-3, `Teams_Create` y `Teams_Update` también con un `leaderEmployeeId` de otro tenant) |
| SEC-002 (RLS en las tablas nuevas) | `010_rls.sql`, `table-classes.json` | `RlsCoverageTests` (la compuerta del *migrator* cubre las cuatro tablas de 2a, las tres de 2b y las tres de 2d-1) |
| 07 §1.5 (paginación por cursor) | `NameCursor`, `StructureQueries` | `StructureRulesTests.A_cursor_…`, `…A_cursor_of_a_query_with_other_filters_does_not_decode`, `StructureEndpointsTests.The_employers_come_by_pages_of_a_cursor_…` (filtros cambiados → 400, registros patronales por páginas), `…RF_ADM_002_CA1_…` (desempate por id con `limit=1`) |
| RF-ADM-005 (árbol de áreas y equipos) | `Departments.cs`, `Teams.cs`, `DepartmentClosure` | `StructureEndpointsTests.A_department_moves_with_its_subtree_and_its_closure_follows_it`, `…The_tree_has_ten_levels_under_a_root_and_nothing_new_hangs_from_an_inactive_department` (también un padre cuyo único hijo está inactivo se desactiva), `StructureRulesTests.A_department_has_a_code_and_a_name_and_a_team_a_name` |
| 05 §4.6 (cierre mantenido al mover nodos) | `MoveDepartmentHandler`, `DepartmentRules.LockTreeAsync` | `StructureEndpointsTests.A_department_moves_…` (cierre en SQL tras cada movimiento, también entre dos ramas de un mismo árbol), `…Two_moves_at_once_never_close_a_cycle`, `…A_change_of_the_tree_that_waits_too_long_for_another_one_is_told_to_try_again` |
| 07 §2.3 "ADM, HR" con alcance en áreas y equipos | `DepartmentRules.ReachesAsync`, `TeamRules.Reaches` | `StructureEndpointsTests.Human_resources_change_the_departments_and_teams_of_their_scope_only_and_read_all_of_them` (movimiento con el origen o el destino fuera de alcance, a la raíz y dentro del alcance; desactivación dentro y fuera), `StructureRulesTests.A_scope_reaches_a_team_…` |
| RF-ADM-006 CA1 (sin correo ni celular, solo kiosco y se advierte) | `EmployeeRules.PersonErrors`, `CK_Employee_Channel` | `StructureEndpointsTests.RF_ADM_006_CA1_a_worker_without_email_nor_phone_is_registered_for_the_kiosk_only_and_warned` (sin `usesKioskOnly` → 400 con la advertencia; con correo y solo kiosco → 400; con celular → 201; fechas de 16 y 18 futuras → 201 y pasadas → 400, D36; el `CHECK` en SQL → 547; todos los errores de forma a la vez, sin el valor) |
| RF-ADM-006 CA2 (número repetido en la razón social) | UQ filtrado de `Employment`, `EmployeeRules.DuplicateOf` | `StructureEndpointsTests.RF_ADM_006_CA2_an_employee_number_repeated_in_the_same_employer_is_refused` (409 `DuplicateEmployeeNumber`; en otra razón social sí; libre otra vez tras la baja; CURP repetida → 409 `DuplicateEmployeeCurp`), `EmployeeVocabularyTests` (CURP con su dígito, E.164, correo, número) |
| SEC-034 (un DBA con `SELECT` solo ve texto cifrado) | `EmployeeData.SealAsync`, `IFieldEncryptor` | `StructureEndpointsTests.SEC_034_a_dba_with_select_sees_only_the_ciphertext_of_curp_rfc_and_nss` (ninguna columna de la fila los contiene como texto ni como bytes UTF-8 o UTF-16; el mismo RFC en otro trabajador: otro texto cifrado, el mismo índice; un `PUT` igual no escribe; un NSS nuevo solo cifra el NSS; quitar un identificador quita su índice) |
| RF-ADM-005 y O-2 (adscripción con fecha efectiva e historial) | `ChangeAssignmentHandler`, `EmployeeData.TodayAsync` | `StructureEndpointsTests.RF_ADM_005_a_change_of_adscription_closes_the_one_in_force_and_never_rewrites_history` (el mismo día o antes del ingreso → 409; el cambio cierra la vigente; antes de la vigente → 409; razón social que no opera ahí → 409; área inactiva → 409; la ficha y el filtro por centro de hoy) |
| 07 `/employees` (búsqueda y páginas) | `ListEmployeesHandler` | `StructureEndpointsTests.RF_ADM_006_workers_are_listed_by_family_name_and_found_by_the_start_of_a_name_or_by_their_whole_number` (apellido y nombre con cursor; inicio de nombre; número completo y no su inicio; espacios → 400; cursor de otra búsqueda → 400) |
| 07 §2.3 "HR, ADM" con alcance en el alta; RF-ADM-002 CA2 con trabajadores | `EmployeeRules.ReachesAsync` | `StructureEndpointsTests.RF_ADM_006_the_scope_of_human_resources_bounds_where_they_register_a_worker` (centro fuera de alcance → 403; lectura con alcance menor falla cerrada hasta 2e; razón social con trabajadores: `DELETE` → 405, se desactiva, y nadie nuevo entra) |
| RF-ADM-015 (baja con fecha y motivo; CA1 en la ficha) | `TerminateEmployeeHandler`, `EmployeeData.TodayAsync`, `EmployeeStatusFilter` | `StructureEndpointsTests.RF_ADM_015_a_termination_closes_the_relation_on_its_last_day_and_the_adscription_the_next_day` (forma → 400; antes del ingreso → 409; cierra la relación y la adscripción `[…, último + 1)`; ficha `Terminated` con su última adscripción; `status=` de la lista; otra baja, un cambio de adscripción o un traslado → 409; baja futura sigue `Active` y conserva su número; un cambio programado no se borra), `…RF_ADM_015_whom_worked_their_last_day_yesterday_at_their_work_site_is_terminated_there_while_that_day_lasts_elsewhere` (06:30 UTC: en Cancún ya salió, en Tijuana sigue su último día; ficha y filtro coinciden) |
| RF-ADM-015 (reingreso, RN-100) | `RehireEmployeeHandler` | `StructureEndpointsTests.RF_ADM_015_a_rehire_is_a_new_relation_of_the_same_person_after_their_last_day` (quien trabaja → 409; el último día o antes → 409; número tomado → 409; antigüedad reconocida; dos relaciones; hueco sin adscripción; antigüedad después del ingreso → 400; razón social o centro ajenos → 404) |
| O-1 (traslado entre razones sociales; la base de RF-ADM-015 CA2, cuya prueba es la exportación de BLK-F1-029) | `TransferEmployeeHandler` | `StructureEndpointsTests.RF_ADM_015_a_transfer_to_another_employer_leaves_the_days_before_under_the_first_one` (sin `keepSeniority` → 400; número tomado en la nueva → 409; centro donde no opera → 409; el primer día de la relación → 409; relación de A cerrada el 30-nov con `EmployerTransfer` y la de B desde el 1-dic; la razón social de cada día; el número sigue ocupado en A el 30-nov, su último día; con la misma razón social solo la adscripción, y sus campos de relación → 400; dentro de una razón social inactiva se cambia de centro, y nadie entra en ella → 409) |
| RF-ADM-006 CA2 con relaciones que terminan después (número único mientras dura la relación) | `EmploymentMoves.NumberTakenAsync` | `…RF_ADM_015_a_termination_closes_the_relation_on_its_last_day_and_the_adscription_the_next_day` (con una baja programada, el número sigue ocupado hasta el último día) y `…RF_ADM_015_a_transfer_to_another_employer_…` (un alta en A con el número antes del 30-nov → 409; desde el 1-dic → 201) |
| `CK_Employment_TerminationReason` (la base lo sostiene sin la API) | migración `EmploymentTerminationReason` | `StructureEndpointsTests.RF_ADM_015_the_database_holds_that_a_closed_relation_says_why_and_an_open_one_does_not` (último día sin motivo, motivo fuera del catálogo y motivo sin último día → 547; `EmployerTransfer` pasa) |
| RF-ADM-005 y D38 (miembros de equipos con vigencia, varios equipos a la vez) | `AddTeamMemberHandler`, `EndTeamMemberHandler`, `ListTeamMembersHandler` | `StructureEndpointsTests.RF_ADM_005_D38_a_worker_is_in_several_teams_at_once_and_never_twice_in_the_same_one` (forma → 400; antes del ingreso → 409; el mismo trabajador en dos equipos; dos veces en uno → 409; `end` antes del inicio → 409; `end` sin membresía → 409; sobre el historial → 409; de vuelta el día que terminó; las filas en la base; lista por nombre e historial con cursor; cursor de otro equipo → 400; equipo o trabajador inexistentes → 404; AUD → 403; RH con alcance de equipo no alcanza otro equipo ni a un trabajador fuera de su alcance → 403) |
| RF-ADM-005 (responsable del equipo) | `TeamMembers.LeaderRefusalAsync`, `CreateTeamHandler`, `UpdateTeamHandler` | `StructureEndpointsTests.RF_ADM_005_the_leader_of_a_team_is_a_worker_without_a_termination` (alta con responsable; no lo hace miembro; inexistente → 404; cambio de responsable; quien salió sigue y un `PUT` igual no cambia la versión; nombrar a quien salió → 409; `PUT` sin responsable lo quita) |
| RF-ADM-015 (la baja termina los equipos) | `TerminateEmployeeHandler.EndMembershipsAsync` | `StructureEndpointsTests.RF_ADM_015_a_termination_ends_the_teams_of_the_worker_and_a_rehire_does_not_bring_them_back` (la vigente y la de fin programado posterior cierran el día siguiente al último; las futuras, abiertas o cerradas, se eliminan; la que terminó antes no cambia; quien salió no entra → 409; el reingreso no las devuelve y puede volver a entrar, nunca entre la baja y el reingreso → 409; un traslado a otra razón social no interrumpe) |
| 06 §1.4 (candado del trabajador) | `EmploymentMoves.LockAsync` | `StructureEndpointsTests.RF_ADM_015_two_changes_of_the_same_worker_at_once_run_one_after_the_other` (dos bajas a la vez: 200 y 409; una baja y un traslado a la vez: uno pasa, el otro 409, y queda un solo cierre coherente) |
| SEC-028 (quién tiene cada acción de la fila) | `PermissionMatrix` | `PermissionMatrixTranscriptionTests.Each_action_of_a_narrowed_row_is_held_by_the_roles_07_names` (`Employer.Manage` solo ADM; `Organization.Manage` HR y ADM) |
| 06 §6 (formato, AAD e índices ciegos), ADR-004 (base) | `FieldEncryptor`, `KeyRing` | `FieldEncryptionTests.A_value_carries_the_format_of_06_…` (otra fila, columna, tabla o esquema no descifra), `…Another_tenant_never_decrypts_…` (ni con la DEK envuelta copiada), `…Any_change_to_the_bytes_of_a_value_is_refused` (cada byte), `…The_new_year_takes_a_new_key_…`, `…A_blind_index_finds_the_same_value_in_one_tenant_and_one_column_only`, `…The_index_key_never_decrypts_a_value` |
| ADR-004 (caché de 1 h, KEK en Key Vault) | `KeyRing`, `KeyVaultKeyEncryptionKeys`, `AddJornadaEncryption` | `FieldEncryptionTests.The_key_ring_unwraps_each_key_once_an_hour`, `…Two_instances_that_create_the_key_of_a_year_at_once_…`, `…Outside_Development_the_KEK_lives_in_Key_Vault_or_the_host_does_not_start`, `…The_KEK_of_Key_Vault_is_named_by_its_tenant_and_a_stored_version_never_names_another_path`, `…Each_tenant_wraps_and_unwraps_with_its_own_KEK_of_Key_Vault_at_the_version_the_vault_names` |
| ENT-TenantDataKey (RLS, clase, rollback) | `compl.TenantDataKey`, `SqlTenantDataKeyStore` | `TenantDataKeyStoreTests.The_data_keys_live_wrapped_in_compl_and_each_tenant_sees_only_its_own`, `…A_key_created_inside_a_command_survives_its_rollback_…`, `…The_app_only_reads_and_adds_data_keys_and_never_changes_or_deletes_one` (229, 51000 y el `CHECK` del algoritmo), `MigrationsModelTests` |

2d-1 registra RF-ADM-006 y SEC-034 en `tools/gates/`. RF-ADM-015 espera su CA1 con el marcaje (2e). RF-ADM-005 CA1 tiene ya la adscripción con vigencia, pero le faltan los reportes por estructura histórica. RF-ADM-002 sigue sin registrarse porque falta el logotipo; su CA2 ya se prueba con trabajadores. RF-ADM-003 CA2 necesita las geocercas (BLK-F1-010).
