import { act, renderHook } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { ChainRevision } from './chainView';
import { useFocusAfterAction } from './useFocusAfterAction';

const revision = (revisionNumber: number, state: ChainRevision['state']): ChainRevision => ({ revisionNumber, state });

const rowWith = (...revisions: ChainRevision[]) => [{ key: 'row', revisions }];

function mountWithRowName() {
  const focusHeading = vi.fn();
  const rowName = document.createElement('h2');
  rowName.tabIndex = -1;
  document.body.append(rowName);
  const view = renderHook(
    (props: { rows: ReturnType<typeof rowWith>; fetching: boolean }) => {
      const hook = useFocusAfterAction(props.rows, focusHeading, props.fetching);
      hook.rowNameRef('row')(props.rows.length > 0 ? rowName : null);
      return hook;
    },
    { initialProps: { rows: rowWith(revision(1, 'Draft'), revision(2, 'Draft')), fetching: false } },
  );
  return { ...view, rowName, focusHeading };
}

afterEach(() => {
  document.body.replaceChildren();
});

describe('useFocusAfterAction', () => {
  it('Publishing one of two open drafts moves focus once that draft has left the Draft state, and a later refetch does not move it again', () => {
    const { result, rerender, rowName } = mountWithRowName();
    act(() => void result.current.track('row', 'draft', Promise.resolve({ data: 1 })));

    rerender({ rows: rowWith(revision(1, 'Draft'), revision(2, 'Published')), fetching: false });
    expect(rowName).toHaveFocus();

    act(() => rowName.blur());
    rerender({ rows: rowWith(revision(1, 'Archived'), revision(2, 'Published')), fetching: false });
    expect(rowName).not.toHaveFocus();
  });

  it('A refused action whose refetch removes the row moves focus to the heading', async () => {
    const { result, rerender, focusHeading } = mountWithRowName();
    await act(async () => {
      result.current.track('row', 'draft', Promise.resolve({ error: { status: 409 } }));
    });

    rerender({ rows: rowWith(revision(1, 'Draft'), revision(2, 'Draft')), fetching: true });
    rerender({ rows: [], fetching: false });

    expect(focusHeading).toHaveBeenCalledTimes(1);
  });

  it('A refused action leaves focus alone once the refetch shows its control is still there, and a later change does not move it', async () => {
    const { result, rerender, rowName, focusHeading } = mountWithRowName();
    await act(async () => {
      result.current.track('row', 'draft', Promise.resolve({ error: { status: 409 } }));
    });

    rerender({ rows: rowWith(revision(1, 'Draft'), revision(2, 'Draft')), fetching: true });
    rerender({ rows: rowWith(revision(1, 'Draft'), revision(2, 'Draft')), fetching: false });
    rerender({ rows: rowWith(revision(1, 'Draft'), revision(2, 'Published')), fetching: false });

    expect(rowName).not.toHaveFocus();
    expect(focusHeading).not.toHaveBeenCalled();
  });
});
