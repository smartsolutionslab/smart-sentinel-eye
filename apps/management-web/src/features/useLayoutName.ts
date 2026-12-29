import { useListLayoutsQuery } from '@smart-sentinel-eye/shared/api/layouts.api';

/** Names a layout in any state, or gives back the identifier for one the list does not hold. */
export function useLayoutName(): (layoutIdentifier: string) => string {
  // Unfiltered: walls and rules keep naming a layout that has since been reverted or archived.
  const { data } = useListLayoutsQuery(undefined);
  const layouts = [...(data?.chains ?? []), ...(data?.published ?? [])];

  return (layoutIdentifier) =>
    layouts.find((layout) => layout.layoutIdentifier === layoutIdentifier)?.name ?? layoutIdentifier;
}
