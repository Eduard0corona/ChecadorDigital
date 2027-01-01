import type { ApprovalRouteView } from '@jornada/api-client';
import { Button, EmptyState, ErrorState } from '@jornada/ui-web';
import { Route as RouteIcon } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useNavigate } from 'react-router';
import { ReauthNotice } from '../network/ReauthNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { RoutePreview } from './RoutePreview';
import {
  NEW_ROUTE,
  configuredLabel,
  escalationLabel,
  kindLabel,
  nextVersionPath,
  seriesOf,
  thresholdLabel,
  useAllRoutes,
  useRoutesAccess,
  useScopeLabel,
  validityLabel,
} from './route';
import { routeSavedOf, type RouteSaved } from './routeDraft';
import { StructureTabs } from './StructureTabs';

/** The text of each neutral notice of the editors (`SUPUESTO` 246): with no name nor id of the route. */
const SAVED = {
  saved: 'saved',
  before: 'savedBefore',
  equivalent: 'equivalent',
  equivalentLater: 'equivalentLater',
  unchanged: 'unchanged',
} as const satisfies Record<RouteSaved, string>;

/**
 * UX-094, "Rutas" (RF-ADM-009, RN-200, RN-203; BLK-F2-004 parts 4k-1 and 4k-3): the simulator "¿A quién llegaría?" (07: GET
 * /employees/{id}/approval-preview) for whoever holds Approval.Reassign and Organization.Manage over others, and the list of the routes (07: GET
 * /approval-routes) for whoever holds Policy.Configure. Each part mounts only for whoever has its permissions (`useRoutesAccess`): HR with both
 * permissions of the simulator gets the simulator alone, and the list, its reads and "Nueva ruta" never mount for them, not even by the address (part
 * 4k-3, `PA-F2-004-68` (b), recommendation of the authorized assistant of Eduardo, comment 8252457844 of #601). The API decides anyway: the page only
 * hides what the person cannot read or write.
 */
export function ApprovalRoutesPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const sectionId = useId();
  const sectionRef = useRef<HTMLHeadingElement>(null);
  const { lists, simulates } = useRoutesAccess();
  const session = {
    title: t(($) => $.page.structure.delegations.session.title),
    body: t(($) => $.page.structure.delegations.session.body),
    expired: t(($) => $.page.structure.delegations.session.body),
    action: t(($) => $.page.structure.delegations.session.action),
  };

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.structure.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.structure.intro)}</p>
      <StructureTabs />
      <section aria-labelledby={sectionId} className="flex max-w-4xl flex-col gap-6">
        <h2 className="text-heading font-semibold" id={sectionId} ref={sectionRef} tabIndex={-1}>
          {t(($) => $.page.structure.routes.title)}
        </h2>
        <p className="max-w-prose text-muted-foreground">
          {t(($) => $.page.structure.routes.intro)}
        </p>
        {simulates && <RoutePreview reduced={!lists} session={session} />}
        {lists && <RouteList sectionRef={sectionRef} session={session} />}
      </section>
    </section>
  );
}

/**
 * The list of every version of every route of the organization (07: GET /approval-routes, all its pages, with Policy.Configure: the administrator only,
 * `SUPUESTO` 151), read only, by kind and scope, each version with its days, its levels (who decides, and the threshold of an optional one), its
 * escalation and, when it activates an optional level, the note of the cutover as the API says it. "Nueva ruta" opens the editor of part 4k-2 (07:
 * POST); back from it, the result says what was saved, with the focus. Mounted only for whoever holds Policy.Configure (part 4k-3).
 */
function RouteList({
  sectionRef,
  session,
}: {
  sectionRef: RefObject<HTMLHeadingElement | null>;
  session: { title: string; body: string; expired: string; action: string };
}) {
  const { t } = useTranslation();
  const listId = useId();
  const { query, items } = useAllRoutes();
  const series = useMemo(() => seriesOf(items), [items]);
  const targets = useMemo(
    () => series.map((one) => ({ targetType: one.scopeType, targetId: one.scopeId })),
    [series],
  );
  const location = useLocation();
  const navigate = useNavigate();
  // The notice of the editor is read once, when the list mounts, and taken out of the history right away (comment 8260033446 of #603): back and forward
  // never show it again, and a new epoch, which mounts a new list, never sees the one of the epoch before.
  const [saved] = useState(() => routeSavedOf(location.state));
  const consumed = location.state !== null && saved !== null;
  useEffect(() => {
    if (consumed) {
      void navigate(`${location.pathname}${location.search}`, { replace: true, state: null });
    }
  }, [consumed, navigate, location.pathname, location.search]);
  const resultRef = useRef<HTMLParagraphElement>(null);
  const scopeLabel = useScopeLabel(targets);
  const arrived = saved !== null;
  useEffect(() => {
    // Back from the editor, whose button is gone: the focus goes to its result (WCAG 2.4.3).
    if (arrived) {
      resultRef.current?.focus();
    }
  }, [arrived]);

  return (
    <section aria-labelledby={listId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-heading font-semibold" id={listId}>
          {t(($) => $.page.structure.routes.list.title)}
        </h3>
        <Button asChild>
          <Link to={NEW_ROUTE}>{t(($) => $.page.structure.routes.list.add)}</Link>
        </Button>
      </div>
      <p
        aria-label={t(($) => $.page.structure.routes.list.resultLabel)}
        className={saved === null ? '' : 'max-w-prose rounded-card border border-border p-4'}
        ref={resultRef}
        role="status"
        tabIndex={-1}
      >
        {saved === null ? '' : t(($) => $.page.structure.routes.list[SAVED[saved]])}
      </p>
      {query.isPending && <LoadingRows />}
      {query.isError &&
        (query.error.status === 401 ? (
          <ReauthNotice expired sessionEnded texts={session} />
        ) : (
          <ErrorState
            onRetry={() => {
              // The error goes away with its button once the list is read: the focus waits on the title of the section.
              sectionRef.current?.focus();
              void query.refetch();
            }}
            supportCode={query.error.supportCode}
          />
        ))}
      {query.isSuccess && items.length === 0 && !query.hasNextPage && (
        <EmptyState
          body={t(($) => $.page.structure.routes.list.emptyBody)}
          icon={RouteIcon}
          title={t(($) => $.page.structure.routes.list.empty)}
        />
      )}
      {series.map((one) => (
        <article
          aria-label={t(($) => $.page.structure.routes.list.series, {
            kind: kindLabel(t, one.subjectKind),
            scope: scopeLabel({ targetType: one.scopeType, targetId: one.scopeId }),
          })}
          className="flex flex-col gap-3 rounded-card border border-border p-4"
          key={one.key}
        >
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h4 className="text-body font-semibold">
              {t(($) => $.page.structure.routes.list.series, {
                kind: kindLabel(t, one.subjectKind),
                scope: scopeLabel({ targetType: one.scopeType, targetId: one.scopeId }),
              })}
            </h4>
            {/* Its next version (part 4k-2b): the editor takes the last version of the series, the only one PUT accepts. */}
            <Button asChild variant="outline">
              <Link
                aria-label={t(($) => $.page.structure.routes.list.nextVersionOf, {
                  series: t(($) => $.page.structure.routes.list.series, {
                    kind: kindLabel(t, one.subjectKind),
                    scope: scopeLabel({ targetType: one.scopeType, targetId: one.scopeId }),
                  }),
                })}
                to={nextVersionPath(one.versions[one.versions.length - 1]?.id ?? '')}
              >
                {t(($) => $.page.structure.routes.list.nextVersion)}
              </Link>
            </Button>
          </div>
          <ol
            aria-label={t(($) => $.page.structure.routes.list.versions)}
            className="flex flex-col gap-4"
          >
            {one.versions.map((version) => (
              <RouteVersion key={version.id} version={version} />
            ))}
          </ol>
        </article>
      ))}
    </section>
  );
}

/** One version: its number and days, its levels, its escalation and the note of the cutover. */
function RouteVersion({ version }: { version: ApprovalRouteView }) {
  const { t } = useTranslation();
  return (
    <li className="flex flex-col gap-2 border-t border-border pt-3 first:border-t-0 first:pt-0">
      <p className="font-medium">
        {t(($) => $.page.structure.routes.version, { version: String(version.version) })}
        {' · '}
        <span className="tabular-nums">{validityLabel(t, version)}</span>
      </p>
      <ol aria-label={t(($) => $.page.structure.routes.levels)} className="flex flex-col gap-1">
        {version.levels.map((level, index) => {
          const threshold = thresholdLabel(t, level);
          return (
            <li key={`${String(level.level)}-${String(index)}`}>
              {t(($) => $.page.structure.routes.level, {
                level: String(level.level ?? index + 1),
                who: configuredLabel(t, level),
              })}
              {threshold !== null && (
                <span className="text-muted-foreground">
                  {' · '}
                  {t(($) => $.page.structure.routes.optional, { threshold })}
                </span>
              )}
            </li>
          );
        })}
      </ol>
      <p>
        <span className="font-medium">{t(($) => $.page.structure.routes.escalation.title)}</span>{' '}
        {escalationLabel(t, version.escalation)}
      </p>
      {version.appliesAfterCutover && (
        <p className="rounded-card border border-border bg-muted p-3 text-note">
          <span className="font-medium">{t(($) => $.page.structure.routes.cutover)}</span>{' '}
          {version.note}
        </p>
      )}
    </li>
  );
}
