import { useRegisterCameraMutation } from '@smart-sentinel-eye/shared/api/cameras.api';
import { registerCameraSchema, type RegisterCameraInput } from '@smart-sentinel-eye/shared/api/cameras.schema';
import { problemDetail } from '@smart-sentinel-eye/shared/api/problemDetail';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { Dialog } from '@smart-sentinel-eye/shared/ui/primitives/Dialog';
import { Input } from '@smart-sentinel-eye/shared/ui/primitives/Input';
import { FabChoiceField } from '@smart-sentinel-eye/shared/ui/composites/FabChoiceField';
import { FormField } from '@smart-sentinel-eye/shared/ui/composites/FormField';
import { zodResolver } from '@hookform/resolvers/zod';
import { useClearOnClose, useFabChoice, useOpening, useSubmitGuard } from '@smart-sentinel-eye/shared/hooks';
import { useForm } from 'react-hook-form';

export interface RegisterCameraDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  focusFallback?: () => void;
}

export function RegisterCameraDialog({ open, onOpenChange, focusFallback }: RegisterCameraDialogProps) {
  const [registerCamera, { isLoading, error, reset: resetMutationState }] = useRegisterCameraMutation();

  // Not a form field: the fab travels as a query parameter, and the schema mirrors the body.
  const fabChoice = useFabChoice(open, 'Choose which fab this camera belongs to.');

  const {
    register,
    handleSubmit,
    formState: { errors },
    reset,
  } = useForm<RegisterCameraInput>({
    resolver: zodResolver(registerCameraSchema),
    defaultValues: { name: '', rtspUrl: '' },
  });

  // Runs on every close and once on mount while closed; why it watches `open` and not onOpenChange is in useClearOnClose.
  useClearOnClose(open, () => {
    resetMutationState();
    reset();
  });

  const opening = useOpening(open);
  const save = async (input: RegisterCameraInput) => {
    if (!fabChoice.confirm()) return;

    const isCurrent = opening();
    const result = await registerCamera({ ...input, ...fabChoice.fabArgument() });
    if (!('error' in result) && isCurrent()) {
      reset();
      fabChoice.clear();
      onOpenChange(false);
    }
  };

  const backendError = problemDetail(error, 'Could not register the camera. Try again.');

  // ADR-0151, see useSubmitGuard. It refuses before the missing-fab check too, since nothing should be re-validated
  // mid-request.
  const handleFormSubmit = useSubmitGuard(isLoading, (event) => handleSubmit(save)(event));

  return (
    <Dialog
      open={open}
      onOpenChange={onOpenChange}
      focusFallback={focusFallback}
      title="Register a camera"
      description="Provide a unique name and the camera's RTSP URL."
    >
      <form onSubmit={handleFormSubmit} className="flex flex-col gap-4">
        <FormField label="Name" htmlFor="register-camera-name" error={errors.name?.message}>
          <Input id="register-camera-name" autoFocus {...register('name')} />
        </FormField>

        <FabChoiceField id="camera-fab-id" choice={fabChoice} />
        <FormField label="RTSP URL" htmlFor="register-camera-url" error={errors.rtspUrl?.message}>
          <Input id="register-camera-url" placeholder="rtsp://10.0.5.12/h264" {...register('rtspUrl')} />
        </FormField>
        {backendError !== null && (
          <p role="alert" className="text-sm text-accent-fault">
            {backendError}
          </p>
        )}
        <div className="flex justify-end gap-2">
          <Button type="button" variant="secondary" onClick={() => onOpenChange(false)}>
            Cancel
          </Button>
          <Button type="submit" unavailable={isLoading} busy={isLoading}>
            {isLoading ? 'Registering…' : 'Register'}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}
