# ADR de implementación

Decisiones que surgen al construir y que no cambian el paquete normativo (por ejemplo, la elección de una librería dentro de lo que ya permiten los ADR normativos). Las decisiones de arquitectura normativas viven en `docs/normative/v0.4/docs/adr/` (ADR-001…022).

Formato: `ADR-IMP-###-titulo-kebab.md` con Contexto, Decisión, Alternativas, Consecuencias, Estado y Trazabilidad (IDs `BLK`, `RF`, `RN`, `ADR` normativos). Si una decisión contradice el paquete normativo, no va aquí: se propone como cambio a docs.

Excepción: `ADR-021-resultado-del-spike-de-llaves-de-dispositivo.md` conserva el número que el paquete normativo reservó (05 §24) para el resultado de BLK-F0-002, porque el plan y los bloques siguientes lo citan con ese nombre. El resto de las decisiones de implementación usan `ADR-IMP-###`.
