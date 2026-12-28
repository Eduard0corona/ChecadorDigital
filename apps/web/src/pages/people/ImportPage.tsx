import {
  getImportsGetQueryKey,
  importsCommit,
  importsCreate,
  importsListErrors,
  useImportsGet,
  type ApiProblem,
  type ImportErrorPage,
  type ImportView,
} from '@jornada/api-client';
import { Button, ConfirmDialog, EmptyState, ErrorState, cn } from '@jornada/ui-web';
import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, CircleAlert, CloudOff, Download, FileUp, FileX } from 'lucide-react';
import { useId, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import { browser } from '../../app/browser';
import {
  mayHaveArrived,
  sameKeyConflict,
  useIdempotencyKey,
  withIdempotencyKey,
} from '../../app/idempotency';
import { DpaNotAcceptedNotice, isDpaNotAccepted } from '../agreements/DpaNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { PAGE_SIZE } from '../schedules/paging';
import {
  EMPLOYEES_KIND,
  EMPLOYEE_COLUMNS,
  IMPORT_REFRESH_MS,
  countsOf,
  hasErrorsToRead,
  inProgress,
  isHalted,
  modesFor,
  refusalOf,
  templateCsv,
  type CommitMode,
  type FileRefusal,
} from './imports';
import { NEW_PERSON, PEOPLE } from './person';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The search parameter that keeps the import the page follows, so a reload or a link comes back to it. */
const IMPORT_PARAM = 'importacion';

/**
 * UX-079, "Importación masiva", first cut (BLK-F1-009 part 9h-1): the workers only (07 POST /imports with `kind` Employees). The assistant has four
 * steps: (1) the template, made in the browser, with the description of its columns; (2) the upload of one CSV, by dropping it or with the button of the
 * same zone (WCAG 2.5.7); (3) the validation the API runs by itself, read again while it runs, with its counts and the table of the rows with errors
 * (row, column and reason: the API never returns the value of a cell, and the page never makes one up), and the choice of how to confirm it; (4) the
 * confirmation, read again until it ends: applied, stopped (halted), failed or expired. Asks for Organization.Manage (07: "HR, ADM").
 *
 * Out of this cut: the other kinds of import (balances of vacations, assignments of schedules), "Descargar errores", the updates of workers in force
 * (the API stops the confirmation on them, `haltReason`), the summary of "altas, actualizaciones, sin cambios" and "Invitar a los nuevos": the API does
 * not offer them yet. Nothing of the file (its name, its values) is logged or sent anywhere but in the upload itself.
 */
export function ImportPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const [search, setSearch] = useSearchParams();
  const importId = search.get(IMPORT_PARAM);
  const follow = (id: string | null) => {
    setSearch(id === null ? {} : { [IMPORT_PARAM]: id });
  };

  return (
    <section aria-labelledby={headingId} className="flex max-w-4xl flex-col gap-6">
      <Link
        className="inline-flex items-center gap-1 text-primary underline underline-offset-4"
        to={PEOPLE}
      >
        <ArrowLeft aria-hidden="true" className="size-4" />
        {t(($) => $.page.people.imports.back)}
      </Link>
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.people.imports.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.people.imports.intro)}</p>
      {importId === null ? (
        <>
          <TemplateStep />
          <UploadStep onUploaded={follow} />
        </>
      ) : (
        <ImportProgress
          importId={importId}
          onRestart={() => {
            follow(null);
          }}
        />
      )}
    </section>
  );
}

/** Step 1: what the file holds, and the template to fill. */
function TemplateStep() {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.people.imports.template.title)}
      </h2>
      <p className="max-w-prose">{t(($) => $.page.people.imports.template.body)}</p>
      <div>
        <Button
          onClick={() => {
            browser.saveFile(
              t(($) => $.page.people.imports.template.fileName),
              new Blob([templateCsv()], { type: 'text/csv;charset=utf-8' }),
            );
          }}
          type="button"
          variant="outline"
        >
          <Download aria-hidden="true" />
          {t(($) => $.page.people.imports.template.download)}
        </Button>
      </div>
      <details className="rounded-card border border-border p-3">
        <summary className="cursor-pointer font-semibold">
          {t(($) => $.page.people.imports.template.describe)}
        </summary>
        <div className="mt-3 overflow-x-auto">
          <table className="w-full text-left text-body">
            <caption className="sr-only">
              {t(($) => $.page.people.imports.template.caption)}
            </caption>
            <thead>
              <tr>
                <th className="p-2" scope="col">
                  {t(($) => $.page.people.imports.template.column)}
                </th>
                <th className="p-2" scope="col">
                  {t(($) => $.page.people.imports.template.required)}
                </th>
                <th className="p-2" scope="col">
                  {t(($) => $.page.people.imports.template.meaning)}
                </th>
              </tr>
            </thead>
            <tbody>
              {EMPLOYEE_COLUMNS.map((column) => (
                <tr className="border-t border-border" key={column.name}>
                  <th className="p-2 font-mono font-normal" scope="row">
                    {column.name}
                  </th>
                  <td className="p-2">
                    {column.required
                      ? t(($) => $.page.people.imports.template.yes)
                      : t(($) => $.page.people.imports.template.no)}
                  </td>
                  <td className="p-2">{t(($) => $.page.people.imports.columns[column.name])}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </details>
    </section>
  );
}

function refusalText(t: Translate, refusal: FileRefusal): string {
  switch (refusal) {
    case 'notCsv':
      return t(($) => $.page.people.imports.upload.notCsv);
    case 'empty':
      return t(($) => $.page.people.imports.upload.empty);
    case 'tooLarge':
      return t(($) => $.page.people.imports.upload.tooLarge);
    case 'oneFile':
      return t(($) => $.page.people.imports.upload.oneFile);
  }
}

/** The import a 409 `ImportAlreadyExists` names (07 §1.11: `existingImportId`, only when the person may read it), or null. */
function existingImportOf(problem: ApiProblem): string | null {
  const existing = (problem.problem as { existingImportId?: unknown }).existingImportId;
  return typeof existing === 'string' && existing.length > 0 ? existing : null;
}

/** Step 2: one CSV, dropped on the zone or chosen with its button, sent as it is (07 POST /imports, multipart). */
function UploadStep({ onUploaded }: { onUploaded: (importId: string) => void }) {
  const { t } = useTranslation();
  const headingId = useId();
  const chosenId = useId();
  const errorId = useId();
  const input = useRef<HTMLInputElement>(null);
  const [file, setFile] = useState<File | null>(null);
  const [refusal, setRefusal] = useState<FileRefusal | null>(null);
  const [dragging, setDragging] = useState(false);
  const keys = useIdempotencyKey();
  const upload = useMutation<ImportView, ApiProblem, File>({
    mutationFn: (chosen) =>
      importsCreate(
        { kind: EMPLOYEES_KIND, file: chosen },
        // One key per file: the same file sent again after a lost answer repeats the first answer instead of uploading it twice (07 §1.4).
        withIdempotencyKey(
          keys({
            kind: EMPLOYEES_KIND,
            name: chosen.name,
            size: chosen.size,
            lastModified: chosen.lastModified,
          }),
        ),
      ),
    onSuccess: (view) => {
      keys.reset();
      onUploaded(view.id);
    },
  });
  const choose = (files: File[]) => {
    upload.reset();
    const why = refusalOf(files);
    setRefusal(why);
    setFile(why === null ? (files[0] ?? null) : null);
  };
  const error = upload.error;

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.people.imports.upload.title)}
      </h2>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.people.imports.upload.help)}
      </p>
      <form
        className="flex flex-col gap-3"
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          if (file !== null && !upload.isPending) {
            upload.mutate(file);
          }
        }}
      >
        <div
          className={cn(
            'flex flex-col items-center gap-3 rounded-card border-2 border-dashed p-6 text-center',
            dragging ? 'border-primary bg-accent' : 'border-input',
          )}
          onDragLeave={() => {
            setDragging(false);
          }}
          onDragOver={(event) => {
            event.preventDefault();
            setDragging(true);
          }}
          onDrop={(event) => {
            event.preventDefault();
            setDragging(false);
            choose([...event.dataTransfer.files]);
          }}
        >
          <FileUp aria-hidden="true" className="size-8 text-muted-foreground" />
          <p>
            {dragging
              ? t(($) => $.page.people.imports.upload.dropping)
              : t(($) => $.page.people.imports.upload.drop)}
          </p>
          <input
            accept=".csv,text/csv"
            aria-label={t(($) => $.page.people.imports.upload.fileLabel)}
            hidden
            onChange={(event) => {
              choose([...(event.target.files ?? [])]);
              // The same file chosen again (corrected on disk) is a change again.
              event.target.value = '';
            }}
            ref={input}
            type="file"
          />
          {/* The equivalent of dragging (WCAG 2.5.7): the same choice with one click or the keyboard. */}
          <Button
            aria-describedby={refusal === null ? chosenId : `${chosenId} ${errorId}`}
            onClick={() => {
              input.current?.click();
            }}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.people.imports.upload.choose)}
          </Button>
          <p className="text-note break-all" id={chosenId}>
            {file === null
              ? t(($) => $.page.people.imports.upload.none)
              : t(($) => $.page.people.imports.upload.chosen, { name: file.name })}
          </p>
        </div>
        {refusal !== null && (
          <p
            className="flex items-center gap-1 text-label text-status-danger"
            id={errorId}
            role="alert"
          >
            <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
            {refusalText(t, refusal)}
          </p>
        )}
        <Button
          aria-busy={upload.isPending}
          className="self-start"
          disabled={file === null || upload.isPending}
          type="submit"
        >
          {t(($) => $.page.people.imports.upload.submit)}
        </Button>
      </form>
      {error !== null && (
        <UploadProblem
          error={error}
          onOpen={onUploaded}
          onRetry={() => {
            if (file !== null) {
              upload.mutate(file);
            }
          }}
        />
      )}
    </section>
  );
}

/** Why the API refused the upload, in words for the person; never the text of the API, which may carry internals. */
function UploadProblem({
  error,
  onOpen,
  onRetry,
}: {
  error: ApiProblem;
  onOpen: (importId: string) => void;
  onRetry: () => void;
}) {
  const { t } = useTranslation();
  // Off in the environment (or without the storage of files): a bare 503 that the host writes as Problem Details `ServiceUnavailable` with
  // Retry-After (ImportEndpoints: `Imports:Enabled` false, before reading anything). The file was not sent nor kept.
  if (error.status === 503) {
    return (
      <div role="alert">
        <EmptyState
          action={
            <Button asChild variant="outline">
              <Link to={NEW_PERSON}>{t(($) => $.page.people.add)}</Link>
            </Button>
          }
          body={t(($) => $.page.people.imports.unavailable.body)}
          icon={CloudOff}
          title={t(($) => $.page.people.imports.unavailable.title)}
        />
      </div>
    );
  }

  if (isDpaNotAccepted(error)) {
    return <DpaNotAcceptedNotice variant="refused" />;
  }

  const notice = (text: string, extra?: ReactNode) => (
    <div className="flex flex-col gap-2 rounded-card border border-border p-4" role="alert">
      <p className="flex items-center gap-2">
        <CircleAlert aria-hidden="true" className="size-5 shrink-0 text-status-danger" />
        {text}
      </p>
      {extra}
    </div>
  );

  if (error.status === 409 && error.code === 'ImportAlreadyExists') {
    const existing = existingImportOf(error);
    return notice(
      t(($) => $.page.people.imports.upload.alreadyExists),
      existing === null ? undefined : (
        <div>
          <Button
            onClick={() => {
              onOpen(existing);
            }}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.people.imports.upload.openExisting)}
          </Button>
        </div>
      ),
    );
  }

  if (error.status === 429) {
    return notice(t(($) => $.page.people.imports.upload.rateLimited));
  }

  if (error.status === 413) {
    return notice(t(($) => $.page.people.imports.upload.tooLarge));
  }

  if (error.status === 400 || error.status === 415) {
    return notice(t(($) => $.page.people.imports.upload.invalid));
  }

  return <ErrorState onRetry={onRetry} supportCode={error.supportCode} />;
}

/** Steps 3 and 4: the import as the API has it, read again while the API works on it. */
function ImportProgress({ importId, onRestart }: { importId: string; onRestart: () => void }) {
  const { t } = useTranslation();
  const view = useImportsGet(encodeURIComponent(importId), {
    query: {
      refetchInterval: (query) => (inProgress(query.state.data) ? IMPORT_REFRESH_MS : false),
    },
  });

  if (view.isPending) {
    return <LoadingRows />;
  }

  if (view.isError) {
    return view.error.status === 404 ? (
      <EmptyState
        action={
          <Button onClick={onRestart} type="button" variant="outline">
            {t(($) => $.page.people.imports.result.newImport)}
          </Button>
        }
        icon={FileX}
        title={t(($) => $.page.people.imports.notFound)}
      />
    ) : (
      <ErrorState onRetry={() => void view.refetch()} supportCode={view.error.supportCode} />
    );
  }

  return <ImportState importId={importId} onRestart={onRestart} view={view.data} />;
}

/** What the page says of the state of an import, in the live region: each change is announced once, politely. */
function statusText(t: Translate, view: ImportView): string {
  const counts = countsOf(view);
  switch (view.status) {
    case 'Uploaded':
      return t(($) => $.page.people.imports.progress.Uploaded);
    case 'Validating':
      return t(($) => $.page.people.imports.progress.Validating);
    case 'Validated':
      return summaryText(t, view);
    case 'Committing':
      return isHalted(view)
        ? t(($) => $.page.people.imports.result.halted)
        : t(($) => $.page.people.imports.progress.Committing);
    case 'Committed':
      return t(($) => $.page.people.imports.result.committed, { count: counts.applied });
    case 'Failed':
      return t(($) => $.page.people.imports.result.failed);
    case 'Expired':
      return t(($) => $.page.people.imports.result.expired);
    default:
      // A state this web does not know yet is shown as the API names it.
      return view.status;
  }
}

/** "500 filas · 488 válidas · 12 con errores" (UX-079). */
function summaryText(t: Translate, view: ImportView): string {
  const counts = countsOf(view);
  return [
    t(($) => $.page.people.imports.review.rows, { count: counts.total }),
    t(($) => $.page.people.imports.review.valid, { count: counts.valid }),
    t(($) => $.page.people.imports.review.errors, { count: counts.errors }),
  ].join(' · ');
}

function ImportState({
  importId,
  view,
  onRestart,
}: {
  importId: string;
  view: ImportView;
  onRestart: () => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const counts = countsOf(view);
  const review = view.status === 'Validated';
  const working = inProgress(view);
  const done = !review && !working;
  const code =
    view.status === 'Failed' ? view.failureCode : isHalted(view) ? view.haltReason : null;

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h2 className="text-heading font-semibold" id={headingId}>
        {review || (working && view.status !== 'Committing')
          ? t(($) => $.page.people.imports.review.title)
          : t(($) => $.page.people.imports.result.title)}
      </h2>
      <div
        aria-busy={working}
        aria-label={t(($) => $.page.people.imports.status)}
        className={cn(
          'flex flex-col gap-1 rounded-card border p-4',
          view.status === 'Committed'
            ? 'border-status-valid'
            : done
              ? 'border-status-danger'
              : 'border-border',
        )}
        role="region"
      >
        <p aria-live="polite" className="font-semibold" role="status">
          {statusText(t, view)}
        </p>
        {isHalted(view) && counts.applied > 0 && (
          <p>{t(($) => $.page.people.imports.result.appliedSoFar, { count: counts.applied })}</p>
        )}
        {code !== null && (
          <p className="text-note text-muted-foreground">
            {t(($) => $.page.people.imports.result.code, { code })}
          </p>
        )}
      </div>
      {review && <ReviewActions importId={importId} onRestart={onRestart} view={view} />}
      {hasErrorsToRead(view) && <ImportErrors importId={importId} status={view.status} />}
      {done && (
        <div className="flex flex-wrap gap-2">
          <Button onClick={onRestart} type="button" variant="outline">
            {t(($) => $.page.people.imports.result.newImport)}
          </Button>
          <Button asChild variant="outline">
            <Link to={PEOPLE}>{t(($) => $.page.people.imports.result.people)}</Link>
          </Button>
        </div>
      )}
    </section>
  );
}

/** Step 3: how to confirm a validated import, as its counts allow, or correct the file and upload it again. */
function ReviewActions({
  importId,
  view,
  onRestart,
}: {
  importId: string;
  view: ImportView;
  onRestart: () => void;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const counts = countsOf(view);
  const modes = modesFor(view);
  const [asked, setAsked] = useState<CommitMode | null>(null);
  const keys = useIdempotencyKey();
  const commit = useMutation<ImportView, ApiProblem, CommitMode>({
    mutationFn: (mode) =>
      importsCommit(
        importId,
        { mode },
        // The same mode sent again after a lost answer keeps its key: the API repeats its first answer and never asks for a second confirmation.
        withIdempotencyKey(keys({ importId, mode })),
      ),
    onSuccess: async (answer) => {
      const key = getImportsGetQueryKey(encodeURIComponent(importId));
      queryClient.setQueryData(key, answer);
      await queryClient.invalidateQueries({ queryKey: key });
    },
    onError: async (error) => {
      // A 409 of a state that changed, or an answer that may have been lost: read the import again instead of guessing what happened.
      if (error.status === 409 || mayHaveArrived(error) || sameKeyConflict(error) !== null) {
        await queryClient.invalidateQueries({
          queryKey: getImportsGetQueryKey(encodeURIComponent(importId)),
        });
      }
    },
  });
  const commitError = commit.error;

  return (
    <div className="flex flex-col gap-3">
      {counts.valid === 0 ? (
        <p className="max-w-prose">{t(($) => $.page.people.imports.review.noValid)}</p>
      ) : (
        <p className="max-w-prose text-muted-foreground">
          {t(($) => $.page.people.imports.review.expiresNote)}
        </p>
      )}
      <div className="flex flex-wrap gap-2">
        {modes.includes('ValidOnly') && (
          <Button
            onClick={() => {
              commit.reset();
              setAsked('ValidOnly');
            }}
            type="button"
          >
            {t(($) => $.page.people.imports.review.validOnly)}
          </Button>
        )}
        {modes.includes('AllOrNothing') && (
          <Button
            onClick={() => {
              commit.reset();
              setAsked('AllOrNothing');
            }}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.people.imports.review.allOrNothing)}
          </Button>
        )}
        <Button onClick={onRestart} type="button" variant="outline">
          {t(($) => $.page.people.imports.review.reupload)}
        </Button>
      </div>
      <ConfirmDialog
        confirmLabel={t(($) => $.page.people.imports.review.confirm)}
        description={
          asked === 'AllOrNothing'
            ? t(($) => $.page.people.imports.review.confirmAllBody)
            : t(($) => $.page.people.imports.review.confirmBody)
        }
        onConfirm={async () => {
          if (asked !== null) {
            await commit.mutateAsync(asked);
          }
        }}
        onOpenChange={(open) => {
          if (!open) {
            setAsked(null);
          }
        }}
        open={asked !== null}
        title={
          asked === 'AllOrNothing'
            ? t(($) => $.page.people.imports.review.confirmAllOrNothing, { count: counts.total })
            : t(($) => $.page.people.imports.review.confirmValidOnly, { count: counts.valid })
        }
      >
        {commitError !== null && (
          <p className="flex items-center gap-1 text-label text-status-danger" role="alert">
            <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
            {commitError.status === 409
              ? t(($) => $.page.people.imports.commitError.conflict)
              : t(($) => $.page.people.imports.commitError.generic)}
          </p>
        )}
      </ConfirmDialog>
      {commitError !== null && asked === null && (
        <p className="flex items-center gap-1 text-label text-status-danger" role="alert">
          <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
          {commitError.status === 409
            ? t(($) => $.page.people.imports.commitError.conflict)
            : t(($) => $.page.people.imports.commitError.generic)}
        </p>
      )}
    </div>
  );
}

/**
 * The rows with errors, in the order of the file (07 GET /imports/{id}/errors): its number as the spreadsheet counts it, the column of the template
 * (none for the whole row) and the reason, a page at a time. The API never returns the value of a cell, so the table has no column for it. A problem of
 * the whole file (`fileProblem`, in Failed) goes first.
 */
function ImportErrors({ importId, status }: { importId: string; status: string }) {
  const { t } = useTranslation();
  const headingId = useId();
  const pages = useInfiniteQuery<
    ImportErrorPage,
    ApiProblem,
    { pages: ImportErrorPage[] },
    readonly unknown[],
    string | null
  >({
    // By state: a confirmation can turn valid rows into rows with errors, so each state reads them again.
    queryKey: ['/api/v1/imports', importId, 'errors', status],
    queryFn: ({ pageParam, signal }) =>
      importsListErrors(
        encodeURIComponent(importId),
        pageParam === null ? { limit: PAGE_SIZE } : { limit: PAGE_SIZE, cursor: pageParam },
        { signal },
      ),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });

  if (pages.isPending) {
    return <LoadingRows />;
  }

  if (pages.isError) {
    return (
      <ErrorState
        body={t(($) => $.page.people.imports.errorsTable.loadError)}
        onRetry={() => void pages.refetch()}
        supportCode={pages.error.supportCode}
      />
    );
  }

  const fileProblem = pages.data.pages[0]?.fileProblem ?? null;
  const rows = pages.data.pages.flatMap((page) =>
    page.items.flatMap((item) =>
      item.errors.map((error, index) => ({
        key: `${String(item.rowNumber)}-${String(index)}`,
        row: String(item.rowNumber),
        column: error.column,
        message: error.message,
      })),
    ),
  );

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h3 className="font-semibold" id={headingId}>
        {t(($) => $.page.people.imports.errorsTable.caption)}
      </h3>
      {fileProblem !== null && (
        <div className="rounded-card border border-border p-4">
          <p className="font-semibold">{t(($) => $.page.people.imports.errorsTable.fileProblem)}</p>
          {/* The reason of the API, written without data of the file (07). */}
          <p>{fileProblem.message}</p>
        </div>
      )}
      {rows.length > 0 && (
        <div className="overflow-x-auto">
          <table className="w-full text-left text-body">
            <caption className="sr-only">
              {t(($) => $.page.people.imports.errorsTable.caption)}
            </caption>
            <thead>
              <tr>
                <th className="p-2" scope="col">
                  {t(($) => $.page.people.imports.errorsTable.row)}
                </th>
                <th className="p-2" scope="col">
                  {t(($) => $.page.people.imports.errorsTable.column)}
                </th>
                <th className="p-2" scope="col">
                  {t(($) => $.page.people.imports.errorsTable.reason)}
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr className="border-t border-border" key={row.key}>
                  <td className="p-2 tabular-nums">{row.row}</td>
                  <td className="p-2 font-mono">
                    {row.column ?? t(($) => $.page.people.imports.errorsTable.wholeRow)}
                  </td>
                  <td className="p-2">{row.message}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {pages.hasNextPage && (
        <div>
          <Button
            aria-busy={pages.isFetchingNextPage}
            disabled={pages.isFetchingNextPage}
            onClick={() => void pages.fetchNextPage()}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.people.imports.errorsTable.more)}
          </Button>
        </div>
      )}
    </section>
  );
}
