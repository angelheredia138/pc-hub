import type { HubSettings, TileId, TileSetting } from "../models/settings";

/** A colour theme: the accent for things that are on, and the glow at the top of the screen. */
export interface Theme {
  id: string;
  name: string;
  /** Tiles that are on, focus rings, slider fills. */
  accent: string;
  /** The accent for text and icons on dark (a step lighter). */
  accentLight: string;
  /** The background glow at the top of the screen, fading to black. */
  glow: string;
}

/** The themes on offer. The first is the original look. */
export const THEMES: readonly Theme[] = [
  { id: "classic", name: "Classic", accent: "#22c55e", accentLight: "#4ade80", glow: "#1f2937" },
  { id: "forest", name: "Forest", accent: "#22c55e", accentLight: "#4ade80", glow: "#0f3b29" },
  { id: "ocean", name: "Ocean", accent: "#3b82f6", accentLight: "#60a5fa", glow: "#0c2c55" },
  { id: "aqua", name: "Aqua", accent: "#14b8a6", accentLight: "#2dd4bf", glow: "#073f3b" },
  { id: "violet", name: "Violet", accent: "#8b5cf6", accentLight: "#a78bfa", glow: "#2b1858" },
  { id: "rose", name: "Rose", accent: "#f43f5e", accentLight: "#fb7185", glow: "#4c0f24" },
  { id: "sunset", name: "Sunset", accent: "#f97316", accentLight: "#fb923c", glow: "#4a1f0a" },
  { id: "mono", name: "Mono", accent: "#d4d4d8", accentLight: "#f4f4f5", glow: "#27272a" },
];

/** The theme with this id, or the original look for an id it doesn't know. */
export function findTheme(id: string): Theme {
  return THEMES.find((t) => t.id === id) ?? THEMES[0];
}

/** Sets the theme's colours on the page; every themed element follows. */
export function applyTheme(theme: Theme, glow: string = theme.glow): void {
  const style = document.documentElement.style;
  style.setProperty("--color-accent", theme.accent);
  style.setProperty("--color-accent-light", theme.accentLight);
  style.setProperty("--hub-glow", glow);
}

/** The settings before the Pi has answered: the original look, every tile. */
export const DEFAULT_SETTINGS: HubSettings = {
  theme: "classic",
  albumTint: false,
  coverBackground: false,
  bobo: true,
  boboHeadphones: "charcoal",
  tiles: (["music", "discord", "audio", "display", "clips", "power"] as TileId[]).map((id) => ({ id, visible: true })),
  ambientMinutes: 2,
  pcSounds: true,
  boboVoice: true,
};

/** The ambient delays offered in Settings, in minutes; 0 is off. */
export const AMBIENT_CHOICES = [0, 1, 2, 5, 10] as const;

// ── Tiles ──

/** Moves the tile at `index` one place earlier (-1) or later (+1); out of range does nothing. */
export function moveTile(tiles: TileSetting[], index: number, delta: -1 | 1): TileSetting[] {
  const target = index + delta;
  if (index < 0 || index >= tiles.length || target < 0 || target >= tiles.length) {
    return tiles;
  }

  const next = [...tiles];
  [next[index], next[target]] = [next[target], next[index]];
  return next;
}

/**
 * Whether a tile is the last one home would always show, which can't be hidden.
 * Discord doesn't count: it shows only during a call.
 */
export function isLastAlwaysShown(tiles: TileSetting[], id: TileId): boolean {
  const always = tiles.filter((t) => t.visible && t.id !== "discord");
  return always.length === 1 && always[0].id === id;
}

/** Shows or hides a tile. The last always-shown tile can't be hidden: home would have none. */
export function toggleTile(tiles: TileSetting[], id: TileId): TileSetting[] {
  const tile = tiles.find((t) => t.id === id);
  if (!tile || (tile.visible && isLastAlwaysShown(tiles, id))) {
    return tiles;
  }

  return tiles.map((t) => (t.id === id ? { ...t, visible: !t.visible } : t));
}

/** The ids of the tiles to show, in order. */
export function visibleTileIds(tiles: TileSetting[]): TileId[] {
  return tiles.filter((t) => t.visible).map((t) => t.id);
}

// ── Album tint ──

/**
 * A dark, colourful glow from a picture's pixels (RGBA, as a canvas gives them):
 * saturated pixels count most, so a mostly-grey cover with a red logo glows red. A
 * picture with no colour to speak of gets a neutral glow.
 */
export function glowFromPixels(pixels: ArrayLike<number>): string {
  let r = 0;
  let g = 0;
  let b = 0;
  let weight = 0;

  for (let i = 0; i + 3 < pixels.length; i += 4) {
    if (pixels[i + 3] < 128) {
      continue;
    }

    const [, s, l] = rgbToHsl(pixels[i], pixels[i + 1], pixels[i + 2]);
    // Colourful and neither near-black nor near-white.
    const w = s * s * (1 - Math.abs(l - 0.5) * 2) + 0.0001;
    r += pixels[i] * w;
    g += pixels[i + 1] * w;
    b += pixels[i + 2] * w;
    weight += w;
  }

  if (weight === 0) {
    return findTheme("classic").glow;
  }

  const [h, s] = rgbToHsl(r / weight, g / weight, b / weight);
  if (s < 0.12) {
    return hslToHex(h, s, 0.16);
  }

  return hslToHex(h, Math.min(Math.max(s, 0.45), 0.8), 0.22);
}

/** RGB 0–255 to hue 0–360, saturation and lightness 0–1. */
export function rgbToHsl(r: number, g: number, b: number): [number, number, number] {
  const rn = r / 255;
  const gn = g / 255;
  const bn = b / 255;
  const max = Math.max(rn, gn, bn);
  const min = Math.min(rn, gn, bn);
  const l = (max + min) / 2;
  if (max === min) {
    return [0, 0, l];
  }

  const d = max - min;
  const s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
  let h: number;
  if (max === rn) {
    h = (gn - bn) / d + (gn < bn ? 6 : 0);
  } else if (max === gn) {
    h = (bn - rn) / d + 2;
  } else {
    h = (rn - gn) / d + 4;
  }

  return [h * 60, s, l];
}

/** Hue 0–360, saturation and lightness 0–1, to "#rrggbb". */
export function hslToHex(h: number, s: number, l: number): string {
  const a = s * Math.min(l, 1 - l);
  const channel = (n: number) => {
    const k = (n + h / 30) % 12;
    const value = l - a * Math.max(-1, Math.min(k - 3, 9 - k, 1));
    return Math.round(value * 255)
      .toString(16)
      .padStart(2, "0");
  };
  return `#${channel(0)}${channel(8)}${channel(4)}`;
}
