import {
  getRegulatoryParameterSetsListQueryKey,
  regulatoryParameterSetsCreate,
  type ApiProblem,
  type RegulatoryParameterSetDetail,
  type RegulatoryParameterSetDraft,
  type RegulatoryParameterDraft,
  type StatutoryHolidayDraft,
} from '@jornada/api-client';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useId, useMemo, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';

/** The code of a version, as the API checks it (CodePattern of RegulatoryVocabulary): upper case, digits and hyphens, from a letter or digit. */
const CODE = /^[A-Z0-9][A-Z0-9-]{0,63}$/;

/** The rows of a version written as JSON: an object with `parameters` and `holidays`, at least one row. */
export interface VersionContent {
  parameters: RegulatoryParameterDraft[];
  holidays: StatutoryHolidayDraft[];
}

/**
 * The rows written in the field, or null when they are not an object with arrays `parameters` and `holidays` (either may be missing) and at least one
 * row. The shape of each row is checked by the API, which answers each field by its path (`parameters[2].value`).
 */
export function parseContent(text: string): VersionContent | null {
  let value: unknown;
  try {
    value = JSON.parse(text);
  } catch {
    return null;
  }

  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    return null;
  }

  const { parameters = [], holidays = [] } = value as Record<string, unknown>;
  if (!Array.isArray(parameters) || !Array.isArray(holidays)) {
    return null;
  }

  return parameters.length + holidays.length > 0
    ? {
        parameters: parameters as RegulatoryParameterDraft[],
        holidays: holidays as StatutoryHolidayDraft[],
      }
    : null;
}

/** The fields of the form and the id of each control, which the summary of errors links to. */
const fieldIds = {
  code: 'version-codigo',
  description: 'version-descripcion',
  sourceRef: 'version-fuente',
  content: 'version-contenido',
} as const;

type FieldName = keyof typeof fieldIds;

/**
 * UX-121, minimal: a new version of the catalogue as a draft, with its mandatory legal source (09: "editar crea borrador con nota obligatoria de fuente
 * legal"). Its rows are written as JSON in the format of 01 §5 until the editor of the timeline arrives; the API checks each row and answers each field
 * by its path, which the form shows under the field of the rows. The draft takes effect only after two approvals by other people and its publication.
 */
export function NewRegulatoryVersionPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<ApiProblem | null>(null);
  const schema = useMemo(
    () =>
      z.object({
        code: z
          .string()
          .trim()
          .regex(
            CODE,
            t(($) => $.page.regulatory.form.codeError),
          ),
        description: z
          .string()
          .trim()
          .min(
            1,
            t(($) => $.page.regulatory.form.descriptionError),
          )
          .max(
            400,
            t(($) => $.page.regulatory.form.descriptionError),
          ),
        sourceRef: z
          .string()
          .trim()
          .min(
            1,
            t(($) => $.page.regulatory.form.sourceRefError),
          )
          .max(
            400,
            t(($) => $.page.regulatory.form.sourceRefError),
          ),
        content: z.string().refine(
          (text) => parseContent(text) !== null,
          t(($) => $.page.regulatory.form.contentError),
        ),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { code: '', description: '', sourceRef: '', content: '' },
  });
  const keyFor = useIdempotencyKey();
  const create = useMutation<RegulatoryParameterSetDetail, ApiProblem, RegulatoryParameterSetDraft>(
    {
      mutationFn: (draft) =>
        regulatoryParameterSetsCreate(draft, withIdempotencyKey(keyFor(draft))),
      onSuccess: async (detail) => {
        await queryClient.invalidateQueries({ queryKey: getRegulatoryParameterSetsListQueryKey() });
        await navigate(
          `/plataforma/catalogo-normativo?version=${encodeURIComponent(detail.set.id)}`,
        );
      },
      onError: (error) => {
        if (error.code === 'RegulatoryParameterSetCodeTaken') {
          form.setError(
            'code',
            { message: t(($) => $.page.regulatory.form.codeTaken) },
            { shouldFocus: true },
          );
          return;
        }

        const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
        const byField = serverErrors(errors);
        if (byField.length === 0) {
          setFailure(error);
          return;
        }

        byField.forEach(([field, message], index) => {
          form.setError(field, { message }, { shouldFocus: index === 0 });
        });
      },
    },
  );
  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? (Object.keys(fieldIds) as FieldName[]).flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: fieldIds[field], message }] : [];
        })
      : [];

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.regulatory.form.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.regulatory.form.intro)}</p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-4"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            const content = parseContent(values.content);
            if (content === null) {
              return;
            }

            setFailure(null);
            create.mutate({
              code: values.code,
              description: values.description,
              sourceRef: values.sourceRef,
              parameters: content.parameters,
              holidays: content.holidays,
            });
          })(event)
        }
      >
        <FormField
          description={t(($) => $.page.regulatory.form.codeHelp)}
          error={errors.code?.message}
          id={fieldIds.code}
          label={t(($) => $.page.regulatory.form.code)}
          required
        >
          {(control) => (
            <input
              autoComplete="off"
              className={controlClasses}
              spellCheck={false}
              {...control}
              {...form.register('code')}
            />
          )}
        </FormField>
        <FormField
          error={errors.description?.message}
          id={fieldIds.description}
          label={t(($) => $.page.regulatory.form.description)}
          required
        >
          {(control) => (
            <input className={controlClasses} {...control} {...form.register('description')} />
          )}
        </FormField>
        <FormField
          description={t(($) => $.page.regulatory.form.sourceRefHelp)}
          error={errors.sourceRef?.message}
          id={fieldIds.sourceRef}
          label={t(($) => $.page.regulatory.form.sourceRef)}
          required
        >
          {(control) => (
            <input className={controlClasses} {...control} {...form.register('sourceRef')} />
          )}
        </FormField>
        <FormField
          description={t(($) => $.page.regulatory.form.contentHelp)}
          error={errors.content?.message}
          id={fieldIds.content}
          label={t(($) => $.page.regulatory.form.content)}
          required
        >
          {(control) => (
            <textarea
              className={`${controlClasses} min-h-64 py-2 font-mono`}
              spellCheck={false}
              {...control}
              {...form.register('content')}
            />
          )}
        </FormField>
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={create.isPending} disabled={create.isPending} type="submit">
            {t(($) => $.page.regulatory.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to="/plataforma/catalogo-normativo">
              {t(($) => $.page.regulatory.form.cancel)}
            </Link>
          </Button>
        </div>
        {failure && <ErrorState supportCode={failure.supportCode} />}
      </form>
    </section>
  );
}

/**
 * The errors of validation of the API (07 §1.3: `errors` by path, in es-MX) on the fields of the form: those of the code, the description and the
 * source on their field, and those of the rows (`parameters[2].value`, `holidays[0]`, `body`) on the field of the rows, each with its path.
 */
export function serverErrors(errors: Record<string, string[]>): [FieldName, string][] {
  const direct: Partial<Record<string, FieldName>> = {
    code: 'code',
    description: 'description',
    sourceRef: 'sourceRef',
  };
  const byField = new Map<FieldName, string[]>();
  for (const [path, messages] of Object.entries(errors)) {
    const field = direct[path] ?? 'content';
    const texts = field === 'content' ? messages.map((message) => `${path}: ${message}`) : messages;
    byField.set(field, [...(byField.get(field) ?? []), ...texts]);
  }

  return [...byField.entries()].map(([field, messages]) => [field, messages.join(' ')]);
}
