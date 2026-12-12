import { useEffect, useLayoutEffect, useRef, useState } from "react";
import type { PcBoboMoment } from "../../models/pc";
import { captionContent, registerCaption } from "../../utils/boboVoice";

/**
 * How many texts the caption lists: one, the newest, so it fits over him on the hub's
 * small screen; a tap opens them all. (The toast shows more.)
 */
const CAPTION_TEXTS = 1;

/**
 * Where the caption's bottom edge sits, in % of his box's height from its bottom. With his
 * headphones on: just over the band (its top is ~48 face units above his box, of 140).
 * Without: just over his eyes, which leaves home's clock room above it. Both checked on
 * the hub at 800×480.
 */
const CAPTION_BOTTOM = { phones: "138%", bare: "113%" };

/** Above this line (px from the top of the screen) the caption would reach the clock. */
const CLOCK_LINE = 64;

/** The least room kept between the caption and the top of the screen. */
const TOP_MARGIN = 6;

/** Props for the BoboCaption component. */
interface BoboCaptionProps {
  /** The moment to show; null shows nothing. */
  moment: PcBoboMoment | null;
  /** A tap on the texts in an answer: opens the missed list. */
  onOpenTexts?: () => void;
  /** His headphones are on (music playing): the caption sits over them. */
  withPhones?: boolean;
  /**
   * Whether the clock above should step aside: with his headphones on, or when the caption
   * is too tall to fit under it. Told after each change.
   */
  onNeedsClockRoom?: (needs: boolean) => void;
}

/**
 * What Bobo says, as plain text just over his headphones, or over his eyes when he
 * has none on (under the clock, which fades only when the caption needs its room). A long caption that would leave the top of the screen (him sitting higher
 * over the song bar) is nudged down over his headband instead. "Listening…" while he takes a command, what he heard while he works on
 * it, then his answer ("Didn't catch that" when a wake came to nothing). For "texts from
 * …" it adds the newest. While it's on screen, his answers don't come as toasts.
 *
 * Put it inside the same `relative` box as {@link Bobo}: it places itself from his size.
 */
export function BoboCaption({ moment: given, onOpenTexts, withPhones = false, onNeedsClockRoom }: BoboCaptionProps) {
  useEffect(() => registerCaption(), []);

  // An answer he says out loud (or one that needs no words) isn't shown.
  const moment = given && given.caption !== false ? given : null;

  // Keep the last moment while the caption fades out, so it doesn't empty first.
  const [shown, setShown] = useState(moment);
  if (moment && moment !== shown) setShown(moment);
  const isOpen = moment !== null;

  const content = shown ? captionContent(shown) : null;
  const texts = shown?.phase === "reply" ? (shown.texts ?? []).slice(0, CAPTION_TEXTS) : [];

  // Keep it on screen: measured after each change, and set straight on the element.
  const box = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    const element = box.current;
    if (!element) return;
    element.style.transform = "translateX(-50%)";
    const top = element.getBoundingClientRect().top;
    if (top < TOP_MARGIN) element.style.transform = `translate(-50%, ${TOP_MARGIN - top}px)`;
    onNeedsClockRoom?.(moment !== null && (withPhones || top < CLOCK_LINE));
  });

  return (
    // The caption ends just over his headphones and grows upward.
    // In front of him: his headband would otherwise cross the text.
    <div ref={box} className="pointer-events-none absolute left-1/2 z-10 w-[19rem]" style={{ bottom: withPhones ? CAPTION_BOTTOM.phones : CAPTION_BOTTOM.bare, transform: "translateX(-50%)" }}>
      <div
        className={`bobo-caption flex flex-col items-center text-center ${isOpen ? "bobo-caption-open" : ""}`}
        aria-live="polite"
        aria-hidden={!isOpen}
      >
        {content && (
          <>
            <p
              className={`line-clamp-2 text-2xl font-semibold leading-tight ${content.isProblem ? "text-amber-200" : "text-white"} ${
                content.isWaiting ? "bobo-caption-waiting" : ""
              }`}
            >
              {content.text}
            </p>
            {content.heard && texts.length === 0 && (
              <p className="mt-0.5 max-w-full truncate text-lg text-gray-200">“{content.heard}”</p>
            )}
            {texts.length > 0 && (
              <button
                className="pointer-events-auto mt-0.5 flex max-w-full flex-col items-center focus:outline-none"
                onClick={(e) => {
                  e.stopPropagation();
                  onOpenTexts?.();
                }}
                aria-label="Open missed texts"
              >
                {texts.map((t, i) => (
                  <p key={i} className="max-w-full truncate text-base text-gray-200">
                    <span className="font-semibold text-white">{t.group ? `${t.from} · ${t.group}` : t.from}:</span>{" "}
                    {t.body}
                  </p>
                ))}
              </button>
            )}
          </>
        )}
      </div>
    </div>
  );
}
