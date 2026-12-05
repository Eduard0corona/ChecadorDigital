import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { controlClasses } from './Form';

export interface ScopeDimension {
  key: string;
  /** The name of the dimension, translated ("Razón social", "Centro"). */
  label: string;
  /** Only the options of the scope of the person (RF-REP-011): the API gives them; the bar never offers more. */
  options: { value: string; label: string }[];
}

export interface ScopeFilterBarProps {
  dimensions: ScopeDimension[];
  value: Record<string, string>;
  onChange: (value: Record<string, string>) => void;
}

/** The filters of a list or a report by the dimensions of the organization (09 §2.4, basic): one select per dimension, "Todos" by default. */
export function ScopeFilterBar({ dimensions, value, onChange }: ScopeFilterBarProps) {
  const { t } = useTranslation();
  const prefix = useId();
  return (
    <fieldset className="flex flex-wrap items-end gap-4">
      <legend className="sr-only">{t(($) => $.filters.label)}</legend>
      {dimensions.map((dimension) => (
        <div className="flex flex-col gap-1" key={dimension.key}>
          <label className="text-label font-medium" htmlFor={`${prefix}-${dimension.key}`}>
            {dimension.label}
          </label>
          <select
            className={controlClasses}
            id={`${prefix}-${dimension.key}`}
            onChange={(event) => {
              onChange({ ...value, [dimension.key]: event.target.value });
            }}
            value={value[dimension.key] ?? ''}
          >
            <option value="">{t(($) => $.filters.all)}</option>
            {dimension.options.map((option) => (
              <option key={option.value} value={option.value}>
                {option.label}
              </option>
            ))}
          </select>
        </div>
      ))}
    </fieldset>
  );
}
