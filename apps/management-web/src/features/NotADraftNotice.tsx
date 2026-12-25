import type { ComponentRef, Ref } from 'react';

interface NotADraftNoticeProps {
  id: string;
  ref: Ref<ComponentRef<'p'>>;
  /** `undefined` while the revision is still a draft. */
  message: string | undefined;
}

/** Why an editor's Save is blocked for good. */
export function NotADraftNotice({ id, ref, message }: NotADraftNoticeProps) {
  return (
    // Mounted before its text: a live region inserted together with its text is not reliably announced.
    <p
      id={id}
      ref={ref}
      role="status"
      // A status is not named by its content, so it names itself: focus on it then carries the sentence.
      aria-labelledby={id}
      tabIndex={-1}
      className={message !== undefined ? 'text-sm text-fg-muted focus:outline-none' : 'sr-only'}
    >
      {message}
    </p>
  );
}
