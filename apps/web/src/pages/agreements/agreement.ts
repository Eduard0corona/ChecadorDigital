import {
  agreementsGet,
  getAgreementsGetQueryKey,
  type AgreementSummary,
  type ApiProblem,
  type AgreementView,
  type DocumentSectionState,
} from '@jornada/api-client';
import { queryOptions, useQuery } from '@tanstack/react-query';

/** Where the agreements of the employers are listed (UX-097, "Convenio"). */
export const AGREEMENTS = '/configuracion/convenio';

/** Where a new agreement is created. */
export const NEW_AGREEMENT = `${AGREEMENTS}/nuevo`;

/** Where the administrator reads and accepts the data processing agreement of the tenant (PRV-001). */
export const DPA = `${AGREEMENTS}/contrato-de-encargo`;

/** Where the draft of an agreement is edited and published. */
export const agreementPath = (agreementId: string) =>
  `${AGREEMENTS}/${encodeURIComponent(agreementId)}`;

/** Where the exact text of a published version is read. */
export const versionPath = (agreementId: string, versionId: string) =>
  `${agreementPath(agreementId)}/versiones/${encodeURIComponent(versionId)}`;

/**
 * The permission of every route of the agreements and of the data processing agreement (07: `/agreements` and `/dpa`, "ADM"; `Agreement.Manage` in
 * `AgreementEndpoints` and `DpaEndpoints`), which only the administrator holds.
 */
export const MANAGE_PERMISSION = 'Agreement.Manage';

/**
 * The zone the dates of the versions and of the acceptance of the data processing agreement are shown in. SUPUESTO: the agreement belongs to an
 * employer and not to a work site, and the session carries no zone of its own, so they are shown in the time of Mexico City, the zone the API uses for
 * the date of the workers of an employer (`ListEmployerWorkersAsync`), and the label of the column says so. Never the zone of the device (05 §2.4).
 */
export const REFERENCE_ZONE = 'America/Mexico_City';

/** The longest title of an agreement (`ComplianceDbContext.TitleMaxLength`). */
export const TITLE_MAX = 200;

/** The longest draft (`DocumentTemplate.MaxLength`). */
export const DRAFT_MAX = 200_000;

/**
 * The variable whose value the preview knows: the legal name of the employer (`AgreementRules.LegalNameVariable`, the only one the API fills today). The
 * others are shown by what they are.
 */
export const LEGAL_NAME_VARIABLE = 'razon_social';

/** The state of the agreement of an employer in the list, from what the list of the API says of it. */
export type AgreementState = 'missing' | 'noVersion' | 'draft' | 'inForce' | 'inForceWithDraft';

export function stateOf(agreement: AgreementSummary | undefined): AgreementState {
  if (agreement === undefined) {
    return 'missing';
  }

  if (agreement.versionInForce !== null) {
    return agreement.hasDraft ? 'inForceWithDraft' : 'inForce';
  }

  return agreement.hasDraft ? 'draft' : 'noVersion';
}

/** The states of a published version (`DocumentVersionStatus`) this web names; another one is shown as the API names it. */
export const VERSION_STATUSES = ['Published', 'Superseded', 'Retired'] as const;
export type VersionStatus = (typeof VERSION_STATUSES)[number];

export const isVersionStatus = (value: string): value is VersionStatus =>
  (VERSION_STATUSES as readonly string[]).includes(value);

/** The first 12 hexadecimal digits of a SHA-256: enough to tell two versions apart at a glance; the full one is in its title and on its page. */
export const shortSha = (sha256: string) => sha256.slice(0, 12);

/** A variable of a template (`DocumentTemplate.Variable`): lower case words joined by `_`, between braces. */
const VARIABLE = /\{([a-z][a-z0-9]*(?:_[a-z0-9]+)*)\}/g;

/** The variables a text uses, each once, in the order they first appear. */
export function variablesIn(text: string): string[] {
  return [...new Set([...text.matchAll(VARIABLE)].map((match) => match[1] ?? ''))];
}

/** The variables of a text by what the agreement can do with them: the ones it does not have, and the ones it cannot fill yet (07: 422). */
export function variableProblems(
  text: string,
  variables: readonly { key: string; available: boolean }[],
): { unknown: string[]; unavailable: string[] } {
  const used = variablesIn(text);
  const byKey = new Map(variables.map((variable) => [variable.key, variable.available]));
  return {
    unknown: used.filter((name) => !byKey.has(name)),
    unavailable: used.filter((name) => byKey.get(name) === false),
  };
}

/**
 * The heading of a mandatory section as the API detects it (`DocumentSections`): a heading of level 2 that ends in the anchor of its key. The section
 * counts only once it has text under it (NRM-015 asks for its content), so the editor never writes that text for the person.
 */
export const sectionHeading = (section: Pick<DocumentSectionState, 'key' | 'name'>) =>
  `## ${section.name} {#${section.key}}`;

/** The headings of the sections, each followed by an empty line where its text goes: the start of a new draft. */
export function skeletonOf(sections: readonly Pick<DocumentSectionState, 'key' | 'name'>[]) {
  return sections.map((section) => `${sectionHeading(section)}\n\n`).join('\n');
}

/** A text after an edit, and where the selection goes. */
export interface Edited {
  text: string;
  selectionStart: number;
  selectionEnd: number;
}

/** The text with `insertion` in place of what goes from `start` to `end`, and the cursor after it. */
export function insertAt(text: string, start: number, end: number, insertion: string): Edited {
  const caret = start + insertion.length;
  return {
    text: text.slice(0, start) + insertion + text.slice(end),
    selectionStart: caret,
    selectionEnd: caret,
  };
}

/** A block added at the end of the text, on a line of its own after an empty line, with the cursor on the empty line after it. */
export function appendBlock(text: string, block: string): Edited {
  const trimmed = text.replace(/\s+$/, '');
  const prefix = trimmed.length === 0 ? '' : `${trimmed}\n\n`;
  const next = `${prefix}${block}\n\n`;
  return { text: next, selectionStart: next.length, selectionEnd: next.length };
}

/** The formats the editor offers (UX-097: "títulos, listas, negritas"). */
export type Format = 'heading' | 'list' | 'bold';

/**
 * A format applied where the cursor is: a heading or an item of a list starts the line of the cursor (on a new line when the cursor is in the middle of
 * one), and bold wraps the selection, or leaves the cursor between its marks.
 */
export function applyFormat(text: string, start: number, end: number, format: Format): Edited {
  if (format === 'bold') {
    const selected = text.slice(start, end);
    const wrapped = `**${selected}**`;
    return {
      text: text.slice(0, start) + wrapped + text.slice(end),
      selectionStart: start + 2,
      selectionEnd: start + 2 + selected.length,
    };
  }

  const mark = format === 'heading' ? '## ' : '- ';
  const atLineStart = start === 0 || text[start - 1] === '\n';
  return insertAt(text, start, end, atLineStart ? mark : `\n${mark}`);
}

/** The read of an agreement (07: GET /agreements/{agreementId}), with its draft, its sections, its variables and its versions. */
export const agreementQuery = (agreementId: string) =>
  queryOptions<AgreementView, ApiProblem>({
    queryKey: getAgreementsGetQueryKey(agreementId),
    queryFn: ({ signal }) => agreementsGet(agreementId, { signal }),
  });

/** An agreement read from the API (07: GET /agreements/{agreementId}), with its draft, its sections, its variables and its versions. */
export function useAgreement(agreementId: string) {
  return useQuery(agreementQuery(agreementId));
}

/** What the form of a new agreement leaves to its editor: that it was just created, for the message of the editor. */
export interface CreatedState {
  created: true;
}

export const createdOf = (state: unknown) =>
  typeof state === 'object' && state !== null && (state as { created?: unknown }).created === true;
