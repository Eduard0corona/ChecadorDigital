/** The days of a definition (06 ENT-WorkScheduleVersion, `DefinitionJson`), Monday first, as the API names them. */
export const DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'] as const;

export type DayCode = (typeof DAYS)[number];

/** A row of the grid of UX-095: whether the day is worked, and its entry and exit as written in the form ("09:00"). */
export interface DayRow {
  works: boolean;
  start: string;
  end: string;
}

/** The meal of the template: a window in which it is taken, how long it lasts, whether it counts as time worked and whether it is punched. */
export interface Meal {
  enabled: boolean;
  from: string;
  to: string;
  minutes: number;
  computable: boolean;
  punchRequired: boolean;
}

/** The kinds a template written in this form takes (`ScheduleVocabulary.WritableKinds`, without `Unscheduled`). */
export type WrittenKind = 'Fixed' | 'WeeklyVariable';

/**
 * The kind of the template the grid describes: `Fixed` when every day worked has the same hours, `WeeklyVariable` when they differ. It is the rule the
 * API applies (4b, `SUPUESTO`: "Fixed tiene las mismas horas cada día trabajado"), so the form never sends a kind the API would refuse for it.
 */
export function kindOf(days: readonly DayRow[]): WrittenKind {
  const worked = days.filter((day) => day.works);
  const [first] = worked;
  return first === undefined ||
    worked.every((day) => day.start === first.start && day.end === first.end)
    ? 'Fixed'
    : 'WeeklyVariable';
}

/** A day of `DefinitionJson`: one segment, and the meal when the template has one. */
interface DefinitionDay {
  segments: { start: string; end: string }[];
  breaks?: {
    type: 'Meal';
    window: [string, string];
    expectedMinutes: number;
    computable: boolean;
    punchRequired: boolean;
  }[];
}

/**
 * The `DefinitionJson` of the grid (06 ENT-WorkScheduleVersion): each day worked with its segment and, when the template has a meal, the same meal on
 * every one of them; the days not worked are left out (RN-041: they are rest or non-working days). The API checks the hours, the window and the
 * minutes, and answers each field by its path (`definition.days.Mon.segments[0].start`).
 */
export function definitionOf(
  days: readonly DayRow[],
  meal: Meal,
): { days: Partial<Record<DayCode, DefinitionDay>> } {
  const result: Partial<Record<DayCode, DefinitionDay>> = {};
  DAYS.forEach((code, index) => {
    const day = days[index];
    if (day?.works !== true) {
      return;
    }

    result[code] = {
      segments: [{ start: day.start, end: day.end }],
      ...(meal.enabled
        ? {
            breaks: [
              {
                type: 'Meal',
                window: [meal.from, meal.to],
                expectedMinutes: meal.minutes,
                computable: meal.computable,
                punchRequired: meal.punchRequired,
              },
            ],
          }
        : {}),
    };
  });
  return { days: result };
}

/** Where an error of the API goes in the form: a field of its own, the grid of days, the meal, or the warnings of the LFT. */
export type ErrorPlace = 'code' | 'name' | 'validFrom' | 'week' | 'meal' | 'warnings';

const DEFINITION_DAY =
  /^definition\.days\.(Mon|Tue|Wed|Thu|Fri|Sat|Sun)(?:\.(segments|breaks)\b.*)?$/;

/**
 * The errors of validation of the API (07 §1.3: `errors` by path, in es-MX) on the parts of the form, each message with the day it is about: the code,
 * the name and the first day on their field; the warnings of RN-047 (`acceptWarnings`) apart, to be accepted; a break of a day on the meal; and the rest
 * of the definition (its days, its segments, the kind) on the grid. `dayLabel` names a day ("Lunes").
 */
export function placeErrors(
  errors: Record<string, string[]>,
  dayLabel: (day: DayCode) => string,
): Map<ErrorPlace, string[]> {
  const placed = new Map<ErrorPlace, string[]>();
  const add = (place: ErrorPlace, messages: string[]) => {
    placed.set(place, [...(placed.get(place) ?? []), ...messages]);
  };

  for (const [path, messages] of Object.entries(errors)) {
    if (path === 'code' || path === 'name' || path === 'validFrom') {
      add(path, messages);
      continue;
    }

    if (path === 'acceptWarnings') {
      add('warnings', messages);
      continue;
    }

    const day = DEFINITION_DAY.exec(path);
    if (day !== null) {
      const code = day[1] as DayCode;
      add(
        day[2] === 'breaks' ? 'meal' : 'week',
        messages.map((message) => `${dayLabel(code)}: ${message}`),
      );
      continue;
    }

    add('week', messages);
  }

  return placed;
}
