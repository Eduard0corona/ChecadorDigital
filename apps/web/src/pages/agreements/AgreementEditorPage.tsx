import {
  agreementVersionsGet,
  agreementsPublish,
  agreementsSaveDraft,
  getAgreementsGetQueryKey,
  getAgreementsListQueryKey,
  type AgreementDraftEdit,
  type AgreementVersionSummary,
  type AgreementView,
  type ApiProblem,
  type DocumentSectionState,
  type PublishAgreementDraft,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleAlert, CircleCheck, CircleDashed } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey } from '../../app/idempotency';
import { useHoldsOverOthers } from '../../app/session';
import { useEmployer } from '../employers/employer';
import { LoadingRows } from '../schedules/SchedulesPage';
import { Messages } from '../schedules/NewSchedulePage';
import {
  AGREEMENTS,
  DRAFT_MAX,
  LEGAL_NAME_VARIABLE,
  REFERENCE_ZONE,
  TITLE_MAX,
  agreementQuery,
  appendBlock,
  applyFormat,
  createdOf,
  insertAt,
  isVersionStatus,
  sectionHeading,
  shortSha,
  skeletonOf,
  useAgreement,
  variableProblems,
  versionPath,
  type Edited,
  type Format,
} from './agreement';
import { DpaNotAcceptedNotice, isDpaNotAccepted } from './DpaNotice';
import { MarkdownView, PhoneFrame } from './Markdown';
import { VIEW_PERMISSION, progressPath } from './progress';

const ids = { title: 'convenio-titulo', draft: 'convenio-texto' } as const;

const FORMATS: readonly Format[] = ['heading', 'list', 'bold'];

type Translate = ReturnType<typeof useTranslation>['t'];

const both = new Intl.ListFormat('es-MX', { type: 'conjunction' });

/** Variables in words: "{a}, {b} y {c}". */
const named = (names: string[]) => both.format(names.map((name) => `{${name}}`));

/** What the API answered to a save or a publication that the page shows in its place. */
type Failure =
  /** Someone else saved first (412); `reload` is the failure of the read of what they saved, when the person asked for it and it failed. */
  | { kind: 'changed'; reload?: ApiProblem }
  | { kind: 'notFound' }
  | { kind: 'sections' }
  | { kind: 'variables' }
  | { kind: 'noDraft' }
  | { kind: 'other'; problem: ApiProblem };

/** What happened to the last save or publication, shown next to the button that did it. */
type Outcome =
  | { at: 'save' | 'publish'; failure: Failure }
  | { at: 'save'; saved: true }
  | { at: 'publish'; published: { number: string; substantial: boolean } };

/** Why "Publicar" is disabled, in the order the person fixes it; null when it may publish. */
type Blocked = 'unsaved' | 'noDraft' | 'sections' | 'variables' | null;

/** The frame of the page while the agreement is read, or when it could not be. */
function Frame({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  return (
    <section className="flex max-w-3xl flex-col gap-4">
      {children}
      <div>
        <Link className="text-primary underline underline-offset-4" to={AGREEMENTS}>
          {t(($) => $.page.agreements.editor.back)}
        </Link>
      </div>
    </section>
  );
}

/**
 * UX-097, the editor of the agreement of an employer (RF-ADM-013, NRM-014, NRM-015, PRV-007; BLK-F1-020 part 20i-1): its title and the draft of its next
 * version in Markdown with limited formatting and insertable variables, the live list of the mandatory sections as the API detects them in the saved
 * draft, a preview on a phone, the publication with the question of a substantial change, and the published versions. Whoever reads the progress of
 * its acceptance (`Agreement.View`, which the administrator holds) gets the way to it (part 20i-2).
 */
export function AgreementEditorPage() {
  const { t } = useTranslation();
  const { agreementId = '' } = useParams();
  const agreement = useAgreement(agreementId);

  // A read that fails once there is an agreement on the page (after a 412 or a refused publication) keeps the editor, and the text the person has not
  // saved with it: only a page that has read nothing shows the error.
  if (agreement.data !== undefined) {
    return <Editor agreement={agreement.data} />;
  }

  if (agreement.isPending) {
    return (
      <Frame>
        <LoadingRows />
      </Frame>
    );
  }

  return (
    <Frame>
      {agreement.error.status === 404 ? (
        <p className="rounded-card border border-border p-4" role="alert">
          {t(($) => $.page.agreements.editor.notFound)}
        </p>
      ) : (
        <ErrorState
          onRetry={() => void agreement.refetch()}
          supportCode={agreement.error.supportCode}
        />
      )}
    </Frame>
  );
}

/** The message of a failure that has no field. */
function FailureMessage({
  failure,
  onReload,
  reloading,
}: {
  failure: Failure;
  onReload: () => void;
  reloading: boolean;
}) {
  const { t } = useTranslation();
  if (failure.kind === 'other') {
    return isDpaNotAccepted(failure.problem) ? (
      <DpaNotAcceptedNotice variant="refused" />
    ) : (
      <ErrorState supportCode={failure.problem.supportCode} />
    );
  }

  const message =
    failure.kind === 'changed'
      ? t(($) => $.page.agreements.editor.failures.changed)
      : failure.kind === 'notFound'
        ? t(($) => $.page.agreements.editor.notFound)
        : failure.kind === 'sections'
          ? t(($) => $.page.agreements.editor.failures.sections)
          : failure.kind === 'variables'
            ? t(($) => $.page.agreements.editor.failures.variables)
            : t(($) => $.page.agreements.editor.failures.noDraft);
  return (
    <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="alert">
      <p className="max-w-prose">{message}</p>
      {failure.kind === 'changed' && failure.reload !== undefined && (
        <p className="max-w-prose">
          {t(($) => $.page.agreements.editor.failures.reloadFailed)}
          {failure.reload.supportCode &&
            ` ${t(($) => $.state.error.supportCode, { code: failure.reload.supportCode })}`}
        </p>
      )}
      {failure.kind === 'changed' && (
        <div>
          <Button
            aria-busy={reloading}
            disabled={reloading}
            onClick={onReload}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.agreements.editor.failures.reload)}
          </Button>
        </div>
      )}
    </div>
  );
}

/** The version in force of an agreement, if one is (versions come newest first). */
const inForceOf = (agreement: AgreementView) =>
  agreement.versions.find((version) => version.status === 'Published');

/** The version the form of the editor stands on: its ETag, and the title and draft it saved. */
interface Base {
  etag: string;
  title: string;
  draftMarkdown: string;
}

const baseOf = (view: AgreementView): Base => ({
  etag: view.etag,
  title: view.title,
  draftMarkdown: view.draftMarkdown ?? '',
});

/** The form of an agreement read: its title and draft, standing on that version. */
const valuesOf = (view: AgreementView) => {
  const base = baseOf(view);
  return { title: base.title, draftMarkdown: base.draftMarkdown, base };
};

/** Whether the person changed the title or the draft from the version the form stands on. */
const changedFrom = (values: { title: string; draftMarkdown: string; base: Base }) =>
  values.title.trim() !== values.base.title || values.draftMarkdown !== values.base.draftMarkdown;

/**
 * The editor of an agreement read from the API. Its form holds the title and the draft, and the version they stand on (`base`), which change together:
 * - A newer read (the page opened again with an older copy in memory, a read in the background, or after a failed publication) replaces the form while
 *   the person has no changes of their own, so it never shows someone else's draft as changes of theirs nor saves an old text over it.
 * - With changes of their own the form keeps its text and its version: a save over a draft they never saw gets 412, they load what was saved, and their
 *   text then stands on that version until they save it over it or discard it, so nothing they wrote is lost.
 * Every change carries the ETag of that version (If-Match) and its Idempotency-Key.
 */
function Editor({ agreement }: { agreement: AgreementView }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const headingId = useId();
  const created = createdOf(useLocation().state);
  const employer = useEmployer(agreement.employerId);
  const employerName = employer.data?.legalName;
  const textarea = useRef<HTMLTextAreaElement | null>(null);
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const [reloading, setReloading] = useState(false);
  const inForce = inForceOf(agreement);
  const canSeeProgress = useHoldsOverOthers(VIEW_PERMISSION);

  const schema = useMemo(
    () =>
      z.object({
        title: z
          .string()
          .trim()
          .min(
            1,
            t(($) => $.page.agreements.editor.form.nameError),
          )
          .max(
            TITLE_MAX,
            t(($) => $.page.agreements.editor.form.nameError),
          ),
        draftMarkdown: z.string().refine(
          (text) => text.trim().length > 0 && text.length <= DRAFT_MAX,
          t(($) => $.page.agreements.editor.form.draftError),
        ),
        base: z.object({ etag: z.string(), title: z.string(), draftMarkdown: z.string() }),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: valuesOf(agreement),
  });
  const title = useWatch({ control: form.control, name: 'title' });
  const draft = useWatch({ control: form.control, name: 'draftMarkdown' });
  const base = useWatch({ control: form.control, name: 'base' });
  const dirty = changedFrom({ title, draftMarkdown: draft, base });

  // A newer read the person has not written over becomes what the form shows and stands on.
  useEffect(() => {
    if (agreement.etag !== base.etag && !dirty) {
      form.reset(valuesOf(agreement));
    }
  }, [agreement, base.etag, dirty, form]);

  // What the API answered to a save or a publication becomes the version the form stands on. What the person wrote while it was on its way (the text
  // differs from what was sent, or from the version published) stays in the editor over that version, as changes not saved; otherwise the editor shows
  // what was saved.
  const refresh = (view: AgreementView, sent?: AgreementDraftEdit) => {
    queryClient.setQueryData(getAgreementsGetQueryKey(view.id), view);
    void queryClient.invalidateQueries({ queryKey: getAgreementsListQueryKey() });
    const now = form.getValues();
    const wroteSince =
      sent === undefined
        ? changedFrom(now)
        : now.title.trim() !== (sent.title ?? '') || now.draftMarkdown !== sent.draftMarkdown;
    if (wroteSince) {
      form.setValue('base', baseOf(view));
    } else {
      form.reset(valuesOf(view));
    }
  };
  // The person was told someone else saved first: their text stays in the editor and stands on the version read now, so the next save goes over it
  // (with no changes of their own, the editor shows that version). Saving waits for that read, or it would go with the ETag it already knows is old; a
  // read that fails keeps the version and says so where it was asked.
  const reload = () => {
    const at = outcome?.at ?? 'save';
    setReloading(true);
    void queryClient
      .query({ ...agreementQuery(agreement.id), staleTime: 0 })
      .then(
        (view) => {
          setOutcome(null);
          if (changedFrom(form.getValues())) {
            form.setValue('base', baseOf(view));
          } else {
            form.reset(valuesOf(view));
          }
        },
        (error: unknown) => {
          setOutcome({ at, failure: { kind: 'changed', reload: error as ApiProblem } });
        },
      )
      .finally(() => {
        setReloading(false);
      });
  };
  /** The failures both writes share: someone else changed it, it no longer exists, or something the page cannot place. */
  const sharedFailure = (error: ApiProblem): Failure =>
    error.status === 412
      ? { kind: 'changed' }
      : error.status === 404
        ? { kind: 'notFound' }
        : { kind: 'other', problem: error };

  /** Changes the draft where the cursor is, and leaves the cursor where the change says. */
  const edit = (change: (text: string, start: number, end: number) => Edited) => {
    const element = textarea.current;
    const text = form.getValues('draftMarkdown');
    const next = change(
      text,
      element?.selectionStart ?? text.length,
      element?.selectionEnd ?? text.length,
    );
    form.setValue('draftMarkdown', next.text, {
      shouldDirty: true,
      shouldValidate: form.formState.submitCount > 0,
    });
    if (element !== null) {
      element.focus();
      element.setSelectionRange(next.selectionStart, next.selectionEnd);
    }
  };

  const saveKey = useIdempotencyKey();
  const save = useMutation<AgreementView, ApiProblem, AgreementDraftEdit>({
    mutationFn: (edit) =>
      agreementsSaveDraft(agreement.id, edit, {
        headers: {
          'If-Match': base.etag,
          'Idempotency-Key': saveKey({ etag: base.etag, ...edit }),
        },
      }),
    onSuccess: (view, sent) => {
      saveKey.reset();
      refresh(view, sent);
      setOutcome({ at: 'save', saved: true });
    },
    onError: (error) => {
      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      if (Object.keys(errors).length === 0) {
        setOutcome({ at: 'save', failure: sharedFailure(error) });
        return;
      }

      const rest: string[] = [];
      for (const [path, messages] of Object.entries(errors)) {
        if (path === 'title' || path === 'draftMarkdown') {
          form.setError(path, { message: messages.join(' ') }, { shouldFocus: true });
        } else {
          rest.push(...messages);
        }
      }

      setGeneral(rest);
    },
  });

  // The next version starts from the text of the one in force, read once when the person asks for it.
  const startFromVersion = useMutation<string, ApiProblem, AgreementVersionSummary>({
    mutationFn: async (version) =>
      (await agreementVersionsGet(agreement.id, version.id)).contentMarkdown,
    onSuccess: (text) => {
      edit(() => ({ text, selectionStart: 0, selectionEnd: 0 }));
    },
    onError: (error) => {
      setOutcome({ at: 'save', failure: sharedFailure(error) });
    },
  });

  const draftField = form.register('draftMarkdown');
  const current = variableProblems(draft, agreement.variables);
  const savedProblems = variableProblems(agreement.draftMarkdown ?? '', agreement.variables);
  const missing = agreement.draftSections.filter((section) => !section.present);
  const blocked: Blocked = dirty
    ? 'unsaved'
    : agreement.draftMarkdown === null
      ? 'noDraft'
      : missing.length > 0
        ? 'sections'
        : savedProblems.unavailable.length > 0
          ? 'variables'
          : null;
  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? (['title', 'draftMarkdown'] as const).flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: field === 'title' ? ids.title : ids.draft, message }] : [];
        })
      : [];
  const describe = (name: string) =>
    agreement.variables.find((variable) => variable.key === name)?.description;

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-6">
      <header className="flex flex-col gap-2">
        <h1 className="text-title font-semibold" id={headingId}>
          {agreement.title}
        </h1>
        <p>
          {t(($) => $.page.agreements.editor.employer, {
            name: employerName ?? t(($) => $.page.agreements.editor.employerUnknown),
          })}
        </p>
        <p className="text-muted-foreground">
          {inForce === undefined
            ? t(($) => $.page.agreements.editor.noVersion)
            : t(($) => $.page.agreements.editor.inForce, {
                number: String(inForce.versionNumber),
                date: formatDate(inForce.publishedAt, REFERENCE_ZONE),
              })}
        </p>
        <div className="flex flex-wrap gap-x-6 gap-y-2">
          <Link className="text-primary underline underline-offset-4" to={AGREEMENTS}>
            {t(($) => $.page.agreements.editor.back)}
          </Link>
          {canSeeProgress && (
            <Link
              className="text-primary underline underline-offset-4"
              to={progressPath(agreement.id)}
            >
              {t(($) => $.page.agreements.progress.open)}
            </Link>
          )}
        </div>
      </header>
      {created && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.agreements.editor.created)}
        </p>
      )}

      <div className="grid gap-6 lg:grid-cols-[minmax(0,1fr)_24rem]">
        <div className="flex min-w-0 flex-col gap-4">
          <FormErrorSummary errors={summary} />
          <form
            aria-label={t(($) => $.page.agreements.editor.form.label)}
            className="flex flex-col gap-4"
            noValidate
            onSubmit={(event) =>
              void form.handleSubmit((values) => {
                setOutcome(null);
                setGeneral([]);
                save.mutate({ title: values.title, draftMarkdown: values.draftMarkdown });
              })(event)
            }
          >
            <FormField
              error={errors.title?.message}
              id={ids.title}
              label={t(($) => $.page.agreements.editor.form.name)}
              required
            >
              {(control) => (
                <input
                  autoComplete="off"
                  className={controlClasses}
                  maxLength={TITLE_MAX}
                  {...control}
                  {...form.register('title')}
                />
              )}
            </FormField>

            <FormatToolbar
              onFormat={(format) => {
                edit((text, start, end) => applyFormat(text, start, end, format));
              }}
            />

            <FormField
              description={t(($) => $.page.agreements.editor.form.draftHelp)}
              error={errors.draftMarkdown?.message}
              id={ids.draft}
              label={t(($) => $.page.agreements.editor.form.draft)}
              required
            >
              {(control) => (
                <textarea
                  className={`${controlClasses} min-h-96 py-2 font-mono text-body-dense`}
                  spellCheck
                  {...control}
                  {...draftField}
                  ref={(element) => {
                    draftField.ref(element);
                    textarea.current = element;
                  }}
                />
              )}
            </FormField>

            {draft.trim().length === 0 && (
              <div className="flex flex-col gap-2 rounded-card border border-border p-4">
                <p>{t(($) => $.page.agreements.editor.form.empty)}</p>
                <div className="flex flex-wrap gap-2">
                  <Button
                    onClick={() => {
                      edit(() => {
                        const text = skeletonOf(agreement.draftSections);
                        // The cursor goes under the first heading, where its text is written.
                        const caret = text.indexOf('\n') + 2;
                        return { text, selectionStart: caret, selectionEnd: caret };
                      });
                    }}
                    type="button"
                    variant="outline"
                  >
                    {t(($) => $.page.agreements.editor.form.startFromSections)}
                  </Button>
                  {inForce !== undefined && (
                    <Button
                      aria-busy={startFromVersion.isPending}
                      disabled={startFromVersion.isPending}
                      onClick={() => {
                        startFromVersion.mutate(inForce);
                      }}
                      type="button"
                      variant="outline"
                    >
                      {t(($) => $.page.agreements.editor.form.startFromVersion, {
                        number: String(inForce.versionNumber),
                      })}
                    </Button>
                  )}
                </div>
              </div>
            )}

            {current.unknown.length > 0 && (
              <Messages
                messages={[
                  t(($) => $.page.agreements.editor.form.unknownVariables, {
                    names: named(current.unknown),
                  }),
                ]}
              />
            )}
            {current.unavailable.length > 0 && (
              <Messages
                messages={[
                  t(($) => $.page.agreements.editor.form.unavailableVariables, {
                    names: named(current.unavailable),
                  }),
                ]}
              />
            )}

            <Variables
              onInsert={(key) => {
                edit((text, start, end) => insertAt(text, start, end, `{${key}}`));
              }}
              variables={agreement.variables}
            />

            <Messages messages={general} />
            <div className="flex flex-wrap items-center gap-2">
              <Button
                aria-busy={save.isPending || reloading}
                disabled={save.isPending || reloading}
                type="submit"
              >
                {t(($) => $.page.agreements.editor.form.save)}
              </Button>
              <Button
                disabled={!dirty || save.isPending}
                onClick={() => {
                  setOutcome(null);
                  setGeneral([]);
                  form.reset(valuesOf(agreement));
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.agreements.editor.form.discard)}
              </Button>
              {dirty && (
                <p className="text-muted-foreground">
                  {t(($) => $.page.agreements.editor.form.unsaved)}
                </p>
              )}
            </div>
            {outcome?.at === 'save' && 'saved' in outcome && (
              <p className="rounded-card border border-border p-4" role="status">
                {t(($) => $.page.agreements.editor.form.saved)}
              </p>
            )}
            {outcome?.at === 'save' && 'failure' in outcome && (
              <FailureMessage failure={outcome.failure} onReload={reload} reloading={reloading} />
            )}
          </form>
        </div>

        <div className="flex min-w-0 flex-col gap-6">
          <Checklist
            dirty={dirty}
            draft={draft}
            onAdd={(section) => {
              edit((text) => appendBlock(text, sectionHeading(section)));
            }}
            sections={agreement.draftSections}
          />
          <Publish
            agreement={agreement}
            blocked={blocked}
            etag={base.etag}
            onFailure={(failure) => {
              setOutcome({ at: 'publish', failure });
            }}
            onPublished={(view) => {
              refresh(view);
              const version = view.versions[0];
              setOutcome({
                at: 'publish',
                published: {
                  number: String(version?.versionNumber ?? ''),
                  substantial: version?.isSubstantial ?? true,
                },
              });
            }}
            onStart={() => {
              setOutcome(null);
            }}
            sharedFailure={sharedFailure}
          />
          {outcome?.at === 'publish' && 'published' in outcome && (
            <p className="rounded-card border border-border p-4" role="status">
              {outcome.published.substantial
                ? t(($) => $.page.agreements.editor.publish.publishedSubstantial, {
                    number: outcome.published.number,
                  })
                : t(($) => $.page.agreements.editor.publish.publishedMinor, {
                    number: outcome.published.number,
                  })}
            </p>
          )}
          {outcome?.at === 'publish' && 'failure' in outcome && (
            <FailureMessage failure={outcome.failure} onReload={reload} reloading={reloading} />
          )}
          <Preview
            draft={draft}
            variable={(name) => (
              <mark className="rounded-sm bg-accent px-1 text-foreground">
                {name === LEGAL_NAME_VARIABLE && employerName !== undefined
                  ? employerName
                  : `[${describe(name) ?? name}]`}
              </mark>
            )}
          />
        </div>
      </div>

      <Versions agreement={agreement} />
    </section>
  );
}

/** The formats of the text (UX-097: "títulos, listas, negritas"), applied where the cursor is; the privacy notice uses them too (part 20i-3). */
export function FormatToolbar({ onFormat }: { onFormat: (format: Format) => void }) {
  const { t } = useTranslation();
  return (
    <div
      aria-label={t(($) => $.page.agreements.editor.form.format.label)}
      className="flex flex-wrap gap-2"
      role="group"
    >
      {FORMATS.map((format) => (
        <Button
          key={format}
          onClick={() => {
            onFormat(format);
          }}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.agreements.editor.form.format[format])}
        </Button>
      ))}
    </div>
  );
}

/**
 * The variables of a document (`variables` of the API, the agreement's or the privacy notice's): the ones the API fills when it publishes are inserted
 * where the cursor is; the others are listed apart, since a draft that uses them is saved but not published (422 `TemplateVariableUnavailable`).
 */
export function Variables({
  variables,
  onInsert,
}: {
  variables: AgreementView['variables'];
  onInsert: (key: string) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const unavailableId = useId();
  const available = variables.filter((variable) => variable.available);
  const unavailable = variables.filter((variable) => !variable.available);
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="font-semibold" id={headingId}>
        {t(($) => $.page.agreements.editor.variables.heading)}
      </h2>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.agreements.editor.variables.help)}
      </p>
      <ul className="flex flex-col gap-2">
        {available.map((variable) => (
          <li className="flex flex-wrap items-center gap-2" key={variable.key}>
            <Button
              aria-label={t(($) => $.page.agreements.editor.variables.insert, {
                key: `{${variable.key}}`,
                description: variable.description,
              })}
              onClick={() => {
                onInsert(variable.key);
              }}
              type="button"
              variant="outline"
            >
              <code>{`{${variable.key}}`}</code>
            </Button>
            <span>{variable.description}</span>
          </li>
        ))}
      </ul>
      {unavailable.length > 0 && (
        <>
          <h3 className="font-semibold" id={unavailableId}>
            {t(($) => $.page.agreements.editor.variables.unavailableHeading)}
          </h3>
          <p className="max-w-prose text-muted-foreground">
            {t(($) => $.page.agreements.editor.variables.unavailableHelp)}
          </p>
          <ul aria-labelledby={unavailableId} className="flex list-disc flex-col gap-1 pl-6">
            {unavailable.map((variable) => (
              <li key={variable.key}>
                <code>{`{${variable.key}}`}</code> · {variable.description}
              </li>
            ))}
          </ul>
        </>
      )}
    </section>
  );
}

/**
 * The live list of the mandatory sections (UX-097, NRM-015; the six of art. 15 of the full privacy notice, PRV-004): what the API detected in the saved
 * draft (`draftSections`, `fullDraftSections`), each with an icon and its state in words, never color alone (09 §2.4). A section whose heading is not in
 * the text yet can be added at its end, with the anchor the API reads. `help` gives the example of an anchor of the document.
 */
export function Checklist({
  sections,
  draft,
  dirty,
  onAdd,
  help,
}: {
  sections: DocumentSectionState[];
  draft: string;
  dirty: boolean;
  onAdd: (section: DocumentSectionState) => void;
  help?: string;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const done = sections.filter((section) => section.present).length;
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="font-semibold" id={headingId}>
        {t(($) => $.page.agreements.editor.sections.heading)}
      </h2>
      <p className="tabular-nums">
        {t(($) => $.page.agreements.editor.sections.progress, {
          done,
          total: sections.length,
        })}
      </p>
      {dirty && (
        <p className="text-muted-foreground">{t(($) => $.page.agreements.editor.sections.stale)}</p>
      )}
      <ul aria-labelledby={headingId} className="flex flex-col gap-2">
        {sections.map((section) => (
          <li className="flex flex-wrap items-center gap-2" key={section.key}>
            {section.present ? (
              <CircleCheck aria-hidden="true" className="size-5 shrink-0 text-status-valid" />
            ) : (
              <CircleDashed aria-hidden="true" className="size-5 shrink-0 text-status-incomplete" />
            )}
            <span className="flex min-w-0 flex-1 flex-col">
              <span>{section.name}</span>
              <span className="text-note text-muted-foreground">
                {section.present
                  ? t(($) => $.page.agreements.editor.sections.done)
                  : t(($) => $.page.agreements.editor.sections.missing)}
              </span>
            </span>
            {!section.present && !draft.includes(`{#${section.key}}`) && (
              <Button
                aria-label={t(($) => $.page.agreements.editor.sections.addSection, {
                  name: section.name,
                })}
                onClick={() => {
                  onAdd(section);
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.agreements.editor.sections.add)}
              </Button>
            )}
          </li>
        ))}
      </ul>
      <p className="text-note text-muted-foreground">
        {help ?? t(($) => $.page.agreements.editor.sections.help)}
      </p>
    </section>
  );
}

/** Why "Publicar" is disabled, in words. */
function blockedText(t: Translate, blocked: Exclude<Blocked, null>): string {
  switch (blocked) {
    case 'unsaved':
      return t(($) => $.page.agreements.editor.publish.reasons.unsaved);
    case 'noDraft':
      return t(($) => $.page.agreements.editor.publish.reasons.noDraft);
    case 'sections':
      return t(($) => $.page.agreements.editor.publish.reasons.sections);
    case 'variables':
      return t(($) => $.page.agreements.editor.publish.reasons.variables);
  }
}

/**
 * The publication of the saved draft (07: POST /agreements/{id}/publish). "Publicar" stays disabled until every mandatory section is there (NRM-015)
 * and while there are changes not saved, so what is published is the draft whose list the person saw. It then asks "¿Es un cambio sustancial? Todas las
 * personas tendrán que aceptarlo de nuevo." (PRV-007) and sends the answer as `isSubstantial`. The first version is always substantial (the API says so
 * whatever it receives), so it only says so and sends `true`.
 */
function Publish({
  agreement,
  blocked,
  etag,
  onStart,
  onPublished,
  onFailure,
  sharedFailure,
}: {
  agreement: AgreementView;
  blocked: Blocked;
  /** The ETag of the version the form of the editor stands on, which the publication sends as If-Match. */
  etag: string;
  onStart: () => void;
  onPublished: (view: AgreementView) => void;
  onFailure: (failure: Failure) => void;
  sharedFailure: (error: ApiProblem) => Failure;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const headingId = useId();
  const reasonId = useId();
  const questionId = useId();
  const helpId = useId();
  const answerErrorId = useId();
  // The question is asked about one version of the draft: saving it again (another ETag) closes it.
  const [askedAt, setAskedAt] = useState<string | null>(null);
  const [answer, setAnswer] = useState<'yes' | 'no' | null>(null);
  const [answerError, setAnswerError] = useState<string | null>(null);
  const question = useRef<HTMLElement | null>(null);
  const first = agreement.versions.length === 0;
  const next = String(Number(agreement.versions[0]?.versionNumber ?? 0) + 1);
  const open = askedAt === etag && blocked === null;

  useEffect(() => {
    if (open) {
      question.current?.focus();
    }
  }, [open]);

  const key = useIdempotencyKey();
  const publish = useMutation<AgreementView, ApiProblem, PublishAgreementDraft>({
    mutationFn: (draft) =>
      agreementsPublish(agreement.id, draft, {
        headers: {
          'If-Match': etag,
          'Idempotency-Key': key({ etag, ...draft }),
        },
      }),
    onSuccess: (view) => {
      key.reset();
      setAskedAt(null);
      setAnswer(null);
      onPublished(view);
    },
    onError: (error) => {
      const fields = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const substantial = fields.isSubstantial;
      if (substantial !== undefined) {
        setAnswerError(substantial.join(' '));
        return;
      }

      setAskedAt(null);
      if (error.code === 'AgreementSectionsMissing' || error.code === 'InvalidStateTransition') {
        // The list (or the draft) the person saw is not the one the API holds: it is read again.
        void queryClient.invalidateQueries({ queryKey: getAgreementsGetQueryKey(agreement.id) });
        onFailure({
          kind: error.code === 'AgreementSectionsMissing' ? 'sections' : 'noDraft',
        });
        return;
      }

      onFailure(
        error.code === 'TemplateVariableUnavailable' ? { kind: 'variables' } : sharedFailure(error),
      );
    },
  });

  const cancel = () => {
    setAskedAt(null);
    setAnswer(null);
    setAnswerError(null);
  };

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="font-semibold" id={headingId}>
        {t(($) => $.page.agreements.editor.publish.heading)}
      </h2>
      <p className="max-w-prose" id={reasonId}>
        {blocked === null
          ? t(($) => $.page.agreements.editor.publish.ready)
          : blockedText(t, blocked)}
      </p>
      {!open ? (
        <div>
          <Button
            aria-describedby={reasonId}
            disabled={blocked !== null || publish.isPending}
            onClick={() => {
              onStart();
              setAnswerError(null);
              setAskedAt(etag);
            }}
            type="button"
          >
            {t(($) => $.page.agreements.editor.publish.button)}
          </Button>
        </div>
      ) : first ? (
        <div
          aria-labelledby={questionId}
          className="flex flex-col gap-3 rounded-card border border-border p-4"
          ref={(element) => {
            question.current = element;
          }}
          role="group"
          tabIndex={-1}
        >
          <p className="max-w-prose" id={questionId}>
            {t(($) => $.page.agreements.editor.publish.first)}
          </p>
          <div className="flex flex-wrap gap-2">
            <Button
              aria-busy={publish.isPending}
              disabled={publish.isPending}
              onClick={() => {
                publish.mutate({ isSubstantial: true });
              }}
              type="button"
            >
              {t(($) => $.page.agreements.editor.publish.confirm, { number: next })}
            </Button>
            <Button disabled={publish.isPending} onClick={cancel} type="button" variant="outline">
              {t(($) => $.page.agreements.editor.publish.cancel)}
            </Button>
          </div>
        </div>
      ) : (
        <form
          className="flex flex-col gap-3"
          noValidate
          onSubmit={(event) => {
            event.preventDefault();
            if (answer === null) {
              setAnswerError(t(($) => $.page.agreements.editor.publish.answerError));
              return;
            }

            setAnswerError(null);
            publish.mutate({ isSubstantial: answer === 'yes' });
          }}
        >
          <fieldset
            aria-describedby={answerError === null ? helpId : `${helpId} ${answerErrorId}`}
            aria-invalid={answerError === null ? undefined : true}
            className="flex flex-col gap-2 rounded-card border border-border p-4"
            ref={(element) => {
              question.current = element;
            }}
            tabIndex={-1}
          >
            <legend className="px-1 font-semibold">
              {t(($) => $.page.agreements.editor.publish.question)}
            </legend>
            <p className="max-w-prose" id={helpId}>
              {t(($) => $.page.agreements.editor.publish.questionHelp)}
            </p>
            {(['yes', 'no'] as const).map((value) => (
              <label className="flex min-h-touch items-center gap-2" key={value}>
                <input
                  checked={answer === value}
                  className="size-5 shrink-0"
                  name="substantial"
                  onChange={() => {
                    setAnswer(value);
                    setAnswerError(null);
                  }}
                  type="radio"
                  value={value}
                />
                {value === 'yes'
                  ? t(($) => $.page.agreements.editor.publish.yes)
                  : t(($) => $.page.agreements.editor.publish.no)}
              </label>
            ))}
            {answerError !== null && (
              <p
                className="flex items-center gap-1 text-label text-status-danger"
                id={answerErrorId}
              >
                <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
                {answerError}
              </p>
            )}
          </fieldset>
          <div className="flex flex-wrap gap-2">
            <Button aria-busy={publish.isPending} disabled={publish.isPending} type="submit">
              {t(($) => $.page.agreements.editor.publish.confirm, { number: next })}
            </Button>
            <Button disabled={publish.isPending} onClick={cancel} type="button" variant="outline">
              {t(($) => $.page.agreements.editor.publish.cancel)}
            </Button>
          </div>
        </form>
      )}
    </section>
  );
}

/** The draft as a worker would read it on a phone (UX-097: "vista previa en celular"), as it is typed. `frame` names the document in the frame. */
export function Preview({
  draft,
  variable,
  frame,
}: {
  draft: string;
  variable: (name: string) => ReactNode;
  frame?: string;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h2 className="font-semibold" id={headingId}>
        {t(($) => $.page.agreements.editor.preview.heading)}
      </h2>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.agreements.editor.preview.help)}
      </p>
      <PhoneFrame label={frame ?? t(($) => $.page.agreements.editor.preview.frame)}>
        {draft.trim().length === 0 ? (
          <p className="text-muted-foreground">
            {t(($) => $.page.agreements.editor.preview.empty)}
          </p>
        ) : (
          <MarkdownView headingOffset={2} markdown={draft} variable={variable} />
        )}
      </PhoneFrame>
    </section>
  );
}

/** The state of a version in words; one this web does not know yet is shown as the API names it. */
export function versionStatusLabel(t: Translate, status: string): string {
  return isVersionStatus(status) ? t(($) => $.page.agreements.versions.statuses[status]) : status;
}

/**
 * The published versions of the agreement, newest first (`versions` of the API, read only): number, when (in the time of Mexico City), whether it was a
 * substantial change, its state and the start of its SHA-256, with the way to its exact text.
 */
function Versions({ agreement }: { agreement: AgreementView }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.agreements.versions.heading)}
      </h2>
      {agreement.versions.length === 0 ? (
        <p className="text-muted-foreground">{t(($) => $.page.agreements.versions.none)}</p>
      ) : (
        <div className="overflow-x-auto rounded-card border border-border">
          <table className="w-full border-collapse text-body-dense">
            <caption className="sr-only">{t(($) => $.page.agreements.versions.caption)}</caption>
            <thead className="bg-muted">
              <tr>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.agreements.versions.number)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.agreements.versions.publishedAt)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.agreements.versions.substantial)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.agreements.versions.status)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.agreements.versions.sha)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  <span className="sr-only">{t(($) => $.page.agreements.versions.actions)}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {agreement.versions.map((version) => {
                const number = String(version.versionNumber);
                return (
                  <tr className="border-t border-border" key={version.id}>
                    <td className="px-3 py-2 tabular-nums">{number}</td>
                    <td className="px-3 py-2 tabular-nums">
                      {formatDate(version.publishedAt, REFERENCE_ZONE)}{' '}
                      {formatTime(version.publishedAt, REFERENCE_ZONE)}
                    </td>
                    <td className="px-3 py-2">
                      {version.isSubstantial
                        ? t(($) => $.page.agreements.versions.yes)
                        : t(($) => $.page.agreements.versions.no)}
                    </td>
                    <td className="px-3 py-2">{versionStatusLabel(t, version.status)}</td>
                    <td className="px-3 py-2">
                      <code title={version.contentSha256}>{shortSha(version.contentSha256)}</code>
                    </td>
                    <td className="px-3 py-2">
                      <Link
                        aria-label={t(($) => $.page.agreements.versions.viewVersion, { number })}
                        className="text-primary underline underline-offset-4"
                        to={versionPath(agreement.id, version.id)}
                      >
                        {t(($) => $.page.agreements.versions.view)}
                      </Link>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
