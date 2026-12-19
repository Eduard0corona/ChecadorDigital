using System.Globalization;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests.Persistence;
using Jornada.Modules.Requests.Retention;
using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each request and each event of a request of <c>req</c> (BLK-F1-033 part 33i-1e-4; 08 §4.10, "Solicitudes"):
/// the exact fields, in order, which are every column of the row but the excluded ones plus their marks (the reflection of the entity says so); who filed,
/// created or changed a request and who acted in an event, or on whose behalf, only when it was a user of the titular; never its route, the manager whose
/// delegate decided nor what an act carries, each said by its mark, except the code of the reason of a revocation in its exact shape (BLK-F2-004 part
/// 4e-2b); and a route or what an act carries that do not read as JSON fail closed, without an id in the message.
/// </summary>
public sealed class RequestAccessTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a036"));

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000002a1"));

    private static readonly UserId AnaUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000002a2"));

    private static readonly UserId AnaOldUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000002a3"));

    private static readonly EmployeeId Manager = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000002b1"));

    private static readonly UserId ManagerUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000002b2"));

    private static readonly UserId DelegateUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000002b3"));

    private static readonly UserId Hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000002c1"));

    private static readonly Guid ClientKey = Guid.Parse("0199c000-0000-7000-8000-0000000002d1");

    private static readonly IReadOnlyCollection<UserId> AnaUsers = [AnaOldUser, AnaUser];

    // Of a request: its id (the id of the record), the tenant, the worker (the package names them), its route (said by its mark) and its version.
    private static readonly string[] RequestExcluded =
    [
        nameof(RequestRecord.Id), nameof(RequestRecord.TenantId), nameof(RequestRecord.EmployeeId), nameof(RequestRecord.RouteSnapshotJson),
        nameof(RequestRecord.RowVersion),
    ];

    private static readonly string[] RequestMarks = ["requesterWithheld", "routeWithheld", "createdByWithheld", "updatedByWithheld"];

    // Of an event: its id, the tenant, the manager whose delegate decided and what the act carries (each said by its mark).
    private static readonly string[] EventExcluded =
    [
        nameof(RequestEventRecord.Id), nameof(RequestEventRecord.TenantId), nameof(RequestEventRecord.DelegatedFromEmployeeId),
        nameof(RequestEventRecord.PayloadJson),
    ];

    private static readonly string[] EventAdded = ["delegatedFromWithheld", "payloadWithheld", "reasonCode", "titularActed", "actorWithheld", "onBehalfOfWithheld"];

    // A route of two levels, as part 4i may freeze it: it names who decides (the manager and HR), so it is withheld whole.
    private static readonly string Route =
        $$"""[{"level":1,"assigneeKind":"DirectManager","employeeId":"{{Manager.Value:D}}"},{"level":2,"assigneeKind":"SpecificUser","userId":"{{Hr.Value:D}}"}]""";

    [Fact]
    public void PRV_018_a_request_the_titular_filed_delivers_its_columns_her_user_and_her_key_and_withholds_its_route_and_who_else_changed_it()
    {
        var request = Filed();

        var record = RequestsAccess.Record(request, AnaUsers);

        record.Id.ShouldBe(request.Id.ToString("D"));
        Names(record).ShouldBe(
        [
            "requestType", "origin", "requesterUserId", "requesterWithheld", "clientRequestId", "status", "effectiveFrom", "effectiveTo", "submittedAt",
            "resolvedAt", "expiresAt", "currentLevel", "routeWithheld", "reasonCode", "noteId", "createdAt", "createdByUserId", "createdByWithheld",
            "updatedAt", "updatedByUserId", "updatedByWithheld",
        ]);
        record.Fields.Count.ShouldBe(
            typeof(RequestRecord).GetProperties().Length - RequestExcluded.Length + RequestMarks.Length,
            "every column of the request but the excluded ones, plus the marks of what is withheld");
        foreach (var excluded in RequestExcluded)
        {
            typeof(RequestRecord).GetProperty(excluded).ShouldNotBeNull(excluded);
        }

        (Text(record, "requestType"), Text(record, "origin"), Text(record, "status")).ShouldBe(("Vacation", "Employee", "Approved"));
        (Text(record, "requesterUserId"), Flag(record, "requesterWithheld"), Text(record, "clientRequestId"))
            .ShouldBe((AnaUser.Value.ToString("D"), false, ClientKey.ToString("D")), "she filed it, from her client");
        (Text(record, "effectiveFrom"), Text(record, "effectiveTo")).ShouldBe(("2027-07-05", "2027-07-09"));
        (Text(record, "submittedAt"), Text(record, "resolvedAt"), Text(record, "expiresAt"))
            .ShouldBe(("2027-06-01T15:00:00.250Z", "2027-06-03T17:30:00.123Z", "2027-06-04T15:00:00.000Z"));
        (Number(record, "currentLevel"), Flag(record, "routeWithheld")).ShouldBe((2L, true), "the level is hers; the route names who decides");
        (Text(record, "reasonCode"), Text(record, "noteId")).ShouldBe(("FamilyTrip", request.NoteId!.Value.ToString("D")));
        (Text(record, "createdAt"), Text(record, "createdByUserId"), Flag(record, "createdByWithheld"))
            .ShouldBe(("2027-06-01T15:00:00.250Z", AnaUser.Value.ToString("D"), false), "she created it");
        (Text(record, "updatedAt"), Text(record, "updatedByUserId"), Flag(record, "updatedByWithheld"))
            .ShouldBe(("2027-06-03T17:30:00.123Z", null, true), "her manager approved it last");
        Never(record, Tenant.Value, Ana.Value, Manager.Value, ManagerUser.Value, Hr.Value);
        Values(record).ShouldNotContain(value => value.Contains("assigneeKind", StringComparison.Ordinal), "nothing of the route");
    }

    [Fact]
    public void PRV_018_a_request_HR_filed_for_the_titular_withholds_who_filed_it_and_the_key_of_their_client_and_a_request_without_route_withholds_nothing_of_it()
    {
        var request = Filed();
        (request.Origin, request.RequesterUserId, request.CreatedByUserId) = ("Hr", Hr, Hr);
        (request.Status, request.ResolvedAtUtc, request.CurrentLevel, request.RouteSnapshotJson) = ("Pending", null, 1, "[]");
        (request.UpdatedAtUtc, request.UpdatedByUserId) = (null, null);

        var record = RequestsAccess.Record(request, AnaUsers);

        (Text(record, "origin"), Text(record, "requesterUserId"), Flag(record, "requesterWithheld"), Text(record, "clientRequestId"))
            .ShouldBe(("Hr", null, true, null), "HR filed it from their client: both are their act");
        (Text(record, "createdByUserId"), Flag(record, "createdByWithheld")).ShouldBe((null, true));
        (Text(record, "updatedAt"), Text(record, "updatedByUserId"), Flag(record, "updatedByWithheld")).ShouldBe((null, null, false), "nothing to withhold");
        (Text(record, "status"), Text(record, "resolvedAt"), Number(record, "currentLevel")).ShouldBe(("Pending", null, 1L));
        Flag(record, "routeWithheld").ShouldBe(false, "a request without a route keeps the empty array (BLK-F2-004 SUPUESTO 70)");
        Never(record, Hr.Value, ClientKey, Manager.Value);
    }

    [Fact]
    public void PRV_018_a_request_whose_creator_and_changer_are_unknown_withholds_nothing_of_them_and_a_route_of_another_shape_is_withheld()
    {
        var request = Filed();
        (request.ClientRequestId, request.CreatedByUserId, request.UpdatedByUserId, request.RouteSnapshotJson) = (null, null, null, """{"levels":[]}""");

        var record = RequestsAccess.Record(request, AnaUsers);

        (Text(record, "clientRequestId"), Flag(record, "requesterWithheld")).ShouldBe((null, false));
        (Flag(record, "createdByWithheld"), Flag(record, "updatedByWithheld")).ShouldBe((false, false));
        Flag(record, "routeWithheld").ShouldBe(true, "only the empty array says there was no route; anything else is withheld whole");
    }

    [Theory]
    [InlineData("")]
    [InlineData("[")]
    [InlineData("[1,]")]
    [InlineData("/* level */ []")]
    [InlineData("""[{"level":1,"level":2}]""")]
    [InlineData("[] []")]
    public void PRV_018_a_route_that_does_not_read_as_JSON_fails_closed_without_an_id(string route)
    {
        var request = Filed();
        request.RouteSnapshotJson = route;

        var refused = Should.Throw<InvalidOperationException>(() => RequestsAccess.Record(request, AnaUsers));

        refused.Message.ShouldContain("does not read as JSON");
        foreach (var id in new[] { request.Id, Ana.Value, AnaUser.Value, Tenant.Value })
        {
            refused.Message.ShouldNotContain(id.ToString("D"));
        }
    }

    [Fact]
    public void PRV_018_an_event_the_titular_recorded_delivers_its_columns_and_her_user()
    {
        var submitted = Event();

        var record = RequestsAccess.Record(submitted, AnaUsers);

        record.Id.ShouldBe(submitted.Id.ToString("D"));
        Names(record).ShouldBe(
        [
            "requestId", "eventType", "fromStatus", "toStatus", "level", "delegatedFromWithheld", "payloadWithheld", "reasonCode", "noteId", "recordedAt",
            "actorKind", "titularActed", "actorUserId", "actorWithheld", "onBehalfOfUserId", "onBehalfOfWithheld",
        ]);
        record.Fields.Count.ShouldBe(
            typeof(RequestEventRecord).GetProperties().Length - EventExcluded.Length + EventAdded.Length,
            "every column of the event but the excluded ones, plus the reason of a revocation, whether the titular acted and the marks of what is withheld");
        foreach (var excluded in EventExcluded)
        {
            typeof(RequestEventRecord).GetProperty(excluded).ShouldNotBeNull(excluded);
        }

        (Text(record, "requestId"), Text(record, "eventType"), Text(record, "fromStatus"), Text(record, "toStatus"))
            .ShouldBe((submitted.RequestId.ToString("D"), "Submitted", null, "Pending"));
        (Text(record, "level"), Flag(record, "delegatedFromWithheld"), Flag(record, "payloadWithheld"), Text(record, "noteId")).ShouldBe((null, false, false, null));
        Text(record, "reasonCode").ShouldBeNull("only a revocation has one");
        (Text(record, "recordedAt"), Text(record, "actorKind"), Flag(record, "titularActed")).ShouldBe(("2027-06-01T15:00:00.250Z", "User", true));
        (Text(record, "actorUserId"), Flag(record, "actorWithheld"), Text(record, "onBehalfOfUserId"), Flag(record, "onBehalfOfWithheld"))
            .ShouldBe((AnaOldUser.Value.ToString("D"), false, null, false), "her user of then, still hers");
        Never(record, Tenant.Value, Ana.Value);
    }

    [Fact]
    public void PRV_018_an_event_a_delegate_decided_withholds_the_delegate_the_manager_on_whose_behalf_and_by_whose_delegation_and_what_it_carries()
    {
        var approved = Event();
        (approved.EventType, approved.FromStatus, approved.ToStatus, approved.Level) = ("LevelApproved", "Pending", "Pending", 1);
        (approved.ActorUserId, approved.OnBehalfOfUserId, approved.DelegatedFromEmployeeId) = (DelegateUser, ManagerUser, Manager);
        (approved.PayloadJson, approved.NoteId) = ($$"""{"approvedBy":"{{ManagerUser.Value:D}}","authorizedArrivalLocal":"09:30"}""", Guid.CreateVersion7());

        var record = RequestsAccess.Record(approved, AnaUsers);

        (Text(record, "eventType"), Text(record, "fromStatus"), Text(record, "toStatus"), Number(record, "level")).ShouldBe(("LevelApproved", "Pending", "Pending", 1L));
        (Flag(record, "titularActed"), Text(record, "actorUserId"), Flag(record, "actorWithheld")).ShouldBe((false, null, true));
        (Text(record, "onBehalfOfUserId"), Flag(record, "onBehalfOfWithheld"), Flag(record, "delegatedFromWithheld")).ShouldBe((null, true, true));
        Flag(record, "payloadWithheld").ShouldBe(true, "what the act carries is of its subtype");
        Text(record, "noteId").ShouldBe(approved.NoteId!.Value.ToString("D"), "the comment is a note, which its own handler delivers or withholds");
        Never(record, DelegateUser.Value, ManagerUser.Value, Manager.Value);
        Values(record).ShouldNotContain(value => value.Contains("09:30", StringComparison.Ordinal));
    }

    [Fact]
    public void PRV_018_an_event_HR_recorded_on_behalf_of_the_titular_delivers_her_user_and_withholds_HR_and_one_of_the_system_withholds_nothing()
    {
        var filed = Event();
        (filed.ActorUserId, filed.OnBehalfOfUserId) = (Hr, AnaUser);
        var onBehalf = RequestsAccess.Record(filed, AnaUsers);
        (Flag(onBehalf, "titularActed"), Text(onBehalf, "actorUserId"), Flag(onBehalf, "actorWithheld")).ShouldBe((false, null, true));
        (Text(onBehalf, "onBehalfOfUserId"), Flag(onBehalf, "onBehalfOfWithheld")).ShouldBe((AnaUser.Value.ToString("D"), false));
        Never(onBehalf, Hr.Value);

        var expired = Event();
        (expired.EventType, expired.FromStatus, expired.ToStatus, expired.ActorKind, expired.ActorUserId) = ("Expired", "Pending", "Expired", "System", null);
        var system = RequestsAccess.Record(expired, AnaUsers);
        (Text(system, "actorKind"), Flag(system, "titularActed"), Text(system, "actorUserId"), Flag(system, "actorWithheld")).ShouldBe(("System", false, null, false));
        (Flag(system, "onBehalfOfWithheld"), Flag(system, "delegatedFromWithheld"), Flag(system, "payloadWithheld")).ShouldBe((false, false, false));
    }

    [Fact]
    public void PRV_018_a_revocation_delivers_the_code_of_its_reason_and_withholds_nothing_when_it_carries_exactly_that()
    {
        var revoked = Revoked("""{"reasonCode":"OperationalNeed"}""");

        var record = RequestsAccess.Record(revoked, AnaUsers);

        (Text(record, "eventType"), Text(record, "fromStatus"), Text(record, "toStatus")).ShouldBe(("Revoked", "Approved", "Cancelled"));
        (Text(record, "reasonCode"), Flag(record, "payloadWithheld")).ShouldBe(("OperationalNeed", false), "why HR took her permission away is hers");
        (Flag(record, "titularActed"), Text(record, "actorUserId"), Flag(record, "actorWithheld")).ShouldBe((false, null, true), "HR stays withheld");
        Never(record, Hr.Value);
    }

    [Theory]
    [InlineData("Revoked", """{"reasonCode":"OperationalNeed","authorizedArrivalLocal":"09:30"}""")]
    [InlineData("Revoked", """{"reasonCode":"Se necesita en la línea 3"}""")]
    [InlineData("Revoked", """{"reasonCode":["OperationalNeed"]}""")]
    [InlineData("Revoked", """["OperationalNeed"]""")]
    [InlineData("Approved", """{"reasonCode":"OperationalNeed"}""")]
    public void PRV_018_any_other_payload_of_an_event_stays_withheld_without_a_reason(string eventType, string payload)
    {
        var other = Revoked(payload);
        other.EventType = eventType;

        var record = RequestsAccess.Record(other, AnaUsers);

        (Text(record, "reasonCode"), Flag(record, "payloadWithheld")).ShouldBe((null, true));
        Values(record).ShouldNotContain(value => value.Contains("09:30", StringComparison.Ordinal) || value.Contains("línea", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("""{"reasonCode":"OperationalNeed","reasonCode":"Other"}""")]
    [InlineData("""{"authorizedArrivalLocal":"09:30","authorizedArrivalLocal":"10:00"}""")]
    [InlineData("""{"a":1,}""")]
    public void PRV_018_what_an_act_carries_that_does_not_read_as_JSON_fails_closed_without_an_id(string payload)
    {
        var approved = Event();
        (approved.EventType, approved.FromStatus, approved.ToStatus, approved.Level, approved.ActorUserId) = ("Approved", "Pending", "Approved", 1, ManagerUser);
        approved.PayloadJson = payload;

        var refused = Should.Throw<InvalidOperationException>(() => RequestsAccess.Record(approved, AnaUsers));

        refused.Message.ShouldContain("does not read as JSON");
        foreach (var id in new[] { approved.Id, approved.RequestId, ManagerUser.Value, Tenant.Value })
        {
            refused.Message.ShouldNotContain(id.ToString("D"));
        }
    }

    // HR revoked Ana's approved permission (BLK-F2-004 part 4e-2b).
    private static RequestEventRecord Revoked(string payload)
    {
        var revoked = Event();
        (revoked.EventType, revoked.FromStatus, revoked.ToStatus, revoked.ActorUserId, revoked.PayloadJson) = ("Revoked", "Approved", "Cancelled", Hr, payload);
        return revoked;
    }

    // Ana's vacation, filed by her from her client, approved by her manager at the second level.
    private static RequestRecord Filed() => new()
    {
        Id = Guid.Parse("0199c000-0000-7000-8000-000000000f01"),
        TenantId = Tenant,
        RequestType = "Vacation",
        EmployeeId = Ana,
        RequesterUserId = AnaUser,
        Origin = "Employee",
        ClientRequestId = ClientKey,
        Status = "Approved",
        EffectiveFrom = new DateOnly(2027, 7, 5),
        EffectiveTo = new DateOnly(2027, 7, 9),
        SubmittedAtUtc = new DateTime(2027, 6, 1, 15, 0, 0, 250, DateTimeKind.Utc),
        ResolvedAtUtc = new DateTime(2027, 6, 3, 17, 30, 0, 123, DateTimeKind.Utc),
        ExpiresAtUtc = new DateTime(2027, 6, 4, 15, 0, 0, DateTimeKind.Utc),
        CurrentLevel = 2,
        RouteSnapshotJson = Route,
        ReasonCode = "FamilyTrip",
        NoteId = Guid.Parse("0199c000-0000-7000-8000-000000000f02"),
        CreatedAtUtc = new DateTime(2027, 6, 1, 15, 0, 0, 250, DateTimeKind.Utc),
        CreatedByUserId = AnaUser,
        UpdatedAtUtc = new DateTime(2027, 6, 3, 17, 30, 0, 123, DateTimeKind.Utc),
        UpdatedByUserId = ManagerUser,
        RowVersion = [0, 0, 0, 0, 0, 0, 0x07, 0xd2],
    };

    // Its submission, by Ana with the user she had then.
    private static RequestEventRecord Event() => new()
    {
        Id = Guid.Parse("0199c000-0000-7000-8000-000000000f03"),
        TenantId = Tenant,
        RequestId = Guid.Parse("0199c000-0000-7000-8000-000000000f01"),
        EventType = "Submitted",
        FromStatus = null,
        ToStatus = "Pending",
        RecordedAtUtc = new DateTime(2027, 6, 1, 15, 0, 0, 250, DateTimeKind.Utc),
        ActorUserId = AnaOldUser,
        ActorKind = "User",
    };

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
