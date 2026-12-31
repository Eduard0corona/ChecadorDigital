import {
  approvalPreviewGet,
  getApprovalPreviewGetQueryKey,
  type ApiProblem,
  type ApprovalPreviewLevel,
  type ApprovalPreviewView,
} from '@jornada/api-client';
import { Button, ErrorState, FormField, controlClasses, formatLocalDate } from '@jornada/ui-web';
import { useQuery } from '@tanstack/react-query';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ReauthNotice } from '../network/ReauthNotice';
import { WorkerSearch, type WorkerChoice } from '../policies/WorkerSearch';
import { LoadingRows } from '../schedules/SchedulesPage';
import { SUBJECT_KINDS } from './delegation';
import {
  assigneeLabel,
  configuredLabel,
  escalationLabel,
  kindLabel,
  thresholdLabel,
  useScopeLabel,
  validityLabel,
} from './route';

type Translate = ReturnType<typeof useTranslation>['t'];

const ids = {
  search: 'ruta-buscar-persona',
  person: 'ruta-persona',
  kind: 'ruta-tipo',
} as const;

/** What the person asked: whose request and of which kind. */
interface Asked {
  worker: WorkerChoice;
  kind: string;
}

/** Why the API gave no preview, as the page says it (07: 403, 404 of a person outside the scope, 400); a 401 asks to sign in again. */
type Refusal = 'forbidden' | 'notFound' | 'invalid';

function refusalOf(error: ApiProblem): Refusal | null {
  return error.status === 403
    ? 'forbidden'
    : error.status === 404
      ? 'notFound'
      : error.status === 400
        ? 'invalid'
        : null;
}

/** Who a level would reach in words: HR of the scope is a pool, without a person; anyone else by the name the API gives, or "Sin nombre". */
function approverLabel(t: Translate, level: ApprovalPreviewLevel): string {
  const kind = assigneeLabel(t, level.approver.kind);
  if (level.approver.kind === 'HrOfScope') {
    return kind;
  }

  return t(($) => $.page.structure.routes.preview.person, {
    name: level.approver.displayName ?? t(($) => $.page.structure.delegations.unnamed),
    kind,
  });
}

/**
 * Whether a level reaches someone of another kind than the one it is configured with (`SUPUESTO` 230 of the note, PA-F2-004-69): the API resolves it to the next one
 * who can decide (the manager above, or HR of the scope) and gives no reason, so the page says so without one. A reference to a policy is resolved by
 * the policy, never "another kind".
 */
const fellBack = (level: ApprovalPreviewLevel) =>
  level.configured.assignee !== 'PolicyReference' &&
  level.configured.assignee !== level.approver.kind;

/**
 * "¿A quién llegaría?" (UX-094; 07: GET /employees/{id}/approval-preview, part 4h-2b-1): a person found by name or number (07: GET /employees) and a kind
 * of request; the answer is the route in force today in the zone of the organization and who would decide each level, as the API resolves it, with the
 * assumptions the API lists. A conditional level is shown with its threshold, as if it held (resolution of PA-F2-004-56, (a)). It is a potential view:
 * the page never presents it as the route a request will take.
 *
 * Asking moves the focus to the result, which says the answer or why there is none (WCAG 2.4.3, 4.1.3); "Reintentar" leaves the focus there.
 */
export function RoutePreview({
  reduced,
  session,
}: {
  /** The minimal view for whoever simulates without reading the routes (`PA-F2-004-71` (b)): who each level reaches and the cautions, no configuration. */
  reduced: boolean;
  session: { title: string; body: string; expired: string; action: string };
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const [worker, setWorker] = useState<WorkerChoice | null>(null);
  const [kind, setKind] = useState('');
  const [errors, setErrors] = useState<{ person?: string; kind?: string }>({});
  const [asked, setAsked] = useState<Asked | null>(null);
  const resultRef = useRef<HTMLHeadingElement>(null);
  const preview = useQuery<ApprovalPreviewView, ApiProblem>({
    queryKey: getApprovalPreviewGetQueryKey(asked?.worker.id ?? '', {
      subjectKind: asked?.kind ?? '',
    }),
    queryFn: ({ signal }) =>
      approvalPreviewGet(asked?.worker.id ?? '', { subjectKind: asked?.kind ?? '' }, { signal }),
    enabled: asked !== null,
  });

  useEffect(() => {
    if (asked !== null) {
      resultRef.current?.focus();
    }
  }, [asked]);

  const refusal = preview.isError ? refusalOf(preview.error) : null;

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-4 rounded-card border border-border p-4"
    >
      <h3 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.structure.routes.preview.title)}
      </h3>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.structure.routes.preview.intro)}
      </p>
      <form
        className="flex flex-col gap-4"
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          const found = {
            ...(worker === null && {
              person: t(($) => $.page.structure.routes.preview.personError),
            }),
            ...(kind === '' && { kind: t(($) => $.page.structure.routes.preview.kindError) }),
          };
          setErrors(found);
          if (worker === null) {
            document.getElementById(ids.person)?.focus();
            return;
          }

          if (kind === '') {
            document.getElementById(ids.kind)?.focus();
            return;
          }

          setAsked({ worker, kind });
        }}
      >
        <WorkerSearch
          error={errors.person}
          ids={{ search: ids.search, results: ids.person }}
          labels={{
            search: t(($) => $.page.structure.routes.preview.search),
            results: t(($) => $.page.structure.routes.preview.results),
          }}
          onSelect={(choice) => {
            setWorker(choice);
            setErrors(({ kind: kindError }) => ({ ...(kindError && { kind: kindError }) }));
          }}
          selected={worker?.id ?? ''}
        />
        <FormField
          error={errors.kind}
          id={ids.kind}
          label={t(($) => $.page.structure.routes.preview.kind)}
          required
        >
          {(control) => (
            <select
              className={controlClasses}
              onChange={(event) => {
                setKind(event.target.value);
              }}
              value={kind}
              {...control}
            >
              <option value="">{t(($) => $.page.structure.routes.preview.chooseKind)}</option>
              {SUBJECT_KINDS.map((one) => (
                <option key={one} value={one}>
                  {kindLabel(t, one)}
                </option>
              ))}
            </select>
          )}
        </FormField>
        <div>
          <Button type="submit">{t(($) => $.page.structure.routes.preview.submit)}</Button>
        </div>
      </form>
      {asked !== null && (
        <section aria-busy={preview.isFetching} className="flex flex-col gap-3">
          <h4 className="text-body font-semibold" ref={resultRef} tabIndex={-1}>
            {t(($) => $.page.structure.routes.preview.result, {
              name: asked.worker.label,
              kind: kindLabel(t, asked.kind),
            })}
          </h4>
          {preview.isPending && <LoadingRows />}
          {preview.isError &&
            (preview.error.status === 401 ? (
              <ReauthNotice expired sessionEnded texts={session} />
            ) : refusal === null ? (
              <ErrorState
                onRetry={() => {
                  // The error goes away with its button: the focus waits on the title of the result.
                  resultRef.current?.focus();
                  void preview.refetch();
                }}
                supportCode={preview.error.supportCode}
              />
            ) : (
              <p className="max-w-prose rounded-card border border-destructive p-4" role="alert">
                {t(($) => $.page.structure.routes.preview.refused[refusal])}
              </p>
            ))}
          {preview.isSuccess &&
            (reduced ? (
              <ReducedResult preview={preview.data} />
            ) : (
              <PreviewResult preview={preview.data} />
            ))}
        </section>
      )}
    </section>
  );
}

/** The date and zone of the calculation and every assumption of the API, in its order: shown in both views. */
function Basis({ preview }: { preview: ApprovalPreviewView }) {
  const { t } = useTranslation();
  return (
    <>
      <p className="max-w-prose">
        {t(($) => $.page.structure.routes.preview.potential, {
          date: formatLocalDate(preview.date),
          zone: preview.timeZone,
        })}
      </p>
      {preview.assumptions.length > 0 && (
        <div className="flex flex-col gap-1">
          <p className="font-medium">{t(($) => $.page.structure.routes.preview.assumptions)}</p>
          <ul className="list-disc ps-6">
            {preview.assumptions.map((assumption) => (
              <li key={assumption.code}>{assumption.text}</li>
            ))}
          </ul>
        </div>
      )}
    </>
  );
}

/**
 * The minimal view (`PA-F2-004-71` (b), recommendation of the authorized assistant of Eduardo, comment 8260033446 of #603), for whoever simulates
 * without Policy.Configure: the chain that results, level by level, with who it would reach (the name and kind the API gives, HR of the scope as a
 * pool), the date and zone, "no route", every assumption and every caution of PA-F2-004-56 (a threshold as if it held, a level that falls to the next
 * one without a cause, the cutover). No id, version, days, configured kind or person, scope nor escalation of the configuration, and no read of the names
 * of a scope (`useScopeLabel` is never mounted here). It is a presentation only: the API answers the same fields 07 authorizes.
 */
function ReducedResult({ preview }: { preview: ApprovalPreviewView }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-col gap-3">
      <Basis preview={preview} />
      {preview.route === null ? (
        <p className="max-w-prose rounded-card border border-border p-4">
          {t(($) => $.page.structure.routes.preview.noRoute)}
        </p>
      ) : (
        <>
          <ol aria-label={t(($) => $.page.structure.routes.levels)} className="flex flex-col gap-3">
            {preview.levels.map((level, index) => {
              const threshold = thresholdLabel(t, level.configured);
              return (
                <li
                  className="flex flex-col gap-1 rounded-card border border-border p-3"
                  key={`${String(level.configured.level)}-${String(index)}`}
                >
                  <p className="font-medium">
                    {t(($) => $.page.structure.routes.preview.levelOnly, {
                      level: String(level.configured.level ?? index + 1),
                    })}
                  </p>
                  <p>
                    {t(($) => $.page.structure.routes.preview.reaches, {
                      who: approverLabel(t, level),
                    })}
                  </p>
                  {fellBack(level) && (
                    <p className="text-note">
                      {t(($) => $.page.structure.routes.preview.fellBackReduced)}
                    </p>
                  )}
                  {threshold !== null && (
                    <p className="text-note">
                      {level.assumedToApply
                        ? t(($) => $.page.structure.routes.preview.assumed, { threshold })
                        : t(($) => $.page.structure.routes.optional, { threshold })}
                    </p>
                  )}
                </li>
              );
            })}
          </ol>
          {preview.route.appliesAfterCutover && (
            <p className="rounded-card border border-border bg-muted p-3 text-note">
              <span className="font-medium">{t(($) => $.page.structure.routes.cutover)}</span>{' '}
              {preview.route.note}
            </p>
          )}
        </>
      )}
      <p className="max-w-prose text-note">{t(($) => $.page.structure.routes.preview.inbox)}</p>
    </div>
  );
}

/** The answer of the API: the assumptions first, the version that applies, each level and who it would reach, and the escalation. */
function PreviewResult({ preview }: { preview: ApprovalPreviewView }) {
  const { t } = useTranslation();
  const route = preview.route;
  const scopeLabel = useScopeLabel(
    route === null ? [] : [{ targetType: route.scopeType, targetId: route.scopeId }],
  );

  return (
    <div className="flex flex-col gap-3">
      <Basis preview={preview} />
      {route === null ? (
        <p className="max-w-prose rounded-card border border-border p-4">
          {t(($) => $.page.structure.routes.preview.noRoute)}
        </p>
      ) : (
        <>
          <p>
            {t(($) => $.page.structure.routes.preview.route, {
              version: String(route.version),
              scope: scopeLabel({ targetType: route.scopeType, targetId: route.scopeId }),
            })}
            {' · '}
            <span className="tabular-nums">{validityLabel(t, route)}</span>
          </p>
          <ol aria-label={t(($) => $.page.structure.routes.levels)} className="flex flex-col gap-3">
            {preview.levels.map((level, index) => {
              const threshold = thresholdLabel(t, level.configured);
              return (
                <li
                  className="flex flex-col gap-1 rounded-card border border-border p-3"
                  key={`${String(level.configured.level)}-${String(index)}`}
                >
                  <p className="font-medium">
                    {t(($) => $.page.structure.routes.level, {
                      level: String(level.configured.level ?? index + 1),
                      who: configuredLabel(t, level.configured),
                    })}
                  </p>
                  <p>
                    {t(($) => $.page.structure.routes.preview.reaches, {
                      who: approverLabel(t, level),
                    })}
                  </p>
                  {fellBack(level) && (
                    <p className="text-note">
                      {t(($) => $.page.structure.routes.preview.fellBack, {
                        configured: configuredLabel(t, level.configured),
                      })}
                    </p>
                  )}
                  {threshold !== null && (
                    <p className="text-note">
                      {level.assumedToApply
                        ? t(($) => $.page.structure.routes.preview.assumed, { threshold })
                        : t(($) => $.page.structure.routes.optional, { threshold })}
                    </p>
                  )}
                </li>
              );
            })}
          </ol>
          {route.appliesAfterCutover && (
            <p className="rounded-card border border-border bg-muted p-3 text-note">
              <span className="font-medium">{t(($) => $.page.structure.routes.cutover)}</span>{' '}
              {route.note}
            </p>
          )}
        </>
      )}
      {preview.escalation !== null && (
        <p>
          <span className="font-medium">{t(($) => $.page.structure.routes.escalation.title)}</span>{' '}
          {escalationLabel(t, preview.escalation)}
        </p>
      )}
    </div>
  );
}
