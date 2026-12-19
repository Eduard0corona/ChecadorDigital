/**
 * What a person wrote and could not send because their session ended or asked to confirm their identity (09 §2.5 "Sesión vencida": the draft is
 * kept), for the way to the sign-in and back to the same page (BLK-F1-022 part 22e). Minimal on purpose:
 *
 * - in `sessionStorage`, never `localStorage`: it belongs to this tab of this browser, survives the round trip to the sign-in in it and goes away with
 *   the tab; nothing of it reaches the API, logs or telemetry;
 * - for one user of one tenant (`DraftScope`): another person who signs in on the same tab never reads it, and the shell sweeps it when the session
 *   it finds is someone else's (`sweepDrafts`) or when the person signs out (`clearDrafts`);
 * - short-lived: a draft older than `DRAFT_TTL_MS` is never read again and is removed when found;
 * - written only when a request was refused by a 401 (and while the page still shows that refusal), and taken out as soon as the page reads it back,
 *   when what it holds is sent, or when the person cancels it.
 *
 * SUPUESTO: the free text of a draft (a comment, a justification) may hold personal data; it lives only in this tab and at most `DRAFT_TTL_MS`.
 * PREGUNTA ABIERTA: whether the owner accepts this, or prefers to lose what was written (09 §2.5 asks to keep it).
 */

/** How long a draft is kept: the way to the sign-in and back, with a second factor, takes a few minutes. */
export const DRAFT_TTL_MS = 15 * 60_000;

/** The same lifetime in minutes, for the texts that tell the person how long it is kept. */
export const DRAFT_TTL_MINUTES = DRAFT_TTL_MS / 60_000;

const PREFIX = 'jornada.draft.v1';

/** Whose draft it is: the user of the session in its tenant (07 §3 `SessionResponse`). */
export interface DraftScope {
  tenantId: string;
  userId: string;
}

/** The fields of a form as text, by name: nothing else is kept. */
export type DraftFields = Record<string, string>;

interface Stored {
  savedAt: number;
  fields: DraftFields;
}

/** The key of a draft: by tenant and user (opaque ids), then by what the form is about (ids only, never a name). */
export function draftKey(scope: DraftScope, name: string): string {
  return `${PREFIX}:${scope.tenantId}:${scope.userId}:${name}`;
}

function storage(): Storage | null {
  try {
    return window.sessionStorage;
  } catch {
    // Storage blocked (a policy, a sandbox): no draft, the page works as before.
    return null;
  }
}

/** The stored value, or null when it is not a draft of this version (a text that is not JSON, other shapes). */
function parse(text: string | null): Stored | null {
  if (text === null) {
    return null;
  }

  try {
    const value: unknown = JSON.parse(text);
    if (typeof value !== 'object' || value === null) {
      return null;
    }

    const { savedAt, fields } = value as Record<string, unknown>;
    if (typeof savedAt !== 'number' || typeof fields !== 'object' || fields === null) {
      return null;
    }

    const entries = Object.entries(fields as Record<string, unknown>);
    return entries.every(([, field]) => typeof field === 'string')
      ? { savedAt, fields: Object.fromEntries(entries) as DraftFields }
      : null;
  } catch {
    return null;
  }
}

const expired = (stored: Stored, now: number) =>
  now - stored.savedAt > DRAFT_TTL_MS || stored.savedAt > now;

/** Keeps the draft of a form; false when the browser refused (blocked or full storage). */
export function saveDraft(
  scope: DraftScope,
  name: string,
  fields: DraftFields,
  now: number = Date.now(),
): boolean {
  const store = storage();
  if (store === null) {
    return false;
  }

  try {
    store.setItem(draftKey(scope, name), JSON.stringify({ savedAt: now, fields } satisfies Stored));
    return true;
  } catch {
    return false;
  }
}

/** The draft of a form, if one is kept and still young; an old or broken one is removed and gives null. */
export function readDraft(
  scope: DraftScope,
  name: string,
  now: number = Date.now(),
): DraftFields | null {
  const store = storage();
  if (store === null) {
    return null;
  }

  try {
    const key = draftKey(scope, name);
    const stored = parse(store.getItem(key));
    if (stored === null || expired(stored, now)) {
      store.removeItem(key);
      return null;
    }

    return stored.fields;
  } catch {
    return null;
  }
}

/** Removes the draft of a form: sent, cancelled or read back. */
export function discardDraft(scope: DraftScope, name: string): void {
  try {
    storage()?.removeItem(draftKey(scope, name));
  } catch {
    // Nothing to remove.
  }
}

/** The keys of every draft in this tab. */
function draftKeys(store: Storage): string[] {
  const keys: string[] = [];
  for (let index = 0; index < store.length; index += 1) {
    const key = store.key(index);
    if (key?.startsWith(`${PREFIX}:`) === true) {
      keys.push(key);
    }
  }

  return keys;
}

/** Removes every draft that is not of this person in this tenant, and every one that is too old. */
export function sweepDrafts(scope: DraftScope, now: number = Date.now()): void {
  const store = storage();
  if (store === null) {
    return;
  }

  try {
    const own = `${PREFIX}:${scope.tenantId}:${scope.userId}:`;
    draftKeys(store).forEach((key) => {
      const stored = parse(store.getItem(key));
      if (!key.startsWith(own) || stored === null || expired(stored, now)) {
        store.removeItem(key);
      }
    });
  } catch {
    // Nothing to sweep.
  }
}

/** Removes every draft of this tab: the person signs out. */
export function clearDrafts(): void {
  const store = storage();
  if (store === null) {
    return;
  }

  try {
    draftKeys(store).forEach((key) => {
      store.removeItem(key);
    });
  } catch {
    // Nothing to clear.
  }
}
