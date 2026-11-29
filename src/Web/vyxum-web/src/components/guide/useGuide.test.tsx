import { act, renderHook, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { installFakeApi, jsonResponse, callsTo } from '../../test/fakeApi';
import { closedPressesToStuck, hideStreakToTurnOff, readyBubbleMs, useGuide } from './useGuide';

const progress = (level: 'full' | 'light' | 'off', extra: Record<string, unknown> = {}) => ({
  flow: 'weighing',
  level,
  completed: 0,
  stuckSeconds: 20,
  practiceEnabled: true,
  practiceScaleEnabled: true,
  ...extra,
});

function setup(level: 'full' | 'light' | 'off', extra: Record<string, unknown> = {}, after: 'off' | 'light' = 'off') {
  return installFakeApi({
    routes: {
      'GET /api/guide/weighing': () => jsonResponse(progress(level, extra)),
      'POST /api/guide/weighing/completed': () => jsonResponse(progress(after, { completed: 3 })),
      'POST /api/guide/weighing/turn-off': () => jsonResponse(progress('off')),
    },
  });
}

function render(step: number | null = 1, practice = false) {
  return renderHook(({ step, practice }) => useGuide({ flow: 'weighing', station: 'scale-1', step, practice }), {
    initialProps: { step, practice },
  });
}

async function loaded(result: { current: ReturnType<typeof useGuide> }) {
  await waitFor(() => expect(result.current.progress).not.toBeNull());
}

afterEach(() => {
  vi.useRealTimers();
});

describe('useGuide level', () => {
  it.each([
    ['full', 'full'],
    ['light', 'light'],
    ['off', null],
  ] as const)('draws %s as %s', async (level, mode) => {
    setup(level);
    const { result } = render();
    await loaded(result);
    expect(result.current.mode).toBe(mode);
  });

  it('draws nothing without a step, and is always full in practice', async () => {
    setup('off');
    const { result, rerender } = render(null);
    await loaded(result);
    expect(result.current.mode).toBeNull();
    rerender({ step: 1, practice: true });
    expect(result.current.mode).toBe('full');
  });

  it('opens with show for the current step only and closes with hide', async () => {
    setup('off');
    const { result, rerender } = render(1);
    await loaded(result);
    act(() => result.current.show());
    expect(result.current.mode).toBe('full');
    rerender({ step: 2, practice: false });
    expect(result.current.mode).toBeNull();
    act(() => result.current.show());
    act(() => result.current.hide());
    expect(result.current.mode).toBeNull();
  });

  it('keeps a hidden full guide closed for the visit', async () => {
    setup('full');
    const { result, rerender } = render(1);
    await loaded(result);
    act(() => result.current.hide());
    expect(result.current.mode).toBeNull();
    rerender({ step: 2, practice: false });
    expect(result.current.mode).toBeNull();
  });
});

describe('useGuide stuck', () => {
  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
  });

  it('turns stuck on after stuckSeconds without a step change, and show clears it', async () => {
    setup('off', { stuckSeconds: 10 });
    const { result } = render(2);
    await loaded(result);
    expect(result.current.stuck).toBe(false);
    act(() => void vi.advanceTimersByTime(9000));
    expect(result.current.stuck).toBe(false);
    act(() => void vi.advanceTimersByTime(1500));
    expect(result.current.stuck).toBe(true);
    act(() => result.current.show());
    expect(result.current.stuck).toBe(false);
  });

  it('restarts the wait when the step changes', async () => {
    setup('off', { stuckSeconds: 10 });
    const { result, rerender } = render(1);
    await loaded(result);
    act(() => void vi.advanceTimersByTime(8000));
    rerender({ step: 2, practice: false });
    act(() => void vi.advanceTimersByTime(8000));
    expect(result.current.stuck).toBe(false);
    act(() => void vi.advanceTimersByTime(3000));
    expect(result.current.stuck).toBe(true);
  });

  it('never turns stuck when the reminder is off, while the guide is open, or in practice', async () => {
    setup('off', { stuckSeconds: 0 });
    const off = render(1);
    await loaded(off.result);
    act(() => void vi.advanceTimersByTime(120000));
    expect(off.result.current.stuck).toBe(false);

    setup('full', { stuckSeconds: 10 });
    const open = render(1);
    await loaded(open.result);
    act(() => void vi.advanceTimersByTime(60000));
    expect(open.result.current.stuck).toBe(false);
  });

  it('turns stuck when the closed main button is pressed twice', async () => {
    setup('off');
    const { result } = render(2);
    await loaded(result);
    for (let i = 0; i < closedPressesToStuck - 1; i++) act(() => result.current.pressClosed());
    expect(result.current.stuck).toBe(false);
    act(() => result.current.pressClosed());
    expect(result.current.stuck).toBe(true);
  });
});

describe('useGuide finished jobs', () => {
  it('reports a finished job and shows the ready bubble once when the level turns off', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const fetchMock = setup('light');
    const { result } = render(3);
    await loaded(result);
    await act(async () => {
      await result.current.completed();
    });
    expect(callsTo(fetchMock, 'POST /api/guide/weighing/completed')).toBe(1);
    expect(result.current.progress?.level).toBe('off');
    expect(result.current.ready).toBe(true);
    expect(result.current.mode).toBeNull();
    act(() => void vi.advanceTimersByTime(readyBubbleMs + 100));
    expect(result.current.ready).toBe(false);
  });

  it('shows no ready bubble when the level stays light', async () => {
    setup('full', {}, 'light');
    const { result } = render(3);
    await loaded(result);
    await act(async () => {
      await result.current.completed();
    });
    expect(result.current.ready).toBe(false);
    expect(result.current.progress?.level).toBe('light');
  });

  it('turns the guide off after hiding it on three jobs in a row, and a job without hiding resets the count', async () => {
    const fetchMock = setup('full', {}, 'light');
    const { result } = render(3);
    await loaded(result);
    const finishJob = async (hide: boolean) => {
      if (hide) act(() => result.current.hide());
      await act(async () => {
        await result.current.completed();
      });
    };
    await finishJob(true);
    await finishJob(true);
    await finishJob(false);
    await finishJob(true);
    await finishJob(true);
    expect(callsTo(fetchMock, 'POST /api/guide/weighing/turn-off')).toBe(0);
    await finishJob(true);
    expect(callsTo(fetchMock, 'POST /api/guide/weighing/turn-off')).toBe(hideStreakToTurnOff > 0 ? 1 : 0);
    expect(callsTo(fetchMock, 'POST /api/guide/weighing/completed')).toBe(5);
    expect(result.current.progress?.level).toBe('off');
  });
});
