import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

// The gateway origin is read when the module loads.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');
vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { scope: 'sse.rules.write', profile: { groups: ['/fabs/munich'] } } }),
}));

const { rulesApi } = await import('@smart-sentinel-eye/shared/api/rules.api');
const { layoutsApi } = await import('@smart-sentinel-eye/shared/api/layouts.api');
const { wallsApi } = await import('@smart-sentinel-eye/shared/api/walls.api');
const { overlaysApi } = await import('@smart-sentinel-eye/shared/api/overlays.api');
const { systemVariablesApi } = await import('@smart-sentinel-eye/shared/api/systemVariables.api');
const { RulesPage } = await import('./RulesPage');

describe('RulesPage - while another filter is being read', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('Says it is loading, not that there are no such rules', async () => {
    const user = userEvent.setup();
    vi.stubGlobal(
      'fetch',
      vi.fn((request: Request) => {
        const { pathname, searchParams } = new URL(request.url);
        if (searchParams.get('state') === 'Active') return new Promise<Response>(() => {});
        return Promise.resolve(jsonResponse(pathname.endsWith('/layouts') ? { chains: [], published: [] } : []));
      }),
    );
    render(
      <Provider store={createApiStore([rulesApi, layoutsApi, wallsApi, overlaysApi, systemVariablesApi])}>
        <RulesPage />
      </Provider>,
    );
    await user.click(screen.getByRole('button', { name: 'Draft' }));
    await screen.findByText('No draft rules.');

    await user.click(screen.getByRole('button', { name: 'Active' }));

    expect(screen.queryByText('No active rules.')).not.toBeInTheDocument();
    expect(screen.getByText('Loading…')).toBeInTheDocument();
  });
});
