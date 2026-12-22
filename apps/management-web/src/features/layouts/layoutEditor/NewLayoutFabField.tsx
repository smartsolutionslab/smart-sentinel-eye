import { FormField } from '@smart-sentinel-eye/shared/ui/composites/FormField';
import type { NewLayoutFab } from './useNewLayoutFab';

export function NewLayoutFabField({ fabs, mustChoose, fabId, fabError, fabSelectRef, choose }: NewLayoutFab) {
  if (!mustChoose) return null;
  return (
    <FormField label="Fab" htmlFor="layout-fab-id" error={fabError ?? undefined}>
      <select
        id="layout-fab-id"
        ref={fabSelectRef}
        className="w-full rounded-md border border-fg-muted/30 bg-transparent p-2 text-sm"
        value={fabId}
        onChange={(event) => choose(event.target.value)}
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
