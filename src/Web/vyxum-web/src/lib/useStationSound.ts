import { useEffect } from 'react';
import { loadStationSound } from './sound';

/** Loads the sound setting of `station` (a device id) and applies it to `playTone`. No error is shown when loading fails. */
export function useStationSound(station: string | null): void {
  useEffect(() => {
    if (!station) return;
    const controller = new AbortController();
    void loadStationSound(station, { signal: controller.signal });
    return () => controller.abort();
  }, [station]);
}
