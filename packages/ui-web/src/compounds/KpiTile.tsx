import { Check } from 'lucide-react';
import type { ComponentType, ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { cn } from '../lib/cn';

/**
 * The element that carries a tile to its detail: an `<a href>` by default, or the link of the router of the app (in the web, the `Link` of React Router
 * behind a component that takes `href`), so the page changes without loading the app again. ui-web knows no router.
 */
export type KpiTileLink = ComponentType<{
  href: string;
  className?: string;
  'aria-label'?: string;
  children?: ReactNode;
}>;

export interface KpiTileProps {
  /** What the figure counts, translated ("Sin registrar"). */
  label: string;
  /**
   * The figure as the page formats it ("3", "96%", "412/440"); null when it has no value to show (a rate over an empty base): it reads "—" and "sin
   * dato", never 0. A metric without a source is not a tile at all: the page leaves it out.
   */
  value: string | null;
  /**
   * How the figure is said when it differs from how it is shown ("412 de 440" for "412/440", "3 personas" for "3"); the shown value by default. A link
   * does not say it: the name of a link holds its visible text as one phrase (WCAG 2.5.3, so speech input can name it), so a link says the value as it is
   * shown. A group and a filter say it.
   */
  valueText?: string;
  /** What the figure is made of, in words ("2 trabajando · 1 en pausa", 09 UX-050): a line under it, and part of the name. */
  detail?: string;
  /** The variation as text with its arrow ("↑ 2.1 pts", 09 §6.1); never color alone. */
  delta?: string;
  /** What the variation means, in words ("vs. oct", "(empeoró)"): it goes after the delta. */
  trendText?: string;
  /** The detail of the figure with the filter applied (09 UX-070: "cada mosaico abre la pantalla de destino"): the whole tile is the link. */
  href?: string;
  /**
   * Filters a list on the same page instead (09 UX-050: "contadores `KpiTile` que filtran la lista al tocarlos"): the whole tile is a toggle button
   * (`aria-pressed`). Not together with `href`.
   */
  onToggle?: () => void;
  /** Whether the filter of the tile is applied: the tile says "Filtro aplicado" with a check, never color alone. Only with `onToggle`. */
  pressed?: boolean;
  /** The end of the name of the link or the button ("Ver lista"); "Ver detalle" for a link and "Filtrar la lista" for a button by default. */
  actionText?: string;
  /** The link of the router of the app; `<a>` by default. */
  linkComponent?: KpiTileLink;
  className?: string;
}

/**
 * A figure of a board (09 §2.4 `KpiTile`, §6.1): its label, its value with tabular figures, what it is made of and its variation in text, and the link to
 * its detail or the filter of the list of the page. The tile has one complete name for a screen reader, "Sin registrar: 3. Ver lista" (09 UX-070 A11y),
 * which starts with its visible label (WCAG 2.5.3); without a link nor a filter it is a named group with the same words, without the action.
 */
export function KpiTile({
  label,
  value,
  valueText,
  detail,
  delta,
  trendText,
  href,
  onToggle,
  pressed = false,
  actionText,
  linkComponent,
  className,
}: KpiTileProps) {
  const { t } = useTranslation();
  const said =
    value === null ? t(($) => $.kpi.noValue) : href === undefined ? (valueText ?? value) : value;
  const variation = [delta, trendText].filter((part) => part !== undefined && part !== '');
  const extras = [detail, variation.join(' ')].filter(
    (part): part is string => part !== undefined && part !== '',
  );
  const name =
    extras.length === 0
      ? t(($) => $.kpi.name, { label, value: said })
      : t(($) => $.kpi.nameWithVariation, { label, value: said, variation: extras.join(', ') });
  // The spaces between the parts are not drawn (they sit between flex items) but they keep the visible text "Sin registrar 3" a phrase of the name of
  // the link, as WCAG 2.5.3 and axe's label-content-name-mismatch ask; without them the text is "Sin registrar3".
  const content = (
    <>
      <span className="text-label text-muted-foreground">{label}</span>{' '}
      <span className="text-title font-semibold tabular-nums">{value ?? '—'}</span>
      {detail !== undefined && detail !== '' && (
        <>
          {' '}
          <span className="text-note text-muted-foreground tabular-nums">{detail}</span>
        </>
      )}
      {variation.length > 0 && (
        <>
          {' '}
          <span className="text-note text-muted-foreground tabular-nums">
            {variation.join(' ')}
          </span>
        </>
      )}
    </>
  );
  const classes = cn(
    'flex min-h-touch min-w-36 flex-col gap-1 rounded-card border border-border bg-card p-4 text-card-foreground',
    className,
  );

  if (onToggle !== undefined) {
    const applied = t(($) => $.kpi.applied);
    const action = actionText ?? t(($) => $.kpi.filter);
    // The name of the button is its own text: the whole sentence, read only by a screen reader ("Sin registrar: 3 personas. Filtro aplicado. Filtrar la
    // lista", 09 UX-050 A11y), and the drawn parts hidden from it. An aria-label would have to hold the drawn text as one phrase (WCAG 2.5.3, axe's
    // label-content-name-mismatch), and "3 personas, 2 trabajando" does not hold "3 2 trabajando".
    const buttonName = t(($) => $.kpi.link, {
      name: pressed ? t(($) => $.kpi.link, { name, action: applied }) : name,
      action,
    });
    const drawn = (part: string, className: string) => (
      <span aria-hidden="true" className={className}>
        {part}
      </span>
    );
    return (
      <button
        aria-pressed={pressed}
        className={cn(
          classes,
          'relative items-start text-left hover:bg-accent',
          // The applied filter is said in words below; the thicker border only repeats it.
          pressed && 'border-2 border-primary bg-accent',
        )}
        onClick={onToggle}
        type="button"
      >
        <span className="sr-only">{buttonName}</span>
        {drawn(label, 'text-label text-muted-foreground')}
        {drawn(value ?? '—', 'text-title font-semibold tabular-nums')}
        {detail !== undefined &&
          detail !== '' &&
          drawn(detail, 'text-note text-muted-foreground tabular-nums')}
        {variation.length > 0 &&
          drawn(variation.join(' '), 'text-note text-muted-foreground tabular-nums')}
        {pressed && (
          <span
            aria-hidden="true"
            className="flex items-center gap-1 text-note font-semibold text-primary"
          >
            <Check className="size-4" />
            {applied}
          </span>
        )}
      </button>
    );
  }

  if (href === undefined) {
    return (
      <div aria-label={name} className={classes} role="group">
        {content}
      </div>
    );
  }

  const linkName = t(($) => $.kpi.link, { name, action: actionText ?? t(($) => $.kpi.open) });
  const linkClasses = cn(classes, 'hover:bg-accent');
  if (linkComponent !== undefined) {
    const Link = linkComponent;
    return (
      <Link aria-label={linkName} className={linkClasses} href={href}>
        {content}
      </Link>
    );
  }

  return (
    <a aria-label={linkName} className={linkClasses} href={href}>
      {content}
    </a>
  );
}
