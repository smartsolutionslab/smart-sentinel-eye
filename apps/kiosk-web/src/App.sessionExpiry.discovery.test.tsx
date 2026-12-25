import { beforeEach, describe, expect, it, vi } from 'vitest';
import { screen, waitFor } from '@testing-library/react';
import {
  LADDER,
  SETTLE,
  TEST_TIMEOUT,
  answers,
  countEvents,
  discoveries,
  freshScreenPerTest,
  hang,
  manager,
  outage,
  providerRequests,
  renderApp,
  renewSession,
  signinRedirect,
  startAsConfiguredForProduction,
  startRestartAsConfiguredForProduction,
  stillOut,
  verdictsLogged,
  wall,
} from './test/sessionExpiryHarness';

describe('A renewal that has to ask for discovery first', () => {
  freshScreenPerTest();

  describe('A renewal that has to ask for discovery first', () => {
    const boundMs = () => manager.settings.silentRequestTimeoutInSeconds * 1000;
    const withinTheBound = () => ({ timeout: boundMs() + 2_000 });

    beforeEach(() => {
      answers.discovery = hang;
      answers.token = hang;
    });

    it(
      'A wall restarted from storage whose discovery hangs ends its restart attempt within the bound',
      async () => {
        await startRestartAsConfiguredForProduction({ wall: true });
        renderApp();
        await waitFor(() => expect(providerRequests().length).toBeGreaterThan(0), SETTLE);

        await waitFor(() => expect(stillOut(), 'requests still out after the bound').toBe(0), withinTheBound());
        await screen.findByTestId('identity-reconnecting', undefined, SETTLE);
        expect(signinRedirect).not.toHaveBeenCalled();
      },
      TEST_TIMEOUT,
    );

    it(
      'A ladder attempt whose discovery hangs ends within the bound and the ladder carries on',
      async () => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startRestartAsConfiguredForProduction({ wall: false });
        // Both hops, so the restart fails whether or not the configuration skips discovery.
        answers.discovery = outage;
        answers.token = outage;
        renderApp();
        await screen.findByTestId('identity-reconnecting', undefined, SETTLE);
        const beforeTheLadder = providerRequests().length;
        answers.discovery = hang;
        answers.token = hang;

        await waitFor(() => expect(providerRequests().length).toBeGreaterThan(beforeTheLadder), LADDER);
        await waitFor(() => expect(stillOut(), 'requests still out after the bound').toBe(0), withinTheBound());
        await waitFor(() => expect(providerRequests().length).toBeGreaterThan(beforeTheLadder + 1), LADDER);
        expect(signinRedirect).not.toHaveBeenCalled();
      },
      TEST_TIMEOUT,
    );

    it(
      'A wall whose token expires while discovery hangs ends the renewal its expiry starts within the bound',
      async () => {
        await startAsConfiguredForProduction({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
        const expiry = { at: 0 };
        manager.events.addAccessTokenExpired(() => {
          expiry.at = Date.now();
        });
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await waitFor(() => expect(expiry.at).toBeGreaterThan(0), SETTLE);

        await waitFor(
          () =>
            expect(
              providerRequests().filter((request) => request.at >= expiry.at).length,
              'a renewal started by the expiry',
            ).toBeGreaterThan(0),
          SETTLE,
        );
        await waitFor(
          () => expect(stillOut(expiry.at), 'requests the expiry started still out after the bound').toBe(0),
          withinTheBound(),
        );
        expect(signinRedirect).not.toHaveBeenCalled();
        expect(wall.mounted).toBe(1);
      },
      TEST_TIMEOUT,
    );

    it(
      "The gateway's renewal on a screen restored from storage resolves within the bound when discovery hangs",
      async () => {
        await startAsConfiguredForProduction({ wall: false, automaticSilentRenew: false, expiresInSeconds: 3600 });
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        const renewal = { settled: false, value: 'not yet' as unknown };
        void renewSession().then((value) => {
          renewal.settled = true;
          renewal.value = value;
        });

        await waitFor(
          () => expect(renewal.settled, "the gateway's renewal still out after the bound").toBe(true),
          withinTheBound(),
        );
        expect(renewal.value).toBeUndefined();
        expect(stillOut()).toBe(0);
      },
      TEST_TIMEOUT,
    );

    it(
      'A wall whose automatic renewal meets a hanging discovery hands the timeout to the ladder instead of retrying every five seconds',
      async () => {
        await startAsConfiguredForProduction({ wall: true, automaticSilentRenew: true, expiresInSeconds: 61 });
        const renewErrors = countEvents((handler) => manager.events.addSilentRenewError(handler));
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await waitFor(() => expect(discoveries.list.length).toBeGreaterThan(0), SETTLE);

        await waitFor(() => expect(renewErrors.count, 'silentRenewError within the bound').toBeGreaterThan(0), {
          timeout: boundMs() + 3_000,
        });
        expect(manager.settings.maxSilentRenewTimeoutRetries).toBe(0);
        expect(verdictsLogged()).toContain('renewal→recoverable');
        expect(signinRedirect).not.toHaveBeenCalled();
        expect(wall.mounted).toBe(1);
      },
      TEST_TIMEOUT,
    );
  });
});
