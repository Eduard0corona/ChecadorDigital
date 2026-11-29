# Decision log

Las decisiones y su texto completo viven en `README.md` §1.3 (D1–D53); el alcance aprobado por el dueño, en `registro-de-aprobaciones.md`; las decisiones técnicas, en `docs/adr/`. Este archivo es el índice de estado y el lugar donde se anotan las decisiones nuevas antes de incorporarlas al README.

## Estado al 2026-11-21

| Tipo | Decisiones | Estado |
|---|---|---|
| Confirmadas por el dueño (aprobadas en sesión; firma pendiente, D49) | D1–D6, D8, D10–D14, D22–D24, D42–D44, D47, D48, D51, D52, D53 | Vinculantes; se reabren solo con ADR nuevo |
| Del coordinador | D7, D9, D15–D21, D25–D41, D45, D46, D49, D50 | Provisionales; se siguen, pero pueden reabrirse |
| ADR *Aceptado* | ADR-003, ADR-007, ADR-013, ADR-018, ADR-019 | Implementan decisiones del dueño |
| ADR *Propuesto* | El resto (principio aprobado o no, mecanismo propuesto) | Se siguen; pueden reabrirse sin ADR nuevo |
| ADR *Reemplazado* | ADR-010 (por ADR-019) | Historial |

## Anotaciones

- **2026-11-29 — Permisos de los procedimientos de retención.**
  - *Contexto:* 05 §4.4 pide que sobre append-only se actúe solo mediante procedimiento, y 06 §8 hace los procedimientos propiedad del rol, sin `EXECUTE AS OWNER`. Con dueños distintos, quien llama necesitaría DML directo en cada tabla (revisión de BLK-F0-004, #47).
  - *Opción elegida:* firma de módulo con certificado.
  - *Decide:* el dueño, en sesión (registro §3).
  - *Implementación:* el generador de BLK-F0-004 no da DML directo al rol fuera de las Suppressible. Los procedimientos firmados llegan con el bloque de retención.

## Pendientes

- **Dictamen legal** (README §4.1, preguntas 1–10): horas extra contra jornada pactada, prueba plena con aceptación electrónica, triples, prima dominical en turnos que cruzan medianoche, incapacidad durante vacaciones, traslado de viajeros, art. 784 fr. VIII, clasificación de destinos de custodia (D47), excepción de correo (D42) y convenio de registro.
- **Firma** de `registro-de-aprobaciones.md`.
- **Preguntas de producto** (README §4.2): proveedor de SMS, empresas piloto, plan gratuito y precios, tenants suspendidos, retención de coordenadas, kioscos revocados, horas semanales y presupuesto.
- **Punto de control STPS** (D44, 10 §2.8): al publicarse las disposiciones generales.

## Cómo registrar una decisión nueva

1. Anotarla aquí con fecha, contexto, opción elegida y quién decide.
2. Si la confirma el dueño, agregar la fila en `registro-de-aprobaciones.md`.
3. Incorporarla al README como `D##` (o como ADR) en un PR de documentación y regenerar el manifiesto (`tools/validate_contracts.py --update-manifest`).
