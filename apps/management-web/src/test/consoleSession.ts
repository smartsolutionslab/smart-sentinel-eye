import { vi } from 'vitest';
import { ALL_21_SCOPES } from './scopes';

// Import this module FIRST in a test file: its `vi.mock` only reaches modules loaded after it.
/** The signed-in session of a page test. It holds every console scope until a test narrows it. */
export const session = { scope: ALL_21_SCOPES };

vi.mock('react-oidc-context', () => ({ useAuth: () => ({ user: { scope: session.scope } }) }));
