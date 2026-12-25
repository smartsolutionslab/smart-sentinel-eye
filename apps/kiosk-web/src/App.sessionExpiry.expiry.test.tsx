import { describe, expect, it } from 'vitest';
import { screen, waitFor } from '@testing-library/react';
import {
  SESSION_ENDED,
  SETTLE,
  TEST_TIMEOUT,
  TIMEOUT_SECONDS,
  WAS_AUTHENTICATED,
  abortedRequests,
  after,
  answers,
  boundedRequests,
  byBound,
  countEvents,
  endEveryPendingRequest,
  expectNeverRedirectedAndStillRefused,
  freshScreenPerTest,
  grant,
  grantBody,
  hang,
  hold,
  manager,
  notAuthorized,
  outage,
  outlastTheCommitAndItsEffects,
  reconnecting,
  redirected,
  redirects,
  refusal,
  releaseEveryPendingRequest,
  renderApp,
  renewSession,
  requests,
  settleOnAnOutcome,
  signinRedirect,
  startManager,
  startRestart,
  startRestartWhoseExpiryFiresFirst,
  transitions,
  verdictsLogged,
  wall,
} from './test/sessionExpiryHarness';

describe('A token that expires, and the bound on a renewal', () => {
  freshScreenPerTest();

  describe('Expiry', () => {
    // Probe 1. Guard: green before and after. The gateway's renewal holds the
    // in-flight mark, so the expiry must not start a second request beside it.
    // The provider's default timeout keeps that renewal out past the expiry.
    it.each([
      { name: 'wall display', wall: true },
      { name: 'non-wall screen', wall: false },
    ])(
      "A token that expires while the gateway's renewal is out makes no second request and sends nobody away ($name)",
      async ({ wall: isWall }) => {
        await startManager({ wall: isWall, automaticSilentRenew: false, expiresInSeconds: 3, timeoutSeconds: 10 });
        answers.token = hang;
        renderApp();
        const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        const renewal = renewSession();
        try {
          await waitFor(() => expect(requests()).toBe(1), SETTLE);
          await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
          expect(requests()).toBe(1);
          expect(signinRedirect).not.toHaveBeenCalled();
        } finally {
          endEveryPendingRequest();
          await renewal;
        }

        // The renewal ended for an outage; the ladder's first attempt comes after the renewal's failure is classified.
        await waitFor(() => expect(requests()).toBeGreaterThanOrEqual(2), SETTLE);
        expect(signinRedirect).not.toHaveBeenCalled();
        expect(wall.unmounted).toBe(0);
      },
      TEST_TIMEOUT,
    );

    // Guard: green before and after. The in-flight mark also covers the
    // restart attempt, the renewal the expired event raced.
    it('A token that expires while the restart attempt is out makes no second request and sends nobody away', async () => {
      await startManager({ wall: false, automaticSilentRenew: true, expiresInSeconds: -100 });
      window.localStorage.setItem(WAS_AUTHENTICATED, 'true');
      answers.token = after(TIMEOUT_SECONDS * 1000 - 500, outage);
      renderApp();
      const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));

      await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
      expect(requests()).toBe(1);
      await waitFor(() => expect(reconnecting() !== null || redirected()).toBe(true), SETTLE);
      expect(signinRedirect).not.toHaveBeenCalled();
    });

    // Probe 2. Red on unfixed: the expiry redirects before anything answered.
    it.each([
      { name: 'a non-wall screen whose session ended', wall: false, answer: refusal(SESSION_ENDED) },
      { name: 'a wall display whose grant ended', wall: true, answer: refusal(SESSION_ENDED) },
      { name: 'a non-wall screen whose provider is away', wall: false, answer: outage },
    ])(
      'A restart whose expiry fires before the restart attempt acts only on an answer, for $name',
      async ({ wall: isWall, answer }) => {
        await startRestartWhoseExpiryFiresFirst({ wall: isWall });
        answers.token = answer;
        renderApp();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        for (const redirect of redirects) {
          expect(redirect.settled, 'a redirect before any answer was classified').toBeGreaterThanOrEqual(1);
          expect(redirect.transitions).toContain('renewal→interactive');
        }
        expect(signinRedirect.mock.calls.length).toBe(isWall || answer === outage ? 0 : 1);
        expect(transitions()).not.toContain('expired→final');
      },
      TEST_TIMEOUT,
    );

    // Red on unfixed: the restart effect sends the stored grant again after the expiry's renewal did.
    it.each([
      {
        name: 'a non-wall screen whose session ended',
        wall: false,
        line: 'renewal→interactive',
      },
      {
        name: 'a wall display whose grant ended',
        wall: true,
        line: 'renewal→refused',
      },
    ])(
      'A restart whose expiry fires first presents its stored grant once, for $name',
      async ({ wall: isWall, line }) => {
        await startRestartWhoseExpiryFiresFirst({ wall: isWall });
        answers.token = refusal(SESSION_ENDED);
        renderApp();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expect(requests()).toBe(1);
        expect(verdictsLogged()).toEqual([line]);
      },
      TEST_TIMEOUT,
    );

    // Red on unfixed: a redirect at expiry. A fix that falls back without a
    // cause the moment the timed-out renewal returns redirects at the abort.
    it(
      'A wall whose expiry renewal times out, and whose late grant then arrives, stays mounted and recovers',
      async () => {
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
        answers.token = byBound({ unbounded: hold, bounded: hang });
        renderApp();
        const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
        const loaded = countEvents((handler) => manager.events.addUserLoaded(handler));
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
        await waitFor(() => expect(redirected() || abortedRequests() >= 1).toBe(true), SETTLE);
        expect(signinRedirect).not.toHaveBeenCalled();
        await waitFor(() => expect(verdictsLogged()).toContain('renewal→recoverable'), SETTLE);

        answers.token = grant();
        releaseEveryPendingRequest(() => grantBody(3600));
        await waitFor(() => expect(loaded.count).toBeGreaterThan(0), SETTLE);
        await waitFor(() => expect(transitions()).toContain('renewal→recovered'), SETTLE);

        expect(signinRedirect).not.toHaveBeenCalled();
        expect(wall.mounted).toBe(1);
        expect(wall.unmounted).toBe(0);
        expect(notAuthorized()).not.toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );

    // Red on unfixed: a redirect at the first expiry. A once-only expiry
    // renewal, or an in-flight mark left set after a grant, never renews twice.
    it(
      'A wall whose token expires twice in a row renews on each expiry and is never redirected',
      async () => {
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
        answers.token = byBound({ unbounded: hold, bounded: grant(3) });
        renderApp();
        const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
        await waitFor(() => expect(redirected() || (expired.count >= 2 && boundedRequests() >= 2)).toBe(true), SETTLE);

        expect(signinRedirect).not.toHaveBeenCalled();
        expect(boundedRequests()).toBeGreaterThanOrEqual(2);
        expect(wall.mounted).toBe(1);
        expect(wall.unmounted).toBe(0);
      },
      TEST_TIMEOUT,
    );

    // Guard: green before and after. A refused verdict stands through expiry
    // and makes no further request (the verdict guard).
    it('A wall already refused makes no request and no redirect when its token then expires', async () => {
      await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
      answers.token = refusal('User disabled');
      renderApp();
      const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
      await screen.findByTestId('identity-not-authorized', undefined, SETTLE);
      expect(requests()).toBe(1);

      await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
      await outlastTheCommitAndItsEffects();

      expect(requests()).toBe(1);
      expectNeverRedirectedAndStillRefused();
    });
  });

  describe('The bound', () => {
    // Guards: green before and after. The bound is the provider's configured
    // timeout and no shorter: a provider that answers inside it is not cut off.
    it('A gateway renewal the provider answers just inside its timeout is not aborted', async () => {
      await startManager({ wall: true, automaticSilentRenew: false, expiresInSeconds: 3600 });
      answers.token = after(TIMEOUT_SECONDS * 1000 - 500, grant());
      renderApp();
      await screen.findByTestId('wall-stand-in', undefined, SETTLE);

      await expect(renewSession()).resolves.toBe('NEW');
      expect(abortedRequests()).toBe(0);
    });

    it('A restart attempt the provider answers just inside its timeout brings the wall up', async () => {
      await startRestart({ wall: true });
      answers.token = after(TIMEOUT_SECONDS * 1000 - 500, grant());
      renderApp();

      await screen.findByTestId('wall-stand-in', undefined, SETTLE);
      expect(abortedRequests()).toBe(0);
      expect(reconnecting()).not.toBeInTheDocument();
    });
  });

  // Red on unfixed, and under a fix that only passes the timeout to
  // signinSilent: that timeout bounds the token request, while the discovery
  // request before it is bounded by requestTimeoutInSeconds, which the kiosk
  // does not set. Discovery hangs here, honouring its signal as a real fetch does.
});
