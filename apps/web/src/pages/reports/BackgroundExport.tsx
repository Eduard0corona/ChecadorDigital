import {
  exportsRequestReports,
  useExportsRequestReports,
  type ExportAccepted,
  type ReportExportDraft,
} from '@jornada/api-client';
import { Button } from '@jornada/ui-web';
import { CircleAlert } from 'lucide-react';
import { useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { withIdempotencyKey, type IdempotencyKeys } from '../../app/idempotency';
import { DOWNLOADS_PATH, exportPath, statusLabel } from '../downloads/exports';
import { ReauthNotice } from '../network/ReauthNotice';
import {
  BACKGROUND_FORMATS,
  backgroundDraft,
  backgroundFailure,
  type BackgroundFailure,
  type BackgroundFormat,
  type ReportChoice,
  type ReportRange,
} from './reports';

/**
 * A report of more than 10,000 lines, asked for in the background (09 UX-111 "> 10,000 filas → segundo plano", RF-REP-012, D54; 07
 * `POST /exports/reports`, BLK-F1-032 part 32i-2): what the CSV on screen answered with 422 `ReportTooLarge`, and the button that asks for the same report
 * with every row in the queue of exports. The person asks for it: nothing is queued by itself, because the quota of exports of the tenant (20 an hour,
 * 3 in progress) is shared with the exports for the authority. Once accepted, the page says so and links to the export in the downloads center
 * (UX-113), where the file is downloaded when it is ready.
 *
 * SUPUESTO: the page promises no notice. N-29 ("Tu archivo está listo") is in the catalog of notifications but nothing writes it yet: `ExportCompletedV1`
 * does not say who asked for the export (PREGUNTA ABIERTA 9 of the note of BLK-F1-032). Until it does, the page sends the person to the downloads center.
 *
 * The key is the one of the export block (`keyFor`), not of this block: after an answer that was lost, the same report asked for again (here or from
 * "Exportar CSV" and its 422) keeps its `Idempotency-Key`, so it is never queued twice (07 §1.4). While the request has no answer, the export block
 * keeps "Exportar CSV" disabled (`onPending`): its click would replace this block, and the answer, which still forgets the key, would leave a new 422
 * offering the same report with another key (review of #430).
 *
 * The person chooses the format of the file (BLK-F1-032 part 32j-2): CSV, as before, or XLSX with real types (09 §6.6), which only the background
 * gives, since the export on screen is CSV only (07). The choice is part of the body, so another format is another export with its own key.
 */
export function BackgroundExport({
  choice,
  range,
  keyFor,
  keys,
  onPending,
}: {
  choice: ReportChoice;
  range: ReportRange;
  keyFor: IdempotencyKeys;
  /** The key of each body asked for in the background, kept by the export block so it outlives this block. */
  keys: Map<string, string>;
  /** Whether the request in the background is waiting for its answer. */
  onPending: (pending: boolean) => void;
}) {
  const { t } = useTranslation();
  const [accepted, setAccepted] = useState<ExportAccepted | null>(null);
  const [failure, setFailure] = useState<BackgroundFailure | null>(null);
  const [format, setFormat] = useState<BackgroundFormat>('csv');
  const formatName = useId();
  // The key of each body asked for in the background. The key of the export block keeps only the last body, so a person who goes back to a format whose
  // answer was lost (CSV, a 502, XLSX, CSV again) would ask for it with a new key and might queue it twice; here it goes again with its first key. The map
  // lives in the export block, so it is kept when this block is rebuilt by another "Exportar CSV" and its 422 (review of #495).
  const keyOf = (data: ReportExportDraft) => {
    const body = JSON.stringify(data);
    const key = keys.get(body) ?? keyFor(data);
    keys.set(body, key);
    return key;
  };
  const doneHeading = useRef<HTMLHeadingElement>(null);
  const request = useExportsRequestReports({
    mutation: {
      mutationFn: ({ data }) => exportsRequestReports(data, withIdempotencyKey(keyOf(data))),
      onMutate: () => {
        setFailure(null);
        onPending(true);
      },
      onSuccess: (result, { data }) => {
        // Another request of the same report is another export, with its own key. Only the key of the body accepted is forgotten: another format whose
        // answer was lost may have been queued, and asked for again it goes with its first key, so it is not queued twice (07 §1.4; review of #495).
        keyFor.reset();
        keys.delete(JSON.stringify(data));
        setAccepted(result);
        // 09 §8.2: the block that asked is gone; the focus goes to what replaced it.
        requestAnimationFrame(() => {
          doneHeading.current?.focus();
        });
      },
      onError: (error) => {
        setFailure(backgroundFailure(error));
      },
      onSettled: () => {
        onPending(false);
      },
    },
  });

  if (accepted !== null) {
    return (
      <div
        className="flex w-full flex-col gap-3 rounded-card border border-border p-4"
        role="status"
      >
        <h2 className="text-heading font-semibold" ref={doneHeading} tabIndex={-1}>
          {t(($) => $.page.reports.export.background.done.title)}
        </h2>
        <p className="max-w-prose">{t(($) => $.page.reports.export.background.done.body)}</p>
        <dl className="grid gap-x-4 gap-y-1 sm:grid-cols-[12rem_1fr]">
          <dt className="font-medium">{t(($) => $.page.reports.export.background.done.status)}</dt>
          <dd>{statusLabel(t, accepted.status)}</dd>
        </dl>
        <p>
          <Link
            className="text-primary underline underline-offset-4"
            to={exportPath(accepted.exportId)}
          >
            {t(($) => $.page.reports.export.background.done.link)}
          </Link>
        </p>
      </div>
    );
  }

  return (
    <div className="flex w-full flex-col items-start gap-3 rounded-card border border-border p-4">
      <div className="flex flex-col gap-1" role="alert">
        <h2 className="text-heading font-semibold">
          {t(($) => $.page.reports.export.background.title)}
        </h2>
        <p className="max-w-prose">{t(($) => $.page.reports.export.background.body)}</p>
      </div>
      <fieldset className="flex flex-col gap-1" disabled={request.isPending}>
        <legend className="font-medium">
          {t(($) => $.page.reports.export.background.format.legend)}
        </legend>
        {BACKGROUND_FORMATS.map((option) => (
          <label className="flex min-h-touch items-center gap-2" key={option}>
            <input
              checked={format === option}
              className="size-5"
              name={formatName}
              onChange={() => {
                setFormat(option);
              }}
              type="radio"
              value={option}
            />
            {t(($) => $.page.reports.export.background.format[option])}
          </label>
        ))}
      </fieldset>
      <Button
        aria-busy={request.isPending}
        disabled={request.isPending}
        onClick={() => {
          request.mutate({ data: backgroundDraft(choice, range, format) });
        }}
        type="button"
      >
        {request.isPending
          ? t(($) => $.page.reports.export.background.busy)
          : t(($) => $.page.reports.export.background.button)}
      </Button>
      {failure !== null && <BackgroundFailureView failure={failure} />}
    </div>
  );
}

/**
 * Why the report was not asked for, and what to do. The same button asks again with the same key, so the failures that may have reached the API
 * (offline, 409, a 5xx) never queue it twice; after 409 without `Retry-After` it was already asked for, and the person looks for it first.
 */
function BackgroundFailureView({ failure }: { failure: BackgroundFailure }) {
  const { t } = useTranslation();
  if (failure.kind === 'reauth') {
    return (
      <div className="w-full rounded-card border border-border p-4">
        <ReauthNotice
          expired
          texts={{
            title: t(($) => $.page.reports.export.background.reauth.title),
            body: t(($) => $.page.reports.export.background.reauth.body),
            expired: t(($) => $.page.reports.export.background.reauth.expired),
          }}
        />
      </div>
    );
  }

  const words = wordsOf(t, failure);
  return (
    <div
      className="flex w-full flex-col gap-2 rounded-card border border-status-danger bg-status-danger-background p-4 text-status-danger"
      role="alert"
    >
      <h3 className="flex items-center gap-2 font-semibold">
        <CircleAlert aria-hidden="true" className="size-5 shrink-0" />
        {words.title}
      </h3>
      <p className="max-w-prose">{words.body}</p>
      {failure.kind === 'other' && failure.problem.supportCode !== null && (
        <p className="text-note tabular-nums">
          {t(($) => $.state.error.supportCode, { code: failure.problem.supportCode })}
        </p>
      )}
      {failure.kind === 'applied' && (
        <p>
          <Link className="underline underline-offset-4" to={DOWNLOADS_PATH}>
            {t(($) => $.page.reports.export.background.applied.link)}
          </Link>
        </p>
      )}
    </div>
  );
}

type Translate = ReturnType<typeof useTranslation>['t'];

function wordsOf(
  t: Translate,
  failure: Exclude<BackgroundFailure, { kind: 'reauth' }>,
): { title: string; body: string } {
  switch (failure.kind) {
    case 'offline':
      return {
        title: t(($) => $.page.reports.export.background.offline.title),
        body: t(($) => $.page.reports.export.background.offline.body),
      };
    case 'optionNotAvailable':
      return {
        title: t(($) => $.page.reports.export.background.optionNotAvailable.title),
        body: t(($) => $.page.reports.export.background.optionNotAvailable.body),
      };
    case 'forbidden':
      return {
        title: t(($) => $.page.reports.export.background.forbidden.title),
        body: t(($) => $.page.reports.export.background.forbidden.body),
      };
    case 'notFound':
      return {
        title: t(($) => $.page.reports.export.background.notFound.title),
        body: t(($) => $.page.reports.export.background.notFound.body),
      };
    case 'conflict':
      return {
        title: t(($) => $.page.reports.export.background.conflict.title),
        body: t(($) => $.page.reports.export.background.conflict.body),
      };
    case 'applied':
      return {
        title: t(($) => $.page.reports.export.background.applied.title),
        body: t(($) => $.page.reports.export.background.applied.body),
      };
    case 'rateLimited':
      return {
        title: t(($) => $.page.reports.export.background.rateLimited.title),
        body:
          failure.seconds === null
            ? t(($) => $.page.reports.export.background.rateLimited.bodyNoTime)
            : t(($) => $.page.reports.export.background.rateLimited.body, {
                seconds: failure.seconds,
              }),
      };
    case 'other':
      return {
        title: t(($) => $.page.reports.export.background.failed.title),
        body: t(($) => $.page.reports.export.background.failed.body),
      };
  }
}
