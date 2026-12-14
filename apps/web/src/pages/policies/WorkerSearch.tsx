import { useEmployeesList } from '@jornada/api-client';
import { ErrorState, FormField, controlClasses } from '@jornada/ui-web';
import { CircleAlert } from 'lucide-react';
import { useDeferredValue, useState } from 'react';
import type { UseFormRegisterReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';

/** The most workers a search shows: the person narrows it by writing more. */
const SEARCH_LIMIT = 20;

/** A worker found by the search: their id and how the page names them (name and number, never the CURP, RFC or NSS). */
export interface WorkerChoice {
  id: string;
  label: string;
}

/**
 * A worker found by the start of their name or their whole number among the active ones (07: GET /employees with `search` and `status=Active`): only
 * the summaries of the list, never `GET /employees/{id}`. The worker chosen stays in the results while the person searches another name, so the choice
 * is never hidden. Inside a form, `radio` registers the choice as a field; otherwise `selected` says which one is chosen. `labels` names the search and
 * its results when a page has two searches. `initial` is a worker already chosen before the search (one that another page passed on), shown as chosen.
 */
export function WorkerSearch({
  ids,
  selected,
  onSelect,
  error,
  radio,
  labels,
  initial,
}: {
  ids: { search: string; results: string };
  selected: string;
  onSelect: (choice: WorkerChoice) => void;
  error?: string;
  radio?: UseFormRegisterReturn;
  labels?: { search: string; results: string };
  initial?: WorkerChoice;
}) {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  const [chosen, setChosen] = useState<WorkerChoice | null>(initial ?? null);
  const query = useDeferredValue(search.trim());
  const workers = useEmployeesList(
    { search: query, status: 'Active', limit: SEARCH_LIMIT },
    { query: { enabled: query !== '' } },
  );
  const found: WorkerChoice[] =
    workers.data?.items.map((worker) => ({
      id: worker.id,
      label:
        worker.employeeNumber === null
          ? worker.displayName
          : t(($) => $.page.policies.workerSearch.employee, {
              name: worker.displayName,
              number: worker.employeeNumber,
            }),
    })) ?? [];
  const choices =
    chosen !== null && chosen.id === selected && !found.some((worker) => worker.id === chosen.id)
      ? [chosen, ...found]
      : found;
  const choose = (choice: WorkerChoice) => {
    setChosen(choice);
    onSelect(choice);
  };

  return (
    <div className="flex flex-col gap-4">
      <FormField
        description={t(($) => $.page.policies.workerSearch.searchHelp)}
        id={ids.search}
        label={labels?.search ?? t(($) => $.page.policies.workerSearch.search)}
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
      <fieldset
        aria-busy={workers.isFetching}
        aria-describedby={error ? `${ids.results}-error` : undefined}
        className="flex flex-col gap-2"
        id={ids.results}
        tabIndex={-1}
      >
        <legend className="mb-2 text-label font-medium">
          {labels?.results ?? t(($) => $.page.policies.workerSearch.results)}
        </legend>
        {choices.map((choice) => (
          <label className="flex min-h-touch items-center gap-2" key={choice.id}>
            {radio === undefined ? (
              <input
                checked={choice.id === selected}
                className="size-5"
                name={ids.results}
                onChange={() => {
                  choose(choice);
                }}
                type="radio"
                value={choice.id}
              />
            ) : (
              <input
                className="size-5"
                type="radio"
                value={choice.id}
                {...radio}
                onChange={(event) => {
                  choose(choice);
                  void radio.onChange(event);
                }}
              />
            )}
            {choice.label}
          </label>
        ))}
        {workers.isSuccess && choices.length === 0 && (
          <p className="text-muted-foreground">
            {t(($) => $.page.policies.workerSearch.noResults)}
          </p>
        )}
        {error && (
          <p
            className="flex items-center gap-1 text-label text-status-danger"
            id={`${ids.results}-error`}
          >
            <CircleAlert aria-hidden="true" className="size-4" />
            {error}
          </p>
        )}
      </fieldset>
      {workers.isError && (
        <ErrorState
          onRetry={() => void workers.refetch()}
          supportCode={workers.error.supportCode}
        />
      )}
    </div>
  );
}
