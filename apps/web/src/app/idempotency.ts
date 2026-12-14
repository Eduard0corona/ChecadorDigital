import type { ApiProblem } from '@jornada/api-client';
import { useRef } from 'react';

/** The key of the operation of a form, and how to forget it once that operation went through. */
export interface IdempotencyKeys {
  (body: unknown): string;
  /**
   * Forgets the key once the API did the operation: the same body sent again afterwards is another operation (a role assigned, revoked and assigned
   * again the same day), and with the first key the API would repeat its stored answer for 24 h without doing anything. A form that stays on the page
   * after its operation went through calls it; one that leaves the page needs not.
   */
  reset: () => void;
}

/**
 * The `Idempotency-Key` of the POSTs that create (07 §1.4: mandatory, a UUID; without it the API answers 428 `IdempotencyKeyRequired`), one per
 * operation: the same body sent again (after an answer that was lost or an error) keeps its key, so the API repeats its first answer instead of doing
 * it twice; another body takes a new key, because the API answers 422 `IdempotencyKeyReused` to a key sent with another body.
 */
export function useIdempotencyKey(): IdempotencyKeys {
  const last = useRef<{ body: string; key: string } | null>(null);
  const keyFor = (body: unknown) => {
    const text = JSON.stringify(body);
    if (last.current?.body !== text) {
      last.current = { body: text, key: crypto.randomUUID() };
    }

    return last.current.key;
  };
  return Object.assign(keyFor, {
    reset: () => {
      last.current = null;
    },
  });
}

/** The options of a request of `@jornada/api-client` with its key. */
export function withIdempotencyKey(key: string): RequestInit {
  return { headers: { 'Idempotency-Key': key } };
}

/**
 * Whether the server may have done an operation although the answer says otherwise: no usable answer (the network), or a 5xx (a gateway or a balancer
 * that cut the answer after the API saved it, 502/503/504). Then the same body goes again with the same key, never a new one, and what the operation
 * changed is read again rather than taken as not done. Only a 4xx is an answer of the API that did nothing (or, a 409, that says what happened).
 */
export const mayHaveArrived = (error: ApiProblem) => error.isNetworkError || error.status >= 500;
