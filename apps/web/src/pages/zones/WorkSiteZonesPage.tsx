import {
  geofencesDeactivate,
  getGeofencesListQueryKey,
  type ApiProblem,
  type GeofenceView,
  type WorkSiteView,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import { ZonesMap, type LngLat, type ShownZone } from '@jornada/map';
import { Button, DataTable, EmptyState, ErrorState } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { Crosshair, MapPinned, Plus } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useParams } from 'react-router';
import { useHoldsOverOthers, useRecentAuthentication } from '../../app/session';
import { ReauthNotice } from '../network/ReauthNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { SITES, useWorkSite } from '../sites/site';
import { Simulate, type PickedPoint } from './Simulate';
import {
  COUNTRY_ZOOM,
  MANAGE_PERMISSION,
  MEXICO,
  SITE_ZOOM,
  changeZonePath,
  newZonePath,
  shapeOfVersion,
  siteLocation,
  useReauthTexts,
  useSiteZones,
  versionShapeLabel,
  zoneHistoryPath,
  zoneSavedOf,
} from './zone';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The state of a zone in words; one this web does not know yet is shown as the API names it. */
function statusLabel(t: Translate, status: string): string {
  return status === 'Active' || status === 'Inactive'
    ? t(($) => $.page.zones.statuses[status])
    : status;
}

/**
 * UX-092, "Zonas para registrar" of a work site (RF-ADM-004; BLK-F1-010 part 10g-1): the map with its active zones (CA1: a saved polygon is shown on
 * the map of the work site), and their list with the shape and the moment their version in force started counting. Whoever manages the zones adds a
 * new one, changes one (a new version: the earlier punches keep the zone they were evaluated with, CA2) or deactivates it. A zone is never deleted:
 * the API has no DELETE. Every reader opens the history of a zone, and whoever manages them simulates a punch at a point clicked on the map or
 * written ("Simular registro aquí", part 10g-2).
 */
export function WorkSiteZonesPage() {
  const { t } = useTranslation();
  const { workSiteId = '' } = useParams();
  const site = useWorkSite(workSiteId);

  if (site.isPending) {
    return (
      <section className="flex flex-col gap-4">
        <LoadingRows />
      </section>
    );
  }

  if (site.isError) {
    return (
      <section className="flex flex-col gap-4">
        {site.error.status === 404 ? (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.zones.siteNotFound)}
          </p>
        ) : (
          <ErrorState onRetry={() => void site.refetch()} supportCode={site.error.supportCode} />
        )}
        <BackToSites />
      </section>
    );
  }

  return <Zones site={site.data} />;
}

function BackToSites() {
  const { t } = useTranslation();
  return (
    <div>
      <Link className="text-primary underline underline-offset-4" to={SITES}>
        {t(($) => $.page.zones.back)}
      </Link>
    </div>
  );
}

function Zones({ site }: { site: WorkSiteView }) {
  const { t } = useTranslation();
  const headingId = useId();
  const canManage = useHoldsOverOthers(MANAGE_PERMISSION);
  const saved = zoneSavedOf(useLocation().state);
  const [includeInactive, setIncludeInactive] = useState(false);
  const [deactivated, setDeactivated] = useState<string | null>(null);
  const [chosen, setChosen] = useState<GeofenceView | null>(null);
  const [simulating, setSimulating] = useState(false);
  const [picked, setPicked] = useState<PickedPoint | null>(null);
  const [point, setPoint] = useState<LngLat | null>(null);
  const { query, items } = useSiteZones(site.id, includeInactive);
  const location = siteLocation(site);
  const shown = useMemo<ShownZone[]>(
    () =>
      items.flatMap((zone) => {
        const shape =
          zone.status === 'Active' && zone.currentVersion !== null
            ? shapeOfVersion(zone.currentVersion)
            : null;
        return shape === null ? [] : [{ id: zone.id, shape }];
      }),
    [items],
  );
  const siteActive = site.status === 'Active';
  const message =
    deactivated !== null
      ? t(($) => $.page.zones.deactivated, { name: deactivated })
      : saved !== null
        ? saved.created
          ? t(($) => $.page.zones.created, { name: saved.name })
          : t(($) => $.page.zones.saved, { name: saved.name })
        : null;

  const columns: ColumnDef<GeofenceView>[] = [
    { header: t(($) => $.page.zones.list.name), accessorKey: 'name' },
    {
      header: t(($) => $.page.zones.list.shape),
      id: 'shape',
      cell: ({ row }) => versionShapeLabel(t, row.original.currentVersion),
    },
    {
      header: t(($) => $.page.zones.list.since),
      id: 'since',
      cell: ({ row }) => {
        const version = row.original.currentVersion;
        return version === null ? null : (
          <span className="whitespace-nowrap tabular-nums">
            {t(($) => $.page.zones.list.sinceAt, {
              date: formatDate(version.validFrom, site.timeZone),
              time: formatTime(version.validFrom, site.timeZone),
            })}
          </span>
        );
      },
    },
    {
      header: t(($) => $.page.zones.list.status),
      id: 'status',
      cell: ({ row }) => statusLabel(t, row.original.status),
    },
    {
      header: t(($) => $.page.zones.list.actions),
      id: 'actions',
      cell: ({ row }) => (
        <div className="flex flex-wrap items-center gap-3">
          <Link
            aria-label={t(($) => $.page.zones.list.historyLabel, { name: row.original.name })}
            className="text-primary underline underline-offset-4"
            to={zoneHistoryPath(site.id, row.original.id)}
          >
            {t(($) => $.page.zones.list.history)}
          </Link>
          {canManage && row.original.status === 'Active' && (
            <>
              <Link
                aria-label={t(($) => $.page.zones.list.changeLabel, {
                  name: row.original.name,
                })}
                className="text-primary underline underline-offset-4"
                to={changeZonePath(site.id, row.original.id)}
              >
                {t(($) => $.page.zones.list.change)}
              </Link>
              <Button
                aria-label={t(($) => $.page.zones.list.deactivateLabel, {
                  name: row.original.name,
                })}
                onClick={() => {
                  setDeactivated(null);
                  setChosen(row.original);
                }}
                type="button"
                variant="link"
              >
                {t(($) => $.page.zones.list.deactivate)}
              </Button>
            </>
          )}
        </div>
      ),
    },
  ];

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <BackToSites />
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.zones.title, { name: site.name })}
        </h1>
        <div className="flex flex-wrap gap-2">
          {canManage && (
            <Button
              aria-pressed={simulating}
              onClick={() => {
                setSimulating(!simulating);
                setPicked(null);
                setPoint(null);
              }}
              type="button"
              variant="outline"
            >
              <Crosshair aria-hidden="true" />
              {t(($) => $.page.zones.simulate.toggle)}
            </Button>
          )}
          {canManage && siteActive && (
            <Button asChild>
              <Link to={newZonePath(site.id)}>
                <Plus aria-hidden="true" />
                {t(($) => $.page.zones.add)}
              </Link>
            </Button>
          )}
        </div>
      </div>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.zones.intro)}</p>
      {!siteActive && (
        <p className="max-w-prose rounded-card border border-border p-4">
          {t(($) => $.page.zones.siteInactive)}
        </p>
      )}
      {message !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {message}
        </p>
      )}
      {chosen !== null && (
        <Deactivate
          key={chosen.id}
          onCancel={() => {
            setChosen(null);
          }}
          onDone={(name) => {
            setChosen(null);
            setDeactivated(name);
          }}
          zone={chosen}
        />
      )}
      {location === null && shown.length === 0 && (
        <p className="max-w-prose text-muted-foreground">{t(($) => $.page.zones.noLocation)}</p>
      )}
      {simulating && <Simulate onPoint={setPoint} picked={picked} workSiteId={site.id} />}
      <ZonesMap
        center={location ?? MEXICO}
        className="h-96 w-full rounded-card border border-border"
        label={t(($) => $.page.zones.map, { name: site.name })}
        onPick={
          simulating
            ? (clicked) => {
                setPicked((before) => ({ point: clicked, count: (before?.count ?? 0) + 1 }));
              }
            : undefined
        }
        point={simulating ? point : null}
        zones={shown}
        zoom={location === null ? COUNTRY_ZOOM : SITE_ZOOM}
      />
      <label className="flex min-h-touch items-center gap-2">
        <input
          checked={includeInactive}
          className="size-4"
          onChange={(event) => {
            setIncludeInactive(event.target.checked);
          }}
          type="checkbox"
        />
        {t(($) => $.page.zones.showInactive)}
      </label>
      {query.isPending && <LoadingRows />}
      {query.isError && (
        <ErrorState onRetry={() => void query.refetch()} supportCode={query.error.supportCode} />
      )}
      {query.isSuccess && items.length === 0 && (
        <EmptyState
          body={t(($) => $.page.zones.empty.body)}
          icon={MapPinned}
          title={t(($) => $.page.zones.empty.title)}
        />
      )}
      {query.isSuccess && items.length > 0 && (
        <DataTable
          caption={t(($) => $.page.zones.list.caption)}
          columns={columns}
          data={items}
          getRowId={(zone) => zone.id}
          height={320}
        />
      )}
    </section>
  );
}

/** What the API answered to a deactivation that the panel shows in its place. */
type Failure =
  | { kind: 'reauth' }
  | { kind: 'changed' }
  | { kind: 'notFound' }
  | { kind: 'other'; problem: ApiProblem };

/**
 * The confirmation of a deactivation (07: POST /geofences/{geofenceId}/deactivate) with the ETag of the zone as the list read it (07 §1.6: If-Match),
 * so a zone changed by someone else in between is not deactivated blind. Without a recent authentication it asks to confirm the identity first (07
 * §2.2). The panel takes the focus when it opens, so a keyboard or a screen reader lands on the question.
 */
function Deactivate({
  zone,
  onCancel,
  onDone,
}: {
  zone: GeofenceView;
  onCancel: () => void;
  onDone: (name: string) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const queryClient = useQueryClient();
  const recent = useRecentAuthentication();
  const reauthTexts = useReauthTexts();
  const [failure, setFailure] = useState<Failure | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    heading.current?.focus();
  }, []);

  const readAgain = () =>
    queryClient.invalidateQueries({ queryKey: getGeofencesListQueryKey(zone.workSiteId) });
  const deactivate = useMutation<GeofenceView, ApiProblem, GeofenceView>({
    mutationFn: (chosen) =>
      geofencesDeactivate(chosen.id, { headers: { 'If-Match': chosen.etag } }),
    onSuccess: async (done) => {
      await readAgain();
      onDone(done.name);
    },
    onError: async (error) => {
      if (error.status === 401) {
        // 05 §8.3: the authentication went past its window; the API refused the deactivation, and nothing was written.
        setFailure({ kind: 'reauth' });
        return;
      }

      if (error.status === 412 || error.status === 404) {
        setFailure({ kind: error.status === 412 ? 'changed' : 'notFound' });
        await readAgain();
        return;
      }

      setFailure({ kind: 'other', problem: error });
    },
  });

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="font-semibold" id={headingId} ref={heading} tabIndex={-1}>
        {t(($) => $.page.zones.deactivate.title, { name: zone.name })}
      </h2>
      {!recent || failure?.kind === 'reauth' ? (
        <ReauthNotice expired={failure?.kind === 'reauth'} texts={reauthTexts} />
      ) : (
        <>
          <p className="max-w-prose">{t(($) => $.page.zones.deactivate.body)}</p>
          {failure?.kind === 'changed' && (
            <p role="alert">{t(($) => $.page.zones.deactivate.changed)}</p>
          )}
          {failure?.kind === 'notFound' && (
            <p role="alert">{t(($) => $.page.zones.deactivate.notFound)}</p>
          )}
          {failure?.kind === 'other' &&
            (failure.problem.status === 403 ? (
              <ErrorState
                body={t(($) => $.page.zones.deactivate.forbidden.body)}
                supportCode={failure.problem.supportCode}
                title={t(($) => $.page.zones.deactivate.forbidden.title)}
              />
            ) : (
              <ErrorState supportCode={failure.problem.supportCode} />
            ))}
        </>
      )}
      <div className="flex flex-wrap gap-2">
        {recent &&
          failure?.kind !== 'reauth' &&
          failure?.kind !== 'changed' &&
          failure?.kind !== 'notFound' && (
            <Button
              aria-busy={deactivate.isPending}
              disabled={deactivate.isPending}
              onClick={() => {
                setFailure(null);
                deactivate.mutate(zone);
              }}
              type="button"
            >
              {t(($) => $.page.zones.deactivate.confirm)}
            </Button>
          )}
        <Button onClick={onCancel} type="button" variant="outline">
          {t(($) => $.page.zones.deactivate.cancel)}
        </Button>
      </div>
    </section>
  );
}
