using System.Globalization;
using System.Runtime.CompilerServices;
using Jornada.Infrastructure.Exports;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>A file of an export as it was written (06 ENT-ExportFile): its name, its type, its rows, the SHA-256 of its bytes and its size.</summary>
/// <param name="FileName">The name of the file in the export (<c>jornadas.csv</c>, <c>jornadas.xlsx</c>): the name of the template file and the extension
/// of its format.</param>
/// <param name="ContentType">Its media type.</param>
/// <param name="RowCount">Its rows, without the header.</param>
/// <param name="Sha256">The SHA-256 of the bytes written (RF-AUT-003).</param>
/// <param name="SizeBytes">The bytes written.</param>
internal sealed record GeneratedExportFile(string FileName, string ContentType, int RowCount, byte[] Sha256, long SizeBytes);

/// <summary>
/// What generating an authority export produced: its files, the cut by <c>seq</c> of the chains of its workers (05 §11.4), and what the manifest of its
/// package declares of what it read (BLK-F1-030 part 30d-1).
/// </summary>
/// <param name="Files">The files, in the order of the template.</param>
/// <param name="Cut">The head of the chain of every worker of the export that has one (04 REP-028: "el manifiesto declara los cortes").</param>
/// <param name="Employer">The employer, as it was read for the files.</param>
/// <param name="RuleSetVersions">The <c>RuleSetVersion</c> of the workdays written (RN-222), sorted by ordinal text without repeating any; empty when
/// the template has no file of workdays or none was in the export.</param>
/// <param name="Workers">The population of the export with their relations, in the order of the pages, as the first pass read it with the cut: what the
/// rest of the package reads in the same snapshot (the corrections of <c>datos/correcciones.csv</c>, BLK-F1-030 part 30e).</param>
/// <param name="References">The <c>seq</c> of the entries whose <c>entryHash</c> the files wrote (<c>punch.entryHash</c>, <c>workday.entryHashes</c>;
/// BLK-F1-031 part 31c-1), by worker and in ascending order; a worker without one is not in it, and it is empty when no column of the template asks for
/// them. The package carries the whole UTC day of each one (<c>ChainEvidenceRequest.ReferencedSeqs</c>).</param>
internal sealed record GeneratedAuthorityExport(
    IReadOnlyList<GeneratedExportFile> Files,
    IReadOnlyDictionary<EmployeeId, ChainCut> Cut,
    EmployerProfile Employer,
    IReadOnlyList<string> RuleSetVersions,
    IReadOnlyList<AuthorityExportGenerator.ExportWorker> Workers,
    IReadOnlyDictionary<EmployeeId, IReadOnlyCollection<long>> References)
{
    /// <summary>The rows of every file (06 ENT-ExportJob <c>RowCount</c>).</summary>
    public int RowCount => Files.Sum(static file => file.RowCount);
}

/// <summary>
/// Starts the upload of a file of an export (the container <c>exports</c>, part 29g-2). The generator commits it only once the file is complete, and
/// disposes it either way: a file whose generation failed is never in the container.
/// </summary>
/// <param name="fileName">The name of the file in the export.</param>
/// <param name="contentType">Its media type.</param>
internal delegate IExportBlobUpload ExportFileOpener(string fileName, string contentType);

/// <summary>The codes of <c>rep.ExportJob.ErrorCode</c> of an export that could not be generated (06 ENT-ExportJob; no personal data).</summary>
internal static class ExportGenerationErrors
{
    /// <summary>The request stored in <c>FiltersJson</c> does not read as the request wrote it.</summary>
    public const string FiltersUnreadable = "ExportFiltersUnreadable";

    /// <summary>The template version the request chose is no longer in the catalogue.</summary>
    public const string TemplateNotFound = "ExportTemplateNotFound";

    /// <summary>A file of the template is in a format this deployment does not write yet: the PDF (part 29h-2, D62). The XLSX is written since 29h-1.</summary>
    public const string FormatNotSupported = "ExportFormatNotSupported";

    /// <summary>The employer of the request is no longer an employer of the tenant.</summary>
    public const string EmployerNotFound = "ExportEmployerNotFound";

    /// <summary>An export of a kind this deployment does not generate yet (only the authority export, part 29g-3).</summary>
    public const string KindNotSupported = "ExportKindNotSupported";

    /// <summary>The generation failed for something other than the export (SQL, the storage) on its last attempt (part 29g-3).</summary>
    public const string GenerationFailed = "ExportGenerationFailed";

    /// <summary>
    /// The evidence of the package does not verify (<c>EvidenceIntegrityException</c>, SEC-006, SEC-007; BLK-F1-030 part 30d-2): a chain, a proof or an
    /// anchor read for the package does not hold. An integrity incident: generating it again fails again, and no package that does not verify is written.
    /// </summary>
    public const string EvidenceIntegrity = "ExportEvidenceIntegrity";

    /// <summary>
    /// A file of the template has the name of a file the package writes itself (<c>datos/correcciones.csv</c>, BLK-F1-030 part 30e;
    /// <c>datos/convenios.csv</c>, part 30f): the package would hold two files with one path. Generating it again fails again, until the platform publishes a version of the template with another name.
    /// </summary>
    public const string TemplateFileReserved = "ExportTemplateFileReserved";

    /// <summary>
    /// The requester of the export of a report is no longer an active member of the tenant, or no valid role of theirs holds <c>Report.Export</c> for
    /// that report (D54, revalidated when it is generated; BLK-F1-032 part 32i-1).
    /// </summary>
    public const string AccessRevoked = "ExportAccessRevoked";

    /// <summary>The scope of the requester of the export of a report reaches nobody when it is generated (D54; BLK-F1-032 part 32i-1).</summary>
    public const string ScopeEmpty = "ExportScopeEmpty";

    /// <summary>
    /// The report of the export is refused when it is generated as its request asks for it: a filter the tenant no longer has (BLK-F1-032 part 32i-1).
    /// </summary>
    public const string ReportRefused = "ExportReportRefused";

    /// <summary>The file of the report would pass the lines a spreadsheet opens (<see cref="ReportExportRequest.MaxLines"/>; BLK-F1-032 part 32i-1).</summary>
    public const string ReportTooLarge = "ExportReportTooLarge";

    /// <summary>
    /// An XLSX file of the template has more rows than a sheet holds (<see cref="XlsxExportWriter.MaxRows"/>; BLK-F1-029 part 29h-1). Generating it again
    /// fails again: the export asks for less (a shorter period, fewer work sites or workers), or the template writes that file as a CSV.
    /// </summary>
    public const string FileTooLarge = "ExportFileTooLarge";
}

/// <summary>An export that cannot be generated, with the code the job records (06 ENT-ExportJob <c>ErrorCode</c>); generating it again fails again.</summary>
internal sealed class ExportGenerationException : Exception
{
    /// <summary>Creates the exception.</summary>
    public ExportGenerationException()
        : this(ExportGenerationErrors.GenerationFailed, "The export cannot be generated.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">The message, in English and without personal data.</param>
    public ExportGenerationException(string message)
        : this(ExportGenerationErrors.GenerationFailed, message)
    {
    }

    /// <summary>Creates the exception with a message and an inner exception.</summary>
    /// <param name="message">The message, in English and without personal data.</param>
    /// <param name="innerException">The cause.</param>
    public ExportGenerationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Code = ExportGenerationErrors.GenerationFailed;
    }

    /// <summary>Creates the exception with the code the job records.</summary>
    /// <param name="code">One of <see cref="ExportGenerationErrors"/>.</param>
    /// <param name="message">The message, in English and without personal data.</param>
    public ExportGenerationException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>The code the job records.</summary>
    public string Code { get; }
}

/// <summary>
/// Generates the files of an authority export from the contracts of the modules that own the facts (04 REP-028, RF-AUT-001, RF-AUT-002; BLK-F1-029
/// part 29g-1). The population is every worker with a labour relation with the employer in the period, those that left or moved included (RF-AUT-001
/// CA1), adscribed to the work sites of the request when it names any; of each one, only the days under that employer and on those work sites. Each file
/// of the template is one pass over the relations, in pages of workers: within a <c>SNAPSHOT</c> transaction (29g-2) every pass reads the same facts, and
/// the cut by <c>seq</c> read in the first one is of that same moment (05 §11.4). Rows go by worker, in the order of the pages, and then by date and time.
/// Nothing personal is logged: the names and the coordinates only go into the file.
/// </summary>
/// <remarks>
/// A column <c>punch.entryHash</c> or <c>workday.entryHashes</c> (BLK-F1-031 part 31c-1, <c>SUPUESTO</c> 58 to 63 of its note) writes the <c>entryHash</c>
/// that the chain stores for the entry of each punch (its <see cref="PunchForExport.LedgerSeq"/>; for a workday, of every punch the calculation put in it,
/// the invalidated ones included), read in the same snapshot (<see cref="IIntegrityLedger.GetEntryHashesAsync"/>) and only for a file that has such a
/// column. A referenced entry the chain does not have is an <see cref="EvidenceIntegrityException"/> (SEC-006): the cell is never left empty. Each
/// referenced <c>seq</c> is in <see cref="GeneratedAuthorityExport.References"/>, so the package carries its entry and checks its stored hash.
/// </remarks>
/// <param name="organization">The employer, the work sites and the relations of the period.</param>
/// <param name="attendance">The calculated workdays.</param>
/// <param name="timeTracking">The punches.</param>
/// <param name="ledger">The heads of the chains and the hashes of the entries the rows reference.</param>
internal sealed class AuthorityExportGenerator(
    IOrganizationQueries organization,
    IAttendanceQueries attendance,
    ITimeTrackingQueries timeTracking,
    IIntegrityLedger ledger)
{
    /// <summary>The media type of a CSV file of the export (UTF-8 with BOM, 05 §11.4).</summary>
    public const string CsvContentType = "text/csv; charset=utf-8";

    /// <summary>The media type of an XLSX file of the export (part 29h-1).</summary>
    public const string XlsxContentType = XlsxExportWriter.ContentType;

    /// <summary>
    /// The days read around the period: a punch whose workday is in the period can be from the day before (a night shift, a zone behind UTC) or two days
    /// after, and the workdays around it say which punches are of a date outside it.
    /// </summary>
    internal const int MarginDays = 2;

    /// <summary>Generates the files of <paramref name="plan"/>, each one written to what <paramref name="open"/> gives for it.</summary>
    /// <param name="plan">What the export generates.</param>
    /// <param name="open">Opens where each file is written.</param>
    /// <param name="cancellationToken">Cancels the generation.</param>
    /// <exception cref="ExportGenerationException">The export cannot be generated (its code says why). Nothing was opened, but for an XLSX file with more
    /// rows than a sheet holds (<see cref="ExportGenerationErrors.FileTooLarge"/>), which is left without committing.</exception>
    /// <exception cref="EvidenceIntegrityException">A row references an entry its chain does not have (SEC-006).</exception>
    /// <exception cref="InvalidOperationException">A workday has a punch that the read of its punches does not have, so its references cannot be written.</exception>
    /// <remarks>
    /// A failure after the first file was committed (a read that failed, a cancellation) leaves the files already committed in the container: the job
    /// deletes them (part 29g-3), and the lifecycle policy of the container removes whatever it could not (part 29i).
    /// </remarks>
    public async Task<GeneratedAuthorityExport> GenerateAsync(AuthorityExportPlan plan, ExportFileOpener open, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(open);
        if (plan.Template.Files.FirstOrDefault(static file => file.Format is not (ExportFileFormat.Csv or ExportFileFormat.Xlsx)) is { } unsupported)
        {
            throw new ExportGenerationException(
                ExportGenerationErrors.FormatNotSupported,
                $"The export file {unsupported.Name} is a {unsupported.Format}; this deployment writes CSV and XLSX files only.");
        }

        var employer = await organization.GetEmployerProfileAsync(plan.EmployerId, cancellationToken).ConfigureAwait(false)
            ?? throw new ExportGenerationException(ExportGenerationErrors.EmployerNotFound, "The employer of the export is not an employer of the tenant.");
        var labels = new WorkSiteLabelCache(organization);
        var ruleSets = new SortedSet<string>(StringComparer.Ordinal);
        Dictionary<EmployeeId, ChainCut> cut = [];
        Dictionary<EmployeeId, SortedSet<long>> references = [];
        List<ExportWorker> population = [];
        List<GeneratedExportFile> files = [];
        foreach (var file in plan.Template.Files)
        {
            var layout = ExportLayout.For(file, plan.IncludeCoordinates);
            var (name, contentType) = file.Format == ExportFileFormat.Xlsx ? ($"{file.Name}.xlsx", XlsxContentType) : ($"{file.Name}.csv", CsvContentType);
            var upload = open(name, contentType);
            await using (upload.ConfigureAwait(false))
            {
                using var hashed = new ExportFileStream(upload.Content);
                var rows = files.Count == 0
                    ? Rows(plan, employer, layout, labels, ruleSets, references, new FirstPass(cut, population), cancellationToken)
                    : Rows(plan, employer, layout, labels, ruleSets, references, null, cancellationToken);
                var count = await WriteAsync(hashed, layout, rows, cancellationToken).ConfigureAwait(false);
                await hashed.FlushAsync(cancellationToken).ConfigureAwait(false);
                var written = new GeneratedExportFile(name, contentType, checked((int)count), hashed.Sha256(), hashed.Length);

                // Only a complete file goes into the container: the writer of the CSV flushes what it has even when a read fails half-way.
                await upload.CommitAsync(cancellationToken).ConfigureAwait(false);
                files.Add(written);
            }
        }

        return new GeneratedAuthorityExport(
            files, cut, employer, [.. ruleSets], population, references.ToDictionary(static pair => pair.Key, static pair => (IReadOnlyCollection<long>)pair.Value));
    }

    /// <summary>The rows of an XLSX file this generator writes at most: those of a sheet, unless a test lowers them.</summary>
    internal long MaxSheetRows { get; init; } = XlsxExportWriter.MaxRows;

    /// <summary>
    /// The workers of a page of relations that the export reaches, with their relations in the order of the page: those it names (all when it names
    /// none) with an adscription to one of its work sites in the period (any when it names none).
    /// </summary>
    /// <param name="plan">What the export generates.</param>
    /// <param name="page">A page of relations, ordered by worker.</param>
    internal static List<ExportWorker> Population(AuthorityExportPlan plan, IReadOnlyList<EmployerEmployment> page) =>
    [
        .. page.GroupBy(static employment => employment.Employee)
            .Where(worker => plan.Reaches(worker.Key)
                && (plan.WorkSites.Count == 0 || worker.Any(employment => employment.Adscriptions.Any(adscription => Holds(plan, adscription)))))
            .Select(static worker => new ExportWorker(worker.Key, [.. worker])),
    ];

    /// <summary>The instants around the period: the punches whose workday may be in it.</summary>
    /// <param name="dates">The period.</param>
    internal static Interval Window(DateInterval dates) =>
        new(dates.Start.PlusDays(-MarginDays).AtMidnight().InUtc().ToInstant(), dates.End.PlusDays(MarginDays + 1).AtMidnight().InUtc().ToInstant());

    // Writes a file with the writer of its format: a CSV, or an XLSX whose rows fit in a sheet.
    private async Task<long> WriteAsync(Stream output, ExportLayout layout, IAsyncEnumerable<IExportRow> rows, CancellationToken cancellationToken)
    {
        if (layout.File.Format != ExportFileFormat.Xlsx)
        {
            return await CsvExportWriter.WriteAsync(output, layout, rows, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            return await XlsxExportWriter.WriteAsync(output, layout, rows, MaxSheetRows, cancellationToken).ConfigureAwait(false);
        }
        catch (ExportFileTooLargeException)
        {
            throw new ExportGenerationException(
                ExportGenerationErrors.FileTooLarge,
                string.Create(CultureInfo.InvariantCulture, $"The export file {layout.File.Name} has more than the {MaxSheetRows} rows a sheet holds."));
        }
    }

    private static bool Holds(AuthorityExportPlan plan, AdscriptionPeriod adscription) =>
        plan.Reaches(adscription.WorkSiteId) && adscription.ValidFrom <= plan.Dates.End && (adscription.ValidTo is not { } to || plan.Dates.Start < to);

    private static bool Reads(ExportLayout layout, string first, string second) =>
        layout.Columns.Any(column => !column.Withheld && (column.Field.Key == first || column.Field.Key == second));

    private static bool Reads(ExportLayout layout, string key) => Reads(layout, key, key);

    // The seq of the entry of each punch of a workday, the invalidated ones included, in ascending order and without repeating one: its references.
    private static List<long> Seqs(WorkdayForExport workday, IReadOnlyDictionary<Guid, PunchForExport> punches) =>
    [
        .. workday.PunchIds
            .Select(id => punches.TryGetValue(id, out var punch)
                ? punch.LedgerSeq
                : throw new InvalidOperationException(
                    "A workday of the export has a punch outside the read of its punches, so the entryHash of its entry cannot be written."))
            .Distinct()
            .Order(),
    ];

    private static DateTimeZone LocalZone(WorkdayForExport workday, Instant? at, IReadOnlyDictionary<Guid, PunchForExport> punches)
    {
        foreach (var id in workday.PunchIds)
        {
            if (at is { } instant && punches.TryGetValue(id, out var punch) && punch.Punch.At == instant)
            {
                return ExportZones.Of(punch.CaptureTimeZone);
            }
        }

        return ExportZones.Of(workday.ReferenceTimeZone);
    }

    private async IAsyncEnumerable<IExportRow> Rows(
        AuthorityExportPlan plan,
        EmployerProfile employer,
        ExportLayout layout,
        WorkSiteLabelCache labels,
        ISet<string> ruleSets,
        Dictionary<EmployeeId, SortedSet<long>> references,
        FirstPass? first,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        EmployeeId? after = null;
        while (true)
        {
            var page = await organization.ListEmployerEmploymentsAsync(
                plan.EmployerId, plan.Dates, after, IOrganizationQueries.MaxEmployerEmploymentWorkers, cancellationToken).ConfigureAwait(false);
            if (page.Count == 0)
            {
                yield break;
            }

            after = page[^1].Employee;
            var workers = Population(plan, page);
            if (workers.Count == 0)
            {
                continue;
            }

            EmployeeId[] ids = [.. workers.Select(static worker => worker.Employee)];
            if (first is not null)
            {
                foreach (var (employee, head) in await ledger.GetChainHeadsAsync(ids, cancellationToken).ConfigureAwait(false))
                {
                    first.Cut[employee] = head;
                }

                first.Population.AddRange(workers);
            }

            var names = await organization.GetEmployeeDisplayNamesAsync(ids, cancellationToken).ConfigureAwait(false);
            foreach (var worker in workers)
            {
                var context = new WorkerContext(plan, employer, layout, labels, ruleSets, references, worker, names.GetValueOrDefault(worker.Employee));
                var rows = layout.File.Dataset switch
                {
                    ExportVocabulary.Workdays => await WorkdayRowsAsync(context, cancellationToken).ConfigureAwait(false),
                    ExportVocabulary.Punches => await PunchRowsAsync(context, cancellationToken).ConfigureAwait(false),
                    ExportVocabulary.Employees => await EmployeeRowsAsync(context, cancellationToken).ConfigureAwait(false),
                    _ => throw new InvalidOperationException($"The export file {layout.File.Name} is of the data set {layout.File.Dataset}, which has no rows."),
                };
                foreach (var row in rows)
                {
                    yield return row;
                }
            }
        }
    }

    private async ValueTask<IReadOnlyList<IExportRow>> WorkdayRowsAsync(WorkerContext context, CancellationToken cancellationToken)
    {
        var plan = context.Plan;
        var workdays = await attendance.GetWorkdaysForExportAsync(context.Worker.Employee, plan.Dates, cancellationToken).ConfigureAwait(false);
        var held = workdays.Where(workday => plan.Holds(workday.EmployerId, workday.WorkSiteId, workday.Date)).ToList();
        if (held.Count == 0)
        {
            return [];
        }

        // The local start and end are of the zone where their punch was captured (RF-AUT-002), and the references of a workday are the entries of its
        // punches (31c-1): the punches are read only when the template asks for one of them, and the hashes only for the references.
        var withReferences = Reads(context.Layout, ExportVocabulary.WorkdayEntryHashes);
        IReadOnlyDictionary<Guid, PunchForExport> punches = withReferences || Reads(context.Layout, "workday.startLocal", "workday.endLocal")
            ? (await timeTracking.GetPunchesForExportAsync(context.Worker.Employee, Window(plan.Dates), withCoordinates: false, cancellationToken)
                .ConfigureAwait(false)).ToDictionary(static punch => punch.Punch.PunchId)
            : new Dictionary<Guid, PunchForExport>();
        var seqs = withReferences ? held.Select(workday => Seqs(workday, punches)).ToList() : null;
        var hashes = seqs is null
            ? null
            : await EntryHashesAsync(context, seqs.SelectMany(static workday => workday), cancellationToken).ConfigureAwait(false);
        await context.Labels.LoadAsync(held.Select(static workday => workday.WorkSiteId), cancellationToken).ConfigureAwait(false);
        context.RuleSets.UnionWith(held.Select(static workday => workday.RuleSetVersion));
        return
        [
            .. held.Select((workday, index) => new WorkdayExportRow(
                context.Party(workday.WorkSiteId, workday.Date),
                workday,
                LocalZone(workday, workday.Start, punches),
                LocalZone(workday, workday.End, punches),
                seqs is null || hashes is null ? null : [.. seqs[index].Select(seq => hashes[seq])])),
        ];
    }

    private async ValueTask<IReadOnlyList<IExportRow>> PunchRowsAsync(WorkerContext context, CancellationToken cancellationToken)
    {
        var plan = context.Plan;
        var employee = context.Worker.Employee;

        // The exact coordinates are read (and decrypted) only when the request included them and the template has a column for them (PRV-035).
        var withCoordinates = Reads(context.Layout, "punch.latitude", "punch.longitude");
        var punches = await timeTracking.GetPunchesForExportAsync(employee, Window(plan.Dates), withCoordinates, cancellationToken).ConfigureAwait(false);
        if (punches.Count == 0)
        {
            return [];
        }

        // The date of the workday of a punch: the one a ReassignWorkdayDate gave it, or the one the calculation recorded, or, while the calculation has
        // not seen it, its local date in the zone of reference (RN-004).
        var around = new DateInterval(plan.Dates.Start.PlusDays(-MarginDays), plan.Dates.End.PlusDays(MarginDays));
        Dictionary<Guid, LocalDate> calculated = [];
        foreach (var workday in await attendance.GetWorkdaysForExportAsync(employee, around, cancellationToken).ConfigureAwait(false))
        {
            foreach (var id in workday.PunchIds)
            {
                calculated.TryAdd(id, workday.Date);
            }
        }

        var held = punches
            .Select(punch => (Punch: punch, Date: punch.Punch.WorkdayDate
                ?? (calculated.TryGetValue(punch.Punch.PunchId, out var date) ? date : punch.Punch.At.InZone(ExportZones.Of(punch.ReferenceTimeZone)).Date)))
            .Where(punch => plan.Holds(punch.Punch.EmployerId, punch.Punch.WorkSiteId, punch.Date))
            .OrderBy(static punch => punch.Date)
            .ToList();
        await context.Labels.LoadAsync(held.Select(static punch => punch.Punch.WorkSiteId), cancellationToken).ConfigureAwait(false);

        // The reference of each punch written is the entry that recorded it (31c-1), read only when the template asks for it.
        var hashes = Reads(context.Layout, ExportVocabulary.PunchEntryHash)
            ? await EntryHashesAsync(context, held.Select(static punch => punch.Punch.LedgerSeq), cancellationToken).ConfigureAwait(false)
            : null;
        return
        [
            .. held.Select(punch => new PunchExportRow(
                context.Party(punch.Punch.WorkSiteId, punch.Date), punch.Punch, punch.Date, hashes is null ? null : hashes[punch.Punch.LedgerSeq])),
        ];
    }

    /// <summary>
    /// The stored <c>entryHash</c> of each of <paramref name="seqs"/> of the chain of the worker, in pages of <see cref="IIntegrityLedger.MaxEntryHashes"/>,
    /// each one recorded as a reference of the worker (<see cref="GeneratedAuthorityExport.References"/>).
    /// </summary>
    /// <exception cref="EvidenceIntegrityException">The chain does not have one of them (SEC-006): a punch is never written without its entry.</exception>
    private async ValueTask<Dictionary<long, ReadOnlyMemory<byte>>> EntryHashesAsync(
        WorkerContext context, IEnumerable<long> seqs, CancellationToken cancellationToken)
    {
        var employee = context.Worker.Employee;
        long[] wanted = [.. seqs.Distinct().Order()];
        Dictionary<long, ReadOnlyMemory<byte>> hashes = [];
        if (wanted.Length == 0)
        {
            return hashes;
        }

        foreach (var page in wanted.Chunk(IIntegrityLedger.MaxEntryHashes))
        {
            var found = await ledger.GetEntryHashesAsync(employee, page, cancellationToken).ConfigureAwait(false);
            foreach (var seq in page)
            {
                hashes[seq] = found.TryGetValue(seq, out var hash)
                    ? hash
                    : throw new EvidenceIntegrityException(
                        $"The entry {seq} of a chain is missing although a row of the export references it (SEC-006).", null, employee, seq);
            }
        }

        context.Reference(wanted);
        return hashes;
    }

    private static async ValueTask<IReadOnlyList<IExportRow>> EmployeeRowsAsync(WorkerContext context, CancellationToken cancellationToken)
    {
        var plan = context.Plan;
        List<IExportRow> rows = [];
        foreach (var employment in context.Worker.Employments)
        {
            var adscriptions = employment.Adscriptions.Where(adscription => Holds(plan, adscription)).OrderBy(static adscription => adscription.ValidFrom).ToList();
            if (adscriptions.Count == 0)
            {
                // A relation without an adscription in the period is written once, without a work site, unless the export is limited to work sites.
                if (plan.WorkSites.Count == 0)
                {
                    rows.Add(new EmployeeExportRow(context.Party(null, employment), employment, null));
                }

                continue;
            }

            await context.Labels.LoadAsync(adscriptions.Select(static adscription => adscription.WorkSiteId), cancellationToken).ConfigureAwait(false);
            rows.AddRange(adscriptions.Select(adscription => new EmployeeExportRow(context.Party(adscription.WorkSiteId, employment), employment, adscription)));
        }

        return rows;
    }

    /// <summary>A worker of the export with their relations with the employer in the period, ordered by hire date.</summary>
    /// <param name="Employee">The worker.</param>
    /// <param name="Employments">The relations.</param>
    internal sealed record ExportWorker(EmployeeId Employee, IReadOnlyList<EmployerEmployment> Employments)
    {
        /// <summary>
        /// The number of the worker at the employer on <paramref name="date"/>: that of the relation in force that day, or of the latest one when no
        /// relation covers it (a day the calculation recorded under the employer outside the dates of its relations).
        /// </summary>
        /// <param name="date">The workday date.</param>
        public string NumberOn(LocalDate date) =>
            (Employments.FirstOrDefault(employment => employment.HireDate <= date && (employment.TerminationDate is not { } last || date <= last))
                ?? Employments[^1]).EmployeeNumber;
    }

    /// <summary>What the first pass reads besides its rows: the cut by <c>seq</c> and the population, of the same moment as every pass.</summary>
    /// <param name="Cut">The head of the chain of each worker that has one.</param>
    /// <param name="Population">The workers of the export, in the order of the pages.</param>
    private sealed record FirstPass(Dictionary<EmployeeId, ChainCut> Cut, List<ExportWorker> Population);

    /// <summary>What the rows of one worker need.</summary>
    private sealed record WorkerContext(
        AuthorityExportPlan Plan,
        EmployerProfile Employer,
        ExportLayout Layout,
        WorkSiteLabelCache Labels,
        ISet<string> RuleSets,
        Dictionary<EmployeeId, SortedSet<long>> References,
        ExportWorker Worker,
        string? Name)
    {
        public void Reference(IEnumerable<long> seqs)
        {
            if (!References.TryGetValue(Worker.Employee, out var referenced))
            {
                References[Worker.Employee] = referenced = [];
            }

            referenced.UnionWith(seqs);
        }

        public ExportRowParty Party(Guid workSite, LocalDate date) => new(Employer, workSite, Labels[workSite], Worker.NumberOn(date), Name);

        public ExportRowParty Party(Guid? workSite, EmployerEmployment employment) =>
            new(Employer, workSite, workSite is { } id ? Labels[id] : null, employment.EmployeeNumber, Name);
    }

    /// <summary>The code and name of the work sites already read, so that each one is read once per export, in groups of up to 200.</summary>
    private sealed class WorkSiteLabelCache(IOrganizationQueries organization)
    {
        private readonly Dictionary<Guid, WorkSiteLabel?> labels = [];

        public WorkSiteLabel? this[Guid workSite] => labels.GetValueOrDefault(workSite);

        public async ValueTask LoadAsync(IEnumerable<Guid> workSites, CancellationToken cancellationToken)
        {
            var missing = workSites.Where(workSite => !labels.ContainsKey(workSite)).Distinct().ToList();
            foreach (var chunk in missing.Chunk(IOrganizationQueries.MaxWorkSiteLabels))
            {
                var found = await organization.GetWorkSiteLabelsAsync(chunk, cancellationToken).ConfigureAwait(false);
                foreach (var workSite in chunk)
                {
                    labels[workSite] = found.GetValueOrDefault(workSite);
                }
            }
        }
    }
}
