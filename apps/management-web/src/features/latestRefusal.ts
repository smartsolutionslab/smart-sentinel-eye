interface MutationOutcome {
  error?: unknown;
  startedTimeStamp?: number;
}

// The notice speaks for the change started last, so a change started after a refusal retires it.
export function latestRefusal(...outcomes: MutationOutcome[]): unknown {
  const startedAt = (outcome: MutationOutcome) => outcome.startedTimeStamp ?? 0;
  const refused = outcomes.filter((outcome) => outcome.error !== undefined);
  const latest = refused.reduce<MutationOutcome | undefined>(
    (found, outcome) => (found === undefined || startedAt(outcome) > startedAt(found) ? outcome : found),
    undefined,
  );
  if (latest === undefined) return undefined;
  const startedSince = outcomes.some((outcome) => startedAt(outcome) > startedAt(latest));
  return startedSince ? undefined : latest.error;
}
