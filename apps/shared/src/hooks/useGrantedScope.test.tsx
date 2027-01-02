// @vitest-environment jsdom
import { renderHook } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';

// `undefined` simulates `useAuth()` outside an AuthProvider.
let auth: { user?: { scope?: string; profile?: Record<string, unknown> } } | undefined;

vi.mock('react-oidc-context', () => ({ useAuth: () => auth }));

const { useGrantedScope } = await import('./useGrantedScope');

const granted = (scope: string) => renderHook(() => useGrantedScope(scope)).result.current;

describe('useGrantedScope', () => {
  beforeEach(() => {
    auth = undefined;
  });

  it('is true when the session was granted the scope', () => {
    auth = { user: { scope: 'openid sse.layouts.read sse.overlays.read sse.overlays.write' } };

    expect(granted('sse.overlays.write')).toBe(true);
  });

  it('is false when the session only reads', () => {
    auth = { user: { scope: 'openid sse.overlays.read sse.layouts.write' } };

    expect(granted('sse.overlays.write')).toBe(false);
  });

  it('is false with no signed-in user or no AuthProvider', () => {
    expect(granted('sse.overlays.write')).toBe(false);

    auth = { user: undefined };
    expect(granted('sse.overlays.write')).toBe(false);
  });

  it('does not take a scope that merely contains the name', () => {
    auth = { user: { scope: 'sse.overlays.write.extra' } };

    expect(granted('sse.overlays.write')).toBe(false);
  });

  it('follows the session when a renewal takes the scope away', () => {
    auth = { user: { scope: 'openid sse.cameras.write' } };
    const { result, rerender } = renderHook(() => useGrantedScope('sse.cameras.write'));
    expect(result.current).toBe(true);

    auth = { user: { scope: 'openid sse.cameras.read' } };
    rerender();

    expect(result.current).toBe(false);
  });

  it('does not decide by a role', () => {
    auth = {
      user: { scope: 'openid sse.cameras.read', profile: { roles: ['admin'], realm_access: { roles: ['admin'] } } },
    };

    expect(granted('sse.cameras.write')).toBe(false);
  });
});
