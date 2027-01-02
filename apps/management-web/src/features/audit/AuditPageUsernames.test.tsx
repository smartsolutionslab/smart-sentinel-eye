import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse, problemResponse } from '@smart-sentinel-eye/shared/test/responses';

// gateway.ts resolves the API origin at module load.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const { store, resetApiCaches } = await import('../../app/store');
const { AuditPage } = await import('./AuditPage');

const ANNA = '22222222-2222-2222-2222-222222222222';
const BEN = '55555555-5555-5555-5555-555555555555';
const SYSTEM = '00000000-0000-0000-0000-000000000000';

function row(eventKind: string, actorIdentifier: string) {
  return {
    auditIdentifier: `id-${eventKind}`,
    occurredAt: '2026-05-30T10:00:00Z',
    receivedAt: '2026-05-30T10:00:00Z',
    fab: 'munich',
    eventKind,
    resourceKind: 'rule',
    resourceIdentifier: '33333333-3333-3333-3333-333333333333',
    actorIdentifier,
    actorIsSystem: actorIdentifier === SYSTEM,
    actorUsername: null,
    eventIdentifier: '44444444-4444-4444-4444-444444444444',
    payload: '{}',
    payloadSizeBytes: 2,
    schemaVersion: 1,
  };
}

const TRAIL = [row('RuleCreatedV1', ANNA), row('RulePublishedV1', BEN), row('RuleArchivedV1', SYSTEM)];
const PEOPLE = [{ identifier: ANNA, username: 'anna@munich.test' }];

let requests: URL[] = [];
let answerNames: () => Promise<Response> | Response;
let answerFind: (username: string) => Promise<Response> | Response;

const audits = () => requests.filter((url) => url.pathname.endsWith('/audit-observability/audit'));
const nameLookups = () => requests.filter((url) => url.pathname.endsWith('/identity/users/names'));

async function searchFor(user: ReturnType<typeof userEvent.setup>, actor: string) {
  await user.clear(screen.getByLabelText('Actor'));
  await user.type(screen.getByLabelText('Actor'), actor);
  await user.click(screen.getByRole('button', { name: 'Search' }));
}

describe('AuditPage - usernames', () => {
  beforeEach(() => {
    requests = [];
    answerNames = () => jsonResponse(PEOPLE);
    answerFind = (username) => jsonResponse(PEOPLE.filter((person) => person.username === username));
    vi.stubGlobal(
      'fetch',
      vi.fn((request: Request) => {
        const url = new URL(request.url);
        requests.push(url);
        if (url.pathname.endsWith('/identity/users/names')) return Promise.resolve(answerNames());
        if (url.pathname.endsWith('/identity/users')) {
          return Promise.resolve(answerFind(url.searchParams.get('username') ?? ''));
        }
        const actor = url.searchParams.get('actor');
        const rows = TRAIL.filter((entry) => actor === null || entry.actorIdentifier === actor);
        return Promise.resolve(jsonResponse({ rows, nextCursor: null }));
      }),
    );
    render(
      <Provider store={store}>
        <AuditPage />
      </Provider>,
    );
  });

  afterEach(() => {
    cleanup();
    resetApiCaches(store.dispatch);
    vi.unstubAllGlobals();
  });

  it('Names the actor, and shows the identifier where nobody has that name any more', async () => {
    expect(await screen.findByText('anna@munich.test')).toBeInTheDocument();
    expect(screen.getByText(BEN)).toBeInTheDocument();
    expect(screen.getByText('system')).toBeInTheDocument();
    expect(nameLookups().map((url) => url.searchParams.getAll('identifier'))).toEqual([[ANNA, BEN]]);
  });

  it('Keeps the trail readable by identifier when the names cannot be loaded', async () => {
    cleanup();
    resetApiCaches(store.dispatch);
    answerNames = () => problemResponse(502);
    render(
      <Provider store={store}>
        <AuditPage />
      </Provider>,
    );

    expect(await screen.findByText(ANNA)).toBeInTheDocument();
    expect(screen.queryByText(/could not/i)).not.toBeInTheDocument();
  });

  it('Asks for the names again with the next search after they could not be loaded', async () => {
    const user = userEvent.setup();
    cleanup();
    resetApiCaches(store.dispatch);
    answerNames = () => problemResponse(502);
    render(
      <Provider store={store}>
        <AuditPage />
      </Provider>,
    );
    await screen.findByText(ANNA);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Search' })).toBeEnabled());
    answerNames = () => jsonResponse(PEOPLE);

    await user.click(screen.getByRole('button', { name: 'Search' }));

    expect(await screen.findByText('anna@munich.test')).toBeInTheDocument();
  });

  it('Finds what somebody did by their username', async () => {
    const user = userEvent.setup();
    await screen.findByText('RulePublishedV1');

    await searchFor(user, ' anna@munich.test ');

    await waitFor(() => expect(screen.queryByText('RulePublishedV1')).not.toBeInTheDocument());
    expect(await screen.findByText('RuleCreatedV1')).toBeInTheDocument();
    expect(audits().at(-1)?.searchParams.get('actor')).toBe(ANNA);
  });

  it.each(['system', ' System '])('Finds what the system did under the name its rows show, as %j', async (typed) => {
    const user = userEvent.setup();
    await screen.findByText('RulePublishedV1');

    await searchFor(user, typed);

    await waitFor(() => expect(screen.queryByText('RulePublishedV1')).not.toBeInTheDocument());
    expect(await screen.findByText('RuleArchivedV1')).toBeInTheDocument();
    expect(audits().at(-1)?.searchParams.get('actor')).toBe(SYSTEM);
  });

  it('Says that nobody has the username instead of showing an empty or an older trail', async () => {
    const user = userEvent.setup();
    await screen.findByText('RulePublishedV1');

    await searchFor(user, 'anan@munich.test');

    expect(await screen.findByText('Nobody has the username “anan@munich.test”.')).toBeInTheDocument();
    expect(screen.queryByText('RulePublishedV1')).not.toBeInTheDocument();
    expect(audits()).toHaveLength(1);
  });

  it('Offers to try again when the username could not be looked up', async () => {
    const user = userEvent.setup();
    await screen.findByText('RulePublishedV1');
    answerFind = () => problemResponse(502);

    await searchFor(user, 'anna@munich.test');
    expect(await screen.findByText(/could not look up the username/i)).toBeInTheDocument();
    expect(screen.queryByText('RulePublishedV1')).not.toBeInTheDocument();

    answerFind = () => jsonResponse(PEOPLE);
    await user.click(screen.getByRole('button', { name: 'Retry' }));

    expect(await screen.findByText('RuleCreatedV1')).toBeInTheDocument();
    expect(screen.queryByText(/could not look up the username/i)).not.toBeInTheDocument();
  });

  it('A slow username lookup does not overwrite the search that followed it', async () => {
    const user = userEvent.setup();
    await screen.findByText('RulePublishedV1');
    let release: (response: Response) => void = () => undefined;
    answerFind = () => new Promise<Response>((resolve) => (release = resolve));

    await searchFor(user, 'anna@munich.test');
    await searchFor(user, BEN);
    expect(await screen.findByText('RulePublishedV1')).toBeInTheDocument();
    release(jsonResponse(PEOPLE));
    await new Promise((resolve) => setTimeout(resolve, 50));

    expect(screen.getByText('RulePublishedV1')).toBeInTheDocument();
    expect(audits().at(-1)?.searchParams.get('actor')).toBe(BEN);
  });
});
