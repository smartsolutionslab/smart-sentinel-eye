import { useLayoutEffect, useMemo } from 'react';
import { useForm } from 'react-hook-form';
import type {
  LayoutRevision,
  useCreateLayoutDraftMutation,
  useEditDraftRevisionMutation,
} from '@smart-sentinel-eye/shared/api/layouts.api';
import {
  buildCells,
  cellsFromTiles,
  createGridDesignerResolver,
  tilesFromCells,
  type GridDesignerValue,
} from '../gridDesignerModel';
import type { LayoutEditTarget } from './layoutEditTarget';
import { useUnsavedChanges } from '../../../app/unsavedChanges';
import { useOpening, type FabChoice } from '@smart-sentinel-eye/shared/hooks';

const EMPTY_CREATE: GridDesignerValue = {
  name: '',
  grid: { rows: 1, cols: 1 },
  cells: buildCells(1, 1),
};

interface LayoutEditorFormInput {
  open: boolean;
  editTarget: LayoutEditTarget | undefined;
  version: number | undefined;
  seed: LayoutRevision | undefined;
  createLayoutDraft: ReturnType<typeof useCreateLayoutDraftMutation>[0];
  editDraftRevision: ReturnType<typeof useEditDraftRevisionMutation>[0];
  newLayoutFab: FabChoice;
  onOpenChange: (open: boolean) => void;
}

export function useLayoutEditorForm({
  open,
  editTarget,
  version,
  seed,
  createLayoutDraft,
  editDraftRevision,
  newLayoutFab,
  onOpenChange,
}: LayoutEditorFormInput) {
  const isEdit = editTarget !== undefined;
  const defaultValues = useMemo<GridDesignerValue>(() => {
    if (editTarget === undefined) return EMPTY_CREATE;
    const grid = seed === undefined ? editTarget.grid : { rows: seed.gridRows, cols: seed.gridCols };
    const tiles = seed === undefined ? editTarget.tiles : seed.tiles;
    return { name: editTarget.name, grid, cells: cellsFromTiles(grid.rows, grid.cols, tiles) };
  }, [editTarget, seed]);

  const form = useForm<GridDesignerValue>({
    resolver: createGridDesignerResolver(isEdit ? 'edit' : 'create'),
    defaultValues,
  });
  const {
    register,
    handleSubmit,
    formState: { errors },
    reset,
  } = form;

  // A layout effect, so the seed lands in the commit that unlocks the designer and no input can precede it.
  useLayoutEffect(() => {
    reset(defaultValues);
  }, [defaultValues, reset]);

  const opening = useOpening(open);
  const onSubmit = handleSubmit(async (value) => {
    const isCurrent = opening();
    const tiles = tilesFromCells(value.cells);
    if (editTarget !== undefined) {
      // FR-002: kept as defence-in-depth alongside `saveBlocked` in useSaveGate (spec
      // 160 FR-002). It narrows `version` for the request below,
      // and — now that the button is `aria-disabled` rather than natively
      // disabled — the form's submit guard, not this check, is what actually
      // keeps this unreached through the UI.
      if (version === undefined) return;
      const result = await editDraftRevision({
        layoutIdentifier: editTarget.layoutIdentifier,
        revisionNumber: editTarget.revisionNumber,
        version,
        grid: value.grid,
        tiles,
      });
      if (!('error' in result) && isCurrent()) {
        reset(defaultValues);
        onOpenChange(false);
      }
      return;
    }
    if (!newLayoutFab.confirm()) return;
    const result = await createLayoutDraft({
      name: value.name,
      grid: value.grid,
      tiles,
      ...newLayoutFab.fabArgument(),
    });
    if (!('error' in result) && isCurrent()) {
      reset(EMPTY_CREATE);
      newLayoutFab.clear();
      onOpenChange(false);
    }
  });

  // Unlike the check below, the name counts: a Reload replaces only the grid and tiles, closing loses both.
  const isDirty = () => JSON.stringify(form.getValues()) !== JSON.stringify(defaultValues);
  // The dialog stays mounted while closed.
  useUnsavedChanges(() => open && isDirty());

  function hasUnsavedChanges() {
    const { grid, cells } = form.getValues();
    return JSON.stringify([grid, cells]) !== JSON.stringify([defaultValues.grid, defaultValues.cells]);
  }

  return { form, register, errors, reset, defaultValues, onSubmit, isDirty, hasUnsavedChanges };
}
