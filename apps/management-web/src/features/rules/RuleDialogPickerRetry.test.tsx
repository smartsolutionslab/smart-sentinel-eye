import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';

// gateway.ts resolves the API origin at module load.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { profile: { groups: ['/fabs/munich'] } } }),
}));

const { store } = await import('../../app/store');
const { RuleDialog } = await import('./RuleDialog');

const ui = (open: boolean) => (
  <Provider store={store}>
    <RuleDialog open={open} onOpenChange={vi.fn()} />
  </Provider>
);

describe('RuleDialog - lists that could not be read', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('Reads the walls again when it is opened after they could not be read', async () => {
    const user = userEvent.setup();
    let down = true;
    let wallReads = 0;
    vi.stubGlobal(
      'fetch',
      vi.fn((request: Request) => {
        const walls = request.url.includes('/walls');
        if (walls) wallReads += 1;
        if (down) return Promise.resolve(jsonResponse({ status: 503 }, 503));
        return Promise.resolve(jsonResponse(walls ? [] : { chains: [], published: [] }));
      }),
    );
    const { rerender } = render(ui(false));
    await waitFor(() => expect(wallReads).toBe(1));

    down = false;
    rerender(ui(true));
    await user.click(screen.getByRole('combobox', { name: /action/i }));
    await user.click(await screen.findByRole('option', { name: "Switch a wall's scene" }));

    await waitFor(() => expect(screen.queryByText(/could not load walls/i)).not.toBeInTheDocument());
    expect(wallReads).toBe(2);

    rerender(ui(false));
    rerender(ui(true));
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(wallReads, 'a list that was read is not read again').toBe(2);
  });
});
