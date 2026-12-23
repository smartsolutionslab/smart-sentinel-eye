import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { Provider } from 'react-redux';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

const renameCamera = vi.hoisted(() => vi.fn());

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  return {
    ...actual,
    useRenameCameraMutation: () => [renameCamera, { isLoading: false, error: undefined, reset: vi.fn() }],
  };
});

const { RenameCameraDialog } = await import('./RenameCameraDialog');
const { camerasApi } = await import('@smart-sentinel-eye/shared/api/cameras.api');
const { streamsApi } = await import('@smart-sentinel-eye/shared/api/streams.api');
const store = createApiStore([camerasApi, streamsApi]);

function submit(name: string) {
  render(
    <Provider store={store}>
      <RenameCameraDialog
        open
        onOpenChange={vi.fn()}
        cameraIdentifier="11111111-1111-1111-1111-111111111111"
        version={7}
        currentName="Line-3-Inlet"
      />
    </Provider>,
  );
  fireEvent.change(screen.getByLabelText(/^name$/i), { target: { value: name } });
  fireEvent.click(screen.getByRole('button', { name: /^save$/i }));
}

describe('RenameCameraDialog validation', () => {
  beforeEach(() => {
    renameCamera.mockReset();
    renameCamera.mockResolvedValue({ data: undefined });
  });

  it.each([
    { rule: 'a name is required', name: '', message: 'Name is required' },
    { rule: 'a name of only spaces counts as empty', name: '   ', message: 'Name is required' },
    {
      rule: 'a name is at most 200 characters',
      name: 'n'.repeat(201),
      message: 'Name must be 200 characters or fewer',
    },
  ])('Refuses to save when $rule', async ({ name, message }) => {
    submit(name);

    expect(await screen.findByText(message)).toBeInTheDocument();
    expect(renameCamera).not.toHaveBeenCalled();
  });

  it('Sends the name without its surrounding spaces and with its case intact', async () => {
    submit('  Line-4-INLET  ');

    await vi.waitFor(() => expect(renameCamera).toHaveBeenCalled());
    expect(renameCamera.mock.calls[0]?.[0]?.name).toBe('Line-4-INLET');
  });
});
