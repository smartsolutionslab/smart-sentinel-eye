import { useDefineVariableMutation } from '@smart-sentinel-eye/shared/api/systemVariables.api';
import { defineVariableSchema, type DefineVariableInput } from '@smart-sentinel-eye/shared/api/systemVariables.schema';
import { problemDetail } from '@smart-sentinel-eye/shared/api/problemDetail';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { Dialog } from '@smart-sentinel-eye/shared/ui/primitives/Dialog';
import { Input } from '@smart-sentinel-eye/shared/ui/primitives/Input';
import { FabChoiceField } from '@smart-sentinel-eye/shared/ui/composites/FabChoiceField';
import { FormField } from '@smart-sentinel-eye/shared/ui/composites/FormField';
import { FormErrorSummary } from '@smart-sentinel-eye/shared/ui/composites/FormErrorSummary';
import { zodResolver } from '@hookform/resolvers/zod';
import { useClearOnClose, useFabChoice, useOpening, useSubmitGuard } from '@smart-sentinel-eye/shared/hooks';
import { useEffect } from 'react';
import { useForm } from 'react-hook-form';

export interface SystemVariableDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  focusFallback?: () => void;
}

const DEFAULT_INPUT: DefineVariableInput = {
  name: '',
  type: 'String',
};

export function SystemVariableDialog({ open, onOpenChange, focusFallback }: SystemVariableDialogProps) {
  const [defineVariable, { isLoading, error, reset: resetMutationState }] = useDefineVariableMutation();

  // Not a form field: the fab travels as a query parameter, and the schema mirrors the body.
  const fabChoice = useFabChoice(open, 'Choose which fab this variable belongs to.');

  const {
    register,
    handleSubmit,
    watch,
    unregister,
    formState: { errors },
    reset,
  } = useForm<DefineVariableInput>({
    resolver: zodResolver(defineVariableSchema),
    defaultValues: DEFAULT_INPUT,
  });

  // Runs on every close and once on mount while closed; why it watches `open` and not onOpenChange is in useClearOnClose.
  useClearOnClose(open, () => {
    resetMutationState();
    reset(DEFAULT_INPUT);
  });

  // As in RuleDialog: react-hook-form's watch() is opaque to React Compiler,
  // which reports "Compilation Skipped", not a defect. ADR-0079 chose it.
  // eslint-disable-next-line react-hooks/incompatible-library -- see above
  const selectedType = watch('type');

  // Must run after the render that unmounts the Boolean fields, not in the
  // <select>'s onChange, which fires before that render and cannot reach
  // fields RHF hasn't yet marked gone.
  useEffect(() => {
    if (selectedType !== 'Boolean') unregister(['truthyLabel', 'falsyLabel']);
  }, [selectedType, unregister]);

  const opening = useOpening(open);
  const onSubmit = handleSubmit(async (input) => {
    if (!fabChoice.confirm()) return;

    const isCurrent = opening();
    const result = await defineVariable({ ...input, ...fabChoice.fabArgument() });
    if (!('error' in result) && isCurrent()) {
      reset(DEFAULT_INPUT);
      fabChoice.clear();
      onOpenChange(false);
    }
  });

  // ADR-0151, see useSubmitGuard.
  const handleFormSubmit = useSubmitGuard(isLoading, onSubmit);

  const backendError = problemDetail(error, 'Could not save the variable. Try again.');

  // One boolean, read by both the visibility branch below and
  // renderedFields — a second textual copy of `selectedType === 'Boolean'`
  // could drift out of step with the branch it's meant to describe, and
  // FormErrorSummary would then filter out exactly the error it exists to
  // catch, silently.
  const isBoolean = selectedType === 'Boolean';
  const renderedFields: readonly (keyof DefineVariableInput)[] = isBoolean
    ? ['name', 'type', 'initialValue', 'truthyLabel', 'falsyLabel']
    : ['name', 'type', 'initialValue'];

  return (
    <Dialog
      open={open}
      onOpenChange={onOpenChange}
      focusFallback={focusFallback}
      title="New variable"
      description="Pick a name, type, and (optionally) an initial value."
    >
      <form onSubmit={handleFormSubmit} className="flex flex-col gap-4">
        <FormField label="Name" htmlFor="variable-name" error={errors.name?.message}>
          <Input id="variable-name" autoFocus {...register('name')} />
        </FormField>

        <FabChoiceField id="variable-fab-id" choice={fabChoice} />
        <FormField label="Type" htmlFor="variable-type" error={errors.type?.message}>
          <select
            id="variable-type"
            className="w-full rounded-md border border-fg-muted/40 bg-bg-base px-3 py-2 text-fg-primary"
            {...register('type')}
          >
            <option value="String">String</option>
            <option value="Number">Number</option>
            <option value="Boolean">Boolean</option>
          </select>
        </FormField>
        <FormField label="Initial value" htmlFor="variable-initial-value" error={errors.initialValue?.message}>
          <Input id="variable-initial-value" placeholder="(unset)" {...register('initialValue')} />
        </FormField>
        {isBoolean && (
          <>
            <FormField label="Truthy label" htmlFor="variable-truthy" error={errors.truthyLabel?.message}>
              <Input id="variable-truthy" defaultValue="Yes" {...register('truthyLabel')} />
            </FormField>
            <FormField label="Falsy label" htmlFor="variable-falsy" error={errors.falsyLabel?.message}>
              <Input id="variable-falsy" defaultValue="No" {...register('falsyLabel')} />
            </FormField>
          </>
        )}
        {backendError !== null && (
          <p role="alert" className="text-sm text-accent-fault">
            {backendError}
          </p>
        )}
        <FormErrorSummary errors={errors} renderedFields={renderedFields} />
        <div className="flex justify-end gap-2">
          <Button type="button" variant="secondary" onClick={() => onOpenChange(false)}>
            Cancel
          </Button>
          <Button type="submit" unavailable={isLoading} busy={isLoading}>
            {isLoading ? 'Saving…' : 'Define'}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}
