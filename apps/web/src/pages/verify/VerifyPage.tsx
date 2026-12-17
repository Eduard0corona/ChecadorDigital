import { LOCALE } from '@jornada/i18n';
import { Button, FormField, cn, controlClasses } from '@jornada/ui-web';
import { CircleAlert, CircleCheck, CircleX, FileUp, LoaderCircle } from 'lucide-react';
import { useId, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { Finding } from './packageCheck';
import { choiceOf, verifyChoice, type PackageOutcome } from './upload';
import {
  dateParts,
  MAX_TYPED_LENGTH,
  normalizeCode,
  verifyCode,
  type Verdict,
} from './verification';

type Translate = ReturnType<typeof useTranslation>['t'];

/** Where an answer came from: it changes what a verdict means (a code, a whole package, or only its manifest). */
type Source = 'code' | 'package' | 'manifest';

const HOW_TO_ID = 'como-verificar';
const MONTHS = [
  'jan',
  'feb',
  'mar',
  'apr',
  'may',
  'jun',
  'jul',
  'aug',
  'sep',
  'oct',
  'nov',
  'dec',
] as const;
const KINDS = [
  'AuthorityExport',
  'EmployeeCertificate',
  'VacationStatement',
  'PayrollExport',
] as const;
const COUNT_FORMAT = new Intl.NumberFormat(LOCALE);

/** The findings listed under a "No coincide"; the rest are counted. */
const MAX_LISTED_FINDINGS = 50;

/**
 * UX-132 "Verificación pública" (09; RF-AUT-004; 07 API-PublicVerify; BLK-F1-031 part 31f): a public page outside the `Shell`, without a session,
 * where whoever received a document or an evidence package checks it. With the folio or code it asks `GET /verify/{code}`; with the package it reads
 * the ZIP in the browser, compares each file with the manifest and names the first one that does not match ("No coincide · datos/marcajes.csv"), and
 * only when every file matches does it send `manifest.json` and `manifest.jws` (`POST /verify/manifests`). Each answer is said in a polite live
 * region, with the way to "Cómo verificar por tu cuenta". Nothing is retried on its own: the API counts every request against the quota of the address.
 * SUPUESTO: the page lives at `/verificar` of the web; the minimal page of the server at `/verify/{code}` stays as it is (31e `SUPUESTO` 84).
 */
export function VerifyPage() {
  const { t } = useTranslation();
  return (
    <div className="flex min-h-screen flex-col">
      <a
        className="sr-only focus:not-sr-only focus:absolute focus:left-4 focus:top-4 focus:rounded-field focus:bg-background focus:p-2"
        href="#content"
      >
        {t(($) => $.app.skipToContent)}
      </a>
      <header className="border-b border-border bg-muted">
        <p className="mx-auto w-full max-w-3xl px-4 py-3 text-title font-semibold">
          {t(($) => $.app.name)}
        </p>
      </header>
      <main
        className="mx-auto flex w-full max-w-3xl flex-1 flex-col gap-6 px-4 py-6 md:py-8"
        id="content"
        tabIndex={-1}
      >
        <div className="flex flex-col gap-2">
          <h1 className="text-title font-semibold">{t(($) => $.page.verify.title)}</h1>
          <p className="text-muted-foreground">{t(($) => $.page.verify.intro)}</p>
        </div>
        <CodeVerification />
        <PackageVerification />
        <HowToVerify />
      </main>
    </div>
  );
}

/** The folio or code (RF-AUT-004: "se captura el folio o código"), normalized as the API does; a text that is not one is never sent. */
function CodeVerification() {
  const { t } = useTranslation();
  const headingId = useId();
  const fieldId = useId();
  const [typed, setTyped] = useState('');
  const [error, setError] = useState<string | undefined>(undefined);
  const [state, setState] = useState<
    { kind: 'idle' } | { kind: 'busy' } | { kind: 'done'; verdict: Verdict }
  >({
    kind: 'idle',
  });
  const run = useRef(0);

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.verify.code.heading)}
      </h2>
      <form
        className="flex flex-wrap items-end gap-3"
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          if (state.kind === 'busy') {
            return;
          }

          const code = normalizeCode(typed);
          if (code === null) {
            setError(t(($) => $.page.verify.code.invalid));
            document.getElementById(fieldId)?.focus();
            return;
          }

          setError(undefined);
          setState({ kind: 'busy' });
          const current = ++run.current;
          void verifyCode(code).then((verdict) => {
            if (current === run.current) {
              setState({ kind: 'done', verdict });
            }
          });
        }}
      >
        <FormField
          className="min-w-0 flex-1 basis-64"
          description={t(($) => $.page.verify.code.help)}
          error={error}
          id={fieldId}
          label={t(($) => $.page.verify.code.label)}
        >
          {(control) => (
            <input
              {...control}
              autoCapitalize="characters"
              autoComplete="off"
              className={cn(controlClasses, 'w-full')}
              maxLength={MAX_TYPED_LENGTH}
              onChange={(event) => {
                setTyped(event.target.value);
                // A verdict is of the code that was sent: another text takes it away, and an answer still on its way for the code before is not shown
                // next to this one (review of #433).
                run.current++;
                setState({ kind: 'idle' });
              }}
              spellCheck={false}
              type="text"
              value={typed}
            />
          )}
        </FormField>
        <Button aria-busy={state.kind === 'busy'} disabled={state.kind === 'busy'} type="submit">
          {t(($) => $.page.verify.code.submit)}
        </Button>
      </form>
      <ResultRegion label={t(($) => $.page.verify.code.region)}>
        {state.kind === 'busy' ? (
          <Progress text={t(($) => $.page.verify.progress.code)} />
        ) : state.kind === 'done' ? (
          <VerdictResult source="code" verdict={state.verdict} />
        ) : null}
      </ResultRegion>
    </section>
  );
}

type PackageState =
  | { kind: 'idle' }
  | { kind: 'busy'; step: 'reading' | 'asking' }
  | { kind: 'done'; outcome: PackageOutcome; source: Source };

/** The zone of the package or the manifest: chosen with "Elegir archivo" or dropped, then verified with its button. */
function PackageVerification() {
  const { t } = useTranslation();
  const headingId = useId();
  const helpId = useId();
  const chosenId = useId();
  const errorId = useId();
  const input = useRef<HTMLInputElement>(null);
  const chooseButton = useRef<HTMLButtonElement>(null);
  const [files, setFiles] = useState<File[]>([]);
  const [dragging, setDragging] = useState(false);
  const [error, setError] = useState<string | undefined>(undefined);
  const [state, setState] = useState<PackageState>({ kind: 'idle' });
  const run = useRef(0);

  // A verdict is of the files that were compared: other files take it away, and a verification still running for the files before is not shown next
  // to these, which were never compared (review of #433).
  const choose = (chosen: File[]) => {
    run.current++;
    setFiles(chosen);
    setError(undefined);
    setState({ kind: 'idle' });
  };

  const verify = () => {
    if (state.kind === 'busy') {
      return;
    }

    const choice = choiceOf(files);
    if (files.length === 0 || choice.kind === 'invalid') {
      setError(
        files.length === 0
          ? t(($) => $.page.verify.package.required)
          : choice.kind === 'invalid' && choice.reason === 'missingSignature'
            ? t(($) => $.page.verify.package.missingSignature)
            : choice.kind === 'invalid' && choice.reason === 'missingManifest'
              ? t(($) => $.page.verify.package.missingManifest)
              : t(($) => $.page.verify.package.invalidChoice),
      );
      chooseButton.current?.focus();
      return;
    }

    setError(undefined);
    const current = ++run.current;
    const source: Source = choice.kind === 'manifest' ? 'manifest' : 'package';
    setState({ kind: 'busy', step: choice.kind === 'manifest' ? 'asking' : 'reading' });
    void verifyChoice(choice, () => {
      if (current === run.current) {
        setState({ kind: 'busy', step: 'asking' });
      }
    })
      .catch((): PackageOutcome => ({ kind: 'fileError' }))
      .then((outcome) => {
        if (current === run.current) {
          setState({ kind: 'done', outcome, source });
        }
      });
  };

  const describedBy = [helpId, chosenId, error === undefined ? undefined : errorId]
    .filter(Boolean)
    .join(' ');
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.verify.package.heading)}
      </h2>
      <p className="text-note text-muted-foreground" id={helpId}>
        {t(($) => $.page.verify.package.help)}
      </p>
      <form
        className="flex flex-col gap-3"
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          verify();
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
              ? t(($) => $.page.verify.package.dropping)
              : t(($) => $.page.verify.package.drop)}
          </p>
          <input
            accept=".zip,.json,.jws,application/zip"
            hidden
            multiple
            onChange={(event) => {
              choose([...(event.target.files ?? [])]);
              // The same file chosen again is a change again.
              event.target.value = '';
            }}
            ref={input}
            type="file"
          />
          <Button
            aria-describedby={describedBy}
            onClick={() => {
              input.current?.click();
            }}
            ref={chooseButton}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.verify.package.choose)}
          </Button>
          <p className="text-note break-all" id={chosenId}>
            {files.length === 0
              ? t(($) => $.page.verify.package.none)
              : t(($) => $.page.verify.package.chosen, {
                  names: files.map((file) => file.name).join(', '),
                })}
          </p>
        </div>
        {error !== undefined && (
          <p className="flex items-center gap-1 text-label text-status-danger" id={errorId}>
            <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
            {error}
          </p>
        )}
        <Button
          aria-busy={state.kind === 'busy'}
          className="self-start"
          disabled={state.kind === 'busy'}
          type="submit"
        >
          {t(($) => $.page.verify.package.submit)}
        </Button>
      </form>
      <ResultRegion label={t(($) => $.page.verify.package.region)}>
        {state.kind === 'busy' ? (
          <Progress
            text={
              state.step === 'reading'
                ? t(($) => $.page.verify.progress.reading)
                : t(($) => $.page.verify.progress.asking)
            }
          />
        ) : state.kind === 'done' ? (
          <PackageResult outcome={state.outcome} source={state.source} />
        ) : null}
      </ResultRegion>
    </section>
  );
}

/** A polite live region, present before any answer so that a screen reader announces each one. */
function ResultRegion({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div aria-label={label} aria-live="polite" role="status">
      {children}
    </div>
  );
}

function Progress({ text }: { text: string }) {
  return (
    <p className="flex items-center gap-2 text-muted-foreground">
      <LoaderCircle aria-hidden="true" className="size-5 shrink-0 motion-safe:animate-spin" />
      {text}
    </p>
  );
}

type Tone = 'valid' | 'danger' | 'neutral';

/** An answer: its icon and its title (the state is never told by colour alone), its explanation and the way to verify without this page. */
function ResultBox({ tone, title, children }: { tone: Tone; title: string; children?: ReactNode }) {
  const { t } = useTranslation();
  const Icon = tone === 'valid' ? CircleCheck : tone === 'danger' ? CircleX : CircleAlert;
  return (
    <div
      className={cn(
        'flex gap-3 rounded-card border p-4',
        tone === 'valid' && 'border-status-valid bg-status-valid-background',
        tone === 'danger' && 'border-status-danger bg-status-danger-background',
        tone === 'neutral' && 'border-border bg-muted',
      )}
      data-tone={tone}
    >
      <Icon
        aria-hidden="true"
        className={cn(
          'mt-0.5 size-6 shrink-0',
          tone === 'valid' && 'text-status-valid',
          tone === 'danger' && 'text-status-danger',
        )}
      />
      <div className="flex min-w-0 flex-col gap-2">
        <p className="font-semibold break-words">{title}</p>
        {children}
        <p>
          <a className="text-primary underline" href={`#${HOW_TO_ID}`}>
            {t(($) => $.page.verify.result.howTo)}
          </a>
        </p>
      </div>
    </div>
  );
}

/** "03-feb-2027", the form of RF-AUT-004 CA1 and of the page of the server (31e `SUPUESTO` 85), from the `generatedOn` of the API. */
function dateText(t: Translate, generatedOn: string | null): string | null {
  const parts = dateParts(generatedOn);
  const month = parts === null ? undefined : MONTHS[parts.month - 1];
  return parts === null || month === undefined
    ? null
    : `${parts.day}-${t(($) => $.page.verify.months[month])}-${parts.year}`;
}

function authenticTitle(t: Translate, verdict: Extract<Verdict, { kind: 'authentic' }>): string {
  const date = dateText(t, verdict.generatedOn);
  if (date === null || verdict.employerName === null) {
    return t(($) => $.page.verify.result.authenticOnly);
  }

  if (verdict.recordCount === null) {
    return t(($) => $.page.verify.result.authenticWithoutRecords, {
      date,
      employer: verdict.employerName,
    });
  }

  const records = t(($) => $.page.verify.result.records, {
    count: Number(verdict.recordCount),
    formatted: COUNT_FORMAT.format(verdict.recordCount),
  });
  return t(($) => $.page.verify.result.authentic, {
    date,
    employer: verdict.employerName,
    records,
  });
}

/** The answer of the platform, for a code, a package whose files matched (`matched` of them), or a manifest alone. */
function VerdictResult({
  verdict,
  source,
  matched = null,
}: {
  verdict: Verdict;
  source: Source;
  matched?: number | null;
}) {
  const { t } = useTranslation();
  const filesMatched =
    matched === null ? null : (
      <p>{t(($) => $.page.verify.result.filesMatched, { count: matched })}</p>
    );
  switch (verdict.kind) {
    case 'authentic': {
      const kind = KINDS.find((known) => known === verdict.documentKind);
      return (
        <ResultBox title={authenticTitle(t, verdict)} tone="valid">
          {kind !== undefined && (
            <p>
              {t(($) => $.page.verify.result.documentKind, {
                kind: t(($) => $.page.verify.kinds[kind]),
              })}
            </p>
          )}
          <p>
            {source === 'code'
              ? t(($) => $.page.verify.result.authenticCode)
              : source === 'manifest'
                ? t(($) => $.page.verify.result.authenticManifest)
                : t(($) => $.page.verify.result.authenticPackage, { count: matched ?? 0 })}
          </p>
        </ResultBox>
      );
    }
    case 'noMatch':
      return (
        <ResultBox title={t(($) => $.page.verify.result.noMatch)} tone="danger">
          <p>
            {source === 'code'
              ? t(($) => $.page.verify.result.noMatchCode)
              : source === 'manifest'
                ? t(($) => $.page.verify.result.noMatchManifest)
                : t(($) => $.page.verify.result.noMatchPackage)}
          </p>
        </ResultBox>
      );
    case 'tooLarge':
      return (
        <ResultBox title={t(($) => $.page.verify.result.tooLargeTitle)} tone="neutral">
          {filesMatched}
          <p>{t(($) => $.page.verify.result.tooLarge)}</p>
        </ResultBox>
      );
    case 'rateLimited':
      return (
        <ResultBox title={t(($) => $.page.verify.result.rateLimitedTitle)} tone="neutral">
          {filesMatched}
          <p>
            {verdict.seconds === null
              ? t(($) => $.page.verify.result.rateLimitedNoTime)
              : t(($) => $.page.verify.result.rateLimited, { count: verdict.seconds })}
          </p>
        </ResultBox>
      );
    case 'offline':
      return (
        <ResultBox title={t(($) => $.page.verify.result.offlineTitle)} tone="neutral">
          {filesMatched}
          <p>{t(($) => $.page.verify.result.offline)}</p>
        </ResultBox>
      );
    case 'failed':
      return (
        <ResultBox title={t(($) => $.page.verify.result.failedTitle)} tone="neutral">
          {filesMatched}
          <p>{t(($) => $.page.verify.result.failed)}</p>
          {verdict.supportCode !== null && (
            <p className="text-note tabular-nums">
              {t(($) => $.state.error.supportCode, { code: verdict.supportCode })}
            </p>
          )}
        </ResultBox>
      );
  }
}

function findingText(t: Translate, finding: Finding): string {
  const { code, path } = finding;
  return t(($) => $.page.verify.finding[code], { path });
}

function FindingList({ findings }: { findings: readonly Finding[] }) {
  const { t } = useTranslation();
  const listed = findings.slice(0, MAX_LISTED_FINDINGS);
  return (
    <>
      <ul className="list-disc pl-6 break-all">
        {listed.map((finding) => (
          <li key={`${finding.code} ${finding.path}`}>{findingText(t, finding)}</li>
        ))}
      </ul>
      {findings.length > listed.length && (
        <p>{t(($) => $.page.verify.result.more, { count: findings.length - listed.length })}</p>
      )}
    </>
  );
}

function PackageResult({ outcome, source }: { outcome: PackageOutcome; source: Source }) {
  const { t } = useTranslation();
  switch (outcome.kind) {
    case 'verdict':
      return <VerdictResult matched={outcome.matched} source={source} verdict={outcome.verdict} />;
    case 'mismatch': {
      const first = outcome.findings.find((finding) => finding.code !== 'TooLarge');
      return (
        <ResultBox
          title={
            first === undefined
              ? t(($) => $.page.verify.result.noMatch)
              : t(($) => $.page.verify.result.noMatchWith, { path: first.path })
          }
          tone="danger"
        >
          <p>{t(($) => $.page.verify.result.mismatch)}</p>
          <FindingList findings={outcome.findings} />
        </ResultBox>
      );
    }
    case 'notChecked': {
      const first = outcome.findings[0];
      return (
        <ResultBox
          title={
            first === undefined
              ? t(($) => $.page.verify.result.failedTitle)
              : t(($) => $.page.verify.result.notCheckedTitle, { path: first.path })
          }
          tone="neutral"
        >
          <p>{t(($) => $.page.verify.result.notChecked)}</p>
          <FindingList findings={outcome.findings} />
        </ResultBox>
      );
    }
    case 'otherVersion':
      return (
        <ResultBox title={t(($) => $.page.verify.result.otherVersionTitle)} tone="neutral">
          <p>{t(($) => $.page.verify.result.otherVersion)}</p>
        </ResultBox>
      );
    case 'notZip':
      return (
        <ResultBox title={t(($) => $.page.verify.result.notZipTitle)} tone="neutral">
          <p>{t(($) => $.page.verify.result.notZip)}</p>
        </ResultBox>
      );
    case 'noManifest':
      return (
        <ResultBox title={t(($) => $.page.verify.result.noManifestTitle)} tone="neutral">
          <p>{t(($) => $.page.verify.result.noManifest)}</p>
        </ResultBox>
      );
    case 'fileError':
      return (
        <ResultBox title={t(($) => $.page.verify.result.fileErrorTitle)} tone="neutral">
          <p>{t(($) => $.page.verify.result.fileError)}</p>
        </ResultBox>
      );
    case 'unsupported':
      return (
        <ResultBox title={t(($) => $.page.verify.result.unsupportedTitle)} tone="neutral">
          <p>{t(($) => $.page.verify.result.unsupported)}</p>
        </ResultBox>
      );
  }
}

/**
 * "Cómo verificar por tu cuenta" (09 UX-132: "algoritmo documentado y clave pública"): the three checks of `LEEME.txt` a third party can do without
 * this page, and the public keys of the platform. SUPUESTO: a section of this page, with the link to `/.well-known/jwks.json`, until the guide of
 * `docs/verificacion/como-verificar.md` is published (31j).
 */
function HowToVerify() {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3" id={HOW_TO_ID}>
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.verify.howTo.heading)}
      </h2>
      <p>{t(($) => $.page.verify.howTo.intro)}</p>
      <ol className="flex list-decimal flex-col gap-2 pl-6">
        <li>{t(($) => $.page.verify.howTo.files)}</li>
        <li>
          {t(($) => $.page.verify.howTo.signature)}{' '}
          <a className="text-primary underline" href="/.well-known/jwks.json">
            {t(($) => $.page.verify.howTo.keys)}
          </a>
        </li>
        <li>{t(($) => $.page.verify.howTo.chain)}</li>
      </ol>
      <p className="text-note text-muted-foreground">{t(($) => $.page.verify.howTo.privacy)}</p>
    </section>
  );
}
