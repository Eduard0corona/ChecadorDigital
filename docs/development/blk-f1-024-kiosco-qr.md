# BLK-F1-024 — Kiosco: emparejamiento y QR rotativo (Organization y TimeTracking)

> **Estado (14-dic-2026):** en curso. Parte 24a (el núcleo puro del QR rotativo, §1) en esta rama; las demás, planeadas abajo.
>
> El bloque (10 BLK-F1-024) comprueba la presencia física con un QR que cambia, en cualquier tablet: `apps/kiosk` (Expo, tema claro fijo), UX-060, UX-061 y UX-093 (web: código de emparejamiento de 10 min, monitoreo, desactivar, rotar secreto); `POST /api/v1/kiosks/pair` con la llave del kiosco y un cliente OpenIddict `private_key_jwt` limitado a su centro; latido de 60 s y `KioskHeartbeatMonitorJob` (alerta a los 15 min); el QR HMAC estilo TOTP calculado con la hora confiable del kiosco (funciona sin conexión); rotación cada 90 días y revocación inmediata (con `kiosk:drain` 7 días salvo motivo `Compromised`, 05 §7.4); `RotatingQrEvaluator` (ventana ±1, `QrTokenExpired`, firma falsa → `Reject`) y el detector asíncrono `QrTokenReplayed`. Implementa RF-ADM-016, RF-VER-004; RN-142 (QR), RN-151 (parcial); SEC-017, SEC-018; ADR-006; UX-060, 061, 093; ENT-Kiosk, ENT-KioskStatus, ENT-KioskPairingCode; API-Kiosks. Terminado cuando RF-VER-004 CA1–CA3, RF-ADM-016 CA1–CA3, TST-062 y TST-063 pasen y un kiosco aguante 24 h continuas sin reinicio. No incluye la estación de marcaje con PIN o credencial (BLK-F2-002).
>
> **Por qué empieza ahora.** 10 hace depender el bloque de BLK-F1-012 (app en línea) y BLK-F1-018 (señales). D60 (README §1.3, ratificada con la fusión del PR de documentación #333) dice que ninguna capacidad de backend que funcione sin la app la espera, y nombra este bloque: "El kiosco/QR separa su núcleo de backend y los flujos que no requieren app". Lo de BLK-F1-018 que hace falta ya está en `main` (catálogo de señales, señales asíncronas de 18b, `ImpossibleTravelDetector` como modelo de detector). Se construye primero el núcleo de backend; `apps/kiosk` y todo lo que necesita la app o un dispositivo real espera (ver la columna "Bloqueada por" del plan).
>
> **ADR-006 sigue *Propuesto*** (principio aprobado en D8, mecanismo no; README §1.3 y `registro-de-aprobaciones.md` §3). La parte 24a no depende de su aceptación: el algoritmo del QR está también en 05 §7.3, que sí está en la cadena de precedencia (AGENTS.md regla 1), y coincide con ADR-006 decisión 1. La identidad del kiosco con `private_key_jwt` (24c) solo la fijan ADR-006 decisión 6, ADR-008 punto 5 y 05 §7.4 (PREGUNTA ABIERTA 1).

## Lo que ya existe y lo que agrega este bloque

| Viene de | Qué ya está | Qué agrega 024 |
|---|---|---|
| BLK-F1-002, F1-005 | `VerificationMethod.RotatingQr` y `PunchChannel.Kiosk` en el vocabulario; la regla por defecto `OnSite` pide `(RotatingQr o Geofence)`; el código corto del tenant (4 símbolos de Crockford, `TenantVocabulary`). | El núcleo del QR (24a) y su evaluador (24d). Hoy un método `RotatingQr` sin evaluador da `Indeterminate` (`PunchVerification`). |
| BLK-F1-006, F1-007, F1-010 | La tubería del marcaje con `IMethodEvaluator` (`GeofenceEvaluator`, `WebIpEvaluator`, `FreeLocationEvaluator`), `AttemptReason.QrSignatureInvalid`, `RiskSignalCode.QrTokenExpired`/`QrTokenReplayed`, RN-144 en `InitialStatus`. **El marcaje solo acepta el canal web**: el sobre firmado de la app y del kiosco espera a BLK-F1-011/013 (`RecordPunch`: "el sobre firmado de la app y del kiosco todavía no se recibe"). | `RotatingQrEvaluator`, `evidence.qr`, `QrWindow` y el `qr` del cuerpo encadenado (24d). |
| BLK-F1-018 | Señales asíncronas (`PunchSignalAdded` + `PunchStatusChanged`) y su consumidor de `PunchRecordedV1`. | El detector `QrTokenReplayed` (24g). |
| BLK-F1-021 | El núcleo de notificaciones y el centro in-app (21a–21c). | La alerta de kiosco sin latido (24e). |
| BLK-F0-004, ADR-004 | Cifrado de sobre con la DEK del tenant (`IKeyRing`). | `QrSecretCipher` (24b). |
| — | Nada de `org.Kiosk`, `org.KioskStatus`, `org.KioskPairingCode`, API-Kiosks ni cliente OpenIddict de kiosco. | Todo eso (24b, 24c, 24e, 24f). |

## Plan de partes

Cada parte se fusiona sola y deja `main` verde. Ninguna toca `docs/normative/**`.

| Parte | Qué | Depende de | Bloqueada por |
|---|---|---|---|
| **24a** (§1, esta rama) | Núcleo puro del QR: formato `JQR1` y su forma canónica, ventana, HMAC truncado, emisión, verificación en tiempo constante, vectores dorados compartibles con la app, y la fila "QR rotativo" de RN-142 como resultado de método. Sin tablas, rutas, migraciones ni OpenAPI. | — | Nada. |
| **24b** | Esquema: `org.Kiosk` (con `QrSecretCipher` cifrado con la DEK del tenant y `CK QrStepSeconds 15–120`), `org.KioskStatus` (latido, `UPDATE` en sitio, separado por `RowVersion`), `org.KioskPairingCode` (`CodeHash`, 10 min, un uso; R-OPS 7 días) con RLS, filtros de EF y cobertura de la suite de RLS; migración solo de expansión. Generación del código corto del kiosco (4 símbolos de Crockford, único por tenant). | 24a | PREGUNTA ABIERTA 3 (secretos anteriores tras rotar): sin respuesta se construye con un solo secreto, como 06, y la rotación (24f) queda bloqueada. |
| **24c** | Emparejamiento: `POST /kiosks`, `POST /kiosks/{id}/pairing-codes` (DEV, ADM), `POST /kiosks/pair` anónimo (`auth-sensitive`, rate limit; resuelve el tenant por su código corto antes de tocar tablas con RLS, 06 §4) que registra la llave pública, crea el cliente OpenIddict `kiosk:{id}` con su JWKS (`private_key_jwt`, RFC 7523, alcance `kiosk:punch kiosk:qr`, vida 10 min, limitado al centro) y entrega `K_kiosk` una sola vez; `GET /kiosks/me/config`. TST-063 (código vencido o reutilizado, otra llave → 401). Prueba de integración con una llave P-256 de software solo en pruebas. | 24b | La atestación del kiosco (Key Attestation / App Attest) necesita la app y un dispositivo real (D60: nunca se simula una atestación exitosa en producción): PREGUNTA ABIERTA 4. ADR-006 sin aceptar: PREGUNTA ABIERTA 1. Entropía del código: PREGUNTA ABIERTA 5. |
| **24d-1** | El QR en Organization y TimeTracking sin canal nuevo: `IOrganizationQueries.CheckRotatingQrAsync(texto, hora confiable, …)` (lee el kiosco por su código corto, descifra `K_kiosk` sin que salga del módulo, revisa estado a la hora confiable y llama a 24a); `RotatingQrEvaluator : IMethodEvaluator` con la fila de RN-142 de 24a; `PunchFacts.Qr`. Pruebas de la consulta contra SQL y del evaluador con consultas falsas. | 24a, 24b | PREGUNTA ABIERTA 6, 7 y 8 (kiosco desconocido, revocado y "trabajador habilitado en ese centro"). |
| **24d-2** | `evidence.qr` en el sobre de la app, `QrWindow` (y el kiosco identificado, RF-VER-004 CA1) en `time.Punch`, el `qr` del cuerpo de `PunchRecorded` (05 §5.3) y `PunchNotRecorded`/`AttemptRecorded` con `QrSignatureInvalid`. RF-VER-004 CA1 y CA2 de punta a punta. | 24d-1 | El canal App con sobre firmado (BLK-F1-011/013, solo móvil por D60). El esquema del objeto `qr` del cuerpo encadenado no está en 05/06 (cambio a docs). |
| **24e** | Latido: `POST /kiosks/me/heartbeat` (cola, batería, versión, modo dedicado) y `KioskHeartbeatMonitorJob` cada minuto (alerta in-app al administrador de dispositivos a los 15 min sin latido, sin datos personales). RF-ADM-016 CA2. | 24c | BLK-F1-021 para entregar la alerta (en curso). |
| **24f** | Rotación y revocación: `POST /kiosks/{id}/rotate-qr-secret` (y la automática de 90 días), `GET /kiosks/me/qr-secret`, `POST /kiosks/{id}/revoke` (retira `kiosk:punch`/`kiosk:qr` al instante; `kiosk:drain` 7 días salvo `Compromised`, 05 §7.4, 07 §4.6), estado del kiosco en cada marcaje con caché de 30 s. RF-ADM-016 CA3 y la parte "tras desactivar, sus QR son inválidos" de TST-062. | 24c, 24d-1 | PREGUNTA ABIERTA 3 (secretos anteriores) y 9 (cambio de paso). |
| **24g** | Detector asíncrono `QrTokenReplayed` (High) al consumir `PunchRecordedV1`, como `ImpossibleTravelDetector`: el texto canónico del QR (24a) es la clave; "mismo código desde dispositivos a > 1 km o fuera de la geocerca del centro del kiosco". RF-VER-004 CA3 y su parte de TST-062. | 24d-2, BLK-F1-018 | El canal App (como 24d-2). PREGUNTA ABIERTA 10 (umbral y marcajes sin ubicación). |
| **24h** | UX-093 en la web: alta de kiosco, código de emparejamiento de 10 min, monitoreo (último latido, cola, batería, versión), desactivar y rotar secreto. | 24c, 24e, 24f | — |
| **24i** | Cierre: trazabilidad, registro de RF-ADM-016, RF-VER-004, SEC-017 y SEC-018 en los *gates* solo con todos sus CA cubiertos de punta a punta, cambios a docs consolidados. | todas | Lo que espera a la app (abajo). |

**Lo que espera a la app (D60) y queda fuera de estas partes:** `apps/kiosk` (Expo, `@jornada/device-keys`, hora confiable monotónica de ADR-005 para emitir el QR sin conexión, `expo-keep-awake`), UX-060 y UX-061, la atestación real del kiosco, la variante `JEQ1` (el kiosco escanea el QR de la app del trabajador, 05 §7.3; no está asignada a ningún bloque: PREGUNTA ABIERTA 11), la parte de RF-ADM-016 CA1 "empieza a mostrar QR", RF-VER-004 CA1–CA3 de punta a punta (el QR lo escanea la app), y la prueba de 24 h continuas del kiosco. La app del kiosco se comprueba contra los vectores de 24a (`tests/fixtures/rotating-qr/jqr1-vectors.json`).

## Decisiones del bloque

Valen para todas las partes; cada una se aplica en la parte que la usa.

- **Nunca se descarta un marcaje real por su QR** (D18). Solo una firma falsa es `Reject` (RN-142, atribuible: `PunchAttempt` `QrSignatureInvalid`); un QR vencido, ilegible o ausente deja el marcaje "en revisión" salvo que otro método de su grupo pase.
- **El secreto `K_kiosk` no sale del módulo que lo guarda** (Organization, dueño de `org.Kiosk`, 05 §4): TimeTracking recibe un resultado, nunca el secreto, igual que con las geocercas (`EvaluateGeofencesAsync`). El núcleo lo recibe del llamador, nunca lo copia, imprime ni pone en una excepción, y no hay ninguna constante secreta en el código.
- **El servidor verifica con la hora confiable del marcaje** (RN-142: `ventana(TrustedTimestamp)`, RN-007), nunca con la del dispositivo ni con `DateTime.Now`.
- **Sin datos personales:** el QR no lleva ninguno; los logs y las señales nombran resultados, nunca el texto del QR.

## 1. El núcleo puro del QR rotativo (parte 24a)

Código puro e `internal`, sin EF, ASP.NET, reloj ni almacén; ningún endpoint, esquema, migración ni cambio de `openapi/v1.json`.

| Qué | Dónde | Cómo |
|---|---|---|
| Resultado del QR (contrato) | `Organization.Contracts/Verification/RotatingQrResult.cs` | `Valid`, `Expired`, `SignatureInvalid`, `Malformed`: lo que el núcleo puede decir sin el almacén. 24d agrega los resultados que necesitan el kiosco guardado. |
| Kiosco del QR | `Organization/Domain/Kiosks/RotatingQrKiosk.cs` | Lo que el QR firma además del secreto: código corto del tenant (solo dentro del HMAC), código corto del kiosco y paso (15–120 s, 06 `CK`). Valida ambos códigos (4 símbolos de Crockford en mayúsculas) y el paso. No guarda el secreto. |
| Texto del QR | `Organization/Domain/Kiosks/RotatingQrToken.cs` | `JQR1.{kioskShort}.{window}.{mac}`; `TryParse` estricto y sin excepciones (prefijo exacto, 4 campos, ventana decimal sin signo ni ceros a la izquierda dentro de un `long`, HMAC de 26 símbolos de Crockford con los dos bits finales en cero, longitud de 38 a 56). Un token tiene un solo texto. `ToString()` no lo imprime. |
| Emisión y verificación | `Organization/Domain/Kiosks/RotatingQrCodes.cs` | `Window(at, paso)` = `floor(unixSeconds / paso)` (también antes de la época); `Issue(secreto, kiosco, horaConfiable)` o `Issue(secreto, kiosco, ventana)`; `Verify(secreto, kiosco, token, horaConfiable)`: primero el HMAC con `CryptographicOperations.FixedTimeEquals` (`SignatureInvalid`), después la diferencia de ventanas: a lo más 1 (`Valid`) o más (`Expired`), sin desbordamiento (`Int128`). `RotatingQrCheck` lleva la ventana leída (06 ENT-Punch `QrWindow`) solo si el HMAC es del kiosco. Un secreto que no mide 32 bytes o un kiosco distinto del que nombra el QR son errores del llamador (`ArgumentException`), nunca un veredicto. |
| Fila "QR rotativo" de RN-142 | `TimeTracking/Domain/RotatingQrMethod.cs` | `Valid` → `Pass`; `Expired` → `Fail` + `QrTokenExpired` (Medium, Sync); `SignatureInvalid` → `Fail` + `Reject` `QrSignatureInvalid`; `Malformed` o sin QR → `Fail` sin señal ni `Reject`. Como `IpCheck` y `FreeLocation`. |
| Vectores dorados | `tests/fixtures/rotating-qr/jqr1-vectors.json` (enlazado en `Jornada.Modules.Organization.Tests`) | Escritos por una implementación independiente con solo la biblioteca estándar de Python (no versionada); 11 de emisión (pasos 15, 30 y 120; época; bordes de ventana; otro tenant; otra llave), 17 de verificación (bordes −2/−1/+1/+2, foto de 5 min de TST-062, antes de la época, firma alterada, ventana movida, otro tenant, otra llave) y 33 textos mal formados. Las llaves son de prueba (`testKeyHex`); la app del kiosco debe pasar los mismos. |
| Pruebas | `tests/Jornada.Modules.Organization.Tests/Kiosks/RotatingQrVectorTests.cs`, `RotatingQrCodesTests.cs`; `tests/Jornada.Modules.TimeTracking.Tests/RotatingQrMethodTests.cs` | 99 casos en Organization (62 de los vectores y 37 de reglas) y 7 en TimeTracking. |

**Decisiones y `SUPUESTO:` de 24a:**

- `SUPUESTO:` **"base32" es el alfabeto de Crockford**, bit más significativo primero y sin relleno: 26 símbolos, el último con los 3 bits finales y dos bits en cero. ADR-006 y 05 §7.3 no nombran el alfabeto; todos los base32 del producto son de Crockford (los códigos cortos de tenant y kiosco de este mismo texto, la huella del comprobante, el folio, los códigos de activación), y el relleno `=` no está en el modo alfanumérico del QR. Todo el texto (mayúsculas, dígitos y puntos) cabe en ese modo: 45 caracteres con paso de 30 s.
- `SUPUESTO:` **"trunc128" son los 16 bytes de la izquierda** del HMAC-SHA256 (RFC 2104 §5), no el truncado dinámico de HOTP (RFC 4226 §5.3); 05 §7.3 pide "HMAC completo, truncado a 128 bits".
- `SUPUESTO:` **el mensaje del HMAC son los bytes ASCII** de `JQR1|tenantShort|kioskShort|window` con la ventana en decimal canónico, como la escribe el QR.
- `SUPUESTO:` **los dos códigos cortos tienen 4 símbolos de Crockford**. El del tenant ya los tiene (BLK-F1-002 §11); 06 permite hasta 6 al del kiosco (`vc(6)`) y sus ejemplos tienen 4 (`8H2M` en 07, `K7Q3` en 05 §6.2). El alfabeto además impide que un campo contenga el separador `|`.
- `SUPUESTO:` **la lectura es estricta**: minúsculas, alias de Crockford (`O`, `I`, `L`), espacios, relleno, campos de más o de menos y ceros a la izquierda son `Malformed`. Un kiosco genuino escribe exactamente la forma canónica y el lector de QR devuelve lo que el QR contiene; además, un texto único por token es lo que permite a 24g reconocer el mismo código. El patrón de 07 (`^(JQR1|JEQ1)\.[A-Za-z0-9._-]{8,120}$`) es más amplio y se queda como frontera de la API.
- `SUPUESTO:` **un texto mal formado o la falta de QR dan `Fail`, no `Reject`** (PREGUNTA ABIERTA 2). RN-142 solo rechaza la firma falsa; un texto sin HMAC no tiene firma que sea falsa, y D18 manda dejar el marcaje "en revisión". Quien quisiera evitar el `Reject` de una firma falsa enviando basura obtiene lo mismo que no enviando QR: revisión humana, nunca `Valid`.
- **El HMAC se revisa antes que la ventana:** un QR falso nunca es `Expired` y su ventana no se guarda (es dato del atacante).
- **El paso no va firmado** (05 §7.3): elige la ventana. Un cambio de paso con capturas sin sincronizar interpretaría mal sus ventanas (PREGUNTA ABIERTA 9).
- **Sin secretos en el código:** el secreto siempre lo inyecta el llamador; las pruebas usan llaves fijas de prueba.

**Trazabilidad de 24a:**

| Requisito, regla o cláusula | Código | Pruebas |
|---|---|---|
| RF-VER-004, descripción (tenant, kiosco, ventana y HMAC estilo TOTP; 30 s configurable 15–120; ± 1 ventana; sin conexión). Sin CA completo: CA1–CA3 necesitan el marcaje con QR (24d-2) y el detector (24g) | `RotatingQrCodes`, `RotatingQrToken`, `RotatingQrKiosk` | `RotatingQrVectorTests.RF_VER_004_a_kiosk_issues_the_token_of_the_vector_for_its_trusted_time`; `RotatingQrCodesTests.RF_VER_004_a_window_starts_on_a_multiple_of_the_step_and_ends_one_tick_before_the_next`, `RF_VER_004_a_token_is_a_short_text_of_the_alphanumeric_mode_of_a_QR_and_reads_back_to_itself` |
| RN-142, fila "QR rotativo": firma HMAC, `abs(ventana_QR − ventana(TrustedTimestamp)) ≤ 1`, ventana fuera → `QrTokenExpired`, firma falsa → `Reject` ("kiosco activo" es de 24d-1) | `RotatingQrCodes.Verify`, `RotatingQrMethod.Of` | `RotatingQrVectorTests.RN_142_the_server_verifies_the_token_of_the_vector_as_the_vector_says`; `RotatingQrCodesTests.RN_142_a_QR_checks_the_punch_within_one_window_either_way_and_is_expired_from_two`, `RN_142_every_altered_symbol_of_the_HMAC_is_a_false_signature_and_never_names_a_window`, `RN_142_the_HMAC_is_checked_before_the_window_so_a_forged_old_QR_is_a_false_signature_not_an_expired_one`; `RotatingQrMethodTests.RN_142_a_valid_QR_passes_without_a_signal_or_a_reject`, `RN_142_an_expired_QR_fails_with_the_medium_synchronous_signal_QrTokenExpired_of_the_catalogue`, `RN_142_a_false_signature_is_the_attributable_reject_QrSignatureInvalid_and_never_a_signal` |
| RN-141 (ejemplo "QR caducado + geocerca + selfie → Pass") y RN-144 | `RotatingQrMethod` con `PunchVerification` e `InitialStatus` existentes | `RotatingQrMethodTests.RN_141_an_expired_QR_whose_group_passes_by_the_geofence_passes_the_rule_but_its_medium_signal_still_sends_the_punch_to_review` |
| D18, RN-143/RN-144 (solo la firma falsa es `Reject`; nada más descarta) | `RotatingQrMethod` | `RotatingQrMethodTests.Only_a_false_signature_keeps_the_punch_as_an_attempt_every_other_result_records_it`, `A_text_that_is_not_a_QR_or_no_QR_at_all_fails_the_method_without_a_signal_or_a_reject` |
| 06 §3.6.1 `QrTokenExpired` (Medium, Sync) y `QrSignatureInvalid` (atribuible) | `RotatingQrMethod` | las de RN-142 de `RotatingQrMethodTests` |
| ADR-006 decisión 1 y 05 §7.3 (formato, HMAC sobre tenant, kiosco y ventana, ~50 caracteres) | `RotatingQrCodes.Mac`, `RotatingQrToken` | `RotatingQrCodesTests.ADR_006_the_HMAC_binds_the_tenant_the_kiosk_and_the_window_so_each_change_gives_another_token`; los 61 vectores |
| ADR-006 decisión 2 (`K_kiosk` de 256 bits) | `RotatingQrCodes` (`SecretLength`) | `RotatingQrCodesTests.A_secret_of_other_than_256_bits_is_refused_without_repeating_it` |
| 06 ENT-Kiosk (`ShortCode`, `QrStepSeconds` CK 15–120) | `RotatingQrKiosk` | `A_step_outside_15_to_120_seconds_is_refused`, `The_steps_at_the_bounds_are_valid`, `A_short_code_is_four_symbols_of_Crockfords_base32_in_capitals` |
| 06 ENT-Punch `QrWindow` | `RotatingQrCheck.Window` | vectores de verificación; `The_greatest_window_reads_and_is_far_from_any_trusted_time_without_an_overflow` |
| TST-062, parte unitaria ("foto del QR de hace 5 min → `QrTokenExpired`", "MAC falso → `Reject`"). La reutilización y "tras desactivar el kiosco" son de 24f y 24g | `RotatingQrCodes`, `RotatingQrMethod` | vector "a photo of the QR used 5 minutes later (TST-062)"; `RN_142_every_altered_symbol_…`; `RN_142_a_false_signature_…` |
| AI-01 §4.9 (NodaTime) y §4.12 (secretos) | `Instant`, `Duration`; secreto inyectado | `The_windows_before_the_epoch_round_towards_the_start_of_time`, `Neither_a_token_nor_a_kiosk_prints_more_than_it_must`, `A_secret_of_other_than_256_bits_is_refused_without_repeating_it` |

Las pruebas usan `RF_VER_004_…` y `RN_142_…` sin `CA`, ninguna `SEC_017_…`, y ni RF-VER-004 ni SEC-017 se agregan a `tools/gates/implemented-rf.txt` o `implemented-sec.txt`: 24a no completa ningún CA de punta a punta.

**Mutaciones** (una a la vez sobre el código, con la suite del QR): 16 detectadas y 1 equivalente.

| Mutación | Pruebas que fallan |
|---|---|
| Tolerancia de ventana 1 → 0 | 8 |
| Tolerancia de ventana 1 → 2 | 9 |
| Comparación en tiempo constante → `SequenceEqual` | 0: **equivalente** (mismo resultado; el tiempo constante no es observable en una prueba funcional, y por eso el código usa `FixedTimeEquals`) |
| Comparar solo los primeros 8 bytes del HMAC | 2 |
| Ventana truncada hacia cero en lugar de `floor` | 2 |
| Verificar con paso fijo de 30 s en lugar del del kiosco | 4 |
| Saltarse la revisión de la firma | 6 |
| Quitar el tenant del mensaje del HMAC | 25 |
| Truncar con los últimos 16 bytes | 24 |
| Revisar la ventana antes que el HMAC | 1 |
| No rechazar un kiosco distinto del del QR | 1 |
| Aceptar bits de relleno distintos de cero | 2 |
| Aceptar ceros a la izquierda en la ventana | 1 |
| Aceptar minúsculas en el HMAC | 1 |
| `Malformed` como firma falsa (`Reject`) | 2 |
| `Expired` sin su señal | 2 |
| Firma falsa sin `Reject` | 2 |

**Verificación local:** `dotnet restore --locked-mode Jornada.slnx`; `dotnet build Jornada.slnx -c Release -warnaserror` (0 advertencias, `openapi/v1.json` sin cambios); `Jornada.Modules.Organization.Tests` 633 (99 nuevas), `Jornada.Modules.TimeTracking.Tests` 475 (7 nuevas), `Jornada.ArchitectureTests` 225, `Jornada.Repo.Tests` 42, todas verdes; `dotnet format whitespace --verify-no-changes` sobre los archivos tocados; `check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py`, `check-pins.py` y `check_conventional_commits.py` en verde. Sin Docker: 24a no tiene pruebas de integración.

## `PREGUNTA ABIERTA` del bloque

1. **ADR-006 está *Propuesto*.** ¿Se acepta su mecanismo (QR HMAC estilo TOTP e identidad de kiosco con `private_key_jwt`) antes de 24c? 24a sigue 05 §7.3, que dice lo mismo.
2. **QR mal formado:** ¿`Fail` ("en revisión", lo que asume 24a por D18) o `Reject` como la firma falsa?
3. **Secretos anteriores tras una rotación.** 06 ENT-Kiosk guarda un solo `QrSecretCipher`. El kiosco recibe el secreto nuevo solo cuando se conecta (`GET /kiosks/me/qr-secret`), y la app puede sincronizar hasta 7 días después (D25): con un solo secreto, los QR capturados antes de rotar se verificarían con el nuevo y darían `QrSignatureInvalid`, un `Reject` que convertiría marcajes reales en intentos (contra D18). Se propone conservar los secretos anteriores (versión, cifrado, vigencia y retiro) al menos la ventana offline máxima más el tiempo que tarde el kiosco en recoger el nuevo, y verificar con el vigente a la hora confiable de la captura. **Bloquea 24f** (y la forma de 24b).
4. **Atestación del kiosco** (ADR-006 decisión 6, "con atestación"): mientras no haya app ni dispositivo, ¿24c se fusiona con la verificación de atestación desactivada por bandera fuera de producción, o espera a la app? Nunca se simula una atestación exitosa en producción (D60).
5. **Código de emparejamiento:** el ejemplo de 06 (`T4KQ-8H2M-PX`) deja, si `8H2M` es el código corto del kiosco (como en la respuesta de 07), solo 2 símbolos al azar (1,024 combinaciones) en 10 min con un canje anónimo. ¿Cuántos símbolos al azar lleva y cuántos intentos fallidos lo invalidan? Además 08 SEC-018 dice 15 min y RF-ADM-016, ADR-006 y 06 dicen 10 (se toma 10).
6. **Kiosco desconocido** (QR bien formado cuyo código corto no existe en el tenant): ¿`Fail` como un texto mal formado (lo conservador por D18) o `QrSignatureInvalid`?
7. **QR de un kiosco revocado escaneado con la app:** RF-ADM-016 CA3 dice que sus QR dejan de valer al instante; RN-151 y SEC-018 aceptan con `KioskRevokedAfterCapture` lo capturado antes de revocar (hablan del canal kiosco). Se propone: captura después de `RevokedAtUtc` → `Fail`; antes → `Pass` con `KioskRevokedAfterCapture` (Medium, revisión). ¿Y con motivo `Compromised`, cuando el secreto pudo filtrarse y servir para fabricar QR de ventanas pasadas?
8. **"Trabajador habilitado en ese centro"** (RF-VER-004, 05 §7.3; no está en la fila de RN-142): ¿adscrito al centro del kiosco, o cualquier centro con `ForeignSite` como en RN-151? ¿Qué resultado da si no lo está?
9. **Cambio del paso** (`PUT /kiosks/{id}`): el paso no va firmado; un QR emitido con el paso anterior y sincronizado después se leería con el nuevo y saldría `Expired` aunque fuera legítimo. ¿El cambio de paso crea una versión nueva del secreto (como una rotación), o se guarda el paso por versión?
10. **`QrTokenReplayed`:** "> 1 km" ¿es una política del tenant (03 §12.3 no la tiene) o una constante de 05? ¿Qué se hace con un marcaje QR sin ubicación (regla que solo pide QR)? ¿"De un solo uso por trabajador y ventana" (08 SEC-017) significa que el mismo trabajador con el mismo código dos veces también es `QrTokenReplayed`?
11. **Variante `JEQ1`** (el kiosco escanea el QR de la app del trabajador, 05 §7.3, SEC-017): no está en el alcance de ningún bloque de 10. ¿BLK-F2-002 (estación de marcaje, método `EmployeeQr` de 06 ENT-Kiosk)?
12. **RF-VER-004 CA2 frente a RN-144:** CA2 dice que un QR caducado queda "en revisión salvo que otro método del mismo grupo dé `Pass`", pero `QrTokenExpired` es Medium y RN-144 manda a revisión cualquier señal ≥ `review_min_severity` (Medium por defecto). Con la geocerca dentro, la regla da `Pass` (RN-141) y el marcaje igual queda en revisión (prueba `RN_141_an_expired_QR_whose_group_passes_…`); solo un tenant que suba el umbral a High lo deja `Valid`. Por precedencia (03 > 02) se sigue RN-144. ¿Se corrige CA2, o `QrTokenExpired` baja a Low cuando otro método del grupo pasa?

## Cambios a docs propuestos (solo propuestas; van en un PR de documentación)

- **05 §7.3 y ADR-006 decisión 1:** fijar el alfabeto (Crockford, sin relleno, bit más significativo primero, bits finales en cero), el truncado (16 bytes de la izquierda), la codificación del mensaje (ASCII, ventana en decimal canónico), la forma canónica y la longitud de los códigos cortos (4); citar los vectores `tests/fixtures/rotating-qr/jqr1-vectors.json` como contrato entre el kiosco y el servidor.
- **06 ENT-Kiosk:** secretos anteriores con versión y vigencia (PREGUNTA ABIERTA 3) y el paso por versión (PREGUNTA ABIERTA 9); fijar el largo del código corto del kiosco en 4.
- **08 SEC-017:** dice "TTL ≤ 30 s" y firma sobre `{centro, kioscoId, ventana}`; RN-142, 05 §7.3 y ADR-006 aceptan ±1 ventana (con paso de 30 s, un QR vale de hecho hasta 60 s después de dejar de mostrarse, y con 120 s hasta 4 min) y firman `{tenant, kiosco, ventana}`. Alinear el texto con RN-142.
- **08 SEC-018:** 15 min del código de emparejamiento frente a 10 min de RF-ADM-016, ADR-006 y 06; definir su entropía y el límite de intentos (PREGUNTA ABIERTA 5).
- **02 RF-VER-004 CA2 o 06 §3.6.1:** resolver la contradicción con RN-144 (PREGUNTA ABIERTA 12).
- **03 RN-142:** decir el resultado de un QR mal formado, de un kiosco desconocido y de un kiosco revocado escaneado con la app (PREGUNTA ABIERTA 2, 6 y 7), y si "trabajador habilitado en ese centro" es parte de `Pass` (PREGUNTA ABIERTA 8).
- **05 §5.3 / 06 ENT-Punch:** el esquema del objeto `qr` del cuerpo de `PunchRecorded` (resultado, kiosco, ventana) y en qué columna queda "el kiosco identificado" de RF-VER-004 CA1 cuando el marcaje es de la app (`KioskId` hoy es solo el kiosco de captura).
- **10 BLK-F1-024:** escribir la dependencia de BLK-F1-012 como "solo `apps/kiosk`, UX-060/061, la atestación, RF-VER-004 de punta a punta y la prueba de 24 h", y agregar BLK-F1-011/013 (canal App con sobre firmado) como dependencia de 24d-2 y 24g; asignar `JEQ1` (PREGUNTA ABIERTA 11).

## Rollback

24a es código puro sin datos, rutas ni contrato: revertir su commit quita el núcleo, el enum del contrato, los vectores y sus pruebas. Nada lo usa todavía (`RotatingQr` vuelve a ser un método sin evaluador, que ya daba `Indeterminate`). No hay migración ni dato que deshacer.
