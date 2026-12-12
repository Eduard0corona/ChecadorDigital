# Verificación independiente de un paquete probatorio

Esta carpeta es el material para que alguien **fuera de Checador Digital** (un perito, la autoridad laboral, el abogado de una de las partes) compruebe un paquete probatorio sin confiar en la plataforma: qué bytes se hashean, cómo se encadenan, cómo se firma el manifiesto y qué dice el reporte. Es la semilla del repositorio abierto del verificador (BLK-F1-031 parte 31i). Todavía no se publica: no hay dominio público, ni JWKS de producción, ni binarios firmados (ver [`como-verificar.md`](como-verificar.md#lo-que-aún-no-está-disponible)).

## Qué hay aquí

| Archivo | Qué es |
|---|---|
| [`como-verificar.md`](como-verificar.md) | La guía: el binario `jornada-verify`, el verificador Python, la revisión a mano con `sha256sum`, `shasum` o PowerShell, y la firma con OpenSSL. Los códigos de salida y qué quiere decir "incompleto" |
| [`jornada-ledger-v1.md`](jornada-ledger-v1.md) | La forma canónica (JCS restringido) y la cadena de registros de cada trabajador. Congelada |
| [`jornada-audit-v1.md`](jornada-audit-v1.md) | La cadena de la bitácora de auditoría de cada tenant |
| [`jornada-anchor-v1.md`](jornada-anchor-v1.md) | El anclaje diario: los árboles de Merkle (RFC 6962) y la cadena de `anchor.json` |
| [`jornada-proof-v1.md`](jornada-proof-v1.md) | La prueba de inclusión de un día, `pruebas/{fecha}/{trabajador}.json` |
| [`jornada-manifest-v1.md`](jornada-manifest-v1.md) | `manifest.json`: lo que trae el paquete y el SHA-256 de cada archivo |
| [`jornada-signature-v1.md`](jornada-signature-v1.md) | `manifest.jws` (ES256, carga separada) y el JWKS con las llaves |
| [`jornada-verify-report-v1.md`](jornada-verify-report-v1.md) | El reporte de la verificación, los seis pasos y los códigos de salida |
| [`jornada-platform-anchor-v1.md`](jornada-platform-anchor-v1.md) | La raíz de plataforma diaria, el testigo público de los anclajes. Aún no se escribe en producción |

Cada especificación trae sus reglas de bytes, un ejemplo resuelto con los valores exactos de los vectores dorados, las rutas de esos vectores y la decisión que la fija.

## Cómo se relaciona con el paquete

Un paquete probatorio es el ZIP que la plataforma entrega a la autoridad (05 §5.7, BLK-F1-030). Cada archivo del paquete sigue una de estas especificaciones:

| En el paquete | Especificación |
|---|---|
| `manifest.json` | [`jornada-manifest/v1`](jornada-manifest-v1.md) |
| `manifest.jws` | [`jornada-signature/v1`](jornada-signature-v1.md) |
| `ledger/{trabajador}.jsonl` | una entrada de [`jornada-ledger/v1`](jornada-ledger-v1.md) por línea |
| `pruebas/{fecha}/{trabajador}.json` | [`jornada-proof/v1`](jornada-proof-v1.md) |
| `anclajes/{fecha}.json` | [`jornada-anchor/v1`](jornada-anchor-v1.md) |
| `datos/*.csv`, `plantilla/…`, `LEEME.txt` | solo su SHA-256 en el manifiesto; el paso 6, que los compara con el *ledger*, aún no existe |

El reporte que dan `jornada-verify` y el verificador Python es [`jornada-verify-report/v1`](jornada-verify-report-v1.md). La raíz de plataforma ([`jornada-platform-anchor/v1`](jornada-platform-anchor-v1.md)) no va en el paquete: la consultará `jornada-verify --online`, que aún no existe.

## El único archivo de Python que hay que copiar

[`tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py`](../../tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py) es el verificador de referencia completo, en un solo archivo:

- **Python 3.10 o posterior**, solo la biblioteca estándar: no se instala nada con `pip`. Se probó con 3.10, 3.11, 3.12 y 3.13.
- Es una implementación **independiente** de la de C# (`src/Tools/Jornada.Verifier`): no comparte código con ella, lee el ZIP con su propio lector y trae su propia aritmética de P-256 para la firma. El CI corre las dos sobre los mismos vectores, y deben dar los mismos bytes.
- Se copia solo, sin el resto del repositorio. `python3 -I jornada_ledger_ref.py --ayuda` muestra el uso.
- El archivo no lleva número de versión: se identifica por el commit del repositorio del que se copia y por su SHA-256 (`sha256sum jornada_ledger_ref.py`), que conviene anotar junto con el reporte.
- `verify` da el mismo reporte que `jornada-verify --json`, byte por byte, salvo el valor de `tool`.
- `check-vectors` recalcula los vectores dorados de [`tests/Jornada.Verifier.Tests/vectors/`](../../tests/Jornada.Verifier.Tests/vectors/), que sí hay que copiar si se quiere repetir esa comprobación.

## Estado de las especificaciones

- `jornada-ledger/v1` es normativa (05 §5.3) y está **congelada**: un cambio incompatible es `v:2`.
- Las demás son la versión 1 **pendiente de aprobación del dueño**: sus decisiones (ADR-IMP-003 y ADR-IMP-009 a ADR-IMP-013) están "Propuesto". Se pueden cambiar sin migrar nada antes del primer documento o paquete de producción; después, un cambio incompatible es `v:2`, con vectores nuevos.
- `jornada-verify-report/v1` sigue abierta hasta la primera versión publicada de la CLI: el paso 6 (31c-2) le agregará hallazgos.

Estas páginas copian las reglas de 05 §5.3, de los ADR y del código con sus vectores, y no agregan ninguna: si una página no coincide con ellos, el error es de la página.

## Lo que esta carpeta no cubre

- Cómo genera la plataforma un paquete (BLK-F1-030) o cómo lo pide un usuario (BLK-F1-029).
- El contenido de `datos/*.csv` y de la plantilla: su forma es de la plantilla de exportación, no de una especificación de integridad.
- Rutas, nombres de recursos o configuración de la infraestructura.
