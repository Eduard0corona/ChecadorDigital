import {
  approvalRoutesCreate,
  type ApiProblem,
  type ApprovalRouteDraft,
  type ApprovalRouteView,
} from '@jornada/api-client';
import { Button, ErrorState, FormErrorSummary, FormField, controlClasses } from '@jornada/ui-web';
import { useMutation } from '@tanstack/react-query';
import { useEffect, useId, useRef, useState } from 'react';
import { useForm, useWatch, type UseFormReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { mayHaveArrived, sameKeyConflict, withIdempotencyKey } from '../../app/idempotency';
import { ReauthNotice } from '../network/ReauthNotice';
import { Messages } from '../schedules/NewSchedulePage';
import { levelLabel, useStructureChoices } from '../schedules/targets';
import { SUBJECT_KINDS, isSubjectKind, type SubjectKind } from './delegation';
import { ROUTES, assigneeLabel, kindLabel } from './route';
import {
  DESTINATIONS,
  MAX_ESCALATIONS,
  SCOPES,
  emptyValues,
  escalationOf,
  factOf,
  hasLead,
  levelsOf,
  mandatoryCount,
  mandatoryOf,
  noticeOnly,
  optionalOf,
  canonical,
  routeIssues,
  type RouteValues,
} from './routeDraft';
import { readSeries, useFrozenAttempt, type FrozenAttempt } from './routeAttempt';
import { nameKey, personOf, usePeople, type People } from './routePeople';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The value of the disabled choice of a shared name: never an id, so it is never sent (`issuesOf`). */
const HOMONYM = 'homonimo:';

/** The ids of the controls, which the summary of errors links to. */
export const ids = {
  subjectKind: 'ruta-editor-tipo',
  scopeType: 'ruta-editor-alcance',
  scopeId: 'ruta-editor-alcance-id',
  validFrom: 'ruta-editor-desde',
  levels: 'ruta-editor-niveles',
  optionalAssignee: 'ruta-editor-opcional',
  optionalUserId: 'ruta-editor-persona',
  threshold: 'ruta-editor-umbral',
  escalation: 'ruta-editor-escalamiento',
  window: 'ruta-editor-plazo',
  clock: 'ruta-editor-reloj',
  destinations: 'ruta-editor-destinos',
  lead: 'ruta-editor-anticipacion',
} as const;

/** The fields that may carry an error, in the order of the page: the summary lists them so, and the focus goes to the first. */
export const FIELDS = Object.keys(ids) as (keyof typeof ids)[];
export type Field = (typeof FIELDS)[number];

/** The fields of the paths of the body that are not of a level (07 §1.3: `errors` by the paths of the body). */
const PATHS: Partial<Record<string, Field>> = {
  subjectKind: 'subjectKind',
  scopeType: 'scopeType',
  scopeId: 'scopeId',
  validFrom: 'validFrom',
  levels: 'levels',
  'escalation.window': 'window',
  'escalation.clock': 'clock',
  'escalation.destinations': 'destinations',
  'escalation.leadBeforeStart': 'lead',
};

/** The field of an error of the API: a path of the optional level (`levels[1].when`) goes to its control, and any other of a level to the levels. */
function fieldOf(path: string, optionalIndex: number): Field | null {
  const level = /^levels\[(\d+)\](?:\.(\w+))?$/.exec(path);
  if (level !== null) {
    return Number(level[1]) !== optionalIndex
      ? 'levels'
      : level[2] === 'when'
        ? 'threshold'
        : level[2] === 'userId'
          ? 'optionalUserId'
          : 'optionalAssignee';
  }

  return PATHS[path] ?? (path.startsWith('escalation') ? 'escalation' : null);
}

/**
 * Why the API did not save it (07: 401; 403; 404 of an employer, a group or a user not of the tenant; 409 `ApprovalRouteExists` and
 * `ApprovalRoutesNotProvisioned`; 07 §1.4: the same key still running; no answer or a 5xx, which may have saved it). A 400 with its fields goes to the
 * fields.
 */
type Refusal =
  | 'session'
  | 'forbidden'
  | 'notFound'
  | 'exists'
  | 'notProvisioned'
  | 'running'
  | 'unknown'
  | 'other';

function refusalOf(error: ApiProblem): Refusal {
  if (error.status === 401 || error.status === 403 || error.status === 404) {
    return error.status === 401 ? 'session' : error.status === 403 ? 'forbidden' : 'notFound';
  }

  if (sameKeyConflict(error) === 'running') {
    return 'running';
  }

  if (mayHaveArrived(error)) {
    return 'unknown';
  }

  return error.code === 'ApprovalRouteExists'
    ? 'exists'
    : error.code === 'ApprovalRoutesNotProvisioned'
      ? 'notProvisioned'
      : 'other';
}

/**
 * What reading the series again said after an uncertain answer: not there yet (the first request may still commit), the reading failed, or the series
 * holds another route, which ends the attempt. An equivalent route ends it too, back at the list.
 */
type Check = 'notYet' | 'checkFailed' | 'different';

/**
 * The attempt stays frozen (07 §1.4): the first may still be running, or may have gone through with its answer lost. Only the same body with the same
 * key, or reading the series it names, may follow; never another body (comment 8255711139 of #602).
 */
const uncertain = (refusal: Refusal | Check) =>
  refusal === 'running' ||
  refusal === 'unknown' ||
  refusal === 'notYet' ||
  refusal === 'checkFailed';

/**
 * One operation, frozen when it is sent: its body, its key and the session it was sent in. The form stays locked while it exists; it ends with a definite
 * answer. An answer of another attempt, of another session or after the page left is not said (`SUPUESTO` 240).
 */
interface Attempt extends FrozenAttempt {
  draft: ApprovalRouteDraft;
  key: string;
}

/** Whether a version of the series is the one the attempt asked for: version 1, its first day, its levels and its escalation. */
const equivalent = (version: ApprovalRouteView, draft: ApprovalRouteDraft) =>
  version.version === 1 &&
  version.validFrom === draft.validFrom &&
  canonical(version.levels) === canonical(draft.levels) &&
  canonical(version.escalation) === canonical(draft.escalation);

type Issue =
  | ReturnType<typeof routeIssues>[number]['issue']
  | 'kindMissing'
  | 'scopeMissing'
  | 'scopeIdMissing'
  | 'validFromMissing'
  | 'peopleUnavailable'
  | 'userGone'
  | 'userAmbiguous';

const issueText = (t: Translate, issue: Issue) =>
  t(($) => $.page.structure.routes.editor.issues[issue]);

/**
 * The errors of the values, by field, as the API would give them (`routeDraft.ts`); the first of each field. The user of a `SpecificUser` level is
 * one of the active people read whole (part 4k-2c): while they are not, or once it is not among them, nothing is sent; the API checks it anyway (404).
 */
export function issuesOf(
  t: Translate,
  values: RouteValues,
  people: Pick<People, 'allowed' | 'state' | 'people' | 'homonyms'>,
  kept = '',
) {
  const errors: Partial<Record<Field, { type: string; message: string }>> = {};
  const set = (field: Field, issue: Issue) => {
    errors[field] ??= { type: 'custom', message: issueText(t, issue) };
  };
  if (!isSubjectKind(values.subjectKind)) {
    set('subjectKind', 'kindMissing');
  }

  if (!(SCOPES as readonly string[]).includes(values.scopeType)) {
    set('scopeType', 'scopeMissing');
  } else if (values.scopeType !== 'Tenant' && values.scopeId === '') {
    set('scopeId', 'scopeIdMissing');
  }

  if (!/^\d{4}-\d{2}-\d{2}$/.test(values.validFrom)) {
    set('validFrom', 'validFromMissing');
  }

  if (
    values.optional &&
    values.optionalAssignee === 'SpecificUser' &&
    isSubjectKind(values.subjectKind) &&
    optionalOf(values.subjectKind).includes('SpecificUser')
  ) {
    if (!people.allowed) {
      set('optionalAssignee', 'assigneeMissing');
    } else if (people.state !== 'complete') {
      set('optionalUserId', 'peopleUnavailable');
    } else if (values.optionalUserId !== '') {
      // A name another person shares does not tell who it is (`PA-F2-004-73`, comment 8268320770 of #605): only the user a version kept goes again
      // as it is; a new choice is of a name that no one else has.
      const found = personOf(people, values.optionalUserId);
      if (found === null) {
        set(
          'optionalUserId',
          values.optionalUserId.startsWith(HOMONYM) ? 'userAmbiguous' : 'userGone',
        );
      } else if (found.homonym && kept.toLowerCase() !== values.optionalUserId.toLowerCase()) {
        set('optionalUserId', 'userAmbiguous');
      }
    }
  }

  if (isSubjectKind(values.subjectKind)) {
    for (const { field, issue } of routeIssues(values.subjectKind, values)) {
      set(field, issue);
    }
  }

  return errors;
}

/** Each error of a 400 under its field, with the focus on the first of the page; false when none names a field of the form. */
export function placeErrors(
  form: UseFormReturn<RouteValues>,
  error: ApiProblem,
  subjectKind: string,
  setGeneral: (messages: string[]) => void,
) {
  const placed: Field[] = [];
  const rest: string[] = [];
  const optionalIndex = mandatoryCount(subjectKind);
  for (const [path, messages] of Object.entries(error.problem.errors ?? {})) {
    const field = fieldOf(path, optionalIndex);
    if (field === null) {
      rest.push(...messages);
    } else {
      placed.push(field);
      form.setError(field as keyof RouteValues, { message: messages.join(' ') });
    }
  }

  setGeneral(rest);
  focusFirst(placed);
  return placed.length > 0;
}

/** Puts the focus on the control of the first field with an error, in the order of the page (the fieldsets of the window or the user are focusable). */
export const focusFirst = (fields: readonly Field[]) => {
  const first = FIELDS.find((field) => fields.includes(field));
  if (first !== undefined) {
    document.getElementById(ids[first])?.focus();
  }
};

/**
 * UX-094, "Rutas", a new route (RF-ADM-009, RN-200, RN-203; BLK-F2-004 part 4k-2; 07: POST /approval-routes with Policy.Configure and Idempotency-Key):
 * version 1 of a kind at a scope that has none, from a first day. The levels are those of the class of the kind: its mandatory ones, fixed, and its
 * optional one with its threshold; then the escalation. The form repeats the rules of the API (`routeDraft.ts`); the API decides anyway. The next
 * version of a route (PUT, with If-Match) is part 4k-2b (`SUPUESTO` 240).
 *
 * The answers, as the new delegation of part 4g-2: a 201 goes back to the list, which says it in its live region with the focus; a 400 places each
 * error under its field, with the focus on the first; any other answer is said in an `alert`, with the focus on the result. Each send is one frozen
 * attempt (comment 8255711139 of #602): the form is locked while it is open; after an answer that was lost, a 5xx or a first request still running,
 * only "Intentar de nuevo" (the same body and key) or "Revisar si se guardó" (the series of that kind and scope) follow; any other answer ends it.
 */
export function RouteEditorPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const { attempt, phaseRef, isCurrent, open, end, leave } = useFrozenAttempt<Attempt>();
  const [refused, setRefused] = useState<{
    refusal: Refusal | Check;
    supportCode: string | null;
  } | null>(null);
  const [checking, setChecking] = useState(false);
  const [general, setGeneral] = useState<string[]>([]);
  const resultRef = useRef<HTMLParagraphElement>(null);
  // The people are read only once a `SpecificUser` is chosen, and only with `Role.Manage` (part 4k-2c).
  const [wantsPeople, setWantsPeople] = useState(false);
  const people = usePeople(wantsPeople);
  const form = useForm<RouteValues>({
    mode: 'onTouched',
    defaultValues: emptyValues,
    shouldFocusError: false,
    resolver: (values) => {
      const errors = issuesOf(t, values, people);
      return Object.keys(errors).length === 0 ? { values, errors: {} } : { values: {}, errors };
    },
  });
  const values = useWatch({ control: form.control }) as RouteValues;
  if (!wantsPeople && values.optionalAssignee === 'SpecificUser') {
    setWantsPeople(true);
  }

  useRecheckUser(form, people);
  const kind = isSubjectKind(values.subjectKind) ? values.subjectKind : null;
  const structure = useStructureChoices(values.scopeType);

  /** Each error of a 400 under its field, with the focus on the first of the page; false when none names a field of the form. */
  const place = (error: ApiProblem, draft: ApprovalRouteDraft) =>
    placeErrors(form, error, draft.subjectKind ?? '', setGeneral);

  const save = useMutation<ApprovalRouteView, ApiProblem, Attempt>({
    mutationFn: (one) => approvalRoutesCreate(one.draft, withIdempotencyKey(one.key)),
    onSuccess: async (_view, one) => {
      if (isCurrent(one)) {
        await leave(one, 'saved');
      }
    },
    onError: async (error, one) => {
      if (!isCurrent(one)) {
        return;
      }

      if (sameKeyConflict(error) === 'applied') {
        // Done already and its answer lost (07 §1.4): not an error; the list read again shows it.
        await leave(one, 'before');
        return;
      }

      const refusal = refusalOf(error);
      phaseRef.current = 'idle';
      if (!uncertain(refusal)) {
        end();
      }

      refreshPeopleAfter(error, one.draft.levels, people);

      if (error.status === 400 && place(error, one.draft)) {
        return;
      }

      setRefused({
        refusal,
        supportCode: refusal === 'other' || refusal === 'unknown' ? error.supportCode : null,
      });
      // The button that sent it was disabled meanwhile: the focus goes to the result, where the answer is said (WCAG 2.4.3).
      resultRef.current?.focus();
    },
  });

  /** Sends one: a new attempt only when none is open (a double click, or a new body after an uncertain answer, sends nothing). */
  const send = (one: Attempt) => {
    if (phaseRef.current !== 'idle') {
      return;
    }

    phaseRef.current = 'sending';
    setRefused(null);
    setGeneral([]);
    // The button goes with the answer it acted on: the focus waits in the result, where the next one is said.
    resultRef.current?.focus();
    save.mutate(one);
  };
  const begin = (draft: ApprovalRouteDraft) => {
    const one = open((epoch) => ({
      id: Date.now() + Math.random(),
      draft,
      key: crypto.randomUUID(),
      epoch,
    }));
    if (one !== null) {
      send(one);
    }
  };

  /** Reads the series the attempt names: an equivalent route ends it at the list; another route ends it here; nothing yet keeps it frozen. */
  const check = async (one: Attempt) => {
    if (phaseRef.current !== 'idle') {
      return;
    }

    phaseRef.current = 'checking';
    setRefused(null);
    setChecking(true);
    resultRef.current?.focus();
    let outcome: Check | 'equivalent';
    try {
      const series = await readSeries(
        {
          subjectKind: one.draft.subjectKind ?? '',
          scopeType: one.draft.scopeType ?? '',
          scopeId: one.draft.scopeId,
        },
        () => isCurrent(one),
      );
      if (series === null) {
        return;
      }

      outcome =
        series.length === 0
          ? 'notYet'
          : series.some((version) => equivalent(version, one.draft))
            ? 'equivalent'
            : 'different';
    } catch {
      outcome = 'checkFailed';
    }

    if (!isCurrent(one)) {
      return;
    }

    setChecking(false);
    if (outcome === 'equivalent') {
      await leave(one, 'before');
      return;
    }

    phaseRef.current = 'idle';

    if (outcome === 'different') {
      end();
    }

    setRefused({ refusal: outcome, supportCode: null });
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

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.structure.routes.editor.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.structure.routes.editor.intro)}
      </p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit(
            (chosen) => {
              const subjectKind = chosen.subjectKind as SubjectKind;
              begin({
                subjectKind,
                scopeType: chosen.scopeType,
                scopeId: chosen.scopeType === 'Tenant' ? null : chosen.scopeId,
                validFrom: chosen.validFrom,
                levels: levelsOf(subjectKind, chosen),
                escalation: escalationOf(subjectKind, chosen),
              });
            },
            (invalid) => {
              focusFirst(Object.keys(invalid) as Field[]);
            },
          )(event)
        }
      >
        {/* Locked while an attempt is open: what was sent is what may be sent again (comment 8255711139 of #602). */}
        <fieldset className="flex flex-col gap-6" disabled={locked}>
          <ScopeFields
            choices={structure?.choices ?? null}
            loading={structure?.query.isFetching ?? false}
            errorOf={errorOf}
            form={form}
            values={values}
          />
          {structure?.query.isError && (
            // The list of employers or groups failed: usePages never asks it again by itself (review 5109460191 of #602), so the page offers it.
            <ErrorState
              onRetry={() => void structure.query.refetch()}
              supportCode={structure.query.error.supportCode}
            />
          )}
          <TextField
            description={t(($) => $.page.structure.routes.editor.validFromHelp)}
            error={errorOf('validFrom')}
            form={form}
            label={t(($) => $.page.structure.routes.editor.validFrom)}
            name="validFrom"
            type="date"
          />
          {kind !== null && (
            <LevelFields
              errorOf={errorOf}
              form={form}
              kind={kind}
              people={people}
              values={values}
            />
          )}
          {kind !== null && <EscalationFields errorOf={errorOf} form={form} kind={kind} />}
          <Messages messages={general} />
          <div>
            <Button aria-busy={save.isPending} type="submit">
              {t(($) => $.page.structure.routes.editor.submit)}
            </Button>
          </div>
        </fieldset>
        <div>
          <Button asChild variant="outline">
            <Link to={ROUTES}>{t(($) => $.page.structure.routes.editor.cancel)}</Link>
          </Button>
        </div>
        <p
          aria-label={t(($) => $.page.structure.routes.editor.resultLabel)}
          className="max-w-prose"
          ref={resultRef}
          role="status"
          tabIndex={-1}
        >
          {save.isPending
            ? t(($) => $.page.structure.routes.editor.sending)
            : checking
              ? t(($) => $.page.structure.routes.editor.checking)
              : ''}
        </p>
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
                  $.page.structure.routes.editor.refused[
                    refused.refusal as Exclude<Refusal | Check, 'session'>
                  ],
              )}
              {refused.supportCode !== null && (
                <span className="block text-note tabular-nums">
                  {t(($) => $.state.error.supportCode, { code: refused.supportCode })}
                </span>
              )}
            </p>
            {attempt !== null && uncertain(refused.refusal) && (
              <div className="flex flex-wrap gap-2">
                <Button
                  onClick={() => {
                    send(attempt);
                  }}
                  type="button"
                  variant="outline"
                >
                  {t(($) => $.page.structure.routes.editor.retry)}
                </Button>
                <Button onClick={() => void check(attempt)} type="button" variant="outline">
                  {t(($) => $.page.structure.routes.editor.check)}
                </Button>
              </div>
            )}
          </div>
        )}
      </form>
    </section>
  );
}

export interface FieldsProps {
  form: UseFormReturn<RouteValues>;
  errorOf: (field: Field) => string | undefined;
}

/** The kind and the scope of version 1: the whole organization, or an active employer or group of policies, by name. */
function ScopeFields({
  form,
  errorOf,
  values,
  choices,
  loading,
}: FieldsProps & {
  values: RouteValues;
  choices: { id: string; label: string }[] | null;
  loading: boolean;
}) {
  const { t } = useTranslation();
  return (
    <>
      <SelectField
        empty={t(($) => $.page.structure.routes.preview.chooseKind)}
        error={errorOf('subjectKind')}
        form={form}
        label={t(($) => $.page.structure.routes.preview.kind)}
        name="subjectKind"
        options={SUBJECT_KINDS.map((one) => ({ value: one, label: kindLabel(t, one) }))}
      />
      <div className="grid gap-4 sm:grid-cols-2">
        <SelectField
          empty={t(($) => $.page.structure.routes.editor.chooseScope)}
          error={errorOf('scopeType')}
          form={form}
          label={t(($) => $.page.structure.routes.editor.scope)}
          name="scopeType"
          onChange={() => {
            form.setValue('scopeId', '');
            form.clearErrors('scopeId');
          }}
          options={SCOPES.map((one) => ({ value: one, label: levelLabel(t, one) }))}
        />
        {choices !== null && (
          <div aria-busy={loading}>
            <SelectField
              empty={t(($) => $.page.structure.routes.editor.chooseScope)}
              error={errorOf('scopeId')}
              form={form}
              label={levelLabel(t, values.scopeType)}
              name="scopeId"
              options={choices.map((one) => ({ value: one.id, label: one.label }))}
            />
          </div>
        )}
      </div>
    </>
  );
}

/** The levels of the kind: the mandatory ones as they are (they never change), and its optional one, active with its threshold. */
export function LevelFields({
  form,
  errorOf,
  kind,
  values,
  people,
  kept = '',
}: FieldsProps & { kind: SubjectKind; values: RouteValues; people: People; kept?: string }) {
  const { t } = useTranslation();
  const mandatory = mandatoryOf(kind);
  const fact = factOf(kind);
  // A specific user is chosen among the active people of the tenant (GET /users), which only `Role.Manage` reads (part 4k-2c, `SUPUESTO` 251).
  const assignees = optionalOf(kind).filter((one) => one !== 'SpecificUser' || people.allowed);
  const withoutPeople = !people.allowed && optionalOf(kind).includes('SpecificUser');
  const levelsError = errorOf('levels');
  return (
    <fieldset className="flex flex-col gap-3" id={ids.levels} tabIndex={-1}>
      <legend className="mb-2 text-label font-medium">
        {t(($) => $.page.structure.routes.levels)}
      </legend>
      <ol className="flex flex-col gap-1">
        {mandatory.map((assignee, index) => (
          <li key={assignee}>
            {t(($) => $.page.structure.routes.level, {
              level: String(index + 1),
              who:
                assignee === 'PolicyReference'
                  ? t(($) => $.page.structure.routes.correctionPolicy)
                  : assigneeLabel(t, assignee),
            })}{' '}
            <span className="text-muted-foreground">
              {t(($) => $.page.structure.routes.editor.mandatory)}
            </span>
          </li>
        ))}
      </ol>
      {fact === null ? (
        <p className="text-note text-muted-foreground">
          {assignees.length === 0
            ? t(($) => $.page.structure.routes.editor.noOptional)
            : t(($) => $.page.structure.routes.editor.noFact)}
        </p>
      ) : (
        <>
          <label className="flex min-h-touch items-center gap-2">
            <input className="size-5" type="checkbox" {...form.register('optional')} />
            {t(($) => $.page.structure.routes.editor.optional, {
              level: String(mandatory.length + 1),
            })}
          </label>
          {values.optional && (
            <div className="flex flex-col gap-4 border-l-2 border-border pl-4">
              <SelectField
                empty={t(($) => $.page.structure.routes.editor.chooseAssignee)}
                error={errorOf('optionalAssignee')}
                form={form}
                label={t(($) => $.page.structure.routes.editor.assignee)}
                name="optionalAssignee"
                onChange={() => {
                  // Another kind of approver forgets the person: none is sent unless it is a `SpecificUser` chosen again.
                  form.setValue('optionalUserId', '');
                  form.clearErrors('optionalUserId');
                }}
                options={assignees.map((one) => ({ value: one, label: assigneeLabel(t, one) }))}
              />
              {withoutPeople && (
                <p className="text-note text-muted-foreground">
                  {t(($) => $.page.structure.routes.editor.people.withoutPermission)}
                </p>
              )}
              {assignees.includes('SpecificUser') && values.optionalAssignee === 'SpecificUser' && (
                <PersonField
                  error={errorOf('optionalUserId')}
                  form={form}
                  kept={kept}
                  people={people}
                  value={values.optionalUserId}
                />
              )}
              <TextField
                description={t(($) => $.page.structure.routes.editor.thresholdHelp)}
                error={errorOf('threshold')}
                form={form}
                label={t(($) => $.page.structure.routes.editor.threshold[fact])}
                name="threshold"
              />
            </div>
          )}
        </>
      )}
      <Messages id={`${ids.levels}-error`} messages={levelsError ? [levelsError] : []} />
    </fieldset>
  );
}

/**
 * The user configured in a `SpecificUser` level, among the active people read whole, by name (part 4k-2c, `SUPUESTO` 251 to 253): never a partial
 * list, never an id as a name, and never a claim that the person may approve (comment 8268320770 of #605). A name another person shares is not chosen
 * anew; the user a version kept, and one chosen that is no longer among them, stay chosen, said neutrally without their name, and only the kept one
 * goes again as it is (`issuesOf`).
 */
function PersonField({
  form,
  error,
  people,
  value,
  kept,
}: {
  form: UseFormReturn<RouteValues>;
  error?: string;
  people: People;
  value: string;
  kept: string;
}) {
  const { t } = useTranslation();
  const texts = (key: 'reading' | 'failed' | 'unavailable') =>
    t(($) => $.page.structure.routes.editor.people[key]);
  if (people.state !== 'complete') {
    const refused = people.state === 'failed' || people.state === 'unavailable';
    return (
      <div className="flex flex-col gap-2" id={ids.optionalUserId} tabIndex={-1}>
        <p
          className={refused ? undefined : 'text-muted-foreground'}
          role={refused ? 'alert' : 'status'}
        >
          {texts(refused ? (people.state as 'failed' | 'unavailable') : 'reading')}
        </p>
        {refused && (
          <div>
            <Button onClick={people.refresh} type="button" variant="outline">
              {t(($) => $.page.structure.routes.editor.people.retry)}
            </Button>
          </div>
        )}
        <Messages id={`${ids.optionalUserId}-error`} messages={error ? [error] : []} />
      </div>
    );
  }

  const found = value === '' ? null : personOf(people, value);
  const isKept = value !== '' && kept.toLowerCase() === value.toLowerCase();
  // What is chosen now but cannot be said by its name: no longer among the active people, or with a name another one shares.
  const marker =
    value === '' || value.startsWith(HOMONYM)
      ? null
      : found === null
        ? 'gone'
        : !found.homonym
          ? null
          : isKept
            ? 'keptHomonym'
            : 'chosenHomonym';
  const unique = people.people.filter((one) => !people.homonyms.has(one.id.toLowerCase()));
  // One choice, disabled, for each name several people share: it is said, never offered.
  const sharedNames = new Map<string, string>();
  for (const one of people.people) {
    const key = nameKey(one.displayName);
    if (people.homonyms.has(one.id.toLowerCase()) && !sharedNames.has(key)) {
      // The name as the first one writes it, without its extra spaces.
      sharedNames.set(key, one.displayName.trim().replace(/\s+/gu, ' '));
    }
  }

  const shared = [...sharedNames.entries()];
  const description = [
    t(($) => $.page.structure.routes.editor.people.help),
    ...(marker === null
      ? []
      : [t(($) => $.page.structure.routes.editor.people.markerHelp[marker])]),
    ...(shared.length === 0 ? [] : [t(($) => $.page.structure.routes.editor.people.homonymsHelp)]),
  ].join(' ');
  return (
    <SelectField
      description={description}
      empty={t(($) => $.page.structure.routes.editor.people.choose)}
      error={error}
      form={form}
      label={t(($) => $.page.structure.routes.editor.people.label)}
      name="optionalUserId"
      options={[
        ...(marker === null
          ? []
          : [{ value, label: t(($) => $.page.structure.routes.editor.people.marker[marker]) }]),
        ...unique.map((one) => ({ value: one.id, label: one.displayName })),
        ...shared.map(([key, name]) => ({
          value: `${HOMONYM}${key}`,
          label: t(($) => $.page.structure.routes.editor.people.homonym, { name }),
          disabled: true,
        })),
      ]}
    />
  );
}

/**
 * Checks the user chosen again once the people read change (part 4k-2c): an error said before the people were read whole, or a person that is no longer
 * among them after reading them again, never stays as it was under the field.
 */
export function useRecheckUser(form: UseFormReturn<RouteValues>, people: People) {
  const { state, people: read } = people;
  useEffect(() => {
    if (form.formState.isSubmitted || form.getFieldState('optionalUserId').error !== undefined) {
      void form.trigger('optionalUserId');
    }
  }, [form, state, read]);
}

/** After a 404, which may be the user of a `SpecificUser` level that stopped being active (07), the people are read again, whole. */
export function refreshPeopleAfter(
  error: ApiProblem,
  levels: readonly { assignee?: string | null }[] | null | undefined,
  people: People,
) {
  if (error.status === 404 && (levels ?? []).some((level) => level.assignee === 'SpecificUser')) {
    people.refresh();
  }
}

/** The escalation of the kind: the notice of `MedicalLeave`, as it is; or the window, its clock, up to two destinations in order and the lead. */
export function EscalationFields({ form, errorOf, kind }: FieldsProps & { kind: SubjectKind }) {
  const { t } = useTranslation();
  const general = errorOf('escalation');
  const destinationsError = errorOf('destinations');
  return (
    <fieldset className="flex flex-col gap-4" id={ids.escalation} tabIndex={-1}>
      <legend className="mb-2 text-label font-medium">
        {t(($) => $.page.structure.routes.escalation.title)}
      </legend>
      {noticeOnly(kind) ? (
        <p>
          {t(($) => $.page.structure.routes.escalation.noticeOnly, {
            notify: assigneeLabel(t, 'HrOfScope'),
          })}
        </p>
      ) : (
        <>
          <TextField
            description={t(($) => $.page.structure.routes.editor.windowHelp)}
            error={errorOf('window')}
            form={form}
            label={t(($) => $.page.structure.routes.editor.window)}
            name="window"
          />
          <SelectField
            empty={t(($) => $.page.structure.routes.editor.chooseClock)}
            error={errorOf('clock')}
            form={form}
            label={t(($) => $.page.structure.routes.editor.clock)}
            name="clock"
            options={[
              { value: 'Business', label: t(($) => $.page.structure.routes.escalation.business) },
              { value: 'Natural', label: t(($) => $.page.structure.routes.escalation.natural) },
            ]}
          />
          <fieldset
            aria-describedby={destinationsError ? `${ids.destinations}-error` : undefined}
            className="grid gap-4 sm:grid-cols-2"
            id={ids.destinations}
            tabIndex={-1}
          >
            <legend className="mb-2 text-label font-medium">
              {t(($) => $.page.structure.routes.editor.destinations, {
                max: String(MAX_ESCALATIONS),
              })}
            </legend>
            {(['firstDestination', 'secondDestination'] as const).map((slot, index) => (
              <SelectField
                empty={
                  index === 0
                    ? t(($) => $.page.structure.routes.editor.chooseDestination)
                    : t(($) => $.page.structure.routes.editor.none)
                }
                form={form}
                key={slot}
                label={
                  index === 0
                    ? t(($) => $.page.structure.routes.editor.first)
                    : t(($) => $.page.structure.routes.editor.second)
                }
                name={slot}
                options={DESTINATIONS.map((one) => ({ value: one, label: assigneeLabel(t, one) }))}
                required={index === 0}
              />
            ))}
            <Messages
              id={`${ids.destinations}-error`}
              messages={destinationsError ? [destinationsError] : []}
            />
          </fieldset>
          {hasLead(kind) && (
            <TextField
              description={t(($) => $.page.structure.routes.editor.leadHelp)}
              error={errorOf('lead')}
              form={form}
              label={t(($) => $.page.structure.routes.editor.lead)}
              name="lead"
              required={false}
            />
          )}
        </>
      )}
      <Messages id={`${ids.escalation}-error`} messages={general ? [general] : []} />
    </fieldset>
  );
}

type TextName = Exclude<keyof RouteValues, 'optional'>;

/** A select of the form, with its first, empty choice; its id is the one of `ids` when it is a field with errors of its own. */
function SelectField({
  form,
  name,
  label,
  empty,
  options,
  error,
  description,
  required = true,
  onChange,
}: {
  form: UseFormReturn<RouteValues>;
  name: TextName;
  label: string;
  empty: string;
  options: { value: string; label: string; disabled?: boolean }[];
  error?: string;
  description?: string;
  required?: boolean;
  onChange?: () => void;
}) {
  const registered = form.register(name);
  const id = name in ids ? ids[name as Field] : `ruta-editor-${name}`;
  return (
    <FormField description={description} error={error} id={id} label={label} required={required}>
      {(control) => (
        <select
          className={controlClasses}
          {...control}
          {...registered}
          onChange={(event) => {
            onChange?.();
            void registered.onChange(event);
          }}
        >
          <option value="">{empty}</option>
          {options.map((option) => (
            <option disabled={option.disabled} key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
        </select>
      )}
    </FormField>
  );
}

/** A text of the form (a number, a window, a date): its id is the one of `ids`, which the summary links to. */
export function TextField({
  form,
  name,
  label,
  description,
  error,
  type = 'text',
  required = true,
}: {
  form: UseFormReturn<RouteValues>;
  name: 'validFrom' | 'threshold' | 'window' | 'lead';
  label: string;
  description: string;
  error?: string;
  type?: 'text' | 'date';
  required?: boolean;
}) {
  return (
    <FormField
      description={description}
      error={error}
      id={ids[name]}
      label={label}
      required={required}
    >
      {(control) => (
        <input
          className={controlClasses}
          inputMode={type === 'date' ? undefined : 'numeric'}
          type={type}
          {...control}
          {...form.register(name)}
        />
      )}
    </FormField>
  );
}
