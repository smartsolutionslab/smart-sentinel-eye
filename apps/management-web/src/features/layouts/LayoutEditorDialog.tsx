import { useRef, type ComponentRef } from 'react';
import { useFabChoice, useLatestAccessToken, useRereadOnOpen } from '@smart-sentinel-eye/shared/hooks';
import { useCreateLayoutDraftMutation, useEditDraftRevisionMutation } from '@smart-sentinel-eye/shared/api/layouts.api';
import { useListOverlaysQuery } from '@smart-sentinel-eye/shared/api/overlays.api';
import { CONFLICT_FALLBACK, isStaleConflict, problemCode } from '@smart-sentinel-eye/shared/api/problemDetail';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { Dialog } from '@smart-sentinel-eye/shared/ui/primitives/Dialog';
import { Input } from '@smart-sentinel-eye/shared/ui/primitives/Input';
import { ChainRecoveryNotice } from '@smart-sentinel-eye/shared/ui/composites/ChainRecoveryNotice';
import { FabChoiceField } from '@smart-sentinel-eye/shared/ui/composites/FabChoiceField';
import { FormField } from '@smart-sentinel-eye/shared/ui/composites/FormField';
import { useAuth } from 'react-oidc-context';
import { useDiscardQuestion } from '../../app/useDiscardQuestion';
import { useStoredDraft } from '../useStoredDraft';
import { GridDesigner } from './GridDesigner';
import { NotADraftNotice } from '../NotADraftNotice';
import { isSameTiling, resetCameraDependents } from './gridDesignerModel';
import { TileView } from './tileView/TileView';
import { useCanEditOverlays } from './tileView/useCanEditOverlays';
import { CameraFilterField } from './layoutEditor/CameraFilterField';
import { describeSaveRefusal } from './layoutEditor/describeSaveRefusal';
import type { LayoutEditTarget } from './layoutEditor/layoutEditTarget';
import { useDraftSeed } from './layoutEditor/useDraftSeed';
import { useLayoutChain } from './layoutEditor/useLayoutChain';
import { useLayoutEditorForm } from './layoutEditor/useLayoutEditorForm';
import { useSaveGate } from './layoutEditor/useSaveGate';
import { useTileView } from './layoutEditor/useTileView';
import { isOfAnotherFab, useCameraPicker } from './layoutEditor/useCameraPicker';
import { useResetMutationsOnClose } from './layoutEditor/useResetMutationsOnClose';

export type { LayoutEditTarget };

const NOT_DRAFT_NOTICE_ID = 'layout-not-draft-notice';

export interface LayoutEditorDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** When set the dialog edits an existing draft (US4); otherwise it creates. */
  editTarget?: LayoutEditTarget;
  /** Where focus goes on close when the button that opened the dialog is gone. */
  focusFallback?: () => void;
}

export function LayoutEditorDialog({ open, onOpenChange, editTarget, focusFallback }: LayoutEditorDialogProps) {
  const isEdit = editTarget !== undefined;
  const [createLayoutDraft, createState] = useCreateLayoutDraftMutation();
  const [editDraftRevision, editState] = useEditDraftRevisionMutation();

  const { currentChain, chainFailed, chainFetching, requestId, refetchChain } = useLayoutChain(
    editTarget?.layoutIdentifier,
  );
  const { seed, notDraft } = useDraftSeed(editTarget, { currentChain, chainFetching, chainFailed, requestId });
  const storedRevision = currentChain?.revisions?.find(
    (revision) => revision.revisionNumber === editTarget?.revisionNumber && revision.state === 'Draft',
  );
  const { draft, baseVersion, replaced, adoptNextRead } = useStoredDraft({
    draftKey: editTarget && `${editTarget.layoutIdentifier}/${editTarget.revisionNumber}`,
    seed,
    stored: storedRevision,
    version: currentChain?.version,
    reading: chainFetching,
    readFailed: chainFailed,
    isSame: isSameTiling,
  });
  const { isLoading, error, originalArgs } = isEdit ? editState : createState;
  const notDraftNoticeRef = useRef<ComponentRef<'p'>>(null);
  const awaitingSeed = isEdit && seed === undefined;

  useResetMutationsOnClose(open, createState, editState);
  const newLayoutFab = useFabChoice(open, 'Choose which fab this layout belongs to.');

  const {
    cameraFilter,
    setCameraFilter,
    cameras,
    cameraItems,
    camerasLoading,
    camerasFailed,
    camerasTruncated,
    knownCameras,
    filtering,
    cameraFilterStatus,
    cameraNoticeId,
  } = useCameraPicker(open, isEdit ? currentChain?.fab : newLayoutFab.fabId || undefined);
  const overlaysQuery = useListOverlaysQuery('Published');
  const { data: overlays, isLoading: overlaysLoading } = overlaysQuery;
  useRereadOnOpen(open, overlaysQuery);

  const { askBefore, dismiss, question } = useDiscardQuestion();
  const { form, register, errors, reset, defaultValues, onSubmit, isDirty, hasUnsavedChanges } = useLayoutEditorForm({
    open,
    editTarget,
    version: baseVersion,
    seed: draft,
    createLayoutDraft,
    editDraftRevision,
    newLayoutFab,
    onOpenChange: (next) => {
      dismiss();
      onOpenChange(next);
    },
  });

  // "Try again" is the wrong advice on a stale conflict — resubmitting replays
  // the same stale intent over whoever wrote in between, which is the overwrite
  // this whole mechanism exists to prevent. A name collision keeps it, because
  // there retrying with a different name is exactly what the operator should do.
  // A revision that has left draft is the same: only a re-read shows the way forward.
  const staleConflict = isStaleConflict(error);
  const notDraftRefusal = problemCode(error) === 'LAYOUT_REVISION_NOT_DRAFT';
  let fallback = 'Could not save the layout. Try again.';
  if (staleConflict) fallback = CONFLICT_FALLBACK;
  else if (notDraftRefusal) fallback = 'This revision is no longer a draft. Reload to see its current state.';
  const backendError = describeSaveRefusal(error, fallback, originalArgs?.tiles);

  const { saveRef, saveBlocked, handleFormSubmit } = useSaveGate({
    isLoading,
    knownCameras,
    isEdit,
    currentChain,
    chainFetching,
    chainFailed,
    draftReady: seed !== undefined && !notDraft,
    onSubmit,
  });

  const overlayItems = overlays?.published ?? [];

  const dropCamerasOfOtherFabs = (fab: string): void => {
    if (fab === '') return;
    form.getValues('cells').forEach((cell, index) => {
      if (!isOfAnotherFab(knownCameras.get(cell.cameraIdentifier), fab)) return;
      form.setValue(`cells.${index}.cameraIdentifier`, '');
      resetCameraDependents(form.setValue, index);
    });
  };

  const { tileViewIndex, setTileViewIndex, watchedGrid, watchedCells, assignOverlay } = useTileView(form, open);
  const canEditOverlays = useCanEditOverlays();
  // `auth?.`: tests mount the dialog with no `<AuthProvider>`, where `useAuth()` returns undefined.
  const auth = useAuth();
  const getToken = useLatestAccessToken(auth?.user?.access_token);

  // One close path: Cancel and Escape must ask the same question and discard the same entries.
  const close = () =>
    askBefore(isDirty(), () => {
      reset(defaultValues);
      onOpenChange(false);
    });

  return (
    <Dialog
      size="wide"
      open={open}
      focusFallback={focusFallback}
      onOpenChange={(next) => {
        if (!next) close();
      }}
      title={isEdit ? 'Edit layout' : 'New layout'}
      description={
        isEdit
          ? 'Adjust the grid and tiles, then save the draft.'
          : 'Name the layout, pick a grid size, and assign a camera to each tile. It starts as a draft.'
      }
    >
      <form onSubmit={handleFormSubmit} className="flex flex-col gap-4">
        {!isEdit && (
          <FormField label="Name" htmlFor="layout-name" error={errors.name?.message}>
            <Input id="layout-name" autoFocus {...register('name')} />
          </FormField>
        )}
        {!isEdit && <FabChoiceField id="layout-fab-id" choice={newLayoutFab} onChosen={dropCamerasOfOtherFabs} />}
        <CameraFilterField
          cameraFilter={cameraFilter}
          setCameraFilter={setCameraFilter}
          camerasTruncated={camerasTruncated}
          shownCount={cameraItems.length}
          totalCount={cameras?.count}
          cameraNoticeId={cameraNoticeId}
          cameraFilterStatus={cameraFilterStatus}
        />
        <fieldset disabled={awaitingSeed} aria-busy={(awaitingSeed && !notDraft) || undefined} className="min-w-0">
          <GridDesigner
            // A new fab must not bring tiles back from the sizes tried out before it.
            key={newLayoutFab.fabId}
            form={form}
            cameras={cameraItems}
            knownCameras={knownCameras}
            overlays={overlayItems}
            camerasLoading={camerasLoading}
            overlaysLoading={overlaysLoading}
            camerasFailed={camerasFailed}
            cameraFilterActive={filtering}
            cameraNoticeId={cameraNoticeId}
            onOpenTileView={setTileViewIndex}
          />
        </fieldset>
        {isEdit && (
          <NotADraftNotice
            id={NOT_DRAFT_NOTICE_ID}
            ref={notDraftNoticeRef}
            message={notDraft ? 'This revision is no longer a draft.' : undefined}
          />
        )}
        <ChainRecoveryNotice
          noun="layout"
          readFailed={chainFailed}
          reReading={chainFetching}
          onReRead={() => void refetchChain()}
          backendError={backendError}
          offerReload={staleConflict || notDraftRefusal}
          reloadDiscardsEdits={() => replaced && hasUnsavedChanges()}
          onReload={() => {
            if (replaced || !hasUnsavedChanges()) adoptNextRead();
            void refetchChain();
          }}
          // A Save blocked for good is no place to land; the reason is.
          onReadRecovered={() => (notDraft ? notDraftNoticeRef.current?.focus() : saveRef.current?.focus())}
          saveAvailable={!saveBlocked && !replaced}
        />
        <div className="flex justify-end gap-2">
          <Button type="button" variant="secondary" onClick={close}>
            Cancel
          </Button>
          {/*
            `unavailable` (ADR-0151), not the native `disabled` attribute —
            it emits `aria-disabled` and the dimming classes without blurring
            the focused element, the same finding this repo already shipped
            twice: `ChainRecoveryNotice.tsx:31-33` (spec 156) and
            `OverlayEditor.tsx:649-657` (spec 154). `saveBlocked` (from useSaveGate) is
            what defines the gate; `handleFormSubmit` on the form is what
            actually enforces it now that the button stays clickable.
          */}
          <Button
            ref={saveRef}
            type="submit"
            unavailable={saveBlocked}
            aria-describedby={notDraft ? NOT_DRAFT_NOTICE_ID : undefined}
            className="aria-disabled:cursor-progress"
          >
            {isLoading ? 'Saving…' : isEdit ? 'Save draft' : 'Save as draft'}
          </Button>
        </div>
      </form>
      {/* After the form, not inside it: a portal keeps React's event tree, and the view's buttons must not submit it. */}
      <TileView
        open={tileViewIndex !== null}
        layoutIdentifier={editTarget?.layoutIdentifier}
        onOpenChange={(next) => {
          if (!next) setTileViewIndex(null);
        }}
        grid={watchedGrid}
        cells={watchedCells}
        cellIndex={tileViewIndex ?? 0}
        onAssignOverlay={assignOverlay}
        getToken={getToken}
        canEditOverlays={canEditOverlays}
      />
      {question}
    </Dialog>
  );
}
