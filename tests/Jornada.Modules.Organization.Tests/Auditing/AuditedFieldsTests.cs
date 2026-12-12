using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Auditing;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Auditing;

/// <summary>
/// The columns of the rows of <c>org</c> that reach the audit log (BLK-F1-003 part 3c-3a; 06 ENT-AuditEntry, RF-ADM-017): every mapped column has a
/// decision, a personal one never goes in clear, and only what the command changed is recorded. The change tracker of the real model, without SQL.
/// </summary>
public sealed class AuditedFieldsTests
{
    private static readonly Guid EmployerId = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e01");

    private static readonly Guid North = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e02");

    private static readonly Guid South = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e03");

    private const string Address = """{"street":"Calle Uno","postalCode":"83000"}""";

    [Fact]
    public void Every_column_of_an_audited_row_is_audited_or_left_out_on_purpose()
    {
        using var context = Context();
        Check(context, OrganizationAudit.Employer);
        Check(context, OrganizationAudit.EmployerRegistration);
        Check(context, OrganizationAudit.WorkSite);
        Check(context, OrganizationAudit.Department);
        Check(context, OrganizationAudit.Team);
        Check(context, OrganizationAudit.RoleAssignment);
        Check(context, OrganizationAudit.Employee);
        Check(context, OrganizationAudit.Employment);
        Check(context, OrganizationAudit.EmployeeAssignment);
        Check(context, OrganizationAudit.ManagerAssignment);
        Check(context, OrganizationAudit.TeamMembership);
        Check(context, OrganizationAudit.AllowedIpRange);

        static void Check<TEntity>(OrganizationDbContext context, AuditedFields<TEntity> fields)
            where TEntity : class
        {
            var mapped = context.Model.FindEntityType(typeof(TEntity)).ShouldNotBeNull().GetProperties().Select(static property => property.Name).Order(StringComparer.Ordinal);
            fields.Properties.Order(StringComparer.Ordinal).ShouldBe(mapped, $"every column of {typeof(TEntity).Name} is audited or listed as unaudited");
        }
    }

    [Fact]
    public void A_new_employer_that_is_a_natural_person_records_its_name_rfc_address_and_representative_only_as_whether_they_changed()
    {
        using var context = Context();
        var employer = Employer("Physical");
        context.Employers.Add(employer);

        var changes = OrganizationAudit.Employer.Changes(context.Entry(employer));

        changes.Select(static change => change.Field).ShouldBe(
            ["legalName", "rfc", "personType", "taxRegime", "fiscalAddress", "legalRepresentativeName", "scianCode", "jurisdiction", "status"],
            "the fields with a value, in the order of the list; companySizeBand and the logo are null");
        foreach (var field in new[] { "legalName", "rfc", "fiscalAddress", "legalRepresentativeName" })
        {
            var personal = changes.Single(change => change.Field == field).ShouldBeOfType<PersonalChange>(field);
            personal.Before.ShouldBeNull();
            personal.Changed.ShouldBeTrue();
        }

        Plain(changes, "personType").After!.GetValue<string>().ShouldBe("Physical");
        Plain(changes, "status").Before.ShouldBeNull();
    }

    [Fact]
    public void A_legal_person_keeps_its_name_and_address_in_clear_and_a_change_to_or_from_a_natural_person_masks_them_on_both_sides()
    {
        using var context = Context();
        var employer = Employer("Moral");
        context.Employers.Attach(employer);

        var created = OrganizationAudit.Employer.Changes(context.Entry(employer));
        created.ShouldBeEmpty("a row read and not changed records nothing");

        employer.LegalName = "Comercializadora del Norte";
        employer.FiscalAddressJson = """{"street":"Calle Dos","postalCode":"83000"}""";
        var renamed = OrganizationAudit.Employer.Changes(context.Entry(employer));
        renamed.Select(static change => change.Field).ShouldBe(["legalName", "fiscalAddress"], "only what changed");
        Plain(renamed, "legalName").Before!.GetValue<string>().ShouldBe("Comercializadora del Pacífico");
        Plain(renamed, "fiscalAddress").After!["street"]!.GetValue<string>().ShouldBe("Calle Dos", "a document column is an object");

        employer.PersonType = "Physical";
        var natural = OrganizationAudit.Employer.Changes(context.Entry(employer));
        natural.Single(static change => change.Field == "legalName").ShouldBeOfType<PersonalChange>("the name of the person it is now");
        natural.Single(static change => change.Field == "fiscalAddress").ShouldBeOfType<PersonalChange>();
        Plain(natural, "personType").Before!.GetValue<string>().ShouldBe("Moral");

        context.ChangeTracker.Clear();
        var person = Employer("Physical");
        context.Employers.Attach(person);
        person.PersonType = "Moral";
        person.LegalName = "Comercializadora del Norte";
        OrganizationAudit.Employer.Changes(context.Entry(person)).Single(static change => change.Field == "legalName")
            .ShouldBeOfType<PersonalChange>("the name it had was of a natural person");
    }

    [Fact]
    public void A_work_site_records_its_coordinates_as_text_and_its_employers_as_an_ordered_set()
    {
        using var context = Context();
        var site = new WorkSite
        {
            Id = Guid.CreateVersion7(),
            Code = "HMO-01",
            Name = "Planta Hermosillo",
            Kind = "Plant",
            AddressJson = Address,
            Latitude = 29.072967m,
            Longitude = -110.955919m,
            TimeZone = "America/Hermosillo",
            Status = "Active",
        };
        context.WorkSites.Add(site);

        var changes = OrganizationAudit.WorkSite.Changes(context.Entry(site));

        Plain(changes, "latitude").After!.GetValue<string>().ShouldBe("29.072967", "the canonical JSON has no fractions");
        Plain(changes, "longitude").After!.GetValue<string>().ShouldBe("-110.955919");
        Plain(changes, "address").After!["postalCode"]!.GetValue<string>().ShouldBe("83000");
        changes.ShouldAllBe(static change => change is PlainChange, "a work site has nothing personal");

        OrganizationAudit.EmployerIds([South, North], [North, South]).ShouldBeNull("the same employers in another order");
        var added = OrganizationAudit.EmployerIds([South], [South, North]).ShouldBeOfType<PlainChange>();
        added.Field.ShouldBe("employerIds");
        added.Before!.ToJsonString().ShouldBe($"[\"{South}\"]");
        added.After!.ToJsonString().ShouldBe($"[\"{North}\",\"{South}\"]");
    }

    [Fact]
    public void A_role_is_recorded_with_its_person_scope_and_days_and_its_revocation_as_the_instant()
    {
        using var context = Context();
        var person = UserId.From(North);
        var assignment = new RoleAssignment
        {
            Id = Guid.CreateVersion7(),
            UserId = person,
            Role = "Auditor",
            ScopeType = "WorkSite",
            ScopeId = South,
            ValidFrom = new DateOnly(2026, 12, 3),
            ValidTo = new DateOnly(2027, 3, 31),
            GrantedByUserId = UserId.From(EmployerId),
        };
        context.RoleAssignments.Add(assignment);

        var granted = OrganizationAudit.RoleAssignment.Changes(context.Entry(assignment));
        granted.Select(static change => change.Field).ShouldBe(["userId", "role", "scopeType", "scopeId", "validFrom", "validTo"]);
        Plain(granted, "userId").After!.GetValue<string>().ShouldBe(North.ToString("D"));
        Plain(granted, "validTo").After!.GetValue<string>().ShouldBe("2027-03-31");

        context.ChangeTracker.AcceptAllChanges();
        assignment.RevokedAtUtc = new DateTime(2026, 12, 3, 13, 52, 28, 123, DateTimeKind.Utc).AddTicks(4567);
        assignment.RevokedByUserId = UserId.From(EmployerId);
        var revoked = OrganizationAudit.RoleAssignment.Changes(context.Entry(assignment)).ShouldHaveSingleItem().ShouldBeOfType<PlainChange>();
        revoked.Field.ShouldBe("revokedAtUtc");
        revoked.After!.GetValue<string>().ShouldBe("2026-12-03T13:52:28.123Z", "RFC 3339 with milliseconds, as datetime2(3) keeps it");
    }

    [Fact]
    public void A_value_without_a_form_in_the_audit_log_fails_instead_of_reaching_it_as_whatever_its_text_is()
    {
        AuditValues.Node(42).ShouldBeAssignableTo<JsonValue>()!.GetValue<long>().ShouldBe(42);
        AuditValues.Node(true)!.GetValue<bool>().ShouldBeTrue();
        AuditValues.Node(new DateOnly(2028, 2, 29))!.GetValue<string>().ShouldBe("2028-02-29");
        Should.Throw<InvalidOperationException>(() => AuditValues.Node(1.5d));
        Should.Throw<InvalidOperationException>(() => AuditValues.Text(TimeSpan.Zero));
        AuditValues.FieldName("FiscalAddressJson").ShouldBe("fiscalAddress");
        AuditValues.FieldName("Rfc").ShouldBe("rfc");
        Should.Throw<InvalidOperationException>(() => new AuditedFields<Employer>().Plain("Rfc").Personal("Rfc"));
        Should.Throw<InvalidOperationException>(() => new AuditedFields<Employer>().Plain("Rfc").Unaudited("Rfc"));
    }

    private static PlainChange Plain(IEnumerable<AuditChange> changes, string field) =>
        changes.Single(change => change.Field == field).ShouldBeOfType<PlainChange>(field);

    private static Employer Employer(string personType) => new()
    {
        Id = EmployerId,
        LegalName = "Comercializadora del Pacífico",
        Rfc = personType == "Moral" ? "CPR990101AB1" : "GOMR800229XY2",
        PersonType = personType,
        TaxRegime = "601",
        FiscalAddressJson = Address,
        LegalRepresentativeName = "Representante Legal",
        ScianCode = "4611",
        Jurisdiction = "Federal",
        Status = "Active",
        RowVersion = [1, 2, 3, 4, 5, 6, 7, 8],
    };

    /// <summary>The real model of <c>org</c>, over a connection string that is never opened: the change tracker needs no database.</summary>
    private static OrganizationDbContext Context() =>
        new(new DbContextOptionsBuilder<OrganizationDbContext>().UseSqlServer("Server=unused;Database=unused").Options, new NoTenant());

    private sealed class NoTenant : ITenantContext
    {
        public TenantId? TenantId => null;
    }
}
