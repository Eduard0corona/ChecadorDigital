# 10 — Plan de implementación

> **Dueño de los IDs** `BLK-<FASE>-###` (bloques de implementación).
> **Estado editorial:** v0.4 — sigue la versión del README (historial de cambios en README §5) · **Fecha:** 13-nov-2026 · **Inicio de ejecución propuesto:** lunes 16-nov-2026.
> **Vinculante:** decisiones D1–D63 del `README.md`, en especial **D20** (primero el MVP núcleo de cumplimiento), **D23** (Azure SQL General Purpose con redundancia de zona para el piloto, sin depender de réplicas de lectura) y **D24** (un desarrollador dirigiendo agentes de IA, sin trabajo paralelo de varios humanos).
> **Depende de:** `01` (NRM, §5 parámetros), `02` (RF, RNF, §6 alcance), `03` (RN, CP-01…CP-40), `05` + `docs/adr/` (módulos, estructura, CI/CD, IaC, riesgos), `08` (PRV, SEC, matriz antifraude), `09` (UX, olas O1–O5). `04-reportes-y-metricas.md` (MET/REP), `06-modelo-de-datos.md` (ENT) y `07-api.md` (API) ya existen: los bloques citan sus IDs (`ENT-*`, `API-*`, `MET-###`, `REP-###`) y la tabla de §3.7 da, por bloque, las entidades y grupos de endpoints que toca (verificada con `tools/check_refs.py`); si contradicen a 05, manda la regla de §4.2 (Restricciones).
> **Relación con `11-estrategia-de-pruebas.md`:** cada bloque declara las pruebas `TST-###` (y los `CP-##` de 03) que forman su definición de terminado.
> **Convención:** `SUPUESTO:` y `PREGUNTA ABIERTA:` como en el README.

---

## 1. Estrategia

1. **Un dueño, varios agentes, una fuente de verdad.** `docs/normative/vX.Y/` se congela por versión con una **etiqueta git real** (`docs-vX.Y`) que crea y aprueba el dueño; los prompts nunca escriben una versión a mano: usan la variable **`{{DOCS_TAG}}`**, que el script de prompts sustituye por la etiqueta aprobada vigente. Al 13-nov-2026 **no hay etiqueta creada**: la versión editorial es la del README (auditoría V3-07). Los agentes implementan; el dueño especifica, revisa e integra. Nada se decide en el código: una decisión nueva o un cambio a D1–D63 se registra primero como **ADR** (o como PR de documentación) y después se implementa.
2. **Bloques pequeños y verificables:** cada bloque cabe en **1–3 días-agente**, produce **un PR Draft** y tiene una definición de terminado ejecutable (pruebas `TST`/`CP` que pasan en CI). Si un bloque crece más, se parte antes de empezar.
3. **`main` siempre verde y desplegable:** CI obligatorio, *trunk-based*, ramas cortas, *feature flags* por anillo (05 §18.5). Nada llega a `main` sin pasar los gates de §5.
4. **Rebanadas verticales:** cada fase entrega flujos completos (API + BD + UI + prueba E2E), empezando por un **esqueleto caminante** en F0. Las piezas horizontales (cadena de hashes, RLS, outbox) se construyen una vez y se prueban con su primer consumidor real.
5. **Pruebas primero en las reglas:** los cálculos legales se escriben contra los casos de 03 (CP-##) expresados como datos (`tests/fixtures/legal/`), antes que la UI.
6. **Dos carriles de agentes, un solo revisor (D24):** un carril de backend/infra y otro de clientes (web/móvil). Límite de **2 PR en revisión** a la vez (WIP); el cuello de botella es la revisión del dueño, no el agente. Los bloques se integran **en serie** (uno a la vez a `main`, en el orden de §3) y la capacidad de §2.2 ya está limitada por las horas de revisión del dueño, no por el número de agentes: no se supone trabajo paralelo de varios humanos.
7. **El frontend se acota, no se improvisa:** componentes del sistema de diseño de 09 copiados al repo (shadcn/ui, React Native Paper), páginas de referencia que los agentes replican, Playwright/Maestro con capturas en cada PR de UI.
8. **Riesgo primero:** lo incierto va al principio (spike del módulo nativo de llaves en la semana 2, validación de SKUs de Azure en la semana 3, alta de cuentas de tiendas en la semana 1).
9. **El piloto manda después de F1:** a partir del piloto, cada semana se libera al anillo 1 lo que esté terminado; el feedback entra como bloques nuevos o ajustes, nunca como cambios sin documento.

---

## 2. Fases, hitos y calendario

### 2.1 Resumen de fases

| Fase | Objetivo | Criterio de salida medible (resumen; detalle en §5.3) | Bloques | Puntos |
|---|---|---|---|---|
| **F0 Fundaciones** | Repo, CI/CD, IaC, monolito modular con RLS probado, identidad, autorización, web y móvil base, spike nativo y esqueleto caminante | Esqueleto caminante (marcaje web mínimo) desplegado en `dev` con E2E verde; cobertura RLS verificada en CI; veredicto del spike con ADR; IaC `dev` y `staging` desplegados por pipeline | 12 | 32 |
| **F1 MVP núcleo de cumplimiento** (D20) | Marcaje app (en línea y sin conexión), web e IP; verificación GPS/geocerca, QR rotativo y selfie-evidencia; cadena + anclaje WORM + verificador; cálculo de jornada; correcciones con aceptación y disputa; convenio; resumen semanal; exportación para la autoridad; reportes básicos | Todos los bloques F1 integrados; suites `TST` de F1 verdes (lista en 11 §2); 14 días de operación sintética en `staging` con verificación diaria sin discrepancias; 0 marcajes perdidos en pruebas de caos; pentest acotado sin hallazgos críticos o altos abiertos; simulacro de inspección interno aprobado; **procedimiento ARCO manual operativo y legal hold mínimo** antes del primer dato real (auditoría A-03/A-04) | 34 | 94 |
| **Piloto** (anillo 1) | Validar con 2–4 empresas reales (≤ 1,000 trabajadores en total) | Ver §2.5 | — | — |
| **F2 Gestión de incidencias** | Retención completa y UI de legal hold (el mínimo ya está en F1), kiosco compartido, turnos avanzados, solicitudes y aprobaciones, retardos y permisos, viajes, notificaciones completas, vacaciones, ausencias, horas extra, correcciones masivas | CP-01…CP-40 verdes salvo los que dependen de F3 (CP-28 y variante de CP-36); retención en producción antes del día 60 del piloto; UAT de incidencias firmada por el RH de al menos un piloto | 12 | 33 |
| **F3 Reportes completos, exportaciones y endurecimiento** | Cierre de periodo y nómina, hechos y reportes completos, ARCO y baja de tenant, plataforma y facturación, rendimiento a escala, seguridad y accesibilidad para disponibilidad general (GA) | `TST-001…089` verdes; suites no funcionales a escala del año 1; pentest completo sin críticos/altos abiertos; ASVS L2 ≥ 95 %; auditoría WCAG 2.2 AA; SUS ≥ 75 en piloto; exportación a nómina validada con ≥ 2 sistemas de nómina de pilotos; **copia de custodia del cliente (D43) operativa y probada** | 13 | 36 (incl. 2 de reserva STPS) |
| **F4 Fase 2 del producto** | Verificación facial 1:1, NOM-151, SSO, API pública y webhooks, inspector, continuidad y escala | Por bloque | 6 (+ backlog) | — |

**Total catálogo: 77 bloques** (v0.2: + privacidad operativa y + BLK-F3-013 por la auditoría; v0.3: la privacidad operativa pasa a **BLK-F1-033** y el gate de producción a **BLK-F1-034**, para respetar el orden de ejecución, auditoría V2-03). Tamaños: `S` = 1 día-agente (1 punto), `M` = 2 (2 puntos), `L` = 3 (3 puntos). Un **punto** es un día-agente de implementación que el dueño debe especificar, revisar e integrar.

### 2.2 Supuestos de velocidad

| # | Supuesto | Valor central | Rango (optimista / pesimista) |
|---|---|---|---|
| V-1 | Dedicación del dueño al proyecto | ~45 h/semana: ~70 % ciclo de bloques (prompt, revisión, pruebas en dispositivo, integración) y ~30 % producto, pilotos, legal, operación | — |
| V-2 | Capacidad planificable en F0 (andamiaje con patrones conocidos: RLS, outbox, CI) | **6.4 puntos/semana** | 8 / 5 |
| V-3 | Capacidad planificable en F1 y posteriores | **6 puntos/semana** (≈ 1 L + 1 M + 1 S o 2 L); ya descuenta ~15 % de retrabajo e imprevistos | 8 / 4 |
| V-4 | Capacidad durante el piloto (soporte, ajustes, capacitación) | **5 puntos/semana** | 6 / 3 |
| V-5 | Semanas con festivos o vacaciones (21-dic → 1-ene; 1-feb; 15-mar; Semana Santa 22–26 mar) | 50 % (semanas navideñas) y −1 punto (festivo aislado) | — |
| V-6 | Tiempo de revisión del dueño | M ≈ 3–4 h; L ≈ 5–7 h, incluida una ronda de correcciones del agente | — |
| V-7 | Bloques de clientes (web y móvil) | Mismo tamaño nominal, pero se asume **una ronda extra** de retrabajo (ya considerada en el tamaño L de casi todos) | — |
| V-8 | Pentest externo | Reservado con proveedor en febrero; ejecución de 2 semanas; correcciones 1 semana | — |

`SUPUESTO:` el 16-nov-2026 es festivo (tercer lunes de noviembre); el plan cuenta la semana completa porque el trabajo es del propio dueño. Si la dedicación real es menor, todas las fechas se escalan en proporción (p. ej., 30 h/semana ≈ +50 %).

### 2.3 Calendario tentativo (escenario central)

| Periodo | Capacidad | Bloques | Hito |
|---|---|---|---|
| 16-nov → 18-dic-2026 (5 sem) | 32 | BLK-F0-001…012 (spike nativo en la semana del 23-nov, veredicto ≤ 4-dic) | **H0 · 18-dic:** esqueleto caminante en `dev`; veredicto del spike; `staging` desplegado |
| 21-dic → 1-ene-2027 (2 sem festivas) | 6 | BLK-F1-001, BLK-F1-002 | **1-ene:** nada productivo para clientes (ver §2.4) |
| 4-ene → 5-feb (5 sem; 1-feb festivo) | 29 | BLK-F1-003…012 | Primera rebanada vertical real (marcaje web con cadena de hashes, BLK-F1-007) en `staging` ~22-ene |
| 8-feb → 12-mar (5 sem) | 30 | BLK-F1-013…023 | **H1 · 12-mar:** núcleo funcional en `staging` (app en línea y sin conexión, cálculo, correcciones, convenio, selfie); anillo 0 con identidades ficticias |
| 15-mar → 2-abr (3 sem; festivo y Semana Santa) | 14 | BLK-F1-024…028 | Alcance del pentest congelado (2-abr) |
| 5-abr → 23-abr (3 sem) | 18 | **BLK-F1-033 primero (5–6-abr)**, luego BLK-F1-029…032 y BLK-F1-034 (BLK-F1-033 consume la holgura del periodo); pentest 5–16-abr (ARCO, legal hold y retención desde el 8-abr); correcciones 19–23-abr | **H2 · 23-abr:** MVP núcleo listo para piloto |
| 26-abr → 11-jun (7 sem, con soporte de piloto) | 35 | BLK-F2-001…012 | **Piloto:** arranque 26-abr, go-live 3-may (4 semanas en paralelo con su método actual), corte ~31-may · **H3 · 11-jun:** F2 completo |
| 14-jun → 4-ago (7.5 sem) | 36 | BLK-F3-001…013 | **H4 · 4-ago:** F3 completo, pentest de GA cerrado, copia de custodia probada |
| 9-ago-2027 | — | — | **GA** (disponibilidad general) |
| ago-2027 → | — | BLK-F4-* por demanda | — |

**Rango:** go-live del piloto **5-abr-2027** (optimista) · **3-may-2027** (central) · **mediados de julio de 2027** (pesimista). GA: julio (optimista) · 9-ago (central; v0.2 lo recorre una semana por BLK-F3-013) · octubre (pesimista).

```mermaid
gantt
  dateFormat  YYYY-MM-DD
  title Calendario central (1 dueño + agentes)
  section Fases
  F0 Fundaciones              :f0, 2026-11-16, 2026-12-18
  F1 MVP núcleo               :f1, 2026-12-21, 2027-04-23
  Pentest acotado y correcciones :crit, 2027-04-05, 2027-04-23
  Piloto (paralelo y corte)   :pil, 2027-04-26, 2027-06-11
  F2 Incidencias              :f2, 2027-04-26, 2027-06-11
  F3 Reportes y endurecimiento :f3, 2027-06-14, 2027-08-04
  section Hitos
  H0 esqueleto caminante      :milestone, 2026-12-18, 0d
  H1 núcleo en staging        :milestone, 2027-03-12, 0d
  H2 listo para piloto        :milestone, 2027-04-23, 0d
  GA                          :milestone, 2027-08-09, 0d
```

### 2.4 ¿Qué habrá el 1-ene-2027?

**Estará listo (interno, sin clientes):**
- Repositorio, CI/CD, IaC de `dev` y `staging`, monolito modular con RLS probado, identidad con MFA, web y app base, veredicto del spike nativo y esqueleto caminante (marcaje web mínimo) desplegado en `dev`.
- Catálogo normativo versionado (BLK-F1-001) con los parámetros 2026–2030 de 01 §5 y el esquema de parámetros STPS en nulo.
- Fuera del código: borradores de convenio, aviso de privacidad y contrato de encargo (DPA) en revisión con abogado laboralista (PA-02); solicitud de Acceso Limitado de Azure AI Face enviada (D11, solo para F4); cuentas de organización en Apple y Google activas; 2–4 empresas comprometidas como clientes fundadores.

**No estará listo:** ningún marcaje real de clientes, ni app en tiendas, ni exportación para la autoridad, ni producción. **No se recomienda** forzar una versión productiva para el 1-ene: sin pentest, sin anclaje WORM probado y sin convenio validado, el registro no tendría el valor probatorio que es la propuesta de valor.

**Mensaje comercial para enero–abril** (`SUPUESTO`, a validar con el dueño): programa de **clientes fundadores** (precio fijo 12 meses, piloto sin costo, influencia en el roadmap) con fecha de arranque comprometida; mientras tanto, el cliente sigue con su método actual y documenta su transición. La STPS no ha publicado sus disposiciones y anunció adopción gradual empezando por grandes y medianas. Por D44, los segmentos de entrada son las pymes (a las que la gradualidad daría más tiempo) y las empresas que quieran adelantarse con un piloto; la estrategia se reevalúa en el punto de control de §2.8.

### 2.5 Estrategia de piloto

| Aspecto | Propuesta |
|---|---|
| Perfil | 2–4 empresas medianas o pymes formales (S1/S2/S4 de 02 §3.1), 50–300 trabajadores cada una, ≤ 1,000 en total; al menos una con personal de campo/viajero, una con equipo híbrido de oficina y una multisitio con smartphones |
| Excluidas en la primera ola | Plantas sin smartphones (requieren kiosco compartido, BLK-F2-002) y grupos grandes que exigen SSO/API (F4). Entran en la segunda ola, tras H3 |
| Anillo 0 (desde H1, ~marzo) | Tenant interno en `staging` con identidades ficticias operado por el dueño y voluntarios en dispositivos reales (offline en carretera, gama baja, cambios de zona). Las ubicaciones reales de quien prueba se tratan con su consentimiento y se purgan (SEC-053: sin datos productivos fuera de producción) |
| Anillo 1 (pilotos) | Producción, *feature flags* por tenant, liberaciones semanales, OTA escalonada 5 % → 25 % → 100 % (05 §15.3) |
| Preparación (semana del 26-abr) | Convenio y aviso revisados por abogado; importación de plantilla; configuración de centros, geocercas, horarios y reglas; capacitación de RH (2 h) y de trabajadores (video de 5 min + guía impresa con código QR de activación) |
| Operación en paralelo (3-may → 28-may) | El método actual del cliente sigue siendo el oficial; se compara diariamente; defectos con severidad P1–P3 (RNF-030) |
| Corte (~31-may) | Cuando se cumplen los criterios de salida del piloto, el sistema pasa a ser el registro oficial del cliente |
| Criterios de salida del piloto (hacia GA) | ≥ 4 semanas como registro oficial; 0 marcajes perdidos (conciliación cliente–servidor); 0 discrepancias de integridad; ≥ 95 % de marcajes `Valid` tras ajustar reglas; revisión de marcajes con mediana < 24 h; ≥ 90 % de trabajadores con convenio aceptado; SUS ≥ 75 (RNF-020); exportación verificada con `jornada-verify` por el abogado del cliente; simulacro de requerimiento resuelto en ≤ 1 día hábil (11 §6); ingresos anuales previstos contrastados con el umbral de QuestPDF Community (US$ 1 M, 05 A-07): si se superan, licencia Professional antes de GA |
| Si la STPS publica durante el piloto | Se ejecuta BLK-F3-012 (adecuación STPS, §6) con prioridad sobre F2/F3; los pilotos reciben la versión primero |

### 2.6 Detalle por fase

#### F0 — Fundaciones (16-nov → 18-dic-2026)
- **Objetivo:** que cualquier bloque posterior se implemente sobre una base segura, multi-tenant y desplegable, y que el riesgo técnico mayor (módulo nativo) esté resuelto o con plan B.
- **Criterio de salida:** ver §5.3 (gate F0).
- **Incluye:** RNF-022 (base), RNF-025, RNF-029; SEC-002, 003, 004, 005 (marco append-only), 023, 024, 026, 027, 028, 029, 030, 031, 032, 036, 037, 038, 047, 050, 053, 059; PRV-002, 014 (verificación estática), 030 (política de ubicaciones permitidas); ADR-001, 002, 008, 009, 011, 012, 015, 016, 017.
- **Riesgos:** spike nativo sin éxito (RT-05) → plan B en BLK-F0-002; SKU no disponible o sin zonas en Mexico Central (RT-01) → alternativas de 05 §19.1; retraso en cuentas de tiendas (requieren número D-U-N-S) → iniciarlas el día 1; sobreingeniería del andamiaje → límite de 3 días por bloque.

#### F1 — MVP núcleo de cumplimiento (21-dic-2026 → 23-abr-2027)
- **Objetivo:** el registro electrónico de jornada con valor probatorio (D20): marcaje verificable en todas las modalidades, integridad verificable por terceros, correcciones acordadas, convenio, resumen semanal, exportación para la autoridad y reportes básicos.
- **Criterio de salida:** ver §5.3 (gate F1 = listo para piloto).
- **Incluye:** RF-MAR-001…010, 012…014, 016, 017 · RF-VER-001…004, 008…014 · RF-MOD-001, 002, 006, 009 · RF-TUR-001, 002, 005, 006, 008, 009, 010, 012 (parámetro), 013 · RF-COR-001…005, 007, 009 · RF-ADM-001…009 (009: solo jefe directo), 011…014, 015 (parcial), 016, 017 · RF-AUT-001…006 · RF-REP-001, 003, 006, 010, 011, 012 · RF-NOT-001…003 (subconjunto) · RF-PLT-001 (alta asistida), 008 · NRM-001…012, 014…016, 018, 019, 051, 057, 058 · todas las RN marcadas `MVP-N` en 03 §14 · SEC-005…007, 009, 011…018, 020…022, 034, 035, 039, 041, 043…046, 051 (acotado), 054, 055 · PRV-001, 004…007, 014…017, 018…021 (procedimiento ARCO **manual**, BLK-F1-033), 019, 022, 025 (legal hold mínimo, BLK-F1-033), 029, 032, 034…037 · RF-AUT-008 (mínimo) · UX de la ola O1 de 09 §5.0 salvo UX-062…064 (kiosco compartido) y la justificación de UX-022.
- **Riesgos:** tamaño (33 bloques) → orden por ruta crítica (§2.7) y recorte explícito si al 12-mar hay más de 2 semanas de atraso (candidatos a pasar a F2: BLK-F1-024 kiosco QR, BLK-F1-028 resumen semanal; nunca la cadena, las correcciones ni la exportación); calidad de frontend; defectos offline en gama baja; hallazgos del pentest; rechazo en tiendas; convenio sin validación legal (PA-02).

#### F2 — Gestión de incidencias (26-abr → 11-jun-2027)
- **Objetivo:** el resto del MVP de 02 §6.1: incidencias, vacaciones, ausencias, horas extra, turnos avanzados, viajes, notificaciones completas, kiosco compartido, retención y legal hold.
- **Incluye:** RF-MAR-011, 015 · RF-VER-005 · RF-MOD-003…005, 007, 008 · RF-TUR-003, 004, 007 · RF-INC-001…012 · RF-VAC-001…012 · RF-AUS-001…010 · RF-HEX-001…008 · RF-COR-006 · RF-NOT-004…008 · RF-ADM-009 (rutas), 010, 015 (resto), 018 · RF-AUT-008 (UI completa de legal hold; el mínimo está en F1, D28) · NRM-020…050, 053 · RN `MVP` de 03 §3–§7, §10–§11 · PRV-015 (ejecución), 023…025, 028 · SEC-019 (guía).
- **Riesgos:** el soporte del piloto reduce capacidad (V-4); interpretaciones legales abiertas (03 P-01…P-08) → parámetros con valor por defecto y validación de abogado antes de BLK-F2-011; plazo duro de retención (selfies y coordenadas a 90 días).

#### F3 — Reportes completos, exportaciones y endurecimiento (14-jun → 30-jul-2027)
- **Objetivo:** cerrar el MVP completo y llegar a GA: nómina, reportes de 04, ARCO y baja de tenant, plataforma comercial, rendimiento y seguridad a escala.
- **Incluye:** RF-COR-008 · RF-INT-001…003 · RF-REP-002, 004, 005, 007…009, 014 · RF-PLT-001 (autoservicio), 002…007 · NRM-032, 055, 056 · PRV-018…021 (automatización del procedimiento manual de F1), 026, 027, 033 · D43 (copia de custodia, BLK-F3-013) · SEC-001, 042, 046, 048, 051 (completo), 052 · verificación de RNF-001…031.
- **Riesgos:** layouts de nómina sin documentación oficial (02 S-12) → validar con archivos reales de pilotos; techo de General Purpose (D23) → disparadores de migración en BLK-F4-006; proveedor de cobro y CFDI.

#### F4 — Fase 2 del producto (desde ago-2027)
- **Objetivo:** capacidades premium y para grandes empresas.
- **Incluye:** RF-VER-006, 007 · RF-MAR-018 · RF-TUR-011 · RF-INT-004…007 · RF-AUT-007 · RF-REP-013 · RF-PLT-004 (CFDI automático) · NRM-013, 017, 052, 059 (parcial en F3), 060 · SEC-008, 010, 025, 033, 040, 049 (solo si se aprueba salir de México), 056, 057 · PRV-008…013, 038.
- **Riesgos:** aprobación de Azure AI Face (RR-01); complejidad de SSO; costo de Service Bus Premium (05 §9.1).

### 2.7 Ruta crítica de F0–F1

```mermaid
flowchart LR
  F0001[F0-001 repo+CI] --> F0003[F0-003 esqueleto] --> F0004[F0-004 RLS] --> F0005[F0-005 outbox/jobs]
  F0004 --> F0006[F0-006 identidad] --> F0007[F0-007 autorización]
  F0001 --> F0002[F0-002 spike nativo] --> F0011[F0-011 móvil base]
  F0001 --> F0008[F0-008 IaC] --> F0009[F0-009 CD]
  F0006 --> F0010[F0-010 web base] --> F0012[F0-012 esqueleto caminante]
  F0009 --> F0012
  F0012 --> F1001[F1-001 catálogo] & F1002[F1-002 organización] & F1003[F1-003 cadena]
  F1002 --> F1004[F1-004 horarios] --> F1005[F1-005 reglas] --> F1006[F1-006 marcaje API]
  F1003 --> F1006 --> F1007[F1-007 web+IP]
  F1006 --> F1010[F1-010 geocercas] --> F1012[F1-012 app en línea]
  F0011 --> F1011[F1-011 dispositivo] --> F1012 --> F1013[F1-013 sync servidor] --> F1014[F1-014 cola cliente]
  F1003 --> F1015[F1-015 anclaje WORM]
  F1006 --> F1016[F1-016 cálculo] --> F1017[F1-017 recálculo] --> F1019[F1-019 correcciones] --> F1022[F1-022 pantallas]
  F1019 --> F1028[F1-028 resumen semanal]
  F1017 --> F1029[F1-029 exportación] --> F1030[F1-030 paquete] --> F1031[F1-031 verificador]
  F1015 --> F1030
  F1031 --> F1033[F1-033 pre-piloto]
```

---

### 2.8 Estrategia comercial 2027 y punto de control STPS (D44, auditoría A-13)

- **Lo que se sabe:** la obligación de registrar existe desde el 1-ene-2027, pero las disposiciones de la STPS (ámbito, excepciones y gradualidad) no se han publicado; se esperan en la primera quincena de diciembre de 2026, sin fecha oficial. Este plan **no** tendrá producto para clientes el 1-ene-2027 (§2.4).
- **Decisión del dueño (D44):** mantener el calendario de calidad (piloto ~mayo, GA ~agosto) en lugar de forzar una versión mínima para enero.
- **Segmentos de entrada (hipótesis comercial, no plazo legal):** (1) pymes formales, a las que la gradualidad *anunciada* podría dar más tiempo (al 13-nov-2026 no hay excepción ni plazo oficial publicado; ningún material comercial lo presenta como plazo legal); (2) empresas medianas que quieran adelantarse como clientes fundadores del piloto. Los grupos grandes que necesiten SSO o API quedan para F4.
- **Método transitorio de los clientes tempranos:** hasta su corte (§2.5), cada cliente sigue con su método actual (reloj checador, registro en papel o en hoja de cálculo) y lo documenta; Jornada le entrega una guía de transición y, en la operación en paralelo, la comparación diaria. Ningún material comercial afirma que el producto está listo antes del gate F1.
- **Punto de control obligatorio (al publicarse las disposiciones):** en ≤ 5 días hábiles desde la publicación en el DOF, el dueño revisa con este documento y con 01: (a) quién queda obligado y desde cuándo (por tamaño, sector o régimen); (b) si cambia el alcance de F1 (p. ej. un formato oficial, un plazo de entrega o un medio de verificación exigido); (c) si conviene adelantar o recortar bloques o cambiar segmentos; (d) el calendario. El resultado se registra como fila `D##` en el README y, si cambia el alcance, activa BLK-F3-012 (§6) con prioridad.
- **Escenarios previstos:** si la STPS da a las pymes plazo hasta 2028 o después → se confirma el calendario y se refuerza el segmento pyme; si exige formato o medio concreto desde enero a todos → se evalúa una versión recortada (registro + correcciones + exportación) solo si el abogado confirma que es defendible, sin saltarse el pentest ni el anclaje WORM.

### 2.9 Reordenamiento por la resolución del 10-dic-2026 (D54–D63)

La resolución técnica consolidada del 10-dic-2026 (README §1.3, D54–D63) reordena el trabajo restante sin saltarse dependencias técnicas ni compuertas normativas. **El orden de la tabla es una prioridad preferente, no una barrera serial** (resolución delegada del dueño del 12-dic-2026, PR #334): cualquier parte cuyos «Depende de» (§3) ya se cumplan puede adelantarse aunque un paso anterior siga abierto, y los «Depende de» mandan sobre el orden: si un bloque de un paso depende de otro de un paso posterior, ese otro se adelanta, como BLK-F1-021 en el paso 4. La tabla nombra todo bloque pendiente que sea requisito del paso 8 o del gate F1 → Piloto (§5.3), y la columna «Condición» da sus dependencias reales.

| Orden | Entrega | Bloques | Condición |
|---:|---|---|---|
| 1 | Regularización normativa | PR de documentación (D54–D63, H-006, este plan, 07 y ADR) | Los fusiona el dueño; ratifican las decisiones |
| 2 | Cierre parcial de reportes | BLK-F1-032 (D54) | Sin acreditar RF-REP-001, 006 y 012 CA1. El cierre parcial no espera a BLK-F1-021 ni a BLK-F1-029: solo la exportación asíncrona los requiere (paso 8) |
| 3 | Privacidad y retención | BLK-F1-033 (D56) | Entrega parcial por almacén; ejecución definitiva tras resolver el PR #48. El gate F1 lo exige antes del primer dato real y BLK-F1-034 lo requiere |
| 4 | Motor laboral | BLK-F2-003, BLK-F1-021 (núcleo web, adelantado del paso 6), BLK-F2-004, BLK-F2-011 adelantado (H-002, P0), BLK-F2-005, BLK-F2-010, BLK-F1-028, en ese orden de preferencia | Respeta los «Depende de»: BLK-F2-004 y BLK-F1-028 requieren BLK-F1-021, BLK-F2-005 y BLK-F2-011 requieren BLK-F2-003 y BLK-F2-004, y BLK-F2-010 requiere BLK-F2-004 y BLK-F2-005; BLK-F1-028 puede empezar en cuanto exista el núcleo de BLK-F1-021. BLK-F2-005 y BLK-F2-011 aportan las capacidades que faltan a RF-REP-001 CA1 y RF-REP-006 CA1 (D54), pero esos CA se acreditan al comprobar el caso completo en los reportes con sus pruebas originales, no al fusionar los bloques. Reglas de RN-026, RN-027 y RN-071 según el dictamen (H-001, README §4.1 pregunta 11): el desarrollo y las pruebas sintéticas no lo esperan, pero ningún cálculo afectado se libera con datos reales sin él (gate F1 → Piloto) |
| 5 | Importación | BLK-F1-009 (D57) | Carga por la API y política WAF por ruta; no espera a la app ni a los canales externos (paso 9) |
| 6 | Notificaciones web | El escalamiento de BLK-F1-017 (D59): `MissingPunchEscalatedV1`, su consumidor en BLK-F1-021 y la conciliación histórica | Requiere el núcleo de BLK-F1-021 (paso 4); sin push ni app |
| 7 | Web y backend sin la app (D60) | BLK-F1-022, BLK-F1-026 (sin la selfie del `EvidencePanel`), BLK-F1-027 (sin la caché offline de la app; constancia PDF condicionada a D62), núcleo de backend de BLK-F1-024 (sin la app kiosco) | Prioridad preferente para sus partes web y de backend, no barrera: cada una empieza en cuanto se cumplen sus dependencias reales. BLK-F1-022 requiere BLK-F1-021 (paso 4); BLK-F1-024 (núcleo), 026 y 027 solo requieren lo ya fusionado de BLK-F1-017, 018 y 019 y pueden empezar desde ya. BLK-F1-034 los exige |
| 8 | Exportaciones y evidencia | BLK-F1-029 (lo que falta: XLSX con MiniExcel y PDF condicionado a su licencia, D62), BLK-F1-032 (exportación asíncrona), BLK-F1-015 (D61), BLK-F1-030, BLK-F1-031 | La exportación asíncrona de BLK-F1-032 requiere BLK-F1-021 (paso 4, aviso web) y BLK-F1-029 (`ExportJob`, `GenerateExportJob`, Blob privado y descarga); sus archivos XLSX y PDF, además, la parte de XLSX y PDF de BLK-F1-029 (el XLSX no espera a QuestPDF). BLK-F1-030 requiere BLK-F1-029 y BLK-F1-015, y BLK-F1-031 requiere BLK-F1-030. Se adelanta lo independiente |
| 9 | Integraciones externas y app | Correo y SMS (D58); BLK-F0-002 (spike del PR #3, reactivado por D60) y la parte con dispositivos de BLK-F0-011; BLK-F1-011…014, 023, 025 y la app kiosco de BLK-F1-024 (D60); con ellas se acreditan las partes móviles de BLK-F1-021, 022, 026 y 027 y las de los demás bloques adelantados sin la app | En paralelo desde que existan cuentas (las aprovisiona el dueño); no bloquean web ni backend. BLK-F1-011 requiere BLK-F0-002, BLK-F0-011 y BLK-F1-006; BLK-F1-012 y 013 requieren BLK-F1-011; BLK-F1-014 requiere 012 y 013; BLK-F1-023 requiere 014; la app kiosco de BLK-F1-024 requiere 012; BLK-F1-025 requiere 023 y 024 |
| 10 | Validación en staging | Lo pendiente de BLK-F0-008, BLK-F0-009 y BLK-F0-012 que necesita la suscripción de Azure (despliegue por pipeline y E2E contra `dev`), la validación en `staging` de BLK-F1-015 (inmutabilidad real, D61) y de los simulacros de BLK-F1-033 (TST-098, D56), y BLK-F1-034 | `staging` se prepara **en paralelo** desde ya, sin esperar a los pasos anteriores; los gates definitivos van antes del piloto. BLK-F1-034 exige todos los bloques F1 (incluidos los de los pasos 7 a 9) y en particular BLK-F1-033; el gate F1 → Piloto exige además el dictamen de H-001 antes de liberar con datos reales el cálculo laboral afectado |

**Partes pendientes de bloques ya avanzados que el gate F1 también exige** (según sus notas de `docs/development/`): el aviso a los tenants de BLK-F1-001 (llega con BLK-F1-021), el primer `TenantAdmin` del alta asistida de BLK-F1-002, el domicilio de teletrabajo de BLK-F1-004 (RF-MOD-006) y el resto de UX-096 de BLK-F1-005 (los valores de política con la confirmación de impacto). Esperan una decisión del dueño o un bloque de la tabla y se retoman en cuanto se resuelvan, sin esperar a un paso.

**Dependencias que se relajan (D60):** BLK-F1-021 ya no espera a BLK-F1-011 (solo el push); BLK-F1-026 ya no espera a BLK-F1-023 (solo la selfie del `EvidencePanel`); BLK-F1-027 ya no espera a BLK-F1-014 (solo la caché offline de la app); el núcleo de backend de BLK-F1-024 no espera a BLK-F1-012 (la app kiosco sí). En cada bloque, la parte móvil se acredita cuando exista la app; la parte web y de backend, al terminarla. Ninguna parte se da por terminada sin su evidencia: lo validado solo en CI (Azurite, Testcontainers) no acredita lo que exige staging (D56, D61).

## 3. Catálogo de bloques

### 3.0 Convenciones del catálogo

- **ID:** `BLK-<FASE>-###`, numerado en el **orden de ejecución recomendado** dentro de la fase. Una dependencia apunta siempre a un bloque con merge en `main`.
- **Tamaño:** `S` (1 día-agente) · `M` (2) · `L` (3, máximo). **Carril:** `back` (backend), `infra`, `web`, `móvil`, `mixto` (toca más de un carril; se parte si el agente lo pide).
- **"Implementa"** cita los IDs del documento dueño; ENT/API se citan por documento (`06`, `07`) y nombre del glosario de 02 §7.
- **"Terminado cuando"** se suma siempre a la definición de terminado común (§4.2, sección 8) y a los gates de §5. `TST-###` remite a 11; `CP-##` a 03 §15. "Parcial" indica qué parte del caso cubre el bloque; el resto lo cierra el bloque indicado.
- Todo bloque que agrega tablas, endpoints o almacenes hereda automáticamente las pruebas de cobertura RLS (TST-048), aislamiento por endpoint (TST-050), append-only si aplica (TST-046) y logs sin datos personales (TST-076).

### 3.1 F0 — Fundaciones (12 bloques, 32 puntos)

#### BLK-F0-001 · Monorepo, convenciones para agentes y CI de PR · `L` · infra
- **Objetivo:** que cualquier agente pueda clonar, compilar, probar y abrir un PR Draft siguiendo reglas explícitas.
- **Alcance:** estructura de 05 §3.3 y §15.1 (`Jornada.slnx`, `Directory.Build.props` con net10.0/C# 14/Nullable/TreatWarningsAsErrors, `Directory.Packages.props`, `global.json`; workspace pnpm 10 con Node 24); paquete normativo ya presente en `docs/normative/v0.4/` y la etiqueta real aprobada por el dueño (`{{DOCS_TAG}}`); `tools/check_doc_version.py` en el CI de documentación; `AGENTS.md` (contenido mínimo en §4.1) y `CLAUDE.md` que lo referencia; plantilla de PR (§4.2, sección 9); `CODEOWNERS` (dueño en `db/security/`, `src/Modules/Integrity/`, `src/Hosts/Jornada.Identity/`, `infra/`, `docs/`); `.editorconfig`; Conventional Commits con ID de bloque; protección de rama, *secret scanning* + *push protection*, Dependabot; workflows `ci-backend.yml` (restore, build, pruebas) y `ci-frontend.yml` (install, typecheck, lint) con caché; revisión de seguridad del código por agentes de IA en los PR (D52, con sus excepciones; ya en `claude-code-review.yml`); verificación de paquetes prohibidos (05 §3.4 regla 4); las licencias se revisan por dependencia en el PR, sin escáner en CI (D52, 05 §3.4.1).
- **No incluye:** código de hosts o módulos, despliegues; la revisión semanal de cambios de licencia por IA (`license-watch.yml`, 05 §3.4.1), que va en BLK-F0-009.
- **Implementa:** D9, D10, D24, D52; SEC-037, SEC-050 (SAST por agentes de IA, D52 / SCA), SEC-053 (ramas protegidas); ADR-017.
- **Depende de:** —.
- **Entregables:** repo inicial, workflows, `AGENTS.md`, plantilla de PR, scripts `tools/check_banned_packages.py` y un job de CI que ejecute `docs/normative/v0.4/tools/validate_contracts.py` (que ya incluye `check_refs.py` y `build_matrix.py`) (documentación: 0 referencias rotas y matriz 12 regenerada en cada PR que toque `docs/`), y los *gates* `tools/check_rf_tests.py` (TST-090) y `tools/check_sec_tests.py` (TST-093).
- **Terminado cuando:** un PR de prueba que agrega `MediatR` falla en CI; el CI de un PR vacío tarda ≤ 8 min; un commit con una cadena de conexión es bloqueado por *push protection*; `AGENTS.md` contiene las reglas de §4.1.
- **Riesgos y notas:** no agregar herramientas "por si acaso" (Turborepo, Nx) sin medición; dar de alta **el día 1** las cuentas de organización de Apple Developer y Google Play (requieren D-U-N-S) y la solicitud de Acceso Limitado de Azure AI Face (D11).

#### BLK-F0-002 · Spike: llaves de dispositivo, reloj monotónico, cola cifrada y atestación · `L` (timebox 5 días hábiles) · móvil
- **Objetivo:** reducir el riesgo RT-05/RT-06 antes de construir encima: demostrar en dispositivos reales que la firma offline y la hora confiable funcionan.
- **Alcance:** módulo Expo mínimo `packages/device-keys` (Kotlin + Swift, Expo Modules API) con `generateKey` (P-256 no exportable: StrongBox → TEE en Android; Secure Enclave en iOS), `sign(sha256)` ECDSA, `getPublicKeyJwk`, `keyStorageLevel`, `monotonicNs` (`elapsedRealtimeNanos` / `clock_gettime_nsec_np(CLOCK_MONOTONIC_RAW)`), `bootId`, Key Attestation con *challenge*, Play Integrity (solicitud estándar con `requestHash`), App Attest; `expo-sqlite` con SQLCipher y verificación `PRAGMA cipher_version`; pnpm + Metro en monorepo; prueba de interoperabilidad: un proyecto de pruebas .NET verifica 100 firmas producidas en el dispositivo sobre JCS (formato de firma DER/X9.62 o IEEE P1363: decidir y fijar).
- **No incluye:** UI, sincronización, integración con OpenIddict.
- **Implementa:** ADR-005 (validación); SEC-012, SEC-014, SEC-015, SEC-039 (prueba de concepto); 05 §6.1, §6.3.
- **Depende de:** BLK-F0-001.
- **Entregables:** código del spike (declarar si es reutilizable), **ADR-021 "Resultado del spike de llaves de dispositivo"** (número reservado en 05 §24; ADR-019 y ADR-020 ya existen) con tabla por dispositivo (≥ 2 Android, uno de gama baja sin StrongBox; ≥ 1 iPhone), go/no-go, formato de firma, vectores dorados de firma para pruebas de servidor, decisiones sobre cuota de Play Integrity.
- **Terminado cuando:** con el teléfono en reposo 2 h, el delta monotónico coincide con el reloj de pared ± 2 s; un reinicio se detecta; .NET verifica las 100 firmas y rechaza una alterada; el archivo SQLCipher no se abre sin llave; el camino sin hardware seguro (`WeakKeyStorage`) queda documentado.
- **Riesgos y notas:** si es *no-go* al 4-dic: (a) evaluar módulos OSS existentes con licencia permisiva para llaves en hardware, (b) contratar ≤ 40 h de un especialista nativo, (c) último recurso: llave de software con `WeakKeyStorage` y ventana offline de 24 h para todos (degradación aceptada por ADR). No usar `ProcessInfo.systemUptime` (05 §6.1).

#### BLK-F0-003 · Esqueleto del monolito modular · `L` · back
- **Objetivo:** hosts, *building blocks* y fronteras de módulos verificadas por pruebas.
- **Alcance:** hosts `Jornada.Api`, `Jornada.Identity`, `Jornada.Worker`, `Jornada.DbMigrator`, `compose.yaml` (desarrollo local con Docker Compose: SQL Server 2022 + Azurite; sin .NET Aspire, D53), `Jornada.ServiceDefaults` (OpenTelemetry con Azure Monitor Distro, *health checks*, resiliencia, **redacción** con `[PersonalData]`/`[SensitiveData]` y seudonimización HMAC de IDs); `SharedKernel` (Entity, ValueObject, `Result/Error`, IDs fuertes, `IDomainEvent`); `Application` (despachador propio con *decorators* de validación, transacción, auditoría y métricas; sin MediatR); 10 módulos + `*.Contracts` vacíos con `XModule.cs`; Problem Details RFC 9457 con códigos estables; `TimeProvider` + adaptador `IClock` de NodaTime; OpenAPI 3.1 generado en build a `openapi/v1.json`; `Jornada.ArchitectureTests` con las reglas 1–5 de 05 §3.4.
- **No incluye:** persistencia multi-tenant (BLK-F0-004), identidad.
- **Implementa:** ADR-001, ADR-015 (base); 05 §3.1–§3.5, §14 (1, 5, 8); RNF-022 (base); SEC-047; PRV-002.
- **Depende de:** BLK-F0-001.
- **Entregables:** solución compilable, pruebas de arquitectura, `openapi/v1.json`.
- **Terminado cuando:** las pruebas de arquitectura pasan y fallan con un *fixture* que viola cada regla; `/health` responde; una prueba de logging demuestra que coordenadas, tokens, CURP y correos no aparecen en logs (TST-076, parte base).
- **Riesgos y notas:** mantener el despachador en ~150 líneas; nada de abstracciones genéricas de repositorio.

#### BLK-F0-004 · Persistencia multi-tenant con RLS · `L` · back
- **Objetivo:** aislamiento por tenant en la base de datos que falla cerrado, probado contra SQL Server real.
- **Alcance:** `TenantDbContext`, `ITenantOwned`, filtro con nombre `"Tenant"` de EF Core 10, interceptor de `SaveChanges` que estampa y valida `TenantId`, `TenantSessionContextInterceptor` (`sp_set_session_context … @read_only=1` en cada apertura), `ITenantContext` (`AsyncLocal`), `IUnitOfWork` con conexión y transacción compartidas; `db/security/*.sql` idempotentes (predicado, generador de política por introspección, principales y permisos de 05 §4.4, plantilla `DENY` + trigger `INSTEAD OF UPDATE, DELETE` para tablas append-only, especificación de auditoría SQL); `Jornada.DbMigrator` (migraciones por módulo → scripts de seguridad → **verificación de cobertura RLS** que falla el despliegue); *fixture* Testcontainers SQL Server 2022 compartido.
- **No incluye:** tablas de negocio reales (cada módulo las agrega).
- **Implementa:** ADR-002, ADR-016 (migraciones); 05 §4.1–§4.5, §13.1–§13.3; SEC-002, SEC-004, SEC-005 (marco); RNF-025.
- **Depende de:** BLK-F0-003.
- **Entregables:** infraestructura de persistencia, scripts de seguridad, DbMigrator, tabla de ejemplo append-only con RLS.
- **Terminado cuando:** TST-046 (tabla de ejemplo), TST-048, TST-049 verdes; una tabla nueva sin predicado hace fallar el pipeline; prueba de alternancia de tenants en el mismo *pool* de conexiones sin fuga (TST-051, parte de conexión).
- **Riesgos y notas:** no usar `AddDbContextPool` con interceptores de *scope*; sin vistas indexadas sobre tablas con RLS; ningún principal de aplicación con `ALTER ANY SECURITY POLICY`; paridad Azure SQL ↔ SQL Server 2022 para `SESSION_CONTEXT` y RLS.

#### BLK-F0-005 · Outbox, jobs y contexto de tenant en procesos de fondo · `M` · back
- **Objetivo:** eventos de integración transaccionales y jobs idempotentes que siempre corren dentro de un tenant.
- **Alcance:** `outbox.OutboxMessage` / `InboxMessage`, `IOutbox`, `OutboxDispatcher` (`UPDLOCK, READPAST`, reintentos, *poison* + alerta), `IIntegrationEventTransport`; Hangfire 1.8 en esquema `hangfire` con colas de 05 §9.2 y `TenantJobFilter`; `TenantScope.Begin(tenantId)`; trabajos recurrentes con zona IANA; `api.IdempotencyRecord` + middleware `Idempotency-Key` (05 §14.3).
- **No incluye:** jobs de negocio concretos.
- **Implementa:** ADR-011, ADR-012; 05 §9.1–§9.2, §4.3 (Worker).
- **Depende de:** BLK-F0-004.
- **Terminado cuando:** un comando que hace *rollback* no deja mensaje en el outbox; un consumidor procesa dos veces el mismo mensaje sin efecto doble; un job sin `TenantId` falla; TST-051 completo; misma `Idempotency-Key` con cuerpo distinto → 422.
- **Riesgos y notas:** el dashboard de Hangfire solo en `/ops/jobs` para `PlatformAdmin` (se habilita en F3).

#### BLK-F0-006 · Identidad: OpenIddict, BFF y MFA · `L` · back
- **Objetivo:** proveedor de identidad propio en Mexico Central (D16) con los flujos web y móvil.
- **Alcance:** `Jornada.Identity` con ASP.NET Core Identity + OpenIddict 7 (almacenes EF en esquema `identity`); `User` + `TenantMembership` y selección de tenant (token con un solo `tenant_id`); páginas Razor es-MX de inicio de sesión, recuperación, TOTP y passkeys; contraseña con verificación local de filtradas; BFF en `Jornada.Api` (Code + PKCE, cookie `__Host-jornada`, `X-CSRF`, inactividad 30 min, absoluta 12 h); cliente público móvil (Code + PKCE, *redirect* por App/Universal Link); access 15 min, refresh con rotación y detección de reutilización; reautenticación (`max_age=0`, `insufficient_user_authentication`); certificado de firma desde Key Vault (local: certificado de desarrollo); límites de tasa de inicio de sesión; `ISmsSender` con implementación falsa.
- **No incluye:** códigos de activación (BLK-F1-009), `device_assertion` en refresh (BLK-F1-011), SSO (BLK-F4-003).
- **Implementa:** D16; ADR-008; 05 §8.1–§8.3; SEC-023, SEC-024, SEC-026, SEC-027, SEC-031 (cookies/HSTS en host).
- **Depende de:** BLK-F0-004.
- **Terminado cuando:** E2E Playwright de inicio de sesión web con MFA; reutilizar un refresh revoca la familia (SEC-026 CA); un usuario RH sin MFA no accede (SEC-024 CA); una llamada sin `X-CSRF` es rechazada; TST-053.
- **Riesgos y notas:** usar los valores por defecto de OpenIddict; no implementar flujos no listados (sin *implicit*, sin ROPC).

#### BLK-F0-007 · Autorización por permiso y alcance · `M` · back
- **Objetivo:** denegación por defecto, permisos finos y pruebas generadas que impiden olvidar un endpoint.
- **Alcance:** `PermissionMatrix` estática versionada (roles de 02 §5.2 más `ExecutiveViewer`, D40 → permisos; matriz de 07 §2.3); políticas `RequirePermission` con `FallbackPolicy` de denegación; `IScopeResolver` y `EmployeeScope` con `WhereInScope` (interfaces y dobles de prueba; las tablas de cierre llegan en BLK-F1-002); carga de roles con `HybridCache` 60 s; **generador de pruebas** desde `openapi/v1.json`: (a) todo endpoint tiene entrada en la matriz (SEC-029), (b) todo endpoint con IDs en la ruta entra a la suite de aislamiento (SEC-003).
- **Implementa:** 05 §8.5, §4.5–§4.6; SEC-003, SEC-028, SEC-029; D40 (rol); `ENT-Role`, `ENT-RoleAssignment`.
- **Depende de:** BLK-F0-006.
- **Terminado cuando:** TST-050 corre sobre endpoints de ejemplo; un endpoint nuevo sin entrada en la matriz rompe CI; acceso entre tenants devuelve 404.

#### BLK-F0-008 · IaC Bicep y entornos · `L` · infra
- **Objetivo:** entornos reproducibles en Mexico Central con residencia verificada y costos acotados.
- **Alcance:** `infra/main.bicep` + módulos AVM + `env/{dev,staging,prod}.bicepparam` (prod se despliega en BLK-F1-034); grupo de administración con Azure Policy (*Allowed locations* = `mexicocentral` + `global` solo para DNS y ACS, acceso público deshabilitado, TLS 1.2, diagnósticos obligatorios); VNet y *private endpoints*; App Service Premium v3 (dev: 1 × P0v3); **Azure SQL General Purpose vCore con redundancia de zona** en staging/prod y GP *serverless* en dev (**D23**, sustituye a ADR-010); Storage ZRS; **cuenta WORM** en grupo y *deployment stack* separados con `CanNotDelete` (política de inmutabilidad **bloqueada solo en prod**; en dev/staging, desbloqueada o de 1 día); Key Vault (RBAC, *purge protection*); Log Analytics + App Insights con límite diario; ACR; Application Gateway WAF_v2 solo en staging/prod; credenciales federadas OIDC de GitHub por entorno; presupuestos y alertas de costo; `infra/residency/` con salidas de `az` por servicio (SEC-059); `cd-infra.yml` con *what-if* comentado en el PR y PSRule.
- **No incluye:** despliegue de aplicaciones (BLK-F0-009), prod.
- **Implementa:** D4, D12, D22, D23; ADR-009, ADR-016, ADR-018; 05 §18.1–§18.3, §19.1; SEC-030, SEC-032, SEC-036, SEC-038, SEC-059; PRV-003 (inventario de subencargados versionado en `infra/residency/`), PRV-030.
- **Depende de:** BLK-F0-001.
- **Terminado cuando:** `dev` y `staging` desplegados desde el pipeline; Azure Policy niega un recurso en otra región (prueba); salidas de residencia versionadas; alertas de presupuesto activas; *what-if* limpio en un PR sin cambios.
- **Riesgos y notas:** validar con `az` la redundancia de zona de GP y Pv3 en Mexico Central (RT-01; alternativas en 05 §19.1); `staging` se puede **apagar o destruir** fuera de ventanas de pruebas para ahorrar (WAF y SQL son las partidas mayores).

#### BLK-F0-009 · Entrega continua del backend · `M` · infra
- **Objetivo:** cada merge a `main` llega a `dev`; `staging` con aprobación; migraciones seguras.
- **Alcance:** `cd-backend.yml` (05 §18.4): imágenes con `dotnet publish -t:PublishContainer`, Trivy, *artifact attestations*, ACR, *slot* de staging, `Jornada.DbMigrator` con `jornada_migrator`, *smoke tests*, *swap*; regla **expand/contract** verificada por script (marca operaciones destructivas en migraciones); *rollback* por *swap* inverso; `license-watch.yml` (05 §3.4.1, D52): revisión semanal por IA de cambios de licencia de las dependencias directas, con su script y pruebas (sin bloque propio: cabe en el tamaño `M` y no cambia la capacidad de §2.3).
- **Implementa:** ADR-016; 05 §18.4, §3.4.1; SEC-050, SEC-053.
- **Depende de:** BLK-F0-004, BLK-F0-008.
- **Terminado cuando:** un merge despliega a `dev` sin intervención; una migración con `DropColumn` es marcada y bloqueada; *smoke tests* verdes; *swap* inverso probado; `license-watch.yml` abre un *issue* en una dependencia de prueba cuya licencia cambia a una no permitida (prueba del script sobre respuestas simuladas del registro).

#### BLK-F0-010 · Web base: SPA, sistema de diseño y cliente de API · `L` · web
- **Objetivo:** que los agentes construyan pantallas copiando patrones, no inventándolos (mitigación del punto débil de frontend).
- **Alcance:** `apps/web` (React 19, Vite, TS estricto, React Router 7) servida por `Jornada.Api`; shadcn/ui + Tailwind (09 §2.1); `packages/tokens` (`tokens.json` → `tailwind.css` y `paperTheme.ts`); `packages/ui-web` con los compuestos de 09 §2.4 que el núcleo necesita (`StatusBadge`, `TimeWithZone`, `EmptyState/ErrorState`, `ConfirmWithReasonDialog`, tabla virtualizada con TanStack Table, patrón de formulario RHF + Zod, `PeriodPicker` básico, `ScopeFilterBar` básico); `packages/i18n` es-MX con regla de lint contra cadenas fijas; `packages/api-client` (Orval + *mutator* web con cookie y `X-CSRF`); inicio/cierre de sesión BFF; menú por permiso (09 §3); CSP estricta; Playwright + `@axe-core/playwright`; **página de referencia** (lista + detalle + formulario + estados `E-std` de 09 §2.5) documentada en `apps/web/REFERENCE.md`.
- **Implementa:** D5, D7; ADR-017; 05 §14.12, §15.1–§15.2; 09 §2; RNF-013 (automático), RNF-015; SEC-044.
- **Depende de:** BLK-F0-006.
- **Terminado cuando:** E2E de inicio de sesión; axe sin violaciones *serious/critical* en la página de referencia; CI regenera el cliente y falla si difiere del contrato; capturas de pantalla adjuntas al PR (claro y oscuro, 360 px y 1280 px).
- **Riesgos y notas:** la librería de mapas ya está decidida (ADR-022, D45: MapLibre GL JS + PMTiles propio); se instala en BLK-F1-010, no aquí.

#### BLK-F0-011 · App móvil base · `L` · móvil
- **Objetivo:** app Expo instalable en dispositivos reales con autenticación, almacenamiento seguro y pruebas E2E.
- **Alcance:** `apps/mobile` (Expo SDK 58, *development build*, Expo Router, React Native Paper con tema de `packages/tokens`, i18n); inicio de sesión Code + PKCE con `expo-auth-session` y App/Universal Links; tokens en `expo-secure-store`; *mutator* del cliente (Bearer, `X-App-Version`, manejo de `426`); perfiles EAS `development`/`preview`/`production`; `allowBackup=false`, ayudante `FLAG_SECURE`; integración del módulo `@jornada/device-keys` del spike (sin usarlo aún); configuración OTA (`runtimeVersion: fingerprint`, firma de código) preparada; CI: typecheck, Jest, **verificación estática de permisos** (sin ubicación en segundo plano ni micrófono), Maestro con un flujo de inicio de sesión en emulador Android.
- **Implementa:** D6; 05 §15.3; 09 §2.1 (móvil); PRV-014; SEC-039, SEC-041 (base); RNF-016 (arranque).
- **Depende de:** BLK-F0-002, BLK-F0-006.
- **Terminado cuando:** el *development build* se instala en un Android de gama baja y un iPhone; Maestro de inicio de sesión verde; TST-077 verde; arranque en frío medido en el dispositivo de referencia (registrar valor; meta ≤ 3 s).

#### BLK-F0-012 · Esqueleto caminante: marcaje web mínimo de punta a punta · `M` · mixto
- **Objetivo:** demostrar todas las capas juntas (web → API → SQL con RLS → despliegue → telemetría) antes de construir el dominio.
- **Alcance:** tenant y trabajador de ejemplo por *seed* (solo `dev`), tabla `time.Punch` provisional append-only con RLS, `POST /api/v1/punches` en línea sin verificación, `GET` del día, página web con `PunchButton`, E2E Playwright en CI y contra `dev`, traza visible en App Insights.
- **No incluye:** verificación, cadena de hashes (se agregan en F1; declarar en el PR qué código será reemplazado por BLK-F1-006).
- **Depende de:** BLK-F0-005, BLK-F0-007, BLK-F0-009, BLK-F0-010.
- **Terminado cuando:** E2E verde en CI y contra `dev`; prueba de aislamiento sobre `Punch`; despliegue automático tras merge.

### 3.2 F1 — MVP núcleo de cumplimiento (34 bloques, 94 puntos)

#### BLK-F1-001 · Catálogo normativo versionado · `L` · mixto
- **Objetivo:** todos los límites legales y los parámetros STPS como datos con vigencia, sin desplegar código (02 P-6, D-5).
- **Alcance:** módulo `Platform`: `RegulatoryParameterSet` y parámetros (`key`, `value` JSON, `valid_from/to`, `legal_basis`, `source_ref`, nivel F/M/S/I de 01 §5); resolución por fecha de jornada (`ILegalParameters.Get(key, LocalDate)`); *seed* literal de 01 §5 (jornada máxima 48→40 h 2026–2030, máximos diarios por tipo, topes semanales de extra por año, tabla de vacaciones, licencias, retención mínima, `week_start_day`, `week_crossing_rule`, festivos del art. 74 con reglas fija/n-ésimo lunes/1-oct sexenal/electoral por entidad); parámetros STPS en nulo (`stps_rules_version`, `registration_mandatory_from = 2027-01-01`, bandas, exenciones, campos mínimos, gracia); doble aprobación (*maker-checker*) con nota de fuente; evento de aviso a tenants; cálculos puros RN-240 (exigibilidad por razón social), RN-241 (exenciones solo con `legal_basis`), RN-242, RN-243; validación de mejoras del tenant (RN-221); caché con invalidación ≤ 1 h; UX-121 mínima (lista, nueva versión, aprobar).
- **No incluye:** plantillas de exportación funcionales (BLK-F1-029), políticas de empresa (BLK-F1-005).
- **Implementa:** RF-PLT-008, RF-AUT-006 (almacenamiento), RF-TUR-012 (jornada máxima semanal por año como parámetro); NRM-018, NRM-025, NRM-035, NRM-058; RN-221, RN-222, RN-240…243; RNF-027; UX-121; `ENT-RegulatoryParameterSet`, `ENT-RegulatoryParameter`, `ENT-StatutoryHoliday`, `ENT-AuthorityExportTemplate`; API-Platform (catálogo normativo), API-Admin-Policies (`/legal-parameters`).
- **Depende de:** BLK-F0-012.
- **Terminado cuando:** TST-037 (CP-37), TST-079 (parte de parámetros por fecha, doble aprobación, no empeorar mínimos), TST-017 (parte de `week_crossing_rule`); festivos 2027 = 1-ene, 1-feb, 15-mar, 1-may, 16-sep, 15-nov, 25-dic + 6-jun electoral activable (NRM-035 CA); publicación con vigencia futura aplicada sin despliegue.
- **Riesgos y notas:** **no inventar** valores: si algo no está en 01 §5, dejar el parámetro nulo y escribir `PREGUNTA ABIERTA` en el PR.

#### BLK-F1-002 · Organización y trabajadores: backend · `L` · back
- **Objetivo:** la estructura que da contexto a cada marcaje y el alcance de cada usuario.
- **Alcance:** alta asistida de tenant y primer `TenantAdmin` (endpoint de plataforma); `Employer` (RFC, registros patronales), `WorkSite` (domicilio, zona IANA) con relación n:m; `Department` (árbol + `DepartmentClosure`), `Team` con **membresía múltiple** (D38); `Employee` (sin fecha de nacimiento: solo `Age16Date`/`MajorityDate`, D36) + `Employment` con vigencias (alta, **baja que bloquea el marcaje desde el día siguiente**, reingreso, transferencia con fecha efectiva); adscripción con historial (O-2); `ManagerAssignment` con **un solo jefe directo vigente** e historial, sin ciclos, + `ManagerClosure` (O-5, D38); `RoleAssignment` con alcance y vigencia (Auditor, `ExecutiveViewer` D40); `IScopeResolver` real; `IOrganizationQueries.GetPunchContext(employeeId, instant)`; infraestructura de **cifrado de sobre** (`IFieldEncryptor`, DEK por tenant-año, KEK en Key Vault, AAD, índices ciegos) usada para CURP/RFC/NSS opcionales (08 S-08).
- **No incluye:** `PolicyGroup` y políticas (BLK-F1-005), geocercas (BLK-F1-010), UI (BLK-F1-008), vacaciones proporcionales al dar de baja (F2).
- **Implementa:** RF-ADM-002, 003 (sin geocercas), 005, 006, 009 (jefe directo), 011, 015 (parcial: CA1, CA2); RF-PLT-001 (alta asistida); O-1…O-5; ADR-004 (base); SEC-028, SEC-034; D36, D38, D40; `ENT-Employer`, `ENT-EmployerRegistration`, `ENT-WorkSite`, `ENT-WorkSiteEmployer`, `ENT-Department`, `ENT-Team`, `ENT-Employee`, `ENT-Employment`, `ENT-EmployeeAssignment`, `ENT-ManagerAssignment`, `ENT-RoleAssignment`, `ENT-TenantDataKey`; API-Admin-Organization.
- **Depende de:** BLK-F0-012.
- **Terminado cuando:** RF-ADM-015 CA1/CA2; ciclos de jefes rechazados; segundo jefe vigente rechazado y trabajador en dos equipos (TST-085); alcance "jefe directo" vs "cadena completa" probado; un DBA con `SELECT` ve solo texto cifrado en CURP (SEC-034 CA); TST-080 (parte de transferencias).

#### BLK-F1-003 · Cadena de hashes por trabajador y bitácora encadenada · `L` · back (CODEOWNERS)
- **Objetivo:** que cada hecho probatorio quede encadenado de forma verificable por terceros desde el primer marcaje.
- **Alcance:** módulo `Integrity`: librería canónica JCS restringida en `Jornada.Verifier` (sin dependencias de la plataforma; la reutiliza la CLI); `LedgerEntry`, `ChainHead` con bloqueo `UPDLOCK, ROWLOCK, HOLDLOCK`; `IIntegrityLedger.AppendAsync` dentro de `IUnitOfWork`; génesis y `entryHash` de 05 §5.3; tipos `LedgerEntryType` v1; hash corto base32 de 8 caracteres para comprobantes; **vectores dorados** en `tests/Jornada.Verifier.Tests/vectors/v1/`; verificador Python de referencia (biblioteca estándar) ejecutado en CI contra los vectores; `AuditEntry` append-only con **su propia cadena por tenant** y *decorator* de auditoría (actor, rol, alcance, IP, dispositivo, antes/después enmascarado); API de consulta de bitácora.
- **No incluye:** anclaje diario (BLK-F1-015), CLI empaquetada (BLK-F1-031), pantalla de bitácora (BLK-F1-029).
- **Implementa:** D13 (MVP); ADR-003, ADR-004; 05 §5.2–§5.5, §5.8; NRM-009, NRM-011, NRM-012 (parte); RF-MAR-017 (CA2 vía verificador interno), RF-ADM-017; SEC-005, SEC-006, SEC-045; RNF-023.
- **Depende de:** BLK-F0-012.
- **Terminado cuando:** TST-044, TST-046 (`LedgerEntry`, `AuditEntry`), TST-047; SEC-006 CA (10,000 entradas, alterar un byte → posición exacta); RNF-023 consulta de 30 días ≤ 5 s con datos sintéticos.
- **Riesgos y notas:** la especificación `jornada-ledger/v1` queda **congelada** con este bloque (RT-04); cualquier cambio posterior exige `v:2`, vectores nuevos y ADR. Sin números de punto flotante en la forma canónica.

#### BLK-F1-004 · Horarios, festivos y modalidad base · `L` · mixto
- **Objetivo:** el horario y la modalidad efectivos de cada día, que el marcaje y el cálculo necesitan.
- **Alcance:** módulo `Scheduling`: `WorkSchedule` fijo y semanal variable, comida y descansos con "computa/no computa", días `NonWorkingDay` vs `RestDay` (03 S-03), `HolidayCalendar` desde el catálogo + festivos de empresa, `ScheduleAssignment` con vigencia, clasificación del horario (RN-045 en librería compartida con el cálculo), personal sin horario (RN-044); `WorkModeAssignment` con vigencia, `HybridPattern`, `TeleworkLocation` con *pin* (cifrado); `ISchedulingQueries.GetDayContext(employeeId, date)` → horario efectivo (RN-040, solo fijos/semanales), modalidad efectiva (RN-140 sin viajes ni excepciones), zona de referencia (RN-002 sin viajes); conversión de horas locales a UTC con hora inexistente/ambigua (RN-003); `TzdbUpdateJob` semanal con validación previa (05 §12); UX-095 mínima (crear horario fijo, asignar).
- **No incluye:** rotativos, flexibles, tolerancias, validación completa RN-047 (BLK-F2-003); viajes y excepciones (BLK-F2-006).
- **Implementa:** RF-TUR-001, 002, 005, 006, 008, 009, 010, 013; RF-MOD-001, 002, 006, 009 (zona de referencia); RN-002 (parcial), 003, 040, 041, 044, 045, 140; ADR-015.
- **Depende de:** BLK-F1-001, BLK-F1-002.
- **Terminado cuando:** TST-002 (clasificación de horarios), TST-078 (parte de conversión de horarios en todas las zonas mexicanas), TST-116; RF-TUR-001 y RF-MOD-001/002 CA; cambio de horario fronterizo sin crear ni borrar horas.

#### BLK-F1-005 · Políticas de empresa, grupos y reglas de verificación · `M` · back
- **Objetivo:** que cada trabajador tenga una regla de verificación y políticas efectivas explicables.
- **Alcance:** `PolicyGroup` con prioridad; herencia RN-220 (Tenant → Employer → WorkSite → Team → PolicyGroup → Employee); claves de 03 §12.3 con defaults y validación contra el catálogo (RN-221); `VerificationRule` (canales, grupos Y/O de métodos, requisito de ubicación, variante por tipo de marcaje y modalidad, vigencia, auditoría); "regla efectiva con origen"; evaluación pura RN-141; defaults de privacidad (PRV-016, PRV-037); UX-096 parcial.
- **No incluye:** acción `Block` ante fallas de verificación (no aplica, D18 y 03 C-02): la UI solo oculta canales no permitidos.
- **Implementa:** RF-ADM-012, RF-VER-010, RF-VER-011 (solo `Flag`); RN-141, RN-220, RN-221; PRV-016, PRV-037.
- **Depende de:** BLK-F1-004.
- **Terminado cuando:** RF-VER-010 CA1–CA3; ejemplo de RN-141 ("(QR o geocerca) y selfie" con QR caducado + `Inside` + selfie → `Pass`); conflictos entre dos grupos resueltos por prioridad.

#### BLK-F1-006 · Marcaje en línea: API núcleo · `L` · back
- **Objetivo:** registrar marcajes inmutables, idempotentes y encadenados con la tubería de verificación de 05 §7.1.
- **Alcance:** módulo `TimeTracking`: `Punch` (campos de RN-001), `PunchAttempt`, `PunchStatusChange`, `PunchView`, `EmployeePunchState`, `PunchNote` (D30, suprimible, con compromiso); `RecordPunchCommand` con pasos 1–4, 7 y 8 de 05 §7.1 y puntos de extensión `IMethodEvaluator` / `IRiskSignalDetector`; idempotencia por `(TenantId, ClientPunchId)` y ventana de 60 s del mismo tipo; secuencia y `OutOfSequence` (RF-MAR-004); decisión RN-144 (`Valid`/`UnderReview`/`PunchAttempt`, `InactiveEmployment`); folio legible y huella corta; `GET /api/v1/time`; entradas de ledger `PunchRecorded`/`PunchAttemptRecorded`/`PunchStatusChanged`; outbox `PunchRecordedV1` y `WorkdayInputsChangedV1`; 405 para editar o borrar; partición de *rate limiting* "marcaje en línea" con prioridad máxima. Reemplaza el código provisional de BLK-F0-012.
- **No incluye:** evaluadores concretos (BLK-F1-007, 010, 023, 024), sincronización offline (BLK-F1-013).
- **Implementa:** RF-MAR-001…005, 012 (base), 017; RN-001, RN-021, RN-023, RN-144, RN-180; NRM-001, 004, 005, 009; SEC-011, SEC-013 (en línea); D18, D30; `ENT-Punch`, `ENT-PunchAttempt`, `ENT-PunchStatusChange`, `ENT-PunchView`, `ENT-EmployeePunchState`, `ENT-PunchNote`, `ENT-PunchAnnotation`, `ENT-LedgerEntry`; API-Punches, API-System (`/time`).
- **Depende de:** BLK-F1-003, BLK-F1-005.
- **Terminado cuando:** RF-MAR-001 CA1–CA3, 002 CA1/CA2, 004 CA1/CA2, 005 CA1/CA2, 017 CA1; TST-031 (a); TST-046 sobre las tablas nuevas; p95 ≤ 500 ms en micro-benchmark con Testcontainers (informativo).
- **Riesgos y notas:** índices mínimos en la ruta caliente (05 §13.4); `receivedAt` lo fija la aplicación con `TimeProvider`, nunca la BD.

#### BLK-F1-007 · Portal web del trabajador y verificación web+IP · `M` · mixto
- **Objetivo:** primera rebanada vertical real: un trabajador de oficina o remoto marca desde el navegador con verificación por red.
- **Alcance:** portal del trabajador responsivo (UX-010 y UX-012 en `[WT]`; sin QR ni foto, 09 SUPUESTO-UX-02); `WebIpEvaluator`; `ForwardedHeaders` confiando solo en la subred de Application Gateway; CRUD de `AllowedIpRange` por tenant y centro (sección IP de UX-092); `AnonymizerIp` con base local de ASN (carga mensual por job); geolocalización opcional del navegador detrás de bandera (se activa con BLK-F1-010).
- **Implementa:** RF-MAR-016, RF-VER-009 (CA2 → `UnderReview`, D18); RN-142 (Web+IP); SEC-020; UX-010, UX-012 (web).
- **Depende de:** BLK-F1-006.
- **Terminado cuando:** RF-MAR-016 CA1/CA2, RF-VER-009 CA1/CA2; TST-064; E2E Playwright "registrar entrada y salida web"; axe sin *serious/critical*.

#### BLK-F1-008 · Web de administración de la organización · `L` · web
- **Objetivo:** que RH configure la empresa sin soporte.
- **Alcance:** UX-090 (asistente mínimo: razón social → centro → horario base → invitar), UX-091, UX-092 (datos, zona e IP; sin mapa hasta BLK-F1-010), UX-094 (estructura; rutas de aprobación en F2), UX-077, UX-078, UX-098 (roles y usuarios; acceso asistido en F3); todo con la página de referencia de BLK-F0-010.
- **Implementa:** RF-ADM-001 (mínimo), 002, 003, 005, 006, 011; UX-077, 078, 090, 091, 092, 094, 098.
- **Depende de:** BLK-F1-002, BLK-F1-004, BLK-F1-005.
- **Terminado cuando:** E2E Playwright "crear razón social → centro → trabajador → asignar jefe y rol"; menú por permiso; axe; cadenas i18n; capturas en el PR.

#### BLK-F1-009 · Importación CSV, invitación y activación · `L` · mixto
- **Objetivo:** dar de alta la plantilla de un piloto en minutos y activar trabajadores con o sin correo.
- **Alcance:** importación CSV con validación por fila, reporte de errores e importación parcial (UX-079); códigos de activación (8 caracteres base32 + número de empleado, 7 días, un solo uso) y PDF por lote con QR; invitación por correo (ACS, contenido mínimo, D22/D26) y SMS por `ISmsSender` detrás de bandera (proveedor pendiente, 05 Q-02); OTP 5 min y ≤ 5 intentos; páginas de activación en `Jornada.Identity`; UX-001 en móvil; trabajadores solo de kiosco sin `User` (RF-ADM-006 CA1).
- **Implementa:** RF-ADM-006, 007, 008; 05 §8.4; SEC-027; UX-001, UX-077, UX-079; `ENT-Invitation`, `ENT-ActivationCode`, `ENT-ImportJob`; API-Admin-Organization (`/imports`, invitaciones), API-Session (activación).
- **Depende de:** BLK-F1-002, BLK-F0-011.
- **Terminado cuando:** RF-ADM-007 y RF-ADM-008 CA; importación de 6,500 filas sintéticas sin errores de tiempo de espera; Maestro "activar con código QR"; límites de OTP probados; las pruebas de la importación que fijan la resolución del 10-dic-2026 y las del dueño del 12, 14, 17, 19 y 22-dic-2026 (viñeta siguiente).
- **Resolución del 10-dic-2026 (D57, D58):** el CSV se sube **por la API** con *streaming* a Blob privado (20 MB de archivo, 25 MB de transporte, política WAF por ruta; 07 §1.11), se valida en segundo plano y se confirma sobre la misma versión, reutilizando el lector del CSV con memoria acotada. La resolución delegada del dueño del 12-dic-2026 (PR #336) fija, antes del código, los límites en bytes, la idempotencia, la deduplicación duradera (recibo e identidad de negocio de los movimientos), la reanudación de `Committing`, la limpieza con retención legal y la política `imports` (07 §1.4, §1.7, §1.11; 06 ENT-ImportJob). Se acredita con RF-ADM-007 CA2 (el mismo archivo dos veces no duplica), un archivo de 20 MB y 6,500 trabajadores, archivos inválidos, duplicados y exceso de tamaño (también *chunked* y *multipart* mal formado), carreras (dos subidas del mismo archivo, dos `commit` a la vez), reintentos, desconexión a mitad de la subida (sin blob huérfano), `commit` en la cola `imports` al vencer las 24 h (el `commit` aceptado no expira; si la expiración gana la carrera, `409` sin encolar), `commit` después de las 24 h con `ImportMaintenanceJob` sin correr (`409` sin encolar) y validación que termina después de la expiración (no revive el job), *lease* vencido a mitad de la subida (`ImportMaintenanceJob` ya limpió la reserva, o un reintento tomó la clave: sin `202`, sin `ImportJob` y sin modificar la reserva ni la clave ajenas), reinicio a mitad de la confirmación (se reanuda sin aplicar una fila dos veces), reinicio a mitad de la validación y entrega duplicada de la validación (se retoma desde el principio al vencer su plazo, sin dos validaciones a la vez ni filas duplicadas), una validación que expira mientras corre (su intento termina sin efectos al no encontrar `Validating`, el turno pasa al siguiente job y nunca corren dos validaciones del tenant a la vez), un archivo o una fila que tumban el Worker en cada intento (al agotar las retomas la validación pasa a `Failed`; la confirmación pasa a `Failed` si no tuvo efectos, en los dos modos, y si los tuvo se detiene con `RetriesExhausted`; en todos los casos el turno pasa al siguiente job), dos `commit` del mismo tenant aceptados a la vez (se confirman en el orden de su `AdmissionSequence`, nunca corren juntos, tampoco con dos instancias del Worker, y ninguno se detiene por esperar turno), un job detenido o una validación caída que no detienen las demás importaciones del tenant, y las de la decisión del dueño del 17-dic-2026 sobre la P-04 de 06 §11: dos `commit` en cola (ninguno ocupa el turno hasta que un Worker lo toma de forma atómica y exclusiva), un job detenido y una carga independiente (la carga se valida y se confirma sin esperar; el detenido conserva su lugar en la UQ filtrada, su archivo sigue rechazado con `409 ImportAlreadyExists` y, al reanudarse, no repite efectos), conflicto sobre las mismas claves de negocio con una confirmación anterior detenida con efectos parciales (las filas en conflicto quedan `Isolated` sin efectos, en `ValidOnly` se aplican las demás y en `AllOrNothing` ninguna, y el job se detiene con `KeyConflict` aunque no tenga efectos; reanudado tras reconciliar la anterior, las aplica después de ella, y si el conflicto sigue se vuelve a detener; una reanudación con todas sus filas aún aisladas y sin efectos se detiene otra vez con `KeyConflict`, sin pasar a `Failed`, conserva su precedencia y el archivo sigue rechazado), reanudación concurrente (una reanudación que compite por el turno con otro `commit` en cola, con su turno propio y el mismo modo, y revalida permisos, archivo, filas, versiones y efectos ya aplicados al tomarlo) y caída del Worker con el turno tomado (el turno se retoma al vencer su plazo, sin aplicar una fila dos veces ni liberar el bloqueo de duplicados), las de la decisión del dueño del 19-dic-2026 sobre los conflictos de claves (06 ENT-ImportJob, Turno liberado y conflicto de claves; TST-090, RF-ADM-007 CA2): dos solicitudes `commit` concurrentes del mismo tenant, también con el mismo instante de reloj (las admisiones se serializan y la precedencia coincide con el orden de admisión, no cambia al reanudar ni sigue el turno de ejecución, y nunca ceden una ante la otra en ciclo; cómo se fija, según la decisión del 22-dic-2026, abajo), un conflicto aún presente tras reanudar (las filas vuelven a `Isolated` y el job se detiene otra vez con `KeyConflict`, en `ValidOnly` con las filas independientes aplicadas y en `AllOrNothing` con cero efectos de negocio, conservando el CSV y la deduplicación, con la alerta y el escalamiento de 24 h y 72 h, y sin pasar a `Failed`), la desaparición del conflicto (la anterior llega a `Committed` o `Failed` y la reanudación vuelve a evaluar cada clave con el modo original, revalida el estado de negocio vigente, aplica sin duplicar lo ya aplicado y cierra), un cambio de datos entre la validación y la confirmación (la fila se revalida al aplicarse, también si el job anterior ya terminó: en `ValidOnly` queda como error y el job sigue; en `AllOrNothing` no se aplica ninguna, y el job pasa a `Failed` solo si no quedan filas aisladas), claves iguales en tenants distintos (ni conflicto ni aislamiento) y una caída durante la aplicación (la comprobación del conflicto, la marca de la fila y su efecto se confirman o se revierten juntos, y la retoma no duplica ni pierde filas), las de la decisión del dueño del 22-dic-2026 sobre el orden de admisión (06 ENT-ImportJob, Transiciones y Contador de admisión; TST-090, RF-ADM-007 CA2), que sustituye el orden por `CommitRequestedAtUtc` + `Id`: reloj idéntico o en retroceso entre dos admisiones (`CommitRequestedAtUtc` guarda la hora real, sin incremento artificial aunque se repita o retroceda, y `AdmissionSequence` crece igual), orden inverso de llegada y de toma del bloqueo (la petición que llega primero pero toma el bloqueo `imports:{TenantId}` después recibe la posición mayor), *rollback* de la admisión (el incremento del contador se revierte, ningún otro job gana ni pierde posición y un hueco es válido), un intento rechazado o repetido (`commit` con la misma `Idempotency-Key`, o `409` sobre un job ya admitido: no cambia su `AdmissionSequence`), reanudación (conserva `AdmissionSequence` y `CommitRequestedAtUtc` y renueva solo `QueuedAtUtc`; un job detenido sigue protegiendo sus claves con su posición y suelta el turno), purga del último job del tenant (la siguiente admisión recibe una posición mayor que todas las anteriores, sin `MAX` sobre jobs) y concurrencia entre tenants (contadores independientes, sin esperas ni orden entre tenants); `ValidOnly` y `AllOrNothing` se prueban como fijó la decisión del 19-dic-2026, las de la resolución del dueño del 22-dic-2026 sobre el turno de las confirmaciones (opción A; 06 ENT-ImportJob, Turno por tenant, Orden de toma; TST-090, RF-ADM-007 CA2: entre las confirmaciones en `Committing` que nunca se tomaron, toma el turno primero la de menor `AdmissionSequence`, con la selección y la toma atómicas bajo el bloqueo por tenant; `QueuedAtUtc` queda para diagnóstico y para el turno de las demás clases, y no cambian `CommitRequestedAtUtc` ni las reglas de conflicto real): dos instancias del Worker con relojes invertidos o iguales (la confirmación de `AdmissionSequence` menor toma el turno primero aunque su `QueuedAtUtc` sea mayor o igual), la misma clave en las dos confirmaciones (la de menor secuencia aplica primero y la otra, al tomar el turno después, revalida y aplica sin aislar filas), toma concurrente (dos Workers o una entrega duplicada compiten por el bloqueo: solo uno toma el job seleccionado y el otro termina sin efectos ni reintento), reanudación intercalada (una reanudación entre confirmaciones nunca tomadas conserva su `AdmissionSequence`, toma el turno con su `QueuedAtUtc` sin recuperar prioridad por antigüedad, y las nunca tomadas siguen su orden de secuencia; se mantiene la regla entre clases con las validaciones) y aislamiento por tenant (el orden de toma de un tenant no considera ni espera los jobs ni las secuencias de otro); en todas, el desfase de relojes por sí solo no genera `KeyConflict`, ni detención, ni alerta, ni una reanudación manual, reanudación de un job detenido sin filas aplicadas (hash distinto: termina en `Failed`, sin recibo, y el mismo archivo se puede volver a subir; quien reanuda sin permiso o sin alcance, u otro bloqueo de política o de autoridad: el job se vuelve a detener, nunca `Failed`, 06 ENT-ImportJob, Política vigente; los permisos se revalidan a quien reanuda), `Failed` en ambos modos solo con `AppliedRows = 0` y sin efectos con el `SourceId` del job, comprobado en la misma transacción, detención en `Committing` (motivo, instante y último avance; alerta inmediata y recurrente, escalamiento a las 24 h e intervención con revisión documentada a las 72 h, sin expiración automática), efectos parciales o inciertos (reanudación idempotente con el mismo modo, revalidación de permisos, archivo, filas, versiones y efectos ya aplicados, solicitante original y quien reanuda en la bitácora, reconciliación antes de cerrar; agotar reintentos no deja `Committed`), dos reanudaciones simultáneas con claves distintas y una reanudación mientras corre `ImportCommitJob` (se encola una sola confirmación; la otra petición recibe `409` sin encolar), reanudación con un `mode` distinto del job (`409 InvalidStateTransition` sin encolar; el job sigue detenido con su `CommitMode`), reanudación que limpia `HaltReason` y `HaltedAtUtc` (la alerta deja de sonar) y una nueva detención cuyos plazos cuentan desde ella, limpieza del CSV (retención parcial, consulta fallida que pospone con alerta, job sin filas por archivo ilegible o expirado antes de validarse, con y sin retención legal activa en el tenant: se borra sin ella y con ella se pospone con alerta, limpieza retomada al levantarse la retención, error de Storage con reintentos y alerta al agotarlos, caída entre el borrado y su registro, transferencia de la referencia de la reserva al job y un Worker detenido más que las 24 h de la reserva y los 30 días del job sin que ninguna purga pierda la última referencia al blob), expirar y volver a subir, purga del job y *replay* del mismo archivo (sigue rechazado y no reaplica movimientos), `409` sin datos del job para quien no puede consultarlo, límites de la política `imports` con dos instancias (`429` con `Retry-After`), aislamiento entre tenants y carga concurrente de importaciones con marcajes, midiendo que `punch-online` no se degrade. Incluye la migración de expansión de `api.IdempotencyRecord` (`LeaseUntilUtc` nulo, `RequestHash` nulo con su CK; 06 ENT-IdempotencyRecord) y el ajuste del almacén de idempotencia, que usa `LeaseUntilUtc` cuando no es nulo y, si es nulo, `CreatedAtUtc` más la constante de hoy, con una prueba de que las demás rutas con `Idempotency-Key` se comportan igual que antes. La parte del *multipart* que inspecciona el WAF y los límites efectivos de gateway, App Service y API se verifican en staging (ADR-009); esa evidencia es aparte de la aprobación documental de D57. La revisión de capacidad de la política `imports` (10 subidas por hora por tenant, 2 y 4 en *streaming* por tenant y por instancia, y un turno de validación o confirmación por tenant) se mantiene en staging con la prueba de carga de 05 §20. Correo (ACS) y SMS (Twilio como candidato) quedan detrás de banderas, deshabilitados hasta aprovisionar cuentas; la invitación impresa con QR sigue como alternativa.

#### BLK-F1-010 · Geocercas, ubicación y referencia local · `L` · mixto
- **Objetivo:** verificar ubicación al marcar sin enviar coordenadas fuera de México.
- **Alcance:** mapas según **ADR-022** (MapLibre GL JS, wrapper `@jornada/map`, PMTiles de México en Blob de Mexico Central servido por rangos, CSP limitada al origen propio; prototipo de un día para elegir Terra Draw o `maplibre-gl-draw`; prueba TST-097); `Geofence` versionada (círculo 50–2,000 m, polígono ≤ 50 vértices) y editor web (UX-092 con mapa); `GeofenceEvaluator` (NetTopologySuite, fórmula RN-142, versión vigente a la hora confiable), `FreeLocationEvaluator`; detectores síncronos `MockLocationDetected`, `LowLocationAccuracy`, `ApproximateLocationOnly`; geocodificación inversa **local** con el Marco Geoestadístico del INEGI + tabla municipio → zona IANA (`CaptureTimeZone`, RN-001); `PunchLocation` cifrada con sal, `locationCommitment` (05 §5.3), distancia a 10 m y `RetainUntilUtc` a 90 días (D34); en `Punch` y en la cadena solo resultado y distancia redondeada a 100 m (D34); endpoint GeoJSON de geocercas para la app; bitácora de cambios de geocerca (08 F17).
- **Implementa:** RF-ADM-004, RF-VER-001 (servidor), 002, 003; RN-142; PRV-015 (almacenamiento); SEC-016 (parte); D34; UX-092; `ENT-Geofence`, `ENT-GeofenceVersion`, `ENT-PunchLocation`, `ENT-Municipality`; API-Geofences.
- **Depende de:** BLK-F1-006, BLK-F0-010.
- **Terminado cuando:** RF-VER-002 CA1–CA3, RF-VER-003 CA1/CA2; TST-032 (parte `Outside` → `UnderReview`); TST-061 (bandera `mocked`); prueba que demuestra cero llamadas HTTP salientes durante la geocodificación; el compromiso de ubicación se verifica con la sal.

#### BLK-F1-011 · Vinculación de dispositivo, atestación y refresh ligado · `L` · mixto
- **Objetivo:** que cada marcaje provenga de un dispositivo vinculado con llave no exportable.
- **Alcance:** servidor: `POST /api/v1/devices` (JWK, almacenamiento de llave, atestación), validación de Key Attestation hasta raíces de Google con *challenge* y nivel de seguridad, decodificación de veredictos de Play Integrity con `requestHash`, validación de App Attest; política de dispositivos activos (default 1; aprobación automática con `NewDevice` 24 h o por RH); revocación; *handler* de OpenIddict que exige `device_assertion` en cada refresh (05 §8.2); `WeakKeyStorage`; `DeviceIntegrityFailed`. Cliente: `@jornada/device-keys` productivo (API estable, pruebas nativas), UX-006, cambio de dispositivo (RF-VER-013 CA1).
- **Implementa:** RF-VER-013; SEC-012, SEC-015, SEC-022, SEC-026 (refresh ligado); ADR-005, ADR-008; UX-006; `ENT-EmployeeDevice`, `ENT-OpenIddictStore`; API-Devices.
- **Depende de:** BLK-F0-002, BLK-F0-011, BLK-F1-006.
- **Terminado cuando:** RF-VER-013 CA1; un refresh token copiado a otro dispositivo es rechazado; emulador o app reempaquetada → `DeviceIntegrityFailed` (TST-065, parte); límite de 1 dispositivo aplicado.
- **Riesgos y notas:** cuota de Play Integrity: solicitar ampliación antes del piloto (SEC-055).

#### BLK-F1-012 · App móvil: marcaje en línea con ubicación y QR · `L` · móvil
- **Objetivo:** el flujo principal del trabajador (≤ 3 toques, ≤ 5 s) con sobre firmado desde el inicio.
- **Alcance:** UX-004 (`PrePermissionSheet`), UX-010 (estados y `PunchButton` anti doble toque), UX-011 (lectura de QR con `expo-camera`; la validación del QR llega en BLK-F1-024), UX-012 (resultado y comprobante); lectura GPS con timeout 15 s y precisión objetivo; pista de geocerca offline solo para UX; sobre v1 firmado (05 §6.2) también en línea; `TimeWithZone`; *build* interno en TestFlight y Play *internal testing*.
- **Implementa:** RF-MAR-001, 002, 003 (si la política exige pausas), 004; RF-VER-001 (cliente); RNF-020; UX-004, 010, 011, 012; API-Me (`/me/punch-context`), API-Punches.
- **Depende de:** BLK-F1-010, BLK-F1-011.
- **Terminado cuando:** RF-VER-001 CA1–CA3; Maestro con ubicación simulada dentro y fuera de geocerca; tiempo de marcaje medido en el dispositivo de referencia; TST-077 en *build* de release.

#### BLK-F1-013 · Sincronización offline: servidor · `L` · back
- **Objetivo:** aceptar lotes de marcajes offline firmados sin perder ni duplicar, con hora confiable y señales. (Prompt completo de ejemplo en §4.3.)
- **Alcance:** `POST /api/v1/sync/punches` (≤ 50, FIFO por `deviceSeq`); verificación ECDSA sobre JCS; identidad por vinculación del dispositivo (vínculo y revocación según RN-151); idempotencia; `TrustedTimestamp` (RN-007) como función pura; señales `ClockSkewExceeded`, `TimeUnverifiable`, `OfflineDelayExceeded` (ventana D25: 72 h, máx. 168 h; 24 h con `WeakKeyStorage`), `SequenceGap`, `DeviceRevokedAfterCapture` (catálogo de 06 §3.6.1); rechazos solo criptográficos o de identidad (`time.RejectedSubmission`); reutiliza la tubería de BLK-F1-006; prioridad de *rate limiting* inferior a la del marcaje en línea; exento de `426` (RNF-028).
- **No incluye:** cola cliente (BLK-F1-014), subida de selfie (BLK-F1-023), evaluación de QR (BLK-F1-024).
- **Implementa:** RF-MAR-006 (CA2), 007 (CA1); RN-007, 008, 023, 024, 144, 180; NRM-004; SEC-011…014; D18, D25; ADR-005; 05 §6.4–§6.6; `ENT-RejectedSubmission`, `ENT-EmployeeDevice`; API-Sync.
- **Depende de:** BLK-F1-006, BLK-F1-010, BLK-F1-011.
- **Terminado cuando:** TST-030 (CP-30), TST-031 (b), TST-054, TST-055, TST-056, TST-057, TST-060; TST-025 y TST-028 (parte de sincronización).
- **Riesgos y notas (precondiciones antes de exponer el *endpoint*; pendientes de formalizar, no son reglas todavía):**
  - **Lectura tolerante de los miembros temporales auxiliares** (`lastSync` incompleto o mal formado, `bootId` y `monotonicNs` de la captura, `timeToken`, fecha del ancla) con un veredicto de evidencia separado. El perfil JCS, la identidad y la autenticidad siguen estrictos, y el JCS y los hashes del árbol recibido no se tocan. Mientras 03, 06 y 07 (con el esquema de 07 §7) no lo formalicen, el lector estricto los rechaza como `MalformedEnvelope`, que no cumple D18; por eso 13c y 13e no exponen esa ruta.
  - **Perfil temporal persistible de `deviceWallClock`:** el perfil de emisión está en 07 §7 (`OffsetDateTime`). Faltan la tolerancia acotada de recepción (hasta 9 decimales y ±18:00), la ruta de revisión para valores que `datetimeoffset` de SQL Server no representa (sin error de SQL ni cambio de lo reclamado; esa ruta no se define aquí) y la comprobación de `ClaimedTimeJcs` ≤ 2,000 bytes antes de aceptar; todo antes de 13d. Sin una ruta segura, esa gramática no se habilita.
  - **`breakType` en una cola ya firmada:** la regla de guardado está en 06 `CK_Punch_BreakType` y 07 §7 (un `BreakStart` sin tipo se conserva sin clasificar y sin tipo inventado; en otro tipo, `breakType` efectivo nulo y revisión forzada). Su efecto en el cálculo lo decidió el dueño el 28-dic-2026 (03 RN-026, «Pausa sin clasificar»): ni se descuenta ni se acredita. La alineación del cálculo de BLK-F1-016 (que hoy, en `main`, la liga a la pausa programada que traslapa y sin liga la descuenta) está formalizada en 03 RN-026 y en BLK-F1-016: reserva de la pausa programada sin descuento, `Provisional` con su causa, rótulo «pausa sin clasificar, cálculo provisional» y sin revisión del marcaje; el cálculo anterior se conserva versionado (`CalculationVersion`). 13e no se expone antes de que se fusione el código de esa alineación (BLK-F1-016, «Riesgos y notas»).
  - **Validación del envío (13c; reglas en 03, 05, 06 y 07):** antes de exponer el *endpoint*, 13d y 13e cumplen estas precondiciones, cada una con sus pruebas. Son recomendaciones técnicas del 27-dic-2026 (#563); lo que cambie el contrato lo ratifica el dueño.
    1. **Tenant:** los dispositivos se cargan solo con el tenant del canal, sin consulta privilegiada; un dispositivo desconocido, uno de otro tenant y un *token* sin expediente no se distinguen en la respuesta.
    2. **Token de otro usuario:** un `outcome` no terminal y explícito (por ejemplo `AuthorizationRequired`, en una versión compatible del contrato), sin acuse, sin datos del vínculo y sin `Punch`, `PunchAttempt` ni `RejectedSubmission`. El cliente conserva el elemento, pausa el lote FIFO sin reintentos ilimitados y pide reautenticarse en la cuenta vinculada o una recuperación autorizada. Si la autorización se puede negar antes de inspeccionar los elementos, se prefiere una negación genérica del lote. `RetryLater` solo sirve de puente controlado: la ruta no se expone hasta que los clientes antiguos y nuevos pausen y recuperen sin borrar. Pruebas: lote mixto, reenvío, cuenta ajena, cierre y nuevo inicio de sesión, actualización y cliente antiguo.
    3. **Vínculo y revocación:** la tabla de RN-151, con alerta para el vínculo posterior a la recepción; ningún intento por revocación sin la regla ratificada.
    4. **Causas de revisión forzada (RN-144):** el conjunto cerrado y versionado de causas se guarda como parte del hecho de decisión, atómico con el `Punch`, el ledger y el estado inicial. `PunchView` proyecta las activas, y un `StatusReasonCode` mutable no es la fuente. Resolver o revalidar agrega un hecho que cierra una causa concreta (actor, evidencia, instante), sin tocar el JCS ni las otras causas. El ledger las lleva con una adición versionada, sin cambiar `jornada-ledger/v1`. El trabajador ve la categoría existente (`TimeNotVerified`, `DeviceNotVerified`, etc.) con instrucciones; RR. HH. con alcance ve las causas, nunca secretos ni heurísticas. Pruebas: dos causas a la vez, una revalidación, reenvío, proyección retrasada, ARCO y exportación, otro tenant.
    5. **Zona y políticas:** la zona sigue el orden de RN-001. La ventana y los umbrales de revisión de la captura usan la versión histórica de la política (03 §12.3); la autorización, el canal y la credencial se juzgan al recibir; los topes absolutos y la revisión forzada nunca se relajan. Sin versión resoluble: causa cerrada propuesta `PolicyVersionUnresolved` (no es señal), `UnderReview` y sin promoción automática; si el hecho no se puede construir, `RetryLater` con alerta y la cola intacta. Pruebas: cambio de política, de zona y de adscripción entre captura y recepción, en los límites, sin versión y con la versión restaurada.
    6. **Secuencia e idempotencia (05 §6.2):** evidencia mínima para los intentos, `deviceSeq` (nulo o en 0..2^53−1) y la época del vínculo en el hecho atribuible o en una proyección *append-only* ligada al intento, con un índice por tenant, dispositivo, época y secuencia que nunca es único. Un `deviceSeq` heredado nulo es desconocido, no 0. El máximo, la repetición y su auditoría van en la misma transacción serializada por dispositivo, contra marcajes e intentos. Si esa evidencia se difiere, se documenta la limitación y no se acredita la prueba completa. Pruebas: intento con secuencia mayor, repetición contra un intento, empate en paralelo, reenvío y fallas.
    7. **Drenado del teléfono:** primero, la misma persona autenticada de nuevo, con el vínculo histórico inequívoco y la firma original, sin reactivar la llave. Si perdió el acceso o cambió el titular, una vía de RR. HH. aparte de `/sync/punches`, con alcance por trabajador, dispositivo y periodo, autorización vigente, motivo y evidencia, y el actor real guardado aparte del sujeto del marcaje (sin reinterpretar `RecordedByUserId`). No hay API de recuperación hasta su diseño de permisos, privacidad, pruebas y retención.
    8. **Kiosco:** su camino de sincronización (BLK-F1-024).

    La lectura tolerante de los miembros temporales auxiliares (arriba) sigue siendo condición. La regla de revocación (3) conserva su guarda hasta su ratificación; la pausa sin clasificar ya tiene su regla en RN-026 y su alineación en BLK-F1-016, cuyo código se fusiona antes de 13e.
  - **`captureTz` sin contexto fiable:** RN-001 ya cubre la `captureTz` que no resuelve; queda abierto el caso sin ningún contexto fiable para la zona, que no debe guardar una zona inventada.
  - **`comment` de más de 280 puntos de código** (07 §1.2): la app valida antes de firmar. El vector dorado v095 (comentario de 401 caracteres) sigue siendo criptográficamente válido, pero es un **negativo de contrato** y se conserva inmutable como regresión.
  - **Longitud en puntos de código fuera del sobre v1:** 07 §1.2 la fija solo para el sobre. Extenderla al resto del contrato es una tarea aparte, con revisión de validadores, clientes, columnas `nvarchar` y cotas de bytes de las rutas ya fusionadas y un plan de compatibilidad; ningún caso que no cabe se acepta.
  - **Metadatos y evidencia de las llaves del `timeToken`** (05 §6.5): antes de 13e, el diseño de los metadatos confiables de cada `time-token-v{n}` (intervalo autorizado de emisión, ventana de verificación, estado de compromiso), del margen operativo medido que se suma a los 21 días y de cómo el veredicto y la versión de la llave se ligan a la evidencia del marcaje por una frontera confiable; con las pruebas de rotación de TST-056.
  - **Transición y artefactos:** el detector en línea de BLK-F1-006 compara segundos enteros hasta 13e (RN-008); `openapi/v1.json` se alinea con 07 §7 (patrón de `signature`, descripciones del `timeToken`) cuando 13e exponga el *endpoint*; operación valida en Key Vault la rotación de `time-token-v{n}`, con sus metadatos, antes de 13e; ADR-021, todavía sin fusionar, debe citar la ruta única de vectores `tests/vectors/envelope-v1/` y la firma DER de 8 a 72 bytes.

#### BLK-F1-014 · Cola offline cifrada: cliente · `L` · móvil
- **Objetivo:** cero marcajes perdidos en el dispositivo (P-A1).
- **Alcance:** `packages/offline-queue` (compartido con kiosco): SQLCipher con verificación de `cipher_version` (si falla, la app no opera offline y lo reporta), tablas de 05 §6.3, persistir antes de confirmar en UI, lotes FIFO ≤ 50, disparadores (tras marcar, primer plano, recuperación de red, cada 60 s), *backoff* con *jitter* y `Retry-After`, comprobante provisional, UX-013, bloqueo de cierre de sesión con pendientes, cachés de geocercas, regla efectiva y horario; columna de selfie reservada.
- **Implementa:** RF-MAR-006 (CA1, CA3), RF-MAR-007 (CA2); RNF-007, RNF-008; SEC-039; UX-013; ADR-005; API-Sync.
- **Depende de:** BLK-F1-012, BLK-F1-013.
- **Terminado cuando:** TST-058, TST-059; 50 pendientes enviados en ≤ 60 s (RF-MAR-007 CA2); capacidad de 1,000 marcajes o 14 días probada; Maestro en modo avión (Android) y prueba manual en iPhone.

#### BLK-F1-015 · Raíz Merkle diaria, anclaje WORM y verificación diaria · `L` · back (CODEOWNERS)
- **Resolución del 10-dic-2026 (D61):** se construye ya, según ADR-003 y sin algoritmo alternativo; `VerifyIntegrityJob` es diario más el recorrido completo periódico, con alertas (aquí, la rotación de 1/7 de trabajadores con recálculo completo, que los cubre a todos cada semana); las pruebas con Azurite sirven para desarrollar y no acreditan inmutabilidad: la validación definitiva (política bloqueada, denegación de modificar y borrar, reintentos, discrepancias, permisos, recuperación y verificación independiente) es en staging de Azure.
- **Objetivo:** fecha cierta e inmutabilidad fuera del alcance del DBA.
- **Alcance:** `AnchorDailyRootsJob` (00:10 UTC, cola `critical`, un job por tenant); Merkle RFC 6962 con hojas por razón social–trabajador; `anchor.json` canónico con `prevAnchorSha256` y cabeza de la bitácora; escritura en la cuenta WORM (rutas de 05 §5.6); `integ.DailyAnchor`; anclaje también sin actividad; `VerifyIntegrityJob` (01:00 UTC: entradas del día + 1/7 de trabajadores con recálculo completo + comparación SQL vs WORM) con alerta **P1**.
- **Implementa:** D13; ADR-003; 05 §5.6–§5.7; NRM-012; SEC-007, SEC-009 (interno); RNF-026; `ENT-DailyAnchor`, `ENT-DailyMerkleRoot`, `ENT-AuditChainHead`; API-Integrity.
- **Depende de:** BLK-F1-003, BLK-F0-008.
- **Terminado cuando:** TST-041 (detección ≤ 24 h + alerta), TST-042, TST-043 (en `staging` con cuenta WORM real); re-ejecución idempotente tras matar el Worker a mitad (TST-107, parte); y la validación de D61 en staging de Azure: política bloqueada, denegación de modificar y borrar, reintentos (un reintento de `AnchorDailyRootsJob` sobre un blob inmutable ya escrito es idempotente), discrepancias (una diferencia entre SQL y WORM dispara la alerta P1), permisos, recuperación y verificación independiente.

#### BLK-F1-016 · Cálculo de jornada diaria: motor puro · `L` · back
- **Objetivo:** convertir marcajes vigentes en jornadas correctas y reproducibles.
- **Alcance:** `WorkdayCalculator.Calculate(inputs, ruleSet) → WorkdayResult` puro (sin E/S): fecha de jornada, tramos, pausas computables y no computables, `W_d`, `S_d`, clasificación y `L_d`, banderas RN-031 (incompleta, en revisión, corregida, en disputa, sin convenio, exento), `UnderReview` provisional (RN-030); RN-001…005, 020…022, 024…027, 029…031, 044…046, 140, 162 (valor vigente como entrada), 241 (exento); *fixtures* YAML de casos legales (`tests/fixtures/legal/CP-xx.yaml`, formato en 11 §3.2) y pruebas de propiedades.
- **No incluye:** retardos (BLK-F2-005), extra (BLK-F2-011), ausencias y faltas (BLK-F2-010), alertas RN-028/032 (BLK-F2-011).
- **Implementa:** NRM-001, 003, 006, 019; RF-MAR-008, 009 (cálculo); RN listadas; ADR-015; `ENT-WorkdayRecord` (salida del motor; la persiste BLK-F1-017).
- **Depende de:** BLK-F1-004, BLK-F1-006.
- **Terminado cuando:** TST-001 (parte `W_d`/clasificación), TST-002, TST-003 (parte `W_d`/clasificación), TST-078; cobertura ≥ 90 % líneas y ≥ 85 % ramas en el motor; mutación ≥ 70 % (nocturno, 11 §5.2).
- **Riesgos y notas (alineación con 03 RN-026 «Pausa sin clasificar», decisión del dueño del 28-dic-2026; el diseño es recomendación técnica del asistente autorizado por Eduardo, `registro-de-aprobaciones.md` §3):**
  - **Partes 16a y 16b** (PR #565 y #568, en borrador): la reserva de las pausas programadas pendientes, `ProvisionalMinutes` como unión, `Provisional` con su causa `UnclassifiedBreakPending`, `SegmentsJson`, las dos columnas y `CalculationVersion` 4 y 5 (03 RN-026, RN-027 y RN-031; 06 ENT-WorkdayRecord), la API de jornadas (07 API-Me), el vocabulario de exportación (RN-242), la forma 1 congelada del resumen (RN-169) y ARCO (08 §4.10). El *fixture* CP-01 marca su comida como `Meal` (03 §15).
  - ***Gate*:** #565 y #568 no se fusionan por separado, ni se activa el cálculo como definitivo, antes de que se fusionen los PR de documentación de la regla (#563) y de esta alineación; nada recalcula la historia en masa. H-001 sigue siendo el *gate* jurídico para el uso real.
  - **Partes posteriores (precondiciones, no reglas vigentes):** (1) MET-018: `HT_prov` como unión de los intervalos efectivos pendientes, con un desglose por causa (marcajes en revisión, pausa sin clasificar con `UnclassifiedProvisionalMinutes`, y su intersección), que distingue no disponible de 0, no infiere de totales anteriores y no toca las métricas de riesgo; la duración real no se suma a `HT`. (2) La corrección `ClassifyBreak` (RN-160, propuesta) por D14, RN-161, RN-162 y RN-164, con su PR normativo previo. (3) La forma 2 del resumen semanal (RN-169). (4) `JORNADA-PROPIA` v2 (RN-242), en PR aparte y sin publicarse ni volverse predeterminada sin ratificación. (5) El concepto de nómina `UNCLASSIFIED_BREAK_PENDING` (RN-225, propuesta): versionado, por trabajador, razón social, fecha efectiva y ordinal, con identidad idempotente, estado `PendingClassification`, `amount = null`, un conjunto explícito de pendientes si el receptor solo acepta líneas liquidables y ajustes por RN-224 y RN-225, sin inventar un catálogo del SAT ni financiero. (6) E2E y axe de la web sobre una jornada con pausa sin clasificar.

#### BLK-F1-017 · Proyección de jornada, recálculo y faltantes · `M` · back
- **Objetivo:** mantener `WorkdayRecord` al día ante marcajes tardíos y correcciones, y detectar faltantes sin inventar.
- **Alcance:** `att.RecalcQueue` coalescente, `RecalculateWorkdaysJob`, `WorkdayRecord` versionado (`CalculationVersion`, `RuleSetVersion`), `DailyEmployeeFact` con las medidas del núcleo (las define 04), `MissingPunchDetectionJob` cada 5 min por tenant (RN-025) con evento para notificación, RN-223; escalamiento al vencer `missing_punch_escalation_days` × 24 h exactas (UTC; 48 h con el valor por defecto, política configurable por tenant, 03 §12.3) desde la detección definitiva con `MissingPunchEscalatedV1` y su categoría de enrutamiento (D59): este bloque solo detecta, escala y publica por outbox, y el consumidor web y la conciliación van en BLK-F1-021; `OccurrenceId` en `att.MissingPunch` con migración *expand* y *backfill* determinista (06 ENT-MissingPunch).
- **Implementa:** RF-MAR-008, 009, 010; RN-025, RN-223; ADR-014 (base); D23 (sin réplica de lectura).
- **Depende de:** BLK-F1-016, BLK-F0-005.
- **Terminado cuando:** RF-MAR-010 CA1/CA2; un `ClockOut` offline tardío se une a su jornada (RF-MAR-008 CA1 extremo a extremo); recálculo idempotente; TST-031 (b, sin la parte de retardo); pruebas del escalamiento de RN-025: plazo de `missing_punch_escalation_days` × 24 h exactas en UTC, con el valor por defecto (48 h) y con otro valor de la política del tenant (con 3, no escala a las 48 h y revalida al cumplirse 72 h), el vencimiento distinto de la corrida posterior del job, carreras (dos corridas sobre la misma ocurrencia), traslado de fila, dos faltantes del mismo tipo y día, reinicios y reaperturas, un despliegue con versiones mezcladas (el código anterior traslada y reabre filas sin `OccurrenceId` mientras el escalamiento sigue apagado; tras retirarlo, repetir el *backfill* y encender el escalamiento, cada ocurrencia avisa una sola vez), con un solo `MissingPunchEscalatedV1` por ocurrencia, y una baja que deriva a RH sin omitir el escalamiento.

#### BLK-F1-018 · Señales de riesgo y revisión: backend · `M` · back
- **Objetivo:** detectar posible fraude sin sancionar y resolverlo con decisión humana.
- **Alcance:** **catálogo canónico de señales de 06 §3.6.1** (D35; CK en `time.RiskSignal`) con severidad configurable por tenant salvo `Reject`; `EvidenceWatchdogJob` → `EvidenceNotReceived` (D35); `RiskScore`; detectores asíncronos al consumir `PunchRecordedV1` (`SharedDevice`, `ImpossibleTravel`; `QrTokenReplayed` se agrega en BLK-F1-024); eventos encadenados `PunchSignalAdded` + `PunchStatusChanged`; `PunchReview` (validar, validar en lote, reabrir con motivo, RN-170); recordatorio por SLA; evento de resultado para el trabajador.
- **Implementa:** RF-VER-012, RF-VER-014 (API); RN-143, 144, 170, 180; SEC-021; PRV-022; D35; 08 §6 (F01, F04, F05); `ENT-RiskSignal`, `ENT-PunchStatusChange`; API-PunchReviews.
- **Depende de:** BLK-F1-013, BLK-F1-017.
- **Terminado cuando:** RF-VER-012 CA1/CA2, RF-VER-014 CA1 (API); TST-065, TST-066, TST-082.

#### BLK-F1-019 · Correcciones: dominio y API · `L` · back
- **Objetivo:** corregir sin borrar, con acuerdo del trabajador o disputa visible (D14).
- **Alcance:** agregado `PunchCorrection` con eventos `PunchCorrectionEvent`; tipos y validaciones RN-160 (secuencia simulada, una abierta por marcaje, `ReassignWorkdayDate` ±1); orígenes RN-161 (trabajador → `PendingApproval` con aprobador simple jefe o RH; jefe/RH → `PendingEmployee`; contrapropuesta); evidencia de aceptación (usuario, hora confiable, dispositivo, IP, hash del contenido) y reautenticación configurable; `CorrectionDeadlineJob` (recordatorios −3/−1, `NoResponse`); `EmployerResolved` solo RH con justificación y evidencia; `Withdrawn`; valor vigente RN-162 y banderas `Corrected`/`Disputed`; entradas de ledger; `WorkdayInputsChangedV1`; invalidación desde revisión (RN-170).
- **No incluye:** correcciones masivas (BLK-F2-012), periodos cerrados (BLK-F3-001), rutas multinivel (BLK-F2-004).
- **Implementa:** RF-COR-001…005, 007; RN-160…165, 170, 187; NRM-010; PRV-019; D14; `ENT-PunchCorrection`, `ENT-PunchCorrectionEvent`; API-Corrections (`POST /corrections` no acepta `objectionCaseId`: las correcciones de un caso de objeción entran por `POST /timesheet-objection-cases/{caseId}/corrections`, de BLK-F1-028; D29, ADR-IMP-014, `PA-028-10` opción a).
- **Depende de:** BLK-F1-017, BLK-F1-018.
- **Terminado cuando:** TST-026 (sin la parte de exportación), TST-027, TST-067, TST-068.

#### BLK-F1-020 · Convenio, aviso de privacidad, DPA y consentimientos · `L` · mixto
- **Objetivo:** evidencia del "registro acordado" y cumplimiento de la LFPDPPP desde el primer uso.
- **Alcance:** módulo `Compliance`: `TimeRecordingAgreement` y `PrivacyNotice` versionados por razón social con plantillas editables (variables de métodos, ubicación, selfie, correcciones, resumen semanal), secciones obligatorias de NRM-015 (no se publica si falta alguna), aceptación con evidencia y entrada de ledger `AgreementAccepted`/`ConsentRecorded`, aceptación en papel/CCT/reglamento con documento escaneado, estados RN-168/189 y bandera `NoAgreement`/`NewerVersionPending`, descarga de lo aceptado; contrato de encargo (DPA) del tenant con guardia `DpaNotAccepted` (PRV-001); aviso simplificado antes de cualquier captura (PRV-005); contacto de privacidad obligatorio (PRV-036); UX-002, UX-003, UX-097.
- **Implementa:** RF-ADM-013, RF-ADM-014; NRM-014, NRM-015; RN-168, RN-189; PRV-001, 004…007, 034, 036; D15; `ENT-TimeRecordingAgreement`, `ENT-TimeRecordingAgreementVersion`, `ENT-AgreementAcceptance`, `ENT-EmployeeAgreementStatus`, `ENT-PrivacyNotice`, `ENT-ConsentEvent`, `ENT-DpaAcceptance`; API-Agreement, API-Privacy, API-Admin-Policies (`/agreements`, `/privacy-notices`, `/dpa`).
- **Depende de:** BLK-F1-003, BLK-F1-008, BLK-F1-012.
- **Terminado cuando:** TST-040 (CP-40, sin la parte de exportación), TST-069; RF-ADM-013 CA1/CA2, RF-ADM-014 CA1.
- **Riesgos y notas:** el **texto legal** lo valida un abogado (PA-02) fuera del bloque; el agente solo implementa plantillas con marcadores.

#### BLK-F1-021 · Notificaciones núcleo · `M` · back
- **Objetivo:** que el trabajador y RH se enteren de lo que requiere acción, sin datos personales fuera de México (D22, D26).
- **Alcance:** módulo `Notifications`: `Notification` in-app (centro mínimo), `NotificationDelivery`, `DeviceToken`; push directo FCM HTTP v1 y APNs (.p8) desde el Worker; correo ACS; plantillas Fluid es-MX con **clasificación de variables** y prueba de contrato (push **y correo** sin `Personal`/`Sensitive`, D22, D26); eventos: corrección propuesta y resuelta, resultado de revisión, faltante, faltante escalado (`MissingPunchEscalatedV1`, D59, D63: un aviso web por tenant, ocurrencia y canal en `notif.MissingPunchEscalationNotice`, con el destinatario y su alcance revalidados al entregar con los contratos de Organization, sin aviso laboral a administradores sin alcance de RH, aviso no enrutable con alerta minimizada y sin recordatorios; y la conciliación de RN-025 en `MissingPunchNoticeReconciliationJob`, por un contrato de `IAttendanceQueries`: inicial al arrancar el *handler*, con corte persistido por tenant, punto de control y reintentos, periódica acotada de los avisos pendientes o no entregados, y un recorrido de respaldo por páginas y reanudable de todas las ocurrencias abiertas escaladas sin aviso), convenio pendiente; caída a in-app + correo ante token inválido.
- **No incluye:** preferencias, desconexión, escalamientos por falta de respuesta (RF-NOT-006; el aviso del faltante escalado de D59 sí se incluye), resumen diario (BLK-F2-007).
- **Sin la app (D60):** el centro in-app web, el correo (deshabilitado por bandera hasta aprovisionar ACS, D58) y el consumidor de `MissingPunchEscalatedV1` con aviso web al jefe o a RH (D59) no esperan a BLK-F1-011; el push FCM/APNs y `DeviceToken` se agregan cuando existan BLK-F1-011 y las cuentas.
- **Implementa:** RF-NOT-001, 002, 003 (subconjunto); RN-025 (entrega y conciliación del aviso de escalamiento); PRV-029; D22, D26, D59; ADR-013; RNF-021 (instrumentación); `ENT-Notification`, `ENT-NotificationDelivery`, `ENT-DeviceToken`, `ENT-MissingPunchEscalationNotice`, `ENT-MissingPunchReconciliation`; API-Notifications.
- **Depende de:** BLK-F1-019 (el push, también de BLK-F1-011; D60).
- **Terminado cuando:** TST-075; RF-NOT-001 (caída de canal); métricas de entrega publicadas; pruebas del aviso de RN-025: unicidad por tenant, ocurrencia y canal con entregas concurrentes (evento y conciliación a la vez), traslado de fila, dos faltantes del mismo tipo y día, reinicio a mitad de la conciliación inicial (reanuda desde el punto de control y solo al final se marca completa), carrera con el corte (una ocurrencia con `EscalatedAtUtc` anterior al corte que se confirma después de que la inicial leyó su página y cuyo evento se marcó procesado sin entregarse: la entrega la periódica), evento *poison* que entrega la conciliación periódica, ocurrencia confirmada después de que el punto de control de la periódica avanzó (con `EscalatedAtUtc` anterior a él; no se pierde), recorrido de respaldo (una ocurrencia confirmada después del margen, un evento *poison* y una conciliación concurrente —evento, periódica y respaldo a la vez— dan un solo aviso si aún procede y ninguno si ya se resolvió; reinicio a mitad de una vuelta, que reanuda desde su punto de control; una fila confirmada detrás de la vuelta en curso la revisa la siguiente), ocurrencia resuelta antes de entregar (sin aviso), traslado y baja (sin aviso al jefe anterior ni al extrabajador; a RH con alcance), sin destinatario (no enrutable, alerta sin datos personales y un solo aviso al restablecerse) y reapertura (otro aviso).

#### BLK-F1-022 · Jornada y correcciones: pantallas · `L` · mixto
- **Objetivo:** que el trabajador vea su jornada y acepte o rechace correcciones, y RH resuelva disputas.
- **Alcance:** UX-021 (detalle con `WorkdayTimeline`), UX-022 (solicitar corrección; justificar llega en F2), UX-023 (aceptar/rechazar en móvil y web con contrapropuesta y reautenticación local si aplica), UX-055 (jornada de un trabajador para jefe/RH con "proponer corrección"), UX-072 (correcciones y disputas para RH, resolución por el empleador con `ConfirmWithReasonDialog`).
- **Implementa:** RF-COR-002…005, 007 (UI); UX-021, 022, 023, 055, 072; API-Corrections, API-Me (`/me/workdays`), API-Team (`/employees/{employeeId}/workdays`).
- **Depende de:** BLK-F1-019, BLK-F1-021.
- **Terminado cuando:** TST-026 (E2E: rechazo → `EmployerResolved` → "en disputa" visible en app y web); Maestro "aceptar corrección desde la notificación en ≤ 2 toques"; axe; capturas.
- **Sin la app (D60):** las pantallas web (UX-021, 022, 023 web, 055, 072) se construyen y acreditan sin esperar a la app; la parte de app de TST-026 y la prueba Maestro se acreditan cuando exista.

#### BLK-F1-023 · Selfie-evidencia · `L` · mixto
- **Objetivo:** foto como evidencia sin biometría (D11), con retención corta y acceso controlado.
- **Alcance:** cliente: `expo-camera` frontal sin galería, detección de **presencia** de rostro en el dispositivo (ML Kit / Vision) sin plantillas, compresión ≤ 150 KB sin EXIF, hash en el sobre firmado, subida diferida tras `accepted` con reintento; servidor: `PUT /api/v1/punches/{clientPunchId}/selfie` (subida **por la API**, sin SAS, D33), verificación de tipo y hash, recodificación si trae EXIF (`EvidenceReencoded`), cifrado de sobre por objeto, Blob con `retainUntil` a **90 días** (D27), `SelfieEvidenceEvaluator`, `GET` con reautenticación y `SensitiveDataAccessed`; regla de arquitectura que impide llamar a proveedores faciales desde `TimeTracking`; solicitud de **método alternativo sin justificar** asignado por RH (D27); `EvidenceNotReceived` si la foto no llega (D35); UX-005.
- **Implementa:** RF-VER-008; RN-142 (selfie); PRV-032; SEC-035 (intención), SEC-043; D11, D27, D33, D35; ADR-007; RNF-019; UX-005, UX-011 (foto); `ENT-PunchEvidence`; API-Punches (`/selfie`).
- **Depende de:** BLK-F1-014, BLK-F1-018.
- **Terminado cuando:** RF-VER-008 CA1/CA2 (la bitácora de llamadas a proveedores faciales está vacía); TST-052 (prefijo de blobs); TST-082 (`EvidenceNotReceived`); EXIF eliminado (SEC-043 CA); peso ≤ 150 KB en el dispositivo de referencia.

#### BLK-F1-024 · Kiosco: emparejamiento y QR rotativo · `L` · mixto
- **Objetivo:** comprobar presencia física con un QR que cambia, en cualquier tablet.
- **Alcance:** `apps/kiosk` (Expo, tema claro fijo); UX-060, UX-061; UX-093 (web: código de emparejamiento de 10 min, monitoreo, desactivar, rotar secreto); `POST /api/v1/kiosks/pair` con llave del kiosco y cliente OpenIddict `private_key_jwt` limitado a su centro; latido 60 s y `KioskHeartbeatMonitorJob` (alerta a 15 min); QR HMAC estilo TOTP calculado con hora confiable del kiosco (funciona offline); rotación cada 90 días y revocación inmediata (con `kiosk:drain` 7 días salvo motivo `Compromised`, 05 §7.4); `RotatingQrEvaluator` (ventana ±1, `QrTokenExpired`, firma falsa → `Reject`); detector asíncrono `QrTokenReplayed`.
- **No incluye:** modo estación de marcaje con PIN/credencial (BLK-F2-002).
- **Implementa:** RF-ADM-016, RF-VER-004; RN-142 (QR), RN-151 (parcial); SEC-017, SEC-018; ADR-006; UX-060, 061, 093; `ENT-Kiosk`, `ENT-KioskStatus`, `ENT-KioskPairingCode`; API-Kiosks.
- **Depende de:** BLK-F1-012, BLK-F1-018.
- **Terminado cuando:** RF-VER-004 CA1–CA3, RF-ADM-016 CA1–CA3; TST-062, TST-063; kiosco 24 h continuas sin reinicio (resistencia de 30 días en BLK-F3-009).
- **Núcleo de backend sin la app (D60):** el emparejamiento (`POST /api/v1/kiosks/pair`), `RotatingQrEvaluator`, `QrTokenReplayed`, el latido con `KioskHeartbeatMonitorJob` y UX-093 en web dependen solo de BLK-F1-018; la app kiosco y las pruebas de dispositivo siguen dependiendo de BLK-F1-012.
- **Sincronización de la cola del kiosco (05 §7.4; recomendación técnica del 27-dic-2026, #563):** ruta lógica separada con el principal `kiosk:{kioskId}` (07 §1.2 y §4.6); la credencial, la llave, el centro y el estado de revocación se verifican en el servidor al aceptar, sin confiar en una caché ni en `kioskIdentification`. `kiosk:drain` solo tras una revocación que no sea `Compromised` y dentro de 7 días; con `Compromised`, esa credencial no se emite ni se acepta. Para afirmar que una captura es «anterior» a la revocación hace falta evidencia independiente y fiable sobre el sobre exacto, nunca la hora del dispositivo, el ancla ni la primera recepción por sí solas; lo que no se acredite se preserva para revisión de RR. HH., sin aceptarlo como normal ni borrarlo. Mientras la ruta no exista: la función queda deshabilitada, `RetryLater` con espera creciente y alerta, y el cliente pasa a una espera asistida tras un plazo operativo configurable y documentado, sin borrar la cola ni ampliar el drenado; una dependencia temporal se distingue de la falta permanente de la ruta. El límite numérico se especifica, con pruebas de recuperación y privacidad, antes de habilitarla.

#### BLK-F1-025 · Distribución móvil para piloto · `M` · móvil
- **Objetivo:** apps aprobadas en tiendas con tiempo para corregir rechazos antes del piloto.
- **Alcance:** *builds* `production` firmados; TestFlight externo y Play *closed testing*; fichas es-MX, etiquetas de privacidad (App Store) y formulario Data safety (Play), textos de propósito de ubicación y cámara; notas para el revisor con tenant de demostración (los revisores no están en México: la geocerca dará `UnderReview`, no bloqueo); ruta "Solicitar eliminación de mi cuenta" que crea una solicitud al responsable (empleador) y explica la conservación legal (art. 804); OTA con firma de código, canales `pilot`/`production`, despliegue escalonado y *kill switch* por bandera; `mobile-release.yml`; app kiosco con distribución propia (no listada o MDM).
- **Implementa:** 05 §15.3; SEC-041, SEC-053; PRV-014; RT-08.
- **Depende de:** BLK-F1-023, BLK-F1-024.
- **Terminado cuando:** ambas tiendas aceptan los *builds* de prueba; TST-077 en el binario enviado; MobSF sin hallazgos altos (SEC-041 CA); ensayo de *rollback* OTA (TST-118).

#### BLK-F1-026 · Bandeja de revisión web · `L` · web
- **Objetivo:** que RH valide marcajes dudosos en segundos con la evidencia a la vista.
- **Alcance:** UX-071 con `EvidencePanel` (punto, geocerca y círculo de precisión; selfie bajo demanda con reautenticación y registro de acceso; señales en lenguaje claro; historial reciente), filtros, validación en lote, "proponer invalidación" (crea corrección), indicador de SLA; alternativa tabular accesible al mapa. Mapas y fotos solo en web (D31).
- **Implementa:** RF-VER-014; RN-170; PRV-032; D31; UX-071; `ENT-PunchView`, `ENT-PunchEvidence`, `ENT-PunchLocation`; API-PunchReviews, API-Punches (evidencia).
- **Depende de:** BLK-F1-018, BLK-F1-019 (la selfie del `EvidencePanel`, también de BLK-F1-023; D60).
- **Terminado cuando:** RF-VER-014 CA1/CA2 extremo a extremo; axe; acceso a selfie registrado y visible en bitácora (esta última parte, cuando exista BLK-F1-023).

#### BLK-F1-027 · Historial, comprobante y constancia PDF · `L` · mixto
- **Objetivo:** que el trabajador tenga acceso y prueba de su registro (NRM-008, PRV-017).
- **Alcance:** UX-020 (día/semana/mes con caché offline de 31 días), UX-042 (mis documentos), UX-043 (privacidad y mis datos: lo registrado, descarga); RF-MAR-012 completo (estado actualizado, búsqueda por folio para RH); constancia PDF ≤ 12 meses con código de verificación (QuestPDF; licencia Community, 05 A-07), también generable por RH para extrabajadores.
- **Implementa:** RF-MAR-012, 013, 014; NRM-008; PRV-017; UX-020, 042, 043; `ENT-ExportJob` (`EmployeeCertificate`), `ENT-PublicVerificationRecord`; API-Me, API-Punches, API-Exports.
- **Depende de:** BLK-F1-017, BLK-F1-019 (la caché offline de la app, también de BLK-F1-014; D60). La constancia PDF queda condicionada a la licencia de QuestPDF (D62).
- **Terminado cuando:** RF-MAR-012 CA1/CA2, 013 CA1/CA2, 014 CA1/CA2; descarga de 12 meses en < 10 s (PRV-017 CA).

#### BLK-F1-028 · Resumen semanal y conformidad · `M` · mixto
- **Objetivo:** refuerzo semanal del registro acordado, activo por defecto (D21).
- **Alcance:** `IssueTimesheetsJob` semanal, `summary_delay_hours` después del cierre de la semana laboral (6 h por defecto) y dentro de las **24 h** de D37, que son el máximo; los tardíos también se generan (RN-169); `TimesheetDeadlineJob` con plazo de **5 días naturales** desde la entrega y `NoResponse` al vencer (D37); `Timesheet` con hash canónico ligado a la cabeza de la cadena del trabajador; respuestas `Acknowledged`/`Objected`/`NoResponse` (sin aceptación tácita); la objeción genera **un solo caso para RH** con los días objetados (D29), que se resuelve con correcciones; versiones nuevas ante cambios posteriores; entrada de ledger `TimesheetAcknowledged`; no se genera para exentos; UX-024.
- **Implementa:** RF-COR-009; RF-REP-010 (parcial: porcentaje de resúmenes confirmados, objetados y sin respuesta del reporte de calidad del registro, D54 DD-4); NRM-016; RN-169, RN-188; D21, D29, D37; UX-024; `ENT-Timesheet`, `ENT-TimesheetAcknowledgement`, `ENT-TimesheetObjectionCase`, `ENT-TimesheetObjectionCaseOperation`, `ENT-TimesheetObjectionCaseLink`; API-Timesheets.
- **Resolución del 10-dic-2026 (D54 DD-4, D63):** API-Timesheets completa vive aquí, incluido `GET /timesheets` (avance de conformidad para jefes y RH) y el porcentaje de resúmenes confirmados, objetados y sin respuesta del reporte de calidad del registro; todo en web, sin depender de la app. Conformidad, objeción y correcciones trazables, sin aceptación por silencio (D14). `GET /timesheets` traza RF-COR-009 y NRM-016 y conserva RF-REP-010, porque sus datos alimentan ese porcentaje; 07 lo marca como ruta de este bloque (`dueño: BLK-F1-028`), así que BLK-F1-032, que implementa el resto de RF-REP-010, no recibe API-Timesheets en §3.7 (resolución delegada del dueño del 12-dic-2026, PR #334).
- **Resolución del dueño del 19-dic-2026** (comentario en el PR #491, preguntas `PA-028-*` de la nota del bloque; sin `D##` nueva):
  - **Clases y unicidad** (`PA-028-13`, `PA-028-16`): `att.Timesheet` y `att.TimesheetObjectionCase` son `ContentImmutable` con su lista explícita de columnas mutables, y `att.TimesheetAcknowledgement` es `AppendOnly` con cero o una respuesta definitiva por versión, `NoResponse` incluida (06 §5.1, RN-188). La parte que escriba las respuestas prueba la carrera entre la respuesta y el vencimiento.
  - **Cabeza de la cadena** (`PA-028-8`, `PA-028-14`): una por trabajador; `ChainHeadsJson` es un objeto `{seq, entryHash}` o `{}`, con `CHECK` de objeto, y el documento canónico conserva `"chainHead": null` y sus bytes exactos. El escritor y el lector validan la forma y los tipos (06 ENT-Timesheet). La prueba de esquema que aceptaba un arreglo JSON se corrige en la parte 28b.
  - **Calendario** (`PA-028-1`): `summary_delay_hours` pasa de 24 h a 6 h por defecto (RN-169, 03 §12.3); generación, entrega y plazo se miden por separado, TST-084 mide la generación y los tardíos se generan igual. El catálogo de políticas del código y los valores ya guardados se alinean en un PR de código posterior, antes de cambiar el comportamiento.
  - **Caso por versión** (`PA-028-4`): un caso por versión efectivamente objetada con todos sus días, vinculado con sus antecedentes y con las correcciones comunes, sin trasladar una aceptación a una versión nueva; la objeción diaria de P-09 (PR #337) se coordina sin fabricar una versión semanal (RN-169).
  - **Cierre sin cambios** (`PA-028-15`): `NoChangeNeeded` con explicación obligatoria, por `att.AttendanceEvent` con `NoteId` hacia `att.AttendanceNote` (06 §3.7); la transición se conserva aunque se suprima el texto.
  - **Correcciones del caso** (`PA-028-10`, opción a; ADR-IMP-014): **antes de la parte 28f** quedan formalizados el ADR y 07 (`POST /timesheet-objection-cases/{caseId}/corrections`; `POST /corrections` no acepta `objectionCaseId`). La parte 28f revisa a los consumidores de `POST /corrections` (web, app y cliente generado) y prueba las carreras entre el cierre del caso y la creación de una corrección, el caso de otro tenant o fuera del alcance de RH, y los reintentos con la misma `Idempotency-Key`.
- **Resolución del dueño del 22-dic-2026** (PR de documentación #496; las cuatro preguntas abiertas de ese PR; sin `D##` nueva):
  - **Espera de generación:** 6 h para los tenants nuevos, con el máximo de 24 h de D37; un 24 h ya guardado pasa a 6 h solo si su historial demuestra que es la semilla sin modificar; se conservan las elecciones explícitas y los valores de procedencia incierta, con un listado de excepciones para revisión; el cambio se versiona por vigencia sin alterar resúmenes emitidos (RN-169). Lo implementa el PR de código del catálogo de políticas, con las pruebas de TST-084 (migración repetida, alta nueva, configuración explícita de 24 h).
  - **Vínculos** (`PA-028-4`): un caso por versión objetada con todos sus días; los casos de una semana y las correcciones comunes se relacionan en `att.TimesheetObjectionCaseLink`, con un único caso originador por corrección (`ObjectionCaseId`) y unicidad por tenant, caso y corrección; cada vínculo valida trabajador y jornada (06). Se coordina con la vía diaria de P-09 (PR #337).
  - **Fechas** (`PA-028-10`): la jornada corregida, resuelta en el servidor según RN-005, pertenece a los días objetados del caso; en una reasignación se valida la jornada de origen y el alcance sobre el destino; si no, `422 ObjectionDateMismatch` (07).
  - **Concurrencia** (`PA-028-10`): la admisión y el cierre se serializan por tenant y caso, con una operación pendiente idempotente en `att.TimesheetObjectionCaseOperation` que TimeTracking deduplica (`ObjectionOperationId`) y que se reconcilia por su id antes de cerrar; sin transacción abierta durante la llamada (ADR-IMP-014, 05 §3.5). La parte 28f prueba el cierre que gana la carrera, el alta que gana, la caída después de crear la corrección, el reintento sin duplicado y el aislamiento entre tenants (TST-070).
- **Segunda resolución del dueño del 22-dic-2026** (PR de documentación #496; las dos preguntas nuevas de su §4; sin `D##` nueva):
  - **Referencias automáticas** (`PA-028-4`; ADR-IMP-014 punto 7): al abrir el caso de una versión nueva, Attendance (`LinkObjectionCaseReferencesJob`) recorre los casos previos vinculados del mismo resumen y crea el vínculo `Reference` solo si comprueba la relación entre versiones, el tenant, el trabajador, la corrección de origen y la jornada efectiva (RN-005) dentro de los días objetados; la fecha sola no basta. Conserva el `ObjectionCaseId` original, registra la procedencia y deduplica por tenant, caso y corrección; un reintento no reaplica la corrección; ante ambigüedad deja una revisión explícita para RH (`ReferenceReview`, 06). Sin ruta manual para el flujo normal. Lo implementa la parte 28f-2, con las pruebas de TST-070 (reintentos, cruce de medianoche, ambigüedad y aislamiento).
- **Revisión del PR #496, confirmada por la tercera resolución del dueño del 22-dic-2026** (`PA-028-41`; ADR-IMP-014 puntos 7.7, 7.8 y 8): la confirmación posterior de una corrección `Origin` (un alta en curso que se reconcilia, o una corrección agregada al caso de una versión reemplazada que sigue abierto) se propaga con las mismas reglas a los casos posteriores abiertos de la semana (`TimesheetObjectionCaseOriginConfirmedV1`, `Provenance = AutoOnOriginConfirmed`), y `/resolve` responde `409` mientras un caso anterior de la semana tenga un alta `Pending`, `Uncertain` o confirmada sin propagar. La parte 28f-2 incluye un recorrido de recuperación único e idempotente (`BackfillObjectionCaseReferenceScansJob`, 05 §9.2) para los casos abiertos antes de su despliegue, cuyo `TimesheetObjectionCaseOpenedV1` se despachó sin consumidor. `SUPUESTO` de la revisión (ADR-IMP-014 pasos 6.2 a 6.5): TimeTracking guarda el resultado de cada operación del puerto, también el rechazo, en `time.PunchCorrectionOperationOutcome` y toda reconciliación lo devuelve; la confirmación es idempotente y `/resolve` no reconcilia una operación `Pending` más reciente que `Attendance:ObjectionOperationLeaseSeconds`. El job escribe los vínculos `PriorCase` (28e abre el caso sin ellos), y un solo criterio, los casos de una versión anterior del mismo trabajador y la misma semana, gobierna el recorrido, la propagación y el cierre. Por la cuarta resolución del dueño del 23-dic-2026 (`PA-028-46`; ADR-IMP-014 puntos 7.5 y 7.7): la espera de un recálculo pendiente conserva RN-223 y no depende solo de `WorkdayRecalculatedV1` (reintento espaciado del job y conciliación periódica, `SweepObjectionCaseReferenceScansJob`, 05 §9.2); una revisión `ReferenceReview` se atiende por RN-188 con explicación, o el caso queda `InProgress` y escalado, sin una segunda corrección sobre el mismo marcaje.
  - **Espera sin fila** (RN-169, 06 §9.3): sin fila vigente ni excepción aplicable en `org.PolicyValue` se hereda el catálogo, con 6 h desde la vigencia del cambio y sin fabricar una fila histórica; solo se migra la semilla de 24 h demostrablemente intacta; se conservan las decisiones explícitas (también de 24 h) y los valores de origen incierto, que se reportan; la ausencia de autor o motivo no demuestra la semilla; se conservan vigencias, históricos y el máximo de D37. Lo implementa el PR de código del catálogo de políticas, con TST-084.
- **Depende de:** BLK-F1-019, BLK-F1-021.
- **Terminado cuando:** TST-068 en su parte de casos de objeción (el `409 CorrectionAlreadyOpen` de la admisión y el rechazo del puerto, que no retira la corrección de otro caso; ADR-IMP-014 pasos 6.2 y 7.7 (c)); TST-070 (incluidas la carrera entre la respuesta y el vencimiento y las pruebas de las correcciones del caso: carreras entre el alta y el cierre, caída después de crear la corrección, reintento sin duplicado, un id rechazado que sigue rechazado al reconciliarse sin dejar una corrección huérfana, el `409` del cierre con una operación `Pending` reciente, fechas fuera del caso y aislamiento entre tenants, y las referencias automáticas con reintentos, cruce de medianoche, ambigüedad y aislamiento, la propagación de un alta en curso que se confirma después y de una corrección agregada después al caso reemplazado, el `409` de `/resolve` mientras un alta de un caso anterior está `Pending`, `Uncertain` o sin propagar, el recorrido de recuperación de los casos abiertos antes del despliegue de 28f-2, repetible sin efecto, la espera del recorrido mientras el recálculo de una jornada está pendiente (sin revisión pasajera) y el vínculo después del recálculo, también con un recálculo sin cambios (sin `WorkdayRecalculatedV1`) y con el evento consumido antes del borrado de la fila (por el reintento propio), la conciliación periódica de un recorrido cuyo job se perdió, los dos desenlaces de una revisión duradera (cierre con explicación y caso `InProgress` escalado) sin retiro involuntario de la corrección del caso previo, el fin del recorrido en la columna `ReferenceScanCompletedAtUtc` del caso (fijada una vez, con el *trigger* de columnas de una sola escritura que la parte agrega al generador de permisos, sin evento de `att.AttendanceEvent`), los vínculos `PriorCase` que escribe el job en un caso que se abrió sin ellos, la concurrencia de la propagación con `/resolve`, con la apertura de un caso nuevo y con otra propagación, y la reentrega de los mensajes de apertura y de confirmación y del recorrido de recuperación), TST-084 (incluida la migración de `summary_delay_hours` y la herencia del catálogo sin fila); RF-COR-009 CA1 y CA2 adaptado a D29; TST-091 en la parte de MET-046 (porcentaje de resúmenes confirmados, objetados y sin respuesta del reporte de calidad del registro, RF-REP-010).

#### BLK-F1-029 · Motor de exportación, plantillas y bitácora · `L` · mixto
- **Objetivo:** generar exportaciones asíncronas a partir de plantillas del catálogo, con motivo y trazabilidad.
- **Alcance:** `rep.ExportJob` asíncrono en la cola `exports`; intérprete de plantillas de `RegulatoryParameterSet` (RN-242: columnas, orden, nombres, formato; sin código por formato); CSV UTF-8 con BOM, XLSX en *streaming* (MiniExcel), PDF (QuestPDF); corte por `seq` de cada cadena; motivo y referencia obligatorios (RF-AUT-005); minimización por defecto con inclusión justificada de coordenadas (PRV-035, RF-AUT-002 CA2); archivo disponible 7 días con **enlaces de descarga de ≤ 24 h** regenerables (D39); UX-075, UX-113, UX-076 (bitácora de auditoría y de exportaciones).
- **Implementa:** RF-AUT-001, 002, 005, 006; RF-ADM-017 (UI); NRM-057; PRV-035; SEC-054 (parte); D39; UX-075, 076, 113; `ENT-ExportJob`, `ENT-AuditEntry`; API-Exports.
- **Depende de:** BLK-F1-017, BLK-F1-019, BLK-F1-020, BLK-F1-001.
- **Terminado cuando:** RF-AUT-001 CA1, RF-AUT-002 CA1/CA2, RF-AUT-005 CA1, RF-AUT-006 CA1 (plantilla ficticia "STPS-prueba" publicada y usada sin despliegue); TST-086 (enlace ≤ 24 h); 1 trabajador × 1 año ≤ 30 s (informativo).

#### BLK-F1-030 · Paquete probatorio para la autoridad · `M` · back (CODEOWNERS)
- **Objetivo:** un paquete que un perito verifica sin acceso a nuestra base.
- **Alcance:** ZIP de 05 §5.7: `LEEME.txt`, `manifest.json` + `manifest.jws` (ES256 con llave de Key Vault `export-signing`, firma remota), `reporte.pdf`, `jornadas.csv`, `marcajes.csv`, `correcciones.csv` con sección "no aceptadas", `convenios.csv`, `ledger/{employeeId}.jsonl`, `anclajes/` y pruebas de inclusión RFC 6962, plantilla usada; `/.well-known/jwks.json`.
- **Implementa:** RF-AUT-002, 003; NRM-012, NRM-057; SEC-054; RN-164 (sección no aceptadas), RN-168 (convenio en exportación); `ENT-ExportJob`, `ENT-ExportFile`, `ENT-DailyAnchor`, `ENT-DailyMerkleRoot`, `ENT-LedgerEntry`; API-Exports, API-Integrity.
- **Depende de:** BLK-F1-029, BLK-F1-015.
- **Terminado cuando:** RF-AUT-003 CA1/CA2; TST-045, TST-080; TST-026 y TST-040 (partes de exportación).

#### BLK-F1-031 · Verificador `jornada-verify` y página pública · `L` · mixto (CODEOWNERS)
- **Objetivo:** verificación independiente por el inspector, el perito o el abogado.
- **Alcance:** `Jornada.Verifier.Cli` como *dotnet tool* y binarios autocontenidos firmados (Windows, macOS, Linux); los 6 pasos de 05 §5.7; salida es-MX + JSON, código de salida ≠ 0 con la primera ruptura; modo `--online` contra anclajes publicados; verificador Python de referencia y especificación `jornada-ledger/v1` publicables (repositorio abierto MIT, decisión de publicación del dueño); página pública `/verify` (UX-132) por folio o código y por manifiesto con hash calculado en el navegador (09 SUPUESTO-UX-14), con *rate limit*; endpoint de anclajes de plataforma.
- **Implementa:** RF-AUT-004; RF-MAR-014 (código); SEC-009; NRM-012; UX-132; `ENT-PublicVerificationRecord`; API-PublicVerify, API-Integrity.
- **Depende de:** BLK-F1-030.
- **Terminado cuando:** RF-AUT-004 CA1/CA2; TST-041 (la CLI reporta trabajador y `seq` de la primera ruptura), TST-045 (CLI y Python dan el mismo veredicto).

#### BLK-F1-032 · Reportes básicos y tableros del día · `L` · mixto
- **Objetivo:** lo mínimo para operar y para demostrar la calidad del registro.
- **Alcance:** UX-070 básico (presentes, sin marcaje, en revisión, faltantes, sin convenio), tablero del día del jefe en web (UX-050 web; móvil en BLK-F2-004), UX-111 básicos: asistencia, horas trabajadas vs. programadas, calidad y defendibilidad del registro (% en revisión, % corregido, % en disputa, % sin convenio), filtros por alcance y por estructura vigente a la fecha del dato, exportación Excel/CSV síncrona ≤ 10,000 filas; caché de 30 s; métricas según 04 (`MET` incluidos); **sin réplica de lectura** (D23): desde `WorkdayRecord` y `DailyEmployeeFact`.
- **Implementa:** RF-REP-001, 003, 006, 010, 011, 012 (parcial); D23; UX-050 (web), UX-070, UX-111.
- **No incluye (D54, D55):** el rol `ExecutiveViewer` (BLK-F3-003; mientras, alcance vacío y denegación por defecto); el resumen semanal y su avance de conformidad, con el porcentaje de resúmenes del reporte de calidad (BLK-F1-028, DD-4).
- **Depende de:** BLK-F1-017, BLK-F1-020; solo la exportación asíncrona pendiente (RF-REP-012 CA1, D54), también de BLK-F1-021 (aviso web al terminar) y BLK-F1-029 (`ExportJob`, `GenerateExportJob`, Blob privado y descarga). El cierre parcial no espera a esos dos bloques.
- **Terminado cuando:** CA de los RF listados; tablero del día p95 ≤ 2 s con 2,000 trabajadores sintéticos (RNF-011, escala piloto); fórmulas de 04 probadas con *fixtures*.
- **Cierre parcial (D54):** el bloque se entrega sin acreditar RF-REP-001 CA1 (retardo avisado: la capacidad es de BLK-F2-005), RF-REP-006 CA1 (horas extra autorizadas: la capacidad es de BLK-F2-011) ni RF-REP-012 CA1 (exportación asíncrona). Fusionar BLK-F2-005 o BLK-F2-011 no acredita esos CA: se acreditan cuando el caso completo pasa en el tablero o en el reporte con sus pruebas originales (resolución delegada del dueño del 12-dic-2026, PR #334). Mientras: 35 presentes y 5 sin registrar en el caso de RF-REP-001; horas programadas, trabajadas y su diferencia, sin declarar autorizadas horas que no lo están; y CSV síncrono ≤ 10,000 filas. Los reportes llevan la leyenda "las ausencias autorizadas aún no se registran" hasta BLK-F2-010 (DD-2) y un día sin marcajes se muestra "Sin registro", nunca "Falta" (D63). En días pasados, tras un traslado o un cambio de jefe, se ve la intersección del alcance actual y el de esa fecha (DD-1). RNF-011 sigue pendiente sin evidencia.
- **Exportación asíncrona de reportes (D54, pendiente de este bloque):** `POST /exports/reports` → `202` con `Location` → cola `exports` (Outbox + Hangfire) → Blob privado → centro de descargas → aviso web; reutiliza `ExportJob`, `ExportFile`, `GenerateExportJob` y `ExportRequestedV1` con una estrategia de reportes junto a la de autoridad. Revalida el alcance al generar y al descargar. Se acredita con RF-REP-012 CA1 (50,000 filas en segundo plano con notificación web y el enlace), errores, cancelación, reintentos, duplicados, accesos revocados y aislamiento de tenants. Sigue siendo parte de este bloque, sin bloque nuevo; BLK-F3-004 la extiende a los `REP` de F3 (resolución delegada del dueño del 12-dic-2026, PR #334).

#### BLK-F1-033 · Privacidad operativa pre-piloto: ARCO manual y legal hold mínimo · `L` · mixto
- **Objetivo:** que los derechos ARCO y el congelamiento de supresión existan **desde el primer dato personal real**, no desde GA (auditoría A-03 y A-04). F2/F3 automatizan lo que aquí se crea.
- **Alcance:** (1) **ARCO manual:** canal de solicitud (formulario web autenticado y correo de privacidad publicado en el aviso), roles definidos (empleador = responsable que resuelve; Jornada = encargado que asiste y reenvía en ≤ 3 días hábiles lo que reciba, PRV-021), verificación de identidad documentada, registro en `ENT-ArcoRequest` con temporizadores de **20 días hábiles para responder y 15 para hacer efectivo** (PRV-018), bloqueo cuando aplica (PRV-020), pantalla mínima de bandeja para RH, runbook `docs/privacy/arco-manual.md` con plantillas de respuesta y **los cuatro derechos** (acceso, rectificación, cancelación y oposición) según la **matriz por tipo de dato y almacén de 08 §4.10**, con fundamento de improcedencia y comandos supervisados `jornada-admin arco <acceso|rectificar|bloquear|suprimir|oponer>` que exigen la resolución firmada, reutilizan los *handlers* de dominio (incluido `IsHeld()`) y dejan `AuditEntry`/`PurgeLogEntry` (auditoría V2-02); (2) **legal hold mínimo:** `ENT-LegalHold` (por trabajador, centro, razón social o periodo, con referencia de expediente), endpoints de alta y levantamiento en API-Privacy-Admin con bitácora en `AuditEntry`, y la verificación `IsHeld()` que **todo** proceso de supresión debe invocar; **ningún job de supresión se habilita en producción sin este bloque**.
- **Fuera de alcance:** búsqueda automática en todos los almacenes, supresión verificable con constancia y "eliminar mi cuenta" en la app (BLK-F3-006); UI completa de retención y legal hold y `RetentionJob` (BLK-F2-001).
- **Implementa:** PRV-018…021 (manual), PRV-020, PRV-025; RF-AUT-008 (mínimo); D28; auditoría A-03/A-04; `ENT-ArcoRequest`, `ENT-LegalHold`, `ENT-AuditEntry`; API-Privacy-Admin.
- **Resolución del 10-dic-2026 (D56):** se inicia ya, con entrega parcial para los almacenes que existen (los criterios de selfies, dispositivos y ausencias quedan pendientes en sus bloques); la herramienta `jornada-admin` corre en un contenedor privado con identidad administrada sobre los procedimientos firmados del PR #48, que debe resolverse antes de la ejecución definitiva; contrato por categoría de datos (nombre propuesto `IPersonalDataHandler`) con un gate de CI que lo contrasta con el inventario; los simulacros de TST-098 corren primero en CI con datos sintéticos y se repiten en staging real antes del piloto. Plazos operativos de D56 sujetos a dictamen.
- **Depende de:** BLK-F1-002, BLK-F1-020.
- **Terminado cuando:** TST-073 (con un job de supresión de prueba) y TST-098 (simulacros ARCO de los cuatro derechos, procedentes e improcedentes, con evidencia fechada); se ejecuta **antes** de BLK-F1-034 y el gate F1 lo exige.
- **Procedimientos de `retention` (mecanismo ratificado por el dueño el 12-dic-2026 en el PR #48, dueño del esquema resuelto el 17-dic-2026, alcance resuelto el 19-dic-2026 y precisado el 22-dic-2026; 06 §8, `registro-de-aprobaciones.md` §3):** los que este bloque use son de `jornada_retention_owner` (`WITHOUT LOGIN`), `jornada_retention_role` recibe solo `EXECUTE` procedimiento por procedimiento, se firman con las condiciones de 06 §8 (tenant y alcance, legal hold, autorización y folio, auditoría; `Jornada.PurgeMode` no es autorización; cada firma aporta solo los permisos de su procedimiento) y se acreditan también con TST-119 (pruebas negativas con el rol real, antes de habilitar la ejecución definitiva). Por D56, toda supresión, también la de las tablas Suppressible, y todo el acceso de la tubería de datos personales (`PA-021-19`: `identity.TenantMembership`, `compl.RetentionRun`, `compl.ArcoRequest`, `compl.ArcoResolution`, `compl.ArcoCommandRun`, `compl.LegalHold`, `compl.LegalHoldCategory` y `compl.PurgeLogEntry`, más, desde el 22-dic-2026, las adscripciones de `org` estrictamente necesarias para `IsHeld()` y la bitácora `compl.AuditEntry`, `compl.AuditEntryNetwork` e `integ.AuditChainHead`) pasan por procedimientos firmados, sin concesiones directas ni permisos generales. En la bitácora, el hash de `jornada-audit/v1` se sigue calculando en C# (ADR-IMP-003, ADR-IMP-004) y la lectura de la cabeza con su control de concurrencia, la entrada y el avance de la cadena quedan en la misma transacción; sus procedimientos prueban carreras, reversión y acceso cruzado (TST-119 (k)). `TenantMembership`, sin RLS, se lee con un procedimiento que exige el contexto del tenant, lo coteja con el de la operación y filtra en SQL; las escrituras en `ArcoCommandRun` y `PurgeLogEntry` van en procedimientos firmados dentro de la transacción de la operación. La concesión directa que `PermissionScriptBuilder` aún da sobre las Suppressible es la diferencia transitoria de 06 §8: se migra con sus consumidores de forma coordinada. **Habilitación (resolución del dueño del 22-dic-2026):** no se habilitan purgas reales con el rol mientras conserve DML directo sobre las Suppressible; antes se migran consumidores y permisos, se retiran las concesiones residuales y se verifican con el rol real las firmas, el legal hold y las pruebas. Se permite preparar el *host* deshabilitado y hacer simulacros aislados con datos sintéticos; la transición no acredita el piloto ni sustituye TST-073, TST-098 ni TST-119. El DbMigrator verifica las firmas y el inventario procedimiento–certificado–permisos en su paso propio (06 §9.1); un certificado se comparte solo entre procedimientos con permisos efectivos idénticos por objeto y operación, la misma finalidad, el mismo ámbito de confianza y el mismo ciclo de rotación. La ratificación del mecanismo no acredita los requisitos de ARCO y legal hold de D56 ni la prueba en staging real, no habilita purgas reales ni acredita el piloto.
- **ADR de implementación (antes del primer *host* operativo de la tubería de datos personales):** ADR-IMP-015 (serie `ADR-IMP-###` de `docs/adr/`), vinculado a D56 y ADR-004. El PR #48 lo crea con las decisiones del dueño del 19 y del 22-dic-2026 (resolución del 22-dic-2026); este bloque lo completa con el inventario procedimiento–certificado–permisos a medida que crea cada procedimiento. Documenta el mecanismo (los procedimientos firmados, sus certificados y los permisos de cada uno, el procedimiento de `TenantMembership`, las escrituras de `ArcoCommandRun` y `PurgeLogEntry` y el paso de verificación de firmas del DbMigrator) y la transición (la migración coordinada de los consumidores y los permisos de las Suppressible). El trabajo puede dividirse en PR de código pequeños y verificables; el *host* queda deshabilitado hasta completar los permisos y las pruebas, en coordinación con `PA-021-19`.
- **Especificación, migración y evidencia:** el PR #48, de documentación, solo lleva la especificación. La migración (DDL, permisos, el paso del DbMigrator y la ayuda de prueba `CreateSignedPurgeProceduresAsync` de `tests/Jornada.IntegrationTests/AppendOnlyTests.cs`, que hoy crea `retention` con `AUTHORIZATION jornada_retention_role` y debe usar el dueño y los permisos de 06 §8) y la evidencia de ejecución van en los PR de código de este bloque.

#### BLK-F1-034 · Producción, rendimiento y endurecimiento pre-piloto · `L` · infra (dueño + proveedor de pentest)
- **Objetivo:** pasar el gate F1 (§5.3) y operar el piloto con seguridad.
- **Alcance:** despliegue de **prod** (parámetros IaC, WAF, política WORM bloqueada, residencia adjunta); k6 `peak-morning` y `sync-storm` a 10× la escala del piloto; `docs/security/threat-model.md` v1; checklist ASVS 5.0 L2 y MASVS L1 iniciales; ZAP en `staging`; **pentest acotado externo** (API, autenticación, multi-tenant, sincronización, emparejamiento de kiosco, selfies; **ARCO** —bandeja, canal público y comandos supervisados `jornada-admin arco`—, **legal hold** —alta, levantamiento e intentos de evadir `IsHeld()`— y **manipulación de retención y supresión**, desde la segunda semana; exportación y `/verify` en el retest; auditoría V2-03) y corrección de hallazgos; runbooks (integridad P1, fuga entre tenants, kiosco comprometido, filtración de selfies); simulacro de restauración PITR; monitores sintéticos y alertas de 05 §16; página de estado; plan de guardia del piloto.
- **Implementa:** SEC-001, 042 (inicial), 048, 051 (acotado), 052; RNF-001, 004, 005 (escala piloto), 022; PRV-033 (runbook).
- **Depende de:** todos los bloques F1, **en particular BLK-F1-033** (privacidad operativa): sin él no se abre la segunda semana del pentest, no se aprueba el gate ni inicia el piloto (auditoría V2-03).
- **Terminado cuando:** 0 hallazgos críticos o altos abiertos (incluidos los de ARCO, legal hold y retención); TST-101 y TST-102 a escala piloto; TST-108 (evidencia del simulacro); TST-112 con la matriz mínima de F1 y TST-113 (medición inicial); gate F1 aprobado.

### 3.3 F2 — Gestión de incidencias (12 bloques, 33 puntos)

#### BLK-F2-001 · Retención, bloqueo, disociación y retención por litigio · `L` · mixto
- **Objetivo:** guardar lo necesario el tiempo necesario, sin romper la cadena (D17, D27, D28). **Plazo duro:** en producción antes del día 60 del piloto.
- **Alcance:** `RetentionJob` diario por tenant con `IRetentionHandler` por almacén (tablas suprimibles, Blob de selfies/adjuntos/exportaciones, cachés, dispositivo en el siguiente *sync*); coordenadas precisas **borradas** a 90 días con **destrucción de la sal**, conservando resultado, centro, distancia a 100 m y municipio (D34, PRV-015); selfies a 90 días configurable 30–180 salvo revisión abierta, disputa o legal hold (D27); IP a 1 año; estado `Blocked` (PRV-024); disociación al vencer la retención (5 años tras la baja por defecto, D17; mínimo legal no reducible, RF-ADM-018 CA1); **legal hold** por trabajador o periodo con referencia de expediente (D28, PRV-025, RF-AUT-008); reporte del job; UX-099 (retención y legal hold).
- **Implementa:** RF-ADM-018, RF-AUT-008; NRM-055; PRV-015, 023, 024, 025; D17, D27, D28, D34; 05 §5.8; `ENT-RetentionPolicy`, `ENT-LegalHold`, `ENT-RetentionRun`, `ENT-PurgeLogEntry`; API-Privacy-Admin (legal hold), API-Admin-Policies (retención).
- **Depende de:** BLK-F1-034, BLK-F1-033 (legal hold mínimo e `IsHeld()` ya existen; aquí se agregan la UI completa UX-099 y la integración con `RetentionJob`).
- **Resoluciones del dueño que este bloque implementa** (24 y 25-dic-2026, PR #522, #523 y #525; preguntas 110, 112, 114 y 117 de la nota de BLK-F1-033; 06 §8): (1) el corte de cada corrida, derivado de una fecha de corrida confiable y de la política vigente por tenant y categoría, o de una autorización inmutable por medida, validado en las dos llamadas de cada procedimiento; hasta entonces la corrida falla cerrada; (2) los días de cada dato: la especificación fija el día o el intervalo de cada dato con una fuente confiable y la zona histórica aplicable (no la hora que reclama el dispositivo, ni la zona actual de una adscripción, ni una conversión de UTC a fecha sin contrato), separado del instante confiable (`CapturedAtUtc`, `ReceivedAtUtc`) y del corte autorizado; si la evidencia se refiere a un día de jornada distinto del de su recepción, el día protegido no se pierde; sin proyección, adscripción, fecha confiable o zona, se conserva con motivo y alerta verificables; el C# agrupa por trabajador y por intervalo real, y SQL vuelve a validar por fila bajo el mismo candado y en la misma transacción, sin confiar en fechas ni ids de quien llama; `dataDays: null` queda como respaldo que falla cerrado; (3) R-IP de `time.RejectedSubmission`, también sin trabajador verificado, con la regla de borrar, omitir o posponer de 06 ENT-RejectedSubmission y sus pruebas (borrar sin hold, omitir con uno de tenant, posponer con uno más estrecho, con el motivo y el recuento); (4) R-IP de la red de la bitácora desde sus filas, con el camino explícito de los actores sin atribución histórica (06 ENT-AuditEntryNetwork); (5) la purga de R-AUD por el camino firmado de 06 §8 (red primero en la misma transacción, holds también de la red, política y corte auténticos, prefijo purgable sin huecos, cabeza y anclaje conservados, registro verificable; pregunta 118, recomendación técnica delegada del asistente autorizado por Eduardo, 25-dic-2026, [comentario del PR #525](https://github.com/Eduard0corona/ChecadorDigital/pull/525#issuecomment-8055122155)); (6) la disociación por plazo de `req.RequestNote`, que suprime texto y sal juntos y conserva compromiso y fila (pregunta 121, recomendación técnica delegada del asistente autorizado por Eduardo, 25-dic-2026, [comentario del PR #527](https://github.com/Eduard0corona/ChecadorDigital/pull/527#issuecomment-8058880566)).
- **Terminado cuando:** TST-071, TST-072 (disociación por retención), TST-073 (regresión con `RetentionJob` real), TST-083; TST-073 (continuación (d) y (f)); TST-119 (b), (e) y (l) de la corrida; TST-119 si agrega o cambia un procedimiento de `retention` (p. ej. `usp_DissociateEmployee`; 06 §8); RF-ADM-018 CA1/CA2; RF-AUT-008 CA1; `jornada-verify` sigue verificando después de suprimir.

#### BLK-F2-002 · Kiosco: estación de marcaje compartida · `L` · mixto
- **Objetivo:** que personal sin smartphone marque en una tablet (persona P4).
- **Alcance:** identificación por número de empleado + PIN o credencial QR impresa firmada (lista de revocación en caché); verificadores PBKDF2 offline y reverificación en servidor (`KioskPinMismatch`); bloqueo 5 min tras 5 fallos; nombre corto y foto de perfil en caché cifrada; cola offline del kiosco con `packages/offline-queue`; selfie-evidencia en kiosco; `ForeignSite` (RN-151); comprobante; aviso de privacidad en el primer uso (09 SUPUESTO-UX-13); UX-062…064; guía de modo dedicado/MDM (SEC-019).
- **Implementa:** RF-MAR-015, RF-VER-005; RN-151; SEC-018, SEC-019 (guía); `ENT-KioskCredential`, `ENT-Kiosk`; API-Kiosks, API-Sync.
- **Depende de:** BLK-F1-024, BLK-F1-023.
- **Terminado cuando:** RF-MAR-015 CA1–CA3 (40 marcajes offline sincronizados), RF-VER-005 CA1/CA2; TST-054 (variante kiosco); Maestro del flujo de kiosco.

#### BLK-F2-003 · Turnos avanzados y validación de horarios · `L` · mixto
- **Objetivo:** cubrir plantas, retail y horarios flexibles con validación legal al programar.
- **Alcance:** turnos rotativos por ciclo (RN-042), horario flexible (RN-043), tolerancias (RF-TUR-007), tipos de día completos (RN-041), validación al programar RN-047 (límites diario y semanal del año, descanso semanal, 7.º día), distribución acordada con evidencia y advertencia art. 61 (NRM-021), menores (RN-051, NRM-024: bloqueo de programación en domingo o con extra), RN-049/050 (banderas de domingo, descanso y 7.º día); UX-095 completo.
- **Implementa:** RF-TUR-003, 004, 007; NRM-020, 021, 024, 033, 034, 036; RN-041, 042, 043, 047, 049, 050, 051; `ENT-ShiftRotation`, `ENT-ShiftOverride`, `ENT-WorkWeekDistribution`, `ENT-WorkScheduleVersion`; API-Admin-Policies.
- **Depende de:** BLK-F1-004, BLK-F1-016.
- **Terminado cuando:** TST-015, TST-016, TST-019 (partes de programación); RF-TUR-003/004/007 CA.

#### BLK-F2-004 · Solicitudes, aprobaciones y bandeja · `L` · mixto
- **Objetivo:** el motor único de solicitudes con rutas, delegación y escalamiento.
- **Alcance:** módulo `Requests`: `Request` base, `ApprovalStep` como **puerto de aprobaciones** (`OpenApprovalV1`/`ApprovalDecidedV1`, `IApprovalSubjectProvider`, ADR-020) para correcciones, extra, justificaciones, excepciones de modalidad y viajes, rutas por política (02 §5.3), RN-200…206 (aprobador, conflicto de interés A-1, delegación, escalamiento en horas laborables con `EscalateRequestJob`, cadena, cambio de jefe con pendientes, acciones masivas); bandeja unificada web (UX-051, UX-052) y móvil con "Mi equipo hoy" sin mapas ni fotos (UX-050 móvil, D31); rutas de aprobación en UX-094.
- **Implementa:** RF-INC-012, RF-ADM-009 (rutas), RF-ADM-010; RN-200…206; D31; ADR-020; UX-050 (móvil), 051, 052, 094 (rutas); `ENT-Request`, `ENT-ApprovalRoute`, `ENT-ApprovalRouteSnapshot`, `ENT-ApprovalStep`, `ENT-ApprovalDelegation`, `ENT-RequestEvent`; API-Approvals, API-Requests, API-Team.
- **Resolución del dueño del 19-dic-2026 (PA-F2-004-1, 2, 3, 4 y 42; nota del bloque §14):**
  - **Rutas (parte 4h):** `req.ApprovalRoute` de alcance Tenant con las rutas iniciales de 02 §5.3 y los valores de RN-203, sembradas de forma idempotente al dar de alta un tenant y en los existentes sin sobrescribir ajustes; reglas y vigencias versionadas; `LevelsJson` y `EscalationJson` con la forma de 06 y validados en servidor con los límites de RN-203 (máximo dos escalamientos); el horario de respaldo de S-18 en la política `Approval.fallback_business_hours` (03 §12.3); un valor, una sola configuración.
  - **Ruta congelada (parte 4i):** `req.ApprovalRouteSnapshot` (append-only, por tenant, tipo, sujeto e instancia del flujo) para los sujetos del puerto sin `req.Request`, con la ruta resuelta y su versión al abrir, y una fila nueva (`Revision` siguiente, `Cause = 'ManagerChanged'`) cada vez que RN-205 vuelve a resolver los niveles pendientes (confirmada por el dueño el 22-dic-2026, PA-F2-004-46); las solicitudes siguen con `RouteSnapshotJson`, sin segunda fuente; un cambio de configuración no toca la evidencia; al decidir se revalida siempre la autorización efectiva.
  - **Escalamiento (parte 4j):** horas efectivas del horario del aprobador en su zona IANA, sin festivos aplicables; sin horario, el respaldo L–V 09:00–18:00; reloj natural donde RN-203 lo exige. Reemplaza la ventana natural de 48 h de BLK-F1-019 (19h).
  - **Calendario del aprobador (antes de la dependencia de 4j):** solo esa consulta a `Scheduling.Contracts`, por un contrato acotado y, si el existente expone más, en una interfaz específica (05 §3.4, ADR-020 §2); los datos del sujeto siguen por el puerto.
  - **Detalle (UX-052):** una cancelación se muestra con su fecha y sin atribuirla mientras `resolution` no acredite al actor (07 API-Approvals).
- **Resolución del dueño del 22-dic-2026 (PA-F2-004-43 a 46, 49 y 50; nota del bloque §14):**
  - **Corrección pedida por el trabajador (partes 4h y 4i):** el nivel 1 de su ruta remite con una referencia tipada a `Correction.employee_request_approver`, única fuente del valor (RN-161); se resuelve al abrir con el criterio de 19h y la ruta congelada guarda la versión de la política y el resultado; se retira la excepción de `LevelsJson` vacío.
  - **Siembra (parte 4h):** solo los niveles obligatorios; el RH opcional y el 2.º nivel de extra, desactivados hasta una configuración explícita con umbral, unidad y vigencia validados; sin umbral global. Cada nivel se clasifica por su `SubjectKind` y la ruta obligatoria de 02 §5.3, nunca solo por `level >= 2`: en `Leave`, jefe y RH son obligatorios e incondicionales y se siembran sin `when`; si el catálogo del tipo no tiene un umbral aplicable, el nivel opcional queda desactivado y se registra la limitación, sin inventar unidades ni habilitarlo siempre (resolución del dueño del 22-dic-2026, comentario de revisión 5025398334; 06 ENT-ApprovalRoute, «Clase de nivel»).
  - **Conjunto cerrado y aviso de `MedicalLeave` (parte 4h; PA-F2-004-50, opción (a), comentario 7972567771):** se siembra una ruta por cada `SubjectKind` de 06 ENT-ApprovalRoute; se rechazan los niveles sin regla y quitar o sustituir un obligatorio; se respetan la referencia de `PunchCorrection`, los opcionales de PA-44 y A-1…A-4, y el escalamiento de RN-203 no agrega niveles. `MedicalLeave` se siembra con RH del alcance y el aviso sin escalamiento (`NoticeOnly`), sin plazo inventado; todo tipo con fila en RN-203 lleva escalamiento con ventana positiva. Brecha de configuración: `ManagerOfManager` y `SpecificUser` solo caben como nivel en el 2.º nivel opcional de extra; en otras rutas no son configurables en esta entrega, y **sembrar los valores por defecto no acredita RF-ADM-009** (no se registra en `tools/gates/implemented-rf.txt` por la siembra).
  - **Calendario (parte 4j):** una persona, su horario efectivo y su zona IANA; RH como grupo o un aprobador sin expediente, el respaldo S-18 en `Tenant.DefaultTimeZone` sin pausas no computables declaradas, sin descontar una pausa inexistente ni restar dos veces. Ese respaldo aplica únicamente los festivos nacionales y es estable para el mismo grupo, sin depender de la razón social ni del centro del solicitante; una persona con expediente conserva su horario, su zona y sus festivos según RN-048; un calendario propio del grupo requeriría una regla explícita posterior (resolución del dueño del 22-dic-2026, PA-F2-004-49, opción (a); 03 RN-203).
  - **Cambio de jefe (parte 4i):** una fila nueva de `req.ApprovalRouteSnapshot` por reasignación de RN-205 (misma instancia, `Revision` creciente, `Cause = 'ManagerChanged'`, evidencia del cambio), única por tenant, instancia y revisión, con actualización serializada y el evento deduplicado; solo los niveles pendientes; la revisión vigente es la mayor confirmada y se revalida al decidir.
- **Depende de:** BLK-F1-021, BLK-F1-002.
- **Terminado cuando:** TST-035; TST-008 (parte de escalamiento); aprobar en ≤ 2 toques desde la notificación (RNF-020); las pruebas del reloj laborable de RN-203 con fin de semana, festivo aplicable, jornada parcial del aprobador y aprobador sin horario (respaldo S-18), y con reloj natural en `LateArrivalPermission`, `EarlyDeparture` y `HourlyLeave`, no en `Leave` (11 INV-14); TST-089 con la regla de `ContractWhitelist` de `Requests → Scheduling.Contracts` (solo el calendario del aprobador, sin ciclos; 05 §3.4 regla 6); la siembra idempotente de las rutas (un alta repetida, una segunda corrida y un tenant con rutas personalizadas no cambian nada; solo niveles obligatorios) y su validación de RN-203 y de la clase de nivel (la ruta sembrada de `Leave`, jefe + RH sin `when`, pasa la misma validación que `/approval-routes`; un nivel 2 `HrOfScope` sin `when` en vacaciones o en una justificación, o un 2.º nivel de horas extra sin `when`, con un dato fuera del catálogo del tipo o sin unidad, se rechaza; un `when` en un nivel obligatorio de `Leave` se rechaza; un nivel fuera de las dos clases, como un nivel 3 `SpecificUser` en `Leave` o un nivel 2 `ManagerOfManager` en `LateArrivalPermission`, se rechaza con `400 ValidationFailed`, y también una versión de `Leave` sin el nivel 2 `HrOfScope` o con otro `assignee` en un nivel obligatorio, PA-F2-004-50 opción (a)); el `mode` de `EscalationJson` (PA-F2-004-50): la ruta sembrada de `MedicalLeave` (RH del alcance, `NoticeOnly` sin `window`) pasa la misma validación que `/approval-routes` y su paso no vence ni escala (la migración relaja `DueAtUtc` con `ALTER COLUMN … NULL`; el paso se serializa con `"dueAt": null`, `dueToday=true` lo excluye y la bandeja lo ordena al final, después de los pasos con fecha; revisión 5025860833); `NoticeOnly` en un tipo con fila en RN-203 (p. ej. `Vacation`), `NoticeOnly` con `window` un `Escalation` con `window` nula, `PT0S` o negativa y un `Escalation` con `"destinations":[]` (revisión 5025782336) se rechazan con `400 ValidationFailed`; un escalamiento de RN-203 no crea un paso de otro nivel ni cambia la ruta congelada; un 2.º nivel de extra `SpecificUser` o `ManagerOfManager` con `when` se acepta; la ruta de la corrección pedida por el trabajador con el nivel 1 que remite a `Correction.employee_request_approver` (otro primer aprobador o `LevelsJson` vacío se rechazan) y su ruta congelada con la versión de la política, que un cambio posterior de la política no altera; el calendario de RN-203 con cambio de zona, festivo y pausa, y RH como grupo con el respaldo en la zona del tenant (24 h laborables desde el viernes a las 17:00 vencen el miércoles a las 14:00); los festivos del respaldo de RH como grupo (PA-F2-004-49): un festivo nacional detiene el cómputo (24 h desde el viernes 29-ene-2027 a las 17:00 vencen el jueves 4-feb-2027 a las 14:00), un festivo local del centro del solicitante no lo altera y dos solicitantes de centros distintos reciben el mismo vencimiento para el mismo grupo y la misma hora de inicio; la resolución de `Approval.fallback_business_hours` (revisión 5025892373): con la clave ajustada en una sola razón social, dos solicitudes de razones sociales distintas que esperan al mismo grupo de RH reciben el mismo vencimiento (solo el valor del tenant), y un aprobador con expediente y sin horario usa su propio ajuste de la clave, no el del trabajador del sujeto; la revisión de RN-205 en un sujeto del puerto (dos cambios de jefe concurrentes dan revisiones consecutivas sin duplicado, un evento repetido no agrega fila, los pasos resueltos se conservan y una decisión sobre un paso de una revisión anterior se rechaza; el relleno de 4i da revisión 0 `Backfilled` a un flujo con pasos `Pending` abierto antes del despliegue, con `ApprovalRouteId` y `RouteVersion` nulos, sin regla de escalamiento ni `Id` de política (un `INSERT` con solo uno de los dos nulos falla el CHECK, y 4j no escala esos pasos; con versiones mezcladas, un paso creado por 19h después de la primera corrida queda cubierto por la segunda, un `ManagerChangedV1` sobre él se reprocesa después, aprobarlo antes de la segunda corrida responde `200` con la revalidación de RN-200 y RN-201 y sin comparar revisión, deja la decisión registrada y después de la segunda corrida tiene su instancia y su revisión (`SUPUESTO`, revisión 5025673440); una reasignación de 19h (cambio de jefe o manual) sobre un sujeto que ya tiene instancia, después de la primera corrida, hace que la corrida siguiente agregue la revisión `BackfilledReassignment` (`CauseMessageId` nulo, `RouteJson` copiado de la revisión anterior con `"reconstructed": true`) y dé al paso nuevo su instancia y esa revisión, un `INSERT` de una revisión `BackfilledReassignment` con `CauseMessageId` y `CauseEffectiveDate` nulos se acepta y uno de una revisión `ManagerChanged` con esas columnas nulas falla el CHECK por `Cause` (revisión 5025861489), y un `ManagerChangedV1` de 4i que estaba en la cola de mensajes fallidos, reprocesado después, crea la revisión siguiente sin error (`SUPUESTO`, revisión 5025708361); como guarda (con el corte de `c3ce5508` no hay flujos de 4i de más de un nivel mientras corre 19h, así que el caso no se da en producción): una prueba de la regla de copia que parte de una revisión previa sintética de dos niveles con escalamiento comprueba que `BackfilledReassignment` copia los niveles futuros, `ApprovalRouteId`, `RouteVersion`, la regla de escalamiento y, en `PunchCorrection`, la referencia y la versión de la política, y cambia solo el aprobador del nivel reasignado; y un flujo real de un nivel abierto por 4i, reasignado por 19h y rellenado, sigue escalando según RN-203 (`SUPUESTO`, revisiones 5025751783 y 5025781703); el corte de 19h a 4i (06 ENT-ApprovalRoute, `SUPUESTO`, revisión 5025781703): antes de la marca `ApprovalsV2CutoverCompletedAtUtc`, un flujo de 4i de una ruta con un nivel opcional activo se congela con un solo nivel (`"optionalLevelsDeferred": true`) y su aprobación servida por una instancia de 19h es final y correcta, `/approval-routes` acepta el opcional con `appliesAfterCutover: true` y no se abre un flujo de `Leave`; después de la marca, la misma ruta se congela con dos niveles y aprobar el nivel 1 abre el nivel 2, y un flujo abierto antes no gana niveles; ninguna creación de `NoticeOnly` o `MedicalLeave` ni flujo de varios niveles antes de la marca, y la marca no se activa sin una versión compatible de respaldo probada; como requisito verificable de implementación, la prueba de reversión en staging a la versión compatible de respaldo con un `NoticeOnly` pendiente, la bandeja, ARCO y RTO ≤ 15 min, y el *runbook* rechaza el *swap* inverso al binario 19h original después de la marca (resolución del dueño del 23-dic-2026, comentario 7973669882 del PR #497; este PR de documentación no acredita la prueba operativa), y un paso de `req.Request` nunca espera), una segunda corrida no cambia nada y un `ManagerChangedV1` posterior sobre ese flujo crea la revisión 1 validada contra ella).

#### BLK-F2-005 · Puntualidad: retardos, avisos y permisos · `L` · mixto
- **Objetivo:** distinguir aviso de retardo y permiso para llegar tarde (D-4) y calcular retardos sin multas.
- **Alcance:** catálogo de incidencias (RF-INC-001); entrada/salida esperadas, retardo, retardo mayor, salida anticipada, pausa excedida, entrada anticipada (RN-060…064, 071); aviso de retardo con hora estimada, encolable offline y ligado al marcaje real (RN-065, 181); permisos para llegar tarde, salir antes y por horas (RN-066, 067, 182, 183); justificación posterior (RN-068); prohibición de multas (RN-070, NRM-047, 048); UX-022 (justificar), 030, 031, 032, 038.
- **Implementa:** RF-INC-001…011, RF-TUR-007 (uso); NRM-047, 048; RN-060…068, 070, 071, 181…183; `ENT-Incident`, `ENT-LateArrivalNotice`, `ENT-EarlyDepartureNotice`, `ENT-Justification`, `ENT-Request` (`LateArrivalPermissionRequest`, `EarlyDepartureRequest`, `HourlyLeaveRequest`); API-Notices, API-Requests.
- **Depende de:** BLK-F2-004, BLK-F2-003.
- **Terminado cuando:** TST-004…TST-010; TST-031 (parte de retardo); TST-036 (periodo abierto); TST-007 recalcula al aprobar.
- **RF-REP-001 CA1 (D54):** este bloque aporta la capacidad que le falta al tablero del día de BLK-F1-032: distinguir el retardo avisado del que no avisó y de "sin registro". Fusionarlo no acredita el CA: se acredita cuando el caso completo de RF-REP-001 CA1 pasa en el tablero con sus pruebas originales (TST-090, TST-091) (resolución delegada del dueño del 12-dic-2026, PR #334).

#### BLK-F2-006 · Modalidades avanzadas, viajes y zonas horarias · `L` · mixto
- **Objetivo:** el viajero como ciudadano de primera (D-2).
- **Alcance:** excepciones de modalidad por día con aprobación; `BusinessTrip` con tramos y "horario en hora local", retroactivo ≤ 7 días; revalidación automática RN-145 (`AutoRevalidated`); % de teletrabajo y alerta del 40 % (RN-146); tipos de tramo y política de traslado (RN-148); cruce de zonas (RN-149); `OffTripDestination`; UX-037.
- **Implementa:** RF-MOD-003, 004, 005, 008; NRM-049, NRM-053; RN-002 (viajes), 130, 145…149; `ENT-WorkModeException`, `ENT-BusinessTrip`, `ENT-TeleworkLocation`; API-Admin-Policies (`/work-mode-exceptions`, `/business-trips`).
- **Depende de:** BLK-F2-004, BLK-F1-018.
- **Terminado cuando:** TST-029, TST-032 (revalidación), TST-034; TST-078 (casos de viajeros).

#### BLK-F2-007 · Notificaciones completas, recordatorios y desconexión · `M` · mixto
- **Objetivo:** avisar a tiempo y respetar el descanso (NRM-050).
- **Alcance:** preferencias por evento × canal (UX-040); recordatorios locales programados desde el horario en caché (funcionan offline) y `ServerReminderJob` de respaldo (RF-MAR-011, RN-069); ventana de desconexión con diferimiento y extensión de plazos (RN-150), contacto "fuerza mayor" con motivo; escalamientos por falta de respuesta (RF-NOT-006; el aviso del faltante escalado, D59, va en BLK-F1-021 y no depende de este bloque); resumen diario de jefes con conteos (RF-NOT-008).
- **Implementa:** RF-MAR-011, RF-MOD-007, RF-NOT-004…008; NRM-050; RN-069, RN-150; `ENT-NotificationPreference`, `ENT-Notification`; API-Notifications.
- **Depende de:** BLK-F2-004, BLK-F2-005.
- **Terminado cuando:** TST-033; RF-MAR-011 CA1/CA2; TST-075 sobre las plantillas nuevas; TST-115 (latencia de RNF-021).

#### BLK-F2-008 · Vacaciones: dominio · `L` · back
- **Objetivo:** saldos y reglas de vacaciones conforme a la LFT y mejoras de empresa.
- **Alcance:** RN-100…112, 184: antigüedad y aniversario, derecho anual con tabla versionada, ventana de 6 meses y alertas, prescripción, días que descuenta una solicitud, saldo FIFO, bloque continuo (art. 78), traslapes, cancelación y reintegro, proporcionales al término, constancia anual en PDF con acuse (NRM-041), colectivas, sin compensación en dinero; saldos iniciales y ajustes.
- **Implementa:** RF-VAC-001…012 (reglas); NRM-037…042; RN-100…112, RN-184; RF-ADM-015 (proporcionales en bajas); `ENT-VacationEntitlementPeriod`, `ENT-VacationLedgerEntry`, `ENT-VacationBalance`, `ENT-VacationStatement`, `ENT-CollectiveVacation`; API-Vacations.
- **Depende de:** BLK-F2-004, BLK-F2-003.
- **Terminado cuando:** TST-020, TST-021 (parte vacaciones), TST-022; CA de NRM-037…042.

#### BLK-F2-009 · Vacaciones: pantallas · `M` · mixto
- **Alcance:** UX-033 (saldo y calendario), UX-034 (solicitar), UX-053 (calendario de equipo con traslapes), UX-080 (RH: saldos iniciales, ajustes, colectivas, constancias).
- **Implementa:** RF-VAC-003, 005…007, 010, 012 (UI); API-Vacations.
- **Depende de:** BLK-F2-008.
- **Terminado cuando:** E2E Playwright y Maestro "solicitar y aprobar vacaciones"; traslapes visibles (RF-VAC-007); axe.

#### BLK-F2-010 · Ausencias y faltas · `L` · mixto
- **Objetivo:** ausencias legales con efectos correctos y faltas que nunca nacen de una señal antifraude.
- **Alcance:** catálogo con efectos (RN-120, 121) y mínimos legales no configurables a la baja; incapacidades con folio y ramo **sin diagnóstico** (PRV-028) y adjuntos cifrados solo para RH; licencias legales y lactancia (RN-123); falta preliminar y confirmada (RN-124) con anulación por sincronización tardía; aviso de inasistencia encolable offline (RN-125); alertas de faltas en 30 días (RN-126); suspensión disciplinaria con acta (RN-127); marcaje durante ausencia (RN-128); parciales y precedencia (RN-129, 131); UX-035, UX-073.
- **Implementa:** RF-AUS-001…010, RF-INC-011; NRM-043…046, 048; RN-120…131, 185; PRV-028; `ENT-AbsenceType` (`AbsenceCategory`, D41), `ENT-Absence`, `ENT-MedicalLeave`, `ENT-UnjustifiedAbsence`, `ENT-AbsenceNotice`, `ENT-Attachment`; API-Requests, API-Notices.
- **Depende de:** BLK-F2-004, BLK-F2-005.
- **Terminado cuando:** TST-021 (parte incapacidad), TST-023, TST-024, TST-025, TST-038, TST-039, TST-005 (variante sin entrada); TST-066 (faltas).

#### BLK-F2-011 · Horas extra · `L` · mixto
- **Objetivo:** registrar todo el tiempo y clasificar la extra con los topes del año (P-3).
- **Adelantado por H-002 (P0):** la resolución del 10-dic-2026 (README §1.3, D54) adelanta este bloque con prioridad P0 dentro del backlog de alineación normativa (paso 4, motor laboral, de su orden de ejecución). El catálogo legal versionado (01 §5.1, ya sembrado: jornada semanal de 48/46/44/42/40 h y tope semanal de extra doble de 9/9/10/11/12 h, 2026–2030) no acredita por sí solo este bloque, y la diferencia entre horas programadas y trabajadas no es una clasificación legal de horas extra.
- **Alcance:** tope ordinario y excedente diario, desborde semanal, base pactada vs. legal, acumulación semanal en horas completas, clasificación dobles/triples/exceso ilegal, límites y alertas (12 h, 4 h diarias, 4 días), autorización previa y ratificación, umbral de detección, alertas preventivas, siniestro, menores (RN-080…090, 186); descanso mínimo y entre jornadas (RN-028, RN-032); datos para el nodo `HorasExtra` de CFDI (la exportación llega en BLK-F3-002); UX-036, UX-054.
- **Implementa:** RF-HEX-001…008; NRM-022, 023, 026…032; RN-028, 032, 080…090, 186; `ENT-OvertimeRecord`, `ENT-OvertimeRequest`, `ENT-WorkweekRecord` (`LegalOverflowMinutes`), `ENT-EmergencyExtension`, `ENT-ComplianceAlert`; API-Overtime, API-Requests.
- **Depende de:** BLK-F2-003, BLK-F2-004.
- **Terminado cuando:** TST-011…TST-019; TST-001 y TST-003 (partes de extra); TST-079 (topes por año); TST-092 (siniestro).
- **RF-REP-006 CA1 (D54):** este bloque aporta la capacidad que le falta al reporte de horas trabajadas contra programadas de BLK-F1-032: las horas extra autorizadas. Fusionarlo no acredita el CA: se acredita cuando el caso completo de RF-REP-006 CA1 pasa en el reporte con sus pruebas originales (TST-090, TST-091) (resolución delegada del dueño del 12-dic-2026, PR #334).
- **Riesgos y notas:** antes de empezar, validar con abogado 03 P-01 y P-06, y RN-026, RN-027 y RN-071 (H-001, README §4.1 pregunta 11); si no hay respuesta, implementar los defaults de 03 detrás de parámetros. Casos para el dictamen de H-001, que sirven de pruebas de aceptación del gate F1 → Piloto (§5.3): pausa no tomada y pausa tomada sin registro; objeción aceptada y rechazada, con recálculo; llegada anticipada trabajada y no trabajada, con y sin autorización; extra sin autorización; turno nocturno; marcajes originales intactos; ningún minuto duplicado ni perdido al clasificar; recálculo con la versión de reglas anterior y la nueva.

#### BLK-F2-012 · Correcciones masivas · `M` · mixto
- **Alcance:** lote con selección por centro, grupo y fecha; plantilla de corrección; una corrección individual por trabajador con su propio ciclo; seguimiento del lote (% aceptadas); sin aceptación ni resolución masivas (03 S-24); extensión de UX-072.
- **Implementa:** RF-COR-006; RN-167; `ENT-CorrectionBatch`; API-Corrections.
- **Depende de:** BLK-F1-022.
- **Terminado cuando:** RF-COR-006 CA1 (60 correcciones individuales); intento de resolución masiva rechazado.

### 3.4 F3 — Reportes completos, exportaciones y endurecimiento (13 bloques, 36 puntos)

#### BLK-F3-001 · Cierre de periodo y ajustes extemporáneos · `L` · mixto
- **Alcance:** `PayPeriod` por razón social con calendario; lista previa al cierre (solicitudes pendientes, marcajes en revisión, faltas preliminares, incompletas, extra sin ratificar); cierre con pendientes según política; congelamiento del resultado exportado y ajustes extemporáneos en el periodo siguiente; reapertura con rol y motivo; ventana del trabajador y correcciones sobre periodos cerrados aprobadas por RH (RN-166); UX-074 (cierre).
- **Implementa:** RF-INT-001, RF-COR-008; RN-166, 190, 224, 225; `ENT-PayPeriod`, `ENT-PayPeriodClose`, `ENT-ExtemporaneousAdjustment`, `ENT-FactSnapshot`; API-PayPeriods.
- **Depende de:** BLK-F2-011, BLK-F2-010.
- **Terminado cuando:** TST-028, TST-036 (variante de periodo cerrado); RF-INT-001 CA1/CA2; RF-COR-008 CA1/CA2.

#### BLK-F3-002 · Exportación a nómina con layouts · `L` · mixto
- **Alcance:** motor `PayrollExportLayout` (CSV, TXT de ancho fijo, XLSX; columnas, mapeo de conceptos, agregación, unidades); layouts iniciales CONTPAQi Nóminas, Aspel NOI y genérico validados con archivos reales de pilotos; extra por semana compatible con `HorasExtra` (NRM-032); marcas de disputa y de ajuste extemporáneo; vista previa con claves sin mapear; historial; UX-074 (exportación).
- **Implementa:** RF-INT-002, 003; NRM-032; RN-090; `ENT-PayrollExportLayout`, `ENT-ExportJob`; API-Exports, API-Admin-Policies (`/payroll-layouts`).
- **Depende de:** BLK-F3-001.
- **Terminado cuando:** RF-INT-002 CA1/CA2, RF-INT-003 CA1 con un archivo importado con éxito en la nómina de un piloto; nómina 5,000 × quincena ≤ 2 min en `perf` (TST-104).

#### BLK-F3-003 · Hechos diarios completos y tablero de periodo · `L` · mixto
- **Alcance:** `DailyEmployeeFact` y `WeeklyEmployeeFact` con todas las columnas de 04 §2.2–§2.3 (`AbsenceCategory`, `LegalOverflowMinutes`), hechos de casos (04 §2.4), índice columnstore, **`PeriodUnitFact` obligatorio** con `AggregateRefreshJob` (04 S-09, D23), snapshots de cierre, puentes de equipo (D38); tablero de dirección para `ExecutiveViewer` con supresión de celdas < 5 (10 en salud, D40) y las dos métricas de ausentismo (D41, MET-007); la supresión de D55: umbral general `max(5, Reports.min_cell_size)`, umbral de las categorías sensibles (salud y las demás que marque la especificación) `max(10, Reports.min_cell_size)` y supresión complementaria por fila y columna, incluidos los totales; el rol no se libera sin pruebas de que agregados, exportaciones, filtros y consultas sucesivas no exponen individuos ni permiten inferirlos por diferencias o totales (D55); UX-110 con comparativos y recorrido hasta la evidencia (09 §6.1–§6.3); estructura vigente a la fecha del dato; sin réplica de lectura (D23).
- **Implementa:** RF-REP-002, 011; ADR-014; D23, D38, D40, D41; MET-001…057; UX-110; `ENT-DailyEmployeeFact`, `ENT-WeeklyEmployeeFact`, `ENT-PeriodUnitFact`, `ENT-FactSnapshot`, `ENT-ReportDimension`, `ENT-RequestFact`, `ENT-CorrectionFact`, `ENT-DailySignalFact`, `ENT-AlertFact`, `ENT-VacationPeriodFact`; API-Reports, API-Metrics.
- **Depende de:** BLK-F2-011, BLK-F2-010, BLK-F2-008.
- **Terminado cuando:** TST-103 (RNF-011: ≤ 2 s con 2,000 y ≤ 5 s con 25,000 trabajadores); fórmulas `MET` de 04 con *fixtures*; TST-081 (agregación mínima de `ExecutiveViewer`) y, junto con ella, pruebas de que agregados, exportaciones, filtros y consultas sucesivas no exponen individuos ni permiten inferirlos por diferencias o totales (D55: sin ellas, el rol no se libera); TST-087 (dos métricas de ausentismo).

#### BLK-F3-004 · Catálogo de reportes y exportación Excel/CSV/PDF · `L` · mixto
- **Alcance:** los `REP` de 04 no cubiertos en F1 (puntualidad, ausentismo, horas vs. programadas, extra, vacaciones, cumplimiento de jornada máxima y descansos), exportación asíncrona > 10,000 filas (la base se adelanta a BLK-F1-032 por D54; aquí se extiende a los `REP` de F3), UX-111 completo.
- **Implementa:** RF-REP-004, 005, 007, 008, 009, 012; REP-004…016, REP-021…033 no cubiertos en F1 (04 §4); API-Reports, API-Exports.
- **Depende de:** BLK-F3-003.
- **Terminado cuando:** cada `REP` de 04 con *fixture* y prueba; RF-REP-012 CA.

#### BLK-F3-005 · Mapa de marcajes y tablero de cumplimiento · `M` · web
- **Alcance:** UX-112 (puntos de marcaje, nunca trayectos; solo web, D31) con alternativa tabular; tablero de cumplimiento con alertas abiertas (límites, faltantes, correcciones pendientes, sin convenio, `CorrectionWithoutConsent`) y estado de exigibilidad por razón social ("no exigible aún", "periodo de gracia", RN-240…243).
- **Implementa:** RF-REP-014; RN-164 (indicador), RN-240…243 (vista); NRM-059 (parcial); `ENT-ComplianceAlert`, `ENT-AlertFact`; API-Reports (`/reports/punch-map`).
- **Depende de:** BLK-F3-003.
- **Terminado cuando:** RF-REP-014 CA; TST-111 (alternativa accesible al mapa).

#### BLK-F3-006 · ARCO, supresión verificable y baja de tenant · `L` · mixto
- **Alcance:** bandeja ARCO con verificación de identidad y temporizadores de 20 y 15 días (PRV-018); excepciones del art. 25 y bloqueo (PRV-020); reenvío de solicitudes recibidas por el encargado (PRV-021); supresión verificable con búsqueda en todos los almacenes y constancia (PRV-026); solicitud desde la app (UX-043, también ruta de "eliminar mi cuenta" exigida por las tiendas); `TenantOffboardingJob` con exportación completa disponible 30 días y supresión a más tardar a los 90 días de la terminación (salvo instrucción escrita del cliente), `usp_PurgeTenant` y **crypto-shredding** de la KEK (PRV-027, RF-PLT-005); runbook de vulneraciones (PRV-033).
- **Implementa:** PRV-018…021, 026, 027, 033; RF-PLT-005; NRM-056; UX-043, UX-099 (ARCO); `ENT-ArcoRequest`, `ENT-RetentionRun`, `ENT-PurgeLogEntry`, `ENT-Tenant`; API-Privacy-Admin, API-Platform.
- **Depende de:** BLK-F2-001.
- **Terminado cuando:** TST-072 (búsqueda en todos los almacenes), TST-074; TST-119 si agrega o cambia un procedimiento de `retention` (p. ej. `usp_PurgeTenant`; 06 §8); RF-PLT-005 CA1/CA2.

#### BLK-F3-007 · Consola de plataforma, acceso asistido y planes · `L` · mixto
- **Alcance:** UX-120 completo (tenants, uso, salud agregada, suspender, reactivar, extender prueba, avisos y banner); `SupportAccessGrant` aprobado por el `TenantAdmin` (≤ 72 h, solo lectura por defecto, acciones marcadas en la bitácora del tenant); planes y funciones con *feature flags* por plan (RF-PLT-002); dashboard de Hangfire en `/ops/jobs` con elevación.
- **Implementa:** RF-PLT-002, 006, 007; PRV-031; SEC-030; UX-098 (acceso asistido), UX-120; `ENT-SupportAccessGrant`, `ENT-Plan`, `ENT-FeatureFlag`; API-Platform, API-SupportAccess.
- **Depende de:** BLK-F1-034.
- **Terminado cuando:** RF-PLT-002 CA1/CA2, RF-PLT-006 CA1/CA2, RF-PLT-007 CA1/CA2.

#### BLK-F3-008 · Autoservicio, medición y facturación del servicio · `L` · mixto
- **Alcance:** alta de prueba de 14 días con correo corporativo verificado y datos de ejemplo eliminables (RF-PLT-001, UX-131); `BillingMeteringJob` (`BillableEmployee`), límites blandos y duros que **nunca impiden marcar** (RF-PLT-003); cobro mensual/anual por trabajador activo con pasarela en MXN y SPEI anual, datos fiscales, CFDI del servicio semiautomático, gracia de 15 días, suspensión según la decisión de PA-12 (RF-PLT-004); UX-100.
- **Implementa:** RF-PLT-001 (autoservicio), 003, 004; `ENT-Subscription`, `ENT-UsageDaily`, `ENT-Plan`; API-Platform.
- **Depende de:** BLK-F3-007.
- **Terminado cuando:** RF-PLT-001 CA1/CA2, RF-PLT-003 CA1, RF-PLT-004 CA1/CA2.
- **Riesgos y notas:** la pasarela y el PAC se eligen por ADR; ningún dato de trabajadores sale hacia ellos.

#### BLK-F3-009 · Rendimiento a escala y operación · `L` · infra
- **Alcance:** entorno `perf` efímero; escenarios k6 completos de 05 §20 a escala del año 1 con extrapolación al año 3; ajuste de índices y perfiles de escalado programado; Azure Workbooks y alertas completas; página de estado; runbooks; simulacros de PITR y de falla de zona; reporte mensual de SLA; prueba de resistencia de kiosco de 30 días; disparadores medidos para migrar a Hyperscale (D23).
- **Implementa:** RNF-001…006, 011, 012, 017, 022; SEC-048; RT-03.
- **Depende de:** BLK-F3-003.
- **Terminado cuando:** TST-101…105, 107, 108, 113, 117 a escala del año 1.

#### BLK-F3-010 · Endurecimiento para GA: seguridad · `L` · infra (dueño + proveedor)
- **Alcance:** modelo de amenazas actualizado; ASVS 5.0 L2 ≥ 95 % y MASVS v2 L1 + RESILIENCE; DAST nocturno; **pentest completo** (API, web, móvil offline, multi-tenant, kiosco) y corrección; simulacro de incidente con notificación ≤ 24 h.
- **Implementa:** SEC-001, 042, 046, 050, 051, 052; PRV-033.
- **Depende de:** BLK-F3-001…009.
- **Terminado cuando:** 0 críticos o altos abiertos; TST-109, TST-110; simulacro documentado.

#### BLK-F3-011 · Accesibilidad, usabilidad y localización para GA · `M` · mixto
- **Alcance:** auditoría manual WCAG 2.2 AA (NVDA, VoiceOver), TalkBack y VoiceOver en móvil, retroalimentación de kiosco; corrección de hallazgos; revisión lingüística es-MX; SUS con pilotos.
- **Implementa:** RNF-013, 014, 015, 020.
- **Depende de:** BLK-F3-004, BLK-F3-005.
- **Terminado cuando:** TST-111, TST-112 (matriz completa de ≥ 10 modelos), TST-114 (SUS ≥ 75).

#### BLK-F3-012 · Adecuación a las disposiciones de la STPS (reservado) · `M` · mixto
- **Se activa** cuando la STPS publique sus disposiciones (procedimiento en §6). **Objetivo:** adoptar el instrumento por parámetros y plantillas, con el mínimo código posible.
- **Implementa:** NRM-058; RN-240…243; RF-AUT-006; RNF-027.
- **Terminado cuando:** TST-037 repetido con los datos reales del instrumento; TST-080 con la plantilla oficial; aviso a tenants enviado.

#### BLK-F3-013 · Copia de custodia en el almacenamiento del cliente · `L` · mixto
- **Objetivo:** que cada empresa tenga una copia propia, cifrada y verificable de su **evidencia laboral** (`CustodyEvidenceRecovery`, D48), que la proteja ante la pérdida permanente de la región (D43) y la ayude a cumplir su obligación de conservar (art. 804). **No** promete reconstruir el servicio (`OperationalDisasterRecovery` sin RPO/RTO garantizado, 05 §19.2).
- **Alcance:** `ENT-CustodyExportTarget`, `ENT-CustodyExportRun`, `ENT-CustodyVerificationReceipt`, `ENT-CustodyWaiver` y la vista de estado de custodia; configuración en web con **instrucción verificable** (texto versionado, región declarada, reautenticación + MFA, D47); **dos contratos (D51):** `PushToCustomerStorage` con destinos de credencial de **solo escritura** y `CustomerPull` (descarga con MFA, acuse con hash, caducidad y borrado); **proxy de salida con validación anti-SSRF/DNS rebinding** (SEC-060); cambio de destino con aviso a todos los admins y enfriamiento de 24 h; `CustodyExportJob` incremental e idempotente (diario por defecto) que reutiliza el motor de BLK-F1-029 y el formato `jornada-ledger/v1` de BLK-F1-031, con el **alcance de 05 §19.5** (evidencia + datos maestros para interpretarla; sin fotos, coordenadas, adjuntos ni secretos); cifrado para la llave del cliente; checksum confirmado por el destino; acuse de verificación del cliente (trimestral) y renuncia por escrito; tablero de estado y RPO probatorio por tenant; alertas tras 3 días de fallas; guía de verificación con `jornada-verify`; cláusulas de instrucción y de riesgo residual en DPA y contrato.
- **Implementa:** D43, D47, D48; ADR-018 §6; SEC-060; NRM-055, NRM-056; RNF-003 (escenario de pérdida permanente); `ENT-CustodyExportTarget`, `ENT-CustodyExportRun`, `ENT-CustodyVerificationReceipt`, `ENT-CustodyWaiver`; API-Exports (`/exports/custody-target`, `/exports/custody-status`, `/exports/custody-runs`, `/exports/custody-waiver`).
- **Depende de:** BLK-F1-029, BLK-F1-031, BLK-F3-006.
- **Riesgos y notas:** el alcance creció en la v0.3 (instrucción verificable, proxy de salida anti-SSRF, acuses y renuncias); si excede el tamaño `L`, consume los 2 puntos de reserva STPS de F3 que no se hayan usado, sin mover GA.
- **Terminado cuando:** TST-100; simulacro de **recuperación probatoria** con un tenant de staging (borrar la base de staging, leer y verificar la copia del cliente con `jornada-verify` y reconstruir el paquete de autoridad; no se exige restaurar el servicio); el gate GA lo exige.

### 3.5 F4 — Fase 2 del producto (6 bloques)

#### BLK-F4-001 · Verificación facial 1:1 con prueba de vida · `L` · mixto
- **Alcance:** `IFaceVerificationProvider` (Azure AI Face con Acceso Limitado o proveedor alterno, ADR-007), enrolamiento con consentimiento expreso (PRV-008), alternativa sin penalización, revocación, menores excluidos, EIPD obligatoria, sin plantillas persistidas, cola con contrapresión, remisión declarada si el servicio está fuera de México.
- **Implementa:** RF-VER-006, 007; PRV-008…013; SEC-056; D11. **Depende de:** BLK-F1-023, aprobación de Microsoft. **Terminado cuando:** CA de RF-VER-006/007 y PRV-008…013.

#### BLK-F4-002 · Sello de tiempo RFC 3161 / NOM-151 · `M` · back
- **Alcance:** `Rfc3161TimestampAuthority` y `Nom151PscTimestampAuthority` sobre la raíz diaria; constancias en WORM; verificación en la CLI; add-on premium por tenant (D13).
- **Implementa:** NRM-013; SEC-008; 05 §5.10. **Depende de:** BLK-F1-015, BLK-F1-031. **Terminado cuando:** la CLI valida la firma del PSC y la huella; `ENT-AnchorReceipt`.

#### BLK-F4-003 · SSO empresarial OIDC/SAML · `L` · back
- **Alcance:** federación por tenant en `Jornada.Identity`, descubrimiento por dominio, "solo SSO", mapeo de grupos a roles.
- **Implementa:** RF-INT-006; SEC-025. **Depende de:** BLK-F0-006. **Terminado cuando:** RF-INT-006 CA1.

#### BLK-F4-004 · API pública, webhooks y Service Bus · `L` · back
- **Alcance:** `client_credentials` por tenant con alcances, límites por plan, webhooks firmados HMAC con reintentos y reenvío, adopción de Service Bus (disparador de ADR-011).
- **Implementa:** RF-INT-004, 005; SEC-057. **Depende de:** BLK-F3-007. **Terminado cuando:** RF-INT-004/005 CA.

#### BLK-F4-005 · Acceso temporal de inspector y documentación para peritaje · `M` · mixto
- **Alcance:** código o enlace con vigencia, alcance y bitácora; documento técnico versionado de generación, protección, corrección y verificación de registros.
- **Implementa:** RF-AUT-007; NRM-017, NRM-060. **Depende de:** BLK-F1-031. **Terminado cuando:** RF-AUT-007 CA1; NRM-060 CA.

#### BLK-F4-006 · Continuidad y escala · `L` · infra
- **Alcance:** respaldo programado y cifrado por tenant a su propio almacenamiento (D32); archivado frío verificable (RNF-031); migración a Hyperscale o base dedicada cuando se cumplan los disparadores (almacenamiento > 1 TB, E/S de log > 70 % en pico o reportes que compiten con escrituras; D23, 05 §4.7).
- **Implementa:** D23, D32; RNF-006, RNF-031. **Depende de:** BLK-F3-009. **Terminado cuando:** TST-106; restauración de un tenant desde su respaldo verificada con `jornada-verify`.

**Backlog F4 sin bloque asignado** (se detallan cuando haya demanda): marcaje asistido por supervisor (RF-MAR-018), planificador visual de turnos e intercambios (RF-TUR-011), sincronización con HRIS (RF-INT-007), padrón NOM-037 (NRM-052), reportes programados (RF-REP-013), reglas de acumulación de retardos (RF-INC-013), CFDI automático del servicio vía PAC (RF-PLT-004), *pinning* de certificados (SEC-040), CMK (SEC-033), spike de Ledger tables (SEC-010), analítica seudónima (PRV-038), conciliación extra registrada vs. pagada (NRM-059).

### 3.6 Resumen numérico

| Fase | Bloques | S | M | L | Puntos |
|---|---|---|---|---|---|
| F0 | 12 | 0 | 4 | 8 | 32 |
| F1 | 34 | 0 | 8 | 26 | 94 |
| F2 | 12 | 0 | 3 | 9 | 33 |
| F3 | 13 | 0 | 3 | 10 | 36 |
| F4 | 6 | 0 | 2 | 4 | 16 (sin calendario) |
| **Total** | **77** | 0 | 20 | 57 | **211** |

No hay bloques `S` a propósito: el costo fijo de cada bloque (prompt, revisión, CI) no compensa bloques de un día; las tareas pequeñas se agrupan en el bloque más afín o se hacen como "mantenimiento" fuera del catálogo.

### 3.7 Correspondencia bloque → entidades (06) y grupos de endpoints (07)

Generada con `python3 tools/build_matrix.py --blk-table` (13-nov-2026; regenerada el 12-dic-2026) a partir de: entidades citadas en el bloque (`ENT-*` o nombre del glosario), rutas `/api/v1/…` citadas y grupos `API-*` cuyos renglones en 07 trazan un RF que el bloque implementa, salvo las rutas en las que 07 nombra a su bloque dueño (`dueño: BLK-…`, 07 §3), cuyo grupo va solo a ese bloque; revisada, sin ediciones a mano: la tabla es la salida del generador, fila por fila. Todos los IDs existen en 06/07 (`tools/check_refs.py`: 0 referencias rotas). "—" = bloque transversal (repositorio, CI/CD, IaC, spike, base de clientes, rendimiento, endurecimiento) o de Fase 2 sin entidades propias en 06. Si un bloque toca una entidad o un grupo que no aparece aquí, el agente lo declara en el PR y se actualiza esta tabla.

| Bloque | Entidades (06) | Grupos de endpoints (07) |
|---|---|---|
| BLK-F0-001 | — | — |
| BLK-F0-002 | — | — |
| BLK-F0-003 | — | — |
| BLK-F0-004 | — | — |
| BLK-F0-005 | ENT-IdempotencyRecord, ENT-InboxMessage, ENT-OutboxMessage | — |
| BLK-F0-006 | ENT-TenantMembership, ENT-User | — |
| BLK-F0-007 | ENT-Role, ENT-RoleAssignment | — |
| BLK-F0-008 | — | — |
| BLK-F0-009 | — | — |
| BLK-F0-010 | — | — |
| BLK-F0-011 | — | — |
| BLK-F0-012 | ENT-Punch | API-Punches |
| BLK-F1-001 | ENT-AuthorityExportTemplate, ENT-RegulatoryParameter, ENT-RegulatoryParameterSet, ENT-StatutoryHoliday | API-Admin-Policies, API-Exports, API-Platform |
| BLK-F1-002 | ENT-Department, ENT-Employee, ENT-EmployeeAssignment, ENT-Employer, ENT-EmployerRegistration, ENT-Employment, ENT-ManagerAssignment, ENT-RoleAssignment, ENT-Team, ENT-TenantDataKey, ENT-WorkSite, ENT-WorkSiteEmployer | API-Admin-Organization, API-Admin-Policies, API-Approvals, API-Platform |
| BLK-F1-003 | ENT-AuditEntry, ENT-ChainHead, ENT-LedgerEntry | API-Admin-Policies, API-Punches |
| BLK-F1-004 | ENT-HolidayCalendar, ENT-HybridPattern, ENT-ScheduleAssignment, ENT-TeleworkLocation, ENT-WorkModeAssignment, ENT-WorkSchedule | API-Admin-Policies |
| BLK-F1-005 | ENT-PolicyGroup, ENT-VerificationRule | API-Admin-Organization, API-Admin-Policies, API-Me |
| BLK-F1-006 | ENT-EmployeePunchState, ENT-LedgerEntry, ENT-Punch, ENT-PunchAnnotation, ENT-PunchAttempt, ENT-PunchNote, ENT-PunchStatusChange, ENT-PunchView | API-Punches, API-Sync, API-System |
| BLK-F1-007 | ENT-AllowedIpRange | API-Admin-Organization, API-Punches |
| BLK-F1-008 | — | API-Admin-Organization, API-Admin-Policies |
| BLK-F1-009 | ENT-ActivationCode, ENT-IdempotencyRecord, ENT-ImportJob, ENT-Invitation, ENT-User | API-Admin-Organization, API-Session |
| BLK-F1-010 | ENT-Geofence, ENT-GeofenceVersion, ENT-Municipality, ENT-Punch, ENT-PunchLocation | API-Geofences |
| BLK-F1-011 | ENT-EmployeeDevice, ENT-OpenIddictStore | API-Devices |
| BLK-F1-012 | — | API-Me, API-Punches |
| BLK-F1-013 | ENT-EmployeeDevice, ENT-Punch, ENT-PunchAttempt, ENT-PunchView, ENT-RejectedSubmission | API-Devices, API-Sync |
| BLK-F1-014 | — | API-Devices, API-Sync |
| BLK-F1-015 | ENT-AuditChainHead, ENT-DailyAnchor, ENT-DailyMerkleRoot | API-Integrity |
| BLK-F1-016 | ENT-WorkdayRecord | API-Me |
| BLK-F1-017 | ENT-DailyEmployeeFact, ENT-MissingPunch, ENT-RecalcQueue, ENT-WorkdayRecord | — |
| BLK-F1-018 | ENT-PunchStatusChange, ENT-RiskSignal | API-PunchReviews |
| BLK-F1-019 | ENT-PunchCorrection, ENT-PunchCorrectionEvent | API-Corrections, API-Me |
| BLK-F1-020 | ENT-AgreementAcceptance, ENT-ConsentEvent, ENT-DpaAcceptance, ENT-EmployeeAgreementStatus, ENT-PrivacyNotice, ENT-TimeRecordingAgreement, ENT-TimeRecordingAgreementVersion | API-Admin-Policies, API-Agreement, API-Privacy |
| BLK-F1-021 | ENT-DeviceToken, ENT-MissingPunchEscalationNotice, ENT-MissingPunchReconciliation, ENT-Notification, ENT-NotificationDelivery | API-Notifications |
| BLK-F1-022 | — | API-Corrections, API-Me, API-Team |
| BLK-F1-023 | ENT-PunchEvidence | API-Punches |
| BLK-F1-024 | ENT-Kiosk, ENT-KioskPairingCode, ENT-KioskStatus | API-Kiosks |
| BLK-F1-025 | — | — |
| BLK-F1-026 | ENT-PunchEvidence, ENT-PunchLocation, ENT-PunchView | API-PunchReviews, API-Punches |
| BLK-F1-027 | ENT-ExportJob, ENT-PublicVerificationRecord | API-Exports, API-Me, API-Punches, API-Reports |
| BLK-F1-028 | ENT-AttendanceEvent, ENT-AttendanceNote, ENT-PolicyValue, ENT-PunchCorrectionOperationOutcome, ENT-Timesheet, ENT-TimesheetAcknowledgement, ENT-TimesheetObjectionCase, ENT-TimesheetObjectionCaseLink, ENT-TimesheetObjectionCaseOperation | API-Reports, API-Timesheets |
| BLK-F1-029 | ENT-AuditEntry, ENT-ExportJob, ENT-RegulatoryParameterSet | API-Admin-Policies, API-Exports, API-Platform |
| BLK-F1-030 | ENT-DailyAnchor, ENT-DailyMerkleRoot, ENT-ExportFile, ENT-ExportJob, ENT-LedgerEntry | API-Exports, API-Integrity |
| BLK-F1-031 | ENT-PublicVerificationRecord | API-Exports, API-Integrity, API-Me, API-PublicVerify |
| BLK-F1-032 | ENT-DailyEmployeeFact, ENT-ExportFile, ENT-ExportJob, ENT-WorkdayRecord | API-Exports, API-Reports, API-Team |
| BLK-F1-033 | ENT-ArcoRequest, ENT-AuditChainHead, ENT-AuditEntry, ENT-AuditEntryNetwork, ENT-LegalHold, ENT-PurgeLogEntry, ENT-RetentionRun, ENT-TenantMembership | API-Privacy-Admin |
| BLK-F1-034 | — | — |
| BLK-F2-001 | ENT-AuditEntryNetwork, ENT-LegalHold, ENT-PurgeLogEntry, ENT-RejectedSubmission, ENT-RequestNote, ENT-RetentionPolicy, ENT-RetentionRun | API-Admin-Policies, API-Privacy-Admin |
| BLK-F2-002 | ENT-Kiosk, ENT-KioskCredential | API-Kiosks, API-Punches, API-Sync |
| BLK-F2-003 | ENT-ShiftOverride, ENT-ShiftRotation, ENT-WorkScheduleVersion, ENT-WorkWeekDistribution | API-Admin-Policies |
| BLK-F2-004 | ENT-ApprovalDelegation, ENT-ApprovalRoute, ENT-ApprovalRouteSnapshot, ENT-ApprovalStep, ENT-MedicalLeave, ENT-PunchCorrection, ENT-Request, ENT-RequestEvent | API-Admin-Organization, API-Admin-Policies, API-Approvals, API-Requests, API-Team |
| BLK-F2-005 | ENT-EarlyDepartureNotice, ENT-EarlyDepartureRequest, ENT-HourlyLeaveRequest, ENT-Incident, ENT-Justification, ENT-LateArrivalNotice, ENT-LateArrivalPermissionRequest, ENT-Request | API-Admin-Policies, API-Notices, API-Requests |
| BLK-F2-006 | ENT-BusinessTrip, ENT-TeleworkLocation, ENT-WorkModeException | API-Admin-Policies |
| BLK-F2-007 | ENT-Notification, ENT-NotificationPreference | API-Notifications |
| BLK-F2-008 | ENT-CollectiveVacation, ENT-VacationBalance, ENT-VacationEntitlementPeriod, ENT-VacationLedgerEntry, ENT-VacationStatement | API-Admin-Organization, API-Vacations |
| BLK-F2-009 | — | API-Vacations |
| BLK-F2-010 | ENT-Absence, ENT-AbsenceNotice, ENT-AbsenceType, ENT-Attachment, ENT-MedicalLeave, ENT-UnjustifiedAbsence | API-Admin-Policies, API-Notices, API-Requests |
| BLK-F2-011 | ENT-ComplianceAlert, ENT-EmergencyExtension, ENT-OvertimeRecord, ENT-OvertimeRequest, ENT-WorkweekRecord | API-Overtime, API-Reports, API-Requests |
| BLK-F2-012 | ENT-CorrectionBatch | API-Corrections |
| BLK-F3-001 | ENT-ExtemporaneousAdjustment, ENT-FactSnapshot, ENT-PayPeriod, ENT-PayPeriodClose | API-Admin-Policies, API-PayPeriods |
| BLK-F3-002 | ENT-ExportJob, ENT-PayrollExportLayout | API-Admin-Policies, API-Exports |
| BLK-F3-003 | ENT-AlertFact, ENT-CorrectionFact, ENT-DailyEmployeeFact, ENT-DailySignalFact, ENT-FactSnapshot, ENT-PeriodUnitFact, ENT-ReportDimension, ENT-RequestFact, ENT-VacationPeriodFact, ENT-WeeklyEmployeeFact | API-Metrics, API-Reports |
| BLK-F3-004 | — | API-Exports, API-Reports |
| BLK-F3-005 | ENT-AlertFact, ENT-ComplianceAlert | API-Reports |
| BLK-F3-006 | ENT-ArcoRequest, ENT-PurgeLogEntry, ENT-RetentionRun, ENT-Tenant | API-Platform, API-Privacy-Admin |
| BLK-F3-007 | ENT-FeatureFlag, ENT-Plan, ENT-SupportAccessGrant | API-Platform, API-SupportAccess |
| BLK-F3-008 | ENT-Plan, ENT-Subscription, ENT-UsageDaily | API-Platform |
| BLK-F3-009 | — | — |
| BLK-F3-010 | — | — |
| BLK-F3-011 | — | — |
| BLK-F3-012 | — | API-Exports, API-Platform |
| BLK-F3-013 | ENT-CustodyExportRun, ENT-CustodyExportTarget, ENT-CustodyVerificationReceipt, ENT-CustodyWaiver | API-Exports |
| BLK-F4-001 | — | — |
| BLK-F4-002 | ENT-AnchorReceipt | — |
| BLK-F4-003 | — | — |
| BLK-F4-004 | — | — |
| BLK-F4-005 | — | — |
| BLK-F4-006 | — | API-Platform |

---

## 4. Plantilla de prompt por bloque

### 4.1 Reglas permanentes del repositorio (`AGENTS.md`)

Lo que vale para **todos** los bloques vive en `AGENTS.md` (BLK-F0-001) y el prompt de cada bloque no lo repite. Contenido mínimo:

1. **Fuente de verdad:** `docs/normative/<versión>/` (versión congelada indicada en el prompt; entrada: `AI-00_README_FIRST.md`). Orden de precedencia ante contradicciones: `README.md` (D1–D63) > ADR aceptados > `03` (reglas) > `05` (arquitectura) > `06`/`07` (forma de datos y contrato) > `02` > `09`. Nunca modificar `docs/` en un PR de código: proponer el cambio en la sección "Cambios a docs propuestos" del PR.
2. **Idioma:** código, identificadores, tablas y commits en inglés con los nombres del glosario de 02 §7; textos de UI, mensajes de error visibles y documentación en español de México mediante i18n.
3. **Estructura:** la de 05 §3.3 y §15.1; un módulo no referencia el proyecto interno de otro (solo `*.Contracts`); nada de EF/ASP.NET/Azure en `Domain/`.
4. **Prohibido:** MediatR, MassTransit, AutoMapper, FluentAssertions, Polly directo (05 §3.4); `FromSqlRaw` con interpolación; floats en formas canónicas; `DateTime.Now`/`UtcNow` (usar `TimeProvider`/NodaTime); zonas que no sean IANA; dependencias nuevas sin justificación y licencia permisiva declaradas en el PR.
5. **Invariantes que nunca se debilitan:** RLS y filtros de tenant; tablas append-only; cadena de hashes (`jornada-ledger/v1` congelada); sin datos personales en logs, telemetría, eventos de integración ni notificaciones push/correo (D26); nunca descartar un marcaje real (D18); nunca crear marcajes automáticos (P-2).
6. **Pruebas:** toda regla con prueba unitaria; todo endpoint en la matriz de permisos y en la suite de aislamiento; toda tabla nueva con cobertura RLS; casos legales como *fixtures* YAML. Comandos: `dotnet build -warnaserror`, `dotnet test`, `pnpm -r typecheck lint test`, `pnpm --filter web e2e`, `maestro test apps/mobile/.maestro` (cuando aplique).
7. **Ambigüedad:** no inventar. Elegir la opción más conservadora (la que no pierde datos, no expone datos y no relaja seguridad), marcarla con `SUPUESTO:` en el código o el PR y listar la `PREGUNTA ABIERTA` en el PR.
8. **Entrega:** rama `blk/<fase>-<###>-<slug>`, commits `feat(BLK-F1-013): …`, **PR en Draft** con la plantilla; adjuntar el reporte de autoverificación (§4.2, sección 9). No hacer merge.

### 4.2 Plantilla

```markdown
# Prompt — BLK-<FASE>-### · <Título>
Versión de docs: {{DOCS_TAG}} · Tamaño: S|M|L · Carril: … · Fecha: …

## 1. Contexto mínimo
- Qué es el producto en 2 líneas y qué problema resuelve este bloque.
- Qué existe ya en `main` (bloques previos relevantes y sus contratos públicos: interfaces, endpoints, tablas).
- Qué NO existe todavía y no debes simular salvo con dobles de prueba.

## 2. Documentos a leer (en este orden), con IDs
- <archivo> §<sección>: <IDs> — para qué sirve en este bloque.
- Decisiones vinculantes aplicables: D…, ADR-…
- Si `06`/`07` contradicen a `05`: forma del dato/contrato según 06/07; semántica según 05 y 03; documenta la diferencia.

## 3. Alcance (qué entra)
- Lista verificable de capacidades, endpoints, tablas, jobs, pantallas.

## 4. Fuera de alcance (qué NO entra)
- Lista explícita, con el bloque que lo implementará.

## 5. Restricciones de arquitectura
- Módulo(s) y carpetas donde va el código; contratos que se pueden consumir.
- Patrones obligatorios (comando/consulta, outbox, ledger en la misma transacción, TenantScope en jobs…).
- Rendimiento, seguridad y privacidad específicos del bloque.

## 6. Diseño esperado (guía, no dogma)
- Pasos, funciones puras sugeridas, nombres, estados, casos borde conocidos.

## 7. Pruebas requeridas
- Unitarias (incluye CP-## de 03 como fixtures cuando aplique).
- Integración con Testcontainers (RLS, aislamiento, append-only, idempotencia…).
- Contrato (OpenAPI, cliente generado, payloads dorados).
- E2E (Playwright / Maestro) si hay UI.
- IDs TST-### de 11 que deben quedar verdes.

## 8. Definición de terminado
- [ ] CA de los RF listados, cada uno con una prueba nombrada `RF_XXX_NNN_CAn_...` (TST-090; `tools/check_rf_tests.py` lo verifica).
- [ ] TST/CP listados verdes en CI; criterios D/C/E de los SEC/PRV listados con prueba o evidencia (TST-093).
- [ ] CI completo verde (build sin warnings, arquitectura, paquetes prohibidos, OpenAPI sin cambios incompatibles, cliente regenerado); `claude-review` no cuenta aquí, porque en borradores termina en rojo a propósito (D52).
- [ ] Revisión de seguridad por agentes (D52): **no la marca el agente en el borrador**; se verifica en el gate G2b de §5.1, después de que el dueño marque el PR como Ready.
- [ ] Dependencias directas nuevas o con versión mayor declaradas en el PR con licencia SPDX y justificación, contra 05 §3.4.1 (D52).
- [ ] Migraciones expand/contract; cobertura RLS; scripts de seguridad idempotentes.
- [ ] Sin datos personales en logs (TST-076) y, si hay UI, axe sin violaciones serious/critical y cadenas i18n.
- [ ] Documentación técnica del módulo actualizada (README del módulo o comentarios XML de contratos).
- [ ] PR Draft con la plantilla completa.

## 9. Formato del PR Draft
Título: `[BLK-<FASE>-###] <Título>`
Secciones:
1. Resumen (≤ 10 líneas).
2. Trazabilidad: tabla ID (RF/RN/NRM/SEC/PRV/UX/TST) → archivo(s) → prueba(s).
3. Decisiones y `SUPUESTO:` tomados; dependencias directas nuevas o con versión mayor, con licencia SPDX y justificación (05 §3.4.1).
4. `PREGUNTA ABIERTA:` para el dueño.
5. Migraciones: DDL resumido, clasificación expand/contract, impacto en ruta caliente.
6. Pruebas: comandos ejecutados y resultado; capturas o video (UI); métricas (rendimiento).
7. Checklist de gates (§5.2 de 10) marcada por el agente.
8. Cambios a docs propuestos (si los hay).
9. Reporte de autoverificación: qué revisaste contra cada sección de este prompt y qué quedó pendiente.
```

### 4.3 Ejemplo completo: BLK-F1-013 · Sincronización offline: servidor

```markdown
# Prompt — BLK-F1-013 · Sincronización offline: servidor
Versión de docs: {{DOCS_TAG}} · Tamaño: L · Carril: back · Rama: blk/f1-013-sync-servidor

## 1. Contexto mínimo
Jornada es un SaaS multi-tenant de registro electrónico de jornada (LFT art. 132 fr. XXXIV). La app
móvil captura marcajes sin conexión, los guarda cifrados y los firma con una llave P-256 no exportable
del dispositivo. Este bloque implementa el ENDPOINT DE SERVIDOR que recibe esos lotes, los verifica,
calcula la hora confiable, agrega señales de riesgo y los registra sin perder ni duplicar nada.

Ya existe en main:
- BLK-F1-003: `IIntegrityLedger.AppendAsync`, canonicalizador JCS en `Jornada.Verifier` (`Jcs.Canonicalize`).
- BLK-F1-006: `RecordPunchCommandHandler` con la tubería de 05 §7.1 (contexto, evaluadores, detectores,
  `VerificationDecisionPolicy`, persistencia de `Punch`, `PunchView`, `EmployeePunchState`, ledger, outbox),
  idempotencia por (TenantId, ClientPunchId) y `GET /api/v1/time`.
- BLK-F1-010: `GeofenceEvaluator`, `FreeLocationEvaluator`, `PunchLocation` cifrada con compromiso.
- BLK-F1-011: `EmployeeDevice` (deviceId, employeeId, publicKeyJwk, keyStorage, status, revokedAtUtc),
  ADR-021 con el formato de firma decidido en el spike y vectores dorados de firmas reales.
No existe todavía: la cola del cliente (BLK-F1-014), la subida de selfies (BLK-F1-023), la evaluación
de QR (BLK-F1-024), los detectores asíncronos (BLK-F1-018). No los implementes.

## 2. Documentos a leer (en este orden)
1. README.md D18 (nunca rechazar salvo falla criptográfica o de identidad), D25 (ventana offline 72 h,
   máx. 7 días; fuera de ventana → "en revisión", nunca descartar).
2. adr/ADR-005 y adr/ADR-021 (resultado del spike: formato de firma, monotónico, bootId).
3. 05-arquitectura.md §6.2 (sobre y firma), §6.4 (protocolo), §6.5 (hora oficial), §6.6 (límites),
   §7.1 (tubería), §13.4 (lotes), §14 puntos 3, 7, 10 y 11.
4. 03-reglas-de-negocio.md RN-001, RN-007, RN-008, RN-023, RN-024, RN-143 (catálogo y severidades),
   RN-144, RN-151 (revocación antes/después de la captura), RN-180; CP-30 y CP-31.
5. 02-vision-y-requisitos.md RF-MAR-005, RF-MAR-006 (CA2), RF-MAR-007 (CA1), RF-VER-013 (CA2),
   RNF-007, RNF-008, RNF-009, RNF-028.
6. 08-privacidad-y-seguridad.md SEC-011, SEC-012, SEC-013, SEC-014, SEC-021; §6 filas F07, F08, F09.
7. 07-api.md, sección de sincronización (si existe). Forma del contrato según 07; semántica según 05/03.
   Si 07 no define algo que necesitas, sigue 05 §6.4 y documenta la decisión.
8. 11-estrategia-de-pruebas.md TST-030, 031, 054, 055, 056, 057, 060.

## 3. Alcance
- `POST /api/v1/sync/punches`: cuerpo `{ items: [{ envelope, signature }] }`, 1–50 elementos.
  Respuesta 200 con un resultado por elemento, en el orden recibido:
  `accepted {clientPunchId, punchId, folio, entryHashShort, status}` |
  `duplicate {clientPunchId, punchId, folio, status}` |
  `rejected {clientPunchId, reason}` | `retryLater {clientPunchId, retryAfterSeconds}`.
- Validación del sobre v1 (05 §6.2): esquema, tamaños, coordenadas como strings, `v == 1`.
- Verificación de firma ECDSA P-256 / SHA-256 sobre UTF-8(JCS(envelope)) con la llave del dispositivo,
  en el formato fijado en ADR-021.
- Identidad: el trabajador del marcaje es el vinculado al dispositivo. El dispositivo se busca solo en el
  tenant del canal: uno de otro tenant es `UnknownDevice`, antes de la firma y con la misma respuesta que uno
  inexistente. El token debe ser del trabajador vinculado: si es de otro usuario no se guarda ni se acusa nada
  y la cola conserva el elemento (07 §4.4; RF-VER-013 CA2 trata del drenado de un dispositivo revocado, no de
  esto). Un `employeeId` del sobre distinto del vinculado → marcaje del vinculado con `DeviceMismatch`, en revisión.
- Rechazos (no crean `Punch`; se guardan en `time.RejectedSubmission` con hash del sobre, motivo y
  dispositivo): `MalformedEnvelope`, `UnknownDevice`, `SignatureInvalid` y `EmployeeDeviceMismatch` (solo el
  `deviceId` del lote distinto del del sobre, 07 §4.2). Ningún otro motivo rechaza, salvo `ClientPunchIdConflict`.
- Idempotencia (RN-023): (TenantId, ClientPunchId) existente → comparar trabajador, dispositivo/kiosco y
  `EnvelopeSha256` con el original. Si los tres coinciden → `Duplicate` con el original. Si alguno difiere →
  `Rejected` con `reason: ClientPunchIdConflict`, **sin ningún dato del original**, registrar
  `RejectedSubmission`; no crear nada (TST-094, TST-095).
- Hora confiable (RN-007) como función pura `TrustedTimeCalculator.Compute(input) → TrustedTimeResult`,
  implementada **literalmente desde el pseudocódigo y la tabla de decisión de RN-007** (no desde este resumen):
  - guardar primero `ClaimedTimeJcs` = JCS del bloque `time` y su SHA-256 (D50); nunca se modifica;
  - predicado único `HasUsableAnchor` = `timeToken` válido para este `deviceId` y `serverInstant` **y** `bootId`
    presente y mismo **y** monotónico presente y no regresivo **y** delta monotónico ≤ 14 días **y**
    `serverInstant ≤ ServerReceivedAt` (sin `bootId` o sin monotónico → `AnchorDataMissing`, en el orden de RN-007);
  - verdadero → `lastSync.serverInstant + (monotonicNs − lastSync.monotonicNs)`, `MonotonicEstimate`,
    `AnchoredEstimate`, `timeBound.notBefore` = ancla;
  - falso → `deviceWallClock − EmployeeDevice.LastClockOffsetMs` (medido por el servidor en `GET /time`
    autenticado; sin ese dato, `Unverifiable`), `UnanchoredEstimate`, `notBefore = null`, `TimeUnverifiable`
    con la primera condición fallida en `TimeUncertaintyReason`;
  - acotar a ≤ ServerReceivedAt; si se acota → `ClockSkewExceeded` (una sola vez) y `ClampedToReceipt`;
  - |ClockSkew| exacto, a ms enteros, > `P.Verification.clock_skew_threshold_seconds` (300) → `ClockSkewExceeded`
    (Medium offline); la igualdad no da señal y `ClockSkewSeconds` es solo informativo (RN-001, RN-008).
- Ventana offline (D25, RN-008): SyncDelay > `P.Verification.offline_max_window_hours` (72; máx. 168)
  → `OfflineDelayExceeded`; con `keyStorage = Software` la ventana es 24 h (`WeakKeyStorage`).
- `deviceSeq` (05 §6.2): una `SequenceGap` (Low) por hecho con detalle tipado (hueco, `Behind`, repetición)
  contra el mayor observado (`LastDeviceSeq`, nunca baja); repetido con otro `clientPunchId` → además
  `DeviceSequenceRepeated` en la auditoría; `Duplicate` y `deviceSeq` nulo no dan señal.
- Vínculo y revocación: tabla de RN-151, con la recepción y no con la estimación (recibido antes de la
  revocación → `DeviceRevokedAfterCapture`; si no, revisión forzada con su causa); la sincronización no da
  `AttemptRecorded` (`DeviceRevokedBeforeCapture`) mientras no haya regla ratificada.
- Reutilizar la tubería de BLK-F1-006 (contexto, evaluadores, detectores síncronos, decisión RN-144,
  persistencia, ledger con `offline: true`, `occurredAtSource`, `envelopeSha256`, `deviceSignature`,
  outbox). Refactoriza para que el handler reciba un `PunchSubmission` con `TimeSource`; no dupliques lógica.
- Persistencia por lote: validar todos los elementos (puro), luego una transacción con los aceptados y
  los rechazos en orden de `deviceSeq`. Ante error transitorio, reintentar el lote (idempotente); ante
  error no transitorio de un elemento, procesar ese lote elemento por elemento.
- Rate limiting: partición "sync" (por dispositivo y por tenant) con prioridad menor que el marcaje en
  línea; `429` + `Retry-After`.
- `/api/v1/sync/*` exento de `426 Upgrade Required` (RNF-028).

## 4. Fuera de alcance
- Cola cifrada y reintentos del cliente (BLK-F1-014).
- `PUT /punches/{clientPunchId}/selfie` (BLK-F1-023): solo guarda `selfieSha256` del sobre.
- Evaluación del QR (BLK-F1-024): si el sobre trae `qr`, guárdalo y deja el método `Pending`.
- Detectores asíncronos `SharedDevice`, `ImpossibleTravel`, `QrTokenReplayed` (BLK-F1-018/024).
- Recálculo de jornada (ya lo dispara el outbox `WorkdayInputsChangedV1` de BLK-F1-006).

## 5. Restricciones de arquitectura
- Módulo `Jornada.Modules.TimeTracking`:
  `Application/Sync/SyncPunchBatch/{SyncPunchBatchCommand, Handler, Validator}.cs`,
  `Domain/Time/TrustedTimeCalculator.cs`, `Domain/Sync/EnvelopeV1.cs`,
  `Infrastructure/Crypto/EnvelopeSignatureVerifier.cs` (System.Security.Cryptography.ECDsa),
  `Endpoints/SyncEndpoints.cs`. Contratos nuevos en `TimeTracking.Contracts` solo si otro módulo los usa.
- JCS: usar `Jornada.Verifier.Jcs`; no escribir otro canonicalizador.
- Tiempo: `TimeProvider` y NodaTime; nada de `DateTime.UtcNow`. `ServerReceivedAt` se toma una vez por lote.
- Sin paquetes NuGet nuevos.
- Tablas nuevas (`time.RejectedSubmission`; columnas nuevas en `EmployeeDevice` si hacen falta):
  migración aditiva, `TenantId` primera columna de la clave agrupada, cobertura RLS, append-only para
  `RejectedSubmission` (DENY + trigger).
- Logs: nunca coordenadas, firma, sobre ni IDs sin seudonimizar. Métrica `punch.sync.lag`.
- Contrato OpenAPI con `TypedResults`; `oasdiff` sin cambios incompatibles.

## 6. Diseño esperado (guía)
1. Endpoint → `SyncPunchBatchCommand(items, tokenContext, receivedAt)`.
2. Por elemento, en una función pura `ValidateSubmission(item, deviceSnapshot, policy, receivedAt)`:
   parse → dispositivo (del tenant del canal) → firma → remitente → identidad → hora confiable → vínculo y
   revocación → ventana → deviceSeq. Resultado: `Rejected(reason)`, `Candidate(submission, signals, causas de
   revisión forzada)`, remitente ajeno (sin efecto) o falla del servidor (`RetryLater`).
3. Idempotencia contra BD para los candidatos (una consulta por lote).
4. `RecordPunchPipeline.Process(candidate)` para cada candidato, dentro de la transacción del lote.
5. Armar la respuesta en el orden de entrada.
Casos borde: lote vacío o > 50 → 400; dispositivo de otro tenant → `UnknownDevice`, como uno inexistente; dos elementos
con el mismo `clientPunchId` en el mismo lote → el segundo es `duplicate`.

## 7. Pruebas requeridas
Unitarias (xUnit v3 + Shouldly; propiedades con CsCheck):
- `TrustedTimeCalculator`: CP-30 (sin reinicio → 10:00:00 y skew 1,800 s; con reinicio → `TimeUnverifiable`),
  monotónico que retrocede, lastSync > 14 días, acotamiento a ServerReceivedAt; propiedad: con mismo
  bootId el resultado no depende de deviceWallClock.
- `EnvelopeSignatureVerifier`: vectores dorados de ADR-021 (válidos), un byte alterado, otra llave,
  formato de firma incorrecto.
- `ValidateSubmission`: cada motivo de rechazo y cada señal.
Integración (Testcontainers SQL Server):
- TST-055: el mismo lote 3 veces → un `Punch` por `clientPunchId`; respuestas `duplicate`.
- TST-031 (b): `ClockIn` en línea 09:10 + `ClockIn` offline 08:55 sincronizado a las 12:00 → ambos
  conservados; el de 09:10 `UnderReview` con `OutOfSequence`.
- TST-054: firma inválida → `RejectedSubmission`, sin `Punch`; recibido antes de la revocación →
  `DeviceRevokedAfterCapture`; recibido después → revisión forzada con su causa, nunca intento (RN-151).
- TST-057: 80 h con ventana 72 → `UnderReview` + `OfflineDelayExceeded`; con ventana 168 → `Valid`;
  llave de software con 30 h → `OfflineDelayExceeded`.
- TST-056: variantes de hora (reinicio, lastSync viejo, reloj adelantado).
- Ledger: cada aceptado tiene entrada `PunchRecorded` con `offline: true` y la cadena verifica.
- RLS/aislamiento: token del tenant A con dispositivo del tenant B (firma válida, falsa o llave dañada) →
  `UnknownDevice`, igual que un dispositivo inexistente, sin leer ni escribir en B.
Contrato:
- TST-060: payloads dorados de las versiones N-1 y N-2 (`tests/contract/sync/v1/*.json`) aceptados con
  `X-App-Version` antigua mientras `/api/v1/punches` responde 426.
Rendimiento (informativo, no bloqueante):
- Lote de 50 en Testcontainers: registrar p95; script k6 `tests/load/sync-storm.js` con sobres prefirmados
  por el generador sintético (no se ejecuta en el PR).

## 8. Definición de terminado
- [ ] RF-MAR-006 CA2, RF-MAR-007 CA1, RF-VER-013 CA2 con pruebas nombradas.
- [ ] TST-030, 031(b), 054, 055, 056, 057, 060 verdes.
- [ ] CI completo verde; OpenAPI y cliente regenerados sin cambios incompatibles.
- [ ] Migración aditiva; cobertura RLS y append-only de `RejectedSubmission`.
- [ ] Sin datos personales en logs (TST-076 sobre el endpoint).
- [ ] `docs` sin cambios; diferencias con 07 explicadas en el PR.
- [ ] PR Draft con la plantilla, incluida la tabla de trazabilidad y el reporte de autoverificación.

## 9. Formato del PR Draft
Plantilla de 10 §4.2, sección 9. Título: `[BLK-F1-013] Sincronización offline: servidor`.
Incluye en "Decisiones" el formato de firma usado, la fuente del último desfase conocido y la política
de reintento del lote.

## 10. Si algo no cuadra
Si 03, 05, 07 o ADR-021 se contradicen en algo que cambia el resultado de un marcaje, NO elijas en
silencio: implementa la opción que acepta el marcaje como `UnderReview` con la señal más severa
aplicable, márcala `SUPUESTO:` y súbela como `PREGUNTA ABIERTA` en el PR.
```

---

## 5. Gates de revisión

### 5.1 Flujo por bloque

| Gate | Quién | Qué se verifica | Salida |
|---|---|---|---|
| **G0 Listo para empezar** | Dueño | Dependencias con merge; IDs resueltos en la versión de docs; preguntas abiertas que afectan al bloque respondidas o asumidas por escrito; *fixtures* disponibles; prompt revisado con la plantilla | Prompt publicado y bloque "en curso" |
| **G1 PR Draft verde** | Agente + CI | CI completo verde (salvo `claude-review`, que en borradores termina en rojo a propósito, D52); autoverificación del agente; checklist de §5.2 marcada por el agente | PR Draft con etiqueta `ready-for-owner` |
| **G2 Revisión del dueño** | Dueño | Lectura del diff con §5.2; casos borde; nombres del glosario; pruebas que realmente prueban (no *mocks* de lo que se quiere probar) | Comentarios → el agente corrige (máx. 2 rondas; si hay una 3.ª, se replantea el bloque) |
| **G2b Revisión por agentes (D52)** | Dueño + agente | Tras G2 el dueño marca el PR como Ready, lo que dispara `claude-code-review.yml`; el check `claude-review` termina en verde y sin hallazgos `BLOCKER`; los hallazgos los corrige el agente con las mismas rondas que G2 (máx. 2; una 3.ª replantea el bloque). Si la revisión no corre (PR de Dependabot, de forks o que modifica el workflow), no hay revisión automática y el dueño decide en G4 (hueco aceptado en D52) | Check `claude-review` en verde en el PR listo |
| **G3 Verificación desplegada** | Dueño | Despliegue en `dev` (o `staging` para cambios de infraestructura, seguridad o integridad); *smoke*; para UI: revisión visual en 360 px y 1280 px; para móvil: prueba en el dispositivo de referencia de gama baja | Evidencia en el PR (capturas, video, salida de comandos) |
| **G4 Merge** | Dueño | Aprobación (los PR los abre la identidad del agente; el dueño aprueba como `CODEOWNER`) y *squash merge* | Bloque cerrado; changelog |

**Alineación normativa (README §1.3, resolución del 10-dic-2026):** un PR de código puede implementar de forma incompleta lo que pide la especificación vigente, sin acreditar lo que falte (D54), pero ningún PR de código implementa un cambio **incompatible** con ella hasta que se fusione el PR de documentación normativa que la alinea (RF, RN, contratos de API, ADR, bloques, pruebas y matriz 12, según corresponda). Ese PR es una dependencia más de G0, el dueño lo verifica en G2 y, mientras no se fusione, el PR de código no pasa a G4. La autorización previa del dueño para PR de código se conserva dentro de su alcance, condicionada a esta alineación y a G1–G4 (incluido G2b); los PR de documentación normativa los fusiona solo el dueño.

### 5.2 Checklists por bloque (G2)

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

### 5.3 Gates por fase

| Gate | Criterios (todos obligatorios) |
|---|---|
| **F0 → F1** (H0) | Bloques F0 con merge · CI de PR ≤ 15 min (p50) · cobertura RLS y suite de aislamiento activas · `dev` y `staging` desplegados por pipeline con residencia verificada · esqueleto caminante E2E verde en `dev` · ADR-021 del spike con veredicto · cuentas de Apple y Google activas · `docs/` etiquetados con la etiqueta real aprobada por el dueño (`{{DOCS_TAG}}`) y `tools/check_doc_version.py` verde |
| **F1 → Piloto** (H2) | Bloques F1 con merge · suites TST de F1 verdes (11 §2.4) · 14 días de operación sintética en `staging` (3 tenants, 1,500 trabajadores sintéticos, marcajes en línea y offline) con `jornada-verify` diario sin discrepancias · 0 marcajes perdidos y 0 duplicados en pruebas de caos · pentest acotado sin críticos/altos abiertos · TST-101/102 a 10× escala piloto · simulacro de inspección interno aprobado (11 §6.2) · convenio, aviso y DPA revisados por abogado · apps en TestFlight externo y Play *closed testing* · runbooks, monitores sintéticos y guardia definidos · prod desplegado con política WORM bloqueada · **procedimiento ARCO manual operativo (TST-098) y legal hold mínimo (TST-073) antes del primer dato real** (auditoría A-03/A-04) · DPA y aviso con la excepción de correo D42 · decisión de residencia y respaldo (D12, D42, D43) firmada por el dueño · dictamen sobre RN-026, RN-027 y RN-071 (H-001, README §4.1 pregunta 11) incorporado a la norma, y pruebas de aceptación de sus casos (BLK-F2-011) verdes, antes de liberar con datos reales el cálculo laboral afectado (el desarrollo y las pruebas sintéticas no lo esperan) |
| **F2 → F3** (H3) | Bloques F2 con merge · CP-01…CP-40 verdes salvo CP-28 y variante de CP-36 · retención en producción antes del día 60 del piloto · kiosco compartido validado en al menos un centro · UAT de incidencias firmada por un RH piloto · sin P1 abiertos |
| **F3 → GA** (H4) | Bloques F3 con merge · TST-001…100 verdes · **copia de custodia del cliente operativa con simulacro de recuperación probatoria (TST-100, D43, D48)** · todo tenant productivo con estado de custodia `Configured`, `Verified` o `Declined` (renuncia firmada) · contrato y DPA con la cláusula de entrega por instrucción (D47) y la declaración de que no hay RPO/RTO garantizado del servicio ante pérdida permanente · suites no funcionales a escala del año 1 · pentest completo sin críticos/altos · ASVS L2 ≥ 95 % · auditoría WCAG 2.2 AA · SUS ≥ 75 · exportación a nómina validada con ≥ 2 sistemas de pilotos · facturación operativa · criterios de salida del piloto (§2.5) cumplidos |

---

## 6. Gestión de cambios normativos (disposiciones de la STPS)

**Principio:** lo que la STPS no ha publicado es **parámetro** (NRM-058, 03 §13, P-A7 de 05). La adecuación debe ser, en el caso normal, **una publicación de datos con doble aprobación**, no un despliegue.

**Preparación (ya incluida en F1):** catálogo con `stps_rules_version`, bandas de tamaño, exigibilidad por razón social, exenciones con fundamento, campos mínimos, gracia y plantillas de exportación (BLK-F1-001, BLK-F1-029); el ledger guarda más de lo mínimo (05 RT-13); CP-37 y TST-079/080 prueban la publicación de un instrumento ficticio sin despliegue.

**Vigilancia:** revisión semanal del DOF y de comunicados de la STPS por el dueño (15 min); alerta de búsqueda; contacto con el abogado laboralista.

**Procedimiento al publicarse** (se ejecuta como BLK-F3-012, con prioridad sobre cualquier bloque en curso que no sea P1):

| Paso | Plazo objetivo | Qué se hace | Salida |
|---|---|---|---|
| 1. Análisis legal | ≤ 5 días hábiles | El abogado y el dueño mapean el instrumento a: ámbito y bandas, fechas de exigibilidad, exenciones, campos mínimos, formato de entrega, conservación, medios permitidos o prohibidos, periodo de gracia | Matriz "artículo del instrumento → parámetro / regla / requisito nuevo" |
| 2. Clasificación | 1 día | **Tipo A** solo parámetros y plantillas · **Tipo B** campos o reglas nuevas que caben como atributos extensibles (RN-242) con cambios menores de UI/API · **Tipo C** incompatible con una decisión vigente (p. ej., tecnología obligatoria, entrega por plataforma gubernamental, biometría obligatoria o prohibida, NOM-151 obligatoria, otra retención) | Clasificación por requisito |
| 3. Documentación | 2 días | Actualizar 01 §3.2 y NRM-058, nueva versión de docs (`docs-v1.x`); Tipo C → ADR y replanificación explícita del calendario | PR de documentación aprobado |
| 4. Carga y prueba | Tipo A: ≤ 3 días · Tipo B: 1–2 bloques `M` · Tipo C: según ADR | Cargar la versión en el catálogo en `staging`, ejecutar TST-037 con los datos reales, TST-079, TST-080 con la plantilla oficial, regenerar exportaciones de prueba y verificarlas con `jornada-verify` | Evidencia de pruebas |
| 5. Publicación | ≤ 1 h tras aprobar (RNF-027) | Doble aprobación en producción con vigencia; recálculo de exigibilidad por razón social; sin efecto retroactivo sobre periodos cerrados | Versión vigente |
| 6. Comunicación | Mismo día | Aviso a tenants (in-app y correo genérico), nota en el centro de ayuda, actualización de la plantilla de convenio si el instrumento lo exige (los trabajadores re-aceptan, RN-168) | Tenants informados |

**Reserva de capacidad:** BLK-F3-012 (2 puntos) más ~10 % de la capacidad semanal durante las 4 semanas siguientes a la publicación. Si la publicación es Tipo C antes del piloto, el dueño decide entre posponer el piloto o arrancarlo con la adecuación como primer bloque del anillo 1.

---

## 7. Riesgos del plan y mitigaciones

| # | Riesgo | P / I | Mitigación | Señal de alerta |
|---|---|---|---|---|
| RP-01 | **La STPS publica reglas incompatibles** con el diseño (formato o plataforma de entrega, tecnología obligatoria, biometría, NOM-151, retención) | Media / Alta | Parámetros y plantillas (§6); ledger con más de lo mínimo; reserva de capacidad; ADR rápido; comunicar a pilotos que el formato se adapta | Publicación en DOF; declaraciones de la STPS |
| RP-02 | **El frontend es el punto débil** del dueño: pantallas inconsistentes, accesibilidad pobre, mucho retrabajo | Alta / Media | Sistema de diseño de 09 con componentes en el repo; página de referencia (BLK-F0-010); bloques web separados de los de backend; capturas y video obligatorios en el PR; axe y Playwright en CI; Maestro para móvil; presupuesto opcional de 4–8 h/semana de un revisor externo de React/React Native en F1 (`PREGUNTA ABIERTA`) | Más de 2 rondas de revisión en bloques web; violaciones axe recurrentes |
| RP-03 | **Revisión de tiendas** (Apple/Google) rechaza o retrasa apps con ubicación y cámara | Media / Alta | Solo ubicación "mientras se usa" y sin segundo plano (PRV-014); pantallas de explicación previa; textos de propósito claros; etiquetas de privacidad y Data safety exactas; cuenta y tenant de demostración con notas para el revisor (fuera de México la geocerca da "en revisión"); ruta de solicitud de eliminación de cuenta; cuentas de **organización** (las cuentas personales nuevas de Play exigen una prueba cerrada previa con testers; verificar la política vigente); primer envío externo en BLK-F1-025 (~marzo), con 6 semanas de margen; kiosco como app no listada o por MDM | Rechazo en TestFlight externo o en *closed testing* |
| RP-04 | **Costos de Azure** por encima de lo previsto (WAF, SQL, Log Analytics, entornos no productivos) | Media / Media | GP con redundancia de zona en lugar de Hyperscale (D23); `dev` sin WAF y con SQL *serverless*; `staging` encendido solo en ventanas de pruebas; presupuestos y alertas desde BLK-F0-008; límite diario de ingesta y muestreo; reservas de 1 año después del piloto; validar precios de Mexico Central con la calculadora (05 §21) | Gasto mensual > presupuesto aprobado en 20 % |
| RP-05 | **El spike nativo falla** o el módulo de llaves es inestable en gama baja | Media / Alta | Spike en la semana 2 con plan B (BLK-F0-002); camino `WeakKeyStorage`; pruebas en dispositivos reales | Veredicto *no-go* o fallas > 1 % en vinculación |
| RP-06 | **Atraso acumulado en F1** (34 bloques) | Alta / Alta | Ruta crítica (§2.7); revisión de avance cada viernes; recorte predefinido (BLK-F1-024 y BLK-F1-028 pueden pasar a F2) si el 12-mar hay > 2 semanas de atraso; nunca se recortan cadena, correcciones, convenio ni exportación | Puntos acumulados < 85 % del plan dos semanas seguidas |
| RP-07 | **Un solo desarrollador** (enfermedad, agotamiento, otras obligaciones) | Media / Alta | Ritmo sostenible (V-1); documentación y runbooks; ADR para cada decisión; acceso de emergencia documentado; acuerdo con un desarrollador .NET externo de respaldo para guardia del piloto (`PREGUNTA ABIERTA`) | Semanas con < 50 % de capacidad |
| RP-08 | **Código de agentes inseguro o incorrecto** (APIs inventadas, pruebas que no prueban, valores por defecto inseguros) | Alta / Alta | Gates G1–G4; `CODEOWNERS` en rutas críticas; pruebas de arquitectura, RLS, aislamiento y vectores dorados; mutación en cálculo e integridad; regla "no inventar" de `AGENTS.md` | Defectos de seguridad en revisión; mutación < 70 % |
| RP-09 | **Hallazgos graves en el pentest** que retrasan el piloto | Media / Media | Pentest acotado con alcance congelado el 2-abr; ASVS y ZAP antes; semana de correcciones reservada; reservar proveedor en febrero | Más de 3 hallazgos altos |
| RP-10 | **Validación legal tardía** del convenio, aviso, DPA y reglas de extra (PA-02, 03 P-01/P-06) | Media / Alta | Abogado contratado en diciembre; las plantillas son datos editables; reglas de extra parametrizadas | Sin revisión legal al 1-mar |
| RP-11 | **Soporte del piloto consume la capacidad** de F2 | Alta / Media | Capacidad reducida ya planeada (V-4); canal único de soporte; severidades RNF-030; FAQ y videos | > 8 h/semana de soporte |
| RP-12 | **Disponibilidad de SKUs o zonas en Mexico Central** (RT-01) | Media / Alta | Validación con `az` en BLK-F0-008; alternativas de 05 §19.1 | Error de aprovisionamiento en `staging` |
| RP-13 | **Proveedor de SMS sin definir** (05 Q-02) bloquea la activación | Media / Media | Activación por código impreso/QR y correo como camino principal; SMS detrás de bandera | Sin proveedor al inicio de BLK-F1-009 |
| RP-14 | **Inconsistencias entre documentos** llevan a implementaciones contradictorias | Media / Media | Precedencia de §4.1; registro global de discrepancias (README §5) sin entradas abiertas antes de crear la etiqueta `{{DOCS_TAG}}`; `check_refs.py` y `check_doc_version.py` en el CI de documentación | Preguntas abiertas repetidas en PR |

---

## 8. Supuestos y preguntas abiertas

**Supuestos**
- `SUPUESTO P-01:` el dueño dedica ~45 h/semana; con menos dedicación las fechas se escalan en proporción (§2.2).
- `SUPUESTO P-02:` los agentes (Codex, Claude Code u otros) trabajan con acceso al repo y abren PR con su propia identidad; el dueño es el único aprobador.
- `SUPUESTO P-03:` el pentest acotado pre-piloto y el completo pre-GA los hace un proveedor externo con presupuesto aprobado; el acotado no sustituye al de GA (SEC-051).
- `SUPUESTO P-04:` la primera ola del piloto excluye plantas sin smartphones y grupos que exigen SSO/API.
- ~~`SUPUESTO P-05:` librería de mapas~~ **RESUELTO (13-nov-2026, D45/ADR-022):** MapLibre GL JS + PMTiles propio.
- ~~`SUPUESTO P-06:` lista de inconsistencias a corregir antes de congelar `docs-v0.1`~~ **RESUELTO (13-nov-2026):** todas quedaron corregidas en los documentos de origen por las revisiones independientes y por la v0.2 (registro global en README §5).
- `SUPUESTO P-07:` el formato de firma del sobre (DER o P1363) y la fuente del "último desfase conocido" se fijan en ADR-021 (resultado del spike) y en `07-api.md`.
- `SUPUESTO P-08:` las estimaciones de 05 §21 se ajustan a General Purpose (D23); el costo del piloto queda por debajo del rango publicado ahí.

**Preguntas abiertas para el dueño del producto**
- `PREGUNTA ABIERTA Q-10-01:` ¿Se acepta que **no habrá nada productivo el 1-ene-2027** y que el piloto arranque el **3-may-2027** (central; rango abril–julio), con un programa de clientes fundadores mientras tanto? (relacionada con PA-05 de 02).
- `PREGUNTA ABIERTA Q-10-02:` ¿Dedicación real semanal y presupuesto para apoyo externo: pentest acotado y completo, abogado laboralista, revisor de frontend/React Native (4–8 h/semana en F1) y desarrollador de respaldo para la guardia del piloto?
- `PREGUNTA ABIERTA Q-10-03:` ¿Hay ya empresas candidatas a piloto? Si alguna es una planta sin smartphones, el kiosco compartido (BLK-F2-002) debe adelantarse a F1 a cambio de mover BLK-F1-028 (resumen semanal) a F2.
- `PREGUNTA ABIERTA Q-10-04:` Proveedor de SMS (05 Q-02) y aceptación de ACS Email con datos en EE. UU. (05 Q-03): bloquean la activación de BLK-F1-009.
- `PREGUNTA ABIERTA Q-10-05:` Publicación de apps: ¿ficha pública en tiendas (no listada durante el piloto) a nombre de qué razón social, y la app kiosco por MDM o no listada? Requiere cuentas de organización con D-U-N-S desde la semana 1.
- `PREGUNTA ABIERTA Q-10-06:` ¿Se publica `jornada-verify` y su especificación como repositorio abierto (MIT) desde el piloto (05 §5.7), o solo binarios firmados hasta GA?

