import { useCallback, useEffect, useState } from "react";
import { Mic, RotateCcw, Undo2 } from "lucide-react";
import { usePc } from "../../hooks/usePc";
import type { PcClip } from "../../models/pc";
import {
  CLIP_FAILED_TOAST_MS,
  CLIP_TOAST_MS,
  clipPhase,
  clipToOpen,
  formatClipSize,
  formatClipTime,
  isClipBusy,
} from "../../utils/clips";
import { TOAST_LEAVE_MS } from "../../utils/discordNotifications";
import { ClipThumbnail } from "./ClipThumbnail";
import { ToastCard, ToastSlot, type ToastBar } from "../toasts/ToastStack";

/** The toast on screen: which clip, and a key that's new each time it (re)opens. */
interface OpenToast {
  id: string;
  key: number;
}

/**
 * The clip toast, in the shared stack at the top centre of every screen: it opens when a clip
 * starts saving (or its naming starts again), follows it through "Say a name…",
 * "Listening…" and the save, then shows the thumbnail and name with Retry and Undo, and
 * fades. Doing nothing keeps the name.
 */
export function ClipToasts() {
  const pc = usePc();
  const items = pc.clips?.items ?? null;

  // Which clip to show follows from how the list changed, so it's worked out as the
  // new list arrives (React's "adjust state when a prop changes" pattern).
  const [seen, setSeen] = useState<PcClip[] | null>(items);
  const [toast, setToast] = useState<OpenToast | null>(null);
  if (items !== seen) {
    const open = items ? clipToOpen(seen, items) : null;
    setSeen(items);
    if (open) {
      setToast((current) => ({ id: open, key: (current?.key ?? 0) + 1 }));
    }
  }

  const clear = useCallback(() => setToast(null), []);
  const clip = toast ? items?.find((c) => c.id === toast.id) : undefined;
  if (!toast || !clip) {
    return null;
  }

  return (
    <ToastSlot name="clips">
      <ClipToast
        key={toast.key}
        clip={clip}
        canChange={pc.clips?.isConnected ?? false}
        onRetry={() => void pc.retryClipName(clip.id)}
        onUndo={() => void pc.undoClipName(clip.id)}
        onDismiss={clear}
      />
    </ToastSlot>
  );
}

/** Props for the ClipToast component. */
interface ClipToastProps {
  clip: PcClip;
  /** GamingAutomation is connected, so Retry and Undo can work. */
  canChange: boolean;
  onRetry: () => void;
  onUndo: () => void;
  /** Removes the toast, once it has faded out. */
  onDismiss: () => void;
}

/**
 * One clip's toast, looking like every other popup on the hub ({@link ToastCard}). While naming listens, the bar
 * at the bottom counts down the wait for a name; once the clip is done it counts down to
 * the toast fading. A tap sends it away sooner.
 */
function ClipToast({ clip, canChange, onRetry, onUndo, onDismiss }: ClipToastProps) {
  const phase = clipPhase(clip);
  const busy = isClipBusy(clip);
  const failed = phase === "failed";
  const duration = failed ? CLIP_FAILED_TOAST_MS : CLIP_TOAST_MS;
  const [leaving, setLeaving] = useState(false);
  const leave = useCallback(() => setLeaving(true), []);

  // Each settled look (named, undone...) gets the full time again.
  const settled = `${phase}|${clip.name ?? ""}`;
  useEffect(() => {
    if (leaving) {
      const timer = setTimeout(onDismiss, TOAST_LEAVE_MS);
      return () => clearTimeout(timer);
    }

    if (busy) {
      return;
    }

    const timer = setTimeout(leave, duration);
    return () => clearTimeout(timer);
  }, [leaving, busy, duration, settled, leave, onDismiss]);

  const now = new Date();
  const time = formatClipTime(clip.savedAt, now);
  let title: string;
  let detail: string;
  switch (phase) {
    case "listening":
      title = "Say a name…";
      detail = clip.game ? `${clip.game} clip saving` : "Clip saving";
      break;
    case "talking":
      title = "Listening…";
      detail = "Pause when you're done";
      break;
    case "transcribing":
      title = "Naming…";
      detail = clip.game ?? "Clip";
      break;
    case "saving":
      title = clip.name ? `Heard: ${clip.name}` : "Clip saving…";
      detail = "Saving…";
      break;
    case "failed":
      title = "Clip didn't save";
      detail = time;
      break;
    default:
      title = clip.name ? `Heard: ${clip.name}` : "Clip saved";
      detail = [time, formatClipSize(clip.bytes)].filter(Boolean).join(" · ");
  }

  const isNaming = phase === "listening" || phase === "talking" || phase === "transcribing";
  const showActions = !busy && !failed && canChange;

  let bar: ToastBar | null = null;
  if (phase === "listening" && clip.listenMs) {
    bar = { durationMs: clip.listenMs, className: "bg-accent", resetKey: "listening" };
  } else if (!busy) {
    bar = { durationMs: duration, className: failed ? "bg-red-500" : "bg-accent", resetKey: settled };
  }

  return (
    <ToastCard
      leading={
        isNaming ? (
          <div
            className={`flex h-[63px] w-28 shrink-0 items-center justify-center rounded-lg bg-accent/20 ${
              phase === "talking" ? "animate-pulse" : ""
            }`}
          >
            <Mic className="h-6 w-6 text-accent-light" aria-hidden />
          </div>
        ) : (
          <ClipThumbnail url={clip.thumbnailUrl} className="h-[63px] w-28" isPending={phase === "saving"} />
        )
      }
      title={title}
      titleClassName={failed ? "text-red-300" : "text-white"}
      borderClassName={failed ? "border-red-500/60" : "border-gray-700"}
      dismissLabel="Dismiss clip"
      isLeaving={leaving}
      onLeave={leave}
      bar={bar}
    >
      <p className="truncate text-sm text-gray-200">{detail}</p>

      {showActions && (
        <div className="mt-2 flex gap-2">
          <ToastButton icon={RotateCcw} label={clip.name ? "Retry" : "Name it"} onClick={onRetry} />
          {clip.name && <ToastButton icon={Undo2} label="Undo" onClick={onUndo} />}
        </div>
      )}
    </ToastCard>
  );
}

/** A small action on the toast; it never sends the toast away itself. */
function ToastButton({ icon: Icon, label, onClick }: { icon: typeof Undo2; label: string; onClick: () => void }) {
  return (
    <button
      onClick={(e) => {
        e.stopPropagation();
        onClick();
      }}
      className="flex h-8 items-center gap-1.5 rounded-full bg-white/10 px-3 text-xs font-semibold text-white transition-colors active:bg-white/20 focus:outline-none focus:ring-2 focus:ring-accent"
    >
      <Icon className="h-3.5 w-3.5" aria-hidden />
      {label}
    </button>
  );
}
