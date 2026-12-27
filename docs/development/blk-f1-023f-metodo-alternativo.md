# BLK-F1-023, parte 23f — Método alternativo a la foto, sin justificación, que asigna RH

> **Estado (27-dic-2026):** en el PR [#556](https://github.com/Eduard0corona/ChecadorDigital/pull/556) (borrador), hacia `main`. Es la parte 23f de BLK-F1-023 (Selfie-evidencia); se integra a la nota del bloque
> cuando #552 se fusione. Esta nota no copia la del bloque: numera sus decisiones desde la 35, sus preguntas abiertas desde la 14 y sus
> contradicciones desde la 14 para no chocar con las de 23a.
>
> **Qué es.** D27 y RF-VER-008 (MVP): quien no quiere tomarse la foto de evidencia pide un método alternativo **sin justificar** y RH se lo
> asigna; sus marcajes ya no exigen foto, quedan `Valid` si cumplen la alternativa y no llevan `SelfieMissing` ni ninguna otra señal por esa
> causa (CA1). También PRV-009, ADR-007 punto 4 ter y 05 ("RH le asigna una regla de verificación sin selfie sin exigir motivo"). Fila del
> plan del bloque: "23f | Método alternativo sin justificación que asigna RH … en la API y en la web de administración | BLK-F1-005, F1-008 |
> Nada."

## Lo que ya existía y lo que agrega esta parte

| Ya estaba en `main` | Qué agrega 23f |
|---|---|
| La regla de un trabajador es el valor `Verification.rule_id` de nivel `Employee` (06 ENT-VerificationRule), por `PUT /policies/{policy}/{key}` (BLK-F1-005 5d-1). La nota de BLK-F1-005 ya anunciaba que la excepción de D27 llegaría aquí. | La ruta pasa a `Policy.Manage` (HR O, ADM A, como la fila API-Admin-Policies de 07 §2.3). Sin `changeReason`, el valor es el método alternativo: solo `Verification.rule_id` de un trabajador del alcance, con una regla que es la alternativa (decisión 37). |
| Solo el administrador (`Policy.Configure`) escribía valores, siempre con motivo obligatorio (06: `ChangeReason` nvc(400), no anulable). | RH asigna la alternativa sin motivo; se guarda un texto de catálogo, nunca el motivo de nadie (decisión 36). Con motivo, todo sigue igual y es del administrador. |
| TimeTracking evalúa solo los métodos de la regla del día (RN-141): una regla sin `SelfieEvidence` no pide foto ni la evalúa. | Nada que cambiar: con la regla del trabajador sin foto no hay `SelfieMissing`, ni revisión `IdentityNotVerified`, ni señal (decisión 41). Prueba de punta a punta (CA1). |
| El expediente UX-078 (pestañas Datos, Laboral y Movimientos). | La pestaña "Políticas" (parcial): la regla vigente, su origen y si pide foto, y el formulario del método alternativo, sin campo de motivo (decisión 42). |
| `ArcoMeasure.AssignAlternativeMethod` (oposición a la selfie, D27) sin ejecutor. | Nada: cuando exista, debe usar esta misma ruta (pregunta 18). |

## Decisiones y `SUPUESTO:`

35. `SUPUESTO:` **permiso.** 07 da `PUT /policies/{policy}/{key}` a "ADM", pero D27, RF-VER-008 y 05 dicen que RH asigna la alternativa,
    y 07 §2.3 da API-Admin-Policies a HR (O). La ruta declara `Policy.Manage` (`x-roles: HR, ADM`, `x-rf` con RF-VER-008) y conserva la
    autenticación reciente (07 §2.2: cambiar reglas de verificación). El handler resuelve los dos alcances: con `changeReason` exige
    `Policy.Configure` sobre el destino (lo de siempre); sin él, `Policy.Manage` sobre el trabajador. Quien no tiene `Policy.Configure`
    recibe 400 en `changeReason` si manda motivo con la regla de un trabajador, y 403 con cualquier otro valor (Contradicción 14).
36. `SUPUESTO:` **sin justificación.** El borrador no lleva `changeReason` (ahora opcional en el contrato; el validador solo lo deja faltar
    para `Verification.rule_id` de nivel `Employee`). Como `PolicyValue.ChangeReason` es NOT NULL y no hay migración, se guarda el texto de
    catálogo `PhotoAlternativeAssignment.Reason` ("Método alternativo a la foto de evidencia (D27): se asigna sin motivo."), igual para todos.
    Repetir el mismo `PUT` sin motivo es idempotente (compara con ese texto). El administrador puede mandar la alternativa sin motivo o
    cualquier regla con motivo (Contradicción 16).
37. `SUPUESTO:` **qué es "la alternativa configurada … según la política del centro o grupo".** Ninguna clave de 03 §12.3 ni tabla de 06
    lista las alternativas de un centro o grupo (pregunta 15). Se toma la regla vigente del trabajador el primer día del valor (RN-220, con
    el valor propio del trabajador si lo tiene) **menos la foto**: la alternativa no pide `SelfieEvidence` ni `FaceVerification` en ningún
    modo ni tipo de marcaje; en cada modo sus canales están entre los de la regla vigente; y en cada modo y tipo, cada grupo que la regla
    vigente pide además de la foto tiene un grupo de la alternativa cuyos métodos están todos en él (lo que pasa la alternativa pasa ese
    grupo). Puede pedir más en lugar de la foto ("QR rotativo … según la política"). Las reglas las crea el administrador; RH elige entre las
    existentes. Sin relación laboral y adscripción ese día no hay regla con qué comparar: 400 en `validFrom` (falla cerrado). Dominio puro:
    `Domain/Verification/PhotoAlternative.cs`.
38. `SUPUESTO:` **la verificación facial cuenta como foto** (RF-VER-008: "alternativo a la foto y a la biometría"); en el MVP ninguna regla
    la puede pedir (fase 2), pero la comprobación ya la excluye.
39. `SUPUESTO:` **auditoría.** La asignación es un `PolicyChanged` como cualquier valor (y `PolicyValueEnded` del anterior): quién (actor y
    rol), cuándo, el trabajador por id y la regla por id; `ChangeReason` va como digest (campo personal) y `AuditEntry.Reason` queda vacío.
    Sin acción ni evento nuevos, para que nada distinga a estos trabajadores fuera del valor mismo.
40. `SUPUESTO:` **volver a la foto o ampliar.** Una regla con foto, con un canal más o con un método menos es del administrador, con motivo.
    RH puede cambiar una alternativa por otra solo si cubre la vigente (que ya incluye la alternativa anterior del trabajador).
41. `SUPUESTO:` **evaluación.** No se toca TimeTracking: la regla efectiva del día ya llega en el contexto del marcaje, y un método que la
    regla no pide no se evalúa. El *watchdog* de 23e debe decidir "foto exigida" con la regla del marcaje (decisión 11 de 23a), así que
    tampoco dispara `EvidenceNotReceived` para la alternativa.
42. `SUPUESTO:` **web.** La pestaña "Políticas" de UX-078 muestra solo la regla de verificación (las demás claves están en "Ver política
    efectiva", UX-096). El formulario ofrece las reglas activas que no nombran la foto (filtro del cliente) y una fecha; la API decide si la
    regla es la alternativa de ese trabajador y la web muestra su respuesta. Manda la ETag del último valor propio del trabajador y pide la
    confirmación de identidad como las demás pantallas de reglas.
43. `SUPUESTO:` **métricas y reportes (CA "las métricas no distinguen").** Ningún reporte ni métrica implementado usa el método, la regla o
    la foto. Cuando llegue MET-052 ("con foto / requeridas"), "requeridas" debe salir de la regla de cada marcaje, así que estos marcajes no
    cuentan como foto faltante, y su corte no incluye al trabajador. MET-041 (por estado) no cambia: no hay revisión por la falta de foto.

## Preguntas abiertas

14. `PREGUNTA ABIERTA:` **la solicitud del trabajador desde la app** (UX-005: "Enviamos tu solicitud a RH…", con borrador sin red). 07 no
    tiene operación para pedir el método alternativo y 06 `req.Request.RequestType` no tiene un tipo para ello, así que no se creó ningún
    endpoint. Mientras tanto la solicitud llega a RH fuera del sistema (o como oposición ARCO). Propuesta para el PR de docs: un tipo de
    solicitud o una operación propia, con el comentario opcional de UX-005 y nunca un motivo obligatorio; la pantalla de la app espera a BLK-F1-014 (23g).
15. `PREGUNTA ABIERTA:` **¿una clave para las alternativas permitidas?** RF-VER-008 dice "según la política del centro o grupo". Si el dueño
    quiere una lista explícita por nivel (por ejemplo `Verification.alternative_rule_ids`), reemplaza la comparación de la decisión 37.
16. `PREGUNTA ABIERTA:` **editar una regla asignada como alternativa.** `PUT /verification-rules/{id}` conserva el id y sube la versión: el
    administrador podría agregar la foto a una regla que es la alternativa de alguien, y ese trabajador volvería a ver la foto sin aviso.
    Propuesta: rechazar o advertir al editar una regla que nombra un valor de alternativa (se reconocen por el texto de catálogo). No se
    construyó aquí.
17. `PREGUNTA ABIERTA:` **cambio de centro o grupo después.** El valor del trabajador sigue ganando (RN-220) aunque cambie de centro, así que
    no se le imponen los métodos del centro nuevo. ¿Se avisa a RH en el cambio de adscripción, o se revisa la alternativa?
18. `PREGUNTA ABIERTA:` **ARCO.** La tabla de 08 §4.10 resuelve la oposición a la selfie con "método alternativo sin justificar"; cuando exista el
    ejecutor de `ArcoMeasure.AssignAlternativeMethod`, ¿asigna una regla por sí mismo (¿cuál?) o crea la tarea para RH?

## Contradicciones o huecos de los documentos

14. **07 frente a D27.** La fila de `PUT /policies/{policy}/{key}` dice "ADM"; D27, RF-VER-008 y 05 dicen que RH asigna la alternativa, y la
    matriz de 07 §2.3 da API-Admin-Policies a HR (O). Se resolvió con la decisión 35.
15. **RF-VER-008 nombra alternativas que no existen en el MVP.** "PIN + geocerca" (RN-142 no tiene método PIN) y "confirmación del
    supervisor" (el canal `SupervisorAssisted` es de fase 2 y la regla lo rechaza). Hoy solo hay QR rotativo, geocerca, ubicación libre e IP.
16. **06 ENT-PolicyValue frente a "sin justificar".** `ChangeReason` es obligatorio (nvc 400, NOT NULL); D27 pide no justificar. Se guarda un
    texto de catálogo (decisión 36).
17. **09 UX-005 sin API.** La pantalla de la app envía una solicitud (y la guarda como borrador sin red) que ninguna operación de 07 recibe
    (pregunta 14).

## Trazabilidad

| Origen | Código | Prueba |
|---|---|---|
| D27, RF-VER-008 (descripción), PRV-009 | `PhotoAlternative` (dominio) | `PhotoAlternativeTests` (23 casos) |
| D27, RF-VER-008 CA1, 05, 07 §2.2 y §2.3, 06 ENT-PolicyValue | `PhotoAlternativeAssignment`, `PolicyValues` (`SetPolicyValueHandler`), `PolicyValueEndpoints` | `StructureEndpointsTests.RF_VER_008_CA1_human_resources_assign_the_alternative_…`, `…RF_VER_008_CA1_only_the_alternative_goes_without_a_reason_…` |
| SEC-028, SEC-029, SEC-003 (TST-050) | `Policies_Set` con `Policy.Manage` | `Tst050Tests` (fixture `Policies_Set`: la alternativa de un trabajador sembrado) |
| UX-078 (pestaña "Políticas", parcial), 09 §2.5 | `PersonPolicies.tsx`, `rule.ts` (`asksForPhoto`) | `PersonPolicies.test.tsx` (8), `PersonRecord.test.tsx` (pestañas) |

RF-VER-008 **no** se agrega a `tools/gates/implemented-rf.txt`: CA1 queda cubierto por pruebas `RF_VER_008_CA1_…`, pero CA2 (la foto no va a
ningún servicio facial, verificable en la bitácora del proveedor) depende de la regla de arquitectura 12 de 23a y de las partes 23c/23e, que no
están en `main`.

## Pruebas

Resultado en esta rama (27-dic-2026), con `PATH=/root/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 TESTINGPLATFORM_TELEMETRY_OPTOUT=1`:

- `dotnet build Jornada.slnx -c Release -warnaserror`: compila sin advertencias.
- `Jornada.Modules.Organization.Tests` 808 (23 de ellas en `PhotoAlternativeTests`), `Jornada.Modules.TimeTracking.Tests` 539, `Jornada.Api.Tests` 320,
  `Jornada.ArchitectureTests` 241, `Jornada.SharedKernel.Tests` 425 y `Jornada.Repo.Tests` 42: todas en verde.
- `Jornada.IntegrationTests` (Testcontainers), solo lo tocado: `--filter-method "*RF_VER_008_CA1*"` 2/2; `*RF_ADM_012*`, `*RF_VER_010*`,
  `*RF_ADM_003*` y `*PRV_016*` 15/15; `--filter-class "*Tst050Tests"` 4/4; `*VerificationRuleEndpointsTests` 4/4.
- Web: `typecheck` y `lint` de `@jornada/web` y `@jornada/i18n` en verde; `vitest` de `src/pages/people`, `src/pages/policies` y `src/app`
  312/312; `@jornada/i18n` 12/12. La suite completa de la web da 2047/2048: falla `src/pages/verify/zip.test.ts` ("Deflate with bytes after
  its end"), que esta rama no toca; aquí corre Node v22.23.5 y el repo pide `>=24 <25`, así que no se atribuye a esta parte sin repetirla
  con Node 24.
- `dotnet format --verify-no-changes` en los `.cs` tocados, `check_banned_packages`, `check_rf_tests`, `check_sec_tests` y
  `check_conventional_commits`: en verde.

## Mutaciones manuales

Una por vez sobre el árbol de trabajo, restaurado después de cada una; las de dominio con `PhotoAlternativeTests`, las de la API con
`--filter-method "*RF_VER_008_CA1*"` y las de la web con `PersonPolicies.test.tsx`.

Sobre `a67fac35`: **17 mutaciones, las 17 mueren.**

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| M01 | No se rechaza una alternativa que pide la foto | `PhotoAlternative.Check` | `RF_VER_008_CA1_a_rule_that_still_asks_for_the_photo_…` |
| M02 | No se comparan los canales | `PhotoAlternative.Check` | `An_alternative_never_offers_a_channel_…` (2) |
| M03 | "Todos los métodos del grupo" → "alguno" | `PhotoAlternative.Keeps` | `An_alternative_keeps_every_method_…` |
| M04 | Un grupo que solo tenía la foto queda vacío y se exige | `PhotoAlternative.WithoutPhoto` | 6 pruebas (2 de `RF_VER_008_CA1_…`) |
| M05 | La verificación facial no cuenta como foto | `PhotoAlternative.PhotoMethods` | `The_face_verification_counts_as_the_photo`, `The_photo_comes_out_of_each_group_…` |
| M06 | El motivo vuelve a ser obligatorio | `PolicyValueRules.Errors` | las 2 de integración |
| M07 | La alternativa usa el alcance de `Policy.Configure` | `SetPolicyValueHandler` | las 2 de integración |
| M08 | No se comprueba que la regla sea la alternativa | `SetPolicyValueHandler` | `…only_the_alternative_goes_without_a_reason_…` |
| M09 | RH puede mandar motivo (y cualquier valor) | `SetPolicyValueHandler` | `…only_the_alternative_goes_without_a_reason_…` |
| M10 | La repetición compara con el motivo del borrador, no con el del catálogo | `PolicyValueRules.Repeats` | `…human_resources_assign_the_alternative_…` |
| M11 | La ruta vuelve a `Policy.Configure` | `PolicyValueEndpoints` | las 2 de integración |
| M12 | La alternativa no comprueba el destino (otro tenant, fuera del alcance, inexistente) | `SetPolicyValueHandler` | `…only_the_alternative_goes_without_a_reason_…` |
| M13 | La alternativa no se audita | `SetPolicyValueHandler` | `…human_resources_assign_the_alternative_…` |
| M14 | El administrador recibe 403 en lugar de 400 en `changeReason` | `PhotoAlternativeAssignment.ErrorAsync` | `…only_the_alternative_goes_without_a_reason_…` |
| M15 | Se guarda otro texto en lugar del de catálogo | `PhotoAlternativeAssignment.StoredReason` | `…human_resources_assign_the_alternative_…` |
| W01 | La web manda `changeReason` | `PersonPolicies.tsx` | `RF_VER_008_CA1_human_resources_assign_a_rule_without_the_photo_…` |
| W02 | La web ofrece también las reglas con foto | `PersonPolicies.tsx` | `RF_VER_008_CA1_human_resources_assign_a_rule_without_the_photo_…` |

M09 se midió con `!alternative && command.Scope.IsNothing && draft.ChangeReason is null` (siempre falso): la primera versión, `if (false)`,
no compilaba (código inalcanzable con `-warnaserror`) y no cuenta. Después de las mutaciones, la solución vuelve a compilar en Release con
`-warnaserror`, `Jornada.Modules.Organization.Tests` da 808/808 y `*RF_VER_008_CA1*` 2/2.

## Cambios a docs propuestos

Para un PR de documentación (`docs/normative/**` no se tocó):

1. **07 API-Admin-Policies, `PUT /policies/{policy}/{key}`:** roles "ADM; HR solo el método alternativo a la foto de un trabajador de su
   alcance, sin motivo (D27)"; `x-permission: Policy.Manage`; `changeReason` opcional solo en ese caso; 400 si RH manda motivo y 403 si
   manda otro valor (Contradicción 14).
2. **06 ENT-PolicyValue:** `ChangeReason` del método alternativo es un texto de catálogo, nunca un motivo; o volverlo anulable con una
   migración de expansión en un PR de código (Contradicción 16).
3. **02 RF-VER-008:** alinear las alternativas con RN-142 (QR, geocerca, ubicación, IP; PIN y confirmación del supervisor en fase 2 o fuera)
   y definir "según la política del centro o grupo" como en la decisión 37, o crear la clave de la pregunta 15 (Contradicción 15).
4. **07 y 06 (`req.Request`):** la operación o el tipo de solicitud del trabajador de UX-005, con su comentario opcional y sin motivo
   obligatorio (pregunta 14).
5. **04 MET-052:** "requeridas" se cuenta con la regla de cada marcaje, así que la alternativa no cuenta como foto faltante (decisión 43).
6. **10 BLK-F1-023:** 23f hecha; agregar a 23e o a una parte posterior la protección al editar una regla asignada como alternativa
   (pregunta 16) y el aviso al cambiar de adscripción (pregunta 17).
