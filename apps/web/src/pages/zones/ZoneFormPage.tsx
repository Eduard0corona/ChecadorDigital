import {
  geofencesCreate,
  geofencesUpdate,
  getGeofencesListQueryKey,
  type ApiProblem,
  type GeofenceDraft,
  type GeofenceView,
  type WorkSiteView,
} from '@jornada/api-client';
import { GeofenceEditor, draftOfShape, type DrawnShape } from '@jornada/map';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleAlert } from 'lucide-react';
import { useId, useMemo, useState, type ReactNode } from 'react';
import { useFieldArray, useForm, useWatch, type FieldPath } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useRecentAuthentication } from '../../app/session';
import { ReauthNotice } from '../network/ReauthNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { useWorkSite } from '../sites/site';
import {
  COUNTRY_ZOOM,
  MEXICO,
  NAME_MAX,
  RADIUS_MAX,
  RADIUS_MIN,
  SITE_ZOOM,
  VERTICES_MAX,
  VERTICES_MIN,
  middleOf,
  shapeOfVersion,
  siteLocation,
  useReauthTexts,
  useSiteZones,
  zonesPath,
  type ZoneSavedState,
} from './zone';

/** Degrees as the API keeps them (`decimal(9,6)`): up to three digits and six decimals. */
const DEGREES = /^-?\d{1,3}(?:\.\d{1,6})?$/;

/** A radius in whole meters. */
const WHOLE = /^\d{1,5}$/;

const degreesIn = (text: string, limit: number) => {
  const value = text.trim();
  return DEGREES.test(value) && Math.abs(Number(value)) <= limit;
};

const SHAPES = ['Circle', 'Polygon'] as const;

/** The fields of the shape: the editor without a map, which the map also fills (UX-092, WCAG 2.5.7). */
const SHAPE_FIELDS = ['shape', 'lat', 'lon', 'radius', 'vertices'] as const;

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  name: 'zona-nombre',
  shape: 'zona-forma',
  lat: 'zona-latitud',
  lon: 'zona-longitud',
  radius: 'zona-radio',
  vertices: 'zona-vertices',
} as const;

/** The field of a coordinate of a vertex (React Hook Form names the rows of an array by their index). */
const vertexPath = (index: number, part: 'lat' | 'lon') =>
  ['vertices', String(index), part].join('.') as `vertices.${number}.${'lat' | 'lon'}`;

const vertexId = (index: number, part: 'lat' | 'lon') =>
  `zona-vertice-${String(index + 1)}-${part}`;

interface Vertex {
  lat: string;
  lon: string;
}

interface Values {
  name: string;
  shape: '' | (typeof SHAPES)[number];
  lat: string;
  lon: string;
  radius: string;
  vertices: Vertex[];
}

/** The fields of a shape: what the map drew, or the zone saved before. */
function fieldsOf(shape: DrawnShape | null): Omit<Values, 'name'> {
  if (shape === null) {
    return { shape: '', lat: '', lon: '', radius: '', vertices: [] };
  }

  return shape.kind === 'circle'
    ? {
        shape: 'Circle',
        lat: String(shape.center.lat),
        lon: String(shape.center.lon),
        radius: String(shape.radiusM),
        vertices: [],
      }
    : {
        shape: 'Polygon',
        lat: '',
        lon: '',
        radius: '',
        vertices: shape.ring.map((point) => ({ lat: String(point.lat), lon: String(point.lon) })),
      };
}

/** The shape the fields describe, once they are valid. */
function shapeOf(values: Omit<Values, 'name'>): DrawnShape | null {
  switch (values.shape) {
    case 'Circle':
      return {
        kind: 'circle',
        center: { lat: Number(values.lat), lon: Number(values.lon) },
        radiusM: Number(values.radius),
      };
    case 'Polygon':
      return {
        kind: 'polygon',
        ring: values.vertices.map((vertex) => ({
          lat: Number(vertex.lat),
          lon: Number(vertex.lon),
        })),
      };
    default:
      return null;
  }
}

const VERTEX_ERROR = /^polygon\.coordinates\[0\]\[(\d+)\]$/;

/**
 * Where an error of the API goes (07 §1.3, `GeofenceRules`): the center of a circle on its latitude, a vertex of the polygon (`polygon.coordinates[0][i]`)
 * on its row, and the rest of the polygon (self-crossing, outside Mexico) on the table of vertices.
 */
function fieldOf(key: string, vertices: number): FieldPath<Values> | null {
  switch (key) {
    case 'name':
      return 'name';
    case 'shape':
      return 'shape';
    case 'center':
      return 'lat';
    case 'radiusM':
      return 'radius';
    case 'polygon':
      return 'vertices';
    default: {
      const index = Number(VERTEX_ERROR.exec(key)?.[1] ?? Number.NaN);
      return Number.isInteger(index)
        ? index < vertices
          ? vertexPath(index, 'lat')
          : 'vertices'
        : null;
    }
  }
}

/**
 * UX-092, a zone of a work site (RF-ADM-004; BLK-F1-010 part 10g-1): a new one (07: POST /work-sites/{workSiteId}/geofences) or a change of one
 * (PUT /geofences/{geofenceId}: a new version from now, or only its name). The zone is drawn on the map or written as coordinates in the editor without
 * a map: both are the same fields, and the API validates the zone (50 to 2,000 m, up to 50 vertices, without crossing itself, inside Mexico). Saving asks
 * for a recent authentication (07 §2.2), so without it the page asks to confirm the identity first; the sign-in comes back here.
 */
export function ZoneFormPage() {
  const { t } = useTranslation();
  const { workSiteId = '', geofenceId } = useParams();
  const site = useWorkSite(workSiteId);

  if (site.isPending) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        <LoadingRows />
      </section>
    );
  }

  if (site.isError) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        {site.error.status === 404 ? (
          <Notice>{t(($) => $.page.zones.siteNotFound)}</Notice>
        ) : (
          <ErrorState onRetry={() => void site.refetch()} supportCode={site.error.supportCode} />
        )}
        <BackToZones workSiteId={workSiteId} />
      </section>
    );
  }

  return geofenceId === undefined ? (
    <NewZone site={site.data} />
  ) : (
    <ChangeZone geofenceId={geofenceId} site={site.data} />
  );
}

function Page({ title, children }: { title: string; children: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {title}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.zones.form.intro)}</p>
      {children}
    </section>
  );
}

function Notice({ children }: { children: ReactNode }) {
  return (
    <p className="max-w-prose rounded-card border border-border p-4" role="alert">
      {children}
    </p>
  );
}

function BackToZones({ workSiteId }: { workSiteId: string }) {
  const { t } = useTranslation();
  return (
    <div>
      <Link className="text-primary underline underline-offset-4" to={zonesPath(workSiteId)}>
        {t(($) => $.page.zones.form.cancel)}
      </Link>
    </div>
  );
}

function ReauthPanel({ expired = false }: { expired?: boolean }) {
  return (
    <div className="rounded-card border border-border p-4">
      <ReauthNotice expired={expired} texts={useReauthTexts()} />
    </div>
  );
}

function NewZone({ site }: { site: WorkSiteView }) {
  const { t } = useTranslation();
  const recent = useRecentAuthentication();
  const title = t(($) => $.page.zones.form.newTitle, { site: site.name });
  if (site.status !== 'Active') {
    return (
      <Page title={title}>
        <Notice>{t(($) => $.page.zones.form.siteInactive)}</Notice>
        <BackToZones workSiteId={site.id} />
      </Page>
    );
  }

  return recent ? (
    <ZoneForm site={site} title={title} />
  ) : (
    <Page title={title}>
      <ReauthPanel />
    </Page>
  );
}

/**
 * The zone to change, found among the zones of its work site (07 has no GET of a single geofence). Its form starts again when the zone changes (its ETag),
 * as after "Volver a cargar".
 */
function ChangeZone({ site, geofenceId }: { site: WorkSiteView; geofenceId: string }) {
  const { t } = useTranslation();
  const recent = useRecentAuthentication();
  const { query, items } = useSiteZones(site.id, true);
  const zone = items.find((item) => item.id === geofenceId);

  if (zone === undefined) {
    if (query.isError) {
      return (
        <section className="flex max-w-3xl flex-col gap-4">
          <ErrorState onRetry={() => void query.refetch()} supportCode={query.error.supportCode} />
          <BackToZones workSiteId={site.id} />
        </section>
      );
    }

    return query.isPending || query.hasNextPage ? (
      <section className="flex max-w-3xl flex-col gap-4">
        <LoadingRows />
      </section>
    ) : (
      <section className="flex max-w-3xl flex-col gap-4">
        <Notice>{t(($) => $.page.zones.form.notFound)}</Notice>
        <BackToZones workSiteId={site.id} />
      </section>
    );
  }

  const title = t(($) => $.page.zones.form.changeTitle, { name: zone.name });
  if (zone.status !== 'Active') {
    return (
      <Page title={title}>
        <Notice>{t(($) => $.page.zones.form.inactive)}</Notice>
        <BackToZones workSiteId={site.id} />
      </Page>
    );
  }

  return recent ? (
    <ZoneForm key={zone.etag} site={site} title={title} zone={zone} />
  ) : (
    <Page title={title}>
      <ReauthPanel />
    </Page>
  );
}

/** What the API answered to a save that the form shows in its place. */
type Failure =
  | { kind: 'reauth' }
  | { kind: 'changed' }
  | { kind: 'notFound' }
  | { kind: 'inactive' }
  | { kind: 'other'; problem: ApiProblem };

function ZoneForm({
  site,
  zone,
  title,
}: {
  site: WorkSiteView;
  zone?: GeofenceView;
  title: string;
}) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const mapHeadingId = useId();
  const manualHeadingId = useId();
  const [failure, setFailure] = useState<Failure | null>(null);
  const saved = useMemo(
    () =>
      zone?.currentVersion === null || zone === undefined
        ? null
        : shapeOfVersion(zone.currentVersion),
    [zone],
  );
  // What the map shows when it opens: the zone saved before, or the one of the fields after "Ver en el mapa", which opens the map again with it.
  const [onMap, setOnMap] = useState({ shape: saved, opened: 0 });
  const location = siteLocation(site);
  const schema = useMemo(
    () =>
      z
        .object({
          name: z
            .string()
            .trim()
            .min(
              1,
              t(($) => $.page.zones.form.nameError),
            )
            .max(
              NAME_MAX,
              t(($) => $.page.zones.form.nameError),
            ),
          shape: z.enum(['', ...SHAPES]),
          lat: z.string(),
          lon: z.string(),
          radius: z.string(),
          vertices: z.array(z.object({ lat: z.string(), lon: z.string() })),
        })
        .superRefine((values, context) => {
          const issue = (path: (string | number)[], message: string) => {
            context.addIssue({ code: 'custom', path, message });
          };
          if (values.shape === '') {
            issue(
              ['shape'],
              t(($) => $.page.zones.form.shapeError),
            );
            return;
          }

          if (values.shape === 'Circle') {
            if (!degreesIn(values.lat, 90)) {
              issue(
                ['lat'],
                t(($) => $.page.zones.form.latitudeError),
              );
            }

            if (!degreesIn(values.lon, 180)) {
              issue(
                ['lon'],
                t(($) => $.page.zones.form.longitudeError),
              );
            }

            const radius = values.radius.trim();
            if (!WHOLE.test(radius) || Number(radius) < RADIUS_MIN || Number(radius) > RADIUS_MAX) {
              issue(
                ['radius'],
                t(($) => $.page.zones.form.radiusError),
              );
            }

            return;
          }

          // A count out of range is said of the whole table; the rows are checked once there are as many as a polygon has.
          if (values.vertices.length < VERTICES_MIN || values.vertices.length > VERTICES_MAX) {
            issue(
              ['vertices'],
              t(($) => $.page.zones.form.verticesError),
            );
            return;
          }

          values.vertices.forEach((vertex, index) => {
            if (!degreesIn(vertex.lat, 90) || !degreesIn(vertex.lon, 180)) {
              issue(
                ['vertices', index, 'lat'],
                t(($) => $.page.zones.form.vertexError, { number: index + 1 }),
              );
            }
          });
        }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { name: zone?.name ?? '', ...fieldsOf(saved) },
  });
  const vertices = useFieldArray({ control: form.control, name: 'vertices' });
  const shape = useWatch({ control: form.control, name: 'shape' });
  const radius = useWatch({ control: form.control, name: 'radius' });

  /** What the map drew or adjusted goes to the fields; a cleared map leaves them empty, as a new drawing does until it is finished. */
  const fromMap = (drawn: DrawnShape | null) => {
    const fields = fieldsOf(drawn);
    const options = { shouldDirty: true, shouldValidate: form.formState.isSubmitted };
    form.setValue('shape', fields.shape, options);
    form.setValue('lat', fields.lat, options);
    form.setValue('lon', fields.lon, options);
    form.setValue('radius', fields.radius, options);
    vertices.replace(fields.vertices);
    if (!form.formState.isSubmitted) {
      form.clearErrors([...SHAPE_FIELDS]);
    }
  };

  /** "Ver en el mapa": the fields, once valid, open the map again with their zone. */
  const showOnMap = async () => {
    if (await form.trigger([...SHAPE_FIELDS], { shouldFocus: true })) {
      setOnMap((current) => ({ shape: shapeOf(form.getValues()), opened: current.opened + 1 }));
    }
  };

  const keyFor = useIdempotencyKey();
  const save = useMutation<GeofenceView, ApiProblem, GeofenceDraft>({
    mutationFn: (draft) =>
      zone === undefined
        ? geofencesCreate(site.id, draft, withIdempotencyKey(keyFor(draft)))
        : geofencesUpdate(zone.id, draft, { headers: { 'If-Match': zone.etag } }),
    onSuccess: async (done) => {
      await queryClient.invalidateQueries({ queryKey: getGeofencesListQueryKey(site.id) });
      const state: ZoneSavedState = { zone: { name: done.name, created: zone === undefined } };
      await navigate(zonesPath(site.id), { state });
    },
    onError: (error) => {
      if (error.status === 401) {
        // 05 §8.3: the authentication went past its window while the person drew; the API refused the save, and nothing was written.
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

      if (error.code === 'DuplicateGeofenceName') {
        form.setError(
          'name',
          { message: t(($) => $.page.zones.form.nameTaken) },
          { shouldFocus: true },
        );
        return;
      }

      if (error.code === 'ReferenceInactive') {
        setFailure({ kind: 'inactive' });
        return;
      }

      const count = form.getValues('vertices').length;
      const placed =
        error.status === 400
          ? Object.entries(error.problem.errors ?? {}).flatMap(([key, messages]) => {
              const field = fieldOf(key, count);
              return field === null ? [] : [{ field, message: messages.join(' ') }];
            })
          : [];
      if (placed.length === 0) {
        setFailure({ kind: 'other', problem: error });
        return;
      }

      placed.forEach(({ field, message }, index) => {
        form.setError(field, { message }, { shouldFocus: index === 0 });
      });
    },
  });

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? [
          ...(['name', 'shape', 'lat', 'lon', 'radius'] as const).flatMap((field) => {
            const message = errors[field]?.message;
            return message ? [{ id: ids[field], message }] : [];
          }),
          ...(errors.vertices?.message
            ? [{ id: ids.vertices, message: errors.vertices.message }]
            : []),
          ...vertices.fields.flatMap((_, index) => {
            const message = errors.vertices?.[index]?.lat?.message;
            return message ? [{ id: vertexId(index, 'lat'), message }] : [];
          }),
        ]
      : [];

  if (failure?.kind === 'reauth') {
    return (
      <Page title={title}>
        <ReauthPanel expired />
      </Page>
    );
  }

  const shapeErrorId = errors.shape?.message ? `${ids.shape}-error` : undefined;
  const verticesError = errors.vertices?.message;
  const sliderValue = Math.min(RADIUS_MAX, Math.max(RADIUS_MIN, Number(radius) || RADIUS_MIN));

  return (
    <Page title={title}>
      {zone !== undefined && (
        <p className="max-w-prose rounded-card border border-border p-4">
          {t(($) => $.page.zones.form.history)}
        </p>
      )}
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            const drawn = shapeOf(values);
            if (drawn === null) {
              return;
            }

            setFailure(null);
            save.mutate(draftOfShape(values.name, drawn));
          })(event)
        }
      >
        <FormField
          description={t(($) => $.page.zones.form.nameHelp)}
          error={errors.name?.message}
          id={ids.name}
          label={t(($) => $.page.zones.form.name)}
          required
        >
          {(control) => (
            <input
              autoComplete="off"
              className={controlClasses}
              maxLength={NAME_MAX}
              {...control}
              {...form.register('name')}
            />
          )}
        </FormField>
        <section aria-labelledby={mapHeadingId} className="flex flex-col gap-2">
          <h2 className="font-semibold" id={mapHeadingId}>
            {t(($) => $.page.zones.form.mapTitle)}
          </h2>
          <GeofenceEditor
            key={onMap.opened}
            center={onMap.shape !== null ? middleOf(onMap.shape) : (location ?? MEXICO)}
            defaultValue={onMap.shape}
            onChange={fromMap}
            zoom={onMap.shape !== null || location !== null ? SITE_ZOOM : COUNTRY_ZOOM}
          />
        </section>
        <section aria-labelledby={manualHeadingId} className="flex flex-col gap-4">
          <h2 className="font-semibold" id={manualHeadingId}>
            {t(($) => $.page.zones.form.manualTitle)}
          </h2>
          <p className="max-w-prose text-muted-foreground">
            {t(($) => $.page.zones.form.manualIntro)}
          </p>
          <fieldset className="flex flex-col gap-1">
            <legend className="text-label font-medium">{t(($) => $.page.zones.form.shape)}</legend>
            <div className="flex flex-wrap gap-4">
              {SHAPES.map((choice, index) => {
                const registered = form.register('shape');
                return (
                  <label className="flex min-h-touch items-center gap-2" key={choice}>
                    <input
                      aria-describedby={shapeErrorId}
                      className="size-4"
                      id={index === 0 ? ids.shape : undefined}
                      type="radio"
                      value={choice}
                      {...registered}
                      onChange={(event) => {
                        // A polygon starts with the rows of its fewest vertices, to fill in.
                        if (choice === 'Polygon' && form.getValues('vertices').length === 0) {
                          vertices.replace(
                            Array.from({ length: VERTICES_MIN }, () => ({ lat: '', lon: '' })),
                          );
                        }

                        void registered.onChange(event);
                      }}
                    />
                    {t(($) => $.page.zones.form.shapes[choice])}
                  </label>
                );
              })}
            </div>
            {errors.shape?.message && (
              <p
                className="flex items-center gap-1 text-label text-status-danger"
                id={shapeErrorId}
              >
                <CircleAlert aria-hidden="true" className="size-4" />
                {errors.shape.message}
              </p>
            )}
          </fieldset>
          {shape === 'Circle' && (
            <div className="grid gap-4 sm:grid-cols-2">
              <FormField
                error={errors.lat?.message}
                id={ids.lat}
                label={t(($) => $.page.zones.form.latitude)}
                required
              >
                {(control) => (
                  <input
                    autoComplete="off"
                    className={`${controlClasses} tabular-nums`}
                    inputMode="decimal"
                    spellCheck={false}
                    {...control}
                    {...form.register('lat')}
                  />
                )}
              </FormField>
              <FormField
                error={errors.lon?.message}
                id={ids.lon}
                label={t(($) => $.page.zones.form.longitude)}
                required
              >
                {(control) => (
                  <input
                    autoComplete="off"
                    className={`${controlClasses} tabular-nums`}
                    inputMode="decimal"
                    spellCheck={false}
                    {...control}
                    {...form.register('lon')}
                  />
                )}
              </FormField>
              <FormField
                className="sm:col-span-2"
                description={t(($) => $.page.zones.form.radiusHelp)}
                error={errors.radius?.message}
                id={ids.radius}
                label={t(($) => $.page.zones.form.radius)}
                required
              >
                {(control) => (
                  <div className="flex flex-wrap items-center gap-4">
                    <input
                      className={`${controlClasses} w-32 tabular-nums`}
                      inputMode="numeric"
                      max={RADIUS_MAX}
                      min={RADIUS_MIN}
                      step={1}
                      type="number"
                      {...control}
                      {...form.register('radius')}
                    />
                    <input
                      aria-describedby={control['aria-describedby']}
                      aria-label={t(($) => $.page.zones.form.radiusSlider)}
                      className="min-w-48 flex-1"
                      max={RADIUS_MAX}
                      min={RADIUS_MIN}
                      onChange={(event) => {
                        form.setValue('radius', event.target.value, {
                          shouldDirty: true,
                          shouldValidate: form.formState.isSubmitted,
                        });
                      }}
                      step={1}
                      type="range"
                      value={sliderValue}
                    />
                  </div>
                )}
              </FormField>
            </div>
          )}
          {shape === 'Polygon' && (
            <fieldset
              aria-describedby={`${ids.vertices}-help${verticesError ? ` ${ids.vertices}-error` : ''}`}
              className="flex flex-col gap-2"
              id={ids.vertices}
              tabIndex={-1}
            >
              <legend className="text-label font-medium">
                {t(($) => $.page.zones.form.vertices)}
              </legend>
              <p className="text-note text-muted-foreground" id={`${ids.vertices}-help`}>
                {t(($) => $.page.zones.form.verticesHelp)}
              </p>
              {verticesError && (
                <p
                  className="flex items-center gap-1 text-label text-status-danger"
                  id={`${ids.vertices}-error`}
                >
                  <CircleAlert aria-hidden="true" className="size-4" />
                  {verticesError}
                </p>
              )}
              <table className="w-full max-w-2xl border-collapse text-left">
                <thead>
                  <tr>
                    <th className="py-1 pr-2 font-medium" scope="col">
                      {t(($) => $.page.zones.form.vertex)}
                    </th>
                    <th className="py-1 pr-2 font-medium" scope="col">
                      {t(($) => $.page.zones.form.latitudeColumn)}
                    </th>
                    <th className="py-1 pr-2 font-medium" scope="col">
                      {t(($) => $.page.zones.form.longitudeColumn)}
                    </th>
                    <th className="py-1 font-medium" scope="col">
                      {t(($) => $.page.zones.form.vertexActions)}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {vertices.fields.map((field, index) => {
                    const number = index + 1;
                    const error = errors.vertices?.[index]?.lat?.message;
                    const errorId = error ? `${vertexId(index, 'lat')}-error` : undefined;
                    return (
                      <tr className="align-top" key={field.id}>
                        <th className="py-1 pr-2 font-normal tabular-nums" scope="row">
                          {number}
                        </th>
                        <td className="py-1 pr-2">
                          <input
                            aria-describedby={errorId}
                            aria-invalid={error !== undefined}
                            aria-label={t(($) => $.page.zones.form.vertexLatitude, { number })}
                            autoComplete="off"
                            className={`${controlClasses} tabular-nums`}
                            id={vertexId(index, 'lat')}
                            inputMode="decimal"
                            spellCheck={false}
                            {...form.register(vertexPath(index, 'lat'))}
                          />
                          {error && (
                            <p
                              className="mt-1 flex items-center gap-1 text-label text-status-danger"
                              id={errorId}
                            >
                              <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
                              {error}
                            </p>
                          )}
                        </td>
                        <td className="py-1 pr-2">
                          <input
                            aria-describedby={errorId}
                            aria-invalid={error !== undefined}
                            aria-label={t(($) => $.page.zones.form.vertexLongitude, { number })}
                            autoComplete="off"
                            className={`${controlClasses} tabular-nums`}
                            id={vertexId(index, 'lon')}
                            inputMode="decimal"
                            spellCheck={false}
                            {...form.register(vertexPath(index, 'lon'))}
                          />
                        </td>
                        <td className="py-1">
                          <Button
                            aria-label={t(($) => $.page.zones.form.removeVertex, { number })}
                            disabled={vertices.fields.length <= VERTICES_MIN}
                            onClick={() => {
                              vertices.remove(index);
                            }}
                            variant="ghost"
                          >
                            ×
                          </Button>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
              <div>
                <Button
                  disabled={vertices.fields.length >= VERTICES_MAX}
                  onClick={() => {
                    vertices.append({ lat: '', lon: '' });
                  }}
                  variant="outline"
                >
                  {t(($) => $.page.zones.form.addVertex)}
                </Button>
              </div>
            </fieldset>
          )}
          {shape !== '' && (
            <div>
              <Button onClick={() => void showOnMap()} variant="outline">
                {t(($) => $.page.zones.form.show)}
              </Button>
            </div>
          )}
        </section>
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
            {t(($) => $.page.zones.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={zonesPath(site.id)}>{t(($) => $.page.zones.form.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'changed' && (
          <div className="flex flex-col gap-2 rounded-card border border-border p-4" role="alert">
            <p className="max-w-prose">{t(($) => $.page.zones.form.changed)}</p>
            <div>
              <Button
                onClick={() =>
                  void queryClient.invalidateQueries({
                    queryKey: getGeofencesListQueryKey(site.id),
                  })
                }
                variant="outline"
              >
                {t(($) => $.page.zones.form.reload)}
              </Button>
            </div>
          </div>
        )}
        {failure?.kind === 'notFound' && (
          <Notice>
            {zone === undefined
              ? t(($) => $.page.zones.siteNotFound)
              : t(($) => $.page.zones.form.notFound)}
          </Notice>
        )}
        {failure?.kind === 'inactive' && (
          <Notice>
            {zone === undefined
              ? t(($) => $.page.zones.form.siteInactive)
              : t(($) => $.page.zones.form.inactive)}
          </Notice>
        )}
        {failure?.kind === 'other' &&
          (failure.problem.status === 403 ? (
            <ErrorState
              body={t(($) => $.page.zones.form.forbidden.body)}
              supportCode={failure.problem.supportCode}
              title={t(($) => $.page.zones.form.forbidden.title)}
            />
          ) : (
            <ErrorState supportCode={failure.problem.supportCode} />
          ))}
      </form>
    </Page>
  );
}
