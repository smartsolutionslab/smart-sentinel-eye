import { createApi } from '@reduxjs/toolkit/query/react';
import { gatewayBaseQuery } from './gateway';

export interface UserName {
  identifier: string;
  username: string;
}

export const usersApi = createApi({
  reducerPath: 'usersApi',
  baseQuery: gatewayBaseQuery('identity/users'),
  endpoints: (build) => ({
    /** The names behind the identifiers, by identifier; one nobody holds any more is missing. */
    getUsernames: build.query<Record<string, string>, string[]>({
      // Repeated by hand: `params` would join an array into one comma-separated value.
      query: (identifiers) =>
        `/names?${identifiers.map((identifier) => `identifier=${encodeURIComponent(identifier)}`).join('&')}`,
      transformResponse: (users: UserName[]) =>
        Object.fromEntries(users.map(({ identifier, username }) => [identifier, username])),
    }),
    /** Nobody, or the one user with exactly this username. */
    findUser: build.query<UserName[], string>({
      query: (username) => ({ url: '', method: 'GET', params: { username } }),
    }),
  }),
});

export const { useGetUsernamesQuery, useLazyFindUserQuery } = usersApi;
