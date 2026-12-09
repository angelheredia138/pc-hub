import { useCallback, useEffect, useState } from "react";
import { X } from "lucide-react";
import type { PhoneToast as PhoneToastModel } from "../../utils/phoneToasts";
import { phoneToastDuration } from "../../utils/phoneToasts";
import { TOAST_LEAVE_MS } from "../../utils/discordNotifications";
import { MESSAGES_GREEN, MISSED_CALL_RED, SenderAvatar } from "./SenderAvatar";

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
 * away at once. It fades and folds as it leaves, like the Discord toasts.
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
    <div className={`toast-shell ${isLeaving ? "toast-leave" : ""}`}>
      <div className="pb-2">
        <div className="toast-in overflow-hidden rounded-2xl border border-gray-700 bg-black/90 shadow-2xl">
          <div className="flex cursor-pointer gap-3 p-3" onClick={leave}>
            <SenderAvatar name={notification.title} photoUrl={notification.photoUrl} badge={notification.kind} />

            <div className="min-w-0 flex-1">
              <div className="flex items-start gap-2">
                <p className="min-w-0 flex-1 truncate text-base text-white">
                  <span className="font-semibold">{notification.title || notification.appName}</span>
                  {notification.group && (
                    <span className="text-sm text-gray-400">
                      {" · "}
                      {notification.group}
                    </span>
                  )}
                </p>
                <button
                  onClick={(e) => {
                    e.stopPropagation();
                    leave();
                  }}
                  className="-mr-1 -mt-1 flex h-7 w-7 shrink-0 items-center justify-center rounded-full text-gray-400 transition-colors hover:bg-white/10 hover:text-white focus:outline-none focus:ring-2 focus:ring-accent"
                  aria-label={notification.kind === "missedCall" ? "Dismiss missed call" : "Dismiss text"}
                >
                  <X className="h-4 w-4" />
                </button>
              </div>

              {notification.body && (
                <p className="line-clamp-3 whitespace-pre-line wrap-break-word text-sm text-gray-200">
                  {notification.body}
                </p>
              )}
            </div>
          </div>

          <div
            className="toast-countdown h-0.5"
            style={{
              backgroundColor: notification.kind === "missedCall" ? MISSED_CALL_RED : MESSAGES_GREEN,
              animationDuration: `${duration}ms`,
              animationPlayState: isLeaving ? "paused" : "running",
            }}
            aria-hidden="true"
          />
        </div>
      </div>
    </div>
  );
}
