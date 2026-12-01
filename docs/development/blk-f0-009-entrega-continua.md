# BLK-F0-009 · Entrega continua del backend

Plan: [10 §3.1, BLK-F0-009](../normative/v0.4/specs/10-plan-de-implementacion.md). Implementa ADR-016, 05 §18.4 y §3.4.1, SEC-050 y SEC-053.

"Terminado cuando" (10):
- un merge despliega a `dev` sin intervención;
- una migración con `DropColumn` es marcada y bloqueada;
- los *smoke tests* pasan;
- el *swap* inverso está probado;
- `license-watch.yml` abre un *issue* cuando la licencia de una dependencia de prueba cambia a una no permitida.

El bloque depende de BLK-F0-008 (IaC y entornos), que necesita la suscripción de Azure del dueño. Por eso se construye por partes, y lo que no depende de Azure va primero.

## 1. Estado por parte

| Parte | Qué | Estado |
|---|---|---|
| `license-watch.yml` | Revisión semanal de cambios de licencia de las dependencias directas (05 §3.4.1, D52), con `tools/license_watch.py` y sus pruebas | En `main` (Eduard0corona/ChecadorDigital#12, Eduard0corona/ChecadorDigital#13, con su documentación en Eduard0corona/ChecadorDigital#15) |
| 9a | *Gate* expand/contract de las migraciones (`tools/check_expand_contract.py`) | Este PR |
| 9b | `cd-backend.yml`: imágenes con `dotnet publish -t:PublishContainer`, Trivy, ACR, *slot* de staging, `Jornada.DbMigrator` con `jornada_migrator`, *smoke tests*, *swap* y *swap* inverso | **Bloqueada** por BLK-F0-008: necesita ACR, App Service con *slots*, Azure SQL y credenciales OIDC por entorno |

## 2. Parte 9a: *gate* expand/contract

- **Regla** (ADR-016 punto 5, 06 §9.1, 11 §5.5): las migraciones corren antes del *swap* (05 §18.4), así que el código N-1 sigue en línea contra el esquema nuevo. Toda migración nueva es aditiva, y los borrados van en una versión posterior.
- **Qué marca** en el `Up()` de cada migración nueva:
  - `DropColumn`, `DropTable`, `DropSchema` y `DropSequence`;
  - `RenameColumn`, `RenameTable` y `RenameSequence`;
  - los cambios de tipo, salvo ensanchar `varchar`, `nvarchar` o `varbinary`;
  - volver `NOT NULL` una columna que admitía nulos;
  - un `AddColumn` `NOT NULL` sin valor por defecto;
  - `Sql(...)` con DDL destructivo;
  - un `Sql(...)` que no se puede leer.

  Además, una migración ya fusionada no se edita, no se borra y no se renombra. Detalle completo en [`tools/README.md`](../../tools/README.md#check_expand_contractpy).
- **PR contract**: la migración que borra declara `// expand-contract: contract after <MigrationId>: <motivo>`, donde `<MigrationId>` es una migración anterior de la misma carpeta que ya está en `main`.
  - La declaración sola no basta. El gate lee el `ModelSnapshot` de esa carpeta en la base, que es lo que mapea el código N-1, y cada operación del contract debe quedar fuera de él. Por ejemplo, la columna que se borra ya no se mapea, y la que se vuelve `NOT NULL` ya se mapea como obligatoria.
  - Tampoco debe nombrarlo el SQL escrito a mano de la base: los literales de cadena del C# de `src/` fuera de las migraciones (las clases `*Reader`, 05 §3.4 regla 5) y los `.sql` de `db/`. Por ejemplo, `OutboxReader` escribe `LastError` sin pasar por EF.
  - Así, el PR que quita la propiedad del modelo y el que borra la columna no pueden ser el mismo.
  - Un `Sql(...)` destructivo nunca pasa como contract: se usa la operación de EF, que sí se puede comprobar.
  - Era el MAJOR de la revisión de Eduard0corona/ChecadorDigital#83: antes bastaba citar cualquier migración fusionada.
- **En CI**: es un paso del job `conventions` de `CI Guards`. Ese job ya es un *check* requerido de `main` y ya trae el historial completo (`fetch-depth: 0`), así que el *gate* bloquea sin cambiar la protección de la rama.
- **Lee el C#, no lo compila**: un *lexer* mínimo separa comentarios, cadenas (normales, *verbatim*, crudas e interpoladas) y código. Por eso una operación dentro de un comentario o de una cadena no cuenta, y `Down()` nunca se revisa.

### Decisiones y `SUPUESTO:`

- **Volver `NOT NULL` una columna se marca aunque tenga valor por defecto.** 11 §5.5 dice "`NOT NULL` sin valor por defecto", y eso aplica tal cual a `AddColumn`. En `AlterColumn`, en cambio, el código N-1 todavía mapea la propiedad como anulable y EF escribe todas las columnas que mapea: manda `NULL` explícito, y el valor por defecto de SQL no aplica.
- **Ensanchar `varchar`, `nvarchar` o `varbinary` no se marca.** Lo que escribe el código N-1 sigue cabiendo. `char` y `nchar` sí se marcan, porque cambia el relleno. Cualquier otro cambio de tipo se marca, también uno de precisión.
- **Se marcan también `RenameTable`, `DropSchema`, `DropSequence` y `RenameSequence`.** No están en la lista de 11 §5.5, pero rompen al código N-1 igual que `RenameColumn` y `DropTable`.
- **Un `DROP INDEX`, un `DropForeignKey` o un `DropCheckConstraint` no se marcan.** Aflojan el esquema, y el código N-1 sigue funcionando.
- **`SUPUESTO:` cada versión de `main` se despliega en orden en cada entorno.** Así, la migración que cita un contract ya corrió con la versión anterior. 9b debe sostenerlo: nunca promover a un entorno una versión con contract sin haber desplegado antes la que la precede.
- **Evidencia sobre lo que ya está en `main`**: de las 8 migraciones fusionadas, el *gate* habría marcado solo `20261129220929_OutboxInstantPrecision` (`datetime2` → `datetime2(3)`, un cambio de precisión). Una prueba lo fija. Esa migración se fusionó antes de que existiera un entorno desplegado.

### Pruebas y evidencia

| Comando | Resultado |
|---|---|
| `python3 -m unittest discover -s tools/tests -p "test_check_expand_contract.py"` | 57 pruebas. Entre ellas, `test_a_migration_with_drop_column_is_flagged_and_blocks`, que es el "Terminado cuando", y `test_a_contract_in_the_same_pr_that_stops_using_the_column_fails`, el caso de la revisión |
| Pruebas de mutación del *gate* (78 mutantes: cada regla, el *lexer*, el receptor de `Up`, las condiciones del contract, el modelo de la base, el SQL escrito a mano, las migraciones fuera de su lugar y la edición de migraciones fusionadas) | Las pruebas matan 76; los otros 2 son equivalentes (con un solo `ToTable` por entidad, da igual qué bloque gane) |
| `python3 -m unittest discover -s tools/tests -p "test_*.py"` | Todas las autopruebas de `tools/` pasan |

## 3. Lo que falta y quién lo desbloquea

- **9b** necesita lo de BLK-F0-008:
  - la suscripción `sub-jornada-nonprod`;
  - credenciales federadas OIDC de GitHub por entorno;
  - ACR, App Service con *slots* y Azure SQL desplegados por `cd-infra.yml`.
- **Las *artifact attestations* (05 §18.4) no están disponibles en un repositorio privado de cuenta personal** ([`ajustes-del-repositorio.md`](ajustes-del-repositorio.md) §0). Sin ellas, 9b firmaría las imágenes de otra forma o las omitiría con una excepción documentada. Lo decide el dueño junto con la opción A, B o C de ese documento.
