# ADR-IMP-005 · El canje del código de activación: el contacto por procedimiento y el boleto de activación

## Contexto

- 05 §8.4 y 07 API-Session definen el canje: la app manda el código y el número de empleado a `https://id…/api/activation/start`, que valida el código y "envía OTP si hay teléfono"; `…/api/activation/verify-otp` verifica el OTP (5 min, ≤ 5 intentos, SEC-027) y "continúa el login OIDC con `login_hint=activation:{id}`". Después, el trabajador define su método de acceso (05 §8.4 paso 3).
- La cuenta necesita el correo o el celular del trabajador: para el OTP, y para entrar después con contraseña o con código (UX-130). Los dos viven en `org.Employee`, como datos personales en claro bajo RLS (06 ENT-Employee).
- `Jornada.Identity` tiene DML solo en el esquema `identity`. 05 §4.4 le da además "`SELECT` sobre vistas mínimas de `org` vía procedimiento (estado de membresía)". 05 §4.2 prohíbe guardar datos personales de trabajadores en las tablas de `identity.*` (solo IDs y metadatos).
- El predicado de RLS no exceptúa a ningún principal (`db/security/010_rls.sql`): sin `TenantId` en `SESSION_CONTEXT`, `org` no devuelve filas. Identity nunca fija ese contexto.
- El correo (ACS, D42) y el SMS (05 Q-02) todavía no tienen proveedor en Identity: `UnsentIdentityEmailSender` y `UnsentSmsSender` no entregan nada.
- La app llama a la API JSON con su propio cliente HTTP, pero el *login* OIDC corre en el navegador del sistema (05 §8.2). Los dos no comparten cookies: lo que `start` y `verify-otp` saben tiene que llegar al navegador por la URL del `login_hint`.

## Decisión

1. **Identity lee el contacto con un procedimiento acotado al código abierto:** `[identity].ActivationContact(@ActivationCodeId, @AtUtc)`.
   - Solo responde por un código sin canjear, sin revocar y sin vencer a `@AtUtc`.
   - Fija el `TenantId` del código en `SESSION_CONTEXT` y lee de `org.Employee` el nombre, el correo y el celular de ese trabajador, y si tiene una relación laboral abierta. Antes de terminar (también si falla), borra el contexto.
   - Identity recibe solo `EXECUTE` sobre el procedimiento, nunca `SELECT` sobre `org`. La API y el *worker* no lo reciben.
   - El límite vale lo que vale la fila del código, así que Identity no puede crearla ni reabrirla: en `identity.ActivationCode` solo lee y actualiza `Attempts` (`DENY INSERT, DELETE` y `DENY UPDATE` de las demás columnas, en `050_identity.sql`). Los códigos los emite y los revoca la API.
   - Lo crea `db/security` (`055_identity_activation.sql`): corre después de las migraciones de todos los esquemas, y el procedimiento une dos esquemas de migraciones distintas.
   - El contacto no se guarda en `identity` mientras no exista la cuenta. Ya con cuenta, el correo y el celular son datos de la cuenta, como hoy.
2. **El estado entre `start`, `verify-otp` y el *login* viaja en un boleto de activación.**
   - Es una carga de Data Protection (propósito `Jornada.Identity.Activation.v1`): el código, la etapa (OTP pendiente o verificado), cuándo se emitió (con `TimeProvider`) y, en la etapa OTP, el canal y el hash del OTP.
   - Dura 5 minutos con OTP pendiente (SEC-027) y 15 minutos ya verificado. El cliente solo ve una cadena opaca, cifrada y autenticada.
   - No hay tabla ni sesión en el servidor. El canje es de un solo uso: la creación de la cuenta (parte 9d-3) marca `RedeemedAtUtc` con un `UPDATE` condicionado dentro de un procedimiento con permisos del dueño, así que un boleto usado dos veces crea una sola cuenta. Identity no puede hacer ese `UPDATE` por su cuenta (decisión 1: solo actualiza `Attempts`).
3. **El OTP solo va a un canal que el código no haya probado ya:**
   - un código recibido por correo prueba el correo, y uno recibido por SMS prueba el celular; ninguno de los dos pide OTP;
   - un código impreso pide OTP por SMS si hay celular y el SMS se entrega; si no, por correo si hay correo y el correo se entrega;
   - si ningún canal entrega, el código y el número (con la cuota por IP y código) son la prueba, como para el trabajador sin teléfono de 05 §8.4;
   - cada remitente declara si entrega (`Delivers`); los de hoy dicen que no.
4. **SEC-027 cuenta sobre `ActivationCode.Attempts`.** Cada envío de OTP y cada OTP tecleado gastan uno de 5, con un `UPDATE` condicionado (atómico), aunque haya varios boletos del mismo código. Con 5, el código muere y RH emite otro. Contar los envíos acota los SMS que alguien con el papel puede mandarle al trabajador.
5. **Un intento fallido nunca dice por qué.** Un código desconocido, vencido, revocado, canjeado o sin intentos, un número equivocado o un trabajador dado de baja reciben el mismo `422 ActivationCodeInvalid`.
   - Aplica la cuota `auth-sensitive` de 07 §1.7: 10 por 15 minutos por IP y cuenta en cada ruta. La cuenta es el código: el HMAC del código y su número en `start`, el código del boleto en `verify-otp`. Una planta detrás de una sola IP activa a su gente sin bloquearse.
   - Un número equivocado no se puede contar por código: el hash incluye el número, así que no encuentra fila. Lo detienen los 40 bits del código, el número, la cuota y el WAF por IP (SEC-055).

6. **El canje publica `MembershipActivatedV1` con un procedimiento** (parte 9d-3): `[identity].RedeemActivationCode(@ActivationCodeId, @UserId, @AtUtc, @MessageId)`.
   - Corre en la transacción que crea la cuenta y su membresía, y falla fuera de una.
   - Marca el código con un `UPDATE` condicionado (sin canjear, sin revocar, sin vencer): de dos activaciones con el mismo boleto solo una canjea, y la otra revierte su cuenta.
   - Exige que la cuenta tenga la membresía activa del trabajador del código, y escribe el mensaje en `outbox.OutboxMessage` con los IDs del código y su `TenantId`.
   - Identity recibe solo `EXECUTE`: 05 §4.4 le da DML solo en `identity`, y así no puede escribir otros mensajes ni elegir su contenido. Tampoco puede marcar `RedeemedAtUtc` por su cuenta (decisión 1), así que todo canje pasa por el procedimiento y publica su mensaje.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| La API copia el contacto a `identity` al emitir el código | Deja un dato personal del trabajador en `identity.*` antes de que exista la cuenta (05 §4.2), y queda viejo si RH corrige el correo o el celular antes del canje |
| La persona teclea su correo o celular y lo confirma con un OTP | Sin proveedor de correo ni de SMS no hay cómo confirmarlo. Además, el dato puede no coincidir con el de RH, y la respuesta revelaría si una dirección existe |
| `GRANT SELECT` sobre `org.Employee` para Identity | Fijando cualquier `TenantId`, Identity leería a todos los trabajadores de todos los tenants. 05 §4.4 solo permite un procedimiento |
| Una tabla de sesiones de activación | Agrega estado y su limpieza. El boleto basta, y el código ya es la fila de un solo uso |
| `GRANT INSERT` sobre `outbox.OutboxMessage` para Identity | Identity podría publicar cualquier evento en cualquier tenant. 05 §4.4 le da DML solo en `identity` |
| Organización lee las membresías nuevas con un *job* | Agrega un sondeo y un permiso de lectura sobre `identity`, y llega tarde. El mensaje en la misma transacción del canje nunca se pierde |
| `ITimeLimitedDataProtector` | Vence con el reloj del sistema, que las pruebas no controlan (y el código no usa `DateTime.UtcNow`). El boleto lleva su hora de emisión y la valida con `TimeProvider` |

## Consecuencias

- **Positivas:**
  - Identity solo ve al trabajador de un código abierto, y el contacto vive en un solo lugar hasta que hay cuenta;
  - las rutas no guardan estado, y el límite de intentos sobrevive a cualquier número de boletos;
  - con proveedores reales de correo y SMS, el OTP se activa sin cambiar el flujo.
- **Negativas:**
  - el procedimiento fija `SESSION_CONTEXT` en la conexión de Identity mientras corre. Lo borra al terminar, y sin permisos sobre `org` Identity no podría leer nada con él;
  - una instancia comprometida de Identity ve el contacto de los trabajadores que tengan un código abierto emitido por la API (con su ID, que sale del boleto o de la tabla), mientras siga abierto: no puede emitir códigos ni reabrirlos;
  - las instancias de Identity comparten el anillo de llaves de Data Protection, como ya lo exigen sus cookies entre páginas;
  - mientras ningún canal entregue, un código impreso no confirma el correo ni el celular de la cuenta: el trabajador entra con contraseña hasta confirmarlos.

## Estado

Propuesto, 2026-12-05 (BLK-F1-009 parte 9d-1; la decisión 6, parte 9d-3). Lo decide el dueño. Las precisiones a 05 §8.4 y 07 API-Session van como propuesta en la nota del bloque.

## Trazabilidad

BLK-F1-009; RF-ADM-008; SEC-004, SEC-023, SEC-027; 05 §4.2, §4.4, §8.2, §8.4; 06 ENT-ActivationCode, ENT-Employee; 07 §1.7 y API-Session; ADR-008 (identidad).
