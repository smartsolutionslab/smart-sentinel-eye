import { describe, it, expect } from 'vitest';
import { createRuleSchema } from './rules.schema';

function setVariableRule(variableName: string) {
  return {
    name: 'set-variable',
    triggerSource: 'manual',
    triggerKind: 'LineStop',
    predicate: '$.payload.line == 3',
    actionType: 'SetVariableValue',
    variableName,
    valueExpression: '42',
  };
}

function variableNameIssue(variableName: string) {
  const result = createRuleSchema.safeParse(setVariableRule(variableName));
  return result.success ? undefined : result.error.issues.find((issue) => issue.path[0] === 'variableName');
}

describe('createRuleSchema variable name grammar (the server accepts ASCII letters only)', () => {
  it.each(['oeeLine1', 'a', 'Line_1', 'x_', 'a'.repeat(64)])('Accepts %s', (name) => {
    expect(variableNameIssue(name)).toBeUndefined();
  });

  it.each([
    ['starts with a digit', '1line'],
    ['starts with an underscore', '_line'],
    ['contains a hyphen', 'line-1'],
    ['contains a space', 'line 1'],
    ['contains a dot', 'line.1'],
    ['is longer than 64 characters', 'a'.repeat(65)],
    ['contains an umlaut', 'Füllstand'],
    ['starts with a letter outside ASCII', 'линия1'],
    ['contains a letter outside the basic plane', 'a\u{1D400}'],
    ['starts with a letter outside the basic plane', '\u{1D400}a'],
  ])('Refuses a name that %s', (_label, name) => {
    expect(variableNameIssue(name)).toBeDefined();
  });

  it('Says what the grammar is when it refuses a name', () => {
    expect(variableNameIssue('line-1')?.message).toBe(
      'Variable name must start with a letter A-Z or a-z and contain only such letters, digits, and underscores',
    );
  });

  it('Does not check the name of a rule whose action is not SetVariableValue', () => {
    const result = createRuleSchema.safeParse({
      name: 'highlight',
      triggerSource: 'manual',
      triggerKind: 'LineStop',
      predicate: '$.payload.line == 3',
      actionType: 'HighlightOverlay',
      variableName: '1 bad',
      overlayIdentifier: '0190f2f8-6c5b-7a3c-9d2e-1f2a3b4c5d6e',
      durationMs: 1000,
    });

    expect(result.success).toBe(true);
  });
});
