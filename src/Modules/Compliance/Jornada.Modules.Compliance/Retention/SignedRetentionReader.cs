using System.Data;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using NodaTime;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// <see cref="IRetentionReads"/> through the signed procedures of <c>retention</c> (06 §8, access of the pipeline, <c>PA-021-19</c>; resolution of the owner
/// of 22-dic-2026 for the placements; ADR-IMP-015; BLK-F1-033 part 33g-1b): what the retention host registers, and only it, because
/// <c>jornada_retention_role</c> may execute them and reads none of these tables directly. Each call goes on the connection and in the transaction of the
/// command (<see cref="RetentionProcedureReader"/>), and the procedure checks the tenant of the session against that of the operation. It reads the
/// columns the procedures return and nothing else.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the placements carry only what <c>IsHeld()</c> reads (the labour relations and the adscriptions, <c>LegalHolds.Covers</c>); the zone and
/// the department of an adscription, the teams, the groups and the managers are not read (the resolution of 22-dic-2026: the adscriptions strictly
/// needed), so <see cref="AdscriptionPeriod.TimeZone"/> is empty and the other lists are empty. These placements are only for <c>IsHeld()</c>.
/// </remarks>
internal sealed partial class SignedRetentionReader(UnitOfWorkConnection unitOfWork) : IRetentionReads, IRetentionWrites
{
    public async Task<RetentionRunRead?> FindRunAsync(TenantId tenant, Guid run, CancellationToken cancellationToken)
    {
        await using var command = RetentionProcedureReader.Command(unitOfWork, "retention.usp_GetRetentionRun", tenant);
        command.Parameters.Add("@RetentionRunId", SqlDbType.UniqueIdentifier).Value = run;
        var rows = await ReadAsync(command, static reader => new RetentionRunRead(reader.GetString(0), reader.GetString(1)), cancellationToken).ConfigureAwait(false);
        return Single(rows, "A run has one row (its key).");
    }

    public async Task<ArcoRequestRead?> FindArcoRequestAsync(TenantId tenant, Guid request, CancellationToken cancellationToken)
    {
        await using var command = RetentionProcedureReader.Command(unitOfWork, "retention.usp_GetArcoResolution", tenant);
        command.Parameters.Add("@ArcoRequestId", SqlDbType.UniqueIdentifier).Value = request;
        var rows = await ReadAsync(
            command,
            static reader => new ArcoRequestRead(
                reader.GetString(0),
                reader.IsDBNull(1) ? null : EmployeeId.From(reader.GetGuid(1)),
                reader.IsDBNull(2) ? null : (byte[])reader.GetValue(2),
                reader.IsDBNull(3) ? null : reader.GetString(3)),
            cancellationToken).ConfigureAwait(false);
        return Single(rows, "An ARCO request has one authorized resolution (its key).");
    }

    public async Task<ArcoExecutionRead?> FindExecutionAsync(TenantId tenant, Guid request, string measure, string category, CancellationToken cancellationToken)
    {
        await using var command = RetentionProcedureReader.Command(unitOfWork, "retention.usp_FindArcoCommandRun", tenant);
        command.Parameters.Add("@ArcoRequestId", SqlDbType.UniqueIdentifier).Value = request;
        command.Parameters.Add("@Measure", SqlDbType.VarChar, 32).Value = measure;
        command.Parameters.Add("@DataCategory", SqlDbType.VarChar, 32).Value = category;
        var rows = await ReadAsync(
            command, static reader => new ArcoExecutionRead(reader.GetInt32(0), reader.GetInt32(1), (byte[])reader.GetValue(2)), cancellationToken).ConfigureAwait(false);
        return Single(rows, "A measure is executed once for a category (the pipeline never records it twice).");
    }

    public async Task<IReadOnlyList<LegalHoldRow>> ActiveHoldsAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        await using var command = RetentionProcedureReader.Command(unitOfWork, "retention.usp_ListLegalHolds", tenant);
        var rows = await ReadAsync(
            command,
            static reader => new LegalHoldCategoryRow(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetGuid(2),
                reader.IsDBNull(3) ? null : DateOnly.FromDateTime(reader.GetDateTime(3)),
                reader.IsDBNull(4) ? null : DateOnly.FromDateTime(reader.GetDateTime(4)),
                reader.GetString(5),
                UserId.From(reader.GetGuid(6)),
                DateTime.SpecifyKind(reader.GetDateTime(7), DateTimeKind.Utc),
                reader.IsDBNull(8) ? null : reader.GetString(8)),
            cancellationToken).ConfigureAwait(false);
        return LegalHoldCategoryRow.Group(rows);
    }

    public async Task<EmployeePlacements?> FindPlacementsAsync(TenantId tenant, EmployeeId employee, CancellationToken cancellationToken)
    {
        await using var command = RetentionProcedureReader.Command(unitOfWork, "retention.usp_GetHoldPlacements", tenant);
        command.Parameters.Add("@EmployeeId", SqlDbType.UniqueIdentifier).Value = employee.Value;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var exists = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        var employments = new List<EmploymentPeriod>();
        var adscriptions = new List<AdscriptionPeriod>();
        if (!await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("retention.usp_GetHoldPlacements returns the worker, their labour relations and their adscriptions.");
        }

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            employments.Add(new EmploymentPeriod(reader.GetGuid(0), reader.GetGuid(1), Date(reader, 2)!.Value, Date(reader, 3)));
        }

        if (!await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("retention.usp_GetHoldPlacements returns the worker, their labour relations and their adscriptions.");
        }

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            adscriptions.Add(new AdscriptionPeriod(reader.GetGuid(0), TimeZone: string.Empty, Date(reader, 1)!.Value, Date(reader, 2)));
        }

        return exists ? new EmployeePlacements(employee, employments, adscriptions, [], [], []) : null;
    }

    private static LocalDate? Date(SqlDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : LocalDate.FromDateTime(reader.GetDateTime(column));

    private static T? Single<T>(List<T> rows, string why)
        where T : class =>
        rows switch
        {
            [] => null,
            [var row] => row,
            _ => throw new InvalidOperationException(why),
        };

    private static async Task<List<T>> ReadAsync<T>(SqlCommand command, Func<SqlDataReader, T> read, CancellationToken cancellationToken)
    {
        var rows = new List<T>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(read(reader));
        }

        return rows;
    }
}
