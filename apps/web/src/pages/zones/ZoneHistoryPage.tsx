import {
  geofencesVersions,
  getGeofencesVersionsQueryKey,
  type GeofenceVersionView,
  type GeofenceView,
  type WorkSiteView,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import { ZonesMap, type ShownZone } from '@jornada/map';
import { Button, DataTable, ErrorState } from '@jornada/ui-web';
import type { ColumnDef } from '@tanstack/react-table';
import { useId, useMemo, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';
import { LoadingRows } from '../schedules/SchedulesPage';
import { SITES, useWorkSite } from '../sites/site';
import {
  COUNTRY_ZOOM,
  MEXICO,
  SITE_ZOOM,
  middleOf,
  shapeOfVersion,
  siteLocation,
  useSiteZones,
  versionShapeLabel,
  zonesPath,
} from './zone';

/** A version with its number, counted from the first one: the API lists them the most recent first. */
interface NumberedVersion {
  version: GeofenceVersionView;
  number: number;
}

/**
 * The history of a zone (UX-092 "lista con vigencia y versiones", RF-ADM-004 CA2; BLK-F1-010 part 10g-2): each version with its shape in words and
 * the moments it started and stopped counting in the zone of the work site (RF-MOD-009), and the one chosen on the map. A change never rewrites a
 * version: a punch keeps the one it was evaluated with (07: GET /geofences/{geofenceId}/versions).
 */
export function ZoneHistoryPage() {
  const { t } = useTranslation();
  const { workSiteId = '', geofenceId = '' } = useParams();
  const site = useWorkSite(workSiteId);

  if (site.isPending) {
    return (
      <Shell>
        <LoadingRows />
      </Shell>
    );
  }

  if (site.isError) {
    return (
      <Shell>
        {site.error.status === 404 ? (
          <Notice>{t(($) => $.page.zones.siteNotFound)}</Notice>
        ) : (
          <ErrorState onRetry={() => void site.refetch()} supportCode={site.error.supportCode} />
        )}
        <div>
          <Link className="text-primary underline underline-offset-4" to={SITES}>
            {t(($) => $.page.zones.back)}
          </Link>
        </div>
      </Shell>
    );
  }

  return <History geofenceId={geofenceId} site={site.data} />;
}

function Shell({ children }: { children: ReactNode }) {
  return <section className="flex flex-col gap-4">{children}</section>;
}

function Notice({ children }: { children: ReactNode }) {
  return (
    <p className="max-w-prose rounded-card border border-border p-4" role="alert">
      {children}
    </p>
  );
}

function BackToZones({ site }: { site: WorkSiteView }) {
  const { t } = useTranslation();
  return (
    <div>
      <Link className="text-primary underline underline-offset-4" to={zonesPath(site.id)}>
        {t(($) => $.page.zones.history.back, { site: site.name })}
      </Link>
    </div>
  );
}

/** The zone is looked for among the zones of this work site, so the address never shows a zone of another work site under this one. */
function History({ site, geofenceId }: { site: WorkSiteView; geofenceId: string }) {
  const { t } = useTranslation();
  const { query, items } = useSiteZones(site.id, true);
  const zone = items.find((item) => item.id === geofenceId);

  if (zone === undefined) {
    if (query.isError) {
      return (
        <Shell>
          <ErrorState onRetry={() => void query.refetch()} supportCode={query.error.supportCode} />
          <BackToZones site={site} />
        </Shell>
      );
    }

    return query.isPending || query.hasNextPage ? (
      <Shell>
        <LoadingRows />
      </Shell>
    ) : (
      <Shell>
        <Notice>{t(($) => $.page.zones.history.notFound)}</Notice>
        <BackToZones site={site} />
      </Shell>
    );
  }

  return <Versions site={site} zone={zone} />;
}

function Versions({ site, zone }: { site: WorkSiteView; zone: GeofenceView }) {
  const { t } = useTranslation();
  const headingId = useId();
  const { query, items } = usePages<GeofenceVersionView>({
    queryKey: [...getGeofencesVersionsQueryKey(zone.id, { limit: PAGE_SIZE }), 'all'],
    fetchPage: (cursor, signal) => geofencesVersions(zone.id, pageParams({}, cursor), { signal }),
  });
  const numbered = useMemo<NumberedVersion[]>(
    () => items.map((version, index) => ({ version, number: items.length - index })),
    [items],
  );
  const [chosenId, setChosenId] = useState<string | null>(null);
  const chosen = numbered.find((item) => item.version.id === chosenId) ?? numbered[0];
  const chosenShape = chosen === undefined ? null : shapeOfVersion(chosen.version);
  const shown = useMemo<ShownZone[]>(
    () =>
      chosen === undefined || chosenShape === null
        ? []
        : [{ id: chosen.version.id, shape: chosenShape }],
    [chosen, chosenShape],
  );
  const location = siteLocation(site);
  const moment = (instant: string) =>
    t(($) => $.page.zones.list.sinceAt, {
      date: formatDate(instant, site.timeZone),
      time: formatTime(instant, site.timeZone),
    });

  const columns: ColumnDef<NumberedVersion>[] = [
    {
      header: t(($) => $.page.zones.history.number),
      id: 'number',
      cell: ({ row }) => <span className="tabular-nums">{row.original.number}</span>,
    },
    {
      header: t(($) => $.page.zones.history.shape),
      id: 'shape',
      cell: ({ row }) => versionShapeLabel(t, row.original.version),
    },
    {
      header: t(($) => $.page.zones.history.from),
      id: 'from',
      cell: ({ row }) => (
        <span className="whitespace-nowrap tabular-nums">
          {moment(row.original.version.validFrom)}
        </span>
      ),
    },
    {
      header: t(($) => $.page.zones.history.to),
      id: 'to',
      cell: ({ row }) => {
        const until = row.original.version.validTo;
        return until === null ? (
          t(($) => $.page.zones.history.current)
        ) : (
          <span className="whitespace-nowrap tabular-nums">{moment(until)}</span>
        );
      },
    },
    {
      header: t(($) => $.page.zones.list.actions),
      id: 'show',
      cell: ({ row }) => (
        <Button
          aria-label={t(($) => $.page.zones.history.showLabel, { number: row.original.number })}
          aria-pressed={row.original.version.id === chosen?.version.id}
          onClick={() => {
            setChosenId(row.original.version.id);
          }}
          type="button"
          variant="link"
        >
          {t(($) => $.page.zones.history.show)}
        </Button>
      ),
    },
  ];

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <BackToZones site={site} />
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.zones.history.title, { name: zone.name })}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.zones.history.intro)}</p>
      <ZonesMap
        center={chosenShape === null ? (location ?? MEXICO) : middleOf(chosenShape)}
        className="h-96 w-full rounded-card border border-border"
        label={t(($) => $.page.zones.history.map, {
          number: chosen?.number ?? 0,
          name: zone.name,
        })}
        zones={shown}
        zoom={chosenShape === null && location === null ? COUNTRY_ZOOM : SITE_ZOOM}
      />
      {query.isPending && <LoadingRows />}
      {query.isError && (
        <ErrorState onRetry={() => void query.refetch()} supportCode={query.error.supportCode} />
      )}
      {query.isSuccess && (
        <DataTable
          caption={t(($) => $.page.zones.history.caption)}
          columns={columns}
          data={numbered}
          getRowId={(item) => item.version.id}
          height={320}
        />
      )}
    </section>
  );
}
