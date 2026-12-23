# 11 — Estrategia de pruebas

> **Dueño de los IDs** `TST-###` (casos y suites de prueba).
> **Estado editorial:** v0.4 — sigue la versión del README (historial de cambios en README §5) · **Fecha:** 13-nov-2026.
> **Vinculante:** decisiones D1–D63 del `README.md`. Este documento define **qué** debe demostrarse y **dónde** corre; cada bloque de `10-plan-de-implementacion.md` declara qué `TST` forman su definición de terminado.
> **Depende de:** `01` (NRM), `02` (RF, RNF), `03` (RN y casos de referencia CP-01…CP-40), `05` + `docs/adr/` (arquitectura, §20 pruebas de carga), `08` (PRV, SEC, matriz antifraude §6), `09` (UX, §8 accesibilidad). Cita `04-reportes-y-metricas.md` (MET/REP), `06-modelo-de-datos.md` (ENT) y `07-api.md` (API) por sus IDs.
> **Numeración:** `TST-001…040` = regresión de CP-01…CP-40 (1:1) · `TST-041…080` = casos críticos adicionales de cumplimiento · `TST-081…089` = casos de las decisiones D33–D41 y de ADR-020 · `TST-090…093` = aceptación por RF, métricas contra datos dorados, prolongación por siniestro y aceptación SEC/PRV (revisión ola 3) · `TST-101…118` = suites no funcionales.

---

## 1. Objetivos y pirámide de pruebas

### 1.1 Qué deben demostrar las pruebas

Las pruebas existen para sostener, ante un cliente, un perito o la autoridad, ocho **propiedades de cumplimiento**. Cada `TST` declara cuál protege.

| # | Propiedad | Origen |
|---|---|---|
| PC-1 | **Nunca perder un marcaje real**: lo capturado en el dispositivo llega al servidor exactamente una vez; ante duda se registra "en revisión" | P-4, P-A1, D18, D25, RNF-007/008 |
| PC-2 | **Nunca inventar ni borrar**: sin marcajes automáticos; originales inmutables; cambios como eventos | P-1, P-2, NRM-007, NRM-009, D14 |
| PC-3 | **Integridad verificable por terceros**: una alteración en la BD o en una exportación se detecta sin acceso a nuestra base | NRM-012, SEC-005…009, RNF-026, D13 |
| PC-4 | **Aislamiento entre tenants** en API, BD, procesos de fondo, blobs y cachés | RNF-025, SEC-002, SEC-003, SEC-028 |
| PC-5 | **Registro acordado**: correcciones, convenio y resumen semanal sin aceptación tácita, con la disputa visible | NRM-010, 014, 016; D14, D15, D21, D29 |
| PC-6 | **Cálculos legales correctos** por fecha de jornada, año, zona horaria y política | NRM-018…036, RNF-010, 03 completo |
| PC-7 | **Privacidad**: minimización, retención, supresión con cadena intacta, legal hold, ARCO, notificaciones sin datos personales | PRV-*, D22, D26, D27, D28 |
| PC-8 | **Exportación para la autoridad completa, reproducible y verificable** | NRM-057, RF-AUT-001…006 |

### 1.2 Pirámide

| Nivel | Qué cubre | Herramientas | Dónde corre | Proporción orientativa |
|---|---|---|---|---|
| **Unitarias de reglas y dominio** | RN de 03, máquinas de estado, evaluadores de verificación, hora confiable, forma canónica, Merkle, plantillas | xUnit v3 + Shouldly (05 §3.3), `FakeTimeProvider` | Cada PR | ~65 % de las pruebas |
| **Propiedades** | Invariantes del cálculo de jornada, zonas horarias, canonicalización, árboles Merkle, idempotencia de recálculo | CsCheck | PR (100 casos por propiedad) · nocturno (10,000) | Incluidas arriba |
| **Integración** | RLS y aislamiento, append-only, cadena y anclaje, outbox y jobs, sincronización, exportaciones, retención, contra **SQL Server real** | Testcontainers (SQL Server 2022, Azurite), WireMock.Net (FCM, APNs, ACS, Play Integrity), Respawn | Cada PR | ~25 % |
| **Contrato** | OpenAPI sin cambios incompatibles; cliente generado; payloads dorados por versión de app; plantillas de notificación; matriz de permisos y suite de aislamiento generadas | Spectral (*ruleset* propio con `x-rf`/`x-sec`/`x-roles` obligatorios), validador OpenAPI 3.1, `oasdiff`, Orval, generadores propios (BLK-F0-007), Schemathesis | PR · Schemathesis nocturno | ~5 % |
| **E2E web** | Flujos críticos de trabajador, jefe, RH y superadmin; accesibilidad automática | Playwright + `@axe-core/playwright` | PR (humo de flujos tocados) · nocturno (completo en `staging`) | ~3 % |
| **E2E móvil y kiosco** | Activación, marcaje en línea y sin conexión, QR, selfie, correcciones, kiosco | **Maestro** | Nocturno en emulador Android y simulador iOS · pre-release en dispositivos reales | ~2 % |
| **Nativas** | Módulo `@jornada/device-keys` (llaves, firma, monotónico, atestación) | Pruebas instrumentadas Android (JUnit) y XCTest en dispositivo | Cuando cambia el módulo y en cada pre-release | — |
| **No funcionales** | Carga, resiliencia, seguridad, accesibilidad manual, dispositivos, batería y datos | k6, ZAP, MobSF, revisión de seguridad por agentes de IA (D52), Trivy, PSRule, NVDA/VoiceOver/TalkBack | Nocturno, pre-release y por fase (§4, §5) | — |

### 1.3 Decisiones

| Tema | Decisión | Motivo | Alternativa descartada |
|---|---|---|---|
| E2E móvil | **Maestro** | Flujos YAML legibles para el dueño y para agentes; caja negra sobre *development builds* de Expo sin instrumentar el bundle; esperas automáticas (menos intermitencia); comandos de ubicación simulada (`setLocation`) y de modo avión en Android; mismo runner para app y kiosco | **Detox**: sincronización gris más precisa, pero exige configuración nativa por plataforma, se acopla a versiones de React Native y cuesta más mantener para un dueño backend. Limitación de Maestro que se compensa: no ve el estado interno → la conciliación de RNF-008 se hace por API (conteos del servidor contra el generador) y con una pantalla de diagnóstico **solo en builds de prueba** (una prueba verifica que no existe en el binario de producción); en iOS el corte de red se simula con un interruptor de red de builds de prueba más prueba manual en dispositivo |
| Carga | **k6** (coincide con 05 §20) | Scripts versionados, ejecución desde una VM en Mexico Central, umbrales como código; sobres **prefirmados** por el generador sintético (§3.1) | **NBomber**: escenarios en C#, pero su uso empresarial requiere licencia comercial (verificar) y no aporta capacidades necesarias |
| Propiedades | **CsCheck** | Independiente del framework de pruebas (evita acoplarse a adaptadores de xUnit v3), licencia MIT, *shrinking* útil | FsCheck (adaptadores por versión de xUnit) |
| BD en pruebas | **Testcontainers SQL Server 2022** | RLS y `SESSION_CONTEXT` idénticos a Azure SQL; pruebas reproducibles en cada PR | BD en memoria o SQLite (no tienen RLS) |
| Diferencias con Azure SQL | Se prueban en `staging`: autenticación por identidad administrada, auditoría SQL, *private endpoints*, conmutación por falla de zona | Paridad funcional en CI; paridad operativa en `staging` | — |
| WORM | **Pruebas contra Azure real en `staging`** (TST-043) | Azurite no emula de forma fiable las políticas de inmutabilidad | Simular con *mocks* (no prueba nada) |
| Mutación | **Stryker.NET** nocturno en `Attendance` (motor de cálculo), `Integrity` y `TimeTracking.Domain` (hora confiable, verificación, decisión) | Detecta pruebas que no prueban (riesgo RP-08 de 10) | — |

### 1.4 Convenciones y trazabilidad automática

- Toda prueba ligada a un caso lleva su ID: `[Trait("TST", "TST-026")]` (xUnit), etiqueta `@TST-026` (Playwright), `tags: [TST-026]` (Maestro), nombre de escenario en k6. Los criterios de aceptación se nombran `RF_COR_005_CA1_employer_resolved_marks_disputed`.
- Job `traceability` en CI: genera la matriz `TST → pruebas → último resultado`, falla si un `TST` exigido por el gate de la fase vigente (§2.4) no tiene prueba automatizada o está en rojo, y verifica que **cada CP de 03 §15 tenga su fixture** (§3.2). La matriz se publica como artefacto del pipeline nocturno.
- Las pruebas no dependen del reloj real (`FakeTimeProvider`), de la zona horaria de la máquina ni del orden de ejecución.

### 1.5 Invariantes para pruebas de propiedades

Generadores de CsCheck para horarios, marcajes (en línea y offline, con desorden de llegada), zonas IANA de México, políticas y parámetros por año. Cada invariante es una prueba con su ID de regla.

| # | Invariante | Regla | Bloque |
|---|---|---|---|
| INV-01 | `0 ≤ W_d ≤` duración bruta de la jornada; `W_d ≤ open_workday_max_hours` | RN-005, RN-027 | BLK-F1-016 |
| INV-02 | El resultado no depende del **orden de llegada** de los marcajes, solo de su hora confiable y desempate (permutaciones de la lista de entrada) | RN-021, RN-024 | BLK-F1-016 |
| INV-03 | Recalcular con las mismas entradas da el mismo resultado y el mismo hash del resultado (idempotencia) | RN-223 | BLK-F1-017 |
| INV-04 | La duración de cualquier intervalo es independiente de la zona de referencia; solo cambian fecha y clasificación | Z2, RN-003 | BLK-F1-016 |
| INV-05 | Una corrección `PendingEmployee` o `PendingApproval` no altera ningún cálculo | RN-165 | BLK-F1-019 |
| INV-06 | El piso a minutos se aplica una sola vez por concepto: `Σ floor(parciales) ≤ floor(Σ parciales)` y el sistema usa el segundo | 03 §0.1 | BLK-F1-016 |
| INV-07 | La clasificación del art. 60 coincide con el conteo de minutos entre 20:00 y 06:00 locales del intervalo efectivo | RN-045 | BLK-F1-016 |
| INV-08 | JCS: `canon(parse(canon(x))) = canon(x)`; reordenar claves no cambia el hash; cualquier cambio de un valor sí lo cambia | 05 §5.3 | BLK-F1-003 |
| INV-09 | Merkle (RFC 6962): toda hoja tiene prueba de inclusión válida; alterar una hoja cambia la raíz; el orden de hojas es por `employee` | 05 §5.6 | BLK-F1-015 |
| INV-10 | Hora confiable: con el mismo `bootId`, el resultado no depende de `deviceWallClock`; siempre `≤ ServerReceivedAt` | RN-007 | BLK-F1-013 |
| INV-11 | Sincronización (modelo): enviar cualquier multiconjunto de elementos de un lote, en cualquier orden y con repeticiones, produce exactamente un `Punch` por `clientPunchId` | RN-023, SEC-013 | BLK-F1-013 |
| INV-12 | Extra: minutos registrados = ordinarios + extra clasificada + remanente; ningún minuto trabajado desaparece por falta de autorización | P-3, RN-083, RN-086 | BLK-F2-011 |
| INV-13 | Vacaciones: el saldo nunca es negativo salvo política explícita; la suma de consumos por periodo de origen = días descontados | RN-105 | BLK-F2-008 |
| INV-14 | Escalamiento con reloj laborable (resolución del dueño del 19-dic-2026, PA-F2-004-3): el plazo acumula solo horas efectivas del horario del aprobador en su zona IANA; el vencimiento cae dentro de un tramo de ese horario o en su final, nunca en fin de semana sin horario ni en un festivo aplicable; en una jornada parcial solo cuentan sus horas; sin horario se usa el respaldo L–V 09:00–18:00 de `Approval.fallback_business_hours` (S-18); con reloj natural (`LateArrivalPermission`, `EarlyDeparture` y `HourlyLeave`) cuenta toda hora; `Leave` (permiso con o sin goce) usa reloj laborable. Precisión del dueño del 22-dic-2026 (PA-F2-004-45): para RH como grupo o un aprobador sin expediente, el respaldo en `Tenant.DefaultTimeZone`; solo se descuentan las pausas no computables que existen, nunca dos veces; la propiedad se cumple con un cambio de zona, un festivo y una pausa declarada (con el respaldo sin pausas ni festivos, 24 h laborables desde el viernes a las 17:00 vencen el miércoles a las 14:00). Precisión del dueño del 22-dic-2026 (PA-F2-004-49): ese respaldo aplica únicamente los festivos nacionales; un festivo nacional detiene el cómputo (24 h desde el viernes 29-ene-2027 a las 17:00 vencen el jueves 4-feb-2027 a las 14:00, por el lunes 1-feb), un festivo local del centro del solicitante no lo altera y, para el mismo grupo y la misma hora de inicio, dos solicitantes de centros distintos reciben el mismo vencimiento. Resolución de la clave del respaldo (`SUPUESTO`, revisión del PR #497, comentario 5025892373): con `Approval.fallback_business_hours` ajustada en una sola razón social, dos solicitudes de razones sociales distintas que esperan al mismo grupo de RH reciben el mismo vencimiento (solo cuenta el valor de nivel `Tenant`); un aprobador con expediente y sin horario, con su propio ajuste de la clave, usa ese ajuste y no el del trabajador del sujeto | RN-203 | BLK-F2-004 |

---

## 2. Casos críticos de cumplimiento `TST-###`

### 2.1 Convenciones

- **Nivel:** `U` unitaria · `P` propiedades · `I` integración (Testcontainers) · `C` contrato · `E` E2E web · `M` E2E móvil/kiosco · `S` en `staging` contra Azure real · `D` dispositivo físico o granja · `X` manual guiado.
- **Bloque:** bloque de 10 cuya definición de terminado incluye el caso; "parcial" = el bloque cubre una parte y el siguiente la completa. Un caso queda **completo** cuando todos sus bloques tienen merge.
- Los datos de entrada y resultados esperados de TST-001…040 están en 03 §15; aquí no se repiten: se implementan como fixtures YAML (§3.2).

### 2.2 Regresión de reglas: TST-001…040 (= CP-01…CP-40)

| TST | CP | Escenario (03 §15) | Nivel | Bloque(s) | PC |
|---|---|---|---|---|---|
| TST-001 | CP-01 | Turno nocturno que cruza medianoche con comida | U | BLK-F1-016 (`W_d`, clasificación) · BLK-F2-011 (extra no autorizada) | PC-6 |
| TST-002 | CP-02 | Clasificación art. 60 | U, P | BLK-F1-004 (horario) · BLK-F1-016 | PC-6 |
| TST-003 | CP-03 | Cambio de horario en Ciudad Juárez | U | BLK-F1-016 · BLK-F2-011 (63 min de extra) | PC-6 |
| TST-004 | CP-04 | Tolerancia y base de minutos | U | BLK-F2-005 | PC-6 |
| TST-005 | CP-05 | Aviso de retardo (y variante sin entrada) | U, I | BLK-F2-005 · BLK-F2-010 (falta preliminar) | PC-6 |
| TST-006 | CP-06 | Permiso para llegar tarde aprobado | U | BLK-F2-005 | PC-6 |
| TST-007 | CP-07 | Permiso aprobado después del retardo (recálculo) | I | BLK-F2-005 | PC-6 |
| TST-008 | CP-08 | Permiso expirado con escalamiento | I | BLK-F2-004 · BLK-F2-005 | PC-6 |
| TST-009 | CP-09 | Salida anticipada | U | BLK-F2-005 | PC-6 |
| TST-010 | CP-10 | Permiso por horas con regreso tardío | U | BLK-F2-005 | PC-6 |
| TST-011 | CP-11 | Semana con 11 h extra en 2027 | U | BLK-F2-011 | PC-6 |
| TST-012 | CP-12 | Semana con 15 h extra en 2027 | U | BLK-F2-011 | PC-6 |
| TST-013 | CP-13 | Acumulación de minutos | U, P | BLK-F2-011 | PC-6 |
| TST-014 | CP-14 | Jornada de 12:30 | U | BLK-F2-011 | PC-6 |
| TST-015 | CP-15 | Menor de 17 años | U, I | BLK-F2-003 (bloqueo al programar) · BLK-F2-011 | PC-6 |
| TST-016 | CP-16 | Horario 6×8 no ajustado a 2027 | U | BLK-F2-003 (advertencia) · BLK-F2-011 | PC-6 |
| TST-017 | CP-17 | Semana que cruza 2027→2028 (tres reglas) | U | BLK-F1-001 (`week_crossing_rule`) · BLK-F2-011 | PC-6 |
| TST-018 | CP-18 | Base pactada vs. legal | U | BLK-F2-011 | PC-6 |
| TST-019 | CP-19 | Festivo, domingo y 7.º día | U | BLK-F2-003 · BLK-F2-011 | PC-6 |
| TST-020 | CP-20 | Vacaciones con festivo y FIFO | U | BLK-F2-008 | PC-6 |
| TST-021 | CP-21 | Vacaciones interrumpidas por incapacidad | U, I | BLK-F2-008 · BLK-F2-010 | PC-6 |
| TST-022 | CP-22 | Proporcionales al término | U | BLK-F2-008 | PC-6 |
| TST-023 | CP-23 | Paternidad desde jueves (mínimo no reducible) | U | BLK-F2-010 | PC-6 |
| TST-024 | CP-24 | Faltas en 30 días | U, I | BLK-F2-010 | PC-6 |
| TST-025 | CP-25 | Falta preliminar anulada por sincronización tardía | I | BLK-F1-013 · BLK-F1-017 · BLK-F2-010 | PC-1, PC-6 |
| TST-026 | CP-26 | Corrección rechazada → contrapropuesta → `EmployerResolved` (y variante `NoResponse`) | I, E | BLK-F1-019 · BLK-F1-022 · BLK-F1-030 (sección "no aceptadas") | PC-5, PC-8 |
| TST-027 | CP-27 | Corrección del trabajador aprobada con cambio | I | BLK-F1-019 | PC-5 |
| TST-028 | CP-28 | Marcaje offline sincronizado después del cierre | I | BLK-F1-013 · BLK-F1-028 · BLK-F3-001 | PC-1, PC-6 |
| TST-029 | CP-29 | Viajero de zona Centro a Pacífico (y viaje retroactivo) | U, I | BLK-F2-006 | PC-6 |
| TST-030 | CP-30 | Hora del dispositivo manipulada (con y sin reinicio) | U | BLK-F1-013 | PC-1, PC-3 |
| TST-031 | CP-31 | Duplicado y fuera de secuencia | I | BLK-F1-006 (a) · BLK-F1-013 (b) · BLK-F1-017 · BLK-F2-005 (retardo recalculado) | PC-1, PC-2 |
| TST-032 | CP-32 | Fuera de geocerca y viaje retroactivo | I | BLK-F1-010 (`UnderReview`) · BLK-F2-006 (`AutoRevalidated`) | PC-1 |
| TST-033 | CP-33 | Desconexión en teletrabajo | I | BLK-F2-007 | PC-7 |
| TST-034 | CP-34 | Híbrido sobre el 40 % | U | BLK-F2-006 | PC-6 |
| TST-035 | CP-35 | Delegación, autoaprobación y cambio de jefe | I | BLK-F2-004 | PC-5 |
| TST-036 | CP-36 | Cambio de política a mitad de periodo (y periodo cerrado) | I | BLK-F2-005 · BLK-F3-001 (variante) | PC-6 |
| TST-037 | CP-37 | Publicación de disposiciones STPS (datos ficticios) | I | BLK-F1-001 · BLK-F3-012 (datos reales) | PC-6, PC-8 |
| TST-038 | CP-38 | Lactancia | U | BLK-F2-010 | PC-6 |
| TST-039 | CP-39 | Suspensión disciplinaria | U | BLK-F2-010 | PC-6 |
| TST-040 | CP-40 | Convenio no aceptado (v1 vigente, v2 pendiente, sin convenio) | I, E | BLK-F1-020 · BLK-F1-030 (exportación) | PC-5 |

### 2.3 Casos adicionales: TST-041…093

#### Integridad (PC-3)

| ID | Caso | Dado / Cuando / Entonces | Traza | Nivel | Bloque |
|---|---|---|---|---|---|
| TST-041 | Manipulación directa en BD | Dado un tenant con 30 días de marcajes anclados · cuando un DBA (principal de emergencia) modifica `occurredAt` de un `Punch` y su `LedgerEntry` · entonces `VerifyIntegrityJob` emite alerta **P1** en ≤ 24 h y `jornada-verify` sobre una exportación reporta la cadena rota con el trabajador y el `seq` de la primera ruptura (código de salida ≠ 0) | RF-MAR-017 CA2, SEC-006, SEC-009, RNF-026 | I, S | BLK-F1-015 · BLK-F1-031 |
| TST-042 | Restauración con historia reescrita | Dada una copia de la BD donde se insertó y se eliminó una entrada de hace 10 días y se recalcularon las cadenas · cuando corre la verificación · entonces la raíz Merkle del día no coincide con el anclaje WORM y la cadena de anclajes (`prevAnchorSha256`) señala el día | SEC-007, 05 §5.1 | I | BLK-F1-015 |
| TST-043 | Anclaje WORM inmutable | Dado el contenedor `anchors` con política de inmutabilidad · cuando la identidad del Worker y una cuenta con rol *Owner* intentan borrar o sobrescribir un `anchor.json` · entonces ambas operaciones fallan; un día sin actividad genera anclaje; un día faltante se detecta | SEC-007 | S | BLK-F1-015 (+ BLK-F0-008) |
| TST-044 | Vectores dorados e implementación independiente | Dados los vectores `v1` · cuando corren la implementación C# y el verificador Python de referencia · entonces producen hashes idénticos; un cambio de serialización (orden de claves, float, zona) rompe CI | NRM-012, RT-04 | U, C | BLK-F1-003 |
| TST-045 | Paquete alterado y firma | Dado un paquete exportado · cuando se modifica un byte de `marcajes.csv` · entonces `jornada-verify` y la página `/verify` responden "No coincide" e indican el archivo; con el paquete íntegro, la firma JWS valida con el JWKS publicado; CLI y verificador Python dan el mismo veredicto | RF-AUT-003 CA1/CA2, RF-AUT-004 CA2, SEC-054 | I, C | BLK-F1-030 · BLK-F1-031 |
| TST-046 | Append-only en todas las tablas probatorias | Dadas las tablas de 05 §5.2 · cuando `jornada_api` o `jornada_worker` ejecutan `UPDATE`/`DELETE` · entonces el permiso o el trigger lo impide y la auditoría SQL registra el intento | SEC-005, NRM-009 | I | BLK-F0-004 (+ cada bloque que agrega tablas) |
| TST-047 | Concurrencia en la cadena | Dados dos dispositivos del mismo trabajador · cuando registran 200 marcajes simultáneos · entonces `seq` es continuo, no hay bifurcación ni *deadlock* sin reintento, y la cadena verifica | SEC-006, RT-14 | I | BLK-F1-003 |

#### Aislamiento multi-tenant (PC-4)

| ID | Caso | Dado / Cuando / Entonces | Traza | Nivel | Bloque |
|---|---|---|---|---|---|
| TST-048 | Cobertura RLS completa | Dado el esquema desplegado · cuando se compara `sys.security_predicates` con las tablas que tienen `TenantId` (incluidas tablas de historia) · entonces cada una tiene filtro + 3 bloqueos en una política habilitada (una tabla de historia, solo el filtro: 06 §4.2); una tabla nueva sin predicado hace fallar DbMigrator y el pipeline | SEC-002 | I | BLK-F0-004 |
| TST-049 | Consulta directa por SQL | Dada una sesión con `TenantId = A` · cuando ejecuta `SELECT` sin `WHERE` sobre cada tabla de negocio, o `INSERT` con `TenantId = B` · entonces cero filas de B y error 33504; sin `SESSION_CONTEXT`, cero filas (falla cerrado) | SEC-002 CA | I | BLK-F0-004 |
| TST-050 | Acceso cruzado por API (BOLA) y matriz de permisos | Dada la suite generada desde `openapi/v1.json` · cuando cada endpoint con IDs se invoca con token del tenant A e IDs del tenant B, y cada rol invoca endpoints fuera de su permiso · entonces 404 (o 403 sin revelar existencia); un endpoint nuevo sin cobertura o sin entrada en la matriz rompe CI | SEC-003, SEC-028, SEC-029 | C, I | BLK-F0-007 (+ todo bloque con endpoints) |
| TST-051 | Procesos de fondo y *pool* de conexiones | Dado un mensaje de outbox o un job con `TenantId = A` · cuando se ejecuta · entonces solo ve datos de A; un job sin `TenantId` falla; alternar tenants en el mismo *pool* no filtra contexto (`sp_reset_connection`) | SEC-002, 05 §4.3 | I | BLK-F0-004 · BLK-F0-005 |
| TST-052 | Blobs, cachés y descargas | Dado un blob de selfie o exportación del tenant B · cuando un usuario de A pide su descarga por ID · entonces 404; las rutas de blob llevan prefijo `{tenantId}/` verificado; las llaves de caché incluyen `TenantId` | 05 §4.5 (5–6) | I | BLK-F1-023 · BLK-F1-029 |
| TST-053 | Identidad y contexto de tenant | Dado un usuario con membresía en dos tenants · cuando cambia de tenant · entonces obtiene un token nuevo con un solo `tenant_id`; cabeceras, ruta o cuerpo con otro `tenant_id` se ignoran | 05 §4.3, §8.1 | I | BLK-F0-006 |

#### Sin conexión (PC-1)

| ID | Caso | Dado / Cuando / Entonces | Traza | Nivel | Bloque |
|---|---|---|---|---|---|
| TST-054 | Firma inválida y dispositivo revocado | Dado un lote · cuando un sobre tiene firma inválida, o su dispositivo fue revocado **antes** de la captura · entonces la firma inválida es `Rejected` (`SignatureInvalid`) sin `Punch` y con registro en `RejectedSubmission`, y el revocado antes de la captura es `AttemptRecorded` (`DeviceRevokedBeforeCapture`, `PunchAttempt` encadenado, 07 §4.4); revocado **después** → aceptado con `DeviceRevokedAfterCapture` (`KioskRevokedAfterCapture` en kiosco); un kiosco revocado por `Compromised` no obtiene `kiosk:drain` | SEC-012, SEC-018, RN-151, RF-VER-013 CA2 | U, I | BLK-F1-013 · BLK-F2-002 (kiosco) |
| TST-055 | Repetición de lotes | Dado un lote de 50 · cuando se envía 3 veces y una cuarta mezclado con 10 nuevos · entonces existen exactamente 60 marcajes; las repeticiones responden `duplicate` con el folio original; un mismo `clientPunchId` con contenido distinto se rechaza con `ClientPunchIdConflict` sin datos del original y queda en `RejectedSubmission` (RN-023; detalle en TST-094/095) | SEC-013, RF-MAR-005 CA1, RN-023 | I | BLK-F1-013 |
| TST-056 | Hora confiable: tabla de decisión completa de RN-007 (auditorías V3-02 y V3-04) | Prueba parametrizada que recorre **cada fila** de la tabla de decisión de RN-007 y las combinaciones cruzadas `timeToken` {válido, ausente, inválido, de otro dispositivo, `serverInstant` alterado} × arranque {igual, distinto} × contador {≥, <} × antigüedad del ancla {≤ 14 d, > 14 d} × ancla {≤ recepción, > recepción}: entonces `MonotonicEstimate` **solo** cuando `HasUsableAnchor` es verdadero; en cualquier otro caso `DeviceClockCorrected` (o `Unverifiable` sin `LastClockOffsetMs`), `UnanchoredEstimate`, `timeBound.notBefore = null` y `TimeUncertaintyReason` = primera condición fallida; en particular, **`timeToken` válido con `bootId` distinto → `notBefore = null`**; en línea, `ServerObserved` con `notBefore = notAfter = recepción`; una estimación posterior a la recepción se acota y agrega `ClampedToReceipt`; la hora del dispositivo **siempre** se conserva. La misma función `HasUsableAnchor` se usa en el servidor, en `jornada-verify` y en la prueba (sin reimplementarla) | RN-007, RN-008, SEC-014, NRM-004 | U, P | BLK-F1-013 |
| TST-057 | Fuera de la ventana offline (D25) | Dado un marcaje capturado hace 80 h · cuando se sincroniza con ventana de 72 h · entonces `UnderReview` + `OfflineDelayExceeded`; con ventana de 168 h → `Valid`; con llave de software y 30 h → `OfflineDelayExceeded`; nunca se descarta | D25, RF-MAR-006 CA2, RN-008 | I | BLK-F1-013 |
| TST-058 | Cero pérdidas ante caos en el dispositivo | Dados 100 marcajes en cola · cuando se mata la app a mitad del envío, se corta la red, se reinicia el teléfono y se agota la batería (simulado) · entonces la conciliación generador–servidor da 0 perdidos y 0 duplicados, y 100 pendientes se envían en ≤ 60 s en 3G | RNF-008, RF-MAR-007 CA2 | M, D | BLK-F1-014 |
| TST-059 | Cola cifrada | Dado un dispositivo de prueba con acceso root · cuando se extrae el almacenamiento de la app · entonces no hay tokens, sobres ni selfies en claro; si SQLCipher no está compilado (`cipher_version` vacío) la app se niega a operar offline y lo reporta | SEC-039, 05 §6.3 | D | BLK-F0-002 · BLK-F1-014 |
| TST-060 | Versiones anteriores de la app | Dados payloads dorados de sincronización de las versiones N-1 y N-2 · cuando se envían con su `X-App-Version` mientras el resto de la API responde 426 · entonces se aceptan y se registran | RNF-028 | C | BLK-F1-013 (+ cada release móvil agrega su payload) |

#### Antifraude (PC-1, matriz de 08 §6)

| ID | Caso | Dado / Cuando / Entonces | Traza | Nivel | Bloque |
|---|---|---|---|---|---|
| TST-061 | Ubicación simulada | Dado Android con app de ubicación simulada · cuando marca dentro de la geocerca · entonces `MockLocationDetected` (High) → `UnderReview`; heurísticas de servidor: precisión 0 o constante y coordenadas idénticas repetidas generan señal | SEC-016, F04/F05, RF-VER-003 CA2 | U, I, M | BLK-F1-010 · BLK-F1-018 |
| TST-062 | QR caducado, reutilizado o falso | Dado un kiosco con QR de 30 s · cuando se usa una foto del QR de hace 5 min → `QrTokenExpired`; el mismo código por dos trabajadores a > 1 km → `QrTokenReplayed`; un QR con MAC falso → `Reject`; tras desactivar el kiosco, sus QR son inválidos de inmediato | RF-VER-004 CA1–CA3, RF-ADM-016 CA3, SEC-017, F10 | U, I | BLK-F1-024 |
| TST-063 | Kiosco no emparejado o suplantado | Dado un código de emparejamiento · cuando se usa vencido (> 10 min) o por segunda vez → rechazado; un token de kiosco firmado con otra llave (`private_key_jwt`) → 401; un kiosco revocado que envía marcajes → 401 y alerta | SEC-018, F11 | I | BLK-F1-024 |
| TST-064 | Web+IP | Dado un rango CIDR permitido · cuando llega `X-Forwarded-For` falsificado → se ignora y se usa la IP del proxy confiable; IP fuera de rango → `UnderReview` con `IpNotAllowed`; IP de ASN de nube/VPN → `AnonymizerIp` | SEC-020, RF-VER-009, F12 | I | BLK-F1-007 |
| TST-065 | Dispositivo compartido, viaje imposible e integridad de app | Dados dos trabajadores en el mismo dispositivo en 10 min → ambos con `SharedDevice` y el segundo `UnderReview`; marcajes en CDMX 08:00 y Monterrey 08:30 sin viaje → `ImpossibleTravel`; emulador o app reempaquetada → `DeviceIntegrityFailed` | RF-VER-012 CA1/CA2, SEC-015, SEC-022, F01, F06 | I | BLK-F1-011 · BLK-F1-018 |
| TST-066 | Las señales nunca sancionan | Dado un marcaje `UnderReview` con señal High · cuando se calculan jornada, retardos, faltas y exportación a nómina · entonces cuenta provisionalmente con indicador y no genera falta, descuento ni incidencia por sí solo | PRV-022, RN-030, RN-143 | U, I | BLK-F1-016 · BLK-F1-018 · BLK-F2-010 |

#### Correcciones, convenio y resumen semanal (PC-5)

| ID | Caso | Dado / Cuando / Entonces | Traza | Nivel | Bloque |
|---|---|---|---|---|---|
| TST-067 | Sin aceptación tácita y disputa visible | Dada una corrección propuesta por RH · cuando vence el plazo (incluida una extensión por desconexión) → `NoResponse`, nunca `Accepted`; `EmployerResolved` exige justificación y evidencia, no lo puede ejecutar el jefe ni el trabajador afectado, y aparece como "en disputa" en jornada, reportes, nómina y exportación; la aceptación guarda usuario, hora confiable, dispositivo, IP y hash del contenido; con `reauth_on_accept` se exige reautenticación | D14, RN-161…164, RF-COR-003, RF-COR-005 | I | BLK-F1-019 · BLK-F1-022 · BLK-F1-030 |
| TST-068 | Validaciones de corrección y original intacto | Dada una jornada con `ClockIn` 09:00 · cuando se propone `AddPunch(ClockOut 08:30)` → rechazada por secuencia; una segunda propuesta sobre el mismo marcaje pasa la primera a `Withdrawn`; desde un caso de objeción, una propuesta sobre un marcaje con una corrección abierta de otro caso de la misma semana → `409 CorrectionAlreadyOpen` y la primera no pasa a `Withdrawn`, también antes de que exista el vínculo `Reference`; el puerto de objeción, con una corrección de otro caso sobre el marcaje, rechaza con `CorrectionAlreadyOpen` (resultado guardado) y no la retira, mientras que una del mismo caso o sin caso se reemplaza como siempre (ADR-IMP-014 pasos 6.2 y 7.7 (c), `PA-028-46`); una `AddPunch(ClockOut)` desde un caso para una jornada en la que otro caso ya tiene abierta una `AddPunch(ClockOut)` → `409 CorrectionAlreadyOpen` y la primera sigue abierta; dos `AddPunch(ClockOut)` concurrentes de dos casos para la misma jornada → una se crea y la otra `409`, y dos abiertas por cambio de jornada efectiva (RN-005) → la primera aceptación aplica, la segunda `409 CorrectionAlreadyOpen` sin aplicar (al aplicar solo bloquea una aplicada y vigente, nunca una abierta); frente a una `AddPunch(ClockOut)` del caso 1 aplicada y vigente a las 14:00 (marcaje P), cada escenario tiene una sola salida y su separador decisivo (criterio de tres salidas, ADR-IMP-014 paso 6.2, revisión `5028949023`; resolución del dueño de `PA-028-49`): (i) duplicado, sin ningún `ClockIn` entre P y las 19:00 → una `AddPunch(ClockOut)` de las 19:00 de otro caso → `409 CorrectionAlreadyOpen` con el resultado guardado y el mismo `409` al reenviar, nunca `CorrectionInvalidSequence` (la comprobación va antes de la simulación de RN-022) y sin crear una corrección inaplicable; (ii) separador firme, un `ClockIn` vigente a las 15:00 que no está `Invalidated` ni `UnderReview` → se admite, sigue la simulación normal y su aceptación aplica; (iii) el único separador no es firme, un `ClockIn` de las 15:00 `UnderReview` (D18) o una `AddPunch(ClockIn)` de las 15:00 abierta sin aplicar, o un `ClockIn` vigente de las 15:00 con una `InvalidatePunch`, un `ChangeType`, un `ChangeTime` o un `ReassignWorkdayDate` abiertos que lo quitarían del intervalo → se admite marcada para la revisión de RH, no se admite normalmente, aceptarla no la aplica y, tras la confirmación de RH con motivo auditado, aplica; (iv) P invalidado, cambiado de tipo o movido de jornada → la propuesta para la clave original no choca; movido al miércoles → una `AddPunch(ClockOut)` del miércoles de otro caso, sin separador → `409`; (v) orden inverso: con P y una `AddPunch(ClockOut)` de las 19:00 de otro caso ya aplicadas y separadas solo por el `ClockIn` de las 15:00, aceptarla (`/accept`), resolverla (RN-164, `/resolve`) o aprobarla sin cambios (RN-161, `/approvals/{stepId}/approve`) cuando es una `InvalidatePunch`, un `ChangeType`, un `ChangeTime` o un `ReassignWorkdayDate` que lo quitaría → en cada una de las tres vías, no se aplica, no responde `409` y pasa a la revisión explícita de RH, que retira uno de los efectos por la vía de corrección o confirma con motivo auditado (`SUPUESTO`, `PA-028-50` opción (a)); una `AddPunch(ClockOut)` de las 00:30 que pertenece a la jornada del día anterior (RN-005) choca con la de esa jornada y no con la del día de su fecha; una `AddPunch(BreakStart)` o un marcaje real del trabajador en esa jornada no chocan (quinta resolución del dueño del 23-dic-2026, `PA-028-48`); `ReassignWorkdayDate` a d+2 → rechazada; tras cualquier corrección el `Punch` original y su `entryHash` no cambian | RN-160, RN-162, NRM-010, PRV-019 | U, I | BLK-F1-019, BLK-F1-028 |
| TST-069 | Convenio: publicación y evidencia | Dada una plantilla sin la sección "procedimiento de correcciones" · cuando RH intenta publicarla → bloqueada (NRM-015); al aceptar en app se encadena `AgreementAccepted` con hash del documento exacto; la aceptación en papel queda con canal y escaneo; el trabajador descarga lo que aceptó; el marcaje nunca se bloquea por falta de convenio | NRM-014, NRM-015, D15, RN-168, RN-189, PRV-034 | I, E | BLK-F1-020 |
| TST-070 | Resumen semanal | Dada una semana cerrada · cuando pasan `summary_delay_hours` (6 h por defecto) → se emite el resumen con hash ligado a la cabeza de la cadena del trabajador (`ChainHeadsJson` objeto, `{}` sin cadena; un arreglo, un escalar o una cabeza mal formada se rechazan); `Acknowledged` encadenado; `Objected` sobre 2 días crea **un solo caso** para RH con ambos días y **ninguna** corrección automática (D29); sin respuesta en 5 días naturales desde la entrega → `NoResponse` (D37); la respuesta del trabajador y el vencimiento en carrera dejan exactamente una respuesta definitiva; un marcaje tardío de esa semana genera versión 2 y conserva la respuesta a la v1, sin trasladar su aceptación; si la v1 y la v2 se objetan, cada una tiene su caso y el de la v2 se vincula con el de la v1; `NoChangeNeeded` sin explicación → rechazado, y con explicación deja la transición aunque se suprima el texto; una corrección del caso por `POST /timesheet-objection-cases/{caseId}/corrections` con el caso `InProgress` → `PendingEmployee` ligada; con el caso ya `Resolved` o cerrándose en paralelo, de otro tenant o fuera del alcance → rechazada sin ligar nada; el reintento con la misma `Idempotency-Key` devuelve la misma corrección; una jornada efectiva (resuelta según RN-005, incluido un cruce de medianoche) fuera de los días objetados del caso, aunque esté en su semana, → `422 ObjectionDateMismatch` sin crear nada, y una reasignación valida la jornada de origen y el alcance sobre el destino; un marcaje offline tardío que mueve la jornada entre la admisión y la confirmación (o la reconciliación) no impide registrar el vínculo `Origin`, que queda con la `WorkdayDate` admitida, sin `422` ni corrección viva sin `Origin`, y `/resolve` no queda en `409` por ello; en un caso posterior, ese cambio deja `ReferenceReview` (punto 7.5); concurrencia del alta y el cierre (ADR-IMP-014): el cierre que gana la carrera deja el alta en `409` sin corrección, el alta que gana impide cerrar hasta confirmar o reconciliar su operación, una caída después de crear la corrección se reconcilia por el id de la operación y deja una sola corrección y un solo vínculo, el reintento no duplica; un id rechazado sigue rechazado (ADR-IMP-014 paso 6.2): con el puerto que rechaza un alta por `CorrectionAlreadyOpen`, la otra corrección retirada después y `/resolve` que reconcilia el mismo id, TimeTracking devuelve el rechazo guardado, no crea ninguna corrección, la operación queda `Rejected` y no hay corrección viva ligada al caso sin `Origin`; el pedido original y la reconciliación en carrera dejan el mismo estado final, que nunca cambia; dos llamadas simultáneas al puerto con el mismo id dejan un solo resultado; un id rechazado que se reconcilia con otro contenido (otro `RequestSha256`) → `IdempotencyKeyReused`, sin guardar nada ni cambiar el rechazo guardado, y con el mismo contenido devuelve el rechazo; un error transitorio no deja resultado y se puede repetir; `/resolve` con una operación `Pending` más reciente que `Attendance:ObjectionOperationLeaseSeconds` → `409` sin llamar al puerto, y vencido el plazo la reconcilia; y el bloqueo, la operación y la deduplicación de un tenant no afectan ni revelan los de otro; una corrección común a dos casos tiene un solo caso originador, el otro la referencia y consultarla desde los dos no la vuelve a aplicar; referencias automáticas (ADR-IMP-014 punto 7): con la v1 objetada el martes y una corrección del caso 1, objetar la v2 el martes crea un solo vínculo `Reference` en el caso 2 con su procedencia, sin cambiar `ObjectionCaseId` ni llamar al puerto, y la v3 objetada el martes también la referencia; repetir el recorrido (reintento del job, reentrega del evento o reintento de la objeción con la misma `Idempotency-Key`) no duplica el vínculo, no crea ni cambia la corrección y no la vuelve a presentar al trabajador; una corrección de un marcaje de las 00:30 del miércoles que pertenece a la jornada del martes (RN-005) se referencia desde un caso que objetó el martes y no desde uno que objetó solo el miércoles, aunque la fecha del marcaje coincida; una corrección cuya jornada, sin cambiar desde el `Origin`, cae fuera de los días objetados no deja vínculo ni revisión; si cambió y ahora cae fuera de los días objetados, deja `ReferenceReview` (prevalece el cambio de jornada); una jornada que cambió desde el vínculo `Origin` (marcaje tardío o reasignación aplicada), o una reasignación partida entre días objetados y no objetados dejan una revisión `ReferenceReview` para RH y ningún vínculo; con un recálculo pendiente de la jornada de la corrección (una fila en `att.RecalcQueue`), el recorrido y la propagación no insertan vínculo ni revisión para ella, no fijan `ReferenceScanCompletedAtUtc` ni `ReferencePropagatedAtUtc` y `/resolve` responde `409` con el recorrido pendiente; al borrarse la fila, la ejecución siguiente del reintento propio (espera exponencial entre `Attendance:ReferenceScanRetryInitialSeconds` y `Attendance:ReferenceScanRetryMaxSeconds`) deja el vínculo `Reference` (o la revisión duradera o nada, según la jornada resuelta) y el caso se puede cerrar, también con un recálculo sin cambios que no publica `WorkdayRecalculatedV1` y con el evento consumido antes de que `RecalculateWorkdaysJob` borre la fila (cuarta resolución del dueño del 23-dic-2026); `WorkdayRecalculatedV1` solo adelanta la ejecución, y una ejecución que encolan el evento o la conciliación y que espera no se reprograma (una sola cadena por caso); `SweepObjectionCaseReferenceScansJob` encola el job de un caso cuyo job se perdió (recorrido o propagación sin terminar desde hace más de `Attendance:ReferenceScanSweepMinAgeMinutes`) y el caso termina, y un job duplicado no inserta nada más; con el caso de origen ya `Resolved` (su `/resolve` no espera su propia propagación) y una operación `Confirmed` sin `ReferencePropagatedAtUtc` cuya cadena de reintentos se perdió, la conciliación la propaga, fija la columna y `/resolve` del caso posterior pasa de `409` a cerrar (revisión `5026332282`); revisión duradera (`PA-028-46`, misma resolución): `/resolve` de un caso con una `ReferenceReview` sin explicación → rechazado, también con `CorrectionsResolved`; con explicación → `Resolved` con su nota; o el caso sigue `InProgress`, reasignado con `/assign` (escalado), con la revisión, su origen y su motivo intactos; en ningún desenlace la corrección del caso previo pasa a `Withdrawn`, y `POST /timesheet-objection-cases/{caseId}/corrections` sobre el mismo marcaje con esa corrección abierta → `409 CorrectionAlreadyOpen` sin llamar al puerto; la misma admisión decide por pertenencia y no por vínculos (revisión `5026207719`): con el vínculo todavía sin escribir (recorrido sin despachar o en espera de un recálculo), con una operación `Pending` del caso previo sobre ese marcaje y con una `Confirmed` sin propagar → `409 CorrectionAlreadyOpen`, el puerto no se llama y nada pasa a `Withdrawn`; desde el caso de la versión reemplazada sobre un marcaje con una corrección abierta del caso nuevo → `409`; dos admisiones simultáneas desde los dos casos sobre el mismo marcaje → una sola operación y el otro `409` (bloqueo de la semana); una admisión y un `/resolve` o `/assign` simultáneos del mismo caso o de otro caso de la semana toman el bloqueo de semana y después el del caso, en ese orden, y nunca se bloquean mutuamente (revisión `5027516003`); intercalado (revisión `5026246595`): una operación del caso previo sobre el marcaje se crea, se confirma y se propaga entre la lectura de las correcciones de la admisión y su toma del bloqueo → el puerto rechaza con `CorrectionAlreadyOpen`, la operación queda `Rejected` con ese código, el reenvío de la misma `Idempotency-Key` devuelve el mismo `409` y la corrección del caso previo no pasa a `Withdrawn`; adiciones (quinta resolución del dueño del 23-dic-2026, `PA-028-48`): con una `AddPunch(ClockOut)` abierta del caso 1 para el martes, o una operación del caso 1 `Pending` o `Confirmed` sin propagar con esa misma jornada y ese tipo, `POST /timesheet-objection-cases/{caseId}/corrections` del caso 2 con otra `AddPunch(ClockOut)` del martes → `409 CorrectionAlreadyOpen` sin llamar al puerto; si la operación del caso 1 aparece entre la lectura y el bloqueo, el puerto la rechaza con `CorrectionAlreadyOpen` (resultado guardado), frente a una `AddPunch(ClockOut)` del caso 1 aplicada y vigente a las 14:00 (marcaje P), cada escenario tiene una sola salida y su separador decisivo (criterio de tres salidas, ADR-IMP-014 paso 6.2, revisión `5028949023`; resolución del dueño de `PA-028-49`): (i) duplicado, sin ningún `ClockIn` entre P y las 19:00 → una `AddPunch(ClockOut)` de las 19:00 del caso 2 → `409 CorrectionAlreadyOpen` con el resultado guardado y el mismo `409` al reenviar, nunca `CorrectionInvalidSequence` (la comprobación va antes de la simulación de RN-022) y sin crear una corrección inaplicable; (ii) separador firme, un `ClockIn` vigente a las 15:00 que no está `Invalidated` ni `UnderReview` → se admite, sigue la simulación normal y su aceptación aplica; (iii) el único separador no es firme, un `ClockIn` de las 15:00 `UnderReview` (D18) o una `AddPunch(ClockIn)` de las 15:00 abierta sin aplicar, o un `ClockIn` vigente de las 15:00 con una `InvalidatePunch`, un `ChangeType`, un `ChangeTime` o un `ReassignWorkdayDate` abiertos que lo quitarían del intervalo → se admite marcada para la revisión de RH, no se admite normalmente, aceptarla no la aplica y, tras la confirmación de RH con motivo auditado, aplica; (iv) P invalidado, cambiado de tipo o movido de jornada → la propuesta para la clave original no choca; movido al miércoles → una `AddPunch(ClockOut)` del miércoles del caso 2, sin separador → `409`; (v) orden inverso: con P y una `AddPunch(ClockOut)` de las 19:00 de otro caso ya aplicadas y separadas solo por el `ClockIn` de las 15:00, aceptarla (`/accept`), resolverla (RN-164, `/resolve`) o aprobarla sin cambios (RN-161, `/approvals/{stepId}/approve`) cuando es una `InvalidatePunch`, un `ChangeType`, un `ChangeTime` o un `ReassignWorkdayDate` que lo quitaría → en cada una de las tres vías, no se aplica, no responde `409` y pasa a la revisión explícita de RH, que retira uno de los efectos por la vía de corrección o confirma con motivo auditado (`SUPUESTO`, `PA-028-50` opción (a)); la corrección del caso 1 conserva sin cambios su `WorkdayDate` y su `ProposedPunchType` originales (auditoría); dos abiertas por cambio de jornada efectiva (RN-005) → la primera aceptación aplica y la segunda, ya sin separador frente a la aplicada → `409 CorrectionAlreadyOpen` sin aplicar, igual con la resolución de RN-164, y ninguna de las dos bloquea a la otra mientras ambas siguen abiertas; dos aceptaciones concurrentes de duplicados → la primera aplica, la segunda → `409` sin aplicar; una propuesta marcada en (iii) cuyo separador se invalida antes de aceptarla → al aplicar es duplicado → `409`; ninguna de estas comprobaciones crea, cambia ni descarta un marcaje, y la captura real del dispositivo no pasa por ellas; una `AddPunch` aplicada de otro trabajador o de otro tenant con la misma jornada y tipo no choca; una `AddPunch(BreakStart)` de esa jornada no choca; el reintento con la misma `Idempotency-Key` devuelve el mismo `409`; acceso ARCO al motivo de una operación (`PA-028-47`, misma resolución): el titular recibe el texto de `OperationReason` de una operación `Rejected` o `Pending` sin corrección; el acceso de otro titular o de otro tenant no lo ve (denegación cruzada); un texto con una restricción justificada por datos de terceros sale como `textWithheld` con su motivo auditado; la supresión por retención respeta `IsHeld()`; un caso previo, una corrección o un trabajador de otro tenant con los mismos ids o fechas nunca se vinculan, no dejan revisión ni se revelan, y un trabajador distinto no se vincula; `/resolve` del caso nuevo → `409` mientras su recorrido no termina (`ReferenceScanCompletedAtUtc` nulo), y el fin del recorrido no escribe `att.AttendanceEvent`; propagación (ADR-IMP-014 punto 7.8, tercera resolución del dueño del 22-dic-2026, `PA-028-41`): con el alta del caso 1 `Pending` o `Uncertain` cuando el caso 2 (v2, que objetó el mismo martes) termina su recorrido, `/resolve` del caso 2 → `409` mientras esa alta siga `Pending` o `Uncertain` o confirmada sin propagar, y al confirmarla la reconciliación el caso 2 recibe un solo vínculo `Reference` con `Provenance = AutoOnOriginConfirmed` y después se puede cerrar; con el caso 1 de la versión reemplazada todavía `InProgress`, una corrección que RH agrega para el martes después del recorrido del caso 2 se referencia en el caso 2, sin otra corrección ni cambio de `ObjectionCaseId`; una propagación repetida no duplica el vínculo; un caso posterior que ya está `Resolved` no recibe la referencia; la propagación con una jornada ambigua deja `ReferenceReview` y ninguna referencia; un caso abierto antes de desplegar la parte 28f-2 (su `TimesheetObjectionCaseOpenedV1` se despachó sin consumidor) responde `409` en `/resolve` hasta que `BackfillObjectionCaseReferenceScansJob` lo recorre con el contexto de su tenant y fija `ReferenceScanCompletedAtUtc`, y después se puede cerrar; repetir el recorrido de recuperación no cambia nada, y nunca toma casos de otro tenant ni casos `Resolved`; con la parte 28f-2 desplegada, el caso de la v2 que se abre sin vínculos `PriorCase` los recibe de `LinkObjectionCaseReferencesJob` (uno por caso de una versión anterior del mismo trabajador y la misma semana, sin duplicarse al repetir el job y nunca con un caso de otro trabajador, otra semana u otro tenant) y la corrección común del caso 1 queda referenciada en el caso 2; `/resolve` reconcilia y espera las altas de los casos previos aunque sus vínculos `PriorCase` todavía no existan; concurrencia: la propagación y `/resolve` del caso posterior en carrera nunca dejan el caso cerrado sin la referencia: `/resolve` responde `409` mientras la propagación no termina, y cuando la comprobación la encuentra terminada la referencia ya está; la propagación y la apertura de un caso de una versión nueva en carrera dejan la referencia en ese caso una sola vez, por la propagación o por su propio recorrido; dos propagaciones a la vez sobre el mismo caso posterior (dos correcciones confirmadas casi juntas, o el mismo mensaje en dos ejecuciones) dejan un vínculo por corrección y ninguno duplicado; reentrega: `TimesheetObjectionCaseOpenedV1` y `TimesheetObjectionCaseOriginConfirmedV1` entregados dos veces, y el recorrido de recuperación ejecutado dos veces o en paralelo con el recorrido normal de un caso, dejan los mismos vínculos `PriorCase`, `Reference` y `ReferenceReview` y `ReferenceScanCompletedAtUtc` fijado una sola vez (una vez fijado, el *trigger* de columnas de una sola escritura de 28f-2 rechaza ponerlo en nulo o en otra hora), sin crear ni cambiar ninguna corrección ni escribir ningún `att.AttendanceEvent` del recorrido; `POST /corrections` con `objectionCaseId` → `400`; exentos no reciben resumen | D21, D29, RN-169, RN-188, NRM-016 | I | BLK-F1-028 |

#### Privacidad (PC-7)

| ID | Caso | Dado / Cuando / Entonces | Traza | Nivel | Bloque |
|---|---|---|---|---|---|
| TST-071 | Retención de coordenadas y selfies | Dado un marcaje de hace 91 días con coordenadas y selfie, sin disputa ni legal hold · cuando corre `RetentionJob` · entonces la fila de coordenadas se borra y **la sal se destruye** (D34), la selfie se borra (D27: 90 días), el resultado de geocerca, la distancia redondeada a 100 m, el centro y la cadena se conservan y `jornada-verify` sigue verificando; una selfie ligada a una disputa abierta no se borra; el reporte del job cuenta lo depurado | PRV-015, PRV-023, D27, D34 | I | BLK-F2-001 |
| TST-072 | Supresión y disociación con cadena intacta | Dado un extrabajador cuyo plazo venció (o una cancelación ARCO procedente) · cuando se ejecuta · entonces nombre, CURP, correo, teléfono, notas, IP y blobs se suprimen o disocian; una búsqueda del ID y de los valores en SQL, Blob, índices y cachés no encuentra coincidencias fuera de respaldos; la cadena seudónima verifica | PRV-026, RF-ADM-018 CA2, 05 §5.8 | I | BLK-F2-001 · BLK-F3-006 |
| TST-073 | Retención por litigio (D28) | Dado un legal hold sobre un trabajador · cuando llega su fecha de depuración y corre el job · entonces nada de esa persona se borra, el reporte lo indica y el levantamiento del hold queda en bitácora | D28, PRV-025, RF-AUT-008 CA1 | I | BLK-F1-033 (mínimo, antes del piloto) · BLK-F2-001 (regresión con `RetentionJob`) |
| TST-074 | ARCO | Dada una solicitud registrada el día 0 · cuando llega el día 15 sin respuesta → alerta; el día 20 → vencida en el tablero; una cancelación de marcajes se propone "improcedente (art. 25, obligación legal)" y la de selfies vencidas "procedente" | PRV-018, PRV-020 | I | BLK-F3-006 |
| TST-075 | Notificaciones sin datos personales (D26) | Dadas todas las plantillas · cuando corre la prueba de contrato · entonces ninguna plantilla de push **ni de correo** usa variables `Personal`/`Sensitive` (D22, D26); en `staging`, la inspección del payload enviado a FCM/APNs y ACS no contiene nombres, horas exactas, motivos ni coordenadas | D22, D26, PRV-029, ADR-013 | C, S | BLK-F1-021 · BLK-F2-007 |
| TST-076 | Logs y telemetría sin datos personales | Dado el procesamiento de un marcaje con coordenadas, selfie, CURP y token · cuando se revisan logs, trazas y métricas · entonces no aparecen lat/lon, tokens, CURP, correos, IP ni imágenes; los IDs aparecen seudonimizados | SEC-047, PRV-002, RNF-022 | I | BLK-F0-003 (+ todo bloque) |
| TST-077 | Permisos declarados de la app | Dado el binario de release (Android e iOS) · cuando se analizan `AndroidManifest.xml` e `Info.plist` · entonces no existen `ACCESS_BACKGROUND_LOCATION`, `NSLocationAlways…`, `UIBackgroundModes=location` ni micrófono | PRV-014, NRM-051, RF-VER-001 CA1 | C | BLK-F0-011 · BLK-F1-012 · BLK-F1-025 |

#### Zonas horarias, parámetros legales y exportación (PC-6, PC-8)

| ID | Caso | Dado / Cuando / Entonces | Traza | Nivel | Bloque |
|---|---|---|---|---|---|
| TST-078 | Todas las zonas mexicanas | Dada una tabla parametrizada con `America/Mexico_City`, `Cancun`, `Merida`, `Monterrey`, `Matamoros`, `Chihuahua`, `Ciudad_Juarez`, `Ojinaga`, `Hermosillo`, `Mazatlan`, `Bahia_Banderas`, `Tijuana` (todas las zonas de México en la tzdb vigente; 02 §4.3) · cuando se calculan jornadas que cruzan medianoche, días de cambio de horario fronterizo, horas inexistentes o ambiguas y un viajero Tijuana → CDMX · entonces la duración no depende de la zona (propiedad), la fecha de jornada es la de RN-004 y la exportación usa ISO 8601 con desplazamiento + nombre IANA (RN-001) | RNF-010, RN-001…005, RN-149, Z1–Z8 | U, P | BLK-F1-004 · BLK-F1-016 · BLK-F2-006 |
| TST-079 | Parámetros legales por año | Dadas jornadas del 31-dic-2026 y del 4-ene-2027 · cuando se evalúan · entonces usan 48 h y 46 h; topes de extra dobles por año según 01 §5; un parámetro futuro no altera periodos cerrados; un cambio sin segunda aprobación no entra en vigor; un tenant no puede empeorar un mínimo (`M`) ni tocar un fijo (`F`); un parámetro con vigencia futura entra en vigor ≤ 1 h después de su fecha sin despliegue | NRM-018, RN-221, RN-222, RF-PLT-008 CA2, RNF-027 | U, I | BLK-F1-001 · BLK-F2-011 |
| TST-080 | Exportación para la autoridad reproducible y completa | Dado el centro Monterrey, enero–junio de 2027, con bajas y una transferencia entre razones sociales · cuando se generan dos exportaciones con el mismo corte de `seq` · entonces el contenido canónico es idéntico (solo cambian metadatos de generación); incluye a los dados de baja y cada periodo bajo su patrón; inicio y fin en ISO 8601 con desplazamiento; sin coordenadas ni selfies por defecto; sin motivo no se genera; con la plantilla ficticia "STPS-prueba" publicada se genera sin desplegar | NRM-057, RF-AUT-001 CA1, RF-AUT-002, RF-AUT-005, RF-AUT-006 CA1, RF-ADM-015 CA2, PRV-035 | I | BLK-F1-002 · BLK-F1-029 · BLK-F1-030 |

#### Decisiones D33–D41 y ADR-020 (revisión ola 3)

| ID | Caso | Dado / Cuando / Entonces | Traza | Nivel | Bloque |
|---|---|---|---|---|---|
| TST-081 | Agregación mínima para dirección (D40) | Dado un usuario `ExecutiveViewer` y un centro con un área de 4 personas y una incapacidad de 7 personas · cuando consulta el tablero de periodo, `/reports/REP-008` y `/metrics/MET-007/series` · entonces nunca recibe `employeeId` ni nombres; la celda de 4 personas sale "< 5", la de incapacidad sale "< 10" (umbral de salud) y se aplica la supresión complementaria; `groupBy=employee` → 403; sin MFA no entra | D40, 04 §8.3, SEC-024, SEC-029 | I, C | BLK-F0-007 · BLK-F3-003 |
| TST-082 | Evidencia que nunca llega (D35) | Dado un marcaje offline con `selfieSha256` y regla que exige selfie · cuando pasan la ventana offline + 7 días sin `PUT …/selfie` · entonces `EvidenceWatchdogJob` agrega `EvidenceNotReceived` (`Medium`), encadena `PunchSignalAdded` y el marcaje queda `UnderReview`; si la foto llega antes, no hay señal; `SignalCode` fuera del catálogo de 06 §3.6.1 → violación de CK | D35, RF-VER-008, RN-143, SEC-021 | I | BLK-F1-018 · BLK-F1-023 |
| TST-083 | Coordenadas a 90 días con distancia a 100 m (D34) | Dado un marcaje `Outside` a 263 m del borde · cuando se registra → `Punch.GeofenceDistanceM = 300` y la cadena lleva `distanceM: 300`; `PunchLocation.DistanceToGeofenceM = 260`; cuando corre `RetentionJob` el día 91 sin disputa → se borra `PunchLocation` y se conservan resultado, centro, 300 m y municipio; con disputa abierta o legal hold → no se borra | D34, D28, PRV-015, 06 `ENT-Punch`, `ENT-PunchLocation` | U, I | BLK-F1-010 · BLK-F2-001 |
| TST-084 | Calendario del resumen semanal (D37) | Dada una semana que cierra el domingo 23:59 en `America/Tijuana` y otra en `America/Cancun` · cuando corre `IssueTimesheetsJob` · entonces cada resumen se genera a `summary_delay_hours` del cierre (6 h por defecto) y ≤ 24 h después del cierre en la zona del trabajador, y la prueba registra si se generó dentro de esa ventana; un resumen que el job no generó a tiempo se genera igual al correr y cuenta fuera de la ventana; `responseDueAt` = entrega + 5 días naturales, contado desde la entrega y no desde la generación; una objeción tras el plazo → `422`; una objeción en plazo crea un solo `TimesheetObjectionCase`; migración de `summary_delay_hours` de 24 h a 6 h (RN-169): un tenant nuevo recibe 6 h, un 24 h sembrado sin modificar pasa a 6 h desde su vigencia sin alterar los resúmenes emitidos, una configuración explícita de 24 h se conserva y aparece en el listado de excepciones, y repetir la migración no cambia nada; herencia del catálogo sin fila (segunda resolución del 22-dic-2026, 06 §9.3): un tenant sin fila vigente ni excepción aplicable en `org.PolicyValue` genera a 6 h del cierre las semanas que cierran desde la vigencia del cambio y a 24 h las anteriores, sin que se inserte ninguna fila; una excepción de otro nivel (centro o trabajador) se respeta; una fila de 24 h sin autor ni motivo y sin la evidencia del aprovisionamiento se conserva y se reporta como de origen incierto; la semilla de 24 h demostrablemente intacta se cierra en la vigencia del cambio sin tocar su valor ni su `ValidFrom`, y desde ahí hereda las 6 h; una semilla intacta con `ValidFrom` igual o posterior a la vigencia se conserva sin cambios y se reporta como «semilla posterior a la vigencia»; una semilla editada y regresada a 24 h se conserva; ninguna versión histórica se borra ni se reescribe y un valor mayor a 24 h se rechaza (D37) | D37, D29, RN-169, RF-COR-009 | I | BLK-F1-028 |
| TST-085 | Equipos múltiples y un jefe directo (D38) | Dado un trabajador en los equipos A y B · cuando se asigna un segundo jefe con vigencia traslapada → rechazado (`UQ` filtrado y validación de dominio); un cambio de jefe cierra la asignación anterior y conserva el historial; el reporte por equipo lo cuenta en A y en B, y el total de A+B no lo duplica (puente de 04 §2.5); la bandeja de aprobación usa solo el jefe vigente | D38, RF-ADM-005, RF-ADM-009, RN-205 | I | BLK-F1-002 · BLK-F3-003 |
| TST-086 | Enlace de descarga ≤ 24 h (D39) | Dada una exportación completada · cuando se pide un enlace → `expiresAt` ≤ 24 h; a las 24 h + 1 s la descarga responde `410 DownloadLinkExpired`; se regenera y descarga mientras el archivo exista; tras 7 días `/download-links` → `409 ExportFileExpired`; el token no sirve sin sesión ni para otro usuario; cada emisión y descarga queda en bitácora | D39, SEC-054, PRV-035, RF-AUT-005 | I | BLK-F1-029 |
| TST-087 | Dos métricas de ausentismo (D41) | Dado el ejemplo de referencia de 04 §3.0 con faltas injustificadas, permisos justificados e incapacidades · cuando se calcula MET-007 · entonces el tablero muestra ausentismo **total** (UNJ + PND + ILL + WRK + JUS) y **no justificado** (UNJ + PND) con el mismo denominador, y ambos cuadran con la identidad de MET-004 | D41, MET-007, 04 S-02 | U | BLK-F3-003 |
| TST-088 | Menores sin fecha de nacimiento (D36) | Dado un alta con fecha de nacimiento en el CSV de importación · cuando se procesa · entonces solo se guardan `Age16Date` y `MajorityDate` (la fecha no aparece en BD, logs ni `ImportJobRow`); las reglas de menores (RN-051) se evalúan con esas fechas antes y después de cumplir 16 y 18 | D36, RN-051, PRV-002 | U, I | BLK-F1-002 · BLK-F1-009 |
| TST-089 | Fronteras del puerto de aprobaciones (ADR-020) | Dado el grafo de referencias del repositorio · cuando corre `Jornada.ArchitectureTests` · entonces no hay ciclos entre contratos; `TimeTracking`, `Attendance` y `Scheduling` solo usan `Requests.Contracts.Approvals`; `Requests` no referencia `TimeTracking.Contracts` ni `Attendance.Contracts`; la referencia `Requests → Scheduling.Contracts` está en `ContractWhitelist` sin ciclos y, desde el motor de aprobaciones, solo usa el contrato acotado del calendario del aprobador, nunca datos del sujeto (resolución del dueño del 19-dic-2026, PA-F2-004-4); cada `subjectType` de `ApprovalStep` tiene `IApprovalSubjectProvider`; una corrección pedida por el trabajador llega a la bandeja vía `OpenApprovalV1` y su decisión vuelve con `ApprovalDecidedV1` | ADR-020, RF-INC-012, RF-COR-002 | C, I | BLK-F0-003 · BLK-F2-004 |
| TST-090 | Aceptación por RF (CA ejecutables) | Dado cada RF MVP de esta lista, que no tiene un caso específico arriba · cuando el bloque que lo implementa (10 §3.7) hace merge · entonces cada `CA#` del RF existe como prueba automatizada (integración o E2E) nombrada `RF_XXX_NNN_CAn_…` (10 §4.2, sección 8), y `tools/check_rf_tests.py` en CI falla si un RF MVP con bloque terminado no tiene al menos una prueba por CA. RF-ADM-007 CA2 (BLK-F1-009) incluye, además, las pruebas de los conflictos de claves de una importación (06 ENT-ImportJob, Turno liberado y conflicto de claves; decisión del dueño del 19-dic-2026): dos solicitudes `commit` concurrentes, también con el mismo instante de reloj (la precedencia sigue el orden de admisión); un conflicto aún presente tras reanudar; la desaparición del conflicto; un cambio de datos entre la validación y la confirmación; claves iguales en tenants distintos, y una caída durante la aplicación. Y las del orden de admisión (decisión del dueño del 22-dic-2026, que sustituye el orden por `CommitRequestedAtUtc` + `Id`; 06 ENT-ImportJob, Transiciones y Contador de admisión): reloj idéntico o en retroceso (`CommitRequestedAtUtc` sin incremento artificial; `AdmissionSequence` creciente); orden inverso de llegada y de toma del bloqueo; *rollback* de la admisión; intento rechazado o repetido, que no adelanta ni relega el job; reanudación, que conserva la secuencia; purga del último job del tenant, y concurrencia entre tenants. Y las del turno de las confirmaciones (resolución del dueño del 22-dic-2026, opción A; 06 ENT-ImportJob, Turno por tenant, Orden de toma): dos instancias con relojes invertidos o iguales (toma primero la confirmación nunca tomada de menor `AdmissionSequence`, no la de menor `QueuedAtUtc`); la misma clave en las dos confirmaciones; toma concurrente (la selección y la toma son atómicas bajo el bloqueo por tenant); reanudación intercalada (conserva su secuencia y vuelve con su turno propio, sin recuperar prioridad por antigüedad), y aislamiento por tenant; en todos, el desfase de relojes por sí solo no genera `KeyConflict` ni una reanudación manual | RF-ADM-001…004, 006…008, 011…012, 014, 017; RF-AUS-003…004, 008; RF-COR-006; RF-HEX-005; RF-INC-001, 011; RF-INT-003; RF-MAR-011…014, 016; RF-MOD-001…002, 005…006; RF-NOT-001…005, 008; RF-PLT-001…007; RF-REP-014; RF-TUR-001, 003…004; RF-VAC-006, 008, 010…012; RF-VER-010, 014 | I, E | El bloque de 10 §3.7 que implementa cada RF |
| TST-091 | Métricas y reportes contra datos dorados | Dado el conjunto dorado de §3.3 (centro León, marzo 2027, y casos borde G1–G10 de 04 §3.0) · cuando se recalculan los hechos y se consultan las métricas y los reportes · entonces cada `MET-###` (met/v1) coincide con el valor esperado, incluidos `n_prov` y `n_disp`; los reportes en pantalla y sus exportaciones CSV/XLSX/PDF muestran los mismos totales; un periodo cerrado en modo "como se cerró" da siempre el mismo resultado (snapshot); el alcance por rol se aplica en servidor | RF-REP-001, 003…008, 010…012; MET-001…057; REP-001…033; 04 §2.8 | U, I | BLK-F1-028 (MET-046) · BLK-F1-032 · BLK-F3-003 · BLK-F3-004 |
| TST-092 | Prolongación por siniestro (art. 65) | Dada una ventana `EmergencyExtension` declarada por RH con motivo para un centro · cuando un trabajador excede su jornada dentro de la ventana · entonces esos minutos se clasifican como prolongación por siniestro (`EmergencyMinutes`), **no** consumen el tope semanal de dobles ni generan exceso ilegal, se pagan con `emergency_extension_pay_multiplier` y se exportan con su tipo; sin motivo la ventana no se crea; fuera de la ventana el excedente vuelve a ser extra ordinaria | NRM-031, RN-089, RF-HEX-001 | U, I | BLK-F2-011 |
| TST-093 | Aceptación de requisitos de seguridad y privacidad del MVP | Dado cada requisito SEC/PRV MVP de esta lista sin caso específico arriba · cuando el bloque que lo implementa hace merge (o antes del gate de su fase si es de proceso o infraestructura) · entonces su criterio D/C/E de 08 existe como prueba automatizada (integración, contrato, IaC con PSRule, análisis estático) nombrada `SEC_###_…`/`PRV_###_…`, o como evidencia fechada en `docs/security/evidence/` (modelo de amenazas, PIM/JIT, proceso de personal, runbooks, inventario de subencargados); `tools/check_sec_tests.py` falla el gate si falta alguno | PRV-001, 003…007, 009, 016…017, 021, 024, 027…028, 030…033, 036…037; SEC-001, 004, 011, 023, 026…027, 030…032, 034…038, 041, 043…046, 052…053, 055, 058…059 | C, I, S | Bloque de 10 que implementa cada requisito; gate de fase (10 §5.3) |
| TST-094 | Conflicto de `ClientPunchId` entre trabajadores (auditoría A-02) | Dado un marcaje aceptado del trabajador A con `clientPunchId` X · cuando el trabajador B (mismo tenant, otro dispositivo) envía un marcaje con el mismo X, en línea y en lote · entonces la respuesta es `409 ClientPunchIdConflict` (en lote `Rejected`/`ClientPunchIdConflict`), **no contiene folio, hora, centro ni ningún otro dato del marcaje de A**, no se crea marcaje, se registra `RejectedSubmission` y la cadena de A no cambia | RN-023, RF-MAR-005, SEC-013 | I, C | BLK-F1-006 · BLK-F1-013 |
| TST-095 | Reintento legítimo vs. contenido alterado (auditoría A-02) | Dado un marcaje aceptado con `clientPunchId` X · cuando el mismo trabajador y dispositivo reenvía X con el **mismo** sobre · entonces `Duplicate` con el original (mismo folio); cuando reenvía X con **otro** contenido (hora, tipo o evidencia distintos → otro `EnvelopeSha256`) · entonces `ClientPunchIdConflict` sin datos del original y sin modificar el marcaje existente | RN-023, RF-MAR-005, SEC-013 | I, C | BLK-F1-006 · BLK-F1-013 |
| TST-096 | Límite probatorio del tiempo offline (auditorías A-05, V2-04, V3-02, V3-03 y V3-04) | Casos, todos con lote offline firmado: **(a) ancla válida y contador manipulado** pero coherente (declara 3 h después del ancla) → `timeEvidenceStatus = AnchoredEstimate`, `isEstimated = true`, `timeBound.notBefore` = ancla, `notAfter` = recepción; la hora se presenta como "estimada" y nunca como certificada; **(b–d) sin ancla utilizable** (token ausente, inválido o de otro dispositivo; reinicio con token válido; ancla vencida): resultados exactos de la tabla de decisión de RN-007 (cubiertos fila por fila en TST-056), con `TimeBoundWidthSeconds` nulo y señal de riesgo; **(e) bloque reclamado (D50, auditoría V3-03):** con una hora estimada posterior a la recepción, `TrustedTimestamp` se acota pero `ClaimedTimeJcs` no cambia; `ClaimedTimeJcsSha256` coincide con el SHA-256 del JCS del bloque `time` calculado **de forma independiente** por la prueba y por `jornada-verify`; vectores con el mismo bloque enviado con distinto espacio en blanco, orden de propiedades y escapes Unicode (`\u00e1` vs `á`) producen el mismo JCS y el mismo hash, y un cambio de un solo valor produce otro; **(f) reinstalación** de la app con cola de la instalación anterior → `Rejected` (`UnknownDevice`/`EmployeeDeviceMismatch`) o `PunchAttempt` según 07 §4, nunca aceptación silenciosa; **(g) atestación fallida** → veredicto exportado y señal; **(h) contrato JSON:** las respuestas de lote y de `GET /punches/{id}` validan contra el esquema OpenAPI (`TimeBound.notBefore` admite `null`; `isEstimated` es `true` si y solo si el estado no es `ServerObserved`), y `datos/marcajes.csv` de REP-028 lleva estado, ventana (con `no_antes_de` vacío en b–d), valor reclamado y la nota de `LEEME.txt` | RN-007, RN-008, SEC-014, SEC-015, NRM-004, REP-028 | U, I, C, P | BLK-F1-013 · BLK-F1-030 |
| TST-097 | Mapas sin terceros (auditoría A-09, ADR-022) | Dado el editor de geocercas y el mapa de marcajes en la web · cuando se navega, se hace zoom y se revisa un marcaje con ubicación · entonces todas las solicitudes de red del mapa (teselas PMTiles, estilo, fuentes, *sprites*) van al origen propio; ninguna sale a un dominio externo (Playwright intercepta y falla ante cualquier host ajeno), la CSP lo impide y la atribución ODbL es visible | D45, PRV-030, RF-REP-014, UX-092 | E | BLK-F1-010 · BLK-F3-005 |
| TST-098 | Procedimiento ARCO manual de los cuatro derechos antes del piloto (auditorías A-03 y V2-02) | Dado el aviso publicado, un tenant de `staging` y un trabajador ficticio con marcajes, selfies, coordenadas, un dispositivo y una ausencia · cuando solicita por el canal publicado: **(a) acceso** → recibe extracto JSON + PDF de todos los almacenes de 08 §4.10 (incluye qué guarda la app); **(b) rectificación** de un marcaje → se crea una propuesta de corrección que el trabajador acepta y el original no cambia; **(c) cancelación procedente** de selfies y coordenadas sin disputa → se suprimen (Blob y SQL), quedan `PurgeLogEntry` con hashes y la cadena verifica intacta; **(d) cancelación improcedente** de marcajes de un trabajador activo → respuesta fundada (LFT art. 804; obligación legal) y bloqueo registrado; con legal hold activo, `IsHeld()` impide incluso suprimir las selfies; **(e) oposición procedente** a la geolocalización o a la selfie → se asigna método alternativo sin justificar; **(f) oposición improcedente** al registro de jornada → respuesta fundada; · entonces cada caso queda en `ArcoRequest` con verificación de identidad, temporizadores de 20 y 15 días hábiles, resolución firmada por el responsable, salida del comando `jornada-admin arco` con su hash y `AuditEntry`; una solicitud que llega a Jornada se reenvía al responsable en ≤ 3 días hábiles; la evidencia fechada queda en `docs/privacy/evidence/` | PRV-018…021, PRV-026, D27, D28, D34 | I, S | BLK-F1-033 |
| TST-099 | Asistencia con marcaje huérfano (auditoría A-07) | Dado un día programado con **solo un `ClockOut`** (sin `ClockIn`) · cuando se calculan los hechos · entonces el día entra a `ATT` y a `ORPH` (cuenta en MET-004 y en MET-059) pero **no** a `TRAB` (no cuenta en MET-058); cuando una corrección aceptada agrega el `ClockIn`, pasa a `TRAB` y sale de `ORPH`; cuando una corrección aceptada anula el `ClockOut`, sale de `ATT`; la identidad de control de MET-004 se mantiene en los tres casos; además, invariantes de conjuntos tras cada corrección (auditoría V2-05): `ORPH ⊆ ATT`, `ORPH ∩ TRAB = ∅`, el desglose de MET-059 suma exactamente el contador actual (abiertos + cerrados sin resolver), `HuérfanosResueltos` no se suma al contador, y MET-004, MET-058 y MET-059 usan el mismo filtro `CERR` en la vista comparativa | RN-022, RN-030, MET-004, MET-058, MET-059 | U, I | BLK-F1-032 · BLK-F3-003 |
| TST-100 | Copia de custodia: recuperación probatoria y destinos (auditorías A-06, V2-01, V2-06 y V3-06) | **(a) Envío:** dado un tenant de staging con destino S3 compatible de prueba y la llave pública del cliente · cuando `CustodyExportJob` corre dos veces · entonces cada copia es incremental e idempotente, va cifrada (Jornada no puede descifrarla), el destino confirma el checksum (`Completed`) y el contenido cumple **exactamente** el alcance de 05 §19.5 (sin fotos, coordenadas, adjuntos ni secretos); **(b) Recuperación probatoria:** con la base de staging borrada, la copia se lee y verifica con `jornada-verify` sin discrepancias contra las raíces Merkle ancladas y permite regenerar el paquete REP-028; el reporte de la prueba declara que **no** se restauró el servicio (cuentas, roles, dispositivos, llaves); **(c) Estado y RPO:** tras 3 días de falla → `Failing` y alerta; sin acuse vigente → RPO "completado, no verificado"; con acuse → `Verified`; con renuncia firmada → `Declined` y RPO "sin copia"; **(d) Destinos (SEC-060):** `http://`, redirecciones, un host que resuelve a 10.x/127.x/169.254.169.254/IPv6 ULA (incluido DNS rebinding entre la validación y la conexión) y una credencial con permiso de lectura → `CustodyTargetNotAllowed`, sin conexión al destino y con auditoría; **(e) Instrucción:** configurar o cambiar el destino exige reautenticación + MFA y aceptar el texto versionado; el cambio avisa a todos los `TenantAdmin`, entra en vigor tras 24 h y se puede cancelar en ese plazo; el secreto nunca aparece en respuestas ni en logs; **(f) Descarga programada (`CustomerPull`, D51, auditoría V3-06):** una copia `Ready` sin descargar **no** produce RPO (se reporta "no disponible"); tras descargarla queda `Downloaded` y sigue sin RPO; con acuse cuyo SHA-256 no coincide con el manifiesto → se rechaza; con acuse correcto → `CustomerAcknowledged`, y con acuse de verificación vigente → `Verified` y RPO calculado; sin descarga en 14 días → `Expired`, archivo borrado y alerta; un acuse de verificación de más de 90 días deja el RPO como "no disponible"; **(g)** fallas de checksum en *push* dejan el envío en `Failed` y nunca en `Completed` | D43, D47, D48, SEC-060, NRM-055, NRM-056, RNF-003 | I, S | BLK-F3-013 |
| TST-119 | Procedimientos de retención firmados: pruebas negativas (resolución delegada del dueño del 12-dic-2026 y resoluciones del 17-dic-2026, sobre el dueño del esquema, del 19-dic-2026, sobre el alcance, y del 22-dic-2026, sobre la bitácora, las adscripciones y los certificados, PR #48) | Dados el esquema `retention` de `jornada_retention_owner` con sus procedimientos firmados (06 §8), un miembro de `jornada_retention_role` con los permisos reales que le da el despliegue (`db/security` y el DbMigrator, no los de una ayuda de prueba) y los tenants A y B; corre con ese rol real, y en verde, antes de habilitar la ejecución definitiva · cuando: **(a)** el rol intenta `UPDATE` o `DELETE` directos sobre una tabla que no es Suppressible (o sobre cualquiera, cuando se retire la diferencia transitoria de 06 §8), con `Jornada.PurgeMode` o sin ella; **(b)** con el contexto de A, llama a un procedimiento con el `@TenantId` de B o con un alcance que no es el de la operación; **(c)** ejecuta un procedimiento de `retention` sin firma (creado por la identidad de despliegue) o uno modificado después de firmarse (el cambio borra la firma); **(d)** intenta delegar la ejecución (`GRANT EXECUTE` de un procedimiento a otro principal, con o sin `WITH GRANT OPTION`), modificar procedimientos (`CREATE`, `ALTER` o `DROP PROCEDURE` en `retention`, `ADD` o `DROP SIGNATURE`), tomar el esquema o a su dueño (`ALTER AUTHORIZATION`, `EXECUTE AS USER = 'jornada_retention_owner'`), concederse permisos (`GRANT`, `ALTER ROLE … ADD MEMBER`) o alterar la política de RLS o un trigger; **(e)** llama a un procedimiento sin la autorización de la operación (o sin su folio cuando ejecuta una resolución), solo con `Jornada.PurgeMode`; **(f)** un principal de runtime intenta DML sobre una tabla de historia o `ALTER TABLE … SET (SYSTEM_VERSIONING = OFF)`; **(g)** el despliegue no puede volver a firmar un procedimiento que cambió, o el paso de verificación de firmas del DbMigrator (06 §9.1) encuentra un procedimiento de `retention` alterado después de firmarse, uno sin firma, uno firmado con otro certificado, un permiso de más en el usuario de un certificado o en el rol, una delegación (`EXECUTE` concedido a otro principal o `WITH GRANT OPTION`), una concesión residual, un certificado que firma procedimientos con permisos efectivos distintos por objeto u operación, o un procedimiento, certificado o permiso fuera del inventario procedimiento–certificado–permisos de ADR-IMP-015; **(h)** se leen en el catálogo el dueño del esquema, los permisos del rol y los de los usuarios de los certificados; **(i)** sobre `identity.TenantMembership` (sin RLS), el rol la lee directo, llama a su procedimiento sin contexto de tenant o, con el contexto de A, lo llama con el `@TenantId` de B; **(j)** el rol intenta `INSERT` directo en `compl.ArcoCommandRun` o `compl.PurgeLogEntry`, o llama a sus procedimientos firmados con una resolución que no es la autorizada, con una medida ya ejecutada o para otra operación, o la transacción de la operación se revierte; **(k)** sobre la bitácora (`compl.AuditEntry`, `compl.AuditEntryNetwork`, `integ.AuditChainHead`), `SummaryJson` de `compl.RetentionRun` y las adscripciones de `org` que lee `IsHeld()`, el rol intenta `INSERT` directo en `compl.AuditEntry` o `compl.AuditEntryNetwork`, o leer o escribir directo `integ.AuditChainHead`, `compl.RetentionRun` o las tablas de `org`; dos operaciones del mismo tenant escriben la bitácora a la vez, la transacción de la operación se revierte después de escribir la entrada o, con el contexto de A, se llama a sus procedimientos con el `@TenantId` de B · entonces cada intento se rechaza y nada cambia (ninguna fila de B se toca); en (c) el módulo sin firma no alcanza ninguna tabla de negocio ni otro dato privilegiado (error de permiso: la cadena de propiedad está rota); el despliegue de (g) falla con código de salida distinto de cero; (h) muestra que `retention` y sus procedimientos son de `jornada_retention_owner` (sin inicio de sesión, distinto de `dbo`, del dueño de las tablas de negocio y de las identidades de ejecución y despliegue); que el rol tiene solo `EXECUTE` procedimiento por procedimiento, sin `WITH GRANT OPTION`, permisos de esquema, `ALTER`, `CONTROL`, `TAKE OWNERSHIP` ni `IMPERSONATE`, y ningún permiso sobre tablas salvo, mientras dure la diferencia transitoria de 06 §8, `SELECT`, `UPDATE` y `DELETE` sobre las Suppressible (en particular, ninguno sobre `identity.TenantMembership`, `compl.RetentionRun`, `compl.ArcoRequest`, `compl.ArcoResolution`, `compl.ArcoCommandRun`, `compl.LegalHold`, `compl.LegalHoldCategory` ni `compl.PurgeLogEntry`, ningún `INSERT` en `compl.AuditEntry` ni en `compl.AuditEntryNetwork` y ningún permiso sobre `integ.AuditChainHead` ni sobre las tablas de `org`); y que el usuario de cada certificado tiene solo los permisos que requieren sus procedimientos, y nada más; en (i) la lectura directa da error de permiso, el procedimiento falla sin devolver filas sin contexto o con otro tenant y, con el contexto correcto, devuelve solo filas de ese tenant; en (j) el `INSERT` directo da error de permiso, el procedimiento no escribe nada con una resolución que no es la autorizada ni fuera de su operación, una medida ya ejecutada no se repite (idempotencia) y, al revertirse la transacción, no queda ninguna fila; en (k) el acceso directo da error de permiso, las escrituras concurrentes dejan la cadena de `jornada-audit/v1` del tenant sin huecos ni bifurcaciones (números consecutivos, cada entrada enlazada con la anterior y la cabeza en la última), la reversión no deja entrada, red ni avance de la cabeza, y el acceso cruzado falla sin tocar ni devolver filas de B; el legal hold lo prueba TST-073 | SEC-002, SEC-004, SEC-005, 06 §8 | I | BLK-F1-033 (con el primer procedimiento de `retention`) · BLK-F2-001 · cada bloque que agregue o cambie uno |

### 2.4 Suites exigidas por gate de fase

| Gate (10 §5.3) | `TST` que deben estar verdes |
|---|---|
| **F0 → F1** | 046 (tabla de ejemplo), 048, 049, 050 (sobre endpoints de ejemplo), 051, 053, 076, 077 |
| **F1 → Piloto** | Suite F0 + 001 (parcial), 002, 003 (parcial), 017 (parcial), 025 (parte de sincronización), 026, 027, 030, 031 (sin retardo), 032 (parcial), 037, 040, 041…047, 052, 054…065, 066 (sin faltas), 067…070, 075, 078, 079 (parcial), 080, 082, 083 (parte de registro), 084, 085 (parte de jefe), 086, 088, 089 (reglas de arquitectura), 090 (RF de F1), 091 (métricas de F1), 093 (SEC/PRV de F0–F1), 073 (legal hold mínimo), 094, 095, 096, 097 (editor de geocercas), 098, 099 · No funcionales: 101 y 102 a 10× escala piloto, 108, 109, 110 (acotado), 111 (automático), 112 (matriz mínima), 113 (medición inicial), 116, 118 |
| **F2 → F3** | Suite F1 + 001…040 completos salvo 028 y la variante de periodo cerrado de 036 · 066 completo · 071, 072 (por retención), 073, 083 completo, 089 completo, 092 · No funcionales: 115 |
| **F3 → GA** | 001…100 completos · No funcionales 101…105, 107…118 a escala del año 1 (106 en BLK-F4-006) |

### 2.5 Pruebas de máquinas de estado

Las máquinas de 03 §10 se prueban **basadas en modelo**: un generador produce secuencias aleatorias de eventos (con actor y hora confiable) y un modelo de referencia en la prueba predice el estado; se comparan en cada paso.

| Máquina | Propiedades verificadas | Bloque |
|---|---|---|
| `Punch` (RN-180) | Solo transiciones de la tabla; validar no es corrección; invalidar exige corrección aceptada o resuelta; el revisor nunca es el trabajador; cada transición genera evento encadenado | BLK-F1-018, BLK-F1-019 |
| `PunchCorrection` (RN-187) | Ningún camino llega a `Accepted` sin acción del trabajador (o aprobación sin cambios de su propia solicitud); `EmployerResolved` solo desde `Rejected`/`NoResponse` y solo por RH; a lo más una abierta por marcaje | BLK-F1-019 |
| `TimesheetAcknowledgement` (RN-188) | `NoResponse` nunca se convierte en `Acknowledged`; una versión nueva no borra la respuesta a la anterior | BLK-F1-028 |
| `TimeRecordingAgreement` / `AgreementAcceptance` (RN-189) | Versión nueva → `PendingReacceptance` para todos; los registros quedan ligados a la última versión aceptada | BLK-F1-020 |
| Solicitudes (RN-181…186) | Nadie aprueba lo propio (A-1); `Expired` al llegar la hora sin resolución; escalamiento idempotente | BLK-F2-004…011 |
| `PayPeriodClose` (RN-190) | Tras el cierre, el resultado exportado no cambia; los cambios generan ajustes; la reapertura exige rol y motivo | BLK-F3-001 |

---

## 3. Datos de prueba

### 3.1 Generador de datos sintéticos

Herramienta `tools/Jornada.SyntheticData` (consola .NET + librería reutilizable por pruebas y por k6). **Nunca** usa datos reales.

| Aspecto | Definición |
|---|---|
| Perfiles | `pyme` (1 razón social, 2 centros, 85 trabajadores; persona P6) · `mediana-multisitio` (3 razones sociales, 40 centros, 800 trabajadores, turnos rotativos, 15 % campo) · `grupo` (7 razones sociales, 140 centros, 6,500 trabajadores; P7) · `campo` (120 trabajadores, 70 % `Field`, viajes entre zonas) · `planta` (3 turnos 06–14/14–22/22–06, kiosco compartido; desde F2) · `volumen-año3` (1,500 tenants, 300,000 trabajadores; solo entorno `perf`) |
| Entidades | Tenants, razones sociales, centros en todas las zonas IANA de México, geocercas sobre puntos ficticios de zonas públicas (nunca domicilios), áreas, equipos, árbol de jefes, trabajadores, horarios, modalidades, patrones híbridos, viajes, dispositivos con llaves de prueba, kioscos, convenios y sus versiones |
| Identidades | Nombres ficticios (Bogus con locale en español); RFC y CURP sintéticos con formato válido generados desde nombres y fechas ficticios; correos en un dominio reservado de pruebas; teléfonos en un rango no asignable. Coordenadas de "domicilio de teletrabajo" en zonas públicas |
| Comportamiento por día y trabajador (parámetros YAML) | Puntualidad (p. ej., 80 % a tiempo ± 10 min, 15 % retardos de 10–60 min, 5 % ausencias); 2 % de marcajes faltantes; 10 % de marcajes offline con retraso de minutos a 5 días y 1 % fuera de la ventana D25; 0.5 % ubicación simulada; 0.2 % dispositivo compartido; 1 % reloj manipulado; 3 % correcciones (70 % aceptadas, 15 % rechazadas, 15 % sin respuesta); 92 % con convenio aceptado; respuestas al resumen semanal; notas del trabajador |
| Determinismo | Misma semilla + misma versión del generador = mismo conjunto de datos; la semilla se registra en el reporte de cada prueba |
| Modo `api` | Envía todo por los endpoints públicos (marcaje en línea, sincronización con sobres firmados, correcciones): la cadena y los anclajes son reales. Para escala piloto y para la operación sintética de 14 días del gate F1 |
| Modo `bulk` | Carga directa en SQL usando las **mismas librerías** de dominio y de cadena (hashes reales). Para volúmenes de `perf`; después de cargar, `VerifyIntegrityJob` debe pasar (esto prueba también al generador) |
| Salidas auxiliares | Sobres prefirmados en `.jsonl` para k6; conteos esperados por trabajador y día para la **conciliación** de pruebas de caos (TST-058, TST-102); manifiesto del conjunto (perfil, semilla, versión) |
| Dispositivos sintéticos | Las llaves de prueba se registran por un endpoint de vinculación habilitado solo con la bandera `AllowSyntheticDevices`, que **no existe** en prod (prueba de configuración en el despliegue) |

### 3.2 Fixtures de casos legales

Cada CP de 03 §15 (y los casos nuevos de reglas) es un archivo `tests/fixtures/legal/CP-xx.yaml` que lee un *runner* en `Jornada.Modules.Attendance.Tests`. El mismo formato sirve para casos que el dueño agregue tras el piloto.

```yaml
id: CP-01
title: Turno nocturno que cruza medianoche con comida
rules: [RN-004, RN-026, RN-027, RN-045, RN-080, RN-087]
docs: "{{DOCS_TAG}}"   # versión de docs de la que se derivó el fixture
context:
  referenceTimeZone: America/Mexico_City
  policies: { Attendance.grace_in_minutes: 10 }
schedule:
  - date: 2027-01-18
    start: "22:00"
    end: "05:00"
    breaks: [{ start: "01:00", end: "01:30", countsAsWork: true }]
punches:
  - { type: ClockIn,    local: "2027-01-18T21:55" }
  - { type: BreakStart, local: "2027-01-19T01:00" }
  - { type: BreakEnd,   local: "2027-01-19T01:30" }
  - { type: ClockOut,   local: "2027-01-19T05:20" }
expect:
  workdayDate: 2027-01-18
  classification: Night
  dailyLimitMinutes: 420
  scheduledMinutes: 420
  workedMinutes: 445
  lateArrivalMinutes: 0
  overtime: [{ status: Unauthorized, minutes: 25 }]
pending:                       # el runner las reporta como "pendiente" hasta que el bloque tenga merge
  overtime: BLK-F2-011
variants:
  - name: comida con salida libre
    patch: { "schedule[0].breaks[0].countsAsWork": false }
    expect: { scheduledMinutes: 390, workedMinutes: 415 }
```

Reglas: (1) los valores esperados se copian **literalmente** de 03 §15; si 03 cambia, el fixture se actualiza en el mismo PR de documentación; (2) el job `traceability` falla si un CP no tiene archivo o si `docs` no coincide con la versión congelada; (3) `pending` solo puede nombrar bloques sin merge; un `pending` que apunta a un bloque ya integrado hace fallar CI.

### 3.3 Datos dorados

| Conjunto | Ubicación | Uso |
|---|---|---|
| Vectores de `jornada-ledger/v1` (entrada, `prevHash`, `entryHash`; árboles Merkle con *audit paths*; documentos de anclaje) | `tests/Jornada.Verifier.Tests/vectors/v1/` | TST-044; verificador Python; CLI |
| Firmas reales de dispositivos del spike (por plataforma y formato) | `tests/golden/device-signatures/` (ADR-021, resultado del spike) | Verificación de sobres (BLK-F1-013) |
| Payloads de sincronización por versión de app | `tests/contract/sync/v1/app-<versión>.json`, uno nuevo por release móvil | TST-060 (RNF-028) |
| Paquetes de exportación pequeños con veredicto esperado (íntegro, CSV alterado, firma inválida, anclaje faltante) | `tests/golden/exports/` | TST-045, regresión de la CLI |
| Instrumento STPS ficticio (CP-37) y plantilla "STPS-prueba" | `tests/fixtures/regulatory/` | TST-037, TST-080 |
| Plantillas de notificación con variables clasificadas | `src/Modules/Notifications/Templates/` | TST-075 |

### 3.4 Reglas de uso de datos

- Fuera de producción solo hay datos sintéticos (SEC-053). Ningún respaldo de producción se restaura en `dev`, `staging` o `perf`.
- En producción existe un **tenant sintético** para los monitores de disponibilidad (05 §16) con trabajadores ficticios, excluido de facturación y de métricas de producto; el generador se niega a correr contra producción salvo con el perfil `synthetic-monitor`.
- Las pruebas manuales en dispositivos reales (anillo 0, 10 §2.5) usan identidades ficticias; la ubicación real de quien prueba se trata con su consentimiento y se purga al terminar la campaña.
- Los fixtures y datos dorados no contienen datos personales reales; una revisión del PR lo confirma (§5.2 de 10, privacidad).

---

## 4. Pruebas no funcionales

### 4.1 Suites `TST-101…118`

| ID | Suite | Objetivo y criterio de aprobación | Herramienta / entorno | Cuándo |
|---|---|---|---|---|
| TST-101 | Pico de entrada (`peak-morning`) | 250 marcajes/s durante 20 min con la mezcla de 05 §20 (55 % app GPS, 20 % app QR, 10 % kiosco, 10 % web IP, 5 % con selfie) → p95 de servidor ≤ 500 ms y errores < 0.1 % (RNF-004/005). En F1: 25/s × 20 min y ráfaga de 100/s × 60 s (10× piloto) | k6 desde VM en Mexico Central → `staging` / `perf` | Gate F1 (escala piloto), pre-release, mensual reducida, GA (año 1) |
| TST-102 | Tormenta de sincronización (`sync-storm`) | 1,000 marcajes/s × 60 s en lotes de 50 con 10 % de duplicados → 0 pérdidas, 0 duplicados (conciliación con el generador), p95 ≤ 2× el de TST-101; los marcajes en línea mantienen prioridad (RNF-005/008) | k6 + sobres prefirmados | Igual que TST-101 |
| TST-103 | Tableros y reportes | 500 jefes consultando cada 30 s + 50 usuarios de RH con reportes mensuales → tablero del día p95 ≤ 2 s (2,000 trabajadores) y ≤ 5 s (25,000); reporte mensual de 5,000 ≤ 10 s o asíncrono (RNF-011); sin réplica de lectura (D23) | k6 → `perf` | BLK-F3-003, GA |
| TST-104 | Exportaciones | Autoridad 1 trabajador × 1 año ≤ 30 s y 5,000 × 1 mes ≤ 15 min; nómina 5,000 × quincena ≤ 2 min (RNF-012) | k6 + medición del job → `perf` | BLK-F3-002, GA |
| TST-105 | Resistencia (`soak`) | 8 h a 50 marcajes/s → memoria estable (< 10 % de crecimiento), sin fugas de conexiones, `outbox.lag` < 2 min, anclaje del día generado | k6 → `staging` | Pre-release mayor, GA |
| TST-106 | Volumen | Base sintética de 600 M marcajes (modo `bulk`) → consulta trabajador-año ≤ 1 s (RNF-006); recuperación de un trabajador-año archivado ≤ 60 s (RNF-031) | `perf` efímero | BLK-F4-006 |
| TST-107 | Resiliencia | Bajo carga de TST-101: matar instancias de API y Worker; conmutación por falla de SQL; Worker muerto a mitad de `AnchorDailyRootsJob` → re-ejecución idempotente con el mismo `anchor.json`; mensaje venenoso en outbox → *poison* + alerta sin bloquear la cola; *throttling* de Key Vault → la caché de DEK sostiene la operación; FCM/APNs caídos → caída a in-app + correo; corte de red de 2 h a 500 dispositivos simulados y reconexión masiva → TST-102; **pérdida de dispositivo con cola pendiente** (auditoría V3-05): se simula un teléfono que reportó `PendingQueueCount` = 12 y no vuelve a sincronizar; al revocarlo, el tablero de RH lo muestra como "12 capturas no recuperables", ningún reporte las da por registradas y la comunicación al empleador no promete recuperarlas | Scripts de caos + k6 → `staging` | BLK-F1-015 (parcial), pre-release mayor, GA |
| TST-108 | Simulacros de recuperación | PITR a base nueva ≤ 4 h con `VerifyIntegrityJob` posterior sin discrepancias (trimestral, SEC-048); falla de zona (semestral); **caída regional simulada** (API inaccesible 4 h): apps y kiosco siguen capturando y sincronizan al volver sin pérdidas (05 §19.2, RNF-003 ajustado a D12) | Runbook + evidencia → `staging` | Gate F1, trimestral, GA |
| TST-109 | Seguridad automatizada | Revisión de seguridad del código por agentes de IA (D52) y revisión de licencias por dependencia en el PR (D52, 05 §3.4.1) y revisión semanal por IA de cambios de licencia (`license-watch.yml`, 05 §3.4.1; pruebas del script en `tools/test_license_watch.py`); Dependabot; *secret scanning* + *push protection*; PSRule (IaC); Trivy (imágenes); ZAP *baseline* nocturno y *full* pre-release en `staging` autenticado con un usuario sintético por rol; MobSF del binario; SLA de vulnerabilidades: crítica 7 días, alta 30, media 90 (SEC-050) | GitHub Actions | Continuo |
| TST-110 | Pentest y niveles de verificación | Pentest **acotado** antes del piloto (API, autenticación, multi-tenant, sincronización, emparejamiento de kiosco, selfies, **ARCO, legal hold y manipulación de retención/supresión**; exportación y `/verify` en el retest) y **completo** antes de GA y anual (API, web, móvil offline, multi-tenant, kiosco); checklist ASVS 5.0 L2 (≥ 95 % para GA) y MASVS v2 L1 + RESILIENCE en el repo; 0 críticos/altos abiertos (SEC-042, SEC-051) | Proveedor externo + checklist | BLK-F1-034, BLK-F3-010 |
| TST-111 | Accesibilidad | axe en Playwright para cada ruta web (PR: rutas tocadas; nocturno: todas) sin violaciones *serious/critical*; `eslint-plugin-react-native-a11y`; Maestro verifica etiquetas de los botones de marcaje; revisión manual por fase con NVDA + Chrome/Firefox, VoiceOver (macOS e iOS) y TalkBack: flujos de marcaje, corrección, resumen semanal, revisión y exportación; texto al 200 %; foco y teclado; kiosco con retroalimentación visual, sonora y háptica (RNF-013/014, 09 §8) | Playwright, lint, manual guiado | Continuo + gate de cada fase |
| TST-112 | Compatibilidad de dispositivos | Matriz de §4.2: instalación, activación, marcaje en línea y offline, QR, selfie, notificaciones; arranque en frío ≤ 3 s en el dispositivo de referencia; descarga ≤ 40 MB (RNF-016/017) | Granja de dispositivos + físicos | Pre-release; gate F1 (matriz mínima), GA (≥ 10 modelos) |
| TST-113 | Batería y datos | ≤ 1 % de batería atribuible por jornada con 4 marcajes fuera del uso en pantalla; GPS activo ≤ 15 s por marcaje; ≤ 5 MB/mes por trabajador sin selfies; selfie ≤ 150 KB; marcaje sin imagen ≤ 2 KB; configuración inicial ≤ 1 MB (RNF-018/019) | Batterystats/Battery Historian (Android), registro de energía de Xcode (iOS), proxy de medición | Gate F1 (inicial), GA |
| TST-114 | Usabilidad | Marcar en ≤ 3 toques y ≤ 5 s (≤ 8 s con selfie); aprobar en ≤ 2 toques desde la notificación; activación en ≤ 5 pasos; 5 personas por persona clave (P1–P6); SUS ≥ 75 (RNF-020) | Sesiones moderadas + cuestionario SUS | Anillo 0, piloto, GA |
| TST-115 | Latencia de notificaciones | Push de aviso de retardo entregada al proveedor p95 ≤ 10 s y recibida p95 ≤ 60 s; correo ≤ 5 min (RNF-021) | Métricas `notification.delivery.latency` + dispositivos reales en `staging` | BLK-F2-007, GA |
| TST-116 | Actualización de tzdb | Un `.nzd` nuevo solo se carga si la suite de zonas mexicanas de TST-078 pasa con él; rechazo y alerta si falla (RNF-010, 05 §12) | Job + pruebas | BLK-F1-004, cada versión de IANA |
| TST-117 | Resistencia del kiosco | 30 días de operación continua sin reinicio con QR rotando, latido y cola offline (RNF-017) | Tablets de la matriz | BLK-F3-009 |
| TST-118 | Actualizaciones OTA | Despliegue escalonado 5 % → 25 % → 100 %, *rollback* y *kill switch* ensayados; un bundle sin firma se rechaza; un bundle con `runtimeVersion` incompatible no se aplica (05 §15.3, RT-08) | EAS Update + dispositivos | BLK-F1-025, cada release OTA |

### 4.2 Matriz de dispositivos

Los modelos son **orientativos**; se ajustan con los dispositivos reales de las plantillas piloto (inventario en la preparación del piloto).

| Clase | Ejemplos orientativos | SO | Qué riesgo cubre | F1 (mínima) | GA |
|---|---|---|---|---|---|
| Android gama baja (referencia de RNF-016) | 2 GB RAM, 32 GB, sin StrongBox (familias Samsung Galaxy A0x, Motorola Moto E, Xiaomi Redmi A) | Android 9–12 | Rendimiento, TEE sin StrongBox, poca memoria | ✓ | 2 modelos |
| Android con ahorro de batería agresivo | Xiaomi/Redmi (MIUI/HyperOS), Honor | Android 12–15 | Cierre de procesos: cola offline, recordatorios locales | ✓ | 2 modelos |
| Android gama media | Samsung Galaxy A1x/A2x/A3x, Motorola Moto G | Android 13–15 | Mayoría del parque | — | 2 modelos |
| Android sin servicios de Google | Huawei reciente | HarmonyOS/EMUI | Sin Play Integrity ni FCM (`PREGUNTA ABIERTA` sobre soporte) | — | 1 modelo |
| iPhone más antiguo soportado | iPhone 8 / SE (2.ª gen.) | iOS 16 | Mínimo de RNF-016, Secure Enclave antiguo | ✓ | 1 modelo |
| iPhone actual | Modelo reciente | Última versión de iOS | Permisos y App Attest actuales | ✓ | 1 modelo |
| Tablet kiosco Android | 8"–10" (Samsung Galaxy Tab A, Lenovo Tab M) | Android 10+ | Modo dedicado, cámara frontal, 30 días continuos | ✓ | 1 modelo |
| iPad kiosco | iPad 9.ª gen. o posterior | iPadOS 16+ | Acceso Guiado | — | 1 modelo |

**Condiciones de prueba en cada dispositivo:** 4G, 3G limitado (100 pendientes ≤ 60 s, RNF-008), modo avión, portal cautivo, almacenamiento casi lleno, cambio manual de fecha y hora, cambio de zona horaria, frontera con horario de verano (simulado), permiso de ubicación "aproximada", permisos denegados y "denegado para siempre".

### 4.3 Escenarios de caos del dispositivo (TST-058)

Cada escenario termina con la **conciliación**: conteo de marcajes por `clientPunchId` en el servidor contra el registro del generador o del guion; resultado esperado 0 perdidos y 0 duplicados.

| # | Escenario | Cómo se provoca | Esperado |
|---|---|---|---|
| CH-01 | Matar la app justo después de tocar "Registrar" | Maestro `killApp` tras el toque; reabrir | El marcaje existe en la cola (persistido antes de la UI) y se envía |
| CH-02 | Cortar la red a mitad de un lote | Proxy que cierra la conexión tras recibir el cuerpo | Reintento; el servidor responde `duplicate` para lo ya registrado |
| CH-03 | Reiniciar el teléfono con pendientes | Reinicio físico (dispositivo) | Cola intacta; hora confiable con `TimeUnverifiable` si cambió el `bootId` |
| CH-04 | Batería agotada | Apagado forzado | Igual que CH-03 |
| CH-05 | Cambiar la hora del sistema estando offline | Ajuste manual ± 2 h y marcar | `ClockSkewExceeded`; hora confiable correcta ± 2 s sin reinicio (RNF-009) |
| CH-06 | Intentar cerrar sesión con pendientes | UI | Bloqueado o advertencia explícita (RF-MAR-006 CA3) |
| CH-07 | Actualización OTA con pendientes | EAS Update al canal de prueba | La cola sobrevive a la actualización y se envía |
| CH-08 | Respuesta `429` en tormenta | Rate limiter de `staging` forzado | *Backoff* con `Retry-After`; sin pérdidas |
| CH-09 | Desvinculación del dispositivo con pendientes | RH desvincula desde la web | Los pendientes se aceptan con `DeviceRevokedAfterCapture` (RF-VER-013 CA2) |
| CH-10 | 14 días y 1,000 marcajes sin conexión | Datos inyectados en build de prueba | Capacidad cumplida (RNF-007); envío completo al reconectar |

---

## 5. Integración en CI/CD

### 5.1 Qué corre en cada etapa

| Etapa | Qué corre | Tiempo objetivo | Efecto |
|---|---|---|---|
| **PR backend** (`ci-backend.yml`) | Build sin warnings; unitarias y propiedades (100 casos); pruebas de arquitectura; integración con Testcontainers (RLS, aislamiento, append-only, cadena, sincronización, exportación); vectores dorados + verificador Python; fixtures de CP; matriz de permisos y suite de aislamiento generadas; OpenAPI regenerado + cliente + `oasdiff`; payloads dorados de sincronización; paquetes prohibidos; `traceability` | ≤ 15 min (p50) | Bloquea merge |
| **PR frontend** (`ci-frontend.yml`) | Typecheck, lint (incluye i18n), Vitest, build, Playwright de humo sobre flujos tocados + axe | ≤ 10 min | Bloquea merge |
| **PR móvil** (`ci-mobile.yml`) | Typecheck, Jest, verificación estática de permisos (TST-077); con etiqueta `build`: EAS `preview` + Maestro de humo en emulador Android | ≤ 10 min sin build | Bloquea merge |
| **PR infra** (`cd-infra.yml`) | `bicep build`, PSRule, *what-if* comentado | ≤ 5 min | Bloquea merge |
| **PR, revisión por agentes** (`claude-code-review.yml`, D52) | Seis revisores de IA en paralelo, uno por área del diff, contra las invariantes de AI-01 §4: código y seguridad (SAST de SEC-050); comentarios en línea y un resumen con conteo `BLOCKER`/`MAJOR`/`MINOR`. **No corre** en PR de Dependabot, de forks ni en los que modifican este workflow (README D52) | Sin medir; límite de 40 min por área (`timeout-minutes`), en paralelo. No forma parte del presupuesto de ≤ 15 min de `ci-backend.yml` | Bloquea la fusión de PR listos: el check `claude-review` es obligatorio en `main` (D52), falla con `BLOCKER` o revisión incompleta y termina en rojo en los borradores; no cubre los tres casos en que no corre |
| **Merge a `main`** | Despliegue a `dev`, *smoke tests*, Playwright de humo contra `dev` | ≤ 20 min | Revertir si falla |
| **Nocturno** | Playwright completo + axe en todas las rutas (`staging`); Maestro completo en emulador Android y simulador iOS; propiedades con 10,000 casos; Stryker.NET; Schemathesis contra `staging`; ZAP *baseline*; k6 de humo (5 min a 10/s); TST-043 (WORM real); **ciclo de integridad**: el tenant sintético recibe un día de marcajes (modo `api`, incluidos offline), corre el anclaje y `jornada-verify` sobre una exportación; publicación de la matriz de trazabilidad | ≤ 2 h | Abre incidencia; bloquea el siguiente release |
| **Pre-release** (candidata de versión) | Regresión completa; Maestro en dispositivos reales de la matriz; TST-101/102 a la escala vigente; ZAP *full*; MobSF del binario; accesibilidad manual si cambió la UI; ensayo OTA (TST-118); nuevo payload dorado de sincronización (TST-060) | 1–2 días | Bloquea release |
| **Por fase** | Pentest (TST-110), auditoría manual de accesibilidad, simulacros (TST-108), UAT y simulacro de inspección (§6) | — | Gate de fase (10 §5.3) |

### 5.2 Criterios de calidad

| Criterio | Umbral |
|---|---|
| Cobertura en reglas de cálculo e integridad (`Attendance` motor y proyección, `Integrity`, `TimeTracking.Domain` hora confiable/verificación/decisión, *handler* de sincronización) | ≥ 90 % de líneas y ≥ 85 % de ramas |
| Mutación (Stryker.NET) en esos mismos componentes | ≥ 70 % de puntaje; **ningún mutante vivo** en canonicalización, hash, Merkle y firma |
| Correcciones (`TimeTracking` correcciones), `Compliance`, `Requests` | ≥ 85 % de líneas |
| Resto del backend | ≥ 70 % de líneas |
| Web y móvil | Componentes compuestos (`packages/ui-*`) ≥ 70 %; pantallas cubiertas por E2E de flujos críticos (sin meta numérica de cobertura) |
| Casos legales | 100 % de los CP de 03 con fixture; 100 % de los `TST` del gate vigente automatizados y verdes, salvo los declarados manuales (TST-108, 110, 111 manual, 112 físicos, 113, 114) |
| Pruebas omitidas | 0 `Skip` sin issue enlazado y fecha de vencimiento |
| Hallazgos de seguridad | 0 hallazgos `BLOCKER` de seguridad abiertos en la revisión por agentes de IA (D52) y 0 críticos/altos de Trivy, ZAP o MobSF fuera del SLA de TST-109 |
| Accesibilidad | 0 violaciones axe *serious/critical* |
| Rendimiento | Una regresión > 20 % en el micro-benchmark de marcaje o de lote de sincronización bloquea el release |

### 5.2.1 Cobertura documental vs. cobertura implementada (auditoría A-11)

| Tipo | Qué mide | Fuente | Dónde se reporta |
|---|---|---|---|
| **Documental** | Que cada RF/NRM/SEC/PRV MVP tenga bloque y prueba **asignados** y que no haya referencias rotas | `tools/check_refs.py`, `tools/build_matrix.py --coverage` (12) | PR que toca `docs/` |
| **Implementada** | Que cada `TST` del gate vigente esté **automatizado y verde**; que cada CA de RF y cada criterio SEC/PRV tenga su prueba nombrada; cobertura de código y puntaje de mutación de §5.2; resultados del pentest y de axe | CI: `tools/check_rf_tests.py` (TST-090), `tools/check_sec_tests.py` (TST-093), reportes de pruebas, Coverlet, Stryker.NET, revisión por agentes/ZAP/MobSF | Reporte de release por gate (`docs/quality/gate-Fx.md`, generado en CI y adjunto al tag) |

Reglas: (1) ningún documento, material comercial ni conversación con un cliente afirma cumplimiento a partir de la matriz 12; (2) el reporte de gate muestra ambas coberturas lado a lado, con enlaces a la corrida de CI que lo respalda; (3) mientras no exista el repositorio, toda cobertura es **documental**.

### 5.3 Ambientes de prueba

| Ambiente | Datos | Para qué | Notas |
|---|---|---|---|
| `local` | Sintéticos | Desarrollo con Docker Compose (SQL Server 2022, Azurite; D53) | Mismo RLS que Azure SQL |
| CI efímero | Sintéticos por prueba | Unitarias, integración, contrato | Testcontainers; Respawn entre pruebas |
| `dev` | Sintéticos | Integración continua de `main`, humo | GP *serverless*, sin WAF (BLK-F0-008) |
| `staging` | **Solo sintéticos** (SEC-053) | E2E nocturno, DAST, WORM real, simulacros, operación sintética de 14 días, anillo 0 | Topología de prod a menor escala; se puede apagar fuera de ventanas de pruebas |
| `perf` | Sintéticos de volumen (modo `bulk`) | TST-103, 104, 106 y escala año 1/año 3 | Se crea y destruye con IaC |
| `prod` | Reales + tenant sintético | Solo monitores sintéticos (05 §16) y verificación diaria de integridad | Ninguna prueba toca datos reales |

### 5.4 Pruebas intermitentes

Una prueba que falla de forma intermitente se pone en **cuarentena** (etiqueta, sigue corriendo pero no bloquea) con issue y responsable; plazo máximo 5 días hábiles para arreglarla o eliminarla. Las pruebas de TST-041…080 y los fixtures de CP **no** se ponen en cuarentena: una intermitencia ahí se trata como defecto P2.

### 5.5 Pruebas de migraciones

Las migraciones corren **antes** del *swap* (05 §18.4), así que el código N-1 convive con el esquema N.
1. En CI: aplicar todas las migraciones desde cero y desde la versión de `main` sobre una base con datos sintéticos de escala piloto; luego ejecutar la verificación de cobertura RLS y los scripts de `db/security/` dos veces (idempotencia).
2. Compatibilidad N-1: después de migrar, correr los *smoke tests* de la imagen anterior contra el esquema nuevo.
3. El script de expand/contract (BLK-F0-009) marca `DropColumn`, `DropTable`, `RenameColumn`, cambios de tipo y `NOT NULL` sin valor por defecto; cualquiera de ellos exige un PR "contract" separado y posterior.
4. Toda migración que toca tablas de la ruta caliente (`Punch`, `LedgerEntry`, `ChainHead`, `OutboxMessage`) se mide con el micro-benchmark de marcaje (§5.2, rendimiento).

### 5.6 Defectos y regresión

- Todo defecto corregido agrega una prueba que falla sin el arreglo, con el ID del issue en el nombre; si el defecto es de cumplimiento, la prueba se suma al `TST` correspondiente.
- Severidades de RNF-030: cualquier falla de **integridad** (TST-041…047 y TST-119), **aislamiento** (TST-048…053) o **pérdida de marcajes** (TST-054…060) es **P1** automáticamente, también si se detecta en `staging`, y detiene los releases hasta su cierre.
- Una regresión en un fixture de CP bloquea el merge aunque la causa esté en otro módulo.

---

---

## 6. Aceptación con piloto

### 6.1 Pruebas de aceptación de usuario (UAT)

- **Preparación por empresa piloto:** plan de UAT firmado con un responsable de RH (*champion*), 3–5 trabajadores por modalidad presente, 1–2 jefes; escenarios con datos reales del cliente en producción (anillo 1); periodo: las 4 semanas de operación en paralelo (10 §2.5).
- **Escenarios mínimos (F1):**

| # | Escenario | Criterio de aceptación |
|---|---|---|
| UAT-01 | Activación con código impreso y con correo | ≤ 5 pasos; sin asistencia en ≥ 90 % de los casos |
| UAT-02 | Marcaje presencial con QR rotativo y con geocerca | ≤ 3 toques, ≤ 5 s; comprobante con folio |
| UAT-03 | Marcaje remoto desde la web con restricción por IP | Registro con canal `Web` e IP; fuera de rango → "en revisión" explicado |
| UAT-04 | Viajero: 24 h sin señal y cambio de zona horaria | Todo se sincroniza; la app muestra hora local y de referencia |
| UAT-05 | Marcaje fuera de geocerca → revisión → validación por RH | Motivo claro al trabajador; validación en ≤ 3 clics con evidencia |
| UAT-06 | Corrección propuesta por RH → aceptación del trabajador | Original y propuesta visibles; valor vigente correcto |
| UAT-07 | Rechazo → resolución por el empleador → "en disputa" | Marca visible en app, reportes y exportación |
| UAT-08 | Corrección solicitada por el trabajador (salida olvidada) | Aprobación del jefe; valor acordado |
| UAT-09 | Nueva versión del convenio | Reaceptación al abrir la app; avance visible para RH; marcaje nunca bloqueado |
| UAT-10 | Resumen semanal con objeción | Un solo caso para RH con los días objetados (D29) |
| UAT-11 | Exportación para la autoridad + verificación | Paquete generado con motivo; `jornada-verify` "íntegro" ejecutado por el abogado del cliente |
| UAT-12 | Reportes básicos y tablero del día | Cifras conciliadas con la operación en paralelo (diferencias explicadas) |
| UAT-13 | Constancia PDF del trabajador | Código de verificación válido en `/verify` |

- **Escenarios adicionales (F2):** aviso de retardo, permiso para llegar tarde, vacaciones, incapacidad con adjunto, horas extra con autorización previa y ratificación, kiosco compartido (si aplica), recordatorios y desconexión.
- **Cierre:** 0 defectos P1/P2 abiertos; SUS ≥ 75 (TST-114); conciliación diaria de la operación en paralelo con diferencias explicadas; acta de aceptación firmada por el *champion* (`PREGUNTA ABIERTA` sobre su alcance).

### 6.2 Listo para inspección y simulacro de requerimiento

**Checklist "listo para inspección"** (por razón social; se revisa antes del corte de cada piloto y después cada trimestre):

1. Convenio publicado con todas las secciones de NRM-015; % de aceptación y lista de trabajadores "sin convenio vigente aceptado" (D15) con acciones.
2. Aviso de privacidad y DPA vigentes; contacto de datos configurado (PRV-036).
3. Todo trabajador activo sujeto a registro o con exención con fundamento (RN-241).
4. Horarios vigentes asignados; parámetros legales del año correctos (p. ej., 46 h en 2027) y estado de exigibilidad (RN-240) visible.
5. Jornadas incompletas del último periodo con corrección propuesta o resuelta; marcajes "en revisión" dentro del SLA.
6. Correcciones "en disputa" con justificación y evidencia (RN-164).
7. Anclajes diarios sin huecos y `VerifyIntegrityJob` sin alertas en los últimos 30 días.
8. Exportación de prueba del último mes generada y verificada con `jornada-verify` (salida guardada como evidencia).
9. Bitácora de exportaciones con motivo y referencia (RF-AUT-005).
10. Plantilla de exportación vigente (formato propio o la publicada por la STPS cuando exista).
11. Responsables designados en el cliente (quién genera, quién entrega, abogado) y procedimiento interno documentado.

**Simulacro de requerimiento de la autoridad:**

| Paso | Qué ocurre | Criterio |
|---|---|---|
| 1 | Se entrega a RH una orden **ficticia** de inspección que pide el registro de jornada del centro X por 3 meses (con bajas y una transferencia) y el de 2 trabajadores por 12 meses | — |
| 2 | RH genera las exportaciones con motivo "inspección" y la referencia de la orden | Sin motivo no se genera (RF-AUT-005 CA1); 5,000 × 1 mes ≤ 15 min a escala (RNF-012) |
| 3 | Descarga y entrega del paquete (PDF legible + CSV/JSON + manifiesto) | Contenido mínimo de RF-AUT-002: inicio y fin ISO 8601 con desplazamiento, modalidad, métodos, correcciones con sección "no aceptadas", convenio y evidencia, exenciones; sin coordenadas ni selfies por defecto |
| 4 | Un tercero (abogado o perito) verifica con `jornada-verify` sin conexión y con la página `/verify` | "Íntegro"; una copia alterada deliberadamente es detectada con el archivo y la posición |
| 5 | Revisión del contenido contra la orden | Incluye a todos los adscritos en el periodo, también los dados de baja (RF-AUT-001 CA1), y cada periodo bajo su patrón (RF-ADM-015 CA2) |
| 6 | Revisión de bitácora | La exportación aparece con usuario, motivo, alcance y hash (PRV-035) |
| 7 | Retrospectiva | Tiempo total ≤ 1 día hábil; hallazgos convertidos en bloques o ajustes |

Frecuencia: interno antes del piloto (gate F1), con cada piloto antes del corte y anual por cliente (opcional como servicio).

### 6.3 Métricas que se vigilan durante el piloto

Tablero diario (Azure Workbooks, 05 §16) con los criterios de salida del piloto (10 §2.5):

| Métrica | Fuente | Umbral |
|---|---|---|
| Marcajes perdidos (conciliación de colas del dispositivo vs. servidor, reporte de diagnóstico de la app) | Telemetría de la app + servidor | 0 |
| Discrepancias de integridad | `VerifyIntegrityJob` | 0 |
| % de marcajes `Valid` vs. `UnderReview`, por método y centro | `punch.recorded` | ≥ 95 % `Valid` tras ajustar reglas |
| Mediana de tiempo en revisión | `PunchReview` | < 24 h |
| Retraso de sincronización p95 (`punch.sync.lag`) por versión de app | Métricas | Informativo; alerta si > 24 h para > 5 % |
| Sesiones sin fallos de la app | Play Console / App Store Connect | ≥ 99.5 % (RNF-022) |
| % de trabajadores con convenio vigente aceptado | `Compliance` | ≥ 90 % |
| % de resúmenes semanales respondidos y % objetados | `TimesheetAcknowledgement` | Informativo (detecta problemas de configuración) |
| Correcciones en disputa por cada 1,000 jornadas | `PunchCorrection` | Informativo; revisar causas en cada retro |
| Latencia de notificaciones p95 | `notification.delivery.latency` | RNF-021 |
| Tickets de soporte por severidad | Mesa de ayuda | 0 P1 abiertos |

---

## 7. Supuestos y preguntas abiertas

**Supuestos**
- `SUPUESTO T-01:` Maestro soporta en la versión vigente `setLocation` en Android e iOS (simulador) y modo avión en Android; donde no, se usan interruptores de red y ubicación de builds de prueba más pruebas manuales en dispositivo.
- `SUPUESTO T-02:` los *runners* de GitHub permiten emulador Android con aceleración por hardware; el simulador iOS corre en *runners* macOS solo en el nocturno por costo.
- `SUPUESTO T-03:` SQL Server 2022 en contenedor es funcionalmente equivalente a Azure SQL Database para RLS, `SESSION_CONTEXT`, triggers y columnstore; lo operativo (identidad administrada, auditoría, conmutación de zona) se prueba en `staging`.
- `SUPUESTO T-04:` la escala de carga del gate F1 es 10× la del piloto; la escala del año 1 se prueba en F3 (BLK-F3-009) y la del año 3 se extrapola y se prueba en BLK-F4-006.
- `SUPUESTO T-05:` los valores numéricos de reglas en fixtures son los de 03 §15; ante una contradicción con 02 o 09 manda 03 (10 §4.1).
- `SUPUESTO T-06:` la retención de selfies es de 90 días (D27) aunque 05, 08 y 09 digan 60; TST-071 usa 90.

**Preguntas abiertas para el dueño del producto**
- `PREGUNTA ABIERTA Q-11-01:` ¿Se soportan dispositivos Android sin servicios de Google (sin Play Integrity ni FCM)? Si sí, ¿con qué señales y canal de notificación?
- `PREGUNTA ABIERTA Q-11-02:` ¿Presupuesto para una granja de dispositivos con soporte de Maestro, o solo dispositivos físicos propios (mínimo 6 equipos + 1 tablet para F1)?
- `PREGUNTA ABIERTA Q-11-03:` ¿Quién firma la UAT del lado del cliente y qué valor contractual tiene el acta (p. ej., condición para pasar de piloto a contrato)?
- `PREGUNTA ABIERTA Q-11-04:` ¿Se ofrece el simulacro de requerimiento anual como servicio a clientes (diferenciador de "cumplimiento verificable")?

