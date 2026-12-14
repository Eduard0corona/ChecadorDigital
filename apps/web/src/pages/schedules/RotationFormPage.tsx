import {
  getShiftRotationsGetQueryKey,
  getShiftRotationsListQueryKey,
  shiftRotationsCreate,
  shiftRotationsUpdate,
  type ApiProblem,
  type ShiftRotationDraft,
  type ShiftRotationEdit,
  type ShiftRotationView,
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
import { CircleAlert, TriangleAlert } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from 'react';
import { useFieldArray, useForm, useWatch, type UseFormRegisterReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import {
  mayHaveArrived,
  sameKeyConflict,
  useIdempotencyKey,
  withIdempotencyKey,
} from '../../app/idempotency';
import { AppliedNotice, Messages } from './NewSchedulePage';
import {
  CREW_CODE,
  isDate,
  MAX_CREWS,
  MAX_CYCLE,
  MIN_CYCLE,
  placeOfRotationError,
  positionOfChoice,
  readPositions,
  REST,
  type Crew,
} from './rotation';
import { RotationLoading, useRotation } from './RotationPage';
import { PositionChip, RotationPreview } from './RotationPreview';
import {
  countOf,
  ROTATIONS,
  rotationPath,
  rotationStatusLabel,
  type RotationSavedState,
} from './RotationsPage';
import { describePosition, shiftGroups, useShiftCatalogue } from './shifts';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  name: 'rotacion-nombre',
  anchorDate: 'rotacion-ancla',
  status: 'rotacion-estado',
  cycle: 'rotacion-ciclo',
  crews: 'rotacion-cuadrillas',
} as const;

/** The path of the choice of a day of the cycle, and of a field of a crew, as react-hook-form names them (`positions.0.choice`). */
const choiceField = (index: number) =>
  `positions.${String(index)}.choice` as `positions.${number}.choice`;
const crewField = <F extends 'crewCode' | 'offsetDays'>(index: number, field: F) =>
  `crews.${String(index)}.${field}` as `crews.${number}.${F}`;

const positionId = (index: number) => `rotacion-dia-${String(index + 1)}`;
const crewIds = (index: number) => ({
  crewCode: `rotacion-cuadrilla-${String(index + 1)}-clave`,
  offsetDays: `rotacion-cuadrilla-${String(index + 1)}-desfase`,
});

/** A crew as the form holds it: its code and its offset as written. */
interface CrewRow {
  crewCode: string;
  offsetDays: string;
}

/** The crews of the form that the preview can follow: a code of the right shape, once, and an offset inside the cycle. */
function crewsForPreview(rows: readonly Partial<CrewRow>[] | undefined, length: number): Crew[] {
  const seen = new Set<string>();
  return (rows ?? []).flatMap((row) => {
    const code = (row.crewCode ?? '').trim().toUpperCase();
    const offset = (row.offsetDays ?? '').trim();
    if (
      !CREW_CODE.test(code) ||
      seen.has(code) ||
      !/^\d+$/.test(offset) ||
      Number(offset) >= length
    ) {
      return [];
    }

    seen.add(code);
    return [{ code, offset: Number(offset) }];
  });
}

/**
 * The checks of the crews (part 3e, `RotationRules`): 1 to 100, each code once in the shape of `SUPUESTO` 51, each offset from 0 to N − 1 (part 3a).
 * The API checks them again; here they only spare a request that would fail.
 */
function crewIssues(
  t: Translate,
  crews: readonly CrewRow[],
  length: number | null,
  context: z.RefinementCtx,
) {
  if (crews.length < 1 || crews.length > MAX_CREWS) {
    context.addIssue({
      code: 'custom',
      path: ['crews', 'root'],
      message: t(($) => $.page.schedules.rotations.form.crews.countError),
    });
  }

  const seen = new Set<string>();
  const top = length !== null && length >= MIN_CYCLE ? length - 1 : MAX_CYCLE - 1;
  crews.forEach((crew, index) => {
    const number = index + 1;
    if (!CREW_CODE.test(crew.crewCode)) {
      context.addIssue({
        code: 'custom',
        path: ['crews', index, 'crewCode'],
        message: t(($) => $.page.schedules.rotations.form.crews.codeError, { number }),
      });
    } else if (seen.has(crew.crewCode)) {
      context.addIssue({
        code: 'custom',
        path: ['crews', index, 'crewCode'],
        message: t(($) => $.page.schedules.rotations.form.crews.duplicateError, { number }),
      });
    }

    seen.add(crew.crewCode);
    if (!/^\d+$/.test(crew.offsetDays) || Number(crew.offsetDays) > top) {
      context.addIssue({
        code: 'custom',
        path: ['crews', index, 'offsetDays'],
        message: t(($) => $.page.schedules.rotations.form.crews.offsetError, { number, max: top }),
      });
    }
  });
}

const crewSchema = z.object({
  crewCode: z.string().trim().toUpperCase(),
  offsetDays: z.string().trim(),
});

/**
 * What the API answered to a save that the form shows in its place. `running` and `applied` are the 409 `Conflict` of the key of a new rotation (07
 * §1.4, part 3m-6): its first save still running, or already done with its answer lost; `unknown` is no answer or a 5xx to a new rotation, which may
 * have saved it (part 3m-7). A change has no key.
 */
type Failure =
  | { kind: 'changed' }
  | { kind: 'notFound' }
  | { kind: 'running'; problem: ApiProblem }
  | { kind: 'applied' }
  | { kind: 'unknown'; problem: ApiProblem }
  | { kind: 'shiftGone'; problem: ApiProblem }
  | { kind: 'other'; problem: ApiProblem };

/** The messages of the API that have no control of their own: on the cycle, on the crews, or on the whole rotation. */
interface ServerMessages {
  cycle: string[];
  crews: string[];
  general: string[];
}

const NO_MESSAGES: ServerMessages = { cycle: [], crews: [], general: [] };

const isEmpty = (server: ServerMessages) =>
  server.cycle.length === 0 && server.crews.length === 0 && server.general.length === 0;

/** UX-095, rotations (RF-TUR-003; BLK-F2-003 part 3m-1): a new rotation, or the name, the status and the new crews of one. */
export function RotationFormPage() {
  const { rotationId } = useParams();
  return rotationId === undefined ? <NewRotation /> : <EditRotation rotationId={rotationId} />;
}

function Page({ title, intro, children }: { title: string; intro: string; children: ReactNode }) {
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex max-w-4xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {title}
      </h1>
      <p className="max-w-prose text-muted-foreground">{intro}</p>
      {children}
    </section>
  );
}

/**
 * The message of a control of a row of a list once it is due, when the control has lost the focus or the form has been sent (09 §2.5, "validación al
 * salir del campo y al enviar"). Adding or removing a row makes react-hook-form check every row of the list, the controls nobody has filled yet among
 * them, and in `onTouched` a control is checked again while it is written only after it has lost the focus: the message of a new row would show before
 * it was filled and stay after it was.
 */
function dueMessage(
  message: string | undefined,
  touched: boolean | undefined,
  submitCount: number,
) {
  return submitCount > 0 || touched === true ? message : undefined;
}

/**
 * The messages of the API on a rotation, each one where the form shows it (`placeOfRotationError`): on the controls the form has (`own`, and the
 * fields of the crews), and the rest with the messages of the cycle, of the crews or of the whole rotation.
 */
function placeServerErrors<F extends 'name' | 'anchorDate' | 'status'>(
  t: Translate,
  errors: Record<string, string[]>,
  own: readonly F[],
): {
  fields: { name: F | `crews.${number}.${'crewCode' | 'offsetDays'}`; message: string }[];
  server: ServerMessages;
  warnings: string[] | null;
} {
  const fields: { name: F | `crews.${number}.${'crewCode' | 'offsetDays'}`; message: string }[] =
    [];
  const server: ServerMessages = { cycle: [], crews: [], general: [] };
  let warnings: string[] | null = null;
  const isOwn = (field: string): field is F => (own as readonly string[]).includes(field);
  for (const [path, messages] of Object.entries(errors)) {
    const place = placeOfRotationError(path);
    if ('index' in place) {
      fields.push({ name: crewField(place.index, place.field), message: messages.join(' ') });
    } else if ('field' in place) {
      if (isOwn(place.field)) {
        fields.push({ name: place.field, message: messages.join(' ') });
      } else {
        server.general.push(...messages);
      }
    } else if (place.group === 'warnings') {
      warnings = [...(warnings ?? []), ...messages];
    } else if (place.group === 'cycle') {
      const day = place.day;
      server.cycle.push(
        ...(day === null
          ? messages
          : messages.map((message) =>
              t(($) => $.page.schedules.rotations.form.cycle.serverDay, {
                number: day + 1,
                message,
              }),
            )),
      );
    } else {
      server[place.group].push(...messages);
    }
  }

  return { fields, server, warnings };
}

/**
 * A new rotation (07: POST /shift-rotations): its name, its anchor, the shift or rest of each day of its cycle, chosen among the days with segments of the
 * active fixed and weekly templates (`SUPUESTO` 50), and its crews with their offsets. The preview follows what is written. The API checks the LFT over
 * the next 60 days (RN-047); with warnings the person reads them and may save it with them, which the rotation keeps with who accepted them (D14).
 */
function NewRotation() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const catalogue = useShiftCatalogue();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [warned, setWarned] = useState<{ messages: string[]; values: string } | null>(null);
  const [server, setServer] = useState<ServerMessages>(NO_MESSAGES);
  const sent = useRef<{ draft: ShiftRotationDraft; values: string } | null>(null);
  const schema = useMemo(
    () =>
      z
        .object({
          name: z
            .string()
            .trim()
            .min(
              1,
              t(($) => $.page.schedules.rotations.form.nameError),
            )
            .max(
              200,
              t(($) => $.page.schedules.rotations.form.nameError),
            ),
          anchorDate: z.string().refine(
            isDate,
            t(($) => $.page.schedules.rotations.form.anchorError),
          ),
          positions: z.array(z.object({ choice: z.string() })),
          crews: z.array(crewSchema),
        })
        .superRefine((values, context) => {
          const chosen = values.positions.map((position) => positionOfChoice(position.choice));
          chosen.forEach((position, index) => {
            if (position === null) {
              context.addIssue({
                code: 'custom',
                path: ['positions', index, 'choice'],
                message: t(($) => $.page.schedules.rotations.form.cycle.choiceError, {
                  number: index + 1,
                }),
              });
            }
          });
          if (values.positions.length < MIN_CYCLE || values.positions.length > MAX_CYCLE) {
            context.addIssue({
              code: 'custom',
              path: ['positions', 'root'],
              message: t(($) => $.page.schedules.rotations.form.cycle.lengthError),
            });
          } else if (chosen.every((position) => position === REST)) {
            context.addIssue({
              code: 'custom',
              path: ['positions', 'root'],
              message: t(($) => $.page.schedules.rotations.form.cycle.shiftError),
            });
          }

          crewIssues(t, values.crews, values.positions.length, context);
        }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      name: '',
      anchorDate: '',
      positions: [{ choice: '' }, { choice: '' }],
      crews: [{ crewCode: 'A', offsetDays: '0' }],
    },
  });
  const positionRows = useFieldArray({ control: form.control, name: 'positions' });
  const crewRows = useFieldArray({ control: form.control, name: 'crews' });
  const watched = useWatch({ control: form.control });

  // A warning is about what was sent: it is shown only while the form still holds what was sent, so "save with these warnings" never saves something
  // the person has not read.
  const warnings =
    warned !== null && warned.values === JSON.stringify(watched) ? warned.messages : null;

  const keyFor = useIdempotencyKey();
  const create = useMutation<ShiftRotationView, ApiProblem, ShiftRotationDraft>({
    mutationFn: (draft) => shiftRotationsCreate(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (rotation) => {
      queryClient.setQueryData(getShiftRotationsGetQueryKey(rotation.id), rotation);
      await queryClient.invalidateQueries({ queryKey: getShiftRotationsListQueryKey() });
      const state: RotationSavedState = {
        savedRotation: { name: rotation.name, created: true },
      };
      await navigate(rotationPath(rotation.id), { state });
    },
    onError: (error) => {
      const sameKey = sameKeyConflict(error);
      const lost = mayHaveArrived(error);
      if (lost || sameKey === 'applied') {
        // The API may have saved the rotation before its answer was lost, or says it did (07 §1.4): the list is read again, where the person finds it,
        // since the page does not know the rotation to open (parts 3m-6 and 3m-7).
        void queryClient.invalidateQueries({ queryKey: getShiftRotationsListQueryKey() });
      }

      // After "guardar con estas advertencias" whose answer may not have arrived, or whose first save is still running, the warnings stay: the person may
      // still be retrying what they accepted, and that retry is the same body with the same key (07 §1.4; as a new template, part 3m-7).
      if (!((lost || sameKey === 'running') && sent.current?.draft.acceptWarnings === true)) {
        setWarned(null);
      }

      if (sameKey === 'applied') {
        // Another save would only get the same answer (part 3m-6).
        setFailure({ kind: 'applied' });
        return;
      }

      if (sameKey === 'running') {
        // Its first save is still running: the form stays as it is, so saving again in a moment sends the same body with the same key (part 3m-6).
        setFailure({ kind: 'running', problem: error });
        return;
      }

      if (lost) {
        // No answer or a 5xx, which may have saved it: the form stays as it is, so saving again sends the same body with the same key (part 3m-7).
        setFailure({ kind: 'unknown', problem: error });
        return;
      }

      if (error.status === 404) {
        // 07: a version of a template that a position names does not exist in the tenant.
        setFailure({ kind: 'shiftGone', problem: error });
        return;
      }

      const placed = placeServerErrors(
        t,
        error.status === 400 ? (error.problem.errors ?? {}) : {},
        ['name', 'anchorDate'] as const,
      );
      if (placed.fields.length === 0 && placed.warnings === null && isEmpty(placed.server)) {
        setFailure({ kind: 'other', problem: error });
        return;
      }

      if (placed.warnings !== null && sent.current !== null) {
        setWarned({ messages: placed.warnings, values: sent.current.values });
      }

      setServer(placed.server);
      placed.fields.forEach(({ name, message }, index) => {
        form.setError(name, { message }, { shouldFocus: index === 0 });
      });
    },
  });

  const send = (draft: ShiftRotationDraft) => {
    setFailure(null);
    setServer(NO_MESSAGES);
    sent.current = { draft, values: JSON.stringify(form.getValues()) };
    create.mutate(draft);
  };

  const { errors, touchedFields, submitCount } = form.formState;
  const cycleRoot = errors.positions?.root?.message;
  const cycleMessages = [...(cycleRoot ? [cycleRoot] : []), ...server.cycle];
  const positionMessage = (index: number) =>
    dueMessage(
      errors.positions?.[index]?.choice?.message,
      touchedFields.positions?.[index]?.choice,
      submitCount,
    );
  const positionErrors = positionRows.fields.flatMap((_, index) => {
    const message = positionMessage(index);
    return message ? [{ id: positionId(index), message }] : [];
  });
  const crewMessage = (index: number, field: 'crewCode' | 'offsetDays') =>
    dueMessage(
      errors.crews?.[index]?.[field]?.message,
      touchedFields.crews?.[index]?.[field],
      submitCount,
    );
  const crewsRoot = errors.crews?.root?.message;
  const crewMessages = [...(crewsRoot ? [crewsRoot] : []), ...server.crews];
  const summary =
    submitCount > 0
      ? [
          ...(['name', 'anchorDate'] as const).flatMap((field) => {
            const message = errors[field]?.message;
            return message ? [{ id: ids[field], message }] : [];
          }),
          ...(cycleMessages.length > 0
            ? [{ id: ids.cycle, message: cycleMessages.join(' ') }]
            : []),
          ...positionErrors,
          ...(crewMessages.length > 0 ? [{ id: ids.crews, message: crewMessages.join(' ') }] : []),
          ...crewErrors(crewMessage, crewRows.fields.length),
        ]
      : [];
  const groups = shiftGroups(t, catalogue);
  const length = positionRows.fields.length;
  const chosen = (watched.positions ?? []).map((position) =>
    positionOfChoice(position.choice ?? ''),
  );
  const previewPositions = chosen.every((position) => position !== null) ? chosen : null;

  // An offset goes from 0 to N − 1, so a day added or removed changes which offsets are right; react-hook-form only checks again the list that changed,
  // and the message of an offset that is right now would stay.
  const checkedLength = useRef(length);
  useEffect(() => {
    if (checkedLength.current !== length) {
      checkedLength.current = length;
      void form.trigger('crews');
    }
  }, [form, length]);

  return (
    <Page
      intro={t(($) => $.page.schedules.rotations.form.intro)}
      title={t(($) => $.page.schedules.rotations.form.newTitle)}
    >
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            // An answer that may not have arrived, or a first save of the same key still running, with the form unchanged since: the same body goes again
            // (its warnings accepted or not), so its key is the same and the API repeats its first answer instead of saving the rotation twice, since its
            // name is not unique (07 §1.4; as a new template, part 3m-7).
            const last = sent.current;
            const retry =
              (failure?.kind === 'unknown' || failure?.kind === 'running') &&
              last?.values === JSON.stringify(form.getValues());
            if (retry) {
              send(last.draft);
              return;
            }

            send({
              name: values.name,
              anchorDate: values.anchorDate,
              positions: values.positions.map((position) => positionOfChoice(position.choice)),
              crews: values.crews.map((crew) => ({
                crewCode: crew.crewCode,
                offsetDays: Number(crew.offsetDays),
              })),
            });
          })(event)
        }
      >
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={errors.name?.message}
            id={ids.name}
            label={t(($) => $.page.schedules.rotations.form.name)}
            required
          >
            {(control) => (
              <input
                autoComplete="off"
                className={controlClasses}
                maxLength={200}
                {...control}
                {...form.register('name')}
              />
            )}
          </FormField>
          <FormField
            description={t(($) => $.page.schedules.rotations.form.anchorHelp)}
            error={errors.anchorDate?.message}
            id={ids.anchorDate}
            label={t(($) => $.page.schedules.rotations.form.anchor)}
            required
          >
            {(control) => (
              <input
                className={controlClasses}
                type="date"
                {...control}
                {...form.register('anchorDate')}
              />
            )}
          </FormField>
        </div>

        <fieldset aria-describedby={`${ids.cycle}-help`} className="flex flex-col gap-3">
          <legend className="mb-2 text-label font-medium">
            {t(($) => $.page.schedules.rotations.form.cycle.legend)}
          </legend>
          <p className="text-note text-muted-foreground" id={`${ids.cycle}-help`}>
            {t(($) => $.page.schedules.rotations.form.cycle.help)}
          </p>
          <div className="overflow-x-auto" id={ids.cycle} tabIndex={-1}>
            <table className="w-full border-collapse text-left">
              <caption className="sr-only">
                {t(($) => $.page.schedules.rotations.form.cycle.caption)}
              </caption>
              <thead>
                <tr className="border-b border-border">
                  <th className="py-2 pr-4 font-medium" scope="col">
                    {t(($) => $.page.schedules.rotations.form.cycle.day)}
                  </th>
                  <th className="py-2 pr-4 font-medium" scope="col">
                    {t(($) => $.page.schedules.rotations.form.cycle.shift)}
                  </th>
                  <th className="py-2 font-medium" scope="col">
                    <span className="sr-only">
                      {t(($) => $.page.schedules.rotations.form.cycle.actions)}
                    </span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {positionRows.fields.map((field, index) => {
                  const number = index + 1;
                  const message = positionMessage(index);
                  const errorId = `${positionId(index)}-error`;
                  return (
                    <tr className="border-b border-border" key={field.id}>
                      <th className="whitespace-nowrap py-2 pr-4 font-normal" scope="row">
                        {t(($) => $.page.schedules.rotations.form.cycle.dayNumber, { number })}
                      </th>
                      <td className="py-2 pr-4">
                        <select
                          aria-busy={catalogue.query.isFetching}
                          aria-describedby={message ? errorId : undefined}
                          aria-invalid={message !== undefined}
                          aria-label={t(($) => $.page.schedules.rotations.form.cycle.choiceLabel, {
                            number,
                          })}
                          className={controlClasses}
                          id={positionId(index)}
                          {...form.register(choiceField(index))}
                        >
                          <option value="">
                            {t(($) => $.page.schedules.rotations.form.cycle.placeholder)}
                          </option>
                          <option value={REST}>
                            {t(($) => $.page.schedules.rotations.shift.rest)}
                          </option>
                          {groups.map((group) => (
                            <optgroup key={group.id} label={group.label}>
                              {group.choices.map((choice) => (
                                <option key={choice.value} value={choice.value}>
                                  {choice.label}
                                </option>
                              ))}
                            </optgroup>
                          ))}
                        </select>
                        <FieldError id={errorId} message={message} />
                      </td>
                      <td className="py-2">
                        <Button
                          aria-label={t(($) => $.page.schedules.rotations.form.cycle.removeLabel, {
                            number,
                          })}
                          disabled={length <= MIN_CYCLE}
                          onClick={() => {
                            positionRows.remove(index);
                          }}
                          type="button"
                          variant="outline"
                        >
                          {t(($) => $.page.schedules.rotations.form.cycle.remove)}
                        </Button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          <div className="flex flex-wrap items-center gap-4">
            <Button
              disabled={length >= MAX_CYCLE}
              onClick={() => {
                const last = form.getValues(choiceField(length - 1));
                positionRows.append({ choice: last }, { shouldFocus: false });
              }}
              type="button"
              variant="outline"
            >
              {t(($) => $.page.schedules.rotations.form.cycle.add)}
            </Button>
            <p aria-live="polite" className="text-muted-foreground">
              {t(($) => $.page.schedules.rotations.form.cycle.length, { count: length })}
            </p>
          </div>
          <p className="text-note text-muted-foreground">
            {t(($) => $.page.schedules.rotations.form.cycle.addHelp)}
          </p>
          {catalogue.query.isSuccess && !catalogue.query.hasNextPage && groups.length === 0 && (
            <p className="text-muted-foreground">
              {t(($) => $.page.schedules.rotations.form.cycle.noShifts)}
            </p>
          )}
          <Messages id={`${ids.cycle}-error`} messages={cycleMessages} />
          {catalogue.query.isError && (
            <ErrorState
              onRetry={() => void catalogue.query.refetch()}
              supportCode={catalogue.query.error.supportCode}
            />
          )}
        </fieldset>

        <CrewsFieldset
          messages={crewMessages}
          onAdd={() => {
            const index = crewRows.fields.length;
            crewRows.append(
              { crewCode: nextCrewCode(form.getValues('crews')), offsetDays: '' },
              { shouldFocus: true, focusName: crewField(index, 'offsetDays') },
            );
          }}
          onRemove={(index) => {
            crewRows.remove(index);
          }}
          rows={crewRows.fields.map((field, index) => ({
            key: field.id,
            fixed: null,
            code: form.register(crewField(index, 'crewCode')),
            offset: form.register(crewField(index, 'offsetDays')),
            codeError: crewMessage(index, 'crewCode'),
            offsetError: crewMessage(index, 'offsetDays'),
          }))}
        />

        <RotationPreview
          anchor={watched.anchorDate ?? ''}
          catalogue={catalogue}
          crews={crewsForPreview(watched.crews, length)}
          fromId="rotacion-vista-desde"
          positions={previewPositions}
        />

        {warnings !== null && (
          <WarningsPanel
            accept={t(($) => $.page.schedules.rotations.form.warnings.accept)}
            body={t(($) => $.page.schedules.rotations.form.warnings.body)}
            messages={warnings}
            onAccept={() => {
              if (sent.current !== null) {
                send({ ...sent.current.draft, acceptWarnings: true });
              }
            }}
            pending={create.isPending}
            title={t(($) => $.page.schedules.rotations.form.warnings.title)}
          />
        )}

        <Messages messages={server.general} />
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={create.isPending} disabled={create.isPending} type="submit">
            {t(($) => $.page.schedules.rotations.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={ROTATIONS}>{t(($) => $.page.schedules.rotations.form.cancel)}</Link>
          </Button>
        </div>
        {failure !== null && failure.kind !== 'changed' && <FailureMessage failure={failure} />}
      </form>
    </Page>
  );
}

/** A rotation read from the API and the form of its changes; a new version of it (another ETag) is a new form. */
function EditRotation({ rotationId }: { rotationId: string }) {
  const rotation = useRotation(rotationId);
  return rotation.isSuccess ? (
    <EditForm key={rotation.data.etag} rotation={rotation.data} />
  ) : (
    <RotationLoading rotation={rotation} />
  );
}

/**
 * The changes of a rotation (07: PUT /shift-rotations/{shiftRotationId} with `If-Match`): its name, its status and new crews. Its cycle and the offsets
 * of its crews never change (`SUPUESTO` 9 of BLK-F2-003): the saved crews are shown as they are and sent again as they are, and a new one is added after
 * them. A rotation that changed since it was read answers 412, and the form offers to read it again.
 */
function EditForm({ rotation }: { rotation: ShiftRotationView }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const catalogue = useShiftCatalogue();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [server, setServer] = useState<ServerMessages>(NO_MESSAGES);
  const positions = readPositions(rotation.positions);
  const length = countOf(rotation.cycleLengthDays);
  const saved = rotation.crews.length;
  const schema = useMemo(
    () =>
      z
        .object({
          name: z
            .string()
            .trim()
            .min(
              1,
              t(($) => $.page.schedules.rotations.form.nameError),
            )
            .max(
              200,
              t(($) => $.page.schedules.rotations.form.nameError),
            ),
          status: z.enum(['Active', 'Inactive']),
          crews: z.array(crewSchema),
        })
        .superRefine((values, context) => {
          crewIssues(t, values.crews, length, context);
        }),
    [t, length],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      name: rotation.name,
      status: rotation.status === 'Inactive' ? 'Inactive' : 'Active',
      crews: rotation.crews.map((crew) => ({
        crewCode: crew.crewCode,
        offsetDays: String(crew.offsetDays),
      })),
    },
  });
  const crewRows = useFieldArray({ control: form.control, name: 'crews' });
  const watchedCrews = useWatch({ control: form.control, name: 'crews' });

  const save = useMutation<ShiftRotationView, ApiProblem, ShiftRotationEdit>({
    mutationFn: (edit) =>
      shiftRotationsUpdate(rotation.id, edit, { headers: { 'If-Match': rotation.etag } }),
    onSuccess: async (updated) => {
      queryClient.setQueryData(getShiftRotationsGetQueryKey(updated.id), updated);
      await queryClient.invalidateQueries({ queryKey: getShiftRotationsListQueryKey() });
      const state: RotationSavedState = {
        savedRotation: { name: updated.name, created: false },
      };
      await navigate(rotationPath(updated.id), { state });
    },
    onError: (error) => {
      if (error.status === 412) {
        setFailure({ kind: 'changed' });
        return;
      }

      if (error.status === 404) {
        setFailure({ kind: 'notFound' });
        return;
      }

      if (error.code === 'ShiftRotationCrewImmutable') {
        setServer({
          ...NO_MESSAGES,
          crews: [t(($) => $.page.schedules.rotations.form.crews.immutable)],
        });
        return;
      }

      const placed = placeServerErrors(
        t,
        error.status === 400 ? (error.problem.errors ?? {}) : {},
        ['name', 'status'] as const,
      );
      if (placed.fields.length === 0 && isEmpty(placed.server)) {
        setFailure({ kind: 'other', problem: error });
        return;
      }

      setServer({
        cycle: [],
        crews: placed.server.crews,
        general: [...placed.server.general, ...placed.server.cycle],
      });
      placed.fields.forEach(({ name, message }, index) => {
        form.setError(name, { message }, { shouldFocus: index === 0 });
      });
    },
  });

  const { errors, touchedFields, submitCount } = form.formState;
  const crewMessage = (index: number, field: 'crewCode' | 'offsetDays') =>
    dueMessage(
      errors.crews?.[index]?.[field]?.message,
      touchedFields.crews?.[index]?.[field],
      submitCount,
    );
  const crewsRoot = errors.crews?.root?.message;
  const crewMessages = [...(crewsRoot ? [crewsRoot] : []), ...server.crews];
  const summary =
    submitCount > 0
      ? [
          ...(['name', 'status'] as const).flatMap((field) => {
            const message = errors[field]?.message;
            return message ? [{ id: ids[field], message }] : [];
          }),
          ...(crewMessages.length > 0 ? [{ id: ids.crews, message: crewMessages.join(' ') }] : []),
          ...crewErrors(crewMessage, crewRows.fields.length),
        ]
      : [];

  return (
    <Page
      intro={t(($) => $.page.schedules.rotations.form.editIntro)}
      title={t(($) => $.page.schedules.rotations.form.editTitle, { name: rotation.name })}
    >
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setServer(NO_MESSAGES);
            save.mutate({
              name: values.name,
              status: values.status,
              crews: values.crews.map((crew) => ({
                crewCode: crew.crewCode,
                offsetDays: Number(crew.offsetDays),
              })),
            });
          })(event)
        }
      >
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={errors.name?.message}
            id={ids.name}
            label={t(($) => $.page.schedules.rotations.form.name)}
            required
          >
            {(control) => (
              <input
                autoComplete="off"
                className={controlClasses}
                maxLength={200}
                {...control}
                {...form.register('name')}
              />
            )}
          </FormField>
          <FormField
            description={t(($) => $.page.schedules.rotations.form.statusHelp)}
            error={errors.status?.message}
            id={ids.status}
            label={t(($) => $.page.schedules.rotations.form.status)}
            required
          >
            {(control) => (
              <select className={controlClasses} {...control} {...form.register('status')}>
                {(['Active', 'Inactive'] as const).map((status) => (
                  <option key={status} value={status}>
                    {rotationStatusLabel(t, status)}
                  </option>
                ))}
              </select>
            )}
          </FormField>
        </div>

        <section aria-labelledby={`${ids.cycle}-titulo`} className="flex flex-col gap-2">
          <h2 className="text-label font-medium" id={`${ids.cycle}-titulo`}>
            {t(($) => $.page.schedules.rotations.form.cycle.legend)}
          </h2>
          {positions === null ? (
            <p className="text-muted-foreground">
              {t(($) => $.page.schedules.rotations.detail.unreadable)}
            </p>
          ) : (
            <ol className="flex flex-wrap gap-3">
              {positions.map((position, index) => (
                <li key={index}>
                  <PositionChip
                    label={describePosition(t, position, catalogue)}
                    number={index + 1}
                    rest={position === REST}
                  />
                </li>
              ))}
            </ol>
          )}
        </section>

        <CrewsFieldset
          messages={crewMessages}
          onAdd={() => {
            const index = crewRows.fields.length;
            crewRows.append(
              { crewCode: nextCrewCode(form.getValues('crews')), offsetDays: '' },
              { shouldFocus: true, focusName: crewField(index, 'offsetDays') },
            );
          }}
          onRemove={(index) => {
            if (index >= saved) {
              crewRows.remove(index);
            }
          }}
          rows={crewRows.fields.map((field, index) => ({
            key: field.id,
            fixed: index < saved ? { code: field.crewCode, offset: field.offsetDays } : null,
            code: form.register(crewField(index, 'crewCode')),
            offset: form.register(crewField(index, 'offsetDays')),
            codeError: crewMessage(index, 'crewCode'),
            offsetError: crewMessage(index, 'offsetDays'),
          }))}
        />

        <RotationPreview
          anchor={rotation.anchorDate}
          catalogue={catalogue}
          crews={crewsForPreview(watchedCrews, length)}
          fromId="rotacion-vista-desde"
          positions={positions}
        />

        <Messages messages={server.general} />
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
            {t(($) => $.page.schedules.rotations.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={rotationPath(rotation.id)}>
              {t(($) => $.page.schedules.rotations.form.cancel)}
            </Link>
          </Button>
        </div>
        {failure?.kind === 'changed' && (
          <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="alert">
            <p>{t(($) => $.page.schedules.rotations.form.changed)}</p>
            <div>
              <Button
                onClick={() => {
                  // The version read again has another ETag, which is the key of the form: it starts again from what is saved now.
                  void queryClient.invalidateQueries({
                    queryKey: getShiftRotationsGetQueryKey(rotation.id),
                  });
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.schedules.rotations.form.reload)}
              </Button>
            </div>
          </div>
        )}
        {failure !== null && failure.kind !== 'changed' && <FailureMessage failure={failure} />}
      </form>
    </Page>
  );
}

/** The errors of the crews of the form, for the summary: each one with the control it is about. */
function crewErrors(
  messageOf: (index: number, field: 'crewCode' | 'offsetDays') => string | undefined,
  count: number,
): { id: string; message: string }[] {
  return Array.from({ length: count }, (_, index) => index).flatMap((index) =>
    (['crewCode', 'offsetDays'] as const).flatMap((field) => {
      const message = messageOf(index, field);
      return message ? [{ id: crewIds(index)[field], message }] : [];
    }),
  );
}

/** The next letter of a crew that is free ("cuadrillas A/B/C/D", 09 UX-095), or nothing after Z. */
function nextCrewCode(crews: readonly { crewCode: string }[]): string {
  const used = new Set(crews.map((crew) => crew.crewCode.trim().toUpperCase()));
  for (let letter = 65; letter <= 90; letter += 1) {
    const code = String.fromCharCode(letter);
    if (!used.has(code)) {
      return code;
    }
  }

  return '';
}

/** A row of the crews: a saved one, which is shown as it is (`fixed`), or one to write, with its controls and their messages. */
interface CrewRowView {
  key: string;
  fixed: { code: string; offset: string } | null;
  code: UseFormRegisterReturn;
  offset: UseFormRegisterReturn;
  codeError: string | undefined;
  offsetError: string | undefined;
}

/** The crews of a rotation (RF-TUR-003: "desfase por trabajador o cuadrilla"): a code and an offset each, with the messages of the crews below. */
function CrewsFieldset({
  messages,
  onAdd,
  onRemove,
  rows,
}: {
  messages: string[];
  onAdd: () => void;
  onRemove: (index: number) => void;
  rows: CrewRowView[];
}) {
  const { t } = useTranslation();
  return (
    <fieldset aria-describedby={`${ids.crews}-help`} className="flex flex-col gap-3">
      <legend className="mb-2 text-label font-medium">
        {t(($) => $.page.schedules.rotations.form.crews.legend)}
      </legend>
      <p className="text-note text-muted-foreground" id={`${ids.crews}-help`}>
        {t(($) => $.page.schedules.rotations.form.crews.help)}
      </p>
      <div className="overflow-x-auto" id={ids.crews} tabIndex={-1}>
        <table className="border-collapse text-left">
          <thead>
            <tr className="border-b border-border">
              <th className="py-2 pr-4 font-medium" scope="col">
                {t(($) => $.page.schedules.rotations.form.crews.code)}
              </th>
              <th className="py-2 pr-4 font-medium" scope="col">
                {t(($) => $.page.schedules.rotations.form.crews.offset)}
              </th>
              <th className="py-2 font-medium" scope="col">
                <span className="sr-only">
                  {t(($) => $.page.schedules.rotations.form.crews.actions)}
                </span>
              </th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row, index) => {
              const number = index + 1;
              const rowIds = crewIds(index);
              if (row.fixed !== null) {
                return (
                  <tr className="border-b border-border" key={row.key}>
                    <td className="py-2 pr-4">{row.fixed.code}</td>
                    <td className="py-2 pr-4 tabular-nums">{row.fixed.offset}</td>
                    <td className="py-2 text-muted-foreground">
                      {t(($) => $.page.schedules.rotations.form.crews.saved)}
                    </td>
                  </tr>
                );
              }

              return (
                <tr className="border-b border-border align-top" key={row.key}>
                  <td className="py-2 pr-4">
                    <input
                      aria-describedby={row.codeError ? `${rowIds.crewCode}-error` : undefined}
                      aria-invalid={row.codeError !== undefined}
                      aria-label={t(($) => $.page.schedules.rotations.form.crews.codeLabel, {
                        number,
                      })}
                      autoComplete="off"
                      className={`${controlClasses} uppercase`}
                      id={rowIds.crewCode}
                      maxLength={16}
                      spellCheck={false}
                      {...row.code}
                    />
                    <FieldError id={`${rowIds.crewCode}-error`} message={row.codeError} />
                  </td>
                  <td className="py-2 pr-4">
                    <input
                      aria-describedby={row.offsetError ? `${rowIds.offsetDays}-error` : undefined}
                      aria-invalid={row.offsetError !== undefined}
                      aria-label={t(($) => $.page.schedules.rotations.form.crews.offsetLabel, {
                        number,
                      })}
                      autoComplete="off"
                      className={controlClasses}
                      id={rowIds.offsetDays}
                      inputMode="numeric"
                      {...row.offset}
                    />
                    <FieldError id={`${rowIds.offsetDays}-error`} message={row.offsetError} />
                  </td>
                  <td className="py-2">
                    <Button
                      aria-label={t(($) => $.page.schedules.rotations.form.crews.removeLabel, {
                        number,
                      })}
                      disabled={rows.length <= 1}
                      onClick={() => {
                        onRemove(index);
                      }}
                      type="button"
                      variant="outline"
                    >
                      {t(($) => $.page.schedules.rotations.form.crews.remove)}
                    </Button>
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      <div>
        <Button disabled={rows.length >= MAX_CREWS} onClick={onAdd} type="button" variant="outline">
          {t(($) => $.page.schedules.rotations.form.crews.add)}
        </Button>
      </div>
      <Messages id={`${ids.crews}-error`} messages={messages} />
    </fieldset>
  );
}

/** The message of a control of a row (a day of the cycle, a field of a crew), tied to it by its id. */
function FieldError({ id, message }: { id: string; message: string | undefined }) {
  if (message === undefined) {
    return null;
  }

  return (
    <p className="mt-1 flex items-center gap-1 text-label text-status-danger" id={id}>
      <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
      {message}
    </p>
  );
}

/**
 * The warnings of the LFT the API answered (RN-047; 400 `ScheduleWarningsNotAccepted` with `errors.acceptWarnings`), with the way to send the same
 * thing again accepting them (D14: never tacitly).
 */
export function WarningsPanel({
  title,
  body,
  accept,
  messages,
  pending,
  onAccept,
}: {
  title: string;
  body: string;
  accept: string;
  messages: string[];
  pending: boolean;
  onAccept: () => void;
}) {
  return (
    <div
      className="flex flex-col gap-3 rounded-card border border-status-review bg-status-review-background p-4"
      role="alert"
    >
      <p className="flex items-center gap-2 font-semibold">
        <TriangleAlert aria-hidden="true" className="size-5" />
        {title}
      </p>
      <ul className="list-disc pl-6">
        {messages.map((message) => (
          <li key={message}>{message}</li>
        ))}
      </ul>
      <p>{body}</p>
      <div>
        <Button
          aria-busy={pending}
          disabled={pending}
          onClick={onAccept}
          type="button"
          variant="outline"
        >
          {accept}
        </Button>
      </div>
    </div>
  );
}

/**
 * What the API refused, in words where the page knows the reason (no answer or a 5xx to a new rotation, which may have saved it, 07 §1.4; the 409
 * `Conflict` of its key, still running or already saved); otherwise the standard error.
 */
function FailureMessage({ failure }: { failure: Exclude<Failure, { kind: 'changed' }> }) {
  const { t } = useTranslation();
  if (failure.kind === 'applied') {
    return (
      <AppliedNotice
        link={t(($) => $.page.schedules.rotations.form.applied.link)}
        text={t(($) => $.page.schedules.rotations.form.applied.body)}
        to={ROTATIONS}
      />
    );
  }

  if (failure.kind === 'running' || failure.kind === 'unknown') {
    // Still running (part 3m-6), or no answer or a 5xx, which may have saved it (part 3m-7): the same body goes again with the same key.
    return (
      <ErrorState
        body={t(($) => $.page.schedules.rotations.form[failure.kind].body)}
        supportCode={failure.problem.supportCode}
        title={t(($) => $.page.schedules.rotations.form[failure.kind].title)}
      />
    );
  }

  if (failure.kind === 'notFound') {
    return (
      <p className="rounded-card border border-border p-4" role="alert">
        {t(($) => $.page.schedules.rotations.form.notFound)}
      </p>
    );
  }

  if (failure.kind === 'shiftGone') {
    return (
      <ErrorState
        body={t(($) => $.page.schedules.rotations.form.shiftGone.body)}
        supportCode={failure.problem.supportCode}
        title={t(($) => $.page.schedules.rotations.form.shiftGone.title)}
      />
    );
  }

  return failure.problem.status === 403 ? (
    // 07: only a scope over the whole tenant creates or changes a rotation (`SUPUESTO` 57), and the session does not say the scope of a permission.
    <ErrorState
      body={t(($) => $.page.schedules.rotations.form.forbidden.body)}
      supportCode={failure.problem.supportCode}
      title={t(($) => $.page.schedules.rotations.form.forbidden.title)}
    />
  ) : (
    <ErrorState supportCode={failure.problem.supportCode} />
  );
}
