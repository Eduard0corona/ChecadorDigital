"""Autopruebas de tools/check_expand_contract.py (expand/contract de migraciones, BLK-F0-009, 11 §5.5)."""
import os
import subprocess
import textwrap
import unittest

from _support import REPO_ROOT, TempRepoTestCase, load_tool, run_tool, write

tool = load_tool("check_expand_contract.py")

GIT_ENV = {
    **os.environ,
    "GIT_AUTHOR_NAME": "Test", "GIT_AUTHOR_EMAIL": "test@example.invalid",
    "GIT_COMMITTER_NAME": "Test", "GIT_COMMITTER_EMAIL": "test@example.invalid",
    "GIT_CONFIG_GLOBAL": os.devnull, "GIT_CONFIG_SYSTEM": os.devnull, "GIT_CONFIG_NOSYSTEM": "1",
}


def migration(up: str, down: str = "", name: str = "Change", header: str = "") -> str:
    """Una migración de EF Core como las que genera `dotnet ef migrations add`, con el cuerpo de Up y Down dados."""
    indent = " " * 12
    return (
        "﻿using System;\nusing Microsoft.EntityFrameworkCore.Migrations;\n\n#nullable disable\n\n"
        "namespace Jornada.Modules.Sample.Persistence.Migrations\n{\n"
        f"{header}"
        f"    public partial class {name} : Migration\n    {{\n"
        "        protected override void Up(MigrationBuilder migrationBuilder)\n        {\n"
        f"{textwrap.indent(textwrap.dedent(up).strip(), indent)}\n"
        "        }\n\n"
        "        protected override void Down(MigrationBuilder migrationBuilder)\n        {\n"
        f"{textwrap.indent(textwrap.dedent(down).strip(), indent)}\n"
        "        }\n    }\n}\n"
    )


def ops(up: str, down: str = "") -> list[str]:
    found, _ = tool.operations(migration(up, down))
    return [operation.what for operation in found]


DROP_COLUMN = """
migrationBuilder.DropColumn(
    name: "Legacy",
    schema: "sample",
    table: "Thing");
"""

ADDITIVE = """
migrationBuilder.EnsureSchema(name: "sample");

migrationBuilder.CreateTable(
    name: "Thing",
    schema: "sample",
    columns: table => new
    {
        Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
        Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
    },
    constraints: table =>
    {
        table.PrimaryKey("PK_Thing", x => x.Id);
    });

migrationBuilder.AddColumn<string>(
    name: "Note",
    schema: "sample",
    table: "Other",
    type: "nvarchar(max)",
    nullable: true);

migrationBuilder.CreateIndex(
    name: "IX_Thing_Name",
    schema: "sample",
    table: "Thing",
    column: "Name");

migrationBuilder.DropIndex(name: "IX_Old", schema: "sample", table: "Other");
migrationBuilder.DropForeignKey(name: "FK_Old", schema: "sample", table: "Other");
"""


class OperationTests(unittest.TestCase):
    def test_drops_and_renames_in_up_are_flagged(self):
        for call in ("DropColumn", "DropTable", "DropSchema", "DropSequence", "RenameColumn", "RenameTable", "RenameSequence"):
            with self.subTest(call=call):
                self.assertEqual(ops(f'migrationBuilder.{call}(name: "X", schema: "sample");'), [call])

    def test_the_line_of_the_operation_is_reported(self):
        found, _ = tool.operations(migration(DROP_COLUMN))
        source = migration(DROP_COLUMN).splitlines()
        self.assertIn("migrationBuilder.DropColumn(", source[found[0].line - 1])

    def test_down_is_never_checked(self):
        self.assertEqual(ops(ADDITIVE, down='migrationBuilder.DropTable(name: "Thing", schema: "sample");' + DROP_COLUMN), [])

    def test_additive_operations_pass(self):
        self.assertEqual(ops(ADDITIVE), [])

    def test_text_in_comments_and_strings_is_not_an_operation(self):
        up = """
        // migrationBuilder.DropColumn(name: "Legacy", table: "Thing");
        /* migrationBuilder.DropTable(name: "Thing"); */
        migrationBuilder.InsertData(table: "Note", column: "Text", value: "migrationBuilder.DropTable(\\"Thing\\")");
        migrationBuilder.InsertData(table: "Note", column: "Text", value: @"migrationBuilder.DropTable(""Thing"")");
        """
        self.assertEqual(ops(up), [])

    def test_another_receiver_is_not_the_migration_builder(self):
        self.assertEqual(ops('helper.DropColumn(name: "Legacy");'), [])

    def test_the_parameter_name_of_up_is_the_receiver(self):
        source = migration(DROP_COLUMN).replace("migrationBuilder", "mb")
        found, _ = tool.operations(source)
        self.assertEqual([operation.what for operation in found], ["DropColumn"])

    def test_a_type_change_is_flagged(self):
        up = """
        migrationBuilder.AlterColumn<DateTime>(
            name: "AvailableAtUtc", schema: "outbox", table: "OutboxMessage",
            type: "datetime2(3)", precision: 3, nullable: false,
            oldClrType: typeof(DateTime), oldType: "datetime2");
        """
        [what] = ops(up)
        self.assertIn("cambio de tipo", what)
        self.assertIn("datetime2 → datetime2(3)", what)

    def test_a_change_of_clr_type_is_flagged(self):
        up = """
        migrationBuilder.AlterColumn<long>(
            name: "Count", table: "Thing", type: "bigint", nullable: false,
            oldClrType: typeof(int), oldType: "int");
        """
        [what] = ops(up)
        self.assertIn("tipo CLR int → long", what)

    def test_widening_a_variable_length_column_passes(self):
        cases = [
            ('type: "nvarchar(200)", maxLength: 200', 'oldType: "nvarchar(100)", oldMaxLength: 100'),
            ('type: "nvarchar(max)"', 'oldType: "nvarchar(100)", oldMaxLength: 100'),
            ('type: "varbinary(64)", maxLength: 64', 'oldType: "varbinary(32)", oldMaxLength: 32'),
            ("maxLength: 300", "oldMaxLength: 200"),
        ]
        for new, old in cases:
            with self.subTest(new=new):
                up = f'migrationBuilder.AlterColumn<string>(name: "Name", table: "Thing", {new}, nullable: false, oldClrType: typeof(string), {old});'
                self.assertEqual(ops(up), [])

    def test_narrowing_or_changing_the_kind_of_text_is_flagged(self):
        cases = [
            ('type: "nvarchar(50)", maxLength: 50', 'oldType: "nvarchar(100)", oldMaxLength: 100'),
            ('type: "nvarchar(50)"', 'oldType: "nvarchar(100)"'),
            ('type: "nvarchar(200)", maxLength: 200', 'oldType: "varchar(100)", oldMaxLength: 100'),
            ('type: "nchar(20)", maxLength: 20', 'oldType: "nchar(10)", oldMaxLength: 10'),
            ('type: "nvarchar(100)", maxLength: 100', 'oldType: "nvarchar(max)"'),
            ("maxLength: 100", "oldMaxLength: 200"),
            ('type: "nvarchar(200)", maxLength: 200, unicode: false', 'oldType: "nvarchar(100)", oldMaxLength: 100'),
        ]
        for new, old in cases:
            with self.subTest(new=new, old=old):
                up = f'migrationBuilder.AlterColumn<string>(name: "Name", table: "Thing", {new}, nullable: false, oldClrType: typeof(string), {old});'
                [what] = ops(up)
                self.assertIn("cambio de tipo", what)

    def test_making_a_column_computed_or_stored_or_the_opposite_is_a_type_change(self):
        """The seventh review of Eduard0corona/ChecadorDigital#83: EF does it with DROP COLUMN + ADD."""
        for new, old in (
            ('computedColumnSql: "[A] + [B]"', ""),
            ("", 'oldComputedColumnSql: "[A] + [B]"'),
            ('computedColumnSql: "[A] + [B]", stored: true', 'oldComputedColumnSql: "[A] + [B]"'),
        ):
            with self.subTest(new=new, old=old):
                extra_new = f"{new}, " if new else ""
                extra_old = f", {old}" if old else ""
                up = f'migrationBuilder.AlterColumn<int>(name: "Total", table: "Thing", type: "int", {extra_new}nullable: false, oldClrType: typeof(int), oldType: "int"{extra_old});'
                [what] = ops(up)
                self.assertIn("cambio de tipo", what)

    def test_an_unreadable_length_or_type_is_never_widening(self):
        """The seventh review of Eduard0corona/ChecadorDigital#83: a constant could narrow the column."""
        for new, old in (
            ("maxLength: Limits.Short", "oldMaxLength: 200"),
            ('type: Types.Short, maxLength: 300', 'oldType: "nvarchar(200)", oldMaxLength: 200'),
            ("type: Types.Short", "oldType: Types.Long"),
        ):
            with self.subTest(new=new):
                up = f'migrationBuilder.AlterColumn<string>(name: "Name", table: "Thing", {new}, nullable: false, oldClrType: typeof(string), {old});'
                [what] = ops(up)
                self.assertIn("cambio de tipo", what)
        same = 'migrationBuilder.AlterColumn<string>(name: "Name", table: "Thing", type: Types.Short, nullable: true, oldClrType: typeof(string), oldType: Types.Short, oldNullable: false);'
        self.assertEqual(ops(same), [])

    def test_clr_aliases_and_nullable_markers_are_the_same_type(self):
        up = """
        migrationBuilder.AlterColumn<String>(
            name: "Name", table: "Thing", type: "nvarchar(200)", nullable: true,
            oldClrType: typeof(System.String), oldType: "nvarchar(200)", oldNullable: true, comment: "texto nuevo");

        migrationBuilder.AlterColumn<int?>(
            name: "Count", table: "Thing", type: "int", nullable: true,
            oldClrType: typeof(System.Int32), oldType: "int", oldNullable: true);
        """
        self.assertEqual(ops(up), [])

    def test_making_a_column_not_null_is_flagged_even_with_a_default(self):
        up = """
        migrationBuilder.AlterColumn<string>(
            name: "Name", table: "Thing", type: "nvarchar(200)", nullable: false, defaultValue: "",
            oldClrType: typeof(string), oldType: "nvarchar(200)", oldNullable: true);
        """
        [what] = ops(up)
        self.assertIn("NOT NULL", what)

    def test_making_a_column_nullable_passes(self):
        up = """
        migrationBuilder.AlterColumn<string>(
            name: "Name", table: "Thing", type: "nvarchar(200)", nullable: true,
            oldClrType: typeof(string), oldType: "nvarchar(200)");
        """
        self.assertEqual(ops(up), [])

    def test_a_not_null_column_without_a_default_is_flagged(self):
        for nullable in ("nullable: false, ", ""):
            with self.subTest(nullable=nullable):
                up = f'migrationBuilder.AddColumn<int>(name: "Count", table: "Thing", type: "int", {nullable}comment: "x");'
                self.assertEqual(ops(up), ["AddColumn NOT NULL sin valor por defecto"])
        for empty in ("defaultValue: null", "defaultValueSql: null", "computedColumnSql: null"):
            with self.subTest(empty=empty):
                up = f'migrationBuilder.AddColumn<string>(name: "Code", table: "Thing", type: "nvarchar(10)", nullable: false, {empty});'
                self.assertEqual(ops(up), ["AddColumn NOT NULL sin valor por defecto"])

    def test_a_not_null_column_with_a_default_passes(self):
        for extra in (
            'defaultValue: 0',
            'defaultValue: ""',
            'defaultValueSql: "SYSUTCDATETIME()"',
            'computedColumnSql: "[A] + [B]"',
            'rowVersion: true',
        ):
            with self.subTest(extra=extra):
                up = f'migrationBuilder.AddColumn<int>(name: "Count", table: "Thing", type: "int", nullable: false, {extra});'
                self.assertEqual(ops(up), [])
        identity = """
        migrationBuilder.AddColumn<long>(name: "Seq", table: "Thing", type: "bigint", nullable: false)
            .Annotation("SqlServer:Identity", "1, 1");
        """
        self.assertEqual(ops(identity), [])

    def test_destructive_sql_is_flagged(self):
        cases = [
            'migrationBuilder.Sql("DROP TABLE [sample].[Thing]");',
            'migrationBuilder.Sql("ALTER TABLE [sample].[Thing] DROP COLUMN [Legacy]");',
            'migrationBuilder.Sql("ALTER TABLE [sample].[Thing] ALTER COLUMN [Name] nvarchar(10) NOT NULL");',
            'migrationBuilder.Sql("EXEC sp_rename \'sample.Thing.Old\', \'New\', \'COLUMN\'");',
            'migrationBuilder.Sql(@"drop view [sample].[ThingView]");',
            'migrationBuilder.Sql(@"EXEC sp_executesql N""DROP TABLE [sample].[Thing]""");',
            'migrationBuilder.Sql("""\n    DROP FUNCTION [sample].[Fn];\n    """);',
            'migrationBuilder.Sql(sql: "DROP SCHEMA [old]");',
            'migrationBuilder.Sql("SELECT 1; " + "DROP SEQUENCE [sample].[Seq]");',
            # The seventh review of Eduard0corona/ChecadorDigital#83.
            'migrationBuilder.Sql("ALTER TABLE [sample].[Thing] DROP CONSTRAINT [CK_Thing], COLUMN [Legacy]");',
            'migrationBuilder.Sql("ALTER SCHEMA [archive] TRANSFER [sample].[Thing]");',
        ]
        for case in cases:
            with self.subTest(case=case):
                [what] = ops(case)
                self.assertTrue(what.startswith("Sql(...) con "), what)

    def test_additive_sql_passes(self):
        cases = [
            'migrationBuilder.Sql("CREATE OR ALTER VIEW [sample].[ThingView] AS SELECT 1 AS One");',
            'migrationBuilder.Sql("UPDATE [sample].[Thing] SET [Note] = N\'\' WHERE [Note] IS NULL");',
            'migrationBuilder.Sql("DROP INDEX [IX_Old] ON [sample].[Thing]");',
            "migrationBuilder.Sql(\"ALTER TABLE [sample].[Thing] DROP CONSTRAINT [CK_Thing]; EXEC sp_addextendedproperty 'MS_Description', 'Nota', 'SCHEMA', 'sample', 'TABLE', 'Thing', 'COLUMN', 'Name'\");",
        ]
        for case in cases:
            with self.subTest(case=case):
                self.assertEqual(ops(case), [])

    def test_sql_that_is_not_a_literal_cannot_be_verified(self):
        for case in ("migrationBuilder.Sql(Scripts.Cleanup);", 'migrationBuilder.Sql("DROP " + kind);'):
            with self.subTest(case=case):
                found, _ = tool.operations(migration(case))
                [operation] = found
                self.assertIn("NO VERIFICABLE", operation.why)

    def test_an_interpolated_literal_with_holes_cannot_be_verified(self):
        for case in (
            'migrationBuilder.Sql($"{Scripts.Cleanup}");',
            'migrationBuilder.Sql($"DROP {kind} [sample].[Legacy]");',
            'migrationBuilder.Sql($@"DROP TABLE [sample].[{name}]");',
            'migrationBuilder.Sql($$"""DROP TABLE [sample].[{{name}}]""");',
        ):
            with self.subTest(case=case):
                found, _ = tool.operations(migration(case))
                [operation] = found
                self.assertIn("NO VERIFICABLE", operation.why)

    def test_an_interpolated_literal_without_holes_is_a_literal(self):
        self.assertEqual(ops("migrationBuilder.Sql($\"SELECT '{{literal}}' AS Text\");"), [])
        self.assertEqual(ops('migrationBuilder.Sql($"DROP TABLE [sample].[Legacy]");'), ["Sql(...) con DROP"])

    def test_a_use_of_the_builder_the_gate_cannot_follow_cannot_be_verified(self):
        """The third review of Eduard0corona/ChecadorDigital#83: an alias, `?.` or the builder as an argument hide the operations."""
        for up in (
            'var mb = migrationBuilder;\nmb.DropColumn(name: "Legacy", table: "Thing");',
            'migrationBuilder?.DropColumn(name: "Legacy", table: "Thing");',
            "Cleanup(migrationBuilder);",
        ):
            with self.subTest(up=up):
                found, _ = tool.operations(migration(up))
                self.assertTrue(any("NO VERIFICABLE: el MigrationBuilder" in operation.why for operation in found), found)

    def test_every_method_with_the_builder_but_down_is_reviewed(self):
        """The sixth review of Eduard0corona/ChecadorDigital#83: a first `Up` that does nothing must not hide the real one."""
        noop_first = (
            "internal static class Noop\n{\n    public static void Up(MigrationBuilder b) { }\n}\n\n"
            + migration(DROP_COLUMN)
        )
        helper = migration(ADDITIVE).replace(
            "        protected override void Down(",
            '        private static void Cleanup(MigrationBuilder b)\n        {\n            b.DropTable(name: "Thing");\n        }\n\n'
            "        protected override void Down(",
        )
        expression = migration("").replace(
            "        protected override void Up(MigrationBuilder migrationBuilder)\n        {\n\n        }",
            '        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(name: "Thing");',
        )
        self.assertIn("=> migrationBuilder.DropTable", expression)
        for name, source, expected in (("noop", noop_first, "DropColumn"), ("helper", helper, "DropTable"), ("=>", expression, "DropTable")):
            with self.subTest(name=name):
                found, _ = tool.operations(source)
                self.assertEqual([operation.what for operation in found], [expected])

    def test_an_extension_of_the_builder_cannot_hide_operations(self):
        """The eighth review of Eduard0corona/ChecadorDigital#83: `migrationBuilder.DropLegacy()` with `this MigrationBuilder b`."""
        extension = (
            "internal static class Cleanup\n{\n"
            '    public static void DropLegacy(this MigrationBuilder b) => b.DropColumn(name: "Legacy", table: "Thing", schema: "sample");\n'
            "}\n\n" + migration("migrationBuilder.DropLegacy();")
        )
        found, _ = tool.operations(extension)
        whats = [operation.what for operation in found]
        self.assertIn("migrationBuilder.DropLegacy(...)", whats)
        self.assertIn("DropColumn", whats, "the extension in the same file is reviewed too")
        for up in ('migrationBuilder.Cleanup("Thing");', 'migrationBuilder.DropLegacy<string>();'):
            with self.subTest(up=up):
                found, _ = tool.operations(migration(up))
                self.assertTrue(any("no es una operación de MigrationBuilder" in operation.why for operation in found), found)
        qualified = migration("").replace(
            "protected override void Up(MigrationBuilder migrationBuilder)\n        {\n",
            'protected override void Up(Microsoft.EntityFrameworkCore.Migrations.MigrationBuilder migrationBuilder)\n        {\n'
            '            migrationBuilder.DropTable(name: "Thing");\n',
        )
        self.assertEqual([operation.what for operation in tool.operations(qualified)[0]], ["DropTable"])

    def test_the_operations_and_the_provider_check_of_ef_pass(self):
        up = """
        if (migrationBuilder.IsSqlServer())
        {
            migrationBuilder.InsertData(table: "Thing", columns: new[] { "Id" }, values: new object[] { 1 });
            migrationBuilder.RenameIndex(name: "IX_A", table: "Thing", newName: "IX_B");
        }
        """
        self.assertEqual(ops(up), [])

    def test_a_file_without_up_cannot_be_verified(self):
        found, _ = tool.operations("public partial class Nothing : Migration { }")
        [operation] = found
        self.assertIn("NO VERIFICABLE", operation.why)

    def test_the_contract_declaration_is_read_from_a_line_comment(self):
        header = "    // expand-contract: contract after 20261201171012_StopUsingLegacy: Legacy dejó de leerse en la versión anterior\n"
        _, marker = tool.operations(migration(DROP_COLUMN, header=header))
        match = tool.CONTRACT_RE.match(marker)
        self.assertEqual(match.group("id"), "20261201171012_StopUsingLegacy")
        _, none = tool.operations(migration(DROP_COLUMN))
        self.assertIsNone(none)

    def test_the_real_migrations_of_the_repository(self):
        """The migrations merged before this gate: all additive except OutboxInstantPrecision (datetime2 → datetime2(3))."""
        migrations = sorted(
            path for path in REPO_ROOT.glob("src/**/Migrations/*.cs")
            if tool.MIGRATION_PATH_RE.match(path.relative_to(REPO_ROOT).as_posix()) and not path.name.endswith(".Designer.cs")
        )
        self.assertGreaterEqual(len(migrations), 8)
        flagged = {}
        for path in migrations:
            found, _ = tool.operations(path.read_text(encoding="utf-8-sig"))
            if found:
                flagged[path.name] = found
        self.assertEqual(sorted(flagged), ["20261129220929_OutboxInstantPrecision.cs"])
        self.assertTrue(all("cambio de tipo" in operation.what for operation in flagged["20261129220929_OutboxInstantPrecision.cs"]))


def snapshot(*entities: str, default_schema: str = "sample") -> str:
    """Un ModelSnapshot de EF Core como el que genera `dotnet ef migrations add`, con los bloques de entidad dados."""
    body = "\n\n".join(textwrap.indent(textwrap.dedent(entity).strip(), " " * 12) for entity in entities)
    return (
        "﻿// <auto-generated />\nusing System;\nusing Microsoft.EntityFrameworkCore;\n\n#nullable disable\n\n"
        "namespace Jornada.Modules.Sample.Persistence.Migrations\n{\n"
        "    partial class SampleDbContextModelSnapshot : ModelSnapshot\n    {\n"
        "        protected override void BuildModel(ModelBuilder modelBuilder)\n        {\n"
        f'            modelBuilder\n                .HasDefaultSchema("{default_schema}")\n'
        '                .HasAnnotation("ProductVersion", "10.0.15");\n\n'
        f"{body}\n"
        "        }\n    }\n}\n"
    )


THING = """
modelBuilder.Entity("Jornada.Modules.Sample.Thing", b =>
    {
        b.Property<Guid>("Id")
            .HasColumnType("uniqueidentifier");

        b.Property<string>("Name")
            .IsRequired()
            .HasMaxLength(200)
            .HasColumnType("nvarchar(200)");

        b.Property<string>("Note")
            .HasColumnType("nvarchar(max)");

        b.Property<DateTime?>("SeenAtUtc")
            .HasPrecision(3)
            .HasColumnType("datetime2(3)");

        b.HasKey("Id");

        b.ToTable("Thing", "sample");
    });
"""
LEGACY = """
        b.Property<string>("Legacy")
            .HasColumnName("LegacyCode")
            .HasColumnType("nvarchar(50)");

"""
THING_WITH_LEGACY = THING.replace('        b.HasKey("Id");', LEGACY.strip("\n") + '\n\n        b.HasKey("Id");')


class ModelTests(unittest.TestCase):
    def test_the_real_snapshot_of_the_outbox(self):
        source = (REPO_ROOT / "src/BuildingBlocks/Jornada.Infrastructure/Outbox/Migrations/OutboxDbContextModelSnapshot.cs").read_text(encoding="utf-8-sig")
        model = tool.read_model(source)
        self.assertEqual(model.default_schema, "outbox")
        available = model.column(None, "OutboxMessage", "AvailableAtUtc")
        self.assertEqual((available.column_type, available.required), ("datetime2(3)", True))
        processed = model.column("outbox", "OutboxMessage", "ProcessedAtUtc")
        self.assertEqual((processed.column_type, processed.required), ("datetime2(3)", False))
        self.assertTrue(model.column("outbox", "OutboxMessage", "PayloadJson").required)
        self.assertFalse(model.column("outbox", "OutboxMessage", "LastError").required)
        self.assertTrue(model.column("outbox", "InboxMessage", "ProcessedAtUtc").required)
        self.assertIsNone(model.column("outbox", "OutboxMessage", "Nothing"))
        self.assertTrue(model.has_table("OUTBOX", "outboxmessage"))
        self.assertFalse(model.has_table("outbox", "Nothing"))

    def test_column_names_types_and_requiredness(self):
        model = tool.read_model(snapshot(THING_WITH_LEGACY))
        self.assertIsNotNone(model.column("sample", "Thing", "LegacyCode"))
        self.assertIsNone(model.column("sample", "Thing", "Legacy"), "HasColumnName names the column")
        self.assertEqual(model.column("sample", "Thing", "Name"), tool.MappedColumn("string", "nvarchar(200)", True))
        self.assertFalse(model.column("sample", "Thing", "Note").required)
        self.assertFalse(model.column("sample", "Thing", "SeenAtUtc").required)

    def test_derived_types_relationship_blocks_and_owned_columns_map_to_their_table(self):
        derived = """
        modelBuilder.Entity("Jornada.Modules.Sample.SpecialThing", b =>
            {
                b.HasBaseType("Jornada.Modules.Sample.Thing");

                b.Property<int>("Level")
                    .HasColumnType("int");
            });
        """
        relationship = """
        modelBuilder.Entity("Jornada.Modules.Sample.Thing", b =>
            {
                b.OwnsOne("Jornada.Modules.Sample.Address", "Address", b1 =>
                    {
                        b1.Property<string>("Street")
                            .HasColumnType("nvarchar(100)");
                    });
            });
        """
        model = tool.read_model(snapshot(THING, derived, relationship))
        self.assertIsNotNone(model.column("sample", "Thing", "Level"))
        self.assertIsNotNone(model.column("sample", "Thing", "Address_Street"))
        self.assertEqual(model.loose, {})

    def test_an_owned_table_never_becomes_the_table_of_its_owner_or_of_a_derived_type(self):
        """The second review of Eduard0corona/ChecadorDigital#83: a nested `b1.ToTable` is the table of the owned type only."""
        derived = """
        modelBuilder.Entity("Jornada.Modules.Sample.SpecialThing", b =>
            {
                b.HasBaseType("Jornada.Modules.Sample.Thing");

                b.Property<int>("Level")
                    .HasColumnType("int");
            });
        """
        owned_many = """
        modelBuilder.Entity("Jornada.Modules.Sample.Thing", b =>
            {
                b.OwnsMany("Jornada.Modules.Sample.Item", "Items", b1 =>
                    {
                        b1.Property<int>("Quantity")
                            .HasColumnType("int");

                        b1.ToTable("ThingItems", "sample");
                    });
            });
        """
        for order in ((THING, derived, owned_many), (owned_many, derived, THING)):
            with self.subTest(first=order[0][:60]):
                model = tool.read_model(snapshot(*order))
                self.assertIsNotNone(model.column("sample", "Thing", "Level"))
                self.assertIsNotNone(model.column("sample", "ThingItems", "Quantity"))
                self.assertIsNone(model.column("sample", "Thing", "Quantity"))
                self.assertIsNone(model.column("sample", "ThingItems", "Level"))
                self.assertIsNone(model.column("sample", "ThingItems", "Name"))
                self.assertTrue(model.has_table("sample", "ThingItems"))

    def test_json_primitive_and_complex_columns_are_mapped(self):
        """The seventh review of Eduard0corona/ChecadorDigital#83: columns that do not come from Property<T>()."""
        identity = (REPO_ROOT / "src/BuildingBlocks/Jornada.Infrastructure/Identity/Migrations/JornadaIdentityDbContextModelSnapshot.cs").read_text(encoding="utf-8-sig")
        model = tool.read_model(identity)
        self.assertIsNotNone(model.column("identity", "UserPasskey", "Data"), "ToJson(\"Data\")")
        self.assertIsNotNone(model.column("identity", "UserPasskey", "Transports"), "PrimitiveCollection<T>")
        self.assertEqual(model.unread, {})
        complex_and_json = """
        modelBuilder.Entity("Jornada.Modules.Sample.Thing", b =>
            {
                b.ComplexProperty<Dictionary<string, object>>("Address", "Jornada.Modules.Sample.Thing.Address#Address", b1 =>
                    {
                        b1.Property<string>("Street")
                            .HasColumnType("nvarchar(100)");
                    });

                b.OwnsOne("Jornada.Modules.Sample.Settings", "Settings", b1 =>
                    {
                        b1.Property<bool>("Dark");

                        b1.ToJson();
                    });

                b.ToTable("Thing", "sample");
            });
        """
        model = tool.read_model(snapshot(complex_and_json))
        for column in ("Address", "Address_Street", "Settings"):
            self.assertIsNotNone(model.column("sample", "Thing", column), column)

    def test_every_real_snapshot_is_read_without_unknown_calls(self):
        for path in sorted(REPO_ROOT.glob("src/**/Migrations/*ModelSnapshot.cs")):
            with self.subTest(path=path.name):
                self.assertEqual(tool.read_model(path.read_text(encoding="utf-8-sig")).unread, {})

    def test_an_entity_without_a_table_counts_everywhere(self):
        orphan = """
        modelBuilder.Entity("Jornada.Modules.Sample.Unknown", b =>
            {
                b.Property<string>("Legacy")
                    .HasColumnType("nvarchar(50)");
            });
        """
        model = tool.read_model(snapshot(THING, orphan))
        self.assertIsNotNone(model.column("sample", "Other", "Legacy"))
        self.assertTrue(model.has_table("sample", "Other"))

    def test_an_entity_on_a_view_keeps_its_columns_under_the_view(self):
        """BLK-F1-008 8g-1: an entity mapped to a view (`ToTable((string)null)` and `ToView`) maps the columns of the view, not
        columns of every table: a contract that names the view stays guarded, and one over another table does not see them."""
        view = """
        modelBuilder.Entity("Jornada.Modules.Sample.Directory", b =>
            {
                b.Property<string>("Shown")
                    .HasColumnType("nvarchar(200)");

                b.ToTable((string)null);

                b.ToView("Directory", "reports");
            });
        """
        model = tool.read_model(snapshot(THING, view))
        self.assertEqual(model.unread, {})
        self.assertIsNotNone(model.column("reports", "Directory", "Shown"))
        self.assertTrue(model.has_table("reports", "Directory"))
        self.assertIsNone(model.column("sample", "Other", "Shown"))
        self.assertEqual(model.views, {("reports", "directory")})
        identity = tool.read_model((REPO_ROOT / "src/BuildingBlocks/Jornada.Infrastructure/Identity/Migrations/JornadaIdentityDbContextModelSnapshot.cs").read_text(encoding="utf-8-sig"))
        self.assertIsNotNone(identity.column("identity", "TenantMemberDirectory", "HasMfa"))
        self.assertEqual(identity.views, {("identity", "tenantmemberdirectory")})


MIGRATIONS = "src/Modules/Sample/Jornada.Modules.Sample/Persistence/Migrations"
OTHER_MIGRATIONS = "src/Modules/Other/Jornada.Modules.Other/Persistence/Migrations"
EXPAND_ID = "20261201100000_StopUsingLegacy"
CONTRACT = f"    // expand-contract: contract after {EXPAND_ID}: Legacy dejó de usarse en la versión anterior\n"


class GitCliTests(TempRepoTestCase):
    def git(self, *args: str) -> str:
        completed = subprocess.run(["git", "-C", str(self.root), *args], capture_output=True, text=True,
                                   encoding="utf-8", env=GIT_ENV, check=True)
        return completed.stdout.strip()

    def commit(self, message: str = "change") -> str:
        self.git("add", "-A")
        self.git("commit", "-q", "--allow-empty", "-m", message)
        return self.git("rev-parse", "HEAD")

    def setUp(self) -> None:
        super().setUp()
        self.git("init", "-q", "-b", "main")
        write(self.root, f"{MIGRATIONS}/20261201090000_Initial.cs", migration(ADDITIVE, name="Initial"))
        write(self.root, f"{MIGRATIONS}/20261201090000_Initial.Designer.cs", "// designer\n")
        write(self.root, f"{MIGRATIONS}/{EXPAND_ID}.cs", migration("", name="StopUsingLegacy"))
        write(self.root, f"{MIGRATIONS}/SampleDbContextModelSnapshot.cs", snapshot(THING))
        write(self.root, f"{OTHER_MIGRATIONS}/20261201080000_OtherInitial.cs", migration(ADDITIVE, name="OtherInitial"))
        self.base = self.commit("base")
        self.git("checkout", "-q", "-b", "feature")

    def base_with(self, model: str) -> None:
        """Main gains a commit with this snapshot (the code N-1 maps it), and the PR branches from there."""
        self.git("checkout", "-q", "main")
        write(self.root, f"{MIGRATIONS}/SampleDbContextModelSnapshot.cs", model)
        self.base = self.commit("expand")
        self.git("checkout", "-q", "-B", "feature")

    def gate(self, head: str | None = None):
        return run_tool("check_expand_contract.py", "--base", self.base, "--head", head or self.commit(), "--root", str(self.root))

    def add(self, name: str, up: str, header: str = "", directory: str = MIGRATIONS) -> None:
        write(self.root, f"{directory}/{name}.cs", migration(up, name=name.split("_", 1)[1], header=header))
        write(self.root, f"{directory}/{name}.Designer.cs", "// designer\n")
        if directory == MIGRATIONS:
            write(self.root, f"{directory}/SampleDbContextModelSnapshot.cs", snapshot(THING) + f"// after {name}\n")

    def test_a_migration_with_drop_column_is_flagged_and_blocks(self):
        """Terminado cuando de BLK-F0-009 (10 §3.1): una migración con DropColumn es marcada y bloqueada."""
        self.add("20261202090000_DropLegacy", DROP_COLUMN)
        proc = self.gate()
        self.assertExit(proc, 1)
        out = self.out(proc)
        self.assertRegex(out, rf"{MIGRATIONS}/20261202090000_DropLegacy\.cs:\d+: DropColumn en Up\(\)")
        self.assertIn("expand-contract: contract after", out)

    def test_an_additive_migration_passes(self):
        self.add("20261202090000_AddNote", 'migrationBuilder.AddColumn<string>(name: "Note2", table: "Thing", nullable: true);')
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("Migraciones nuevas revisadas: 1; hallazgos: 0", self.out(proc))

    def test_no_migrations_pass(self):
        write(self.root, "README.md", "otra cosa\n")
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("Migraciones nuevas revisadas: 0", self.out(proc))

    def test_editing_a_merged_migration_fails(self):
        write(self.root, f"{MIGRATIONS}/20261201090000_Initial.cs", migration(ADDITIVE + "\n// retoque", name="Initial"))
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("20261201090000_Initial.cs: la migración ya está en la base y se editó", self.out(proc))

    def test_editing_the_designer_of_a_merged_migration_fails(self):
        write(self.root, f"{MIGRATIONS}/20261201090000_Initial.Designer.cs", "// designer retocado\n")
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("20261201090000_Initial.Designer.cs: la migración ya está en la base y se editó", self.out(proc))

    def test_deleting_or_renaming_a_merged_migration_fails(self):
        self.git("mv", f"{MIGRATIONS}/20261201090000_Initial.cs", f"{MIGRATIONS}/20261201090000_Renamed.cs")
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("20261201090000_Initial.cs: la migración ya está en la base y se borró", self.out(proc))

    def test_a_migration_whose_file_does_not_have_the_shape_of_one_cannot_be_verified(self):
        """The fourth review of Eduard0corona/ChecadorDigital#83: EF finds migrations by their attribute, not by the name of the file."""
        declared = (
            "using Microsoft.EntityFrameworkCore.Infrastructure;\nusing Microsoft.EntityFrameworkCore.Migrations;\n\n"
            "namespace Jornada.Modules.Sample;\n\n[DbContext(typeof(SampleDbContext))]\n[Migration(\"20261202000000_DropLegacy\")]\n"
            "public partial class DropLegacy : Migration\n{\n"
            "    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(name: \"Legacy\", table: \"Thing\");\n}\n"
        )
        cases = [
            (f"{MIGRATIONS}/DropLegacy.cs", migration(DROP_COLUMN, name="DropLegacy")),
            (f"{MIGRATIONS}/20261202_DropLegacy.cs", migration(DROP_COLUMN, name="DropLegacy")),
            (f"{MIGRATIONS}/Contract/20261202000000_DropLegacy.cs", migration(DROP_COLUMN, name="DropLegacy")),
            ("src/Modules/Sample/Jornada.Modules.Sample/Persistence/Cleanup.cs", declared),
            ("src/Modules/Sample/Jornada.Modules.Sample/Persistence/Base.cs",
             "namespace X;\n\npublic class DropLegacy : Microsoft.EntityFrameworkCore.Migrations.Migration\n{\n}\n"),
            # Only the attribute (the other part of a partial class), and a helper in Migrations that declares no migration.
            ("src/Modules/Sample/Jornada.Modules.Sample/Persistence/DropLegacy.Designer.cs",
             '[DbContext(typeof(SampleDbContext))]\n[Migration("20261202000000_DropLegacy")]\npartial class DropLegacy\n{\n}\n'),
            (f"{MIGRATIONS}/Scripts.cs", 'internal static class Scripts\n{\n    public const string Cleanup = "DROP TABLE [sample].[Legacy]";\n}\n'),
        ]
        for path, content in cases:
            with self.subTest(path=path):
                write(self.root, path, content)
                proc = self.gate()
                self.assertExit(proc, 1)
                self.assertIn(f"{path}: NO VERIFICABLE:", self.out(proc))
                (self.root / path).unlink()

    def test_a_designer_with_migration_code_is_reviewed_like_the_migration(self):
        """The fifth review of Eduard0corona/ChecadorDigital#83: a whole migration written in the .Designer.cs."""
        whole = (
            "using Microsoft.EntityFrameworkCore.Infrastructure;\nusing Microsoft.EntityFrameworkCore.Migrations;\n\n"
            "namespace Jornada.Modules.Sample.Persistence.Migrations\n{\n"
            '    [DbContext(typeof(SampleDbContext))]\n    [Migration("20261202000000_DropLegacy")]\n'
            "    public partial class DropLegacy : Migration\n    {\n"
            "        protected override void Up(MigrationBuilder migrationBuilder)\n        {\n"
            '            migrationBuilder.DropColumn(name: "Legacy", table: "Thing");\n        }\n    }\n}\n'
        )
        inherits_only = whole.replace(
            '        protected override void Up(MigrationBuilder migrationBuilder)\n        {\n'
            '            migrationBuilder.DropColumn(name: "Legacy", table: "Thing");\n        }\n', ""
        )
        up_only = whole.replace("public partial class DropLegacy : Migration", "partial class DropLegacy")
        path = f"{MIGRATIONS}/20261202000000_DropLegacy.Designer.cs"
        for content, expected in ((whole, "DropColumn en Up()"), (up_only, "DropColumn en Up()"), (inherits_only, "NO VERIFICABLE")):
            with self.subTest(expected=expected, inherits="Migration\n" in content):
                write(self.root, path, content)
                proc = self.gate()
                self.assertExit(proc, 1)
                self.assertIn(f"{path}:", self.out(proc))
                self.assertIn(expected, self.out(proc))

    def test_the_designer_ef_generates_is_not_reviewed(self):
        designer = (
            "using Microsoft.EntityFrameworkCore.Infrastructure;\nusing Microsoft.EntityFrameworkCore.Migrations;\n\n"
            "namespace Jornada.Modules.Sample.Persistence.Migrations\n{\n"
            '    [DbContext(typeof(SampleDbContext))]\n    [Migration("20261202000000_AddNote")]\n    partial class AddNote\n    {\n'
            "        protected override void BuildTargetModel(ModelBuilder modelBuilder)\n        {\n"
            '            modelBuilder.Entity("Jornada.Modules.Sample.Thing", b => { b.ToTable("Thing", "sample"); });\n'
            "        }\n    }\n}\n"
        )
        write(self.root, f"{MIGRATIONS}/20261202000000_AddNote.cs", migration('migrationBuilder.AddColumn<string>(name: "Note2", table: "Thing", nullable: true);', name="AddNote"))
        write(self.root, f"{MIGRATIONS}/20261202000000_AddNote.Designer.cs", designer)
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("Migraciones nuevas revisadas: 1;", self.out(proc))

    def test_a_file_named_like_a_snapshot_that_holds_a_migration_cannot_be_verified(self):
        """The sixth review of Eduard0corona/ChecadorDigital#83: the name exempts only a real snapshot."""
        fake = migration('migrationBuilder.DropTable(name: "Thing");', name="DropLegacy")
        attribute_only = '[DbContext(typeof(SampleDbContext))]\n[Migration("20261202000000_DropLegacy")]\npartial class DropLegacy\n{\n}\n'
        for path, content in (
            (f"{MIGRATIONS}/LegacyCleanupModelSnapshot.cs", fake),
            ("src/Modules/Sample/Jornada.Modules.Sample/Persistence/XModelSnapshot.cs", fake),
            ("src/Modules/Sample/Jornada.Modules.Sample/Persistence/YModelSnapshot.cs", attribute_only),
        ):
            with self.subTest(path=path):
                write(self.root, path, content)
                proc = self.gate()
                self.assertExit(proc, 1)
                self.assertIn(f"{path}: NO VERIFICABLE: el archivo se llama como un ModelSnapshot", self.out(proc))
                (self.root / path).unlink()
        write(self.root, f"{MIGRATIONS}/SampleDbContextModelSnapshot.cs", snapshot(THING_WITH_LEGACY))
        self.assertExit(self.gate(), 0)

    def test_code_that_only_uses_migrations_is_not_a_migration(self):
        uses = (
            "namespace Jornada.DbMigrator;\n\n// A Migration of each module runs in order.\ninternal sealed class Runner\n{\n"
            "    private readonly IMigrator migrator;\n    public string Migration { get; } = \"[Migration]\";\n"
            "    public void Run(Migration migration) { }\n}\n"
        )
        write(self.root, "src/Hosts/Jornada.DbMigrator/Runner.cs", uses)
        write(self.root, f"{MIGRATIONS}/OtherDbContextModelSnapshot.cs", "// snapshot\n")
        self.assertExit(self.gate(), 0)

    def test_the_snapshot_and_files_outside_migrations_are_not_checked(self):
        write(self.root, f"{MIGRATIONS}/SampleDbContextModelSnapshot.cs", "// snapshot nuevo\n")
        write(self.root, "src/Other/DropColumn.cs", "class DropColumn { }\n")
        self.assertExit(self.gate(), 0)

    def test_a_valid_contract_is_reported_and_passes(self):
        self.add("20261202090000_DropLegacy", DROP_COLUMN, header=CONTRACT)
        proc = self.gate()
        self.assertExit(proc, 0)
        out = self.out(proc)
        self.assertRegex(out, r"AVISO: .*20261202090000_DropLegacy\.cs:\d+: DropColumn en Up\(\), declarado como contract")
        self.assertIn("avisos de contract: 1", out)

    def test_a_contract_after_a_migration_of_the_same_pr_fails(self):
        self.add("20261202080000_StopUsingOther", "")
        header = "    // expand-contract: contract after 20261202080000_StopUsingOther: Legacy dejó de usarse en este mismo PR\n"
        self.add("20261202090000_DropLegacy", DROP_COLUMN, header=header)
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("contract inválido: 20261202080000_StopUsingOther no está en", self.out(proc))

    def test_a_contract_after_a_migration_of_another_folder_fails(self):
        header = "    // expand-contract: contract after 20261201080000_OtherInitial: Legacy dejó de usarse en el otro módulo\n"
        self.add("20261202090000_DropLegacy", DROP_COLUMN, header=header)
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("contract inválido: 20261201080000_OtherInitial no está en", self.out(proc))

    def test_a_contract_after_a_later_migration_fails(self):
        header = f"    // expand-contract: contract after {EXPAND_ID}: Legacy dejó de usarse en la versión anterior\n"
        self.add("20261201095000_DropLegacy", DROP_COLUMN, header=header)
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("no es anterior a esta migración", self.out(proc))

    def test_a_contract_without_a_reason_or_malformed_fails(self):
        cases = [
            (f"    // expand-contract: contract after {EXPAND_ID}:\n", "falta el motivo"),
            ("    // expand-contract: contract\n", "la declaración debe ser"),
            ("    // expand-contract: contract after Legacy: el nombre no es de una migración\n", "no es el identificador"),
        ]
        for header, expected in cases:
            with self.subTest(header=header):
                self.add("20261202090000_DropLegacy", DROP_COLUMN, header=header)
                proc = self.gate()
                self.assertExit(proc, 1)
                self.assertIn(expected, self.out(proc))

    def test_a_contract_in_the_same_pr_that_stops_using_the_column_fails(self):
        """The review of Eduard0corona/ChecadorDigital#83: one PR removes the property and drops its column, citing any merged migration."""
        self.base_with(snapshot(THING_WITH_LEGACY))
        write(self.root, f"{MIGRATIONS}/SampleDbContextModelSnapshot.cs", snapshot(THING))
        header = "    // expand-contract: contract after 20261201090000_Initial: Legacy ya no se usa en el código\n"
        self.add("20261215090000_DropLegacy", 'migrationBuilder.DropColumn(name: "LegacyCode", schema: "sample", table: "Thing");', header=header)
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("DropColumn en Up(): el contract no lo cubre: el modelo de la base todavía mapea la columna sample.Thing.LegacyCode", self.out(proc))

    def test_a_contract_after_the_expand_reached_main_passes(self):
        self.base_with(snapshot(THING))
        self.add("20261215090000_DropLegacy", 'migrationBuilder.DropColumn(name: "LegacyCode", schema: "sample", table: "Thing");', header=CONTRACT)
        self.assertExit(self.gate(), 0)

    def test_what_a_contract_covers_is_what_the_model_of_the_base_no_longer_maps(self):
        alter = 'migrationBuilder.AlterColumn<{clr}>(name: "{column}", schema: "sample", table: "Thing", type: "{new}", nullable: {nullable}, oldClrType: typeof({clr}), oldType: "{old}", oldNullable: true);'
        cases = [
            ('migrationBuilder.DropTable(name: "Old", schema: "sample");', 0, ""),
            ('migrationBuilder.DropTable(name: "Thing", schema: "sample");', 1, "todavía mapea la tabla sample.Thing"),
            ('migrationBuilder.DropTable(name: "Thing");', 1, "todavía mapea la tabla sample.Thing"),
            ('migrationBuilder.RenameColumn(name: "Note", schema: "sample", table: "Thing", newName: "Remark");', 1, "la columna sample.Thing.Note"),
            ('migrationBuilder.RenameTable(name: "Old", schema: "sample", newName: "Older");', 0, ""),
            (alter.format(clr="string", column="Name", new="nvarchar(200)", old="nvarchar(200)", nullable="false"), 0, ""),
            (alter.format(clr="string", column="Note", new="nvarchar(max)", old="nvarchar(max)", nullable="false"), 1, "todavía admite nulos en sample.Thing.Note"),
            (alter.format(clr="DateTime", column="SeenAtUtc", new="datetime2(3)", old="datetime2", nullable="true"), 0, ""),
            (alter.format(clr="DateTime", column="SeenAtUtc", new="datetime2(0)", old="datetime2(3)", nullable="true"), 1, "como datetime2(3), no como datetime2(0)"),
            ('migrationBuilder.AddColumn<int>(name: "Count", schema: "sample", table: "Thing", type: "int", nullable: false);', 1, "todavía mapea la tabla sample.Thing"),
            ('migrationBuilder.AddColumn<int>(name: "Count", schema: "sample", table: "Fresh", type: "int", nullable: false);', 0, ""),
            ('migrationBuilder.DropSchema(name: "old");', 0, ""),
            ('migrationBuilder.DropSchema(name: "sample");', 1, "todavía nombra «sample»"),
            ('migrationBuilder.DropSequence(name: "ThingNumbers", schema: "sample");', 0, ""),
            ('migrationBuilder.Sql("DROP VIEW [sample].[ThingView]");', 1, "no puede comprobar SQL en bruto"),
            # A name the gate cannot read never passes as covered (the second review of Eduard0corona/ChecadorDigital#83).
            ('migrationBuilder.DropColumn(name: LegacyColumn, schema: "sample", table: "Thing");', 1, "NO VERIFICABLE: el nombre"),
            ('migrationBuilder.DropColumn(name: nameof(Thing.Legacy), table: "Thing");', 1, "NO VERIFICABLE: el nombre"),
            ('migrationBuilder.DropColumn(name: "Legacy", schema: "sample", table: ThingTable);', 1, "NO VERIFICABLE: el nombre"),
            ('migrationBuilder.DropColumn(name: "Legacy", schema: Schemas.Sample, table: "Thing");', 1, "NO VERIFICABLE: el nombre"),
            ('migrationBuilder.DropTable(name: ThingTable, schema: "sample");', 1, "NO VERIFICABLE: el nombre"),
            ('migrationBuilder.DropTable(schema: "sample");', 1, "NO VERIFICABLE: el nombre"),
            ('migrationBuilder.DropColumn(name: "Note", schema: "sample");', 1, "NO VERIFICABLE: el nombre"),
            # Without names, the arguments are read by their position in the signature of each operation of EF.
            ('migrationBuilder.DropColumn("Legacy", "Thing", "sample");', 0, ""),
            ('migrationBuilder.DropColumn("Note", "Thing", "sample");', 1, "la columna sample.Thing.Note"),
            ('migrationBuilder.DropColumn("Note", "Thing", "other");', 0, ""),
            ('migrationBuilder.DropTable("Thing", "sample");', 1, "la tabla sample.Thing"),
            ('migrationBuilder.DropTable("Thing", "other");', 0, ""),
        ]
        for up, code, expected in cases:
            with self.subTest(up=up):
                self.add("20261215090000_Contract", up, header=CONTRACT)
                proc = self.gate()
                self.assertExit(proc, code)
                self.assertIn(expected, self.out(proc))

    def test_a_contract_fails_while_hand_written_sql_of_the_base_still_names_it(self):
        """The third review of Eduard0corona/ChecadorDigital#83: the code N-1 also uses columns from the SQL of its *Reader classes."""
        reader = (
            "namespace Jornada.Modules.Sample;\n\ninternal sealed class ThingReader\n{\n"
            '    private const string MarkSql = "UPDATE sample.Thing SET [LegacyCode] = @Code WHERE Id = @Id";\n'
            '    private const string FreshSql = """\n        INSERT INTO sample.Fresh (Id) VALUES (@Id)\n        """;\n}\n'
        )
        write(self.root, "src/Modules/Sample/Jornada.Modules.Sample/ThingReader.cs", reader)
        write(self.root, "db/security/090_sample.sql", "GRANT SELECT ON sample.Old TO jornada_app;\n")
        self.base_with(snapshot(THING))
        cases = [
            ('migrationBuilder.DropColumn(name: "LegacyCode", schema: "sample", table: "Thing");', 1,
             "el SQL escrito a mano de la base todavía nombra «LegacyCode» (src/Modules/Sample/Jornada.Modules.Sample/ThingReader.cs)"),
            ('migrationBuilder.DropTable(name: "Old", schema: "sample");', 1, "todavía nombra «Old» (db/security/090_sample.sql)"),
            ('migrationBuilder.AddColumn<int>(name: "Count", schema: "sample", table: "Fresh", type: "int", nullable: false);', 1,
             "todavía nombra «Count» (src/Modules/Sample/Jornada.Modules.Sample/ThingReader.cs)"),
            ('migrationBuilder.DropTable(name: "Older", schema: "sample");', 0, ""),
        ]
        for up, code, expected in cases:
            with self.subTest(up=up):
                self.add("20261215090000_Contract", up, header=CONTRACT)
                proc = self.gate()
                self.assertExit(proc, code)
                self.assertIn(expected, self.out(proc))

    def test_a_name_outside_hand_written_sql_does_not_block_a_contract(self):
        # The column in hand-written SQL of another table; the table with the name only inside another word, a parameter
        # or a comment; and the column in SQL of the migrations, which is not code N-1.
        other = (
            "namespace Jornada.Modules.Sample;\n\ninternal sealed class OtherReader\n{\n"
            '    private const string Sql = "SELECT LegacyCode FROM sample.Other";\n}\n'
        )
        thing = (
            "namespace Jornada.Modules.Sample;\n\n// LegacyCode was the old code of a Thing.\ninternal sealed class ThingReader\n{\n"
            "    private static int LegacyCode => 1;\n"
            '    private const string Sql = "SELECT @LegacyCode, IX_Thing_LegacyCode, LegacyCodeOld FROM sample.Thing";\n}\n'
        )
        write(self.root, "src/Modules/Sample/Jornada.Modules.Sample/OtherReader.cs", other)
        write(self.root, "src/Modules/Sample/Jornada.Modules.Sample/ThingReader.cs", thing)
        write(self.root, f"{MIGRATIONS}/20261201095000_Note.cs", migration('migrationBuilder.Sql("UPDATE sample.Thing SET LegacyCode = 0");', name="Note"))
        self.base_with(snapshot(THING))
        self.add("20261215090000_DropLegacy", 'migrationBuilder.DropColumn(name: "LegacyCode", schema: "sample", table: "Thing");', header=CONTRACT)
        proc = self.gate()
        self.assertExit(proc, 0)

    def test_a_contract_fails_while_a_view_the_base_maps_still_reads_it(self):
        """The review of Eduard0corona/ChecadorDigital#188: the code N-1 reads a view (`ToView`) and the view reads columns of other
        tables, in SQL that lives in a migration. Only the definition in force counts: not the one Down() restores, not an older
        one, and not that of a view the base does not map. The review of Eduard0corona/ChecadorDigital#189: SQL split with `+`
        counts whole."""
        first = "CREATE OR ALTER VIEW [sample].[Directory] AS SELECT t.Id, t.OldCode, t.LegacyCode AS Shown FROM [sample].[Thing] AS t"
        second = (
            "CREATE OR ALTER VIEW [sample].[Directory] AS SELECT t.Id, t.LegacyCode AS Shown FROM [sample].[Thing] AS t "
            "INNER JOIN [sample].[Gone] AS g ON g.Id = t.Id"
        )
        write(self.root, f"{MIGRATIONS}/20261201095000_Directory.cs",
              migration(f'migrationBuilder.Sql("{first}");', 'migrationBuilder.Sql("DROP VIEW IF EXISTS [sample].[Directory]");', name="Directory"))
        write(self.root, f"{MIGRATIONS}/20261201095500_DirectoryAgain.cs",
              migration(f'migrationBuilder.Sql("""\n    {second}\n    """);', f'migrationBuilder.Sql("{first}");', name="DirectoryAgain"))
        write(self.root, f"{MIGRATIONS}/20261201095800_Unmapped.cs",
              migration('migrationBuilder.Sql("CREATE VIEW sample.Unused AS SELECT Ghost FROM sample.Thing");', name="Unmapped"))
        write(self.root, f"{MIGRATIONS}/20261201095900_Joined.cs",
              migration('migrationBuilder.Sql("CREATE OR ALTER VIEW [sample].[Joined] AS SELECT j.Id, j.Code " + "FROM [sample].[Linked] AS j");',
                        name="Joined"))
        directory = """
        modelBuilder.Entity("Jornada.Modules.Sample.Directory", b =>
            {
                b.Property<string>("Shown")
                    .HasColumnType("nvarchar(200)");

                b.ToTable((string)null);

                b.ToView("Directory", "sample");
            });
        """
        self.base_with(snapshot(THING, directory, directory.replace("Directory", "Joined")))
        again = f"{MIGRATIONS}/20261201095500_DirectoryAgain.cs, vista sample.directory"
        cases = [
            ('migrationBuilder.DropColumn(name: "LegacyCode", schema: "sample", table: "Thing");', 1,
             f"el SQL escrito a mano de la base todavía nombra «LegacyCode» ({again})"),
            ('migrationBuilder.DropTable(name: "Gone", schema: "sample");', 1, f"todavía nombra «Gone» ({again})"),
            ('migrationBuilder.DropTable(name: "Linked", schema: "sample");', 1,
             f"todavía nombra «Linked» ({MIGRATIONS}/20261201095900_Joined.cs, vista sample.joined)"),
            ('migrationBuilder.DropColumn(name: "OldCode", schema: "sample", table: "Thing");', 0, ""),
            ('migrationBuilder.DropColumn(name: "Ghost", schema: "sample", table: "Thing");', 0, ""),
            ('migrationBuilder.DropColumn(name: "LegacyCode", schema: "sample", table: "Other");', 0, ""),
        ]
        for up, code, expected in cases:
            with self.subTest(up=up):
                self.add("20261215090000_Contract", up, header=CONTRACT)
                proc = self.gate()
                self.assertExit(proc, code)
                self.assertIn(expected, self.out(proc))

    def test_a_view_whose_definition_the_gate_cannot_read_leaves_every_contract_unverifiable(self):
        """The review of Eduard0corona/ChecadorDigital#189: a view the base maps, defined in a constant or with an interpolated
        name, reads columns the gate cannot see; until its definition is written inline, no contract counts as covered. The
        review of Eduard0corona/ChecadorDigital#190: nor while part of it is out of sight (holes of an interpolated string, or a
        `+` next to a constant); and a literal split in the middle of a word counts joined. The review of
        Eduard0corona/ChecadorDigital#191: nor when another call or a variable builds the text of the Sql(...)."""
        hidden = """
        modelBuilder.Entity("Jornada.Modules.Sample.Hidden", b =>
            {
                b.Property<string>("Shown")
                    .HasColumnType("nvarchar(200)");

                b.ToTable((string)null);

                b.ToView("Hidden", "sample");
            });
        """
        constant = migration(
            "migrationBuilder.Sql(Scripts.ViewSql);", name="Hidden",
            header='    internal static class Scripts\n    {\n        public const string ViewSql = "CREATE VIEW [sample].[Hidden] AS SELECT Ghost AS Shown FROM [sample].[Thing]";\n    }\n\n',
        )
        interpolated = migration('migrationBuilder.Sql($"CREATE VIEW [{Schema}].[Hidden] AS SELECT Ghost AS Shown FROM [sample].[Thing]");', name="Hidden")
        holes = migration('migrationBuilder.Sql($"CREATE VIEW [sample].[Hidden] AS SELECT {Columns} AS Shown FROM [sample].[Other]");', name="Hidden")
        concatenated = migration(
            'migrationBuilder.Sql("CREATE VIEW [sample].[Hidden] AS SELECT " + Columns + " AS Shown FROM [sample].[Other]");', name="Hidden"
        )
        split = migration('migrationBuilder.Sql("CREATE VIEW [sample].[Hidden] AS SELECT Leg" + "acy AS Shown FROM [sample].[Other]");', name="Hidden")
        joined = migration(
            'migrationBuilder.Sql(string.Concat("CREATE VIEW [sample].[Hidden] AS SELECT ", Columns, " AS Shown FROM [sample].[Other]"));', name="Hidden"
        )
        formatted = migration(
            'migrationBuilder.Sql(string.Format("CREATE VIEW [sample].[Hidden] AS SELECT {0} AS Shown FROM [sample].[Other]", Columns));', name="Hidden"
        )
        variable = migration(
            'var sql = "CREATE VIEW [sample].[Hidden] AS SELECT Ghost AS Shown FROM [sample].[Thing]";\nmigrationBuilder.Sql(sql);', name="Hidden"
        )
        # Each rule on its own: a Sql(...) of a constant after the inline definition in the same Up (no literal with VIEW is
        # left out of a Sql(...)), and the CREATE VIEW handed to a helper that builds the SQL (no Sql(...) in Up at all).
        redefined = migration(
            'migrationBuilder.Sql("CREATE VIEW [sample].[Hidden] AS SELECT Ghost AS Shown FROM [sample].[Thing]");\nmigrationBuilder.Sql(Scripts.Again);',
            name="Hidden",
        )
        helper = migration(
            'Views.Create(migrationBuilder, "CREATE VIEW [sample].[Hidden] AS SELECT Ghost AS Shown FROM [sample].[Thing]");', name="Hidden"
        )
        inline = migration('migrationBuilder.Sql("CREATE VIEW [sample].[Hidden] AS SELECT Ghost AS Shown FROM [sample].[Thing]");', name="Hidden")
        up = 'migrationBuilder.DropColumn(name: "Legacy", schema: "sample", table: "Other");'
        cases = [
            (constant, 1, "NO VERIFICABLE: el código N-1 lee la vista sample.hidden"),
            (interpolated, 1, "NO VERIFICABLE: el código N-1 lee la vista sample.hidden"),
            (holes, 1, "NO VERIFICABLE: el código N-1 lee la vista sample.hidden"),
            (concatenated, 1, "NO VERIFICABLE: el código N-1 lee la vista sample.hidden"),
            (split, 1, f"todavía nombra «Legacy» ({MIGRATIONS}/20261201095000_Hidden.cs, vista sample.hidden)"),
            (joined, 1, "NO VERIFICABLE: el código N-1 lee la vista sample.hidden"),
            (formatted, 1, "NO VERIFICABLE: el código N-1 lee la vista sample.hidden"),
            (variable, 1, "NO VERIFICABLE: el código N-1 lee la vista sample.hidden"),
            (redefined, 1, "NO VERIFICABLE: el código N-1 lee la vista sample.hidden"),
            (helper, 1, "NO VERIFICABLE: el código N-1 lee la vista sample.hidden"),
            (inline, 0, ""),
        ]
        for definition, code, expected in cases:
            with self.subTest(code=code, expected=expected, definition=definition[-160:]):
                write(self.root, f"{MIGRATIONS}/20261201095000_Hidden.cs", definition)
                self.base_with(snapshot(THING, hidden))
                self.add("20261215090000_Contract", up, header=CONTRACT)
                proc = self.gate()
                self.assertExit(proc, code)
                self.assertIn(expected, self.out(proc))

    def test_a_view_redefined_out_of_sight_after_an_inline_definition_leaves_every_contract_unverifiable(self):
        """The review of Eduard0corona/ChecadorDigital#190: an inline definition stops being the one in force when a later
        migration names the view again outside Down() (in a constant, or with an interpolated name); the gate cannot read
        that one, so no contract counts as covered. A later inline definition is the one in force."""
        hidden = """
        modelBuilder.Entity("Jornada.Modules.Sample.Hidden", b =>
            {
                b.Property<string>("Shown")
                    .HasColumnType("nvarchar(200)");

                b.ToTable((string)null);

                b.ToView("Hidden", "sample");
            });
        """
        first = migration('migrationBuilder.Sql("CREATE VIEW [sample].[Hidden] AS SELECT Legacy AS Shown FROM [sample].[Other]");',
                          'migrationBuilder.Sql("DROP VIEW [sample].[Hidden]");', name="Hidden")
        constant = migration(
            "migrationBuilder.Sql(Scripts.ViewSql);", name="HiddenAgain",
            header='    internal static class Scripts\n    {\n        public const string ViewSql = "CREATE OR ALTER VIEW [sample].[Hidden] AS SELECT Ghost AS Shown FROM [sample].[Thing]";\n    }\n\n',
        )
        interpolated = migration(
            'migrationBuilder.Sql($"CREATE OR ALTER VIEW [{Schema}].[Hidden] AS SELECT Ghost AS Shown FROM [sample].[Thing]");', name="HiddenAgain"
        )
        inline = migration(
            'migrationBuilder.Sql("CREATE OR ALTER VIEW [sample].[Hidden] AS SELECT Ghost AS Shown FROM [sample].[Thing]");', name="HiddenAgain"
        )
        undone = migration('migrationBuilder.DropColumn(name: "Spare", schema: "sample", table: "Thing");',
                           'migrationBuilder.Sql("CREATE OR ALTER VIEW [sample].[Hidden] AS SELECT Ghost AS Shown FROM [sample].[Thing]");',
                           name="HiddenAgain")
        cases = [
            (constant, 'migrationBuilder.DropColumn(name: "Ghost", schema: "sample", table: "Thing");', 1,
             "NO VERIFICABLE: el código N-1 lee la vista sample.hidden"),
            (interpolated, 'migrationBuilder.DropColumn(name: "Ghost", schema: "sample", table: "Thing");', 1,
             "NO VERIFICABLE: el código N-1 lee la vista sample.hidden"),
            (inline, 'migrationBuilder.DropColumn(name: "Ghost", schema: "sample", table: "Thing");', 1,
             f"todavía nombra «Ghost» ({MIGRATIONS}/20261201095500_HiddenAgain.cs, vista sample.hidden)"),
            (inline, 'migrationBuilder.DropColumn(name: "Legacy", schema: "sample", table: "Other");', 0, ""),
            (undone, 'migrationBuilder.DropColumn(name: "Legacy", schema: "sample", table: "Other");', 1,
             f"todavía nombra «Legacy» ({MIGRATIONS}/20261201095000_Hidden.cs, vista sample.hidden)"),
        ]
        for later, up, code, expected in cases:
            with self.subTest(up=up, code=code, later=later[-200:]):
                write(self.root, f"{MIGRATIONS}/20261201095000_Hidden.cs", first)
                write(self.root, f"{MIGRATIONS}/20261201095500_HiddenAgain.cs", later)
                self.base_with(snapshot(THING, hidden))
                self.add("20261215090000_Contract", up, header=CONTRACT)
                proc = self.gate()
                self.assertExit(proc, code)
                self.assertIn(expected, self.out(proc))

    def test_a_table_the_snapshot_configures_with_unknown_calls_cannot_be_checked(self):
        split = THING.replace('        b.ToTable("Thing", "sample");', '        b.ToTable("Thing", "sample");\n\n        b.SplitToTable("ThingDetails", "sample", s => { s.Property("Note"); });')
        self.base_with(snapshot(split))
        cases = [
            ('migrationBuilder.DropColumn(name: "Legacy", schema: "sample", table: "Thing");', 1, "con llamadas que el gate no lee (SplitToTable)"),
            ('migrationBuilder.DropTable(name: "Thing", schema: "sample");', 1, "con llamadas que el gate no lee"),
            ('migrationBuilder.DropColumn(name: "Legacy", schema: "sample", table: "Other");', 0, ""),
        ]
        for up, code, expected in cases:
            with self.subTest(up=up):
                self.add("20261215090000_Contract", up, header=CONTRACT)
                proc = self.gate()
                self.assertExit(proc, code)
                self.assertIn(expected, self.out(proc))

    def test_a_contract_without_a_snapshot_in_the_base_cannot_be_checked(self):
        header = "    // expand-contract: contract after 20261201080000_OtherInitial: Legacy dejó de usarse en el otro módulo\n"
        self.add("20261215090000_DropLegacy", DROP_COLUMN, header=header, directory=OTHER_MIGRATIONS)
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("no hay un ModelSnapshot en esta carpeta de la base", self.out(proc))

    def test_a_contract_never_excuses_what_cannot_be_verified(self):
        self.add("20261202090000_Cleanup", "migrationBuilder.Sql(Scripts.Cleanup);", header=CONTRACT)
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("NO VERIFICABLE", self.out(proc))

    def test_an_unreachable_base_fails_with_the_fetch_depth_hint(self):
        proc = run_tool("check_expand_contract.py", "--base", "0" * 40, "--head", self.commit(), "--root", str(self.root))
        self.assertExit(proc, 1)
        self.assertIn("fetch-depth: 0", self.out(proc))

    def test_option_like_refs_are_rejected(self):
        proc = run_tool("check_expand_contract.py", "--base", "--output=x", "--head", "HEAD", "--root", str(self.root))
        self.assertNotEqual(proc.returncode, 0)
        proc = run_tool("check_expand_contract.py", "--base", "main..HEAD", "--head", "HEAD", "--root", str(self.root))
        self.assertExit(proc, 1)
        self.assertIn("Valor inválido para --base", self.out(proc))


if __name__ == "__main__":
    unittest.main()
