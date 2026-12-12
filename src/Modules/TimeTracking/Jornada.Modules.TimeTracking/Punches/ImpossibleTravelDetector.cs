using Jornada.Application;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The detector of impossible travel (RN-147, RF-VER-012 CA2, TST-065; 05 §7.1 step 9; BLK-F1-018 part 18d): when a punch with a reading of location is
/// recorded, it compares the reading with those of the punches just before and just after it in time of the same worker. When a pair goes faster than
/// <c>Verification.impossible_travel_kmh</c> (<see cref="ImpossibleTravel"/>), the second punch of the pair gets <c>ImpossibleTravel</c> with
/// <see cref="AddRiskSignalCommand"/>, which may send it to review (RN-144). It runs after the punch because punches may arrive late (05 §7.1: an offline
/// punch can fall before one already recorded, and then the one already recorded is the second).
/// </summary>
/// <remarks>
/// <para>
/// The readings are those the punch path kept (06 ENT-PunchLocation): decrypted here, in the worker, and never logged, stored elsewhere or sent. A punch
/// without a reading (the rule asked for none, or the retention deleted it), one whose reading the device marked as simulated (it already carries
/// <c>MockLocationDetected</c>, High), or one invalidated by a correction is not compared.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> always <c>Medium</c>, "sin viaje registrado" (RN-147): the trips (<c>BusinessTrip</c>) arrive with their block, and with them the
/// <c>Info</c> of a worker on a trip and the revalidation of RN-145. <c>SUPUESTO:</c> the threshold is the policy of the worker at the time of the second
/// punch, or that of the tenant when the worker has no relation in force then.
/// </para>
/// </remarks>
internal sealed partial class ImpossibleTravelDetector(
    TimeTrackingDbContext context,
    IFieldEncryptor encryptor,
    IOrganizationQueries organization,
    IDispatcher dispatcher,
    ILogger<ImpossibleTravelDetector> logger)
    : IIntegrationEventConsumer<PunchRecordedV1>
{
    private static readonly RiskSignal Signal = new(RiskSignalCode.ImpossibleTravel, Severity.Medium);

    public async Task HandleAsync(PunchRecordedV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);
        var punch = await PunchAsync(integrationEvent.PunchId, cancellationToken).ConfigureAwait(false);
        if (punch is null || await PointAsync(punch, cancellationToken).ConfigureAwait(false) is not { } point)
        {
            return;
        }

        var previous = await NeighbourAsync(punch, before: true, cancellationToken).ConfigureAwait(false);
        var next = await NeighbourAsync(punch, before: false, cancellationToken).ConfigureAwait(false);
        if (previous is not null && await PointAsync(previous, cancellationToken).ConfigureAwait(false) is { } earlier)
        {
            await CompareAsync(punch.EmployeeId, earlier, point, punch.Id, cancellationToken).ConfigureAwait(false);
        }

        if (next is not null && await PointAsync(next, cancellationToken).ConfigureAwait(false) is { } later)
        {
            await CompareAsync(punch.EmployeeId, point, later, next.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task CompareAsync(EmployeeId employee, TravelPoint earlier, TravelPoint later, Guid second, CancellationToken cancellationToken)
    {
        var policies = (await organization.GetPunchContextAsync(employee, later.At, cancellationToken).ConfigureAwait(false))?.Policies
            ?? await organization.GetTenantPunchPoliciesAsync(later.At, cancellationToken).ConfigureAwait(false);
        if (!ImpossibleTravel.Exceeds(earlier, later, policies.ImpossibleTravelKmh))
        {
            return;
        }

        var result = await dispatcher.Send(new AddRiskSignalCommand(second, Signal, SignalDetector.ImpossibleTravel), cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            // A busy worker: the delivery rolls back and is retried.
            throw new InvalidOperationException($"The signal was not added ({result.Error!.Code}); the delivery is retried.");
        }
    }

    // The canonical punch with a reading that may be compared: not simulated and not suppressed, of a punch that was not invalidated.
    private async Task<Located?> PunchAsync(Guid id, CancellationToken cancellationToken) =>
        await Comparable()
            .Where(row => row.Id == id)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

    // The comparable punch of the same worker just before (at the same time or earlier) or just after in trusted time; among several at the same time, the
    // one with the highest id, so a retry picks the same. Two punches at the same instant are each the one before the other, so both may get the signal.
    private async Task<Located?> NeighbourAsync(Located punch, bool before, CancellationToken cancellationToken)
    {
        var others = Comparable().Where(row => row.EmployeeId == punch.EmployeeId && row.Id != punch.Id);
        var neighbour = before
            ? others.Where(row => row.At <= punch.At).OrderByDescending(static row => row.At).ThenByDescending(static row => row.Id)
            : others.Where(row => row.At > punch.At).OrderBy(static row => row.At).ThenBy(static row => row.Id);
        return await neighbour.FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    private IQueryable<Located> Comparable() =>
        from punch in context.Punches.AsNoTracking()
        join location in context.PunchLocations.AsNoTracking() on punch.Id equals location.PunchId
        join view in context.PunchViews.AsNoTracking() on punch.Id equals view.PunchId
        where punch.LedgerSeq != null
            && location.CoordinatesCipher != null
            && location.SuppressedAtUtc == null
            && !location.IsMocked
            && view.CurrentStatus != nameof(PunchStatus.Invalidated)
        select new Located
        {
            Id = punch.Id,
            EmployeeId = punch.EmployeeId,
            At = punch.TrustedOccurredAtUtc,
            Cipher = location.CoordinatesCipher!,
            Approximate = location.IsApproximate,
        };

    private async Task<TravelPoint?> PointAsync(Located punch, CancellationToken cancellationToken)
    {
        var message = await encryptor.DecryptAsync(PunchLocations.CoordinatesColumn, punch.Id, punch.Cipher, cancellationToken).ConfigureAwait(false);
        if (LocationReading.FromMessage(message, mocked: false, punch.Approximate) is not { } reading)
        {
            LogSkipped(logger, SkipReason.UnreadableReading);
            return null;
        }

        return new TravelPoint(
            (double)reading.Latitude,
            (double)reading.Longitude,
            reading.AccuracyM,
            Instant.FromDateTimeUtc(DateTime.SpecifyKind(punch.At, DateTimeKind.Utc)));
    }

    [LoggerMessage(EventId = 1802, Level = LogLevel.Warning, Message = "A reading of location was not compared for impossible travel: {Reason}.")]
    private static partial void LogSkipped(ILogger logger, SkipReason reason);

    /// <summary>Why a reading was not compared; an enumeration, so the log can never carry anything else (SEC-047).</summary>
    internal enum SkipReason
    {
        /// <summary>The decrypted text is not a reading of the punch path.</summary>
        UnreadableReading,
    }

    /// <summary>A canonical punch with its reading still encrypted; members set by name, so the queries can go on filtering and ordering by them.</summary>
    private sealed class Located
    {
        public required Guid Id { get; init; }

        public required EmployeeId EmployeeId { get; init; }

        public required DateTime At { get; init; }

        public required byte[] Cipher { get; init; }

        public required bool Approximate { get; init; }
    }
}
