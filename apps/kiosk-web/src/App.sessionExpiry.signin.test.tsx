import { describe, expect, it, vi } from 'vitest';
import { fireEvent, screen, waitFor } from '@testing-library/react';
import { ErrorTimeout, UserManager } from 'oidc-client-ts';
import {
  REDIRECT_GUARD,
  SESSION_ENDED,
  LADDER,
  SETTLE,
  TEST_TIMEOUT,
  LAYOUT_PATH,
  adoptManager,
  answers,
  freshScreenPerTest,
  manager,
  outage,
  outlastTheCommitAndItsEffects,
  redirects,
  refusal,
  renderApp,
  requests,
  sessionExpiredHeading,
  settingsFor,
  signinRedirect,
  startRestart,
  transitions,
} from './test/sessionExpiryHarness';

// A page that returned from the provider with a code, and no grant stored yet.
const arriveForTheFirstTime = () => {
  window.history.replaceState({}, '', '/?code=abc&state=xyz');
  adoptManager(new UserManager(settingsFor({ wall: false, automaticSilentRenew: false, expiresInSeconds: 0 })));
  vi.spyOn(manager, 'signinCallback').mockRejectedValue(new ErrorTimeout('Timed out in fetchWithTimeout'));
};

describe('Signing in, and the loop guard', () => {
  freshScreenPerTest();

  describe('A first sign-in whose code exchange timed out', () => {
    it(
      'asks for sign-in once, and sends no renewal for a grant that does not exist',
      async () => {
        arriveForTheFirstTime();
        renderApp();

        await waitFor(() => expect(signinRedirect).toHaveBeenCalledTimes(1), SETTLE);
        await outlastTheCommitAndItsEffects();

        expect(signinRedirect).toHaveBeenCalledTimes(1);
        expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/' } });
        expect(transitions()).toEqual(['renewal→interactive', 'expired→redirecting']);
        expect(requests()).toBe(0);
      },
      TEST_TIMEOUT,
    );

    it(
      'shows Session expired while the loop guard is fresh, and does not redirect',
      async () => {
        window.sessionStorage.setItem(REDIRECT_GUARD, String(Date.now()));
        arriveForTheFirstTime();
        renderApp();

        await waitFor(() => expect(sessionExpiredHeading()).toBeInTheDocument(), SETTLE);
        await outlastTheCommitAndItsEffects();

        expect(signinRedirect).not.toHaveBeenCalled();
        expect(transitions()).toEqual(['renewal→interactive', 'expired→final']);
      },
      TEST_TIMEOUT,
    );
  });

  describe('A sign-in redirect that fails', () => {
    it(
      'shows Session expired and does not wait on a redirect that never left the page',
      async () => {
        arriveForTheFirstTime();
        signinRedirect.mockRejectedValueOnce(new Error('discovery timed out'));
        renderApp();

        await waitFor(() => expect(sessionExpiredHeading()).toBeInTheDocument(), SETTLE);

        expect(signinRedirect).toHaveBeenCalledTimes(1);
        expect(transitions()).toEqual(['renewal→interactive', 'expired→redirecting', 'expired→final']);
      },
      TEST_TIMEOUT,
    );

    it(
      'lets a person try again, clearing the guard first',
      async () => {
        arriveForTheFirstTime();
        signinRedirect.mockRejectedValueOnce(new Error('discovery timed out'));
        renderApp();
        await waitFor(() => expect(sessionExpiredHeading()).toBeInTheDocument(), SETTLE);
        expect(window.sessionStorage.getItem(REDIRECT_GUARD)).not.toBeNull();

        fireEvent.click(screen.getByRole('button', { name: /sign in again/i }));

        await waitFor(() => expect(signinRedirect).toHaveBeenCalledTimes(2), SETTLE);
        expect(signinRedirect).toHaveBeenLastCalledWith({ state: { returnTo: '/' } });
        expect(window.sessionStorage.getItem(REDIRECT_GUARD)).toBeNull();
      },
      TEST_TIMEOUT,
    );
  });

  describe('A spent session heard by a ladder attempt', () => {
    it(
      'sends a session-bound screen to sign in once, instead of shutting it out',
      async () => {
        await startRestart({ wall: false });
        answers.token = outage;
        renderApp();
        await screen.findByTestId('identity-reconnecting', undefined, SETTLE);

        answers.token = refusal(SESSION_ENDED);
        await waitFor(() => expect(signinRedirect).toHaveBeenCalledTimes(1), LADDER);
        await outlastTheCommitAndItsEffects();

        expect(signinRedirect).toHaveBeenCalledTimes(1);
        expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: LAYOUT_PATH } });
        expect(sessionExpiredHeading()).not.toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );
  });

  describe('The loop guard', () => {
    // The hook's window is 60 s, which it does not export.
    it.each([
      { age: 59_000, outcome: 'shows Session expired instead of redirecting', redirectsAgain: false },
      { age: 61_000, outcome: 'redirects again', redirectsAgain: true },
    ])(
      'A redirect $age ms ago, answered by a spent session, $outcome',
      async ({ age, redirectsAgain }) => {
        await startRestart({ wall: false });
        answers.token = refusal(SESSION_ENDED);
        window.sessionStorage.setItem(REDIRECT_GUARD, String(Date.now() - age));
        renderApp();

        await waitFor(
          () => expect(signinRedirect.mock.calls.length > 0 || sessionExpiredHeading() !== null).toBe(true),
          SETTLE,
        );
        await outlastTheCommitAndItsEffects();

        expect(signinRedirect).toHaveBeenCalledTimes(redirectsAgain ? 1 : 0);
        expect(redirects.length).toBe(redirectsAgain ? 1 : 0);
        expect(sessionExpiredHeading() !== null).toBe(!redirectsAgain);
      },
      TEST_TIMEOUT,
    );
  });
});
