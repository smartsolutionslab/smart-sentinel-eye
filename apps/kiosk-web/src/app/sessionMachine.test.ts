import { describe, expect, it } from 'vitest';
import { ErrorResponse, ErrorTimeout } from 'oidc-client-ts';
import {
  initialSessionState,
  stepSession,
  type ObservedAuth,
  type SessionEffect,
  type SessionEvent,
  type SessionState,
  type SessionWorld,
} from './sessionMachine';

const world = (overrides: Partial<SessionWorld> = {}): SessionWorld => ({
  loopGuardFresh: false,
  everSignedIn: true,
  hasUser: false,
  grant: 'session-bound',
  returnTo: '/layouts/7',
  ...overrides,
});

const auth = (overrides: Partial<ObservedAuth> = {}): ObservedAuth => ({
  isAuthenticated: false,
  isLoading: false,
  navigating: false,
  error: undefined,
  nullAnswers: 0,
  ...overrides,
});

const outage = new TypeError('Failed to fetch');
const sessionEnded = new ErrorResponse({ error: 'invalid_grant', error_description: 'Token is not active' });
const disabled = new ErrorResponse({ error: 'invalid_grant', error_description: 'User disabled' });

/** Feeds events one after another, collecting every effect in order. */
const play = (events: SessionEvent[], options: { from?: SessionState; world?: SessionWorld } = {}) => {
  let state = options.from ?? initialSessionState;
  const effects: SessionEffect[] = [];
  for (const event of events) {
    const step = stepSession(state, event, options.world ?? world());
    state = step.state;
    effects.push(...step.effects);
  }
  return { state, effects };
};

const logged = (effects: SessionEffect[]) =>
  effects.flatMap((effect) => (effect.type === 'log' ? [effect.transition] : []));
const kinds = (effects: SessionEffect[]) => effects.map((effect) => effect.type);

describe('A failure with a cause', () => {
  it('is recoverable for an absent provider, starts the ladder at attempt one and logs the cause by its name', () => {
    const { state, effects } = play([{ type: 'renew-error', cause: outage }]);

    expect(state).toMatchObject({ verdict: 'recoverable', attempt: 1, ladderRun: 1 });
    expect(effects).toEqual([
      { type: 'log', transition: 'renewal→recoverable', detail: { cause: 'TypeError' } },
      { type: 'arm-ladder', attempt: 1, run: 1 },
    ]);
  });

  it('keeps the ladder where it is when a second recoverable cause arrives', () => {
    const { state, effects } = play([
      { type: 'renew-error', cause: outage },
      { type: 'ladder-answered', run: 1, granted: false },
      { type: 'renew-error', cause: outage },
    ]);

    expect(state.attempt).toBe(2);
    expect(effects.filter((effect) => effect.type === 'arm-ladder')).toHaveLength(2);
  });

  it('is refused for a code that means this screen will not be accepted, and stops the library renewing', () => {
    const { state, effects } = play([{ type: 'renew-error', cause: disabled }]);

    expect(state.verdict).toBe('refused');
    expect(kinds(effects)).toEqual(['log', 'stop-silent-renew']);
    expect(effects[0]).toMatchObject({ detail: { cause: 'invalid_grant' } });
  });

  it('is refused for a wall whose grant outlives the session, even when the session ended', () => {
    const { state } = play([{ type: 'renew-error', cause: sessionEnded }], {
      world: world({ grant: 'outlives-session' }),
    });

    expect(state.verdict).toBe('refused');
  });

  it('is final once refused: a later answer is logged and nothing else moves', () => {
    const refused = play([{ type: 'renew-error', cause: disabled }]);

    const later = play([{ type: 'renew-error', cause: sessionEnded }], { from: refused.state });

    expect(later.state).toBe(refused.state);
    expect(later.effects).toEqual([
      { type: 'log', transition: 'renewal→interactive', detail: { cause: 'invalid_grant' } },
    ]);
  });

  it('asks a session-bound screen to sign in once the session has ended, and does not call that refused', () => {
    const { state, effects } = play([{ type: 'renew-error', cause: sessionEnded }]);

    expect(state).toMatchObject({ verdict: 'interactive', redirecting: true, expired: false });
    expect(effects).toEqual([
      { type: 'log', transition: 'renewal→interactive', detail: { cause: 'invalid_grant' } },
      { type: 'log', transition: 'expired→redirecting', detail: { returnTo: '/layouts/7' } },
      { type: 'redirect', returnTo: '/layouts/7' },
    ]);
  });

  it('shows Session expired instead of redirecting again while the loop guard is fresh', () => {
    const { state, effects } = play([{ type: 'renew-error', cause: sessionEnded }], {
      world: world({ loopGuardFresh: true }),
    });

    expect(state).toMatchObject({ verdict: 'interactive', redirecting: false, expired: true });
    expect(logged(effects)).toEqual(['renewal→interactive', 'expired→final']);
    expect(kinds(effects)).not.toContain('redirect');
  });

  it('stops the ladder when the verdict turns interactive', () => {
    const { effects } = play([
      { type: 'renew-error', cause: outage },
      { type: 'renew-error', cause: sessionEnded },
    ]);

    expect(kinds(effects)).toEqual(['log', 'arm-ladder', 'log', 'log', 'redirect', 'disarm-ladder']);
  });

  it('is not logged at all while a redirect is on its way', () => {
    const redirecting = play([{ type: 'renew-error', cause: sessionEnded }]);

    const later = play([{ type: 'renew-error', cause: outage }], { from: redirecting.state });

    expect(later).toEqual({ state: redirecting.state, effects: [] });
  });

  it('ends a redirect that failed at Session expired, whatever the screen had decided', () => {
    const failed = Object.assign(new Error('discovery timed out'), { source: 'signinRedirect' });
    const refused = play([{ type: 'renew-error', cause: disabled }]);

    const redirecting = play([{ type: 'renew-error', cause: sessionEnded }]);
    const afterRedirect = play([{ type: 'renew-error', cause: failed }], { from: redirecting.state });
    const afterRefusal = play([{ type: 'renew-error', cause: failed }], { from: refused.state });

    expect(afterRedirect.state).toMatchObject({ redirecting: false, expired: true });
    expect(logged(afterRedirect.effects)).toEqual(['expired→final']);
    expect(afterRefusal.state).toMatchObject({ verdict: 'refused', expired: true });
  });

  describe('of a first sign-in that timed out', () => {
    const timeout = new ErrorTimeout('Timed out in fetchWithTimeout');

    it('asks for sign-in, because there is no grant for a ladder to renew', () => {
      const { state } = play([{ type: 'renew-error', cause: timeout }], { world: world({ everSignedIn: false }) });

      expect(state).toMatchObject({ verdict: 'interactive', redirecting: true });
    });

    it.each([
      { why: 'the screen has signed in before', overrides: { everSignedIn: true } },
      { why: 'a grant is stored', overrides: { everSignedIn: false, hasUser: true } },
    ])('stays recoverable when $why', ({ overrides }) => {
      const { state } = play([{ type: 'renew-error', cause: timeout }], { world: world(overrides) });

      expect(state.verdict).toBe('recoverable');
    });
  });
});

describe('A failure with no cause', () => {
  it('asks for sign-in when nothing else has spoken', () => {
    const { state, effects } = play([{ type: 'gateway-gave-up' }]);

    expect(state.redirecting).toBe(true);
    expect(kinds(effects)).toEqual(['log', 'redirect']);
  });

  it.each([
    { why: 'a renewal is out', from: { renewing: true } },
    { why: 'a verdict stands', from: { verdict: 'recoverable' as const } },
    { why: 'a redirect is on its way', from: { redirecting: true } },
  ])('yields when $why', ({ from }) => {
    const start = { ...initialSessionState, ...from };

    const { state, effects } = play([{ type: 'gateway-gave-up' }], { from: start });

    expect(state).toBe(start);
    expect(effects).toEqual([]);
  });
});

describe('What the provider layer shows after a commit', () => {
  it('spends the stored grant once on a restart, and not again', () => {
    const first = play([{ type: 'observed', auth: auth() }]);
    const second = play([{ type: 'observed', auth: auth() }], { from: first.state });

    expect(first.state).toMatchObject({ renewing: true, restartAttempted: true });
    expect(first.effects).toEqual([{ type: 'log', transition: 'restart→silent' }, { type: 'renew' }]);
    expect(second.effects).toEqual([]);
  });

  it.each([
    { why: 'the library is still loading', shown: { isLoading: true } },
    { why: 'a sign-in is under way', shown: { navigating: true } },
    { why: 'the screen has never signed in', shown: {}, overrides: { everSignedIn: false } },
  ])('does not spend a grant while $why', ({ shown, overrides }) => {
    const { effects } = play([{ type: 'observed', auth: auth(shown) }], { world: world(overrides) });

    expect(effects).toEqual([]);
  });

  it('records a session and, once lost mid-run, asks for sign-in instead of renewing', () => {
    const signedIn = play([{ type: 'observed', auth: auth({ isAuthenticated: true }) }]);
    expect(signedIn.state.signedInThisLife).toBe(true);
    expect(kinds(signedIn.effects)).toEqual(['remember-signed-in']);

    const lost = play([{ type: 'observed', auth: auth() }], { from: signedIn.state });

    expect(kinds(lost.effects)).toEqual(['log', 'redirect']);
    expect(lost.state.restartAttempted).toBe(false);
  });

  it('rules on an error once per object, and again for a new one', () => {
    const error = Object.assign(new Error('x'), { innerError: outage });
    const first = play([{ type: 'observed', auth: auth({ error, isLoading: true }) }]);
    const again = play([{ type: 'observed', auth: auth({ error, isLoading: true }) }], { from: first.state });
    const another = play([{ type: 'observed', auth: auth({ error: { ...error }, isLoading: true }) }], {
      from: again.state,
    });

    expect(logged(first.effects)).toEqual(['renewal→recoverable']);
    expect(again.effects).toEqual([]);
    expect(logged(another.effects)).toEqual(['renewal→recoverable']);
  });

  describe('a renewal that resolved null', () => {
    const renewing = () => play([{ type: 'renewal-started' }, { type: 'renewal-empty' }]);

    it('is not ruled on before the commit that counts it', () => {
      const { state, effects } = play([{ type: 'observed', auth: auth({ isAuthenticated: true, nullAnswers: 0 }) }], {
        from: renewing().state,
      });

      expect(state.renewing).toBe(true);
      expect(kinds(effects)).toEqual(['remember-signed-in']);
    });

    it('lets the cause in that commit decide, so a refusal is never redirected', () => {
      const error = Object.assign(new Error('x'), { innerError: disabled });

      const { state, effects } = play(
        [{ type: 'observed', auth: auth({ isAuthenticated: true, error, nullAnswers: 1 }) }],
        { from: renewing().state },
      );

      expect(state).toMatchObject({ verdict: 'refused', renewing: false, nullAnswersRuled: 1 });
      expect(kinds(effects)).not.toContain('redirect');
    });

    it('asks for sign-in when the commit carries no cause, once the renewal is settled', () => {
      const { state, effects } = play([{ type: 'observed', auth: auth({ isAuthenticated: true, nullAnswers: 1 }) }], {
        from: renewing().state,
      });

      expect(state).toMatchObject({ renewing: false, redirecting: true });
      expect(kinds(effects)).toEqual(['remember-signed-in', 'log', 'redirect']);
    });
  });
});

describe('A token that expires', () => {
  it('starts one renewal, which is also the restart’s only attempt', () => {
    const expired = play([{ type: 'token-expired' }]);
    const observed = play([{ type: 'observed', auth: auth() }], { from: expired.state });

    expect(expired.effects).toEqual([{ type: 'renew' }]);
    expect(expired.state).toMatchObject({ renewing: true, restartAttempted: true });
    expect(observed.effects).toEqual([]);
  });

  it.each([
    { why: 'a renewal is out', from: { renewing: true } },
    { why: 'a verdict stands', from: { verdict: 'refused' as const } },
    { why: 'a redirect is on its way', from: { redirecting: true } },
  ])('starts nothing when $why', ({ from }) => {
    const { effects } = play([{ type: 'token-expired' }], { from: { ...initialSessionState, ...from } });

    expect(effects).toEqual([]);
  });
});

describe('The answer to a renewal the screen started', () => {
  it('frees the slot when granted', () => {
    const { state } = play([{ type: 'renewal-started' }, { type: 'renewal-granted' }]);

    expect(state.renewing).toBe(false);
  });

  it('frees the slot and rules on the cause when rejected', () => {
    const { state, effects } = play([{ type: 'renewal-started' }, { type: 'renewal-rejected', cause: outage }]);

    expect(state).toMatchObject({ renewing: false, verdict: 'recoverable' });
    expect(logged(effects)).toEqual(['renewal→recoverable']);
  });
});

describe('The ladder', () => {
  const outageOnce = [{ type: 'renew-error', cause: outage }] satisfies SessionEvent[];

  it('advances the attempt and arms the next wait when an attempt is not granted', () => {
    const { state, effects } = play([...outageOnce, { type: 'ladder-answered', run: 1, granted: false }]);

    expect(state).toMatchObject({ attempt: 2, ladderRun: 2 });
    expect(effects.at(-1)).toEqual({ type: 'arm-ladder', attempt: 2, run: 2 });
  });

  it('clears the verdict and logs the recovery with the attempt it was on when granted', () => {
    const { state, effects } = play([...outageOnce, { type: 'ladder-answered', run: 1, granted: true }]);

    expect(state).toMatchObject({ verdict: undefined, attempt: 0 });
    expect(effects.at(-2)).toEqual({ type: 'log', transition: 'renewal→recovered', detail: { attempt: 1 } });
    expect(effects.at(-1)).toEqual({ type: 'disarm-ladder' });
  });

  it('logs no recovery for a grant that lands after the refusal', () => {
    const armed = play(outageOnce);
    const refused = play([{ type: 'renew-error', cause: disabled }], { from: armed.state });

    const late = play([{ type: 'ladder-answered', run: 1, granted: true }], { from: refused.state });

    expect(late).toEqual({ state: refused.state, effects: [] });
  });

  it('ignores an answer from a wait that has been replaced', () => {
    const { state, effects } = play([
      ...outageOnce,
      { type: 'try-now' },
      { type: 'ladder-answered', run: 1, granted: false },
    ]);

    expect(state.attempt).toBe(0);
    expect(effects.filter((effect) => effect.type === 'arm-ladder')).toEqual([
      { type: 'arm-ladder', attempt: 1, run: 1 },
      { type: 'arm-ladder', attempt: 0, run: 2 },
    ]);
  });

  it('lets the replacement act on the answer it shares with the attempt it replaced, once', () => {
    const { state, effects } = play([
      ...outageOnce,
      { type: 'try-now' },
      { type: 'ladder-answered', run: 1, granted: false },
      { type: 'ladder-answered', run: 2, granted: false },
    ]);

    expect(state).toMatchObject({ attempt: 1, ladderRun: 3 });
    expect(effects.at(-1)).toEqual({ type: 'arm-ladder', attempt: 1, run: 3 });
  });

  it('arms nothing for Try now when there is no ladder', () => {
    const { state, effects } = play([{ type: 'try-now' }]);

    expect(state.attempt).toBe(0);
    expect(effects).toEqual([]);
  });

  it('arms again, under a new name, when the screen is mounted again with the ladder running', () => {
    const { state, effects } = play([
      ...outageOnce,
      { type: 'started' },
      { type: 'ladder-answered', run: 1, granted: false },
    ]);

    expect(state.attempt).toBe(1);
    expect(effects.filter((effect) => effect.type === 'arm-ladder')).toEqual([
      { type: 'arm-ladder', attempt: 1, run: 1 },
      { type: 'arm-ladder', attempt: 1, run: 2 },
    ]);
  });

  it('arms nothing when the screen is mounted with no ladder running', () => {
    expect(play([{ type: 'started' }]).effects).toEqual([]);
  });
});

describe('A person asking to sign in again', () => {
  it('clears the redirect mark and asks for the sign-in without consulting the guard', () => {
    const redirecting = play([{ type: 'renew-error', cause: sessionEnded }]);

    const { state, effects } = play([{ type: 'retry-sign-in' }], { from: redirecting.state });

    expect(state.redirecting).toBe(false);
    expect(effects).toEqual([{ type: 'sign-in-again', returnTo: '/layouts/7' }]);
  });
});

describe('A failure without a cause on a wall display', () => {
  const wall = (overrides: Partial<SessionWorld> = {}) => world({ grant: 'outlives-session', ...overrides });

  it('ends at Session expired when the gateway gives up, and never redirects', () => {
    const { state, effects } = play([{ type: 'gateway-gave-up' }], { world: wall() });

    expect(state).toMatchObject({ expired: true, redirecting: false });
    expect(kinds(effects)).toEqual(['log']);
    expect(logged(effects)).toEqual(['expired→final']);
  });

  it('ends at Session expired when the session is lost mid-run, and never redirects', () => {
    const { state, effects } = play(
      [
        { type: 'observed', auth: auth({ isAuthenticated: true }) },
        { type: 'observed', auth: auth() },
      ],
      { world: wall() },
    );

    expect(state).toMatchObject({ expired: true, redirecting: false });
    expect(kinds(effects)).not.toContain('redirect');
  });
});

describe('Session expired is a resting state', () => {
  it('does not redirect on a later cause-less event once the loop guard has aged', () => {
    const expired = play([{ type: 'gateway-gave-up' }], { world: world({ loopGuardFresh: true }) });

    const later = play([{ type: 'gateway-gave-up' }], { from: expired.state, world: world({ loopGuardFresh: false }) });

    expect(later).toEqual({ state: expired.state, effects: [] });
  });

  it('gives way to the wall when a renewal is granted after all', () => {
    const outOfReach = play([{ type: 'renew-error', cause: outage }]);
    const expired = play([{ type: 'renew-error', cause: sessionEnded }], {
      from: outOfReach.state,
      world: world({ loopGuardFresh: true }),
    });
    expect(expired.state.expired).toBe(true);

    const { state } = play([{ type: 'ladder-answered', run: 1, granted: true }], { from: expired.state });

    expect(state).toMatchObject({ verdict: undefined, expired: false });
  });
});

describe('A grant that arrives while Session expired is shown', () => {
  const wall = world({ grant: 'outlives-session' });

  it('gives the wall back although nothing of ours asked for it', () => {
    const expired = play([{ type: 'gateway-gave-up' }], { world: wall });
    expect(expired.state.expired).toBe(true);

    const { state, effects } = play([{ type: 'grant-loaded' }], { from: expired.state, world: wall });

    expect(state).toMatchObject({ verdict: undefined, expired: false });
    expect(logged(effects)).toEqual(['renewal→recovered']);
  });

  it('leaves a refused screen refused', () => {
    const refused = play([{ type: 'renew-error', cause: disabled }], { world: wall });

    expect(play([{ type: 'grant-loaded' }], { from: refused.state, world: wall })).toEqual({
      state: refused.state,
      effects: [],
    });
  });

  it('does not touch a ladder that is still climbing', () => {
    const climbing = play([{ type: 'renew-error', cause: outage }], { world: wall });

    expect(play([{ type: 'grant-loaded' }], { from: climbing.state, world: wall })).toEqual({
      state: climbing.state,
      effects: [],
    });
  });
});

describe('A lost session and its cause in one commit', () => {
  it('is ruled by the cause, not redirected before it is read', () => {
    const signedIn = play([{ type: 'observed', auth: auth({ isAuthenticated: true }) }]);

    const { state, effects } = play([{ type: 'observed', auth: auth({ error: disabled }) }], { from: signedIn.state });

    expect(state).toMatchObject({ verdict: 'refused', redirecting: false });
    expect(kinds(effects)).not.toContain('redirect');
  });
});
