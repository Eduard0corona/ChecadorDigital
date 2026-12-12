import { useEmployeesList, type EmployeeSummary } from '@jornada/api-client';
import { Button, ErrorState, FormField, controlClasses } from '@jornada/ui-web';
import { CircleAlert, Plus, X } from 'lucide-react';
import { useDeferredValue, useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { EMPLOYEES_MAX, type ChosenWorker } from './authorityExport';

/** The most workers a search shows: the person narrows it by writing more. */
const SEARCH_LIMIT = 20;

/**
 * The workers of the scope of an export (UX-075: "trabajadores (opcional)"), found by the start of their name or their whole number (07: GET /employees
 * with `search`, the summaries only, never `GET /employees/{id}`), whatever their status: the export includes the ones who left (RF-AUT-001 CA1), so
 * they are found too. Each one found is added to the list of the chosen ones, from which it is removed again.
 */
export function WorkerPicker({
  id,
  chosen,
  onChange,
  error,
}: {
  /** The id of the group, which the summary of errors links to. */
  id: string;
  chosen: readonly ChosenWorker[];
  onChange: (next: ChosenWorker[]) => void;
  error?: string;
}) {
  const { t } = useTranslation();
  const base = useId();
  const searchId = `${base}-search`;
  const resultsId = `${base}-results`;
  const chosenId = `${base}-chosen`;
  const errorId = `${id}-error`;
  const [search, setSearch] = useState('');
  const query = useDeferredValue(search.trim());
  const workers = useEmployeesList(
    { search: query, limit: SEARCH_LIMIT },
    { query: { enabled: query !== '' } },
  );
  const full = chosen.length >= EMPLOYEES_MAX;
  const choiceOf = (worker: EmployeeSummary): ChosenWorker => ({
    id: worker.id,
    label:
      worker.employeeNumber === null
        ? worker.displayName
        : t(($) => $.page.authority.workers.employee, {
            name: worker.displayName,
            number: worker.employeeNumber,
          }),
    terminated: worker.status === 'Terminated',
  });
  const found = (workers.data?.items ?? [])
    .filter((worker) => !chosen.some((item) => item.id === worker.id))
    .map(choiceOf);

  return (
    <fieldset
      aria-describedby={error ? errorId : undefined}
      className="flex flex-col gap-3"
      id={id}
      tabIndex={-1}
    >
      <legend className="mb-1 text-label font-medium">
        {t(($) => $.page.authority.workers.legend)}
      </legend>
      <p className="text-note text-muted-foreground">{t(($) => $.page.authority.workers.help)}</p>
      <FormField
        description={t(($) => $.page.authority.workers.searchHelp)}
        id={searchId}
        label={t(($) => $.page.authority.workers.search)}
      >
        {(control) => (
          <input
            autoComplete="off"
            className={controlClasses}
            onChange={(event) => {
              setSearch(event.target.value);
            }}
            type="search"
            value={search}
            {...control}
          />
        )}
      </FormField>
      {query !== '' && (
        <div aria-busy={workers.isFetching} className="flex flex-col gap-2">
          <p className="text-label font-medium" id={resultsId}>
            {t(($) => $.page.authority.workers.results)}
          </p>
          {found.length > 0 && (
            <ul aria-labelledby={resultsId} className="flex flex-col gap-1">
              {found.map((worker) => (
                <li className="flex flex-wrap items-center gap-2" key={worker.id}>
                  <span>{worker.label}</span>
                  {worker.terminated && <TerminatedTag />}
                  <Button
                    aria-label={t(($) => $.page.authority.workers.addLabel, {
                      name: worker.label,
                    })}
                    disabled={full}
                    onClick={() => {
                      onChange([...chosen, worker]);
                    }}
                    variant="outline"
                  >
                    <Plus aria-hidden="true" />
                    {t(($) => $.page.authority.workers.add)}
                  </Button>
                </li>
              ))}
            </ul>
          )}
          {workers.isSuccess && found.length === 0 && (
            <p className="text-muted-foreground">{t(($) => $.page.authority.workers.noResults)}</p>
          )}
          {workers.isError && (
            <ErrorState
              onRetry={() => void workers.refetch()}
              supportCode={workers.error.supportCode}
            />
          )}
        </div>
      )}
      {chosen.length > 0 && (
        <div className="flex flex-col gap-2">
          <p className="text-label font-medium" id={chosenId}>
            {t(($) => $.page.authority.workers.chosen, { count: chosen.length })}
          </p>
          <ul aria-labelledby={chosenId} className="flex flex-col gap-1">
            {chosen.map((worker) => (
              <li className="flex flex-wrap items-center gap-2" key={worker.id}>
                <span>{worker.label}</span>
                {worker.terminated && <TerminatedTag />}
                <Button
                  aria-label={t(($) => $.page.authority.workers.removeLabel, {
                    name: worker.label,
                  })}
                  onClick={() => {
                    onChange(chosen.filter((item) => item.id !== worker.id));
                  }}
                  variant="ghost"
                >
                  <X aria-hidden="true" />
                  {t(($) => $.page.authority.workers.remove)}
                </Button>
              </li>
            ))}
          </ul>
        </div>
      )}
      {full && (
        <p className="text-note text-muted-foreground">
          {t(($) => $.page.authority.workers.tooMany, { max: EMPLOYEES_MAX })}
        </p>
      )}
      {error && (
        <p className="flex items-center gap-1 text-label text-status-danger" id={errorId}>
          <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
          {error}
        </p>
      )}
    </fieldset>
  );
}

/** "Baja": the worker left, and still enters the export for the days of the period (RF-AUT-001 CA1). Text, never only a color. */
function TerminatedTag() {
  const { t } = useTranslation();
  return (
    <span className="rounded-field border border-border px-2 text-note text-muted-foreground">
      {t(($) => $.page.authority.workers.terminated)}
    </span>
  );
}
