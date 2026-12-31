import { ApiProblem } from '@jornada/api-client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { i18n } from 'i18next';
import { I18nextProvider } from 'react-i18next';
import { Navigate, RouterProvider, type RouteObject, type createBrowserRouter } from 'react-router';
import { lazy, Suspense, type ReactNode } from 'react';
import { AgreementEditorPage } from '../pages/agreements/AgreementEditorPage';
import { AgreementProgressPage } from '../pages/agreements/AgreementProgressPage';
import { AgreementsPage } from '../pages/agreements/AgreementsPage';
import { AgreementVersionPage } from '../pages/agreements/AgreementVersionPage';
import { ApprovalsPage } from '../pages/approvals/ApprovalsPage';
import { ApprovalStepPage } from '../pages/approvals/ApprovalStepPage';
import { DpaPage } from '../pages/agreements/DpaPage';
import { NewAgreementPage } from '../pages/agreements/NewAgreementPage';
import { NewPrivacyNoticePage } from '../pages/agreements/NewPrivacyNoticePage';
import { PrivacyNoticeEditorPage } from '../pages/agreements/PrivacyNoticeEditorPage';
import { PrivacyNoticesPage } from '../pages/agreements/PrivacyNoticesPage';
import { PrivacyNoticeVersionPage } from '../pages/agreements/PrivacyNoticeVersionPage';
import { AssistantPage } from '../pages/assistant/AssistantPage';
import { AuditExportsPage } from '../pages/audit/AuditExportsPage';
import { AuditActionsPage } from '../pages/audit/AuditLogPage';
import { AuthorityExportPage } from '../pages/authority/AuthorityExportPage';
import { CorrectionPage } from '../pages/corrections/CorrectionPage';
import { CorrectionsPage } from '../pages/corrections/CorrectionsPage';
import {
  NEW_CORRECTION_PERMISSIONS,
  PROPOSAL_PERMISSIONS,
  VIEW_PERMISSION as CORRECTION_VIEW_PERMISSION,
} from '../pages/corrections/corrections';
import { MyCorrectionPage } from '../pages/corrections/MyCorrectionPage';
import { NewCorrectionPage } from '../pages/corrections/NewCorrectionPage';
import { ProposalPage } from '../pages/corrections/ProposalPage';
import { DownloadsPage } from '../pages/downloads/DownloadsPage';
import { ExportDetailPage } from '../pages/downloads/ExportDetailPage';
import { EmployerFormPage } from '../pages/employers/EmployerFormPage';
import { EmployerRegistrationsPage } from '../pages/employers/EmployerRegistrationsPage';
import { EmployersPage } from '../pages/employers/EmployersPage';
import { NewEmployerRegistrationPage } from '../pages/employers/NewEmployerRegistrationPage';
import { MyDayPage } from '../pages/my/MyDayPage';
import { MyDocumentsPage } from '../pages/my/MyDocumentsPage';
import { MyFullPrivacyNoticePage } from '../pages/my/MyFullPrivacyNoticePage';
import { MyTimesheetPage } from '../pages/my/MyTimesheetPage';
import { TimesheetProgressPage } from '../pages/timesheets/TimesheetProgressPage';
import { TIMESHEET_PROGRESS_PATH } from '../pages/timesheets/progress';
import { ObjectionCasePage } from '../pages/timesheets/ObjectionCasePage';
import { ObjectionCasesPage } from '../pages/timesheets/ObjectionCasesPage';
import { OBJECTION_CASES_PATH, OBJECTION_CASES_PERMISSION } from '../pages/timesheets/cases';
import { MyTimesheetsPage } from '../pages/my/MyTimesheetsPage';
import { TIMESHEET_VIEW_PERMISSION } from '../pages/my/timesheets';
import { NotificationsPage } from '../pages/notifications/NotificationsPage';
import { NOTIFICATION_PERMISSION } from '../pages/notifications/notifications';
import {
  NotFoundPage,
  HomePage,
  RequireOwnPermission,
  RequirePermission,
  RequireTenantWebPerson,
  SectionPage,
} from '../pages/pages';
import { NewAllowedIpRangePage } from '../pages/network/NewAllowedIpRangePage';
import { OfficeNetworkPage } from '../pages/network/OfficeNetworkPage';
import { LegalHoldsPage } from '../pages/privacy/LegalHoldsPage';
import { LEGAL_HOLDS, PLACE_PERMISSION, VIEW_PERMISSION } from '../pages/privacy/legalHolds';
import { NewLegalHoldPage } from '../pages/privacy/NewLegalHoldPage';
import { ReferencePage } from '../pages/reference/ReferencePage';
import { ReportsPage } from '../pages/reports/ReportsPage';
import { AddPolicyGroupMemberPage } from '../pages/policies/AddPolicyGroupMemberPage';
import { EffectivePolicyPage } from '../pages/policies/EffectivePolicyPage';
import { EndPolicyGroupMemberPage } from '../pages/policies/EndPolicyGroupMemberPage';
import { PolicyGroupFormPage } from '../pages/policies/PolicyGroupFormPage';
import { PolicyGroupMembersPage } from '../pages/policies/PolicyGroupMembersPage';
import { PolicyGroupsPage } from '../pages/policies/PolicyGroupsPage';
import { VerificationRuleFormPage } from '../pages/policies/VerificationRuleFormPage';
import { VerificationRulesPage } from '../pages/policies/VerificationRulesPage';
import { NewRegulatoryVersionPage } from '../pages/regulatory/NewRegulatoryVersionPage';
import { RegulatoryCatalogPage } from '../pages/regulatory/RegulatoryCatalogPage';
import { PunchReviewsPage } from '../pages/reviews/PunchReviewsPage';
import { AssignmentsPage } from '../pages/schedules/AssignmentsPage';
import { EndAssignmentPage } from '../pages/schedules/EndAssignmentPage';
import { NewAssignmentPage } from '../pages/schedules/NewAssignmentPage';
import { NewSchedulePage } from '../pages/schedules/NewSchedulePage';
import { NewShiftOverridePage } from '../pages/schedules/NewShiftOverridePage';
import { NewVersionPage } from '../pages/schedules/NewVersionPage';
import { RotationFormPage } from '../pages/schedules/RotationFormPage';
import { RotationPage } from '../pages/schedules/RotationPage';
import { RotationsPage } from '../pages/schedules/RotationsPage';
import { SchedulesPage } from '../pages/schedules/SchedulesPage';
import { ShiftOverridesPage } from '../pages/schedules/ShiftOverridesPage';
import { SettingsPage } from '../pages/settings/SettingsPage';
import { InvitationSheetsPage } from '../pages/people/InvitationSheetsPage';
import { ImportPage } from '../pages/people/ImportPage';
import { InvitationsPage } from '../pages/people/InvitationsPage';
import { NewPersonPage } from '../pages/people/NewPersonPage';
import { PeoplePage } from '../pages/people/PeoplePage';
import { UserRolesPage } from '../pages/roles/UserRolesPage';
import { UsersPage } from '../pages/roles/UsersPage';
import { AssignmentChangePage } from '../pages/people/AssignmentChangePage';
import { PersonPage } from '../pages/people/PersonPage';
import { RehirePage, TransferPage } from '../pages/people/EmploymentMovePage';
import { TerminationPage } from '../pages/people/TerminationPage';
import { DepartmentFormPage } from '../pages/structure/DepartmentFormPage';
import { DepartmentsPage } from '../pages/structure/DepartmentsPage';
import { AddTeamMemberPage } from '../pages/structure/AddTeamMemberPage';
import { ApprovalRoutesPage } from '../pages/structure/ApprovalRoutesPage';
import { RouteEditorPage } from '../pages/structure/RouteEditorPage';
import { RouteVersionPage } from '../pages/structure/RouteVersionPage';
import { ROUTE_PERMISSION, useRoutesAccess } from '../pages/structure/route';
import { DelegationsPage } from '../pages/structure/DelegationsPage';
import { NewDelegationPage } from '../pages/structure/NewDelegationPage';
import { EndTeamMemberPage } from '../pages/structure/EndTeamMemberPage';
import { ManagersPage } from '../pages/structure/ManagersPage';
import { TeamFormPage } from '../pages/structure/TeamFormPage';
import { TeamMembersPage } from '../pages/structure/TeamMembersPage';
import { TeamsPage } from '../pages/structure/TeamsPage';
import { WorkSiteFormPage } from '../pages/sites/WorkSiteFormPage';
import { WorkSitesPage } from '../pages/sites/WorkSitesPage';
import { TeamTodayPage } from '../pages/team/TeamTodayPage';
import {
  EmployeeWorkdayPage,
  EmployeeWorkdaysPage,
  WorkdayLinkRedirect,
} from '../pages/workdays/EmployeeWorkdayPages';
import { MyHistoryPage } from '../pages/workdays/MyHistoryPage';
import { MyWorkdayPage } from '../pages/workdays/MyWorkdayPages';
import {
  NEUTRAL_DAY_ROUTE,
  OWN_WORKDAYS_PERMISSION,
  WORKDAYS_PERMISSION,
} from '../pages/workdays/workdays';
import { VERIFY_PATH } from '../pages/verify/verification';
import { VerifyPage } from '../pages/verify/VerifyPage';
import { LoadingRows } from '../pages/schedules/SchedulesPage';
import { APPROVALS_PATH, TEAM_TODAY_PATH, menu } from './menu';
import { Shell } from './Shell';

/** The pages of the zones of a work site carry the map (MapLibre GL JS, ADR-022): a chunk of their own, read only when one of them opens. */
const WorkSiteZonesPage = lazy(() =>
  import('../pages/zones/WorkSiteZonesPage').then((module) => ({
    default: module.WorkSiteZonesPage,
  })),
);
const ZoneFormPage = lazy(() =>
  import('../pages/zones/ZoneFormPage').then((module) => ({ default: module.ZoneFormPage })),
);
const ZoneHistoryPage = lazy(() =>
  import('../pages/zones/ZoneHistoryPage').then((module) => ({
    default: module.ZoneHistoryPage,
  })),
);

/** A page of the zones once its chunk arrives, behind both permissions it reads with: the zones (`Geofence.*`) and their work site. */
function ZonesRoute({ permission, children }: { permission: string; children: ReactNode }) {
  return (
    <RequirePermission permission={permission}>
      <RequirePermission permission="Organization.View">
        <Suspense fallback={<LoadingRows />}>{children}</Suspense>
      </RequirePermission>
    </RequirePermission>
  );
}

/** A page for whoever holds every one of `permissions` over others (each `RequirePermission` says "Sin acceso" for the first one missing). */
function RequireAll({
  permissions,
  children,
}: {
  permissions: readonly string[];
  children: ReactNode;
}) {
  return permissions.reduceRight<ReactNode>(
    (inner, permission) => <RequirePermission permission={permission}>{inner}</RequirePermission>,
    children,
  );
}

/**
 * "Rutas" for whoever lists the routes (Policy.Configure) or simulates (both permissions of the simulator, part 4k-3, `PA-F2-004-68` (b)); anyone else
 * gets "Sin acceso", as `RequirePermission` of Policy.Configure says it.
 */
function RequireRoutes({ children }: { children: ReactNode }) {
  const { simulates } = useRoutesAccess();
  return simulates ? (
    children
  ) : (
    <RequirePermission permission={ROUTE_PERMISSION}>{children}</RequirePermission>
  );
}

/** The reference page of the patterns (apps/web/REFERENCE.md): in development and in the builds of CI, never in production. */
export const referenceEnabled =
  import.meta.env.DEV || import.meta.env.VITE_REFERENCE_PAGE === 'true';

/** The sections of the menu whose screens exist; the others show that they arrive with later blocks. */
const sectionPages: Partial<Record<string, ReactNode>> = {
  // UX-050 "Mi equipo hoy" (BLK-F1-032 part 32g-2): the start page of a manager, and a section for whoever reads the team over others.
  [TEAM_TODAY_PATH]: <TeamTodayPage />,
  // UX-051 (BLK-F2-004 part 4f-1): the approvals inbox, each card decided from the list.
  [APPROVALS_PATH]: <ApprovalsPage />,
  '/mi': <MyDayPage />,
  // UX-020 (BLK-F1-022 part 22b, BLK-F1-027 part 27g-1): the calculated workdays of the worker by week or by month with the summary of the period and
  // the calendar of the month, each day leading to its detail (UX-021).
  '/mi/historial': <MyHistoryPage />,
  // UX-024 (BLK-F1-028 part 28g-1): the versions of the weekly summary of the worker, each leading to its page below.
  '/mi/semana': <MyTimesheetsPage />,
  '/mi/documentos': <MyDocumentsPage />,
  '/personas': <PeoplePage />,
  // UX-071 "Revisión de marcajes" (BLK-F1-026 part 26a): the section "Asistencia" opens on the review inbox, its list with its filters.
  '/asistencia': <PunchReviewsPage />,
  // UX-072 "Correcciones y disputas" (BLK-F1-022 part 22c): the corrections by tab, each opening its page below.
  '/asistencia/correcciones': <CorrectionsPage />,
  // The conformity view for HR and managers (no UX id yet, PA-028-60) (BLK-F1-028 part 28g-2a): the conformity of the weekly summaries of a week in the scope of the person.
  [TIMESHEET_PROGRESS_PATH]: <TimesheetProgressPage />,
  // The inbox of the cases of objection for HR (BLK-F1-028 part 28g-2b-2): by tab, each case opening its page below.
  [OBJECTION_CASES_PATH]: <ObjectionCasesPage />,
  // UX-075 (BLK-F1-029 part 29j-1): the section "Autoridad" opens on the export for the authority.
  '/autoridad': <AuthorityExportPage />,
  // UX-076 (BLK-F1-029 part 29k): the audit log, its tab "Acciones"; the tab "Exportaciones" is the route below.
  '/autoridad/bitacora': <AuditActionsPage />,
  // UX-111 "básicos" (BLK-F1-032 part 32g-3): attendance and its matrix, worked vs. scheduled and record quality, with the filters in the address.
  '/reportes': <ReportsPage />,
  // UX-113 (BLK-F1-029 part 29j-2): the downloads center, where every person of the web follows the exports they asked for.
  '/reportes/descargas': <DownloadsPage />,
  '/plataforma/catalogo-normativo': <RegulatoryCatalogPage />,
  '/configuracion': <SettingsPage />,
};

/** The routes of the web: the shell with its session, the start page, one route per section of the menu, and the 404 of the app. */
export const routes: RouteObject[] = [
  {
    element: <Shell />,
    children: [
      { index: true, element: <HomePage /> },
      ...menu
        .filter((item) => item.path !== '/')
        .map((item) => ({
          path: item.path.slice(1),
          element:
            item.ownPermission !== undefined ? (
              <RequireOwnPermission permission={item.ownPermission}>
                {sectionPages[item.path] ?? <SectionPage label={item.label} />}
              </RequireOwnPermission>
            ) : item.member === true ? (
              <RequireTenantWebPerson>
                {sectionPages[item.path] ?? <SectionPage label={item.label} />}
              </RequireTenantWebPerson>
            ) : (
              <RequirePermission permission={item.permission}>
                {sectionPages[item.path] ?? <SectionPage label={item.label} />}
              </RequirePermission>
            ),
        })),
      // The tab "Exportaciones" of the audit log (UX-076, BLK-F1-029 part 29k): with the permission of the log, as its tab "Acciones"; the API shows each
      // person the exports they see (07 GET /exports, "Solicitante, ADM").
      {
        path: 'autoridad/bitacora/exportaciones',
        element: (
          <RequirePermission permission="Audit.View">
            <AuditExportsPage />
          </RequirePermission>
        ),
      },
      // "Nueva corrección" of UX-072 (BLK-F1-022 part 22d): the worker and the day, for whoever searches the workers (07 GET /employees) and proposes;
      // a static path, which the router ranks above the id of a correction.
      {
        path: 'asistencia/correcciones/nueva',
        element: (
          <RequireAll permissions={NEW_CORRECTION_PERMISSIONS}>
            <NewCorrectionPage />
          </RequireAll>
        ),
      },
      // UX-052, a step of the approvals inbox (BLK-F2-004 part 4f-3a-1; 07 GET /approvals/{stepId}): with the permission of the inbox; its id only in the
      // address, and the API answers 404 out of the scope of the person.
      {
        path: `${APPROVALS_PATH.slice(1)}/:stepId`,
        element: (
          <RequirePermission permission="Approval.Decide">
            <ApprovalStepPage />
          </RequirePermission>
        ),
      },
      // A case of objection (BLK-F1-028 part 28g-2b-2; 07 GET /timesheet-objection-cases/{caseId}): its id only in the address; the API answers 404 out
      // of the scope of the person.
      {
        path: 'asistencia/casos-objecion/:caseId',
        element: (
          <RequirePermission permission={OBJECTION_CASES_PERMISSION}>
            <ObjectionCasePage />
          </RequirePermission>
        ),
      },
      // A correction of UX-072 (BLK-F1-022 part 22c; 07 GET /corrections/{correctionId}): its id only in the address; the API answers 404 out of the
      // scope of the person, and decides each action.
      {
        path: 'asistencia/correcciones/:correctionId',
        element: (
          <RequirePermission permission="Correction.View">
            <CorrectionPage />
          </RequirePermission>
        ),
      },
      // An export of the downloads center (UX-113; 07: GET /exports/{exportId}, "Solicitante, ADM"): its id only in the address; the API answers 404 to
      // whoever does not see it.
      {
        path: 'reportes/descargas/:exportId',
        element: (
          <RequireTenantWebPerson>
            <ExportDetailPage />
          </RequireTenantWebPerson>
        ),
      },
      // The full privacy notice of the employer of the worker ("Leer aviso de privacidad completo", 09 UX-002; BLK-F1-020 part 20j-1), from the notice
      // before a punch and from their documents: the permission the API reads it with, over themselves (07 §2.3, API-Privacy). A fixed path, no id.
      {
        path: 'mi/documentos/aviso-de-privacidad',
        element: (
          <RequireOwnPermission permission="Agreement.AcceptOwn">
            <MyFullPrivacyNoticePage />
          </RequireOwnPermission>
        ),
      },
      // UX-040, the inbox the bell opens (09 §3.2 `/mi/notificaciones`; BLK-F1-021 part 21d): of every person of a tenant over themselves, with the
      // permission the API reads it with (07 API-Notifications, Notification.ManageOwn); the platform holds none and the API refuses it anyway.
      {
        path: 'mi/notificaciones',
        element: (
          <RequireOwnPermission permission={NOTIFICATION_PERMISSION}>
            <NotificationsPage />
          </RequireOwnPermission>
        ),
      },
      // UX-023, a change proposed to the worker (09 §3.2; BLK-F1-022 part 22d), where N-07, N-08 and N-10 lead: with the permission the API reads it
      // with over themselves (07 GET /corrections/{correctionId}, Correction.View, column S); the answers ask the API for Correction.RespondOwn.
      {
        path: 'mi/correcciones/:correctionId',
        element: (
          <RequireOwnPermission permission={CORRECTION_VIEW_PERMISSION}>
            <MyCorrectionPage />
          </RequireOwnPermission>
        ),
      },
      // UX-024, a version of the weekly summary of the worker (09 §3.2 `/mi/semana/{id}`; BLK-F1-028 part 28g-1), where N-24 will lead: with the
      // permission the API reads it with over themselves (07 GET /me/timesheets/{id}, Timesheet.View, column S); the answers ask for Timesheet.RespondOwn.
      {
        path: 'mi/semana/:timesheetId',
        element: (
          <RequireOwnPermission permission={TIMESHEET_VIEW_PERMISSION}>
            <MyTimesheetPage />
          </RequireOwnPermission>
        ),
      },
      // UX-021, a day of the worker (BLK-F1-022 part 22b): with the permission the API reads it with (07 GET /me/workdays/{workdayDate}, Punch.ViewOwn).
      {
        path: 'mi/historial/:workdayDate',
        element: (
          <RequireOwnPermission permission={OWN_WORKDAYS_PERMISSION}>
            <MyWorkdayPage />
          </RequireOwnPermission>
        ),
      },
      // UX-055, the workdays of a worker by week and each day (BLK-F1-022 part 22b): with the permission the API reads them with over others (07 GET
      // /employees/{employeeId}/workdays and …/{workdayDate}, Punch.View); the API keeps to the scope and answers 404 out of it. SUPUESTO: 09 §3 gives
      // UX-055 no route, so it hangs from the person ("Personas → Ficha → Jornada", 09 §3.5).
      {
        path: 'personas/:employeeId/jornada',
        element: (
          <RequirePermission permission={WORKDAYS_PERMISSION}>
            <EmployeeWorkdaysPage />
          </RequirePermission>
        ),
      },
      {
        path: 'personas/:employeeId/jornada/:workdayDate',
        element: (
          <RequirePermission permission={WORKDAYS_PERMISSION}>
            <EmployeeWorkdayPage />
          </RequirePermission>
        ),
      },
      // "Proponer corrección" on a day of UX-055 and "Nueva propuesta" of UX-072 (BLK-F1-022 part 22d; 07 POST /corrections): the read of the day and
      // the permissions of the proposal over others; the API keeps to the scope and to the policy that lets a manager propose.
      {
        path: 'personas/:employeeId/jornada/:workdayDate/proponer',
        element: (
          <RequireAll permissions={PROPOSAL_PERMISSIONS}>
            <ProposalPage />
          </RequireAll>
        ),
      },
      // The neutral link of N-14 escalated (`PA-021-27`, the path of the resource of 07 that the notification carries): to the day of UX-055, which
      // checks the permission.
      { path: NEUTRAL_DAY_ROUTE, element: <WorkdayLinkRedirect /> },
      // A new worker (UX-077): registering asks for the permission of the list of workers (07: POST /employees, "HR, ADM").
      {
        path: 'personas/nuevo',
        element: (
          <RequirePermission permission="Organization.Manage">
            <NewPersonPage />
          </RequirePermission>
        ),
      },
      // Who has not activated their account, to print their invitations again (BLK-F1-009 part 9i-1; 07: GET /invitations, "HR, ADM").
      {
        path: 'personas/invitaciones',
        element: (
          <RequirePermission permission="Organization.Manage">
            <InvitationsPage />
          </RequirePermission>
        ),
      },
      // The printed invitations of the workers chosen in the list (BLK-F1-009 part 9c; 07: POST /invitations/print, "HR, ADM").
      {
        path: 'personas/invitaciones/imprimir',
        element: (
          <RequirePermission permission="Organization.Manage">
            <InvitationSheetsPage />
          </RequirePermission>
        ),
      },
      // The import of workers from a CSV (UX-079; BLK-F1-009 part 9h-1; 07: POST /imports, "HR, ADM").
      {
        path: 'personas/importar',
        element: (
          <RequirePermission permission="Organization.Manage">
            <ImportPage />
          </RequirePermission>
        ),
      },
      // The record of a worker (UX-078): reading it asks for the same permission (07: GET /employees/{employeeId}, "HR, ADM").
      {
        path: 'personas/:employeeId',
        element: (
          <RequirePermission permission="Organization.Manage">
            <PersonPage tab="data" />
          </RequirePermission>
        ),
      },
      {
        path: 'personas/:employeeId/laboral',
        element: (
          <RequirePermission permission="Organization.Manage">
            <PersonPage tab="work" />
          </RequirePermission>
        ),
      },
      // The change of the adscription of a worker from a day (07: POST /employees/{employeeId}/assignments, "HR, ADM").
      {
        path: 'personas/:employeeId/laboral/adscripcion',
        element: (
          <RequirePermission permission="Organization.Manage">
            <AssignmentChangePage />
          </RequirePermission>
        ),
      },
      // The movements of a worker (UX-078): the termination with its last day worked and its reason, the transfer to another employer and the rehire
      // (07: POST /employees/{employeeId}/terminate, …/transfer and …/rehire, "HR, ADM").
      {
        path: 'personas/:employeeId/movimientos',
        element: (
          <RequirePermission permission="Organization.Manage">
            <PersonPage tab="moves" />
          </RequirePermission>
        ),
      },
      {
        path: 'personas/:employeeId/movimientos/baja',
        element: (
          <RequirePermission permission="Organization.Manage">
            <TerminationPage />
          </RequirePermission>
        ),
      },
      {
        path: 'personas/:employeeId/movimientos/transferencia',
        element: (
          <RequirePermission permission="Organization.Manage">
            <TransferPage />
          </RequirePermission>
        ),
      },
      {
        path: 'personas/:employeeId/movimientos/reingreso',
        element: (
          <RequirePermission permission="Organization.Manage">
            <RehirePage />
          </RequirePermission>
        ),
      },
      // The screens of the settings (`settings.ts`), each with the permission that reads it: the page of the settings offers them to whoever configures
      // them, and a link still opens them to whoever reads them.
      {
        path: 'configuracion/asistente',
        element: (
          <RequirePermission permission="Employer.Manage">
            <AssistantPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/razones-sociales',
        element: (
          <RequirePermission permission="Organization.View">
            <EmployersPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/razones-sociales/nueva',
        element: (
          <RequirePermission permission="Employer.Manage">
            <EmployerFormPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/razones-sociales/:employerId/editar',
        element: (
          <RequirePermission permission="Employer.Manage">
            <EmployerFormPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/razones-sociales/:employerId/registros-patronales',
        element: (
          <RequirePermission permission="Organization.View">
            <EmployerRegistrationsPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/razones-sociales/:employerId/registros-patronales/nuevo',
        element: (
          <RequirePermission permission="Employer.Manage">
            <NewEmployerRegistrationPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/centros',
        element: (
          <RequirePermission permission="Organization.View">
            <WorkSitesPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/centros/nuevo',
        element: (
          <RequirePermission permission="Organization.Manage">
            <WorkSiteFormPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/centros/:workSiteId/editar',
        element: (
          <RequirePermission permission="Organization.Manage">
            <WorkSiteFormPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/centros/:workSiteId/zonas',
        element: (
          <ZonesRoute permission="Geofence.View">
            <WorkSiteZonesPage />
          </ZonesRoute>
        ),
      },
      {
        path: 'configuracion/centros/:workSiteId/zonas/nueva',
        element: (
          <ZonesRoute permission="Geofence.Manage">
            <ZoneFormPage />
          </ZonesRoute>
        ),
      },
      {
        path: 'configuracion/centros/:workSiteId/zonas/:geofenceId/cambiar',
        element: (
          <ZonesRoute permission="Geofence.Manage">
            <ZoneFormPage />
          </ZonesRoute>
        ),
      },
      {
        path: 'configuracion/centros/:workSiteId/zonas/:geofenceId/historial',
        element: (
          <ZonesRoute permission="Geofence.View">
            <ZoneHistoryPage />
          </ZonesRoute>
        ),
      },
      {
        path: 'configuracion/red',
        element: (
          <RequirePermission permission="AllowedIpRange.Manage">
            <OfficeNetworkPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/estructura',
        element: (
          <RequirePermission permission="Organization.View">
            <DepartmentsPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/estructura/areas/nueva',
        element: (
          <RequirePermission permission="Organization.Manage">
            <DepartmentFormPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/estructura/areas/:departmentId/editar',
        element: (
          <RequirePermission permission="Organization.Manage">
            <DepartmentFormPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/estructura/equipos',
        element: (
          <RequirePermission permission="Organization.View">
            <TeamsPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/estructura/equipos/nuevo',
        element: (
          <RequirePermission permission="Organization.Manage">
            <TeamFormPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/estructura/equipos/:teamId/editar',
        element: (
          <RequirePermission permission="Organization.Manage">
            <TeamFormPage />
          </RequirePermission>
        ),
      },
      // The direct managers of a worker: reading them asks for Organization.Manage (07: GET /employees/{id}/manager).
      {
        path: 'configuracion/estructura/jefes',
        element: (
          <RequirePermission permission="Organization.Manage">
            <ManagersPage />
          </RequirePermission>
        ),
      },
      // The delegations of approvals (BLK-F2-004 part 4g-1): reading and ending them ask for Approval.Decide (07 API-Approvals).
      {
        path: 'configuracion/estructura/delegaciones',
        element: (
          <RequirePermission permission="Approval.Decide">
            <DelegationsPage />
          </RequirePermission>
        ),
      },
      // A new delegation (part 4g-2): the API asks for Approval.Decide, and finding the people asks for Organization.Manage (07: GET /employees, "HR,
      // ADM"), so the form is for HR and the administrator (PA-F2-004-32).
      {
        path: 'configuracion/estructura/delegaciones/nueva',
        element: (
          <RequireAll permissions={['Approval.Decide', 'Organization.Manage']}>
            <NewDelegationPage />
          </RequireAll>
        ),
      },
      // The routes of approval (BLK-F2-004 parts 4k-1 and 4k-3): the list asks for Policy.Configure (07: GET /approval-routes, "ADM") and the simulator
      // for Approval.Reassign and Organization.Manage; the page is for whoever has either, mounts only its part, and the API decides anyway.
      {
        path: 'configuracion/estructura/rutas',
        element: (
          <RequireRoutes>
            <ApprovalRoutesPage />
          </RequireRoutes>
        ),
      },
      // A new route (part 4k-2): the API asks for Policy.Configure (07: POST /approval-routes, "ADM"); the search of a specific user asks for its own.
      {
        path: 'configuracion/estructura/rutas/nueva',
        element: (
          <RequirePermission permission="Policy.Configure">
            <RouteEditorPage />
          </RequirePermission>
        ),
      },
      // The next version of a route (part 4k-2b): the API asks for Policy.Configure and If-Match (07: PUT /approval-routes/{routeId}, "ADM").
      {
        path: 'configuracion/estructura/rutas/:routeId/version',
        element: (
          <RequirePermission permission="Policy.Configure">
            <RouteVersionPage />
          </RequirePermission>
        ),
      },
      // The members of a team are workers: reading them asks for Organization.Manage (07: GET /teams/{id}/members).
      {
        path: 'configuracion/estructura/equipos/:teamId/miembros',
        element: (
          <RequirePermission permission="Organization.Manage">
            <TeamMembersPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/estructura/equipos/:teamId/miembros/nuevo',
        element: (
          <RequirePermission permission="Organization.Manage">
            <AddTeamMemberPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/estructura/equipos/:teamId/miembros/:employeeId/terminar',
        element: (
          <RequirePermission permission="Organization.Manage">
            <EndTeamMemberPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/horarios',
        element: (
          <RequirePermission permission="Policy.View">
            <SchedulesPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/politicas',
        element: (
          <RequirePermission permission="Policy.View">
            <VerificationRulesPage />
          </RequirePermission>
        ),
      },
      // UX-097, the agreement of each employer and the data processing agreement (BLK-F1-020 part 20i-1): every route asks for Agreement.Manage
      // (07: /agreements and /dpa, "ADM"). The list and the new agreement also read the employers (Organization.View, which the administrator holds).
      {
        path: 'configuracion/convenio',
        element: (
          <RequirePermission permission="Agreement.Manage">
            <RequirePermission permission="Organization.View">
              <AgreementsPage />
            </RequirePermission>
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/convenio/nuevo',
        element: (
          <RequirePermission permission="Agreement.Manage">
            <RequirePermission permission="Organization.View">
              <NewAgreementPage />
            </RequirePermission>
          </RequirePermission>
        ),
      },
      // The privacy notice of each employer (BLK-F1-020 part 20i-3), a tab of the same entry: every route asks for Agreement.Manage (07:
      // /privacy-notices, "ADM"; `PrivacyNoticeEndpoints`), and the list and the new notice also read the employers (Organization.View). Only opaque
      // ids go in the path, never the contact of the data.
      {
        path: 'configuracion/convenio/aviso-de-privacidad',
        element: (
          <RequirePermission permission="Agreement.Manage">
            <RequirePermission permission="Organization.View">
              <PrivacyNoticesPage />
            </RequirePermission>
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/convenio/aviso-de-privacidad/nuevo',
        element: (
          <RequirePermission permission="Agreement.Manage">
            <RequirePermission permission="Organization.View">
              <NewPrivacyNoticePage />
            </RequirePermission>
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/convenio/aviso-de-privacidad/:privacyNoticeId',
        element: (
          <RequirePermission permission="Agreement.Manage">
            <PrivacyNoticeEditorPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/convenio/aviso-de-privacidad/:privacyNoticeId/versiones/:versionId',
        element: (
          <RequirePermission permission="Agreement.Manage">
            <PrivacyNoticeVersionPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/convenio/contrato-de-encargo',
        element: (
          <RequirePermission permission="Agreement.Manage">
            <DpaPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/convenio/:agreementId',
        element: (
          <RequirePermission permission="Agreement.Manage">
            <AgreementEditorPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/convenio/:agreementId/versiones/:versionId',
        element: (
          <RequirePermission permission="Agreement.Manage">
            <AgreementVersionPage />
          </RequirePermission>
        ),
      },
      // The progress of the acceptance and the acceptance on paper, CCT or regulation (BLK-F1-020 part 20i-2): the progress asks for Agreement.View
      // (07: GET /agreements/{id}/acceptance-progress, "HR, ADM, AUD"), and the registration in it for Agreement.RecordAcceptance, which the page
      // checks. It reads the employer with Organization.View, which all of them hold.
      {
        path: 'configuracion/convenio/:agreementId/avance',
        element: (
          <RequirePermission permission="Agreement.View">
            <AgreementProgressPage />
          </RequirePermission>
        ),
      },
      // UX-098, the people and their roles: reading them asks for Role.Manage (07: GET /users and GET /role-assignments, ADM).
      {
        path: 'configuracion/roles',
        element: (
          <RequirePermission permission="Role.Manage">
            <UsersPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/roles/:userId',
        element: (
          <RequirePermission permission="Role.Manage">
            <UserRolesPage />
          </RequirePermission>
        ),
      },
      // UX-099, "Privacidad: ARCO y retención" (BLK-F1-033 part 33j-3): it opens its only tab so far, "Retención por litigio", which reads with
      // Retention.View (07: GET /legal-holds; HR and the auditor in their scope, the administrator in the whole tenant). "Nuevo congelamiento" asks
      // for LegalHold.Manage (07: POST /legal-holds), and the API decides anyway.
      {
        path: 'configuracion/privacidad',
        element: (
          <RequirePermission permission={VIEW_PERMISSION}>
            <Navigate replace to={LEGAL_HOLDS} />
          </RequirePermission>
        ),
      },
      {
        path: LEGAL_HOLDS.slice(1),
        element: (
          <RequirePermission permission={VIEW_PERMISSION}>
            <LegalHoldsPage />
          </RequirePermission>
        ),
      },
      {
        path: `${LEGAL_HOLDS.slice(1)}/nuevo`,
        element: (
          <RequirePermission permission={PLACE_PERMISSION}>
            <NewLegalHoldPage />
          </RequirePermission>
        ),
      },
      {
        path: 'plataforma/catalogo-normativo/nueva',
        element: (
          <RequirePermission permission="Platform.Manage">
            <NewRegulatoryVersionPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/horarios/nuevo',
        element: (
          <RequirePermission permission="Policy.Manage">
            <NewSchedulePage />
          </RequirePermission>
        ),
      },
      {
        // A new version of a template from a day (UX-095, BLK-F2-003 part 3m-4); the templates have no page of their own, so it hangs from Horarios.
        path: 'configuracion/horarios/plantillas/:workScheduleId/versiones/nueva',
        element: (
          <RequirePermission permission="Policy.Manage">
            <NewVersionPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/horarios/rotaciones',
        element: (
          <RequirePermission permission="Policy.View">
            <RotationsPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/horarios/rotaciones/nueva',
        element: (
          <RequirePermission permission="Policy.Manage">
            <RotationFormPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/horarios/rotaciones/:rotationId',
        element: (
          <RequirePermission permission="Policy.View">
            <RotationPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/horarios/rotaciones/:rotationId/editar',
        element: (
          <RequirePermission permission="Policy.Manage">
            <RotationFormPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/horarios/asignaciones',
        element: (
          <RequirePermission permission="Policy.View">
            <AssignmentsPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/horarios/asignaciones/nueva',
        element: (
          <RequirePermission permission="Policy.Manage">
            <NewAssignmentPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/horarios/asignaciones/:assignmentId/terminar',
        element: (
          <RequirePermission permission="Policy.Manage">
            <EndAssignmentPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/horarios/cambios',
        element: (
          <RequirePermission permission="ShiftOverride.View">
            <ShiftOverridesPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/horarios/cambios/nuevo',
        element: (
          <RequirePermission permission="ShiftOverride.Manage">
            <NewShiftOverridePage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/politicas/reglas/nueva',
        element: (
          <RequirePermission permission="Policy.Configure">
            <VerificationRuleFormPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/politicas/reglas/:ruleId',
        element: (
          <RequirePermission permission="Policy.Configure">
            <VerificationRuleFormPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/politicas/grupos',
        element: (
          <RequirePermission permission="Policy.View">
            <PolicyGroupsPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/politicas/grupos/nuevo',
        element: (
          <RequirePermission permission="Policy.Configure">
            <PolicyGroupFormPage />
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/politicas/grupos/:groupId/editar',
        element: (
          <RequirePermission permission="Policy.Configure">
            <PolicyGroupFormPage />
          </RequirePermission>
        ),
      },
      // The members of a group are workers: reading them asks for Organization.Manage as well (07: GET /policy-groups/{id}/members, GET /employees).
      {
        path: 'configuracion/politicas/grupos/:groupId/miembros',
        element: (
          <RequirePermission permission="Policy.View">
            <RequirePermission permission="Organization.Manage">
              <PolicyGroupMembersPage />
            </RequirePermission>
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/politicas/grupos/:groupId/miembros/nuevo',
        element: (
          <RequirePermission permission="Policy.Configure">
            <RequirePermission permission="Organization.Manage">
              <AddPolicyGroupMemberPage />
            </RequirePermission>
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/politicas/efectiva',
        element: (
          <RequirePermission permission="Policy.View">
            <RequirePermission permission="Organization.Manage">
              <EffectivePolicyPage />
            </RequirePermission>
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/politicas/grupos/:groupId/miembros/:employeeId/terminar',
        element: (
          <RequirePermission permission="Policy.Configure">
            <RequirePermission permission="Organization.Manage">
              <EndPolicyGroupMemberPage />
            </RequirePermission>
          </RequirePermission>
        ),
      },
      {
        path: 'configuracion/red/nueva',
        element: (
          <RequirePermission permission="AllowedIpRange.Manage">
            <NewAllowedIpRangePage />
          </RequirePermission>
        ),
      },
      ...(referenceEnabled ? [{ path: 'referencia', element: <ReferencePage /> }] : []),
      { path: '*', element: <NotFoundPage /> },
    ],
  },
  // UX-132 "Verificación pública" (RF-AUT-004; BLK-F1-031 part 31f): outside the Shell, so it neither asks for nor reads a session.
  { path: VERIFY_PATH.slice(1), element: <VerifyPage /> },
];

/**
 * The cache of the server state (05 §15.2): a query is retried only when it may succeed later (the network, or an error of the server), never on a
 * 4xx (no session, no permission, not found).
 */
export function createQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        retry: (failures, error) =>
          failures < 2 &&
          (!(error instanceof ApiProblem) || error.isNetworkError || error.status >= 500),
        refetchOnWindowFocus: false,
      },
    },
  });
}

export interface AppProps {
  i18n: i18n;
  router: ReturnType<typeof createBrowserRouter>;
  queryClient: QueryClient;
}

export function App({ i18n, router, queryClient }: AppProps) {
  return (
    <I18nextProvider i18n={i18n}>
      <QueryClientProvider client={queryClient}>
        <RouterProvider router={router} />
      </QueryClientProvider>
    </I18nextProvider>
  );
}
