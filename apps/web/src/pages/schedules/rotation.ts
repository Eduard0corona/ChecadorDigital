import { addDays } from '@jornada/ui-web';
import { DAYS, type DayCode } from './definition';

/** The shortest and the longest cycle the API takes (`ShiftRotationCycle.MinLength` and `MaxLength`, part 3a). */
export const MIN_CYCLE = 2;
export const MAX_CYCLE = 366;

/** The most crews a rotation holds (`SUPUESTO` 52 of BLK-F2-003). */
export const MAX_CREWS = 100;

/** The code of a crew (`SUPUESTO` 51): 1 to 16 upper-case letters, digits or `_`, from a letter or a digit. */
export const CREW_CODE = /^[A-Z0-9][A-Z0-9_]{0,15}$/;

/** The days of the preview of a rotation (09 UX-095: "vista previa de 4 semanas"). */
export const PREVIEW_DAYS = 28;

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** The text of a rest position in `positions` (`ShiftRotationJson.Rest`). */
export const REST = 'Rest';

/** A position of a cycle (06 ENT-ShiftRotation `PositionsJson`): rest, or the shift of a day of a version of a template. */
export type RotationPosition = typeof REST | { workScheduleVersionId: string; day: DayCode };

/** A crew of a rotation as the preview reads it: its code and its offset, already a number. */
export interface Crew {
  code: string;
  offset: number;
}

/** Whether a text is a date `YYYY-MM-DD` that exists (2027-02-30 does not). */
export function isDate(text: string): boolean {
  if (!DATE.test(text)) {
    return false;
  }

  const value = new Date(`${text}T00:00:00Z`);
  return !Number.isNaN(value.getTime()) && value.toISOString().slice(0, 10) === text;
}

/** The days from `from` to `to` (negative when `to` comes first), counted in UTC so no zone of the device moves them. */
export function daysBetween(from: string, to: string): number {
  const start = Date.parse(`${from}T00:00:00Z`);
  const end = Date.parse(`${to}T00:00:00Z`);
  return Math.round((end - start) / 86_400_000);
}

/**
 * RN-042: the position (from 0) of `date` for a crew with `offset`, `pos(d) = ((d − anchor) + offset) mod N`, always in `[0, N)`: before the anchor the
 * cycle goes on backwards, as the API computes it (`ShiftRotationCycle.PositionOn`).
 */
export function positionOn(anchor: string, length: number, date: string, offset: number): number {
  const days = daysBetween(anchor, date) + offset;
  return ((days % length) + length) % length;
}

/** A row of the preview: a date and, for each crew in order, its position (from 0) that day. */
export interface PreviewRow {
  date: string;
  positions: number[];
}

/** The days of the preview from `from` (RN-042 for each crew), `PREVIEW_DAYS` of them. */
export function previewOf(
  anchor: string,
  length: number,
  crews: readonly Crew[],
  from: string,
): PreviewRow[] {
  return Array.from({ length: PREVIEW_DAYS }, (_, index) => {
    const date = addDays(from, index);
    return { date, positions: crews.map((crew) => positionOn(anchor, length, date, crew.offset)) };
  });
}

function isDayCode(value: unknown): value is DayCode {
  return typeof value === 'string' && (DAYS as readonly string[]).includes(value);
}

/**
 * The positions of a rotation as the API gives them (`positions`, a JSON element): `"Rest"` or `{"workScheduleVersionId","day"}` each; `null` when they
 * do not have that shape, which the page shows as unknown instead of guessing.
 */
export function readPositions(value: unknown): RotationPosition[] | null {
  if (!Array.isArray(value)) {
    return null;
  }

  const positions: RotationPosition[] = [];
  for (const item of value as unknown[]) {
    if (item === REST) {
      positions.push(REST);
      continue;
    }

    if (typeof item !== 'object' || item === null) {
      return null;
    }

    const { workScheduleVersionId, day } = item as Record<string, unknown>;
    if (typeof workScheduleVersionId !== 'string' || !isDayCode(day)) {
      return null;
    }

    positions.push({ workScheduleVersionId, day });
  }

  return positions;
}

/** A day of a `definition` of a template with its segments (`days.Mon.segments`), which is what a shift of a rotation names. */
export interface ShiftDay {
  day: DayCode;
  segments: { start: string; end: string }[];
}

/** The days of a definition that have segments, Monday first (`SUPUESTO` 50: the shift of a rotation is a day with segments). */
export function shiftDaysOf(definition: unknown): ShiftDay[] {
  if (typeof definition !== 'object' || definition === null) {
    return [];
  }

  const days = (definition as { days?: unknown }).days;
  if (typeof days !== 'object' || days === null) {
    return [];
  }

  return DAYS.flatMap((day) => {
    const entry = (days as Record<string, unknown>)[day];
    if (typeof entry !== 'object' || entry === null) {
      return [];
    }

    const segments = (entry as { segments?: unknown }).segments;
    if (!Array.isArray(segments)) {
      return [];
    }

    const read = (segments as unknown[]).flatMap((segment) => {
      if (typeof segment !== 'object' || segment === null) {
        return [];
      }

      const { start, end } = segment as Record<string, unknown>;
      return typeof start === 'string' && typeof end === 'string' ? [{ start, end }] : [];
    });
    return read.length > 0 ? [{ day, segments: read }] : [];
  });
}

/** The value of a choice of a day of the cycle in its `<select>`: `Rest`, or the version and the day (`{id}|Mon`). An empty one is not chosen yet. */
export function choiceOf(position: RotationPosition): string {
  return position === REST ? REST : `${position.workScheduleVersionId}|${position.day}`;
}

/** The position a choice names; `null` for an empty choice or one that is not a choice. */
export function positionOfChoice(choice: string): RotationPosition | null {
  if (choice === REST) {
    return REST;
  }

  const [id, day, ...rest] = choice.split('|');
  return id !== undefined && id !== '' && isDayCode(day) && rest.length === 0
    ? { workScheduleVersionId: id, day }
    : null;
}

/** Where an error of the API on a rotation goes in its form (07 §1.3: `errors` by path). */
export type RotationErrorPlace =
  | { field: 'name' | 'anchorDate' | 'status' }
  | { field: 'crewCode' | 'offsetDays'; index: number }
  | { group: 'cycle'; day: number | null }
  | { group: 'crews' | 'warnings' | 'general' };

const POSITION = /^positions\[(\d+)\]/;
const CREW = /^crews\[(\d+)\](?:\.(crewCode|offsetDays))?$/;

/**
 * The place of a path of an error of the API (`ShiftRotations.RotationRules` of part 3e): the name, the anchor and the status on their field; a position
 * (`positions[3].day`) on the cycle with its day; a field of a crew (`crews[1].offsetDays`) on its control, and a crew without a field or the list of
 * crews on the crews; the warnings of RN-047 (`acceptWarnings`) apart; the rest (`body`, a field this web does not know) in general.
 */
export function placeOfRotationError(path: string): RotationErrorPlace {
  if (path === 'name' || path === 'anchorDate' || path === 'status') {
    return { field: path };
  }

  if (path === 'acceptWarnings') {
    return { group: 'warnings' };
  }

  if (path === 'positions') {
    return { group: 'cycle', day: null };
  }

  const position = POSITION.exec(path);
  if (position !== null) {
    return { group: 'cycle', day: Number(position[1]) };
  }

  if (path === 'crews') {
    return { group: 'crews' };
  }

  const crew = CREW.exec(path);
  if (crew !== null) {
    return crew[2] === 'crewCode' || crew[2] === 'offsetDays'
      ? { field: crew[2], index: Number(crew[1]) }
      : { group: 'crews' };
  }

  return { group: 'general' };
}
