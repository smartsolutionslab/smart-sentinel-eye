import { describe, it, expect, vi } from 'vitest';
import { renderHook } from '@testing-library/react';

// Answers as the server does: the Published list leaves out a reverted or archived layout.
vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  const chains = [
    { layoutIdentifier: 'reverted', name: 'Rolling Mill', revisions: [{ revisionNumber: 1, state: 'Draft' }] },
    { layoutIdentifier: 'archived', name: 'Furnace', revisions: [{ revisionNumber: 1, state: 'Archived' }] },
  ];
  return {
    ...actual,
    useListLayoutsQuery: (state?: string) => ({
      data: state === 'Published' ? { chains: [], published: [] } : { chains, published: [] },
    }),
  };
});

const { useLayoutName } = await import('./useLayoutName');

describe('useLayoutName', () => {
  it.each([
    ['reverted', 'Rolling Mill'],
    ['archived', 'Furnace'],
  ])('Still names a layout after it was %s', (identifier, name) => {
    const { result } = renderHook(() => useLayoutName());

    expect(result.current(identifier)).toBe(name);
  });

  it('Gives back the identifier of a layout no list holds', () => {
    const { result } = renderHook(() => useLayoutName());

    expect(result.current('unknown')).toBe('unknown');
  });
});
