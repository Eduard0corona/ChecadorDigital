using Jornada.SharedKernel.Authorization;
using Shouldly;
using static Jornada.SharedKernel.Authorization.Permissions;

namespace Jornada.SharedKernel.Tests;

/// <summary>
/// The matrix of 07 §2.3 written again, row by row, with the letters of the document, and compared with what <see cref="PermissionMatrix"/> gives each
/// column. The invariants of <see cref="PermissionMatrixTests"/> catch a grant that breaks a rule; this catches a cell copied wrong.
/// </summary>
/// <remarks>
/// <para>Rendering of a cell (the letters of 07 §2.3): <c>S</c> (Self), <c>T</c> (Team), <c>O</c> (Organization), <c>A</c> (Tenant), <c>G</c>
/// (Aggregates), <c>✓</c> (the work site of the kiosk, the realm of the platform), nothing for an assisted access of the support; <c>R</c> when the column
/// only reads in a row where others change data; <c>—</c> without access. The columns are those of 07 §2.3; the manager and the delegate share MGR.</para>
/// <para>Normalized on purpose, with the original in the comment of the row: a row that only reads (no permission of the row changes data) never gets
/// <c>R</c>, because there is nothing to separate (07 writes "T R" in API-Punches (consultar) and "O + grant" in the evidence, both reads); the
/// conditions ("+ grant", "si se otorga", "si política", "dispositivos") are checked by <see cref="PermissionMatrixTests"/>, not here.</para>
/// </remarks>
public sealed class PermissionMatrixTranscriptionTests
{
    private static readonly string[] Columns = ["EMP", "MGR", "HR", "ADM", "PAY", "AUD", "DEV", "EXE", "KSK", "PLA", "SUP"];

    public static TheoryData<string, PermissionCode[], string> Rows => new()
    {
        // Row of 07 §2.3 | permissions of the row | EMP · MGR · HR · ADM · PAY · AUD · DEV · EXE · KSK · PLA · SUP
        { "API-Me (perfil, contexto, historial propio)", [PunchViewOwn, MeView, MeUpdate], "S S S S S S S S — — —" },
        { "API-Punches (registrar) · API-Sync", [PunchRecord, PunchViewReceipt], "S S S S S — — — ✓ — —" },

        // 07: — · T R · O R · A R · O R · O R · — · — · — · — · R (a row that only reads).
        { "API-Punches (consultar de otros)", [PunchView], "— T O A O O — — — — R" },

        // 07: S · — · O + grant · A + grant · — · O R + grant (a row that only reads).
        { "API-Punches (evidencia)", [PunchViewLocation, PunchViewSelfie], "S — O A — O — — — — —" },
        { "API-Devices", [DeviceManageOwn], "S S S S S — — — — — —" },
        { "API-PunchReviews", [PunchReviewView, PunchReviewResolve, PunchReviewReopen], "— T O A — O·R — — — — R" },
        { "API-Corrections", [CorrectionView, CorrectionRespondOwn, CorrectionCreate, CorrectionPropose, CorrectionResolve], "S T O A O·R O·R — — — — R" },
        { "API-Timesheets", [TimesheetView, TimesheetRespondOwn, TimesheetManage], "S T·R O A O·R O·R — — — — R" },
        { "API-Notices", [NoticeView, NoticeSubmitOwn, NoticeAcknowledge], "S T O A O·R O·R — — — — R" },
        { "API-Requests, API-Vacations, API-Overtime", [RequestView, RequestSubmitOwn, RequestManage, RequestCancel, RequestRevoke], "S T O A O·R O·R — — — — R" },
        { "API-Approvals", [ApprovalDecide, ApprovalReassign], "— T O A — — — — — — —" },
        { "API-Team", [TeamView], "— T O A — — — — — — R" },

        // Not a row of 07 §2.3: 04 REP-003 "CSV de la lista" for the roles of GET /team/today without support (BLK-F1-032 part 32e-2).
        { "API-Team (exportación)", [TeamExport], "— T O A — — — — — — —" },
        // 07 §2.3 gives the group one row; the row of /employers in API-Admin-Organization keeps their changes for the administrator (ADM, HR R).
        { "API-Admin-Organization", [OrganizationView, OrganizationManage, EmployerManage, AllowedIpRangeManage], "— — O A — O·R — — — — R" },

        // 07: HR "O R (credenciales: O)": it changes the credentials, so the column is not read only.
        { "API-Kiosks", [KioskView, KioskManage, KioskManageCredentials], "— — O A — — O — — — R" },
        { "API-Geofences", [GeofenceView, GeofenceManage], "— — O A — O·R O·R — — — R" },
        // The row of /verification-rules in API-Admin-Policies keeps the rules for the administrator ("ADM (reauth)"; BLK-F1-005).
        { "API-Admin-Policies (políticas, reglas, …)", [PolicyView, PolicyManage, PolicyConfigure], "— — O A — O·R — — — — R" },
        { "API-Admin-Policies (roles y permisos de datos sensibles)", [RoleManage], "— — — A — — — — — — —" },

        // Not a row of 07 §2.3: the table of API-Admin-Policies gives GET/POST /employees/{employeeId}/shift-overrides to "MGR, HR" (RF-TUR-003); the
        // administrator holds the whole group and the reading follows it (BLK-F2-003 part 3f).
        { "API-Admin-Policies (sobrescrituras de turno por fecha)", [ShiftOverrideView, ShiftOverrideManage], "— T O A — O·R — — — — R" },

        // Not a row of 07 §2.3: the table of API-Admin-Policies gives GET /legal-parameters to "HR, ADM, PAY, AUD" (read only for the tenant).
        { "API-Admin-Policies (parámetros legales vigentes)", [LegalParameterView], "— — O A O O — — — — —" },
        { "API-Admin-Policies (convenio y aviso) · API-Agreement, API-Privacy", [AgreementAcceptOwn, AgreementView, AgreementManage], "S S O·R A — O·R — — — — R" },

        // Not a row of 07 §2.3: the table of API-Admin-Policies gives POST /employees/{employeeId}/agreement-acceptances to "HR" (RN-189: "RH"); the
        // administrator holds the whole group (BLK-F1-020 part 20g).
        { "API-Admin-Policies (aceptación en papel, CCT o RIT)", [AgreementRecordAcceptance], "— — O A — — — — — — —" },
        { "API-Admin-Policies (retención) · API-Privacy-Admin (legal hold)", [RetentionView, RetentionManage], "— — O·R A — O·R — — — — —" },

        // Not a row of 07 §2.3: the table of API-Privacy-Admin gives POST /legal-holds to "ADM, HR (con permiso)" (06 ENT-LegalHold: "RH con permiso
        // LegalHold.Manage"); HR holds it only by an explicit grant, which PermissionMatrixTests checks (BLK-F1-033 part 33d).
        { "API-Privacy-Admin (colocar legal hold)", [LegalHoldManage], "— — O A — — — — — — —" },

        // 07: — · — · O R · A R · — · O R · O R (dispositivos) (a row that only reads).
        { "API-Admin-Policies (bitácora)", [AuditView], "— — O A — O O — — — —" },
        { "API-Privacy-Admin (ARCO)", [ArcoSubmitOwn, ArcoView, ArcoResolve], "S — O A — O·R — — — — —" },
        { "API-PayPeriods", [PayPeriodView, PayPeriodClose], "— — O A O O·R — — — — R" },
        { "API-Reports, API-Metrics", [ReportView], "S T O A O O — G — — R" },

        // Not a row of 07 §2.3: the table of API-Exports gives POST /exports/reports to "MGR, HR, ADM, PAY, AUD"; its synchronous CSV (BLK-F1-032 part 32e-1).
        { "API-Exports (reportes)", [ReportExport], "— T O A O O — — — — —" },

        // 07: AUD "O (si se otorga)".
        { "API-Exports (autoridad)", [ExportAuthority], "S — O A — O — — — — —" },
        { "API-Exports (nómina)", [ExportPayroll], "— — O A O — — — — — —" },

        // 07: — · — · O R · A R · — · O R · … · R (a row that only reads).
        { "API-Integrity", [IntegrityView], "— — O A — O — — — — R" },
        { "API-Notifications", [NotificationManageOwn], "S S S S S S S S — — —" },

        // 07: SUP "solicita" (it asks for the access, in the realm of the platform).
        { "API-SupportAccess", [SupportAccessApprove, SupportAccessRequest], "— — — A — — — — — — ✓" },

        // 07: PLA ✓ · SUP R (it reads the platform).
        { "API-Platform", [PlatformView, PlatformManage], "— — — — — — — — — ✓ ✓·R" },
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public void Each_row_of_07_is_what_the_matrix_gives_each_column(string row, PermissionCode[] permissions, string expected)
    {
        var definitions = permissions.Select(static permission => PermissionMatrix.Find(permission).ShouldNotBeNull(permission.Value)).ToList();
        var rowChangesData = definitions.Exists(static definition => definition.ChangesData);

        var cells = Columns.Select(column => Cell(definitions, column, rowChangesData)).ToList();

        string.Join(' ', cells).ShouldBe(expected, row);
    }

    /// <summary>
    /// The rows whose cells 07 §2.3 narrows with words (which action of the row a column holds): a cell is per row above, so here each permission of those
    /// rows names its roles, in the order of 02 §5.2.
    /// </summary>
    public static TheoryData<PermissionCode, string> NarrowedCells => new()
    {
        // API-Punches (evidencia): the worker, only their coordinates; 07 §3 gives the selfie to HR, ADM and AUD (grant).
        { PunchViewLocation, "Employee HrGeneralist TenantAdmin Auditor" },
        { PunchViewSelfie, "HrGeneralist TenantAdmin Auditor" },

        // API-PunchReviews: T · O · A resolve; reopening is "HR, ADM" (the row of /punches/{punchId}/reopen-review in 07).
        { PunchReviewResolve, "Manager Delegate HrGeneralist TenantAdmin" },
        { PunchReviewReopen, "HrGeneralist TenantAdmin" },

        // API-Corrections: S (aceptar, rechazar, solicitar) · T (proponer si política) · O (proponer, resolver) · A.
        // The route of POST /corrections: "EMP, MGR (si manager_can_propose), HR, ADM" (07 API-Corrections); the worker requests, the others propose.
        { CorrectionRespondOwn, "Employee" },
        { CorrectionCreate, "Employee Manager Delegate HrGeneralist TenantAdmin" },
        { CorrectionPropose, "Manager Delegate HrGeneralist TenantAdmin" },
        { CorrectionResolve, "HrGeneralist TenantAdmin" },

        // API-Timesheets: T R for the manager; O and A handle the objections.
        { TimesheetRespondOwn, "Employee" },
        { TimesheetManage, "HrGeneralist TenantAdmin" },

        // API-Notices: T (enterado, clasificar) · O · A.
        { NoticeSubmitOwn, "Employee" },
        { NoticeAcknowledge, "Manager Delegate HrGeneralist TenantAdmin" },

        // API-Requests: the worker asks; T · O · A act. Cancelling is "EMP, HR" and revoking "HR" (the rows of /requests/{requestId}/cancel and /revoke in
        // 07; BLK-F2-004 part 4e-2b).
        { RequestSubmitOwn, "Employee" },
        { RequestManage, "Manager Delegate HrGeneralist TenantAdmin" },
        { RequestCancel, "Employee HrGeneralist" },
        { RequestRevoke, "HrGeneralist" },

        // API-Approvals: T · O (reasignar) · A.
        { ApprovalDecide, "Manager Delegate HrGeneralist TenantAdmin" },
        { ApprovalReassign, "HrGeneralist TenantAdmin" },

        // API-Admin-Organization: "ADM (HR R)" for the employers and their registrations; "ADM (reauth)" for the allowed IP ranges; the work sites and the
        // tree, "ADM, HR (O)".
        { EmployerManage, "TenantAdmin" },
        { AllowedIpRangeManage, "TenantAdmin" },
        { OrganizationManage, "HrGeneralist TenantAdmin" },

        // API-Admin-Policies: "ADM (reauth)" for the rules of verification; the schedules and the holidays, "HR, ADM".
        { PolicyConfigure, "TenantAdmin" },
        { PolicyManage, "HrGeneralist TenantAdmin" },

        // API-Admin-Policies (sobrescrituras de turno por fecha): the row of 07 gives the change to "MGR, HR", and the administrator holds the group.
        { ShiftOverrideManage, "Manager Delegate HrGeneralist TenantAdmin" },

        // API-Kiosks: HR "O R (credenciales: O)" · ADM A · DEV O · SUP R.
        { KioskView, "HrGeneralist TenantAdmin DeviceAdmin PlatformSupport" },
        { KioskManage, "TenantAdmin DeviceAdmin" },
        { KioskManageCredentials, "HrGeneralist TenantAdmin DeviceAdmin" },

        // API-Admin-Policies (convenio y aviso) · API-Agreement: S (aceptar) · S · O R · A.
        { AgreementAcceptOwn, "Employee Manager Delegate" },
        { AgreementManage, "TenantAdmin" },

        // API-Privacy-Admin (ARCO): S (crear y consultar propias) · O · A · O R.
        { ArcoSubmitOwn, "Employee" },
        { ArcoResolve, "HrGeneralist TenantAdmin" },

        // API-SupportAccess: the tenant approves; the support asks.
        { SupportAccessApprove, "TenantAdmin" },
        { SupportAccessRequest, "PlatformSupport" },
    };

    [Theory]
    [MemberData(nameof(NarrowedCells))]
    public void Each_action_of_a_narrowed_row_is_held_by_the_roles_07_names(PermissionCode permission, string roles) =>
        string.Join(' ', PermissionMatrix.RolesWith(permission).Select(static role => role.Code)).ShouldBe(roles, permission.Value);

    [Fact]
    public void Every_permission_of_the_matrix_is_in_one_row_of_the_transcription()
    {
        var transcribed = Rows.SelectMany(static row => row.Data.Item2).ToList();

        transcribed.ShouldBe(transcribed.Distinct(), "a permission belongs to one row");
        transcribed.ShouldBe(PermissionMatrix.Definitions.Select(static definition => definition.Permission), ignoreOrder: true);
    }

    [Fact]
    public void The_manager_and_the_delegate_hold_the_same_cells()
    {
        foreach (var definition in PermissionMatrix.Definitions)
        {
            definition.Grants.Where(static grant => grant.Role == Roles.Delegate).Select(static grant => (grant.Scope, grant.Condition))
                .ShouldBe(definition.Grants.Where(static grant => grant.Role == Roles.Manager).Select(static grant => (grant.Scope, grant.Condition)), definition.Permission.Value);
        }
    }

    private static string Cell(List<PermissionDefinition> definitions, string column, bool rowChangesData)
    {
        var held = definitions
            .SelectMany(static definition => definition.Grants.Select(grant => (Definition: definition, Grant: grant)))
            .Where(pair => pair.Grant.Role.Abbreviation == column)
            .ToList();
        if (held.Count == 0)
        {
            return "—";
        }

        var letters = string.Concat(held.Select(static pair => Letter(pair.Grant.Scope)).Distinct().Order(StringComparer.Ordinal));
        var readsOnly = rowChangesData && !held.Exists(static pair => pair.Definition.ChangesData);
        return (letters, readsOnly) switch
        {
            ("", _) => "R",
            (_, true) => letters + "·R",
            _ => letters,
        };
    }

    private static string Letter(PermissionScope scope) => scope switch
    {
        PermissionScope.Self => "S",
        PermissionScope.Team => "T",
        PermissionScope.Organization => "O",
        PermissionScope.Tenant => "A",
        PermissionScope.Aggregates => "G",
        PermissionScope.Site or PermissionScope.Platform => "✓",
        PermissionScope.SupportGrant => string.Empty,
        _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, "A scope without a letter."),
    };
}
