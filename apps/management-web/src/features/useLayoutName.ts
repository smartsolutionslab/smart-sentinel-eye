import { useListLayoutsQuery } from '@smart-sentinel-eye/shared/api/layouts.api';

/** Names a published layout, or gives back the identifier for one that no longer resolves. */
export function useLayoutName(): (layoutIdentifier: string) => string {
  const { data } = useListLayoutsQuery('Published');

  return (layoutIdentifier) =>
    data?.published.find((layout) => layout.layoutIdentifier === layoutIdentifier)?.name ?? layoutIdentifier;
}
