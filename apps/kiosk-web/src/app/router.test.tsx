import { StrictMode } from 'react';
import { cleanup, render, screen } from '@testing-library/react';
import { RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi, type MockInstance } from 'vitest';
import { router } from './router';

vi.mock('../features/cell/CellPage', () => ({
  CellPage: () => {
    throw new Error('cell page exploded');
  },
}));

vi.mock('../features/picker/PickerPage', () => ({
  PickerPage: () => <p>picker</p>,
}));

vi.mock('../features/wall/WallPage', () => ({
  WallPage: () => <p>wall page</p>,
}));

const LAYOUT_PATH = '/layouts/0192f3a4-7b6c-7d8e-9f01-23456789abcd';

interface ResilienceEvent {
  subsystem?: string;
  transition?: string;
  message?: string;
  path?: string;
}

function resilienceTransitions(infoSpy: MockInstance<typeof console.info>): string[] {
  return infoSpy.mock.calls
    .filter(([tag]) => tag === '[resilience]')
    .map(([, event]) => (event as ResilienceEvent).transition ?? '');
}

function crashEvents(infoSpy: MockInstance<typeof console.info>): ResilienceEvent[] {
  return infoSpy.mock.calls
    .filter(([tag]) => tag === '[resilience]')
    .map(([, event]) => event as ResilienceEvent)
    .filter((event) => event.subsystem === 'crash' && event.transition === 'render-error');
}

// Only the router is rendered, never App, so the outer ErrorBoundary cannot
// answer: a recovery screen here can only have come from the route tree.
describe('kiosk router crash containment', () => {
  let infoSpy: MockInstance<typeof console.info>;

  beforeEach(async () => {
    await router.navigate('/oidc/callback', { replace: true });
    window.sessionStorage.clear();
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    infoSpy = vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it('A render error inside a route shows the kiosk recovery screen, not the router error screen', async () => {
    await router.navigate(LAYOUT_PATH);

    render(<RouterProvider router={router} />);

    expect(await screen.findByRole('heading', { name: /recovering/i })).toBeInTheDocument();
    expect(screen.queryByText(/unexpected application error/i)).toBeNull();
    expect(window.sessionStorage.getItem('sse.crash.count')).toBe('1');
  });

  it('A render error inside a route is logged once as a crash naming the error', async () => {
    await router.navigate(LAYOUT_PATH);

    render(<RouterProvider router={router} />);
    await screen.findByRole('heading', { name: /recovering/i });

    const events = crashEvents(infoSpy);
    expect(events).toHaveLength(1);
    expect(events[0]).toEqual(expect.objectContaining({ message: 'cell page exploded' }));
  });

  it('The dev crash trigger throws inside the router and reaches the recovery screen', async () => {
    await router.navigate('/?crash=render');

    render(<RouterProvider router={router} />);

    expect(await screen.findByRole('heading', { name: /recovering/i })).toBeInTheDocument();
  });

  it('An address no route matches shows the recovery screen and logs 404 Not Found', async () => {
    await router.navigate('/no-such-route');

    render(<RouterProvider router={router} />);

    expect(await screen.findByRole('heading', { name: /recovering/i })).toBeInTheDocument();
    const events = crashEvents(infoSpy);
    expect(events).toHaveLength(1);
    expect(events[0]).toEqual(expect.objectContaining({ message: '404 Not Found' }));
  });

  it('A route that renders cleanly shows its page and logs no crash', async () => {
    await router.navigate('/');

    render(<RouterProvider router={router} />);

    expect(await screen.findByText('picker')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: /recovering/i })).toBeNull();
    expect(crashEvents(infoSpy)).toHaveLength(0);
  });

  it('A route crash under StrictMode logs one render-error, before reload-scheduled', async () => {
    await router.navigate(LAYOUT_PATH);

    const { rerender } = render(
      <StrictMode>
        <RouterProvider router={router} />
      </StrictMode>,
    );
    await screen.findByRole('heading', { name: /recovering/i });
    rerender(
      <StrictMode>
        <RouterProvider router={router} />
      </StrictMode>,
    );

    const transitions = resilienceTransitions(infoSpy);
    expect(transitions.filter((transition) => transition === 'render-error')).toHaveLength(1);
    expect(transitions.indexOf('render-error')).toBeLessThan(transitions.indexOf('reload-scheduled'));
  });

  it('An address no route matches logs the requested path apart from the message', async () => {
    await router.navigate('/no-such-route');

    render(<RouterProvider router={router} />);
    await screen.findByRole('heading', { name: /recovering/i });

    const events = crashEvents(infoSpy);
    expect(events).toHaveLength(1);
    expect(events[0]).toEqual(expect.objectContaining({ message: '404 Not Found', path: '/no-such-route' }));
  });

  it('A wall address renders the wall page with no recovery screen and no crash log', async () => {
    await router.navigate('/walls/0192f3a4-7b6c-7d8e-9f01-23456789abcd');

    render(<RouterProvider router={router} />);

    expect(await screen.findByText('wall page')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: /recovering/i })).toBeNull();
    expect(crashEvents(infoSpy)).toHaveLength(0);
  });

  it('The OIDC callback address renders the picker with no recovery screen and no crash log', async () => {
    await router.navigate('/oidc/callback');

    render(<RouterProvider router={router} />);

    expect(await screen.findByText('picker')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: /recovering/i })).toBeNull();
    expect(crashEvents(infoSpy)).toHaveLength(0);
  });
});
