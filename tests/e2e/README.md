# Pruebas E2E web (`@jornada/e2e`)

Playwright + `@axe-core/playwright` (11 §2, TST-111) contra `Jornada.Identity` y `Jornada.Api` reales. Cubren el
inicio de sesión web de BLK-F0-006: contraseña, sesión del BFF, `X-CSRF`, cierre de sesión con revocación y un segundo
inicio. axe corre en cada página de identidad (sin violaciones _serious_ ni _critical_). Desde BLK-F0-012 la cuenta, que
la siembra deja con el rol de trabajador, marca su entrada desde el inicio de la web y la ve en sus registros de hoy.
Desde BLK-F1-008 (parte 8i) una segunda cuenta, la del administrador, configura la organización desde la web
(`specs/web-admin.spec.ts`): el asistente, una razón social, un centro, un trabajador, su jefe directo y un rol para una
tercera cuenta sin roles, con axe y una captura de cada pantalla. Desde BLK-F1-009 (parte 9d-2) el segundo factor es por
rol (SEC-024): el trabajador entra solo con su contraseña, y el administrador da de alta la app autenticadora, ve sus
códigos de recuperación y vuelve a entrar con el código de la app. Desde BLK-F1-032 (parte 32g-1) el administrador
termina en su página de inicio, el tablero de RH (UX-070 básico); como el job no corre `Jornada.Worker`, no hay hechos
diarios y la página muestra el camino al asistente. Desde la parte 32g-2 abre después "Mi equipo hoy" (UX-050), que por
lo mismo muestra su estado vacío, y exporta la lista en CSV: dentro de la autenticación reciente del segundo inicio se
descarga con su BOM y el nombre que da la API; pasada, la página pide confirmar la identidad. Desde BLK-F1-021 (parte
21d) la siembra deja al trabajador tres notificaciones sin leer, escritas en `notif.Notification` como las escribirán
los productores de la parte 21e, y `specs/web-notifications.spec.ts` sigue la campana del encabezado hasta la bandeja
(UX-040): abre dos (cada una se marca leída y lleva a su pantalla), marca todo como leído y filtra las sin leer, con axe
y capturas a 360 y 1280 px. Desde BLK-F1-031 (parte 31f) la siembra registra además en `plat.PublicVerificationRecord` el
código del paquete dorado `tramos.zip` de `jornada-verify`, y `specs/web-verify.spec.ts` recorre sin sesión la página
pública de verificación (UX-132, `/verificar`): vacía, con axe y capturas en claro y oscuro a 360 y 1280 px; un código
que no existe ("No coincide") y el del paquete ("Auténtico — generado el 09-mar-2027 por …"); el paquete con un byte
cambiado en `datos/marcajes.csv` ("No coincide · datos/marcajes.csv", sin ninguna petición) y el íntegro, del que solo
salen `manifest.json` y `manifest.jws`. Las llaves de desarrollo de la API no firmaron el paquete dorado, así que la
plataforma responde "No coincide" a ese POST. Son tres consultas a `/verify`, dentro de la cuota de 10 cada 15 minutos
por dirección; varias corridas seguidas en local pueden recibir 429.
Desde BLK-F1-022 (parte 22e-1) `specs/web-jornada.spec.ts` recorre como el trabajador "Mi historial" (UX-020), el día
de ayer (UX-021) y un cambio que no existe (UX-023), y el paso 18 de `specs/web-admin.spec.ts` lleva al administrador a
"Correcciones y disputas" (UX-072), "Nueva corrección" con el trabajador de la siembra, la hoja "Proponer corrección" y
el día y la semana de ese trabajador (UX-055), cada pantalla con axe y su captura. Como el job no corre `Jornada.Worker`,
no hay jornadas calculadas: todas muestran su estado vacío o "no encontrada". TST-026 y esas pantallas con contenido
necesitan una siembra con una jornada calculada y una corrección (parte 22e-2).

`pnpm -r typecheck` y `pnpm -r lint` las revisan junto con el resto del _workspace_. `pnpm -r test` no las corre,
porque necesitan los _hosts_: en CI corren en el job `e2e` de `ci-frontend.yml`.

## Correrlas en local

Desde la raíz, con SQL Server de `compose.yaml` levantado y la base `jornada` creada (README raíz, "Desarrollo
local"). Los valores de ejemplo son de prueba; el secreto del cliente BFF es cualquier valor aleatorio, el mismo en el
migrador y en la API.

1. Variables de la sesión de terminal:

   ```bash
   export ConnectionStrings__Sql="Server=127.0.0.1,14330;Database=jornada;User Id=sa;Password=$JORNADA_SQL_SA_PASSWORD;TrustServerCertificate=True"
   export BFF_SECRET="$(openssl rand -hex 32)"
   export E2E_EMAIL=persona.e2e@example.test
   export E2E_PASSWORD="E2e-$(openssl rand -hex 16)-Zx9!"
   export E2E_ADMIN_EMAIL=admin.e2e@example.test
   export E2E_ADMIN_PASSWORD="E2e-$(openssl rand -hex 16)-Ad9!"
   export E2E_TARGET_EMAIL=sin.rol.e2e@example.test
   export E2E_TENANT="$(cat /proc/sys/kernel/random/uuid)"
   ```

2. Migraciones con el cliente BFF registrado para el origen local de la API:

   ```bash
   DOTNET_ENVIRONMENT=Development Identity__Clients__Bff__Secret="$BFF_SECRET" \
     Identity__Clients__Bff__RedirectUris__0=https://localhost:7180/api/v1/bff/signin-oidc \
     Identity__Clients__Bff__PostLogoutRedirectUris__0=https://localhost:7180/api/v1/bff/signout-callback \
     dotnet run --project src/Hosts/Jornada.DbMigrator
   ```

3. Las cuentas de la prueba: la del trabajador, la del administrador y la cuenta sin roles a la que el administrador
   asigna uno. `tests/Jornada.E2E.Seed` las borra si existen y las vuelve a crear sin segundo factor, así que se corre
   antes de cada ejecución. También registra un trabajador nuevo con el número de `E2E_EMPLOYEE_NUMBER`, y la prueba
   del administrador lo busca por ese número: los de corridas anteriores se quedan en la base, así que el número es
   nuevo en cada ejecución (la misma razón social no repite números). Solo corre en Development:

   ```bash
   export E2E_EMPLOYEE_NUMBER="E2E-$(openssl rand -hex 4 | tr 'a-f' 'A-F')"
   DOTNET_ENVIRONMENT=Development E2E__Email="$E2E_EMAIL" E2E__Password="$E2E_PASSWORD" \
     E2E__AdminEmail="$E2E_ADMIN_EMAIL" E2E__AdminPassword="$E2E_ADMIN_PASSWORD" E2E__TargetEmail="$E2E_TARGET_EMAIL" \
     E2E__Tenant="$E2E_TENANT" E2E__EmployeeNumber="$E2E_EMPLOYEE_NUMBER" dotnet run --project tests/Jornada.E2E.Seed
   ```

4. El certificado HTTPS de desarrollo. En Linux, `--trust` termina con código 4 porque no puede confiarlo en los
   navegadores, pero sí en OpenSSL, que es lo que necesita la API para hablar con Identity. Playwright omite el error
   del certificado de `localhost`.

   ```bash
   dotnet dev-certs https --trust
   export SSL_CERT_DIR="$HOME/.aspnet/dev-certs/trust:/usr/lib/ssl/certs"
   ```

5. Los dos _hosts_, cada uno en su terminal (perfil `https`: Identity en `https://localhost:7280`, la API en
   `https://localhost:7180`):

   ```bash
   dotnet run --project src/Hosts/Jornada.Identity --launch-profile https
   ```

   ```bash
   Identity__Authority=https://localhost:7280/ Identity__Bff__ClientSecret="$BFF_SECRET" \
     dotnet run --project src/Hosts/Jornada.Api --launch-profile https
   ```

6. Las pruebas (la primera vez, `pnpm --filter @jornada/e2e exec playwright install chromium`):

   ```bash
   pnpm --filter @jornada/e2e e2e
   ```

`E2E_API_URL` y `E2E_IDENTITY_URL` cambian los orígenes. `E2E_CHROMIUM_PATH` usa un Chromium ya instalado en lugar
del que descarga Playwright.

En `localhost` los dos _hosts_ comparten las cookies, porque los navegadores no separan las cookies por puerto. Por
eso las pruebas buscan cada cookie por su nombre exacto (`__Host-jornada` es la del BFF; `__Host-jornada-id`, `-2fa`,
etc. son de Identity).
