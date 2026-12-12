using Jornada.Infrastructure.Encryption;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The reads of the counts and of the presence (BLK-F1-032 part 32b-2) send their ids as one parameter, whatever their number: SQL Server takes at most
/// 2,100 parameters per command, and a board of 2,000 workers (RNF-011) or the punches of a long range would pass it with one parameter per id. The SQL is
/// the one EF writes for SQL Server, with no database (nothing connects); that it returns the right rows under RLS is in tests/Jornada.IntegrationTests.
/// </summary>
public sealed class PunchTallyQueriesTests
{
    private const int ManyIds = 3_000;

    [Fact]
    public void The_ids_of_the_punches_to_count_go_as_one_json_parameter()
    {
        using var database = new TimeTrackingDesignTimeFactory().CreateDbContext([]);
        var queries = Queries(database);
        var employee = EmployeeId.From(Guid.NewGuid());

        var many = queries.CountedPunches(employee, [.. Enumerable.Range(0, ManyIds).Select(static _ => Guid.NewGuid())]).ToQueryString();
        var one = queries.CountedPunches(employee, [Guid.NewGuid()]).ToQueryString();

        many.ShouldContain("OPENJSON(@ids)");
        Declared(many).ShouldBe(Declared(one), "the parameters do not grow with the ids");
    }

    [Fact]
    public void The_workers_of_the_presence_go_as_one_json_parameter_in_both_reads()
    {
        using var database = new TimeTrackingDesignTimeFactory().CreateDbContext([]);
        var queries = Queries(database);
        var date = new LocalDate(2027, 1, 15);
        List<EmployeeId> many = [.. Enumerable.Range(0, ManyIds).Select(static _ => EmployeeId.From(Guid.NewGuid()))];
        List<EmployeeId> one = [EmployeeId.From(Guid.NewGuid())];

        var states = queries.WorkStates(many).ToQueryString();
        var punches = queries.PunchesNear(many, date).ToQueryString();

        states.ShouldContain("OPENJSON(@workers)");
        Declared(states).ShouldBe(Declared(queries.WorkStates(one).ToQueryString()), "the parameters do not grow with the workers");
        punches.ShouldContain("OPENJSON(@workers)");
        punches.ShouldContain("[EffectiveOccurredAtUtc] >=", customMessage: "a range on the time in force: a seek on IX_PunchView_Effective");
        Declared(punches).ShouldBe(Declared(queries.PunchesNear(one, date).ToQueryString()), "the parameters do not grow with the workers");
    }

    private static TimeTrackingQueries Queries(TimeTrackingDbContext database) => new(database, new NoEncryption(), new StoppedClock());

    private static int Declared(string sql) => sql.Split('\n').Count(static line => line.StartsWith("DECLARE @", StringComparison.Ordinal));

    /// <summary>The reads of the counts and of the presence decrypt nothing.</summary>
    private sealed class NoEncryption : IFieldEncryptor
    {
        public Task<byte[]> EncryptAsync(EncryptedColumn column, Guid rowId, string value, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string> DecryptAsync(EncryptedColumn column, Guid rowId, byte[] value, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<byte[]> BlindIndexAsync(EncryptedColumn column, string value, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class StoppedClock : IClock
    {
        public Instant GetCurrentInstant() => Instant.FromUtc(2027, 1, 15, 12, 0);
    }
}
