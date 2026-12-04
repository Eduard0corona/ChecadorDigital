import { useRef } from 'react';

/**
 * The `Idempotency-Key` of the POSTs that create (07 §1.4: mandatory, a UUID; without it the API answers 428 `IdempotencyKeyRequired`), one per
 * operation: the same body sent again (after an answer that was lost or an error) keeps its key, so the API repeats its first answer instead of doing
 * it twice; another body takes a new key, because the API answers 422 `IdempotencyKeyReused` to a key sent with another body.
 */
export function useIdempotencyKey(): (body: unknown) => string {
  const last = useRef<{ body: string; key: string } | null>(null);
  return (body) => {
    const text = JSON.stringify(body);
    if (last.current?.body !== text) {
      last.current = { body: text, key: crypto.randomUUID() };
    }

    return last.current.key;
  };
}

/** The options of a request of `@jornada/api-client` with its key. */
export function withIdempotencyKey(key: string): RequestInit {
  return { headers: { 'Idempotency-Key': key } };
}
