import { afterEach, beforeEach, vi } from 'vitest';

/**
 * Runs every test of the calling file or describe on virtual time: the clock jumps to whichever timer is next, so waits
 * of seconds or minutes cost nothing, and a loaded machine cannot be late for one. A test's own timeout also holds on
 * the virtual clock. Not for a test that blocks the thread until the clock has moved on; that one needs
 * `vi.useRealTimers()`.
 */
export function virtualTimePerTest(): void {
  beforeEach(({ task }) => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout', 'setInterval', 'clearInterval', 'Date'] });
    const deadline = Date.now() + task.timeout;
    // React and promises run in real time. The heartbeat gives them a turn in every ten virtual milliseconds;
    // without it the clock runs away from them.
    const heartbeat = globalThis.setInterval(() => {
      if (Date.now() <= deadline) return;
      globalThis.clearInterval(heartbeat);
      // Without this, a wait that should have been cut short would just be sat out, and the test would pass.
      throw new Error(`"${task.name}" ran past its ${task.timeout} ms on the virtual clock`);
    }, 10);
    vi.setTimerTickMode('nextTimerAsync');
  });

  afterEach(() => {
    vi.useRealTimers();
  });
}
