// @vitest-environment jsdom
import { act, cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ChainRecoveryNotice } from './ChainRecoveryNotice';

afterEach(cleanup);

type Props = Parameters<typeof ChainRecoveryNotice>[0];

function renderNotice(overrides: Partial<Props> = {}) {
  const base: Props = {
    noun: 'layout',
    readFailed: true,
    reReading: false,
    onReRead: vi.fn(),
    backendError: null,
    offerReload: false,
    onReadRecovered: vi.fn(),
  };
  const view = render(
    <>
      <button type="button">Elsewhere</button>
      <ChainRecoveryNotice {...base} {...overrides} />
    </>,
  );
  const rerender = (next: Partial<Props>) =>
    view.rerender(
      <>
        <button type="button">Elsewhere</button>
        <ChainRecoveryNotice {...base} {...overrides} {...next} />
      </>,
    );
  return { rerender, props: { ...base, ...overrides } };
}

/** Clicks Retry, lets the read start, then settles it successfully. */
async function retrySucceeds(rerender: (next: Partial<Props>) => void, extra: Partial<Props> = {}) {
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Retry' }));
  rerender({ readFailed: false, reReading: true, ...extra });
  rerender({ readFailed: false, reReading: false, ...extra });
}

describe('ChainRecoveryNotice', () => {
  it('Announces that Save is available after a successful read when Save is available', async () => {
    const { rerender } = renderNotice({ saveAvailable: true });

    await retrySucceeds(rerender, { saveAvailable: true });

    expect(screen.getByRole('status')).toHaveTextContent('The layout was read. Save is available.');
  });

  it('Does not announce that Save is available after a successful read while Save is blocked', async () => {
    const { rerender } = renderNotice({ saveAvailable: false });

    await retrySucceeds(rerender, { saveAvailable: false });

    expect(screen.getByRole('status')).toHaveTextContent('The layout was read.');
    expect(screen.getByRole('status')).not.toHaveTextContent('Save is available');
  });

  it('Does not announce that Save is available after an unrequested re-read while Save is blocked', () => {
    const { rerender } = renderNotice({ readFailed: false, saveAvailable: false });
    // The first settle of a mount is silent; the second is a genuine re-read.
    rerender({ reReading: true, saveAvailable: false });
    rerender({ reReading: false, saveAvailable: false });
    rerender({ reReading: true, saveAvailable: false });
    rerender({ reReading: false, saveAvailable: false });

    expect(screen.getByRole('status')).not.toHaveTextContent('Save is available');
  });

  it('Does not call onReadRecovered when focus moved to another control while the read was in flight', async () => {
    const onReadRecovered = vi.fn();
    const user = userEvent.setup();
    const { rerender } = renderNotice({ onReadRecovered });
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    rerender({ readFailed: false, reReading: true });
    await user.click(screen.getByRole('button', { name: 'Elsewhere' }));

    act(() => rerender({ readFailed: false, reReading: false }));

    expect(onReadRecovered).not.toHaveBeenCalled();
  });

  it('Calls onReadRecovered when focus is still on Retry after the read succeeds', async () => {
    const onReadRecovered = vi.fn();
    const { rerender } = renderNotice({ onReadRecovered });

    await retrySucceeds(rerender);

    expect(onReadRecovered).toHaveBeenCalledTimes(1);
  });
});

describe('ChainRecoveryNotice: Reload that would discard edits', () => {
  const stale = { readFailed: false, backendError: 'Someone else changed this.', offerReload: true };

  it('Asks first, and neither reads nor announces a read until the operator agrees', async () => {
    const user = userEvent.setup();
    const onReRead = vi.fn();
    const onReload = vi.fn();
    renderNotice({ ...stale, onReRead, onReload, reloadDiscardsEdits: () => true });

    await user.click(screen.getByRole('button', { name: 'Reload' }));
    expect(screen.getByRole('alertdialog')).toHaveTextContent('Your unsaved changes will be lost.');
    expect(onReload).not.toHaveBeenCalled();
    expect(screen.queryByText(/Re-reading the layout/)).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Discard and reload' }));
    expect(onReload).toHaveBeenCalledTimes(1);
    expect(onReRead).not.toHaveBeenCalled();
    expect(screen.getByText(/Re-reading the layout/)).toBeInTheDocument();
  });

  it('Reads nothing when the operator keeps editing', async () => {
    const user = userEvent.setup();
    const onReload = vi.fn();
    renderNotice({ ...stale, onReload, reloadDiscardsEdits: () => true });

    await user.click(screen.getByRole('button', { name: 'Reload' }));
    await user.click(screen.getByRole('button', { name: 'Keep editing' }));

    expect(onReload).not.toHaveBeenCalled();
    expect(screen.queryByRole('alertdialog')).toBeNull();
  });

  it('Reloads without asking when there is nothing to lose', async () => {
    const user = userEvent.setup();
    const onReload = vi.fn();
    renderNotice({ ...stale, onReload, reloadDiscardsEdits: () => false });

    await user.click(screen.getByRole('button', { name: 'Reload' }));

    expect(onReload).toHaveBeenCalledTimes(1);
    expect(screen.queryByRole('alertdialog')).toBeNull();
  });
});
