# ADR-IMP-008 · Los eventos publicados sin consumidor todavía

## Contexto

- 05 §9.1 y ADR-011: el despachador del outbox invoca a los *handlers* suscritos al evento, registra la entrega en el inbox y marca el mensaje como procesado. Tras 10 intentos fallidos, el mensaje pasa a *poison* con alerta.
- El transporte en proceso (`InProcessIntegrationEventTransport`, BLK-F0-005) tiene un `SUPUESTO:`. Un tipo que el *worker* no conoce se reintenta y no se descarta: en un despliegue escalonado, un *worker* viejo puede leer el evento de una versión nueva, y el *worker* nuevo todavía debe recibirlo. Hasta hoy, "conocer" un tipo era tener al menos un consumidor registrado.
- Varios bloques publican eventos de 07 §5.2 antes de que exista su consumidor: Notifications, Reporting y Attendance llegan después. Al 8-dic-2026, el *worker* no consume nueve tipos que el código escribe en el outbox:

  | Productor | Eventos | Consumidores de 07 §5.2 |
  |---|---|---|
  | TimeTracking | `PunchStatusChangedV1`, `PunchSignalAddedV1`, `PunchAttemptRecordedV1`, `CorrectionRespondedV1`, `CorrectionResolvedV1` | Attendance, Notifications |
  | TimeTracking | `CorrectionReminderDueV1` (propuesto en BLK-F1-019, parte 19f) | Notifications |
  | Attendance | `MissingPunchDetectedV1` | Notifications |
  | Organization | `PolicyChangedV1` | Attendance |
  | Scheduling | `ScheduleAssignmentChangedV1` | Attendance |

  Hubo dos más de Compliance mientras se preparaba este cambio: `AgreementVersionPublishedV1`, hasta que BLK-F1-020 (parte 20d-2) le dio consumidor, y `AgreementAcceptedV1` (parte 20f-1), declarado sin consumidor hasta que la parte 20h le dio el de Attendance.
- Con un *worker* en marcha, cada mensaje de esos agota sus 10 intentos y queda como *poison*. Dispara una alerta falsa, deja filas que nunca se marcan como procesadas y esconde los *poison* de verdad.
- Es la `PREGUNTA ABIERTA` Q12 de BLK-F1-006, sin respuesta hasta ahora. Su opción por defecto (A, "publicarlos ya: esperan en el outbox y se vuelven a despachar cuando llegue el consumidor") no se cumple: un *poison* no se vuelve a reclamar, y la limpieza de 05 §9.2 borra el outbox a los 7 días.

## Decisión

1. **El módulo productor declara cada evento que publica sin consumidor todavía:**
   - se declara con `services.AddIntegrationEventWithoutConsumer<TEvent>()`, en su `Add{X}Module`, junto al código que lo agrega al outbox;
   - un comentario nombra a los consumidores previstos de 07 §5.2.
2. **El *worker* conoce el tipo declarado y no reintenta sus mensajes:**
   - el transporte no encuentra *handlers*, así que no hay nada que entregar;
   - el despachador marca el mensaje como procesado al primer despacho, sin ámbito de DI, sin transacción, sin fila en el inbox y sin leer la carga;
   - el mensaje no cuenta intentos, no se vuelve *poison* y no alerta.
3. **Un tipo que el *worker* no conoce se sigue reintentando hasta volverse *poison*:**
   - "no conocer" ahora significa que ningún consumidor lo consume y ningún módulo lo declaró;
   - el `SUPUESTO:` del despliegue escalonado no cambia: un *worker* viejo reintenta un tipo nuevo, y el *worker* nuevo lo entrega o lo marca según su versión.
4. **Una prueba de la composición del *worker* real lo hace cumplir** (`WorkerIntegrationEventsTests`, en `Jornada.Api.Tests`):
   - **Qué tipos se publican:** los que el código de los tres *hosts* pasa a `IOutbox.Add<T>`. Se leen de la tabla `MethodSpec` de cada ensamblado `Jornada.*` que los *hosts* cargan, que cubre lambdas y métodos `async`. Se suman los nombres de evento de todo script de `db/` que nombra `outbox.OutboxMessage` en cualquier forma (con o sin `INTO` y corchetes, `MERGE`, `OUTPUT INTO`, SQL dinámico): hoy, `MembershipActivatedV1` de `057_identity_redeem.sql`.
   - **Falla si un tipo publicado no tiene consumidor ni declaración.**
   - **Falla si una declaración quedó vieja:** su evento ya tiene consumidor, o nadie lo publica.
   - **Falla si una llamada a `IOutbox.Add` no se puede atribuir a un evento:** un argumento genérico, o un tipo que no es `sealed` (el outbox escribe el nombre del tipo en tiempo de ejecución).
5. **El bloque que agrega el primer consumidor de un evento declarado quita su declaración.** La prueba falla mientras existan las dos.
   - Ese consumidor es "un consumidor nuevo de un evento existente", así que aplica el `SUPUESTO:` del transporte: se despliega sin traslape de *workers*, o con un evento `…V2`.
   - Lo que un *worker* procesó antes del primer consumidor no se vuelve a entregar. Ese consumidor reconstruye desde la fuente lo que necesite, como ya pide 05 §9.1.
6. **Resuelve Q12 de BLK-F1-006:** los eventos se publican ya, y se marcan como procesados mientras no tengan consumidor.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| No escribir el evento hasta que exista su consumidor (Q12-B) | Quita del código y de sus pruebas nueve eventos de 07 §5.2 ya entregados. Obliga a cada bloque consumidor a tocar el módulo productor y sus pruebas. También necesita una prueba que impida publicar sin consumidor, así que no ahorra nada |
| Un consumidor que no hace nada, por evento, en el módulo productor | Cada mensaje abriría un ámbito de DI, una transacción y una fila de inbox sin efecto, en eventos que salen con cada marcaje (05 §20: hasta 2,000 msg/s). Además, un consumidor vacío no se distingue de uno real, así que ninguna prueba avisa cuando hay que quitarlo, y el productor quedaría "consumiendo" su propio evento |
| Dejar los mensajes en el outbox, sin contar intentos, hasta que llegue el consumidor | El outbox crecería sin tope con mensajes pendientes de cada marcaje, y la reclamación los recorrería. Al llegar el consumidor, entregaría de golpe meses de eventos viejos, por ejemplo recordatorios de corrección vencidos. Y contradice la limpieza de 7 días de 05 §9.2 |
| Marcar como procesado todo tipo sin consumidor, declarado o no | Pierde los eventos de una versión nueva que lee un *worker* viejo durante un despliegue escalonado: el `SUPUESTO:` del transporte existe para evitarlo |
| Una lista central de eventos sin consumidor en el *host* del *worker* | Separa la declaración del módulo que publica, y Scheduling y Compliance no tienen extensión de *worker*. La declaración describe lo que publica el módulo, y en la API no cambia nada, porque ahí no hay despachador |

## Consecuencias

- **Positivas:**
  - ningún evento publicado termina como *poison* solo por no tener consumidor, así que la alerta `outbox.poison` vuelve a significar una falla real;
  - la lista de eventos sin consumidor está en el código y es exacta, porque la prueba falla si sobra o si falta una línea;
  - un tipo desconocido por versión se sigue protegiendo igual que antes.
- **Negativas:**
  - lo que se publica antes de que exista el consumidor no se vuelve a entregar. Hoy no hay datos productivos (piloto ~mayo de 2027, D44), y los consumidores de 05 §9.1 recalculan desde la fuente;
  - el primer consumidor de un evento declarado se despliega sin traslape de *workers* (o con `…V2`), la misma regla que ya aplicaba a un consumidor nuevo de un evento existente;
  - la prueba no ve un tipo que se escribe en el outbox sin `IOutbox.Add<T>` ni un script de `db/`. Hoy no hay ninguno: `OutboxReader` es el único `INSERT` en C#, y lo llama `OutboxBuffer` con el nombre del tipo que recibió `IOutbox.Add`.

## Estado

Propuesto, 8-dic-2026 (BLK-F0-005, a raíz de Q12 de BLK-F1-006 y de `AgreementAcceptedV1` de BLK-F1-020). El dueño eligió esta opción entre las tres que se le propusieron (registro explícito, no publicar todavía, consumidor vacío). La precisión a 05 §9.1 va como propuesta en el PR.

## Trazabilidad

BLK-F0-005; BLK-F1-006 (Q12); BLK-F1-020 (`AgreementAcceptedV1`); 05 §9.1, §9.2, §20; 07 §5.2; ADR-011 (outbox), ADR-IMP-005 (decisión 6, `MembershipActivatedV1` desde SQL).
