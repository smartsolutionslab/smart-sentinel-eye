import * as RadixDialog from '@radix-ui/react-dialog';
import clsx from 'clsx';
import { useLayoutEffect, useRef, type ReactNode } from 'react';

export interface DialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: ReactNode;
  description?: ReactNode;
  children: ReactNode;
  /** `wide` for content that needs room, e.g. a tile shown at wall proportions. */
  size?: 'default' | 'wide';
  /** Receives focus on close when the opener has left the page; without it focus falls to the body. */
  focusFallback?: () => void;
  /** Prevent the default to keep the dialog open. Radix sees Escape before any handler inside the dialog does. */
  onEscapeKeyDown?: RadixDialog.DialogContentProps['onEscapeKeyDown'];
}

export function Dialog({
  open,
  onOpenChange,
  title,
  description,
  children,
  size = 'default',
  focusFallback,
  onEscapeKeyDown,
}: DialogProps) {
  // No Trigger is mounted, so Radix has nothing to restore focus to; capture
  // the opener ourselves (same mechanism as ConfirmDialog).
  const previouslyFocusedRef = useRef<HTMLElement | null>(null);
  useLayoutEffect(() => {
    if (open) {
      previouslyFocusedRef.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    }
  }, [open]);

  return (
    <RadixDialog.Root open={open} onOpenChange={onOpenChange}>
      <RadixDialog.Portal>
        <RadixDialog.Overlay
          className={clsx(
            'fixed inset-0 z-overlay bg-scrim backdrop-blur-sm',
            'data-[state=open]:animate-scrim-enter data-[state=closed]:animate-scrim-exit',
          )}
        />
        {/* z-popover, not z-overlay: tied with the Overlay above, Content's
            stacking order fell back to DOM position, which Chromium does not
            reliably honour once the Overlay's `backdrop-blur-sm` promotes it
            to its own compositor layer — CI caught the Overlay itself winning
            the hit-test for a click aimed at Content (issue #2335, PR #2637:
            the trace logged the Overlay's own div "intercepts pointer events"
            for a point inside the dialog). A strictly higher tier removes the
            tie instead of relying on paint order. */}
        <RadixDialog.Content
          onEscapeKeyDown={onEscapeKeyDown}
          onCloseAutoFocus={(event) => {
            event.preventDefault();
            const opener = previouslyFocusedRef.current;
            if (opener?.isConnected) opener.focus();
            else focusFallback?.();
          }}
          className={clsx(
            'fixed left-1/2 top-1/2 z-popover w-full -translate-x-1/2 -translate-y-1/2 ',
            size === 'wide' ? 'max-w-4xl' : 'max-w-md',
            // Cap to the viewport and scroll: tall content (e.g. the overlay
            // editor canvas) must not push the action buttons off-screen.
            'max-h-[90vh] overflow-y-auto ' +
              'rounded-lg bg-bg-raised p-6 shadow-overlay border border-border-subtle text-fg-primary ' +
              'data-[state=open]:animate-surface-enter data-[state=closed]:animate-surface-exit',
          )}
        >
          <RadixDialog.Title className="text-lg font-semibold">{title}</RadixDialog.Title>
          {description !== undefined && (
            <RadixDialog.Description className="mt-1 text-sm text-fg-muted">{description}</RadixDialog.Description>
          )}
          <div className="mt-4">{children}</div>
        </RadixDialog.Content>
      </RadixDialog.Portal>
    </RadixDialog.Root>
  );
}
