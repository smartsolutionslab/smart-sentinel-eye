import {
  useChangeCameraAddressMutation,
  useGetCameraAddressQuery,
  type CameraAddress,
} from '@smart-sentinel-eye/shared/api/cameras.api';
import {
  changeCameraAddressSchema,
  type ChangeCameraAddressFormInput,
} from '@smart-sentinel-eye/shared/api/cameras.schema';
import {
  CONFLICT_FALLBACK,
  TERMINAL_REFUSAL_FALLBACK,
  isStaleConflict,
  isTerminalRefusal,
  problemDetail,
} from '@smart-sentinel-eye/shared/api/problemDetail';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { Dialog } from '@smart-sentinel-eye/shared/ui/primitives/Dialog';
import { Input } from '@smart-sentinel-eye/shared/ui/primitives/Input';
import { FormField } from '@smart-sentinel-eye/shared/ui/composites/FormField';
import { zodResolver } from '@hookform/resolvers/zod';
import { useOpening, useResetOnOpen, useSubmitGuard } from '@smart-sentinel-eye/shared/hooks';
import { useForm } from 'react-hook-form';

export interface EditCameraAddressDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  cameraIdentifier: string;
  /** Named only when the server cannot infer the fab. */
  fabId?: string;
  /** Where focus goes on close when the Correct the address button is gone. */
  focusFallback?: () => void;
}

/**
 * Corrects a camera's RTSP address (spec 030 FR-004).
 *
 * <p>
 * No name field: the API does not accept one (spec 029 FR-012, tracked as
 * #1850), so offering it would fail on submit.
 * </p>
 */
export function EditCameraAddressDialog({
  open,
  onOpenChange,
  cameraIdentifier,
  fabId,
  focusFallback,
}: EditCameraAddressDialogProps) {
  // Spec 438 / ADR-0179: the listing and detail carry only the address's origin, so the dialog reads the
  // full address itself, on open, and quotes the version of that read (ADR-0113) rather than the page's.
  const {
    currentData: address,
    isError,
    error: readError,
  } = useGetCameraAddressQuery(fabId === undefined ? { cameraIdentifier } : { cameraIdentifier, fabId }, {
    skip: !open,
    refetchOnMountOrArgChange: true,
  });

  return (
    <Dialog
      open={open}
      onOpenChange={onOpenChange}
      title="Correct the address"
      focusFallback={focusFallback}
      description="The camera keeps its name, its identifier and its history."
    >
      {isError ? (
        <div className="flex flex-col gap-4">
          <p role="alert" className="text-sm text-accent-fault">
            {problemDetail(readError, 'Could not read the current address. Close this and try again.')}
          </p>
          <div className="flex justify-end">
            <Button type="button" variant="ghost" onClick={() => onOpenChange(false)}>
              Cancel
            </Button>
          </div>
        </div>
      ) : address === undefined ? (
        <p role="status" className="text-sm text-fg-muted">
          Reading the current address…
        </p>
      ) : (
        <AddressForm
          key={address.version}
          open={open}
          onOpenChange={onOpenChange}
          cameraIdentifier={cameraIdentifier}
          fabId={fabId}
          address={address}
        />
      )}
    </Dialog>
  );
}

interface AddressFormProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  cameraIdentifier: string;
  fabId?: string;
  address: CameraAddress;
}

function AddressForm({ open, onOpenChange, cameraIdentifier, fabId, address }: AddressFormProps) {
  const [changeAddress, { isLoading, error, reset: resetMutationState }] = useChangeCameraAddressMutation();

  const {
    register,
    handleSubmit,
    formState: { errors },
  } = useForm<ChangeCameraAddressFormInput>({
    resolver: zodResolver(changeCameraAddressSchema),
    defaultValues: { rtspUrl: address.rtspUrl },
  });

  // A stale refusal banner must not greet the next open. The form remounts with each read, so the field
  // starts from what that read returned, not from what a previous attempt left behind. The `key` on the
  // form is what makes that true if the cache entry changes while the dialog is open: Save quotes
  // `address.version`, so the field's default must be the address that version belongs to.
  useResetOnOpen(open, () => {
    resetMutationState();
  });

  const opening = useOpening(open);
  const onSubmit = handleSubmit(async (input) => {
    const change = { cameraIdentifier, rtspUrl: input.rtspUrl, version: address.version };
    const isCurrent = opening();
    const result = await changeAddress(fabId === undefined ? change : { ...change, fabId });

    // Left open on failure, deliberately. What the operator typed stays in the
    // field so they are not made to retype it, and the refusal is next to the
    // input it is about.
    if (!('error' in result) && isCurrent()) {
      onOpenChange(false);
    }
  });

  // ADR-0151, see useSubmitGuard.
  const handleFormSubmit = useSubmitGuard(isLoading, onSubmit);

  return (
    <form onSubmit={handleFormSubmit} className="flex flex-col gap-4">
      <FormField label="RTSP URL" htmlFor="edit-camera-url" error={errors.rtspUrl?.message}>
        <Input
          id="edit-camera-url"
          autoFocus
          autoComplete="off"
          autoCorrect="off"
          spellCheck={false}
          placeholder="rtsp://10.0.5.12/h264"
          {...register('rtspUrl')}
        />
      </FormField>

      <RefusalBanner error={error} />

      <div className="flex justify-end gap-2">
        <Button type="button" variant="ghost" onClick={() => onOpenChange(false)}>
          Cancel
        </Button>
        <Button type="submit" unavailable={isLoading} busy={isLoading}>
          {isLoading ? 'Saving…' : 'Save'}
        </Button>
      </div>
    </form>
  );
}

/**
 * Turns a refusal into advice (FR-006).
 *
 * <p>
 * The order matters, and both branches exist because the alternative is wrong
 * in a way that still renders a message.
 * </p>
 *
 * <p>
 * A <b>terminal</b> refusal is checked first. `CAMERA_RETIRED` is a 409, so
 * generic conflict handling fits it and would say "someone else changed this,
 * reload to see their version" — about a camera nobody changed, where reloading
 * will not help.
 * </p>
 *
 * <p>
 * A <b>stale</b> refusal must say reload, never try again. Resubmitting replays
 * the operator's change over the other writer's, which is the lost update the
 * whole version mechanism exists to prevent — the same point
 * `LayoutEditorDialog` makes.
 * </p>
 */
function RefusalBanner({ error }: { error: unknown }) {
  if (error === undefined || error === null) {
    return null;
  }

  // The two known refusals use *our* wording rather than the server's detail,
  // which is a deliberate divergence from LayoutEditorDialog.
  //
  // CameraCatalog's stale detail reads "Camera '<guid>' is at version 9, not 7.
  // Re-read it and try again." An operator can act on none of that: the
  // identifier is noise, the version numbers are machinery, and "try again" is
  // the phrase most likely to be read alone and acted on — which replays their
  // change over the other writer's. The advice for a lost update is the same in
  // every context, so it belongs here, once.
  //
  // Anything unrecognised still gets the server's detail, because an
  // unrecognised refusal is precisely where the server knows more than we do.
  const message = isTerminalRefusal(error)
    ? TERMINAL_REFUSAL_FALLBACK
    : isStaleConflict(error)
      ? CONFLICT_FALLBACK
      : problemDetail(error, 'Could not save the address. Try again.');

  return (
    <p role="alert" className="text-sm text-accent-fault">
      {message}
    </p>
  );
}
