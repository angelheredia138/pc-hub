import { useRef, type PointerEvent } from "react";
import { Headphones, Speaker, VolumeX } from "lucide-react";
import { usePc } from "../../hooks/usePc";
import type { MasterVolume } from "../../hooks/useMasterVolume";
import { currentOutput, outputName } from "../../context/pcReducer";
import { outputIcon } from "../audio/OutputList";
import { verticalSliderValueAt } from "../../utils/sliderGesture";

/** The thumb's diameter; its centre travels from half a thumb in at each end. */
const THUMB_PX = 22;

/** Props for the PcVolumeSlider component. */
interface PcVolumeSliderProps {
  /** The PC's master volume (useMasterVolume). */
  master: MasterVolume;
  className?: string;
}

/**
 * The PC's master volume as an upright slider on the home screen's right edge, apart
 * from the now-playing bar's slider (which is Spotify's own). The percentage sits on
 * top; the current output's icon (speaker or headphones) at the bottom mutes and
 * unmutes. Touching anywhere on the track jumps there and a drag follows the finger.
 * The caller shows it only while the PC's volume is available.
 */
export function PcVolumeSlider({ master, className = "" }: PcVolumeSliderProps) {
  const { audio } = usePc();
  const trackRef = useRef<HTMLDivElement>(null);
  const dragging = useRef(false);

  const output = currentOutput(audio);
  const isHeadphones = outputIcon(output) === Headphones;
  const volume = master.volume;
  const fill = master.isMuted ? "var(--color-gray-500)" : "var(--color-accent)";
  // The thumb's centre, from the bottom of the track.
  const centre = `calc((100% - ${THUMB_PX}px) * ${volume / 100} + ${THUMB_PX / 2}px)`;

  const follow = (e: PointerEvent<HTMLDivElement>) => {
    const track = trackRef.current;
    if (!track) return;
    const rect = track.getBoundingClientRect();
    master.onVolumeChange(verticalSliderValueAt(e.clientY, rect.top, rect.height, THUMB_PX));
  };

  const start = (e: PointerEvent<HTMLDivElement>) => {
    e.currentTarget.setPointerCapture(e.pointerId);
    dragging.current = true;
    follow(e);
  };

  const move = (e: PointerEvent<HTMLDivElement>) => {
    if (dragging.current) follow(e);
  };

  const stop = () => {
    dragging.current = false;
  };

  const name = output ? outputName(output) : "PC";

  return (
    <div className={`flex w-14 flex-col items-center gap-1 ${className}`}>
      <span className="text-sm font-medium tabular-nums text-gray-300">{volume}%</span>

      <div
        ref={trackRef}
        className="relative flex w-full min-h-0 flex-1 cursor-pointer justify-center"
        style={{ touchAction: "none" }}
        onPointerDown={start}
        onPointerMove={move}
        onPointerUp={stop}
        onPointerCancel={stop}
        role="slider"
        aria-label={`PC volume (${name})`}
        aria-orientation="vertical"
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={volume}
        tabIndex={0}
        onKeyDown={(e) => {
          if (e.key === "ArrowUp") master.onVolumeChange(Math.min(100, volume + 5));
          if (e.key === "ArrowDown") master.onVolumeChange(Math.max(0, volume - 5));
        }}
      >
        <div className="relative h-full w-2.5 rounded-full bg-gray-600">
          <div className="absolute inset-x-0 bottom-0 rounded-full" style={{ height: centre, background: fill }} />
        </div>
        <div
          className="pointer-events-none absolute left-1/2 rounded-full bg-white shadow-[0_1px_4px_rgb(0_0_0/0.5)]"
          style={{
            width: THUMB_PX,
            height: THUMB_PX,
            bottom: `calc(${centre} - ${THUMB_PX / 2}px)`,
            transform: "translateX(-50%)",
          }}
          aria-hidden
        />
      </div>

      <button
        onClick={master.onMuteToggle}
        className="flex h-10 w-10 items-center justify-center rounded-full text-gray-300 active:scale-95 focus:outline-none focus:ring-2 focus:ring-accent"
        aria-label={master.isMuted ? `Unmute the PC (${name})` : `Mute the PC (${name})`}
      >
        {master.isMuted ? (
          <VolumeX className="h-5 w-5" aria-hidden />
        ) : isHeadphones ? (
          <Headphones className="h-5 w-5" aria-hidden />
        ) : (
          <Speaker className="h-5 w-5" aria-hidden />
        )}
      </button>
    </div>
  );
}
