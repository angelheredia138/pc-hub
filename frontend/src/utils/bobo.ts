import type { PcClip } from "../models/pc";
import { clipPhase, isClipBusy } from "./clips";

// Bobo: the hub's little face. What mood he's in, worked out from what the hub already
// knows (calls, texts, clips, the phone's battery, music, the time), and how his eyes
// look in each mood.

/** Bobo's moods, from what he reacts to. */
export type BoboMood =
  | "idle"
  | "alert"
  | "happy"
  | "notice"
  | "droopy"
  | "music"
  | "sleepy"
  | "listening"
  | "thinking"
  | "worried"
  | "confused";

/** Where talking to Bobo is, as far as his face cares: null when nobody is. */
export type BoboVoicePhase = "listening" | "thinking" | "worried" | "confused" | null;

/** A kaomoji face drawn in place of his eyes (see BoboEmote.tsx). */
export type BoboEmote = "joy" | "cry" | "confused" | "music" | "sob" | "love";

/**
 * The emoticon eyes for a mood, or null for his normal eyes: ^ ^ tapped or to music,
 * u u when he couldn't or the phone is dying, @ @ when he didn't understand, > < for a
 * heart contact's text (over anything but a call or being talked to).
 */
export function emoteFor(mood: BoboMood, hearts = false): BoboEmote | null {
  if (hearts && mood !== "alert" && mood !== "listening" && mood !== "thinking") return "love";
  switch (mood) {
    case "happy":
      return "joy";
    case "worried":
      return "cry";
    case "confused":
      return "confused";
    case "music":
      return "music";
    case "droopy":
      return "sob";
    default:
      return null;
  }
}

/** How long Bobo stays happy after a clip saves (or a poke). */
export const HAPPY_MS = 2_500;

/** How long Bobo looks up at a new toast. */
export const NOTICE_MS = 2_000;

/** How long hearts float around Bobo after a text from a heart contact. */
export const HEARTS_MS = 30_000;

/**
 * Whether a text's sender is one of the heart contacts: the contact's name is a whole
 * word (or words) of the sender's name, case ignored ("Sam" matches "Sam Lee", not
 * "Samantha"). Group names don't count: it's who sent it.
 */
export function isHeartSender(sender: string, contacts: readonly string[] | undefined): boolean {
  const words = ` ${sender.toLowerCase().replace(/[^\p{L}\p{N}]+/gu, " ").trim()} `;
  return (contacts ?? []).some((contact) => {
    const wanted = contact.toLowerCase().replace(/[^\p{L}\p{N}]+/gu, " ").trim();
    return wanted.length > 0 && words.includes(` ${wanted} `);
  });
}

/** At or below this battery level (%), Bobo droops. */
export const LOW_BATTERY = 20;

/** Ambient mode is sleepy from this hour… */
export const NIGHT_FROM_HOUR = 23;

/** …until this one. */
export const NIGHT_UNTIL_HOUR = 6;

/** What decides Bobo's mood. */
export interface BoboMoodInputs {
  /** A phone or Discord call is ringing. */
  isRinging: boolean;
  /** A clip just saved, or he was poked (for {@link HAPPY_MS}). */
  isHappy: boolean;
  /** A toast just came in (for {@link NOTICE_MS}). */
  isNoticing: boolean;
  /** The phone's battery (%), or null with no phone. */
  battery: number | null;
  /** Spotify is playing. */
  isPlaying: boolean;
  /** The home screen has gone ambient. */
  isAmbient: boolean;
  /** The time, for sleepy nights. */
  now: Date;
  /** He heard his name and is listening, or is working out what was said. */
  voice?: BoboVoicePhase;
}

/** Whether `hour` (0–23) is night, for a sleepy ambient Bobo. */
export function isNight(hour: number): boolean {
  return hour >= NIGHT_FROM_HOUR || hour < NIGHT_UNTIL_HOUR;
}

/**
 * Bobo's mood, the most important first: a tap (or a clip just saved) makes him happy
 * whatever he was doing, for a moment; then a ringing call, then being talked to
 * (listening, then thinking, then worried while an answer says he couldn't), then a new toast, then music, then a low phone battery
 * (music wins: a sad face while he bops looks wrong), then sleepy (ambient at night, with
 * nothing playing), else idle.
 */
export function pickMood(inputs: BoboMoodInputs): BoboMood {
  if (inputs.isHappy) return "happy";
  if (inputs.isRinging) return "alert";
  if (inputs.voice === "listening") return "listening";
  if (inputs.voice === "thinking") return "thinking";
  if (inputs.voice === "worried") return "worried";
  if (inputs.voice === "confused") return "confused";
  if (inputs.isNoticing) return "notice";
  if (inputs.isPlaying) return "music";
  if (inputs.battery !== null && inputs.battery <= LOW_BATTERY) return "droopy";
  if (inputs.isAmbient && isNight(inputs.now.getHours())) return "sleepy";
  return "idle";
}

/**
 * Which of `keys` are news since `seen`. The first list (seen is null) is the baseline:
 * whatever was already there when the screen opened isn't news.
 */
export function freshKeys(seen: ReadonlySet<string> | null, keys: readonly string[]): string[] {
  if (seen === null) return [];
  return keys.filter((k) => !seen.has(k));
}

/**
 * Whether a clip finished saving between `prev` and `next`: one that was busy (OBS
 * saving it, or naming it) and is now saved. The first list after a (re)connect is
 * never news.
 */
export function clipJustSaved(prev: readonly PcClip[] | null, next: readonly PcClip[]): boolean {
  if (prev === null) return false;
  const before = new Map(prev.map((c) => [c.id, c]));
  return next.some((clip) => {
    const old = before.get(clip.id);
    return old !== undefined && isClipBusy(old) && clipPhase(clip) === "done";
  });
}

// ── The eyes ──

/**
 * One eye's outline, as the y of the six points that shape it (x is fixed: the eye's
 * left and right sides). The top edge runs from the left side at `topLeft` to the right
 * side at `topRight`, bowed by its two control points; the bottom edge runs back the
 * same way. A plain pill is both edges bowed out into semicircles.
 */
export interface EyeShape {
  topLeft: number;
  topLeftCtrl: number;
  topRightCtrl: number;
  topRight: number;
  bottomRight: number;
  bottomRightCtrl: number;
  bottomLeftCtrl: number;
  bottomLeft: number;
}

/** The face's drawing box, in SVG units. */
export const FACE_WIDTH = 200;
export const FACE_HEIGHT = 140;

/** An eye's width and height, and where the two sit. */
export const EYE_WIDTH = 50;
export const EYE_HEIGHT = 80;
export const EYE_CENTRES = [50, 150] as const;
const CY = 70;
const R = EYE_WIDTH / 2;
/** A cubic bowing a straight edge out into a semicircle of radius R puts its controls this far out. */
const BOW = (4 / 3) * R;

const top = CY - EYE_HEIGHT / 2 + R;
const bottom = CY + EYE_HEIGHT / 2 - R;

const PILL: EyeShape = {
  topLeft: top,
  topLeftCtrl: top - BOW,
  topRightCtrl: top - BOW,
  topRight: top,
  bottomRight: bottom,
  bottomRightCtrl: bottom + BOW,
  bottomLeftCtrl: bottom + BOW,
  bottomLeft: bottom,
};

/** The left eye's shape in each mood; the right eye is its mirror. */
const SHAPES: Record<BoboMood, EyeShape> = {
  idle: PILL,
  notice: PILL,
  alert: PILL,
  // ^ ^: the bottom edge arches up inside the top one.
  happy: { ...PILL, bottomRight: bottom + 4, bottomRightCtrl: CY - 22, bottomLeftCtrl: CY - 22, bottomLeft: bottom + 4 },
  // A straight lid sloping down to the outer corner.
  droopy: { ...PILL, topLeft: CY + 4, topLeftCtrl: CY + 4, topRightCtrl: CY - 10, topRight: CY - 10 },
  // Happy while he listens: the same ^ ^ as a tap.
  music: { ...PILL, bottomRight: bottom + 4, bottomRightCtrl: CY - 22, bottomLeftCtrl: CY - 22, bottomLeft: bottom + 4 },
  // Lids most of the way down, a slight droop.
  sleepy: { ...PILL, topLeft: CY + 12, topLeftCtrl: CY + 17, topRightCtrl: CY + 17, topRight: CY + 12 },
  // All ears: plain eyes, opened wide (the face grows, see index.css).
  listening: PILL,
  // Mulling it over: lids half down and level, eyes turned up to one side.
  thinking: { ...PILL, topLeft: CY - 6, topLeftCtrl: CY - 6, topRightCtrl: CY - 6, topRight: CY - 6 },
  // He couldn't do it: a gentler droop than sad, and the face shrinks and shivers (index.css).
  confused: PILL,
  worried: { ...PILL, topLeft: CY - 4, topLeftCtrl: CY - 6, topRightCtrl: CY - 16, topRight: CY - 18 },
};

/** The eye's outline as an SVG path, the same commands in every mood so it can morph. */
export function eyePath(mood: BoboMood, side: "left" | "right"): string {
  const s = SHAPES[mood];
  const cx = side === "left" ? EYE_CENTRES[0] : EYE_CENTRES[1];
  const x0 = cx - R;
  const x1 = cx + R;
  // The right eye mirrors the left: its outer corner is on the right.
  const [tl, tlc, trc, tr, br, brc, blc, bl] =
    side === "left"
      ? [s.topLeft, s.topLeftCtrl, s.topRightCtrl, s.topRight, s.bottomRight, s.bottomRightCtrl, s.bottomLeftCtrl, s.bottomLeft]
      : [s.topRight, s.topRightCtrl, s.topLeftCtrl, s.topLeft, s.bottomLeft, s.bottomLeftCtrl, s.bottomRightCtrl, s.bottomRight];
  return `M ${x0} ${tl} C ${x0} ${tlc} ${x1} ${trc} ${x1} ${tr} L ${x1} ${br} C ${x1} ${brc} ${x0} ${blc} ${x0} ${bl} Z`;
}

/** Whether Bobo wanders his eyes around in this mood (else he holds still or looks up). */
export function glancesIn(mood: BoboMood): boolean {
  return mood === "idle" || mood === "music" || mood === "droopy";
}

// ── Music ──

/** The colours Bobo's headphones come in (Settings › Theme). */
export type BoboHeadphones = "charcoal" | "white" | "deep";

/** Each headphone colour: band, cups, and the cushions on the cups. "deep" is the theme's accent, darkened. */
export const HEADPHONE_COLOURS: Record<BoboHeadphones, { band: string; cup: string; pad: string }> = {
  charcoal: { band: "#3f4550", cup: "#2c3139", pad: "#4b525e" },
  white: { band: "#d4d4d8", cup: "#e4e4e7", pad: "#a1a1aa" },
  deep: {
    band: "color-mix(in oklab, var(--color-accent) 50%, black)",
    cup: "color-mix(in oklab, var(--color-accent) 40%, black)",
    pad: "color-mix(in oklab, var(--color-accent) 62%, black)",
  },
};

/** How far he leans on each beat he swings on, in order, over and over: left, middle, right, middle. */
const SWAY_PATTERN = [-1, 0, 1, 0] as const;
/** A lean to one side: sideways (%), down (%) and tilt (deg) at a full hit. */
const SWAY_MOVE = { x: 16, y: 12, tilt: 12 } as const;
/** The bop in the middle, between leans: straight down, a little deeper. */
const MIDDLE_DIP = 13;

/** Bobo's bop, frame to frame: where he is, and what he's listening for. */
export interface BopState {
  /** Sideways (%, + is right), down (%, + is down) and tilt (deg), where he is now. */
  x: number;
  y: number;
  tilt: number;
  /** How fast each is moving, per second. */
  vx: number;
  vy: number;
  vtilt: number;
  /** How far into the dip he was thrown (1 at a hit, fading to 0). */
  push: number;
  /** How far he leans (1 when he swings over, fading slowly to 0). */
  sway: number;
  /** Where he is in `SWAY_PATTERN`. */
  step: number;
  /** How loud the music has been lately (0–1), to hear a hit stand out from it. */
  lately: number;
  /** Ms since the last hit, the last beat (a hit that wasn't an off-beat), and his last swing. */
  sinceHit: number;
  sinceBeat: number;
  sinceSwing: number;
  /**
   * The singing and melody (the middle bands): how loud now, smoothed (`voiceNow`), over
   * the last few seconds (`voiceLately`), and how much it usually strays from that
   * (`voiceSpread`), so a swell is measured against this song, not a fixed number.
   */
  voiceNow: number;
  voiceLately: number;
  voiceSpread: number;
  /** How much the singing is swelling (+1) or easing off (-1) right now. */
  swell: number;
}

/** Standing still, upright. */
export const BOP_REST: BopState = {
  x: 0,
  y: 0,
  tilt: 0,
  vx: 0,
  vy: 0,
  vtilt: 0,
  push: 0,
  sway: 0,
  step: SWAY_PATTERN.length - 1, // so his first swing is to the left
  lately: 0,
  sinceHit: Infinity,
  sinceBeat: Infinity,
  sinceSwing: Infinity,
  voiceNow: 0,
  voiceLately: 0,
  voiceSpread: 0,
  swell: 0,
};

/** A hit is the music this much louder (0–1) than it's been lately. */
const HIT_RISE = 0.06;
/** Hits closer together than this (ms) are one hit, so he never thrashes on a fast hi-hat. */
const MIN_HIT_GAP_MS = 260;
/** How quickly (ms) "lately" follows the music. */
const LATELY_MS = 220;
/**
 * A hit this soon (ms) after the last beat is an off-beat (an eighth between kicks): a
 * smaller dip, `QUICK_HIT` as deep, and no swing, so he bobs, not twitches.
 */
const QUICK_HIT_MS = 400;
const QUICK_HIT = 0.6;
/** He swings to his next lean at most this often (ms): about every other beat on a fast song. */
const MIN_SWING_GAP_MS = 550;
/** How quickly (ms) a hit's push fades, so he comes back up between beats. */
const PUSH_FADE_MS = 240;
/** How quickly (ms) his lean fades, so he drifts upright when the hits stop. */
const SWAY_FADE_MS = 1100;
/**
 * How stiffly he follows (per second): down into a dip fast, so its bottom lands on the
 * hit; back up and side to side softly, so it looks like a body, not a flick.
 */
const DIP_SPRING = 30;
const RISE_SPRING = 16;
const SWAY_SPRING = 10;
/** How quickly (ms) the singing is followed now, and over the last few seconds. */
const VOICE_NOW_MS = 300;
const VOICE_LATELY_MS = 2500;
/** The least spread (0–1) a swell is measured against, so a steady song's noise doesn't look like swells. */
const VOICE_MIN_SPREAD = 0.02;
/** The most (0–1) one moment counts toward a song's usual spread. */
const VOICE_MAX_STRAY = 0.1;
/** At a full swell he lifts this much (%) and sways this much wider. */
const SWELL_LIFT = 5;
const SWELL_WIDER = 0.6;

/**
 * How loud a moment of music is for his bop (0–1): mostly the bass, where a song's beat
 * lives, and a little of everything, for songs without much of a kick.
 * @param levels — the PC's bands as the screen keeps them (`pcLevels`), 0–1, lowest first.
 */
export function bopLoudness(levels: readonly number[]): number {
  if (levels.length === 0) return 0;
  const bass = ((levels[0] ?? 0) + (levels[1] ?? levels[0] ?? 0)) / 2;
  const all = levels.reduce((sum, level) => sum + level, 0) / levels.length;
  return Math.min(1, Math.max(0, 0.7 * bass + 0.3 * all));
}

/**
 * How loud the singing and melody are (0–1): the middle bands (about 300 Hz–3 kHz, bands
 * 2–5 of 8), where voices and most tunes sit. Guitars and synths there count too.
 */
export function bopVoice(levels: readonly number[]): number {
  const middle = levels.slice(2, 6);
  if (middle.length === 0) return 0;
  return Math.min(1, Math.max(0, middle.reduce((sum, level) => sum + level, 0) / middle.length));
}

/**
 * Bobo's bop `dtMs` later, listening to how loud the music is now (`loudness`, 0–1; 0
 * in silence) and to the singing (`voice`, from `bopVoice`). When the loudness jumps
 * above how it's been lately, that's a hit: he's thrown into a dip, as deep as the hit is
 * hard, and comes back up as it fades, so he bops to whatever the song is doing, with no
 * tempo to look up. On a beat (not an off-beat right after one), at most about every
 * other beat, he swings to his next lean: left, middle, right, middle. The drums give the
 * bop; the singing gives the sway: as it swells he lifts and leans wider, and as it eases
 * off he settles.
 */
export function bopStep(state: BopState, loudness: number, dtMs: number, voice = 0): BopState {
  const dt = Math.min(Math.max(dtMs, 0), 100); // a stalled frame is one frame, not a leap
  let { push, sway, step, sinceHit, sinceBeat, sinceSwing } = state;
  sinceHit += dt;
  sinceBeat += dt;
  sinceSwing += dt;
  const ease = (from: number, to: number, ms: number) => from + (to - from) * (1 - Math.exp(-dt / ms));
  const rise = loudness - state.lately;
  const lately = ease(state.lately, loudness, LATELY_MS);

  if (rise > HIT_RISE && sinceHit >= MIN_HIT_GAP_MS) {
    const quick = sinceBeat < QUICK_HIT_MS;
    const hit = Math.min(1, 0.5 + rise * 3) * (quick ? QUICK_HIT : 1);
    push = Math.max(push, hit);
    sinceHit = 0;
    if (!quick) sinceBeat = 0;
    if (!quick && sinceSwing >= MIN_SWING_GAP_MS) {
      step = (step + 1) % SWAY_PATTERN.length;
      sway = Math.max(sway * 0.5, hit);
      sinceSwing = 0;
    }
  } else {
    push *= Math.exp(-dt / PUSH_FADE_MS);
  }
  sway *= Math.exp(-dt / SWAY_FADE_MS);

  // The singing, against how it's been the last few seconds and how much it usually strays.
  // In silence he keeps what he'd heard (so a pause doesn't count as the singing dropping
  // away), and the first singing he hears is where he starts from, not a swell.
  let { voiceNow, voiceLately, voiceSpread } = state;
  let swell: number;
  if (voice <= 0) {
    swell = ease(state.swell, 0, VOICE_NOW_MS);
  } else {
    if (voiceLately === 0) voiceNow = voiceLately = voice;
    voiceNow = ease(voiceNow, voice, VOICE_NOW_MS);
    voiceLately = ease(voiceLately, voice, VOICE_LATELY_MS);
    // One sudden change of section mustn't make every swell after it look small.
    const strays = Math.min(Math.abs(voiceNow - voiceLately), VOICE_MAX_STRAY);
    voiceSpread = ease(voiceSpread, strays, VOICE_LATELY_MS);
    swell = Math.min(1, Math.max(-1, (voiceNow - voiceLately) / (2 * voiceSpread + VOICE_MIN_SPREAD)));
  }

  // Each of x, y and tilt follows where he's thrown on a critically damped spring:
  // smooth, no wobble.
  const seconds = dt / 1000;
  const follow = (at: number, speed: number, target: number, k: number): [number, number] => {
    const accel = k * k * (target - at) - 2 * k * speed;
    const nextSpeed = speed + accel * seconds;
    return [at + nextSpeed * seconds, nextSpeed];
  };
  const lean = SWAY_PATTERN[step] * sway * (1 + SWELL_WIDER * Math.max(0, swell));
  const dipTo = (SWAY_PATTERN[step] === 0 ? MIDDLE_DIP : SWAY_MOVE.y) * push - SWELL_LIFT * swell;
  const [x, vx] = follow(state.x, state.vx, lean * SWAY_MOVE.x, SWAY_SPRING);
  const [y, vy] = follow(state.y, state.vy, dipTo, dipTo > state.y ? DIP_SPRING : RISE_SPRING);
  const [tilt, vtilt] = follow(state.tilt, state.vtilt, lean * SWAY_MOVE.tilt, SWAY_SPRING);
  return {
    x, y, tilt, vx, vy, vtilt, push, sway, step, lately, sinceHit, sinceBeat, sinceSwing,
    voiceNow, voiceLately, voiceSpread, swell,
  };
}

/** His bop as a CSS transform: he stands a little tall, and dips from there. */
export function bopTransform(state: BopState): string {
  const round = (n: number) => Math.round(n * 100) / 100;
  return `translate(${round(state.x)}%, ${round(state.y - 4)}%) rotate(${round(state.tilt)}deg)`;
}

/**
 * Bars shown this frame, easing toward where they should be: up fast, down slower, so
 * they bounce rather than flicker.
 */
export function easeBars(shown: readonly number[], target: readonly number[]): number[] {
  return shown.map((level, i) => level + (target[i] - level) * (target[i] > level ? 0.6 : 0.15));
}
