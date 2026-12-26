import { describe, expect, it } from 'vitest';
import { screen, waitFor } from '@testing-library/react';
import {
  LADDER,
  SETTLE,
  TEST_TIMEOUT,
  TIMEOUT_SECONDS,
  after,
  answers,
  byBound,
  countEvents,
  freshScreenPerTest,
  grant,
  hold,
  loggedCauses,
  manager,
  outage,
  reconnecting,
  renderApp,
  renewSession,
  requests,
  signinRedirect,
  startManager,
  startRestart,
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
