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
export {
  PunchButton,
  punchIcons,
  type PunchAction,
  type PunchButtonProps,
} from './compounds/PunchButton';
export { EmptyState, type EmptyStateProps } from './compounds/EmptyState';
export { ErrorState, type ErrorStateProps } from './compounds/ErrorState';
export { ConfirmDialog, type ConfirmDialogProps } from './compounds/ConfirmDialog';
export {
  ConfirmWithReasonDialog,
  type ConfirmWithReasonDialogProps,
  type ReasonOption,
} from './compounds/ConfirmWithReasonDialog';
export { DataTable, type DataTableProps } from './compounds/DataTable';
export {
  FormErrorSummary,
  FormField,
  controlClasses,
  type FormErrorSummaryProps,
  type FormFieldProps,
} from './compounds/Form';
export {
  PeriodPicker,
  type PeriodGranularity,
  type PeriodPickerProps,
} from './compounds/PeriodPicker';
export {
  ScopeFilterBar,
  type ScopeDimension,
  type ScopeFilterBarProps,
} from './compounds/ScopeFilterBar';
export { KpiTile, type KpiTileLink, type KpiTileProps } from './compounds/KpiTile';
export {
  addDays,
  addMonths,
  formatLocalDate,
  formatMonth,
  isoWeekday,
  localDateOf,
  startOfWeek,
} from './lib/localDate';
export { zodResolver } from './lib/zodResolver';
