import { describe, expect, it } from "vitest";
import type { PcBobo, PcBoboMoment } from "../models/pc";
import { boboListenDetail, boboVoicePhase, captionContent, isCaptionShown, registerCaption } from "./boboVoice";
import { eyePath } from "./bobo";

function moment(overrides: Partial<PcBoboMoment> = {}): PcBoboMoment {
  return {
    id: "m1",
    phase: "reply",
    heard: null,
    reply: null,
    isOk: true,
    texts: null,
    at: "2026-12-10T20:00:00Z",
    ...overrides,
  };
}

describe("boboVoicePhase", () => {
  it("follows the moment into his face until the answer", () => {
    expect(boboVoicePhase(null)).toBeNull();
    expect(boboVoicePhase(moment({ phase: "listening" }))).toBe("listening");
    expect(boboVoicePhase(moment({ phase: "thinking" }))).toBe("thinking");
    expect(boboVoicePhase(moment({ phase: "reply" }))).toBeNull();
  });

  it("is worried while an answer says he couldn't", () => {
    expect(boboVoicePhase(moment({ phase: "reply", isOk: false, reply: "Firefox isn't open" }))).toBe("worried");
    expect(boboVoicePhase(moment({ phase: "reply", isOk: false, reply: "I didn't quite catch that" }))).toBe("confused");
  });
});

describe("captionContent", () => {
  it("says it's listening, then what it heard, then the answer", () => {
    expect(captionContent(moment({ phase: "listening" }))).toMatchObject({ text: "Listening…", isWaiting: true });
    // Waiting for the answer to "Shut down the PC?": the question stays up.
    expect(captionContent(moment({ phase: "listening", reply: "Shut down the PC?" }))).toMatchObject({ text: "Shut down the PC?" });
    expect(captionContent(moment({ phase: "thinking" })).text).toBe("Thinking…");
    expect(captionContent(moment({ phase: "thinking", heard: "pause" })).text).toBe("“pause”");
    expect(captionContent(moment({ heard: "pause", reply: "Paused" }))).toEqual({
      text: "Paused",
      heard: "pause",
      isProblem: false,
      isWaiting: false,
    });
  });

  it("marks a failure and doesn't repeat what the answer already quotes", () => {
    const content = captionContent(
      moment({ heard: "fly me home", reply: "I didn't catch that: \"fly me home\"", isOk: false }),
    );
    expect(content.isProblem).toBe(true);
    expect(content.heard).toBeNull();
  });
});

describe("boboListenDetail", () => {
  const bobo: PcBobo = { isEnabled: true, isListening: true, problem: null, moment: null };

  it("says why it isn't listening", () => {
    expect(boboListenDetail(true, bobo, false)).toMatch(/not connected/);
    expect(boboListenDetail(true, null, true)).toMatch(/needs updating/);
    expect(boboListenDetail(true, { ...bobo, problem: "No microphone found." }, true)).toBe("No microphone found.");
    expect(boboListenDetail(true, { ...bobo, isEnabled: false }, true)).toBe("Turning on…");
    expect(boboListenDetail(true, bobo, true)).toMatch(/^Listening on the PC/);
  });

  it("just explains it while off", () => {
    expect(boboListenDetail(false, null, false)).toMatch(/Say “Bobo”/);
  });
});

describe("captions on screen", () => {
  it("counts each caption until it goes", () => {
    expect(isCaptionShown()).toBe(false);
    const a = registerCaption();
    const b = registerCaption();
    a();
    expect(isCaptionShown()).toBe(true);
    b();
    expect(isCaptionShown()).toBe(false);
  });
});

describe("talked-to eyes", () => {
  it("draws the new moods with the same commands, so they morph", () => {
    const commands = (d: string) => d.replace(/[-\d.]+/g, "").replace(/\s+/g, " ");
    expect(commands(eyePath("listening", "left"))).toBe(commands(eyePath("idle", "left")));
    expect(commands(eyePath("thinking", "right"))).toBe(commands(eyePath("idle", "right")));
    expect(eyePath("thinking", "left")).not.toBe(eyePath("idle", "left"));
  });
});
