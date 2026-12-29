import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, fireEvent } from '@testing-library/react';
import type { ComponentRef } from 'react';

const dryRunMock = vi.fn(async (_input: Record<string, unknown>) => ({ data: undefined }));

// Mutable so a test can put a dry run in flight (ADR-0151 focus-loss guard).
const mutationState = {
  current: { data: undefined as unknown, error: undefined as unknown, isLoading: false, reset: vi.fn() },
};

vi.mock('@smart-sentinel-eye/shared/api/rules.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/rules.api')>();
  return {
    ...actual,
    useDryRunRuleMutation: () => [dryRunMock, mutationState.current],
  };
});

const { DryRunPanel } = await import('./DryRunPanel');

function panel(triggerKind: string) {
  return <DryRunPanel ruleName="high-oee-on-fast-cycle" fabId="munich" triggerSource="plc" triggerKind={triggerKind} />;
}

function renderPanel(triggerKind = 'PlcCycleStart') {
  return render(panel(triggerKind));
}

const matched = { data: { matched: true, evaluatedValue: '40' }, error: undefined, isLoading: false, reset: vi.fn() };

describe('DryRunPanel', () => {
  beforeEach(() => {
    dryRunMock.mockClear();
    mutationState.current = { data: undefined, error: undefined, isLoading: false, reset: vi.fn() };
  });

  // ---- Issue #2624 / ADR-0151: focus must survive an in-flight dry run ----

  it('Announces Run as unavailable with aria-disabled, not native disabled, while in flight', () => {
    mutationState.current = { data: undefined, error: undefined, isLoading: true, reset: vi.fn() };

    renderPanel();

    const run = screen.getByRole('button', { name: /^(run|running…)$/i });
    expect(run).toHaveAttribute('aria-disabled', 'true');
    expect(run).not.toHaveAttribute('disabled');
  });

  it('Refuses a click on Run while a dry run is in flight', () => {
    mutationState.current = { data: undefined, error: undefined, isLoading: true, reset: vi.fn() };

    renderPanel();
    fireEvent.click(screen.getByRole('button', { name: /^(run|running…)$/i }));

    expect(dryRunMock).not.toHaveBeenCalled();
  });

  it('Runs once on a click when nothing is in flight, with a valid sample', () => {
    renderPanel();
    fireEvent.click(screen.getByRole('button', { name: /^run$/i }));

    expect(dryRunMock).toHaveBeenCalledTimes(1);
  });

  it("Starts with a sample that has the rule's own trigger", () => {
    renderPanel('PlcCycleStop');

    const sample = JSON.parse(screen.getByTestId<ComponentRef<'textarea'>>('dry-run-sample').value) as unknown;
    expect(sample).toMatchObject({ source: 'plc', kind: 'PlcCycleStop' });
  });

  it.each([
    ['another kind', '{"source":"plc","kind":"PlcCycleStart","payload":{}}'],
    ['another source', '{"source":"manual","kind":"PlcCycleStop","payload":{}}'],
    ['no trigger at all', '{"payload":{}}'],
  ])('Says that a matching sample with %s would not trigger the rule', (_label, sample) => {
    const { rerender } = renderPanel('PlcCycleStop');
    fireEvent.change(screen.getByTestId('dry-run-sample'), { target: { value: sample } });
    fireEvent.click(screen.getByRole('button', { name: /^run$/i }));
    mutationState.current = matched;
    rerender(panel('PlcCycleStop'));

    expect(screen.getByTestId('dry-run-result')).toHaveTextContent(
      'An event like this would not trigger the rule: it listens for plc / PlcCycleStop.',
    );
  });

  it('Says nothing about the trigger when the sample has it', () => {
    const { rerender } = renderPanel();
    fireEvent.click(screen.getByRole('button', { name: /^run$/i }));
    mutationState.current = matched;
    rerender(panel('PlcCycleStart'));

    expect(screen.getByTestId('dry-run-result')).toHaveTextContent('Matched');
    expect(screen.getByTestId('dry-run-result')).not.toHaveTextContent('would not trigger');
  });
});
