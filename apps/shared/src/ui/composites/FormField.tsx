import clsx from 'clsx';
import { cloneElement, isValidElement, type ReactElement, type ReactNode } from 'react';

export interface FormFieldProps {
  label: string;
  htmlFor: string;
  error?: string;
  children: ReactNode;
  className?: string;
}

interface ControlAriaProps {
  'aria-describedby'?: string;
  'aria-invalid'?: boolean;
}

// Only a single element can be wired; a fragment or a list of children is left as the caller wrote it.
// So is a control inside a react-hook-form <Controller> (its child is the Controller, not the control): there the
// caller sets aria-describedby on the control itself, using the `<htmlFor>-error` id.
function tieToError(control: ReactElement<ControlAriaProps>, errorId: string) {
  const described = control.props['aria-describedby'];
  return cloneElement(control, {
    'aria-invalid': true,
    'aria-describedby': described === undefined ? errorId : `${described} ${errorId}`,
  });
}

// Form-field composite per ADR-0079: pairs a Radix-friendly Label, the
// input slot (children), and an error message. React Hook Form drives
// validation; this component only renders the result.
export function FormField({ label, htmlFor, error, children, className }: FormFieldProps) {
  const errorId = `${htmlFor}-error`;
  return (
    <div className={clsx('flex flex-col gap-1', className)}>
      <label htmlFor={htmlFor} className="text-sm font-medium text-fg-primary">
        {label}
      </label>
      {error !== undefined && isValidElement<ControlAriaProps>(children) ? tieToError(children, errorId) : children}
      {error !== undefined && (
        <span id={errorId} role="alert" className="text-sm text-accent-fault">
          {error}
        </span>
      )}
    </div>
  );
}
