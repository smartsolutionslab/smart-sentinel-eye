import { useEffect, useState } from 'react';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';

const ANNOUNCE_DELAY_MS = 100;

/**
 * What a wall shows while its identity service is away (spec 051 US1).
 *
 * <p>
 * <b>The message a person reads is that nothing is required of them.</b> This
 * screen replaces one that said "Sign-in failed" above the browser's own phrase
 * for a request that did not leave the building — and then waited for someone to
 * press a button. On a wall nobody is standing at, that is a dark screen until
 * the next shift.
 * </p>
 */
export function ReconnectingScreen({ attempt, onRetryNow }: { attempt: number; onRetryNow: () => void }) {
  // A live region that appears together with its text is not reliably read out, so the text follows.
  const [announced, setAnnounced] = useState(false);
  useEffect(() => {
    const timer = setTimeout(() => setAnnounced(true), ANNOUNCE_DELAY_MS);
    return () => clearTimeout(timer);
  }, []);
  return (
    <main
      className="flex min-h-screen flex-col items-center justify-center gap-4 bg-bg-base text-fg-primary"
      data-testid="identity-reconnecting"
    >
      <p role="status" className="sr-only">
        {announced ? 'Reconnecting. No action is needed.' : ''}
      </p>
      <h1 className="text-3xl font-semibold">Reconnecting</h1>
      <p className="text-fg-muted">
        The sign-in service cannot be reached. This screen is retrying and will come back on its own.
      </p>
      <p className="text-fg-muted">No action is needed.</p>

      {/*
        Kept for the case where somebody is standing here and would rather not
        wait out the current interval. It resets the schedule rather than
        starting a second one (FR-013).
      */}
      <Button variant="secondary" size="touch" onClick={onRetryNow}>
        Try now
      </Button>

      <p className="text-sm text-fg-muted" data-testid="identity-reconnecting-attempt">
        {/* Zero follows Try now, which may join a request already out; a bare "Attempt 0" reads as if nothing happened. */}
        {attempt === 0 ? 'Trying now…' : `Attempt ${attempt}`}
      </p>
    </main>
  );
}
