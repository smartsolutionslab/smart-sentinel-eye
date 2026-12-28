// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ConfirmDialog } from './ConfirmDialog';

/**
 * Spec 032 T004–T005 — the product's first destructive confirmation.
 *
 * Every assertion here is a **call count** or a **role**, not "it rendered".
 * A confirmation that renders beautifully and calls its action on dismiss is
 * worse than no confirmation at all, and a render assertion cannot tell them
 * apart.
 */
afterEach(cleanup);

function renderDialog(overrides: Partial<Parameters<typeof ConfirmDialog>[0]> = {}) {
  const onConfirm = vi.fn();
  const onOpenChange = vi.fn();

  render(
    <ConfirmDialog
      open
      onOpenChange={onOpenChange}
      title="Retire this camera?"
      confirmLabel="Retire camera"
      onConfirm={onConfirm}
      {...overrides}
    >
      <p>This cannot be undone.</p>
    </ConfirmDialog>,
  );

  return { onConfirm, onOpenChange };
}

describe('ConfirmDialog', () => {
  /**
   * T005. The whole reason this is a separate primitive from `Dialog`. If
   * someone later "simplifies" it back onto `@radix-ui/react-dialog`, this is
   * the assertion that fails — and the focus behaviour below is what would
   * silently be lost with it.
   */
  it('Is an alert dialog, not a dialog', () => {
    renderDialog();

    expect(screen.getByRole('alertdialog')).toBeVisible();
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  /**
   * The reason the role matters, made concrete. Radix puts initial focus on
   * the cancelling action, so the keyboard default for an irreversible action
   * is to back out of it.
   */
  it('Puts the keyboard on cancel, not on the destructive action', () => {
    renderDialog();

    expect(document.activeElement).toBe(screen.getByRole('button', { name: /cancel/i }));
  });

  it('Confirming calls the action exactly once', () => {
    const { onConfirm } = renderDialog();

    fireEvent.click(screen.getByRole('button', { name: /retire camera/i }));

    expect(onConfirm).toHaveBeenCalledTimes(1);
  });

  /**
   * FR-008, asserted as a call count. A dialog that closes cleanly and fires
   * the action anyway passes any assertion about the dialog closing — which is
   * the assertion a hurried author writes.
   */
  it('Cancelling calls the action zero times', () => {
    const { onConfirm } = renderDialog();

    fireEvent.click(screen.getByRole('button', { name: /cancel/i }));

    expect(onConfirm).not.toHaveBeenCalled();
  });

  /**
   * FR-015, and the one that fails on a real double-click rather than on a
   * contrived one. `pending` is the caller's in-flight state; while it is set
   * the action must refuse, or a slow network turns one retirement into two
   * requests.
   */
  it('Refuses a second confirmation while the first is in flight', () => {
    const { onConfirm } = renderDialog({ pending: true });

    const action = screen.getByRole('button', { name: /retire camera/i });
    fireEvent.click(action);
    fireEvent.click(action);

    expect(onConfirm).toHaveBeenCalledTimes(0);
  });

  /**
   * The counterpart to the above: `pending` must not be permanently disabling.
   * Without this, a primitive that ignored the prop entirely and disabled the
   * action always would pass the test above.
   */
  it('Allows exactly one confirmation when nothing is in flight', () => {
    const { onConfirm } = renderDialog({ pending: false });

    fireEvent.click(screen.getByRole('button', { name: /retire camera/i }));

    expect(onConfirm).toHaveBeenCalledTimes(1);
  });

  /**
   * Spec 268 (issue #2336) T004, US2 — `pending` adopts `Button`'s new `busy`
   * prop on the confirming action (plan.md §6): the in-flight state should
   * announce `aria-busy`, not merely hold `disabled` (ADR-0151's own concern,
   * separate from this one). Red on unmodified `develop`: `ConfirmDialog`
   * does not pass `busy` to either button yet, so neither ever carries
   * `aria-busy`.
   */
  it('Announces aria-busy on the confirming action while pending', () => {
    renderDialog({ pending: true });

    const action = screen.getByRole('button', { name: /retire camera/i });

    expect(action).toHaveAttribute('aria-busy', 'true');
  });

  /**
   * The counterpart pin: nothing is in flight, so nothing is announced.
   */
  it('Does not announce aria-busy on the confirming action when nothing is in flight', () => {
    renderDialog({ pending: false });

    const action = screen.getByRole('button', { name: /retire camera/i });

    expect(action).not.toHaveAttribute('aria-busy');
  });

  it('Renders the caller words describing what confirming will do', () => {
    renderDialog();

    expect(screen.getByText(/this cannot be undone/i)).toBeVisible();
  });

  // ---- Issue #2624 / ADR-0151: focus must survive an in-flight confirm ----

  it('Announces both buttons as unavailable with aria-disabled, not native disabled, while pending', () => {
    renderDialog({ pending: true });

    const confirm = screen.getByRole('button', { name: /retire camera/i });
    const cancel = screen.getByRole('button', { name: /cancel/i });

    expect(confirm).toHaveAttribute('aria-disabled', 'true');
    expect(confirm).not.toHaveAttribute('disabled');
    expect(cancel).toHaveAttribute('aria-disabled', 'true');
    expect(cancel).not.toHaveAttribute('disabled');
  });

  it('Refuses to close while pending, on a click on Cancel', () => {
    const { onOpenChange } = renderDialog({ pending: true });

    fireEvent.click(screen.getByRole('button', { name: /cancel/i }));

    expect(onOpenChange).not.toHaveBeenCalled();
  });

  it('Refuses to close while pending, on Escape', () => {
    const { onOpenChange } = renderDialog({ pending: true });

    fireEvent.keyDown(screen.getByRole('alertdialog'), { key: 'Escape' });

    expect(onOpenChange).not.toHaveBeenCalled();
  });

  it('Closes on Escape when nothing is pending', () => {
    const { onOpenChange } = renderDialog({ pending: false });

    fireEvent.keyDown(screen.getByRole('alertdialog'), { key: 'Escape' });

    expect(onOpenChange).toHaveBeenCalledExactlyOnceWith(false);
  });

  it('Closes on a click on Cancel when nothing is pending', () => {
    const { onOpenChange } = renderDialog({ pending: false });

    fireEvent.click(screen.getByRole('button', { name: /cancel/i }));

    expect(onOpenChange).toHaveBeenCalledTimes(1);
    expect(onOpenChange).toHaveBeenCalledWith(false);
  });

  /**
   * ConfirmDialog renders no `Trigger` of its own — the caller drives `open`
   * — so Radix's own close-focus (which falls back to a `Trigger` this
   * component never mounts) would silently drop focus to `<body>` on
   * Escape. A layout effect captures whatever had focus before the dialog
   * opened instead (see the component). `DropdownMenu.test.tsx`'s own
   * ConfirmDialog consumer case proves this too, but only through a
   * DropdownMenu's trigger; every other caller relies on the same
   * mechanism directly, so it is pinned here on its own.
   */
  it('Escape returns focus to whatever opened the dialog, not to the document body', async () => {
    const user = userEvent.setup();

    function Harness() {
      const [open, setOpen] = useState(false);
      return (
        <>
          <button type="button" onClick={() => setOpen(true)}>
            Retire
          </button>
          <ConfirmDialog
            open={open}
            onOpenChange={setOpen}
            title="Retire this camera?"
            confirmLabel="Retire camera"
            onConfirm={() => setOpen(false)}
          >
            <p>This cannot be undone.</p>
          </ConfirmDialog>
        </>
      );
    }

    render(<Harness />);

    const opener = screen.getByRole('button', { name: /^retire$/i });
    await user.click(opener);
    await screen.findByRole('alertdialog');

    await user.keyboard('{Escape}');

    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    expect(opener).toHaveFocus();
  });
});
