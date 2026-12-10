import { type ChangeEvent, type CSSProperties, type PointerEvent, useCallback, useRef } from "react";
import { Music, Volume2, VolumeX } from "lucide-react";
import { classifyGesture, sliderValueAt } from "../../utils/sliderGesture";

/** The touch slider's thumb width (index.css, .volume-slider-touch). */
const TOUCH_THUMB_PX = 22;

/** Props for the VolumeControl component. */
interface VolumeControlProps {
  /** Current volume value (0–100). */
  volume: number;
  /** Whether playback is muted. */
  isMuted: boolean;
  /** Called when the slider value changes. */
  onVolumeChange: (newVolume: number) => void;
  /** Called when the mute/unmute button is clicked. */
  onMuteToggle: () => void;
  /**
   * "compact" is the slim hover-revealed slider of the player; "touch" is thicker with
   * an always-visible thumb, for dragging with a finger on the home screen; "wide" is
   * "touch" filling its container, for the Audio sheet, where it sits in scrolling
   * lists: a vertical swipe across it scrolls, and only a sideways drag changes it.
   */
  variant?: "compact" | "touch" | "wide";
  /** What the slider is called for screen readers. */
  label?: string;
  /**
   * "song" shows a music note instead of a speaker, for Spotify's own volume where the
   * PC's volume is also on screen.
   */
  icon?: "speaker" | "song";
}

/**
 * Volume slider with mute/unmute toggle.
 *
 * - Range input (0–100) with a gradient fill in the theme accent.
 * - Speaker icon toggles between muted (VolumeX) and normal (Volume2).
 * - Layout: [icon] [slider]
 */
export function VolumeControl({
  volume,
  isMuted,
  onVolumeChange,
  onMuteToggle,
  variant = "compact",
  label = "Volume",
  icon = "speaker",
}: VolumeControlProps) {
  const isTouch = variant !== "compact";
  const sliderSize = {
    compact: "volume-slider h-1 w-24",
    touch: "volume-slider-touch h-2 w-36",
    wide: "volume-slider-touch h-2.5 min-w-0 flex-1",
  }[variant];
  const handleChange = useCallback(
    (e: ChangeEvent<HTMLInputElement>) => {
      onVolumeChange(Number(e.target.value));
    },
    [onVolumeChange],
  );

  /**
   * Inline gradient for the slider track fill effect. A mute that keeps the volume
   * (Windows' own) greys the fill, so a muted app doesn't look full on.
   */
  const fill = isMuted ? "var(--color-gray-500)" : "var(--color-accent)";
  const sliderBackground = {
    background: `linear-gradient(to right, ${fill} 0%, ${fill} ${volume}%, var(--color-gray-600) ${volume}%, var(--color-gray-600) 100%)`,
  };

  return (
    <div className={`flex items-center ${isTouch ? "gap-3" : "gap-2"} ${variant === "wide" ? "w-full" : ""}`}>
      {/* Mute / unmute button */}
      <button
        onClick={onMuteToggle}
        className="rounded-full p-1 text-gray-300 transition-colors hover:text-white focus:outline-none focus:ring-2 focus:ring-accent focus:ring-offset-2 focus:ring-offset-black"
        aria-label={isMuted ? "Unmute" : "Mute"}
      >
        {isMuted ? (
          <VolumeX className="h-5 w-5" />
        ) : icon === "song" ? (
          <Music className="h-5 w-5" />
        ) : (
          <Volume2 className="h-5 w-5" />
        )}
      </button>

      {/* Volume slider */}
      {variant === "wide" ? (
        <ScrollSafeRange
          volume={volume}
          onVolumeChange={onVolumeChange}
          onChange={handleChange}
          className={sliderSize}
          style={sliderBackground}
          label={label}
        />
      ) : (
        <input
          type="range"
          min={0}
          max={100}
          value={volume}
          onChange={handleChange}
          className={`${sliderSize} cursor-pointer appearance-none rounded-full outline-none focus:ring-2 focus:ring-accent focus:ring-offset-2 focus:ring-offset-black`}
          style={sliderBackground}
          aria-label={label}
        />
      )}
    </div>
  );
}

interface ScrollSafeRangeProps {
  volume: number;
  onVolumeChange: (volume: number) => void;
  onChange: (e: ChangeEvent<HTMLInputElement>) => void;
  className: string;
  style: CSSProperties;
  label: string;
}

/**
 * A range input that a finger can swipe across without changing it, for sliders in a
 * scrolling list. The browser pans vertically on its own (touch-action: pan-y); the value
 * follows the finger only once a touch has moved clearly sideways. A tap changes nothing.
 * A mouse drags at once. The input itself ignores the pointer but still takes the
 * keyboard.
 */
function ScrollSafeRange({ volume, onVolumeChange, onChange, className, style, label }: ScrollSafeRangeProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  const gesture = useRef<{ id: number; x: number; y: number; mode: "drag" | "scroll" | null } | null>(null);

  const followFinger = (clientX: number) => {
    const rect = inputRef.current?.getBoundingClientRect();
    if (rect) {
      onVolumeChange(sliderValueAt(clientX, rect.left, rect.width, TOUCH_THUMB_PX));
    }
  };

  const onPointerDown = (e: PointerEvent<HTMLDivElement>) => {
    const isMouse = e.pointerType === "mouse";
    gesture.current = { id: e.pointerId, x: e.clientX, y: e.clientY, mode: isMouse ? "drag" : null };
    if (isMouse) {
      e.currentTarget.setPointerCapture(e.pointerId);
      followFinger(e.clientX);
    }
  };

  const onPointerMove = (e: PointerEvent<HTMLDivElement>) => {
    const g = gesture.current;
    if (!g || g.id !== e.pointerId || g.mode === "scroll") {
      return;
    }
    if (g.mode === null) {
      g.mode = classifyGesture(e.clientX - g.x, e.clientY - g.y);
      if (g.mode === "drag") {
        e.currentTarget.setPointerCapture(e.pointerId);
      }
    }
    if (g.mode === "drag") {
      followFinger(e.clientX);
    }
  };

  const endGesture = () => {
    gesture.current = null;
  };

  return (
    <div
      className="flex min-w-0 flex-1 cursor-pointer items-center py-3"
      style={{ touchAction: "pan-y" }}
      onPointerDown={onPointerDown}
      onPointerMove={onPointerMove}
      onPointerUp={endGesture}
      onPointerCancel={endGesture}
    >
      <input
        ref={inputRef}
        type="range"
        min={0}
        max={100}
        value={volume}
        onChange={onChange}
        className={`${className} pointer-events-none appearance-none rounded-full outline-none focus:ring-2 focus:ring-accent focus:ring-offset-2 focus:ring-offset-black`}
        style={style}
        aria-label={label}
      />
    </div>
  );
}
