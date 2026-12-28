import { useState } from 'react';
import { DiscardChangesDialog } from './DiscardChangesDialog';

/**
 * Asks before closing an editor inside the page drops its changes. Leaving the page is `useUnsavedChangesGuard`'s job.
 * Call `dismiss` when the editor ends another way, such as a save that succeeds while the question is open.
 */
export function useDiscardQuestion() {
  const [leave, setLeave] = useState<(() => void) | null>(null);
  const dismiss = () => setLeave(null);

  function askBefore(isDirty: boolean, next: () => void) {
    if (isDirty) setLeave(() => next);
    else next();
  }

  const question = (
    <DiscardChangesDialog
      open={leave !== null}
      onKeepEditing={dismiss}
      onDiscard={() => {
        dismiss();
        leave?.();
      }}
    />
  );

  return { askBefore, dismiss, question };
}
