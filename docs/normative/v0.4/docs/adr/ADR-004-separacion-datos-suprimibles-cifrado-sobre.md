# ADR-004 — Registro probatorio seudónimo, compromisos con sal y cifrado de sobre con crypto-shredding por tenant

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: aprobado — D12, D17 (residencia y retención) · `mechanism`: **propuesto** (separación de datos suprimibles y cifrado de sobre) · `approvedScope`: Solo los principios · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- La cadena de ADR-003 es inmutable, pero la LFPDPPP obliga a suprimir datos cuando dejan de ser necesarios, previo bloqueo (arts. 2 fr. III, 10, 24). 08 §4.4 fija estos plazos: coordenadas precisas 90 días (D34), selfies 90 días (D27), IP 1 año y disociación de los marcajes al vencer la retención.
- SEC-034 exige que un DBA u operador no vea en claro las coordenadas precisas, la CURP, el RFC, el NSS, el domicilio de teletrabajo, los metadatos de salud ni las referencias biométricas.
- Al terminar el contrato hay que suprimir todos los datos del tenant, incluidos los respaldos (PRV-027).

## Decisión

1. **El registro encadenado no contiene datos personales en claro.** Solo lleva IDs UUID seudónimos, enumeraciones, horas, resultados de verificación (por ejemplo `Inside` y `distanceM` **redondeada a 100 m**, lo único de ubicación que se conserva tras los 90 días, D34) y hashes.
2. **Compromisos con sal** para lo suprimible: `locationCommitment`, `commentCommitment` e `ipCommitment` = `HMAC-SHA256(salt₃₂, valor canónico)`. La sal vive con el dato en su tabla suprimible. Al borrar el dato se borra la sal y el compromiso queda irreversible, aunque el dato tenga poca entropía. La selfie usa el `SHA-256` de sus bytes finales.
3. **Tablas suprimibles separadas,** 1:1 con el hecho: `time.PunchLocation`, `time.PunchNote`, `time.PunchNetwork`, `time.PunchEvidence`. Los datos de identificación están en `org.Employee`. La disociación borra o anonimiza esos datos y deja la cadena seudónima verificable.
4. **Cifrado de sobre en la aplicación:**
   - **KEK por tenant** en Key Vault (RSA 3072 software-protected, operaciones wrap/unwrap con identidad administrada).
   - **DEK por (tenant, año)** envuelta en `compl.TenantDataKey`.
   - Las columnas usan AES-256-GCM con AAD `tenantId|tabla|columna|rowId`.
   - Los blobs usan una CEK aleatoria por objeto, envuelta con la DEK. En las selfies, la CEK sellada vive **solo** en la columna `CekWrapped` de `time.PunchEvidence` (con RLS), nunca en metadatos ni etiquetas del blob, logs, eventos ni colas, y `KeyVersion` se comprueba contra la cabecera de `CekWrapped` al leer (06 §6; precisión del 26-dic-2026 de BLK-F1-023, sin `D##`).
   - Las DEK desenvueltas se guardan en memoria con TTL de 1 h.
   - Las búsquedas exactas usan índices ciegos HMAC.
   - Las llamadas son explícitas (`IFieldEncryptor`), sin convertidores mágicos.
5. **Crypto-shredding por tenant:** en la baja se destruye la KEK del tenant cuando termina el periodo de purge protection. Las columnas cifradas y los blobs quedan ilegibles también en los respaldos.
6. **Límite declarado:** la supresión de un trabajador individual es física en caliente. En los respaldos PITR persiste hasta que expiran (≤ 35 días), como ya declara 08 §4.4. Por eso borrar el blob y la CEK de una selfie no es una supresión criptográfica individual definitiva e inmediata (el *soft delete* de Blob conserva el objeto 7 días), y un *restore* reconcilia las supresiones registradas antes de habilitar el servicio (05 §19.3).

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Always Encrypted (con o sin enclaves) | No aplica a blobs; no permite crypto-shredding por tenant; tiene restricciones con EF Core y LINQ. Se descarta para el MVP |
| Solo TDE | El DBA ve texto claro; incumple SEC-034 |
| Hash simple (sin sal) de coordenadas | Reversible por fuerza bruta sobre un espacio pequeño |
| DEK por trabajador para crypto-shredding individual | Las DEK viven en la base y en sus respaldos, así que no mejoran el borrado en respaldos y sí suman complejidad |
| Guardar el payload completo en la cadena | Hace imposible la supresión |

## Consecuencias

- **Positivas:** las retenciones de 08 se cumplen sin romper la cadena; la baja de tenant tiene garantía criptográfica; los operadores no ven datos sensibles; los mismos mecanismos sirven para columnas y blobs.
- **Negativas:** se depende de Key Vault, mitigado con caché de DEK y alertas de *throttling*. La rotación de llaves requiere re-envolver las DEK, pero no recifrar los datos. Los filtros no pueden ejecutarse en el servidor sobre columnas cifradas (no se necesitan). Perder la KEK de un tenant por error sería catastrófico, mitigado con soft delete y purge protection.

## Estado

Propuesto — 13-nov-2026. Precisado el 26-dic-2026 en los puntos 4 y 6 (la CEK de las selfies solo en SQL y el límite de su supresión) por la propuesta de BLK-F1-023, parte 23b, que confirma la fusión de su PR de documentación, sin `D##` y sin cambiar su estado: sigue Propuesto.

## Trazabilidad

PRV-015, PRV-023, PRV-024, PRV-026, PRV-027, PRV-028; SEC-034, SEC-035, SEC-036; D17; 08 §3, §4.4, §4.5; 05 §5.3, §5.8, §13.
