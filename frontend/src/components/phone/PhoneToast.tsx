import { useCallback, useEffect, useState } from "react";
import type { PhoneToast as PhoneToastModel } from "../../utils/phoneToasts";
import { phoneToastDuration } from "../../utils/phoneToasts";
import { TOAST_LEAVE_MS } from "../../utils/discordNotifications";
import { MESSAGES_GREEN, MISSED_CALL_RED, SenderAvatar } from "./SenderAvatar";
import { ToastCard } from "../toasts/ToastStack";

/** Props for the PhoneToast component. */
interface PhoneToastProps {
  toast: PhoneToastModel;
  /** The screen was tapped somewhere else: leave now. */
  tappedAway?: boolean;
  /** Removes the popup, once it has finished leaving. */
  onRemove: (id: number) => void;
}

/**
 * One text (or missed call) from the phone: who sent it, the group chat it went to (if
 * any), and what it says. A thin bar counts down to it
 * going away; tapping it (or anywhere else) sends it away sooner, and reading the text on the phone sends it
 * away at once. It looks like every other popup on the hub ({@link ToastCard}).
 */
export function PhoneToast({ toast, tappedAway = false, onRemove }: PhoneToastProps) {
  const { notification, dismissedByPhone } = toast;
  const duration = phoneToastDuration(notification.body);

  const [leaving, setLeaving] = useState(false);
  const leave = useCallback(() => setLeaving(true), []);
  const isLeaving = leaving || dismissedByPhone || tappedAway;

  useEffect(() => {
    if (isLeaving) {
      const timer = setTimeout(() => onRemove(notification.id), TOAST_LEAVE_MS);
      return () => clearTimeout(timer);
    }

    const timer = setTimeout(leave, duration);
    return () => clearTimeout(timer);
  }, [notification.id, duration, isLeaving, leave, onRemove]);

  return (
    <ToastCard
      leading={<SenderAvatar name={notification.title} photoUrl={notification.photoUrl} badge={notification.kind} />}
      title={
        <>
          {notification.title || notification.appName}
          {notification.group && (
            <span className="text-sm font-normal text-gray-400">
              {" · "}
              {notification.group}
            </span>
          )}
        </>
      }
      dismissLabel={notification.kind === "missedCall" ? "Dismiss missed call" : "Dismiss text"}
      isLeaving={isLeaving}
      onLeave={leave}
      bar={{ durationMs: duration, color: notification.kind === "missedCall" ? MISSED_CALL_RED : MESSAGES_GREEN }}
    >
      {notification.body && (
        <p className="line-clamp-3 whitespace-pre-line wrap-break-word text-sm text-gray-200">{notification.body}</p>
      )}
    </ToastCard>
  );
}
