import { describe, expect, it } from 'vitest';

import { SHARED_PACKAGE_NAME } from './index';

describe('@jornada/shared', () => {
  it('exposes its package name so the workspace has a real member to typecheck, lint and test', () => {
    expect(SHARED_PACKAGE_NAME).toBe('@jornada/shared');
  });
});
