import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { screen, waitFor } from '@testing-library/react';
import { delayForAttemptMs } from './app/retrySchedule';
import {
  COMMIT_MARGIN_MS,
  LADDER,
  REDIRECT_GUARD,
  SESSION_ENDED,
  SETTLE,
  STALE_GUARD_AGE_MS,
  TEST_TIMEOUT,
  answers,
  byBound,
  countEvents,
  endEveryPendingRequest,
  expectNeverRedirectedAndStillRefused,
  freshScreenPerTest,
  grantBody,
  hang,
  hold,
  loggedCauses,
  manager,
  notAuthorized,
  outage,
  outlast,
  outlastTheCommitAndItsEffects,
  pending,
  reconnecting,
  redirected,
  refusal,
  refusalBody,
  renderApp,
  renewSession,
  requests,
  revokedClient,
  sessionExpiredHeading,
  settleOnAnOutcome,
  signinRedirect,
  stall,
  startManager,
  startRestart,
  stillOut,
  transitions,
  verdictsLogged,
  wall,
} from './test/sessionExpiryHarness';

describe('A verdict is final, logged by its cause and acted on once', () => {
  freshScreenPerTest();

  describe('A refusal is final for the life of the page', () => {
    it(
      'A non-wall screen already shut out is not sent to sign in after an outage and a later answer that its session ended',
      async () => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startManager({ wall: false, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = refusal('User disabled');
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await expect(renewSession()).resolves.toBeUndefined();
        await screen.findByTestId('identity-not-authorized', undefined, SETTLE);

        answers.token = outage;
        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(verdictsLogged()).toContain('renewal→recoverable'), SETTLE);

        // Delivered through the gateway's renewal: the ladder never starts on a refused screen.
        answers.token = refusal(SESSION_ENDED);
        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(
          () => expect(redirected() || verdictsLogged().includes('renewal→interactive')).toBe(true),
          LADDER,
        );
        await outlastTheCommitAndItsEffects();

        expect(signinRedirect).not.toHaveBeenCalled();
        expect(transitions()).not.toContain('expired→redirecting');
        expect(notAuthorized()).toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );

    it.each([
      { kind: 'meets an outage', later: outage },
      { kind: 'times out', later: hang },
    ])(
      'A wall whose client was refused is not mounted again when a later renewal $kind, and sends the refused client nothing more',
      async ({ later }) => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startManager({ wall: true, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = revokedClient;
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await expect(renewSession()).resolves.toBeUndefined();
        await screen.findByTestId('identity-not-authorized', undefined, SETTLE);
        const mountsWhenRefused = wall.mounted;

        answers.token = later;
        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(verdictsLogged()).toContain('renewal→recoverable'), SETTLE);
        const requestsAfterLater = requests();

        answers.token = revokedClient;
        await outlast(delayForAttemptMs(1, () => 0.5) + COMMIT_MARGIN_MS + 1_000);

        expect(wall.mounted).toBe(mountsWhenRefused);
        expect(requests()).toBe(requestsAfterLater);
        expect(notAuthorized()).toBeInTheDocument();
        expect(signinRedirect).not.toHaveBeenCalled();
      },
      TEST_TIMEOUT,
    );

    it(
      "A wall refused while the library's renewal is still out stays not authorized when that renewal then fails",
      async () => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 61 });
        const renewErrors = countEvents((handler) => manager.events.addSilentRenewError(handler));
        let libraryRenewalTaken = false;
        answers.token = (init, request) => {
          if (libraryRenewalTaken) return refusal('User disabled')(init, request);
          libraryRenewalTaken = true;
          return hold(init, request);
        };
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await waitFor(() => expect(requests()).toBe(1), SETTLE);
        await expect(renewSession()).resolves.toBeUndefined();
        await screen.findByTestId('identity-not-authorized', undefined, SETTLE);
        const mountsWhenRefused = wall.mounted;
        const requestsWhenRefused = requests();

        endEveryPendingRequest();
        await waitFor(() => expect(renewErrors.count).toBeGreaterThanOrEqual(1), SETTLE);
        await waitFor(() => expect(verdictsLogged()).toContain('renewal→recoverable'), SETTLE);
        await outlast(delayForAttemptMs(1, () => 0.5) + COMMIT_MARGIN_MS + 1_000);

        expect(notAuthorized()).toBeInTheDocument();
        expect(wall.mounted).toBe(mountsWhenRefused);
        expect(requests()).toBe(requestsWhenRefused);
        expect(signinRedirect).not.toHaveBeenCalled();
      },
      TEST_TIMEOUT,
    );

    it.each([
      { attempt: "the ladder's own attempt", joined: false },
      { attempt: 'a gateway renewal the ladder joined', joined: true },
    ])(
      'A ladder attempt granted after the screen was refused neither brings the wall back nor logs a recovery ($attempt)',
      async ({ joined }) => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 61 });
        const bounded = { answer: outage };
        answers.token = byBound({ unbounded: hold, bounded: (init, request) => bounded.answer(init, request) });
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await waitFor(() => expect(pending.length).toBe(1), SETTLE);
        const libraryRenewal = pending[0];

        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(verdictsLogged()).toContain('renewal→recoverable'), SETTLE);

        bounded.answer = hold;
        let ladderJoined: Promise<string | undefined> | undefined;
        if (joined) {
          ladderJoined = renewSession();
          await waitFor(() => expect(pending.length).toBe(2), SETTLE);
          const requestsWhenHeld = requests();
          await outlast(delayForAttemptMs(1, () => 0.5) + 1_000);
          expect(requests()).toBe(requestsWhenHeld);
        } else {
          await waitFor(() => expect(pending.length).toBe(2), LADDER);
        }

        libraryRenewal?.release(() => refusalBody('User disabled', 'invalid_grant'));
        await screen.findByTestId('identity-not-authorized', undefined, SETTLE);
        const mountsWhenRefused = wall.mounted;

        const loaded = countEvents((handler) => manager.events.addUserLoaded(handler));
        for (const request of pending.splice(0)) if (request !== libraryRenewal) request.release(() => grantBody(3600));
        await ladderJoined;
        await waitFor(() => expect(loaded.count).toBeGreaterThan(0), SETTLE);
        await outlastTheCommitAndItsEffects();

        expect(notAuthorized()).toBeInTheDocument();
        expect(wall.mounted).toBe(mountsWhenRefused);
        expect(signinRedirect).not.toHaveBeenCalled();
        expect(transitions()).not.toContain('renewal→recovered');
      },
      TEST_TIMEOUT,
    );
  });

  describe('The resilience log names the cause', () => {
    it.each([
      {
        answer: 'a wall client that was revoked',
        code: 'invalid_client',
        transition: 'renewal→refused',
        wall: true,
        token: revokedClient,
        settle: () => screen.findByTestId('identity-not-authorized', undefined, SETTLE),
      },
      {
        answer: 'a disabled account',
        code: 'invalid_grant',
        transition: 'renewal→refused',
        wall: false,
        token: refusal('User disabled'),
        settle: () => screen.findByTestId('identity-not-authorized', undefined, SETTLE),
      },
      {
        answer: 'a session that ended',
        code: 'invalid_grant',
        transition: 'renewal→interactive',
        wall: false,
        token: refusal(SESSION_ENDED),
        settle: () => waitFor(() => expect(redirected()).toBe(true), SETTLE),
      },
    ])(
      'The resilience log names $answer by its code',
      async ({ code, transition, wall: isWall, token, settle }) => {
        await startManager({ wall: isWall, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = token;
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await expect(renewSession()).resolves.toBeUndefined();
        await settle();
        await outlastTheCommitAndItsEffects();

        const logged = loggedCauses();
        expect(logged.length).toBeGreaterThan(0);
        expect(logged.map((entry) => entry.transition)).toContain(transition);
        expect(logged.map((entry) => entry.cause)).toEqual(logged.map(() => code));
      },
      TEST_TIMEOUT,
    );

    it(
      'The resilience log names an automatic renewal that was refused by its code, on both lines it logs',
      async () => {
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 61 });
        answers.token = revokedClient;
        renderApp();
        await waitFor(() => expect(verdictsLogged().length).toBeGreaterThanOrEqual(2), SETTLE);
        await outlastTheCommitAndItsEffects();

        const logged = loggedCauses();
        expect(logged.length).toBeGreaterThanOrEqual(2);
        expect(logged.map((entry) => entry.cause)).toEqual(logged.map(() => 'invalid_client'));
      },
      TEST_TIMEOUT,
    );

    it.each([
      { failure: 'an outage', name: 'TypeError', answer: outage },
      { failure: 'a request that timed out', name: 'ErrorTimeout', answer: hang },
    ])(
      'The resilience log names a failure that carries no code by its error name ($failure)',
      async ({ name, answer }) => {
        await startManager({ wall: true, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = answer;
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(verdictsLogged()).toContain('renewal→recoverable'), SETTLE);

        const causes = loggedCauses()
          .filter((entry) => entry.transition === 'renewal→recoverable')
          .map((entry) => entry.cause);
        expect(causes.length).toBeGreaterThan(0);
        expect(causes).toEqual(causes.map(() => name));
      },
      TEST_TIMEOUT,
    );
  });

  describe('A slow commit cannot let the cause-less fallback pre-empt the cause', () => {
    const SLOW_COMMIT_MS = 400;

    const resetStall = () => {
      stall.ms = 0;
      stall.fired = false;
    };
    beforeEach(() => {
      resetStall();
      // The stall blocks the thread until the clock has moved on, which only a real one does.
      vi.useRealTimers();
    });
    afterEach(resetStall);

    const expectNeverRedirected = () => {
      expect(signinRedirect).not.toHaveBeenCalled();
      expect(transitions()).not.toContain('expired→redirecting');
      expect(verdictsLogged()).not.toContain('renewal→interactive');
    };

    const expectStillRefused = () => {
      expect(stall.fired).toBe(true);
      expectNeverRedirectedAndStillRefused();
    };

    const expectStayedRecoverable = (screenShown: () => HTMLElement | null) => {
      expect(stall.fired).toBe(true);
      expectNeverRedirected();
      expect(verdictsLogged()).toContain('renewal→recoverable');
      expect(notAuthorized()).not.toBeInTheDocument();
      expect(screenShown()).toBeInTheDocument();
    };

    const wallStandIn = () => screen.queryByTestId('wall-stand-in');

    it.each([
      {
        name: 'A wall whose gateway renewal is refused stays not authorized when the commit that carries the cause is slow',
        token: revokedClient,
        expectOutcome: expectStillRefused,
      },
      {
        name: 'A wall whose gateway renewal meets an outage stays mounted and recoverable when the commit that carries the cause is slow',
        token: outage,
        expectOutcome: () => expectStayedRecoverable(wallStandIn),
      },
    ])(
      '$name',
      async ({ token, expectOutcome }) => {
        await startManager({ wall: true, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = token;
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        stall.ms = SLOW_COMMIT_MS;

        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(redirected() || verdictsLogged().length >= 1).toBe(true), SETTLE);
        await outlastTheCommitAndItsEffects();

        expectOutcome();
      },
      TEST_TIMEOUT,
    );

    it.each([
      {
        name: 'A wall whose restart attempt is refused stays not authorized when the commit that carries the cause is slow',
        token: refusal(SESSION_ENDED),
        expectOutcome: expectStillRefused,
      },
      {
        name: 'A wall whose restart attempt meets an outage shows reconnecting when the commit that carries the cause is slow',
        token: outage,
        expectOutcome: () => expectStayedRecoverable(reconnecting),
      },
    ])(
      '$name',
      async ({ token, expectOutcome }) => {
        await startRestart({ wall: true });
        answers.token = token;
        // It fires in the reconnecting screen, which the commit that carries the unclassified cause renders.
        stall.ms = SLOW_COMMIT_MS;

        renderApp();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expectOutcome();
      },
      TEST_TIMEOUT,
    );

    it(
      'A wall whose expiry renewal is refused stays not authorized when the commit that carries the cause is slow',
      async () => {
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
        answers.token = byBound({ unbounded: hold, bounded: refusal(SESSION_ENDED) });
        const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        stall.ms = SLOW_COMMIT_MS;

        await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
        await waitFor(() => expect(redirected() || notAuthorized() !== null).toBe(true), SETTLE);
        await outlastTheCommitAndItsEffects();

        expectStillRefused();
      },
      TEST_TIMEOUT,
    );
  });

  describe('An answer is acted on once', () => {
    it.each([
      { source: "its own renewal's answer", automaticSilentRenew: false, expiresInSeconds: 3600, verdicts: 1 },
      {
        source: "the library's renewal, reported twice",
        automaticSilentRenew: true,
        expiresInSeconds: 61,
        verdicts: 2,
      },
    ])(
      'A screen that showed Session expired is not sent to sign in by a later change that carries no new answer ($source)',
      async ({ automaticSilentRenew, expiresInSeconds, verdicts }) => {
        await startManager({ wall: false, automaticSilentRenew, expiresInSeconds });
        answers.token = refusal(SESSION_ENDED);
        window.sessionStorage.setItem(REDIRECT_GUARD, String(Date.now()));
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        if (!automaticSilentRenew) await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(sessionExpiredHeading()).toBeInTheDocument(), SETTLE);
        await waitFor(() => expect(verdictsLogged().length).toBeGreaterThanOrEqual(verdicts), SETTLE);
        await outlastTheCommitAndItsEffects();
        expect(signinRedirect).not.toHaveBeenCalled();
        const verdictsBefore = verdictsLogged().length;

        window.sessionStorage.setItem(REDIRECT_GUARD, String(Date.now() - STALE_GUARD_AGE_MS));
        answers.token = hold;
        void renewSession();
        await waitFor(() => expect(stillOut()).toBe(1), SETTLE);
        await outlastTheCommitAndItsEffects();

        expect(signinRedirect).not.toHaveBeenCalled();
        expect(verdictsLogged().length).toBe(verdictsBefore);
        expect(sessionExpiredHeading()).toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );
  });
});
