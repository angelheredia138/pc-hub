import { useEffect, useRef, useState, type CSSProperties } from "react";
import { useSettings } from "../../context/SettingsContext";
import { BoboEmoteFace } from "./BoboEmote";
import { hasFreshLevels, pcLevels } from "../../hooks/usePcLevels";
import {
  BOP_REST,
  FACE_HEIGHT,
  FACE_WIDTH,
  HEADPHONE_COLOURS,
  bopLoudness,
  bopStep,
  bopVoice,
  bopTransform,
  easeBars,
  emoteFor,
  eyePath,
  glancesIn,
  type BoboMood,
} from "../../utils/bobo";

/** Props for the Bobo component. */
interface BoboProps {
  mood: BoboMood;
  /** His width in px; the height follows. */
  size: number;
  className?: string;
  /** A tap on him; leave it out and he ignores taps. */
  onTap?: () => void;
  /**
   * Music is playing: his headphones stay on whatever his mood, and he keeps bopping
   * when he's happy (a tap) or noticing something, not only in the music mood.
   */
  listening?: boolean;
  /** A text just came from a heart contact: little hearts float up around him. */
  hearts?: boolean;
}

/** Where each floating heart starts (in % of his box) and when, so they don't move as one. */
const HEARTS = [
  { left: -8, top: 55, delay: 0, size: 0.13 },
  { left: 98, top: 45, delay: 0.7, size: 0.11 },
  { left: 8, top: 10, delay: 1.4, size: 0.09 },
  { left: 86, top: 5, delay: 2.1, size: 0.12 },
  { left: 45, top: -20, delay: 2.8, size: 0.1 },
];

/** How many bands the equalizer shows, lowest first (the PC measures this many). */
const EQ_BANDS = 8;

/**
 * The equalizer behind him (SVG units, his face's box is 200 × 140): a still row of
 * bars, each band on both sides, bass in the middle and treble out at the edges.
 */
const EQ_STEP = 20;
const EQ_BAR_WIDTH = 13;
const EQ_LEFT = FACE_WIDTH / 2 - (EQ_STEP * (2 * EQ_BANDS - 1) + EQ_BAR_WIDTH) / 2;
const EQ_BOTTOM = 140;
const EQ_HEIGHT = 120;
/**
 * The equalizer's own box, just around its bars, so nothing is drawn outside it and
 * a shrinking bar leaves no trail.
 */
const EQ_BOX = { x: EQ_LEFT - 2, y: EQ_BOTTOM - EQ_HEIGHT - 2, width: FACE_WIDTH - 2 * (EQ_LEFT - 2), height: EQ_HEIGHT + 4 };
/** Which band each bar shows, left to right. */
const EQ_BAR_BANDS = [...Array(EQ_BANDS).keys()].reverse().concat([...Array(EQ_BANDS).keys()]);

/** How often (ms) the equalizer is redrawn: the levels come 30 times a second. */
const EQ_FRAME_MS = 1000 / 31;

/** A bar never drops below this much of its height, so it's always a bar. */
const BAR_FLOOR = 0.08;

/** How far (SVG units) he looks up at a new toast. */
const NOTICE_LOOK_UP = 12;

/** Where he looks (SVG units) while thinking: up and off to one side. */
const THINKING_LOOK: [number, number] = [14, -10];

const prefersReducedMotion = () =>
  typeof window !== "undefined" && window.matchMedia?.("(prefers-reduced-motion: reduce)").matches === true;

/**
 * Bobo, the hub's little face: two pill eyes in the theme's colour. He blinks every few
 * seconds and, when he's at ease, glances around; each mood reshapes his eyes (the shapes
 * morph, see `utils/bobo.ts`) and some move him: a shake for a call, a hop when happy,
 * headphones and a bop to music (to the song's own sound, as the PC hears it), slow
 * breathing when sleepy.
 *
 * The eyelids are the eyes' own outlines, never shapes painted over them, so nothing
 * around him is ever covered, whatever the background.
 */
export function Bobo({
  mood,
  size,
  className = "",
  onTap,
  listening = false,
  hearts = false,
}: BoboProps) {
  const { settings } = useSettings();
  const phones = HEADPHONE_COLOURS[settings.boboHeadphones ?? "charcoal"] ?? HEADPHONE_COLOURS.charcoal;
  const root = useRef<HTMLDivElement>(null);
  const eq = useRef<HTMLDivElement>(null);
  const [isBlinking, setIsBlinking] = useState(false);
  const [gaze, setGaze] = useState<[number, number]>([0, 0]);
  const glances = glancesIn(mood) && !prefersReducedMotion();
  const isSleepy = mood === "sleepy";
  // A kaomoji face while he feels something; it doesn't blink.
  const emote = emoteFor(mood, hearts);

  // Blinks every 2–6 s (slower when sleepy), now and then a double blink.
  useEffect(() => {
    const timers = new Set<ReturnType<typeof setTimeout>>();
    const later = (fn: () => void, ms: number) => {
      const t = setTimeout(() => {
        timers.delete(t);
        fn();
      }, ms);
      timers.add(t);
    };
    const blinkOnce = () => {
      setIsBlinking(true);
      later(() => setIsBlinking(false), 110);
    };
    const schedule = () =>
      later(
        () => {
          blinkOnce();
          if (Math.random() < 0.2) later(blinkOnce, 260);
          schedule();
        },
        isSleepy ? 5_000 + Math.random() * 4_000 : 2_000 + Math.random() * 4_000,
      );
    schedule();
    return () => timers.forEach(clearTimeout);
  }, [isSleepy]);

  // Glances around now and then while at ease; otherwise looks straight ahead.
  useEffect(() => {
    if (!glances) return;
    let timer: ReturnType<typeof setTimeout>;
    const schedule = () => {
      timer = setTimeout(
        () => {
          setGaze(
            Math.random() < 0.4 ? [0, 0] : [Math.round(Math.random() * 28 - 14), Math.round(Math.random() * 14 - 7)],
          );
          schedule();
        },
        1_500 + Math.random() * 2_500,
      );
    };
    schedule();
    return () => clearTimeout(timer);
  }, [glances]);

  // He bops to music, and keeps bopping when he's happy (a tap) or noticing something as it plays.
  const grooving = mood === "music" || (listening && (mood === "happy" || mood === "notice"));

  // Every frame while he grooves: his bop, and the equalizer behind him, both from the
  // PC's music levels while Spotify plays there; with none, he stands still and the bars
  // hide. Written straight to him and the bars, so nothing re-renders 60 times a second.
  useEffect(() => {
    const element = root.current;
    const group = eq.current;
    if (!grooving || !element || !group) return;
    const bars = [...group.querySelectorAll<HTMLDivElement>(".bobo-bar")];
    let lastDrawn = 0;
    let shown: number[] = new Array(EQ_BANDS).fill(0);
    let frame = 0;
    let first = true;
    let bop = BOP_REST;
    let lastFrame = performance.now();
    const still = prefersReducedMotion();
    const draw = (now: number) => {
      frame = requestAnimationFrame(draw);
      const live = hasFreshLevels();
      if (!still) {
        bop = live
          ? bopStep(bop, bopLoudness(pcLevels.levels), now - lastFrame, bopVoice(pcLevels.levels))
          : bopStep(bop, 0, now - lastFrame);
        element.style.transform = bopTransform(bop);
      }
      lastFrame = now;
      // The bars: 30 times a second is as often as the levels come.
      if (now - lastDrawn < EQ_FRAME_MS) return;
      lastDrawn = now;
      const target = live ? shown.map((_, band) => pcLevels.levels[band] ?? 0) : shown.map(() => 0);
      const next = easeBars(shown, target);
      bars.forEach((bar, i) => {
        const band = EQ_BAR_BANDS[i];
        if (Math.abs(next[band] - shown[band]) > 0.002 || first) {
          bar.style.transform = `scaleY(${(BAR_FLOOR + (1 - BAR_FLOOR) * next[band]).toFixed(3)})`;
        }
      });
      shown = next;
      first = false;
      group.style.opacity = live ? "1" : "0";
    };
    frame = requestAnimationFrame(draw);
    return () => {
      cancelAnimationFrame(frame);
      element.style.transform = "";
      group.style.opacity = "0";
    };
  }, [grooving]);

  // "bobo-listening" already means music is on (headphones), so being talked to has its own.
  const moodClass = mood === "listening" ? "bobo-listening-voice" : `bobo-${mood}`;
  const [gx, gy] = mood === "thinking" ? THINKING_LOOK : glances ? gaze : [0, 0];
  const lookUp = mood === "notice" ? -NOTICE_LOOK_UP : 0;

  return (
    <div className={`bobo-stage ${className}`} style={{ width: size, height: (size * FACE_HEIGHT) / FACE_WIDTH }}>
      {/* The equalizer: still, behind him, while he grooves in front of it. */}
      {/* Plain boxes, not SVG: the graphics chip stretches them without redrawing anything. */}
      <div
        ref={eq}
        className="bobo-eq bobo-bars"
        style={{
          left: `${(EQ_BOX.x / FACE_WIDTH) * 100}%`,
          top: `${(EQ_BOX.y / FACE_HEIGHT) * 100}%`,
          width: `${(EQ_BOX.width / FACE_WIDTH) * 100}%`,
          height: `${(EQ_BOX.height / FACE_HEIGHT) * 100}%`,
        }}
        aria-hidden
      >
        {EQ_BAR_BANDS.map((_, i) => (
          <div
            key={i}
            className="bobo-bar"
            style={{
              left: `${((EQ_LEFT + i * EQ_STEP - EQ_BOX.x) / EQ_BOX.width) * 100}%`,
              width: `${(EQ_BAR_WIDTH / EQ_BOX.width) * 100}%`,
              top: `${((EQ_BOTTOM - EQ_HEIGHT - EQ_BOX.y) / EQ_BOX.height) * 100}%`,
              height: `${(EQ_HEIGHT / EQ_BOX.height) * 100}%`,
            }}
          />
        ))}
      </div>
      <div
        ref={root}
        className={`bobo ${moodClass} ${listening ? "bobo-listening" : ""} ${grooving ? "bobo-grooving" : ""} ${onTap ? "cursor-pointer" : ""}`}
        style={{ width: "100%", height: "100%" }}
        onClick={onTap}
        role={onTap ? "button" : "img"}
        aria-label={onTap ? "Bobo" : `Bobo, ${mood}`}
      >
        <svg viewBox={`0 0 ${FACE_WIDTH} ${FACE_HEIGHT}`} width="100%" height="100%" overflow="visible" aria-hidden>
          {/* Headphones while music plays: a tall band arching well over his eyes, and a big
            cup on each side, set out from them. */}
          <g className="bobo-phones">
            <path
              d="M -23 64 C -23 -78 223 -78 223 64"
              fill="none"
              style={{ stroke: phones.band }}
              strokeWidth={10}
              strokeLinecap="round"
            />
            <rect x={-40} y={50} width={34} height={64} rx={15} style={{ fill: phones.cup }} />
            <rect x={206} y={50} width={34} height={64} rx={15} style={{ fill: phones.cup }} />
            <rect x={-31} y={60} width={16} height={44} rx={8} style={{ fill: phones.pad }} />
            <rect x={215} y={60} width={16} height={44} rx={8} style={{ fill: phones.pad }} />
          </g>
          <g className="bobo-gaze" style={{ transform: `translate(${gx}px, ${gy + lookUp}px)` }}>
            <g className="bobo-face">
              {emote && <BoboEmoteFace emote={emote} />}
              {!emote && (["left", "right"] as const).map((side) => (
                <g key={side} className="bobo-eye" style={isBlinking ? { transform: "scaleY(0.08)" } : undefined}>
                  <path
                    className="bobo-lid"
                    d={eyePath(mood, side)}
                    // As a CSS property too, so a mood change morphs the outline.
                    style={{ d: `path("${eyePath(mood, side)}")` } as CSSProperties}
                    // Hollow, like a 0: the outline drawn, not filled, as thick as his
                    // emoticon eyes.
                    fill="none"
                    stroke="var(--color-accent-light)"
                    strokeWidth={11}
                  />
                </g>
              ))}
            </g>
          </g>
          {isSleepy && (
            <g fill="var(--color-accent-light)" fontWeight={600}>
              <text className="bobo-z" x={172} y={34} fontSize={18}>
                z
              </text>
              <text className="bobo-z" x={182} y={20} fontSize={13} style={{ animationDelay: "1.5s" }}>
                z
              </text>
            </g>
          )}
        </svg>
      </div>
      {hearts &&
        HEARTS.map((h, i) => (
          <svg
            key={i}
            className="bobo-heart"
            viewBox="0 0 24 22"
            aria-hidden
            style={{
              left: `${h.left}%`,
              top: `${h.top}%`,
              width: size * h.size,
              animationDelay: `${h.delay}s`,
            }}
          >
            <path d="M12 21 C5 15 1 11 1 6.5 A5.5 5.5 0 0 1 12 4 A5.5 5.5 0 0 1 23 6.5 C23 11 19 15 12 21 Z" />
          </svg>
        ))}
    </div>
  );
}
