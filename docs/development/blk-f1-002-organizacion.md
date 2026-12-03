# BLK-F1-002 — Estructura organizacional, trabajadores y alcance

> **Estado (3-dic-2026):** en curso. La parte 2a (este PR) está lista; siguen 2b–2f.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001. Lo que falta de F0 depende del dueño: la suscripción de Azure para `dev` y `staging`, el spike BLK-F0-002, las cuentas de Apple y Google y la etiqueta de docs. Los bloques de F1 se integran en serie, en el orden de 10 §3.
>
> El bloque se entrega en partes, cada una en su PR:
>
> 1. **2a** (este PR): razones sociales, registros patronales IMSS y centros de trabajo (`/employers`, `/employers/{id}/registrations`, `/work-sites`), con la concurrencia de 07 §1.6 (`ETag` e `If-Match`) para toda la API (§1).
> 2. **2b**: áreas (árbol con tabla de cierre y movimiento con fecha efectiva) y equipos con su responsable. Los miembros de un equipo llegan en 2d, con los trabajadores.
> 3. **2c**: cifrado de sobre de los datos personales (06 §6): `IFieldEncryptor`, `compl.TenantDataKey` (una DEK por tenant y año, envuelta con la KEK de Key Vault) e índices ciegos para buscar CURP, RFC y NSS.
> 4. **2d**: `Employee`, `Employment` y `EmployeeAssignment`: alta con datos mínimos, ficha, asignaciones, traslado, baja y reingreso (RF-ADM-006 CA1/CA2, RF-ADM-015 CA1/CA2). También los miembros de los equipos con vigencia: un trabajador puede estar en varios equipos (D38).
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
- **Las listas se paginan por (nombre, id)** con la intercalación de la columna, igual en el `ORDER BY` y en la comparación del cursor; 50 por página, máximo 200. Los registros de una razón social caben en una página.
- **El representante legal es dato de la empresa para sus documentos.** No se registra en bitácoras: la auditoría solo guarda el tipo de comando y su resultado.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 07 §2.3 y API-Admin-Organization: el permiso `Employer.Manage` (solo ADM) y que los registros patronales los lea `Organization.View`.
- 07 §1.3: `DuplicateEmployerRfc`, `DuplicateRegistrationNumber`, `DuplicateWorkSiteCode` y `ReferenceInactive`.
- 07 API-Admin-Organization: la zona sugerida por entidad cuando falta `timeZone`, y las razones sociales de un centro como lista en su cuerpo (desde hoy y hasta hoy).

## 2. Trazabilidad

| ID | Dónde | Pruebas |
|---|---|---|
| RF-ADM-002 CA1 (RFC con formato inválido no se guarda) | `Rfc`, `EmployerRules`, `CK_Employer_Rfc` | `RfcTests.RF_ADM_002_CA1_…`, `StructureEndpointsTests.RF_ADM_002_CA1_an_rfc_with_an_invalid_format_is_not_saved` (mes 13, 30 de febrero, minúsculas, longitud, tipo de persona cruzado, año no bisiesto; RFC repetido → 409; RH → 403) |
| RF-ADM-002 CA2 (solo se desactiva) | Sin `DELETE`; `/deactivate` de razón social y registro | `StructureEndpointsTests.RF_ADM_002_CA2_…` (`DELETE` → 405, 428 sin `If-Match`, 412 con otra versión, inactiva conserva datos e historial, nada nuevo cuelga de ella) |
| RF-ADM-003 CA1 (zona sugerida) | `MexicanTimeZones`, `WorkSiteRules.Zone` | `AddressAndZoneTests.RF_ADM_003_CA1_…`, `StructureEndpointsTests.RF_ADM_003_CA1_an_address_in_hermosillo_suggests_america_hermosillo` (zona elegida se respeta, zona fuera de México → 400, `PUT` sin zona la sugiere otra vez) |
| 07 §1.6 (`ETag`, `If-Match`, 412, 428) | `EntityTags`, `IfMatchMiddleware`, `StructureWrites.Expect` | `EntityTagTests`, `StructureRulesTests.A_change_applies_only_to_the_version_its_if_match_names`, `StructureEndpointsTests.A_change_is_applied_only_on_the_version_the_client_read_…` |
| 07 §2.3 "HR (O)" (alcance de RH en centros) | `StructureWrites.Reaches`, `MayLink` | `StructureRulesTests.A_scope_reaches_a_work_site_…`, `StructureEndpointsTests.Human_resources_change_the_work_sites_of_their_scope_only_and_read_all_of_them` |
| O-3 (razones sociales de un centro con vigencia) | `WorkSiteEmployer`, `UpdateWorkSiteHandler` | `StructureEndpointsTests.The_employers_of_a_work_site_start_and_stop_today_…` |
| SEC-029, SEC-003 | `Organization.View`, `Organization.Manage`, `Employer.Manage`; RLS de `org` | `Tst050Tests` (matriz de roles y 404 entre tenants para las 13 operaciones nuevas) |
| SEC-002 (RLS en las tablas nuevas) | `010_rls.sql`, `table-classes.json` | `RlsCoverageTests` (la compuerta del *migrator* cubre las cuatro tablas) |
| 07 §1.5 (paginación por cursor) | `NameCursor`, `StructureQueries` | `StructureRulesTests.A_cursor_…`, `StructureEndpointsTests.The_employers_come_by_pages_of_a_cursor_…` |

Ningún RF se registra todavía en `tools/gates/implemented-rf.txt`. RF-ADM-002 incluye el logotipo y la prueba de CA2 con trabajadores (2d), y RF-ADM-003 CA2 necesita las geocercas (BLK-F1-010).
