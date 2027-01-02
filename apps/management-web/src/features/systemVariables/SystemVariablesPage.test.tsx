import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, render, screen, within, fireEvent } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { store } from '../../app/store';
import { CONFLICT_FALLBACK } from '@smart-sentinel-eye/shared/api/problemDetail';
import type { Variable } from '@smart-sentinel-eye/shared/api/systemVariables.api';

/** An RTK Query error in the shape the gateway's RFC-7807 body arrives in. */
function refusal(status: number, title: string, detail?: string) {
  return { status, data: { title, status, ...(detail === undefined ? {} : { detail }) } };
}

// A single-fab operator is never asked which fab (ADR-0114), so the default
// keeps the existing cases reading as they did; the multi-fab case overrides it.
const assignedGroups = { current: ['/fabs/munich'] as string[] };

// Spec 036: hoisted so the archive confirmation's assertions can read it. It
// was an inline anonymous mock, which satisfied the hook and could not be
// asserted on.
const archiveMock = vi.hoisted(() => vi.fn(async () => ({ data: 'noop' })));

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { scope: 'sse.variables.write', profile: { groups: assignedGroups.current } } }),
}));

const listMock = vi.fn();
const setValueMock = vi.fn(async () => ({ data: 'noop' }) as unknown);
let setValueState: { isLoading: boolean; error?: unknown } = { isLoading: false };
const defineMock = vi.fn(async () => ({ data: 'noop' }));
// Spec 273 (#2632) — mutable, mirroring `setValueState` above. The archive
// mutation's *state* is what S2's `unavailable`/guard tests below need to
// flip per test; the fixed-literal `{ isLoading: false }` this used to return
// gave no test a way to put the row mid-archive.
let archiveMutationState: { isLoading: boolean } = { isLoading: false };

vi.mock('@smart-sentinel-eye/shared/api/systemVariables.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/systemVariables.api')>();
  return {
    ...actual,
    useListVariablesQuery: (...args: unknown[]) => listMock(...args),
    useSetVariableValueMutation: () => [setValueMock, setValueState],
    useDefineVariableMutation: () => [defineMock, { isLoading: false, error: undefined, reset: vi.fn() }],
    useArchiveVariableMutation: () => [archiveMock, archiveMutationState],
  };
});

const { SystemVariablesPage } = await import('./SystemVariablesPage');

function variable(overrides: Partial<Variable> = {}): Variable {
  return {
    variableIdentifier: '11111111-1111-1111-1111-111111111111',
    version: 0,
    fab: 'munich',
    name: 'oeeLine1',
    type: 'Number',
    state: 'Defined',
    value: null,
    truthyLabel: null,
    falsyLabel: null,
    createdAt: '2026-05-27T10:00:00Z',
    createdBy: '22222222-2222-2222-2222-222222222222',
    ...overrides,
  };
}

function renderPage() {
  return render(
    <Provider store={store}>
      <SystemVariablesPage />
    </Provider>,
  );
}

describe('SystemVariablesPage', () => {
  beforeEach(() => {
    setValueState = { isLoading: false };
    archiveMutationState = { isLoading: false };
    setValueMock.mockImplementation(async () => ({ data: 'noop' }) as unknown);
    listMock.mockReset();
    setValueMock.mockClear();
  });

  it('Shows an empty-state message when there are no variables', () => {
    listMock.mockReturnValue({
      data: [],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();
    expect(screen.getByText(/no system variables to show/i)).toBeInTheDocument();
  });

  it('Says which variable each row control acts on', () => {
    listMock.mockReturnValue({
      data: [
        variable(),
        variable({ variableIdentifier: '33333333-3333-3333-3333-333333333333', name: 'oeeLine2', fab: 'berlin' }),
      ],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();

    expect(screen.getByRole('textbox', { name: 'New value for oeeLine2' })).toBeInTheDocument();
    for (const name of ['Set value', 'Archive']) {
      const [first, second] = screen.getAllByRole('button', { name });
      expect(first).toHaveAccessibleDescription(/oeeLine1.*munich/);
      expect(second).toHaveAccessibleDescription(/oeeLine2.*berlin/);
    }
  });

  it('Groups the state filters under the name Filter by state', () => {
    listMock.mockReturnValue({
      data: [],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();

    const group = screen.getByRole('group', { name: 'Filter by state' });
    expect(
      within(group)
        .getAllByRole('button')
        .map((button) => button.textContent),
    ).toEqual(['All', 'Defined', 'Archived']);
  });

  it('Renders one row per variable with type, state and current value', () => {
    listMock.mockReturnValue({
      data: [variable({ value: '82.4' })],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();
    expect(screen.getByRole('heading', { name: 'oeeLine1' })).toBeInTheDocument();
    expect(screen.getByText(/82\.4/)).toBeInTheDocument();
  });

  it('Renders the unset placeholder when value is null', () => {
    listMock.mockReturnValue({
      data: [variable()],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();
    expect(screen.getByText(/\(unset\)/)).toBeInTheDocument();
  });

  it('Submitting a new value calls setVariableValue with the typed string', async () => {
    const user = userEvent.setup();
    listMock.mockReturnValue({
      data: [variable()],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();
    const input = screen.getByPlaceholderText(/new value/i);
    await user.type(input, '99.5');
    await user.click(screen.getByRole('button', { name: /set value/i }));

    // The row's own fab travels with the write: a name is unique per fab, so
    // a multi-fab operator's edit is otherwise ambiguous (spec 014).
    expect(setValueMock).toHaveBeenCalledWith({
      name: 'oeeLine1',
      value: '99.5',
      version: 0,
      fabId: 'munich',
    });
  });

  // The page used to clear the pending edit unconditionally, so a rejected
  // write looked exactly like a successful one: the typed value vanished and
  // the old one came back with no explanation. On a conflict that loses the
  // operator's work twice — once to the other writer, once to the UI.
  it('Keeps the typed value when the write is rejected', async () => {
    const user = userEvent.setup();
    setValueMock.mockImplementation(async () => ({ error: { status: 409, data: {} } }) as unknown);
    listMock.mockReturnValue({
      data: [variable()],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();
    const input = screen.getByPlaceholderText(/new value/i);
    await user.type(input, '99.5');
    await user.click(screen.getByRole('button', { name: /set value/i }));

    expect(input).toHaveValue('99.5');
  });

  it('Keeps what was typed while the previous value was still being saved', async () => {
    let finishSaving: (result: unknown) => void = () => undefined;
    setValueMock.mockImplementation(() => new Promise((resolve) => (finishSaving = resolve)));
    listMock.mockReturnValue({ data: [variable()], isLoading: false, error: undefined, refetch: vi.fn() });
    renderPage();
    const input = screen.getByRole('textbox');
    fireEvent.change(input, { target: { value: '1' } });
    fireEvent.click(screen.getByRole('button', { name: /set value/i }));

    fireEvent.change(input, { target: { value: '12' } });
    await act(async () => finishSaving({ data: 'noop' }));

    expect(input).toHaveValue('12');
  });

  it('Surfaces a rejected write instead of swallowing it', async () => {
    setValueState = {
      isLoading: false,
      error: { status: 409, data: { detail: 'Variable moved on. Re-read it and reapply the change.' } },
    };
    listMock.mockReturnValue({
      data: [variable()],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();

    expect(screen.getByRole('alert')).toHaveTextContent(/re-read it and reapply/i);
  });

  // Never "Try again": retrying replays the same stale intent over whoever
  // wrote in between, which is the overwrite this work removes.
  it('Offers Reload rather than a retry on a conflict', async () => {
    setValueState = { isLoading: false, error: { status: 409, data: { detail: 'Conflict.' } } };
    listMock.mockReturnValue({
      data: [variable()],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();

    expect(screen.getByRole('button', { name: /reload/i })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /try again/i })).not.toBeInTheDocument();
  });

  it('Shows a retry control when the list query fails', async () => {
    const user = userEvent.setup();
    const refetch = vi.fn();
    listMock.mockReturnValue({
      data: undefined,
      isLoading: false,
      isFetching: false,
      error: { status: 500 },
      refetch,
    });

    renderPage();
    await user.click(screen.getByRole('button', { name: /retry/i }));
    expect(refetch).toHaveBeenCalledOnce();
  });

  // Two fabs may hold one name (spec 014). The edit buffer used to be keyed on
  // the name, so typing into one row appeared in the other and submitted
  // against the wrong fab.
  it('Keeps each fab edit buffer separate when two fabs share a variable name', async () => {
    const user = userEvent.setup();
    listMock.mockReturnValue({
      data: [
        variable({ variableIdentifier: 'aaaaaaaa-0000-0000-0000-000000000001', fab: 'munich' }),
        variable({ variableIdentifier: 'bbbbbbbb-0000-0000-0000-000000000002', fab: 'dresden' }),
      ],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();
    const inputs = screen.getAllByPlaceholderText(/new value/i);
    await user.type(inputs[0]!, '11');

    expect(inputs[0]).toHaveValue('11');
    expect(inputs[1]).toHaveValue('');

    await user.click(screen.getAllByRole('button', { name: /set value/i })[0]!);
    expect(setValueMock).toHaveBeenCalledWith({
      name: 'oeeLine1',
      value: '11',
      version: 0,
      fabId: 'munich',
    });
  });
});

/**
 * Spec 231 (#2433) US1 — new behaviour, RED. `SystemVariablesPage` passes a
 * plain fallback string to `problemDetail` instead of
 * `isStaleConflict(mutationError) ? CONFLICT_FALLBACK : 'Could not apply that
 * change.'`, the pattern OverlaysPage.tsx and RulesPage.tsx already use.
 */
describe('SystemVariablesPage — the stale-conflict fallback (spec 231 US1)', () => {
  beforeEach(() => {
    setValueState = { isLoading: false };
    listMock.mockReset();
    listMock.mockReturnValue({
      data: [variable()],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });
  });

  it('Shows the conflict fallback, not the generic sentence, for a stale refusal without a detail', () => {
    setValueState = { isLoading: false, error: refusal(409, 'VARIABLE_STALE') };
    renderPage();

    const alert = screen.getByRole('alert');
    expect(alert).toHaveTextContent(CONFLICT_FALLBACK);
    expect(alert).not.toHaveTextContent('Could not apply that change.');
    expect(screen.getByRole('button', { name: /reload/i })).toBeInTheDocument();
  });

  it('Keeps the generic fallback and offers no Reload for a 400 without a detail', () => {
    setValueState = { isLoading: false, error: refusal(400, 'VARIABLE_NAME_INVALID') };
    renderPage();

    const alert = screen.getByRole('alert');
    expect(alert).toHaveTextContent('Could not apply that change.');
    expect(alert).not.toHaveTextContent(/someone else/i);
    expect(screen.queryByRole('button', { name: /reload/i })).not.toBeInTheDocument();
  });

  /**
   * Spec 298 (issue #2693) US1 — new behaviour, RED (ADR-0139/0144). The
   * refusal box still paints the call-site alpha blend
   * (`bg-accent-fault/10`), not the opaque `FaultNotice` tint.
   */
  it('Shows a refused change on the shared fault notice, not call-site alpha', () => {
    setValueState = { isLoading: false, error: refusal(409, 'VARIABLE_NAME_TAKEN') };
    renderPage();

    const alert = screen.getByRole('alert');
    expect(alert).toHaveClass('bg-accent-fault-subtle', 'border-accent-fault-border', 'text-accent-fault');
    expect([...alert.classList].some((c) => /\/\d+$/.test(c))).toBe(false);
  });
});

/** Spec 036 — the confirmation. */
describe('SystemVariablesPage — archive confirmation', () => {
  function showing() {
    listMock.mockReturnValue({
      data: [variable()],
      isLoading: false,
      isError: false,
      refetch: vi.fn(),
    });
  }

  async function openConfirmation(user: ReturnType<typeof userEvent.setup>) {
    await user.click(screen.getByRole('button', { name: /^archive$/i }));
    return screen.getByRole('alertdialog');
  }

  beforeEach(() => {
    archiveMock.mockClear();
  });

  /** T012 / FR-002 — asserted as a call count, not as the dialog closing. */
  it('Archives nothing when the confirmation is dismissed', async () => {
    const user = userEvent.setup();
    showing();
    renderPage();

    const confirmation = await openConfirmation(user);
    await user.click(within(confirmation).getByRole('button', { name: /cancel/i }));

    expect(archiveMock).not.toHaveBeenCalled();
  });

  it('Archives once confirmed', async () => {
    const user = userEvent.setup();
    showing();
    renderPage();

    const confirmation = await openConfirmation(user);
    expect(archiveMock).not.toHaveBeenCalled();

    await user.click(within(confirmation).getByRole('button', { name: /^archive$/i }));

    expect(archiveMock).toHaveBeenCalledTimes(1);
  });

  /**
   * T013 / FR-006. Both halves matter and neither is visible from the page:
   * the value disappearing is immediate, and the refusal is what anything
   * trying to set it will hit from then on.
   */
  it('Names the variable and says its value is cleared and can never be replaced', async () => {
    const user = userEvent.setup();
    showing();
    renderPage();

    const confirmation = await openConfirmation(user);

    expect(confirmation).toHaveTextContent('oeeLine1');
    expect(confirmation).toHaveTextContent(/cleared/i);
    expect(confirmation).toHaveTextContent(/never be given another/i);
    expect(confirmation).not.toHaveTextContent(/are you sure/i);
  });
});

// #2015. Archived variables no longer come back by default, so the page has to
// ask the server for each tab rather than filter a full fetch in the browser.
// Without these the tabs could silently show nothing and every existing test
// would still pass: they mock the query hook and ignore what it is called with.
describe('SystemVariablesPage — the state filter is asked of the server', () => {
  beforeEach(() => {
    listMock.mockReset();
    listMock.mockReturnValue({
      data: [variable()],
      isLoading: false,
      isFetching: false,
      isError: false,
      refetch: vi.fn(),
    });
  });

  // Names the state rather than leaning on the server's default. Both would
  // show the same rows today, because Defined and Archived are the only two
  // states; a third would make the tab and its request disagree in silence.
  it('Asks for the Defined state, which excludes archived variables', () => {
    renderPage();

    // Spec 317 (#2751): SystemVariablesPage now passes
    // `{ refetchOnFocus: true }` as a second argument on every call —
    // `expect.anything()` tolerates it without this test caring what it is.
    expect(listMock).toHaveBeenCalledWith({ state: 'Defined' }, expect.anything());
  });

  it('Asks for archived variables only when the Archived tab is chosen', async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole('button', { name: /^archived$/i }));

    // Spec 317 (#2751): see the comment on the first `toHaveBeenCalledWith` above.
    expect(listMock).toHaveBeenLastCalledWith({ state: 'Archived' }, expect.anything());
  });

  it('Widens the listing rather than filtering one when All is chosen', async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole('button', { name: /^all$/i }));

    // Spec 317 (#2751): see the comment on the first `toHaveBeenCalledWith` above.
    expect(listMock).toHaveBeenLastCalledWith({ includeArchived: true }, expect.anything());
  });
});

/**
 * Spec 273 (#2632) / ADR-0151 — S1, new behaviour, RED. `SystemVariablesPage`
 * still passes native `disabled={inProgress || editValue === undefined ||
 * editValue === ''}` to Set value (`:167`), which drops keyboard focus to
 * `<body>` the instant the button natively disables — jsdom cannot observe
 * that half (`e2e/in-flight-focus.spec.ts` does), but the markup half
 * (`aria-disabled`, not native `disabled`) is observable here, mirroring
 * `RegisterCameraDialog.test.tsx`'s own pair of assertions for the same
 * ADR-0151 shape. The guard case is a **green pin**: native `disabled`
 * already blocks the click today, with no guard code involved yet.
 */
describe('SystemVariablesPage — Set value keeps focus while unavailable (spec 273 S1)', () => {
  beforeEach(() => {
    listMock.mockReset();
    listMock.mockReturnValue({
      data: [variable()],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });
    setValueMock.mockClear();
  });

  it('Announces Set value as unavailable with aria-disabled, not native disabled, while saving', async () => {
    const user = userEvent.setup();
    setValueState = { isLoading: true };
    renderPage();

    const input = screen.getByPlaceholderText(/new value/i);
    await user.type(input, '1');

    const setValue = screen.getByRole('button', { name: /^set value$/i });
    expect(setValue).toHaveAttribute('aria-disabled', 'true');
    expect(setValue).not.toHaveAttribute('disabled');
  });

  it('Announces Set value as unavailable with aria-disabled when no value has been typed yet', () => {
    renderPage();

    const setValue = screen.getByRole('button', { name: /^set value$/i });
    expect(setValue).toHaveAttribute('aria-disabled', 'true');
    expect(setValue).not.toHaveAttribute('disabled');
  });

  it('Sends no second Set value request while saving', async () => {
    const user = userEvent.setup();
    setValueState = { isLoading: true };
    renderPage();

    // A real pending value, typed first: without it the pre-existing
    // `raw === undefined || raw === ''` check refuses the call on its own,
    // and this test could not tell the `saving` guard apart from that check.
    const input = screen.getByPlaceholderText(/new value/i);
    await user.type(input, 'new-value');

    fireEvent.click(screen.getByRole('button', { name: /^set value$/i }));

    expect(setValueMock).not.toHaveBeenCalled();
  });
});

/**
 * Spec 273 (#2632) / ADR-0151 — S2, new behaviour, RED. Archive (`:174`)
 * still passes native `disabled={inProgress || archiving}`, the focus-return
 * shape (`ConfirmDialog`'s `onCloseAutoFocus` refocuses this button once the
 * archive is in flight and it has already natively disabled). The guard case
 * is a **green pin**: native `disabled` already blocks the click today.
 */
describe('SystemVariablesPage — Archive keeps focus on the opener while archiving (spec 273 S2)', () => {
  beforeEach(() => {
    listMock.mockReset();
    listMock.mockReturnValue({
      data: [variable()],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });
    archiveMock.mockClear();
  });

  it('Announces Archive as unavailable with aria-disabled, not native disabled, while archiving', () => {
    archiveMutationState = { isLoading: true };
    renderPage();

    const archiveButton = screen.getByRole('button', { name: /^archive$/i });
    expect(archiveButton).toHaveAttribute('aria-disabled', 'true');
    expect(archiveButton).not.toHaveAttribute('disabled');
  });

  it('Opens no second confirmation while archiving', () => {
    archiveMutationState = { isLoading: true };
    renderPage();

    fireEvent.click(screen.getByRole('button', { name: /^archive$/i }));

    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
  });
});

/**
 * Spec 310 (#2725) T004, plan.md §5 row 4. Three consecutive 403 refreshes of
 * the variables list must drop the stale rows — the page renders exactly as
 * a first-load refusal does (FR-004). RED today: `SystemVariablesPage.tsx`
 * wires no revocation fallback, so `data` keeps the last successful page
 * regardless of how many 403s accumulate.
 */
describe('SystemVariablesPage — revocation fallback, three consecutive 403s (spec 310 #2725)', () => {
  beforeEach(() => {
    listMock.mockReset();
    // Independent of the mutation describes above — reset explicitly rather
    // than rely on execution order.
    setValueState = { isLoading: false };
    archiveMutationState = { isLoading: false };
  });

  function forbiddenRefresh(requestId: string) {
    return {
      data: [variable()],
      // A repeated failure of the SAME argument set keeps RTK Query's own
      // cache entry's `data` (what `currentData` exposes) — only a successful
      // response for a *different* arg set evicting it clears it, never a
      // rejected refetch of the one that produced it.
      currentData: [variable()],
      isLoading: false,
      isFetching: false,
      error: { status: 403 },
      requestId,
      refetch: vi.fn(),
    };
  }

  it('Keeps the stale rows after only two consecutive 403s', () => {
    listMock.mockReturnValue(forbiddenRefresh('variables-r1'));
    const { rerender } = renderPage();

    listMock.mockReturnValue(forbiddenRefresh('variables-r2'));
    rerender(
      <Provider store={store}>
        <SystemVariablesPage />
      </Provider>,
    );

    expect(screen.getByText('oeeLine1')).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent(/could not load variables/i);
  });

  it('Shows no stale row and the existing failure banner, exactly as a first-load refusal, after a third consecutive 403', () => {
    listMock.mockReturnValue(forbiddenRefresh('variables-r1'));
    const { rerender, container } = renderPage();

    listMock.mockReturnValue(forbiddenRefresh('variables-r2'));
    rerender(
      <Provider store={store}>
        <SystemVariablesPage />
      </Provider>,
    );

    listMock.mockReturnValue(forbiddenRefresh('variables-r3'));
    rerender(
      <Provider store={store}>
        <SystemVariablesPage />
      </Provider>,
    );

    expect(screen.queryByText('oeeLine1')).toBeNull();
    expect(screen.getByRole('alert')).toHaveTextContent(/could not load variables/i);

    // FR-004: byte-for-byte the same render as a first-load failure.
    listMock.mockReturnValue({
      data: undefined,
      isLoading: false,
      isFetching: false,
      error: { status: 500 },
      refetch: vi.fn(),
    });
    const { container: firstLoadRefusal } = renderPage();

    expect(container.innerHTML).toBe(firstLoadRefusal.innerHTML);
  });

  /**
   * Phase 6 finding S1. `SystemVariablesPage` passed `fetched`
   * (`useListVariablesQuery`'s raw `data`) straight through once `refused` was
   * false, with no regard for `error`. RTK Query's `data` falls back to
   * `lastResult?.data` whenever the *current* argument set's request has not
   * succeeded — so once the operator switches the state filter (Defined /
   * Archived / All), the fallback resets to `false` for the new subject
   * (FR-003), and if the new argument set's first request then 403s, this bug
   * rendered the OLD filter's rows instead of nothing. `currentData` is
   * `undefined` here because the new argument set has never once succeeded.
   */
  it("Does not show a previous filter's stale rows when the new filter's own request is refused", async () => {
    const user = userEvent.setup();
    listMock.mockReturnValue(forbiddenRefresh('variables-leak-r1'));
    const { rerender } = renderPage();

    listMock.mockReturnValue(forbiddenRefresh('variables-leak-r2'));
    rerender(
      <Provider store={store}>
        <SystemVariablesPage />
      </Provider>,
    );

    listMock.mockReturnValue(forbiddenRefresh('variables-leak-r3'));
    rerender(
      <Provider store={store}>
        <SystemVariablesPage />
      </Provider>,
    );

    expect(screen.queryByText('oeeLine1')).toBeNull();

    // The operator switches the state filter **for real** — clicking the
    // Archived tab, not a prop change, so `useRevocationFallback`'s own
    // subject (`JSON.stringify(variablesArgs)`, keyed off this page's actual
    // `filter` state) changes for real and resets its strike count (FR-003).
    // The new argument set's first request 403s — `data` (fetched) still
    // carries the OLD filter's row via RTK's `lastResult` fallback, but
    // `currentData` is undefined because this new argument set has never
    // succeeded.
    listMock.mockReturnValue({
      data: [variable()],
      currentData: undefined,
      isLoading: false,
      isFetching: false,
      error: { status: 403 },
      requestId: 'variables-leak-new-filter-1',
      refetch: vi.fn(),
    });

    await user.click(screen.getByRole('button', { name: 'Archived' }));

    // Spec 317 (#2751): see the comment on the first `toHaveBeenCalledWith` above.
    await vi.waitFor(() =>
      expect(listMock).toHaveBeenLastCalledWith(expect.objectContaining({ state: 'Archived' }), expect.anything()),
    );

    expect(screen.queryByText('oeeLine1')).toBeNull();
    expect(screen.getByRole('alert')).toHaveTextContent(/could not load variables/i);
  });
});

/**
 * Spec 427 (issue #2668) US3, R10, phase 4a RED: the state filters are ToggleChips, so the current
 * filter is announced as pressed and the pressed state moves when another is chosen. Today the
 * filters are raw buttons with no aria-pressed, so no button is ever pressed. This page opens on
 * Defined, not All (the server is asked for the Defined state by default).
 */
describe('SystemVariablesPage — the state filters announce which one is on (spec 427 R10)', () => {
  beforeEach(() => {
    listMock.mockReset();
    listMock.mockReturnValue({
      data: [variable()],
      isLoading: false,
      isFetching: false,
      isError: false,
      refetch: vi.fn(),
    });
  });

  function pressedFilterNames() {
    return screen.queryAllByRole('button', { pressed: true }).map((button) => button.textContent);
  }

  it('Presses Defined on first render and no other filter', () => {
    renderPage();

    expect(screen.getByRole('button', { name: 'Defined', pressed: true })).toBeInTheDocument();
    expect(pressedFilterNames()).toEqual(['Defined']);
  });

  it('Moves the pressed state to the chosen filter', async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole('button', { name: 'Archived' }));

    expect(screen.getByRole('button', { name: 'Archived', pressed: true })).toBeInTheDocument();
    expect(pressedFilterNames()).toEqual(['Archived']);
  });
});
