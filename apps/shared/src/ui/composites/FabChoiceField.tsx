import type { FabChoice } from '../../hooks/useFabChoice';
import { FormField } from './FormField';

export interface FabChoiceFieldProps {
  id: string;
  choice: FabChoice;
  /** Told after a new choice, for fields that depend on the fab. */
  onChosen?: (fab: string) => void;
}

/** Renders nothing for an operator who has no choice to make. */
export function FabChoiceField({ id, choice, onChosen }: FabChoiceFieldProps) {
  const { fabs, mustChoose, fabId, fabError, fabSelectRef, choose } = choice;
  if (!mustChoose) return null;
  return (
    <FormField label="Fab" htmlFor={id} error={fabError ?? undefined}>
      <select
        id={id}
        ref={fabSelectRef}
        className="w-full rounded-md border border-border-strong bg-transparent p-2 text-sm"
        value={fabId}
        onChange={(event) => {
          choose(event.target.value);
          onChosen?.(event.target.value);
        }}
      >
        <option value="">Choose a fab…</option>
        {fabs.map((fab) => (
          <option key={fab} value={fab}>
            {fab}
          </option>
        ))}
      </select>
    </FormField>
  );
}
