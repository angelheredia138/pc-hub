import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from "react";
import * as phoneService from "../services/phoneService";
import { useAuth } from "../hooks/useAuth";
import type { MissedText, PhoneCall } from "../models/phone";
import { applyPhoneEvent, removePhoneToast, type PhoneToast } from "../utils/phoneToasts";

/** The phone's state for every screen: popups, texts still unread, a ringing call, and its battery. */
interface PhoneContextValue {
  /** Popups on screen, newest first. */
  toasts: PhoneToast[];
  /** Removes a popup once it has finished leaving. */
  removeToast: (id: number) => void;
  /** Texts the Pi showed that are still unread on the phone, oldest first. */
  missed: MissedText[];
  /** Empties the Pi's list (the texts stay unread on the phone). */
  clearMissed: () => Promise<void>;
  /** The call ringing on the phone now, unless it was hidden here; null otherwise. */
  call: PhoneCall | null;
  /** Answers (true) or declines (false) the ringing call on the phone. Rejects with why it failed. */
  respondToCall: (answer: boolean) => Promise<void>;
  /** Stops showing the ringing call here; the phone keeps ringing. */
  hideCall: () => void;
  /** The phone's battery level in percent; null when no phone is connected or it's unknown. */
  battery: number | null;
}

const PhoneContext = createContext<PhoneContextValue | null>(null);

/**
 * Provides the phone event stream to the whole app: one socket for the popups and the
 * missed-texts badge. Opened while logged in (the stream needs the session).
 */
export function PhoneProvider({ children }: { children: ReactNode }) {
  const { isAuthenticated } = useAuth();
  const [toasts, setToasts] = useState<PhoneToast[]>([]);
  const [missed, setMissed] = useState<MissedText[]>([]);
  const [ringing, setRinging] = useState<PhoneCall | null>(null);
  const [hiddenCallId, setHiddenCallId] = useState<number | null>(null);
  const [battery, setBattery] = useState<number | null>(null);

  useEffect(() => {
    if (!isAuthenticated) {
      return;
    }

    const disconnect = phoneService.connectPhoneEvents((event) => {
      if (event.type === "missed") {
        setMissed(event.missed);
      } else if (event.type === "call") {
        setRinging(event.call ?? null);
      } else if (event.type === "battery") {
        setBattery(event.percentage ?? null);
      } else {
        setToasts((current) => applyPhoneEvent(current, event));
      }
    });

    // Logged out: nothing private stays on screen.
    return () => {
      disconnect();
      setToasts([]);
      setMissed([]);
      setRinging(null);
      setBattery(null);
    };
  }, [isAuthenticated]);

  const removeToast = useCallback(
    (id: number) => setToasts((current) => removePhoneToast(current, id)),
    [],
  );

  const clearMissed = useCallback(async () => {
    // Empty at once; the stream confirms. Put it back if the Pi refused.
    const before = missed;
    setMissed([]);
    try {
      await phoneService.clearMissed();
    } catch {
      setMissed(before);
    }
  }, [missed]);

  const respondToCall = useCallback(
    async (answer: boolean) => {
      if (ringing) {
        await phoneService.respondToCall(ringing.id, answer);
      }
    },
    [ringing],
  );

  const hideCall = useCallback(() => setHiddenCallId(ringing?.id ?? null), [ringing]);

  const call = ringing && ringing.id !== hiddenCallId ? ringing : null;

  return (
    <PhoneContext.Provider value={{ toasts, removeToast, missed, clearMissed, call, respondToCall, hideCall, battery }}>
      {children}
    </PhoneContext.Provider>
  );
}

/** The phone's popups and missed texts. */
// eslint-disable-next-line react-refresh/only-export-components
export function usePhone(): PhoneContextValue {
  const context = useContext(PhoneContext);
  if (!context) {
    throw new Error("usePhone must be used within a PhoneProvider");
  }
  return context;
}
