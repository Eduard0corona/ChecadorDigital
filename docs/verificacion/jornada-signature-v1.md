# `jornada-signature/v1`: la firma `manifest.jws` y el JWKS

> **Estado:** versión 1 **pendiente de aprobación del dueño** ([ADR-IMP-011](../adr/ADR-IMP-011-firma-del-manifiesto.md), Propuesto). Antes de la primera exportación en producción se puede cambiar sin migrar nada; después, un cambio incompatible es `v2`.

`manifest.jws` firma los bytes exactos de `manifest.json` ([`jornada-manifest/v1`](jornada-manifest-v1.md)) con una llave de la plataforma. Las llaves públicas se publican en un JWK Set (JWKS); el paquete **nunca** trae la llave que lo verifica.

> **Aún no hay llaves de producción publicadas.** Los ejemplos usan las llaves de prueba de los vectores, derivadas de etiquetas públicas: sirven para probar el verificador, no para confiar en un paquete real.

## 1. `manifest.jws`

Un JWS compacto con la carga separada (RFC 7515 §7.1 y apéndice F), en ASCII y **sin salto de línea final**:

```text
BASE64URL(encabezado) ".." BASE64URL(firma)
```

- **Encabezado:** los bytes canónicos de exactamente `{"alg":"ES256","kid":"export-signing-v{n}"}`, sin `typ` ni ningún otro miembro. El `kid` cumple `^export-signing-v[1-9][0-9]{0,8}$`. Para `export-signing-v1` el encabezado codificado es siempre `eyJhbGciOiJFUzI1NiIsImtpZCI6ImV4cG9ydC1zaWduaW5nLXYxIn0`.
- **Carga:** separada. El segmento de en medio va vacío; la carga son los bytes de `manifest.json`.
- **Entrada de la firma** (RFC 7515 §5.1): `ASCII(BASE64URL(encabezado) "." BASE64URL(manifest.json))`. No es la carga sin codificar de RFC 7797.
- **Firma:** ES256 (ECDSA sobre P-256 con SHA-256), los 64 bytes `r ‖ s` (no DER), con `r` y `s` en [1, n−1]. Se aceptan `s` alta y baja.
- **base64url estricto:** sin relleno `=`, solo `A–Z a–z 0–9 - _`, ningún segmento de longitud 4k+1, y ceros en los bits que sobran del último carácter.

## 2. El JWKS

`{"keys":[…]}`. Una entrada es **llave** solo si es exactamente:

```json
{"alg":"ES256","crv":"P-256","kid":"export-signing-v1","kty":"EC","use":"sig","x":"…","y":"…"}
```

con `kid` de la forma de arriba, `alg` y `use` opcionales, ningún otro miembro, y `x` e `y` de 32 bytes en base64url estricto que forman un punto de la curva. Una entrada con miembros de más (por ejemplo `d`, una llave privada publicada por error) deja de ser llave.

El lector acepta cualquier espacio y orden, pero bajo las restricciones de la [forma canónica](jornada-ledger-v1.md#1-forma-canónica-jcs-restringido) (sin miembros repetidos, sin fracciones, nombres ASCII); si no, `InvalidJson`. `keys` que no es un arreglo de objetos es `Malformed`, y dos entradas con el mismo `kid`, de cualquier tipo, invalidan todo el conjunto (`DuplicateKid`). Toda llave que firmó un paquete sigue publicada: un paquete firmado con `v1` se verifica después de rotar a `v2`.

## 3. Ejemplo resuelto

El manifiesto `minimal` (1035 bytes, SHA-256 `c64bb50b…cbde`, en [`jornada-manifest/v1`](jornada-manifest-v1.md#3-ejemplo-resuelto)) firmado con la llave de prueba `export-signing-v1` de [`vectors/signature-v1/signature.json`](../../tests/Jornada.Verifier.Tests/vectors/signature-v1/signature.json):

```text
eyJhbGciOiJFUzI1NiIsImtpZCI6ImV4cG9ydC1zaWduaW5nLXYxIn0..wzFB0ViVT0J1Gzhq_ZKcwu2n31j_OecP4LHNx-e_1z4sp13bqhk1uOS0DL6a42YXW9nT18vHgvaTGvdakZSopg
```

- El encabezado decodificado son 41 bytes: `{"alg":"ES256","kid":"export-signing-v1"}`.
- La entrada de la firma son 1436 bytes ASCII (55 del encabezado, el punto y 1380 de la carga) y su SHA-256 es `ce876ccb2f40ec919dedd8f8004753c380a9e458c19b8676d400aa7ab1aa2fb6`.
- La firma decodificada son 64 bytes:
  - `r` = `c33141d158954f42751b386afd929cc2eda7df58ff39e70fe0b1cdc7e7bfd73e`
  - `s` = `2ca75ddbaa1935b8e4b40cbe9ae366175bd9d3d7cbc782f6931af75a9194a8a6`
- La llave pública de prueba `export-signing-v1`:
  - `x` = `kaRsNkEcazf5g-VUIWyAJdF_8EWJUVyk0cm_-jqJZWw` = `91a46c36411c6b37f983e554216c8025d17ff04589515ca4d1c9bffa3a89656c`
  - `y` = `cYtMgQonA0rxDTHNzNI-3TsSP_-O8YzsVHWsa4ehKic` = `718b4c810a27034af10d31cdccd23edd3b123fff8ef18cec5475ac6b87a12a27`

ECDSA verifica `(r, s)` sobre el SHA-256 de la entrada con esa llave. Cómo hacerlo con OpenSSL está en [`como-verificar.md`](como-verificar.md#d-la-firma-con-openssl).

## 4. Verificar

En este orden; la primera falla es el veredicto (`SignatureBreak`), y desde el paso 4 el veredicto lleva el `kid`:

1. `MalformedJws`: no son `BASE64URL ".." BASE64URL` en base64url estricto con el segmento de en medio vacío.
2. `NotCanonicalHeader`: el encabezado no es su propia forma canónica.
3. `UnsupportedHeader`: el encabezado no es exactamente `{"alg":"ES256","kid":"export-signing-v{n}"}` (otro `alg` como `none` o `HS256`, otro miembro como `typ`, `crit`, `b64` o `jwk`, o un `kid` fuera de forma).
4. `MalformedSignature`: la firma no son 64 bytes con `r` y `s` en [1, n−1] (una firma DER es más larga).
5. `UnknownKid`: el JWKS no tiene una entrada con ese `kid`.
6. `MalformedKey`: esa entrada no es exactamente una llave del perfil.
7. `BadSignature`: ECDSA no verifica la firma.

La firma no juzga el manifiesto: cualquier carga es una carga; el manifiesto se lee aparte.

## Vectores

- [`vectors/signature-v1/signature.json`](../../tests/Jornada.Verifier.Tests/vectors/signature-v1/signature.json): el JWKS de prueba (`export-signing-v1` y `export-signing-v2`), 8 manifiestos y 110 casos con su ruptura y su `kid`.
- [`vectors/signature-v1/jwks.json`](../../tests/Jornada.Verifier.Tests/vectors/signature-v1/jwks.json): 68 conjuntos con su error, sus llaves y sus `kid`.

Las firmas de los vectores son deterministas (RFC 6979) y ningún escalar privado aparece en ellos. `python3 -I jornada_ledger_ref.py check-vectors vectors/signature-v1` los recalcula, con su propia aritmética de P-256 (solo la biblioteca estándar) que primero se comprueba contra RFC 6979 A.2.5.

## Implementaciones y decisiones

- C#: [`ManifestSignatureV1.cs`](../../src/Tools/Jornada.Verifier/ManifestSignatureV1.cs), [`JwksV1.cs`](../../src/Tools/Jornada.Verifier/JwksV1.cs) y [`P256.cs`](../../src/Tools/Jornada.Verifier/P256.cs).
- Python: [`jornada_ledger_ref.py`](../../tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py).
- Decisión: [ADR-IMP-011](../adr/ADR-IMP-011-firma-del-manifiesto.md); 05 §5.7.
