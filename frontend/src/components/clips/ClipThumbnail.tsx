import { useState } from "react";
import { Film } from "lucide-react";

const API_BASE = import.meta.env.VITE_API_BASE_URL ?? "";

/** Props for the ClipThumbnail component. */
interface ClipThumbnailProps {
  /** The clip's thumbnail path on the Pi; null until the PC has made one. */
  url: string | null;
  /** Size, such as "h-14 w-24". The picture fills it (16:9 clips fit a 16:9 box). */
  className: string;
  /** Pulses the placeholder: the picture is on its way (the clip is still saving). */
  isPending?: boolean;
}

/**
 * A still of the clip, or a film icon until there is one (or if it can't load).
 */
export function ClipThumbnail({ url, className, isPending = false }: ClipThumbnailProps) {
  // Remember which picture failed, so a new one gets its own chance.
  const [failedUrl, setFailedUrl] = useState<string | null>(null);
  const showPicture = url !== null && url !== failedUrl;

  return (
    <div className={`${className} relative shrink-0 overflow-hidden rounded-lg bg-white/10`}>
      {showPicture ? (
        <img
          src={`${API_BASE}${url}`}
          alt=""
          className="h-full w-full object-cover"
          draggable={false}
          onError={() => setFailedUrl(url)}
        />
      ) : (
        <div className={`flex h-full w-full items-center justify-center ${isPending ? "animate-pulse" : ""}`}>
          <Film className="h-5 w-5 text-gray-500" aria-hidden />
        </div>
      )}
    </div>
  );
}
