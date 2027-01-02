import { describe, expect, it } from 'vitest';
import type { LayoutTileInput } from '@smart-sentinel-eye/shared/api/layouts.schema';
import { describeSaveRefusal } from './describeSaveRefusal';

const RETIRED = '11111111-1111-1111-1111-111111111111';
const IN_SERVICE = '22222222-2222-2222-2222-222222222222';

const tile = (row: number, col: number, cameraIdentifier: string) =>
  ({ row, col, cameraIdentifier }) as LayoutTileInput;
const refusal = (title: string, detail: string) => ({ status: 400, data: { title, detail } });
const outsideFab = refusal(
  'LAYOUT_TILE_CAMERA_OUTSIDE_FAB',
  `These cameras are not available in fab 'munich': ${RETIRED}.`,
);

describe('describeSaveRefusal', () => {
  it('Names the tile of a camera that is not available, not its identifier', () => {
    const message = describeSaveRefusal(outsideFab, 'fallback', [tile(0, 0, IN_SERVICE), tile(1, 0, RETIRED)]);

    expect(message).toContain('the camera on tile 2,1 is retired');
    expect(message).not.toContain(RETIRED);
  });

  it('Names every tile of such a camera', () => {
    const message = describeSaveRefusal(outsideFab, 'fallback', [tile(0, 0, RETIRED), tile(0, 1, RETIRED)]);

    expect(message).toContain('tile 1,1 and tile 1,2');
  });

  it('Leaves the answer as it is when no sent tile has the camera', () => {
    expect(describeSaveRefusal(outsideFab, 'fallback')).toBe(outsideFab.data.detail);
  });

  it('Leaves every other refusal as it is', () => {
    const overlap = refusal('LAYOUT_TILE_OVERLAP', `Two tiles overlap near ${RETIRED}.`);

    expect(describeSaveRefusal(overlap, 'fallback', [tile(0, 0, RETIRED)])).toBe(overlap.data.detail);
    expect(describeSaveRefusal(undefined, 'fallback')).toBeNull();
  });
});
