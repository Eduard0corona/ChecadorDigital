import {
  punchReviewsValidate,
  type ApiProblem,
  type PunchDetail,
  type PunchReviewDecision,
  type PunchReviewItem,
  type PunchSummary,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import {
  Button,
  FormField,
  StatusBadge,
  controlClasses,
  formatLocalDate,
  cn,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleCheck, CircleHelp, CircleX } from 'lucide-react';
import { useEffect, useEffectEvent, useId, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { mayHaveArrived, useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useHoldsOverOthers } from '../../app/session';
import {
  HISTORY_STATUSES,
  channelText,
  explainedReasons,
  historyDays,
  historyRange,
  methodResultText,
  neighbourOf,
  outcomeOf,
  readAgain,
  shortcutOf,
  statusCounts,
  timeText,
  usePunchDetail,
  usePunchHistory,
  usePunchNotes,
  validationFailure,
  weekdayText,
  type Step,
  type ValidationFailure,
} from './evidence';
import { InvalidationDialog, InvalidationResult, type Invalidation } from './Invalidation';
import { severityText, typeText, whenText } from './punchReviews';
import { PunchStatusBadge, RiskLabel, SeverityIcon } from './ReviewLabels';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * The keys of UX-071 ("Validar" (atajo V), "Proponer invalidación" (atajo I), "Siguiente" (J) / "Anterior" (K)): `shortcutOf` reads them, and the
 * buttons show and announce them.
 */
const KEYS = { validate: 'V', invalidate: 'I', next: 'J', previous: 'K' } as const;

/** The longest comment of a validation (07 `PunchValidationRequest.comment`: up to 1,000 characters). */
const COMMENT_LIMIT = 1000;

export interface EvidencePanelProps {
  /** The punches of the inbox loaded, in the order of the list. */
  items: readonly PunchReviewItem[];
  /** The punch open, or null. */
  selectedId: string | null;
  /** Changes each time the person opens a punch from the list: the focus goes to its heading (09 §8.2). */
  focusRequest: number;
  /** Opens another punch ("Siguiente", "Anterior", J and K), keeping the focus where it is. */
  onSelect: (punchId: string) => void;
  /** The state of a punch as far as this page knows it: its row says it once it changes. */
  statusOf: (item: PunchReviewItem) => string;
  /** A state of a punch learnt here (its validation, or a read that finds it no longer under review). */
  onStatus: (punchId: string, status: string) => void;
  /**
   * Whether V, J and K act ("Usar atajos de teclado", WCAG 2.1.4). It lives in the page, not here: the panel unmounts while the inbox is empty (after
   * "Aplicar filtros", "Limpiar filtros" or a filter with no result), and a choice kept here would come back on by itself when it mounts again.
   */
  shortcuts: boolean;
  /** Turns the shortcuts on or off. */
  onShortcutsChange: (enabled: boolean) => void;
  /** "Validar" and its result, from `useValidation` in the page: a validation on its way survives the panel unmounting. */
  validation: Validation;
  /** "Proponer invalidación" and its result, from `useInvalidation` in the page: a proposal on its way survives the panel unmounting. */
  invalidation: Invalidation;
}

/**
 * UX-071, its right side (09 §2.4 `EvidencePanel`; RF-VER-014; BLK-F1-026 part 26b): the punch open, with what the API gives whoever reviews it and
 * nothing else. Why it is under review in plain words (RF-VER-012), the result of each method, how it arrived and whether offline, from 07
 * `GET /punches/{punchId}`; the note of the worker (07 `GET /punches/{punchId}/annotations`, D30); their last 14 days (07 `GET /punches`); "Validar" over
 * 07 `POST /punches/{punchId}/validate` (RN-170: a change of state, not a correction); "Proponer invalidación" over 07
 * `POST /punches/{punchId}/request-invalidation` (part 26g; RN-170: a correction proposed to the worker, the punch stays under review); "Siguiente" and
 * "Anterior" over the punches loaded. Its keys V, I, J and K are said on the page and can be turned off (WCAG 2.1.4). No map, no distance, no point and
 * no photo: the exact location and the selfie need the
 * grant of PRV-032, which comes with parts 26c–26e and 26i; a manager sees the same as anyone else here (D31: maps and photos only in the web, and
 * only with that grant). The API decides who reads and who validates: the page only hides what the person cannot use.
 */
export function EvidencePanel({
  items,
  selectedId,
  focusRequest,
  onSelect,
  statusOf,
  onStatus,
  shortcuts,
  onShortcutsChange,
  validation,
  invalidation,
}: EvidencePanelProps) {
  const { t } = useTranslation();
  const headingId = useId();
  const commentId = useId();
  const titleRef = useRef<HTMLHeadingElement>(null);
  const [moved, setMoved] = useState('');
  const [comment, setComment] = useState({ punchId: '', text: '' });
  const readsDetail = useHoldsOverOthers('Punch.View');
  const resolves = useHoldsOverOthers('PunchReview.Resolve');
  // "Proponer invalidación" is a correction proposed by the employer (07 x-permission Correction.Propose, 19f-2), not a resolution of the review. A
  // manager holds it with their team even when the policy of their company does not let them propose (RN-161): the API answers 404 then.
  const proposes = useHoldsOverOthers('Correction.Propose');
  // The punch the dialog of "Proponer invalidación" is open for, kept as it was when it opened.
  const [proposing, setProposing] = useState<PunchReviewItem | null>(null);
  const position = items.findIndex((candidate) => candidate.punch.punchId === selectedId);
  const item = position === -1 ? null : (items[position] ?? null);
  const detail = usePunchDetail(item?.punch.punchId ?? null, readsDetail);
  const text = item !== null && comment.punchId === item.punch.punchId ? comment.text : '';

  // A read that finds the punch in another state than the list gave (validated meanwhile by someone else, or by this person) says so in its row. It is
  // compared with the list, not with what this page learnt: a read still on its way must not take back a validation just made.
  const current = detail.data;
  useEffect(() => {
    if (current !== undefined && item !== null && current.status !== item.punch.status) {
      onStatus(current.punchId, current.status);
    }
  }, [current, item, onStatus]);

  useEffect(() => {
    if (focusRequest > 0) {
      titleRef.current?.focus();
    }
  }, [focusRequest]);

  // Validating needs the evidence read and still under review (RN-180: "evidencia revisada"), by someone who resolves reviews, one at a time. A detail
  // the API refused to read again (gone, no access) does not count as read; one whose new read was lost on the way (no connection, a 5xx: after a
  // validation without an answer, for one) keeps the evidence and the state it last read, so "Validar" can be tried again with the same key.
  const refused = detail.isError && !mayHaveArrived(detail.error);
  const reviewable =
    item !== null &&
    statusOf(item) === 'UnderReview' &&
    (!readsDetail || (!refused && current?.status === 'UnderReview'));
  const canValidate = reviewable && resolves && !validation.mutation.isPending;
  // Proposing an invalidation needs the same (the evidence read, the punch still under review). It does not wait for a proposal on its way: the dialog
  // is modal and busy meanwhile, and the button stays enabled so the focus can go back to it when the dialog closes (09 §8.2).
  const canPropose = reviewable && proposes;
  const validate = () => {
    if (item === null || !canValidate) {
      return;
    }

    const trimmed = text.trim();
    const validated = item.punch.punchId;
    validation.mutation.mutate(
      { item, comment: trimmed === '' ? null : trimmed },
      {
        // Only the comment of the punch validated: J or K may have opened another one meanwhile, whose comment is being written.
        onSuccess: () => {
          setComment((written) =>
            written.punchId === validated ? { punchId: '', text: '' } : written,
          );
        },
      },
    );
  };
  const move = (step: Step) => {
    const next = neighbourOf(items, selectedId, step);
    const target = items.find((candidate) => candidate.punch.punchId === next);
    if (next === null || target === undefined) {
      return;
    }

    onSelect(next);
    setMoved(
      t(($) => $.page.punchReviews.evidence.moved, {
        position: items.indexOf(target) + 1,
        count: items.length,
        name: target.employee.displayName,
        type: typeText(t, target.punch.type),
        when: whenText(t, target.punch),
      }),
    );
  };

  const propose = () => {
    if (item !== null && canPropose) {
      setProposing(item);
    }
  };

  const onKey = useEffectEvent((event: KeyboardEvent) => {
    const action = shortcutOf(event);
    if (
      action === null ||
      (action === 'validate' && !canValidate) ||
      (action === 'invalidate' && !canPropose)
    ) {
      return;
    }

    event.preventDefault();
    if (action === 'validate') {
      validate();
    } else if (action === 'invalidate') {
      propose();
    } else {
      move(action === 'next' ? 1 : -1);
    }
  });
  useEffect(() => {
    if (!shortcuts) {
      return;
    }

    const listener = (event: KeyboardEvent) => {
      onKey(event);
    };
    document.addEventListener('keydown', listener);
    return () => {
      document.removeEventListener('keydown', listener);
    };
  }, [shortcuts]);

  // The result of the last validation, whichever punch is open: J or K may have opened another one before it arrived, and a failure must not go unsaid
  // (09 §2.5). Its text names the folio of the punch it is about.
  const outcome = validation.outcome;

  return (
    <section
      aria-labelledby={headingId}
      className="flex min-w-0 flex-col gap-4 rounded-card border border-border p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.punchReviews.evidence.heading)}
      </h2>
      <ShortcutsSwitch enabled={shortcuts} onChange={onShortcutsChange} proposes={proposes} />
      <p
        aria-label={t(($) => $.page.punchReviews.evidence.movedLabel)}
        className="sr-only"
        role="status"
      >
        {moved}
      </p>
      {item === null ? (
        <p className="text-muted-foreground">{t(($) => $.page.punchReviews.evidence.pick)}</p>
      ) : (
        <>
          <h3 className="flex flex-col text-title font-semibold" ref={titleRef} tabIndex={-1}>
            <span>{item.employee.displayName}</span>{' '}
            <span className="text-body font-normal tabular-nums">
              {t(($) => $.page.punchReviews.evidence.subtitle, {
                type: typeText(t, item.punch.type),
                when: whenText(t, item.punch),
              })}
            </span>
          </h3>
          <p className="text-note text-muted-foreground">
            {t(($) => $.page.punchReviews.evidence.position, {
              position: position + 1,
              count: items.length,
            })}
          </p>
          <Evidence detail={detail} item={item} readsDetail={readsDetail} status={statusOf(item)} />
          {resolves || proposes ? (
            <div className="flex flex-col gap-3 border-t border-border pt-4">
              {resolves && (canValidate || validation.mutation.isPending) ? (
                <FormField
                  description={t(($) => $.page.punchReviews.evidence.actions.commentHelp)}
                  id={commentId}
                  label={t(($) => $.page.punchReviews.evidence.actions.comment)}
                >
                  {(control) => (
                    <textarea
                      {...control}
                      className={cn(controlClasses, 'min-h-20 py-2')}
                      maxLength={COMMENT_LIMIT}
                      onChange={(event) => {
                        setComment({ punchId: item.punch.punchId, text: event.target.value });
                      }}
                      value={text}
                    />
                  )}
                </FormField>
              ) : (
                statusOf(item) !== 'UnderReview' && (
                  <p className="text-muted-foreground">
                    {t(($) => $.page.punchReviews.evidence.actions.settled)}
                  </p>
                )
              )}
              <div className="flex flex-wrap gap-3">
                {resolves && (
                  <Button
                    aria-busy={validation.mutation.isPending}
                    aria-keyshortcuts={shortcuts ? KEYS.validate : undefined}
                    disabled={!canValidate}
                    onClick={validate}
                    type="button"
                  >
                    {validation.mutation.isPending ? (
                      t(($) => $.page.punchReviews.evidence.actions.validating)
                    ) : (
                      <>
                        {t(($) => $.page.punchReviews.evidence.actions.validate)}{' '}
                        <span className="sr-only">
                          {t(($) => $.page.punchReviews.evidence.actions.validateContext, {
                            name: item.employee.displayName,
                          })}
                        </span>
                        {shortcuts && <Key>{KEYS.validate}</Key>}
                      </>
                    )}
                  </Button>
                )}
                {proposes && (
                  <Button
                    aria-keyshortcuts={shortcuts ? KEYS.invalidate : undefined}
                    disabled={!canPropose}
                    onClick={propose}
                    type="button"
                    variant="outline"
                  >
                    {t(($) => $.page.punchReviews.invalidation.propose)}{' '}
                    <span className="sr-only">
                      {t(($) => $.page.punchReviews.invalidation.proposeContext, {
                        name: item.employee.displayName,
                      })}
                    </span>
                    {shortcuts && <Key>{KEYS.invalidate}</Key>}
                  </Button>
                )}
              </div>
            </div>
          ) : (
            <p className="text-note text-muted-foreground">
              {t(($) => $.page.punchReviews.evidence.actions.readOnly)}
            </p>
          )}
        </>
      )}
      <p
        aria-label={t(($) => $.page.punchReviews.evidence.result.label)}
        className="text-body"
        role="status"
      >
        {outcome?.failure === null ? outcome.text : ''}
      </p>
      {outcome?.failure != null && (
        <p className="text-status-danger" role="alert">
          {outcome.text}
          {outcome.supportCode !== null && (
            <span className="block text-note tabular-nums">
              {t(($) => $.state.error.supportCode, { code: outcome.supportCode })}
            </span>
          )}
        </p>
      )}
      {proposes && <InvalidationResult invalidation={invalidation} />}
      <InvalidationDialog
        invalidation={invalidation}
        item={proposing}
        onClose={() => {
          setProposing(null);
        }}
        openCorrection={(detail.data?.openCorrectionId ?? null) !== null}
      />
      <div className="flex flex-wrap gap-3">
        <Button
          aria-keyshortcuts={shortcuts ? KEYS.previous : undefined}
          disabled={neighbourOf(items, selectedId, -1) === null}
          onClick={() => {
            move(-1);
          }}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.punchReviews.evidence.actions.previous)}
          {shortcuts && <Key>{KEYS.previous}</Key>}
        </Button>
        <Button
          aria-keyshortcuts={shortcuts ? KEYS.next : undefined}
          disabled={neighbourOf(items, selectedId, 1) === null}
          onClick={() => {
            move(1);
          }}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.punchReviews.evidence.actions.next)}
          {shortcuts && <Key>{KEYS.next}</Key>}
        </Button>
      </div>
    </section>
  );
}

/** The key of a shortcut next to the word of its button: seen, and not read twice (the button says it with `aria-keyshortcuts`). */
function Key({ children }: { children: ReactNode }) {
  return (
    <kbd
      aria-hidden="true"
      className="rounded-field border border-current px-1.5 font-mono text-note leading-5"
    >
      {children}
    </kbd>
  );
}

/**
 * The switch of the shortcuts (09 UX-071 A11y: "los atajos se anuncian y se pueden desactivar", WCAG 2.1.4). SUPUESTO: on when the page opens, and
 * kept only while it is open: nothing of it is written in the browser (no `localStorage`), and the web has no preference of the person for it yet.
 */
function ShortcutsSwitch({
  enabled,
  onChange,
  proposes,
}: {
  enabled: boolean;
  onChange: (enabled: boolean) => void;
  /** Whether the person proposes corrections (Correction.Propose), so I and "Proponer invalidación" are said too. */
  proposes: boolean;
}) {
  const { t } = useTranslation();
  const id = useId();
  const helpId = useId();
  return (
    <div className="flex flex-col gap-1">
      <div className="flex items-center gap-2">
        <input
          aria-describedby={helpId}
          checked={enabled}
          className="size-5"
          id={id}
          onChange={(event) => {
            onChange(event.target.checked);
          }}
          type="checkbox"
        />
        <label className="text-label font-medium" htmlFor={id}>
          {t(($) => $.page.punchReviews.evidence.shortcuts.toggle)}
        </label>
      </div>
      <p className="text-note text-muted-foreground" id={helpId}>
        {enabled
          ? proposes
            ? t(($) => $.page.punchReviews.evidence.shortcuts.onWithInvalidation)
            : t(($) => $.page.punchReviews.evidence.shortcuts.on)
          : proposes
            ? t(($) => $.page.punchReviews.evidence.shortcuts.offWithInvalidation)
            : t(($) => $.page.punchReviews.evidence.shortcuts.off)}
      </p>
    </div>
  );
}

/** What a validation answered, for the punch it was about. */
interface ValidationOutcome {
  punchId: string;
  text: string;
  failure: ValidationFailure | null;
  supportCode: string | null;
}

/** The texts of each failure of a validation, about the punch named by its folio. */
function failureText(t: Translate, failure: ValidationFailure, folio: string): string {
  switch (failure) {
    case 'notUnderReview':
      return t(($) => $.page.punchReviews.evidence.result.notUnderReview, { folio });
    case 'running':
      return t(($) => $.page.punchReviews.evidence.result.running, { folio });
    case 'ownPunch':
      return t(($) => $.page.punchReviews.evidence.result.ownPunch, { folio });
    case 'forbidden':
      return t(($) => $.page.punchReviews.evidence.result.forbidden, { folio });
    case 'gone':
      return t(($) => $.page.punchReviews.evidence.result.gone, { folio });
    case 'offline':
      return t(($) => $.page.punchReviews.evidence.result.offline, { folio });
    case 'serverError':
      return t(($) => $.page.punchReviews.evidence.result.serverError, { folio });
    case 'failed':
      return t(($) => $.page.punchReviews.evidence.result.failed, { folio });
  }
}

/**
 * "Validar" (07 `POST /punches/{punchId}/validate`, PunchReview.Resolve): `UnderReview → Valid` with an optional comment, once per key (07 §1.4: the
 * same punch and comment sent again after a lost answer keep their key). SUPUESTO: no confirmation for one punch (UX-071 asks for it only for the
 * batch), and nothing to undo it here: the result is said at once with the folio (09 §2.5), and only "reabrir la revisión" of RH (07
 * `POST /punches/{punchId}/reopen-review`, RN-180) takes a punch back under review. A 409 (no longer under review) or a 404 (gone) reads the punch
 * again, so its row and its panel say where it is now; so does an answer that may have been lost after the API validated (no connection, a 5xx:
 * `mayHaveArrived`), which is never said as "not validated", and keeps its key. The reads are never waited for: the mutation ends with the answer, so
 * "Validar" (and V) on the next punch is not held by the reads of the previous one. Used by the page, which stays mounted while the panel comes and
 * goes with the inbox.
 */
export function useValidation(onStatus: (punchId: string, status: string) => void) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const keyFor = useIdempotencyKey();
  const [outcome, setOutcome] = useState<ValidationOutcome | null>(null);
  const mutation = useMutation<
    PunchReviewDecision,
    ApiProblem,
    { item: PunchReviewItem; comment: string | null }
  >({
    mutationFn: ({ item, comment }) => {
      const body = { comment };
      return punchReviewsValidate(
        item.punch.punchId,
        body,
        withIdempotencyKey(keyFor({ punchId: item.punch.punchId, ...body })),
      );
    },
    onMutate: () => {
      setOutcome(null);
    },
    onSuccess: (decision, { item }) => {
      keyFor.reset();
      onStatus(item.punch.punchId, decision.status);
      setOutcome({
        punchId: item.punch.punchId,
        text: t(($) => $.page.punchReviews.evidence.result.validated, {
          folio: item.punch.folio,
          name: item.employee.displayName,
        }),
        failure: null,
        supportCode: null,
      });
      void readAgain(queryClient, item);
    },
    onError: (error, { item }) => {
      const failure = validationFailure(error);
      setOutcome({
        punchId: item.punch.punchId,
        text: failureText(t, failure, item.punch.folio),
        failure,
        supportCode: failure === 'serverError' || failure === 'failed' ? error.supportCode : null,
      });
      if (failure === 'notUnderReview' || failure === 'gone') {
        // Done or gone: the next attempt is another operation.
        keyFor.reset();
      }

      if (failure === 'notUnderReview' || failure === 'gone' || mayHaveArrived(error)) {
        // The punch is read again to show where it is: done, gone, or validated although its answer was lost (then the same body keeps its key). Its
        // row learns its state here, not only from its panel, which J or K may have closed meanwhile.
        void readAgain(queryClient, item).then((status) => {
          if (status !== undefined && status !== item.punch.status) {
            onStatus(item.punch.punchId, status);
          }
        });
      }
    },
  });
  return { mutation, outcome };
}

/** "Validar" and the result of the last validation (see `useValidation`). */
export type Validation = ReturnType<typeof useValidation>;

/** A part of the panel that could not be read: why, the support code of an unexpected failure, and a retry when it may help. */
function PartFailure({ error, onRetry }: { error: ApiProblem; onRetry: () => void }) {
  const { t } = useTranslation();
  if (error.status === 403) {
    return (
      <p className="text-muted-foreground">
        {t(($) => $.page.punchReviews.evidence.unavailable.forbidden)}
      </p>
    );
  }

  return (
    <div className="flex flex-col items-start gap-2">
      <p>
        {error.isNetworkError
          ? t(($) => $.page.punchReviews.evidence.unavailable.offline)
          : t(($) => $.state.error.body)}
      </p>
      {!error.isNetworkError && error.supportCode !== null && (
        <p className="text-note tabular-nums text-muted-foreground">
          {t(($) => $.state.error.supportCode, { code: error.supportCode })}
        </p>
      )}
      <Button onClick={onRetry} type="button" variant="outline">
        {t(($) => $.state.error.retry)}
      </Button>
    </div>
  );
}

/** A part of the panel with its heading. */
function Part({ title, children }: { title: string; children: ReactNode }) {
  const id = useId();
  return (
    <section aria-labelledby={id} className="flex flex-col gap-2">
      <h4 className="text-label font-semibold" id={id}>
        {title}
      </h4>
      {children}
    </section>
  );
}

/**
 * The evidence of the punch open that the API gives whoever reviews it: the facts, why it is under review, the methods, how it arrived, the note of the
 * worker and their last 14 days. The list already gave the facts, the signals and the methods, so they show at once and the detail refreshes them; a
 * person who does not read the punches of others (Punch.View) sees only those, and nothing else is asked for.
 */
function Evidence({
  item,
  detail,
  readsDetail,
  status,
}: {
  item: PunchReviewItem;
  detail: ReturnType<typeof usePunchDetail>;
  readsDetail: boolean;
  status: string;
}) {
  const { t } = useTranslation();
  if (readsDetail && detail.error?.status === 404) {
    return (
      <div className="flex flex-col gap-1 rounded-card border border-border p-4">
        <p className="font-semibold">
          {t(($) => $.page.punchReviews.evidence.unavailable.goneTitle)}
        </p>
        <p className="text-muted-foreground">
          {t(($) => $.page.punchReviews.evidence.unavailable.goneBody)}
        </p>
      </div>
    );
  }

  const punch: PunchSummary = detail.data ?? item.punch;
  const reasons = explainedReasons(
    t,
    detail.data ?? {
      statusReasonCategory: item.punch.statusReasonCategory,
      signals: item.signals,
    },
  );
  return (
    <>
      <dl className="grid grid-cols-[max-content_1fr] gap-x-4 gap-y-2 text-body">
        <dt className="text-muted-foreground">
          {t(($) => $.page.punchReviews.evidence.facts.folio)}
        </dt>
        <dd className="font-mono">{punch.folio}</dd>
        <dt className="text-muted-foreground">
          {t(($) => $.page.punchReviews.evidence.facts.status)}
        </dt>
        <dd className="flex flex-wrap items-center gap-1">
          <PunchStatusBadge status={detail.data?.status ?? status} />
          {detail.data?.isCorrected === true && <StatusBadge size="sm" status="corrected" />}
          {detail.data?.isDisputed === true && <StatusBadge size="sm" status="dispute" />}
          {(detail.data?.openCorrectionId ?? null) !== null && (
            <span className="text-note">
              {t(($) => $.page.punchReviews.evidence.facts.openCorrection)}
            </span>
          )}
        </dd>
        {punch.workSite !== null && (
          <>
            <dt className="text-muted-foreground">
              {t(($) => $.page.punchReviews.evidence.facts.workSite)}
            </dt>
            <dd>{punch.workSite.name}</dd>
          </>
        )}
        {punch.municipality !== null && (
          <>
            <dt className="text-muted-foreground">
              {t(($) => $.page.punchReviews.evidence.facts.municipality)}
            </dt>
            <dd>{punch.municipality}</dd>
          </>
        )}
        <dt className="text-muted-foreground">
          {t(($) => $.page.punchReviews.evidence.facts.risk)}
        </dt>
        <dd>
          <RiskLabel severity={item.maxSeverity} />
        </dd>
      </dl>
      <Part title={t(($) => $.page.punchReviews.evidence.reasons.heading)}>
        {reasons.length === 0 ? (
          <p>{t(($) => $.riskSignal.category.none)}</p>
        ) : (
          <ul className="flex flex-col gap-1">
            {reasons.map((reason, index) => {
              return (
                <li className="flex items-start gap-2" key={index}>
                  <SeverityIcon className="mt-0.5 size-4 shrink-0" severity={reason.severity} />
                  <span>
                    {reason.text}
                    {reason.severity !== null && (
                      <span className="text-muted-foreground">
                        {' · '}
                        {t(($) => $.page.punchReviews.evidence.reasons.severity, {
                          severity: severityText(t, reason.severity),
                        })}
                      </span>
                    )}
                  </span>
                </li>
              );
            })}
          </ul>
        )}
      </Part>
      <Part title={t(($) => $.page.punchReviews.evidence.methods.heading)}>
        {punch.verification.methods.length === 0 ? (
          <p>{t(($) => $.page.punchReviews.evidence.methods.none)}</p>
        ) : (
          <ul className="flex flex-col gap-1">
            {punch.verification.methods.map((result, index) => (
              <li
                className="flex items-start gap-2"
                data-outcome={outcomeOf(result.result)}
                key={index}
              >
                <OutcomeIcon result={result.result} />
                <span>{methodResultText(t, result)}</span>
              </li>
            ))}
          </ul>
        )}
      </Part>
      {!readsDetail ? (
        <p className="text-muted-foreground">
          {t(($) => $.page.punchReviews.evidence.unavailable.noAccess)}
        </p>
      ) : (
        <>
          <Part title={t(($) => $.page.punchReviews.evidence.arrival.heading)}>
            {detail.data !== undefined ? (
              <Arrival detail={detail.data} />
            ) : detail.isError ? (
              <PartFailure
                error={detail.error}
                onRetry={() => {
                  void detail.refetch();
                }}
              />
            ) : (
              <p className="text-muted-foreground">
                {t(($) => $.page.punchReviews.evidence.loading)}
              </p>
            )}
          </Part>
          <Note punch={item.punch} />
          <History item={item} />
        </>
      )}
    </>
  );
}

/** The icon of the result of a method, decorative (its words go next to it): checked, not checked, or undecided. */
function OutcomeIcon({ result }: { result: string }) {
  const outcome = outcomeOf(result);
  const className = 'mt-0.5 size-4 shrink-0';
  return outcome === 'pass' ? (
    <CircleCheck aria-hidden="true" className={className} />
  ) : outcome === 'fail' ? (
    <CircleX aria-hidden="true" className={className} />
  ) : (
    <CircleHelp aria-hidden="true" className={className} />
  );
}

/** How the punch arrived (07 `PunchDetail`): its channel, whether it was captured offline and when the server received it. */
function Arrival({ detail }: { detail: PunchDetail }) {
  const { t } = useTranslation();
  const zone = detail.local.referenceTimeZone;
  return (
    <dl className="grid grid-cols-[max-content_1fr] gap-x-4 gap-y-2 text-body">
      <dt className="text-muted-foreground">
        {t(($) => $.page.punchReviews.evidence.arrival.channel)}
      </dt>
      <dd>{channelText(t, detail.channel)}</dd>
      <dt className="text-muted-foreground">
        {t(($) => $.page.punchReviews.evidence.arrival.connection)}
      </dt>
      <dd>
        {detail.offline
          ? t(($) => $.page.punchReviews.evidence.arrival.offline)
          : t(($) => $.page.punchReviews.evidence.arrival.online)}
      </dd>
      <dt className="text-muted-foreground">
        {t(($) => $.page.punchReviews.evidence.arrival.received)}
      </dt>
      <dd className="tabular-nums">
        {t(($) => $.page.punchReviews.list.dateTime, {
          date: formatDate(detail.receivedAt, zone),
          time: formatTime(detail.receivedAt, zone),
        })}
      </dd>
    </dl>
  );
}

/**
 * The note of the worker on the punch (D30: it never changes the punch), with the day and the time it was written in the zone of reference of the
 * worker. A note whose text the retention already removed says so (07: `text` null; its commitment stays in the chain).
 */
function Note({ punch }: { punch: PunchSummary }) {
  const { t } = useTranslation();
  const notes = usePunchNotes(punch.punchId, true);
  const zone = punch.local.referenceTimeZone;
  return (
    <Part title={t(($) => $.page.punchReviews.evidence.note.heading)}>
      {notes.isPending ? (
        <p className="text-muted-foreground">{t(($) => $.state.loading)}</p>
      ) : notes.isError ? (
        <>
          <p>{t(($) => $.page.punchReviews.evidence.note.failed)}</p>
          <PartFailure
            error={notes.error}
            onRetry={() => {
              void notes.refetch();
            }}
          />
        </>
      ) : notes.data.items.length === 0 ? (
        <p className="text-muted-foreground">{t(($) => $.page.punchReviews.evidence.note.none)}</p>
      ) : (
        <ul className="flex flex-col gap-3">
          {notes.data.items.map((note) => (
            <li key={note.annotationId}>
              <figure className="flex flex-col gap-1">
                <blockquote className="whitespace-pre-wrap border-l-2 border-border pl-3">
                  {note.text ?? (
                    <span className="text-muted-foreground">
                      {t(($) => $.page.punchReviews.evidence.note.removed)}
                    </span>
                  )}
                </blockquote>
                <figcaption className="text-note text-muted-foreground tabular-nums">
                  {t(($) => $.page.punchReviews.evidence.note.written, {
                    date: formatDate(note.recordedAt, zone),
                    time: formatTime(note.recordedAt, zone),
                  })}
                </figcaption>
              </figure>
            </li>
          ))}
        </ul>
      )}
    </Part>
  );
}

/**
 * The mini history of UX-071 ("mini historial de 14 días (patrón de horas y estados)"): how many of the punches of the worker in those days are in each
 * state, and each day with its punches, the times in the zone of reference (an estimate says so, RN-007) and the punch open marked. The days unfold on
 * demand, so the actions stay close (09 §8.10: carga cognitiva).
 */
function History({ item }: { item: PunchReviewItem }) {
  const { t } = useTranslation();
  const range = historyRange(item.punch);
  const history = usePunchHistory(item.employee.employeeId, range, true);
  const from = formatLocalDate(range.from);
  const to = formatLocalDate(range.to);
  const loading = history.query.isPending || history.query.hasNextPage;
  return (
    <Part title={t(($) => $.page.punchReviews.evidence.history.heading)}>
      {history.query.isError ? (
        <>
          <p>{t(($) => $.page.punchReviews.evidence.history.failed)}</p>
          <PartFailure
            error={history.query.error}
            onRetry={() => {
              void history.query.refetch();
            }}
          />
        </>
      ) : loading ? (
        <p className="text-muted-foreground">
          {t(($) => $.page.punchReviews.evidence.history.loading)}
        </p>
      ) : (
        <>
          <p>
            {t(($) => $.page.punchReviews.evidence.history.range, { from, to })}{' '}
            {summary(t, history.items)}
          </p>
          <details className="rounded-card border border-border">
            <summary className="min-h-touch cursor-pointer px-3 py-2 font-medium">
              {t(($) => $.page.punchReviews.evidence.history.show)}
            </summary>
            <HistoryTable
              current={item.punch.punchId}
              from={from}
              name={item.employee.displayName}
              punches={history.items}
              range={range}
              to={to}
            />
          </details>
        </>
      )}
    </Part>
  );
}

/** "6 válidos · 1 en revisión": the states of the history, only those with some punch; "sin registros." with none. */
function summary(t: Translate, punches: readonly PunchSummary[]): string {
  const counts = statusCounts(punches);
  const parts = HISTORY_STATUSES.filter((status) => counts[status] > 0).map((status) => {
    const count = counts[status];
    switch (status) {
      case 'Valid':
        return t(($) => $.page.punchReviews.evidence.history.valid, { count });
      case 'UnderReview':
        return t(($) => $.page.punchReviews.evidence.history.underReview, { count });
      case 'Invalidated':
        return t(($) => $.page.punchReviews.evidence.history.invalidated, { count });
    }
  });
  return parts.length === 0
    ? t(($) => $.page.punchReviews.evidence.history.none)
    : `${parts.join(' · ')}.`;
}

/** The days of the history in a table with headers (09 §8.2): the day heads its row, then its punches with their time and state. */
function HistoryTable({
  punches,
  range,
  current,
  name,
  from,
  to,
}: {
  punches: readonly PunchSummary[];
  range: { from: string; to: string };
  current: string;
  name: string;
  from: string;
  to: string;
}) {
  const { t } = useTranslation();
  return (
    <div className="overflow-auto border-t border-border">
      <table className="w-full border-collapse text-body-dense">
        <caption className="sr-only">
          {t(($) => $.page.punchReviews.evidence.history.caption, { name, from, to })}
        </caption>
        <thead className="bg-muted">
          <tr>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.punchReviews.evidence.history.day)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.punchReviews.evidence.history.punches)}
            </th>
          </tr>
        </thead>
        <tbody>
          {historyDays(range, punches).map(({ day, punches: ofDay }) => (
            <tr className="border-t border-border align-top" key={day}>
              <th className="px-3 py-2 text-left font-normal tabular-nums" scope="row">
                {t(($) => $.page.punchReviews.evidence.history.dayName, {
                  weekday: weekdayText(t, day),
                  date: formatLocalDate(day),
                })}
              </th>
              <td className="px-3 py-2">
                {ofDay.length === 0 ? (
                  <span className="text-muted-foreground">
                    {t(($) => $.page.punchReviews.evidence.history.empty)}
                  </span>
                ) : (
                  <ul className="flex flex-col gap-1">
                    {ofDay.map((punch) => (
                      <li
                        className={cn(
                          'flex flex-wrap items-center gap-2',
                          punch.punchId === current && 'font-semibold',
                        )}
                        key={punch.punchId}
                      >
                        <span className="tabular-nums">
                          {t(($) => $.page.punchReviews.evidence.history.punch, {
                            type: typeText(t, punch.type),
                            time: timeText(t, punch),
                          })}
                        </span>
                        <PunchStatusBadge status={punch.status} />
                        {punch.punchId === current && (
                          <span className="text-note">
                            {t(($) => $.page.punchReviews.evidence.history.current)}
                          </span>
                        )}
                      </li>
                    ))}
                  </ul>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
