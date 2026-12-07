using System.Globalization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Geography;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The detail of one punch (07 §4: <c>GET /punches/{punchId}</c>, <c>PunchDetail</c>). The scope of the caller for <c>Punch.View</c> bounds its worker
/// (07 §2.3: outside it, 404, as a punch of another tenant or one that does not exist); the code of each signal goes only to whoever may review the punches
/// of that worker (<c>PunchReview.View</c>), and anyone else sees its category (RN-143).
/// </summary>
/// <param name="Scope">The scope of the caller for <c>Punch.View</c>.</param>
/// <param name="ReviewScope">The scope of the caller for <c>PunchReview.View</c>: the workers whose signals they see by their code.</param>
/// <param name="PunchId">The punch.</param>
internal sealed record GetPunchQuery(EmployeeScope Scope, EmployeeScope ReviewScope, Guid PunchId) : IQuery<PunchDetail>;

/// <summary>
/// The receipt of one punch (07 §4: <c>GET /punches/{punchId}/receipt</c>, <c>PunchReceipt</c>, RF-MAR-012). The scope of the caller for
/// <c>Punch.ViewReceipt</c> bounds its worker: the matrix gives it to each person for their own punches (07 §2.3, "registrar": S); outside it, 404.
/// </summary>
/// <param name="Scope">The scope of the caller for <c>Punch.ViewReceipt</c>.</param>
/// <param name="PunchId">The punch.</param>
internal sealed record GetPunchReceiptQuery(EmployeeScope Scope, Guid PunchId) : IQuery<PunchReceipt>;

/// <summary>Reads a canonical punch with its view, then its work site and its entry of the chain.</summary>
internal sealed class GetPunchHandler(
    TimeTrackingDbContext context, IEmployeeScopeFilter scopeFilter, IOrganizationQueries organization, IMunicipalityLocator municipalities, IIntegrityLedger ledger)
    : IQueryHandler<GetPunchQuery, PunchDetail>, IQueryHandler<GetPunchReceiptQuery, PunchReceipt>
{
    public async Task<Result<PunchDetail>> Handle(GetPunchQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await FindAsync(query.Scope, query.PunchId, cancellationToken).ConfigureAwait(false) is not { } row)
        {
            return NotFound();
        }

        var (summary, _) = await PunchViews.ReadOneAsync(row, organization, municipalities, ledger, cancellationToken).ConfigureAwait(false);
        var reviewer = await query.ReviewScope.IncludesAsync(row.Punch.EmployeeId, scopeFilter, cancellationToken).ConfigureAwait(false);
        var (punch, view) = row;
        var signals = await SignalsAsync(punch.Id, cancellationToken).ConfigureAwait(false);
        return new PunchDetail(
            summary.PunchId,
            summary.ClientPunchId,
            summary.Folio,
            summary.Type,
            summary.BreakType,
            summary.OccurredAt,
            summary.OccurredAtSource,
            summary.TimeEvidenceStatus,
            summary.IsEstimated,
            summary.TimeBound,
            summary.TimeUncertaintyReason,
            summary.Local,
            summary.Status,
            summary.StatusReasonCategory,
            summary.Verification,
            summary.WorkSite,
            summary.Municipality,
            summary.Fingerprint,
            summary.EvidenceUpload,
            Channel: punch.Channel,
            ReceivedAt: PunchViews.InstantText.Format(Utc(punch.ReceivedAtUtc)),
            DeviceWallClock: punch.DeviceWallClock is { } clock ? RecordPunchValidator.FormatWallClock(clock) : null,
            Offline: punch.CapturedOffline,
            WorkdayDate: view.WorkdayDate?.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture),
            Effective: new PunchEffective(view.EffectivePunchType, PunchViews.InstantText.Format(Utc(view.EffectiveOccurredAtUtc))),
            IsCorrected: view.IsCorrected,
            IsDisputed: view.IsDisputed,
            OpenCorrectionId: view.OpenCorrectionId,
            Signals:
            [
                .. signals.Select(signal => new SignalView(reviewer ? signal.Code.ToString() : null, ReviewCategory.Of(signal.Code).ToString(), signal.Severity.ToString())),
            ]);
    }

    public async Task<Result<PunchReceipt>> Handle(GetPunchReceiptQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await FindAsync(query.Scope, query.PunchId, cancellationToken).ConfigureAwait(false) is not { } row)
        {
            return NotFound();
        }

        var (summary, _) = await PunchViews.ReadOneAsync(row, organization, municipalities, ledger, cancellationToken).ConfigureAwait(false);
        return new PunchReceipt(
            summary.Folio,
            summary.Type,
            summary.OccurredAt,
            summary.Local,
            summary.WorkSite,
            summary.Municipality,
            ReceiptMethod.Of(summary.Verification.Methods, row.Punch.Channel),
            summary.Status,
            summary.Fingerprint);
    }

    /// <summary>
    /// The canonical punch with its view when the scope reaches its worker; null otherwise, the same answer as for a punch of another tenant (RLS), one that
    /// does not exist or a provisional row of the walking skeleton, which has no view.
    /// </summary>
    private async Task<StoredPunch?> FindAsync(EmployeeScope scope, Guid punchId, CancellationToken cancellationToken)
    {
        var found = await context.PunchViews.AsNoTracking()
            .Where(view => view.PunchId == punchId)
            .Join(context.Punches.AsNoTracking(), static view => view.PunchId, static punch => punch.Id, static (view, punch) => new { view, punch })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (found is null)
        {
            return null;
        }

        // 07 §2.3 and §1.7: outside the scope the punch does not exist for the caller.
        return await scope.IncludesAsync(found.punch.EmployeeId, scopeFilter, cancellationToken).ConfigureAwait(false)
            ? new StoredPunch(found.punch, found.view)
            : null;
    }

    /// <summary>
    /// The signals of a punch from <c>time.RiskSignal</c> (06 ENT-RiskSignal, BLK-F1-018 part 18a), with the severity each one was given: those of the punch
    /// path first, in the order of the catalogue (the one of the entry <c>PunchRecorded</c>), then those added after it, in the order they were added.
    /// </summary>
    private async Task<IReadOnlyList<RiskSignal>> SignalsAsync(Guid punchId, CancellationToken cancellationToken)
    {
        var rows = await context.RiskSignals.AsNoTracking().Where(signal => signal.PunchId == punchId).ToListAsync(cancellationToken).ConfigureAwait(false);
        return
        [
            .. rows.Select(static row => (row.RecordedAtUtc, row.Id, Signal: RiskSignalVocabulary.SignalOf(row)))
                .OrderBy(static row => row.RecordedAtUtc)
                .ThenBy(static row => row.Signal.Code)
                .ThenBy(static row => row.Id)
                .Select(static row => row.Signal),
        ];
    }

    private static Instant Utc(DateTime value) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No hay un marcaje con ese id a tu alcance.");
}

/// <summary>
/// The method of a receipt (07 <c>PunchReceipt.method</c>: "Texto es-MX de los métodos usados", such as <c>Geofence + foto</c>). <c>SUPUESTO:</c> the name
/// of each method in Spanish of Mexico, joined by <c>+</c> in the order of the rule and starting with a capital; without methods, the channel.
/// </summary>
internal static class ReceiptMethod
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["Geofence"] = "geocerca",
        ["FreeLocation"] = "ubicación",
        ["RotatingQr"] = "QR del centro",
        ["WebIp"] = "red autorizada",
        ["SelfieEvidence"] = "foto",
        ["KioskIdentity"] = "kiosco",
        ["FaceVerification"] = "rostro",
    };

    private static readonly Dictionary<string, string> Channels = new(StringComparer.Ordinal)
    {
        ["App"] = "app",
        ["Kiosk"] = "kiosco",
        ["Web"] = "web",
        ["Correction"] = "corrección",
        ["SupervisorAssisted"] = "registro asistido",
    };

    /// <summary>The text of the methods of a punch, or of its channel when its rule asks for none.</summary>
    /// <exception cref="InvalidOperationException">A method or a channel that 07 does not name.</exception>
    public static string Of(IReadOnlyList<MethodResult> methods, string channel)
    {
        ArgumentNullException.ThrowIfNull(methods);
        var text = methods.Count == 0
            ? Name(Channels, channel)
            : string.Join(" + ", methods.Select(static method => Name(Names, method.Method)));
        return string.Concat(char.ToUpper(text[0], CultureInfo.GetCultureInfo("es-MX")).ToString(), text[1..]);
    }

    private static string Name(Dictionary<string, string> names, string key) =>
        names.TryGetValue(key, out var name) ? name : throw new InvalidOperationException("A method or a channel of a punch is one of 07.");
}
