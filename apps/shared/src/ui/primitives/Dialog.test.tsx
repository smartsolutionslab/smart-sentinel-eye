// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useRef, useState, type ComponentRef } from 'react';
import { afterEach, describe, expect, it } from 'vitest';
import { Dialog } from './Dialog';

afterEach(cleanup);

function Harness({ removeOpenerOnClose = false }: { removeOpenerOnClose?: boolean }) {
  const headingRef = useRef<ComponentRef<'h1'>>(null);
  const [open, setOpen] = useState(false);
  const [openerPresent, setOpenerPresent] = useState(true);
  return (
    <>
      <h1 ref={headingRef} tabIndex={-1}>
        Page
      </h1>
      {openerPresent && (
        <button type="button" onClick={() => setOpen(true)}>
          Open it
        </button>
      )}
      <Dialog
        open={open}
        onOpenChange={(next) => {
          setOpen(next);
          if (!next && removeOpenerOnClose) setOpenerPresent(false);
        }}
        title="Edit thing"
        focusFallback={() => headingRef.current?.focus()}
      >
        <button type="button" onClick={() => setOpen(false)}>
          Cancel
        </button>
      </Dialog>
    </>
  );
}

describe('Dialog', () => {
  it('Escape returns focus to the control that opened the dialog', async () => {
    const user = userEvent.setup();
    render(<Harness />);
    const opener = screen.getByRole('button', { name: 'Open it' });
    await user.click(opener);
    await screen.findByRole('dialog');

    await user.keyboard('{Escape}');

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(opener).toHaveFocus();
  });

  it('Cancel returns focus to the control that opened the dialog', async () => {
    const user = userEvent.setup();
    render(<Harness />);
    const opener = screen.getByRole('button', { name: 'Open it' });
    await user.click(opener);
    await screen.findByRole('dialog');

    await user.click(screen.getByRole('button', { name: 'Cancel' }));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(opener).toHaveFocus();
  });

  it('Focus lands on the fallback when the opener left the page while the dialog was open', async () => {
    const user = userEvent.setup();
    render(<Harness removeOpenerOnClose />);
    await user.click(screen.getByRole('button', { name: 'Open it' }));
    await screen.findByRole('dialog');

    await user.keyboard('{Escape}');

    expect(screen.queryByRole('button', { name: 'Open it' })).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Page' })).toHaveFocus();
  });
});
