// The matchers of jest-dom (toBeInTheDocument, toHaveAccessibleName…) and the cleanup of the DOM after each test.
import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { afterEach } from 'vitest';

afterEach(() => {
  cleanup();
});
