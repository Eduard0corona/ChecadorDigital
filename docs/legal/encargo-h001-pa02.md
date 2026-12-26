# Encargo unificado al abogado: H-001 (tiempo trabajado) y PA-02 (convenio, avisos de privacidad y DPA)

> [!WARNING]
> **Borrador para que lo revise el dueño. No está aprobado.** No es un dictamen ni una opinión jurídica. Tampoco contrata a nadie, no acepta honorarios y no compromete al producto a nada. Lo preparó un agente de código siguiendo la recomendación técnica del 26-dic-2026 (comentario 8090236284 del PR #337), que pide preparar el encargo **sin presentarlo como aprobado**. Esa recomendación no pide contratar ni emitir un dictamen. Decidir si se envía, a quién y en qué términos le toca solo al dueño. Hasta que haya un dictamen incorporado a la norma, **no** se usan datos personales reales (`docs/legal/README.md`; gate F1 → Piloto de `docs/normative/v0.4/specs/10-plan-de-implementacion.md` §5.3).

Este documento no contiene datos personales. Los ejemplos son sintéticos.

## 1. Contexto para quien revise

Checador Digital es un SaaS de registro electrónico de jornada para empresas en México. Cada tenant es un patrón con una o varias razones sociales. El producto registra marcajes (entrada, salida e inicio y fin de pausa), calcula la jornada, la semana y las horas extra, y genera un resumen semanal que el trabajador puede confirmar u objetar. Los marcajes y las correcciones son append-only: una corrección es un evento nuevo y el original nunca se modifica.

Tenemos dos asuntos abiertos con fuente legal. Los pedimos en un solo encargo porque comparten el convenio de registro y la evidencia probatoria:

- **H-001, tiempo trabajado:** `docs/normative/v0.4/README.md` §4.1, pregunta 11, y RN-026, RN-027 y RN-071 de `specs/03-reglas-de-negocio.md`. Las reglas vigentes pueden subestimar el tiempo efectivo:
  - **pausa imputada:** la pausa programada no computable que no se marcó y no exige marcaje se descuenta, aunque la persona quizá no la tomó;
  - **llegada anticipada:** con el parámetro `early_arrival_counts` desactivado, se excluyen los minutos anteriores a la hora esperada que no cubra una extra preautorizada.
- **PA-02, convenio, avisos de privacidad y DPA:** `specs/02-vision-y-requisitos.md`, pregunta PA-02, y README §4.1, preguntas 2, 8, 9 y 10. El texto legal del convenio de registro, del aviso de privacidad integral y simplificado y del contrato de encargo (DPA) existe hoy solo como plantillas con marcadores. El DPA está marcado "pendiente de revisión legal".

## 2. Lo que ya está decidido técnicamente (no es materia del encargo, pero condiciona las respuestas)

Son decisiones técnicas del dueño sobre cómo se muestra y se guarda la información. **No resuelven la cuestión legal** y deben leerse como restricciones de diseño:

- **La pausa imputada se ve.** Es un resultado del cálculo, no evidencia. Se muestra separada de las pausas marcadas, con el rótulo "pausa imputada, no acreditada", nunca como descanso tomado. El cálculo del tiempo efectivo (`W_d`) no cambia mientras no haya dictamen.
- **Objeción.** El trabajador objeta la pausa imputada en el resumen semanal o, si el patrón desactivó el resumen, desde el desglose diario de su jornada. Recursos Humanos atiende y resuelve el caso. La corrección que proponga RH la acepta o la rechaza el trabajador. **La falta de objeción nunca implica aceptación.** Un caso no se cierra como "sin cambio" solo porque el sistema no tenga un tipo de corrección que represente el ajuste.
- **Columna técnica `ImputedBreakMinutes`.** Separa los minutos de pausa imputada. Para los registros anteriores a la columna se llena solo con la evidencia guardada en cada registro y queda vacía (nula) si hay cualquier incertidumbre. No recalcula la jornada ni modifica resúmenes ya entregados. Es técnico: no presupone que el descuento sea procedente.
- **Dirección técnica propuesta, pendiente de validar por el abogado:** distinguir la presencia física, el tiempo efectivo a disposición del patrón, el tiempo anticipado pendiente de clasificar, el descanso marcado, el descanso imputado, la extra trabajada y la autorización administrativa, sin duplicar ni perder minutos al clasificar. Para la llegada anticipada se propone, como clasificación y no como regla, `UnverifiedEarlyArrivalMinutes`: minutos pendientes de que el jefe o RH los clasifiquen, con objeción del trabajador. No autoriza a borrar tiempo trabajado ni supone que toda presencia es trabajo.

## 3. Preguntas: H-001 (las cuatro de §4 del PR #337)

Pedimos una respuesta fundada para cada una, con la fuente (LFT, criterios y jurisprudencia aplicables) y, si hay más de una interpretación razonable, la de menor riesgo para el trabajador y para la carga de la prueba del patrón.

1. **¿Procede descontar las pausas no marcadas?** Si una pausa programada no computable no exige marcaje y no se marcó, ¿puede el patrón descontarla del tiempo efectivo? ¿Con qué condiciones (pacto en el convenio, el contrato, el CCT o el reglamento; aviso; posibilidad real de tomarla fuera del centro de trabajo)? ¿Sería exigible que toda pausa no computable se marque para poder descontarla?
2. **¿Cómo se tratan las llegadas anticipadas?** ¿Los minutos registrados antes de la hora esperada, sin extra preautorizada, son tiempo de trabajo, tiempo a disposición del patrón o presencia que puede clasificarse? ¿Quién debe acreditar cuál es, y con qué evidencia? ¿Es válida la clasificación propuesta (pendiente de clasificar por el jefe o RH, con objeción del trabajador)?
3. **¿Cómo se corrige la pausa imputada que no se tomó?** Si el trabajador objeta y se acredita que trabajó durante la pausa imputada, ¿qué debe hacer el registro: acreditar ese tiempo como trabajado, como extra, con o sin ratificación? ¿Qué plazos y qué evidencia (testigos, actividad, autorización posterior) son razonables? ¿Cómo debe tratarse si el periodo de nómina ya cerró?
4. **¿Qué campos definitivos se adoptan?** De la dirección técnica de §2, ¿qué categorías deben existir para que el registro haga prueba (presencia, tiempo efectivo, tiempo no verificado, descanso marcado, descanso imputado, extra trabajada, extra autorizada, extra pendiente de revisión)? ¿Falta o sobra alguna?

**Casos para el dictamen,** que después servirán de pruebas de aceptación (`specs/10-plan-de-implementacion.md`, BLK-F2-011):

- pausa no tomada y pausa tomada sin registro;
- objeción aceptada y rechazada, con recálculo;
- llegada anticipada trabajada y no trabajada, con y sin autorización;
- extra sin autorización y turno nocturno;
- marcajes originales intactos;
- ningún minuto duplicado ni perdido al clasificar;
- recálculo con la versión de reglas anterior y con la nueva.

## 4. Revisión de documentos: PA-02

Pedimos revisar y, en su caso, redactar o corregir:

1. **Convenio de registro de jornada** (NRM-015 de `specs/01-marco-normativo.md`). Debe cubrir el medio electrónico, los datos que se registran, la forma de marcaje por modalidad, el procedimiento para errores y omisiones, la validación de correcciones, la conservación, el acceso del trabajador y los efectos probatorios. Preguntas:
   - ¿Basta la aceptación electrónica individual, o debe constar también en el contrato, el CCT o el reglamento interior? ¿Hace falta la e.firma en algún caso? (PA-02; README §4.1, preguntas 2 y 10)
   - ¿Qué debe decir sobre las pausas imputadas, la llegada anticipada y la objeción, según lo que se responda en §3?
   - No aceptar el convenio no bloquea el marcaje (D15). ¿Es correcto?
2. **Aviso de privacidad integral** (PRV-004 de `specs/08-privacidad-y-seguridad.md`; art. 15 de la ley aplicable). Hoy es una plantilla editable que se prellena según los métodos de marcaje, la retención y los subencargados configurados. Preguntas:
   - ¿El contenido mínimo y la redacción de las finalidades son suficientes?
   - ¿Es correcto cómo se tratan la excepción de correo, con metadatos en reposo en EE. UU. (D42; README §4.1, pregunta 9), y los destinos de custodia designados por el patrón (D47; pregunta 8)?
3. **Aviso de privacidad simplificado** (PRV-005). Se muestra antes de cualquier captura en el primer uso (app, web o kiosco), con enlace al integral, y se registra la versión mostrada. Pregunta: ¿son suficientes su contenido y el momento en que se muestra?
4. **Contrato de encargo (DPA)** (PRV-001 y PRV-003). Hoy es un texto versionado en el código (`src/Modules/Compliance/Jornada.Modules.Compliance/Dpa/DpaDocument.cs`) marcado "pendiente de revisión legal", que cada tenant acepta antes de capturar datos. Pedimos revisar:
   - los roles de responsable y encargado;
   - los subencargados (lista pública, preaviso de 30 días y derecho de objeción);
   - la residencia de los datos en México con la excepción de correo (D12, D42);
   - las copias a destinos designados por el patrón (D47);
   - la prohibición de uso secundario (PRV-002);
   - la retención, la supresión y la retención legal (D28, D56).

## 5. Entregables que pediríamos (sujetos a que el dueño apruebe el encargo)

- Un dictamen por escrito sobre las cuatro preguntas de §3, con fundamento y fecha.
- Las versiones revisadas del convenio, del aviso integral, del aviso simplificado y del DPA, o las observaciones para corregirlos.
- Una lista de riesgos que queden abiertos.

El resultado se incorpora a la norma en un PR de documentación propio: RN-026, RN-027 y RN-071 para H-001, y NRM-015 y PRV-001 a PRV-005 para PA-02. Solo después se libera con datos reales el cálculo laboral afectado y se activan el convenio y los avisos (gate F1 → Piloto, 10 §5.3). Mientras tanto, el desarrollo y las pruebas con datos sintéticos continúan.

## 6. Lo que este documento no hace

- No aprueba, no ratifica ni modifica RN-026, RN-027, RN-071, NRM-015 ni PRV-001 a PRV-005.
- No sustituye el dictamen ni la firma del registro de aprobaciones (`docs/normative/v0.4/registro-de-aprobaciones.md`).
- No elige despacho, no fija honorarios ni plazos y no envía nada a terceros.
