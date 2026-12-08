import type { PhoneEvent } from "../models/phone";
import { openReconnectingSocket, socketUrl } from "./reconnectingSocket";
import { toApiError } from "./apiError";

const API_BASE = import.meta.env.VITE_API_BASE_URL ?? "";

/**
 * Opens the phone event stream and keeps it open, reconnecting after every close.
 * Popups are never replayed on (re)connect, so a dropped connection never repeats one;
 * the first event is always the current list of missed texts.
 *
 * @returns a function that closes the stream and stops reconnecting.
 */
export function connectPhoneEvents(onEvent: (event: PhoneEvent) => void): () => void {
  return openReconnectingSocket<PhoneEvent>(socketUrl("/api/phone/events"), {
    onMessage: onEvent,
  });
}

/**
 * Empties the Pi's missed-texts list. The texts stay unread on the phone. The new
 * (empty) list arrives over the event stream.
 */
export async function clearMissed(): Promise<void> {
  const response = await fetch(`${API_BASE}/api/phone/missed/clear`, {
    method: "POST",
    credentials: "include",
  });

  if (!response.ok) {
    throw await toApiError(response, "Couldn't clear missed texts.");
  }
}

/**
 * Answers or declines the call ringing on the phone. An answered call takes place on the
 * phone itself. The ringing stops on screen when the phone says so, over the stream.
 */
export async function respondToCall(id: number, answer: boolean): Promise<void> {
  const response = await fetch(`${API_BASE}/api/phone/calls/${id}/${answer ? "answer" : "decline"}`, {
    method: "POST",
    credentials: "include",
  });

  if (!response.ok) {
    throw await toApiError(response, answer ? "Couldn't answer the call." : "Couldn't decline the call.");
  }
}
