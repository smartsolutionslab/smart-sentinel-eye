import { describe, expect, it, vi } from 'vitest';
import { fireEvent, screen, waitFor } from '@testing-library/react';
import { delayForAttemptMs } from './app/retrySchedule';
import {
  LADDER,
  LAYOUT_PATH,
  REDIRECT_GUARD,
  SESSION_ENDED,
  SETTLE,
  TEST_TIMEOUT,
  after,
  answers,
  attemptShown,
  byBound,
  countEvents,
  freshScreenPerTest,
  grant,
  hold,
  manager,
  notAuthorized,
  outage,
  outlast,
  outlastTheCommitAndItsEffects,
  recordLadderWaits,
  redirects,
  refusal,
  renderApp,
  renewSession,
  requests,
  sessionExpiredHeading,
  settleOnAnOutcome,
  settledRequests,
  signinRedirect,
  startManager,
  startRestart,
  tokens,
  transitions,
  verdictsLogged,
} from './test/sessionExpiryHarness';

describe('The ladder, and a spent session reaching sign-in', () => {
  freshScreenPerTest();

  describe('The ladder', () => {
    // Guard: green before and after. The ladder starts at the first wait every
    // time the verdict becomes recoverable, including after a recovery.
    it(
      'Each outage starts the ladder at the first wait, the second after a recovery included',
      async () => {
        // Off centre, so that no library timer of a round length can pass for a ladder wait.
        const random = 0.45;
        const firstLadderWait = delayForAttemptMs(1, () => random);
        vi.spyOn(Math, 'random').mockReturnValue(random);
        await startRestart({ wall: false });
        const waitsAsked = recordLadderWaits(random);
        answers.token = outage;
        renderApp();
        await waitFor(() => expect(requests()).toBeGreaterThanOrEqual(2), LADDER);
        expect(waitsAsked()[0]).toBe(firstLadderWait);
        const firstWait = (tokens.list[1]?.at ?? 0) - (tokens.list[0]?.at ?? 0);

        answers.token = grant();
        await waitFor(() => expect(transitions()).toContain('renewal→recovered'), LADDER);
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        answers.token = outage;
        const beforeSecondOutage = requests();
        const waitsBeforeSecondOutage = waitsAsked().length;
        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(requests()).toBeGreaterThanOrEqual(beforeSecondOutage + 2), LADDER);
        expect(waitsAsked()[waitsBeforeSecondOutage]).toBe(firstLadderWait);
        const secondWait = (tokens.list[beforeSecondOutage + 1]?.at ?? 0) - (tokens.list[beforeSecondOutage]?.at ?? 0);

        // A minimum only: a loaded machine fires a timer late, never early.
        for (const wait of [firstWait, secondWait]) {
          expect(wait).toBeGreaterThanOrEqual(firstLadderWait - 250);
        }
      },
      TEST_TIMEOUT,
    );

    // Probe 3. Red on unfixed: not authorized rather than Session expired. A
    // fix that leaves the verdict recoverable keeps the ladder asking.
    it(
      'A ladder answered that the session ended, while a sign-in is fresh, stops asking',
      async () => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startRestart({ wall: false });
        answers.token = outage;
        renderApp();
        await screen.findByTestId('identity-reconnecting', undefined, SETTLE);
        const attempt = Number(/\d+/.exec(attemptShown() ?? '')?.[0] ?? '1');

        window.sessionStorage.setItem(REDIRECT_GUARD, String(Date.now()));
        answers.token = refusal(SESSION_ENDED);
        await waitFor(() => expect(sessionExpiredHeading() !== null || notAuthorized() !== null).toBe(true), LADDER);
        expect(sessionExpiredHeading()).toBeInTheDocument();
        const requestsAtVerdict = requests();

        await outlast(delayForAttemptMs(attempt + 1, () => 0.5) + 1_000);

        expect(requests()).toBe(requestsAtVerdict);
        expect(signinRedirect).not.toHaveBeenCalled();
      },
      TEST_TIMEOUT,
    );

    // Probe 4. Red on unfixed: the counter never passes 2, so the ceiling is never reached.
    it(
      'Try now at the ceiling makes one attempt at once and then waits the first wait again',
      async () => {
        // The shortest jitter, so the ceiling arrives in 21 s rather than 30 s.
        vi.spyOn(Math, 'random').mockReturnValue(0);
        await startRestart({ wall: false });
        answers.token = outage;
        renderApp();
        await waitFor(() => expect(attemptShown()).toBe('Attempt 5'), { timeout: 90_000 });

        const waitsAsked = recordLadderWaits(0);
        const waitsAskedAtRequest: number[][] = [];
        answers.token = (...request) => {
          waitsAskedAtRequest.push(waitsAsked());
          return outage(...request);
        };

        const beforeTryNow = requests();
        fireEvent.click(screen.getByRole('button', { name: /try now/i }));
        await waitFor(() => expect(requests()).toBe(beforeTryNow + 1), SETTLE);
        await waitFor(() => expect(requests()).toBe(beforeTryNow + 2), SETTLE);

        expect(waitsAskedAtRequest[0], 'asked at once').toEqual([]);
        expect(waitsAskedAtRequest[1], 'then after the first wait').toEqual([delayForAttemptMs(1, () => 0)]);
        expect(tokens.maxInFlight).toBe(1);
      },
      TEST_TIMEOUT,
    );

    // Red on unfixed: two in flight. Under StrictMode, as main.tsx renders it,
    // and with a bound longer than the first wait, as in production: with the
    // bound equal to the wait, every slow attempt is cut off before a timer
    // re-armed by the provider's state change can fire, and a ladder still
    // keyed on that state passes.
    it(
      'A provider slower than the first wait but inside the bound never has two attempts in flight under StrictMode',
      async () => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startRestart({ wall: false, timeoutSeconds: 5 });
        answers.token = after(3_000, outage);
        renderApp({ strict: true });

        await waitFor(() => expect(settledRequests()).toBeGreaterThanOrEqual(2), LADDER);

        expect(tokens.maxInFlight).toBe(1);
      },
      TEST_TIMEOUT,
    );
  });

  describe('A spent session reaches sign-in through every renewal the hook starts', () => {
    const paths = [
      {
        path: 'the restart attempt',
        start: async () => {
          await startRestart({ wall: false });
          answers.token = refusal(SESSION_ENDED);
          renderApp();
        },
      },
      {
        path: "the gateway's renewal",
        start: async () => {
          await startManager({ wall: false, automaticSilentRenew: false, expiresInSeconds: 3600 });
          answers.token = refusal(SESSION_ENDED);
          renderApp();
          await screen.findByTestId('wall-stand-in', undefined, SETTLE);
          await expect(renewSession()).resolves.toBeUndefined();
        },
      },
      {
        path: 'the renewal an expiry starts',
        start: async () => {
          await startManager({ wall: false, automaticSilentRenew: true, expiresInSeconds: 3 });
          answers.token = byBound({ unbounded: hold, bounded: refusal(SESSION_ENDED) });
          renderApp();
          const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
          await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
        },
      },
    ];

    // Red on unfixed: not authorized (restart, gateway), or a redirect on the
    // expiry event before any answer (expiry). These three renewals hold the
    // in-flight mark while the cause arrives, so a fix that routes the
    // interactive verdict through the cause-less branch never redirects here.
    it.each(paths)(
      'A non-wall screen whose session ended, heard by $path, is sent to sign in once',
      async ({ start }) => {
        await start();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expect(signinRedirect).toHaveBeenCalledTimes(1);
        expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: LAYOUT_PATH } });
        expect(sessionExpiredHeading()).not.toBeInTheDocument();
        expect(redirects[0]?.transitions).toContain('renewal→interactive');
        expect(verdictsLogged()).not.toContain('renewal→refused');
        expect(notAuthorized()).not.toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );

    // Red on unfixed: not authorized (restart, gateway), or "Session expired"
    // reached by the expiry event without any answer (expiry).
    it.each(paths)(
      'A non-wall screen whose session ended, heard by $path while a sign-in is fresh, shows Session expired',
      async ({ start }) => {
        window.sessionStorage.setItem(REDIRECT_GUARD, String(Date.now()));
        await start();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expect(sessionExpiredHeading()).toBeInTheDocument();
        expect(signinRedirect).not.toHaveBeenCalled();
        expect(verdictsLogged()).toContain('renewal→interactive');
        expect(verdictsLogged()).not.toContain('renewal→refused');
        expect(notAuthorized()).not.toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );

    // Red on unfixed: not authorized. Under StrictMode, as main.tsx renders it.
    it('A non-wall screen whose session ran out under StrictMode is sent to sign in once', async () => {
      await startManager({ wall: false, automaticSilentRenew: true, expiresInSeconds: 61 });
      answers.token = refusal(SESSION_ENDED);
      renderApp({ strict: true });
      await settleOnAnOutcome();
      await outlastTheCommitAndItsEffects();

      expect(signinRedirect).toHaveBeenCalledTimes(1);
      expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: LAYOUT_PATH } });
      expect(sessionExpiredHeading()).not.toBeInTheDocument();
      expect(notAuthorized()).not.toBeInTheDocument();
    });
  });
});
