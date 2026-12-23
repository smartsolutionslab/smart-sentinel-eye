import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import { Provider } from 'react-redux';
import { store } from '../../app/store';

const searchMock = vi.fn();

vi.mock('@smart-sentinel-eye/shared/api/audit.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/audit.api')>();
  return {
    ...actual,
    useSearchAuditQuery: (...args: unknown[]) => searchMock(...args),
  };
});

const { AuditPage } = await import('./AuditPage');

function failedWith(error: unknown) {
  return { data: undefined, isLoading: false, isFetching: false, error, refetch: vi.fn() };
}

function renderPage() {
  return render(
    <Provider store={store}>
      <AuditPage />
    </Provider>,
  );
}

describe('AuditPage - a refused search', () => {
  beforeEach(() => {
    searchMock.mockReset();
  });

  it("Shows the server's reason when it refuses the search", () => {
    searchMock.mockReturnValue(
      failedWith({ status: 400, data: { title: 'Bad Request', status: 400, detail: 'The cursor is not valid.' } }),
    );

    renderPage();

    expect(screen.getByText('The cursor is not valid.')).toBeInTheDocument();
  });

  it('Keeps the generic sentence when the refusal carries no reason', () => {
    searchMock.mockReturnValue(failedWith({ status: 500 }));

    renderPage();

    expect(screen.getByText('Could not load the audit trail.')).toBeInTheDocument();
  });
});
