import * as RadixAlertDialog from '@radix-ui/react-alert-dialog';
import { useLayoutEffect, useRef, type ReactNode } from 'react';
import { Button } from './Button';

export interface ConfirmDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: ReactNode;
  /** What confirming will do. Described in the future tense — see below. */
  children: ReactNode;
  confirmLabel: string;
  cancelLabel?: string;
  /** True while the confirmed action is in flight. Blocks a second submit. */
  pending?: boolean;
  /** As in Dialog: receives focus on close when the opener has left the page. */
  focusFallback?: () => void;
  onConfirm: () => void;
}

/**
 * A confirmation for an action that cannot be taken back.
 *
 * Built on Radix's **alert** dialog rather than the plain {@link Dialog} this
 * file sits beside, because the two differ in the ways that matter here:
 * `role="alertdialog"` is announced more assertively, and focus lands on the
 * **cancelling** action rather than the first focusable element. For an
 * irreversible operation that second difference is the gap between a stray
 * Enter dismissing and a stray Enter going through with it.
 *
 * <p>
 * The product had no destructive confirmation of any kind before this — rules,
 * overlays, layouts and system variables all archive on a single click and ask
 * nothing. This is deliberately shared rather than living next to its one
 * caller, so the second one copies it instead of diverging from it.
 * </p>
 *
 * Callers should word the body as what confirming **will do**, not as what has
 * happened. A caller whose operation is idempotent cannot know afterwards
 * whether it was the one that caused the change.
 */
export function ConfirmDialog({
  open,
  onOpenChange,
  title,
  children,
  confirmLabel,
  cancelLabel = 'Cancel',
  pending = false,
  focusFallback,
  onConfirm,
}: ConfirmDialogProps) {
  // This component has no `RadixAlertDialog.Trigger` (it is driven entirely
  // by the caller's `open` state), so `context.triggerRef` — what Radix's
  // own `onCloseAutoFocus` falls back to — is always null and its default
  // restoration is a silent no-op, dropping focus to `<body>` on
  // Escape/outside-dismiss. A layout effect captures the pre-open element
  // instead: React runs every layout effect, however deep, before any
  // component's passive effect — so this always beats Radix's own
  // mount-autofocus (a plain `useEffect`) moving focus onto Cancel.
  const previouslyFocusedRef = useRef<HTMLElement | null>(null);
  useLayoutEffect(() => {
    if (open) {
      previouslyFocusedRef.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    }
  }, [open]);

  return (
    <RadixAlertDialog.Root open={open} onOpenChange={onOpenChange}>
      <RadixAlertDialog.Portal>
        <RadixAlertDialog.Overlay
          className={
            'fixed inset-0 z-overlay bg-scrim backdrop-blur-sm ' +
            'data-[state=open]:animate-scrim-enter data-[state=closed]:animate-scrim-exit'
          }
        />
        {/* z-popover, not z-overlay: see Dialog.tsx — the same tie let the
            Overlay's compositor layer win the hit-test for a click meant for
            Content (issue #2335, PR #2637). */}
        <RadixAlertDialog.Content
          className={
            'fixed left-1/2 top-1/2 z-popover w-full max-w-md -translate-x-1/2 -translate-y-1/2 ' +
            'max-h-[90vh] overflow-y-auto ' +
            'rounded-lg bg-bg-raised p-6 shadow-overlay border border-border-subtle text-fg-primary ' +
            'data-[state=open]:animate-surface-enter data-[state=closed]:animate-surface-exit'
          }
          // Like Cancel: closing now would hide whatever the request in flight answers.
          onEscapeKeyDown={(event) => {
            if (pending) event.preventDefault();
          }}
          onCloseAutoFocus={(event) => {
            event.preventDefault();
            const opener = previouslyFocusedRef.current;
            if (opener?.isConnected) opener.focus();
            // The confirmed action may already have moved focus on, e.g. to the row's name.
            else if (document.activeElement === document.body) focusFallback?.();
          }}
        >
          <RadixAlertDialog.Title className="text-lg font-semibold">{title}</RadixAlertDialog.Title>
          <RadixAlertDialog.Description asChild>
            <div className="mt-2 space-y-2 text-sm text-fg-muted">{children}</div>
          </RadixAlertDialog.Description>
          <div className="mt-6 flex justify-end gap-2">
            <RadixAlertDialog.Cancel asChild>
              <Button
                variant="secondary"
                unavailable={pending}
                // ADR-0151: stays focusable while pending. Radix closes on click unless the
                // event is default-prevented, so this is what refuses the cancel. No
                // cursor-progress here: Cancel isn't itself mid-request (Button.tsx) —
                // confirm is.
                onClick={(event) => {
                  if (pending) event.preventDefault();
                }}
              >
                {cancelLabel}
              </Button>
            </RadixAlertDialog.Cancel>
            {/*
              Not wrapped in RadixAlertDialog.Action: Action closes the dialog
              on click, which would tear down the pending state the confirming
              control uses to refuse a second submit. The caller closes it when
              the request settles.

              `unavailable` (ADR-0151) keeps it focusable and clickable while
              pending, so the click handler is what refuses.
            */}
            <Button
              variant="danger"
              unavailable={pending}
              busy={pending}
              onClick={() => {
                if (pending) return;
                onConfirm();
              }}
            >
              {confirmLabel}
            </Button>
          </div>
        </RadixAlertDialog.Content>
      </RadixAlertDialog.Portal>
    </RadixAlertDialog.Root>
  );
}
