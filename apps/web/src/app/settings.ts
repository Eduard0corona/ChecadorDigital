import { keyFromSelector, type SelectorKey } from 'i18next';
import {
  Building2,
  CalendarDays,
  FileLock,
  FolderTree,
  ListChecks,
  MapPin,
  Network,
  ScrollText,
  ShieldCheck,
  UserCog,
  type LucideIcon,
} from 'lucide-react';

/** A screen of the settings (09 §3.5 "Configuración") that exists, and the permission that shows it on the page of the settings. */
export interface SettingsScreen {
  path: string;
  label: SelectorKey;
  /** What the screen is for, in one line. */
  description: SelectorKey;
  icon: LucideIcon;
  /**
   * The permission, held over others, that changes what the screen shows: the settings are for whoever configures (09 §3.5: "Auditor: … sin
   * Configuración"). The route of the screen asks only for the permission that reads it, and the API decides anyway.
   */
  permission: string;
}

/**
 * The screens of the settings that exist so far, in the order of 09 §3.5. "Red de la oficina" is part of UX-092 ("Centros, geocercas e IP") and keeps
 * its own entry: another permission changes it (`AllowedIpRange.Manage`), and a network may be of the whole organization. Each work site of the list
 * leads to a new network of its own.
 */
export const settingsScreens: readonly SettingsScreen[] = [
  {
    path: '/configuracion/asistente',
    label: keyFromSelector(($) => $.nav.assistant),
    description: keyFromSelector(($) => $.page.settings.assistant),
    icon: ListChecks,
    // UX-090 is of the administrator: its first step, the employer, asks for Employer.Manage, which only the administrator holds.
    permission: 'Employer.Manage',
  },
  {
    path: '/configuracion/razones-sociales',
    label: keyFromSelector(($) => $.nav.employers),
    description: keyFromSelector(($) => $.page.settings.employers),
    icon: Building2,
    permission: 'Employer.Manage',
  },
  {
    path: '/configuracion/centros',
    label: keyFromSelector(($) => $.nav.sites),
    description: keyFromSelector(($) => $.page.settings.sites),
    icon: MapPin,
    permission: 'Organization.Manage',
  },
  {
    path: '/configuracion/red',
    label: keyFromSelector(($) => $.nav.officeNetwork),
    description: keyFromSelector(($) => $.page.settings.network),
    icon: Network,
    permission: 'AllowedIpRange.Manage',
  },
  {
    path: '/configuracion/estructura',
    label: keyFromSelector(($) => $.nav.structure),
    description: keyFromSelector(($) => $.page.settings.structure),
    icon: FolderTree,
    permission: 'Organization.Manage',
  },
  {
    path: '/configuracion/horarios',
    label: keyFromSelector(($) => $.nav.schedules),
    description: keyFromSelector(($) => $.page.settings.schedules),
    icon: CalendarDays,
    permission: 'Policy.Manage',
  },
  {
    path: '/configuracion/politicas',
    label: keyFromSelector(($) => $.nav.policies),
    description: keyFromSelector(($) => $.page.settings.policies),
    icon: ShieldCheck,
    // Every write of the screen (the rules, the groups and their members, the values) asks for Policy.Configure, which only the administrator holds;
    // human resources read it with Policy.View.
    permission: 'Policy.Configure',
  },
  {
    path: '/configuracion/convenio',
    label: keyFromSelector(($) => $.nav.agreements),
    description: keyFromSelector(($) => $.page.settings.agreements),
    icon: ScrollText,
    // UX-097, "Convenio y aviso de privacidad" (09 §3.5; BLK-F1-020 parts 20i-1 and 20i-3): every route of the agreements, of the privacy notices and of
    // the data processing agreement asks for Agreement.Manage (`AgreementEndpoints`, `PrivacyNoticeEndpoints`, `DpaEndpoints`), which only the
    // administrator holds. The progress of the acceptance (part 20i-2) asks only for Agreement.View, which HR and the auditor hold too, but it is
    // reached from the list of the agreements, which only Agreement.Manage reads (07: GET /agreements, "ADM"): the entry keeps it (SUPUESTO of part
    // 20i-2).
    permission: 'Agreement.Manage',
  },
  {
    path: '/configuracion/roles',
    label: keyFromSelector(($) => $.nav.roles),
    description: keyFromSelector(($) => $.page.settings.roles),
    icon: UserCog,
    // UX-098: reading and changing the roles of the people asks for Role.Manage, which only the administrator holds.
    permission: 'Role.Manage',
  },
  {
    path: '/configuracion/privacidad',
    label: keyFromSelector(($) => $.nav.privacy),
    description: keyFromSelector(($) => $.page.settings.privacy),
    icon: FileLock,
    // UX-099, "Privacidad: ARCO y retención" (09 §3.5, "Admin, RH" in its table; BLK-F1-033 part 33j-3), today its tab "Retención por litigio". Its
    // route asks for Retention.View, which the auditor holds too, but the auditor has no settings (09 §3.5: "sin Configuración"), so the entry asks for
    // LegalHold.Manage, which the administrator holds and HR with an explicit grant (SUPUESTO of part 33j-3). The tabs of part 33j-2 (ARCO) and of
    // BLK-F2-001 (retention) keep this entry.
    permission: 'LegalHold.Manage',
  },
];

/** The permissions that open the settings: any one of its screens. */
export const settingsPermissions: readonly string[] = [
  ...new Set(settingsScreens.map((screen) => screen.permission)),
];

/** The screens of the settings that a session configures. */
export function settingsFor(permissionsOverOthers: ReadonlySet<string>): SettingsScreen[] {
  return settingsScreens.filter((screen) => permissionsOverOthers.has(screen.permission));
}
