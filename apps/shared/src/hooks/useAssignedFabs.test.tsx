// @vitest-environment jsdom
import { renderHook } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';

// `undefined` simulates `useAuth()` outside an AuthProvider.
const authValue = vi.hoisted(() => ({ current: undefined as unknown }));

vi.mock('react-oidc-context', () => ({
  useAuth: () => authValue.current,
}));

const { useAssignedFabs } = await import('./useAssignedFabs');

function signedInWith(groups: unknown): void {
  authValue.current = { user: { profile: { groups } } };
}

describe('useAssignedFabs', () => {
  beforeEach(() => {
    authValue.current = undefined;
  });

  it('Answers no fabs when no AuthProvider is mounted', () => {
    authValue.current = undefined;

    const { result } = renderHook(() => useAssignedFabs());

    expect(result.current).toEqual([]);
  });

  it('Reads the fab groups from the ID token, deduplicated and sorted, ignoring other groups', () => {
    signedInWith(['/fabs/munich', '/departments/x', '/fabs/dresden', '/fabs/munich']);

    const { result } = renderHook(() => useAssignedFabs());

    expect(result.current).toEqual(['dresden', 'munich']);
  });

  it('Reads the fab groups from the space-separated string form of the claim', () => {
    signedInWith('/fabs/munich /departments/x /fabs/dresden');

    const { result } = renderHook(() => useAssignedFabs());

    expect(result.current).toEqual(['dresden', 'munich']);
  });
});
