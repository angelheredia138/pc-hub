import type { PcAudioSession, PcDisplayMode, PcEventMessage, PcState } from "../models/pc";
import { openReconnectingSocket, socketUrl } from "./reconnectingSocket";
import { toApiError } from "./apiError";

// Falls back to same-origin (empty string) when not set — used in production
// where the backend serves the frontend as static files.
const API_BASE = import.meta.env.VITE_API_BASE_URL ?? "";

/**
 * Sends a PC command. Commands return 204 No Content: their effect arrives over the
 * event stream, never from the response.
 */
async function command(
  path: string,
  method: "POST" | "PUT",
  failureMessage: string,
  body?: unknown,
): Promise<void> {
  const response = await fetch(`${API_BASE}${path}`, {
    method,
    credentials: "include",
    headers: body === undefined ? undefined : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : JSON.stringify(body),
  });

  if (!response.ok) {
    throw await toApiError(response, failureMessage);
  }
}

/** Sets the PC's master volume (0–100). */
export function setVolume(volume: number): Promise<void> {
  return command(`/api/pc/audio/volume?value=${Math.round(volume)}`, "PUT", "Failed to change the PC's volume");
}

/** Mutes or unmutes the PC. */
export function setMute(mute: boolean): Promise<void> {
  return command(`/api/pc/audio/mute?value=${mute}`, "PUT", "Failed to change the PC's mute");
}

/** Makes an output the PC's default. */
export function setOutput(deviceId: string): Promise<void> {
  return command("/api/pc/audio/output", "PUT", "Failed to switch output", { deviceId });
}

/** Lists the apps on the PC's default output. */
export async function getSessions(): Promise<PcAudioSession[]> {
  const response = await fetch(`${API_BASE}/api/pc/audio/sessions`, { credentials: "include" });
  if (!response.ok) {
    throw await toApiError(response, "Failed to list the PC's apps");
  }

  return (await response.json()) as PcAudioSession[];
}

/** Sets one app's volume (0–100). */
export function setSessionVolume(sessionId: string, volume: number): Promise<void> {
  return command(
    `/api/pc/audio/sessions/${encodeURIComponent(sessionId)}/volume?value=${Math.round(volume)}`,
    "PUT",
    "Failed to change the app's volume",
  );
}

/** Mutes or unmutes one app. */
export function setSessionMute(sessionId: string, mute: boolean): Promise<void> {
  return command(
    `/api/pc/audio/sessions/${encodeURIComponent(sessionId)}/mute?value=${mute}`,
    "PUT",
    "Failed to change the app's mute",
  );
}

/** Toggles play and pause on what's playing on the PC. */
export function playPause(): Promise<void> {
  return command("/api/pc/media/play-pause", "POST", "Failed to play or pause");
}

/** Skips forward on what's playing on the PC. */
export function next(): Promise<void> {
  return command("/api/pc/media/next", "POST", "Failed to skip");
}

/** Skips back on what's playing on the PC. */
export function previous(): Promise<void> {
  return command("/api/pc/media/previous", "POST", "Failed to go back");
}

/** Turns the PC on (Wake-on-LAN, sent by the Pi). */
export function wake(): Promise<void> {
  return command("/api/pc/power/wake", "POST", "Failed to turn the PC on");
}

/** Locks the PC. */
export function lock(): Promise<void> {
  return command("/api/pc/power/lock", "POST", "Failed to lock the PC");
}

/** Restarts the PC. */
export function restart(): Promise<void> {
  return command("/api/pc/power/restart", "POST", "Failed to restart the PC");
}

/** Shuts the PC down. */
export function shutDown(): Promise<void> {
  return command("/api/pc/power/shutdown", "POST", "Failed to shut the PC down");
}

/** Shuts the PC down if it's on, then powers the Pi off. */
export function goodnight(): Promise<void> {
  return command("/api/pc/power/goodnight", "POST", "Failed to say goodnight");
}

/** Shows both monitors, or the main one only. */
export function setDisplayMode(mode: PcDisplayMode): Promise<void> {
  return command("/api/pc/display/mode", "PUT", "Failed to change the screens", { mode });
}

/** Stars a clip (GamingAutomation moves it into its Starred folder), or unstars it. */
export function starClip(clipId: string, starred: boolean): Promise<void> {
  return command(`/api/pc/clips/${encodeURIComponent(clipId)}/star?value=${starred}`, "POST", "Failed to star the clip");
}

/** Renames a clip back to the name OBS gave it. */
export function undoClipName(clipId: string): Promise<void> {
  return command(`/api/pc/clips/${encodeURIComponent(clipId)}/undo-name`, "POST", "Failed to undo the name");
}

/** Listens for a clip's name again. */
export function retryClipName(clipId: string): Promise<void> {
  return command(`/api/pc/clips/${encodeURIComponent(clipId)}/retry-name`, "POST", "Failed to name the clip");
}

/**
 * Opens the stream of how loud the PC's music is (each band 0–100, lowest first, about
 * 30 a second while Spotify plays there) and keeps it open.
 *
 * @returns a function that closes the stream and stops reconnecting.
 */
export function connectLevels(onLevels: (levels: number[]) => void): () => void {
  return openReconnectingSocket<{ type: "state"; state: { levels: number[] } }>(socketUrl("/api/pc/levels"), {
    onMessage: (message) => {
      if (message.type === "state" && Array.isArray(message.state.levels)) {
        onLevels(message.state.levels);
      }
    },
  });
}

/** Callbacks for {@link connectEvents}. */
export interface PcEventHandlers {
  onState: (state: PcState) => void;
  onConnectionChange: (connected: boolean) => void;
}

/**
 * Opens the PC event stream and keeps it open, reconnecting after every close.
 *
 * @returns a function that closes the stream and stops reconnecting.
 */
export function connectEvents(handlers: PcEventHandlers): () => void {
  return openReconnectingSocket<PcEventMessage>(socketUrl("/api/pc/events"), {
    onMessage: (message) => {
      if (message.type === "state") {
        handlers.onState(message.state);
      }
    },
    onConnectionChange: handlers.onConnectionChange,
  });
}
