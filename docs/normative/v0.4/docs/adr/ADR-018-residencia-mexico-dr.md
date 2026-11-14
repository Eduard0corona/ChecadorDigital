# ADR-018 — Residencia solo en México, inventario de servicios y estrategia de recuperación

> **Metadatos de decisión (D46):** estado **Aceptado** · `decisionOwner`: dueño del producto · `decisionId`: D12, D42, D43, D47, D48, D51 · `principle`: aprobado · `mechanism`: aprobado (residencia solo México, excepción de correo, copia de custodia del cliente) · `approvedScope`: Residencia, excepción de correo, copia de custodia, destinos por instrucción y alcance probatorio · `acceptedAt`: 2026-11-13 · `approvalRef`: `../registro-de-aprobaciones.md` §1 (aprobado en sesión; firma pendiente, D49)

## Contexto

- **D12:** solo México, todo en Azure Mexico Central con redundancia de zona y sin réplica fuera de México. Se acepta un RTO alto ante la caída de la región. Ningún servicio que guarde datos personales puede estar fuera de México.
- Mexico Central tiene **3 zonas de disponibilidad** y **no tiene región pareada** (Azure regions list, 13-nov-2026). Los respaldos de Azure SQL solo pueden ser LRS o ZRS (el geo-respaldo va a la región pareada), y Storage no puede ser GRS ni GZRS.
- ~~**RNF-003** pide RPO ≤ 15 min y RTO ≤ 4 h ante desastre regional, lo que contradice D12.~~ **RESUELTO (13-nov-2026):** RNF-003 ya está alineado con D12 (revisión legal/funcional).
- **D42** (auditoría A-01): el correo ACS guarda metadatos en reposo en EE. UU.; se acepta como excepción única. **D43** (auditoría A-06): copia de custodia en el almacenamiento de cada cliente antes de GA.
- 08 §4.8 dejó sin verificar varios servicios. SEC-059 exige validar la disponibilidad antes de la ADR de infraestructura.

## Decisión

1. **Todo recurso con datos** (SQL, Storage, WORM, Key Vault, Log Analytics/App Insights, App Service, Application Gateway) va en `mexicocentral`. Azure Policy *Allowed locations* lo hace cumplir (ADR-016).
2. **Inventario de residencia** versionado (05 §19.1) con evidencia oficial, más salidas de `az` adjuntas en `infra/residency/` antes de desplegar prod. Hallazgos clave:
   - Log Analytics **sí** está disponible con resiliencia de zona.
   - App Service está en la región.
   - ACS no ofrece México como ubicación de datos.
   - Container Apps y Notification Hubs no están verificados, por lo que no se usan.
3. **Flujos fuera de México permitidos** solo sin datos personales o con datos mínimos, todos declarados: push (FCM/APNs) genérico, OTP por SMS, tokens de Play Integrity, hash al PSC o TSA (Fase 2), código y binarios (GitHub, EAS) y página de estado. **Única excepción con datos personales en reposo fuera de México: correo ACS (EE. UU.)**, con remitente y direcciones de rebote duro en reposo, contenido minimizado, Microsoft como subencargado declarado y sin Event Grid global (D42).
4. **Objetivos de recuperación:**
   - Falla de zona: RPO 0, RTO ≤ 5 min.
   - Error lógico: RPO ≤ 5 min, RTO ≤ 4 h (PITR).
   - Despliegue defectuoso: RTO ≤ 15 min.
   - Caída temporal de la región: **RPO 0 para los marcajes ya confirmados por el servidor** (sujeto a la durabilidad de la región); las capturas pendientes en colas locales se recuperan **con el mejor esfuerzo** mientras el dispositivo y su almacenamiento sigan intactos (no es garantía, auditoría V3-05); **sin compromiso de RTO**.
   - **Pérdida permanente de la región** (auditoría V3-01; reemplaza la redacción anterior que hablaba de "importar la copia del cliente" como forma de reconstruir la plataforma):
     - **`CustodyEvidenceRecovery`:** RPO probatorio **condicional por tenant**: antigüedad del último envío **completado** (checksum confirmado) **y verificado** por el cliente (`PushToCustomerStorage`), o de la última descarga con acuse y verificación (`CustomerPull`, D51); sin eso, sin RPO. La evidencia se puede **leer y verificar sin la plataforma** con `jornada-verify` (05 §19.5).
     - **`OperationalDisasterRecovery`:** **sin RPO ni RTO garantizados.** La copia del cliente **no** restablece el SaaS: no contiene cuentas, credenciales, roles, dispositivos, llaves, kioscos, integraciones ni configuración. Reconstruir el servicio en otra región exigiría una decisión nueva del dueño sobre residencia y volver a dar de alta usuarios y dispositivos; no se promete. Riesgo residual declarado en el contrato (RR-14). ~~`PREGUNTA ABIERTA Q-01`~~ **RESUELTO por D43/D48.**
5. **Respaldos:** PITR de 35 días con almacenamiento ZRS, sin LTR por defecto, soft delete en Blob y Key Vault, y simulacro trimestral de restauración.
6. **Copia de custodia en el almacenamiento del cliente (D43, antes de GA; precisada por D47 y D48):** exportación periódica (diaria por defecto), cifrada con una llave que controla el cliente y verificable con `jornada-verify`. Su alcance es **`CustodyEvidenceRecovery`**: la evidencia laboral y los datos maestros para interpretarla (05 §19.5); **no** reconstruye el servicio, así que ante pérdida permanente de la región la plataforma **no garantiza RPO ni RTO** (`OperationalDisasterRecovery`). El RPO probatorio es condicional por tenant: último envío completado (checksum confirmado) y verificado por el cliente (acuse trimestral) o, en descarga programada, última descarga con acuse y verificación (D51). El destino puede estar en cualquier región **por instrucción verificable del responsable** (D47): se trata como entrega al responsable, no como excepción a D12, con los controles de 08 §4.11 (SEC-060). Cada tenant productivo debe estar en `Configured`, `Verified` o `Declined` (renuncia firmada). Opcional en Fase 2: (c) testigo público de la raíz diaria de plataforma (solo hashes). Descartada por el dueño: copia en otra nube mexicana.
7. ~~Propuesta de corrección de RNF-003~~ **RESUELTO:** 02 RNF-003 está alineado con este ADR y con 05 §19.2 (v0.4: colas locales con mejor esfuerzo, sin garantía).

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Geo-réplica o failover group a una región de EE. UU. (08 P-02) | Viola D12; requeriría una decisión del dueño y declararlo como remisión internacional |
| Otra nube en México como región secundaria activa | Duplica la plataforma y viola D4 (Azure); solo se considera como copia fuera de línea (mitigación a) |
| Respaldos LTR como protección regional | La LTR vive en la misma región y no protege ante su pérdida; además prolonga datos suprimidos |
| Usar servicios no verificados (Container Apps, Notification Hubs) y "ver qué pasa" | Riesgo de bloqueo al desplegar y de incumplir la residencia |

## Consecuencias

- **Positivas:** cumplimiento verificable de D12 y PRV-030; los clientes reciben una declaración clara de dónde están sus datos; los subencargados se minimizan.
- **Negativas:** sin copia de Azure fuera de la región; ante pérdida permanente, la plataforma no tiene RTO comprometido y la evidencia depende de la copia de custodia de cada cliente (D43), que debe configurar. No hay RTO comprometido ante la caída regional, aunque la captura offline lo amortigua. El correo es una excepción documentada a la residencia (D42).

## Estado

**Aceptado** — 13-nov-2026 · v0.2 · actor: dueño del producto · decisiones D12, D42, D43, D47, D48 y D51 (auditorías A-01, A-06, V2-01, V2-06, V3-01 y V3-06). Q-01 y Q-03 resueltas; Q-02 (proveedor de SMS) sigue abierta.

## Trazabilidad

D4, D12, D42, D43, D47, D48; SEC-060; RNF-001, RNF-003, RNF-024; PRV-003, PRV-030; SEC-048, SEC-049 (Fase 2, condicionado), SEC-059; 08 §4.8, P-02, RR-05, RR-09; 05 §19.
