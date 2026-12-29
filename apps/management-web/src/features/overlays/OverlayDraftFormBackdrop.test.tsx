import { cleanup, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { apiSlices } from '../../app/store';
import { createApiStore } from '@smart-sentinel-eye/shared/store';
import type { OverlayElement } from '@smart-sentinel-eye/shared/api/overlays.api';

const CAMERA = '11111111-1111-1111-1111-111111111111';

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  return {
    ...actual,
    useListAllCameraChoicesQuery: () => ({
      data: {
        items: [{ cameraIdentifier: '11111111-1111-1111-1111-111111111111', fab: 'munich', name: 'Line-1' }],
        count: 1,
        complete: true,
      },
      isLoading: false,
      isFetching: false,
      isError: false,
    }),
  };
});

vi.mock('@smart-sentinel-eye/shared/api/overlays.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/overlays.api')>();
  return { ...actual, useGetOverlayQuery: () => ({ data: undefined, isLoading: false, refetch: vi.fn() }) };
});

vi.mock('../CameraFrameGrabber', () => ({
  CameraFrameGrabber: ({ onCaptured }: { onCaptured: (dataUrl: string) => void }) => (
    <button type="button" onClick={() => onCaptured('data:image/png;base64,AAAA')}>
      Deliver frame
    </button>
  ),
}));

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { access_token: 'token' } }),
}));

const { OverlayDraftForm } = await import('./OverlayDraftForm');

afterEach(cleanup);

function text(value: string, y: number): OverlayElement {
  return {
    kind: 'Text',
    color: '#9F9F9FD9',
    text: value,
    normalizedX: 0.1,
    normalizedY: y,
    normalizedWidth: 0.3,
    normalizedHeight: 0.1,
    fontSizePx: 32,
  };
}

function renderForm() {
  const target = {
    overlayIdentifier: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
    revisionNumber: 1,
    name: 'Line 1 readings',
    elements: [text('A', 0.1), text('B', 0.5)],
  };
  return render(
    <Provider store={createApiStore(apiSlices)}>
      <OverlayDraftForm editTarget={target} onDone={() => undefined} onCancel={() => undefined} />
    </Provider>,
  );
}

const chip = (name: string) => within(screen.getByRole('list', { name: 'Layers' })).getByRole('button', { name });

describe('OverlayDraftForm backdrop across layers', () => {
  it('Keeps the captured frame and the camera when another layer is selected', async () => {
    const user = userEvent.setup();
    renderForm();
    await user.click(chip('A'));
    await user.selectOptions(screen.getByRole('combobox', { name: /camera/i }), CAMERA);
    await user.click(screen.getByRole('button', { name: 'Capture frame' }));
    await user.click(screen.getByRole('button', { name: 'Deliver frame' }));
    expect(screen.getByRole('radio', { name: 'Captured frame' })).toBeChecked();

    await user.click(chip('B'));

    expect(screen.getByRole('radio', { name: 'Captured frame' })).toBeChecked();
    expect(screen.getByRole('combobox', { name: /camera/i })).toHaveValue(CAMERA);
  });
});
