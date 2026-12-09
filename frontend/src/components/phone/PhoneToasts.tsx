import { useEffect, useRef, useState } from "react";
import { usePhone } from "../../hooks/usePhone";
import type { PhoneToast as PhoneToastModel } from "../../utils/phoneToasts";
import { PhoneToast } from "./PhoneToast";

/** Keyed by arrival too: when the phone updates a notification, its popup starts over. */
const toastKey = (t: PhoneToastModel) => `${t.notification.id}:${t.notification.receivedAt}`;

/**
 * Texts from the paired iPhone, as popups at the top centre of every screen, newest
 * first. A tap anywhere outside them sends the ones showing away (the tap still reaches
 * whatever it landed on). Rendered once for the whole app; the stream behind them is
 * open only while logged in.
 */
export function PhoneToasts() {
  const { toasts, removeToast } = usePhone();
  const stack = useRef<HTMLDivElement>(null);
  const [tappedAway, setTappedAway] = useState<ReadonlySet<string>>(new Set());

  // A tap elsewhere sends away the popups showing at that moment; ones arriving later stay.
  useEffect(() => {
    if (toasts.length === 0) return;
    const showing = toasts.map(toastKey);

    const onPointerDown = (e: PointerEvent) => {
      if (stack.current?.contains(e.target as Node)) return;
      setTappedAway(new Set(showing));
    };
    window.addEventListener("pointerdown", onPointerDown, true);
    return () => window.removeEventListener("pointerdown", onPointerDown, true);
  }, [toasts]);

  if (toasts.length === 0) {
    return null;
  }

  return (
    <div
      className="pointer-events-none fixed left-1/2 top-4 z-40 w-104 max-w-[calc(100vw-2rem)] -translate-x-1/2"
      aria-live="polite"
    >
      <div ref={stack} className="pointer-events-auto flex flex-col">
        {/* Keyed by arrival too: when the phone updates a notification (more texts in
            the same conversation), its popup starts over rather than inheriting a
            half-run countdown or a leave already in progress. */}
        {toasts.map((t) => (
          <PhoneToast
            key={toastKey(t)}
            toast={t}
            tappedAway={tappedAway.has(toastKey(t))}
            onRemove={removeToast}
          />
        ))}
      </div>
    </div>
  );
}
