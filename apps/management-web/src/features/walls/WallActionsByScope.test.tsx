import { session } from '../../test/consoleSession';
import { allScopesExcept } from '../../test/scopes';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { store } from '../../app/store';

const wall = vi.hoisted(() => ({
  wallIdentifier: 'wall-1',
  version: 0,
  fab: 'munich',
  name: 'Line 3 rotation',
  scenes: ['layout-a', 'layout-b'],
  showing: 'layout-a',
  sceneVersion: 0,
}));

vi.mock('@smart-sentinel-eye/shared/api/walls.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/walls.api')>();
  const answered = { isLoading: false, isFetching: false, error: undefined, refetch: vi.fn() };
  return {
    ...actual,
    useGetWallQuery: () => ({ ...answered, data: wall }),
    useListWallsQuery: () => ({ ...answered, data: [wall] }),
  };
});

// The scene on the wall is the one whose layout is gone.
vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  const chains = [
    {
      layoutIdentifier: 'layout-a',
      fab: 'munich',
      name: 'Press',
      revisions: [{ revisionNumber: 1, state: 'Archived' }],
    },
    {
      layoutIdentifier: 'layout-b',
      fab: 'munich',
      name: 'Furnace',
      revisions: [{ revisionNumber: 1, state: 'Published' }],
    },
  ];
  const data = { chains, published: [] };
  return { ...actual, useListLayoutsQuery: () => ({ data, isLoading: false, isFetching: false, error: undefined }) };
});

const { WallsPage } = await import('./WallsPage');
const { WallDetailPage } = await import('./WallDetailPage');

function renderAt(path: string) {
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/walls" element={<WallsPage />} />
          <Route path="/walls/:wallIdentifier" element={<WallDetailPage />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

describe('Wall actions follow the scopes of the session', () => {
  beforeEach(() => {
    session.scope = allScopesExcept('sse.layouts.write');
  });

  it('lists the walls without offering a new one', () => {
    renderAt('/walls');

    expect(screen.getByRole('heading', { name: 'Line 3 rotation' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'New wall' })).not.toBeInTheDocument();
  });

  it('shows the scenes of a wall without a way to switch them, and does not ask for it', () => {
    renderAt('/walls/wall-1');

    expect(screen.getAllByRole('listitem')).toHaveLength(2);
    expect(screen.getByText(/this layout is no longer published/i)).toBeInTheDocument();
    expect(screen.queryByText(/until you switch/i)).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Next' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Show' })).not.toBeInTheDocument();
  });

  it('offers them with the write scope', () => {
    session.scope = 'sse.layouts.read sse.layouts.write';
    renderAt('/walls');
    expect(screen.getByRole('button', { name: 'New wall' })).toBeInTheDocument();

    renderAt('/walls/wall-1');
    expect(screen.getByRole('button', { name: 'Next' })).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: 'Show' })).toHaveLength(2);
    expect(screen.getByText(/until you switch/i)).toBeInTheDocument();
  });

  it('leaves focus on the heading when the form closes after its button went with the scope', async () => {
    const user = userEvent.setup();
    session.scope = 'sse.layouts.read sse.layouts.write';
    renderAt('/walls');
    await user.click(screen.getByRole('button', { name: 'New wall' }));

    act(() => {
      session.scope = allScopesExcept('sse.layouts.write');
    });
    await user.keyboard('{Escape}');

    expect(screen.getByRole('heading', { level: 1 })).toHaveFocus();
  });
});
