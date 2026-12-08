import { X } from "lucide-react";
import { usePc } from "../../hooks/usePc";
import { useMasterVolume } from "../../hooks/useMasterVolume";
import { VolumeControl } from "../playback/VolumeControl";
import { OutputList } from "./OutputList";
import { Mixer } from "./Mixer";

/** Props for the AudioSheet component. */
interface AudioSheetProps {
  onClose: () => void;
}

/**
 * The audio panel, over the home screen, opened by tapping the Audio tile: the PC's
 * master volume and every output on the left, the per-app mixer on the right. Tapping
 * outside closes it.
 */
export function AudioSheet({ onClose }: AudioSheetProps) {
  const pc = usePc();
  const master = useMasterVolume();

  return (
    <div
      className="absolute inset-0 z-40 flex items-center justify-center bg-black/70 p-4"
      onClick={onClose}
      role="dialog"
      aria-modal="true"
      aria-label="Audio"
    >
      <div
        className="flex h-full w-full max-w-3xl flex-col rounded-2xl bg-gray-900 p-5 pt-3 ring-1 ring-white/10"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="mb-2 flex items-center justify-between gap-3">
          <div className="flex items-baseline gap-3">
            <h2 className="text-lg font-semibold text-white">Audio</h2>
            {pc.status && <span className="text-sm text-amber-300">{pc.status}</span>}
          </div>
          <button
            onClick={onClose}
            className="-mr-2 rounded-full p-3 text-gray-400 hover:text-white focus:outline-none focus:ring-2 focus:ring-accent"
            aria-label="Close"
          >
            <X className="h-6 w-6" />
          </button>
        </div>

        <div className={`grid min-h-0 flex-1 grid-cols-2 gap-6 ${pc.isLive ? "" : "opacity-60"}`}>
          <section className="no-scrollbar flex min-h-0 flex-col gap-5 overflow-y-auto">
            <div>
              <h3 className="mb-2 text-xs font-semibold uppercase tracking-wider text-gray-400">
                Volume{master.isAvailable ? ` · ${master.volume}%` : ""}
              </h3>
              <VolumeControl
                volume={master.volume}
                isMuted={master.isMuted}
                onVolumeChange={master.onVolumeChange}
                onMuteToggle={master.onMuteToggle}
                variant="wide"
                label="PC volume"
              />
            </div>

            <div>
              <h3 className="mb-2 text-xs font-semibold uppercase tracking-wider text-gray-400">Output</h3>
              <OutputList
                outputs={pc.audio?.outputs ?? []}
                switchingTo={pc.switchingTo}
                isLive={pc.isLive}
                onSelect={(id) => void pc.switchOutput(id)}
              />
            </div>
          </section>

          <section className="flex min-h-0 flex-col">
            <h3 className="mb-2 text-xs font-semibold uppercase tracking-wider text-gray-400">Mixer</h3>
            <div className="no-scrollbar min-h-0 flex-1 overflow-y-auto overscroll-contain">
              <Mixer isLive={pc.isLive} />
            </div>
          </section>
        </div>
      </div>
    </div>
  );
}
