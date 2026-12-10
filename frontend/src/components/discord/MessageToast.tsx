import { useCallback, useEffect, useState } from "react";
import { ImageOff } from "lucide-react";
import type { DiscordMessageMedia, DiscordNotification } from "../../models/discord";
import {
  MEDIA_PREVIEW_TIMEOUT_MS,
  TOAST_LEAVE_MS,
  isAwaitingGif,
  mediaNoun,
  splitCustomEmoji,
  toastDuration,
  toastText,
} from "../../utils/discordNotifications";
import { DiscordAvatar } from "./DiscordAvatar";
import { ToastCard } from "../toasts/ToastStack";

/** Props for the MessageToast component. */
export interface MessageToastProps {
  notification: DiscordNotification;
  /**
   * An older toast under the newest: one line of text and a small picture, so a stack
   * of them fits a small screen. The picture still plays.
   */
  isCompact?: boolean;
  /** Removes the toast, once it has faded out. */
  onDismiss: (id: string) => void;
}

/**
 * One Discord message as a toast: who, where, what they wrote, and the first image, GIF
 * or video in it, playing. A thin bar counts down to it going away; tapping it sends it
 * away sooner. Either way it fades and folds away, and the toasts below slide up.
 */
export function MessageToast({ notification, isCompact = false, onDismiss }: MessageToastProps) {
  const { id, author, title, media } = notification;
  const duration = toastDuration(notification);
  const text = toastText(notification);
  const [first, ...rest] = media;

  // Revealing a spoiler restarts the countdown, so there is time to look at it.
  const [revealed, setRevealed] = useState(false);
  const [leaving, setLeaving] = useState(false);
  const leave = useCallback(() => setLeaving(true), []);

  useEffect(() => {
    if (leaving) {
      const timer = setTimeout(() => onDismiss(id), TOAST_LEAVE_MS);
      return () => clearTimeout(timer);
    }

    const timer = setTimeout(leave, duration);
    return () => clearTimeout(timer);
  }, [id, duration, revealed, leaving, leave, onDismiss]);

  return (
    <ToastCard
      leading={<DiscordAvatar user={author} sizeClassName="h-11 w-11 text-lg" />}
      title={title}
      dismissLabel="Dismiss message"
      isLeaving={leaving}
      onLeave={leave}
      bar={{ durationMs: duration, color: "#5865f2", resetKey: revealed ? "revealed" : "hidden" }}
    >
      {text && (
        <p className={`${isCompact ? "line-clamp-1" : "line-clamp-3"} whitespace-pre-line wrap-break-word text-sm text-gray-200`}>
          <ToastText text={text} />
        </p>
      )}

      {!first && isAwaitingGif(notification) && (
        <div className={isCompact ? "mt-1.5" : "mt-2"}>
          <AwaitedGif placeholderClassName={isCompact ? "h-12" : "h-40"} />
        </div>
      )}

      {first && (
        <div className={`relative w-fit max-w-full ${isCompact ? "mt-1.5" : "mt-2"}`}>
          <ToastMedia
            key={first.url}
            media={first}
            sizeClassName={isCompact ? "max-h-12" : "max-h-40"}
            placeholderClassName={isCompact ? "h-12" : "h-40"}
            isRevealed={revealed}
            onReveal={() => setRevealed(true)}
          />
          {!isCompact && rest.length > 0 && (
            <span className="pointer-events-none absolute bottom-1.5 right-1.5 rounded-full bg-black/70 px-2 py-0.5 text-xs font-semibold text-white">
              +{rest.length}
            </span>
          )}
        </div>
      )}
    </ToastCard>
  );
}

/** The message text, with Discord's custom emoji drawn as their images. */
function ToastText({ text }: { text: string }) {
  return (
    <>
      {splitCustomEmoji(text).map((part, i) =>
        "text" in part ? (
          <span key={i}>{part.text}</span>
        ) : (
          <img
            key={i}
            src={part.emoji.url}
            alt={`:${part.emoji.name}:`}
            title={`:${part.emoji.name}:`}
            className="inline-block h-5 w-5 object-contain align-text-bottom"
            draggable={false}
          />
        ),
      )}
    </>
  );
}

/** "GIF failed to preview", in place of a picture that couldn't be shown. */
function PreviewFailed({ noun }: { noun: string }) {
  return (
    <p className="flex w-fit items-center gap-1.5 rounded-lg bg-white/5 px-2.5 py-1.5 text-xs text-gray-400">
      <ImageOff className="h-3.5 w-3.5 shrink-0" aria-hidden />
      {noun} failed to preview
    </p>
  );
}

/**
 * The placeholder for a GIF sent as a bare link, while Discord fetches it. The toast
 * fills in with the GIF when it arrives; if it hasn't within
 * {@link MEDIA_PREVIEW_TIMEOUT_MS}, this says so.
 */
function AwaitedGif({ placeholderClassName }: { placeholderClassName: string }) {
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    const timer = setTimeout(() => setFailed(true), MEDIA_PREVIEW_TIMEOUT_MS);
    return () => clearTimeout(timer);
  }, []);

  if (failed) {
    return <PreviewFailed noun="GIF" />;
  }

  return (
    <div
      className={`${placeholderClassName} max-w-full animate-pulse rounded-lg bg-white/10`}
      style={{ aspectRatio: "4 / 3" }}
      aria-label="Loading GIF"
    />
  );
}

/** Props for the ToastMedia component. */
interface ToastMediaProps {
  media: DiscordMessageMedia;
  /** The height cap, e.g. "max-h-40". */
  sizeClassName: string;
  /** The placeholder's height while loading, e.g. "h-40". */
  placeholderClassName: string;
  isRevealed: boolean;
  onReveal: () => void;
}

/** Whether the picture has drawn its first frame yet. */
type PreviewStatus = "loading" | "ready" | "failed";

/**
 * The picture. Animated GIFs play as images; Tenor, Klipy and Giphy GIFs (MP4s) and
 * videos loop silently, the way Discord shows them.
 *
 * It loads out of sight behind a placeholder and only appears once its first frame has
 * decoded. If it fails, or hasn't drawn within {@link MEDIA_PREVIEW_TIMEOUT_MS}, the toast
 * says "GIF failed to preview" instead of showing something broken or half-drawn.
 */
function ToastMedia({ media, sizeClassName, placeholderClassName, isRevealed, onReveal }: ToastMediaProps) {
  const [status, setStatus] = useState<PreviewStatus>("loading");

  useEffect(() => {
    const timer = setTimeout(
      () => setStatus((current) => (current === "loading" ? "failed" : current)),
      MEDIA_PREVIEW_TIMEOUT_MS,
    );
    return () => clearTimeout(timer);
  }, []);

  const ready = () => setStatus((current) => (current === "failed" ? current : "ready"));
  const fail = () => setStatus("failed");

  if (status === "failed") {
    return <PreviewFailed noun={mediaNoun(media)} />;
  }

  const loading = status === "loading";
  const hidden = media.isSpoiler && !isRevealed;
  const aspect = media.width && media.height ? `${media.width} / ${media.height}` : "4 / 3";
  // While loading, the element sits out of sight (still decoding) behind the placeholder.
  const className = `block ${sizeClassName} w-auto max-w-full rounded-lg object-contain ${hidden ? "blur-xl" : ""} ${
    loading ? "pointer-events-none absolute left-0 top-0 opacity-0" : ""
  }`;

  return (
    <div className="relative overflow-hidden rounded-lg">
      {loading && (
        <div
          className={`${placeholderClassName} max-w-full animate-pulse rounded-lg bg-white/10`}
          style={{ aspectRatio: aspect }}
          aria-label={`Loading ${mediaNoun(media).toLowerCase()}`}
        />
      )}

      {media.kind === "video" ? (
        <video
          src={media.url}
          className={className}
          style={{ aspectRatio: aspect }}
          autoPlay
          loop
          muted
          playsInline
          disablePictureInPicture
          onLoadedData={ready}
          onError={fail}
        />
      ) : (
        <img
          src={media.url}
          alt=""
          className={className}
          style={{ aspectRatio: aspect }}
          draggable={false}
          onLoad={ready}
          onError={fail}
        />
      )}

      {hidden && (
        <button
          onClick={(e) => {
            e.stopPropagation();
            onReveal();
          }}
          className="absolute inset-0 flex items-center justify-center bg-black/30 focus:outline-none focus:ring-2 focus:ring-inset focus:ring-accent"
          aria-label="Show spoiler"
        >
          <span className="rounded-full bg-black/80 px-3 py-1 text-xs font-bold uppercase tracking-wide text-white">
            Spoiler
          </span>
        </button>
      )}
    </div>
  );
}
