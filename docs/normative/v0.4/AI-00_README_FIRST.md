# Paquete de implementación para agentes de IA

**Proyecto:** Checador Digital (repo `ChecadorDigital`). En los documentos aparece con el nombre provisional "Control de Jornada", y el código usa el codename `Jornada`.
**Producto:** SaaS B2B para que empleadores en México lleven el registro electrónico de la jornada (LFT art. 132 fr. XXXIV, exigible desde el 1-ene-2027), con gestión de retardos, permisos, vacaciones, ausencias, horas extra, reportes y métricas.
**Versión:** 0.4
**Fecha:** 2026-11-13
**Estado:** apta para **iniciar F0**. **No** es especificación jurídicamente definitiva ni autoriza el piloto: faltan el dictamen laboral y de protección de datos (README §4.1), la firma de `registro-de-aprobaciones.md` y el DPA y el aviso reales. Todavía no existe una etiqueta git de documentación aprobada (`{{DOCS_TAG}}`).

## Propósito

Este paquete traduce la investigación legal, de producto y de arquitectura a contratos que un agente de desarrollo puede implementar por bloques. Todo es Markdown con IDs trazables (`NRM`, `RF`, `RN`, `ENT`, `API`, `BLK`, `TST`, …); el fragmento OpenAPI de `contracts/07-api.md` §7 es normativo para las rutas que cubre.

## Orden obligatorio de lectura

1. `AI-01_AGENT_OPERATING_CONTRACT.md`: reglas del agente e invariantes que nunca se debilitan.
2. `README.md`: contexto, **decisiones D1–D51** (vinculantes), convenciones de IDs, preguntas abiertas y respuesta a las auditorías.
3. `registro-de-aprobaciones.md`: qué aprobó el dueño y con qué alcance.
4. `specs/01-marco-normativo.md`: requisitos legales `NRM` y parámetros legales versionados.
5. `specs/02-vision-y-requisitos.md`: visión, glosario ES↔EN, requisitos `RF` y `RNF`.
6. `specs/03-reglas-de-negocio.md`: reglas `RN`, máquinas de estado y casos de referencia `CP`.
7. `specs/05-arquitectura.md` y `docs/adr/`: arquitectura y decisiones técnicas.
8. `database/06-modelo-de-datos.md`: entidades `ENT`, RLS, append-only y DDL de referencia.
9. `contracts/07-api.md`: API, sincronización offline y fragmento OpenAPI 3.1.
10. `specs/08-privacidad-y-seguridad.md`: requisitos `PRV` y `SEC`, antifraude y matriz ARCO.
11. `specs/04-reportes-y-metricas.md`: métricas `MET` y reportes `REP`.
12. `specs/09-ux-flujos-y-pantallas.md`: pantallas `UX` y flujos.
13. `specs/10-plan-de-implementacion.md`: bloques `BLK`, gates y plantilla de prompt.
14. `tests/11-estrategia-de-pruebas.md`: pruebas `TST`.
15. `specs/12-matriz-de-trazabilidad.md`: trazabilidad documental (no es cobertura implementada).
16. `AI-11_TASK_PROMPT_TEMPLATE.md`: entrada y salida de cada tarea.

## Jerarquía de autoridad

1. Decisiones del `README.md` §1.3: las confirmadas por el dueño (registradas en `registro-de-aprobaciones.md`) por encima de las del coordinador.
2. ADR en estado *Aceptado*.
3. `03` (reglas y estados) y `01` (normativa); `08` para privacidad y seguridad.
4. `05` (arquitectura) y ADR *Propuesto*.
5. `06` y `07` (forma de datos y contrato). Si contradicen a `05`: forma según 06/07, semántica según 05 y 03, y se documenta la diferencia.
6. `02`, `04` y `09`.
7. `10` y `11` (plan y pruebas).

Si un documento contradice al README, el documento está mal: se registra en el registro global de discrepancias (README §5) y se corrige en un PR de documentación, nunca dentro de un PR de código.

## Validación del paquete

Desde esta carpeta:

```bash
python3 tools/validate_contracts.py            # → VALIDATION_OK
python3 tools/validate_contracts.py --update-manifest   # tras cambiar archivos del paquete
```

Cualquier cambio en el paquete exige regenerar `MANIFEST.json` y `CHECKSUMS_SHA256.txt` y volver a obtener `VALIDATION_OK`.

## Lo que este paquete no autoriza

- Datos personales reales ni piloto con clientes: antes deben cumplirse el gate F1 → piloto (10 §5.3) y las condiciones de README §4.
- Despliegue productivo ni venta de "cumplimiento": la matriz 12 es cobertura **documental**.
- Contenido de las disposiciones de la STPS (no publicadas al 13-nov-2026): se modela como parámetros.
