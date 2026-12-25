import { z } from 'zod';

// Mirrors RuleName (spec 007 FR-001): lowercase kebab, 2-63 chars.
const ruleNameSchema = z
  .string()
  .trim()
  .min(2, 'Name must be at least 2 characters')
  .max(63, 'Name must be 63 characters or fewer')
  .regex(
    /^[a-z][a-z0-9-]*$/,
    'Name must be lowercase kebab-case: start with a letter, then letters, digits or hyphens',
  );

// RulePredicate: 1-4096 chars of AEL. The grammar itself is validated
// server-side by AelParser — duplicating a parser in the browser would be two
// implementations to keep in step, and the server already returns a parse
// error with its position.
const predicateSchema = z
  .string()
  .trim()
  .min(1, 'Predicate is required')
  .max(4096, 'Predicate must be 4096 characters or fewer');

// Mirrors VariableName.IsValidIdentifier and RuleAction's copy of it: char.IsLetter, then
// char.IsLetterOrDigit or '_', over UTF-16 code units, so a letter outside the basic plane
// (a surrogate pair) is refused as the server refuses it.
function isValidVariableName(name: string): boolean {
  const first = name[0];
  if (first === undefined || !/^\p{L}$/u.test(first)) return false;
  return [...name.slice(1)].every((unit) => unit.length === 1 && /^[\p{L}\p{Nd}_]$/u.test(unit));
}

// Mirror EventIngestion's Source and Kind.
const EVENT_SOURCES: readonly string[] = ['plc', 'inference', 'manual', 'webhook'];
const EVENT_KIND = /^[A-Z][\p{L}\p{Nd}]*$/u;

export const createRuleSchema = z
  .object({
    name: ruleNameSchema,
    // The server stores any trigger, but a rule fires only on an event with exactly this source and kind, so one that no
    // event can have would never fire and say nothing.
    triggerSource: z
      .string()
      .trim()
      .min(1, 'Trigger source is required')
      .refine((source) => source === '' || EVENT_SOURCES.includes(source), {
        message: `Trigger source must be one of ${EVENT_SOURCES.join(', ')}`,
      }),
    triggerKind: z
      .string()
      .trim()
      .min(1, 'Trigger kind is required')
      .max(128, 'Trigger kind must be 128 characters or fewer')
      .refine((kind) => kind === '' || EVENT_KIND.test(kind), {
        message: 'Trigger kind must start with a capital A-Z and contain only letters and digits, e.g. LineStop',
      }),
    predicate: predicateSchema,
    actionType: z.enum(['SetVariableValue', 'HighlightOverlay', 'SwitchWallScene']),
    variableName: z.string().trim().max(64).optional(),
    valueExpression: z.string().trim().max(4096).optional(),
    overlayIdentifier: z.string().uuid('Choose an overlay').optional(),
    durationMs: z.number().int().min(500).max(60_000).optional(),
    wallIdentifier: z.string().trim().min(1).optional(),
    sceneTarget: z.enum(['Next', 'Layout']).optional(),
    targetLayoutIdentifier: z.string().trim().min(1).optional(),
  })
  .superRefine((value, ctx) => {
    // The action tag decides which fields are required — the same rule the
    // server enforces when it builds the RuleAction variant. Exhaustive
    // switch so a fourth variant fails to compile rather than silently
    // falling into the wrong branch (the bug this replaces).
    switch (value.actionType) {
      case 'SetVariableValue': {
        if (!value.variableName) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['variableName'],
            message: 'Variable name is required for SetVariableValue',
          });
        } else if (!isValidVariableName(value.variableName)) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['variableName'],
            message: 'Variable name must start with a letter and contain only letters, digits, and underscores',
          });
        }
        if (!value.valueExpression) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['valueExpression'],
            message: 'Value expression is required for SetVariableValue',
          });
        }
        break;
      }
      case 'HighlightOverlay': {
        if (!value.overlayIdentifier) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['overlayIdentifier'],
            message: 'Overlay is required for HighlightOverlay',
          });
        }
        if (value.durationMs === undefined) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['durationMs'],
            message: 'Duration is required for HighlightOverlay',
          });
        }
        break;
      }
      case 'SwitchWallScene': {
        if (!value.wallIdentifier) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['wallIdentifier'],
            message: 'Wall is required for SwitchWallScene',
          });
        }
        if (!value.sceneTarget) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['sceneTarget'],
            message: 'Target is required for SwitchWallScene',
          });
        }
        if (value.sceneTarget === 'Layout' && !value.targetLayoutIdentifier) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['targetLayoutIdentifier'],
            message: 'Choose a layout when the target is Layout',
          });
        }
        if (value.sceneTarget === 'Next' && value.targetLayoutIdentifier !== undefined) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['targetLayoutIdentifier'],
            message: 'A target layout cannot be set when the target is Next',
          });
        }
        break;
      }
      default: {
        const exhaustive: never = value.actionType;
        void exhaustive;
      }
    }
  });

export type CreateRuleInput = z.infer<typeof createRuleSchema>;

// Sample event for the dry-run panel: must be valid JSON before we ask the
// server to evaluate it, so a typo is caught locally rather than as a 400.
export const dryRunSampleSchema = z.string().superRefine((value, ctx) => {
  try {
    JSON.parse(value);
  } catch (error) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      message: `Not valid JSON: ${(error as Error).message}`,
    });
  }
});
