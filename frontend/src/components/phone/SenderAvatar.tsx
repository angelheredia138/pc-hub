import { useState } from "react";
import { MessageCircle, PhoneMissed, User } from "lucide-react";
import { avatarColor, initialsFor } from "../../utils/avatar";

/** Messages' own green. */
export const MESSAGES_GREEN = "#34c759";

/** iOS's red, for missed calls. */
export const MISSED_CALL_RED = "#ff3b30";

/** The two sizes: list and popup rows, and the full-screen ring. */
const SIZES = {
  md: { box: "h-11 w-11", text: "text-lg", icon: "h-6 w-6" },
  xl: { box: "h-36 w-36", text: "text-5xl", icon: "h-16 w-16" },
} as const;

const API_BASE = import.meta.env.VITE_API_BASE_URL ?? "";

/** Props for the SenderAvatar component. */
interface SenderAvatarProps {
  /** Who sent it. */
  name: string;
  /** Their contact photo on the Pi (an API path), or null to draw initials. */
  photoUrl: string | null;
  /** The corner badge: Messages for a text, a missed-call glyph, or none. */
  badge?: "text" | "missedCall" | "none";
  /** How big to draw it. */
  size?: keyof typeof SIZES;
}

/**
 * Who sent a text: their contact photo from the Pi, or coloured initials as iOS draws for
 * contacts without one, or a person icon for a bare number. A small badge on the corner
 * says what it was (a text or a missed call). A photo that fails to load falls back to
 * the initials.
 */
export function SenderAvatar({ name, photoUrl, badge = "text", size = "md" }: SenderAvatarProps) {
  const dims = SIZES[size];
  const [photoFailed, setPhotoFailed] = useState(false);
  const initials = initialsFor(name);
  const showPhoto = photoUrl !== null && !photoFailed;

  return (
    <div className={`relative shrink-0 ${dims.box}`} aria-hidden="true">
      {showPhoto ? (
        <img
          src={`${API_BASE}${photoUrl}`}
          alt=""
          className={`${dims.box} rounded-full object-cover`}
          onError={() => setPhotoFailed(true)}
          draggable={false}
        />
      ) : (
        <div
          className={`flex ${dims.box} items-center justify-center rounded-full ${dims.text} font-semibold text-white`}
          style={{ backgroundColor: initials ? avatarColor(name) : "var(--color-gray-500)" }}
        >
          {initials || <User className={dims.icon} />}
        </div>
      )}

      {badge !== "none" && (
        <div
          className="absolute -bottom-0.5 -right-0.5 flex h-5 w-5 items-center justify-center rounded-md ring-2 ring-black"
          style={{ backgroundColor: badge === "missedCall" ? MISSED_CALL_RED : MESSAGES_GREEN }}
        >
          {badge === "missedCall" ? (
            <PhoneMissed className="h-3 w-3 text-white" strokeWidth={2.5} />
          ) : (
            <MessageCircle className="h-3 w-3 text-white" fill="currentColor" />
          )}
        </div>
      )}
    </div>
  );
}
