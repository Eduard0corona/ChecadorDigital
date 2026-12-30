using System.Globalization;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests.Persistence;
using Jornada.Modules.Requests.Retention;
using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each delegation and each escalation of <c>req</c> (BLK-F1-033 part 33i-1e-3; 08 §4.10, "Solicitudes"): the
/// exact fields, in order, which are every column of the row but the excluded ones plus their marks (the reflection of the entity says so); of a delegation,
/// the role of the titular and the id of their counterpart, and who created or changed it only when it was the titular; of an escalation, never where it
/// went nor a user of its actor; and kinds that are not their canonical text fail closed, without an id in the message.
/// </summary>
public sealed class ApprovalDelegationAccessTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a035"));

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000001a1"));

    private static readonly UserId AnaUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000001a2"));

    private static readonly UserId AnaOldUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000001a3"));

    private static readonly EmployeeId Bruno = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000001b1"));

    private static readonly UserId BrunoUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000001b2"));

    private static readonly EmployeeId Carla = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000001c1"));

    private static readonly UserId Hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000001d1"));

    private static readonly EmployeeId ManagerAbove = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000001e1"));

    private static readonly UserId ManagerAboveUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000001e2"));

    // Of a delegation: its id (the id of the record), the tenant and its version; the delegator and the delegate are the role and the counterpart.
    private static readonly string[] DelegationExcluded =
    [
        nameof(ApprovalDelegationRecord.Id), nameof(ApprovalDelegationRecord.TenantId), nameof(ApprovalDelegationRecord.RowVersion),
    ];

    private static readonly string[] DelegationMarks = ["createdByWithheld", "updatedByWithheld"];

    // Of an escalation: its id, the tenant, where it went and the users of its actor (each pair said by its mark).
    private static readonly string[] EscalationExcluded =
    [
        nameof(ApprovalEscalationRecord.Id), nameof(ApprovalEscalationRecord.TenantId), nameof(ApprovalEscalationRecord.EscalatedToEmployeeId),
        nameof(ApprovalEscalationRecord.EscalatedToUserId), nameof(ApprovalEscalationRecord.ActorUserId), nameof(ApprovalEscalationRecord.OnBehalfOfUserId),
    ];

    private static readonly string[] EscalationMarks = ["escalatedToWithheld", "actorWithheld"];

    [Fact]
    public void PRV_018_a_delegation_the_titular_gave_and_created_delivers_its_columns_her_role_her_counterpart_and_her_user()
    {
        var delegation = Given();

        var record = RequestsAccess.Record(delegation, Ana, [AnaOldUser, AnaUser]);

        record.Id.ShouldBe(delegation.Id.ToString("D"));
        Names(record).ShouldBe(
        [
            "role", "counterpartEmployeeId", "startDate", "endDate", "subjectKinds", "reassignPending", "isDefault", "status", "createdAt", "createdByUserId",
            "createdByWithheld", "updatedAt", "updatedByUserId", "updatedByWithheld",
        ]);
        record.Fields.Count.ShouldBe(
            typeof(ApprovalDelegationRecord).GetProperties().Length - DelegationExcluded.Length + DelegationMarks.Length,
            "every column of the delegation but the excluded ones, plus the marks of what is withheld (the two people are the role and the counterpart)");
        foreach (var excluded in DelegationExcluded)
        {
            typeof(ApprovalDelegationRecord).GetProperty(excluded).ShouldNotBeNull(excluded);
        }

        (Text(record, "role"), Text(record, "counterpartEmployeeId")).ShouldBe(("Delegator", Bruno.Value.ToString("D")), "she gave her steps to Bruno");
        (Text(record, "startDate"), Text(record, "endDate")).ShouldBe(("2027-07-01", "2027-07-15"));
        Text(record, "subjectKinds").ShouldBe("""["PunchCorrection","Vacation"]""", "the stored canonical text");
        (Flag(record, "reassignPending"), Flag(record, "isDefault"), Text(record, "status")).ShouldBe((true, false, "Active"));
        (Text(record, "createdAt"), Text(record, "createdByUserId"), Flag(record, "createdByWithheld"))
            .ShouldBe(("2027-06-20T17:05:00.250Z", AnaUser.Value.ToString("D"), false), "she created it");
        (Text(record, "updatedAt"), Text(record, "updatedByUserId"), Flag(record, "updatedByWithheld")).ShouldBe((null, null, false), "never changed");
        Never(record, Tenant.Value, Ana.Value, BrunoUser.Value, Hr.Value);
    }

    [Fact]
    public void PRV_018_a_delegation_to_the_titular_created_by_HR_and_ended_by_the_delegator_delivers_her_role_and_withholds_both_users()
    {
        var delegation = Given();
        delegation.CreatedByUserId = Hr;
        delegation.Status = "Ended";
        delegation.IsDefault = true;
        delegation.ReassignPending = false;
        delegation.UpdatedAtUtc = new DateTime(2027, 7, 9, 12, 0, 0, 7, DateTimeKind.Utc);
        delegation.UpdatedByUserId = BrunoUser;

        // Bruno, the delegator, sees Ana as his counterpart; Ana, the delegate, sees Bruno.
        delegation.DelegatorEmployeeId = Bruno;
        delegation.DelegateEmployeeId = Ana;
        var record = RequestsAccess.Record(delegation, Ana, [AnaUser]);

        (Text(record, "role"), Text(record, "counterpartEmployeeId")).ShouldBe(("Delegate", Bruno.Value.ToString("D")), "she decides the steps of Bruno");
        (Flag(record, "reassignPending"), Flag(record, "isDefault"), Text(record, "status")).ShouldBe((false, true, "Ended"));
        (Text(record, "createdByUserId"), Flag(record, "createdByWithheld")).ShouldBe((null, true), "HR created it for Bruno (07: \"o de un jefe, por RH\")");
        (Text(record, "updatedAt"), Text(record, "updatedByUserId"), Flag(record, "updatedByWithheld"))
            .ShouldBe(("2027-07-09T12:00:00.007Z", null, true), "Bruno ended it");
        Never(record, Tenant.Value, Ana.Value, AnaUser.Value, Hr.Value, BrunoUser.Value);

        var his = RequestsAccess.Record(delegation, Bruno, [BrunoUser]);
        (Text(his, "role"), Text(his, "counterpartEmployeeId")).ShouldBe(("Delegator", Ana.Value.ToString("D")));
        (Text(his, "updatedByUserId"), Flag(his, "updatedByWithheld"), Flag(his, "createdByWithheld")).ShouldBe((BrunoUser.Value.ToString("D"), false, true));
    }

    [Fact]
    public void PRV_018_a_delegation_with_no_creator_nor_changer_withholds_nothing()
    {
        var delegation = Given();
        delegation.CreatedByUserId = null;

        var record = RequestsAccess.Record(delegation, Ana, [AnaUser]);

        (Text(record, "createdByUserId"), Flag(record, "createdByWithheld"), Text(record, "updatedByUserId"), Flag(record, "updatedByWithheld"))
            .ShouldBe((null, false, null, false), "a mark is true only when there was something to withhold");
    }

    [Fact]
    public void PRV_018_a_delegation_of_two_other_people_is_never_a_record_of_the_titular()
    {
        var delegation = Given();
        delegation.DelegatorEmployeeId = Bruno;
        delegation.DelegateEmployeeId = Carla;

        Should.Throw<ArgumentException>(() => RequestsAccess.Record(delegation, Ana, [AnaUser])).Message.ShouldNotContain(Bruno.Value.ToString("D"));
    }

    [Theory]
    [InlineData("""["Vacation","PunchCorrection"]""")]
    [InlineData("""["PunchCorrection", "Vacation"]""")]
    [InlineData("""["Vacation","Vacation"]""")]
    [InlineData("""["Holiday"]""")]
    [InlineData("""[]""")]
    [InlineData("""["vacation"]""")]
    [InlineData("""[1]""")]
    [InlineData("""{"kinds":["Vacation"]}""")]
    [InlineData("not json")]
    public void PRV_018_kinds_that_are_not_their_canonical_text_fail_closed_without_an_id(string kinds)
    {
        // Only the text SubjectKindsJson.Write gives is read (BLK-F2-004 part 4b); the CHECK of the column lets through any JSON array of text, so a row
        // written by hand is never delivered as something close to it: the access fails and the export fails as with a handler that breaks the contract.
        var delegation = Given();
        delegation.SubjectKindsJson = kinds;

        var refused = Should.Throw<InvalidOperationException>(() => RequestsAccess.Record(delegation, Ana, [AnaUser]));

        refused.Message.ShouldContain("not their canonical text");
        foreach (var id in new[] { delegation.Id, Ana.Value, Bruno.Value, Tenant.Value, AnaUser.Value })
        {
            refused.Message.ShouldNotContain(id.ToString("D"));
        }

        refused.Message.ShouldNotContain(kinds, Case.Sensitive, "the stored text never reaches the message (nor a log)");
    }

    [Fact]
    public void PRV_018_an_escalation_to_the_manager_above_delivers_its_step_level_time_and_actor_and_withholds_where_it_went()
    {
        var escalation = Escalated();

        var record = RequestsAccess.Record(escalation);

        record.Id.ShouldBe(escalation.Id.ToString("D"));
        Names(record).ShouldBe(["approvalStepId", "escalationLevel", "escalatedToWithheld", "recordedAt", "actorKind", "actorWithheld"]);
        record.Fields.Count.ShouldBe(
            typeof(ApprovalEscalationRecord).GetProperties().Length - EscalationExcluded.Length + EscalationMarks.Length,
            "every column of the escalation but the excluded ones, plus the marks of what is withheld");
        foreach (var excluded in EscalationExcluded)
        {
            typeof(ApprovalEscalationRecord).GetProperty(excluded).ShouldNotBeNull(excluded);
        }

        (Text(record, "approvalStepId"), Number(record, "escalationLevel")).ShouldBe((escalation.ApprovalStepId.ToString("D"), 2L));
        (Flag(record, "escalatedToWithheld"), Text(record, "recordedAt")).ShouldBe((true, "2027-05-06T15:00:00.125Z"), "the manager above, by his record");
        (Text(record, "actorKind"), Flag(record, "actorWithheld")).ShouldBe(("System", false), "CK_ApprovalEscalation_Actor: always the system");
        Never(record, Tenant.Value, Ana.Value, ManagerAbove.Value, ManagerAboveUser.Value);
    }

    [Fact]
    public void PRV_018_an_escalation_to_a_user_or_with_an_actor_user_withholds_them_and_one_to_HR_of_the_scope_withholds_nothing()
    {
        var toUser = Escalated();
        (toUser.EscalatedToEmployeeId, toUser.EscalatedToUserId) = (null, ManagerAboveUser);
        Flag(RequestsAccess.Record(toUser), "escalatedToWithheld").ShouldBe(true);
        Never(RequestsAccess.Record(toUser), ManagerAboveUser.Value);

        var toHr = Escalated();
        (toHr.EscalatedToEmployeeId, toHr.EscalatedToUserId) = (null, null);
        Flag(RequestsAccess.Record(toHr), "escalatedToWithheld").ShouldBe(false, "HR of the scope is a pool (BLK-F2-004 SUPUESTO 28): nothing to withhold");

        // A row the CHECK of the table refuses today: if a user ever acted, or on behalf of someone, it is someone else's, and it is withheld.
        var forged = Escalated();
        (forged.ActorUserId, forged.OnBehalfOfUserId) = (Hr, BrunoUser);
        var record = RequestsAccess.Record(forged);
        Flag(record, "actorWithheld").ShouldBe(true);
        Never(record, Hr.Value, BrunoUser.Value, ManagerAbove.Value);

        var onBehalf = Escalated();
        onBehalf.OnBehalfOfUserId = BrunoUser;
        Flag(RequestsAccess.Record(onBehalf), "actorWithheld").ShouldBe(true);
    }

    // Ana gives her corrections and vacations to Bruno for two weeks, with her pending steps; she created it herself.
    private static ApprovalDelegationRecord Given() => new()
    {
        Id = Guid.Parse("0199c000-0000-7000-8000-000000000f01"),
        TenantId = Tenant,
        DelegatorEmployeeId = Ana,
        DelegateEmployeeId = Bruno,
        StartDate = new DateOnly(2027, 7, 1),
        EndDate = new DateOnly(2027, 7, 15),
        SubjectKindsJson = """["PunchCorrection","Vacation"]""",
        ReassignPending = true,
        IsDefault = false,
        Status = "Active",
        CreatedAtUtc = new DateTime(2027, 6, 20, 17, 5, 0, 250, DateTimeKind.Utc),
        CreatedByUserId = AnaUser,
        RowVersion = [0, 0, 0, 0, 0, 0, 0x07, 0xd3],
    };

    // The second escalation of a step of Ana, to the manager above her manager, by the system.
    private static ApprovalEscalationRecord Escalated() => new()
    {
        Id = Guid.Parse("0199c000-0000-7000-8000-000000000f02"),
        TenantId = Tenant,
        ApprovalStepId = Guid.Parse("0199c000-0000-7000-8000-000000000f03"),
        EscalationLevel = 2,
        EscalatedToEmployeeId = ManagerAbove,
        RecordedAtUtc = new DateTime(2027, 5, 6, 15, 0, 0, 125, DateTimeKind.Utc),
        ActorKind = "System",
    };

    [Fact]
    public void PRV_018_a_frozen_route_delivers_its_subject_instance_version_revision_and_cause_and_withholds_the_route_that_names_the_approvers()
    {
        // BLK-F2-004 part 4i-1: every column but the id, the tenant, the route itself, the message of its cause and the users of its actor, which are marks.
        string[] excluded =
        [
            nameof(ApprovalRouteSnapshotRecord.Id), nameof(ApprovalRouteSnapshotRecord.TenantId), nameof(ApprovalRouteSnapshotRecord.RouteJson),
            nameof(ApprovalRouteSnapshotRecord.CauseMessageId), nameof(ApprovalRouteSnapshotRecord.ActorUserId), nameof(ApprovalRouteSnapshotRecord.OnBehalfOfUserId),
        ];
        var snapshot = new ApprovalRouteSnapshotRecord
        {
            Id = Guid.Parse("0199c000-0000-7000-8000-000000000f11"),
            TenantId = Tenant,
            SubjectModule = "TimeTracking",
            SubjectType = "PunchCorrection",
            SubjectId = Guid.Parse("0199c000-0000-7000-8000-000000000f12"),
            FlowInstanceId = Guid.Parse("0199c000-0000-7000-8000-000000000f13"),
            SubjectKind = "PunchCorrection",
            ApprovalRouteId = Guid.Parse("0199c000-0000-7000-8000-000000000f14"),
            RouteVersion = 3,
            Cause = "Opened",
            RouteJson = $$"""{"levels":[{"level":1,"route":"DirectManager","assignee":"DirectManager","employeeId":"{{ManagerAbove.Value:D}}","userId":null}]}""",
            RecordedAtUtc = new DateTime(2027, 5, 6, 15, 0, 0, 125, DateTimeKind.Utc),
            ActorKind = "System",
        };

        var record = RequestsAccess.Record(snapshot);

        record.Id.ShouldBe(snapshot.Id.ToString("D"));
        Names(record).ShouldBe(
        [
            "subjectModule", "subjectType", "subjectId", "flowInstanceId", "subjectKind", "approvalRouteId", "routeVersion", "revision", "cause",
            "causeEffectiveDate", "causeMessageWithheld", "routeWithheld", "recordedAt", "actorKind", "actorWithheld",
        ]);
        record.Fields.Count.ShouldBe(typeof(ApprovalRouteSnapshotRecord).GetProperties().Length - excluded.Length + 3, "every column but the excluded ones, plus three marks");
        (Text(record, "flowInstanceId"), Number(record, "routeVersion"), Number(record, "revision"), Text(record, "cause"))
            .ShouldBe(("0199c000-0000-7000-8000-000000000f13", 3L, 0L, "Opened"));
        (Text(record, "causeEffectiveDate"), Flag(record, "causeMessageWithheld"), Flag(record, "routeWithheld")).ShouldBe((null, false, true));
        (Text(record, "recordedAt"), Text(record, "actorKind"), Flag(record, "actorWithheld")).ShouldBe(("2027-05-06T15:00:00.125Z", "System", false));
        Never(record, Tenant.Value, ManagerAbove.Value);

        // Review 5093276755: a later revision with the columns of its cause and users of its actor. CK_ApprovalRouteSnapshot_Actor rejects those users in
        // the database today; the access withholds them all the same (defence in depth), and the message of the cause too, and delivers only its date.
        var causeMessage = Guid.Parse("0199c000-0000-7000-8000-000000000f15");
        var revised = new ApprovalRouteSnapshotRecord
        {
            Id = Guid.Parse("0199c000-0000-7000-8000-000000000f16"),
            TenantId = Tenant,
            SubjectModule = snapshot.SubjectModule,
            SubjectType = snapshot.SubjectType,
            SubjectId = snapshot.SubjectId,
            FlowInstanceId = snapshot.FlowInstanceId,
            SubjectKind = snapshot.SubjectKind,
            ApprovalRouteId = snapshot.ApprovalRouteId,
            RouteVersion = snapshot.RouteVersion,
            Revision = 1,
            Cause = "ManagerChanged",
            CauseMessageId = causeMessage,
            CauseEffectiveDate = new DateOnly(2027, 5, 7),
            ActorUserId = Hr,
            OnBehalfOfUserId = BrunoUser,
            RouteJson = snapshot.RouteJson,
            RecordedAtUtc = new DateTime(2027, 5, 7, 16, 0, 0, DateTimeKind.Utc),
            ActorKind = "System",
        };

        var later = RequestsAccess.Record(revised);

        (Number(later, "revision"), Text(later, "cause")).ShouldBe((1L, "ManagerChanged"));
        (Text(later, "causeEffectiveDate"), Flag(later, "causeMessageWithheld"), Flag(later, "routeWithheld")).ShouldBe(("2027-05-07", true, true));
        Flag(later, "actorWithheld").ShouldBe(true);
        Never(later, Tenant.Value, ManagerAbove.Value, causeMessage, Hr.Value, BrunoUser.Value);
    }

    [Fact]
    public void PRV_018_SEC_002_the_access_to_frozen_routes_delivers_an_instance_only_when_its_steps_are_of_the_titular_and_its_revisions_of_their_subject()
    {
        // Recommendation of the authorized assistant (comment 8205878449): the instance alone is not trusted; a disagreement is not left out in silence.
        var first = Guid.Parse("0199c000-0000-7000-8000-000000000f21");
        var second = Guid.Parse("0199c000-0000-7000-8000-000000000f22");
        var mine = new ApprovalRouteSnapshotHandler.InstanceSubject("TimeTracking", "PunchCorrection", Guid.Parse("0199c000-0000-7000-8000-000000000f23"));
        var hers = mine with { Id = Guid.Parse("0199c000-0000-7000-8000-000000000f24") };
        ApprovalRouteSnapshotHandler.InstanceRow Step(Guid flow, ApprovalRouteSnapshotHandler.InstanceSubject subject, EmployeeId employee) => new(flow, subject, employee);
        ApprovalRouteSnapshotHandler.InstanceRow Revision(Guid flow, ApprovalRouteSnapshotHandler.InstanceSubject subject) => new(flow, subject, null);

        ApprovalRouteSnapshotHandler.Coherent(Ana, [Step(first, mine, Ana), Step(first, mine, Ana)], [Revision(first, mine), Revision(first, mine)])
            .ShouldBeTrue("control: two steps and two revisions of the instance, all of Ana's subject");
        ApprovalRouteSnapshotHandler.Coherent(Ana, [Step(first, mine, Ana), Step(second, hers, Ana)], [Revision(first, mine), Revision(second, hers)])
            .ShouldBeTrue("control: two instances, each of its own subject");
        ApprovalRouteSnapshotHandler.Coherent(Ana, [Step(first, mine, Ana)], [Revision(first, mine), Revision(first, hers)])
            .ShouldBeFalse("a revision of the instance with another subject of the tenant");
        ApprovalRouteSnapshotHandler.Coherent(Ana, [Step(first, mine, Ana), Step(first, hers, Ana)], [Revision(first, mine)])
            .ShouldBeFalse("two subjects in one instance");
        ApprovalRouteSnapshotHandler.Coherent(Ana, [Step(first, mine, Ana), Step(first, mine, Bruno)], [Revision(first, mine)])
            .ShouldBeFalse("a step of the instance of another worker");
        ApprovalRouteSnapshotHandler.Coherent(Ana, [Step(first, mine, Ana)], [Revision(second, hers)])
            .ShouldBeFalse("a revision of an instance without a step of the titular");
        mine.ShouldNotBe(mine with { Module = "Requests" }, "the module is part of the subject");
        mine.ShouldNotBe(mine with { Type = "Request" }, "and the type too");
    }

    // None of the ids appears in any value of the record.
    private static void Never(PersonalDataRecord record, params Guid[] ids)
    {
        foreach (var id in ids)
        {
            Values(record).ShouldNotContain(id.ToString("D"));
        }
    }

    private static List<string> Names(PersonalDataRecord record) => [.. record.Fields.Keys];

    private static string? Text(PersonalDataRecord record, string field) => (string?)record.Fields[field].Written;

    private static long? Number(PersonalDataRecord record, string field) => (long?)record.Fields[field].Written;

    private static bool? Flag(PersonalDataRecord record, string field) => (bool?)record.Fields[field].Written;

    private static List<string> Values(PersonalDataRecord record) =>
        [.. record.Fields.Values.Select(static value => Convert.ToString(value.Written, CultureInfo.InvariantCulture) ?? string.Empty)];
}
