import { useCallback, useEffect, useRef, useState } from 'react';
import { getGuideProgress, isGuideLevel, recordGuideCompleted, turnOffGuide, type GuideProgress } from '../../lib/guide';

/** Hides during this many finished jobs in a row switch the guide off for the station. */
export const hideStreakToTurnOff = 3;
/** The closed main button pressed this many times counts as stuck. */
export const closedPressesToStuck = 2;
/** How long the "You are ready" bubble stays when nobody dismisses it. */
export const readyBubbleMs = 10000;

export type GuideMode = 'full' | 'light';

export interface UseGuideOptions {
  flow: string;
  /** The station (device id). Without one nothing is loaded and the guide is not offered. */
  station: string | null;
  /** The step the screen is at (1, 2, 3), or null when there is nothing to guide. A change of step is a progress. */
  step: number | null;
  /** Practice: the guide is always full and the server's level is ignored. */
  practice?: boolean;
  /** The screen is waiting for the next job at this step (for example the label to be stuck on), so it is never "stuck". */
  waiting?: boolean;
}

export interface GuideState {
  /** The server's answer; null until it arrives or when the guide is not available (the screen then shows no guide). */
  progress: GuideProgress | null;
  /** What is drawn now, or null when the guide is closed. */
  mode: GuideMode | null;
  /** The Show button pulses with "Stuck?". */
  stuck: boolean;
  /** The guide turned itself off after a finished job: show "You are ready" once. */
  ready: boolean;
  show: () => void;
  hide: () => void;
  /** A real job was saved. */
  completed: () => Promise<void>;
  /** The main button was pressed while the guide thinks it is not time yet. */
  pressClosed: () => void;
  dismissReady: () => void;
}

/**
 * State of the guide on one screen. The guide never opens by itself: it is drawn only for the level the server
 * computed (fading), after "Show", or in practice. Hiding is for this page visit only.
 */
export function useGuide({ flow, station, step, practice = false, waiting = false }: UseGuideOptions): GuideState {
  const [progress, setProgress] = useState<GuideProgress | null>(null);
  const [shown, setShown] = useState(false);
  const [hidden, setHidden] = useState(false);
  const [stuck, setStuck] = useState(false);
  const [ready, setReady] = useState(false);
  const progressRef = useRef<GuideProgress | null>(null);
  progressRef.current = progress;
  const hiddenThisJob = useRef(false);
  const hideStreak = useRef(0);
  const closedPresses = useRef(0);
  const mounted = useRef(true);
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  // Load the station's level; another station starts over.
  useEffect(() => {
    setProgress(null);
    setShown(false);
    setHidden(false);
    setStuck(false);
    setReady(false);
    hiddenThisJob.current = false;
    hideStreak.current = 0;
    if (!station) return;
    const controller = new AbortController();
    getGuideProgress(flow, station, { signal: controller.signal })
      .then((result) => {
        if (!controller.signal.aborted && isGuideLevel(result?.level)) setProgress(result);
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        console.error('Loading the guide failed; the screen works without it.', error);
      });
    return () => controller.abort();
  }, [flow, station]);

  const level = progress?.level ?? 'off';
  let mode: GuideMode | null = null;
  if (progress && step !== null) {
    if (practice || shown) mode = 'full';
    else if (!hidden && level !== 'off') mode = level;
  }
  const closed = mode === null;
  const stuckSeconds = progress?.stuckSeconds ?? 0;

  // "Show" is for the current step only; the next step closes it again.
  useEffect(() => {
    setShown(false);
    setStuck(false);
    closedPresses.current = 0;
  }, [step]);

  // Stuck: the step did not change for a while while the guide is closed.
  useEffect(() => {
    if (!closed || practice || waiting || step === null || stuckSeconds <= 0) return;
    const timer = setTimeout(() => setStuck(true), stuckSeconds * 1000);
    return () => clearTimeout(timer);
  }, [closed, practice, waiting, step, stuckSeconds]);

  useEffect(() => {
    if (!ready) return;
    const timer = setTimeout(() => setReady(false), readyBubbleMs);
    return () => clearTimeout(timer);
  }, [ready]);

  const show = useCallback(() => {
    setShown(true);
    setHidden(false);
    setStuck(false);
    setReady(false);
    closedPresses.current = 0;
  }, []);

  const hide = useCallback(() => {
    setShown(false);
    setHidden(true);
    // Only hiding a guide the server wanted to show counts toward turning it off.
    if ((progressRef.current?.level ?? 'off') !== 'off') hiddenThisJob.current = true;
  }, []);

  const pressClosed = useCallback(() => {
    closedPresses.current += 1;
    if (closedPresses.current >= closedPressesToStuck) setStuck(true);
  }, []);

  const completed = useCallback(async () => {
    if (!station || !progressRef.current) return;
    const before = progressRef.current;
    const turnOff = hiddenThisJob.current && hideStreak.current + 1 >= hideStreakToTurnOff;
    hideStreak.current = hiddenThisJob.current && !turnOff ? hideStreak.current + 1 : 0;
    hiddenThisJob.current = false;
    try {
      let answer: GuideProgress | undefined = turnOff ? await turnOffGuide(flow, station) : await recordGuideCompleted(flow, station);
      if (!mounted.current) return;
      if (!answer || !isGuideLevel(answer.level)) {
        // The answer carried no level: ask for it, unless we just turned the guide off ourselves.
        answer = turnOff ? { ...before, level: 'off' } : await getGuideProgress(flow, station);
      }
      if (!mounted.current) return;
      if (before.level !== 'off' && answer.level === 'off') setReady(true);
      setProgress(answer);
    } catch (error) {
      console.error('Telling the guide about a finished job failed.', error);
    }
  }, [flow, station]);

  const dismissReady = useCallback(() => setReady(false), []);

  return { progress, mode, stuck, ready, show, hide, completed, pressClosed, dismissReady };
}
