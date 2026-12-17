import type { WorkScheduleSummary } from '@jornada/api-client';
import type { useTranslation } from 'react-i18next';
import type { DayCode } from './definition';
import { choiceOf, REST, shiftDaysOf, type RotationPosition, type ShiftDay } from './rotation';
import { useEveryWorkSchedule } from './targets';

type Translate = ReturnType<typeof useTranslation>['t'];

/** A version of a template that a position of a rotation may name, with its template and its days with segments. */
export interface ShiftVersion {
  schedule: WorkScheduleSummary;
  days: ShiftDay[];
  /** Whether a new position may name it: the last version of an active `Fixed` or `WeeklyVariable` template (`SUPUESTO` 50 of BLK-F2-003). */
  selectable: boolean;
}

/**
 * The shifts the positions of a rotation name, from every template of the tenant (07: GET /work-schedules, which gives the last version of each with its
 * id, `SUPUESTO` 58). A position that names an older version, which the list does not give, is shown by its day only.
 */
export function useShiftCatalogue() {
  const schedules = useEveryWorkSchedule();
  const versions = new Map<string, ShiftVersion>(
    schedules.items.map((schedule) => {
      const days = shiftDaysOf(schedule.lastVersion.definition);
      return [
        schedule.lastVersion.id,
        {
          schedule,
          days,
          selectable:
            schedule.status === 'Active' &&
            (schedule.kind === 'Fixed' || schedule.kind === 'WeeklyVariable') &&
            days.length > 0,
        },
      ];
    }),
  );
  return { query: schedules.query, versions: [...versions.values()], byVersion: versions };
}

/** What `useShiftCatalogue` gives. */
export type ShiftCatalogue = ReturnType<typeof useShiftCatalogue>;

/** The hours of a shift ("06:00 a 14:00", and each segment of a split shift). */
export function hoursOf(t: Translate, segments: readonly { start: string; end: string }[]): string {
  return segments
    .map((segment) =>
      t(($) => $.page.schedules.rotations.shift.hours, { start: segment.start, end: segment.end }),
    )
    .join(t(($) => $.page.schedules.rotations.shift.join));
}

/** A day of a template with its hours ("Lunes, 06:00 a 14:00"), the label of its choice in a day of the cycle. */
export function shiftDayLabel(t: Translate, day: ShiftDay): string {
  return t(($) => $.page.schedules.rotations.shift.day, {
    day: t(($) => $.page.schedules.days[day.day]),
    hours: hoursOf(t, day.segments),
  });
}

/** A choice of a day of the cycle: what is sent and what is read. */
export interface ShiftChoice {
  value: string;
  label: string;
}

/** The choices of the shifts of the templates a new position may name, by template ("OFICINA · Oficina"). */
export function shiftGroups(
  t: Translate,
  catalogue: ShiftCatalogue,
): { id: string; label: string; choices: ShiftChoice[] }[] {
  return catalogue.versions
    .filter((version) => version.selectable)
    .map((version) => ({
      id: version.schedule.id,
      label: t(($) => $.page.schedules.rotations.shift.template, {
        code: version.schedule.code,
        name: version.schedule.name,
      }),
      choices: version.days.map((day) => ({
        value: choiceOf({ workScheduleVersionId: version.schedule.lastVersion.id, day: day.day }),
        label: shiftDayLabel(t, day),
      })),
    }));
}

/**
 * A position in words: "Descanso", or the code of the template and the day with its hours ("MATUTINO · Lunes, 06:00 a 14:00"); a version the list does
 * not give (an older one) names its day only.
 */
export function describePosition(
  t: Translate,
  position: RotationPosition,
  catalogue: ShiftCatalogue,
): string {
  if (position === REST) {
    return t(($) => $.page.schedules.rotations.shift.rest);
  }

  const version = catalogue.byVersion.get(position.workScheduleVersionId);
  const day = version?.days.find((item) => item.day === position.day);
  if (version === undefined || day === undefined) {
    return t(($) => $.page.schedules.rotations.shift.otherVersion, {
      day: dayName(t, position.day),
    });
  }

  return t(($) => $.page.schedules.rotations.shift.named, {
    code: version.schedule.code,
    shift: shiftDayLabel(t, day),
  });
}

function dayName(t: Translate, day: DayCode): string {
  return t(($) => $.page.schedules.days[day]);
}
