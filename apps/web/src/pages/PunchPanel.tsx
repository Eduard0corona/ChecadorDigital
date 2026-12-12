import { keyFromSelector, type SelectorKey } from 'i18next';
import {
  getMeGetPunchContextQueryKey,
  getPunchesListMineQueryKey,
  useMeGetPunchContext,
  usePunchesCreate,
  usePunchesListMine,
  type ApiProblem,
  type LocationEvidence,
  type MyPunchContext,
  type PunchPage,
  type PunchSubmission,
  type PunchSummary,
} from '@jornada/api-client';
import { formatTime } from '@jornada/i18n';
import { Button, PunchButton, TimeWithZone, punchIcons, type PunchAction } from '@jornada/ui-web';
import { useQueryClient } from '@tanstack/react-query';
import { useId, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  locationAskedBy,
  readLocation,
  targetAccuracyOf,
  type LocationAttempt,
} from '../app/location';
import { useOnline } from '../app/online';
import {
  browserCanPass,
  isEstimatedTime,
  nextActions,
  startOfLocalDay,
  uuidv7,
  webPunch,
} from '../app/punch';
import { PunchReceipt } from './PunchReceipt';

const typeLabels = {
  ClockIn: keyFromSelector(($) => $.punch.type.clockIn),
  ClockOut: keyFromSelector(($) => $.punch.type.clockOut),
  BreakStart: keyFromSelector(($) => $.punch.type.breakStart),
  BreakEnd: keyFromSelector(($) => $.punch.type.breakEnd),
} as const;

const alreadyRecordedLabels = {
  ClockIn: keyFromSelector(($) => $.page.punch.alreadyRecorded.clockIn),
  ClockOut: keyFromSelector(($) => $.page.punch.alreadyRecorded.clockOut),
  BreakStart: keyFromSelector(($) => $.page.punch.alreadyRecorded.breakStart),
  BreakEnd: keyFromSelector(($) => $.page.punch.alreadyRecorded.breakEnd),
} as const;

const isPunchAction = (type: string): type is PunchAction => type in typeLabels;

// The word of each state of a punch (09 §2.5), for the line of the last punch.
const statusLabels: Partial<Record<string, SelectorKey>> = {
  Valid: keyFromSelector(($) => $.punch.status.valid),
  UnderReview: keyFromSelector(($) => $.punch.status.underReview),
  Invalidated: keyFromSelector(($) => $.punch.status.invalidated),
};

// Why a punch is "en revisión", by the category of 07 `StatusReasonCategory` that the worker sees (RN-143).
const reviewReasonLabels = {
  LocationNotVerified: keyFromSelector(($) => $.page.punch.underReviewReason.locationNotVerified),
  TimeNotVerified: keyFromSelector(($) => $.page.punch.underReviewReason.timeNotVerified),
  DeviceNotVerified: keyFromSelector(($) => $.page.punch.underReviewReason.deviceNotVerified),
  IdentityNotVerified: keyFromSelector(($) => $.page.punch.underReviewReason.identityNotVerified),
  OutOfSequence: keyFromSelector(($) => $.page.punch.underReviewReason.outOfSequence),
  ManualReview: keyFromSelector(($) => $.page.punch.underReviewReason.manualReview),
} as const;

const isReviewReason = (category: string | null): category is keyof typeof reviewReasonLabels =>
  category !== null && category in reviewReasonLabels;

// Where the worker punches when the browser is not a channel of the day (09 F-02), by the work mode of `/me/punch-context` and each other channel.
const whereLabels = {
  OnSite: keyFromSelector(($) => $.page.punch.whereToPunch.onSite),
  Remote: keyFromSelector(($) => $.page.punch.whereToPunch.remote),
  Field: keyFromSelector(($) => $.page.punch.whereToPunch.field),
} as const;

const channelLabels = {
  App: keyFromSelector(($) => $.page.punch.channel.app),
  Kiosk: keyFromSelector(($) => $.page.punch.channel.kiosk),
  SupervisorAssisted: keyFromSelector(($) => $.page.punch.channel.supervisorAssisted),
} as const;

// What the rule reads of the location, before the browser asks (UX-004 in the web) and when a punch went without it (RF-VER-001 CA3).
const locationIntroLabels = {
  Geofence: keyFromSelector(($) => $.page.punch.locationIntro.geofence),
  FreeLocation: keyFromSelector(($) => $.page.punch.locationIntro.freeLocation),
} as const;

const locationMissingLabels = {
  denied: keyFromSelector(($) => $.page.punch.locationMissing.denied),
  unavailable: keyFromSelector(($) => $.page.punch.locationMissing.unavailable),
} as const;

const locationWhyLabels = {
  Geofence: keyFromSelector(($) => $.page.punch.locationWhy.geofence),
  FreeLocation: keyFromSelector(($) => $.page.punch.locationWhy.freeLocation),
} as const;

const isWorkMode = (mode: string | null): mode is keyof typeof whereLabels =>
  mode !== null && mode in whereLabels;

const isOtherChannel = (channel: string): channel is keyof typeof channelLabels =>
  channel in channelLabels;

/** The other channels of the day as one phrase of es-MX: "desde la app o en el kiosco". */
const either = new Intl.ListFormat('es-MX', { type: 'disjunction' });

/**
 * Whether the server may have recorded the punch although the answer says otherwise: no usable answer (the network), or a 5xx (a gateway or a balancer
 * that cut the answer after the API saved it, 502/503/504). Then the same body goes again, never a new key. Only a 4xx is an answer of the API that
 * recorded nothing.
 */
const mayHaveArrived = (error: ApiProblem) => error.isNetworkError || error.status >= 500;

/**
 * RN-023: in the client, a punch of the same type within `P.Attendance.duplicate_window_seconds` after another accepted one is not created. The window
 * of the person comes with `/me/punch-context` (`duplicateWindowSeconds`, from their policies); this is the default of 03 §12.3 (60 s), used only while
 * the context has not answered it (it loads or it failed).
 */
export const DUPLICATE_WINDOW_MS = 60_000;

/**
 * How often the panel reads the day of `/me/punch-context` again while the page is in view (React Query does not while it is hidden): a page left open
 * past midnight, or while an administrator changes the rule, offers what applies now within this time. SUPUESTO: 5 minutes, a read of a few fields.
 */
export const CONTEXT_REFRESH_MS = 5 * 60_000;

/**
 * What the panel needs from the browser (a test gives fixed ones): the wall clock (for the envelope and the local day), a monotonic clock (for the window
 * of RN-023, which a correction of the wall clock must not stretch), the random bytes of the key, the IANA zone, and one reading of the location at the
 * moment of a punch that asks for it (RF-VER-001).
 */
export interface PunchEnvironment {
  now: () => Date;
  monotonic: () => number;
  random: (bytes: Uint8Array<ArrayBuffer>) => Uint8Array<ArrayBuffer>;
  zone: () => string;
  locate: (targetAccuracyM: number) => Promise<LocationAttempt>;
}

export const browserEnvironment: PunchEnvironment = {
  now: () => new Date(),
  monotonic: () => performance.now(),
  random: (bytes) => crypto.getRandomValues(bytes),
  zone: () => Intl.DateTimeFormat().resolvedOptions().timeZone,
  // A page out of a secure context has no geolocation: the punch goes without a reading, "en revisión" (D18).
  locate: (targetAccuracyM) =>
    readLocation('geolocation' in navigator ? navigator.geolocation : undefined, targetAccuracyM),
};

/** Why a punch that asked for the location went without it: the person refused it, or the browser gave none in time. */
interface LocationMissing {
  kind: 'denied' | 'unavailable';
  asked: 'Geofence' | 'FreeLocation';
}

/** The latest punch of the person, whatever the day: the state of a night shift does not end at midnight (RF-MAR-004). */
const LATEST = { limit: 1 } as const;

/** What the last tap left behind. */
type Outcome =
  | { kind: 'recorded'; punch: PunchSummary }
  | { kind: 'duplicate'; action: PunchAction; punch: PunchSummary }
  | { kind: 'lost'; body: PunchSubmission }
  | { kind: 'rejected'; supportCode: string | null; refusal: Refusal };

/**
 * Why a punch was not recorded, when the API says so (07 §4, `409 PunchNotRecorded`): the account is not active (`InactiveEmployment`, or no reason), or
 * the rule of verification of the day does not offer the browser (`ChannelNotAllowed`, RF-VER-010 CA1), with the text of the API that says where to punch.
 */
type Refusal = { kind: 'notActive' } | { kind: 'channel'; detail: string | null } | null;

/**
 * UX-010 in the portal of the worker (`/mi`, 09 §3.4 `[WT]`; BLK-F0-012 and BLK-F1-007 part 7e-1, on the punch API of BLK-F1-006): the state of the
 * day, the next valid punch with `PunchButton`, the receipt of what was recorded (UX-012, `PunchReceipt`), the last punch with its receipt and the
 * punches of today. The official time is the one of the server (RN-007); the panel shows it in the zone of capture.
 *
 * The web keeps no queue offline (RF-MAR-016 SUPUESTO, UX-010 `[WT]`): while the browser knows it has no network, the buttons are disabled with "use
 * the app". A network that is up but does not reach the API is a lost answer, handled below.
 *
 * A channel the rule of the day does not offer has no button (RF-VER-011, RN-141; 09 F-02): when `/me/punch-context` says that the browser is not a
 * channel of today, the panel says where to punch instead (RF-VER-010 CA1). Only that answer hides the buttons: while it loads, when it fails, or for an
 * account that is not active (whose refusal keeps the attempt, RF-MAR-001 CA3), the buttons stay and the server decides. A type of punch whose rule asks
 * for a QR or a photo, which a browser does not take, has no button either, and when none is left the panel says to use the app or the kiosk (09 §3.2).
 * A lost punch keeps its button whatever the context says, because sending that same body again is always safe.
 *
 * A punch is never recorded twice by the web (RN-023, RF-MAR-005):
 * - a tap mints one key (`clientPunchId`); an answer that is lost (the network or a 5xx) is retried with the same body, and after the retries the
 *   button of that punch sends that same body again, so the server answers the original punch if the first request had arrived;
 * - a 4xx says only that its own request recorded nothing: when an earlier attempt of the same body may have arrived, the body is still kept as lost;
 * - after an error the lists are read again, so a lost punch that did arrive is seen as recorded;
 * - the buttons stay disabled from the tap until the state of the person is read again;
 * - a punch of the same type within the window of RN-023 of the person (from `/me/punch-context`) after another accepted one is not sent.
 * Only a 4xx to a body none of whose attempts may have arrived lets the next tap mint a new key.
 */
export function PunchPanel({
  environment = browserEnvironment,
}: {
  environment?: PunchEnvironment;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const todayParams = useMemo(
    () => ({ fromInstant: startOfLocalDay(environment.now()), limit: 50 }),
    [environment],
  );
  const latestQuery = usePunchesListMine(LATEST);
  const today = usePunchesListMine(todayParams);
  // Read again when the page comes back into view (the app turns that off for every other query), every CONTEXT_REFRESH_MS while it is in view, and
  // after a refusal of the channel: a page left open from another day, or from before a change of the rule, must not keep a notice that hides a punch
  // the rule allows today (MAJOR of #146; RF-VER-010 CA2, RN-141). The server still decides by the day of the punch.
  const context = useMeGetPunchContext({
    query: { refetchOnWindowFocus: 'always', refetchInterval: CONTEXT_REFRESH_MS },
  });
  const online = useOnline();
  const receiptId = useId();
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  const [receiptOpen, setReceiptOpen] = useState(false);
  const [sending, setSending] = useState<PunchAction | null>(null);
  // While the browser looks for the location of the punch being sent (up to 15 s, RF-VER-001), and why the last one went without it.
  const [locating, setLocating] = useState(false);
  const [locationMissing, setLocationMissing] = useState<LocationMissing | null>(null);
  // Whether an attempt of the body being sent may have arrived (the network or a 5xx): one mutation at a time, so one flag for the current body.
  const uncertain = useRef(false);
  const [acceptedAt, setAcceptedAt] = useState<
    Partial<Record<PunchAction, { at: number; punch: PunchSummary }>>
  >({});

  const create = usePunchesCreate({
    mutation: {
      // Only an answer that may hide a recorded punch is retried, and with the same body (the same key): the server answers the original (RN-023 a).
      retry: (failures: number, error: ApiProblem) => {
        if (mayHaveArrived(error)) {
          uncertain.current = true;
        }

        return failures < 2 && mayHaveArrived(error);
      },
      onSuccess: (result) => {
        const punch = result.punch;
        setOutcome({ kind: 'recorded', punch });
        if (isPunchAction(punch.type)) {
          const type = punch.type;
          setAcceptedAt((current) => ({
            ...current,
            [type]: { at: environment.monotonic(), punch },
          }));
        }

        // The new state at once, before the lists are read again: the buttons of the old state are never offered after the answer.
        queryClient.setQueryData<PunchPage>(getPunchesListMineQueryKey(LATEST), {
          items: [punch],
          nextCursor: null,
        });
        queryClient.setQueryData<PunchPage>(getPunchesListMineQueryKey(todayParams), (page) => ({
          items: [punch, ...(page?.items ?? []).filter((item) => item.punchId !== punch.punchId)],
          nextCursor: page?.nextCursor ?? null,
        }));
        void queryClient.invalidateQueries({ queryKey: [getPunchesListMineQueryKey()[0]] });
      },
      onError: (error, variables) => {
        setOutcome(
          mayHaveArrived(error) || uncertain.current
            ? { kind: 'lost', body: variables.data }
            : {
                kind: 'rejected',
                supportCode: error.supportCode,
                refusal:
                  error.code !== 'PunchNotRecorded'
                    ? null
                    : error.reason === 'ChannelNotAllowed'
                      ? { kind: 'channel', detail: error.problem.detail ?? null }
                      : { kind: 'notActive' },
              },
        );

        // Read the state again: a lost punch that did arrive comes back with its key, and is then seen as recorded.
        void queryClient.invalidateQueries({ queryKey: [getPunchesListMineQueryKey()[0]] });

        // The rule of the day changed since the page read it: read it again, so the button gives way to where to punch.
        if (error.code === 'PunchNotRecorded' && error.reason === 'ChannelNotAllowed') {
          void queryClient.invalidateQueries({ queryKey: getMeGetPunchContextQueryKey() });
        }
      },
      onSettled: () => {
        setSending(null);
      },
    },
  });

  const latest = latestQuery.data?.items[0];
  const { state, actions: valid } = nextActions(latest);
  const lostBody = outcome?.kind === 'lost' ? outcome.body : null;

  // The lost punch did arrive when a later read brings it (the network came back and the lists were read again): it is shown as recorded, not lost.
  const arrived =
    lostBody !== null && latest?.clientPunchId === lostBody.envelope.clientPunchId ? latest : null;

  // Once a read brings it, the lost punch is recorded for good: a newer punch of another channel that later becomes the latest must not bring the lost
  // answer back. The state is adjusted while rendering (React: "storing information from previous renders"), not in an effect, and only once.
  if (arrived !== null && outcome?.kind === 'lost') {
    setOutcome({ kind: 'recorded', punch: arrived });
  }

  const shown: Outcome | null = arrived ? { kind: 'recorded', punch: arrived } : outcome;

  // While a lost punch is not settled, its button is the only one: sending that same body again is always safe (the server answers the original if it
  // arrived), and there is always a way out, whatever the lists say in the meantime.
  const lost = arrived ? null : lostBody;
  const lostType = lost !== null && isPunchAction(lost.envelope.type) ? lost.envelope.type : null;
  const actions: PunchAction[] = lostType !== null ? [lostType] : valid;
  const busy = create.isPending || locating || latestQuery.isFetching || today.isFetching;

  // The day of the context, when its rule does not offer the browser and no lost punch is waiting for its button.
  const elsewhere =
    lost === null && context.data?.status === 'Active' && !context.data.channels.includes('Web')
      ? context.data
      : null;

  // The punches the browser can make: a type whose rule asks for a QR or a photo has no button (09 §3.2), unless it is the lost punch, whose same body is
  // always safe to send again. When none is left, the panel says to use the app or the kiosk instead.
  const rule = lost === null && context.data?.status === 'Active' ? context.data.methods : null;
  const offered = rule ? actions.filter((action) => browserCanPass(rule, action)) : actions;
  const captureOnly = elsewhere === null && actions.length > 0 && offered.length === 0;

  // What the punches offered read of the location, said before the browser asks for it (09 UX-004 in the web: "solo los que exige su regla").
  const askedOf = (action: PunchAction) => (rule ? locationAskedBy(rule, action) : null);
  const asksLocation = offered.some((action) => askedOf(action) === 'Geofence')
    ? 'Geofence'
    : offered.some((action) => askedOf(action) === 'FreeLocation')
      ? 'FreeLocation'
      : null;

  const press = async (action: PunchAction) => {
    // The punch whose answer was lost goes again with the same key; any other waits until it is settled.
    if (lost !== null) {
      uncertain.current = true;
      setSending(action);
      create.mutate({ data: lost });
      return;
    }

    const now = environment.now();
    const previous = acceptedAt[action];
    // The document types an integer as a number or its digits (System.Text.Json may read either); the API answers a number.
    const windowMs =
      context.data?.duplicateWindowSeconds != null
        ? Number(context.data.duplicateWindowSeconds) * 1000
        : DUPLICATE_WINDOW_MS;
    if (previous && environment.monotonic() - previous.at < windowMs) {
      setOutcome({ kind: 'duplicate', action, punch: previous.punch });
      return;
    }

    setOutcome(null);
    setReceiptOpen(false);
    setLocationMissing(null);
    uncertain.current = false;
    setSending(action);

    // The location only when the rule of this punch reads it (RF-VER-001: "si la regla no exige ubicación, no se pide"), and only now. Without a
    // reading the punch is still sent: the server evaluates the method without one and the punch goes "en revisión", never lost (D18).
    const asked = askedOf(action);
    let location: LocationEvidence | null = null;
    if (asked !== null) {
      setLocating(true);
      const attempt = await environment
        .locate(targetAccuracyOf(context.data?.location))
        .catch((): LocationAttempt => ({ kind: 'unavailable' }));
      setLocating(false);
      if (attempt.kind === 'reading') {
        location = attempt.evidence;
      } else {
        setLocationMissing({ kind: attempt.kind, asked });
      }
    }

    create.mutate({
      data: webPunch(
        action,
        uuidv7(now.getTime(), environment.random),
        now,
        environment.zone(),
        location,
      ),
    });
  };

  // "09:00", or "09:00 (estimada)" for an estimated time (RN-007): the last punch may come from the app offline (RF-MAR-004, any channel).
  const time = (punch: PunchSummary) => {
    const local = formatTime(punch.occurredAt, punch.local.captureTimeZone);
    return isEstimatedTime(punch) ? t(($) => $.time.estimated, { time: local }) : local;
  };

  // The channels of the day other than the browser, as the end of a sentence of es-MX ("desde la app", "en el kiosco"): only those the rule allows.
  const otherChannels = (day: MyPunchContext | undefined) =>
    (day?.channels ?? []).filter(isOtherChannel).map((channel) => t(channelLabels[channel]));
  // "En tu centro se marca en el kiosco, no desde la web." (RF-VER-010 CA1); a rule always offers some channel (BLK-F1-005), the general text otherwise.
  const whereToPunch = (day: MyPunchContext) => {
    const others = otherChannels(day);
    return isWorkMode(day.workMode) && others.length > 0
      ? t(whereLabels[day.workMode], { how: either.format(others) })
      : t(($) => $.page.punch.channelNotAllowed);
  };
  const alternatives = otherChannels(context.data);
  const typeOf = (punch: PunchSummary) =>
    isPunchAction(punch.type) ? t(typeLabels[punch.type]) : punch.type;
  const items = (today.data?.items ?? []).filter((item) => isPunchAction(item.type));
  const lastStatus = latest === undefined ? undefined : statusLabels[latest.status];

  return (
    <section
      aria-labelledby="punch-title"
      className="mb-8 flex flex-col gap-4 rounded-card border border-border p-6"
    >
      <h2 className="text-title font-semibold" id="punch-title">
        {t(($) => $.page.punch.title)}
      </h2>
      {latestQuery.isError && latestQuery.data === undefined ? (
        <div className="flex flex-col gap-2" role="alert">
          <p className="text-body">{t(($) => $.page.punch.stateError)}</p>
          <Button
            className="self-start"
            onClick={() => {
              void latestQuery.refetch();
            }}
            variant="outline"
          >
            {t(($) => $.state.error.retry)}
          </Button>
        </div>
      ) : (
        <>
          <p className="text-body">
            {latest === undefined || state === 'offShift'
              ? t(($) => $.page.punch.offShift)
              : t(
                  state === 'working'
                    ? keyFromSelector(($) => $.page.punch.workingSince)
                    : keyFromSelector(($) => $.page.punch.onBreakSince),
                  {
                    time: time(latest),
                  },
                )}
          </p>
          {elsewhere !== null ? (
            <p className="text-body">{whereToPunch(elsewhere)}</p>
          ) : captureOnly ? (
            <p className="text-body">{t(($) => $.page.punch.captureRequired)}</p>
          ) : (
            <div className="flex flex-col gap-3">
              {!online && (
                <p className="text-body" role="alert">
                  {t(($) => $.page.punch.offline)}
                </p>
              )}
              {offered.map((action, index) => (
                <PunchButton
                  action={action}
                  disabled={latestQuery.isPending || context.isPending || busy || !online}
                  key={action}
                  methodHint={index === 0 ? t(($) => $.page.punch.methodHint) : undefined}
                  onPress={() => {
                    void press(action);
                  }}
                  pending={(create.isPending || locating) && sending === action}
                  variant={index === 0 ? 'primary' : 'secondary'}
                />
              ))}
              {asksLocation !== null && (
                <p className="text-note text-muted-foreground">
                  {t(locationIntroLabels[asksLocation])}
                </p>
              )}
            </div>
          )}
        </>
      )}
      <div aria-live="polite" className="flex flex-col gap-1 text-body" role="status">
        {locating && <p>{t(($) => $.page.punch.locating)}</p>}
        {shown?.kind === 'recorded' && shown.punch.status === 'UnderReview' ? (
          // Never a silent doubt (09 §1, D18): "Registrado — en revisión", why, and that it counts meanwhile (RF-MAR-001 CA2).
          <>
            <p>
              {t(($) => $.page.punch.recordedUnderReview, {
                type: typeOf(shown.punch),
                time: time(shown.punch),
              })}
            </p>
            {isReviewReason(shown.punch.statusReasonCategory) && (
              <p>{t(reviewReasonLabels[shown.punch.statusReasonCategory])}</p>
            )}
            <p className="text-muted-foreground">{t(($) => $.page.punch.underReviewCounts)}</p>
          </>
        ) : (
          shown?.kind === 'recorded' &&
          t(($) => $.page.punch.recorded, { type: typeOf(shown.punch), time: time(shown.punch) })
        )}
        {shown?.kind === 'duplicate' &&
          t(alreadyRecordedLabels[shown.action], { time: time(shown.punch) })}
      </div>
      {locationMissing !== null && (shown?.kind === 'recorded' || shown?.kind === 'lost') && (
        // RF-VER-001 CA3: why the location is needed, and how to give it next time; the punch went without it, never lost (D18). Not after a refusal of
        // the server, whose own text says why nothing was recorded.
        <div className="flex flex-col gap-1 text-body" role="alert">
          <p>{t(locationMissingLabels[locationMissing.kind])}</p>
          {alternatives.length > 0 && (
            // The alternative of CA3 is another channel the rule of the day allows, never one it would refuse (RN-141 `ChannelNotAllowed`).
            <p>{t(($) => $.page.punch.locationElsewhere, { how: either.format(alternatives) })}</p>
          )}
          <p className="text-muted-foreground">{t(locationWhyLabels[locationMissing.asked])}</p>
        </div>
      )}
      {shown?.kind === 'recorded' && <PunchReceipt punch={shown.punch} />}
      {shown === null && latest !== undefined && isPunchAction(latest.type) && (
        // UX-010 7: "Último registro: Entrada 08:57 · Válido · Folio J-7K3P-9Q2D" → its receipt (UX-012 as a receipt).
        <div className="flex flex-col gap-2">
          <p className="text-body">
            {lastStatus === undefined
              ? t(($) => $.page.punch.lastWithoutStatus, {
                  type: typeOf(latest),
                  time: time(latest),
                  folio: latest.folio,
                })
              : t(($) => $.page.punch.last, {
                  type: typeOf(latest),
                  time: time(latest),
                  status: t(lastStatus),
                  folio: latest.folio,
                })}
          </p>
          <Button
            aria-controls={receiptOpen ? receiptId : undefined}
            aria-expanded={receiptOpen}
            className="self-start"
            onClick={() => {
              setReceiptOpen((open) => !open);
            }}
            variant="outline"
          >
            {t(($) => $.page.punch.showReceipt)}
          </Button>
          {receiptOpen && <PunchReceipt id={receiptId} punch={latest} />}
        </div>
      )}
      {shown?.kind === 'lost' && (
        <p className="text-body" role="alert">
          {t(($) => $.page.punch.lost)}
        </p>
      )}
      {shown?.kind === 'rejected' && (
        <div className="flex flex-col gap-1" role="alert">
          <p className="text-body">
            {shown.refusal?.kind === 'channel'
              ? (shown.refusal.detail ?? t(($) => $.page.punch.channelNotAllowed))
              : t(
                  shown.refusal?.kind === 'notActive'
                    ? keyFromSelector(($) => $.page.punch.notActive)
                    : keyFromSelector(($) => $.page.punch.rejected),
                )}
          </p>
          {shown.supportCode && (
            <p className="text-note tabular-nums text-muted-foreground">
              {t(($) => $.state.error.supportCode, { code: shown.supportCode })}
            </p>
          )}
        </div>
      )}
      <h3 className="text-body font-semibold">{t(($) => $.page.punch.todayTitle)}</h3>
      {today.isError ? (
        <p className="text-body text-muted-foreground">{t(($) => $.page.punch.todayError)}</p>
      ) : items.length === 0 ? (
        <p className="text-body text-muted-foreground">{t(($) => $.page.punch.todayEmpty)}</p>
      ) : (
        <ol aria-label={t(($) => $.page.punch.todayTitle)} className="flex flex-col gap-2">
          {items.map((item) => {
            const Icon = punchIcons[item.type as PunchAction];
            return (
              <li className="flex items-center gap-3 text-body" key={item.punchId}>
                <Icon aria-hidden="true" className="size-5 text-muted-foreground" />
                <span>{typeOf(item)}</span>
                <TimeWithZone
                  captureZone={item.local.captureTimeZone}
                  estimated={isEstimatedTime(item)}
                  instantUtc={item.occurredAt}
                />
              </li>
            );
          })}
        </ol>
      )}
    </section>
  );
}
