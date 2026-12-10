import type { ComponentType } from "react";
import { ChevronDown, ChevronUp, Clapperboard, Music, Power, Volume2 } from "lucide-react";
import { useSettings } from "../../context/SettingsContext";
import type { TileId } from "../../models/settings";
import { isLastAlwaysShown, moveTile, toggleTile } from "../../utils/themes";
import { Toggle } from "./Toggle";
import { DiscordIcon, DualMonitorIcon, type TileIconProps } from "../home/TileIcons";

const TILE_INFO: Record<TileId, { name: string; icon: ComponentType<TileIconProps> }> = {
  music: { name: "Music", icon: Music },
  discord: { name: "Discord", icon: DiscordIcon },
  audio: { name: "Audio", icon: Volume2 },
  display: { name: "Display", icon: DualMonitorIcon },
  power: { name: "Power", icon: Power },
  clips: { name: "Clips", icon: Clapperboard },
};

const arrowClass =
  "flex h-11 w-11 items-center justify-center rounded-full bg-white/10 text-white transition-colors active:bg-white/20 disabled:opacity-25 focus:outline-none focus:ring-2 focus:ring-accent";

/**
 * The home tiles: shown or hidden, and their order (left to right). Discord's tile
 * appears only during a call, wherever it is in the order.
 */
export function TilesSection() {
  const { settings, update } = useSettings();
  const tiles = settings.tiles;

  return (
    <ul className="flex flex-col gap-2">
      {tiles.map((tile, index) => {
        const { name, icon: Icon } = TILE_INFO[tile.id];
        return (
          <li
            key={tile.id}
            className={`flex h-14 items-center gap-3 rounded-xl bg-white/[0.07] pl-4 pr-2 ring-1 ring-white/10 ${
              tile.visible ? "" : "opacity-60"
            }`}
          >
            <Icon className="h-6 w-6 shrink-0 text-white" strokeWidth={1.75} />
            <div className="min-w-0 flex-1">
              <p className="font-semibold text-white">{name}</p>
              {tile.id === "discord" && <p className="text-xs text-gray-400">Only during a call</p>}
            </div>
            <Toggle
              checked={tile.visible}
              onChange={() => void update({ ...settings, tiles: toggleTile(tiles, tile.id) })}
              disabled={tile.visible && isLastAlwaysShown(tiles, tile.id)}
              label={`Show the ${name} tile`}
            />
            <button
              onClick={() => void update({ ...settings, tiles: moveTile(tiles, index, -1) })}
              disabled={index === 0}
              className={`ml-2 ${arrowClass}`}
              aria-label={`Move ${name} left`}
            >
              <ChevronUp className="h-5 w-5" aria-hidden />
            </button>
            <button
              onClick={() => void update({ ...settings, tiles: moveTile(tiles, index, 1) })}
              disabled={index === tiles.length - 1}
              className={arrowClass}
              aria-label={`Move ${name} right`}
            >
              <ChevronDown className="h-5 w-5" aria-hidden />
            </button>
          </li>
        );
      })}
    </ul>
  );
}
