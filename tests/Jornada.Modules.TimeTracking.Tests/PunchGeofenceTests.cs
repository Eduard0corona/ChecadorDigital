using System.Net;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The geofence of a punch (RF-VER-002, RN-142, 05 §5.3 and §7.2, D34; BLK-F1-010 part 10d-2): the method <c>Geofence</c> asks Organization what the
/// geofences of the work site say of the reading at the trusted time, with the thresholds of the policy; the element of the method in
/// <c>MethodResultsJson</c> and the <c>geofence</c> of <c>PunchRecorded</c> say it with the distance at 100 m.
/// </summary>
public sealed class PunchGeofenceTests
{
    private static readonly Guid Site = Guid.Parse("0193a0b1-0000-7000-8000-00000000510e");
    private static readonly Guid Fence = Guid.Parse("0193a0b1-0000-7000-8000-0000000000f1");
    private static readonly Guid Version = Guid.Parse("0193a0b1-0000-7000-8000-0000000000a1");
    private static readonly Instant TrustedAt = Instant.FromUtc(2027, 1, 15, 15, 2, 11);

    public static TheoryData<string, MethodOutcome> Results => new()
    {
        { GeofenceResults.Inside, MethodOutcome.Pass },
        { GeofenceResults.Outside, MethodOutcome.Fail },
        { GeofenceResults.Indeterminate, MethodOutcome.Indeterminate },
    };

    [Theory]
    [MemberData(nameof(Results))]
    public async Task RF_VER_002_the_method_is_what_the_geofences_of_the_work_site_say_of_the_reading_at_the_trusted_time(string result, MethodOutcome outcome)
    {
        var said = new GeofenceOutcome(result, Fence, Version, 250, result == GeofenceResults.Inside ? 0 : 300);
        var organization = new Geofences(said);
        var evaluator = new GeofenceEvaluator(organization);

        var evaluation = await evaluator.EvaluateAsync(Facts(Reading("24.8090650", "-107.3900120", 12)), TestContext.Current.CancellationToken);

        evaluator.Method.ShouldBe(VerificationMethod.Geofence);
        evaluation.ShouldBe(new MethodEvaluation(outcome, Geofence: said));
        var asked = organization.Asked.ShouldHaveSingleItem();
        (asked.WorkSite, asked.At, asked.MaxAccuracyM, asked.MarginM).ShouldBe((Site, TrustedAt, 100, 10), "the work site, the trusted time and the policy of the punch");
        (asked.Reading.Latitude, asked.Reading.Longitude, asked.Reading.AccuracyM).ShouldBe((24.809065, -107.390012, 12));
    }

    [Fact]
    public async Task Without_a_reading_the_method_cannot_tell_and_asks_nothing()
    {
        var organization = new Geofences(new GeofenceOutcome(GeofenceResults.Inside, Fence, Version, 0, 0));

        var evaluation = await new GeofenceEvaluator(organization).EvaluateAsync(Facts(null), TestContext.Current.CancellationToken);

        evaluation.ShouldBe(new MethodEvaluation(MethodOutcome.Indeterminate, Geofence: new GeofenceOutcome(GeofenceResults.Indeterminate, null, null, null, null)));
        organization.Asked.ShouldBeEmpty("D18: the punch is recorded \"en revisión\", and there is nothing to place");
    }

    [Fact]
    public void The_element_of_the_method_names_the_result_the_distance_at_100_m_and_the_version_and_without_a_version_only_the_result()
    {
        var required = new MethodRequirement([[VerificationMethod.Geofence], [VerificationMethod.WebIp]]);
        var verification = PunchVerification.Of(
            required, new Dictionary<VerificationMethod, MethodOutcome> { [VerificationMethod.Geofence] = MethodOutcome.Fail, [VerificationMethod.WebIp] = MethodOutcome.Pass });

        verification.Json(new GeofenceOutcome(GeofenceResults.Outside, Fence, Version, 250, 300)).ShouldBe(
            """[{"m":"Geofence","r":"Outside","distanceM":300,"gv":"0193a0b1-0000-7000-8000-0000000000a1"},{"m":"WebIp","r":"Pass"}]""",
            "06 MethodResultsJson: the distance at 100 m, never the one of the reviewer (D34)");
        verification.Json(new GeofenceOutcome(GeofenceResults.Indeterminate, null, null, null, null))
            .ShouldBe("""[{"m":"Geofence","r":"Indeterminate"},{"m":"WebIp","r":"Pass"}]""");
        verification.Json().ShouldBe("""[{"m":"Geofence","r":"Fail"},{"m":"WebIp","r":"Pass"}]""", "without the evaluator of the method, its outcome");

        var webIp = PunchVerification.Of(new MethodRequirement([[VerificationMethod.WebIp]]), new Dictionary<VerificationMethod, MethodOutcome>());
        Should.Throw<ArgumentException>(() => webIp.Json(new GeofenceOutcome(GeofenceResults.Inside, Fence, Version, 0, 0)));
    }

    [Fact]
    public void D34_the_body_of_PunchRecorded_carries_the_geofence_of_the_punch_with_its_distance_at_100_m()
    {
        var geofence = PunchVerification.Of(
            new MethodRequirement([[VerificationMethod.Geofence]]), new Dictionary<VerificationMethod, MethodOutcome> { [VerificationMethod.Geofence] = MethodOutcome.Fail });
        var punch = Canonical();
        punch.GeofenceResult = GeofenceResults.Outside;
        punch.GeofenceDistanceM = 300;
        punch.GeofenceVersionId = Version;

        PunchLedger.PunchRecordedBody(punch, geofence, [], ipCheck: null)["geofence"]!.ToJsonString()
            .ShouldBe("""{"result":"Outside","distanceM":300,"geofenceVersion":"0193a0b1-0000-7000-8000-0000000000a1"}""");

        punch.GeofenceResult = GeofenceResults.Indeterminate;
        punch.GeofenceDistanceM = null;
        punch.GeofenceVersionId = null;
        PunchLedger.PunchRecordedBody(punch, geofence, [], ipCheck: null)["geofence"]!.ToJsonString()
            .ShouldBe("""{"result":"Indeterminate","distanceM":null,"geofenceVersion":null}""", "no reading, or no geofence in force");

        // The punch keeps a geofence exactly when its rule asked for the method.
        var nothing = PunchVerification.Of(MethodRequirement.Nothing, new Dictionary<VerificationMethod, MethodOutcome>());
        Should.Throw<ArgumentException>(() => PunchLedger.PunchRecordedBody(punch, nothing, [], ipCheck: null));
        punch.GeofenceResult = null;
        Should.Throw<ArgumentException>(() => PunchLedger.PunchRecordedBody(punch, geofence, [], ipCheck: null));
        PunchLedger.PunchRecordedBody(punch, nothing, [], ipCheck: null)["geofence"].ShouldBeNull();
    }

    private static LocationReading Reading(string latitude, string longitude, int accuracyM) =>
        LocationReading.Parse(latitude, longitude, accuracyM, "2027-01-15T15:01:55.000Z", mocked: false, approximate: false, out _)!;

    // The evaluator reads the work site and the policy of the day, the trusted time and the reading; the rest of the context is not part of the method.
    private static PunchFacts Facts(LocationReading? reading)
    {
        var employee = EmployeeId.From(Guid.CreateVersion7());
        var policies = new PunchPolicies(
            Duration.FromMinutes(2), Duration.FromMinutes(5), "Medium", 50, Duration.FromHours(2), Duration.FromHours(16), Duration.FromHours(72), MaxAccuracyM: 100, MarginM: 10, ImpossibleTravelKmh: 250);
        var where = new PunchContext(
            employee, Guid.CreateVersion7(), Guid.CreateVersion7(), Site, "Oficina Culiacán", "America/Mazatlan", new LocalDate(2027, 1, 15), null!, policies);
        var day = new PunchDay(where, RuleWorkMode.OnSite, [PunchChannel.Web], "America/Mazatlan", ScheduledEnd: null);
        return new PunchFacts(employee, PunchChannel.Web, PunchType.ClockIn, TrustedAt, null, day, null, WorkState.Off, IPAddress.Loopback, reading);
    }

    private static Punch Canonical() => new()
    {
        Id = Guid.CreateVersion7(),
        EmployeeId = EmployeeId.From(Guid.CreateVersion7()),
        ClientPunchId = Guid.CreateVersion7(),
        PunchType = "ClockIn",
        Channel = "Web",
        TrustedOccurredAtUtc = new DateTime(2027, 1, 15, 15, 2, 11, 482, DateTimeKind.Utc),
        TrustedTimeSource = "ServerReceipt",
        ReceivedAtUtc = new DateTime(2027, 1, 15, 15, 2, 11, 482, DateTimeKind.Utc),
        TimeEvidenceStatus = "ServerObserved",
        CaptureTimeZone = "America/Mazatlan",
        ReferenceTimeZone = "America/Mazatlan",
        WorkMode = "OnSite",
        InitialStatus = "UnderReview",
        EnvelopeSha256 = new byte[32],
    };

    /// <summary>The geofences of the work site, which say one thing of any reading, and what they were asked.</summary>
    private sealed class Geofences(GeofenceOutcome said) : IOrganizationQueries
    {
        public List<(Guid WorkSite, Instant At, GeofenceReading Reading, int MaxAccuracyM, int MarginM)> Asked { get; } = [];

        public ValueTask<GeofenceOutcome> EvaluateGeofencesAsync(
            Guid workSite, Instant at, GeofenceReading reading, int maxAccuracyM, int marginM, CancellationToken cancellationToken)
        {
            Asked.Add((workSite, at, reading, maxAccuracyM, marginM));
            return ValueTask.FromResult(said);
        }

        public ValueTask<IReadOnlyList<GeofenceInForce>> GetGeofencesInForceAsync(Guid workSite, Instant at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<Guid?> FindAllowedIpRangeAsync(Guid workSite, LocalDate date, IPAddress client, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<PunchContext?> GetPunchContextAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<WorkdayPolicies?> GetWorkdayPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<CorrectionPolicies?> GetCorrectionPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<ApprovalPolicies?> GetApprovalPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<TimesheetPolicies?> GetTimesheetPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<DirectManagerReading> ReadDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EmployeeId?> GetDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EscalationRecipient> GetEscalationRecipientAsync(
            EmployeeId employee, LocalDate workdayDate, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<PunchPolicies> GetTenantPunchPoliciesAsync(Instant instant, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<WorkSiteEmployers?> GetWorkSiteEmployersAsync(Guid workSite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetWorkSiteNamesAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<EmployeeId, string>> GetEmployeeDisplayNamesAsync(
            IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<bool> EmployerExistsAsync(Guid employer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<string?> GetEmployerLegalNameAsync(Guid employer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<EmployerWorker>> ListEmployerWorkersAsync(Guid employer, Instant at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<Guid>> GetEmployersInForceAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EmployerProfile?> GetEmployerProfileAsync(Guid employer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<Guid, WorkSiteLabel>> GetWorkSiteLabelsAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<EmployerEmployment>> ListEmployerEmploymentsAsync(
            Guid employer,
            DateInterval dates,
            EmployeeId? after,
            int limit,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> EmployeeExistsAsync(EmployeeId employee, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> DepartmentExistsAsync(Guid department, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> TeamExistsAsync(Guid team, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> PolicyGroupExistsAsync(Guid policyGroup, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<EmployeePlacements?> GetEmployeePlacementsAsync(EmployeeId employee, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<EmployeeId>> ListEmployeesInForceAsync(DateInterval dates, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
