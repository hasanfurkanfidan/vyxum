// Clients for the guide and practice endpoints (/api/guide). Texts are resource keys with the `guide.` prefix.
import { apiGet, apiPost, apiPut, withQuery, type RequestOptions } from './api';

/** The flow of the Weighing screen. The guide is kept per station and per flow. */
export const weighingFlow = 'weighing';

export type GuideLevel = 'full' | 'light' | 'off';

export interface GuideSettings {
  enabled: boolean;
  /** Jobs after which the guide switches itself off for a station: 3, 5 or 10. */
  fadeAfter: number;
  /** Seconds on one step before the Show button asks "Stuck?": 0 (off), 10, 20 or 40. */
  stuckSeconds: number;
  practiceEnabled: boolean;
  practiceScaleEnabled: boolean;
}

export interface GuideProgress {
  flow: string;
  level: GuideLevel;
  completed: number;
  stuckSeconds: number;
  practiceEnabled: boolean;
  practiceScaleEnabled: boolean;
}

export const fadeAfterChoices: readonly number[] = [3, 5, 10];
export const stuckSecondsChoices: readonly number[] = [0, 10, 20, 40];

export function isGuideLevel(value: unknown): value is GuideLevel {
  return value === 'full' || value === 'light' || value === 'off';
}

const flowPath = (flow: string) => `/api/guide/${encodeURIComponent(flow)}`;

export function getGuideSettings(options?: RequestOptions): Promise<GuideSettings> {
  return apiGet<GuideSettings>('/api/guide/settings', options);
}

export function saveGuideSettings(settings: GuideSettings): Promise<GuideSettings> {
  return apiPut<GuideSettings>('/api/guide/settings', settings);
}

export function getGuideProgress(flow: string, station: string, options?: RequestOptions): Promise<GuideProgress> {
  return apiGet<GuideProgress>(withQuery(flowPath(flow), { station }), options);
}

/** A real job was finished at the station. The answer may carry the new level. */
export function recordGuideCompleted(flow: string, station: string): Promise<GuideProgress | undefined> {
  return apiPost<GuideProgress | undefined>(`${flowPath(flow)}/completed`, { station });
}

/** The operator hid the guide on several jobs in a row: it stays off for the station until it is turned back on. */
export function turnOffGuide(flow: string, station: string): Promise<GuideProgress | undefined> {
  return apiPost<GuideProgress | undefined>(`${flowPath(flow)}/turn-off`, { station });
}

/** "Turn the guide back on": starts every flow of the station from the first job. */
export function resetGuide(station: string): Promise<void> {
  return apiPost<void>('/api/guide/reset', { station });
}
