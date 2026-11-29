import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { installFakeApi, jsonResponse } from '../test/fakeApi';
import {
  configureSound,
  installSoundUnlock,
  levelGain,
  loadStationSound,
  playTone,
  previewTone,
  resetSound,
  toneNotes,
  type OperatorTone,
} from './sound';

interface FakeParam {
  values: [string, number, number][];
  setValueAtTime(value: number, time: number): void;
  linearRampToValueAtTime(value: number, time: number): void;
}

/** A small AudioContext double that records what is scheduled. */
class FakeAudioContext {
  static instances: FakeAudioContext[] = [];
  state: 'running' | 'suspended' = 'suspended';
  currentTime = 1;
  destination = {};
  oscillators: { frequency: FakeParam; started: number[]; stopped: number[] }[] = [];
  gains: FakeParam[] = [];
  resumed = 0;

  constructor() {
    FakeAudioContext.instances.push(this);
  }

  resume() {
    this.resumed += 1;
    this.state = 'running';
    return Promise.resolve();
  }

  private param(): FakeParam {
    const values: [string, number, number][] = [];
    return {
      values,
      setValueAtTime: (value, time) => values.push(['set', value, time]),
      linearRampToValueAtTime: (value, time) => values.push(['ramp', value, time]),
    };
  }

  createOscillator() {
    const oscillator = {
      type: 'sine',
      frequency: this.param(),
      started: [] as number[],
      stopped: [] as number[],
      connect: vi.fn(),
      start: (time: number) => oscillator.started.push(time),
      stop: (time: number) => oscillator.stopped.push(time),
    };
    this.oscillators.push(oscillator);
    return oscillator;
  }

  createGain() {
    const gain = { gain: this.param(), connect: vi.fn() };
    this.gains.push(gain.gain);
    return gain;
  }
}

function install() {
  FakeAudioContext.instances = [];
  vi.stubGlobal('AudioContext', FakeAudioContext);
}

describe('operator tones', () => {
  beforeEach(() => resetSound());
  afterEach(() => vi.unstubAllGlobals());

  it('is a silent no-op without AudioContext and never throws', () => {
    for (const tone of ['ok', 'stop', 'done'] as OperatorTone[]) {
      expect(() => playTone(tone)).not.toThrow();
      expect(() => previewTone(tone, 'high')).not.toThrow();
    }
  });

  it('never throws when the audio context fails', () => {
    vi.stubGlobal('AudioContext', function Broken() {
      throw new Error('blocked');
    });
    expect(() => playTone('ok')).not.toThrow();
  });

  it('makes no sound when sound is off', () => {
    install();
    configureSound({ enabled: false, level: 'high' });
    playTone('ok');
    playTone('done');
    expect(FakeAudioContext.instances.flatMap((c) => c.oscillators)).toHaveLength(0);
  });

  it.each([
    ['ok', 2],
    ['stop', 2],
    ['done', 3],
  ] as const)('schedules one oscillator per note of the %s tone', (tone, count) => {
    install();
    playTone(tone);
    const ctx = FakeAudioContext.instances[0]!;
    expect(ctx.oscillators).toHaveLength(count);
    expect(toneNotes[tone]).toHaveLength(count);
    expect(ctx.oscillators.every((o) => o.started.length === 1 && o.stopped.length === 1)).toBe(true);
    expect(ctx.resumed).toBe(1);
  });

  it('gives the tones their frequencies and keeps done long and stop low', () => {
    install();
    playTone('ok');
    const ok = FakeAudioContext.instances[0]!.oscillators.map((o) => o.frequency.values[0]![1]);
    expect(ok).toEqual([660, 880]);
    const total = (tone: OperatorTone) => Math.max(...toneNotes[tone].map((n) => n.at + n.length));
    expect(total('done')).toBeGreaterThanOrEqual(0.85);
    expect(toneNotes.stop.every((n) => n.frequency < 300)).toBe(true);
  });

  it.each([
    ['low', 0.15],
    ['medium', 0.4],
    ['high', 0.8],
  ] as const)('maps the %s level to gain %s', (level, gain) => {
    install();
    expect(levelGain[level]).toBe(gain);
    configureSound({ enabled: true, level });
    playTone('ok');
    const peaks = FakeAudioContext.instances[0]!.gains.map((g) => g.values.find(([kind]) => kind === 'ramp')![1]);
    expect(peaks).toEqual([gain, gain]);
  });

  it('fades every note in and out so that it does not click', () => {
    install();
    playTone('stop');
    for (const gain of FakeAudioContext.instances[0]!.gains) {
      expect(gain.values[0]).toEqual(['set', 0, expect.any(Number)]);
      expect(gain.values.at(-1)![1]).toBe(0);
    }
  });

  it('previews at the given level even when sound is off', () => {
    install();
    configureSound({ enabled: false, level: 'low' });
    previewTone('ok', 'high');
    const peaks = FakeAudioContext.instances[0]!.gains.map((g) => g.values.find(([kind]) => kind === 'ramp')![1]);
    expect(peaks).toEqual([0.8, 0.8]);
  });

  it('falls back to medium for an unknown level', () => {
    install();
    configureSound({ enabled: true, level: 'loud' as never });
    playTone('ok');
    expect(FakeAudioContext.instances[0]!.gains[0]!.values[1]![1]).toBe(0.4);
  });

  it('makes the audio context on the first gesture and only once', () => {
    install();
    const target = document.implementation.createHTMLDocument('t');
    installSoundUnlock(target);
    expect(FakeAudioContext.instances).toHaveLength(0);
    target.dispatchEvent(new Event('pointerdown'));
    expect(FakeAudioContext.instances).toHaveLength(1);
    expect(FakeAudioContext.instances[0]!.resumed).toBe(1);
    target.dispatchEvent(new Event('keydown'));
    expect(FakeAudioContext.instances).toHaveLength(1);
  });
});

describe('the station setting', () => {
  beforeEach(() => resetSound());
  afterEach(() => vi.unstubAllGlobals());

  it('is loaded and used by playTone', async () => {
    install();
    installFakeApi({ routes: { 'GET /api/sound': () => jsonResponse({ station: 'scale-1', enabled: false, level: 'low' }) } });
    await loadStationSound('scale-1');
    playTone('ok');
    expect(FakeAudioContext.instances.flatMap((c) => c.oscillators)).toHaveLength(0);
  });

  it('keeps the defaults when loading fails', async () => {
    install();
    installFakeApi({ routes: { 'GET /api/sound': () => jsonResponse({ title: 'x' }, 500) } });
    await expect(loadStationSound('scale-1')).resolves.toBeUndefined();
    playTone('ok');
    expect(FakeAudioContext.instances[0]!.oscillators).toHaveLength(2);
  });
});
