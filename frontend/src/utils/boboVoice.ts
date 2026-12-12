import type { PcBobo, PcBoboMoment } from "../models/pc";
import type { BoboVoicePhase } from "./bobo";

// Talking to Bobo, on the screen: his face while he listens and thinks, and what his
// caption above him (or, where he isn't shown, a toast) says.

/** How many texts the toast for "texts from …" shows. */
export const MAX_TOAST_TEXTS = 3;

/** His face's part of a moment: listening, thinking, or nothing (his answer is in the caption). */
export function boboVoicePhase(moment: PcBoboMoment | null | undefined): BoboVoicePhase {
  if (!moment) return null;
  if (moment.phase === "listening") return "listening";
  if (moment.phase === "thinking") return "thinking";
  // An answer that says he couldn't ("Didn't catch that", "Firefox isn't open").
  if (moment.isOk) return null;
  return /catch that/i.test(moment.reply ?? "") ? "confused" : "worried";
}

/** What the caption says. */
export interface CaptionContent {
  /** The main line: "Listening…", his answer. */
  text: string;
  /** What he heard, in quotes, under it; null if not known yet or not worth repeating. */
  heard: string | null;
  /** True for a failure or "I didn't catch that". */
  isProblem: boolean;
  /** Still working: no answer yet. */
  isWaiting: boolean;
}

/**
 * What the caption says for a moment: "Listening…" while he takes the command, what he
 * heard while he works on it, then his answer (with what he heard under it, so a wrong
 * transcription is easy to spot).
 */
export function captionContent(moment: PcBoboMoment): CaptionContent {
  const heard = moment.heard?.trim() ? moment.heard.trim() : null;
  switch (moment.phase) {
    case "listening":
      // Waiting for the answer to his question: the question stays up.
      return { text: moment.reply ?? "Listening…", heard: null, isProblem: false, isWaiting: true };
    case "thinking":
      return { text: heard ? `“${heard}”` : "Thinking…", heard: null, isProblem: false, isWaiting: true };
    default:
      return {
        text: moment.reply ?? "Done",
        // A "didn't catch that" answer already quotes it.
        heard: heard && !(moment.reply ?? "").includes(heard) ? heard : null,
        isProblem: !moment.isOk,
        isWaiting: false,
      };
  }
}

/**
 * The line under Settings › Listen for "Bobo": what it does, or why it isn't working.
 * @param wanted — the switch is on.
 * @param bobo — the PC's voice section; null with an agent that can't listen.
 * @param isLive — the PC is connected.
 */
export function boboListenDetail(wanted: boolean, bobo: PcBobo | null, isLive: boolean): string {
  const what = "Say “Bobo” and a command near the PC's mic: “Bobo, pause”, “Bobo, clip that”.";
  if (!wanted) return what;
  if (!isLive) return "The PC is off or not connected.";
  if (!bobo) return "The PC's agent needs updating to listen.";
  if (bobo.problem) return bobo.problem;
  if (!bobo.isEnabled) return "Turning on…";
  return bobo.isListening ? `Listening on the PC. ${what}` : what;
}

// ── Where his answer shows ──
// The caption above him while he's on screen; a toast otherwise. Each caption on screen
// counts itself here, so the toast knows to stay away.

let captionsShown = 0;
const listeners = new Set<() => void>();

/** Counts a caption on screen; call the result when it goes. */
export function registerCaption(): () => void {
  captionsShown += 1;
  listeners.forEach((l) => l());
  return () => {
    captionsShown -= 1;
    listeners.forEach((l) => l());
  };
}

/** For useSyncExternalStore: whether a caption is on screen. */
export function subscribeCaptions(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** For useSyncExternalStore. */
export function isCaptionShown(): boolean {
  return captionsShown > 0;
}
