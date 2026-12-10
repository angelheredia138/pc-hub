import { useEffect, useState } from "react";
import { Phone, PhoneOff, X } from "lucide-react";
import { usePhone } from "../../hooks/usePhone";
import { ApiError } from "../../services/apiError";
import type { PhoneCall } from "../../models/phone";
import { MESSAGES_GREEN, MISSED_CALL_RED, SenderAvatar } from "./SenderAvatar";
import { useSettings } from "../../context/SettingsContext";
import { Bobo } from "../bobo/Bobo";

/**
 * The longest the ring screen stays up. iOS stops ringing well before this, and its end
 * normally closes the screen; this only covers an end that never arrived (the phone went
 * out of range mid-ring).
 */
const MAX_RING_MS = 2 * 60_000;

/**
 * The phone is ringing: full screen, over everything, until it stops (answered or
 * declined anywhere, or the caller gave up). Any app that rings through iOS's call
 * screen shows here: Phone, FaceTime, WhatsApp... Decline and Answer send the phone the
 * same actions a smartwatch does; an answered call takes place on the phone. The X only
 * hides it here, and the phone keeps ringing.
 */
export function PhoneCallOverlay() {
  const { call } = usePhone();
  if (!call) {
    return null;
  }

  // Keyed by call, so a new call starts with fresh buttons and its own timeout.
  return <RingScreen key={call.id} call={call} />;
}

function RingScreen({ call }: { call: PhoneCall }) {
  const { respondToCall, hideCall } = usePhone();
  const { settings } = useSettings();
  const [pending, setPending] = useState<"answer" | "decline" | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const timer = setTimeout(hideCall, MAX_RING_MS);
    return () => clearTimeout(timer);
  }, [hideCall]);

  // The screen closes when the phone reports the ringing stopped, so a successful
  // press stays "pending" until then.
  const respond = async (answer: boolean) => {
    setPending(answer ? "answer" : "decline");
    setError(null);
    try {
      await respondToCall(answer);
    } catch (e) {
      setError(e instanceof ApiError ? e.message : "Couldn't reach the Pi.");
      setPending(null);
    }
  };

  const label = call.appName ? `${call.appName} call` : "Incoming call";

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-labelledby="phone-call-caller"
      className="fixed inset-0 z-50 flex items-center justify-center overflow-hidden bg-black hub-bg"
    >
      <button
        onClick={hideCall}
        className="absolute right-4 top-4 flex h-12 w-12 items-center justify-center rounded-full text-gray-400 transition-colors hover:bg-white/10 hover:text-white focus:outline-none focus:ring-2 focus:ring-accent"
        aria-label="Hide; the phone keeps ringing"
      >
        <X className="h-7 w-7" />
      </button>

      {settings.bobo !== false && <Bobo mood="alert" size={80} className="absolute bottom-5 left-6" />}

      <div className="flex flex-col items-center px-6 text-center">
        <div className="relative mb-5">
          <span className="absolute inset-0 animate-ping rounded-full bg-white/15" aria-hidden="true" />
          <SenderAvatar name={call.caller} photoUrl={call.photoUrl} badge="none" size="xl" />
        </div>

        <p className="mb-1 text-sm font-medium uppercase tracking-[0.2em] text-gray-300">{label}</p>
        <h2 id="phone-call-caller" className="mb-8 max-w-[90vw] truncate text-4xl font-bold text-white">
          {call.caller}
        </h2>

        <div className="flex items-start gap-20">
          {call.declineLabel && (
            <CallButton
              label={call.declineLabel}
              color={MISSED_CALL_RED}
              isPending={pending === "decline"}
              disabled={pending !== null}
              onPress={() => void respond(false)}
            >
              <PhoneOff className="h-9 w-9" />
            </CallButton>
          )}
          {call.answerLabel && (
            <CallButton
              label={call.answerLabel}
              hint="on your phone"
              color={MESSAGES_GREEN}
              isPending={pending === "answer"}
              disabled={pending !== null}
              onPress={() => void respond(true)}
            >
              <Phone className="h-9 w-9" />
            </CallButton>
          )}
        </div>

        {error && <p className="mt-5 text-sm text-amber-300">{error}</p>}
      </div>
    </div>
  );
}

interface CallButtonProps {
  label: string;
  hint?: string;
  color: string;
  isPending: boolean;
  disabled: boolean;
  onPress: () => void;
  children: React.ReactNode;
}

function CallButton({ label, hint, color, isPending, disabled, onPress, children }: CallButtonProps) {
  return (
    <div className="flex flex-col items-center gap-2">
      <button
        onClick={onPress}
        disabled={disabled}
        style={{ backgroundColor: color }}
        className="flex h-20 w-20 items-center justify-center rounded-full text-white shadow-lg transition-transform active:scale-95 disabled:opacity-60 focus:outline-none focus:ring-4 focus:ring-white/40"
        aria-label={hint ? `${label} ${hint}` : label}
      >
        {isPending ? (
          <div className="h-8 w-8 animate-spin rounded-full border-4 border-white/30 border-t-white" />
        ) : (
          children
        )}
      </button>
      <span className="text-sm font-medium text-gray-200">{label}</span>
      {hint && <span className="-mt-1.5 text-xs text-gray-400">{hint}</span>}
    </div>
  );
}
