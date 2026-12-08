import { useEffect, useState } from "react";
import { useDiscord } from "../../hooks/useDiscord";
import { discordHealth, type DiscordHealth } from "../../context/discordReducer";
import { DiscordIcon } from "../home/TileIcons";

/** How long the reason stays up after a tap. */
const REASON_MS = 4_000;

const DOT: Record<DiscordHealth, string> = {
  good: "bg-spotify-green",
  pending: "animate-pulse bg-amber-400",
  warning: "bg-amber-400",
  error: "bg-red-500",
  off: "bg-gray-500",
};

/**
 * Discord's health as a small logo with a coloured dot, instead of a message that stays
 * on screen: green live, amber connecting or not open, red needs re-authorizing, grey
 * PC or agent off. A tap shows the reason for a few seconds. Absent when Discord
 * control is switched off.
 */
export function DiscordHealthDot() {
  const discord = useDiscord();
  const health = discordHealth(discord.state, discord.status);
  const [showReason, setShowReason] = useState(false);

  useEffect(() => {
    if (!showReason) {
      return;
    }
    const timer = setTimeout(() => setShowReason(false), REASON_MS);
    return () => clearTimeout(timer);
  }, [showReason]);

  if (!health) {
    return null;
  }

  const reason = discord.status?.message ?? "Discord is connected";

  return (
    <div className="relative">
      <button
        onClick={() => setShowReason((shown) => !shown)}
        className="flex h-10 items-center gap-1.5 rounded-full px-2.5 text-gray-400 focus:outline-none focus:ring-2 focus:ring-accent"
        aria-label={`Discord: ${reason}`}
      >
        <DiscordIcon className="h-4 w-4" />
        <span className={`h-2.5 w-2.5 rounded-full ${DOT[health]}`} aria-hidden="true" />
      </button>

      {showReason && (
        <p
          role="status"
          className="absolute right-0 top-full z-30 mt-1 w-max max-w-64 rounded-xl bg-black/85 px-3 py-2 text-right text-sm text-gray-200 shadow-lg ring-1 ring-white/10"
        >
          {reason}
        </p>
      )}
    </div>
  );
}
