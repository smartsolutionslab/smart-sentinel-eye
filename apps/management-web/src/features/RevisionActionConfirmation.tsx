import { ConfirmDialog } from '@smart-sentinel-eye/shared/ui/primitives/ConfirmDialog';
import type { ReactNode } from 'react';

export interface RevisionActionConfirmationProps {
  /** The subject pending confirmation, or `null` when nothing is. */
  subject: string | null;
  onCancel: () => void;
  /**
   * The consequences of the action on *this* subject. Deliberately supplied by the
   * caller: the callers differ, and a shared sentence would be true of all of them
   * and useful about none.
   */
  children: ReactNode;
  /** True while the request is in flight. */
  pending?: boolean;
  /**
   * The operator's word, used for both the title and the confirm button.
   * Archive, Discard and Revert must not sound alike: one word doing every job
   * once told an operator a live wall was going out of service when it was
   * discarding a draft.
   */
  verb?: string;
  focusFallback?: () => void;
  onConfirm: () => void;
}

/** Asks before a revision action; the words are props, so the dismiss-does-nothing behaviour has one home. */
export function RevisionActionConfirmation({
  subject,
  onCancel,
  children,
  pending = false,
  verb = 'Archive',
  focusFallback,
  onConfirm,
}: RevisionActionConfirmationProps) {
  return (
    <ConfirmDialog
      // Open exactly when a subject is pending. Every page using this already
      // holds another open-state — an editor dialog, a dry-run panel — and a
      // nullable subject makes the two impossible to confuse while carrying the
      // name the wording needs.
      open={subject !== null}
      onOpenChange={(next) => {
        if (!next) {
          onCancel();
        }
      }}
      title={`${verb} ${subject ?? ''}?`}
      confirmLabel={verb}
      // Passed straight through rather than shadowed by a local flag: the
      // primitive already refuses the second click, and re-implementing that
      // here would give four callers a second guard to get wrong.
      pending={pending}
      focusFallback={focusFallback}
      onConfirm={onConfirm}
    >
      {children}
    </ConfirmDialog>
  );
}
