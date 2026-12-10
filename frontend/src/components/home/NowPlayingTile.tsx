import { Music, Pause, Play, SkipForward } from "lucide-react";
import { VolumeControl } from "../playback/VolumeControl";

/** Props for the NowPlayingTile component. */
interface NowPlayingTileProps {
  title: string;
  /** The artist or channel; may be empty. */
  artist: string | null;
  imageUrl: string | null;
  isPlaying: boolean;
  /** Opens the full player. Without it the title isn't a button. */
  onOpen?: () => void;
  /** Toggles play/pause. Without it the button is hidden. */
  onPlayPause?: () => void;
  /** Skips forward. Without it the button is hidden. */
  onSkipNext?: () => void;
  /** Whether to show the volume slider (Spotify's own volume). */
  showVolume?: boolean;
  /** Spotify's volume, 0–100. */
  volume: number;
  isMuted: boolean;
  onVolumeChange: (volume: number) => void;
  onMuteToggle: () => void;
}

/**
 * The wide home-screen tile for what Spotify is playing: artwork, title and artist (tap
 * to open the full player), play/pause and next, and a finger-sized slider for Spotify's
 * own volume (the song's, not the PC's: that's PcVolumeSlider). The slider is hidden
 * when Spotify won't take volume changes for the device it plays on.
 */
export function NowPlayingTile({
  title,
  artist,
  imageUrl,
  isPlaying,
  onOpen,
  onPlayPause,
  onSkipNext,
  showVolume = true,
  volume,
  isMuted,
  onVolumeChange,
  onMuteToggle,
}: NowPlayingTileProps) {
  const subtitle = [isPlaying ? null : "Paused", artist].filter(Boolean).join(" · ");

  const details = (
    <>
      {imageUrl ? (
        <img src={imageUrl} alt="" className="h-14 w-14 shrink-0 rounded-lg object-cover shadow-lg" />
      ) : (
        <div className="flex h-14 w-14 shrink-0 items-center justify-center rounded-lg bg-gray-800/60">
          <Music className="h-7 w-7 text-gray-500" aria-hidden />
        </div>
      )}
      <div className="min-w-0">
        <p className="truncate text-lg font-semibold text-white">{title}</p>
        {subtitle && <p className="truncate text-sm text-gray-400">{subtitle}</p>}
      </div>
    </>
  );

  return (
    <div className="flex items-center gap-3 rounded-2xl bg-white/[0.07] p-2 ring-1 ring-white/10">
      {onOpen ? (
        <button
          onClick={onOpen}
          className="flex min-w-0 flex-1 items-center gap-4 rounded-xl text-left focus:outline-none focus:ring-2 focus:ring-accent"
          aria-label={artist ? `Open player: ${title} by ${artist}` : `Open player: ${title}`}
        >
          {details}
        </button>
      ) : (
        <div className="flex min-w-0 flex-1 items-center gap-4">{details}</div>
      )}

      {onPlayPause && (
        <button
          onClick={onPlayPause}
          className="shrink-0 rounded-full bg-white p-3 text-black transition-transform active:scale-95 focus:outline-none focus:ring-2 focus:ring-accent focus:ring-offset-2 focus:ring-offset-black"
          aria-label={isPlaying ? "Pause" : "Play"}
        >
          {isPlaying ? <Pause className="h-6 w-6" fill="currentColor" /> : <Play className="h-6 w-6" fill="currentColor" />}
        </button>
      )}

      {onSkipNext && (
        <button
          onClick={onSkipNext}
          className="shrink-0 rounded-full p-3 text-gray-300 transition-transform active:scale-95 hover:text-white focus:outline-none focus:ring-2 focus:ring-accent"
          aria-label="Next track"
        >
          <SkipForward className="h-6 w-6" fill="currentColor" />
        </button>
      )}

      {showVolume && (
        <div className="shrink-0 pl-1 pr-2">
          <VolumeControl
            volume={volume}
            isMuted={isMuted}
            onVolumeChange={onVolumeChange}
            onMuteToggle={onMuteToggle}
            variant="touch"
            label="Song volume"
            icon="song"
          />
        </div>
      )}
    </div>
  );
}

