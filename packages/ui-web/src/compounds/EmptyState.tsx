import type { LucideIcon } from 'lucide-react';
import type { ReactNode } from 'react';
import { cn } from '../lib/cn';

export interface EmptyStateProps {
  icon: LucideIcon;
  title: string;
  body?: string;
  /** The next action (a Button), 09 §2.5: "acción siguiente". */
  action?: ReactNode;
  className?: string;
}

/** Nothing to show yet, with an icon, why and what to do next (09 §2.4, §2.5 `E-std`). The texts come translated. */
export function EmptyState({ icon: Icon, title, body, action, className }: EmptyStateProps) {
  return (
    <section
      className={cn(
        'flex flex-col items-center gap-3 rounded-card border border-border p-8 text-center',
        className,
      )}
    >
      <Icon aria-hidden="true" className="size-10 text-muted-foreground" />
      <h2 className="text-title font-semibold">{title}</h2>
      {body && <p className="max-w-prose text-body text-muted-foreground">{body}</p>}
      {action}
    </section>
  );
}
