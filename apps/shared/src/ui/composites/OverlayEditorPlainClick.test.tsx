// @vitest-environment jsdom
import { useState } from 'react';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { OverlayEditor } from './OverlayEditor';
import type { OverlayEditorValue } from './useOverlayEditHistory';

// The real `react-rnd`: what it reports for a click without a move is the point.
function Editor({ x, canvasWidth }: { x: number; canvasWidth: number }) {
  const [value, setValue] = useState<OverlayEditorValue>({
    kind: 'Text',
    color: '#9F9F9FD9',
    text: 'Furnace',
    normalizedX: x,
    normalizedY: 0.2,
    normalizedWidth: 0.3,
    normalizedHeight: 0.1,
    fontSizePx: 32,
  });
  return (
    <OverlayEditor
      value={value}
      onChange={setValue}
      canvasWidthPx={canvasWidth}
      canvasHeightPx={(canvasWidth * 9) / 16}
    />
  );
}

const button = (name: string) => screen.getByRole('button', { name });
const isOffered = (name: string) => button(name).getAttribute('aria-disabled') === 'false';

function clickLabel(movedBy = 0) {
  const label = screen.getByTestId('overlay-editor-label');
  fireEvent.mouseDown(label, { clientX: 50, clientY: 50, button: 0 });
  if (movedBy !== 0) fireEvent.mouseMove(label.ownerDocument, { clientX: 50 + movedBy, clientY: 50 });
  fireEvent.mouseUp(label, { clientX: 50 + movedBy, clientY: 50, button: 0 });
}

describe('OverlayEditor - a plain click on the label', () => {
  afterEach(cleanup);

  it.each([800, 1072, 1200, 1392])('Adds no undo step on a canvas %i px wide, wherever the label is', (canvasWidth) => {
    const withAStep: number[] = [];
    for (let thousandths = 5; thousandths <= 200; thousandths += 5) {
      const { unmount } = render(<Editor x={thousandths / 1000} canvasWidth={canvasWidth} />);
      clickLabel();
      if (isOffered('Undo')) withAStep.push(thousandths / 1000);
      unmount();
    }

    expect(withAStep).toEqual([]);
  });

  it('Keeps Redo', () => {
    render(<Editor x={0.12} canvasWidth={1392} />);
    const slider = screen.getByTestId('overlay-editor-font-size');
    fireEvent.change(slider, { target: { value: '40' } });
    fireEvent.pointerUp(slider);
    fireEvent.click(button('Undo'));
    expect(isOffered('Redo')).toBe(true);

    clickLabel();

    expect(isOffered('Redo')).toBe(true);
  });

  it('Still records a drag that moves the label by a pixel', () => {
    render(<Editor x={0.12} canvasWidth={1392} />);

    clickLabel(1);

    expect(isOffered('Undo')).toBe(true);
  });
});
