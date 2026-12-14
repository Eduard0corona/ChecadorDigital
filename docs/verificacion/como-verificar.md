# Cómo verificar un paquete probatorio

Un paquete probatorio es el ZIP que Checador Digital entrega a la autoridad o a un perito: los datos de la plantilla (`datos/`), las cadenas de registros (`ledger/`), las pruebas de inclusión (`pruebas/`), los anclajes diarios (`anclajes/`), `manifest.json` con el SHA-256 de cada archivo y `manifest.jws`, su firma. Esta guía explica cuatro formas de comprobarlo **sin red y sin confiar en la plataforma**:

- **A.** el binario `jornada-verify`;
- **B.** el verificador de referencia en Python, un solo archivo, solo la biblioteca estándar;
- **C.** a mano, con `sha256sum`, `shasum` o PowerShell, más `jq` y `openssl` para lo que va más allá de los archivos;
- **D.** la firma `manifest.jws` con OpenSSL.

A y B hacen los pasos 1 a 5 completos y dan el mismo reporte. C y D sirven para comprobar por cuenta propia una parte, y para entender qué hacen A y B. Las reglas exactas de cada archivo están en las especificaciones de esta carpeta ([`README.md`](README.md)).

## Lo que aún no está disponible

- **El JWKS de producción.** Las llaves públicas con que la plataforma firma los paquetes aún no se publican, y el binario trae un JWKS vacío. Sin `--jwks`, la firma queda sin verificar (`NoKeys`) y el resultado es **3, incompleto**.
- **El dominio público de verificación** (la consulta por código de verificación y el testigo público de los anclajes): todavía no está definido.
- **`--online`**: la opción existe, pero hoy solo responde "aún no disponible" y sale con 3, sin reporte.
- **Binarios firmados y publicados.** Ningún binario está firmado con un certificado de código ni publicado. El workflow manual `verifier-release.yml` arma los seis binarios, la herramienta `.nupkg` y `SHA256SUMS` como un artefacto privado del repositorio; mientras tanto, se compila desde el código (A.1) o se usa Python (B).
- **El paso 6** (los datos de `datos/` contra las entradas del *ledger*): ninguna herramienta lo hace todavía, así que un paquete íntegro da **3, nunca 0**. Mientras tanto, el paso 5 de `LEEME.txt` (las columnas `evento_seq`, `original_seq`, `aplicacion_seq` y sus `…_entry_hash` de `datos/correcciones.csv`, y `seq` y `entry_hash` de `datos/convenios.csv`, contra `ledger/`) se hace a mano.

Los ejemplos usan el paquete dorado del repositorio, `tramos.zip`, y el **JWKS de prueba** de los vectores: sus llaves se derivan de etiquetas públicas. Sirven para practicar; nunca para confiar en un paquete real.

## Códigos de salida

| Código | Resultado | Qué quiere decir |
|---|---|---|
| 0 | Íntegro (`Intact`) | Los seis pasos pasaron. Hoy nunca ocurre: el paso 6 aún no existe |
| 1 | No coincide (`Mismatch`) | Al menos un paso encontró una ruptura: un archivo cambiado, que falta o sobra, una firma que no verifica, una cadena, una prueba o un anclaje roto. También 1, sin reporte, si el archivo no es un ZIP que se pueda leer |
| 2 | Uso | Argumentos inválidos, o un JWKS o un paquete que no existe o no se puede leer. No hay reporte |
| 3 | Incompleto (`Incomplete`) | No hay rupturas, pero algún paso no se pudo evaluar: sin llaves (`NoKeys`), sin manifiesto legible (`NoManifest`), de una versión que la herramienta no conoce (`UnsupportedVersion`), sin anclajes (`NoAnchors`) o aún no implementado (`NotImplemented`, el paso 6) |

**Incompleto no es íntegro.** Quiere decir que lo que se revisó coincide, y que algo no se revisó: el reporte dice qué paso y por qué. Un 3 con el paso 2 en `NoKeys` no dice nada de la firma; un 3 con solo el paso 6 en `NotImplemented` dice que los archivos, la firma, las cadenas, las pruebas y los anclajes coinciden, pero no que `datos/` concuerde con el *ledger*.

Además, el primer anclaje del paquete se liga con el día anterior por un hash que nada en el paquete prueba (`anchorStart` en el reporte): sin red, ese enlace se acepta sin comprobarlo. Solo la verificación en línea, cuando exista, lo comparará con el testigo público.

## Los pasos de `LEEME.txt` y los de la herramienta

`LEEME.txt`, dentro de cada paquete, numera cinco pasos; la herramienta y el reporte, seis:

| `LEEME.txt` | `jornada-verify` y Python | Aquí |
|---|---|---|
| 1. Los archivos contra el manifiesto | Paso 1, `files` | A, B y C.2 |
| 2. `manifest.jws` con la llave de su `kid` | Paso 2, `signature` | A, B y D |
| 3. Las cadenas de `ledger/` | Paso 3, `chains` | A, B y C.4 |
| 4. Las pruebas contra los anclajes, y la cadena de anclajes | Pasos 4, `proofs`, y 5, `anchors` | A, B y C.3 |
| 5. `datos/correcciones.csv` y `datos/convenios.csv` contra `ledger/` | Paso 6, `data` (aún no existe) | a mano |

## Para practicar

Todos los comandos de esta guía se corrieron sobre `tramos.zip` con OpenSSL 3.0, GNU coreutils, `shasum` 6.04, `jq` 1.7, Python 3.10 a 3.13, bash, zsh y PowerShell 7.4 (con el binario de Linux). En Windows no se corrieron: los de PowerShell se escribieron para Windows PowerShell 5.1 y PowerShell 7, y los de bash corren en Git Bash o WSL. En macOS, `/usr/bin/openssl` es LibreSSL, con la que no se probaron; si un comando de D falla, usa el OpenSSL de Homebrew.

En una carpeta de trabajo vacía, con `REPO` apuntando a una copia del repositorio:

```bash
cp "$REPO/tests/Jornada.Verifier.Tests/vectors/verify-v1/packages/tramos.zip" .
cp "$REPO/tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py" .
python3 -I -c 'import json, sys; sys.stdout.write(json.load(open(sys.argv[1], encoding="utf-8"))["jwks"]["published"])' "$REPO/tests/Jornada.Verifier.Tests/vectors/verify-v1/packages.json" > jwks.json
sha256sum tramos.zip
```

```text
ee5e7748c1d1436548576e2a0af79c87d6be84327b6a5933973e91c1e3d66d82  tramos.zip
```

## A. El binario `jornada-verify`

Un solo archivo autocontenido por sistema: no necesita .NET. Los de Linux son para distribuciones con glibc.

| Sistema | Archivo |
|---|---|
| Windows x64 / ARM64 | `jornada-verify-win-x64.exe` / `jornada-verify-win-arm64.exe` |
| macOS Intel / Apple Silicon | `jornada-verify-osx-x64` / `jornada-verify-osx-arm64` |
| Linux x64 / ARM64 | `jornada-verify-linux-x64` / `jornada-verify-linux-arm64` |

### A.1 Conseguirlo

Del artefacto de `verifier-release.yml`, junto con `SHA256SUMS`, o compilado desde el código con el SDK de .NET 10, con las mismas opciones que el workflow (aquí, Linux x64):

```bash
cd "$REPO"
dotnet publish src/Tools/Jornada.Verifier.Cli -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -p:PublishTrimmed=false -p:EnableSingleFileAnalyzer=false -o "$OLDPWD/publicado"
git checkout -- src/Tools/Jornada.Verifier.Cli/packages.lock.json src/Tools/Jornada.Verifier/packages.lock.json
cd "$OLDPWD"
cp publicado/Jornada.Verifier.Cli jornada-verify-linux-x64
```

El `git checkout` deshace la sección vacía del RID que la compilación agrega a los *lockfiles*. Un binario que compilas tú no tiene por qué dar el SHA-256 del artefacto: depende de la versión exacta del SDK y de si la compilación normaliza las rutas (`ContinuousIntegrationBuild`, que el CI activa). Lo que debe coincidir es su reporte.

### A.2 Comprobar el binario con `SHA256SUMS`

`SHA256SUMS` está en el formato de GNU coreutils. Con solo el binario de tu sistema en la carpeta:

```bash
sha256sum -c SHA256SUMS --ignore-missing
```

```text
jornada-verify-linux-x64: OK
```

En macOS, `shasum -a 256 -c SHA256SUMS --ignore-missing`. En PowerShell:

```powershell
$esperado = (Select-String -SimpleMatch -Path SHA256SUMS -Pattern '  jornada-verify-win-x64.exe').Line.Substring(0, 64)
(Get-FileHash -Algorithm SHA256 -LiteralPath jornada-verify-win-x64.exe).Hash.ToLowerInvariant() -eq $esperado
```

```text
True
```

`SHA256SUMS` solo prueba que el binario es el que salió del mismo artefacto: los binarios todavía no están firmados.

### A.3 Verificar

En Linux y macOS, el artefacto no conserva el permiso de ejecución:

```bash
mv jornada-verify-linux-x64 jornada-verify
chmod +x jornada-verify
./jornada-verify tramos.zip --jwks jwks.json
echo "código: $?"
```

```text
jornada-verify 1.0.0 · verificación sin red · llaves: las de --jwks
Folio: 0199e000-0000-7000-8000-0000000e0d01
Código de verificación: 7KD2-M9QX-4HTV
SHA-256 de manifest.json: 8926b2672d9a140fa6de761f54d55c1e85ee3735ce5284583f0a223b540b7295
Llave de la firma (kid): export-signing-v1

Paso 1 · Archivos contra manifest.json: aprobado
Paso 2 · Firma de manifest.jws: aprobado
Paso 3 · Cadenas de registros (ledger/): aprobado
Paso 4 · Pruebas de inclusión (pruebas/): aprobado
Paso 5 · Cadena de anclajes (anclajes/): aprobado
Paso 6 · Datos contra las entradas (datos/): no evaluado: esta versión de la herramienta aún no evalúa este paso

Inicio de la cadena de anclajes: sin red se aceptó, sin poder comprobarlo, el enlace del anclaje del 2027-03-01 con el del día
anterior (prevAnchorSha256 8cfe852e23f436e70b7c01846b32b4375f0da3f28705f439cf5f30e88625baba). Nada en el paquete prueba ese anclaje anterior;
solo la verificación en línea (--online) lo compara con el testigo público.

Resultado: INCOMPLETO (código 3): no hay rupturas, pero algo no se pudo evaluar.
código: 3
```

Sin `--jwks`, el paso 2 dice "no evaluado: no hay llaves para verificar la firma" y el resultado sigue siendo 3. En Windows, el mismo comando en PowerShell; la primera línea hace que la consola muestre bien los acentos, porque la herramienta escribe UTF-8:

```powershell
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
./jornada-verify.exe tramos.zip --jwks jwks.json | Select-Object -Last 1
"código: $LASTEXITCODE"
```

```text
Resultado: INCOMPLETO (código 3): no hay rupturas, pero algo no se pudo evaluar.
código: 3
```

El paquete también se puede dar como la carpeta extraída. Con un byte cambiado, el resultado es 1 y el reporte nombra el archivo:

```bash
unzip -q tramos.zip -d alterado
printf 'X' | dd of=alterado/datos/marcajes.csv bs=1 seek=100 conv=notrunc 2>/dev/null
./jornada-verify alterado --jwks jwks.json > alterado.txt
echo "código: $?"
grep -e 'Paso 1' -e '    - ' -e 'Resultado' alterado.txt
```

```text
código: 1
Paso 1 · Archivos contra manifest.json: NO COINCIDE (1 hallazgo)
    - datos/marcajes.csv: su SHA-256 no es el que dice el manifiesto: se cambiaron sus bytes [Sha256Mismatch]
Resultado: NO COINCIDE (código 1): el paquete tiene al menos una ruptura.
```

### A.4 El reporte en JSON

`--json` escribe el reporte [`jornada-verify-report/v1`](jornada-verify-report-v1.md) en lugar del texto, con el mismo código de salida:

```bash
./jornada-verify tramos.zip --jwks jwks.json --json > reporte.json
echo "código: $?"
wc -c < reporte.json
jq -r '.verdict, (.steps[] | "\(.step) \(.name) \(.status) \(.reason)")' reporte.json
```

```text
código: 3
991
Incomplete
1 files passed null
2 signature passed null
3 chains passed null
4 proofs passed null
5 anchors passed null
6 data notEvaluated NotImplemented
```

Son los 990 bytes del reporte, más un `\n`. En PowerShell, `>` vuelve a codificar lo que escribe un programa (en UTF-16 con Windows PowerShell 5.1), así que para guardar los bytes exactos del reporte conviene redirigir desde `cmd` o Git Bash. Las demás opciones: `./jornada-verify --ayuda` y `./jornada-verify --version` (`jornada-verify 1.0.0 (jornada-verify-report/v1)`).

### A.5 La herramienta de .NET

Para quien ya tiene el *runtime* de .NET 10, el artefacto trae la misma CLI como herramienta, `Jornada.Verifier.Cli.1.0.0.nupkg`. La plataforma **no ha reservado ese nombre en nuget.org**: instálalo solo desde la carpeta donde está el `.nupkg`, con una configuración que no tenga otra fuente, o `dotnet` podría tomar un paquete ajeno con el mismo nombre. Con el `.nupkg` en la carpeta `nupkg/`:

```bash
cat > nuget.local.config <<'EOF'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="nupkg" />
  </packageSources>
</configuration>
EOF
dotnet tool install Jornada.Verifier.Cli --tool-path herramienta --configfile nuget.local.config
./herramienta/jornada-verify --version
```

```text
You can invoke the tool using the following command: jornada-verify
Tool 'jornada.verifier.cli' (version '1.0.0') was successfully installed.
jornada-verify 1.0.0 (jornada-verify-report/v1)
```

## B. El verificador Python

[`jornada_ledger_ref.py`](../../tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py) es un solo archivo: Python 3.10 o posterior, solo la biblioteca estándar. Es una implementación independiente de la del binario, con su propio lector de ZIP y su propia aritmética de P-256, y da el mismo reporte JSON salvo el valor de `tool`. `-I` aísla al intérprete de la carpeta de trabajo y del entorno.

```bash
python3 -I jornada_ledger_ref.py verify tramos.zip --jwks jwks.json > reporte-python.json
echo "código: $?"
diff <(sed 's/"tool":"[^"]*"//' reporte.json) <(sed 's/"tool":"[^"]*"//' reporte-python.json) && echo "mismo reporte salvo tool"
```

```text
código: 3
mismo reporte salvo tool
```

`python3 -I jornada_ledger_ref.py --ayuda` y `python3 -I jornada_ledger_ref.py verify --ayuda` muestran el uso. En Windows, con el Python de python.org:

```powershell
python -I jornada_ledger_ref.py verify tramos.zip --jwks jwks.json | Out-Null
"código: $LASTEXITCODE"
```

```text
código: 3
```

## C. A mano

### C.1 Extraer

```bash
unzip -Z1 tramos.zip | LC_ALL=C sort | uniq -d
unzip -Z1 tramos.zip | tr 'A-Z' 'a-z' | LC_ALL=C sort | uniq -d
unzip -q tramos.zip -d paquete
cd paquete
```

Las dos primeras líneas no deben imprimir nada: una ruta repetida, o dos que solo difieren en mayúsculas, harían que lo extraído no sea lo que ve otra persona. `jornada-verify` y Python leen el ZIP directamente y las detectan (`DuplicateEntry`, `CaseCollision`). En PowerShell:

```powershell
Expand-Archive -LiteralPath tramos.zip -DestinationPath paquete
```

### C.2 Los archivos contra el manifiesto (paso 1)

En Linux, con `jq`:

```bash
jq -r '.files[] | "\(.sha256)  \(.path)"' manifest.json > ../esperado.sha256
sha256sum -c ../esperado.sha256
```

```text
LEEME.txt: OK
anclajes/2027-03-01.json: OK
anclajes/2027-03-02.json: OK
anclajes/2027-03-03.json: OK
anclajes/2027-03-04.json: OK
anclajes/2027-03-05.json: OK
anclajes/2027-03-06.json: OK
datos/convenios.csv: OK
datos/correcciones.csv: OK
datos/jornadas.csv: OK
datos/marcajes.csv: OK
datos/trabajadores.csv: OK
ledger/0199e000-0000-7000-8000-00000000a001.jsonl: OK
ledger/0199e000-0000-7000-8000-00000000a002.jsonl: OK
plantilla/0199e000-0000-7000-8000-0000000007e1.json: OK
pruebas/2027-03-01/0199e000-0000-7000-8000-00000000a001.json: OK
pruebas/2027-03-02/0199e000-0000-7000-8000-00000000a001.json: OK
pruebas/2027-03-04/0199e000-0000-7000-8000-00000000a001.json: OK
pruebas/2027-03-05/0199e000-0000-7000-8000-00000000a001.json: OK
pruebas/2027-03-05/0199e000-0000-7000-8000-00000000a002.json: OK
pruebas/2027-03-06/0199e000-0000-7000-8000-00000000a002.json: OK
```

En macOS, `shasum -a 256 -c ../esperado.sha256`. Sin `jq`, la lista sale con Python:

```bash
python3 -I -c 'import json, sys; [print(f["sha256"] + "  " + f["path"]) for f in json.load(open(sys.argv[1], encoding="utf-8"))["files"]]' manifest.json > ../esperado.sha256
```

Que no falte ni sobre ningún archivo (`manifest.json` y `manifest.jws` no se listan):

```bash
jq -r '.files[].path' manifest.json | LC_ALL=C sort > ../listados.txt
find . -type f ! -path ./manifest.json ! -path ./manifest.jws | sed 's|^\./||' | LC_ALL=C sort > ../presentes.txt
diff ../listados.txt ../presentes.txt && echo "ni faltan ni sobran archivos"
sha256sum manifest.json
```

```text
ni faltan ni sobran archivos
8926b2672d9a140fa6de761f54d55c1e85ee3735ce5284583f0a223b540b7295  manifest.json
```

El SHA-256 de `manifest.json` es el `manifestSha256` del reporte: el hash que identifica el paquete. En PowerShell (Windows PowerShell 5.1 o PowerShell 7), desde la carpeta que contiene `paquete`:

```powershell
$base = (Resolve-Path paquete).Path
$m = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $base manifest.json) | ConvertFrom-Json
$m.files | Where-Object { (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $base $_.path)).Hash.ToLowerInvariant() -ne $_.sha256 } | ForEach-Object { "NO COINCIDE: $($_.path)" }
$presentes = Get-ChildItem -LiteralPath $base -Recurse -File | ForEach-Object { $_.FullName.Substring($base.Length + 1).Replace('\', '/') } | Where-Object { $_ -ne 'manifest.json' -and $_ -ne 'manifest.jws' }
Compare-Object -CaseSensitive -ReferenceObject @($m.files.path) -DifferenceObject @($presentes) | ForEach-Object { if ($_.SideIndicator -eq '<=') { "FALTA: $($_.InputObject)" } else { "SOBRA: $($_.InputObject)" } }
(Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $base manifest.json)).Hash.ToLowerInvariant()
```

```text
8926b2672d9a140fa6de761f54d55c1e85ee3735ce5284583f0a223b540b7295
```

Sin líneas de "NO COINCIDE", "FALTA" o "SOBRA", cada archivo es el que firma el manifiesto y no falta ni sobra ninguno. Un archivo que falta, además, hace que `Get-FileHash` escriba un error.

### C.3 Las pruebas contra los anclajes y la cadena de anclajes (pasos 4 y 5, en parte)

En bash o zsh, con `sha` según el sistema:

```bash
sha() { sha256sum "$@" | cut -c1-64; }
```

En macOS, `sha() { shasum -a 256 "$@" | cut -c1-64; }`. Cada prueba nombra el SHA-256 del anclaje de su día, y cada anclaje el del día anterior:

```bash
for p in pruebas/*/*.json; do
  d=$(basename "$(dirname "$p")")
  if [ "$(jq -r .anchorSha256 "$p")" = "$(sha "anclajes/$d.json")" ]; then echo "coincide: $p"; else echo "NO COINCIDE: $p"; fi
done
prev=''
for a in anclajes/*.json; do
  if [ -n "$prev" ] && [ "$(jq -r .prevAnchorSha256 "$a")" != "$prev" ]; then echo "NO ENCADENA: $a"; fi
  prev=$(sha "$a")
done
jq -r '.date + " " + .prevAnchorSha256' "anclajes/$(jq -r .anchors.from manifest.json).json"
```

```text
coincide: pruebas/2027-03-01/0199e000-0000-7000-8000-00000000a001.json
coincide: pruebas/2027-03-02/0199e000-0000-7000-8000-00000000a001.json
coincide: pruebas/2027-03-04/0199e000-0000-7000-8000-00000000a001.json
coincide: pruebas/2027-03-05/0199e000-0000-7000-8000-00000000a001.json
coincide: pruebas/2027-03-05/0199e000-0000-7000-8000-00000000a002.json
coincide: pruebas/2027-03-06/0199e000-0000-7000-8000-00000000a002.json
2027-03-01 8cfe852e23f436e70b7c01846b32b4375f0da3f28705f439cf5f30e88625baba
```

La última línea es el inicio de la cadena (`anchorStart`): el enlace con el día anterior al paquete, que nada en el paquete prueba. Falta, y lo hacen A y B: que no falte ningún día del rango, recorrer cada camino de Merkle y recalcular cada `tenantRoot` ([`jornada-proof/v1`](jornada-proof-v1.md), [`jornada-anchor/v1`](jornada-anchor-v1.md)).

### C.4 Una cadena a mano (paso 3, en parte)

El primer tramo del trabajador `…a001` empieza en la génesis (`fromSeq` 1 en `ledger` del manifiesto) y llega a `seq` 2, la hoja de su prueba del 1 de marzo. Cada hash es `SHA-256(hash anterior ‖ línea sin el \n)` ([`jornada-ledger/v1`](jornada-ledger-v1.md)):

```bash
t=$(jq -r .tenant manifest.json)
e=0199e000-0000-7000-8000-00000000a001
printf '%s' "jornada-ledger/v1|genesis|$t|$e" | openssl dgst -sha256 -binary > ../h.bin
for n in 1 2; do
  { cat ../h.bin; sed -n "${n}p" "ledger/$e.jsonl" | tr -d '\n'; } | openssl dgst -sha256 -binary > ../h2.bin && mv ../h2.bin ../h.bin
done
od -An -tx1 -v ../h.bin | tr -d ' \n'; echo
jq -r .leaf.entryHash "pruebas/2027-03-01/$e.json"
```

```text
ef83bc3cb426b97c0dc3965b4ad78dc381472005ead427db3761ac9228a5a09f
ef83bc3cb426b97c0dc3965b4ad78dc381472005ead427db3761ac9228a5a09f
```

Los dos hashes iguales prueban que las dos primeras líneas son las que ancló el día. Los demás tramos empiezan en la hoja de la prueba de su `baseDate` y terminan en una hoja o en el corte (`cutoff` del manifiesto); A y B los recorren todos.

## D. La firma con OpenSSL

`manifest.jws` es `BASE64URL(encabezado)..BASE64URL(firma)`, una firma ES256 de 64 bytes `r ‖ s` sobre `BASE64URL(encabezado) "." BASE64URL(manifest.json)` ([`jornada-signature/v1`](jornada-signature-v1.md)). OpenSSL espera la firma en DER y la llave en PEM, así que se convierten. Desde la carpeta `paquete`, con `jwks.json` en la de arriba:

```bash
b64url() { s=$(printf '%s' "$1" | tr '_-' '/+'); while [ $(( ${#s} % 4 )) -ne 0 ]; do s="$s="; done; printf '%s' "$s" | openssl base64 -d -A; }
h=$(cut -d. -f1 manifest.jws)
f=$(cut -d. -f3 manifest.jws)
echo "en medio: [$(cut -d. -f2 manifest.jws)]"
b64url "$h"; echo
kid=$(b64url "$h" | jq -r .kid)
```

```text
en medio: []
{"alg":"ES256","kid":"export-signing-v1"}
```

El segmento de en medio va vacío (la carga es `manifest.json`) y el encabezado debe ser exactamente ese texto. La firma, de `r ‖ s` a DER:

```bash
sig=$(b64url "$f" | od -An -tx1 -v | tr -d ' \n')
echo "${#sig} dígitos hex"
printf 'asn1 = SEQUENCE:firma\n[firma]\nr = INTEGER:0x%s\ns = INTEGER:0x%s\n' "$(printf '%s' "$sig" | cut -c1-64)" "$(printf '%s' "$sig" | cut -c65-128)" > ../firma.cnf
openssl asn1parse -genconf ../firma.cnf -out ../firma.der -noout
```

```text
128 dígitos hex
```

La llave del `kid`, de JWK (`x`, `y`) a PEM:

```bash
x=$(b64url "$(jq -r --arg k "$kid" '.keys[] | select(.kid == $k) | .x' ../jwks.json)" | od -An -tx1 -v | tr -d ' \n')
y=$(b64url "$(jq -r --arg k "$kid" '.keys[] | select(.kid == $k) | .y' ../jwks.json)" | od -An -tx1 -v | tr -d ' \n')
printf 'asn1 = SEQUENCE:spki\n[spki]\nalg = SEQUENCE:alg\nkey = FORMAT:HEX,BITSTRING:04%s%s\n[alg]\nalgorithm = OID:id-ecPublicKey\ncurve = OID:prime256v1\n' "$x" "$y" > ../llave.cnf
openssl asn1parse -genconf ../llave.cnf -out ../llave.der -noout
openssl pkey -pubin -inform DER -in ../llave.der -out ../llave.pem
cat ../llave.pem
```

```text
-----BEGIN PUBLIC KEY-----
MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEkaRsNkEcazf5g+VUIWyAJdF/8EWJ
UVyk0cm/+jqJZWxxi0yBCicDSvENMc3M0j7dOxI//47xjOxUdaxrh6EqJw==
-----END PUBLIC KEY-----
```

`openssl pkey` rechaza unas coordenadas que no son un punto de la curva. La entrada de la firma y la verificación:

```bash
printf '%s.%s' "$h" "$(openssl base64 -A < manifest.json | tr '+/' '-_' | tr -d '=')" > ../entrada.txt
openssl dgst -sha256 -verify ../llave.pem -signature ../firma.der ../entrada.txt
```

```text
Verified OK
```

Con un byte cambiado en `manifest.json`, la misma verificación da `Verification failure` y sale con 1. OpenSSL no revisa lo demás que pide la especificación: el base64url estricto, la forma exacta del encabezado y del JWK, y que `r` y `s` estén en [1, n−1]. Eso lo hacen A y B.
