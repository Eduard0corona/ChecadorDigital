using System.Collections.Frozen;
using static Jornada.SharedKernel.Authorization.PermissionCondition;
using static Jornada.SharedKernel.Authorization.Permissions;
using static Jornada.SharedKernel.Authorization.PermissionScope;
using static Jornada.SharedKernel.Authorization.Roles;

namespace Jornada.SharedKernel.Authorization;

/// <summary>
/// The static, versioned matrix of roles and permissions (05 §8.5): the matrix of 07 §2.3 with one or more permissions per group, the source of truth of
/// <c>plat.Role</c> and <c>plat.RolePermission</c> (06 ENT-Role) and of the extensions <c>x-permission</c> and <c>x-roles</c> of the contract. A person
/// with several roles adds up their permissions, and the scope is evaluated per permission (02 §5.2). The column <c>MGR</c> of 07 §2.3 holds both
/// derived roles: the direct manager and their delegate.
/// </summary>
public static class PermissionMatrix
{
    /// <summary>The version of the matrix; it goes up with every change of a grant.</summary>
    public const int Version = 11;

    /// <summary>Every permission with its group and the roles that hold it.</summary>
    public static IReadOnlyList<PermissionDefinition> Definitions { get; } = Build();

    private static readonly FrozenDictionary<string, PermissionDefinition> ByCode =
        Definitions.ToFrozenDictionary(static definition => definition.Permission.Value, StringComparer.Ordinal);

    /// <summary>
    /// The definition of a permission, or null when the matrix does not have it; also for a <c>default</c> permission (never built with its code), which is
    /// denied like any permission outside the matrix instead of failing.
    /// </summary>
    public static PermissionDefinition? Find(PermissionCode permission) => permission.Value is { } code ? ByCode.GetValueOrDefault(code) : null;

    /// <summary>The roles that hold a permission, in the order of 02 §5.2 (empty when the matrix does not have it).</summary>
    public static IReadOnlyList<Role> RolesWith(PermissionCode permission) =>
        Find(permission) is { } definition ? [.. Roles.All.Where(role => definition.Grants.Any(grant => grant.Role == role))] : [];

    /// <summary>The permissions that some of the roles hold (the effective permissions of a person in a tenant).</summary>
    public static IReadOnlySet<PermissionCode> PermissionsOf(IEnumerable<Role> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var held = roles.ToHashSet();
        return Definitions.Where(definition => definition.Grants.Any(grant => held.Contains(grant.Role))).Select(static definition => definition.Permission).ToHashSet();
    }

    /// <summary>The grants of a permission to some of the roles (how far it reaches for each one and with what condition).</summary>
    public static IReadOnlyList<PermissionGrant> GrantsOf(PermissionCode permission, IEnumerable<Role> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var held = roles.ToHashSet();
        return Find(permission) is { } definition ? [.. definition.Grants.Where(grant => held.Contains(grant.Role))] : [];
    }

    private static PermissionDefinition[] Build() =>
    [
        // API-Punches (registrar) and API-Sync: S for whoever punches; the kiosk at its work site.
        Writes(PunchRecord, "API-Punches", S(Employee), Mgr(Self), S(HrGeneralist), S(TenantAdmin), S(Payroll), G(KioskDevice, Site)),
        Reads(PunchViewOwn, "API-Me", Own()),
        Reads(PunchViewReceipt, "API-Punches", S(Employee), Mgr(Self), S(HrGeneralist), S(TenantAdmin), S(Payroll)),

        // API-Punches (consultar de otros): T R · O R · A R · O R · O R · R (support).
        Reads(PunchView, "API-Punches", Mgr(Team), O(HrGeneralist), A(TenantAdmin), O(Payroll), O(Auditor), Support()),

        // API-Punches (evidencia): the worker sees their own coordinates (07 §2.3 "S (sus coordenadas en historial)"; 07 §3: location "EMP (propio)");
        // the selfie only with a sensitive data grant (07 §3: selfie "HR, ADM, AUD (grant)"), the worker's own included.
        Reads(
            PunchViewLocation,
            "API-Punches",
            S(Employee),
            G(HrGeneralist, Organization, SensitiveDataGrant),
            G(TenantAdmin, Tenant, SensitiveDataGrant),
            G(Auditor, Organization, SensitiveDataGrant)),
        Reads(
            PunchViewSelfie,
            "API-Punches",
            G(HrGeneralist, Organization, SensitiveDataGrant),
            G(TenantAdmin, Tenant, SensitiveDataGrant),
            G(Auditor, Organization, SensitiveDataGrant)),

        // API-Me: S for every role of a tenant but the kiosk.
        Reads(MeView, "API-Me", Own()),
        Writes(MeUpdate, "API-Me", Own()),

        // API-Devices.
        Writes(DeviceManageOwn, "API-Devices", S(Employee), Mgr(Self), S(HrGeneralist), S(TenantAdmin), S(Payroll)),

        // API-PunchReviews: T · O · A · — · O R · R.
        Reads(PunchReviewView, "API-PunchReviews", Mgr(Team), O(HrGeneralist), A(TenantAdmin), O(Auditor), Support()),
        Writes(PunchReviewResolve, "API-PunchReviews", Mgr(Team), O(HrGeneralist), A(TenantAdmin)),
        // Reopening a review: "HR, ADM", the row of /punches/{punchId}/reopen-review in 07 (RN-180: "RH"; BLK-F1-018).
        Writes(PunchReviewReopen, "API-PunchReviews", O(HrGeneralist), A(TenantAdmin)),

        // API-Corrections: S (aceptar, rechazar, solicitar) · T (proponer si política) · O (proponer, resolver) · A · O R · O R · R.
        Reads(CorrectionView, "API-Corrections", S(Employee), Mgr(Team), O(HrGeneralist), A(TenantAdmin), O(Payroll), O(Auditor), Support()),
        Writes(CorrectionRespondOwn, "API-Corrections", S(Employee)),
        Writes(CorrectionPropose, "API-Corrections", Mgr(Team, CompanyPolicy), O(HrGeneralist), A(TenantAdmin)),
        Writes(CorrectionCreate, "API-Corrections", S(Employee), Mgr(Team, CompanyPolicy), O(HrGeneralist), A(TenantAdmin)),
        Writes(CorrectionResolve, "API-Corrections", O(HrGeneralist), A(TenantAdmin)),

        // API-Timesheets: S · T R · O · A · O R · O R · R.
        Reads(TimesheetView, "API-Timesheets", S(Employee), Mgr(Team), O(HrGeneralist), A(TenantAdmin), O(Payroll), O(Auditor), Support()),
        Writes(TimesheetRespondOwn, "API-Timesheets", S(Employee)),
        Writes(TimesheetManage, "API-Timesheets", O(HrGeneralist), A(TenantAdmin)),

        // API-Notices: S · T (enterado, clasificar) · O · A · O R · O R · R.
        Reads(NoticeView, "API-Notices", S(Employee), Mgr(Team), O(HrGeneralist), A(TenantAdmin), O(Payroll), O(Auditor), Support()),
        Writes(NoticeSubmitOwn, "API-Notices", S(Employee)),
        Writes(NoticeAcknowledge, "API-Notices", Mgr(Team), O(HrGeneralist), A(TenantAdmin)),

        // API-Requests, API-Vacations, API-Overtime: S · T · O · A · O R · O R · R.
        Reads(RequestView, "API-Requests", S(Employee), Mgr(Team), O(HrGeneralist), A(TenantAdmin), O(Payroll), O(Auditor), Support()),
        Writes(RequestSubmitOwn, "API-Requests", S(Employee)),
        Writes(RequestManage, "API-Requests", Mgr(Team), O(HrGeneralist), A(TenantAdmin)),
        // Cancelling and revoking: "EMP, HR" and "HR", the rows of /requests/{requestId}/cancel and /revoke in 07 (RN-182, RN-183; BLK-F2-004 part 4e-2b).
        // SUPUESTO 79 of the note of BLK-F2-004: the rows do not name the administrator, so it holds neither (PREGUNTA ABIERTA PA-F2-004-25).
        Writes(RequestCancel, "API-Requests", S(Employee), O(HrGeneralist)),
        Writes(RequestRevoke, "API-Requests", O(HrGeneralist)),

        // API-Approvals: T · O (reasignar) · A.
        Writes(ApprovalDecide, "API-Approvals", Mgr(Team), O(HrGeneralist), A(TenantAdmin)),
        Writes(ApprovalReassign, "API-Approvals", O(HrGeneralist), A(TenantAdmin)),

        // API-Team: T · O · A · R.
        Reads(TeamView, "API-Team", Mgr(Team), O(HrGeneralist), A(TenantAdmin), Support()),

        // API-Team (exportación): not a row of 07 §2.3; 04 REP-003 gives "CSV de la lista" to the manager (their team) and HR, and 07 GET /team/today to
        // "MGR, HR, ADM": those roles, without the read of support, which does not take the names of a tenant away in a file (BLK-F1-032 part 32e-2).
        Reads(TeamExport, "API-Team", Mgr(Team), O(HrGeneralist), A(TenantAdmin)),

        // API-Admin-Organization: O · A · O R · R.
        Reads(OrganizationView, "API-Admin-Organization", O(HrGeneralist), A(TenantAdmin), O(Auditor), Support()),
        Writes(OrganizationManage, "API-Admin-Organization", O(HrGeneralist), A(TenantAdmin)),
        // The employers and their registrations: ADM (HR R), the row of /employers in 07.
        Writes(EmployerManage, "API-Admin-Organization", A(TenantAdmin)),
        // The allowed ranges of a web punch: "ADM (reauth)", the row of /allowed-ip-ranges in 07 (BLK-F1-007).
        Writes(AllowedIpRangeManage, "API-Admin-Organization", A(TenantAdmin)),

        // API-Kiosks: O R (credenciales: O) · A · O (device administrator) · R.
        Reads(KioskView, "API-Kiosks", O(HrGeneralist), A(TenantAdmin), O(DeviceAdmin), Support()),
        Writes(KioskManage, "API-Kiosks", A(TenantAdmin), O(DeviceAdmin)),
        Writes(KioskManageCredentials, "API-Kiosks", O(HrGeneralist), A(TenantAdmin), O(DeviceAdmin)),

        // API-Geofences: O · A · O R (historial) · O R (device administrator) · R.
        Reads(GeofenceView, "API-Geofences", O(HrGeneralist), A(TenantAdmin), O(Auditor), O(DeviceAdmin), Support()),
        Writes(GeofenceManage, "API-Geofences", O(HrGeneralist), A(TenantAdmin)),

        // API-Admin-Policies (políticas, reglas, rutas, horarios, festivos, modalidades, tipos de ausencia): O · A · O R · R.
        Reads(PolicyView, "API-Admin-Policies", O(HrGeneralist), A(TenantAdmin), O(Auditor), Support()),
        Writes(PolicyManage, "API-Admin-Policies", O(HrGeneralist), A(TenantAdmin)),
        // The rules of verification: "ADM (reauth)", the row of /verification-rules in 07 (BLK-F1-005).
        Writes(PolicyConfigure, "API-Admin-Policies", A(TenantAdmin)),

        // API-Admin-Policies, GET/POST /employees/{employeeId}/shift-overrides (07: "MGR, HR"; RF-TUR-003, RN-040): the change of shift of a day is decided
        // by the manager of their team and by human resources of their scope, and the administrator holds the whole group; the reading follows the group
        // (AUD O R, SUP R), as the other rows of the group (BLK-F2-003 part 3f).
        Reads(ShiftOverrideView, "API-Admin-Policies", Mgr(Team), O(HrGeneralist), A(TenantAdmin), O(Auditor), Support()),
        Writes(ShiftOverrideManage, "API-Admin-Policies", Mgr(Team), O(HrGeneralist), A(TenantAdmin)),

        // API-Admin-Policies, GET /legal-parameters (07): the legal parameters in force, read only, for HR, ADM, PAY and AUD (payroll needs the caps and
        // the premiums; the catalogue has no personal data).
        Reads(LegalParameterView, "API-Admin-Policies", O(HrGeneralist), A(TenantAdmin), O(Payroll), O(Auditor)),

        // API-Admin-Policies (roles y permisos de datos sensibles): A only.
        Writes(RoleManage, "API-Admin-Policies", A(TenantAdmin)),

        // API-Admin-Policies (convenio y aviso) · API-Agreement, API-Privacy: S (aceptar) · S · O R · A · O R · R.
        Writes(AgreementAcceptOwn, "API-Agreement", S(Employee), Mgr(Self)),
        Reads(AgreementView, "API-Admin-Policies", O(HrGeneralist), A(TenantAdmin), O(Auditor), Support()),
        Writes(AgreementManage, "API-Admin-Policies", A(TenantAdmin)),
        // Registering an acceptance on paper, CCT or regulation: "HR", the row of /employees/{employeeId}/agreement-acceptances in 07 (RN-189: "RH"), and the
        // administrator, who holds the whole group (BLK-F1-020 part 20g).
        Writes(AgreementRecordAcceptance, "API-Admin-Policies", O(HrGeneralist), A(TenantAdmin)),

        // API-Admin-Policies (retención) · API-Privacy-Admin (legal hold): O R · A · O R.
        Reads(RetentionView, "API-Admin-Policies", O(HrGeneralist), A(TenantAdmin), O(Auditor)),
        Writes(RetentionManage, "API-Admin-Policies", A(TenantAdmin)),
        // Placing a legal hold (BLK-F1-033 part 33d): 06 ENT-LegalHold gives it to the administrator and to HR "con permiso LegalHold.Manage", so HR holds
        // it only by an explicit grant, which reaches nothing until grants exist (it fails closed). SUPUESTO: PRV-025 also names the auditor "con permiso",
        // but the auditor only reads (05 §8.5, SEC-028), so the matrix leaves the auditor out (PREGUNTA ABIERTA 28 of the note of BLK-F1-033).
        Writes(LegalHoldManage, "API-Privacy-Admin", G(HrGeneralist, Organization, ExplicitGrant), A(TenantAdmin)),

        // API-Admin-Policies (bitácora): O R · A R · O R · O R (dispositivos).
        Reads(AuditView, "API-Admin-Policies", O(HrGeneralist), A(TenantAdmin), O(Auditor), G(DeviceAdmin, Organization, DeviceEntriesOnly)),

        // API-Privacy-Admin (ARCO): S (crear y consultar propias) · O · A · O R.
        Writes(ArcoSubmitOwn, "API-Privacy-Admin", S(Employee)),
        Reads(ArcoView, "API-Privacy-Admin", S(Employee), O(HrGeneralist), A(TenantAdmin), O(Auditor)),
        Writes(ArcoResolve, "API-Privacy-Admin", O(HrGeneralist), A(TenantAdmin)),

        // API-PayPeriods: O · A · O · O R · R.
        Reads(PayPeriodView, "API-PayPeriods", O(HrGeneralist), A(TenantAdmin), O(Payroll), O(Auditor), Support()),
        Writes(PayPeriodClose, "API-PayPeriods", O(HrGeneralist), A(TenantAdmin), O(Payroll)),

        // API-Reports, API-Metrics: S (propios) · T · O · A · O · O · G (direction) · R. S is the summary of the worker (GET /me/summary of API-Me and its
        // alias GET /me/reports/summary, RF-MAR-013; BLK-F1-027 part 27b-2): their own record only, read from the session.
        Reads(
            ReportView,
            "API-Reports",
            S(Employee),
            Mgr(Team),
            O(HrGeneralist),
            A(TenantAdmin),
            O(Payroll),
            O(Auditor),
            G(ExecutiveViewer, Aggregates),
            Support()),

        // API-Exports (reportes): not a row of 07 §2.3; the table of API-Exports gives POST /exports/reports to "MGR, HR, ADM, PAY, AUD" (RF-REP-012): the
        // team of the manager, the scope of the organization and the whole tenant, never only one's own records nor the aggregates (D40; BLK-F1-032 part 32e-1).
        Reads(ReportExport, "API-Exports", Mgr(Team), O(HrGeneralist), A(TenantAdmin), O(Payroll), O(Auditor)),

        // API-Exports (autoridad): S (constancia propia) · O · A · O (si se otorga).
        Reads(ExportAuthority, "API-Exports", S(Employee), O(HrGeneralist), A(TenantAdmin), G(Auditor, Organization, ExplicitGrant)),

        // API-Exports (nómina): O · A · O.
        Reads(ExportPayroll, "API-Exports", O(HrGeneralist), A(TenantAdmin), O(Payroll)),

        // API-Integrity: O R · A R · O R · R.
        Reads(IntegrityView, "API-Integrity", O(HrGeneralist), A(TenantAdmin), O(Auditor), Support()),

        // API-Notifications: S for every role of a tenant but the kiosk.
        Writes(NotificationManageOwn, "API-Notifications", Own()),

        // API-SupportAccess: the tenant approves (A); the support asks.
        Writes(SupportAccessApprove, "API-SupportAccess", A(TenantAdmin)),
        Writes(SupportAccessRequest, "API-SupportAccess", G(PlatformSupport, Platform)),

        // API-Platform: ✓ for the platform administrator, R for the support.
        Reads(PlatformView, "API-Platform", G(PlatformAdmin, Platform), G(PlatformSupport, Platform)),
        Writes(PlatformManage, "API-Platform", G(PlatformAdmin, Platform)),
    ];

    private static PermissionDefinition Reads(PermissionCode permission, string group, params IEnumerable<PermissionGrant>[] grants) =>
        new(permission, group, ChangesData: false, [.. grants.SelectMany(static grant => grant)]);

    private static PermissionDefinition Writes(PermissionCode permission, string group, params IEnumerable<PermissionGrant>[] grants) =>
        new(permission, group, ChangesData: true, [.. grants.SelectMany(static grant => grant)]);

    private static PermissionGrant[] G(Role role, PermissionScope scope, PermissionCondition condition = None) => [new(role, scope, condition)];

    private static PermissionGrant[] S(Role role) => G(role, Self);

    private static PermissionGrant[] O(Role role) => G(role, Organization);

    private static PermissionGrant[] A(Role role) => G(role, Tenant);

    /// <summary>The column MGR of 07 §2.3: the direct manager and their delegate.</summary>
    private static PermissionGrant[] Mgr(PermissionScope scope, PermissionCondition condition = None) =>
        [new(Manager, scope, condition), new(Roles.Delegate, scope, condition)];

    /// <summary>The column SUP of 07 §2.3 (<c>R</c>): read only, in the tenants with an assisted access still valid.</summary>
    private static PermissionGrant[] Support() => G(PlatformSupport, SupportGrant);

    /// <summary>S for every role of a tenant but the kiosk (API-Me, API-Notifications).</summary>
    private static PermissionGrant[] Own() =>
        [.. new[] { Employee, Manager, Roles.Delegate, HrGeneralist, TenantAdmin, Payroll, Auditor, DeviceAdmin, ExecutiveViewer }.Select(static role => new PermissionGrant(role, Self))];
}
