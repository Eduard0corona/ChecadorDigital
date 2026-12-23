using System.Security.Cryptography;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Platform.Contracts.PublicVerification;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using Jornada.Verifier;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>What the package of an authority export is made of, besides the facts it reads (BLK-F1-030 part 30d-1).</summary>
/// <param name="ExportId">The export: the <c>folio</c> of the manifest (06 ENT-ExportJob <c>Id</c>).</param>
/// <param name="VerificationCode">The code of verification (<see cref="VerificationCodes.New"/>), which the export keeps (06 ENT-ExportJob
/// <c>VerificationCode</c>).</param>
/// <param name="ReasonCode">The reason of the request (<see cref="ExportReasonCode"/>, RF-AUT-005).</param>
/// <param name="Reference">The reference of the request (RF-AUT-005).</param>
/// <param name="RequestedBy">Who asked for the export: the <c>generatedBy</c> of the manifest.</param>
/// <param name="Template">The template version the request chose (RN-242, RF-AUT-006).</param>
/// <param name="Plan">What the export generates, with the definition of <paramref name="Template"/>.</param>
internal sealed record EvidencePackageRequest(
    Guid ExportId,
    string VerificationCode,
    string ReasonCode,
    string Reference,
    UserId RequestedBy,
    AuthorityExportTemplate Template,
    AuthorityExportPlan Plan)
{
    /// <summary>The package of <paramref name="job"/>, as the job of the queue <c>exports</c> reads it.</summary>
    /// <param name="job">The export.</param>
    /// <param name="template">The template version it names.</param>
    /// <param name="plan">Its plan (<see cref="AuthorityExportPlan.For"/>).</param>
    /// <param name="verificationCode">Its code of verification.</param>
    /// <exception cref="ExportGenerationException">The export has no reason or no reference (<see cref="ExportGenerationErrors.FiltersUnreadable"/>).</exception>
    public static EvidencePackageRequest For(ExportJob job, AuthorityExportTemplate template, AuthorityExportPlan plan, string verificationCode)
    {
        ArgumentNullException.ThrowIfNull(job);
        return job.ReasonCode is { Length: > 0 } reason && job.Reference is { Length: > 0 } reference
            ? new EvidencePackageRequest(job.Id, verificationCode, reason, reference, job.RequestedByUserId, template, plan)
            : throw new ExportGenerationException(ExportGenerationErrors.FiltersUnreadable, "The export has no reason or no reference (RF-AUT-005).");
    }
}

/// <summary>An evidence package as it was written.</summary>
/// <param name="TakenAt">When the cut was taken: the <c>cutoff.takenAt</c> and the <c>generatedAt</c> of the manifest.</param>
/// <param name="Cut">The head of each chain of the export (06 ENT-ExportJob <c>CutoffJson</c>).</param>
/// <param name="RowCount">The rows of the files of <c>datos/</c>, <c>correcciones.csv</c> and <c>convenios.csv</c> included (06 ENT-ExportJob
/// <c>RowCount</c>).</param>
/// <param name="ManifestSha256">The SHA-256 of <c>manifest.json</c> (06 ENT-ExportJob <c>ManifestSha256</c>).</param>
/// <param name="ManifestKid">The key that signed it (06 ENT-ExportJob <c>ManifestKid</c>).</param>
/// <param name="VerificationCode">The code of verification the manifest declares.</param>
/// <param name="Sha256">The SHA-256 of the ZIP (06 ENT-ExportFile <c>Sha256</c>).</param>
/// <param name="SizeBytes">The size of the ZIP (06 ENT-ExportFile <c>SizeBytes</c>).</param>
/// <param name="Entries">The files of the ZIP, <c>manifest.json</c> and <c>manifest.jws</c> included.</param>
/// <param name="EmployerLegalName">
/// The name of the employer of the manifest that the public registry of verification may show (<see cref="PublicVerifications.EmployerLegalName"/>,
/// BLK-F1-031 part 31d): its legal name when it is a persona moral, null for a persona física.
/// </param>
internal sealed record WrittenEvidencePackage(
    Instant TakenAt,
    IReadOnlyDictionary<EmployeeId, ChainCut> Cut,
    int RowCount,
    byte[] ManifestSha256,
    string ManifestKid,
    string VerificationCode,
    byte[] Sha256,
    long SizeBytes,
    int Entries,
    string? EmployerLegalName);

/// <summary>
/// Writes the evidence package of an authority export (05 §5.7, 04 REP-028, RF-AUT-002, RF-AUT-003; BLK-F1-030 parts 30d-1, 30e and 30f) as one ZIP to a
/// stream that may not seek: the notes, the template, the files of the template, the proofs, the chain of each worker, the corrections, the acts on the
/// agreement, the anchors, the manifest and its signature.
/// </summary>
/// <remarks>
/// <para>
/// Every read happens inside one <c>SNAPSHOT</c> read (<see cref="ISnapshotReader"/>, 05 §11.4): the files of <c>datos/</c>
/// (<see cref="AuthorityExportGenerator"/>, which also reads the cut and the population), the corrections of the population
/// (<see cref="ICorrectionExportQueries"/>, one read per section and page of <see cref="ICorrectionExportQueries.MaxEmployees"/> workers, held in memory
/// until their file is written) with the entry <c>CorrectionProposed</c> of each <c>AddPunch</c> not applied (<see cref="IIntegrityLedger.GetFactAsync"/>:
/// its employer says whose it is), the acts on the agreement of the employer of the population as their chains record them (<see cref="IAgreementEvidence"/>,
/// one read per page of <see cref="IAgreementEvidence.MaxEmployees"/> workers with a chain, held in memory until their file is written), and the evidence
/// of Integrity (<see cref="IIntegrityEvidence"/>): <see cref="IIntegrityEvidence.GetChainsAsync"/> for each
/// page of <see cref="IIntegrityEvidence.MaxChains"/> chains of the cut, by the canonical text of the worker id;
/// <see cref="IIntegrityEvidence.ReadProofsAsync"/> with every chain; <see cref="IIntegrityEvidence.ReadLedgerAsync"/> for each chain with segments;
/// <see cref="IIntegrityEvidence.GetAnchorsAsync"/> with every chain. The proofs go before the ledger because the leaf of the base day of a segment is
/// the hash its lines chain from, which the rows of the corrections and of the agreements need. The days of the evidence are the period with one UTC day of
/// margin on each side. The manifest is signed after the read.
/// </para>
/// <para>
/// The entries go in this order: <c>LEEME.txt</c>; <c>plantilla/{id}.json</c>; <c>datos/</c> in the order of the template; <c>pruebas/</c> (by day, then
/// by worker) and <c>ledger/</c> (by worker) in the order Integrity gives them; <c>datos/correcciones.csv</c> (<see cref="CorrectionsExportFile"/>), written
/// even without a correction; <c>datos/convenios.csv</c> (<see cref="AgreementsExportFile"/>), with a row for each worker of the export; <c>anclajes/</c>
/// (by day); <c>manifest.json</c>; <c>manifest.jws</c>. Every entry has
/// the instant of the cut (UTC, as MS-DOS date and time): one reading of the clock gives the <c>cutoff.takenAt</c>, the <c>generatedAt</c> and the
/// date of the entries. So the same facts, cut, request and instant give the same bytes of every entry and of the ZIP (TST-080), but for
/// <c>manifest.jws</c>: ECDSA signs with a random nonce, so two signatures of the same manifest differ (both verify).
/// </para>
/// <para>
/// A failure (an <see cref="EvidenceIntegrityException"/>, a source, the signer, a cancellation) propagates as it is, and the package stays without its
/// end record: what was written is not a ZIP that a reader opens (<see cref="PackageZipWriter"/>). Nothing personal is logged.
/// </para>
/// <para>
/// The entries the rows of <c>datos/correcciones.csv</c> reference (each event of a correction, the punch it corrects and the entry that applied it) go to
/// <see cref="IIntegrityEvidence.GetChainsAsync"/> as the <see cref="ChainEvidenceRequest.ReferencedSeqs"/> of their worker, so the whole UTC day of each one
/// is in <c>ledger/</c> even when it is outside the period (a correction answered weeks later); the writer checks that every one is at most the cut and
/// inside a segment Integrity gave, and fails otherwise. Each row writes the <c>entryHash</c> of the entries it references, recomputed from the lines of
/// <c>ledger/</c> as they go to the ZIP (from the genesis, or from the leaf of the proof of the base day of their segment): a referenced entry without its
/// hash, a proof of a base day that is not of the entry before its segment, or a chain that does not end at the hash of its cut is an
/// <see cref="InvalidOperationException"/>, as any other broken invariant of the package. A worker of the cut without entries in those days nor
/// referenced ones is in <c>cutoff.chains</c> but not in <c>ledger</c> (a chain of the ledger has at least one segment) and has no <c>ledger/</c> file.
/// </para>
/// <para>
/// The rows of <c>datos/convenios.csv</c> reference the entry <c>AgreementAccepted</c> of each act they write (BLK-F1-030 part 30f): its <c>seq</c> joins
/// the <see cref="ChainEvidenceRequest.ReferencedSeqs"/> of its worker and the same checks, so the whole UTC day of an act before the period is in
/// <c>ledger/</c> too, and its <c>entryHash</c> is recomputed from the lines of <c>ledger/</c> as those of the corrections are. The row writes the hash
/// Integrity read with the act (<see cref="ChainedAgreementAct.EntryHash"/>) only when it is the recomputed one; otherwise, or when the act is of a worker
/// that was not asked for, it is an <see cref="InvalidOperationException"/>.
/// </para>
/// <para>
/// The columns <c>punch.entryHash</c> and <c>workday.entryHashes</c> of the files of the template (BLK-F1-031 part 31c-1) reference entries too: the
/// generator writes the hash each entry stores, read in the same snapshot before <c>ledger/</c> (<see cref="IIntegrityLedger.GetEntryHashesAsync"/>), and
/// gives their <c>seq</c> (<see cref="GeneratedAuthorityExport.References"/>). They join the references of the corrections in
/// <see cref="ChainEvidenceRequest.ReferencedSeqs"/> and in the same checks (at most the cut, inside a segment), so the whole UTC day of each one is in
/// <c>ledger/</c>, and the read of the ledger, which compares the stored hash of every entry with the one its bytes give
/// (<see cref="IIntegrityEvidence.ReadLedgerAsync"/>), fails with an <see cref="EvidenceIntegrityException"/> when a stored hash is not the one its line
/// gives (SEC-006): the package is left without its end record, so no package names in <c>datos/</c> a hash that its <c>ledger/</c> does not give. The
/// writer does not recompute them: it keeps only their <c>seq</c>, not their hashes.
/// </para>
/// </remarks>
/// <param name="generator">The files of <c>datos/</c>, the cut and the population.</param>
/// <param name="corrections">The corrections of <c>datos/correcciones.csv</c>.</param>
/// <param name="ledger">The employer each <c>AddPunch</c> not applied was proposed under.</param>
/// <param name="agreements">The acts on the agreement of <c>datos/convenios.csv</c>.</param>
/// <param name="evidence">The chains, proofs and anchors.</param>
/// <param name="snapshot">The read of one point in time.</param>
/// <param name="signer">The signature of the manifest.</param>
/// <param name="tenantContext">The tenant of the scope.</param>
/// <param name="clock">The instant of the cut.</param>
internal sealed class EvidencePackageWriter(
    AuthorityExportGenerator generator,
    ICorrectionExportQueries corrections,
    IIntegrityLedger ledger,
    IAgreementEvidence agreements,
    IIntegrityEvidence evidence,
    ISnapshotReader snapshot,
    IManifestSigner signer,
    ITenantContext tenantContext,
    IClock clock)
{
    /// <summary>The media type of the package.</summary>
    public const string ContentType = "application/zip";

    /// <summary>The name of the system in the <c>generator</c> of the manifest, as in the <c>generator</c> of <c>anchor.json</c>.</summary>
    public const string GeneratorName = "Jornada.Worker";

    /// <summary>
    /// The <c>generator</c> of the manifest: <c>Jornada.Worker/{major.minor.build}</c>, the version of this assembly, in the form of the <c>generator</c> of
    /// <c>anchor.json</c> (BLK-F1-015), which takes it from its own module; every assembly of the solution has the version of the build.
    /// </summary>
    public static readonly string Generator =
        $"{GeneratorName}/{(typeof(EvidencePackageWriter).Assembly.GetName().Version ?? new Version(0, 0, 0)).ToString(3)}";

    /// <summary>Writes the package of <paramref name="request"/> to <paramref name="output"/>.</summary>
    /// <param name="request">The export.</param>
    /// <param name="output">Where the ZIP goes, forward only; it stays open, and it holds a ZIP only when this returns.</param>
    /// <param name="cancellationToken">Cancels the writing.</param>
    /// <exception cref="ArgumentException">The code of verification is not one.</exception>
    /// <exception cref="InvalidOperationException">There is no tenant scope, or an invariant of the package is broken: a row references an entry
    /// after the cut or outside the segments Integrity gave, the proof of a base day is not of the entry before its segment, a chain recomputed from its
    /// lines does not end at its cut, a referenced entry has no hash, or the hash of an act on the agreement is not the one its line gives.</exception>
    /// <exception cref="ExportGenerationException">The export cannot be generated (the generator says why), or a file of its template has the name of
    /// <c>datos/correcciones.csv</c> or <c>datos/convenios.csv</c> (<see cref="ExportGenerationErrors.TemplateFileReserved"/>); nothing was written.</exception>
    /// <exception cref="EvidenceIntegrityException">The evidence of a chain, a proof or an anchor does not verify (SEC-006, SEC-007).</exception>
    /// <exception cref="CryptographicException">The signer refused (<see cref="IManifestSigner.SignAsync"/>).</exception>
    public async Task<WrittenEvidencePackage> WriteAsync(EvidencePackageRequest request, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(output);
        if (!VerificationCodes.IsValid(request.VerificationCode))
        {
            throw new ArgumentException("The code of verification of a package is 12 characters of Crockford's base32 in three groups of 4.", nameof(request));
        }

        if (request.Plan.Template.Files.Any(static file => file.Name is CorrectionsExportFile.ReservedTemplateName or AgreementsExportFile.ReservedTemplateName))
        {
            throw new ExportGenerationException(
                ExportGenerationErrors.TemplateFileReserved,
                "A file of the template has the name of the file of the corrections or of the agreements the package writes itself.");
        }

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The package of an export needs a tenant scope and there is none (05 §4.3).");
        var read = await snapshot.ReadAsync(token => ReadAsync(request, tenant, output, token), cancellationToken).ConfigureAwait(false);
        await using (read.Zip.ConfigureAwait(false))
        {
            var manifest = Manifest(request, tenant, read).Canonicalize();
            var signature = await signer.SignAsync(manifest, cancellationToken).ConfigureAwait(false);
            await read.Zip.WriteAsync(PackageV1.ManifestPath, manifest, cancellationToken).ConfigureAwait(false);
            await read.Zip.WriteAsync(PackageV1.SignaturePath, signature.Canonicalize(), cancellationToken).ConfigureAwait(false);
            var zip = await read.Zip.FinishAsync(cancellationToken).ConfigureAwait(false);
            return new WrittenEvidencePackage(
                read.TakenAt,
                read.Generated.Cut,
                DataRows(read),
                SHA256.HashData(manifest),
                signature.Kid,
                request.VerificationCode,
                zip.Sha256,
                zip.SizeBytes,
                zip.Entries,
                PublicVerifications.EmployerLegalName(read.Generated.Employer.LegalName, read.Generated.Employer.Rfc));
        }
    }

    /// <summary>
    /// The manifest of a package (<c>jornada-manifest/v1</c>): every list in its order and without repeating an item, as
    /// <see cref="ManifestV1.Canonicalize"/> asks.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><c>employer.registrations</c>: the numbers of the employer (06 ENT-EmployerRegistration) of the whole employer or of a work site of the
    /// scope (all of them when the scope names none), in force or not. <c>SUPUESTO:</c> a registration ended before the period is still declared: the
    /// profile does not say when it ended.</item>
    /// <item><c>scope.employees</c>: null when the request names no worker (everyone in the scope).</item>
    /// <item><c>sensitive.coordinates</c>: whether a file of <c>datos/</c> carries the exact coordinates (the request included them and the template has a
    /// column for them); <c>sensitive.selfies</c> is false while no file carries a selfie (<c>SUPUESTO</c>, REP-028 "sin fotos" by default).</item>
    /// <item><c>cutoff.chains</c>: the head of every worker of the export with a chain; one without a chain yet is not declared (no <c>seq</c> 0).</item>
    /// </list>
    /// </remarks>
    internal static ManifestV1 Manifest(EvidencePackageRequest request, TenantId tenant, PackageRead read)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(read);
        var plan = request.Plan;
        var byId = Comparer<Guid>.Create(AnchorV1.CompareIds);
        var employer = read.Generated.Employer;
        var registrations = employer.Registrations
            .Where(registration => registration.WorkSiteId is not { } workSite || plan.WorkSites.Count == 0 || plan.WorkSites.Contains(workSite))
            .Select(static registration => registration.Number)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        var coordinates = plan.IncludeCoordinates && plan.Template.Files.Any(static file =>
            file.Columns.Any(column => ExportVocabulary.Field(file.Dataset, column.Field) is { Sensitive: true }));
        var instant = LedgerV1.FormatInstant(read.TakenAt.ToDateTimeOffset());
        return new ManifestV1(
            request.ExportId,
            request.VerificationCode,
            tenant.Value,
            new ManifestEmployerV1(employer.EmployerId, employer.LegalName, employer.Rfc, registrations),
            new ManifestScopeV1(
                plan.Dates.Start.ToDateOnly(),
                plan.Dates.End.ToDateOnly(),
                [.. plan.WorkSites.Order(byId)],
                plan.Employees.Count == 0 ? null : [.. plan.Employees.Select(static employee => employee.Value).Order(byId)]),
            new ManifestReasonV1(request.ReasonCode, request.Reference),
            new ManifestSensitiveV1(coordinates, Selfies: false),
            new ManifestTemplateV1(request.Template.Code, request.Template.Version, EvidencePackageContent.TemplatePath(request.Template.Id)),
            read.Generated.RuleSetVersions,
            instant,
            request.RequestedBy.Value,
            Generator,
            new ManifestCutoffV1(
                instant,
                [.. read.Generated.Cut.OrderBy(static pair => pair.Key.Value, byId)
                    .Select(static pair => new ManifestChainV1(pair.Key.Value, pair.Value.LastSeq, pair.Value.LastEntryHash))]),
            [.. read.Chains.Where(static chain => chain.Segments.Count > 0).Select(static chain => new ManifestLedgerV1(
                chain.Employee.Value,
                [.. chain.Segments.Select(static segment => new ManifestSegmentV1(segment.FromSeq, segment.ToSeq, segment.BaseDate?.ToDateOnly()))]))],
            read.Anchors is { } anchors ? new ManifestAnchorsV1(anchors.From.ToDateOnly(), anchors.To.ToDateOnly()) : null,
            [.. read.Files.OrderBy(static file => file.Path, StringComparer.Ordinal)]);
    }

    // Everything the package reads, in one snapshot; the ZIP is disposed (and so left without its end record) when any of it fails.
    private async Task<PackageRead> ReadAsync(EvidencePackageRequest request, TenantId tenant, Stream output, CancellationToken cancellationToken)
    {
        var takenAt = clock.GetCurrentInstant();
        var zip = new PackageZipWriter(output, takenAt.InUtc().LocalDateTime);
        try
        {
            List<ManifestFileV1> files = [];
            async Task AddAsync(string path, ReadOnlyMemory<byte> bytes, long? rows)
            {
                await zip.WriteAsync(path, bytes, cancellationToken).ConfigureAwait(false);
                files.Add(ManifestFileV1.Create(path, bytes.Span, rows));
            }

            var plan = request.Plan;
            await AddAsync(
                EvidencePackageContent.ReadmePath,
                EvidencePackageContent.Readme(request.ExportId, request.VerificationCode, plan.Dates, request.ReasonCode, request.Reference),
                null).ConfigureAwait(false);
            await AddAsync(EvidencePackageContent.TemplatePath(request.Template.Id), EvidencePackageContent.Template(request.Template.Definition), null)
                .ConfigureAwait(false);

            var generated = await generator.GenerateAsync(plan, (fileName, _) => zip.Open(EvidencePackageContent.DataPath(fileName)), cancellationToken)
                .ConfigureAwait(false);
            files.AddRange(generated.Files.Select(static file =>
                new ManifestFileV1(EvidencePackageContent.DataPath(file.FileName), file.Sha256, file.SizeBytes, EvidencePackageContent.ManifestRows(file))));

            // The corrections and the acts on the agreement (30f), read before the chains: their rows say which entries outside the period the package
            // carries, and write the hash of each one, which the writer recomputes from the lines of ledger/.
            var found = await ReadCorrectionsAsync(plan, generated.Workers, cancellationToken).ConfigureAwait(false);
            var agreed = await ReadAgreementsAsync(plan, generated, cancellationToken).ConfigureAwait(false);
            Dictionary<EmployeeId, SortedSet<long>> recomputed = [];
            foreach (var row in found)
            {
                Add(recomputed, row.Correction.Employee, CorrectionsExportFile.ReferencedSeqs(row.Correction));
            }

            foreach (var (worker, rows) in agreed.Where(static worker => worker.Rows.Count > 0))
            {
                Add(recomputed, worker.Employee, rows.Select(static row => row.Act.Seq));
            }

            // Every entry a row of the package references: those of the corrections, of the agreements and those whose stored hash the files of datos/
            // wrote (31c-1). The read of the ledger checks each stored hash against its bytes (IIntegrityEvidence.ReadLedgerAsync), so all of them must be
            // inside its segments.
            Dictionary<EmployeeId, SortedSet<long>> referenced = [];
            foreach (var (employee, seqs) in recomputed)
            {
                Add(referenced, employee, seqs);
            }

            foreach (var (employee, seqs) in generated.References)
            {
                Add(referenced, employee, seqs);
            }

            foreach (var (employee, seqs) in referenced)
            {
                if (seqs.Count > 0 && (!generated.Cut.TryGetValue(employee, out var head) || seqs.Max > head.LastSeq))
                {
                    throw new InvalidOperationException(
                        "A row of the package references an entry after the cut of its chain: the cut and the rows are read in one snapshot.");
                }
            }

            // The evidence of Integrity over the period with one UTC day of margin on each side and the referenced entries.
            var days = new EvidenceDays(plan.Dates.Start.PlusDays(-1), plan.Dates.End.PlusDays(1));
            List<ChainEvidence> chains = [];
            foreach (var page in generated.Cut.OrderBy(static pair => pair.Key.Value, Comparer<Guid>.Create(AnchorV1.CompareIds)).Chunk(IIntegrityEvidence.MaxChains))
            {
                chains.AddRange(await evidence.GetChainsAsync(
                    days,
                    [.. page.Select(pair => new ChainEvidenceRequest(pair.Key, pair.Value, referenced.TryGetValue(pair.Key, out var seqs) ? [.. seqs] : []))],
                    cancellationToken).ConfigureAwait(false));
            }

            foreach (var chain in chains)
            {
                if (referenced.TryGetValue(chain.Employee, out var seqs)
                    && seqs.Any(seq => !chain.Segments.Any(segment => segment.FromSeq <= seq && seq <= segment.ToSeq)))
                {
                    throw new InvalidOperationException("The evidence of a chain leaves out of its segments an entry that a row of the package references.");
                }
            }

            // The proofs before the ledger: the leaf of the base day of a segment is the hash its lines chain from.
            var bases = Bases(chains, recomputed);
            Dictionary<(EmployeeId Employee, long Seq), byte[]> leaves = [];
            await foreach (var proof in evidence.ReadProofsAsync(chains, cancellationToken).ConfigureAwait(false))
            {
                await AddAsync(PackageV1.ProofPath(proof.Date.ToDateOnly(), proof.Employee.Value), proof.CanonicalBytes, null).ConfigureAwait(false);
                if (bases.TryGetValue((proof.Employee, proof.Date), out var seq))
                {
                    var leaf = ProofV1.Parse(proof.CanonicalBytes).Leaf;
                    leaves[(proof.Employee, seq)] = leaf.Employee == proof.Employee.Value && leaf.Seq == seq
                        ? leaf.EntryHash.ToArray()
                        : throw new InvalidOperationException("The proof of the base day of a segment is not of the entry before the segment.");
                }
            }

            Dictionary<EmployeeId, Dictionary<long, byte[]>> hashes = [];
            foreach (var chain in chains.Where(static chain => chain.Segments.Count > 0))
            {
                Dictionary<long, byte[]>? captured = null;
                if (recomputed.TryGetValue(chain.Employee, out var seqs) && seqs.Count > 0)
                {
                    hashes[chain.Employee] = captured = [];
                }

                files.Add(await WriteLedgerAsync(zip, tenant, chain, seqs, leaves, captured, cancellationToken).ConfigureAwait(false));
            }

            // The corrections and the agreements after the ledger, with the hash of each entry their rows reference as the lines of ledger/ recompute it.
            files.Add(await WriteCorrectionsAsync(zip, found, hashes, cancellationToken).ConfigureAwait(false));
            files.Add(await WriteAgreementsAsync(zip, plan, agreed, hashes, cancellationToken).ConfigureAwait(false));

            var anchors = await evidence.GetAnchorsAsync(days, chains, cancellationToken).ConfigureAwait(false);
            foreach (var anchor in anchors?.Days ?? [])
            {
                await AddAsync(PackageV1.AnchorPath(anchor.Date.ToDateOnly()), anchor.CanonicalBytes, null).ConfigureAwait(false);
            }

            return new PackageRead(zip, takenAt, generated, chains, anchors, files);
        }
        catch
        {
            await zip.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static void Add(Dictionary<EmployeeId, SortedSet<long>> referenced, EmployeeId employee, IEnumerable<long> seqs)
    {
        if (!referenced.TryGetValue(employee, out var set))
        {
            referenced[employee] = set = [];
        }

        set.UnionWith(seqs);
    }

    // The rows of the files of datos/: those of the template as the generator wrote them, in any format (a sheet has no rows in the manifest, part
    // 29h-1), and those the manifest declares of the corrections and the agreements.
    private static int DataRows(PackageRead read)
    {
        var template = read.Generated.Files.Select(static file => EvidencePackageContent.DataPath(file.FileName)).ToHashSet(StringComparer.Ordinal);
        var others = read.Files
            .Where(file => file.Path.StartsWith(EvidencePackageContent.DataFolder, StringComparison.Ordinal) && !template.Contains(file.Path))
            .Sum(static file => file.Rows ?? 0);
        return checked(read.Generated.RowCount + (int)others);
    }

    // The base day of each segment of a chain whose entries a correction or an agreement references, with the seq of its leaf: the entry before the segment.
    private static Dictionary<(EmployeeId Employee, LocalDate Date), long> Bases(
        IReadOnlyList<ChainEvidence> chains, Dictionary<EmployeeId, SortedSet<long>> referenced)
    {
        Dictionary<(EmployeeId Employee, LocalDate Date), long> bases = [];
        foreach (var chain in chains.Where(chain => referenced.TryGetValue(chain.Employee, out var seqs) && seqs.Count > 0))
        {
            foreach (var segment in chain.Segments.Where(static segment => segment.FromSeq > 1))
            {
                var date = segment.BaseDate ?? throw new InvalidOperationException("A segment of a chain that does not start at the genesis has no base day.");
                bases[(chain.Employee, date)] = segment.FromSeq - 1;
            }
        }

        return bases;
    }

    // Every correction of the export, by section and then by page of the population, with its worker and its reference zone; those the export does not
    // hold (another employer, a site out of the scope) are left out. An AddPunch not applied is of the employer of its proposal, read from the chain. In
    // memory: the rows are written after the ledger, with the hashes it gives.
    private async Task<List<CorrectionRow>> ReadCorrectionsAsync(
        AuthorityExportPlan plan, IReadOnlyList<AuthorityExportGenerator.ExportWorker> workers, CancellationToken cancellationToken)
    {
        List<CorrectionRow> rows = [];
        foreach (var section in CorrectionsExportFile.Sections)
        {
            foreach (var page in workers.Chunk(ICorrectionExportQueries.MaxEmployees))
            {
                var byEmployee = page.ToDictionary(static worker => worker.Employee);
                var found = await corrections.GetCorrectionsForExportAsync(
                    [.. page.Select(static worker => worker.Employee)], plan.Dates, section.Statuses, cancellationToken).ConfigureAwait(false);
                foreach (var correction in found)
                {
                    var worker = byEmployee.TryGetValue(correction.Employee, out var known)
                        ? known
                        : throw new InvalidOperationException("TimeTracking gave a correction of a worker the export did not ask for.");
                    var proposalEmployer = CorrectionsExportFile.PlacedByProposal(correction)
                        ? await ProposalEmployerAsync(correction, cancellationToken).ConfigureAwait(false)
                        : (Guid?)null;
                    if (CorrectionsExportFile.Zone(plan, worker, correction, proposalEmployer) is { } zone)
                    {
                        rows.Add(new CorrectionRow(section.Code, worker, correction, zone));
                    }
                }
            }
        }

        return rows;
    }

    // The employer an AddPunch not applied was proposed under: the one its first event, the proposal, was chained with (CorrectionWindow took it from
    // the placement of the worker at the proposed time). As TimeTracking answers it (CorrectionAnswers.EmployerAsync), never derived again from the
    // structure in force, so the package agrees with the line of that entry in ledger/.
    private async Task<Guid> ProposalEmployerAsync(CorrectionForExport correction, CancellationToken cancellationToken)
    {
        var proposal = correction.Events.Count > 0
            ? correction.Events[0]
            : throw new InvalidOperationException("A correction has its proposal as its first event.");
        var fact = await ledger.GetFactAsync(correction.Employee, proposal.LedgerSeq, cancellationToken).ConfigureAwait(false);
        return fact is not null && fact.Type == Integrity.Contracts.Ledger.LedgerEntryTypes.CorrectionProposed && fact.SourceId == proposal.EventId
            ? fact.EmployerId
            : throw new InvalidOperationException("The first event of a correction is chained as its proposal.");
    }

    // The acts on the agreement of the employer of each worker of the population that datos/convenios.csv holds (AgreementsExportFile.Select), in the order
    // of the population: one read per page of workers with a chain (a worker without one has no act), each act of a worker asked for.
    private async Task<List<(AuthorityExportGenerator.ExportWorker Worker, IReadOnlyList<AgreementRow> Rows)>> ReadAgreementsAsync(
        AuthorityExportPlan plan, GeneratedAuthorityExport generated, CancellationToken cancellationToken)
    {
        Dictionary<EmployeeId, List<ChainedAgreementAct>> acts = [];
        foreach (var page in generated.Workers.Where(worker => generated.Cut.ContainsKey(worker.Employee)).Chunk(IAgreementEvidence.MaxEmployees))
        {
            var chains = page.ToDictionary(static worker => worker.Employee, worker => generated.Cut[worker.Employee]);
            foreach (var act in await agreements.GetAgreementActsAsync(plan.EmployerId, chains, cancellationToken).ConfigureAwait(false))
            {
                if (!chains.ContainsKey(act.Employee))
                {
                    throw new InvalidOperationException("Integrity gave an act on the agreement of a worker the export did not ask for.");
                }

                if (!acts.TryGetValue(act.Employee, out var list))
                {
                    acts[act.Employee] = list = [];
                }

                list.Add(act);
            }
        }

        return [.. generated.Workers.Select(worker => (worker, AgreementsExportFile.Select(plan, worker, acts.TryGetValue(worker.Employee, out var list) ? list : [])))];
    }

    // datos/convenios.csv, hashed on the way to the ZIP: the acts of each worker, or a row without an act. The hash each row writes is the one Integrity
    // read with the act, and only when it is the one the lines of ledger/ recompute.
    private static async Task<ManifestFileV1> WriteAgreementsAsync(
        PackageZipWriter zip,
        AuthorityExportPlan plan,
        IReadOnlyList<(AuthorityExportGenerator.ExportWorker Worker, IReadOnlyList<AgreementRow> Rows)> agreed,
        Dictionary<EmployeeId, Dictionary<long, byte[]>> hashes,
        CancellationToken cancellationToken)
    {
        foreach (var (worker, rows) in agreed)
        {
            foreach (var row in rows)
            {
                if (!hashes.TryGetValue(worker.Employee, out var chain) || !chain.TryGetValue(row.Act.Seq, out var hash)
                    || !hash.AsSpan().SequenceEqual(row.Act.EntryHash.Span))
                {
                    throw new InvalidOperationException("The hash of an act on the agreement is not the one the ledger of the package gives for its entry.");
                }
            }
        }

        var path = EvidencePackageContent.DataPath(AgreementsExportFile.FileName);
        var entry = zip.Open(path);
        await using (entry.ConfigureAwait(false))
        {
            using var hashed = new ExportFileStream(entry.Content);
            var rows = await CsvExportWriter.WriteAsync(
                hashed,
                AgreementsExportFile.Separator,
                AgreementsExportFile.Headers,
                AgreementsExportFile.Guarded,
                agreed.SelectMany(worker => AgreementsExportFile.Rows(plan, worker.Worker, worker.Rows)),
                cancellationToken).ConfigureAwait(false);
            await hashed.FlushAsync(cancellationToken).ConfigureAwait(false);
            var file = new ManifestFileV1(path, hashed.Sha256(), hashed.Length, rows);
            await entry.CommitAsync(cancellationToken).ConfigureAwait(false);
            return file;
        }
    }

    // datos/correcciones.csv, hashed on the way to the ZIP; written even without a correction (its header).
    private static async Task<ManifestFileV1> WriteCorrectionsAsync(
        PackageZipWriter zip, IReadOnlyList<CorrectionRow> found, Dictionary<EmployeeId, Dictionary<long, byte[]>> hashes, CancellationToken cancellationToken)
    {
        var path = EvidencePackageContent.DataPath(CorrectionsExportFile.FileName);
        var entry = zip.Open(path);
        await using (entry.ConfigureAwait(false))
        {
            using var hashed = new ExportFileStream(entry.Content);
            var rows = await CsvExportWriter.WriteAsync(
                hashed,
                CorrectionsExportFile.Separator,
                CorrectionsExportFile.Headers,
                CorrectionsExportFile.Guarded,
                CorrectionRows(found, hashes).ToAsyncEnumerable(),
                cancellationToken).ConfigureAwait(false);
            await hashed.FlushAsync(cancellationToken).ConfigureAwait(false);
            var file = new ManifestFileV1(path, hashed.Sha256(), hashed.Length, rows);
            await entry.CommitAsync(cancellationToken).ConfigureAwait(false);
            return file;
        }
    }

    private static IEnumerable<IReadOnlyList<string>> CorrectionRows(
        IReadOnlyList<CorrectionRow> found, Dictionary<EmployeeId, Dictionary<long, byte[]>> hashes)
    {
        foreach (var (section, worker, correction, zone) in found)
        {
            var chain = hashes.GetValueOrDefault(correction.Employee);
            byte[] EntryHash(long seq) => chain is not null && chain.TryGetValue(seq, out var hash)
                ? hash
                : throw new InvalidOperationException("A row of the corrections references an entry whose hash the ledger of the package did not give.");

            foreach (var row in CorrectionsExportFile.Rows(section, worker, correction, zone, EntryHash))
            {
                yield return row;
            }
        }
    }

    // ledger/{employeeId}.jsonl: the lines as Integrity gives them, each one as PackageV1.LedgerLines writes it, hashed on the way to the ZIP. For a chain
    // whose entries a correction or an agreement references, the entryHash of each line is recomputed as jornada-verify does (from the genesis, or from the
    // leaf of the base day of its segment) and kept for the referenced ones; a segment that ends at the cut ends at its hash.
    private async Task<ManifestFileV1> WriteLedgerAsync(
        PackageZipWriter zip,
        TenantId tenant,
        ChainEvidence chain,
        SortedSet<long>? referenced,
        Dictionary<(EmployeeId Employee, long Seq), byte[]> leaves,
        Dictionary<long, byte[]>? captured,
        CancellationToken cancellationToken)
    {
        const string Lines = "The ledger of a chain does not have one line per entry of its segments.";
        var path = PackageV1.LedgerPath(chain.Employee.Value);
        var entry = zip.Open(path);
        await using (entry.ConfigureAwait(false))
        {
            using var hashed = new ExportFileStream(entry.Content);
            long lines = 0;
            var index = -1;
            long seq = 0;
            var previous = Array.Empty<byte>();
            await foreach (var line in evidence.ReadLedgerAsync(chain, cancellationToken).ConfigureAwait(false))
            {
                await hashed.WriteAsync(PackageV1.LedgerLines([line]), cancellationToken).ConfigureAwait(false);
                lines++;
                if (captured is null)
                {
                    continue;
                }

                if (index < 0 || seq == chain.Segments[index].ToSeq)
                {
                    index++;
                    seq = index < chain.Segments.Count ? chain.Segments[index].FromSeq : throw new InvalidOperationException(Lines);
                    previous = seq == 1
                        ? LedgerV1.Genesis(tenant.Value, chain.Employee.Value)
                        : leaves.TryGetValue((chain.Employee, seq - 1), out var leaf)
                            ? leaf
                            : throw new InvalidOperationException(
                                "The package has no proof of the base day of a segment whose entries a correction or an agreement references.");
                }
                else
                {
                    seq++;
                }

                previous = LedgerV1.EntryHash(previous, line.Span);
                if (referenced!.Contains(seq))
                {
                    captured[seq] = previous;
                }
            }

            if (lines != chain.Segments.Sum(static segment => segment.ToSeq - segment.FromSeq + 1))
            {
                throw new InvalidOperationException(Lines);
            }

            if (captured is not null && chain.Segments[^1].ToSeq == chain.Cut.LastSeq && !previous.AsSpan().SequenceEqual(chain.Cut.LastEntryHash.Span))
            {
                throw new InvalidOperationException("The chain of a worker recomputed from the lines of the package does not end at the hash of its cut.");
            }

            var file = new ManifestFileV1(path, hashed.Sha256(), hashed.Length, lines);
            await entry.CommitAsync(cancellationToken).ConfigureAwait(false);
            return file;
        }
    }

    // A correction of datos/correcciones.csv: its section, its worker and its reference zone.
    private sealed record CorrectionRow(string Section, AuthorityExportGenerator.ExportWorker Worker, CorrectionForExport Correction, DateTimeZone Zone);

    /// <summary>What the package read in its snapshot, with the ZIP that holds it so far.</summary>
    /// <param name="Zip">The ZIP, without its manifest yet.</param>
    /// <param name="TakenAt">The instant of the cut.</param>
    /// <param name="Generated">The files of <c>datos/</c>, the cut, the employer and the rule sets.</param>
    /// <param name="Chains">The evidence of each chain of the cut, by worker.</param>
    /// <param name="Anchors">The anchors of the package, or null.</param>
    /// <param name="Files">Each file written, but the manifest and its signature.</param>
    internal sealed record PackageRead(
        PackageZipWriter Zip,
        Instant TakenAt,
        GeneratedAuthorityExport Generated,
        IReadOnlyList<ChainEvidence> Chains,
        EvidenceAnchors? Anchors,
        IReadOnlyList<ManifestFileV1> Files);
}
