import type {
  PcAudio,
  PcAudioOutput,
  PcBobo,
  PcClips,
  PcDisplay,
  PcDisplayMode,
  PcLinkState,
  PcMedia,
  PcPower,
  PcState,
} from "../models/pc";

/**
 * PC UI state. As with Discord, `server` is only ever replaced whole by a push;
 * commands never write it.
 */
export interface PcUiState {
  /** The last pushed state, or null before the first push. */
  server: PcState | null;
  /** Whether the event stream is open. */
  isSocketOpen: boolean;
  /** A command failure worth showing, or null. */
  error: string | null;
}

/** Action type tags for the PC reducer. */
export const PcActionType = {
  StateReceived: "PC_STATE_RECEIVED",
  SocketChanged: "PC_SOCKET_CHANGED",
  SetError: "PC_SET_ERROR",
  ClearError: "PC_CLEAR_ERROR",
  Reset: "PC_RESET",
} as const;

/** Actions that update PC state. */
export type PcAction =
  | { type: typeof PcActionType.StateReceived; state: PcState }
  | { type: typeof PcActionType.SocketChanged; isOpen: boolean }
  | { type: typeof PcActionType.SetError; error: string }
  | { type: typeof PcActionType.ClearError }
  | { type: typeof PcActionType.Reset };

/** The state before anything has been received. */
export const initialPcState: PcUiState = { server: null, isSocketOpen: false, error: null };

/** Reducer for PC UI state. */
export function pcReducer(state: PcUiState, action: PcAction): PcUiState {
  switch (action.type) {
    case PcActionType.StateReceived:
      return { ...state, server: action.state };
    case PcActionType.SocketChanged:
      return { ...state, isSocketOpen: action.isOpen };
    case PcActionType.SetError:
      return { ...state, error: action.error };
    case PcActionType.ClearError:
      return { ...state, error: null };
    case PcActionType.Reset:
      return initialPcState;
    default:
      return state;
  }
}

/** What the components render from. */
export interface PcView {
  /** The PC link is switched off on the Pi. */
  isDisabled: boolean;
  /** Live: the stream is open, the agent connected and its state current. */
  isLive: boolean;
  /** Why the PC isn't live, short enough for a tile; null when it is. */
  status: string | null;
  /** The last known audio, live or not; null if never known. */
  audio: PcAudio | null;
  /** What's playing; only ever set while live. */
  media: PcMedia | null;
  /** The second monitor, last known; null if none is set up. */
  display: PcDisplay | null;
  /** Turning the PC on; null before the first push. */
  power: PcPower | null;
  /** The agent link, or null before the first push. */
  link: PcLinkState | null;
  /** GamingAutomation's clips, last known; null if never known. Nothing is being named unless live. */
  clips: PcClips | null;  /** Talking to Bobo; null with an agent that can't listen. No moment unless live. */
  bobo: PcBobo | null;
}

/**
 * Says why the PC isn't live, in a few words: each cause has a different fix.
 */
export function describePcStatus(state: PcState | null, isSocketOpen: boolean): string | null {
  if (!isSocketOpen) {
    return "Reconnecting…";
  }

  if (!state) {
    return "Connecting…";
  }

  switch (state.agent.link) {
    case "disabled":
      return "Not set up";
    case "offline":
      return "PC agent off";
    case "lost":
      return "PC asleep or off";
    case "connected":
      return state.isStale ? "Syncing…" : null;
  }
}

/** Derives what the components render from the reducer state. */
export function selectPcView(state: PcUiState): PcView {
  const server = state.server;
  const status = describePcStatus(server, state.isSocketOpen);
  const isLive = status === null;

  return {
    isDisabled: server?.agent.link === "disabled",
    isLive,
    status,
    audio: server?.audio ?? null,
    media: isLive ? (server?.media ?? null) : null,
    display: server?.display ?? null,
    power: server?.power ?? null,
    link: state.isSocketOpen ? (server?.agent.link ?? null) : null,
    clips: liveClips(server?.clips ?? null, isLive),
    bobo: server?.bobo ? (isLive ? server.bobo : { ...server.bobo, isListening: false, moment: null }) : null,
  };
}

/**
 * The clips as the kiosk may show them: when the PC isn't live, the list is the last
 * known one, nothing can be changed, and nothing is being named.
 */
export function liveClips(clips: PcClips | null, isLive: boolean): PcClips | null {
  if (!clips || isLive) {
    return clips;
  }

  return {
    isConnected: false,
    items: clips.items.map((c) => (c.naming === null ? c : { ...c, naming: null, listenMs: null })),
  };
}

/** What the Power tile shows. */
export interface PowerTileState {
  /** "on" (live), "waking", "off" (asleep or off), "agentOff" (PC may be on), "unknown". */
  kind: "on" | "waking" | "off" | "agentOff" | "unknown";
  /** The PC's state in a word or two: "On", "Off", "Waking…". */
  label: string;
  /** The tile's second line: the label, plus a hint when a tap does something. */
  detail: string;
  /** Whether a tap turns the PC on. */
  tapWakes: boolean;
}

/** Works out the Power tile from the PC view. */
export function powerTile(view: Pick<PcView, "isLive" | "link" | "power">): PowerTileState {
  if (view.isLive) {
    return { kind: "on", label: "On", detail: "On", tapWakes: false };
  }

  const canWake = view.power?.canWake ?? false;
  if (view.power?.wakeSentAt) {
    return { kind: "waking", label: "Waking…", detail: "Waking…", tapWakes: false };
  }

  switch (view.link) {
    case "lost":
      return { kind: "off", label: "Off", detail: canWake ? "Off · tap to turn on" : "Off", tapWakes: canWake };
    case "offline":
      // The agent isn't running: the PC may be on (logged out) or off. Waking is harmless.
      return { kind: "agentOff", label: "Agent off", detail: canWake ? "Agent off · tap to wake" : "Agent off", tapWakes: canWake };
    case "connected":
      return { kind: "unknown", label: "Syncing…", detail: "Syncing…", tapWakes: false };
    default:
      return { kind: "unknown", label: "…", detail: "…", tapWakes: false };
  }
}

/** What the Display tile shows. */
export interface DisplayTileState {
  /** The tile's second line. */
  detail: string;
  /** The mode a tap switches to; null when a tap does nothing. */
  target: PcDisplayMode | null;
  /** "Main only" is on: the tile is highlighted. */
  isMainOnly: boolean;
}

/** Works out the Display tile from the PC view and any switch in flight. */
export function displayTile(
  view: Pick<PcView, "isLive" | "status" | "display">,
  switchingTo: PcDisplayMode | null,
): DisplayTileState {
  const display = view.display;
  if (!display) {
    return { detail: view.isLive ? "Not set up" : (view.status ?? "…"), target: null, isMainOnly: false };
  }

  const isMainOnly = display.isConnected && !display.isActive;
  if (!view.isLive) {
    return { detail: view.status ?? "…", target: null, isMainOnly };
  }

  if (switchingTo) {
    return { detail: switchingTo === "mainOnly" ? "→ Main only" : "→ Both", target: null, isMainOnly };
  }

  if (!display.isConnected) {
    return { detail: "One screen", target: null, isMainOnly: false };
  }

  return isMainOnly
    ? { detail: "Main only", target: "both", isMainOnly }
    : { detail: "Both", target: "mainOnly", isMainOnly };
}

/**
 * A short name for an output: its configured label, else Windows' name without the
 * adapter in brackets ("Headphones (High Definition Audio Device)" → "Headphones").
 */
export function outputName(output: PcAudioOutput): string {
  if (output.label) {
    return output.label;
  }

  const short = output.name.replace(/\s*\([^)]*\)\s*$/, "").trim();
  return short || output.name;
}

/** The default output, if there is one. */
export function currentOutput(audio: PcAudio | null): PcAudioOutput | null {
  return audio?.outputs.find((o) => o.isDefault) ?? null;
}

/**
 * The output one tap switches to. The labelled outputs are the pair (or more) the
 * switch cycles through; from anywhere else it goes to the first of them. With no
 * labels at all it cycles through every output.
 */
export function nextOutput(audio: PcAudio | null): PcAudioOutput | null {
  if (!audio || audio.outputs.length === 0) {
    return null;
  }

  const labelled = audio.outputs.filter((o) => o.label);
  const cycle = labelled.length >= 2 ? labelled : audio.outputs;
  if (cycle.length < 2) {
    return null;
  }

  const index = cycle.findIndex((o) => o.isDefault);
  return index < 0 ? cycle[0] : cycle[(index + 1) % cycle.length];
}
