using Jornada.DbMigrator;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The inventory procedure–certificate–permissions (ADR-IMP-015; 06 §8, §9.1; BLK-F1-033 part 33g-1a): the copy the migrator reads,
/// <c>db/retention/inventory.json</c>, says exactly what the table of the ADR says, and a malformed inventory never reaches the database. No SQL.
/// </summary>
public sealed class RetentionInventoryTests
{
    private const string Adr = "docs/adr/ADR-IMP-015-procedimientos-firmados-de-retencion.md";

    [Fact]
    public void The_inventory_of_the_migrator_says_row_by_row_what_the_table_of_ADR_IMP_015_says()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), Adr));
        var section = text[text.IndexOf("## Inventario procedimiento–certificado–permisos", StringComparison.Ordinal)..text.IndexOf("## Alternativas", StringComparison.Ordinal)];
        var rows = section.Split('\n')
            .Where(static line => line.StartsWith("| `retention.", StringComparison.Ordinal))
            .Select(static line => line.Trim().Trim('|').Split('|').Select(static cell => cell.Trim().Replace("`", string.Empty, StringComparison.Ordinal)).ToArray())
            .ToList();

        var inventory = RetentionInventory.Embedded;
        rows.Select(static row => row[0]).ShouldBe(inventory.Procedures.Keys.Order(StringComparer.Ordinal), ignoreOrder: true);
        foreach (var row in rows)
        {
            var procedure = inventory.Procedures[row[0]];
            var certificate = inventory.Certificates[procedure.Certificate];
            row.ShouldBe(
                [
                    procedure.Name, certificate.Name, certificate.Purpose, certificate.TrustScope, certificate.Rotation,
                    string.Join("; ", certificate.Permissions.Select(static permission =>
                        $"{permission.Target}: {permission.Permission}" + (permission.Columns.Count == 0 ? string.Empty : $" ({string.Join(", ", permission.Columns)})"))),
                ],
                $"the row of {row[0]} in ADR-IMP-015 and db/retention/inventory.json");
        }
    }

    [Fact]
    public void The_embedded_inventory_names_a_text_for_every_procedure_and_a_certificate_with_permissions_for_every_one()
    {
        var inventory = RetentionInventory.Embedded;
        inventory.Procedures.ShouldNotBeEmpty();
        foreach (var procedure in inventory.Procedures.Values)
        {
            inventory.Definitions[procedure.Name].ShouldContain("CREATE OR ALTER PROCEDURE " + procedure.Name);
            inventory.Definitions[procedure.Name].ShouldNotContain("EXECUTE AS", Case.Insensitive, "06 §8 forbids EXECUTE AS in the procedures of retention");
            inventory.Certificates[procedure.Certificate].Permissions.ShouldNotBeEmpty();
        }
    }

    public static TheoryData<string, string> Malformed => new()
    {
        { "a certificate without the prefix", """{ "certificates": { "signer": { "purpose": "p", "trustScope": "t", "rotation": "r", "permissions": [ { "object": "a.B", "permission": "SELECT" } ] } }, "procedures": { "retention.usp_X": { "certificate": "signer" } } }""" },
        { "a name that would break out of its quotes", """{ "certificates": { "retention_sign_x]; DROP USER y; --": { "purpose": "p", "trustScope": "t", "rotation": "r", "permissions": [ { "object": "a.B", "permission": "SELECT" } ] } }, "procedures": { "retention.usp_X": { "certificate": "retention_sign_x]; DROP USER y; --" } } }""" },
        { "an operation that is not DML", """{ "certificates": { "retention_sign_x": { "purpose": "p", "trustScope": "t", "rotation": "r", "permissions": [ { "object": "a.B", "permission": "CONTROL" } ] } }, "procedures": { "retention.usp_X": { "certificate": "retention_sign_x" } } }""" },
        { "a DELETE by column", """{ "certificates": { "retention_sign_x": { "purpose": "p", "trustScope": "t", "rotation": "r", "permissions": [ { "object": "a.B", "permission": "DELETE", "columns": [ "C" ] } ] } }, "procedures": { "retention.usp_X": { "certificate": "retention_sign_x" } } }""" },
        { "a certificate without purpose", """{ "certificates": { "retention_sign_x": { "trustScope": "t", "rotation": "r", "permissions": [ { "object": "a.B", "permission": "SELECT" } ] } }, "procedures": { "retention.usp_X": { "certificate": "retention_sign_x" } } }""" },
        { "a certificate that signs nothing", """{ "certificates": { "retention_sign_x": { "purpose": "p", "trustScope": "t", "rotation": "r", "permissions": [ { "object": "a.B", "permission": "SELECT" } ] }, "retention_sign_y": { "purpose": "p", "trustScope": "t", "rotation": "r", "permissions": [ { "object": "a.B", "permission": "SELECT" } ] } }, "procedures": { "retention.usp_X": { "certificate": "retention_sign_x" } } }""" },
        { "a procedure of an unlisted certificate", """{ "certificates": { "retention_sign_x": { "purpose": "p", "trustScope": "t", "rotation": "r", "permissions": [ { "object": "a.B", "permission": "SELECT" } ] } }, "procedures": { "retention.usp_X": { "certificate": "retention_sign_x" }, "retention.usp_Y": { "certificate": "retention_sign_z" } } }""" },
        { "a procedure outside retention", """{ "certificates": { "retention_sign_x": { "purpose": "p", "trustScope": "t", "rotation": "r", "permissions": [ { "object": "a.B", "permission": "SELECT" } ] } }, "procedures": { "dbo.usp_X": { "certificate": "retention_sign_x" } } }""" },
        { "a procedure without its text", """{ "certificates": { "retention_sign_x": { "purpose": "p", "trustScope": "t", "rotation": "r", "permissions": [ { "object": "a.B", "permission": "SELECT" } ] } }, "procedures": { "retention.usp_Missing": { "certificate": "retention_sign_x" } } }""" },
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public void A_malformed_inventory_is_refused_before_any_SQL(string why, string json)
    {
        var definitions = new Dictionary<string, string>
        {
            ["retention.usp_X"] = "CREATE OR ALTER PROCEDURE retention.usp_X AS SELECT 1;",
            ["retention.usp_Y"] = "CREATE OR ALTER PROCEDURE retention.usp_Y AS SELECT 1;",
            ["dbo.usp_X"] = "CREATE OR ALTER PROCEDURE dbo.usp_X AS SELECT 1;",
        };

        Should.Throw<InvalidOperationException>(() => RetentionInventory.FromJson(json, definitions), why);
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
        {
            directory = directory.Parent;
        }

        return directory.ShouldNotBeNull("the tests run inside the repository").FullName;
    }
}
