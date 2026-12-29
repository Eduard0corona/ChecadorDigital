import { keyFromSelector, type SelectorKey } from 'i18next';
import {
  BookMarked,
  CalendarCheck,
  CalendarClock,
  ChartColumn,
  ClipboardCheck,
  Download,
  FilePenLine,
  FileText,
  History,
  House,
  Landmark,
  ListChecks,
  MessageSquareWarning,
  ScrollText,
  Settings,
  Timer,
  Users,
  UsersRound,
  type LucideIcon,
} from 'lucide-react';
import { settingsPermissions } from './settings';

/** The key of the label of an entry of the menu (`nav.*` in @jornada/i18n), from `keyFromSelector`, which checks it against the catalogue. */
export type NavKey = SelectorKey;

/** A section of the menu of the web of HR and administration (09 §3.5) and the permission that shows it. */
export interface MenuItem {
  path: string;
  label: NavKey;
  icon: LucideIcon;
  /**
   * A permission of the matrix (PermissionMatrix) held over others, or several of which any one is enough; none for the start page and for the portal
   * of the worker.
   */
  permission?: string | readonly string[];
  /**
   * A permission of the matrix the person holds for themselves (`permissions` of the session): the portal of the worker in `/mi` (09 §3.4 `[WT]`), which
   * is about the person and never about others.
   */
  ownPermission?: string;
  /**
   * For every person of a tenant in the web of 09 §3.4 and §3.5 (`isTenantWebPerson`), whatever their permissions: the downloads center (UX-113,
   * "Usuarios de la web"), where the API shows each person what is theirs (their own exports; all of the tenant to its administrator).
   */
  member?: true;
}

/** The path of UX-050 "Mi equipo hoy" (09 §3.4), the start page of a manager. */
export const TEAM_TODAY_PATH = '/equipo';

/** The path of UX-051 "Bandeja de aprobaciones" (09 §3.4: "Aprobaciones"). */
export const APPROVALS_PATH = '/aprobaciones';

/**
 * 09 §3.5: "el menú se arma por permiso". A section is for the people who manage others, so it counts only a permission held over others
 * (`permissionsOverOthers` of the session): a worker holds Report.View for their own reports, and that never opens the reports of HR. The API refuses
 * the data of a section anyway (05 §8.5): the menu is never the barrier.
 */
export const menu: readonly MenuItem[] = [
  { path: '/', label: keyFromSelector(($) => $.nav.home), icon: House },
  // UX-050 "Mi equipo hoy" (09 §3.4: the start page of the manager; BLK-F1-032 part 32g-2): with the permission the API reads it with (07 GET
  // /team/today, x-permission Team.View: the manager, HR, the administrator and support), held over others.
  {
    path: TEAM_TODAY_PATH,
    label: keyFromSelector(($) => $.nav.teamToday),
    icon: UsersRound,
    permission: 'Team.View',
  },
  // UX-051 "Bandeja de aprobaciones" (09 §3.4: "Aprobaciones", after "Mi equipo hoy"; BLK-F2-004 part 4f-1): with the permission the API reads it and
  // decides with (07 GET /approvals/inbox, Approval.Decide over others: the manager over the team, HR and the administrator).
  {
    path: APPROVALS_PATH,
    label: keyFromSelector(($) => $.nav.approvals),
    icon: ListChecks,
    permission: 'Approval.Decide',
  },
  // The portal of the worker in the web (09 §3.4 `[WT]`, UX-010; BLK-F1-007 part 7e-1): whoever records their own punches (Punch.Record, the role of
  // worker) registers their day here, whatever else the session may do.
  {
    path: '/mi',
    label: keyFromSelector(($) => $.nav.myDay),
    icon: Timer,
    ownPermission: 'Punch.Record',
  },
  // The history of the worker (`/mi/historial`, 09 §3.2 `[WT]`; BLK-F1-022 part 22b, BLK-F1-027 part 27g-1): their calculated workdays by week or by
  // month, each day with its detail (UX-021). With the permission the API reads them with (07 GET /me/workdays, Punch.ViewOwn, the person over
  // themselves); the summary of the period needs Report.View over themselves too, and the page goes without it when the session lacks it.
  {
    path: '/mi/historial',
    label: keyFromSelector(($) => $.nav.myHistory),
    icon: History,
    ownPermission: 'Punch.ViewOwn',
  },
  // UX-024 of the worker (`/mi/semana`, 09 §3.2 `[WT]`; BLK-F1-028 part 28g-1): the versions of their weekly summary, each leading to its page. With the
  // permission the API reads them with over themselves (07 GET /me/timesheets, Timesheet.View, column S; `PA-028-33`).
  {
    path: '/mi/semana',
    label: keyFromSelector(($) => $.nav.myTimesheets),
    icon: CalendarCheck,
    ownPermission: 'Timesheet.View',
  },
  // UX-042 of the worker (`/mi/documentos`, 09 §3.2; BLK-F1-020 part 20j-1): their privacy notice, read again whenever they want. It goes with the
  // permission the API reads it with (Agreement.AcceptOwn, the person over themselves): a session that records its punch without it would open a
  // section the API refuses.
  {
    path: '/mi/documentos',
    label: keyFromSelector(($) => $.nav.myDocuments),
    icon: FileText,
    ownPermission: 'Agreement.AcceptOwn',
  },
  {
    path: '/asistencia',
    label: keyFromSelector(($) => $.nav.attendance),
    icon: ClipboardCheck,
    permission: 'PunchReview.View',
  },
  // UX-072 "Correcciones y disputas" (09 §3.5: "Asistencia — … Correcciones y disputas (UX-072)"; BLK-F1-022 part 22c): with the permission the API
  // reads them with (07 GET /corrections, Correction.View over others); its actions only for whoever the API lets resolve (Correction.Resolve).
  {
    path: '/asistencia/correcciones',
    label: keyFromSelector(($) => $.nav.corrections),
    icon: FilePenLine,
    permission: 'Correction.View',
  },
  // The conformity view for HR and managers (no UX id yet, PA-028-60) (09 §3.5 "Asistencia"; BLK-F1-028 part 28g-2a): the conformity of the weekly summaries of a week, with the permission
  // the API reads it with (07 GET /timesheets, Timesheet.View over others: the manager over the team, HR, the administrator, payroll and the auditor).
  {
    path: '/asistencia/resumenes-semanales',
    label: keyFromSelector(($) => $.nav.timesheetProgress),
    icon: CalendarCheck,
    permission: 'Timesheet.View',
  },
  // The inbox of the cases of objection (no UX id yet, PA-028-52; 09 §3.5 "Asistencia"; BLK-F1-028 part 28g-2b-2): with the permission the API reads them
  // with (07 GET /timesheet-objection-cases, "HR, ADM": Timesheet.Manage over others). A manager, payroll, the auditor and support do not see it.
  {
    path: '/asistencia/casos-objecion',
    label: keyFromSelector(($) => $.nav.objectionCases),
    icon: MessageSquareWarning,
    permission: 'Timesheet.Manage',
  },
  // The workers (UX-077): GET /employees asks for Organization.Manage (HR and the administrator), so the auditor and support, who read the structure
  // with Organization.View, would open an empty section that answers 403 (BLK-F1-008 part 8b).
  {
    path: '/personas',
    label: keyFromSelector(($) => $.nav.people),
    icon: Users,
    permission: 'Organization.Manage',
  },
  {
    path: '/periodos',
    label: keyFromSelector(($) => $.nav.payPeriods),
    icon: CalendarClock,
    permission: 'PayPeriod.View',
  },
  {
    path: '/reportes',
    label: keyFromSelector(($) => $.nav.reports),
    icon: ChartColumn,
    permission: 'Report.View',
  },
  // UX-113, the downloads center (09 §3.5: "Reportes — … Descargas"; BLK-F1-029 part 29j-2): anybody who asked for an export follows it here, so no
  // permission of the matrix opens it (07 API-Exports: "Solicitante, ADM"); the API answers each person with what they see.
  {
    path: '/reportes/descargas',
    label: keyFromSelector(($) => $.nav.downloads),
    icon: Download,
    member: true,
  },
  {
    path: '/autoridad',
    label: keyFromSelector(($) => $.nav.authority),
    icon: Landmark,
    permission: 'Export.Authority',
  },
  // UX-076, the audit log and the log of the exports (09 §3.5: "Autoridad — … Bitácora de auditoría y de exportaciones"; BLK-F1-029 part 29k): with the
  // permission the API reads it with (07 GET /audit-entries, x-permission Audit.View: HR, the administrator, the auditor and the device administrator).
  {
    path: '/autoridad/bitacora',
    label: keyFromSelector(($) => $.nav.auditLog),
    icon: ScrollText,
    permission: 'Audit.View',
  },
  // The settings (09 §3.5; BLK-F1-008 part 8b): one entry for whoever configures any of its screens (`settings.ts`), whose page lists them. The auditor
  // and support read some of them through the API, but 09 §3.5 gives the auditor no Configuración.
  {
    path: '/configuracion',
    label: keyFromSelector(($) => $.nav.settings),
    icon: Settings,
    permission: settingsPermissions,
  },
  // The console of the platform (09 §3.6): the regulatory catalogue, UX-121. Platform.View is held only by the roles of the platform, whose reach is
  // the platform itself, never the workers (SEC-028).
  {
    path: '/plataforma/catalogo-normativo',
    label: keyFromSelector(($) => $.nav.regulatoryCatalog),
    icon: BookMarked,
    permission: 'Platform.View',
  },
];

/**
 * Whether another entry of the menu lives under this one (`/mi/documentos` under `/mi`): such an entry is the current one only on its own path, so a
 * page of the other one never lights both. An entry with nothing below it stays current on its subpages (`/configuracion/convenio`).
 */
export function hasEntryBelow(path: string): boolean {
  return menu.some((item) => item.path.startsWith(`${path}/`));
}

/**
 * Whether the session is only a worker: it records its own punches and manages no one. Its start page is the portal (`/mi`, 09 §3.4), so the start
 * page of HR is neither in its menu nor where it lands.
 */
export function isOnlyWorker(
  permissionsOverOthers: ReadonlySet<string>,
  permissions: ReadonlySet<string>,
): boolean {
  return permissionsOverOthers.size === 0 && permissions.has('Punch.Record');
}

/** The permission only the roles of the platform hold (PermissionMatrix: PlatformAdmin and PlatformSupport, 07 §2.3). */
export const PLATFORM_PERMISSION = 'Platform.View';

/**
 * Whether the session is a person of a tenant in the web of 09 §3.4 and §3.5 (`[W]`): not only a worker, whose web is their portal (`[WT]`, 09 §3.2),
 * and not the platform, whose session acts on no tenant (the API refuses it whatever is of a tenant: `AuthorizationPolicies.TenantMember`, 403).
 */
export function isTenantWebPerson(
  permissionsOverOthers: ReadonlySet<string>,
  permissions: ReadonlySet<string>,
): boolean {
  return (
    !isOnlyWorker(permissionsOverOthers, permissions) &&
    !permissionsOverOthers.has(PLATFORM_PERMISSION)
  );
}

/**
 * Whether the start page of the session is the board of HR (UX-070; BLK-F1-032 part 32g-1, decision S19 of the block: Organization.View → UX-070,
 * otherwise Team.View → UX-050): a person of a tenant in the web who reads the organization over others (HR, the administrator, the auditor). The
 * platform, which acts on no tenant, never lands there.
 */
export function startsOnHrDashboard(
  permissionsOverOthers: ReadonlySet<string>,
  permissions: ReadonlySet<string>,
): boolean {
  return (
    isTenantWebPerson(permissionsOverOthers, permissions) &&
    permissionsOverOthers.has('Organization.View')
  );
}

/**
 * Whether the start page of the session is UX-050 "Mi equipo hoy" (BLK-F1-032 part 32g-2, decision S19: otherwise Team.View → UX-050): a person of a
 * tenant in the web who reads the team over others without reading the organization (a manager, a delegate). `/` takes them to `TEAM_TODAY_PATH`, and
 * their menu names it "Mi equipo hoy" instead of "Inicio" (09 §3.4: "Mi equipo hoy — página de inicio del jefe").
 */
export function startsOnTeamToday(
  permissionsOverOthers: ReadonlySet<string>,
  permissions: ReadonlySet<string>,
): boolean {
  return (
    isTenantWebPerson(permissionsOverOthers, permissions) &&
    !permissionsOverOthers.has('Organization.View') &&
    permissionsOverOthers.has('Team.View')
  );
}

/**
 * Whether "Inicio" is in the menu of the session: not for a worker only, whose start page is their portal (`/mi`), nor for a manager, whose start page
 * is "Mi equipo hoy" with its own entry.
 */
function hasHomeEntry(
  permissionsOverOthers: ReadonlySet<string>,
  permissions: ReadonlySet<string>,
): boolean {
  return (
    !isOnlyWorker(permissionsOverOthers, permissions) &&
    !startsOnTeamToday(permissionsOverOthers, permissions)
  );
}

/**
 * The sections a session sees: the start page (unless the session is only a worker, or a manager whose start page is "Mi equipo hoy"), the portal of
 * the worker when it records its own punches, the downloads center for every person of a tenant in the web, and the sections whose permission it holds
 * over others.
 */
export function menuFor(
  permissionsOverOthers: ReadonlySet<string>,
  permissions: ReadonlySet<string> = new Set(),
): MenuItem[] {
  return menu.filter((item) =>
    item.ownPermission !== undefined
      ? permissions.has(item.ownPermission)
      : item.member === true
        ? isTenantWebPerson(permissionsOverOthers, permissions)
        : item.permission === undefined
          ? hasHomeEntry(permissionsOverOthers, permissions)
          : holdsAny(permissionsOverOthers, item.permission),
  );
}

/** Whether the permissions over others hold the one asked for, or any one of several. */
export function holdsAny(
  permissionsOverOthers: ReadonlySet<string>,
  permission: string | readonly string[],
): boolean {
  return typeof permission === 'string'
    ? permissionsOverOthers.has(permission)
    : permission.some((code) => permissionsOverOthers.has(code));
}
