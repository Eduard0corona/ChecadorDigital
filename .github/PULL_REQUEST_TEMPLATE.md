<!--
PLANTILLA DE PR (BLK-F0-001). Fuente: docs/normative/v0.4/specs/10-plan-de-implementacion.md §4.2 (sección 9) y
docs/normative/v0.4/AI-11_TASK_PROMPT_TEMPLATE.md. Si difieren, prevalece 10 §4.
Los comentarios HTML como este no se ven en el PR publicado: bórralos o déjalos, pero llena todas las secciones.

Título del PR (obligatorio, lo valida el job "conventions" de CI):  [BLK-<FASE>-###] <Título>
Ejemplo:  [BLK-F0-001] Monorepo, convenciones para agentes y CI de PR
Commits:  tipo(BLK-F#-###): descripción   Ejemplo:  feat(BLK-F0-001): add root build props
Detalle de convenciones: docs/development/convenciones.md
-->

> [!IMPORTANT]
> **Este PR debe estar en Draft.** Nunca lo marques como "Ready for review", no actives el auto-merge, no hagas merge ni force-push. El dueño decide cuándo pasa a revisión y fusiona (10 §5.1, G1 a G4).

| Campo | Valor |
|---|---|
| **Block ID** | `BLK-<FASE>-###` |
| **Versión de docs (`{{DOCS_TAG}}`)** | <!-- Etiqueta git aprobada por el dueño. Mientras no exista, escribe: "sin etiqueta (la crea el dueño)". --> |
| **Dependencias verificadas** | <!-- Bloques previos con merge en main, o "—" si no tiene. Ejemplo: BLK-F0-003, BLK-F0-004 --> |
| **Archivos normativos leídos** | <!-- archivo §sección: IDs. Ejemplo: specs/05-arquitectura.md §3.3, §3.4: ADR-001 --> |

## 1. Resumen

<!-- 10 líneas como máximo: qué cambia y por qué. -->

## 2. Trazabilidad

<!-- Un renglón por ID implementado (RF / RN / NRM / SEC / PRV / UX / TST). Las pruebas llevan [Trait("TST", "TST-###")] o el nombre RF_XXX_NNN_CAn_... -->

| ID | Archivo(s) | Prueba(s) |
|---|---|---|
| | | |

## 3. Decisiones y `SUPUESTO:` tomados

<!-- Una decisión por línea. Ante una ambigüedad se elige la opción más conservadora (no pierde datos, no expone datos, no relaja seguridad) y se marca con SUPUESTO: aquí y en el código. Incluye ADR propuestos y dependencias nuevas con su licencia permisiva (MIT, Apache-2.0, BSD-*, ISC) y su justificación. -->

- `SUPUESTO:` 

## 4. `PREGUNTA ABIERTA:` para el dueño

<!-- Una pregunta por línea, con la opción que se asumió mientras tanto. Escribe "Ninguna" si no hay. -->

- `PREGUNTA ABIERTA:` 

## 5. Migraciones

<!-- DDL resumido, clasificación expand/contract (solo aditivas; compatibles con el código N-1) e impacto en la ruta caliente del marcaje (Punch, LedgerEntry, Outbox). Escribe "No aplica" si el PR no toca la base de datos. -->

## 6. Pruebas

<!-- Comandos ejecutados y resultado (salida real, no resumida de memoria). Capturas o video si hay UI; métricas si hay presupuesto de rendimiento. -->

```text
dotnet restore Jornada.slnx
dotnet build Jornada.slnx -c Release --no-restore -warnaserror
dotnet test --solution Jornada.slnx -c Release --no-build
pnpm install --frozen-lockfile
pnpm -r typecheck
pnpm -r lint
pnpm -r test
pnpm run format:check
python3 tools/check_banned_packages.py
python3 tools/check_rf_tests.py
python3 tools/check_sec_tests.py
```

## 7. Checklist de gates (10 §5.2)

<!-- Copia literal de 10 §5.2 (no condensada). Marca solo lo que verificaste. Si una categoría no aplica, escribe "N/A" y por qué; no la dejes en blanco. G1 exige que el agente marque esta lista; G2 la usa el dueño. -->

**Generales (10 §4.2, sección 8)**
- [ ] CI completo verde: build sin warnings, pruebas y paquetes prohibidos. Sin CodeQL ni escáner de licencias en CI (D52): la revisión de seguridad la hacen el dueño y los agentes (`claude-review` no cuenta en borrador) y las licencias de cada dependencia nueva se declaran y revisan en este PR (05 §3.4.1).
- [ ] Cada CA de RF tiene una prueba `RF_XXX_NNN_CAn_...` (TST-090) y los TST/CP listados están verdes.
- [ ] Documentación técnica actualizada y PR en Draft con esta plantilla completa.

**Seguridad**
- [ ] Todo endpoint nuevo está en `PermissionMatrix` y en la prueba generada (SEC-029); denegación por defecto.
- [ ] DTOs explícitos, límites de tamaño, validación; sin *mass assignment* (SEC-043).
- [ ] Operaciones sensibles (exportar, ver selfie o coordenadas, cambiar geocercas o reglas) exigen reautenticación reciente (05 §8.3).
- [ ] Sin secretos en código ni configuración; identidades administradas (SEC-037).
- [ ] Dependencias nuevas justificadas, con licencia permitida y sin paquetes prohibidos.
- [ ] Sin SQL crudo interpolado; `*Reader` revisado si hay Dapper.
- [ ] Partición de *rate limiting* asignada a los endpoints nuevos.
- [ ] Superficie nueva reflejada en `docs/security/threat-model.md` cuando aplica.

**Aislamiento multi-tenant**
- [ ] Tablas nuevas con `TenantId` y cobertura RLS (filtro + 3 bloqueos; una tabla de historia, solo el filtro: 06 §4.2) verificada por DbMigrator.
- [ ] Endpoints con IDs incluidos en la suite de aislamiento; acceso cruzado → 404.
- [ ] Jobs y mensajes de outbox con `TenantId` explícito y `TenantScope`.
- [ ] Blobs con prefijo `{tenantId}/` verificado antes de leer; llaves de caché con `TenantId`.
- [ ] Ninguna consulta que cruce tenants; procesos multi-tenant iteran tenants.

**Integridad**
- [ ] Todo hecho probatorio se encadena con `IIntegrityLedger` **en la misma transacción**.
- [ ] Nada hace `UPDATE`/`DELETE` sobre tablas append-only; los cambios son eventos.
- [ ] Lo derivado (jornada, métricas) no entra a la cadena y es reconstruible.
- [ ] Ningún cambio a la forma canónica sin `v:2`, vectores dorados nuevos y ADR.
- [ ] Datos suprimibles fuera de la cadena, con compromiso con sal.
- [ ] Procedimiento de `retention` nuevo o cambiado: firmado con las condiciones de 06 §8 y con TST-119 (pruebas negativas del rol de retención) en verde.

**Migraciones**
- [ ] Solo aditivas (expand/contract); compatibles con el código N-1 (corren antes del *swap*).
- [ ] Scripts de `db/security/` idempotentes; DbMigrator verifica cobertura RLS.
- [ ] Impacto en la ruta caliente del marcaje evaluado (índices nuevos en `Punch`, `LedgerEntry`, `Outbox`).
- [ ] Probadas sobre una base con datos sintéticos de volumen piloto.
- [ ] Sin pérdida de datos; plan de corrección hacia adelante.

**Privacidad**
- [ ] Datos personales clasificados (`[PersonalData]`, `[SensitiveData]`) y fuera de logs y eventos.
- [ ] Almacén nuevo con `IRetentionHandler` registrado (o tarea creada para BLK-F2-001 si aún no existe).
- [ ] Notificaciones genéricas (D26) con prueba de contrato de plantillas.
- [ ] Exportaciones minimizadas por defecto; inclusión de coordenadas o selfies con motivo y bitácora.
- [ ] Ningún servicio nuevo fuera de México sin inventario de residencia y ADR (D12, D22).
- [ ] ¿Cambia el aviso de privacidad o el convenio? Si sí, tarea de actualización de plantillas.

**Accesibilidad** (si hay UI)
- [ ] axe sin violaciones *serious/critical* en las pantallas tocadas.
- [ ] Navegación por teclado y foco visible (web); etiquetas de lector de pantalla (móvil).
- [ ] Estado nunca solo por color (`StatusBadge` con icono + texto).
- [ ] Texto escalable al 200 % sin pérdida de función; objetivos táctiles ≥ 44 pt / 48 dp.
- [ ] Cadenas en i18n es-MX; formatos de fecha y hora de RNF-015.

**Rendimiento**
- [ ] Ruta caliente del marcaje: sin consultas N+1, presupuesto p95 ≤ 500 ms en servidor (RNF-004).
- [ ] Listados paginados por cursor; > 10,000 filas → asíncrono.
- [ ] Cargas útiles móviles dentro de RNF-019; listas virtualizadas en gama baja.
- [ ] Consultas de reporte desde agregados, sin réplica de lectura (D23).

**Trazabilidad y documentación**
- [ ] El PR lista los IDs implementados con su prueba; las pruebas llevan `[Trait("TST", "TST-###")]` o `RF_…` en el nombre.
- [ ] Desviaciones de docs explicadas; decisiones nuevas como ADR propuesto.

## 8. Cambios a docs propuestos

<!-- Contradicciones, errores o vacíos en docs/normative/** que encontraste: archivo §sección, qué dice, qué propones. Nunca los edites en este PR. Escribe "Ninguno" si no hay. -->

## 9. Reporte de autoverificación y rollback

**Autoverificación** (qué revisaste contra cada sección del prompt del bloque y qué quedó pendiente):

<!-- Ejemplo: "§3 Alcance: completo. §7 Pruebas: TST-048 verde; TST-051 pendiente porque ..." -->

**Rollback** (cómo se revierte este cambio y qué deja atrás):

<!-- Revert del PR (squash) y, si hubo migraciones, corrección hacia adelante (sin rollback de esquema; PITR solo como último recurso). -->
