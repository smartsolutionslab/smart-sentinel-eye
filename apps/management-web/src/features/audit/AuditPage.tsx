import { skipToken } from '@reduxjs/toolkit/query';
import { type ComponentRef, useMemo, useState, type FormEvent, useRef, useEffect } from 'react';
import {
  auditApi,
  useSearchAuditQuery,
  type AuditRow,
  type SearchAuditInput,
} from '@smart-sentinel-eye/shared/api/audit.api';
import { useGetUsernamesQuery, useLazyFindUserQuery } from '@smart-sentinel-eye/shared/api/users.api';
import { DataTable, type DataTableColumn } from '@smart-sentinel-eye/shared/ui/composites/DataTable';
import { FormField } from '@smart-sentinel-eye/shared/ui/composites/FormField';
import { RetryBanner } from '@smart-sentinel-eye/shared/ui/composites/RetryBanner';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { Input } from '@smart-sentinel-eye/shared/ui/primitives/Input';
import { problemDetail } from '@smart-sentinel-eye/shared/api/problemDetail';
import { useRevocationFallback } from '@smart-sentinel-eye/shared/hooks';

const PAGE_SIZE = 50;
const LOAD_FAILED = 'Could not load the audit trail.';
const LOOKUP_FAILED = 'Could not look up the username.';

interface FilterDraft {
  fabId: string;
  eventKind: string;
  resourceKind: string;
  actor: string;
  since: string;
  until: string;
}

const NO_USERNAMES: Record<string, string> = {};

const EMPTY_DRAFT: FilterDraft = {
  fabId: '',
  eventKind: '',
  resourceKind: '',
  actor: '',
  since: '',
  until: '',
};

const TEXT_FIELDS = ['fabId', 'eventKind', 'resourceKind'] as const;

/**
 * A `datetime-local` input reports a bare wall clock (`2026-09-17T08:00`) with
 * no UTC offset. Sent verbatim it is resolved in the *server's* zone — UTC in a
 * container — while the When column renders `occurredAt` in the *browser's*,
 * so the filter and the table disagreed by the operator's offset (#2431).
 * `new Date(...)` reads the bare form as local time (ECMA-262 §21.4.3.2), so
 * `toISOString()` is the instant the operator meant. An unparseable value
 * drops the filter instead of throwing `RangeError` out of the submit
 * handler; the DOM cannot produce one today, but `toQuery` is a pure
 * function over `FilterDraft`, and any future writer of it could.
 */
function toInstant(wallClock: string): string | undefined {
  const parsed = new Date(wallClock);
  return Number.isNaN(parsed.getTime()) ? undefined : parsed.toISOString();
}

const SYSTEM_NAME = 'system';
const SYSTEM_IDENTIFIER = '00000000-0000-0000-0000-000000000000';
const IDENTIFIER = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

/** A search by username that has no identifier to search the trail with, yet or at all. */
interface UsernameSearch {
  filters: FilterDraft;
  username: string;
  state: 'looking' | 'unknown' | 'failed';
}

/** The trail knows an actor by identifier only, so `draft.actor` must be one by now. */
function toQuery(draft: FilterDraft): SearchAuditInput {
  const query: SearchAuditInput = { pageSize: PAGE_SIZE };
  const actor = draft.actor.trim();
  if (actor !== '') query.actor = actor;
  for (const field of TEXT_FIELDS) {
    const text = draft[field].trim();
    if (text !== '') query[field] = text;
  }
  if (draft.since !== '') query.since = toInstant(draft.since);
  if (draft.until !== '') query.until = toInstant(draft.until);
  return query;
}

function formatPayload(payload: string): string {
  try {
    return JSON.stringify(JSON.parse(payload) as unknown, null, 2);
  } catch {
    return payload;
  }
}

function isUnnamed(row: AuditRow): boolean {
  return !row.actorIsSystem && row.actorUsername === null;
}

function actorLabel(row: AuditRow, usernames: Record<string, string>): string {
  if (row.actorIsSystem) return SYSTEM_NAME;
  return row.actorUsername ?? usernames[row.actorIdentifier] ?? row.actorIdentifier;
}

function emptyMessage(usernameSearch: UsernameSearch | null, loaded: boolean): string {
  if (usernameSearch?.state === 'unknown') return `Nobody has the username “${usernameSearch.username}”.`;
  return loaded ? 'No audit events match these filters.' : 'Not loaded.';
}

// Audit page (spec 009 US2 / FR-008). Cross-cutting search over the audit
// trail with a filter bar, a results table, and a read-only payload panel.
export function AuditPage() {
  const headingRef = useRef<ComponentRef<'h1'>>(null);
  const [draft, setDraft] = useState<FilterDraft>(EMPTY_DRAFT);
  const [applied, setApplied] = useState<SearchAuditInput>({ pageSize: PAGE_SIZE });
  const [usernameSearch, setUsernameSearch] = useState<UsernameSearch | null>(null);
  const [findUser] = useLazyFindUserQuery();
  const latestSearchRef = useRef(0);
  const [selected, setSelected] = useState<AuditRow | null>(null);
  const detailsRef = useRef<ComponentRef<'h2'>>(null);
  const openerRef = useRef<HTMLElement>(null);

  // The details open below the whole table, which can be out of sight of the button that opened them.
  useEffect(() => detailsRef.current?.focus(), [selected]);

  const closeDetails = () => {
    setSelected(null);
    (openerRef.current?.isConnected === true ? openerRef : headingRef).current?.focus();
  };

  // Spec 317 (#2751): strikes need a refresh, and a passive tab otherwise
  // never refetches on its own.
  const {
    data: fetched,
    currentData,
    isFetching,
    error,
    refetch,
    requestId,
  } = useSearchAuditQuery(applied, { refetchOnFocus: true, refetchOnMountOrArgChange: true });

  // Spec 310 (#2725). Three consecutive 403 refreshes of this applied query
  // take the stale rows off screen, leaving only the existing failure banner.
  const refused = useRevocationFallback(
    JSON.stringify(applied),
    { error, isFetching, requestId },
    {
      endpoint: auditApi.endpoints.searchAudit,
      args: applied,
    },
  );

  // `fetched` (`data`) can still hold a *previous* applied query's rows for a
  // moment after the filter changes — RTK Query's `lastResult` fallback
  // carries them forward with no refetch in between — while `currentData` is
  // only ever the cache entry for the query being requested right now.
  // Mirrors `CameraDetailPage`'s `record` (spec 211): below the threshold, a
  // failed refresh of THIS query still shows its own stale rows
  // (`currentData`); it must not show a DIFFERENT query's rows carried over
  // by `fetched` alone.
  const data = refused || usernameSearch !== null ? undefined : error !== undefined ? currentData : fetched;

  const rows = useMemo(() => data?.rows ?? [], [data?.rows]);
  // Sorted, so the same people are the same cache entry whatever order their rows come in.
  const unnamed = useMemo(() => [...new Set(rows.filter(isUnnamed).map((row) => row.actorIdentifier))].sort(), [rows]);
  const {
    data: usernames = NO_USERNAMES,
    isError: namesFailed,
    refetch: refetchNames,
  } = useGetUsernamesQuery(unnamed.length === 0 ? skipToken : unnamed, { refetchOnFocus: true });
  // ADR-0151: hoisted once so the click guard reads the same value — activating
  // Next on the terminal page would otherwise set cursor: undefined, the FIRST
  // page, not a no-op.
  const onTerminalPage = data?.nextCursor === null || data?.nextCursor === undefined;
  // Also unavailable mid-fetch, matching CamerasPage's Previous/Next — otherwise
  // a page transition never marks Next unavailable until its own response lands.
  const nextUnavailable = onTerminalPage || isFetching;

  // The same query again is the same cache entry, which on its own would send nothing.
  const search = (query: SearchAuditInput) => {
    if (namesFailed) void refetchNames();
    if (JSON.stringify(query) === JSON.stringify(applied)) void refetch();
    else setApplied(query);
  };

  const searchFor = async (filters: FilterDraft) => {
    const turn = ++latestSearchRef.current;
    const typed = filters.actor.trim();
    // The name its rows show, which no account lookup knows.
    const actor = typed.toLowerCase() === SYSTEM_NAME ? SYSTEM_IDENTIFIER : typed;
    if (actor === '' || IDENTIFIER.test(actor)) {
      setUsernameSearch(null);
      search(toQuery({ ...filters, actor }));
      return;
    }

    setUsernameSearch({ filters, username: actor, state: 'looking' });
    const found = await findUser(actor);
    if (turn !== latestSearchRef.current) return;

    const user = found.data?.[0];
    if (found.isError || user === undefined) {
      setUsernameSearch({ filters, username: actor, state: found.isError ? 'failed' : 'unknown' });
      return;
    }
    setUsernameSearch(null);
    search(toQuery({ ...filters, actor: user.identifier }));
  };

  const onSubmit = (event: FormEvent) => {
    event.preventDefault();
    void searchFor(draft);
    setSelected(null);
  };

  const onClear = () => {
    setDraft(EMPTY_DRAFT);
    void searchFor(EMPTY_DRAFT);
    setSelected(null);
  };

  const setField = (field: keyof FilterDraft) => (event: { target: { value: string } }) =>
    setDraft((current) => ({ ...current, [field]: event.target.value }));

  const columns = useMemo<DataTableColumn<AuditRow>[]>(
    () => [
      { id: 'occurredAt', header: 'When', cell: (row) => new Date(row.occurredAt).toLocaleString() },
      { id: 'eventKind', header: 'Event', cell: (row) => row.eventKind },
      {
        id: 'resource',
        header: 'Resource',
        cell: (row) => (row.resourceKind === null ? '—' : `${row.resourceKind} / ${row.resourceIdentifier ?? ''}`),
      },
      { id: 'actor', header: 'Actor', cell: (row) => actorLabel(row, usernames) },
      { id: 'fab', header: 'Fab', cell: (row) => row.fab ?? '—' },
      {
        id: 'details',
        header: '',
        cell: (row) => (
          <Button
            variant="ghost"
            onClick={(event) => {
              openerRef.current = event.currentTarget;
              setSelected(row);
              // For the row that is already shown, nothing changes that the effect could follow.
              detailsRef.current?.focus();
            }}
          >
            View
          </Button>
        ),
      },
    ],
    [usernames],
  );

  return (
    <section className="p-6">
      <header className="mb-6 flex items-center justify-between">
        <h1 ref={headingRef} tabIndex={-1} className="text-2xl font-semibold focus:outline-none">
          Audit
        </h1>
      </header>

      <form onSubmit={onSubmit} className="mb-4 grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3">
        <FormField label="Fab" htmlFor="audit-fab">
          <Input id="audit-fab" placeholder="e.g. munich" value={draft.fabId} onChange={setField('fabId')} />
        </FormField>
        <FormField label="Event kind" htmlFor="audit-kind">
          <Input
            id="audit-kind"
            placeholder="e.g. CameraRegisteredV1"
            value={draft.eventKind}
            onChange={setField('eventKind')}
          />
        </FormField>
        <FormField label="Resource kind" htmlFor="audit-resource">
          <Input
            id="audit-resource"
            placeholder="e.g. camera"
            value={draft.resourceKind}
            onChange={setField('resourceKind')}
          />
        </FormField>
        <FormField label="Actor" htmlFor="audit-actor">
          <Input id="audit-actor" placeholder="user id or username" value={draft.actor} onChange={setField('actor')} />
        </FormField>
        <FormField label="Since (your local time)" htmlFor="audit-since">
          <Input id="audit-since" type="datetime-local" value={draft.since} onChange={setField('since')} />
        </FormField>
        <FormField label="Until (your local time)" htmlFor="audit-until">
          <Input id="audit-until" type="datetime-local" value={draft.until} onChange={setField('until')} />
        </FormField>
        <div className="flex items-end gap-2">
          <Button type="submit">Search</Button>
          <Button type="button" variant="secondary" onClick={onClear}>
            Clear
          </Button>
        </div>
      </form>

      <RetryBanner
        failed={usernameSearch === null ? error !== undefined : usernameSearch.state === 'failed'}
        retrying={usernameSearch === null ? isFetching : usernameSearch.state === 'looking'}
        onRecovered={() => headingRef.current?.focus()}
        message={usernameSearch === null ? (problemDetail(error, LOAD_FAILED) ?? LOAD_FAILED) : LOOKUP_FAILED}
        onRetry={() => (usernameSearch === null ? refetch() : searchFor(usernameSearch.filters))}
      />

      <DataTable
        columns={columns}
        rows={rows}
        getRowKey={(row) => row.auditIdentifier}
        isLoading={
          usernameSearch === null
            ? isFetching && (refused || currentData === undefined)
            : usernameSearch.state === 'looking'
        }
        emptyMessage={emptyMessage(usernameSearch, data !== undefined)}
        caption="Audit trail"
      />

      <footer className="mt-3 flex items-center justify-end gap-2 text-sm text-fg-muted">
        {applied.cursor !== undefined && usernameSearch === null && (
          <Button
            variant="secondary"
            onClick={() => {
              setApplied((current: SearchAuditInput) => ({ ...current, cursor: undefined }));
              setSelected(null);
            }}
          >
            First page
          </Button>
        )}
        <Button
          variant="secondary"
          unavailable={nextUnavailable}
          onClick={() => {
            // ADR-0151: without this, activating Next on the terminal page
            // sets cursor: undefined — the FIRST page, not a no-op.
            // While a search is loading, `data` still holds the previous search's cursor.
            if (nextUnavailable) return;
            setApplied((current: SearchAuditInput) => ({ ...current, cursor: data?.nextCursor ?? undefined }));
            setSelected(null);
          }}
        >
          Next
        </Button>
      </footer>

      {selected !== null && (
        <aside className="mt-4 rounded-md border border-fg-muted/30 bg-bg-elevated p-4">
          <div className="mb-2 flex items-center justify-between">
            <h2 ref={detailsRef} tabIndex={-1} className="text-sm font-medium focus:outline-none">
              {selected.eventKind} — {new Date(selected.occurredAt).toLocaleString()}
            </h2>
            <Button variant="ghost" onClick={closeDetails}>
              Close
            </Button>
          </div>
          <pre className="overflow-x-auto text-xs text-fg-muted">
            <code>{formatPayload(selected.payload)}</code>
          </pre>
        </aside>
      )}
    </section>
  );
}
