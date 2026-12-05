import { keyFromSelector } from 'i18next';
import type { MethodResult, PunchSummary } from '@jornada/api-client';
import { formatDate } from '@jornada/i18n';
import { StatusBadge, TimeWithZone, type StatusBadgeProps } from '@jornada/ui-web';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { isEstimatedTime } from '../app/punch';

// The title of UX-012 by the type of the punch ("Entrada registrada"); under review it reads "Entrada registrada — en revisión".
const titles = {
  ClockIn: keyFromSelector(($) => $.receipt.title.clockIn),
  ClockOut: keyFromSelector(($) => $.receipt.title.clockOut),
  BreakStart: keyFromSelector(($) => $.receipt.title.breakStart),
  BreakEnd: keyFromSelector(($) => $.receipt.title.breakEnd),
} as const;

// The methods of 07 `MethodResult` the web names (with the words of the rules, UX-096) and their results; a method the web does not name yet (the
// enumeration is extensible) is not shown. A geofence answers Inside or Outside, which read as confirmed or not.
const methodLabels = {
  Geofence: keyFromSelector(($) => $.page.policies.methods.Geofence),
  FreeLocation: keyFromSelector(($) => $.page.policies.methods.FreeLocation),
  RotatingQr: keyFromSelector(($) => $.page.policies.methods.RotatingQr),
  WebIp: keyFromSelector(($) => $.page.policies.methods.WebIp),
  SelfieEvidence: keyFromSelector(($) => $.page.policies.methods.SelfieEvidence),
} as const;

const resultLabels = {
  Pass: keyFromSelector(($) => $.receipt.result.pass),
  Inside: keyFromSelector(($) => $.receipt.result.pass),
  Fail: keyFromSelector(($) => $.receipt.result.fail),
  Outside: keyFromSelector(($) => $.receipt.result.fail),
  Indeterminate: keyFromSelector(($) => $.receipt.result.indeterminate),
  Pending: keyFromSelector(($) => $.receipt.result.indeterminate),
} as const;

const statusNames: Partial<Record<string, StatusBadgeProps['status']>> = {
  Valid: 'valid',
  UnderReview: 'review',
  Invalidated: 'invalid',
};

const isType = (type: string): type is keyof typeof titles => type in titles;

const isKnown = (
  result: MethodResult,
): result is MethodResult & {
  method: keyof typeof methodLabels;
  result: keyof typeof resultLabels;
} => result.method in methodLabels && result.result in resultLabels;

/**
 * UX-012 in the web of the worker (09 §3.4 `[WT]`; BLK-F1-007 part 7e-1): what was recorded and in what state, as a receipt the person can read again.
 * The title by the type and the state, the official time in the zone of capture (`TimeWithZone`) with its date, labelled "estimada" when it is one
 * (RN-007: the receipt of the last punch may be of a punch of the app offline), and the `ReceiptCard` of 09
 * §2.4: the place, the methods with their result, the state, the folio and the fingerprint of 8 characters. Never a coordinate or an address: the
 * place is the network or the municipality the API already gives.
 */
export function PunchReceipt({ punch, id }: { punch: PunchSummary; id?: string }) {
  const { t } = useTranslation();
  const ownId = useId();
  const headingId = `${id ?? ownId}-title`;
  const status = statusNames[punch.status];
  const methods = punch.verification.methods.filter(isKnown);
  const place = usePlace(punch);
  const zone = punch.local.captureTimeZone;
  const title = isType(punch.type) ? t(titles[punch.type]) : null;

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
      id={id}
    >
      <h3 className="text-body font-semibold" id={headingId}>
        {title !== null && punch.status === 'UnderReview'
          ? t(($) => $.receipt.reviewTitle, { title })
          : (title ?? formatDate(punch.occurredAt, zone))}
      </h3>
      <p className="text-title font-semibold tabular-nums">
        <TimeWithZone
          captureZone={zone}
          estimated={isEstimatedTime(punch)}
          instantUtc={punch.occurredAt}
        />
      </p>
      <dl className="grid grid-cols-[max-content_1fr] gap-x-4 gap-y-2 text-body">
        <dt className="text-muted-foreground">{t(($) => $.receipt.date)}</dt>
        <dd>{formatDate(punch.occurredAt, zone)}</dd>
        {place !== null && (
          <>
            <dt className="text-muted-foreground">{t(($) => $.receipt.place)}</dt>
            <dd>{place}</dd>
          </>
        )}
        <dt className="text-muted-foreground">{t(($) => $.receipt.methods)}</dt>
        <dd>
          {methods.length === 0 ? (
            t(($) => $.receipt.noMethods)
          ) : (
            <ul>
              {methods.map((method) => (
                <li key={method.method}>
                  {t(($) => $.receipt.method, {
                    method: t(methodLabels[method.method]),
                    result: t(resultLabels[method.result]),
                  })}
                </li>
              ))}
            </ul>
          )}
        </dd>
        {status !== undefined && (
          <>
            <dt className="text-muted-foreground">{t(($) => $.receipt.status)}</dt>
            <dd>
              <StatusBadge size="sm" status={status} />
            </dd>
          </>
        )}
        <dt className="text-muted-foreground">{t(($) => $.receipt.folio)}</dt>
        <dd className="font-mono">{punch.folio}</dd>
        <dt className="text-muted-foreground">{t(($) => $.receipt.fingerprint)}</dt>
        <dd className="font-mono">{punch.fingerprint}</dd>
      </dl>
    </section>
  );
}

/**
 * Where the punch was, in the words of UX-012 ("Desde la web, red de la oficina", "Culiacán, Sin."), from what the API says of it: the result of the
 * method `WebIp`, or the municipality. Nothing when it says neither. SUPUESTO: `PunchSummary` has no channel, so a punch without `WebIp` names no
 * network; the place by the zone of a work site ("Dentro de la zona de Tienda Centro") arrives with the geofences (BLK-F1-010).
 */
function usePlace(punch: PunchSummary): string | null {
  const { t } = useTranslation();
  const network = punch.verification.methods.find((item) => item.method === 'WebIp')?.result;
  if (network === undefined) {
    return punch.municipality;
  }

  return t(
    network === 'Pass'
      ? keyFromSelector(($) => $.receipt.officeNetwork)
      : network === 'Fail'
        ? keyFromSelector(($) => $.receipt.outsideNetwork)
        : keyFromSelector(($) => $.receipt.unknownNetwork),
  );
}
