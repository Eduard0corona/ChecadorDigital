# ADR-015 — Tiempo: UTC en BD, NodaTime en el dominio, tzdb IANA actualizable y `DateTimeOffset` en la API

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: no aplica · `mechanism`: **propuesto** (UTC + NodaTime) · `approvedScope`: Ninguno · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- México tiene 4 zonas y algunos municipios fronterizos con horario de verano de EE. UU. (02 §4.3). Hay jornadas que cruzan la medianoche (NRM-006), viajeros con zona de referencia del destino (Z4) y jornadas que cruzan zonas (Z5).
- RNF-009 exige precisión de milisegundos y una deriva del servidor ≤ 100 ms. RNF-010 exige actualizar tzdb ≤ 7 días después de cada versión IANA y pruebas de todas las zonas mexicanas.
- La hora confiable la determina el servidor (D18, SEC-011).
- El cliente TypeScript se genera desde OpenAPI (D7, ADR-017).

## Decisión

1. **Persistencia:** instantes en `datetime2(3)` UTC con el sufijo `Utc`. La hora de pared del dispositivo en `datetimeoffset(3)`. Fechas de negocio en `date` y horas de horario en `time(0)`. Zonas como IANA `varchar(64)`. **Nunca** desplazamientos fijos, zonas de Windows ni `AT TIME ZONE` en SQL.
2. **Dominio:** **NodaTime 3.x** (`Instant`, `LocalDate`, `LocalDateTime`, `ZonedDateTime`, `DateTimeZone`, `Duration`, `Period`) en `Scheduling`, `Attendance`, `Requests` y la estimación de hora confiable. Hay convertidores EF propios (`Instant ↔ DateTime UTC`, `LocalDate ↔ DateOnly`, `LocalTime ↔ TimeOnly`), sin paquetes de terceros.
3. **API:** `DateTimeOffset` (ISO 8601, con `Z` para los instantes del servidor), `DateOnly`, `TimeOnly` y strings IANA. NodaTime no aparece en el contrato OpenAPI.
4. **Reloj:** `TimeProvider` inyectado en todo el código (`FakeTimeProvider` en pruebas) más un adaptador `IClock` de NodaTime. `receivedAt` lo fija siempre la aplicación, no `SYSUTCDATETIME()`, para que haya un solo origen. La sincronización NTP de hosts y SQL la gestiona Azure.
5. **tzdb:** se incluye la del paquete NodaTime y, además, `TzdbUpdateJob` semanal descarga el `.nzd` publicado por NodaTime, lo prueba con las zonas mexicanas (incluidas `America/Tijuana`, `America/Ciudad_Juarez`, `America/Matamoros` y `America/Ojinaga`), lo guarda en Blob y las instancias lo cargan con `TzdbDateTimeZoneSource.FromStream` al reiniciar.
6. **Clientes:** solo muestran la hora, con `Intl.DateTimeFormat` y la zona IANA que envía el servidor (Z6/Z7). No calculan reglas de jornada.
7. **Suite de pruebas** de cruce de medianoche, cambio de horario fronterizo, viaje entre zonas y jornada que cruza zonas (para 11).

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Solo `DateTime`/`DateTimeOffset` de la BCL con `TimeZoneInfo` | Mezcla instantes y fechas locales; errores típicos en DST y medianoche. `TimeZoneInfo` depende de la tzdb del SO del contenedor, cuya actualización no controlamos (RNF-010) |
| NodaTime en el contrato OpenAPI | Complica la generación del cliente TS y los esquemas |
| `datetimeoffset` para todos los instantes | Sugiere que el desplazamiento tiene significado cuando no lo tiene. Para la hora del dispositivo sí se usa |
| Calcular en SQL con `AT TIME ZONE` | Usa zonas de Windows y no la tzdb de IANA; la lógica quedaría fuera del motor de reglas probado |

## Consecuencias

- **Positivas:** corrección en los casos límite mexicanos; tzdb actualizable sin desplegar código; pruebas deterministas.
- **Negativas:** una curva de aprendizaje de NodaTime para los agentes, mitigada con guías y ejemplos en el módulo. La conversión en la frontera de la API debe probarse.

## Estado

Propuesto — 13-nov-2026.

## Trazabilidad

02 §4.3 (Z1–Z8), P-5; RNF-009, RNF-010; NRM-004, NRM-006; SEC-011; D18; 05 §12.
