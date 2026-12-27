import {
  withRefused,
  type RefusedDrafts,
  type RefusedField,
} from '@smart-sentinel-eye/shared/ui/composites/useRefusedDrafts';
import { useState, type ComponentRef } from 'react';
import { flushSync } from 'react-dom';

/**
 * The refused field texts of every element, held outside the editor: it is remounted per element, and a save
 * must not go out with the old value of a field that still shows a refused one.
 */
export function useRefusedElements(
  fields: readonly { id: string }[],
  selectedId: string,
  select: (id: string) => void,
) {
  const [byElement, setByElement] = useState<Record<string, RefusedDrafts>>({});

  // Entries of removed or reloaded elements match no row and so block nothing.
  const holds = (id: string) => Object.keys(byElement[id] ?? {}).length > 0;
  const target = holds(selectedId) ? selectedId : fields.find((field) => holds(field.id))?.id;

  function onRefusedChange(field: RefusedField, text: string | null) {
    setByElement((previous) => ({
      ...previous,
      [selectedId]: withRefused(previous[selectedId] ?? {}, field, text),
    }));
  }

  function showRefusedField(form: ComponentRef<'form'>) {
    if (target === undefined) return;
    if (target !== selectedId) flushSync(() => select(target));
    form.querySelector<HTMLElement>('[data-refused]')?.focus();
  }

  return {
    refused: byElement[selectedId] ?? {},
    fieldRefused: target !== undefined,
    onRefusedChange,
    showRefusedField,
  };
}
