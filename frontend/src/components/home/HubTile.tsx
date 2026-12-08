import { useRef, type ComponentType } from "react";
import { ArrowLeftRight, MoreHorizontal } from "lucide-react";
import type { TileIconProps } from "./TileIcons";

/** How long a press must last to count as a long press. */
const LONG_PRESS_MS = 500;

/** A small quick action pinned to a tile's corner, such as "switch to headphones". */
export interface TileBadge {
  /** What it switches to; drawn small beside a swap arrow. */
  icon: ComponentType<TileIconProps>;
  /** What it does, for screen readers ("Switch to Headphones"). */
  label: string;
  /** Without it the badge is shown dimmed and does nothing. */
  onClick?: () => void;
}

/** Props for the HubTile component. */
interface HubTileProps {
  /** The icon, which also carries the state (headphones or speakers, one screen or two). */
  icon: ComponentType<TileIconProps>;
  /** What the tile is, for screen readers; not shown. */
  label: string;
  /** Its state ("Headphones", "Off · tap to turn on"), for screen readers; not shown. */
  detail?: string;
  /** What a tap does. Without it the tile is shown dimmed and does nothing. */
  onClick?: () => void;
  /**
   * A second action, for a tile whose tap acts on the spot: a "⋯" in the corner, and a
   * long press anywhere on the tile, both do it. Typically "open the full view".
   */
  onMore?: () => void;
  /** What the "⋯" button is called for screen readers, such as "Audio settings". */
  moreLabel?: string;
  /** A quick action in the corner instead of "⋯" (the tap then opens the full view). */
  badge?: TileBadge;
  /** Highlights the tile, for a tile showing an "on" state. */
  isActive?: boolean;
  /** Pulses the icon while something is under way (switching, waking). */
  isBusy?: boolean;
}

/**
 * One slim home-screen tile: just an icon, which carries the state, on a tile that is
 * highlighted while on. A tile either opens a screen or acts on the spot; one with
 * nothing to do is dimmed.
 */
export function HubTile({ icon: Icon, label, detail, onClick, onMore, moreLabel, badge, isActive, isBusy }: HubTileProps) {
  const pressTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const longPressed = useRef(false);

  const cancelPress = () => {
    if (pressTimer.current !== null) {
      clearTimeout(pressTimer.current);
      pressTimer.current = null;
    }
  };

  const startPress = () => {
    longPressed.current = false;
    if (!onMore) {
      return;
    }

    cancelPress();
    pressTimer.current = setTimeout(() => {
      longPressed.current = true;
      onMore();
    }, LONG_PRESS_MS);
  };

  const handleClick = () => {
    // The long press already did its thing; the click that follows release must not.
    if (longPressed.current) {
      longPressed.current = false;
      return;
    }
    onClick?.();
  };

  return (
    <div className="relative">
      <button
        onClick={handleClick}
        onPointerDown={startPress}
        onPointerUp={cancelPress}
        onPointerLeave={cancelPress}
        onPointerCancel={cancelPress}
        onContextMenu={(e) => onMore && e.preventDefault()}
        disabled={!onClick}
        aria-label={detail ? `${label}: ${detail}` : label}
        className={`flex h-14 w-full items-center justify-center rounded-2xl ring-1 transition-transform select-none active:scale-[0.97] focus:outline-none focus:ring-2 focus:ring-accent disabled:opacity-40 disabled:active:scale-100 ${
          isActive ? "bg-accent/15 ring-accent/40" : "bg-white/[0.07] ring-white/10"
        }`}
      >
        <Icon
          className={`h-7 w-7 ${isActive ? "text-accent-light" : "text-white"} ${isBusy ? "animate-pulse" : ""}`}
          strokeWidth={1.75}
        />
      </button>

      {badge && <CornerBadge badge={badge} />}

      {onMore && !badge && (
        // A finger-sized target in the corner; the glyph itself stays small.
        <button
          onClick={onMore}
          className="absolute right-0 top-0 flex h-10 w-10 items-start justify-end rounded-tr-2xl p-1.5 text-gray-400 transition-colors hover:text-white focus:outline-none focus:ring-2 focus:ring-accent"
          aria-label={moreLabel ?? `${label} settings`}
        >
          <MoreHorizontal className="h-4 w-4" aria-hidden />
        </button>
      )}
    </div>
  );
}

/** A tile's corner action: a small pill with a swap arrow and what it switches to. */
function CornerBadge({ badge }: { badge: TileBadge }) {
  const { icon: Icon, label, onClick } = badge;
  return (
    // A finger-sized target in the corner; the pill itself stays small.
    <button
      onClick={onClick}
      disabled={!onClick}
      className="group absolute right-0 top-0 flex h-11 w-16 items-start justify-end rounded-tr-2xl p-1.5 focus:outline-none"
      aria-label={label}
    >
      <span className="flex items-center gap-0.5 rounded-full bg-black/45 px-1.5 py-1 text-gray-200 ring-1 ring-white/15 transition-transform group-active:scale-90 group-focus-visible:ring-2 group-focus-visible:ring-accent group-disabled:opacity-40">
        <ArrowLeftRight className="h-3 w-3" strokeWidth={2.25} aria-hidden />
        <Icon className="h-3.5 w-3.5" strokeWidth={2} />
      </span>
    </button>
  );
}
