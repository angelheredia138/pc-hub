import { useCallback, useEffect, useState } from "react";
import type { DiscordNotification } from "../models/discord";
import type { PcClip } from "../models/pc";
import type { PhoneToast } from "../utils/phoneToasts";
import { HAPPY_MS, NOTICE_MS, clipJustSaved, freshKeys, pickMood, type BoboMood } from "../utils/bobo";
import { useClock } from "./useClock";
import { useDiscord } from "./useDiscord";
import { usePc } from "./usePc";
import { usePhone } from "./usePhone";
import { usePlayback } from "./usePlayback";

/** A stable empty list: a fresh [] on every render would look like a change. */
const NO_CLIPS: PcClip[] = [];

/** What the last render saw, to tell what's new in this one. */
interface Watched {
  toasts: PhoneToast[];
  notifications: DiscordNotification[] | null;
  clips: PcClip[] | null;
  /** Phone texts already reacted to; null until the first list. */
  phoneSeen: Set<string> | null;
  /** Discord messages already reacted to; null until the first live list. */
  discordSeen: Set<string> | null;
}

/** A reaction that lasts a while: each trigger starts it over. */
function useTimedReaction(ms: number): { isOn: boolean; trigger: () => void } {
  const [started, setStarted] = useState(0);
  const [ended, setEnded] = useState(0);

  useEffect(() => {
    if (started === 0) return;
    const timer = setTimeout(() => setEnded(started), ms);
    return () => clearTimeout(timer);
  }, [started, ms]);

  const trigger = useCallback(() => setStarted((n) => n + 1), []);
  return { isOn: started !== ended, trigger };
}

/**
 * Bobo's mood from what the hub already knows: a call ringing (phone or Discord), a clip
 * just saved, a new text or Discord message, the phone's battery, Spotify playing, and
 * whether home has gone ambient at night. `poke` makes him happy for a moment (a tap).
 */
export function useBoboMood(isAmbient: boolean): { mood: BoboMood; poke: () => void } {
  const phone = usePhone();
  const discord = useDiscord();
  const pc = usePc();
  const { isPlaying } = usePlayback();
  const now = useClock();
  const happy = useTimedReaction(HAPPY_MS);
  const notice = useTimedReaction(NOTICE_MS);

  const notifications = discord.state ? (discord.state.notifications ?? null) : null;
  const clips = pc.clips ? pc.clips.items : null;

  // Fold each change in while rendering, as the toasts do, so Bobo reacts in the same
  // frame the toast appears.
  const [watched, setWatched] = useState<Watched>({
    toasts: phone.toasts,
    notifications: null,
    clips: null,
    phoneSeen: null,
    discordSeen: null,
  });
  if (watched.toasts !== phone.toasts || watched.notifications !== notifications || watched.clips !== clips) {
    const phoneKeys = phone.toasts.map((t) => String(t.notification.id));
    const discordKeys = notifications?.map((n) => n.id) ?? [];
    const isNews =
      freshKeys(watched.phoneSeen, phoneKeys).length > 0 ||
      (!discord.isStale && freshKeys(watched.discordSeen, discordKeys).length > 0);

    setWatched({
      toasts: phone.toasts,
      notifications,
      clips,
      phoneSeen: new Set([...(watched.phoneSeen ?? []), ...phoneKeys]),
      // The first live list is the baseline: messages already there aren't news.
      discordSeen:
        notifications === null || (watched.discordSeen === null && discord.isStale)
          ? watched.discordSeen
          : new Set([...(watched.discordSeen ?? []), ...discordKeys]),
    });
    if (isNews) notice.trigger();
    if (clipJustSaved(watched.clips, clips ?? NO_CLIPS)) happy.trigger();
  }

  const mood = pickMood({
    isRinging: phone.call !== null || Boolean(discord.state?.incomingCall),
    isHappy: happy.isOn,
    isNoticing: notice.isOn,
    battery: phone.battery,
    isPlaying,
    isAmbient,
    now,
  });

  return { mood, poke: happy.trigger };
}
