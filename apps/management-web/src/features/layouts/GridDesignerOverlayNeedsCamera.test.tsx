import { describe, it, expect } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useForm } from 'react-hook-form';
import { GridDesigner } from './GridDesigner';
import { buildCells, type GridDesignerValue } from './gridDesignerModel';

const CAMERA = '11111111-1111-1111-1111-111111111111';
const OVERLAY = '33333333-3333-3333-3333-333333333333';

function Designer() {
  const form = useForm<GridDesignerValue>({
    defaultValues: { name: '', grid: { rows: 1, cols: 1 }, cells: buildCells(1, 1) },
  });
  return (
    <GridDesigner
      form={form}
      cameras={[
        {
          cameraIdentifier: CAMERA,
          version: 1,
          fab: 'munich',
          name: 'Line-1',
          rtspUrl: 'rtsp://10.0.5.12',
          registeredAt: '2026-05-25T10:00:00Z',
          status: 'Registered',
        },
      ]}
      overlays={[
        {
          overlayIdentifier: OVERLAY,
          name: 'Line 3 label',
          revisionNumber: 1,
          elements: [],
          publishedAt: '2026-05-25T10:00:00Z',
        },
      ]}
      camerasLoading={false}
      overlaysLoading={false}
    />
  );
}

const camera = () => screen.getByRole('combobox', { name: /camera/i });
const overlay = () => screen.getByRole('combobox', { name: /overlay/i });

describe('GridDesigner overlay on a tile', () => {
  it('Is unavailable, and says why, until the tile has a camera', async () => {
    const user = userEvent.setup();
    render(<Designer />);

    expect(overlay()).toBeDisabled();
    expect(overlay()).toHaveDisplayValue('Choose a camera first');

    await user.selectOptions(camera(), CAMERA);

    expect(overlay()).toBeEnabled();
    expect(overlay()).toHaveDisplayValue('(none)');
  });

  it('Is taken off the tile when the camera is cleared', async () => {
    const user = userEvent.setup();
    render(<Designer />);
    await user.selectOptions(camera(), CAMERA);
    await user.selectOptions(overlay(), OVERLAY);

    await user.selectOptions(camera(), '');
    await user.selectOptions(camera(), CAMERA);

    expect(overlay()).toHaveValue('');
  });
});
