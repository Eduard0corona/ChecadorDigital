using Jornada.Application;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// Takes the command <c>AddRiskSignalV1</c> of another module (07 §5.2, 05 §7.1 step 9, ADR-020; BLK-F1-018 part 18b) and adds the signal with
/// <see cref="AddRiskSignalCommand"/>, whose effect commits with the delivery. Attendance is the only sender (07: <c>PunchDuringAbsence</c>; and
/// <c>OutOfSequence</c> from the recalculation, part 18e), so the detector of the entry is <see cref="SignalDetector.Attendance"/>.
/// </summary>
/// <remarks>
/// A command that could never be kept is logged and dropped instead of retried forever (<see cref="IIntegrationEventConsumer{TEvent}"/>: the consumer checks
/// first whatever would make its command refuse): a signal or a severity outside the catalogue, one that Attendance may not add
/// (<see cref="SignalEscalation.AcceptsFromAttendance"/>), or a punch that is not canonical in the tenant of the message. The logs carry only the reason, never the punch or the worker. A busy worker
/// (<see cref="RecordPunchHandler.PunchBusy"/>) fails the delivery, which is retried.
/// </remarks>
internal sealed partial class AddRiskSignalConsumer(TimeTrackingDbContext context, IDispatcher dispatcher, ILogger<AddRiskSignalConsumer> logger)
    : IIntegrationEventConsumer<AddRiskSignalV1>
{
    public async Task HandleAsync(AddRiskSignalV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);
        if (PunchCodes.SignalOf(integrationEvent.SignalCode) is not { } code || PunchCodes.SeverityOf(integrationEvent.Severity) is not { } severity)
        {
            LogDropped(logger, DropReason.OutsideTheCatalogue);
            return;
        }

        var signal = new RiskSignal(code, severity);
        if (!SignalEscalation.AcceptsFromAttendance(signal))
        {
            LogDropped(logger, DropReason.NotOfADetectorAfterThePunch);
            return;
        }

        if (!await context.Punches.AnyAsync(row => row.Id == integrationEvent.PunchId && row.LedgerSeq != null, cancellationToken).ConfigureAwait(false))
        {
            LogDropped(logger, DropReason.NoCanonicalPunch);
            return;
        }

        var result = await dispatcher.Send(new AddRiskSignalCommand(integrationEvent.PunchId, signal, SignalDetector.Attendance), cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            // A busy worker: the delivery rolls back and is retried.
            throw new InvalidOperationException($"The signal was not added ({result.Error!.Code}); the delivery is retried.");
        }
    }

    [LoggerMessage(EventId = 1801, Level = LogLevel.Warning, Message = "An AddRiskSignalV1 was dropped: {Reason}.")]
    private static partial void LogDropped(ILogger logger, DropReason reason);

    /// <summary>Why a command was dropped; an enumeration, so the log can never carry anything else (SEC-047).</summary>
    internal enum DropReason
    {
        /// <summary>A signal or a severity of a newer sender, outside the catalogue.</summary>
        OutsideTheCatalogue,

        /// <summary>A signal that 06 §3.6.1 gives to the punch path, or a severity outside its catalogue.</summary>
        NotOfADetectorAfterThePunch,

        /// <summary>No canonical punch with that id in the tenant of the message.</summary>
        NoCanonicalPunch,
    }
}
