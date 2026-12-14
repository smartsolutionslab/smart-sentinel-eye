import type { LayoutTile } from '@smart-sentinel-eye/shared/api/layouts.api';

/**
 * The draft revision the dialog saves onto, with the grid and tiles it opens
 * with. The page supplies it either from a draft it has just branched or from
 * one already open on the chain. The grid and tiles are what the designer shows
 * until the dialog's own read of the draft seeds it.
 */
export interface LayoutEditTarget {
  layoutIdentifier: string;
  revisionNumber: number;
  name: string;
  grid: { rows: number; cols: number };
  tiles: LayoutTile[];
}
