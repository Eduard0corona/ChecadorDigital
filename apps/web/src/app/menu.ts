import { keyFromSelector, type SelectorKey } from 'i18next';
import {
  BookMarked,
  CalendarClock,
  CalendarDays,
  ChartColumn,
  ClipboardCheck,
  House,
  Landmark,
  Network,
  Settings,
  ShieldCheck,
  Timer,
  Users,
  type LucideIcon,
} from 'lucide-react';

/** The key of the label of an entry of the menu (`nav.*` in @jornada/i18n), from `keyFromSelector`, which checks it against the catalogue. */
export type NavKey = SelectorKey;

/** A section of the menu of the web of HR and administration (09 §3.5) and the permission that shows it. */
export interface MenuItem {
  path: string;
  label: NavKey;
  icon: LucideIcon;
  /** A permission of the matrix (PermissionMatrix) held over others; none for the start page and for the portal of the worker. */
  permission?: string;
  /**
   * A permission of the matrix the person holds for themselves (`permissions` of the session): the portal of the worker in `/mi` (09 §3.4 `[WT]`), which
   * is about the person and never about others.
   */
  ownPermission?: string;
}

/**
 * 09 §3.5: "el menú se arma por permiso". A section is for the people who manage others, so it counts only a permission held over others
 * (`permissionsOverOthers` of the session): a worker holds Report.View for their own reports, and that never opens the reports of HR. The API refuses
 * the data of a section anyway (05 §8.5): the menu is never the barrier.
 */
export const menu: readonly MenuItem[] = [
  { path: '/', label: keyFromSelector(($) => $.nav.home), icon: House },
  // The portal of the worker in the web (09 §3.4 `[WT]`, UX-010; BLK-F1-007 part 7e-1): whoever records their own punches (Punch.Record, the role of
  // worker) registers their day here, whatever else the session may do.
  {
    path: '/mi',
    label: keyFromSelector(($) => $.nav.myDay),
    icon: Timer,
    ownPermission: 'Punch.Record',
  },
  {
    path: '/asistencia',
    label: keyFromSelector(($) => $.nav.attendance),
    icon: ClipboardCheck,
    permission: 'PunchReview.View',
  },
  {
    path: '/personas',
    label: keyFromSelector(($) => $.nav.people),
    icon: Users,
    permission: 'Organization.View',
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
  {
    path: '/autoridad',
    label: keyFromSelector(($) => $.nav.authority),
    icon: Landmark,
    permission: 'Export.Authority',
  },
  {
    path: '/configuracion',
    label: keyFromSelector(($) => $.nav.settings),
    icon: Settings,
    permission: 'Organization.Manage',
  },
  // UX-095 (BLK-F1-004), a screen of the settings (09 §3.5) with its own entry until the page of the settings lists its screens: the templates of
  // schedule are read with Policy.View and written with Policy.Manage (07), both over the whole tenant.
  {
    path: '/configuracion/horarios',
    label: keyFromSelector(($) => $.nav.schedules),
    icon: CalendarDays,
    permission: 'Policy.View',
  },
  // UX-096 (BLK-F1-005), another screen of the settings with its own entry: the rules of verification are read with Policy.View and written with
  // Policy.Configure (ADM, with a recent authentication), both over the whole tenant.
  {
    path: '/configuracion/politicas',
    label: keyFromSelector(($) => $.nav.policies),
    icon: ShieldCheck,
    permission: 'Policy.View',
  },
  // UX-092, the section "Red de la oficina" (BLK-F1-007), with its own entry until the page of the settings lists its screens. 09 gives UX-092 to the
  // administrator of the tenant, who alone adds and deactivates the networks (07: "ADM (reauth)"), so the entry asks for AllowedIpRange.Manage; the API
  // lets HR, the auditor and support read them with Organization.View (BLK-F1-007 part 7b-1).
  {
    path: '/configuracion/red',
    label: keyFromSelector(($) => $.nav.officeNetwork),
    icon: Network,
    permission: 'AllowedIpRange.Manage',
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
 * Whether the session is only a worker: it records its own punches and manages no one. Its start page is the portal (`/mi`, 09 §3.4), so the start
 * page of HR is neither in its menu nor where it lands.
 */
export function isOnlyWorker(
  permissionsOverOthers: ReadonlySet<string>,
  permissions: ReadonlySet<string>,
): boolean {
  return permissionsOverOthers.size === 0 && permissions.has('Punch.Record');
}

/**
 * The sections a session sees: the start page (unless the session is only a worker), the portal of the worker when it records its own punches, and
 * the sections whose permission it holds over others.
 */
export function menuFor(
  permissionsOverOthers: ReadonlySet<string>,
  permissions: ReadonlySet<string> = new Set(),
): MenuItem[] {
  return menu.filter((item) =>
    item.ownPermission !== undefined
      ? permissions.has(item.ownPermission)
      : item.permission === undefined
        ? !isOnlyWorker(permissionsOverOthers, permissions)
        : permissionsOverOthers.has(item.permission),
  );
}
