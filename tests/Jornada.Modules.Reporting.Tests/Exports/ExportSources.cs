using System.Net;
using System.Text;
using Jornada.Infrastructure.Exports;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The facts an authority export reads, in memory, behind the contracts of the modules that own them (BLK-F1-029 part 29f): an employer with its
/// registrations, its work sites, the relations of its workers, their calculated workdays, their punches and the heads of their chains. Each double
/// answers as its contract says and records what it was asked.
/// </summary>
internal sealed class ExportSources
{
    public ExportSources(EmployerProfile? employer)
    {
        Organization = new OrganizationDouble(employer);
        Attendance = new AttendanceDouble();
        TimeTracking = new TimeTrackingDouble();
        Corrections = new CorrectionsDouble();
        Ledger = new LedgerDouble();
        Agreements = new AgreementsDouble();
    }

    public OrganizationDouble Organization { get; }

    public AttendanceDouble Attendance { get; }

    public TimeTrackingDouble TimeTracking { get; }

    public CorrectionsDouble Corrections { get; }

    public LedgerDouble Ledger { get; }

    public AgreementsDouble Agreements { get; }

    /// <summary>
    /// The references to the chain (<c>punch.entryHash</c>, <c>workday.entryHashes</c>; BLK-F1-031 part 31c-1), which <see cref="File"/> leaves out unless
    /// it is asked for them: the templates of the tests, the golden packages among them, keep the columns they had before (<c>SUPUESTO</c> 58 of the note).
    /// </summary>
    public static IReadOnlySet<string> References { get; } =
        new HashSet<string>(StringComparer.Ordinal) { ExportVocabulary.PunchEntryHash, ExportVocabulary.WorkdayEntryHashes };

    /// <summary>A template with every field of every data set but the references, each column headed by its key, in the order of the vocabulary.</summary>
    public static ExportTemplateDefinition EveryField { get; } = new(
    [
        File("jornadas", ExportVocabulary.Workdays),
        File("marcajes", ExportVocabulary.Punches),
        File("trabajadores", ExportVocabulary.Employees),
    ]);

    /// <summary><see cref="EveryField"/> with the references to the chain, the last column of the workdays and of the punches.</summary>
    public static ExportTemplateDefinition EveryFieldWithReferences { get; } = new(
    [
        File("jornadas", ExportVocabulary.Workdays, withReferences: true),
        File("marcajes", ExportVocabulary.Punches, withReferences: true),
        File("trabajadores", ExportVocabulary.Employees, withReferences: true),
    ]);

    public static ExportFileDefinition File(string name, string dataset, ExportFileFormat format = ExportFileFormat.Csv, bool withReferences = false) =>
        new(name, dataset, format, ',', null,
        [
            .. ExportVocabulary.FieldsOf(dataset)!.Keys
                .Where(key => withReferences || !References.Contains(key))
                .Select(static key => new ExportColumnDefinition(key, key)),
        ]);

    public void Add(EmployerEmployment employment, string? name = null)
    {
        Organization.Employments.Add(employment);
        if (name is not null)
        {
            Organization.Names[employment.Employee] = name;
        }
    }
}

/// <summary>The files an export wrote, by name, each kept after the generator closes it and read as UTF-8 CSV.</summary>
internal sealed class ExportFiles
{
    public Dictionary<string, KeptStream> Written { get; } = new(StringComparer.Ordinal);

    public List<(string Name, string ContentType)> Opened { get; } = [];

    /// <summary>The files committed, in their order: those that would be in the container.</summary>
    public List<string> Committed { get; } = [];

    public IExportBlobUpload Open(string fileName, string contentType)
    {
        Opened.Add((fileName, contentType));
        var stream = new KeptStream();
        Written.Add(fileName, stream);
        return new Upload(this, fileName, stream);
    }

    public IReadOnlyList<Dictionary<string, string>> Rows(string fileName) => Csv.Read(Written[fileName].Bytes);

    private sealed class Upload(ExportFiles files, string fileName, KeptStream content) : IExportBlobUpload
    {
        public Stream Content => content;

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            content.Closed.ShouldBeFalse($"{fileName} is committed before it is disposed");
            files.Committed.Add(fileName);

            // As the upload to the container, a committed file takes no more bytes: one written after the commit fails the generation.
            content.Seal();
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => content.DisposeAsync();
    }
}

/// <summary>A memory stream that keeps its bytes after it is closed, says whether it was, and refuses bytes once its file is committed.</summary>
internal sealed class KeptStream : MemoryStream
{
    private bool _sealed;

    public bool Closed { get; private set; }

    public byte[] Bytes => ToArray();

    public void Seal() => _sealed = true;

    public override void Write(byte[] buffer, int offset, int count)
    {
        ThrowIfSealed();
        base.Write(buffer, offset, count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ThrowIfSealed();
        base.Write(buffer);
    }

    public override void WriteByte(byte value)
    {
        ThrowIfSealed();
        base.WriteByte(value);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ThrowIfSealed();
        return base.WriteAsync(buffer, offset, count, cancellationToken);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ThrowIfSealed();
        return base.WriteAsync(buffer, cancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        Closed = true;
        base.Dispose(disposing);
    }

    private void ThrowIfSealed()
    {
        if (_sealed)
        {
            throw new InvalidOperationException("The file was committed: nothing more is written to it.");
        }
    }
}

/// <summary>A reader of the CSV the export writes (RFC 4180, CR LF, UTF-8 with BOM), into rows by header.</summary>
internal static class Csv
{
    public static IReadOnlyList<Dictionary<string, string>> Read(byte[] bytes)
    {
        bytes.AsSpan(0, 3).ToArray().ShouldBe([0xEF, 0xBB, 0xBF], "UTF-8 with BOM (05 §11.4)");
        var text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes, 3, bytes.Length - 3);
        var records = Records(text);
        var headers = records[0];
        return [.. records.Skip(1).Select(record => headers.Zip(record).ToDictionary(static pair => pair.First, static pair => pair.Second, StringComparer.Ordinal))];
    }

    private static List<List<string>> Records(string text)
    {
        List<List<string>> records = [];
        List<string> record = [];
        var cell = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quoted)
            {
                if (character == '"' && index + 1 < text.Length && text[index + 1] == '"')
                {
                    cell.Append('"');
                    index++;
                }
                else if (character == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(character);
                }
            }
            else if (character == '"')
            {
                quoted = true;
            }
            else if (character == ',')
            {
                record.Add(cell.ToString());
                cell.Clear();
            }
            else if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
            {
                record.Add(cell.ToString());
                cell.Clear();
                records.Add(record);
                record = [];
                index++;
            }
            else
            {
                cell.Append(character);
            }
        }

        record.ShouldBeEmpty("every record ends with CR LF");
        cell.Length.ShouldBe(0);
        return records;
    }
}

/// <summary>Organization as the export reads it (29f-1): the employer, the labels of its work sites, the relations by pages of workers and the names.</summary>
internal sealed class OrganizationDouble(EmployerProfile? profile) : IOrganizationQueries
{
    /// <summary>The employer, which a test may change between two exports (a persona física instead of a moral one, BLK-F1-031 part 31d).</summary>
    public EmployerProfile? Profile { get; set; } = profile;

    public List<EmployerEmployment> Employments { get; } = [];

    public Dictionary<Guid, WorkSiteLabel> Labels { get; } = [];

    public Dictionary<EmployeeId, string> Names { get; } = [];

    public List<(DateInterval Dates, EmployeeId? After, int Limit)> Pages { get; } = [];

    public List<int> NamesAsked { get; } = [];

    public List<Guid> LabelsAsked { get; } = [];

    public ValueTask<EmployerProfile?> GetEmployerProfileAsync(Guid employer, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Profile is { } current && current.EmployerId == employer ? current : null);

    public ValueTask<IReadOnlyDictionary<Guid, WorkSiteLabel>> GetWorkSiteLabelsAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken)
    {
        workSites.Count.ShouldBeLessThanOrEqualTo(IOrganizationQueries.MaxWorkSiteLabels);
        LabelsAsked.AddRange(workSites);
        return ValueTask.FromResult<IReadOnlyDictionary<Guid, WorkSiteLabel>>(
            workSites.Where(Labels.ContainsKey).Distinct().ToDictionary(static id => id, id => Labels[id]));
    }

    public ValueTask<IReadOnlyDictionary<EmployeeId, string>> GetEmployeeDisplayNamesAsync(
        IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken)
    {
        employees.Count.ShouldBeLessThanOrEqualTo(IOrganizationQueries.MaxEmployeeDisplayNames);
        NamesAsked.Add(employees.Count);
        return ValueTask.FromResult<IReadOnlyDictionary<EmployeeId, string>>(
            employees.Where(Names.ContainsKey).Distinct().ToDictionary(static id => id, id => Names[id]));
    }

    public ValueTask<IReadOnlyList<EmployerEmployment>> ListEmployerEmploymentsAsync(
        Guid employer,
        DateInterval dates,
        EmployeeId? after,
        int limit,
        CancellationToken cancellationToken)
    {
        limit.ShouldBeInRange(1, IOrganizationQueries.MaxEmployerEmploymentWorkers);
        Pages.Add((dates, after, limit));

        // As the contract says: the relations that touch the dates, by worker in the order of the database (the Guid order of SQL Server is not that of
        // .NET, but any fixed order is an order), at most limit workers after the given one, and then by hire date.
        var touching = Employments
            .Where(employment => Profile is { } current && current.EmployerId == employer)
            .Where(employment => employment.HireDate <= dates.End && (employment.TerminationDate is not { } last || dates.Start <= last))
            .OrderBy(static employment => employment.Employee.Value)
            .ThenBy(static employment => employment.HireDate)
            .ToList();
        var workers = touching.Select(static employment => employment.Employee).Distinct()
            .Where(employee => after is not { } previous || employee.Value.CompareTo(previous.Value) > 0)
            .Take(limit)
            .ToHashSet();
        return ValueTask.FromResult<IReadOnlyList<EmployerEmployment>>([.. touching.Where(employment => workers.Contains(employment.Employee))]);
    }

    public ValueTask<WorkdayPolicies?> GetWorkdayPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<CorrectionPolicies?> GetCorrectionPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<ApprovalPolicies?> GetApprovalPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<TimesheetPolicies?> GetTimesheetPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<DirectManagerReading> ReadDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<EmployeeId?> GetDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<EscalationRecipient> GetEscalationRecipientAsync(
        EmployeeId employee, LocalDate workdayDate, Instant instant, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<PunchContext?> GetPunchContextAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<PunchPolicies> GetTenantPunchPoliciesAsync(Instant instant, CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<WorkSiteEmployers?> GetWorkSiteEmployersAsync(Guid workSite, CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<IReadOnlyDictionary<Guid, string>> GetWorkSiteNamesAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<bool> EmployerExistsAsync(Guid employer, CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<string?> GetEmployerLegalNameAsync(Guid employer, CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<IReadOnlyList<EmployerWorker>> ListEmployerWorkersAsync(Guid employer, Instant at, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<IReadOnlyList<Guid>> GetEmployersInForceAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<bool> EmployeeExistsAsync(EmployeeId employee, CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<bool> DepartmentExistsAsync(Guid department, CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<bool> TeamExistsAsync(Guid team, CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<bool> PolicyGroupExistsAsync(Guid policyGroup, CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<EmployeePlacements?> GetEmployeePlacementsAsync(EmployeeId employee, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<IReadOnlyList<EmployeeId>> ListEmployeesInForceAsync(DateInterval dates, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<Guid?> FindAllowedIpRangeAsync(Guid workSite, LocalDate day, IPAddress address, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<GeofenceOutcome> EvaluateGeofencesAsync(
        Guid workSite, Instant at, GeofenceReading reading, int maxAccuracyM, int marginM, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<IReadOnlyList<GeofenceInForce>> GetGeofencesInForceAsync(Guid workSite, Instant at, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

/// <summary>Attendance as the export reads it (29f-3): the calculated workdays of a worker in some dates, by date and ordinal.</summary>
internal sealed class AttendanceDouble : IAttendanceQueries
{
    public Dictionary<EmployeeId, List<WorkdayForExport>> Workdays { get; } = [];

    public List<(EmployeeId Employee, DateInterval Dates)> Asked { get; } = [];

    public ValueTask<IReadOnlyList<WorkdayForExport>> GetWorkdaysForExportAsync(EmployeeId employee, DateInterval dates, CancellationToken cancellationToken)
    {
        Asked.Add((employee, dates));
        return ValueTask.FromResult<IReadOnlyList<WorkdayForExport>>(
            [.. Workdays.GetValueOrDefault(employee, []).Where(workday => dates.Contains(workday.Date)).OrderBy(static w => w.Date).ThenBy(static w => w.Ordinal)]);
    }

    public ValueTask<IReadOnlyList<AttendanceDay>> GetAttendanceDaysAsync(EmployeeId employee, DateInterval dates, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<EscalatedOccurrencePage> ListEscalatedOccurrencesAsync(
        Interval escalated, EscalatedOccurrenceCursor? after, int limit, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<EscalatedOccurrenceState> GetEscalatedOccurrenceAsync(Guid occurrence, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public void Add(EmployeeId employee, WorkdayForExport workday)
    {
        if (!Workdays.TryGetValue(employee, out var workdays))
        {
            Workdays[employee] = workdays = [];
        }

        workdays.Add(workday);
    }
}

/// <summary>
/// TimeTracking as the export reads it (29f-2): the punches of a worker in an interval, in the order of RN-021, with their coordinates only when they
/// were asked for.
/// </summary>
internal sealed class TimeTrackingDouble : ITimeTrackingQueries
{
    public Dictionary<EmployeeId, List<PunchForExport>> Punches { get; } = [];

    public List<(EmployeeId Employee, Interval Interval, bool WithCoordinates)> Asked { get; } = [];

    /// <summary>What every read of the punches throws, when set.</summary>
    public Exception? Failure { get; set; }

    public ValueTask<IReadOnlyList<PunchForExport>> GetPunchesForExportAsync(
        EmployeeId employee,
        Interval interval,
        bool withCoordinates,
        CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        Asked.Add((employee, interval, withCoordinates));
        return ValueTask.FromResult<IReadOnlyList<PunchForExport>>(
        [
            .. Punches.GetValueOrDefault(employee, [])
                .Where(punch => interval.Contains(punch.Punch.At))
                .OrderBy(static punch => punch.Punch.At)
                .ThenBy(static punch => punch.Punch.ReceivedAt)
                .Select(punch => withCoordinates ? punch : punch with { Coordinates = null }),
        ]);
    }

    public ValueTask<IReadOnlyList<PunchInForce>> GetPunchesInForceAsync(EmployeeId employee, Interval interval, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<IReadOnlyDictionary<LocalDate, PunchCounts>> CountPunchesByDateAsync(
        EmployeeId employee,
        IReadOnlyDictionary<LocalDate, IReadOnlyCollection<Guid>> punchesByDate,
        CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<IReadOnlyList<EmployeePresence>> GetPresenceAsync(
        IReadOnlyCollection<EmployeeId> employees,
        LocalDate day,
        Instant asOf,
        CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<IReadOnlyList<PunchEvidence>> GetPunchEvidenceAsync(
        EmployeeId employee, IReadOnlyCollection<Guid> punchIds, CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<DayRecord> GetDayRecordAsync(
        EmployeeId employee, LocalDate workdayDate, IReadOnlyCollection<Guid> punchIds, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public void Add(EmployeeId employee, PunchForExport punch)
    {
        if (!Punches.TryGetValue(employee, out var punches))
        {
            Punches[employee] = punches = [];
        }

        punches.Add(punch);
    }
}

/// <summary>
/// The corrections as the package reads them (BLK-F1-030 part 30e): those of the workers asked for, at most 200, whose workday or proposed workday is in
/// the dates and whose status is one asked for, in the order of the workers asked for, then by workday, proposal and id; and every call, recorded.
/// </summary>
internal sealed class CorrectionsDouble : ICorrectionExportQueries
{
    public List<CorrectionForExport> Corrections { get; } = [];

    public List<(IReadOnlyList<EmployeeId> Employees, DateInterval Workdays, IReadOnlyList<CorrectionStatusCode> Statuses)> Asked { get; } = [];

    public ValueTask<IReadOnlyList<CorrectionForExport>> GetCorrectionsForExportAsync(
        IReadOnlyCollection<EmployeeId> employees,
        DateInterval workdays,
        IReadOnlyCollection<CorrectionStatusCode> statuses,
        CancellationToken cancellationToken)
    {
        List<EmployeeId> workers = [.. employees.Distinct()];
        workers.Count.ShouldBeLessThanOrEqualTo(ICorrectionExportQueries.MaxEmployees);
        Asked.Add((workers, workdays, [.. statuses]));
        return ValueTask.FromResult<IReadOnlyList<CorrectionForExport>>(
        [
            .. Corrections
                .Where(correction => workers.Contains(correction.Employee)
                    && statuses.Contains(correction.Status)
                    && (workdays.Contains(correction.WorkdayDate) || (correction.ProposedWorkdayDate is { } proposed && workdays.Contains(proposed))))
                .OrderBy(correction => workers.IndexOf(correction.Employee))
                .ThenBy(static correction => correction.WorkdayDate)
                .ThenBy(static correction => correction.ProposedAt)
                .ThenBy(static correction => correction.CorrectionId),
        ]);
    }
}

/// <summary>
/// Integrity as the export reads it: the heads of the chains of up to 200 workers, without those that have none (29f-3), and the stored hash of the
/// entries the rows reference, without those the chain does not have (BLK-F1-031 part 31c-1).
/// </summary>
internal sealed class LedgerDouble : IIntegrityLedger
{
    public Dictionary<EmployeeId, ChainCut> Heads { get; } = [];

    public List<int> Asked { get; } = [];

    /// <summary>The stored <c>entryHash</c> of each entry, by worker and seq.</summary>
    public Dictionary<(EmployeeId Employee, long Seq), byte[]> EntryHashes { get; } = [];

    /// <summary>The reads of hashes, with the worker and the seqs asked.</summary>
    public List<(EmployeeId Employee, long[] Seqs)> AskedHashes { get; } = [];

    /// <summary>The hash this double stores for the entry <paramref name="seq"/> of <paramref name="employee"/>, made up from both.</summary>
    public static byte[] HashOf(EmployeeId employee, long seq) =>
        System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{employee.Value:D}/{seq}")));

    /// <summary>Stores the hash of <see cref="HashOf"/> for each of <paramref name="seqs"/> of <paramref name="employee"/>.</summary>
    public void Chain(EmployeeId employee, params long[] seqs)
    {
        foreach (var seq in seqs)
        {
            EntryHashes[(employee, seq)] = HashOf(employee, seq);
        }
    }

    public Task<IReadOnlyDictionary<long, ReadOnlyMemory<byte>>> GetEntryHashesAsync(
        EmployeeId employee, IReadOnlyCollection<long> seqs, CancellationToken cancellationToken)
    {
        seqs.Count.ShouldBeLessThanOrEqualTo(IIntegrityLedger.MaxEntryHashes);
        AskedHashes.Add((employee, [.. seqs]));
        return Task.FromResult<IReadOnlyDictionary<long, ReadOnlyMemory<byte>>>(seqs
            .Distinct()
            .Where(seq => EntryHashes.ContainsKey((employee, seq)))
            .ToDictionary(static seq => seq, seq => (ReadOnlyMemory<byte>)EntryHashes[(employee, seq)]));
    }

    public Task<IReadOnlyDictionary<EmployeeId, ChainCut>> GetChainHeadsAsync(IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken)
    {
        employees.Count.ShouldBeLessThanOrEqualTo(IIntegrityLedger.MaxChainHeads);
        Asked.Add(employees.Count);
        return Task.FromResult<IReadOnlyDictionary<EmployeeId, ChainCut>>(
            employees.Where(Heads.ContainsKey).Distinct().ToDictionary(static id => id, id => Heads[id]));
    }

    public Task<LedgerReceipt> AppendAsync(LedgerFact fact, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyDictionary<long, string>> GetFingerprintsAsync(EmployeeId employee, IReadOnlyCollection<long> seqs, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<ChainedFact?> GetFactAsync(EmployeeId employee, long seq, CancellationToken cancellationToken) => throw new NotSupportedException();
}

/// <summary>
/// The acts on the agreement as the package reads them from the chains (BLK-F1-030 part 30f): those chained with the employer asked for, of the workers
/// asked for (at most 200, each with its cut) and not after their cut, by the canonical text of the worker id and then by <c>seq</c>; and every call,
/// recorded. Without acts, every worker of the export has the row <c>sin_convenio</c>.
/// </summary>
/// <summary>
/// The acts on the agreement as Integrity gives them (<see cref="IAgreementEvidence"/>, BLK-F1-030 part 30f), for the tests of the job that are not about
/// them: the acts of the employer asked for, up to the cut of each chain asked for, by worker and then by <c>seq</c>; none unless a test adds them.
/// <c>EvidencePackageTests.Agreements.cs</c> reads the real ones.
/// </summary>
internal sealed class AgreementsDouble : IAgreementEvidence
{
    /// <summary>The acts, each with the employer of its agreement.</summary>
    public List<(Guid Employer, ChainedAgreementAct Act)> Acts { get; } = [];

    /// <summary>The pages asked for.</summary>
    public List<(Guid Employer, IReadOnlyDictionary<EmployeeId, ChainCut> Chains)> Asked { get; } = [];

    public Task<IReadOnlyList<ChainedAgreementAct>> GetAgreementActsAsync(
        Guid employer, IReadOnlyDictionary<EmployeeId, ChainCut> chains, CancellationToken cancellationToken)
    {
        chains.Count.ShouldBeLessThanOrEqualTo(IAgreementEvidence.MaxEmployees);
        Asked.Add((employer, chains));
        var byId = Comparer<Guid>.Create(Jornada.Verifier.AnchorV1.CompareIds);
        return Task.FromResult<IReadOnlyList<ChainedAgreementAct>>(
        [
            .. Acts.Where(act => act.Employer == employer && chains.TryGetValue(act.Act.Employee, out var cut) && act.Act.Seq <= cut.LastSeq)
                .Select(static act => act.Act)
                .OrderBy(static act => act.Employee.Value, byId)
                .ThenBy(static act => act.Seq),
        ]);
    }
}

/// <summary>
/// The evidence of Integrity as the package reads it (BLK-F1-030 part 30c), for the tests of the job that are not about the evidence (part 30d-2): each
/// chain of the cut without an entry in the days of the package (no segment, so no <c>ledger/</c> file), no proof and no anchor. The chains of the cut
/// of <see cref="LedgerDouble"/> have no entries to read, so the real evidence would refuse them; <c>EvidencePackageTests</c> (the writer and, in
/// <c>EvidencePackageTests.Job.cs</c>, the job) reads the real one.
/// </summary>
internal sealed class EvidenceDouble : IIntegrityEvidence
{
    /// <summary>The chains asked for, page by page.</summary>
    public List<int> Asked { get; } = [];

    public Task<IReadOnlyList<ChainEvidence>> GetChainsAsync(EvidenceDays days, IReadOnlyCollection<ChainEvidenceRequest> chains, CancellationToken cancellationToken)
    {
        chains.Count.ShouldBeLessThanOrEqualTo(IIntegrityEvidence.MaxChains);
        Asked.Add(chains.Count);
        return Task.FromResult<IReadOnlyList<ChainEvidence>>([.. chains.Select(static chain => new ChainEvidence(chain.Employee, chain.Cut, [], [], []))]);
    }

    public IAsyncEnumerable<ReadOnlyMemory<byte>> ReadLedgerAsync(ChainEvidence chain, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("A chain without segments has no ledger to read.");

    public IAsyncEnumerable<EvidenceProof> ReadProofsAsync(IReadOnlyCollection<ChainEvidence> chains, CancellationToken cancellationToken) =>
        AsyncEnumerable.Empty<EvidenceProof>();

    public Task<EvidenceAnchors?> GetAnchorsAsync(EvidenceDays days, IReadOnlyCollection<ChainEvidence> chains, CancellationToken cancellationToken) =>
        Task.FromResult<EvidenceAnchors?>(null);
}

/// <summary>Facts of an export for the tests.</summary>
internal static class ExportFacts
{
    public static WorkdayForExport Workday(
        LocalDate date,
        Guid employer,
        Guid workSite,
        string zone,
        Instant? start,
        Instant? end,
        IReadOnlyList<Guid>? punches = null,
        WorkdayStates flags = WorkdayStates.None,
        int ordinal = 1) =>
        new(
            date,
            ordinal,
            employer,
            workSite,
            zone,
            "OnSite",
            "Workday",
            IsHoliday: false,
            DesignatedToWork: false,
            "Day",
            start,
            end,
            ScheduledMinutes: 480,
            GrossMinutes: 540,
            EffectiveMinutes: 480,
            ComputableBreakMinutes: 30,
            NonComputableBreakMinutes: 60,
            ProvisionalMinutes: 0,
            DisputedMinutes: 0,
            OrdinaryMinutes: 450,
            ExcessOverAgreedMinutes: 30,
            ExcessOverLegalMinutes: 0,
            RestDayWorkMinutes: 0,
            HolidayWorkMinutes: 0,
            flags,
            CalculationVersion: 1,
            "LFT-2026-05",
            punches ?? []);

    public static PunchForExport Punch(
        Guid employer,
        Guid workSite,
        Instant at,
        string captureZone,
        string referenceZone,
        PunchTypeCode type = PunchTypeCode.ClockIn,
        LocalDate? workdayDate = null,
        PunchCoordinates? coordinates = null,
        long seq = 1) =>
        new(
            new PunchInForce(Guid.CreateVersion7(), type, at, at + Duration.FromSeconds(2), PunchStatusCode.Valid, false, false, null, workdayDate),
            $"J-{seq:00000}-00000",
            employer,
            workSite,
            captureZone,
            referenceZone,
            DeviceClock: null,
            "ServerReceipt",
            "Certified",
            CapturedOffline: false,
            "Web",
            "Passed",
            MunicipalityCode: "19039",
            GeofenceResult: null,
            seq,
            coordinates);
}
