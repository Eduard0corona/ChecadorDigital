using System.Net;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The network of a web punch (RF-MAR-016 CA1, RF-VER-009, 05 §5.3 and §7.6; BLK-F1-007 part 7c): its address and <i>user-agent</i> in a row of their own,
/// the commitment of the address, the check of the method <c>WebIp</c>, and the signal of an anonymizer behind an address that failed it (part 7d).
/// </summary>
public sealed class PunchNetworkTests
{
    private static readonly byte[] Salt = [.. Enumerable.Range(0, 32).Select(static value => (byte)value)];
    private static readonly DateTime ReceivedAt = new(2027, 1, 15, 15, 2, 11, 482, DateTimeKind.Utc);

    [Fact]
    public void RF_MAR_016_a_web_punch_keeps_its_address_and_user_agent_with_a_new_salt_until_the_retention_deletes_them_a_year_later()
    {
        var punch = Guid.CreateVersion7();

        var network = PunchNetworks.New(punch, IPAddress.Parse("::ffff:201.150.10.45"), "Mozilla/5.0 (X11; Linux x86_64)", isAnonymizer: false, ReceivedAt);
        var again = PunchNetworks.New(punch, IPAddress.Parse("201.150.10.45"), null, isAnonymizer: true, ReceivedAt);

        network.PunchId.ShouldBe(punch);
        network.CapturedAtUtc.ShouldBe(ReceivedAt);
        network.IpAddress.ShouldBe(new byte[] { 201, 150, 10, 45 }, "an IPv4 address mapped in IPv6 is kept as its IPv4 address");
        network.UserAgent.ShouldBe("Mozilla/5.0 (X11; Linux x86_64)");
        network.IsAnonymizer.ShouldBeFalse();
        again.IsAnonymizer.ShouldBeTrue("what the local base of part 7d said");
        network.RetainUntilUtc.ShouldBe(new DateTime(2028, 1, 15, 15, 2, 11, 482, DateTimeKind.Utc), "R-IP: one year");
        network.IpSalt.Length.ShouldBe(32);
        again.IpSalt.ShouldNotBe(network.IpSalt, "a new random salt for each row");
        again.UserAgent.ShouldBe(string.Empty, "a browser that sent none");
    }

    [Theory]
    [Trait("TST", "TST-064")]
    [InlineData(true, "IpNotAllowed", true)]
    [InlineData(true, "Pass", false)]
    [InlineData(true, "Indeterminate", false)]
    [InlineData(true, null, false)]
    [InlineData(false, "IpNotAllowed", false)]
    [InlineData(false, "Pass", false)]
    [InlineData(false, null, false)]
    public void RF_VER_009_an_anonymizer_is_a_signal_only_behind_an_address_that_failed_WebIp(bool anonymizer, string? result, bool signal)
    {
        // RF-VER-009 CA2: "si la IP es de un anonimizador se agrega la señal AnonymizerIp", for an address out of the allowed ranges. An address in a range
        // is one the organization chose (F12: its corporate VPN), and a rule without WebIp (null) does not restrict the network.
        var check = result is null ? null : new IpCheck(Enum.Parse<IpCheckResult>(result), result == "Pass" ? Guid.CreateVersion7() : null);

        var detected = SyncDetectors.AnonymizerIp(anonymizer, check);

        if (signal)
        {
            detected.ShouldBe(new RiskSignal(RiskSignalCode.AnonymizerIp, Severity.Medium), "06 §3.6.1: Medium, Sync");
        }
        else
        {
            detected.ShouldBeNull();
        }
    }

    [Theory]
    [InlineData("201.150.10.45", "Vg4sasxl6MUYRJ_2DzktFv05ZE377ObUIlctisMHRwI")]
    [InlineData("::ffff:201.150.10.45", "Vg4sasxl6MUYRJ_2DzktFv05ZE377ObUIlctisMHRwI")]
    [InlineData("2001:DB8:0:0::7", "ILDTH6K4uN6OkKBHSKKNTtRbSMOl0U7Zj3ybdMe_D_s")]
    public void RF_MAR_016_the_commitment_of_the_address_is_the_HMAC_SHA256_of_its_text_with_the_salt(string address, string commitment)
    {
        // Vectors computed apart (Python hmac) with the salt 00 01 ... 1f and the texts "201.150.10.45" and "2001:db8::7".
        System.Buffers.Text.Base64Url.EncodeToString(PunchNetworks.Commitment(Salt, IPAddress.Parse(address))).ShouldBe(commitment);
        PunchNetworks.Commitment([.. Salt.Reverse()], IPAddress.Parse(address)).ShouldNotBe(PunchNetworks.Commitment(Salt, IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("201.150.10.45", "201.150.10.45")]
    [InlineData("::ffff:201.150.10.45", "201.150.10.45")]
    [InlineData("2001:0DB8:0000:0000:0000:0000:0000:0007", "2001:db8::7")]
    [InlineData("fe80::1%3", "fe80::1")]
    public void The_text_the_commitment_covers_is_one_for_each_address(string address, string text) =>
        PunchNetworks.Text(IPAddress.Parse(address)).ShouldBe(text);

    [Fact]
    public void The_user_agent_is_kept_up_to_256_characters_without_splitting_a_character()
    {
        PunchNetworks.UserAgentOf(null).ShouldBe(string.Empty);
        PunchNetworks.UserAgentOf(string.Empty).ShouldBe(string.Empty);
        var exact = new string('a', 256);
        PunchNetworks.UserAgentOf(exact).ShouldBe(exact);
        PunchNetworks.UserAgentOf(new string('a', 300)).ShouldBe(exact);
        var split = new string('a', 255) + "😀" + "b";
        PunchNetworks.UserAgentOf(split).ShouldBe(new string('a', 255), "the cut would leave half of the emoji");
    }

    [Theory]
    [InlineData("Pass", MethodOutcome.Pass)]
    [InlineData("IpNotAllowed", MethodOutcome.Fail)]
    [InlineData("Indeterminate", MethodOutcome.Indeterminate)]
    public void RF_VER_009_the_check_of_the_address_is_the_result_of_the_method_WebIp(string result, MethodOutcome outcome) =>
        new IpCheck(Enum.Parse<IpCheckResult>(result), null).Outcome.ShouldBe(outcome);

    [Fact]
    public async Task RF_VER_009_WebIp_passes_with_the_range_that_holds_the_address_fails_without_one_and_cannot_tell_without_an_address()
    {
        var site = Guid.CreateVersion7();
        var range = Guid.CreateVersion7();
        var organization = new Ranges(site, new LocalDate(2027, 1, 15), IPAddress.Parse("201.150.10.45"), range);
        var evaluator = new WebIpEvaluator(organization);

        var pass = await evaluator.EvaluateAsync(Facts(site, IPAddress.Parse("201.150.10.45")), TestContext.Current.CancellationToken);
        var fail = await evaluator.EvaluateAsync(Facts(site, IPAddress.Parse("198.51.100.7")), TestContext.Current.CancellationToken);
        var none = await evaluator.EvaluateAsync(Facts(site, null), TestContext.Current.CancellationToken);

        evaluator.Method.ShouldBe(VerificationMethod.WebIp);
        pass.ShouldBe(new MethodEvaluation(MethodOutcome.Pass, IpCheck.Allowed(range)));
        fail.ShouldBe(new MethodEvaluation(MethodOutcome.Fail, IpCheck.NotAllowed));
        none.ShouldBe(new MethodEvaluation(MethodOutcome.Indeterminate, IpCheck.NoAddress));
        organization.Reads.ShouldBe(2, "without an address there is nothing to look up");
    }

    // The evaluator reads only the work site and the date of the day; the rest of the context is not part of the method.
    private static PunchFacts Facts(Guid site, IPAddress? address)
    {
        var employee = EmployeeId.From(Guid.CreateVersion7());
        var where = new PunchContext(
            employee, Guid.CreateVersion7(), Guid.CreateVersion7(), site, "Oficina Monterrey", "America/Monterrey", new LocalDate(2027, 1, 15), null!, null!);
        var day = new PunchDay(where, RuleWorkMode.OnSite, [PunchChannel.Web], "America/Monterrey", ScheduledEnd: null);
        return new PunchFacts(
            employee, PunchChannel.Web, PunchType.ClockIn, Instant.FromUtc(2027, 1, 15, 15, 2, 11), null, day, null, WorkState.Off, address);
    }

    /// <summary>One allowed range of one work site on one day, holding one address.</summary>
    private sealed class Ranges(Guid site, LocalDate day, IPAddress address, Guid range) : IOrganizationQueries
    {
        public int Reads { get; private set; }

        public ValueTask<Guid?> FindAllowedIpRangeAsync(Guid workSite, LocalDate date, IPAddress client, CancellationToken cancellationToken)
        {
            Reads++;
            return ValueTask.FromResult<Guid?>(workSite == site && date == day && client.Equals(address) ? range : null);
        }

        public ValueTask<GeofenceOutcome> EvaluateGeofencesAsync(
            Guid workSite, Instant at, GeofenceReading reading, int maxAccuracyM, int marginM, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<GeofenceInForce>> GetGeofencesInForceAsync(Guid workSite, Instant at, CancellationToken cancellationToken) =>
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
