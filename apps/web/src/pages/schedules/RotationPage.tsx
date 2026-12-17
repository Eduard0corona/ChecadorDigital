import {
  getShiftRotationsGetQueryKey,
  shiftRotationsGet,
  type ApiProblem,
  type ShiftRotationView,
} from '@jornada/api-client';
import { Button, ErrorState, formatLocalDate } from '@jornada/ui-web';
import { useQuery } from '@tanstack/react-query';
import { TriangleAlert } from 'lucide-react';
import { useId, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useParams } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { readPositions, REST } from './rotation';
import { PositionChip, RotationPreview } from './RotationPreview';
import {
  assignRotationPath,
  countOf,
  ROTATIONS,
  rotationPath,
  rotationSavedOf,
  rotationStatusLabel,
} from './RotationsPage';
import { LoadingRows, MANAGE_PERMISSION } from './SchedulesPage';
import { describePosition, useShiftCatalogue } from './shifts';

/** A rotation read from the API (07: GET /shift-rotations/{shiftRotationId}). */
export function useRotation(rotationId: string) {
  return useQuery<ShiftRotationView, ApiProblem>({
    queryKey: getShiftRotationsGetQueryKey(rotationId),
    queryFn: ({ signal }) => shiftRotationsGet(rotationId, { signal }),
  });
}

/** The page of a rotation while it is read, or what stopped it: not found (404) or another error, with the way back to the list. */
export function RotationLoading({
  rotation,
}: {
  rotation: ReturnType<typeof useRotation>;
}): ReactNode {
  const { t } = useTranslation();
  if (rotation.isPending) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        <LoadingRows />
      </section>
    );
  }

  if (!rotation.isError) {
    return null;
  }

  return (
    <section className="flex max-w-3xl flex-col gap-4">
      {rotation.error.status === 404 ? (
        <p className="rounded-card border border-border p-4" role="alert">
          {t(($) => $.page.schedules.rotations.detail.notFound)}
        </p>
      ) : (
        <ErrorState
          onRetry={() => void rotation.refetch()}
          supportCode={rotation.error.supportCode}
        />
      )}
      <div>
        <Link className="text-primary underline underline-offset-4" to={ROTATIONS}>
          {t(($) => $.page.schedules.rotations.detail.back)}
        </Link>
      </div>
    </section>
  );
}

/**
 * UX-095, a rotation (RF-TUR-003; RN-042): its anchor, its cycle day by day, its crews with the day of the cycle each one is on at the anchor, the
 * warnings of the LFT accepted when it was saved, and the preview of 4 weeks. Whoever manages the schedules assigns each crew of an active rotation from
 * here, and edits its name, its status and its crews.
 */
export function RotationPage() {
  const { rotationId = '' } = useParams();
  const rotation = useRotation(rotationId);
  return rotation.isSuccess ? (
    <RotationDetail rotation={rotation.data} />
  ) : (
    <RotationLoading rotation={rotation} />
  );
}

function RotationDetail({ rotation }: { rotation: ShiftRotationView }) {
  const { t } = useTranslation();
  const headingId = useId();
  const canManage = useHoldsOverOthers(MANAGE_PERMISSION);
  const saved = rotationSavedOf(useLocation().state);
  const catalogue = useShiftCatalogue();
  const positions = readPositions(rotation.positions);
  const active = rotation.status === 'Active';
  const warnings = rotation.warnings ?? [];
  const crews = rotation.crews.map((crew) => ({
    code: crew.crewCode,
    offset: countOf(crew.offsetDays),
  }));

  return (
    <section aria-labelledby={headingId} className="flex max-w-4xl flex-col gap-6">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {rotation.name}
        </h1>
        {canManage && (
          <Button asChild variant="outline">
            <Link to={`${rotationPath(rotation.id)}/editar`}>
              {t(($) => $.page.schedules.rotations.detail.edit)}
            </Link>
          </Button>
        )}
      </div>
      {saved !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {saved.created
            ? t(($) => $.page.schedules.rotations.created, { name: saved.name })
            : t(($) => $.page.schedules.rotations.saved, { name: saved.name })}
        </p>
      )}
      <dl className="grid gap-4 sm:grid-cols-3">
        <div>
          <dt className="text-label text-muted-foreground">
            {t(($) => $.page.schedules.rotations.detail.anchor)}
          </dt>
          <dd className="tabular-nums">{formatLocalDate(rotation.anchorDate)}</dd>
        </div>
        <div>
          <dt className="text-label text-muted-foreground">
            {t(($) => $.page.schedules.rotations.detail.length)}
          </dt>
          <dd className="tabular-nums">{String(rotation.cycleLengthDays)}</dd>
        </div>
        <div>
          <dt className="text-label text-muted-foreground">
            {t(($) => $.page.schedules.rotations.detail.status)}
          </dt>
          <dd>{rotationStatusLabel(t, rotation.status)}</dd>
        </div>
      </dl>
      {!active && (
        <p className="text-muted-foreground">
          {t(($) => $.page.schedules.rotations.detail.inactive)}
        </p>
      )}
      {warnings.length > 0 && (
        <div className="flex flex-col gap-2 rounded-card border border-status-review bg-status-review-background p-4">
          <p className="flex items-center gap-2 font-semibold">
            <TriangleAlert aria-hidden="true" className="size-5" />
            {t(($) => $.page.schedules.rotations.detail.warnings)}
          </p>
          <ul className="list-disc pl-6">
            {warnings.map((warning) => (
              <li key={`${warning.code}-${warning.day ?? ''}-${warning.from}`}>
                {warning.message}
              </li>
            ))}
          </ul>
        </div>
      )}

      <section aria-labelledby={`${headingId}-ciclo`} className="flex flex-col gap-2">
        <h2 className="text-label font-semibold" id={`${headingId}-ciclo`}>
          {t(($) => $.page.schedules.rotations.detail.cycle)}
        </h2>
        {positions === null ? (
          <p className="text-muted-foreground">
            {t(($) => $.page.schedules.rotations.detail.unreadable)}
          </p>
        ) : (
          <ol className="flex flex-wrap gap-3">
            {positions.map((position, index) => (
              <li key={index}>
                <PositionChip
                  label={describePosition(t, position, catalogue)}
                  number={index + 1}
                  rest={position === REST}
                />
              </li>
            ))}
          </ol>
        )}
      </section>

      <div className="overflow-x-auto">
        <table className="w-full border-collapse text-left">
          <caption className="mb-2 text-left text-label font-semibold">
            {t(($) => $.page.schedules.rotations.detail.crews)}
            <span className="sr-only">
              {' '}
              {t(($) => $.page.schedules.rotations.detail.crewsCaption)}
            </span>
          </caption>
          <thead>
            <tr className="border-b border-border">
              <th className="py-2 pr-4 font-medium" scope="col">
                {t(($) => $.page.schedules.rotations.detail.code)}
              </th>
              <th className="py-2 pr-4 font-medium" scope="col">
                {t(($) => $.page.schedules.rotations.detail.offset)}
              </th>
              <th className="py-2 pr-4 font-medium" scope="col">
                {t(($) => $.page.schedules.rotations.detail.onAnchor)}
              </th>
              {canManage && active && (
                <th className="py-2 font-medium" scope="col">
                  {t(($) => $.page.schedules.rotations.detail.actions)}
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {crews.map((crew) => (
              <tr className="border-b border-border" key={crew.code}>
                <th className="py-2 pr-4 font-normal" scope="row">
                  {crew.code}
                </th>
                <td className="py-2 pr-4 tabular-nums">{String(crew.offset)}</td>
                <td className="py-2 pr-4">
                  {t(($) => $.page.schedules.rotations.detail.dayNumber, {
                    number: crew.offset + 1,
                  })}
                </td>
                {canManage && active && (
                  <td className="py-2">
                    <Link
                      aria-label={t(($) => $.page.schedules.rotations.detail.assignLabel, {
                        code: crew.code,
                      })}
                      className="text-primary underline underline-offset-4"
                      to={assignRotationPath(rotation.id, crew.code)}
                    >
                      {t(($) => $.page.schedules.rotations.detail.assign)}
                    </Link>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <RotationPreview
        anchor={rotation.anchorDate}
        catalogue={catalogue}
        crews={crews}
        fromId="rotacion-detalle-desde"
        positions={positions}
      />
      {catalogue.query.isError && (
        <ErrorState
          onRetry={() => void catalogue.query.refetch()}
          supportCode={catalogue.query.error.supportCode}
        />
      )}

      <div>
        <Link className="text-primary underline underline-offset-4" to={ROTATIONS}>
          {t(($) => $.page.schedules.rotations.detail.back)}
        </Link>
      </div>
    </section>
  );
}
