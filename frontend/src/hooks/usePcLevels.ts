import { useEffect } from "react";
import { connectLevels } from "../services/pcService";

/**
 * The latest levels of the PC's music (each band 0–1, lowest first) and when they came
 * (Date.now()). Kept outside React: they change 30 times a second, and only Bobo's
 * equalizer reads them, straight into the page, so nothing re-renders.
 */
export const pcLevels: { levels: number[]; at: number } = { levels: [], at: 0 };

/** Levels older than this (ms) are stale: Spotify isn't playing on the PC. */
export const LEVELS_FRESH_MS = 400;

/** Whether the PC's levels are live right now. */
export function hasFreshLevels(now = Date.now()): boolean {
  return now - pcLevels.at < LEVELS_FRESH_MS;
}

/**
 * Listens to how loud the PC's music is while `enabled` (Bobo is grooving), into
 * {@link pcLevels}.
 */
export function usePcLevels(enabled: boolean): void {
  useEffect(() => {
    if (!enabled) return;
    return connectLevels((levels) => {
      pcLevels.levels = levels.map((level) => level / 100);
      pcLevels.at = Date.now();
    });
  }, [enabled]);
}
