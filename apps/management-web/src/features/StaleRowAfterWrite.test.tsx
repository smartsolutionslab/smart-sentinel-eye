import '../test/consoleSession';
import { act, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ReactElement } from 'react';
import { Provider } from 'react-redux';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';

vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const { apiSlices } = await import('../app/store');
const { createApiStore } = await import('@smart-sentinel-eye/shared/store');
const { systemVariablesApi } = await import('@smart-sentinel-eye/shared/api/systemVariables.api');
const { SystemVariablesPage } = await import('./systemVariables/SystemVariablesPage');
const { RulesPage } = await import('./rules/RulesPage');
const { LayoutsPage } = await import('./layouts/LayoutsPage');
const { OverlaysPage } = await import('./overlays/OverlaysPage');

const createdBy = '22222222-2222-2222-2222-222222222222';
const createdAt = '2026-05-26T10:00:00Z';

const variable = {
  variableIdentifier: '11111111-1111-1111-1111-111111111111',
  version: 3,
  fab: 'munich',
  name: 'oeeLine1',
  type: 'Number',
  state: 'Defined',
  value: null,
  truthyLabel: null,
  falsyLabel: null,
  createdAt,
  createdBy,
};

const rule = {
  ruleIdentifier: '22222222-2222-2222-2222-222222222222',
  version: 3,
  fab: 'munich',
  name: 'oee-rule',
  state: 'Draft',
  triggerSource: 'mes',
  triggerKind: 'stop',
  predicate: 'true',
  action: { kind: 'SetVariableValue', variableName: 'oeeLine1', valueExpression: '1' },
};

const layout = {
  layoutIdentifier: '33333333-3333-3333-3333-333333333333',
  version: 3,
  fab: 'munich',
  name: 'Line-1',
  createdAt,
  createdBy,
  revisions: [
    {
      revisionIdentifier: '44444444-4444-4444-4444-444444444444',
      revisionNumber: 1,
      state: 'Draft',
      gridRows: 1,
      gridCols: 1,
      tiles: [],
      createdAt,
      createdBy,
      publishedAt: null,
      archivedAt: null,
    },
  ],
};

const overlay = {
  overlayIdentifier: '55555555-5555-5555-5555-555555555555',
  version: 3,
  name: 'Readings',
  createdAt,
  createdBy,
  revisions: [
    {
      revisionIdentifier: '66666666-6666-6666-6666-666666666666',
      revisionNumber: 1,
      state: 'Draft',
      elements: [],
      createdAt,
      createdBy,
      publishedAt: null,
      archivedAt: null,
    },
  ],
};

/** The first read of `listPath` is answered; every later one stays in flight. Writes succeed. */
function serve(listPath: string, listing: unknown) {
  let reads = 0;
  const writes: string[] = [];
  vi.stubGlobal(
    'fetch',
    vi.fn((input: Request) => {
      const { pathname } = new URL(input.url);
      if (input.method !== 'GET') {
        writes.push(pathname);
        return Promise.resolve(jsonResponse(4));
      }
      if (pathname.endsWith(listPath)) {
        reads += 1;
        return reads === 1 ? Promise.resolve(jsonResponse(listing)) : new Promise<Response>(() => undefined);
      }
      return Promise.resolve(jsonResponse(pathname.endsWith('/cameras') ? { items: [], count: 0 } : []));
    }),
  );
  return { writes, reads: () => reads };
}

function renderPage(page: ReactElement) {
  const store = createApiStore(apiSlices);
  render(
    <Provider store={store}>
      <MemoryRouter>{page}</MemoryRouter>
    </Provider>,
  );
  return store;
}

/** The write's answer has reached the page and the second read is under way. */
async function writtenAndReReading(server: { reads: () => number }) {
  await waitFor(() => expect(server.reads()).toBe(2));
  await act(() => new Promise<void>((resolve) => setTimeout(resolve, 50)));
}

const button = (name: string) => screen.getByRole('button', { name });

describe('a row whose list has not been read again after a write', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('Takes no second action on a variable', async () => {
    const server = serve('/system-variables', [variable]);
    const user = userEvent.setup();
    renderPage(<SystemVariablesPage />);

    await user.type(await screen.findByRole('textbox', { name: 'New value for oeeLine1' }), '5');
    await user.click(button('Set value'));
    await writtenAndReReading(server);

    expect(button('Archive')).toHaveAttribute('aria-disabled', 'true');
    await user.type(screen.getByRole('textbox', { name: 'New value for oeeLine1' }), '6');
    await user.click(button('Set value'));
    expect(server.writes).toHaveLength(1);
  });

  it('Takes no second action on a rule', async () => {
    const server = serve('/rules', [rule]);
    const user = userEvent.setup();
    renderPage(<RulesPage />);

    await user.click(await screen.findByRole('button', { name: 'Publish' }));
    await writtenAndReReading(server);

    expect(button('Publish')).toHaveAttribute('aria-disabled', 'true');
    await user.click(button('Publish'));
    expect(server.writes).toHaveLength(1);
  });

  it.each([
    ['layout', '/layouts', { chains: [layout], published: [] }, <LayoutsPage key="layouts" />],
    ['overlay', '/overlays', { chains: [overlay], published: [] }, <OverlaysPage key="overlays" />],
  ])('Takes no second action on a %s', async (_noun, listPath, listing, page) => {
    const server = serve(listPath, listing);
    const user = userEvent.setup();
    renderPage(page);

    await user.click(await screen.findByRole('button', { name: 'Publish' }));
    await writtenAndReReading(server);

    expect(button('Publish')).toHaveAttribute('aria-disabled', 'true');
    await user.click(button('Publish'));
    expect(server.writes).toHaveLength(1);
  });

  it('Stays usable while a list is read again with nothing written', async () => {
    const server = serve('/system-variables', [variable]);
    const store = renderPage(<SystemVariablesPage />);
    await screen.findByRole('textbox', { name: 'New value for oeeLine1' });

    store.dispatch(systemVariablesApi.util.invalidateTags([{ type: 'VariableList', id: 'ALL' }]));
    await waitFor(() => expect(server.reads()).toBe(2));

    expect(button('Archive')).toHaveAttribute('aria-disabled', 'false');
  });
});
