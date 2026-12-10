import { useState, type ReactNode } from "react";
import { Mic, RotateCcw, Star, Undo2, X } from "lucide-react";
import { usePc } from "../../hooks/usePc";
import type { PcClip } from "../../models/pc";
import { clipDetails, clipPhase, clipTitle, isClipBusy } from "../../utils/clips";
import { ClipThumbnail } from "./ClipThumbnail";

/** Props for the ClipsSheet component. */
interface ClipsSheetProps {
  onClose: () => void;
}

/**
 * The Clips panel, over the home screen, opened by the Clips tile: GamingAutomation's
 * newest clips with a thumbnail, name (or time), game and size, a star (into the
 * Starred folder), Retry and Undo. Tapping outside closes it.
 */
export function ClipsSheet({ onClose }: ClipsSheetProps) {
  const pc = usePc();
  const clips = pc.clips;
  const canChange = clips?.isConnected ?? false;

  let status: string | null = pc.status;
  if (!status && !clips) {
    status = "Not set up on the PC";
  } else if (!status && !canChange) {
    status = "GamingAutomation isn't running";
  }

  return (
    <div
      className="absolute inset-0 z-40 flex items-center justify-center bg-black/70 p-4"
      onClick={onClose}
      role="dialog"
      aria-modal="true"
      aria-label="Clips"
    >
      <div
        className="flex h-full w-full max-w-3xl flex-col rounded-2xl bg-gray-900 p-5 pt-3 ring-1 ring-white/10"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="mb-2 flex items-center justify-between gap-3">
          <div className="flex items-baseline gap-3">
            <h2 className="text-lg font-semibold text-white">Clips</h2>
            {status && <span className="text-sm text-amber-300">{status}</span>}
          </div>
          <button
            onClick={onClose}
            className="-mr-2 rounded-full p-3 text-gray-400 hover:text-white focus:outline-none focus:ring-2 focus:ring-accent"
            aria-label="Close"
          >
            <X className="h-6 w-6" />
          </button>
        </div>

        {clips && clips.items.length > 0 ? (
          <ul className="no-scrollbar flex min-h-0 flex-1 flex-col gap-2 overflow-y-auto overscroll-contain">
            {clips.items.map((clip) => (
              <ClipRow
                key={clip.id}
                clip={clip}
                canChange={canChange}
                onStar={() => pc.starClip(clip.id, !clip.isStarred)}
                onRetry={() => pc.retryClipName(clip.id)}
                onUndo={() => pc.undoClipName(clip.id)}
              />
            ))}
          </ul>
        ) : (
          <p className="flex flex-1 items-center justify-center text-center text-sm text-gray-400">
            No clips yet. Save a replay in OBS and it shows up here.
          </p>
        )}
      </div>
    </div>
  );
}

/** Props for the ClipRow component. */
interface ClipRowProps {
  clip: PcClip;
  canChange: boolean;
  onStar: () => Promise<void>;
  onRetry: () => Promise<void>;
  onUndo: () => Promise<void>;
}

/** The phase, in words, while something is happening to the clip. */
const PHASE_TEXT: Partial<Record<ReturnType<typeof clipPhase>, string>> = {
  listening: "Say a name…",
  talking: "Listening…",
  transcribing: "Naming…",
  saving: "Saving…",
  failed: "Didn't save",
};

/** One clip: thumbnail, name and details, then star, Retry and Undo. */
function ClipRow({ clip, canChange, onStar, onRetry, onUndo }: ClipRowProps) {
  // Which button is waiting on the PC; the state shows the result.
  const [pending, setPending] = useState<"star" | "retry" | "undo" | null>(null);
  const phase = clipPhase(clip);
  const busy = isClipBusy(clip);
  const enabled = canChange && !busy && phase !== "failed" && pending === null;
  const phaseText = PHASE_TEXT[phase];
  const now = new Date();

  const press = (which: "star" | "retry" | "undo", action: () => Promise<void>) => {
    setPending(which);
    void action().finally(() => setPending(null));
  };

  return (
    <li className="flex items-center gap-3 rounded-xl bg-white/[0.07] p-2 pr-2.5 ring-1 ring-white/10">
      <ClipThumbnail url={clip.thumbnailUrl} className="h-[63px] w-28" isPending={clip.save === "saving"} />

      <div className="min-w-0 flex-1">
        <p className={`truncate text-sm font-semibold ${clip.name ? "text-white" : "text-gray-300"}`}>{clipTitle(clip, now)}</p>
        <p className="truncate text-xs text-gray-400">{clipDetails(clip, now)}</p>
        {phaseText && (
          <p className={`flex items-center gap-1 text-xs ${phase === "failed" ? "text-red-300" : "text-accent-light"}`}>
            {busy && phase !== "saving" && <Mic className="h-3 w-3" aria-hidden />}
            {phaseText}
          </p>
        )}
      </div>

      <RowButton
        label={clip.isStarred ? "Unstar" : "Star"}
        isPressed={clip.isStarred}
        isBusy={pending === "star"}
        disabled={!enabled}
        onClick={() => press("star", onStar)}
      >
        <Star className={`h-5 w-5 ${clip.isStarred ? "fill-yellow-400 text-yellow-400" : ""}`} />
      </RowButton>
      <RowButton
        label={clip.name ? "Retry the name" : "Name it"}
        isBusy={pending === "retry"}
        disabled={!enabled}
        onClick={() => press("retry", onRetry)}
      >
        <RotateCcw className="h-5 w-5" />
      </RowButton>
      <RowButton
        label="Undo the name"
        isBusy={pending === "undo"}
        disabled={!enabled || !clip.name}
        onClick={() => press("undo", onUndo)}
      >
        <Undo2 className="h-5 w-5" />
      </RowButton>
    </li>
  );
}

/** Props for the RowButton component. */
interface RowButtonProps {
  label: string;
  isPressed?: boolean;
  isBusy: boolean;
  disabled: boolean;
  onClick: () => void;
  children: ReactNode;
}

/** A round, finger-sized button on a clip row. */
function RowButton({ label, isPressed, isBusy, disabled, onClick, children }: RowButtonProps) {
  return (
    <button
      onClick={onClick}
      disabled={disabled}
      aria-label={label}
      aria-pressed={isPressed}
      className={`flex h-11 w-11 shrink-0 items-center justify-center rounded-full bg-white/10 text-white transition-colors active:bg-white/20 disabled:opacity-30 focus:outline-none focus:ring-2 focus:ring-accent ${
        isBusy ? "animate-pulse" : ""
      }`}
    >
      {children}
    </button>
  );
}
