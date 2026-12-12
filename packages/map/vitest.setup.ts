// The matchers of jest-dom and the cleanup of the DOM after each test. jsdom has no WebGL: the tests replace MapLibre and Terra Draw.
import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { afterEach } from 'vitest';

afterEach(() => {
  cleanup();
});
