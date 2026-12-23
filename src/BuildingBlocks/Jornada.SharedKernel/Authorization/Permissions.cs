namespace Jornada.SharedKernel.Authorization;

/// <summary>
/// The fine permissions (05 §8.5), one or more per group of 07 §2.3: reading and changing are separate permissions, so a column marked <c>R</c> (read
/// only) holds the reading one only. The endpoints require them (<c>x-permission</c>); <see cref="PermissionMatrix"/> says who holds each.
/// </summary>
public static class Permissions
{
    /// <summary>API-Punches (registrar) and API-Sync: record a punch, online or by batch, and upload its selfie.</summary>
    public static readonly PermissionCode PunchRecord = new("Punch.Record");

    /// <summary>API-Me: the own history of punches.</summary>
    public static readonly PermissionCode PunchViewOwn = new("Punch.ViewOwn");

    /// <summary>API-Punches: the receipt of an own punch.</summary>
    public static readonly PermissionCode PunchViewReceipt = new("Punch.ViewReceipt");

    /// <summary>API-Punches (consultar de otros).</summary>
    public static readonly PermissionCode PunchView = new("Punch.View");

    /// <summary>API-Punches (evidencia): the coordinates of a punch, web only (07 §3: <c>GET /punches/{punchId}/location</c>).</summary>
    public static readonly PermissionCode PunchViewLocation = new("Punch.ViewLocation");

    /// <summary>API-Punches (evidencia): the selfie of a punch, web only (07 §3: <c>GET /punches/{punchId}/selfie</c>).</summary>
    public static readonly PermissionCode PunchViewSelfie = new("Punch.ViewSelfie");

    /// <summary>API-Me: profile, context and own preferences.</summary>
    public static readonly PermissionCode MeView = new("Me.View");

    /// <summary>API-Me: change the own profile and preferences.</summary>
    public static readonly PermissionCode MeUpdate = new("Me.Update");

    /// <summary>API-Devices: the own devices.</summary>
    public static readonly PermissionCode DeviceManageOwn = new("Device.ManageOwn");

    /// <summary>API-PunchReviews: see the punches under review.</summary>
    public static readonly PermissionCode PunchReviewView = new("PunchReview.View");

    /// <summary>API-PunchReviews: resolve a review.</summary>
    public static readonly PermissionCode PunchReviewResolve = new("PunchReview.Resolve");

    /// <summary>API-PunchReviews: send a valid punch back to review with a reason (07 <c>POST /punches/{punchId}/reopen-review</c>: HR, ADM; RN-180: "RH").</summary>
    public static readonly PermissionCode PunchReviewReopen = new("PunchReview.Reopen");

    /// <summary>API-Corrections: see corrections.</summary>
    public static readonly PermissionCode CorrectionView = new("Correction.View");

    /// <summary>API-Corrections: the worker accepts, rejects or requests a correction of their own punches (07 §2.3 S: aceptar, rechazar, solicitar).</summary>
    public static readonly PermissionCode CorrectionRespondOwn = new("Correction.RespondOwn");

    /// <summary>
    /// API-Corrections: the route of <c>POST /corrections</c> and its simulation (07: EMP, MGR si política, HR, ADM; BLK-F1-019 part 19h-2), which the worker
    /// takes to request a correction of their own punches (RN-187 "Solicitar") and the employer to propose one. Only the route asks for it: whom the person
    /// reaches is what <see cref="CorrectionRespondOwn"/> (their own record) and <see cref="CorrectionPropose"/> (the others) give.
    /// </summary>
    public static readonly PermissionCode CorrectionCreate = new("Correction.Create");

    /// <summary>API-Corrections: propose a correction (the worker accepts it; no tacit acceptance, D14).</summary>
    public static readonly PermissionCode CorrectionPropose = new("Correction.Propose");

    /// <summary>API-Corrections: resolve a correction requested by a worker.</summary>
    public static readonly PermissionCode CorrectionResolve = new("Correction.Resolve");

    /// <summary>API-Timesheets: see weekly summaries.</summary>
    public static readonly PermissionCode TimesheetView = new("Timesheet.View");

    /// <summary>API-Timesheets: the worker confirms or objects to their weekly summary.</summary>
    public static readonly PermissionCode TimesheetRespondOwn = new("Timesheet.RespondOwn");

    /// <summary>API-Timesheets: handle the cases of objection.</summary>
    public static readonly PermissionCode TimesheetManage = new("Timesheet.Manage");

    /// <summary>API-Notices: see notices of lateness, early leave and absence.</summary>
    public static readonly PermissionCode NoticeView = new("Notice.View");

    /// <summary>API-Notices: the worker submits a notice.</summary>
    public static readonly PermissionCode NoticeSubmitOwn = new("Notice.SubmitOwn");

    /// <summary>API-Notices: acknowledge and classify a notice.</summary>
    public static readonly PermissionCode NoticeAcknowledge = new("Notice.Acknowledge");

    /// <summary>API-Requests, API-Vacations, API-Overtime: see requests.</summary>
    public static readonly PermissionCode RequestView = new("Request.View");

    /// <summary>API-Requests, API-Vacations, API-Overtime: the worker submits a request of their own.</summary>
    public static readonly PermissionCode RequestSubmitOwn = new("Request.SubmitOwn");

    /// <summary>API-Requests, API-Vacations, API-Overtime: handle the requests of others.</summary>
    public static readonly PermissionCode RequestManage = new("Request.Manage");

    /// <summary>API-Requests: cancel a request (<c>POST /requests/{requestId}/cancel</c>: the worker their own, HR those of their scope).</summary>
    public static readonly PermissionCode RequestCancel = new("Request.Cancel");

    /// <summary>API-Requests: revoke an approved permission (<c>POST /requests/{requestId}/revoke</c>: HR, RN-182).</summary>
    public static readonly PermissionCode RequestRevoke = new("Request.Revoke");

    /// <summary>API-Approvals: the inbox, decisions and delegations.</summary>
    public static readonly PermissionCode ApprovalDecide = new("Approval.Decide");

    /// <summary>API-Approvals: reassign a request of the scope (02 §5.3, A-4).</summary>
    public static readonly PermissionCode ApprovalReassign = new("Approval.Reassign");

    /// <summary>API-Team: my team today.</summary>
    public static readonly PermissionCode TeamView = new("Team.View");

    /// <summary>
    /// API-Team (exportación): the CSV of the list of "Mi equipo hoy" (04 REP-003, "CSV de la lista"; UX-050 "Exportar lista"; RF-REP-012): the roles of
    /// <c>GET /team/today</c> in 07 (MGR, HR, ADM) without the read of support.
    /// </summary>
    public static readonly PermissionCode TeamExport = new("Team.Export");

    /// <summary>API-Admin-Organization: employers, work sites, structure, teams and workers.</summary>
    public static readonly PermissionCode OrganizationView = new("Organization.View");

    /// <summary>API-Admin-Organization: change them, import and invite.</summary>
    public static readonly PermissionCode OrganizationManage = new("Organization.Manage");

    /// <summary>
    /// API-Admin-Organization: create, change and deactivate employers and their registrations with the IMSS (07: <c>/employers</c>, "ADM (HR R)"): the
    /// administrator only, while the generalist of human resources reads them with <see cref="OrganizationView"/>.
    /// </summary>
    public static readonly PermissionCode EmployerManage = new("Employer.Manage");

    /// <summary>
    /// API-Admin-Organization: create and deactivate the allowed ranges of a web punch, of the organization or of a work site (07: <c>/allowed-ip-ranges</c>,
    /// "ADM (reauth)"; BLK-F1-007): the administrator only, with a recent authentication. <c>SUPUESTO</c>: they are read with <see cref="OrganizationView"/>,
    /// like the work sites they belong to, because a range holds nothing personal and human resources need to know why a punch is under review.
    /// </summary>
    public static readonly PermissionCode AllowedIpRangeManage = new("AllowedIpRange.Manage");

    /// <summary>API-Kiosks: see kiosks.</summary>
    public static readonly PermissionCode KioskView = new("Kiosk.View");

    /// <summary>API-Kiosks: administer kiosks.</summary>
    public static readonly PermissionCode KioskManage = new("Kiosk.Manage");

    /// <summary>API-Kiosks: issue and revoke the credentials of kiosks.</summary>
    public static readonly PermissionCode KioskManageCredentials = new("Kiosk.ManageCredentials");

    /// <summary>API-Geofences: see geofences and their history.</summary>
    public static readonly PermissionCode GeofenceView = new("Geofence.View");

    /// <summary>API-Geofences: change geofences and simulate them (with reauthentication).</summary>
    public static readonly PermissionCode GeofenceManage = new("Geofence.Manage");

    /// <summary>API-Admin-Policies: policies, rules, routes, schedules, holidays, modes and types of absence.</summary>
    public static readonly PermissionCode PolicyView = new("Policy.View");

    /// <summary>API-Admin-Policies: change them.</summary>
    public static readonly PermissionCode PolicyManage = new("Policy.Manage");

    /// <summary>
    /// API-Admin-Policies: the configuration of verification of the tenant (07: <c>/verification-rules</c>, "ADM (reauth)"; BLK-F1-005): the administrator
    /// only, with a recent authentication, while human resources read it with <see cref="PolicyView"/>. The rules decide how every worker punches.
    /// </summary>
    public static readonly PermissionCode PolicyConfigure = new("Policy.Configure");

    /// <summary>
    /// API-Admin-Policies: the changes of shift of a worker by date (07 <c>GET /employees/{employeeId}/shift-overrides</c>, "MGR, HR"; RF-TUR-003, RN-040;
    /// BLK-F2-003 part 3f): see them, within the scope.
    /// </summary>
    public static readonly PermissionCode ShiftOverrideView = new("ShiftOverride.View");

    /// <summary>API-Admin-Policies: change the shift of a worker on a date, or designate a holiday to be worked (art. 75), within the scope.</summary>
    public static readonly PermissionCode ShiftOverrideManage = new("ShiftOverride.Manage");

    /// <summary>API-Admin-Policies: the legal parameters in force, read only (<c>/legal-parameters</c>, RF-PLT-008, RN-221; 07: HR, ADM, PAY, AUD).</summary>
    public static readonly PermissionCode LegalParameterView = new("LegalParameter.View");

    /// <summary>API-Admin-Policies (roles y permisos de datos sensibles): role assignments and sensitive data grants.</summary>
    public static readonly PermissionCode RoleManage = new("Role.Manage");

    /// <summary>API-Agreement, API-Privacy: the person accepts the agreement and the privacy notice.</summary>
    public static readonly PermissionCode AgreementAcceptOwn = new("Agreement.AcceptOwn");

    /// <summary>API-Admin-Policies (convenio y aviso): see agreements, notices and their progress.</summary>
    public static readonly PermissionCode AgreementView = new("Agreement.View");

    /// <summary>API-Admin-Policies (convenio y aviso): publish them.</summary>
    public static readonly PermissionCode AgreementManage = new("Agreement.Manage");

    /// <summary>
    /// API-Admin-Policies (convenio y aviso): register the acceptance of a worker on paper, by the collective labour contract or by the internal regulation
    /// (07: <c>POST /employees/{employeeId}/agreement-acceptances</c>, "HR"; RN-189).
    /// </summary>
    public static readonly PermissionCode AgreementRecordAcceptance = new("Agreement.RecordAcceptance");

    /// <summary>API-Admin-Policies (retención), API-Privacy-Admin (legal hold): see.</summary>
    public static readonly PermissionCode RetentionView = new("Retention.View");

    /// <summary>API-Admin-Policies (retención), API-Privacy-Admin (legal hold): change.</summary>
    public static readonly PermissionCode RetentionManage = new("Retention.Manage");

    /// <summary>
    /// API-Privacy-Admin (legal hold): place a legal hold (07: <c>POST /legal-holds</c>; 06 ENT-LegalHold: "Solo TenantAdmin o RH con permiso
    /// LegalHold.Manage"; D28). Releasing one stays with <see cref="RetentionManage"/> ("ADM — reauth", 07).
    /// </summary>
    public static readonly PermissionCode LegalHoldManage = new("LegalHold.Manage");

    /// <summary>API-Admin-Policies (bitácora <c>/audit-entries</c>).</summary>
    public static readonly PermissionCode AuditView = new("Audit.View");

    /// <summary>API-Privacy-Admin (ARCO): the person creates and follows their own requests.</summary>
    public static readonly PermissionCode ArcoSubmitOwn = new("Arco.SubmitOwn");

    /// <summary>API-Privacy-Admin (ARCO): see the requests.</summary>
    public static readonly PermissionCode ArcoView = new("Arco.View");

    /// <summary>API-Privacy-Admin (ARCO): resolve them.</summary>
    public static readonly PermissionCode ArcoResolve = new("Arco.Resolve");

    /// <summary>API-PayPeriods: see pay periods.</summary>
    public static readonly PermissionCode PayPeriodView = new("PayPeriod.View");

    /// <summary>API-PayPeriods: close a period (a person closes it, never a job).</summary>
    public static readonly PermissionCode PayPeriodClose = new("PayPeriod.Close");

    /// <summary>API-Reports, API-Metrics.</summary>
    public static readonly PermissionCode ReportView = new("Report.View");

    /// <summary>
    /// API-Exports (reportes): the CSV of a report on screen (07: <c>POST /exports/reports</c>, "MGR, HR, ADM, PAY, AUD"; RF-REP-012), without the worker's
    /// own records nor the aggregates of the executive viewer (D40).
    /// </summary>
    public static readonly PermissionCode ReportExport = new("Report.Export");

    /// <summary>API-Exports (autoridad), with a reason; the worker gets their own certificate.</summary>
    public static readonly PermissionCode ExportAuthority = new("Export.Authority");

    /// <summary>API-Exports (nómina).</summary>
    public static readonly PermissionCode ExportPayroll = new("Export.Payroll");

    /// <summary>API-Integrity: the chain, anchors and verifications.</summary>
    public static readonly PermissionCode IntegrityView = new("Integrity.View");

    /// <summary>API-Notifications: the own notifications and preferences.</summary>
    public static readonly PermissionCode NotificationManageOwn = new("Notification.ManageOwn");

    /// <summary>API-SupportAccess: the tenant approves or revokes an assisted access.</summary>
    public static readonly PermissionCode SupportAccessApprove = new("SupportAccess.Approve");

    /// <summary>API-SupportAccess: the support asks for an assisted access.</summary>
    public static readonly PermissionCode SupportAccessRequest = new("SupportAccess.Request");

    /// <summary>API-Platform: see tenants, plans and the global catalogue.</summary>
    public static readonly PermissionCode PlatformView = new("Platform.View");

    /// <summary>API-Platform: change them.</summary>
    public static readonly PermissionCode PlatformManage = new("Platform.Manage");
}
