import {
  CalendarClock,
  ChartColumn,
  ClipboardCheck,
  House,
  Landmark,
  Settings,
  Users,
  type LucideIcon,
} from 'lucide-react';

/** The keys of the labels of the menu (in @jornada/i18n, `nav.*`). */
export type NavKey =
  | 'nav.home'
  | 'nav.attendance'
  | 'nav.people'
  | 'nav.payPeriods'
  | 'nav.reports'
  | 'nav.authority'
  | 'nav.settings';

/** A section of the menu of the web of HR and administration (09 §3.5) and the permission that shows it. */
export interface MenuItem {
  path: string;
  label: NavKey;
  icon: LucideIcon;
  /** A permission of the matrix (PermissionMatrix); none for the start page. */
  permission?: string;
}

/** 09 §3.5: "el menú se arma por permiso". The API refuses the data of a section anyway (05 §8.5): the menu is never the barrier. */
export const menu: readonly MenuItem[] = [
  { path: '/', label: 'nav.home', icon: House },
  {
    path: '/asistencia',
    label: 'nav.attendance',
    icon: ClipboardCheck,
    permission: 'PunchReview.View',
  },
  { path: '/personas', label: 'nav.people', icon: Users, permission: 'Organization.View' },
  { path: '/periodos', label: 'nav.payPeriods', icon: CalendarClock, permission: 'PayPeriod.View' },
  { path: '/reportes', label: 'nav.reports', icon: ChartColumn, permission: 'Report.View' },
  { path: '/autoridad', label: 'nav.authority', icon: Landmark, permission: 'Export.Authority' },
  {
    path: '/configuracion',
    label: 'nav.settings',
    icon: Settings,
    permission: 'Organization.Manage',
  },
];

/** The sections a session sees: those without a permission and those whose permission it holds. */
export function menuFor(permissions: ReadonlySet<string>): MenuItem[] {
  return menu.filter((item) => item.permission === undefined || permissions.has(item.permission));
}
