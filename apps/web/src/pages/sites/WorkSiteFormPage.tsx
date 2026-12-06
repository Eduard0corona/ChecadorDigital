import {
  getEmployersListQueryKey,
  getWorkSitesGetQueryKey,
  getWorkSitesListQueryKey,
  workSitesCreate,
  workSitesUpdate,
  type ApiProblem,
  type WorkSiteDraft,
  type WorkSiteView,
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
import { CircleAlert } from 'lucide-react';
import { lazy, Suspense, useEffect, useId, useMemo, useState, type ReactNode } from 'react';
import { useController, useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import { PartBoundary } from '../../app/PartBoundary';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import {
  ADDRESS_FIELDS,
  AddressFieldset,
  addressDefaults,
  addressFieldOf,
  addressOf,
  addressShape,
  isAddressField,
} from '../address';
import { Messages } from '../schedules/NewSchedulePage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { numberOf } from '../zones/zone';
import { useAllEmployers } from './WorkSitesPage';
import {
  KINDS,
  SITES,
  ZONES,
  isKind,
  isValidSiteCode,
  isZone,
  municipalityZone,
  suggestedZone,
  useWorkSite,
  type SiteSavedState,
} from './site';

/** The map of the point, in its own chunk with MapLibre: loaded when the person opens it. */
const SiteLocationMap = lazy(() =>
  import('./SiteLocationMap').then((module) => ({ default: module.SiteLocationMap })),
);

/** The fields of the form, in the order they are shown (and listed in the summary of errors). */
const FIELDS = [
  'name',
  'code',
  'kind',
  ...ADDRESS_FIELDS,
  'latitude',
  'longitude',
  'timeZone',
  'employerIds',
] as const;

/** Degrees as the API keeps them (`decimal(9,6)`), inside Mexico as the API checks them (RF-ADM-003). */
const DEGREES = /^-?\d{1,3}(?:\.\d{1,6})?$/;
const LATITUDE = { min: 14, max: 33 };
const LONGITUDE = { min: -119, max: -86 };

const degreesIn = (text: string, range: { min: number; max: number }) =>
  DEGREES.test(text) && Number(text) >= range.min && Number(text) <= range.max;

/** Degrees of the API (a number, or its text) as the form writes them; empty without them. */
const degreesText = (value: number | string | null | undefined) => {
  const number = numberOf(value);
  return number === null ? '' : String(number);
};
type Field = (typeof FIELDS)[number];

const isField = (value: string): value is Field => (FIELDS as readonly string[]).includes(value);

const idOf = (field: Field) => `centro-${field}`;

/**
 * The field of the form a path of an error of the API names: the address is under `address` (07 §1.3), so `address.street` is `street`; an error of
 * one of the employers (`employerIds[0]`) is of the employers.
 */
function fieldOf(path: string): Field | null {
  if (path.startsWith('address.')) {
    return addressFieldOf(path, 'address');
  }

  if (path.startsWith('employerIds')) {
    return 'employerIds';
  }

  return isField(path) && !isAddressField(path) ? path : null;
}

/** What the API answered to a save that the form shows in its place. */
type Failure =
  | { kind: 'changed' }
  | { kind: 'notFound' }
  | { kind: 'inactive' }
  | { kind: 'other'; problem: ApiProblem };

/** UX-092 (RF-ADM-003): a new work site or a change to one. */
export function WorkSiteFormPage() {
  const { workSiteId } = useParams();
  return workSiteId === undefined ? <SiteForm /> : <EditSite workSiteId={workSiteId} />;
}

function Page({ name, children }: { name?: string; children: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {name === undefined
          ? t(($) => $.page.sites.form.newTitle)
          : t(($) => $.page.sites.form.editTitle, { name })}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.sites.form.intro)}</p>
      {children}
    </section>
  );
}

/** A work site read from the API (07: GET /work-sites/{workSiteId}) and its form. */
function EditSite({ workSiteId }: { workSiteId: string }) {
  const { t } = useTranslation();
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
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.sites.form.notFound)}
          </p>
        ) : (
          <ErrorState onRetry={() => void site.refetch()} supportCode={site.error.supportCode} />
        )}
        <div>
          <Link className="text-primary underline underline-offset-4" to={SITES}>
            {t(($) => $.page.sites.form.cancel)}
          </Link>
        </div>
      </section>
    );
  }

  // A new version of the work site is a new form: what the person had written was about the version before.
  return <SiteForm key={site.data.etag} site={site.data} />;
}

/**
 * The form of a work site (UX-092): its name, its code, its kind, its address, its zone and the employers that operate at it (O-3: at least one). The
 * zone starts as the one the API suggests for the state of the address (RF-ADM-003 CA1: an address in Hermosillo suggests America/Hermosillo), or for
 * the municipality the API holds when its zone differs from the state's (Juárez, in Chihuahua, suggests America/Ciudad_Juarez), which the person may
 * change. The point of the work site is written or picked on a map opened on demand (UX-092 "ubicación con pin manual o coordenadas pegadas",
 * BLK-F1-010 part 10g-3); a point moved or removed sends no municipality code, so the API looks for the one of the new point (10c-2), and an
 * unchanged one keeps the code the API holds, since a PUT carries the whole draft. A work site read from the API is saved with its ETag (07 §1.6); a new one with its
 * Idempotency-Key.
 */
function SiteForm({ site }: { site?: WorkSiteView }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const employers = useAllEmployers();
  // The active employers, and those already operating here that became inactive: the API keeps them, so the form shows them as they are.
  const choices = employers.items
    .filter(
      (employer) =>
        employer.status === 'Active' || (site?.employerIds.includes(employer.id) ?? false),
    )
    .sort((a, b) => a.legalName.localeCompare(b.legalName, 'es-MX'));
  const schema = useMemo(
    () =>
      z
        .object({
          name: z
            .string()
            .trim()
            .min(
              1,
              t(($) => $.page.sites.form.nameError),
            )
            .max(
              200,
              t(($) => $.page.sites.form.nameError),
            ),
          code: z
            .string()
            .trim()
            .toUpperCase()
            .refine(
              isValidSiteCode,
              t(($) => $.page.sites.form.codeError),
            ),
          kind: z.string(),
          ...addressShape(t),
          latitude: z.string().trim(),
          longitude: z.string().trim(),
          timeZone: z.string(),
          employerIds: z.array(z.string()).min(
            1,
            t(($) => $.page.sites.form.employersError),
          ),
        })
        .superRefine((values, context) => {
          // The point goes whole or not at all, as the API asks ("La ubicación lleva latitud y longitud, o ninguna").
          if ((values.latitude === '') !== (values.longitude === '')) {
            context.addIssue({
              code: 'custom',
              path: [values.latitude === '' ? 'latitude' : 'longitude'],
              message: t(($) => $.page.sites.form.locationPair),
            });
            return;
          }

          if (values.latitude !== '' && !degreesIn(values.latitude, LATITUDE)) {
            context.addIssue({
              code: 'custom',
              path: ['latitude'],
              message: t(($) => $.page.sites.form.latitudeError),
            });
          }

          if (values.longitude !== '' && !degreesIn(values.longitude, LONGITUDE)) {
            context.addIssue({
              code: 'custom',
              path: ['longitude'],
              message: t(($) => $.page.sites.form.longitudeError),
            });
          }
        }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      name: site?.name ?? '',
      code: site?.code ?? '',
      kind: site?.kind ?? 'Office',
      ...addressDefaults(site?.address),
      latitude: degreesText(site?.latitude),
      longitude: degreesText(site?.longitude),
      timeZone: site?.timeZone ?? '',
      employerIds: site?.employerIds ?? [],
    },
  });
  // The employers are a controlled group: a box only adds or removes its own employer, so one of the site that has no box yet (on a page not read,
  // or one that failed) stays as it is, and the PUT does not close its link.
  const {
    field: {
      value: chosenEmployers,
      onChange: setEmployers,
      onBlur: blurEmployers,
      name: employersName,
      ref: employersRef,
    },
  } = useController({ control: form.control, name: 'employerIds' });
  const toggleEmployer = (employerId: string, checked: boolean) => {
    setEmployers(
      checked
        ? [...chosenEmployers, employerId]
        : chosenEmployers.filter((chosen) => chosen !== employerId),
    );
  };
  // Once every employer is read again, a chosen one that is no longer a choice (it became inactive, as a 409 `ReferenceInactive` says) leaves the
  // value as it left the screen: otherwise the form would send it again and get the same 409, with no box to clear.
  const employersRead =
    employers.query.isSuccess && !employers.query.hasNextPage && !employers.query.isFetching;
  const goneEmployers = employersRead
    ? chosenEmployers
        .filter((chosen) => !choices.some((employer) => employer.id === chosen))
        .join(' ')
    : '';
  useEffect(() => {
    if (goneEmployers !== '') {
      const gone = goneEmployers.split(' ');
      form.setValue(
        'employerIds',
        form.getValues('employerIds').filter((chosen) => !gone.includes(chosen)),
      );
      form.setError('employerIds', { message: t(($) => $.page.sites.form.employersGone) });
    }
  }, [goneEmployers, form, t]);
  const stateCode = useWatch({ control: form.control, name: 'stateCode' });
  const latitude = useWatch({ control: form.control, name: 'latitude' }).trim();
  const longitude = useWatch({ control: form.control, name: 'longitude' }).trim();
  // The point of the form when it is one the API takes, for the map.
  const point =
    degreesIn(latitude, LATITUDE) && degreesIn(longitude, LONGITUDE)
      ? { lat: Number(latitude), lon: Number(longitude) }
      : null;
  // A point moved (or removed) sends no municipality: the API looks for the one of the new point (10c-2), so the zone it suggests is not known here.
  const moved =
    numberOf(latitude) !== numberOf(site?.latitude) ||
    numberOf(longitude) !== numberOf(site?.longitude);
  const pointPending = moved && latitude !== '' && longitude !== '';
  // The municipality is not on the screen: the one the API holds suggests its zone while the state and the point are still its own (10c-1).
  const municipalityCode = moved ? null : (site?.municipalityCode ?? null);
  const suggested = suggestedZone(stateCode, municipalityCode);
  const byMunicipality = municipalityZone(stateCode, municipalityCode) !== null;
  const [mapOpen, setMapOpen] = useState(false);
  const pick = (picked: { lat: number; lon: number }) => {
    const options = { shouldDirty: true, shouldValidate: form.formState.isSubmitted };
    form.setValue('latitude', picked.lat.toFixed(6), options);
    form.setValue('longitude', picked.lon.toFixed(6), options);
  };
  const zoneName = (zone: string) =>
    isZone(zone)
      ? t(($) => $.page.sites.form.zone, { name: t(($) => $.geo.zones[zone]), zone })
      : zone;

  const keyFor = useIdempotencyKey();
  const save = useMutation<WorkSiteView, ApiProblem, WorkSiteDraft>({
    mutationFn: (draft) =>
      site === undefined
        ? workSitesCreate(draft, withIdempotencyKey(keyFor(draft)))
        : workSitesUpdate(site.id, draft, { headers: { 'If-Match': site.etag } }),
    onSuccess: async (saved) => {
      queryClient.setQueryData(getWorkSitesGetQueryKey(saved.id), saved);
      await queryClient.invalidateQueries({ queryKey: getWorkSitesListQueryKey() });
      const state: SiteSavedState = { site: { name: saved.name, created: site === undefined } };
      await navigate(SITES, { state });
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

      if (error.code === 'DuplicateWorkSiteCode') {
        form.setError(
          'code',
          { message: t(($) => $.page.sites.form.codeTaken) },
          { shouldFocus: true },
        );
        return;
      }

      if (error.code === 'ReferenceInactive') {
        setFailure({ kind: 'inactive' });
        // An employer became inactive after the form read them: reading them again drops it from the choices.
        void queryClient.invalidateQueries({ queryKey: getEmployersListQueryKey() });
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      for (const [path, messages] of Object.entries(errors)) {
        const field = fieldOf(path);
        if (field !== null) {
          form.setError(field, { message: messages.join(' ') }, { shouldFocus: true });
        } else {
          rest.push(...messages);
        }
      }

      if (Object.keys(errors).length === 0) {
        setFailure({ kind: 'other', problem: error });
      }

      setGeneral(rest);
    },
  });

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? FIELDS.flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: idOf(field), message }] : [];
        })
      : [];
  const employersId = idOf('employerIds');
  const employersError = errors.employerIds?.message;

  return (
    <Page name={site?.name}>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setGeneral([]);
            save.mutate({
              code: values.code,
              name: values.name,
              kind: values.kind,
              address: addressOf(values),
              municipalityCode: moved ? null : (site?.municipalityCode ?? null),
              // As text, so the six decimals reach the API as written (07 §1.4: a decimal may travel as its text).
              latitude: values.latitude === '' ? null : values.latitude,
              longitude: values.longitude === '' ? null : values.longitude,
              timeZone: values.timeZone === '' ? null : values.timeZone,
              employerIds: values.employerIds,
            });
          })(event)
        }
      >
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={errors.name?.message}
            id={idOf('name')}
            label={t(($) => $.page.sites.form.name)}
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
            description={t(($) => $.page.sites.form.codeHelp)}
            error={errors.code?.message}
            id={idOf('code')}
            label={t(($) => $.page.sites.form.code)}
            required
          >
            {(control) => (
              <input
                autoComplete="off"
                className={`${controlClasses} font-mono uppercase`}
                maxLength={32}
                {...control}
                {...form.register('code')}
              />
            )}
          </FormField>
        </div>
        <FormField
          error={errors.kind?.message}
          id={idOf('kind')}
          label={t(($) => $.page.sites.form.kind)}
          required
        >
          {(control) => (
            <select className={controlClasses} {...control} {...form.register('kind')}>
              {KINDS.map((kind) => (
                <option key={kind} value={kind}>
                  {t(($) => $.page.sites.kinds[kind])}
                </option>
              ))}
              {site !== undefined && !isKind(site.kind) && (
                <option value={site.kind}>{site.kind}</option>
              )}
            </select>
          )}
        </FormField>
        <AddressFieldset
          errors={errors}
          idOf={idOf}
          legend={t(($) => $.page.sites.form.address)}
          register={(field) => form.register(field)}
        />
        <fieldset className="flex flex-col gap-4">
          <legend className="mb-2 font-semibold">{t(($) => $.page.sites.form.location)}</legend>
          <p className="max-w-prose text-muted-foreground">
            {t(($) => $.page.sites.form.locationIntro)}
          </p>
          <div className="grid gap-4 sm:grid-cols-2">
            <FormField
              error={errors.latitude?.message}
              id={idOf('latitude')}
              label={t(($) => $.page.sites.form.latitude)}
            >
              {(control) => (
                <input
                  autoComplete="off"
                  className={`${controlClasses} tabular-nums`}
                  inputMode="decimal"
                  spellCheck={false}
                  {...control}
                  {...form.register('latitude')}
                />
              )}
            </FormField>
            <FormField
              error={errors.longitude?.message}
              id={idOf('longitude')}
              label={t(($) => $.page.sites.form.longitude)}
            >
              {(control) => (
                <input
                  autoComplete="off"
                  className={`${controlClasses} tabular-nums`}
                  inputMode="decimal"
                  spellCheck={false}
                  {...control}
                  {...form.register('longitude')}
                />
              )}
            </FormField>
          </div>
          <div className="flex flex-wrap gap-2">
            <Button
              aria-expanded={mapOpen}
              onClick={() => {
                setMapOpen(!mapOpen);
              }}
              type="button"
              variant="outline"
            >
              {t(($) => $.page.sites.form.pickOnMap)}
            </Button>
            {(latitude !== '' || longitude !== '') && (
              <Button
                onClick={() => {
                  const options = { shouldDirty: true, shouldValidate: form.formState.isSubmitted };
                  form.setValue('latitude', '', options);
                  form.setValue('longitude', '', options);
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.sites.form.clearLocation)}
              </Button>
            )}
          </div>
          {mapOpen && (
            // The map is optional (the coordinates can be written, WCAG 2.5.7): if its chunk does not download or MapLibre fails, the notice takes its
            // place and the form keeps what was written.
            <PartBoundary
              fallback={
                <ErrorState
                  body={t(($) => $.page.sites.form.mapFailedBody)}
                  title={t(($) => $.page.sites.form.mapFailed)}
                />
              }
            >
              <Suspense fallback={<LoadingRows />}>
                <SiteLocationMap
                  label={t(($) => $.page.sites.form.locationMap)}
                  onPick={pick}
                  point={point}
                />
              </Suspense>
            </PartBoundary>
          )}
        </fieldset>
        <FormField
          description={t(($) => $.page.sites.form.timeZoneHelp)}
          error={errors.timeZone?.message}
          id={idOf('timeZone')}
          label={t(($) => $.page.sites.form.timeZone)}
          required
        >
          {(control) => (
            <select className={controlClasses} {...control} {...form.register('timeZone')}>
              <option value="">
                {pointPending
                  ? t(($) => $.page.sites.form.suggestedByPoint)
                  : suggested === null
                    ? t(($) => $.page.sites.form.suggestedPending)
                    : byMunicipality
                      ? t(($) => $.page.sites.form.suggestedByMunicipality, {
                          zone: zoneName(suggested),
                        })
                      : t(($) => $.page.sites.form.suggested, { zone: zoneName(suggested) })}
              </option>
              {ZONES.map((zone) => (
                <option key={zone} value={zone}>
                  {zoneName(zone)}
                </option>
              ))}
              {site !== undefined && !isZone(site.timeZone) && (
                <option value={site.timeZone}>{site.timeZone}</option>
              )}
            </select>
          )}
        </FormField>
        <fieldset
          aria-describedby={[
            `${employersId}-description`,
            employersError ? `${employersId}-error` : '',
          ]
            .filter(Boolean)
            .join(' ')}
          className="flex flex-col gap-2"
          id={employersId}
          ref={employersRef}
          tabIndex={-1}
        >
          <legend className="mb-1 text-label font-medium">
            {t(($) => $.page.sites.form.employers)}
          </legend>
          <p className="text-note text-muted-foreground" id={`${employersId}-description`}>
            {t(($) => $.page.sites.form.employersHelp)}
          </p>
          {employers.query.isPending && <LoadingRows />}
          {employers.query.isError && (
            <ErrorState
              onRetry={() => void employers.query.refetch()}
              supportCode={employers.query.error.supportCode}
            />
          )}
          {employers.query.isSuccess && choices.length === 0 && (
            <p>{t(($) => $.page.sites.form.noEmployers)}</p>
          )}
          <div className="flex flex-col gap-1">
            {choices.map((employer) => (
              <label className="flex min-h-touch items-center gap-2" key={employer.id}>
                <input
                  checked={chosenEmployers.includes(employer.id)}
                  className="size-5"
                  name={employersName}
                  onBlur={blurEmployers}
                  onChange={(event) => {
                    toggleEmployer(employer.id, event.target.checked);
                  }}
                  type="checkbox"
                  value={employer.id}
                />
                {employer.status === 'Active'
                  ? employer.legalName
                  : t(($) => $.page.sites.form.inactiveEmployer, { name: employer.legalName })}
              </label>
            ))}
          </div>
          {employersError && (
            <p
              className="flex items-center gap-1 text-label text-status-danger"
              id={`${employersId}-error`}
            >
              <CircleAlert aria-hidden="true" className="size-4" />
              {employersError}
            </p>
          )}
        </fieldset>
        <Messages messages={general} />
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
            {t(($) => $.page.sites.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={SITES}>{t(($) => $.page.sites.form.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'changed' && site !== undefined && (
          <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="alert">
            <p>{t(($) => $.page.sites.form.changed)}</p>
            <div>
              <Button
                onClick={() => {
                  // The version read again has another ETag, which is the key of the form: it starts again from what is saved now.
                  void queryClient.invalidateQueries({
                    queryKey: getWorkSitesGetQueryKey(site.id),
                  });
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.sites.form.reload)}
              </Button>
            </div>
          </div>
        )}
        {failure?.kind === 'notFound' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.sites.form.notFound)}
          </p>
        )}
        {failure?.kind === 'inactive' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.sites.form.inactive)}
          </p>
        )}
        {failure?.kind === 'other' &&
          (failure.problem.status === 403 ? (
            <ErrorState
              body={t(($) => $.page.sites.form.forbidden.body)}
              supportCode={failure.problem.supportCode}
              title={t(($) => $.page.sites.form.forbidden.title)}
            />
          ) : (
            <ErrorState supportCode={failure.problem.supportCode} />
          ))}
      </form>
    </Page>
  );
}
