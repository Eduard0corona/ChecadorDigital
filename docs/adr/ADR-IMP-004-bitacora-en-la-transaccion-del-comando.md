# ADR-IMP-004 · La bitácora de auditoría se escribe en la transacción del comando auditado

## Contexto

- 06 ENT-AuditEntry, RF-ADM-017 y SEC-045 piden una bitácora de las acciones administrativas con actor, rol, alcance, IP, antes y después enmascarados y motivo, append-only y encadenada por tenant (05 §5.2). 10 BLK-F1-003 la pone en el bloque: "`AuditEntry` append-only con su propia cadena por tenant y *decorator* de auditoría (actor, rol, alcance, IP, dispositivo, antes/después enmascarado)".
- La tabla es del esquema `compl` (06 §3.4), así que la escribe `Compliance`. Las acciones que se auditan son de casi todos los módulos: `Organization` (roles, trabajadores, geocercas), `Platform` (políticas), `TimeTracking` (intentos de edición), `Reporting` (exportaciones).
- 05 §3.5 dice que la unidad de trabajo compartida "es la única excepción al aislamiento de esquemas y está limitada a `IIntegrityLedger` y `IOutbox`". La bitácora no está en esa lista.
- 05 §3.4 limita qué contratos consume cada módulo. `Platform` no consume ninguno, y de `Compliance.Contracts` todos pueden usar solo la parte de retención.
- 05 §3.5 prohíbe datos personales en los eventos de integración: "solo IDs y enumeraciones". La IP y el agente de usuario de la acción son datos personales (06 ENT-AuditEntryNetwork: `IpAddress` **DP**).

## Decisión

1. **El puerto de la bitácora vive en `Jornada.Application`:** `IAuditTrail.RecordAsync(AuditRecord)`, junto a `IOutbox` y `IAuditSink`. Así no agrega aristas a la tabla de 05 §3.4: cualquier módulo lo usa sin consumir `Compliance.Contracts`, incluido `Platform`. `Compliance` lo implementa (`AuditTrail`) y lo registra en `AddComplianceModule`.
2. **El handler escribe la entrada dentro de su propia transacción, como último paso del comando.** `ComplianceDbContext` se enlista en la unidad de trabajo del comando, igual que el `DbContext` de `Integrity` para `IIntegrityLedger`. La entrada y el cambio que describe se confirman o se deshacen juntos. `Integrity` encadena la entrada con `IAuditChain` (ADR-IMP-003), en la misma transacción y con el bloqueo de la cabeza del tenant. Por ese bloqueo la entrada va al final del comando: después de los hechos que el comando encadena para sus trabajadores (nota de BLK-F1-003, §5).
3. **El actor no lo pasa el handler, lo da el host:** `IAuditActorAccessor`. La API toma la persona del token o de la sesión, la IP de la conexión y el agente de usuario. El Worker registra al sistema. No hay accesor por omisión. Un host que lo olvide no construye su contenedor, en lugar de registrar las acciones de personas como acciones del sistema. El handler da qué hizo (acción, entidad, alcance, cambios y motivo). Los campos personales los marca con `AuditChange.Personal` y nunca llegan en claro.
4. **Es una tercera excepción a "una transacción, un esquema" (05 §3.5), acotada:** la usan solo `IAuditTrail` (escribe `compl.AuditEntry` y `compl.AuditEntryNetwork`) y el `IAuditChain` que llama (mueve `integ.AuditChainHead`). Ningún otro puerto de `Compliance` se enlista en la transacción de otro módulo.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Un evento de integración por acción, que `Compliance` consuma después del *commit* | La IP y el agente de usuario viajarían en el *outbox*, y 05 §3.5 lo prohíbe. La entrada podría quedar sin escribirse o desordenarse respecto de la cadena del tenant, y una acción confirmada podría quedar sin su entrada |
| El puerto en `Compliance.Contracts` | `Platform` no consume contratos (05 §3.4), y cada módulo auditado agregaría una arista a la tabla. Solo la parte de retención de `Compliance.Contracts` la consumen todos |
| Solo el *decorator* del despachador (`AuditBehavior`) | Corre después del *commit* y solo conoce el tipo del comando y su resultado: no sabe qué cambió ni con qué alcance. Sigue como está, para la telemetría de los comandos (`IAuditSink`, sin datos personales) |
| Que cada módulo escriba su propia tabla de auditoría | Habría varias cadenas por tenant en lugar de una (05 §5.2: "su propia cadena por tenant"), y una consulta de 30 días (RNF-023) tendría que unir esquemas |

## Consecuencias

- **Positivas:**
  - la entrada nunca existe sin su cambio, ni el cambio sin su entrada;
  - el actor, la red y el enmascarado viven en un solo lugar. Ningún handler maneja la IP ni el valor de un campo personal después de pasarlo.
- **Negativas:**
  - los comandos auditados de un tenant se encadenan de uno en uno, hasta que termina cada comando, por el bloqueo de la cabeza. Son acciones administrativas y poco frecuentes; el marcaje no se audita aquí;
  - `AddComplianceModule` necesita del host la cadena de `Integrity` y un `IAuditActorAccessor`. Los hosts registran los diez módulos; las pruebas que registran `Compliance` para otra cosa usan `AuditLogServices.AddAuditLogOfTheHost`.

## Estado

Propuesto, 2026-12-03 (BLK-F1-003 parte 3c-2b). Lo decide el dueño. El cambio a 05 §3.5 va como propuesta en la nota del bloque (§6), para un PR de documentación.

## Trazabilidad

BLK-F1-003; 05 §3.4, §3.5, §5.2; 06 ENT-AuditEntry, ENT-AuditEntryNetwork; 08 D13; RF-ADM-017; SEC-045; ADR-004; ADR-IMP-003.
