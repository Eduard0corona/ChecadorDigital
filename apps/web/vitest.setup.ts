// The matchers of jest-dom (toBeInTheDocument, toHaveAccessibleName…) and the cleanup of the DOM after each test, with the storage of the tab: a
// draft kept by one test for the way to the sign-in (app/drafts.ts) is never read back by the next.
import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { afterEach } from 'vitest';

afterEach(() => {
  cleanup();
  window.sessionStorage.clear();
});

// jsdom has <dialog> but not its modal methods: open and close by the attribute (a browser also makes the rest inert and handles Escape, which the
// tests do by dispatching "cancel", as the browser does).
if (!('showModal' in HTMLDialogElement.prototype)) {
  Object.defineProperties(HTMLDialogElement.prototype, {
    showModal: {
      value(this: HTMLDialogElement) {
        this.setAttribute('open', '');
      },
    },
    close: {
      value(this: HTMLDialogElement) {
        this.removeAttribute('open');
        this.dispatchEvent(new Event('close'));
      },
    },
  });
}

// jsdom's Blob (and so its File) has slice() but neither arrayBuffer() nor stream(), which a browser has and the page UX-132 reads a package with
// (BLK-F1-031 part 31f): read it with the FileReader of jsdom, as a browser would give it.
if (!('arrayBuffer' in Blob.prototype)) {
  Object.defineProperty(Blob.prototype, 'arrayBuffer', {
    value(this: Blob) {
      return new Promise<ArrayBuffer>((resolve, reject) => {
        const reader = new FileReader();
        reader.onload = () => {
          resolve(reader.result as ArrayBuffer);
        };
        reader.onerror = () => {
          reject(reader.error ?? new Error('The Blob could not be read.'));
        };
        reader.readAsArrayBuffer(this);
      });
    },
  });
}
