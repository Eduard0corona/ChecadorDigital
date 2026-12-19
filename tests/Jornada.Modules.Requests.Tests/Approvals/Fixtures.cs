using System.Globalization;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>People, charts, routes and business hours for the tests of the approvals; every value is an argument, as the core expects.</summary>
internal static class Fixtures
{
    // The worker (W), their manager (M), the manager above (G) and above them (T); a delegate (L), another person (K) and a user named by a route (S).
    public static readonly EmployeeId W = Employee(1);
    public static readonly EmployeeId M = Employee(2);
    public static readonly EmployeeId G = Employee(3);
    public static readonly EmployeeId T = Employee(4);
    public static readonly EmployeeId L = Employee(5);
    public static readonly EmployeeId K = Employee(6);
    public static readonly Party S = new(User(7), Employee(7));

    public static readonly DateTimeZone MexicoCity = JornadaTzdb.Provider["America/Mexico_City"];
    public static readonly DateTimeZone Tijuana = JornadaTzdb.Provider["America/Tijuana"];

    public static EmployeeId Employee(int n) => EmployeeId.From(new Guid($"00000000-0000-7000-8000-{n:D12}"));

    public static UserId User(int n) => UserId.From(new Guid($"00000000-0000-7000-9000-{n:D12}"));

    /// <summary>A person by their user and their employee record.</summary>
    public static Party Person(EmployeeId employee) => new(User(int.Parse(employee.ToString()[24..], CultureInfo.InvariantCulture)), employee);

    /// <summary>The chart W → M → G → T, or the pairs given (worker, manager).</summary>
    public static OrgChart Chart(params (EmployeeId Worker, EmployeeId Manager)[] pairs) =>
        new(pairs.Length == 0 ? new Dictionary<EmployeeId, EmployeeId> { [W] = M, [M] = G, [G] = T } : pairs.ToDictionary(pair => pair.Worker, pair => pair.Manager));

    public static RouteContext Context(OrgChart? chart = null, Party? requester = null, EmployeeId? subject = null, bool distinct = true)
    {
        var worker = subject ?? W;
        return new RouteContext(new ConflictSet(worker, requester ?? Person(worker)), chart ?? Chart(), distinct);
    }

    public static ApproverSpec Spec(ApproverKind kind) => new(kind);

    public static EscalationRule NoEscalation { get; } = new(Duration.FromHours(48), EscalationClock.Business, []);

    public static RouteDefinition Route(params ApproverSpec[] levels) =>
        new([.. levels.Select((spec, index) => new RouteLevel((byte)(index + 1), spec))], NoEscalation);

    public static Assignment Manager(EmployeeId employee, ApproverKind kind = ApproverKind.DirectManager) => new(kind, Party.OfEmployee(employee));

    /// <summary>Monday to Friday, 09:00 to 18:00, in a zone, but on its holidays (RN-203, <c>SUPUESTO</c> S-18).</summary>
    public static WeeklyBusinessHours NineToSix(DateTimeZone zone, params LocalDate[] holidays)
    {
        IReadOnlyList<BusinessHoursRange> day = [new(new LocalTime(9, 0), new LocalTime(18, 0))];
        var week = new[] { IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday }
            .ToDictionary(static weekday => weekday, _ => day);
        return new WeeklyBusinessHours(zone, week, holidays.ToHashSet());
    }

    public static Instant Local(DateTimeZone zone, int year, int month, int day, int hour, int minute = 0) =>
        zone.AtStrictly(new LocalDateTime(year, month, day, hour, minute)).ToInstant();
}

/// <summary>A clock the test moves by hand (NodaTime <see cref="IClock"/>), the "now" of the escalation job.</summary>
internal sealed class FakeClock(Instant start) : IClock
{
    private Instant now = start;

    public Instant GetCurrentInstant() => now;

    public void Advance(Duration duration) => now += duration;

    public void Set(Instant instant) => now = instant;
}
