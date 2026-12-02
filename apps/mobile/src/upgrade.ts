/**
 * Whether the API refused this version of the app (426, RNF-028): once it does, the app shows only the mandatory update until it is updated. A store
 * for `useSyncExternalStore`.
 */
export interface UpgradeSignal {
  required: () => boolean;
  mark: () => void;
  subscribe: (listener: () => void) => () => void;
}

export function createUpgradeSignal(): UpgradeSignal {
  let required = false;
  const listeners = new Set<() => void>();
  return {
    required: () => required,
    mark: () => {
      if (!required) {
        required = true;
        for (const listener of listeners) {
          listener();
        }
      }
    },
    subscribe: (listener) => {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
  };
}
