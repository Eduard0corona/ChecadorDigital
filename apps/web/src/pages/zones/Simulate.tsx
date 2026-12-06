import {
  geofencesEvaluate,
  type ApiProblem,
  type GeofenceSimulationView,
} from '@jornada/api-client';
import type { LngLat } from '@jornada/map';
import { Button, ErrorState, FormField, controlClasses, zodResolver } from '@jornada/ui-web';
import { useMutation } from '@tanstack/react-query';
import { useEffect, useEffectEvent, useId, useMemo } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { z } from 'zod';
import { numberOf } from './zone';

type Translate = ReturnType<typeof useTranslation>['t'];

/** Degrees of a simulated point: any number of decimals, since it is a click on the map and not a shape that is kept (BLK-F1-010 §4). */
const DEGREES = /^-?\d{1,3}(?:\.\d+)?$/;

/** An accuracy in whole meters (07 `LocationEvidence`: 0 to 100,000 m). */
const WHOLE = /^\d{1,6}$/;
const ACCURACY_MAX = 100_000;

/**
 * The accuracy a simulation starts with. `SUPUESTO` (BLK-F1-010 part 10g-2): 20 m, a good reading of a phone outdoors and the one of the example of
 * RN-142. It is what the person tries, not a rule: the thresholds that decide come from the policy, and the answer says which ones it used.
 */
const DEFAULT_ACCURACY = '20';

/** Below this, a distance rounded to 10 m (D34) reads as "less than 10 m" rather than "0 m". */
const ROUNDING_M = 10;

const degreesIn = (text: string, limit: number) => {
  const value = text.trim();
  return DEGREES.test(value) && Math.abs(Number(value)) <= limit;
};

interface Values {
  lat: string;
  lon: string;
  accuracy: string;
}

/** A click on the map: its point and how many clicks came before, so the same point clicked twice simulates twice. */
export interface PickedPoint {
  point: LngLat;
  count: number;
}

function schemaOf(t: Translate) {
  return z.object({
    lat: z.string().refine((value) => degreesIn(value, 90), {
      message: t(($) => $.page.zones.simulate.latitudeError),
    }),
    lon: z.string().refine((value) => degreesIn(value, 180), {
      message: t(($) => $.page.zones.simulate.longitudeError),
    }),
    accuracy: z
      .string()
      .refine((value) => WHOLE.test(value.trim()) && Number(value) <= ACCURACY_MAX, {
        message: t(($) => $.page.zones.simulate.accuracyError),
      }),
  });
}

const formatNumber = (value: number) => value.toLocaleString('es-MX');

/**
 * What RN-142 said of the point, in the words of UX-092: "Dentro" / "Fuera, a 120 m del borde". `Indeterminate` without a version is a work site
 * without a zone in force; with one, a reading too coarse whose circle does not fit inside.
 */
export function resultText(t: Translate, view: GeofenceSimulationView, accuracyM: number): string {
  const name = view.geofenceName ?? '';
  switch (view.result) {
    case 'Inside':
      return t(($) => $.page.zones.simulate.inside, { name });
    case 'Outside': {
      const distance = numberOf(view.distanceM);
      return distance !== null && distance >= ROUNDING_M
        ? t(($) => $.page.zones.simulate.outside, { distance: formatNumber(distance), name })
        : t(($) => $.page.zones.simulate.outsideNear, { name });
    }
    case 'Indeterminate':
      return view.versionId === null
        ? t(($) => $.page.zones.simulate.noZone)
        : t(($) => $.page.zones.simulate.indeterminate, {
            accuracy: formatNumber(accuracyM),
            max: formatNumber(numberOf(view.maxAccuracyM) ?? 0),
            name,
          });
    default:
      return t(($) => $.page.zones.simulate.unknown, { result: view.result });
  }
}

/** The fields of the form for each key of an error of the API (07 §1.3). */
const FIELDS: Partial<Record<string, keyof Values>> = {
  lat: 'lat',
  lon: 'lon',
  accuracyM: 'accuracy',
};

/**
 * "Simular registro aquí" (UX-092, RF-ADM-004; BLK-F1-010 part 10g-2): what the zones of the work site would say of a punch at a point, now, with an
 * accuracy (07: POST /geofences/evaluate). The point comes from a click on the map, which simulates it at once, or is written (WCAG 2.5.7 and 2.1.1:
 * the same without a pointer). It only calculates: nothing is kept, so it asks for neither an Idempotency-Key nor a recent authentication.
 */
export function Simulate({
  workSiteId,
  picked,
  onPoint,
}: {
  workSiteId: string;
  picked: PickedPoint | null;
  onPoint: (point: LngLat) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const ids = { lat: useId(), lon: useId(), accuracy: useId() };
  const schema = useMemo(() => schemaOf(t), [t]);
  const form = useForm<Values>({
    resolver: zodResolver(schema),
    defaultValues: { lat: '', lon: '', accuracy: DEFAULT_ACCURACY },
  });
  const errors = form.formState.errors;
  const simulate = useMutation<
    GeofenceSimulationView,
    ApiProblem,
    { point: LngLat; accuracyM: number }
  >({
    mutationFn: ({ point, accuracyM }) =>
      geofencesEvaluate({
        workSiteId,
        lat: point.lat,
        lon: point.lon,
        accuracyM,
        at: null,
      }),
    onError: (error) => {
      for (const [key, messages] of Object.entries(error.problem.errors ?? {})) {
        const field = FIELDS[key];
        const message = messages[0];
        if (field !== undefined && message !== undefined) {
          form.setError(field, { type: 'server', message });
        }
      }
    },
  });

  const run = (values: Values) => {
    const point = { lat: Number(values.lat.trim()), lon: Number(values.lon.trim()) };
    onPoint(point);
    simulate.mutate({ point, accuracyM: Number(values.accuracy.trim()) });
  };
  // A check that fails leaves no answer behind: the result of an earlier point is never read as the one of the point now in the fields.
  const submit = form.handleSubmit(run, () => {
    simulate.reset();
  });

  // A click on the map writes its point with six decimals and simulates it at once ("clic en el mapa → Dentro / Fuera", UX-092). The point moves
  // on the map at once, also when what is written in the accuracy does not let it be simulated.
  const simulatePicked = useEffectEvent((point: LngLat) => {
    const lat = point.lat.toFixed(6);
    const lon = point.lon.toFixed(6);
    form.setValue('lat', lat, { shouldDirty: true });
    form.setValue('lon', lon, { shouldDirty: true });
    onPoint({ lat: Number(lat), lon: Number(lon) });
    void submit();
  });
  useEffect(() => {
    if (picked !== null) {
      simulatePicked(picked.point);
    }
  }, [picked]);

  const failure = simulate.error;
  const fieldFailure =
    failure?.status === 400 &&
    Object.keys(failure.problem.errors ?? {}).some((key) => FIELDS[key] !== undefined);

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-4 rounded-card border border-border p-4"
    >
      <h2 className="font-semibold" id={headingId}>
        {t(($) => $.page.zones.simulate.title)}
      </h2>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.zones.simulate.intro)}</p>
      <form className="flex flex-col gap-4" noValidate onSubmit={(event) => void submit(event)}>
        <div className="grid gap-4 sm:grid-cols-3">
          <FormField
            error={errors.lat?.message}
            id={ids.lat}
            label={t(($) => $.page.zones.simulate.latitude)}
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
            label={t(($) => $.page.zones.simulate.longitude)}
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
            description={t(($) => $.page.zones.simulate.accuracyHelp)}
            error={errors.accuracy?.message}
            id={ids.accuracy}
            label={t(($) => $.page.zones.simulate.accuracy)}
            required
          >
            {(control) => (
              <input
                className={`${controlClasses} tabular-nums`}
                inputMode="numeric"
                max={ACCURACY_MAX}
                min={0}
                step={1}
                type="number"
                {...control}
                {...form.register('accuracy')}
              />
            )}
          </FormField>
        </div>
        <div>
          <Button aria-busy={simulate.isPending} disabled={simulate.isPending} type="submit">
            {t(($) => $.page.zones.simulate.submit)}
          </Button>
        </div>
      </form>
      <div aria-live="polite" className="flex flex-col gap-1" role="status">
        {simulate.isSuccess && (
          <>
            <p className="font-semibold">
              {resultText(t, simulate.data, simulate.variables.accuracyM)}
            </p>
            <p className="text-muted-foreground">
              {t(($) => $.page.zones.simulate.thresholds, {
                max: formatNumber(numberOf(simulate.data.maxAccuracyM) ?? 0),
                margin: formatNumber(numberOf(simulate.data.marginM) ?? 0),
              })}
            </p>
          </>
        )}
      </div>
      {failure !== null &&
        !fieldFailure &&
        (failure.status === 404 ? (
          <p role="alert">{t(($) => $.page.zones.siteNotFound)}</p>
        ) : failure.status === 403 ? (
          <ErrorState
            body={t(($) => $.page.zones.simulate.forbidden.body)}
            supportCode={failure.supportCode}
            title={t(($) => $.page.zones.simulate.forbidden.title)}
          />
        ) : (
          <ErrorState supportCode={failure.supportCode} />
        ))}
    </section>
  );
}
