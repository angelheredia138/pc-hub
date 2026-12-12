import { useState, type PointerEvent } from "react";
import { useClock } from "../../hooks/useClock";
import { DiscordHealthDot } from "../discord/DiscordHealthDot";
import { MissedTextsBadge } from "../phone/MissedTextsBadge";
import { PhoneBattery } from "../phone/PhoneBattery";
import { formatClock } from "../../utils/clock";
import { swallowNextClick } from "../../utils/swallowClick";
import { Clock, SmallClock } from "./ClockWeather";
import { Bobo } from "../bobo/Bobo";
import { BoboCaption } from "../bobo/BoboCaption";
import { usePc } from "../../hooks/usePc";
import type { PcBoboMoment } from "../../models/pc";
import { CoverBackdrop } from "./CoverBackdrop";
import type { BoboMood } from "../../utils/bobo";

/** What's playing, for the ambient screen. */
export interface AmbientTrack {
  title: string;
  artist: string;
  imageUrl: string | null;
}

/** Props for the AmbientScreen component. */
interface AmbientScreenProps {
  /** What's playing right now, or null for the clock alone. */
  track: AmbientTrack | null;
  /** Bobo's mood, or null when he's turned off. */
  boboMood: BoboMood | null;
  /** Hearts around Bobo (a text from a heart contact). */
  boboHearts?: boolean;
  /**
   * Whether the background while a song plays is its blurred cover (Settings › Theme ›
   * Background with music, the same choice as home); otherwise the theme (tinted, if
   * the tint is on).
   */
  coverBackground: boolean;
  /** Music is playing: Bobo keeps his headphones on whatever his mood. */
  boboListening: boolean;
  /** Back to the home screen. */
  onWake: () => void;
  /** Back to the home screen with the missed list open. */
  onOpenMissed: () => void;
}

/**
 * The home screen's ambient mode, after a while without a touch. With Bobo on, it looks
 * like home without the tiles: Bobo big in the middle, the small clock at the top, and
 * while a song plays, its cover, title and artist small along the bottom. With him off:
 * the cover large with title and artist, or a big clock. The background follows the same
 * "Background with music" choice as home. A tap anywhere returns home (and goes no
 * further); a tap on the missed badge in the corner returns home with the list open. The
 * corner also keeps the phone's battery and Discord's health dot. Calls, message toasts
 * and text popups still appear above.
 */
export function AmbientScreen({
  track,
  boboMood,
  boboHearts = false,
  coverBackground,
  boboListening,
  onWake,
  onOpenMissed,
}: AmbientScreenProps) {
  const pc = usePc();
  const wake = () => {
    swallowNextClick();
    onWake();
  };

  const openMissed = (e: PointerEvent) => {
    e.stopPropagation();
    swallowNextClick();
    onOpenMissed();
  };

  return (
    <div
      className="ambient-in hub-bg fixed inset-0 z-[25] select-none overflow-hidden"
      onPointerDown={wake}
      role="button"
      aria-label="Back to the home screen"
    >
      {track && coverBackground && <CoverBackdrop imageUrl={track.imageUrl} />}

      <div className="relative h-full w-full">
        {boboMood ? (
          <BoboAmbient
            track={track}
            mood={boboMood}
            listening={boboListening}
            hearts={boboHearts}
            moment={pc.bobo?.moment ?? null}
            onOpenTexts={onOpenMissed}
          />
        ) : track ? (
          <NowPlayingAmbient track={track} />
        ) : (
          <div className="flex h-full items-center justify-center">
            <Clock />
          </div>
        )}
      </div>

      <div className="absolute right-6 top-5 flex items-center gap-3">
        <div onPointerDown={openMissed}>
          <MissedTextsBadge onOpen={() => {}} />
        </div>
        <PhoneBattery />
        <DiscordHealthDot />
      </div>
    </div>
  );
}

/** Bobo big in the middle, the small clock on top, and what's playing small along the bottom. */
function BoboAmbient({
  track,
  mood,
  listening,
  hearts,
  moment,
  onOpenTexts,
}: {
  track: AmbientTrack | null;
  mood: BoboMood;
  listening: boolean;
  hearts: boolean;
  moment: PcBoboMoment | null;
  onOpenTexts: () => void;
}) {
  // The clock steps aside while his caption needs its room.
  const [needsClock, setNeedsClock] = useState(false);
  return (
    <>
      {/* The clock steps aside when his caption needs the room. */}
      <div
        className={`absolute left-1/2 top-5 -translate-x-1/2 transition-opacity duration-300 ${moment && needsClock ? "opacity-0" : ""}`}
      >
        <SmallClock />
      </div>

      {/* Centred on the screen, not above the song: low enough that his headphones clear
          the clock, high enough to clear the song along the bottom. */}
      <div className="flex h-full items-center justify-center pt-4">
        <div className="relative">
          <Bobo mood={mood} size={track ? 250 : 290} listening={listening} hearts={hearts} />
          {/* What he says, over his headphones. A tap on its texts opens them; anywhere else wakes home. */}
          <div onPointerDown={(e) => moment?.texts?.length && e.stopPropagation()}>
            <BoboCaption moment={moment} onOpenTexts={onOpenTexts} withPhones={listening} onNeedsClockRoom={setNeedsClock} />
          </div>
        </div>
      </div>

      {track && (
        <div className="absolute bottom-5 left-1/2 flex max-w-[80%] -translate-x-1/2 items-center gap-5">
          {track.imageUrl && (
            <img
              src={track.imageUrl}
              alt=""
              className="h-24 w-24 shrink-0 rounded-2xl object-cover ring-1 ring-white/10"
              draggable={false}
            />
          )}
          <div className="min-w-0">
            <p className="truncate text-2xl font-semibold text-white">{track.title}</p>
            {track.artist && <p className="mt-0.5 truncate text-lg text-gray-300">{track.artist}</p>}
          </div>
        </div>
      )}
    </>
  );
}

/** Without Bobo: the cover large with the title, artist and a small clock. */
function NowPlayingAmbient({ track }: { track: AmbientTrack }) {
  const { time, period } = formatClock(useClock());

  return (
    <>
      <div className="relative flex h-full items-center gap-10 px-14">
        {track.imageUrl && (
          <img
            src={track.imageUrl}
            alt=""
            className="h-64 w-64 shrink-0 rounded-2xl object-cover shadow-2xl ring-1 ring-white/10"
            draggable={false}
          />
        )}
        <div className="min-w-0">
          <p className="line-clamp-3 text-4xl font-semibold leading-tight text-white">{track.title}</p>
          {track.artist && <p className="mt-3 truncate text-xl text-gray-300">{track.artist}</p>}
        </div>
      </div>

      <p className="absolute bottom-6 right-8 text-3xl font-light tabular-nums text-white/80">
        {time} <span className="text-lg text-white/60">{period}</span>
      </p>
    </>
  );
}
