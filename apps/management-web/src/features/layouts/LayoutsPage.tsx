import {
  layoutsApi,
  useArchiveRevisionMutation,
  useBranchDraftRevisionMutation,
  useListLayoutsQuery,
  usePublishRevisionMutation,
  useRevertRevisionMutation,
  type Layout,
  type LayoutRevision,
  type LayoutRevisionState,
} from '@smart-sentinel-eye/shared/api/layouts.api';
import {
  CONFLICT_FALLBACK,
  isConflict,
  isStaleConflict,
  problemDetail,
} from '@smart-sentinel-eye/shared/api/problemDetail';
import { revisionSummary } from '@smart-sentinel-eye/shared/format/revisionSummary';
import { FaultNotice } from '@smart-sentinel-eye/shared/ui/composites/FaultNotice';
import { RetryBanner } from '@smart-sentinel-eye/shared/ui/composites/RetryBanner';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { LinkButton } from '@smart-sentinel-eye/shared/ui/primitives/LinkButton';
import { DropdownMenu, type MenuEntry } from '@smart-sentinel-eye/shared/ui/primitives/DropdownMenu';
import { useRevocationFallback } from '@smart-sentinel-eye/shared/hooks';
import { useState } from 'react';
import { RevisionActionConfirmation } from '../RevisionActionConfirmation';
import { PageHeading } from '../PageHeading';
import { StateFilter, labelled } from '../StateFilter';
import { useConfirmTarget } from '../useConfirmTarget';
import { useFocusAfterAction } from '../useFocusAfterAction';
import { useHeadingFocus } from '../useHeadingFocus';
import { chainView } from '../chainView';
import { latestRefusal } from '../latestRefusal';
import { LayoutEditorDialog, type LayoutEditTarget } from './LayoutEditorDialog';

const STATE_FILTERS = labelled<LayoutRevisionState | 'All'>(['All', 'Draft', 'Published', 'Archived']);

export function LayoutsPage() {
  const { headingRef, focusHeading } = useHeadingFocus();
  const [createOpen, setCreateOpen] = useState(false);
  const [editTarget, setEditTarget] = useState<LayoutEditTarget>();
  const [filter, setFilter] = useState<LayoutRevisionState | 'All'>('All');
  // Spec 036, narrowed by spec 038. The `published` flag is gone: Archive is
  // offered only when a live revision exists and targets that revision, so the
  // flag was true every time this opened. A flag that is always true is worse
  // than no flag — it reads as a live condition and invites a caller to pass
  // false. The case it used to cover is now a different confirmation entirely.
  const archiveFor = useConfirmTarget<{
    layoutIdentifier: string;
    name: string;
    revisionNumber: number;
    version: number;
  }>();
  const revertFor = useConfirmTarget<{
    layoutIdentifier: string;
    name: string;
    revisionNumber: number;
    version: number;
  }>();
  // Spec 038 FR-005. Its own state, because it is its own action on its own
  // revision. `liveRevision` is undefined when nothing is published, which
  // decides whether the confirmation can honestly reassure the operator that
  // the layout stays as it is.
  const discardFor = useConfirmTarget<{
    layoutIdentifier: string;
    name: string;
    revisionNumber: number;
    version: number;
    liveRevision: number | undefined;
  }>();

  // Spec 317 (#2751): strikes need a refresh, and a passive tab otherwise
  // never refetches on its own.
  const {
    data: fetched,
    isLoading,
    isFetching,
    error,
    refetch,
    requestId,
  } = useListLayoutsQuery(undefined, {
    refetchOnFocus: true,
  });

  // Spec 310 (#2725). Three consecutive 403 refreshes take the stale rows off
  // screen, leaving only the existing failure banner.
  const refused = useRevocationFallback(
    'layouts',
    { error, isFetching, requestId },
    {
      endpoint: layoutsApi.endpoints.listLayouts,
      args: undefined,
    },
  );
  const data = refused ? undefined : fetched;

  const [publishRevision, publishState] = usePublishRevisionMutation();
  const [archiveRevision, archiveState] = useArchiveRevisionMutation();
  const [branchDraft, branchState] = useBranchDraftRevisionMutation();
  const [revertRevision, revertState] = useRevertRevisionMutation();

  const { isLoading: publishing } = publishState;
  const { isLoading: archiving } = archiveState;
  const { isLoading: branching } = branchState;
  const { isLoading: reverting } = revertState;

  const mutationError = latestRefusal(publishState, archiveState, branchState, revertState);

  const chains = data?.chains ?? [];
  const visible = filter === 'All' ? chains : chains.filter((c) => containsRevisionIn(c, filter));

  const { track, rowNameRef } = useFocusAfterAction(
    visible.map((chain) => ({ key: chain.layoutIdentifier, revisions: chain.revisions })),
    focusHeading,
    isFetching,
  );

  // Edit-after-publish (US4): branch a new draft off the baseline, then open the
  // designer pre-loaded with that baseline's grid + tiles. The branch copies the
  // baseline verbatim, so the new draft's revision number is the baseline's + 1
  // (the returned number).
  //
  // Spec 037: `baseline` is the chain's newest revision, which is the Published
  // one on the ordinary path and the newest Archived one when recovering a
  // stranded chain (ADR-0121). The server picks the same revision by the same
  // rule; this only decides what the designer opens with. The parameter was
  // called `published` before, which was never quite what the call site passed.
  const onEdit = async (chain: Layout, baseline: LayoutRevision) => {
    const result = await branchDraft({ layoutIdentifier: chain.layoutIdentifier, version: chain.version });
    if ('error' in result) return;
    setEditTarget({
      layoutIdentifier: chain.layoutIdentifier,
      revisionNumber: result.data,
      name: chain.name,
      grid: { rows: baseline.gridRows, cols: baseline.gridCols },
      tiles: baseline.tiles,
    });
  };

  const onEditDraft = (chain: Layout, draft: LayoutRevision) =>
    setEditTarget({
      layoutIdentifier: chain.layoutIdentifier,
      revisionNumber: draft.revisionNumber,
      name: chain.name,
      grid: { rows: draft.gridRows, cols: draft.gridCols },
      tiles: draft.tiles,
    });

  return (
    <section className="p-6">
      <header className="flex items-center justify-between mb-6">
        <PageHeading ref={headingRef}>Layouts</PageHeading>
        <Button onClick={() => setCreateOpen(true)}>New layout</Button>
      </header>

      <StateFilter options={STATE_FILTERS} value={filter} onChange={setFilter} className="mb-4 flex gap-2" />

      <RetryBanner
        failed={error !== undefined}
        retrying={isFetching}
        onRecovered={focusHeading}
        message="Could not load layouts."
        onRetry={() => refetch()}
      />

      {mutationError !== undefined && (
        <FaultNotice>
          {problemDetail(
            mutationError,
            isStaleConflict(mutationError) ? CONFLICT_FALLBACK : 'Could not apply that change.',
          )}{' '}
          {isConflict(mutationError) && (
            // Reload, never retry: retrying replays the same stale intent over
            // whoever wrote in between.
            <LinkButton onClick={() => void refetch()}>Reload</LinkButton>
          )}
        </FaultNotice>
      )}

      {(isLoading || isFetching) && <p className="text-sm text-fg-muted">Loading…</p>}

      {data !== undefined && visible.length === 0 && <p className="text-sm text-fg-muted">No layouts to show.</p>}

      <ul className="flex flex-col gap-2">
        {visible.map((chain) => {
          // Spec 038: read the CHAIN, not its newest revision. A chain is not
          // its newest revision, and deciding from `newest` left a live wall
          // under a discarded draft offering nothing at all, and an Archive
          // button that archived a draft while promising the wall was going
          // out of service.
          const { live, draft, newest, summarised, fullyArchived } = chainView(chain.revisions);
          const disabled = publishing || archiving || branching || reverting;

          // Discard draft, Revert and Archive move behind one "More actions"
          // trigger per row. Publish, Edit draft and Edit (new draft) stay
          // inline, below.
          const moreActions: MenuEntry[] = [];
          if (draft !== undefined) {
            moreActions.push({
              kind: 'item',
              label: 'Discard draft',
              disabled,
              onSelect: () =>
                discardFor.ask({
                  layoutIdentifier: chain.layoutIdentifier,
                  name: chain.name,
                  revisionNumber: draft.revisionNumber,
                  version: chain.version,
                  liveRevision: live?.revisionNumber,
                }),
            });
          }
          if (live !== undefined) {
            moreActions.push({
              kind: 'item',
              label: 'Revert',
              disabled,
              onSelect: () =>
                revertFor.ask({
                  layoutIdentifier: chain.layoutIdentifier,
                  name: chain.name,
                  revisionNumber: live.revisionNumber,
                  version: chain.version,
                }),
            });
            // Archive targets the LIVE revision. It used to target `newest`,
            // so on a chain with an open draft it archived the draft while
            // the confirmation said the layout was going out of service.
            // Both requests succeed, which is why that went unnoticed.
            moreActions.push({
              kind: 'item',
              label: 'Archive',
              variant: 'danger',
              disabled,
              onSelect: () =>
                archiveFor.ask({
                  layoutIdentifier: chain.layoutIdentifier,
                  name: chain.name,
                  revisionNumber: live.revisionNumber,
                  version: chain.version,
                }),
            });
          }

          return (
            <li key={chain.layoutIdentifier} className="rounded-md border border-fg-muted/30 bg-bg-elevated px-4 py-3">
              <header className="flex items-center justify-between">
                <h2
                  ref={rowNameRef(chain.layoutIdentifier)}
                  tabIndex={-1}
                  className="text-lg font-medium focus:outline-none"
                >
                  {chain.name}
                </h2>
                <span className="text-xs text-fg-muted">{revisionSummary(live, draft, summarised)}</span>
              </header>
              <p className="mt-1 text-xs text-fg-muted font-mono">{chain.layoutIdentifier}</p>
              {summarised !== undefined && <p className="mt-1 text-xs text-fg-muted">{tileSummary(summarised)}</p>}
              <div className="mt-3 flex gap-2">
                {draft !== undefined && (
                  <Button
                    variant="secondary"
                    unavailable={disabled}
                    onClick={() => {
                      if (disabled) return;
                      track(
                        chain.layoutIdentifier,
                        'draft',
                        publishRevision({
                          layoutIdentifier: chain.layoutIdentifier,
                          revisionNumber: draft.revisionNumber,
                          version: chain.version,
                        }),
                      );
                    }}
                  >
                    Publish
                  </Button>
                )}
                {draft !== undefined && (
                  // Native: it sends nothing, so it is never the control in flight (ADR-0151).
                  <Button variant="secondary" disabled={disabled} onClick={() => onEditDraft(chain, draft)}>
                    Edit draft
                  </Button>
                )}
                {/*
                  Offered while a draft is open as well (spec 038 FR-003). That
                  is also the app's route to a chain with two open drafts —
                  recorded as observed rather than fixed, because suppressing it
                  reverses a stated requirement.
                */}
                {(live !== undefined || fullyArchived) && (
                  <Button
                    variant="secondary"
                    unavailable={disabled}
                    onClick={() => {
                      if (disabled) return;
                      const baseline = live ?? newest;
                      if (baseline !== undefined) {
                        void onEdit(chain, baseline);
                      }
                    }}
                  >
                    Edit (new draft)
                  </Button>
                )}
                {moreActions.length > 0 && (
                  <DropdownMenu
                    trigger={
                      <Button variant="ghost" unavailable={disabled} aria-label={`More actions for ${chain.name}`}>
                        More actions
                      </Button>
                    }
                    entries={moreActions}
                  />
                )}
              </div>
            </li>
          );
        })}
      </ul>

      {/*
        Spec 037 FR-011/FR-012 replaces spec 036's sentence here.

        It used to say the layout could never be edited or published again,
        which was true and is not any more: ADR-0121 makes a fully-archived
        chain recoverable by editing it, tiles and all.

        Do not collapse this into "This cannot be undone" — that is now false in
        the other direction, and a warning that overstates is one operators learn
        to click through. What is still true, and still worth asking about, is
        that the wall goes out of service and kiosks are sent away at once.

        The kiosk sentence stays conditional (spec 036 FR-008). Archiving a draft
        disturbs no kiosk.
      */}
      <RevisionActionConfirmation
        subject={
          archiveFor.target === null
            ? null
            : `revision ${archiveFor.target.revisionNumber} of ${archiveFor.target.name}`
        }
        onCancel={archiveFor.cancel}
        pending={archiving}
        onConfirm={archiveFor.confirm((target) => {
          track(
            target.layoutIdentifier,
            'live',
            archiveRevision({
              layoutIdentifier: target.layoutIdentifier,
              revisionNumber: target.revisionNumber,
              version: target.version,
            }),
          );
        })}
      >
        <p>
          This takes the layout out of service. You can bring it back later by editing it, and{' '}
          <strong>the tiles are kept</strong>.
        </p>
        <p>Kiosks showing this layout will be sent away from it immediately.</p>
      </RevisionActionConfirmation>

      {/*
        Spec 038 FR-005/FR-006. A DIFFERENT confirmation, not the same one with
        softer words — the two must not sound alike, because one word doing both
        jobs is what let this row tell an operator their live wall was going out
        of service when it was discarding a draft.

        It must not say "out of service", must not mention kiosks, and must not
        offer to bring anything back: none of those happen. A discarded draft is
        gone, and editing afterwards branches a NEW draft from the live revision.
      */}
      <RevisionActionConfirmation
        verb="Discard"
        subject={
          discardFor.target === null
            ? null
            : `draft revision ${discardFor.target.revisionNumber} of ${discardFor.target.name}`
        }
        onCancel={discardFor.cancel}
        pending={archiving}
        onConfirm={discardFor.confirm((target) => {
          track(
            target.layoutIdentifier,
            'draft',
            archiveRevision({
              layoutIdentifier: target.layoutIdentifier,
              revisionNumber: target.revisionNumber,
              version: target.version,
            }),
          );
        })}
      >
        <p>
          This throws away the draft. <strong>The work in it cannot be recovered.</strong>
        </p>
        {discardFor.target?.liveRevision !== undefined && (
          <p>
            {discardFor.target.name} stays exactly as it is — revision {discardFor.target.liveRevision} is still
            published and kiosks are unaffected.
          </p>
        )}
      </RevisionActionConfirmation>

      {/* Revert raises the same archived event as Archive, so the wall goes dark the same way. */}
      <RevisionActionConfirmation
        verb="Revert"
        subject={
          revertFor.target === null ? null : `revision ${revertFor.target.revisionNumber} of ${revertFor.target.name}`
        }
        onCancel={revertFor.cancel}
        pending={reverting}
        onConfirm={revertFor.confirm((target) => {
          track(
            target.layoutIdentifier,
            'live',
            revertRevision({
              layoutIdentifier: target.layoutIdentifier,
              revisionNumber: target.revisionNumber,
              version: target.version,
            }),
          );
        })}
      >
        <p>
          This takes the layout out of service until a draft is published. Revision {revertFor.target?.revisionNumber}{' '}
          becomes a draft, and <strong>the tiles are kept</strong>.
        </p>
        <p>Kiosks showing this layout will be sent away from it immediately.</p>
      </RevisionActionConfirmation>

      <LayoutEditorDialog open={createOpen} onOpenChange={setCreateOpen} focusFallback={focusHeading} />
      <LayoutEditorDialog
        open={editTarget !== undefined}
        onOpenChange={(next) => {
          if (!next) setEditTarget(undefined);
        }}
        editTarget={editTarget}
        focusFallback={focusHeading}
      />
    </section>
  );
}

function containsRevisionIn(chain: Layout, state: LayoutRevisionState): boolean {
  return chain.revisions.some((r) => r.state === state);
}

// Row summary (T023): the tile count + grid shape replaces the old single
// camera/identifier line, so a 2×2 wall reads "4 tiles, 2×2".
function tileSummary(revision: LayoutRevision): string {
  const count = revision.tiles.length;
  const noun = count === 1 ? 'tile' : 'tiles';
  return `${count} ${noun}, ${revision.gridRows}×${revision.gridCols}`;
}
