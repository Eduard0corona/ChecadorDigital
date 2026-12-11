using System.Security.Cryptography;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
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
/// <param name="RowCount">The rows of the files of <c>datos/</c> (06 ENT-ExportJob <c>RowCount</c>).</param>
/// <param name="ManifestSha256">The SHA-256 of <c>manifest.json</c> (06 ENT-ExportJob <c>ManifestSha256</c>).</param>
/// <param name="ManifestKid">The key that signed it (06 ENT-ExportJob <c>ManifestKid</c>).</param>
/// <param name="VerificationCode">The code of verification the manifest declares.</param>
/// <param name="Sha256">The SHA-256 of the ZIP (06 ENT-ExportFile <c>Sha256</c>).</param>
/// <param name="SizeBytes">The size of the ZIP (06 ENT-ExportFile <c>SizeBytes</c>).</param>
/// <param name="Entries">The files of the ZIP, <c>manifest.json</c> and <c>manifest.jws</c> included.</param>
internal sealed record WrittenEvidencePackage(
    Instant TakenAt,
    IReadOnlyDictionary<EmployeeId, ChainCut> Cut,
    int RowCount,
    byte[] ManifestSha256,
    string ManifestKid,
    string VerificationCode,
    byte[] Sha256,
    long SizeBytes,
    int Entries);

/// <summary>
/// Writes the evidence package of an authority export (05 §5.7, 04 REP-028, RF-AUT-002, RF-AUT-003; BLK-F1-030 part 30d-1) as one ZIP to a stream that
/// may not seek: the notes, the template, the files of the template, the chain of each worker, the proofs, the anchors, the manifest and its signature.
/// </summary>
/// <remarks>
/// <para>
/// Every read happens inside one <c>SNAPSHOT</c> read (<see cref="ISnapshotReader"/>, 05 §11.4): the files of <c>datos/</c>
/// (<see cref="AuthorityExportGenerator"/>, which also reads the cut), and the evidence of Integrity, in the order of its contract
/// (<see cref="IIntegrityEvidence"/>): <see cref="IIntegrityEvidence.GetChainsAsync"/> for each page of <see cref="IIntegrityEvidence.MaxChains"/> chains of
/// the cut, by the canonical text of the worker id; <see cref="IIntegrityEvidence.ReadLedgerAsync"/> for each chain with segments;
/// <see cref="IIntegrityEvidence.ReadProofsAsync"/> and <see cref="IIntegrityEvidence.GetAnchorsAsync"/> with every chain. The days of the evidence are
/// the period with one UTC day of margin on each side. The manifest is signed after the read.
/// </para>
/// <para>
/// The entries go in this order: <c>LEEME.txt</c>; <c>plantilla/{id}.json</c>; <c>datos/</c> in the order of the template; <c>ledger/</c>, <c>pruebas/</c>
/// (by day, then by worker) and <c>anclajes/</c> (by day) in the order Integrity gives them; <c>manifest.json</c>; <c>manifest.jws</c>. Every entry has
/// the instant of the cut (UTC, as MS-DOS date and time): one reading of the clock gives the <c>cutoff.takenAt</c>, the <c>generatedAt</c> and the
/// date of the entries. So the same facts, cut, request and instant give the same bytes of every entry and of the ZIP (TST-080), but for
/// <c>manifest.jws</c>: ECDSA signs with a random nonce, so two signatures of the same manifest differ (both verify).
/// </para>
/// <para>
/// A failure (an <see cref="EvidenceIntegrityException"/>, a source, the signer, a cancellation) propagates as it is, and the package stays without its
/// end record: what was written is not a ZIP that a reader opens (<see cref="PackageZipWriter"/>). Nothing personal is logged.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (30d-1): the rows of the package reference no entry outside the days of the period (<see cref="ChainEvidenceRequest.ReferencedSeqs"/>
/// empty) until the corrections and the agreements arrive (30e, 30f). A worker of the cut without entries in those days is in <c>cutoff.chains</c> but
/// not in <c>ledger</c> (a chain of the ledger has at least one segment) and has no <c>ledger/</c> file.
/// </para>
/// </remarks>
/// <param name="generator">The files of <c>datos/</c> and the cut.</param>
/// <param name="evidence">The chains, proofs and anchors.</param>
/// <param name="snapshot">The read of one point in time.</param>
/// <param name="signer">The signature of the manifest.</param>
/// <param name="tenantContext">The tenant of the scope.</param>
/// <param name="clock">The instant of the cut.</param>
internal sealed class EvidencePackageWriter(
    AuthorityExportGenerator generator,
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
    /// <exception cref="InvalidOperationException">There is no tenant scope.</exception>
    /// <exception cref="ExportGenerationException">The export cannot be generated (the generator says why).</exception>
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

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The package of an export needs a tenant scope and there is none (05 §4.3).");
        var read = await snapshot.ReadAsync(token => ReadAsync(request, output, token), cancellationToken).ConfigureAwait(false);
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
                read.Generated.RowCount,
                SHA256.HashData(manifest),
                signature.Kid,
                request.VerificationCode,
                zip.Sha256,
                zip.SizeBytes,
                zip.Entries);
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
    private async Task<PackageRead> ReadAsync(EvidencePackageRequest request, Stream output, CancellationToken cancellationToken)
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
                new ManifestFileV1(EvidencePackageContent.DataPath(file.FileName), file.Sha256, file.SizeBytes, file.RowCount)));

            // The evidence of Integrity, in the order of its contract, over the period with one UTC day of margin on each side.
            var days = new EvidenceDays(plan.Dates.Start.PlusDays(-1), plan.Dates.End.PlusDays(1));
            List<ChainEvidence> chains = [];
            foreach (var page in generated.Cut.OrderBy(static pair => pair.Key.Value, Comparer<Guid>.Create(AnchorV1.CompareIds)).Chunk(IIntegrityEvidence.MaxChains))
            {
                chains.AddRange(await evidence.GetChainsAsync(
                    days, [.. page.Select(static pair => new ChainEvidenceRequest(pair.Key, pair.Value, []))], cancellationToken).ConfigureAwait(false));
            }

            foreach (var chain in chains.Where(static chain => chain.Segments.Count > 0))
            {
                files.Add(await WriteLedgerAsync(zip, chain, cancellationToken).ConfigureAwait(false));
            }

            await foreach (var proof in evidence.ReadProofsAsync(chains, cancellationToken).ConfigureAwait(false))
            {
                await AddAsync(PackageV1.ProofPath(proof.Date.ToDateOnly(), proof.Employee.Value), proof.CanonicalBytes, null).ConfigureAwait(false);
            }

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

    // ledger/{employeeId}.jsonl: the lines as Integrity gives them, each one as PackageV1.LedgerLines writes it, hashed on the way to the ZIP.
    private async Task<ManifestFileV1> WriteLedgerAsync(PackageZipWriter zip, ChainEvidence chain, CancellationToken cancellationToken)
    {
        var path = PackageV1.LedgerPath(chain.Employee.Value);
        var entry = zip.Open(path);
        await using (entry.ConfigureAwait(false))
        {
            using var hashed = new ExportFileStream(entry.Content);
            long lines = 0;
            await foreach (var line in evidence.ReadLedgerAsync(chain, cancellationToken).ConfigureAwait(false))
            {
                await hashed.WriteAsync(PackageV1.LedgerLines([line]), cancellationToken).ConfigureAwait(false);
                lines++;
            }

            if (lines != chain.Segments.Sum(static segment => segment.ToSeq - segment.FromSeq + 1))
            {
                throw new InvalidOperationException("The ledger of a chain does not have one line per entry of its segments.");
            }

            var file = new ManifestFileV1(path, hashed.Sha256(), hashed.Length, lines);
            await entry.CommitAsync(cancellationToken).ConfigureAwait(false);
            return file;
        }
    }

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
