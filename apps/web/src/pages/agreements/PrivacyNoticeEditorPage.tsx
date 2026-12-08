import {
  getPrivacyNoticesGetQueryKey,
  getPrivacyNoticesListQueryKey,
  privacyNoticeVersionsGet,
  privacyNoticesPublish,
  privacyNoticesSave,
  type ApiProblem,
  type PrivacyNoticeEdit,
  type PrivacyNoticeView,
  type PublishPrivacyNoticeDraft,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  cn,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleAlert } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from 'react';
import { useForm, useWatch, type FieldErrors } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey } from '../../app/idempotency';
import { useEmployer } from '../employers/employer';
import { LoadingRows } from '../schedules/SchedulesPage';
import { Messages } from '../schedules/NewSchedulePage';
import {
  DRAFT_MAX,
  LEGAL_NAME_VARIABLE,
  REFERENCE_ZONE,
  appendBlock,
  applyFormat,
  createdOf,
  insertAt,
  sectionHeading,
  shortSha,
  skeletonOf,
  variableProblems,
  type Edited,
} from './agreement';
import {
  Checklist,
  FormatToolbar,
  Preview,
  Variables,
  versionStatusLabel,
} from './AgreementEditorPage';
import {
  CONTACT_VARIABLE,
  DATA_CONTACT_MAX,
  NOTICE_KINDS,
  PRIVACY_NOTICES,
  contactValue,
  draftValue,
  inForceOf,
  isNoticeKind,
  nextNumberOf,
  privacyNoticeQuery,
  privacyNoticeVersionPath,
  publicationBlock,
  usePrivacyNotice,
  type NoticeBlocked,
  type NoticeKind,
} from './privacyNotice';

/** The fields of the form, in the order of the page: the contact, then the draft of each kind. */
const FIELDS = ['dataContact', 'fullDraftMarkdown', 'simplifiedDraftMarkdown'] as const;
type Field = (typeof FIELDS)[number];

/** The field of the draft of each kind. */
const DRAFT_FIELDS = {
  Full: 'fullDraftMarkdown',
  Simplified: 'simplifiedDraftMarkdown',
} as const satisfies Record<NoticeKind, Field>;

const ids: Record<Field, string> = {
  dataContact: 'aviso-contacto',
  fullDraftMarkdown: 'aviso-texto-integral',
  simplifiedDraftMarkdown: 'aviso-texto-simplificado',
};

/** The kind whose draft a field is; null for the contact. */
const kindOf = (field: Field): NoticeKind | null =>
  field === 'fullDraftMarkdown'
    ? 'Full'
    : field === 'simplifiedDraftMarkdown'
      ? 'Simplified'
      : null;

type Translate = ReturnType<typeof useTranslation>['t'];

const both = new Intl.ListFormat('es-MX', { type: 'conjunction' });

/** Variables in words: "{a}, {b} y {c}". */
const named = (names: string[]) => both.format(names.map((name) => `{${name}}`));

/** What the API answered to a save or a publication that the page shows in its place (a missing contact goes to its field). */
type Failure =
  /** Someone else saved first (412); `reload` is the failure of the read of what they saved, when the person asked for it and it failed. */
  | { kind: 'changed'; reload?: ApiProblem }
  | { kind: 'notFound' }
  | { kind: 'sections' }
  | { kind: 'variables' }
  | { kind: 'noDraft'; of: NoticeKind }
  | { kind: 'other'; problem: ApiProblem };

/** What happened to the last save or publication, shown next to the button that did it. */
type Outcome =
  | { at: 'save' | 'publish'; failure: Failure }
  | { at: 'save'; saved: true }
  | { at: 'publish'; published: { kind: NoticeKind; number: string; substantial: boolean } };

/** The values of the form from a notice read: what the API keeps, with an empty text where it keeps nothing. */
const textsOf = (notice: PrivacyNoticeView) => ({
  dataContact: notice.dataContact ?? '',
  fullDraftMarkdown: notice.fullDraftMarkdown ?? '',
  simplifiedDraftMarkdown: notice.simplifiedDraftMarkdown ?? '',
});

/** The version the form of the editor stands on: its ETag, and the contact and drafts it saved. */
interface Base {
  etag: string;
  dataContact: string;
  fullDraftMarkdown: string;
  simplifiedDraftMarkdown: string;
}

/** The form of a notice read: its contact and drafts, standing on that version. */
const valuesOf = (notice: PrivacyNoticeView) => {
  const texts = textsOf(notice);
  const base: Base = { etag: notice.etag, ...texts };
  return { ...texts, base };
};

/** Whether the person changed the contact or a draft from the version the form stands on. */
const changedFrom = (values: {
  dataContact: string;
  fullDraftMarkdown: string;
  simplifiedDraftMarkdown: string;
  base: Base;
}) =>
  values.dataContact.trim() !== values.base.dataContact ||
  values.fullDraftMarkdown !== values.base.fullDraftMarkdown ||
  values.simplifiedDraftMarkdown !== values.base.simplifiedDraftMarkdown;

/** A message that takes the focus when it appears (09 §8), so whoever acted hears it and lands next to what it offers. */
function FocusedMessage({
  role,
  className,
  children,
}: {
  role: 'status' | 'alert';
  className?: string;
  children: ReactNode;
}) {
  const element = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    element.current?.focus();
  }, []);
  return (
    <div className={className} ref={element} role={role} tabIndex={-1}>
      {children}
    </div>
  );
}

/** The frame of the page while the notice is read, or when it could not be. */
function Frame({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  return (
    <section className="flex max-w-3xl flex-col gap-4">
      {children}
      <div>
        <Link className="text-primary underline underline-offset-4" to={PRIVACY_NOTICES}>
          {t(($) => $.page.privacyNotices.editor.back)}
        </Link>
      </div>
    </section>
  );
}

/**
 * UX-097, the editor of the privacy notice of an employer (RF-ADM-014, PRV-004, PRV-007, PRV-036; BLK-F1-020 part 20i-3): the contact of the data,
 * without which neither notice is published, and the drafts of the full and of the simplified notice, one at a time, each with the formats, the
 * variables, a preview on a phone and its own publication; for the full one, the sections of art. 15 as the API detects them in the saved draft. Below,
 * the published versions of both kinds.
 */
export function PrivacyNoticeEditorPage() {
  const { t } = useTranslation();
  const { privacyNoticeId = '' } = useParams();
  const notice = usePrivacyNotice(privacyNoticeId);

  // A read that fails once there is a notice on the page (after a 412 or a refused publication) keeps the editor, and the text the person has not saved
  // with it: only a page that has read nothing shows the error.
  if (notice.data !== undefined) {
    return <Editor notice={notice.data} />;
  }

  if (notice.isPending) {
    return (
      <Frame>
        <LoadingRows />
      </Frame>
    );
  }

  return (
    <Frame>
      {notice.error.status === 404 ? (
        <p className="rounded-card border border-border p-4" role="alert">
          {t(($) => $.page.privacyNotices.editor.notFound)}
        </p>
      ) : (
        <ErrorState onRetry={() => void notice.refetch()} supportCode={notice.error.supportCode} />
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
    return (
      <FocusedMessage role="alert">
        <ErrorState supportCode={failure.problem.supportCode} />
      </FocusedMessage>
    );
  }

  const message =
    failure.kind === 'changed'
      ? t(($) => $.page.privacyNotices.editor.failures.changed)
      : failure.kind === 'notFound'
        ? t(($) => $.page.privacyNotices.editor.notFound)
        : failure.kind === 'sections'
          ? t(($) => $.page.privacyNotices.editor.failures.sections)
          : failure.kind === 'variables'
            ? t(($) => $.page.privacyNotices.editor.failures.variables)
            : t(($) => $.page.privacyNotices.editor.failures.noDraft, {
                kind: t(($) => $.page.privacyNotices.kindsInline[failure.of]),
              });
  return (
    <FocusedMessage
      className="flex flex-col gap-3 rounded-card border border-border p-4"
      role="alert"
    >
      <p className="max-w-prose">{message}</p>
      {failure.kind === 'changed' && failure.reload !== undefined && (
        <p className="max-w-prose">
          {t(($) => $.page.privacyNotices.editor.failures.reloadFailed)}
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
            {t(($) => $.page.privacyNotices.editor.failures.reload)}
          </Button>
        </div>
      )}
    </FocusedMessage>
  );
}

/** What a publication says it did: of which kind, which number, and what it means for the people of the employer. */
function publishedText(
  t: Translate,
  published: { kind: NoticeKind; number: string; substantial: boolean },
): string {
  const number = published.number;
  if (published.kind === 'Full') {
    return published.substantial
      ? t(($) => $.page.privacyNotices.editor.publish.published.FullSubstantial, { number })
      : t(($) => $.page.privacyNotices.editor.publish.published.FullMinor, { number });
  }

  return published.substantial
    ? t(($) => $.page.privacyNotices.editor.publish.published.SimplifiedSubstantial, { number })
    : t(($) => $.page.privacyNotices.editor.publish.published.SimplifiedMinor, { number });
}

/**
 * The editor of a notice read from the API. Its form holds the contact and both drafts, and the version they stand on (`base`), which change together:
 * - A newer read (the page opened again with an older copy in memory, a read in the background, or after a refused publication) replaces the form while
 *   the person has no changes of their own, so it never shows someone else's save as changes of theirs nor saves an old text over it.
 * - With changes of their own the form keeps its texts and its version: a save over a text they never saw gets 412, they load what was saved, and their
 *   texts then stand on that version until they save them over it or discard them.
 * A save sends the contact and both drafts (`PUT /privacy-notices/{id}` replaces the three) with the ETag of that version as If-Match, the only header
 * the endpoint takes; a blank text is sent as null, which leaves no contact or no draft of that kind. The contact is personal data: it travels only in
 * the body and is shown only on the page.
 */
function Editor({ notice }: { notice: PrivacyNoticeView }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const headingId = useId();
  const kindHelpId = useId();
  const created = createdOf(useLocation().state);
  const employer = useEmployer(notice.employerId);
  const employerName = employer.data?.legalName;
  const textarea = useRef<HTMLTextAreaElement | null>(null);
  const [kind, setKind] = useState<NoticeKind>('Full');
  const [shown, setShown] = useState<{ outcome: Outcome; seq: number } | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const focusOn = useRef<Field | null>(null);
  const [reloading, setReloading] = useState(false);
  const seq = useRef(0);
  const outcome = shown?.outcome ?? null;
  const show = (next: Outcome | null) => {
    seq.current += 1;
    setShown(next === null ? null : { outcome: next, seq: seq.current });
  };

  const schema = useMemo(
    () =>
      z.object({
        dataContact: z.string().refine(
          (text) => text.trim().length <= DATA_CONTACT_MAX,
          t(($) => $.page.privacyNotices.contact.error),
        ),
        fullDraftMarkdown: z.string().max(
          DRAFT_MAX,
          t(($) => $.page.privacyNotices.editor.form.draftError, {
            kind: t(($) => $.page.privacyNotices.kindsInline.Full),
          }),
        ),
        simplifiedDraftMarkdown: z.string().max(
          DRAFT_MAX,
          t(($) => $.page.privacyNotices.editor.form.draftError, {
            kind: t(($) => $.page.privacyNotices.kindsInline.Simplified),
          }),
        ),
        base: z.object({
          etag: z.string(),
          dataContact: z.string(),
          fullDraftMarkdown: z.string(),
          simplifiedDraftMarkdown: z.string(),
        }),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: valuesOf(notice),
  });
  const contact = useWatch({ control: form.control, name: 'dataContact' });
  const drafts: Record<NoticeKind, string> = {
    Full: useWatch({ control: form.control, name: 'fullDraftMarkdown' }),
    Simplified: useWatch({ control: form.control, name: 'simplifiedDraftMarkdown' }),
  };
  const base = useWatch({ control: form.control, name: 'base' });
  const fullDirty = drafts.Full !== base.fullDraftMarkdown;
  const dirty = changedFrom({
    dataContact: contact,
    fullDraftMarkdown: drafts.Full,
    simplifiedDraftMarkdown: drafts.Simplified,
    base,
  });

  // A newer read the person has not written over becomes what the form shows and stands on.
  useEffect(() => {
    if (notice.etag !== base.etag && !dirty) {
      form.reset(valuesOf(notice));
    }
  }, [notice, base.etag, dirty, form]);
  const field = DRAFT_FIELDS[kind];
  const inline = t(($) => $.page.privacyNotices.kindsInline[kind]);

  // A field with an error takes the focus once it is on the page, after the render that shows it (the draft of the other kind is shown first).
  useEffect(() => {
    const name = focusOn.current;
    if (name !== null) {
      focusOn.current = null;
      form.setFocus(name);
    }
  });

  /** Goes to the first field with an error, in the order of the page. */
  const goToError = (
    errors: FieldErrors<z.input<typeof schema>> | Partial<Record<Field, unknown>>,
  ) => {
    const first = FIELDS.find((name) => errors[name] !== undefined);
    if (first === undefined) {
      return;
    }

    const of = kindOf(first);
    if (of !== null) {
      setKind(of);
    }

    focusOn.current = first;
  };

  // What the API answered to a save or a publication becomes the version the form stands on. What the person wrote while it was on its way (the texts
  // differ from what was sent, or from the version published) stays in the editor over that version, as changes not saved; otherwise the editor shows
  // what was saved.
  const refresh = (view: PrivacyNoticeView, sent?: PrivacyNoticeEdit) => {
    queryClient.setQueryData(getPrivacyNoticesGetQueryKey(view.id), view);
    void queryClient.invalidateQueries({ queryKey: getPrivacyNoticesListQueryKey() });
    const now = form.getValues();
    const wroteSince =
      sent === undefined
        ? changedFrom(now)
        : contactValue(now.dataContact) !== sent.dataContact ||
          draftValue(now.fullDraftMarkdown) !== sent.fullDraftMarkdown ||
          draftValue(now.simplifiedDraftMarkdown) !== sent.simplifiedDraftMarkdown;
    if (wroteSince) {
      form.setValue('base', valuesOf(view).base);
    } else {
      form.reset(valuesOf(view));
    }
  };
  // The person was told someone else saved first: their texts stay in the editor and stand on the version read now, so the next save goes over it
  // (with no changes of their own, the editor shows that version). Saving waits for that read, or it would go with the ETag it already knows is old; a
  // read that fails keeps the version and says so where it was asked.
  const reload = () => {
    const at = outcome?.at ?? 'save';
    setReloading(true);
    void queryClient
      .query({ ...privacyNoticeQuery(notice.id), staleTime: 0 })
      .then(
        (view) => {
          show(null);
          if (changedFrom(form.getValues())) {
            form.setValue('base', valuesOf(view).base);
          } else {
            form.reset(valuesOf(view));
          }
        },
        (error: unknown) => {
          show({ at, failure: { kind: 'changed', reload: error as ApiProblem } });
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

  /** Changes a draft where the cursor is, and leaves the cursor where the change says. */
  const edit = (target: Field, change: (text: string, start: number, end: number) => Edited) => {
    const element = textarea.current;
    const text = form.getValues(target);
    const next = change(
      text,
      element?.selectionStart ?? text.length,
      element?.selectionEnd ?? text.length,
    );
    form.setValue(target, next.text, {
      shouldDirty: true,
      shouldValidate: form.formState.submitCount > 0,
    });
    if (element !== null) {
      element.focus();
      element.setSelectionRange(next.selectionStart, next.selectionEnd);
    }
  };

  const save = useMutation<PrivacyNoticeView, ApiProblem, PrivacyNoticeEdit>({
    mutationFn: (body) =>
      privacyNoticesSave(notice.id, body, { headers: { 'If-Match': base.etag } }),
    onSuccess: (view, sent) => {
      refresh(view, sent);
      show({ at: 'save', saved: true });
    },
    onError: (error) => {
      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      if (Object.keys(errors).length === 0) {
        show({ at: 'save', failure: sharedFailure(error) });
        return;
      }

      const rest: string[] = [];
      const placed: Partial<Record<Field, true>> = {};
      for (const [path, messages] of Object.entries(errors)) {
        if ((FIELDS as readonly string[]).includes(path)) {
          form.setError(path as Field, { message: messages.join(' ') });
          placed[path as Field] = true;
        } else {
          rest.push(...messages);
        }
      }

      setGeneral(rest);
      goToError(placed);
    },
  });

  // The next version of a kind may start from the text of the one in force, read once when the person asks for it.
  const startFromVersion = useMutation<string, ApiProblem, { versionId: string; target: Field }>({
    mutationFn: async ({ versionId }) =>
      (await privacyNoticeVersionsGet(notice.id, versionId)).contentMarkdown,
    onSuccess: (text, { target }) => {
      edit(target, () => ({ text, selectionStart: 0, selectionEnd: 0 }));
    },
    onError: (error) => {
      show({ at: 'save', failure: sharedFailure(error) });
    },
  });

  const draftField = form.register(field);
  const current = variableProblems(drafts[kind], notice.variables);
  const inForce = inForceOf(notice.versions, kind);
  const errors = form.formState.errors;
  const summary = FIELDS.flatMap((name) => {
    const message = errors[name]?.message;
    return message ? [{ id: ids[name], message }] : [];
  });
  const describe = (name: string) =>
    notice.variables.find((variable) => variable.key === name)?.description;
  const knownContact = contactValue(contact);

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-6">
      <header className="flex flex-col gap-2">
        <h1 className="text-title font-semibold" id={headingId}>
          {employerName === undefined
            ? t(($) => $.page.privacyNotices.title)
            : t(($) => $.page.privacyNotices.editor.title, { name: employerName })}
        </h1>
        {NOTICE_KINDS.map((each) => {
          const version = inForceOf(notice.versions, each);
          const label = t(($) => $.page.privacyNotices.kinds[each]);
          return (
            <p className="text-muted-foreground" key={each}>
              {version === undefined
                ? t(($) => $.page.privacyNotices.editor.noVersion, { kind: label })
                : t(($) => $.page.privacyNotices.editor.inForce, {
                    kind: label,
                    number: String(version.versionNumber),
                    date: formatDate(version.publishedAt, REFERENCE_ZONE),
                  })}
            </p>
          );
        })}
        <div>
          <Link className="text-primary underline underline-offset-4" to={PRIVACY_NOTICES}>
            {t(($) => $.page.privacyNotices.editor.back)}
          </Link>
        </div>
      </header>
      {created && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.privacyNotices.editor.created)}
        </p>
      )}

      <div className="grid gap-6 lg:grid-cols-[minmax(0,1fr)_24rem]">
        <div className="flex min-w-0 flex-col gap-4">
          <FormErrorSummary errors={form.formState.submitCount > 0 ? summary : []} />
          <form
            aria-label={t(($) => $.page.privacyNotices.editor.form.label)}
            className="flex flex-col gap-4"
            noValidate
            onSubmit={(event) =>
              void form.handleSubmit(
                (values) => {
                  show(null);
                  setGeneral([]);
                  save.mutate({
                    dataContact: contactValue(values.dataContact),
                    fullDraftMarkdown: draftValue(values.fullDraftMarkdown),
                    simplifiedDraftMarkdown: draftValue(values.simplifiedDraftMarkdown),
                  });
                },
                (invalid) => {
                  goToError(invalid);
                },
              )(event)
            }
          >
            <FormField
              description={`${t(($) => $.page.privacyNotices.contact.help)} ${t(($) => $.page.privacyNotices.editor.form.contactCleared)}`}
              error={errors.dataContact?.message}
              id={ids.dataContact}
              label={t(($) => $.page.privacyNotices.contact.label)}
            >
              {(control) => (
                <input
                  autoComplete="off"
                  className={controlClasses}
                  maxLength={DATA_CONTACT_MAX}
                  {...control}
                  {...form.register('dataContact')}
                />
              )}
            </FormField>

            <fieldset aria-describedby={kindHelpId} className="flex flex-col gap-2">
              <legend className="mb-1 text-label font-medium">
                {t(($) => $.page.privacyNotices.editor.form.kind)}
              </legend>
              <div className="flex flex-wrap gap-2">
                {NOTICE_KINDS.map((value) => (
                  <label
                    className={cn(
                      'flex min-h-touch items-center gap-2 rounded-field border px-3',
                      value === kind ? 'border-primary font-semibold' : 'border-border',
                    )}
                    key={value}
                  >
                    <input
                      checked={value === kind}
                      className="size-5 shrink-0"
                      name="tipo-de-aviso"
                      onChange={() => {
                        setKind(value);
                      }}
                      type="radio"
                      value={value}
                    />
                    {t(($) => $.page.privacyNotices.kinds[value])}
                  </label>
                ))}
              </div>
              <p className="text-note text-muted-foreground" id={kindHelpId}>
                {t(($) => $.page.privacyNotices.editor.form.kindHelp[kind])}
              </p>
            </fieldset>

            <FormatToolbar
              onFormat={(format) => {
                edit(field, (text, start, end) => applyFormat(text, start, end, format));
              }}
            />

            <FormField
              description={t(($) => $.page.privacyNotices.editor.form.draftHelp)}
              error={errors[field]?.message}
              id={ids[field]}
              key={kind}
              label={t(($) => $.page.privacyNotices.editor.form.draft, { kind: inline })}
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

            {drafts[kind].trim().length === 0 && (
              <div className="flex flex-col gap-2 rounded-card border border-border p-4">
                <p>{t(($) => $.page.privacyNotices.editor.form.empty, { kind: inline })}</p>
                <div className="flex flex-wrap gap-2">
                  {kind === 'Full' && (
                    <Button
                      onClick={() => {
                        edit(field, () => {
                          const text = skeletonOf(notice.fullDraftSections);
                          // The cursor goes under the first heading, where its text is written.
                          const caret = text.indexOf('\n') + 2;
                          return { text, selectionStart: caret, selectionEnd: caret };
                        });
                      }}
                      type="button"
                      variant="outline"
                    >
                      {t(($) => $.page.privacyNotices.editor.form.startFromSections)}
                    </Button>
                  )}
                  {inForce !== undefined && (
                    <Button
                      aria-busy={startFromVersion.isPending}
                      disabled={startFromVersion.isPending}
                      onClick={() => {
                        startFromVersion.mutate({ versionId: inForce.id, target: field });
                      }}
                      type="button"
                      variant="outline"
                    >
                      {t(($) => $.page.privacyNotices.editor.form.startFromVersion, {
                        number: String(inForce.versionNumber),
                      })}
                    </Button>
                  )}
                </div>
                {inForce !== undefined && (
                  <p className="text-note text-muted-foreground">
                    {t(($) => $.page.privacyNotices.editor.form.startFromVersionHelp)}
                  </p>
                )}
              </div>
            )}

            {current.unknown.length > 0 && (
              <Messages
                messages={[
                  t(($) => $.page.privacyNotices.editor.form.unknownVariables, {
                    names: named(current.unknown),
                  }),
                ]}
              />
            )}
            {current.unavailable.length > 0 && (
              <Messages
                messages={[
                  t(($) => $.page.privacyNotices.editor.form.unavailableVariables, {
                    names: named(current.unavailable),
                  }),
                ]}
              />
            )}

            <Variables
              onInsert={(key) => {
                edit(field, (text, start, end) => insertAt(text, start, end, `{${key}}`));
              }}
              variables={notice.variables}
            />

            <Messages messages={general} />
            <div className="flex flex-wrap items-center gap-2">
              <Button
                aria-busy={save.isPending || reloading}
                disabled={save.isPending || reloading}
                type="submit"
              >
                {t(($) => $.page.privacyNotices.editor.form.save)}
              </Button>
              <Button
                disabled={!dirty || save.isPending}
                onClick={() => {
                  show(null);
                  setGeneral([]);
                  form.reset(valuesOf(notice));
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.privacyNotices.editor.form.discard)}
              </Button>
              {dirty && (
                <p className="text-muted-foreground">
                  {t(($) => $.page.privacyNotices.editor.form.unsaved)}
                </p>
              )}
            </div>
            {outcome?.at === 'save' && 'saved' in outcome && (
              <p className="rounded-card border border-border p-4" role="status">
                {t(($) => $.page.privacyNotices.editor.form.saved)}
              </p>
            )}
            {outcome?.at === 'save' && 'failure' in outcome && (
              <FailureMessage
                failure={outcome.failure}
                key={shown?.seq}
                onReload={reload}
                reloading={reloading}
              />
            )}
          </form>
        </div>

        <div className="flex min-w-0 flex-col gap-6">
          {kind === 'Full' ? (
            <Checklist
              dirty={fullDirty}
              draft={drafts.Full}
              help={t(($) => $.page.privacyNotices.editor.sections.help)}
              onAdd={(section) => {
                edit('fullDraftMarkdown', (text) => appendBlock(text, sectionHeading(section)));
              }}
              sections={notice.fullDraftSections}
            />
          ) : (
            <p className="rounded-card border border-border p-4 text-muted-foreground">
              {t(($) => $.page.privacyNotices.editor.sections.simplified)}
            </p>
          )}
          <Publish
            blocked={publicationBlock(notice, kind, dirty)}
            etag={base.etag}
            key={kind}
            kind={kind}
            notice={notice}
            onContactMissing={() => {
              show(null);
              form.setError('dataContact', {
                message: t(($) => $.page.privacyNotices.editor.failures.noContact),
              });
              focusOn.current = 'dataContact';
            }}
            onFailure={(failure) => {
              show({ at: 'publish', failure });
            }}
            onPublished={(view) => {
              refresh(view);
              const version = view.versions.find((item) => item.kind === kind);
              show({
                at: 'publish',
                published: {
                  kind,
                  number: String(version?.versionNumber ?? ''),
                  substantial: version?.isSubstantial ?? true,
                },
              });
            }}
            onStart={() => {
              show(null);
            }}
            sharedFailure={sharedFailure}
          />
          {outcome?.at === 'publish' && 'published' in outcome && (
            <FocusedMessage
              className="rounded-card border border-border p-4"
              key={shown?.seq}
              role="status"
            >
              {publishedText(t, outcome.published)}
            </FocusedMessage>
          )}
          {outcome?.at === 'publish' && 'failure' in outcome && (
            <FailureMessage
              failure={outcome.failure}
              key={shown?.seq}
              onReload={reload}
              reloading={reloading}
            />
          )}
          <Preview
            draft={drafts[kind]}
            frame={t(($) => $.page.privacyNotices.editor.preview.frame, { kind: inline })}
            variable={(name) => (
              <mark className="rounded-sm bg-accent px-1 text-foreground">
                {name === LEGAL_NAME_VARIABLE && employerName !== undefined
                  ? employerName
                  : name === CONTACT_VARIABLE && knownContact !== null
                    ? knownContact
                    : `[${describe(name) ?? name}]`}
              </mark>
            )}
          />
        </div>
      </div>

      <Versions notice={notice} />
    </section>
  );
}

/** Why "Publicar" is disabled for a kind, in words. */
function blockedText(t: Translate, blocked: Exclude<NoticeBlocked, null>, kind: string): string {
  switch (blocked.reason) {
    case 'unsaved':
      return t(($) => $.page.privacyNotices.editor.publish.reasons.unsaved);
    case 'noDraft':
      return t(($) => $.page.privacyNotices.editor.publish.reasons.noDraft, { kind });
    case 'noContact':
      return t(($) => $.page.privacyNotices.editor.publish.reasons.noContact);
    case 'variables':
      return t(($) => $.page.privacyNotices.editor.publish.reasons.variables, {
        names: named(blocked.names),
      });
    case 'sections':
      return t(($) => $.page.privacyNotices.editor.publish.reasons.sections);
  }
}

/**
 * The publication of the saved draft of one kind (07: POST /privacy-notices/{id}/publish with `kind`, If-Match and Idempotency-Key). "Publicar" stays
 * disabled, with the reason tied by `aria-describedby`, while there are changes not saved, there is no draft of the kind, the contact of the data is
 * missing (PRV-036), the draft uses a variable the API cannot fill yet or, for the full notice, a section of art. 15 is missing (PRV-004). The numbering
 * and the question are of each kind: the first version of a kind is always substantial, so it only says so; from the second it asks "¿Es un cambio
 * sustancial?" with no answer chosen (PRV-007) and sends the answer as `isSubstantial`.
 */
function Publish({
  notice,
  kind,
  blocked,
  onStart,
  onPublished,
  onFailure,
  onContactMissing,
  sharedFailure,
  etag,
}: {
  notice: PrivacyNoticeView;
  kind: NoticeKind;
  blocked: NoticeBlocked;
  /** The ETag of the version the form of the editor stands on, which the publication sends as If-Match. */
  etag: string;
  onStart: () => void;
  onPublished: (view: PrivacyNoticeView) => void;
  onFailure: (failure: Failure) => void;
  onContactMissing: () => void;
  sharedFailure: (error: ApiProblem) => Failure;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const headingId = useId();
  const reasonId = useId();
  const questionId = useId();
  const helpId = useId();
  const answerErrorId = useId();
  // The question is asked about one version of the notice: saving it again (another ETag) closes it.
  const [askedAt, setAskedAt] = useState<string | null>(null);
  const [answer, setAnswer] = useState<'yes' | 'no' | null>(null);
  const [answerError, setAnswerError] = useState<string | null>(null);
  const question = useRef<HTMLElement | null>(null);
  const inline = t(($) => $.page.privacyNotices.kindsInline[kind]);
  const next = nextNumberOf(notice.versions, kind);
  const first = next === 1;
  const open = askedAt === etag && blocked === null;

  useEffect(() => {
    if (open) {
      question.current?.focus();
    }
  }, [open]);

  const refuse = (message: string) => {
    setAnswerError(message);
    question.current?.focus();
  };

  const key = useIdempotencyKey();
  const publish = useMutation<PrivacyNoticeView, ApiProblem, PublishPrivacyNoticeDraft>({
    mutationFn: (draft) =>
      privacyNoticesPublish(notice.id, draft, {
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
        refuse(substantial.join(' '));
        return;
      }

      setAskedAt(null);
      const refused =
        error.code === 'DataContactMissing' ||
        error.code === 'PrivacyNoticeSectionsMissing' ||
        error.code === 'TemplateVariableUnavailable' ||
        error.code === 'InvalidStateTransition';
      if (refused) {
        // What the person saw is not what the API holds (or another person changed it): the notice is read again, and its reason shows.
        void queryClient.invalidateQueries({ queryKey: getPrivacyNoticesGetQueryKey(notice.id) });
      }

      switch (error.code) {
        case 'DataContactMissing':
          onContactMissing();
          return;
        case 'PrivacyNoticeSectionsMissing':
          onFailure({ kind: 'sections' });
          return;
        case 'TemplateVariableUnavailable':
          onFailure({ kind: 'variables' });
          return;
        case 'InvalidStateTransition':
          onFailure({ kind: 'noDraft', of: kind });
          return;
        default:
          onFailure(sharedFailure(error));
      }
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
        {t(($) => $.page.privacyNotices.editor.publish.heading, { kind: inline })}
      </h2>
      <p className="max-w-prose" id={reasonId}>
        {blocked === null
          ? t(($) => $.page.privacyNotices.editor.publish.ready, { kind: inline })
          : blockedText(t, blocked, inline)}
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
            {t(($) => $.page.privacyNotices.editor.publish.button, { kind: inline })}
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
            {t(($) => $.page.privacyNotices.editor.publish.first[kind])}
          </p>
          <div className="flex flex-wrap gap-2">
            <Button
              aria-busy={publish.isPending}
              disabled={publish.isPending}
              onClick={() => {
                publish.mutate({ kind, isSubstantial: true });
              }}
              type="button"
            >
              {t(($) => $.page.privacyNotices.editor.publish.confirm, {
                number: String(next),
                kind: inline,
              })}
            </Button>
            <Button disabled={publish.isPending} onClick={cancel} type="button" variant="outline">
              {t(($) => $.page.privacyNotices.editor.publish.cancel)}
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
              refuse(t(($) => $.page.privacyNotices.editor.publish.answerError));
              return;
            }

            setAnswerError(null);
            publish.mutate({ kind, isSubstantial: answer === 'yes' });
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
              {t(($) => $.page.privacyNotices.editor.publish.question)}
            </legend>
            <p className="max-w-prose" id={helpId}>
              {t(($) => $.page.privacyNotices.editor.publish.questionHelp[kind])}
            </p>
            {(['yes', 'no'] as const).map((value) => (
              <label className="flex min-h-touch items-center gap-2" key={value}>
                <input
                  checked={answer === value}
                  className="size-5 shrink-0"
                  name={`sustancial-${kind}`}
                  onChange={() => {
                    setAnswer(value);
                    setAnswerError(null);
                  }}
                  type="radio"
                  value={value}
                />
                {value === 'yes'
                  ? t(($) => $.page.privacyNotices.editor.publish.yes)
                  : t(($) => $.page.privacyNotices.editor.publish.no)}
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
              {t(($) => $.page.privacyNotices.editor.publish.confirm, {
                number: String(next),
                kind: inline,
              })}
            </Button>
            <Button disabled={publish.isPending} onClick={cancel} type="button" variant="outline">
              {t(($) => $.page.privacyNotices.editor.publish.cancel)}
            </Button>
          </div>
        </form>
      )}
    </section>
  );
}

/** The name of a kind of notice; one this web does not know is shown as the API names it. */
export function kindLabel(t: Translate, kind: string): string {
  return isNoticeKind(kind) ? t(($) => $.page.privacyNotices.kinds[kind]) : kind;
}

/** The name of a kind of notice inside a sentence. */
export function kindInline(t: Translate, kind: string): string {
  return isNoticeKind(kind) ? t(($) => $.page.privacyNotices.kindsInline[kind]) : kind;
}

/**
 * The published versions of both notices, newest first (`versions` of the API, read only): the kind, its number within its kind, when (in the time of
 * Mexico City), whether it was a substantial change, its state and the start of its SHA-256, with the way to its exact text.
 */
function Versions({ notice }: { notice: PrivacyNoticeView }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.agreements.versions.heading)}
      </h2>
      {notice.versions.length === 0 ? (
        <p className="text-muted-foreground">{t(($) => $.page.agreements.versions.none)}</p>
      ) : (
        <div className="overflow-x-auto rounded-card border border-border">
          <table className="w-full border-collapse text-body-dense">
            <caption className="sr-only">
              {t(($) => $.page.privacyNotices.versions.caption)}
            </caption>
            <thead className="bg-muted">
              <tr>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.privacyNotices.versions.kind)}
                </th>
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
              {notice.versions.map((version) => {
                const number = String(version.versionNumber);
                return (
                  <tr className="border-t border-border" key={version.id}>
                    <td className="px-3 py-2">{kindLabel(t, version.kind)}</td>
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
                        aria-label={t(($) => $.page.privacyNotices.versions.viewVersion, {
                          number,
                          kind: kindInline(t, version.kind),
                        })}
                        className="text-primary underline underline-offset-4"
                        to={privacyNoticeVersionPath(notice.id, version.id)}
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
