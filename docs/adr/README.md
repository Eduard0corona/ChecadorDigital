# ADR de implementación

Decisiones que surgen al construir y que no cambian el paquete normativo (por ejemplo, la elección de una librería dentro de lo que ya permiten los ADR normativos). Las decisiones de arquitectura normativas viven en `docs/normative/v0.4/docs/adr/` (ADR-001…022).

Formato: `ADR-IMP-###-titulo-kebab.md` con Contexto, Decisión, Alternativas, Consecuencias, Estado y Trazabilidad (IDs `BLK`, `RF`, `RN`, `ADR` normativos). Si una decisión contradice el paquete normativo, no va aquí: se propone como cambio a docs.

| ADR | Decisión | Estado |
|---|---|---|
| [ADR-IMP-001](ADR-IMP-001-gateway-host-de-app-service.md) | Application Gateway llama a App Service con su host, y las apps leen el nombre público de `X-Original-Host` (solo si el salto anterior al *front-end* de App Service es de `snet-agw`) | Propuesto |
| [ADR-IMP-002](ADR-IMP-002-referencias-del-modulo-integrity.md) | `Integrity` usa `Application` e `Infrastructure` como todo módulo y su proyecto interno referencia la librería `Jornada.Verifier` (única excepción a la regla 1); `TimeTracking`, `Compliance` y `Attendance` llegan a él solo por el puerto `Ledger` | Propuesto |
| [ADR-IMP-003](ADR-IMP-003-forma-canonica-de-la-bitacora.md) | La bitácora de auditoría se encadena con `jornada-audit/v1`: el mismo algoritmo que `jornada-ledger/v1`, una génesis por tenant y un sobre con exactamente las columnas de `compl.AuditEntry`, reconstruible desde la fila | Propuesto |
| [ADR-IMP-004](ADR-IMP-004-bitacora-en-la-transaccion-del-comando.md) | El handler escribe la bitácora de auditoría en su propia transacción con `IAuditTrail` (puerto en `Application`, implementado por `Compliance`); el host da el actor (`IAuditActorAccessor`); tercera excepción acotada a "una transacción, un esquema" | Propuesto |
| [ADR-IMP-005](ADR-IMP-005-canje-del-codigo-de-activacion.md) | Identity lee el contacto del trabajador solo con `[identity].ActivationContact`, acotado al código abierto (`EXECUTE`, nunca `SELECT` sobre `org`); el estado entre `start`, `verify-otp` y el *login* viaja en un boleto de Data Protection; el OTP va solo a un canal que el código no probó y que entrega, y cada envío y cada intento gastan uno de los 5 de `ActivationCode.Attempts` | Propuesto |
| [ADR-IMP-006](ADR-IMP-006-geometria-de-las-geocercas.md) | Las geocercas se miden sobre el elipsoide WGS84 (Vincenty) con un UTM propio (Krüger a `n⁶`, sin ProjNet LGPL); una mitad se redondea alejándose de cero; varias geocercas de un centro: dentro de cualquiera es dentro, si no la más cercana, sin versión vigente `Indeterminate` | Propuesto |
| [ADR-IMP-007](ADR-IMP-007-dibujo-de-geocercas-con-terra-draw.md) | Las geocercas se dibujan con Terra Draw y su adaptador de MapLibre (círculo sobre la esfera, polígono y selección), solo dentro de `@jornada/map`; el editor reporta la zona en los términos de la API y nunca la valida; el centro del círculo es el promedio esférico de sus vértices | Propuesto |
