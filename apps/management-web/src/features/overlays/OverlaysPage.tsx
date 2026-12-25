import {
  overlaysApi,
  useArchiveOverlayRevisionMutation,
  useBranchDraftOverlayRevisionMutation,
  useListOverlaysQuery,
  usePublishOverlayRevisionMutation,
  useRevertOverlayRevisionMutation,
  type Overlay,
  type OverlayElement,
  type OverlayTextElement,
  type OverlayRevisionState,
} from '@smart-sentinel-eye/shared/api/overlays.api';
import { revisionSummary } from '@smart-sentinel-eye/shared/format/revisionSummary';
import { RetryBanner } from '@smart-sentinel-eye/shared/ui/composites/RetryBanner';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { useOpening, useRevocationFallback } from '@smart-sentinel-eye/shared/hooks';
import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { RefusalNotice } from '../RefusalNotice';
import { RevisionConfirmations, useRevisionConfirmations, type RevisionTarget } from '../RevisionConfirmations';
import { PageHeading } from '../PageHeading';
import { StateFilter, labelled } from '../StateFilter';
import { useFocusAfterAction } from '../useFocusAfterAction';
import { useHeadingFocus } from '../useHeadingFocus';
import { chainView } from '../chainView';
import { latestRefusal } from '../latestRefusal';

const STATE_FILTERS = labelled<OverlayRevisionState | 'All'>(['All', 'Draft', 'Published', 'Archived']);

export function OverlaysPage() {
  const { headingRef, focusHeading } = useHeadingFocus();
  const navigate = useNavigate();
  const [filter, setFilter] = useState<OverlayRevisionState | 'All'>('All');
  const confirmations = useRevisionConfirmations();

  // Spec 317 (#2751): strikes need a refresh, and a passive tab otherwise
  // never refetches on its own.
  const {
    data: fetched,
    isLoading,
    isFetching,
    error,
    refetch,
    requestId,
  } = useListOverlaysQuery(undefined, {
    refetchOnFocus: true,
  });

  // Spec 310 (#2725). Three consecutive 403 refreshes take the stale rows off
  // screen, leaving only the existing failure banner.
  const refused = useRevocationFallback(
    'overlays',
    { error, isFetching, requestId },
    {
      endpoint: overlaysApi.endpoints.listOverlays,
      args: undefined,
    },
  );
  const data = refused ? undefined : fetched;

  const [publishRevision, publishState] = usePublishOverlayRevisionMutation();
  const [archiveRevision, archiveState] = useArchiveOverlayRevisionMutation();
  const [branchDraft, branchState] = useBranchDraftOverlayRevisionMutation();
  const [revertRevision, revertState] = useRevertOverlayRevisionMutation();

  const { isLoading: publishing } = publishState;
  const { isLoading: archiving } = archiveState;
  const { isLoading: branching } = branchState;
  const { isLoading: reverting } = revertState;

  const mutationError = latestRefusal(publishState, archiveState, branchState, revertState);

  const chains = data?.chains ?? [];
  const visible = filter === 'All' ? chains : chains.filter((c) => containsRevisionIn(c, filter));

  const { track, rowNameRef } = useFocusAfterAction(
    visible.map((chain) => ({ key: chain.overlayIdentifier, revisions: chain.revisions })),
    focusHeading,
    isFetching,
  );

  // Spec 152 US2, spec 305 (#2350) FR-002: the branch is itself a write, so
  // it happens first and only on success does the page navigate — to the
  // branched revision the server actually returned, not a seed computed
  // here. A URL carries no list state (spec 305's declared scope decision),
  // so `OverlayEditPage` re-reads the chain itself; this page no longer
  // needs a baseline to seed anything with.
  const opening = useOpening(true);
  const onEdit = async (chain: Overlay) => {
    const isCurrent = opening();
    const result = await branchDraft({ overlayIdentifier: chain.overlayIdentifier, version: chain.version });
    if ('error' in result || !isCurrent()) return;
    navigate(`/overlays/${chain.overlayIdentifier}/revisions/${result.data}/edit`);
  };

  return (
    <section className="p-6">
      <header className="flex items-center justify-between mb-6">
        <PageHeading ref={headingRef}>Overlays</PageHeading>
        <Button onClick={() => navigate('/overlays/new')}>New overlay</Button>
      </header>

      <StateFilter options={STATE_FILTERS} value={filter} onChange={setFilter} className="mb-4 flex gap-2" />

      <RetryBanner
        failed={error !== undefined}
        retrying={isFetching}
        onRecovered={focusHeading}
        message="Could not load overlays."
        onRetry={() => refetch()}
      />

      <RefusalNotice error={mutationError} onReload={() => void refetch()} />

      {(isLoading || isFetching) && <p className="text-sm text-fg-muted">Loading…</p>}

      {data !== undefined && visible.length === 0 && <p className="text-sm text-fg-muted">No overlays to show.</p>}

      <ul className="flex flex-col gap-2">
        {visible.map((chain) => {
          // Spec 038: read the CHAIN, not its newest revision. The twin of
          // LayoutsPage and for the same reason — deciding from `newest` left a
          // live overlay under a discarded draft offering nothing, and an
          // Archive button that discarded a draft under a false warning.
          //
          // Spec 305 (#2350): `newest` itself is no longer read here. US2
          // used to seed the dialog from `live ?? newest` as the branch's
          // baseline; a route carries no seed (spec 305's declared scope
          // decision), so `onEdit` now only needs `chain.version` for the
          // branch call, and `OverlayEditPage` re-reads the branched
          // revision's content itself. `fullyArchived` is still read below —
          // it is true only when a baseline (`newest`) exists, which is what
          // the "Edit (new draft)" gate itself needs.
          const { live, draft, summarised, fullyArchived } = chainView(chain.revisions);
          const disabled = publishing || archiving || branching || reverting;
          return (
            <li key={chain.overlayIdentifier} className="rounded-md border border-fg-muted/30 bg-bg-elevated px-4 py-3">
              <header className="flex items-center justify-between">
                <h2
                  ref={rowNameRef(chain.overlayIdentifier)}
                  tabIndex={-1}
                  className="text-lg font-medium focus:outline-none"
                >
                  {chain.name}
                </h2>
                <span className="text-xs text-fg-muted">{revisionSummary(live, draft, summarised)}</span>
              </header>
              <p className="mt-1 text-xs text-fg-muted font-mono">{chain.overlayIdentifier}</p>
              {summarised !== undefined && (
                <p className="mt-1 text-sm text-fg-muted truncate">{firstTextOrShapesOnly(summarised.elements)}</p>
              )}
              <div className="mt-3 flex gap-2">
                {draft !== undefined && (
                  <Button
                    variant="secondary"
                    unavailable={disabled}
                    onClick={() => {
                      if (disabled) return;
                      track(
                        chain.overlayIdentifier,
                        'draft',
                        publishRevision({
                          overlayIdentifier: chain.overlayIdentifier,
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
                  <Button
                    variant="secondary"
                    unavailable={disabled}
                    onClick={() => {
                      // ADR-0151 focus-return: refuse a second confirmation
                      // while a mutation on this row is already in flight.
                      if (disabled) return;
                      confirmations.discard.ask({
                        chain: chain.overlayIdentifier,
                        name: chain.name,
                        revisionNumber: draft.revisionNumber,
                        version: chain.version,
                        liveRevision: live?.revisionNumber,
                      });
                    }}
                  >
                    Discard draft
                  </Button>
                )}
                {/*
                  Spec 152 US1, spec 305 (#2350) FR-002. Edits the draft that
                  already exists — the action neither this row nor
                  LayoutsPage's offered before, and the one the issue's own
                  scenario needed: a freshly created overlay is `{D}`, where
                  `Edit (new draft)`'s gate below is false. Sends nothing on
                  click — a direct navigation to the draft's own edit URL,
                  and only Save writes.
                */}
                {draft !== undefined && (
                  <Button
                    variant="secondary"
                    disabled={disabled}
                    onClick={() =>
                      navigate(`/overlays/${chain.overlayIdentifier}/revisions/${draft.revisionNumber}/edit`)
                    }
                  >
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
                    // The gate above already proves a baseline exists: `live`
                    // defined covers the first half directly, and
                    // `fullyArchived` (chainView.ts) is true only when
                    // `newest` is defined too. A guarded no-op here would be
                    // a click that does nothing and says nothing — the
                    // defect class FR-013 exists to reject by name.
                    onClick={() => {
                      if (disabled) return;
                      void onEdit(chain);
                    }}
                  >
                    Edit (new draft)
                  </Button>
                )}
                {live !== undefined && (
                  <Button
                    variant="secondary"
                    unavailable={disabled}
                    onClick={() => {
                      if (disabled) return;
                      confirmations.revert.ask({
                        chain: chain.overlayIdentifier,
                        name: chain.name,
                        revisionNumber: live.revisionNumber,
                        version: chain.version,
                      });
                    }}
                  >
                    Revert
                  </Button>
                )}
                {/*
                  Archive targets the LIVE revision. It used to target `newest`,
                  so on a chain with an open draft it archived the draft while
                  the confirmation said the overlay was going out of service.
                  Both requests succeed, which is why that went unnoticed.
                */}
                {live !== undefined && (
                  <Button
                    variant="secondary"
                    unavailable={disabled}
                    onClick={() => {
                      // ADR-0151 focus-return: refuse a second confirmation
                      // while a mutation on this row is already in flight.
                      if (disabled) return;
                      confirmations.archive.ask({
                        chain: chain.overlayIdentifier,
                        name: chain.name,
                        revisionNumber: live.revisionNumber,
                        version: chain.version,
                      });
                    }}
                  >
                    Archive
                  </Button>
                )}
              </div>
            </li>
          );
        })}
      </ul>

      <RevisionConfirmations
        confirmations={confirmations}
        noun="overlay"
        kept="the label is kept"
        kioskConsequence="Kiosks using this overlay will stop showing it."
        archiving={archiving}
        reverting={reverting}
        onArchive={(target) => track(target.chain, 'live', archiveRevision(revisionOf(target)))}
        onDiscard={(target) => track(target.chain, 'draft', archiveRevision(revisionOf(target)))}
        onRevert={(target) => track(target.chain, 'live', revertRevision(revisionOf(target)))}
      />
    </section>
  );
}

function revisionOf({ chain, revisionNumber, version }: RevisionTarget) {
  return { overlayIdentifier: chain, revisionNumber, version };
}

function containsRevisionIn(chain: Overlay, state: OverlayRevisionState): boolean {
  return chain.revisions.some((r) => r.state === state);
}

function isTextElement(element: OverlayElement): element is OverlayTextElement {
  return element.kind === 'Text';
}

// Spec 300 (#2349), ADR-0165: the row summary shows the first Text
// element's text, or "Shapes only" when the revision carries none (FR-019).
function firstTextOrShapesOnly(elements: OverlayElement[]): string {
  const firstText = elements.find(isTextElement);
  return firstText?.text ?? 'Shapes only';
}
