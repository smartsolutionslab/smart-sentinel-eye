import { describe, expect, it, vi } from 'vitest';
import { fireEvent, screen, waitFor } from '@testing-library/react';
import {
  LADDER,
  SETTLE,
  TEST_TIMEOUT,
  TIMEOUT_SECONDS,
  after,
  answers,
  attemptShown,
  byBound,
  countEvents,
  endEveryPendingRequest,
  freshScreenPerTest,
  grant,
  hold,
  loggedCauses,
  manager,
  outage,
  outlastTheCommitAndItsEffects,
  reconnecting,
  renderApp,
  renewSession,
  requests,
  signinRedirect,
  startManager,
  startRestart,
  stillOut,
  transitions,
  wall,
  type TokenAnswer,
} from './test/sessionExpiryHarness';

// Past the library's own timeout, which stops at the response headers.
const DEADLINE_MS = (TIMEOUT_SECONDS + 5) * 1000;

// Headers arrive and the body never completes, so the library's timeout has already been cleared.
const stalledBody: TokenAnswer = () =>
  Promise.resolve(
    new Response(new globalThis.ReadableStream({}), { status: 200, headers: { 'content-type': 'application/json' } }),
  );

const deadlineCauses = () => loggedCauses().filter((entry) => entry.cause === 'RenewalDeadlineError');

describe('One renewal in the air, and the deadline on a body that stalls', () => {
  freshScreenPerTest();

  describe('Single flight', () => {
    it(
      "The gateway's renewal joins the restart attempt that is out instead of sending a second request",
      async () => {
        await startRestart({ wall: true });
        answers.token = after(TIMEOUT_SECONDS * 1000 - 500, grant());
        renderApp();
        await waitFor(() => expect(requests()).toBe(1), SETTLE);

        await expect(renewSession()).resolves.toBe('NEW');

        expect(requests()).toBe(1);
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
      },
      TEST_TIMEOUT,
    );

    it(
      "The gateway's renewal joins the ladder attempt that is out instead of sending a second request",
      async () => {
        await startRestart({ wall: true });
        answers.token = outage;
        renderApp();
        await screen.findByTestId('identity-reconnecting', undefined, SETTLE);
        const before = requests();

        answers.token = after(TIMEOUT_SECONDS * 1000 - 500, grant());
        await waitFor(() => expect(requests()).toBe(before + 1), LADDER);
        await expect(renewSession()).resolves.toBe('NEW');

        expect(requests()).toBe(before + 1);
      },
      TEST_TIMEOUT,
    );

    it(
      'A restart under StrictMode presents the stored grant once',
      async () => {
        await startRestart({ wall: true });
        answers.token = after(500, grant());
        renderApp({ strict: true });

        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        expect(requests()).toBe(1);
      },
      TEST_TIMEOUT,
    );
  });

  describe('Try now while an attempt is out', () => {
    it(
      'joins that attempt instead of sending another, and advances once when it fails',
      async () => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startRestart({ wall: false });
        answers.token = outage;
        renderApp();
        await screen.findByTestId('identity-reconnecting', undefined, SETTLE);
        answers.token = hold;
        await waitFor(() => expect(stillOut()).toBe(1), LADDER);
        const before = requests();

        fireEvent.click(screen.getByRole('button', { name: /try now/i }));
        await waitFor(() => expect(attemptShown()).toBe('Trying now…'), SETTLE);
        await outlastTheCommitAndItsEffects();
        expect(requests(), 'the replacement joined the request in the air').toBe(before);

        endEveryPendingRequest();
        await waitFor(() => expect(attemptShown()).toBe('Attempt 1'), SETTLE);
        expect(requests()).toBe(before);
      },
      TEST_TIMEOUT,
    );
  });

  describe('A provider that fails slowly', () => {
    // Longer than Testing Library's old one-second default, which this suite's setup raised.
    it(
      'is still found out: the wall shows Reconnecting under the default wait',
      async () => {
        await startRestart({ wall: true });
        answers.token = after(1_500, outage);
        renderApp();

        expect(await screen.findByTestId('identity-reconnecting')).toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );
  });

  describe('A body that stalls', () => {
    it(
      "ends the gateway's renewal at the deadline, keeps the wall, and frees the slot for the ladder",
      async () => {
        await startManager({ wall: true, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = stalledBody;
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        const started = Date.now();
        await expect(renewSession()).resolves.toBeUndefined();
        expect(Date.now() - started).toBeGreaterThanOrEqual(DEADLINE_MS);
        expect(Date.now() - started).toBeLessThan(DEADLINE_MS + 3_000);

        expect(deadlineCauses().map((entry) => entry.transition)).toEqual(['renewal→recoverable']);
        expect(signinRedirect).not.toHaveBeenCalled();
        expect(wall.unmounted).toBe(0);

        answers.token = grant();
        await waitFor(() => expect(transitions()).toContain('renewal→recovered'), LADDER);
        expect(wall.unmounted).toBe(0);
      },
      TEST_TIMEOUT,
    );

    it(
      'ends the restart attempt at the deadline, shows Reconnecting, and brings the wall up once the provider answers',
      async () => {
        await startRestart({ wall: true });
        answers.token = stalledBody;
        renderApp();

        await screen.findByTestId('identity-reconnecting', undefined, SETTLE);
        expect(deadlineCauses().map((entry) => entry.transition)).toEqual(['renewal→recoverable']);
        expect(signinRedirect).not.toHaveBeenCalled();

        answers.token = grant();
        await screen.findByTestId('wall-stand-in', undefined, LADDER);
        expect(reconnecting()).not.toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );

    it(
      'ends the renewal an expiry starts at the deadline and keeps the wall mounted',
      async () => {
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
        answers.token = byBound({ unbounded: hold, bounded: stalledBody });
        const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);

        await waitFor(() => expect(deadlineCauses().length).toBeGreaterThan(0), SETTLE);

        expect(signinRedirect).not.toHaveBeenCalled();
        expect(wall.unmounted).toBe(0);
      },
      TEST_TIMEOUT,
    );
  });
});
