import { describe, expect, it } from 'vitest';
import { describeCameraFilter } from './describeCameraFilter';

const settled = {
  camerasFetching: false,
  filterSettling: false,
  camerasFailed: false,
  filtering: false,
  camerasTruncated: false,
  cameraFilter: '',
  cameras: undefined,
};

describe('describeCameraFilter', () => {
  it('counts a single camera in the singular', () => {
    expect(describeCameraFilter({ ...settled, cameraItems: ['a'] })).toBe('1 camera.');
    expect(describeCameraFilter({ ...settled, cameraItems: ['a', 'b'] })).toBe('2 cameras.');
  });
});
