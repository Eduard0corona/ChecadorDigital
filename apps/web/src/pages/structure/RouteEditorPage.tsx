import {
  approvalRoutesCreate,
  getApprovalRoutesListQueryKey,
  type ApiProblem,
  type ApprovalRouteDraft,
  type ApprovalRouteView,
} from '@jornada/api-client';
import { Button, ErrorState, FormErrorSummary, FormField, controlClasses } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useId, useRef, useState } from 'react';
import { useForm, useWatch, type UseFormReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import {
  mayHaveArrived,
  sameKeyConflict,
  useIdempotencyKey,
  withIdempotencyKey,
} from '../../app/idempotency';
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
  routeIssues,
  type RouteSaved,
  type RouteValues,
} from './routeDraft';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  subjectKind: 'ruta-editor-tipo',
  scopeType: 'ruta-editor-alcance',
  scopeId: 'ruta-editor-alcance-id',
  validFrom: 'ruta-editor-desde',
  levels: 'ruta-editor-niveles',
  optionalAssignee: 'ruta-editor-opcional',
  threshold: 'ruta-editor-umbral',
  escalation: 'ruta-editor-escalamiento',
  window: 'ruta-editor-plazo',
  clock: 'ruta-editor-reloj',
  destinations: 'ruta-editor-destinos',
  lead: 'ruta-editor-anticipacion',
} as const;

/** The fields that may carry an error, in the order of the page: the summary lists them so, and the focus goes to the first. */
const FIELDS = Object.keys(ids) as (keyof typeof ids)[];
type Field = (typeof FIELDS)[number];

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

/** The same body goes again with the same key (07 §1.4): the first may still be running, or may have gone through with its answer lost. */
const keepsAttempt = (refusal: Refusal) => refusal === 'running' || refusal === 'unknown';

type Issue =
  | ReturnType<typeof routeIssues>[number]['issue']
  | 'kindMissing'
  | 'scopeMissing'
  | 'scopeIdMissing'
  | 'validFromMissing';

const issueText = (t: Translate, issue: Issue) =>
  t(($) => $.page.structure.routes.editor.issues[issue]);

/** The errors of the values, by field, as the API would give them (`routeDraft.ts`); the first of each field. */
function issuesOf(t: Translate, values: RouteValues) {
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

  if (isSubjectKind(values.subjectKind)) {
    for (const { field, issue } of routeIssues(values.subjectKind, values)) {
      set(field, issue);
    }
  }

  return errors;
}

/** Puts the focus on the control of the first field with an error, in the order of the page (the fieldsets of the window or the user are focusable). */
const focusFirst = (fields: readonly Field[]) => {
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
 * error under its field, with the focus on the first; any other answer is said in an `alert`, with the focus on the result. An answer that was lost or
 * a first request still running keeps the key, and "Intentar de nuevo" sends the same body again; any other answer is final.
 */
export function RouteEditorPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const keys = useIdempotencyKey();
  const [refused, setRefused] = useState<{
    refusal: Refusal;
    draft: ApprovalRouteDraft;
    supportCode: string | null;
  } | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const resultRef = useRef<HTMLParagraphElement>(null);
  const form = useForm<RouteValues>({
    mode: 'onTouched',
    defaultValues: emptyValues,
    shouldFocusError: false,
    resolver: (values) => {
      const errors = issuesOf(t, values);
      return Object.keys(errors).length === 0 ? { values, errors: {} } : { values: {}, errors };
    },
  });
  const values = useWatch({ control: form.control }) as RouteValues;
  const kind = isSubjectKind(values.subjectKind) ? values.subjectKind : null;
  const structure = useStructureChoices(values.scopeType);
  /** The scope in words, as the list says it ("Razón social: …"), with the name of the choice it was saved with. */
  const scopeName = (scopeType: string, scopeId: string | null) => {
    const name = structure?.choices.find((one) => one.id === scopeId)?.label;
    return name === undefined ? levelLabel(t, scopeType) : `${levelLabel(t, scopeType)}: ${name}`;
  };

  const leave = async (saved: RouteSaved) => {
    await queryClient.invalidateQueries({ queryKey: getApprovalRoutesListQueryKey() });
    await navigate(ROUTES, { state: { routeSaved: saved } });
  };

  /** Each error of a 400 under its field, with the focus on the first of the page; false when none names a field of the form. */
  const place = (error: ApiProblem, draft: ApprovalRouteDraft) => {
    const placed: Field[] = [];
    const rest: string[] = [];
    const optionalIndex = mandatoryCount(draft.subjectKind ?? '');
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
  };

  const save = useMutation<ApprovalRouteView, ApiProblem, ApprovalRouteDraft>({
    mutationFn: (draft) => approvalRoutesCreate(draft, withIdempotencyKey(keys(draft))),
    onMutate: () => {
      setRefused(null);
      setGeneral([]);
    },
    onSuccess: (view) =>
      leave({
        series: t(($) => $.page.structure.routes.list.series, {
          kind: kindLabel(t, view.subjectKind),
          scope: scopeName(view.scopeType, view.scopeId),
        }),
      }),
    onError: async (error, draft) => {
      if (sameKeyConflict(error) === 'applied') {
        // Saved already and its answer lost (07 §1.4): not an error; the list read again shows it.
        await leave({ before: true });
        return;
      }

      if (error.status === 400 && place(error, draft)) {
        keys.reset();
        return;
      }

      const refusal = refusalOf(error);
      if (!keepsAttempt(refusal)) {
        keys.reset();
      }

      setRefused({
        refusal,
        draft,
        supportCode: refusal === 'other' || refusal === 'unknown' ? error.supportCode : null,
      });
      // The button that sent it was disabled meanwhile: the focus goes to the result, where the answer is said (WCAG 2.4.3).
      resultRef.current?.focus();
    },
  });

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
              save.mutate({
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
        {kind !== null && <LevelFields errorOf={errorOf} form={form} kind={kind} values={values} />}
        {kind !== null && <EscalationFields errorOf={errorOf} form={form} kind={kind} />}
        <Messages messages={general} />
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
            {t(($) => $.page.structure.routes.editor.submit)}
          </Button>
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
          {save.isPending ? t(($) => $.page.structure.routes.editor.sending) : ''}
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
                    refused.refusal as Exclude<Refusal, 'session'>
                  ],
              )}
              {refused.supportCode !== null && (
                <span className="block text-note tabular-nums">
                  {t(($) => $.state.error.supportCode, { code: refused.supportCode })}
                </span>
              )}
            </p>
            {keepsAttempt(refused.refusal) && (
              <div>
                <Button
                  onClick={() => {
                    // The button goes with the failure it retries: the focus waits in the result, where the answer is said.
                    resultRef.current?.focus();
                    save.mutate(refused.draft);
                  }}
                  type="button"
                  variant="outline"
                >
                  {t(($) => $.page.structure.routes.editor.retry)}
                </Button>
              </div>
            )}
          </div>
        )}
      </form>
    </section>
  );
}

interface FieldsProps {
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
function LevelFields({
  form,
  errorOf,
  kind,
  values,
}: FieldsProps & { kind: SubjectKind; values: RouteValues }) {
  const { t } = useTranslation();
  const mandatory = mandatoryOf(kind);
  const fact = factOf(kind);
  // A specific user is chosen and named with the people of the tenant (GET /users), with the next version (part 4k-2b; `SUPUESTO` 237).
  const assignees = optionalOf(kind).filter((one) => one !== 'SpecificUser');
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
                options={assignees.map((one) => ({ value: one, label: assigneeLabel(t, one) }))}
              />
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

/** The escalation of the kind: the notice of `MedicalLeave`, as it is; or the window, its clock, up to two destinations in order and the lead. */
function EscalationFields({ form, errorOf, kind }: FieldsProps & { kind: SubjectKind }) {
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
  required = true,
  onChange,
}: {
  form: UseFormReturn<RouteValues>;
  name: TextName;
  label: string;
  empty: string;
  options: { value: string; label: string }[];
  error?: string;
  required?: boolean;
  onChange?: () => void;
}) {
  const registered = form.register(name);
  const id = name in ids ? ids[name as Field] : `ruta-editor-${name}`;
  return (
    <FormField error={error} id={id} label={label} required={required}>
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
            <option key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
        </select>
      )}
    </FormField>
  );
}

/** A text of the form (a number, a window, a date): its id is the one of `ids`, which the summary links to. */
function TextField({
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
