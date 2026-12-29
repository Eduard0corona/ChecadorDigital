using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Dpa;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;

namespace Jornada.IntegrationTests.Tst050;

/// <summary>
/// How the suites of TST-050 call one operation: its body, what its ids name (created in a tenant, wherever the operation takes them: path, query or
/// body), and whether it ends the session of the caller. Every operation of the document needs one (<see cref="OperationFixtures.All"/>): a new endpoint
/// without it breaks the coverage, so CI fails until someone says how to call it.
/// </summary>
internal sealed record OperationFixture
{
    /// <summary>The body for a caller in a tenant, with the ids that <see cref="Seed"/> created; none by default.</summary>
    public Func<Guid, IReadOnlyDictionary<string, string>, object?>? Body { get; init; }

    /// <summary>
    /// For an operation whose body takes ids that exclude one another (an assignment names a template or a rotation, never both: 06
    /// <c>CK_ScheduleAssignment_Schedule</c>, BLK-F2-003 part 3e): the other bodies, each with the ids of its own case. The isolation suite sends
    /// <see cref="Body"/> and each of these, and an id of the body is carried when one of them carries it; the matrix of roles sends <see cref="Body"/>.
    /// </summary>
    public IReadOnlyList<Func<Guid, IReadOnlyDictionary<string, string>, object?>> OtherBodies { get; init; } = [];

    /// <summary>
    /// The headers of each call, from the ids that <see cref="Seed"/> created (and the other values it returned, such as the <c>etag</c> of a resource for
    /// <c>If-Match</c>); none by default. Called once per request, so a key of idempotency is fresh every time.
    /// </summary>
    public Func<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>>? Headers { get; init; }

    /// <summary>
    /// The parameters of the query that are not ids, from the values that <see cref="Seed"/> returned (the <c>token</c> of a download link); none by
    /// default.
    /// </summary>
    public Func<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>>? Query { get; init; }

    /// <summary>Creates, in a tenant, what the ids of the operation name, and returns their values by the name of the parameter or property.</summary>
    public Func<TestDatabase, TenantId, Task<IReadOnlyDictionary<string, string>>>? Seed { get; init; }

    /// <summary>Whether calling it ends the session of the caller (it runs after the others).</summary>
    public bool EndsSession { get; init; }

    /// <summary>
    /// Whether its ids name tenants of the person rather than data of a tenant: a person who belongs to both tenants may legitimately use the other one
    /// (switch to it), so the isolation suite calls it as a person of the tenant of the token only.
    /// </summary>
    public bool NamesTenantsOfThePerson { get; init; }

    /// <summary>
    /// For an operation whose ids are keys the client mints rather than references to something that exists (the <c>clientPunchId</c> of a punch,
    /// RN-023): records, in a tenant, a resource under the keys it is given. <see cref="Seed"/> then returns fresh keys, and the isolation suite checks
    /// that a key another tenant already used is free in the tenant of the token: neither the resource of the other tenant (200 with its data) nor a
    /// conflict that would reveal it exists (409), but a new resource.
    /// </summary>
    public Func<TestDatabase, TenantId, IReadOnlyDictionary<string, string>, Task>? MintedIn { get; init; }

    /// <summary>
    /// Whether the isolation suite calls it as a worker hired in each tenant of the caller (a labour relation and an adscription in force, linked to the
    /// membership): an operation that only a worker completes (a punch, RF-ADM-015 CA1 and RF-MAR-001 CA3) answers 409 to anyone else, and the suite
    /// needs a success with the ids of the own tenant. The matrix of roles does not need it: a 409 already went through the authorization.
    /// </summary>
    public bool CallerIsAWorker { get; init; }

    /// <summary>
    /// For an operation on the own records of the caller only (<c>S</c> for every role that holds it, such as the receipt of a punch): creates, in a tenant,
    /// what the ids name for the worker the caller is there (<see cref="CallerIsAWorker"/>), so the isolation suite gets a success with the ids of the own
    /// tenant. The isolation suite uses it instead of <see cref="Seed"/>, which the matrix of roles still uses.
    /// </summary>
    public Func<TestDatabase, TenantId, Guid, Task<IReadOnlyDictionary<string, string>>>? SeedOwned { get; init; }

    /// <summary>
    /// Whether its ids name data of the platform, without a tenant (the regulatory catalogue of <c>plat</c>, 06 §4.2): the isolation between tenants of
    /// SEC-003 does not apply (the same row is everybody's), and only the platform may call it (SEC-028), which the suite checks instead.
    /// </summary>
    public bool PlatformData { get; init; }
}

/// <summary>The fixtures of every operation of the document of the host of TST-050: the real ones (openapi/v1.json) and those of example.</summary>
internal static class OperationFixtures
{
    /// <summary>The key of the download links of the host of the suite (<c>Tst050Tests</c>), so a fixture signs the token of the file it creates.</summary>
    public static readonly string DownloadLinkKey = Convert.ToBase64String(Enumerable.Range(7, DownloadLinkTokens.MinKeyLength).Select(static b => (byte)b).ToArray());

    /// <summary>The summary of the worker by week over four weeks of a past November (<c>GET /me/summary</c> and its alias).</summary>
    private static readonly IReadOnlyDictionary<string, string> MySummaryQuery =
        new Dictionary<string, string>(StringComparer.Ordinal) { ["granularity"] = "week", ["from"] = "2026-11-02", ["to"] = "2026-11-29" };

    /// <summary>A day of that November (<c>GET /me/workdays/{workdayDate}</c> and <c>GET /employees/{employeeId}/workdays/{workdayDate}</c>).</summary>
    private const string WorkdayDate = "2026-11-10";

    /// <summary>The workdays of a past November (<c>GET /me/workdays</c> and <c>GET /employees/{employeeId}/workdays</c>).</summary>
    private static readonly IReadOnlyDictionary<string, string> WorkdaysQuery =
        new Dictionary<string, string>(StringComparer.Ordinal) { ["from"] = "2026-11-01", ["to"] = "2026-11-30" };

    public static IReadOnlyDictionary<string, OperationFixture> All { get; } = new Dictionary<string, OperationFixture>(StringComparer.Ordinal)
    {
        // API-BFF and API-Session (BLK-F0-006).
        ["Bff_Login"] = new(),
        ["Bff_Logout"] = new() { EndsSession = true },
        ["Bff_GetSession"] = new(),
        ["Bff_SwitchTenant"] = new()
        {
            Seed = static (_, tenant) => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>(StringComparer.Ordinal) { ["tenantId"] = tenant.ToString() }),
            Body = static (_, ids) => new { tenantId = ids["tenantId"], returnUrl = "/" },
            NamesTenantsOfThePerson = true,
        },
        ["Me_GetSession"] = new(),
        ["Me_GetTenants"] = new(),

        // API-Punches, the online punch (BLK-F1-006): the key of idempotency is minted by the client, unique per tenant. The key of another tenant is
        // seeded as a provisional row of the walking skeleton (BLK-F0-012), which the schema keeps until the contract phase.
        ["Punches_Create"] = new()
        {
            Seed = static (_, _) => Task.FromResult<IReadOnlyDictionary<string, string>>(
                new Dictionary<string, string>(StringComparer.Ordinal) { [ClientPunchId] = Guid.CreateVersion7().ToString() }),
            Body = static (_, ids) => WebPunch(ids.TryGetValue(ClientPunchId, out var key) ? key : Guid.CreateVersion7().ToString()),
            MintedIn = static async (database, tenant, ids) =>
                await TestDatabase.AddPunchAsync(database.ConnectionString, tenant, Guid.CreateVersion7(), Guid.Parse(ids[ClientPunchId])),
            CallerIsAWorker = true,
        },
        ["Punches_ListMine"] = new(),

        // API-Punches, the reads of one punch (BLK-F1-006 part 6f-2): a canonical punch with its view and its entry of the chain. The receipt is of the own
        // punches only (07 §2.3: S), so the isolation suite records one of the caller.
        ["Punches_Get"] = new() { Seed = static (database, tenant) => CanonicalPunchAsync(database, tenant) },

        // The search (part 6f-3): its worker and its work site are ids of the query.
        ["Punches_List"] = new() { Seed = static (database, tenant) => CanonicalPunchAsync(database, tenant) },
        ["Punches_GetReceipt"] = new()
        {
            Seed = static (database, tenant) => CanonicalPunchAsync(database, tenant),
            SeedOwned = static (database, tenant, employee) => OwnPunchAsync(database, tenant, employee),
            CallerIsAWorker = true,
        },

        // API-Punches, the notes of the worker (part 6h-1, D30): a note goes on an own punch only, so the isolation suite records one of the caller; each
        // call is a new note, with a fresh key. The reads follow Punch.View, as the detail.
        ["PunchAnnotations_Create"] = new()
        {
            Seed = static (database, tenant) => CanonicalPunchAsync(database, tenant),
            SeedOwned = static (database, tenant, employee) => OwnPunchAsync(database, tenant, employee),
            Body = static (_, _) => new { text = "Nota de TST-050." },
            Headers = static _ => Idempotent(),
            CallerIsAWorker = true,
        },
        ["PunchAnnotations_List"] = new() { Seed = static (database, tenant) => CanonicalPunchAsync(database, tenant) },

        // API-PunchReviews (BLK-F1-018 part 18c-1): a decision applies once (RN-180), so it repeats the same key for the same ids and the second credential
        // gets the first answer again (07 §1.4). A validation needs a punch "en revisión"; a reopening, a valid one.
        ["PunchReviews_Validate"] = new()
        {
            Seed = static (database, tenant) => CanonicalPunchAsync(database, tenant, "UnderReview"),
            Body = static (_, _) => new { comment = "Revisado en TST-050." },
            Headers = static ids => SameKey("PunchReviews_Validate", ids),
        },
        ["PunchReviews_Reopen"] = new()
        {
            Seed = static (database, tenant) => CanonicalPunchAsync(database, tenant),
            Body = static (_, _) => new { reason = "Reabierto en TST-050." },
            Headers = static ids => SameKey("PunchReviews_Reopen", ids),
        },

        // The shortcut of the inbox (BLK-F1-019 part 19f-2): the invalidation of a punch "en revisión", with its reason. Each call takes a fresh key, as the
        // proposal of the employer: HR and the administrator replace the open one (RN-160), and whoever cannot gets CorrectionAlreadyOpen, past the authorization.
        ["PunchReviews_RequestInvalidation"] = new()
        {
            Seed = static (database, tenant) => CanonicalPunchAsync(database, tenant, "UnderReview"),
            Body = static (_, _) => new { reasonCode = "Other", reasonText = "Invalidación de TST-050." },
            Headers = static _ => Idempotent(),
        },

        // The review inbox (part 18c-2): its work site is an id of the query; a punch "en revisión" so the inbox has an item.
        ["PunchReviews_List"] = new() { Seed = static (database, tenant) => CanonicalPunchAsync(database, tenant, "UnderReview") },

        // The validation in batch (part 18c-3): its punches are ids of the body. Each call answers 200 with a result per punch (the second credential finds it
        // valid already, InvalidStateTransition), so each takes a fresh key; an id of another tenant makes the whole batch not found.
        ["PunchReviews_ValidateBatch"] = new()
        {
            Seed = static (database, tenant) => PunchesToValidateAsync(database, tenant),
            Body = static (_, ids) => new { punchIds = new[] { ids[PunchIds] } },
            Headers = static _ => Idempotent(),
        },

        // API-Corrections (BLK-F1-019 part 19c-1): the simulation of a correction saves nothing, so it takes no key. Its worker and its punch are ids of the
        // body: the invalidation of the canonical punch of the workday of 15-jan-2027.
        ["Corrections_Simulate"] = new()
        {
            Seed = static (database, tenant) => CorrectionTargetAsync(database, tenant),
            Body = static (_, ids) => new { employeeId = ids["employeeId"], workdayDate = "2027-01-15", kind = "InvalidatePunch", targetPunchId = ids["targetPunchId"] },
        },

        // The proposal of the employer (part 19c-2): the same invalidation with its reason. Each call takes a fresh key: HR and the administrator replace
        // the open one (RN-160), and whoever cannot replace it gets CorrectionAlreadyOpen, which is past the authorization.
        ["Corrections_Create"] = new()
        {
            Seed = static (database, tenant) => CorrectionTargetAsync(database, tenant),
            Body = static (_, ids) => new
            {
                employeeId = ids["employeeId"],
                workdayDate = "2027-01-15",
                kind = "InvalidatePunch",
                targetPunchId = ids["targetPunchId"],
                reasonCode = "ForgotToPunch",
                reasonText = "Propuesta de TST-050.",
            },
            Headers = static _ => Idempotent(),
        },

        // The answers (parts 19d and 19e) apply once, so each repeats the same key for the same ids and the second credential gets the first answer again (07 §1.4).
        // Only its worker rejects a proposal (Correction.RespondOwn), so the isolation suite records one of the caller; HR withdraws one the worker rejected.
        ["Corrections_Reject"] = new()
        {
            Seed = static (database, tenant) => CorrectionAsync(database, tenant, "PendingEmployee"),
            SeedOwned = static (database, tenant, employee) => OwnCorrectionAsync(database, tenant, employee),
            Body = static (_, _) => new { comment = "Rechazada en TST-050." },
            Headers = static ids => SameKey("Corrections_Reject", ids),
            CallerIsAWorker = true,
        },
        ["Corrections_Accept"] = new()
        {
            Seed = static (database, tenant) => CorrectionAsync(database, tenant, "PendingEmployee"),
            SeedOwned = static (database, tenant, employee) => OwnCorrectionAsync(database, tenant, employee),
            Body = static (_, ids) => new { contentSha256 = SeededContent(ids["correctionId"]) },
            Headers = static ids => SameKey("Corrections_Accept", ids),
            CallerIsAWorker = true,
        },
        // The detail (part 19i-1): its correction is the id of the path, as the detail of a punch.
        ["Corrections_Get"] = new() { Seed = static (database, tenant) => CorrectionAsync(database, tenant, "PendingEmployee") },
        ["Corrections_List"] = new() { Seed = static (database, tenant) => CorrectionAsync(database, tenant, "PendingEmployee") },
        ["Corrections_ListMine"] = new(),
        ["Corrections_Withdraw"] = new()
        {
            Seed = static (database, tenant) => CorrectionAsync(database, tenant, "Rejected"),
            Headers = static ids => SameKey("Corrections_Withdraw", ids),
        },

        // HR resolves a correction the worker rejected (part 19g), with its justification and its evidence described in words; the second credential gets
        // the first answer again with the same key.
        ["Corrections_Resolve"] = new()
        {
            Seed = static (database, tenant) => CorrectionAsync(database, tenant, "Rejected"),
            Body = static (_, _) => new { justification = "Resuelta en TST-050.", evidenceText = "Evidencia de TST-050." },
            Headers = static ids => SameKey("Corrections_Resolve", ids),
        },

        // API-Timesheets (BLK-F1-028 part 28e-1): only the worker of a summary answers it (Timesheet.RespondOwn), once, so each repeats the same key for the
        // same ids and the second credential gets the first answer again; the isolation suite records a version of the caller.
        ["Timesheets_Acknowledge"] = new()
        {
            Seed = static (database, tenant) => TimesheetAsync(database, tenant),
            SeedOwned = static (database, tenant, employee) => OwnTimesheetAsync(database, tenant, employee),
            Body = static (_, ids) => new { contentSha256 = SeededContent(ids["timesheetId"]) },
            Headers = static ids => SameKey("Timesheets_Acknowledge", ids),
            CallerIsAWorker = true,
        },
        ["Timesheets_Object"] = new()
        {
            Seed = static (database, tenant) => TimesheetAsync(database, tenant),
            SeedOwned = static (database, tenant, employee) => OwnTimesheetAsync(database, tenant, employee),
            Body = static (_, ids) => new { contentSha256 = SeededContent(ids["timesheetId"]), days = new[] { new { date = "2027-01-12" } } },
            Headers = static ids => SameKey("Timesheets_Object", ids),
            CallerIsAWorker = true,
        },

        // The reads of the worker (part 28e-2): the list takes no ids; the detail reads a version of the caller, with a document of form 1 (the matrix reads
        // one of a seeded worker, a 404 past the authorization), and a version of another tenant is a 404.
        ["Timesheets_ListMine"] = new(),
        ["Timesheets_GetMine"] = new()
        {
            Seed = static (database, tenant) => TimesheetAsync(database, tenant),
            SeedOwned = static (database, tenant, employee) => OwnTimesheetDocumentAsync(database, tenant, employee),
            CallerIsAWorker = true,
        },

        // The reads of HR (part 28f-1): the progress of a week of the work site of a seeded worker, whose version it lists; the cases of objection, and the
        // case of a seeded objection; another tenant's work site or case is a 404.
        ["Timesheets_Progress"] = new()
        {
            Seed = static (database, tenant) => ObjectedTimesheetAsync(database, tenant),
            Query = static _ => new Dictionary<string, string>(StringComparer.Ordinal) { ["weekStart"] = "2027-01-11" },
        },
        ["TimesheetObjectionCases_List"] = new(),
        ["TimesheetObjectionCases_Get"] = new() { Seed = static (database, tenant) => ObjectedTimesheetAsync(database, tenant) },

        // The transitions of HR (part 28f-1b-2): an open case is taken, and one already taken is closed without changes; each repeats its key, so the second
        // credential gets the first answer again; another tenant's case is a 404.
        ["TimesheetObjectionCases_Assign"] = new()
        {
            Seed = static (database, tenant) => ObjectedTimesheetAsync(database, tenant),
            Headers = static ids => SameKey("TimesheetObjectionCases_Assign", ids),
        },
        ["TimesheetObjectionCases_Resolve"] = new()
        {
            Seed = static (database, tenant) => ObjectedTimesheetAsync(database, tenant, "InProgress"),
            Body = static (_, _) => new { resolutionCode = "NoChangeNeeded", explanation = "Cerrado en TST-050." },
            Headers = static ids => SameKey("TimesheetObjectionCases_Resolve", ids),
        },

        // API-Approvals (BLK-F1-019 part 19h-1): the inbox of the person; no ids, and empty without steps.
        ["Approvals_Inbox"] = new(),

        // The detail of a step (BLK-F2-004 part 4f-2): the step of a seeded request, which whoever reaches it reads (200); another tenant, 404 (SEC-003).
        ["Approvals_Get"] = new() { Seed = static (database, tenant) => ApprovalStepAsync(database, tenant) },

        // The decision of a step (part 19h-3): a step of HR of the scope about a seeded request of the worker, which waits for its approval, so whoever
        // reaches the step decides it (200) and the second credential gets the same answer with the same key; another tenant, 404 (SEC-003).
        ["Approvals_Approve"] = new()
        {
            Seed = static (database, tenant) => ApprovalStepAsync(database, tenant),
            Body = static (_, _) => new { comment = "Aprobada en TST-050." },
            Headers = static ids => SameKey("Approvals_Approve", ids),
        },
        ["Approvals_Reject"] = new()
        {
            Seed = static (database, tenant) => ApprovalStepAsync(database, tenant),
            Body = static (_, _) => new { comment = "Rechazada en TST-050." },
            Headers = static ids => SameKey("Approvals_Reject", ids),
        },

        // The reassignment of a step (BLK-F2-004 part 4d-2): the same step, given to a member of the tenant who decides approvals (userId, an id of the
        // body). It applies once, so it repeats the same key for the same ids; a step already superseded is 409, past the authorization, and the user of
        // another tenant is not a member here (404), also with the step of this tenant.
        ["Approvals_Reassign"] = new()
        {
            Seed = static (database, tenant) => ApprovalReassignmentAsync(database, tenant),
            Body = static (_, ids) => new { assignee = "SpecificUser", userId = ids["userId"], reasonCode = "ApproverUnavailable" },
            Headers = static ids => SameKey("Approvals_Reassign", ids),
        },

        // The delegations (BLK-F2-004 part 4c-1): the list has no ids. A creation names a manager and a delegate, two seeded workers in force, and starts in
        // a month; it applies once per manager, kind and day, so it repeats the same key for the same ids. An end, of a seeded delegation, with its etag.
        ["ApprovalDelegations_List"] = new(),
        ["ApprovalDelegations_Create"] = new()
        {
            Seed = static (database, tenant) => DelegationPeopleAsync(database, tenant),
            Body = static (_, ids) => new
            {
                delegatorEmployeeId = ids["delegatorEmployeeId"],
                delegateEmployeeId = ids["delegateEmployeeId"],
                startDate = DelegationDay(30),
                endDate = DelegationDay(40),
                subjectKinds = new[] { "Vacation" },
                reassignPending = false,
            },
            Headers = static ids => SameKey("ApprovalDelegations_Create", ids),
        },
        ["ApprovalDelegations_End"] = new()
        {
            Seed = static (database, tenant) => ApprovalDelegationAsync(database, tenant),
            Headers = static ids => IfMatchSameKey("ApprovalDelegations_End", ids),
        },

        // The routes of approval (BLK-F2-004 part 4h-2a, API-Admin-Policies): the list filters by a seeded employer of the tenant (scopeId). A creation
        // names a seeded employer of the tenant (scopeId) and a member of the tenant in its 2nd level of overtime (levels[].userId), and applies once per
        // kind and scope, so it repeats the same key for the same ids. A new version names a seeded version of the route of another employer (routeId)
        // and repeats it exactly with its member, so every credential gets it back (200) without moving its etag. Both writes need the row of the tenant
        // with its zone (part 4h-2b-1).
        ["ApprovalRoutes_List"] = new()
        {
            Seed = static async (database, tenant) =>
                new Dictionary<string, string>(StringComparer.Ordinal) { ["scopeId"] = (await EmployerAsync(database, tenant))["employerId"] },
        },
        ["ApprovalRoutes_Create"] = new()
        {
            Seed = static async (database, tenant) =>
            {
                await ZonedTenantAsync(database, tenant);
                return new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["scopeId"] = (await EmployerAsync(database, tenant))["employerId"],
                    [RouteUser] = (await MemberAsync(database, tenant))["userId"],
                };
            },
            Body = static (_, ids) => new
            {
                subjectKind = "Overtime",
                scopeType = "Employer",
                scopeId = ids["scopeId"],
                validFrom = DelegationDay(30),
                levels = RouteLevels(ids[RouteUser]),
                escalation = RouteEscalation,
            },
            Headers = static ids => SameKey("ApprovalRoutes_Create", ids),
        },
        ["ApprovalRoutes_CreateVersion"] = new()
        {
            Seed = static (database, tenant) => ApprovalRouteAsync(database, tenant),
            Body = static (_, ids) => new { validFrom = DelegationDay(30), levels = RouteLevels(ids[RouteUser]), escalation = RouteEscalation },
            Headers = static ids => IfMatch(ids),
        },

        // "¿A quién llegaría?" (part 4h-2b-1, API-Approvals): a seeded worker in force (employeeId) of a tenant with its zone; without a route of vacation the
        // answer has none, past the authorization.
        ["ApprovalPreview_Get"] = new()
        {
            Seed = static async (database, tenant) =>
            {
                await ZonedTenantAsync(database, tenant);
                return await EmployeeAsync(database, tenant);
            },
            Query = static _ => new Dictionary<string, string>(StringComparer.Ordinal) { ["subjectKind"] = "Vacation" },
        },

        // API-Requests (BLK-F2-004 part 4e-2a): the list of the person has no ids; the list of the scope names a seeded worker in force (employeeId), and the
        // detail a pending request of that worker (requestId), as the lists and the detail of the corrections.
        ["Requests_ListMine"] = new(),
        ["Requests_List"] = new() { Seed = static (database, tenant) => RequestRowAsync(database, tenant) },
        ["Requests_Get"] = new() { Seed = static (database, tenant) => RequestRowAsync(database, tenant) },

        // API-Requests, the cancellation and the revocation (part 4e-2b): a pending vacation and an approved permission with their etag. The isolation suite
        // calls the cancellation as the worker (S, the first role of x-roles) on a request of their own, and the revocation as HR; each applies once, so it
        // repeats the same key for the same ids and the second credential gets the first answer again (07 §1.4).
        ["Requests_Cancel"] = new()
        {
            Seed = static (database, tenant) => RequestWithTagAsync(database, tenant, employee: null, "Vacation", "Pending"),
            SeedOwned = static (database, tenant, employee) => RequestWithTagAsync(database, tenant, employee, "Vacation", "Pending"),
            Headers = static ids => IfMatchSameKey("Requests_Cancel", ids),
            CallerIsAWorker = true,
        },
        ["Requests_Revoke"] = new()
        {
            Seed = static (database, tenant) => RequestWithTagAsync(database, tenant, employee: null, "LateArrivalPermission", "Approved"),
            Body = static (_, _) => new { reasonCode = "OperationalNeed" },
            Headers = static ids => IfMatchSameKey("Requests_Revoke", ids),
        },

        // API-Me (BLK-F1-005 part 5g-1): the context of the punch of the person; without an employee record, InactiveEmployment and no day.
        ["Me_GetPunchContext"] = new(),

        // API-System (BLK-F1-006 part 6g-1): the time of the server, for any session; no ids.
        ["System_GetTime"] = new(),

        // API-System, the base map (BLK-F1-010 part 10f-1): for any session, no ids. The names are not ids, only the parts of the path of a file; without
        // the container of the base maps (the tests), each one is 404 to whoever gets through.
        ["Map_GetBasemap"] = new() { Headers = static _ => new Dictionary<string, string>(StringComparer.Ordinal) { ["Range"] = "bytes=0-16383" } },
        ["Map_GetGlyphs"] = new() { Seed = static (_, _) => PathOf(("fontstack", "Noto Sans Regular"), ("range", "0-255")) },
        ["Map_GetSprite"] = new() { Seed = static (_, _) => PathOf(("file", "light.json")) },

        // API-PublicVerify (BLK-F1-031 part 31e): anonymous, no tenant and no ids. A code and a manifest the registry does not have: NoMatch.
        ["PublicVerify_Get"] = new() { Seed = static (_, _) => PathOf(("code", "V7Q2-K9M4-XP3D")) },
        ["PublicVerify_CheckManifest"] = new() { Body = static (_, _) => new { manifestJson = "e30=", manifestJws = "e30=" } },

        // API-PublicVerify, the root of the platform (BLK-F1-031 part 31g-2): anonymous, no tenant and no ids, only a UTC day. Without the WORM container
        // (the tests) every day is 404 to whoever gets through.
        ["PublicVerify_GetPlatformAnchor"] = new() { Seed = static (_, _) => PathOf(("date", "2027-01-15")) },

        // API-Platform, the regulatory catalogue (BLK-F1-001): global data of the platform, no tenant (PlatformData). No tenant role reaches them.
        ["RegulatoryParameterSets_List"] = new(),
        ["RegulatoryParameterSets_Get"] = new() { Seed = static (database, _) => DraftSetAsync(database), PlatformData = true },
        ["RegulatoryParameterSets_Create"] = new() { Body = static (_, _) => CatalogDraft() },
        ["RegulatoryParameterSets_Approve"] = new() { Seed = static (database, _) => DraftSetAsync(database), PlatformData = true },
        ["RegulatoryParameterSets_Publish"] = new() { Seed = static (database, _) => DraftSetAsync(database), PlatformData = true },
        ["StatutoryHolidays_List"] = new(),
        ["StatutoryHolidays_Create"] = new() { Body = static (_, _) => CatalogDraft() },

        // API-Platform, the templates of the authority export (BLK-F1-029 part 29c-2): global rows of plat, without a tenant (PlatformData). No tenant role
        // reaches them; the new version names its set of the regulatory catalogue, an id of the body.
        ["AuthorityExportTemplates_List"] = new(),
        ["AuthorityExportTemplates_Get"] = new() { Seed = static (database, _) => DraftTemplateAsync(database), PlatformData = true },
        ["AuthorityExportTemplates_Create"] = new()
        {
            Seed = static (database, _) => DraftTemplateAsync(database),
            Body = static (_, ids) => TemplateDraft(ids["parameterSetId"]),
            PlatformData = true,
        },
        ["AuthorityExportTemplates_Publish"] = new() { Seed = static (database, _) => DraftTemplateAsync(database), PlatformData = true },

        // API-Reports, the board of the day (BLK-F1-032 part 32c-1): a work site and a department of the tenant, its two filters (ids of the query). The
        // board of a tenant without workers has zeros; the work site or the department of another tenant is a 404.
        ["Dashboards_Today"] = new() { Seed = static (database, tenant) => BoardFiltersAsync(database, tenant) },

        // API-Team, "Mi equipo hoy" (part 32c-2): no ids; the team of a tenant without workers is empty, and its scope is that of the caller.
        ["Team_Today"] = new(),

        // API-Team, the CSV of the list of today (part 32e-2): the same filters as the list (none); a tenant without rows exports its header only.
        ["Team_TodayExport"] = new(),

        // API-Reports, a report on screen (part 32d-1): the attendance of a past month filtered by an employer, a work site, a department, a team, a manager
        // and a worker of the tenant (the ids of the query); the report of a tenant without rows is empty, and an id of another tenant is a 404.
        ["Reports_Get"] = new()
        {
            Seed = static (database, tenant) => ReportFiltersAsync(database, tenant),
            Query = static _ => new Dictionary<string, string>(StringComparer.Ordinal) { ["from"] = "2026-11-01", ["to"] = "2026-11-30" },
        },

        // Its CSV (part 32e-1): the same report and filters in a file; Report.Export holds the roles of POST /exports/reports in 07, with a recent sign-in.
        ["Reports_Export"] = new()
        {
            Seed = static (database, tenant) => ReportFiltersAsync(database, tenant),
            Query = static _ => new Dictionary<string, string>(StringComparer.Ordinal) { ["from"] = "2026-11-01", ["to"] = "2026-11-30" },
        },

        // API-Me, the summary of the worker (BLK-F1-027 part 27b-2), and its alias of API-Reports: no ids, the worker is the caller; four weeks of a past
        // November. A person without an employee record in the tenant gets the weeks without days, and Report.View decides who reads it.
        ["Me_GetSummary"] = new() { Query = static _ => MySummaryQuery },
        ["Reports_GetMySummary"] = new() { Query = static _ => MySummaryQuery },

        // API-Me and API-Team, the reads of the calculated workday (BLK-F1-022 part 22a): the history of the caller (no ids; a person without an employee
        // record gets an empty list) and the view of a worker of the tenant, over a past November.
        ["Me_ListWorkdays"] = new() { Query = static _ => WorkdaysQuery },
        ["Employees_ListWorkdays"] = new() { Seed = static (database, tenant) => EmployeeAsync(database, tenant), Query = static _ => WorkdaysQuery },

        // And the detail of one day (part 22a-2): of the caller, a date of that November (a person without an employee record, or without a workday that
        // day, gets a 404); of a worker of the tenant, a date with one calculated workday, so the caller of the tenant reaches it.
        ["Me_GetWorkday"] = new()
        {
            Seed = static (_, _) => Task.FromResult<IReadOnlyDictionary<string, string>>(
                new Dictionary<string, string>(StringComparer.Ordinal) { ["workdayDate"] = WorkdayDate }),
        },
        ["Employees_GetWorkday"] = new() { Seed = static (database, tenant) => EmployeeWorkdayAsync(database, tenant) },

        // API-Exports, the authority export (BLK-F1-029 part 29e-1): its employer, a work site where it operates and one of its workers, ids of the body;
        // a November already past, so the period ends before today. Each call takes a fresh key: each request is a new export in the queue.
        ["Exports_RequestAuthority"] = new()
        {
            Seed = static (database, tenant) => ExportScopeAsync(database, tenant),
            Body = static (_, ids) => new
            {
                employerId = ids["employerId"],
                workSiteIds = new[] { ids[WorkSiteIds] },
                employeeIds = new[] { ids[EmployeeIds] },
                from = "2026-11-01",
                to = "2026-11-30",
                reasonCode = "Inspection",
                reference = "TST-050",
            },
            Headers = static _ => Idempotent(),
        },

        // API-Exports, the export of a report in the background (BLK-F1-032 part 32i-1): the report and the filters of Reports_Export, ids of the body; the
        // roles of Report.Export with a recent sign-in. Each call takes a fresh key: each request is a new export in the queue.
        ["Exports_RequestReports"] = new()
        {
            Seed = static (database, tenant) => ReportFiltersAsync(database, tenant),
            Body = static (_, ids) => new
            {
                reportCode = "attendance",
                from = "2026-11-01",
                to = "2026-11-30",
                employerId = ids["employerId"],
                workSiteId = ids["workSiteId"],
                departmentId = ids["departmentId"],
                teamId = ids["teamId"],
                managerId = ids["managerId"],
                employeeId = ids["employeeId"],
            },
            Headers = static _ => Idempotent(),
        },

        // API-Exports, the reads and the cancellation (BLK-F1-029 part 29e-2): for any person of the tenant, who sees what they requested (the TenantAdmin,
        // all of them). Only its requester cancels an export, once: the isolation suite queues one of the caller, and each repeats the same key for the
        // same ids, so the second credential gets the first answer again (07 §1.4).
        ["Exports_List"] = new(),
        ["Exports_Get"] = new() { Seed = static (database, tenant) => ExportAsync(database, tenant, Guid.CreateVersion7()) },
        ["Exports_Cancel"] = new()
        {
            Seed = static (database, tenant) => ExportAsync(database, tenant, Guid.CreateVersion7()),
            SeedOwned = static (database, tenant, employee) => OwnExportAsync(database, tenant, employee),
            Headers = static ids => SameKey("Exports_Cancel", ids),
            CallerIsAWorker = true,
        },

        // API-Exports, the download links (BLK-F1-029 part 29i-1): a completed export of the tenant, which the TenantAdmin sees, with one file whose name
        // is its own, so the name of the file of the other tenant is not a file of this export (404).
        ["Exports_IssueDownloadLink"] = new() { Seed = static (database, tenant) => CompletedExportAsync(database, tenant) },

        // The download (part 29i-2) needs the token of a link issued to the caller: the isolation suite completes an export of the caller in each tenant
        // and signs its token with the key of the host of the suite; the matrix of roles completes one of somebody else, which nobody else may open (404).
        ["Exports_DownloadFile"] = new()
        {
            Seed = static (database, tenant) => CompletedExportAsync(database, tenant),
            SeedOwned = static (database, tenant, employee) => OwnCompletedExportAsync(database, tenant, employee),
            Query = static ids => new Dictionary<string, string>(StringComparer.Ordinal) { ["token"] = ids["token"] },
            CallerIsAWorker = true,
        },

        // API-Platform, the tenants (BLK-F1-002 part 2f): rows of plat.Tenant, data of the platform without a tenant of their own (PlatformData).
        ["Tenants_List"] = new(),
        ["Tenants_Get"] = new() { Seed = static (database, _) => TenantAsync(database), PlatformData = true },
        ["Tenants_Create"] = new() { Body = static (_, _) => new { displayName = "TST-050" } },

        // API-Admin-Policies: the legal parameters in force, read only for the tenant (BLK-F1-001).
        ["LegalParameters_List"] = new(),

        // API-Admin-Policies, the roles of the people (BLK-F1-002 part 2e-2): the person is a member of the tenant (identity.TenantMembership), and an
        // assignment or a revocation applies once, so the second credential repeats the key and gets the same answer.
        ["RoleAssignments_List"] = new() { Seed = static (database, tenant) => MemberAsync(database, tenant) },
        ["Users_List"] = new() { Seed = static (database, tenant) => MemberAsync(database, tenant) },
        ["Users_Get"] = new() { Seed = static (database, tenant) => MemberAsync(database, tenant) },
        ["RoleAssignments_Create"] = new()
        {
            Seed = static (database, tenant) => MemberAndEmployerAsync(database, tenant),
            Body = static (_, ids) => new { userId = ids["userId"], role = "Payroll", scopeType = "Employer", scopeId = ids["scopeId"] },
            Headers = static ids => SameKey("RoleAssignments_Create", ids),
        },
        ["RoleAssignments_Revoke"] = new()
        {
            Seed = static (database, tenant) => RoleAssignmentAsync(database, tenant),
            Headers = static ids => SameKey("RoleAssignments_Revoke", ids),
        },

        // API-Admin-Organization, the structure (BLK-F1-002 parts 2a and 2b). A change carries the If-Match of the row its seed created, and the body of a PUT
        // repeats the seeded data, so it writes nothing and every caller finds the same version; a deactivation of an inactive row answers it again
        // (RFC 9110 §13.1.1). A creation with ids carries a fresh key of idempotency and fresh unique values (an RFC, a number, a code).
        ["Employers_List"] = new(),
        ["Employers_Create"] = new() { Body = static (_, _) => EmployerBody(Rfc()), Headers = static _ => Idempotent() },
        ["Employers_Get"] = new() { Seed = static (database, tenant) => EmployerAsync(database, tenant) },
        ["Employers_Update"] = new()
        {
            Seed = static (database, tenant) => EmployerAsync(database, tenant),
            Body = static (_, ids) => EmployerBody(ids[SeededRfc]),
            Headers = static ids => IfMatch(ids),
        },
        ["Employers_Deactivate"] = new() { Seed = static (database, tenant) => EmployerAsync(database, tenant), Headers = static ids => IfMatch(ids) },
        ["EmployerRegistrations_List"] = new() { Seed = static (database, tenant) => EmployerAsync(database, tenant) },
        ["EmployerRegistrations_Create"] = new()
        {
            Seed = static (database, tenant) => WorkSiteAsync(database, tenant),
            Body = static (_, ids) => new { registrationNumber = RegistrationNumber(), workSiteId = ids["workSiteId"] },
            Headers = static _ => Idempotent(),
        },
        ["EmployerRegistrations_Deactivate"] = new() { Seed = static (database, tenant) => RegistrationAsync(database, tenant) },
        ["WorkSites_List"] = new() { Seed = static (database, tenant) => EmployerAsync(database, tenant) },
        ["WorkSites_Create"] = new()
        {
            Seed = static (database, tenant) => EmployerAsync(database, tenant),
            Body = static (_, ids) => WorkSiteBody(StructureCode(), ids[EmployerIds]),
            Headers = static _ => Idempotent(),
        },
        ["WorkSites_Get"] = new() { Seed = static (database, tenant) => WorkSiteAsync(database, tenant) },
        ["WorkSites_Update"] = new()
        {
            Seed = static (database, tenant) => WorkSiteAsync(database, tenant),
            Body = static (_, ids) => WorkSiteBody(ids[SeededCode], ids[EmployerIds]),
            Headers = static ids => IfMatch(ids),
        },
        ["WorkSites_Deactivate"] = new() { Seed = static (database, tenant) => WorkSiteAsync(database, tenant), Headers = static ids => IfMatch(ids) },

        // The tree and the teams (BLK-F1-002 part 2b): the same rules. A move to the parent the department already has changes nothing.
        ["Departments_List"] = new(),
        ["Departments_Create"] = new()
        {
            Seed = static (database, tenant) => DepartmentAsync(database, tenant),
            Body = static (_, ids) => new { code = StructureCode(), name = "TST-050", parentId = ids["parentId"] },
            Headers = static _ => Idempotent(),
        },
        ["Departments_Get"] = new() { Seed = static (database, tenant) => DepartmentAsync(database, tenant) },
        ["Departments_Update"] = new()
        {
            Seed = static (database, tenant) => DepartmentAsync(database, tenant),
            Body = static (_, ids) => new { code = ids[SeededCode], name = "TST-050" },
            Headers = static ids => IfMatch(ids),
        },
        ["Departments_Move"] = new()
        {
            Seed = static (database, tenant) => DepartmentAsync(database, tenant),
            Body = static (_, ids) => new { parentId = ids["parentId"] },
            Headers = static ids => IfMatch(ids),
        },
        ["Departments_Deactivate"] = new() { Seed = static (database, tenant) => DepartmentAsync(database, tenant), Headers = static ids => IfMatch(ids) },
        ["Teams_List"] = new(),
        ["Teams_Create"] = new()
        {
            Seed = static async (database, tenant) =>
                new Dictionary<string, string>(StringComparer.Ordinal) { ["leaderEmployeeId"] = (await EmployeeAsync(database, tenant))["employeeId"] },
            Body = static (_, ids) => new { name = "TST-050", leaderEmployeeId = ids["leaderEmployeeId"] },
            Headers = static _ => Idempotent(),
        },
        ["Teams_Get"] = new() { Seed = static (database, tenant) => TeamAsync(database, tenant) },
        ["Teams_Update"] = new()
        {
            // The PUT repeats the name and the leader the team already has: the version does not move, so the same If-Match serves every call.
            Seed = static (database, tenant) => TeamAsync(database, tenant, led: true),
            Body = static (_, ids) => new { name = "TST-050", leaderEmployeeId = ids["leaderEmployeeId"] },
            Headers = static ids => IfMatch(ids),
        },

        // The members of the teams (BLK-F1-002 part 2d-3): entering and leaving apply once, so both repeat the same key for the same ids.
        ["TeamMembers_List"] = new() { Seed = static (database, tenant) => TeamMemberAsync(database, tenant, member: true) },
        ["TeamMembers_Add"] = new()
        {
            Seed = static (database, tenant) => TeamMemberAsync(database, tenant, member: false),
            Body = static (_, ids) => new { employeeId = ids["employeeId"], validFrom = "2026-10-01" },
            Headers = static ids => SameKey("TeamMembers_Add", ids),
        },
        ["TeamMembers_End"] = new()
        {
            Seed = static (database, tenant) => TeamMemberAsync(database, tenant, member: true),
            Body = static (_, _) => new { validTo = "2026-11-01" },
            Headers = static ids => SameKey("TeamMembers_End", ids),
        },

        // The workers of BLK-F1-002 part 2d (EmployeeEndpoints).
        ["Employees_List"] = new() { Seed = static (database, tenant) => EmployeeAsync(database, tenant) },
        ["Employees_Create"] = new()
        {
            Seed = static (database, tenant) => EmployeeAsync(database, tenant),
            Body = static (_, ids) => NewEmployee(ids),
            Headers = static _ => Idempotent(),
        },
        ["Employees_Get"] = new() { Seed = static (database, tenant) => EmployeeAsync(database, tenant) },
        ["Employees_Update"] = new()
        {
            Seed = static (database, tenant) => EmployeeAsync(database, tenant),
            Body = static (_, _) => SeededPerson(),
            Headers = static ids => IfMatch(ids),
        },
        ["EmployeeAssignments_List"] = new() { Seed = static (database, tenant) => EmployeeAsync(database, tenant) },

        ["EmployeeAssignments_Create"] = new()
        {
            Seed = static (database, tenant) => EmployeeAsync(database, tenant),
            Body = static (_, ids) => new
            {
                validFrom = NextAssignmentDay(),
                workSiteId = ids["workSiteId"],
                departmentId = ids["departmentId"],
                position = "TST-050",
            },
            Headers = static _ => Idempotent(),
        },

        // The direct manager (BLK-F1-002 part 2e-1): a change of manager applies once, so it repeats the same key for the same ids.
        ["EmployeeManager_List"] = new() { Seed = static (database, tenant) => ManagedEmployeeAsync(database, tenant) },
        ["EmployeeManager_Assign"] = new()
        {
            Seed = static (database, tenant) => ManagedEmployeeAsync(database, tenant),
            Body = static (_, ids) => new { managerEmployeeId = ids["managerEmployeeId"], validFrom = "2026-06-01" },
            Headers = static ids => SameKey("EmployeeManager_Assign", ids),
        },
        ["Employees_Terminate"] = new()
        {
            Seed = static (database, tenant) => EmployeeAsync(database, tenant),
            Body = static (_, _) => new { terminationDate = "2026-11-30", reasonCode = "Resignation" },
            Headers = static ids => SameKey("Employees_Terminate", ids),
        },
        ["Employees_Rehire"] = new()
        {
            Seed = static (database, tenant) => TerminatedEmployeeAsync(database, tenant),
            Body = static (_, ids) => new
            {
                employment = new
                {
                    employerId = ids["employment.employerId"],
                    employeeNumber = "R-" + Guid.Parse(ids["employeeId"]).ToString("N")[..12].ToUpperInvariant(),
                    hireDate = "2026-09-01",
                    payPeriodFrequency = "Weekly",
                },
                assignment = new { workSiteId = ids["assignment.workSiteId"], departmentId = ids["assignment.departmentId"], position = "TST-050" },
            },
            Headers = static ids => SameKey("Employees_Rehire", ids),
        },
        ["Employees_Transfer"] = new()
        {
            Seed = static async (database, tenant) =>
            {
                // A change of work site within the employer of today (the transfer that every call repeats one day later); the body names it employerId.
                var ids = await EmployeeAsync(database, tenant);
                return new Dictionary<string, string>(ids, StringComparer.Ordinal) { ["employerId"] = ids["employment.employerId"] };
            },
            Body = static (_, ids) => new
            {
                effectiveDate = NextAssignmentDay(),
                employerId = ids["employerId"],
                assignment = new { workSiteId = ids["assignment.workSiteId"], departmentId = ids["assignment.departmentId"], position = "TST-050" },
            },
            Headers = static _ => Idempotent(),
        },

        // The endpoints of example (ExampleEndpoints).
        ["Examples_GetRecord"] = new() { Seed = static (database, tenant) => RecordAsync(database, tenant, "recordId") },
        ["Examples_GetEmployeeRecords"] = new() { Seed = static (database, tenant) => RecordAsync(database, tenant, "employeeId") },
        ["Examples_CompareRecords"] = new() { Seed = static (database, tenant) => RecordAsync(database, tenant, "recordId", "otherRecordId") },
        ["Examples_ListRoles"] = new(),

        // API-Integrity (BLK-F1-003 part 3b-2): the chain of a worker, which exists from their first fact.
        ["IntegrityLedger_List"] = new() { Seed = static (database, tenant) => ChainAsync(database, tenant) },

        // API-Integrity (BLK-F1-015 part 15f-1): the daily anchors of the tenant; a tenant without anchors reads an empty page (200).
        ["IntegrityAnchors_List"] = new(),

        // API-Integrity (BLK-F1-015 part 15f-2): the proof of a worker whose only entry is on a day anchored with it, a day of its own per seed so that the
        // entries of the other fixtures never change its roots (200).
        ["IntegrityProofs_Get"] = new()
        {
            Seed = static (database, tenant) => AnchoredChainAsync(database, tenant),
            Query = static ids => new Dictionary<string, string>(StringComparer.Ordinal) { ["date"] = ids["date"] },
        },

        // API-Admin-Policies (BLK-F1-003 part 3c-3c): the audit log, filtered by a person of the tenant and an entity with an entry.
        ["AuditEntries_List"] = new() { Seed = static (database, tenant) => AuditedActionAsync(database, tenant) },

        // API-Admin-Policies (BLK-F1-020 part 20c): the data processing agreement, which the host accepts in the test tenants when it starts (ApiServer),
        // so each acceptance of the version in force answers that one (200).
        ["Dpa_Get"] = new(),
        ["Dpa_Accept"] = new()
        {
            Body = static (_, _) => new
            {
                version = DpaDocument.Version,
                contentSha256 = Convert.ToHexStringLower(DpaDocument.ContentSha256.AsSpan()),
                signatoryName = "Persona firmante",
                signatoryRole = "Dirección general",
            },
            Headers = static _ => Idempotent(),
        },

        // API-Admin-Policies (BLK-F1-020 part 20d): the agreement of an employer. Creating one needs an employer without an agreement; the others, an agreement
        // with a complete draft and, to read or retire a version, one in force. The changes repeat the same key for the same ids, so the second credential
        // gets the first answer again (07 §1.4) instead of a stale If-Match or a duplicate.
        ["Agreements_List"] = new() { Seed = static (database, tenant) => AgreementAsync(database, tenant, published: false) },
        ["Agreements_Create"] = new()
        {
            Seed = static (database, tenant) => EmployerAsync(database, tenant),
            Body = static (_, ids) => new { employerId = ids["employerId"], title = "TST-050", draftMarkdown = AgreementDrafts.Complete() },
            Headers = static ids => SameKey("Agreements_Create", ids),
        },
        ["Agreements_Get"] = new() { Seed = static (database, tenant) => AgreementAsync(database, tenant, published: false) },
        ["AgreementVersions_Get"] = new() { Seed = static (database, tenant) => AgreementAsync(database, tenant, published: true) },
        ["Agreements_AcceptanceProgress"] = new() { Seed = static (database, tenant) => AgreementAsync(database, tenant, published: true) },
        // The agreement of the person (part 20f-1): the version pending of the employer of the worker the caller is; anyone else gets 404.
        ["MyAgreement_Get"] = new(),
        ["MyAgreement_Accept"] = new()
        {
            Seed = static (database, tenant) => AgreementAsync(database, tenant, published: true),
            SeedOwned = static (database, tenant, employee) => OwnAgreementAsync(database, tenant, employee),
            Body = static (_, ids) => new { versionId = ids["versionId"], contentSha256 = ids["contentSha256"] },
            Headers = static ids => SameKey("MyAgreement_Accept", ids),
            CallerIsAWorker = true,
        },
        ["MyAgreement_Decline"] = new()
        {
            Seed = static (database, tenant) => AgreementAsync(database, tenant, published: true),
            SeedOwned = static (database, tenant, employee) => OwnAgreementAsync(database, tenant, employee),
            Body = static (_, ids) => new { versionId = ids["versionId"], contentSha256 = ids["contentSha256"] },
            Headers = static ids => SameKey("MyAgreement_Decline", ids),
            CallerIsAWorker = true,
        },
        ["MyAgreement_GetDocument"] = new()
        {
            Seed = static (database, tenant) => AgreementAsync(database, tenant, published: true),
            SeedOwned = static (database, tenant, employee) => OwnAgreementAsync(database, tenant, employee),
            CallerIsAWorker = true,
        },
        // The acceptance HR registers on paper, by the CCT or by the RIT (part 20g): a worker with the agreement of their employer in force, so version 1 is
        // pending for them; the second credential repeats the key and gets the first answer (07 §1.4).
        ["AgreementAcceptances_Record"] = new()
        {
            Seed = static async (database, tenant) =>
            {
                var employee = await EmployeeAsync(database, tenant);
                var agreement = await AgreementOfAsync(database, tenant, employee["employment.employerId"], published: true);
                return new Dictionary<string, string>(employee, StringComparer.Ordinal)
                {
                    ["versionId"] = agreement["versionId"],
                    ["contentSha256"] = agreement["contentSha256"],
                };
            },
            Body = static (_, ids) => new
            {
                versionId = ids["versionId"],
                channel = "Paper",
                externalReference = "Expediente TST-050, archivo de RH",
                contentSha256 = ids["contentSha256"],
            },
            Headers = static ids => SameKey("AgreementAcceptances_Record", ids),
        },
        ["Agreements_SaveDraft"] = new()
        {
            Seed = static (database, tenant) => AgreementAsync(database, tenant, published: false),
            Body = static (_, _) => new { title = "TST-050", draftMarkdown = AgreementDrafts.Complete("Cambio de TST-050.\n") },
            Headers = static ids => IfMatchSameKey("Agreements_SaveDraft", ids),
        },
        ["Agreements_Publish"] = new()
        {
            Seed = static (database, tenant) => AgreementAsync(database, tenant, published: false),
            Body = static (_, _) => new { isSubstantial = true },
            Headers = static ids => IfMatchSameKey("Agreements_Publish", ids),
        },
        ["Agreements_Retire"] = new()
        {
            Seed = static (database, tenant) => AgreementAsync(database, tenant, published: true),
            Headers = static ids => IfMatchSameKey("Agreements_Retire", ids),
        },

        // API-Admin-Policies (BLK-F1-020 part 20e): the privacy notices of an employer, with the same rules. A notice has a data contact and a full draft that
        // can be published as it is; to read a version, one in force. The PUT repeats the seeded data, so it writes nothing and every caller finds the same
        // version.
        ["PrivacyNotices_List"] = new() { Seed = static (database, tenant) => PrivacyNoticeAsync(database, tenant, published: false) },
        ["PrivacyNotices_Create"] = new()
        {
            Seed = static (database, tenant) => EmployerAsync(database, tenant),
            Body = static (_, ids) => new { employerId = ids["employerId"], dataContact = PrivacyNoticeContact },
            Headers = static ids => SameKey("PrivacyNotices_Create", ids),
        },
        ["PrivacyNotices_Get"] = new() { Seed = static (database, tenant) => PrivacyNoticeAsync(database, tenant, published: false) },
        ["PrivacyNoticeVersions_Get"] = new() { Seed = static (database, tenant) => PrivacyNoticeAsync(database, tenant, published: true) },
        ["PrivacyNotices_Save"] = new()
        {
            Seed = static (database, tenant) => PrivacyNoticeAsync(database, tenant, published: false),
            Body = static (_, _) => new { dataContact = PrivacyNoticeContact, fullDraftMarkdown = PrivacyNoticeDrafts.Full() },
            Headers = static ids => IfMatch(ids),
        },
        ["PrivacyNotices_Publish"] = new()
        {
            Seed = static (database, tenant) => PrivacyNoticeAsync(database, tenant, published: false),
            Body = static (_, _) => new { kind = "Full", isSubstantial = true },
            Headers = static ids => IfMatchSameKey("PrivacyNotices_Publish", ids),
        },

        // API-Privacy-Admin (BLK-F1-033 part 33d): the legal holds. The list filters by a work site of the tenant (an id of the query, with its kind); each
        // placement takes a fresh key and places a new hold on the work site of its body; a release applies once, so it repeats the same key for the same
        // ids and the second credential gets the first answer again (07 §1.4). A role that holds LegalHold.Manage only with a condition reaches nothing
        // and gets 404, past the authorization.
        ["LegalHolds_List"] = new()
        {
            Seed = static async (database, tenant) => new Dictionary<string, string>(StringComparer.Ordinal) { ["scopeId"] = (await WorkSiteAsync(database, tenant))["workSiteId"] },
            Query = static _ => new Dictionary<string, string>(StringComparer.Ordinal) { ["scopeType"] = "WorkSite" },
        },
        ["LegalHolds_Create"] = new()
        {
            Seed = static async (database, tenant) => new Dictionary<string, string>(StringComparer.Ordinal) { ["scopeId"] = (await WorkSiteAsync(database, tenant))["workSiteId"] },
            Body = static (_, ids) => new { scopeType = "WorkSite", scopeId = ids["scopeId"], categories = new[] { "Location" }, caseReference = "TST-050", reason = "TST-050" },
            Headers = static _ => Idempotent(),
        },
        ["LegalHolds_Release"] = new()
        {
            Seed = static (database, tenant) => LegalHoldAsync(database, tenant),
            Body = static (_, _) => new { reason = "TST-050" },
            Headers = static ids => IfMatchSameKey("LegalHolds_Release", ids),
        },

        // API-Privacy (part 20f-2): the notice and the consents of the person, of the employer of the worker the caller is; anyone else gets 404. The notice
        // has its full and simplified versions 1 in force: the acknowledgement reads the simplified one, the grant the full one. The consents take the purpose of
        // the path, which is not an id.
        ["MyPrivacyNotice_Get"] = new(),
        ["MyPrivacyNotice_Acknowledge"] = new()
        {
            Seed = static (database, tenant) => NoticeOfNewEmployerAsync(database, tenant, "Simplified"),
            SeedOwned = static (database, tenant, employee) => OwnNoticeAsync(database, tenant, employee, "Simplified"),
            Body = static (_, ids) => new { versionId = ids["versionId"], contentSha256 = ids["contentSha256"] },
            Headers = static ids => SameKey("MyPrivacyNotice_Acknowledge", ids),
            CallerIsAWorker = true,
        },
        ["MyPrivacyNotice_GetDocument"] = new()
        {
            Seed = static (database, tenant) => NoticeOfNewEmployerAsync(database, tenant, "Full"),
            SeedOwned = static (database, tenant, employee) => OwnNoticeAsync(database, tenant, employee, "Full"),
            CallerIsAWorker = true,
        },
        ["MyConsents_Get"] = new(),
        ["MyConsents_Grant"] = new()
        {
            Seed = static (database, tenant) => NoticeOfNewEmployerAsync(database, tenant, "Full"),
            SeedOwned = static (database, tenant, employee) => OwnNoticeAsync(database, tenant, employee, "Full"),
            Body = static (_, ids) => new { versionId = ids["versionId"], contentSha256 = ids["contentSha256"] },
            Headers = static ids => SameKey("MyConsents_Grant", ids),
            CallerIsAWorker = true,
        },
        ["MyConsents_Revoke"] = new()
        {
            Seed = static (_, _) => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>(StringComparer.Ordinal) { ["purpose"] = "Location" }),
            Headers = static ids => SameKey("MyConsents_Revoke", ids),
        },

        // API-Notifications, the in-app center (BLK-F1-021 part 21c): every role of a tenant has its own (S). The list and "mark all" take no id; a
        // notification is one of the person whose membership is linked to the worker the caller is, and anyone else's answers 404 (the matrix of roles reads
        // one of another person). Marking one read is idempotent, so the second credential gets 200 again.
        ["MyNotifications_List"] = new(),
        ["MyNotifications_MarkAllRead"] = new(),
        ["MyNotifications_Get"] = new()
        {
            Seed = static (database, tenant) => NotificationAsync(database, tenant, Guid.CreateVersion7()),
            SeedOwned = static async (database, tenant, employee) => await NotificationAsync(database, tenant, await MemberOfAsync(database, tenant, employee)),
            CallerIsAWorker = true,
        },
        ["MyNotifications_MarkRead"] = new()
        {
            Seed = static (database, tenant) => NotificationAsync(database, tenant, Guid.CreateVersion7()),
            SeedOwned = static async (database, tenant, employee) => await NotificationAsync(database, tenant, await MemberOfAsync(database, tenant, employee)),
            CallerIsAWorker = true,
        },

        // API-Admin-Policies (BLK-F1-004 part 4b): the schedule templates. A version starts after the last one, so each call takes a later day.
        ["WorkSchedules_List"] = new(),
        ["WorkSchedules_Create"] = new()
        {
            Body = static (_, _) => new { code = StructureCode(), name = "TST-050", kind = "Fixed", validFrom = "2027-01-04", definition = Weekdays() },
            Headers = static _ => Idempotent(),
        },
        ["WorkSchedules_Get"] = new() { Seed = static (database, tenant) => WorkScheduleAsync(database, tenant) },
        ["WorkScheduleVersions_Create"] = new()
        {
            Seed = static (database, tenant) => WorkScheduleAsync(database, tenant),
            Body = static (_, _) => new { validFrom = NextVersionDay(), definition = Weekdays() },
            Headers = static _ => Idempotent(),
        },

        // API-Admin-Policies (BLK-F1-004 part 4c): the calendars of holidays of a work site and the holidays of a year. The PUTs repeat what the seed
        // wrote, so they change nothing and the ETag of the seed stays good for every call.
        ["HolidayCalendars_List"] = new(),
        ["HolidayCalendars_Create"] = new()
        {
            Seed = static async (database, tenant) => new Dictionary<string, string>(StringComparer.Ordinal) { ["scopeId"] = (await WorkSiteAsync(database, tenant))["workSiteId"] },
            Body = static (_, ids) => new { name = "TST-050", scopeType = "WorkSite", scopeId = ids["scopeId"], entries = HolidayEntries() },
            Headers = static _ => Idempotent(),
        },
        ["HolidayCalendars_Get"] = new() { Seed = static (database, tenant) => HolidayCalendarAsync(database, tenant) },
        ["HolidayCalendars_Update"] = new()
        {
            Seed = static (database, tenant) => HolidayCalendarAsync(database, tenant),
            Body = static (_, ids) => new { name = "TST-050", scopeType = "WorkSite", scopeId = ids["scopeId"], includeStateElectionsFor = (string?)null, status = "Active" },
            Headers = static ids => IfMatch(ids),
        },
        ["HolidayCalendarEntries_Replace"] = new()
        {
            Seed = static (database, tenant) => HolidayCalendarAsync(database, tenant),
            Body = static (_, _) => new { entries = HolidayEntries() },
            Headers = static ids => IfMatch(ids),
        },
        ["Holidays_List"] = new() { Seed = static (database, tenant) => WorkSiteAsync(database, tenant) },

        // API-Admin-Policies (BLK-F1-004 part 4d-1): the assignments of schedule of a work site. Each new assignment takes a day of its own, so no call
        // overlaps another; each end comes one day earlier than the one before, so every call shortens the assignment. An assignment names a template or a
        // rotation with its crew (BLK-F2-003 part 3e), never both, so the isolation suite sends one body of each.
        ["ScheduleAssignments_List"] = new() { Seed = static (database, tenant) => ScheduleAssignmentAsync(database, tenant) },
        ["ScheduleAssignments_Create"] = new()
        {
            Seed = static (database, tenant) => AssignableAsync(database, tenant),
            Body = static (_, ids) => NewScheduleAssignment(ids, rotation: false),
            OtherBodies = [static (_, ids) => NewScheduleAssignment(ids, rotation: true)],
            Headers = static _ => Idempotent(),
        },
        ["ScheduleAssignments_Get"] = new() { Seed = static (database, tenant) => ScheduleAssignmentAsync(database, tenant) },
        ["ScheduleAssignments_End"] = new()
        {
            Seed = static (database, tenant) => ScheduleAssignmentAsync(database, tenant),
            Body = static (_, _) => new { validTo = NextScheduleAssignmentEnd() },
            Headers = static _ => Idempotent(),
        },

        // API-Admin-Policies (BLK-F2-003 part 3e): the rotations and their crews. A new rotation names a version of a template of the tenant in its positions,
        // which are free JSON for the contract, so the suite sees no id in its body (ShiftRotationEndpointsTests covers the version of another tenant); the
        // PUT repeats what the seed wrote, so neither the row nor the ETag moves.
        ["ShiftRotations_List"] = new(),
        ["ShiftRotations_Create"] = new()
        {
            Seed = static (database, tenant) => WorkScheduleAsync(database, tenant),
            Body = static (_, ids) => new
            {
                name = "TST-050",
                anchorDate = "2027-01-04",
                positions = new object[] { new { workScheduleVersionId = ids["workScheduleVersionId"], day = "Mon" }, "Rest" },
                crews = new[] { new { crewCode = "A", offsetDays = 0 } },
            },
            Headers = static _ => Idempotent(),
        },
        ["ShiftRotations_Get"] = new() { Seed = static (database, tenant) => ShiftRotationAsync(database, tenant) },
        ["ShiftRotations_Update"] = new()
        {
            Seed = static (database, tenant) => ShiftRotationAsync(database, tenant),
            Body = static (_, _) => new { name = "TST-050", status = "Active", crews = new[] { new { crewCode = "A", offsetDays = 0 } } },
            Headers = static ids => IfMatch(ids),
        },

        // API-Admin-Policies (BLK-F2-003 part 3f): the changes of shift of a worker by date. Each new change takes a day of its own, rest so that no warning of
        // RN-047 asks for acceptWarnings, since a second change of the same day is a 409; a version in its definition is free JSON for the contract, so the
        // suite sees no id in its body (ShiftOverrideEndpointsTests covers the version of another tenant).
        ["ShiftOverrides_List"] = new() { Seed = static (database, tenant) => EmployeeAsync(database, tenant) },
        ["ShiftOverrides_Create"] = new()
        {
            Seed = static (database, tenant) => EmployeeAsync(database, tenant),
            Body = static (_, _) => new { workdayDate = Day(new DateOnly(2027, 3, 1).AddDays(Interlocked.Increment(ref shiftOverrideDays))), definition = "Rest" },
            Headers = static _ => Idempotent(),
        },

        // API-Admin-Policies (BLK-F1-004 part 4e-1): the work modes of a worker and the hybrid calendars. Each new mode starts one day after the one before
        // it, and each new calendar covers one day of its own, so none is refused for its dates; the PUT repeats what the seed wrote, so its ETag stays.
        ["WorkModes_List"] = new() { Seed = static (database, tenant) => EmployeeAsync(database, tenant) },
        ["WorkModes_Create"] = new()
        {
            // A hybrid mode, so that the calendar it names is an id of the body too (one of another tenant does not exist here: 404).
            Seed = static async (database, tenant) =>
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["employeeId"] = (await EmployeeAsync(database, tenant))["employeeId"],
                    ["hybridPatternId"] = (await HybridPatternAsync(database, tenant))["hybridPatternId"],
                },
            Body = static (_, ids) => new
            {
                workMode = "Hybrid",
                hybridPatternId = ids["hybridPatternId"],
                validFrom = Day(new DateOnly(2028, 1, 1).AddDays(Interlocked.Increment(ref workModeDays))),
            },
            Headers = static _ => Idempotent(),
        },
        ["HybridPatterns_List"] = new() { Seed = static (database, tenant) => HybridPatternAsync(database, tenant) },
        ["HybridPatterns_Create"] = new()
        {
            Seed = static async (database, tenant) =>
                new Dictionary<string, string>(StringComparer.Ordinal) { ["ownerId"] = (await TeamAsync(database, tenant))["teamId"] },
            Body = static (_, ids) => NewHybridPattern(ids),
            Headers = static _ => Idempotent(),
        },
        ["HybridPatterns_Get"] = new() { Seed = static (database, tenant) => HybridPatternAsync(database, tenant) },
        ["HybridPatterns_Update"] = new()
        {
            Seed = static (database, tenant) => HybridPatternAsync(database, tenant),
            Body = static (_, _) => new { weekPattern = SeededWeekPattern(), validFrom = "2027-01-04" },
            Headers = static ids => IfMatch(ids),
        },

        // API-Admin-Policies (BLK-F1-005 part 5b): the rules of verification. Each new rule has a name of its own (the name is unique in the tenant); the PUT
        // repeats the name and the rule the seed wrote, so neither the version nor the ETag moves.
        ["VerificationRules_List"] = new(),
        ["VerificationRules_Create"] = new()
        {
            Body = static (_, _) => new { name = StructureCode(), expression = JsonNode.Parse(SeededRule) },
            Headers = static _ => Idempotent(),
        },
        ["VerificationRules_Get"] = new() { Seed = static (database, tenant) => VerificationRuleAsync(database, tenant) },
        ["VerificationRules_Update"] = new()
        {
            Seed = static (database, tenant) => VerificationRuleAsync(database, tenant),
            Body = static (_, ids) => new { name = ids[SeededCode], expression = JsonNode.Parse(SeededRule) },
            Headers = static ids => IfMatch(ids),
        },

        // API-Admin-Organization (BLK-F1-005 part 5c): the groups of policies. Each new group has a name of its own; the PUT repeats what the seed wrote, so
        // the ETag does not move. The members enter and leave once, like those of a team, so both repeat the same key for the same ids; the impact only
        // counts, so it needs no key.
        ["PolicyGroups_List"] = new(),
        ["PolicyGroups_Create"] = new()
        {
            Body = static (_, _) => new { name = StructureCode(), priority = SeededPriority },
            Headers = static _ => Idempotent(),
        },
        ["PolicyGroups_Get"] = new() { Seed = static (database, tenant) => PolicyGroupAsync(database, tenant) },
        ["PolicyGroups_Update"] = new()
        {
            Seed = static (database, tenant) => PolicyGroupAsync(database, tenant),
            Body = static (_, ids) => new { name = ids[SeededCode], priority = SeededPriority },
            Headers = static ids => IfMatch(ids),
        },
        ["PolicyGroups_Impact"] = new()
        {
            Seed = static (database, tenant) => PolicyGroupMemberAsync(database, tenant, member: true),
            Body = static (_, _) => new { date = "2026-10-15" },
        },
        ["PolicyGroupMembers_List"] = new() { Seed = static (database, tenant) => PolicyGroupMemberAsync(database, tenant, member: true) },
        ["PolicyGroupMembers_Add"] = new()
        {
            Seed = static (database, tenant) => PolicyGroupMemberAsync(database, tenant, member: false),
            Body = static (_, ids) => new { employeeId = ids["employeeId"], validFrom = "2026-10-01" },
            Headers = static ids => SameKey("PolicyGroupMembers_Add", ids),
        },
        ["PolicyGroupMembers_End"] = new()
        {
            Seed = static (database, tenant) => PolicyGroupMemberAsync(database, tenant, member: true),
            Body = static (_, _) => new { validTo = "2026-11-01" },
            Headers = static ids => SameKey("PolicyGroupMembers_End", ids),
        },

        // API-Admin-Policies (BLK-F1-005 part 5d): the values of the policies, at the level of a group seeded for each test. The first PUT of a key at a
        // level needs no If-Match, and the second credential repeats exactly the value the first one saved, which changes nothing and answers it again.
        // The PUT is the one both roles of the route may send (BLK-F1-023 part 23f): the explicit operation of the method alternative to the photo of a seeded
        // worker (purpose PhotoAlternative, without a reason; D27), naming a seeded rule equal to the rule of their work site less the photo. Without purpose
        // the route is the configuration of Policy.Configure, which human resources do not hold.
        ["Policies_List"] = new() { Seed = static (database, tenant) => PolicyValueTargetAsync(database, tenant) },
        ["Policies_Set"] = new()
        {
            Seed = static (database, tenant) => PhotoAlternativeTargetAsync(database, tenant),
            Body = static (_, ids) => new
            {
                scopeType = "Employee",
                scopeId = ids["scopeId"],
                validFrom = "2026-10-01",
                value = ids["ruleId"],
                purpose = "PhotoAlternative",
            },
        },

        // The impact of a value at the level of the seeded group (part 5d-3): it only counts, so every credential gets the same answer.
        ["Policies_Impact"] = new()
        {
            Seed = static (database, tenant) => PolicyValueTargetAsync(database, tenant),
            Body = static (_, ids) => new
            {
                policy = "Attendance",
                key = "grace_in_minutes",
                scopeType = "PolicyGroup",
                scopeId = ids["scopeId"],
                validFrom = "2026-10-01",
            },
        },

        // The effective policy of a worker hired and placed since 2026-01-01 (part 5d-2): without a date, today.
        ["EffectivePolicy_Get"] = new() { Seed = static (database, tenant) => EmployeeAsync(database, tenant) },

        // API-Admin-Organization (BLK-F1-007 part 7b): the allowed IP ranges. Each new range is a network of its own in a work site of the tenant (the
        // same active network at the same level is a 409); a second deactivation answers the same range.
        ["AllowedIpRanges_List"] = new()
        {
            Seed = static async (database, tenant) => new Dictionary<string, string>(StringComparer.Ordinal) { ["scopeId"] = (await WorkSiteAsync(database, tenant))["workSiteId"] },
        },
        ["AllowedIpRanges_Create"] = new()
        {
            Seed = static async (database, tenant) => new Dictionary<string, string>(StringComparer.Ordinal) { ["scopeId"] = (await WorkSiteAsync(database, tenant))["workSiteId"] },
            Body = static (_, ids) => new { cidr = RandomNetwork(), label = "TST-050", scopeType = "WorkSite", scopeId = ids["scopeId"], validFrom = "2027-01-01" },
            Headers = static _ => Idempotent(),
        },
        ["AllowedIpRanges_Deactivate"] = new() { Seed = static (database, tenant) => AllowedIpRangeAsync(database, tenant), Headers = static ids => IfMatch(ids) },
        ["AllowedIpRanges_CurrentAddress"] = new(),

        // The invitations of BLK-F1-009 part 9b: a worker with an email (one of the kiosk only gets no code), printed again by each role that may; the
        // print takes no Idempotency-Key, because its response is the codes.
        ["Invitations_List"] = new(),
        ["Invitations_Print"] = new()
        {
            Seed = static (database, tenant) => InvitedEmployeeAsync(database, tenant),
            Body = static (_, ids) => new { employeeIds = new[] { ids[EmployeeIds] } },
        },

        // The invitations by e-mail of part 9e, with e-mail on in this suite (Tst050Tests.StartAsync): a request for a worker with an e-mail, and the resend
        // of an invitation of theirs sent by e-mail 20 minutes ago (the API refuses another within 15). Each answers 202 and nothing is sent: no worker runs.
        ["Invitations_Invite"] = new()
        {
            Seed = static (database, tenant) => InvitedEmployeeAsync(database, tenant),
            Body = static (_, _) => new { channel = "Email" },
            Headers = static _ => Idempotent(),
        },
        ["Invitations_Resend"] = new()
        {
            Seed = static (database, tenant) => EmailInvitationAsync(database, tenant),
            Body = static (_, ids) => new { invitationIds = new[] { ids[InvitationIds] } },
            Headers = static _ => Idempotent(),
        },

        // The CSV imports of part 9f-2a (D57): the suite sends JSON, never a multipart, so an upload answers 415 to every role that may, before it reserves
        // anything; the state of an import uploaded by somebody else, and its errors (part 9f-2b-2), which the administrator of the whole tenant reads.
        ["Imports_Create"] = new() { Headers = static _ => Idempotent() },
        ["Imports_Get"] = new() { Seed = static (database, tenant) => ImportAsync(database, tenant) },
        ["Imports_ListErrors"] = new() { Seed = static (database, tenant) => ImportAsync(database, tenant) },

        // The admission of the confirmation (part 9g-1), with imports on in this suite: a validated import just uploaded by somebody else. It is
        // admitted once, so it repeats the same key for the same ids and the second credential gets the first answer again (07 §1.4).
        ["Imports_Commit"] = new()
        {
            Seed = static (database, tenant) => ImportAsync(database, tenant, "Validated"),
            Body = static (_, _) => new { mode = "ValidOnly" },
            Headers = static ids => SameKey("Imports_Commit", ids),
        },

        // API-Geofences (BLK-F1-010 part 10b-1): a new geofence with a name of its own on each call (one active name per work site); a PUT repeats the
        // seeded name and circle, so it writes no version, and a second deactivation answers the same geofence.
        ["Geofences_List"] = new() { Seed = static (database, tenant) => WorkSiteAsync(database, tenant) },
        ["Geofences_Create"] = new()
        {
            Seed = static (database, tenant) => WorkSiteAsync(database, tenant),
            Body = static (_, _) => GeofenceBody("TST-050 " + Guid.NewGuid().ToString("N")),
            Headers = static _ => Idempotent(),
        },
        ["Geofences_Update"] = new()
        {
            Seed = static (database, tenant) => GeofenceAsync(database, tenant),
            Body = static (_, _) => GeofenceBody(SeededGeofenceName),
            Headers = static ids => IfMatch(ids),
        },
        ["Geofences_Deactivate"] = new() { Seed = static (database, tenant) => GeofenceAsync(database, tenant), Headers = static ids => IfMatch(ids) },
        ["Geofences_Versions"] = new() { Seed = static (database, tenant) => GeofenceAsync(database, tenant) },

        // The simulation (part 10b-2) reads only: a point of the seeded work site, which has no geofence, is Indeterminate.
        ["Geofences_Evaluate"] = new()
        {
            Seed = static (database, tenant) => WorkSiteAsync(database, tenant),
            Body = static (_, ids) => new { workSiteId = ids["workSiteId"], lat = 25.6866m, lon = -100.3161m, accuracyM = 15 },
        },
    };

    /// <summary>The values of a path that names no id (nothing to seed).</summary>
    private static Task<IReadOnlyDictionary<string, string>> PathOf(params (string Name, string Value)[] values) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(values.ToDictionary(static value => value.Name, static value => value.Value, StringComparer.Ordinal));

    /// <summary>The name of the seeded geofences, which a PUT of the fixture repeats.</summary>
    private const string SeededGeofenceName = "TST-050";

    /// <summary>The circle of the seeded geofences as the API writes its Feature (the center as given, the radius in the properties).</summary>
    private const string SeededGeofenceJson =
        """{"type":"Feature","geometry":{"type":"Point","coordinates":[-100.3161,25.6866]},"properties":{"shape":"Circle","radiusM":150}}""";

    /// <summary>The priority of the seeded groups and of the bodies.</summary>
    private const int SeededPriority = 10;

    /// <summary>The rule of the seeds and the bodies, exactly as the API writes it (the default rule of 02 §4.1), so a PUT that repeats it changes nothing.</summary>
    private const string SeededRule =
        """{"byWorkMode":{"OnSite":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["RotatingQr","Geofence"]}]}},"Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},"Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}}}""";

    /// <summary><see cref="SeededRule"/> with the photo of evidence on site: the rule whose method alternative to the photo is <see cref="SeededRule"/> (D27).</summary>
    private const string SeededRuleWithPhoto =
        """{"byWorkMode":{"OnSite":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["RotatingQr","Geofence"]},{"anyOf":["SelfieEvidence"]}]}},"Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},"Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}}}""";

    /// <summary>The first day of the next work mode of the fixture: each call one day later, so each one starts after the last mode of the worker.</summary>
    private static int workModeDays;

    /// <summary>The day of the next change of shift of the fixture: each call one day later, so none is a second change of the same day (409).</summary>
    private static int shiftOverrideDays;

    /// <summary>The day of the next anchored chain of the fixture: each call one day later, so each one has its own anchor and only its own leaf.</summary>
    private static int anchoredDays;

    /// <summary>The day of the next calendar of the fixture: each call one day later, so no calendar of the team overlaps the one before it.</summary>
    private static int hybridPatternDays;

    /// <summary>The days of the calendars the seed writes: remote on Monday and Friday (keys as written, which a dictionary keeps).</summary>
    private static Dictionary<string, string> SeededWeekPattern() => new(StringComparer.Ordinal) { ["Mon"] = "Remote", ["Fri"] = "Remote" };

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A new calendar of one day of the team of the seed.</summary>
    private static object NewHybridPattern(IReadOnlyDictionary<string, string> ids)
    {
        var day = new DateOnly(2028, 1, 1).AddDays(Interlocked.Increment(ref hybridPatternDays));
        return new { ownerType = "Team", ownerId = ids["ownerId"], weekPattern = SeededWeekPattern(), validFrom = Day(day), validTo = Day(day.AddDays(1)) };
    }

    /// <summary>A calendar without end of a new team of the tenant from 2027-01-04 with the days of <see cref="SeededWeekPattern"/> (as the owner, through RLS).</summary>
    private static async Task<IReadOnlyDictionary<string, string>> HybridPatternAsync(TestDatabase database, TenantId tenant)
    {
        var team = (await TeamAsync(database, tenant))["teamId"];
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sched.HybridPattern (Id, TenantId, OwnerType, OwnerId, WeekPatternJson, ValidFrom)
            OUTPUT inserted.RowVersion
            VALUES (@id, @tenant, 'Team', @team, N'{"Mon":"Remote","Fri":"Remote"}', '2027-01-04');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@team", Guid.Parse(team));
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["hybridPatternId"] = id.ToString(),
            ["ownerId"] = team,
            [Etag] = EntityTags.Format(version),
        };
    }

    /// <summary>The day of the next assignment of the fixture: each call one day later, so no assignment overlaps the one before it.</summary>
    private static int scheduleAssignmentDays;

    /// <summary>The end of the next call to end an assignment: each call one day earlier, so each one shortens it.</summary>
    private static int scheduleAssignmentEnds;

    /// <summary>A new assignment of one day to the work site of the seed, with its template or with its rotation and the crew of the seed.</summary>
    private static object NewScheduleAssignment(IReadOnlyDictionary<string, string> ids, bool rotation)
    {
        var day = new DateOnly(2028, 1, 1).AddDays(Interlocked.Increment(ref scheduleAssignmentDays));
        var validFrom = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var validTo = day.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return rotation
            ? new { targetType = "WorkSite", targetId = ids["targetId"], shiftRotationId = ids["shiftRotationId"], crewCode = "A", validFrom, validTo }
            : new { targetType = "WorkSite", targetId = ids["targetId"], workScheduleId = ids["workScheduleId"], validFrom, validTo };
    }

    private static string NextScheduleAssignmentEnd() =>
        new DateOnly(2099, 12, 31).AddDays(-Interlocked.Increment(ref scheduleAssignmentEnds)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// A work site, a template of the tenant (from 2027-01-04) and a rotation of its version, by the names of the body and the query of the assignments.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> AssignableAsync(TestDatabase database, TenantId tenant)
    {
        var schedule = await WorkScheduleAsync(database, tenant);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["targetId"] = (await WorkSiteAsync(database, tenant))["workSiteId"],
            ["workScheduleId"] = schedule["workScheduleId"],
            ["shiftRotationId"] = (await ShiftRotationAsync(database, tenant, schedule["workScheduleVersionId"]))["shiftRotationId"],
        };
    }

    /// <summary>
    /// An active rotation of the tenant with crew <c>A</c> (offset 0) of two days, the Monday of a version of a template and rest (as the owner, through RLS;
    /// the canonical form of <c>ShiftRotationJson</c>), with the ETag of its row; it names the version given, or that of a new template.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> ShiftRotationAsync(TestDatabase database, TenantId tenant, string? version = null)
    {
        version ??= (await WorkScheduleAsync(database, tenant))["workScheduleVersionId"];
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @version TABLE (RowVersion binary(8));
            INSERT INTO sched.ShiftRotation (Id, TenantId, Name, CycleLengthDays, AnchorDate, PositionsJson, Status)
            OUTPUT inserted.RowVersion INTO @version
            VALUES (@id, @tenant, N'TST-050', 2, '2027-01-04', @positions, 'Active');
            INSERT INTO sched.ShiftRotationCrew (TenantId, ShiftRotationId, CrewCode, OffsetDays) VALUES (@tenant, @id, 'A', 0);
            SELECT RowVersion FROM @version;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@positions", $$"""[{"workScheduleVersionId":"{{Guid.Parse(version)}}","day":"Mon"},"Rest"]""");
        var row = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["shiftRotationId"] = id.ToString(),
            ["workScheduleVersionId"] = version,
            [Etag] = EntityTags.Format(row),
        };
    }

    /// <summary>An assignment without end of a template to a work site of the tenant from 2027-01-04 (as the owner, through RLS).</summary>
    private static async Task<IReadOnlyDictionary<string, string>> ScheduleAssignmentAsync(TestDatabase database, TenantId tenant)
    {
        var ids = new Dictionary<string, string>(await AssignableAsync(database, tenant), StringComparer.Ordinal);
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sched.ScheduleAssignment (Id, TenantId, TargetType, TargetId, WorkScheduleId, ValidFrom)
            VALUES (@id, @tenant, 'WorkSite', @target, @schedule, '2027-01-04');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@target", Guid.Parse(ids["targetId"]));
        command.Parameters.AddWithValue("@schedule", Guid.Parse(ids["workScheduleId"]));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        ids["scheduleAssignmentId"] = id.ToString();
        return ids;
    }

    /// <summary>The days of the calendars of the fixture: the ones its seed writes.</summary>
    private static object[] HolidayEntries() => [new { date = "2027-12-12", kind = "Company", name = "TST-050", legalBasis = (string?)null }];

    /// <summary>A calendar of a new work site of the tenant with the days of <see cref="HolidayEntries"/> (as the owner, through RLS).</summary>
    private static async Task<IReadOnlyDictionary<string, string>> HolidayCalendarAsync(TestDatabase database, TenantId tenant)
    {
        var workSite = (await WorkSiteAsync(database, tenant))["workSiteId"];
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @version TABLE (RowVersion binary(8));
            INSERT INTO sched.HolidayCalendar (Id, TenantId, Name, ScopeType, ScopeId, Status)
            OUTPUT inserted.RowVersion INTO @version
            VALUES (@id, @tenant, N'TST-050', 'WorkSite', @site, 'Active');
            INSERT INTO sched.HolidayCalendarEntry (Id, TenantId, HolidayCalendarId, HolidayDate, Kind, Name) VALUES (@entry, @tenant, @id, '2027-12-12', 'Company', N'TST-050');
            SELECT RowVersion FROM @version;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@entry", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@site", Guid.Parse(workSite));
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["holidayCalendarId"] = id.ToString(),
            ["scopeId"] = workSite,
            [Etag] = EntityTags.Format(version),
        };
    }

    /// <summary>
    /// An active legal hold on a new work site of the tenant for the coordinates (as the owner, through RLS), placed long before the calls, with its
    /// version.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> LegalHoldAsync(TestDatabase database, TenantId tenant)
    {
        var workSite = (await WorkSiteAsync(database, tenant))["workSiteId"];
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @version TABLE (RowVersion binary(8));
            INSERT INTO compl.LegalHold (Id, TenantId, ScopeType, ScopeId, CaseReference, Reason, Status, PlacedByUserId, PlacedAtUtc)
            OUTPUT inserted.RowVersion INTO @version
            VALUES (@id, @tenant, 'WorkSite', @site, N'TST-050', N'TST-050', 'Active', @user, '2026-06-01T12:00:00');
            INSERT INTO compl.LegalHoldCategory (TenantId, LegalHoldId, DataCategory) VALUES (@tenant, @id, 'Location');
            SELECT RowVersion FROM @version;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@site", Guid.Parse(workSite));
        command.Parameters.AddWithValue("@user", Guid.CreateVersion7());
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["legalHoldId"] = id.ToString(),
            [Etag] = EntityTags.Format(version),
        };
    }

    private static async Task<IReadOnlyDictionary<string, string>> VerificationRuleAsync(TestDatabase database, TenantId tenant, string expression = SeededRule)
    {
        var id = Guid.CreateVersion7();
        var name = StructureCode();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.VerificationRule (Id, TenantId, Name, Version, ExpressionJson, FailureAction, Status)
            OUTPUT inserted.RowVersion
            VALUES (@id, @tenant, @name, 1, @rule, 'Flag', 'Active');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@rule", expression);
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ruleId"] = id.ToString(),
            [SeededCode] = name,
            [Etag] = EntityTags.Format(version),
        };
    }

    /// <summary>An active range of the whole tenant, with its version.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> AllowedIpRangeAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        var third = System.Random.Shared.Next(0, 256);
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.AllowedIpRange (Id, TenantId, ScopeType, Cidr, Family, RangeStart, RangeEnd, Label, ValidFrom, Status)
            OUTPUT inserted.RowVersion
            VALUES (@id, @tenant, 'Tenant', @cidr, 4, @start, @end, N'TST-050', '2027-01-01', 'Active');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@cidr", $"198.51.{third}.0/24");
        command.Parameters.AddWithValue("@start", new byte[] { 198, 51, (byte)third, 0 });
        command.Parameters.AddWithValue("@end", new byte[] { 198, 51, (byte)third, 255 });
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["rangeId"] = id.ToString(),
            [Etag] = EntityTags.Format(version),
        };
    }

    /// <summary>An active geofence with its circle in force on a new work site of the tenant, with the ETag of the geofence.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> GeofenceAsync(TestDatabase database, TenantId tenant)
    {
        var site = await WorkSiteAsync(database, tenant);
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @version TABLE (RowVersion binary(8));
            INSERT INTO org.Geofence (Id, TenantId, WorkSiteId, Name, Status) OUTPUT inserted.RowVersion INTO @version VALUES (@id, @tenant, @site, @name, 'Active');
            INSERT INTO org.GeofenceVersion (Id, TenantId, GeofenceId, Shape, CenterLatitude, CenterLongitude, RadiusM, Area, GeoJson, ValidFromUtc)
            VALUES (NEWID(), @tenant, @id, 'Circle', 25.6866, -100.3161, 150, geography::Point(25.6866, -100.3161, 4326), @json, '2026-12-01T00:00:00');
            SELECT RowVersion FROM @version;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@site", Guid.Parse(site["workSiteId"]));
        command.Parameters.AddWithValue("@name", SeededGeofenceName);
        command.Parameters.AddWithValue("@json", SeededGeofenceJson);
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["geofenceId"] = id.ToString(),
            [Etag] = EntityTags.Format(version),
        };
    }

    private static object GeofenceBody(string name) =>
        new { name, shape = "Circle", center = new { type = "Point", coordinates = new[] { -100.3161m, 25.6866m } }, radiusM = 150 };

    /// <summary>A /24 of its own for each new range: two equal active networks at the same level are a 409.</summary>
    private static string RandomNetwork() => $"10.{System.Random.Shared.Next(0, 256)}.{System.Random.Shared.Next(0, 256)}.0/24";

    private static async Task<IReadOnlyDictionary<string, string>> PolicyGroupAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        var name = StructureCode();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.PolicyGroup (Id, TenantId, Name, Priority, MembershipMode, Status)
            OUTPUT inserted.RowVersion
            VALUES (@id, @tenant, @name, @priority, 'Manual', 'Active');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@priority", SeededPriority);
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["policyGroupId"] = id.ToString(),
            [SeededCode] = name,
            [Etag] = EntityTags.Format(version),
        };
    }

    /// <summary>The key of the values of TST-050 (<c>Attendance.grace_in_minutes</c>, a number) and a group of policies as the level that sets it.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> PolicyValueTargetAsync(TestDatabase database, TenantId tenant)
    {
        var group = await PolicyGroupAsync(database, tenant);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["policy"] = "Attendance",
            ["key"] = "grace_in_minutes",
            ["scopeId"] = group["policyGroupId"],
        };
    }

    /// <summary>
    /// The key <c>Verification.rule_id</c>, a seeded worker whose work site (one of their own) asks for <see cref="SeededRule"/> and the photo since
    /// 1-jan-2026, and a seeded active rule equal to <see cref="SeededRule"/>: exactly the rule in force less the photo, so it is the method alternative to
    /// the photo for the worker (D27, part 23f).
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> PhotoAlternativeTargetAsync(TestDatabase database, TenantId tenant)
    {
        var employee = await EmployeeAsync(database, tenant);
        var withPhoto = await VerificationRuleAsync(database, tenant, SeededRuleWithPhoto);
        await using (var connection = await database.OpenAsync(tenant))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO org.PolicyValue (Id, TenantId, Policy, [Key], ValueJson, ScopeType, ScopeId, ValidFrom, ChangeReason)
                VALUES (@id, @tenant, 'Verification', 'rule_id', @value, 'WorkSite', @site, '2026-01-01', N'Regla del centro');
                """;
            command.Parameters.AddWithValue("@id", Guid.CreateVersion7());
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            command.Parameters.AddWithValue("@value", $"\"{withPhoto["ruleId"]}\"");
            command.Parameters.AddWithValue("@site", Guid.Parse(employee["workSiteId"]));
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var rule = await VerificationRuleAsync(database, tenant);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["policy"] = "Verification",
            ["key"] = "rule_id",
            ["scopeId"] = employee["employeeId"],
            ["ruleId"] = rule["ruleId"],
        };
    }

    /// <summary>A group of policies and a seeded worker; with the worker in the group since 1-oct-2026 if <paramref name="member"/>.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> PolicyGroupMemberAsync(TestDatabase database, TenantId tenant, bool member)
    {
        var employee = await EmployeeAsync(database, tenant);
        var group = await PolicyGroupAsync(database, tenant);
        if (member)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO org.PolicyGroupMembership (TenantId, PolicyGroupId, EmployeeId, ValidFrom, Source)
                VALUES (@tenant, @group, @employee, '2026-10-01', 'Manual');
                """;
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            command.Parameters.AddWithValue("@group", Guid.Parse(group["policyGroupId"]));
            command.Parameters.AddWithValue("@employee", Guid.Parse(employee["employeeId"]));
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        return new Dictionary<string, string>(StringComparer.Ordinal) { ["policyGroupId"] = group["policyGroupId"], ["employeeId"] = employee["employeeId"] };
    }

    /// <summary>The id of the body of <c>POST /punches</c>, by its path in the body.</summary>
    private const string ClientPunchId = "envelope.clientPunchId";

    /// <summary>
    /// The body of an online web punch with that key. Fixed but for the key, so the same key sent again by the same person is the same envelope (a duplicate,
    /// RN-023), whichever credential sends it.
    /// </summary>
    internal static object WebPunch(string clientPunchId) => new
    {
        envelope = new
        {
            v = 1,
            clientPunchId,
            type = "ClockIn",
            breakType = (string?)null,
            time = new { deviceWallClock = "2027-01-15T09:02:30.000-06:00" },
            captureTz = "America/Mexico_City",
            appVersion = "tst-050",
        },
        signature = (string?)null,
    };

    /// <summary>The ids of the employers of the body of a work site, by their path in the body.</summary>
    private const string EmployerIds = "employerIds[]";

    private const string EmployeeIds = "employeeIds[]";

    private const string InvitationIds = "invitationIds[]";

    private const string WorkSiteIds = "workSiteIds[]";

    private const string PunchIds = "punchIds[]";

    // Values of a seed that are not ids: the version of the row for If-Match, and the unique keys a PUT repeats.
    private const string Etag = "etag";
    private const string SeededRfc = "rfc";
    private const string SeededCode = "code";

    /// <summary>
    /// The address of the seeds and the bodies, exactly as <c>PostalAddress.ToJson</c> writes it (ASCII, so no character is escaped), so a PUT that repeats
    /// it changes nothing.
    /// </summary>
    private const string AddressJson =
        """{"street":"Calle Uno","exteriorNumber":"1","neighborhood":"Centro","postalCode":"06000","municipality":"Cuauhtemoc","stateCode":"09"}""";

    private static object Address() =>
        new { street = "Calle Uno", exteriorNumber = "1", neighborhood = "Centro", postalCode = "06000", municipality = "Cuauhtemoc", stateCode = "09" };

    private static object EmployerBody(string rfc) =>
        new { legalName = "TST-050", rfc, personType = "Moral", fiscalAddress = Address(), jurisdiction = "Federal" };

    private static object WorkSiteBody(string code, string employerId) =>
        new { code, name = "TST-050", kind = "Office", address = Address(), timeZone = "America/Mexico_City", employerIds = new[] { employerId } };

    private static Dictionary<string, string> Idempotent() =>
        new Dictionary<string, string>(StringComparer.Ordinal) { ["Idempotency-Key"] = Guid.NewGuid().ToString() };

    private static Dictionary<string, string> IfMatch(IReadOnlyDictionary<string, string> ids) =>
        new Dictionary<string, string>(StringComparer.Ordinal) { [EntityTags.IfMatchHeader] = ids[Etag], ["Idempotency-Key"] = Guid.NewGuid().ToString() };

    /// <summary>A fresh RFC of a legal person: three random letters, a date and a random homoclave.</summary>
    private static string Rfc() => Random(3, "ABCDEFGHIJKLMNOPQRSTUVWXYZ") + "990101" + Random(3, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789");

    private static string RegistrationNumber() => "Y" + Random(10, "0123456789");

    private static string StructureCode() => "TST-" + Random(12, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789");

    private static string Random(int length, string alphabet) =>
        string.Create(length, alphabet, static (span, letters) => System.Random.Shared.GetItems(letters.AsSpan(), span));

    /// <summary>An active employer of the tenant (as the owner, through RLS), with its version.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> EmployerAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        var rfc = Rfc();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, FiscalAddressJson, Jurisdiction, Status)
            OUTPUT inserted.RowVersion
            VALUES (@id, @tenant, N'TST-050', @rfc, 'Moral', @address, 'Federal', 'Active');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@rfc", rfc);
        command.Parameters.AddWithValue("@address", AddressJson);
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["employerId"] = id.ToString(),
            [EmployerIds] = id.ToString(),
            [SeededRfc] = rfc,
            [Etag] = EntityTags.Format(version),
        };
    }

    /// <summary>An active work site of the tenant where a new employer operates, with the version of the work site.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> WorkSiteAsync(TestDatabase database, TenantId tenant)
    {
        var employer = await EmployerAsync(database, tenant);
        var id = Guid.CreateVersion7();
        var code = StructureCode();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            OUTPUT inserted.RowVersion
            VALUES (@id, @tenant, @code, N'TST-050', 'Office', @address, 'America/Mexico_City', 'Active');
            INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @id, @employer, '2026-01-01');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@code", code);
        command.Parameters.AddWithValue("@address", AddressJson);
        command.Parameters.AddWithValue("@employer", Guid.Parse(employer["employerId"]));
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(employer, StringComparer.Ordinal)
        {
            ["workSiteId"] = id.ToString(),
            [SeededCode] = code,
            [Etag] = EntityTags.Format(version),
        };
    }

    /// <summary>The filters of the board of the day: an active work site and an active department of the tenant.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> BoardFiltersAsync(TestDatabase database, TenantId tenant) =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["workSiteId"] = (await WorkSiteAsync(database, tenant))["workSiteId"],
            ["departmentId"] = (await DepartmentAsync(database, tenant))["departmentId"],
        };

    /// <summary>The code of a report and a value of each filter of <c>GET /reports/{reportCode}</c> in the tenant: a worker, their units, a team and a manager.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> ReportFiltersAsync(TestDatabase database, TenantId tenant)
    {
        var employee = await EmployeeAsync(database, tenant);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["reportCode"] = "attendance",
            ["employerId"] = employee["employment.employerId"],
            ["workSiteId"] = employee["workSiteId"],
            ["departmentId"] = employee["departmentId"],
            ["teamId"] = (await TeamAsync(database, tenant))["teamId"],
            ["managerId"] = (await EmployeeAsync(database, tenant))["employeeId"],
            ["employeeId"] = employee["employeeId"],
        };
    }

    /// <summary>An active registration of a new employer of the tenant.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> RegistrationAsync(TestDatabase database, TenantId tenant)
    {
        var employer = await EmployerAsync(database, tenant);
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.EmployerRegistration (Id, TenantId, EmployerId, RegistrationNumber, Status)
            VALUES (@id, @tenant, @employer, @number, 'Active');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employer", Guid.Parse(employer["employerId"]));
        command.Parameters.AddWithValue("@number", RegistrationNumber());
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return new Dictionary<string, string>(employer, StringComparer.Ordinal) { ["registrationId"] = id.ToString() };
    }

    /// <summary>
    /// An active department of the tenant under an active root, with the closure of both and the version of the department: the parent its move repeats,
    /// the parent a new department hangs from, and a leaf that deactivates.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> DepartmentAsync(TestDatabase database, TenantId tenant)
    {
        var parent = Guid.CreateVersion7();
        var id = Guid.CreateVersion7();
        var code = StructureCode();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Department (Id, TenantId, ParentId, Code, Name, Status) VALUES (@parent, @tenant, NULL, @parentCode, N'TST-050', 'Active');
            INSERT INTO org.Department (Id, TenantId, ParentId, Code, Name, Status)
            OUTPUT inserted.RowVersion
            VALUES (@id, @tenant, @parent, @code, N'TST-050', 'Active');
            INSERT INTO org.DepartmentClosure (TenantId, AncestorId, DescendantId, Depth)
            VALUES (@tenant, @parent, @parent, 0), (@tenant, @id, @id, 0), (@tenant, @parent, @id, 1);
            """;
        command.Parameters.AddWithValue("@parent", parent);
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@parentCode", StructureCode());
        command.Parameters.AddWithValue("@code", code);
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["departmentId"] = id.ToString(),
            ["parentId"] = parent.ToString(),
            [SeededCode] = code,
            [Etag] = EntityTags.Format(version),
        };
    }

    /// <summary>An active team of the tenant, with its version; led by a seeded worker if <paramref name="led"/>.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> TeamAsync(TestDatabase database, TenantId tenant, bool led = false)
    {
        var id = Guid.CreateVersion7();
        Guid? leader = led ? Guid.Parse((await EmployeeAsync(database, tenant))["employeeId"]) : null;
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Team (Id, TenantId, Name, LeaderEmployeeId, Status) OUTPUT inserted.RowVersion VALUES (@id, @tenant, N'TST-050', @leader, 'Active');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@leader", (object?)leader ?? DBNull.Value);
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        var ids = new Dictionary<string, string>(StringComparer.Ordinal) { ["teamId"] = id.ToString(), [Etag] = EntityTags.Format(version) };
        if (leader is { } leaderId)
        {
            ids["leaderEmployeeId"] = leaderId.ToString();
        }

        return ids;
    }

    /// <summary>A team and a seeded worker; with the worker in the team since 1-oct-2026 if <paramref name="member"/>.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> TeamMemberAsync(TestDatabase database, TenantId tenant, bool member)
    {
        var employee = await EmployeeAsync(database, tenant);
        var team = await TeamAsync(database, tenant);
        if (member)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO org.TeamMembership (TenantId, TeamId, EmployeeId, ValidFrom) VALUES (@tenant, @team, @employee, '2026-10-01');";
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            command.Parameters.AddWithValue("@team", Guid.Parse(team["teamId"]));
            command.Parameters.AddWithValue("@employee", Guid.Parse(employee["employeeId"]));
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        return new Dictionary<string, string>(StringComparer.Ordinal) { ["teamId"] = team["teamId"], ["employeeId"] = employee["employeeId"] };
    }

    /// <summary>The <c>If-Match</c> of the seed with the same key for the same ids (<see cref="SameKey"/>): a transition of a resource of configuration that applies once.</summary>
    private static Dictionary<string, string> IfMatchSameKey(string operation, IReadOnlyDictionary<string, string> ids) =>
        new(SameKey(operation, ids), StringComparer.Ordinal) { [EntityTags.IfMatchHeader] = ids[Etag] };

    /// <summary>
    /// An agreement with a complete draft for a new employer of the tenant (as the owner, through RLS), with its version, and, when
    /// <paramref name="published"/>, its version 1 in force instead of the draft.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> AgreementAsync(TestDatabase database, TenantId tenant, bool published) =>
        await AgreementOfAsync(database, tenant, (await EmployerAsync(database, tenant))["employerId"], published);

    /// <summary>
    /// The agreement of the employer of <paramref name="employee"/> (the worker the caller is in the tenant), with its version 1 in force: the version the
    /// person has pending, and its <c>contentSha256</c> (part 20f-1).
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> OwnAgreementAsync(TestDatabase database, TenantId tenant, Guid employee)
    {
        string employer;
        await using (var connection = await database.OpenAsync(tenant))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT EmployerId FROM org.Employment WHERE EmployeeId = @employee;";
            command.Parameters.AddWithValue("@employee", employee);
            employer = ((Guid)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!).ToString();
        }

        return await AgreementOfAsync(database, tenant, employer, published: true);
    }

    /// <summary>The agreement of <paramref name="employer"/> with a draft or, when <paramref name="published"/>, with its version 1 in force instead.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> AgreementOfAsync(TestDatabase database, TenantId tenant, string employer, bool published)
    {
        var id = Guid.CreateVersion7();
        var versionId = Guid.CreateVersion7();
        var content = AgreementDrafts.Complete();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = published
            ? """
                INSERT INTO compl.TimeRecordingAgreement (Id, TenantId, EmployerId, Title) VALUES (@id, @tenant, @employer, N'TST-050');
                INSERT INTO compl.TimeRecordingAgreementVersion (Id, TenantId, AgreementId, VersionNumber, Status, ContentMarkdown, ContentSha256, SectionsChecklistJson,
                    IsSubstantial, PublishedAtUtc, PublishedByUserId)
                VALUES (@version, @tenant, @id, 1, 'Published', @content, @hash, @sections, 1, SYSUTCDATETIME(), NEWID());
                SELECT RowVersion FROM compl.TimeRecordingAgreement WHERE Id = @id;
                """
            : """
                INSERT INTO compl.TimeRecordingAgreement (Id, TenantId, EmployerId, Title, DraftMarkdown) OUTPUT inserted.RowVersion
                VALUES (@id, @tenant, @employer, N'TST-050', @content);
                """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@version", versionId);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employer", Guid.Parse(employer));
        command.Parameters.AddWithValue("@content", content);
        command.Parameters.AddWithValue("@hash", SHA256.HashData(Encoding.UTF8.GetBytes(content)));
        command.Parameters.AddWithValue("@sections", JsonSerializer.Serialize(DocumentSections.Agreement.Select(static section => section.Key)));
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        var ids = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["agreementId"] = id.ToString(),
            ["employerId"] = employer,
            [Etag] = EntityTags.Format(version),
        };
        if (published)
        {
            ids["versionId"] = versionId.ToString();
            ids["contentSha256"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
        }

        return ids;
    }

    /// <summary>The data contact of the seeded privacy notices (PRV-036): an office, not a person.</summary>
    private const string PrivacyNoticeContact = "Oficina de datos personales, datos@empresa.example";

    /// <summary>
    /// The privacy notices of a new employer of the tenant (as the owner, through RLS), with their version: a data contact and a full draft that can be published
    /// as it is or, when <paramref name="published"/>, its full version 1 in force instead of the draft.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> PrivacyNoticeAsync(TestDatabase database, TenantId tenant, bool published)
    {
        var employer = (await EmployerAsync(database, tenant))["employerId"];
        var id = Guid.CreateVersion7();
        var versionId = Guid.CreateVersion7();
        var content = DocumentTemplate.Canonical(PrivacyNoticeDrafts.Full());
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = published
            ? """
                INSERT INTO compl.PrivacyNotice (Id, TenantId, EmployerId, DataContact) VALUES (@id, @tenant, @employer, @contact);
                INSERT INTO compl.PrivacyNoticeVersion (Id, TenantId, PrivacyNoticeId, Kind, VersionNumber, Status, ContentMarkdown, ContentSha256, SectionsChecklistJson,
                    IsSubstantial, PublishedAtUtc, PublishedByUserId)
                VALUES (@version, @tenant, @id, 'Full', 1, 'Published', @content, @hash, @sections, 1, SYSUTCDATETIME(), NEWID());
                SELECT RowVersion FROM compl.PrivacyNotice WHERE Id = @id;
                """
            : """
                INSERT INTO compl.PrivacyNotice (Id, TenantId, EmployerId, DataContact, FullDraftMarkdown) OUTPUT inserted.RowVersion
                VALUES (@id, @tenant, @employer, @contact, @content);
                """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@version", versionId);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employer", Guid.Parse(employer));
        command.Parameters.AddWithValue("@contact", PrivacyNoticeContact);
        command.Parameters.AddWithValue("@content", content);
        command.Parameters.AddWithValue("@hash", SHA256.HashData(Encoding.UTF8.GetBytes(content)));
        command.Parameters.AddWithValue("@sections", JsonSerializer.Serialize(DocumentSections.FullPrivacyNotice.Select(static section => section.Key)));
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        var ids = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["privacyNoticeId"] = id.ToString(),
            ["employerId"] = employer,
            [Etag] = EntityTags.Format(version),
        };
        if (published)
        {
            ids["versionId"] = versionId.ToString();
        }

        return ids;
    }

    /// <summary>The privacy notice of a new employer of the tenant, with its versions 1 in force (<see cref="NoticeOfAsync"/>).</summary>
    private static async Task<IReadOnlyDictionary<string, string>> NoticeOfNewEmployerAsync(TestDatabase database, TenantId tenant, string kind) =>
        await NoticeOfAsync(database, tenant, (await EmployerAsync(database, tenant))["employerId"], kind);

    /// <summary>The privacy notice of the employer of the worker, with its versions 1 in force (<see cref="NoticeOfAsync"/>).</summary>
    private static async Task<IReadOnlyDictionary<string, string>> OwnNoticeAsync(TestDatabase database, TenantId tenant, Guid employee, string kind)
    {
        string employer;
        await using (var connection = await database.OpenAsync(tenant))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT EmployerId FROM org.Employment WHERE EmployeeId = @employee;";
            command.Parameters.AddWithValue("@employee", employee);
            employer = ((Guid)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!).ToString();
        }

        return await NoticeOfAsync(database, tenant, employer, kind);
    }

    /// <summary>
    /// The privacy notice of <paramref name="employer"/> with its full and simplified versions 1 in force; the ids name the version of
    /// <paramref name="kind"/>, with the hash of its text, and the purpose of a consent.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> NoticeOfAsync(TestDatabase database, TenantId tenant, string employer, string kind)
    {
        var id = Guid.CreateVersion7();
        var fullId = Guid.CreateVersion7();
        var simplifiedId = Guid.CreateVersion7();
        var full = DocumentTemplate.Canonical(PrivacyNoticeDrafts.Full());
        var simplified = DocumentTemplate.Canonical(PrivacyNoticeDrafts.Simplified());
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO compl.PrivacyNotice (Id, TenantId, EmployerId, DataContact) VALUES (@id, @tenant, @employer, @contact);
            INSERT INTO compl.PrivacyNoticeVersion (Id, TenantId, PrivacyNoticeId, Kind, VersionNumber, Status, ContentMarkdown, ContentSha256, SectionsChecklistJson,
                IsSubstantial, PublishedAtUtc, PublishedByUserId)
            VALUES (@full, @tenant, @id, 'Full', 1, 'Published', @fullContent, @fullHash, @sections, 1, SYSUTCDATETIME(), NEWID()),
                (@simplified, @tenant, @id, 'Simplified', 1, 'Published', @simplifiedContent, @simplifiedHash, '[]', 1, SYSUTCDATETIME(), NEWID());
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@full", fullId);
        command.Parameters.AddWithValue("@simplified", simplifiedId);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employer", Guid.Parse(employer));
        command.Parameters.AddWithValue("@contact", PrivacyNoticeContact);
        command.Parameters.AddWithValue("@fullContent", full);
        command.Parameters.AddWithValue("@fullHash", SHA256.HashData(Encoding.UTF8.GetBytes(full)));
        command.Parameters.AddWithValue("@simplifiedContent", simplified);
        command.Parameters.AddWithValue("@simplifiedHash", SHA256.HashData(Encoding.UTF8.GetBytes(simplified)));
        command.Parameters.AddWithValue("@sections", JsonSerializer.Serialize(DocumentSections.FullPrivacyNotice.Select(static section => section.Key)));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        var (versionId, content) = kind == "Full" ? (fullId, full) : (simplifiedId, simplified);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["versionId"] = versionId.ToString(),
            ["contentSha256"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content))),
            ["purpose"] = "Location",
        };
    }

    /// <summary>
    /// The same <c>Idempotency-Key</c> for the same ids: an action that only applies once (a termination, a rehire) answers its own tenant with 2xx for
    /// every credential of the isolation suite because the second one repeats the request and the record of the key answers it again (07 §1.4); the ids of
    /// another tenant, or mixed ones, make another key.
    /// </summary>
    private static Dictionary<string, string> SameKey(string operation, IReadOnlyDictionary<string, string> ids)
    {
        var text = operation + "|" + string.Join("|", ids.OrderBy(static pair => pair.Key, StringComparer.Ordinal).Select(static pair => $"{pair.Key}={pair.Value}"));
        var key = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["Idempotency-Key"] = key.ToString() };
    }

    /// <summary>A template of Monday to Friday from 09:00 to 18:00 with an hour for the meal (RF-TUR-001 CA1), as the definition of 06 writes it.</summary>
    private const string WeekdaysJson = """
        {"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}],"continuous":false},
        "Tue":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}],"continuous":false},
        "Wed":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}],"continuous":false},
        "Thu":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}],"continuous":false},
        "Fri":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}],"continuous":false}}}
        """;

    /// <summary>The definition as a JSON node: the names of its days are keys, which no naming policy of the client may change.</summary>
    private static System.Text.Json.Nodes.JsonNode Weekdays() => System.Text.Json.Nodes.JsonNode.Parse(WeekdaysJson)!;

    /// <summary>The first day of the next version of the fixture: each call one day later, so every version starts after the one before it.</summary>
    private static int versionDays;

    private static string NextVersionDay() =>
        new DateOnly(2028, 1, 1).AddDays(Interlocked.Increment(ref versionDays)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A template of the tenant with its first version from 2027-01-04 (as the owner, through RLS), with the id of that version.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> WorkScheduleAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        var version = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sched.WorkSchedule (Id, TenantId, Code, Name, Kind, Status) VALUES (@id, @tenant, @code, N'TST-050', 'Fixed', 'Active');
            INSERT INTO sched.WorkScheduleVersion (Id, TenantId, WorkScheduleId, VersionNumber, ValidFrom, DefinitionJson, ScheduledWorkdayType, WeeklyScheduledMinutes)
            VALUES (@version, @tenant, @id, 1, '2027-01-04', @definition, 'Day', 2400);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@version", version);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@code", StructureCode());
        command.Parameters.AddWithValue("@definition", WeekdaysJson);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["workScheduleId"] = id.ToString(), ["workScheduleVersionId"] = version.ToString() };
    }

    /// <summary>The first day of the next change of adscription of the fixture: each call one day later, so every change closes the one before it.</summary>
    private static int assignmentDays;

    private static string NextAssignmentDay() =>
        new DateOnly(2026, 1, 1).AddDays(Interlocked.Increment(ref assignmentDays)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The personal data of the seeded worker, exactly as <see cref="EmployeeAsync"/> writes them, so a PUT that repeats them changes nothing.</summary>
    private static object SeededPerson() => new { givenNames = "TST", familyName = "050", usesKioskOnly = true };

    /// <summary>A new worker for the kiosk only, with a fresh number, at the seeded employer, work site and department.</summary>
    private static object NewEmployee(IReadOnlyDictionary<string, string> ids) => new
    {
        person = SeededPerson(),
        employment = new
        {
            employerId = ids["employment.employerId"],
            employeeNumber = "TST-" + Random(12, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"),
            hireDate = "2026-01-01",
            payPeriodFrequency = "Weekly",
        },
        assignment = new { workSiteId = ids["assignment.workSiteId"], departmentId = ids["assignment.departmentId"], position = "TST-050" },
    };

    /// <summary>A worker of <see cref="EmployeeAsync"/> who is reached by email, so they have an account to activate.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> InvitedEmployeeAsync(TestDatabase database, TenantId tenant)
    {
        var ids = new Dictionary<string, string>(await EmployeeAsync(database, tenant), StringComparer.Ordinal);
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE org.Employee SET UsesKioskOnly = 0, Email = N'tst050@example.com' WHERE Id = @id;";
        command.Parameters.AddWithValue("@id", Guid.Parse(ids["employeeId"]));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        ids[EmployeeIds] = ids["employeeId"];
        return ids;
    }

    /// <summary>A worker with an e-mail (<see cref="InvitedEmployeeAsync"/>) and their open invitation, sent by e-mail 20 minutes ago.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> EmailInvitationAsync(TestDatabase database, TenantId tenant)
    {
        var ids = new Dictionary<string, string>(await InvitedEmployeeAsync(database, tenant), StringComparer.Ordinal);
        var invitation = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Invitation (Id, TenantId, EmployeeId, Channel, ActivationCodeId, Status, SentAtUtc, ExpiresAtUtc, ReminderCount)
            VALUES (@id, @tenant, @employee, 'Email', NEWID(), 'Sent', DATEADD(MINUTE, -20, SYSUTCDATETIME()), DATEADD(DAY, 7, SYSUTCDATETIME()), 0);
            """;
        command.Parameters.AddWithValue("@id", invitation);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", Guid.Parse(ids["employeeId"]));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        ids[InvitationIds] = invitation.ToString();
        return ids;
    }

    /// <summary>
    /// A worker (<see cref="EmployeeAsync"/>) with one calculated workday of <see cref="WorkdayDate"/> in <c>att.WorkdayRecord</c>, as the recalculation
    /// writes it, without punches; the ids and the date.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> EmployeeWorkdayAsync(TestDatabase database, TenantId tenant)
    {
        var ids = new Dictionary<string, string>(await EmployeeAsync(database, tenant), StringComparer.Ordinal) { ["workdayDate"] = WorkdayDate };
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO att.WorkdayRecord (TenantId, EmployeeId, WorkdayDate, Ordinal, EmployerId, WorkSiteId, ReferenceTimeZone, WorkMode, DayKind, IsHoliday,
                IsDesignatedToWork, WorkdayType, ActualWorkdayType, ScheduledMinutes, GrossMinutes, ComputableBreakMinutes, NonComputableBreakMinutes,
                EarlyArrivalExcludedMinutes, EffectiveMinutes, ProvisionalMinutes, DisputedMinutes, IsSundayWork, IsOpen, IsIncomplete, IsProvisional,
                IsCorrected, IsDisputed, IsPostClose, HasNoAgreement, IsExempt, SegmentsJson, CalendarSplitJson, PolicyVersionsJson, CalculationVersion,
                RuleSetVersion, Revision, LastRecalcReason, CalculatedAtUtc)
            VALUES (@tenant, @employee, @date, 1, @employer, @site, 'America/Mexico_City', 'OnSite', 'Workday', 0,
                0, 'Day', 'Day', 480, 0, 0, 0,
                0, 0, 0, 0, 0, 0, 0, 0,
                0, 0, 0, 1, 0, N'{"segments":[],"deductedBreaks":[],"alerts":[],"anomalies":[],"punches":[],"invalidated":[],"nightMinutes":0}', N'[]', N'{}', 3,
                'tst050', 1, 'PunchRecorded', '2026-11-11T06:00:00');
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", Guid.Parse(ids["employeeId"]));
        command.Parameters.AddWithValue("@date", new DateTime(2026, 11, 10));
        command.Parameters.AddWithValue("@employer", Guid.Parse(ids["employment.employerId"]));
        command.Parameters.AddWithValue("@site", Guid.Parse(ids["workSiteId"]));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return ids;
    }

    /// <summary>
    /// A worker of the tenant for the kiosk only, hired on 1-jan-2026 by an employer that operates at an active work site where they are adscribed, and an
    /// active department; with the version of the worker. The ids go by the names of the path, the query and the bodies that take them.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> EmployeeAsync(TestDatabase database, TenantId tenant)
    {
        var site = await WorkSiteAsync(database, tenant);
        var department = await DepartmentAsync(database, tenant);
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            OUTPUT inserted.RowVersion
            VALUES (@id, @tenant, N'TST', N'050', N'TST 050', 1, 0, 'Active');
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), @tenant, @id, @employer, @number, '2026-01-01', '2026-01-01', 0, 'Weekly');
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom) VALUES (NEWID(), @tenant, @id, @site, '2026-01-01');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employer", Guid.Parse(site["employerId"]));
        command.Parameters.AddWithValue("@number", StructureCode());
        command.Parameters.AddWithValue("@site", Guid.Parse(site["workSiteId"]));
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["employeeId"] = id.ToString(),
            ["workSiteId"] = site["workSiteId"],
            ["departmentId"] = department["departmentId"],
            ["employment.employerId"] = site["employerId"],
            ["assignment.workSiteId"] = site["workSiteId"],
            ["assignment.departmentId"] = department["departmentId"],
            [Etag] = EntityTags.Format(version),
        };
    }

    /// <summary>A worker whose first entry is on a day of its own, anchored in SQL with it as the only leaf; the day goes as <c>date</c>.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> AnchoredChainAsync(TestDatabase database, TenantId tenant)
    {
        var ids = new Dictionary<string, string>(await EmployeeAsync(database, tenant), StringComparer.Ordinal);
        var day = new DateOnly(2027, 3, 1).AddDays(Interlocked.Increment(ref anchoredDays));
        await TestDatabase.AddAnchoredChainAsync(database.ConnectionString, tenant, Guid.Parse(ids["employeeId"]), Guid.Parse(ids["employment.employerId"]), day);
        ids["date"] = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return ids;
    }

    /// <summary>
    /// A worker with a chain of one entry (integ, 05 §5.5), written as the ledger writes it: the head with the genesis and an entry whose hash the library
    /// computes. The owner inserts them (an insert is what the append-only tables allow), so the fixture needs no command of a module.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> ChainAsync(TestDatabase database, TenantId tenant)
    {
        var ids = await EmployeeAsync(database, tenant);
        await TestDatabase.AddChainAsync(database.ConnectionString, tenant, Guid.Parse(ids["employeeId"]), Guid.Parse(ids["employment.employerId"]));
        return ids;
    }

    /// <summary>A worker with a canonical punch (06 ENT-Punch, ENT-PunchView) at the first entry of their chain.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> CanonicalPunchAsync(TestDatabase database, TenantId tenant, string status = "Valid")
    {
        var ids = await EmployeeAsync(database, tenant);
        var punch = await TestDatabase.AddCanonicalPunchAsync(
            database.ConnectionString, tenant, Guid.Parse(ids["employeeId"]), Guid.Parse(ids["employment.employerId"]), Guid.Parse(ids["workSiteId"]), status);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["punchId"] = punch.ToString(),
            ["employeeId"] = ids["employeeId"],
            ["workSiteId"] = ids["workSiteId"],
        };
    }

    /// <summary>A canonical punch, named also as the punch a correction targets.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> CorrectionTargetAsync(TestDatabase database, TenantId tenant)
    {
        var ids = new Dictionary<string, string>(await CanonicalPunchAsync(database, tenant), StringComparer.Ordinal);
        ids["targetPunchId"] = ids["punchId"];
        return ids;
    }

    /// <summary>A canonical punch with a proposal of HR to invalidate it in <paramref name="status"/>, named as the correction of the path.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> CorrectionAsync(TestDatabase database, TenantId tenant, string status)
    {
        var ids = new Dictionary<string, string>(await CanonicalPunchAsync(database, tenant), StringComparer.Ordinal);
        var correction = await TestDatabase.AddCorrectionAsync(
            database.ConnectionString, tenant, Guid.Parse(ids["employeeId"]), Guid.Parse(ids["punchId"]), status);
        ids["correctionId"] = correction.ToString();
        return ids;
    }

    /// <summary>
    /// The <c>contentSha256</c> of a correction that <see cref="TestDatabase.AddCorrectionAsync"/> seeds: the SHA-256 of its id as SQL Server writes it
    /// (<c>CONVERT(varchar(36), …)</c>, upper case), in base64url, so the worker accepts the version in force (part 19e-1).
    /// </summary>
    private static string SeededContent(string correction) =>
        System.Buffers.Text.Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(Guid.Parse(correction).ToString("D").ToUpperInvariant())));

    /// <summary>A version of the weekly summary of the week of Monday 11 January 2027 of a seeded worker, pending, named by the id of the path.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> TimesheetAsync(TestDatabase database, TenantId tenant) =>
        await OwnTimesheetAsync(database, tenant, Guid.Parse((await EmployeeAsync(database, tenant))["employeeId"]));

    /// <summary>
    /// A version of that week of a seeded worker objected, with its case open (or in <paramref name="caseStatus"/>), and the work site of the worker, by the
    /// names of the operations.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> ObjectedTimesheetAsync(TestDatabase database, TenantId tenant, string caseStatus = "Open")
    {
        var employee = await EmployeeAsync(database, tenant);
        var timesheet = await TestDatabase.AddTimesheetAsync(
            database.ConnectionString, tenant, Guid.Parse(employee["employeeId"]), new DateOnly(2027, 1, 11), status: "Objected");
        var objection = await TestDatabase.AddTimesheetAnswerAsync(database.ConnectionString, tenant, timesheet, "Objected", """["2027-01-12"]""", caseStatus);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["workSiteId"] = employee["workSiteId"],
            ["timesheetId"] = timesheet.ToString(),
            ["caseId"] = objection!.Value.ToString(),
        };
    }

    /// <summary>A version of that week of the worker the caller is in the tenant (<see cref="TestDatabase.AddTimesheetAsync"/>).</summary>
    private static async Task<IReadOnlyDictionary<string, string>> OwnTimesheetAsync(TestDatabase database, TenantId tenant, Guid employee)
    {
        var timesheet = await TestDatabase.AddTimesheetAsync(database.ConnectionString, tenant, employee, new DateOnly(2027, 1, 11));
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["timesheetId"] = timesheet.ToString() };
    }

    /// <summary>
    /// A version of that week of the worker the caller is in the tenant, with a document of form 1 (seven dates without workdays, no chain yet) in the
    /// canonical bytes of the reference verifier, so its detail reads it.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> OwnTimesheetDocumentAsync(TestDatabase database, TenantId tenant, Guid employee)
    {
        var monday = new DateOnly(2027, 1, 11);
        var document = new JsonObject
        {
            ["v"] = 1,
            ["employeeId"] = employee.ToString("D"),
            ["weekStart"] = "2027-01-11",
            ["days"] = new JsonArray([.. Enumerable.Range(0, 7).Select(offset => (JsonNode)new JsonObject
            {
                ["date"] = monday.AddDays(offset).ToString("yyyy'-'MM'-'dd", System.Globalization.CultureInfo.InvariantCulture),
                ["workdays"] = new JsonArray(),
                ["corrections"] = new JsonArray(),
            })]),
            ["version"] = 1,
            ["chainHead"] = null,
        };
        var timesheet = await TestDatabase.AddTimesheetAsync(
            database.ConnectionString, tenant, employee, monday, content: Jornada.Verifier.Jcs.Canonicalize(document));
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["timesheetId"] = timesheet.ToString() };
    }

    /// <summary>A pending step of HR of the scope about a seeded request of a worker of a work site, named by the id of the path.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> ApprovalStepAsync(TestDatabase database, TenantId tenant)
    {
        var ids = new Dictionary<string, string>(await CorrectionAsync(database, tenant, "PendingApproval"), StringComparer.Ordinal);
        var step = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, tenant, Guid.Parse(ids["employeeId"]), Guid.Parse(ids["correctionId"]));
        ids["stepId"] = step.ToString();
        return ids;
    }

    /// <summary>The step of <see cref="ApprovalStepAsync"/> and a member of the tenant who decides approvals as its administrator, by the name of the body.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> ApprovalReassignmentAsync(TestDatabase database, TenantId tenant)
    {
        var ids = new Dictionary<string, string>(await ApprovalStepAsync(database, tenant), StringComparer.Ordinal);
        var user = Guid.Parse((await MemberAsync(database, tenant))["userId"]);
        await AssignRoleAsync(database, tenant, user, "TenantAdmin");
        ids["userId"] = user.ToString();
        return ids;
    }

    /// <summary>Two seeded workers in force, by the names of the body of a delegation: the manager who delegates and their delegate.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> DelegationPeopleAsync(TestDatabase database, TenantId tenant) =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["delegatorEmployeeId"] = (await EmployeeAsync(database, tenant))["employeeId"],
            ["delegateEmployeeId"] = (await EmployeeAsync(database, tenant))["employeeId"],
        };

    /// <summary>An active delegation of two seeded workers from a month ahead (06 ENT-ApprovalDelegation), with its etag.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> ApprovalDelegationAsync(TestDatabase database, TenantId tenant)
    {
        var people = await DelegationPeopleAsync(database, tenant);
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalDelegation (Id, TenantId, DelegatorEmployeeId, DelegateEmployeeId, StartDate, EndDate, SubjectKindsJson, ReassignPending, IsDefault, Status)
            OUTPUT inserted.RowVersion
            VALUES (@id, @tenant, @delegator, @delegate, @start, @end, N'["Vacation"]', 0, 0, 'Active');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@delegator", Guid.Parse(people["delegatorEmployeeId"]));
        command.Parameters.AddWithValue("@delegate", Guid.Parse(people["delegateEmployeeId"]));
        command.Parameters.AddWithValue("@start", DelegationDay(30));
        command.Parameters.AddWithValue("@end", DelegationDay(40));
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["delegationId"] = id.ToString(), [Etag] = EntityTags.Format(version) };
    }

    /// <summary>A pending vacation of a seeded worker in force (06 ENT-Request), with the worker and the request by the names of the parameters.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> RequestRowAsync(TestDatabase database, TenantId tenant)
    {
        var employee = (await EmployeeAsync(database, tenant))["employeeId"];
        var request = await RequestEndpointsTests.RequestAsync(database, tenant, Guid.Parse(employee), Guid.CreateVersion7(), "Vacation", "Pending", "2027-03-01", "2027-03-05");
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["employeeId"] = employee, ["requestId"] = request.ToString() };
    }

    /// <summary>
    /// A request of a seeded worker in force (or of <paramref name="employee"/>, the worker the caller is), far from its first day, with its id and its
    /// <c>etag</c> for <c>If-Match</c>.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> RequestWithTagAsync(TestDatabase database, TenantId tenant, Guid? employee, string type, string status)
    {
        var worker = employee ?? Guid.Parse((await EmployeeAsync(database, tenant))["employeeId"]);
        var day = DelegationDay(60);
        var request = await RequestEndpointsTests.RequestAsync(database, tenant, worker, Guid.CreateVersion7(), type, status, day, day);
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT RowVersion FROM req.Request WHERE Id = @id;";
        command.Parameters.AddWithValue("@id", request);
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["requestId"] = request.ToString(), [Etag] = EntityTags.Format(version) };
    }

    /// <summary>The id of the user of a <c>SpecificUser</c> level of a route, by its path in the body.</summary>
    private const string RouteUser = "levels[].userId";

    /// <summary>The levels of the routes of TST-050: the mandatory one of overtime and a member of the tenant past two hours.</summary>
    private static object[] RouteLevels(string user) =>
        [new { level = 1, assignee = "DirectManager" }, new { level = 2, assignee = "SpecificUser", userId = user, when = new { minutes = new { gt = 120 } } }];

    /// <summary>The escalation of the routes of TST-050: four business hours, then the manager of the manager.</summary>
    private static readonly object RouteEscalation = new { mode = "Escalation", window = "PT4H", clock = "Business", destinations = new[] { "ManagerOfManager" } };

    /// <summary>
    /// Version 1 of the route of overtime of a new employer of the tenant, from <see cref="DelegationDay"/>(30), with the levels of
    /// <see cref="RouteLevels"/> (a new member of the tenant) and the escalation of <see cref="RouteEscalation"/> in their canonical text, so a new version
    /// that repeats them changes nothing.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> ApprovalRouteAsync(TestDatabase database, TenantId tenant)
    {
        await ZonedTenantAsync(database, tenant);
        var employer = Guid.Parse((await EmployerAsync(database, tenant))["employerId"]);
        var user = Guid.Parse((await MemberAsync(database, tenant))["userId"]);
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalRoute (Id, TenantId, SubjectKind, ScopeType, ScopeId, LevelsJson, EscalationJson, Version, ValidFrom)
            OUTPUT inserted.RowVersion
            VALUES (@id, @tenant, 'Overtime', 'Employer', @employer, @levels,
                N'{"mode":"Escalation","window":"PT4H","clock":"Business","destinations":["ManagerOfManager"],"leadBeforeStart":null}', 1, @from);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employer", employer);
        command.Parameters.AddWithValue("@levels", """[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"SpecificUser","userId":"{user}","when":{"minutes":{"gt":120}}}]"""
            .Replace("{user}", user.ToString("D"), StringComparison.Ordinal));
        command.Parameters.AddWithValue("@from", DelegationDay(30));
        var version = (byte[])(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["routeId"] = id.ToString(), [RouteUser] = user.ToString(), [Etag] = EntityTags.Format(version) };
    }

    /// <summary>
    /// The row of the tenant in <c>plat.Tenant</c>, in its default zone, when it has none yet: a version of a route starts tomorrow in that zone, and without it
    /// the write fails closed (part 4h-2b-1).
    /// </summary>
    private static async Task ZonedTenantAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM plat.Tenant WHERE Id = @id;";
        command.Parameters.AddWithValue("@id", tenant.Value);
        if ((int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))! == 0)
        {
            await TestDatabase.AddTenantAsync(database.ConnectionString, tenant.Value, "TST-050");
        }
    }

    /// <summary>A day that many days after today in UTC, so a delegation starts today or later in the zone of any work site.</summary>
    private static string DelegationDay(int days) =>
        SystemClock.Instance.GetCurrentInstant().InUtc().Date.PlusDays(days).ToString("uuuu-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A canonical punch of the caller with a proposal of HR to invalidate it that waits for them.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> OwnCorrectionAsync(TestDatabase database, TenantId tenant, Guid employee)
    {
        var punch = Guid.Parse((await OwnPunchAsync(database, tenant, employee))["punchId"]);
        var correction = await TestDatabase.AddCorrectionAsync(database.ConnectionString, tenant, employee, punch, "PendingEmployee");
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["correctionId"] = correction.ToString() };
    }

    /// <summary>A canonical punch "en revisión", named also as the list of punches of a body.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> PunchesToValidateAsync(TestDatabase database, TenantId tenant)
    {
        var ids = new Dictionary<string, string>(await CanonicalPunchAsync(database, tenant, "UnderReview"), StringComparer.Ordinal);
        ids[PunchIds] = ids["punchId"];
        return ids;
    }

    /// <summary>A canonical punch of a worker already hired in the tenant, at their employer and work site.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> OwnPunchAsync(TestDatabase database, TenantId tenant, Guid employee)
    {
        Guid employer;
        Guid site;
        await using (var connection = await database.OpenAsync(tenant))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT TOP (1) e.EmployerId, a.WorkSiteId FROM org.Employment e JOIN org.EmployeeAssignment a ON a.EmployeeId = e.EmployeeId WHERE e.EmployeeId = @id;
                """;
            command.Parameters.AddWithValue("@id", employee);
            await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
            if (!await reader.ReadAsync(TestContext.Current.CancellationToken))
            {
                throw new InvalidOperationException("The caller is not a worker of the tenant.");
            }

            employer = reader.GetGuid(0);
            site = reader.GetGuid(1);
        }

        var punch = await TestDatabase.AddCanonicalPunchAsync(database.ConnectionString, tenant, employee, employer, site);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["punchId"] = punch.ToString() };
    }

    /// <summary>
    /// An entry of the audit log of the tenant: a person of the tenant who changed a seeded worker, chained as the audit chain does, so the filters by
    /// <c>actor</c> and <c>entityId</c> both find it.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> AuditedActionAsync(TestDatabase database, TenantId tenant)
    {
        var actor = (await MemberAsync(database, tenant))["userId"];
        var worker = (await EmployeeAsync(database, tenant))["employeeId"];
        await TestDatabase.AddAuditedActionAsync(database.ConnectionString, tenant, Guid.Parse(actor), "EmployeeUpdated", "Employee", worker);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["actor"] = actor, ["entityId"] = worker };
    }

    /// <summary>A person of the tenant: an account of identity and its active membership, without any role.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> MemberAsync(TestDatabase database, TenantId tenant)
    {
        var user = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO [identity].[User] (Id, DisplayName, Status, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
            VALUES (@user, N'TST 050', 'Active', 0, 0, 0, 0, 0);
            INSERT INTO [identity].TenantMembership (UserId, TenantId, Status) VALUES (@user, @tenant, 'Active');
            """;
        command.Parameters.AddWithValue("@user", user);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["userId"] = user.ToString() };
    }

    /// <summary>A person of the tenant and an employer of the tenant, as the unit of the scope of a role.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> MemberAndEmployerAsync(TestDatabase database, TenantId tenant)
    {
        var member = await MemberAsync(database, tenant);
        var employer = await EmployerAsync(database, tenant);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["userId"] = member["userId"], ["scopeId"] = employer["employerId"] };
    }

    /// <summary>A role of payroll for the whole tenant, in force, of a person of the tenant.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> RoleAssignmentAsync(TestDatabase database, TenantId tenant)
    {
        var user = Guid.Parse((await MemberAsync(database, tenant))["userId"]);
        var id = await AssignRoleAsync(database, tenant, user, "Payroll");
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["assignmentId"] = id.ToString() };
    }

    /// <summary>A role for the whole tenant, in force from 2026, of a person of the tenant.</summary>
    private static async Task<Guid> AssignRoleAsync(TestDatabase database, TenantId tenant, Guid user, string role)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc)
            VALUES (@id, @tenant, @user, @role, 'Tenant', NULL, '2026-01-01', NULL, @user, SYSUTCDATETIME());
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@user", user);
        command.Parameters.AddWithValue("@role", role);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return id;
    }

    /// <summary>
    /// Two seeded workers, both hired on 1-jan-2026: the worker, by the name of the path, and the manager the body gives them, by the name of the body.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> ManagedEmployeeAsync(TestDatabase database, TenantId tenant) =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["employeeId"] = (await EmployeeAsync(database, tenant))["employeeId"],
            ["managerEmployeeId"] = (await EmployeeAsync(database, tenant))["employeeId"],
        };

    /// <summary>The seeded worker after a termination on 30-jun-2026: their relation and their adscription closed, so they may be rehired.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> TerminatedEmployeeAsync(TestDatabase database, TenantId tenant)
    {
        var ids = await EmployeeAsync(database, tenant);
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE org.Employment SET TerminationDate = '2026-06-30', TerminationReasonCode = 'Resignation' WHERE EmployeeId = @id;
            UPDATE org.EmployeeAssignment SET ValidTo = '2026-07-01' WHERE EmployeeId = @id;
            """;
        command.Parameters.AddWithValue("@id", Guid.Parse(ids["employeeId"]));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return ids;
    }

    /// <summary>A draft of the catalogue (a global row of plat), named by its id.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> DraftSetAsync(TestDatabase database)
    {
        var id = Guid.CreateVersion7();
        var code = $"TST-050-{id:N}".ToUpperInvariant();
        await using var connection = await database.OpenAsync();
        await RlsCoverageTests.ExecuteAsync(
            connection, $"INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES ('{id}', '{code}', N'TST-050', N'TST-050', 'Draft', NEWID());");
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["setId"] = id.ToString() };
    }

    /// <summary>
    /// A draft of a template of the authority export (a global row of plat) with the definition and the set of the seeded own format, named by its id and
    /// by the id of its set.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> DraftTemplateAsync(TestDatabase database)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync();
        await RlsCoverageTests.ExecuteAsync(connection, $"""
            INSERT INTO plat.AuthorityExportTemplate (Id, Code, Version, DefinitionJson, ValidFrom, Status, ParameterSetId)
            SELECT '{id}', 'TST-050-{id:N}', 1, DefinitionJson, '2031-01-01', 'Draft', ParameterSetId
            FROM plat.AuthorityExportTemplate WHERE Code = 'JORNADA-PROPIA' AND Version = 1;
            """);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ParameterSetId FROM plat.AuthorityExportTemplate WHERE Id = @id;";
        command.Parameters.AddWithValue("@id", id);
        var set = (Guid)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["templateId"] = id.ToString(), ["parameterSetId"] = set.ToString() };
    }

    /// <summary>A valid body of a new version of a template of the authority export over a set of the catalogue.</summary>
    private static object TemplateDraft(string parameterSetId) => new
    {
        code = "TST-050",
        validFrom = "2031-01-01",
        validTo = (string?)null,
        parameterSetId,
        definition = new
        {
            schema = "jornada-export-template/v1",
            files = new[] { new { name = "jornadas", dataset = "workdays", format = "csv", columns = new[] { new { field = "employee.number", header = "Número de empleado" } } } },
        },
    };

    /// <summary>What an authority export names: the employer of a new worker, the work site of the worker (where the employer operates) and the worker.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> ExportScopeAsync(TestDatabase database, TenantId tenant)
    {
        var employee = await EmployeeAsync(database, tenant);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["employerId"] = employee["employment.employerId"],
            [WorkSiteIds] = employee["workSiteId"],
            [EmployeeIds] = employee["employeeId"],
        };
    }

    /// <summary>An export of payroll in the queue of the tenant, requested by <paramref name="requester"/> (as the owner, through RLS).</summary>
    /// <summary>An import of <paramref name="tenant"/> in <c>Uploaded</c>, uploaded by somebody else, with its file under the prefix of the tenant.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> ImportAsync(TestDatabase database, TenantId tenant, string status = "Uploaded")
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.ImportJob (Id, TenantId, Kind, FileSha256, BlobPath, [Status], TotalRows, ValidRows, ErrorRows, AppliedRows, QueuedAtUtc,
                                       RetakeCount, FileCleanupAttempts, CreatedByUserId)
            VALUES (@id, @tenant, 'Employees', CRYPT_GEN_RANDOM(32), LOWER(CONVERT(char(36), @tenant)) + '/' + LOWER(CONVERT(char(36), NEWID())), @status,
                    0, 0, 0, 0, SYSUTCDATETIME(), 0, 0, NEWID());
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["importId"] = id.ToString() };
    }

    private static async Task<IReadOnlyDictionary<string, string>> ExportAsync(TestDatabase database, TenantId tenant, Guid requester)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO rep.ExportJob (Id, TenantId, Kind, Status, FiltersJson, IncludeSensitive, RequestedByUserId, RequestedAtUtc, ExpiresAtUtc, CutoffJson)
            VALUES (@id, @tenant, 'Payroll', 'Queued', N'{}', 0, @requester, SYSUTCDATETIME(), DATEADD(DAY, 7, SYSUTCDATETIME()), N'{}');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@requester", requester);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["exportId"] = id.ToString() };
    }

    /// <summary>
    /// A completed export of <paramref name="tenant"/> requested by <paramref name="requester"/> (somebody else by default) with one file of one byte under
    /// its prefix, as the generation writes it (part 29g-3), that lives 7 days; and the <c>token</c> of a link to that file issued to the requester, signed
    /// with <see cref="DownloadLinkKey"/>.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> CompletedExportAsync(TestDatabase database, TenantId tenant, Guid? requester = null)
    {
        var id = Guid.CreateVersion7();
        var file = $"jornadas-{Guid.NewGuid():N}.csv";
        var person = requester ?? Guid.NewGuid();
        var now = Instant.FromUnixTimeMilliseconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeMilliseconds());
        var expiresAt = now + Duration.FromDays(7);
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO rep.ExportJob (Id, TenantId, Kind, [Status], FiltersJson, IncludeSensitive, RequestedByUserId, RequestedAtUtc, StartedAtUtc,
                                       CompletedAtUtc, [RowCount], ExpiresAtUtc, CutoffJson)
            VALUES (@id, @tenant, 'Payroll', 'Completed', N'{}', 0, @requester, @now, @now, @now, 1, @expires, N'{}');
            INSERT INTO rep.ExportFile (TenantId, ExportJobId, [FileName], BlobPath, Sha256, SizeBytes, ContentType)
            VALUES (@tenant, @id, @file, LOWER(CONVERT(char(36), @tenant)) + '/' + LOWER(CONVERT(char(36), @id)) + '/' + LOWER(CONVERT(char(36), NEWID())),
                    @sha, 1, 'text/csv; charset=utf-8');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@file", file);
        command.Parameters.AddWithValue("@sha", new byte[32]);
        command.Parameters.AddWithValue("@requester", person);
        command.Parameters.Add(new SqlParameter("@now", System.Data.SqlDbType.DateTime2) { Scale = 3, Value = now.ToDateTimeUtc() });
        command.Parameters.Add(new SqlParameter("@expires", System.Data.SqlDbType.DateTime2) { Scale = 3, Value = expiresAt.ToDateTimeUtc() });
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        var link = DownloadLinkTokens.Issue(Convert.FromBase64String(DownloadLinkKey), new DownloadLinkClaims(tenant.Value, person, id, file), now, expiresAt);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["exportId"] = id.ToString(), ["fileId"] = file, ["token"] = link.Token };
    }

    /// <summary>A completed export of the person whose membership in the tenant is linked to <paramref name="employee"/>, with the token of its link.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> OwnCompletedExportAsync(TestDatabase database, TenantId tenant, Guid employee) =>
        await CompletedExportAsync(database, tenant, await MemberOfAsync(database, tenant, employee));

    /// <summary>An export in the queue requested by the person whose membership in the tenant is linked to <paramref name="employee"/>.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> OwnExportAsync(TestDatabase database, TenantId tenant, Guid employee) =>
        await ExportAsync(database, tenant, await MemberOfAsync(database, tenant, employee));

    /// <summary>A notification of <paramref name="recipient"/> in the tenant, delivered a minute ago (the API reads by the clock of the server).</summary>
    private static async Task<IReadOnlyDictionary<string, string>> NotificationAsync(TestDatabase database, TenantId tenant, Guid recipient)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @at datetime2(3) = DATEADD(MINUTE, -1, SYSUTCDATETIME());
            INSERT INTO notif.Notification (Id, TenantId, RecipientUserId, EventCode, IsCritical, TitleKey, PayloadJson, DeepLink, SubjectType, SubjectId,
                DeliverAfterUtc, ExpiresAtUtc, CreatedAtUtc)
            VALUES (@id, @tenant, @recipient, 'PunchReviewed', 0, 'PunchReviewed.v1', N'{}', '/marcajes', 'Punch', NEWID(), @at, DATEADD(DAY, 90, @at), @at);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@recipient", recipient);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["notificationId"] = id.ToString() };
    }

    /// <summary>The person whose membership in <paramref name="tenant"/> is linked to <paramref name="employee"/>.</summary>
    private static async Task<Guid> MemberOfAsync(TestDatabase database, TenantId tenant, Guid employee)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT UserId FROM [identity].TenantMembership WHERE TenantId = @tenant AND EmployeeId = @employee;";
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", employee);
        return (Guid)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    /// <summary>A row of plat.Tenant, the tenant that the operation names.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> TenantAsync(TestDatabase database)
    {
        var id = Guid.CreateVersion7();
        await TestDatabase.AddTenantAsync(database.ConnectionString, id, "TST-050");
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["tenantId"] = id.ToString() };
    }

    /// <summary>A valid body of a version of the catalogue.</summary>
    private static object CatalogDraft() => new
    {
        code = $"TST-050-{Guid.CreateVersion7():N}"[..40].ToUpperInvariant(),
        description = "TST-050",
        sourceRef = "TST-050",
        parameters = new[] { new { key = "tst_050", value = 1, validFrom = "2031-01-01", level = "I", legalBasis = "TST-050", sourceRef = "TST-050" } },
    };

    /// <summary>One record of the sample table in the tenant per parameter, through EF Core and RLS.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> RecordAsync(TestDatabase database, TenantId tenant, params string[] parameters)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
        var records = parameters.ToDictionary(static parameter => parameter, static _ => new SampleRecord { Note = "tst-050" }, StringComparer.Ordinal);
        context.Records.AddRange(records.Values);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return records.ToDictionary(static pair => pair.Key, static pair => pair.Value.Id.ToString(), StringComparer.Ordinal);
    }
}
