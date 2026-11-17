# 01 — Marco normativo y requisitos `NRM`

> **Estado editorial:** v0.4 — sigue la versión del README (historial de cambios en README §5) · **Fecha de corte de la investigación:** 13-nov-2026 · **Dueño:** análisis legal-técnico. Si este documento contradice al `README.md` (D1–D52), prevalece el README.
> **Alcance:** Ley Federal del Trabajo (LFT) tras la reforma de reducción de jornada (DOF 1-may-2026), NOM-037-STPS-2023, NOM-151-SCFI-2016, Ley del Seguro Social (LSS) en lo que toca a ausencias y conservación, y estado de las disposiciones de la STPS sobre el registro electrónico.
> **Aviso:** documento de análisis para diseño de software; no sustituye la opinión de un abogado laboralista. Las citas textuales de ley provienen del decreto y del texto vigente publicados por la Cámara de Diputados [F1][F2]. Las fuentes secundarias se parafrasean. Las referencias `[F#]` remiten a la sección 8.

---

## 1. Resumen ejecutivo

1. Desde el 1-may-2026 el art. 132 fr. XXXIV LFT obliga a **registrar electrónicamente la jornada de cada persona trabajadora (inicio y fin) y entregarla a la autoridad cuando la requiera**; las disposiciones de la STPS que definan ámbito y excepciones entran en vigor el **1-ene-2027** (transitorio quinto) [F1].
2. El registro **hace prueba plena solo si se acredita que fue acordado** entre trabajador y empleador → el sistema debe producir evidencia del acuerdo y de la integridad (inmutabilidad, trazabilidad de correcciones) [F1][F8].
3. Multa de **250 a 5,000 UMA** (art. 994 fr. IV Bis); el art. 992 dispone que "se impondrá sanción por cada uno de los trabajadores afectados" cuando un solo acto u omisión afecte a varios, y que en reincidencia (mismo precepto dentro de 2 años) "se duplicará la multa impuesta por la infracción anterior"; con UMA 2026 ($117.31) equivale a $29,327.50–$586,550 por trabajador afectado [F2][F19]. Cómo aplicará la autoridad el criterio "por trabajador" a la fr. XXXIV no está probado: **requiere validación de abogado** (03 §18, VL-09).
4. **Al 13-nov-2026 la STPS no ha publicado las disposiciones** (verificado con notas del 11-nov-2026 [F40][F41]; la prensa reporta que la STPS prevé publicarlas en la primera quincena de diciembre de 2026 [F42]) [F11][F12][F13]. Lo declarado: sin tecnología obligatoria, adopción escalonada priorizando grandes y medianas empresas, flexibilidad para micro y pequeñas, posibles exenciones totales/parciales, fiscalización cruzando horas extra con CFDI de nómina [F9][F10]. Todo esto se modela como **parámetro versionado**, no como regla fija.
5. Jornada máxima semanal: **48 h (2026) → 46 (2027) → 44 (2028) → 42 (2029) → 40 (2030)**; límites diarios sin cambio (8/7/7.5 h) [F1][F2].
6. Horas extra (nuevo art. 66/68): hasta 4 h/día en máximo 4 días; tope semanal de horas **dobles** gradual **9 (2026–2027) → 10 → 11 → 12 (2030)**; exceso **triple** con máximo 4 h/semana; ordinaria + extra ≤ **12 h diarias** [F1].
7. El art. 784 fr. VIII (carga de la prueba del patrón sobre jornada) **no se reformó** y sigue refiriéndose a extra que "no exceda de nueve horas semanales" → desalineación con el nuevo tope [F2].
8. Conservación mínima laboral de controles de asistencia: último año de la relación + 1 año tras su terminación (art. 804, verificado en el texto vigente); el sistema usa por defecto **5 años después de la baja** (D17; LSS art. 15 fr. II exige 5 años para registros de días trabajados y salarios) [F2][F32].
9. Retardos, tolerancias y descuentos **no están regulados** por la LFT: son política de cada empresa vía reglamento interior (arts. 422–425); multas prohibidas (art. 107); suspensión disciplinaria ≤ 8 días con audiencia (art. 423 fr. X) [F2].
10. Teletrabajo (>40 % del tiempo): desconexión obligatoria, supervisión proporcional, cámaras/micrófonos solo excepcionalmente (arts. 330-A a 330-K) y política escrita (NOM-037) [F2][F20].

---

## 2. Línea de tiempo normativa

| Fecha | Hecho | Efecto para el sistema | Fuente |
|---|---|---|---|
| 27-dic-2022 / 1-ene-2023 | DOF y vigencia de "vacaciones dignas" (arts. 76, 78) | Tabla de vacaciones vigente (12 días el 1er año) | [F26] |
| 8-jun-2023 / 5-dic-2023 | DOF y vigencia de NOM-037-STPS-2023 (teletrabajo; 180 días naturales, transitorio primero; confirmado por [F43]) | Listado de teletrabajadores, política de desconexión | [F20][F22][F43] |
| 30-sep-2024 | Art. 74 fr. VII: 1-oct cada seis años por transmisión del Ejecutivo Federal | Festivo condicional en calendario (próximo: 1-oct-2030) | [F2][F3] |
| 19-dic-2024 / 17-jun-2025 | "Ley Silla" (asientos y descansos periódicos en comercio/servicios) | Pausas configurables; no afecta el cómputo de jornada | [F36] |
| 24-dic-2024 | Reforma de plataformas digitales (arts. 291-A y ss.) | Régimen especial (registro de horas y tiempos de espera) | [F2][F3] |
| 1-feb-2026 | UMA 2026 = $117.31 diaria | Parámetro para estimar exposición a multas | [F19] |
| 3-mar-2026 | DOF reforma constitucional art. 123-A fr. IV y XI (40 h) | Fundamento constitucional | [F4] |
| **1-may-2026** | **DOF (vespertina) y entrada en vigor** del decreto que reforma arts. 58, 59, 61, 66, 67, 68, 69, 71, 132 (fr. XXXIV), 994 (fr. IV Bis) | Nuevo régimen de horas extra; obligación de registro | [F1] |
| 1-may a 31-dic-2026 | Periodo de ajuste (transitorio tercero) | Ventana de implementación y piloto | [F1] |
| 28-may / 3-jun-2026 | STPS (Unidad de Trabajo Digno) anuncia adopción escalonada, sin especificación técnica, disposiciones "para el otoño" | Diseño parametrizable | [F9] |
| oct-2026 | Fecha anticipada por prensa para los lineamientos; **no se cumplió** | — | [F10] |
| 21-oct-2026 | Titular de la Secretaría del Trabajo de Jalisco anticipa DOF en la 1ª quincena de diciembre, reglas especiales para minería, agricultura y petróleo y posible periodo de gracia de hasta 60 días (reportado por fuente secundaria; **no verificado** en fuente primaria). El Economista (21-oct) reporta la misma previsión de publicación y un periodo de adaptación de 30 a 60 días, no definitivo | Prever exenciones sectoriales y prórrogas | [F12][F42] |
| 11-nov-2026 | Notas de prensa confirman que las reglas siguen sin aparecer en el DOF y que su publicación es "próxima" | — | [F40][F41] |
| 13-nov-2026 | **Corte:** disposiciones STPS no publicadas | — | [F11][F13][F40][F41] |
| **1-ene-2027** | Jornada máx. 46 h; entran en vigor las disposiciones STPS del art. 132 fr. XXXIV (transitorio quinto) | Exigibilidad del registro (sujeta a gradualidad STPS) | [F1] |
| 6-jun-2027 | Primer domingo de junio: jornada electoral federal ordinaria (art. 74 fr. IX remite a leyes electorales; fecha calculada, verificar calendario INE) | Festivo electoral configurable | [F2] |
| 1-ene-2028 / 2029 / 2030 | Jornada máx. 44 / 42 / 40 h; tope extra dobles 10 / 11 / 12 h | Versiones de política legal | [F1] |
| 1-oct-2030 | Descanso obligatorio por transmisión del Ejecutivo Federal | Festivo condicional | [F2] |

---

## 3. Marco por tema

### 3.1 Reforma LFT del 1-may-2026 (reducción de jornada)

**Qué dice la norma** — Decreto publicado en el DOF el 1-may-2026, edición vespertina; reforma 52 de la LFT [F1][F3].

| Artículo | Texto vigente (resumen; literal entre comillas) | Cambio relevante |
|---|---|---|
| 58 | "Jornada de trabajo es el tiempo durante el cual el trabajador está a disposición del patrón para prestar su trabajo." Se adiciona: "Esta podrá ser distribuida de común acuerdo por las personas empleadoras y trabajadoras." | Distribución por acuerdo (sustituye el antiguo 2º párrafo del art. 59 sobre el "reposo del sábado") |
| 59 | "La duración máxima de la jornada ordinaria de trabajo será de cuarenta horas semanales." | 48 → 40 h, gradual (transitorio 2º) |
| 61 | "La duración de la jornada diaria será de ocho horas la diurna, siete la nocturna y siete horas y media la mixta." | Sin cambio material |
| 66 | Prolongación por circunstancias extraordinarias, pagada "un cien por ciento más"; "no excederá de doce horas en una semana, las cuales podrán distribuirse en hasta cuatro horas diarias, en un máximo de cuatro días en ese periodo." | Antes: 3 h diarias, 3 veces por semana (9 h) |
| 67 | Se deroga el 2º párrafo (pago doble, trasladado al art. 66); subsiste el pago sencillo de la prolongación por siniestro (art. 65) | — |
| 68 | El exceso sobre el art. 66 "no podrá ser mayor de cuatro horas a la semana" y se paga "un doscientos por ciento más"; "La suma de las jornadas ordinaria y extraordinaria, en ningún caso podrá ser mayor a doce horas diarias." | Nuevo tope de triples y tope diario absoluto |
| 69 | "Por cada seis días de trabajo se deberá otorgar, por lo menos, un día de descanso con goce de salario íntegro." | Redacción; sin cambio material |
| 71 | Prima dominical "de un veinticinco por ciento, por lo menos, sobre el salario de los días ordinarios de trabajo." | Redacción incluyente |
| 132 fr. XXXIV | Ver texto literal abajo | **Nueva obligación** |
| 994 fr. IV Bis | Ver texto literal abajo | **Nueva multa** |

No se reformaron los arts. 60, 63, 64, 65, 784 ni 804 [F1].

**Art. 132 fr. XXXIV (literal)** [F1]:
> "XXXIV. Registrar de manera electrónica la jornada laboral de cada persona trabajadora, incluyendo el horario de inicio y finalización; así como proporcionarlo a la autoridad cuando se le requiera.
> La Secretaría del Trabajo y Previsión Social expedirá las disposiciones de carácter general que determinen el ámbito de aplicación y excepción a la obligación establecida en el párrafo que antecede.
> El contenido del registro electrónico hará prueba plena si se acredita que fue acordado entre la persona trabajadora y empleadora."

**Art. 994 fr. IV Bis (literal)** [F1]:
> "IV Bis. De 250 a 5000 Unidades de Medida y Actualización, a la persona empleadora obligada que incumpla con lo dispuesto por la fracción XXXIV del artículo 132 de esta Ley."

**Transitorios** [F1]:

| Transitorio | Contenido |
|---|---|
| Primero | Vigencia el día de su publicación (1-may-2026) |
| Segundo | Jornada del art. 59 gradual "a partir del 1 de enero del año que corresponda": 2026 = 48 · 2027 = 46 · 2028 = 44 · 2029 = 42 · 2030 = 40 |
| Tercero | "El periodo que transcurra del 1 de mayo al 31 de diciembre de 2026 permitirá a las personas trabajadoras y empleadoras ajustar los procesos de trabajo" |
| Cuarto | Jornada extraordinaria del art. 66 gradual desde el 1-ene de cada año: 2026 = 9 · 2027 = 9 · 2028 = 10 · 2029 = 11 · 2030 = 12 (la tabla no expresa unidad; la doctrina la lee como tope **semanal** de horas dobles [F5][F6][F7]) |
| Quinto | "Las disposiciones de carácter general a que se refiere la fracción XXXIV del artículo 132 ... entrarán en vigor a partir del 1 de enero de 2027." |
| Sexto | La STPS instrumentará mecanismos para recopilar, procesar y evaluar datos de la implementación |
| Séptimo | "En ningún caso la reducción de la jornada laboral implicará la disminución de sueldos, salarios o prestaciones" |

**Interpretación práctica**
- La obligación de registro está en vigor desde el 1-may-2026, pero su exigibilidad práctica depende de las disposiciones STPS (vigentes desde 1-ene-2027) y de la gradualidad que estas fijen. La STPS ha dicho que no habrá "cascada" de inspecciones y que inspeccionará al final de las etapas de transición [F9].
- "Electrónico" no exige un dispositivo concreto; papel no cumple. "Inicio y finalización" es el contenido mínimo legal; descansos, extras e incidencias no son exigidos por el texto, pero son necesarios para probar arts. 63, 64, 66 y 784 [F15][F18].
- "Prueba plena" no hace inatacable el registro: el trabajador puede objetarlo; la ley exige acreditar el **acuerdo**. La doctrina recomienda documentar en contrato o convenio el medio, los datos, la forma de marcaje, el procedimiento de errores, la validación de correcciones, la conservación, el acceso del trabajador y los efectos probatorios [F8].
- El régimen nuevo de extras aplica desde el 1-may-2026 (4 h/día, 4 días/semana, 12 h/día) con tope semanal 9 h durante 2026–2027.

**Implicaciones para el sistema:** registro inicio/fin por persona y jornada (NRM-001); evidencia de acuerdo versionada (NRM-014/015); motor de políticas legales con vigencias (NRM-018); exportación para autoridad (NRM-057); parámetros STPS sin valor por defecto rígido (NRM-058).

### 3.2 Estado de las disposiciones generales de la STPS (al 13-nov-2026)

**Hecho verificado:** no se han publicado en el DOF; notas del 1, 3, 6 y 11 de noviembre de 2026 lo confirman [F11][F12][F13][F14][F40][F41]. La búsqueda del 13-nov-2026 no encontró publicación en el DOF ni anteproyecto público; la previsión reportada es la primera quincena de diciembre de 2026 [F42]. **Acción al publicarse:** cargar la versión STPS (NRM-058, RN-243) y revalidar este documento con un abogado (P-06).

| Fecha | Quién | Declaración (paráfrasis) | Fuente |
|---|---|---|---|
| 8-dic-2025 | Marath Bolaños (titular STPS) | El registro tendrá efecto disuasivo; 2026 será año de preparación | [F17] |
| 2-mar-2026 | Marath Bolaños | El registro "ya se implementa en muchos centros de trabajo"; corresponderá a la STPS dar "las características de la implementación" | [F16] |
| 28-may-2026 (publ. 3-jun) | Alejandro Salafranca (Unidad de Trabajo Digno, STPS) | Adopción paulatina en 4 años, lineamientos escalonados priorizando **grandes y medianas**; **sin especificaciones técnicas, de formato ni de número de campos**; algunas unidades exentas total o parcialmente o incorporadas por etapas; inspección federal/local con lineamientos federales; cruce remoto y masivo de horas extra con timbrado de nómina (SAT), similar a la vigilancia de PTU; disposiciones listas "para el otoño" | [F9] |
| sep-2026 | Salafranca (reportado) | Flexibilidad para micro y pequeñas sin infraestructura; no se exigirá reloj, biometría, app gubernamental ni geolocalización; el registro debe ser electrónico, trazable y verificable | [F10] |
| 28-sep-2026 | Marath Bolaños | Reitera obligación y prueba plena; sin fecha de lineamientos | [F37] |
| 21-oct-2026 | Ricardo Barbosa (Sría. del Trabajo de Jalisco, foro) | DOF en la 1ª quincena de diciembre; reglas especiales minería/agricultura/petróleo; posible gracia de hasta 60 días (**fuente secundaria, no verificado**) | [F12] |
| 21-oct-2026 (citado el 29-oct) | El Economista (citado por un despacho) | La STPS prevé publicar en la 1ª quincena de diciembre; periodo de adaptación de 30 a 60 días, no definitivo | [F42] |
| 11-nov-2026 | Prensa nacional y regional | Las reglas siguen sin aparecer en el DOF; la STPS anticipó flexibilidad y plazos diferenciados para micro y pequeñas | [F40][F41] |

**Lo que NO se sabe (no inventar):** lista de excepciones; umbrales por tamaño (número de trabajadores) y fechas por etapa; si se exigirán campos mínimos (descansos, extras, geolocalización), formato o plazo de entrega a la autoridad; tratamiento de confianza/directivos, teletrabajo, horarios flexibles y trabajo por objetivos; forma de acreditar el "acuerdo"; plazo de conservación propio.

**Cómo debe diseñarse el sistema para absorberlas** (todo en el módulo de políticas legales versionadas, ver §5):
- `stps_rules_version`: referencia al instrumento (DOF, fecha) o `null` mientras no exista.
- Exigibilidad por tenant: `registration_mandatory_from` calculada a partir de `company_size_band`, sector (SCIAN) y entidad/competencia federal o local, con valor por defecto **1-ene-2027** (SUPUESTO conservador).
- Exenciones por trabajador/puesto/centro con campo obligatorio `legal_basis` (no se permite exentar sin fundamento capturado).
- Catálogo de **campos mínimos** del registro configurable (permitir que la STPS añada campos sin migración destructiva: atributos extensibles por versión).
- Plantillas de exportación versionadas (formato de entrega STPS cuando exista; mientras, CSV/XLSX/PDF + manifiesto de integridad).
- Periodo de gracia configurable por versión.

### 3.3 Jornada, descansos y días de descanso obligatorio

**Qué dice la norma** [F1][F2]:
- **Tipos (art. 60):** diurna 06:00–20:00; nocturna 20:00–06:00; mixta comprende ambas "siempre que el período nocturno sea menor de tres horas y media, pues si comprende tres y media o más, se reputará jornada nocturna."
- **Límites diarios (art. 61):** 8 h diurna, 7 h nocturna, 7.5 h mixta. **Semanal (art. 59 + T2):** 48/46/44/42/40 h según año.
- **Distribución (art. 58 2º párr.):** por común acuerdo.
- **Descanso en jornada continua (art. 63):** "un descanso de media hora, por lo menos."
- **Reposo/comida sin poder salir (art. 64):** "el tiempo correspondiente le será computado como tiempo efectivo de la jornada de trabajo."
- **Jornada inhumana (art. 5 fr. III):** nula la "notoriamente excesiva".
- **Descanso semanal (art. 69):** ≥1 día con salario íntegro por cada 6 trabajados; se procurará que sea domingo (art. 71); en labores continuas, días fijados de común acuerdo (art. 70).
- **Prima dominical (art. 71):** ≥ 25 % sobre el salario de los días ordinarios.
- **Trabajo en día de descanso semanal (art. 73):** no obligatorio; si se presta, salario doble por el servicio "independientemente del salario que le corresponda por el descanso".
- **Días de descanso obligatorio (art. 74):** 1-ene; primer lunes de febrero (5-feb); tercer lunes de marzo (21-mar); 1-may; 16-sep; tercer lunes de noviembre (20-nov); "El 1o. de octubre de cada seis años, cuando corresponda a la transmisión del Poder Ejecutivo Federal"; 25-dic; y "El que determinen las leyes federales y locales electorales, en el caso de elecciones ordinarias" para la jornada electoral.
- **Trabajo en descanso obligatorio (art. 75):** trabajadores y patrones determinan quiénes laboran (si no hay acuerdo, resuelve el Tribunal); se paga salario doble adicional al del descanso.
- **Menores:** <16 años, máx. 6 h diarias en periodos de hasta 3 h con reposos de ≥1 h (art. 177); <18 sin extras, domingos ni festivos (art. 178).
- **Ley Silla (art. 132 fr. V, vigencia 17-jun-2025):** asientos y descansos periódicos en comercio/servicios; no define duración de pausas [F36].

**Interpretación práctica**
- El **límite semanal efectivo** es el menor entre el tope anual (art. 59 + T2) y lo que permite el límite diario × días laborables (p. ej., nocturna 7 h × 6 = 42 h, que ya es inferior a 46 h en 2027 y a 44 h en 2028).
- La distribución por acuerdo permite, p. ej., 5 días; si un día rebasa el límite diario del art. 61, existe riesgo de que se reclame como extra. Hay una tesis aislada antigua (1989, reg. 227053) que no consideró extra las horas del sábado redistribuidas, pero se dictó bajo el texto anterior del art. 59 [F30]. Zona gris (§6).
- La media hora del art. 63 no se computa automáticamente como trabajada salvo que el trabajador no pueda salir (art. 64). Para jornada discontinua, el trabajador debe probar que el descanso estuvo a disposición del patrón (tesis I.11o.T.22 L, reg. 2020901) [F29].
- Festivos variables (lunes) y condicionales (1-oct sexenal, jornada electoral) requieren reglas de calendario, no fechas fijas.

**Implicaciones para el sistema:** clasificación automática del tipo de jornada por tramo horario; límite diario y semanal efectivo por día con su versión legal; configuración de "jornada continua/discontinua" y de "puede salir en comida"; calendario de festivos con reglas (n-ésimo lunes, sexenal, electoral por entidad) y vigencia; alertas de 7º día consecutivo, trabajo dominical y trabajo en descanso u obligatorio (insumo para nómina).

### 3.4 Horas extra

**Qué dice la norma** [F1][F2]:
- Arts. 66 y 68 (texto en §3.1). Pago: dobles (100 % adicional) dentro del tope; triples (200 % adicional) en el exceso, máximo 4 h/semana; total ≤ 12 h/día.
- Tope semanal de dobles por año (T4): 9 (2026), 9 (2027), 10 (2028), 11 (2029), 12 (2030).
- Siniestro o riesgo inminente (art. 65): prolongación "por el tiempo estrictamente indispensable", pagada como hora ordinaria (art. 67).
- Prohibidas para menores de 18 (art. 5 fr. IV; art. 178: si se violan, pago con 200 % más). Prohibidas para mujeres embarazadas o en lactancia cuando pongan en peligro su salud o la del producto (art. 166).
- El trabajador no está obligado a laborar más tiempo del permitido (art. 68, 1er párr.).
- **Art. 784 fr. VIII (no reformado):** el patrón prueba la "Jornada de trabajo ordinaria y extraordinaria, cuando ésta no exceda de nueve horas semanales;". Si no exhibe los controles que debe conservar, se presumen ciertos los hechos de la demanda (arts. 784 y 805).
- Jurisprudencia (contradicción de tesis 107/2018, 2ª Sala): los minutos laborados tras la jornada **son acumulables por semana** y se pagan por hora completa computada semanalmente [F31].

**Interpretación práctica**
- Ejemplo 2027 (diurna, semana de 46 h): hasta 9 h dobles (máx. 4 h/día, 4 días) + hasta 4 h triples; ningún día > 12 h totales. Lo que exceda es **ilegal** (multa), pero **debe registrarse y pagarse** igual: el registro nunca debe impedir capturar tiempo real.
- Las horas triples: la ley no dice si cuentan para el límite de 4 días; la STPS habló de 4 h triples semanales [F16][F7].
- El art. 784 deja al trabajador la carga de probar extras por encima de 9 h/semana; con topes de 10–12 h (2028–2030) la desalineación crecerá. El registro acordado es la defensa principal del patrón y también la prueba del trabajador.
- La STPS planea cruzar horas extra registradas con el CFDI de nómina [F9][F10]: en CFDI 1.2, la percepción tipo 019 exige el nodo `HorasExtra` (catálogo `c_TipoHoras` del SAT) [F35].

**Implicaciones para el sistema:** cómputo semanal (no diario) con acumulación de minutos; clasificación dobles/triples/exceso ilegal con la versión legal aplicable; autorización previa configurable sin bloquear el registro de tiempo real; alertas por menores, embarazo/lactancia; exportación semanal de extras compatible con CFDI de nómina.

### 3.5 Vacaciones

**Qué dice la norma** [F2][F26]:
- **Art. 76:** con más de un año de servicios, periodo anual pagado "que en ningún caso podrá ser inferior a doce días laborables", +2 días laborables por año hasta 20; "A partir del sexto año, el periodo de vacaciones aumentará en dos días por cada cinco de servicios."
- **Art. 78:** "la persona trabajadora disfrutará de doce días de vacaciones continuos, por lo menos. Dicho periodo, a potestad de la persona trabajadora podrá ser distribuido en la forma y tiempo que así lo requiera."
- **Art. 79:** no compensables con remuneración; si la relación termina antes del año, remuneración proporcional al tiempo de servicios.
- **Art. 80:** prima "no menor de veinticinco por ciento" sobre los salarios del periodo vacacional.
- **Art. 81:** concederlas "dentro de los seis meses siguientes" al cumplimiento del año; constancia anual con antigüedad, periodo de vacaciones y fecha de disfrute.
- **Art. 179:** menores de 18 años, ≥ 18 días laborables.
- Art. 784 fr. X y XI: el patrón prueba disfrute y pago de vacaciones y prima.
- Prescripción: 1 año desde que la obligación es exigible (art. 516); el demandado debe precisar desde cuándo fue exigible (tesis reg. 2024840, citada por [F27]).

**Tabla (art. 76, reforma 2023):**

| Años cumplidos | 1 | 2 | 3 | 4 | 5 | 6–10 | 11–15 | 16–20 | 21–25 | 26–30 | 31–35 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Días laborables | 12 | 14 | 16 | 18 | 20 | 22 | 24 | 26 | 28 | 30 | 32 |

(26–30 y 31–35 derivan de la regla "2 días por cada 5 años"; Littler publica hasta 21–25 [F26].)

**Interpretación práctica**
- "Días laborables": se descuentan según el calendario del trabajador (sus descansos y festivos no consumen saldo).
- Hay tensión entre art. 78 (potestad del trabajador sobre la distribución) y art. 81 (el patrón fija fecha en la constancia) [F26]: política configurable con flujo de solicitud-aprobación que respete el bloque de 12 días.
- Las mejoras contractuales (CCT, políticas) solo pueden subir la tabla legal.

**Implicaciones para el sistema:** saldo por aniversario con vencimiento de ventana de 6 meses; validación de bloque continuo; constancia anual generada y acusada por el trabajador; cálculo proporcional al término (insumo para finiquito); prima mínima 25 % como dato de exportación.

### 3.6 Ausencias y permisos legales

**Qué dice la norma** [F2][F24][F25]:

| Figura | Fundamento | Contenido | Quién paga |
|---|---|---|---|
| Maternidad | LFT 170 fr. II, III, V; LSS (ramo maternidad) | 6 semanas antes y 6 después del parto; hasta 4 semanas prenatales transferibles al posparto con autorización médica; posparto hasta 8 semanas si el hijo nace con discapacidad o requiere atención hospitalaria; prórroga si persiste la imposibilidad (50 % del salario hasta 60 días) | IMSS: subsidio 100 % (42 + 42 días) si cubre 30 semanas cotizadas en los 12 meses previos [F25]; si no, el patrón |
| Adopción (madre) | LFT 170 fr. II Bis | 6 semanas con goce de sueldo desde que recibe al infante | Patrón/IMSS según caso |
| Lactancia | LFT 170 fr. IV | Hasta 6 meses: dos reposos extraordinarios de media hora al día, o reducción de una hora de jornada previo acuerdo | Tiempo pagado (forma parte de la jornada) |
| Paternidad (nacimiento o adopción) | LFT 132 fr. XXVII Bis | "cinco días laborables con goce de sueldo" | Patrón |
| Licencia por hijo con cáncer | LFT 170 Bis, 42 fr. IX, 132 fr. XXIX Bis; LSS 140 Bis | Hijos < 16 años; licencias de hasta 28 días, máx. 364 días en 3 años, discontinuas; no simultánea para ambos padres | IMSS: 60 % del último salario registrado [F24] |
| Incapacidad por enfermedad general | LFT 42 fr. II; LSS | Suspensión de la relación; subsidio desde el 4º día | IMSS: 60 % [F25] |
| Incapacidad por riesgo de trabajo | LSS | Subsidio desde el primer día; requiere calificación "Sí de trabajo" (ST-7) | IMSS: 100 % [F25] |
| Voto, jurado, funciones electorales y censales | LFT 132 fr. IX | "el tiempo necesario" cuando deban cumplirse dentro de la jornada | Con goce |
| Comisiones sindicales o del Estado | LFT 132 fr. X | Permitir faltar; el tiempo perdido "podrá descontarse" salvo compensación con tiempo igual; el número de comisionados no debe perjudicar la operación | Según acuerdo |
| Cargos del art. 5º constitucional, arresto | LFT 42 fr. IV y V | Causas de suspensión temporal | Sin salario |
| Faltas injustificadas | LFT 47 fr. X; 135 fr. II; 134 fr. V | Rescisión sin responsabilidad con "más de tres faltas de asistencia en un período de treinta días" sin permiso o causa justificada; obligación del trabajador de dar aviso inmediato de causas justificadas | Sin salario (no es descuento del art. 110: no hay trabajo que retribuir, art. 82) |

Permisos no previstos por la LFT (luto, matrimonio, trámites, "permiso para llegar tarde", home office ocasional) son **prestaciones contractuales o de política** (CCT, reglamento, contrato).

**Interpretación práctica**
- Las incapacidades IMSS son documentos externos: el sistema registra folio, ramo, fechas y soporte; no las "aprueba" el jefe.
- Lactancia y reposos legales no son retardos ni salidas anticipadas.
- Art. 784 fr. III: el patrón prueba las faltas de asistencia → la falta debe estar soportada por el registro (ausencia de marcaje + clasificación + evidencia de aviso o de su ausencia).

**Implicaciones para el sistema:** catálogo de tipos de ausencia con atributos legales (fundamento, con/sin goce, pagador, si cuenta como tiempo de trabajo, si consume vacaciones, si genera antigüedad —p. ej., pre y posnatal sí, art. 170 fr. VII—), límites parametrizados y conteo en ventana móvil de 30 días para faltas.

### 3.7 Retardos y disciplina

**Qué dice la norma** [F2][F28]:
- **Reglamento interior de trabajo (RIT):** "conjunto de disposiciones obligatorias" (art. 422). Debe contener, entre otros, "Horas de entrada y salida de las personas trabajadoras, tiempo destinado para las comidas" y descansos (art. 423 fr. I), lugar y momento de inicio y término (fr. II), y disposiciones disciplinarias y su procedimiento: "La suspensión en el trabajo, como medida disciplinaria, no podrá exceder de ocho días", con derecho a ser oído antes de la sanción (fr. X).
- Se elabora por comisión mixta, se deposita ante el Centro Federal de Conciliación y Registro Laboral dentro de los 8 días siguientes a su firma, surte efectos desde su depósito y debe difundirse (arts. 424–425). Disposiciones contrarias a la ley no producen efecto (art. 424 fr. III).
- **Art. 107:** "Está prohibida la imposición de multas a los trabajadores, cualquiera que sea su causa o concepto."
- **Art. 110:** descuentos permitidos solo en supuestos tasados (deudas con el patrón, vivienda, INFONAVIT, cajas de ahorro, pensión alimenticia, cuotas sindicales, FONACOT); ninguno contempla retardos.
- **La LFT no regula** tolerancias, definición de "retardo", conversión de retardos en faltas ni "permisos para llegar tarde".

**Interpretación práctica**
- No pagar el tiempo efectivamente no laborado se sustenta en que el salario retribuye el trabajo (art. 82) y no es una "multa"; sí lo sería descontar más que el tiempo no trabajado (p. ej., "3 retardos = 1 día sin goce") salvo que se configure como **suspensión disciplinaria** prevista en un RIT depositado, ≤ 8 días y con audiencia previa [F28]. Opinión de IDC; no hay tesis citada.
- La tolerancia es política, pero debe ser coherente: si se tolera, el tiempo tolerado puede considerarse aceptado.

**Implicaciones para el sistema:** política de puntualidad **por empresa** (tolerancias, umbrales, consecuencias) vinculada a la versión del RIT (con fecha de depósito); el sistema calcula minutos no laborados y propone incidencias, pero no genera "multas"; las suspensiones exigen registro de audiencia (acta) y tope de 8 días.

### 3.8 Teletrabajo

**Qué dice la norma** [F2][F20][F21][F22]:
- **Art. 330-A:** forma de organización subordinada fuera del establecimiento; aplica si la relación se desarrolla "más del cuarenta por ciento del tiempo en el domicilio" del trabajador o el elegido por este; el trabajo ocasional o esporádico no es teletrabajo.
- **Art. 330-B:** contrato escrito con "duración y distribución de horarios, siempre que no excedan los máximos legales" y "Los mecanismos de contacto y supervisión entre las partes".
- **Art. 330-E:** obligaciones del patrón: equipo, costos, registro de insumos entregados (fr. IV), seguridad de la información (fr. V), "Respetar el derecho a la desconexión de las personas trabajadoras en la modalidad de teletrabajo" al término de la jornada (fr. VI), seguridad social, capacitación.
- **Art. 330-F fr. IV:** el trabajador debe "Atender y utilizar los mecanismos y sistemas operativos para la supervisión de sus actividades".
- **Art. 330-G:** cambio de modalidad voluntario y por escrito (salvo fuerza mayor); reversibilidad a presencial.
- **Art. 330-H:** igualdad de trato y perspectiva de género para conciliar vida personal y jornada.
- **Art. 330-I:** supervisión "proporcional a su objetivo", respetando la intimidad; "Solamente podrán utilizarse cámaras de video y micrófonos para supervisar el teletrabajo de manera extraordinaria", o cuando la naturaleza de las funciones lo requiera.
- **Art. 330-K:** la inspección verifica el registro de insumos y las obligaciones especiales.
- **NOM-037-STPS-2023:** listado actualizado de teletrabajadores (nombre, género, puesto, actividades, % de teletrabajo, contacto, domicilio y lugares acordados, centro de trabajo, equipo entregado); política escrita que incluya **desconexión** (fuera de jornada, días no laborables, vacaciones, permisos, licencias, comidas y lactancia; contacto solo por fuerza mayor justificada; en horarios flexibles, también en pausas acordadas), reversibilidad, privacidad y proporcionalidad de los controles; capacitación anual (parte de la jornada); lista de verificación de condiciones [F20][F21].

**Interpretación práctica**
- El art. 132 fr. XXXIV aplica igual a teletrabajadores. El registro inicio/fin es un mecanismo de supervisión proporcional, compatible con el art. 330-I si no implica vigilancia continua (cámara, micrófono, capturas, rastreo).
- La desconexión limita las **notificaciones** del sistema: recordatorios de checada solo dentro de ventanas acordadas.
- Según el resumen de [F20], la NOM usaría "al menos 40 %"; otra fuente secundaria [F43] cita la definición de la NOM como "más del 40% del tiempo de la jornada", igual que la LFT (art. 330-A, verificado). Para clasificar prevalece la ley: **más del 40 %**.

**Implicaciones para el sistema:** modalidad por trabajador con % y vigencia; evidencia de acuerdo de modalidad y de su cambio; motor de notificaciones con "horas silenciosas" derivadas de jornada, descansos, vacaciones y licencias; registro de contactos fuera de jornada con motivo (fuerza mayor) y cómputo como tiempo de trabajo; exportación del listado NOM-037; prohibición por diseño de cámara, micrófono o rastreo continuo para supervisión.

### 3.9 Trabajadores que viajan, de campo y trabajos especiales

**Qué dice la norma** [F2]:
- **Art. 58:** jornada = tiempo "a disposición del patrón". No hay regla expresa sobre tiempo de traslado; el trayecto domicilio–trabajo solo es relevante para riesgos de trabajo (accidente *in itinere*), no para jornada.
- **Agentes de comercio (arts. 285–291):** son trabajadores si su actividad es permanente; los artículos regulan comisiones, salario y rutas, **no la jornada** → aplica el régimen general.
- **Confianza (art. 9):** depende de las funciones, no del nombre del puesto. La LFT no los excluye de los límites de jornada; la doctrina sostiene que tienen derecho a horas extra cuando se prolonga su horario [F39], aunque no se localizó jurisprudencia vigente que lo confirme.
- **Plataformas digitales (arts. 291-A a 291-U):** tiempo efectivo desde la aceptación de la tarea hasta su conclusión (291-D); la persona define su tiempo sin horarios fijos (291-E); la plataforma debe "Establecer mecanismos para llevar registro de las horas trabajadas y tiempos de espera" y emitir recibos semanales con tiempo efectivo y de disponibilidad (291-K fr. II y III).
- **Trabajo del hogar (arts. 331–343):** quienes residen en el domicilio: descanso nocturno de 9 h consecutivas y 3 h entre actividades matutinas y vespertinas; el tiempo a disposición se considera extra (art. 333); descanso semanal de día y medio ininterrumpido, preferentemente sábado y domingo (art. 336).
- **Campo (arts. 279–284):** padrón y registro especial de temporales; constancia de días laborados y salarios al terminar la temporada (art. 280); obligación de observar descansos y límites de jornada (283 fr. XVI); no hay obligación específica de registro horario.
- **Autotransporte (arts. 256–264):** salario por día, viaje, boletos o kilómetros; no fija jornada propia en la LFT. Existe normativa sectorial de tiempos de conducción (no verificada en esta investigación).
- Las exenciones sectoriales al registro dependen de la STPS (se mencionaron minería, agricultura y petróleo [F12]).

**Interpretación práctica**
- Para vendedores y técnicos de campo, el inicio/fin debe poder marcarse fuera del centro (app con ubicación al checar). El tiempo de traslado entre clientes durante la jornada y los viajes ordenados por el patrón son, razonablemente, tiempo a disposición (SUPUESTO; zona gris).
- Trabajadores sin horario (directivos, viajeros con agenda propia) siguen sujetos al registro mientras la STPS no los exceptúe.

**Implicaciones para el sistema:** marcaje móvil offline con ubicación puntual; tipos de segmento (trabajo, traslado ordenado, espera, pernocta/disponibilidad) con política de cómputo configurable; regímenes especiales como perfiles con reglas propias (fase posterior); exenciones solo con fundamento.

### 3.10 Conservación de documentos y prueba

**Qué dice la norma** [F2][F23][F32]:
- **Art. 804:** el patrón debe conservar y exhibir en juicio: contratos (fr. I); nóminas o recibos (fr. II); **controles de asistencia, cuando se lleven en el centro de trabajo** (fr. III); comprobantes de PTU, vacaciones, aguinaldos, primas y pagos de seguridad social (fr. IV). Plazos: fr. I durante la relación y un año después; **fr. II a IV, durante el último año y un año después de extinguida la relación**.
- **Art. 805:** si no se exhiben, "establecerá la presunción de ser ciertos los hechos que el actor exprese en su demanda", salvo prueba en contrario. El art. 784 permite al Tribunal requerir esos documentos bajo el mismo apercibimiento.
- **Prueba electrónica (arts. 836-A a 836-D):** quien ofrece un documento digital aporta impresión y datos para localizarlo (836-C); el Tribunal designa peritos que verifican si la información está **íntegra e inalterada** y la ubican **en tiempo y espacio** entre emisor y destinatario (836-D fr. I); si el medio está en poder del oferente y no lo pone a disposición, la prueba se declara desierta (fr. II).
- **Art. 1006:** presentar documentos falsos se sanciona con prisión de 6 meses a 4 años y multa de 125 a 1,900 UMA.
- **LSS art. 15 fr. II:** registros con días trabajados y salarios, conservados **5 años** [F32].
- **Criterios judiciales:** tesis reg. 181716 (reloj electrónico conectado a sistema: sus constancias pueden acreditar la duración de la jornada si el trabajador aceptó el mecanismo, quienes lo programan las reconocen y se relacionan con otros elementos); tesis reg. 2021279 (documentos digitales se perfeccionan con medios acordes a su naturaleza) — ambas citadas por [F8]; texto íntegro no consultado.
- **NOM-151-SCFI-2016** (Secretaría de Economía; expedida el 9-ene-2017 según [F23]; día exacto de publicación en DOF no verificado): conservación de mensajes de datos para comerciantes (Código de Comercio arts. 33, 38, 49) mediante **constancia de conservación** RFC 3161 emitida por un Prestador de Servicios de Certificación (PSC) sobre el hash del mensaje; vigencia de al menos 10 años, refrendable. No es obligatoria para el registro laboral, pero es un estándar reconocido de integridad y fecha cierta.

**Interpretación práctica**
- El nuevo art. 132 fr. XXXIV hace obligatorio llevar el control; el plazo del art. 804 sigue siendo el mínimo laboral. Como las acciones prescriben en 1 año (art. 516) pero el IMSS y el SAT revisan 5 años, el sistema usa por defecto una retención de **5 años después de la baja** (D17), configurable por empresa y nunca menor al piso del art. 804.
- Prueba plena = registro acordado + integridad demostrable ante peritos (836-D): hash encadenado, bitácora, sello de tiempo de tercero y documentación técnica.
- El registro también es prueba contra el patrón: no debe permitir "limpiar" horas extra.

**Implicaciones para el sistema:** almacenamiento append-only; correcciones como eventos con aceptación; encadenamiento hash y sellado periódico (NOM-151 opcional); retención configurable con mínimo legal no reducible; exportación con manifiesto verificable; acceso del trabajador; documentación técnica para peritaje.

### 3.11 Inspección y sanciones

**Qué dice la norma** [F2][F33][F34]:
- **Art. 541:** los inspectores pueden visitar centros de trabajo "durante las horas de trabajo, diurno o nocturno, previa identificación" (fr. II) y "Exigir la presentación de libros, registros u otros documentos, a que obliguen las normas de trabajo" (fr. IV).
- **Reglamento General de Inspección del Trabajo y Aplicación de Sanciones** (DOF 17-jun-2014; reformado en agosto de 2022): la inspección puede ser presencial o "mediante el uso de las tecnologías de la información" y requerimientos documentales (art. 2 fr. III); las ordinarias requieren citatorio con al menos 24 h y la lista de documentos a exhibir (art. 29, texto 2014); las extraordinarias proceden sin aviso (quejas, accidentes, estrategias); el patrón debe dar acceso y documentación (art. 30); tras el acta, 5 días para observaciones y pruebas (art. 35).
- **Sanciones:** art. 994 fr. IV Bis (registro, 250–5,000 UMA); fr. I (arts. 61, 69, 76 y 77: 50–250 UMA); art. 1002 (residual: 50–5,000 UMA); art. 1004-A (negativa a la inspección: 250–5,000 UMA); art. 992 (verificado en el texto vigente): cuando un solo acto u omisión afecte a varios trabajadores, "se impondrá sanción por cada uno de los trabajadores afectados"; si un acto constituye varias infracciones, se sanciona cada una de manera independiente; "En todos los casos de reincidencia se duplicará la multa impuesta por la infracción anterior" (reincidencia = infracciones al mismo precepto dentro de los 2 años siguientes al acta de la anterior). La graduación (gravedad, capacidad económica) sigue el Reglamento General de Inspección [F33].
- La STPS inspecciona empresas de competencia federal y las autoridades locales las de competencia local, todas con lineamientos federales; prevé auditoría remota cruzando horas extra registradas con el timbrado de nómina [F9][F10].

**Interpretación práctica:** no hay formato ni plazo legal específico para entregar el registro; en visitas ordinarias el citatorio da ~24 h, en extraordinarias se exige en el momento. El sistema debe generar la exportación **al momento** y por cualquier rango, centro o trabajador.

**Implicaciones para el sistema:** exportación inmediata y autoverificable; reporte de conciliación horas extra registradas vs. pagadas; tablero de cumplimiento (alertas abiertas de límites, faltantes, correcciones pendientes); usuario auditor de solo lectura y tiempo limitado.

---

## 4. Catálogo de requisitos normativos `NRM`

Convenciones: **Prior.** = MVP / Fase 2 / Futuro. "Política legal" = valor del módulo de políticas legales versionadas (§5). "Política de empresa" = valor configurable por tenant que solo puede **mejorar** el mínimo legal. Los requisitos funcionales (`RF-*`) que los implementen deben trazarse a estos IDs.

### 4.A Registro de jornada

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prior. |
|---|---|---|---|---|---|
| NRM-001 | Registro de inicio y fin | Registrar electrónicamente, por persona trabajadora y por jornada, la hora de inicio y la de finalización. | LFT 132 fr. XXXIV | Dado un trabajador activo, cuando marca entrada y salida, entonces existe un registro con ID de persona, fecha de jornada, timestamp de inicio y de fin, consultable por RH y por el trabajador. | MVP |
| NRM-002 | Cobertura universal y exenciones fundadas | Por defecto toda persona trabajadora queda sujeta al registro (incluidos confianza, directivos, remotos, viajeros). Una exención solo se activa con fundamento capturado (instrumento STPS, artículo, fecha) y vigencia. | 132 fr. XXXIV ("cada persona trabajadora"); art. 9 | Dado un alta, entonces `subject_to_registration = true`; cuando RH intenta exentar sin `legal_basis` y vigencia, entonces el sistema lo rechaza; las exenciones aparecen en la exportación. | MVP |
| NRM-003 | Segmentos y descansos | Una jornada admite varios segmentos (jornada discontinua, pausas) y el registro de inicio/fin de descansos, distinguiendo descanso libre de descanso computable (art. 64). | 58, 63, 64 | Dada una jornada con comida de 60 min marcada, cuando la política indica "puede salir", entonces no se computa; cuando indica "no puede salir", entonces se computa como tiempo efectivo. | MVP |
| NRM-004 | Marca de tiempo confiable | Cada marcaje guarda hora del servidor (UTC), hora del dispositivo, zona horaria IANA del centro o trabajador y desfase; los marcajes offline conservan la hora del dispositivo y la de recepción; se detectan desfases de reloj. | 132 fr. XXXIV; 836-D fr. I (ubicación en tiempo) | Dado un marcaje offline sincronizado 3 h después, entonces conserva ambos timestamps y la marca `offline=true`; cuando el desfase dispositivo-servidor supera el umbral configurado, entonces se genera alerta de revisión. | MVP |
| NRM-005 | Autoría y medio del marcaje | Cada marcaje registra quién lo originó (trabajador, kiosco, supervisor por excepción, integración), método de verificación usado (GPS/geocerca, QR, selfie, web/IP) y resultado. | 836-D; [F8] | Dado cualquier marcaje, entonces tiene `actor`, `channel`, `verification_method` y `verification_result` no nulos; un marcaje capturado por un tercero exige motivo. | MVP |
| NRM-006 | Jornada lógica nocturna | Una jornada que cruza la medianoche se asigna a una única jornada lógica (la del inicio, salvo política distinta) para cómputos diarios y semanales. | 60, 61 | Dado inicio 22:00 y fin 05:00, entonces se crea una sola jornada de 7 h clasificada como nocturna con fecha lógica del inicio. | MVP |
| NRM-007 | Marcajes faltantes | Detectar jornadas sin inicio o sin fin, o con secuencia inválida, y abrir una incidencia de regularización; nunca autocompletar en silencio. | 132 fr. XXXIV; 784, 804 | Dado un inicio sin fin al cierre de la ventana configurada, entonces se crea incidencia "fin faltante" asignada al trabajador y su jefe; cualquier cierre se registra como corrección (NRM-010). | MVP |
| NRM-008 | Acceso del trabajador | El trabajador consulta y descarga sus registros, correcciones y totales (día, semana, mes) en cualquier momento. | 132 fr. XXXIV (acuerdo); [F8][F14] | Dado un trabajador autenticado, cuando solicita su historial de un periodo, entonces obtiene vista y archivo descargable con los mismos datos que vería la autoridad. | MVP |

### 4.B Integridad, correcciones y valor probatorio

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prior. |
|---|---|---|---|---|---|
| NRM-009 | Originales inmutables | Los marcajes originales son de solo inserción; no se editan ni borran (ni por RH ni por soporte de plataforma). | 836-D fr. I; 1006 | Dado un marcaje guardado, cuando cualquier rol intenta modificarlo o borrarlo vía API o BD de aplicación, entonces la operación se rechaza y se registra el intento. | MVP |
| NRM-010 | Correcciones con aceptación | Toda corrección es un evento nuevo que referencia el original, con valor propuesto, motivo, autor, fecha y estado (propuesta, aceptada, rechazada, impuesta con constancia de desacuerdo). La corrección iniciada por el patrón requiere aceptación del trabajador para considerarse "acordada". | 132 fr. XXXIV (acordado); 784 | Dada una corrección propuesta por RH, entonces el trabajador recibe notificación y puede aceptar o rechazar; los reportes muestran valor original y vigente; un rechazo queda visible en la exportación. | MVP |
| NRM-011 | Bitácora de auditoría | Bitácora inmutable de cambios en registros, políticas, horarios, calendarios, roles y exenciones (quién, qué, cuándo, desde dónde, antes/después). | 836-D | Dado un cambio de política de tolerancia, entonces la bitácora contiene versión anterior y nueva, autor y timestamp, y es exportable. | MVP |
| NRM-012 | Encadenamiento e integridad verificable | Los eventos de registro se encadenan por hash por tenant/periodo; se calcula un resumen (raíz) por día; la exportación incluye los hashes y un verificador reproducible. | 836-D fr. I; NOM-151 (referencia) | Dado un periodo exportado, cuando un tercero recalcula los hashes con el procedimiento documentado, entonces coinciden; si se altera un registro, la verificación falla indicando el punto de ruptura. | MVP |
| NRM-013 | Sello de tiempo de tercero (NOM-151) | Obtener constancia de conservación RFC 3161 de un PSC acreditado sobre la raíz diaria (o semanal) y guardarla con la exportación. | NOM-151-SCFI-2016; CCom 49 | Dado el cierre diario, entonces existe una constancia válida del PSC asociada a la raíz del día, verificable con el certificado del PSC. | Fase 2 |
| NRM-014 | Evidencia del acuerdo de registro | Registrar la aceptación del trabajador al documento de acuerdo de registro: versión y hash del documento, fecha-hora, medio (firma electrónica, aceptación en app, firma autógrafa digitalizada), dispositivo/IP; re-aceptación al cambiar la versión; también referencia a CCT/RIT/contrato si el acuerdo es colectivo o contractual. | 132 fr. XXXIV | Dado un trabajador sin acuerdo vigente, entonces el sistema lo señala en el tablero y en la exportación; cuando acepta, se guarda la evidencia; cuando cambia la versión, su estado pasa a "pendiente de re-aceptación". | MVP |
| NRM-015 | Contenido mínimo del acuerdo | Plantilla editable que incluya: medio electrónico, datos que se registran, forma de marcaje por modalidad, procedimiento para errores/omisiones, validación de correcciones, conservación, acceso del trabajador y efectos probatorios. | 132 fr. XXXIV; [F8][F18] | Dada una plantilla, cuando falta alguna de las secciones obligatorias, entonces no puede publicarse para aceptación. | MVP |
| NRM-016 | Acuse periódico del resumen | Resumen **semanal** de jornada y extras que el trabajador confirma u objeta; **activo por defecto** y configurable por empresa (D21). Se genera dentro de las 24 h posteriores al cierre de la semana laboral; 5 días naturales para responder; una objeción crea un solo caso para RH (D29, D37); sin aceptación tácita (D14). | 132 fr. XXXIV (acordado); 784, 804 | Dado el cierre de la semana laboral, entonces en ≤ 24 h el trabajador recibe su resumen; la confirmación u objeción queda registrada y ligada a los hashes de la semana; sin respuesta en 5 días naturales queda "sin respuesta". | MVP |
| NRM-017 | Documentación técnica para peritaje | Documento versionado que explique cómo se generan, protegen, corrigen y exportan los registros, y cómo verificar su integridad. | 836-D; [F8][F38] | Dada una versión de la plataforma, entonces existe su documento técnico descargable por el tenant, con el procedimiento de verificación de NRM-012. | Fase 2 |

### 4.C Jornada y políticas legales

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prior. |
|---|---|---|---|---|---|
| NRM-018 | Políticas legales versionadas | Todo límite legal es un parámetro con `valid_from`/`valid_to`, fundamento y fuente; los cálculos usan la versión vigente en la fecha de la jornada; los recálculos históricos reproducen el resultado original. | T2, T4; 18 (interpretación favorable) | Dada una jornada del 31-dic-2026 y otra del 4-ene-2027, entonces se evalúan con 48 h y 46 h respectivamente; cambiar un parámetro futuro no altera cómputos cerrados. | MVP |
| NRM-019 | Tipo de jornada | Clasificar cada jornada en diurna, nocturna o mixta según tramos horarios (umbral nocturno de 3.5 h en mixta). | 60, 61 | Dado 15:00–22:30 (2.5 h nocturnas), entonces es mixta (límite 7.5 h); dado 17:00–00:30 (4.5 h nocturnas), entonces es nocturna (límite 7 h). | MVP |
| NRM-020 | Límites diario y semanal efectivos | Evaluar por día el límite del art. 61 y por semana el menor entre el tope anual y lo pactado; marcar exceso como tiempo extraordinario a clasificar. | 59, 61, T2 | Dada una semana de 2027 con 47 h ordinarias registradas, entonces 1 h se marca como excedente del límite semanal; dado un día diurno de 9 h sin acuerdo de distribución, entonces 1 h se marca como excedente diario. | MVP |
| NRM-021 | Distribución acordada | Registrar el acuerdo de distribución semanal (días y horas por día) con evidencia y vigencia; si un día pactado supera el límite diario del art. 61, mostrar advertencia de riesgo. | 58 2º párr.; tesis 227053 | Dado un horario 5×9.2 h en 2027, cuando se guarda, entonces exige evidencia de acuerdo y muestra advertencia "excede límite diario art. 61". | MVP |
| NRM-022 | Descanso intrajornada | Configurar descanso mínimo de 30 min en jornada continua y si es computable; alertar si no se registró el descanso. | 63, 64 | Dada una jornada continua de 8 h sin descanso registrado, entonces se genera alerta de descanso no registrado. | MVP |
| NRM-023 | Tope de 12 h diarias | Alertar cuando ordinaria + extra superen 12 h en una jornada lógica (registrar igualmente todo el tiempo). | 68 | Dada una jornada de 12 h 30 min, entonces se registra completa y se abre alerta de infracción con 30 min sobre el tope. | MVP |
| NRM-024 | Menores de edad | Con las fechas en que la persona cumple 16 y 18 años (no se guarda la fecha de nacimiento, D36): <16 años, jornada ≤ 6 h en periodos ≤ 3 h con reposo ≥ 1 h; <18, sin extras, domingos ni festivos; alertas preventivas en la programación y alertas de infracción en el registro. | 5 fr. IV, 177, 178 | Dado un trabajador de 17 años, cuando se le programa en domingo o con extra, entonces la programación se bloquea; si aun así registra tiempo, se guarda y se alerta. | MVP |
| NRM-025 | Semana laboral y cambios de vigencia | Día de inicio de semana configurable por empresa; regla para semanas que cruzan un cambio de vigencia (p. ej., 28-dic-2026 a 3-ene-2027), por defecto la más favorable al trabajador. | 18; T2, T4 | Dada una semana que cruza el 1-ene-2027, entonces se aplica el límite configurado (por defecto 46 h) y el reporte indica la regla usada. | MVP |

### 4.D Horas extra

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prior. |
|---|---|---|---|---|---|
| NRM-026 | Autorización sin censura | Flujo opcional de solicitud/autorización previa de extra con motivo (circunstancia extraordinaria); el tiempo real se registra siempre, autorizado o no. | 66, 68; 784 | Dado tiempo extra sin autorización, entonces se registra, se computa y se marca "no autorizado" para revisión; nunca se descarta. | MVP |
| NRM-027 | Cómputo semanal acumulado | Acumular minutos excedentes por semana y convertirlos en horas completas para clasificación y pago, conservando el detalle de minutos. | CT 107/2018 [F31] | Dados 5 días con 25 min extra cada uno, entonces la semana reporta 2 h extra pagables y 5 min remanentes. | MVP |
| NRM-028 | Clasificación dobles/triples/exceso | Con la política del año: dobles hasta el tope semanal (9/9/10/11/12), triples hasta 4 h adicionales; lo que exceda se marca "exceso ilegal" (se paga como triple y se alerta). | 66, 68, T4 | Dada una semana de 2027 con 15 h extra, entonces 9 dobles, 4 triples y 2 "exceso ilegal" con alerta. | MVP |
| NRM-029 | Distribución diaria de extras | Alertar si hay más de 4 h extra en un día o extra en más de 4 días de la semana. | 66 | Dada extra en 5 días de una semana, entonces se genera alerta "más de 4 días con extra". | MVP |
| NRM-030 | Restricciones de extra por persona | Bloquear la autorización de extra y alertar el registro para menores de 18 y, cuando RH lo marque, para embarazo o lactancia con riesgo. | 5 fr. IV, 166, 178 | Dada una trabajadora con marca de protección activa, cuando un jefe intenta autorizar extra, entonces el sistema lo impide y deja constancia. | MVP |
| NRM-031 | Prolongación por siniestro | Tipo de tiempo "prolongación por siniestro o riesgo inminente" separado de la extra ordinaria, con motivo obligatorio. | 65, 67 | Dada una prolongación clasificada como siniestro, entonces no consume tope de extra y se exporta con su tipo. | MVP |
| NRM-032 | Exportación de extras a nómina | Exportar por trabajador y semana: horas dobles, triples, días con extra y tipo, compatible con el nodo `HorasExtra` de la percepción 019 del CFDI de nómina 1.2. | 66, 68; CFDI nómina [F35]; [F9] | Dado un periodo de nómina, entonces la exportación contiene por semana `Dias`, `TipoHoras` y `HorasExtra` conciliables con el registro. | MVP |

### 4.E Descanso semanal y días de descanso obligatorio

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prior. |
|---|---|---|---|---|---|
| NRM-033 | Descanso semanal | Asignar día(s) de descanso por trabajador; alertar al registrarse trabajo en el 7º día consecutivo. | 69, 70 | Dados 6 días consecutivos trabajados, cuando se registra un 7º, entonces se alerta y se marca "trabajo en descanso semanal". | MVP |
| NRM-034 | Trabajo dominical | Marcar toda jornada (o fracción, según política) laborada en domingo para prima dominical ≥ 25 %. | 71 | Dada una jornada en domingo, entonces la exportación a nómina incluye el indicador de prima dominical. | MVP |
| NRM-035 | Calendario de festivos | Calendario por año con reglas: fecha fija, n-ésimo lunes, 1-oct sexenal y jornada electoral (federal/local, por entidad); con vigencia y fundamento; festivos adicionales por CCT como política de empresa. | 74 | Dado 2027, entonces el calendario genera 1-ene, 1-feb, 15-mar, 1-may, 16-sep, 15-nov, 25-dic y permite activar 6-jun-2027 (electoral) por entidad. | MVP |
| NRM-036 | Trabajo en descanso u obligatorio | Marcar el trabajo en descanso semanal u obligatorio para pago doble adicional y registrar la designación/acuerdo de quién labora. | 73, 75 | Dado trabajo el 16-sep, entonces se marca "trabajo en día obligatorio" y se exige referencia a la designación. | MVP |

### 4.F Vacaciones

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prior. |
|---|---|---|---|---|---|
| NRM-037 | Tabla de vacaciones | Tabla legal versionada por antigüedad (12, 14, 16, 18, 20, luego +2 cada 5 años) y mínimo de 18 días para menores de 18; tablas de empresa solo si son iguales o superiores. | 76, 179 | Dado un trabajador que cumple 7 años, entonces su derecho es 22 días; cuando RH configura una tabla inferior a la legal, entonces se rechaza. | MVP |
| NRM-038 | Días laborables | Descontar saldo solo por días laborables del calendario del trabajador (excluir descansos y festivos). | 76 | Dada una solicitud lunes a domingo para un horario lunes-viernes con un festivo intermedio, entonces consume 4 días. | MVP |
| NRM-039 | Bloque continuo | Validar que del periodo anual se disfruten al menos 12 días continuos (o el total si es menor), permitiendo distribuir el resto a elección del trabajador. | 78 | Dado un derecho de 14 días, cuando el plan anual no contiene un bloque de 12 días laborables continuos, entonces se advierte al aprobar. | MVP |
| NRM-040 | Ventana de 6 meses | Calcular por aniversario la fecha límite de concesión (6 meses) y alertar a RH, jefe y trabajador antes del vencimiento. | 81 | Dado un aniversario el 10-mar, entonces la fecha límite es 10-sep y se alerta con la anticipación configurada. | MVP |
| NRM-041 | Constancia anual | Generar anualmente la constancia con antigüedad, días de vacaciones y fecha de disfrute; registrar entrega y acuse. | 81 | Dado un aniversario, entonces se genera la constancia en PDF, se notifica y se registra el acuse con timestamp. | MVP |
| NRM-042 | Proporcionales y prima | Calcular días proporcionales al término de la relación y exportar días y prima mínima del 25 % para nómina; impedir "pagar en lugar de disfrutar" durante la relación. | 79, 80 | Dada una baja a los 8 meses del aniversario, entonces se exportan días proporcionales; dado un intento de liquidar vacaciones en relación vigente, entonces se bloquea. | MVP |

### 4.G Ausencias y permisos

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prior. |
|---|---|---|---|---|---|
| NRM-043 | Catálogo de ausencias legales | Catálogo base no editable en sus mínimos: maternidad (6+6 semanas, transferencia, extensión), adopción (6 semanas), paternidad (5 días laborables), lactancia, licencia 140 Bis LSS, incapacidades por ramo, voto/funciones electorales, comisiones, suspensiones del art. 42; cada tipo con fundamento, goce, pagador, efecto en antigüedad y en vacaciones. Tipos adicionales (luto, matrimonio, permisos personales) como política de empresa. | 42, 132 fr. IX, X, XXVII Bis, XXIX Bis; 170, 170 Bis; LSS 140 Bis | Dada una paternidad, entonces el sistema otorga 5 días laborables con goce y no permite configurar menos. | MVP |
| NRM-044 | Incapacidades IMSS | Captura de incapacidad con folio, ramo (enfermedad general, riesgo de trabajo, maternidad, licencia 140 Bis), fechas, días y archivo soporte; suspende la exigencia de marcaje durante el periodo. | 42 fr. II; LSS | Dada una incapacidad de 7 días, entonces no se generan faltas ni incidencias de marcaje en esos días y la exportación indica ramo y folio. | MVP |
| NRM-045 | Lactancia | Programar los reposos (2 × 30 min) o la reducción de 1 h por hasta 6 meses; computan como tiempo de trabajo y no generan retardo ni salida anticipada. | 170 fr. IV | Dada una reducción de 1 h activa, entonces la salida 1 h antes no genera incidencia y la jornada se considera completa. | MVP |
| NRM-046 | Faltas y aviso | Clasificar ausencias sin justificar, registrar el aviso del trabajador (canal y hora) y alertar al superar 3 faltas injustificadas en una ventana móvil de 30 días. | 47 fr. X, 134 fr. V, 135 fr. II; 784 fr. III | Dadas 4 faltas injustificadas en 30 días, entonces se alerta a RH con la evidencia de cada día (ausencia de marcaje, ausencia de aviso o aviso rechazado). | MVP |

### 4.H Puntualidad y disciplina

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prior. |
|---|---|---|---|---|---|
| NRM-047 | Política de puntualidad | Tolerancias, definición de retardo, avisos y permisos para llegar tarde son política de empresa, ligada a la versión del RIT (fecha de depósito) o del documento interno; sin valores legales por defecto. | 422, 423 fr. I, II, X; 424, 425 | Dada una empresa sin política configurada, entonces el sistema solo reporta minutos de diferencia contra horario, sin calificar retardos ni sanciones. | MVP |
| NRM-048 | Sanciones y descuentos | El sistema no calcula multas; las suspensiones requieren acta de audiencia previa y no exceden 8 días; los descuentos exportados se limitan al tiempo no laborado. | 107, 110, 423 fr. X; 82 | Dada una regla "3 retardos = 1 día sin goce", cuando RH la configura, entonces el sistema exige que esté vinculada a un RIT y la trata como suspensión (con audiencia); dada una suspensión de 9 días, entonces se rechaza. | MVP |

### 4.I Teletrabajo

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prior. |
|---|---|---|---|---|---|
| NRM-049 | Modalidad y su evidencia | Modalidad por trabajador (presencial, teletrabajo, híbrido, viajero) con % pactado de tiempo fuera del centro, vigencia y documento de acuerdo; cambio de modalidad con evidencia escrita y reversibilidad; alerta si el % real supera 40 % sin acuerdo de teletrabajo. | 330-A, 330-B, 330-G | Dado un híbrido con 3 de 5 días remotos durante 4 semanas y sin acuerdo de teletrabajo, entonces se alerta a RH. | MVP |
| NRM-050 | Desconexión | Las notificaciones no urgentes del sistema hacia el trabajador se suprimen fuera de su jornada, descansos, vacaciones, permisos y licencias; los contactos laborales excepcionales se registran con motivo y computan como tiempo de trabajo si implican actividad. | 330-E fr. VI; NOM-037 | Dado un trabajador fuera de jornada, cuando un jefe envía una solicitud no urgente, entonces se encola hasta su siguiente jornada; un contacto "fuerza mayor" exige motivo y queda en bitácora. | MVP |
| NRM-051 | Supervisión proporcional | El registro de jornada no usa cámara, micrófono, capturas de pantalla ni rastreo continuo; la ubicación se toma solo al marcar (D8). | 330-I; [F18] | Dado cualquier flujo de marcaje remoto, entonces no se solicitan permisos de ubicación en segundo plano, cámara continua ni micrófono. | MVP |
| NRM-052 | Listado NOM-037 | Exportar el listado de personas teletrabajadoras con los campos de la NOM-037 disponibles en el sistema. | NOM-037-STPS-2023 | Dada la consulta de RH, entonces se genera el listado con %, lugar acordado, centro de trabajo y equipo registrado. | Fase 2 |

### 4.J Trabajo fuera del centro y regímenes especiales

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prior. |
|---|---|---|---|---|---|
| NRM-053 | Marcaje fuera del centro y traslados | Marcaje móvil offline con ubicación puntual; tipos de segmento (trabajo, traslado ordenado, espera, disponibilidad) con política de cómputo configurable (por defecto, traslado ordenado durante la jornada = tiempo de trabajo). | 58; 132 fr. XXXIV | Dado un viajero que marca "traslado" entre dos clientes, entonces el segmento se computa según la política y se identifica en reportes. | MVP |
| NRM-054 | Perfiles de regímenes especiales | Perfiles con reglas propias: trabajo del hogar (9 h de descanso nocturno, 3 h intermedias, 1.5 días de descanso semanal), plataformas digitales (tiempo efectivo y de espera), campo (constancia de días laborados). | 333, 336, 291-D, 291-K, 280 | Dado un perfil "hogar residente", entonces se alerta si el descanso nocturno registrado es < 9 h consecutivas. | Futuro |

### 4.K Conservación, autoridad e inspección

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prior. |
|---|---|---|---|---|---|
| NRM-055 | Retención mínima no reducible | Retención configurable por tenant con piso legal (último año de la relación + 1 año tras la terminación) y valor por defecto de **5 años después de la baja** (D17); borrado solo por proceso programado y auditado; suspensión del borrado por litigio (*legal hold*, MVP, D28). | 804, 805; LSS 15 fr. II; 516 | Dado un ex trabajador dado de baja hace 10 meses, cuando se intenta purgar sus registros, entonces se impide; dado un *legal hold* activo, entonces ningún proceso de retención borra sus datos. | MVP |
| NRM-056 | Conservación tras bajas | Los registros sobreviven a la baja del trabajador y, al terminar el contrato del tenant, se entregan en exportación completa verificable y se custodian durante el plazo pactado. | 804 | Dado un tenant que cancela, entonces recibe exportación íntegra con manifiesto (NRM-057) y el sistema conserva o elimina según el contrato, con constancia. | MVP |
| NRM-057 | Exportación para la autoridad | Exportación inmediata por rango de fechas, centro, área o persona: registros originales, correcciones con aceptación, extras clasificadas, descansos, ausencias, exenciones y evidencia de acuerdos, en CSV/XLSX y PDF legible, con manifiesto (hashes, versión de políticas, fecha de generación, generador) y verificador. Plantillas versionables para el formato que fije la STPS. | 132 fr. XXXIV; 541 fr. IV; RGITAS art. 29 | Dado un requerimiento de 12 meses para un centro de 500 personas, entonces la exportación se genera en el tiempo objetivo definido en RNF y su manifiesto verifica. | MVP |
| NRM-058 | Parámetros STPS | Módulo para cargar el instrumento STPS cuando se publique: ámbito por tamaño/sector/competencia, fecha de exigibilidad por tenant, exenciones, campos mínimos y periodo de gracia; mientras no exista, `stps_rules_version = null` y exigibilidad por defecto 1-ene-2027. | 132 fr. XXXIV 2º párr.; T5 | Dada la publicación de las disposiciones, cuando plataforma carga la versión, entonces cada tenant ve su fecha de exigibilidad y exenciones aplicables sin despliegue de código. | MVP |
| NRM-059 | Conciliación y tablero de cumplimiento | Reporte de horas extra registradas vs. exportadas/pagadas y tablero de alertas abiertas (límites, faltantes, correcciones pendientes, acuerdos faltantes). | 994 fr. IV Bis; [F9][F10] | Dado un periodo, entonces el reporte muestra diferencias por trabajador entre extra registrada y extra exportada a nómina. | Fase 2 |
| NRM-060 | Acceso de auditor o inspector | Rol de solo lectura con alcance (centro, periodo) y caducidad, con bitácora de consultas, para despacho externo o atención de inspección. | 541; RGITAS art. 30 | Dado un acceso de auditor con vigencia de 5 días, entonces expira automáticamente y todas sus consultas quedan en bitácora. | MVP (rol `Auditor` con vigencia, RF-ADM-011) / Fase 2 (acceso temporal de inspector, RF-AUT-007) |

---

## 5. Parámetros legales configurables (políticas legales versionadas)

Modelo sugerido (detalle en `06-modelo-de-datos.md`): cada fila es un registro con `key`, `value` (JSON), `valid_from`, `valid_to` (nulo = abierto), `legal_basis`, `source_ref`, `level`. Niveles: **F** = legal fijo (no editable por tenant) · **M** = mínimo legal, el tenant solo puede mejorarlo a favor del trabajador · **S** = pendiente de disposiciones STPS · **I** = informativo (riesgo, prueba, seguridad social). Fechas en formato ISO.

### 5.1 Jornada, descansos y horas extra

| `key` | Valor | Desde | Hasta | Fundamento | Nivel |
|---|---|---|---|---|---|
| `weekly_max_ordinary_hours` | 48 | 2026-01-01 | 2026-12-31 | LFT 59; T2 | M |
| `weekly_max_ordinary_hours` | 46 | 2027-01-01 | 2027-12-31 | 59; T2 | M |
| `weekly_max_ordinary_hours` | 44 | 2028-01-01 | 2028-12-31 | 59; T2 | M |
| `weekly_max_ordinary_hours` | 42 | 2029-01-01 | 2029-12-31 | 59; T2 | M |
| `weekly_max_ordinary_hours` | 40 | 2030-01-01 | — | 59; T2 | M |
| `daily_max_hours.day` / `.night` / `.mixed` | 8 / 7 / 7.5 | — | — | 61 | M |
| `shift_window.day` / `.night` | 06:00–20:00 / 20:00–06:00 | — | — | 60 | F |
| `mixed_night_threshold_hours` | 3.5 (≥ 3.5 h nocturnas → nocturna) | — | — | 60 | F |
| `max_total_daily_hours` | 12 (ordinaria + extra) | 2026-05-01 | — | 68 | F |
| `min_break_continuous_shift_minutes` | 30 | — | — | 63 | M |
| `break_counts_if_cannot_leave` | true | — | — | 64 | F |
| `weekly_rest_days_per_6_worked` | 1 | — | — | 69 | M |
| `sunday_premium_min_pct` | 25 | — | — | 71 | M |
| `rest_day_work_additional_multiplier` | 2.0 (además del salario del descanso) | — | — | 73 | M |
| `holiday_work_additional_multiplier` | 2.0 (además del salario del día) | — | — | 75 | M |
| `overtime_double_weekly_cap_hours` | 9 | 2026-01-01 | 2026-12-31 | 66; T4 | F |
| `overtime_double_weekly_cap_hours` | 9 | 2027-01-01 | 2027-12-31 | 66; T4 | F |
| `overtime_double_weekly_cap_hours` | 10 | 2028-01-01 | 2028-12-31 | 66; T4 | F |
| `overtime_double_weekly_cap_hours` | 11 | 2029-01-01 | 2029-12-31 | 66; T4 | F |
| `overtime_double_weekly_cap_hours` | 12 | 2030-01-01 | — | 66; T4 | F |
| `overtime_max_hours_per_day` | 3 | — | 2026-04-30 | 66 (texto anterior) | F |
| `overtime_max_hours_per_day` | 4 | 2026-05-01 | — | 66 | F |
| `overtime_max_days_per_week` | 3 | — | 2026-04-30 | 66 (texto anterior) | F |
| `overtime_max_days_per_week` | 4 | 2026-05-01 | — | 66 | F |
| `overtime_triple_weekly_cap_hours` | null (sin tope expreso) | — | 2026-04-30 | 68 (texto anterior) | F |
| `overtime_triple_weekly_cap_hours` | 4 | 2026-05-01 | — | 68 | F |
| `overtime_double_additional_pct` / `overtime_triple_additional_pct` | 100 / 200 | — | — | 66, 68 | M |
| `emergency_extension_pay_multiplier` | 1.0 (pago sencillo) | — | — | 65, 67 | M |
| `overtime_aggregation` | semanal; pago por hora completa; conservar minutos | — | — | CT 107/2018 | F |
| `overtime_burden_threshold_weekly_hours` | 9 (patrón prueba hasta 9 h) | — | — | 784 fr. VIII | I |
| `minors_overtime_allowed` | false (< 18) | — | — | 5 fr. IV, 178 | F |
| `minors_u16_daily_max_hours` / `_max_period_hours` / `_min_rest_hours` | 6 / 3 / 1 | — | — | 177 | F |
| `minors_sunday_holiday_work_allowed` | false (< 18) | — | — | 178 | F |
| `week_start_day` | configurable (por defecto lunes) | — | — | SUPUESTO | M |
| `week_crossing_rule` | `most_favorable` (por defecto) · `week_start` · `prorate` | — | — | 18; SUPUESTO | M |

### 5.2 Vacaciones, ausencias, disciplina, teletrabajo y conservación

| `key` | Valor | Desde | Hasta | Fundamento | Nivel |
|---|---|---|---|---|---|
| `vacation_days_by_seniority` | {1:12, 2:14, 3:16, 4:18, 5:20, 6–10:22, 11–15:24, 16–20:26, 21–25:28, 26–30:30, 31–35:32; +2 por cada 5 años} | 2023-01-01 | — | 76 | M |
| `vacation_min_days_minors_u18` | 18 | — | — | 179 | M |
| `vacation_min_continuous_days` | 12 | 2023-01-01 | — | 78 | M |
| `vacation_grant_window_months` | 6 | — | — | 81 | M |
| `vacation_premium_min_pct` | 25 | — | — | 80 | M |
| `vacation_annual_certificate_required` | true | — | — | 81 | F |
| `labor_claim_prescription_years` | 1 | — | — | 516 | I |
| `maternity_weeks.prenatal` / `.postnatal` | 6 / 6 | — | — | 170 fr. II | M |
| `maternity_transferable_prenatal_weeks_max` | 4 (con autorización médica) | — | — | 170 fr. II | F |
| `maternity_postnatal_extended_weeks_max` | 8 (discapacidad u hospitalización del hijo) | — | — | 170 fr. II | M |
| `maternity_extension_pay` | 50 % hasta 60 días | — | — | 170 fr. V | M |
| `adoption_maternal_leave_weeks` | 6 | — | — | 170 fr. II Bis | M |
| `paternity_leave_working_days` | 5 (nacimiento o adopción) | — | — | 132 fr. XXVII Bis | M |
| `lactation_max_months` / `lactation_mode` | 6 / {2 × 30 min} o {−60 min de jornada} | — | — | 170 fr. IV | M |
| `oncology_leave` | ≤ 28 días por licencia; ≤ 364 días en 3 años; hijo < 16; 60 % IMSS | — | — | LSS 140 Bis; LFT 170 Bis | I |
| `imss_subsidy.general_illness` | 60 % desde el 4º día | — | — | LSS [F25] | I |
| `imss_subsidy.work_risk` | 100 % desde el 1er día | — | — | LSS [F25] | I |
| `imss_subsidy.maternity` | 100 %, 42 + 42 días; 30 semanas cotizadas en 12 meses | — | — | LSS [F25] | I |
| `unjustified_absence_rescission_threshold` | > 3 faltas en 30 días | — | — | 47 fr. X | F |
| `disciplinary_suspension_max_days` | 8 | — | — | 423 fr. X | F |
| `worker_fines_allowed` | false | — | — | 107 | F |
| `punctuality_policy` | sin valor legal (política de empresa ligada a RIT) | — | — | 422–425 | M |
| `telework_threshold_pct` | > 40 | — | — | 330-A | F |
| `telework_camera_mic_supervision` | solo extraordinaria o por naturaleza del puesto | — | — | 330-I | F |
| `retention_min_labor` | último año de la relación + 1 año tras su terminación | — | — | 804 | F |
| `retention_default_years` | 5 después de la baja (D17) | — | — | LSS 15 fr. II; D17 | M |
| `nom151_certificate_validity_years` | ≥ 10 (refrendable) | — | — | NOM-151 | I |

### 5.3 Sanciones, UMA y parámetros STPS pendientes

| `key` | Valor | Desde | Hasta | Fundamento | Nivel |
|---|---|---|---|---|---|
| `fine_registration_uma` | 250–5,000 por trabajador afectado cuando un acto u omisión afecta a varios (art. 992; criterio de aplicación a validar con abogado, 03 VL-09) | 2026-05-01 | — | 994 fr. IV Bis; 992 | I |
| `fine_hours_rest_vacation_uma` | 50–250 (arts. 61, 69, 76, 77) | — | — | 994 fr. I | I |
| `fine_residual_uma` | 50–5,000 | — | — | 1002 | I |
| `fine_inspection_refusal_uma` | 250–5,000 | — | — | 1004-A | I |
| `fine_reincidence_multiplier` | 2 sobre la multa de la infracción anterior (mismo precepto dentro de 2 años) | — | — | 992 | I |
| `uma_daily_mxn` | 117.31 | 2026-02-01 | 2027-01-31 | INEGI, DOF 9-ene-2026 [F19] | I |
| `stps_rules_version` | null | — | — | 132 fr. XXXIV; T5 | S |
| `registration_mandatory_from` | 2027-01-01 (por defecto) | — | — | T5; SUPUESTO | S |
| `registration_size_band_schedule` | null (umbrales y fechas por tamaño) | — | — | [F9][F10] | S |
| `registration_exemptions` | null (sector, puesto, centro, total/parcial) | — | — | 132 fr. XXXIV 2º párr. | S |
| `registration_min_fields` | ["start", "end"] (mínimo legal) | 2026-05-01 | — | 132 fr. XXXIV | S |
| `registration_grace_period_days` | null | — | — | [F12] (no verificado) | S |
| `authority_export_format` | null (usar formato propio con manifiesto) | — | — | 132 fr. XXXIV | S |

### 5.4 Calendario de días de descanso obligatorio (art. 74)

| `key` | Regla | Fechas 2027 | Notas |
|---|---|---|---|
| `holiday.new_year` | 1-ene | vie 1-ene | — |
| `holiday.constitution` | primer lunes de febrero | lun 1-feb | — |
| `holiday.benito_juarez` | tercer lunes de marzo | lun 15-mar | — |
| `holiday.labor_day` | 1-may | sáb 1-may | — |
| `holiday.independence` | 16-sep | jue 16-sep | — |
| `holiday.revolution` | tercer lunes de noviembre | lun 15-nov | — |
| `holiday.executive_transfer` | 1-oct cada 6 años | — | próximo 1-oct-2030 (vigente desde 30-sep-2024) |
| `holiday.christmas` | 25-dic | sáb 25-dic | — |
| `holiday.election` | el que fijen leyes electorales federales/locales para elecciones ordinarias | dom 6-jun-2027 (federal; verificar) | por entidad para elecciones locales; solo relevante si se labora ese día |

---

## 6. Zonas grises y riesgos legales

| # | Tema | Por qué es gris | Riesgo | Mitigación en el diseño |
|---|---|---|---|---|
| ZG-01 | Ámbito, excepciones y gradualidad STPS | No publicadas al corte; solo declaraciones [F9][F10][F12] | Exigir de más o de menos; retrabajo | Parámetros `S` sin código rígido (NRM-058); por defecto registrar a todos desde 1-ene-2027 |
| ZG-02 | Forma de acreditar el "acuerdo" | La ley no dice si basta el contrato individual, el CCT, el RIT o una aceptación electrónica | Perder la prueba plena | Soportar las cuatro vías con evidencia y versionado (NRM-014/015); recomendar aceptación individual además de cláusula colectiva |
| ZG-03 | Art. 784 fr. VIII (9 h) vs. nuevo tope 10–12 h | El art. 784 no se reformó | Disputas de carga de la prueba por extras entre 9 y 12 h | Registro completo y acordado de extras; acuse periódico (NRM-016) |
| ZG-04 | Unidad de la tabla del transitorio cuarto | La tabla no dice "semanales" | Error de clasificación | Interpretarla como tope semanal de dobles (doctrina [F5][F6][F7]); parámetro editable por plataforma |
| ZG-05 | Horas triples | No se precisa si cuentan para los 4 días/4 h diarias del art. 66 | Alertas incorrectas | Parámetro `triples_count_toward_daily_limits` (por defecto: sí cuentan para 12 h diarias; no para los 4 días) — SUPUESTO |
| ZG-06 | Distribución acordada vs. límite diario | El art. 58 permite distribuir, el art. 61 conserva 8/7/7.5 h; tesis de 1989 bajo texto anterior [F30] | Reclamo de extras diarias | Advertencia en horarios que excedan el art. 61 (NRM-021); evidencia del acuerdo |
| ZG-07 | Límite semanal de nocturna y mixta | Ley fija tope general semanal; el diario × 6 puede ser menor | Cálculo laxo | Límite efectivo = mínimo de ambos (NRM-020) |
| ZG-08 | Semana que cruza años | Transitorios aplican "a partir del 1 de enero" | Inconsistencia de cómputo | `week_crossing_rule` por defecto más favorable (art. 18) |
| ZG-09 | Obligación de registro mayo–diciembre 2026 | La fr. XXXIV está vigente desde 1-may-2026, pero hay periodo de ajuste y disposiciones desde 2027 | Reclamos por 2026 | Recomendar operar en piloto en 2026; el sistema no distingue: si hay registro, se conserva igual |
| ZG-10 | Tiempo de traslado y trabajo de campo | La LFT solo define "a disposición" (art. 58) | Subcómputo de jornada | Segmentos tipificados y política de cómputo explícita (NRM-053), por defecto traslado ordenado = trabajo |
| ZG-11 | Confianza y directivos | Ni la ley ni la STPS los exceptúan aún | Omitir registro obligatorio | Registro universal por defecto (NRM-002) |
| ZG-12 | Teletrabajo: umbral y desconexión | LFT "más del 40 %" vs. resúmenes secundarios discrepantes de la NOM ("al menos" / "más del" 40 %); recordatorios de checada pueden vulnerar la desconexión | Infracción a 330-E fr. VI | Horas silenciosas (NRM-050); un solo recordatorio dentro de ventana pactada; marcaje faltante como incidencia, no como insistencia |
| ZG-13 | Retardos convertidos en faltas o descuentos | La LFT no regula; art. 107 prohíbe multas | Nulidad de la sanción, reclamo de salarios | Solo tiempo no laborado; conversiones como suspensión con RIT y audiencia (NRM-047/048) |
| ZG-14 | Plazo de conservación | Art. 804 dice "cuando se lleven en el centro de trabajo"; registro en nube; LSS/SAT revisan 5 años | Presunción del art. 805 si se purga antes | Piso legal no reducible + 5 años después de la baja por defecto (D17) + *legal hold* (NRM-055, D28) |
| ZG-15 | Marcajes offline y relojes de dispositivo | Hora manipulable en el dispositivo | Cuestionamiento pericial de la fecha cierta | Doble timestamp, detección de desfase, sellado de servidor y de tercero (NRM-004/012/013) |
| ZG-16 | Biometría y geolocalización | Proporcionalidad y consentimiento (LFPDPPP); la STPS dijo que no las exigirá [F10] | Infracción de datos personales; nulidad probatoria por ilicitud | MVP sin biometría automática: selfie solo como evidencia, con alternativa sin justificar (D11, D27); verificación facial 1:1 en Fase 2 con consentimiento; métodos alternativos; ubicación solo al marcar; ver `08-privacidad-y-seguridad.md` (PRV) |
| ZG-17 | Vacaciones: art. 78 vs. art. 81 | Potestad del trabajador para distribuir vs. fecha fijada por el patrón [F26] | Conflictos de aprobación | Flujo de solicitud con validación del bloque de 12 días; registro de la decisión y del motivo |
| ZG-18 | Multa por exceder el tope semanal (art. 59) | Art. 994 fr. I menciona 61, 69, 76, 77, no el 59 | Incertidumbre del monto | Tratar como infracción (art. 1002 residual) en el tablero de riesgo |
| ZG-19 | Prueba plena vs. registro no acordado | Sin acuerdo, el registro se valora libremente con otros elementos (tesis 181716) | Menor valor probatorio | Tablero de trabajadores sin acuerdo vigente y alertas a RH; **el marcaje nunca se bloquea** por falta de convenio (D15): la obligación de registrar existe igual |
| ZG-20 | Exposición multiplicada | Multa por trabajador afectado (art. 992) y reincidencia ×2 | Riesgo económico alto para el cliente | Tablero de cumplimiento (NRM-059) y alertas tempranas |

---

## 7. Supuestos y preguntas abiertas

**Supuestos**
- **SUPUESTO S-01:** el registro aplica por defecto a toda persona trabajadora, incluidos confianza y directivos, hasta que la STPS publique exenciones.
- **SUPUESTO S-02:** la exigibilidad por defecto es el 1-ene-2027 para todos los tenants; se ajustará por tamaño/sector cuando exista instrumento STPS.
- **SUPUESTO S-03:** la tabla del transitorio cuarto es un tope semanal de horas dobles; las triples tienen tope de 4 h semanales adicionales.
- **SUPUESTO S-04:** las horas triples cuentan para el tope de 12 h diarias, pero no para el límite de "4 días" del art. 66.
- **SUPUESTO S-05:** en semanas que cruzan un cambio de vigencia se aplica el límite más favorable al trabajador (art. 18).
- **SUPUESTO S-06:** el traslado ordenado por el patrón durante la jornada es tiempo de trabajo; el trayecto domicilio–centro no lo es.
- **SUPUESTO S-07:** **Resuelto por D17:** retención por defecto de 5 años después de la baja, configurable por empresa y nunca inferior al piso del art. 804.
- **SUPUESTO S-08:** el acuerdo de registro se documenta con aceptación individual electrónica además de la cláusula contractual o colectiva que exista.
- **SUPUESTO S-09:** el MVP no implementa reglas de nómina (montos); solo exporta clasificaciones (dobles, triples, domingo, descanso, festivo, ausencias).

**Preguntas abiertas**
- **PREGUNTA ABIERTA P-01:** ~~¿El MVP incluye sello de tiempo NOM-151 con un PSC, o solo encadenamiento hash interno con sellado de tercero en Fase 2?~~ **Resuelta por D13:** MVP con cadena de hashes propia + anclaje diario WORM; constancia NOM-151 como add-on premium en Fase 2.
- **PREGUNTA ABIERTA P-02:** ~~¿El sistema debe impedir marcar a trabajadores sin acuerdo de registro aceptado, o solo alertar?~~ **Resuelta por D15:** no se bloquea; el trabajador aparece "sin convenio aceptado" con alertas a RH.
- **PREGUNTA ABIERTA P-03:** ~~¿Se soportan en el MVP regímenes especiales?~~ **Resuelta por D19:** fuera del MVP como lógica específica; políticas configurables y bandera de "trabajador exceptuado".
- **PREGUNTA ABIERTA P-04:** ¿Qué custodia ofrece la plataforma al terminar el contrato de un tenant (entrega y borrado inmediato vs. custodia pagada hasta cumplir el plazo legal)?
- **PREGUNTA ABIERTA P-05:** ~~¿El acuse periódico del resumen de jornada (NRM-016) se activa por defecto?~~ **Resuelta por D21/D37:** semanal, activo por defecto y configurable.
- **PREGUNTA ABIERTA P-06:** ¿Se contratará revisión de un despacho laboralista para la plantilla del acuerdo (NRM-015) y para re-validar este documento cuando la STPS publique sus disposiciones?

---

## 8. Fuentes

Consultadas entre el 12 y 13 de noviembre de 2026. Las fuentes oficiales se citan textualmente; las demás, parafraseadas.

**Oficiales (texto legal)**
- [F1] Cámara de Diputados — Decreto por el que se reforman, adicionan y derogan diversas disposiciones de la LFT en materia de reducción de la jornada laboral (DOF 1-may-2026, edición vespertina), reforma 52: https://www.diputados.gob.mx/LeyesBiblio/ref/lft/LFT_ref52_01may26.pdf
- [F2] Cámara de Diputados — Ley Federal del Trabajo, texto vigente (última reforma DOF 14-may-2026): https://www.diputados.gob.mx/LeyesBiblio//pdf/LFT.pdf
- [F3] Cámara de Diputados — Historial de reformas a la LFT: https://www.diputados.gob.mx/LeyesBiblio/ref/lft.htm
- [F23] DOF — NOM-151-SCFI-2016, Requisitos que deben observarse para la conservación de mensajes de datos y digitalización de documentos: https://dof.gob.mx/normasOficiales/6499/seeco11_C/seeco11_C.html
- [F24] IMSS — Licencia para padres o madres de hijos con cáncer, descripción y características: https://www.imss.gob.mx/licencia-padres-hijos-tratamiento-oncologico/descripcion
- [F31] SCJN — Contradicción de tesis 107/2018 (minutos laborados adicionalmente son acumulables por semana): https://emiliano-zapata.scjn.gob.mx/sites/default/files/derechos/2019-04/05.1HorasExtrasCT107-2018.pdf
- [F33] Reglamento General de Inspección del Trabajo y Aplicación de Sanciones (DOF 17-jun-2014), copia de STyFE CDMX: https://www.trabajo.cdmx.gob.mx/storage/app/media/uploaded-files/reglamento-general-de-inspeccion-del-trabajo-y-aplicacion-de-sanciones.pdf
- [F34] SIDOF — Decreto que reforma, adiciona y deroga diversas disposiciones del Reglamento General de Inspección del Trabajo y Aplicación de Sanciones (agosto de 2022): https://sidof.segob.gob.mx/notas/docFuente/5662150

**Despachos y firmas**
- [F4] Deloitte — Se publica en el DOF la reforma a la LFT sobre la reducción de la jornada laboral: https://www.deloitte.com/latam/es/services/legal/perspectives/se-publica-en-el-dof-la-reforma-a-la-ley-federal-del-trabajo-sobre-la-reduccion-de-la-jornada-laboral.html
- [F5] Greenberg Traurig — Reforma a la Ley Federal del Trabajo: reducción de la jornada (mayo 2026): https://www.gtlaw.com/es/insights/2026/5/reforma-a-la-ley-federal-del-trabajo---reduccion
- [F6] ECIJA — Reducción de la jornada laboral 2026: https://www.ecija.com/actualidad-insights/reduccion-de-la-jornada-laboral-2026/
- [F7] EY — Law Flash: Reducción de la jornada laboral (8-may-2026): https://www.ey.com/content/dam/ey-unified-site/ey-com/es-mx/technical/tax/documents/ey-law-flash-reduccion-jornada-laboral.pdf
- [F20] Garrigues — Nueva Norma Oficial Mexicana que regula el teletrabajo: https://www.garrigues.com/sites/default/files/noticias/files/nueva_norma_oficial_mexicana_que_regula_el_teletrabajo.pdf
- [F21] EY — NOM-037-STPS-2023 Teletrabajo: https://www.ey.com/es_mx/tax/boletines-fiscales/nom-037-stps-2023-teletrabajo
- [F26] Littler — México reforma la Ley Federal del Trabajo en materia de vacaciones: https://www.littler.com/es/news-analysis/asap/mexico-reforma-la-ley-federal-del-trabajo-en-materia-de-vacaciones

**Publicaciones especializadas y prensa**
- [F8] IDC Online — Asistencia digital: requisitos para que sea prueba plena (10-jul-2026): https://idconline.mx/laboral/2026/07/10/asistencia-digital-requisitos-para-que-sea-prueba-plena
- [F9] AMEDIRH — STPS prevé implementación gradual del registro electrónico de la jornada laboral (3-jun-2026): https://www.amedirh.com.mx/rh40/recursos-humanos/stps-preve-implementacion-gradual-del-registro-electronico-de-la-jornada-laboral/
- [F10] Diario de Morelos — Registro electrónico de jornada laboral en México: qué cambia desde el 1 de enero de 2027 (18/22-sep-2026): https://www.diariodemorelos.com/noticias/registro-electronico-jornada-laboral-en-mexico-cambia-1-enero-2027
- [F11] Publimetro — Checador obligatorio en el trabajo para 2027: STPS aún no explica cómo cumplir la nueva regla (3-nov-2026): https://www.publimetro.com.mx/noticias/2026/11/03/checador-obligatorio-en-el-trabajo-para-2027-stps-aun-no-explica-como-cumplir-la-nueva-regla/
- [F12] Maya Comunicación — Jornada de 46 horas: a dos meses, faltan las reglas del registro (1-nov-2026): https://mayacomunicacion.com.mx/jornada-46-horas-registro-electronico-analisis/
- [F13] Alto Nivel — Se acerca el plazo para que las empresas implementen el registro electrónico de jornada (6–11-nov-2026): https://www.altonivel.com.mx/se-acerca-el-plazo-para-que-las-empresas-implementen-el-registro-electronico-de-jornada/
- [F14] Excélsior — Adiós a la lista de firmas: cómo checar la entrada a partir de 2027 (6-nov-2026): https://www.excelsior.com.mx/finanzas/adios-lista-firmas-fiscoclic-explica-como-checar-entrada-partir-2027
- [F15] El Contribuyente — Registro electrónico de asistencia que exige la reforma laboral (15-oct-2026): https://www.elcontribuyente.mx/2026/10/registro-electronico-de-asistencia-que-exige-la-reforma-laboral/
- [F16] La Crónica de Hoy — STPS implementará registro electrónico para vigilar jornada de 40 horas (2-mar-2026): https://www.cronica.com.mx/nacional/2026/03/02/stps-implementara-registro-electronico-para-vigilar-jornada-de-40-horas/
- [F17] El CEO — Reforma de las 40 horas: México va tarde en la regularización del tiempo preciso de trabajo, afirma la STPS (8-dic-2025): https://elceo.com/economia/reforma-de-las-40-horas-mexico-va-tarde-en-la-regularizacion-del-tiempo-preciso-de-trabajo-afirma-la-stps/
- [F18] LexLatin — Registro electrónico de jornada en México: obligaciones, sanciones y riesgos legales (21-may-2026): https://lexlatin.com/reportajes/registro-electronico-jornada-mexico-obligaciones-sanciones-riesgos-legales
- [F19] IDC Online — Valor UMA 2026: INEGI publica nuevos montos (9-ene-2026): https://idconline.mx/laboral/2026/01/09/valor-uma-2026-inegi-publica-nuevos-montos
- [F22] IDC Online — En vigor NOM de teletrabajo (4-dic-2023): https://idconline.mx/laboral/2023/12/04/en-vigor-nom-de-teletrabajo
- [F25] ElConta.MX — IMSS: subsidios por incapacidad (riesgo de trabajo, enfermedad general y maternidad): https://elconta.mx/imss-subsidios-por-incapacidad-riesgo-de-trabajo-enfermedad-general-y-maternidad/
- [F27] IDC Online — Prima vacacional: ¿cuándo pierdes el derecho a cobrarla? (21-jul-2026): https://idconline.mx/laboral/2026/07/21/prima-vacacional-cuando-pierdes-el-derecho-a-cobrarla
- [F28] IDC Online — ¿Es legal descontar el salario por retardos laborales? (1-ago-2025): https://idconline.mx/laboral/2025/08/01/es-legal-descontar-el-salario-por-retardos-laborales
- [F29] IDC Online — En jornada discontinua el trabajador tiene la carga de la prueba (tesis reg. 2020901): https://idconline.mx/laboral/2019/12/04/en-jornada-discontinua-el-trabajador-tiene-la-carga-de-la-prueba
- [F30] IDC Online — Redistribución de jornada genera horas extras (tesis reg. 227053): https://idconline.mx/laboral/2018/01/30/redistribucion-de-jornada-genera-horas-extras
- [F32] El Contribuyente — ¿Cuánto tiempo se debe conservar la documentación laboral? (jul-2024): https://www.elcontribuyente.mx/2024/07/cuanto-tiempo-se-debe-conservar-la-documentacion-laboral/
- [F35] Reachcore — Nómina 1.2: códigos y reglas de validación (percepción 019 y nodo `HorasExtra`): https://oat.reachcore.com/docs/content/support/Nomina12_Codigos.pdf
- [F36] IDC Online — Ley silla: entró en vigor, pero aún faltan disposiciones clave (14-jul-2025): https://idconline.mx/laboral/2025/07/14/ley-silla-entro-en-vigor-pero-aun-faltan-disposiciones-clave
- [F37] SDP Noticias — STPS explica cómo funcionará el registro electrónico para la jornada de 40 horas (28-sep-2026): https://www.sdpnoticias.com/mexico/stps-explica-como-funcionara-el-registro-electronico-para-la-jornada-de-40-horas/
- [F38] MexicoIndustry — Del reloj checador al registro electrónico: el nuevo reto de la jornada laboral (8-sep-2026): https://mexicoindustry.com/opinion/del-reloj-checador-al-registro-electronico-el-nuevo-reto-de-la-jornada-laboral
- [F39] IDC Online — Trabajadores de confianza y sus derechos (5-abr-2018): https://idconline.mx/laboral/2018/04/05/trabajadores-de-confianza-y-sus-derechos

**Agregadas en la revisión del 13-nov-2026**
- [F40] Diario de Yucatán — Registro electrónico de jornada laboral: multas de $586,550 a empresas; desde cuándo (11-nov-2026): https://www.yucatan.com.mx/mexico/2026/11/11/egistro-electronico-jornada-laboral-obligatorio-empresas-multas-586-mil-pesos.html
- [F41] Potosí Noticias — Registro digital de jornada laboral plantea riesgos legales a empresas (11-nov-2026): https://potosinoticias.com/2026/11/11/registro-digital-de-jornada-laboral-plantea-riesgos-legales-a-empresas/
- [F43] ECIJA — Entrada en vigor: NOM-037-STPS-2023 Teletrabajo-Condiciones de Seguridad y Salud en el Trabajo (dic-2023): https://www.ecija.com/actualidad-insights/entrada-en-vigor-norma-oficial-mexicana-nom-037-stps-2023-teletrabajo-condiciones-de-seguridad-y-salud-en-el-trabajo/
- [F42] Bermúdez Abogados — Registro electrónico de la jornada laboral: lo que deben preparar las empresas ante los nuevos lineamientos (29-oct-2026; cita a El Economista del 21-oct-2026): https://www.bermudezabogados.mx/registro-electronico-de-la-jornada-laboral-lo-que-deben-preparar-las-empresas-ante-los-nuevos-lineamientos/

**Verificación contra fuente oficial (13-nov-2026).** Se cotejaron con el decreto [F1] y el texto vigente [F2] (última reforma DOF 14-may-2026): arts. 66 y 68 reformados (12 h semanales de extra distribuibles en hasta 4 h diarias y máximo 4 días; exceso ≤ 4 h semanales al 200 %; ordinaria + extra ≤ 12 h diarias), art. 132 fr. XXXIV y art. 994 fr. IV Bis (literal), transitorios segundo (48/46/44/42/40), cuarto (9/9/10/11/12, sin unidad expresa) y quinto (1-ene-2027); que el decreto no reformó los arts. 784 ni 804; art. 784 fr. VIII ("cuando ésta no exceda de nueve horas semanales"); art. 804 (fr. III "controles de asistencia, cuando se lleven en el centro de trabajo"; fr. II–IV: último año y un año después) y art. 805; art. 992 (sanción por cada trabajador afectado; reincidencia dentro de 2 años duplica la multa anterior); art. 994 fr. I (50–250 UMA, arts. 61, 69, 76 y 77); arts. 1002 y 1004-A; arts. 74 (nueve fracciones), 76 (12 días + 2 por año hasta 20; "A partir del sexto año, el periodo de vacaciones aumentará en dos días por cada cinco de servicios"), 78 (12 días continuos), 80 (prima ≥ 25 %), 81; arts. 107 y 110; arts. 330-A (más del 40 %) y 330-E fr. VI. Todo coincide con lo escrito en este documento; la única precisión añadida es la condición del art. 992 (la sanción por trabajador procede cuando un solo acto u omisión afecta a varios trabajadores; paráfrasis).

**No verificado en esta investigación:** texto íntegro de las tesis reg. 181716, 2021279 y 2024840 (citadas por fuentes secundarias); número de registro de la jurisprudencia derivada de la CT 107/2018; declaraciones del titular de la Secretaría del Trabajo de Jalisco (solo fuente secundaria); día exacto de publicación de la NOM-151-SCFI-2016; normativa sectorial de tiempos de conducción en autotransporte; valores exactos del catálogo SAT `c_TipoHoras`.



