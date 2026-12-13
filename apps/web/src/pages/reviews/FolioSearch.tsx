import type { ApiProblem, PunchReviewItem, PunchSummary } from '@jornada/api-client';
import { Button, FormField, controlClasses } from '@jornada/ui-web';
import { useMutation } from '@tanstack/react-query';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { findByFolio, isFolioShape } from './evidence';
import { typeText, whenText } from './punchReviews';
import { PunchStatusBadge } from './ReviewLabels';

type Translate = ReturnType<typeof useTranslation>['t'];

/** What the API answered to a folio. */
type Found = { kind: 'found'; punch: PunchSummary } | { kind: 'notFound' };

/** The failure of a search, in words: 403 no access; 400 a folio the API does not take; no connection; anything else with its support code. */
function failureText(t: Translate, error: ApiProblem): string {
  if (error.status === 403) {
    return t(($) => $.page.punchReviews.folio.forbidden);
  }

  if (error.status === 400) {
    return t(($) => $.page.punchReviews.folio.rejected);
  }

  return error.isNetworkError
    ? t(($) => $.page.punchReviews.folio.offline)
    : t(($) => $.page.punchReviews.folio.failed);
}

/**
 * The search by folio of UX-071 (RF-MAR-012 CA1: "RH puede buscar el marcaje por ese folio"; BLK-F1-026 part 26b) over 07 `GET /punches?folio=`
 * (Punch.View, within the scope of the person), for whoever reads the punches of others. It says the punch and its state; it opens it in the panel when
 * it is one of the punches of the inbox loaded. SUPUESTO: only then, because the API answers the punch without its worker, and the panel needs the
 * worker for its heading and their last 14 days. The folio lives in the state of the page, never in its address (SEC-047).
 */
export function FolioSearch({
  items,
  onOpen,
}: {
  items: readonly PunchReviewItem[];
  onOpen: (punchId: string) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const fieldId = useId();
  const [folio, setFolio] = useState('');
  const [error, setError] = useState<string | undefined>(undefined);
  const search = useMutation<Found, ApiProblem, string>({
    mutationFn: async (text) => {
      const punch = await findByFolio(text);
      return punch === null ? { kind: 'notFound' } : { kind: 'found', punch };
    },
  });

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.punchReviews.folio.heading)}
      </h2>
      <form
        className="flex flex-wrap items-end gap-3"
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          if (!isFolioShape(folio)) {
            setError(t(($) => $.page.punchReviews.folio.invalid));
            document.getElementById(fieldId)?.focus();
            return;
          }

          setError(undefined);
          search.mutate(folio);
        }}
      >
        <FormField
          className="min-w-64 flex-1"
          description={t(($) => $.page.punchReviews.folio.help)}
          error={error}
          id={fieldId}
          label={t(($) => $.page.punchReviews.folio.label)}
        >
          {(control) => (
            <input
              {...control}
              autoComplete="off"
              className={controlClasses}
              maxLength={32}
              onChange={(event) => {
                setFolio(event.target.value);
              }}
              spellCheck={false}
              type="text"
              value={folio}
            />
          )}
        </FormField>
        <Button
          aria-busy={search.isPending}
          disabled={search.isPending}
          type="submit"
          variant="outline"
        >
          {t(($) => $.page.punchReviews.folio.search)}
        </Button>
      </form>
      <div aria-live="polite">
        {search.isError ? (
          <p className="text-status-danger">
            {failureText(t, search.error)}
            {search.error.status !== 403 &&
              search.error.status !== 400 &&
              !search.error.isNetworkError &&
              search.error.supportCode !== null && (
                <span className="block text-note tabular-nums">
                  {t(($) => $.state.error.supportCode, { code: search.error.supportCode })}
                </span>
              )}
          </p>
        ) : search.data?.kind === 'notFound' ? (
          <p>{t(($) => $.page.punchReviews.folio.notFound)}</p>
        ) : search.data?.kind === 'found' ? (
          <FoundPunch items={items} onOpen={onOpen} punch={search.data.punch} />
        ) : null}
      </div>
    </section>
  );
}

/** The punch of the folio: its type, its day and time, its work site and its state, and the way to its detail when the list has it. */
function FoundPunch({
  punch,
  items,
  onOpen,
}: {
  punch: PunchSummary;
  items: readonly PunchReviewItem[];
  onOpen: (punchId: string) => void;
}) {
  const { t } = useTranslation();
  const loaded = items.some((item) => item.punch.punchId === punch.punchId);
  return (
    <div className="flex flex-col items-start gap-2">
      <p className="flex flex-wrap items-center gap-2">
        <span>
          {t(($) => $.page.punchReviews.folio.found, {
            folio: punch.folio,
            type: typeText(t, punch.type),
            when: whenText(t, punch),
          })}
        </span>
        <PunchStatusBadge status={punch.status} />
      </p>
      {punch.workSite !== null && (
        <p className="text-muted-foreground">
          {t(($) => $.page.punchReviews.folio.workSite, { name: punch.workSite.name })}
        </p>
      )}
      {loaded ? (
        <Button
          onClick={() => {
            onOpen(punch.punchId);
          }}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.punchReviews.folio.open)}{' '}
          <span className="sr-only">
            {t(($) => $.page.punchReviews.folio.openContext, { folio: punch.folio })}
          </span>
        </Button>
      ) : (
        punch.status === 'UnderReview' && <p>{t(($) => $.page.punchReviews.folio.notLoaded)}</p>
      )}
    </div>
  );
}
