import { useSyncExternalStore } from 'react';
import { vi } from 'vitest';
import { ALL_21_SCOPES } from './scopes';

// Import this module FIRST in a test file: its `vi.mock` only reaches modules loaded after it.
const listeners = new Set<() => void>();
let current = ALL_21_SCOPES;

/** The signed-in session of a page test. It holds every console scope until a test narrows it, also mid-render. */
export const session = {
  get scope() {
    return current;
  },
  set scope(next: string) {
    current = next;
    listeners.forEach((notify) => notify());
  },
};

const subscribe = (notify: () => void) => {
  listeners.add(notify);
  return () => listeners.delete(notify);
};

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { scope: useSyncExternalStore(subscribe, () => current) } }),
}));
