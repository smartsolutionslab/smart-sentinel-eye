import { useListWallsQuery } from '@smart-sentinel-eye/shared/api/walls.api';
import { ambiguousNamesOf, fabLabel } from '@smart-sentinel-eye/shared/format/fabLabel';
import { useGrantedScope } from '@smart-sentinel-eye/shared/hooks';
import { RetryBanner } from '@smart-sentinel-eye/shared/ui/composites/RetryBanner';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { Dialog } from '@smart-sentinel-eye/shared/ui/primitives/Dialog';
import { type ComponentRef, useState, useRef } from 'react';
import { useNavigate } from 'react-router-dom';
import { WallForm } from './WallForm';
import { useLayoutName } from '../useLayoutName';

/**
 * Spec 258 US1: lists every wall in the operator's fabs and offers "New
 * wall" (a create dialog, mirroring `LayoutsPage`'s `LayoutEditorDialog`
 * convention). Tapping a row opens its detail page (`WallDetailPage`),
 * which owns the Next/Show switch controls — kept a separate component
 * per the spec's pinned split, not folded back into this one.
 */
export function WallsPage() {
  const headingRef = useRef<ComponentRef<'h1'>>(null);
  const canChange = useGrantedScope('sse.layouts.write');
  const [creating, setCreating] = useState(false);
  const navigate = useNavigate();
  const { data, isLoading, isFetching, error, refetch } = useListWallsQuery();

  const nameFor = useLayoutName();

  const walls = data ?? [];
  const ambiguousNames = ambiguousNamesOf(walls);

  return (
    <section className="p-6">
      <header className="mb-6 flex items-center justify-between">
        <h1 ref={headingRef} tabIndex={-1} className="text-2xl font-semibold focus:outline-none">
          Walls
        </h1>
        {canChange && <Button onClick={() => setCreating(true)}>New wall</Button>}
      </header>

      <RetryBanner
        failed={error !== undefined}
        retrying={isFetching}
        onRecovered={() => headingRef.current?.focus()}
        message="Could not load walls."
        onRetry={() => refetch()}
      />

      {isLoading && <p className="text-sm text-fg-muted">Loading…</p>}
      {data !== undefined && walls.length === 0 && <p className="text-sm text-fg-muted">No walls to show.</p>}

      <ul className="flex flex-col gap-2">
        {walls.map((wall) => (
          <li key={wall.wallIdentifier} className="rounded-md border border-fg-muted/30 bg-bg-elevated px-4 py-3">
            <button
              type="button"
              className="flex w-full flex-col items-start gap-1 text-left"
              onClick={() => navigate(`/walls/${wall.wallIdentifier}`)}
            >
              <h2 className="text-lg font-medium">{fabLabel(wall, ambiguousNames)}</h2>
              <p className="text-xs text-fg-muted">Showing: {nameFor(wall.showing)}</p>
            </button>
          </li>
        ))}
      </ul>

      <Dialog
        open={creating}
        onOpenChange={setCreating}
        focusFallback={() => headingRef.current?.focus()}
        title="New wall"
        description="Name the wall and pick an ordered set of Published layouts as its scenes."
      >
        <WallForm
          onCancel={() => setCreating(false)}
          onSaved={(wallIdentifier) => {
            setCreating(false);
            navigate(`/walls/${wallIdentifier}`);
          }}
        />
      </Dialog>
    </section>
  );
}
