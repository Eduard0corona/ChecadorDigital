import type { EmployeeView } from '@jornada/api-client';
import { Button, formatLocalDate } from '@jornada/ui-web';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { serverToday } from '../policies/group';
import { EMPLOYER_TRANSFER, isTerminationReason, terminationPath } from './person';

/** The reason of a closed relation as the person reads it: one of the catalog, the one a transfer writes, or the code itself if it is another. */
function Reason({ code }: { code: string | null }) {
  const { t } = useTranslation();
  if (code === null) {
    return null;
  }

  if (code === EMPLOYER_TRANSFER) {
    return t(($) => $.page.people.record.moves.transfer);
  }

  return isTerminationReason(code) ? t(($) => $.page.people.termination.reasons[code]) : code;
}

/**
 * UX-078, "Movimientos": the termination of a worker (RF-ADM-015). A relation in force offers it; a closed one says its last day worked and its
 * reason, and one closed on a day still to come says the termination is programmed (the worker stays active until then, BLK-F1-002 §5).
 */
export function PersonMoves({ employee }: { employee: EmployeeView }) {
  const { t } = useTranslation();
  const terminationId = useId();
  const today = serverToday();
  const { employment } = employee;
  return (
    <div className="flex flex-col gap-6">
      <section aria-labelledby={terminationId} className="flex flex-col gap-3">
        <h2 className="text-heading font-semibold" id={terminationId}>
          {t(($) => $.page.people.record.moves.termination)}
        </h2>
        {employment === null ? (
          <p>{t(($) => $.page.people.record.noEmployment)}</p>
        ) : employment.terminationDate === null ? (
          <>
            <p className="max-w-prose text-muted-foreground">
              {t(($) => $.page.people.record.moves.intro)}
            </p>
            <div>
              <Button asChild variant="outline">
                <Link to={terminationPath(employee.id)}>
                  {t(($) => $.page.people.record.moves.terminate)}
                </Link>
              </Button>
            </div>
          </>
        ) : (
          <dl className="flex flex-col gap-2">
            <div className="flex flex-col gap-1 sm:flex-row sm:gap-4">
              <dt className="text-muted-foreground sm:w-56 sm:shrink-0">
                {employment.terminationDate >= today
                  ? t(($) => $.page.people.record.moves.programmed)
                  : t(($) => $.page.people.record.moves.lastDay)}
              </dt>
              <dd>{formatLocalDate(employment.terminationDate)}</dd>
            </div>
            <div className="flex flex-col gap-1 sm:flex-row sm:gap-4">
              <dt className="text-muted-foreground sm:w-56 sm:shrink-0">
                {t(($) => $.page.people.record.moves.reason)}
              </dt>
              <dd>
                <Reason code={employment.terminationReasonCode} />
              </dd>
            </div>
          </dl>
        )}
      </section>
    </div>
  );
}
