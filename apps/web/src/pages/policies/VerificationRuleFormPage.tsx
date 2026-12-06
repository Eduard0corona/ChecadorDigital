import {
  getVerificationRulesGetQueryKey,
  getVerificationRulesListQueryKey,
  verificationRulesCreate,
  verificationRulesGet,
  verificationRulesUpdate,
  type ApiProblem,
  type VerificationRuleDraft,
  type VerificationRuleView,
} from '@jornada/api-client';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus, Trash2 } from 'lucide-react';
import { useId, useMemo, useState, type ReactNode } from 'react';
import { useFieldArray, useForm, type UseFormReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import { browser, reauthenticateUrl } from '../../app/browser';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useRecentAuthentication } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import { Messages } from '../schedules/NewSchedulePage';
import {
  CHANNELS,
  MAX_ROWS,
  METHODS,
  MODES,
  emptyRow,
  expressionOf,
  newRule,
  valuesOf,
  variantTypes,
  type Method,
  type Mode,
  type RuleValues,
  type Variants,
} from './rule';
import type { SavedState } from './VerificationRulesPage';

const LIST = '/configuracion/politicas';

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  name: 'regla-nombre',
  mode: (mode: Mode) => `regla-${mode}`,
  channel: (mode: Mode, channel: string) => `regla-${mode}-canal-${channel}`,
  method: (mode: Mode, index: number, method: string) =>
    `regla-${mode}-fila-${String(index + 1)}-${method}`,
};

/** The path of a method of a row, as react-hook-form names it (`modes.OnSite.rows.0.Geofence`). */
const methodField = (mode: Mode, index: number, method: Method) =>
  `modes.${mode}.rows.${String(index)}.${method}` as `modes.${Mode}.rows.${number}.${Method}`;

/** The path of an error of the API on a mode (`expression.byWorkMode.OnSite.allowedChannels`): its mode. */
const MODE_PATH = /^expression\.byWorkMode\.(OnSite|Remote|Field)(?:\.|\[|$)/;

const both = new Intl.ListFormat('es-MX', { type: 'conjunction' });

/** What the API answered to a save that the form shows in its place. */
type Failure =
  | { kind: 'reauth' }
  | { kind: 'changed' }
  | { kind: 'notFound' }
  | { kind: 'other'; problem: ApiProblem };

/**
 * UX-096, partial (RF-VER-010, RN-141): a new rule of verification or a change to one. Saving asks for a recent authentication (07 §2.2 `x-reauth`), so
 * without it the page asks to confirm the identity first; the sign-in comes back here and the form starts again.
 */
export function VerificationRuleFormPage() {
  const { ruleId } = useParams();
  const recent = useRecentAuthentication();
  if (!recent) {
    return (
      <Page kind={ruleId === undefined ? 'new' : 'edit'}>
        <ReauthNotice />
      </Page>
    );
  }

  return ruleId === undefined ? <RuleForm /> : <EditRule ruleId={ruleId} />;
}

/** The frame of the page: its heading and its intro. */
function Page({
  kind,
  name,
  children,
}: {
  kind: 'new' | 'edit';
  name?: string;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {kind === 'new'
          ? t(($) => $.page.policies.form.newTitle)
          : name === undefined
            ? t(($) => $.page.policies.list.edit)
            : t(($) => $.page.policies.form.editTitle, { name })}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.policies.form.intro)}</p>
      {children}
    </section>
  );
}

/** The way to the sign-in that confirms the identity (05 §8.3), back to this page; `expired` when the API refused a save for it. */
function ReauthNotice({ expired = false }: { expired?: boolean }) {
  const { t } = useTranslation();
  const location = useLocation();
  return (
    <div
      className="flex flex-col gap-3 rounded-card border border-border p-4"
      role={expired ? 'alert' : undefined}
    >
      <h2 className="font-semibold">{t(($) => $.page.policies.reauth.title)}</h2>
      <p className="max-w-prose">
        {expired ? t(($) => $.page.policies.reauth.expired) : t(($) => $.page.policies.reauth.body)}
      </p>
      <div>
        <Button
          onClick={() => {
            browser.assign(reauthenticateUrl(location));
          }}
          type="button"
        >
          {t(($) => $.page.policies.reauth.action)}
        </Button>
      </div>
    </div>
  );
}

/** A rule read from the API (07: GET /verification-rules/{ruleId}) and its form. */
function EditRule({ ruleId }: { ruleId: string }) {
  const { t } = useTranslation();
  const rule = useQuery<VerificationRuleView, ApiProblem>({
    queryKey: getVerificationRulesGetQueryKey(ruleId),
    queryFn: ({ signal }) => verificationRulesGet(ruleId, { signal }),
  });

  if (rule.isPending) {
    return (
      <Page kind="edit">
        <LoadingRows />
      </Page>
    );
  }

  if (rule.isError) {
    return (
      <Page kind="edit">
        {rule.error.status === 404 ? (
          <NotFound />
        ) : (
          <ErrorState onRetry={() => void rule.refetch()} supportCode={rule.error.supportCode} />
        )}
        <div>
          <Link className="text-primary underline underline-offset-4" to={LIST}>
            {t(($) => $.page.policies.form.cancel)}
          </Link>
        </div>
      </Page>
    );
  }

  // A new version of the rule is a new form: what the person had written was about the version before.
  return <RuleForm key={rule.data.etag} rule={rule.data} />;
}

function NotFound() {
  const { t } = useTranslation();
  return (
    <p className="rounded-card border border-border p-4" role="alert">
      {t(($) => $.page.policies.form.notFound)}
    </p>
  );
}

type Form = UseFormReturn<RuleValues>;

/**
 * The form of a rule: its name and, for each mode of the day, its channels and its rows of methods. A rule read from the API is saved with its ETag
 * (07 §1.6: If-Match), so a change made by someone else in between is not overwritten; a new one with its Idempotency-Key.
 */
function RuleForm({ rule }: { rule?: VerificationRuleView }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const initial = useMemo(
    () =>
      rule === undefined
        ? { values: newRule(), variants: undefined }
        : valuesOf(rule.name, rule.expression),
    [rule],
  );
  const [failure, setFailure] = useState<Failure | null>(null);
  const [server, setServer] = useState<{
    modes: Partial<Record<Mode, string[]>>;
    general: string[];
  }>({
    modes: {},
    general: [],
  });
  const schema = useMemo(() => {
    const flags = <K extends string>(keys: readonly K[]) =>
      z.object(
        Object.fromEntries(keys.map((key) => [key, z.boolean()])) as Record<K, z.ZodBoolean>,
      );
    // Each mode checks its own channels and rows, so an error in the name does not hide them.
    const mode = z
      .object({ channels: flags(CHANNELS), rows: z.array(flags(METHODS)).max(MAX_ROWS) })
      .superRefine((values, context) => {
        if (!CHANNELS.some((channel) => values.channels[channel])) {
          context.addIssue({
            code: 'custom',
            path: ['channels'],
            message: t(($) => $.page.policies.form.channelsError),
          });
        }

        values.rows.forEach((row, index) => {
          if (!METHODS.some((method) => row[method])) {
            context.addIssue({
              code: 'custom',
              path: ['rows', index],
              message: t(($) => $.page.policies.form.rowError),
            });
          }
        });
      });
    return z.object({
      name: z
        .string()
        .trim()
        .min(
          1,
          t(($) => $.page.policies.form.nameError),
        )
        .max(
          100,
          t(($) => $.page.policies.form.nameError),
        ),
      modes: z.object({ OnSite: mode, Remote: mode, Field: mode }),
    });
  }, [t]);
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: initial.values,
  });

  const keyFor = useIdempotencyKey();
  const save = useMutation<VerificationRuleView, ApiProblem, VerificationRuleDraft>({
    mutationFn: (draft) =>
      rule === undefined
        ? verificationRulesCreate(draft, withIdempotencyKey(keyFor(draft)))
        : verificationRulesUpdate(rule.id, draft, { headers: { 'If-Match': rule.etag } }),
    onSuccess: async (saved) => {
      queryClient.setQueryData(getVerificationRulesGetQueryKey(saved.id), saved);
      await queryClient.invalidateQueries({ queryKey: getVerificationRulesListQueryKey() });
      const state: SavedState = { saved: saved.name, warnings: saved.warnings ?? [] };
      await navigate(LIST, { state });
    },
    onError: (error) => {
      if (error.status === 401) {
        // 05 §8.3: the authentication went past its window while the person wrote; the API refused the save, and nothing was written.
        setFailure({ kind: 'reauth' });
        return;
      }

      if (error.status === 412) {
        setFailure({ kind: 'changed' });
        return;
      }

      if (error.status === 404) {
        setFailure({ kind: 'notFound' });
        return;
      }

      if (error.code === 'DuplicateVerificationRuleName') {
        form.setError(
          'name',
          { message: t(($) => $.page.policies.form.nameTaken) },
          { shouldFocus: true },
        );
        return;
      }

      const placed = placeErrors(error.status === 400 ? (error.problem.errors ?? {}) : {});
      if (
        placed.name.length === 0 &&
        Object.keys(placed.modes).length === 0 &&
        placed.general.length === 0
      ) {
        setFailure({ kind: 'other', problem: error });
        return;
      }

      setServer({ modes: placed.modes, general: placed.general });
      if (placed.name.length > 0) {
        form.setError('name', { message: placed.name.join(' ') }, { shouldFocus: true });
      }
    },
  });

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? [
          ...(errors.name?.message ? [{ id: ids.name, message: errors.name.message }] : []),
          ...MODES.flatMap((mode) => {
            const modeErrors = errors.modes?.[mode];
            const label = t(($) => $.page.policies.modes[mode]);
            const rows = form.getValues(`modes.${mode}.rows`).flatMap((_, index) => {
              const message = modeErrors?.rows?.[index]?.message;
              return message
                ? [{ id: ids.method(mode, index, METHODS[0]), message: `${label}: ${message}` }]
                : [];
            });
            const serverMessages = server.modes[mode] ?? [];
            return [
              ...(modeErrors?.channels?.message
                ? [
                    {
                      id: ids.channel(mode, CHANNELS[0]),
                      message: `${label}: ${modeErrors.channels.message}`,
                    },
                  ]
                : []),
              ...rows,
              ...(serverMessages.length > 0
                ? [{ id: ids.mode(mode), message: `${label}: ${serverMessages.join(' ')}` }]
                : []),
            ];
          }),
        ]
      : [];

  return (
    <Page name={rule?.name} kind={rule === undefined ? 'new' : 'edit'}>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setServer({ modes: {}, general: [] });
            save.mutate({ name: values.name, expression: expressionOf(values, initial.variants) });
          })(event)
        }
      >
        <FormField
          error={errors.name?.message}
          id={ids.name}
          label={t(($) => $.page.policies.form.name)}
          required
        >
          {(control) => (
            <input
              autoComplete="off"
              className={controlClasses}
              maxLength={100}
              {...control}
              {...form.register('name')}
            />
          )}
        </FormField>

        {MODES.map((mode) => (
          <ModeFieldset
            form={form}
            key={mode}
            mode={mode}
            server={server.modes[mode] ?? []}
            variants={initial.variants}
          />
        ))}

        <p className="max-w-prose text-muted-foreground">
          {t(($) => $.page.policies.form.failure)}
        </p>
        <Messages messages={server.general} />

        <div className="flex flex-wrap gap-2">
          <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
            {t(($) => $.page.policies.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={LIST}>{t(($) => $.page.policies.form.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'reauth' && <ReauthNotice expired />}
        {failure?.kind === 'changed' && rule !== undefined && (
          <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="alert">
            <p>{t(($) => $.page.policies.form.changed)}</p>
            <div>
              <Button
                onClick={() => {
                  // The version read again has another ETag, which is the key of the form: it starts again from what is saved now.
                  void queryClient.invalidateQueries({
                    queryKey: getVerificationRulesGetQueryKey(rule.id),
                  });
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.policies.form.reload)}
              </Button>
            </div>
          </div>
        )}
        {failure?.kind === 'notFound' && <NotFound />}
        {failure?.kind === 'other' && <ErrorState supportCode={failure.problem.supportCode} />}
      </form>
    </Page>
  );
}

/** A mode of the day in the form: its channels and its rows of methods ("o" inside a row, "y" between rows). */
function ModeFieldset({
  form,
  mode,
  server,
  variants,
}: {
  form: Form;
  mode: Mode;
  server: string[];
  variants: Variants | undefined;
}) {
  const { t } = useTranslation();
  const rows = useFieldArray({ control: form.control, name: `modes.${mode}.rows` });
  const errors = form.formState.errors.modes?.[mode];
  const channelsError = errors?.channels?.message;
  const variantList = variantTypes(variants, mode);

  return (
    <fieldset className="flex flex-col gap-4 rounded-card border border-border p-4">
      <legend className="px-1">
        <h2 className="font-semibold">{t(($) => $.page.policies.modes[mode])}</h2>
      </legend>
      <div className="flex flex-col gap-4" id={ids.mode(mode)} tabIndex={-1}>
        <fieldset className="flex flex-col gap-2">
          <legend className="mb-1 text-label font-medium">
            {t(($) => $.page.policies.form.channels)}
          </legend>
          <div className="flex flex-wrap gap-4">
            {CHANNELS.map((channel) => (
              <label
                className="flex items-center gap-2"
                htmlFor={ids.channel(mode, channel)}
                key={channel}
              >
                <input
                  aria-describedby={channelsError ? ids.channel(mode, 'error') : undefined}
                  aria-invalid={channelsError !== undefined}
                  className="size-5"
                  id={ids.channel(mode, channel)}
                  type="checkbox"
                  {...form.register(`modes.${mode}.channels.${channel}`)}
                />
                {t(($) => $.page.policies.channels[channel])}
              </label>
            ))}
          </div>
          <Messages
            id={ids.channel(mode, 'error')}
            messages={channelsError ? [channelsError] : []}
          />
        </fieldset>

        <fieldset className="flex flex-col gap-3">
          <legend className="mb-1 text-label font-medium">
            {t(($) => $.page.policies.form.methods)}
          </legend>
          {rows.fields.length === 0 && (
            <p className="text-muted-foreground">{t(($) => $.page.policies.form.noRows)}</p>
          )}
          {rows.fields.map((field, index) => {
            const number = String(index + 1);
            const rowError = errors?.rows?.[index]?.message;
            const errorId = ids.method(mode, index, 'error');
            return (
              <fieldset
                className="flex flex-col gap-2 rounded-field border border-border p-3"
                key={field.id}
              >
                <legend className="px-1 text-label">
                  {t(($) => $.page.policies.form.row, { number })}
                </legend>
                <div className="flex flex-wrap gap-4">
                  {METHODS.map((method) => (
                    <label
                      className="flex items-center gap-2"
                      htmlFor={ids.method(mode, index, method)}
                      key={method}
                    >
                      <input
                        aria-describedby={rowError ? errorId : undefined}
                        aria-invalid={rowError !== undefined}
                        className="size-5"
                        id={ids.method(mode, index, method)}
                        type="checkbox"
                        {...form.register(methodField(mode, index, method))}
                      />
                      {t(($) => $.page.policies.methods[method])}
                    </label>
                  ))}
                </div>
                <Messages id={errorId} messages={rowError ? [rowError] : []} />
                <div>
                  <Button
                    onClick={() => {
                      rows.remove(index);
                    }}
                    type="button"
                    variant="outline"
                  >
                    <Trash2 aria-hidden="true" />
                    {t(($) => $.page.policies.form.removeRow, { number })}
                  </Button>
                </div>
              </fieldset>
            );
          })}
          <div className="flex flex-wrap items-center gap-3">
            <Button
              disabled={rows.fields.length >= MAX_ROWS}
              onClick={() => {
                rows.append(emptyRow());
              }}
              type="button"
              variant="outline"
            >
              <Plus aria-hidden="true" />
              {t(($) => $.page.policies.form.addRow)}
            </Button>
            {rows.fields.length >= MAX_ROWS && (
              <p className="text-muted-foreground">
                {t(($) => $.page.policies.form.maxRows, { count: MAX_ROWS })}
              </p>
            )}
          </div>
        </fieldset>

        {variantList.length > 0 && (
          <p className="text-muted-foreground">
            {t(($) => $.page.policies.form.variants, {
              types: both.format(
                variantList.map((type) => t(($) => $.page.policies.form.punchTypes[type])),
              ),
            })}
          </p>
        )}
        <Messages messages={server} />
      </div>
    </fieldset>
  );
}

/** The errors of a 400 of the API by where the form shows them: the name, a mode, or the rest under the form. */
export function placeErrors(errors: Record<string, string[]>): {
  name: string[];
  modes: Partial<Record<Mode, string[]>>;
  general: string[];
} {
  const placed = {
    name: [] as string[],
    modes: {} as Partial<Record<Mode, string[]>>,
    general: [] as string[],
  };
  for (const [path, messages] of Object.entries(errors)) {
    if (path === 'name') {
      placed.name.push(...messages);
      continue;
    }

    const mode = MODE_PATH.exec(path)?.[1] as Mode | undefined;
    if (mode !== undefined) {
      placed.modes[mode] = [...(placed.modes[mode] ?? []), ...messages];
      continue;
    }

    placed.general.push(...messages);
  }

  return placed;
}
