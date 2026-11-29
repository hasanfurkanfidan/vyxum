// Operator tones, made with the Web Audio API (no sound files, no network). Sound always accompanies a visual change
// and never replaces one. The on/off switch and the level are a station setting (/api/sound, keys with the `sound.` prefix).
import { apiGet, apiPut, withQuery, type RequestOptions } from './api';

/** `ok`: saved or done (short, rising). `stop`: a warning (two low beeps). `done`: a batch is finished (long, rising). */
export type OperatorTone = 'ok' | 'stop' | 'done';

export type SoundLevel = 'low' | 'medium' | 'high';

/** The allowed levels, quietest first. */
export const soundLevels: readonly SoundLevel[] = ['low', 'medium', 'high'];

/** Peak gain of every level. The one place where a level becomes a loudness. */
export const levelGain: Readonly<Record<SoundLevel, number>> = { low: 0.15, medium: 0.4, high: 0.8 };

export interface SoundSettings {
  enabled: boolean;
  level: SoundLevel;
}

/** Same as the host's default: sound on, medium level. Used until a station's setting is loaded or when loading fails. */
export const defaultSoundSettings: SoundSettings = { enabled: true, level: 'medium' };

export interface StationSoundSettings extends SoundSettings {
  station: string;
}

interface Note {
  /** Frequency in Hz. */
  frequency: number;
  /** Start in seconds from the first note. */
  at: number;
  /** Length in seconds. */
  length: number;
}

const waveform: OscillatorType = 'sine';

/** The notes of every tone. */
export const toneNotes: Readonly<Record<OperatorTone, readonly Note[]>> = {
  ok: [
    { frequency: 660, at: 0, length: 0.09 },
    { frequency: 880, at: 0.1, length: 0.09 },
  ],
  stop: [
    { frequency: 260, at: 0, length: 0.14 },
    { frequency: 260, at: 0.23, length: 0.14 },
  ],
  done: [
    { frequency: 523.25, at: 0, length: 0.18 },
    { frequency: 659.25, at: 0.2, length: 0.18 },
    { frequency: 783.99, at: 0.4, length: 0.5 },
  ],
};

/** Seconds of fade in and fade out of one note; keeps the tone free of clicks. */
const ramp = 0.012;
/** Pause before the first note, so that the context is running when the notes are scheduled. */
const lead = 0.02;
/** Settings older than this are loaded again at the next tone (see `playTone`). */
const staleMs = 30_000;

let current: SoundSettings = { ...defaultSoundSettings };
let station: string | null = null;
let loadedAt = 0;
let loading = false;
let context: AudioContext | null = null;
const unlockTargets = new WeakSet<Document>();

function contextClass(): typeof AudioContext | undefined {
  const scope = globalThis as unknown as { AudioContext?: typeof AudioContext; webkitAudioContext?: typeof AudioContext };
  return scope.AudioContext ?? scope.webkitAudioContext;
}

/** The shared audio context, made on first use. Null where the browser has none (tests, very old browsers). */
function audio(): AudioContext | null {
  if (context) return context;
  const Ctor = contextClass();
  if (!Ctor) return null;
  try {
    context = new Ctor();
  } catch {
    context = null;
  }
  return context;
}

function resume(ctx: AudioContext): void {
  if (ctx.state !== 'suspended') return;
  try {
    void ctx.resume().catch(() => undefined);
  } catch {
    // A browser that refuses to resume stays silent; nothing else depends on it.
  }
}

/**
 * Browsers play no audio before a user gesture. The first pointer, key or touch event makes the context (inside the
 * gesture, so it may run) and removes the listeners. Installed once, when this module loads.
 */
export function installSoundUnlock(target: Document | undefined = typeof document === 'undefined' ? undefined : document): void {
  if (!target || unlockTargets.has(target)) return;
  unlockTargets.add(target);
  const events = ['pointerdown', 'keydown', 'touchstart'] as const;
  const unlock = () => {
    for (const name of events) target.removeEventListener(name, unlock, true);
    const ctx = audio();
    if (ctx) resume(ctx);
  };
  for (const name of events) target.addEventListener(name, unlock, { capture: true, passive: true });
}

installSoundUnlock();

/** Sets the setting `playTone` uses. A station's setting reaches it through `useStationSound`. */
export function configureSound(settings: SoundSettings): void {
  current = { enabled: settings.enabled, level: soundLevels.includes(settings.level) ? settings.level : defaultSoundSettings.level };
}

/** The setting `playTone` uses now. */
export function currentSoundSettings(): SoundSettings {
  return { ...current };
}

function schedule(ctx: AudioContext, tone: OperatorTone, level: SoundLevel): void {
  const peak = levelGain[level];
  const start = ctx.currentTime + lead;
  for (const note of toneNotes[tone]) {
    const oscillator = ctx.createOscillator();
    const gain = ctx.createGain();
    const from = start + note.at;
    const to = from + note.length;
    oscillator.type = waveform;
    oscillator.frequency.setValueAtTime(note.frequency, from);
    gain.gain.setValueAtTime(0, from);
    gain.gain.linearRampToValueAtTime(peak, from + ramp);
    gain.gain.setValueAtTime(peak, Math.max(from + ramp, to - ramp));
    gain.gain.linearRampToValueAtTime(0, to);
    oscillator.connect(gain);
    gain.connect(ctx.destination);
    oscillator.start(from);
    oscillator.stop(to + 0.01);
  }
}

function sound(tone: OperatorTone, level: SoundLevel): void {
  try {
    const ctx = audio();
    if (!ctx) return;
    resume(ctx);
    schedule(ctx, tone, level);
  } catch {
    // Sound is a help, never a requirement: a failure is silent.
  }
}

/**
 * Plays an operator tone with the current setting; silent when sound is off or the browser has no Web Audio.
 * Never throws. Module screens call it through the SDK: the setting of the station the application last used
 * (`useStationSound`) applies, and it is loaded again when it is older than half a minute, so a change made in
 * Settings reaches the screens without a reload.
 */
export function playTone(tone: OperatorTone): void {
  refreshIfStale();
  if (!current.enabled) return;
  sound(tone, current.level);
}

/** Plays a tone at the given level whatever the setting is: for the Test button in Settings. */
export function previewTone(tone: OperatorTone, level: SoundLevel): void {
  sound(tone, level);
}

function refreshIfStale(): void {
  if (!station || loading || Date.now() - loadedAt < staleMs) return;
  void loadStationSound(station);
}

/** Loads the setting of `stationId` and makes it the current one. On failure the current setting stays. */
export async function loadStationSound(stationId: string, options?: RequestOptions): Promise<void> {
  station = stationId;
  loading = true;
  try {
    const loaded = await getSoundSettings(stationId, options);
    if (station === stationId && !options?.signal?.aborted) {
      configureSound(loaded);
      loadedAt = Date.now();
    }
  } catch {
    // The operator gets no error for a sound setting; the defaults or the last setting stay.
    loadedAt = Date.now();
  } finally {
    loading = false;
  }
}

/** Forgets the station, the setting and the audio context: back to the defaults. For tests. */
export function resetSound(): void {
  station = null;
  loadedAt = 0;
  loading = false;
  current = { ...defaultSoundSettings };
  context = null;
}

export function getSoundSettings(stationId: string, options?: RequestOptions): Promise<StationSoundSettings> {
  return apiGet<StationSoundSettings>(withQuery('/api/sound', { station: stationId }), options);
}

export function saveSoundSettings(settings: StationSoundSettings): Promise<StationSoundSettings> {
  return apiPut<StationSoundSettings>('/api/sound', settings);
}
