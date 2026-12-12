// Models for the PC itself. These mirror the backend's PcStateResponse exactly; enum
// values arrive as camelCase strings.

import type { DiscordAgentLinkState } from "./discord";

/** The link between the Pi and the agent on the PC (shared with Discord). */
export type PcLinkState = DiscordAgentLinkState;

/** One output device. */
export interface PcAudioOutput {
  /** Windows' endpoint ID; pass it back to switch to this output. */
  id: string;
  /** Windows' name, such as "Headphones (High Definition Audio Device)". */
  name: string;
  /** The short name configured on the PC, such as "Speakers"; null if none. */
  label: string | null;
  isDefault: boolean;
}

/** The PC's outputs and master volume. */
export interface PcAudio {
  /** Labelled outputs first, in the PC's configured order. */
  outputs: PcAudioOutput[];
  /** The default output's master volume, 0–100. */
  volume: number;
  isMuted: boolean;
}

/** What's playing on the PC, in any app. */
export interface PcMedia {
  /** The app's name, such as "Chrome". */
  appName: string;
  title: string;
  artist: string | null;
  albumTitle: string | null;
  isPlaying: boolean;
  canPlayPause: boolean;
  canNext: boolean;
  canPrevious: boolean;
  /** The Spotify app: the kiosk uses Spotify's own, richer state instead. */
  isSpotify: boolean;
  /** A path on the Pi, versioned by content; null if none. */
  artworkUrl: string | null;
}

/** One app in the mixer. */
export interface PcAudioSession {
  id: string;
  name: string;
  /** 0–100. */
  volume: number;
  isMuted: boolean;
  /** Making sound right now. */
  isActive: boolean;
}

/** The second monitor, the one "Main only" detaches. */
export interface PcDisplay {
  /** Its name, such as "24G1WG4". */
  secondName: string;
  /** Windows sees it plugged in. */
  isConnected: boolean;
  /** Windows is driving it: false while detached ("Main only"). */
  isActive: boolean;
}

/** Turning the PC on from the Pi. */
export interface PcPower {
  /** "Turn on PC" is set up on the Pi. */
  canWake: boolean;
  /** When the last wake packet went out, while still waiting for the PC; else null. */
  wakeSentAt: string | null;
}

/** One OBS replay GamingAutomation saved. */
export interface PcClip {
  /** The clip's original file name without the extension; survives renames and stars. */
  id: string;
  /** The file's name now. */
  fileName: string;
  /** The name said for it; null if none. */
  name: string | null;
  /** The game running when it was saved, such as "VALORANT"; null if none or unknown. */
  game: string | null;
  /** When OBS saved it (ISO 8601). */
  savedAt: string;
  /** Its size once saved. */
  bytes: number | null;
  isStarred: boolean;
  save: "saving" | "saved" | "failed";
  /** While naming by voice is busy with it: waiting for a name, hearing one, or transcribing it. */
  naming: "listening" | "talking" | "transcribing" | null;
  /** While listening: how long it waits for the name to start (ms), for the countdown. */
  listenMs: number | null;
  /** A path on the Pi, versioned by content; null until there's a picture. */
  thumbnailUrl: string | null;
}

/** GamingAutomation's recent clips. */
export interface PcClips {
  /** GamingAutomation is connected: star, retry and undo work. */
  isConnected: boolean;
  /** Newest first. */
  items: PcClip[];
}

/** The two display modes. */
export type PcDisplayMode = "both" | "mainOnly";

/** The whole PC state, as pushed on /api/pc/events. */
export interface PcState {
  agent: {
    link: PcLinkState;
    lastSeenAt: string | null;
  };
  /** Last known rather than live: never show it as live. */
  isStale: boolean;
  audio: PcAudio | null;
  /** Null when nothing is playing, or the PC isn't connected. */
  media: PcMedia | null;
  /** Null when no second monitor is set up on the PC. */
  display: PcDisplay | null;
  power: PcPower;
  /** Null until an agent that knows about clips has connected. */
  clips: PcClips | null;
  /** Talking to Bobo. Missing or null until an agent that can listen has connected. */
  bobo?: PcBobo | null;
}

/** Listening for "Bobo" on the PC's mic, and the moment in progress. */
export interface PcBobo {
  isEnabled: boolean;
  /** The PC's mic is open and listening for his name right now. */
  isListening: boolean;
  /** Why it isn't listening although turned on. */
  problem: string | null;
  /** The latest time someone talked to Bobo, while it's worth showing. */
  moment: PcBoboMoment | null;
}

/** Where a moment of talking to Bobo is. */
export type PcBoboPhase = "listening" | "thinking" | "reply";

/** One time someone talked to Bobo, from his name to his answer. */
export interface PcBoboMoment {
  /** The same for every phase of one moment. */
  id: string;
  phase: PcBoboPhase;
  /** What was heard, without his name; once known. */
  heard: string | null;
  /** His answer, with "reply". */
  reply: string | null;
  /** False for a failure or "I didn't catch that". */
  isOk: boolean;
  /** For "texts from …": newest first. */
  texts: PcBoboText[] | null;
  /** "Go home", "go to settings": the hub page to open with this answer, once. */
  navigate?: "home" | "settings" | "music" | null;
  /** False when Bobo says the answer (or it needs no words): no caption. */
  caption?: boolean;
  /** When this phase began (ISO 8601). */
  at: string;
}

/** A text in Bobo's answer to "texts from …". */
export interface PcBoboText {
  from: string;
  group: string | null;
  body: string;
  /** ISO 8601. */
  receivedAt: string;
  photoUrl: string | null;
}

/** A message on the PC event stream. */
export interface PcEventMessage {
  type: "state";
  state: PcState;
}

/** Stable error codes on failed PC commands. */
export const PcErrorCode = {
  Disabled: "PC_DISABLED",
  AgentOffline: "PC_AGENT_OFFLINE",
  Unreachable: "PC_UNREACHABLE",
  Timeout: "PC_TIMEOUT",
  BadRequest: "PC_BAD_REQUEST",
  AudioUnavailable: "PC_AUDIO_UNAVAILABLE",
  MediaUnavailable: "PC_MEDIA_UNAVAILABLE",
  NotFound: "PC_NOT_FOUND",
  DisplayUnavailable: "PC_DISPLAY_UNAVAILABLE",
  WakeNotConfigured: "PC_WAKE_NOT_CONFIGURED",
  ClipsUnavailable: "PC_CLIPS_UNAVAILABLE",
} as const;
