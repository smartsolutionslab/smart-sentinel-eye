import { useListLayoutsQuery } from '@smart-sentinel-eye/shared/api/layouts.api';
import { ambiguousNamesOf, fabLabel } from '@smart-sentinel-eye/shared/format/fabLabel';

/** Names a layout in any state, or gives back the identifier for one the list does not hold. */
export function useLayoutName(): (layoutIdentifier: string) => string {
  // Unfiltered: walls and rules keep naming a layout that has since been reverted or archived.
  // Read again on every mount: the page behind a dialog keeps a list that lacks what was published since.
  const { data } = useListLayoutsQuery(undefined, { refetchOnMountOrArgChange: true });
  const layouts = [...(data?.chains ?? []), ...(data?.published ?? [])];

  const ambiguousNames = ambiguousNamesOf(layouts);

  return (layoutIdentifier) => {
    const layout = layouts.find((candidate) => candidate.layoutIdentifier === layoutIdentifier);
    return layout === undefined ? layoutIdentifier : fabLabel(layout, ambiguousNames);
  };
}

/** Tells a layout the list holds without a published revision. One the list does not hold counts as published. */
export function useIsUnpublished(): (layoutIdentifier: string) => boolean {
  const { data } = useListLayoutsQuery(undefined, { refetchOnMountOrArgChange: true });

  return (layoutIdentifier) => {
    const layout = data?.chains.find((candidate) => candidate.layoutIdentifier === layoutIdentifier);
    return layout !== undefined && !layout.revisions.some((revision) => revision.state === 'Published');
  };
}
