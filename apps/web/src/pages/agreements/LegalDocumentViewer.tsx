import { Button } from '@jornada/ui-web';
import { Download } from 'lucide-react';
import { useCallback, useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { MarkdownView } from './Markdown';

/** How close to the end, in CSS pixels, counts as the end: the rounding of a zoom or of a fractional height never leaves the last pixel out of reach. */
const END_TOLERANCE = 8;

const atEnd = (region: HTMLElement) =>
  region.scrollHeight - region.scrollTop - region.clientHeight <= END_TOLERANCE;

export interface LegalDocumentViewerProps {
  /** The accessible name of the text, which scrolls inside its frame: "Texto del convenio, versión 3". */
  label: string;
  markdown: string;
  /** How many levels the headings of the text go down (`MarkdownView`): one below the heading of the screen that shows it. */
  headingOffset: number;
  /** The version and its date, under the text. */
  version: string;
  /** The download of the exact text: its address, its file name and what the link says. Downloading it counts as reading it (09 UX-003). */
  download: { href: string; fileName: string; label: string };
  /** What the screen says between the text and the buttons (its microcopy). */
  children?: ReactNode;
  /** "Acepto" waits until the person scrolled to the end of the text or downloaded it (`requireScrollToEnd`, 09 UX-003). */
  requireScrollToEnd: boolean;
  /** Why "Acepto" is disabled while the text is not read (09 UX-003, A11y): shown above the buttons and tied to "Acepto" with `aria-describedby`. */
  readFirst: string;
  accept: { label: string; onAccept: () => void; busy: boolean; disabled: boolean };
  decline: { label: string; onDecline: () => void };
}

/**
 * The `LegalDocumentViewer` of 09 (`[M]`, `[WT]`, `[W]`; UX-003): the complete text of a legal document in a frame that scrolls (focusable, so the
 * keyboard scrolls it too), its version, the download of the exact text, and two buttons of the same size, "Acepto" (primary) and the other one (with
 * a border). With `requireScrollToEnd`, "Acepto" is enabled only once the person reached the end of the text or downloaded it; a text that fits in
 * its frame without scrolling is read as soon as it shows. What is accepted, and how, is the caller's: the viewer never accepts by itself, and nothing
 * in it is checked or chosen beforehand.
 */
export function LegalDocumentViewer({
  label,
  markdown,
  headingOffset,
  version,
  download,
  children,
  requireScrollToEnd,
  readFirst,
  accept,
  decline,
}: LegalDocumentViewerProps) {
  const hintId = useId();
  const [read, setRead] = useState(!requireScrollToEnd);
  const region = useRef<HTMLDivElement | null>(null);

  const check = useCallback(() => {
    if (region.current !== null && atEnd(region.current)) {
      setRead(true);
    }
  }, []);

  // Measured as soon as the text is in the page: one that fits without scrolling is already read.
  const measure = useCallback((element: HTMLDivElement | null) => {
    region.current = element;
    if (element !== null && atEnd(element)) {
      setRead(true);
    }
  }, []);

  // A wider window may leave the whole text in view.
  useEffect(() => {
    if (read) {
      return undefined;
    }

    window.addEventListener('resize', check);
    return () => {
      window.removeEventListener('resize', check);
    };
  }, [read, check]);

  return (
    <div className="flex flex-col gap-3">
      <div
        aria-label={label}
        className="max-h-80 overflow-y-auto rounded-card border border-border p-4 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        onScroll={read ? undefined : check}
        ref={measure}
        role="region"
        // A frame that scrolls is reached with the keyboard to scroll it (WCAG 2.1.1; axe scrollable-region-focusable), so it takes the focus.
        // eslint-disable-next-line jsx-a11y/no-noninteractive-tabindex
        tabIndex={0}
      >
        <MarkdownView headingOffset={headingOffset} markdown={markdown} />
      </div>
      <p className="text-note text-muted-foreground">{version}</p>
      <p>
        <a
          className="inline-flex min-h-touch items-center gap-2 text-primary underline underline-offset-4"
          download={download.fileName}
          href={download.href}
          onClick={() => {
            setRead(true);
          }}
        >
          <Download aria-hidden="true" className="size-5" />
          {download.label}
        </a>
      </p>
      {children}
      {!read && (
        <p className="font-medium" id={hintId}>
          {readFirst}
        </p>
      )}
      <div className="grid gap-3 sm:max-w-xl sm:grid-cols-2">
        <Button
          aria-busy={accept.busy}
          aria-describedby={read ? undefined : hintId}
          className="w-full"
          disabled={!read || accept.disabled}
          onClick={accept.onAccept}
        >
          {accept.label}
        </Button>
        <Button className="w-full" onClick={decline.onDecline} variant="outline">
          {decline.label}
        </Button>
      </div>
    </div>
  );
}
