import { listOverlaysMock, chain, response, renderPage } from '../../test/overlaysPageHarness';
import { describe, expect, it, vi } from 'vitest';
import { screen } from '@testing-library/react';
import type { ListedOverlayRevision } from '@smart-sentinel-eye/shared/api/overlays.api';

describe('OverlaysPage — a revision whose elements were not sent', () => {
  function revision(overrides: Partial<ListedOverlayRevision>): ListedOverlayRevision {
    return { ...chain().revisions[0]!, ...overrides };
  }

  function showing(revisions: ListedOverlayRevision[]) {
    listOverlaysMock.mockReturnValue({
      data: response([{ ...chain(), revisions }]),
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });
  }

  it('previews the live revision when only a superseded one has none', () => {
    showing([
      revision({ revisionNumber: 1, state: 'Archived', elements: null }),
      revision({ revisionNumber: 2, state: 'Published' }),
    ]);
    renderPage();

    expect(screen.getByText('Production Line 1')).toBeInTheDocument();
  });

  it('shows the row without a preview when the current revision has none', () => {
    showing([revision({ state: 'Draft', elements: null })]);
    renderPage();

    expect(screen.getByText('Line-1 Title')).toBeInTheDocument();
    expect(screen.queryByText('Shapes only')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Edit draft' })).toBeEnabled();
  });
});
