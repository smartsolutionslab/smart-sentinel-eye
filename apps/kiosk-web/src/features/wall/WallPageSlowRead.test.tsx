import { act, render, screen } from '@testing-library/react';
import { Provider } from 'react-redux';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import type { LayoutHubCallbacks } from '@smart-sentinel-eye/shared/realtime/layoutHub';

// gateway.ts resolves the API origin at module load, and Node's `Request` rejects a relative URL.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const hubs: LayoutHubCallbacks[] = [];
vi.mock('@smart-sentinel-eye/shared/realtime/layoutHub', () => ({
  createLayoutHubClient: (_config: unknown, callbacks: LayoutHubCallbacks) => {
    hubs.push(callbacks);
    return { start: () => Promise.resolve(), stop: () => Promise.resolve(), state: () => 'Connected' };
  },
}));
vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ isAuthenticated: true, user: { access_token: 'token' } }),
}));
vi.mock('../cell/LayoutGrid', () => ({
  LayoutGrid: ({ layoutIdentifier }: { layoutIdentifier: string }) => <p data-testid="scene">{layoutIdentifier}</p>,
}));

const { store } = await import('../../app/store');
const { WallPage } = await import('./WallPage');

afterEach(() => {
  vi.unstubAllGlobals();
});

it('Shows the scene switched to while its first read was still on the way', async () => {
  const answers: ((response: Response) => void)[] = [];
  vi.stubGlobal(
    'fetch',
    vi.fn(() => new Promise<Response>((resolve) => answers.push(resolve))),
  );
  const answer = (showing: string, sceneVersion: number) =>
    Response.json({
      wall: 'wall-1',
      version: sceneVersion,
      fab: 'munich',
      name: 'Hall 3',
      scenes: ['a', 'b'],
      showing,
      sceneVersion,
    });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={['/walls/wall-1']}>
        <Routes>
          <Route path="/walls/:wallIdentifier" element={<WallPage />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  await vi.waitFor(() => expect(answers).toHaveLength(1));

  // The server answered this read before the switch to b; the connection opens after it.
  act(() => hubs.forEach((hub) => hub.onStateChange?.('connected')));
  await act(async () => answers[0]!(answer('a', 1)));
  await vi.waitFor(() => expect(answers).toHaveLength(2));
  await act(async () => answers[1]!(answer('b', 2)));

  await vi.waitFor(() => expect(screen.getByTestId('scene')).toHaveTextContent('b'));
});
