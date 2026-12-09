using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// What the reads of the exports decide without the database (BLK-F1-029 part 29e-2): the shape of a page, its cursor, and what a summary and a detail
/// show of a row.
/// </summary>
public sealed class ExportReadsTests
{
    private static readonly UserId Viewer = UserId.From(Guid.CreateVersion7());

    private static readonly DateTime RequestedAt = new(2027, 7, 1, 15, 30, 12, 345, DateTimeKind.Utc);

    private static readonly Guid Site = Guid.CreateVersion7();

    private static readonly Guid Worker = Guid.CreateVersion7();

    [Fact]
    public void A_page_filters_by_the_names_of_the_kinds_and_statuses_and_has_from_1_to_200_rows()
    {
        Validate(new ListExportsQuery(Viewer, null, null, null, null)).ShouldBeEmpty();
        Validate(new ListExportsQuery(Viewer, "Authority", "Queued", 1, null)).ShouldBeEmpty();
        Validate(new ListExportsQuery(Viewer, "authority", "queued", 0, null)).ShouldBe(["kind", "status", "limit"], "the names are exact");
        Validate(new ListExportsQuery(Viewer, "0", "5", 201, null)).ShouldBe(["kind", "status", "limit"], "a number is not the name of a kind");
    }

    [Fact]
    public void A_cursor_starts_after_the_last_export_of_its_page_and_only_for_the_same_filters()
    {
        var job = Job(ExportJobStatus.Queued);
        var query = new ListExportsQuery(Viewer, "Authority", null, 10, null);
        var cursor = ListExportsHandler.CursorAfter(job).Encode(ListExportsHandler.Filters(query));

        ListExportsHandler.After(query with { Cursor = cursor }).ShouldBe((RequestedAt, job.Id));
        Validate(query with { Cursor = cursor }).ShouldBeEmpty();
        Validate(query with { Kind = "Payroll", Cursor = cursor }).ShouldBe(["cursor"], "07 §1.5: other filters with an old cursor are a 400");
        Validate(query with { Cursor = "no-es-un-cursor" }).ShouldBe(["cursor"]);
        Validate(query with { Cursor = new NameCursor("-5", job.Id).Encode(ListExportsHandler.Filters(query)) }).ShouldBe(["cursor"], "not a moment");
        Validate(query with { Cursor = new NameCursor("99999999999999999999", job.Id).Encode(ListExportsHandler.Filters(query)) }).ShouldBe(["cursor"]);
    }

    [Fact]
    public void The_period_of_an_export_comes_from_its_filters_and_a_kind_without_one_has_none()
    {
        ExportReads.Period(Filters(Guid.CreateVersion7())).ShouldBe(("2027-01-01", "2027-06-30"));
        ExportReads.Period("{}").ShouldBe((null, null));
        ExportReads.Period("""{"from":"1/1/2027","to":5}""").ShouldBe((null, null));
        ExportReads.Period("not json").ShouldBe((null, null));
    }

    [Fact]
    public void An_authority_export_shows_what_it_covers_and_another_kind_does_not()
    {
        var employer = Guid.CreateVersion7();
        var job = Job(ExportJobStatus.Queued, Filters(employer));

        var scope = ExportReads.Authority(job).ShouldNotBeNull();

        scope.EmployerId.ShouldBe(employer);
        scope.WorkSiteIds.ShouldBe([Site]);
        scope.EmployeeIds.ShouldBe([Worker]);
        scope.IncludeSensitive.ShouldBe(new ExportSensitiveChoice(true, false));
        scope.TemplateId.ShouldBe(job.TemplateId);
        scope.Reference.ShouldBe("Expediente 45/2027");
        ExportReads.Authority(Job(ExportJobStatus.Queued, change: static other => other.Kind = nameof(ExportKind.Payroll))).ShouldBeNull();
        ExportReads.Authority(Job(ExportJobStatus.Queued, """{"employerId":"x"}""")).ShouldBeNull("filters without the shape of 29e-1 are never shown half-read");
    }

    [Fact]
    public void The_cut_shows_once_the_generation_takes_it()
    {
        ExportReads.Cutoff("{}").ShouldBeNull("in the queue");
        ExportReads.Cutoff("""{"basis":"ChainHeadSeq","takenAt":"2027-07-01T15:31:00Z","chains":{}}""")
            .ShouldBe(new ExportCutoff("ChainHeadSeq", "2027-07-01T15:31:00.000Z"));
        ExportReads.Cutoff("""{"basis":"ChainHeadSeq","takenAt":"ayer"}""").ShouldBeNull();
    }

    [Fact]
    public void D39_its_files_can_be_downloaded_from_its_completion_until_they_expire_exactly()
    {
        var expires = Instant.FromDateTimeUtc(RequestedAt).Plus(ExportJobs.FileLifetime);
        var completed = Job(ExportJobStatus.Completed, change: static job => (job.ManifestSha256, job.RowCount) = ([0xAB, 0x01], 12));
        var requester = new Dictionary<UserId, TenantMember> { [Viewer] = new(Viewer, "Ana López", TenantMemberStatus.Active, HasMfa: true, Employee: null) };

        var summary = ExportReads.Summary(completed, requester, expires - Duration.FromMilliseconds(1));

        summary.FilesAvailable.ShouldBeTrue();
        summary.RequestedAt.ShouldBe("2027-07-01T15:30:12.345Z");
        summary.ExpiresAt.ShouldBe("2027-07-08T15:30:12.345Z");
        summary.RequestedBy.ShouldBe(new ExportRequester(Viewer.Value, "Ana López"));
        summary.ManifestSha256.ShouldBe("ab01");
        summary.From.ShouldBe("2027-01-01");
        ExportReads.Summary(completed, requester, expires).FilesAvailable.ShouldBeFalse("they expire at ExpiresAtUtc exactly");
        ExportReads.Summary(Job(ExportJobStatus.Queued), requester, expires - Duration.FromDays(6)).FilesAvailable.ShouldBeFalse("nothing written yet");
        ExportReads.Summary(completed, new Dictionary<UserId, TenantMember>(), expires).RequestedBy.DisplayName.ShouldBeNull("no longer in the tenant");
    }

    [Fact]
    public void The_detail_names_each_file_by_its_name_with_its_hash()
    {
        var job = Job(ExportJobStatus.Completed);
        ExportFile file = new()
        {
            ExportJobId = job.Id, FileName = "jornadas.csv", BlobPath = "x", Sha256 = [0x0F, 0xA0], SizeBytes = 2048, ContentType = "text/csv",
        };

        var view = ExportReads.View(job, new Dictionary<UserId, TenantMember>(), [file], Instant.FromDateTimeUtc(RequestedAt));

        view.Files.ShouldBe([new ExportFileView("jornadas.csv", "jornadas.csv", "0fa0", 2048, "text/csv")]);
        view.Cutoff.ShouldBeNull();
        view.StartedAt.ShouldBeNull();
        view.Authority.ShouldNotBeNull();
    }

    private static string Filters(Guid employer) =>
        RequestAuthorityExportHandler.Filters(new AuthorityExportRequest(
            employer, [Site], [Worker], new LocalDate(2027, 1, 1), new LocalDate(2027, 6, 30), ExportReasonCode.Lawsuit, "Expediente 45/2027", true, false, "El juicio la pide"))
            .ToJsonString();

    private static ExportJob Job(ExportJobStatus status, string? filters = null, Action<ExportJob>? change = null)
    {
        var job = new ExportJob
        {
            Id = Guid.CreateVersion7(),
            Kind = nameof(ExportKind.Authority),
            Status = status.ToString(),
            FiltersJson = filters ?? Filters(Guid.CreateVersion7()),
            TemplateId = Guid.CreateVersion7(),
            ReasonCode = "Lawsuit",
            Reference = "Expediente 45/2027",
            RequestedByUserId = Viewer,
            RequestedAtUtc = RequestedAt,
            ExpiresAtUtc = (Instant.FromDateTimeUtc(RequestedAt) + ExportJobs.FileLifetime).ToDateTimeUtc(),
        };
        change?.Invoke(job);
        return job;
    }

    private static string[] Validate(ListExportsQuery query) => [.. new ListExportsValidator().Validate(query).SelectMany(static error => error.FieldErrors!.Keys)];
}
