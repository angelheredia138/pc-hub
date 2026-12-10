import { describe, expect, it } from "vitest";
import type { PcClip } from "../models/pc";
import { clipDetails, clipPhase, clipTitle, clipToOpen, formatClipSize, formatClipTime, isClipBusy } from "./clips";

function clip(overrides: Partial<PcClip> = {}): PcClip {
  return {
    id: "Replay 2026-12-09 18-23-51",
    fileName: "Replay 2026-12-09 18-23-51.mp4",
    name: null,
    game: "VALORANT",
    savedAt: new Date(2026, 11, 9, 18, 23, 51).toISOString(),
    bytes: 61 * 1_048_576,
    isStarred: false,
    save: "saved",
    naming: null,
    listenMs: null,
    thumbnailUrl: null,
    ...overrides,
  };
}

describe("clipPhase", () => {
  it("shows naming first, since it happens while OBS is still saving", () => {
    expect(clipPhase(clip({ save: "saving", naming: "listening" }))).toBe("listening");
    expect(clipPhase(clip({ save: "saving", naming: "talking" }))).toBe("talking");
    expect(clipPhase(clip({ naming: "transcribing" }))).toBe("transcribing");
  });

  it("then the save", () => {
    expect(clipPhase(clip({ save: "saving" }))).toBe("saving");
    expect(clipPhase(clip({ save: "failed" }))).toBe("failed");
    expect(clipPhase(clip())).toBe("done");
  });

  it("keeps the toast up only while something is still happening", () => {
    expect(isClipBusy(clip({ save: "saving" }))).toBe(true);
    expect(isClipBusy(clip({ naming: "talking" }))).toBe(true);
    expect(isClipBusy(clip())).toBe(false);
    expect(isClipBusy(clip({ save: "failed" }))).toBe(false);
  });
});

describe("clipToOpen", () => {
  it("opens nothing for the first list after a connect", () => {
    expect(clipToOpen(null, [clip({ save: "saving", naming: "listening" })])).toBeNull();
  });

  it("opens a clip that has just started saving", () => {
    const fresh = clip({ id: "Replay new", save: "saving", naming: "listening" });
    expect(clipToOpen([clip()], [fresh, clip()])).toBe("Replay new");
  });

  it("ignores an old clip that only turned up now, such as a rescan", () => {
    expect(clipToOpen([], [clip()])).toBeNull();
  });

  it("opens a clip whose naming started again (Retry)", () => {
    const named = clip({ name: "jett ace" });
    expect(clipToOpen([named], [{ ...named, naming: "listening" }])).toBe(named.id);
  });

  it("opens a clip whose save failed", () => {
    const saving = clip({ save: "saving" });
    expect(clipToOpen([saving], [{ ...saving, save: "failed" }])).toBe(saving.id);
  });

  it("stays quiet while a clip it already showed moves on", () => {
    const listening = clip({ save: "saving", naming: "listening" });
    expect(clipToOpen([listening], [{ ...listening, naming: "talking" }])).toBeNull();
    expect(clipToOpen([listening], [{ ...listening, naming: null, name: "jett ace" }])).toBeNull();
  });

  it("prefers the newest when several qualify", () => {
    const newer = clip({ id: "Replay 2", save: "saving" });
    const older = clip({ id: "Replay 1", save: "saving" });
    expect(clipToOpen([], [newer, older])).toBe("Replay 2");
  });
});

describe("formatClipTime", () => {
  const now = new Date(2026, 11, 9, 20, 0);

  it("is just the time today", () => {
    expect(formatClipTime(new Date(2026, 11, 9, 18, 23).toISOString(), now)).toBe("6:23 PM");
  });

  it("says yesterday, then the date", () => {
    expect(formatClipTime(new Date(2026, 11, 8, 23, 5).toISOString(), now)).toBe("Yesterday 11:05 PM");
    expect(formatClipTime(new Date(2026, 11, 7, 9, 0).toISOString(), now)).toBe("Dec 7, 9:00 AM");
  });

  it("is empty for a time it can't read", () => {
    expect(formatClipTime("not a time", now)).toBe("");
  });
});

describe("formatClipSize", () => {
  it("is MB, then GB", () => {
    expect(formatClipSize(61 * 1_048_576)).toBe("61 MB");
    expect(formatClipSize(1_000)).toBe("1 MB");
    expect(formatClipSize(1.25 * 1024 * 1_048_576)).toBe("1.3 GB");
  });

  it("is nothing while unknown", () => {
    expect(formatClipSize(null)).toBeNull();
    expect(formatClipSize(0)).toBeNull();
  });
});

describe("clipTitle and clipDetails", () => {
  const now = new Date(2026, 11, 9, 20, 0);

  it("uses the name, or the time when there's none", () => {
    expect(clipTitle(clip({ name: "jett ace on haven" }), now)).toBe("jett ace on haven");
    expect(clipTitle(clip(), now)).toBe("Clip · 6:23 PM");
  });

  it("lists the game, the size, and the time for a named clip", () => {
    expect(clipDetails(clip({ name: "jett ace" }), now)).toBe("VALORANT · 61 MB · 6:23 PM");
    expect(clipDetails(clip({ game: null, bytes: null }), now)).toBe("");
  });
});
