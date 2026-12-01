/**
 * Public surface of `@jornada/ui-web` (09 §2.1, §2.4): the components of shadcn/ui (copied into the repo, so an agent reads and adjusts them) and the
 * compounds of the design system, styled with the tokens of `@jornada/tokens` and translated with `@jornada/i18n`.
 */
export { cn } from './lib/cn';
export { Button, buttonVariants, type ButtonProps } from './components/button';
export {
  StatusBadge,
  statusIcons,
  statusLabels,
  type StatusBadgeProps,
  type StatusLabelKey,
} from './compounds/StatusBadge';
export { TimeWithZone, type TimeWithZoneProps } from './compounds/TimeWithZone';
export { EmptyState, type EmptyStateProps } from './compounds/EmptyState';
export { ErrorState, type ErrorStateProps } from './compounds/ErrorState';
