using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The body of <c>POST /punch-reviews/validate-batch</c> (07 API-PunchReviews, RN-206): the punches "en revisión" to validate, each once, and one optional
/// comment for all of them.
/// </summary>
/// <param name="PunchIds">The punches, 1 to <see cref="ValidatePunchBatchHandler.MaxItems"/>, without repetitions.</param>
/// <param name="Comment">What the reviewer saw; null for none. Each validated punch keeps its own note with this text.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PunchValidationBatchRequest(IReadOnlyList<Guid>? PunchIds, string? Comment);

/// <summary>The answer of the validation in batch: one result per punch, in the order of the request (07 §4.4, "resultado por elemento").</summary>
/// <param name="Results">The results.</param>
internal sealed record PunchValidationBatchResult(IReadOnlyList<PunchValidationOutcome> Results);

/// <summary>What happened to one punch of a validation in batch.</summary>
/// <param name="PunchId">The punch, as the request named it.</param>
/// <param name="Outcome">
/// <c>Validated</c>; or why not, with the code the single validation answers: <c>ConflictOfInterest</c> (a punch of the reviewer, RN-170),
/// <c>InvalidStateTransition</c> (not "en revisión", RN-180) or <c>PunchBusy</c> (another change of its worker was being recorded: send it again).
/// </param>
/// <param name="Decision">The change of status of a validated punch; null otherwise.</param>
internal sealed record PunchValidationOutcome(Guid PunchId, string Outcome, PunchReviewDecision? Decision);

/// <summary>
/// A person who reviews punches validates several "en revisión" at once (RN-206: "permitidas en … validación de marcajes en revisión"). Each one is the
/// validation of <see cref="ReviewPunchCommand"/>, with the same checks and the same writes; one that cannot be validated does not stop the others.
/// </summary>
/// <param name="Person">The authenticated person who reviews.</param>
/// <param name="Scope">Their scope for <c>PunchReview.Resolve</c>.</param>
/// <param name="PunchIds">The punches, in the order of the request.</param>
/// <param name="Comment">The comment for every validated punch, or null.</param>
internal sealed record ValidatePunchBatchCommand(UserId Person, EmployeeScope Scope, IReadOnlyList<Guid> PunchIds, string? Comment)
    : ICommand<PunchValidationBatchResult>;

/// <summary>The shape of the batch: 1 to 50 punches without repetitions, and the comment as a single validation takes it (never its text in the messages).</summary>
internal sealed class ValidatePunchBatchValidator : IValidator<ValidatePunchBatchCommand>
{
    public IReadOnlyList<Error> Validate(ValidatePunchBatchCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.PunchIds.Count is 0 or > ValidatePunchBatchHandler.MaxItems)
        {
            errors.Add(Error.InvalidField("punchIds", ErrorCodes.ValidationFailed, "Envía de 1 a 50 marcajes."));
        }
        else if (instance.PunchIds.Distinct().Count() != instance.PunchIds.Count)
        {
            errors.Add(Error.InvalidField("punchIds", ErrorCodes.ValidationFailed, "Un marcaje aparece más de una vez."));
        }

        errors.AddRange(new ReviewPunchValidator().Validate(
            new ReviewPunchCommand(instance.Person, instance.Scope, Guid.Empty, PunchStatusChangeReason.ReviewValidated, instance.Comment)));
        return errors;
    }
}

/// <summary>
/// Validates each punch of the batch with the handler of the single validation (<see cref="ReviewPunchHandler"/>), in the transaction of the batch: the
/// validated ones commit together, and one that fails a check writes nothing. First every punch must be a canonical punch of a worker in the scope of the
/// person: otherwise the whole batch is not found (07 §2.3, SEC-003) and nothing is validated. Then the punches are taken by their worker in one order (the
/// id of the worker, then the order of the request), so two batches take the locks of each worker (05 §5.5) in the same order and never wait for each other
/// in a cycle; the results go back in the order of the request.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> at most 50 punches per batch (the size of a batch of sync, 07 §4.2), each named once; the comment is optional, as in the single
/// validation, and each validated punch keeps its own note with its own salt and commitment (06 ENT-PunchNote). <c>SUPUESTO:</c> a punch that does not
/// exist or is out of reach answers 404 for the batch, as for one punch, instead of a result per element: a per-element "not found" would answer 200 to the
/// ids of another tenant. The other reasons (RN-170, RN-180, the lock) are per element.
/// </remarks>
internal sealed class ValidatePunchBatchHandler(
    TimeTrackingDbContext context, IEmployeeScopeFilter scopeFilter, ICommandHandler<ReviewPunchCommand, PunchReviewDecision> review)
    : ICommandHandler<ValidatePunchBatchCommand, PunchValidationBatchResult>
{
    /// <summary>The most punches a batch validates.</summary>
    public const int MaxItems = 50;

    /// <summary>The outcome of a validated punch.</summary>
    public const string Validated = "Validated";

    public async Task<Result<PunchValidationBatchResult>> Handle(ValidatePunchBatchCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        Guid[] ids = [.. command.PunchIds];
        var workers = await context.Punches.AsNoTracking()
            .Where(punch => ids.Contains(punch.Id) && punch.LedgerSeq != null)
            .Select(static punch => new { punch.Id, punch.EmployeeId })
            .ToDictionaryAsync(static punch => punch.Id, static punch => punch.EmployeeId, cancellationToken)
            .ConfigureAwait(false);
        if (workers.Count != ids.Length)
        {
            return NotFound();
        }

        foreach (var worker in workers.Values.Distinct())
        {
            if (!await command.Scope.IncludesAsync(worker, scopeFilter, cancellationToken).ConfigureAwait(false))
            {
                return NotFound();
            }
        }

        var results = new PunchValidationOutcome[ids.Length];
        var order = ids
            .Select(static (id, index) => (Id: id, Index: index))
            .OrderBy(item => workers[item.Id].Value)
            .ThenBy(static item => item.Index);
        foreach (var (id, index) in order)
        {
            var result = await review.Handle(
                new ReviewPunchCommand(command.Person, command.Scope, id, PunchStatusChangeReason.ReviewValidated, command.Comment), cancellationToken)
                .ConfigureAwait(false);
            results[index] = result.IsSuccess
                ? new PunchValidationOutcome(id, Validated, result.Value)
                : new PunchValidationOutcome(id, result.Error!.Code, Decision: null);
        }

        return new PunchValidationBatchResult(results);
    }

    // 07 §2.3: a punch outside the scope, of another tenant or that does not exist is the same answer, for the batch as for one punch.
    private static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "Uno o más marcajes no existen o no están a tu alcance.");
}
