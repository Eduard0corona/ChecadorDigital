import { renderHook } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { useIdempotencyKey } from './idempotency';

describe('the Idempotency-Key of an operation (07 §1.4)', () => {
  it('keeps the key of the same body, takes a new one for another body, and a new one for the same body once the operation went through', () => {
    const { result } = renderHook(() => useIdempotencyKey());
    const first = result.current({ role: 'HrGeneralist' });

    // The same body sent again after an error or a lost answer: the API repeats its first answer.
    expect(result.current({ role: 'HrGeneralist' })).toBe(first);
    const other = result.current({ role: 'Auditor' });
    expect(other).not.toBe(first);

    // The operation went through: the same body afterwards is another operation.
    result.current.reset();
    const again = result.current({ role: 'Auditor' });
    expect(again).not.toBe(other);
    expect(again).toMatch(/^[0-9a-f-]{36}$/);
  });
});
