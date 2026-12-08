import type { DiscordState } from "../models/discord";

/**
 * Discord UI state.
 *
 * `server` is the last state the backend pushed and is only ever replaced whole, by a
 * push. Commands never write it — their effect arrives as the next push — so a slow
 * command response cannot overwrite fresher state (audit P1-8).
 */
export interface DiscordUiState {
  /** The last pushed state, or null before the first push. */
  server: DiscordState | null;
  /** Whether the event stream is currently open. */
  isSocketOpen: boolean;
  /** A command failure worth showing, or null. */
  error: string | null;
}

/** Discriminated union action type tags for the Discord reducer. */
export const DiscordActionType = {
  StateReceived: "DISCORD_STATE_RECEIVED",
  SocketChanged: "DISCORD_SOCKET_CHANGED",
  SetError: "DISCORD_SET_ERROR",
  ClearError: "DISCORD_CLEAR_ERROR",
  Reset: "DISCORD_RESET",
} as const;

/** Actions that can be dispatched to update Discord state. */
export type DiscordAction =
  | { type: typeof DiscordActionType.StateReceived; state: DiscordState }
  | { type: typeof DiscordActionType.SocketChanged; isOpen: boolean }
  | { type: typeof DiscordActionType.SetError; error: string }
  | { type: typeof DiscordActionType.ClearError }
  | { type: typeof DiscordActionType.Reset };

/** The state before anything has been received. */
export const initialDiscordState: DiscordUiState = {
  server: null,
  isSocketOpen: false,
  error: null,
};

/**
 * Reducer for Discord UI state.
 */
export function discordReducer(state: DiscordUiState, action: DiscordAction): DiscordUiState {
  switch (action.type) {
    case DiscordActionType.StateReceived:
      return { ...state, server: action.state };

    case DiscordActionType.SocketChanged:
      // The last state is kept while the socket is down; the view marks it stale.
      return { ...state, isSocketOpen: action.isOpen };

    case DiscordActionType.SetError:
      return { ...state, error: action.error };

    case DiscordActionType.ClearError:
      return { ...state, error: null };

    case DiscordActionType.Reset:
      return initialDiscordState;

    default:
      return state;
  }
}

/** How a status line should look. */
export type DiscordStatusTone = "info" | "warning" | "error";

/** A status line describing why Discord is not live. */
export interface DiscordStatusLine {
  tone: DiscordStatusTone;
  message: string;
  /** Whether this is a transient state worth a spinner rather than an alert. */
  isPending: boolean;
}

/** What the components render from. */
export interface DiscordView {
  /** The last known state, or null before the first push. */
  state: DiscordState | null;
  /** Discord control is switched off on the Pi: render nothing. */
  isDisabled: boolean;
  /**
   * Whether state is last-known rather than live: the agent or the event stream is
   * down. Stale state is shown greyed, never as live.
   */
  isStale: boolean;
  /** Whether commands can be sent: live, and Discord is ready. */
  isLive: boolean;
  /** Why Discord is not live, or null when it is. */
  status: DiscordStatusLine | null;
}

/**
 * Describes the agent and Discord state for the status line. Each failure gets its own
 * message because each has a different fix — the audit's lesson that "unknown" is fine
 * to show but "confidently wrong" is not.
 */
export function describeStatus(state: DiscordState | null, isSocketOpen: boolean): DiscordStatusLine | null {
  if (!isSocketOpen) {
    return state
      ? { tone: "warning", message: "Reconnecting to the Pi…", isPending: true }
      : null;
  }

  if (!state) {
    return null;
  }

  switch (state.agent.link) {
    case "disabled":
      return null;
    case "offline":
      return { tone: "warning", message: "Discord agent isn't running on the PC", isPending: false };
    case "lost":
      return { tone: "warning", message: "PC unreachable — asleep or off?", isPending: true };
  }

  switch (state.agent.discord) {
    case "ready":
      return state.isStale
        ? { tone: "info", message: "Syncing with Discord…", isPending: true }
        : null;
    case "notRunning":
      return { tone: "warning", message: "Discord isn't open on the PC", isPending: false };
    case "needsAuthorization":
      return { tone: "error", message: "Re-authorize Discord on the PC (DiscordAgent --authorize)", isPending: false };
    case "scopeRevoked":
      return { tone: "error", message: "Discord withdrew the agent's permission", isPending: false };
    case "connecting":
    case "unknown":
      return { tone: "info", message: "Connecting to Discord…", isPending: true };
  }
}

/** Discord's health at a glance, for the home screen's status dot. */
export type DiscordHealth = "good" | "pending" | "warning" | "error" | "off";

/**
 * Folds the status line into one dot colour: green when live, amber while connecting or
 * when Discord needs opening, red when it needs re-authorizing, grey when the PC (or its
 * agent) is off, which is expected rather than a fault. Null before the first push and
 * when Discord control is switched off: no dot at all.
 */
export function discordHealth(state: DiscordState | null, status: DiscordStatusLine | null): DiscordHealth | null {
  if (!state || state.agent.link === "disabled") {
    return null;
  }

  if (state.agent.link === "offline" || state.agent.link === "lost") {
    return "off";
  }

  if (!status) {
    return "good";
  }

  if (status.tone === "error") {
    return "error";
  }

  return status.isPending ? "pending" : "warning";
}

/**
 * Derives what the components render from the reducer state.
 */
export function selectDiscordView(state: DiscordUiState): DiscordView {
  const server = state.server;
  const isDisabled = server?.agent.link === "disabled";
  const isStale = !state.isSocketOpen || !server || server.isStale;

  return {
    state: server,
    isDisabled,
    isStale,
    isLive: !isStale && !isDisabled && server?.agent.discord === "ready",
    status: isDisabled ? null : describeStatus(server, state.isSocketOpen),
  };
}

/** A readable label for the voice connection state, or null when there is nothing to say. */
export function describeConnection(state: DiscordState["connectionState"]): string | null {
  switch (state) {
    case "voiceConnected":
      return null;
    case "awaitingEndpoint":
    case "authenticating":
    case "connecting":
    case "connected":
    case "iceChecking":
    case "voiceConnecting":
      return "Connecting…";
    case "voiceDisconnected":
      return "Reconnecting…";
    case "noRoute":
      return "No route to Discord";
    case "disconnected":
    case "unknown":
      return null;
  }
}
