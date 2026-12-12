using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Dashboards;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Reports;
using Jornada.Modules.Reporting.Tests.Exports;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Dashboards;

/// <summary>
/// The CSV of the list of "Mi equipo hoy" (07 <c>GET /team/today/export</c>, 04 REP-003 "CSV de la lista", UX-050 "Exportar lista", RF-REP-012; BLK-F1-032
/// part 32e-2): the exact text of the file, the states and work modes in es-MX, the guard against formulas, the board read once with its names 200 at a
/// time, the audit entry and the limit of 10,000 lines. Synthetic workers, ids and names, no personal data (11 §3.4).
/// </summary>
public sealed class TeamTodayExportTests
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private static readonly Instant Now = Instant.FromUtc(2027, 3, 10, 16, 0);

    private static readonly UserId Viewer = UserId.From(new Guid("7e000000-0000-0000-0000-0000000000f1"));

    private static readonly Guid Ana = new("7e000000-0000-0000-0000-000000000011");

    private static readonly Guid Nandu = new("7e000000-0000-0000-0000-000000000012");

    private static readonly Guid Left = new("7e000000-0000-0000-0000-000000000013");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_REP_012_CA2_the_list_is_one_line_per_person_by_urgency_with_its_accents_its_hours_in_the_zone_of_the_site_and_its_flags_in_es_MX()
    {
        var board = Board(
            "22:00",
            Entry(Nandu, "NotRegistered", clockIn: null, start: "22:00", "OnSite", "MissingPunch"),
            Entry(Ana, "Working", clockIn: "21:57", start: "22:00", "Remote", "UnderReview", "WithoutAgreement"),
            Entry(Left, "NotScheduled", clockIn: null, start: null, "Field"));
        var names = Names((Nandu, "Ñandú Pérez"), (Ana, "Ana Zamora"));

        var text = await WriteAsync(TeamTodayCsv.Table(board, names), ',');

        text.ShouldBe(
            "Id del trabajador,Trabajador,Estado,Entrada,Entrada programada,Zona horaria,Modalidad,En revisión,Marcaje faltante,Sin convenio\r\n"
            + $"{Nandu:D},Ñandú Pérez,Sin registrar,,22:00,America/Tijuana,Presencial,No,Sí,No\r\n"
            + $"{Ana:D},Ana Zamora,Trabajando,21:57,22:00,America/Tijuana,Remoto,Sí,No,Sí\r\n"
            + $"{Left:D},,No programado hoy,,,America/Tijuana,Campo,No,No,No\r\n",
            "the worker Organization no longer names has an empty name, never another one");
    }

    [Theory]
    [InlineData("NotRegistered", "Sin registrar")]
    [InlineData("Pending", "Por llegar")]
    [InlineData("Working", "Trabajando")]
    [InlineData("OnBreak", "En pausa")]
    [InlineData("Finished", "Salió")]
    [InlineData("NotScheduled", "No programado hoy")]
    public void S3_each_state_has_its_word_of_UX_050_never_Falta(string state, string label) => TeamTodayCsv.State(state).ShouldBe(label);

    [Fact]
    public void A_state_or_a_work_mode_outside_the_vocabulary()
    {
        Should.Throw<ArgumentOutOfRangeException>(static () => TeamTodayCsv.State("Absent"));
        TeamTodayCsv.WorkMode("OnSite").ShouldBe("Presencial");
        TeamTodayCsv.WorkMode("Remote").ShouldBe("Remoto");
        TeamTodayCsv.WorkMode("Field").ShouldBe("Campo");
        TeamTodayCsv.WorkMode("Hybrid").ShouldBe("Hybrid", "a work mode the list does not know goes as it comes, never as another");
    }

    [Fact]
    public async Task SEC_a_name_that_starts_a_formula_is_neutralized_and_one_with_the_separator_goes_quoted()
    {
        var board = Board(null, Entry(Ana, "Working", "08:57", "09:00", "OnSite"), Entry(Nandu, "Working", "08:58", "09:00", "OnSite"));

        var text = await WriteAsync(TeamTodayCsv.Table(board, Names((Ana, "=HYPERLINK(\"x\")"), (Nandu, "Pérez; Ñandú"))), ';');

        var lines = text.Split("\r\n");
        lines[1].ShouldStartWith($"{Ana:D};\"'=HYPERLINK(\"\"x\"\")\";Trabajando;");
        lines[2].ShouldStartWith($"{Nandu:D};\"Pérez; Ñandú\";Trabajando;");
    }

    [Fact]
    public void The_name_of_the_file_is_the_code_the_date_and_the_shift_nothing_personal()
    {
        TeamTodayCsv.FileName(Board("22:00")).ShouldBe("REP-003_2027-03-10_2200.csv");
        TeamTodayCsv.FileName(Board(null)).ShouldBe("REP-003_2027-03-10.csv");
    }

    [Fact]
    public async Task An_export_reads_the_board_once_names_its_people_200_at_a_time_and_writes_its_audit_entry_last_without_names()
    {
        var entries = Enumerable.Range(0, 450).Select(static index => Entry(Worker(index), "Working", "08:57", "09:00", "OnSite")).ToArray();
        var boards = new AnsweringBoards(Board("22:00", entries));
        var organization = new OrganizationDouble(profile: null);
        foreach (var index in Enumerable.Range(0, 450))
        {
            organization.Names[EmployeeId.From(Worker(index))] = $"Persona {index}";
        }

        var trail = new RecordingTrail();
        var command = new ExportTeamTodayCommand(Viewer, EmployeeScope.WholeTenant, "direct", "22:00", Date: null, "semicolon");

        var result = await new ExportTeamTodayHandler(organization, boards, trail, new FixedClock(Now)).Handle(command, Token);

        var file = result.Value;
        boards.Asked.ShouldHaveSingleItem().ShouldBe((Viewer, EmployeeScope.WholeTenant, "direct", "22:00", (string?)null, Now));
        organization.NamesAsked.ShouldBe([200, 200, 50], "Organization reads at most 200 names at once");
        file.Lines.ShouldBe(450);
        file.FileName.ShouldBe("REP-003_2027-03-10_2200.csv");
        file.Content.Take(3).ShouldBe(Bom);
        var text = Encoding.UTF8.GetString(file.Content, 3, file.Content.Length - 3);
        text.ShouldStartWith("Id del trabajador;Trabajador;Estado;");
        text.ShouldContain($"{Worker(449):D};Persona 449;Trabajando;08:57;09:00;");
        file.Sha256.ShouldBe(Convert.ToHexStringLower(SHA256.HashData(file.Content)));

        var entry = trail.Records.ShouldHaveSingleItem();
        (entry.Action, entry.EntityType, entry.EntityId).ShouldBe(("ReportExported", "Report", "REP-003"));
        entry.Scope.ShouldNotBeNull();
        entry.Scope.ToJsonString().ShouldBe(
            """{"reportCode":"REP-003","date":"2027-03-10","dateAsked":null,"scope":"direct","shift":"22:00","format":"csv","separator":"semicolon"}""");
        entry.Changes.Cast<PlainChange>().Select(static change => (change.Field, change.After!.ToJsonString())).ShouldBe(
            [("lines", "450"), ("sha256", JsonValue.Create(file.Sha256).ToJsonString())]);
    }

    [Fact]
    public async Task A_board_refused_is_that_error_with_no_names_and_no_audit_entry()
    {
        var refused = GetTeamTodayValidator.Invalid("date", "La fecha va en formato aaaa-mm-dd y es la de hoy o la de ayer.");
        var organization = new OrganizationDouble(profile: null);
        var trail = new RecordingTrail();

        var result = await new ExportTeamTodayHandler(organization, new AnsweringBoards(refused), trail, new FixedClock(Now))
            .Handle(new ExportTeamTodayCommand(Viewer, EmployeeScope.WholeTenant, null, null, "2027-03-01", null), Token);

        result.Error.ShouldBe(refused);
        organization.NamesAsked.ShouldBeEmpty();
        trail.Records.ShouldBeEmpty();
    }

    [Fact]
    public async Task More_than_10000_people_is_422_ReportTooLarge_before_reading_a_name_and_10000_are_a_file()
    {
        var organization = new OrganizationDouble(profile: null);
        var trail = new RecordingTrail();
        var command = new ExportTeamTodayCommand(Viewer, EmployeeScope.WholeTenant, null, null, null, null);
        var tooMany = Board(null, [.. Enumerable.Range(0, ReportCatalog.MaxRows + 1).Select(static index => Entry(Worker(index), "Working", null, null, "OnSite"))]);

        var refused = await new ExportTeamTodayHandler(organization, new AnsweringBoards(tooMany), trail, new FixedClock(Now)).Handle(command, Token);

        (refused.Error!.Type, refused.Error.Code).ShouldBe((ErrorType.BusinessRule, ReportErrors.TooLarge));
        organization.NamesAsked.ShouldBeEmpty();
        trail.Records.ShouldBeEmpty();

        var enough = Board(null, [.. Enumerable.Range(0, ReportCatalog.MaxRows).Select(static index => Entry(Worker(index), "Working", null, null, "OnSite"))]);
        var file = await new ExportTeamTodayHandler(organization, new AnsweringBoards(enough), trail, new FixedClock(Now)).Handle(command, Token);
        file.Value.Lines.ShouldBe(ReportCatalog.MaxRows);
        organization.NamesAsked.Count.ShouldBe(ReportCatalog.MaxRows / IOrganizationQueries.MaxEmployeeDisplayNames);
    }

    [Fact]
    public async Task SEC_029_a_scope_that_reaches_nobody_exports_the_empty_list_of_the_screen_never_a_403_to_a_role_of_the_matrix()
    {
        var boards = new AnsweringBoards(Board(null));
        var trail = new RecordingTrail();

        var result = await new ExportTeamTodayHandler(new OrganizationDouble(profile: null), boards, trail, new FixedClock(Now))
            .Handle(new ExportTeamTodayCommand(Viewer, EmployeeScope.Nothing, null, null, null, null), Token);

        result.IsFailure.ShouldBeFalse("a manager without an employee record holds Team.Export: the list shows them nobody");
        boards.Asked.ShouldHaveSingleItem().Scope.IsNothing.ShouldBeTrue();
        result.Value.Lines.ShouldBe(0);
        Encoding.UTF8.GetString(result.Value.Content, 3, result.Value.Content.Length - 3).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length.ShouldBe(1);
        trail.Records.ShouldHaveSingleItem();
    }

    [Fact]
    public void The_shape_of_an_export_is_the_one_of_the_list_plus_the_separator()
    {
        var validator = new ExportTeamTodayValidator();

        validator.Validate(new ExportTeamTodayCommand(Viewer, EmployeeScope.WholeTenant, "chain", "22:00", "2027-03-10", "tab")).ShouldBeEmpty();
        validator.Validate(new ExportTeamTodayCommand(Viewer, EmployeeScope.WholeTenant, "todos", "22", null, "pipe"))
            .Select(static error => error.FieldErrors!.Keys.Single())
            .ShouldBe(["scope", "shift", "separator"]);
    }

    private static Guid Worker(int index) => new($"7e000000-0000-0000-0001-{index:D12}");

    private static TeamTodayBoard Board(string? shift, params TeamTodayEntry[] entries) =>
        new(
            "2027-03-10T16:00:00Z",
            "2027-03-10",
            shift,
            new TeamTodayCounters(entries.Length, 0, 0, 0, null, null, 0, null, null, null, null, null),
            [],
            entries);

    private static TeamTodayEntry Entry(Guid worker, string state, string? clockIn, string? start, string workMode, params string[] flags) =>
        new(worker, state, state, FirstClockIn: null, ExpectedStart: null, workMode, flags, new TeamTodayLocal("America/Tijuana", clockIn, start));

    private static Dictionary<EmployeeId, string> Names(params (Guid Worker, string Name)[] names) =>
        names.ToDictionary(static name => EmployeeId.From(name.Worker), static name => name.Name);

    private static async Task<string> WriteAsync(ReportTable table, char separator)
    {
        using var output = new MemoryStream();
        await CsvExportWriter.WriteAsync(output, separator, table.Headers, table.Text, table.Lines, Token);
        var bytes = output.ToArray();
        bytes.Take(3).ShouldBe(Bom);
        return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
    }

    private sealed class AnsweringBoards(Result<TeamTodayBoard> answer) : ITeamTodayBoards
    {
        public AnsweringBoards(TeamTodayBoard board)
            : this(Result.Success(board))
        {
        }

        public AnsweringBoards(Error error)
            : this(Result.Failure<TeamTodayBoard>(error))
        {
        }

        public List<(UserId Viewer, EmployeeScope Scope, string? Reach, string? Shift, string? Date, Instant Now)> Asked { get; } = [];

        public Task<Result<TeamTodayBoard>> ReadAsync(
            UserId viewer, EmployeeScope scope, string? reachText, string? shiftText, string? dateText, Instant now, CancellationToken cancellationToken)
        {
            Asked.Add((viewer, scope, reachText, shiftText, dateText, now));
            return Task.FromResult(answer);
        }
    }

    private sealed class RecordingTrail : IAuditTrail
    {
        public List<AuditRecord> Records { get; } = [];

        public Task<long> RecordAsync(AuditRecord record, CancellationToken cancellationToken)
        {
            Records.Add(record);
            return Task.FromResult((long)Records.Count);
        }
    }

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
