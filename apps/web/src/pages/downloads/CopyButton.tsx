import { Button } from '@jornada/ui-web';
import { Copy } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';

/** How long "Copiado" stays next to the button. */
const SHOWN_MS = 4000;

/**
 * Copies a value of the page (a folio, a hash) to the clipboard (UX-113: "folio y hash (botón copiar)"). Its accessible name says what it copies, with
 * its context (09 §8.2), and the result is announced in a polite live region next to it ("Copiado"), which is also visible. A browser that refuses the
 * clipboard says so, and the value stays on the page to select by hand.
 */
export function CopyButton({ value, label }: { value: string; label: string }) {
  const { t } = useTranslation();
  const [result, setResult] = useState<'done' | 'failed' | null>(null);
  useEffect(() => {
    if (result === null) {
      return;
    }

    const timer = setTimeout(() => {
      setResult(null);
    }, SHOWN_MS);
    return () => {
      clearTimeout(timer);
    };
  }, [result]);

  const copy = async () => {
    setResult(null);
    try {
      await navigator.clipboard.writeText(value);
      setResult('done');
    } catch {
      setResult('failed');
    }
  };

  return (
    <span className="inline-flex flex-wrap items-center gap-2">
      <Button
        aria-label={label}
        className="min-h-9 px-2"
        onClick={() => void copy()}
        type="button"
        variant="ghost"
      >
        <Copy aria-hidden="true" />
        {t(($) => $.page.downloads.copy.action)}
      </Button>
      <span
        aria-live="polite"
        className={result === 'failed' ? 'text-note text-status-danger' : 'text-note'}
        role="status"
      >
        {result === 'done' && t(($) => $.page.downloads.copy.done)}
        {result === 'failed' && t(($) => $.page.downloads.copy.failed)}
      </span>
    </span>
  );
}
