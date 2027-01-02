# BLK-F1-015 — Raíz Merkle diaria, anclaje WORM y verificación diaria

> **Estado (11-dic-2026):** 15a a 15f en `main`; 15g (§9) cierra el bloque. TST-043 con la política de inmutabilidad real queda para `staging`.
>
> **Por qué ahora:** la resolución del dueño del 10 de diciembre de 2026 pide construir el anclaje de inmediato conforme a ADR-003 (D61, propuesta para el paquete en [#333](https://github.com/Eduard0corona/ChecadorDigital/pull/333); todavía no está en README §1.3 ni en el registro de aprobaciones). D61 solo adelanta el orden: el bloque ya está en el plan (10 BLK-F1-015) y en la especificación vigente (05 §5.6–§5.7), así que nada de lo que construye depende de que D54–D63 se incorporen al paquete.
>
> **Bloque de CODEOWNERS.** La especificación nueva `jornada-anchor/v1` se congela con el primer anclaje en producción. Después, cualquier cambio incompatible exige `v:2`, rutas `anchors/v2/…`, vectores nuevos y un ADR. `jornada-ledger/v1` y `jornada-audit/v1` no cambian.
>
> El bloque se entrega en partes, cada una en su PR:
>
> 1. **15a** (§1): la especificación `jornada-anchor/v1` en `Jornada.Verifier`: árbol de Merkle de RFC 6962, hoja, elemento de la razón social, árbol del tenant, documento `anchor.json`, archivo de hojas y verificador de la cadena de documentos. Incluye sus vectores dorados y el verificador Python de referencia en CI (TST-043 sin almacenamiento, TST-044), y [ADR-IMP-009](../adr/ADR-IMP-009-forma-del-anclaje-diario.md) (propuesto).
> 2. **15b** (§2): esquema `integ.DailyMerkleRoot` e `integ.DailyAnchor` (06 §10.3). Lleva RLS, append-only (TST-046) y la migración expand.
> 3. **15c** (§3): puerto del almacén WORM y su adaptador de Blob Storage. Escribe solo si no existe (`If-None-Match: *`), lee con su ETag y su versión, y se prueba con Azurite. La cuenta `stjornadaanchor<env>` ya existe (`infra/anchor/main.bicep`).
> 4. **15d**: `AnchorDailyRootsJob` (00:10 UTC, cola `critical`, un job por tenant). Hace lo siguiente:
>    - toma las hojas de `integ.LedgerEntry` por día UTC de `recordedAt` y la cabeza de la bitácora (la del momento de generarlo, ver §4);
>    - encadena con el anclaje anterior y escribe aunque no haya actividad;
>    - una re-ejecución tras matar el *worker* reutiliza el blob ya escrito si coincide, y si no coincide da una alerta (TST-107, parte);
>    - publica `DailyAnchorCreatedV1`.
> 5. **15e** (§5 y §6): `VerifyIntegrityJob` (01:00 UTC). Si algo no cuadra, publica `IntegrityMismatchDetectedV1` y lanza la alerta P1 (TST-041, TST-042). Va en dos PR:
>    - **15e-1**: cada día anclado que sigue `Pending`. Compara SQL contra WORM, el *ledger* contra el anclaje y recalcula las entradas del día desde la cabeza anclada el día anterior.
>    - **15e-2**: la rotación semanal. Recalcula por completo 1/7 de los trabajadores y vuelve a comparar 1/7 de los días ya verificados.
> 6. **15f**: `GET /integrity/anchors` (15f-1, §7) y `GET /integrity/proofs` (15f-2, §8) (07 API-Integrity).
> 7. **15g** (§9): cierre del bloque. TST-043 con la cuenta WORM real se corre en `staging` cuando exista el ambiente (pendiente de cuentas del dueño).

## 1. La especificación `jornada-anchor/v1` (parte 15a)

| Qué | Dónde | Cómo |
|---|---|---|
| Árbol de Merkle (05 §5.6) | `src/Tools/Jornada.Verifier/MerkleTree.cs` | `LeafHash` = SHA-256(`0x00` ‖ datos), `NodeHash` = SHA-256(`0x01` ‖ L ‖ R), `Root` (MTH de RFC 6962 §2.1: división en la mayor potencia de 2 menor que `n`; sin hojas, `SHA-256("")`), `AuditPath` (PATH de RFC 6962 §2.1.1) y `VerifyInclusion` (RFC 9162 §2.1.3.2). Una prueba mal formada (hash de otro largo, índice fuera del árbol, camino corto o largo) da `false`, nunca una excepción. |
| Hoja, elemento, cabeza y árbol del tenant | `AnchorV1.cs` | `AnchorLeafV1` = `{"employee","entryHash","seq"}` con el último `seq` del día del trabajador bajo esa razón social. `AnchorEmployerV1` = `{"employer","leafCount","root"}`. `AnchorAuditHeadV1` = `{"entryHash","seq"}`: con `seq` 0 y la génesis de `jornada-audit/v1` si el tenant aún no tiene bitácora. `TenantLeafHashes` = hojas con la forma canónica de cada elemento, en el orden del documento, y la cabeza al final. `Genesis(tenant)` = SHA-256(`"jornada-anchor/v1|genesis|" + tenantId`). `CompareIds` ordena por el texto del UUID en minúsculas. |
| Archivo de hojas | `AnchorV1.LeavesFile` y `ParseLeavesFile` | La forma canónica de cada hoja, ordenada por trabajador y terminada en `\n`. `LeavesSha256` (06 ENT-DailyMerkleRoot) es el SHA-256 de esos bytes sin comprimir. Al leerlo se exige forma canónica, orden estricto, sin repetidos y el `\n` final. |
| Documento `anchor.json` | `AnchorDocumentV1.cs` | `Create` ordena las razones sociales, rechaza repetidas, calcula `tenantRoot` y escribe `generatedAt` en UTC con milisegundos. `Canonicalize` produce los bytes del blob y rechaza lo que su lector rechazaría. `Parse` es estricto: exactamente las 10 claves, `v` 1, `basis` `"UTC"`, un día que existe, hashes de 64 dígitos hex en minúsculas, razones sociales ordenadas sin repetir, cada una con `leafCount` entre 1 y 2³¹−1, y `generator` `^[!-~]{1,48}$`. `Sha256` da el `anchorSha256`. |
| Verificación de la cadena | `AnchorVerifier.cs` | `Verify(tenant, anchors, throughDate?)` arranca desde la génesis. La sobrecarga de rango arranca en un día ya confiable (`fromDate` + `previousAnchorSha256`). Cada documento se revisa en este orden: forma canónica, documento v1, tenant, día esperado, enlace `prevAnchorSha256`, `tenantRoot` y, si vienen archivos de hojas, que cubran exactamente las razones sociales del documento y den su `leafCount` y su `root`. La primera ruptura da `BrokenAt` y su `AnchorBreak`. Con `throughDate`, una cadena que termina antes de ese día da `DayGap`. Ningún día sigue a 9999-12-31: un documento después de él da `DayGap` en 9999-12-31 en lugar de una excepción. |
| Vectores dorados (TST-043, TST-044) | `tests/Jornada.Verifier.Tests/vectors/anchor-v1/` | `merkle.json`: las 8 hojas de referencia de Certificate Transparency, con las raíces y los caminos de los árboles de 1 a 8 hojas y 9 pruebas alteradas. La raíz de 8 coincide con la publicada. `chain.json`: 3 días de un tenant: un trabajador bajo dos razones sociales, un día sin actividad y la bitácora en su génesis; cada día con su documento, sus pruebas y sus archivos de hojas. `broken.json`: 51 casos con su primera ruptura o su validez: día faltante, repetido o fuera de orden, el último día representable (9999-12-31) y un documento después de él, enlace roto, otro tenant, raíz alterada, hojas alteradas, desordenadas o de otra razón social, y 21 documentos que no son v1. |
| Verificador Python de referencia | `tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py` | Solo la biblioteca estándar, sin código compartido con C#. `check-vectors vectors/anchor-v1` recalcula los tres archivos, incluidas las pruebas de inclusión de cada día. |
| CI | `.github/workflows/ci-backend.yml` | El paso del verificador Python ahora corre también `anchor-v1`. La implementación C# comprueba los mismos vectores en el paso de pruebas (`AnchorGoldenVectorTests`), y `AnchorSpecificationTests` cubre los bordes que los vectores no alcanzan. |

### Decisiones y `SUPUESTO:` (todos con `PREGUNTA ABIERTA` en el PR)

Cada uno está en [ADR-IMP-009](../adr/ADR-IMP-009-forma-del-anclaje-diario.md). En resumen:

- `SUPUESTO:` los hashes van en hex minúscula dentro de la hoja, del documento y del archivo de hojas (07 API-Integrity).
- `SUPUESTO:` el árbol del tenant hashea la forma canónica de cada elemento (`employer`, `leafCount`, `root`) y de la cabeza de la bitácora (`entryHash`, `seq`), no las raíces sueltas. Así compromete el id y el tamaño de cada árbol y el `seq` de la cabeza.
- `SUPUESTO:` los ids se ordenan por su texto canónico. Una razón social aparece solo si tuvo entradas ese día.
- `SUPUESTO:` la génesis del anclaje nombra la especificación y el tenant, como las de las otras dos cadenas.
- `SUPUESTO:` la cabeza de una bitácora sin entradas es `seq` 0 con la génesis de `jornada-audit/v1`.
- `SUPUESTO:` `generatedAt` lleva milisegundos, como los demás instantes canónicos. El ejemplo de 05 §5.6 no los lleva.
- `SUPUESTO:` `LeavesSha256` es el SHA-256 del archivo de hojas sin comprimir.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 05 §5.6: agregar los siete puntos anteriores, y en el ejemplo de `anchor.json` poner `generatedAt` con milisegundos.
- 07 API-Integrity: la `leaf` de `GET /integrity/proofs` lleva `entryHash` en hex minúscula, y la prueba incluye el camino de la razón social al `tenantRoot` (`tenantIndex`, `tenantPath`).

## 2. El esquema del anclaje (parte 15b)

| Qué | Dónde | Cómo |
|---|---|---|
| Tablas (06 §10.3) | `src/Modules/Integrity/Jornada.Modules.Integrity/Persistence/DailyAnchor.cs`, `DailyMerkleRoot.cs` e `IntegrityDbContext.cs` | Las columnas, tipos, PK, FK, `CK_DailyAnchor_VerificationStatus`, `DF_DailyAnchor_VerificationStatus` y `CK_DailyMerkleRoot_LeafCount` del DDL de 06. La FK de la raíz lleva el tenant, así que una raíz nunca cuelga del anclaje de otro tenant. Las dos PK con `FILLFACTOR = 90`: cada día la fila de cada tenant cae al final del rango de su tenant, dentro del índice. |
| Restricciones agregadas | `IntegrityDbContext.cs` | `CK_DailyAnchor_BlobPath` y `CK_DailyMerkleRoot_LeavesBlobPath` fijan la ruta exacta de 05 §5.6 (`anchors/v1/{tenantId}/{yyyy}/{MM}/{dd}/anchor.json` y `…/leaves/{employerId}.jsonl.gz`), con su largo, a partir del tenant, el día y la razón social de la fila. Así una fila nunca apunta al blob de otro tenant, de otro día o de otra razón social, que es lo que lee la verificación. `CK_DailyAnchor_Verified`: un anclaje `Pending` no tiene `VerifiedAtUtc`, y uno verificado sí. `CK_DailyAnchor_AuditSeq` y `CK_DailyAnchor_LeafTotal` no admiten negativos. |
| Migración expand | `Persistence/Migrations/…_AddDailyAnchor.cs` | Solo crea las dos tablas. |
| Clases de tabla (06 §5.1) | `db/security/table-classes.json` | `integ.DailyMerkleRoot` es AppendOnly, como en 06 §5.1. `integ.DailyAnchor` es ContentImmutable: solo cambian `VerifiedAtUtc` y `VerificationStatus`. |
| Pruebas | `tests/Jornada.IntegrationTests/AnchorSchemaTests.cs`, `TenantIsolationTests.cs`, `RlsCoverageTests.cs` | TST-046: con el rol de la API y el del *worker*, cada columna de contenido del anclaje da 230, borrar da 229, la raíz no se cambia ni se borra (229), y el dueño de la base choca con los *triggers* (51001 y 51000). Las restricciones se prueban una por una, también la ruta de otro tenant, de otro día y de otra razón social. TST-048 y TST-049: las dos tablas quedan bajo RLS por introspección, y escribir una fila de otro tenant da 33504. |

### `SUPUESTO:` (con `PREGUNTA ABIERTA` en el PR)

- `SUPUESTO:` 06 §5.1 no clasifica `integ.DailyAnchor`. Es ContentImmutable con `VerifiedAtUtc` y `VerificationStatus` mutables: lo que dice el anclaje no cambia, y su verificación sí (06 ENT-DailyAnchor: "último `VerifyIntegrityJob`").
- `SUPUESTO:` `BlobPath` y `LeavesBlobPath` guardan la ruta completa de 05 §5.6, con el contenedor `anchors` al inicio. El adaptador de 15c la escribe y la lee así.
- `SUPUESTO:` las restricciones agregadas (`CK_DailyAnchor_BlobPath`, `CK_DailyMerkleRoot_LeavesBlobPath`, `CK_DailyAnchor_Verified`, `CK_DailyAnchor_AuditSeq` y `CK_DailyAnchor_LeafTotal`) no están en el DDL de 06. Solo rechazan filas que el anclaje no puede producir.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 06 §5.1: agregar `integ.DailyAnchor` a ContentImmutable (mutables: `VerifiedAtUtc`, `VerificationStatus`).
- 06 §10.3: agregar al DDL las cinco restricciones anteriores.

## 3. El almacén WORM (parte 15c)

| Qué | Dónde | Cómo |
|---|---|---|
| Puerto | `src/BuildingBlocks/Jornada.Infrastructure/Anchors/IAnchorBlobStore.cs` | Siempre del tenant del scope. `AnchorPath(day)` y `LeavesPath(day, employerId)` dan las rutas de 05 §5.6, las mismas que exigen `CK_DailyAnchor_BlobPath` y `CK_DailyMerkleRoot_LeavesBlobPath` (§2). `WriteOnceAsync` escribe solo si no hay blob; si ya lo hay, no lo toca y lo devuelve con su ETag para que quien llama compare. `ReadAsync` da los bytes, el ETag y la versión, o `null`. |
| Rutas | `AnchorBlobPaths.cs` | Rechaza, antes de cualquier solicitud, la ruta de otro tenant aunque sea exacta y cualquier otra forma: mayúsculas, sin guiones, un día que no existe, otra carpeta, `v2` o `..`. |
| Adaptador | `BlobAnchorStore.cs` | El nombre del blob es la ruta sin su primer segmento, que es el contenedor. Escribe con `If-None-Match: *` y `Content-MD5`, como `application/json` o `application/gzip` y sin metadatos. Acepta 64 MiB como máximo al escribir y al leer. `409 BlobAlreadyExists` y `409 BlobImmutableDueToPolicy` cuentan como "ya existe". |
| Registro | `AnchorsServiceCollectionExtensions.cs`, `WorkerHost.cs`, `Program.cs` de la Api | `AddJornadaAnchorStore` con `Anchors:ContainerUri` y la identidad administrada. Exige el contenedor `anchors` y rechaza SAS y `http`. Sin la llave no hay almacén. El Worker escribe (Contributor) y la Api lee (Reader). |
| Bicep | `infra/main.bicep`, `infra/modules/appservice.bicep` | `Anchors__ContainerUri` para el Worker y la Api, con la cuenta de `infra/anchor/main.bicep`. Identity no lo recibe. |
| Pruebas | `tests/Jornada.IntegrationTests/AnchorBlobStoreTests.cs` (Azurite) | Rutas y largos; escribir y leer el anclaje y las hojas con su ETag; el primer día con `anchor.json` del tenant, sin contar hojas sueltas ni otros tenants; una segunda escritura no sobrescribe; ocho escrituras simultáneas dejan un solo blob; límites de tamaño; 22 rutas rechazadas sin llegar al servicio; el registro. TST-043 con la política de inmutabilidad real queda para `staging` (15g): Azurite no la emula (11 §2). |

### `SUPUESTO:` (con `PREGUNTA ABIERTA` en el PR)

- `SUPUESTO:` el primer segmento de la ruta de 05 §5.6 es el contenedor: `anchors/v1/…/anchor.json` se guarda como `v1/…/anchor.json` en el contenedor `anchors`.
- `SUPUESTO:` `BlobVersionId` queda `NULL`: la cuenta WORM no guarda versiones (`isVersioningEnabled: false`) y la inmutabilidad es por contenedor.
- `SUPUESTO:` el almacén no compara contenidos: compara quien escribe (el job de 15d), el archivo de hojas sin comprimir y no los bytes del gzip, que pueden cambiar con la versión de .NET.
- `SUPUESTO:` `application/json` y `application/gzip`, sin metadatos ni etiquetas de índice; `Content-MD5` y 64 MiB como máximo.
- `SUPUESTO:` la Api registra el almacén de lectura desde ahora, para las pruebas de inclusión de 15f.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 05 §5.6: el primer segmento de la ruta es el contenedor, y la cuenta no guarda versiones.
- 06 ENT-DailyAnchor: `BlobVersionId` es `NULL` mientras la cuenta no tenga versionado.

## 4. El job del anclaje diario (parte 15d)

| Qué | Dónde | Cómo |
|---|---|---|
| Job por tenant (05 §5.6, §9.2) | `src/Modules/Integrity/Jornada.Modules.Integrity/Anchors/AnchorDailyRootsJob.cs` | Ancla cada día UTC del tenant que aún no está anclado, hasta ayer, en orden y aunque no haya actividad. La cadena del tenant empieza el día UTC de su primera entrada del *ledger*, o ayer si no tiene ninguna. Si aún no tiene filas y ya hay en WORM un `anchor.json` suyo de un día anterior, empieza en ese día (`IAnchorBlobStore.FirstAnchorDayAsync`): es el de una primera corrida que murió antes de sus filas y ningún otro documento puede ir a la génesis. Cada día: las hojas salen de `integ.LedgerEntry` por día UTC de `recordedAt` (la última entrada del día de cada trabajador bajo cada razón social), leídas de un solo rango de `IX_LedgerEntry_TenantId_RecordedAtUtc`, que ya incluye las cuatro columnas. Escribe primero los archivos de hojas (gzip) y luego `anchor.json` en WORM (`IAnchorBlobStore.WriteOnceAsync`), y después, en una transacción, `integ.DailyAnchor`, sus `integ.DailyMerkleRoot` y `DailyAnchorCreatedV1` (06 §10.3). Si encuentra días atrasados, ancla a lo más `MaxDaysPerRun` (62) por corrida y la siguiente continúa. |
| Reintento (06 §10.3, TST-107 en parte) | `AnchorDailyRootsJob.Adoptable` | Un archivo de hojas que ya existe se reutiliza solo si, descomprimido, es byte a byte el que calcula el *ledger*. Un `anchor.json` que ya existe no puede ser igual byte a byte, porque `generatedAt` cambia en cada corrida. Se adopta solo si es canónico y v1, es del tenant y del día, está encadenado al mismo día anterior, su `tenantRoot` cuadra con lo que lista, lista exactamente las razones sociales que da el *ledger* (id, `leafCount` y raíz) y su cabeza de bitácora no es posterior a la actual, que se vuelve a leer al encontrarlo: otra corrida pudo leer una cabeza más nueva y escribir primero. Si no, el día no se indexa, se registra un log crítico para la alerta P1 (RNF-026; solo la fecha y el tipo de blob) y la corrida falla. Nunca se sobrescribe un blob. Si dos corridas del mismo tenant chocan en la PK, la que pierde lee la fila de la otra y la acepta solo si tiene el mismo `anchorSha256`. |
| Fan-out y horario | `AnchorDailyRootsFanOut.cs`, `AnchorDailyRootsSchedule.cs` | Recurrente `anchor-daily-roots` a las 00:10 en `Etc/UTC`, cola `critical`. Encola un job por tenant con *ledger* (todos menos los `Purged`), con su `TenantId` como argumento; el job corre dentro de su tenant (`TenantJobFilter`). El job tiene 3 reintentos y el fan-out 5. |
| Tenants con *ledger* | `src/BuildingBlocks/Jornada.Application/ILedgerTenants.cs`, `src/Hosts/Jornada.Worker/LedgerTenants.cs`, `ITenantDirectory.ListWithLedgerAsync` | Todos los estados menos `Purged`: un tenant `Suspended`, `Cancelled` u `Offboarding` ya no marca, pero su *ledger* sigue hasta la purga (05 §9.2, RF-PLT-005) y cada entrada necesita el anclaje de su día (05 §5.6, SEC-007). No es la lista de tenants en operación (`Trial`, `Active`, `Grace`) de los demás jobs por tenant. Integrity no consume módulos (regla 6 de 05 §3.4), así que no puede leer `ITenantDirectory` de Platform. El puerto vive en los *building blocks* y el host del *worker* lo implementa sobre Platform, igual que `ITenantMembers` en la API. |
| Registro | `IntegrityModule.AddIntegrityWorker`, `WorkerHost` | El job, el fan-out y el horario se registran solo si hay almacén WORM (`Anchors:ContainerUri`). En Development y en las pruebas no hay dónde escribir, y la primera corrida con almacén ancla los días atrasados. `DailyAnchorCreatedV1` se declara sin consumidor (ADR-IMP-008). |
| Pruebas | `tests/Jornada.IntegrationTests/AnchorDailyRootsJobTests.cs` (SQL Server 2022 y Azurite) | Un día con dos razones sociales: blobs, filas y evento, y `jornada-verify` recalcula la cadena desde los blobs con sus archivos de hojas (TST-043 sin la política de inmutabilidad, que corre en `staging` en 15g). Los dos bordes del día UTC: una entrada de las 23:59:59.999 es de su día, y una de las 00:00:00.000 del siguiente queda fuera y es la hoja del anclaje de ese otro día. Días atrasados en orden, días sin actividad y el tope por corrida. Un tenant sin entradas empieza en su génesis. La corrida que muere entre los blobs y las filas se completa con el reintento, que adopta el blob con su instante y su cabeza. Si esa corrida era la primera de un tenant sin entradas y el reintento llega días después, cuando ya hay una entrada, la cadena sigue desde el documento escrito y `jornada-verify` la valida desde la génesis. Un blob que el *ledger* no explica no se sobrescribe ni se indexa, da exactamente una alerta P1 por corrida, y el log no tiene trabajadores. Dos corridas a la vez dejan un solo anclaje, también si la cabeza de la bitácora avanza entre la lectura de una y la de la otra. Además: las reglas de `Adoptable` una por una, el fan-out y el registro condicionado. |

### Decisiones y `SUPUESTO:` (todos con `PREGUNTA ABIERTA` en el PR)

- `SUPUESTO:` la cabeza de la bitácora del documento es la de `integ.AuditChainHead` al generarlo, no la del cierre del día que dice el plan. Las entradas de la bitácora viven en el esquema de Compliance, que Integrity no mapea (regla 3) ni consume (regla 6). Cualquier cabeza prueba las entradas anteriores a ella, y `generatedAt` dice cuándo se leyó. La alternativa es un puerto hacia Compliance que dé la cabeza al cierre del día.
- `SUPUESTO:` la cadena de un tenant empieza el día UTC de su primera entrada del *ledger*, o ayer si no tiene ninguna, o el día de su primer `anchor.json` en WORM si es anterior y el tenant aún no tiene filas. Desde ahí se ancla cada día, con o sin actividad.
- `SUPUESTO:` `DailyAnchorCreatedV1` lleva solo `anchorDate`. La regla 7 no admite texto ni bytes en un evento, y 07 lista también `anchorSha256`; quien lo necesite lo lee de `GET /integrity/anchors` (15f).
- `SUPUESTO:` la lista de tenants llega por un puerto de los *building blocks* (`ILedgerTenants`) que implementa el host del *worker*, como `ITenantMembers`.
- `SUPUESTO:` el anclaje corre para todo tenant que no esté `Purged`, también `Suspended`, `Cancelled` y `Offboarding`: su *ledger* existe hasta la purga y 05 §9.2 dice "uno por tenant". Un tenant cerrado sigue anclando días sin actividad hasta la purga (un `anchor.json` diario de pocos cientos de bytes).
- `SUPUESTO:` `generator` es `Jornada.Worker/` más la versión del ensamblado en tres partes. La versión informativa, con el SHA, podría pasar de 48 caracteres.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 05 §5.6: la cabeza de la bitácora del documento es la del momento de generarlo, y el día de inicio de la cadena de un tenant es el de su primera entrada.
- 07 (eventos): `DailyAnchorCreatedV1` sin `anchorSha256`, por la regla 7.
- 05 §3.4: `ILedgerTenants` como puerto de los *building blocks* que el host implementa para los jobs por tenant de Integrity.
- 05 §9.2: "uno por tenant" de `AnchorDailyRootsJob` es todo tenant que no esté `Purged`.

## 5. La verificación diaria (parte 15e-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Job por tenant (05 §5.7, §9.2; RNF-026, SEC-009) | `src/Modules/Integrity/Jornada.Modules.Integrity/Anchors/VerifyIntegrityJob.cs` | Toma los días de `integ.DailyAnchor` que siguen `Pending`, en orden, a lo más `MaxDaysPerRun` (62) por corrida, y deja cada uno `Ok` o `Mismatch` con `VerifiedAtUtc`. Por día hace tres revisiones, descritas en las filas siguientes. |
| 1. SQL contra WORM | `VerifyIntegrityJob.Indexed` | El `anchor.json` existe y tiene el `AnchorSha256` de la fila. `AnchorVerifier` lo acepta para el tenant y el día, encadenado al `AnchorSha256` del día anterior (o a la génesis si es el primero; un hueco en el índice es discrepancia) y con su `tenantRoot`. Además dice lo mismo que la fila (`prevAnchorSha256`, `tenantRoot`, cabeza de bitácora, `LeafTotal`, `generator`, `generatedAt`) y que sus `integ.DailyMerkleRoot` (razón social, `leafCount` y raíz). |
| 2. *Ledger* contra el anclaje (TST-042) | `VerifyIntegrityJob.VerifyLeavesAsync`, `FirstDifference` | Las hojas que da hoy `integ.LedgerEntry` para el día (`DailyLeaves`, la misma lectura que el anclaje) deben dar la raíz de cada razón social del documento. Si una no cuadra, el hallazgo nombra la primera hoja distinta según el archivo de hojas en WORM: la del *ledger* si tiene al trabajador, o la anclada si el *ledger* lo perdió. Si ese archivo no recalcula la raíz del documento, nada dice qué hoja cambió: el hallazgo va sin trabajador y el archivo da además `Anchor`. Para cada razón social cuyas hojas sí dan la raíz del documento, su archivo de hojas en WORM, descomprimido, también debe ser el archivo de esas hojas y tener el `LeavesSha256` del índice; si no, el hallazgo es `Anchor`. |
| 3. Entradas del día (SEC-006) | `VerifyIntegrityJob.VerifyEntriesAsync`, `ColumnsMatch` | La cadena de cada trabajador con entradas ese día se recalcula con `ChainVerifier` desde la entrada anterior a la primera del día. La hoja anclada para el trabajador el día UTC del `recordedAt` de esa entrada, bajo su razón social, debe fijarla: es esa entrada o, si los relojes de dos hosts dejaron los instantes fuera del orden de `seq`, una entrada posterior del mismo día, y entonces la cadena se verifica hasta ella. Así se ve una historia reescrita con hashes válidos antes del anclaje siguiente. Si los relojes ponen esa entrada en un día posterior, la fija la hoja del propio día a través de la cadena (fila 2). Las columnas de cada entrada (razón social, tipo, fuente, instante) deben decir lo mismo que sus bytes, porque las hojas se leen de las columnas. |
| Registro del resultado | `VerifyIntegrityJob.MarkAsync` | En una transacción: `UPDATE … WHERE AnchorDate = @día AND VerificationStatus = 'Pending'` (solo las dos columnas que el rol de la app puede cambiar) y un `IntegrityMismatchDetectedV1` por hallazgo, a lo más 100 por día. Si otra corrida ya marcó el día, no publica nada. Después del *commit*, un log `Critical` por tipo de hallazgo con la fecha y la cantidad, sin trabajadores ni `seq`, para la alerta P1. |
| Evento | `src/Modules/Integrity/Jornada.Modules.Integrity.Contracts/IntegrationEvents/IntegrityMismatchDetectedV1.cs` | `kind` (`Chain`, `AnchoredHead`, `Anchor`, `LedgerRoot`), `anchorDate`, `employeeId?` y `seq?`. Por la regla 7 no lleva hashes ni bytes. Se declara sin consumidor (ADR-IMP-008); AL-22 y la alerta de operación lo consumirán cuando existan. |
| Fan-out y horario | `VerifyIntegrityFanOut.cs`, `VerifyIntegritySchedule.cs` | Recurrente `verify-integrity` a las 01:00 en `Etc/UTC`, cola `critical`, un job por tenant con *ledger* (`ILedgerTenants`, todo estado menos `Purged`, como el anclaje). El job tiene 3 reintentos y el fan-out 5. Se registra en `AddIntegrityWorker` junto al anclaje, solo si hay almacén WORM. |
| Lectura compartida | `Anchors/DailyLeaves.cs`, `Anchors/LeavesGzip.cs` | Las hojas del día y el gzip de los archivos de hojas salieron de `AnchorDailyRootsJob` para que los dos jobs lean y comparen igual. |
| Pruebas | `tests/Jornada.IntegrationTests/VerifyIntegrityJobTests.cs` (SQL Server 2022 y Azurite), `Support/AnchorWorld.cs` | Tres días anclados (uno sin actividad) quedan `Ok` sin eventos, con el tope por corrida y su aviso; los mismos días de otro tenant siguen `Pending`, sin `VerifiedAtUtc` ni eventos, mientras se verifica el primero. TST-041, en parte (un día todavía `Pending`; los 30 días ya verificados y la alerta en ≤24 h llegan con 15e-2): un DBA cambia el cuerpo de una entrada del día ya anclado; resultado `Mismatch` con trabajador y `seq` en el evento, log crítico sin trabajadores, y una corrida posterior no lo regresa a `Ok`. Una historia reescrita con hashes válidos antes del anclaje siguiente se detecta por la cabeza anclada (`AnchoredHead`). Entradas que dos hosts con relojes desfasados dejan fuera del orden de `seq` a medianoche dejan los dos días `Ok`. TST-042, en parte (también un día todavía `Pending`): una entrada válida insertada en un día ya anclado y una eliminada se detectan como `LedgerRoot` con su trabajador. Una columna cambiada mueve la hoja y rompe la entrada. Un `anchor.json` borrado y un archivo de hojas reemplazado en Azurite dan `Anchor`; un archivo de hojas que es un gzip vacío, cuando el *ledger* tampoco cuadra, da `LedgerRoot` sin trabajador y `Anchor`, y no tumba la corrida. Dos corridas a la vez, detenidas en una barrera antes de su transacción, publican una sola vez. Además, las reglas de `Indexed`, `FirstDifference` y `ColumnsMatch` una por una, el fan-out y el horario. |

### Decisiones y `SUPUESTO:` (todos con `PREGUNTA ABIERTA` en el PR)

- `SUPUESTO:` 15e-1 verifica cada día una vez, cuando ya está anclado (normalmente ayer). Una entrada vieja reescrita después de su verificación la detectan la auditoría de SQL (cambios de esquema, triggers deshabilitados) y la rotación semanal de 15e-2, no la corrida diaria. 05 §5.7 pide además "≤24 h" para cualquier entrada; eso depende de 15e-2.
- `SUPUESTO:` un día en `Mismatch` nunca vuelve a `Ok` solo; la discrepancia espera a una persona. La fila no tiene dónde guardar una resolución.
- `SUPUESTO:` `IntegrityMismatchDetectedV1` lleva `kind` y `anchorDate` además de `employeeId` y `seq` (07 §5.2). Sin ellos el consumidor no sabe qué revisar en un hallazgo del anclaje mismo, que no tiene trabajador.
- `SUPUESTO:` los archivos de hojas de WORM se usan para nombrar al trabajador de un hallazgo y la cabeza anclada solo si recalculan la raíz y el `leafCount` del documento de su día; si no, el hallazgo va sin trabajador (y el archivo da además `Anchor`) o se reporta como `AnchoredHead`.
- `SUPUESTO:` un día que todavía no está anclado no se verifica; lo toma la corrida siguiente al anclaje. Si el anclaje se atrasa, la verificación se atrasa con él.
- `SUPUESTO:` a lo más 100 eventos por día; el log cuenta todos. Una manipulación masiva no inunda la *outbox*, y el primer hallazgo de cada trabajador basta para investigar.
- `SUPUESTO:` los relojes de los hosts que escriben el *ledger* pueden desfasarse por poco: `IntegrityLedger` toma el instante del host y no lo compara con el de la entrada anterior, así que los instantes de un trabajador pueden quedar fuera del orden de `seq` cerca de la medianoche UTC. La verificación lo tolera (la cabeza anclada puede ser una entrada posterior del mismo día). No tolera un desfase mayor que el margen del anclaje (00:10): una entrada con instante de un día ya anclado se reporta como insertada (`LedgerRoot`).

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 07 §5.2: `IntegrityMismatchDetectedV1` con `kind` y `anchorDate`, y `employeeId`/`seq` opcionales.
- 05 §5.7: dividir la verificación en la diaria (días `Pending`) y la semanal (1/7 de los trabajadores y de los días ya verificados), y decir que `Mismatch` no se limpia solo.

## 6. La rotación semanal (parte 15e-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Ranuras (05 §5.7: "muestra rotatoria de 1/7 de los trabajadores con recálculo completo") | `src/Modules/Integrity/Jornada.Modules.Integrity/Anchors/VerifyIntegrityJob.Rotation.cs`, `Slot`, `Bucket` | Siete ranuras. Un día UTC está en la ranura `DayNumber % 7`; un trabajador, en la de los últimos 64 bits de su UUID (orden de RFC 9562) módulo 7. En un UUID v7 esos bits son la variante y 62 bits aleatorios, así que los trabajadores se reparten parejo y cada uno conserva su ranura. La corrida de un día revisa la ranura de su fecha UTC. |
| Días ya verificados | `VerifyIntegrityJob.RotateAsync` | Después de la parte diaria, los días `Ok` de la ranura que esta corrida no acaba de marcar pasan otra vez por las revisiones 1 y 2 de §5 (SQL contra WORM y *ledger* contra el anclaje). Así se ve una entrada insertada o un blob cambiado después de la verificación. |
| Cadenas completas | `VerifyIntegrityJob.VerifyChainAsync` | La cadena de cada trabajador de la ranura se recalcula con `ChainVerifier` desde su génesis hasta su `integ.ChainHead`, en páginas de 1,000 entradas, con la cabeza declarada en la última página (detecta huecos de `seq` y entradas borradas del final). También revisa que las columnas de cada entrada digan lo mismo que sus bytes. El hallazgo es la primera entrada rota, en el día UTC de su `recordedAt` (o el de la cabeza, si la cadena termina antes). Las cabezas se leen una vez, antes de las cadenas, y cada cadena se lee solo hasta el `seq` de la cabeza leída: un marcaje que se encadena mientras corre el job mueve su cabeza y agrega su entrada en la misma transacción (05 §5.5), así que esa entrada queda para una corrida posterior y no se toma por una cabeza atrasada. |
| Registro del resultado | `VerifyIntegrityJob.MarkAsync` | Los hallazgos se agrupan por día. Un día `Ok` pasa a `Mismatch` con la misma transacción, el mismo tope de 100 eventos y el mismo log `Critical` por tipo que la parte diaria; ahora el `UPDATE` exige `VerificationStatus = 'Ok'`. Un día que ya está en `Mismatch` no se vuelve a marcar ni publica nada. Un hallazgo en un día que todavía no está anclado o sigue `Pending` no tiene fila que marcar: solo da un log `Critical` (EventId 1515) con la fecha y el tipo, y la parte diaria lo verifica cuando se ancle. |
| Resumen de la corrida | `LogRotated` (EventId 1514) | Un log `Information` con la ranura, cuántos días verificados se revisaron otra vez y cuántas cadenas. Sin trabajadores. |
| Pruebas | `tests/Jornada.IntegrationTests/VerifyIntegrityJobTests.Rotation.cs` (SQL Server 2022 y Azurite) | Las ranuras de siete días seguidos y de tres trabajadores. Una entrada válida insertada en un día ya verificado: la corrida de la ranura de ese día lo deja `Mismatch` con `LedgerRoot` y su trabajador; la de otro día no. Un DBA cambia una entrada de un día ya verificado: la corrida de la ranura del trabajador da `Chain` con su `seq`, y una semana después no publica otra vez; la cadena del mismo trabajador en otro tenant, en la misma ranura, no se lee, no se cuenta ni recibe eventos (RLS, invariante 1). Una entrada borrada del final de la cadena se detecta por la cabeza. Una entrada rota de un día que aún no está anclado, o anclado y todavía `Pending` (parte diaria atrasada), solo da el log crítico. Un marcaje encadenado después de leer las cabezas no da hallazgo y se verifica una semana después. Dos rotaciones a la vez, detenidas en una barrera antes de su transacción, marcan el día y publican una sola vez. Las pruebas leen páginas de una entrada para cubrir el paso entre páginas. |

### Decisiones y `SUPUESTO:` (todos con `PREGUNTA ABIERTA` en el PR)

- `SUPUESTO:` la ranura de un día sale de `DayNumber % 7` y la de un trabajador de los últimos 64 bits de su UUID. Son estables y no necesitan tabla; cambiar la fórmula cambia qué día le toca a cada uno, pero no deja a nadie sin revisar más de una semana.
- `SUPUESTO:` la rotación no tiene tope por corrida. Revisa cada día 1/7 de los días verificados y de las cadenas. Con 25,000 trabajadores son unas 3,600 cadenas por tenant y corrida; si eso no cabe en la ventana, se agrega un tope como el de la parte diaria.
- `SUPUESTO:` un hallazgo en un día que todavía no está verificado (sin anclar o `Pending`) solo da la alerta crítica. No hay fila que marcar, y la parte diaria lo verifica cuando se ancle.
- `SUPUESTO:` un día que ya está en `Mismatch` ignora los hallazgos nuevos de la rotación. La discrepancia ya espera a una persona y sus eventos ya se publicaron.
- `SUPUESTO:` un hallazgo de la rotación pasa un día de `Ok` a `Mismatch` y cambia su `VerifiedAtUtc`. Un día `Ok` sin hallazgos conserva el `VerifiedAtUtc` de su primera verificación; la rotación no deja huella en la fila, solo en el log.
- `SUPUESTO:` con la rotación, una entrada reescrita después de su verificación se detecta en a lo más 7 días (cuando le toca a su trabajador o a su día), no en 24 h. Es lo que pide la fila de `VerifyIntegrityJob` en 05 §5.7 ("todo el histórico cada semana").
- `SUPUESTO:` la rotación verifica cada cadena hasta la cabeza que leyó al empezar. Una entrada posterior a esa cabeza es un marcaje que llegó durante la corrida y se verifica a la semana siguiente. Una cabeza atrasada respecto de sus entradas fuera de esa carrera no la marca la rotación: la detecta el siguiente marcaje del trabajador, cuyo `seq` ya está ocupado (`ChainHeadMismatchException`, SEC-006).
- `SUPUESTO:` la ranura de la rotación sale de la fecha de la corrida. Un reintento de Hangfire cae el mismo día y repite la misma ranura, pero si la corrida agota sus reintentos (o la parte diaria falla antes de llegar a la rotación), esa ranura no se revisa hasta la semana siguiente: sus días y sus trabajadores pueden pasar hasta 14 días sin revisarse otra vez. La corrida queda como job fallido en Hangfire. Guardar la última ranura terminada por tenant para retomarla pediría una tabla nueva.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 05 §5.7: precisar cómo se eligen las ranuras de la muestra rotatoria (días y trabajadores) y que un hallazgo de la rotación pasa un día verificado a `Mismatch`.

## 7. La consulta de los anclajes (parte 15f-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Ruta | `src/Modules/Integrity/Jornada.Modules.Integrity/Anchors/AnchorEndpoints.cs` | `GET /api/v1/integrity/anchors?from=&to=&limit=&cursor=` (`IntegrityAnchors_List`), con `Integrity.View`: HR, administrador y auditor del tenant, y soporte de plataforma con un acceso asistido vigente, solo lectura (07 API-Integrity, SEC-007). |
| Consulta | `Anchors/ListAnchors.cs` | Lee `integ.DailyAnchor` en orden de día UTC y, para los días de la página, las raíces de `integ.DailyMerkleRoot` en el orden del árbol del tenant (`AnchorV1.CompareIds`). RLS acota el tenant. Da `anchorSha256`, `prevAnchorSha256`, `tenantRoot`, `leafTotal`, la cabeza de la bitácora, la raíz, las hojas y la ruta del archivo de hojas de cada razón social, la ruta del blob WORM, `generatedAt`, `generator` y el estado de la verificación. Los hashes van en hex minúscula. |
| Validación | `ListAnchorsValidator` | `from` y `to` como `aaaa-mm-dd` de los años 1900 a 9998 (el patrón ISO también lee el año 0000, que `DateOnly` no admite: sin la cota sería un 500), `to` no anterior a `from`, `limit` de 1 a 200 (50 por omisión) y un cursor de la misma consulta. Cada error nombra su campo (`ValidationFailed`). |
| Contrato | `openapi/v1.json`, `packages/api-client/src/generated/**` | Regenerados con el build y con Orval. |
| Pruebas | `tests/Jornada.IntegrationTests/StructureEndpointsTests.Anchors.cs` | Tres días con 1, 2 y 0 razones sociales en dos páginas, sin el anclaje del otro tenant; los rangos; siete consultas inválidas; el cursor de otro rango; y quién puede leer: HR y auditor de todo el tenant sí, los de un centro de trabajo y nómina no (403). |

### `SUPUESTO:` (con `PREGUNTA ABIERTA` en el PR)

- `SUPUESTO:` un anclaje cubre a todo el tenant, así que leerlo exige un alcance de todo el tenant. HR o el auditor asignados a un centro de trabajo reciben 403; su vía es la prueba de inclusión de un trabajador a su alcance (15f-2).
- `SUPUESTO:` la respuesta incluye `anchorBlobVersionId` (hoy siempre `null`, §3) y omite el ETag, que solo sirve al job.
- `SUPUESTO:` los hashes son el índice de SQL, no una prueba: quien verifica lee los blobs en esas rutas y los revisa con `jornada-verify`.
- `SUPUESTO:` el cursor no va firmado, como en las demás listas (`NameCursor`): solo guarda el último día y los filtros, y RLS acota lo que se lee.
- `SUPUESTO:` `from` y `to` son días UTC de `recordedAt`, los mismos del anclaje, y no días de la zona del centro de trabajo.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 07 API-Integrity: la forma de la respuesta de `GET /integrity/anchors` (como ya la tiene `GET /integrity/proofs`), su paginación y el 403 con un alcance menor que el tenant.

## 8. La prueba de inclusión (parte 15f-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Ruta | `src/Modules/Integrity/Jornada.Modules.Integrity/Anchors/ProofEndpoints.cs` | `GET /api/v1/integrity/proofs?employeeId=&date=` (`IntegrityProofs_Get`), con `Integrity.View` y el alcance de quien llama, como la cadena: fuera de él, 404 (07 §2.3). |
| Consulta | `Anchors/ReadProof.cs` | La hoja es la última entrada del trabajador registrada ese día UTC, bajo la razón social de esa entrada. Las hojas de esa razón social salen de `DailyLeaves`, la misma lectura del anclaje (ahora también para una sola razón social), y los elementos del árbol del tenant salen de `integ.DailyMerkleRoot` con la cabeza de bitácora de `integ.DailyAnchor`. Da la hoja, `leafIndex`, `leafCount` y la ruta RFC 6962 hasta `employerRoot`, y `employerIndex`, `tenantLeafCount` y la ruta hasta `tenantRoot`, con `anchorSha256` y `anchorBlob`. Hashes en hex minúscula. |
| Autocomprobación | `ReadProofHandler` | Antes de responder recalcula la raíz de la razón social y el `tenantRoot` y los compara con el índice. Si el *ledger* ya no da las raíces ancladas (por ejemplo, una entrada válida insertada en un día ya anclado), responde 409 `AnchorMismatch` en vez de una prueba que no verifica. |
| 404 | `ReadProofHandler` | Trabajador fuera del alcance, sin entradas ese día, día sin anclar o de otro tenant: la misma respuesta. |
| Contrato | `openapi/v1.json`, `packages/api-client/src/generated/**` | Regenerados. |
| Pruebas | `tests/Jornada.IntegrationTests/InclusionProofTests.cs` (SQL Server 2022 y Azurite), `StructureEndpointsTests.Proofs.cs` | Con el job real: cada trabajador del día tiene una prueba que verifica con `MerkleTree.VerifyInclusion` contra el `anchor.json` leído de Azurite, incluido el que cambió de razón social durante el día (la prueba es de su última entrada, que está en el archivo de hojas de WORM). Fuera del alcance, sin entradas y día sin anclar dan 404. El tenant B tiene ese día el mismo id de trabajador bajo el mismo id de razón social, con su propio anclaje: su prueba es la de su única entrada (una hoja, sin raíces de A), y un trabajador que solo existe en A da 404 en B aunque B tenga el día anclado (RLS y el filtro de EF sobre el *ledger* y las raíces, no solo sobre el anclaje); una entrada insertada en el día anclado de A deja sin prueba a su razón social (409), no a la otra razón social ni al tenant B; validación. Por HTTP: la forma del JSON, la verificación contra las raíces del día, HR y auditor de un centro de trabajo (200 a su alcance, 404 fuera), nómina 403 y seis consultas inválidas, entre ellas los años 0000 y 9999: `date` acepta los años 1900 a 9998, como `from` y `to` de §7. |

### `SUPUESTO:` (con `PREGUNTA ABIERTA` en el PR)

- `SUPUESTO:` la respuesta agrega `leafIndex`, `leafCount`, `employerIndex` y `tenantLeafCount` al ejemplo de 07. RFC 9162 §2.1.3.2 necesita la posición y el tamaño del árbol para verificar; los tamaños también están en `anchor.json`, pero la posición no.
- `SUPUESTO:` la prueba se arma desde SQL (el *ledger* y el índice), no desde los archivos de hojas de WORM. Quien verifica la compara con el `anchor.json` de WORM, así que una prueba armada con datos alterados no verifica. El servicio se niega antes (409).
- `SUPUESTO:` `AnchorMismatch` (409) es un código de este módulo; 07 §1.3 no tiene uno para este caso.
- `SUPUESTO:` a diferencia de `GET /integrity/anchors`, la prueba sigue el alcance del trabajador: HR o el auditor de un centro de trabajo la obtienen para su gente. La ruta solo trae hashes de los vecinos, nunca sus identificadores.
- `SUPUESTO:` un trabajador que cambió de razón social durante el día tiene una hoja en cada una; la prueba es de la última entrada del día.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 07 API-Integrity: los campos `leafIndex`, `leafCount`, `employerIndex` y `tenantLeafCount` en el ejemplo de `GET /integrity/proofs`, y sus respuestas 404 y 409 `AnchorMismatch`.
- 07 §1.3: el código `AnchorMismatch`.

## 9. Cierre del bloque (parte 15g)

Esta parte revisa contra 10 BLK-F1-015 lo que el bloque deja terminado y lo que espera a otros bloques o a `staging`, y actualiza los registros de los gates. No cambia código de producción. Atiende además los dos MINOR de la revisión de 15f-2: la prueba de aislamiento de la prueba de inclusión ahora pasa por el *ledger* y las raíces del tenant B, y la fila de pruebas de §8 dice las seis consultas inválidas.

### Revisión de "Terminado cuando" (10 BLK-F1-015)

| Criterio | Estado | Dónde, o qué falta |
|---|---|---|
| TST-041 (detección ≤ 24 h + alerta) | Cubierto en integración, con el plazo del supuesto de §6 | Un DBA cambia el cuerpo de una entrada de un día anclado: la corrida siguiente (01:00) deja el día `Mismatch` con el trabajador y el `seq` en `IntegrityMismatchDetectedV1` y registra el log `Critical` sin trabajadores (`VerifyIntegrityJobTests.An_entry_of_the_day_changed_by_a_DBA_after_the_anchor_leaves_the_day_Mismatch_with_the_worker_and_the_seq_in_the_event`). Si el día ya estaba verificado, lo encuentra la rotación en la ranura del trabajador, en a lo más 7 días (`…Rotation.The_chain_of_a_worker_is_recomputed_from_its_genesis_in_its_slot_…`). Con un marcaje real, la fila de `time.Punch` y su entrada cambiadas rompen la cadena en esa entrada (`PunchPipelineTests.RF_MAR_017_CA2_…`). Faltan: la regla de alerta P1 de Azure Monitor sobre ese log y su *runbook* (05 §16, BLK-F1-034); `jornada-verify` sobre una exportación (BLK-F1-031); la parte S en `staging`. |
| TST-042 (historia reescrita) | Cubierto en integración | Una entrada válida insertada y una eliminada en un día ya anclado dan `LedgerRoot` con su trabajador (`VerifyIntegrityJobTests.An_entry_inserted_…`, `…An_entry_removed_…`), también cuando el día ya estaba verificado (`…Rotation.A_verified_day_is_verified_again_in_its_slot_…`). Una historia reescrita con hashes válidos antes del anclaje siguiente se detecta por la cabeza anclada (`…A_history_rewritten_with_valid_hashes_…`). El encadenamiento de los documentos (`prevAnchorSha256`) lo revisa `Indexed` en cada día. |
| TST-043 (WORM inmutable) | Parcial: falta `staging` | Sin almacenamiento, los vectores dorados y el verificador Python (15a). En Azurite: un día sin actividad genera anclaje (`AnchorDailyRootsJobTests.The_days_behind_are_anchored_in_order_with_the_days_without_activity_…`), `jornada-verify` recalcula la cadena desde los blobs (`…A_day_is_anchored_in_the_worm_container_…`), una segunda escritura nunca sobrescribe (`AnchorBlobStoreTests.TST_107_a_second_write_…`) y un día faltante o un blob ausente se detecta (`VerifyIntegrityJobTests.A_worm_blob_missing_or_not_the_one_the_index_keeps_…`). Que la identidad del Worker y un *Owner* no puedan borrar ni sobrescribir un `anchor.json` necesita la política de inmutabilidad real, que Azurite no emula (11 §2): se corre en `staging` cuando existan las cuentas del dueño. |
| TST-107 (parte: re-ejecución tras matar el Worker) | Cubierto | `AnchorDailyRootsJobTests.A_run_that_died_between_the_blobs_and_the_rows_is_completed_by_the_retry_with_the_blobs_it_left` y `…A_first_run_that_died_before_its_rows_starts_the_chain_…`. |

### Registros de los gates

- **RF-MAR-017** entra a `tools/gates/implemented-rf.txt`. CA1: `PunchReadTests.RF_MAR_017_CA1_no_role_edits_or_deletes_a_punch_the_api_answers_405_and_the_attempt_stays_in_the_audit_log`. CA2: `PunchPipelineTests.RF_MAR_017_CA2_a_punch_altered_in_the_database_breaks_the_chain_of_its_worker_at_its_entry_the_first_inconsistent_punch` (el verificador interno, como dice 10 BLK-F1-003), y en este bloque el job que lo corre cada día (TST-041, arriba).
- **SEC-006** entra a `tools/gates/implemented-sec.txt` con el bloque que lo implementó (BLK-F1-003), que no lo había registrado: sus pruebas existen desde entonces (`LedgerTests.SEC_006_with_ten_thousand_entries_in_the_database_one_byte_changed_by_the_owner_breaks_the_chain_at_its_exact_seq`, el CA de 08; `GoldenVectorTests.TST_044_SEC_006_…`; `StructureEndpointsLedgerTests.SEC_006_…`).
- **SEC-007** no se registra: su CA es que borrar el blob inmutable falle, que es TST-043 en `staging`.
- **SEC-009** no se registra: este bloque hace la parte interna; su CA (un tercero corre la CLI con un paquete exportado, sin acceso a la base) llega con BLK-F1-031.

### `SUPUESTO:` (con `PREGUNTA ABIERTA` en el PR)

- `SUPUESTO:` `VerifyIntegrityJob` verifica la cadena y el anclaje, no compara cada fila de origen con su entrada. Un cambio que el dueño de la base haga solo en `time.Punch`, sin tocar su entrada, deja la cadena íntegra y el job no lo ve. 06 (después del *trigger* de `time.Punch`) dice que `VerifyIntegrityJob` y `jornada-verify` detectan "cualquier alteración" que eluda los *triggers*. Hoy ese cambio solo lo registran la auditoría de Azure SQL (SEC-005) y el *trigger* deshabilitado. CA2 de RF-MAR-017 y TST-041 cambian la fila y su entrada, y eso sí se detecta. Para cubrir el caso de la fila sola, TimeTracking tendría que comparar sus filas con los cuerpos de sus entradas, que lee por `Integrity.Contracts`, en un job propio o como paso de la verificación diaria. Es un componente nuevo que 05 §9.2 no lista.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 10 BLK-F1-015 "Terminado cuando": TST-043 se cierra en `staging`, y la alerta P1 depende de las reglas de alerta de BLK-F1-034.
- 06, el párrafo después del *trigger* de `time.Punch`: precisar qué compara `VerifyIntegrityJob` (la cadena y el anclaje) y quién compara las filas de origen con sus entradas, según la respuesta a la pregunta de arriba.

### Rollback

Revertir el PR. Solo cambia la nota, los dos registros de los gates y una prueba.
