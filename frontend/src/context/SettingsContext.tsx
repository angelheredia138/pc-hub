import { createContext, useCallback, useContext, useEffect, useRef, useState, type ReactNode } from "react";
import * as settingsService from "../services/settingsService";
import type { HubSettings } from "../models/settings";
import { DEFAULT_SETTINGS, applyTheme, findTheme, glowFromPixels } from "../utils/themes";

/** The hub's settings for every screen. */
interface SettingsContextValue {
  settings: HubSettings;
  /** Saves new settings: shown at once, put back if the Pi refuses. */
  update: (next: HubSettings) => Promise<void>;
  /** The last save's error, for the settings screen. */
  error: string | null;
  clearError: () => void;
  /** Reads the Pi's settings again (something other than this screen changed them). */
  reload: () => void;
  /**
   * The cover art now playing, for the album tint (null when nothing is). The home
   * screen reports it; the glow stays when another screen opens.
   */
  setTintArt: (url: string | null) => void;
}

const SettingsContext = createContext<SettingsContextValue | null>(null);

/** Glows already worked out, by cover URL. */
const glowCache = new Map<string, string | null>();

/** A dark glow from a cover picture; null when it can't be read (no CORS, broken). */
function glowFromImage(url: string): Promise<string | null> {
  const cached = glowCache.get(url);
  if (cached !== undefined) {
    return Promise.resolve(cached);
  }

  return new Promise((resolve) => {
    const image = new Image();
    image.crossOrigin = "anonymous";
    image.onload = () => {
      let glow: string | null = null;
      try {
        const size = 24;
        const canvas = document.createElement("canvas");
        canvas.width = size;
        canvas.height = size;
        const context = canvas.getContext("2d", { willReadFrequently: true });
        if (context) {
          context.drawImage(image, 0, 0, size, size);
          glow = glowFromPixels(context.getImageData(0, 0, size, size).data);
        }
      } catch {
        // A cover served without CORS taints the canvas; keep the theme's glow.
      }
      glowCache.set(url, glow);
      resolve(glow);
    };
    image.onerror = () => resolve(null);
    image.src = url;
  });
}

/**
 * Loads the hub's settings from the Pi and applies the theme (and, when on, the tint
 * from what's playing) to the whole page. Settings are read without the login, so the
 * theme is there from the first screen.
 */
export function SettingsProvider({ children }: { children: ReactNode }) {
  const [settings, setSettings] = useState<HubSettings>(DEFAULT_SETTINGS);
  const [error, setError] = useState<string | null>(null);
  const [tintArt, setTintArt] = useState<string | null>(null);
  const [artGlow, setArtGlow] = useState<{ url: string; glow: string | null } | null>(null);
  // What the Pi last confirmed, to fall back to; and which save is the newest, so an
  // older save's answer never overwrites a newer choice.
  const confirmed = useRef<HubSettings>(DEFAULT_SETTINGS);
  const saveSeq = useRef(0);

  const [loads, setLoads] = useState(0);
  useEffect(() => {
    let cancelled = false;
    const seq = saveSeq.current;
    settingsService
      .getSettings()
      .then((loaded) => {
        // A save since the read started wins over what the read saw.
        if (cancelled || seq !== saveSeq.current) return;
        confirmed.current = loaded;
        setSettings(loaded);
      })
      .catch(() => {
        // Keep the original look; the Pi's settings arrive next load.
      });
    return () => {
      cancelled = true;
    };
  }, [loads]);
  const reload = useCallback(() => setLoads((n) => n + 1), []);

  // Work out the glow for the cover now playing.
  useEffect(() => {
    if (!settings.albumTint || !tintArt) {
      return;
    }

    let cancelled = false;
    void glowFromImage(tintArt).then((glow) => {
      if (!cancelled) setArtGlow({ url: tintArt, glow });
    });
    return () => {
      cancelled = true;
    };
  }, [settings.albumTint, tintArt]);

  // The glow applies only while tinting and only for the cover it was worked out from.
  const glow = settings.albumTint && tintArt && artGlow?.url === tintArt ? artGlow.glow : null;

  useEffect(() => {
    const theme = findTheme(settings.theme);
    applyTheme(theme, glow ?? theme.glow);
  }, [settings.theme, glow]);

  const update = useCallback(async (next: HubSettings) => {
    const seq = ++saveSeq.current;
    setSettings(next);
    try {
      const saved = await settingsService.saveSettings(next);
      confirmed.current = saved;
      if (seq === saveSeq.current) {
        setSettings(saved);
        setError(null);
      }
    } catch (e) {
      if (seq === saveSeq.current) {
        setSettings(confirmed.current);
        setError(e instanceof Error ? e.message : "Couldn't save the settings.");
      }
    }
  }, []);

  const clearError = useCallback(() => setError(null), []);

  return (
    <SettingsContext.Provider value={{ settings, update, error, clearError, reload, setTintArt }}>
      {children}
    </SettingsContext.Provider>
  );
}

/** The hub's settings. */
// eslint-disable-next-line react-refresh/only-export-components
export function useSettings(): SettingsContextValue {
  const context = useContext(SettingsContext);
  if (!context) {
    throw new Error("useSettings must be used within a SettingsProvider");
  }
  return context;
}
