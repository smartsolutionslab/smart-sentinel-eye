import {
  useCreateOverlayDraftMutation,
  useEditDraftOverlayRevisionMutation,
  type OverlayElement,
} from '@smart-sentinel-eye/shared/api/overlays.api';
import { MAX_ELEMENTS } from '@smart-sentinel-eye/shared/api/overlays.schema';
import { useLatestAccessToken, useOpening } from '@smart-sentinel-eye/shared/hooks';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { Input } from '@smart-sentinel-eye/shared/ui/primitives/Input';
import { ChainRecoveryNotice } from '@smart-sentinel-eye/shared/ui/composites/ChainRecoveryNotice';
import { FormField } from '@smart-sentinel-eye/shared/ui/composites/FormField';
import { OverlayEditor, type OverlayEditorValue } from '@smart-sentinel-eye/shared/ui/composites/OverlayEditor';
import { useBackdropCapture } from '@smart-sentinel-eye/shared/ui/composites/useBackdropCapture';
import { useAuth } from 'react-oidc-context';
import { OverlayLayerList } from '@smart-sentinel-eye/shared/ui/composites/OverlayLayerList';
import { layerName } from '@smart-sentinel-eye/shared/ui/composites/overlayLayers';
import { CameraFrameGrabber } from '../CameraFrameGrabber';
import { NotADraftNotice } from '../NotADraftNotice';
import type { OverlayEditTarget } from './overlayDraftForm/overlayEditTarget';
import { DEFAULT_INPUT, useOverlayDraftFormState } from './overlayDraftForm/useOverlayDraftFormState';
import { useElementSelection } from './overlayDraftForm/useElementSelection';
import { useRefusedElements } from './overlayDraftForm/useRefusedElements';
import { useCameraChoices } from './overlayDraftForm/useCameraChoices';
import { useResolvedPreview } from './overlayDraftForm/useResolvedPreview';
import { useDraftChain } from './overlayDraftForm/useDraftChain';
import { describeSaveRefusal } from './overlayDraftForm/describeSaveRefusal';
import { OverlapStatus } from './overlayDraftForm/OverlapStatus';
import { TextErrorAlert } from './overlayDraftForm/TextErrorAlert';
import { useSaveGate } from './overlayDraftForm/useSaveGate';
import { useUnmountMutationReset } from './overlayDraftForm/useUnmountMutationReset';
import { useStoredDraft } from '../useStoredDraft';
import clsx from 'clsx';
import { useId, useImperativeHandle, useMemo, useRef, type ComponentRef, type Ref } from 'react';
import { Controller } from 'react-hook-form';

export type { OverlayEditTarget };

export interface OverlayDraftFormProps {
  /** When set the form edits an existing draft (spec 152); otherwise it creates. */
  editTarget?: OverlayEditTarget;
  /** Called once a save succeeds. */
  onDone: () => void;
  /** Called when the operator cancels. Never preceded by a request. */
  onCancel: () => void;
  /**
   * Spec 305 (#2350) FR-006. Forwarded verbatim to `OverlayEditor`'s own
   * `canvasWidthPx`/`canvasHeightPx` — this form owns no sizing of its own,
   * only the host page's `useCanvasFit` does.
   */
  canvasWidthPx?: number;
  canvasHeightPx?: number;
  /**
   * Phase-6 should-fix 4 (#2350). `OverlayEditPage` passes this while it is
   * still showing the PLACEHOLDER `editTarget` (the chain's first read is
   * in flight, nothing real to edit yet) — without it the placeholder's
   * text field and label are both interactive, and whatever the operator
   * types or drags into them is silently replaced the instant the real
   * seed lands and `reset(defaultValues)` runs. Save is already gated by
   * `saveBlocked` regardless of this prop (`currentChain === undefined`
   * during this same window), so this only closes the input side, not the
   * submit side.
   */
  readOnly?: boolean;
  /** Spec 466. The tile's camera, preselected in the editor's picker. Absent keeps today's empty start. */
  backdropCameraIdentifier?: string;
  /** Spec 466. Told the live element set after every edit, so a host can show it before it is saved. */
  onElementsChange?: (elements: OverlayElement[]) => void;
  /** Lets a host that can close around the form ask first whether that would drop changes. */
  isDirtyRef?: Ref<() => boolean>;
}

function isSameElements(left: OverlayElement[], right: OverlayElement[]): boolean {
  return left === right || JSON.stringify(left) === JSON.stringify(right);
}

/** Phase-6 should-fix 4 (#2350) — `readOnly`'s `OverlayEditor.onChange` override. */
function noop(): void {}

export function OverlayDraftForm({
  editTarget,
  onDone,
  onCancel,
  canvasWidthPx,
  canvasHeightPx,
  readOnly = false,
  backdropCameraIdentifier,
  onElementsChange,
  isDirtyRef,
}: OverlayDraftFormProps) {
  const isEdit = editTarget !== undefined;
  const [createOverlayDraft, createState] = useCreateOverlayDraftMutation();
  const [editDraftOverlayRevision, editState] = useEditDraftOverlayRevisionMutation();

  const { currentChain, chainFailed, chainFetching, refetchChain } = useDraftChain(editTarget?.overlayIdentifier);
  const readRevision = currentChain?.revisions?.find(
    (revision) => revision.revisionNumber === editTarget?.revisionNumber,
  );
  // Published or discarded elsewhere: no re-read brings the draft back, so Save must not stay on offer.
  const notDraft = readRevision !== undefined && readRevision.state !== 'Draft';
  const storedRevision = notDraft ? undefined : readRevision;
  const { draft, baseVersion, replaced, adoptNextRead } = useStoredDraft({
    draftKey: editTarget && `${editTarget.overlayIdentifier}/${editTarget.revisionNumber}`,
    seed: editTarget?.elements,
    stored: storedRevision?.elements,
    version: currentChain?.version,
    reading: chainFetching,
    readFailed: chainFailed,
    isSame: isSameElements,
  });
  const shownTarget = useMemo(
    () => (editTarget === undefined || draft === undefined ? editTarget : { ...editTarget, elements: draft }),
    [editTarget, draft],
  );
  const { isLoading, error } = isEdit ? editState : createState;

  // `auth?.`: this form is exercised in tests with no `<AuthProvider>`, where `useAuth()` returns undefined.
  const auth = useAuth();
  const getToken = useLatestAccessToken(auth?.user?.access_token);

  useUnmountMutationReset(createState, editState);

  const {
    control,
    register,
    handleSubmit,
    errors,
    reset,
    defaultValues,
    fields,
    append,
    move,
    remove,
    elements,
    isDirty,
    hasUnsavedChanges,
  } = useOverlayDraftFormState(shownTarget, onElementsChange);
  useImperativeHandle(isDirtyRef, () => isDirty);
  const {
    selectedIndex,
    selectedId,
    editorKey,
    chooseElement,
    selectFirstInvalidElement,
    addElement,
    moveElement,
    removeElement,
  } = useElementSelection({ fields, elements, append, move, remove, readOnly });
  const { refused, fieldRefused, onRefusedChange, showRefusedField } = useRefusedElements(
    fields,
    selectedId,
    chooseElement,
  );
  const selectedElement = elements[selectedIndex];
  const selectedIsText = selectedElement?.kind === 'Text';

  const { resolvedPreview, isResolving, resolveFailed } = useResolvedPreview(selectedElement);

  const cameras = useCameraChoices();
  // Above the keyed editor, which is remounted for each selected layer.
  const backdropCapture = useBackdropCapture(backdropCameraIdentifier ?? '');

  const opening = useOpening(true);
  const onSubmit = handleSubmit(async (input) => {
    const isCurrent = opening();
    if (editTarget !== undefined) {
      // FR-013: kept as defence-in-depth alongside `saveBlocked` below (spec
      // 160 FR-002). Before spec 160 this was the only guard and the button
      // itself was natively `disabled`, so this really was unreachable
      // through the UI; now the button is `aria-disabled` (clickable) and
      // the form's submit guard is the one that actually keeps this
      // unreached — this still narrows `baseVersion` for the request
      // below, and stays as a second line of defence rather than
      // trusting the caller. Not the silent no-op `LayoutEditorDialog.tsx:183`
      // uses, which this deliberately does not copy (that button gives no
      // explanation at all).
      if (baseVersion === undefined) return;
      // FR-018: the whole set, all N elements — not just the one the form
      // shows. `ReplaceElements`/FR-006 make an edit a wholesale replacement,
      // so sending only the one element the editor shows would silently
      // delete every other element on the draft's first console edit.
      const result = await editDraftOverlayRevision({
        overlayIdentifier: editTarget.overlayIdentifier,
        revisionNumber: editTarget.revisionNumber,
        version: baseVersion,
        elements: input.elements,
      });
      if (!('error' in result) && isCurrent()) {
        reset(defaultValues);
        onDone();
      }
      return;
    }
    const result = await createOverlayDraft(input);
    if (!('error' in result) && isCurrent()) {
      reset(DEFAULT_INPUT);
      onDone();
    }
  }, selectFirstInvalidElement);

  const { backendError, offerReload } = describeSaveRefusal(error);

  const notDraftNoticeId = useId();
  const notDraftNoticeRef = useRef<ComponentRef<'p'>>(null);
  const { saveRef, saveBlocked, handleFormSubmit } = useSaveGate({
    isLoading,
    isEdit,
    notDraft,
    currentChain,
    chainFetching,
    chainFailed,
    fieldRefused,
    showRefusedField,
    onSubmit,
  });

  return (
    <form onSubmit={handleFormSubmit} className="flex flex-col gap-4">
      {!isEdit && (
        <FormField label="Name" htmlFor="overlay-name" error={errors.name?.message}>
          <Input id="overlay-name" autoFocus {...register('name')} />
        </FormField>
      )}
      {selectedElement !== undefined && (
        // `disabled` refuses the placeholder's fields visibly; the no-op `onChange` below also covers dragging the label.
        <fieldset
          disabled={readOnly}
          aria-busy={readOnly || undefined}
          className={clsx('min-w-0', readOnly && 'pointer-events-none opacity-60')}
        >
          <Controller
            key={editorKey}
            control={control}
            name={`elements.${selectedIndex}`}
            render={({ field }) => (
              <OverlayEditor
                key={editorKey}
                value={field.value as OverlayEditorValue}
                layerName={layerName(elements[selectedIndex]!, selectedIndex, elements)}
                inertElements={{
                  below: elements.slice(0, selectedIndex),
                  above: elements.slice(selectedIndex + 1),
                }}
                onChange={readOnly ? noop : field.onChange}
                refused={refused}
                onRefusedChange={onRefusedChange}
                canvasWidthPx={canvasWidthPx}
                canvasHeightPx={canvasHeightPx}
                getToken={getToken}
                initialCamera={backdropCameraIdentifier}
                backdropCapture={backdropCapture}
                resolvedPreview={resolvedPreview}
                isResolving={isResolving}
                resolveFailed={resolveFailed}
                cameras={cameras}
                renderFrameGrabber={({ cameraIdentifier, onCaptured, onFailed }) => (
                  <CameraFrameGrabber
                    cameraIdentifier={cameraIdentifier}
                    getToken={getToken}
                    onCaptured={onCaptured}
                    onFailed={onFailed}
                  />
                )}
              />
            )}
          />
        </fieldset>
      )}
      <div aria-busy={readOnly || undefined} className={readOnly ? 'pointer-events-none opacity-60' : undefined}>
        <OverlayLayerList
          elements={elements}
          rowIds={fields.map((field) => field.id)}
          selectedId={selectedId}
          onSelect={chooseElement}
          onMove={moveElement}
          onRemove={removeElement}
          onAdd={addElement}
          canAdd={fields.length < MAX_ELEMENTS}
          canRemove={fields.length > 1}
          readOnly={readOnly}
        />
      </div>
      <OverlapStatus elements={elements} rows={fields} />
      {selectedIsText && <TextErrorAlert errors={errors} selectedIndex={selectedIndex} />}
      {isEdit && (
        <NotADraftNotice
          id={notDraftNoticeId}
          ref={notDraftNoticeRef}
          message={
            notDraft ? 'This revision has left draft, so these changes can no longer be saved to it.' : undefined
          }
        />
      )}
      {/*
        Not gated on `isEdit`: the chain query is `skipToken` outside edit
        mode, so `chainFailed`/`chainFetching` are already inert there, and
        create mode's own `backendError` (a name clash) still needs to
        render through this same composite (phase-6 review, the "one alert
        at a time" comment this replaces applied to both modes).
      */}
      <ChainRecoveryNotice
        noun="overlay"
        readFailed={chainFailed}
        reReading={chainFetching}
        onReRead={() => void refetchChain()}
        backendError={backendError}
        offerReload={offerReload}
        reloadDiscardsEdits={() => replaced && hasUnsavedChanges()}
        onReload={() => {
          if (replaced || !hasUnsavedChanges()) adoptNextRead();
          void refetchChain();
        }}
        onReadRecovered={() => (notDraft ? notDraftNoticeRef : saveRef).current?.focus()}
        saveAvailable={!saveBlocked && !replaced}
      />
      <div className="flex justify-end gap-2">
        <Button type="button" variant="secondary" onClick={onCancel}>
          Cancel
        </Button>
        {/*
          `unavailable` (ADR-0151), not the native `disabled` attribute —
          it emits `aria-disabled` and the dimming classes without blurring
          the focused element, the same finding this repo already shipped
          twice: `ChainRecoveryNotice.tsx:31-33` (spec 156) and
          `OverlayEditor.tsx:649-657` (spec 154). `saveBlocked` above is
          what defines the gate; `handleFormSubmit` on the form is what
          actually enforces it now that the button stays clickable.
        */}
        <Button
          ref={saveRef}
          type="submit"
          unavailable={saveBlocked}
          aria-describedby={notDraft ? notDraftNoticeId : undefined}
          className="aria-disabled:cursor-progress"
        >
          {isLoading ? 'Saving…' : isEdit ? 'Save draft' : 'Save as draft'}
        </Button>
      </div>
    </form>
  );
}
