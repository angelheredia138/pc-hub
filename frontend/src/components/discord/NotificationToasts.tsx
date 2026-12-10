import { useCallback, useState } from "react";
import type { DiscordNotification } from "../../models/discord";
import { dismissToast, emptyToastFeed, updateToastFeed } from "../../utils/discordNotifications";
import { MessageToast } from "./MessageToast";
import { ToastSlot } from "../toasts/ToastStack";

/** Props for the NotificationToasts component. */
export interface NotificationToastsProps {
  /** The pushed notification list; null before the first push or when logged out. */
  notifications: DiscordNotification[] | null;
  /** Whether that state is live. The first live state is the baseline of old news. */
  isLive: boolean;
}

/**
 * Toasts for Discord messages, in the shared stack at the top centre, newest on top. Each message shows once, for a
 * few seconds; see {@link updateToastFeed} for what counts as new.
 */
export function NotificationToasts({ notifications, isLive }: NotificationToastsProps) {
  const [feed, setFeed] = useState(emptyToastFeed);

  // Fold each push in while rendering rather than in an effect, so a toast appears in
  // the same frame as the state that brought it.
  const [folded, setFolded] = useState<{ notifications: DiscordNotification[] | null; isLive: boolean } | null>(null);
  if (folded === null || folded.notifications !== notifications || folded.isLive !== isLive) {
    setFolded({ notifications, isLive });
    setFeed((current) => updateToastFeed(current, notifications, isLive));
  }

  const dismiss = useCallback((id: string) => setFeed((current) => dismissToast(current, id)), []);

  if (feed.toasts.length === 0) {
    return null;
  }

  return (
    <ToastSlot name="discord">
      {feed.toasts.map((n, i) => (
        <MessageToast key={n.id} notification={n} isCompact={i > 0} onDismiss={dismiss} />
      ))}
    </ToastSlot>
  );
}
