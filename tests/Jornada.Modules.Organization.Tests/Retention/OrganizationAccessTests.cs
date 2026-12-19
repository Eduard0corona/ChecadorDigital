using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Retention;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>org</c> (BLK-F1-033 part 33i-1c-1; 08 §4.10): each record with its id and exactly its fields,
/// as stored, and never what is not the titular's (who wrote the row, the activation code, the reason another person wrote, the structure of the tenant).
/// What each handler selects in SQL Server is in <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.Organization.cs</c>.
/// </summary>
public sealed class OrganizationAccessTests
{
    private static readonly Guid Worker = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");
    private static readonly UserId Writer = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f1"));
    private static readonly DateTime Created = new(2026, 3, 2, 16, 30, 15, 250, DateTimeKind.Utc);

    [Fact]
    public void PRV_018_the_identification_delivers_the_person_with_the_identifiers_in_the_clear_and_never_their_ciphers_or_blind_indexes()
    {
        var employee = new Employee
        {
            Id = Worker,
            GivenNames = "Ana María",
            FamilyName = "Pérez",
            SecondFamilyName = null,
            DisplayName = "Ana",
            Email = "ana@example.test",
            CurpCipher = [1, 2, 3],
            CurpBlindIndex = [4, 5, 6],
            Age16Date = new DateOnly(2010, 5, 4),
            MajorityDate = new DateOnly(2012, 5, 4),
            OvertimeRestricted = true,
            DataLifecycleState = "Active",
            CreatedAtUtc = Created,
            CreatedByUserId = Writer,
            UpdatedByUserId = Writer,
        };

        var record = OrganizationAccess.Identification(employee, "PEPA100504MYNRRN09", null, "12345678901");

        record.Id.ShouldBe(Worker.ToString("D"));
        Names(record).ShouldBe(
        [
            "age16Date", "blockedAt", "createdAt", "curp", "dataLifecycleState", "displayName", "dissociatedAt", "familyName", "givenNames", "majorityDate",
            "nss", "overtimeRestricted", "rfc", "secondFamilyName", "updatedAt",
        ]);
        (Text(record, "givenNames"), Text(record, "curp"), Text(record, "rfc"), Text(record, "nss")).ShouldBe(("Ana María", "PEPA100504MYNRRN09", null, "12345678901"));
        (Text(record, "age16Date"), Text(record, "createdAt"), Text(record, "updatedAt")).ShouldBe(("2010-05-04", "2026-03-02T16:30:15.250Z", null));
        record.Fields["overtimeRestricted"].Written.ShouldBe(true);
        Values(record).ShouldNotContain(Writer.Value.ToString("D"), "who wrote the row is Audit (§2)");
        Values(record).ShouldNotContain("ana@example.test", "the contact is Account, another store");
    }

    [Fact]
    public void PRV_018_the_contact_is_its_own_record_of_the_account()
    {
        var record = OrganizationAccess.Contact(new Employee { Id = Worker, GivenNames = "Ana", Email = "ana@example.test", Phone = null, UsesKioskOnly = false });

        record.Id.ShouldBe(Worker.ToString("D"));
        Names(record).ShouldBe(["email", "phone", "usesKioskOnly"]);
        (Text(record, "email"), Text(record, "phone"), record.Fields["usesKioskOnly"].Written).ShouldBe(("ana@example.test", null, (object)false));
    }

    [Fact]
    public void PRV_018_each_relation_is_one_record_by_its_key_with_the_ids_of_others_and_never_who_wrote_it()
    {
        var (row, employer, site, manager, team, group) =
            (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var from = new DateOnly(2026, 1, 15);

        var employment = OrganizationAccess.Record(new Employment
        {
            Id = row,
            EmployeeId = Worker,
            EmployerId = employer,
            EmployeeNumber = "E-0042",
            HireDate = from,
            SeniorityDate = from,
            PayPeriodFrequency = "Weekly",
            CreatedAtUtc = Created,
            CreatedByUserId = Writer,
        });
        employment.Id.ShouldBe(row.ToString("D"));
        Names(employment).ShouldBe(
            ["createdAt", "employeeNumber", "employerId", "hireDate", "isTrustedPosition", "payPeriodFrequency", "seniorityDate", "terminationDate", "terminationReasonCode", "updatedAt"]);
        (Text(employment, "employeeNumber"), Text(employment, "employerId"), Text(employment, "hireDate")).ShouldBe(("E-0042", employer.ToString("D"), "2026-01-15"));

        var assignment = OrganizationAccess.Record(new EmployeeAssignment { Id = row, EmployeeId = Worker, WorkSiteId = site, Position = "Cajera", ValidFrom = from });
        Names(assignment).ShouldBe(["createdAt", "departmentId", "position", "updatedAt", "validFrom", "validTo", "workSiteId"]);
        (Text(assignment, "workSiteId"), Text(assignment, "departmentId"), Text(assignment, "position")).ShouldBe((site.ToString("D"), null, "Cajera"));

        var boss = OrganizationAccess.Record(new ManagerAssignment { Id = row, EmployeeId = Worker, ManagerEmployeeId = manager, ValidFrom = from, CreatedByUserId = Writer });
        Names(boss).ShouldBe(["createdAt", "managerEmployeeId", "updatedAt", "validFrom", "validTo"]);
        Text(boss, "managerEmployeeId").ShouldBe(manager.ToString("D"), "the id of the manager, never their name");

        var chain = OrganizationAccess.Record(new ManagerClosure { AncestorEmployeeId = manager, DescendantEmployeeId = Worker, Depth = 2 });
        chain.Id.ShouldBe(manager.ToString("D"), "one ancestor per descendant (the key of the closure)");
        Names(chain).ShouldBe(["ancestorEmployeeId", "depth"]);
        chain.Fields["depth"].Written.ShouldBe(2L);

        var membership = OrganizationAccess.Record(new TeamMembership { TeamId = team, EmployeeId = Worker, ValidFrom = from });
        membership.Id.ShouldBe($"{team:D}/2026-01-15", "the key of the table without the titular");
        Names(membership).ShouldBe(["createdAt", "teamId", "updatedAt", "validFrom", "validTo"]);

        var policyGroup = OrganizationAccess.Record(new PolicyGroupMembership { PolicyGroupId = group, EmployeeId = Worker, ValidFrom = from, Source = "Manual" });
        policyGroup.Id.ShouldBe($"{group:D}/2026-01-15");
        Names(policyGroup).ShouldBe(["createdAt", "policyGroupId", "source", "updatedAt", "validFrom", "validTo"]);

        foreach (var record in new[] { employment, assignment, boss, chain, membership, policyGroup })
        {
            Values(record).ShouldNotContain(Writer.Value.ToString("D"));
            Values(record).ShouldNotContain(Worker.ToString("D"), "the package names the titular once");
        }
    }

    [Fact]
    public void PRV_018_of_a_team_or_a_work_site_the_titular_gets_that_they_lead_it_never_its_name_or_address()
    {
        var team = OrganizationAccess.Leader(new Team { Id = Worker, Name = "Equipo de cajas", LeaderEmployeeId = Worker, Status = "Active" });
        Names(team).ShouldBe(["role", "status"]);
        (Text(team, "role"), Text(team, "status")).ShouldBe(("Leader", "Active"));

        var site = OrganizationAccess.Responsible(new WorkSite { Id = Worker, Code = "MID-01", Name = "Mérida", AddressJson = """{"calle":"60"}""", Status = "Active" });
        Names(site).ShouldBe(["role", "status"]);
        Values(site).ShouldNotContain("Mérida");
    }

    [Fact]
    public void PRV_018_a_role_goes_with_its_scope_and_validity_never_with_who_granted_or_revoked_it()
    {
        var (row, scope, granter, revoker) = (Guid.CreateVersion7(), Guid.CreateVersion7(), UserId.From(Guid.CreateVersion7()), UserId.From(Guid.CreateVersion7()));
        var record = OrganizationAccess.Record(new RoleAssignment
        {
            Id = row,
            UserId = UserId.From(Guid.CreateVersion7()),
            Role = "Manager",
            ScopeType = "Team",
            ScopeId = scope,
            ValidFrom = new DateOnly(2026, 2, 1),
            GrantedByUserId = granter,
            RevokedAtUtc = Created,
            RevokedByUserId = revoker,
            CreatedAtUtc = Created,
        });

        Names(record).ShouldBe(["createdAt", "revokedAt", "role", "scopeId", "scopeType", "updatedAt", "validFrom", "validTo"]);
        (Text(record, "role"), Text(record, "scopeId"), Text(record, "revokedAt")).ShouldBe(("Manager", scope.ToString("D"), "2026-03-02T16:30:15.250Z"));
        Values(record).ShouldNotContain(granter.Value.ToString("D"));
        Values(record).ShouldNotContain(revoker.Value.ToString("D"));
    }

    [Fact]
    public void PRV_018_a_value_of_a_policy_for_the_titular_goes_as_its_JSON_and_withholds_the_reason_whoever_configured_it_wrote()
    {
        var record = OrganizationAccess.Record(new PolicyValue
        {
            Id = Worker,
            Policy = "Verification",
            Key = "selfie.required",
            ScopeType = "Employee",
            ScopeId = Worker,
            ValueJson = """{"required":false}""",
            ValidFrom = new DateOnly(2026, 4, 1),
            ChangeReason = "Acordado con Bruno Díaz, su jefe",
            LegalWarningAcceptedByUserId = Writer,
        });

        Names(record).ShouldBe(["changeReasonWithheld", "createdAt", "key", "policy", "updatedAt", "validFrom", "validTo", "value"]);
        (Text(record, "value"), record.Fields["changeReasonWithheld"].Written).ShouldBe(("""{"required":false}""", (object)true));
        Values(record).ShouldNotContain("Acordado con Bruno Díaz, su jefe");
        Values(record).ShouldNotContain(Writer.Value.ToString("D"));
    }

    [Fact]
    public void PRV_018_an_invitation_never_carries_its_activation_code_not_even_its_id()
    {
        var code = Guid.CreateVersion7();
        var record = OrganizationAccess.Record(new Invitation
        {
            Id = Worker,
            EmployeeId = Worker,
            Channel = "Email",
            ActivationCodeId = code,
            Status = "Activated",
            SentAtUtc = Created,
            ExpiresAtUtc = Created.AddDays(7),
            ActivatedAtUtc = Created.AddDays(1),
            ReminderCount = 1,
            CreatedAtUtc = Created,
            CreatedByUserId = Writer,
        });

        Names(record).ShouldBe(["activatedAt", "channel", "createdAt", "expiresAt", "reminderCount", "sentAt", "status", "updatedAt"]);
        (Text(record, "channel"), Text(record, "status"), Text(record, "expiresAt"), record.Fields["reminderCount"].Written)
            .ShouldBe(("Email", "Activated", "2026-03-09T16:30:15.250Z", (object)1L));
        Values(record).ShouldNotContain(code.ToString("D"));
        Values(record).ShouldNotContain(Writer.Value.ToString("D"));
    }

    private static List<string> Names(PersonalDataRecord record) => [.. record.Fields.Keys.Order(StringComparer.Ordinal)];

    private static string? Text(PersonalDataRecord record, string field) => (string?)record.Fields[field].Written;

    private static List<string> Values(PersonalDataRecord record) =>
        [.. record.Fields.Values.Select(static value => Convert.ToString(value.Written, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty)];
}
