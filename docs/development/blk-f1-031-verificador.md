# BLK-F1-031 — Verificador `jornada-verify` y página pública

> **Estado (14-dic-2026):** 31a-1 (el reporte `jornada-verify-report/v1` y los pasos 1 y 2, con ADR-IMP-012 propuesto) está en `main` (#358). 31a-2 (los pasos 3 a 5 y la primera ruptura) está en `main` (#360, §8). 31b-1 (la CLI `jornada-verify` sin red, con la lectura del ZIP y de la carpeta igual en C# y en Python) está en `main` (#361, §9). 31b-2 (los paquetes dorados del escritor real y las pruebas de integración de TST-045 y TST-041) está en `main` (#362, §10). 31c-1 (las referencias `entryHash` en `datos/`, con las correcciones de la revisión de #362) está en `main` (#363, §11). 31c-2 espera la decisión del dueño sobre los `SUPUESTO` 35 y 65. 31d (el registro de verificación pública, con la corrección de la revisión de #363) está en `main` (#364, §12). 31e (los endpoints públicos `/verify`, con las correcciones de la revisión de #364) está en `main` (#365, §13). 31g-1 (la especificación `jornada-platform-anchor/v1`, con ADR-IMP-013 propuesto) está en `main` (#366, §14). 31g-2 (el *job* y la raíz de plataforma pública, sin la ruta de la prueba) está en `main` (#367, §15). 31g-3 (la ruta de la prueba de un tenant) espera la decisión del dueño sobre ADR-IMP-013. 31i (el material publicable, sin publicar: el workflow manual de los binarios, las especificaciones y la guía de `docs/verificacion/`, y la ayuda del verificador Python) está en `main` (#369, §16). 31f (la página pública UX-132 en `/verificar`, con su E2E) está en revisión (§17). Las demás partes no han empezado. Depende de BLK-F1-030: 30a-1 a 30e están en `main` (30e, `correcciones.csv`, en #357) y 30f y 30g siguen pendientes.
>
> **Qué es:** la verificación independiente del paquete probatorio (10 BLK-F1-031; 05 §5.7; RF-AUT-004; SEC-009; NRM-012; UX-132). Incluye:
> - la CLI `jornada-verify` con los 6 pasos de 05 §5.7, salida en es-MX y en JSON, código de salida ≠ 0 con la primera ruptura y modo `--online`;
> - el verificador Python de referencia, con el mismo veredicto (TST-045);
> - `plat.PublicVerificationRecord`, la página pública `/verify` con *rate limit* y el endpoint de anclajes de plataforma.
>
> **Por qué ahora:** D61 (resolución del dueño del 10-dic-2026, propuesta en #333) pide construir ya el anclaje, el paquete y el verificador. Como en BLK-F1-015 y BLK-F1-030, D61 solo adelanta el orden. Nada de este plan depende de D54–D60 ni de D62–D63.
>
> **Bloque mixto de CODEOWNERS.** El dueño revisa `src/Tools/`, `tests/Jornada.Verifier.Tests/`, `src/Modules/Integrity/`, `.github/`, `Jornada.slnx`, los *lockfiles* y `docs/`. Firmar y publicar binarios, el repositorio abierto (MIT) y el dominio público son decisiones suyas: lo que las necesita va marcado **[dueño]**. Todo lo demás se construye y se prueba sin publicar nada. Ninguna parte agrega paquetes NuGet ni npm.

## 1. Brecha: lo que ya hay y lo que falta

| Pieza | Ya existe (`src/Tools/Jornada.Verifier` salvo que se diga otra ruta) | Falta |
|---|---|---|
| (1) SHA-256 de cada archivo vs `manifest.json` | `ManifestV1.Read` (fases `NotCanonical` → `Inconsistent`). `ManifestV1.VerifyFiles` (`MissingFile`, `ExtraFile`, `SizeMismatch`, `Sha256Mismatch`) nombra el archivo | Leer el ZIP o la carpeta: entradas de directorio, repetidas o cifradas, y límites de tamaño. Comprobar `rows`, que `VerifyFiles` no mira. Hacer las revisiones entre archivos de ADR-IMP-010 §10 |
| (2) Firma JWS | `ManifestSignatureV1.Verify`, `JwksV1.Read` y `P256`, con los vectores `signature-v1` | Decidir de dónde sale el JWKS (embebido, `--jwks` o `--online`) y qué se dice si no hay llaves |
| (3) Recálculo de cada cadena | `LedgerV1.Genesis`/`EntryHash`, `LedgerEntryV1.Parse` y `PackageV1.ParseLedgerLines`. `ChainVerifier` recorre entradas **guardadas** (con `PrevHash` y `EntryHash`), no las líneas del paquete, que no llevan hashes | Recorrer `ledger/*.jsonl` por `manifest.ledger[].segments`, desde la génesis o desde la hoja de la prueba base. Revisar el sobre, el `seq`, el número de líneas y los puntos de control (la hoja de cada día probado y el hash del corte). Hoy esto solo existe como código de prueba con aserciones: `VerifyWithTheVerifierAlone`, en `tests/Jornada.IntegrationTests/EvidencePackageTests.cs` |
| (4) Pruebas de inclusión | `ProofV1.Verify(prueba, anclaje)` (8 rupturas) y `MerkleTree.VerifyInclusion` | Comprobar que cada `baseDate` y cada día probado tenga su prueba en `PackageV1.ProofPath`, con el tenant del manifiesto y su anclaje en el paquete |
| (5) Cadena de anclajes | `AnchorVerifier.Verify` (la sobrecarga de rango recibe `fromDate` y `previousAnchorSha256`) y `AnchorDocumentV1` | Comprobar que `anclajes/` sea exactamente el rango `manifest.anchors`. El enlace del primer documento solo se puede comprobar en línea |
| (6) CSV ↔ entradas | Nada | Un lector RFC 4180 en C# y Python y la comparación de filas contra `rows`. Faltan las columnas de referencia: `ExportVocabulary.cs` (Platform.Contracts) **no tiene** el `entryHash` de marcajes ni de jornadas, aunque REP-028 lo pide. `entry_hash` de `correcciones.csv` llega con 30e y el de `convenios.csv` con 30f |
| `--online` | `JwksEndpoint.cs` (Api). La Api ya lee el contenedor WORM | La raíz de plataforma (05 §5.6, "opcional"): especificación, job, blob y endpoint. También el registro público para consultar el manifiesto |
| Salida es-MX, JSON y códigos de salida | Nada: no hay proyecto de CLI y `src/Tools/` solo tiene la biblioteca | El formato del reporte, los textos, `--json` y la tabla de códigos |
| Primera ruptura (trabajador, `seq`) | `ChainVerification.BrokenAtSeq`, solo para cadenas guardadas | Una regla para el paquete. Como las líneas no llevan hash, una línea alterada se detecta en el siguiente punto de control (la hoja del día o el corte), no en su propio `seq` (ver §3) |
| Verificador Python | `jornada_ledger_ref.py` solo tiene `check-vectors`, pero ya trae `read_manifest`, `verify_files`, `verify_signature`, `read_jwks`, `verify_proof`, `verify_anchors` y `parse_ledger_lines` | Un comando `verify <paquete>` que lea el ZIP con `zipfile` y dé el mismo reporte |
| `/verify` y su registro | `plat.PublicVerificationRecord` solo aparece en la lista de exentos de RLS (`RlsCoverageReader.cs`). `rep.ExportJob` ya guarda `VerificationCode`, `ManifestSha256` y `ManifestKid`. Toda la web está dentro del `Shell`, que exige sesión | La tabla, el registro al completar la exportación y los endpoints anónimos con `auth-sensitive` (hoy esa política solo existe en Identity). Una ruta pública en la web |

## 2. Partes (un PR en Draft cada una, rama `blk/f1-031-<slug>`, en este orden)

### 31a-1 · Reporte `jornada-verify-report/v1` y pasos 1 y 2
- **Alcance:**
  - `PackageVerifierV1.Verify(fuente, jwks, opciones)` sobre una fuente abstracta (las rutas en el orden de las entradas y una función que abre cada una). Nunca lanza una excepción.
  - Paso 1: el manifiesto, los archivos, `rows` de cada `.jsonl` y las revisiones entre archivos de ADR-IMP-010 §10.
  - Paso 2: la firma; sin llaves, el paso queda "no evaluado".
  - El reporte en forma canónica (JCS) y la función que pasa de reporte a código de salida.
  - El mismo `verify_package` en Python.
  - ADR-IMP-012 (propuesto), que fija el reporte, el orden de los pasos, la primera ruptura y los códigos (§3).
- **Archivos:** `src/Tools/Jornada.Verifier/PackageVerifierV1.cs` y `VerifyReportV1.cs`; `tests/Jornada.Verifier.Tests/VerifyVectors.cs` y `vectors/verify-v1/`; `python/jornada_ledger_ref.py`; un `check-vectors` más en `ci-backend.yml`.
- **Pruebas** (sobre los paquetes sintéticos de `PackageVectors`):
  - un byte cambiado en `datos/marcajes.csv`: falla y nombra el archivo;
  - un archivo que falta, uno que sobra, uno repetido y `leeme.txt` junto a `LEEME.txt`;
  - `rows` alterado;
  - una firma de otra llave y un `kid` desconocido;
  - sin JWKS, el veredicto es `Incompleto`.
  - C# y Python dan **los mismos bytes** de reporte (TST-045, parte C).
- **Depende de:** nada nuevo. **Dueño:** revisión y decisión sobre ADR-IMP-012.
- **Terminado cuando:** las dos implementaciones pasan `verify-v1` en CI.

### 31a-2 · Pasos 3 a 5 y la primera ruptura
- **Alcance:**
  - Paso 3: recorrer cada tramo desde la génesis o desde la hoja de su prueba base. Revisar el sobre (`MalformedEntry`, `WrongChain`, `SeqMismatch`), los `seq` faltantes y los puntos de control: la hoja de cada día probado y el hash del corte de `cutoff.chains`.
  - Paso 4: cada `baseDate` y cada día probado tienen su prueba y su anclaje, y `ProofV1.Verify` pasa.
  - Paso 5: el rango exacto de anclajes y `AnchorVerifier` de rango.
  - La regla de primera ruptura de §3, también en Python.
- **Pruebas:**
  - una línea alterada: ruptura en la hoja de su día, con el rango sin comprobar;
  - una entrada de otro tenant o de otro trabajador, una línea quitada y un `seq` repetido;
  - una prueba de otro día y un anclaje reescrito (`PrevAnchorMismatch`);
  - un día faltante, una base que no es la hoja, un corte que no coincide y `anchors: null`.
  - `EvidencePackageTests` agrega la aserción del motor y conserva su propia verificación como segundo testigo.
- **Depende de:** 31a-1. **Dueño:** revisión.

### 31b-1 · La CLI `jornada-verify`, sin red
- **Alcance:**
  - Proyecto `src/Tools/Jornada.Verifier.Cli`, que solo referencia `Jornada.Verifier`.
  - Uso: `jornada-verify <paquete.zip|carpeta> [--json] [--jwks archivo] [--online] [--servidor url] [--version] [--ayuda]`.
  - Las opciones se leen con un *parser* propio: System.CommandLine pediría un ADR, y seis opciones no lo justifican.
  - El ZIP se lee sin extraerlo a disco, con un lector propio que aplica las mismas reglas en C# y en Python (ADR-IMP-012, punto 14): `ZipArchive` y `zipfile` deciden distinto los nombres, el CRC y las entradas cifradas. La carpeta se lee como `directory_source` de Python. Las dos fuentes son `PackageSource.FromZip` y `PackageSource.FromDirectory` de la biblioteca.
  - Texto en es-MX, un paso por línea y la primera ruptura; con `--json`, el reporte en stdout.
  - El JWKS va embebido (vacío hasta producción) o llega con `--jwks`.
  - Se empaqueta como *dotnet tool* (`PackAsTool`, `ToolCommandName`), sin publicar.
  - Entradas en `Jornada.slnx` y en `.github/CODEOWNERS`, y una regla de arquitectura: la CLI no llega a ningún módulo.
  - `--online` responde código 3 ("aún no disponible") hasta 31h.
- **Pruebas:**
  - `tests/Jornada.Verifier.Cli.Tests`: argumentos, códigos de salida, y ZIP con entradas repetidas, de directorio, cifradas, con `..`, Zip64 y una bomba de descompresión.
  - Las mismas reglas del ZIP en Python, con los mismos casos.
  - **TST-045 (parte C, en proceso):** la CLI con `--json` y `python3 -I jornada_ledger_ref.py verify --json` dan el mismo reporte, salvo `tool`, sobre los vectores de `verify-v1` y sobre cada caso de las reglas del ZIP.
- **Depende de:** 31a-2. **Dueño:** revisión (`CODEOWNERS`, `slnx`, *lockfiles*). No se publica nada.

### 31b-2 · Paquetes dorados del escritor real
- **Alcance:**
  - Un generador en `tests/Jornada.IntegrationTests` usa SQL Server y Azurite, ids fijos, `FakeTimeProvider` y la firma determinista de `DeterministicEcdsa.cs` (enlazado como fuente).
  - Con `JORNADA_WRITE_VECTORS=1` escribe `vectors/verify-v1/packages/*.zip`: tramos, días sin prueba y dos razones sociales.
  - Una corrida normal compara las entradas recién escritas con las guardadas, no los bytes del ZIP, que dependen de zlib.
  - Los casos de `cases.json` también se aplican a estos paquetes, en C# y en Python.
- **Pruebas:**
  - **TST-045 (integración):** el job real genera el ZIP. La CLI y `python3 -I jornada_ledger_ref.py verify --json`, corridos como procesos, dan el mismo JSON con el paquete íntegro (código 3 mientras falte el paso 6; código 0 desde 31c-2) y con un byte cambiado en `datos/marcajes.csv` (código 1, nombra el archivo).
  - **TST-041 (integración):** 30 días anclados; el DBA cambia `occurredAt` de un `Punch` y su `LedgerEntry`.
    - La exportación honesta se niega (`ExportEvidenceIntegrity`, 30d-2).
    - Un paquete armado por un generador comprometido (la evidencia sin comprobaciones y una llave de prueba) da código ≠ 0, con el trabajador y el `seq`.
    - El paquete generado antes del cambio sigue dando 0.
- **Depende de:** 31b-1. **Dueño:** revisión. No se publica nada.

### 31c-1 · Referencias `entryHash` en `datos/`
- **Alcance:**
  - Los campos `punch.entryHash` y `workday.entryHashes` en `ExportVocabulary`.
  - `IIntegrityLedger.GetEntryHashesAsync(employee, seqs)`, que da el hash **guardado** dentro de la lectura `SNAPSHOT`.
  - El generador los escribe, y los `seq` fuera del periodo pasan a `ReferencedSeqs`.
- **Pruebas:**
  - una plantilla con esas columnas, cuyo hash es el de la entrada;
  - RF-AUT-006 CA1 no cambia para "STPS-prueba".
- **Depende de:** 30e. **Dueño:** la pregunta 12 de §4.

### 31c-2 · Paso 6: CSV ↔ entradas
- **Alcance:**
  - Un lector RFC 4180 con BOM en C# y en Python, y las filas de cada `.csv` contra su `rows`.
  - La lectura mínima de `plantilla/{id}.json` (`jornada-export-template/v1`: archivo, columna y campo) para hallar las columnas de referencia.
  - `entry_hash` de `correcciones.csv` y, cuando llegue, de `convenios.csv`.
  - Cada referencia debe ser una entrada recalculada del paquete; si no, `UnknownEntryHash` con archivo, fila y columna.
  - Las referencias pasan a ser puntos de control del paso 3, y así la ruptura cae en su `seq` exacto.
- **Pruebas:**
  - vectores con comillas, saltos de línea dentro de un campo, BOM, CRLF, una referencia ajena y una fila quitada;
  - el paquete dorado regenerado con las columnas;
  - TST-041 con el `seq` exacto.
- **Depende de:** 31a-2, 31c-1 y 30e en `main`.

### 31d · Registro de verificación pública
- **Alcance:**
  - `plat.PublicVerificationRecord` (06) en Platform, con migración *expand*, índice único en `ManifestSha256` e índice en `ExportJobId`.
  - El comando `RegisterPublicVerificationV1` de `Platform.Contracts`: Reporting lo envía por el outbox en la transacción de `CompleteExportGenerationCommand`, como dice la nota de 07 §5.2, y Platform lo aplica de forma idempotente por `Code`.
  - Consultas por código, por folio y por hash del manifiesto.
- **Pruebas:**
  - la idempotencia;
  - sin datos personales: con un patrón persona física, el nombre queda nulo;
  - la tabla está en la lista de exentos de RLS y solo se lee por llave.
- **Depende de:** 30d-2.

### 31e · Endpoints públicos `/verify`
- **Alcance:**
  - `GET /verify/{código o folio}`: JSON con `Accept: application/json`; si no, la página.
  - `POST /verify/manifests` con `manifest.json` + `manifest.jws`, como dice 07 (cambio vinculante del dueño; §13). La variante con solo el hash queda como propuesta (`SUPUESTO` 80).
  - La respuesta es `Authentic` o `NoMatch`, con fecha, razón social (o "Patrón registrado"), número de registros y tipo; nunca el tenant ni los ids.
  - La política `auth-sensitive` en `RateLimitPolicies`: por IP, 10 por 15 min, configurable.
  - Las operaciones van en OpenAPI con `x-rf`, `x-sec`, `x-roles` y su 429.
- **Pruebas:**
  - `RF_AUT_004_CA1_…`;
  - un código inexistente o revocado da `NoMatch` con la misma forma;
  - un 429 con `Retry-After`;
  - sin `Set-Cookie`;
  - `oasdiff` sin cambios incompatibles.
- **Depende de:** 31d. **[dueño]** El límite en producción y la regla del WAF para `verify.`.

### 31f · Página UX-132
- **Alcance:**
  - Una ruta pública fuera del `Shell`, sin sesión, con folio o código y una zona para subir el manifiesto o el ZIP.
  - El navegador lee el ZIP con código propio (`DecompressionStream('deflate-raw')` y Web Crypto), compara cada archivo con el manifiesto y nombra el que no coincide. Solo cuando todos coinciden envía `manifest.json` y `manifest.jws` (`POST /verify/manifests`, como dice 07). El plan decía "solo envía el SHA-256 del manifiesto" (SUPUESTO-UX-14); esa variante sigue como propuesta (§13, `SUPUESTO` 80).
  - El resultado se anuncia en una región `aria-live`, con un enlace a "Cómo verificar por tu cuenta".
- **Pruebas:**
  - Vitest con los paquetes dorados: señala los mismos archivos que la CLI.
  - Playwright + axe: un byte cambiado en `datos/marcajes.csv` da "No coincide · datos/marcajes.csv" (TST-045 en la página, RF-AUT-004 CA2). El paquete íntegro con "Auténtico…" espera una llave de desarrollo que firme el paquete del E2E; mientras, el código del paquete registrado da "Auténtico…" (§17, `SUPUESTO` 134).
  - Ninguna petición lleva otro contenido del paquete que `manifest.json` y `manifest.jws`.
- **Depende de:** 31e y 31b-1. **Dueño:** G3 visual en 360 y 1280 px.

### 31g-1 · Especificación `jornada-platform-anchor/v1`
- **Alcance:** la hoja, el árbol RFC 6962, el documento diario encadenado y la prueba por tenant (pregunta 20 de §4), en `Jornada.Verifier` y en Python, con los vectores `platform-anchor-v1/` y ADR-IMP-013 (propuesto).
- **Dueño:** decisión sobre el ADR.

### 31g-2 · Job y raíz de plataforma pública
- **Alcance:**
  - `PlatformAnchorJob` (`[PlatformJob]`, 00:40 UTC, cola `critical`). Lee de WORM el `anchor.json` de cada tenant de `ILedgerTenants`, así que no hay SQL entre tenants.
  - Escribe una sola vez `anchors/v1/platform/{yyyy}/{MM}/{dd}/platform.json` y sus hojas.
  - `GET /anchors/platform/{fecha}`, anónimo y con caché, como lo lista 07.
- **Pruebas** (Azurite):
  - una re-ejecución es idempotente;
  - un tenant sin anclaje ese día;
  - la prueba de un tenant, armada con las hojas guardadas, verifica con la biblioteca.
- **Depende de:** 31g-1 y BLK-F1-015. No toca infraestructura: el Worker ya escribe y la Api ya lee ese contenedor.
- **Cambio de plan:** la ruta de la prueba (`GET /anchors/platform/{fecha}/tenants/{hash}`) pasó a 31g-3, porque 07 no la tiene (§15).

### 31g-3 · Prueba de un tenant en la raíz de plataforma
- **Alcance:** `GET /anchors/platform/{fecha}/tenants/{hash}`, anónimo y con caché. Sirve la prueba `PlatformProofV1` que arma `PlatformAnchorProofs` (31g-2) desde el archivo de hojas del día.
- **Pruebas** (Azurite): la prueba de cada tenant verifica contra su `anchor.json`; un hash que no está ese día; un día que no está escrito.
- **Depende de:** 31g-2, y de que el dueño apruebe el punto 10 de ADR-IMP-013 y la pregunta 21 de §4, con la ruta en 07 (un PR de documentación). **[dueño]**

### 31h · `--online`
- **Alcance:**
  - La CLI baja el JWKS publicado y repite el paso 2.
  - Consulta `POST /verify/manifests`: el manifiesto debe estar registrado y no revocado.
  - Paso 7: comprueba cada día de `anclajes/` contra la raíz de plataforma.
  - Solo HTTPS, sin redirecciones, con *timeouts*; solo envía hashes y fechas. Sin red, código 3.
- **Pruebas:** la Api en proceso con Azurite:
  - un paquete íntegro;
  - un anclaje reescrito con la cadena interna coherente (solo el modo en línea lo detecta);
  - un manifiesto no registrado;
  - sin red.
- **Depende de:** 31b-1, 31e y 31g-2, y, para el paso 7, de 31g-3: sin la prueba de su tenant, la CLI solo puede comprobar la cadena de la plataforma, no que un `anchor.json` esté en ella. **[dueño]** El servidor por omisión es el dominio, que hoy es un marcador (05 A-01).

### 31i · Material publicable, sin publicar **[dueño para firmar y publicar]**
- **Alcance:**
  - Un workflow manual (`workflow_dispatch`, sin secretos) que compila los binarios autocontenidos de un solo archivo para 6 RID, el *dotnet tool* y `SHA256SUMS`, y corre la CLI sobre un paquete dorado en Windows, macOS y Linux.
  - Las especificaciones `jornada-*/v1` y `jornada-verify-report/v1` en `docs/verificacion/`.
  - La guía "Cómo verificar por tu cuenta", con `sha256sum` y OpenSSL.
  - El verificador Python con su ayuda de uso, listo para copiarse al repositorio abierto.

### 31j · Cierre
- Revisar "Terminado cuando".
- Registrar RF-AUT-004 en `implemented-rf.txt` y SEC-009 en `implemented-sec.txt`: su CA es que un tercero corra la CLI sin acceso a la base.
- Confirmar TST-041 y TST-045, actualizar la trazabilidad y listar lo que queda en espera.

## 3. Reglas de ADR-IMP-012

| Código | Significado |
|---|---|
| 0 | Íntegro: pasan todos los pasos, y el paso en línea si se pidió |
| 1 | No coincide: al menos una ruptura. Incluye un ZIP ilegible y una entrada cifrada |
| 2 | Uso: argumentos inválidos, o una ruta que no existe o no se puede leer |
| 3 | Incompleto: sin rupturas, pero algo no se pudo evaluar (sin JWKS, `--online` sin red, o un `v` de especificación desconocido) |

- **Todos los pasos corren.** Uno solo queda "no evaluado" si le falta su insumo: sin un manifiesto legible no hay pasos 3 a 6. El veredicto es el peor: No coincide > Incompleto > Íntegro.
- **Orden dentro de cada paso:**
  - archivos en orden ordinal, como `VerifyFiles`;
  - cadenas por trabajador (`AnchorV1.CompareIds`) y luego por `seq`;
  - días en orden ascendente.
- **Ruptura de una cadena:** `{trabajador, seq, desdeSeq, causa}`.
  - `seq` es donde se detecta la ruptura.
  - `desdeSeq` es el primer `seq` después del último punto de control que coincidió.
  - En las rupturas de forma, y desde 31c-2 en las entradas con referencia en `datos/`, `desdeSeq = seq`.
- **El reporte lleva dos rupturas:** `primeraRuptura` (la del primer paso que falla) y `cadenaRota` (la primera ruptura de una cadena del paso 3; si no hay ninguna, el primer hallazgo del paso 3 o del 4). Así se cumple TST-041 aunque el paso 1 también falle.

## 4. `SUPUESTO:` y `PREGUNTA ABIERTA`

1. **Reporte.** `SUPUESTO:` JCS, claves en inglés y sin hora ni rutas locales; C# y Python dan los mismos bytes salvo `tool`. `PREGUNTA ABIERTA:` ¿claves en español para el perito?
2. **Todos los pasos corren.** `SUPUESTO:` se corren todos y gana el peor veredicto. `PREGUNTA ABIERTA:` ¿detenerse en el primer paso que falla?
3. **Códigos de salida.** `SUPUESTO:` 0/1/2/3 de §3; un ZIP ilegible es 1 (no es el paquete firmado) y un `v` desconocido es 3. `PREGUNTA ABIERTA:` ¿se aprueba la tabla?
4. **Primera ruptura con rango.** `SUPUESTO:` sin referencia por entrada, se informa el tramo `desdeSeq…seq`. `PREGUNTA ABIERTA:` ¿basta el tramo para TST-041, o se exige 31c-1?
5. **De dónde sale el JWKS.** `SUPUESTO:` embebido en la CLI (un archivo del repositorio que se actualiza por PR después de publicar cada llave) o con `--jwks`; nunca dentro del paquete; sin llaves, el paso 2 es "no evaluado" y la salida es 3. `PREGUNTA ABIERTA:` ¿se aprueba?
6. **Primer anclaje del rango.** `SUPUESTO:` sin red se acepta su `prevAnchorSha256` como punto de partida y el reporte lo dice; solo `--online` lo liga al testigo público. `PREGUNTA ABIERTA:` ¿agregar al paquete el anclaje del día anterior? Sería un cambio a ADR-IMP-010, antes de producción.
7. **Entrada.** `SUPUESTO:` un ZIP o la carpeta extraída; nada se extrae a disco; cada entrada se lee hasta sus `bytes` más 1; solo Deflate y Stored. `PREGUNTA ABIERTA:` ¿aceptar la carpeta, para que el perito verifique justo los archivos que abre?
8. **Opciones.** `SUPUESTO:` *parser* propio, sin System.CommandLine; las opciones en español salvo `--online` y `--json`. `PREGUNTA ABIERTA:` ¿prefiere el dueño aprobar System.CommandLine con un ADR?
9. **Binarios.** `SUPUESTO:` autocontenidos y de un solo archivo, sin recorte ni AOT, con `InvariantGlobalization` (fechas ISO 8601 en el texto, sin ICU); 6 RID, y en el CI de un PR solo `linux-x64`. `PREGUNTA ABIERTA:` ¿se aprueba?
10. **Python.** `SUPUESTO:` la misma verificación sin red, con Python 3.10 o posterior; `--online` solo en la CLI .NET en la v1. `PREGUNTA ABIERTA:` ¿se aprueba?
11. **Alcance del paso 6.** `SUPUESTO:` solo referencias y filas; no compara los valores de una fila con el cuerpo de su entrada (la biblioteca no lee cuerpos). Un cambio hecho solo en `time.Punch` sigue sin verse (el `SUPUESTO` de 15g). `PREGUNTA ABIERTA:` ¿se acepta ese límite?
12. **`entryHash` en `datos/`.** `SUPUESTO:` va solo si la plantilla lo pide; sin la columna, el paso 6 informa "sin referencias" y no es ruptura. `PREGUNTA ABIERTA:` ¿agregarlo siempre, como lista REP-028, aunque la plantilla de la autoridad no lo pida?
13. **Registro público.** `SUPUESTO:` comando por el outbox, idempotente por `Code`. Con un RFC de 13 caracteres (persona física) no se guarda el nombre y se muestra "Patrón registrado". `RecordCount` son las filas de `datos/`. `ExpiresAtUtc` es nulo: el registro dura lo que el `ExportJob`, no los 7 días del archivo. Sin *backfill*, porque no hay producción. `PREGUNTA ABIERTA:` ¿se aprueba?
14. **Búsqueda.** `SUPUESTO:` por código o por folio, como promete `LEEME.txt`. `PREGUNTA ABIERTA:` ¿también por folio?
15. **`POST /verify/manifests`.** `SUPUESTO:` recibe solo el SHA-256 del manifiesto (SUPUESTO-UX-14), no `manifest.json` + `manifest.jws` como dice 07. `PREGUNTA ABIERTA:` ¿se aprueba el cambio de contrato? **Sustituido en 31e:** se construyó lo que dice 07, y la variante con el hash queda como propuesta (§13, `SUPUESTO` 76 y 80).
16. **`GET /verify/{código}`.** `SUPUESTO:` JSON o la página según `Accept`; responde en todos los hosts de la Api y está en el documento OpenAPI. `PREGUNTA ABIERTA:` ¿solo en `verify.`?
17. **Fecha.** `SUPUESTO:` "generado el" en la zona del Centro, con el formato de UX-132 (03/02/2027), no el de RF-AUT-004 CA1 (03-feb-2027). `PREGUNTA ABIERTA:` ¿cuál formato se usa? **Cambia en 31e:** la página del servidor usa el de RF-AUT-004 CA1 (§13, `SUPUESTO` 85); la pregunta sigue abierta.
18. **Límite.** `SUPUESTO:` `auth-sensitive` por IP, 10 por 15 min; los anclajes de plataforma y el JWKS no tienen política propia (los protegen la caché y el WAF). `PREGUNTA ABIERTA:` ¿alcanza para un inspector detrás de una red compartida?
19. **La página no verifica la firma.** `SUPUESTO:` compara los archivos y envía el hash del manifiesto; el registro hace de prueba de origen. El lector ZIP es propio, sin paquete npm. `PREGUNTA ABIERTA:` ¿se acepta así?
20. **Forma de la raíz de plataforma.** `SUPUESTO:`
    - la hoja es `{"anchorSha256","tenant"}`, con `tenant = SHA-256("jornada-platform-anchor/v1|tenant|" + tenantId)`;
    - las hojas se ordenan por ese hash;
    - el documento se encadena por `prevPlatformSha256` y se escribe aunque no haya tenants;
    - un tenant sin anclaje ese día no entra.

    `PREGUNTA ABIERTA:` ¿esperar a que todos los tenants tengan su anclaje?
21. **Qué se publica de la raíz.** `SUPUESTO:` la prueba por tenant, no la lista de hojas, para no revelar cuántos clientes hay. `PREGUNTA ABIERTA:` ¿se aprueba?
22. **Revocación.** `SUPUESTO:` queda fuera de la v1; un registro con `RevokedAtUtc` responde `NoMatch`, pero no hay flujo para revocarlo. `PREGUNTA ABIERTA:` la 7 de ADR-IMP-011.
23. **`POST /integrity/verifications`.** `SUPUESTO:` no entra en este plan. SEC-009 pide un "reporte firmado" y la tabla de 10 asigna API-Integrity al bloque, pero el alcance escrito del bloque no lo lista. `PREGUNTA ABIERTA:` ¿se agrega como 31k?

## 5. En espera, y por qué

- **`convenios.csv` (30f):** su fuente está por decidir. El paso 6 lo verificará cuando exista; mientras no esté en el manifiesto, no hay nada que comprobar.
- **PDF (`reporte.pdf`, `integridad.pdf`, `convenios/*.pdf`) y la constancia del trabajador (RF-MAR-014, BLK-F1-027):** esperan la revisión G2b de la licencia de QuestPDF (29h, 05 A-07). Hasta entonces la CLI solo los compara por hash (paso 1). `integridad.pdf`, con el resultado de la autoverificación, llegará con ellos.
- **Binarios firmados [dueño]:** Authenticode o Trusted Signing, Developer ID con notarización de Apple y firma para Linux. Necesitan certificados y cuentas del dueño.
- **Publicación [dueño]:**
  - el repositorio abierto MIT;
  - GitHub Releases y nuget.org (con la reserva del id);
  - la copia del verificador Python y de las especificaciones.
- **Dominio público [dueño]:**
  - `verify.`, que hoy es un marcador (05 A-01, 07 S-01), con su DNS y su certificado TLS;
  - el límite y la regla del WAF en producción;
  - el JWKS de producción embebido, que necesita las llaves de producción.
- **TST-056 y TST-096 (e), en su parte de `jornada-verify`:** esperan BLK-F1-013.
- **El ciclo de integridad nocturno:** espera `staging`.
- **El sello RFC 3161 o NOM-151 de la raíz de plataforma:** es Fase 2 (05 §5.10).
- **`datos/resumenes.csv`:** espera BLK-F1-028.

## 6. Cambios a docs propuestos (para un PR de documentación del dueño)

- **07 API-PublicVerify:**
  - una variante de `POST /verify/manifests` que reciba solo el hash; 31e construyó la de 07, con los dos archivos (`SUPUESTO` 80);
  - la ruta nueva `GET /anchors/platform/{fecha}/tenants/{hash}`;
  - la forma JSON de `/verify` (`SUPUESTO` 82).
- **05 §5.7:** la ruptura con `desdeSeq`, el primer anclaje del rango, de dónde sale el JWKS y los códigos de salida.
- **05 §5.6:** la forma de la raíz de plataforma (ADR-IMP-013).
- **11 TST-041:** como la exportación honesta se niega ante una cadena rota, la parte de la CLI usa un paquete de un generador comprometido.
- **02 RF-AUT-004 CA1 frente a 09 UX-132:** el formato de la fecha.
- **04 REP-028:** si `entryHash` va siempre o solo cuando la plantilla lo pide. Desde 31c-1 (§11), además:
  - los nombres de los campos (`punch.entryHash`, `workday.entryHashes`);
  - que una jornada referencia todos sus marcajes, también los invalidados, en `seq` ascendente;
  - que la referencia es el hash que la entrada guarda;
  - el separador `|` de la lista (`SUPUESTO` 58 a 61).
- **06 ENT-AuthorityExportTemplate y 02 RF-AUT-006:** el vocabulario de `jornada-export-template/v1` crece sin cambiar de nombre (`SUPUESTO` 58).
- **Desde 31d (§12):**
  - **07 §5.2:** el comando se llama `RegisterPublicVerificationV1`, versionado como los demás comandos, y vive en `Platform.Contracts.PublicVerification`. El tenant va en el sobre del outbox, no en el cuerpo (`SUPUESTO` 75).
  - **06 ENT-PublicVerificationRecord:**
    - con un patrón persona física, `EmployerLegalName` queda nulo; no se guarda el nombre para ocultarlo después (`SUPUESTO` 67);
    - `Kind` `AuthorityExport` corresponde al `Kind` `Authority` de `ExportJob` (`SUPUESTO` 70);
    - `GeneratedAtUtc` es el `generatedAt` del manifiesto (`SUPUESTO` 71);
    - `Code` tiene la forma del código impreso (`SUPUESTO` 72);
    - un registro por `ExportJob`, como dice el diagrama (`SUPUESTO` 73).
  - **05 §4.4:** los permisos de la tabla: `SELECT` para el Api y `INSERT` para el Worker (`SUPUESTO` 74).
- **Desde 31e (§13):**
  - **07 API-PublicVerify:**
    - `{code}` de `GET /verify/{code}` también acepta el folio, y lo que escribe la persona se normaliza (`SUPUESTO` 81);
    - `NoMatch` responde 200 con la misma forma que `Authentic` (`SUPUESTO` 82);
    - la regla de `Accept` entre el JSON y la página, sin 406 (`SUPUESTO` 83);
    - la forma del cuerpo de `POST /verify/manifests`, `{"manifestJson","manifestJws"}` en base64, y sus límites (`SUPUESTO` 76 y 77);
    - que la fila de `POST /verify/manifests` diga `auth-sensitive`, como la del GET y §1.7 (`SUPUESTO` 87).
  - **07 §1.1:** con el límite de 256 KB de un cuerpo JSON, el manifiesto de un paquete real con más de unos 1,100 archivos de prueba no cabe (`SUPUESTO` 77).
  - **07 §1.7:** `auth-sensitive` sin cuenta cuenta solo por la dirección, y una dirección IPv6 por su /64 (`SUPUESTO` 86).
  - **09 SUPUESTO-UX-14 y el plan de 31f (§2):** "solo envía el SHA-256 del manifiesto" y "ninguna petición lleva contenido del paquete" chocan con el POST de 07, que recibe `manifest.json` (`SUPUESTO` 80).
- **Desde 31g-1 (§14):**
  - **05 §5.6:** la forma de la raíz de plataforma, según ADR-IMP-013:
    - la hoja `{"anchorSha256","tenant"}` y el texto del hash del tenant (`SUPUESTO` 89);
    - el orden por ese hash y el árbol vacío (`SUPUESTO` 90);
    - el documento con siete claves y sin `leafCount` (`SUPUESTO` 91 y 92);
    - la génesis de la plataforma (`SUPUESTO` 93);
    - el archivo de hojas, que no se publica, y las rutas `anchors/v1/platform/{yyyy}/{MM}/{dd}/platform.json` y `…/leaves.jsonl.gz` (`SUPUESTO` 97).
  - **07 API-PublicVerify:**
    - la forma JSON de `GET /anchors/platform/{date}`: los bytes canónicos de `platform.json` (`SUPUESTO` 92);
    - "solo hashes" frente a `date`, `basis`, `generatedAt` y `generator` (`SUPUESTO` 92);
    - la ruta nueva `GET /anchors/platform/{fecha}/tenants/{hash}`, ya listada arriba, con la forma de la prueba (`SUPUESTO` 94).
  - **05 §5.10 y Q-05:** el sello RFC 3161 de Fase 2 sobre `platformSha256` (`SUPUESTO` 98).
  - **06 ENT-AnchorReceipt:** el recibo de la raíz de plataforma no tiene tenant, y la tabla lleva `TenantId` (`SUPUESTO` 98).
- **Desde 31g-2 (§15):**
  - **07 API-PublicVerify, `GET /anchors/platform/{date}`:**
    - la respuesta: los bytes exactos de `platform.json` como `application/json`, con el esquema `PlatformRootDocument` en el contrato (`SUPUESTO` 107);
    - la caché: `public, max-age=31536000, immutable` para un día escrito, y `no-store` si la solicitud trae cookies (`SUPUESTO` 105);
    - 404 `NotFound` para un día sin documento (no ha terminado, no se ha escrito o es anterior al primero) y 400 `ValidationFailed` para una fecha fuera de forma, los dos con `no-store` (`SUPUESTO` 105);
    - la traza: `x-sec` SEC-007 y SEC-009, sin `x-rf` (`SUPUESTO` 106);
    - el host y la cuota: todos los hosts de la Api, no solo `verify.`, y sin política propia (`SUPUESTO` 106; preguntas 16 y 18 de §4).
  - **05 §9.2:** la fila de `PlatformAnchorJob`, a las 00:40 UTC en la cola `critical`, con su alerta P1 en RNF-026 (`SUPUESTO` 109).
  - **05 §5.6:**
    - la cadena vive en WORM: dónde empieza, cómo se ponen al día los días atrasados y qué se adopta de otra corrida (`SUPUESTO` 99, 100 y 102);
    - el tenant cuyo anclaje llega después de las 00:40 (`SUPUESTO` 101, pregunta 20 de §4);
    - el anclaje se atestigua tal como está en WORM (`SUPUESTO` 103);
    - el archivo de hojas de un día sin tenants es un gzip de 20 bytes (`SUPUESTO` 104).
- **Desde 31i (§16):**
  - **05 §5.7:**
    - el repositorio abierto lleva las ocho especificaciones de `docs/verificacion/` y la guía, no solo `jornada-ledger/v1` (`SUPUESTO` 118);
    - que los binarios de Linux son para glibc, y cómo se llaman los binarios y `SHA256SUMS` (`SUPUESTO` 111 y 114).
  - **ADR-IMP-012, punto 2:** `jornada-verify-report/v1` se congela con la primera versión *publicada* de la CLI, no con 31i, que no publica (`SUPUESTO` 121).
  - **ADR-IMP-010 y `LEEME.txt`:** cinco pasos frente a los seis del reporte (`SUPUESTO` 122).
- **Desde 31f (§17):**
  - **09 UX-132:**
    - la ruta de la página en la web, `/verificar`, y qué responde en `verify.` (`SUPUESTO` 124; el 84 de §13);
    - el texto de SUPUESTO-UX-14 ("solo envía la huella"): la página envía `manifest.json` y `manifest.jws`, como 07 (`SUPUESTO` 128; el 80 de §13 sigue abierto);
    - "indica qué archivo no coincide": el primero en el título y la lista de todos, hasta 50 (`SUPUESTO` 131);
    - el estado "revocado" no se distingue de "No coincide", porque la API no lo dice (`SUPUESTO` 131; el 82 de §13);
    - el formato de la fecha, 03-feb-2027, frente a 03/02/2027 (`SUPUESTO` 132; la 17 de §4);
    - el modo de solo manifiesto, con `manifest.json` y `manifest.jws` sin el ZIP (`SUPUESTO` 128).
  - **02 RF-AUT-004:** si "Documento: …" (el `kind`) se muestra, como hace la página (`SUPUESTO` 131; el 82 de §13).
  - **07 API-PublicVerify:** que la página no compara un archivo de más de 256 MiB, el `MaxEntryBytes` de `jornada-verify`, y no envía nada (`SUPUESTO` 127).
  - **11 TST-045 y TST-111:** la parte de la página, con el paquete dorado en Vitest y en Playwright (`SUPUESTO` 134).

## 7. Parte 31a-1: el reporte y los pasos 1 y 2

Lo fija [ADR-IMP-012](../adr/ADR-IMP-012-reporte-de-verificacion.md) (propuesto). No agrega paquetes NuGet ni de Python.

### Qué se construyó

- **`PackageVerifierV1.Verify(fuente, jwks, opciones)`** (`src/Tools/Jornada.Verifier/PackageVerifierV1.cs`):
  - corre sobre una `PackageSource` (las rutas en el orden de las entradas y una función que abre cada una);
  - evalúa el paso 1 (las entradas, `manifest.json`, cada archivo, las líneas de cada `.jsonl` contra `rows` y las referencias de ADR-IMP-010 §10) y el paso 2 (`manifest.jws` contra el JWKS que recibe);
  - deja los pasos 3 a 6 en `notEvaluated` con `NotImplemented`;
  - nunca lanza una excepción por lo que trae el paquete. Las opciones son el `tool` del reporte y el límite de memoria por entrada (256 MiB).
- **`VerifyReportV1`** (`VerifyReportV1.cs`): el reporte, sus bytes canónicos (`Canonicalize`, que rechaza un reporte fuera de su forma), el veredicto, el código de salida (0, 1 o 3), `FirstBreak` y `ChainBreak`. Lleva códigos (`VerifyFindingCode`, `VerifyReason`), nunca texto para personas: el texto es de 31b.
- **El veredicto es `Incomplete` mientras algún paso sea `NotImplemented`** (ADR-IMP-012, punto 10; era el 7 antes de 31a-2).
  - Un paso que esta versión todavía no implementa cuenta como cualquier paso sin evaluar. Un verificador de integridad nunca da `Intact` (0) a un paquete cuyas cadenas, pruebas y anclajes no revisó: un perito podría tomar el 0 de una versión temprana como prueba.
  - Hasta 31a-2 y 31c-2, un paquete íntegro da 3, y uno con una ruptura en los pasos 1 o 2 da 1.
  - La primera parte que implemente el último paso que falta regenera `verify-v1` (`JORNADA_WRITE_VECTORS=1`), para que los casos íntegros den 0. También cambia su código de salida esperado en `VerifyVectors.cs` y la prueba que hoy exige que ningún caso sea `Intact`.
- **`ManifestV1.VerifyFiles`** da los mismos veredictos que antes. Ahora comparte su recorrido con el verificador (`FileUnion`, `Presence` y `CompareBytes`, internos) y lee cada archivo hasta sus `bytes` más uno, no hasta el final.
- **Python** (`jornada_ledger_ref.py`):
  - `verify_package` da los mismos bytes desde una `PackageSource`, un ZIP (`zipfile`) o una carpeta. En la carpeta, un enlace simbólico es una entrada que no se puede leer;
  - `check-vectors vectors/verify-v1`;
  - el comando `verify <paquete> [--jwks <archivo>]`, que imprime el reporte y sale con su código.
- **CI:** una línea más en el paso del verificador Python de `ci-backend.yml`.

### Pruebas

- **Vectores** `tests/Jornada.Verifier.Tests/vectors/verify-v1/verify.json`, generados por `VerifyVectors.cs`:
  - el paquete de `package-v1/files.json` con su manifiesto y una firma de la llave de prueba v1;
  - 53 casos con su código de salida y los bytes exactos del reporte;
  - el código de salida y la primera ruptura de cada caso están escritos a mano, y el generador los comprueba.

  Entre los casos están los de §2: íntegro (3, con JWKS, sin JWKS o con uno vacío: los pasos 3 a 6 aún no se evalúan), un byte cambiado en `datos/marcajes.csv`, un archivo que falta, uno que sobra, uno repetido, `leeme.txt` junto a `LEEME.txt`, `rows` alterado y firmado de nuevo, una firma de otra llave y un `kid` desconocido. Además cubren cada código de hallazgo y cada razón, el tope de 1000 hallazgos y casos de dos fallas. De los 53 casos, 46 dan 1 y 7 dan 3; ninguno da 0 todavía.
- **C#** (`Jornada.Verifier.Tests`, de 85 a 99 pruebas):
  - `VerifyGoldenVectorTests` (6): el archivo es lo que genera `VerifyVectors`, cada reporte byte a byte desde memoria y desde un ZIP de `System.IO.Compression`, y la cobertura de códigos y razones;
  - `PackageVerifierSpecificationTests` (8):
    - ningún byte cambiado, quitado o agregado lanza una excepción, y todos dan 1;
    - el verificador coincide con `VerifyFiles` en los 25 casos de `files.json`;
    - un sustituto suelto se escribe como U+FFFD;
    - cada entrada se abre una vez y se lee hasta sus `bytes` más uno;
    - un paquete íntegro da 3 mientras los pasos 3 a 6 sean `NotImplemented`, y solo un reporte con los seis pasos aprobados es `Intact`;
    - las opciones y el reporte rechazan lo que está fuera de su forma.
- **Python:** `check-vectors` da cada reporte byte a byte desde memoria y desde un ZIP, y el íntegro también desde una carpeta.
- **Sin cambios:** `Jornada.ArchitectureTests` (224), `Jornada.Modules.Reporting.Tests` (431) y `EvidencePackageTests` (13, Testcontainers) siguen en verde con `VerifyFiles` reescrito.

### `SUPUESTO:` y `PREGUNTA ABIERTA` de esta parte

Se suman a los de §4 (esta parte fija los `SUPUESTO` 1, 2, 3 y 5). Cada uno es una `PREGUNTA ABIERTA` de ADR-IMP-012:

24. **`UnknownKid` y `MalformedKey` son rupturas.** `SUPUESTO:` dan 1, como en ADR-IMP-011. `PREGUNTA ABIERTA:` un JWKS embebido desactualizado también da `UnknownKid`; ¿debe dar 3?
25. **Todos los hallazgos de un paso, con tope.** `SUPUESTO:` se listan ordenados por ruta y código, hasta 1000 por paso, y `omitted` cuenta el resto. `PREGUNTA ABIERTA:` ¿se aprueba, o basta el primero de cada paso?
26. **`DuplicateEntry` y `CaseCollision`.** `SUPUESTO:` son códigos propios. Una ruta repetida no se compara, y `CaseCollision` marca cada ruta del grupo. `PREGUNTA ABIERTA:` ¿se aprueban?
27. **Límite de memoria.** `SUPUESTO:` `manifest.json`, `manifest.jws` y cada `.jsonl` que se cuenta se leen completos hasta 256 MiB; uno más grande es `TooLarge` y da 1. `PREGUNTA ABIERTA:` ¿se aprueba el límite, y debe dar 1 o 3?
28. **La forma de la firma sin llaves.** `SUPUESTO:` un `manifest.jws` mal formado da 1 aunque no haya JWKS. `PREGUNTA ABIERTA:` ¿se aprueba?
29. **Versión desconocida.** `SUPUESTO:` solo un manifiesto canónico con un `v` entero distinto de 1 da `UnsupportedVersion` (3); cualquier otro manifiesto ilegible es una ruptura. `PREGUNTA ABIERTA:` ¿se aprueba?
30. **Rutas con sustitutos sueltos.** `SUPUESTO:` se escriben con U+FFFD, porque JCS no los admite. `PREGUNTA ABIERTA:` ¿se aprueba?
31. **`manifestSha256` de cualquier contenido.** `SUPUESTO:` va siempre que haya una sola entrada `manifest.json` legible, aunque no sea un manifiesto. `PREGUNTA ABIERTA:` ¿se aprueba?

### Para 31b

- **Nombres del ZIP.** `zipfile` decodifica en cp437 un nombre sin la marca UTF-8, y `ZipArchive`, por omisión, en UTF-8. Los vectores solo usan nombres ASCII o con la marca. 31b debe fijar la lectura (por ejemplo, que un nombre no ASCII sin la marca sea `UnreadableEntry`) y probarla en las dos implementaciones.
- **CRC.** `zipfile` revisa el CRC al llegar al final de una entrada, y el verificador lee cada archivo hasta sus `bytes` más uno, así que llega al final de los que coinciden. 31b debe confirmar que `ZipArchive` también lo revisa, o revisarlo por su cuenta, y agregar casos de un ZIP dañado y de una entrada cifrada (salida 1).
- **Código 0.** Hasta 31c-2 el paso 6 es `NotImplemented`, así que la prueba de integración de TST-045 de 31b-2 (§2) da 3 con el paquete íntegro, no 0. El 0 llega con 31c-2.
- **Carpeta.** En Python, `directory_source` toma los archivos regulares, ordena las rutas por unidades UTF-16 y nunca sigue un enlace simbólico. La fuente de carpeta de la CLI .NET debe hacer lo mismo (`SUPUESTO` 7).

## 8. Parte 31a-2: los pasos 3 a 5 y la primera ruptura

Amplía [ADR-IMP-012](../adr/ADR-IMP-012-reporte-de-verificacion.md) (puntos 2, 3 y 6 a 13; sus puntos 6 a 9 de antes ahora son 9 a 12). No cambia ningún formato congelado y no agrega paquetes NuGet ni de Python.

### Qué se construyó

- **Paso 3** (`PackageVerifierV1.cs`): cada cadena de `manifest.ledger`, por trabajador, hasta su primera ruptura.
  - Cada tramo empieza en la génesis o en la hoja de la prueba de su `baseDate`, que debe ser la entrada `fromSeq − 1`.
  - Cada línea debe ser una entrada del tenant y de la cadena, con el `seq` de su lugar. Su hash se recalcula con `LedgerV1.EntryHash`, porque la línea no lo trae.
  - Los puntos de control son la hoja de cada prueba del trabajador que está en el paquete y, en el `seq` del corte, el `entryHash` de `cutoff.chains`.
- **La primera ruptura** es `{employee, seq, fromSeq, code}` en el hallazgo (§3):
  - `seq` es donde se detecta;
  - `fromSeq` es el primer `seq` después del último punto de control que coincidió; al empezar, el primero del tramo;
  - en una ruptura de forma o de lugar (`MalformedEntry`, `WrongChain`, `SeqMismatch`, `MissingEntries`, `ExtraEntries`, `MissingBase`, `BaseNotLeaf` o un problema del archivo), `fromSeq = seq`.
- **Cómo se implementa `fromSeq`:** al recorrer un tramo se guarda `proven`, el último `seq` que un punto de control confirmó (al inicio, `fromSeq − 1` del tramo). Si una hoja o el corte no coincide en `seq`, la ruptura va de `proven + 1` a `seq`. Si coinciden, `proven = seq`.
- **Paso 4:** cada prueba listada en `pruebas/{fecha}/{employeeId}.json` y la de cada `baseDate`, por ruta. Se revisa que sea del tenant del manifiesto, del día y del trabajador de su ruta, que su día esté en `anchors` con su anclaje en el paquete, y `ProofV1.Verify`.
- **Paso 5:** `AnchorVerifier.Verify` de rango sobre `anchors`, desde el `prevAnchorSha256` del primer documento.
  - Ese punto de partida va en el reporte como `anchorStart` (`SUPUESTO` 6).
  - Sin rango ni archivos en `anclajes/`, el paso queda `NoAnchors` (3).
- **Hallazgos nuevos** (`VerifyFindingCode`, en este orden después de `BadSignature`):
  - `UnexpectedFile` (pasos 3 a 5);
  - del paso 3: `MissingEntries`, `ExtraEntries`, `MalformedEntry`, `WrongChain`, `SeqMismatch`, `MissingBase`, `BaseNotLeaf`, `LeafMismatch` y `CutoffMismatch`;
  - del paso 4: `ProofNotCanonical`, `MalformedProof`, `WrongEmployee`, `MissingAnchor`, y los de `ProofV1.Verify`: `AnchorSha256Mismatch`, `AnchorNotCanonical`, `MalformedAnchor`, `WrongTenant`, `WrongDate`, `WrongEmployer`, `LeafCountMismatch`, `TenantLeafCountMismatch`, `LeafPathMismatch` y `TenantPathMismatch`;
  - del paso 5: `DayGap`, `PrevAnchorMismatch` y `TenantRootMismatch`, además de `AnchorNotCanonical`, `MalformedAnchor` y `WrongTenant`.
- **Razón nueva:** `NoAnchors`.
- **El reporte** (`VerifyReportV1.cs`) agrega `anchorStart` en el nivel superior, y `employee`, `seq` y `fromSeq` en una ruptura de cadena. `Canonicalize` rechaza una ruptura con solo parte de esos campos o con `fromSeq` fuera de `1…seq`. `chainBreak` ya no es siempre `null`: es la primera ruptura de una cadena del paso 3, aunque un `UnexpectedFile` de `ledger/` vaya antes (revisión).
- **Lectura:** los pasos 3 a 5 leen lo que trae el paquete, coincida o no con el manifiesto.
  - El archivo de cada cadena, cada prueba y cada anclaje del rango se abre una sola vez y se lee completo, hasta 256 MiB. En esa misma lectura el paso 1 lo compara, hasta sus `bytes` más uno: los dos pasos juzgan los mismos bytes.
  - Uno más grande es `TooLarge` en su paso, y tampoco se vuelve a abrir.
  - **Memoria** (revisión, ADR-IMP-012 punto 12): ningún paso guarda los bytes de una entrada para otro. Se leen los anclajes por día, cada uno con las pruebas de su día (de una prueba solo queda su hoja), y después cada cadena. El verificador guarda a la vez los bytes de a lo más dos entradas, así que la memoria no crece con el número de entradas.
- **Python** (`jornada_ledger_ref.py`): `verify_package` hace lo mismo y da los mismos bytes. El recorrido vive en la clase `_Run`, como `Run` en C#.
- **El comando `verify` de Python** (MINOR de la revisión de #358). Antes, un `--jwks` que no existe daba un *traceback* y 1, y una ruta del paquete que no existe daba 1. Ahora, como dice la tabla de ADR-IMP-012:
  - un JWKS que no existe o no se puede leer da 2, con un mensaje en stderr;
  - una ruta del paquete que no existe o no se puede leer, o una carpeta que no se puede listar, da 2;
  - un archivo que no es un ZIP da 1;
  - una entrada que no se puede leer **dentro** del paquete sigue siendo el hallazgo `UnreadableEntry` del reporte.
- **Documentación:** ADR-IMP-012, el comentario del paso del verificador Python en `ci-backend.yml`, el `README.md` y el comentario de `Jornada.Verifier.csproj` (este, desde la revisión) dicen ahora "pasos 1 a 5". La línea de CI de `verify-v1` no cambia.

### Pruebas

- **Vectores** `verify-v1`, regenerados con `JORNADA_WRITE_VECTORS=1`:
  - El paquete ya no es el de `package-v1`, que no es coherente (su cadena es de otro tenant). Lo arma `tests/Jornada.Verifier.Tests/VerifyPackage.cs` con los formatos del verificador:
    - la cadena de A, de `seq` 1 a 12 desde su génesis, con pruebas del 14, 15 y 17 de enero de 2027; sus `seq` 11 y 12 son del 18, después del último día anclado, y solo el corte los prueba;
    - la cadena de B, de `seq` 3 a 5 desde la hoja (`seq` 2) de su día base, el 14, con pruebas del 15 y del 16; su corte es el `seq` 6, que el paquete no trae;
    - C, solo con su corte;
    - cuatro anclajes, del 14 al 17, con hojas de otros trabajadores y de una segunda razón social. El primero sigue a un documento del 13 que el paquete no trae.
  - **95 casos** (53 antes): 85 dan 1 y 10 dan 3; ninguno da 0 todavía. Dos los agregó la revisión (abajo).
  - El generador comprueba, escritos a mano, el código de salida, `firstBreak` y `chainBreak` con su `seq` y su `fromSeq`.
  - **Casos nuevos:**
    - íntegro con la cadena de A en dos tramos, e íntegro sin anclajes todavía (`NoAnchors`);
    - una entrada de A cambiada (`seq` 4): `LeafMismatch` en el 6 desde el 3, firmada de nuevo y sin firmar (paso 1 `Sha256Mismatch` y, en `chainBreak`, la cadena);
    - una entrada cambiada después del último día probado: `CutoffMismatch` en el 12 desde el 11;
    - una entrada de B cambiada: `LeafMismatch` en el 4 desde el 3, el inicio de su tramo;
    - entradas de otro tenant y de otro trabajador (`WrongChain`), una línea quitada y una repetida (`SeqMismatch`), la última línea quitada (`MissingEntries`), una línea de más (`ExtraEntries`) y una línea que no es una entrada (`MalformedEntry`);
    - una base que no es la hoja (`BaseNotLeaf`), la prueba base quitada (`MissingBase`) y un corte con otro hash (`CutoffMismatch`);
    - una prueba de otro día (`WrongDate`), de otro trabajador (`WrongEmployee`) y de otro tenant (`WrongTenant`); indentada, de versión 2, y con otro `employer`, `leafCount`, `tenantLeafCount`, `leafIndex` o `tenantPath`;
    - el rango sin el último día, `anchors: null` con los archivos aún listados, un anclaje que falta (`DayGap`) y uno repetido;
    - un anclaje reescrito con su prueba hecha de nuevo (`PrevAnchorMismatch`) y sin ella (`AnchorSha256Mismatch`); indentado (`AnchorNotCanonical`), de versión 2 (`MalformedAnchor`, sin `anchorStart`), de otro tenant y con otro `tenantRoot`;
    - archivos inesperados en `ledger/`, `pruebas/` y `anclajes/` (`UnexpectedFile`);
    - el archivo de una cadena, una prueba y un anclaje ilegibles.
  - Los casos de 31a-1 siguen, ahora sobre este paquete, y algunos agregan su `chainBreak` (por ejemplo, un anclaje que falta da `MissingAnchor` en la prueba de su día).
- **C#** (`Jornada.Verifier.Tests`, de 99 a 102 pruebas):
  - `VerifyGoldenVectorTests` (7): el paquete está firmado con la llave v1 y lista exactamente sus archivos (reemplaza a "es el de `package-v1`"), y el paquete íntegro pasa los pasos 1 a 5 con su `anchorStart`;
  - `PackageVerifierSpecificationTests` (8): un paquete íntegro pasa los pasos 1 a 5 y da 3 por el paso 6; el reporte rechaza una ruptura de cadena sin todos sus campos y un `anchorStart` que no tiene 32 bytes;
  - `PackageVerifierMemoryTests` (2, de la revisión): la memoria acotada, con y sin entradas `TooLarge`.
- **Python:** `check-vectors vectors/verify-v1` da los 95 reportes byte a byte desde memoria y desde un ZIP, y el íntegro desde una carpeta. También comprueba por su cuenta que el paquete íntegro pase los pasos 1 a 5, y corre el comando `verify`: un ZIP íntegro (3, con el reporte), un JWKS que no existe (2), un paquete que no existe (2, con y sin `--jwks`), un archivo que no es un ZIP (1) y `--jwks` sin archivo (2).
- **Integración:** `EvidencePackageTests` (17, Testcontainers) corre `PackageVerifierV1` sobre cada ZIP del escritor real con el JWKS publicado. Exige los pasos 1 a 5 aprobados, el paso 6 `NotImplemented`, `Incomplete`, sin `firstBreak` ni `chainBreak`, y `anchorStart` en el primer día de `anchors`. Su propia verificación sigue como segundo testigo.
- **Sin cambios:** `Jornada.ArchitectureTests` (224) y `Jornada.Modules.Reporting.Tests` (453) siguen en verde.

### Correcciones de la revisión (#360)

1. **Memoria acotada** (MAJOR, SEC-009). La versión anterior guardaba los bytes de cada cadena, prueba y anclaje durante toda la corrida. Un paquete hostil, con miles de cadenas de 256 MiB que se comprimen a unos KB, agotaba la memoria.
   - Ahora cada entrada se abre una vez, en el orden del punto 12 de ADR-IMP-012: el manifiesto y la firma; los anclajes por día con las pruebas de su día (de una prueba solo queda su hoja y su hallazgo); cada cadena, que el paso 1 compara y el paso 3 recorre en la misma lectura; y el resto.
   - Las líneas de una cadena se cuentan y se recorren sin hacer una lista. Un archivo `TooLarge` de los pasos 3 a 5 ya no se abre dos veces.
   - Los 93 reportes de antes no cambian ni un byte. Python sigue el mismo orden; su memoria no se prueba, solo sus bytes.
   - `PackageVerifierMemoryTests` mide el montículo cada vez que el verificador abre una entrada: antes de una cadena o un anclaje no guarda los bytes de ninguna, y antes de una prueba solo los del anclaje de su día. Con la caché anterior falla.
2. **`chainBreak` con un `UnexpectedFile` de `ledger/`** (MINOR, TST-041). Antes era el primer hallazgo del paso 3, que podía ser un archivo de `ledger/` ordenado antes que la cadena rota. Ahora es el primer hallazgo del paso 3 que nombra a un trabajador; sin ninguno, el de antes. Se prefirió a mover ese `UnexpectedFile` al paso 1: los de `ledger/`, `pruebas/` y `anclajes/` siguen en su paso y ningún reporte anterior cambia. Igual en Python. Caso nuevo: un archivo `ledger/0.txt` y una entrada de A cambiada dan `UnexpectedFile` como `firstBreak` y `LeafMismatch` en `chainBreak`.
3. **El tramo sin comprobar** (MINOR, `SUPUESTO` 35, `PREGUNTA ABIERTA` 12 de ADR-IMP-012). Caso nuevo en C# y Python: B con el tramo 3 a 6, la hoja del `seq` 5 probada, el corte en el `seq` 7 (fuera del paquete) y el `seq` 6 cambiado y firmado de nuevo da 3, sin `chainBreak`.
4. **Estado de la nota** (MINOR): 31a-1 está en `main` (#358), y los conteos de esta sección son los de ahora.

### `SUPUESTO:` y `PREGUNTA ABIERTA` de esta parte

Se suman a los de §4 y §7. Cada uno es una `PREGUNTA ABIERTA` de ADR-IMP-012 (de la 9 a la 17):

32. **Una ruptura por cadena, por prueba y en la cadena de anclajes.** `SUPUESTO:` cada paso da la primera ruptura de cada cadena, de cada prueba y de la cadena de anclajes, y no revisa lo que sigue: una línea quitada desplaza todas las siguientes. `PREGUNTA ABIERTA:` ¿se aprueba, o se intenta seguir después de la ruptura?
33. **Puntos de control.** `SUPUESTO:` cuenta la hoja de toda prueba del trabajador que está en el paquete, listada o de un `baseDate`, canónica y con una hoja del mismo trabajador, aunque el paso 4 la rechace por otra causa. Una hoja fuera de los tramos no se compara. `PREGUNTA ABIERTA:` ¿una prueba que el paso 4 rechaza debe dejar de contar?
34. **Nombres de las rupturas del paso 3.** `SUPUESTO:` `MissingEntries`, `ExtraEntries`, `MissingBase`, `BaseNotLeaf`, `LeafMismatch` y `CutoffMismatch`, además de los de `ChainBreak`. Un problema del archivo de la cadena (falta, repetido, ilegible, demasiado grande o `MalformedLines`) es la ruptura en su primer `seq`. `PREGUNTA ABIERTA:` ¿se aprueban?
35. **El corte solo se compara si un tramo llega a él.** `SUPUESTO:` una cadena del corte sin cadena en `ledger` no se recorre. En un tramo que termina antes del corte, las entradas después de su último punto de control no se comprueban: solo las protege la firma del manifiesto (pasos 1 y 2). El escritor honesto produce ese caso: un periodo que termina en un día aún no anclado, con el corte después (`UnprovenDays`, y `LEEME.txt` lo dice). Hoy no cambia el veredicto, que es 3 mientras falte el paso 6. Un caso de `verify-v1` lo fija: B con el tramo 3 a 6, la hoja de su `seq` 5 probada, el corte en el `seq` 7 (que el paquete no trae) y el `seq` 6 cambiado y firmado de nuevo da 3, sin `chainBreak`. La decisión regenera ese caso. `PREGUNTA ABIERTA:` antes de que 31c-2 permita el 0, ¿cómo se informa ese tramo sin comprobar? Opciones: (a) el reporte lo nombra (trabajador y `seq` desde…hasta) sin cambiar el veredicto; (b) da 3 (Incompleto), aunque el paquete honesto de un periodo reciente nunca daría 0; (c) se exige que cada tramo termine en un punto de control, una revisión de ADR-IMP-010 §10 y del escritor.
36. **Los pasos 3 a 5 leen lo que trae el paquete.** `SUPUESTO:` coincida o no con el manifiesto, para que el reporte nombre el trabajador y el `seq` aunque el archivo cambiado no se firme de nuevo (TST-041). Sus archivos se leen completos hasta 256 MiB, una sola vez y sin guardarlos para otro paso. `PREGUNTA ABIERTA:` ¿se aprueba, o un archivo que no coincide no se recorre?
37. **`anchors: null`.** `SUPUESTO:` sin rango y sin archivos en `anclajes/`, el paso 5 queda `NoAnchors` y la salida es 3, nunca 0: nada liga las cadenas a un anclaje. Con `anchors: null`, una prueba es `MissingAnchor` (1). `PREGUNTA ABIERTA:` ¿un paquete exportado antes de su primer anclaje debe poder dar 0?
38. **El anclaje de una prueba está en el rango, y `UnexpectedFile`.** `SUPUESTO:` una prueba de un día fuera de `anchors` es `MissingAnchor` aunque el archivo exista. Un archivo listado en `anclajes/` fuera del rango, o en `ledger/` o `pruebas/` sin la ruta de una cadena o de un día y un trabajador, es `UnexpectedFile` en su paso. En `ledger/` no tapa la ruptura de una cadena en `chainBreak` (revisión). `PREGUNTA ABIERTA:` ¿se aprueba?
39. **`anchorStart`.** `SUPUESTO:` va en el nivel superior del reporte, `{"date","prevAnchorSha256"}` del primer documento del rango, o `null` si no hay rango o ese documento no es un anclaje. El paso 5 lo acepta sin comprobarlo (`SUPUESTO` 6). `PREGUNTA ABIERTA:` ¿la CLI debe decirlo en su texto aunque el paso 5 pase?
40. **Una prueba por día.** `SUPUESTO:` el paso 4 revisa las pruebas que el manifiesto lista y las de cada `baseDate`, y no exige una por cada día anclado con entradas del trabajador. Una línea cambiada en un día sin prueba se ve en el siguiente punto de control, con un `fromSeq…seq` más largo. `PREGUNTA ABIERTA:` ¿se exige una prueba por día con entradas?

### Para 31b y después

- **Códigos de salida de la CLI .NET.** `tests/Jornada.Verifier.Cli.Tests` debe probar lo mismo que el comando de Python:
  - un `--jwks` que no existe da 2;
  - un paquete que no existe da 2;
  - un archivo que no es un ZIP da 1;
  - una entrada ilegible dentro del ZIP sigue siendo un hallazgo del reporte.
- **`anchorStart` en el texto.** La CLI debe decir que el primer enlace se aceptó sin red (`SUPUESTO` 6 y 39), con su día y su hash.
- **Paquetes del escritor real (31b-2).** Los casos de `cases.json` deben incluir los de las cadenas: tramos, días sin prueba y dos razones sociales. Hoy solo `EvidencePackageTests` corre el motor sobre el escritor real.
- **31c-1 y 31c-2.** Con referencias por entrada en `datos/`, una ruptura en una entrada con referencia da `fromSeq = seq` (§3). Cuando 31c-2 implemente el paso 6:
  - regenera `verify-v1` para que los casos íntegros den 0;
  - cambia su código de salida esperado en `VerifyVectors.cs` (los que quedan en 3 son los de `NoKeys`, `NoAnchors` y `UnsupportedVersion`);
  - cambia la prueba que hoy exige que ningún caso sea `Intact`.
- **Antes de permitir el 0 (31c-2): el tramo sin comprobar.** Resolver la pregunta del `SUPUESTO` 35. Un paquete no debe dar 0 en silencio con entradas que ningún punto de control cubre.

## 9. Parte 31b-1: la CLI

Amplía [ADR-IMP-012](../adr/ADR-IMP-012-reporte-de-verificacion.md) con el punto 14 (cómo se lee un ZIP o una carpeta) y ajusta sus puntos 1, 10, 12 y 13. No cambia ningún formato congelado ni la forma del reporte. No agrega paquetes NuGet ni de Python. Los paquetes dorados del escritor real y las pruebas de integración de TST-045 y TST-041 son de 31b-2 (§2).

### Qué se construyó

- **La CLI** `src/Tools/Jornada.Verifier.Cli` (*dotnet tool* `jornada-verify`, `PackAsTool`, sin publicar). Solo referencia `Jornada.Verifier`; lo exige una regla nueva de `RealSolutionTests` (las referencias del proyecto, de `project.assets.json` y del ensamblado).
  - `Program.cs` es el único archivo que toca la consola (`Console` está prohibido en `src/`; la excepción está en la lista cerrada de `BannedSymbolsEnforcementTests`). `VerifyCommand.Run(argumentos, salida, error)` escribe bytes en dos *streams*: UTF-8 sin BOM y LF en todo sistema.
  - `CommandLine.Parse`, un *parser* propio (`SUPUESTO` 8 y 49). `--version` y `--ayuda` dan 0; un error de uso da 2, con el motivo y el uso en stderr.
  - `--online` da 3 con "aún no está disponible" y no lee el paquete, hasta 31h (`SUPUESTO` 45).
  - El JWKS embebido es `jwks.json` (`{"keys":[]}` hasta producción), un recurso del ensamblado: sin `--jwks`, el paso 2 queda `NoKeys` y la salida es 3. Un `--jwks` que no existe, no se puede leer o no es un JWKS válido da 2.
  - El paquete es una carpeta (`PackageSource.FromDirectory`) o un archivo (`PackageSource.FromZip`). Uno que no existe o no se puede abrir, o una carpeta que no se puede listar, da 2. Un archivo que no es un ZIP que se pueda leer da 1, sin reporte (`SUPUESTO` 47). Una entrada que no se puede leer **dentro** del paquete sigue siendo `UnreadableEntry` en el reporte.
  - `--json` escribe los bytes canónicos del reporte y un fin de línea: los de `verify --json` de Python, salvo `tool` (`jornada-verify/1.0.0`, `SUPUESTO` 50).
  - Sin `--json`, `ReportText` escribe el texto en es-MX: el folio, el código de verificación, el SHA-256 del manifiesto y el `kid`; una línea por paso ("aprobado", "NO COINCIDE (n hallazgos)" o "no evaluado" con su razón); hasta 20 hallazgos por paso, con el trabajador, el `seq` y el tramo `fromSeq…seq` de una cadena rota; `anchorStart`; la primera ruptura, y la de una cadena si es otra; y el resultado con su código. Cada código, razón y paso tiene su texto. Una ruta del paquete no puede escribir caracteres de control en la terminal (`SUPUESTO` 46).
  - **`anchorStart` siempre se dice.** Mientras el dueño no decida la `PREGUNTA ABIERTA` del `SUPUESTO` 39, el texto dice el día y el `prevAnchorSha256` que se aceptaron sin comprobar, aunque el paso 5 pase, y que solo `--online` los compara con el testigo público.

  Así se ve el paquete íntegro de `verify-v1` con su JWKS:

  ```text
  jornada-verify 1.0.0 · verificación sin red · llaves: las de --jwks
  Folio: 0193f300-0000-7000-8000-000000000045
  Código de verificación: K9M4-XP3D-V7Q2
  SHA-256 de manifest.json: 5c1502f498f80793de7c1758c249038002e8a6cae43ac42585b04907c7cdaf93
  Llave de la firma (kid): export-signing-v1

  Paso 1 · Archivos contra manifest.json: aprobado
  Paso 2 · Firma de manifest.jws: aprobado
  Paso 3 · Cadenas de registros (ledger/): aprobado
  Paso 4 · Pruebas de inclusión (pruebas/): aprobado
  Paso 5 · Cadena de anclajes (anclajes/): aprobado
  Paso 6 · Datos contra las entradas (datos/): no evaluado: esta versión de la herramienta aún no evalúa este paso

  Inicio de la cadena de anclajes: sin red se aceptó, sin poder comprobarlo, el enlace del anclaje del 2027-01-14 con el del día
  anterior (prevAnchorSha256 c327a0870848d2967926044586fbd13c455c8053e965afe01ca43d5d0d17b987). Nada en el paquete prueba ese anclaje anterior;
  solo la verificación en línea (--online) lo compara con el testigo público.

  Resultado: INCOMPLETO (código 3): no hay rupturas, pero algo no se pudo evaluar.
  ```
- **La lectura del ZIP** (`src/Tools/Jornada.Verifier/PackageZip.cs`; ADR-IMP-012, punto 14). Ni `ZipArchive` ni `zipfile`: en .NET 10 (*runtime* 10.0.15), probado con ZIP hechos byte a byte, `ZipArchive`:
  - no revisa el CRC-32;
  - abre una entrada cifrada (`IsEncrypted`) y da sus bytes cifrados;
  - no compara el nombre del encabezado local con el del directorio central e ignora los bits 5 y 6;
  - decodifica en UTF-8 (con U+FFFD) un nombre sin la marca UTF-8;
  - acepta Deflate64 (método 9) y lanza con los métodos 12, 14 y 99;
  - lista las rutas repetidas, y su API no expone las marcas, el método ni los campos extra.

  `zipfile` (Python 3.13) decodifica en cp437 un nombre sin la marca, exige UTF-8 con ella, usa el campo 0x7075, compara el nombre local, lanza con los bits 5 y 6 y con una entrada cifrada, revisa el CRC al final y acepta bzip2 y LZMA. Por eso las dos implementaciones leen la estructura por su cuenta, con las mismas reglas, y solo usan el *inflate* de su biblioteca base (`DeflateStream` y `zlib`) y un CRC-32 propio (`Crc32`) o `zlib.crc32` (`SUPUESTO` 41 a 43):
  - **del archivo** (si se rompe, no es un ZIP: 1, sin reporte): el registro final termina exactamente al final del archivo; un solo disco; Zip64 con su localizador y su registro, sin marcadores huérfanos; el directorio central llega exactamente al registro final, con los registros que anuncia; cada campo extra se llena exactamente, y el de Zip64 aparece a lo más una vez; el nombre con la marca es UTF-8 estricto y, sin ella, cp437. Las entradas cuyo nombre termina en `/` son directorios y no se listan;
  - **de una entrada** (si se rompe, `UnreadableEntry` al abrirla o leerla): sin cifrado ni bits 5 y 6; Stored o Deflate, el mismo método en el encabezado local, y Stored con el mismo tamaño comprimido y sin comprimir; sin el campo 0x7075; el encabezado local con su firma y exactamente los bytes del nombre; los datos antes del directorio central; y nunca más bytes que su tamaño sin comprimir.
  - **El final de una entrada se revisa en la lectura después de su último byte:** que no haya más datos y que el CRC-32 coincida. Así el error llega cuando ya se dieron todos los bytes, con cualquier tamaño de lectura, y C# y Python dan el mismo hallazgo. En el paso 1, una entrada más larga que lo listado da `SizeMismatch` aunque su final esté dañado, porque ese paso deja de leer en sus `bytes` más uno; el paso que la lee completa (3 a 5) da `UnreadableEntry` (la corrección de #360, abajo). Los bytes comprimidos que sobran después del bloque final se ignoran.
  - **Una bomba de descompresión** solo se infla lo que se lee: el verificador nunca pide más que el límite de memoria o los `bytes` del manifiesto, más uno.
  - Python (`zip_source`) aplica cada regla igual y `verify` la usa. `zipfile` queda solo para escribir ZIP en `check-vectors`.
- **La carpeta** (`PackageFolder.cs`), como `directory_source` de Python: todos los archivos, también los ocultos, recorriendo las subcarpetas a mano y en orden ordinal de unidades UTF-16; un enlace simbólico (a un archivo, a una carpeta o roto) es una entrada que no se puede abrir y nunca se sigue; una carpeta que no se puede listar lanza, y la CLI da 2 (`SUPUESTO` 44). Python ahora también lanza en ese caso (`os.walk` con `onerror`).
- **`PackageSource.FromZip(stream)` y `PackageSource.FromDirectory(ruta)`** son públicas en la biblioteca (`SUPUESTO` 48). La biblioteca sigue sin red.
- **El comando `verify` de Python** acepta `--json` (que no cambia nada: siempre escribe el reporte) y `--`, y lee el ZIP con `zip_source`. Las mismas salidas que la CLI: 2 de uso, de un JWKS o de una ruta que no se puede leer; 1 sin reporte de un archivo que no es un ZIP.
- **Corrección de la revisión de #360 (MINOR, comentario sobre `ReadWhole`).** El archivo de una cadena, una prueba o un anclaje se lee completo para los pasos 3 a 5, más allá de sus `bytes` más uno. Si el *stream* fallaba después de esa ventana (por ejemplo, una entrada de ZIP más larga que lo listado y dañada al final), el paso 1 daba `UnreadableEntry`, y el mismo archivo en `datos/` daba `SizeMismatch`. Ahora, si la falla llega después de esa ventana, el paso 1 da su comparación (`SizeMismatch`) como en cualquier carpeta, y el paso que lo lee completo da `UnreadableEntry` (o `TooLarge`), como dice ADR-IMP-012 (puntos 6 y 12). Una falla dentro de la ventana sigue siendo `UnreadableEntry` en los dos pasos. Igual en Python (`_read_whole`). No es un caso de `verify-v1`: el formato del vector solo expresa una entrada que no se puede abrir (`unreadable`), no un *stream* que falla después de ciertos bytes. Lo fijan una prueba de especificación en C# y una autoverificación de Python (abajo).
- **Repositorio:** `Jornada.slnx`, `.github/CODEOWNERS` (las dos rutas, del dueño), los *lockfiles* de la CLI y de sus pruebas, y el de `Jornada.ArchitectureTests`, que ahora la referencia. El comentario de `Jornada.Verifier.csproj` y el del paso del verificador Python de `ci-backend.yml` dicen cómo se lee el ZIP. Las líneas de CI no cambian: `dotnet test --solution` ya corre el proyecto nuevo, y `check-vectors vectors/verify-v1` corre las reglas del ZIP de Python.

### Pruebas

- **`tests/Jornada.Verifier.Cli.Tests`** (nuevo; 45 pruebas, 174 casos). Corren la CLI en proceso sobre los vectores de `verify-v1`:
  - `CommandLineTests` (8): cada forma de los argumentos, `--version`, `--ayuda`, `--online` y `--servidor`, y el uso en es-MX;
  - `VerifyCommandTests` (9): el reporte de un ZIP y de una carpeta íntegros es el de los vectores con el `tool` de la CLI (3); el JWKS embebido está vacío (`NoKeys`, 3); una ruptura da 1; un JWKS que no existe, no se puede leer o no es válido, un paquete que no existe o no se puede abrir dan 2; un archivo que no es un ZIP y el ZIP cortado a la mitad dan 1 sin reporte;
  - `ReportTextTests` (10): el texto de cada caso de los vectores termina en su código; cada código, razón y paso tiene su texto; la cadena rota nombra al trabajador, el `seq` y el tramo (TST-041 en su parte de texto); el tope de 20 hallazgos; `anchorStart`; y el escape de los nombres;
  - `ZipRuleTests` (7): los 41 casos de las reglas del ZIP sobre archivos hechos byte a byte (`ZipBuilder`), con los mismos nombres y en el mismo orden que en Python; una entrada con otro CRC y una cifrada son `UnreadableEntry` dentro del reporte; el error del final llega después del último byte con lecturas de 1, 7, todo y 64 KiB; una bomba de 128 MiB se infla solo lo que se lee, también si el manifiesto la lista; y cada caso de los vectores leído desde un ZIP de `System.IO.Compression` da su reporte;
  - `FolderSourceTests` (5): el orden, los archivos ocultos, los enlaces simbólicos (y uno listado da `UnreadableEntry` y 1), una carpeta que no se puede listar (2) y una que no existe;
  - `PythonParityTests` (6, TST-045 parte C): la CLI con `--json` y `python3 -I jornada_ledger_ref.py verify --json` dan el mismo reporte salvo `tool`, el mismo código y el mismo stderr vacío o no, sobre 11 casos de los vectores, la carpeta con un enlace simbólico, entradas ilegibles (también en Zip64), cada uno de los 41 casos de las reglas del ZIP y un final dañado; y el lector de C# da, sobre los bytes que arma Python, lo que Python espera. Sin `python3`, se saltan en local y fallan en CI.

  Dos pruebas (una carpeta y un paquete que no se pueden leer) se saltan si corren como `root`, que todo lo puede leer; como otro usuario pasan.
- **`Jornada.Verifier.Tests`** (de 102 a 103): `PackageVerifierSpecificationTests` agrega la corrección de #360. Un *stream* de `ledger/` que falla después de sus `bytes` más uno da `SizeMismatch` en el paso 1 y `UnreadableEntry` en el `seq` 1 en el paso 3; uno que falla dentro da `UnreadableEntry` en los dos; `datos/marcajes.csv` más largo y con la misma falla da `SizeMismatch`.
- **`Jornada.ArchitectureTests`** (de 224 a 225): la CLI solo llega a `Jornada.Verifier`.
- **Python** (`check-vectors vectors/verify-v1`): los 95 reportes desde memoria, desde un ZIP leído con `zip_source` y el íntegro desde una carpeta, como antes; además, los 41 casos de las reglas del ZIP y una bomba de 64 MiB; 14 formas del comando `verify` (`--json`, una carpeta, `--`, un manifiesto con otro CRC que da su hallazgo y 1, dos paquetes, una opción desconocida y sin argumentos, además de las de antes); y la corrección de #360 (`_check_late_failure`, que falla con la lógica anterior).
- **Sin cambios:** los otros cinco `check-vectors`; `EvidencePackageTests` (18, Testcontainers), que corre `PackageVerifierV1` sobre el escritor real, sigue en verde con la corrección de #360; y la prueba de `BannedSymbolsEnforcementTests`, que compila cada proyecto, acepta la única excepción nueva de `Console`.

### `SUPUESTO:` y `PREGUNTA ABIERTA` de esta parte

Se suman a los de §4, §7 y §8. Cada uno es una `PREGUNTA ABIERTA` de ADR-IMP-012 (de la 18 a la 27):

41. **Un lector de ZIP propio, igual en C# y Python.** `SUPUESTO:` `ZipArchive` y `zipfile` deciden distinto el CRC, una entrada cifrada, el nombre local, los métodos y los nombres sin la marca UTF-8; con ellos, C# y Python darían reportes distintos de un mismo ZIP raro, y .NET daría los bytes cifrados de una entrada como si fueran los del archivo. Cada implementación aplica las reglas del punto 14 con su biblioteca base. `PREGUNTA ABIERTA:` ¿se aprueba mantener dos lectores, o basta `ZipArchive` en la CLI y que el reporte de un ZIP raro difiera?
42. **Nombres.** `SUPUESTO:` con la marca UTF-8 (bit 11), UTF-8 estricto: si no lo es, el archivo no es un ZIP (1, sin reporte). Sin la marca, cp437, como `zipfile`. El escritor solo escribe nombres ASCII o con la marca, así que un nombre no ASCII sin la marca nunca coincide con el manifiesto: es `ExtraFile`, y el archivo listado, `MissingFile`. El campo 0x7075 hace ilegible la entrada. `PREGUNTA ABIERTA:` ¿un nombre no ASCII sin la marca debe ser `UnreadableEntry`, como proponía §7?
43. **Entradas que no se pueden leer.** `SUPUESTO:` cifrada, con los bits 5 o 6, con otro método que Stored o Deflate (también Deflate64), con el campo 0x7075, con un encabezado local que no coincide, con datos dañados o más cortos, o con otro CRC-32 da `UnreadableEntry` en esa entrada (1). El CRC se revisa en la lectura después del último byte; los bytes comprimidos que sobran se ignoran y un Deflate sin bloque final se acepta si el tamaño y el CRC coinciden. Queda una diferencia: dentro de un Deflate dañado, el punto exacto donde `DeflateStream` y `zlib` ven el daño puede variar; las dos dan 1. `PREGUNTA ABIERTA:` ¿se aprueba?
44. **Carpeta.** `SUPUESTO:` todos los archivos, también los ocultos; un enlace simbólico nunca se sigue y es una entrada que no se puede leer; la carpeta raíz sí puede ser un enlace; un archivo especial (FIFO, *socket*) se abre como archivo, y un FIFO sin escritor detiene la lectura; una carpeta que no se puede listar da 2. `PREGUNTA ABIERTA:` ¿un archivo especial debe ser `UnreadableEntry` sin abrirse?
45. **`--online`.** `SUPUESTO:` hasta 31h da 3 sin leer el paquete. `--servidor` solo va con `--online` y es una dirección `https` absoluta sin usuario. `PREGUNTA ABIERTA:` ¿debe verificar sin red y dar 3, o ser un error de uso (2)?
46. **Texto.** `SUPUESTO:` UTF-8 sin BOM y LF en todo sistema, también en Windows. En una ruta o un código de verificación del paquete, la barra invertida y los caracteres de control, de formato, separadores, sustitutos, de uso privado o sin asignar se escriben como `\u{XXXX}`. Se listan los primeros 20 hallazgos de cada paso; `--json` los da todos. `PREGUNTA ABIERTA:` ¿se aprueba? ¿En Windows debe escribir CRLF?
47. **Un archivo que no es un ZIP.** `SUPUESTO:` da 1 sin reporte, también con `--json` (stdout vacío y el motivo en stderr): no hay paquete que nombrar. Es una falla del archivo completo; la de una entrada es un hallazgo. `PREGUNTA ABIERTA:` ¿debe haber un reporte con un hallazgo del archivo? Cambiaría `jornada-verify-report/v1`.
48. **`FromZip` y `FromDirectory` en la biblioteca.** `SUPUESTO:` son públicas, para que la CLI solo dé formato y para que 31b-2 y la Api lean igual; la biblioteca sigue sin red, y solo lee disco si se le da una carpeta. `PREGUNTA ABIERTA:` ¿se aprueba, o la lectura debe vivir solo en la CLI?
49. **Opciones.** `SUPUESTO:` cada opción va una vez; `--version` y `--ayuda` van solas; `--` termina las opciones, para un paquete cuyo nombre empieza con `-`. `PREGUNTA ABIERTA:` ¿se aprueba?
50. **`tool` de la CLI.** `SUPUESTO:` `jornada-verify/{versión}` con la versión del ensamblado (hoy 1.0.0), como la biblioteca escribe `Jornada.Verifier/1.0.0`. `PREGUNTA ABIERTA:` ¿la versión debe ser la de la publicación (31i)?

### Para 31b-2 y después

- **Paquetes dorados del escritor real (31b-2).** El generador de `tests/Jornada.IntegrationTests` y las pruebas de integración de TST-045 (la CLI y Python como procesos) y de TST-041 (§2). La CLI ya da los mismos bytes que Python sobre los vectores y sobre las reglas del ZIP; falta hacerlo sobre ZIP del job real y con procesos.
- **Los ZIP del escritor.** `PackageZipWriter` (Reporting) escribe nombres ASCII, Deflate con descriptor de datos (bit 3), sin cifrar y con Zip64 solo donde hace falta: debe cumplir las reglas del punto 14. Se comprobó a mano, sin dejar la prueba para no tocar Reporting en esta parte: `FromZip` lee los ZIP de dos pruebas de `PackageZipWriterTests`, uno con más de 65 534 entradas (Zip64), con las mismas rutas y bytes que `ZipArchive`. 31b-2 lo fija sobre sus paquetes dorados.
- **31h.** `--online` deja de dar 3 fijo: baja el JWKS, consulta el registro y compara `anchorStart` con el testigo público. `CommandLine` ya lee `--servidor`.
- **31i.** El *dotnet tool* y los binarios de un solo archivo usan este proyecto; la versión de `tool` se decide con la `PREGUNTA ABIERTA` 27 de ADR-IMP-012.

## 10. Parte 31b-2: paquetes dorados y pruebas de integración

Fija sobre ZIP del escritor real lo que §7 a §9 fijaron sobre un paquete armado para los vectores, y corre la CLI y el verificador Python como procesos sobre el ZIP que guarda el job (TST-045) y sobre treinta días anclados que el DBA altera (TST-041). Ajusta los puntos 10, 13 y 14 de [ADR-IMP-012](../adr/ADR-IMP-012-reporte-de-verificacion.md) (una tubería da 2; las pruebas nuevas). No cambia ningún formato congelado, la forma del reporte, Reporting ni el escritor. No agrega paquetes NuGet ni de Python.

### Qué se construyó

- **El mundo dorado** (`tests/Jornada.IntegrationTests/EvidencePackageTests.Golden.cs`). SQL Server y Azurite con Testcontainers, ids fijos (`0199e000-…`), un reloj fijo (el `IClock` de NodaTime de `AnchorWorld`, que leen el ledger, el anclaje y el escritor, en lugar del `FakeTimeProvider` que decía §2) y la firma determinista de la llave de prueba v1 (`DeterministicEcdsa.cs`, enlazado como fuente desde `Jornada.Verifier.Tests`, RFC 6979). Las entradas del ledger son de verdad (`IIntegrityLedger`, con su cadena y `AnchorDailyRootsJob`); los datos de `datos/` salen de los dobles de cada razón social (`ExportSources`), como en el resto de `EvidencePackageTests`. Un tenant, del 2027-03-01 (D0) al D8:
  - **Comercial del Norte** (Monterrey): Ana con entradas en D0, D1, D3, D4, D6, D7 y D8 (13), y Beto en D4, D5 y D6 (5);
  - **Servicios del Centro** (Ciudad de México): Dora en D3 y D4 (4), y Elsa en D4: su entrada `seq` 1 todavía bajo Comercial del Norte y la 2 bajo Servicios del Centro, que la contrata ese día;
  - el anclaje corre el D6 a las 00:10 (D0 a D5); el corte es el D8 a las 18:00, así que D6 y D7 no tienen anclaje;
  - una corrección rechazada de Ana del D3, con eventos que referencian sus `seq` 1 y 6, como la arman las pruebas de 30e.
- **Tres paquetes dorados** en `tests/Jornada.Verifier.Tests/vectors/verify-v1/packages/`, escritos por `EvidencePackageWriter` (Reporting) con su plantilla, `LEEME.txt`, `correcciones.csv`, pruebas, anclajes, manifiesto y firma:

  | Paquete | Razón social y periodo | Qué fija | Entradas | Bytes |
  |---|---|---|---|---|
  | `tramos.zip` | Comercial del Norte, D3 a D4 | Ana en dos tramos: el del génesis (`seq` 1 a 2, por la corrección) y el que empieza en la hoja del D1 (`seq` 5 a 8); Beto desde su génesis | 22 | 15 036 |
  | `sin-prueba.zip` | Comercial del Norte, D5 a D6 | Días sin anclaje: el tramo de Ana (`seq` 7 a 12) termina después de su última prueba y antes del corte (`seq` 13, fuera); el de Beto (`seq` 1 a 5) llega al corte | 17 | 11 971 |
  | `segunda-razon-social.zip` | Servicios del Centro, D3 a D4 | Dos razones sociales en los anclajes; la hoja del D4 de Elsa es su `seq` 2, bajo la segunda | 17 | 11 747 |

  Los ZIP son los del escritor tal cual (Deflate con descriptor de datos, nombres ASCII): cumplen el punto 14 de ADR-IMP-012 y `PackageSource.FromZip` los lee, lo que §9 había comprobado a mano.
- **Cómo se regeneran** (`SUPUESTO` 55). `JORNADA_WRITE_VECTORS=1` con `TST_045_the_golden_packages_of_verify_v1_are_what_the_real_writer_writes_and_the_reader_of_ZIP_reads_them` (Docker) escribe los ZIP; después, la misma variable con `Jornada.Verifier.Tests` (sin SQL) regenera `packages.json`. Una corrida normal escribe los paquetes en memoria y compara sus **entradas** (rutas y bytes, leídas con `FromZip`) con las de los ZIP guardados, no los bytes del ZIP, que dependen de zlib. La misma prueba exige que el motor apruebe los pasos 1 a 5 (3, sin ruptura), que la verificación propia de `EvidencePackageTests` también lo haga, y los tramos, los cortes, los rangos de anclaje y la razón social de cada paquete.
- **Casos sobre los paquetes dorados** (`vectors/verify-v1/packages.json`, de `PackageCaseVectors.cs`; `SUPUESTO` 56). §2 los llamaba "los casos de `cases.json`"; el archivo de los vectores es `verify.json`, y estos casos van aparte porque sus paquetes son ZIP, no entradas en base64. Cada paquete lleva su SHA-256. Cada caso quita, agrega o reemplaza entradas de un paquete, y después cambia el bit menor de un byte (`flip`: ruta y posición); un cambio "listado y firmado" actualiza `manifest.json` y vuelve a firmar con la llave v1. 21 casos, con su código de salida y los bytes de su reporte:
  - los tres íntegros (3), un byte de `datos/marcajes.csv` en cada uno (1, `Sha256Mismatch` en esa ruta) y `tramos` sin llaves (3);
  - `tramos`: el `seq` 6 de Ana una hora antes, firmado (`LeafMismatch` en la hoja del D3, `seq` 6, `fromSeq` 5) y sin firmar (primero su archivo, y la cadena también); el `seq` 1 del tramo del génesis (`LeafMismatch` 2, `fromSeq` 1); la prueba del día base del segundo tramo quitada (`BaseProofNotListed` y `MissingBase`); el anclaje del D2, un día sin entradas, con un byte de `generatedAt` cambiado (`PrevAnchorMismatch` en el siguiente); `correcciones.csv` que falta y un archivo de más;
  - `sin-prueba`: el `seq` 10 de Ana (D6, después de su última prueba y antes del corte) cambiado da 3 sin ruptura, lo que hoy dice el `SUPUESTO` 35; su `seq` 8, la hoja del D4, da `LeafMismatch`; el `seq` 5 de Beto, que llega al corte, da `CutoffMismatch`;
  - `segunda-razon-social`: la prueba del D4 de Elsa reemplazada por la de Dora (`WrongEmployee`) o con la otra razón social (`WrongEmployer`), su `seq` 1 bajo la primera razón social (`LeafMismatch` en la hoja del D4) y el anclaje del D4 quitado (`AnchorNotListed`, y `MissingAnchor` en las pruebas de ese día).

  Como en `VerifyVectors.cs`, `firstBreak` y `chainBreak` de cada caso están escritos a mano y el generador los comprueba antes de guardar el reporte.
- **C# y Python dan los mismos bytes.** `PackageCaseGoldenVectorTests` (C#) y `_check_package_cases` de `check-vectors vectors/verify-v1` (Python) leen cada ZIP con su propio lector, aplican el caso y comparan el reporte byte a byte y el código; un caso sin cambios también se verifica desde el ZIP. Los dos exigen que el JWKS publicado sea el de `verify.json`, que cada ZIP sea el de su SHA-256, al menos 20 casos y un caso por paquete. La CLI (`PythonParityTests`) da con `--json` el reporte de cada paquete íntegro, y el mismo que `verify --json` de Python.
- **La CLI y Python como procesos** (`tests/Jornada.IntegrationTests/Support/VerifierProcesses.cs`; `SUPUESTO` 57). `Jornada.IntegrationTests` referencia el proyecto de la CLI: su `Jornada.Verifier.Cli.dll`, `.runtimeconfig.json` y `.deps.json` se copian a la salida de las pruebas, y el mismo `dotnet` que corre las pruebas la corre (`dotnet Jornada.Verifier.Cli.dll …`). No hace falta empaquetar ni instalar la herramienta. Python corre con `python3 -I jornada_ledger_ref.py verify`; sin `python3` la prueba se salta en local y falla en CI (`CI=true`). Cada proceso tiene dos minutos. `SameReport` exige el mismo código, stderr vacío y el mismo JSON con `tool` reemplazado.
- **TST-045 (integración)** (`EvidencePackageTests.Processes.cs`). El job de la cola `exports` genera y guarda el ZIP; las llaves que publica la plataforma se escriben en un archivo para `--jwks`. El paquete íntegro da el mismo reporte en los dos, código 3, sin ruptura y con el folio del job. Con un byte cambiado en `datos/marcajes.csv` (y el ZIP armado de nuevo), los dos dan 1 y `firstBreak` es `Sha256Mismatch` en `datos/marcajes.csv`; el texto en es-MX de la CLI nombra el archivo. **El código del paquete íntegro es una línea** (`IntactToday = VerifyReportV1.IncompleteExitCode`): 31c-2 la cambia a `IntactExitCode`.
- **TST-041 (integración)**, en la misma clase (`SUPUESTO` 53 y 54):
  - treinta días anclados: Ana entra a las 14:00 y sale a las 23:00 UTC del D0 al D29 (`seq` 1 a 60), y una corrida de `AnchorDailyRootsJob` los ancla todos (30);
  - antes del cambio, el job guarda el paquete del D1 al D28;
  - el DBA, con una conexión que desactiva el *trigger* de solo-agregar, cambia `occurredAt` en los bytes canónicos de la entrada `seq` 31 (la entrada del D15) una hora antes, sin tocar el hash guardado, y la misma hora en el marcaje del doble de TimeTracking;
  - la exportación honesta se niega: el job falla con `ExportEvidenceIntegrity`, no guarda archivos y registra un solo `Critical` con el `seq` 31 y sin datos personales (30d-2);
  - un generador comprometido (el mismo escritor, pero la evidencia lee el ledger tal como está, sin recalcular un hash, y firma con una llave de prueba `export-signing-v9`) arma el paquete; con el JWKS del atacante, la CLI y Python dan el mismo reporte, código 1, y `chainBreak` (también `firstBreak`) es `LeafMismatch` de Ana en el `seq` 32 (la hoja del D15) con `fromSeq` 31: el trabajador y el tramo. Con las llaves de la plataforma, ese paquete ni siquiera pasa la firma: la CLI y Python dan el mismo reporte, 1, con `firstBreak` `UnknownKid` en `manifest.jws` (paso 2) y la misma `chainBreak` (revisión de #362, §11);
  - el paquete de antes del cambio sigue dando 3 sin ruptura en los dos (0 desde 31c-2, con la misma línea), con sus anclajes del D0 al D29.

  **Costo:** dos entradas por día y una sola corrida de anclaje mantienen la prueba en unos 3 s dentro de la clase (unos 12 s sola, con el arranque). Treinta días es lo que pide TST-041; con más trabajadores o más entradas por día no se prueba nada más.
- **Una tubería no es un paquete** (corrección 4 de abajo; `SUPUESTO` 51). `VerifyCommand.OpenFile` abre el archivo en un hilo propio, espera hasta 10 s y solo usa un *stream* en el que se pueda hacer `Seek`.
- **Repositorio:** el *lockfile* de `Jornada.IntegrationTests` (la referencia al proyecto de la CLI); `Jornada.Verifier.Tests.csproj` y `Jornada.Verifier.Cli.Tests.csproj` copian `packages.json` y los ZIP a su salida; el comentario del paso del verificador Python de `ci-backend.yml` nombra los casos sobre los paquetes dorados. Las líneas de CI no cambian: `dotnet test --solution` corre las pruebas nuevas y `check-vectors vectors/verify-v1` corre `_check_package_cases`.

### Pruebas

- **`Jornada.IntegrationTests`** (`EvidencePackageTests`, de 18 a 21, Testcontainers): los paquetes dorados, TST-045 con procesos y TST-041. La clase completa corre en unos 42 s con el arranque de los contenedores; dentro de ella, las tres nuevas toman 2.1, 1.5 y 3.1 s.
- **`Jornada.Verifier.Tests`** (de 103 a 106): `PackageCaseGoldenVectorTests` exige que `packages.json` sea exactamente lo que genera `PackageCaseVectors` (y lo regenera con `JORNADA_WRITE_VECTORS=1`); que cada ZIP sea el de su SHA-256, pese menos de 32 KiB, esté firmado con la llave v1 y lo haya escrito `Jornada.Worker`; y que cada caso dé su reporte byte a byte y su código (los íntegros, 3).
- **`tests/Jornada.Verifier.Cli.Tests`** (de 45 pruebas y 174 casos a 49 y 180): la tubería con escritor y sin él, y un dispositivo en el que se puede hacer `Seek` (`/dev/null`: 1, no es un ZIP), en `VerifyCommandTests`; y la CLI contra los paquetes dorados y contra Python en `PythonParityTests`.
- **`Jornada.ArchitectureTests`** (225): la regla de la CLI, más estricta (corrección 2).
- **Python** (`check-vectors vectors/verify-v1`): los 21 casos de `packages.json` y, en el comando `verify`, un FIFO (2); desde la revisión de #362 (§11), también `/dev/null` (1, sin reporte) y un *stream* sin `Seek` (2).

### Correcciones de la revisión de #361

Las cuatro son MINOR:

1. **El estado de la nota** decía que 31a-2 estaba en revisión. Ahora dice que 31a-2 (#360) y 31b-1 (#361) están en `main`, y que 31b-2 está en revisión (§10).
2. **La regla de la CLI en `RealSolutionTests`** solo miraba las referencias del ensamblado que empiezan con `Jornada.`. Ahora también exige que **todas** sean `Jornada.Verifier` o de la biblioteca base de .NET (`System`, `System.*`, `netstandard`), que el *lockfile* de la CLI solo tenga el proyecto `Jornada.Verifier` y el analizador que `Directory.Build.props` da a todo proyecto, y que ese sea el único paquete de `Directory.Build.props`.
3. **`FolderSourceTests`** escribía U+E000 como un carácter invisible dentro de la cadena; ahora es el escape `"z.txt"`.
4. **Una tubería como paquete** (`mkfifo`, `<(…)`, `/dev/stdin` desde una tubería) colgaba la CLI (un FIFO sin escritor) o terminaba en una `ArgumentException` sin controlar (con escritor: `FromZip` exige un *stream* en el que se pueda hacer `Seek`). Ahora da 2 con "el paquete debe ser un archivo, no una tubería", sin reporte y sin excepciones: .NET no distingue un FIFO de un archivo antes de abrirlo y abrirlo espera a un escritor, así que se abre en un hilo propio con un plazo de 10 s; lo que se abre tarde se cierra en cuanto se abre. Lo que abre a tiempo y no permite `Seek` también da 2: un ZIP se lee desde su final. Python no abre un FIFO ni un *socket* (`os.stat`) y revisa `seekable()`. Las pruebas, cada caso solo donde la plataforma tiene lo que usa:
   - en C# (`VerifyCommandTests`), un FIFO sin escritor (2 al plazo, y lo que se abre tarde se cierra), un FIFO con escritor (2: no permite `Seek`) y `/dev/null` (1, no es un ZIP);
   - en Python (`check-vectors vectors/verify-v1`), un FIFO (2, sin abrirlo), `/dev/null` (1, sin reporte) y un *stream* sin `Seek` que el comando recibe en lugar del archivo (2, cerrado y sin reporte). Como Python no abre un FIFO, no tiene el caso con escritor: el *stream* sin `Seek` es lo que ese caso daría. `/dev/null` y el *stream* llegaron con la revisión de #362 (§11).

   Cambia los puntos 10 y 14 de ADR-IMP-012.

### `SUPUESTO:` y `PREGUNTA ABIERTA` de esta parte

Se suman a los de §4 y §7 a §9. El 51, el 56 y el 57 son también las `PREGUNTA ABIERTA` 28 a 30 de ADR-IMP-012; los demás son de cómo se prueba y quedan aquí.

51. **Una tubería da 2.** `SUPUESTO:` un paquete que no es un archivo en el que se pueda hacer `Seek` es un error de uso, como una ruta que no se puede abrir: el lector del punto 14 empieza por el final del ZIP, y leer una tubería exigiría copiarla completa. La CLI espera 10 s a que se abra; un FIFO sin escritor da 2 al plazo ("No se abrió a tiempo"), y Python da 2 sin abrirlo. Un dispositivo en el que se puede hacer `Seek` (`/dev/null`) se lee como archivo. Un FIFO **dentro de una carpeta** sigue como dice el `SUPUESTO` 44: se abre y, sin escritor, detiene la lectura. `PREGUNTA ABIERTA:` ¿se aprueba 2, o la CLI debe copiar una tubería a memoria (hasta un límite) para aceptar `jornada-verify <(…)`? ¿Son correctos los 10 s?
52. **El cuerpo de las entradas doradas.** `SUPUESTO:` el mundo dorado escribe `PunchRecorded` con los campos que leen las pruebas (tipo, canal, `occurredAt`, `receivedAt`, `offline` y las dos zonas), no con todos los de `PunchLedger.PunchRecordedBody`: ningún paso del verificador lee el cuerpo y el ledger lo guarda tal como llega. Las entradas son de verdad en todo lo demás (su cadena, su hash, sus pruebas y sus anclajes). `PREGUNTA ABIERTA:` ¿deben salir de `RecordPunch` de TimeTracking, a costa de montar ese módulo en el generador, antes de que 31c-2 compare `datos/` con las entradas?
53. **Lo que cambia el DBA en TST-041.** `SUPUESTO:` el DBA cambia los bytes canónicos de `integ.LedgerEntry` con el *trigger* de solo-agregar desactivado, sin tocar el hash guardado, y el marcaje en el doble de TimeTracking: la base de estas pruebas no tiene `time.Punch`, y `datos/` sale de los dobles en toda la clase. Un DBA que también recalculara los hashes y los `prevHash` siguientes daría la misma ruptura: la hoja del D15 es la del anclaje, que está en WORM. Esa variante no se prueba. `PREGUNTA ABIERTA:` ¿debe TST-041 correr también contra `time.Punch` y con la variante que recalcula la cadena, cuando haya un mundo de integración con TimeTracking y Reporting juntos?
54. **El generador comprometido.** `SUPUESTO:` es el escritor real con dos cambios: la evidencia lee el ledger tal como está, sin recalcular un hash, y firma con una llave de prueba (`export-signing-v9`) que publica un JWKS del atacante. Así pasan los pasos 1 y 2, y la ruptura es del paso 3. No cubre a un generador que además reescriba pruebas y anclajes: sin red, el primer enlace de la cadena de anclajes se acepta sin comprobarlo (`SUPUESTO` 39), y solo `--online` (31h) lo compara con el testigo público. `PREGUNTA ABIERTA:` ¿basta este modelo para TST-041, o la prueba debe esperar a 31h y cubrir también ese generador?
55. **La regeneración de los paquetes dorados.** `SUPUESTO:` se regeneran en dos pasos (los ZIP con Docker y `packages.json` sin SQL), y la corrida normal compara entradas. Cualquier cambio del escritor que cambie un byte de una entrada (la plantilla, `LEEME.txt`, un CSV o la versión de `generator`, que es la del ensamblado, hoy `Jornada.Worker/1.0.0`) hace fallar la prueba hasta regenerar los dos y revisar el diff de `packages.json`. Una compilación con otra versión de ensamblado también la haría fallar; CI no la cambia. `PREGUNTA ABIERTA:` ¿se aprueba que los dorados fallen con cada cambio del escritor, o la comparación debe ignorar `generator`?
56. **Qué casos van sobre los paquetes dorados.** `SUPUESTO:` 21 casos, no los 95 de `verify.json`: los códigos de forma (un manifiesto, un JWS, una prueba o un anclaje fuera de su forma, los límites y una entrada que no se puede leer) ya se fijan sobre el paquete sintético. Sobre los dorados van el paquete íntegro, `marcajes.csv` (TST-045), sin llaves y lo que solo tiene sentido con lo que escribe el escritor real: tramos desde una hoja base y desde el génesis, la cola de un tramo antes del corte, el corte, días sin entradas o sin anclaje y dos razones sociales. `PREGUNTA ABIERTA:` ¿se aprueba este subconjunto, o deben repetirse sobre los dorados todos los casos de `verify.json` que apliquen?
57. **La CLI como proceso.** `SUPUESTO:` en la integración, la CLI es el ensamblado compilado que corre `dotnet`, no el *dotnet tool* empaquetado ni un binario de un solo archivo: la prueba es de su comportamiento, y empaquetar y publicar son de 31i. `PREGUNTA ABIERTA:` ¿debe la integración correr también el *dotnet tool* instalado desde un `.nupkg` local, sin publicarlo?

### Para 31c-1 y después

- **31c-1** (§11). Los paquetes dorados no cambiaron: su plantilla no nombra las columnas de referencia, que solo van si la plantilla las pide (`SUPUESTO` 58). 31c-2 las agrega a la plantilla de los dorados y los regenera con `packages.json` (dos pasos, `SUPUESTO` 55); los casos revisan que los reportes solo cambien en lo esperado.
- **31c-2.** Cuando el paso 6 permita el 0:
  - `IntactToday` de `EvidencePackageTests.Processes.cs` pasa a `VerifyReportV1.IntactExitCode` (una línea), para TST-045 y para el paquete de antes del cambio de TST-041;
  - `PackageCaseVectors` regenera los íntegros con 0, y cambia la prueba que hoy exige 3;
  - TST-041 puede exigir además lo que el paso 6 diga del marcaje del D15 en `datos/` (si el DBA solo cambiara `time.Punch`, sin tocar el ledger, el paso 6 es el que lo ve).
- **31h.** Un caso de TST-041 con un generador que reescribe pruebas y anclajes, si la `PREGUNTA ABIERTA` del `SUPUESTO` 54 lo pide.
- **31j.** Al confirmar TST-041 y TST-045 y actualizar la trazabilidad (§2), sus pruebas de integración son las de `EvidencePackageTests` con el rasgo `TST`: los paquetes dorados, TST-045 con procesos y TST-041. El repositorio no tiene un registro de TST como `implemented-rf.txt`; hoy la trazabilidad es el rasgo y esta nota.

## 11. Parte 31c-1: referencias `entryHash` en `datos/`

Agrega a `datos/` la referencia de cada fila a la cadena del trabajador que pide 04 REP-028: `punch.entryHash` en los marcajes y `workday.entryHashes` en las jornadas, cuando la plantilla los nombra. Cada referencia es el hash que la entrada **guarda**, leído en la misma lectura `SNAPSHOT` del paquete, y el paquete lleva en `ledger/` el día UTC completo de cada entrada referenciada, también fuera del periodo, como 30e con `correcciones.csv`. Trae además las tres correcciones MINOR de la revisión de #362. No cambia la forma de `jornada-export-template/v1`, el manifiesto, el reporte, la CLI ni los paquetes dorados. No agrega migraciones ni paquetes NuGet o de Python.

### Qué se construyó

- **Vocabulario** (`ExportVocabulary`, Platform.Contracts):
  - dos tipos nuevos: `EntryHash` (32 bytes en hexadecimal en minúsculas, como `*_entry_hash` de `correcciones.csv`) y `EntryHashes` (varios, en `seq` ascendente y sin repetir, unidos como las banderas);
  - dos campos, cada uno el último de su conjunto: `punch.entryHash` (marcajes) y `workday.entryHashes` (jornadas). No son sensibles, solo aceptan el formato por omisión y ningún otro conjunto los tiene.

  El encargo pedía detenerse si cambiaba la forma de la plantilla o del vocabulario. No cambia: una plantilla sigue siendo archivos con columnas (campo, encabezado y formato), y una plantilla guardada sigue siendo válida. Como dice la nota de BLK-F1-029, el vocabulario solo crece, así que `jornada-export-template/v1` no cambia de nombre (`SUPUESTO` 58).
- **`IIntegrityLedger.GetEntryHashesAsync(employee, seqs)`** (Integrity):
  - da el `EntryHash` **guardado** de cada `seq`, nunca recalculado de los bytes canónicos (`SUPUESTO` 61);
  - lee en el tenant de la solicitud (RLS y el filtro de EF) y no bloquea nada; dentro de la transacción `SNAPSHOT` del paquete es del momento del corte;
  - un `seq` que la cadena no tiene no está en la respuesta, como en `GetFingerprintsAsync`: decide quien llama;
  - lee a lo más `MaxEntryHashes` (1000) a la vez (`ArgumentException` si son más). Un `seq` repetido cuenta una vez.
- **El generador** (`AuthorityExportGenerator`, Reporting):
  - lee los hashes solo para un archivo cuya plantilla tiene la columna;
  - un marcaje referencia la entrada que lo registró (`PunchForExport.LedgerSeq`), y una jornada las de todos los marcajes que el cálculo puso en ella, también los invalidados (`WorkdayForExport.PunchIds`), en `seq` ascendente y sin repetir (`SUPUESTO` 59);
  - para las referencias de una jornada lee sus marcajes, como ya hacía para `workday.startLocal` y `workday.endLocal`;
  - lee por páginas de `MaxEntryHashes` y guarda cada `seq` que escribió en `GeneratedAuthorityExport.References`, por trabajador y en orden;
  - una entrada que la cadena no tiene es una `EvidenceIntegrityException` con el trabajador y el `seq` (SEC-006), nunca una celda vacía (`SUPUESTO` 62);
  - un marcaje de una jornada que no está en la lectura de los marcajes es una `InvalidOperationException` (`SUPUESTO` 63).
- **Las celdas** (`ExportCellFormatter`, `AuthorityExportRows`):
  - un hash va en hexadecimal en minúsculas (`Convert.ToHexStringLower`), y uno que no mide 32 bytes es una `InvalidOperationException`;
  - una lista va unida con `|` (`EntryHashSeparator`, el mismo carácter que `FlagSeparator`; `SUPUESTO` 60), en el orden en que llegó, y vacía si no tiene ninguno;
  - una fila a la que el generador no le dio sus referencias falla en lugar de escribir la columna vacía;
  - el escritor de CSV no protege estas celdas (el hexadecimal no puede empezar una fórmula) y entrecomilla una lista cuando el separador del archivo es `|`.
- **El escritor del paquete** (`EvidencePackageWriter`). Las referencias de `datos/` se suman a las de las correcciones en `ChainEvidenceRequest.ReferencedSeqs` y pasan las mismas revisiones: a lo más el corte, y cada una dentro de un tramo (`SUPUESTO` 64). Así `ledger/` lleva el día UTC completo de cada una, y la lectura del ledger (`IIntegrityEvidence.ReadLedgerAsync`, que compara el hash guardado de cada entrada con el de sus bytes) falla si alguno no coincide: el ZIP queda sin su registro final. El escritor solo guarda los `seq`; los hashes recalculados de `ledger/` siguen siendo solo para `correcciones.csv`, que se escribe después.
- **Lo que no cambia** (RF-AUT-006 CA1 y `SUPUESTO` 12): JORNADA-PROPIA v1 no tiene las columnas, "STPS-prueba" escribe las mismas columnas y los paquetes dorados de 31b-2 son los mismos bytes por entrada (`TST_045_the_golden_packages…` pasa sin regenerar).

### Pruebas

- **`Jornada.Modules.Reporting.Tests`** (466, 9 nuevas):
  - el generador escribe el hash guardado de cada marcaje y de los marcajes de cada jornada, y da `References`;
  - sin la columna no lee ningún hash ni referencia nada;
  - una jornada referencia todos sus marcajes, también los invalidados, en `seq` ascendente y una vez cada uno;
  - una entrada que la cadena no tiene es una `EvidenceIntegrityException` sin datos personales en el mensaje;
  - un marcaje de una jornada fuera de la lectura falla;
  - las celdas (hexadecimal, orden, `|`, vacía, longitud o tipo equivocados) y el CSV con separador `|`;
  - una fila sin sus referencias falla.
- **`Jornada.Modules.Platform.Tests`** (396, 4 nuevas): los dos campos son los últimos de su conjunto y ningún otro conjunto los tiene; el *parser* los acepta como cualquier columna con el formato por omisión y rechaza otro formato o el campo en otro conjunto; JORNADA-PROPIA v1 no los tiene.
- **`Jornada.IntegrationTests`**, con Testcontainers:
  - `LedgerTests` (12, una nueva, SEC-006). `GetEntryHashesAsync` da por `seq` el hash del recibo de cada `AppendAsync`, sin los `seq` que la cadena no tiene (0 y 7) ni repetidos. Da vacío para una solicitud vacía y para un trabajador sin cadena. Otro tenant, con el mismo id de trabajador, solo ve su propia entrada. Más de 1000 es `ArgumentException`. Después de que el DBA cambia los bytes canónicos del `seq` 2 sin tocar su hash, sigue dando el hash guardado, que ya no es el que dan los bytes.
  - `EvidencePackageTests` (de 21 a 24, `EvidencePackageTests.References.cs`). El mundo: Ana con una pausa de su jornada del D4 capturada sin conexión y sincronizada el D8 (`seq` 10), y Beto con la salida de su jornada del D4 sincronizada el D6 (`seq` 3).
    - Con la plantilla de las referencias, cada hash de `marcajes.csv` y `jornadas.csv` es el guardado y el que el verificador recalcula de `ledger/`. Ana lleva dos tramos (`seq` 3 a 8 desde la hoja del D0, y el `seq` 10 desde la hoja del D6) y Beto uno (`seq` 2 a 3, desde la hoja del D0). Los cortes son esas entradas, el paquete lleva las pruebas del D6 y del D8, y los anclajes van del D0 al D8.
    - Sin la plantilla, el mismo mundo no lleva ninguna entrada fuera del periodo y no tiene las columnas.
    - El DBA cambia los bytes del `seq` 10 sin tocar su hash. La exportación honesta se niega (`EvidenceIntegrityException` de Ana en el `seq` 10, sin ZIP válido). El paquete de un escritor sin comprobaciones nombra en `datos/` el hash guardado, y el paso 3 rompe en ese `seq`: `LeafMismatch`, con `fromSeq` 10 y `seq` 10, porque es la hoja del D8 (`SUPUESTO` 61).
  - `StructureEndpointsTests` (143, RF-AUT-006 CA1), `ExportGenerationTests` (17), `AuditChainTests` (9) y `PunchPipelineTests` (7): sin cambios.
- **`Jornada.Verifier.Tests`** (106), **`Jornada.Verifier.Cli.Tests`** (180, 2 omitidas por la plataforma: corren como `root`) y **`Jornada.ArchitectureTests`** (225): sin pruebas nuevas; `packages.json` cambia solo el nombre de un caso (corrección 2).

### Correcciones de la revisión de #362

Las tres son MINOR; no hubo BLOCKER ni MAJOR.

1. **TST-041 con las llaves de la plataforma** (`EvidencePackageTests.Processes.cs`) solo revisaba el código de la CLI. Ahora la CLI y Python dan el mismo reporte (`SameReport`), código 1, con el `kid` del atacante, `firstBreak` `{"code":"UnknownKid","path":"manifest.jws","step":2}` y la misma `chainBreak` que con el JWKS del atacante.
2. **El nombre de un caso de `packages.json`** decía que el `seq` 5 de Beto se movía una hora después. El cambio de bit (`XOR 0x01` en la hora) lleva las 15:00 a las 14:00: es una hora **antes**. Se revisaron los demás: el `seq` 1 de Ana (14:00 → 15:00) y el de Elsa (16:00 → 17:00) van después, y los `seq` 6, 8 y 10 de Ana (23:00 → 22:00) van antes. El comentario de `Hour()` en `PackageCaseVectors.cs` dice ahora cada dirección. Se regeneró `packages.json`: solo cambia ese nombre, y los ZIP no cambian.
3. **El comando `verify` de Python** (`check-vectors vectors/verify-v1`) ahora también prueba:
   - `/dev/null`: 1, sin reporte (solo donde existe);
   - un *stream* que se abre y no permite `Seek`: 2, sin reporte, con un mensaje en stderr y el *stream* cerrado. Corre igual en toda plataforma porque `_verify_command` recibe el `opener` que usa en lugar de `open`.

   Quitar la revisión de `seekable()` hace fallar el caso nuevo. La frase de la corrección 4 de §10 dice ahora exactamente qué prueba cada lenguaje.

### `SUPUESTO:` y `PREGUNTA ABIERTA` de esta parte

Se suman a los de §4 y §7 a §10. El 60 y el 65 son también las `PREGUNTA ABIERTA` 31 y 32 de ADR-IMP-012, porque fijan lo que leerá el paso 6. Los demás son del generador y quedan aquí.

58. **Las columnas van solo si la plantilla las nombra** (sigue el 12). `SUPUESTO:` `punch.entryHash` y `workday.entryHashes` son campos como los demás, al final de su conjunto. JORNADA-PROPIA v1, "STPS-prueba" (RF-AUT-006 CA1) y los paquetes dorados no cambian. Agregar campos no cambia la forma de `jornada-export-template/v1`, así que el esquema no cambia de nombre. `PREGUNTA ABIERTA:` ¿se publica una versión 2 de JORNADA-PROPIA con las dos columnas, o van siempre, como lista REP-028 (la 12)?
59. **Qué entradas referencia cada fila.** `SUPUESTO:` un marcaje, la entrada `PunchRecorded` que lo registró (también la del marcaje que agrega una corrección). Una jornada, las de todos sus marcajes, también los invalidados, en `seq` ascendente y sin repetir. Cuando el valor de una fila es el vigente después de una corrección, la referencia sigue siendo la entrada que registró el marcaje; las entradas de la corrección están en `correcciones.csv`. `PREGUNTA ABIERTA:` ¿una jornada debe referenciar solo sus marcajes vigentes, o también las entradas de las correcciones que la cambiaron?
60. **El separador de la lista.** `SUPUESTO:` `|`, el de las banderas: un hash en hexadecimal no lo contiene, así que partir la celda es inequívoco, y una jornada sin marcajes deja la celda vacía. Un CSV cuyo separador es `|` entrecomilla la celda (RFC 4180), así que 31c-2 primero lee la celda y después la parte. `PREGUNTA ABIERTA:` ¿se aprueba `|`, o se prefiere `;` o un espacio?
61. **El hash guardado, no el recalculado** (el caso del DBA). `SUPUESTO:` los archivos de la plantilla se escriben antes que `ledger/`, así que el generador escribe el hash que guarda la entrada. La lectura del ledger lo compara después con el de sus bytes y niega el paquete si no coinciden (`ExportEvidenceIntegrity`, sin reintento). Un paquete escrito sin esa comprobación rompe en el paso 3, y desde 31c-2 también en el paso 6. `PREGUNTA ABIERTA:` ¿deben escribirse los archivos de la plantilla después de `ledger/`, como `correcciones.csv`, para escribir el hash recalculado? Cambiaría el orden de las entradas del ZIP y los paquetes dorados.
62. **Una entrada que falta.** `SUPUESTO:` una fila cuya entrada no está en la cadena es un incidente de integridad (`EvidenceIntegrityException` con el trabajador y el `seq`; el job falla con `ExportEvidenceIntegrity`, sin reintento y con un solo `Critical` sin datos personales, 30d-2), nunca una celda vacía. Un marcaje sin `seq` no llega al generador: la lectura de TimeTracking lo rechaza, porque un marcaje canónico siempre tiene su `seq`. `PREGUNTA ABIERTA:` ¿se niega el paquete completo, o se escribe la fila sin referencia y el paquete lo declara?
63. **Un marcaje de una jornada fuera de la lectura.** `SUPUESTO:` las referencias de una jornada salen de los marcajes que lee el generador (el periodo con 2 días de margen). Si un marcaje de la jornada no está en esa lectura, Attendance y TimeTracking no coinciden, y la generación falla con una `InvalidOperationException`, como un error inesperado y no como un incidente de integridad. No escribe la lista sin ese marcaje. `PREGUNTA ABIERTA:` ¿debe ampliarse la lectura hasta encontrarlo?
64. **Qué lleva el paquete por una referencia.** `SUPUESTO:` cada `seq` referenciado entra en `ReferencedSeqs`, y el paquete lleva el día UTC completo de su entrada con sus pruebas, también fuera del periodo, como 30e. Una marca sincronizada días después puede traer otras entradas del trabajador de ese día (PRV-035: en `ledger/` van los cuerpos de esas entradas). `PREGUNTA ABIERTA:` ¿se acepta para la minimización, o se debe recortar ese día a la entrada referenciada, con un tramo que empiece en ella y una prueba que no sea de la hoja?
65. **Solo el hash en la celda.** `SUPUESTO:` la celda lleva solo el hash, como pide REP-028, sin el `seq` (que `correcciones.csv` sí lleva en `*_seq`). En 31c-2, una referencia que coincide con un hash recalculado se vuelve un punto de control en su `seq`. Una que no coincide con ninguno da `UnknownEntryHash` con archivo, fila y columna, pero sin `seq`, así que la ruptura de la cadena sigue cayendo en el siguiente punto de control (en la prueba del DBA, la hoja del D8 es la misma entrada). `PREGUNTA ABIERTA:` ¿agregar `punch.ledgerSeq` y `workday.ledgerSeqs` al vocabulario para que 31c-2 ponga la ruptura en el `seq` exacto de una referencia que no coincide?

### Para 31c-2

- La plantilla de los paquetes dorados agrega `punch.entryHash` y `workday.entryHashes`. Se regeneran los ZIP y `packages.json` en dos pasos (`SUPUESTO` 55), y los casos que cambian un byte de `datos/marcajes.csv` revisan que los reportes solo cambien en lo esperado.
- El lector de `plantilla/{id}.json` busca las columnas por su campo (`punch.entryHash`, `workday.entryHashes`), no por su encabezado, que la plantilla elige. Lee la celda con RFC 4180 y la parte con `|` (`SUPUESTO` 60). Una celda vacía de `workday.entryHashes` es una jornada sin marcajes, no una ruptura.
- El mundo de `EvidencePackageTests.References.cs` ya tiene un paquete con referencias fuera del periodo y su caso del DBA: el paso 6 puede exigir allí `UnknownEntryHash` en la fila del folio `J-00010-00000`.
- `IntactToday` y los íntegros de `PackageCaseVectors` pasan a 0 como dice §10.

## 12. Parte 31d: registro de verificación pública

Agrega `plat.PublicVerificationRecord` (06 ENT-PublicVerificationRecord), el registro público del que leerá `/verify` en 31e. Cuando una exportación se completa, Reporting escribe en el outbox, en la misma transacción, el comando `RegisterPublicVerificationV1`, como dice la nota de 07 §5.2. Platform lo aplica de forma idempotente por `Code`. Las consultas por código, por folio y por hash del manifiesto quedan en `Platform.Contracts` para 31e; esta parte no agrega endpoints. Trae además la corrección MINOR de la revisión de #363. No agrega paquetes NuGet ni de Python, y no cambia el manifiesto, el paquete, la CLI ni los paquetes dorados.

### Qué se construyó

- **Contratos** (`Platform.Contracts`, espacio de nombres `PublicVerification`):
  - `RegisterPublicVerificationV1(Code, ExportJobId, Kind, ManifestSha256, EmployerLegalName, RecordCount, GeneratedAt)`. El tenant va en el sobre del outbox, como en todo comando. No vive en `IntegrationEvents` porque lleva un texto y bytes, que la regla R7 no admite ahí; es un comando como `OpenApprovalV1` (`SUPUESTO` 75).
  - `PublicVerificationKind`: los cuatro valores de 06. Solo se usa `AuthorityExport` (`SUPUESTO` 70).
  - `PublicVerifications`: la forma de un código (`IsCode`, la misma expresión que `VerificationCodes` de Reporting y `ManifestV1` del verificador) y `EmployerLegalName(legalName, rfc)`, que da la razón social solo con un RFC de 12 caracteres (persona moral) y nulo con cualquier otro (`SUPUESTO` 67).
  - `IPublicVerificationRecords` con `FindByCodeAsync`, `FindByFolioAsync` y `FindByManifestAsync`, que dan un `PublicVerificationEntry` sin el tenant: código, folio, tipo, hash del manifiesto, razón social o nulo, filas, `GeneratedAt`, `ExpiresAt`, `RevokedAt` e `IsInForceAt(now)`.
- **La tabla** (`PlatformDbContext`, migración *expand* `20261212051015_AddPublicVerificationRecord`):
  - las columnas y los tipos de 06: `Code` varchar(16) con intercalación binaria como llave (`PK_PublicVerificationRecord`), `TenantId`, `ExportJobId`, `Kind` varchar(24), `ManifestSha256` binary(32), `EmployerLegalName` nvarchar(254) nulo, `RecordCount` int, y `GeneratedAtUtc`, `ExpiresAtUtc` y `RevokedAtUtc` en datetime2(3);
  - `UQ_PublicVerificationRecord_ManifestSha256` (único) e `IX_PublicVerificationRecord_ExportJobId` (no único, como dice el alcance; `SUPUESTO` 73);
  - las restricciones `CK_PublicVerificationRecord_Code` (la forma impresa, con `DATALENGTH` porque `LIKE` ignora los blancos finales), `_Kind`, `_EmployerLegalName` (no vacío), `_RecordCount` (≥ 0) y `_Validity` (`ExpiresAtUtc` después de `GeneratedAtUtc`).
- **Exención de RLS:** la tabla tiene `TenantId`, está en `plat` y ya estaba en la lista de 06 §4.2 que lee el *gate* (`RlsCoverageReader.ListedExemptTables`), así que no se tocó el *gate*. Solo sus permisos la limitan (`db/security/060_platform.sql`):
  - `jornada_app_role`: `SELECT`, para la lectura de `/verify` en 31e; el Worker lo hereda para la idempotencia;
  - `jornada_worker_role`: además `INSERT`, para el consumidor;
  - nadie tiene `UPDATE` ni `DELETE`, y los demás roles no tienen nada (`SUPUESTO` 74).
- **Reporting:**
  - `EvidencePackageWriter` calcula, con el patrón del manifiesto, el nombre que el registro puede mostrar (`WrittenEvidencePackage.EmployerLegalName`). El manifiesto sigue declarando la razón social y el RFC del patrón, sea cual sea: es el paquete para la autoridad.
  - `CompleteExportGenerationCommand` suma `GeneratedAt` (el `generatedAt` del manifiesto) y `EmployerLegalName`, que `GenerateExportJob` toma del paquete escrito.
  - `CompleteExportGenerationHandler` agrega `RegisterPublicVerificationV1` al outbox después de `ExportCompletedV1`, en la misma transacción. Si la transacción se revierte, el búfer del outbox se descarta y no se registra nada. `RecordCount` es el `RowCount` del `ExportJob`: las filas de `datos/`, `correcciones.csv` incluido.
- **Platform** (`RegisterPublicVerificationConsumer`, registrado en `AddPlatformWorker`; `PublicVerificationRecords`, registrado en `AddPlatformModule`):
  - un comando que el registro no puede guardar (código fuera de forma, folio vacío, tipo desconocido, hash que no mide 32 bytes, nombre vacío o de más de 254 caracteres, filas negativas) se descarta con un aviso (`Warning`);
  - un código sin registro, cuyo hash y folio tampoco tienen uno, se agrega con su tenant, la hora al milisegundo, sin vencimiento y sin revocación;
  - el mismo código con los mismos datos no agrega nada: es la idempotencia;
  - el mismo código con otros datos, o un hash o un folio que ya tienen otro código, es un conflicto. El registro que ya está no cambia, no se agrega nada y el comando se descarta con un `Critical`, sin reintento (`SUPUESTO` 66);
  - los registros de log llevan solo la razón, como enumeración (`OutOfForm`, `CodeTaken`, `ManifestTaken`, `FolioTaken`); nunca el código, el folio, el hash ni el nombre;
  - las consultas no necesitan un tenant. Un texto que no es un código y un hash que no mide 32 bytes dan nulo sin leer. Un folio da nulo si no tiene exactamente un registro.

### Pruebas

- **`Jornada.Modules.Platform.Tests`** (420, 24 nuevas en `PublicVerificationsTests`): la forma del código (minúsculas, las letras I, L, O y U, sin guiones, con un salto de línea o un blanco); la razón social solo de una persona moral (RFC de 13, de 11 o nulo, nombre en blanco o de 255 caracteres dan nulo); la fila que guarda el consumidor (tenant, hora al milisegundo, sin vencimiento ni revocación); cada comando fuera de forma; y `IsInForceAt` con revocación y vencimiento.
- **`Jornada.Modules.Reporting.Tests`** (467, una nueva): la paginación de las referencias (corrección de #363, abajo).
- **`Jornada.IntegrationTests`**, con Testcontainers:
  - `PublicVerificationRecordTests` (6, nueva):
    - el mismo comando dos veces por el outbox, entregado por `OutboxDispatcher`, deja un registro con sus datos y el tenant del sobre; una entrega repetida fuera del *inbox* tampoco agrega nada, y no hay avisos;
    - los conflictos (el mismo código con otras filas, sin nombre, con otro milisegundo, con otro hash o de otro tenant; otro código con el mismo hash; otro código con el mismo folio) dejan el primer registro igual y escriben un `Critical` con su razón y sin datos;
    - tres comandos fuera de forma no agregan nada y dan tres avisos;
    - las consultas, con el *login* del Api y sin tenant, encuentran el registro por código, por folio y por hash, en cualquier tenant y sin el tenant en la respuesta; un código inexistente, en minúsculas o con inyección, un folio inexistente y un hash inexistente, de 31 bytes o vacío dan nulo;
    - la exención de RLS (SEC-002): la tabla tiene `TenantId` y ningún predicado, la lista de 06 §4.2 la incluye, y `FindUnlistedExemptAsync` y `FindUncoveredAsync` quedan vacías. Los permisos: el Api lee y no escribe (229); el Worker lee e inserta, pero no actualiza ni borra (229); Identity, la retención y el lector de reportes no leen ni insertan (229);
    - la llave (2627), el índice único del hash (2601) y cada restricción.
  - `ExportGenerationTests` (de 17 a 18):
    - la exportación completa deja un solo `RegisterPublicVerificationV1` en su tenant, con el código, el folio, el hash del manifiesto, 6 filas, el instante del corte y la razón social, sin el RFC; volver a correr el job no agrega otro;
    - una generación que otra retomó no registra nada; una completación cuya respuesta se pierde registra una vez si confirmó y nada si no;
    - una prueba nueva: una completación que SQL Server rechaza (un archivo fuera de `CK_ExportFile_BlobPath`) se revierte sin `RegisterPublicVerificationV1` ni `ExportCompletedV1`, y la misma generación con su archivo en forma registra su propio código una vez.
  - `EvidencePackageTests` (de 24 a 25):
    - la primera prueba revisa que el paquete de la persona moral da su razón social al registro;
    - una prueba nueva corre el job real con Platform. El comando del outbox llega al consumidor como lo entrega el Worker, y el registro queda con el código y el folio que imprime el paquete, el hash de su `manifest.json`, 9 filas (las de `datos/` que declara el manifiesto) y el instante del corte. Las tres consultas lo encuentran. Con el mismo patrón como persona física, la siguiente exportación registra el nombre nulo, el comando no lleva su nombre ni su RFC, y el manifiesto los sigue declarando.
  - `LedgerTests` (12): corrección de #363, abajo.
  - Sin cambios: `RlsCoverageTests` (9), `MigrationsModelTests` (13) y `DatabasePermissionsTests` (2).
- **`Jornada.Api.Tests`**, `WorkerIntegrationEventsTests` (5): el Worker consume el comando nuevo, así que no hace falta declararlo sin consumidor.
- **`Jornada.ArchitectureTests`** (225): sin pruebas nuevas. El consumidor registra solo enumeraciones en sus logs, y el comando no está en `IntegrationEvents`.

### Correcciones de la revisión de #363

Una MINOR (hilo 4896943991); no hubo BLOCKER ni MAJOR.

1. **El límite de `GetEntryHashesAsync` contaba los repetidos.** `IntegrityLedger` comparaba `seqs.Count` con `MaxEntryHashes` antes de quitar los repetidos, aunque el contrato dice que un `seq` repetido cuenta una vez. Ahora quita los repetidos primero y compara los distintos; la revisión de nulo, la respuesta vacía y el mensaje no cambian.
   - `LedgerTests`: 1000 `seq` distintos, cada uno dos veces (2000 elementos), se aceptan y dan el hash de cada recibo. 1001 distintos, cada uno dos veces, siguen dando `ArgumentException`.
   - `AuthorityExportGeneratorTests`: una prueba nueva ejercita la paginación de `EntryHashesAsync` con 2505 referencias de Ana. El doble del ledger recibe tres lecturas de 1000, 1000 y 505 `seq` distintos, en orden ascendente, y cada fila de `marcajes.csv` lleva el hash de su `seq`, también en la segunda y la tercera página.

### `SUPUESTO:` y `PREGUNTA ABIERTA` de esta parte

Se suman a los de §4 y §7 a §11; el 13, el 14 y el 22 de §4 siguen vigentes.

66. **Un conflicto en el registro.** `SUPUESTO:` el registro nunca cambia. El mismo código con otros datos (otro tenant, otro hash, otras filas, otro nombre u otro instante), o un hash o un folio que ya tienen otro código, deja el registro que ya está. El comando se descarta con un `Critical` sin datos, sin reintento, porque no se arregla solo. El documento del comando no verifica por su código, y eso se investiga como incidente. Con 60 bits al azar, que dos paquetes saquen el mismo código es prácticamente imposible; un conflicto indica más bien un defecto o una manipulación. `PREGUNTA ABIERTA:` ¿debe Reporting consultar el registro antes de firmar el manifiesto y sacar otro código si ya existe, o basta el `Critical`?
67. **Persona física por la longitud del RFC.** `SUPUESTO:` Reporting decide el nombre público con el RFC del patrón del paquete: 12 caracteres es persona moral y se muestra su razón social; 13 es persona física y se guarda nulo. Cualquier otra longitud también da nulo, por precaución. `CK_Employer_Rfc` liga la longitud con `PersonType`, y `EmployerProfile` no trae `PersonType`. El nombre de una persona física y el RFC nunca viajan en el comando ni llegan a la tabla. 06 dice que se muestra "Patrón registrado"; aquí ni siquiera se guarda. `PREGUNTA ABIERTA:` ¿se agrega `PersonType` a `EmployerProfile` para no depender de la longitud del RFC?
68. **Vencimiento y retención** (sigue el 13). `SUPUESTO:` `ExpiresAtUtc` queda nulo: el registro dura lo que el `ExportJob`, no los 7 días de su archivo, y un paquete cuyos archivos ya vencieron sigue verificando. Nadie tiene `DELETE`. La baja del registro llega con la retención del `ExportJob` y con la purga del tenant, cada una con su permiso. `PREGUNTA ABIERTA:` ¿qué retención tiene un `ExportJob` completado y quién borra su registro?
69. **Revocación** (sigue el 22). `SUPUESTO:` nada revoca hoy una exportación completada. La cancelación solo aplica a una exportación en cola, que no tiene registro, y `Expired` es el fin de la vida de los archivos, no una revocación. Así que `RevokedAtUtc` nunca se llena y nadie tiene `UPDATE`; no se construyó un flujo nuevo. `PREGUNTA ABIERTA:` la 7 de ADR-IMP-011: ¿quién revoca un paquete y con qué permiso de columna?
70. **El tipo.** `SUPUESTO:` el `Kind` `Authority` de `ExportJob` es `AuthorityExport`, el único que se registra. `EmployeeCertificate`, `VacationStatement` y `PayrollExport` están definidos y sin uso. Otro tipo que llegara a completarse sería una falla de despliegue (`InvalidOperationException`), nunca un paquete sin registro; hoy no puede pasar, porque `GenerateExportJob` rechaza los demás tipos. `PREGUNTA ABIERTA:` ¿`Payroll` corresponde a `PayrollExport`, y la constancia de RF-MAR-014 a `EmployeeCertificate`, cuando lleguen sus bloques?
71. **La fecha del registro.** `SUPUESTO:` `GeneratedAtUtc` es el `generatedAt` del manifiesto (el instante del corte, al milisegundo), no `CompletedAtUtc`, para que `/verify` diga la misma fecha que el documento. `PREGUNTA ABIERTA:` ¿"generado el" de RF-AUT-004 es el corte o la completación? (La 17 decide el formato.)
72. **La forma del código.** `SUPUESTO:` el registro guarda el código como lo imprime el documento (14 caracteres, mayúsculas y guiones), aunque la columna admite 16. La restricción y `IsCode` rechazan cualquier otra forma. Normalizar lo que escribe una persona (minúsculas, los alias de Crockford, espacios) le toca a 31e. `PREGUNTA ABIERTA:` ¿se acepta, o la columna debe admitir otra forma para tipos futuros?
73. **Un registro por folio.** `SUPUESTO:` el índice de `ExportJobId` no es único, como dice el alcance, pero el consumidor rechaza un segundo código del mismo folio, y `FindByFolioAsync` da nulo si no hay exactamente uno. El diagrama de 06 (`ExportJob ||..o| PublicVerificationRecord`) dice cero o uno. `PREGUNTA ABIERTA:` ¿se hace único el índice en una migración *expand* posterior?
74. **Permisos.** `SUPUESTO:` el Api lee (31e) y el Worker inserta. Nadie actualiza ni borra, y el rol de reportes (`jornada_reader_role`) no lee la tabla. `PREGUNTA ABIERTA:` ¿se agrega la fila a la tabla de principales de 05 §4.4?
75. **El nombre y el lugar del comando.** `SUPUESTO:` 07 §5.2 lo llama `RegisterPublicVerification`. Aquí es `RegisterPublicVerificationV1`, versionado como `OpenApprovalV1` y `AddRiskSignalV1`, en `Platform.Contracts.PublicVerification`. El tenant va en el sobre y no en el cuerpo, como en todo mensaje del outbox. `PREGUNTA ABIERTA:` ¿se aprueba el nombre?

### Para 31e

- `/verify` lee con `IPublicVerificationRecords`, sin tenant, con el *login* del Api, que ya tiene `SELECT`.
- 31e normaliza lo que escribe la persona antes de `FindByCodeAsync`: mayúsculas, los alias de Crockford (I y L → 1, O → 0) y los guiones (`SUPUESTO` 72). Sin eso, un código en minúsculas da `NoMatch`.
- Un folio se distingue de un código por su forma (UUID frente a `XXXX-XXXX-XXXX`) y se busca con `FindByFolioAsync`.
- `Authentic` exige `IsInForceAt(now)`. Un registro revocado o vencido responde `NoMatch` con la misma forma (la 22); hoy ninguno lo está.
- La respuesta usa `GeneratedAt` en la zona del Centro (la 17), `EmployerLegalName` o "Patrón registrado" si es nulo, `RecordCount` y `Kind`. Nunca el tenant ni el folio, salvo el que la persona escribió.
- `POST /verify/manifests` compara el hash con `FindByManifestAsync`. Un hash que no mide 32 bytes es nulo, sin leer.

## 13. Parte 31e: endpoints públicos `/verify`

Agrega las dos operaciones anónimas de 07 API-PublicVerify, que leen el registro de 31d. `GET /verify/{code}` busca por el código o el folio que imprime el documento y responde JSON o una página mínima según `Accept`. `POST /verify/manifests` recibe el `manifest.json` y el `manifest.jws` de un paquete, calcula el SHA-256 del manifiesto, lo busca en el registro y verifica la firma con las llaves que publica la plataforma. Las dos responden `Authentic` o `NoMatch` con la misma forma, con la cuota `auth-sensitive` de cada dirección. Trae además las dos correcciones MINOR de la revisión de #364. No agrega paquetes NuGet ni npm ni migraciones, y no cambia el manifiesto, el paquete, la CLI ni los paquetes dorados.

**Cambio vinculante del dueño.** Ningún PR de código implementa algo que contradiga la normativa vigente mientras no se fusione el PR normativo que lo cambie; si el plan de esta nota difiere de `docs/normative/v0.4`, gana la normativa. Por eso:

- el POST sigue a 07 (los dos archivos), y no se construyó la variante con solo el hash que preveía el `SUPUESTO` 15 de §4. La variante queda como propuesta (`SUPUESTO` 80 y §6);
- el GET responde HTML o JSON por `Accept`, como dice 07, nunca 406. La página es mínima, del servidor; la página completa de UX-132 sigue siendo de 31f;
- lo demás que se aparta de 07, 06, 02 u 08 se dejó como cambio propuesto a docs en §6, sin construirlo.

**Cobertura.** Esta parte cubre, del lado del servidor, RF-AUT-004 CA1 ("Auténtico — generado el 03-feb-2027 por Empresa X") y, de CA2, la parte del manifiesto y su firma: un manifiesto alterado o una firma ajena dan "No coincide" sin decir qué falló. CA2 completo (la página nombra el archivo alterado del paquete) necesita 31f, así que RF-AUT-004 no se agrega a `tools/gates/implemented-rf.txt` y la prueba de CA2 del servidor no lleva el nombre del criterio.

### Qué se construyó

- **Dónde viven.** En el módulo Platform (`PublicVerification/PublicVerificationEndpoints.cs` y `PublicVerificationLookup.cs`), que los mapea en `MapPlatformEndpoints`. Un host no puede referenciar un ensamblado `*.Contracts` (05 §3.4, `The_Api_references_no_Contracts_assembly_directly`), y la lectura es de `Platform.Contracts`. Las rutas están fuera de `/api/v1`, como `/.well-known/jwks.json`, en el grupo `API-PublicVerify`; los `operationId` son `PublicVerify_Get` y `PublicVerify_CheckManifest`. Llevan `x-rf` RF-AUT-004, `x-sec` SEC-009, SEC-027 y SEC-055 (el POST, también SEC-054), `x-roles` vacío (anónimo), `x-rate-limit-policy` `auth-sensitive` y su 429.
- **`GET /verify/{code}`:**
  - Lo escrito se interpreta así (`PublicVerificationKey`; `SUPUESTO` 81):
    - un texto de más de 64 caracteres no se mira;
    - un UUID es un folio (`FindByFolioAsync`);
    - si no, sin espacios ni guiones, en mayúsculas y con los alias de Crockford (I y L → 1, O → 0), 12 símbolos de base32 de Crockford son un código, que se busca en su forma impresa `XXXX-XXXX-XXXX` (`FindByCodeAsync`);
    - cualquier otro texto es `NoMatch` sin leer.
  - `Authentic` exige un registro con `IsInForceAt(now)`, con el `IClock` de NodaTime inyectado; un registro revocado o vencido es `NoMatch`.
  - El JSON es `PublicVerificationView`: `{result, kind, generatedOn, employerName, recordCount}`, con `generatedOn` en aaaa-mm-dd en `America/Mexico_City`, `employerName` o "Patrón registrado" si es nulo, y los cuatro en `null` con `NoMatch`. Ambos responden 200 (`SUPUESTO` 82).
  - La negociación (`PublicVerificationRepresentation.PrefersJson`; `SUPUESTO` 83): JSON sin `Accept`, con `*/*` o cuando `application/json` pesa al menos lo que `text/html`; si no, la página; nunca 406. El GET dice `Vary: Accept`.
  - La página (`PublicVerificationPage`; `SUPUESTO` 84 y 85):
    - HTML es-MX del servidor, `text/html; charset=utf-8`;
    - el texto es "Auténtico — generado el 03-feb-2027 por …" con "Número de registros: 1,240", o "No coincide" con una indicación;
    - la razón social va codificada como texto;
    - no lleva scripts, estilos, imágenes, formularios ni enlaces (la CSP del host la admite tal cual);
    - lleva `<meta name="robots" content="noindex">`.
- **`POST /verify/manifests`:**
  - El cuerpo es `PublicManifestUpload`: `{"manifestJson","manifestJws"}`, los bytes exactos de cada archivo en base64 (RFC 4648 §4; `SUPUESTO` 76).
  - El endpoint lo lee con su propio límite de 256 KB (07 §1.1), aunque el servidor no aplique `RequestSizeLimit`. El 413 es `PayloadTooLarge`; un cuerpo que no es JSON, 415; un JSON roto, 400. Además lleva `RequestSizeLimit` de 256 KB para Kestrel (`SUPUESTO` 77).
  - Un archivo que falta, que no es base64 o que está vacío, o un `manifest.jws` de más de 1 KB, es `NoMatch` sin leer nada.
  - Si no, el servidor calcula `SHA256.HashData` de los bytes de `manifest.json`, lo busca con `FindByManifestAsync` y verifica el JWS con `ManifestKeySetVerification.SignsAsync`. Es nuevo en `Infrastructure.Exports` y solo llama a `ManifestSignatureV1.Verify` (`jornada-signature/v1`, de `Jornada.Verifier`) con el conjunto de `IManifestKeySet`, el mismo que publica `/.well-known/jwks.json`. No hay criptografía nueva. Va en Infrastructure porque un módulo que no sea Integrity ni Reporting no puede referenciar `Jornada.Verifier`.
  - Las dos comprobaciones corren siempre. `Authentic` exige las dos (`SUPUESTO` 78).
- **Sin oráculo, sin estado, sin datos (SEC-027, SEC-047, PRV-002):**
  - las respuestas son `no-store`;
  - nada abre una sesión ni escribe una cookie;
  - la respuesta nunca lleva el tenant, el folio, el código ni un id;
  - nada registra en logs lo que llega: la telemetría solo ve la plantilla de la ruta.
- **CSRF y CORS:**
  - el POST es anónimo y, sin cookie, no pide `X-CSRF`. Con la cookie de la sesión web lo pide, como todo método no seguro (`CsrfProtection`, 07 §2);
  - el host no admite otros orígenes, así que otro sitio solo puede mandarlo como solicitud simple, cuyo cuerpo no es JSON (415), y nunca lee la respuesta.
- **La cuota `auth-sensitive`** (07 §1.7; `SUPUESTO` 86 y 87):
  - `RateLimitPolicies.AuthSensitive`. La activación de Identity usa ahora esa constante en lugar del literal; su política sigue siendo la de Identity.
  - En el Api, `AuthSensitiveLimits` (sección `RateLimiting:AuthSensitive`): `Requests` 10 y `WindowMinutes` 15. Un valor fuera de rango (1 a 100000 y 1 a 1440) detiene el host al arrancar.
  - `AuthSensitivePolicy`: una cubeta de 10 fichas por dirección que recupera una cada 90 s, sin cola. La partición es la dirección IPv4, el /64 de una IPv6, o `unknown`.
  - El GET, la página y el POST comparten la cubeta. El 429 es `RateLimited` con `Retry-After`.
- **OpenAPI y cliente:**
  - El 200 del GET declara `application/json` y `text/html`. Para eso, `HtmlPageMetadata` y `AnswersHtmlPage()` (Infrastructure.Http) y `HtmlPageOperationTransformer` (Api): la metadata de una API mínima guarda un solo tipo por código.
  - `openapi/v1.json` se regeneró: solo agrega las dos rutas, los dos esquemas y el grupo.
  - `packages/api-client` se regeneró con Orval: `publicVerifyGet` (tipo `PublicVerificationView | string`), `publicVerifyCheckManifest` y sus esquemas zod.
- **Soporte de integración:**
  - `ApiServer` sube `RateLimiting:AuthSensitive:Requests` a 100000, porque todas las solicitudes de un servidor de prueba llegan sin dirección; el 429 lo prueban las pruebas del host.
  - `OperationFixtures` (TST-050) agrega las dos operaciones: un código y un manifiesto que el registro no tiene.

### Pruebas

- **`Jornada.Api.Tests`** (298; 52 nuevas en `PublicVerificationEndpointsTests`, sobre el host real con el registro en memoria, un reloj fijo y las llaves de Development, que firman los manifiestos):
  - `RF_AUT_004_CA1_…`: el JSON exacto de un código válido, y la página para un navegador, "Auténtico — generado el 03-feb-2027 por Empresa X, S.A. de C.V.";
  - `NoMatch` idéntico (estado, cabeceras y miembros) para un código inexistente, uno revocado y uno vencido, en JSON y en la página;
  - un texto que no es código ni folio no lee nada;
  - la normalización (minúsculas, espacios, sin guiones, I, L y O), el folio sin id en la respuesta, y la persona física con "Patrón registrado";
  - por `Accept`: el JSON para el cliente web, curl y `fetch`; la página para lo demás, nunca 406;
  - el manifiesto firmado y vigente es `Authentic`, con una sola lectura por el SHA-256 que calculó el servidor. Un manifiesto alterado, la firma de otro manifiesto y un texto que no es firma dan `NoMatch` sin decir cuál;
  - un manifiesto firmado que el registro no tiene, o con su registro revocado o vencido, da `NoMatch`;
  - sin `NoMatch` y sin lectura: un archivo que falta, que no está en base64, una firma de más de 1 KB, y el cuerpo con solo el hash;
  - 400, 415 y 413 `PayloadTooLarge`, sin leer; un manifiesto de 190 KB, que llena el cuerpo, se lee;
  - el 429 con `Retry-After` después de 10 solicitudes, compartido entre el GET y el POST, sin tocar otra dirección; las direcciones de un mismo /64 comparten cubeta; los límites por omisión; un límite fuera de rango detiene el host; la partición de cada forma de dirección;
  - anónimo: sin `Set-Cookie`, con una cookie que no es sesión, nada del tenant ni ids en la respuesta, y nada en los logs (código, folio, hash, manifiesto ni nombre);
  - con la cookie de la sesión web, el POST sin `X-CSRF` es 400 sin leer, y con la cabecera responde;
  - la metadata (anónimo, `auth-sensitive`, fuera de `/api/v1`, la página HTML, el límite de 256 KB) y el contrato OpenAPI (`x-rf`, `x-sec`, `x-roles`, el 429, `text/html`, el parámetro `code`, el cuerpo).
- **`Jornada.Modules.Platform.Tests`** (477; 57 nuevas en `PublicVerificationLookupTests`): la interpretación de lo escrito, el límite de 64 caracteres, la decodificación del cuerpo y sus casos vacíos, la firma de más de 1 KB, la regla de `Accept`, la vista vigente o no, la persona física, la fecha en la zona del Centro, la página `RF_AUT_004_CA1_…`, la página de `NoMatch` igual para toda razón, la razón social codificada (`<script>`, `&`, comillas, Ñ) y la página sin scripts, estilos, imágenes, formularios ni enlaces.
- **`Jornada.IntegrationTests`**, con Testcontainers:
  - `PublicVerificationEndpointsTests` (2, nueva): Identity y el Api reales, con el *login* del Api leyendo `plat.PublicVerificationRecord` sin sesión ni tenant. Hay cuatro registros en dos tenants (uno vigente con su manifiesto firmado, una persona física, uno revocado y uno vencido):
    - `RF_AUT_004_CA1_…` encuentra el registro por código, por lo que escribe una persona y por folio, en JSON y en la página, y por su manifiesto firmado, sin el tenant ni ids; la persona física dice "Patrón registrado";
    - lo revocado, lo vencido, un código que no existe y una firma alterada dan `NoMatch` con los mismos miembros.
  - `PublicVerificationRecordTests` (6): las restricciones, con los casos de `CK_PublicVerificationRecord_Validity` (corrección de #364, abajo).
  - `Tst050.Tst050Tests` (3): con las dos operaciones nuevas en sus *fixtures*.
- **`Jornada.ArchitectureTests`** (225): sin pruebas nuevas; los endpoints en Platform cumplen la regla de los contratos y la de `Jornada.Verifier`.
- **`packages/api-client`** (Vitest 61, sin pruebas nuevas): `typecheck` y `lint` sobre el cliente regenerado; `apps/web` compila con él.
- **`oasdiff`:** el CI todavía no lo corre (el TODO de `ci-backend.yml`), y agregarlo es una herramienta nueva, así que esta parte no lo agrega. Una comparación por script contra la base confirma que `openapi/v1.json` solo agrega.

### Correcciones de la revisión de #364

Dos MINOR; no hubo BLOCKER ni MAJOR.

1. **El estado de la nota** (hilo 4897110518). La línea de estado seguía diciendo que 31c-1 estaba en revisión en #363. Ahora dice que 31c-1 (#363, §11) y 31d (#364, §12) están en `main`, y que 31e está en revisión (§13).
2. **Ninguna prueba cubría `CK_PublicVerificationRecord_Validity`** (hilo 4897112649), es decir, `ExpiresAtUtc IS NULL OR ExpiresAtUtc > GeneratedAtUtc`. En `PublicVerificationRecordTests`, la prueba de las restricciones inserta ahora con un `GeneratedAtUtc` fijo y un `ExpiresAtUtc` opcional. Hay dos casos rechazados con esa restricción (el vencimiento igual a la generación, y un milisegundo antes) y un control válido (un milisegundo después).

### `SUPUESTO:` y `PREGUNTA ABIERTA` de esta parte

Se suman a los de §4 y §7 a §12. El 15 de §4 queda sustituido por el 76 y el 80, y el 17 cambia con el 85. El 16, el 18, el 19 y el 22 siguen vigentes (el 19 con el matiz del 80).

76. **La forma del POST.** `SUPUESTO:` 07 pide `manifest.json` + `manifest.jws` y no dice cómo. Van en un cuerpo JSON, `{"manifestJson","manifestJws"}`, con los bytes exactos de cada archivo en base64, y no en `multipart/form-data`. Las razones:
    - es el tipo de contenido del resto de la API (07 §1.1);
    - una sola lectura acotada;
    - sin el *antiforgery* que una API mínima exige para un formulario;
    - el cliente generado (Orval) y su esquema zod.

    `PREGUNTA ABIERTA:` ¿se prefiere `multipart/form-data`, para que un formulario sin JavaScript pueda subir los dos archivos? Así no le aplicaría el límite de un cuerpo JSON (el 77).
77. **Los límites del POST.** `SUPUESTO:` el cuerpo es de a lo más 256 KB (07 §1.1, cuerpo JSON) y la firma de a lo más 1 KB (la de los paquetes dorados mide 143 bytes). Con base64, el manifiesto cabe hasta unos 190 KB. Pero el manifiesto lista un archivo `pruebas/{día}/{trabajador}.json` por trabajador y día anclado, de unos 172 bytes cada uno: a partir de unos 1,100 (por ejemplo, 40 trabajadores en un mes) el paquete real no cabe y el POST responde 413. `PREGUNTA ABIERTA:` ¿se sube el límite de esta ruta (07 §1.1), se pasa a `multipart` con un límite propio (el 76), o la página usa la variante con el hash (el 80)? Mientras tanto, el GET con el código y `jornada-verify` verifican cualquier paquete.
78. **Firma y registro.** `SUPUESTO:` `Authentic` exige las dos cosas: el SHA-256 del `manifest.json` recibido está en un registro vigente y el JWS lo firma una llave del conjunto publicado (`IManifestKeySet`, el de `/.well-known/jwks.json`). Las dos comprobaciones corren siempre, y `NoMatch` no dice cuál falló. Una llave que deje de publicarse deja de verificar sus manifiestos. `PREGUNTA ABIERTA:` ¿una llave retirada debe seguir verificando lo que firmó antes de retirarse? Depende de cómo se publique el JWKS (31i).
79. **Lo que el POST no ve.** `SUPUESTO:` el POST solo recibe el manifiesto y su firma, nunca el paquete. Un paquete con `datos/marcajes.csv` alterado y el manifiesto íntegro responde `Authentic` por el manifiesto. Comparar los archivos con el manifiesto es de `jornada-verify` y de la página de 31f. Por eso esta parte no da por cumplido RF-AUT-004 CA2. `PREGUNTA ABIERTA:` ¿debe la respuesta del POST decir que verificó el manifiesto y no los archivos, para quien lo llame sin la página?
80. **La variante con el hash (propuesta, no construida).** `SUPUESTO:` 09 (SUPUESTO-UX-14) y el plan de 31f (§2) dicen que el navegador calcula el SHA-256 del manifiesto y solo envía ese hash, y que ninguna petición lleva contenido del paquete. 07 dice que se suben los dos archivos, y eso se construyó. Por qué 31f podría quererla:
    - el tamaño: un hash cabe siempre, y un manifiesto real puede pasar del límite (el 77);
    - la privacidad: el manifiesto lleva la razón social, el RFC, el periodo y los nombres de los archivos, que el servidor no necesita para buscar el hash;
    - la página ya lee el ZIP en el navegador para comparar los archivos.

    Sin los bytes, el servidor no puede verificar la firma, y la prueba de origen sería solo el registro (el 19 de §4). `PREGUNTA ABIERTA:` ¿se agrega a 07 una operación con solo `{"manifestSha256"}` (o se cambia la de ahora)? ¿Y se corrige el plan de 31f o SUPUESTO-UX-14 para que la página envíe `manifest.json` + `manifest.jws`?
81. **Código o folio.** `SUPUESTO:` 07 llama `{code}` al parámetro. También acepta el folio (un UUID), como dicen RF-AUT-004 ("se captura el folio o código") y `LEEME.txt` (sigue el 14 de §4). Lo escrito se normaliza (mayúsculas, sin espacios ni guiones, I y L → 1, O → 0) y se busca en la forma impresa (el 72). Un texto fuera de forma responde sin leer, y la persona ya sabe que no es un código. `PREGUNTA ABIERTA:` ¿se documenta en 07 que `{code}` acepta el folio, o el folio lleva su propia ruta?
82. **La forma JSON.** `SUPUESTO:` 07 no la define. Es `{result, kind, generatedOn, employerName, recordCount}`, con `result` `Authentic` o `NoMatch`, `kind` el de 06 (`AuthorityExport`) y `generatedOn` la fecha local en aaaa-mm-dd (el 71). Con `NoMatch` los cuatro van en `null`, y los dos resultados responden 200. `PREGUNTA ABIERTA:` ¿se aprueba para 07? ¿Se muestra `kind`, que RF-AUT-004 no pide?
83. **JSON o página.** `SUPUESTO:` JSON sin `Accept`, con `*/*` o cuando `application/json` pesa al menos lo que `text/html`; la página en cualquier otro caso, también con un `Accept` que no nombra ninguno de los dos; nunca 406. Un navegador recibe la página; curl, `fetch` y el cliente generado, el JSON. `PREGUNTA ABIERTA:` ¿se aprueba la regla, en particular que `*/*` dé JSON?
84. **La página mínima.** `SUPUESTO:` hasta 31f, el GET responde una página del servidor con el resultado y nada más: sin scripts, estilos, imágenes, formularios ni enlaces, con `noindex`. La página de UX-132 (la captura del folio o código, la zona para el ZIP, `aria-live` y "Cómo verificar por tu cuenta") es de 31f. `PREGUNTA ABIERTA:` ¿31f reemplaza esta página por la ruta de la web en `verify.`, o la extiende en el servidor? Las dos responderían en `/verify/{code}`.
85. **La fecha de la página.** `SUPUESTO:` la página usa el formato de RF-AUT-004 CA1 (03-feb-2027, el mes abreviado en minúsculas), no el de UX-132 (03/02/2027) que preveía el 17 de §4: es el que comprueba la prueba `RF_AUT_004_CA1_…`. El JSON lleva la fecha ISO. `PREGUNTA ABIERTA:` la 17: ¿cuál formato se usa?
86. **La cuota por dirección.** `SUPUESTO:`
    - 07 §1.7 dice "IP + cuenta", y `/verify` no tiene cuenta, así que cuenta solo la dirección;
    - una IPv6 cuenta por su /64; una IPv4 dentro de IPv6 es la IPv4; una solicitud sin dirección comparte la cubeta `unknown`;
    - es una cubeta de 10 que recupera una ficha cada 90 s, sin cola;
    - cada solicitud cuenta, también un `NoMatch`, un 400 o un 413;
    - la cubeta vive en la memoria de cada instancia (05 §14.7), así que con N instancias el límite real es N × 10.

    `PREGUNTA ABIERTA:` el valor de producción y la regla del WAF para `verify.` son del dueño (§5). ¿Basta el /64? ¿Y una planta detrás de una sola dirección (la 18)?
87. **El POST también tiene cuota.** `SUPUESTO:` la fila del POST en 07 dice solo "Anónimo", pero §1.7 pone `/verify` en `auth-sensitive`, y la fila del GET la nombra. Se aplica a las dos operaciones, con la misma cubeta, para que el manifiesto no sea una vía de adivinar sin cuota. `PREGUNTA ABIERTA:` ¿se corrige la fila del POST en 07?

### Para 31f

- La página de UX-132 sustituye o extiende la página mínima del servidor (el 84). Si la web toma `/verify/{code}` en `verify.`, el GET con `Accept: application/json` sigue siendo la fuente.
- `publicVerifyGet` del cliente generado tiene el tipo `PublicVerificationView | string`. La página debe pedir JSON (`Accept: application/json`) y leer `result`.
- Para usar el POST de 07, la página envía `manifest.json` y `manifest.jws` en base64 (`publicVerifyCheckManifest`), y no solo el hash como dice el plan de §2. Un manifiesto de más de unos 190 KB da 413 (el 77). Si el dueño aprueba la variante con el hash (el 80), llega en su propio PR después del PR normativo.
- Comparar cada archivo del paquete con el manifiesto sigue siendo de la página; con eso se completa RF-AUT-004 CA2 (el 79).
- En `verify.` la cookie `__Host-` de `app.` no viaja. Si la página corre en el mismo host que la sesión, el POST necesita `X-CSRF: 1` o `fetch` con `credentials: 'omit'`.
- Las dos operaciones comparten la cuota de 10 cada 15 minutos por dirección: la página no debe reintentar sola ante un 429, sino mostrar `Retry-After`.

## 14. Parte 31g-1: especificación `jornada-platform-anchor/v1`

La raíz de plataforma de 05 §5.6, como especificación y sin nada que la escriba todavía. Abarca la hoja de cada tenant, el árbol RFC 6962 del día, el documento `platform.json` encadenado, el archivo de hojas, la prueba de un tenant y su enlace con el `anchor.json` de un paquete. Vive en `Jornada.Verifier` y en el verificador Python, con los vectores `platform-anchor-v1/`. Lo fija [ADR-IMP-013](../adr/ADR-IMP-013-raiz-de-plataforma.md) (propuesto). No agrega paquetes NuGet ni de Python, ni migraciones. No trae *job*, endpoint, SQL ni almacenamiento (31g-2), ni la opción `--online` de la CLI (31h).

**Cobertura.** No cierra ningún RF ni SEC. RF-AUT-004 y SEC-009 siguen fuera de `tools/gates/implemented-rf.txt` e `implemented-sec.txt`: la raíz solo sirve cuando 31g-2 la escriba y 31h la consulte. Las pruebas llevan TST-043 (sin almacenamiento) y TST-044, como las de `jornada-anchor/v1`.

### Qué se construyó

- **`PlatformAnchorV1`** (`src/Tools/Jornada.Verifier/PlatformAnchorV1.cs`):
  - `Genesis()`, `SHA-256(UTF-8("jornada-platform-anchor/v1|genesis"))`;
  - `TenantHash(tenantId)`, `SHA-256(UTF-8("jornada-platform-anchor/v1|tenant|" + tenantId))` con el UUID en minúsculas;
  - `CompareTenants`, que compara byte a byte, igual que el orden ordinal del hex;
  - `OrderLeaves`, que rechaza un tenant repetido o un hash que no mide 32 bytes;
  - `Root` y `LeavesFile`, y `ParseLeavesFile`, estricto.

  Lo acompañan:
  - `PlatformLeafV1`, `{"anchorSha256","tenant"}`, con `Of(tenantId, anchorBytes)`;
  - `PlatformDocumentV1`, con sus siete claves, `Create`, `Canonicalize`, `Sha256` y `Parse`, que rechaza una clave más, también `leafCount`;
  - `PlatformAnchorFormatException`.
- **`PlatformProofV1`** (`PlatformProofV1.cs`): la prueba de un tenant, `{"v","date","tenant","anchorSha256","leafIndex","leafCount","auditPath","platformSha256"}`.
  - `Create` sale del documento y de las hojas del día. Rechaza hojas que no dan la `root` y un tenant sin hoja.
  - `Verify` revisa la prueba contra un `platform.json`.
  - `VerifyAnchor` es el enlace del paso 7 de `--online`: recibe los bytes del `anchor.json`, el tenant del manifiesto, la prueba y el documento.
  - Las 13 rupturas de `PlatformProofBreak` van en el orden del punto 11 del ADR. Ninguna verificación lanza una excepción.
- **`PlatformAnchorVerifier`** (`PlatformAnchorVerifier.cs`): la cadena desde la génesis, o un rango después de un día confiable, con `throughDate` y la regla de 9999-12-31 de `AnchorVerifier`. Sus rupturas son `NotCanonical`, `MalformedPlatform`, `DayGap`, `PrevPlatformMismatch`, `MalformedLeaves` y `RootMismatch`. `StoredPlatformAnchor.Leaves` es `byte[]?` y no `ReadOnlyMemory<byte>?`: un arreglo nulo se convertiría en una memoria vacía, que es el archivo de hojas de un día sin tenants.
- **Python** (`jornada_ledger_ref.py`), con su propia implementación:
  - `platform_genesis`, `platform_tenant`, `platform_leaf_data`, `platform_root` y `platform_leaves_file`;
  - los lectores estrictos `parse_platform`, `parse_platform_leaves_file` y `parse_platform_proof`;
  - `verify_platforms`, `verify_platform_proof` y `verify_platform_link`, con los mismos nombres de ruptura y el mismo orden;
  - `check-vectors` lo despacha por el `spec` de `chain.json`.
- **Vectores** (`tests/Jornada.Verifier.Tests/vectors/platform-anchor-v1/`), de `PlatformAnchorVectors.cs`, con el veredicto de cada caso escrito a mano (el generador se niega a escribir otro):
  - `chain.json`: la génesis, el árbol vacío, el hash de los siete tenants y cuatro días: el 14 sin tenants (el primer documento), el 15 con uno, el 16 con cinco (no es potencia de 2) y el 17 con cuatro (tres del 16 no anclaron). El tenant `0193c1c4-1111-…` usa los anclajes reales de `anchor-v1`. Cada día lleva los anclajes, las hojas con su hash, el archivo de hojas y su SHA-256, la raíz, el documento, su `platformSha256` y la prueba de cada tenant;
  - `broken.json`, 55 cadenas:
    - las íntegras, con y sin hojas, un rango desde un día confiable y el día sin tenants;
    - las génesis equivocadas: la de un tenant, ceros, y un rango sin su inicio;
    - los días que faltan, se repiten o van fuera de orden, y una cadena que termina antes;
    - la `root` cambiada, con y sin hojas (en el último día, sin hojas, no se ve);
    - hojas reordenadas, repetidas, quitadas, de otro anclaje, de otro día, de un tenant sin anclaje, no canónicas, con CRLF o con el id en claro;
    - 22 documentos no canónicos o mal formados, entre ellos uno con `leafCount`, otro con un tenant y el `anchor.json` de un tenant en lugar del documento;
    - el último día representable;
  - `proof.json`, 64 pruebas contra su documento:
    - la de cada tenant de cada día;
    - la forma (no canónica, claves de más o de menos, el id en claro, la hoja de `jornada-proof/v1`);
    - el documento cambiado, no canónico o de otro día;
    - el camino, el índice y el tamaño alterados (`leafCount` 6 y 8 siguen probando la hoja; 4 y 9 no);
    - una prueba contra el día sin tenants;
  - 31 enlaces con un `anchor.json`:
    - la prueba de otro tenant, o la de este tenant presentada para otro;
    - el anclaje del día anterior, cambiado o de otro tenant;
    - una plataforma que liga el hash de A al anclaje de B (`AnchorWrongTenant`) o al anclaje de A del día anterior (`AnchorWrongDate`);
    - el documento de otro día y el del día sin el tenant;
    - dos fallas juntas, que fijan el orden.
- **Repositorio:**
  - un `check-vectors vectors/platform-anchor-v1` más en `ci-backend.yml`, en el README ("Cómo validar localmente") y en `convenciones.md`;
  - los comentarios de `Jornada.Verifier.csproj` y de `Jornada.Verifier.Tests.csproj`;
  - la fila de ADR-IMP-013 en `docs/adr/README.md`.
- **Sin constantes de ruta.** `AnchorV1` no tiene rutas (las del tenant están en `AnchorBlobPaths`, de Infrastructure), así que esta parte tampoco agrega. Las que propone el ADR llegan con 31g-2.

### Pruebas

- **`Jornada.Verifier.Tests`** (122; 16 nuevas):
  - `PlatformAnchorGoldenVectorTests` (5):
    - los archivos son exactamente lo que construye el generador, y `JORNADA_WRITE_VECTORS=1` los reescribe;
    - cada día da sus hojas, su raíz, su documento y sus pruebas, y la cadena pasa con y sin hojas;
    - cada cadena alterada se rompe en el día y por la razón de los vectores, y los casos cubren cada `PlatformAnchorBreak`;
    - cada prueba y cada enlace dan su primera ruptura sin lanzar, y los enlaces cubren cada `PlatformProofBreak`.
  - `PlatformAnchorSpecificationTests` (11), en el estilo de `AnchorSpecificationTests`:
    - la génesis y el hash del tenant, distintos de la génesis de cualquier tenant;
    - el orden por bytes;
    - la hoja sin el id y el archivo de hojas estricto;
    - el texto exacto del documento de un día sin tenants;
    - lo que rechazan el constructor y el lector del documento;
    - las ocho claves de la prueba, el constructor de pruebas y una prueba hecha a mano fuera de forma;
    - el enlace y el rango del verificador.
- **Python** (`check-vectors vectors/platform-anchor-v1`), sin el código C#:
  - recalcula el hash de cada tenant, cada hoja, el archivo de hojas, cada raíz, cada documento, cada `platformSha256` y cada prueba, byte a byte;
  - verifica cada prueba y cada enlace de `chain.json` y la cadena completa con y sin hojas;
  - da el veredicto de las 55 cadenas, las 64 pruebas y los 31 enlaces.

  Una copia de los vectores con cinco valores cambiados da siete fallas.
- **Sin cambios:** los otros seis `check-vectors`, `Jornada.Verifier.Cli.Tests`, `Jornada.ArchitectureTests` y `Jornada.Repo.Tests`.

### `SUPUESTO:` y `PREGUNTA ABIERTA` de esta parte

Se suman a los de §4 y §7 a §13. El 20 y el 21 de §4 siguen vigentes, y esta parte los construye como dicen. La pregunta del 20 (¿esperar a que todos los tenants tengan su anclaje?) es de 31g-2.

88. **Una sola especificación.** `SUPUESTO:` la hoja, el documento, el archivo de hojas y la prueba son `jornada-platform-anchor/v1`. El anclaje del tenant y su prueba, en cambio, son dos especificaciones (`jornada-anchor/v1` y `jornada-proof/v1`). `PREGUNTA ABIERTA:` ¿se aprueba, o la prueba lleva su propio nombre?
89. **El hash del tenant, sin sal.** `SUPUESTO:` `SHA-256(UTF-8("jornada-platform-anchor/v1|tenant|" + tenantId))`, con el id como lo escribe `anchor.json`. Quien tiene un `anchor.json` lo calcula, y así comprueba que la prueba es de su tenant. Quien conoce el id de un tenant puede preguntar si ancló un día, pero un UUIDv7 no se puede enumerar. `PREGUNTA ABIERTA:` ¿se aprueba sin sal? Con un secreto, `WrongTenant` no se podría comprobar.
90. **El orden y el árbol vacío.** `SUPUESTO:` las hojas se ordenan por los bytes del hash del tenant, y un día sin tenants tiene la raíz `SHA-256("")`. Un tenant con anclaje ese día tiene una sola hoja. `PREGUNTA ABIERTA:` ¿se aprueba?
91. **El documento no lleva el número de hojas.** `SUPUESTO:` la pregunta 21 de §4 busca no revelar cuántos clientes hay, y la cadena no lo necesita. Pero:
    - la prueba sí lo lleva (`leafCount`), porque RFC 9162 lo necesita, así que cada tenant que la recibe lo conoce, y el largo del camino lo acota;
    - nadie lo compara: la prueba del índice 2 de un árbol de 5 también verifica con 6, 7 u 8 (los vectores fijan 6 y 8 como válidos, y 4 y 9 como `PathMismatch`), porque el camino llega a la misma raíz;
    - la inclusión sigue siendo sólida: los prefijos de RFC 6962 impiden que un nodo pase por hoja.

    `PREGUNTA ABIERTA:` ¿se publica `leafCount` en el documento (simple, comprometido, pero revela el número cada día), se deja fuera (esta parte), o se rellena el árbol hasta un tamaño fijo para que ni la prueba lo revele? Rellenar después sería `v:2`.
92. **Las claves del documento.** `SUPUESTO:` `v`, `date`, `basis` (`"UTC"`), `prevPlatformSha256`, `root`, `generatedAt` (con milisegundos) y `generator` (vc(48)), como `anchor.json`. Se escribe aunque no haya tenants, y `GET /anchors/platform/{date}` serviría sus bytes canónicos. 07 dice "solo hashes", y estos campos no son hashes, aunque ninguno es personal. `PREGUNTA ABIERTA:` ¿se aprueba, o el documento lleva solo `date`, `prevPlatformSha256` y `root`?
93. **Una génesis para la plataforma.** `SUPUESTO:` `SHA-256(UTF-8("jornada-platform-anchor/v1|genesis"))`, sin el ambiente. Desarrollo, `staging` y producción empiezan con la misma génesis, y el primer día de la cadena es el primero que corra el *job* de 31g-2. `PREGUNTA ABIERTA:` ¿se agrega el ambiente al texto? ¿Se publica el primer día de producción, para que nadie presente una cadena que empiece después?
94. **La forma de la prueba.** `SUPUESTO:` el vocabulario de `jornada-proof/v1` (`leafIndex`, `leafCount`, `auditPath`), no el `treeSize` y `path` de RFC 9162. Lleva `platformSha256` y no la raíz, igual que `jornada-proof/v1` lleva `anchorSha256`, y el hash del tenant y no su id. `PREGUNTA ABIERTA:` ¿se aprueba para 07, con la ruta `GET /anchors/platform/{fecha}/tenants/{hash}` de 31g-2?
95. **El enlace y el orden de sus rupturas.** `SUPUESTO:` el enlace revisa, en orden:
    1. la prueba;
    2. que sea la del tenant del manifiesto;
    3. el anclaje: su hash, su forma, su propio tenant y su propio día;
    4. el documento: su hash, su forma, su día y el camino.

    Revisar el tenant y el día del anclaje detecta una plataforma que liga el hash de A al anclaje de B, o al de A del día anterior. El enlace no recorre la cadena del tenant ni la de la plataforma. `PREGUNTA ABIERTA:` ¿se aprueban el orden y los 13 nombres de `PlatformProofBreak`?
96. **Lo que no se ve sin las hojas.** `SUPUESTO:` el archivo de hojas no se publica (el 21 de §4). Sin él:
    - una `root` cambiada en el último documento de un rango solo la detectan el enlace del día siguiente o una prueba (un caso válido de los vectores lo fija);
    - nadie fuera de la plataforma comprueba que un tenant tenga una sola hoja. Una plataforma deshonesta podría poner dos hojas con el mismo hash de tenant y dar a cada una su prueba válida.

    `PREGUNTA ABIERTA:` ¿se publica algo más para comprobar que cada tenant tiene una sola hoja? Por ejemplo, las hojas vecinas en la prueba, o el archivo de hojas a un auditor.
97. **Las rutas.** `SUPUESTO:` la librería no tiene constantes de ruta, como `AnchorV1`. Se proponen `anchors/v1/platform/{yyyy}/{MM}/{dd}/platform.json` y `…/leaves.jsonl.gz` en el contenedor WORM de los anclajes (el plan de 31g-2), y `platform` no choca con el UUID de un tenant. `PREGUNTA ABIERTA:` ¿se aprueba, o la raíz va en un prefijo propio?
98. **El sello de Fase 2.** `SUPUESTO:` el sello RFC 3161 de 05 §5.10 se haría sobre `platformSha256`, que ata la raíz, el día y la cadena, y no sobre `root`. Esta parte no sella nada (05 Q-05 sigue abierta). 06 ENT-AnchorReceipt lleva `TenantId`, y un recibo de la plataforma no tiene tenant. `PREGUNTA ABIERTA:` ¿qué se sella, y dónde se guarda el recibo de la plataforma?

### Para 31g-2 y 31h

- 31g-2 escribe el documento con `PlatformDocumentV1.Create` y las hojas con `PlatformLeafV1.Of`, desde los bytes de cada `anchor.json` de WORM, y las pruebas con `PlatformProofV1.Create`. Las rutas son las del 97. La pregunta del 20 de §4 decide qué hace el *job* si un tenant aún no tiene su anclaje a las 00:40.
- Mientras 07 no tenga la ruta de la prueba ni la forma del documento (el 92 y el 94), 31g-2 sigue a 07: solo `GET /anchors/platform/{date}`, con la ruta de la prueba como propuesta.
- 31h llama a `PlatformProofV1.VerifyAnchor` por cada día de `anclajes/` y reporta su ruptura en el paso 7, que el reporte `jornada-verify-report/v1` todavía no tiene (ADR-IMP-012).

## 15. Parte 31g-2: job y raíz de plataforma pública

El *job* que escribe cada día la raíz de plataforma de 05 §5.6 con `jornada-platform-anchor/v1` (31g-1, ADR-IMP-013 propuesto), y la ruta pública que la sirve, `GET /anchors/platform/{date}`, tal como la lista 07. No trae la ruta de la prueba de un tenant (`GET /anchors/platform/{fecha}/tenants/{hash}`): 07 no la tiene, y llega con 31g-3 cuando el dueño apruebe el punto 10 de ADR-IMP-013 y la pregunta 21 de §4. No agrega paquetes NuGet, npm ni de Python, ni migraciones, ni toca infraestructura: el Worker ya escribe y la Api ya lee el contenedor `anchors`.

**Cobertura.** No cierra ningún RF ni SEC. RF-AUT-004 y SEC-009 siguen fuera de `tools/gates/implemented-rf.txt` e `implemented-sec.txt`: la raíz solo sirve cuando 31h la consulte, y el paso 7 de 31h necesita la prueba de 31g-3.

### Qué se construyó

- **`PlatformAnchorJob`** (`src/Modules/Integrity/Jornada.Modules.Integrity/Anchors/PlatformAnchorJob.cs`), `[PlatformJob]`: corre sin tenant y no lee SQL de ningún tenant.
  - **Qué días escribe.** El estado de la cadena es el propio contenedor WORM; 06 no tiene una tabla de la raíz de plataforma. El siguiente día es el que sigue al último `platform.json`, y su `prevPlatformSha256` es el SHA-256 de los bytes de ese documento. Sin documentos, empieza en ayer con la génesis, o en el primer día con un blob de la plataforma si es anterior (una primera corrida que murió entre sus hojas y su documento). Escribe en orden hasta ayer, a lo más 62 días por corrida (`MaxDaysPerRun`, como `AnchorDailyRootsJob`); si quedan días, lo dice con un *warning* y la siguiente corrida sigue (`SUPUESTO` 99 y 100).
  - **Las hojas de un día.** Lista una vez por corrida los tenants de `ILedgerTenants` (todos menos los purgados) y lee de WORM el `anchor.json` de cada uno para ese día. Un tenant sin anclaje no entra (`SUPUESTO` 101). La hoja es `PlatformLeafV1.Of(tenantId, bytes)` con los bytes tal como están; si no son el anclaje canónico de ese tenant y ese día, se registra un log `Critical` y la hoja entra igual (`SUPUESTO` 103).
  - **Una sola escritura.** Primero el archivo de hojas (gzip) y después el documento, cada uno con `If-None-Match: *`. Un archivo de hojas que ya está se adopta si cada hoja suya es una que esta corrida calculó (mismo tenant, mismo `anchorSha256`). Un documento que ya está se adopta si es de ese día, con el mismo día anterior y la `root` de las hojas adoptadas; su `generatedAt` y su `generator` son los de la corrida que lo escribió. Cualquier otra cosa es un blob que los anclajes no explican: no se sobrescribe, se registra un log `Critical` (alerta P1, RNF-026), la corrida falla y la cadena de la plataforma se detiene ahí (`SUPUESTO` 102). Un último documento que no es canónico, no se lee o es de otro día también la detiene, antes de escribir nada.
  - **El documento.** `PlatformDocumentV1.Create` con el instante del `IClock` (RFC 3339 con milisegundos) y `AnchorDailyRootsJob.Generator`, igual que el `anchor.json` de los tenants.
  - **Observabilidad.** Logs con `EventId` 1521 a 1525: el día escrito (cuántas hojas de cuántos tenants listados, y si adoptó otra corrida), el blob que no coincide, el atraso, el anclaje inesperado y el registro fallido. El contador `anchors.platform.days` lleva el estado `written` o `adopted`. Ningún log ni métrica lleva el id de un tenant ni su hash, solo fechas y conteos; los parámetros de texto están en `ReviewedLogParameters`.
  - `[AutomaticRetry(Attempts = 3)]`: un reintento empieza otra vez después del último documento y adopta lo que dejó la corrida fallida.
- **`PlatformAnchorSchedule`** (`PlatformAnchorSchedule.cs`): el *job* recurrente `platform-anchor`, `40 0 * * *` en `Etc/UTC`, en la cola `critical`, registrado con `AddOrUpdateInZone` como `AnchorDailyRootsSchedule`. Si el registro falla, el Worker arranca igual y el siguiente arranque lo registra (`SUPUESTO` 109). `AddIntegrityWorker` lo registra solo si el Worker tiene los dos almacenes de WORM.
- **`PlatformAnchorProofs`** (`PlatformAnchorProofs.cs`): arma la prueba `PlatformProofV1` de un tenant desde el documento y el archivo de hojas guardados, o da nulo si el tenant no tiene hoja ese día. Ninguna ruta la sirve todavía; solo la usan las pruebas (`SUPUESTO` 110).
- **`GET /anchors/platform/{date}`** (`PlatformAnchorEndpoints.cs`, en el módulo Integrity), anónimo y fuera de `/api/v1`, como `/verify` y el JWKS. Lee solo el `platform.json` del día con `IPlatformAnchorReader`, sin sesión, sin tenant y sin base de datos.
  - **200:** los bytes exactos del blob, `Content-Type: application/json`, con `Cache-Control: public, max-age=31536000, immutable`. Si la solicitud trae cookies, `no-store`, como el JWKS, porque la sesión del BFF puede renovar su cookie en cualquier respuesta. Nada pone `Set-Cookie`.
  - **404 `NotFound`:** el día no tiene documento (no se ha escrito, o es anterior al primero). Hoy y los días por venir responden 404 sin leer el almacén. Va con `no-store`.
  - **400 `ValidationFailed`:** la fecha no es `aaaa-mm-dd` entre 1900 y 9998, la misma regla de `GET /integrity/anchors`. Va con `no-store`.
  - Sin cuota propia y en todos los hosts de la Api. En el contrato: `operationId` `PublicVerify_GetPlatformAnchor`, etiqueta `API-PublicVerify`, `x-rf` vacío, `x-sec` SEC-007 y SEC-009, `x-roles` vacío, el esquema `PlatformRootDocument` con las siete claves y los 400 y 404 como Problem Details (`SUPUESTO` 105 a 107).
  - Sin el contenedor (`Anchors:ContainerUri` sin valor: Development y las pruebas), todos los días responden 404 (`SUPUESTO` 108).
- **Almacén** (`src/BuildingBlocks/Jornada.Infrastructure/Anchors/`):
  - `IPlatformAnchorReader` (el documento de un día) e `IPlatformAnchorStore`, que además lee el `anchor.json` de un tenant y el archivo de hojas, escribe una sola vez el documento y las hojas, y da el primer día con un blob de la plataforma y el último con documento (`DaysAsync`, un listado de `v1/platform/`);
  - `BlobPlatformAnchorStore`, con la misma identidad y la misma escritura única que `BlobAnchorStore`. La escritura y la lectura acotadas pasaron de `BlobAnchorStore` a `AnchorBlobIo`, sin cambiar su comportamiento;
  - `AnchorBlobPaths`: `PlatformDocument`, `PlatformLeaves`, `PlatformPrefix` y `TryPlatformDay`. El tipo de contenido de un `.json` es `application/json`. `platform` no es un UUID, así que `IsOf` nunca acepta una ruta de la plataforma en el almacén de un tenant;
  - `AddJornadaAnchorStore` registra además el lector (Api y Worker), y `AddJornadaPlatformAnchorStore` el almacén que escribe, solo en el Worker (`WorkerHost`).
- **`LeavesGzip.Compress`** da un gzip válido de 20 bytes para un archivo vacío. `GZipStream` no escribe ningún byte si no recibe datos, y un blob de WORM necesita al menos uno: es el archivo de hojas de un día sin tenants (`SUPUESTO` 104). Las hojas de un patrón nunca están vacías, así que el anclaje de un tenant no cambia.
- **Contrato y cliente:** `openapi/v1.json` regenerado (la ruta y el esquema `PlatformRootDocument`) y `packages/api-client/src/generated/**` regenerado con Orval (`publicVerifyGetPlatformAnchor`, sus *hooks* y su esquema Zod). La fixture `PublicVerify_GetPlatformAnchor` de TST-050 está en `OperationFixtures.cs`.

### Pruebas

- **`PlatformAnchorJobTests`** (`Jornada.IntegrationTests`, 15). Es una sola clase, así que el contador del *job* solo ve sus propias corridas. 11 pruebas usan el contenedor en memoria y un reloj que la prueba mueve:
  - la primera corrida escribe ayer desde la génesis, con la hoja de cada tenant que tiene anclaje y sin el que no lo tiene (el día anterior no entra); el texto de cada log, que no nombra ningún tenant, y el contador;
  - una corrida sin nada que escribir no lista tenants ni escribe; el día siguiente se encadena al SHA-256 de los bytes del anterior;
  - cinco días atrasados con `MaxDaysPerRun` 3: tres días y el *warning*, después los otros dos; los seis días verifican con `PlatformAnchorVerifier`, y un día sin anclajes tiene el árbol vacío y un gzip de 20 bytes;
  - una primera corrida que murió después de sus hojas: la cadena empieza en ese día, las hojas se adoptan aunque ahora haya otro tenant (que queda fuera de ese día) y el log y el contador dicen `adopted`;
  - otra corrida que escribe el documento entre las hojas y el documento de esta: se adopta, y el día siguiente se encadena a sus bytes;
  - cinco blobs del día que los anclajes no explican (una hoja con otro anclaje, una hoja de un tenant que no se listó, hojas que no son gzip, un documento con otra raíz, un documento encadenado a otro día): ninguno se sobrescribe, no se escribe un documento sobre hojas ajenas y el log `Critical` nombra el blob;
  - un último documento no canónico, de otra versión o de otro día detiene la corrida antes de listar tenants o escribir nada;
  - un `anchor.json` de otro tenant o no canónico se atestigua tal como está, con un log `Critical` por cada uno;
  - `Adoptable` y `AdoptableLeaves`, caso por caso;
  - el horario (`platform-anchor`, `40 0 * * *`, `Etc/UTC`, cola `critical`, tres reintentos, `[PlatformJob]`), su orden entre las 00:10 y la 01:00, y un registro que falla sin detener el Worker;
  - lo que registra el Worker (el *job* solo con el almacén de la plataforma) y lo que registra la Api (solo el lector).

  Las otras 4 corren sobre Azurite:
  - el almacén: la carpeta `v1/platform/` junto a la del tenant, una escritura única que devuelve el primer blob con su ETag, los tipos de contenido, `DaysAsync`, los límites de tamaño, y que el almacén de un tenant no alcanza la carpeta de la plataforma;
  - el *job* sobre anclajes escritos por el almacén de cada tenant, con un tenant sin anclaje. Una segunda corrida del día no escribe nada, y una que empezó antes de que la primera escribiera adopta los dos blobs sin cambiar sus bytes ni sus ETag;
  - tres días, con un tenant distinto en cada uno y un día sin tenants: la cadena verifica con y sin hojas. La prueba de cada tenant, armada con las hojas guardadas, verifica con `PlatformProofV1.VerifyAnchor` contra su `anchor.json` real. Una prueba presentada para otro tenant, con otro anclaje o contra otro día se rompe en `WrongTenant`, `AnchorSha256Mismatch` o `PlatformSha256Mismatch`;
  - la Api real, en Development y con el lector apuntando al contenedor, sirve los bytes del blob con su caché, y un día no escrito da 404.
- **`PlatformAnchorEndpointTests`** (`Jornada.Api.Tests`, 7 de 305), sobre el host real con el lector en memoria y el reloj al mediodía del 16-ene-2027:
  - 200 con los bytes exactos, `application/json`, la caché de un año, sin `Set-Cookie` y con los encabezados de seguridad;
  - con cookies y un `X-Tenant-Id`, el mismo documento con `no-store`;
  - 404 `NotFound` con `no-store` para el 15 (aún sin escribir) y un día anterior al primero, y sin leer para hoy (aunque haya un blob) y un día por venir;
  - 400 `ValidationFailed` con `no-store` y sin leer para siete fechas fuera de forma;
  - el host de Development sin contenedor: sin lector y 404;
  - los metadatos: anónima, sin permiso, sin cuota, solo GET y la única ruta bajo `/anchors/`;
  - el contrato de `openapi/v1.json`.
- **`Jornada.ArchitectureTests`** (225): los cinco parámetros de texto de los logs nuevos, revisados en `ReviewedLogParameters`.
- **Sin cambios:** `AnchorDailyRootsJobTests` (11), `AnchorBlobStoreTests` (8), `VerifyIntegrityJobTests` (22), `Tst050.Tst050Tests` (3, con la operación nueva) y `Tst050.ApiOperationTests` (3) de `Jornada.IntegrationTests`; `Jornada.Repo.Tests` (42), `Jornada.Verifier.Tests` (122) y `Jornada.ServiceDefaults.Tests` (478).

### `SUPUESTO:` y `PREGUNTA ABIERTA` de esta parte

Se suman a los de §4 y §7 a §14. El 20 y el 21 de §4 siguen vigentes, y esta parte construye el 20 como dice: un tenant sin anclaje ese día no entra.

99. **La cadena vive en WORM y empieza el primer día que corre.** `SUPUESTO:` no hay tabla ni fila de la raíz de plataforma (06 no la tiene). El siguiente día sale del último `platform.json` del contenedor, y la primera corrida empieza en ayer (el punto 8 de ADR-IMP-013 y el `SUPUESTO` 93), o en el primer día con un blob de la plataforma si es anterior. Los días anteriores a la primera corrida nunca tienen documento. `PREGUNTA ABIERTA:` ¿se aprueba, o la primera corrida escribe hacia atrás desde el primer anclaje de cualquier tenant?
100. **Días atrasados.** `SUPUESTO:` se escriben en orden hasta ayer, a lo más 62 por corrida, con los tenants que `ILedgerTenants` da ese día. Un tenant purgado ya no se lista, así que sus anclajes de días atrasados no entran aunque sigan en WORM; un tenant nuevo no tenía anclajes antes. `PREGUNTA ABIERTA:` ¿se acepta?
101. **Un anclaje que llega tarde.** `SUPUESTO:` el *job* no espera. Corre 30 minutos después del *fan-out* de las 00:10, en la misma cola, y los reintentos de Hangfire de un anclaje tardan segundos o minutos. Aun así, un tenant puede quedar fuera de un día para siempre: si su anclaje falló sus tres intentos, o si el Worker estuvo caído a las 00:10 y a las 00:40. En ese caso, al arrancar, Hangfire dispara las dos corridas perdidas casi juntas, y la raíz puede escribirse antes que los anclajes. El log dice cuántos de los tenants listados entraron, pero no hay alerta. `PREGUNTA ABIERTA:` la del 20 de §4: ¿esperar a que todos los tenants listados tengan su anclaje (con un plazo, y un día sin escribir mientras tanto), alertar cuando falte alguno, o aceptar la ausencia?
102. **Lo que deja otra corrida.** `SUPUESTO:` se adopta un archivo de hojas cuyas hojas son un subconjunto de las calculadas (una corrida que murió o corrió a la vez pudo listar menos anclajes, nunca otros), y un documento del mismo día, con el mismo día anterior y la misma `root`. Todo lo demás detiene la cadena con una alerta P1, sin sobrescribir nada, hasta que alguien lo revise. `PREGUNTA ABIERTA:` ¿se aprueba que la cadena se detenga? ¿Cuál es el procedimiento de operación, si WORM no deja corregir el blob?
103. **El anclaje como está.** `SUPUESTO:` la raíz atestigua los bytes que WORM tiene en la ruta del `anchor.json` de cada tenant; no es un verificador. Unos bytes que no son el anclaje canónico de ese tenant y ese día entran igual, con un log `Critical`, y `VerifyIntegrityJob` los reporta en el tenant. `PREGUNTA ABIERTA:` ¿se dejan fuera en lugar de atestiguarlos?
104. **El archivo de hojas de un día sin tenants.** `SUPUESTO:` el punto 9 de ADR-IMP-013 dice que el archivo está vacío. Se guarda como un gzip válido de ese archivo vacío, de 20 bytes, porque un blob de WORM tiene al menos un byte. `PREGUNTA ABIERTA:` ¿se aprueba, o un día sin tenants no guarda archivo de hojas?
105. **La respuesta de `GET /anchors/platform/{date}`.** `SUPUESTO:`
     - 200 con los bytes exactos, `application/json` y `public, max-age=31536000, immutable`, porque un día escrito no cambia; con cookies, `no-store`, como el JWKS;
     - 404 `NotFound` para un día sin documento (hoy y después, sin leer) y 400 `ValidationFailed` para una fecha fuera de forma, los dos con `no-store` para que el documento de ayer aparezca en cuanto se escriba (un 404 sin `Cache-Control` se puede guardar por heurística, RFC 9111 §4.2.2);
     - sin `ETag` ni `Last-Modified`: 07 no los pide y la respuesta no cambia.

     `PREGUNTA ABIERTA:` ¿se aprueban la caché y los códigos? ¿Un 404 con un `max-age` corto, en lugar de `no-store`, para aliviar el origen?
106. **Traza, host y cuota.** `SUPUESTO:` `x-rf` vacío (07 traza la ruta a 05 §5.6, no a un RF), `x-sec` SEC-007 (el anclaje WORM) y SEC-009 (el verificador), y `x-roles` vacío. La ruta vive en el módulo Integrity, dueño de 05 §5.6, y responde en todos los hosts de la Api sin política de cuota, como el JWKS (las preguntas 16 y 18 de §4). `PREGUNTA ABIERTA:` ¿es la traza correcta? ¿Solo en `verify.`?
107. **El contrato del documento.** `SUPUESTO:` 07 no define la forma de la respuesta, así que el contrato declara el esquema `PlatformRootDocument` con las siete claves del punto 6 de ADR-IMP-013. La respuesta son siempre los bytes del blob, nunca ese registro serializado. El cliente generado la lee como JSON, pero quien verifica debe calcular el hash de los bytes recibidos. `PREGUNTA ABIERTA:` ¿se declara con su esquema, o como bytes opacos (`format: binary`)?
108. **Mínimo privilegio en el código.** `SUPUESTO:` la Api solo tiene `IPlatformAnchorReader`, que lee el documento y nada más (ni los anclajes de los tenants ni el archivo de hojas), y solo el Worker registra el almacén que escribe. La identidad de la Api ya es Storage Blob Data Reader del contenedor; no cambia nada de infraestructura. Sin `Anchors:ContainerUri`, no hay lector y todos los días son 404. `PREGUNTA ABIERTA:` ¿se aprueba?
109. **El *job* en 05 §9.2.** `SUPUESTO:` 05 §9.2 no lo lista; la hora (00:40 UTC) y la cola (`critical`) son las del plan de 31g-2 en §2. La alerta P1 es el log `Critical` (`EventId` 1522), como la de `AnchorDailyRootsJob`. `PREGUNTA ABIERTA:` ¿se agregan la fila a 05 §9.2 y la alerta al *runbook* de RNF-026?
110. **La prueba, sin ruta.** `SUPUESTO:` `PlatformAnchorProofs` arma la prueba desde las hojas guardadas, pero ninguna ruta la sirve. La ruta `GET /anchors/platform/{fecha}/tenants/{hash}` llega con 31g-3, cuando el dueño apruebe el punto 10 de ADR-IMP-013 y la pregunta 21 de §4 (§2). `PREGUNTA ABIERTA:` ¿se aprueba la ruta para 07?

### Para 31g-3 y 31h

- 31g-3 sirve `PlatformAnchorProofs.CreateAsync` en la ruta que apruebe el dueño. Necesita decidir el 404 de un hash que no está ese día y la caché, que puede ser la misma de §15 (`SUPUESTO` 105). El hash del tenant de la ruta es el de `PlatformAnchorV1.TenantHash`, y el almacén lo resuelve con el archivo de hojas del día, sin el id del tenant: hoy `CreateAsync` recibe el id, así que 31g-3 agrega la búsqueda por hash.
- 31h baja `GET /anchors/platform/{date}` de cada día de `anclajes/`, verifica la cadena del tramo con `PlatformAnchorVerifier` desde un día confiable y, con la prueba de 31g-3, llama a `PlatformProofV1.VerifyAnchor`. Sin 31g-3, el paso 7 solo puede comprobar la cadena de la plataforma.

## 16. Parte 31i: material publicable, sin publicar

Lo que un tercero necesita para verificar un paquete por su cuenta, listo para que el dueño lo firme y lo publique:

- un workflow manual que arma los seis binarios autocontenidos, la herramienta `.nupkg` y `SHA256SUMS`, y los prueba en Windows, macOS y Linux;
- las ocho especificaciones y la guía "Cómo verificar" en `docs/verificacion/`;
- la ayuda de uso del verificador Python.

**No publica nada:** sin secretos, *release*, etiquetas, nuget.org ni firma de código. No agrega paquetes NuGet, npm ni de Python, ni migraciones. No cambia la CLI, la biblioteca, el CI de los PR ni `docs/normative/`.

**Cobertura.** No cierra ningún RF ni SEC. RF-AUT-004 y SEC-009 siguen fuera de `tools/gates/implemented-rf.txt` e `implemented-sec.txt`: su CA pide que un tercero corra la CLI, y eso espera a que el dueño la publique (31j). Prepara, sin publicarla, la documentación técnica para peritaje que 05 §5.7 liga a NRM-017.

### Qué se construyó

- **`.github/workflows/verifier-release.yml`** ("Verificador publicable"): solo `workflow_dispatch`, `permissions: contents: read` y sin secretos.
  - Job `build` (`ubuntu-24.04`):
    - restore sin RID en modo bloqueado y `dotnet pack` de la herramienta (`Jornada.Verifier.Cli.1.0.0.nupkg`, dependiente del runtime de .NET 10);
    - por cada RID (`win-x64`, `win-arm64`, `osx-x64`, `osx-arm64`, `linux-x64`, `linux-arm64`):
      - el restore con el RID;
      - la comprobación de los *lockfiles* antes de compilar (`SUPUESTO` 112);
      - `dotnet publish --no-restore`: autocontenido, de un solo archivo, sin recorte ni AOT, en Release;
      - la comprobación de que junto al ejecutable solo quedan `.pdb`, que no se distribuyen;
    - `git diff --exit-code -- src/Tools` al final;
    - `SHA256SUMS` en el formato de GNU coreutils, comprobado con `sha256sum -c`;
    - el humo del binario `linux-x64` y el de la herramienta instalada desde el `.nupkg`, con una configuración de NuGet que solo tiene esa carpeta, fuera del repositorio;
    - un solo artefacto, `jornada-verify`, con 14 días de retención.
  - Job `smoke` (`windows-latest`, `macos-latest`, `ubuntu-latest`):
    - baja el artefacto y lo comprueba con `SHA256SUMS` (`shasum` en macOS);
    - restaura el permiso de ejecución;
    - corre el humo del binario de su sistema y su arquitectura.
  - Las acciones son las que ya fija el repositorio, con los mismos SHA: `actions/checkout` v7.0.1, `actions/setup-dotnet` v6.1.0, `actions/setup-python` v7.1.0, `actions/upload-artifact` v6.0.0 y `actions/download-artifact` v7.0.0.
- **`.github/scripts/verifier-smoke.py`**, solo con la biblioteca estándar. Sobre un binario o la herramienta, revisa:
  - `--version`, con la forma `jornada-verify X.Y.Z (jornada-verify-report/v1)`;
  - `--ayuda`, que sale con 0, y una opción que no existe, que sale con 2 y solo escribe en stderr;
  - el SHA-256 de cada paquete dorado contra `packages.json`;
  - los 8 casos de `vectors/verify-v1/packages.json` que no quitan, agregan ni reemplazan archivos. Los bits cambiados se rehacen en memoria. Cada caso da su código de salida y los bytes de `--json` del caso, con el `tool` real y un `\n`, sin nada en stderr. En modo texto da el mismo código.

  Son 22 comprobaciones. Sale con 0, con 1 si alguna falla y con 2 por un error de uso.
- **`docs/verificacion/`**:
  - `README.md`: para quién es, qué especificación sigue cada archivo del paquete, el único archivo de Python que hay que copiar y el estado de cada especificación.
  - Ocho especificaciones: `jornada-ledger/v1`, `jornada-audit/v1`, `jornada-anchor/v1`, `jornada-proof/v1`, `jornada-manifest/v1`, `jornada-signature/v1`, `jornada-verify-report/v1` y `jornada-platform-anchor/v1`. Cada una trae:
    - sus reglas de bytes;
    - un ejemplo resuelto con los valores exactos de los vectores (hex, longitudes y SHA-256, recalculados en esta parte);
    - las rutas de sus vectores;
    - la decisión que la fija: su ADR, o 05 §5.3 para `jornada-ledger/v1`.

    Las que vienen de un ADR propuesto dicen "versión 1 pendiente de aprobación del dueño" (`SUPUESTO` 118).
  - `como-verificar.md`, con cuatro formas de verificar:
    - el binario: conseguirlo, comprobarlo con `SHA256SUMS`, verificar un ZIP o una carpeta, el JSON y la herramienta;
    - Python;
    - a mano: `sha256sum`, `shasum`, `Get-FileHash` de PowerShell, `jq` y la cadena con `openssl dgst`;
    - la firma con OpenSSL, de `r ‖ s` a DER y de JWK a PEM con `asn1parse -genconf`.

    También explica los códigos de salida, qué quiere decir "incompleto", la equivalencia entre los cinco pasos de `LEEME.txt` y los seis de la herramienta, y lo que aún no está disponible.
- **El verificador Python** (`jornada_ledger_ref.py`, en la misma ruta):
  - `-h`, `--help` o `--ayuda`, solos, escriben el uso en es-MX y salen con 0; `verify --ayuda` escribe el de `verify`;
  - un error de uso escribe qué falta y el uso corto en stderr, y sale con 2;
  - el *docstring* dice que es el archivo que se copia;
  - `check-vectors vectors/verify-v1` comprueba la ayuda (`_check_usage`, 14 casos).
- **Repositorio:** la fila de "Verificador publicable" en la tabla de workflows de `convenciones.md`.

### Pruebas

- **El workflow, corrido localmente.** Un script corre los `run:` de un job con `bash -eo pipefail`, `CI=true` y `RUNNER_TEMP`; las acciones no se corren.
  - `build`:
    - 0 advertencias;
    - los seis binarios, de 73 a 83 MB, y el `.nupkg`, de 174 KB;
    - `SHA256SUMS` da OK en cada línea con `sha256sum -c`;
    - los *lockfiles* quedan sin cambios;
    - el humo pasa sus 22 comprobaciones con `linux-x64` y con la herramienta instalada.
  - `smoke`, como Linux: con el artefacto copiado sin permiso de ejecución, `SHA256SUMS` da OK y el humo pasa sus 22 comprobaciones. `shasum -a 256 -c` da OK sobre el mismo archivo y falla con un binario cambiado.
  - El humo falla, con código 1, contra un envoltorio que cambia la salida.
  - Los binarios de macOS, de Windows y de ARM64 solo se compilaron: el contenedor no los ejecuta. Sus formatos son los esperados: Mach-O con firma *ad hoc* (`LC_CODE_SIGNATURE`), PE32+ de consola y ELF de aarch64.
- **La guía.** Cada bloque se corrió tal cual, en una carpeta vacía con `tramos.zip`, y su salida se comparó con la que muestra la guía:
  - en bash y en zsh 5.9, los 18 bloques de shell dan exactamente la salida escrita, con el binario y `SHA256SUMS` del artefacto local y la herramienta desde `nupkg/`;
  - la compilación de A.1, en un clon limpio, deja los dos *lockfiles* cambiados y `git checkout` los regresa. Su binario da el mismo reporte que el del artefacto, aunque otro SHA-256, porque compila sin `CI=true`;
  - en PowerShell 7.4 en Linux, con el binario de Linux como `jornada-verify.exe`, los cinco bloques dan su salida. El de C.2 se corrió además con un archivo cambiado, uno que sobra y uno que falta;
  - con Python 3.10, 3.11, 3.12 y 3.13, `verify` da el mismo reporte que el binario salvo `tool`, la ayuda sale con 0 y un error de uso con 2;
  - con OpenSSL 3.0.13, la firma da `Verified OK`; con un byte cambiado en `manifest.json`, da `Verification failure` y sale con 1;
  - los 131 enlaces relativos y sus anclas, en `docs/verificacion/`, resuelven.
- **Sin cambios:**
  - `Jornada.Verifier.Tests` (122), `Jornada.Verifier.Cli.Tests` (180: 178 pasan y 2 se omiten porque aquí corren como root), `Jornada.ArchitectureTests` (225) y `Jornada.Repo.Tests` (42);
  - los siete `check-vectors`, con `_check_usage` en `verify-v1`;
  - `check-pins.py` y los *gates* de `tools/`.

### `SUPUESTO:` y `PREGUNTA ABIERTA` de esta parte

Se suman a los de §4 y §7 a §14. El 9 de §4 sigue vigente y esta parte lo construye, salvo el CI de los PR (113). El 50 de §9 (la versión de `tool`) y el 57 de §10 siguen abiertos.

111. **Dónde y para qué se compila.** `SUPUESTO:` los seis RID del 9 de §4 se compilan en `ubuntu-24.04`, por compilación cruzada. Los de Linux son para glibc: no corren en Alpine, que usa musl. Los de macOS solo llevan la firma *ad hoc* que pone el SDK, sin notarizar, así que macOS puede bloquearlos al descargarlos; no se probó. `PREGUNTA ABIERTA:` ¿se agregan `linux-musl-x64` y `linux-musl-arm64`? Para firmarlos, ¿los de macOS y Windows se compilan en su propio sistema?
112. **El restore por RID.** `SUPUESTO:` un restore con RID en modo bloqueado falla (NU1004), porque los *lockfiles* no declaran RID. Por eso el workflow:
     1. restaura sin RID en modo bloqueado, para el `.nupkg`;
     2. por cada RID, restaura sin bloquear y, antes de compilar, exige que cada *lockfile* sea el versionado más la sección vacía del RID;
     3. regresa los *lockfiles* como estaban.

     Los paquetes del runtime y del *apphost* de cada RID no entran en ningún *lockfile*: el restore baja los que trae el SDK que resuelve `global.json`. `EnableSingleFileAnalyzer=false` evita que el analizador agregue `Microsoft.NET.ILLink.Tasks`. `PREGUNTA ABIERTA:` ¿se declaran los RID en `RuntimeIdentifiers` del proyecto para que los *lockfiles* los fijen? Cambiaría los *lockfiles* y el CI de los PR.
113. **El CI de los PR (el 9 de §4).** `SUPUESTO:` el 9 pide `linux-x64` en el CI de un PR. CI Backend ya compila y prueba la CLI en Linux x64, dependiente del runtime (`Jornada.Verifier.Cli.Tests` y la integración de 31b-2), pero no arma el binario autocontenido. Esta parte no cambia el CI de los PR: el binario solo se arma a mano. `PREGUNTA ABIERTA:` ¿se agrega a CI Backend el binario `linux-x64` con su humo? Bajaría el runtime de ese RID en cada PR.
114. **El artefacto.** `SUPUESTO:` un solo artefacto del run, `jornada-verify`, con 14 días de retención. Lleva:
     - `jornada-verify-{rid}`, con `.exe` en Windows;
     - `Jornada.Verifier.Cli.{versión}.nupkg`;
     - `SHA256SUMS`, en formato GNU, en orden de bytes y sin firma.

     No usa la caché de NuGet, para no llenar la de CI Backend con los runtimes. `PREGUNTA ABIERTA:` ¿se aprueban los nombres? Al publicar, ¿se firma `SHA256SUMS`, y con qué llave?
115. **Versión y reproducibilidad.** `SUPUESTO:` la versión es la del ensamblado, 1.0.0 (el 50 de §9 sigue abierto), y el workflow no la cambia ni crea etiquetas. Con `CI=true` (`ContinuousIntegrationBuild`), dos compilaciones de `linux-x64` en el mismo contenedor dieron el mismo SHA-256; sin `CI=true`, otro. No se promete una compilación reproducible: depende del parche del SDK y de los paquetes del runtime. Por eso la guía pide comparar el reporte, no el hash, de un binario compilado por cuenta propia. `PREGUNTA ABIERTA:` ¿se exige una compilación reproducible, con el SDK fijado sin `rollForward` y una segunda compilación que lo compruebe?
116. **Lo que prueba el humo.** `SUPUESTO:` el humo corre los 8 casos de `packages.json` que no quitan, agregan ni reemplazan archivos, con el JWKS de prueba, y espera el código y los bytes de `--json` del caso, salvo `tool`. En `ubuntu-latest` y `windows-latest` corre el binario x64; en `macos-latest`, el `osx-arm64`. `win-arm64`, `osx-x64` y `linux-arm64` solo se compilan: no se agregan *runners* de otra arquitectura, cuyo costo y disponibilidad en un repositorio privado decide el dueño. `PREGUNTA ABIERTA:` ¿se agregan, o basta con compilarlos?
117. **La herramienta y nuget.org.** `SUPUESTO:` la plataforma no ha reservado el id `Jornada.Verifier.Cli` en nuget.org (§5). El workflow y la guía instalan la herramienta solo desde la carpeta del `.nupkg`, con una configuración `<clear />` y fuera del repositorio, para que `dotnet` no tome un paquete ajeno con el mismo nombre. `PREGUNTA ABIERTA:` ¿se reserva el prefijo del id antes de publicar, o la herramienta lleva otro id?
118. **`docs/verificacion/`, la semilla del repositorio abierto.** `SUPUESTO:`
     - las especificaciones y la guía viven aquí hasta que el dueño abra el repositorio MIT;
     - sus enlaces a los ADR, a los vectores y al verificador Python son relativos a este repositorio, y hay que ajustarlos al copiarlos;
     - las que vienen de ADR-IMP-003 y de ADR-IMP-009 a ADR-IMP-013 dicen "versión 1 pendiente de aprobación del dueño", porque esos ADR están propuestos;
     - `jornada-ledger/v1` es de 05 §5.3 y está congelada (RT-04), sin ADR propio;
     - ninguna página agrega una regla: copian las de 05, los ADR y el código.

     `PREGUNTA ABIERTA:` ¿qué entra en el repositorio abierto, y con qué licencia van las especificaciones? MIT es una licencia de código.
119. **Dónde se probó la guía.** `SUPUESTO:` cada comando se corrió en Linux, con bash, zsh y PowerShell 7.4 (con el binario de Linux), Python 3.10 a 3.13 y OpenSSL 3.0. No se corrió nada en Windows ni en macOS:
     - `shasum` se probó con su versión de Linux;
     - el OpenSSL de macOS es LibreSSL y no se probó; la guía lo dice;
     - `certutil` de Windows no se documenta porque no se pudo probar: el de este contenedor es el de NSS. `Get-FileHash` de PowerShell lo cubre.

     `PREGUNTA ABIERTA:` ¿se corre la guía en Windows y macOS antes de publicarla, a mano o en el job `smoke`?
120. **La ayuda del verificador Python.** `SUPUESTO:` `-h`, `--help` y `--ayuda` van solos, como `--ayuda` de la CLI; con otro argumento son un error de uso (2). La CLI solo acepta `--ayuda`. El uso dice `python3 -I`, para que el intérprete no cargue código de la carpeta del paquete. `PREGUNTA ABIERTA:` ¿se agregan `-h` y `--help` a la CLI?
121. **Cuándo se congela el reporte.** `SUPUESTO:` ADR-IMP-012 deja `jornada-verify-report/v1` abierta "hasta la primera versión publicada de la CLI (31i)". Pero 31i no publica nada, y 31c-2 aún le agrega los hallazgos del paso 6. La especificación dice que sigue abierta hasta la primera versión que se publique. `PREGUNTA ABIERTA:` ¿se aprueba, y se corrige el ADR?
122. **Cinco pasos en `LEEME.txt`, seis en la herramienta.** `SUPUESTO:` `LEEME.txt` (ADR-IMP-010 y el escritor de 30) numera cinco pasos y el reporte, seis: el paso 4 de `LEEME.txt` son los pasos 4 y 5 del reporte, y su paso 5 es el paso 6. La guía da la equivalencia y no cambia `LEEME.txt`, porque cambiaría los bytes de los paquetes dorados. `PREGUNTA ABIERTA:` ¿se alinea `LEEME.txt` con los seis pasos?
123. **La consola de Windows.** `SUPUESTO:` la CLI escribe UTF-8 sin importar la consola. La guía pide `[Console]::OutputEncoding = [System.Text.Encoding]::UTF8` para ver los acentos. Para guardar el JSON pide redirigir desde `cmd` o Git Bash, porque `>` de PowerShell vuelve a codificar la salida (en UTF-16, con Windows PowerShell 5.1). `PREGUNTA ABIERTA:` ¿la CLI debe fijar la página de códigos de la consola, o escribir el reporte en un archivo con una opción propia?

### Para la publicación, 31c-2, 31h y 31j

- **Publicar [dueño]:**
  - firmar los binarios (§5) y, al hacerlo, agregar al workflow un job que firme con los secretos del dueño en un ambiente protegido;
  - reservar el id en nuget.org (117);
  - abrir el repositorio con `docs/verificacion/` y el verificador Python, ajustando los enlaces (118);
  - embeber el JWKS de producción.
- **31c-2** agrega los hallazgos del paso 6 a `jornada-verify-report-v1.md`, y el paso 6 y el código 0 a `como-verificar.md`, donde hoy el paso 6 se hace a mano. El humo no cambia: lee los casos de `packages.json`.
- **31h** agrega `--online` y el dominio público a la guía cuando existan. `jornada-platform-anchor-v1.md` ya explica el enlace.
- **31j** registra RF-AUT-004 y SEC-009 cuando un tercero pueda conseguir la CLI publicada.

## 17. Parte 31f: la página UX-132

La página pública de verificación de la web, en `/verificar`: fuera del `Shell`, sin sesión y sin pedir nada a la API hasta que la persona verifica. Tiene dos formas de verificar:

- **con el folio o el código** del documento: `GET /verify/{code}` como JSON;
- **con el paquete probatorio** (.zip), o con su `manifest.json` y su `manifest.jws`. El navegador lee el ZIP con código propio (`DecompressionStream('deflate-raw')` y Web Crypto) y compara cada archivo con el manifiesto. Solo si todos coinciden envía los dos archivos de la firma (`POST /verify/manifests`).

El resultado se anuncia en una región `aria-live`, con el enlace "Cómo verificar por tu cuenta".

**Sin cambios de backend ni de contrato:** usa `publicVerifyGet` y `publicVerifyCheckManifest` del cliente generado (31e), y `pnpm --filter @jornada/api-client generate` no deja diferencias. Sin migraciones ni paquetes npm o NuGet nuevos. No toca `docs/normative/`. La página mínima del servidor en `/verify/{code}` (§13, `SUPUESTO` 84) sigue igual.

**Cobertura.** No registra RF-AUT-004 ni SEC-009 en `tools/gates/` y no nombra pruebas `RF_AUT_004_…`: eso es de 31j, cuando un tercero pueda conseguir la CLI publicada (§16). Esta parte construye la página de RF-AUT-004 CA1 y CA2 y la parte de TST-045 en la página.

### Qué se construyó

- **`apps/web/src/pages/verify/zip.ts`**: el lector ZIP del navegador, con las reglas de `PackageZip.cs` y de `zip_source` del verificador Python (ADR-IMP-012, punto 14):
  - el registro final y Zip64, el directorio central exacto, los campos extra y los nombres (UTF-8 estricto con el bit 11, CP437 sin él);
  - por entrada: sin cifrado ni parches, Stored o Deflate, la cabecera local coherente y sin el campo Unicode Path;
  - lee una entrada solo hasta lo que se le pide, en trozos de 16 KiB: una bomba de descompresión cuesta lo pedido;
  - revisa el final (nada más y el CRC-32) solo cuando la lectura pide más que su tamaño, como la CLI;
  - unos bytes después del final de un Deflate hacen ilegible la entrada, como dice el estándar Compression Streams. Es más estricto que la CLI (`SUPUESTO` 125).
- **`packageCheck.ts`**: el paso 1 de `jornada-verify` sobre las entradas (`FileUnion`, `Presence`, `CompareBytes`) y la presencia de `manifest.jws` del paso 2. Da los mismos códigos de `jornada-verify-report/v1`, ordenados por ruta y luego por código:
  - `MissingManifest`, `DuplicateEntry`, `CaseCollision` y `UnreadableEntry`;
  - `ManifestMalformed`, `MissingFile` y `ExtraFile`;
  - `SizeMismatch`, `Sha256Mismatch` y `MissingSignature`;
  - y `TooLarge`, propio de la página (`SUPUESTO` 127).
- **`verification.ts`**:
  - la normalización del folio o código con la regla de la API (§13, `SUPUESTO` 81), para no enviar un texto que no es código;
  - el cuerpo del POST en base64, que se comprueba contra los 256 KiB de la API antes de enviarlo;
  - la traducción de cada respuesta a un veredicto (`Authentic`, `NoMatch`, 413, 429 con sus segundos, sin conexión, error con su código de soporte).
- **`upload.ts`**: qué eligió la persona (un .zip, o un `.json` con un `.jws`) y el recorrido de cada caso, sin petición cuando algo no coincide.
- **`VerifyPage.tsx`**:
  - la página, con su encabezado propio y el salto al contenido;
  - el formulario del folio o código;
  - la zona para arrastrar o elegir los archivos, con el botón "Elegir archivo" (el `input` de archivo está oculto);
  - las dos regiones `role="status"` con `aria-live="polite"`;
  - la sección "Cómo verificar por tu cuenta" (`#como-verificar`), con el enlace a `/.well-known/jwks.json`.
- **`apps/web/src/app/App.tsx`**: la ruta `/verificar`, fuera del `Shell`.
- **`packages/i18n/src/es-MX.ts`**: los textos de `page.verify`, con los plurales `_many` (1,000,000 usa `many` en es-MX) y los meses abreviados.
- **`apps/web/vitest.setup.ts`**: `Blob.prototype.arrayBuffer` para jsdom, que no lo trae.
- **`apps/web/src/test/zipBuilder.ts`**: el armador de ZIP de las pruebas, el mismo de `_zip_build` del verificador Python.
- **E2E:**
  - `tests/e2e/specs/web-verify.spec.ts`, con su lector y escritor de ZIP para los fixtures, `tests/e2e/support/zip.ts`;
  - `tests/Jornada.E2E.Seed` registra en `plat.PublicVerificationRecord` el código, el folio, el tipo, la razón social, la fecha y el SHA-256 del manifiesto del paquete dorado `tramos.zip`, como lo haría el job de exportación, con 6 registros (las filas de su `datos/marcajes.csv`). Lo hace una sola vez: el código es la llave;
  - el párrafo de `tests/e2e/README.md`.

### Pruebas

- **Vitest (`apps/web`), 200 pruebas nuevas en 4 archivos (198 en `1b0694a` y 2 de la corrección de la revisión de #433):**
  - `zip.test.ts` (47): los 41 casos de las reglas de la CLI, con los mismos nombres que en C# y Python. 40 dan el mismo resultado; el de los bytes después del Deflate da una entrada ilegible (el 125). Además:
    - la bomba de 64 MiB, que lee 11 bytes y a lo más 64 KiB del archivo;
    - el final que solo se revisa al pedir más que el tamaño;
    - un `File` real;
    - un archivo que no se puede leer, que no es una entrada ilegible;
    - el CRC-32 de "123456789".
  - `packageCheck.test.ts` (122), contra los vectores dorados de `tests/Jornada.Verifier.Tests/vectors/verify-v1`:
    - el SHA-256 de los tres ZIP de `packages.json`;
    - sus 21 casos, en 6 de ellos con hallazgos de la página. Los tres de TST-045 dan `Sha256Mismatch` en `datos/marcajes.csv`;
    - los 95 casos de `verify.json`: 86 comparables, 26 con hallazgos, y los mismos códigos que la CLI en los pasos 1 y 2. Se omiten 3 casos de `maxEntryBytes` y 6 en los que la CLI no compara los archivos porque el manifiesto no es canónico; en esos 6, la página no señala ningún archivo;
    - las pruebas propias de `readManifest`, el plegado de mayúsculas y `TooLarge` sin leer el archivo.
  - `verification.test.ts` (12):
    - la normalización, también con textos que parecen rutas;
    - el base64 de 200,000 bytes y el límite del cuerpo;
    - una sola petición por respuesta (200, 413, 429, sin conexión, 500), y el POST con `X-CSRF: 1` y el cuerpo exacto.
  - `VerifyPage.test.tsx` (19, con los 2 de la corrección de la revisión de #433), con una API falsa que guarda cada petición. Después de cada prueba revisa dos cosas:
    - que solo hubo un GET sin cuerpo a `/verify/{código o folio}`, o un POST a `/verify/manifests` con exactamente `manifestJson` y `manifestJws`;
    - que nada se escribió en la consola.

    Cubre:
    - la página pública: sin `Shell`, sin menú y sin peticiones al cargar;
    - "Auténtico — generado el 03-feb-2027 por Empresa X, S.A. de C.V. · 1,240 registros", con el tipo, el enlace y el singular;
    - "No coincide" con un folio;
    - el texto inválido, que no se envía y se marca;
    - el 429 con sus segundos, sin reintento, y el de después de comparar los archivos;
    - sin conexión, y un 500 con su código de soporte;
    - `tramos.zip` íntegro: un solo POST con el base64 exacto de sus dos archivos;
    - el byte 1132 de `datos/marcajes.csv` cambiado: "No coincide · datos/marcajes.csv", sin peticiones;
    - un archivo que falta y uno que sobra;
    - un manifiesto demasiado grande, que no se envía;
    - un archivo que no es ZIP y un ZIP sin manifiesto;
    - el modo de solo manifiesto, los errores de la elección y la zona para soltar archivos.
- **La suite de la web, con Node 24 (el de `.nvmrc` y CI):** en `2eda71a`, el código que se fusionó en #433, la rama tiene 74 archivos y 1,589 pruebas. El job Frontend de CI corre la rama fusionada con `main` (`32ddf33`), y ahí pasan 76 archivos y 1,626 pruebas. Antes de fusionar `main` (`deb2374`) en la rama, eran 1,565. Con Node 22, que el repositorio no admite (`engines`), el caso de los bytes después del Deflate falla a propósito: su `DecompressionStream` los ignora, como la CLI. Ahí se notó la diferencia del 125. En la primera corrida completa con Node 22 falló una prueba que no se repitió en las dos siguientes; su salida no se guardó, así que no se sabe cuál fue.
- **i18n:** 12 pruebas pasan, sin errores de tipos ni de lint.
- **Playwright + axe (`tests/e2e`), 3 pruebas nuevas, corridas en local como corre el job `e2e`.** Usan SQL Server 2022 en Docker, el migrador, la siembra, Identity y la Api en HTTPS, la web compilada con `VITE_REFERENCE_PAGE=true`, Chromium 1243 y Node 24:
  - la página vacía, en claro y oscuro, a 360 y 1280 px: pasa axe, no pide nada a la API y no tiene rechazos de la CSP. Deja cuatro capturas `verificacion-{tema}-{ancho}.png`;
  - por código:
    - `0000-0000-0000` da "No coincide";
    - `7kd2 m9qx 4htv` da "Auténtico — generado el 09-mar-2027 por Comercial del Norte, S.A. de C.V. · 6 registros", con "Documento: Paquete probatorio para la autoridad";
    - son exactamente dos GET a `/verify/…`, sin cuerpo;
  - por paquete:
    - `tramos.zip` con el byte 1132 de `datos/marcajes.csv` cambiado (y el ZIP rehecho con su CRC) da "No coincide · datos/marcajes.csv", sin ninguna petición;
    - `tramos.zip` íntegro hace un solo POST, con el base64 exacto de `manifest.json` y `manifest.jws`. Como las llaves de desarrollo no firmaron el paquete dorado, la respuesta es "No coincide", con "Los archivos coinciden con su manifiesto, pero la plataforma no reconoce…";
    - axe pasa con cada resultado, y quedan dos capturas más.

  La suite completa de E2E pasa: 7 pruebas en 1.1 min.

### Corrección de la revisión de #433

**MAJOR 4918831563: un veredicto quedaba junto a lo que no se verificó.** Elegir otros archivos (con "Elegir archivo" o soltándolos) cambiaba solo la lista de "Elegiste:". El veredicto anterior se quedaba en la región. Una verificación en curso también terminaba con el veredicto de los archivos de antes, aunque en pantalla ya estuvieran los nuevos. El campo del código hacía lo mismo: otro texto dejaba el veredicto del código anterior. Ahora, en `VerifyPage.tsx`:

- **Paquete:** `choose` incrementa `run` y deja la región vacía (`idle`). Así se descarta el resultado de una verificación en curso, cuya guarda `current === run.current` ya no se cumple. El botón "Verificar el paquete" vuelve a estar disponible para los archivos nuevos.
- **Código:** el `onChange` del campo hace lo mismo con el código.

Pruebas nuevas en `VerifyPage.test.tsx` (de 17 a 19). La API falsa acepta ahora una respuesta que la prueba entrega cuando quiere (`later`):

- "takes a verdict away when another code is typed…": prueba "Auténtico", luego otro código sin el veredicto anterior, y luego una consulta en curso cuando cambia el texto. Su respuesta llega después y no se muestra.
- "takes a verdict away when other files are chosen…": prueba "Auténtico" de `a.zip`, luego `b.zip` sin ese veredicto, y luego `b.zip` elegido mientras se consulta el manifiesto de `a.zip`. Comprueba que la respuesta de `a.zip` no se muestra y que `b.zip` se verifica por su cuenta.

Mutaciones, una a la vez y revertidas:

- Sin ninguno de los dos cambios: fallan las dos pruebas.
- `choose` sin incrementar `run`: falla la del paquete.
- El campo sin incrementar `run`: falla la del código.

Con `main` en `deb2374`, la suite de la web tiene 74 archivos y 1,589 pruebas. Con Node 24, en CI, pasan todas (sobre la fusión con `main` en `32ddf33`, 76 archivos y 1,626). Con Node 22 pasan 1,588 y falla, como se espera, el caso de los bytes después del Deflate. Typecheck, lint y Prettier quedan sin errores.

### `SUPUESTO:` y `PREGUNTA ABIERTA` de esta parte

Se suman a los de §4 y §7 a §16. Siguen abiertos, y esta parte los usa:

- la 17 de §4 (la fecha);
- el 77 (el límite del POST), el 80 (la variante con el hash), el 82 (mostrar `kind`) y el 84 (la página del servidor), de §13.

El 19 de §4 queda así: la página no verifica la firma, la envía con el manifiesto y la verifica la API.

124. **La ruta.** `SUPUESTO:` la página vive en `/verificar` de la web, la sirve la Api como el resto de la web (el *fallback* de `WebAppHosting`) y no tiene sesión ni `Shell`. La página mínima del servidor en `/verify/{code}` sigue igual (el 84), y las dos conviven. `PREGUNTA ABIERTA:`
     - en `verify.`, ¿se sirve la web con `/verificar`, o `/verify/{code}` del servidor enlaza a la página?
     - ¿a cuál de las dos apunta lo que imprime el documento?
125. **Bytes después de un Deflate.** `SUPUESTO:` el lector sigue las reglas de la CLI, y 40 de sus 41 casos dan lo mismo que en C# y Python. El otro es un Deflate con bytes después de su final:
     - .NET y Python se detienen en el final y leen la entrada;
     - el estándar Compression Streams los rechaza, y así lo hacen Chromium 1243 (probado) y Node 24. El `DecompressionStream` de Node 22 los ignoraba;
     - la página dice entonces que la entrada no se pudo leer: "No coincide · {archivo}".

     Es más estricto y nunca más laxo: la página no da por buena una entrada que la CLI rechaza. El escritor de los paquetes no deja nada después del final. No se probaron Firefox ni Safari. `PREGUNTA ABIERTA:` ¿se acepta esa diferencia? ¿Se prueba la página en Firefox y Safari antes de 31j?
126. **Qué compara la página.** `SUPUESTO:` el paso 1 de la CLI sobre los archivos y la presencia de `manifest.jws`. Del manifiesto solo lee `v` y `files`:
     - no revisa su forma canónica, su orden ni sus referencias: la API verifica la firma y el registro, y `jornada-verify` todos los pasos;
     - un manifiesto que no es JSON o no tiene esa forma da `ManifestMalformed` y no se envía. La CLI, en cambio, no compara los archivos de un manifiesto que no es canónico;
     - un manifiesto de otra versión dice "Este manifiesto es de otra versión" y no se envía.

     `PREGUNTA ABIERTA:` ¿se acepta este alcance?
127. **El límite por archivo.** `SUPUESTO:` Web Crypto no calcula un SHA-256 por partes, así que cada archivo se lee completo en memoria para su hash. Un archivo de más de 256 MiB (el `MaxEntryBytes` de la CLI) no se lee ni se compara: la página dice "No se pudo comparar · {archivo}", recomienda `jornada-verify` y no envía nada (`TooLarge`). `PREGUNTA ABIERTA:` ¿se acepta, o se escribe un SHA-256 por partes propio, sin paquete npm, para los archivos grandes?
128. **Qué se envía.** `SUPUESTO:` como dice 07 (el 80 sigue abierto):
     - solo cuando todos los archivos coinciden, la página envía `manifest.json` y `manifest.jws` en base64, una vez;
     - con un archivo que no coincide no hay ninguna petición, y la página lo dice ("No se envió nada a la plataforma");
     - un cuerpo de más de 256 KiB no se envía: la página dice lo mismo que ante un 413 (el 77);
     - "subir el manifiesto o el ZIP" incluye el modo de solo manifiesto, con los dos archivos y sin el ZIP. La página pide los dos, envía los dos y aclara que los archivos no se compararon.

     La nota de privacidad de la página dice qué sale del navegador. `PREGUNTA ABIERTA:` ¿se corrige SUPUESTO-UX-14 ("solo envía la huella")? El manifiesto lleva la razón social, el RFC y el periodo (el 80).
129. **Sesión y CSRF.** `SUPUESTO:` la página usa el cliente generado con el transporte de la web: `credentials: 'same-origin'` y `X-CSRF: 1` en el POST. En el host de la app, la cookie de una sesión abierta viaja, y `/verify` la ignora porque es anónimo. `PREGUNTA ABIERTA:` ¿se envía `/verify` con `credentials: 'omit'`, para que nunca lleve la cookie? Pediría un transporte propio para esta página.
130. **El código en el navegador.** `SUPUESTO:` la página normaliza lo escrito con la misma regla que la API (el 81), hasta 64 caracteres. Pide el código en su forma impresa (`XXXX-XXXX-XXXX`) o el folio en minúsculas. Un texto que no es ni lo uno ni lo otro no se envía: el campo se marca y explica la forma, con un ejemplo. Así no gasta la cuota.
131. **Los resultados.** `SUPUESTO:`
     - **Auténtico:** "Auténtico — generado el {fecha} por {razón social} · {N} registros", más "Documento: {tipo}" (el 82) y una explicación. Con el paquete, "Los N archivos coinciden con su manifiesto, y la plataforma reconoce el manifiesto y su firma".
     - **No coincide:** incluye lo revocado y lo vencido, porque la API no los distingue (31e). La página no tiene un estado "revocado".
     - **Un paquete que no coincide:** "No coincide · {primer archivo}", por ruta y luego por código, y la lista de hasta 50 hallazgos con "Y N archivos más".
     - **Errores:**
       - 413 y el cuerpo demasiado grande;
       - 429, con los segundos de `Retry-After` solo en segundos (una fecha HTTP dice "unos minutos") y sin reintentar nunca;
       - sin conexión;
       - un error del servidor con su código de soporte;
       - un archivo que no es ZIP, un ZIP sin `manifest.json`, otra versión, un archivo que no se pudo leer y un navegador sin `DecompressionStream`.
     - **Después de comparar:** cuando falla la consulta, la página dice que los archivos sí coincidieron.

     `PREGUNTA ABIERTA:` ¿se aprueban los textos? ¿Se muestra el tipo (el 82)?
132. **La fecha.** `SUPUESTO:` 03-feb-2027, como la página del servidor (el 85), con los meses del catálogo de textos: `Intl` en es-MX escribe "feb." con punto. `PREGUNTA ABIERTA:` la 17 de §4.
133. **"Cómo verificar por tu cuenta".** `SUPUESTO:` es una sección de la misma página (`#como-verificar`) con los tres pasos de `LEEME.txt` y el enlace al JWKS. Cuando se publique la guía de `docs/verificacion/como-verificar.md` (31j), la sección enlaza a ella. Mientras, no promete un repositorio abierto que aún no existe. `PREGUNTA ABIERTA:` ¿cuál será la URL pública de la guía?
134. **El E2E.** `SUPUESTO:` el spec corre en el job `e2e` de hoy, sin cambiar el workflow, porque la siembra registra el código de `tramos.zip`. El paquete íntegro con "Auténtico…" queda pendiente: las llaves de firma de manifiestos de desarrollo se crean en memoria en cada proceso, y solo `Jornada.Worker` firma un paquete con ellas. El job no corre el Worker, y la llave de los vectores no está en la Api. `PREGUNTA ABIERTA:` ¿se carga en Development una llave fija (por ejemplo, la de los vectores) para que el E2E vea "Auténtico" con el paquete? Sería un cambio de configuración del backend, en su propio PR.

### Trazabilidad

| ID | Qué cubre esta parte | Prueba |
|---|---|---|
| UX-132 (09) | La página pública, sus estados, `aria-live` y "Cómo verificar por tu cuenta" | `VerifyPage.test.tsx`, `web-verify.spec.ts` |
| RF-AUT-004 CA1 (02) | "Auténtico — generado el 03-feb-2027 por …" con el código (sin registrar: 31j) | `VerifyPage.test.tsx`, `web-verify.spec.ts` (por código) |
| RF-AUT-004 CA2 (02) | "No coincide · datos/marcajes.csv" con un byte cambiado (sin registrar: 31j) | `VerifyPage.test.tsx`, `packageCheck.test.ts`, `web-verify.spec.ts` (por paquete) |
| TST-045 (11) | La parte de la página: los mismos archivos que la CLI en los vectores dorados | `packageCheck.test.ts`, `zip.test.ts` |
| TST-111 (11) | axe sin violaciones *serious* ni *critical*, en claro y oscuro, a 360 y 1280 px | `web-verify.spec.ts` |
| 07 API-PublicVerify | El GET como JSON y el POST con los dos archivos, sin otro contenido del paquete | `verification.test.ts`, `VerifyPage.test.tsx`, `web-verify.spec.ts` |
| SEC-009 (08) | La verificación por un tercero sin cuenta, sin datos personales en la consola (sin registrar: 31j) | `VerifyPage.test.tsx` |
| Revisión de #433 (MAJOR 4918831563); UX-132 y RF-AUT-004 | Un veredicto solo junto al código o a los archivos que se verificaron; otra elección lo quita, y una respuesta en curso de lo anterior no se muestra | `VerifyPage.test.tsx` (los dos casos de la corrección) |

### Comandos y resultados

- `pnpm --filter @jornada/web typecheck` y `lint`: sin errores.
- `pnpm --filter @jornada/web test` con Node 24, en el job Frontend de CI sobre `2eda71a` fusionado con `main` (`32ddf33`): 76 archivos y 1,626 pruebas pasan. La rama sola tiene 74 archivos y 1,589 (MINOR de la segunda revisión de #433, corregido en el PR de 30f de BLK-F1-030).
- `pnpm --filter @jornada/i18n test`, `typecheck` y `lint`: 12 pruebas pasan, sin errores.
- `pnpm --filter @jornada/e2e typecheck` y `lint`: sin errores. `playwright test`: 7 pruebas pasan, en local.
- `pnpm --filter @jornada/api-client generate`: sin diferencias.
- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 advertencias y 0 errores. Por la siembra: `Jornada.Repo.Tests` (42) y `Jornada.ArchitectureTests` (233) pasan.
- Prettier `--check` de cada archivo .ts, .tsx y .md tocado, y `pnpm run format:check`: sin cambios.
- *Gates*: `check_conventional_commits.py` (con el título del PR), `check_rf_tests.py`, `check_sec_tests.py`, `check_expand_contract.py` y `check_banned_packages.py` pasan.

### Rollback

Revertir el commit. Esto quita la ruta `/verificar`, sus textos y sus pruebas, y la fila que la siembra agrega a una base de desarrollo, que solo vive en la base de E2E. No hay migraciones, datos de producción ni cambios de contrato. La página mínima del servidor en `/verify/{code}` y los endpoints de 31e siguen igual.

### Para 31j y después

- **31j** registra RF-AUT-004 y SEC-009 cuando la CLI esté publicada. Entonces enlaza la sección "Cómo verificar por tu cuenta" con la guía publicada (el 133).
- **[dueño] G3 visual** en 360 y 1280 px: las capturas `verificacion-*.png` del artefacto `capturas-web` del job `e2e`.
- **Si se aprueba la variante con el hash (el 80):** la página ya tiene el manifiesto en el navegador. Solo cambia `verifyManifest` para enviar su SHA-256 en vez de los dos archivos.
- **Si se aprueba una llave fija en Development (el 134):** el E2E agrega "Auténtico" con el paquete íntegro.
