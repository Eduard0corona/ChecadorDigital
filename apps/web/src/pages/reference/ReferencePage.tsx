import {
  Button,
  ConfirmWithReasonDialog,
  DataTable,
  EmptyState,
  ErrorState,
  FormErrorSummary,
  FormField,
  KpiTile,
  PeriodPicker,
  ScopeFilterBar,
  StatusBadge,
  TimeWithZone,
  addDays,
  controlClasses,
  localDateOf,
  startOfWeek,
  zodResolver,
} from '@jornada/ui-web';
import type { ColumnDef } from '@tanstack/react-table';
import { CalendarSearch } from 'lucide-react';
import { useId, useMemo, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { z } from 'zod';
import {
  sampleEmployers,
  sampleRecords,
  sampleReferenceZone,
  sampleSites,
  sampleWeekStartDay,
  type SampleRecord,
} from './sample';

type ListState = 'data' | 'loading' | 'empty' | 'error';

/**
 * The reference page of the web (10 BLK-F0-010; apps/web/REFERENCE.md): a list, its detail, a form and the standard states of 09 §2.5, with example
 * data. Every screen copies these patterns instead of inventing them. Built only in development and in CI (VITE_REFERENCE_PAGE), never in production.
 */
export function ReferencePage() {
  const { t } = useTranslation();
  return (
    <>
      <h1 className="text-title font-semibold">{t(($) => $.reference.title)}</h1>
      <p className="mt-2 mb-8 max-w-prose text-muted-foreground">{t(($) => $.reference.intro)}</p>
      <IndicatorsSection />
      <div className="grid gap-8 xl:grid-cols-[2fr_1fr]">
        <RecordsSection />
        <NoticeForm />
      </div>
    </>
  );
}

/** The anchor of the list, where the tile "Sin registrar" leads. */
const RECORDS_ID = 'registros';

/**
 * The figures of a board (09 §2.4 `KpiTile`): a list of tiles named by its heading. A tile with a destination is a link with its whole name ("Sin
 * registrar: 3. Ver lista"); one without a destination is a named group; a value without data is "—", never 0; the variation goes in words.
 */
function IndicatorsSection() {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="mb-8 flex flex-col gap-4">
      <h2 className="text-title font-semibold" id={headingId}>
        {t(($) => $.reference.kpi.title)}
      </h2>
      <ul
        aria-labelledby={headingId}
        className="grid grid-cols-[repeat(auto-fill,minmax(10rem,1fr))] gap-3"
      >
        <li className="flex">
          <KpiTile
            className="flex-1"
            label={t(($) => $.reference.kpi.present)}
            value="412/440"
            valueText={t(($) => $.reference.kpi.presentValue, { present: 412, scheduled: 440 })}
          />
        </li>
        <li className="flex">
          <KpiTile
            actionText={t(($) => $.reference.kpi.openList)}
            className="flex-1"
            href={`#${RECORDS_ID}`}
            label={t(($) => $.reference.kpi.notRegistered)}
            value="3"
          />
        </li>
        <li className="flex">
          <KpiTile
            className="flex-1"
            label={t(($) => $.reference.kpi.agreement)}
            trendText={t(($) => $.reference.kpi.trend, { points: '2.1' })}
            value="96%"
          />
        </li>
        <li className="flex">
          <KpiTile className="flex-1" label={t(($) => $.reference.kpi.disputed)} value={null} />
        </li>
      </ul>
    </section>
  );
}

/** List + detail: the period and the filters on top, the state of the list, the virtualized table, and the detail with an action with a reason. */
function RecordsSection() {
  const { t } = useTranslation();
  const headingId = useId();
  const [period, setPeriod] = useState('2026-11-12');
  const [filters, setFilters] = useState<Record<string, string>>({});
  const [state, setState] = useState<ListState>('data');
  const [selected, setSelected] = useState<SampleRecord | null>(null);
  const [rejecting, setRejecting] = useState(false);
  // The result of the action belongs to its record: choosing another row never shows it (it would look like the wrong record was rejected).
  const [done, setDone] = useState<{ id: string; message: string } | null>(null);

  // The records of the week of the period, by the day of work where each one happened (its zone), and of the filters.
  const records = useMemo(() => {
    const first = startOfWeek(period, sampleWeekStartDay);
    const last = addDays(first, 6);
    return sampleRecords.filter((record) => {
      const day = localDateOf(record.instantUtc, record.captureZone);
      return (
        day >= first &&
        day <= last &&
        (!filters.employer || record.employer === filters.employer) &&
        (!filters.site || record.site === filters.site)
      );
    });
  }, [period, filters]);
  const columns = useMemo<ColumnDef<SampleRecord>[]>(
    () => [
      {
        header: t(($) => $.reference.list.folio),
        accessorKey: 'folio',
        cell: ({ row }) => (
          <span className="whitespace-nowrap tabular-nums">{row.original.folio}</span>
        ),
      },
      { header: t(($) => $.reference.list.worker), accessorKey: 'worker' },
      {
        header: t(($) => $.reference.list.time),
        id: 'time',
        cell: ({ row }) => (
          <TimeWithZone
            captureZone={row.original.captureZone}
            instantUtc={row.original.instantUtc}
            referenceZone={sampleReferenceZone}
          />
        ),
      },
      {
        header: t(($) => $.reference.list.status),
        id: 'status',
        cell: ({ row }) => <StatusBadge size="sm" status={row.original.status} />,
      },
    ],
    [t],
  );

  return (
    <section aria-labelledby={headingId} className="flex min-w-0 flex-col gap-4" id={RECORDS_ID}>
      <h2 className="text-title font-semibold" id={headingId}>
        {t(($) => $.reference.list.title)}
      </h2>
      <div className="flex flex-wrap items-end justify-between gap-4">
        <PeriodPicker
          granularity="week"
          onChange={setPeriod}
          value={period}
          weekStartDay={sampleWeekStartDay}
        />
        <ScopeFilterBar
          dimensions={[
            {
              key: 'employer',
              label: t(($) => $.reference.filters.employer),
              options: sampleEmployers,
            },
            { key: 'site', label: t(($) => $.reference.filters.site), options: sampleSites },
          ]}
          onChange={setFilters}
          value={filters}
        />
      </div>
      <StateSwitch onChange={setState} value={state} />
      {state === 'loading' && <LoadingRows />}
      {state === 'empty' && (
        <EmptyState
          body={t(($) => $.reference.empty.body)}
          icon={CalendarSearch}
          title={t(($) => $.reference.empty.title)}
        />
      )}
      {state === 'error' && (
        <ErrorState
          onRetry={() => {
            setState('data');
          }}
          supportCode="7F3K-2QXA"
        />
      )}
      {state === 'data' && records.length === 0 && (
        <EmptyState
          body={t(($) => $.reference.empty.body)}
          icon={CalendarSearch}
          title={t(($) => $.reference.empty.title)}
        />
      )}
      {state === 'data' && records.length > 0 && (
        <DataTable
          caption={t(($) => $.reference.list.caption)}
          columns={columns}
          data={records}
          getRowId={(record) => record.id}
          height={420}
          onSelect={setSelected}
          selectedId={selected?.id ?? null}
        />
      )}
      <section aria-live="polite" className="rounded-card border border-border p-4">
        <h3 className="text-label font-semibold">{t(($) => $.reference.detail.title)}</h3>
        {selected === null ? (
          <p className="mt-2 text-muted-foreground">{t(($) => $.reference.detail.none)}</p>
        ) : (
          <div className="mt-2 flex flex-col gap-3">
            <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1">
              <dt className="text-muted-foreground">{t(($) => $.reference.list.folio)}</dt>
              <dd className="tabular-nums">{selected.folio}</dd>
              <dt className="text-muted-foreground">{t(($) => $.reference.list.worker)}</dt>
              <dd>{selected.worker}</dd>
              <dt className="text-muted-foreground">{t(($) => $.reference.list.time)}</dt>
              <dd>
                <TimeWithZone
                  captureZone={selected.captureZone}
                  instantUtc={selected.instantUtc}
                  referenceZone={sampleReferenceZone}
                />
              </dd>
              <dt className="text-muted-foreground">{t(($) => $.reference.list.status)}</dt>
              <dd>
                <StatusBadge status={selected.status} />
              </dd>
            </dl>
            <div>
              <Button
                onClick={() => {
                  setRejecting(true);
                }}
                variant="destructive"
              >
                {t(($) => $.reference.detail.reject)}
              </Button>
            </div>
            {done?.id === selected.id && <p role="status">{done.message}</p>}
          </div>
        )}
      </section>
      {selected && (
        <ConfirmWithReasonDialog
          confirmLabel={t(($) => $.reference.detail.reject)}
          // One dialog per record: the reason written for one never appears on another.
          key={selected.id}
          minChars={20}
          onConfirm={() => {
            setDone({
              id: selected.id,
              message: t(($) => $.reference.detail.rejected, {
                folio: selected.folio,
                action: 'A-2026-000042',
              }),
            });
          }}
          onOpenChange={setRejecting}
          open={rejecting}
          title={t(($) => $.reference.detail.rejectTitle, { folio: selected.folio })}
          warningText={t(($) => $.reference.detail.rejectWarning)}
        />
      )}
    </section>
  );
}

/** The states of 09 §2.5 on demand, so each one can be seen and tested. */
function StateSwitch({
  value,
  onChange,
}: {
  value: ListState;
  onChange: (state: ListState) => void;
}) {
  const { t } = useTranslation();
  const name = useId();
  const options: { state: ListState; label: string }[] = [
    { state: 'data', label: t(($) => $.reference.state.data) },
    { state: 'loading', label: t(($) => $.reference.state.loading) },
    { state: 'empty', label: t(($) => $.reference.state.empty) },
    { state: 'error', label: t(($) => $.reference.state.error) },
  ];
  return (
    <fieldset className="flex flex-wrap gap-4">
      <legend className="mb-1 text-label font-medium">{t(($) => $.reference.state.legend)}</legend>
      {options.map((option) => (
        <label className="flex min-h-touch items-center gap-2" key={option.state}>
          <input
            checked={value === option.state}
            name={name}
            onChange={() => {
              onChange(option.state);
            }}
            type="radio"
          />
          {option.label}
        </label>
      ))}
    </fieldset>
  );
}

/** The skeleton of 09 §2.5 (shown when loading takes more than 300 ms), announced as "Actualizando…". */
function LoadingRows() {
  const { t } = useTranslation();
  return (
    <div aria-busy="true" className="flex flex-col gap-2 rounded-card border border-border p-4">
      <p className="sr-only" role="status">
        {t(($) => $.state.loading)}
      </p>
      {Array.from({ length: 6 }, (_, index) => (
        <div className="h-8 animate-pulse rounded-field bg-muted" key={index} />
      ))}
    </div>
  );
}

/** The form pattern of 09 §2.5: React Hook Form + Zod, validated when a field is left and on submit, the errors under each field and summarized on top. */
function NoticeForm() {
  const { t } = useTranslation();
  const headingId = useId();
  const [sent, setSent] = useState<string | null>(null);
  const schema = useMemo(
    () =>
      z.object({
        minutes: z.coerce
          .number({ error: t(($) => $.reference.form.minutesError) })
          .int(t(($) => $.reference.form.minutesError))
          .min(
            1,
            t(($) => $.reference.form.minutesError),
          )
          .max(
            240,
            t(($) => $.reference.form.minutesError),
          ),
        reason: z
          .string()
          .trim()
          .min(
            10,
            t(($) => $.reference.form.reasonError),
          ),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { minutes: '', reason: '' },
  });
  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? [
          ...(errors.minutes?.message
            ? [{ id: 'aviso-minutos', message: errors.minutes.message }]
            : []),
          ...(errors.reason?.message
            ? [{ id: 'aviso-motivo', message: errors.reason.message }]
            : []),
        ]
      : [];

  return (
    <section aria-labelledby={headingId} className="flex min-w-0 flex-col gap-4">
      <h2 className="text-title font-semibold" id={headingId}>
        {t(($) => $.reference.form.title)}
      </h2>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-4"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit(() => {
            setSent(t(($) => $.reference.form.sent, { folio: 'AV-2026-000117' }));
            form.reset();
          })(event)
        }
      >
        <FormField
          description={t(($) => $.reference.form.minutesHelp)}
          error={errors.minutes?.message}
          id="aviso-minutos"
          label={t(($) => $.reference.form.minutes)}
          required
        >
          {(control) => (
            <input
              className={controlClasses}
              inputMode="numeric"
              type="number"
              {...control}
              {...form.register('minutes')}
            />
          )}
        </FormField>
        <FormField
          error={errors.reason?.message}
          id="aviso-motivo"
          label={t(($) => $.reference.form.reason)}
          required
        >
          {(control) => (
            <textarea
              className={`${controlClasses} min-h-24 py-2`}
              {...control}
              {...form.register('reason')}
            />
          )}
        </FormField>
        <div>
          <Button type="submit">{t(($) => $.reference.form.submit)}</Button>
        </div>
        {sent && <p role="status">{sent}</p>}
      </form>
    </section>
  );
}
