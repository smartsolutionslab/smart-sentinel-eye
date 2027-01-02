import { RevisionActionConfirmation } from './RevisionActionConfirmation';
import { useConfirmTarget } from './useConfirmTarget';

export interface RevisionTarget {
  /** The chain the revision belongs to. */
  chain: string;
  name: string;
  revisionNumber: number;
  version: number;
}

export interface DiscardTarget extends RevisionTarget {
  /** Undefined when nothing is published, so the question cannot promise that kiosks are unaffected. */
  liveRevision: number | undefined;
}

export function useRevisionConfirmations() {
  return {
    archive: useConfirmTarget<RevisionTarget>(),
    discard: useConfirmTarget<DiscardTarget>(),
    revert: useConfirmTarget<RevisionTarget>(),
  };
}

interface RevisionConfirmationsProps {
  confirmations: ReturnType<typeof useRevisionConfirmations>;
  noun: 'layout' | 'overlay';
  /** What survives, as in "the tiles are kept". */
  kept: string;
  /** What kiosks do once the live revision is gone. */
  kioskConsequence: string;
  archiving: boolean;
  reverting: boolean;
  focusFallback: () => void;
  onArchive: (target: RevisionTarget) => void;
  onDiscard: (target: DiscardTarget) => void;
  onRevert: (target: RevisionTarget) => void;
}

/**
 * The three questions asked before a chain's revision is archived, discarded or reverted.
 * They must not sound alike: only discarding destroys work, and only the other two reach a kiosk.
 */
export function RevisionConfirmations({
  confirmations: { archive, discard, revert },
  noun,
  kept,
  kioskConsequence,
  archiving,
  reverting,
  focusFallback,
  onArchive,
  onDiscard,
  onRevert,
}: RevisionConfirmationsProps) {
  return (
    <>
      {/* Not "This cannot be undone": an archived chain can be recovered by editing it (ADR-0121). */}
      <RevisionActionConfirmation
        subject={subjectOf('revision', archive.target)}
        onCancel={archive.cancel}
        pending={archiving}
        focusFallback={focusFallback}
        onConfirm={archive.confirm(onArchive)}
      >
        <p>
          This takes the {noun} out of service. You can bring it back later by editing it, and <strong>{kept}</strong>.
        </p>
        <p>{kioskConsequence}</p>
      </RevisionActionConfirmation>

      <RevisionActionConfirmation
        verb="Discard"
        subject={subjectOf('draft revision', discard.target)}
        onCancel={discard.cancel}
        pending={archiving}
        focusFallback={focusFallback}
        onConfirm={discard.confirm(onDiscard)}
      >
        <p>
          This throws away the draft. <strong>The work in it cannot be recovered.</strong>
        </p>
        {discard.target?.liveRevision !== undefined && (
          <p>
            {discard.target.name} stays exactly as it is — revision {discard.target.liveRevision} is still published and
            kiosks are unaffected.
          </p>
        )}
      </RevisionActionConfirmation>

      {/* Revert raises the same archived event as Archive, so kiosks react the same way. */}
      <RevisionActionConfirmation
        verb="Revert"
        subject={subjectOf('revision', revert.target)}
        onCancel={revert.cancel}
        pending={reverting}
        focusFallback={focusFallback}
        onConfirm={revert.confirm(onRevert)}
      >
        <p>
          This takes the {noun} out of service until a draft is published. Revision {revert.target?.revisionNumber}{' '}
          becomes a draft, and <strong>{kept}</strong>.
        </p>
        <p>{kioskConsequence}</p>
      </RevisionActionConfirmation>
    </>
  );
}

function subjectOf(what: string, target: RevisionTarget | null): string | null {
  return target === null ? null : `${what} ${target.revisionNumber} of ${target.name}`;
}
