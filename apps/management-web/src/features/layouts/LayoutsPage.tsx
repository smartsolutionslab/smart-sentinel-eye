import {
  layoutsApi,
  useArchiveRevisionMutation,
  useBranchDraftRevisionMutation,
  useListLayoutsQuery,
  usePublishRevisionMutation,
  useRevertRevisionMutation,
  type ListedLayout,
  type ListedLayoutRevision,
  type LayoutRevisionState,
} from '@smart-sentinel-eye/shared/api/layouts.api';
import { revisionSummary } from '@smart-sentinel-eye/shared/format/revisionSummary';
import { ambiguousNamesOf, fabLabel } from '@smart-sentinel-eye/shared/format/fabLabel';
import { RetryBanner } from '@smart-sentinel-eye/shared/ui/composites/RetryBanner';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { DropdownMenu, type MenuEntry } from '@smart-sentinel-eye/shared/ui/primitives/DropdownMenu';
import { useGrantedScope, useRevocationFallback } from '@smart-sentinel-eye/shared/hooks';
import { useState } from 'react';
import { ChainRow } from '../ChainRow';
import { RefusalNotice } from '../RefusalNotice';
import { RevisionConfirmations, useRevisionConfirmations, type RevisionTarget } from '../RevisionConfirmations';
import { PageHeading } from '../PageHeading';
import { StateFilter, labelled } from '../StateFilter';
import { useFocusAfterAction } from '../useFocusAfterAction';
import { useHeadingFocus } from '../useHeadingFocus';
import { chainView, hasRevisionIn } from '../chainView';
import { useChainActions } from '../useChainActions';
import { LayoutEditorDialog, type LayoutEditTarget } from './LayoutEditorDialog';

const STATE_FILTERS = labelled<LayoutRevisionState | 'All'>(['All', 'Draft', 'Published', 'Archived']);

export function LayoutsPage() {
  const { headingRef, focusHeading } = useHeadingFocus();
  const canChange = useGrantedScope('sse.layouts.write');
  const [createOpen, setCreateOpen] = useState(false);
  const [editTarget, setEditTarget] = useState<LayoutEditTarget>();
  const [filter, setFilter] = useState<LayoutRevisionState | 'All'>('All');
  const confirmations = useRevisionConfirmations();

  // Spec 317 (#2751): strikes need a refresh, and a passive tab otherwise
  // never refetches on its own.
  const {
    data: fetched,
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

  const chains = data?.chains ?? [];
  const ambiguousNames = ambiguousNamesOf(chains);
  const {
    disabled,
    archiving,
    reverting,
    refusal: mutationError,
  } = useChainActions(publishState, archiveState, branchState, revertState, {
    fetching: isFetching,
    stillShows: (write: { layoutIdentifier: string; version: number }) =>
      chains.some((chain) => chain.layoutIdentifier === write.layoutIdentifier && chain.version === write.version),
  });
  const visible = filter === 'All' ? chains : chains.filter((c) => hasRevisionIn(c, filter));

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
  const onEdit = async (chain: ListedLayout, baseline: ListedLayoutRevision) => {
    const result = await branchDraft({ layoutIdentifier: chain.layoutIdentifier, version: chain.version });
    if ('error' in result) return;
    setEditTarget({
      layoutIdentifier: chain.layoutIdentifier,
      revisionNumber: result.data,
      name: chain.name,
      grid: { rows: baseline.gridRows, cols: baseline.gridCols },
      tiles: baseline.tiles ?? [],
    });
  };

  const onEditDraft = (chain: ListedLayout, draft: ListedLayoutRevision) =>
    setEditTarget({
      layoutIdentifier: chain.layoutIdentifier,
      revisionNumber: draft.revisionNumber,
      name: chain.name,
      grid: { rows: draft.gridRows, cols: draft.gridCols },
      tiles: draft.tiles ?? [],
    });

  return (
    <section className="p-6">
      <header className="flex items-center justify-between mb-6">
        <PageHeading ref={headingRef}>Layouts</PageHeading>
        {canChange && <Button onClick={() => setCreateOpen(true)}>New layout</Button>}
      </header>

      <StateFilter options={STATE_FILTERS} value={filter} onChange={setFilter} className="mb-4 flex gap-2" />

      <RetryBanner
        failed={error !== undefined}
        retrying={isFetching}
        onRecovered={focusHeading}
        message="Could not load layouts."
        onRetry={() => refetch()}
      />

      <RefusalNotice error={mutationError} onReload={refetch} focusHeading={focusHeading} />

      {isFetching && data === undefined && <p className="text-sm text-fg-muted">Loading…</p>}

      {data !== undefined && visible.length === 0 && <p className="text-sm text-fg-muted">No layouts to show.</p>}

      <ul className="flex flex-col gap-2">
        {visible.map((chain) => {
          const name = fabLabel(chain, ambiguousNames);
          // Spec 038: read the CHAIN, not its newest revision. A chain is not
          // its newest revision, and deciding from `newest` left a live wall
          // under a discarded draft offering nothing at all, and an Archive
          // button that archived a draft while promising the wall was going
          // out of service.
          const { live, draft, newest, summarised, fullyArchived } = chainView(chain.revisions);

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
                confirmations.discard.ask({
                  chain: chain.layoutIdentifier,
                  name,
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
                confirmations.revert.ask({
                  chain: chain.layoutIdentifier,
                  name,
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
                confirmations.archive.ask({
                  chain: chain.layoutIdentifier,
                  name,
                  revisionNumber: live.revisionNumber,
                  version: chain.version,
                }),
            });
          }

          return (
            <ChainRow
              key={chain.layoutIdentifier}
              identifier={chain.layoutIdentifier}
              name={name}
              nameRef={rowNameRef(chain.layoutIdentifier)}
              summary={revisionSummary(live, draft, summarised)}
              detail={
                summarised !== undefined && <p className="mt-1 text-xs text-fg-muted">{tileSummary(summarised)}</p>
              }
            >
              {canChange && (
                <>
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
                        <Button variant="ghost" unavailable={disabled} aria-label={`More actions for ${name}`}>
                          More actions
                        </Button>
                      }
                      entries={moreActions}
                    />
                  )}
                </>
              )}
            </ChainRow>
          );
        })}
      </ul>

      <RevisionConfirmations
        confirmations={confirmations}
        noun="layout"
        kept="the tiles are kept"
        kioskConsequence="Kiosks showing this layout will be sent away from it immediately."
        archiving={archiving}
        reverting={reverting}
        onArchive={(target) => track(target.chain, 'live', archiveRevision(revisionOf(target)))}
        onDiscard={(target) => track(target.chain, 'draft', archiveRevision(revisionOf(target)))}
        onRevert={(target) => track(target.chain, 'live', revertRevision(revisionOf(target)))}
      />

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

function revisionOf({ chain, revisionNumber, version }: RevisionTarget) {
  return { layoutIdentifier: chain, revisionNumber, version };
}

// Row summary (T023): the tile count + grid shape replaces the old single
// camera/identifier line, so a 2×2 wall reads "4 tiles, 2×2".
function tileSummary(revision: ListedLayoutRevision): string {
  const grid = `${revision.gridRows}×${revision.gridCols}`;
  if (revision.tiles === null) return grid;
  const count = revision.tiles.length;
  const noun = count === 1 ? 'tile' : 'tiles';
  return `${count} ${noun}, ${grid}`;
}
