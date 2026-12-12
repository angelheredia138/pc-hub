import { useCallback, useEffect, useState, useSyncExternalStore } from "react";
import { Mic } from "lucide-react";
import { usePc } from "../../hooks/usePc";
import { useSettings } from "../../context/SettingsContext";
import type { PcBoboMoment } from "../../models/pc";
import { MAX_TOAST_TEXTS, captionContent, isCaptionShown, subscribeCaptions } from "../../utils/boboVoice";
import { TOAST_LEAVE_MS } from "../../utils/discordNotifications";
import { ToastCard, ToastSlot } from "../toasts/ToastStack";
import { Bobo } from "./Bobo";

/**
 * Talking to Bobo where he isn't on screen (another page, or Bobo turned off): the same
 * moment as the caption above him, as a toast in the shared stack. It follows the moment
 * from "Listening…" to his answer and goes when the Pi clears it, or on a tap.
 */
export function BoboToasts() {
  const pc = usePc();
  const captionShown = useSyncExternalStore(subscribeCaptions, isCaptionShown);
  const moment = pc.bobo?.moment ?? null;

  // A tap sends this moment away; a new moment comes back.
  const [dismissed, setDismissed] = useState<string | null>(null);
  const [leaving, setLeaving] = useState(false);
  const [shown, setShown] = useState<PcBoboMoment | null>(null);

  const visible = moment !== null && !captionShown && moment.id !== dismissed;
  if (visible && moment !== shown) {
    setShown(moment);
    if (leaving) setLeaving(false);
  }

  if (!visible && shown && !leaving) setLeaving(true);

  useEffect(() => {
    if (!leaving) return;
    const timer = setTimeout(() => setShown(null), TOAST_LEAVE_MS);
    return () => clearTimeout(timer);
  }, [leaving]);

  const leave = useCallback(() => {
    if (shown) setDismissed(shown.id);
  }, [shown]);

  if (!shown) return null;
  return (
    <ToastSlot name="bobo">
      <BoboToast moment={shown} isLeaving={leaving} onLeave={leave} />
    </ToastSlot>
  );
}

function BoboToast({ moment, isLeaving, onLeave }: { moment: PcBoboMoment; isLeaving: boolean; onLeave: () => void }) {
  const { settings } = useSettings();
  const content = captionContent(moment);
  const texts = moment.phase === "reply" ? (moment.texts ?? []).slice(0, MAX_TOAST_TEXTS) : [];
  const mood = moment.phase === "listening" ? "listening" : moment.phase === "thinking" ? "thinking" : "idle";

  return (
    <ToastCard
      leading={
        <div className="flex h-12 w-12 shrink-0 items-center justify-center">
          {settings.bobo !== false ? (
            <Bobo mood={mood} size={48} />
          ) : (
            <Mic className="h-6 w-6 text-accent-light" aria-hidden />
          )}
        </div>
      }
      title={content.text}
      titleClassName={content.isProblem ? "text-red-300" : "text-white"}
      borderClassName={content.isProblem ? "border-red-500/60" : "border-gray-700"}
      dismissLabel="Dismiss Bobo"
      isLeaving={isLeaving}
      onLeave={onLeave}
      bar={null}
    >
      {content.heard && <p className="truncate text-sm text-gray-400">“{content.heard}”</p>}
      {texts.map((t, i) => (
        <p key={i} className="truncate text-sm text-gray-300">
          <span className="font-semibold text-white">{t.from}:</span> {t.body}
        </p>
      ))}
    </ToastCard>
  );
}
