import { useState } from 'react';
import type { Layout, LayoutRevision } from '@smart-sentinel-eye/shared/api/layouts.api';
import type { LayoutEditTarget } from './layoutEditTarget';

interface DraftRead {
  currentChain: Layout | undefined;
  chainFetching: boolean;
  chainFailed: boolean;
  requestId: string | undefined;
}

interface OpenState {
  key: string;
  openedOn: string | undefined;
  seed: LayoutRevision | undefined;
  notDraft: boolean;
}

const NOT_OPEN = { seed: undefined, notDraft: false } as const;

/**
 * Seeds the designer once per open, from the dialog's first fresh read that holds the revision as a draft. No later
 * read re-seeds it, any fresh read can latch `notDraft`, and once latched no read seeds, so the designer stays locked
 * with Save. The version Save sends follows every successful read,
 * outside this hook (ADR-0113). Adjusts state during render, as `OverlayEditPage`: an effect would commit one unseeded
 * render.
 */
export function useDraftSeed(editTarget: LayoutEditTarget | undefined, read: DraftRead) {
  const { currentChain, chainFetching, chainFailed, requestId } = read;
  const [state, setState] = useState<OpenState | null>(null);

  if (editTarget === undefined) {
    if (state !== null) setState(null);
    return NOT_OPEN;
  }

  const key = `${editTarget.layoutIdentifier}/${editTarget.revisionNumber}`;
  const settled = currentChain !== undefined && !chainFetching && !chainFailed;
  // A warm reopen renders the cached read once, settled, before the forced re-read starts:
  // that read is not the dialog's own.
  const current: OpenState =
    state?.key === key ? state : { key, openedOn: settled ? requestId : undefined, seed: undefined, notDraft: false };

  let { seed, notDraft } = current;
  const fresh = settled && (current.openedOn === undefined || requestId !== current.openedOn);
  if (fresh) {
    const target = currentChain.revisions.find((revision) => revision.revisionNumber === editTarget.revisionNumber);
    if (target?.state !== 'Draft') notDraft = true;
    else if (!notDraft) seed ??= target;
  }

  if (current !== state || seed !== current.seed || notDraft !== current.notDraft) {
    setState({ ...current, seed, notDraft });
  }
  return { seed, notDraft };
}
