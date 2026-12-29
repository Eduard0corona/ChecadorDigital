# ADR-007 — Selfie como evidencia en el MVP y puerto para verificación facial 1:1 en Fase 2

> **Metadatos de decisión (D46):** estado **Aceptado** · `decisionOwner`: dueño del producto · `decisionId`: D11 · `principle`: aprobado · `mechanism`: aprobado (selfie como evidencia en MVP; puerto para Face 1:1 en Fase 2) · `approvedScope`: Selfie como evidencia en el MVP y verificación 1:1 en Fase 2 · `acceptedAt`: 2026-11-13 · `approvalRef`: `../registro-de-aprobaciones.md` §1 (aprobado en sesión; firma pendiente, D49)

## Contexto

- D11 establece: en el MVP la selfie se guarda solo como evidencia, sin comparación automática y con revisión humana cuando hay señales; en Fase 2 llega la verificación 1:1 con liveness. Esto ajusta D8.
- Azure AI Face (verificación y liveness) es de Acceso Limitado, discrecional y no verificado en Mexico Central (08 §4.2). Además, la comparación facial automatizada se trata como dato sensible: exige consentimiento expreso y por escrito y una alternativa sin biometría (LFPDPPP art. 8; PRV-008..013).
- Una selfie que **no** se procesa con reconocimiento facial es un dato de identificación (imagen) y no un dato sensible (08 §4.2).
- Límites: 150 KB por selfie (RNF-019); retención por defecto de **90 días** (D27, configurable 30–180).

## Decisión

1. **Captura** solo con la cámara de la app (sin galería). Detección de **presencia** de rostro en el dispositivo (ML Kit Face Detection en Android, Vision en iOS) sin plantillas ni comparación. Compresión a 640 px en JPEG (≤ 150 KB) con `expo-image-manipulator`, que recodifica y elimina EXIF. El `SHA-256` de los bytes finales va dentro del sobre firmado.
2. **Servidor:** la imagen se sube **a través de la API** (`PUT /api/v1/punches/{clientPunchId}/selfie`, D33), nunca con SAS directa del cliente; límite de 2 MB, verificación del tipo real, sin metadatos (si los trae, se recodifica, se registra `storedSha256` y se emite la señal `EvidenceReencoded`). Cifrado de sobre con CEK por objeto y guardado en `selfies/{tenantId}/{yyyy}/{MM}/{dd}/{uuid}.bin` con la etiqueta `retainUntil`.
3. **Acceso** solo por la API: permiso de dato sensible, reautenticación reciente y bitácora `SensitiveDataAccessed`. La API descifra y transmite con `no-store`. No se emiten URLs SAS.
4. **Retención** de 90 días por defecto (configurable entre 30 y 180, D27) aplicada por `RetentionJob`, que la extiende si la foto está ligada a una disputa, a una revisión abierta o a una retención por litigio (D28).
4. bis **Evidencia que no llega:** si la foto exigida no se recibe dentro de la ventana offline + 7 días, el Worker agrega la señal `EvidenceNotReceived` (`Medium`, catálogo canónico de 06, D35).
4. ter **Método alternativo sin justificar (D27):** quien no quiera tomarse la foto lo pide desde la app; RH asigna una regla de verificación sin selfie (`VerificationRule` alterna) sin exigir motivo, y el cambio queda en bitácora.
5. **Regla de arquitectura:** las selfies-evidencia **no** pueden enviarse a ningún servicio de reconocimiento facial. `IFaceVerificationProvider` solo se invoca desde `FaceVerificationEvaluator`, que exige consentimiento biométrico vigente, una EIPD del tenant y la función habilitada en el plan (Fase 2). Una prueba de arquitectura lo verifica.
6. **Puerto de Fase 2:** `IFaceVerificationProvider.VerifyAsync(reference, probe, livenessSessionId, ct) → FaceVerificationResult {Match|NoMatch|LivenessFailed|ServiceUnavailable, score}`.
   - Adaptadores posibles: Azure AI Face, sujeto a aprobación y fuera de México, lo que constituye una remisión declarada; o un proveedor especializado con certificación ISO/IEC 30107-3, por evaluar.
   - Ejecución asíncrona en cola con contrapresión (RNF-005).
   - Sin plantillas persistidas (PRV-011).
   - La foto de referencia va en un contenedor aparte.
   - Un fallo **nunca bloquea**: genera señales y deriva al método alterno (PRV-009, D18).
7. **F0:** enviar ya el formulario de Acceso Limitado de Azure Face (08 §4.2).

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Face 1:1 en el MVP | Depende de una aprobación discrecional y de la región; implica tratamiento sensible con consentimiento art. 8 desde el día 1; riesgo de calendario frente al 1-ene-2027 |
| Sin selfie en el MVP | Se pierde el disuasivo contra el "checar por otro" (F01/F02), en especial en kiosco con PIN |
| Comparación en el dispositivo (plantilla local) | El resultado lo produce un cliente potencialmente comprometido; requiere modelo propio. Queda para el futuro (08 opción D) |
| URLs SAS para ver selfies | Con cifrado en la aplicación, la SAS entregaría texto cifrado; además, el streaming por la API se audita mejor |

## Consecuencias

- **Positivas:** sin datos biométricos en el MVP, lo que simplifica consentimientos y riesgo legal; evidencia útil para la revisión humana; ruta clara hacia Fase 2 sin rediseño.
- **Negativas:** el antifraude es medio (sin liveness, la "foto de una foto" solo la detecta un humano, F03). La revisión humana consume tiempo de RH, mitigado con muestreo y revisión solo con señales. Se necesita un módulo nativo de detección de rostro.

## Estado

**Aceptado** — 13-nov-2026 · v0.2 · actor: dueño del producto · decisión D11. Implementa D11; ajustado por D27 (90 días, alternativa sin justificar), D33 (subida por API) y D35 (`EvidenceNotReceived`).

## Enmienda técnica propuesta 26-dic-2026 (BLK-F1-023)

Esta sección no cambia la decisión aceptada el 13-nov-2026 (D11) ni su estado: deja constancia de qué frases de los puntos 1, 2, 4 y 4 bis quedan sustituidas por la precisión técnica vigente, que viven en los documentos canónicos citados. Es una propuesta preparada a pedido del dueño con las recomendaciones del asistente autorizado por Eduardo ([PR #552](https://github.com/Eduard0corona/ChecadorDigital/pull/552#issuecomment-8104129849), [PR #553](https://github.com/Eduard0corona/ChecadorDigital/pull/553#issuecomment-8106115082) y [PR #555](https://github.com/Eduard0corona/ChecadorDigital/pull/555#issuecomment-8106698684)); la confirma la fusión de su PR de documentación (`registro-de-aprobaciones.md` §3), sin `D##`. No aprueba ADR-004, la retención real, la biometría ni la activación de la ruta.

| Punto | Frase original | Queda sustituida por | Canónico |
|---|---|---|---|
| 1 | «Compresión a 640 px en JPEG (≤ 150 KB) con `expo-image-manipulator`, que recodifica y elimina EXIF.» | Se conserva, y se agrega: antes de firmar, la app normaliza la orientación y convierte a sRGB sin perfil incrustado. | 05 §7.5 |
| 2 | «verificación del tipo real, sin metadatos (si los trae, se recodifica, se registra `storedSha256` y se emite la señal `EvidenceReencoded`)» | Verificación del tipo real y de un perfil cerrado del JPEG (validación estructural; la decodificabilidad acotada es precondición antes de exponer la ruta). Los metadatos se quitan **sin recodificar**, se registra `storedSha256` y se emite `EvidenceReencoded`; si quitarlos cambiaría la imagen (orientación ≠ 1, perfil ICC, cabecera de color incoherente), la respuesta es `415`. | 05 §7.5, 08 SEC-043, 07 `Punches_UploadSelfie` |
| 2 | «Cifrado de sobre con CEK por objeto y guardado en `selfies/{tenantId}/{yyyy}/{MM}/{dd}/{uuid}.bin` con la etiqueta `retainUntil`.» | La CEK sellada vive solo en la fila de SQL (`CekWrapped`), nunca en el blob; la etiqueta `retainUntil` es un índice aproximado y no la autoridad de la retención. | 05 §5.8 y §7.5, 06 ENT-PunchEvidence y §6 |
| 4 | «aplicada por `RetentionJob`, que la extiende si la foto está ligada a una disputa, a una revisión abierta o a una retención por litigio (D28).» | Se conserva, y se agrega: borra con el ETag verificado y bajo el *fence* de D28, sin reglas de ciclo de vida por etiqueta. | 05 §7.5 y §13.5, 06 §5.4 |
| 4 bis | «si la foto exigida no se recibe dentro de la ventana offline + 7 días» | El plazo se cuenta desde el `TrustedOccurredAtUtc` del marcaje con la ventana histórica congelada de su política; los bordes, la llegada tardía y la excepción del `Pending` están en 03. | 03 RN-143 y RN-144 |

## Trazabilidad

D8, D11, D27, D28, D33, D35; RF-VER-006, RF-VER-007 (Fase 2), RF-VER-008; PRV-008, PRV-009, PRV-010, PRV-011, PRV-012, PRV-013, PRV-023, PRV-032; SEC-035, SEC-043, SEC-056; RNF-019; 08 §4.2, RR-01; 05 §7.5.
