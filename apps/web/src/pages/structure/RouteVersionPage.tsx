import {
  approvalRoutesCreateVersion,
  getApprovalRoutesListQueryKey,
  type ApiProblem,
  type ApprovalRouteVersionDraft,
  type ApprovalRouteView,
} from '@jornada/api-client';
import { Button, ErrorState, FormErrorSummary } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { mayHaveArrived } from '../../app/idempotency';
import { ReauthNotice } from '../network/ReauthNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { Messages } from '../schedules/NewSchedulePage';
import { isSubjectKind } from './delegation';
import {
  EscalationFields,
  FIELDS,
  LevelFields,
  TextField,
  focusFirst,
  ids,
  issuesOf,
  placeErrors,
  refreshPeopleAfter,
  useRecheckUser,
  type Field,
} from './RouteEditorPage';
import {
  ROUTES,
  kindLabel,
  lastOfSeries,
  useAllRoutes,
  useScopeLabel,
  validityLabel,
} from './route';
import { readSeries, useFrozenAttempt, type FrozenAttempt, type SeriesKey } from './routeAttempt';
import {
  canonical,
  emptyValues,
  escalationOf,
  levelsOf,
  type RouteSaved,
  type RouteValues,
} from './routeDraft';
import { hasSpecificUser, keptUserOf, preloadOf, usePeople, type Blocked } from './routePeople';

/**
 * Why the API did not write it (07: 401; 403; 404 of the route or of a user; 412 the etag changed; 409 `InvalidStateTransition`, a later version
 * exists, and `EffectiveDateConflict`, the first day; no answer or a 5xx, which may have written it). A 400 with its fields goes to the fields.
 */
type Refusal =
  | 'session'
  | 'forbidden'
  | 'notFound'
  | 'stale'
  | 'replaced'
  | 'dateConflict'
  | 'fields'
  | 'reloadFailed'
  | 'other';

function refusalOf(error: ApiProblem): Refusal | 'uncertain' {
  if (error.status === 401 || error.status === 403 || error.status === 404) {
    return error.status === 401 ? 'session' : error.status === 403 ? 'forbidden' : 'notFound';
  }

  if (mayHaveArrived(error)) {
    return 'uncertain';
  }

  return error.status === 412
    ? 'stale'
    : error.code === 'InvalidStateTransition'
      ? 'replaced'
      : error.code === 'EffectiveDateConflict'
        ? 'dateConflict'
        : 'other';
}

/**
 * What reading the series again said about an intent whose answer is uncertain (`PA-F2-004-70` (a)): not there yet (it may still be on its way), the
 * reading failed or was incomplete, or another version follows the one it replaced. An equivalent one ends it at the list.
 */
type Check = 'notYet' | 'checkFailed' | 'different' | 'earlierSaved';
type Outcome = Check | 'equivalent' | 'equivalentLater';

/**
 * One intent, frozen in memory when it is sent (`PA-F2-004-70` (a), comment 8255711139 of #602): the epoch, the version it replaces (id, number and
 * etag), its series and the body, with its first day. It is never sent again: no blind retry, no other etag, no other day.
 */
interface Intent extends FrozenAttempt {
  predecessor: { id: string; version: number; etag: string };
  series: SeriesKey;
  draft: ApprovalRouteVersionDraft;
}

/**
 * Whether the series holds the intent (`PA-F2-004-70` (a)): the version it replaced, with its number, closed on the first day sent, and its immediate
 * successor from that day with the same levels and escalation. It never says who wrote it; a later version is said.
 */
function judge(series: readonly ApprovalRouteView[], intent: Intent): Outcome {
  // A reading without the version it replaced, with it under another number, or with it closed and no successor proves nothing: it is incomplete or
  // inconsistent (a scope revoked, a partial paging), never a conflict, which only an immediate successor that differs proves (recommendation of
  // the authorized assistant of Eduardo, comment 8265059810 of #604).
  const replaced = series.find((one) => one.id === intent.predecessor.id);
  if (replaced === undefined || Number(replaced.version) !== intent.predecessor.version) {
    return 'checkFailed';
  }

  const next = series.find((one) => Number(one.version) === intent.predecessor.version + 1);
  if (next === undefined) {
    return replaced.validTo === null ? 'notYet' : 'checkFailed';
  }

  const same =
    replaced.validTo === intent.draft.validFrom &&
    next.validFrom === intent.draft.validFrom &&
    canonical(next.levels) === canonical(intent.draft.levels) &&
    canonical(next.escalation) === canonical(intent.draft.escalation);
  if (!same) {
    return 'different';
  }

  return series.some((one) => Number(one.version) > Number(next.version))
    ? 'equivalentLater'
    : 'equivalent';
}

/** Whether the intent stays open with "Revisar otra vez": its answer is still unknown. */
const unknown = (refusal: Refusal | Check) => refusal === 'notYet' || refusal === 'checkFailed';
/** Whether the version read is no longer the last one: only "Recargar" follows, with the form locked. */
const outdated = (refusal: Refusal | Check) =>
  refusal === 'stale' ||
  refusal === 'replaced' ||
  refusal === 'different' ||
  refusal === 'earlierSaved';

/**
 * What a 200 says of the intent (recommendation of the authorized assistant of Eduardo, comment 8263284424 of #604): its expected successor (another
 * id, the next number, the same series, day and body) is saved; the version it replaced, with the same day and body, is `SaveAsync` repeating the last
 * version without writing anything; any other shape is not taken as written, and the series is read for the frozen intent.
 */
function answerOf(view: ApprovalRouteView, intent: Intent): 'saved' | 'unchanged' | 'check' {
  const same =
    view.subjectKind === intent.series.subjectKind &&
    view.scopeType === intent.series.scopeType &&
    view.scopeId === intent.series.scopeId &&
    view.validFrom === intent.draft.validFrom &&
    canonical(view.levels) === canonical(intent.draft.levels) &&
    canonical(view.escalation) === canonical(intent.draft.escalation);
  if (!same) {
    return 'check';
  }

  if (view.id === intent.predecessor.id) {
    return Number(view.version) === intent.predecessor.version ? 'unchanged' : 'check';
  }

  return Number(view.version) === intent.predecessor.version + 1 ? 'saved' : 'check';
}

/**
 * UX-094, "Rutas", the next version of a route (RF-ADM-009, RN-200, RN-203; BLK-F2-004 part 4k-2b; 07: PUT /approval-routes/{routeId} with
 * Policy.Configure and If-Match). The kind and the scope are those of the series; the form starts with the levels and the escalation of its last version
 * (`lastOfSeries`) and an empty first day, which the API decides. The etag of that version goes in `If-Match`.
 *
 * Each send is one frozen intent (`PA-F2-004-70` (a), comment 8255711139 of #602) and one `PUT`, never repeated: after no answer or a 5xx, the page
 * reads the whole series again (`judge`); an equivalent version ends it at the list, anything else says that the answer is unknown or that the route
 * changed, and only "Revisar otra vez" or "Recargar" follow. A 409 or 412 after an uncertain intent reads the series for that intent. A new intent goes
 * only after "Recargar", with the etag read then. The close is the one of part 4k-2 (comment 8256380351 of #602).
 */
export function RouteVersionPage() {
  const { routeId = '' } = useParams();
  // One editor per route (comment 8263284424 of #604): from one `:routeId` to another, React Router keeps the page, so the key mounts a new editor, with
  // its own base, form, uncertain intent and phase; the one left counts as unmounted, and its late answers say nothing and navigate nowhere.
  return <RouteVersionEditor key={routeId} routeId={routeId} />;
}

function RouteVersionEditor({ routeId }: { routeId: string }) {
  const { t } = useTranslation();
  const headingId = useId();
  const queryClient = useQueryClient();
  const { query, items } = useAllRoutes();
  const { epoch, attempt, phaseRef, isCurrent, isLive, open, end, leave } =
    useFrozenAttempt<Intent>();
  // The version this page replaces, fixed once read whole, so a reading in the background never changes it under the person; "Recargar" reads it again.
  const [base, setBase] = useState<ApprovalRouteView | null>(null);
  const [refused, setRefused] = useState<{
    refusal: Refusal | Check;
    supportCode: string | null;
    // A definite refusal of a new intent while the one before is still uncertain: it is said too, never hidden.
    earlierUncertain?: boolean;
  } | null>(null);
  const [checking, setChecking] = useState(false);
  // What "Recargar" learnt of the uncertain intent before, said neutral without locking (findings 5112324302 and 5112552423 of the review of #604):
  // an equivalent exists (without saying who wrote it), another version follows the one it replaced (so it was not written), or still not there.
  const [earlierAfterReload, setEarlierAfterReload] = useState<
    'found' | 'gone' | 'uncertain' | null
  >(null);
  const [general, setGeneral] = useState<string[]>([]);
  const resultRef = useRef<HTMLParagraphElement>(null);
  // The last intent of this page whose answer was uncertain and is not known yet: a later 409 or 412 reads the series for it.
  const uncertainIntent = useRef<Intent | null>(null);
  const whole = query.isSuccess && !query.hasNextPage && !query.isFetching;
  const latest = whole ? lastOfSeries(items, routeId) : undefined;
  if (base === null && latest) {
    setBase(latest);
  }

  // The people are read once a version with a `SpecificUser` level is read, or one is chosen, and only with `Role.Manage` (part 4k-2c).
  const [wantsPeople, setWantsPeople] = useState(false);
  const people = usePeople(wantsPeople);
  if (!wantsPeople && base !== null && hasSpecificUser(base)) {
    setWantsPeople(true);
  }

  // The values of a version are taken once, when it may be written back as it is (`preloadOf`, `SUPUESTO` 251), and kept for that version: reading the
  // people again (after a 404) never resets what the person is writing. "Recargar" reads another version and the form starts again from it.
  const decision = base === null ? null : preloadOf(base, people);
  const [preloaded, setPreloaded] = useState<{
    base: ApprovalRouteView;
    values: RouteValues;
  } | null>(null);
  if (
    base !== null &&
    preloaded?.base !== base &&
    decision !== null &&
    typeof decision !== 'string'
  ) {
    setPreloaded({ base, values: decision });
  }

  const editable = preloaded !== null && preloaded.base === base ? preloaded.values : null;
  // The user the version kept, which goes again as it is even when its name is shared (comment 8268320770 of #605); a new choice must be unique.
  const kept = keptUserOf(editable);
  const blocked: Blocked | null =
    editable === null && typeof decision === 'string' ? decision : null;
  const form = useForm<RouteValues>({
    mode: 'onTouched',
    defaultValues: emptyValues,
    shouldFocusError: false,
    resolver: (values) => {
      const errors = issuesOf(t, values, people, kept);
      return Object.keys(errors).length === 0 ? { values, errors: {} } : { values: {}, errors };
    },
  });
  const values = useWatch({ control: form.control }) as RouteValues;
  if (!wantsPeople && values.optionalAssignee === 'SpecificUser') {
    setWantsPeople(true);
  }

  useRecheckUser(form, people);
  useEffect(() => {
    if (editable !== null) {
      form.reset(editable);
    }
  }, [editable, form]);
  const targets = useMemo(
    () => (base === null ? [] : [{ targetType: base.scopeType, targetId: base.scopeId }]),
    [base],
  );
  const scopeLabel = useScopeLabel(targets);

  /** Reads the series for `intent` while `owner` is the attempt of now; an equivalent version ends it at the list, anything else keeps it locked. */
  const check = async (intent: Intent, owner: Intent, ownRefusal?: Refusal) => {
    if (phaseRef.current !== 'idle') {
      return;
    }

    phaseRef.current = 'checking';
    setRefused(null);
    setChecking(true);
    resultRef.current?.focus();
    let outcome: Outcome;
    try {
      const series = await readSeries(intent.series, () => isCurrent(owner));
      if (series === null) {
        return;
      }

      outcome = judge(series, intent);
    } catch {
      // A page that failed (a 403, a 5xx, no network): the series read is incomplete, so nothing is said of the intent.
      outcome = 'checkFailed';
    }

    if (!isCurrent(owner)) {
      return;
    }

    setChecking(false);
    if (outcome === 'equivalent' || outcome === 'equivalentLater') {
      uncertainIntent.current = null;
      // An equivalent of the intent before says nothing of a new one with another body: that one was refused, and is not said as saved.
      if (intent === owner || canonical(intent.draft) === canonical(owner.draft)) {
        await leave(owner, outcome satisfies RouteSaved);
        return;
      }

      outcome = 'earlierSaved';
    }

    if (outcome === 'different') {
      uncertainIntent.current = null;
    }

    if (intent !== owner && outcome !== 'earlierSaved') {
      // The intent before, read for a new one that got a 412 or a later version: the new one was refused for sure, and is said so (its own refusal);
      // the one before is said uncertain while it still is (finding 5112552423 of the review of #604), never as if it were the new one.
      phaseRef.current = 'idle';
      setRefused({
        refusal: ownRefusal ?? 'stale',
        supportCode: null,
        earlierUncertain: uncertainIntent.current !== null,
      });
      return;
    }

    phaseRef.current = 'idle';
    setRefused({ refusal: outcome, supportCode: null });
  };

  const save = useMutation<ApprovalRouteView, ApiProblem, Intent>({
    mutationFn: (one) =>
      approvalRoutesCreateVersion(one.predecessor.id, one.draft, {
        headers: { 'If-Match': one.predecessor.etag },
      }),
    onSuccess: async (view, one) => {
      if (!isCurrent(one)) {
        return;
      }

      const said = answerOf(view, one);
      if (said === 'check') {
        // Never retried: the series says whether it was written.
        phaseRef.current = 'idle';
        uncertainIntent.current = one;
        await check(one, one);
        return;
      }

      await leave(one, said);
    },
    onError: async (error, one) => {
      if (!isCurrent(one)) {
        return;
      }

      const refusal = refusalOf(error);
      phaseRef.current = 'idle';
      const earlier = uncertainIntent.current;
      if (refusal === 'uncertain') {
        uncertainIntent.current = one;
        await check(one, one);
        return;
      }

      // Only a 412 or a later version (409 `InvalidStateTransition`) may mean the uncertain intent went through; a definite refusal of this one (409
      // `EffectiveDateConflict`, a 400) says nothing of it and is said as it is (finding MAJOR 5112038535 of the review of #604). The uncertain intent is
      // kept until a reading resolves it, so a later 412 still reconciles it.
      if (earlier !== null && (refusal === 'stale' || refusal === 'replaced')) {
        await check(earlier, one, refusal);
        return;
      }

      if (!outdated(refusal)) {
        end();
      }

      refreshPeopleAfter(error, one.draft.levels, people);
      if (error.status === 400 && placeErrors(form, error, one.series.subjectKind, setGeneral)) {
        // The errors go under their fields, with the focus on the first; an uncertain intent before is still said, with "Recargar" (finding 5112220832
        // of the review of #604).
        if (earlier !== null) {
          setRefused({ refusal: 'fields', supportCode: null, earlierUncertain: true });
        }

        return;
      }

      setRefused({
        refusal,
        supportCode: refusal === 'other' ? error.supportCode : null,
        earlierUncertain: earlier !== null,
      });
      resultRef.current?.focus();
    },
  });

  /** Sends a new intent: only when none is open and the version it replaces is the one read now. */
  const begin = (chosen: RouteValues) => {
    if (phaseRef.current !== 'idle' || base === null || !isSubjectKind(chosen.subjectKind)) {
      return;
    }

    const replaced = base;
    const kind = chosen.subjectKind;
    const one = open((epoch) => ({
      id: Date.now() + Math.random(),
      epoch,
      predecessor: {
        id: replaced.id,
        version: Number(replaced.version),
        etag: replaced.etag,
      },
      series: {
        subjectKind: replaced.subjectKind,
        scopeType: replaced.scopeType,
        scopeId: replaced.scopeId,
      },
      draft: {
        validFrom: chosen.validFrom,
        levels: levelsOf(kind, chosen),
        escalation: escalationOf(kind, chosen),
      },
    }));
    if (one === null) {
      return;
    }

    phaseRef.current = 'sending';
    setRefused(null);
    setEarlierAfterReload(null);
    setGeneral([]);
    resultRef.current?.focus();
    save.mutate(one);
  };

  /** Reads the routes again and starts over from the last version read now, with its etag: the intent of before ends here (it is never resent). */
  const reload = async () => {
    const one = attempt;
    const started = epoch;
    if (phaseRef.current !== 'idle') {
      return;
    }

    phaseRef.current = 'reloading';
    setRefused(null);
    resultRef.current?.focus();
    // After a definite refusal there is no intent open: the page and its epoch are checked instead.
    const alive = () => (one === null ? isLive(started) : isCurrent(one));
    await queryClient.invalidateQueries({ queryKey: getApprovalRoutesListQueryKey() });
    if (!alive()) {
      return;
    }

    // One complete reading for both (finding 5112441091 of the review of #604 and recommendation of the authorized assistant of Eduardo, comment
    // 8264469602 of #604): the exact series read now gives, in one step, the new base (its last version: id, number, etag and body) and the judgement
    // of the uncertain intent before (finding 5112324302): an equivalent version, or another one after the version it replaced (which it can no longer
    // follow), forgets it; not there yet keeps it. A page that failed keeps the intent and the base as they were, and promises no new base; the list
    // invalidated above is the cache of the list alone and never sets the form.
    const earlier = uncertainIntent.current;
    const key: SeriesKey | null =
      earlier?.series ??
      (base === null
        ? null
        : { subjectKind: base.subjectKind, scopeType: base.scopeType, scopeId: base.scopeId });
    let fresh: ApprovalRouteView | null = null;
    let learnt: 'found' | 'gone' | 'uncertain' | null = null;
    if (key !== null) {
      try {
        const series = await readSeries(key, alive);
        if (series === null) {
          return;
        }

        fresh = series.reduce<ApprovalRouteView | null>(
          (last, version) =>
            last === null || Number(version.version) > Number(last.version) ? version : last,
          null,
        );
        const outcome = earlier === null ? null : judge(series, earlier);
        // The reading and the base are checked before anything of the intent is forgotten (comment 8265059810 of #604): a series without the version
        // the page had, or one that concludes nothing of the intent, is taken as incomplete.
        if (
          (base !== null && !series.some((one) => one.id === base.id)) ||
          outcome === 'checkFailed'
        ) {
          fresh = null;
        }

        if (earlier !== null && fresh !== null && outcome !== null) {
          learnt =
            outcome === 'equivalent' || outcome === 'equivalentLater'
              ? 'found'
              : outcome === 'different'
                ? 'gone'
                : 'uncertain';
          if (learnt !== 'uncertain') {
            uncertainIntent.current = null;
          }
        }
      } catch {
        fresh = null;
      }

      if (!alive()) {
        return;
      }
    }

    if (fresh === null) {
      // Incomplete: nothing changes; "Recargar" may be tried again.
      phaseRef.current = 'idle';
      setRefused({
        refusal: 'reloadFailed',
        supportCode: null,
        earlierUncertain: uncertainIntent.current !== null,
      });
      return;
    }

    setBase(fresh);
    setEarlierAfterReload(learnt);
    end();
  };

  const locked = attempt !== null;
  const errors = form.formState.errors as Partial<Record<Field, { message?: string }>>;
  const errorOf = (field: Field) => errors[field]?.message;
  const summary =
    form.formState.submitCount > 0
      ? FIELDS.flatMap((field) => {
          const message = errorOf(field);
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];
  const kind = isSubjectKind(values.subjectKind) ? values.subjectKind : null;

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.structure.routes.nextVersion.title)}
      </h1>
      {base === null && query.isPending && <LoadingRows />}
      {base === null && query.isError && (
        <ErrorState onRetry={() => void query.refetch()} supportCode={query.error.supportCode} />
      )}
      {base === null && latest === null && (
        <p role="alert">{t(($) => $.page.structure.routes.nextVersion.missing)}</p>
      )}
      {base !== null && (
        <>
          <p className="font-medium">
            {t(($) => $.page.structure.routes.list.series, {
              kind: kindLabel(t, base.subjectKind),
              scope: scopeLabel({ targetType: base.scopeType, targetId: base.scopeId }),
            })}
          </p>
          <p className="max-w-prose text-muted-foreground">
            {t(($) => $.page.structure.routes.nextVersion.intro, {
              version: String(base.version),
              validity: validityLabel(t, base),
            })}
          </p>
        </>
      )}
      {blocked === 'reading' && (
        <p className="text-muted-foreground" role="status">
          {t(($) => $.page.structure.routes.nextVersion.blocked.reading)}
        </p>
      )}
      {blocked !== null && blocked !== 'reading' && (
        // Nothing of the version is rewritten (`SUPUESTO` 251): the form is not offered, and the page says why without naming the user nor its id.
        <div
          className="flex max-w-prose flex-col gap-3 rounded-card border border-border p-4"
          role="alert"
        >
          <p>{t(($) => $.page.structure.routes.nextVersion.blocked[blocked])}</p>
          {(blocked === 'peopleFailed' || blocked === 'peopleUnavailable') && (
            <div>
              <Button onClick={people.refresh} type="button" variant="outline">
                {t(($) => $.page.structure.routes.editor.people.retry)}
              </Button>
            </div>
          )}
        </div>
      )}
      {/* Only with the form: a version that is not offered (`blocked`) has no fields to link to. */}
      <FormErrorSummary errors={editable === null ? [] : summary} />
      {base !== null && editable !== null && kind !== null && (
        <form
          className="flex flex-col gap-6"
          noValidate
          onSubmit={(event) =>
            void form.handleSubmit(begin, (invalid) => {
              focusFirst(Object.keys(invalid) as Field[]);
            })(event)
          }
        >
          {/* Locked while an intent is open or the version read is no longer the last: only "Recargar" unlocks it then. */}
          <fieldset className="flex flex-col gap-6" disabled={locked}>
            <TextField
              description={t(($) => $.page.structure.routes.nextVersion.validFromHelp)}
              error={errorOf('validFrom')}
              form={form}
              label={t(($) => $.page.structure.routes.editor.validFrom)}
              name="validFrom"
              type="date"
            />
            <LevelFields
              errorOf={errorOf}
              form={form}
              kept={kept}
              kind={kind}
              people={people}
              values={values}
            />
            <EscalationFields errorOf={errorOf} form={form} kind={kind} />
            <Messages messages={general} />
            <div>
              <Button aria-busy={save.isPending} type="submit">
                {t(($) => $.page.structure.routes.nextVersion.submit)}
              </Button>
            </div>
          </fieldset>
        </form>
      )}
      <div>
        <Button asChild variant="outline">
          <Link to={ROUTES}>{t(($) => $.page.structure.routes.editor.cancel)}</Link>
        </Button>
      </div>
      <p
        aria-label={t(($) => $.page.structure.routes.nextVersion.resultLabel)}
        className="max-w-prose"
        ref={resultRef}
        role="status"
        tabIndex={-1}
      >
        {save.isPending
          ? t(($) => $.page.structure.routes.nextVersion.sending)
          : checking
            ? t(($) => $.page.structure.routes.nextVersion.checking)
            : earlierAfterReload === 'found'
              ? t(($) => $.page.structure.routes.nextVersion.earlierFound)
              : earlierAfterReload === 'gone'
                ? t(($) => $.page.structure.routes.nextVersion.earlierGone)
                : earlierAfterReload === 'uncertain'
                  ? t(($) => $.page.structure.routes.nextVersion.earlierStillUncertain)
                  : ''}
      </p>
      {earlierAfterReload === 'uncertain' && refused === null && !save.isPending && (
        // The notice asks to read the route again: its button is here, without locking the form (finding 5112724228 of the review of #604). Only
        // "Recargar", which takes the base and the judgement from one reading; a check alone would judge against a base it does not refresh.
        <div>
          <Button onClick={() => void reload()} type="button" variant="outline">
            {t(($) => $.page.structure.routes.nextVersion.reload)}
          </Button>
        </div>
      )}
      {refused?.refusal === 'session' && (
        <div className="rounded-card border border-border p-4">
          <ReauthNotice
            expired
            sessionEnded
            texts={{
              title: t(($) => $.page.structure.delegations.session.title),
              body: t(($) => $.page.structure.delegations.session.body),
              expired: t(($) => $.page.structure.delegations.session.body),
              action: t(($) => $.page.structure.delegations.session.action),
            }}
          />
        </div>
      )}
      {refused !== null && refused.refusal !== 'session' && (
        <div
          className="flex max-w-prose flex-col gap-3 rounded-card border border-destructive p-4"
          role="alert"
        >
          <p>
            {t(
              ($) =>
                $.page.structure.routes.nextVersion.refused[
                  refused.refusal as Exclude<Refusal | Check, 'session'>
                ],
            )}
            {refused.supportCode !== null && (
              <span className="block text-note tabular-nums">
                {t(($) => $.state.error.supportCode, { code: refused.supportCode })}
              </span>
            )}
          </p>
          {refused.earlierUncertain === true && (
            <p>{t(($) => $.page.structure.routes.nextVersion.earlierUncertain)}</p>
          )}
          {/* A first day refused may also be another version saved at the same time (the collision of `SaveAsync`): "Recargar" is the way out. */}
          {((attempt !== null && (unknown(refused.refusal) || outdated(refused.refusal))) ||
            refused.refusal === 'dateConflict' ||
            refused.refusal === 'reloadFailed' ||
            refused.earlierUncertain === true) && (
            <div className="flex flex-wrap gap-2">
              {attempt !== null && unknown(refused.refusal) && (
                <Button
                  onClick={() => {
                    const earlier = uncertainIntent.current ?? attempt;
                    void check(earlier, attempt);
                  }}
                  type="button"
                  variant="outline"
                >
                  {t(($) => $.page.structure.routes.nextVersion.checkAgain)}
                </Button>
              )}
              <Button onClick={() => void reload()} type="button" variant="outline">
                {t(($) => $.page.structure.routes.nextVersion.reload)}
              </Button>
            </div>
          )}
        </div>
      )}
    </section>
  );
}
