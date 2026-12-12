import { Button, FormField, controlClasses } from '@jornada/ui-web';
import { Bookmark, Trash2 } from 'lucide-react';
import { useId, useRef, useState, type SyntheticEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useSession } from '../../app/session';
import { SAVED_FILTERS_LIMIT, SAVED_FILTER_NAME_MAX, useSavedFilters } from './savedFilters';

/**
 * "Filtros guardados" (09 UX-111, 10 BLK-F1-032 S14; RF-REP-011 CA2: "Planta — turno noche" se puede reutilizar): the report and the filters of the
 * page saved under a name in this browser, for this user and tenant, to apply again or delete. The saved address carries ids and codes only; the name
 * stays in this browser. Each result is said in a status (WCAG 4.1.3); a deleted filter moves the focus to the heading of the section (09 §8.2).
 */
export function SavedFiltersPanel({
  search,
  onApply,
}: {
  /** The address of the report and its filters as they would be saved (without the date). */
  search: string;
  onApply: (search: string) => void;
}) {
  const { t } = useTranslation();
  const session = useSession();
  const saved = useSavedFilters(session.tenantId, session.userId);
  const headingId = useId();
  const heading = useRef<HTMLHeadingElement>(null);
  const [name, setName] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState('');
  const save = (event: SyntheticEvent) => {
    event.preventDefault();
    const trimmed = name.trim();
    if (trimmed === '') {
      setError(t(($) => $.page.reports.saved.nameRequired));
      setMessage('');
      return;
    }

    setError(null);
    switch (saved.save({ name: trimmed, search })) {
      case 'saved':
        setName('');
        setMessage(t(($) => $.page.reports.saved.saved, { name: trimmed }));
        break;
      case 'replaced':
        setName('');
        setMessage(t(($) => $.page.reports.saved.replaced, { name: trimmed }));
        break;
      case 'full':
        setMessage(t(($) => $.page.reports.saved.full, { count: SAVED_FILTERS_LIMIT }));
        break;
      case 'failed':
        setMessage(t(($) => $.page.reports.saved.failed));
        break;
    }
  };

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h2 className="text-body font-semibold" id={headingId} ref={heading} tabIndex={-1}>
        {t(($) => $.page.reports.saved.title)}
      </h2>
      {saved.available ? (
        <>
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.reports.saved.help)}
          </p>
          <form className="flex flex-wrap items-start gap-3" noValidate onSubmit={save}>
            <FormField
              id="reportes-filtro-nombre"
              label={t(($) => $.page.reports.saved.name)}
              {...(error === null ? {} : { error })}
            >
              {(control) => (
                <input
                  {...control}
                  autoComplete="off"
                  className={controlClasses}
                  maxLength={SAVED_FILTER_NAME_MAX}
                  onChange={(event) => {
                    setName(event.target.value);
                  }}
                  type="text"
                  value={name}
                />
              )}
            </FormField>
            {/* Aligned with the field, below its label. */}
            <Button className="mt-6" type="submit" variant="outline">
              <Bookmark aria-hidden="true" />
              {t(($) => $.page.reports.saved.save)}
            </Button>
          </form>
          {saved.filters.length === 0 ? (
            <p className="text-note text-muted-foreground">{t(($) => $.page.reports.saved.none)}</p>
          ) : (
            <ul aria-labelledby={headingId} className="flex flex-col gap-2">
              {saved.filters.map((filter) => (
                <li
                  className="flex flex-wrap items-center gap-2 rounded-card border border-border px-3 py-2"
                  key={filter.name}
                >
                  <span className="mr-auto font-medium">{filter.name}</span>
                  <Button
                    aria-label={t(($) => $.page.reports.saved.applyName, { name: filter.name })}
                    onClick={() => {
                      onApply(filter.search);
                      setMessage(t(($) => $.page.reports.saved.applied, { name: filter.name }));
                    }}
                    type="button"
                    variant="outline"
                  >
                    {t(($) => $.page.reports.saved.apply)}
                  </Button>
                  <Button
                    aria-label={t(($) => $.page.reports.saved.removeName, { name: filter.name })}
                    onClick={() => {
                      if (saved.remove(filter.name)) {
                        setMessage(t(($) => $.page.reports.saved.removed, { name: filter.name }));
                        // The button leaves with the filter: the focus goes to the heading of the list (09 §8.2).
                        requestAnimationFrame(() => {
                          heading.current?.focus();
                        });
                      } else {
                        setMessage(t(($) => $.page.reports.saved.failed));
                      }
                    }}
                    type="button"
                    variant="ghost"
                  >
                    <Trash2 aria-hidden="true" />
                    {t(($) => $.page.reports.saved.remove)}
                  </Button>
                </li>
              ))}
            </ul>
          )}
        </>
      ) : (
        <p className="max-w-prose text-note">{t(($) => $.page.reports.saved.unavailable)}</p>
      )}
      <p className="text-note" role="status">
        {message}
      </p>
    </section>
  );
}
