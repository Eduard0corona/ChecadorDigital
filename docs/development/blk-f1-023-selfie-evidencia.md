# BLK-F1-023 — Selfie-evidencia (TimeTracking)

> **Estado (26-dic-2026):** en curso. Parte 23a (esta nota y el núcleo puro, §1) en esta rama; las demás, planeadas abajo.
>
> **Qué es.** 10 BLK-F1-023: la foto que la app toma al marcar, como **evidencia** y nunca como biometría (D11, ADR-007). En el servidor: `PUT /api/v1/punches/{clientPunchId}/selfie` por la API, sin SAS (D33); verificación del tipo real y del hash firmado; eliminación de metadatos (`EvidenceReencoded`); cifrado de sobre por objeto; Blob con `retainUntil` de 90 días (D27); `SelfieEvidenceEvaluator`; `GET` con reautenticación y `SensitiveDataAccessed`; la regla de arquitectura que prohíbe a TimeTracking llegar a un proveedor facial; el método alternativo sin justificación que asigna RH (D27); `EvidenceNotReceived` (D35). En la app: captura, compresión a ≤ 150 KB (RNF-019), UX-005 y UX-011. Implementa RF-VER-008; RN-142 (fila selfie); PRV-032; SEC-035 (intención), SEC-043; D11, D27, D33, D35; ADR-007; RNF-019; UX-005, UX-011; ENT-PunchEvidence; API-Punches (`/selfie`). Terminado cuando pasen RF-VER-008 CA1 y CA2, TST-052 y TST-082, el EXIF quede eliminado (CA de SEC-043) y la foto pese ≤ 150 KB en el dispositivo.
>
> **Por qué empieza ahora.** 10 hace depender el bloque de BLK-F1-014 (app offline) y BLK-F1-018 (señales). D60 (README §1.3) separa el carril de la app del de backend: ninguna capacidad de backend que funcione sin la app la espera, y "las selfies móviles quedan solo para móvil". El dueño autorizó adelantar la parte de servidor sin cuentas móviles; lo que necesita la app o un dispositivo real espera a BLK-F1-014 (columna "Bloqueada por" del plan). Lo de BLK-F1-018 que hace falta ya está en `main`: el catálogo de señales con `EvidenceReencoded` (Info) y `EvidenceNotReceived` (Medium, asíncrona), la categoría de revisión y el consumidor que encadena una señal asíncrona. Lo validado solo en CI (Azurite) no acredita lo que necesita staging (D56, D61).

## Lo que ya existe y lo que agrega este bloque

| Viene de | Qué ya está | Qué agrega 023 |
|---|---|---|
| BLK-F1-006, F1-018 | `RiskSignalCode.EvidenceReencoded`/`EvidenceNotReceived` con su severidad (RN-143), `ReviewCategory` (`IdentityNotVerified`), `SignalCode` del contrato, `AddRiskSignalV1` y `PunchSignalAdded`; `IMethodEvaluator` (el comentario ya anuncia `SelfieEvidenceEvaluator`). | El núcleo de la evidencia (23a), su tabla y su `PUT` (23c), el evaluador y el *watchdog* (23e). |
| BLK-F1-002, F1-005 | `VerificationMethod.SelfieEvidence` y `MethodOutcome` en el vocabulario; la política `offline_max_window_hours` (1–168, 72). | El método alternativo que asigna RH (23f). |
| BLK-F1-013 (en curso) | El sobre firmado del marcaje offline lleva `selfieSha256`; 13 solo lo guarda (10 BLK-F1-013: "el `PUT` de la selfie es de 023"). | La fila `AwaitingUpload` y la subida (23c). |
| BLK-F1-033 | `DataCategory.Selfie` en el inventario (`Future(..., "BLK-F1-023", "time.PunchEvidence")`), la tubería de supresión firmada (D56). | El handler de retención de la selfie (23b/23c). |
| BLK-F0-004, ADR-004 | Cifrado de sobre con la DEK del tenant (`IKeyRing`). | La CEK por objeto (23b). |
| — | Nada de `time.PunchEvidence`, contenedor `selfies`, `PUT`/`GET` de la selfie ni regla de proveedores faciales. | Todo eso. |

## Plan de partes

Cada parte se fusiona sola, deja `main` verde, mide como mucho unas 1 500 líneas de código y pruebas, y ninguna toca `docs/normative/**`.

| Parte | Qué | Depende de | Bloqueada por |
|---|---|---|---|
| **23a** (§1) | Núcleo puro, sin exponer: inspección del JPEG (tamaño, `Content-Digest`, hash firmado en tiempo constante, estructura estricta), eliminación de metadatos sin decodificar, ruta del blob, retención, predicado del *watchdog*, el vocabulario de estados y la regla de arquitectura 12 (proveedores faciales). Sin tablas, rutas, migraciones, OpenAPI ni registro en DI. | — | Nada. |
| 23b | Cifrado por objeto (una CEK por selfie envuelta con la llave del tenant, `CekWrapped vb(512)`, `KeyVersion`) y el adaptador de almacenamiento: contenedor privado `selfies` sin versiones (05 §13), nombre `{tenantId}/…` con la comprobación de prefijo antes de leer (05 §4.5 (6), TST-052), etiqueta `retainUntil`; probado en Azurite. | 23a | Nada (Azurite en CI); la inmutabilidad y la red privada reales, en staging. |
| 23c | `time.PunchEvidence` (06: RLS, filtros de EF, CK, índice filtrado `AwaitingUpload`; la app solo `SELECT`, `INSERT` y el `UPDATE` del estado de carga, como dice 06 para las tablas suprimibles; migración solo de expansión), la fila `AwaitingUpload` al registrar un marcaje con `selfieSha256`, el `PUT` (permiso `Punch.Record`, política `punch-sync`, 2 MB, sin SAS), **la máquina de estados y la idempotencia de la subida** (movidas desde 23a por tamaño; su diseño queda en §1, decisión 12) y `EvidenceReencoded` encadenada como `PunchSignalAdded`. | 23a, 23b | BLK-F1-013 fusionado (el sobre con `selfieSha256`). |
| 23d | `GET` de la selfie: solo web (403 desde móvil, D31), reautenticación ≤ 10 min y `SensitiveDataGrant` (07), `SensitiveDataAccessed` por cada vista (PRV-032), sin SAS (D33). | 23c | Nada más. |
| 23e | `EvidenceWatchdogJob` (cada hora, un `TenantScope` por tenant, 05 §9.2) con el predicado de 23a y `EvidenceNotReceived` encadenada (TST-082); `SelfieEvidenceEvaluator` (RN-142: `Pass` con foto y rostro detectado en el dispositivo, `Fail(SelfieMissing)` sin foto, `SelfieQualityLow`; `Pending` mientras la foto no llega, ver Contradicción 1). | 23a, 23c, BLK-F1-018 | Los campos del sobre que definen 013 y 014 (rostro detectado, calidad). |
| 23f | Método alternativo sin justificación que asigna RH (D27, RF-VER-008 CA1: sin `SelfieMissing` ni otra señal), en la API y en la web de administración. | BLK-F1-005, F1-008 | Nada. |
| 23g [espera BLK-F1-014] | App: captura con `expo-camera`, detección de rostro en el dispositivo sin comparación, compresión a 640 px y ≤ 150 KB sin EXIF (RNF-019), hash de los bytes finales en el sobre firmado, subida con reintento independiente durante la ventana offline + 7 días (07), UX-005 y UX-011. | 23c | BLK-F1-014 y las cuentas móviles. |
| [dueño] | Las preguntas abiertas de §1. | — | — |

## 1. Núcleo puro (parte 23a)

**Tamaño.** Código 592 líneas (`src/Modules/TimeTracking/Jornada.Modules.TimeTracking/Domain/Evidence/`, 7 archivos) y pruebas 632 (`tests/Jornada.Modules.TimeTracking.Tests/Evidence/`, 7 archivos); la regla de arquitectura 12 suma 119 líneas de regla, 65 de pruebas, 82 del fixture y 11 en `RealSolutionTests` y `Fixtures`. Total: 1 501 (sin contar el `.csproj` y el `packages.lock.json` del fixture). Con la máquina de estados y la idempotencia de la subida la parte pasaba de 1 680 líneas, así que se movieron a 23c (decisión 12); el vocabulario de estados se queda porque lo usan el *stripper* y el *watchdog*.

Todo es `internal` (las pruebas lo ven por `InternalsVisibleTo`), puro (sin EF, ASP.NET Core, Azure SDK ni reloj: los instantes son `Instant` de NodaTime y se inyectan) y sin dependencias nuevas: solo la BCL (`SHA256`, `CryptographicOperations.FixedTimeEquals`) y NodaTime, que el módulo ya usa. Nada lo registra ni lo llama todavía.

| Qué | Dónde (`Domain/Evidence/`) | Cómo | Fuente |
|---|---|---|---|
| Estructura del JPEG | `JpegStructure` | Recorrido estricto de T.81 anexo B sin decodificar: SOI; segmentos con longitud ≥ 2 dentro de los datos; un solo SOF (0, 1 o 2) de 8 bits con líneas, columnas y 1–4 componentes y longitud `8 + 3·Nf`; SOS después del SOF con 1–4 componentes y longitud `6 + 2·Ns`; datos de entropía con `FF 00`, `RSTn` y bytes de relleno; EOI después de al menos un SOS. Devuelve las piezas (que cubren cada byte una vez y en orden) o el primer defecto (`JpegDefect`, un código sin bytes de la imagen). Marca qué es metadato (decisión 5). | 05 §7.5 ("tipo real"), SEC-043 |
| Inspección de la subida | `SelfieImageInspector` | En orden: más de 2 097 152 bytes → `PayloadTooLarge` (413); cuerpo vacío o `Content-Digest` ausente, mal formado o distinto de los bytes → `ValidationFailed` (400); SHA-256 distinto del firmado, comparado en tiempo constante → `SelfieHashMismatch` (422); estructura con defecto → `UnsupportedMediaType` (415); si no, `Accepted`. `Content-Digest` solo con la forma exacta de 07 (`^sha-256=:[A-Za-z0-9+/]{43}=:$`) y base64 canónico. | 07 (`PUT …/selfie`, códigos, tamaños: 1 MB = 1 048 576 bytes), 05 §14, 06 `CK_PunchEvidence_Size BETWEEN 1 AND 2097152`, SEC-043 |
| Eliminación de metadatos | `SelfieMetadataStripper` | Concatena las piezas que no son metadato, byte a byte, sin decodificar píxeles. Nada quitado → mismos bytes, `StoredSha256` = el declarado, `Stored`, sin señal; algo quitado → `Reencoded`, `StoredSha256` de los bytes nuevos y `EvidenceReencoded` (Info). Idempotente. `RemovedPart` lleva el marcador y el tamaño, nunca el contenido. | SEC-043 CA, RN-143, 06 `StoredSha256`/`Status`, 05 §7.5 |
| Ruta del blob | `SelfieBlobPath` | `selfies/{tenantId}/{yyyy}/{MM}/{dd}/{uuid}.bin` exactamente como 06, con el día UTC de `CapturedAtUtc` (patrón `uuuu'/'MM'/'dd`), el tenant y el id en minúsculas; 96 caracteres (≤ `vc(200)`). `IsOf(ruta, tenant)` acepta solo esa forma exacta para ese tenant (seis segmentos, fecha real, id versión 4, `.bin`): otro tenant, mayúsculas, `..`, segmentos de más o de menos, otro contenedor o la forma de las importaciones no son su ruta. | 06 `BlobPath`, 05 §4.5 (6) y §13, TST-052 (la parte pura) |
| Retención | `SelfieRetention` | `RetainUntil(captura, días)` = captura + días, con los días de la política resuelta y los límites de la CK (30–180; 90 por defecto); fuera de ellos lanza `ArgumentOutOfRangeException`. `Extend` = el máximo de los instantes de las retenciones (disputa, revisión abierta, legal hold): nunca acorta. `IsKept` = `RetainUntilUtc > ahora`. | D27, D28, 06 `RetainUntilUtc` y `ENT-RetentionPolicy` (`CK Selfie 30–180`), 08 §8 |
| Predicado del *watchdog* | `EvidenceWatchdog` | `DueAt` = captura + ventana offline + 7 días (ventana de la política, 1–168 h); `NotReceived` = `EvidenceNotReceived` (Medium) si la regla exigía la foto, el estado es `AwaitingUpload` o `HashMismatch` y `ahora > DueAt` (estricto). | RN-143, D35, 06 §3.6.1, 03 §12.3 (`Verification.offline_max_window_hours`), TST-082 (el predicado) |
| Estados | `EvidenceStatus` | Los cinco valores de 06 (`AwaitingUpload`, `Stored`, `HashMismatch`, `Reencoded`, `Deleted`), con el nombre que se guarda. | 06 `CK_PunchEvidence_Status` |
| Regla de arquitectura 12 | `tests/Jornada.ArchitectureTests/Rules/ArchitectureRules.FacialRecognition.cs` | `Jornada.Modules.TimeTracking*` no depende (tipo, referencia de ensamblado, `PackageReference`/`ProjectReference`) de `Azure.AI.Vision.Face`, `Microsoft.Azure.CognitiveServices.Vision.Face`, `Microsoft.ProjectOxford.Face`, `Amazon.Rekognition`/`AWSSDK.Rekognition` ni `Google.Cloud.Vision`, ni de un tipo con `Face` en el nombre bajo los SDK de visión de esos proveedores; y solo `FaceVerificationEvaluator` usa un tipo llamado `IFaceVerificationProvider`. Fixture `Jornada.Modules.FxFaceViolator` con tipos locales en esos espacios de nombres (ningún paquete). | D11, ADR-007 §5, RF-VER-008 CA2, 08 §4.2 |

### Decisiones y `SUPUESTO:`

1. `SUPUESTO:` **orden de las verificaciones.** Tamaño primero (se puede rechazar por `Content-Length` sin leer el cuerpo); luego `Content-Digest` contra los bytes recibidos, porque si difieren la transferencia se rompió y el dispositivo puede reintentar (400), mientras que tras un 422 deja de intentar (07); luego el hash firmado; la estructura al final, para que el analizador solo lea bytes que el dispositivo firmó.
2. `SUPUESTO:` **cuerpo vacío y `Content-Digest` roto → 400 `ValidationFailed`**, sin cambio de estado. La operación de 07 no lista 400 (pregunta 3). `Content-Digest` es obligatorio y solo se acepta la forma de 07: un algoritmo, base64 canónico de 32 bytes; una lista de RFC 9530 con otros algoritmos no se lee.
3. `SUPUESTO:` **marcadores aceptados:** SOF0, SOF1 y SOF2 (Huffman de línea base, extendido y progresivo: los que muestra un navegador, y la foto solo se ve en la web, D31), DHT, DQT, DRI, SOS, APP0–APP15, COM y EOI; `RSTn` solo dentro de un barrido. Aritmético, sin pérdida, jerárquico, DAC, DNL, JPG*n*, reservados, TEM y un segundo SOI → 415.
4. `SUPUESTO:` **bytes de relleno** (`FF` repetidos antes de un marcador, T.81 B.1.1.2) se aceptan y viajan con el segmento de su marcador; `FF FF 00` dentro de un barrido es un byte de relleno seguido de un byte rellenado, como lo lee libjpeg.
5. `SUPUESTO:` **qué se conserva:** SOI, tablas (DQT, DHT, DRI), el SOF, los barridos y EOI; APP0 solo si es exactamente la cabecera JFIF sin miniatura (longitud 16, `JFIF\0`, miniatura 0×0) y APP14 solo si es exactamente la cabecera Adobe (longitud 14, `Adobe`), cuya transformación de color necesita el decodificador. **Qué se quita:** todo otro APP (APP1 Exif y XMP, con GPS, dispositivo y hora; APP2 ICC y MPF; APP13 IPTC; una miniatura JFIF o JFXX; el resto), todo COM y lo que haya después de EOI.
6. `SUPUESTO:` **lo que sigue a EOI se quita, no se rechaza** (los fabricantes agregan ahí remolques e imágenes MPF): el dispositivo ya firmó esos bytes y rechazarlos dejaría el marcaje sin foto para siempre. La alternativa (415) está en la pregunta 9.
7. `SUPUESTO:` **quitar sin pérdida en lugar de recodificar.** 10 BLK-F1-023 y 05 §7.5 dicen "recodificación si trae EXIF". 23a quita los segmentos de metadatos sin decodificar píxeles: sin biblioteca de imágenes (ninguna dependencia nueva; ImageSharp no es permisiva), sin decodificador de entrada no confiable en el servidor, y la foto guardada es la misma foto que el dispositivo firmó, sin pérdida de calidad. El estado conserva el nombre de 06 (`Reencoded`) y la señal es la misma. Lo que cambiaría si el dueño quiere recodificar píxeles está en la pregunta 1.
8. `SUPUESTO:` **`StoredSha256` es el SHA-256 del JPEG en claro que se guarda** (antes de cifrarlo en 23b), y es igual a `DeclaredSha256` cuando no se quitó nada; 06 dice que "difiere si se recodificó".
9. `SUPUESTO:` **ruta:** el `{uuid}` es un id aleatorio versión 4 creado para la foto, no el `PunchId` (versión 7, lleva la hora del marcaje): 05 §13 pide nombres aleatorios y la ruta no debe decir más que el tenant y el día; el id se inyecta para que la regla siga pura y `For` rechaza uno que no sea versión 4. `.bin` porque el objeto es texto cifrado. La columna guarda contenedor y nombre, como 06; el nombre dentro del contenedor empieza por `{tenantId}/`, que es el prefijo que comprueba 05 §4.5 (6) (Contradicción 5).
10. `SUPUESTO:` **retención:** los días llegan de la política resuelta; `compl.RetentionPolicy` aún no existe (BLK-F2-001) y hasta entonces quien llame pasa `DefaultDays` (90), como `PunchLocations.RetentionDays` para R-GEO. Los límites 30–180 son la CK de la política: un valor fuera es un error, no una política. Días de 24 h sobre el instante UTC. `RetainUntilUtc` es el primer instante en que la foto ya no se conserva (como las lecturas de 10a: `RetainUntilUtc > ahora`).
11. `SUPUESTO:` **predicado del *watchdog*:** cuenta desde `CapturedAtUtc` (la hora confiable del marcaje; el índice filtrado de 06 está sobre `(TenantId, CapturedAtUtc)`), igual en línea y offline; la ventana es la de la política del marcaje; vence estrictamente después de `DueAt`; solo si la regla exigía la foto (una foto opcional nunca se persigue); y también para `HashMismatch`, porque la foto firmada sigue sin llegar (pregunta 8).
12. **Máquina de estados e idempotencia (movidas a 23c por tamaño).** Diseño que 23c implementará, con sus `SUPUESTO:`: transiciones `AwaitingUpload` → `Stored` | `Reencoded` | `HashMismatch` | `Deleted`; `HashMismatch` → `Stored` | `Reencoded` | `Deleted` (no es final: la foto firmada aún puede llegar, pregunta 6); `Stored`/`Reencoded` → `Deleted`; `Deleted` → nada. Respuesta a una subida: primero lo que dice algo de la petición y nada de la evidencia (vacía, demasiado grande, `Content-Digest` roto: 400/413 sin cambios); luego, evidencia `Deleted` o con `ahora ≥ RetainUntilUtc` → 409 `SelfieAlreadyStored` (nada se guarda para que la retención lo borre al instante; pregunta 5); `Stored`/`Reencoded` → 204 sin cambios a la foto firmada (el hash declarado es fijo, así que son los mismos bytes: un reintento tras perder la respuesta) y 409 a cualquier otra, sin decir qué hay guardado (pregunta 4); `AwaitingUpload`/`HashMismatch` → guardar la firmada (`Stored` o `Reencoded`, lo decide el *stripper*), 422 y `HashMismatch` ante otra (sin moverse si ya estaba en `HashMismatch`), 415 sin cambios si los bytes firmados no son un JPEG aceptado (la evidencia sigue esperando y el *watchdog* la persigue). Nada de esto toca el marcaje: una foto que no llega o no coincide nunca descarta un marcaje real (D18); termina, a lo más, en una señal y una revisión (RN-143, RN-144).
13. `SUPUESTO:` **regla 12:** se mira el módulo entero (`Jornada.Modules.TimeTracking` y todo `Jornada.Modules.TimeTracking.*`), en tres niveles como la pureza de los building blocks, y falla como vacía si no inspecciona ningún ensamblado del módulo. Se reconocen los SDK por espacio de nombres, nombre de ensamblado o nombre de paquete (sin distinguir mayúsculas en el archivo de proyecto); bajo `Azure.AI.Vision`, `Microsoft.Azure.CognitiveServices.Vision` y `Microsoft.ProjectOxford`, solo lo que nombra `Face` (el análisis de imagen sin rostros no se reporta). El puerto `IFaceVerificationProvider` (ADR-007 §5, fase 2) se reconoce por nombre: solo `FaceVerificationEvaluator` y lo anidado en él lo usan. No ve un servicio facial llamado por HTTP sin SDK ni lo que arrastre por dentro un paquete permitido: eso lo cubren la revisión y la bitácora del proveedor de RF-VER-008 CA2.
14. **Sin datos personales en errores:** ningún tipo de 23a guarda, registra o pone en una excepción bytes de la imagen; los defectos y las piezas quitadas son códigos y tamaños. Las excepciones solo dicen qué argumento es inválido.

### Preguntas abiertas

1. `PREGUNTA ABIERTA:` **¿recodificar los píxeles o quitar sin pérdida?** Opción asumida: quitar sin pérdida (decisión 7). Si el dueño quiere recodificar: hace falta una biblioteca de imágenes (ImageSharp no es permisiva; otra, como SkiaSharp, sería una dependencia nueva con revisión de licencia, D52, y ADR), el servidor decodificaría entrada no confiable (superficie de ataque), toda foto saldría con `StoredSha256` distinto y con pérdida de calidad, y `EvidenceReencoded` saldría en cada subida. Lo que se ganaría: borrar también las huellas del codificador (las tablas de cuantización dicen qué teléfono o biblioteca la comprimió) y cualquier dato escondido en los datos de entropía. Recomendación: quitar sin pérdida, y que la app ya entregue la foto sin EXIF (05 §7.5).
2. `PREGUNTA ABIERTA:` **¿el perfil ICC (APP2) se quita?** Opción asumida: sí, como todo APP2. Si la app no lo quita, una foto de iOS con Display P3 daría `EvidenceReencoded` en cada subida (Info, no cambia el estado del marcaje). Alternativa: conservar un ICC sRGB exacto.
3. `PREGUNTA ABIERTA:` **400 en `Punches_UploadSelfie`.** La operación de 07 lista 204/401/404/409/413/415/422/429, sin 400. Opción asumida: cuerpo vacío o `Content-Digest` ausente, mal formado o que no corresponde a los bytes → 400 `ValidationFailed` (reintentable). Se propone agregarlo a 07.
4. `PREGUNTA ABIERTA:` **reintento idéntico después de guardada.** 07 da 204 "si el hash coincide con el firmado" y 409 `SelfieAlreadyStored` "La evidencia ya fue recibida". Opción asumida (23c): 204 a la misma foto firmada (idempotente: el dispositivo deja de reintentar) y 409 solo a bytes distintos.
5. `PREGUNTA ABIERTA:` **subida después de la retención o de `Deleted`.** 07 no tiene código. Opción asumida: 409 `SelfieAlreadyStored` (final, sin decir nada de lo guardado). Alternativa: un código propio (por ejemplo `SelfieRetentionEnded`).
6. `PREGUNTA ABIERTA:` **¿`HashMismatch` es final?** 07 dice que tras 422 el dispositivo marca fallida y no reintenta. Opción asumida: no es final; si la foto firmada llega después, se guarda.
7. `PREGUNTA ABIERTA:` **base del *watchdog*:** `CapturedAtUtc` (asumida, decisión 11) o la hora de recepción del marcaje. Con la asumida, un marcaje sincronizado a las 70 h tiene 7 días y 2 h para su foto.
8. `PREGUNTA ABIERTA:` **¿`EvidenceNotReceived` también para `HashMismatch`?** Opción asumida: sí (la foto exigida no llegó; la opción conservadora lleva a revisión en lugar de dejar el marcaje válido en silencio). El índice filtrado de 06 cubre solo `AwaitingUpload`; las filas `HashMismatch` son pocas y el job las puede leer con otra consulta (23e).
9. `PREGUNTA ABIERTA:` **¿bytes después de EOI se quitan o se rechazan?** Opción asumida: se quitan (decisión 6).

### Contradicciones o huecos de los documentos que encontré

1. **RN-143 frente a RN-144.** RN-143 dice que mientras la foto exigida no llega "el método queda `Pending`" hasta la ventana offline + 7 días; RN-144 manda a revisión un marcaje con "`Pending` > 24 h". Leídas juntas, todo marcaje cuya foto tarda más de un día iría a revisión mucho antes del *watchdog*. Lo resuelve el diseño de `SelfieEvidenceEvaluator` (23e); se propone aclararlo en 03.
2. **`EvidenceReencoded` "Sync".** 06 §3.6.1 la lista como detector `Sync` y `SignalDetection.Sync` dice "en el camino del marcaje", pero la foto llega después de que el marcaje se aceptó (05 §6.4): la señal se detecta en el `PUT` y se encadena como `PunchSignalAdded`, como una asíncrona (23c).
3. **SAS.** SEC-035 todavía menciona una SAS de ≤ 5 min para la descarga; D33 y 05 §7.5 dicen sin SAS (05 §23 punto 6 ya lo registra). 23d no usa SAS.
4. **"Recodificación" y MetadataExtractor.** 10 y 05 §7.5 dicen que el servidor recodifica y nombran MetadataExtractor (que solo lee metadatos, no los quita). 23a quita sin pérdida y sin dependencias (pregunta 1).
5. **Prefijo de la ruta.** 06 guarda en `BlobPath` el contenedor y el nombre (`selfies/{tenantId}/…`), a diferencia de `ImportJob.BlobPath` (`{tenantId}/{guid}`); TST-052 y 05 §4.5 (6) hablan del prefijo `{tenantId}/`. 23a sigue 06 al pie de la letra y comprueba la ruta completa (decisión 9).
6. **07 sin 400 y con un 409 ambiguo** (preguntas 3 y 4); sin código para después de la retención (pregunta 5).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| SEC-043 (≤ 2 MB, tipo real), 07 (`PayloadTooLarge`, `UnsupportedMediaType`, `SelfieHashMismatch`, `Content-Digest`), 05 §14 | `SelfieImageInspector`, `JpegStructure` | `SelfieImageInspectorTests`, `JpegStructureTests` |
| SEC-043 CA (EXIF de GPS → la imagen guardada no conserva EXIF), RN-143 (`EvidenceReencoded`), 06 `StoredSha256` | `SelfieMetadataStripper` | `SelfieMetadataStripperTests` (una foto real de Pillow con Exif de GPS, ICC y comentario queda igual a la misma foto guardada sin ellos) |
| 06 `BlobPath`, 05 §4.5 (6) y §13, TST-052 (parte pura) | `SelfieBlobPath` | `SelfieBlobPathTests` |
| D27, D28, 06 `RetainUntilUtc`/`ENT-RetentionPolicy`, 08 §8 | `SelfieRetention` | `SelfieRetentionTests` |
| RN-143, D35, 06 §3.6.1, TST-082 (predicado) | `EvidenceWatchdog` | `EvidenceWatchdogTests` |
| 06 `CK_PunchEvidence_Status` | `EvidenceStatus` | (vocabulario; lo usan las pruebas del *stripper* y del *watchdog*) |
| D11, ADR-007 §5, RF-VER-008 CA2, 08 §4.2 | `ArchitectureRules.NoFacialRecognition` | `RealSolutionTests.R12_…`, `FixtureTests.R12_…` (4) |

Sin `[Trait("TST", …)]`: TST-052 y TST-082 son de integración (I) y 23a solo cubre su parte pura; RF-VER-008 y SEC-043 no se agregan a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt` hasta que el bloque los cubra completos.

### Pruebas

Nuevas: 145 casos (35 métodos) en `tests/Jornada.Modules.TimeTracking.Tests/Evidence/` y 5 en `Jornada.ArchitectureTests` (cuatro sobre el fixture y una sobre la solución real). Los JPEG de prueba son dos salidas reales de Pillow 13 (una imagen de 16×16 de un degradado, sin personas: una de línea base con Exif de GPS inventado, ICC y comentario, y una progresiva con DRI y marcadores de reinicio en sus diez barridos) y JPEG sintéticos armados segmento por segmento (`Jpegs`).

Resultado en esta rama (26-dic-2026): la solución compila en Release con `-warnaserror` sin advertencias; `Jornada.Modules.TimeTracking.Tests` 684 (539 antes), `Jornada.ArchitectureTests` 246 (241 antes) y `Jornada.Repo.Tests` 42, todas en verde; `dotnet format` sin cambios en los archivos `.cs` tocados; `check_banned_packages`, `check_rf_tests` y `check_sec_tests` en verde.

```bash
export PATH=/root/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 TESTINGPLATFORM_TELEMETRY_OPTOUT=1
dotnet build Jornada.slnx -c Release -warnaserror
dotnet test --project tests/Jornada.Modules.TimeTracking.Tests -c Release --no-build
dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build
dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build
dotnet format Jornada.slnx --verify-no-changes --no-restore --include <archivos .cs tocados>
python3 tools/check_banned_packages.py && python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py
```

### Mutaciones manuales

Una por vez sobre el árbol de trabajo (restaurado después de cada una), compilando en Debug con `-p:TreatWarningsAsErrors=false` y corriendo las pruebas de `Evidence/` (o las de la regla 12). **51 mutaciones: 50 mueren y 1 sobrevive, equivalente (M16).** Las siete de la máquina de estados (último reintento en `now ≥ RetainUntilUtc`, 204 que vuelve a guardar, 422 en lugar de 409 tras guardar, `Deleted` que acepta, `HashMismatch` final, el estado antes de la petición rota, un `HashMismatch` que se mueve a sí mismo) se midieron antes de moverla a 23c y murieron todas; se repiten en 23c.

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| M01 | El límite de 2 MB con un byte más | `SelfieImageInspector.MaxBytes` | `Two_megabytes_…` |
| M02 | `body.Length > MaxBytes` → `>=` | `SelfieImageInspector` | `Two_megabytes_…` |
| M03 | Se acepta el cuerpo vacío | `SelfieImageInspector` | `An_empty_body_…` |
| M04 | Se ignora un `Content-Digest` que no es de los bytes | `SelfieImageInspector` | `Bytes_that_do_not_match_their_content_digest_…` |
| M05 | No se compara el hash firmado | `SelfieImageInspector` | `Another_photo_arrived_whole_…` |
| M06 | El prefijo `sha-256=:` sin distinguir mayúsculas | `TryReadContentDigest` | `Any_other_form_of_content_digest_…` |
| M07 | Se acepta base64 no canónico | `TryReadContentDigest` | `Any_other_form_of_content_digest_…` |
| M08 | APP0 JFIF se conserva con cualquier longitud ≥ 14 | `JpegStructure.IsMetadata` | `Only_the_exact_jfif_and_adobe_…` |
| M09 | Se conserva la miniatura de JFIF | `JpegStructure.IsMetadata` | `Only_the_exact_jfif_and_adobe_…` (2) |
| M10 | Se quita la cabecera Adobe | `JpegStructure.IsMetadata` | 2 pruebas (`Only_the_exact_jfif_and_adobe_…`, entre ellas) |
| M11 | Se conserva COM | `JpegStructure.IsMetadata` | 4 pruebas |
| M12 | Se conserva lo que sigue a EOI | `JpegStructure.Walk` | 3 pruebas |
| M13 | Se conserva APP2 (ICC) | `JpegStructure.IsMetadata` | 3 pruebas (la foto de Pillow, entre ellas) |
| M14 | Se rechaza el SOF2 progresivo | `JpegStructure.IsFrame` | 7 pruebas |
| M15 | Se acepta el SOF3 sin pérdida | `JpegStructure.IsFrame` | 2 pruebas |
| M16 | `end > bytes.Length` → `>=` | `JpegStructure.Walk` | **Sobrevive, equivalente:** un segmento que llega justo al final de los datos ya es `Truncated` en el siguiente paso, porque un JPEG termina en EOI |
| M17 | Se acepta un SOF de 12 bits | `IsValidFrame` | `Bytes_that_are_not_a_jpeg_…` |
| M18 | Se aceptan 5 componentes en el SOF | `IsValidFrame` | `Bytes_that_are_not_a_jpeg_…` |
| M19 | No se comprueba la longitud del SOF | `IsValidFrame` | 2 casos |
| M20 | Se acepta un SOS antes del SOF | `JpegStructure.Walk` | `Bytes_that_are_not_a_jpeg_…` |
| M21 | Se acepta un segundo SOF | `JpegStructure.Walk` | `Bytes_that_are_not_a_jpeg_…` |
| M22 | Se acepta EOI sin barrido | `JpegStructure.Walk` | `Bytes_that_are_not_a_jpeg_…` |
| M23 | Un `RSTn` termina el barrido | `EndOfEntropyData` | 33 pruebas |
| M24 | `FF 00` termina el barrido | `EndOfEntropyData` | 30 pruebas |
| M25 | Longitud de segmento 1 aceptada | `JpegStructure.Walk` | `Bytes_that_are_not_a_jpeg_…` |
| M26 | El *stripper* siempre devuelve `Stored` | `SelfieMetadataStripper` | `A_photo_with_gps_exif_…` |
| M27 | El *stripper* nunca da `EvidenceReencoded` | `SelfieMetadataStripper` | `A_photo_with_gps_exif_…` |
| M28 | El día de la ruta sin ceros a la izquierda | `SelfieBlobPath.Day` | 2 pruebas |
| M29 | El día de la ruta en la Ciudad de México, no en UTC | `SelfieBlobPath.For` | `The_path_is_the_container_…` |
| M30 | Se acepta un id versión 7 (el `PunchId`) | `SelfieBlobPath.For` | `The_id_is_a_random_version_4_id_…` |
| M31 | No se comprueba el tenant al leer | `SelfieBlobPath.IsOf` | 3 pruebas |
| M32 | El tenant sin distinguir mayúsculas | `SelfieBlobPath.IsOf` | `Anything_but_the_exact_form_…` |
| M33 | Se aceptan segmentos de más | `SelfieBlobPath.IsOf` | `Anything_but_the_exact_form_…` |
| M34 | No se comprueba la forma minúscula del id | `SelfieBlobPath.IsOf` | `Anything_but_the_exact_form_…` |
| M35 | Se acepta un id versión 7 al leer | `SelfieBlobPath.IsOf` | `Anything_but_the_exact_form_…` |
| M36 | Retención mínima 29 días | `SelfieRetention.RetainUntil` | `A_policy_outside_30_to_180_days_…` |
| M37 | Retención máxima 181 días | `SelfieRetention.RetainUntil` | `A_policy_outside_30_to_180_days_…` |
| M38 | Una retención toma la última, no la mayor (puede acortar) | `SelfieRetention.Extend` | `A_hold_only_extends_…` |
| M39 | `IsKept` con `>=` | `SelfieRetention.IsKept` | `The_retain_until_instant_…` |
| M40 | El *watchdog* vence en `DueAt` (`>=`) | `EvidenceWatchdog` | `Evidence_not_received_is_due_strictly_…` |
| M41 | Gracia de 6 días | `EvidenceWatchdog.Grace` | `Evidence_not_received_is_due_strictly_…` |
| M42 | El *watchdog* ignora `HashMismatch` | `EvidenceWatchdog` | `Only_a_required_photo_…` |
| M43 | Ventana hasta 169 h | `EvidenceWatchdog` | 4 casos |
| M44 | El *watchdog* persigue una foto opcional | `EvidenceWatchdog` | 2 casos |
| A01 | `Google.Cloud.Vision` no es facial | regla 12 | 2 pruebas |
| A02 | Se ignora un tipo con `Face` bajo un SDK de visión | regla 12 | `R12_reports_each_facial_sdk_…` |
| A03 | El archivo de proyecto distingue mayúsculas | regla 12 | `R12_reads_the_packages_…` |
| A04 | Cualquier tipo puede usar `IFaceVerificationProvider` | regla 12 | `R12_only_the_face_verification_evaluator_…` |
| A05 | No se reporta la regla vacía | regla 12 | `R12_a_clean_module_…` |
| A06 | No se lee `ProjectReference` | regla 12 | `R12_reads_the_packages_…` |
| A07 | Un tipo local en `Azure.AI.Vision.Face` usado desde `TimeTracking/Punches` (el mutante de la solución real que pide el README de las pruebas de arquitectura) | `src/` (copia temporal) | `R12_the_module_that_holds_the_selfies_…` (solución real) |

## Cambios a docs propuestos

Para un PR de documentación (ninguno se hizo aquí; `docs/normative/**` no se tocó):

1. **07 `Punches_UploadSelfie`:** agregar `400 ValidationFailed` (cuerpo vacío; `Content-Digest` ausente, mal formado o que no corresponde a los bytes); aclarar que un reintento con la misma foto firmada después de guardada responde 204 y que 409 `SelfieAlreadyStored` es para bytes distintos; definir el código de una subida después de la retención.
2. **06 §3.6.1:** el detector de `EvidenceReencoded` es "al recibir la foto (`PUT`), encadenada como `PunchSignalAdded`", no `Sync`.
3. **05 §7.5 y 10 BLK-F1-023:** "recodificación si trae EXIF" → "eliminación sin pérdida de los segmentos de metadatos (o recodificación de píxeles si el dueño lo decide)"; quitar la mención a MetadataExtractor o decir "lector propio sin dependencias".
4. **03 RN-143 y RN-144:** aclarar cómo convive el `Pending` del método selfie (hasta ventana + 7 días) con la revisión por `Pending > 24 h`.
5. **06 `PunchEvidence.BlobPath`:** aclarar que la columna guarda contenedor y nombre, que la comprobación de prefijo es sobre el nombre `{tenantId}/` y que el `{uuid}` es aleatorio (versión 4), no el `PunchId`; y que `StoredSha256` es el hash del JPEG en claro guardado.
6. **11 TST-052:** nombrar la comprobación de la ruta de la selfie (`IsOf`) junto a la del blob de otro tenant.
7. **08 SEC-035:** quitar la SAS de descarga (ya registrado en 05 §23 punto 6).
