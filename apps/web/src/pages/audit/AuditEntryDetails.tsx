import type { AuditEntryView } from '@jornada/api-client';
import { Button } from '@jornada/ui-web';
import { Braces } from 'lucide-react';
import { useId, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { roleLabel } from '../roles/RoleChips';
import {
  actionLabel,
  actorKindLabel,
  entityLabel,
  fieldLabel,
  readChanges,
  reasonLabel,
  valueMembers,
  valueText,
  type AuditChange,
  type AuditFilters,
} from './auditLog';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * The detail of an entry of the log (UX-076: "fila expandible: antes/después en formato legible (etiquetas de campo, no JSON crudo; JSON disponible),
 * IP, dispositivo, motivo"): who, with their id and role, and the mark of an assisted access; what and on what, with their codes; the reason; whether an
 * IP was recorded (the API sends only its salted commitment, never the IP, and no device); the changes field by field, a protected field only as
 * whether it changed; what else the action reached; and the entry as JSON on request. Two buttons narrow the list to the person or to the entity.
 */
export function AuditEntryDetails({
  entry,
  onFilter,
}: {
  entry: AuditEntryView;
  onFilter?: (filters: Partial<AuditFilters>) => void;
}) {
  const { t } = useTranslation();
  const jsonId = useId();
  const [json, setJson] = useState(false);
  const { actor } = entry;
  const changes = readChanges(entry.changes);
  const scope = valueMembers(t, entry.scope);
  return (
    <div className="flex flex-col gap-4">
      <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-[max-content_1fr]">
        <Term label={t(($) => $.page.auditLog.details.seq)}>
          <span className="tabular-nums">{String(entry.seq)}</span>
        </Term>
        <Term label={t(($) => $.page.auditLog.details.occurredAt)}>
          <span className="font-mono text-note">{entry.occurredAt}</span>
        </Term>
        <Term label={t(($) => $.page.auditLog.details.actor)}>
          {actorKindLabel(t, actor.kind)}
          {actor.role !== null && ` · ${roleLabel(t, actor.role)}`}
          {actor.assistedAccess && ` · ${t(($) => $.page.auditLog.assisted)}`}
        </Term>
        {actor.userId !== null && (
          <Term label={t(($) => $.page.auditLog.details.actorId)}>
            <span className="flex flex-col items-start gap-1">
              <span className="font-mono text-note break-all">{actor.userId}</span>
              {onFilter !== undefined && (
                <FilterButton
                  onClick={() => {
                    onFilter({ actor: actor.userId ?? '' });
                  }}
                >
                  {t(($) => $.page.auditLog.details.byActor)}
                </FilterButton>
              )}
            </span>
          </Term>
        )}
        {actor.supportGrantId !== null && (
          <Term label={t(($) => $.page.auditLog.details.supportGrant)}>
            <span className="font-mono text-note break-all">{actor.supportGrantId}</span>
          </Term>
        )}
        <Term label={t(($) => $.page.auditLog.details.action)}>
          {actionLabel(t, entry.action)}{' '}
          <span className="font-mono text-note text-muted-foreground">{entry.action}</span>
        </Term>
        <Term label={t(($) => $.page.auditLog.details.entity)}>
          {entityLabel(t, entry.entityType)}{' '}
          <span className="font-mono text-note text-muted-foreground">{entry.entityType}</span>
        </Term>
        <Term label={t(($) => $.page.auditLog.details.entityId)}>
          <span className="flex flex-col items-start gap-1">
            <span className="font-mono text-note break-all">{entry.entityId}</span>
            {onFilter !== undefined && (
              <FilterButton
                onClick={() => {
                  onFilter({ entityType: entry.entityType, entityId: entry.entityId });
                }}
              >
                {t(($) => $.page.auditLog.details.byEntity)}
              </FilterButton>
            )}
          </span>
        </Term>
        <Term label={t(($) => $.page.auditLog.details.reason)}>
          {entry.reason === null
            ? t(($) => $.page.auditLog.list.noReason)
            : reasonLabel(t, entry.reason)}
        </Term>
        <Term label={t(($) => $.page.auditLog.details.ip)}>
          {entry.ipCommitment === null
            ? t(($) => $.page.auditLog.details.ipNone)
            : t(($) => $.page.auditLog.details.ipProtected)}
        </Term>
        <Term label={t(($) => $.page.auditLog.details.entryHash)}>
          <span className="font-mono text-note break-all">{entry.entryHash}</span>
        </Term>
      </dl>
      <Changes changes={changes} />
      {scope !== null && scope.length > 0 && (
        <section className="flex flex-col gap-2">
          <h3 className="font-semibold">{t(($) => $.page.auditLog.details.scope)}</h3>
          <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-[max-content_1fr]">
            {scope.map((member) => (
              <Term key={member.key} label={member.label}>
                <span className="break-all">{member.text}</span>
              </Term>
            ))}
          </dl>
        </section>
      )}
      <div className="flex flex-col items-start gap-2">
        <Button
          aria-controls={json ? jsonId : undefined}
          aria-expanded={json}
          className="min-h-9 px-3"
          onClick={() => {
            setJson((shown) => !shown);
          }}
          type="button"
          variant="outline"
        >
          <Braces aria-hidden="true" />
          {json
            ? t(($) => $.page.auditLog.details.hideJson)
            : t(($) => $.page.auditLog.details.showJson)}
        </Button>
        {json && (
          <figure aria-labelledby={`${jsonId}-caption`} className="w-full" id={jsonId}>
            <figcaption className="sr-only" id={`${jsonId}-caption`}>
              {t(($) => $.page.auditLog.details.json)}
            </figcaption>
            <pre className="rounded-field border border-border bg-background p-3 font-mono text-note break-all whitespace-pre-wrap">
              {JSON.stringify(entry, null, 2)}
            </pre>
          </figure>
        )}
      </div>
    </div>
  );
}

function Term({ label, children }: { label: string; children: ReactNode }) {
  return (
    <>
      <dt className="font-medium">{label}</dt>
      <dd>{children}</dd>
    </>
  );
}

function FilterButton({ onClick, children }: { onClick: () => void; children: ReactNode }) {
  return (
    <Button className="min-h-9 px-2" onClick={onClick} type="button" variant="ghost">
      {children}
    </Button>
  );
}

/** The changes field by field in a table with headers: the label of each field, and its value before and after in words (an object as a list). */
function Changes({ changes }: { changes: AuditChange[] | null | 'unreadable' }) {
  const { t } = useTranslation();
  return (
    <section className="flex flex-col gap-2">
      <h3 className="font-semibold">{t(($) => $.page.auditLog.details.changes)}</h3>
      {changes === null && <p>{t(($) => $.page.auditLog.details.noChanges)}</p>}
      {changes === 'unreadable' && <p>{t(($) => $.page.auditLog.details.unreadable)}</p>}
      {Array.isArray(changes) && changes.length === 0 && (
        <p>{t(($) => $.page.auditLog.details.noChanges)}</p>
      )}
      {Array.isArray(changes) && changes.length > 0 && (
        <div className="overflow-auto rounded-field border border-border bg-background">
          <table className="w-full border-collapse text-body-dense">
            <caption className="sr-only">
              {t(($) => $.page.auditLog.details.changesCaption)}
            </caption>
            <thead>
              <tr>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.auditLog.details.field)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.auditLog.details.before)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.auditLog.details.after)}
                </th>
              </tr>
            </thead>
            <tbody>
              {changes.map((change) => (
                <tr className="border-t border-border align-top" key={change.field}>
                  <th className="px-3 py-2 text-left font-medium" scope="row">
                    {fieldLabel(t, change.field)}
                  </th>
                  {change.kind === 'plain' ? (
                    <>
                      <td className="px-3 py-2">
                        <Value value={change.before} />
                      </td>
                      <td className="px-3 py-2">
                        <Value value={change.after} />
                      </td>
                    </>
                  ) : (
                    <>
                      <td className="px-3 py-2 text-muted-foreground">
                        {t(($) => $.page.auditLog.details.protected)}
                      </td>
                      <td className="px-3 py-2">{protectedText(t, change.changed)}</td>
                    </>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

function protectedText(t: Translate, changed: boolean): string {
  return changed
    ? t(($) => $.page.auditLog.details.protectedChanged)
    : t(($) => $.page.auditLog.details.protectedUnchanged);
}

/** A value of a change in words; an object (a row of history, an address) as the list of its members with the label of each one. */
function Value({ value }: { value: unknown }) {
  const { t } = useTranslation();
  const members = valueMembers(t, value);
  if (members === null) {
    return <span className="break-all">{valueText(t, value)}</span>;
  }

  return (
    <dl className="grid gap-x-3 gap-y-1 sm:grid-cols-[max-content_1fr]">
      {members.map((member) => (
        <Term key={member.key} label={member.label}>
          <span className="break-all">{member.text}</span>
        </Term>
      ))}
    </dl>
  );
}
