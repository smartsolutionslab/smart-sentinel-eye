import { render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { ReconnectingScreen } from './ReconnectingScreen';

describe('ReconnectingScreen', () => {
  it('Announces the outage once, in a region that exists before its text, and not each attempt', async () => {
    const { rerender } = render(<ReconnectingScreen attempt={1} onRetryNow={vi.fn()} />);
    const region = screen.getByRole('status');
    expect(region).toBeEmptyDOMElement();

    await vi.waitFor(() => expect(region).toHaveTextContent('Reconnecting. No action is needed.'));
    rerender(<ReconnectingScreen attempt={2} onRetryNow={vi.fn()} />);

    expect(region).toHaveTextContent(/^Reconnecting\. No action is needed\.$/);
    expect(screen.getByRole('main')).toBeInTheDocument();
  });
});
