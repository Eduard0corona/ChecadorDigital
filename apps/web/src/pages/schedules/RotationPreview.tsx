import { FormField, controlClasses, cn, formatLocalDate, isoWeekday } from '@jornada/ui-web';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { DAYS } from './definition';
import { isDate, MIN_CYCLE, previewOf, REST, type Crew, type RotationPosition } from './rotation';
import { describePosition, type ShiftCatalogue } from './shifts';

/**
 * The preview of 4 weeks of a rotation (09 UX-095: "vista previa de 4 semanas"): for each date, the day of the cycle each crew follows (RN-042) and its
 * shift or rest. It is computed here from the cycle, the anchor and the offsets, the same rule as the API (`ShiftRotationCycle.PositionOn`); it does not
 * show the weekly rest, the holidays nor the changes of shift by date of each person, which the effective schedule adds (`PA-F2-003-25`). It waits for an
 * anchor, a choice on every day of the cycle and a crew with its offset.
 */
export function RotationPreview({
  anchor,
  catalogue,
  crews,
  fromId,
  positions,
}: {
  anchor: string;
  catalogue: ShiftCatalogue;
  crews: readonly Crew[];
  fromId: string;
  positions: readonly RotationPosition[] | null;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const [from, setFrom] = useState('');
  const ready =
    isDate(anchor) && positions !== null && positions.length >= MIN_CYCLE && crews.length > 0;
  const start = isDate(from) ? from : anchor;

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h2 className="text-label font-semibold" id={headingId}>
        {t(($) => $.page.schedules.rotations.preview.title)}
      </h2>
      <p className="max-w-prose text-note text-muted-foreground">
        {t(($) => $.page.schedules.rotations.preview.help)}
      </p>
      <FormField
        className="max-w-xs"
        description={t(($) => $.page.schedules.rotations.preview.fromHelp)}
        id={fromId}
        label={t(($) => $.page.schedules.rotations.preview.from)}
      >
        {(control) => (
          <input
            className={controlClasses}
            onChange={(event) => {
              setFrom(event.target.value);
            }}
            type="date"
            value={from}
            {...control}
          />
        )}
      </FormField>
      {!ready ? (
        <p className="text-muted-foreground" role="status">
          {t(($) => $.page.schedules.rotations.preview.waiting)}
        </p>
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full border-collapse text-left">
            <caption className="sr-only">
              {t(($) => $.page.schedules.rotations.preview.caption, {
                date: formatLocalDate(start),
              })}
            </caption>
            <thead>
              <tr className="border-b border-border">
                <th className="py-2 pr-4 font-medium" scope="col">
                  {t(($) => $.page.schedules.rotations.preview.date)}
                </th>
                {crews.map((crew) => (
                  <th className="py-2 pr-4 font-medium" key={crew.code} scope="col">
                    {t(($) => $.page.schedules.rotations.preview.crew, { code: crew.code })}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {previewOf(anchor, positions.length, crews, start).map((row) => (
                <tr className="border-b border-border" key={row.date}>
                  <th className="whitespace-nowrap py-2 pr-4 font-normal" scope="row">
                    {t(($) => $.page.schedules.rotations.preview.day, {
                      day: t(($) => $.page.schedules.days[DAYS[isoWeekday(row.date) - 1] ?? 'Mon']),
                      date: formatLocalDate(row.date),
                    })}
                  </th>
                  {row.positions.map((index, column) => {
                    const position = positions[index] ?? REST;
                    return (
                      <td className="py-2 pr-4" key={crews[column]?.code ?? column}>
                        <PositionChip
                          label={describePosition(t, position, catalogue)}
                          number={index + 1}
                          rest={position === REST}
                        />
                      </td>
                    );
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

/** A day of the cycle as a chip: its number and its shift, the rest muted. */
export function PositionChip({
  label,
  number,
  rest,
}: {
  label: string;
  number: number;
  rest: boolean;
}) {
  const { t } = useTranslation();
  return (
    <span className="flex flex-col items-start gap-1">
      <span className="text-note text-muted-foreground">
        {t(($) => $.page.schedules.rotations.preview.position, { number })}
      </span>{' '}
      <span
        className={cn(
          'rounded-field border px-2 py-0.5 text-label',
          rest ? 'border-transparent bg-muted text-muted-foreground' : 'border-border',
        )}
      >
        {label}
      </span>
    </span>
  );
}
