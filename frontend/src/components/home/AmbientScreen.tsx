import type { PointerEvent } from "react";
import { useClock } from "../../hooks/useClock";
import { DiscordHealthDot } from "../discord/DiscordHealthDot";
import { MissedTextsBadge } from "../phone/MissedTextsBadge";
import { PhoneBattery } from "../phone/PhoneBattery";
import { formatClock } from "../../utils/clock";
import { swallowNextClick } from "../../utils/swallowClick";
import { Clock } from "./ClockWeather";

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
  /** Back to the home screen. */
  onWake: () => void;
  /** Back to the home screen with the missed list open. */
  onOpenMissed: () => void;
}

/**
 * The home screen's ambient mode, after a while without a touch: while something plays,
 * its cover large over a blurred copy of itself with the title, artist and a small
 * clock; otherwise a big clock and date over the theme's glow. A tap anywhere returns
 * home (and goes no further); a tap on the missed badge in the corner returns home with
 * the list open. The corner also keeps the phone's battery and Discord's health dot. Calls, message toasts and
 * text popups still appear above.
 */
export function AmbientScreen({ track, onWake, onOpenMissed }: AmbientScreenProps) {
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
      className="ambient-in fixed inset-0 z-[25] select-none overflow-hidden bg-black"
      onPointerDown={wake}
      role="button"
      aria-label="Back to the home screen"
    >
      {track ? <NowPlayingAmbient track={track} /> : <ClockAmbient />}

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

function ClockAmbient() {
  return (
    <div className="hub-bg flex h-full w-full items-center justify-center">
      <Clock />
    </div>
  );
}

function NowPlayingAmbient({ track }: { track: AmbientTrack }) {
  const { time, period } = formatClock(useClock());

  return (
    <div className="relative h-full w-full">
      {track.imageUrl ? (
        <div
          className="absolute inset-0 scale-125 bg-cover bg-center blur-3xl brightness-[0.45]"
          style={{ backgroundImage: `url(${track.imageUrl})` }}
          aria-hidden
        />
      ) : (
        <div className="hub-bg absolute inset-0" aria-hidden />
      )}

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
    </div>
  );
}
