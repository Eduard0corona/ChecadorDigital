using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The rules of an authority export request (RF-AUT-001, RF-AUT-002 CA2, RF-AUT-005 CA1, UX-075): without reason or reference it is not generated, the
/// sensitive needs a justification, and the period ends today at the latest.
/// </summary>
public sealed class AuthorityExportRequestsTests
{
    private static readonly LocalDate Today = new(2027, 7, 15);
    private static readonly Guid Employer = Guid.CreateVersion7();
    private static readonly Guid SiteA = Guid.CreateVersion7();
    private static readonly Guid SiteB = Guid.CreateVersion7();
    private static readonly Guid Worker = Guid.CreateVersion7();

    private static readonly AuthorityExportInput Valid = new(
        Employer,
        [SiteA],
        null,
        new LocalDate(2027, 1, 1),
        new LocalDate(2027, 6, 30),
        "Inspection",
        "Orden de inspección STPS/123/2027",
        IncludeCoordinates: false,
        IncludeSelfies: false,
        SensitiveJustification: null);

    [Fact]
    public void A_request_with_reason_reference_and_a_past_period_passes_normalised()
    {
        var request = AuthorityExportRequests.Check(
            Valid with { WorkSiteIds = [SiteA, SiteB, SiteA], EmployeeIds = [Worker, Worker], Reference = "  Expediente 45/2027  " },
            Today,
            out var problems);

        problems.ShouldBeEmpty();
        request.ShouldNotBeNull();
        request.WorkSiteIds.ShouldBe([SiteA, SiteB]);
        request.EmployeeIds.ShouldBe([Worker]);
        request.Reason.ShouldBe(ExportReasonCode.Inspection);
        request.Reference.ShouldBe("Expediente 45/2027");
        request.IncludesSensitive.ShouldBeFalse();
        request.SensitiveJustification.ShouldBeNull();
    }

    [Fact]
    public void No_work_sites_and_no_workers_mean_the_whole_employer()
    {
        var request = AuthorityExportRequests.Check(Valid with { WorkSiteIds = null, EmployeeIds = [] }, Today, out var problems);

        problems.ShouldBeEmpty();
        request!.WorkSiteIds.ShouldBeEmpty();
        request.EmployeeIds.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Inspection")]
    [InlineData("Lawsuit")]
    [InlineData("InternalAudit")]
    [InlineData("EmployeeRequest")]
    [InlineData("Other")]
    public void Each_reason_of_RF_AUT_005_passes(string code) =>
        AuthorityExportRequests.Check(Valid with { ReasonCode = code }, Today, out _)!.Reason.ToString().ShouldBe(code);

    [Theory]
    [InlineData(null, "Orden 1", "reasonCode")]
    [InlineData("", "Orden 1", "reasonCode")]
    [InlineData("  ", "Orden 1", "reasonCode")]
    [InlineData("Inspection", null, "reference")]
    [InlineData("Inspection", "", "reference")]
    [InlineData("Inspection", "   ", "reference")]
    public void Without_reason_or_reference_it_is_not_generated(string? reason, string? reference, string field)
    {
        AuthorityExportRequests.Check(Valid with { ReasonCode = reason, Reference = reference }, Today, out var problems).ShouldBeNull();

        problems.ShouldContain(problem => problem.Code == ExportErrors.ExportReasonRequired && problem.Field == field);
        AuthorityExportRequests.CodeOf(problems).ShouldBe(ExportErrors.ExportReasonRequired);
    }

    [Theory]
    [InlineData("inspection")]
    [InlineData("0")]
    [InlineData("4")]
    [InlineData("Inspection, Lawsuit")]
    [InlineData("Inspección")]
    public void A_reason_that_is_not_one_of_the_list_by_its_exact_name_is_invalid(string reason)
    {
        AuthorityExportRequests.Check(Valid with { ReasonCode = reason }, Today, out var problems).ShouldBeNull();

        problems.ShouldBe([new ExportRequestProblem(
            ErrorCodes.ValidationFailed, "reasonCode", "El motivo es inspección, juicio, auditoría interna, solicitud del trabajador u otro.")]);
    }

    [Fact]
    public void A_reference_longer_than_its_column_is_invalid()
    {
        AuthorityExportRequests.Check(Valid with { Reference = new string('x', AuthorityExportRequests.MaxReferenceLength + 1) }, Today, out var problems)
            .ShouldBeNull();

        problems.ShouldBe([new ExportRequestProblem(ErrorCodes.ValidationFailed, "reference", "La referencia tiene a lo más 120 caracteres.")]);
        AuthorityExportRequests.Check(Valid with { Reference = new string('x', AuthorityExportRequests.MaxReferenceLength) }, Today, out _).ShouldNotBeNull();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Including_coordinates_or_photos_needs_a_justification(bool coordinates, bool selfies)
    {
        var input = Valid with { IncludeCoordinates = coordinates, IncludeSelfies = selfies };

        foreach (var justification in new[] { null, string.Empty, "   " })
        {
            AuthorityExportRequests.Check(input with { SensitiveJustification = justification }, Today, out var problems).ShouldBeNull();
            problems.ShouldBe([new ExportRequestProblem(
                ExportErrors.SensitiveExportJustificationRequired,
                "sensitiveJustification",
                "Escribe por qué incluyes coordenadas exactas o fotos; queda en la bitácora.")]);
            AuthorityExportRequests.CodeOf(problems).ShouldBe(ExportErrors.SensitiveExportJustificationRequired);
        }

        var request = AuthorityExportRequests.Check(input with { SensitiveJustification = " Juicio por despido: se disputa el lugar " }, Today, out var none);
        none.ShouldBeEmpty();
        request!.IncludesSensitive.ShouldBeTrue();
        request.IncludeCoordinates.ShouldBe(coordinates);
        request.IncludeSelfies.ShouldBe(selfies);
        request.SensitiveJustification.ShouldBe("Juicio por despido: se disputa el lugar");
    }

    [Fact]
    public void A_justification_without_anything_sensitive_is_dropped_and_a_long_one_is_invalid()
    {
        AuthorityExportRequests.Check(Valid with { SensitiveJustification = "Por si acaso" }, Today, out _)!.SensitiveJustification.ShouldBeNull();

        var tooLong = Valid with { IncludeCoordinates = true, SensitiveJustification = new string('x', AuthorityExportRequests.MaxJustificationLength + 1) };
        AuthorityExportRequests.Check(tooLong, Today, out var problems).ShouldBeNull();
        problems.ShouldBe([new ExportRequestProblem(ErrorCodes.ValidationFailed, "sensitiveJustification", "La justificación tiene a lo más 400 caracteres.")]);
    }

    [Fact]
    public void The_period_has_its_dates_in_order_and_ends_today_at_the_latest()
    {
        AuthorityExportRequests.Check(Valid with { From = new LocalDate(2027, 7, 1), To = Today }, Today, out var none).ShouldNotBeNull();
        none.ShouldBeEmpty();
        AuthorityExportRequests.Check(Valid with { From = Today, To = Today }, Today, out _).ShouldNotBeNull();

        AuthorityExportRequests.Check(Valid with { From = new LocalDate(2027, 7, 1), To = Today.PlusDays(1) }, Today, out var future).ShouldBeNull();
        future.ShouldBe([new ExportRequestProblem(ErrorCodes.ValidationFailed, "to", "El periodo termina hoy a más tardar.")]);

        AuthorityExportRequests.Check(Valid with { From = new LocalDate(2027, 6, 30), To = new LocalDate(2027, 6, 29) }, Today, out var reversed).ShouldBeNull();
        reversed.ShouldBe([new ExportRequestProblem(ErrorCodes.ValidationFailed, "to", "La fecha final no puede ser anterior a la inicial.")]);
    }

    [Fact]
    public void The_period_is_of_at_most_five_years_and_the_message_gives_the_limit()
    {
        var to = new LocalDate(2027, 6, 30);

        AuthorityExportRequests.Check(Valid with { From = new LocalDate(2022, 6, 30), To = to }, Today, out var none).ShouldNotBeNull();
        none.ShouldBeEmpty();
        AuthorityExportRequests.Check(Valid with { From = new LocalDate(2022, 6, 29), To = to }, Today, out var problems).ShouldBeNull();

        problems.ShouldBe([new ExportRequestProblem(
            ErrorCodes.ValidationFailed, "from", "El periodo es de a lo más 5 años: para terminar el 30/06/2027 empieza el 30/06/2022 o después.")]);
        AuthorityExportRequests.CodeOf(problems).ShouldBe(ErrorCodes.ValidationFailed);
    }

    [Fact]
    public void An_empty_employer_or_an_empty_or_excessive_list_is_invalid()
    {
        var sites = Enumerable.Range(0, AuthorityExportRequests.MaxWorkSites + 1).Select(static _ => Guid.CreateVersion7()).ToList();
        var workers = Enumerable.Range(0, AuthorityExportRequests.MaxEmployees + 1).Select(static _ => Guid.CreateVersion7()).ToList();

        AuthorityExportRequests.Check(Valid with { EmployerId = Guid.Empty }, Today, out var employer).ShouldBeNull();
        AuthorityExportRequests.Check(Valid with { WorkSiteIds = [SiteA, Guid.Empty] }, Today, out var emptySite).ShouldBeNull();
        AuthorityExportRequests.Check(Valid with { WorkSiteIds = sites }, Today, out var manySites).ShouldBeNull();
        AuthorityExportRequests.Check(Valid with { EmployeeIds = [Guid.Empty] }, Today, out var emptyWorker).ShouldBeNull();
        AuthorityExportRequests.Check(Valid with { EmployeeIds = workers }, Today, out var manyWorkers).ShouldBeNull();

        employer.Single().Field.ShouldBe("employerId");
        emptySite.Single().Field.ShouldBe("workSiteIds");
        manySites.Single().Field.ShouldBe("workSiteIds");
        emptyWorker.Single().Field.ShouldBe("employeeIds");
        manyWorkers.Single().Field.ShouldBe("employeeIds");
        AuthorityExportRequests.Check(Valid with { WorkSiteIds = [.. sites.Take(AuthorityExportRequests.MaxWorkSites)] }, Today, out _).ShouldNotBeNull();
        AuthorityExportRequests.Check(Valid with { EmployeeIds = [.. workers.Take(AuthorityExportRequests.MaxEmployees), workers[0]] }, Today, out _)
            .ShouldNotBeNull();
    }

    [Fact]
    public void With_several_problems_the_reason_answers_first_then_the_justification()
    {
        var all = Valid with { ReasonCode = null, IncludeCoordinates = true, To = Today.PlusDays(3) };
        var withoutReason = all with { ReasonCode = "Lawsuit" };

        AuthorityExportRequests.Check(all, Today, out var problems).ShouldBeNull();
        problems.Select(static problem => problem.Field).ShouldBe(["to", "reasonCode", "sensitiveJustification"]);
        AuthorityExportRequests.CodeOf(problems).ShouldBe(ExportErrors.ExportReasonRequired);
        AuthorityExportRequests.Check(withoutReason, Today, out problems).ShouldBeNull();
        AuthorityExportRequests.CodeOf(problems).ShouldBe(ExportErrors.SensitiveExportJustificationRequired);
        Should.Throw<ArgumentException>(() => AuthorityExportRequests.CodeOf([]));
    }
}
