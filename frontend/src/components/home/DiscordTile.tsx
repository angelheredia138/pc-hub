import { PhoneOff } from "lucide-react";
import { useDiscord } from "../../hooks/useDiscord";
import { SelfControls } from "../discord/SelfControls";

/**
 * Whether the home screen has a Discord tile right now: only during a call. Out of a
 * call there is nothing on it to do (calls are joined on the PC), so it steps aside.
 */
// eslint-disable-next-line react-refresh/only-export-components
export function useDiscordTileShown(): boolean {
  const discord = useDiscord();
  return !discord.isDisabled && discord.state?.call != null;
}

/**
 * The home screen's Discord tile, shown during a call: a highlighted tile with just the
 * three buttons, mute, deafen and leave. Who is in the call shows in the top-left box,
 * which also opens the call sheet, so the tile carries no logo or words.
 */
export function DiscordTile() {
  const discord = useDiscord();
  const state = discord.isDisabled ? null : discord.state;
  const call = state?.call ?? null;

  if (!state || !call) {
    return null;
  }

  return (
    <div
      className={`flex h-14 w-full min-w-0 items-center justify-evenly gap-1 rounded-2xl bg-accent/15 px-1.5 ring-1 ring-accent/40 ${
        discord.isStale ? "opacity-60" : ""
      }`}
    >
      <SelfControls
        selfMute={state.selfMute}
        selfDeaf={state.selfDeaf}
        isLive={discord.isLive}
        onMute={discord.setSelfMute}
        onDeafen={discord.setSelfDeafen}
        sizeClassName="h-9 w-9"
      />
      <button
        onClick={() => void discord.leave()}
        disabled={!discord.isLive}
        className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-red-600 text-white transition-colors hover:bg-red-500 disabled:opacity-40 focus:outline-none focus:ring-2 focus:ring-red-400"
        aria-label="Leave the call"
      >
        <PhoneOff className="h-5 w-5" />
      </button>
    </div>
  );
}
