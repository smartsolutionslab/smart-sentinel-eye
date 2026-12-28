import { createApi } from '@reduxjs/toolkit/query/react';
import { fabParams } from './fabParams';
import { gatewayBaseQuery, ifMatch } from './gateway';
import type { CreateLayoutDraftInput, EditDraftRevisionInput } from './layouts.schema';

export type { CreateLayoutDraftInput, EditDraftRevisionInput };

export type LayoutRevisionState = 'Draft' | 'Published' | 'Archived';

/**
 * One tile of a layout grid (spec 010). Mirrors the backend `TileDto`
 * shape exactly: a required camera, an optional overlay (`null` when
 * unbound), at zero-indexed `(row, col)`, claiming a `rowSpan × colSpan`
 * rectangle whose origin is that cell (spec 262, ADR-0156). Required, not
 * optional — the backend always sends both, defaulting to 1×1 when a caller
 * omits them. An overlay MAY be reused across tiles (ADR-0112 §2 —
 * highlight-all-matching).
 */
export interface LayoutTile {
  cameraIdentifier: string;
  overlayIdentifier: string | null;
  row: number;
  col: number;
  rowSpan: number;
  colSpan: number;
}

export interface LayoutRevision {
  revisionIdentifier: string;
  revisionNumber: number;
  state: LayoutRevisionState;
  gridRows: number;
  gridCols: number;
  tiles: LayoutTile[];
  createdAt: string;
  createdBy: string;
  publishedAt: string | null;
  archivedAt: string | null;
}

export interface Layout {
  layoutIdentifier: string;
  /** Optimistic-concurrency version; echo it back via If-Match to mutate (ADR-0113). */
  version: number;
  /**
   * The fab this layout belongs to (spec 017). `LayoutDto` has always sent it;
   * only this interface never declared it. The kiosk derives the displayed
   * wall's fab from here rather than choosing or inferring one (ADR-0145).
   */
  fab: string;
  name: string;
  createdAt: string;
  createdBy: string;
  revisions: LayoutRevision[];
}

/**
 * A revision as the list returns it. `tiles` is null when the list leaves them out: the revision
 * is Archived and not the newest of its chain. The single read carries them all.
 */
export type ListedLayoutRevision = Omit<LayoutRevision, 'tiles'> & { tiles: LayoutTile[] | null };

export type ListedLayout = Omit<Layout, 'revisions'> & { revisions: ListedLayoutRevision[] };

export interface PublishedLayout {
  layoutIdentifier: string;
  fab: string;
  name: string;
  revisionNumber: number;
  gridRows: number;
  gridCols: number;
  tiles: LayoutTile[];
  publishedAt: string;
}

export interface ListLayoutsResponse {
  chains: ListedLayout[];
  published: PublishedLayout[];
}

export interface RevisionRouteInput {
  layoutIdentifier: string;
  revisionNumber: number;
  /** The chain version this edit was built on (ADR-0113). */
  version: number;
}

export interface ChainRouteInput {
  layoutIdentifier: string;
  version: number;
}

/** `fabId` rides the query string; everything else is the body. */
export type CreateLayoutDraftArgs = CreateLayoutDraftInput & { fabId?: string };

export const layoutsApi = createApi({
  reducerPath: 'layoutsApi',
  baseQuery: gatewayBaseQuery('layout-composition/layouts'),
  tagTypes: ['Layout', 'LayoutList'],
  endpoints: (build) => ({
    createLayoutDraft: build.mutation<string, CreateLayoutDraftArgs>({
      query: ({ fabId, ...body }) => ({
        url: '',
        method: 'POST',
        ...fabParams(fabId),
        body: {
          name: body.name,
          grid: body.grid,
          tiles: body.tiles,
        },
      }),
      invalidatesTags: [{ type: 'LayoutList', id: 'ALL' }],
    }),
    getLayout: build.query<Layout, string>({
      query: (layoutIdentifier) => `/${layoutIdentifier}`,
      providesTags: (_result, _error, layoutIdentifier) => [{ type: 'Layout', id: layoutIdentifier }],
    }),
    listLayouts: build.query<ListLayoutsResponse, LayoutRevisionState | undefined>({
      query: (state) => ({
        url: '',
        method: 'GET',
        params: state === undefined ? undefined : { state },
      }),
      providesTags: () => [{ type: 'LayoutList', id: 'ALL' }],
    }),
    publishRevision: build.mutation<number, RevisionRouteInput>({
      query: ({ layoutIdentifier, revisionNumber, version }) => ({
        url: `/${layoutIdentifier}/revisions/${revisionNumber}/publish`,
        method: 'POST',
        headers: ifMatch(version),
      }),
      invalidatesTags: (_r, _e, { layoutIdentifier }) => [
        { type: 'Layout', id: layoutIdentifier },
        { type: 'LayoutList', id: 'ALL' },
      ],
    }),
    archiveRevision: build.mutation<number, RevisionRouteInput>({
      query: ({ layoutIdentifier, revisionNumber, version }) => ({
        url: `/${layoutIdentifier}/revisions/${revisionNumber}/archive`,
        method: 'POST',
        headers: ifMatch(version),
      }),
      invalidatesTags: (_r, _e, { layoutIdentifier }) => [
        { type: 'Layout', id: layoutIdentifier },
        { type: 'LayoutList', id: 'ALL' },
      ],
    }),
    branchDraftRevision: build.mutation<number, ChainRouteInput>({
      query: ({ layoutIdentifier, version }) => ({
        url: `/${layoutIdentifier}/draft`,
        method: 'POST',
        headers: ifMatch(version),
      }),
      invalidatesTags: (_r, _e, { layoutIdentifier }) => [
        { type: 'Layout', id: layoutIdentifier },
        { type: 'LayoutList', id: 'ALL' },
      ],
    }),
    editDraftRevision: build.mutation<number, RevisionRouteInput & EditDraftRevisionInput>({
      query: ({ layoutIdentifier, revisionNumber, version, grid, tiles }) => ({
        url: `/${layoutIdentifier}/revisions/${revisionNumber}`,
        method: 'PATCH',
        headers: ifMatch(version),
        body: { grid, tiles },
      }),
      invalidatesTags: (_r, _e, { layoutIdentifier }) => [
        { type: 'Layout', id: layoutIdentifier },
        { type: 'LayoutList', id: 'ALL' },
      ],
    }),
    revertRevision: build.mutation<number, RevisionRouteInput>({
      query: ({ layoutIdentifier, revisionNumber, version }) => ({
        url: `/${layoutIdentifier}/revisions/${revisionNumber}/revert`,
        method: 'POST',
        headers: ifMatch(version),
      }),
      invalidatesTags: (_r, _e, { layoutIdentifier }) => [
        { type: 'Layout', id: layoutIdentifier },
        { type: 'LayoutList', id: 'ALL' },
      ],
    }),
  }),
});

export const {
  useCreateLayoutDraftMutation,
  useGetLayoutQuery,
  useListLayoutsQuery,
  usePublishRevisionMutation,
  useArchiveRevisionMutation,
  useBranchDraftRevisionMutation,
  useEditDraftRevisionMutation,
  useRevertRevisionMutation,
} = layoutsApi;
