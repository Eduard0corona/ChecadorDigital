using System.Globalization;
using System.Text.Json.Nodes;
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

        var (summary, fact) = await PunchViews.ReadOneAsync(row, organization, municipalities, ledger, cancellationToken).ConfigureAwait(false);
        var reviewer = await query.ReviewScope.IncludesAsync(row.Punch.EmployeeId, scopeFilter, cancellationToken).ConfigureAwait(false);
        var (punch, view) = row;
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
                .. PunchSignals.Of(fact.Body, punch.CapturedOffline)
                    .Select(signal => new SignalView(reviewer ? signal.Code.ToString() : null, ReviewCategory.Of(signal.Code).ToString(), signal.Severity.ToString())),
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

    private static Instant Utc(DateTime value) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No hay un marcaje con ese id a tu alcance.");
}

/// <summary>
/// The signals of a punch, read from its entry <c>PunchRecorded</c> (06 §5.3, <c>signals</c>: their codes in the order of the catalogue), with the severity
/// the online pipeline gave each one (RN-143). <c>SUPUESTO:</c> until <c>time.RiskSignal</c> stores each signal with its severity (06 ENT-RiskSignal,
/// BLK-F1-018; Q10), the entry is where they are, and their severity is the default of the catalogue (06 §3.6.1), which is the one the pipeline uses.
/// </summary>
internal static class PunchSignals
{
    /// <summary>The signals the body of a <c>PunchRecorded</c> names, in its order.</summary>
    /// <param name="body">The body of the entry.</param>
    /// <param name="offline">Whether the punch was captured offline: the severity of <c>ClockSkewExceeded</c> depends on it.</param>
    /// <exception cref="InvalidOperationException">The body does not name its signals as the pipeline writes them.</exception>
    public static IReadOnlyList<RiskSignal> Of(JsonObject body, bool offline)
    {
        ArgumentNullException.ThrowIfNull(body);
        var codes = body["signals"] as JsonArray ?? throw new InvalidOperationException("The body of a PunchRecorded names its signals (06 §5.3).");
        return [.. codes.Select(node => Signal(CodeOf(node), offline))];
    }

    /// <summary>
    /// The signal of a code as the online pipeline records it. <c>ForeignSite</c> and <c>PunchDuringAbsence</c> have one severity for each case, which
    /// the entry does not say: the geofence (BLK-F1-010) and the absences (<c>Attendance</c>, an asynchronous <c>PunchSignalAdded</c>) record them, and
    /// with them <c>time.RiskSignal</c>. The read fails instead of guessing their severity.
    /// </summary>
    public static RiskSignal Signal(RiskSignalCode code, bool offline) => code switch
    {
        RiskSignalCode.ClockSkewExceeded => RiskSignals.ClockSkewExceeded(offline),
        RiskSignalCode.ForeignSite or RiskSignalCode.PunchDuringAbsence => throw new InvalidOperationException(
            $"The online pipeline does not record {code}: its severity depends on its case and comes with time.RiskSignal (BLK-F1-018)."),
        _ => RiskSignals.Of(code),
    };

    private static RiskSignalCode CodeOf(JsonNode? node) =>
        node?.GetValueKind() == System.Text.Json.JsonValueKind.String
        && Enum.TryParse<RiskSignalCode>(node.GetValue<string>(), ignoreCase: false, out var code)
        && Enum.IsDefined(code)
        && code.ToString() == node.GetValue<string>()
            ? code
            : throw new InvalidOperationException("A signal of a PunchRecorded is a code of the catalogue of 06 §3.6.1.");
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
