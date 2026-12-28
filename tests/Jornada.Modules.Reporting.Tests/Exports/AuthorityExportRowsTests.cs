using System.Security.Cryptography;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The rows of the three data sets (BLK-F1-029 part 29g-1): every field of the vocabulary has a value of its kind, so a template that names any of them
/// writes it; and the stream that hashes what an export writes.
/// </summary>
public sealed class AuthorityExportRowsTests
{
    private static readonly Guid Site = Guid.Parse("0199d000-0000-7000-8000-0000000005a1");

    private static readonly EmployerProfile Employer = new(
        Guid.Parse("0199d000-0000-7000-8000-0000000000e1"), "Comercial del Norte, S.A. de C.V.", "CNO010101AB1", [new(Guid.CreateVersion7(), "Y1234567890", null, true)]);

    private static readonly ExportRowParty Party = new(Employer, Site, new WorkSiteLabel(Site, "MTY", "Planta Monterrey"), "001", "Ana Torres");

    private static readonly string[] SharedFields =
        ["employer.legalName", "employer.rfc", "employer.registrationNumber", "workSite.code", "workSite.name", "employee.number", "employee.name"];

    public static TheoryData<string> Datasets => [.. ExportVocabulary.Datasets];

    [Theory]
    [MemberData(nameof(Datasets))]
    public void Every_field_of_a_data_set_has_a_value_of_its_kind(string dataset)
    {
        var row = Row(dataset);

        foreach (var field in ExportVocabulary.FieldsOf(dataset)!.Values)
        {
            Should.NotThrow(() => ExportCellFormatter.Format(field, ExportColumnFormat.Default, row.Value(field.Key)), field.Key);
        }
    }

    [Theory]
    [MemberData(nameof(Datasets))]
    public void A_field_of_another_data_set_fails_instead_of_being_written_empty(string dataset)
    {
        Should.Throw<InvalidOperationException>(() => Row(dataset).Value("workday.unknown")).Message.ShouldContain(dataset);
    }

    [Fact]
    public void A_reference_to_the_chain_is_the_entryHash_the_row_was_given_and_fails_when_it_was_given_none_instead_of_being_written_empty()
    {
        var hash = SHA256.HashData("entry 3"u8);
        var workday = ExportFacts.Workday(new LocalDate(2027, 3, 3), Employer.EmployerId, Site, "America/Monterrey", null, null);
        var punch = ExportFacts.Punch(Employer.EmployerId, Site, Instant.FromUtc(2027, 3, 3, 15, 0), "America/Monterrey", "America/Monterrey");

        ((ReadOnlyMemory<byte>)new PunchExportRow(Party, punch, workday.Date, hash).Value(ExportVocabulary.PunchEntryHash)!).ToArray().ShouldBe(hash);
        ((IReadOnlyList<ReadOnlyMemory<byte>>)new WorkdayExportRow(Party, workday, DateTimeZone.Utc, DateTimeZone.Utc, []).Value(ExportVocabulary.WorkdayEntryHashes)!)
            .ShouldBeEmpty("a workday without punches references no entry");
        Should.Throw<InvalidOperationException>(() => new PunchExportRow(Party, punch, workday.Date).Value(ExportVocabulary.PunchEntryHash))
            .Message.ShouldContain(ExportVocabulary.PunchEntryHash);
        Should.Throw<InvalidOperationException>(() => new WorkdayExportRow(Party, workday, DateTimeZone.Utc, DateTimeZone.Utc).Value(ExportVocabulary.WorkdayEntryHashes))
            .Message.ShouldContain(ExportVocabulary.WorkdayEntryHashes);
    }

    [Fact]
    public void The_shared_fields_are_the_employer_with_the_registration_of_the_work_site_the_work_site_and_the_worker()
    {
        var row = Row(ExportVocabulary.Employees);

        SharedFields.Select(row.Value)
            .ShouldBe(["Comercial del Norte, S.A. de C.V.", "CNO010101AB1", "Y1234567890", "MTY", "Planta Monterrey", "001", "Ana Torres"]);
        var without = new EmployeeExportRow(Party with { WorkSiteId = null, WorkSite = null }, Employment(), null);
        (without.Value("workSite.code"), without.Value("workSite.name"), without.Value("assignment.start"), without.Value("assignment.end"))
            .ShouldBe((null, null, null, null));
    }

    [Fact]
    public void The_end_of_an_adscription_is_its_last_day_as_the_end_of_a_relation_is()
    {
        var row = new EmployeeExportRow(Party, Employment(), new AdscriptionPeriod(Site, "America/Monterrey", new LocalDate(2027, 1, 1), new LocalDate(2027, 3, 10)));

        row.Value("assignment.start").ShouldBe(new LocalDate(2027, 1, 1));
        row.Value("assignment.end").ShouldBe(new LocalDate(2027, 3, 9), "06 ENT-EmployeeAssignment ValidTo is the first day after it");
        row.Value("employment.end").ShouldBe(new LocalDate(2027, 3, 15));
    }

    [Fact]
    public void The_flags_of_a_workday_are_the_names_of_its_states()
    {
        WorkdayExportRow.Flags(WorkdayStates.None).ShouldBeEmpty();
        WorkdayExportRow.Flags(WorkdayStates.Open | WorkdayStates.Exempt | WorkdayStates.PostClose).ShouldBe(["Open", "PostClose", "Exempt"]);
    }

    [Fact]
    public void RN_026_a_break_without_its_type_is_exported_as_a_pending_concept_and_a_workday_of_an_older_calculation_as_unknown()
    {
        // RN-225 export_as_pending: the minutes as they are and the provisional mark; never zero for what an older calculation did not know.
        var date = new LocalDate(2027, 3, 3);
        WorkdayExportRow Row(WorkdayStates flags, int? minutes) => new(
            Party, ExportFacts.Workday(date, Employer.EmployerId, Site, "America/Monterrey", null, null, flags: flags, unclassifiedBreakMinutes: minutes),
            DateTimeZone.Utc, DateTimeZone.Utc);

        var pending = Row(WorkdayStates.Provisional | WorkdayStates.UnclassifiedBreakPending, 30);
        (pending.Value("workday.unclassifiedBreakMinutes"), pending.Value("workday.unclassifiedBreakPending")).ShouldBe(((object?)30, (object?)true));
        ((IReadOnlyList<string>)pending.Value("workday.flags")!).ShouldBe(["Provisional", "UnclassifiedBreakPending"], "the column of the flags of every template says it");

        var none = Row(WorkdayStates.None, 0);
        (none.Value("workday.unclassifiedBreakMinutes"), none.Value("workday.unclassifiedBreakPending")).ShouldBe(((object?)0, (object?)false));

        var older = Row(WorkdayStates.Provisional, null);
        (older.Value("workday.unclassifiedBreakMinutes"), older.Value("workday.unclassifiedBreakPending")).ShouldBe(((object?)null, (object?)null));
    }

    [Fact]
    public void The_clock_a_device_declared_is_written_as_it_declared_it_with_its_offset()
    {
        var punch = ExportFacts.Punch(Employer.EmployerId, Site, Instant.FromUtc(2027, 3, 3, 15, 0), "America/Tijuana", "America/Monterrey") with
        {
            DeviceClock = new LocalDateTime(2027, 3, 3, 7, 0, 5, 250).WithOffset(Offset.FromHours(-8)),
        };

        new PunchExportRow(Party, punch, new LocalDate(2027, 3, 3)).Value("punch.deviceClock").ShouldBe("2027-03-03T07:00:05.25-08:00");
    }

    [Fact]
    public async Task The_stream_of_a_file_passes_every_byte_on_and_gives_their_sha256_and_count_without_closing_what_it_wraps()
    {
        var destination = new KeptStream();
        byte[] first = [1, 2, 3];
        byte[] second = [4, 5];
        using (var stream = new ExportFileStream(destination))
        {
            (stream.CanWrite, stream.CanRead, stream.CanSeek).ShouldBe((true, false, false));
            stream.Write(first, 0, first.Length);
            await stream.WriteAsync(second, TestContext.Current.CancellationToken);
            stream.WriteByte(6);
            (stream.Length, stream.Position).ShouldBe((6, 6));
            stream.Sha256().ShouldBe(SHA256.HashData([1, 2, 3, 4, 5, 6]));
            stream.Sha256().ShouldBe(SHA256.HashData([1, 2, 3, 4, 5, 6]), "the hash is taken once");
            Should.Throw<InvalidOperationException>(() => stream.WriteByte(7), "nothing is written after the hash");
            Should.Throw<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        }

        destination.Closed.ShouldBeFalse();
        destination.Bytes.ShouldBe([1, 2, 3, 4, 5, 6]);
    }

    private static EmployerEmployment Employment() =>
        new(EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-00000000a001")), Guid.CreateVersion7(), "001", new LocalDate(2020, 1, 1), new LocalDate(2027, 3, 15), []);

    private static IExportRow Row(string dataset) => dataset switch
    {
        ExportVocabulary.Workdays => new WorkdayExportRow(
            Party,
            ExportFacts.Workday(
                new LocalDate(2027, 3, 3), Employer.EmployerId, Site, "America/Monterrey", Instant.FromUtc(2027, 3, 3, 15, 0), Instant.FromUtc(2027, 3, 4, 0, 0)),
            DateTimeZone.Utc,
            DateTimeZone.Utc,
            [SHA256.HashData("entry 3"u8), SHA256.HashData("entry 4"u8)]),
        ExportVocabulary.Punches => new PunchExportRow(
            Party,
            ExportFacts.Punch(Employer.EmployerId, Site, Instant.FromUtc(2027, 3, 3, 15, 0), "America/Tijuana", "America/Monterrey") with
            {
                DeviceClock = new LocalDateTime(2027, 3, 3, 7, 0).WithOffset(Offset.FromHours(-8)),
                Coordinates = new PunchCoordinates(25.6866m, -100.3161m, 12, false, false),
            },
            new LocalDate(2027, 3, 3),
            SHA256.HashData("entry 3"u8)),
        ExportVocabulary.Employees => new EmployeeExportRow(
            Party, Employment(), new AdscriptionPeriod(Site, "America/Monterrey", new LocalDate(2020, 1, 1), null)),
        _ => throw new ArgumentOutOfRangeException(nameof(dataset), dataset, "Not a data set of the vocabulary."),
    };
}
