import { serverNow } from '@jornada/api-client';
import { Button, FormErrorSummary, FormField, controlClasses } from '@jornada/ui-web';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { WorkerSearch } from '../policies/WorkerSearch';
import { todayOf, validDate } from '../reports/reports';
import { CORRECTIONS_PATH, proposalPath } from './corrections';

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  search: 'nueva-correccion-buscar',
  results: 'nueva-correccion-persona',
  date: 'nueva-correccion-jornada',
};

/**
 * "Nueva corrección" of UX-072 (09: "selector de trabajador y jornada → hoja de UX-055"; BLK-F1-022 part 22d): a worker found among the active ones (07
 * `GET /employees`, Organization.Manage) and a date up to today in the zone of reference, then the sheet "Proponer corrección" of that day, which reads it
 * in the scope of the person. SUPUESTO: only for whoever searches the workers (HR and the administration); a manager proposes from the day of a person of
 * their team (UX-055), since 07 gives them no search of workers.
 */
export function NewCorrectionPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const navigate = useNavigate();
  const today = todayOf(serverNow());
  const [worker, setWorker] = useState('');
  const [date, setDate] = useState('');
  const [tried, setTried] = useState(false);
  const workerError =
    tried && worker === '' ? t(($) => $.page.corrections.newCorrection.workerError) : undefined;
  const valid = validDate(date);
  const dateError =
    tried && (valid === null || valid > today)
      ? t(($) => $.page.corrections.newCorrection.dateError)
      : undefined;
  const summary = [
    ...(workerError === undefined ? [] : [{ id: ids.results, message: workerError }]),
    ...(dateError === undefined ? [] : [{ id: ids.date, message: dateError }]),
  ];
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.corrections.newCorrection.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.corrections.newCorrection.intro)}
      </p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          setTried(true);
          if (worker !== '' && valid !== null && valid <= today) {
            void navigate(proposalPath(worker, valid));
          }
        }}
      >
        <WorkerSearch
          error={workerError}
          ids={ids}
          onSelect={(choice) => {
            setWorker(choice.id);
          }}
          selected={worker}
        />
        <FormField
          description={t(($) => $.page.corrections.newCorrection.dateHelp)}
          error={dateError}
          id={ids.date}
          label={t(($) => $.page.corrections.newCorrection.date)}
          required
        >
          {(control) => (
            <input
              className={controlClasses}
              max={today}
              onChange={(event) => {
                setDate(event.target.value);
              }}
              type="date"
              value={date}
              {...control}
            />
          )}
        </FormField>
        <div className="flex flex-wrap gap-2">
          <Button type="submit">{t(($) => $.page.corrections.newCorrection.submit)}</Button>
          <Button asChild variant="outline">
            <Link to={CORRECTIONS_PATH}>{t(($) => $.page.corrections.newCorrection.cancel)}</Link>
          </Button>
        </div>
      </form>
    </section>
  );
}
