import { useState } from 'react';
import { useWatch, type UseFormReturn } from 'react-hook-form';
import type { GridDesignerValue } from '../gridDesignerModel';

export function useTileView(form: UseFormReturn<GridDesignerValue>, dialogOpen: boolean) {
  // The tile view shows the form's own cells, saved or not, and writes an assigned overlay back into
  // them: it is the same unsaved state the designer's overlay select changes, and saves nothing.
  const [tileViewIndex, setTileViewIndex] = useState<number | null>(null);
  // The dialog stays mounted while closed, so an index left behind would reopen the view with it.
  if (!dialogOpen && tileViewIndex !== null) setTileViewIndex(null);
  const watchedGrid = useWatch({ control: form.control, name: 'grid' });
  const watchedCells = useWatch({ control: form.control, name: 'cells' });
  const assignOverlay = (cellIndex: number, overlayIdentifier: string) =>
    form.setValue(`cells.${cellIndex}.overlayIdentifier`, overlayIdentifier, { shouldDirty: true });
  return { tileViewIndex, setTileViewIndex, watchedGrid, watchedCells, assignOverlay };
}
