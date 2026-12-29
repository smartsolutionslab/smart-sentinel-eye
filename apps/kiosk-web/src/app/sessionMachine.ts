import { classifyRenewalFailure, codeOf, type GrantKind, type IdentityFailureVerdict } from './identityFailure';

export interface SessionState {
  /** What the last failed renewal meant. `interactive` is held here so that nothing asks twice, but is never shown. */
  verdict: IdentityFailureVerdict | undefined;
  /** Interactive credentials are required and the loop guard forbids another redirect. */
  expired: boolean;
  /** Where the ladder has got to; zero means try now. */
  attempt: number;
  redirecting: boolean;
  /** A renewal this hook started is out, so the cause it will produce beats anything a cause-less event could say. */
  renewing: boolean;
  /** Renewals that resolved null, as reported; their cause arrives with the commit that counts them. */
  nullAnswers: number;
  nullAnswersRuled: number;
  restartAttempted: boolean;
  signedInThisLife: boolean;
  /** The last error object ruled on, so the same object read again is not ruled on again. */
  lastError: unknown;
  /** Names the ladder timer whose answer may still act. */
  ladderRun: number;
}

export const initialSessionState: SessionState = {
  verdict: undefined,
  expired: false,
  attempt: 0,
  redirecting: false,
  renewing: false,
  nullAnswers: 0,
  nullAnswersRuled: 0,
  restartAttempted: false,
  signedInThisLife: false,
  lastError: undefined,
  ladderRun: 0,
};

/** What the provider layer shows after a commit. */
export interface ObservedAuth {
  isAuthenticated: boolean;
  isLoading: boolean;
  navigating: boolean;
  error: unknown;
  /** The count of null renewals this commit carries; the cause of each was dispatched before it. */
  nullAnswers: number;
}

/** What only the outside world knows, read when the event is handled. */
export interface SessionWorld {
  loopGuardFresh: boolean;
  everSignedIn: boolean;
  hasUser: boolean;
  grant: GrantKind;
  returnTo: string;
}

export type SessionEvent =
  | { type: 'started' }
  | { type: 'observed'; auth: ObservedAuth }
  /** The gateway gave up on a 401 after renewing. */
  | { type: 'gateway-gave-up' }
  | { type: 'renew-error'; cause: unknown }
  | { type: 'token-expired' }
  /** A grant reached the page, whoever asked for it: the library renews on its own too. */
  | { type: 'grant-loaded' }
  | { type: 'renewal-started' }
  | { type: 'renewal-granted' }
  | { type: 'renewal-empty' }
  | { type: 'renewal-rejected'; cause: unknown }
  | { type: 'ladder-answered'; run: number; granted: boolean }
  | { type: 'try-now' }
  | { type: 'retry-sign-in' };

export type SessionEffect =
  | { type: 'log'; transition: string; detail?: Record<string, unknown> }
  | { type: 'redirect'; returnTo: string }
  | { type: 'sign-in-again'; returnTo: string }
  | { type: 'renew' }
  | { type: 'arm-ladder'; attempt: number; run: number }
  | { type: 'disarm-ladder' }
  | { type: 'remember-signed-in' }
  | { type: 'stop-silent-renew' };

export interface SessionStep {
  state: SessionState;
  effects: SessionEffect[];
}

const stay = (state: SessionState): SessionStep => ({ state, effects: [] });

const log = (transition: string, detail?: Record<string, unknown>): SessionEffect => ({
  type: 'log',
  transition,
  detail,
});

const then = (first: SessionStep, next: (state: SessionState) => SessionStep): SessionStep => {
  const second = next(first.state);
  return { state: second.state, effects: [...first.effects, ...second.effects] };
};

// The only place a cause becomes text: the library's error keeps the posted form, refresh token included.
// Goes to the resilience log, never to the wall.
export const describeCause = (cause: unknown): string => {
  if (typeof cause !== 'object' || cause === null) return typeof cause;

  const code = codeOf(cause);
  if (code !== undefined) return code;

  const { name } = cause as { name?: unknown };
  return typeof name === 'string' && name !== '' ? name : 'unknown';
};

const expire = (state: SessionState): SessionStep => ({
  state: { ...state, expired: true },
  effects: [log('expired→final')],
});

const askForSignIn = (state: SessionState, world: SessionWorld): SessionStep => {
  if (world.loopGuardFresh) return expire(state);

  return {
    state: { ...state, redirecting: true },
    effects: [log('expired→redirecting', { returnTo: world.returnTo }), { type: 'redirect', returnTo: world.returnTo }],
  };
};

// Only a person can try again: a redirect that failed never left the page, so nothing is coming back.
const redirectFailed = (state: SessionState): SessionStep => ({
  state: { ...state, redirecting: false, expired: true },
  effects: [log('expired→final')],
});

/**
 * One verdict from two disjoint sources: where a cause exists it decides, and where there is none only the loop
 * guard can speak. They never both decide the same failure, so they cannot disagree.
 */
const ruleOnCause = (state: SessionState, cause: unknown, world: SessionWorld): SessionStep => {
  if ((cause as { source?: unknown } | undefined)?.source === 'signinRedirect') return redirectFailed(state);
  if (state.redirecting) return stay(state);

  // A first sign-in that timed out has no grant for the ladder to renew; only a new sign-in can succeed.
  const verdict: IdentityFailureVerdict =
    !world.hasUser && !world.everSignedIn && describeCause(cause) === 'ErrorTimeout'
      ? 'interactive'
      : classifyRenewalFailure(cause, world.grant);
  const logged = log('renewal→' + verdict, { cause: describeCause(cause) });

  // Refused is terminal for the page; a later answer is logged, not acted on.
  if (state.verdict === 'refused') return { state, effects: [logged] };

  if (verdict === 'interactive') {
    return then({ state: { ...state, verdict }, effects: [logged] }, (next) => askForSignIn(next, world));
  }

  const attempt = verdict === 'recoverable' && state.verdict !== 'recoverable' ? 1 : state.attempt;
  return { state: { ...state, verdict, attempt }, effects: [logged] };
};

// A cause-less event must not pre-empt the cause that is on its way, and "Session expired" waits for a person.
const ruleWithoutCause = (state: SessionState, world: SessionWorld): SessionStep => {
  if (state.redirecting || state.renewing || state.expired || state.verdict !== undefined) return stay(state);
  // Nobody stands at a wall display to answer a credential prompt.
  return world.grant === 'outlives-session' ? expire(state) : askForSignIn(state, world);
};

// The renewal an expiry starts is, on a restart, the stored grant's one attempt: the restart must not send it again.
const startRenewal = (state: SessionState, effects: SessionEffect[]): SessionStep => ({
  state: { ...state, renewing: true, restartAttempted: true },
  effects: [...effects, { type: 'renew' }],
});

const observe = (state: SessionState, auth: ObservedAuth, world: SessionWorld): SessionStep => {
  let step: SessionStep = stay(state);

  if (auth.isAuthenticated) {
    const signedIn = state.signedInThisLife ? state : { ...state, signedInThisLife: true };
    step = { state: signedIn, effects: [{ type: 'remember-signed-in' }] };
  }

  const idle = !auth.isAuthenticated && !auth.isLoading && !auth.navigating && world.everSignedIn;

  // The library will not renew a grant that loaded already expired, so a restarted screen spends its stored one.
  if (idle && !step.state.restartAttempted && !step.state.signedInThisLife) {
    step = then(step, (next) => startRenewal(next, [log('restart→silent')]));
  }

  if (auth.error !== undefined && auth.error !== step.state.lastError) {
    step = then(step, (next) => ruleOnCause({ ...next, lastError: auth.error }, auth.error, world));
  }

  // The rest is ruled after the cause, which the same commit can carry.
  // Only a session lost mid-run; a restart is ruled by its own renewal.
  if (idle && step.state.signedInThisLife) {
    step = then(step, (next) => ruleWithoutCause(next, world));
  }

  if (auth.nullAnswers !== step.state.nullAnswersRuled) {
    step = then(step, (next) =>
      ruleWithoutCause({ ...next, renewing: false, nullAnswersRuled: auth.nullAnswers }, world),
    );
  }

  return step;
};

const answerLadder = (state: SessionState, granted: boolean): SessionStep => {
  if (!granted) return { state: { ...state, attempt: state.attempt + 1 }, effects: [] };
  // A renewal that started before the refusal can still land after it.
  if (state.verdict === 'refused') return stay(state);

  return {
    state: { ...state, verdict: undefined, attempt: 0, expired: false },
    effects: [log('renewal→recovered', { attempt: state.attempt })],
  };
};

// ADR-0133: a granted renewal moves "Session expired" on, and no ladder runs there to notice one.
const loadGrant = (state: SessionState): SessionStep => {
  if (!state.expired || state.verdict === 'refused') return stay(state);

  return {
    state: { ...state, verdict: undefined, attempt: 0, expired: false },
    effects: [log('renewal→recovered')],
  };
};

const reduce = (state: SessionState, event: SessionEvent, world: SessionWorld): SessionStep => {
  switch (event.type) {
    case 'started':
      return state.verdict === 'recoverable' ? armLadder(state, []) : stay(state);
    case 'observed':
      return observe(state, event.auth, world);
    case 'gateway-gave-up':
      return ruleWithoutCause(state, world);
    case 'renew-error':
      return ruleOnCause(state, event.cause, world);
    case 'token-expired':
      return state.redirecting || state.verdict !== undefined || state.renewing ? stay(state) : startRenewal(state, []);
    case 'grant-loaded':
      return loadGrant(state);
    case 'renewal-started':
      return stay({ ...state, renewing: true });
    case 'renewal-granted':
      return stay({ ...state, renewing: false });
    case 'renewal-empty':
      return stay({ ...state, nullAnswers: state.nullAnswers + 1 });
    case 'renewal-rejected':
      return ruleOnCause({ ...state, renewing: false }, event.cause, world);
    case 'ladder-answered':
      // An attempt that Try now replaced can share its answer with its replacement, which acts on it.
      return event.run === state.ladderRun ? answerLadder(state, event.granted) : stay(state);
    case 'try-now':
      return stay({ ...state, attempt: 0 });
    case 'retry-sign-in':
      return {
        state: { ...state, redirecting: false },
        effects: [{ type: 'sign-in-again', returnTo: world.returnTo }],
      };
  }
};

const armLadder = (state: SessionState, effects: SessionEffect[]): SessionStep => {
  const run = state.ladderRun + 1;
  return {
    state: { ...state, ladderRun: run },
    effects: [...effects, { type: 'arm-ladder', attempt: state.attempt, run }],
  };
};

/** The ladder timer follows the verdict and the attempt; a refused screen also stops the library's own renewal. */
const follow = (before: SessionState, step: SessionStep): SessionStep => {
  const { state } = step;
  const effects = [...step.effects];

  if (state.verdict === 'refused' && before.verdict !== 'refused') effects.push({ type: 'stop-silent-renew' });

  if (state.verdict !== 'recoverable') {
    if (before.verdict === 'recoverable') effects.push({ type: 'disarm-ladder' });
    return { state, effects };
  }

  const moved = before.verdict !== 'recoverable' || before.attempt !== state.attempt;
  return moved ? armLadder(state, effects) : { state, effects };
};

export const stepSession = (state: SessionState, event: SessionEvent, world: SessionWorld): SessionStep =>
  follow(state, reduce(state, event, world));
