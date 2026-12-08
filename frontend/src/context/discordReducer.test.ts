import { describe, it, expect } from "vitest";
import type { DiscordState } from "../models/discord";
import {
  DiscordActionType,
  describeConnection,
  discordHealth,
  discordReducer,
  initialDiscordState,
  selectDiscordView,
  type DiscordUiState,
} from "./discordReducer";

/** Builds a live, ready, idle state, varying only what a test cares about. */
function serverState(overrides: Partial<DiscordState> = {}): DiscordState {
  return {
    agent: { link: "connected", discord: "ready", lastSeenAt: null, user: null },
    isStale: false,
    selfMute: false,
    selfDeaf: false,
    connectionState: "disconnected",
    call: null,
    ongoingCalls: [],
    incomingCall: null,
    ...overrides,
  };
}

/** A UI state with the socket open and the given server state received. */
function live(overrides: Partial<DiscordState> = {}): DiscordUiState {
  return {
    ...initialDiscordState,
    isSocketOpen: true,
    server: serverState(overrides),
  };
}

describe("discordReducer", () => {
  it("replaces the server state whole on every push", () => {
    const first = discordReducer(initialDiscordState, {
      type: DiscordActionType.StateReceived,
      state: serverState({ selfMute: true }),
    });
    const second = discordReducer(first, {
      type: DiscordActionType.StateReceived,
      state: serverState({ selfMute: false }),
    });

    expect(second.server?.selfMute).toBe(false);
  });

  it("keeps the last state when the socket closes, but marks it stale and not live", () => {
    const closed = discordReducer(live({ selfMute: true }), {
      type: DiscordActionType.SocketChanged,
      isOpen: false,
    });
    const view = selectDiscordView(closed);

    expect(view.state?.selfMute).toBe(true);
    expect(view.isStale).toBe(true);
    expect(view.isLive).toBe(false);
    expect(view.status?.message).toMatch(/Reconnecting/);
  });

  it("is not live before the first push, and shows no status yet", () => {
    const view = selectDiscordView({ ...initialDiscordState, isSocketOpen: true });

    expect(view.isLive).toBe(false);
    expect(view.status).toBeNull();
  });

  it("sets and clears errors without touching state", () => {
    const errored = discordReducer(live(), { type: DiscordActionType.SetError, error: "nope" });
    expect(errored.error).toBe("nope");
    expect(errored.server).not.toBeNull();

    expect(discordReducer(errored, { type: DiscordActionType.ClearError }).error).toBeNull();
  });

  it("resets to nothing on logout", () => {
    expect(discordReducer(live(), { type: DiscordActionType.Reset })).toEqual(initialDiscordState);
  });
});

describe("selectDiscordView", () => {
  it("is live when connected, synced and ready", () => {
    const view = selectDiscordView(live());

    expect(view.isLive).toBe(true);
    expect(view.isStale).toBe(false);
    expect(view.status).toBeNull();
  });

  it("renders nothing at all when Discord control is disabled", () => {
    const view = selectDiscordView(live({ agent: { link: "disabled", discord: "unknown", lastSeenAt: null, user: null }, isStale: true }));

    expect(view.isDisabled).toBe(true);
    expect(view.isLive).toBe(false);
    expect(view.status).toBeNull();
  });

  it("treats the backend's own stale flag as not live", () => {
    expect(selectDiscordView(live({ isStale: true })).isLive).toBe(false);
  });

  it.each([
    ["offline", "unknown", /agent isn't running/],
    ["lost", "unknown", /unreachable/],
    ["connected", "notRunning", /isn't open/],
    ["connected", "needsAuthorization", /Re-authorize/],
    ["connected", "scopeRevoked", /withdrew/],
    ["connected", "connecting", /Connecting/],
  ] as const)("describes link %s / discord %s distinctly", (link, discord, message) => {
    const view = selectDiscordView(
      live({ agent: { link, discord, lastSeenAt: null, user: null }, isStale: link !== "connected" }),
    );

    expect(view.isLive).toBe(false);
    expect(view.status?.message).toMatch(message);
  });

  it("marks authorization problems as errors and outages as warnings", () => {
    const reauth = selectDiscordView(live({ agent: { link: "connected", discord: "needsAuthorization", lastSeenAt: null, user: null } }));
    const lost = selectDiscordView(live({ agent: { link: "lost", discord: "unknown", lastSeenAt: null, user: null }, isStale: true }));

    expect(reauth.status?.tone).toBe("error");
    expect(lost.status?.tone).toBe("warning");
  });
});

describe("discordHealth", () => {
  const healthOf = (link: DiscordState["agent"]["link"], discord: DiscordState["agent"]["discord"]) => {
    const view = selectDiscordView(
      live({ agent: { link, discord, lastSeenAt: null, user: null }, isStale: link !== "connected" }),
    );
    return discordHealth(view.state, view.status);
  };

  it.each([
    ["connected", "ready", "good"],
    ["connected", "connecting", "pending"],
    ["connected", "notRunning", "warning"],
    ["connected", "needsAuthorization", "error"],
    ["offline", "unknown", "off"],
    ["lost", "unknown", "off"],
  ] as const)("link %s / discord %s is %s", (link, discord, health) => {
    expect(healthOf(link, discord)).toBe(health);
  });

  it("shows no dot before the first push or when Discord control is off", () => {
    expect(discordHealth(null, null)).toBeNull();
    expect(healthOf("disabled", "unknown")).toBeNull();
  });
});

describe("describeConnection", () => {
  it("says nothing once audio flows or when idle", () => {
    expect(describeConnection("voiceConnected")).toBeNull();
    expect(describeConnection("disconnected")).toBeNull();
  });

  it("reports the joining sequence as connecting", () => {
    for (const state of ["awaitingEndpoint", "connecting", "authenticating", "voiceConnecting"] as const) {
      expect(describeConnection(state)).toBe("Connecting…");
    }
  });
});
