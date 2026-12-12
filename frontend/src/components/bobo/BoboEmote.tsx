import type { BoboEmote } from "../../utils/bobo";

/** Eye strokes, in the theme's eye colour. No mouth: Bobo is only eyes. */
const EYES = {
  fill: "none",
  stroke: "var(--color-accent-light)",
  strokeWidth: 11,
  strokeLinecap: "round",
  strokeLinejoin: "round",
} as const;

/** ^: a sharp caret. */
const caret = (cx: number) => `M${cx - 24} 84 L${cx} 50 L${cx + 24} 84`;

/** u: an open cup. */
const cup = (cx: number) => `M${cx - 22} 52 V66 Q${cx - 22} 90 ${cx} 90 Q${cx + 22} 90 ${cx + 22} 66 V52`;

/** > and <, squeezed shut. */
const squeeze = "M30 50 L66 70 L30 90 M170 50 L134 70 L170 90";

/**
 * @: a small round "a" (a ring and its stem on the right) inside a big ring that's open
 * at the bottom right, where the stem's tail runs out into it.
 */
const at = (cx: number, cy = 70) =>
  `M${cx - 10} ${cy} a10 10 0 1 0 20 0 a10 10 0 1 0 -20 0 ` +
  `M${cx + 10} ${cy - 10} V${cy + 5} Q${cx + 10} ${cy + 12} ${cx + 17} ${cy + 12} Q${cx + 26} ${cy + 11} ${cx + 26} ${cy} ` +
  `A26 26 0 1 0 ${cx + 14} ${cy + 22}`;

/**
 * Bobo's emoticon eyes, drawn in place of his normal ones while he feels something (they
 * don't blink): ^ ^ happy (a tap, music), u u sad (couldn't do it, a dying phone), > < for
 * a heart contact's text (with the hearts), @ @ when he didn't understand. Drawn in the
 * same 200×140 box as his eyes.
 */
export function BoboEmoteFace({ emote }: { emote: BoboEmote }) {
  switch (emote) {
    case "joy":
    case "music":
      return <path d={`${caret(50)} ${caret(150)}`} {...EYES} />;
    case "cry":
    case "sob":
      return <path d={`${cup(50)} ${cup(150)}`} {...EYES} />;
    case "love":
      return <path d={squeeze} {...EYES} />;
    case "confused":
      // Dizzy: each @ spins on the spot.
      return (
        <>
          <path className="bobo-spin" d={at(50)} {...EYES} strokeWidth={7} />
          <path className="bobo-spin" d={at(150)} {...EYES} strokeWidth={7} />
        </>
      );
  }
}
