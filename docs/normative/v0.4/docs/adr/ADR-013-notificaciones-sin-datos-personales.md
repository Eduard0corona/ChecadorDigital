# ADR-013 — Push directo FCM/APNs sin datos personales, correo ACS minimizado y SMS solo para OTP

> **Metadatos de decisión (D46):** estado **Aceptado** · `decisionOwner`: dueño del producto · `decisionId`: D22, D26, D42 · `principle`: aprobado · `mechanism`: aprobado (push genérico FCM/APNs, correo ACS en EE. UU. como excepción, SMS solo OTP) · `approvedScope`: Contenido mínimo en push y SMS (D22) y excepción de correo (D42); D26 es del coordinador · `acceptedAt`: 2026-11-13 · `approvalRef`: `../registro-de-aprobaciones.md` §1 (aprobado en sesión; firma pendiente, D49)

## Contexto

- RF-NOT-001 pide push, correo e in-app; SMS solo para activación y OTP en el MVP. RNF-021 pide push p95 ≤ 10 s al proveedor y correo en ≤ 5 min.
- D12 prohíbe que un servicio guarde datos personales fuera de México. Sin embargo, **APNs y FCM son inevitables** para el push (Apple y Google, fuera de México) y almacenan los mensajes mientras el dispositivo está desconectado. PRV-029 prohíbe datos sensibles en notificaciones.
- Verificación del 13-nov-2026:
  - **Azure Communication Services** no ofrece México como ubicación de datos (las opciones incluyen EE. UU., Europa, Brasil y Canadá).
  - El SMS de ACS a México requiere *Messaging Connect* (vista previa con Infobip).
  - **Notification Hubs** no está verificado en Mexico Central.
  - **Expo** documenta el envío directo por FCM HTTP v1 y APNs usando `getDevicePushTokenAsync`.

## Decisión

1. **Push directo** desde `Jornada.Worker`: FCM HTTP v1 para Android (cuenta de servicio con OAuth) y APNs con token `.p8` (JWT ES256, HTTP/2) para iOS. Los tokens nativos se obtienen con `expo-notifications` (`getDevicePushTokenAsync`). La implementación es `IPushSender` con dos adaptadores.
2. **Payload push genérico (D26):** texto es-MX sin nombres (ni del destinatario ni de terceros), sin horas exactas, motivos, tipo de incidencia, coordenadas ni detalles de señales, más un `notificationId` y un `deepLink`. Ej.: "Tienes un aviso nuevo de tu equipo". La app obtiene el detalle por la API autenticada.
3. **Correo (D22, D26, D42):** ACS Email con **ubicación de datos EE. UU.** como **excepción formal y única a la residencia (D42)**: ACS guarda en reposo allá el remitente (`MailFrom`) y, temporalmente, las direcciones de destinatarios con rebote duro; Microsoft queda declarado como subencargado en el DPA y en el aviso; los registros de entrega van a Log Analytics de Mexico Central y **no se usa el system topic global de Event Grid**. Se envía mediante `IEmailSender`, con el **mismo contenido genérico** que el push: saludo sin nombre, sin nombres de personas (ni del destinatario ni de terceros), sin detalles de jornada (horas, motivos, tipo de ausencia), solo conteos agregados ("Tienes 3 pendientes") y un enlace que exige iniciar sesión. Sin adjuntos con datos personales; los enlaces de descarga caducan en ≤ 24 h (D39).
4. **SMS:** `ISmsSender` solo para activación y cambio de dispositivo, con proveedor por definir (`PREGUNTA ABIERTA Q-02`). El contenido es el código más el nombre del producto.
5. **In-app:** `notif.Notification` en SQL, en México, con el contenido completo según permisos y 90 días de retención.
6. **Plantillas Liquid** versionadas con variables clasificadas (`Public` / `Personal` / `Sensitive`). Una **prueba de contrato** falla si una plantilla de push **o de correo** usa una variable `Personal` o `Sensitive` (PRV-029, D22, D26); solo la plantilla in-app puede usarlas.
7. **Recordatorios de marcaje** como notificaciones **locales** programadas por la app (funcionan offline), con push del servidor como respaldo.
8. **Preferencias y ventanas de desconexión** se evalúan en el servidor con la zona del destinatario. Los mensajes no críticos se difieren con un job.
9. Todos los proveedores fuera de México quedan en el inventario de subencargados y en la plantilla de aviso de privacidad (PRV-003, PRV-030).

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Expo Push Service | Suma un subencargado (EE. UU.) que ve tokens y payloads, sin evitar FCM ni APNs |
| Azure Notification Hubs | No verificado en Mexico Central; no evita FCM ni APNs; más costo y configuración |
| Correo con un proveedor SMTP mexicano | Sin opción con entregabilidad comparable identificada; Azure bloquea el puerto 25 saliente para servidores propios; el correo llega de todos modos a servidores del destinatario fuera de México. Se reevalúa anualmente (D42) |
| Push con nombres ("Juan avisó retardo") | Expone datos de terceros a Apple y Google y a pantallas de bloqueo; incumple PRV-029 y D12 |
| SMS en cada inicio de sesión | Costo y datos fuera de México; el dispositivo vinculado es un mejor factor (ADR-008) |

## Consecuencias

- **Positivas:** el mínimo de subencargados posible; la residencia se cumple en lo almacenado; los datos de terceros nunca se exponen en pantallas de bloqueo.
- **Negativas:** las notificaciones son menos informativas, porque el usuario debe abrir la app. Hay dos integraciones push que mantener (credenciales de Firebase y Apple). El correo se procesa en EE. UU. y deja metadatos en reposo allá (D42): debe declararse como remisión a subencargado. El proveedor de SMS sigue pendiente.

## Estado

**Aceptado** — 13-nov-2026 · v0.2 · actor: dueño del producto · decisiones D22, D26 y D42 (auditoría A-01). Resuelve 08 P-06 y Q-03.

## Trazabilidad

D12, D22, D26, D39; RF-NOT-001..008, RF-MAR-011; RNF-021, RNF-024; PRV-003, PRV-029, PRV-030; 08 §2.2, §4.8, P-06, RR-09; 05 §10.
