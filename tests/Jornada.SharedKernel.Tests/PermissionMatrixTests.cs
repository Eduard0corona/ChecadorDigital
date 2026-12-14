using System.Reflection;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.SharedKernel.Tests;

/// <summary>
/// The catalogue of roles (02 §5.2, 06 ENT-Role) and the matrix of permissions (05 §8.5, 07 §2.3). The invariants are written with the numbers and the
/// words of the documents, not with the code: a change of the matrix that breaks one of them fails here before any endpoint uses it.
/// </summary>
public sealed class PermissionMatrixTests
{
    private static readonly PermissionScope[] OthersScopes = [PermissionScope.Team, PermissionScope.Organization, PermissionScope.Tenant];

    [Fact]
    public void The_catalogue_has_the_twelve_roles_of_06_with_their_codes_and_flags()
    {
        // 06 ENT-Role, in the order of 02 §5.2 plus the executive viewer (D40).
        Roles.All.Select(static role => role.Code).ShouldBe(
        [
            "Employee", "Manager", "Delegate", "HrGeneralist", "TenantAdmin", "Payroll", "Auditor", "DeviceAdmin", "ExecutiveViewer", "KioskDevice",
            "PlatformAdmin", "PlatformSupport",
        ]);
        Roles.All.ShouldAllBe(static role => role.Code.Length <= 32, "plat.Role.Code is vc(32)");

        // RequiresMfa: 1 for all but Employee and KioskDevice; IsDerived: Manager and Delegate; AggregatesOnly: ExecutiveViewer only.
        Roles.All.Where(static role => !role.RequiresMfa).Select(static role => role.Code).ShouldBe(["Employee", "KioskDevice"]);
        Roles.All.Where(static role => role.IsDerived).Select(static role => role.Code).ShouldBe(["Manager", "Delegate"]);
        Roles.All.Where(static role => role.AggregatesOnly).Select(static role => role.Code).ShouldBe(["ExecutiveViewer"]);
        Roles.All.Where(static role => role.IsPlatform).Select(static role => role.Code).ShouldBe(["PlatformAdmin", "PlatformSupport"]);

        // The columns of 07 §2.3: the manager and the delegate share MGR.
        Roles.All.Select(static role => role.Abbreviation).Distinct().ShouldBe(["EMP", "MGR", "HR", "ADM", "PAY", "AUD", "DEV", "EXE", "KSK", "PLA", "SUP"]);
    }

    [Theory]
    [InlineData("TenantAdmin", true)]
    [InlineData("tenantadmin", false)]
    [InlineData("Superuser", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_role_is_found_by_its_exact_code_only(string? code, bool found) => (Roles.Find(code) is not null).ShouldBe(found);

    [Theory]
    [InlineData("Punch.Record", true)]
    [InlineData("SensitiveData.ViewSelfie", true)]
    [InlineData("Punch", false)]
    [InlineData("punch.record", false)]
    [InlineData("Punch.", false)]
    [InlineData("Punch..Record", false)]
    [InlineData("Punch.Record ", false)]
    [InlineData("Punch.Récord", false)]
    public void A_permission_is_written_area_dot_action_in_pascal_case(string code, bool valid)
    {
        if (valid)
        {
            new PermissionCode(code).Value.ShouldBe(code);
        }
        else
        {
            Should.Throw<ArgumentException>(() => new PermissionCode(code));
        }
    }

    [Fact]
    public void A_permission_fits_the_column_of_plat_role_permission()
    {
        Should.NotThrow(() => new PermissionCode("A.B" + new string('b', 93)));
        Should.Throw<ArgumentException>(() => new PermissionCode("A.B" + new string('b', 94)), "plat.RolePermission.Permission is vc(96)");
    }

    [Fact]
    public void Every_permission_of_the_catalogue_is_in_the_matrix_once_with_a_group_of_07_and_at_least_one_role()
    {
        var catalogue = typeof(Permissions).GetFields(BindingFlags.Public | BindingFlags.Static).Select(static field => (PermissionCode)field.GetValue(null)!).ToList();
        var matrix = PermissionMatrix.Definitions.Select(static definition => definition.Permission).ToList();

        matrix.ShouldBe(matrix.Distinct(), "one definition per permission");
        matrix.ShouldBe(catalogue, ignoreOrder: true);
        PermissionMatrix.Definitions.ShouldAllBe(static definition => definition.Group.StartsWith("API-", StringComparison.Ordinal));
        PermissionMatrix.Definitions.ShouldAllBe(static definition => definition.Grants.Count > 0);
        PermissionMatrix.Definitions.ShouldAllBe(
            static definition => definition.Grants.Select(static grant => grant.Role).Distinct().Count() == definition.Grants.Count,
            "one cell per role");
    }

    [Fact]
    public void SEC_028_the_auditor_only_reads_and_never_changes_the_data_of_others()
    {
        // 05 §8.5: "Auditor con vigencia y solo lectura"; 07 §2.3 marks every cell of AUD as R.
        Writing(Roles.Auditor).Where(static grant => grant.Grant.Scope != PermissionScope.Self).ShouldBeEmpty();
    }

    [Fact]
    public void SEC_028_the_executive_viewer_only_sees_the_data_of_others_as_aggregates()
    {
        // D40: aggregated metrics only, never lists of people nor individual detail; 07 §2.3 gives EXE a G in API-Reports and nothing else of others.
        var others = PermissionMatrix.Definitions
            .SelectMany(static definition => definition.Grants.Where(static grant => grant.Role == Roles.ExecutiveViewer).Select(grant => (definition.Permission, grant)))
            .Where(static pair => pair.grant.Scope != PermissionScope.Self)
            .ToList();

        others.Select(static pair => (pair.Permission, pair.grant.Scope)).ShouldBe([(Permissions.ReportView, PermissionScope.Aggregates)]);
    }

    [Fact]
    public void SEC_028_the_kiosk_only_punches_at_its_work_site()
    {
        // 07 §2.3: KSK ✓ (su centro) in API-Punches (registrar) and API-Sync, and nothing else (time is in API-System, open to any session).
        PermissionMatrix.Definitions
            .SelectMany(static definition => definition.Grants.Where(static grant => grant.Role == Roles.KioskDevice).Select(grant => (definition.Permission, grant.Scope)))
            .ShouldBe([(Permissions.PunchRecord, PermissionScope.Site)]);
    }

    [Fact]
    public void SEC_028_the_platform_never_reaches_the_data_of_workers_and_the_support_only_reads_them_with_an_assisted_access()
    {
        // 05 §8.5, PRV-031: the realm of the platform has no access to data of workers; the support reads (R) with an approved grant.
        var platform = PermissionMatrix.Definitions
            .SelectMany(static definition => definition.Grants.Where(static grant => grant.Role.IsPlatform).Select(grant => (Definition: definition, Grant: grant)))
            .ToList();

        platform.ShouldAllBe(static pair => pair.Grant.Scope == PermissionScope.Platform || pair.Grant.Scope == PermissionScope.SupportGrant);
        platform.Where(static pair => pair.Grant.Role == Roles.PlatformAdmin).ShouldAllBe(static pair => pair.Definition.Group == "API-Platform");
        platform.Where(static pair => pair.Grant.Scope == PermissionScope.SupportGrant).ShouldAllBe(static pair => !pair.Definition.ChangesData);
        PermissionMatrix.Definitions.SelectMany(static definition => definition.Grants)
            .Where(static grant => grant.Scope is PermissionScope.Platform or PermissionScope.SupportGrant)
            .ShouldAllBe(static grant => grant.Role.IsPlatform, "only the platform has those scopes");
    }

    [Fact]
    public void SEC_028_a_derived_role_reaches_its_team_at_most()
    {
        // D38: the manager (and their delegate) get the scope of their team, never an organizational one.
        PermissionMatrix.Definitions.SelectMany(static definition => definition.Grants)
            .Where(static grant => grant.Role.IsDerived)
            .ShouldAllBe(static grant => grant.Scope == PermissionScope.Self || grant.Scope == PermissionScope.Team);
        PermissionMatrix.Definitions.SelectMany(static definition => definition.Grants)
            .Where(static grant => grant.Scope == PermissionScope.Team)
            .ShouldAllBe(static grant => grant.Role.IsDerived, "a team scope comes from a manager assignment or a delegation");
    }

    [Fact]
    public void SEC_028_the_evidence_of_others_needs_a_sensitive_data_grant_and_the_worker_only_sees_their_own_coordinates()
    {
        // 07 §2.3 (evidencia): "S (sus coordenadas en historial, PRV-017)" for the worker; "O + grant", "A + grant", "O R + grant" for the others.
        // 07 §3: GET /punches/{punchId}/location "EMP (propio)"; GET /punches/{punchId}/selfie "HR, ADM, AUD (grant)", without the worker.
        foreach (var permission in new[] { Permissions.PunchViewLocation, Permissions.PunchViewSelfie })
        {
            PermissionMatrix.Find(permission).ShouldNotBeNull().Grants.Where(static grant => grant.Scope != PermissionScope.Self)
                .ShouldAllBe(static grant => grant.Condition == PermissionCondition.SensitiveDataGrant, permission.Value);
        }

        PermissionMatrix.Find(Permissions.PunchViewLocation)!.Grants.Where(static grant => grant.Scope == PermissionScope.Self).Select(static grant => grant.Role)
            .ShouldBe([Roles.Employee]);
        PermissionMatrix.Find(Permissions.PunchViewSelfie)!.Grants.ShouldNotContain(static grant => grant.Scope == PermissionScope.Self, "07 §3 gives no worker the selfie");
    }

    [Fact]
    public void SEC_028_every_condition_of_a_cell_is_where_07_puts_it_and_nowhere_else()
    {
        // 07 §2.3: "+ grant" (evidencia), "T (proponer si política)" (correcciones; also on Correction.Create, the permission of the route that proposes),
        // "O (si se otorga)" (exportación para la autoridad, auditor), "O R (dispositivos)" (bitácora, administrador de dispositivos).
        var conditioned = PermissionMatrix.Definitions
            .SelectMany(static definition => definition.Grants.Where(static grant => grant.Condition != PermissionCondition.None)
                .Select(grant => $"{definition.Permission} {grant.Role.Code} {grant.Condition}"))
            .ToList();

        conditioned.ShouldBe(
        [
            "Punch.ViewLocation HrGeneralist SensitiveDataGrant",
            "Punch.ViewLocation TenantAdmin SensitiveDataGrant",
            "Punch.ViewLocation Auditor SensitiveDataGrant",
            "Punch.ViewSelfie HrGeneralist SensitiveDataGrant",
            "Punch.ViewSelfie TenantAdmin SensitiveDataGrant",
            "Punch.ViewSelfie Auditor SensitiveDataGrant",
            "Correction.Propose Manager CompanyPolicy",
            "Correction.Propose Delegate CompanyPolicy",
            "Correction.Create Manager CompanyPolicy",
            "Correction.Create Delegate CompanyPolicy",
            "Audit.View DeviceAdmin DeviceEntriesOnly",
            "Export.Authority Auditor ExplicitGrant",
            "LegalHold.Manage HrGeneralist ExplicitGrant",
        ], ignoreOrder: true);
    }

    [Fact]
    public void A_permission_never_built_with_its_code_is_denied_like_one_outside_the_matrix()
    {
        // default(PermissionCode) has no code: it must be denied by default, never fail (SEC-028).
        PermissionMatrix.Find(default).ShouldBeNull();
        PermissionMatrix.RolesWith(default).ShouldBeEmpty();
        PermissionMatrix.GrantsOf(default, Roles.All).ShouldBeEmpty();
    }

    [Fact]
    public void Only_the_tenant_administrator_manages_roles_and_sensitive_data_grants_and_approves_an_assisted_access()
    {
        // 07 §2.3: API-Admin-Policies (roles y permisos de datos sensibles) and API-SupportAccess (tenant aprueba) are A only.
        PermissionMatrix.RolesWith(Permissions.RoleManage).ShouldBe([Roles.TenantAdmin]);
        PermissionMatrix.RolesWith(Permissions.SupportAccessApprove).ShouldBe([Roles.TenantAdmin]);
        PermissionMatrix.RolesWith(Permissions.PlatformManage).ShouldBe([Roles.PlatformAdmin]);
    }

    [Fact]
    public void The_permissions_of_several_roles_add_up_and_each_keeps_its_own_scope()
    {
        // 02 §5.2: "una misma persona puede tener varios roles; los permisos se suman y el alcance se evalúa por permiso".
        var employee = PermissionMatrix.PermissionsOf([Roles.Employee]);
        var hr = PermissionMatrix.PermissionsOf([Roles.HrGeneralist]);
        var both = PermissionMatrix.PermissionsOf([Roles.Employee, Roles.HrGeneralist]);

        both.ShouldBe(employee.Union(hr), ignoreOrder: true);
        employee.ShouldContain(Permissions.TimesheetRespondOwn);
        employee.ShouldNotContain(Permissions.PunchView, "a worker never reads the punches of others");
        hr.ShouldNotContain(Permissions.TimesheetRespondOwn);
        PermissionMatrix.GrantsOf(Permissions.TimesheetView, [Roles.Employee, Roles.HrGeneralist]).Select(static grant => (grant.Role, grant.Scope))
            .ShouldBe([(Roles.Employee, PermissionScope.Self), (Roles.HrGeneralist, PermissionScope.Organization)], ignoreOrder: true);
        PermissionMatrix.PermissionsOf([]).ShouldBeEmpty("no role, no permission: denied by default");
    }

    [Fact]
    public void A_permission_outside_the_matrix_has_no_role()
    {
        var unknown = new PermissionCode("Nowhere.ToBeFound");

        PermissionMatrix.Find(unknown).ShouldBeNull();
        PermissionMatrix.RolesWith(unknown).ShouldBeEmpty();
        PermissionMatrix.GrantsOf(unknown, Roles.All).ShouldBeEmpty();
    }

    private static IEnumerable<(PermissionCode Permission, PermissionGrant Grant)> Writing(Role role) =>
        PermissionMatrix.Definitions
            .Where(static definition => definition.ChangesData)
            .SelectMany(definition => definition.Grants.Where(grant => grant.Role == role).Select(grant => (definition.Permission, grant)));

    [Fact]
    public void A_read_only_cell_holds_no_permission_that_changes_the_data_of_others()
    {
        // 07 §2.3 cells marked R for roles that otherwise act: MGR in API-Timesheets, PAY in corrections, notices and requests, HR in API-Kiosks.
        foreach (var (permission, role) in new[]
        {
            (Permissions.TimesheetManage, Roles.Manager),
            (Permissions.CorrectionResolve, Roles.Payroll),
            (Permissions.NoticeAcknowledge, Roles.Payroll),
            (Permissions.RequestManage, Roles.Payroll),
            (Permissions.KioskManage, Roles.HrGeneralist),
        })
        {
            PermissionMatrix.RolesWith(permission).ShouldNotContain(role, $"{role.Code} reads {permission} only");
        }

        PermissionMatrix.Definitions.Where(static definition => definition.ChangesData)
            .SelectMany(static definition => definition.Grants)
            .Where(static grant => OthersScopes.Contains(grant.Scope))
            .ShouldAllBe(static grant => grant.Role != Roles.Auditor && grant.Role != Roles.PlatformSupport && grant.Role != Roles.ExecutiveViewer);
    }
}
