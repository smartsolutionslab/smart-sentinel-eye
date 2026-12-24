import { useState } from 'react';

interface StoredDraftInput<Draft> {
  /** Names the draft being edited; `undefined` while nothing is. */
  draftKey: string | undefined;
  /** What the form was first filled from. */
  seed: Draft | undefined;
  /** The same draft in the latest read; `undefined` when that read does not hold it as a draft. */
  stored: Draft | undefined;
  /** The chain version of the latest read. */
  version: number | undefined;
  reading: boolean;
  readFailed: boolean;
  isSame: (left: Draft, right: Draft) => boolean;
}

interface StoredDraftState<Draft> {
  draftKey: string | undefined;
  seed: Draft | undefined;
  adopted: Draft | undefined;
  version: number | undefined;
  adoption: 'none' | 'requested' | 'reading';
}

/**
 * Keeps the version a save sends in step with the draft the form was filled from. A later read moves the version only
 * while it holds that same draft, so a save over someone else's draft stays refused until the operator reloads it.
 * State is adjusted during render: an effect would commit one render that pairs the new version with the old draft.
 */
export function useStoredDraft<Draft>({
  draftKey,
  seed,
  stored,
  version,
  reading,
  readFailed,
  isSame,
}: StoredDraftInput<Draft>) {
  const [state, setState] = useState<StoredDraftState<Draft>>({
    draftKey,
    seed,
    adopted: undefined,
    version: undefined,
    adoption: 'none',
  });

  const current: StoredDraftState<Draft> =
    state.draftKey === draftKey && state.seed === seed
      ? state
      : { draftKey, seed, adopted: undefined, version: undefined, adoption: 'none' };

  let { adopted, adoption } = current;
  if (adoption === 'requested' && reading) adoption = 'reading';
  if (adoption === 'reading' && !reading) {
    adoption = 'none';
    if (!readFailed && stored !== undefined) adopted = stored;
  }

  const base = adopted ?? seed;
  const replaced = base !== undefined && stored !== undefined && !isSame(base, stored);
  const baseVersion = replaced && current.version !== undefined ? current.version : version;

  if (
    current !== state ||
    adopted !== current.adopted ||
    adoption !== current.adoption ||
    baseVersion !== current.version
  ) {
    setState({ draftKey, seed, adopted, version: baseVersion, adoption });
  }

  return {
    /** The draft the form should show. */
    draft: base,
    /** The version a save of the form may send. */
    baseVersion,
    /** The stored draft is no longer the one the form was filled from. */
    replaced,
    /** The next read to finish replaces what the form shows. */
    adoptNextRead: () => setState((previous) => ({ ...previous, adoption: 'requested' })),
  };
}
