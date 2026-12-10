import type { PcClip } from "../models/pc";

// Clips on the hub: GamingAutomation's OBS replays, as the toast and the Clips sheet
// show them.

/** How long a finished clip's toast stays before it fades. */
export const CLIP_TOAST_MS = 8_000;

/** A failed save stays a little longer: it's worth noticing. */
export const CLIP_FAILED_TOAST_MS = 12_000;

/**
 * Where a clip is, for the toast. The first three are clip naming by voice at work; while
 * any of them lasts the toast stays up.
 */
export type ClipPhase = "listening" | "talking" | "transcribing" | "saving" | "failed" | "done";

/** The phase a clip's toast shows. Naming comes first: it happens while OBS is still saving. */
export function clipPhase(clip: PcClip): ClipPhase {
  if (clip.naming) {
    return clip.naming;
  }

  if (clip.save === "failed") {
    return "failed";
  }

  return clip.save === "saving" ? "saving" : "done";
}

/** Whether the toast should stay up rather than count down: something is still happening. */
export function isClipBusy(clip: PcClip): boolean {
  const phase = clipPhase(clip);
  return phase !== "done" && phase !== "failed";
}

/**
 * Which clip, if any, should open the toast after the clips changed from `prev` to `next`:
 *
 * - a clip that's new and still being made (OBS saving it, or naming listening), which
 *   is what "I just clipped" looks like;
 * - a clip whose naming started again (Retry, from the hub or the toast);
 * - a clip whose save just failed.
 *
 * The first list after a (re)connect opens nothing: those clips aren't news. When more
 * than one qualifies, the newest wins.
 */
export function clipToOpen(prev: PcClip[] | null, next: PcClip[]): string | null {
  if (prev === null) {
    return null;
  }

  const before = new Map(prev.map((c) => [c.id, c]));
  for (const clip of next) {
    const old = before.get(clip.id);
    if (!old) {
      if (clip.save === "saving" || clip.naming !== null) {
        return clip.id;
      }

      continue;
    }

    if (old.naming === null && clip.naming !== null) {
      return clip.id;
    }

    if (old.save !== "failed" && clip.save === "failed") {
      return clip.id;
    }
  }

  return null;
}

// The kiosk is an English appliance, like the clock.
const timeFormat = new Intl.DateTimeFormat("en-US", { hour: "numeric", minute: "2-digit", hour12: true });
const dayFormat = new Intl.DateTimeFormat("en-US", { month: "short", day: "numeric" });

/** "6:23 PM" today, "Yesterday 6:23 PM", then "Dec 7, 6:23 PM". */
export function formatClipTime(savedAt: string, now: Date): string {
  const saved = new Date(savedAt);
  if (Number.isNaN(saved.getTime())) {
    return "";
  }

  const time = timeFormat.format(saved);
  const startOfToday = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  if (saved >= startOfToday) {
    return time;
  }

  const startOfYesterday = new Date(startOfToday);
  startOfYesterday.setDate(startOfYesterday.getDate() - 1);
  if (saved >= startOfYesterday) {
    return `Yesterday ${time}`;
  }

  return `${dayFormat.format(saved)}, ${time}`;
}

/** "61 MB", "1.2 GB"; null when the size isn't known yet. */
export function formatClipSize(bytes: number | null): string | null {
  if (bytes === null || bytes <= 0) {
    return null;
  }

  const mb = bytes / 1_048_576;
  if (mb < 1_000) {
    return `${Math.max(1, Math.round(mb))} MB`;
  }

  return `${(mb / 1024).toFixed(1)} GB`;
}

/** The clip's name, or "Clip · 6:23 PM" when it has none. */
export function clipTitle(clip: PcClip, now: Date): string {
  return clip.name ?? `Clip · ${formatClipTime(clip.savedAt, now)}`;
}

/** The small line under a clip in the sheet: game, size, and (for a named clip) when. */
export function clipDetails(clip: PcClip, now: Date): string {
  return [clip.game, formatClipSize(clip.bytes), clip.name ? formatClipTime(clip.savedAt, now) : null]
    .filter((part): part is string => Boolean(part))
    .join(" · ");
}
