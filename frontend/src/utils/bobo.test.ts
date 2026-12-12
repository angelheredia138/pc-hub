import { describe, expect, it } from "vitest";
import type { PcClip } from "../models/pc";
import {
  emoteFor,
  clipJustSaved,
  easeBars,
  eyePath,
  freshKeys,
  BOP_REST,
  bopLoudness,
  bopStep,
  bopTransform,
  bopVoice,
  isNight,
  isHeartSender,
  pickMood,
  type BoboMoodInputs,
} from "./bobo";

const NOW = new Date(2026, 11, 10, 15, 0, 0);

function inputs(overrides: Partial<BoboMoodInputs> = {}): BoboMoodInputs {
  return {
    isRinging: false,
    isHappy: false,
    isNoticing: false,
    battery: 80,
    isPlaying: false,
    isAmbient: false,
    now: NOW,
    ...overrides,
  };
}

function clip(overrides: Partial<PcClip> = {}): PcClip {
  return {
    id: "Replay 1",
    fileName: "Replay 1.mp4",
    name: null,
    game: null,
    savedAt: NOW.toISOString(),
    bytes: null,
    isStarred: false,
    save: "saved",
    naming: null,
    listenMs: null,
    thumbnailUrl: null,
    ...overrides,
  };
}

describe("pickMood", () => {
  it("is idle with nothing going on", () => {
    expect(pickMood(inputs())).toBe("idle");
  });

  it("is happy when tapped, whatever else is going on", () => {
    expect(
      pickMood(inputs({ isRinging: true, isHappy: true, isNoticing: true, battery: 5, isPlaying: true })),
    ).toBe("happy");
  });

  it("puts a ringing call above everything else", () => {
    expect(pickMood(inputs({ isRinging: true, isNoticing: true, battery: 5, isPlaying: true }))).toBe("alert");
  });

  it("listens, then thinks, when talked to: below a call, above a toast and music", () => {
    expect(pickMood(inputs({ voice: "listening", isNoticing: true, isPlaying: true }))).toBe("listening");
    expect(pickMood(inputs({ voice: "thinking", isNoticing: true, battery: 5 }))).toBe("thinking");
    expect(pickMood(inputs({ voice: "listening", isRinging: true }))).toBe("alert");
    expect(pickMood(inputs({ voice: null, isPlaying: true }))).toBe("music");
  });

  it("looks worried when he couldn't do it: above music, below a call", () => {
    expect(pickMood(inputs({ voice: "worried", isPlaying: true, isNoticing: true }))).toBe("worried");
    expect(pickMood(inputs({ voice: "worried", isRinging: true }))).toBe("alert");
  });

  it("puts a saved clip above a new toast", () => {
    expect(pickMood(inputs({ isHappy: true, isNoticing: true }))).toBe("happy");
  });

  it("puts a new toast above a low battery", () => {
    expect(pickMood(inputs({ isNoticing: true, battery: 10 }))).toBe("notice");
  });

  it("puts music above a low battery", () => {
    expect(pickMood(inputs({ battery: 20, isPlaying: true }))).toBe("music");
    expect(pickMood(inputs({ battery: 20, isPlaying: false }))).toBe("droopy");
    expect(pickMood(inputs({ battery: 21, isPlaying: false }))).toBe("idle");
  });

  it("ignores an unknown battery", () => {
    expect(pickMood(inputs({ battery: null }))).toBe("idle");
  });

  it("is sleepy only in ambient at night with nothing playing", () => {
    const night = new Date(2026, 11, 10, 23, 30);
    expect(pickMood(inputs({ isAmbient: true, now: night }))).toBe("sleepy");
    expect(pickMood(inputs({ isAmbient: false, now: night }))).toBe("idle");
    expect(pickMood(inputs({ isAmbient: true, now: NOW }))).toBe("idle");
    expect(pickMood(inputs({ isAmbient: true, isPlaying: true, now: night }))).toBe("music");
  });
});

describe("isNight", () => {
  it("runs from 23:00 to 06:00", () => {
    expect(isNight(22)).toBe(false);
    expect(isNight(23)).toBe(true);
    expect(isNight(0)).toBe(true);
    expect(isNight(5)).toBe(true);
    expect(isNight(6)).toBe(false);
  });
});

describe("freshKeys", () => {
  it("treats the first list as the baseline", () => {
    expect(freshKeys(null, ["a", "b"])).toEqual([]);
  });

  it("finds keys it hasn't seen", () => {
    expect(freshKeys(new Set(["a"]), ["b", "a"])).toEqual(["b"]);
  });
});

describe("clipJustSaved", () => {
  it("is true when a busy clip finishes saving", () => {
    expect(clipJustSaved([clip({ save: "saving" })], [clip()])).toBe(true);
    expect(clipJustSaved([clip({ naming: "transcribing" })], [clip({ name: "ace" })])).toBe(true);
  });

  it("ignores the first list, failures, and clips that were already done", () => {
    expect(clipJustSaved(null, [clip()])).toBe(false);
    expect(clipJustSaved([clip({ save: "saving" })], [clip({ save: "failed" })])).toBe(false);
    expect(clipJustSaved([clip()], [clip({ isStarred: true })])).toBe(false);
  });

  it("ignores a clip that is still being named", () => {
    expect(clipJustSaved([clip({ save: "saving", naming: "listening" })], [clip({ naming: "talking" })])).toBe(false);
  });
});

describe("eyePath", () => {
  it("uses the same commands in every mood so the eyes can morph", () => {
    const commands = (d: string) => d.replace(/[-\d.\s]+/g, "");
    const pill = commands(eyePath("idle", "left"));
    for (const mood of ["happy", "droopy", "music", "sleepy", "alert", "notice"] as const) {
      expect(commands(eyePath(mood, "left"))).toBe(pill);
      expect(commands(eyePath(mood, "right"))).toBe(pill);
    }
  });

  it("mirrors a lopsided lid on the right eye", () => {
    const yOfFirstPoint = (d: string) => Number(d.split(" ")[2]);
    const yOfRightTop = (d: string) => Number(d.split(" ")[9]);
    const left = eyePath("droopy", "left");
    const right = eyePath("droopy", "right");
    expect(yOfFirstPoint(left)).toBe(yOfRightTop(right));
    expect(yOfRightTop(left)).toBe(yOfFirstPoint(right));
  });});

describe("easeBars", () => {
  it("rises fast and falls slowly", () => {
    const [up] = easeBars([0], [1]);
    const [down] = easeBars([1], [0]);
    expect(up).toBeGreaterThan(0.5);
    expect(down).toBeGreaterThan(0.8);
  });
});

describe("bop", () => {
  /** Runs his bop at 60 frames a second through `loudness` (one value per frame). */
  function run(loudness: readonly number[], voice: readonly number[] = [], from = BOP_REST) {
    let state = from;
    const frames = [];
    for (const [i, level] of loudness.entries()) {
      state = bopStep(state, level, 1000 / 60, voice[i] ?? 0);
      frames.push(state);
    }
    return frames;
  }
  const frames = (seconds: number, level: number) => new Array(Math.round(seconds * 60)).fill(level);
  /** A kick drum: loud for a moment, then back to the hum underneath. */
  const kick = (hum = 0.2) => [...frames(0.08, 0.9), ...frames(0.42, hum)];

  it("hears mostly the bass", () => {
    expect(bopLoudness([1, 1, 0, 0, 0, 0, 0, 0])).toBeGreaterThan(bopLoudness([0, 0, 0, 0, 0, 0, 1, 1]) * 3);
    expect(bopLoudness([])).toBe(0);
    expect(bopLoudness(new Array(8).fill(1))).toBe(1);
  });

  it("takes the levels as the screen keeps them, 0–1", () => {
    // A real song's kick, as the PC sent it (0–100) and the screen keeps it.
    const before = bopLoudness([62, 66, 94, 93, 94, 81, 56, 30].map((level) => level / 100));
    const kick = bopLoudness([99, 100, 100, 97, 93, 93, 75, 52].map((level) => level / 100));
    expect(kick - before).toBeGreaterThan(0.2);
  });

  it("stands still in silence", () => {
    const last = run(frames(2, 0)).at(-1)!;
    expect(last.y).toBeCloseTo(0);
    expect(last.x).toBeCloseTo(0);
  });

  it("dips on a hit, soon after it, and comes back up before the next", () => {
    const shown = run([...frames(1, 0.2), ...kick()]);
    const afterHit = shown.slice(60);
    const deepest = afterHit.reduce((best, s, i) => (s.y > afterHit[best].y ? i : best), 0);
    expect(afterHit[deepest].y).toBeGreaterThan(8); // most of the way down his 12% lean
    expect(deepest).toBeLessThan(9); // the bottom of the dip within 150 ms of the hit: on the beat
    expect(afterHit.at(-1)!.y).toBeLessThan(3); // most of the way back up 500 ms on
  });

  it("sways left, middle, right, middle on the beat, over and over", () => {
    const beat = () => [...frames(0.08, 0.9), ...frames(0.52, 0.2)]; // 100 beats a minute
    const shown = run([...frames(1, 0.2), ...beat(), ...beat(), ...beat(), ...beat(), ...beat()]);
    // The music starting was his first swing, left; then each beat is the next, 150 ms in.
    const leans = [0, 1, 2, 3, 4].map((n) => shown[60 + n * 36 + 9]);
    expect(leans.map((s) => s.step)).toEqual([1, 2, 3, 0, 1]); // middle, right, middle, left, middle
    expect(leans[1].x).toBeGreaterThan(1);
    expect(leans[1].tilt).toBeGreaterThan(0);
    expect(leans[3].x).toBeLessThan(-1);
    expect(leans[3].tilt).toBeLessThan(0);
  });

  it("bops straight down in the middle", () => {
    const beat = () => [...frames(0.08, 0.9), ...frames(0.52, 0.2)];
    const shown = run([...frames(1, 0.2), ...beat(), ...beat(), ...beat()]);
    // The first beat after the music starts is a middle one: a deep dip, straight down.
    const middle = shown.slice(60, 96);
    expect(Math.max(...middle.map((s) => s.y))).toBeGreaterThan(8);
    expect(middle.every((s) => s.step === 1)).toBe(true);
  });

  it("bobs on an off-beat, smaller and without swinging sides", () => {
    /** A kick, then an off-beat hit 300 ms later, then the hum, 600 ms in all. */
    const beat = [...frames(0.08, 0.9), ...frames(0.22, 0.2), ...frames(0.08, 0.7), ...frames(0.22, 0.2)];
    const shown = run([...frames(1, 0.2), ...beat, ...beat]).slice(60);
    const hits = shown.flatMap((s, i) => (s.sinceHit === 0 ? [i] : []));
    expect(hits).toHaveLength(4); // he hears every hit, off-beats too
    const swings = shown.filter((s) => s.sinceSwing === 0).length;
    expect(swings).toBe(2); // but swings only on the beats
    const deepestAfter = (from: number) => Math.max(...shown.slice(from, from + 15).map((s) => s.y));
    expect(deepestAfter(hits[1])).toBeGreaterThan(shown[hits[1]].y); // he dips on the off-beat
  });

  it("swings at most about every other beat on a fast song", () => {
    // Kicks 450 ms apart: every one a beat, but too fast to swing on each.
    const fast = [];
    for (let i = 0; i < 10; i++) fast.push(...frames(0.08, 0.9), ...frames(0.37, 0.2));
    const shown = run([...frames(1, 0.2), ...fast]).slice(60);
    const hits = shown.filter((s) => s.sinceHit === 0).length;
    const swings = shown.filter((s) => s.sinceSwing === 0).length;
    expect(hits).toBe(10);
    expect(swings).toBeLessThanOrEqual(Math.ceil(hits / 2));
  });

  it("dips deeper on a harder hit", () => {
    const soft = run([...frames(1, 0.2), ...frames(0.08, 0.28), ...frames(0.4, 0.2)]);
    const hard = run([...frames(1, 0.2), ...frames(0.08, 1), ...frames(0.4, 0.2)]);
    // After the first second: the music starting is a hit of its own.
    const deepest = (shown: { y: number }[]) => Math.max(...shown.slice(60).map((s) => s.y));
    expect(deepest(hard)).toBeGreaterThan(deepest(soft) * 1.2);
  });

  it("doesn't stay down through a long loud part", () => {
    const last = run([...frames(1, 0.1), ...frames(2, 0.9)]).at(-1)!;
    expect(last.y).toBeLessThan(0.5);
  });

  it("never thrashes on hits faster than he can dip", () => {
    const fast = [];
    for (let i = 0; i < 20; i++) fast.push(...frames(0.05, 0.9), ...frames(0.05, 0.1));
    const shown = run([...frames(1, 0.1), ...fast]);
    let hits = 0;
    shown.forEach((s) => (hits += s.sinceHit === 0 ? 1 : 0));
    expect(hits).toBeLessThanOrEqual(Math.ceil(2 / 0.26));
  });

  it("hears the singing in the middle bands", () => {
    expect(bopVoice([0, 0, 1, 1, 1, 1, 0, 0])).toBe(1);
    expect(bopVoice([1, 1, 0, 0, 0, 0, 1, 1])).toBe(0);
    expect(bopVoice([])).toBe(0);
  });

  it("lifts and sways wider as the singing swells, and settles as it eases off", () => {
    const beat = () => [...frames(0.08, 0.9), ...frames(0.52, 0.2)];
    const beats = [...frames(1, 0.2), ...new Array(8).fill(0).flatMap(beat)];
    // The same drums: once with steady singing, once with it swelling in the last beats.
    const steady = run(beats, new Array(beats.length).fill(0.8));
    const swelling = run(beats, beats.map((_, i) => (i < beats.length - 120 ? 0.8 : 0.9)));
    const easing = run(beats, beats.map((_, i) => (i < beats.length - 120 ? 0.8 : 0.7)));
    const last = beats.length - 90; // half a second into the change
    expect(swelling[last].swell).toBeGreaterThan(0.5);
    expect(easing[last].swell).toBeLessThan(-0.5);
    expect(steady[last].swell).toBeCloseTo(0, 1);
    // Higher (smaller y) as it swells, lower as it eases off.
    expect(swelling[last].y).toBeLessThan(steady[last].y - 1);
    expect(easing[last].y).toBeGreaterThan(steady[last].y + 1);
    // And a wider lean on the swell.
    const widest = (shown: { x: number }[]) => Math.max(...shown.slice(-120).map((s) => Math.abs(s.x)));
    expect(widest(swelling)).toBeGreaterThan(widest(steady) * 1.2);
  });

  it("doesn't take a song starting, or a pause, as the singing swelling", () => {
    const started = run(frames(1, 0.2), frames(1, 0.8));
    expect(Math.abs(started.at(-1)!.swell)).toBeLessThan(0.1);
    // Singing, a pause (silence), then the same singing again.
    const paused = run(frames(5, 0.2), [...frames(2, 0.8), ...frames(1, 0), ...frames(2, 0.8)]);
    expect(Math.max(...paused.slice(120).map((s) => Math.abs(s.swell)))).toBeLessThan(0.1);
  });

  it("is a transform standing a little tall", () => {
    expect(bopTransform(BOP_REST)).toBe("translate(0%, -4%) rotate(0deg)");
  });
});

describe("isHeartSender", () => {
  it("matches a contact's name as whole words of the sender, case ignored", () => {
    expect(isHeartSender("Sam Lee", ["sam"])).toBe(true);
    expect(isHeartSender("SAM 💕", ["Sam"])).toBe(true);
    expect(isHeartSender("Sam Lee", ["sam lee"])).toBe(true);
  });

  it("doesn't match part of a word, another name or no contacts", () => {
    expect(isHeartSender("Samantha", ["sam"])).toBe(false);
    expect(isHeartSender("Alex", ["sam"])).toBe(false);
    expect(isHeartSender("Sam", [])).toBe(false);
    expect(isHeartSender("Sam", undefined)).toBe(false);
    expect(isHeartSender("Sam", ["  "])).toBe(false);
  });
});

describe("emoteFor", () => {
  it("gives each feeling its kaomoji face and keeps plain eyes otherwise", () => {
    expect(emoteFor("happy")).toBe("joy");
    expect(emoteFor("worried")).toBe("cry");
    expect(emoteFor("confused")).toBe("confused");
    expect(emoteFor("music")).toBe("music");
    expect(emoteFor("droopy")).toBe("sob");
    expect(emoteFor("idle")).toBeNull();
    expect(emoteFor("listening")).toBeNull();
  });

  it("shows love for a heart contact's text, except over a call or a command", () => {
    expect(emoteFor("music", true)).toBe("love");
    expect(emoteFor("alert", true)).toBeNull();
    expect(emoteFor("listening", true)).toBeNull();
  });
});
