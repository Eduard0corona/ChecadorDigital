import {
  invitationsPrint,
  type ApiProblem,
  type PrintedInvitation,
  type PrintedInvitations,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import { Button, EmptyState, ErrorState } from '@jornada/ui-web';
import { useMutation } from '@tanstack/react-query';
import { Printer, QrCode as QrIcon } from 'lucide-react';
import { useEffect, useId, useRef } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { DpaNotAcceptedNotice, isDpaNotAccepted } from '../agreements/DpaNotice';
import { chosenWorkersOf, type ChosenWorker } from './invitations';
import { PEOPLE } from './person';
import { QrCode } from './QrCode';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * The zone of the dates of the sheets: the one of the browser that prints them, where human resources hands them over. The answer of the API does not
 * bring the zone of each worker.
 */
function sheetZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone;
}

/**
 * The long name of a zone at an instant, so the time is never ambiguous (05 §2.4). At that instant, not at any other: a zone with daylight saving time
 * (America/Tijuana, America/Matamoros…) has one name in summer and another in winter, and the name has to match the time written beside it.
 */
function zoneName(zone: string, instant: string): string {
  return (
    new Intl.DateTimeFormat('es-MX', { timeZone: zone, timeZoneName: 'long' })
      .formatToParts(new Date(instant))
      .find((part) => part.type === 'timeZoneName')?.value ?? zone
  );
}

/** The message of a refused print (07 §1.3, part 9b): the worker who stopped it by their name, which the problem never carries (only their id). */
function refusal(t: Translate, error: ApiProblem, workers: ChosenWorker[]): string {
  const id = (error.problem as { employeeId?: unknown }).employeeId;
  const name =
    workers.find((worker) => worker.id === id)?.name ??
    t(($) => $.page.people.invitations.sheets.someone);
  if (error.code === 'EmployeeKioskOnly') {
    return t(($) => $.page.people.invitations.sheets.kioskOnly, { name });
  }

  if (error.code === 'InvalidStateTransition' && error.reason === 'EmployeeTerminated') {
    return t(($) => $.page.people.invitations.sheets.terminated, { name });
  }

  if (error.code === 'InvalidStateTransition' && error.reason === 'AccountActivated') {
    return t(($) => $.page.people.invitations.sheets.activated, { name });
  }

  if (error.code === 'InvalidStateTransition') {
    return t(($) => $.page.people.invitations.sheets.concurrent);
  }

  if (error.status === 401) {
    return t(($) => $.state.sessionExpired);
  }

  if (error.status === 403) {
    return t(($) => $.page.people.invitations.sheets.forbidden);
  }

  return error.status === 404
    ? t(($) => $.page.people.invitations.sheets.notFound)
    : t(($) => $.page.people.invitations.sheets.rejected);
}

/** The sheet of one worker: what the app asks for (the code, or its QR, and the number), when it expires, and the three steps. */
function Sheet({ sheet, zone }: { sheet: PrintedInvitation; zone: string }) {
  const { t } = useTranslation();
  return (
    <article
      aria-label={t(($) => $.page.people.invitations.sheets.sheet.label, {
        name: sheet.displayName,
      })}
      className="flex break-inside-avoid flex-col gap-4 rounded-card border border-border p-6 print:break-after-page print:rounded-none print:border-0"
    >
      <h2 className="text-title font-semibold">
        {t(($) => $.page.people.invitations.sheets.sheet.heading)}
      </h2>
      <p className="text-title">{sheet.displayName}</p>
      <div className="flex flex-wrap items-center gap-6">
        <QrCode
          className="size-48 shrink-0"
          label={t(($) => $.page.people.invitations.sheets.sheet.qr, { name: sheet.displayName })}
          value={sheet.qrPayload}
        />
        <dl className="flex flex-col gap-3">
          <div>
            <dt className="text-muted-foreground">
              {t(($) => $.page.people.invitations.sheets.sheet.code)}
            </dt>
            <dd className="font-mono text-clock tracking-widest">{sheet.code}</dd>
          </div>
          <div>
            <dt className="text-muted-foreground">
              {t(($) => $.page.people.invitations.sheets.sheet.employeeNumber)}
            </dt>
            <dd className="font-mono text-title">{sheet.employeeNumber}</dd>
          </div>
        </dl>
      </div>
      <p>
        {t(($) => $.page.people.invitations.sheets.sheet.expires, {
          date: formatDate(sheet.expiresAt, zone),
          time: formatTime(sheet.expiresAt, zone),
          zone: zoneName(zone, sheet.expiresAt),
        })}
      </p>
      <ol className="flex list-decimal flex-col gap-1 pl-6">
        <li>{t(($) => $.page.people.invitations.sheets.sheet.step1)}</li>
        <li>{t(($) => $.page.people.invitations.sheets.sheet.step2)}</li>
        <li>{t(($) => $.page.people.invitations.sheets.sheet.step3)}</li>
      </ol>
      <p className="font-semibold">{t(($) => $.page.people.invitations.sheets.sheet.personal)}</p>
    </article>
  );
}

/**
 * The printed invitations (BLK-F1-009 part 9c; RF-ADM-008, 05 §8.4 "código de activación impreso/QR"): the workers chosen in the list, a warning that
 * new sheets replace the ones printed before, and the button that issues the codes (07: POST /invitations/print, Organization.Manage, all or none). The
 * answer becomes one sheet per worker, which the browser prints or saves as PDF. The codes live only in this page: the answer is never cached
 * (`no-store`) nor kept in the cache of the queries, and leaving the page loses them. Opening it again, or reloading it, never issues codes by itself:
 * issuing revokes the codes printed before, so it takes the button. "Reintentar" goes away with the failure it tries again: before it goes, it moves
 * the focus to the title of the page, which stays through the request and a new failure (said once, in a new alert); the sheets are another screen,
 * so once they are ready the focus goes to their title (09 §8.2; WCAG 2.4.3).
 */
export function InvitationSheetsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const whoId = useId();
  const workers = chosenWorkersOf(useLocation().state);
  const print = useMutation<PrintedInvitations, ApiProblem, string[]>({
    mutationFn: (employeeIds) => invitationsPrint({ employeeIds }),
  });
  // The title of the form, or the one of the sheets once they are ready: where the focus waits while the print is tried again, and lands after it.
  const title = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    if (print.isSuccess) {
      title.current?.focus();
    }
  }, [print.isSuccess]);

  if (workers === null) {
    return (
      <section aria-labelledby={headingId} className="flex flex-col gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.people.invitations.sheets.title)}
        </h1>
        <EmptyState
          body={t(($) => $.page.people.invitations.sheets.nobody.body)}
          icon={QrIcon}
          title={t(($) => $.page.people.invitations.sheets.nobody.title)}
        />
        <div>
          <Button asChild variant="outline">
            <Link to={PEOPLE}>{t(($) => $.page.people.invitations.sheets.back)}</Link>
          </Button>
        </div>
      </section>
    );
  }

  if (print.isSuccess) {
    const zone = sheetZone();
    const sheets = print.data.items;
    return (
      <section aria-labelledby={headingId} className="flex flex-col gap-6">
        <div className="flex flex-col gap-4 print:hidden">
          <h1 className="text-title font-semibold" id={headingId} ref={title} tabIndex={-1}>
            {t(($) => $.page.people.invitations.sheets.title)}
          </h1>
          <p className="rounded-card border border-border p-4" role="status">
            {t(($) => $.page.people.invitations.sheets.ready, { count: sheets.length })}{' '}
            {t(($) => $.page.people.invitations.sheets.once)}
          </p>
          <div className="flex flex-wrap gap-2">
            <Button
              onClick={() => {
                window.print();
              }}
              type="button"
            >
              <Printer aria-hidden="true" />
              {t(($) => $.page.people.invitations.sheets.printNow)}
            </Button>
            <Button asChild variant="outline">
              <Link replace state={null} to={PEOPLE}>
                {t(($) => $.page.people.invitations.sheets.done)}
              </Link>
            </Button>
          </div>
        </div>
        <div className="flex flex-col gap-6 print:gap-0">
          {sheets.map((sheet) => (
            <Sheet key={sheet.invitationId} sheet={sheet} zone={zone} />
          ))}
        </div>
      </section>
    );
  }

  return (
    <section aria-labelledby={headingId} className="flex max-w-prose flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId} ref={title} tabIndex={-1}>
        {t(($) => $.page.people.invitations.sheets.title)}
      </h1>
      <p>{t(($) => $.page.people.invitations.sheets.intro)}</p>
      <p className="rounded-card border border-border p-4">
        {t(($) => $.page.people.invitations.sheets.warning)}
      </p>
      <h2 className="font-semibold" id={whoId}>
        {t(($) => $.page.people.invitations.sheets.who)}
      </h2>
      <ul aria-labelledby={whoId} className="flex list-disc flex-col gap-1 pl-6">
        {workers.map((worker) => (
          <li key={worker.id}>{worker.name}</li>
        ))}
      </ul>
      {print.isError &&
        (isDpaNotAccepted(print.error) ? (
          // PRV-001: no invitation is issued until the data processing agreement in force is accepted.
          <DpaNotAcceptedNotice variant="refused" />
        ) : print.error.isNetworkError || print.error.status >= 500 ? (
          <ErrorState
            onRetry={() => {
              // "Reintentar" goes with the failure it tries again: the focus waits on the title.
              title.current?.focus();
              print.mutate(workers.map((worker) => worker.id));
            }}
            supportCode={print.error.supportCode}
          />
        ) : (
          <div className="rounded-card border border-destructive p-4" role="alert">
            <p className="font-semibold">{t(($) => $.page.people.invitations.sheets.failed)}</p>
            <p>{refusal(t, print.error, workers)}</p>
          </div>
        ))}
      <div className="flex flex-wrap gap-2">
        <Button
          aria-busy={print.isPending}
          disabled={print.isPending}
          onClick={() => {
            print.mutate(workers.map((worker) => worker.id));
          }}
          type="button"
        >
          <QrIcon aria-hidden="true" />
          {print.isPending
            ? t(($) => $.page.people.invitations.sheets.generating)
            : t(($) => $.page.people.invitations.sheets.generate)}
        </Button>
        <Button asChild variant="outline">
          <Link to={PEOPLE}>{t(($) => $.page.people.invitations.sheets.back)}</Link>
        </Button>
      </div>
    </section>
  );
}
