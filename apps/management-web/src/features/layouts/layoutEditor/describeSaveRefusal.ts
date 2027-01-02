import type { LayoutTileInput } from '@smart-sentinel-eye/shared/api/layouts.schema';
import { problemCode, problemDetail } from '@smart-sentinel-eye/shared/api/problemDetail';

/** What a refused save says. The server names a camera by identifier, which is shown nowhere else; its tile is on screen. */
export function describeSaveRefusal(
  error: unknown,
  fallback: string,
  sent: readonly LayoutTileInput[] = [],
): string | null {
  const detail = problemDetail(error, fallback);
  if (detail === null || problemCode(error) !== 'LAYOUT_TILE_CAMERA_OUTSIDE_FAB') return detail;

  const refused = sent
    .filter((tile) => detail.includes(tile.cameraIdentifier))
    .map((tile) => `tile ${tile.row + 1},${tile.col + 1}`);
  if (refused.length === 0) return detail;

  return `Not saved: the camera on ${refused.join(' and ')} is retired or belongs to another fab. Choose another one or empty the cell.`;
}
