# `jornada-audit/v1`: la cadena de la bitácora de auditoría

> **Estado:** versión 1 **pendiente de aprobación del dueño** ([ADR-IMP-003](../adr/ADR-IMP-003-forma-canonica-de-la-bitacora.md), Propuesto). Antes de la primera entrada en producción se puede cambiar sin migrar nada; después, un cambio incompatible es `v:2`.

Cada tenant tiene una sola cadena de auditoría: quién hizo qué, sobre qué entidad y con qué permiso (también el acceso asistido de soporte). Usa **el mismo algoritmo** que [`jornada-ledger/v1`](jornada-ledger-v1.md): la misma forma canónica, `entryHash = SHA-256(prevHash ‖ bytes canónicos)` y las mismas rupturas (`ChainBreak`). Solo cambian la génesis y la entrada.

La bitácora no va hoy en el paquete probatorio. En el paquete aparece su cabeza (`seq` y hash) dentro de cada `anchor.json` ([`jornada-anchor/v1`](jornada-anchor-v1.md)).

## 1. Génesis

`SHA-256(UTF-8("jornada-audit/v1|genesis|" + tenant))`, con el UUID en minúsculas. Nombra la especificación, así que una entrada de la bitácora nunca verifica en una cadena de jornada, ni al revés.

## 2. La entrada

Un objeto con **exactamente** estas once claves (y `actor` y `entity` con exactamente las suyas):

| Clave | Forma |
|---|---|
| `v` | `1` |
| `tenant` | UUID en minúsculas |
| `seq` | entero de 1 a 2⁵³−1 |
| `occurredAt` | instante en UTC con milisegundos, `yyyy-MM-ddTHH:mm:ss.fffZ` |
| `actor` | `{"kind","user","role","supportGrant"}` |
| `actor.kind` | `^[A-Za-z][A-Za-z0-9]{0,15}$`. Hoy `User`, `System`, `Kiosk` o `Support`; el verificador acepta otro |
| `actor.user`, `actor.supportGrant` | UUID en minúsculas o `null` |
| `actor.role` | `^[A-Za-z][A-Za-z0-9]{0,31}$` o `null` |
| `action` | `^[A-Za-z][A-Za-z0-9]{0,63}$` |
| `entity` | `{"type","id"}` |
| `entity.type` | `^[A-Za-z][A-Za-z0-9]{0,63}$` |
| `entity.id` | ASCII imprimible sin espacios, `^[!-~]{1,64}$` |
| `scope` | un objeto o `null`; el verificador no lo interpreta |
| `changes` | un arreglo o `null`; el verificador no lo interpreta |
| `reason` | texto o `null` |
| `ipCommitment` | 64 dígitos hex en minúsculas o `null`. La IP nunca entra a la cadena: solo su compromiso con sal |

## 3. Ejemplo resuelto

De [`vectors/audit-v1/chain.json`](../../tests/Jornada.Verifier.Tests/vectors/audit-v1/chain.json), con el tenant `0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11`. La génesis es el SHA-256 de `jornada-audit/v1|genesis|0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11`:

```text
713ccdb428ddfce0c8afc6c4d25191cec4c12fb0b3cb2f3eac4a5f0c3be5ef91
```

La entrada `seq` 5, un cambio de política hecho por el sistema, tiene estos 379 bytes canónicos:

```json
{"action":"PolicyChanged","actor":{"kind":"System","role":null,"supportGrant":null,"user":null},"changes":[{"after":48,"before":72,"field":"value"}],"entity":{"id":"Punch.offline_window_hours","type":"TenantPolicy"},"ipCommitment":null,"occurredAt":"2027-01-17T06:00:00.004Z","reason":null,"scope":{"level":"Tenant"},"seq":5,"tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","v":1}
```

Con el hash de la entrada 4 como `prevHash`, `d437a1932d2745a8d0dd3a012aaba6d26adb1eca80310918c704e2b6f04617c0`, su hash es la cabeza de la bitácora del vector:

```text
10396c6bb01f9629ba52bdb8b77ad22aa01a3849249da7f79685fb948215d636
```

## 4. Verificar

Igual que una cadena de jornada (sección 5 de [`jornada-ledger/v1`](jornada-ledger-v1.md)): `SeqGap`, `PrevHashMismatch`, `EntryHashMismatch`, `NotCanonical`, `MalformedEntry`, `WrongChain` (otro tenant), `SeqMismatch` y `HeadMismatch`. Una purga que conserva la cabeza anclada se verifica como rango: desde un `seq` con el hash de la entrada anterior.

## Vectores

- [`vectors/audit-v1/chain.json`](../../tests/Jornada.Verifier.Tests/vectors/audit-v1/chain.json): una bitácora de 5 entradas con génesis, bytes y hashes.
- [`vectors/audit-v1/broken.json`](../../tests/Jornada.Verifier.Tests/vectors/audit-v1/broken.json): 47 casos (rupturas, sobres inválidos, la bitácora intacta, un rango y la bitácora sin cabeza).

`python3 -I jornada_ledger_ref.py check-vectors vectors/audit-v1` los recalcula.

## Implementaciones y decisiones

- C#: [`AuditEntryV1.cs`](../../src/Tools/Jornada.Verifier/AuditEntryV1.cs) y el recorrido de [`ChainVerifier.cs`](../../src/Tools/Jornada.Verifier/ChainVerifier.cs).
- Python: [`jornada_ledger_ref.py`](../../tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py).
- Decisión: [ADR-IMP-003](../adr/ADR-IMP-003-forma-canonica-de-la-bitacora.md); 05 §5.2 ("mismo algoritmo").
