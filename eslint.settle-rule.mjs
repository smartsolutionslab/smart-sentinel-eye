// ADR-0150: a test waits for a condition, never for a count. One copy for every app's flat config.
//
// Necessary, not sufficient: ADR-0150 §3 lists what these selectors cannot see. They also catch a counted loop that drives a fake
// forward or awaits an event, which the ADR allows: there, use `// eslint-disable-next-line no-restricted-syntax` with a reason.

import { RESTRICTED_SYNTAX } from './eslint.frontend-imports.mjs';

const SETTLE_SELECTORS = [
  {
    selector:
      "ForStatement[test] AwaitExpression > NewExpression[callee.name='Promise'], " +
      "ForOfStatement AwaitExpression > NewExpression[callee.name='Promise'], " +
      "ForInStatement AwaitExpression > NewExpression[callee.name='Promise']",
    message:
      'A fixed count of timer yields is not a bound on work that advances in ' +
      'another phase of the event loop (ADR-0150). Poll the condition against ' +
      'a wall-clock deadline — waitFor / findBy* / waitUntil — or drain ' +
      'microtasks with flushMicrotasks() if that is genuinely what you need.',
  },
  {
    selector:
      "ExpressionStatement[expression.type='AwaitExpression']" +
      "[expression.argument.type='CallExpression']" +
      '[expression.argument.callee.name=/^(flushConnect|settle|pump|spin)$/]' +
      " + ExpressionStatement:has(CallExpression[callee.name='expect'])",
    message:
      'A fixed-count settle may not immediately precede an assertion ' +
      '(ADR-0150 §2). Driving fakes forward is fine; synchronising an ' +
      'assertion is not. Wait for the condition: waitFor / findBy* / waitUntil.',
  },
];

export const settleRule = {
  files: ['src/**/*.test.{ts,tsx}'],
  rules: { 'no-restricted-syntax': ['error', ...RESTRICTED_SYNTAX, ...SETTLE_SELECTORS] },
};
