# ADR-IMP-002 · Integrity usa los bloques de construcción y la librería Jornada.Verifier

## Contexto

- La fila de `Integrity` en la tabla de 05 §3.4 dice "— (solo `SharedKernel`)" en la columna "Puede consumir contratos de". La regla 1 de la misma sección permite a todo módulo `SharedKernel`, `Application`, `Infrastructure` y los `*.Contracts` de otros módulos, y nada más.
- `src/Modules/README.md` registró un `SUPUESTO:` conservador: `Integrity` no referencia más que `SharedKernel` y su `.Contracts`. Su `PREGUNTA ABIERTA` dejaba la decisión para el primer bloque de `Integrity`.
- Ese bloque es BLK-F1-003. Pide tres cosas que la lectura conservadora no permite:
  - **la transacción del comando.** `IIntegrityLedger.AppendAsync` corre dentro de la transacción del comando que registra el hecho (05 §3.5: el `DbContext` de `Integrity` "se enlista con `Database.UseTransaction`"). Esa conexión compartida y el `TenantDbContext` con RLS viven en `Jornada.Application` (`IUnitOfWork`, `ITenantContext`) y `Jornada.Infrastructure` (`UnitOfWorkConnection`, `TenantDbContext`);
  - **la librería canónica.** 10 BLK-F1-003 dice "librería canónica JCS restringida en `Jornada.Verifier` (sin dependencias de la plataforma; la reutiliza la CLI)", y el prompt de BLK-F1-013 en 10 da por hecho que en `main` ya existen "`IIntegrityLedger.AppendAsync`, canonicalizador JCS en `Jornada.Verifier` (`Jcs.Canonicalize`)". El escritor y el verificador usan, por diseño, la misma implementación;
  - **un solo lugar para la especificación congelada.** `jornada-ledger/v1` queda congelada con el bloque (RT-04). Si el módulo tuviera su propia copia del sobre, de la génesis o del hash, habría dos implementaciones C# que mantener idénticas, y la que escribe no sería la que los vectores dorados prueban.

## Decisión

1. **`Integrity` referencia `Jornada.SharedKernel`, `Jornada.Application` y `Jornada.Infrastructure`**, como cualquier otro módulo (regla 1). La fila "— (solo `SharedKernel`)" se lee como "no consume contratos de ningún módulo", que es lo que dice su columna. `Integrity` sigue sin referenciar el `.Contracts` de ningún módulo, y la tabla de la regla 6 lo comprueba (`ContractWhitelist.Official` no tiene ninguna arista con `Integrity` como consumidor).
2. **El proyecto interno de `Integrity` referencia `src/Tools/Jornada.Verifier`.** Escribe las entradas con `LedgerEntryV1.Canonicalize`, `LedgerV1.Genesis`, `LedgerV1.EntryHash` y `LedgerV1.Fingerprint`, los mismos que verifican la cadena.
   - Es una **excepción a la regla 1** (la otra, con la misma librería, es la del punto 4). Vive en `ArchitectureRules.ModuleLibraries` y vale solo para `Jornada.Modules.Integrity`: ni `Integrity.Contracts`, ni otro módulo, ni otro proyecto de `src/Tools` la usan.
   - `RealSolutionTests` comprueba que la excepción sigue cerrada (un módulo, una librería) y que la librería no referencia ningún proyecto ni ningún ensamblado `Jornada.*`. `LedgerSpecificationTests` ya comprobaba que solo depende del *framework*.
3. **Los módulos que encadenan hechos llegan a `Integrity` solo por el puerto `Integrity.Contracts.Ledger`** (`IIntegrityLedger`, `LedgerFact`, `LedgerReceipt`, `LedgerEntryTypes`): `TimeTracking`, `Compliance` y `Attendance`, como dibuja 05 §3.4. `Organization` ("bitácora") y `Reporting` ("manifiestos") siguen transversales hasta que existan esos contratos (3c y el bloque de manifiestos).

### Ampliación: `Reporting` escribe el paquete probatorio con la misma librería (BLK-F1-030 parte 30d-1)

4. **El proyecto interno de `Reporting` también referencia `src/Tools/Jornada.Verifier`.** Escribe el paquete probatorio de la exportación para la autoridad (05 §5.7, 04 REP-028): el manifiesto (`ManifestV1.Canonicalize`, `jornada-manifest/v1`), las rutas y las líneas de `ledger/` (`PackageV1`) y la firma que le da `IManifestSigner` (`ManifestSignatureV1`, `jornada-signature/v1`), los mismos que verifican el paquete. Es el mismo argumento del punto 2: el escritor y el verificador comparten la implementación de especificaciones congeladas.
   - `ModuleLibraries` tiene ahora dos entradas, `Integrity` y `Reporting`, las dos con `Jornada.Verifier` y nada más; vale solo para `Jornada.Modules.Reporting`, no para `Reporting.Contracts`.
   - La librería sigue sin alcanzar ningún módulo, así que la excepción no abre camino a `Integrity`: lo que `Reporting` lee de `Integrity` sigue pasando solo por `Integrity.Contracts.Ledger` y `Integrity.Contracts.Evidence` (regla 6, `ContractWhitelist`).
   - `RealSolutionTests` exige exactamente esas dos entradas, y `FixtureTests` que `Reporting` sí y `Reporting.Contracts` u otro módulo no.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Copiar en el módulo el sobre, la génesis y el hash | Dos implementaciones C# de una especificación congelada. Los vectores dorados prueban la librería, no la copia, y un desvío de la copia rompería cadenas reales sin que CI lo note (RT-04) |
| Mover JCS y `LedgerV1` a `Jornada.SharedKernel` | La CLI `jornada-verify` se publica como repositorio abierto MIT y sin dependencias de la plataforma (05 §5.7, 10 BLK-F1-031). Si arrastrara el `SharedKernel`, publicaría tipos de la plataforma. La estructura de 05 §3.2 pone la librería en `src/Tools/Jornada.Verifier` |
| Escribir la entrada con SQL (un procedimiento que calcule el hash) | 05 §5.5 calcula la entrada "en la aplicación". SQL Server no tiene JCS, y el hash dejaría de ser el de la librería que verifica |
| No referenciar `Application` ni `Infrastructure` y abrir otra conexión | Rompe "una conexión y una transacción por comando" (05 §3.5). El hecho y su entrada podrían quedar uno sin el otro |

## Consecuencias

- **Positivas:**
  - el escritor y el verificador comparten el código que los vectores dorados y el verificador Python prueban;
  - `Integrity` sigue sin conocer ningún módulo de negocio, y la regla 6 ahora limita a `TimeTracking`, `Compliance` y `Attendance` al puerto `Ledger`.
- **Negativas:**
  - la regla 1 tiene una excepción. Está escrita como dato (`ModuleLibraries`), con una prueba que falla si crece, así que ampliarla exige cambiar esa prueba y este ADR;
  - un cambio en `Jornada.Verifier` recompila el módulo y los hosts. La librería está bajo `CODEOWNERS` (nota de BLK-F1-003, §1).

## Estado

Propuesto, 2026-12-03 (BLK-F1-003 parte 3b-1); ampliado (punto 4) el 2026-12-11 (BLK-F1-030 parte 30d-1). Lo decide el dueño. El cambio a la fila de `Integrity` y a la regla 1 de 05 §3.4 va como propuesta en la nota del bloque (§2), para un PR de documentación.

## Trazabilidad

BLK-F1-003; BLK-F1-030 (parte 30d-1, punto 4); 05 §3.2, §3.4 (reglas 1 y 6, fila de `Integrity`), §3.5, §5.3, §5.5, §5.7; 04 REP-028; 10 BLK-F1-003 y BLK-F1-031; RT-04; TST-044, TST-089.
