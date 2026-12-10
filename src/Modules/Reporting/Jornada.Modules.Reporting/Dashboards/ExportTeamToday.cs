using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Application.Auditing;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Domain.Dashboards;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Reports;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Dashboards;

/// <summary>
/// The CSV of the list of "Mi equipo hoy" (07 <c>GET /team/today/export</c>; 04 REP-003 "CSV de la lista"; UX-050 "Exportar lista"; BLK-F1-032 part
/// 32e-2): every person of the board, by urgency, with the same filters as the list.
/// </summary>
/// <param name="Viewer">Who exports.</param>
/// <param name="Scope">Their scope of <c>Team.Export</c>.</param>
/// <param name="Reach">The parameter <c>scope</c>: <c>direct</c>, <c>chain</c> or nothing.</param>
/// <param name="Shift">The parameter <c>shift</c>: the start of a shift, <c>HH:mm</c>.</param>
/// <param name="Date">The parameter <c>date</c>: today or yesterday, <c>yyyy-MM-dd</c>.</param>
/// <param name="Separator"><c>comma</c> (or nothing), <c>semicolon</c> or <c>tab</c>, as in the export of a report.</param>
internal sealed record ExportTeamTodayCommand(UserId Viewer, EmployeeScope Scope, string? Reach, string? Shift, string? Date, string? Separator)
    : ICommand<ReportFile>
{
    /// <summary>The list with the same filters, from its first person (the shapes of the parameters are those of the list).</summary>
    public GetTeamTodayQuery List => new(Viewer, Scope, Reach, Shift, Date, Limit: null, Cursor: null);
}

/// <summary>The shape of the export of the list: the one of the list (<see cref="GetTeamTodayValidator"/>), plus the separator.</summary>
internal sealed class ExportTeamTodayValidator : IValidator<ExportTeamTodayCommand>
{
    private static readonly GetTeamTodayValidator List = new();

    public IReadOnlyList<Error> Validate(ExportTeamTodayCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [.. List.Validate(instance.List)];
        if (!ReportExports.TryParseSeparator(instance.Separator, out _))
        {
            errors.Add(Error.InvalidField("separator", ErrorCodes.ValidationFailed, "El separador es comma, semicolon o tab."));
        }

        return errors;
    }
}

/// <summary>
/// Writes the CSV of the list of "Mi equipo hoy": the board as the list reads it (<see cref="ITeamTodayBoards"/>, the same cache), every person of it with
/// their name, read from Organization 200 at a time, and the audit entry of the export, last, with its filters, its lines and the SHA-256 of the file.
/// </summary>
/// <remarks>
/// <para>
/// SUPUESTO (04 REP-003, 07 <c>GET /team/today</c>): <c>Team.Export</c> holds the manager (their team), HR and the administrator; the read of support does
/// not export. A role of the matrix is never refused here (SEC-029): a scope that reaches nobody (a manager without an employee record) exports the empty
/// list the screen shows, with its header.
/// </para>
/// <para>
/// SUPUESTO: the file is the whole board read once, not the pages of the list one after another, so nobody appears twice or not at all when the board is
/// computed again between two pages (S16 of the list); its counters are not in it (04: "CSV de la lista"). More than 10,000 people is 422
/// <c>ReportTooLarge</c>, as in the export of a report.
/// </para>
/// </remarks>
internal sealed class ExportTeamTodayHandler(IOrganizationQueries organization, ITeamTodayBoards boards, IAuditTrail audit, IClock clock)
    : ICommandHandler<ExportTeamTodayCommand, ReportFile>
{
    public async Task<Result<ReportFile>> Handle(ExportTeamTodayCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetCurrentInstant();
        var read = await boards.ReadAsync(command.Viewer, command.Scope, command.Reach, command.Shift, command.Date, now, cancellationToken)
            .ConfigureAwait(false);
        if (read.IsFailure)
        {
            return read.Error!;
        }

        var board = read.Value;
        if (board.Entries.Count > ReportCatalog.MaxRows)
        {
            return Error.BusinessRule(ReportErrors.TooLarge, "La lista pasa de 10,000 personas; elige un turno o tu equipo directo.");
        }

        Dictionary<EmployeeId, string> names = [];
        foreach (var chunk in board.Entries.Chunk(IOrganizationQueries.MaxEmployeeDisplayNames))
        {
            var chunkNames = await organization.GetEmployeeDisplayNamesAsync([.. chunk.Select(static entry => EmployeeId.From(entry.EmployeeId))], cancellationToken)
                .ConfigureAwait(false);
            foreach (var (employee, name) in chunkNames)
            {
                names[employee] = name;
            }
        }

        _ = ReportExports.TryParseSeparator(command.Separator, out var separator);
        var table = TeamTodayCsv.Table(board, names);
        byte[] content;
        long lines;
        var output = new MemoryStream();
        await using (output.ConfigureAwait(false))
        {
            lines = await CsvExportWriter.WriteAsync(output, separator, table.Headers, table.Text, table.Lines, cancellationToken).ConfigureAwait(false);
            content = output.ToArray();
        }

        var file = new ReportFile(content, TeamTodayCsv.FileName(board), lines, Convert.ToHexStringLower(SHA256.HashData(content)));

        // IAuditTrail: last. The list of which date and filters, how many lines and the digest of the file; nothing personal.
        await audit.RecordAsync(
            new AuditRecord(ReportExports.ReportExported, ReportExports.ReportEntity, TeamTodayCsv.ReportCode)
            {
                Scope = Scope(board, command),
                Changes =
                [
                    AuditChange.Plain("lines", null, JsonValue.Create(file.Lines)),
                    AuditChange.Plain("sha256", null, JsonValue.Create(file.Sha256)),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return file;
    }

    /// <summary>What the file covers, as the audit entry shows it: the report, the date of the board and the filters as given, nothing personal.</summary>
    internal static JsonObject Scope(TeamTodayBoard board, ExportTeamTodayCommand command)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(command);
        return new JsonObject
        {
            ["reportCode"] = TeamTodayCsv.ReportCode,
            ["date"] = board.Date,
            ["dateAsked"] = command.Date,
            ["scope"] = command.Reach,
            ["shift"] = board.Shift,
            ["format"] = "csv",
            ["separator"] = command.Separator is null or "" ? "comma" : command.Separator,
        };
    }
}

/// <summary>The table of the CSV of the list of "Mi equipo hoy": a line for each person, by urgency, with the hours in their reference zone.</summary>
internal static class TeamTodayCsv
{
    /// <summary>The code of 04 of the list of the day.</summary>
    public const string ReportCode = "REP-003";

    private static readonly IReadOnlyList<string> Headers =
    [
        "Id del trabajador", "Trabajador", "Estado", "Entrada", "Entrada programada", "Zona horaria", "Modalidad", "En revisión", "Marcaje faltante",
        "Sin convenio",
    ];

    private static readonly IReadOnlyList<bool> Text = [false, true, false, false, false, false, false, false, false, false];

    /// <summary>
    /// The table of <paramref name="board"/>, every person in the order of the list, with their name from <paramref name="names"/> (empty when Organization
    /// no longer has it).
    /// </summary>
    public static ReportTable Table(TeamTodayBoard board, IReadOnlyDictionary<EmployeeId, string> names)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(names);
        List<IReadOnlyList<string>> lines =
        [
            .. board.Entries.Select(entry => (IReadOnlyList<string>)
            [
                entry.EmployeeId.ToString("D"),
                names.GetValueOrDefault(EmployeeId.From(entry.EmployeeId)) ?? string.Empty,
                State(entry.State),
                entry.Local.FirstClockIn ?? string.Empty,
                entry.Local.ExpectedStart ?? string.Empty,
                entry.Local.ReferenceTimeZone,
                WorkMode(entry.WorkMode),
                YesNo(entry.Flags.Contains("UnderReview")),
                YesNo(entry.Flags.Contains("MissingPunch")),
                YesNo(entry.Flags.Contains("WithoutAgreement")),
            ]),
        ];
        return new ReportTable(Headers, Text, lines);
    }

    /// <summary>The name of the file: the code, the date of the board and the shift when chosen (<c>REP-003_2026-11-04_2200.csv</c>), nothing personal.</summary>
    public static string FileName(TeamTodayBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        return board.Shift is { } shift ? $"{ReportCode}_{board.Date}_{shift.Replace(":", string.Empty, StringComparison.Ordinal)}.csv" : $"{ReportCode}_{board.Date}.csv";
    }

    /// <summary>The state of a person in es-MX, as UX-050 names it ("Sin registrar", never "Falta": S3).</summary>
    public static string State(string state) => state switch
    {
        nameof(PresenceState.NotRegistered) => "Sin registrar",
        nameof(PresenceState.Pending) => "Por llegar",
        nameof(PresenceState.Working) => "Trabajando",
        nameof(PresenceState.OnBreak) => "En pausa",
        nameof(PresenceState.Finished) => "Salió",
        nameof(PresenceState.NotScheduled) => "No programado hoy",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Not a state of the team of today."),
    };

    /// <summary>The work mode of the date in es-MX (RN-140); an unknown one as it comes.</summary>
    public static string WorkMode(string workMode) => workMode switch
    {
        "OnSite" => "Presencial",
        "Remote" => "Remoto",
        "Field" => "Campo",
        _ => workMode,
    };

    private static string YesNo(bool value) => value ? "Sí" : "No";
}
