import {
  employersList,
  getEmployersListQueryKey,
  getWorkSchedulesListQueryKey,
  getWorkSitesListQueryKey,
  workSchedulesList,
  workSitesList,
  type ApiProblem,
} from '@jornada/api-client';
import { LOCALE } from '@jornada/i18n';
import { Button, StatusBadge } from '@jornada/ui-web';
import { useQuery } from '@tanstack/react-query';
import { keyFromSelector, type SelectorKey } from 'i18next';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { LEGAL_HOLDS, VIEW_PERMISSION } from '../privacy/legalHolds';
import { pageParams, usePages } from '../schedules/paging';

/** What the list knows of an item that the API answers: it is done, it is not, the API is being asked, or it could not be asked. */
type Check = 'done' | 'pending' | 'loading' | 'error';

/** The items of "Listo para operar" (RF-ADM-001: one employer, one work site, one schedule, the agreement published and the workers invited). */
const TOTAL = 5;

/** The params of a list that only asks whether one active item exists: the first one is enough. */
const ONE_ACTIVE = { status: 'Active', limit: 1 } as const;

/**
 * Whether one active item of a list filtered by status exists (07: GET /employers and GET /work-sites with `status=Active&limit=1`). Its key starts with
 * the key of the list, so the screen of a step, which invalidates that key when it saves, has it read again.
 */
function useAnyActive(
  queryKey: readonly unknown[],
  fetchFirst: (signal: AbortSignal) => Promise<{ items: readonly unknown[] }>,
) {
  const query = useQuery<{ items: readonly unknown[] }, ApiProblem>({
    queryKey,
    queryFn: ({ signal }) => fetchFirst(signal),
  });
  const check: Check = query.isPending
    ? 'loading'
    : query.isError
      ? 'error'
      : query.data.items.length > 0
        ? 'done'
        : 'pending';
  return { check, retry: () => void query.refetch() };
}

/**
 * Whether one active template of schedule exists (07: GET /work-schedules, which has no filter by status): the pages are read until one is found or
 * none is left.
 */
function useAnyActiveSchedule() {
  const { query, items } = usePages({
    queryKey: [...getWorkSchedulesListQueryKey(pageParams({}, null)), 'assistant'],
    fetchPage: (cursor, signal) => workSchedulesList(pageParams({}, cursor), { signal }),
    complete: (read) => read.some((schedule) => schedule.status === 'Active'),
  });
  const found = items.some((schedule) => schedule.status === 'Active');
  const check: Check = found
    ? 'done'
    : query.isError
      ? 'error'
      : query.isPending || query.hasNextPage
        ? 'loading'
        : 'pending';
  return { check, retry: () => void query.refetch() };
}

/** A step of the assistant: what it asks for, what the list knows of it, and where it is done. */
function Step({
  title,
  check,
  body,
  link,
  onRetry,
  statusLabel,
}: {
  title: string;
  check: Check;
  body: string;
  link?: { to: string; label: string } | null;
  onRetry?: () => void;
  /** Another word for a pending step ("Pendiente: convenio"). */
  statusLabel?: SelectorKey;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <li>
      <section
        aria-labelledby={headingId}
        className="flex flex-col gap-2 rounded-card border border-border p-4"
      >
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 className="font-semibold" id={headingId}>
            {title}
          </h2>
          {check === 'done' && (
            <StatusBadge
              label={keyFromSelector(($) => $.page.assistant.status.done)}
              size="sm"
              status="valid"
            />
          )}
          {check === 'pending' && (
            <StatusBadge
              label={statusLabel ?? keyFromSelector(($) => $.page.assistant.status.pending)}
              size="sm"
              status="incomplete"
            />
          )}
          {check === 'loading' && (
            <span className="text-muted-foreground" role="status">
              {t(($) => $.page.assistant.status.loading)}
            </span>
          )}
          {check === 'error' && (
            <StatusBadge
              label={keyFromSelector(($) => $.page.assistant.status.error)}
              size="sm"
              status="danger"
            />
          )}
        </div>
        {check !== 'loading' && check !== 'error' && <p className="max-w-prose">{body}</p>}
        <div className="flex flex-wrap items-center gap-2">
          {check === 'error' && onRetry !== undefined && (
            <Button onClick={onRetry} type="button" variant="outline">
              {t(($) => $.page.assistant.retry)}
            </Button>
          )}
          {check !== 'loading' && check !== 'error' && link && (
            <Link className="text-primary underline underline-offset-4" to={link.to}>
              {link.label}
            </Link>
          )}
        </div>
      </section>
    </li>
  );
}

/**
 * UX-090, minimal (10 BLK-F1-008: "razón social → centro → horario base → invitar"; RF-ADM-001 CA2): the steps to operate and the list "Listo para
 * operar" with its percentage. The list is read from what the API already holds, so the progress is kept where each step saves it and any step is
 * taken up again from its own screen. The agreement (BLK-F1-020) and the invitations (BLK-F1-009) have no API yet: they stay pending,
 * and the list warns what a record without an agreement loses as evidence (art. 132 fr. XXXIV). Below the steps, the control of the legal hold (UX-090
 * notes; D28), which leads to its tab of UX-099.
 */
export function AssistantPage() {
  const { t } = useTranslation();
  const readyId = useId();
  const legalHoldsId = useId();
  const canCapture = useHoldsOverOthers('Organization.Manage');
  const readsLegalHolds = useHoldsOverOthers(VIEW_PERMISSION);
  const employer = useAnyActive(getEmployersListQueryKey(ONE_ACTIVE), (signal) =>
    employersList(ONE_ACTIVE, { signal }),
  );
  const site = useAnyActive(getWorkSitesListQueryKey(ONE_ACTIVE), (signal) =>
    workSitesList(ONE_ACTIVE, { signal }),
  );
  const schedule = useAnyActiveSchedule();
  const done = [employer.check, site.check, schedule.check].filter(
    (check) => check === 'done',
  ).length;
  const percent = new Intl.NumberFormat(LOCALE, { style: 'percent' }).format(done / TOTAL);

  return (
    <>
      <h1 className="mb-2 text-title font-semibold">{t(($) => $.page.assistant.title)}</h1>
      <p className="mb-6 max-w-prose text-muted-foreground">{t(($) => $.page.assistant.intro)}</p>
      <section aria-labelledby={readyId} className="mb-6 flex max-w-prose flex-col gap-2">
        <h2 className="font-semibold" id={readyId}>
          {t(($) => $.page.assistant.ready)}
        </h2>
        <progress aria-labelledby={readyId} className="w-full" max={TOTAL} value={done} />
        <p className="tabular-nums">
          {t(($) => $.page.assistant.readyValue, { percent, done, total: TOTAL })}
        </p>
      </section>
      <ol aria-label={t(($) => $.page.assistant.steps)} className="flex max-w-prose flex-col gap-3">
        <Step
          body={t(($) =>
            employer.check === 'done'
              ? $.page.assistant.employer.done
              : $.page.assistant.employer.pending,
          )}
          check={employer.check}
          link={
            employer.check === 'done'
              ? {
                  to: '/configuracion/razones-sociales',
                  label: t(($) => $.page.assistant.employer.see),
                }
              : {
                  to: '/configuracion/razones-sociales/nueva',
                  label: t(($) => $.page.assistant.employer.add),
                }
          }
          onRetry={employer.retry}
          title={t(($) => $.page.assistant.employer.title)}
        />
        <Step
          body={t(($) =>
            site.check === 'done' ? $.page.assistant.site.done : $.page.assistant.site.pending,
          )}
          check={site.check}
          link={
            site.check === 'done'
              ? { to: '/configuracion/centros', label: t(($) => $.page.assistant.site.see) }
              : { to: '/configuracion/centros/nuevo', label: t(($) => $.page.assistant.site.add) }
          }
          onRetry={site.retry}
          title={t(($) => $.page.assistant.site.title)}
        />
        <Step
          body={t(($) =>
            schedule.check === 'done'
              ? $.page.assistant.schedule.done
              : $.page.assistant.schedule.pending,
          )}
          check={schedule.check}
          link={
            schedule.check === 'done'
              ? { to: '/configuracion/horarios', label: t(($) => $.page.assistant.schedule.see) }
              : {
                  to: '/configuracion/horarios/nuevo',
                  label: t(($) => $.page.assistant.schedule.add),
                }
          }
          onRetry={schedule.retry}
          title={t(($) => $.page.assistant.schedule.title)}
        />
        <Step
          body={t(($) => $.page.assistant.agreement.body)}
          check="pending"
          statusLabel={keyFromSelector(($) => $.page.assistant.agreement.pending)}
          title={t(($) => $.page.assistant.agreement.title)}
        />
        <Step
          body={t(($) => $.page.assistant.invite.body)}
          check="pending"
          link={
            canCapture
              ? { to: '/personas/nuevo', label: t(($) => $.page.assistant.invite.add) }
              : null
          }
          title={t(($) => $.page.assistant.invite.title)}
        />
      </ol>
      {/* UX-090 "Incluye el control de retención por litigio" (D28; BLK-F1-033 part 33j-3): the way to UX-099, not a step to operate, so it is not counted. */}
      {readsLegalHolds && (
        <section
          aria-labelledby={legalHoldsId}
          className="mt-6 flex max-w-prose flex-col gap-2 rounded-card border border-border p-4"
        >
          <h2 className="font-semibold" id={legalHoldsId}>
            {t(($) => $.page.assistant.legalHolds.title)}
          </h2>
          <p>{t(($) => $.page.assistant.legalHolds.body)}</p>
          <Link className="text-primary underline underline-offset-4" to={LEGAL_HOLDS}>
            {t(($) => $.page.assistant.legalHolds.link)}
          </Link>
        </section>
      )}
    </>
  );
}
