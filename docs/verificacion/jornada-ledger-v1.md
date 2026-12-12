# `jornada-ledger/v1`: forma canónica y cadena de registros

> **Estado:** normativa ([05 §5.3](../normative/v0.4/specs/05-arquitectura.md)) y **congelada** (RT-04). Un cambio incompatible es `v:2`, con vectores nuevos; el verificador seguirá leyendo `v:1`. Las precisiones de implementación (huella, truncado a milisegundos, 64 niveles) están en la [nota de BLK-F1-003 §1](../development/blk-f1-003-cadena-de-hashes.md), propuestas para 05 en un PR de documentación.

Cada trabajador de cada tenant tiene una cadena de entradas: la marca, sus cambios de estado, sus señales, las correcciones, la aceptación de un convenio. Cada entrada se escribe en su forma canónica y su hash incluye el hash de la anterior, así que cambiar, quitar, reordenar o insertar una entrada cambia todos los hashes que siguen.

## 1. Forma canónica (JCS restringido)

La forma canónica es la de RFC 8785 (JCS) con estas restricciones. Las mismas reglas valen para todas las especificaciones de esta carpeta.

- **Valores:** texto, entero, `true`, `false`, `null`, objeto y arreglo.
- **Sin punto flotante:** `1.5`, `1.0` y `1e3` se rechazan (`NotAnInteger`). Los enteros van de −(2⁵³−1) a 2⁵³−1 (`UnsafeInteger` fuera de ese rango); `-0` se escribe `0`.
- **Claves:** solo ASCII (`NonAsciiKey`), sin repetir (`DuplicateKey`), ordenadas por unidades UTF-16 (que en ASCII es el orden de los bytes) en cada nivel.
- **Texto:** UTF-8 sin BOM y sin sustitutos sueltos (`LoneSurrogate`). Se escapan solo `"` (`\"`), `\` (`\\`), `\b`, `\t`, `\n`, `\f`, `\r` y los demás controles U+0000 a U+001F como `\u00xx` en **minúsculas**. Todo lo demás va tal cual en UTF-8: `/`, U+007F, U+2028, `é`, `😀`.
- **Sin espacios** fuera del texto y **sin salto de línea final**.
- **Hasta 64 niveles** de anidamiento; 65 es `InvalidJson`, igual que un JSON mal escrito.

Con esas restricciones, la forma canónica es exactamente la de Python:

```python
json.dumps(valor, sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
```

Un texto con dos violaciones puede dar cualquiera de sus dos errores: la razón no está especificada en ese caso, el rechazo sí.

Ejemplos de [`vectors/v1/jcs.json`](../../tests/Jornada.Verifier.Tests/vectors/v1/jcs.json):

| Entrada | Forma canónica o error |
|---|---|
| `{"b":1,"a":2,"B":3,"_":4,"aa":5,"A1":6}` | `{"A1":6,"B":3,"_":4,"a":2,"aa":5,"b":1}` |
| `{"o":{},"a":[]}` | `{"a":[],"o":{}}` |
| `{"s":"\"q\" \\ \/ /"}` | `{"s":"\"q\" \\ / /"}` |
| `{"distance":1.0}` | `NotAnInteger` |
| `{"ns":9007199254740992}` | `UnsafeInteger` |
| `{"canción":1}` | `NonAsciiKey` |
| `{"a":1,"a":2}` | `DuplicateKey` |
| `{"s":"\ud800"}` | `LoneSurrogate` |

## 2. La entrada

Una entrada es un objeto con **exactamente** estas nueve claves:

| Clave | Forma |
|---|---|
| `v` | `1` |
| `tenant`, `employer`, `employee`, `source` | UUID en minúsculas (`^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$`) |
| `seq` | entero de 1 a 2⁵³−1, consecutivo en la cadena |
| `type` | `^[A-Za-z][A-Za-z0-9]{0,31}$` (por ejemplo `PunchRecorded`). El verificador acepta un tipo que no conoce |
| `recordedAt` | instante en UTC con milisegundos, `yyyy-MM-ddTHH:mm:ss.fffZ`, truncado (no redondeado) |
| `body` | un objeto; su contenido depende del tipo (06 §5.3) y el verificador no lo interpreta |

La cadena es por `(tenant, employee)`. `employer` es la razón social de la entrada y puede cambiar dentro de la misma cadena (un traslado).

## 3. Hashes

- **Génesis** (el `prevHash` de `seq` 1): `SHA-256(UTF-8("jornada-ledger/v1|genesis|" + tenant + "|" + employee))`, con los dos ids en minúsculas.
- **Hash de una entrada:** `entryHash = SHA-256(prevHash ‖ bytes canónicos de la entrada)`, con `prevHash` como sus **32 bytes**, no como texto hex.
- **Huella** (solo para mostrar, por ejemplo en un comprobante): los primeros 40 bits de `entryHash`, del más significativo al menos, en 8 caracteres de base32 de Crockford (`0123456789ABCDEFGHJKMNPQRSTVWXYZ`). No entra en ningún hash.
- Todo hash se escribe en 64 dígitos hex en minúsculas.

## 4. Ejemplo resuelto

De [`vectors/v1/chain.json`](../../tests/Jornada.Verifier.Tests/vectors/v1/chain.json). La génesis del tenant `0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11` y el trabajador `0193c1d0-3b4c-7d5e-9f60-718293a4b5c6` es el SHA-256 de este texto:

```text
jornada-ledger/v1|genesis|0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11|0193c1d0-3b4c-7d5e-9f60-718293a4b5c6
```

```text
cba6bb678ea4f84496e564f33ae12cf92a2fce7f328b587aad1786e7315a8339
```

La entrada `seq` 1 da `152327bf02291bf5abb546ec1909ba90a15b1339ccae0294fbf401e8f39b099a`. La entrada `seq` 2 tiene estos 411 bytes canónicos:

```json
{"body":{"detector":"TrustedTime/1","punchId":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","severity":"Medium","signal":"ClockSkewExceeded"},"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","recordedAt":"2027-01-15T15:02:12.010Z","seq":2,"source":"0193f2ab-2c3d-7e4f-9051-627384950a1b","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","type":"PunchSignalAdded","v":1}
```

Su hash es `SHA-256(bytes(152327bf…099a) ‖ esos 411 bytes)`:

```text
81e001059446714713f0f48d6ce66dac279b0fd94382f9153f317ab1309d8faa
```

y su huella es `G7G021CM` (los 40 bits `81e0010594`). La cadena del vector tiene 6 entradas y termina en `51d310fcce5fdc1dae2566d8889eaabf3d9f4e653622c149b653c3fdd11b9c77`.

## 5. Verificar una cadena

Así se verifica una cadena guardada con sus hashes (cada fila con su `seq`, sus bytes, `prevHash` y `entryHash`), desde la génesis o desde un `seq` con el hash de la entrada anterior ya confiable. Cada entrada se revisa en este orden, y la primera falla detiene la verificación con su `seq` y su ruptura (`ChainBreak`):

1. `SeqGap`: falta la entrada con el `seq` esperado: la cadena se la salta, o termina antes de su cabeza.
2. `PrevHashMismatch`: el `prevHash` guardado no es el hash de la entrada anterior (o la génesis).
3. `EntryHashMismatch`: `SHA-256(prevHash ‖ bytes)` no es el `entryHash` guardado.
4. `NotCanonical`: los bytes no son su propia forma canónica.
5. `MalformedEntry`: son JSON canónico, pero no una entrada v1 (sección 2).
6. `WrongChain`: la entrada nombra otro tenant u otro trabajador.
7. `SeqMismatch`: el `seq` de dentro no es el de la fila.

Con la cabeza declarada (el último `seq` y su hash), una última entrada que no es esa cabeza es `HeadMismatch`: se quitaron entradas del final.

## 6. En el paquete: `ledger/{trabajador}.jsonl`

- Una línea por entrada, en orden de `seq`: sus bytes canónicos y un `\n`. Las líneas **no** llevan `prevHash` ni `entryHash`: se recalculan.
- El lector es estricto: rechaza una línea vacía, la falta del `\n` final, `\r\n`, un BOM y una línea que no es su forma canónica.
- El manifiesto dice qué tramos de la cadena trae el archivo y desde dónde empieza cada uno: la génesis o la hoja de la prueba de un día anterior ([`jornada-manifest/v1`](jornada-manifest-v1.md)). El paso 3 del reporte recalcula cada tramo hasta la hoja de cada prueba y hasta el corte ([`jornada-verify-report/v1`](jornada-verify-report-v1.md)).

## Vectores

- [`vectors/v1/jcs.json`](../../tests/Jornada.Verifier.Tests/vectors/v1/jcs.json): 12 textos válidos con su forma canónica y 15 inválidos con su error.
- [`vectors/v1/chain.json`](../../tests/Jornada.Verifier.Tests/vectors/v1/chain.json): una cadena de 6 entradas con génesis, bytes, hashes y huellas.
- [`vectors/v1/broken.json`](../../tests/Jornada.Verifier.Tests/vectors/v1/broken.json): cadenas alteradas, cada una con su primera ruptura.
- `package-v1/files.json` trae además archivos `ledger/*.jsonl` válidos e inválidos.

`python3 -I jornada_ledger_ref.py check-vectors vectors/v1` los recalcula.

## Implementaciones y decisiones

- C#: [`Jcs.cs`](../../src/Tools/Jornada.Verifier/Jcs.cs), [`LedgerV1.cs`](../../src/Tools/Jornada.Verifier/LedgerV1.cs), [`LedgerEntryV1.cs`](../../src/Tools/Jornada.Verifier/LedgerEntryV1.cs), [`ChainVerifier.cs`](../../src/Tools/Jornada.Verifier/ChainVerifier.cs).
- Python: [`jornada_ledger_ref.py`](../../tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py).
- Decisión: [05 §5.3](../normative/v0.4/specs/05-arquitectura.md) (normativa) y la [nota de BLK-F1-003 §1](../development/blk-f1-003-cadena-de-hashes.md). Esta especificación no tiene un ADR de implementación: la fija el paquete normativo.
