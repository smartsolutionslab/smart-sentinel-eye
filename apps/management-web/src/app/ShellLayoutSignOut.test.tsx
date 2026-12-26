import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { ShellLayout } from './ShellLayout';

const signoutRedirect = vi.hoisted(() => vi.fn(() => Promise.resolve()));

vi.mock('react-oidc-context', () => ({ useAuth: () => ({ signoutRedirect }) }));
vi.mock('./navigation/useVisibleEntries', () => ({ useVisibleEntries: () => [] }));

afterEach(cleanup);

it('Signs the operator out at the identity provider, not only in this tab', async () => {
  render(<RouterProvider router={createMemoryRouter([{ path: '/', element: <ShellLayout /> }])} />);

  await userEvent.setup().click(screen.getByRole('button', { name: 'Sign out' }));

  expect(signoutRedirect).toHaveBeenCalledOnce();
});
