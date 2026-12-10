import { describe, expect, it } from "vitest";
import type { PcAudio, PcDisplay, PcMedia, PcPower, PcState } from "../models/pc";
import {
  currentOutput,
  describePcStatus,
  displayTile,
  powerTile,
  initialPcState,
  nextOutput,
  outputName,
  PcActionType,
  pcReducer,
  selectPcView,
  liveClips,
} from "./pcReducer";

const speakers = { id: "sp", name: "XV240Y X1 (NVIDIA High Definition Audio)", label: "Speakers", isDefault: true };
const headphones = { id: "hp", name: "Headphones (High Definition Audio Device)", label: "Headphones", isDefault: false };
const monitor = { id: "m2", name: "24G1WG4 (NVIDIA High Definition Audio)", label: null, isDefault: false };

const audio: PcAudio = { outputs: [speakers, headphones, monitor], volume: 40, isMuted: false };

const media: PcMedia = {
  appName: "Chrome",
  title: "A video",
  artist: "A channel",
  albumTitle: null,
  isPlaying: true,
  canPlayPause: true,
  canNext: true,
  canPrevious: false,
  isSpotify: false,
  artworkUrl: "/api/pc/media/artwork?v=abc",
};

function pcState(overrides: Partial<PcState> = {}): PcState {
  return {
    agent: { link: "connected", lastSeenAt: null },
    isStale: false,
    audio,
    media,
    display: null,
    power: { canWake: true, wakeSentAt: null },
    clips: null,
    ...overrides,
  };
}

describe("selectPcView", () => {
  it("is live only with the stream open and a connected, synced agent", () => {
    const open = pcReducer(initialPcState, { type: PcActionType.SocketChanged, isOpen: true });
    const live = pcReducer(open, { type: PcActionType.StateReceived, state: pcState() });

    expect(selectPcView(live).isLive).toBe(true);
    expect(selectPcView(live).media?.title).toBe("A video");

    const lost = pcReducer(live, {
      type: PcActionType.StateReceived,
      state: pcState({ agent: { link: "lost", lastSeenAt: null }, isStale: true }),
    });
    const view = selectPcView(lost);
    expect(view.isLive).toBe(false);
    expect(view.status).toBe("PC asleep or off");
    // The last audio is kept for display, but nothing shows as playing.
    expect(view.audio?.volume).toBe(40);
    expect(view.media).toBeNull();
  });

  it("drops what's playing while the stream itself is down", () => {
    const live = pcReducer(
      { ...initialPcState, isSocketOpen: true },
      { type: PcActionType.StateReceived, state: pcState() },
    );
    const closed = pcReducer(live, { type: PcActionType.SocketChanged, isOpen: false });

    expect(selectPcView(closed).media).toBeNull();
    expect(selectPcView(closed).status).toBe("Reconnecting…");
  });
});

describe("describePcStatus", () => {
  it.each([
    ["offline", false, "PC agent off"],
    ["lost", true, "PC asleep or off"],
    ["disabled", true, "Not set up"],
    ["connected", true, "Syncing…"],
    ["connected", false, null],
  ] as const)("link %s, stale %s → %s", (link, isStale, message) => {
    expect(describePcStatus(pcState({ agent: { link, lastSeenAt: null }, isStale }), true)).toBe(message);
  });
});

describe("outputs", () => {
  it("names an output by its label, else Windows' name without the adapter", () => {
    expect(outputName(speakers)).toBe("Speakers");
    expect(outputName(monitor)).toBe("24G1WG4");
    expect(outputName({ ...monitor, name: "Speakers" })).toBe("Speakers");
  });

  it("finds the default", () => {
    expect(currentOutput(audio)?.id).toBe("sp");
    expect(currentOutput(null)).toBeNull();
  });

  it("flips between the labelled pair", () => {
    expect(nextOutput(audio)?.id).toBe("hp");

    const onHeadphones = {
      ...audio,
      outputs: [{ ...speakers, isDefault: false }, { ...headphones, isDefault: true }, monitor],
    };
    expect(nextOutput(onHeadphones)?.id).toBe("sp");
  });

  it("goes to the first of the pair from an unlabelled output", () => {
    const onMonitor = {
      ...audio,
      outputs: [{ ...speakers, isDefault: false }, headphones, { ...monitor, isDefault: true }],
    };
    expect(nextOutput(onMonitor)?.id).toBe("sp");
  });

  it("cycles through every output when nothing is labelled", () => {
    const unlabelled = {
      ...audio,
      outputs: audio.outputs.map((o) => ({ ...o, label: null })),
    };
    expect(nextOutput(unlabelled)?.id).toBe("hp");
  });

  it("has nowhere to go with one output", () => {
    expect(nextOutput({ ...audio, outputs: [speakers] })).toBeNull();
    expect(nextOutput(null)).toBeNull();
  });
});

describe("powerTile", () => {
  const power: PcPower = { canWake: true, wakeSentAt: null };

  it("is on while live", () => {
    expect(powerTile({ isLive: true, link: "connected", power })).toEqual({ kind: "on", label: "On", detail: "On", tapWakes: false });
  });

  it("offers to turn the PC on when it's off", () => {
    expect(powerTile({ isLive: false, link: "lost", power })).toMatchObject({ kind: "off", tapWakes: true });
    expect(powerTile({ isLive: false, link: "lost", power: { ...power, canWake: false } })).toMatchObject({
      detail: "Off",
      tapWakes: false,
    });
  });

  it("says waking after a wake packet, and offers nothing more", () => {
    const waking = { ...power, wakeSentAt: "2026-12-04T22:00:00Z" };
    expect(powerTile({ isLive: false, link: "lost", power: waking })).toEqual({
      kind: "waking",
      label: "Waking…",
      detail: "Waking…",
      tapWakes: false,
    });
  });

  it("can still wake when only the agent is off", () => {
    expect(powerTile({ isLive: false, link: "offline", power })).toMatchObject({ kind: "agentOff", tapWakes: true });
  });

  it("knows nothing before the first push", () => {
    expect(powerTile({ isLive: false, link: null, power: null })).toMatchObject({ kind: "unknown", tapWakes: false });
  });
});

describe("displayTile", () => {
  const both: PcDisplay = { secondName: "24G1WG4", isConnected: true, isActive: true };
  const live = { isLive: true, status: null };

  it("toggles between both screens and main only", () => {
    expect(displayTile({ ...live, display: both }, null)).toEqual({ detail: "Both", target: "mainOnly", isMainOnly: false });
    expect(displayTile({ ...live, display: { ...both, isActive: false } }, null)).toEqual({
      detail: "Main only",
      target: "both",
      isMainOnly: true,
    });
  });

  it("shows a switch in flight and takes no second tap", () => {
    expect(displayTile({ ...live, display: both }, "mainOnly")).toMatchObject({ detail: "→ Main only", target: null });
  });

  it("does nothing with the second monitor unplugged or not set up", () => {
    expect(displayTile({ ...live, display: { ...both, isConnected: false, isActive: false } }, null)).toMatchObject({
      detail: "One screen",
      target: null,
    });
    expect(displayTile({ ...live, display: null }, null)).toMatchObject({ detail: "Not set up", target: null });
  });

  it("says why while the PC isn't live", () => {
    expect(displayTile({ isLive: false, status: "PC asleep or off", display: both }, null)).toMatchObject({
      detail: "PC asleep or off",
      target: null,
    });
  });
});

describe("liveClips", () => {
  const listening = {
    id: "Replay 1",
    fileName: "Replay 1.mp4",
    name: null,
    game: "VALORANT",
    savedAt: "2026-12-09T18:23:51-06:00",
    bytes: null,
    isStarred: false,
    save: "saving" as const,
    naming: "listening" as const,
    listenMs: 3000,
    thumbnailUrl: null,
  };

  it("passes live clips through", () => {
    const clips = { isConnected: true, items: [listening] };
    expect(liveClips(clips, true)).toBe(clips);
  });

  it("keeps the list when not live, but nothing can change and nothing is being named", () => {
    const stale = liveClips({ isConnected: true, items: [listening] }, false)!;
    expect(stale.isConnected).toBe(false);
    expect(stale.items[0]).toMatchObject({ id: "Replay 1", naming: null, listenMs: null });
  });

  it("is nothing before any clips are known", () => {
    expect(liveClips(null, false)).toBeNull();
  });
});
