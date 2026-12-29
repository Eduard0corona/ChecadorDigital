# BLK-F1-023, parte 23f — Método alternativo a la foto, sin justificación, que asigna RH

> **Estado (27-dic-2026):** en el PR [#556](https://github.com/Eduard0corona/ChecadorDigital/pull/556) (borrador), hacia `main`, segunda
> versión después de la revisión técnica del PR (head `f2839328`). Es la parte 23f de BLK-F1-023 (Selfie-evidencia); se integra a la nota
> del bloque cuando #552 se fusione. Esta nota no copia la del bloque: numera sus decisiones desde la 35, sus preguntas abiertas desde la 14
> y sus contradicciones desde la 14 para no chocar con las de 23a.
>
> **Qué es.** D27 y RF-VER-008 (MVP): quien no quiere tomarse la foto de evidencia pide un método alternativo **sin justificar** y RH se lo
> asigna; sus marcajes ya no exigen foto, quedan `Valid` si cumplen la alternativa y no llevan `SelfieMissing` ni ninguna otra señal por esa
> causa (CA1). También PRV-009, ADR-007 punto 4 ter y 05 ("RH le asigna una regla de verificación sin selfie sin exigir motivo"). Fila del
> plan del bloque: "23f | Método alternativo sin justificación que asigna RH … en la API y en la web de administración | BLK-F1-005, F1-008 |
> Nada."
>
> **No se habilita con esta parte.** Faltan las precondiciones de la sección «Precondiciones antes de habilitar» (solicitud del trabajador,
> retiro, reevaluación al cambiar de adscripción, ARCO y catálogo de alternativas).

## Lo que ya existía y lo que agrega esta parte

| Ya estaba en `main` | Qué agrega 23f |
|---|---|
| La regla de un trabajador es el valor `Verification.rule_id` de nivel `Employee` (06 ENT-VerificationRule), por `PUT /policies/{policy}/{key}` (BLK-F1-005 5d-1). La nota de BLK-F1-005 ya anunciaba que la excepción de D27 llegaría aquí. | La ruta declara `Policy.Manage` (HR O, ADM A, como la fila API-Admin-Policies de 07 §2.3) para **una operación explícita**: el borrador con `purpose: "PhotoAlternative"` despacha `AssignPhotoAlternativeCommand`. Sin `purpose`, la ruta es la configuración de siempre: `Policy.Configure` y motivo obligatorio (decisiones 35 y 36). |
| Solo el administrador (`Policy.Configure`) escribía valores, siempre con motivo obligatorio (06: `ChangeReason` nvc(400), no anulable). | RH (o el administrador) asigna la alternativa sin motivo; se guarda un texto de catálogo que solo esa operación escribe (decisión 36). La alternativa es exactamente la regla vigente menos la foto (decisión 37), con todas las comprobaciones bajo bloqueo (decisión 44). |
| `PUT /verification-rules/{id}` cambiaba la expresión de cualquier regla. | Una regla que es la alternativa de alguien, vigente o futura, no cambia de expresión (409 `RuleIsPhotoAlternative`; decisión 45). |
| TimeTracking evalúa solo los métodos de la regla del día (RN-141): una regla sin `SelfieEvidence` no pide foto ni la evalúa. | Nada que cambiar: con la regla del trabajador sin foto no hay `SelfieMissing`, ni revisión `IdentityNotVerified`, ni señal (decisión 41). Prueba de punta a punta (CA1). |
| El expediente UX-078 (pestañas Datos, Laboral y Movimientos). | La pestaña "Políticas" (parcial): la regla vigente, su origen y si pide foto, y el formulario del método alternativo, sin campo de motivo (decisión 42). |
| `ArcoMeasure.AssignAlternativeMethod` (oposición a la selfie, D27) sin ejecutor. | Nada: cuando exista, es una orden durable hacia Organization (pregunta 18 y precondiciones). |

## Decisiones y `SUPUESTO:`

35. `SUPUESTO:` **permiso** (revisada). 07 da `PUT /policies/{policy}/{key}` a "ADM", pero D27, RF-VER-008 y 05 dicen que RH asigna la
    alternativa, y 07 §2.3 da API-Admin-Policies a HR (O). La ruta declara `Policy.Manage` (`x-roles: HR, ADM`, `x-rf` con RF-VER-008),
    conserva la autenticación reciente (07 §2.2) y se divide en el *endpoint*, antes de que corran el validador o el *handler* de
    cualquiera de los dos comandos. El cuerpo ya llega deserializado (`PolicyValueDraft`): un JSON inválido o que no se puede leer es un
    400 del *framework* antes que cualquier 403, así que el 403 significa «antes de validar o ejecutar la configuración general», no
    «antes de leer el cuerpo» (precisión de la revisión del 27-dic):
    - **sin `purpose`**: resuelve el alcance de `Policy.Configure`; si no hay ninguno, 403 (como antes, cuando la ruta pedía
      `Policy.Configure`, ese 403 no llega al comando ni a su bitácora, aunque ahora se da después del *binding*); si lo hay, `SetPolicyValueCommand` con ese alcance;
    - **con `purpose`** (cualquier valor): resuelve el alcance de `Policy.Manage` y despacha `AssignPhotoAlternativeCommand`, con su propio
      validador y *handler*. Un valor distinto de `PhotoAlternative`, otra clave u otro nivel es 400 en `purpose`. El destino sigue las
      convenciones: otro tenant o inexistente 404, fuera del alcance 403.

    Ya no se infiere la operación por la falta de motivo (recomendación de la revisión a la 35). OpenAPI no tiene una extensión de permiso
    condicional: la descripción de la operación dice qué pide cada camino (Contradicción 14).
36. `SUPUESTO:` **sin justificación** (revisada). Con `purpose`, `changeReason` está prohibido (400 en `changeReason`: "se asigna sin
    motivo (D27)"). Sin `purpose`, `changeReason` vuelve a ser obligatorio siempre (`required: true`): su falta nunca representa la
    alternativa. Como `PolicyValue.ChangeReason` es NOT NULL y no hay migración, la operación guarda el texto de catálogo
    `PhotoAlternativeAssignment.Reason` ("Método alternativo a la foto de evidencia (D27): se asigna sin motivo."), igual para todos. Es la
    marca de la alternativa y solo la escribe la operación: el camino general rechaza ese texto como motivo (400 en `changeReason`) en
    cualquier forma que la base lea igual (decisión 49). El esquema de OpenAPI deja `changeReason` opcional
    porque un solo esquema no expresa la condición; la descripción la explica. Repetir exactamente el último valor (misma regla, mismo día,
    mismo texto) es idempotente y no pide `If-Match` (Contradicción 16).
37. `SUPUESTO:` **la alternativa es exactamente la regla vigente menos la foto** (revisada; recomendación de la revisión a la 15). La regla
    vigente es la de RN-220 el primer día del valor. La alternativa:
    - en cada modo tiene **el mismo conjunto de canales** (ni uno más ni uno menos: quitar un canal también penaliza);
    - en cada modo y tipo de marcaje, sus grupos `allOf`, como conjunto de conjuntos, son **iguales** a los de la regla vigente sin la foto
      (`WithoutPhoto`: la foto sale de cada grupo y un grupo que solo tenía la foto desaparece). No agrega GPS, geocerca ni otro método o
      grupo, ni deja de pedir uno;
    - no pide `SelfieEvidence` ni `FaceVerification` en ningún modo ni tipo.

    Si la regla vigente no pide foto ni verificación facial, no hay nada que reemplazar (`NoPhotoToReplace`). Motivos del dominio:
    `NoPhotoToReplace`, `AsksForPhoto`, `ChangesChannels`, `ChangesMethods`; en la API son 400 en `value`, en español, y cuando la regla no
    es elegible el mensaje dice que **quien administra** debe crear una regla igual a la vigente sin la foto, y que el trabajador no tiene
    que hacer nada. Esta derivación es el respaldo del MVP mientras no exista el catálogo de alternativas aprobadas (pregunta 15). Una
    alternativa que el trabajador ya tiene no es la base de la siguiente: el valor de alternativa del trabajador cuenta como el último valor
    de su serie que no es alternativa, o, si no hay, como si no existiera (deciden los niveles de la organización). Así una alternativa se
    cambia por otra contra lo que el trabajador tendría sin su preferencia, y RH nunca relaja una regla individual más estricta que puso el
    administrador. Sin relación laboral y adscripción ese día no hay regla con qué comparar: 400 en `validFrom` (falla cerrado). Dominio puro:
    `Domain/Verification/PhotoAlternative.cs`. Esta igualdad es necesaria, no suficiente: no prueba que el método que queda esté disponible
    para ese trabajador (precondición 5).
38. `SUPUESTO:` **la verificación facial cuenta como foto** (RF-VER-008: "alternativo a la foto y a la biometría"); en el MVP ninguna regla
    la puede pedir (fase 2), pero la comprobación ya la trata como foto.
39. `SUPUESTO:` **auditoría.** La asignación es un `PolicyChanged` como cualquier valor (y `PolicyValueEnded` del anterior): quién (actor y
    rol), cuándo, el trabajador por id y la regla por id; `ChangeReason` va como digest (campo personal) y `AuditEntry.Reason` queda vacío.
    Sin acción ni evento nuevos, para que nada distinga a estos trabajadores fuera del valor mismo. El comando rechazado también queda en la
    bitácora del *pipeline* (como cualquier comando).
40. `SUPUESTO:` **la preferencia no la retira un administrador** (revisada; recomendación de la revisión a la 35 y a la 16). Si la serie del
    trabajador tiene un valor de alternativa vigente el primer día del cambio o después, el camino general (con motivo) no cambia su regla:
    409 `PhotoAlternativeInForce`, comprobado bajo el bloqueo de la serie. RH o el administrador cambian una alternativa por otra con la
    operación. No hay flujo de retiro de la preferencia (lo pide el trabajador; pregunta 14): es precondición antes de habilitar.
41. `SUPUESTO:` **evaluación.** No se toca TimeTracking: la regla efectiva del día ya llega en el contexto del marcaje, y un método que la
    regla no pide no se evalúa. El *watchdog* de 23e debe decidir "foto exigida" con la regla congelada del marcaje (decisión 11 de 23a),
    así que tampoco dispara `EvidenceNotReceived` para la alternativa.
42. `SUPUESTO:` **web** (revisada). La pestaña "Políticas" de UX-078 muestra solo la regla de verificación (las demás claves están en "Ver
    política efectiva", UX-096). El formulario ofrece las reglas activas que no nombran la foto (filtro del cliente) y una fecha, y manda
    `purpose: "PhotoAlternative"` sin `changeReason`. Muestra lo que la API rechaza: los 400 en su campo (regla o fecha, con lo que debe
    corregir la administración), 403/404/409 con su detalle y `PolicyValuesBusy` como "vuelve a asignar en unos segundos". Sin reglas
    activas sin foto, dice que la administración debe crear una igual a la vigente sin la foto. Manda la ETag del último valor propio del
    trabajador y pide la confirmación de identidad como las demás pantallas de reglas.
43. `SUPUESTO:` **métricas y reportes (CA "las métricas no distinguen").** Ningún reporte ni métrica implementado usa el método, la regla o
    la foto. Cuando llegue MET-052 ("con foto / requeridas"), "requeridas" debe salir de la regla de cada marcaje, así que estos marcajes no
    cuentan como foto faltante, y su corte no incluye al trabajador. MET-041 (por estado) no cambia: no hay revisión por la falta de foto.
44. `SUPUESTO:` **todas las comprobaciones bajo bloqueo, en la transacción del CAS** (bloqueador de la revisión). El *handler* de la
    operación, dentro de la transacción del comando (`ExecuteInTransactionAsync`; `sp_getapplock` de dueño `Transaction`, 10 s):
    1. comprueba el destino (404/403) y toma el bloqueo de la serie del trabajador (`org.PolicyValue/{tenant}/Verification.rule_id/Employee/{id}`);
       bajo él, la repetición exacta, `If-Match` (428/412) y el primer día (409 `EffectiveDateConflict`);
    2. resuelve la regla vigente ese día y la serie que la da, y si es otra (centro, equipo, grupo, empleador u organización), toma también
       ese bloqueo;
    3. toma el bloqueo de cada regla (`org.VerificationRule/{tenant}/{regla}`): la alternativa y la vigente, en orden ascendente de id;
    4. solo entonces vuelve a resolver la regla vigente y lee la alternativa: existe (404) y está activa (400), la fecha está dentro de la
       adscripción actual (decisión 46), la serie y la regla vigentes son las que bloqueó (si no, 409 `PolicyValuesBusy`: se puede
       reintentar) y es la alternativa (decisión 37);
    5. escribe, audita y deja el evento `PolicyChangedV1`, todo en la misma transacción.

    **Orden de bloqueos:** serie del trabajador → serie de origen → reglas en orden ascendente. El camino general toma una sola serie y el
    cambio de una regla una sola regla, así que no hay ciclo; las lecturas no bloquean con READ_COMMITTED_SNAPSHOT (producción). Lo que
    **no** se bloquea, y se dice: el cambio de adscripción, equipo o grupo del trabajador entre la comprobación y el *commit* (la decisión
    46 exige la adscripción actual, pero no la congela), un nivel más específico que la organización agrega después, y, si la resolución
    es ambigua (dos equipos o grupos con reglas distintas), las series empatadas que no ganaron. Un cambio posterior de la regla de origen
    tampoco reevalúa la alternativa: es la tarea de la pregunta 17, precondición antes de habilitar.
45. `SUPUESTO:` **una regla que es alternativa no cambia de expresión** (recomendación de la revisión a la 16, obligatoria). El cambio de
    una regla toma primero el bloqueo de esa regla (el mismo de la decisión 44); bajo él, si algún valor `Verification.rule_id` de nivel
    `Employee` con el texto de catálogo, vigente o futuro (termina después de hoy o nunca), nombra la regla, cualquier cambio de expresión
    es 409 `RuleIsPhotoAlternative`: agregar la foto u otra cosa cambiaría el método de ese trabajador sin una asignación. El nombre sí
    cambia. El administrador crea otra regla y se reasigna. No hay operación para desactivar una regla (solo crear, leer, listar y
    reemplazar), así que no hay nada que proteger allí; cuando exista, debe tomar el mismo bloqueo y el mismo rechazo (dicho en el *handler*).
46. `SUPUESTO:` **la fecha de la alternativa está dentro de la adscripción actual.** La colocación del primer día (relación laboral y
    adscripción que empezaron al último, las mismas filas que toma `PolicyPlacements`; empleador, centro, equipos y grupos) debe ser la de
    hoy; si no, 400 en `validFrom`: "elige una fecha dentro de la adscripción actual". Sin colocación hoy, también 400.
47. `SUPUESTO:` **modelo de amenazas.** `docs/security/threat-model.md` no existe en esta rama ni en `main`: su v1 es de BLK-F1-034 (plan
    10). Crearlo aquí inventaría su formato, así que la entrada va en la sección «Entrada para el modelo de amenazas» de esta nota y en los
    cambios a docs propuestos.
48. `SUPUESTO:` **axe.** La pila de `vitest` de la web no tiene un *helper* de axe (axe solo está en las pruebas E2E de Playwright), así que
    no se agregó prueba de axe ni dependencia nueva.
49. `SUPUESTO:` **la marca se compara como la compara la base.** `ChangeReason` no tiene intercalación propia: hereda la de la base
    (`SQL_Latin1_General_CP1_CI_AS` en las pruebas), que compara sin mayúsculas, ancho ni kana y sin los espacios del final. Las
    consultas de la marca (`InForceFromAsync`, `NamesAsync`, la sustitución en `InForceAsync`) comparan en SQL, así que un motivo que
    solo cambiara mayúsculas o ancho habría pasado el rechazo exacto del camino general y se leería como la alternativa.
    `PhotoAlternativeAssignment.IsMarker` compara con `CompareInfo` invariante e `IgnoreCase | IgnoreWidth | IgnoreKanaType`, sin los
    espacios del final; los acentos cuentan, como en esa intercalación. Se encontró al revisar esta revisión antes de subirla.

## Preguntas abiertas

Las cinco tienen una recomendación técnica registrada en la revisión del PR (head `f2839328`). Son recomendaciones de diseño, no
aprobaciones del dueño: quedan **pendientes de formalizar** en el PR de documentación.

14. **La solicitud del trabajador desde la app** (UX-005). *Recomendación registrada, pendiente de formalizar:* un comando propio en una
    rebanada posterior, con la identidad de la sesión, un tipo de solicitud D27 dirigido a RH, sin motivo ni texto libre obligatorio (un
    comentario voluntario, si hace falta, separado y protegido); idempotente, con estado, vigencia, atención, aviso genérico y sin
    duplicar trámites; no exigir ARCO para la vía ordinaria. Mientras no se asigna la regla, el trabajador checa por una vía no fotográfica
    autorizada, sin penalización (D18/D27/PRV-009), y nunca una exención automática de todas las verificaciones. Tampoco hay flujo de retiro
    de la preferencia (decisión 40). Nada de eso se construyó aquí.
15. **¿Una clave para las alternativas permitidas?** *Recomendación aplicada en parte, pendiente de formalizar:* catálogo o valor versionado
    de alternativas aprobadas por centro o grupo, con referencias a versiones inmutables de reglas, validado al configurar y aplicable por
    fecha y alcance. Para el MVP se conserva la derivación de RN-220 como respaldo, ahora estricta (decisión 37): ni canales menos, ni
    métodos o grupos de más, ni una regla sin foto que reemplazar. Si no hay alternativa viable, es configuración que corrige la
    administración, no el trabajador (el mensaje lo dice).
16. **Editar una regla asignada como alternativa.** *Recomendación aplicada:* el cambio de expresión se rechaza bajo bloqueo (decisión 45),
    no solo se advierte. Pendiente de formalizar: versiones inmutables por vigencia (publicar otra versión para quien sí la tenga autorizada)
    en lugar del rechazo, y la desactivación cuando exista.
17. **Cambio de centro, grupo, política base, regla o vínculo después.** *Recomendación registrada, pendiente de formalizar:* una tarea
    idempotente para RH autorizado, con referencia mínima y vigencia, que revalide por fecha y versión, sin restituir la foto ni permisos del
    RH anterior y sin señal por la ausencia; un cambio de método es una asignación nueva prospectiva. El *watchdog* de #552 y MET-052 usan la
    exigencia congelada del marcaje. No se construyó: precondición antes de habilitar.
18. **ARCO.** *Recomendación registrada, pendiente de formalizar:* Compliance conserva folio, resolución y autorización y, por un contrato
    estrecho e idempotente, pide la ejecución a Organization/RH, que evalúa la alternativa, sin pedir motivo, y devuelve una confirmación
    verificable. Con una alternativa inequívoca y autorizada, ejecutar el mismo comando de Organization con un servicio identificado; si no,
    una tarea durable para RH. Nunca marcar `Effected` por encolar una tarea o responder 202. No se construyó.

## Precondiciones antes de habilitar

Esta parte deja la operación y sus protecciones; **no** se debe habilitar para trabajadores reales sin:

1. **La solicitud del trabajador (pregunta 14)**: su propio comando, sin motivo, idempotente, con estado y aviso genérico, y la vía no
   fotográfica mientras RH asigna; y el **retiro** de la preferencia por el trabajador, también sin motivo (decisión 40).
2. **La tarea de reevaluación (pregunta 17)**: idempotente, para RH autorizado, al cambiar centro, equipo, grupo, política base, regla de
   origen o vínculo, sin restituir la foto.
3. **La orden durable de ARCO (pregunta 18)**: de Compliance hacia Organization, con confirmación verificable; nunca `Effected` por encolar.
4. **La concurrencia con la adscripción y el alcance**: hoy la decisión 46 exige la adscripción actual pero no bloquea su cambio entre la
   comprobación y el *commit*, ni los niveles más específicos que aparezcan después, ni las series empatadas de una resolución ambigua
   (decisión 44). Tampoco la **autorización**: el alcance de `Policy.Manage` sobre el trabajador (404/403) se comprueba antes de los
   bloqueos, así que un cambio de equipo, grupo o adscripción entre esa comprobación y el *commit* podría dejar una escritura fuera del
   alcance de quien la hizo. Hay que validar destino, alcance y regla bajo una frontera compartida o una versión efectiva antes de exhibir
   la operación a usuarios reales. Las 20 rondas en paralelo prueban solo la carrera entre la asignación y el cambio de la regla, no estas.
5. **El catálogo de alternativas y un método accesible (pregunta 15)**, que reemplaza la derivación estricta de la decisión 37. La
   igualdad estructural es una condición necesaria del respaldo, no prueba que el método que queda esté disponible: `WithoutPhoto`
   convierte «QR o foto» en «QR» sin demostrar que haya un kiosco activo con QR, ni el canal o la ubicación efectivos, para quien antes
   podía marcar solo con foto; y un grupo de «solo foto» desaparece, así que puede no quedar ningún método verificable para ese tipo de
   marcaje. No se fuerza QR ni GPS ni se inventa verificación. Antes de trabajadores reales: un catálogo versionado por centro o grupo y
   pruebas de que el método es accesible por contexto, canal y fecha (sin QR disponible, solo foto, QR o foto, red fuera de la sede y
   traslado). Si no hay alternativa factible, la solicitud queda pendiente con una tarea para la administración y una vía de registro sin
   penalización (D27); no se vuelve a pedir la foto ni se muestra «preferencia resuelta». La decisión del catálogo y el tratamiento real
   siguen pendientes.
6. **La desactivación de reglas**, si llega, con el bloqueo y el rechazo de la decisión 45.

## Entrada para el modelo de amenazas

Para `docs/security/threat-model.md` cuando exista (BLK-F1-034):

| Amenaza | Mitigación en 23f | Riesgo residual |
|---|---|---|
| RH usa la ruta de valores (ahora `Policy.Manage`) para escribir otra clave, otro nivel u otra regla (elevación de privilegio). | Sin `purpose`, el *endpoint* exige `Policy.Configure` (403 antes de validar o ejecutar la configuración; un cuerpo que no se deserializa es 400 antes). Con `purpose`, solo `Verification.rule_id` de un trabajador del alcance de `Policy.Manage`, con una regla estrictamente derivada. TST-050 (SEC-029, SEC-003). | Ninguno conocido en el código; la matriz de 07 debe declararlo (cambio 1). |
| Una carrera entre la asignación y el cambio de la regla deja una alternativa que pide la foto (manipulación). | Bloqueos de serie y de regla, comprobaciones bajo ellos y en la transacción del CAS (decisión 44); el cambio de regla rechaza 409 (decisión 45). Prueba paralela de 20 rondas y pruebas deterministas. | Cambios de adscripción, niveles nuevos y empates no bloqueados (precondición 4). |
| Un administrador retira la preferencia con un cambio "normal" de regla (negación de un derecho). | 409 `PhotoAlternativeInForce` en el camino general (decisión 40). | No hay flujo de retiro legítimo todavía (precondición 1). |
| Se guarda o filtra el motivo del trabajador (divulgación). | No se pide ni se acepta motivo; se guarda un texto de catálogo igual para todos; ningún evento ni acción distingue a estos trabajadores. | Ninguno conocido. |
| Alguien escribe el texto de catálogo para fingir una alternativa (suplantación de la marca). | El camino general rechaza ese texto en cualquier forma que la base lea igual: mayúsculas, ancho, espacios al final (400; decisión 49). | Una escritura directa en la base, fuera de la API, no está cubierta (igual que cualquier otro valor). |
| Una asignación sin rastro (repudio). | `PolicyChanged` con actor y rol, autenticación reciente, `If-Match`. | Ninguno conocido. |

## Contradicciones o huecos de los documentos

14. **07 frente a D27.** La fila de `PUT /policies/{policy}/{key}` dice "ADM"; D27, RF-VER-008 y 05 dicen que RH asigna la alternativa, y la
    matriz de 07 §2.3 da API-Admin-Policies a HR (O). Se resolvió con la decisión 35 (operación explícita con `purpose`).
15. **RF-VER-008 nombra alternativas que no existen en el MVP.** "PIN + geocerca" (RN-142 no tiene método PIN) y "confirmación del
    supervisor" (el canal `SupervisorAssisted` es de fase 2 y la regla lo rechaza). Hoy solo hay QR rotativo, geocerca, ubicación libre e IP.
16. **06 ENT-PolicyValue frente a "sin justificar".** `ChangeReason` es obligatorio (nvc 400, NOT NULL); D27 pide no justificar. Se guarda un
    texto de catálogo que solo escribe la operación (decisión 36).
17. **09 UX-005 sin API.** La pantalla de la app envía una solicitud (y la guarda como borrador sin red) que ninguna operación de 07 recibe
    (pregunta 14).
18. **07 no tiene códigos para estas protecciones.** `PhotoAlternativeInForce` y `RuleIsPhotoAlternative` (409) son nuevos; `PolicyValuesBusy`
    (409) ya existía y ahora también cubre el bloqueo de una regla.

## Trazabilidad

| Origen | Código | Prueba |
|---|---|---|
| D27, RF-VER-008 (descripción), PRV-009, recomendación a la pregunta 15 | `PhotoAlternative` (dominio, estricto) | `PhotoAlternativeTests` (38 casos) |
| D27, RF-VER-008 CA1, 05, 07 §2.2 y §2.3, 06 ENT-PolicyValue | `PhotoAlternativeAssignment` (`AssignPhotoAlternativeCommand`, su validador y su *handler*), `PolicyValues` (`SetPolicyValueHandler`, `PolicyValueWriter`), `PolicyValueEndpoints` | `StructureEndpointsTests.PhotoAlternative.cs` (5 pruebas `RF_VER_008_CA1_…`: CA1 de punta a punta, la operación explícita y el camino general, `If-Match`/repetición/autenticación reciente, adscripción actual y regla vigente sin foto, y la regla individual del administrador como base) |
| Bloqueador de la revisión, pregunta 16 | `PhotoAlternativeAssignment.LockRulesAsync`, `VerificationRuleRules.LockAsync`, `UpdateVerificationRuleHandler` | `StructureEndpointsTests.PhotoAlternativeLocks.cs` (7 pruebas `RF_VER_008_CA1_…`: protección de la regla, los dos órdenes, cuatro intercalados deterministas con un bloqueo que la prueba sostiene y 20 rondas en paralelo) |
| SEC-028, SEC-029, SEC-003 (TST-050) | `Policies_Set` con `Policy.Manage` | `Tst050Tests` (fixture `Policies_Set`: la operación sobre un trabajador sembrado cuyo centro pide la foto) |
| UX-078 (pestaña "Políticas", parcial), 09 §2.5 | `PersonPolicies.tsx`, `rule.ts` (`asksForPhoto`) | `PersonPolicies.test.tsx` (12), `PersonRecord.test.tsx` (pestañas) |

RF-VER-008 **no** se agrega a `tools/gates/implemented-rf.txt`: CA1 queda cubierto por pruebas `RF_VER_008_CA1_…`, pero CA2 (la foto no va a
ningún servicio facial, verificable en la bitácora del proveedor) depende de la regla de arquitectura 12 de 23a y de las partes 23c/23e, que no
están en `main`, y faltan las precondiciones.

## Pruebas

Resultado en esta rama (27-dic-2026), con `PATH=/root/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 TESTINGPLATFORM_TELEMETRY_OPTOUT=1`:

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 advertencias, 0 errores.
- `Jornada.Modules.Organization.Tests` 832/832 (47 en `PhotoAlternativeTests`), `Jornada.Api.Tests` 320/320, `Jornada.ArchitectureTests`
  241/241, `Jornada.Modules.TimeTracking.Tests` 539/539, `Jornada.SharedKernel.Tests` 425/425.
- `Jornada.IntegrationTests` (Testcontainers), un filtro por corrida: `--filter-method "*RF_VER_008*"` 12/12 (en las 20 rondas en
  paralelo, con la salida a destiempo de hasta 80 ms: 13 veces ganó la asignación y 7 el cambio de regla, en dos corridas; sin 5xx); `--filter-class "*Tst050Tests"` 4/4;
  `--filter-class "*VerificationRuleEndpointsTests"` 4/4; `--filter-method "*RF_ADM_012*"` 7/7; `*RF_ADM_003_CA2*` 1/1; `*RF_VER_010_CA3*` 1/1.
- Web: `typecheck` y `lint` de `@jornada/web` en verde; `vitest` de `src/pages/people` y `src/pages/policies` 248/248 (11 archivos).
  `@jornada/i18n`: `typecheck`, `lint` y 12/12. La suite completa de la web con Node v24.24.0 (`npx -y -p node@24 node
  node_modules/vitest/vitest.mjs run`): 96 archivos, 2052/2052; el `zip.test.ts` que fallaba con Node 22 pasa con Node 24.
- `npx prettier --check` y `dotnet format --verify-no-changes` en los archivos tocados; `check_banned_packages`, `check_rf_tests`,
  `check_sec_tests`, `check_expand_contract --base origin/main --head HEAD` (0 migraciones) y `check_conventional_commits`: en verde.

## Mutaciones manuales

Una por vez sobre el árbol de trabajo, restaurado después de cada una, con un *script* que aplica el cambio, compila y corre las pruebas
indicadas; las de dominio con `PhotoAlternativeTests`, las de la API con la prueba de integración que nombra la tabla y las de la web con
`PersonPolicies.test.tsx`.

Sobre el árbol de esta revisión: **27 mutaciones distintas, las 27 mueren** con las pruebas finales (29 corridas válidas). M19 se midió dos
veces: la primera forma (`if (false)`) no compilaba con `-warnaserror` y no cuenta; la segunda (`values.Count < 0 && …`) murió. M20 y M21
**sobrevivieron** en la primera corrida (ninguna prueba cambiaba la serie de origen mientras la asignación esperaba, ni tenía una regla
individual como base): se agregaron `…the_assignment_is_refused_when_the_series_that_gives_the_rule_in_force_changes_while_it_waits` y
`…an_individual_rule_of_the_administrator_stays_the_base_of_every_alternative_of_the_worker`, y las dos murieron después. M22 se midió solo
después de agregar `…the_assignment_waits_for_a_change_of_the_series_that_gives_the_rule_in_force_and_is_then_refused` (se previó que
sobreviviría sin ella, pero no se midió antes).

| # | Mutación | Dónde | Prueba que la mata |
|---|---|---|---|
| M01 | Sin `NoPhotoToReplace` | `PhotoAlternative.Check` | `PhotoAlternativeTests` (2) |
| M02 | Canales: `SetEquals` → `IsSupersetOf` (se pueden agregar) | `PhotoAlternative.Check` | `An_alternative_never_adds_a_channel_…` (3) |
| M03 | Canales: `SetEquals` → `IsSubsetOf` (se pueden quitar) | `PhotoAlternative.Check` | `An_alternative_never_drops_…` (6) |
| M04 | Grupos: `SetEquals` → `IsSupersetOf` | `PhotoAlternative.Check` | `An_alternative_asks_for_the_same_groups_…` (6) |
| M05 | Grupos: `SetEquals` → `IsSubsetOf` | `PhotoAlternative.Check` | `An_alternative_asks_for_the_same_groups_…` (3) |
| M06 | La clave del grupo no se ordena | `PhotoAlternative.Groups` | `…the_order_of_the_groups_…` |
| M07 | La verificación facial no cuenta como foto | `PhotoAlternative.PhotoMethods` | `The_face_verification_counts_as_the_photo` (2) |
| M08 | Se compara con la regla vigente sin quitarle la foto | `PhotoAlternative.Check` | 17 de `PhotoAlternativeTests` |
| M09 | Sin la comprobación de la adscripción actual | `AssignPhotoAlternativeHandler` | `…assigned_from_a_day_of_the_current_adscription_…` |
| M10 | La asignación no toma los bloqueos de las reglas | `AssignPhotoAlternativeHandler` | `…the_assignment_checks_the_rule_as_it_is_once_it_holds_its_lock` |
| M11 | El cambio de regla no toma su bloqueo | `UpdateVerificationRuleHandler` | `…the_change_of_a_rule_checks_the_alternatives_as_they_are_…` |
| M12 | El cambio de regla sin la protección de la pregunta 16 | `UpdateVerificationRuleHandler` | `…keeps_its_expression_while_the_alternative_is_in_force_or_future` |
| M13 | La protección cuenta también las alternativas terminadas | `PhotoAlternativeAssignment.NamesAsync` | `…keeps_its_expression_…` |
| M14 | El camino general sin el 409 `PhotoAlternativeInForce` | `SetPolicyValueHandler` | `…the_alternative_is_an_explicit_operation_…` |
| M15 | Con `purpose` se acepta `changeReason` | `AssignPhotoAlternativeValidator` | `…the_alternative_is_an_explicit_operation_…` |
| M16 | El camino general acepta el texto de catálogo como motivo | `PolicyValueRules.Errors` | `…the_alternative_is_an_explicit_operation_…` |
| M17 | El camino general sin la puerta de `Policy.Configure` | `PolicyValueEndpoints.SetAsync` | `…the_alternative_is_an_explicit_operation_…` |
| M18 | Con `purpose`, cualquier clave o nivel | `AssignPhotoAlternativeValidator` | `…the_alternative_is_an_explicit_operation_…` |
| M19 | La alternativa propia vigente es la base (no se sustituye) | `AssignPhotoAlternativeHandler.InForceAsync` | `…an_individual_rule_of_the_administrator_…` |
| M20 | Sin comparar serie y regla vigentes con las bloqueadas | `AssignPhotoAlternativeHandler` | `…the_series_that_gives_the_rule_in_force_changes_while_it_waits` |
| M21 | La regla individual anterior no sustituye a la alternativa propia | `AssignPhotoAlternativeHandler.InForceAsync` | `…an_individual_rule_of_the_administrator_…` |
| M22 | La serie de origen no se bloquea | `AssignPhotoAlternativeHandler` | `…waits_for_a_change_of_the_series_…` |
| M23 | La marca se compara exacta (ordinal), no como la base | `PhotoAlternativeAssignment.IsMarker` | `A_reason_the_database_reads_as_the_marker_is_the_marker` (4 de 9 casos fallan) |
| W01 | La web no manda `purpose` | `PersonPolicies.tsx` | `RF_VER_008_CA1_human_resources_assign_a_rule_without_the_photo_as_its_own_operation_…` |
| W02 | `PolicyValuesBusy` se muestra como rechazo | `PersonPolicies.tsx` | `shows the refusal 409 PolicyValuesBusy …` |
| W03 | Sin el aviso de "no hay regla sin foto" | `PersonPolicies.tsx` | `without an active rule without the photo, …` |
| W04 | Otro 409 cae en el error genérico | `PersonPolicies.tsx` | `shows the refusal 409 EffectiveDateConflict …` |

Después de las mutaciones el árbol se restauró, la solución compila en Release con `-warnaserror` y `*RF_VER_008*` da 12/12.

## Tamaño

Contra el punto de partida de la rama con `origin/main` (`6564e6e8`), con esta revisión (entre paréntesis, la primera versión, `f2839328`):

| Parte | Archivos | Líneas |
|---|---|---|
| Código (`src/`) | 7 (5) | +798 −113 (+288 −18) |
| Pruebas .NET (`tests/`) | 5 (4) | +1032 −7 (+374 −10) |
| Web: código e i18n | 6 (6) | +458 −2 (+435 −2) |
| Web: pruebas | 2 (2) | +379 −1 (+333 −1) |
| Generado (`openapi/v1.json`, cliente Orval) | 4 (4) | +27 −16 (+11 −10) |
| Esta nota | 1 (1) | +304 (+164) |

Código y pruebas suman unas 2 670 líneas agregadas, por encima de la guía de ~1 500 por parte. No se partió: el bloqueador de la revisión
(comprobaciones bajo bloqueo), las guardas de la regla y del camino general y la alternativa estricta protegen la misma escritura, y
separarlas dejaría en `main` una operación de RH sin alguna de esas protecciones. Para revisarla conviene ir commit por commit (código,
pruebas, web, nota). La revisión del 27-dic recomienda aceptarlo como excepción técnica a la guía, por esa razón, y revisarlo por cortes
independientes: contrato y autorización; derivación pura; transacción y bloqueos; web; pruebas. Queda como recomendación pendiente de que
el dueño la formalice; el tamaño y el CI no acreditan RF-VER-008 completo.

## Cambios a docs propuestos

Para un PR de documentación (`docs/normative/**` no se tocó):

1. **07 API-Admin-Policies, `PUT /policies/{policy}/{key}`:** roles "ADM; HR solo la operación del método alternativo"; `x-permission:
   Policy.Manage`; campo `purpose` (único valor `PhotoAlternative`): con él, solo `Verification.rule_id` de un trabajador del alcance, sin
   `changeReason` (400), regla exactamente igual a la vigente menos la foto (400 en `value`) y fecha en la adscripción actual (400 en
   `validFrom`); sin él, `Policy.Configure` (403) y `changeReason` obligatorio, que no puede ser el texto de catálogo (400). Códigos nuevos:
   409 `PhotoAlternativeInForce` y, en `PUT /verification-rules/{id}`, 409 `RuleIsPhotoAlternative`; `PolicyValuesBusy` cubre también el
   bloqueo de la regla (Contradicciones 14 y 18).
2. **06 ENT-PolicyValue:** `ChangeReason` del método alternativo es el texto de catálogo "Método alternativo a la foto de evidencia (D27):
   se asigna sin motivo.", que marca la alternativa y solo escribe la operación; o volverlo anulable con una migración de expansión en un PR
   de código y marcar la alternativa con una columna propia (Contradicción 16).
3. **02 RF-VER-008:** alinear las alternativas con RN-142 (QR, geocerca, ubicación, IP; PIN y confirmación del supervisor en fase 2 o fuera)
   y definir "según la política del centro o grupo" como en la decisión 37, o crear el catálogo de la pregunta 15 (Contradicción 15).
4. **07 y 06 (`req.Request`):** la operación o el tipo de solicitud del trabajador de UX-005, con su comentario opcional y sin motivo
   obligatorio, y el retiro de la preferencia (pregunta 14).
5. **04 MET-052:** "requeridas" se cuenta con la regla de cada marcaje, así que la alternativa no cuenta como foto faltante (decisión 43).
6. **10 BLK-F1-023 y BLK-F1-034:** 23f hecha sin habilitar; las precondiciones de esta nota como partes posteriores; la entrada de esta nota
   en el modelo de amenazas (decisión 47).
7. **Registro de aprobaciones:** formalizar las recomendaciones a las preguntas 14 a 18.
