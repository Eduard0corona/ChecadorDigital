import {
  getPunchesListMineQueryKey,
  usePunchesCreate,
  usePunchesListMine,
  type ApiProblem,
  type PunchSubmission,
  type PunchSummary,
} from '@jornada/api-client';
import { formatTime } from '@jornada/i18n';
import { Button, PunchButton, TimeWithZone, punchIcons, type PunchAction } from '@jornada/ui-web';
import { useQueryClient } from '@tanstack/react-query';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { nextActions, startOfLocalDay, uuidv7, webPunch } from '../app/punch';

const typeLabels = {
  ClockIn: 'punch.type.clockIn',
  ClockOut: 'punch.type.clockOut',
  BreakStart: 'punch.type.breakStart',
  BreakEnd: 'punch.type.breakEnd',
} as const;

const isPunchAction = (type: string): type is PunchAction => type in typeLabels;

/** What the panel needs from the browser: the clock, the random bytes of the key and the IANA zone (a test gives fixed ones). */
export interface PunchEnvironment {
  now: () => Date;
  random: (bytes: Uint8Array<ArrayBuffer>) => Uint8Array<ArrayBuffer>;
  zone: () => string;
}

export const browserEnvironment: PunchEnvironment = {
  now: () => new Date(),
  random: (bytes) => crypto.getRandomValues(bytes),
  zone: () => Intl.DateTimeFormat().resolvedOptions().timeZone,
};

/**
 * UX-010 in the web of the worker, as far as the walking skeleton goes (BLK-F0-012; BLK-F1-007 brings the portal): the state of the day, the next
 * valid punch with `PunchButton` and the punches of today. The official time is the one of the server (RN-007); the panel shows it in the zone of capture.
 * A tap mints one key (`clientPunchId`) and every retry of that tap sends the same envelope, so a lost answer never records the punch twice (RN-023).
 */
export function PunchPanel({
  environment = browserEnvironment,
}: {
  environment?: PunchEnvironment;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const params = useMemo(
    () => ({ fromInstant: startOfLocalDay(environment.now()), limit: 50 }),
    [environment],
  );
  const today = usePunchesListMine(params);
  const [pendingBody, setPendingBody] = useState<PunchSubmission | null>(null);
  const [recorded, setRecorded] = useState<PunchSummary | null>(null);
  const create = usePunchesCreate({
    mutation: {
      // Only a lost answer is retried, and with the same body (the same key): the server answers the original punch (RN-023 a).
      retry: (failures: number, error: ApiProblem) => failures < 2 && error.isNetworkError,
      onSuccess: (result) => {
        setPendingBody(null);
        setRecorded(result.punch);
        void queryClient.invalidateQueries({ queryKey: getPunchesListMineQueryKey(params) });
      },
    },
  });

  const items = today.data?.items ?? [];
  const latest = items[0];
  const { state, actions } = nextActions(latest);
  const send = (body: PunchSubmission) => {
    setPendingBody(body);
    setRecorded(null);
    create.mutate({ data: body });
  };
  const press = (action: PunchAction) => {
    const now = environment.now();
    send(webPunch(action, uuidv7(now.getTime(), environment.random), now, environment.zone()));
  };

  return (
    <section
      aria-labelledby="punch-title"
      className="mb-8 flex flex-col gap-4 rounded-card border border-border p-6"
    >
      <h2 className="text-title font-semibold" id="punch-title">
        {t('page.punch.title')}
      </h2>
      <p className="text-body">
        {state === 'offShift' || latest === undefined
          ? t('page.punch.offShift')
          : t(state === 'working' ? 'page.punch.workingSince' : 'page.punch.onBreakSince', {
              time: formatTime(latest.occurredAt, latest.local.captureTimeZone),
            })}
      </p>
      <div className="flex flex-col gap-3">
        {actions.map((action, index) => (
          <PunchButton
            action={action}
            disabled={
              today.isPending || (create.isPending && pendingBody?.envelope.type !== action)
            }
            key={action}
            methodHint={index === 0 ? t('page.punch.methodHint') : undefined}
            onPress={() => {
              press(action);
            }}
            pending={create.isPending && pendingBody?.envelope.type === action}
            variant={index === 0 ? 'primary' : 'secondary'}
          />
        ))}
      </div>
      <p aria-live="polite" className="text-body" role="status">
        {recorded &&
          isPunchAction(recorded.type) &&
          t('page.punch.recorded', {
            type: t(typeLabels[recorded.type]),
            time: formatTime(recorded.occurredAt, recorded.local.captureTimeZone),
          })}
      </p>
      {create.isError && pendingBody && (
        <div className="flex flex-col gap-2" role="alert">
          <p className="text-body">{t('page.punch.failed')}</p>
          <Button
            className="self-start"
            onClick={() => {
              send(pendingBody);
            }}
            variant="outline"
          >
            {t('page.punch.retry')}
          </Button>
        </div>
      )}
      <h3 className="text-body font-semibold">{t('page.punch.todayTitle')}</h3>
      {today.isError ? (
        <p className="text-body text-muted-foreground">{t('page.punch.todayError')}</p>
      ) : items.length === 0 ? (
        <p className="text-body text-muted-foreground">{t('page.punch.todayEmpty')}</p>
      ) : (
        <ol aria-label={t('page.punch.todayTitle')} className="flex flex-col gap-2">
          {items
            .filter((item) => isPunchAction(item.type))
            .map((item) => {
              const type = item.type as PunchAction;
              const Icon = punchIcons[type];
              return (
                <li className="flex items-center gap-3 text-body" key={item.punchId}>
                  <Icon aria-hidden="true" className="size-5 text-muted-foreground" />
                  <span>{t(typeLabels[type])}</span>
                  <TimeWithZone
                    captureZone={item.local.captureTimeZone}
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
