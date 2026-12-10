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
   * How the figure is said when it differs from how it is shown ("412 de 440" for "412/440"); the shown value by default. Only a tile without a link
   * says it: the name of a link holds its visible text (WCAG 2.5.3, so speech input can name it), so a link says the value as it is shown.
   */
  valueText?: string;
  /** The variation as text with its arrow ("↑ 2.1 pts", 09 §6.1); never color alone. */
  delta?: string;
  /** What the variation means, in words ("vs. oct", "(empeoró)"): it goes after the delta. */
  trendText?: string;
  /** The detail of the figure with the filter applied (09 UX-070: "cada mosaico abre la pantalla de destino"): the whole tile is the link. */
  href?: string;
  /** The end of the name of the link ("Ver lista"); "Ver detalle" by default. */
  actionText?: string;
  /** The link of the router of the app; `<a>` by default. */
  linkComponent?: KpiTileLink;
  className?: string;
}

/**
 * A figure of a board (09 §2.4 `KpiTile`, §6.1): its label, its value with tabular figures, its variation in text, and the link to its detail. The tile
 * has one complete name for a screen reader, "Sin registrar: 3. Ver lista" (09 UX-070 A11y), which starts with its visible label (WCAG 2.5.3); without a
 * link it is a named group with the same words, without the action.
 */
export function KpiTile({
  label,
  value,
  valueText,
  delta,
  trendText,
  href,
  actionText,
  linkComponent,
  className,
}: KpiTileProps) {
  const { t } = useTranslation();
  const said =
    value === null ? t(($) => $.kpi.noValue) : href === undefined ? (valueText ?? value) : value;
  const variation = [delta, trendText].filter((part) => part !== undefined && part !== '');
  const name =
    variation.length === 0
      ? t(($) => $.kpi.name, { label, value: said })
      : t(($) => $.kpi.nameWithVariation, { label, value: said, variation: variation.join(' ') });
  // The spaces between the parts are not drawn (they sit between flex items) but they keep the visible text "Sin registrar 3" a phrase of the name of
  // the link, as WCAG 2.5.3 and axe's label-content-name-mismatch ask; without them the text is "Sin registrar3".
  const content = (
    <>
      <span className="text-label text-muted-foreground">{label}</span>{' '}
      <span className="text-title font-semibold tabular-nums">{value ?? '—'}</span>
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
