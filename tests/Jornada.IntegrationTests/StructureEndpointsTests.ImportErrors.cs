using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The errors of an import (07 <c>GET /imports/{id}/errors?cursor=</c>, §1.5; RF-ADM-007 CA1; BLK-F1-009 part 9f-2b-2) and the failure code of
/// <c>GET /imports/{id}</c> (resolution of the owner 8073872451 on PR #535), over HTTP: the rows with errors in the order of the file, by pages, each error
/// with its column and its message and never a value; a failed file as one problem apart from the rows, never an invented row 1; nothing while the
/// validation has not ended; 400 for a page or a cursor that is not one of this list; and 404 to another tenant and to a narrower scope.
/// </summary>
public sealed partial class StructureEndpointsImportErrorsTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_007_the_errors_of_an_import_are_its_rows_with_errors_by_pages_and_a_failed_file_is_one_problem_without_an_invented_row()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (employer, _) = await StructureAsync(admin, "ERR990101AB1", "CDMX-ERR");
        using var scopedHr = await PersonAsync(identity, api, Roles.HrGeneralist, "Employer", Guid.Parse(employer));
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);

        // A validated import with a valid row and two with errors (one of them with two errors, one of the whole row).
        var validated = await SeedImportAsync(identity.Database, "Validated", counts: "3, 1, 2, 0");
        await ImportSqlAsync(identity.Database, ImportRow(validated, 2, "Valid", "NULL"));
        await ImportSqlAsync(identity.Database, ImportRow(validated, 3, "Error", """N'[{"column":"centro","message":"No hay un centro de trabajo con esa clave en tu organización."},{"column":null,"message":"La fila tiene más campos que el encabezado."}]'"""));
        await ImportSqlAsync(identity.Database, ImportRow(validated, 5, "Error", """N'[{"column":"rfc_razon_social","message":"No hay una razón social con ese RFC en tu organización."}]'"""));

        var first = await GetErrorsAsync(admin, validated, "?limit=1");
        first.Status.ShouldBe(HttpStatusCode.OK, first.Text);
        var row = first.Json!["items"]!.AsArray().ShouldHaveSingleItem()!.AsObject();
        row["rowNumber"]!.GetValue<int>().ShouldBe(3);
        row["errors"]!.AsArray().Select(static error => (error!["column"]?.GetValue<string>(), error["message"]!.GetValue<string>())).ShouldBe([
            ("centro", "No hay un centro de trabajo con esa clave en tu organización."),
            (null, "La fila tiene más campos que el encabezado."),
        ]);
        first.Json["fileProblem"].ShouldBeNull();
        var cursor = first.Json["nextCursor"]!.GetValue<string>();

        var second = await GetErrorsAsync(admin, validated, $"?limit=1&cursor={Uri.EscapeDataString(cursor)}");
        second.Status.ShouldBe(HttpStatusCode.OK, second.Text);
        second.Json!["items"]!.AsArray().Select(static item => item!["rowNumber"]!.GetValue<int>()).ShouldBe([5]);
        second.Json["nextCursor"].ShouldBeNull();
        (await GetErrorsAsync(admin, validated, string.Empty)).Json!["items"]!.AsArray().Count.ShouldBe(2, "50 by default: the valid row is not an error");
        (await GetImportAsync(admin, validated)).Json!["failureCode"].ShouldBeNull("only a failed import has a failure code");

        // A failed file: its code and its generic message in GET, and in /errors the problem apart, with no rows.
        var failed = await SeedImportAsync(identity.Database, "Failed", failureCode: "'ImportUnknownColumn'");
        var view = (await GetImportAsync(admin, failed)).Json!;
        view["failureCode"]!.GetValue<string>().ShouldBe("ImportUnknownColumn");
        view["failureMessage"]!.GetValue<string>().ShouldBe("Una columna del encabezado no es de la plantilla: revisa su nombre o quítala.");
        view["totalRows"]!.GetValue<int>().ShouldBe(0);
        var problem = await GetErrorsAsync(admin, failed, string.Empty);
        problem.Status.ShouldBe(HttpStatusCode.OK, problem.Text);
        problem.Json!["items"]!.AsArray().ShouldBeEmpty();
        problem.Json["nextCursor"].ShouldBeNull();
        problem.Json["fileProblem"]!["code"]!.GetValue<string>().ShouldBe("ImportUnknownColumn");
        problem.Json["fileProblem"]!["message"]!.GetValue<string>().ShouldBe(view["failureMessage"]!.GetValue<string>());

        // A failure of before the codes (9f-2b-1) keeps its artificial row 1: it is never shown, and the problem reads without a code.
        var legacy = await SeedImportAsync(identity.Database, "Failed");
        await ImportSqlAsync(identity.Database, ImportRow(legacy, 1, "Error", """N'[{"column":null,"code":"ImportFileMissing","message":"El archivo de la importación ya no está: vuelve a subirlo."}]'"""));
        var old = await GetErrorsAsync(admin, legacy, string.Empty);
        old.Json!["items"]!.AsArray().ShouldBeEmpty("row 1 is a real position of the file, never the marker of a failure");
        old.Json["fileProblem"]!["code"].ShouldBeNull();
        old.Json["fileProblem"]!["message"]!.GetValue<string>().ShouldBe("La importación no se pudo validar: vuelve a subir el archivo.");
        (await GetImportAsync(admin, legacy)).Json!["failureMessage"]!.GetValue<string>().ShouldBe("La importación no se pudo validar: vuelve a subir el archivo.");

        // A validation in progress writes its rows by batches, and a retake deletes them: nothing is shown until it ends.
        var validating = await SeedImportAsync(identity.Database, "Validating");
        await ImportSqlAsync(identity.Database, ImportRow(validating, 4, "Error", """N'[{"column":"centro","message":"x"}]'"""));
        var partial = await GetErrorsAsync(admin, validating, string.Empty);
        partial.Json!["items"]!.AsArray().ShouldBeEmpty();
        partial.Json["fileProblem"].ShouldBeNull();

        // Pages and cursors that are not of this list (also the cursor of another import): 400 with the field.
        foreach (var (target, query, field) in (IEnumerable<(Guid, string, string)>)[
            (validated, "?limit=0", "limit"), (validated, "?limit=201", "limit"), (validated, "?cursor=no-es-un-cursor", "cursor"),
            (failed, $"?cursor={Uri.EscapeDataString(cursor)}", "cursor"),
        ])
        {
            var refused = await GetErrorsAsync(admin, target, query);
            refused.Status.ShouldBe(HttpStatusCode.BadRequest, query);
            refused.Text.ShouldContain(field, Case.Sensitive, query);
        }

        // Another tenant, a narrower scope (who did not upload it) and an import that does not exist: 404, the same answer.
        (await GetErrorsAsync(otherAdmin, validated, string.Empty)).Status.ShouldBe(HttpStatusCode.NotFound, "another tenant");
        (await GetErrorsAsync(scopedHr, validated, string.Empty)).Status.ShouldBe(HttpStatusCode.NotFound, "a narrower scope does not read a file of the whole tenant");
        (await GetErrorsAsync(scopedHr, failed, string.Empty)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetErrorsAsync(admin, Guid.NewGuid(), string.Empty)).Status.ShouldBe(HttpStatusCode.NotFound);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static async Task<Guid> SeedImportAsync(TestDatabase database, string status, string counts = "0, 0, 0, 0", string failureCode = "NULL")
    {
        var id = Guid.CreateVersion7();
        await ImportSqlAsync(database, $"""
            INSERT INTO org.ImportJob (Id, TenantId, Kind, FileSha256, BlobPath, Status, TotalRows, ValidRows, ErrorRows, AppliedRows, FailureCode, QueuedAtUtc,
                RetakeCount, FileCleanupAttempts, CreatedByUserId)
            VALUES ('{id}', @tenant, 'Employees', CRYPT_GEN_RANDOM(32), LOWER(CONVERT(char(36), @tenant)) + '/' + LOWER(CONVERT(char(36), NEWID())), '{status}',
                {counts}, {failureCode}, SYSUTCDATETIME(), 0, 0, NEWID());
            """);
        return id;
    }

    private protected static string ImportRow(Guid job, int row, string status, string errors) => $"""
        INSERT INTO org.ImportJobRow (TenantId, ImportJobId, RowNumber, Status, ErrorsJson) VALUES (@tenant, '{job}', {row}, '{status}', {errors});
        """;

    private protected static async Task<(HttpStatusCode Status, string Text, JsonObject? Json)> GetErrorsAsync(HttpClient client, Guid id, string query)
    {
        using var response = await client.GetAsync($"{Imports}/{id:D}/errors{query}", Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text, text.StartsWith('{') ? JsonNode.Parse(text)!.AsObject() : null);
    }
}
