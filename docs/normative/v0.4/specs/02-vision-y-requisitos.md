# 02 — Visión, alcance y requisitos

> **Documento:** visión de producto, benchmark, personas, modalidades, estructura organizacional, alcance, glosario ES↔EN, requisitos funcionales (`RF-<MOD>-###`) y no funcionales (`RNF-###`).
> **Estado editorial:** v0.4 — sigue la versión del README (historial de cambios en README §5) · **Fecha:** 12-nov-2026 · **Depende de:** `README.md` (decisiones D1–D63, convenciones). Si este documento contradice al README, prevalece el README.
> **Trazabilidad normativa:** los artículos de la LFT se citan como referencia orientativa. Cada RF/RNF cita los IDs `NRM-###` (01-marco-normativo.md) y `PRV-###`/`SEC-###` (08-privacidad-y-seguridad.md) que implementa; "—" indica que no tiene fundamento normativo directo (requisito de producto). Los nombres de señales de riesgo son los del catálogo canónico de 06 §3.6.1 (D35), reproducido en 03 RN-143.

---

## 1. Visión y problema

**Para quién.** Empleadores en México de 10 a 20,000 trabajadores (prioridad: medianas y grandes, que serán supervisadas primero según declaraciones de la STPS) con personal **presencial, remoto, híbrido y viajero/de campo**, y para sus trabajadores, jefes directos y áreas de RH/legal.

**Dolor.**
1. **Obligación nueva y con multa.** Desde el 1-ene-2027 el patrón debe registrar electrónicamente la hora de inicio y fin de la jornada de cada trabajador y entregarlo a la autoridad (LFT art. 132 fr. XXXIV; multa de 250 a 5,000 UMA, art. 994 fr. IV Bis). Las disposiciones de la STPS siguen sin publicarse: el empleador tiene que elegir una herramienta sin saber el formato exacto que se le pedirá.
2. **El registro solo sirve si convence a un juez.** El registro hace prueba plena si fue **acordado** con el trabajador, y en juicio la carga de probar la jornada recae casi siempre en el patrón (art. 784). Hoy la mayoría usa reloj de huella, listas en papel o Excel, y edita los registros sin dejar rastro: esa evidencia se cae.
3. **El reloj checador no sirve para quien no está en la oficina.** Vendedores, técnicos, teletrabajadores e híbridos acaban con registros manuales o sin registro. Los viajeros además cruzan zonas horarias.
4. **La gestión diaria está regada.** Avisos de retardo por WhatsApp, permisos verbales, vacaciones en Excel, horas extra que se descubren al cerrar la nómina, quincenas con incidencias capturadas dos veces.
5. **La jornada se reduce cada año** (48 h en 2026 → 46 h en 2027 → … → 40 h en 2030): los límites cambian cada año y deben poder configurarse.

**Por qué ahora.** La obligación será exigible en 7 semanas. La reducción de jornada cambia los límites cada año hasta 2030. El mercado está en plena decisión de compra (todos los competidores hacen campaña sobre la reforma) y todavía no hay un estándar.

**Propuesta.** Un SaaS de registro de jornada **centrado en el cumplimiento verificable** que además resuelve el día a día: marcaje en app (con y sin conexión), kiosco o web, con métodos de verificación proporcionales por modalidad; incidencias (aviso de retardo, permiso para llegar tarde, salidas, permisos por horas), vacaciones, ausencias y horas extra; reportes por día, semana, mes y año; y exportación para la autoridad con evidencia de integridad.

**Diferenciadores.**
| # | Diferenciador | Qué significa en producto |
|---|---------------|---------------------------|
| D-1 | **Evidencia del acuerdo, no solo registros** | Convenio de registro aceptado electrónicamente, correcciones que el trabajador acepta o rechaza, resumen semanal que el trabajador confirma u objeta (D21), original nunca borrado y manifiesto de integridad en cada exportación. |
| D-2 | **El viajero es ciudadano de primera** | Viajes/comisiones con zona horaria de destino, marcaje con ubicación libre, offline robusto con hora confiable. |
| D-3 | **Privacidad proporcional** | Ubicación solo al marcar (sin rastreo continuo), selfie solo como evidencia en el MVP con método alternativo sin justificar (D11, D27) y biometría 1:1 opcional con consentimiento en Fase 2, desconexión para teletrabajo (art. 330-E fr. VI, 330-I). |
| D-4 | **Aviso de retardo ≠ permiso para llegar tarde** | Aviso informativo con hora estimada de llegada ligado al marcaje real, frente a una solicitud anticipada con aprobación que cambia el cálculo del retardo. |
| D-5 | **Parámetros normativos versionados** | Jornada máxima por año, límites de horas extra, festivos, tabla de vacaciones y formato de exportación se configuran con vigencia, sin desplegar código, para cuando la STPS publique sus reglas. |
| D-6 | **Independiente de la nómina** | Se integra con cualquier nómina (CONTPAQi, NOI, SAP u otra) mediante layouts configurables; no obliga a cambiar de nómina. |
| D-7 | **Precio público y sin hardware** | Precio por trabajador activo publicado, kiosco en cualquier tablet, puesta en marcha en días. |

---

## 2. Benchmark

Fuentes consultadas el 12-nov-2026 (sitios de los proveedores, comparadores y reseñas). Las funciones son **las que cada proveedor declara públicamente**; no se verificaron en demo. Precios sin IVA salvo que se indique otra cosa.

| Competidor | Enfoque | Métodos de marcaje | Remoto / campo | Incidencias · vacaciones · horas extra | Reportes · nómina | Precio público |
|---|---|---|---|---|---|---|
| **GeoVictoria** | Especialista en asistencia (LatAm) | Reloj biométrico (huella, rostro, palma), app con GPS, web, llamada telefónica, app de cuadrilla, RFID | App con GPS; marcaje por cuadrilla | Retardos, faltas, permisos y vacaciones; separa horas extra dobles y triples; alerta antes de exceder jornada | Por sucursal y colaborador en tiempo real; historial como evidencia ante STPS; integra CONTPAQi Nóminas, Aspel NOI y SAP | Cotización (cobro por usuario activo) |
| **Buk** | Suite de RH + nómina | App con radio de asistencia en mapa y modo offline; reconocimiento facial en app y kiosco (tablet); huella; web | Campo, rutas y teletrabajo; offline | Retardos, inasistencias y permisos; horas extra con validación y aprobación; turnos por sede, área o contrato (coexistencia 48/44/40 h) | Asistencia, geolocalización, horas extra; comprobantes de registro; nómina propia | Cotización |
| **Factorial** | Suite de RH modular | App con geolocalización, web | Geolocalización | Ausencias y vacaciones, compensación de horas extra, turnos con aviso de conflictos | Informes personalizados | "Desde $80.10 por persona/mes" + configuración |
| **Runa** | Nómina + RH (MX) | App con biometría facial y geolocalización; integra relojes de terceros (Control iD, Suprema) | App | Retardos, faltas, registros incompletos; horas extra, incidencias y correcciones con aprobación; turnos fijos, flexibles y rotativos | Reportes auditables; cálculo de nómina; SOC 1/SOC 2 | Runa GO: gratis / $200 / $400 MXN al mes (pymes pequeñas); Pro y Enterprise por cotización |
| **Worky** | Suite de RH + nómina (MX) | Checador con reconocimiento facial (planes superiores) | n/d | Vacaciones e incidencias | Nómina | Core desde $30 MXN/empleado/mes (mínimo 30); asistencia se cotiza aparte |
| **Cegid Visualtime** | Asistencia enterprise | App, web, kiosco, dispositivos físicos; huella, iris, rostro; tarjeta con plantilla biométrica en chip | Geolocalización **solo al marcar** | Vacaciones, permisos, incidencias, turnos, calendarios | Bitácora de auditoría, sellos de tiempo; integración con nómina/CFDI | Cotización |
| **CheckInGO** | Asistencia para pymes (España, opera en MX) | Código personal en celular, PC o tablet kiosco | Offline en Android; ubicación opcional al marcar | Turnos partidos y nocturnos, horas extra automáticas, vacaciones y ausencias | PDF diario; correcciones conservan original y motivo; código temporal de solo lectura para inspector | €19/mes hasta 10 empleados + €2 por empleado adicional |
| **Jibble** | Asistencia global freemium | App, PIN, NFC, reconocimiento facial, kiosco compartido | Geocercas; rastreo GPS en vivo | Horas extra en planes de pago; sin control de vacaciones (según reseñas) | Hojas de tiempo; exportación XLS/CSV | Gratis; Premium US$2.50 y Ultimate US$5 por usuario activo/mes |
| **Sesame HR** | Suite de RH para pymes | App y web | n/d | Asistencia y vacaciones | n/d | Desde $70 MXN/empleado/mes (anual) o $90 (mensual); mínimo 15 |
| **BHR** | — | No se encontró información pública verificable de su producto de asistencia | — | — | — | — |

**Rango de precio observado:** las suites de RH en México publican entre **$30 y $90 MXN por empleado al mes** (Runa, sep-2026, sobre Worky, People Cloud, Sesame y Factorial); los especialistas en asistencia (GeoVictoria, Buk, Cegid) cotizan caso por caso; las opciones globales cobran entre US$0 y US$5 por usuario activo.

**Funciones que el mercado da por hechas (paridad obligatoria):** app con GPS/geocerca, kiosco en tablet con reconocimiento facial, marcaje web, offline, turnos fijos/rotativos/nocturnos, retardos y faltas automáticos, horas extra dobles/triples con aprobación, vacaciones y permisos, reportes por centro, exportación a CONTPAQi/NOI, historial como evidencia.

**Huecos de mercado (oportunidades):**
1. **Evidencia del acuerdo con el trabajador.** Ningún proveedor revisado publica que el trabajador acepte o rechace las correcciones ni que dé su conformidad al registro del periodo. Esa es la condición de la prueba plena → D-1.
2. **Integridad demostrable de la exportación** (hashes y manifiesto verificable) más allá de "guardamos el historial" → RF-AUT-003/004.
3. **Viajeros que cruzan zonas horarias:** nadie lo trata de forma explícita → sección 4.4.
4. **Privacidad proporcional como argumento de venta** frente al rastreo GPS en vivo (tensión con el art. 330-I LFT y la LFPDPPP) → D-3.
5. **Precio transparente para el segmento medio**: los especialistas no publican precio y las suites amarran la asistencia a su nómina → D-6, D-7.
6. **Aviso de retardo y permiso para llegar tarde como objetos distintos**, ligados al marcaje real → D-4.

Fuentes: [GeoVictoria MX](https://www.geovictoria.com/mx/) · [Comparasoftware GeoVictoria](https://www.comparasoftware.com/geovictoria) · [Buk asistencia](https://www.buk.mx/asistencia) · [Factorial precios](https://factorial.mx/pricing) · [Runa ficha técnica asistencias MX](https://runahr.com/wp-content/uploads/2026/09/Ficha-Tecnica-Asistencias_MX_Runa-HR.pdf) · [Runa: cuánto cuesta un software de RH](https://runahr.com/mx/recursos/hr-management/cuanto-cuesta-un-software-de-recursos-humanos/) · [Comparasoftware Worky](https://www.comparasoftware.com/worky) · [Cegid registro electrónico de jornada](https://www.cegid.com/lat/mx/nueva-reforma-laboral-mexico/registro-electronico-de-jornada-laboral/) · [GetApp CheckInGO](https://www.getapp.com/all-software/a/checkingo/) · [FitSmallBusiness Jibble](https://fitsmallbusiness.com/jibble-review/) · [Jibble geovallas](https://www.jibble.io/es/sistema-asistencia-geovallas) · [Factorial: mejores sistemas de asistencia](https://factorial.mx/blog/mejores-sistemas-asistencia-personal/).

---

## 3. Segmentos y personas

### 3.1 Segmentos
| Segmento | Tamaño | Rasgos | Prioridad |
|---|---|---|---|
| S1 Pyme formal | 10–100 trabajadores, 1 razón social, 1–3 centros | RH de 1 persona, nómina externa o en CONTPAQi/NOI, poco presupuesto, alta sensibilidad al precio | MVP |
| S2 Mediana multisitio | 100–1,000, 1–3 razones sociales, 3–50 centros | Retail, distribución, servicios; turnos rotativos; vendedores de campo | MVP (núcleo) |
| S3 Grande / grupo | 1,000–20,000, varias razones sociales, CCT | Planta + CEDIS + corporativo; litigios; SSO; integración con SAP/nómina | MVP con Fase 2 (SSO, API) |
| S4 Empresa de servicios en campo | Cualquier tamaño, >50 % del personal fuera de oficina | Técnicos, promotoría, supervisión de obra, farmacéuticas | MVP |

### 3.2 Personas

**P1 · Lupita — vendedora de piso en tienda (presencial).** 24 años, Monterrey. Android de gama baja (2 GB de RAM), datos de prepago que a veces se le acaban. Horario rotativo semanal con un día de descanso entre semana.
- *Objetivos:* checar rápido, sin fila; saber al momento si su retardo "cuenta"; pedir permiso para llegar tarde por una cita en el IMSS; ver cuántos días de vacaciones le quedan.
- *Frustraciones:* el reloj de huella falla y hace fila; descuentos por retardo que no entiende; no tiene comprobante de que checó.
- *Contexto de uso:* QR rotativo del kiosco escaneado con su app; si no tiene datos, marca offline.

**P2 · Diego — ingeniero de software remoto (teletrabajo).** Vive en Mérida y la empresa está en CDMX. Trabaja 100 % desde casa.
- *Objetivos:* registrar su jornada sin fricción desde la laptop; desconexión real al terminar; que no lo vigilen.
- *Frustraciones:* herramientas de monitoreo invasivas; se le olvida checar; notificaciones fuera de horario.
- *Contexto:* marcaje web y app; sin geocerca; recordatorios de entrada y salida.

**P3 · Ramiro — representante comercial viajero.** Base en Guadalajara; recorre Sinaloa, Sonora y Baja California tres semanas al mes (cruza a las zonas Pacífico y Noroeste); carreteras sin señal.
- *Objetivos:* checar desde donde esté, aun sin señal; que no le cuenten retardo por la diferencia de horario; dejar claro que está de viaje.
- *Frustraciones:* apps que exigen estar en la oficina; batería; reportar dos veces (app de asistencia y CRM).
- *Contexto:* GPS con ubicación libre y selfie opcional; offline durante horas; viajes registrados.

**P4 · Ing. Sergio — supervisor de producción en planta con turnos nocturnos.** Planta de autopartes en Querétaro, tres turnos rotativos (06–14, 14–22, 22–06), 120 operadores; celular prohibido en piso; muchos sin smartphone.
- *Objetivos:* saber quién llegó al turno de las 22:00 y cubrir faltas; autorizar horas extra antes de que se generen; que el turno nocturno no se parta en dos días.
- *Frustraciones:* el reloj actual parte el turno a medianoche; las horas extra aparecen hasta la nómina; los operadores se checan entre ellos.
- *Contexto:* kiosco compartido a la entrada (credencial QR o PIN + selfie-evidencia en el MVP; verificación facial 1:1 en Fase 2, D11); tablero del turno en su celular.

**P5 · Mariana — jefa directa de un equipo híbrido.** Gerente de marketing en CDMX con 8 personas: oficina martes a jueves, casa lunes y viernes; una persona en Monterrey.
- *Objetivos:* enterarse a tiempo si alguien llegará tarde; aprobar permisos y vacaciones desde el celular en menos de un minuto; ver traslapes de vacaciones.
- *Frustraciones:* avisos sueltos por WhatsApp; RH le pide validar incidencias el último día de la quincena; no sabe quién va a estar en oficina.
- *Contexto:* app móvil con funciones de jefe + portal web.

**P6 · Paty — generalista de RH en pyme.** Distribuidora en León con 85 trabajadores, 1 razón social, 2 sucursales y nómina en CONTPAQi.
- *Objetivos:* cumplir la obligación de 2027 sin contratar más gente; cerrar incidencias cada quincena y pasarlas a la nómina sin recapturar; responder a una inspección.
- *Frustraciones:* Excel; reloj de huella sin respaldo; no sabe qué exigirá la STPS; presupuesto limitado.
- *Contexto:* panel web; importación de plantilla por CSV; layout de nómina.

**P7 · Lic. Arturo — director de RH y asuntos laborales en un grupo empresarial.** 6,500 trabajadores, 7 razones sociales, 140 centros (tiendas, CEDIS y corporativo), CCT distintos por razón social.
- *Objetivos:* evidencia sólida en juicios (carga de la prueba, art. 784); políticas estándar con variaciones por razón social; exportación por centro para inspección; menos horas extra no autorizadas; SSO e integración con SAP.
- *Frustraciones:* cinco sistemas distintos; correcciones sin rastro; demandas por horas extra que no puede refutar.
- *Contexto:* web; reportes anuales; exportación para la autoridad; delega la operación a RH de cada razón social.

**P8 · Jorge — encargado de TI y administrador de kioscos.** Cubre 12 sucursales.
- *Objetivos:* instalar tablets kiosco en minutos; saber si un kiosco se desconectó; reemplazar uno sin perder marcajes.
- *Frustraciones:* relojes biométricos propietarios, controladores, cero monitoreo.
- *Contexto:* web de administración; emparejamiento de dispositivos por código.

**P9 · Mtra. Claudia — abogada laboralista de un despacho externo (auditora de solo lectura).**
- *Objetivos:* revisar registros y correcciones; exportar evidencia para un juicio; comprobar que nada se alteró.
- *Frustraciones:* recibe Excel editables sin valor probatorio.
- *Contexto:* rol Auditor con alcance por razón social y vigencia limitada.

---

## 4. Modalidades de trabajo

### 4.1 Definición operativa y verificación por defecto
| Modalidad (`WorkMode`) | Definición operativa | Verificación por defecto (configurable) | Alternativas | Notas |
|---|---|---|---|---|
| **Presencial** (`OnSite`) | Trabaja en uno o más centros de trabajo físicos del patrón la mayor parte de la jornada. | Kiosco con QR rotativo escaneado con la app **o** GPS + geocerca del centro | Kiosco compartido (PIN/credencial) + selfie; web con restricción de IP para personal de oficina | Sin smartphone → kiosco compartido. |
| **Remoto / teletrabajo** (`Remote`) | Trabaja desde su domicilio u otro lugar elegido. Si es **más del 40 %** del tiempo, aplica el régimen de teletrabajo (art. 330-A; NOM-037-STPS-2023). | Web o app **sin geocerca**; ubicación no obligatoria | Geocerca opcional en el domicilio declarado (solo si la política lo exige y el trabajador fue informado); selfie opcional | Supervisión proporcional (art. 330-I); desconexión (art. 330-E fr. VI). |
| **Híbrido** (`Hybrid`) | Combina días presenciales y remotos según un **calendario** (patrón semanal + excepciones). | El método se toma del **tipo de día** en el calendario: presencial → reglas del centro; remoto → reglas de teletrabajo | — | El sistema calcula el % remoto y alerta si cruza el 40 % (RF-MOD-008). |
| **Viajero / campo** (`Field`) | Trabaja principalmente fuera de los centros del patrón (ventas, técnicos, supervisión, promotoría); puede tener viajes de varios días. | GPS con **ubicación libre** (se registra, no se restringe) + señales de riesgo | Selfie-evidencia (MVP); verificación facial 1:1 y geocercas de clientes o rutas (Fase 2) | Sin rastreo continuo; offline con hora confiable. |

`SUPUESTO:` la modalidad no limita los métodos: la regla de verificación (RF-VER-010) es la que manda; la modalidad solo aporta la regla por defecto.

### 4.2 Asignación de modalidad
1. Cada trabajador tiene **una modalidad vigente** con historial por vigencia (`WorkModeAssignment`: desde/hasta). No hay huecos: al dar de alta se asigna la modalidad por defecto del centro.
2. **Híbridos:** patrón semanal (`HybridPattern`: p. ej., L y V remoto; Ma–J presencial) más excepciones por fecha.
3. **Excepciones por día** (`WorkModeException`): un presencial trabaja un día desde casa, o un remoto va a la oficina. Las crea el jefe, o el trabajador las solicita y el jefe las aprueba (según la política).
4. **Viajes/comisiones** (`BusinessTrip`): rango de fechas, destinos (ciudad/estado) y zona horaria de destino; durante el viaje aplican las reglas de **ubicación libre** aunque el trabajador sea presencial.
5. **Precedencia del día:** viaje aprobado > excepción del día > calendario híbrido > modalidad base.
6. La modalidad efectiva de cada día queda guardada en el registro de jornada (para reportes y para la exportación a la autoridad).

### 4.3 Zonas horarias
México tiene cuatro zonas desde la Ley del Sistema de Horario de 2022 (Noroeste UTC−8, Pacífico UTC−7, Centro UTC−6 y Sureste UTC−5), sin horario de verano salvo en Baja California y los municipios fronterizos del norte, que siguen el de EE. UU. **Regla técnica:** usar siempre identificadores IANA (`America/Mexico_City`, `America/Tijuana`, `America/Hermosillo`, `America/Mazatlan`, `America/Cancun`, `America/Ciudad_Juarez`, `America/Matamoros`, etc.) con la base tzdb actualizada; **nunca** desplazamientos fijos.

| # | Regla | Decisión |
|---|---|---|
| Z1 | Almacenamiento | Cada marcaje guarda el **instante en UTC**, el desplazamiento del dispositivo, la zona IANA del lugar de captura (por GPS, por centro o por dispositivo) y la **zona horaria de referencia** del día. |
| Z2 | Duración | Las horas trabajadas se calculan con instantes UTC; no dependen de la zona (un cambio de horario en la frontera no crea ni borra horas). |
| Z3 | **Zona de referencia (la que "manda")** | `SUPUESTO:` por defecto, la zona IANA del **centro de adscripción** del trabajador (para remotos, la del domicilio declarado). Con ella se calculan el horario programado, los retardos, la fecha de la jornada y la clasificación diurna/nocturna (art. 60). |
| Z4 | Viajeros | Si hay viaje registrado con la opción **"horario en hora local"** (activa por defecto), la zona de referencia de esos días es la del destino: un horario de 09:00 en Tijuana es 09:00 hora de Tijuana. Sin viaje registrado se usa la zona base y el marcaje muestra la diferencia. |
| Z5 | Jornada que cruza zonas | La zona de referencia se fija **al inicio de la jornada** (la del primer `ClockIn` del día) y no cambia hasta que la jornada cierra. |
| Z6 | Visualización trabajador | La app muestra la hora **local del lugar donde marca** y, si difiere de la de referencia, también la de referencia (p. ej., "07:58 Tijuana · 09:58 hora base"). |
| Z7 | Visualización jefe/RH | La web muestra la **hora de referencia del trabajador** con indicador de zona; en reportes se puede elegir hora de referencia (por defecto) u hora del usuario. |
| Z8 | Exportaciones | ISO 8601 con desplazamiento (`2027-01-15T22:03:11-07:00`) más el nombre IANA de la zona de referencia; la exportación para la autoridad incluye ambas horas. |

---

## 5. Estructura organizacional, roles y aprobaciones

### 5.1 Jerarquía
```
Tenant (organización cliente del SaaS; aislamiento de datos, suscripción)
 ├─ Employer (razón social / patrón: RFC, registros patronales IMSS) ×N
 ├─ WorkSite (centro de trabajo: domicilio, zona IANA, geocercas, rangos IP, kioscos) ×N  ──(n:m)── Employer
 ├─ Department (árbol de áreas; puede abarcar varias razones sociales y centros) ×N
 ├─ Team (agrupación operativa con un responsable; transversal) ×N
 ├─ PolicyGroup (grupo de políticas transversal: p. ej., "Vendedores", "Planta turno C") ×N
 └─ Employee
      ├─ relación laboral con exactamente 1 Employer vigente (con historial)
      ├─ centro de adscripción: 1 WorkSite vigente (con historial)
      ├─ Department, Team(s) (varios a la vez, D38), PolicyGroup(s)
      └─ jefe directo (otro Employee): exactamente 1 vigente a la vez, con historial (`ManagerAssignment`, D38) — independiente del departamento y de los equipos
```
Reglas:
- **O-1.** Un trabajador pertenece a una sola razón social a la vez; un cambio de razón social es una **transferencia** con fecha efectiva (el historial de jornada queda bajo el patrón de cada periodo).
- **O-2.** Todo trabajador tiene un centro de adscripción **físico**, también los remotos y viajeros (el que los administra). Es el centro que aparece en la exportación para la autoridad.
- **O-3.** Un centro puede tener varias razones sociales operando (n:m); la exportación por centro puede filtrarse por razón social.
- **O-4.** Las políticas se heredan Tenant → Employer → WorkSite → PolicyGroup → Employee; **gana la más específica**. Si un trabajador está en dos grupos con políticas en conflicto, gana la de mayor prioridad numérica del grupo.
- **O-5.** El jefe directo es un `Employee`; cada trabajador tiene **un solo jefe directo vigente** a la vez, registrado con vigencia (`ManagerAssignment`; `Employee.ManagerId` es la vista del vigente), aunque pertenezca a varios equipos (D38). Un jefe puede tener reportes en cualquier centro o razón social. Se prohíben los ciclos (A→B→A). El responsable de un `Team` no es, por eso, jefe directo de sus miembros: las rutas de aprobación usan el jefe directo vigente.

### 5.2 Roles del sistema
| Rol (`Role`) | Quién | Alcance (`Scope`) | Capacidades principales |
|---|---|---|---|
| Trabajador (`Employee`) | Toda persona trabajadora | Sus propios datos | Marcar, ver su historial y saldos, solicitar, aceptar/rechazar correcciones, confirmar u objetar su resumen semanal, agregar notas a sus marcajes (D30) |
| Jefe directo (`Manager`, derivado) | Quien tiene reportes directos (o indirectos, si se configura) | Su equipo (directo / cadena completa) | Recibir avisos, aprobar solicitudes, proponer correcciones, ver tableros del equipo |
| Aprobador delegado (`Delegate`, temporal) | Designado por un jefe o por RH | El del jefe que delega, con vigencia | Aprobar en nombre del jefe; queda registrado "por delegación de…" |
| RH (`HrGeneralist`) | Personal de RH | Por razón social / centro / departamento | Gestionar trabajadores, ausencias, revisiones, correcciones, cierres, reportes, exportaciones |
| Administrador de empresa (`TenantAdmin`) | Dueño de la configuración | Todo el tenant | Todo lo de RH + estructura, políticas, roles, convenio, integraciones, suscripción |
| Nómina (`Payroll`) | Área de nómina | Por razón social | Cerrar periodo, exportar a nómina, reportes de horas |
| Auditor (`Auditor`) | Legal interno o despacho externo | Por razón social / centro, con vigencia | Solo lectura + exportación para la autoridad (si se otorga) |
| Dirección (`ExecutiveViewer`) | Dirección general, dirección de RH u operaciones (D40) | Por razón social / centro / departamento | **Solo métricas agregadas** (tableros de periodo); sin listas de personas, sin detalle individual ni exportaciones con datos personales; toda celda con < 5 personas (< 10 si involucra salud: incapacidades, licencias) se suprime (04 §8.3) |
| Admin. de dispositivos (`DeviceAdmin`) | TI de sucursal | Por centro | Emparejar y monitorear kioscos |
| Dispositivo kiosco (`KioskDevice`) | Identidad de dispositivo | Su centro | Mostrar QR rotativo, recibir marcajes de kiosco compartido |
| Superadmin de plataforma (`PlatformAdmin`) | Operación del SaaS | Plataforma | Tenants, planes, catálogo normativo global; **sin acceso a datos de trabajadores** salvo con acceso asistido (RF-PLT-007) |
| Soporte (`PlatformSupport`) | Mesa de ayuda | Tenants con acceso asistido vigente | Diagnóstico con consentimiento y bitácora |

`SUPUESTO:` una misma persona puede tener varios roles (p. ej., trabajador + jefe + RH); los permisos se suman y el alcance se evalúa por permiso.

### 5.3 Ruta de aprobación por defecto (configurable por política)
| Solicitud | Aprobador por defecto | Niveles | Si nadie responde |
|---|---|---|---|
| Aviso de retardo | No requiere (informativo; se notifica al jefe) | 0 | — |
| Permiso para llegar tarde | Jefe directo | 1 | Escala al jefe del jefe tras *N* h; si llega la hora del permiso sin resolución → `Expired` (se puede justificar después) |
| Salida anticipada / permiso por horas | Jefe directo | 1 | Igual que el anterior |
| Justificación de retardo o falta | Jefe directo (+ RH opcional) | 1–2 | Escala a RH |
| Vacaciones | Jefe directo (+ RH opcional) | 1–2 | Escala al jefe del jefe y después a RH |
| Permiso con o sin goce | Jefe directo + RH | 2 | Escala a RH |
| Incapacidad / licencia legal | RH (validación documental) | 1 | Aviso a RH del alcance |
| Horas extra (previas o ratificación) | Jefe directo (+ 2.º nivel si supera un umbral) | 1–2 | Escala al jefe del jefe |
| Corrección solicitada por el trabajador | Jefe directo o RH (configurable) | 1 | Escala a RH |
| Corrección propuesta por jefe/RH | **El trabajador** (aceptación) | 1 | Ver RF-COR-005 |
| Excepción de modalidad / viaje | Jefe directo | 1 | Escala al jefe del jefe |

Reglas de aprobación: **A-1** nadie aprueba sus propias solicitudes (si el aprobador resultante es el solicitante, sube un nivel). **A-2** quien no tiene jefe directo → RH de su alcance. **A-3** la delegación (RF-ADM-010) redirige las solicitudes nuevas y, opcionalmente, las pendientes. **A-4** RH puede reasignar o resolver cualquier solicitud de su alcance, y queda registrado.

---

## 6. Alcance

### 6.1 Capacidades por fase
| Área | MVP | Fase 2 | Futuro |
|---|---|---|---|
| Marcaje | Entrada, salida, pausas; app (online/offline), kiosco con QR rotativo, kiosco compartido, web; jornadas nocturnas y partidas; faltantes; recordatorios; comprobante; historial; constancia descargable | Marcaje asistido por supervisor (cuadrilla) | Relojes biométricos de terceros; wearables |
| Verificación | GPS + geocerca circular/poligonal, ubicación libre, QR rotativo (TOTP), selfie-evidencia sin comparación automática (D11), método alternativo a la foto sin justificar (D27), web + IP, señales de riesgo, vínculo de dispositivos, bandeja de revisión | Verificación facial 1:1 con prueba de vida y enrolamiento con consentimiento (D11); geocercas de clientes y rutas; NFC | Identificación facial 1:N en kiosco (sin PIN); verificación en el dispositivo |
| Modalidades | Asignación con vigencia, calendario híbrido, excepciones, viajes, zona de referencia, desconexión, % de teletrabajo | Padrón de teletrabajadores para NOM-037; solicitudes de cambio de modalidad con flujo | Integración con agenda/CRM para viajes |
| Turnos | Fijos, semanales variables, rotativos por ciclo, flexibles, clasificación diurna/nocturna/mixta, tolerancias, descansos, festivos, jornada máxima por año, personal sin horario | Planificador visual de turnos (roster) y cobertura mínima; intercambio de turnos | Optimización automática de turnos |
| Incidencias | Retardo automático, aviso de retardo, permiso para llegar tarde, salida anticipada, permiso por horas, justificación, aviso de inasistencia, bandeja unificada | Reglas de acumulación de retardos | — |
| Vacaciones | Política LFT + mejoras, saldo por aniversario, solicitudes, calendario y traslapes, cancelación, proporcionales, constancia anual, vencimientos, vacaciones colectivas | — | Simulador de planeación anual |
| Ausencias | Incapacidades con folio, permisos con/sin goce, licencias legales, faltas, justificación, adjuntos, alerta de faltas | — | Validación de incapacidades contra IMSS (si existe un servicio) |
| Horas extra | Autorización previa, detección de no autorizadas, ratificación, límites configurables, alertas, clasificación, descanso/festivo, menores | — | Compensación por tiempo (sujeta a validación legal) |
| Correcciones | Original inmutable, propuesta → aceptación del trabajador, solicitud del trabajador, disputas, masivas, resumen semanal con confirmación u objeción (D21, D37), periodos cerrados | — | — |
| Reportes | Tableros diario y de periodo, reportes base, filtros por estructura, Excel/CSV/PDF, mapa de marcajes | Reportes programados por correo | Constructor de reportes; analítica predictiva |
| Notificaciones | Push, correo, in-app; preferencias; recordatorios; escalamiento; desconexión; resumen para jefes | SMS y WhatsApp | — |
| Administración | Asistente de alta, razones sociales, centros, geocercas, áreas/equipos, trabajadores, CSV, invitación, jefes, delegación, roles, políticas, convenio, consentimientos, bajas/transferencias, kioscos, bitácora, retención | Campos personalizados | — |
| Autoridad | Exportación por trabajador/periodo/centro/razón social con manifiesto de integridad y verificación; formato parametrizable; retención por litigio (legal hold, D28) | Acceso temporal de inspector | — |
| Integraciones | Cierre de periodo; exportación a nómina con layouts configurables (CONTPAQi, NOI, genérico) | API pública, webhooks, SSO (OIDC/SAML), sincronización con HRIS | Relojes de terceros; calendarios |
| Plataforma | Alta de tenants (prueba y asistida), planes, límites, medición, facturación (alto nivel), suspensión y devolución de datos, consola, acceso asistido, catálogo normativo global | CFDI automático del servicio vía PAC | Marketplace / distribuidores |

**Orden sugerido dentro del MVP** (para 10-plan-de-implementacion.md; D20): (1) **MVP núcleo de cumplimiento**: ADM básico + MAR + VER (GPS/QR/web/selfie-evidencia) + COR (incluido el resumen semanal) + AUT + reportes básicos; (2) TUR + INC + NOT; (3) VAC + AUS + HEX; (4) REP + INT (nómina); (5) PLT de autoservicio. La verificación facial 1:1 es **Fase 2** (D11).

### 6.2 Fuera de alcance
- Cálculo de nómina, timbrado CFDI de nómina, cálculo de IMSS/ISR (solo exportación de incidencias y horas).
- NOM-035, reclutamiento, evaluación de desempeño, capacitación.
- **Rastreo continuo de ubicación**, geolocalización en segundo plano, monitoreo de pantalla/productividad, capturas de cámara o micrófono fuera del marcaje.
- Control de acceso físico (torniquetes, puertas) y gestión de visitantes.
- Viáticos y gastos de viaje.
- Regímenes especiales con reglas propias (autotransporte, trabajadores del hogar, deportistas, campo): se cubren con políticas configurables, **sin** lógica específica en el MVP (D19).

---

## 7. Glosario ES ↔ EN (identificadores de código)

Convención: clases y tablas en **PascalCase singular** en inglés; enumeraciones con valores en inglés; textos de UI en español.

| Español | Inglés (código) | Definición breve |
|---|---|---|
| Organización (cliente) | `Tenant` | Cliente del SaaS; frontera de aislamiento de datos y de facturación. |
| Razón social / patrón | `Employer` | Persona moral o física patrón (RFC, registros patronales). |
| Registro patronal IMSS | `EmployerRegistration` | Número de registro patronal de un `Employer` (1..n). |
| Centro de trabajo | `WorkSite` | Lugar físico de trabajo (domicilio, zona IANA, geocercas, IP). |
| Departamento / área | `Department` | Nodo del árbol organizacional. |
| Equipo | `Team` | Agrupación operativa transversal. |
| Persona trabajadora | `Employee` | Trabajador con relación laboral vigente o histórica. |
| Relación laboral | `Employment` | Vínculo trabajador–patrón con fechas de ingreso y baja. |
| Usuario | `User` | Identidad de acceso (puede o no ser `Employee`). |
| Jefe directo | `Manager` (`Employee.ManagerId`) | Responsable inmediato que aprueba y recibe avisos; uno solo vigente por trabajador (D38). |
| Asignación de jefe directo | `ManagerAssignment` | Historial con vigencia del jefe directo de un trabajador (D38). |
| Dirección (rol) | `ExecutiveViewer` | Rol de solo métricas agregadas con mínimo de celda (D40). |
| Delegación de aprobación | `ApprovalDelegation` | Cesión temporal de la facultad de aprobar. |
| Ruta / cadena de aprobación | `ApprovalRoute` | Niveles de aprobación por tipo de solicitud. |
| Rol · permiso · alcance | `Role` · `Permission` · `Scope` | Control de acceso por rol con alcance organizacional. |
| Grupo de políticas | `PolicyGroup` | Conjunto transversal de trabajadores con políticas comunes. |
| Política de asistencia | `AttendancePolicy` | Reglas de tolerancia, faltantes, recordatorios, etc. |
| Regla de verificación | `VerificationRule` | Métodos requeridos/permitidos y acción ante fallo. |
| Modalidad de trabajo | `WorkMode` (`OnSite`, `Remote`, `Hybrid`, `Field`) | Presencial, remoto, híbrido o viajero/campo. |
| Asignación de modalidad | `WorkModeAssignment` | Modalidad vigente con vigencia desde/hasta. |
| Patrón híbrido | `HybridPattern` | Calendario semanal de días presenciales y remotos. |
| Excepción de modalidad | `WorkModeException` | Cambio de modalidad para una fecha concreta. |
| Viaje / comisión | `BusinessTrip` | Periodo fuera de la base con destino y zona horaria. |
| Domicilio de teletrabajo | `TeleworkLocation` | Lugar declarado para teletrabajo. |
| Marcaje / checada | `Punch` | Evento de entrada, salida o pausa con hora y evidencia. |
| Tipo de marcaje | `PunchType` (`ClockIn`, `ClockOut`, `BreakStart`, `BreakEnd`) | Naturaleza del marcaje. |
| Estado del marcaje | `PunchStatus` (`Valid`, `UnderReview`, `Invalidated`) | Resultado de verificación/revisión. |
| Intento de marcaje no registrado | `PunchAttempt` | Intento atribuible que no se registra como marcaje: falla criptográfica o de integridad, o relación laboral no vigente (D18; RN-144). Nunca por fallas de verificación. |
| Comprobante de marcaje | `PunchReceipt` | Constancia que recibe el trabajador (folio, hora, huella digital). |
| Revisión de marcaje | `PunchReview` | Resolución de un marcaje `UnderReview`. |
| Nota del trabajador sobre un marcaje | `PunchAnnotation` | Anotación ligada a un marcaje que no lo modifica (D30). |
| Señal de riesgo · puntaje | `RiskSignal` · `RiskScore` | Indicadores de posible fraude y su ponderación. |
| Hora confiable | `TrustedTimestamp` | Hora del marcaje determinada por el servidor (o estimada en offline). |
| Zona horaria de referencia | `ReferenceTimeZone` | Zona IANA con la que se evalúa la jornada del día. |
| Registro de jornada (día) | `WorkdayRecord` | Consolidado diario: tramos, pausas, totales, incidencias. |
| Fecha de jornada | `WorkdayDate` | Fecha de negocio a la que pertenece la jornada. |
| Tramo trabajado | `WorkSegment` | Intervalo entre entrada y salida (o pausa). |
| Hoja de tiempos (periodo) | `Timesheet` | Conjunto de registros de un trabajador en un periodo. |
| Conformidad del resumen semanal | `TimesheetAcknowledgement` | Confirmación u objeción del trabajador sobre el resumen **semanal** de su registro (D21, D37). |
| Caso de objeción del resumen | `TimesheetObjectionCase` | Caso único para RH con los días objetados de un resumen semanal (D29). |
| Jornada incompleta / marcaje faltante | `MissingPunch` | Falta un marcaje esperado en la secuencia. |
| Pausa / comida | `Break` | Interrupción de la jornada (computable o no). |
| Geocerca | `Geofence` | Zona circular o poligonal válida para marcar. |
| Kiosco | `Kiosk` | Dispositivo compartido del centro (QR rotativo o estación de marcaje). |
| Dispositivo del trabajador | `EmployeeDevice` | Celular vinculado a un trabajador. |
| Código QR rotativo | `RotatingQrCode` | Código de presencia que cambia cada *N* segundos. |
| Credencial de kiosco | `KioskCredential` | PIN o QR personal para identificarse en kiosco compartido. |
| Foto de evidencia (selfie MVP) | `PunchEvidence` | Foto tomada al marcar, guardada solo como evidencia, sin comparación automática (D11); retención 90 días por defecto (D27). |
| Plantilla facial | `FaceTemplate` | Referencia biométrica enrolada (dato sensible). **Fase 2** (D11). |
| Verificación facial · prueba de vida | `FaceVerification` · `LivenessCheck` | Comparación 1:1 y detección de suplantación. **Fase 2** (D11). |
| Consentimiento | `Consent` | Consentimiento expreso (biometría, ubicación) con versión y evidencia. |
| Rango IP permitido | `AllowedIpRange` | CIDR desde el que se permite marcar en web. |
| Horario | `WorkSchedule` | Plantilla de horario (fijo, semanal, flexible). |
| Turno | `Shift` | Bloque programado de trabajo en una fecha. |
| Patrón de rotación | `ShiftRotation` | Ciclo de turnos que se repite. |
| Asignación de horario | `ScheduleAssignment` | Horario o rotación asignada con vigencia. |
| Tipo de jornada | `WorkdayType` (`Day`, `Night`, `Mixed`) | Diurna, nocturna o mixta (art. 60). |
| Tolerancia | `GracePeriod` | Minutos de margen antes de considerar retardo. |
| Día de descanso | `RestDay` | Descanso semanal (art. 69). |
| Día festivo / descanso obligatorio | `Holiday` · `HolidayCalendar` | Días del art. 74 y adicionales de la empresa. |
| Incidencia | `Incident` · `IncidentType` | Evento que afecta la asistencia (retardo, salida anticipada…). |
| Retardo | `LateArrival` | Entrada posterior a la hora programada + tolerancia. |
| Aviso de retardo | `LateArrivalNotice` | Aviso informativo con hora estimada y motivo. |
| Permiso para llegar tarde | `LateArrivalPermissionRequest` | Solicitud anticipada con aprobación. |
| Salida anticipada | `EarlyDeparture` · `EarlyDepartureRequest` | Salida antes de la hora programada (aviso o permiso). |
| Permiso por horas | `HourlyLeaveRequest` | Ausencia parcial dentro de la jornada. |
| Justificación | `Justification` | Explicación posterior de un retardo o falta. |
| Aviso de inasistencia | `AbsenceNotice` | El trabajador avisa que no asistirá hoy. |
| Solicitud · estado | `Request` · `RequestStatus` (`Pending`, `Approved`, `Rejected`, `Cancelled`, `Expired`) | Base común de solicitudes. |
| Aprobación | `ApprovalStep` | Decisión de un aprobador en un nivel. |
| Vacaciones · solicitud | `Vacation` · `VacationRequest` | Días de vacaciones y su solicitud. |
| Saldo de vacaciones | `VacationBalance` | Días generados, tomados, programados y vencidos. |
| Periodo vacacional | `VacationEntitlementPeriod` | Derecho generado por cada año de servicio. |
| Política de vacaciones | `VacationPolicy` | Tabla de días (≥ art. 76) y reglas. |
| Constancia anual de vacaciones | `VacationStatement` | Documento del art. 81. |
| Antigüedad | `Seniority` · `SeniorityDate` | Tiempo de servicio reconocido. |
| Ausencia · tipo | `Absence` · `AbsenceType` | Día u horas no trabajadas por una causa. |
| Permiso con/sin goce | `LeaveRequest` (`IsPaid`) | Solicitud de ausencia autorizada. |
| Incapacidad | `MedicalLeave` (`GeneralIllness`, `WorkRisk`, `Maternity`) | Incapacidad IMSS con folio. |
| Licencia legal | `StatutoryLeave` | Maternidad, paternidad, adopción, lactancia, etc. |
| Falta injustificada | `UnjustifiedAbsence` | Día programado sin marcaje ni causa. |
| Adjunto | `Attachment` | Documento asociado (PDF/imagen). |
| Horas extra | `Overtime` · `OvertimeRequest` | Tiempo que excede la jornada; su autorización. |
| Clasificación de horas extra | `OvertimeRate` (`Double`, `Triple`) | Tipo de pago para exportación. |
| Corrección de marcaje | `PunchCorrection` | Propuesta de cambio sobre un marcaje o jornada. |
| Estado de corrección | `CorrectionStatus` (`PendingEmployee`, `PendingApproval`, `Accepted`, `Rejected`, `NoResponse`, `EmployerResolved`, `Withdrawn`) | Ciclo de vida de la corrección. |
| Bitácora de auditoría | `AuditLog` · `AuditEntry` | Registro inmutable de acciones. |
| Convenio de registro de jornada | `TimeRecordingAgreement` · `AgreementAcceptance` | Documento acordado y su aceptación. |
| Aviso de privacidad | `PrivacyNotice` | Aviso LFPDPPP versionado. |
| Exportación para autoridad | `AuthorityExport` | Paquete para inspección o juicio. |
| Retención por litigio | `LegalHold` | Congelamiento de la supresión de los registros de un trabajador, centro, razón social o periodo (D28, MVP). |
| Manifiesto de integridad | `IntegrityManifest` | Hashes y firma de un paquete exportado. |
| Periodo de nómina · cierre | `PayPeriod` · `PayPeriodClose` | Periodo de pago y su bloqueo. |
| Layout de nómina | `PayrollExportLayout` | Formato configurable de exportación. |
| Notificación · preferencia | `Notification` · `NotificationPreference` | Mensaje al usuario y sus canales. |
| Recordatorio · escalamiento | `Reminder` · `Escalation` | Aviso programado; subida de nivel por falta de respuesta. |
| Ventana de desconexión | `DisconnectionWindow` | Periodo sin notificaciones no críticas. |
| Plan · suscripción | `Plan` · `Subscription` | Oferta comercial y contratación del tenant. |
| Trabajador activo facturable | `BillableEmployee` | Unidad de cobro mensual. |
| Catálogo normativo | `RegulatoryParameterSet` | Parámetros legales versionados por vigencia. |
| Webhook | `WebhookSubscription` | Suscripción a eventos (Fase 2). |
| Proveedor de identidad | `IdentityProvider` | SSO OIDC/SAML (Fase 2). |

---

## 8. Requisitos funcionales

### 8.0 Convenciones y principios transversales
Formato de cada RF: título · prioridad · trazabilidad (artículo LFT, IDs `NRM`/`PRV`/`SEC`, decisiones `D##` del README u otros RF; "—" si no hay fundamento normativo) · historia de usuario · descripción · criterios de aceptación (CA) en Dado/Cuando/Entonces. Los cálculos detallados (retardos, horas extra, vacaciones) los define `03-reglas-de-negocio.md` (`RN`); aquí se definen comportamiento y resultado observable.

Principios que aplican a **todos** los módulos:
- **P-1 Nunca borrar.** Marcajes, solicitudes, aprobaciones y correcciones son de solo inserción; un cambio crea una versión nueva y ligada (RF-MAR-017, RF-COR-001).
- **P-2 Nunca inventar marcajes.** El sistema no genera entradas ni salidas automáticas; detecta faltantes y pide corrección (RF-MAR-010).
- **P-3 El tiempo trabajado no se borra por falta de autorización.** Una hora extra no autorizada sigue siendo tiempo registrado; la autorización solo cambia su clasificación (RF-HEX-002).
- **P-4 Nunca perder un marcaje real.** Ante una falla de verificación o una señal de riesgo, el marcaje **siempre** se registra "en revisión"; solo se rechaza por fallas criptográficas o de integridad (D18, RF-VER-011).
- **P-5 Hora en UTC + zona de referencia** (sección 4.3).
- **P-6 Parámetros legales versionados por vigencia**, no codificados (RF-PLT-008).
- **P-7 Todo se audita**: actor, rol, alcance, fecha/hora, IP/dispositivo, antes/después (RF-ADM-017).

---

### 8.1 MAR — Marcaje y registro de jornada

#### RF-MAR-001 · Registrar entrada
`MVP` · Traza: LFT art. 132 fr. XXXIV; art. 804 fr. III; NRM-001, NRM-004, NRM-005; RF-VER-010
- **Historia:** Como trabajador quiero registrar mi entrada desde la app para dejar constancia de la hora en que inicio mi jornada.
- **Descripción:** Botón principal "Registrar entrada" cuando no hay jornada abierta. Se evalúa la regla de verificación efectiva (RF-VER-010), se capturan las evidencias que exige (ubicación, QR, selfie) y se crea `Punch{Type=ClockIn}` con `ClientPunchId` (UUID v7 generado en el cliente), hora del dispositivo, `TrustedTimestamp`, zona IANA de captura y de referencia, canal, métodos y resultados de verificación, y comentario opcional (≤ 280 caracteres).
- **CA1:** **Dado** un trabajador sin jornada abierta y con verificación exitosa, **cuando** pulsa "Registrar entrada", **entonces** se crea un marcaje `Valid`, se abre la jornada y se muestra el comprobante (RF-MAR-012) en ≤ 2 s con conexión.
- **CA2:** **Dado** que la verificación falla y la acción ante fallo es `Flag`, **cuando** registra, **entonces** el marcaje se crea `UnderReview` con el motivo, el trabajador ve "Registrado — en revisión" y el marcaje aparece en la bandeja de revisión (RF-VER-014).
- **CA3:** **Dado** un trabajador dado de baja o con relación laboral no vigente, **cuando** intenta marcar, **entonces** se bloquea con "Tu cuenta no está activa" y se guarda un `PunchAttempt`.

#### RF-MAR-002 · Registrar salida
`MVP` · Traza: LFT art. 132 fr. XXXIV; NRM-001, NRM-004
- **Historia:** Como trabajador quiero registrar mi salida para que conste la hora en que termina mi jornada y se calculen mis horas.
- **Descripción:** Disponible con jornada abierta. Aplica la misma verificación que la entrada (la regla puede diferir por tipo de marcaje). Al terminar muestra el resumen del día: tiempo bruto, pausas, tiempo efectivo y posible excedente (informativo).
- **CA1:** **Dado** una jornada abierta desde las 09:02, **cuando** registra la salida a las 18:05 con verificación exitosa, **entonces** la jornada se cierra y la app muestra 9 h 03 min brutas, las pausas y el neto.
- **CA2:** **Dado** una pausa abierta, **cuando** pulsa "Registrar salida", **entonces** la app pide confirmar "Terminar pausa y registrar salida"; al confirmar, la pausa se cierra a la hora de salida con marca `ClosedByClockOut` y queda registrada la confirmación del trabajador.

#### RF-MAR-003 · Registrar inicio y fin de comida o pausa
`MVP` · Traza: LFT arts. 63 y 64; NRM-003, NRM-022; RF-TUR-006
- **Historia:** Como trabajador quiero registrar el inicio y el fin de mi comida o pausa para que el descanso quede separado del tiempo trabajado.
- **Descripción:** Tipos de pausa por política (comida, descanso, personal), cada uno con "computa como tiempo efectivo" (art. 64), duración esperada y "marcaje obligatorio". Si la política no exige marcar pausas, el botón no aparece y se aplica la pausa programada del horario sin crear marcajes.
- **CA1:** **Dado** una comida de 60 min no computable con marcaje obligatorio, **cuando** registra el inicio a las 14:00 y el fin a las 15:10, **entonces** el registro muestra 70 min de pausa no computable y, si la política lo define, una incidencia "pausa excedida 10 min".
- **CA2:** **Dado** una pausa computable, **cuando** se registra, **entonces** se muestra como pausa pero suma al tiempo efectivo.

#### RF-MAR-004 · Estado de la jornada y validación de secuencia
`MVP` · Traza: NRM-007; RF-MAR-001..003
- **Historia:** Como trabajador quiero ver en todo momento si estoy trabajando, en pausa o fuera de jornada para no equivocarme de botón.
- **Descripción:** App y web muestran el estado, la hora de entrada, el tiempo transcurrido, la siguiente acción esperada y el horario del día. Secuencia válida: `ClockIn → (BreakStart → BreakEnd)* → ClockOut`. Un marcaje fuera de secuencia (dos dispositivos, sincronización tardía) **se conserva** con la señal `OutOfSequence` y queda en revisión; nunca se descarta.
- **CA1:** **Dado** una jornada abierta, **cuando** abre la app, **entonces** ve "Trabajando desde 08:57 (3 h 12 min)" y los botones "Iniciar pausa" y "Registrar salida".
- **CA2:** **Dado** un `ClockIn` offline que llega después de otro `ClockIn` en línea del mismo día, **cuando** el servidor lo recibe, **entonces** conserva ambos ordenados por hora confiable y marca el segundo `UnderReview` con `OutOfSequence`.

#### RF-MAR-005 · Idempotencia y prevención de duplicados
`MVP` · Traza: SEC-013; RNF-008
- **Historia:** Como RH quiero que un doble toque o un reintento de red no genere marcajes duplicados para que el registro quede limpio.
- **Descripción:** El servidor es idempotente por (tenant, trabajador, `ClientPunchId`). En el cliente, un marcaje del mismo tipo dentro de una ventana configurable (por defecto 60 s) después de otro aceptado no se crea: se muestra el comprobante existente.
- **CA1:** **Dado** un marcaje enviado dos veces con el mismo `ClientPunchId`, por el mismo trabajador y dispositivo y con el mismo contenido, **cuando** llega el segundo, **entonces** el servidor responde con el marcaje original (mismo folio) sin crear otro; si cambia el trabajador, el dispositivo o el contenido, responde `ClientPunchIdConflict` sin datos del original (RN-023).
- **CA2:** **Dado** una entrada registrada hace 20 s, **cuando** pulsa entrada otra vez, **entonces** no se crea marcaje y aparece "Ya registraste tu entrada a las 08:57".

#### RF-MAR-006 · Marcaje sin conexión
`MVP` · Traza: LFT art. 132 fr. XXXIV; NRM-004, NRM-053; SEC-012, SEC-013, SEC-039; D25; RNF-007; RF-MAR-007
- **Historia:** Como trabajador de campo o con pocos datos quiero registrar mi marcaje aunque no tenga internet para que mi jornada quede registrada a la hora real.
- **Descripción:** La app guarda el marcaje en almacenamiento local cifrado con `ClientPunchId`, hora del dispositivo, reloj monotónico (tiempo desde el arranque), último desfase conocido servidor–dispositivo, evidencias (GPS, QR leído, selfie) y firma con la clave del dispositivo vinculado (RF-VER-013). Valida localmente lo que puede (geocerca descargada, QR) y deja pendiente lo que requiere servidor (en Fase 2, la verificación facial). Ventana offline: **72 h por defecto, configurable por empresa hasta un máximo de 7 días** (D25); lo que llega fuera de la ventana se acepta "en revisión" con señal de riesgo, nunca se descarta.
- **CA1:** **Dado** un trabajador sin conexión, **cuando** registra su entrada, **entonces** el marcaje se guarda localmente en ≤ 1 s, aparece "pendiente de enviar" en el historial y se muestra un comprobante provisional.
- **CA2:** **Dado** un marcaje offline de hace 80 h con ventana de 72 h, **cuando** se sincroniza, **entonces** se acepta como `UnderReview` con la señal `OfflineDelayExceeded` y nunca se descarta.
- **CA3:** **Dado** que hay marcajes pendientes, **cuando** el trabajador intenta cerrar sesión o desinstalar desde la app, **entonces** la app lo impide hasta sincronizar o muestra una advertencia explícita; los marcajes pendientes no se borran sin sincronizarse.

#### RF-MAR-007 · Sincronización y hora confiable
`MVP` · Traza: LFT art. 132 fr. XXXIV; NRM-004; SEC-011, SEC-014; RNF-009
- **Historia:** Como RH quiero que la hora de los marcajes offline sea confiable aunque el trabajador cambie la hora de su celular para que el registro tenga valor probatorio.
- **Descripción:** Al sincronizar, el servidor calcula `TrustedTimestamp`: si no hubo reinicio desde la última sincronización, hora = hora del servidor en esa sincronización + (monotónico del marcaje − monotónico de esa sincronización). Si hubo reinicio, usa la hora del dispositivo corregida con el último desfase y agrega la señal `TimeUnverifiable`. Si la hora del dispositivo y la estimada difieren más que un umbral (por defecto 5 min), agrega `ClockSkewExceeded` (severidad `Medium` en offline) → `UnderReview`. Se guardan ambas horas. Envío FIFO, idempotente, con reintentos y backoff, al abrir la app y al recuperar conectividad (sin depender de tareas en segundo plano).
- **CA1:** **Dado** un marcaje offline capturado 2 h después de la última sincronización, sin reinicio y con la hora del dispositivo adelantada 30 min, **cuando** se sincroniza, **entonces** `TrustedTimestamp` = hora de la última sincronización + 2 h (± 2 s) y el marcaje lleva `ClockSkewExceeded`.
- **CA2:** **Dado** 50 marcajes pendientes, **cuando** se recupera la conexión con la app abierta, **entonces** todos se envían y confirman en ≤ 60 s y cambian a "enviado".

#### RF-MAR-008 · Jornadas que cruzan medianoche
`MVP` · Traza: LFT arts. 60 y 61; NRM-006, NRM-019
- **Historia:** Como supervisor de planta quiero que un turno de 22:00 a 06:00 se registre como una sola jornada para que las horas y los retardos se calculen bien.
- **Descripción:** `WorkdayDate` = fecha, en la zona de referencia, del inicio del turno programado al que se asocia el `ClockIn` (ventana de asociación configurable, por defecto ± 4 h del inicio). Sin turno: la fecha del `ClockIn`. La jornada sigue abierta después de medianoche hasta su `ClockOut` o hasta el límite de jornada abierta (por defecto 16 h), y después se declara faltante (RF-MAR-010).
- **CA1:** **Dado** un turno del lunes 22:00 al martes 06:00, **cuando** entra el lunes a las 21:55 y sale el martes a las 06:03, **entonces** se registra una sola jornada con fecha del lunes, 8 h 08 min brutas, tipo nocturna.
- **CA2:** **Dado** un trabajador sin turno que entra el 31-dic a las 23:30 y sale el 1-ene a las 07:30, **entonces** la jornada tiene fecha 31-dic y las horas que caen en el festivo del 1-ene se identifican por separado para su tratamiento (RN en 03).

#### RF-MAR-009 · Jornadas partidas y varios tramos en el día
`MVP` · Traza: LFT art. 59; NRM-003; RF-TUR-001
- **Historia:** Como trabajador con horario partido quiero registrar varias entradas y salidas el mismo día para que todos mis tramos cuenten en una sola jornada.
- **Descripción:** Una jornada admite *n* tramos. Se agrupan en la misma `WorkdayDate` si corresponden al mismo turno partido programado o si el intervalo entre una salida y la siguiente entrada es menor a un umbral (por defecto 6 h). El tiempo entre tramos no se computa.
- **CA1:** **Dado** un horario de 09–14 y 16–20, **cuando** marca a las 08:58, 14:02, 15:57 y 20:01, **entonces** hay una jornada con 2 tramos, 9 h 08 min trabajadas y 1 h 55 min sin computar.
- **CA2:** **Dado** un intervalo mayor al umbral sin turno partido, **cuando** vuelve a entrar, **entonces** se crea una segunda jornada en la misma fecha con la señal "doble jornada" para revisar el descanso entre jornadas.

#### RF-MAR-010 · Detección de marcajes faltantes
`MVP` · Traza: LFT art. 132 fr. XXXIV; NRM-007; P-2; RF-COR-004
- **Historia:** Como RH quiero detectar las jornadas incompletas para pedir a tiempo la corrección en lugar de inventar horas.
- **Descripción:** El sistema **nunca crea marcajes automáticos**. Detecta: (a) entrada sin salida al pasar el fin del turno + umbral (por defecto 4 h) o el límite de jornada abierta; (b) pausa sin fin; (c) salida sin entrada; (d) día programado sin marcajes ni ausencia/aviso → candidato a falta (RF-AUS-006). Crea `MissingPunch`, notifica al trabajador con acceso directo a "Solicitar corrección" y, si no se resuelve en *N* días (por defecto 2), al jefe.
- **CA1:** **Dado** un turno hasta las 18:00 y umbral de 4 h, **cuando** dan las 22:00 sin salida, **entonces** se crea `MissingPunch(ClockOut)`, el trabajador recibe "No registraste tu salida de hoy" con el botón de corrección y la jornada queda "incompleta" sin horas estimadas.
- **CA2:** **Dado** jornadas incompletas en el periodo, **cuando** se genera un reporte de horas, **entonces** aparecen con el indicador "incompleta" y no se les imputan horas estimadas.

#### RF-MAR-011 · Recordatorios de marcaje
`MVP` · Traza: NRM-050; RF-NOT-005; RF-MOD-007
- **Historia:** Como trabajador quiero que la app me recuerde marcar entrada, salida y fin de pausa para que no se me olvide.
- **Descripción:** Recordatorios basados en el **horario**, no en la ubicación: entrada (inicio + X min sin marcaje ni ausencia/permiso/aviso), salida (fin + X min con jornada abierta), fin de pausa (duración esperada + X min). Configurables por política; el trabajador puede silenciarlos salvo que sean obligatorios. Se programan como notificaciones locales (funcionan offline), con push del servidor como respaldo; la local se cancela si ya marcó. No se envían en festivos, descansos ni ausencias.
- **CA1:** **Dado** un horario a las 09:00 con recordatorio a +10 min, **cuando** a las 09:10 no hay entrada ni aviso, **entonces** recibe "¿Ya llegaste? Registra tu entrada".
- **CA2:** **Dado** vacaciones aprobadas para hoy, **entonces** no recibe recordatorios.

#### RF-MAR-012 · Comprobante de marcaje
`MVP` · Traza: LFT art. 132 fr. XXXIV; NRM-008, NRM-012
- **Historia:** Como trabajador quiero un comprobante de cada marcaje para tener prueba de que registré mi jornada.
- **Descripción:** `PunchReceipt` con folio legible (p. ej., `J-7K3P-9Q2D`), tipo, fecha y hora (local y de referencia), centro o municipio, método, estado (válido / en revisión / pendiente de envío) y huella criptográfica corta (8 caracteres del hash del marcaje). Se consulta en el historial; envío por correo opcional (preferencia). Offline: comprobante provisional que se actualiza al sincronizar.
- **CA1:** **Dado** un marcaje aceptado, **cuando** se muestra el comprobante, **entonces** incluye folio, hora, método, estado y huella, y RH puede buscar el marcaje por ese folio.
- **CA2:** **Dado** un marcaje que pasa de `UnderReview` a `Valid` o `Invalidated`, **entonces** el comprobante refleja el nuevo estado y el trabajador recibe una notificación.

#### RF-MAR-013 · Historial del trabajador
`MVP` · Traza: LFT art. 132 fr. XXXIV; NRM-008; PRV-017
- **Historia:** Como trabajador quiero consultar mis marcajes y jornadas por día, semana y mes para revisar mis horas y detectar errores.
- **Descripción:** Vista diaria (marcajes, pausas, total, incidencias, estado), semanal y mensual (trabajado vs. programado, retardos, horas extra, ausencias). Muestra las correcciones (valor original y vigente) con su estado. Desde un día puede solicitar corrección o justificar. Caché offline de los últimos 31 días.
- **CA1:** **Dado** una semana con un día corregido, **cuando** la consulta, **entonces** ve el indicador "corregido", ambos valores, quién lo corrigió y cuándo.
- **CA2:** **Dado** que no hay conexión, **cuando** abre el historial, **entonces** ve los últimos 31 días con la leyenda "actualizado al dd/mm hh:mm".

#### RF-MAR-014 · Constancia descargable del registro de jornada
`MVP` · Traza: LFT art. 132 fr. XXXIV; NRM-008; PRV-017; RF-AUT-004
- **Historia:** Como trabajador quiero descargar en PDF el registro de mi jornada de un periodo para conservarlo o presentarlo cuando lo necesite.
- **Descripción:** PDF por rango (máximo 12 meses) con datos del patrón, centro y trabajador; cada jornada con marcajes, correcciones y su estado; totales; folio y código de verificación (RF-AUT-004). Un extrabajador lo solicita a RH, que lo genera desde el panel.
- **CA1:** **Dado** el rango del 1-ene al 31-mar, **cuando** lo descarga, **entonces** obtiene un PDF con todas las jornadas y un código de verificación válido.
- **CA2:** **Dado** un rango mayor a 12 meses, **entonces** se le pide dividirlo.

#### RF-MAR-015 · Marcaje en kiosco compartido
`MVP` · Traza: LFT art. 132 fr. XXXIV; NRM-005; SEC-018; RF-VER-005; RF-ADM-016
- **Historia:** Como operador de planta sin smartphone quiero checar en la tablet de la entrada para registrar mi jornada sin usar celular.
- **Descripción:** El kiosco en modo "estación de marcaje" permite identificarse (RF-VER-005), muestra nombre y foto de perfil para confirmar, ofrece solo las acciones válidas según el estado de la jornada y aplica la verificación del centro (p. ej., PIN + selfie-evidencia; la verificación facial 1:1 es Fase 2, D11). Funciona offline con cola local cifrada y caché de credenciales del centro (hasheadas). Vuelve a la pantalla de inicio a los 5 s. Si el trabajador tiene app o correo, le llega el comprobante.
- **CA1:** **Dado** un kiosco en línea y un trabajador con PIN válido, **cuando** marca su entrada con la selfie-evidencia capturada, **entonces** el marcaje queda `Valid` con canal `Kiosk` y el id del kiosco, y la pantalla muestra "Entrada 21:56 — Juan P.".
- **CA2:** **Dado** un kiosco sin conexión, **cuando** marcan 40 trabajadores, **entonces** los marcajes se encolan y se sincronizan al volver la red con hora confiable (RF-MAR-007).
- **CA3:** **Dado** un trabajador de otro centro, **cuando** se identifica, **entonces** marca con la señal `ForeignSite`: `Low` (`Valid`) si la política lo permite, o `Medium` (`UnderReview`) si no; nunca se bloquea (D18, RN-151).

#### RF-MAR-016 · Marcaje desde la web
`MVP` · Traza: NRM-005; SEC-020; RF-VER-009
- **Historia:** Como trabajador remoto o de oficina quiero registrar mi jornada desde el navegador para no depender del celular.
- **Descripción:** Portal web del trabajador (responsivo) con los mismos estados y acciones que la app; verificación según la regla (IP, geolocalización opcional del navegador). `SUPUESTO:` la web no tiene modo offline.
- **CA1:** **Dado** que la regla permite web sin restricción, **cuando** Diego marca su entrada desde la laptop, **entonces** el marcaje se registra con canal `Web`, la IP y el user-agent.
- **CA2:** **Dado** que la regla de su grupo no permite web, **entonces** no aparece el botón y se le indica el canal permitido.

#### RF-MAR-017 · Inmutabilidad del marcaje
`MVP` · Traza: LFT art. 132 fr. XXXIV; NRM-009, NRM-012; SEC-005, SEC-006; P-1
- **Historia:** Como director de RH quiero que nadie pueda editar ni borrar un marcaje para que el registro sea defendible ante la autoridad.
- **Descripción:** Los marcajes son de solo inserción. Ningún rol (tampoco `TenantAdmin` ni `PlatformAdmin`) puede modificar su hora, tipo o evidencias; los cambios van por corrección (COR), que crea una versión ligada. Cada marcaje se encadena criptográficamente con el anterior del mismo trabajador (mecanismo en 05/SEC). Un cambio de estado (`UnderReview → Valid`) es un evento adicional, no una edición.
- **CA1:** **Dado** cualquier rol, **cuando** intenta editar o borrar un marcaje por UI o API, **entonces** la operación no existe (405) y, si fue por API, el intento queda en bitácora.
- **CA2:** **Dado** un marcaje alterado directamente en la base de datos, **cuando** se ejecuta la verificación de integridad, **entonces** se reporta la cadena del trabajador como rota, con el primer marcaje inconsistente.

#### RF-MAR-018 · Marcaje asistido por supervisor (cuadrilla)
`Fase 2` · Traza: LFT art. 132 fr. XXXIV; NRM-005; RF-COR-003
- **Historia:** Como supervisor de obra quiero registrar la entrada de mi cuadrilla desde mi celular para cubrir a quienes no tienen smartphone en sitios sin kiosco.
- **Descripción:** El supervisor elige a las personas y registra el marcaje de cada una con su propia ubicación y una foto individual o grupal. Canal `SupervisorAssisted`, autor = supervisor. Vale como acordado cuando el trabajador lo confirma (en su app o en el siguiente kiosco).
- **CA1:** **Dado** una cuadrilla de 6, **cuando** el supervisor registra la entrada de las 6, **entonces** se crean 6 marcajes `SupervisorAssisted` en estado "pendiente de confirmación del trabajador".

---

### 8.2 VER — Verificación

#### RF-VER-001 · Ubicación solo al marcar
`MVP` · Traza: LFT art. 330-I; NRM-051; PRV-006, PRV-014; RNF-018
- **Historia:** Como trabajador quiero que mi ubicación se tome solo en el momento de marcar para que no me rastreen durante el día.
- **Descripción:** La app pide permiso de ubicación "mientras se usa la app", nunca "siempre". Al marcar toma una lectura con timeout (por defecto 15 s) y precisión objetivo (≤ 50 m); guarda latitud, longitud, precisión, fuente, indicador de ubicación simulada y hora de la lectura. No hay tareas de ubicación en segundo plano. Si la regla no exige ubicación, no se pide.
- **CA1:** **Dado** el paquete de la app, **cuando** se revisan los permisos declarados, **entonces** no incluye ubicación en segundo plano (`ACCESS_BACKGROUND_LOCATION` / "Always").
- **CA2:** **Dado** una lectura de 300 m de precisión con umbral de 100 m, **cuando** marca, **entonces** se reintenta hasta el timeout y, si no mejora, se registra con la señal `LowLocationAccuracy` y el resultado del método según RN-142 (geocerca: `Indeterminate` → `UnderReview`; ubicación libre: `Pass` con la señal).
- **CA3:** **Dado** el permiso de ubicación denegado y una regla que lo exige, **entonces** la app explica por qué lo necesita y ofrece el método alternativo configurado.

#### RF-VER-002 · Validación contra geocerca
`MVP` · Traza: NRM-005; PRV-015; SEC-016; RF-ADM-004
- **Historia:** Como RH quiero definir zonas válidas de marcaje por centro para asegurar que el personal presencial marque en su lugar de trabajo.
- **Descripción:** Geocercas circulares (radio de 50 a 2,000 m) o poligonales (hasta 50 vértices) asociadas a centros. Dentro si la distancia al borde ≤ precisión reportada, con un margen de "beneficio de la duda" configurable. La app descarga las geocercas aplicables para validar offline y el servidor revalida con la geocerca vigente a la hora confiable. Resultado: `Inside`, `Outside(distancia)` o `Indeterminate(precisión)`.
- **CA1:** **Dado** una geocerca circular de 150 m, **cuando** marca a 120 m del centro con 20 m de precisión, **entonces** el resultado es `Inside` y el marcaje `Valid`.
- **CA2:** **Dado** que marca a 400 m del centro, **entonces** el resultado es `Outside(250 m del borde)` y el marcaje queda `UnderReview` (RF-VER-011, D18).
- **CA3:** **Dado** que la geocerca cambió mientras el trabajador estaba offline, **cuando** se sincroniza, **entonces** prevalece la geocerca vigente a la hora confiable del marcaje.

#### RF-VER-003 · Ubicación libre (viajeros y campo)
`MVP` · Traza: NRM-053; PRV-014, PRV-015; RF-MOD-005
- **Historia:** Como vendedor viajero quiero marcar desde cualquier lugar dejando registrada mi ubicación para demostrar dónde empecé y terminé mi jornada.
- **Descripción:** Regla "ubicación requerida sin restricción": se captura la ubicación y el servidor obtiene una referencia legible (municipio y estado por geocodificación inversa) sin bloquear el marcaje. Aplican las señales de riesgo. Los jefes ven el punto del marcaje, nunca trayectos.
- **CA1:** **Dado** Ramiro en Culiacán, **cuando** marca su entrada, **entonces** el marcaje es `Valid` con "Culiacán, Sin." y zona `America/Mazatlan`.
- **CA2:** **Dado** que se detecta una ubicación simulada, **entonces** el marcaje queda `UnderReview` con la señal `MockLocationDetected`.

#### RF-VER-004 · QR rotativo en kiosco
`MVP` · Traza: NRM-005; SEC-017; RF-ADM-016
- **Historia:** Como RH quiero que el personal presencial escanee en la entrada un QR que cambia constantemente para comprobar que estaba físicamente ahí.
- **Descripción:** El kiosco muestra un QR con (tenant, kiosco, ventana de tiempo, código HMAC con el secreto del kiosco, estilo TOTP) que rota cada 30 s (configurable entre 15 y 120 s). La app lo escanea y guarda contenido y hora; el servidor valida la firma, que el kiosco esté activo, que el trabajador pueda marcar en ese centro y que la ventana coincida con la hora confiable (± 1 ventana). Funciona con kiosco y app offline (validación diferida).
- **CA1:** **Dado** un QR vigente, **cuando** Lupita lo escanea y marca, **entonces** el marcaje es `Valid` con método QR y el kiosco identificado.
- **CA2:** **Dado** un QR caducado (foto tomada hace 5 min), **cuando** se escanea, **entonces** se agrega la señal `QrTokenExpired` y se aplica RF-VER-011 (queda `UnderReview` salvo que otro método del mismo grupo dé `Pass`, RN-141).
- **CA3:** **Dado** el mismo código usado por varios trabajadores desde dispositivos a más de 1 km del kiosco, **entonces** se agrega la señal `QrTokenReplayed`.

#### RF-VER-005 · Identificación en kiosco compartido
`MVP` · Traza: SEC-018, SEC-027; RF-MAR-015
- **Historia:** Como operador sin smartphone quiero identificarme en el kiosco con mi PIN o credencial para poder marcar.
- **Descripción:** Métodos: número de empleado + PIN (4–6 dígitos), credencial con QR personal impreso (firmado y revocable) o ambos. Bloqueo de 5 min tras 5 intentos fallidos. Si la regla exige selfie, el PIN no basta. RH puede reimprimir y revocar credenciales.
- **CA1:** **Dado** 5 intentos de PIN incorrectos, **entonces** el kiosco bloquea a ese trabajador 5 min y registra los intentos.
- **CA2:** **Dado** una credencial revocada, **cuando** se escanea, **entonces** se rechaza con "Credencial no válida, acude con RH".

#### RF-VER-006 · Enrolamiento facial con consentimiento expreso
`Fase 2` (D11) · Traza: LFPDPPP (datos sensibles); PRV-008, PRV-010, PRV-011, PRV-012, PRV-013; D11
- **Historia:** Como trabajador quiero decidir informadamente si consiento la verificación facial para que mis datos biométricos solo se usen con mi permiso.
- **Descripción:** Antes de enrolar se muestra el consentimiento específico versionado con dos opciones de igual peso visual: "Acepto" y "Prefiero un método alternativo". Si acepta: captura guiada con prueba de vida, generación de plantilla con el proveedor (05) y almacenamiento de la referencia (no de la foto, salvo política). El consentimiento se puede revocar en cualquier momento, con lo que se elimina la plantilla y se asigna la alternativa. Enrolamiento en la app o en kiosco con asistencia de RH.
- **CA1:** **Dado** un trabajador que elige "método alternativo", **entonces** no se captura su rostro y se le asigna la alternativa configurada (RF-VER-008), sin bloqueo ni penalización.
- **CA2:** **Dado** que revoca su consentimiento, **cuando** lo confirma, **entonces** la plantilla se elimina en ≤ 24 h, queda evidencia de la revocación y los siguientes marcajes usan la alternativa.

#### RF-VER-007 · Verificación facial 1:1 con prueba de vida
`Fase 2` (D11) · Traza: PRV-011, PRV-023; SEC-056; D11; RF-VER-011
- **Nota MVP:** en el MVP la selfie se guarda **solo como evidencia**, sin comparación automática, con revisión humana cuando hay señales de riesgo (D11; RN-142 "Selfie-evidencia"); la foto se retiene 90 días por defecto, configurable 30–180, salvo disputa o legal hold (D27). Este RF se activa en Fase 2, sujeto a la aprobación de Acceso Limitado de Azure AI Face.
- **Historia:** Como RH quiero que la selfie del marcaje se compare con el rostro enrolado del trabajador para evitar que alguien marque por otro.
- **Descripción:** Selfie con prueba de vida pasiva y comparación **1:1** contra la plantilla del trabajador identificado; umbral configurable dentro de un rango seguro. Resultados: `Match`, `NoMatch`, `LivenessFailed`, `Pending` (offline: selfie cifrada en el dispositivo, verificación al sincronizar) y `ServiceUnavailable`. Retención de la imagen configurable: por defecto se elimina tras un `Match` y se conserva hasta resolver la revisión, con un máximo de 90 días (PRV-023; D27).
- **CA1:** **Dado** una selfie que coincide, **entonces** el marcaje es `Valid` con `Match` y su puntaje.
- **CA2:** **Dado** un `NoMatch`, **entonces** se aplica la acción ante fallo y la selfie queda disponible en la bandeja de revisión.
- **CA3:** **Dado** que el proveedor no responde, **entonces** el marcaje se registra `Pending`, se reintenta hasta 24 h y, si no se logra, pasa a `UnderReview(ServiceUnavailable)`; nunca se bloquea al trabajador por una falla del servicio.

#### RF-VER-008 · Método alternativo a la foto y a la biometría
`MVP` (alternativa a la biometría: `Fase 2`) · Traza: PRV-009; D11, D27; RF-VER-006
- **Historia:** Como trabajador que no quiere tomarse la foto de evidencia (o, en Fase 2, que no consiente la biometría) quiero un método alternativo equivalente para marcar sin desventaja.
- **Descripción:** **MVP:** quien no quiera tomarse la foto de evidencia puede pedir un método alternativo **sin justificar** y RH lo asigna (D27): QR rotativo, PIN + geocerca o confirmación del supervisor, según la política del centro o grupo. **Fase 2:** lo mismo para quien no consiente o no puede enrolarse en la verificación facial (discapacidad, fallas repetidas); para ellos la foto de evidencia **sin procesamiento biométrico** también es alternativa válida. La falta de foto o de biometría por usar la alternativa no genera señal de riesgo (PRV-009) y las métricas no distinguen a estos trabajadores en ningún indicador de desempeño.
- **CA1:** **Dado** un trabajador que solicita no tomarse la foto, **cuando** RH le asigna la alternativa, **entonces** sus marcajes ya no exigen foto, quedan `Valid` si cumplen la alternativa y no llevan `SelfieMissing` ni ninguna otra señal por esa causa.
- **CA2:** **Dado** una foto de evidencia, **entonces** no se envía a ningún servicio de reconocimiento facial (verificable en la bitácora de llamadas al proveedor).
- **CA3 (Fase 2):** **Dado** una regla con verificación facial y un trabajador sin consentimiento, **cuando** marca, **entonces** se le pide la alternativa y el marcaje es `Valid` si la cumple.

#### RF-VER-009 · Marcaje web con restricción por IP
`MVP` · Traza: SEC-020; RF-MAR-016
- **Historia:** Como RH quiero limitar el marcaje web a la red de la oficina para que el personal presencial no marque desde casa.
- **Descripción:** Rangos IPv4/IPv6 en CIDR por centro o tenant; la IP se evalúa en el servidor (cabecera del proxy de confianza). Sin coincidencia, el método da `Fail(IpNotAllowed)` (RN-142) y se aplica RF-VER-011. Se puede exigir además la geolocalización del navegador.
- **CA1:** **Dado** el rango 201.150.10.0/24, **cuando** marca desde 201.150.10.45, **entonces** el marcaje es `Valid` con método `WebIp`.
- **CA2:** **Dado** una IP fuera del rango, **entonces** el marcaje se registra `UnderReview` con el motivo `IpNotAllowed` (nunca se bloquea, D18); si la IP es de un anonimizador se agrega la señal `AnonymizerIp`.

#### RF-VER-010 · Reglas de verificación por nivel
`MVP` · Traza: NRM-005, NRM-051; PRV-016; README D8, D11; RN-141; sección 4; O-4
- **Historia:** Como administrador quiero definir qué métodos de verificación aplican por empresa, razón social, centro, grupo o trabajador para ajustar el control a cada realidad.
- **Descripción:** `VerificationRule`: canales permitidos (`App`, `Kiosk`, `Web`, `SupervisorAssisted`), métodos requeridos combinables con Y/O (p. ej., "QR **o** geocerca" **y** "selfie"), requisito de ubicación (no / libre / geocerca), acción ante fallo por método y vigencia. Se asigna en Tenant, Employer, WorkSite, PolicyGroup o Employee con herencia, y se resuelve según la modalidad efectiva del día. Vista "regla efectiva" por trabajador con su origen. Versionada y auditada.
- **CA1:** **Dado** un tenant con web permitida y el centro Planta con "solo kiosco + selfie", **cuando** un operador de Planta abre la web, **entonces** no puede marcar y ve "En tu centro se marca en kiosco".
- **CA2:** **Dado** un híbrido con martes presencial y lunes remoto, **cuando** marca el lunes, **entonces** aplica la regla de teletrabajo, y el martes la del centro.
- **CA3:** **Dado** que RH consulta la regla efectiva de un trabajador, **entonces** ve la regla y su origen ("heredada de PolicyGroup Vendedores").

#### RF-VER-011 · Acción ante fallo de verificación
`MVP` · Traza: LFT art. 132 fr. XXXIV; SEC-021; PRV-022; D18; P-4
- **Historia:** Como RH quiero que un marcaje que falla la verificación quede registrado en revisión para equilibrar el control sin perder registros.
- **Descripción:** Una verificación fallida (`Fail` o `Indeterminate`), o un `RiskScore`/severidad sobre el umbral, **siempre** registra el marcaje como `UnderReview` (D18; RN-144); no existe una acción "bloquear" configurable. Por política se puede activar **"pedir justificación"** (`JustificationRequired`) para señales `High`, sin impedir el registro. El marcaje solo se rechaza (no se crea `Punch`; se guarda `PunchAttempt` o `RejectedSubmission` y se ofrece reintentar) por **fallas criptográficas o de integridad**: firma inválida, dispositivo o kiosco revocado **antes** de la captura, token de kiosco inválido o QR con firma falsa (RN-143 `Reject`); y, por regla distinta, cuando la relación laboral no está vigente (RF-MAR-001 CA3). Un canal no permitido no ofrece el botón (no hay intento, RN-141). El trabajador siempre ve el motivo y qué hacer. Los marcajes `UnderReview` cuentan provisionalmente en los cálculos, con indicador, hasta que se resuelven (D18; RN-030).
- **CA1:** **Dado** un resultado `Outside`, **entonces** el marcaje queda `UnderReview` con su motivo y se notifica al revisor.
- **CA2:** **Dado** un QR caducado como único método del grupo, **entonces** el marcaje se crea `UnderReview` con `QrTokenExpired`; la app muestra "Registrado — en revisión" y ofrece agregar una nota (D30).
- **CA3:** **Dado** un QR con firma falsa, **entonces** no se crea marcaje, se guarda el intento con motivo `QrSignatureInvalid` y la app ofrece "Reintentar".
- **CA4:** **Dado** un administrador que intenta configurar una regla que rechace marcajes por fuera de geocerca, IP o señal de riesgo, **entonces** la opción no existe; solo puede elegir entre "en revisión" y "en revisión + pedir justificación".

#### RF-VER-012 · Señales de riesgo
`MVP` · Traza: SEC-015, SEC-016, SEC-021, SEC-022; PRV-022; D35; RN-143
- **Historia:** Como RH quiero que el sistema detecte señales de posible fraude en los marcajes para revisar solo los sospechosos.
- **Descripción:** Se usa **solo** el catálogo canónico de señales (06 §3.6.1, D35; severidades y puntaje en RN-143), entre otras: ubicación simulada (`MockLocationDetected`); integridad del dispositivo o de la app fallida — root, jailbreak, emulador, Play Integrity / App Attest (`DeviceIntegrityFailed`); dispositivo no vinculado (`DeviceMismatch`) o compartido por varios trabajadores (`SharedDevice`); dispositivo nuevo (`NewDevice`); dispositivo o kiosco revocado después de la captura (`DeviceRevokedAfterCapture`, `KioskRevokedAfterCapture`); clave de dispositivo solo de software (`WeakKeyStorage`); PIN de kiosco no confirmado (`KioskPinMismatch`); viaje imposible (`ImpossibleTravel`, velocidad entre marcajes > 250 km/h configurable, sin viaje registrado); manipulación de hora (`ClockSkewExceeded`, `TimeUnverifiable`); baja precisión (`LowLocationAccuracy`, `ApproximateLocationOnly`); QR caducado o reutilizado (`QrTokenExpired`, `QrTokenReplayed`); sincronización fuera de la ventana offline (`OfflineDelayExceeded`); fuera de secuencia (`OutOfSequence`); evidencia exigida que nunca llega (`EvidenceNotReceived`, `Medium`, D35); en Fase 2, `FaceMismatch` y `LivenessFailed`. Cada señal tiene severidad y peso configurables (salvo `Reject`) y un `RiskScore` ≥ umbral o una severidad ≥ `Medium` pasa a `UnderReview` (RN-144). Las señales nunca generan por sí solas descuentos, faltas ni sanciones (PRV-022). El motivo se muestra en lenguaje claro a RH y, como categoría, al trabajador.
- **CA1:** **Dado** dos trabajadores que marcan desde el mismo dispositivo en 10 min, **entonces** ambos marcajes llevan la señal `SharedDevice` y el segundo queda `UnderReview`.
- **CA2:** **Dado** un marcaje en CDMX a las 08:00 y otro en Monterrey a las 08:30 sin viaje registrado, **entonces** el segundo lleva la señal `ImpossibleTravel`.

#### RF-VER-013 · Vinculación de dispositivos del trabajador
`MVP` · Traza: SEC-012, SEC-022
- **Historia:** Como RH quiero que cada trabajador marque desde dispositivos vinculados a su cuenta para dificultar el marcaje por terceros.
- **Descripción:** Al activar la cuenta se vincula el dispositivo con una clave generada en él (Keystore / Secure Enclave). Límite configurable de dispositivos activos (por defecto 1). Para cambiar de dispositivo, el trabajador lo solicita desde el nuevo; según la política se aprueba en automático (con la señal `NewDevice` durante 24 h) o requiere aprobación de RH. RH puede desvincular.
- **CA1:** **Dado** un límite de 1 y un celular nuevo, **cuando** el trabajador inicia sesión, **entonces** se le informa que el anterior se desvinculará y, según la política, el nuevo queda activo o pendiente de RH.
- **CA2:** **Dado** un dispositivo desvinculado con marcajes offline pendientes, **cuando** se sincronizan, **entonces** se aceptan (firmados con la clave vigente al capturarlos) con la señal `DeviceRevokedAfterCapture`.

#### RF-VER-014 · Bandeja de revisión de marcajes
`MVP` · Traza: PRV-022, PRV-032; D18, D31; RF-COR-002; RF-NOT-006
- **Historia:** Como jefe o RH quiero una bandeja de marcajes en revisión con su evidencia para validarlos o invalidarlos rápido.
- **Descripción:** Lista filtrable por centro, motivo, fecha y riesgo, con la evidencia: mapa del punto y la geocerca, selfie (si se retuvo), señales, nota del trabajador (D30) e historial reciente del trabajador. En el MVP el mapa y la foto solo se ven en la web (D31); en móvil el jefe ve el motivo y resuelve. Acciones: **Validar** (pasa a `Valid`) o **Proponer invalidación** (crea una corrección que el trabajador acepta o rechaza, RF-COR-002; mientras tanto el marcaje sigue `UnderReview`). Validación masiva. Recordatorio por SLA configurable.
- **CA1:** **Dado** un marcaje `UnderReview`, **cuando** el jefe lo valida, **entonces** pasa a `Valid`, se notifica al trabajador y queda registrado quién y cuándo.
- **CA2:** **Dado** un marcaje sospechoso, **cuando** RH propone invalidarlo, **entonces** se crea una `PunchCorrection` en `PendingEmployee` y el marcaje sigue en el cómputo hasta que se resuelva (RF-COR-005).

---

### 8.3 MOD — Modalidades de trabajo

#### RF-MOD-001 · Asignación de modalidad con vigencia
`MVP` · Traza: LFT arts. 330-A y 330-B; NOM-037-STPS-2023; NRM-049
- **Historia:** Como RH quiero asignar a cada trabajador su modalidad con fechas de vigencia para aplicar las reglas correctas y conservar el historial.
- **Descripción:** `WorkModeAssignment` (OnSite, Remote, Hybrid, Field) con desde/hasta, motivo y documento opcional (p. ej., acuerdo de teletrabajo por escrito, art. 330-B). Se pueden programar cambios futuros. Importable por CSV.
- **CA1:** **Dado** un cambio de presencial a híbrido desde el 1-feb, **cuando** se consulta el 31-ene, **entonces** aplica presencial, y desde el 1-feb, híbrido.
- **CA2:** **Dado** una asignación nueva que se traslapa con la vigente, **entonces** la anterior se cierra el día previo y queda registrado.

#### RF-MOD-002 · Calendario híbrido
`MVP` · Traza: NRM-049; sección 4.2
- **Historia:** Como jefa de un equipo híbrido quiero definir qué días son presenciales y cuáles remotos para que se aplique la verificación correcta y yo sepa quién estará en oficina.
- **Descripción:** `HybridPattern` semanal o quincenal (semanas A/B) por trabajador o por equipo; vista de calendario para el jefe; el trabajador ve su calendario en la app.
- **CA1:** **Dado** un patrón con lunes y viernes remotos, **cuando** es lunes, **entonces** la app aplica la regla remota y la vista del jefe muestra "remoto".
- **CA2:** **Dado** un patrón de equipo y otro propio del trabajador, **entonces** prevalece el del trabajador.

#### RF-MOD-003 · Excepción de modalidad por día
`MVP` · Traza: NRM-049; sección 4.2; RF-INC-012
- **Historia:** Como trabajador presencial quiero solicitar trabajar desde casa un día concreto para que la autorización quede registrada.
- **Descripción:** Solicitud con fecha(s), modalidad y motivo, que aprueba el jefe; o asignación directa por jefe/RH. Al aprobarse, cambia la modalidad efectiva de ese día.
- **CA1:** **Dado** una excepción aprobada para trabajar remoto el jueves, **cuando** marca el jueves desde casa, **entonces** aplica la regla remota y el marcaje es `Valid`.
- **CA2:** **Dado** que la solicitud se aprueba después de que marcó fuera de la geocerca, **entonces** los marcajes de ese día en revisión por geocerca se revalidan en automático y queda registrado.

#### RF-MOD-004 · Registro de viajes y comisiones
`MVP` · Traza: NRM-053; sección 4.3 (Z4); RF-MOD-005
- **Historia:** Como vendedor viajero quiero registrar mis viajes y destinos para que mis marcajes fuera de la oficina y en otra zona horaria se interpreten bien.
- **Descripción:** `BusinessTrip`: fechas y horas, uno o varios destinos (ciudad, estado, país), zona IANA por destino (sugerida por ciudad), opción "horario en hora local" (activa por defecto), motivo, y aprobación o registro informativo según la política. El jefe o RH pueden registrarlo por el trabajador. Se admiten viajes al extranjero.
- **CA1:** **Dado** un viaje aprobado a Tijuana del 10 al 14, **cuando** marca el 11, **entonces** aplica ubicación libre y la zona de referencia es `America/Tijuana`.
- **CA2:** **Dado** un viaje registrado de forma retroactiva (≤ 7 días, configurable), **cuando** se aprueba, **entonces** se recalculan los retardos de esos días y se revalidan los marcajes en revisión por geocerca.

#### RF-MOD-005 · Marcaje durante un viaje
`MVP` · Traza: NRM-053; RF-VER-003; RF-MOD-009
- **Historia:** Como trabajador de viaje quiero marcar sin restricción de geocerca y ver mi hora local para no tener incidencias falsas.
- **Descripción:** Durante el viaje aplica ubicación libre (más la selfie si la regla la exige); la app muestra "De viaje: Tijuana". Si marca a más de X km de los destinos declarados se agrega la señal informativa `OffTripDestination`, que no cambia el estado. El cómputo del tiempo de traslado lo define 03.
- **CA1:** **Dado** un viaje vigente, **cuando** marca en Hermosillo, **entonces** el marcaje es `Valid` sin evaluar geocerca y con zona `America/Hermosillo`.
- **CA2:** **Dado** un marcaje a 300 km del destino declarado, **entonces** lleva la señal informativa y conserva su estado.

#### RF-MOD-006 · Domicilio de teletrabajo
`MVP` · Traza: LFT arts. 330-B y 330-I; NOM-037-STPS-2023; NRM-049, NRM-051; PRV-016; SEC-034
- **Historia:** Como RH quiero registrar el domicilio de teletrabajo declarado para cumplir con el régimen de teletrabajo y, si la política lo exige, validar ahí el marcaje.
- **Descripción:** Uno o varios domicilios con vigencia. Geocerca en el domicilio **desactivada por defecto**; solo se activa con aviso previo al trabajador. Solo RH ve la dirección exacta; el jefe no. La zona horaria del domicilio es la de referencia para los remotos.
- **CA1:** **Dado** una política sin geocerca en el domicilio, **cuando** Diego marca, **entonces** no se le pide ubicación.
- **CA2:** **Dado** una política con geocerca y un marcaje fuera de ella, **entonces** el marcaje queda `UnderReview` (RF-VER-011) y el jefe solo ve "fuera del domicilio declarado", sin coordenadas.

#### RF-MOD-007 · Derecho a la desconexión
`MVP` · Traza: LFT art. 330-E fr. VI; NOM-037-STPS-2023; NRM-050; RF-NOT-007
- **Historia:** Como trabajador remoto quiero que el sistema no me mande notificaciones ni pendientes fuera de mi jornada para ejercer mi derecho a la desconexión.
- **Descripción:** Fuera de la jornada programada (más un margen) y en descansos o vacaciones, las notificaciones no críticas al trabajador se difieren a su siguiente inicio de jornada. Al jefe que dispara una notificación en ese horario se le avisa "se entregará el dd a las hh:mm". Excepciones: recordatorio de salida con jornada abierta, seguridad de la cuenta y contacto marcado "fuerza mayor" (motivo obligatorio, queda en bitácora; NRM-050). Los plazos de respuesta (correcciones, resumen semanal) que venzan dentro de la desconexión se extienden al fin del siguiente día laboral (RN-150). Obligatorio para teletrabajo y configurable para el resto.
- **CA1:** **Dado** Diego con jornada hasta las 18:00, **cuando** su jefe rechaza una solicitud a las 21:00, **entonces** la notificación se entrega a las 09:00 de su siguiente día laboral.
- **CA2:** **Dado** una jornada todavía abierta después de la hora de salida, **entonces** sí recibe el recordatorio de salida.

#### RF-MOD-008 · Porcentaje de teletrabajo y umbral del 40 %
`MVP` (padrón formal NOM-037: `Fase 2`) · Traza: LFT art. 330-A; NOM-037-STPS-2023; NRM-049, NRM-052
- **Historia:** Como RH quiero conocer el porcentaje de tiempo remoto de cada trabajador para saber quién entra al régimen de teletrabajo.
- **Descripción:** Cálculo por periodo configurable (por defecto mensual) del % de jornadas y de horas en modalidad remota efectiva. Alerta cuando alguien que no está registrado como teletrabajador supera el 40 %. Reporte base para el padrón de teletrabajadores; el padrón formal y la lista de verificación de NOM-037 quedan en Fase 2.
- **CA1:** **Dado** un híbrido con 9 de 20 jornadas remotas (45 %), **entonces** RH recibe la alerta "supera 40 %: revisar régimen de teletrabajo (art. 330-A)".
- **CA2:** **Dado** un trabajador con modalidad `Remote`, **entonces** no se genera la alerta (ya está en el régimen).

#### RF-MOD-009 · Zona horaria de referencia y visualización
`MVP` · Traza: NRM-004; sección 4.3 (Z1–Z8); RNF-010
- **Historia:** Como RH quiero que cada jornada se evalúe en una zona horaria de referencia explícita para que retardos y fechas sean correctos aunque el trabajador viaje.
- **Descripción:** Implementa Z1–Z8. La zona del centro viene de su configuración; la del dispositivo y la de la ubicación se registran en cada marcaje. Los cambios de horario fronterizos se aplican con tzdb. "Horario en hora local en viajes" se configura por política.
- **CA1:** **Dado** un centro en `America/Mexico_City` con turno a las 09:00, **cuando** un trabajador sin viaje registrado marca en Tijuana a las 08:00 locales (10:00 en CDMX), **entonces** se calcula un retardo de 60 min y la app muestra ambas horas.
- **CA2:** **Dado** un trabajador en Ciudad Juárez, **cuando** el cambio de horario ocurre durante una jornada nocturna, **entonces** las horas trabajadas reflejan la duración real en UTC (p. ej., 7 h o 9 h de reloj según el sentido del cambio).

---

### 8.4 TUR — Turnos, horarios y calendarios

#### RF-TUR-001 · Plantillas de horario fijo
`MVP` · Traza: LFT arts. 58, 59 y 423 fr. II; NRM-018, NRM-020
- **Historia:** Como RH quiero crear plantillas de horario fijo para asignarlas a muchos trabajadores con la misma jornada.
- **Descripción:** Plantilla con nombre, días laborables, inicio y fin por día (pueden variar: L–V 09–18, S 09–13), tramos partidos, pausas programadas y tolerancias; la zona horaria se hereda del centro. Editar una plantilla en uso crea una versión con fecha efectiva.
- **CA1:** **Dado** una plantilla L–V 09:00–18:00 con comida de 14 a 15, **cuando** se asigna, **entonces** el horario diario programado es de 8 h efectivas y el trabajador lo ve en la app.
- **CA2:** **Dado** una edición de una plantilla en uso, **entonces** se crea una nueva versión con fecha efectiva y el historial conserva la anterior.

#### RF-TUR-002 · Distribución semanal acordada
`MVP` · Traza: LFT arts. 58, 59 y 61; reforma DOF 1-may-2026; NRM-020, NRM-021; RF-TUR-012
- **Historia:** Como RH quiero registrar la distribución semanal de horas acordada con el trabajador para respetar lo pactado y los límites legales.
- **Descripción:** Distribuciones (5×2, 6×1 u otras que permita la ley) con horas distintas por día, validadas contra la jornada máxima diaria (art. 61) y la semanal vigente (RF-TUR-012), con referencia al documento de acuerdo (contrato, CCT o convenio). Exceso → advertir o bloquear (configurable).
- **CA1:** **Dado** una distribución 6×1 de 8 h en 2027 (máximo 46 h), **cuando** se guarda, **entonces** aparece "48 h programadas exceden el máximo semanal de 46 h vigente en 2027" y se pide ajuste o justificación.
- **CA2:** **Dado** un día de 10 h en jornada diurna, **entonces** se advierte el exceso diario del art. 61.

#### RF-TUR-003 · Turnos rotativos por ciclo
`MVP` · Traza: LFT art. 59; NRM-020, NRM-033
- **Historia:** Como supervisor de planta quiero definir ciclos de rotación para que cada operador tenga su turno correcto cada día sin capturarlo a mano.
- **Descripción:** `ShiftRotation`: secuencia de N días con turno o descanso, fecha ancla y desfase por trabajador o cuadrilla (A/B/C/D). Calcula el turno de cualquier fecha. Admite sobrescrituras puntuales por fecha (cambio de turno autorizado).
- **CA1:** **Dado** una rotación de 21 días anclada el 1-ene y la cuadrilla B con desfase de 7, **cuando** se consulta el 8-ene para B, **entonces** devuelve el turno de la posición 15 del ciclo.
- **CA2:** **Dado** una sobrescritura de turno para un día, **entonces** aplica solo ese día y queda auditada.

#### RF-TUR-004 · Horario flexible
`MVP` · Traza: LFT art. 59; NRM-020
- **Historia:** Como RH quiero configurar horarios flexibles con horas núcleo para el personal sin hora fija de entrada.
- **Descripción:** Banda de entrada (p. ej., 07:00–10:00), horas núcleo opcionales y horas objetivo diarias o semanales. Hay retardo solo si entra después del fin de la banda o de las horas núcleo. Faltante de horas = objetivo − trabajadas (informativo o incidencia, según política).
- **CA1:** **Dado** una banda de 07 a 10 con objetivo de 8 h, **cuando** entra a las 09:45 y sale a las 17:50, **entonces** no hay retardo y cumple 8 h 05 min.
- **CA2:** **Dado** una entrada a las 10:20, **entonces** hay retardo de 20 min respecto al fin de la banda (antes de aplicar tolerancia).

#### RF-TUR-005 · Clasificación diurna, nocturna o mixta y duración máxima
`MVP` · Traza: LFT arts. 60 y 61; NRM-019, NRM-020
- **Historia:** Como RH quiero que el sistema clasifique cada horario y cada jornada real como diurna, nocturna o mixta para aplicar la duración máxima correcta.
- **Descripción:** Clasificación según el art. 60 (diurna de 6 a 20 h; nocturna de 20 a 6 h; mixta con menos de 3.5 h nocturnas; con 3.5 h o más, nocturna) en la zona de referencia, para el horario programado y para la jornada real. Máximos diarios de 8, 7 y 7.5 h (art. 61) como parámetros normativos versionados. Alerta al exceder.
- **CA1:** **Dado** un horario de 18:00 a 01:00, **entonces** tiene 5 h nocturnas → nocturna, con máximo de 7 h.
- **CA2:** **Dado** un horario de 15:00 a 22:30 (2.5 h nocturnas), **entonces** es mixta, con máximo de 7.5 h.

#### RF-TUR-006 · Comida y descansos en el horario
`MVP` · Traza: LFT arts. 63 y 64; NRM-003, NRM-022
- **Historia:** Como RH quiero configurar en el horario la comida y los descansos, indicando si computan como tiempo efectivo, para calcular bien las horas.
- **Descripción:** Pausas programadas con duración, ventana horaria, "computable" (art. 64) y "marcaje obligatorio". Si no se marca y no es obligatorio, se descuenta la pausa programada no computable. Aviso si una jornada continua no incluye al menos 30 min de descanso (art. 63).
- **CA1:** **Dado** una pausa computable de 30 min, **entonces** las horas efectivas = tiempo entre entrada y salida.
- **CA2:** **Dado** un horario continuo de 8 h sin pausa, **cuando** se guarda, **entonces** aparece la advertencia del art. 63.

#### RF-TUR-007 · Tolerancias
`MVP` · Traza: LFT art. 58 (tiempo a disposición del patrón); NRM-047; RN-061, RN-071
- **Historia:** Como RH quiero configurar minutos de tolerancia de entrada y salida para que los retardos mínimos no generen incidencias.
- **Descripción:** Tolerancia de entrada, umbral de "retardo mayor", tolerancia de salida anticipada y ventana de marcaje anticipado. **El marcaje conserva siempre la hora exacta**: la tolerancia y el redondeo solo afectan la clasificación de incidencias y los cálculos de 03, nunca el registro. La opción "la entrada anticipada no computa sin autorización" muestra una advertencia legal (art. 58) al activarse.
- **CA1:** **Dado** una tolerancia de 10 min y turno a las 09:00, **cuando** entra a las 09:08, **entonces** no hay retardo; a las 09:11 hay retardo de 11 min.
- **CA2:** **Dado** "la entrada anticipada no computa" y una entrada a las 08:30, **entonces** el marcaje conserva 08:30 y el cómputo empieza a las 09:00, salvo horas extra autorizadas.

#### RF-TUR-008 · Días de descanso semanal
`MVP` · Traza: LFT arts. 69, 70 y 71; NRM-033, NRM-034
- **Historia:** Como RH quiero definir los días de descanso de cada trabajador para detectar trabajo en descanso y respetar el mínimo legal.
- **Descripción:** Se derivan del horario o la rotación y se validan contra el mínimo semanal del catálogo normativo (art. 69). Trabajo en día de descanso → incidencia y marca para RF-HEX-007; trabajo en domingo → marca de prima dominical (art. 71) para la exportación.
- **CA1:** **Dado** una rotación con 7 días seguidos de trabajo, **cuando** se guarda, **entonces** se advierte "no cumple 1 día de descanso por cada 6 trabajados".
- **CA2:** **Dado** un trabajador que marca en su día de descanso, **entonces** se crea la incidencia "trabajo en día de descanso", visible en reportes y en la exportación a nómina.

#### RF-TUR-009 · Calendario de días festivos
`MVP` · Traza: LFT arts. 74 y 75; NRM-035, NRM-036; RF-PLT-008
- **Historia:** Como RH quiero un calendario de festivos precargado y editable por empresa y centro para no programar trabajo ni contar faltas en esos días.
- **Descripción:** Catálogo nacional del art. 74 mantenido por la plataforma, con fechas calculadas por año (lunes conmemorativos, 1-oct cada seis años, jornadas electorales). La empresa agrega días propios (CCT, locales) por razón social o centro. Festivo trabajado → incidencia para exportación (art. 75). Los festivos no descuentan vacaciones.
- **CA1:** **Dado** el año 2027, **cuando** se consulta el calendario nacional, **entonces** incluye 1-ene, 1-feb, 15-mar, 1-may, 16-sep, 15-nov y 25-dic, más las jornadas electorales que publique la plataforma.
- **CA2:** **Dado** un festivo local agregado al centro Mérida, **entonces** solo afecta a los trabajadores adscritos a ese centro.

#### RF-TUR-010 · Asignación de horarios con vigencia
`MVP` · Traza: NRM-018; RF-INT-001
- **Historia:** Como RH quiero asignar horarios o rotaciones a trabajadores, grupos o centros con vigencia para planear cambios sin perder el historial.
- **Descripción:** `ScheduleAssignment` con desde/hasta a nivel trabajador, equipo, grupo o centro (gana el más específico). Asignación masiva por filtro o CSV. Vista de "horario efectivo" por trabajador y fecha. Los cambios retroactivos solo se permiten en periodos no cerrados y recalculan las incidencias.
- **CA1:** **Dado** una asignación masiva de 120 operadores a la rotación B desde el 1-mar, **entonces** todos tienen turno calculado desde esa fecha y la bitácora registra el lote.
- **CA2:** **Dado** un cambio retroactivo en un periodo cerrado, **entonces** se bloquea con mensaje.

#### RF-TUR-011 · Planificador de turnos (roster)
`Fase 2` · Traza: —; RF-TUR-003
- **Historia:** Como supervisor quiero planificar visualmente los turnos de la semana con cobertura mínima para asegurar personal suficiente.
- **Descripción:** Calendario con arrastrar y soltar, cobertura mínima por turno y puesto, detección de conflictos (descanso entre jornadas, máximo semanal), publicación a trabajadores con notificación e intercambio de turnos entre trabajadores con aprobación.
- **CA1:** **Dado** una cobertura mínima de 10 en el turno de noche y 8 asignados, **entonces** el turno se marca en rojo.

#### RF-TUR-012 · Jornada máxima semanal por año
`MVP` · Traza: LFT art. 59 y transitorio segundo de la reforma DOF 1-may-2026; NRM-018, NRM-020, NRM-025; RF-PLT-008
- **Historia:** Como RH quiero que el máximo semanal se aplique según el año (48 h en 2026 → 40 h en 2030) para no reconfigurar todo cada enero.
- **Descripción:** Parámetro normativo versionado por vigencia (48/46/44/42/40) en el catálogo global, con posibilidad de un valor menor por empresa o CCT. 60 días antes de un cambio, el sistema lista horarios y distribuciones que excederán el nuevo máximo.
- **CA1:** **Dado** el 1-nov-2026, **cuando** RH abre el tablero, **entonces** ve "34 horarios exceden 46 h, máximo vigente desde el 1-ene-2027" con enlace a la lista.
- **CA2:** **Dado** una semana real de 47 h en enero de 2027, **entonces** el reporte de cumplimiento (RF-REP-009) la marca como exceso.

#### RF-TUR-013 · Personal sin horario fijo
`MVP` · Traza: LFT art. 132 fr. XXXIV; NRM-002, NRM-058; D19
- **Historia:** Como RH quiero registrar la jornada del personal de confianza o sin horario fijo para cumplir la obligación aunque no se calculen retardos.
- **Descripción:** Asignación "sin horario" (con horas objetivo opcionales): se registran entradas y salidas y se calculan horas, sin retardos ni faltas automáticas; los días de descanso se declaran. `SUPUESTO:` la obligación de registro aplica a todos; existe el parámetro "exento de registro" por grupo, **desactivado** por defecto, para cuando las disposiciones STPS excluyan categorías.
- **CA1:** **Dado** un trabajador sin horario, **cuando** marca a las 10:30, **entonces** no se genera retardo y sí se registra la jornada.
- **CA2:** **Dado** el parámetro "exento" activado para un grupo con una disposición de referencia, **entonces** esos trabajadores no reciben recordatorios y la exportación los muestra como "exentos según disposición X".

---

### 8.5 INC — Incidencias

#### RF-INC-001 · Catálogo de tipos de incidencia
`MVP` · Traza: LFT art. 423 (reglamento interior); NRM-047, NRM-048
- **Historia:** Como RH quiero configurar los tipos de incidencia y sus reglas para reflejar la política y el reglamento interior de la empresa.
- **Descripción:** Tipos de sistema, no eliminables (retardo, salida anticipada, falta, jornada incompleta, trabajo en descanso, festivo trabajado, pausa excedida, horas extra no autorizadas), y tipos propios. Atributos: requiere aprobación, ruta, con o sin goce, afecta puntualidad, adjunto obligatorio, anticipación mínima, código de exportación a nómina, visible para el trabajador. Versionado.
- **CA1:** **Dado** un tipo "Trámite IMSS" con goce, aprobación del jefe y adjunto obligatorio, **cuando** un trabajador lo solicita sin adjunto, **entonces** no puede enviarlo.
- **CA2:** **Dado** un tipo de sistema, **cuando** RH intenta eliminarlo, **entonces** solo puede editar sus atributos configurables.

#### RF-INC-002 · Detección automática de retardos
`MVP` · Traza: LFT art. 423 fr. I; NRM-047; RN-060, RN-061; RF-TUR-007
- **Historia:** Como jefe quiero que los retardos se detecten solos comparando la entrada con el horario para no revisarlos a mano.
- **Descripción:** Al recibir el `ClockIn` (también offline, al sincronizar) se compara con el inicio programado en la zona de referencia más la tolerancia y se crea `LateArrival` con los minutos (la base de cálculo, desde el inicio o desde la tolerancia, la define 03). Considera permisos aprobados, festivos y ausencias parciales. Se recalcula si cambia el horario, se aprueba un permiso o se acepta una corrección. El regreso tardío de una pausa es "pausa excedida", no retardo.
- **CA1:** **Dado** un turno a las 09:00 con tolerancia de 10 min, **cuando** entra a las 09:25, **entonces** se crea un `LateArrival` con los minutos que dicte la regla de 03.
- **CA2:** **Dado** un permiso aprobado para llegar a las 11:00, **cuando** entra a las 10:50, **entonces** no se crea retardo.

#### RF-INC-003 · Aviso de retardo (informativo)
`MVP` · Traza: NRM-047; PRV-029; D26; RF-NOT-003; D-4
- **Historia:** Como trabajador quiero avisarle a mi jefe que llegaré tarde, con mi hora estimada y el motivo, para que se entere a tiempo sin tener que pedir permiso.
- **Descripción:** `LateArrivalNotice` desde la app o la web (offline: se encola), antes o después de la hora de entrada y hasta que marque. Campos: hora estimada de llegada (obligatoria), motivo de catálogo (tráfico, transporte, salud, familiar, otro) y comentario. **No requiere aprobación.** Notifica en tiempo real al jefe directo (y al delegado) con una push **genérica**; el nombre, la hora estimada y el motivo solo se ven dentro de la app tras iniciar sesión (D26, D22). El jefe puede responder "Enterado" o comentar. Si cambia la hora estimada, se notifica la actualización. **No elimina el retardo**: lo etiqueta como "avisado" (efecto en métricas en 03/04). Límite informativo de avisos por periodo configurable.
- **CA1:** **Dado** un turno a las 09:00, **cuando** Lupita envía a las 08:40 "llegaré 09:30, transporte", **entonces** su jefe recibe en ≤ 60 s una push genérica (p. ej., "Tienes un aviso nuevo de tu equipo", sin nombre, hora ni motivo), al abrirla ve en la app el nombre, la hora estimada y el motivo, y el aviso queda `Sent`.
- **CA2:** **Dado** un aviso enviado, **cuando** el jefe pulsa "Enterado", **entonces** el trabajador ve "Enterado por Mariana, 08:42".
- **CA3:** **Dado** que no hay conexión, **cuando** envía el aviso, **entonces** se encola, se envía al reconectar y conserva su hora real de creación.

#### RF-INC-004 · Vinculación del aviso con el marcaje real
`MVP` · Traza: NRM-046; RN-065; RF-INC-003; RF-INC-002
- **Historia:** Como jefe quiero ver el aviso de retardo junto a la hora real de llegada para comparar lo avisado con lo ocurrido.
- **Descripción:** El aviso se liga en automático al primer `ClockIn` de esa jornada y muestra hora estimada, hora real y diferencia. Estados: `Sent → Linked` (llegó) o `NoArrival` (terminó la jornada sin entrada; se sugiere convertirlo en aviso de inasistencia o en justificación). El retardo queda etiquetado "avisado", o "avisado con anticipación" si el aviso se envió antes del inicio del turno.
- **CA1:** **Dado** un aviso para las 09:30 y una entrada a las 09:41, **entonces** el retardo aparece "avisado (estimado 09:30, +11 min)".
- **CA2:** **Dado** un aviso sin entrada al terminar el turno, **entonces** queda `NoArrival` y el día es candidato a falta con el aviso como antecedente.

#### RF-INC-005 · Solicitud de permiso para llegar tarde
`MVP` · Traza: LFT art. 423; NRM-047; sección 5.3; D-4
- **Historia:** Como trabajador quiero pedir con anticipación permiso para llegar tarde un día concreto para que, si mi jefe lo autoriza, no se me cuente retardo.
- **Descripción:** `LateArrivalPermissionRequest` con fecha(s), hora de llegada solicitada, motivo y adjunto opcional. Anticipación mínima configurable (por defecto, antes del inicio del turno; puede exigirse 24 h). Admite series (p. ej., terapia todos los martes por 6 semanas). Sigue la ruta de aprobación.
- **CA1:** **Dado** un turno a las 09:00 del jueves, **cuando** el martes solicita llegar a las 11:00 por una cita médica, **entonces** se crea la solicitud `Pending` y se notifica al jefe.
- **CA2:** **Dado** una anticipación mínima de 24 h, **cuando** lo solicita a las 08:30 del mismo día, **entonces** se le indica que no cumple la anticipación y se le sugiere enviar un aviso de retardo (o enviarla marcada "extemporánea", si la política lo permite).

#### RF-INC-006 · Aprobación o rechazo del permiso con comentario
`MVP` · Traza: —; RF-INC-012; RF-NOT-006
- **Historia:** Como jefe quiero aprobar o rechazar el permiso para llegar tarde con un comentario para que el trabajador sepa a qué atenerse.
- **Descripción:** Se resuelve desde la push, la app, la web o un enlace de correo que exige sesión. El rechazo exige comentario; en la aprobación es opcional. El jefe puede aprobar otra hora (contrapropuesta: autorizar las 10:00 en vez de las 11:00). Si llega la hora solicitada sin resolución, la solicitud pasa a `Expired` (antes se escala, RF-NOT-006).
- **CA1:** **Dado** una solicitud pendiente, **cuando** el jefe intenta rechazar sin comentario, **entonces** no puede enviar el rechazo.
- **CA2:** **Dado** que se aprueba hasta las 10:00, **entonces** el trabajador recibe "Aprobado hasta las 10:00 (solicitaste 11:00)".
- **CA3:** **Dado** una solicitud `Expired`, **cuando** el trabajador llega tarde, **entonces** se genera el retardo y puede justificarlo (RF-INC-010).

#### RF-INC-007 · Efecto del permiso en el cálculo del retardo
`MVP` · Traza: NRM-048; RN-066; RF-INC-002
- **Historia:** Como RH quiero que un permiso aprobado mueva la hora de entrada esperada de ese día para que no se registre retardo ni se descuente indebidamente.
- **Descripción:** Con permiso aprobado, la entrada esperada del día es la hora autorizada (más tolerancia, si la política lo indica). Si llega después, el retardo se calcula contra la hora autorizada. El tiempo **no trabajado** entre el inicio del turno y la hora autorizada (o la entrada real, si llega antes) se clasifica como permiso con o sin goce según el tipo; un minuto trabajado nunca cuenta como permiso (RN-066). Si el permiso se aprueba después de marcar, se recalcula.
- **CA1:** **Dado** un permiso sin goce aprobado hasta las 11:00 y una entrada a las 10:55, **entonces** no hay retardo y se exportan 1 h 55 min (115 min) de "permiso sin goce" (09:00–10:55; los 5 min trabajados antes de las 11:00 no son permiso).
- **CA2:** **Dado** un permiso aprobado después de detectado el retardo, **entonces** el retardo se anula (con historial) y se recalcula el día.

#### RF-INC-008 · Salida anticipada: aviso y permiso
`MVP` · Traza: LFT art. 423; NRM-047, NRM-048; RN-063, RN-067; RF-TUR-007
- **Historia:** Como trabajador quiero avisar o pedir permiso para salir antes de mi hora para que mi salida quede justificada.
- **Descripción:** Según la política, aviso (informativo) o permiso (con aprobación), con la misma mecánica que el retardo. Detección automática de salida anticipada (fin del turno − tolerancia). Si marca la salida antes de tiempo sin permiso, la app ofrece agregar un motivo o solicitar el permiso.
- **CA1:** **Dado** un turno hasta las 18:00 y un permiso aprobado hasta las 16:00, **cuando** sale a las 16:02, **entonces** no hay incidencia y se registran 1 h 58 min (118 min) de permiso (16:02–18:00; los 2 min trabajados no son permiso, RN-067).
- **CA2:** **Dado** que no hay permiso, **cuando** marca su salida a las 17:00, **entonces** la app ofrece "Agregar motivo / solicitar permiso" y se crea un `EarlyDeparture` de 60 min.

#### RF-INC-009 · Permiso por horas
`MVP` · Traza: LFT art. 423; NRM-047; RN-064
- **Historia:** Como trabajador quiero pedir permiso para ausentarme unas horas a mitad de la jornada para atender un asunto y regresar.
- **Descripción:** `HourlyLeaveRequest` con fecha, hora de salida y de regreso, y goce según el tipo, con aprobación. Durante el permiso el trabajador marca salida y entrada (o una pausa de tipo "permiso", según la política); ese tiempo se clasifica como permiso.
- **CA1:** **Dado** un permiso de 12:00 a 14:00 aprobado, **cuando** marca salida a las 12:01 y entrada a las 13:55, **entonces** no hay incidencia y se registran 1 h 54 min de permiso.
- **CA2:** **Dado** un regreso a las 14:30, **entonces** se registran 30 min de regreso tardío como incidencia, según la política.

#### RF-INC-010 · Justificación posterior de un retardo
`MVP` · Traza: NRM-047; RN-068; RF-INC-002; RF-COR-008
- **Historia:** Como trabajador quiero justificar después un retardo que no pude avisar para que mi jefe lo tome en cuenta.
- **Descripción:** Sobre un retardo o una salida anticipada detectados, dentro de una ventana configurable (por defecto 3 días hábiles y antes del cierre del periodo): motivo, comentario y adjunto. El jefe aprueba (el retardo queda "justificado", no se borra) o rechaza con comentario. El efecto en nómina depende del tipo.
- **CA1:** **Dado** un retardo de 40 min el lunes, **cuando** el martes lo justifica con una constancia médica, **entonces** el jefe ve la justificación con el adjunto y, al aprobarla, el retardo queda "justificado".
- **CA2:** **Dado** que la ventana venció o el periodo está cerrado, **entonces** el trabajador ya no puede justificar (RH sí, con motivo).

#### RF-INC-011 · Aviso de inasistencia
`MVP` · Traza: NRM-046; RN-125; RF-AUS-006; RF-AUS-002
- **Historia:** Como trabajador quiero avisar que hoy no podré asistir para que mi jefe lo sepa y la ausencia no quede como falta sin explicación.
- **Descripción:** `AbsenceNotice` con fecha(s), motivo (enfermedad, familiar, otro) y comentario; notifica al jefe; no es una aprobación. Después se convierte en incapacidad (con folio), permiso con o sin goce, vacaciones (si el jefe acepta) o falta, según lo que resuelvan el jefe o RH. Mientras no se resuelve, el día queda "avisado, pendiente de clasificar".
- **CA1:** **Dado** un aviso de inasistencia por enfermedad, **cuando** el trabajador sube después su incapacidad del IMSS, **entonces** el aviso se liga a ella y el día queda como incapacidad.
- **CA2:** **Dado** un aviso sin resolver al cierre, **entonces** RH ve el día en "pendientes de clasificar" antes de cerrar el periodo.

#### RF-INC-012 · Bandeja unificada y ciclo de vida de solicitudes
`MVP` · Traza: —; sección 5.3; RN-200..206
- **Historia:** Como jefe quiero una sola bandeja con todas las solicitudes de mi equipo para resolverlas rápido desde el celular o la web.
- **Descripción:** Una sola bandeja para permisos de llegada tarde y de salida, permisos por horas, justificaciones, excepciones de modalidad, viajes, vacaciones, permisos con o sin goce, horas extra y correcciones solicitadas. Filtros, orden por fecha de efecto y acciones masivas en los tipos que lo admiten (nunca en correcciones). Ciclo común `Pending → Approved | Rejected | Expired`. El solicitante cancela mientras está `Pending`; si ya fue aprobada y no ha empezado, solicita la cancelación. Al aprobar se muestra contexto: saldo, calendario del equipo e incidencias del trabajador en los últimos 90 días.
- **CA1:** **Dado** 5 solicitudes pendientes, **cuando** Mariana abre la bandeja en la app, **entonces** las ve ordenadas por fecha de efecto, con contexto, y aprueba cada una en ≤ 2 toques.
- **CA2:** **Dado** una solicitud pendiente, **cuando** el trabajador la cancela, **entonces** pasa a `Cancelled` y se notifica al aprobador.

#### RF-INC-013 · Reglas de acumulación de retardos
`Fase 2` · Traza: LFT arts. 107 y 423 fr. X; NRM-047, NRM-048; RN-070
- **Historia:** Como RH quiero configurar reglas de acumulación de retardos para aplicar lo que establece el reglamento interior.
- **Descripción:** Contador por periodo, umbral y consecuencia **informativa** (alerta a RH y al jefe, marca para la exportación). El sistema no aplica sanciones ni convierte retardos en faltas sin intervención de RH, y muestra una advertencia de validación legal.
- **CA1:** **Dado** la regla "4 retardos en 30 días → alerta", **cuando** ocurre el cuarto, **entonces** RH y el jefe reciben la alerta con el detalle.

---

### 8.6 VAC — Vacaciones

#### RF-VAC-001 · Política de vacaciones
`MVP` · Traza: LFT arts. 76 y 78; NRM-037, NRM-039; RF-PLT-008
- **Historia:** Como RH quiero configurar la política de vacaciones con la tabla legal y las mejoras de la empresa para calcular bien los saldos.
- **Descripción:** Tabla del art. 76 precargada desde el catálogo normativo (12 días el primer año, +2 por año hasta 20 en el quinto y +2 cada 5 años a partir del sexto). La empresa puede definir tablas superiores por razón social, grupo o CCT; el sistema impide tablas inferiores al mínimo. Atributos: se cuentan días laborables según el horario del trabajador (descansos y festivos no descuentan), bloque continuo mínimo (art. 78; advertir o bloquear), anticipación mínima, máximo de días por solicitud, saldo negativo (adelanto) sí/no, caducidad interna (con advertencia legal).
- **CA1:** **Dado** una política con 10 días el primer año, **cuando** se guarda, **entonces** se rechaza: "inferior al mínimo legal (12 días, art. 76)".
- **CA2:** **Dado** una política superior (15 días el primer año) para un grupo, **entonces** se aplica a los trabajadores de ese grupo.

#### RF-VAC-002 · Antigüedad y derecho anual
`MVP` · Traza: LFT art. 76; NRM-037; RN-100, RN-101
- **Historia:** Como trabajador quiero que mis días de vacaciones se generen solos en cada aniversario según mi antigüedad para no depender de cálculos manuales.
- **Descripción:** `SeniorityDate` (antigüedad reconocida; puede diferir de la fecha de alta en el sistema por sustitución patronal o reconocimiento). En cada aniversario se crea un `VacationEntitlementPeriod` con los días de la tabla vigente. Si cambia la `SeniorityDate`, se recalcula con bitácora.
- **CA1:** **Dado** una antigüedad desde el 15-mar-2022, **cuando** llega el 15-mar-2027 (5 años), **entonces** se genera un periodo de 20 días.
- **CA2:** **Dado** que la antigüedad se corrige de 2023 a 2021, **entonces** se recalculan los periodos futuros y RH ve la diferencia de los periodos pasados para ajustarla.

#### RF-VAC-003 · Periodos, saldo y proyección
`MVP` · Traza: LFT art. 81; NRM-040; RN-105
- **Historia:** Como trabajador quiero ver mi saldo por periodo, lo programado y lo que está por vencer para planear mis días.
- **Descripción:** Saldo por periodo: generados, tomados, programados (aprobados futuros), pendientes de aprobación, ajustes, vencidos y disponibles. Se consume primero el periodo más antiguo. Proyección de los días del próximo aniversario. Visible en la app y en la web.
- **CA1:** **Dado** el periodo 2025 con 2 días disponibles y el 2026 con 14, **cuando** solicita 5 días, **entonces** se toman 2 de 2025 y 3 de 2026.
- **CA2:** **Dado** que consulta la app, **entonces** ve disponibles, programados, pendientes y la fecha del próximo aniversario con los días que generará.

#### RF-VAC-004 · Saldos iniciales y ajustes
`MVP` · Traza: —; P-1; RF-ADM-007
- **Historia:** Como RH quiero cargar los saldos al implementar el sistema y hacer ajustes justificados para que los saldos reflejen la realidad.
- **Descripción:** Importación CSV de saldos por trabajador y periodo; ajustes manuales con motivo obligatorio y adjunto opcional, visibles para el trabajador. Los movimientos no se editan: se crean ajustes compensatorios.
- **CA1:** **Dado** un CSV con 85 saldos, **cuando** se importa, **entonces** se valida cada fila (trabajador existente, periodo válido, días ≥ 0) y se reporta el resultado por fila.
- **CA2:** **Dado** un ajuste de +2 días, **entonces** el trabajador ve el movimiento con motivo y autor.

#### RF-VAC-005 · Solicitud de vacaciones
`MVP` · Traza: LFT arts. 76, 78 y 81; NRM-038, NRM-039; RN-104, RN-106
- **Historia:** Como trabajador quiero solicitar vacaciones desde la app eligiendo fechas para que mi jefe las apruebe y queden programadas.
- **Descripción:** Calendario con descansos, festivos y saldo; selección de rango o días sueltos; cálculo de días laborables a descontar; comentario; traslapes del equipo sin datos sensibles ("2 personas de tu equipo ausentes"). Valida saldo (o adelanto, si se permite), anticipación, bloque continuo (advertencia) y traslape con otras ausencias propias.
- **CA1:** **Dado** un saldo de 10 y una solicitud de lunes a viernes con festivo el miércoles, **entonces** se descuentan 4 días.
- **CA2:** **Dado** un saldo insuficiente sin adelanto permitido, **entonces** no puede enviar y ve su saldo disponible.

#### RF-VAC-006 · Aprobación de vacaciones
`MVP` · Traza: NRM-039; sección 5.3; RF-VAC-007
- **Historia:** Como jefe quiero aprobar o rechazar vacaciones viendo el calendario del equipo para no dejar el área sin cobertura.
- **Descripción:** Ruta de aprobación con vista de traslapes y cobertura; el rechazo exige comentario; el jefe puede contraproponer fechas, que el trabajador acepta o rechaza. Al aprobar: se reserva saldo, se crean las ausencias por día y se cancelan recordatorios y detección de faltas.
- **CA1:** **Dado** una aprobación, **entonces** los días pasan de "pendiente" a "programado" en el saldo y se actualiza el calendario del equipo.
- **CA2:** **Dado** una contrapropuesta del jefe, **cuando** el trabajador la acepta, **entonces** queda aprobada con las nuevas fechas; si la rechaza, la solicitud se cierra como `Rejected`.

#### RF-VAC-007 · Calendario de equipo y traslapes
`MVP` · Traza: PRV-028; RN-107
- **Historia:** Como jefa quiero un calendario de mi equipo con vacaciones y ausencias para planear la cobertura y detectar traslapes.
- **Descripción:** Vista semanal o mensual por equipo, departamento o centro con vacaciones, permisos, incapacidades (el jefe ve "Ausente" sin detalle médico), viajes y modalidad del día. Regla de traslape configurable (máximo N personas o X % del equipo a la vez) con advertencia o bloqueo al solicitar. Exportable a PDF.
- **CA1:** **Dado** un máximo de 2 ausentes simultáneos, **cuando** un tercero solicita las mismas fechas, **entonces** ve "se alcanzaría el límite de ausencias del equipo" y, según la política, envía con advertencia o no puede enviar.
- **CA2:** **Dado** una incapacidad, **entonces** el jefe ve "Ausente" sin tipo ni folio y RH ve el detalle.

#### RF-VAC-008 · Cancelación y modificación
`MVP` · Traza: —; P-1; RN-108
- **Historia:** Como trabajador quiero cancelar o cambiar unas vacaciones aprobadas para ajustar mis planes.
- **Descripción:** Antes de que empiecen, el trabajador solicita la cancelación (automática si faltan más de N días; si no, con aprobación del jefe). Durante las vacaciones, un regreso anticipado lo pide el trabajador, o la empresa con aceptación del trabajador; los días no disfrutados vuelven al saldo. Si la empresa cancela vacaciones aprobadas, debe dar motivo y obtener la aceptación del trabajador. Todo con historial.
- **CA1:** **Dado** vacaciones aprobadas del 10 al 14 y una cancelación el día 1, **entonces** el saldo se reintegra y se notifica al jefe.
- **CA2:** **Dado** un regreso anticipado registrado el día 12, **entonces** se reintegran los días 12 a 14 y el marcaje del 12 no lleva la señal `PunchDuringAbsence`.

#### RF-VAC-009 · Vacaciones proporcionales
`MVP` · Traza: LFT art. 79; NRM-042; RN-109; RF-ADM-015
- **Historia:** Como RH quiero calcular las vacaciones proporcionales de un trabajador que causa baja para incluirlas en su finiquito.
- **Descripción:** Al registrar la baja se calculan los días proporcionales del periodo en curso más el saldo pendiente de periodos anteriores, según 03, y se exportan para el finiquito (sin montos). Opción de política: permitir disfrutar días proporcionales antes del aniversario (adelanto).
- **CA1:** **Dado** una baja a la mitad del año de servicio con derecho a 14 días, **entonces** el sistema reporta los días proporcionales calculados por la regla de 03 más el saldo pendiente.
- **CA2:** **Dado** saldo negativo por adelanto al momento de la baja, **entonces** el reporte muestra el saldo negativo para que RH decida.

#### RF-VAC-010 · Constancia anual de vacaciones
`MVP` · Traza: LFT art. 81; NRM-041; RN-110
- **Historia:** Como RH quiero generar la constancia anual de vacaciones de cada trabajador para cumplir con el art. 81.
- **Descripción:** `VacationStatement` en PDF con antigüedad, periodo que le corresponde y fechas de disfrute (programadas o tomadas). Generación individual o masiva en el aniversario, con entrega electrónica y acuse en la app. Plantilla configurable.
- **CA1:** **Dado** 120 aniversarios en marzo, **cuando** RH genera las constancias en lote, **entonces** se crean 120, se notifican y se registra el acuse de cada una.
- **CA2:** **Dado** un trabajador sin fechas programadas, **entonces** la constancia indica el periodo y el plazo para disfrutarlo (seis meses, art. 81).

#### RF-VAC-011 · Vencimientos y alertas
`MVP` · Traza: LFT arts. 81 y 516; NRM-040; RN-102, RN-103
- **Historia:** Como RH quiero alertas de vacaciones sin programar o por vencer para que se disfruten dentro del plazo legal.
- **Descripción:** Alertas: periodo sin programar a X días de cumplir seis meses (art. 81); saldo acumulado > N días; prescripción configurable (art. 516). El sistema **no elimina días en automático**: marca "vencido" solo si la política lo define, con advertencia legal y acción explícita de RH.
- **CA1:** **Dado** un periodo generado hace 5 meses y sin programar, **entonces** el trabajador y su jefe reciben una alerta.
- **CA2:** **Dado** un periodo con más de 18 meses, **entonces** aparece en el reporte "por prescribir / prescritos" sin descontarse solo.

#### RF-VAC-012 · Vacaciones colectivas
`MVP` · Traza: NRM-038; RN-111; RF-VAC-005
- **Historia:** Como RH quiero programar vacaciones colectivas (p. ej., cierre de fin de año) para descontarlas a todo un centro o grupo de una vez.
- **Descripción:** RH define fechas y alcance; se crea una solicitud aprobada por trabajador, se valida el saldo (con adelanto si se permite), se notifica y se pide acuse. Se excluye a quien esté en incapacidad o licencia.
- **CA1:** **Dado** un cierre del 24-dic al 1-ene en el centro Planta, **entonces** se crean las vacaciones de cada operador con saldo, y quienes no tienen saldo quedan en una lista de excepciones para que RH decida.

---

### 8.7 AUS — Ausencias

#### RF-AUS-001 · Catálogo de tipos de ausencia
`MVP` · Traza: LFT arts. 42, 132 fr. IX y X, 170; NRM-043; RN-120
- **Historia:** Como RH quiero configurar los tipos de ausencia y sus reglas para clasificar bien cada día no trabajado.
- **Descripción:** Tipos de sistema (incapacidad por ramo, licencias legales, falta injustificada y justificada, vacaciones) y propios (defunción, matrimonio, etc., según el CCT). Atributos: con o sin goce, unidad (días u horas), documento obligatorio, folio obligatorio, máximo de días, aprobador, lo que ve el jefe (detalle o "Ausente"), código de nómina, efecto para RN (p. ej., si cuenta para el descanso semanal).
- **CA1:** **Dado** un tipo "Defunción familiar, 3 días con goce" del CCT, **cuando** se solicitan 5 días, **entonces** se advierte que excede el máximo.
- **CA2:** **Dado** un tipo configurado para mostrarse como "Ausente" a los jefes, **entonces** el jefe no ve el tipo.

#### RF-AUS-002 · Incapacidades
`MVP` · Traza: LFT art. 42 fr. II; Ley del Seguro Social; NRM-044; PRV-028; RN-122
- **Historia:** Como RH quiero registrar las incapacidades del IMSS con folio y documento para justificar la ausencia y exportarla a nómina.
- **Descripción:** `MedicalLeave`: ramo (enfermedad general, riesgo de trabajo, maternidad), tipo (inicial, subsecuente, recaída), folio (formato validable), inicio, días autorizados, adjunto y notas. La captura RH, o el trabajador desde la app con foto del certificado (queda pendiente de validación de RH). Las subsecuentes se ligan a la inicial. Los días son naturales (incluyen descansos). Datos de salud: acceso solo para RH.
- **CA1:** **Dado** que un trabajador sube la foto de una incapacidad inicial de 7 días, **entonces** se crea pendiente de validación; cuando RH la valida, los 7 días quedan como incapacidad y se cancelan recordatorios y detección de faltas.
- **CA2:** **Dado** un folio ya registrado en el tenant, **entonces** se rechaza con aviso de duplicado.

#### RF-AUS-003 · Permiso con goce de sueldo
`MVP` · Traza: LFT art. 132 fr. IX y X; CCT; NRM-043
- **Historia:** Como trabajador quiero solicitar un permiso con goce según las prestaciones de mi empresa para ausentarme con justificación.
- **Descripción:** `LeaveRequest` con `IsPaid = true`, tipo, fechas u horas, motivo y adjunto si se exige; ruta por defecto jefe + RH. Valida máximos y bolsas de permisos (p. ej., 3 días personales al año).
- **CA1:** **Dado** una bolsa de 3 días personales al año ya consumida, **entonces** no puede solicitar más de ese tipo.
- **CA2:** **Dado** que lo aprueban los dos niveles, **entonces** se crean las ausencias con goce, exportables.

#### RF-AUS-004 · Permiso sin goce de sueldo
`MVP` · Traza: LFT arts. 82 y 423; NRM-043, NRM-048
- **Historia:** Como trabajador quiero solicitar un permiso sin goce para ausentarme con autorización aunque no se me pague.
- **Descripción:** Igual que RF-AUS-003 con `IsPaid = false`; el trabajador debe confirmar que entiende que no se pagará. Se exporta como ausencia sin goce (el efecto en nómina e IMSS lo calcula la nómina).
- **CA1:** **Dado** un permiso sin goce de 2 días aprobado, **entonces** la exportación de nómina incluye 2 días "permiso sin goce" con su código.
- **CA2:** **Dado** una solicitud, **entonces** el trabajador confirma "no se pagarán estos días" antes de enviarla.

#### RF-AUS-005 · Licencias legales
`MVP` · Traza: LFT arts. 132 fr. XXVII Bis y 170 (maternidad, adopción, lactancia); LSS art. 140 Bis; NRM-043, NRM-045; RN-123
- **Historia:** Como RH quiero registrar las licencias de maternidad, paternidad, adopción, lactancia y cuidados con sus reglas legales para cumplir y no contar faltas.
- **Descripción:** `StatutoryLeave` con tipos precargados del catálogo normativo: maternidad (seis semanas antes y seis después del parto, con transferencia de semanas prenatales a posnatales), paternidad (5 días laborables con goce), adopción, lactancia (dos reposos de 30 min o reducción de 1 h, durante el plazo legal: ajusta la jornada esperada, no es un día completo) y licencia para padres de hijos con cáncer (LSS). Duraciones como parámetros normativos (01).
- **CA1:** **Dado** una licencia de paternidad desde un jueves con horario de L a V, **entonces** cubre jueves, viernes, lunes, martes y miércoles (5 días laborables).
- **CA2:** **Dado** lactancia con reducción de 1 h, **entonces** la jornada esperada se reduce 1 h durante la vigencia y no se generan salidas anticipadas por esa hora.

#### RF-AUS-006 · Determinación de faltas
`MVP` · Traza: LFT arts. 47 fr. X y 784 fr. III; NRM-007, NRM-046; RN-124; P-2
- **Historia:** Como RH quiero que el sistema detecte los días programados sin asistencia ni causa para clasificarlos como faltas tras revisarlos.
- **Descripción:** A una hora configurable tras el fin del turno (por defecto +6 h, en la zona de referencia), un día programado sin marcajes, ausencia, permiso ni aviso genera `UnjustifiedAbsence` **preliminar** y se notifica al trabajador (para justificarla) y al jefe. Pasa a **confirmada** al cerrar el periodo o por acción de RH. Si llegan marcajes tardíos (offline), la falta se anula sola.
- **CA1:** **Dado** un turno el martes sin marcajes ni avisos, **entonces** el miércoles a las 06:00 existe una falta preliminar y se enviaron las notificaciones.
- **CA2:** **Dado** que el jueves se sincronizan marcajes offline del martes, **entonces** la falta preliminar se anula con historial.

#### RF-AUS-007 · Justificación de faltas
`MVP` · Traza: NRM-046; RN-068; RF-AUS-006
- **Historia:** Como trabajador quiero justificar una falta con motivo y documento para que se reclasifique.
- **Descripción:** Sobre una falta preliminar o confirmada, dentro de la ventana: motivo y adjunto. El jefe o RH la aprueba, reclasificándola (justificada sin goce, permiso con goce, incapacidad, etc.), o la rechaza con comentario.
- **CA1:** **Dado** una justificación aprobada como "permiso sin goce", **entonces** el día cambia de tipo y la exportación lo refleja.
- **CA2:** **Dado** un rechazo, **entonces** el trabajador ve el comentario y la falta queda confirmada.

#### RF-AUS-008 · Adjuntos y documentos
`MVP` · Traza: PRV-028; SEC-034, SEC-043
- **Historia:** Como trabajador quiero adjuntar documentos (incapacidades, constancias) desde el celular para respaldar mis solicitudes.
- **Descripción:** PDF, JPG, PNG y HEIC (convertido); máximo 10 MB por archivo y 5 por solicitud; cámara con recorte; análisis antivirus; almacenamiento cifrado; acceso según el tipo (los documentos médicos solo los ve RH). Los adjuntos son inmutables: se pueden agregar, no reemplazar.
- **CA1:** **Dado** un archivo de 15 MB, **entonces** se rechaza con un mensaje de tamaño.
- **CA2:** **Dado** un adjunto médico, **cuando** el jefe abre la solicitud, **entonces** ve "documento adjunto (visible para RH)" y no puede abrirlo.

#### RF-AUS-009 · Efecto de las ausencias en el registro de jornada
`MVP` · Traza: NRM-044; RN-128; P-4; RF-MAR-011
- **Historia:** Como RH quiero que los días con ausencia aprobada no esperen marcajes y que un marcaje durante una ausencia se señale para revisar la inconsistencia.
- **Descripción:** En días cubiertos por ausencia, vacaciones o licencia no hay recordatorios, faltas ni retardos. Si aun así hay un marcaje, se registra (P-4) con la señal `PunchDuringAbsence` y se alerta a RH (posible regreso anticipado o trabajo durante una incapacidad).
- **CA1:** **Dado** una incapacidad vigente, **cuando** el trabajador marca entrada, **entonces** el marcaje se registra con la señal y RH recibe una alerta.
- **CA2:** **Dado** un permiso por horas, **entonces** solo esas horas se excluyen de la jornada esperada.

#### RF-AUS-010 · Alerta de faltas acumuladas
`MVP` · Traza: LFT art. 47 fr. X; NRM-046; RN-126
- **Historia:** Como RH quiero una alerta cuando un trabajador acumula faltas injustificadas en un periodo para atender el caso a tiempo.
- **Descripción:** Alerta configurable (por defecto, más de 3 faltas injustificadas confirmadas en 30 días, como referencia del art. 47 fr. X). Es informativa: el sistema no ejecuta medidas disciplinarias.
- **CA1:** **Dado** 4 faltas injustificadas en 30 días, **entonces** RH y el jefe reciben una alerta con las fechas.

---

### 8.8 HEX — Horas extra

#### RF-HEX-001 · Autorización previa de horas extra
`MVP` · Traza: LFT arts. 66 y 68; NRM-026, NRM-030; RN-086
- **Historia:** Como jefe quiero autorizar horas extra antes de que se trabajen para controlar el costo y cumplir los límites legales.
- **Descripción:** Dos vías: el jefe asigna horas extra a uno o varios trabajadores (fecha, horario, motivo) y ellos reciben aviso (con aceptación opcional, según la política); o el trabajador solicita y el jefe aprueba. Al autorizar se valida contra los límites (RF-HEX-004); si se excede, se advierte o bloquea y se pide segundo nivel.
- **CA1:** **Dado** que el jefe asigna 2 h extra el jueves de 18 a 20 a 5 operadores, **entonces** cada uno recibe la notificación y su salida esperada del jueves pasa a las 20:00.
- **CA2:** **Dado** una autorización que haría exceder el límite semanal, **entonces** se advierte con el detalle y se requiere justificación y aprobación de segundo nivel (o se bloquea, según la política).

#### RF-HEX-002 · Detección de horas extra no autorizadas
`MVP` · Traza: LFT art. 784 fr. VIII; NRM-026; RN-087; P-3
- **Historia:** Como RH quiero detectar el tiempo trabajado fuera del horario sin autorización para decidir a tiempo y no enterarme hasta la nómina.
- **Descripción:** Al cerrar una jornada, el tiempo que excede lo programado (más un umbral configurable, p. ej., 15 min) sin autorización crea un `Overtime` en estado `Unauthorized`. **El tiempo sigue registrado.** Se notifica al jefe para que lo ratifique. Incluye el tiempo previo a la entrada si la política lo computa.
- **CA1:** **Dado** un turno hasta las 18:00, una salida a las 19:20 sin autorización y un umbral de 15 min, **entonces** se crea un `Overtime Unauthorized` de 80 min y se notifica al jefe.
- **CA2:** **Dado** una salida a las 18:10, **entonces** no se crea (está bajo el umbral), pero el tiempo se conserva en la jornada.

#### RF-HEX-003 · Ratificación posterior
`MVP` · Traza: NRM-026; RN-086; P-3; RF-INT-001
- **Historia:** Como jefe quiero ratificar o no las horas extra detectadas sin autorización para que nómina sepa cuáles pagar.
- **Descripción:** Acciones: ratificar total o parcialmente (minutos ratificados con motivo; el resto queda "no ratificado" pero registrado) o rechazar con comentario. El trabajador ve el resultado y puede comentar. Plazo: hasta el cierre del periodo; después, solo RH. El sistema advierte que el tiempo trabajado no ratificado sigue en el registro.
- **CA1:** **Dado** 80 min no autorizados, **cuando** el jefe ratifica 60 con motivo, **entonces** quedan 60 min autorizados y 20 "no ratificados", visibles en reportes y exportación con su marca.
- **CA2:** **Dado** un rechazo, **entonces** el trabajador recibe la notificación con el comentario.

#### RF-HEX-004 · Límites legales configurables
`MVP` · Traza: LFT arts. 66, 68 y 178; reforma DOF 1-may-2026; NRM-023, NRM-028, NRM-029, NRM-030; RN-085; RF-PLT-008
- **Historia:** Como RH quiero que los límites legales de horas extra estén configurados por vigencia para que el sistema los aplique sin programar cambios.
- **Descripción:** Parámetros normativos versionados: máximo de horas extra por día (4 h), máximo de días por semana con horas extra (4), tope semanal de horas dobles (9 h en 2026–2027 → 12 h en 2030), tope semanal de triples (4 h) y tope de 12 h diarias de ordinaria + extra. Los valores vienen de 01: la reforma de 2026 modificó el régimen y aquí no se fijan. La empresa puede definir límites internos más estrictos.
- **CA1:** **Dado** el límite diario legal de 4 h (art. 66, vigente desde el 1-may-2026), **cuando** se intenta autorizar 5 h para un día, **entonces** se advierte el exceso del límite legal (y del tope de 12 h diarias si aplica).
- **CA2:** **Dado** un cambio de parámetro con vigencia desde el 1-ene-2027, **entonces** las semanas desde esa fecha usan el valor nuevo y las anteriores el previo.

#### RF-HEX-005 · Alertas preventivas de límites
`MVP` · Traza: NRM-023, NRM-029; RN-088; RF-REP-001; RF-NOT-003
- **Historia:** Como jefe quiero alertas cuando alguien se acerca al límite de horas extra o de jornada para decidir antes de incumplir.
- **Descripción:** Alertas al jefe y a RH al llegar al 80 % del límite semanal de horas extra, cuando una jornada en curso superará la máxima diaria en menos de 30 min, y cuando la semana proyectada excede el máximo semanal. Se muestran en el tablero y por notificación.
- **CA1:** **Dado** un límite semanal de 9 h y 7.5 h acumuladas el jueves, **entonces** el jefe recibe "Juan lleva 7.5 h extra esta semana (83 %)".
- **CA2:** **Dado** una jornada nocturna que superará las 7 h en 30 min, **entonces** el supervisor recibe una alerta.

#### RF-HEX-006 · Clasificación para la exportación
`MVP` · Traza: LFT arts. 65, 66, 67 y 68; NRM-027, NRM-028, NRM-031, NRM-032; RN-083, RN-084, RN-089, RN-090; RF-INT-002
- **Historia:** Como responsable de nómina quiero las horas extra clasificadas como dobles o triples por trabajador y periodo para pagarlas bien.
- **Descripción:** Clasificación según 03 con los parámetros vigentes; desglose por día y semana, separando autorizadas y no ratificadas; sin montos (la nómina calcula). Se incluye en el layout de nómina. La **prolongación por siniestro o riesgo inminente** (arts. 65 y 67) se registra como tipo de tiempo propio, con motivo obligatorio: no consume los topes de horas extra y se exporta separada (RN-089).
- **CA2:** **Dado** una prolongación de 2 h clasificada como siniestro con motivo capturado, **entonces** no cuenta para el tope semanal de extras y aparece en la exportación con su tipo.
- **CA1:** **Dado** una semana con 11 h extra autorizadas y un umbral de dobles configurado en 9 h, **entonces** se exportan 9 h dobles y 2 h triples.

#### RF-HEX-007 · Trabajo en día de descanso, festivo y domingo
`MVP` · Traza: LFT arts. 71, 73 y 75; NRM-033, NRM-034, NRM-036; RN-049
- **Historia:** Como RH quiero identificar las horas trabajadas en descanso, festivo o domingo para que nómina aplique los pagos que correspondan.
- **Descripción:** Marcas por jornada: trabajo en descanso (art. 73), en festivo (art. 75) y en domingo (prima dominical, art. 71), separadas de las horas extra; autorización previa opcional con el mismo flujo de RF-HEX-001.
- **CA1:** **Dado** el festivo del 16-sep trabajado 8 h, **entonces** la exportación incluye "festivo trabajado: 8 h" ese día.
- **CA2:** **Dado** un domingo laborable programado, **entonces** se marca la prima dominical sin tratarlo como descanso trabajado.

#### RF-HEX-008 · Restricción para menores de edad
`MVP` · Traza: LFT arts. 5 fr. IV, 177 y 178; NRM-024, NRM-030; PRV-012; D36; RN-051
- **Historia:** Como RH quiero que el sistema impida autorizar horas extra a menores de 18 años y alerte si las trabajan para cumplir la prohibición legal.
- **Descripción:** Con las fechas en que la persona cumple 16 y 18 años (no se guarda la fecha de nacimiento; D36) el sistema deriva el indicador "menor de edad" para cada fecha y bloquea las autorizaciones de horas extra y de trabajo en domingos y festivos. Si se detecta tiempo excedente, se alerta a RH de inmediato (el marcaje no se bloquea, P-4). La jornada máxima reducida para menores de 16 (art. 177) es un parámetro.
- **CA1:** **Dado** un trabajador de 17 años, **cuando** el jefe intenta asignarle horas extra, **entonces** se bloquea con referencia al art. 178.
- **CA2:** **Dado** que el menor sale 1 h después de su turno, **entonces** RH recibe una alerta inmediata.

---

### 8.9 COR — Correcciones y aceptación del trabajador

#### RF-COR-001 · Corrección sin borrar el original
`MVP` · Traza: LFT arts. 132 fr. XXXIV y 804; NRM-009, NRM-010; PRV-019; P-1; RF-MAR-017
- **Historia:** Como director de RH quiero que toda corrección conserve el registro original para demostrar ante la autoridad qué se registró y qué se cambió.
- **Descripción:** `PunchCorrection` de tipo agregar marcaje faltante, cambiar hora, cambiar tipo, invalidar marcaje o reasignar fecha de jornada. Nunca modifica el `Punch`: guarda valor propuesto, motivo (catálogo + texto), evidencia, autor y estado. El **valor vigente** se deriva del original más las correcciones `Accepted` o `EmployerResolved`. Los marcajes agregados por corrección llevan canal `Correction` y nunca se confunden con los originales.
- **CA1:** **Dado** una corrección aceptada de 18:00 a 19:00, **entonces** la base conserva el marcaje original de las 18:00 y el reporte muestra "19:00 (corregido; original 18:00)".
- **CA2:** **Dado** una exportación para la autoridad, **entonces** incluye original, corrección, autor, aceptación y fechas.

#### RF-COR-002 · Corrección propuesta por RH o el jefe
`MVP` · Traza: LFT art. 132 fr. XXXIV; NRM-010; D26; RF-VER-014
- **Historia:** Como jefe o RH quiero proponer la corrección de un marcaje con motivo para arreglar errores con el acuerdo del trabajador.
- **Descripción:** Desde la jornada del trabajador o la bandeja de revisión, con motivo obligatorio y evidencia opcional. Queda `PendingEmployee` y se notifica al trabajador con un plazo (por defecto 5 días naturales). Pueden proponer el jefe sobre su equipo (si la política lo permite) y RH en su alcance. El valor vigente no cambia hasta la aceptación (salvo RF-COR-005).
- **CA1:** **Dado** que RH propone agregar la salida de las 18:00 a una jornada incompleta, **entonces** el trabajador recibe una notificación genérica ("Tienes una corrección por revisar", D26) y, dentro de la app, ve "RH propone registrar tu salida del 12-nov a las 18:00. ¿Estás de acuerdo?".
- **CA2:** **Dado** un jefe sin permiso de corrección, **entonces** no ve la acción.

#### RF-COR-003 · Aceptación o rechazo por el trabajador
`MVP` · Traza: LFT art. 132 fr. XXXIV (registro acordado); NRM-010; PRV-019; SEC-006
- **Historia:** Como trabajador quiero aceptar o rechazar las correcciones que la empresa hace a mi registro para que nada cambie sin mi conocimiento.
- **Descripción:** En app o web se muestra original vs. propuesto, motivo y autor. El trabajador acepta o rechaza; el rechazo exige comentario y puede incluir otro valor (que llega a RH como contrapropuesta). Evidencia: usuario autenticado, hora confiable, dispositivo, IP y hash del contenido aceptado. Reautenticación (PIN o biometría del dispositivo) configurable.
- **CA1:** **Dado** una corrección pendiente, **cuando** el trabajador la acepta, **entonces** queda `Accepted` con la evidencia y cambia el valor vigente.
- **CA2:** **Dado** un rechazo con el comentario "salí a las 19:30", **entonces** queda `Rejected`, RH recibe la contrapropuesta y el valor vigente no cambia.

#### RF-COR-004 · Corrección solicitada por el trabajador
`MVP` · Traza: NRM-007, NRM-010; RN-161; RF-MAR-010; sección 5.3
- **Historia:** Como trabajador quiero solicitar la corrección de un marcaje olvidado o equivocado para que mi registro sea correcto.
- **Descripción:** Desde el día en su historial o desde la notificación de faltante: tipo, hora propuesta, motivo y evidencia opcional. Sigue la ruta de aprobación (jefe o RH). Al aprobarse **sin cambios** se considera acordada (solicitud del trabajador + aprobación). Si el aprobador cambia el valor, vuelve al trabajador para su aceptación (RF-COR-003).
- **CA1:** **Dado** que olvidó marcar su salida, **cuando** solicita 18:05 y el jefe aprueba, **entonces** el valor vigente es 18:05 en estado `Accepted` (origen: trabajador).
- **CA2:** **Dado** que el jefe aprueba 18:00 en lugar de 18:05, **entonces** se envía al trabajador como contrapropuesta para que la acepte.

#### RF-COR-005 · Correcciones en disputa o sin respuesta
`MVP` · Traza: LFT arts. 132 fr. XXXIV y 784; NRM-010; D14; RN-163, RN-164
- **Historia:** Como RH quiero un procedimiento para las correcciones rechazadas o sin respuesta para cerrar periodos sin perder el rastro del desacuerdo.
- **Descripción:** Sin respuesta: recordatorios 3 días y 1 día antes del vencimiento y, al vencer, estado `NoResponse`. **No hay aceptación tácita** (D14). Ante `Rejected` o `NoResponse`, RH puede retirar la corrección (`Withdrawn`), hacer una nueva propuesta o **resolver por el empleador** (`EmployerResolved`) con justificación y evidencia obligatorias: el valor vigente cambia, pero queda marcado **"en disputa / no aceptado por el trabajador"** en reportes y en las exportaciones de nómina y para la autoridad. Se notifica al trabajador.
- **CA1:** **Dado** una corrección rechazada, **cuando** RH la resuelve por el empleador, **entonces** cambia el valor vigente, la jornada muestra la marca de disputa y el trabajador recibe la justificación.
- **CA2:** **Dado** una exportación para la autoridad, **entonces** las correcciones `EmployerResolved` aparecen en una sección "correcciones no aceptadas".

#### RF-COR-006 · Correcciones masivas
`MVP` · Traza: NRM-010; RN-167; RF-COR-002
- **Historia:** Como RH quiero proponer correcciones a muchos trabajadores a la vez cuando hubo una falla general (p. ej., un kiosco descompuesto) para no capturarlas una por una.
- **Descripción:** Selección por centro, grupo y fecha; la misma corrección o una plantilla (p. ej., "agregar entrada a la hora del turno, motivo: falla del kiosco de 07:00 a 07:40"). Se crea una corrección individual por trabajador y cada una requiere su aceptación. Seguimiento del lote (% aceptadas).
- **CA1:** **Dado** un lote para 60 trabajadores, **entonces** se crean 60 correcciones individuales y RH ve el avance del lote.

#### RF-COR-007 · Historial de versiones de la jornada
`MVP` · Traza: NRM-011; SEC-045; P-7
- **Historia:** Como auditora quiero ver el historial completo de cada jornada para entender qué se registró, quién lo cambió y con qué acuerdo.
- **Descripción:** Línea de tiempo por jornada: marcajes originales con evidencias, cambios de estado de revisión, correcciones (propuesta, respuesta, resolución), incidencias, aprobaciones y recálculos. Inmutable y exportable.
- **CA1:** **Dado** una jornada con una revisión y 2 correcciones, **entonces** la línea de tiempo muestra todos los eventos en orden, con actor y hora.

#### RF-COR-008 · Ventana de corrección y periodos cerrados
`MVP` · Traza: NRM-010; RN-166, RN-224; RF-INT-001
- **Historia:** Como responsable de nómina quiero que las correcciones sobre periodos cerrados no alteren lo pagado y aparezcan como ajustes del siguiente periodo.
- **Descripción:** Ventana configurable para que el trabajador solicite correcciones (p. ej., 30 días). Sobre periodos cerrados se permiten correcciones (el registro debe ser correcto), solo con rol RH; se marcan como "ajuste extemporáneo" y aparecen como diferencias en la siguiente exportación de nómina.
- **CA1:** **Dado** la primera quincena cerrada, **cuando** se acepta una corrección del día 10, **entonces** la siguiente exportación incluye la diferencia con referencia al día 10.
- **CA2:** **Dado** un trabajador fuera de la ventana, **entonces** no puede solicitar la corrección y se le indica acudir a RH.

#### RF-COR-009 · Resumen semanal y conformidad del trabajador
`MVP` · Traza: LFT art. 132 fr. XXXIV (registro acordado); NRM-016; D14, D21, D29, D37; RN-169, RN-188; D-1
- **Historia:** Como RH quiero que cada trabajador confirme u objete cada semana el resumen de su registro para reforzar el valor probatorio.
- **Descripción:** **Activado por defecto** (configurable por empresa, D21). Periodicidad **semanal**, independiente del periodo de nómina. El `Timesheet` de la semana se genera dentro de las **24 h posteriores al cierre de la semana laboral** (para recibir sincronizaciones tardías) y se entrega en la ventana laboral del trabajador (RN-150). Contiene, por día, marcajes con valor vigente, correcciones y su estado, horas efectivas, extra clasificada (provisional), ausencias e incidencias, más el hash del contenido. El trabajador tiene **5 días naturales** desde la entrega para elegir "Estoy de acuerdo" u "Objetar" (indicando días y motivo); los plazos que venzan en su desconexión se extienden (RN-150). Una objeción crea **un solo caso para RH** (`TimesheetObjectionCase`) con todos los días objetados (D29); RH lo resuelve mediante correcciones que el trabajador acepta o rechaza (D14, RF-COR-002/003). Misma evidencia que RF-COR-003. No bloquea la nómina. Sin respuesta al vencer el plazo → `NoResponse` (**no hay aceptación tácita**, D14). Cualquier cambio posterior en la semana genera una versión nueva del resumen; la respuesta anterior queda como evidencia de la versión respondida. El estado se ve en reportes (% confirmados, objetados y sin respuesta) y en las exportaciones. No se genera para trabajadores exentos ni para semanas sin relación laboral vigente.
- **CA1:** **Dado** una semana laboral de lunes a domingo, **cuando** pasan ≤ 24 h desde el cierre del domingo, **entonces** el trabajador recibe una notificación genérica (D26) y en la app su resumen; al confirmarlo se crea un `TimesheetAcknowledgement` (`Acknowledged`) con evidencia ligada al hash del contenido.
- **CA2:** **Dado** una objeción sobre el martes y el jueves, **entonces** se crea **un** `TimesheetObjectionCase` para RH con ambos días, el resumen queda `Objected` y las correcciones que RH proponga para resolverlo quedan ligadas al caso.
- **CA3:** **Dado** un resumen entregado el lunes a las 09:00 sin respuesta, **cuando** vencen los 5 días naturales, **entonces** queda `NoResponse`, no se considera aceptado y la nómina no se bloquea.

---

### 8.10 REP — Reportes y métricas
Las fórmulas y definiciones de indicadores se detallan en `04-reportes-y-metricas.md` (`MET`/`REP`); aquí se fija qué debe existir.

#### RF-REP-001 · Tablero del día (presencia en tiempo real)
`MVP` · Traza: —; MET-005; RF-HEX-005; RF-INC-004
- **Historia:** Como jefe o supervisor quiero ver en tiempo real quién está trabajando, quién llegó tarde, quién avisó y quién falta para reaccionar a tiempo.
- **Descripción:** Contadores y lista: programados hoy, presentes (trabajando o en pausa), con retardo (avisado o no), avisos de retardo pendientes de llegada, sin marcar (pasado el inicio + tolerancia), ausentes justificados (vacaciones, incapacidad, permiso), de viaje, remotos, marcajes en revisión y alertas de límites. Vista por turno (planta). Se actualiza en ≤ 60 s. En la app (funciones de jefe) y en la web, respetando el alcance.
- **CA1:** **Dado** un turno de 22:00 con 40 programados, **cuando** el supervisor abre el tablero a las 22:15, **entonces** ve, por ejemplo, 35 presentes, 2 con retardo avisado y 3 sin marcar, con acceso al detalle de cada uno.
- **CA2:** **Dado** un jefe con alcance a su equipo, **entonces** no ve trabajadores fuera de su alcance.

#### RF-REP-002 · Tablero de periodo (semana, mes, año)
`MVP` · Traza: —; D40, D41; 04 (MET)
- **Historia:** Como director de RH quiero indicadores por semana, mes y año con comparativos para detectar tendencias de asistencia y cumplimiento.
- **Descripción:** Indicadores: tasa de asistencia, puntualidad, **ausentismo total y ausentismo no justificado** (ambos, D41), horas trabajadas vs. programadas, horas extra (autorizadas y no), vacaciones pendientes, excesos de jornada, % de resúmenes semanales confirmados, objetados y sin respuesta, y marcajes en revisión. El rol `ExecutiveViewer` ve este tablero solo con agregados (sin listas de personas ni recorrido hasta el detalle individual) y con supresión de celdas de < 5 personas (< 10 si involucra salud) (D40; 04 §8.3). Granularidad día/semana/mes/año, comparativo contra el periodo anterior y desglose por razón social, centro, departamento, equipo y modalidad. Inicio de semana configurable (lunes por defecto).
- **CA1:** **Dado** "2027, mensual, por centro", **entonces** el tablero muestra los 12 meses por centro con la variación contra el mes anterior.
- **CA2:** **Dado** un clic en un indicador, **entonces** se abre el reporte de detalle con los mismos filtros.

#### RF-REP-003 · Reporte de asistencia
`MVP` · Traza: LFT art. 804 fr. III; NRM-046
- **Historia:** Como RH quiero un reporte de asistencia por trabajador y día para revisar quién asistió, quién faltó y quién estuvo ausente con justificación.
- **Descripción:** Matriz trabajador × día con estado (asistió, retardo, falta preliminar o confirmada, vacaciones, incapacidad, permiso, descanso, festivo, viaje, remoto) y totales del periodo; detalle por trabajador con sus marcajes.
- **CA1:** **Dado** una quincena, **entonces** la matriz muestra los estados con leyenda y los totales por trabajador.

#### RF-REP-004 · Puntualidad y retardos
`MVP` · Traza: NRM-047; D-4; RF-INC-002..007
- **Historia:** Como jefe quiero un reporte de retardos con minutos, avisos y permisos para gestionar la puntualidad de mi equipo.
- **Descripción:** Por trabajador y equipo: número de retardos, minutos acumulados, avisados (con o sin anticipación), justificados, cubiertos por permiso y retardos mayores, con tendencia. Distingue aviso de permiso.
- **CA1:** **Dado** un mes, **entonces** se ven por trabajador los retardos totales, avisados, justificados y los minutos.

#### RF-REP-005 · Ausentismo
`MVP` · Traza: PRV-028; D41; 04 (MET-007)
- **Historia:** Como RH quiero un reporte de ausentismo por tipo de ausencia para entender sus causas y su peso en días.
- **Descripción:** Días y horas de ausencia por tipo (falta injustificada y justificada, incapacidad por ramo, permisos, licencias) y **dos tasas** (D41): ausentismo total (incluye permisos justificados e incapacidades) y ausentismo no justificado (fórmulas en 04, MET-007), por estructura y periodo. El detalle de incapacidades solo lo ve RH.
- **CA1:** **Dado** un año, **entonces** se ven ambas tasas mensuales (total y no justificada) y el desglose por tipo y por centro.

#### RF-REP-006 · Horas trabajadas vs. programadas
`MVP` · Traza: LFT arts. 59 y 61; NRM-020
- **Historia:** Como RH quiero comparar horas trabajadas y programadas por trabajador y periodo para detectar subjornada o sobrejornada.
- **Descripción:** Programadas, trabajadas efectivas, pausas, diferencia, horas extra y jornadas incompletas; desglose por tipo de jornada (diurna, nocturna, mixta), por modalidad efectiva (presencial, remoto, viaje) y, opcionalmente, por día natural en vez de por fecha de jornada.
- **CA1:** **Dado** una semana, **entonces** se ve por trabajador, por ejemplo, programado 46 h, trabajado 47.5 h, diferencia +1.5 h, de la que 1 h está autorizada.
- **CA2:** **Dado** un filtro por modalidad remota, **entonces** solo se suman las horas de días remotos.

#### RF-REP-007 · Horas extra
`MVP` · Traza: NRM-028, NRM-032; RF-HEX-001..007
- **Historia:** Como responsable de nómina quiero un reporte de horas extra por estado y clasificación para validarlas antes de pagar.
- **Descripción:** Por trabajador, día y semana: autorizadas previamente, ratificadas, no ratificadas, pendientes, dobles y triples, en descanso, festivo y domingo, y excedentes de límites.
- **CA1:** **Dado** una quincena, **entonces** el total de horas extra cuadra con la exportación de nómina del mismo periodo.

#### RF-REP-008 · Vacaciones
`MVP` · Traza: LFT arts. 76 y 81; NRM-040, NRM-041
- **Historia:** Como RH quiero un reporte de vacaciones tomadas, programadas, pendientes y por vencer para planear y cumplir los plazos.
- **Descripción:** Por trabajador: periodo, días generados, tomados, programados y disponibles, por vencer (seis meses, art. 81), por prescribir, y constancias emitidas y acusadas.
- **CA1:** **Dado** el filtro "por vencer en 60 días", **entonces** se listan los trabajadores con sus días.

#### RF-REP-009 · Cumplimiento de jornada máxima y descansos
`MVP` · Traza: LFT arts. 59, 61, 63, 66, 68, 69 y 178; NRM-020, NRM-022, NRM-023, NRM-024, NRM-029, NRM-033; RF-TUR-012
- **Historia:** Como director de RH quiero un reporte de cumplimiento de jornada, horas extra y descansos para prevenir multas y demandas.
- **Descripción:** Excesos de jornada diaria (por tipo) y semanal (contra el máximo vigente del año), límites de horas extra, semanas sin descanso, jornada continua sin pausa, descanso entre jornadas menor al umbral, menores con excedentes y trabajo en festivos, con severidad y tendencia.
- **CA1:** **Dado** una semana de 2027 con 3 trabajadores por encima de 46 h, **entonces** aparecen con su exceso y su centro.
- **CA2:** **Dado** un menor con horas extra, **entonces** aparece con severidad alta.

#### RF-REP-010 · Calidad y defendibilidad del registro
`MVP` · Traza: LFT art. 132 fr. XXXIV; NRM-014, NRM-016; D-1
- **Historia:** Como responsable legal quiero un reporte de la calidad del registro para saber qué tan defendible es en cada centro.
- **Descripción:** % de marcajes válidos, en revisión e invalidados; jornadas incompletas; correcciones por estado (aceptadas, rechazadas, sin respuesta, resueltas por el empleador); % de resúmenes semanales confirmados, objetados y sin respuesta; % de trabajadores con convenio aceptado; señales de riesgo más frecuentes; marcajes offline tardíos.
- **CA1:** **Dado** un centro con 12 % de trabajadores sin convenio aceptado, **entonces** aparece destacado con la lista de trabajadores.

#### RF-REP-011 · Filtros por estructura y alcance
`MVP` · Traza: SEC-028, SEC-029; sección 5.2
- **Historia:** Como usuario de reportes quiero filtrar por razón social, centro, departamento, equipo, grupo, modalidad, trabajador y periodo, viendo solo lo que me corresponde.
- **Descripción:** Filtros comunes a todos los reportes; alcance aplicado en el servidor (no solo en la UI); filtros guardados por usuario; zona horaria de visualización (Z7); opción de incluir trabajadores dados de baja; estructura histórica (el dato se reporta con la estructura vigente en su fecha).
- **CA1:** **Dado** un usuario de RH con alcance "razón social A", **cuando** pide un reporte sin filtro, **entonces** solo obtiene datos de A.
- **CA2:** **Dado** un filtro guardado "Planta — turno noche", **entonces** se puede reutilizar.

#### RF-REP-012 · Exportación de reportes (Excel, CSV, PDF)
`MVP` · Traza: PRV-032; SEC-054; D39; RNF-011
- **Historia:** Como RH quiero exportar cualquier reporte a Excel, CSV o PDF para analizarlo o compartirlo.
- **Descripción:** XLSX con tipos de dato correctos (no texto), CSV UTF-8 con BOM y separador configurable, PDF con encabezado (empresa, filtros, fecha de emisión y usuario). Más de 10,000 filas → generación asíncrona con notificación; el archivo se conserva 7 días y el **enlace de descarga caduca en ≤ 24 h**, regenerable bajo demanda mientras el archivo exista (D39, SEC-054). Cada exportación queda en bitácora con sus filtros.
- **CA1:** **Dado** un reporte de 50,000 filas, **entonces** se genera en segundo plano y el usuario recibe una notificación con el enlace.
- **CA2:** **Dado** un CSV, **cuando** se abre en Excel en es-MX, **entonces** los acentos se ven correctamente.

#### RF-REP-013 · Reportes programados por correo
`Fase 2` · Traza: PRV-029; D26; RF-REP-012
- **Historia:** Como gerente quiero recibir reportes periódicos por correo para no tener que entrar a consultarlos.
- **Descripción:** Programación diaria, semanal o mensual; destinatarios con permiso sobre los datos; formato y filtros. El correo no lleva el reporte adjunto ni datos personales: solo un aviso genérico y un enlace que exige sesión (D26, D22).
- **CA1:** **Dado** una programación semanal los lunes a las 08:00, **entonces** llega un correo genérico con el enlace al reporte de la semana anterior, que se abre tras iniciar sesión.

#### RF-REP-014 · Mapa de marcajes
`MVP` · Traza: PRV-015, PRV-016, PRV-032; D31, D34; RF-VER-003; RF-MOD-006
- **Historia:** Como jefe de personal de campo quiero ver en un mapa los puntos donde mi equipo marcó para validar sus jornadas.
- **Descripción:** Mapa con los **puntos** de marcaje (no trayectos) por día y trabajador, geocercas superpuestas y color por estado. Solo para roles con permiso y trabajadores cuya regla captura ubicación; **solo en la web** en el MVP (D31). Oculta los domicilios de teletrabajo. Pasados 90 días ya no existen coordenadas precisas (D34): se muestra solo el resultado de verificación y la distancia redondeada a 100 m, salvo disputa o legal hold.
- **CA1:** **Dado** a Ramiro el martes, **entonces** el mapa muestra 2 puntos (entrada y salida) con hora y estado, sin trayectoria.

---

### 8.11 NOT — Notificaciones

#### RF-NOT-001 · Canales de notificación
`MVP` (SMS y WhatsApp como canal de notificación: `Fase 2`) · Traza: PRV-029, PRV-030; D22, D26; RNF-021
- **Historia:** Como usuario quiero recibir notificaciones por push, correo e in-app para enterarme de lo que requiere mi atención.
- **Descripción:** Push (Expo Notifications → APNs/FCM), correo (servicio definido en 05) e in-app. Plantillas es-MX con variables y enlaces directos a la pantalla. Push y correo llevan **contenido genérico** (p. ej., "Tienes un aviso nuevo de tu equipo"): sin nombres de personas, horas, motivos, coordenadas, imágenes ni detalles de jornada; el detalle se consulta en la app o la web tras iniciar sesión (D26, D22; PRV-029). Reintentos y registro de entrega. SMS se usa en el MVP solo para activación y OTP (RF-ADM-008).
- **CA1:** **Dado** un aviso de retardo, **entonces** el jefe recibe una push que al tocarla abre el detalle del aviso.
- **CA2:** **Dado** una push que falla por token inválido, **entonces** el token se marca inválido y la notificación se entrega in-app y por correo según las preferencias.

#### RF-NOT-002 · Centro de notificaciones in-app
`MVP` · Traza: —
- **Historia:** Como usuario quiero una bandeja de notificaciones en la app y en la web para revisar lo que me perdí.
- **Descripción:** Leídas y no leídas, filtro por tipo, acciones rápidas (aprobar, aceptar corrección), contador y retención de 90 días.
- **CA1:** **Dado** 3 notificaciones no leídas, **entonces** el ícono muestra 3 y cada una se marca leída al abrirla.

#### RF-NOT-003 · Catálogo de eventos notificables
`MVP` · Traza: PRV-029; D26; RF-NOT-004
- **Historia:** Como administrador quiero ver y configurar qué eventos generan notificación y para quién para ajustar la comunicación de la empresa.
- **Descripción:** Eventos: aviso de retardo; solicitud creada, resuelta o por expirar; corrección propuesta, aceptada o rechazada; marcaje en revisión o resuelto; faltante; falta preliminar; resumen semanal disponible o por vencer; objeción de resumen (a RH); horas extra no autorizadas; alertas de límites; vacaciones por vencer; constancia disponible; convenio pendiente; horario publicado; dispositivo nuevo; kiosco desconectado. Por evento: destinatarios por rol, canales por defecto y si es obligatorio. El texto de push y correo de cada evento es genérico (D26); el catálogo de plantillas está en 09 §7.2.
- **CA1:** **Dado** el evento "kiosco desconectado más de 15 min", **entonces** el administrador de dispositivos del centro recibe correo y push.
- **CA2:** **Dado** un evento obligatorio, **entonces** el usuario no puede desactivarlo en sus preferencias.

#### RF-NOT-004 · Preferencias de notificación
`MVP` · Traza: —
- **Historia:** Como usuario quiero elegir por qué canal recibo cada tipo de notificación para no saturarme.
- **Descripción:** Matriz evento × canal editable por el usuario dentro de lo que permite el tenant; los jefes pueden elegir el resumen diario en lugar de notificaciones individuales.
- **CA1:** **Dado** un jefe que desactiva el correo para avisos de retardo, **entonces** solo los recibe por push e in-app.

#### RF-NOT-005 · Recordatorios programados
`MVP` · Traza: NRM-050; RF-MAR-011; RF-COR-005; RF-COR-009
- **Historia:** Como RH quiero recordatorios automáticos para que trabajadores y jefes atiendan sus pendientes a tiempo.
- **Descripción:** Recordatorios de marcaje (RF-MAR-011), de solicitudes pendientes al aprobador (cada X h laborables), de correcciones pendientes al trabajador (antes del vencimiento), del resumen semanal sin responder, de vacaciones por programar y de convenio sin aceptar. Respetan la desconexión.
- **CA1:** **Dado** una corrección que vence en 1 día, **entonces** el trabajador recibe el recordatorio en su siguiente horario laboral.

#### RF-NOT-006 · Escalamiento por falta de respuesta
`MVP` · Traza: —; RN-203; sección 5.3
- **Historia:** Como trabajador quiero que mi solicitud se escale si mi jefe no responde para no quedarme sin respuesta.
- **Descripción:** Por tipo de solicitud: tiempo para escalar (en horas laborables), destino (jefe del jefe, delegado o RH) y número máximo de niveles. En permisos para llegar tarde, el escalamiento se programa para ocurrir antes de la hora solicitada. Se notifica a ambos; el aprobador original puede seguir resolviendo. Queda en el historial.
- **CA1:** **Dado** un permiso para llegar a las 11:00 enviado a las 07:00 con escalamiento a 2 h, **cuando** a las 09:00 sigue sin resolverse, **entonces** se notifica al jefe del jefe y ambos pueden resolverlo.
- **CA2:** **Dado** una solicitud de vacaciones sin respuesta durante 48 h laborables, **entonces** se escala a RH.

#### RF-NOT-007 · Desconexión y horario silencioso
`MVP` · Traza: LFT art. 330-E fr. VI; NRM-050; RF-MOD-007
- **Historia:** Como trabajador quiero que las notificaciones no urgentes esperen a mi horario laboral para descansar sin interrupciones.
- **Descripción:** Aplica RF-MOD-007 a todos los roles: horario silencioso personal para jefes y RH, diferimiento al siguiente inicio de jornada y lista configurable de excepciones críticas (p. ej., avisos de retardo de turnos que empiezan dentro del horario silencioso del jefe).
- **CA1:** **Dado** un jefe con horario silencioso de 21:00 a 07:00, **cuando** llega una solicitud de vacaciones a las 23:00, **entonces** se le entrega a las 07:00.
- **CA2:** **Dado** un aviso de retardo para un turno de 06:00 marcado como excepción crítica, **entonces** se entrega de inmediato.

#### RF-NOT-008 · Resumen diario para jefes y RH
`MVP` · Traza: PRV-029; D26; RF-REP-001
- **Historia:** Como jefe quiero un resumen diario de mi equipo para enterarme de lo importante sin revisar cada notificación.
- **Descripción:** Correo o push diario a una hora configurable con **solo conteos y un enlace** (sin nombres, horas ni motivos, D26): pendientes por aprobar, retardos y faltas del día anterior, marcajes en revisión, horas extra no autorizadas y alertas. El detalle se ve en la app o la web. Para RH, según su alcance.
- **CA1:** **Dado** un resumen configurado a las 08:00, **entonces** el jefe recibe el consolidado con conteos y un enlace; al abrirlo, la app muestra cada pendiente con su detalle.

---

### 8.12 ADM — Administración de empresa, estructura y usuarios

#### RF-ADM-001 · Asistente de alta de empresa
`MVP` · Traza: —; RF-PLT-001
- **Historia:** Como administrador de una empresa nueva quiero un asistente de configuración inicial para empezar a registrar jornadas en pocos días.
- **Descripción:** Pasos: organización, razón(es) social(es), centros (con mapa y geocerca), horarios base, verificación por defecto, importación de trabajadores, convenio y aviso de privacidad, e invitación. Guarda el avance. Lista de "listo para operar" (mínimo: 1 razón social, 1 centro, 1 horario, convenio publicado, trabajadores invitados).
- **CA1:** **Dado** una empresa con 85 trabajadores en CSV, **cuando** completa el asistente, **entonces** puede invitarlos a todos y la lista muestra 100 %.
- **CA2:** **Dado** que no hay convenio publicado, **entonces** la lista indica "pendiente: convenio" y advierte el impacto en el valor probatorio.

#### RF-ADM-002 · Razones sociales (patrones)
`MVP` · Traza: —; O-1; RF-AUT-002
- **Historia:** Como administrador quiero registrar las razones sociales del grupo con sus datos patronales para separar registros, reportes y exportaciones por patrón.
- **Descripción:** `Employer`: razón social, RFC (formato válido y único en el tenant), régimen fiscal (opcional), domicilio fiscal, registros patronales IMSS (1..n), representante legal (para documentos) y logotipo para PDF. Con historial no se elimina: se desactiva.
- **CA1:** **Dado** un RFC con formato inválido, **entonces** no se guarda.
- **CA2:** **Dado** una razón social con trabajadores, **cuando** se intenta eliminar, **entonces** solo se puede desactivar.

#### RF-ADM-003 · Centros de trabajo
`MVP` · Traza: NRM-004; O-2, O-3; sección 4.3
- **Historia:** Como administrador quiero registrar los centros de trabajo con su domicilio y zona horaria para asignar trabajadores y reglas.
- **Descripción:** `WorkSite`: nombre, clave, tipo (oficina, planta, tienda, CEDIS, obra), domicilio geocodificado, zona IANA (sugerida por ubicación y editable), razones sociales que operan ahí (n:m), geocercas, rangos IP, kioscos, festivos locales y responsable.
- **CA1:** **Dado** un domicilio en Hermosillo, **entonces** se sugiere la zona `America/Hermosillo`.
- **CA2:** **Dado** un centro sin geocerca y una regla que la exige, **entonces** se advierte al guardar la regla.

#### RF-ADM-004 · Geocercas
`MVP` · Traza: SEC-045; RF-VER-002
- **Historia:** Como RH quiero dibujar geocercas en un mapa para definir dónde se puede marcar.
- **Descripción:** Editor de mapa con círculo (radio) o polígono; varias por centro (p. ej., edificio + estacionamiento); vigencia y versiones (las anteriores se conservan para los marcajes históricos); herramienta "simular marcaje en este punto".
- **CA1:** **Dado** un polígono de 8 vértices, **entonces** se guarda y se muestra en el mapa del centro.
- **CA2:** **Dado** un cambio de radio, **entonces** los marcajes anteriores conservan el resultado evaluado con la geocerca de su momento.

#### RF-ADM-005 · Departamentos y equipos
`MVP` · Traza: —; D38; sección 5.1
- **Historia:** Como administrador quiero definir el árbol de departamentos y los equipos para organizar reportes, alcances y políticas.
- **Descripción:** Árbol de departamentos (profundidad recomendada ≤ 6), equipos transversales con responsable (un trabajador puede estar en varios equipos a la vez, D38; el responsable del equipo no sustituye al jefe directo) y movimientos con fecha efectiva. `SUPUESTO:` por defecto los reportes usan la estructura vigente a la fecha de cada dato.
- **CA1:** **Dado** un trabajador que pasó de Ventas a Marketing el 1-mar, **entonces** los reportes de febrero lo muestran en Ventas.

#### RF-ADM-006 · Alta y mantenimiento de trabajadores
`MVP` · Traza: PRV-012, PRV-028; SEC-034; D36, D38
- **Historia:** Como RH quiero dar de alta y mantener los datos de los trabajadores necesarios para el control de asistencia.
- **Descripción:** Datos mínimos: número de empleado, nombre(s), apellidos, CURP (opcional, formato validado), correo y/o celular (al menos uno, salvo que solo use kiosco), razón social, centro de adscripción, departamento, puesto, jefe directo vigente (uno solo, con historial, D38), fecha de ingreso, fecha de antigüedad, modalidad, horario, grupos, **fechas en que la persona cumple 16 y 18 años** (solo si aún no los cumple; no se guarda la fecha de nacimiento, D36) y fecha de baja. Historial con fecha efectiva. Número de empleado único por razón social.
- **CA1:** **Dado** un alta sin correo ni celular, **entonces** se permite solo con canal kiosco y se advierte.
- **CA2:** **Dado** un número de empleado repetido en la misma razón social, **entonces** se rechaza.

#### RF-ADM-007 · Importación masiva por CSV
`MVP` · Traza: —; RF-VAC-004; RF-TUR-010
- **Historia:** Como RH quiero importar la plantilla desde un CSV para no capturar trabajador por trabajador.
- **Descripción:** Plantilla descargable con columnas documentadas; altas y actualizaciones por número de empleado; validación previa (simulación) con errores por fila; referencias por clave (centro, departamento, jefe por número de empleado); también saldos de vacaciones y asignaciones de horario. Hasta 20,000 filas, proceso asíncrono e idempotente.
- **CA1:** **Dado** un archivo de 500 filas con 12 errores, **cuando** se valida, **entonces** se muestran los 12 errores con fila, columna y motivo, y se puede importar solo lo válido o corregir.
- **CA2:** **Dado** que se importa dos veces el mismo archivo, **entonces** no se duplican trabajadores.

#### RF-ADM-008 · Invitación y activación de trabajadores
`MVP` · Traza: PRV-005, PRV-006, PRV-007; SEC-022, SEC-023; RF-ADM-013; RF-ADM-014; RF-VER-013
- **Historia:** Como RH quiero invitar a los trabajadores a activar su cuenta para que empiecen a marcar con la app.
- **Descripción:** Invitación por correo o SMS con enlace o código (vigencia 7 días), o código QR impreso que entrega RH. Activación: verificación por OTP, credenciales (o SSO en Fase 2), aviso de privacidad, convenio (no aceptarlo no impide continuar, D15), aviso sobre la foto de evidencia con opción de pedir método alternativo (D27), vinculación del dispositivo y, en Fase 2, consentimiento y enrolamiento facial si aplica (D11). Estados: invitado, activo, sin activar después de N días (con recordatorio). Reenvío masivo.
- **CA1:** **Dado** una invitación enviada, **cuando** el trabajador abre el enlace en su celular, **entonces** la app lo guía en ≤ 5 pasos y queda activo.
- **CA2:** **Dado** 30 trabajadores sin activar a los 3 días, **entonces** RH ve la lista y puede reenviar en lote.

#### RF-ADM-009 · Jefe directo y rutas de aprobación
`MVP` · Traza: —; D38; sección 5.3 (A-1..A-4)
- **Historia:** Como administrador quiero asignar el jefe directo de cada trabajador y configurar las rutas de aprobación por tipo de solicitud para que cada solicitud llegue a quien corresponde.
- **Descripción:** `ManagerAssignment` con vigencia (exactamente un jefe directo vigente por trabajador, con historial, D38) y detección de ciclos; quien no tiene jefe va a RH. `ApprovalRoute` por tipo de solicitud y alcance (tenant, razón social, grupo) con niveles (jefe directo, jefe del jefe, RH del alcance, usuario específico) y umbrales (p. ej., vacaciones de más de 10 días → 2 niveles). Vista "a quién llegaría" por trabajador y tipo.
- **CA1:** **Dado** que B es jefe de A, **cuando** se intenta asignar a A como jefe de B, **entonces** se rechaza por ciclo.
- **CA2:** **Dado** una ruta "vacaciones > 10 días incluye RH", **cuando** alguien solicita 12 días, **entonces** pasa por el jefe y después por RH.

#### RF-ADM-010 · Delegación de aprobaciones
`MVP` · Traza: —; RN-202; sección 5.3 (A-3)
- **Historia:** Como jefe quiero delegar mis aprobaciones mientras estoy ausente para que mi equipo no se quede esperando.
- **Descripción:** El jefe (o RH en su nombre) define delegado, periodo y tipos de solicitud, con opción de reasignar las pendientes. Si el jefe tiene un delegado por defecto, la delegación se activa sola cuando le aprueban vacaciones. El delegado no aprueba sus propias solicitudes (A-1). Las aprobaciones muestran "por delegación de X". Se notifica al delegado y al equipo.
- **CA1:** **Dado** que Mariana está de vacaciones del 10 al 20 con Luis como delegado, **cuando** alguien del equipo solicita un permiso el día 12, **entonces** llega a Luis y queda "Luis, por delegación de Mariana".
- **CA2:** **Dado** que Luis es del equipo y hace una solicitud, **entonces** esta sube al jefe de Mariana.

#### RF-ADM-011 · Roles y permisos con alcance
`MVP` (roles personalizados: `Fase 2`) · Traza: NRM-060; SEC-024, SEC-028, SEC-029; D40; sección 5.2
- **Historia:** Como administrador quiero asignar roles con alcance para que cada usuario vea y haga solo lo que le corresponde.
- **Descripción:** Roles base de la sección 5.2 (no eliminables, incluido `ExecutiveViewer`, D40) con alcance por razón social, centro o departamento y vigencia (p. ej., auditores). Reporte de revisión periódica de accesos. Permisos evaluados en el servidor.
- **CA1:** **Dado** un auditor con vigencia hasta el 31-mar, **cuando** intenta entrar el 1-abr, **entonces** su acceso ya está revocado.
- **CA2:** **Dado** un usuario de RH con alcance "centro Monterrey", **cuando** consulta a un trabajador de Guadalajara, **entonces** recibe 403.

#### RF-ADM-012 · Grupos de políticas y herencia
`MVP` · Traza: —; RN-220; O-4
- **Historia:** Como administrador quiero agrupar trabajadores y asignar políticas por niveles con herencia para configurar una vez y aplicar a muchos.
- **Descripción:** `PolicyGroup` con miembros manuales o por reglas simples (puesto, centro, departamento) y prioridad. Políticas: `AttendancePolicy` (tolerancias, faltantes, recordatorios, desconexión), `VerificationRule`, `VacationPolicy`, `OvertimePolicy`, `CorrectionPolicy` y `ApprovalRoute`. Vista de "política efectiva" por trabajador con su origen, y cálculo de impacto antes de guardar un cambio.
- **CA1:** **Dado** un cambio de tolerancia en el grupo "Tiendas", **cuando** se guarda, **entonces** se muestra "afecta a 1,240 trabajadores" y se pide confirmación.
- **CA2:** **Dado** un trabajador en dos grupos con políticas distintas, **entonces** aplica la del grupo de mayor prioridad y la vista lo explica.

#### RF-ADM-013 · Convenio de registro electrónico de jornada
`MVP` · Traza: LFT art. 132 fr. XXXIV (prueba plena si es acordado); NRM-014, NRM-015; PRV-034; D15; RN-168
- **Historia:** Como RH quiero publicar el convenio de registro electrónico de jornada y obtener la aceptación individual de cada trabajador para que el registro haga prueba plena.
- **Descripción:** `TimeRecordingAgreement` versionado por razón social; plantilla editable con variables (métodos de registro, uso de ubicación y de la foto de evidencia —y, en Fase 2, de la biometría—, procedimiento de correcciones, resumen semanal y su confirmación u objeción, política de tiempo de traslado, conservación, consulta y descarga del registro). Se acepta al activar la cuenta y en cada versión nueva: lectura completa, aceptación explícita y evidencia (usuario, hora confiable, dispositivo, IP, hash del documento exacto). Alternativa: RH registra una aceptación en papel, CCT o reglamento interior con el documento escaneado. El trabajador puede descargar lo que aceptó. **No aceptar no impide marcar** (la obligación de registrar sigue, D15): el trabajador aparece "sin convenio aceptado" en reportes y exportaciones, y RH recibe alertas.
- **CA1:** **Dado** una versión nueva del convenio, **cuando** se publica, **entonces** los trabajadores de esa razón social deben aceptarla al abrir la app y el reporte muestra el avance.
- **CA2:** **Dado** un trabajador que no acepta, **cuando** marca, **entonces** el marcaje se registra normalmente y él aparece como "sin convenio vigente aceptado".
- **CA3:** **Dado** una exportación para la autoridad, **entonces** incluye la versión del convenio aceptada y la evidencia de aceptación de cada trabajador.

#### RF-ADM-014 · Aviso de privacidad y consentimientos
`MVP` · Traza: LFPDPPP; PRV-004, PRV-005, PRV-007, PRV-008 (Fase 2), PRV-036
- **Historia:** Como responsable de datos personales quiero publicar el aviso de privacidad y registrar los consentimientos específicos para tratar los datos conforme a la ley.
- **Descripción:** `PrivacyNotice` versionado por razón social. Consentimientos separados y revocables: ubicación (según 08), comunicaciones y, en Fase 2, biometría (RF-VER-006, D11). Misma evidencia que RF-ADM-013 e historial por trabajador.
- **CA1:** **Dado** un aviso nuevo, **entonces** se presenta en el siguiente inicio de sesión y se registra la aceptación.
- **CA2 (Fase 2):** **Dado** que se revoca el consentimiento biométrico, **entonces** se ejecuta RF-VER-006 CA2.

#### RF-ADM-015 · Bajas, reingresos y transferencias
`MVP` · Traza: NRM-055, NRM-056; O-1; RF-VAC-009; RF-MAR-014
- **Historia:** Como RH quiero registrar bajas y transferencias con fecha efectiva para mantener el historial correcto y cortar accesos a tiempo.
- **Descripción:** Baja con fecha y motivo: desde el día siguiente se revocan accesos (app, kiosco, credenciales), se desvinculan dispositivos, se cancelan solicitudes futuras, se calculan las vacaciones proporcionales y se ofrece generar la constancia de jornada para el trabajador. Los datos se conservan según la retención (RF-ADM-018). Reingreso: nueva `Employment` ligada al mismo trabajador (RH decide la antigüedad). Transferencia de razón social o centro con fecha efectiva.
- **CA1:** **Dado** una baja efectiva el 15-nov, **cuando** el trabajador intenta marcar el 16-nov, **entonces** se bloquea (RF-MAR-001 CA3).
- **CA2:** **Dado** una transferencia de la razón social A a la B desde el 1-dic, **entonces** las jornadas de noviembre aparecen bajo A y las de diciembre bajo B en las exportaciones.

#### RF-ADM-016 · Gestión de kioscos
`MVP` · Traza: SEC-018, SEC-019; RF-VER-004; RF-MAR-015
- **Historia:** Como administrador de kioscos quiero emparejar, configurar y monitorear las tablets kiosco para que siempre estén operando.
- **Descripción:** Emparejamiento con código de un solo uso generado en la web (10 min de vigencia); identidad de dispositivo con credencial propia (no de usuario); modo (QR rotativo, estación de marcaje o ambos); centro y métodos de identificación; guía de bloqueo del sistema operativo (modo kiosco / acceso guiado). Monitoreo: último latido, cola offline, batería y versión, con alerta tras N min sin conexión. Desactivación remota y rotación del secreto del QR. Si se reemplaza un kiosco, su cola pendiente se sincroniza aunque haya sido desactivado después de capturarla.
- **CA1:** **Dado** un código de emparejamiento, **cuando** se ingresa en la tablet, **entonces** queda registrada en el centro y empieza a mostrar QR.
- **CA2:** **Dado** un kiosco sin latido durante 15 min, **entonces** el administrador de dispositivos recibe una alerta.
- **CA3:** **Dado** un kiosco robado y desactivado, **entonces** sus QR dejan de ser válidos de inmediato y no puede registrar marcajes nuevos.

#### RF-ADM-017 · Bitácora de auditoría
`MVP` · Traza: NRM-011; SEC-045; P-7; RNF-023
- **Historia:** Como auditor quiero consultar la bitácora de acciones administrativas y de acceso para detectar cambios indebidos.
- **Descripción:** `AuditLog` inmutable con cambios de configuración y políticas, roles, datos de trabajadores, correcciones y resoluciones, revisiones, exportaciones, accesos asistidos de soporte e inicios de sesión administrativos. Filtros por actor, entidad, fecha y acción; exportable.
- **CA1:** **Dado** un cambio de geocerca, **entonces** la bitácora muestra antes y después, actor, IP y hora.
- **CA2:** **Dado** un acceso asistido de soporte, **entonces** todas sus acciones aparecen marcadas como "acceso asistido".

#### RF-ADM-018 · Retención de datos
`MVP` · Traza: LFT arts. 804 y 516; NRM-055; PRV-023, PRV-024, PRV-025, PRV-026; D17, D27, D28, D34; RF-AUT-008
- **Historia:** Como responsable legal quiero configurar cuánto tiempo se conservan registros y evidencias para cumplir los plazos legales sin guardar datos de más.
- **Descripción:** Plazos por tipo de dato, configurables por empresa: registros de jornada y correcciones (**por defecto 5 años después de la baja**; mínimo permitido: el del art. 804, último año de la relación + 1 año tras su terminación; D17), fotos de evidencia (**90 días por defecto**, configurable 30–180, D27), coordenadas precisas (**90 días**; después se conservan el resultado de verificación y la distancia redondeada a 100 m, D34), plantillas biométricas (Fase 2: hasta revocación o baja + 30 días), adjuntos médicos y bitácoras (plazos en 08 §4.4). No se puede configurar menos del mínimo legal parametrizado. Depuración programada con reporte, suspendida por retención por litigio (legal hold, **MVP**, D28; RF-AUT-008) y por disputas abiertas.
- **CA1:** **Dado** un intento de fijar la retención de jornada en 6 meses, **entonces** se rechaza por ser inferior al mínimo.
- **CA2:** **Dado** un trabajador cuya baja superó el plazo, **entonces** sus datos se eliminan o anonimizan según la política y queda constancia de la depuración.

---

### 8.13 AUT — Exportación para la autoridad

#### RF-AUT-001 · Exportación para inspección
`MVP` · Traza: LFT art. 132 fr. XXXIV ("proporcionarlo a la autoridad cuando se le requiera"); art. 541; NRM-057; PRV-035
- **Historia:** Como RH quiero generar la exportación del registro de jornada por trabajador, periodo, centro o razón social para entregarla a la autoridad cuando la requiera.
- **Descripción:** Selección de razón social, centro(s), trabajador(es) (incluidos los dados de baja) y periodo, dentro de la retención. Generación asíncrona de un ZIP con PDF legible, CSV/JSON estructurado y manifiesto de integridad. Roles: RH, `TenantAdmin` y Auditor con permiso.
- **CA1:** **Dado** un requerimiento para el centro Monterrey de enero a junio de 2027, **entonces** el paquete incluye a todos los trabajadores adscritos en ese periodo, también los dados de baja.
- **CA2:** **Dado** 5,000 trabajadores × 1 mes, **entonces** el paquete se genera en ≤ 15 min (RNF-012).

#### RF-AUT-002 · Contenido mínimo de la exportación
`MVP` · Traza: LFT arts. 132 fr. XXXIV y 804; NRM-010, NRM-014, NRM-057; PRV-035
- **Historia:** Como responsable legal quiero que la exportación incluya todo lo que acredita la jornada y el acuerdo para defender el registro.
- **Descripción:** Por trabajador: patrón (razón social, RFC, registro patronal), centro, datos del trabajador, horario o distribución vigente, cada jornada con inicio y fin (hora local y de referencia con desplazamiento), pausas y totales, modalidad del día, marcajes con método de verificación (sin datos biométricos), estado y señales, correcciones con su aceptación (y las no aceptadas, D14), respuestas al resumen semanal, convenio aceptado (versión y evidencia) o la marca "sin convenio aceptado" (D15), exenciones con su fundamento, ausencias e incidencias. Por defecto excluye coordenadas exactas (solo municipio o centro) y selfies; se pueden incluir con justificación mientras existan (fotos y coordenadas precisas se eliminan a los 90 días salvo disputa o legal hold, D27, D34).
- **CA1:** **Dado** una exportación, **entonces** cada jornada tiene inicio y fin en ISO 8601 con desplazamiento.
- **CA2:** **Dado** que se pide incluir coordenadas, **entonces** se exige justificación y queda en bitácora.

#### RF-AUT-003 · Evidencia de integridad
`MVP` · Traza: NRM-012, NRM-013 (Fase 2); SEC-006, SEC-007, SEC-054; RF-MAR-017
- **Historia:** Como responsable legal quiero que cada exportación lleve evidencia de integridad para demostrar que no se alteró después de generarse.
- **Descripción:** `IntegrityManifest`: lista de archivos con SHA-256; metadatos (tenant, razón social, filtros, fecha y hora de generación, usuario, versión del sistema); cabezas de las cadenas de hash de los trabajadores incluidos; firma digital de la plataforma (clave en un almacén de claves, ver 05). Sello de tiempo de un tercero opcional (Fase 2). El PDF lleva folio y código de verificación.
- **CA1:** **Dado** un paquete generado, **cuando** se modifica un byte del CSV, **entonces** la verificación (RF-AUT-004) falla e indica el archivo.
- **CA2:** **Dado** un manifiesto, **entonces** su firma valida con la clave pública que publica la plataforma.

#### RF-AUT-004 · Verificación de autenticidad
`MVP` · Traza: NRM-012; SEC-009; RF-AUT-003; RF-MAR-014
- **Historia:** Como inspector o abogado quiero verificar que una exportación o constancia es auténtica para confiar en su contenido.
- **Descripción:** Página pública sin inicio de sesión donde se captura el folio o código, o se sube el manifiesto o paquete. Responde si es auténtico, la fecha de generación, la razón social y el número de registros, sin exponer datos personales. Algoritmo documentado para verificación independiente (p. ej., con OpenSSL).
- **CA1:** **Dado** un código válido, **entonces** la página muestra "Auténtico — generado el 03-feb-2027 por Empresa X".
- **CA2:** **Dado** un paquete alterado, **entonces** muestra "No coincide" sin revelar contenido.

#### RF-AUT-005 · Bitácora y motivo de cada exportación
`MVP` · Traza: PRV-032, PRV-035; SEC-054; D39; P-7
- **Historia:** Como director de RH quiero saber quién exportó qué y por qué para controlar el uso de los datos.
- **Descripción:** Motivo obligatorio (inspección, juicio, auditoría interna, solicitud del trabajador, otro) y referencia (expediente u orden de inspección); registro en bitácora; el **enlace de descarga caduca en ≤ 24 h** y se puede regenerar bajo demanda mientras el archivo exista (D39, SEC-054); aviso opcional al `TenantAdmin`.
- **CA1:** **Dado** una exportación sin motivo, **entonces** no se genera.

#### RF-AUT-006 · Formato parametrizable para las disposiciones de la STPS
`MVP` · Traza: NRM-058; README §1.1 (disposiciones STPS pendientes); RF-PLT-008
- **Historia:** Como superadministrador quiero ajustar los campos y el formato de la exportación sin desplegar código para adaptarnos cuando la STPS publique sus disposiciones.
- **Descripción:** Plantillas de exportación versionadas en el catálogo normativo (campos, orden, nombres, formato de archivo). El tenant elige la plantilla vigente y puede regenerar con una anterior.
- **CA1:** **Dado** que la plataforma publica una plantilla "STPS 2027", **entonces** los tenants generan con ella sin actualizar la app.

#### RF-AUT-007 · Acceso temporal de inspector
`Fase 2` · Traza: LFT art. 541; NRM-060
- **Historia:** Como RH quiero dar acceso temporal de solo lectura a un inspector para que consulte los registros durante una visita.
- **Descripción:** Código o enlace con vigencia en horas, alcance (centro y periodo), solo lectura, consultas en bitácora y revocable.
- **CA1:** **Dado** un acceso de 8 h al centro Monterrey, **entonces** el inspector consulta los registros de ese centro y al vencer pierde el acceso.

#### RF-AUT-008 · Retención por litigio (legal hold)
`MVP` (D28) · Traza: LFT arts. 516 y 805; NRM-055; PRV-025; D28; RF-ADM-018
- **Historia:** Como responsable legal quiero congelar los datos de un trabajador o centro en litigio para que no se depuren mientras dura el juicio.
- **Descripción:** `LegalHold` sobre un trabajador, centro, razón social o periodo, con referencia al expediente y motivo; suspende toda depuración, anonimización y archivado del alcance, incluidas fotos de evidencia y coordenadas precisas (D27, D34). Lo crean y levantan RH con ese permiso, `TenantAdmin` o el área legal (Auditor con permiso) (D28, PRV-025); la creación y el levantamiento quedan en bitácora.
- **CA1:** **Dado** una retención por litigio sobre un extrabajador, **cuando** llega su fecha de depuración, **entonces** no se depura y aparece como retenido.

---

### 8.14 INT — Integraciones

#### RF-INT-001 · Cierre de periodo de incidencias
`MVP` · Traza: —; RN-190, RN-225; RF-COR-008; RF-TUR-010
- **Historia:** Como responsable de nómina quiero cerrar el periodo de incidencias para que lo exportado a nómina no cambie después.
- **Descripción:** `PayPeriod` por razón social (semanal, catorcenal, quincenal, mensual) con calendario. Lista previa al cierre: solicitudes pendientes, marcajes en revisión, faltas preliminares, jornadas incompletas, avisos sin clasificar y horas extra sin ratificar; se puede cerrar con pendientes, que se exportan como "pendiente" (configurable). El cierre bloquea cambios retroactivos salvo los ajustes extemporáneos. Reapertura con rol y motivo.
- **CA1:** **Dado** 12 pendientes, **cuando** se intenta cerrar, **entonces** aparece la lista con enlaces y el responsable decide.
- **CA2:** **Dado** un periodo cerrado, **cuando** se aprueba la justificación de un día de ese periodo, **entonces** se registra como ajuste del siguiente periodo.

#### RF-INT-002 · Exportación a nómina con layout configurable
`MVP` · Traza: NRM-032, NRM-048; D-6; RF-HEX-006
- **Historia:** Como responsable de nómina quiero exportar las incidencias y horas del periodo en el formato de mi nómina para no recapturar.
- **Descripción:** `PayrollExportLayout`: formato (CSV, TXT de ancho fijo, XLSX), columnas, mapeo de incidencias, ausencias y horas extra a claves de concepto, agregación (por día o por periodo) y unidades (horas decimales u hh:mm, días). Incluye ajustes extemporáneos y marcas de disputa. Vista previa con validación (claves sin mapear). Historial de exportaciones con su archivo.
- **CA1:** **Dado** un layout que mapea "falta injustificada" al concepto "F01", **entonces** el archivo incluye una línea F01 por cada día de falta.
- **CA2:** **Dado** un tipo de incidencia sin mapear, **entonces** la exportación lo advierte y lista a los trabajadores afectados.

#### RF-INT-003 · Layouts predefinidos de nómina
`MVP` · Traza: —; benchmark (paridad con GeoVictoria)
- **Historia:** Como RH de una pyme quiero layouts listos para las nóminas más usadas en México para empezar sin configurar desde cero.
- **Descripción:** Plantillas iniciales para CONTPAQi Nóminas, Aspel NOI y CSV genérico, editables por copia. `SUPUESTO:` se construyen con documentación pública y se validan con clientes piloto; SAP y otras usan la plantilla genérica.
- **CA1:** **Dado** el layout de CONTPAQi, **entonces** el archivo generado tiene la estructura de importación de incidencias documentada para ese sistema.

#### RF-INT-004 · API pública
`Fase 2` · Traza: —; 07-api.md
- **Historia:** Como integrador quiero una API REST documentada para leer jornadas e incidencias y administrar trabajadores desde otros sistemas.
- **Descripción:** OpenAPI, OAuth 2.0 client credentials por tenant, alcances, límites de tasa por plan, paginación y versionado. Lectura de marcajes, jornadas, incidencias y saldos; escritura de trabajadores, estructura y ausencias (no de marcajes).
- **CA1:** **Dado** un cliente con alcance `read:workdays`, **entonces** puede leer jornadas y no puede crear trabajadores.

#### RF-INT-005 · Webhooks
`Fase 2` · Traza: SEC-057; RF-INT-004
- **Historia:** Como integrador quiero recibir eventos en tiempo real para sincronizar otros sistemas sin consultar la API constantemente.
- **Descripción:** Suscripción por evento (marcaje creado, solicitud aprobada, periodo cerrado, baja de trabajador…), firma HMAC, reintentos con backoff, registro de entregas y reenvío manual.
- **CA1:** **Dado** una suscripción a `period.closed`, **entonces** al cerrar el periodo se envía el evento firmado y se reintenta si el destino responde 5xx.

#### RF-INT-006 · Inicio de sesión único (SSO)
`Fase 2` · Traza: SEC-025; D16
- **Historia:** Como responsable de TI de una empresa grande quiero que los usuarios entren con su cuenta corporativa para centralizar los accesos.
- **Descripción:** OIDC y SAML 2.0 (Entra ID, Google Workspace, Okta), aprovisionamiento al vuelo opcional, mapeo de grupos a roles y SSO forzado por dominio; quienes no tienen cuenta corporativa siguen con OTP.
- **CA1:** **Dado** SSO forzado para @empresa.com, **cuando** un usuario de ese dominio intenta entrar por OTP, **entonces** se le redirige al proveedor de identidad.

#### RF-INT-007 · Sincronización con HRIS o nómina
`Fase 2` · Traza: —; RF-ADM-007
- **Historia:** Como RH quiero que altas, bajas y cambios se sincronicen desde mi HRIS o nómina para no mantener dos padrones.
- **Descripción:** Conectores (CSV programado por SFTP, API de proveedores comunes) con mapeo de campos, conciliación y reporte de conflictos.
- **CA1:** **Dado** un archivo diario por SFTP, **entonces** las bajas se aplican con su fecha efectiva y se reporta el resultado.

#### RF-INT-008 · Relojes checadores de terceros
`Futuro` · Traza: NRM-005; benchmark (Runa integra Control iD y Suprema)
- **Historia:** Como empresa con relojes biométricos instalados quiero integrar sus checadas para no reemplazar el hardware de inmediato.
- **Descripción:** Ingesta de marcajes de dispositivos (p. ej., ZKTeco, Hikvision, Control iD, Suprema) mediante un conector local o la API del fabricante, con canal `ThirdPartyDevice` y su nivel de integridad documentado.
- **CA1:** **Dado** un conector configurado, **entonces** las checadas del reloj aparecen como marcajes con canal `ThirdPartyDevice` y su origen.

---

### 8.15 PLT — Plataforma SaaS

#### RF-PLT-001 · Alta de tenants (prueba y asistida)
`MVP` · Traza: PRV-001; RF-ADM-001
- **Historia:** Como prospecto quiero crear una cuenta de prueba por mi cuenta para evaluar el producto sin hablar con ventas.
- **Descripción:** Registro con correo corporativo verificado y datos de la empresa; prueba de 14 días, hasta 25 trabajadores, con las funciones del plan intermedio (`SUPUESTO`). Para empresas grandes, alta asistida: el superadmin crea el tenant y su primer `TenantAdmin`. Aprovisionamiento en menos de 1 min. Datos de ejemplo opcionales y eliminables.
- **CA1:** **Dado** un registro completo, **entonces** el tenant queda creado y el usuario entra al asistente (RF-ADM-001) en menos de 1 min.
- **CA2:** **Dado** una prueba vencida sin contratación, **entonces** el tenant queda en solo lectura 30 días y después se elimina, con avisos previos.

#### RF-PLT-002 · Planes y funciones habilitadas
`MVP` · Traza: —; sección 10 (hipótesis de precio)
- **Historia:** Como superadministrador quiero definir planes con sus funciones habilitadas para ofrecer paquetes distintos.
- **Descripción:** Un plan define funciones habilitadas por módulo o capacidad (verificación facial en Fase 2, varias razones sociales, layouts de nómina, API…), límites, precio por trabajador activo, mínimo mensual y periodicidad. Un cambio de plan surte efecto de inmediato (subida) o en el siguiente ciclo (bajada); las funciones fuera del plan se ocultan sin perder datos.
- **CA1 (Fase 2):** **Dado** un tenant en un plan sin verificación facial, **entonces** la verificación facial no aparece en las reglas de verificación (la selfie-evidencia del MVP no depende del plan).
- **CA2:** **Dado** una bajada de plan, **entonces** los datos generados con las funciones del plan anterior siguen consultables.

#### RF-PLT-003 · Límites y medición de uso
`MVP` · Traza: —; RF-PLT-004
- **Historia:** Como superadministrador quiero medir el uso de cada tenant y aplicar los límites del plan para facturar bien y proteger la plataforma.
- **Descripción:** Medición diaria de trabajadores activos (`BillableEmployee`: con relación vigente al menos un día del mes, `SUPUESTO`), kioscos, centros, almacenamiento y exportaciones. Límites blandos (aviso al 90 %) y duros: impiden nuevas altas pero **nunca impiden marcar** a quienes ya existen.
- **CA1:** **Dado** que se alcanzó el límite de 100 trabajadores, **cuando** RH intenta dar de alta al 101, **entonces** se le ofrece ampliar el plan y los 100 siguen marcando.

#### RF-PLT-004 · Facturación del servicio (alto nivel)
`MVP` (CFDI automático vía PAC: `Fase 2`) · Traza: —
- **Historia:** Como administrador de la empresa cliente quiero pagar la suscripción y obtener mis facturas para mantener el servicio activo.
- **Descripción:** Cobro mensual o anual por trabajador activo con mínimo mensual; tarjeta (pasarela con soporte para MXN) y transferencia/SPEI para pagos anuales; datos fiscales del cliente; CFDI del servicio emitido de forma semiautomática en el MVP; historial de cargos y facturas descargables (PDF/XML); avisos de pago fallido con periodo de gracia.
- **CA1:** **Dado** un pago fallido, **entonces** se notifica al `TenantAdmin` y hay 15 días de gracia antes de suspender.
- **CA2:** **Dado** una factura emitida, **entonces** el `TenantAdmin` la descarga desde la consola.

#### RF-PLT-005 · Suspensión, cancelación y devolución de datos
`MVP` · Traza: LFT art. 804; NRM-056; PRV-027
- **Historia:** Como cliente que cancela quiero recibir todos mis datos de jornada para cumplir con mi obligación de conservarlos.
- **Descripción:** Estados: activo, en gracia (`SUPUESTO`: se puede marcar), suspendido (solo lectura y exportaciones, sin marcaje y con aviso) y cancelado. Al cancelar, la exportación completa (paquete de autoridad + datos maestros) queda disponible **30 días** y los datos se eliminan a más tardar a los **90 días** de la terminación, con constancia (PRV-027; 05 `TenantOffboardingJob`), salvo instrucción escrita del cliente de conservarlos.
- **CA1:** **Dado** una cancelación, **entonces** el `TenantAdmin` puede descargar la exportación completa durante 30 días.
- **CA2:** **Dado** que vence el plazo, **entonces** los datos se eliminan y se emite la constancia de eliminación.

#### RF-PLT-006 · Consola de superadministración
`MVP` · Traza: PRV-031; SEC-030; sección 5.2
- **Historia:** Como superadministrador quiero una consola para gestionar tenants, planes, estado del servicio y avisos para operar el SaaS.
- **Descripción:** Lista de tenants con plan, uso, estado y salud (errores de sincronización y kioscos caídos, agregados). Acciones: suspender, reactivar, extender prueba. Avisos de plataforma (banner in-app por tenant o global) y página de estado del servicio. **Sin acceso a datos personales de trabajadores** salvo con acceso asistido.
- **CA1:** **Dado** un aviso de mantenimiento global, **entonces** todos los usuarios web ven el banner.
- **CA2:** **Dado** un superadmin que intenta ver los marcajes de un tenant, **entonces** se le exige un acceso asistido vigente.

#### RF-PLT-007 · Soporte y acceso asistido con consentimiento
`MVP` · Traza: PRV-031; SEC-030; RF-ADM-017
- **Historia:** Como agente de soporte quiero acceder temporalmente a la cuenta de un cliente con su autorización para diagnosticar problemas.
- **Descripción:** Tickets desde la app o la web con contexto técnico automático (versión, dispositivo, estado de sincronización y últimos errores, sin datos personales innecesarios). Soporte solicita el acceso asistido y lo aprueba el `TenantAdmin`, con alcance, vigencia máxima de 72 h y solo lectura por defecto; todas las acciones quedan en la bitácora del tenant.
- **CA1:** **Dado** un acceso asistido aprobado por 24 h, **entonces** soporte ve la configuración y al vencer pierde el acceso.
- **CA2:** **Dado** un ticket creado desde la app, **entonces** incluye la versión de la app, el sistema operativo y el estado de sincronización.

#### RF-PLT-008 · Catálogo normativo global versionado
`MVP` · Traza: NRM-018, NRM-058; P-6; README §1.1
- **Historia:** Como superadministrador quiero mantener un catálogo de parámetros legales versionados por vigencia para que todos los tenants apliquen la ley vigente sin desplegar código.
- **Descripción:** `RegulatoryParameterSet`: jornada máxima semanal por año, máximos diarios por tipo de jornada, límites de horas extra, tabla de vacaciones, festivos del art. 74 por año (incluidas jornadas electorales y el 1-oct sexenal), duraciones de licencias, retención mínima, plantillas de exportación para la autoridad y categorías exentas (cuando la STPS las defina). Cada cambio tiene vigencia, doble aprobación y nota con la fuente legal; se avisa a los tenants. Los tenants pueden mejorar los mínimos, nunca empeorarlos.
- **CA1:** **Dado** que la STPS publica sus disposiciones con un campo obligatorio nuevo, **cuando** el superadmin publica la plantilla con su vigencia, **entonces** los tenants la usan desde esa fecha sin actualizar la app.
- **CA2:** **Dado** un cambio de parámetro sin la segunda aprobación, **entonces** no entra en vigor.

---

## 9. Requisitos no funcionales

**Supuestos de tamaño (`SUPUESTO`, base para RNF-005/006):**
| Horizonte | Tenants | Trabajadores activos | Tenant más grande | Marcajes/día (prom. 4 por trabajador) | Marcajes acumulados |
|---|---|---|---|---|---|
| Año 1 (2027) | 200 | 40,000 | 6,500 trab. / 140 centros | ~140,000 | ~40 M |
| Año 3 (2029) | 1,500 | 300,000 | 25,000 trab. / 400 centros | ~1.05 M | ~600 M |
| Retención (5 años después de baja) | — | — | — | — | diseño para ~2,000 M de marcajes |

Pico de entrada: ~70 % de los trabajadores en la zona Centro; ~30 % de los activos del día marcan en una ventana de 15 min (08:45–09:00, 06:45–07:00, 21:45–22:00).

| ID | Categoría | Requisito | Criterio de verificación | Prioridad |
|---|---|---|---|---|
| RNF-001 | Disponibilidad | La API de recepción de marcajes y sincronización tiene disponibilidad mensual ≥ **99.9 %**. La captura en el dispositivo no depende del servidor (offline). | Monitoreo sintético desde México cada minuto; ≤ 43 min/mes de indisponibilidad, sin contar mantenimientos anunciados con 72 h de anticipación fuera de horas pico. | MVP |
| RNF-002 | Disponibilidad | Web de jefes, RH y administración, reportes y exportaciones ≥ **99.5 %** mensual. | Monitoreo sintético; reporte mensual de SLA. | MVP |
| RNF-003 | Continuidad | Todo en Mexico Central con redundancia de zona, sin réplica fuera de México (D12, D22). Marcaje confirmado al cliente = marcaje durable. **Falla de una zona:** RPO 0, RTO ≤ 5 min. **Error lógico o corrupción:** RPO ≤ 5 min (PITR), RTO ≤ 4 h. **Caída temporal de toda la región:** sin compromiso de RTO (D12 acepta un RTO alto); RPO 0 para lo **confirmado por el servidor**; las capturas pendientes en dispositivos se recuperan **con el mejor esfuerzo** mientras el dispositivo siga intacto (sin garantía). **Pérdida permanente de la región:** evidencia recuperable desde la copia de custodia del cliente con RPO probatorio condicional; servicio sin RPO/RTO garantizado (D43, D48, 05 §19.2). Valores de 05 §19.2; trazas SEC-048. | Simulacro trimestral de restauración PITR y semestral de falla de zona, documentados (05 §19.3). | MVP |
| RNF-004 | Rendimiento | Registro de marcaje: p95 ≤ **500 ms** en servidor (sin verificación facial) y ≤ **2 s** de punta a punta en 4G; verificación facial (Fase 2) p95 ≤ **3 s**. | Pruebas de carga con perfil de pico (RNF-005); métricas APM. | MVP |
| RNF-005 | Picos | Sostener **250 marcajes/s durante 20 min** y ráfagas de **1,000 marcajes/s durante 60 s** (incluye tormentas de sincronización tras caídas de red) sin degradar RNF-004 más de 2×; en Fase 2, la verificación facial se procesa con cola y admite contrapresión. | Prueba de carga previa a cada versión mayor con datos de volumen del año 3. | MVP |
| RNF-006 | Escalabilidad | Soportar el tamaño del año 3 sin rediseño; escalar horizontalmente la API y los procesos en segundo plano; particionar o archivar los marcajes históricos manteniendo la exportabilidad. | Prueba con datos sintéticos de 600 M de marcajes; consultas de un trabajador-año ≤ 1 s. | MVP |
| RNF-007 | Offline | La app guarda ≥ **1,000 marcajes o 14 días** pendientes (lo que ocurra primero), cifrados (capacidad de almacenamiento; la ventana offline sin revisión es de 72 h por defecto, configurable hasta 7 días, y lo que llega después se acepta "en revisión", D25); registra un marcaje offline en ≤ 1 s; muestra historial de 31 días y encola avisos de retardo e inasistencia. `SUPUESTO:` las demás solicitudes requieren conexión. | Pruebas en modo avión en el dispositivo de referencia de gama baja. | MVP |
| RNF-008 | Sincronización | Entrega al menos una vez con idempotencia (RF-MAR-005); orden por hora confiable; 100 marcajes pendientes se sincronizan en ≤ 60 s en 3G; cero marcajes perdidos ante cierre de la app, reinicio o batería agotada (persistencia antes de confirmar en UI). | Pruebas de caos: matar la app y cortar red a mitad del envío; conciliación cliente–servidor. | MVP |
| RNF-009 | Precisión de tiempo | Servidores sincronizados por NTP (deriva ≤ 100 ms); hora guardada con precisión de milisegundos y desplazamiento; error de la hora confiable offline sin reinicio ≤ ± 2 s; la UI muestra minutos y el detalle segundos. | Pruebas con reloj del dispositivo manipulado (RF-MAR-007). | MVP |
| RNF-010 | Zonas horarias | Cálculos con tzdb IANA; actualización de tzdb ≤ 7 días tras cada versión de IANA; pruebas automáticas para todas las zonas mexicanas, incluidos los municipios fronterizos con horario de verano. | Suite de pruebas de 11-estrategia con casos de cruce de zona y cambio de horario. | MVP |
| RNF-011 | Reportes | Tablero del día p95 ≤ 2 s con alcance de hasta 2,000 trabajadores y ≤ 5 s con 25,000; reporte mensual de 5,000 trabajadores ≤ 10 s en pantalla o asíncrono; exportaciones > 10,000 filas, asíncronas. | Pruebas de rendimiento con datos del tenant más grande. | MVP |
| RNF-012 | Exportaciones | Exportación para la autoridad de 1 trabajador × 1 año ≤ 30 s; de 5,000 trabajadores × 1 mes ≤ 15 min; exportación de nómina de 5,000 trabajadores × quincena ≤ 2 min. | Pruebas de rendimiento. | MVP |
| RNF-013 | Accesibilidad web | Portales web conformes a **WCAG 2.2 nivel AA**. | Auditoría automática (axe) en CI más auditoría manual antes del lanzamiento, con lector de pantalla NVDA y VoiceOver. | MVP |
| RNF-014 | Accesibilidad móvil y kiosco | Etiquetas para VoiceOver/TalkBack; texto dinámico hasta 200 % sin pérdida de función; contraste ≥ 4.5:1; objetivos táctiles ≥ 44×44 pt; el estado nunca se comunica solo por color; el kiosco da retroalimentación visual, sonora y háptica. | Pruebas manuales con lectores de pantalla en iOS y Android. | MVP |
| RNF-015 | Localización | es-MX en toda la UI, correos, PDF y documentos legales; fechas dd/mm/aaaa; hora de 24 h por defecto con opción de 12 h (a. m./p. m.); separador decimal punto; textos externalizados, listos para en-US (Futuro). | Revisión lingüística; ninguna cadena fija en el código (lint). | MVP |
| RNF-016 | Dispositivos móviles | `SUPUESTO:` iOS 16+ y Android 9 (API 28)+, a validar contra el SDK de Expo elegido. Dispositivo de referencia de gama baja: Android con 2 GB de RAM y 32 GB de almacenamiento. Descarga ≤ 40 MB, instalada ≤ 80 MB; arranque en frío ≤ 3 s en el dispositivo de referencia. | Matriz de dispositivos en granja de pruebas (≥ 10 modelos populares en México). | MVP |
| RNF-017 | Navegadores y kiosco | Web: últimas 2 versiones mayores de Chrome, Edge, Firefox y Safari. Portal del trabajador responsivo desde 360 px; panel de RH funcional desde 1024 px. Kiosco: tablets Android 10+ o iPadOS 16+ de 8" o más con cámara frontal, operación continua 30 días sin reinicio. | Pruebas cruzadas; prueba de resistencia de kiosco. | MVP |
| RNF-018 | Batería | Sin ubicación en segundo plano ni servicios persistentes; GPS activo como máximo 15 s por marcaje; consumo atribuible a la app ≤ 1 % de batería por jornada con 4 marcajes (fuera del uso en pantalla). | Medición con herramientas del SO en el dispositivo de referencia. | MVP |
| RNF-019 | Datos móviles | ≤ 5 MB/mes por trabajador sin selfies; selfie comprimida ≤ 150 KB; marcaje sin imagen ≤ 2 KB; configuración inicial ≤ 1 MB. | Medición de tráfico en pruebas de un mes simulado. | MVP |
| RNF-020 | Usabilidad | Marcar en ≤ 3 toques y ≤ 5 s desde que se abre la app (≤ 8 s con selfie); aprobar una solicitud en ≤ 2 toques desde la notificación; SUS ≥ 75 en el piloto; activación de cuenta en ≤ 5 pasos. | Pruebas de usabilidad con 5 personas por persona clave (P1–P6). | MVP |
| RNF-021 | Notificaciones | Push del aviso de retardo entregada al proveedor en p95 ≤ 10 s y recibida en p95 ≤ 60 s; correo ≤ 5 min. | Métricas de entrega por evento. | MVP |
| RNF-022 | Observabilidad | Trazas, métricas y logs con OpenTelemetry hacia Azure Monitor; correlación por tenant y solicitud; **sin datos personales en logs** (IDs seudonimizados); tableros de tasa de marcaje, retraso de sincronización, fallas de verificación por método, latencia del proveedor facial (Fase 2) y latido de kioscos; reporte de fallos de la app con ≥ 99.5 % de sesiones sin fallos. | Revisión de tableros y alertas antes del lanzamiento; muestreo de logs sin datos personales. | MVP |
| RNF-023 | Auditoría | Bitácora de auditoría inmutable (solo inserción, almacenamiento WORM), retenida ≥ 5 años y consultable por tenant en ≤ 5 s para un rango de 30 días. | Prueba de intento de modificación; consulta de rendimiento. | MVP |
| RNF-024 | Residencia de datos | Datos en reposo **solo en México** (Azure Mexico Central, D12, D22). Ningún servicio que guarde datos personales puede estar fuera de México. Los servicios que solo transportan mensajes (correo, push vía APNs/FCM, SMS) pueden estar fuera con **contenido mínimo** (sin nombres ni detalles de jornada, D26), declarados en el aviso de privacidad. La verificación facial de Fase 2 envía una imagen biométrica (no es "contenido mínimo"): su región de procesamiento debe cumplir D12/D22 y se decide en ADR-007. Trazas PRV-030; SEC-059. | Inventario de servicios y regiones en 05 §19.1 y 08 §4.8. | MVP |
| RNF-025 | Aislamiento multi-tenant | Ninguna operación devuelve datos de otro tenant; el filtro de tenant se aplica también en la base de datos (detalle en SEC/06). | Pruebas automáticas de acceso cruzado en CI; pruebas de penetración. | MVP |
| RNF-026 | Integridad verificable | Cadena de hash por trabajador verificada por un proceso diario; una alteración se detecta en ≤ 24 h y genera una alerta P1 (detalle en SEC). | Prueba de manipulación controlada en preproducción. | MVP |
| RNF-027 | Configurabilidad normativa | Los cambios del catálogo normativo y de las plantillas de exportación se aplican sin despliegue, ≤ 1 h después de su publicación, respetando la vigencia. | Prueba de publicación de un parámetro con vigencia futura. | MVP |
| RNF-028 | Versiones de la app | El backend soporta las versiones N-2 de la app durante ≥ 90 días; existe actualización forzada; los marcajes offline de versiones anteriores **siempre** se aceptan. | Pruebas de contrato con versiones anteriores. | MVP |
| RNF-029 | Compatibilidad de API | Contrato OpenAPI versionado (`/v1`); cambios incompatibles solo en una versión mayor nueva con 6 meses de aviso. | Verificación de contrato en CI. | MVP |
| RNF-030 | Soporte | Soporte en español de lunes a sábado de 07:00 a 21:00 (zona Centro). Severidades: P1 (un tenant no puede marcar, pérdida o alteración de datos) 24×7 con respuesta ≤ 30 min; P2 ≤ 4 h hábiles; P3 ≤ 1 día hábil. Centro de ayuda es-MX y página de estado. | Métricas de la mesa de ayuda; revisión mensual. | MVP |
| RNF-031 | Retención y archivado | Capacidad para conservar ≥ 5 años de marcajes, evidencias y bitácoras por tenant con costo controlado (archivo frío), manteniendo RNF-012 para datos archivados (≤ 60 s por trabajador-año). | Prueba de recuperación de datos archivados. | MVP |

---

## 10. Supuestos y preguntas abiertas

### 10.1 Supuestos (decisiones tomadas sin confirmación)
| # | Supuesto | Dónde impacta |
|---|---|---|
| S-01 | **Modelo de precio (hipótesis):** cobro por trabajador activo al mes, en MXN sin IVA. **Esencial $39** (registro en app, kiosco QR, web y GPS/geocerca; incidencias; correcciones con aceptación; exportación para la autoridad; reportes base; 1 razón social; mínimo $990/mes). **Profesional $69** (+ vacaciones y ausencias completas, horas extra, layouts de nómina, varias razones sociales, mapa; verificación facial en Fase 2). **Empresarial desde $99** por cotización, ≥ 1,000 trabajadores (+ SSO, API y webhooks, SLA con créditos, soporte dedicado, acceso de inspector). En **todos** los planes: selfie-evidencia, resumen semanal (activo por defecto, D21) y retención por litigio (MVP, D28), porque sostienen el cumplimiento. 15 % de descuento anual; kioscos sin costo (tablet del cliente). Referencia: suites de RH en México a $30–90 MXN/empleado/mes; CheckInGO a €2 por empleado adicional; Jibble a US$2.5–5. | PLT, ventas |
| S-02 | ~~Ante un fallo de verificación, la acción por defecto es "en revisión" (`Flag`); `Block` solo con alternativa disponible.~~ **Resuelto por D18:** siempre "en revisión"; solo se rechaza por fallas criptográficas o de integridad. | VER-011 |
| S-03 | La zona de referencia es la del centro de adscripción; en viajes registrados manda la hora local del destino. | MOD-009, sección 4.3 |
| S-04 | **Resuelto por D14 (y D29 para el resumen semanal):** no hay aceptación tácita de correcciones ni del resumen semanal; el desacuerdo se resuelve con `EmployerResolved`, que queda marcado como disputa. | COR-005, COR-009 |
| S-05 | **Resuelto por D18:** los marcajes `UnderReview` cuentan provisionalmente en los cálculos (con indicador) hasta resolverse. | VER-011, REP |
| S-06 | **Resuelto por D19:** la obligación de registro aplica a todos los trabajadores (incluido el personal de confianza) hasta que la STPS defina excepciones; existe la bandera "trabajador exceptuado", apagada. | TUR-013 |
| S-07 | **Resuelto por D17:** retención por defecto de 5 años después de la baja para jornada y correcciones, con el mínimo del art. 804 como piso. | ADM-018, RNF-031 |
| S-08 | **Resuelto por D31:** la app móvil incluye funciones de jefe (bandeja de aprobaciones y "mi equipo hoy"); mapas, fotos de evidencia y administración completa son solo web en el MVP. | INC-012, REP-001 |
| S-09 | La web no tiene modo offline; las solicitudes distintas de avisos (retardo e inasistencia) requieren conexión. | MAR-016, RNF-007 |
| S-10 | Biometría solo 1:1 (identificación previa por sesión, PIN o credencial) y solo en Fase 2 (D11); 1:N queda para el futuro. | VER-007 |
| S-11 | Trabajador facturable = relación laboral vigente al menos un día del mes. | PLT-003 |
| S-12 | Layouts de CONTPAQi y NOI construidos con documentación pública y validados con pilotos. | INT-003 |
| S-13 | Tamaño a 3 años: 1,500 tenants y 300,000 trabajadores activos (sección 9). | RNF-005/006 |
| S-14 | Prueba gratuita de 14 días con hasta 25 trabajadores. | PLT-001 |
| S-15 | **Resuelto por D20:** **MVP núcleo de cumplimiento** (ADM básico, MAR, VER con GPS/QR/web/selfie-evidencia, COR con resumen semanal, AUT, reportes básicos) primero; incidencias, vacaciones, ausencias y horas extra completas después. Sigue siendo un riesgo de tiempo de salida al mercado. | 6.1, 10-plan |
| S-16 | MVP solo en es-MX. | RNF-015 |
| S-17 | Todo trabajador tiene un centro de adscripción físico (también remotos y viajeros). | O-2, AUT-001 |

### 10.2 Preguntas abiertas (requieren decisión del dueño del producto)
| # | Pregunta | Opciones / recomendación | Bloquea |
|---|---|---|---|
| PA-01 | ¿Se permite la **aceptación tácita** de correcciones si el trabajador no responde en N días? | **Resuelta por D14:** no hay aceptación tácita; resolución por el empleador marcada como disputa. | — |
| PA-02 | ¿Cuál es el **contenido mínimo del convenio** y basta la aceptación electrónica individual, o debe constar también en contrato, CCT o reglamento interior? ¿Se requiere e.firma en algún caso? | Parcialmente resuelta: no aceptar **no bloquea** el marcaje (D15); contenido mínimo en NRM-015. Sigue abierto si basta la aceptación electrónica: recomendado aceptación electrónica individual + cláusula en contrato/reglamento, con plantilla validada por un abogado laboralista. | ADM-013 |
| PA-03 | **Precio:** ¿plan gratuito permanente para ≤ 10 trabajadores (competir con Runa GO y Jibble) o solo prueba de 14 días? ¿Se confirma la tabla de S-01? | Recomendado: prueba + plan Esencial con mínimo bajo; evaluar el gratuito después del piloto. | PLT-001/002 |
| PA-04 | **Proveedor de verificación facial:** ¿servicio en la nube (p. ej., Azure AI Face, sujeto a aprobación de acceso limitado y posiblemente fuera de Mexico Central) o SDK en el dispositivo? ¿Se retienen selfies? | **Resuelta por D11 y D27:** MVP solo selfie-evidencia (retención 90 días, configurable 30–180); Fase 2 con Azure AI Face 1:1 + liveness (iniciar solicitud de Acceso Limitado; residencia según D12/D22, ADR-007). | — |
| PA-05 | **Fecha y alcance del MVP núcleo** frente al 1-ene-2027 (S-15): ¿se ofrece piloto con un subconjunto o se espera al MVP completo? | **Resuelta por D20:** MVP núcleo de cumplimiento primero. | — |
| PA-06 | ¿Se adelanta la **integración con relojes biométricos de terceros** (hoy "Futuro") por demanda de plantas con huella instalada? | Validar con 5–10 prospectos del segmento S3. | INT-008 |
| PA-07 | Viajeros **sin viaje registrado**: ¿hora base (propuesto) o la del lugar donde marcan? | Recomendado: base + aviso para registrar el viaje. | MOD-009 |
| PA-08 | ¿Se ofrecerá **compensación de horas extra con tiempo libre** (banco de horas)? | Requiere validación legal; propuesto como "Futuro". | HEX |
| PA-09 | ¿Se soporta que N retardos equivalgan a una falta, como regla automática? | Propuesto: solo alerta informativa (INC-013, Fase 2). | INC-013 |
| PA-10 | ¿Se atienden en el MVP los **regímenes especiales** (autotransporte, trabajadores del hogar, campo)? | **Resuelta por D19:** solo con políticas configurables y la bandera de "trabajador exceptuado", sin lógica específica. | — |
| PA-11 | ¿Cómo se computa el **tiempo de traslado** de viajeros (¿es jornada?)? | Modelado en 03 RN-148 como política configurable (por defecto computa el traslado ordenado); requiere validación legal (03 §15). | MOD-005 |
| PA-12 | Cuando un tenant está suspendido por falta de pago, ¿se bloquea el marcaje (eso afecta el cumplimiento del cliente)? | Propuesto: marcaje permitido durante la gracia y bloqueado en suspensión, con aviso. | PLT-005 |

