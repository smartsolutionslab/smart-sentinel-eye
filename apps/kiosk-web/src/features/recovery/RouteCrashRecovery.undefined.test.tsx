import { cleanup, render } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi, type MockInstance } from 'vitest';

// A route can throw `undefined`; the router hands that to useRouteError as-is.
vi.mock('react-router-dom', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-router-dom')>()),
  useRouteError: () => undefined,
}));

const { RouteCrashRecovery } = await import('./RouteCrashRecovery');

describe('Route crash recovery', () => {
  let infoSpy: MockInstance<typeof console.info>;

  beforeEach(() => {
    window.sessionStorage.clear();
    infoSpy = vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it('A route that threw undefined is logged as exactly one render-error', () => {
    render(
      <MemoryRouter>
        <RouteCrashRecovery />
      </MemoryRouter>,
    );

    const renderErrors = infoSpy.mock.calls.filter(
      ([tag, event]) =>
        tag === '[resilience]' &&
        (event as { subsystem?: string; transition?: string }).subsystem === 'crash' &&
        (event as { transition?: string }).transition === 'render-error',
    );
    expect(renderErrors).toHaveLength(1);
  });
});
