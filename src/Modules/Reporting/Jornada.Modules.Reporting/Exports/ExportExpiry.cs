using Jornada.Application;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// Expires a completed export whose files expired (BLK-F1-029 part 29i-3): <c>Completed</c> to <c>Expired</c> (<see cref="ExportJobs"/>). The cleanup
/// deletes its files from the container first (<see cref="ExpiredExportsJob"/>); its rows in <c>rep.ExportFile</c> stay, with the name and the SHA-256
/// of each file, as the record of what it delivered, and those of <c>rep.ExportEmployee</c> (the workers of the file of a report, part 32i-1) go.
/// </summary>
/// <param name="ExportId">The export.</param>
internal sealed record ExpireExportCommand(Guid ExportId) : ICommand<Guid>;

/// <summary>
/// Handles <see cref="ExpireExportCommand"/>: only an export that is <c>Completed</c> and whose <c>ExpiresAtUtc</c> already passed expires; anything else
/// is a 409, so a cleanup that runs twice or a clock behind the one of the generation changes nothing.
/// </summary>
internal sealed class ExpireExportHandler(ReportingDbContext context, IClock clock) : ICommandHandler<ExpireExportCommand, Guid>
{
    public async Task<Result<Guid>> Handle(ExpireExportCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var job = await context.ExportJobs.SingleOrDefaultAsync(job => job.Id == command.ExportId, cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        if (job is null
            || !Enum.TryParse<ExportJobStatus>(job.Status, out var from)
            || ExportJobs.Next(from, ExportJobAction.Expire) is not { } to
            || ExportJobs.FilesAvailable(from, ExportReads.Moment(job.ExpiresAtUtc), now))
        {
            return NotDue();
        }

        job.Status = to.ToString();
        job.UpdatedAtUtc = ExportGenerations.Utc(now);
        job.UpdatedByUserId = null;
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another cleanup expired it after the read.
            return NotDue();
        }

        // The workers of the file of a report go with the file (BLK-F1-032 part 32i-1): nothing is left to download, so nothing to check them against.
        await context.ExportEmployees.Where(employee => employee.ExportJobId == job.Id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return job.Id;
    }

    private static Error NotDue() => Error.Conflict(ExportErrors.InvalidStateTransition, "La exportación no está completa con sus archivos vencidos.");
}
