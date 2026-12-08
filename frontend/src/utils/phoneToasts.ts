import type { PhoneEvent, PhoneNotification } from "../models/phone";

/** Most popups on screen at once; older ones are dropped. */
export const MAX_PHONE_TOASTS = 3;

/** How long a popup stays: long enough to read, longer for longer texts. */
const MIN_DURATION_MS = 7_000;
const MAX_DURATION_MS = 15_000;
const MS_PER_CHARACTER = 45;

/** One popup on screen. */
export interface PhoneToast {
  notification: PhoneNotification;
  /** The phone dismissed it (read or cleared there), so it should leave now. */
  dismissedByPhone: boolean;
}

/**
 * Folds a stream event into the popups on screen, newest first.
 *
 * - A shown notification goes on top. One with an id already on screen replaces it in
 *   place, since iOS reuses a conversation's notification as more texts arrive.
 * - A dismissal marks its popup to leave, so it animates out rather than vanishing.
 * - The missed-texts list and the ringing call are not popups, so they change nothing here.
 */
export function applyPhoneEvent(toasts: PhoneToast[], event: PhoneEvent): PhoneToast[] {
  if (event.type === "missed" || event.type === "call") {
    return toasts;
  }

  if (event.type === "show") {
    const fresh: PhoneToast = { notification: event.notification, dismissedByPhone: false };
    const others = toasts.filter((t) => t.notification.id !== event.notification.id);
    return [fresh, ...others].slice(0, MAX_PHONE_TOASTS);
  }

  if (!toasts.some((t) => t.notification.id === event.id && !t.dismissedByPhone)) {
    return toasts;
  }

  return toasts.map((t) =>
    t.notification.id === event.id ? { ...t, dismissedByPhone: true } : t,
  );
}

/** Removes a popup once it has finished leaving. */
export function removePhoneToast(toasts: PhoneToast[], id: number): PhoneToast[] {
  return toasts.filter((t) => t.notification.id !== id);
}

/** How long a popup with this text stays on screen. */
export function phoneToastDuration(body: string): number {
  return Math.min(
    MAX_DURATION_MS,
    Math.max(MIN_DURATION_MS, MIN_DURATION_MS + body.length * MS_PER_CHARACTER),
  );
}
