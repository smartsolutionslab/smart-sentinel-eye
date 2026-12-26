import { describe, expect, it, vi } from 'vitest';
import { screen, waitFor } from '@testing-library/react';
import {
  LADDER,
  LAYOUT_PATH,
  SESSION_ENDED,
  SETTLE,
  TEST_TIMEOUT,
  answers,
  byBound,
  countEvents,
  expectNeverRedirectedAndStillRefused,
  failAutomaticRenewal,
  freshScreenPerTest,
  hold,
  manager,
  notAuthorized,
  outage,
  outlastTheCommitAndItsEffects,
  reconnecting,
  redirected,
  refusal,
  refusalBody,
  releaseEveryPendingRequest,
  renderApp,
  renewSession,
  requests,
  sessionExpiredHeading,
  settleOnAnOutcome,
  signinRedirect,
  startManager,
  startRestart,
  transitions,
  verdictsLogged,
} from './test/sessionExpiryHarness';

describe('What a refused renewal means for the screen', () => {
  freshScreenPerTest();

  describe('The session-ended answer is matched exactly, on the code and the description', () => {
    // Guards: green before and after. Any other description stays refused.
    it.each([
      { name: 'lower case', description: 'token is not active' },
      { name: 'upper case', description: 'TOKEN IS NOT ACTIVE' },
      { name: 'leading space', description: ' Token is not active' },
      { name: 'trailing space', description: 'Token is not active ' },
      { name: 'trailing full stop', description: 'Token is not active.' },
      { name: 'a longer description containing it', description: 'Refresh token is not active' },
      { name: 'a localised provider', description: 'Token ist nicht aktiv' },
      { name: 'an offline session that ended', description: 'Offline session not active' },
      { name: 'an empty description', description: '' },
      { name: 'no description at all', description: undefined },
    ])('A non-wall screen refused with invalid_grant and $name stays not authorized', async ({ description }) => {
      await failAutomaticRenewal(
        { wall: false, automaticSilentRenew: true, expiresInSeconds: 61 },
        refusal(description),
      );

      expectNeverRedirectedAndStillRefused();
      expect(verdictsLogged().every((verdict) => verdict === 'renewal→refused')).toBe(true);
    });

    // Guard: the description alone is not the rule; the code is half of it.
    it('A non-wall screen whose client is refused with the session-ended description stays not authorized', async () => {
      await failAutomaticRenewal(
        { wall: false, automaticSilentRenew: true, expiresInSeconds: 61 },
        refusal(SESSION_ENDED, 'invalid_client'),
      );

      expectNeverRedirectedAndStillRefused();
    });

    // Guards: an answer the classifier calls recoverable stays recoverable,
    // whatever its description says.
    it.each([
      { name: 'the description sent as the code', description: undefined, code: SESSION_ENDED },
      { name: 'a temporary refusal', description: SESSION_ENDED, code: 'temporarily_unavailable' },
      { name: 'the code in upper case', description: SESSION_ENDED, code: 'INVALID_GRANT' },
    ])(
      'A non-wall screen answered with $name keeps trying and is not sent to sign in',
      async ({ description, code }) => {
        await failAutomaticRenewal(
          { wall: false, automaticSilentRenew: true, expiresInSeconds: 61 },
          refusal(description, code),
        );

        expect(signinRedirect).not.toHaveBeenCalled();
        expect(verdictsLogged().every((verdict) => verdict === 'renewal→recoverable')).toBe(true);
        expect(screen.getByTestId('wall-stand-in')).toBeInTheDocument();
      },
    );
  });

  describe('A wall is told apart by its configured scope', () => {
    // Guards: green before and after. A4: the configured scope decides, read as a set of words.
    it.each([
      { name: 'its offline scope first', scope: 'offline_access openid', grantScope: undefined },
      {
        name: 'a further scope after its offline scope',
        scope: 'openid offline_access profile',
        grantScope: undefined,
      },
      { name: 'a stored grant that does not echo the offline scope', scope: undefined, grantScope: 'openid' },
    ])(
      'A wall display configured with $name and refused as session-ended is not redirected',
      async ({ scope, grantScope }) => {
        await failAutomaticRenewal(
          { wall: true, automaticSilentRenew: true, expiresInSeconds: 61, scope, grantScope },
          refusal(SESSION_ENDED),
        );

        expectNeverRedirectedAndStillRefused();
      },
    );

    // Red on unfixed: the not-authorized screen. A wrong fix that reads the
    // grant's scope rather than the configuration stays refused here.
    it('A non-wall screen whose stored grant happens to carry the offline scope is still sent to sign in', async () => {
      await failAutomaticRenewal(
        { wall: false, automaticSilentRenew: true, expiresInSeconds: 61, grantScope: 'openid offline_access' },
        refusal(SESSION_ENDED),
      );
      await outlastTheCommitAndItsEffects();

      expect(signinRedirect).toHaveBeenCalledTimes(1);
      expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: LAYOUT_PATH } });
      expect(sessionExpiredHeading()).not.toBeInTheDocument();
      expect(notAuthorized()).not.toBeInTheDocument();
    });
  });

  describe('A grant without a refresh token renews through the hidden frame', () => {
    // The library's own frame needs a browser that loads it; this one answers as Keycloak does.
    const answerTheFrameWith = (error: string) => {
      const frames = (manager as unknown as { _iframeNavigator: { prepare: () => Promise<unknown> } })._iframeNavigator;
      return vi.spyOn(frames, 'prepare').mockImplementation(() =>
        Promise.resolve({
          navigate: ({ state }: { state: string }) =>
            Promise.resolve({ url: `http://localhost/?error=${error}&state=${encodeURIComponent(state)}` }),
          close: () => undefined,
        }),
      );
    };

    const dropTheRefreshToken = async () => {
      const user = await manager.getUser();
      if (user === null) throw new Error('no grant was seeded');
      user.refresh_token = undefined;
      await manager.storeUser(user);
    };

    it.each(['login_required', 'interaction_required'])(
      'A non-wall screen whose provider answers %s is sent to sign in once and does not keep reconnecting',
      async (error) => {
        await startRestart({ wall: false });
        await dropTheRefreshToken();
        const frame = answerTheFrameWith(error);
        renderApp();

        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expect(frame).toHaveBeenCalledTimes(1);
        expect(signinRedirect).toHaveBeenCalledTimes(1);
        expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: LAYOUT_PATH } });
        expect(reconnecting()).not.toBeInTheDocument();
      },
    );

    it('A wall whose provider answers login_required keeps reconnecting', async () => {
      await startRestart({ wall: true });
      await dropTheRefreshToken();
      answerTheFrameWith('login_required');
      renderApp();

      await settleOnAnOutcome();
      await outlastTheCommitAndItsEffects();

      expect(signinRedirect).not.toHaveBeenCalled();
      expect(reconnecting()).toBeInTheDocument();
    });
  });

  // A screen the provider shuts out, or a wall, never reaches a sign-in, whichever renewal hears the answer.

  describe('No path sends a wall, a disabled account or a signed-out account to sign in', () => {
    const shutOut = [
      { cause: 'a wall whose grant ended', wall: true, description: SESSION_ENDED },
      { cause: 'a disabled account', wall: false, description: 'User disabled' },
      { cause: 'a wall whose sessions were signed out', wall: true, description: 'Session not active' },
    ];

    // Guards: green before and after.
    it.each(shutOut)(
      'The restart attempt refused for $cause ends not authorized',
      async ({ wall: isWall, description }) => {
        await startRestart({ wall: isWall });
        answers.token = refusal(description);
        renderApp();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expectNeverRedirectedAndStillRefused();
      },
    );

    it.each(shutOut)(
      'A ladder attempt refused for $cause ends not authorized',
      async ({ wall: isWall, description }) => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startRestart({ wall: isWall });
        answers.token = outage;
        renderApp();
        await screen.findByTestId('identity-reconnecting', undefined, SETTLE);

        answers.token = refusal(description);
        await waitFor(() => expect(redirected() || notAuthorized() !== null).toBe(true), LADDER);
        await outlastTheCommitAndItsEffects();

        expectNeverRedirectedAndStillRefused();
      },
      TEST_TIMEOUT,
    );

    it.each(shutOut)(
      "The gateway's renewal refused for $cause ends not authorized",
      async ({ wall: isWall, description }) => {
        await startManager({ wall: isWall, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = refusal(description);
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        await expect(renewSession()).resolves.toBeUndefined();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expectNeverRedirectedAndStillRefused();
      },
    );

    // Red on unfixed: the expiry event redirects while the library's renewal is out.
    it.each(shutOut)(
      'The renewal an expiry starts, refused for $cause, ends not authorized',
      async ({ wall: isWall, description }) => {
        await startManager({ wall: isWall, automaticSilentRenew: true, expiresInSeconds: 3 });
        answers.token = byBound({ unbounded: hold, bounded: refusal(description) });
        renderApp();
        const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
        await waitFor(() => expect(redirected() || notAuthorized() !== null).toBe(true), SETTLE);
        await outlastTheCommitAndItsEffects();

        expectNeverRedirectedAndStillRefused();
      },
      TEST_TIMEOUT,
    );

    // Guard: green on unfixed. A refused verdict is terminal;
    // a later answer that the session ended must not turn a shut-out screen
    // into a sign-in form.
    it('A screen already shut out is not sent to sign in by a late answer that its session ended', async () => {
      await startManager({ wall: false, automaticSilentRenew: true, expiresInSeconds: 61 });
      let first = true;
      answers.token = (init, request) => {
        if (first) {
          first = false;
          return hold(init, request);
        }
        return refusal('User disabled')(init, request);
      };
      renderApp();
      const renewErrors = countEvents((handler) => manager.events.addSilentRenewError(handler));
      await screen.findByTestId('wall-stand-in', undefined, SETTLE);
      await waitFor(() => expect(requests()).toBe(1), SETTLE);

      await expect(renewSession()).resolves.toBeUndefined();
      await screen.findByTestId('identity-not-authorized', undefined, SETTLE);

      releaseEveryPendingRequest(() => refusalBody(SESSION_ENDED, 'invalid_grant'));
      await waitFor(() => expect(renewErrors.count).toBeGreaterThan(0), SETTLE);
      // The gateway's refusal, then the late answer from the event and from auth.error.
      await waitFor(() => expect(redirected() || verdictsLogged().length >= 3).toBe(true), SETTLE);
      await outlastTheCommitAndItsEffects();

      expect(signinRedirect).not.toHaveBeenCalled();
      expect(transitions()).not.toContain('expired→redirecting');
      expect(notAuthorized()).toBeInTheDocument();
    });
  });

  describe("An administrator's sign-out sends a non-wall screen to sign in through every path", () => {
    const signedOut = 'Session not active';
    const paths = [
      {
        path: 'the restart attempt',
        start: async () => {
          await startRestart({ wall: false });
          answers.token = refusal(signedOut);
          renderApp();
        },
      },
      {
        path: 'a ladder attempt',
        start: async () => {
          vi.spyOn(Math, 'random').mockReturnValue(0.5);
          await startRestart({ wall: false });
          answers.token = outage;
          renderApp();
          await screen.findByTestId('identity-reconnecting', undefined, SETTLE);
          answers.token = refusal(signedOut);
          await waitFor(() => expect(redirected() || notAuthorized() !== null).toBe(true), LADDER);
        },
      },
      {
        path: "the gateway's renewal",
        start: async () => {
          await startManager({ wall: false, automaticSilentRenew: false, expiresInSeconds: 3600 });
          answers.token = refusal(signedOut);
          renderApp();
          await screen.findByTestId('wall-stand-in', undefined, SETTLE);
          await expect(renewSession()).resolves.toBeUndefined();
        },
      },
      {
        path: 'the renewal an expiry starts',
        start: async () => {
          await startManager({ wall: false, automaticSilentRenew: true, expiresInSeconds: 3 });
          answers.token = byBound({ unbounded: hold, bounded: refusal(signedOut) });
          renderApp();
          const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
          await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
        },
      },
    ];

    it.each(paths)(
      'A non-wall screen whose sessions were signed out, heard by $path, is sent to sign in once',
      async ({ start }) => {
        await start();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expect(signinRedirect).toHaveBeenCalledTimes(1);
        expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: LAYOUT_PATH } });
        expect(notAuthorized()).not.toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );
  });
});
