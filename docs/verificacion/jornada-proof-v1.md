# `jornada-proof/v1`: la prueba de inclusión de un día

> **Estado:** versión 1 **pendiente de aprobación del dueño** ([ADR-IMP-010](../adr/ADR-IMP-010-forma-del-paquete-probatorio.md), Propuesto). Antes de la primera exportación en producción se puede cambiar sin migrar nada; después, un cambio incompatible es `v:2`.

Una prueba demuestra que la última entrada de un trabajador en un día está en el `anchor.json` de ese día ([`jornada-anchor/v1`](jornada-anchor-v1.md)): sube su hoja por el árbol de su razón social y después por el árbol del tenant hasta `tenantRoot`. En el paquete va como `pruebas/{fecha}/{trabajador}.json`, una por día y trabajador.

## 1. Forma

Los bytes canónicos de un objeto con **exactamente** estas claves, sin salto de línea final:

| Clave | Forma |
|---|---|
| `v` | `1` |
| `tenant` | UUID en minúsculas |
| `date` | el día UTC del anclaje, `yyyy-MM-dd` |
| `employer` | la razón social de la hoja |
| `leaf` | `{"employee","entryHash","seq"}`: los datos de la hoja, como en el anclaje |
| `leafIndex`, `leafCount` | el lugar de la hoja (desde 0) y el número de hojas del árbol de la razón social (desde 1, hasta 2³¹−1) |
| `auditPath` | los hashes hermanos de la hoja hasta la raíz de la razón social (RFC 6962 PATH) |
| `employerIndex`, `tenantLeafCount` | el lugar de la razón social en `employers` y el número de hojas del árbol del tenant (las razones sociales más la cabeza de la bitácora) |
| `tenantPath` | los hashes hermanos de la hoja de la razón social hasta `tenantRoot` |
| `anchorSha256` | el SHA-256 de los bytes del `anchor.json` del día |

La prueba **no lleva raíces**: se leen del `anchor.json`, que va en el paquete, así que una prueba no puede declarar una raíz distinta de la anclada. `anchorSha256` liga la prueba a ese documento exacto.

Si un trabajador tiene hojas bajo dos razones sociales el mismo día, la prueba del paquete es la de la hoja con el `seq` mayor (`SUPUESTO` del ADR).

## 2. Verificar

Con la prueba y los bytes del `anchor.json`, en este orden; la primera falla es el veredicto (`ProofBreak`):

1. `NotCanonical`, `MalformedProof`: la prueba no es su forma canónica, o no es una prueba v1.
2. `AnchorSha256Mismatch`: el SHA-256 del anclaje no es `anchorSha256`. Se compara antes de leer el anclaje.
3. `AnchorNotCanonical`, `MalformedAnchor`: el anclaje no es canónico, o no es un documento v1.
4. `WrongTenant`, `WrongDate`: el tenant o el día no coinciden con los del anclaje.
5. `WrongEmployer`: el elemento `employerIndex` del anclaje no es la razón social de la prueba. `LeafCountMismatch`: ese elemento no tiene `leafCount` hojas.
6. `TenantLeafCountMismatch`: `tenantLeafCount` no es el número de razones sociales más uno.
7. `LeafPathMismatch`: la hoja no sube con `auditPath` a la `root` de su razón social.
8. `TenantPathMismatch`: la hoja de la razón social (`JCS({"employer","leafCount","root"})`) no sube con `tenantPath` a `tenantRoot`.

La prueba no recalcula `tenantRoot` desde todas las razones sociales: eso lo hace la cadena de anclajes.

## 3. Ejemplo resuelto

La prueba del 17 de enero de 2027 de [`vectors/package-v1/proof.json`](../../tests/Jornada.Verifier.Tests/vectors/package-v1/proof.json), sobre el `anchor.json` del ejemplo de [`jornada-anchor/v1`](jornada-anchor-v1.md#5-ejemplo-resuelto):

```json
{"anchorSha256":"58888338af5229ecdf2a983ddae3c24e7a48661739903ba66caf9cc114ce2225","auditPath":[],"date":"2027-01-17","employer":"0193c1c5-0000-7000-8000-000000000001","employerIndex":0,"leaf":{"employee":"0193c1d0-000a-7000-8000-000000000002","entryHash":"122c597083bd438b7f6d72af75d025948899647711b806bdd2cd82fa69713db3","seq":6},"leafCount":1,"leafIndex":0,"tenant":"0193c1c4-1111-7000-8000-000000000001","tenantLeafCount":2,"tenantPath":["1a51ca1a346dbf61e39ef3f894ef98b12f1fe12621bfe9a2eb9dd5cb461b7ea7"],"v":1}
```

1. El SHA-256 de los bytes del anclaje es `58888338…2225`: coincide.
2. La hoja, `SHA-256(0x00 ‖ JCS(leaf))`, es `78e90faf84810da90ec6f2f51dc89861c555d88bf91b503880becb7efee12783`. Con `leafCount` 1 el camino está vacío, y la hoja es la `root` del elemento 0 de `employers`.
3. La hoja de la razón social es `2fce5ec3ef9d7fe6ea849adbea099804cd4be22c9da6d72267dd5b55f5bbab96`. Con `employerIndex` 0 de 2 hojas, su hermano está a la derecha: `SHA-256(0x01 ‖ 2fce5ec3…ab96 ‖ 1a51ca1a…7ea7)` = `3597c4150529373be7dcff954191ea5378ba762033c377d1d1c12e0e854728a0`, el `tenantRoot` del anclaje.

El hermano `1a51ca1a…7ea7` es la hoja de la cabeza de la bitácora, que siempre va al final del árbol del tenant.

## Vectores

- [`vectors/package-v1/proof.json`](../../tests/Jornada.Verifier.Tests/vectors/package-v1/proof.json): las 8 pruebas de los anclajes de `anchor-v1`, con las hojas de su árbol, y 87 casos con su primera ruptura, entre ellos de dos fallas, que fijan el orden.

`python3 -I jornada_ledger_ref.py check-vectors vectors/package-v1` los recalcula (junto con los del manifiesto).

## Implementaciones y decisiones

- C#: [`ProofV1.cs`](../../src/Tools/Jornada.Verifier/ProofV1.cs) y [`MerkleTree.cs`](../../src/Tools/Jornada.Verifier/MerkleTree.cs).
- Python: [`jornada_ledger_ref.py`](../../tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py).
- Decisión: [ADR-IMP-010](../adr/ADR-IMP-010-forma-del-paquete-probatorio.md), punto 2; 05 §5.7.
