import { useMeGetPunchContext } from '@jornada/api-client';
import { useTranslation } from 'react-i18next';
import { PunchPanel, type PunchEnvironment } from '../PunchPanel';
import { AgreementBesidePanel } from './AgreementOffer';
import { PrivacyNoticeGate } from './PrivacyNoticeGate';

/**
 * The portal of the worker in the web, `/mi` (09 §3.4 `[WT]`: UX-010; RF-MAR-016; BLK-F1-007 part 7e-1): the context of the day in one banner, then
 * the state, the next valid punch, its receipt (UX-012) and the punches of today (`PunchPanel`). The web has no queue offline (RF-MAR-016 SUPUESTO):
 * without a network the button gives way to "use the app" instead of saving the punch.
 *
 * The panel is the only capture of the web, so it waits behind the privacy notice (UX-002, PRV-005; BLK-F1-020 part 20j-1, `PrivacyNoticeGate`): while
 * the person has a simplified notice of their employer to see, the notice takes its place. The agreement is another matter (UX-003, D15; part 20j-2,
 * `AgreementBesidePanel`): once the panel shows, a version pending goes next to it, never instead of it.
 *
 * SUPUESTO: the banner says only what `/me/punch-context` already knows (a remote day). The greeting by name, the schedule of the day, the travels and
 * the pending actions of UX-010 need `GET /me` and the blocks of those features; the quick accesses (late, absence, permission, vacations) arrive with
 * F2 and are hidden until then, as UX-010 says of those that do not apply.
 *
 * `environment` is the clock and the zone of the panel; the tests fix them.
 */
export function MyDayPage({ environment }: { environment?: PunchEnvironment }) {
  const { t } = useTranslation();
  const context = useMeGetPunchContext();
  const remote = context.data?.status === 'Active' && context.data.workMode === 'Remote';
  return (
    <>
      <h1 className="mb-6 text-title font-semibold">{t(($) => $.nav.myDay)}</h1>
      {remote && (
        <p className="mb-4 rounded-card border border-border bg-muted p-4 text-body">
          {t(($) => $.page.punch.remoteToday)}
        </p>
      )}
      <PrivacyNoticeGate>
        <AgreementBesidePanel>
          <PunchPanel environment={environment} />
        </AgreementBesidePanel>
      </PrivacyNoticeGate>
    </>
  );
}
