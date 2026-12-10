import { useEffect, useState } from "react";

/** The size the cover is blurred at; the browser's smoothing stretches it over the screen. */
const SIZE = 64;

/** Blurred covers already made, by URL (null: couldn't be read). */
const cache = new Map<string, string | null>();

/**
 * A small, already blurred copy of a cover as a data URL, made once per cover on a
 * canvas: far cheaper than a full-screen CSS blur under everything that moves. Null when
 * the picture can't be read (no CORS, broken).
 */
function blurredCover(url: string): Promise<string | null> {
  const cached = cache.get(url);
  if (cached !== undefined) return Promise.resolve(cached);

  return new Promise((resolve) => {
    const image = new Image();
    image.crossOrigin = "anonymous";
    image.onload = () => {
      let result: string | null = null;
      try {
        const canvas = document.createElement("canvas");
        canvas.width = SIZE;
        canvas.height = SIZE;
        const context = canvas.getContext("2d");
        if (context) {
          // Drawn a little larger than the canvas, so the blur has no dark rim.
          context.filter = "blur(5px)";
          context.drawImage(image, -8, -8, SIZE + 16, SIZE + 16);
          result = canvas.toDataURL("image/png");
        }
      } catch {
        // A cover served without CORS taints the canvas; keep the theme.
      }
      cache.set(url, result);
      resolve(result);
    };
    image.onerror = () => resolve(null);
    image.src = url;
  });
}

/**
 * The home screen's background while a song plays and Settings › Theme asks for the
 * cover: a blurred copy of it, darkened so the clock, tiles and Bobo stay readable. Fades
 * in over the theme, and over the last cover when the song changes. Draws nothing for no
 * cover (the theme shows through).
 */
export function CoverBackdrop({ imageUrl }: { imageUrl: string | null }) {
  // The cover showing, and the one before it, which stays underneath while the new one fades in.
  const [blurred, setBlurred] = useState<{ url: string; data: string; previous: string | null } | null>(null);

  useEffect(() => {
    if (!imageUrl) return;
    let cancelled = false;
    void blurredCover(imageUrl).then((data) => {
      if (!cancelled && data) {
        setBlurred((current) =>
          current?.url === imageUrl ? current : { url: imageUrl, data, previous: current?.data ?? null },
        );
      }
    });
    return () => {
      cancelled = true;
    };
  }, [imageUrl]);

  if (!imageUrl || !blurred) return null;

  return (
    <div className="pointer-events-none absolute inset-0 z-0" aria-hidden>
      {blurred.previous && (
        <div className="absolute inset-0 bg-cover bg-center" style={{ backgroundImage: `url(${blurred.previous})` }} />
      )}
      <div
        key={blurred.url}
        className="cover-backdrop-in absolute inset-0 bg-cover bg-center"
        style={{ backgroundImage: `url(${blurred.data})` }}
      />
      <div className="absolute inset-0 bg-black/50" />
    </div>
  );
}
