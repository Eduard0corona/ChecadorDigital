import type { EmployeeView } from '@jornada/api-client';
import { Button, formatLocalDate } from '@jornada/ui-web';
import { useId, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import {
  EMPLOYER_TRANSFER,
  isTerminationReason,
  rehirePath,
  terminationPath,
  transferPath,
} from './person';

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

/** A section of the movements: a title and what it says or offers. */
function Section({ title, children }: { title: string; children: ReactNode }) {
  const id = useId();
  return (
    <section aria-labelledby={id} className="flex flex-col gap-3">
      <h2 className="text-heading font-semibold" id={id}>
        {title}
      </h2>
      {children}
    </section>
  );
}

/** What a section explains, and the screen that registers its movement. */
function Offer({ intro, action, to }: { intro: string; action: string; to: string }) {
  return (
    <>
      <p className="max-w-prose text-muted-foreground">{intro}</p>
      <div>
        <Button asChild variant="outline">
          <Link to={to}>{action}</Link>
        </Button>
      </div>
    </>
  );
}

/**
 * UX-078, "Movimientos": the termination, the transfer to another employer and the rehire of a worker (RF-ADM-015). A relation in force offers
 * its termination and its transfer; a closed one says its last day worked and its reason and offers the rehire, which follows a termination. While the
 * API still counts the worker active (its day in the zone of their work site, BLK-F1-002 §5) the termination is programmed: the status of the API says
 * so, never the day of the browser.
 */
export function PersonMoves({ employee }: { employee: EmployeeView }) {
  const { t } = useTranslation();
  const { employment } = employee;
  if (employment === null) {
    return (
      <Section title={t(($) => $.page.people.record.moves.termination)}>
        <p>{t(($) => $.page.people.record.noEmployment)}</p>
      </Section>
    );
  }

  if (employment.terminationDate === null) {
    return (
      <div className="flex flex-col gap-6">
        <Section title={t(($) => $.page.people.record.moves.termination)}>
          <Offer
            action={t(($) => $.page.people.record.moves.terminate)}
            intro={t(($) => $.page.people.record.moves.intro)}
            to={terminationPath(employee.id)}
          />
        </Section>
        <Section title={t(($) => $.page.people.record.moves.transferring.title)}>
          <Offer
            action={t(($) => $.page.people.record.moves.transferring.action)}
            intro={t(($) => $.page.people.record.moves.transferring.intro)}
            to={transferPath(employee.id)}
          />
        </Section>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <Section title={t(($) => $.page.people.record.moves.termination)}>
        <dl className="flex flex-col gap-2">
          <div className="flex flex-col gap-1 sm:flex-row sm:gap-4">
            <dt className="text-muted-foreground sm:w-56 sm:shrink-0">
              {employee.status === 'Active'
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
      </Section>
      <Section title={t(($) => $.page.people.record.moves.rehiring.title)}>
        <Offer
          action={t(($) => $.page.people.record.moves.rehiring.action)}
          intro={t(($) => $.page.people.record.moves.rehiring.intro)}
          to={rehirePath(employee.id)}
        />
      </Section>
    </div>
  );
}
