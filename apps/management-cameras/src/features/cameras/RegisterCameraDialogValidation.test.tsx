import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { Provider } from 'react-redux';
import { createApiStore } from '@smart-sentinel-eye/shared/store';
import { camerasApi } from '@smart-sentinel-eye/shared/api/cameras.api';
import { streamsApi } from '@smart-sentinel-eye/shared/api/streams.api';

const store = createApiStore([camerasApi, streamsApi]);

const registerMock = vi.fn(async (_input: Record<string, unknown>) => ({ data: 'ok' }));

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { profile: { groups: ['/fabs/munich'] } } }),
}));

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  return {
    ...actual,
    useRegisterCameraMutation: () => [registerMock, { isLoading: false, error: undefined, reset: vi.fn() }],
  };
});

const { RegisterCameraDialog } = await import('./RegisterCameraDialog');

const VALID_NAME = 'Line-1-North';
const VALID_URL = 'rtsp://10.0.5.12/h264';

function submit(name: string, rtspUrl: string) {
  render(
    <Provider store={store}>
      <RegisterCameraDialog open={true} onOpenChange={() => {}} />
    </Provider>,
  );
  fireEvent.change(screen.getByLabelText(/name/i), { target: { value: name } });
  fireEvent.change(screen.getByLabelText(/rtsp/i), { target: { value: rtspUrl } });
  fireEvent.click(screen.getByRole('button', { name: /register/i }));
}

describe('RegisterCameraDialog validation', () => {
  beforeEach(() => {
    registerMock.mockClear();
  });

  it.each([
    { rule: 'a name is required', name: '', url: VALID_URL, message: 'Name is required' },
    { rule: 'a name of only spaces counts as empty', name: '   ', url: VALID_URL, message: 'Name is required' },
    {
      rule: 'a name is at most 200 characters',
      name: 'n'.repeat(201),
      url: VALID_URL,
      message: 'Name must be 200 characters or fewer',
    },
    { rule: 'an RTSP URL is required', name: VALID_NAME, url: '', message: 'RTSP URL is required' },
    {
      rule: 'an RTSP URL is at most 2048 characters',
      name: VALID_NAME,
      url: `rtsp://${'a'.repeat(2042)}`,
      message: 'RTSP URL must be 2048 characters or fewer',
    },
    {
      rule: 'an RTSP URL starts with rtsp://',
      name: VALID_NAME,
      url: 'http://10.0.5.12/h264',
      message: 'Must start with rtsp://',
    },
    {
      rule: 'an RTSP URL carries no credentials',
      name: VALID_NAME,
      url: 'rtsp://user:pass@10.0.5.12/h264',
      message: 'Credentials in URL are not allowed; use a separate secret reference',
    },
  ])('Refuses to register when $rule', async ({ name, url, message }) => {
    submit(name, url);

    expect(await screen.findByText(message)).toBeInTheDocument();
    expect(registerMock).not.toHaveBeenCalled();
  });

  it('Sends the name without its surrounding spaces', async () => {
    submit(`  ${VALID_NAME}  `, VALID_URL);

    await vi.waitFor(() => expect(registerMock).toHaveBeenCalled());
    expect(registerMock.mock.calls[0]?.[0]).toMatchObject({ name: VALID_NAME });
  });

  it('Sends a pasted address without its surrounding spaces', async () => {
    submit(VALID_NAME, `  ${VALID_URL}  `);

    await vi.waitFor(() => expect(registerMock).toHaveBeenCalled());
    expect(registerMock.mock.calls[0]?.[0]).toMatchObject({ rtspUrl: VALID_URL });
  });
});
