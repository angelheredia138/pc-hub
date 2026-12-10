import { useState } from "react";
import { BellOff, Phone } from "lucide-react";
import type { DiscordIncomingCall } from "../../models/discord";
import { incomingCallLabel } from "../../utils/discordCall";
import { AnimatedBackground } from "../playback/AnimatedBackground";
import { DiscordAvatar } from "./DiscordAvatar";
import { useSettings } from "../../context/SettingsContext";
import { Bobo } from "../bobo/Bobo";

/** Props for the IncomingCallOverlay component. */
export interface IncomingCallOverlayProps {
  /** The ringing call. */
  call: DiscordIncomingCall;
  /** Whether commands can be sent right now. */
  isLive: boolean;
  /** Joins the call. */
  onAnswer: (channelId: string) => Promise<void>;
  /**
   * Ignores the ring: the Pi stops showing it and the PC goes quiet. Discord gives apps
   * no real decline, so the caller still hears it ringing.
   */
  onIgnore: (channelId: string) => Promise<void>;
}

/**
 * Full-screen incoming-call screen: the one interaction allowed to interrupt playback.
 * A group ring says which group, so it doesn't read as the caller ringing 1:1.
 * Uses the playback page's blurred background treatment, with the caller's avatar as
 * the image, so it reads as part of the same design. It disappears on its own when the
 * backend clears the ring — answered, caller hung up, ignored, or timed out.
 */
export function IncomingCallOverlay({ call, isLive, onAnswer, onIgnore }: IncomingCallOverlayProps) {
  const [pending, setPending] = useState<"answer" | "ignore" | null>(null);
  const { settings } = useSettings();
  const disabled = !isLive || pending !== null;

  const handle = async (action: "answer" | "ignore") => {
    setPending(action);
    try {
      await (action === "answer" ? onAnswer(call.channelId) : onIgnore(call.channelId));
    } finally {
      setPending(null);
    }
  };

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-labelledby="discord-incoming-caller"
      className="fixed inset-0 z-50 flex items-center justify-center overflow-hidden bg-black"
    >
      <AnimatedBackground imageUrl={call.caller.avatarUrl} swipeDirection="none" />
      <div className="pointer-events-none absolute inset-0 z-10 bg-black/60" />

      {settings.bobo !== false && <Bobo mood="alert" size={80} className="absolute bottom-5 left-6 z-20" />}

      <div className="relative z-20 flex flex-col items-center px-6 text-center">
        <div className="relative mb-8">
          <span className="absolute inset-0 animate-ping rounded-full bg-spotify-green/30" aria-hidden="true" />
          <DiscordAvatar user={call.caller} sizeClassName="h-32 w-32 sm:h-40 sm:w-40 text-5xl" />
        </div>

        <p className="mb-2 max-w-[90vw] truncate text-sm font-medium uppercase tracking-[0.2em] text-gray-300">
          {incomingCallLabel(call)}
        </p>
        <h2 id="discord-incoming-caller" className="mb-12 text-4xl font-bold text-white sm:text-5xl">
          {call.caller.displayName}
        </h2>

        <div className="flex items-start gap-16 sm:gap-24">
          <div className="flex flex-col items-center gap-3">
            <button
              onClick={() => void handle("ignore")}
              disabled={disabled}
              className="flex h-20 w-20 items-center justify-center rounded-full bg-gray-700 text-white shadow-lg transition-transform hover:bg-gray-600 active:scale-95 disabled:opacity-50 focus:outline-none focus:ring-4 focus:ring-gray-400/60"
              aria-label={`Ignore call from ${call.caller.displayName} and silence the PC`}
            >
              <BellOff className="h-9 w-9" />
            </button>
            <span className="text-sm text-gray-300">Ignore</span>
          </div>

          <div className="flex flex-col items-center gap-3">
            <button
              onClick={() => void handle("answer")}
              disabled={disabled}
              autoFocus
              className="flex h-20 w-20 items-center justify-center rounded-full bg-spotify-green text-black shadow-lg transition-transform hover:bg-spotify-green-hover active:scale-95 disabled:opacity-50 focus:outline-none focus:ring-4 focus:ring-green-300/60"
              aria-label={`Answer call from ${call.caller.displayName}`}
            >
              {pending === "answer" ? (
                <div className="h-8 w-8 animate-spin rounded-full border-4 border-black/30 border-t-black" />
              ) : (
                <Phone className="h-9 w-9" />
              )}
            </button>
            <span className="text-sm text-gray-300">Answer</span>
          </div>
        </div>

        {!isLive && <p className="mt-8 text-sm text-amber-300">Waiting for the PC…</p>}
      </div>
    </div>
  );
}
