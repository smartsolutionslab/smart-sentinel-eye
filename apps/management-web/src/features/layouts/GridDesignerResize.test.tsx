import { fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useForm, useWatch } from 'react-hook-form';
import { describe, expect, it } from 'vitest';
import type { CameraSummary } from '@smart-sentinel-eye/shared/api/cameras.api';
import { GridDesigner } from './GridDesigner';
import { cellsFromTiles, tilesFromCells, type GridDesignerValue } from './gridDesignerModel';

const camera = (index: number): CameraSummary => ({
  cameraIdentifier: `${index}`.repeat(8) + '-1111-1111-1111-111111111111',
  version: 1,
  fab: 'munich',
  name: `Camera ${index}`,
  rtspUrl: 'rtsp://10.0.5.1/h264',
  registeredAt: '2026-05-24T10:00:00Z',
  status: 'Registered',
});
const CAMERAS = [1, 2, 3, 4].map(camera);

const tile = (index: number, row: number, col: number, rowSpan = 1, colSpan = 1) => ({
  cameraIdentifier: camera(index).cameraIdentifier,
  overlayIdentifier: null,
  row,
  col,
  rowSpan,
  colSpan,
});
const FULL = [tile(1, 0, 0), tile(2, 0, 1), tile(3, 1, 0), tile(4, 1, 1)];

const shownTiles = () => JSON.parse(screen.getByTestId('tiles').textContent) as unknown[];

function Harness({ tiles }: { tiles: typeof FULL }) {
  const form = useForm<GridDesignerValue>({
    defaultValues: { name: 'wall', grid: { rows: 2, cols: 2 }, cells: cellsFromTiles(2, 2, tiles) },
  });
  const cells = useWatch({ control: form.control, name: 'cells' });
  return (
    <>
      <GridDesigner form={form} cameras={CAMERAS} overlays={[]} camerasLoading={false} overlaysLoading={false} />
      <output data-testid="tiles">{JSON.stringify(tilesFromCells(cells))}</output>
    </>
  );
}

const size = (label: string) => screen.getByRole('radio', { name: label });

describe('GridDesigner - trying out grid sizes', () => {
  it('Keeps every tile when the arrow keys pass through smaller sizes on the way to a larger one', async () => {
    const user = userEvent.setup();
    render(<Harness tiles={FULL} />);
    size('2×2').focus();

    await user.keyboard('{ArrowRight}{ArrowRight}{ArrowRight}{ArrowRight}');

    expect(size('3×3')).toBeChecked();
    expect(shownTiles()).toEqual(FULL);
  });

  it('Brings a tile back at its old size when the grid is made smaller and then larger again', async () => {
    const user = userEvent.setup();
    const wide = [tile(1, 0, 0, 1, 2), tile(3, 1, 0)];
    render(<Harness tiles={wide} />);

    await user.click(size('1×1'));
    expect(shownTiles()).toEqual([tile(1, 0, 0)]);
    await user.click(size('2×2'));

    expect(shownTiles()).toEqual(wide);
  });

  it('Starts from what the operator changed at the smaller size, not from before it', async () => {
    const user = userEvent.setup();
    render(<Harness tiles={FULL} />);
    await user.click(size('1×2'));

    fireEvent.change(screen.getAllByLabelText('Camera')[0]!, { target: { value: camera(3).cameraIdentifier } });
    await user.click(size('2×2'));

    expect(shownTiles()[0]).toEqual(tile(3, 0, 0));
    expect(shownTiles()[1]).toEqual(tile(2, 0, 1));
  });
});
