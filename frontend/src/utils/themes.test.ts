import { describe, expect, it } from "vitest";
import type { TileSetting } from "../models/settings";
import {
  DEFAULT_SETTINGS,
  THEMES,
  findTheme,
  glowFromPixels,
  hslToHex,
  moveTile,
  rgbToHsl,
  toggleTile,
  visibleTileIds,
} from "./themes";

const tiles: TileSetting[] = DEFAULT_SETTINGS.tiles;

/** Pixels (RGBA) of one colour, n times. */
function solid(r: number, g: number, b: number, n = 4, a = 255): number[] {
  return Array.from({ length: n }, () => [r, g, b, a]).flat();
}

describe("themes", () => {
  it("has unique ids, the original look first", () => {
    expect(new Set(THEMES.map((t) => t.id)).size).toBe(THEMES.length);
    expect(THEMES[0]).toMatchObject({ id: "classic", glow: "#1f2937" });
  });

  it("falls back to the original look for an unknown id", () => {
    expect(findTheme("ocean").name).toBe("Ocean");
    expect(findTheme("gone").id).toBe("classic");
  });
});

describe("tiles", () => {
  it("moves a tile one place either way", () => {
    expect(moveTile(tiles, 0, 1).map((t) => t.id)).toEqual(["discord", "music", "audio", "display", "power", "clips"]);
    expect(moveTile(tiles, 5, -1).map((t) => t.id)).toEqual(["music", "discord", "audio", "display", "clips", "power"]);
  });

  it("doesn't move a tile past either end", () => {
    expect(moveTile(tiles, 0, -1)).toBe(tiles);
    expect(moveTile(tiles, 5, 1)).toBe(tiles);
  });

  it("hides and shows a tile", () => {
    const hidden = toggleTile(tiles, "display");
    expect(visibleTileIds(hidden)).toEqual(["music", "discord", "audio", "power", "clips"]);
    expect(visibleTileIds(toggleTile(hidden, "display"))).toEqual(["music", "discord", "audio", "display", "power", "clips"]);
  });

  it("keeps the last shown tile", () => {
    const onlyPower = tiles.map((t) => ({ ...t, visible: t.id === "power" }));
    expect(toggleTile(onlyPower, "power")).toBe(onlyPower);
  });

  it("doesn't count Discord, which shows only during calls", () => {
    const powerAndDiscord = tiles.map((t) => ({ ...t, visible: t.id === "power" || t.id === "discord" }));
    expect(toggleTile(powerAndDiscord, "power")).toBe(powerAndDiscord);
    expect(visibleTileIds(toggleTile(powerAndDiscord, "discord"))).toEqual(["power"]);
  });
});

describe("album tint", () => {
  it("converts between RGB and HSL", () => {
    const [h, s, l] = rgbToHsl(255, 0, 0);
    expect([h, s, l]).toEqual([0, 1, 0.5]);
    expect(hslToHex(0, 1, 0.5)).toBe("#ff0000");
    expect(hslToHex(240, 1, 0.25)).toBe("#000080");
  });

  it("glows a dark version of the cover's colour", () => {
    const [h, , l] = rgbToHsl(...hexToRgb(glowFromPixels(solid(220, 40, 40))));
    expect(Math.round(h)).toBe(0);
    expect(l).toBeCloseTo(0.22, 1);
  });

  it("lets a little colour win over a lot of grey", () => {
    const pixels = [...solid(128, 128, 128, 40), ...solid(30, 90, 230, 4)];
    const [h] = rgbToHsl(...hexToRgb(glowFromPixels(pixels)));
    expect(h).toBeGreaterThan(200);
    expect(h).toBeLessThan(240);
  });

  it("gives a grey cover a neutral glow", () => {
    const [, s] = rgbToHsl(...hexToRgb(glowFromPixels(solid(90, 90, 90))));
    expect(s).toBe(0);
  });

  it("ignores transparent pixels, and copes with none", () => {
    expect(glowFromPixels(solid(255, 0, 0, 4, 0))).toBe("#1f2937");
    expect(glowFromPixels([])).toBe("#1f2937");
  });
});

function hexToRgb(hex: string): [number, number, number] {
  const n = Number.parseInt(hex.slice(1), 16);
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
}
