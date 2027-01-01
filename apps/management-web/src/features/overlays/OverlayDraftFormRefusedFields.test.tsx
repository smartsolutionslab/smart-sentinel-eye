import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { apiSlices } from '../../app/store';
import { createApiStore } from '@smart-sentinel-eye/shared/store';
import type { OverlayElement } from '@smart-sentinel-eye/shared/api/overlays.api';
import type { OverlayEditTarget } from './OverlayDraftForm';

/** Save must not send the old value of a field that shows a refused one. */
const editDraftMock = vi.fn(async (_body: unknown): Promise<unknown> => ({ data: 1 }));
let editError: unknown = undefined;
let chainQueryState: { data?: { overlayIdentifier: string; version: number } } = { data: undefined };

vi.mock('@smart-sentinel-eye/shared/api/overlays.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/overlays.api')>();
  return {
    ...actual,
    useCreateOverlayDraftMutation: () => [vi.fn(), { isLoading: false, error: undefined, reset: vi.fn() }],
    useEditDraftOverlayRevisionMutation: () => [
      editDraftMock,
      { isLoading: false, error: editError, reset: vi.fn(() => (editError = undefined)) },
    ],
    useGetOverlayQuery: () => ({
      data: chainQueryState.data,
      currentData: chainQueryState.data,
      isLoading: false,
      isError: false,
      refetch: vi.fn(),
    }),
  };
});

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  return {
    ...actual,
    useListAllCameraChoicesQuery: () => ({
      data: { items: [], count: 0, complete: true },
      isLoading: false,
      isFetching: false,
      isError: false,
    }),
  };
});

vi.mock('@smart-sentinel-eye/shared/api/streams.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/streams.api')>();
  return { ...actual, useGetStreamQuery: () => ({ data: undefined, isLoading: false, error: undefined }) };
});

const { OverlayDraftForm } = await import('./OverlayDraftForm');

const OVERLAY_IDENTIFIER = 'cccccccc-cccc-cccc-cccc-cccccccccccc';

let store: ReturnType<typeof createApiStore>;

beforeEach(() => {
  store = createApiStore(apiSlices);
  editDraftMock.mockReset();
  editDraftMock.mockResolvedValue({ data: 1 });
  editError = undefined;
  chainQueryState = { data: { overlayIdentifier: OVERLAY_IDENTIFIER, version: 7 } };
});

afterEach(cleanup);

function text(): OverlayElement {
  return {
    kind: 'Text',
    color: '#9F9F9FD9',
    text: 'T1',
    normalizedX: 0.1,
    normalizedY: 0.1,
    normalizedWidth: 0.3,
    normalizedHeight: 0.1,
    fontSizePx: 32,
  };
}

function renderForm(elements: OverlayElement[]) {
  const editTarget: OverlayEditTarget = {
    overlayIdentifier: OVERLAY_IDENTIFIER,
    revisionNumber: 1,
    name: 'Line 1 readings',
    elements,
  };
  return render(
    <Provider store={store}>
      <OverlayDraftForm editTarget={editTarget} onDone={() => undefined} onCancel={() => undefined} />
    </Provider>,
  );
}

function field(label: string): InstanceType<typeof window.HTMLInputElement> {
  return screen.getByLabelText(label, { exact: true }) as InstanceType<typeof window.HTMLInputElement>;
}

function twoLabels(): OverlayElement[] {
  return [text(), { ...text(), text: 'T2', normalizedY: 0.5 } as OverlayElement];
}

function save() {
  return screen.getByRole('button', { name: /^save draft$/i });
}

async function type(user: ReturnType<typeof userEvent.setup>, label: string, value: string) {
  await user.clear(field(label));
  await user.type(field(label), value);
}

describe('OverlayDraftForm refused fields', () => {
  it.each([
    ['Left', '12,5'],
    ['Left', '150'],
    ['Width', '0'],
    ['Colour', '#FFFFFF'],
  ])('Refuses Save while %s holds the refused %s, and focuses that field', async (label, value) => {
    const user = userEvent.setup();
    renderForm([text()]);

    await type(user, label, value);
    await user.click(save());

    expect(editDraftMock).not.toHaveBeenCalled();
    expect(field(label).value).toBe(value);
    expect(field(label)).toHaveFocus();
  });

  it.each([
    ['Left', '150'],
    ['Colour', '#FFFFFF'],
  ])('Returns to the deselected element whose %s was refused instead of saving', async (label, value) => {
    const user = userEvent.setup();
    renderForm(twoLabels());

    await type(user, label, value);
    await user.click(screen.getByRole('button', { name: /^T2$/ }));
    expect(field('Label text').value).toBe('T2');
    await user.click(save());

    expect(editDraftMock).not.toHaveBeenCalled();
    expect(field('Label text').value).toBe('T1');
    expect(field(label).value).toBe(value);
    expect(field(label)).toHaveFocus();
  });

  it('Saves once the refused value is given up with Escape', async () => {
    const user = userEvent.setup();
    renderForm([text()]);

    await type(user, 'Left', '150');
    await user.click(save());
    await user.keyboard('{Escape}');
    await user.click(save());

    expect(editDraftMock).toHaveBeenCalledTimes(1);
  });

  it('Saves after the element holding the refused value is removed', async () => {
    const user = userEvent.setup();
    renderForm(twoLabels());

    await type(user, 'Left', '150');
    await user.click(screen.getByRole('button', { name: /remove T1/i }));
    await user.click(save());

    expect(editDraftMock).toHaveBeenCalledTimes(1);
  });

  it('Lets a label that was moved after a refused position be saved where it is', async () => {
    const user = userEvent.setup();
    renderForm([text()]);

    await type(user, 'Left', '150');
    await user.click(screen.getByRole('application', { name: 'T1' }));
    await user.keyboard('{ArrowRight}');

    expect(field('Left').value).not.toBe('150');
    expect(field('Left')).not.toHaveAttribute('aria-invalid');
    await user.click(save());
    expect(editDraftMock).toHaveBeenCalledTimes(1);
  });

  it('Keeps a refused position while the label moves along the other axis only', async () => {
    const user = userEvent.setup();
    renderForm([text()]);

    await type(user, 'Left', '150');
    await user.click(screen.getByRole('application', { name: 'T1' }));
    await user.keyboard('{ArrowDown}');
    await user.click(save());

    expect(field('Left').value).toBe('150');
    expect(editDraftMock).not.toHaveBeenCalled();
  });
});
