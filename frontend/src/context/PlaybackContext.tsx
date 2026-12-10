import {
  createContext,
  useContext,
  useReducer,
  useCallback,
  useEffect,
  useRef,
  type ReactNode,
} from "react";
import * as spotifyService from "../services/spotifyService";
import { ApiError } from "../services/apiError";
import {
  PlaybackActionType,
  initialPlaybackState,
  playbackReducer,
  type PlaybackState,
} from "./playbackReducer";

/** Delays (ms) between polls while waiting for a playlist switch to take effect. */
const PLAYLIST_SWITCH_POLL_DELAYS = [150, 300, 500, 800, 1_200];

/** Prefix identifying a playlist context URI. */
const PLAYLIST_URI_PREFIX = "spotify:playlist:";

/** Wait applied to a 429 that arrived without a usable Retry-After header. */
const DEFAULT_RETRY_AFTER_SECONDS = 5;

/** How many times the rate-limit wait may double before it stops growing. */
const MAX_BACKOFF_DOUBLINGS = 4;

/** Hard ceiling on the rate-limit wait, so the app always recovers eventually. */
const MAX_BACKOFF_MS = 5 * 60 * 1_000;

/**
 * Turns a failure into something worth showing the user.
 *
 * Errors the backend described precisely — no active device, Spotify unreachable —
 * carry a better message than any generic fallback, so they are passed through.
 */
function describeError(error: unknown, fallback: string): string {
  if (
    error instanceof ApiError &&
    (error.isNoActiveDevice || error.isUnavailable)
  ) {
    return error.message;
  }

  return fallback;
}

/** The methods and state exposed by the PlaybackContext. */
interface PlaybackContextValue extends PlaybackState {
  syncPlaybackState: () => Promise<void>;
  fetchPlaylists: () => Promise<void>;
  changePlaylist: (playlistId: string) => Promise<void>;
  play: () => Promise<void>;
  pause: () => Promise<void>;
  skipNext: () => Promise<void>;
  skipPrevious: () => Promise<void>;
  toggleShuffle: () => Promise<void>;
  restart: () => Promise<void>;
  seekTo: (positionMs: number) => Promise<void>;
  clearError: () => void;
}

const PlaybackContext = createContext<PlaybackContextValue | undefined>(
  undefined,
);

/** What a completed sync observed, so callers can poll until a change lands. */
interface SyncOutcome {
  contextUri: string | null;
  trackId: string | null;
  isPlaying: boolean;
}

/** Props for the PlaybackProvider component. */
interface PlaybackProviderProps {
  children: ReactNode;
}

/** Resolves after the given delay. */
function delay(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

/**
 * Provides playback state and control actions to the component tree.
 * Must be rendered inside AuthProvider (playback requires authentication).
 */
export function PlaybackProvider({ children }: PlaybackProviderProps) {
  const [state, dispatch] = useReducer(playbackReducer, initialPlaybackState);

  // Monotonically increasing sync generation. Any response whose generation is
  // no longer the newest is discarded, so a slow sync cannot overwrite a fresh
  // one with stale state.
  const syncGenerationRef = useRef(0);
  const inFlightSyncRef = useRef<AbortController | null>(null);

  // Rate-limit backoff. `performance.now()` before which polling is suspended,
  // plus how many 429s we have taken in a row.
  const pollBackoffUntilRef = useRef(0);
  const rateLimitStrikesRef = useRef(0);

  // The playlist whose cover art is currently loaded. Artwork is fetched only when
  // this changes, so steady-state polling costs exactly one Spotify request.
  const loadedPlaylistImageIdRef = useRef<string | null>(null);

  // Abort any sync still in flight when the provider unmounts.
  useEffect(() => {
    return () => {
      syncGenerationRef.current += 1;
      inFlightSyncRef.current?.abort();
      inFlightSyncRef.current = null;
    };
  }, []);

  /**
   * Suspends polling for the duration Spotify asked for, doubling the wait for each
   * consecutive 429 so a sustained rate limit cannot turn into a tight retry loop.
   */
  const applyRateLimitBackoff = useCallback((error: ApiError) => {
    rateLimitStrikesRef.current += 1;

    const advertisedMs =
      (error.retryAfterSeconds ?? DEFAULT_RETRY_AFTER_SECONDS) * 1_000;
    const multiplier =
      2 ** Math.min(rateLimitStrikesRef.current - 1, MAX_BACKOFF_DOUBLINGS);
    const waitMs = Math.min(advertisedMs * multiplier, MAX_BACKOFF_MS);

    pollBackoffUntilRef.current = performance.now() + waitMs;

    dispatch({
      type: PlaybackActionType.SetError,
      error: `Rate limited by Spotify, retrying in ${Math.ceil(waitMs / 1_000)}s.`,
    });
  }, []);

  /**
   * Loads a playlist's cover art. Artwork is decorative, so a failure is logged
   * rather than surfaced.
   */
  const loadPlaylistImage = useCallback(
    async (playlistId: string, generation: number, signal: AbortSignal) => {
      try {
        const imageUrl = await spotifyService.getPlaylistImage(playlistId, signal);
        if (generation !== syncGenerationRef.current) return;

        loadedPlaylistImageIdRef.current = playlistId;
        dispatch({
          type: PlaybackActionType.SetPlaylistImage,
          playlistImageUrl: imageUrl,
        });
      } catch {
        if (!signal.aborted) {
          console.warn("Failed to fetch playlist image");
        }
      }
    },
    [],
  );

  /**
   * Fetches the playback snapshot and syncs the reducer. Returns what the server
   * reported, or null if the response was superseded, aborted, backed off, or failed.
   */
  const runSync = useCallback(async (): Promise<SyncOutcome | null> => {
    // Honour an active rate-limit backoff. Commands are unaffected — only polling
    // is suspended.
    if (performance.now() < pollBackoffUntilRef.current) {
      return null;
    }

    const generation = ++syncGenerationRef.current;
    inFlightSyncRef.current?.abort();
    const controller = new AbortController();
    inFlightSyncRef.current = controller;
    const { signal } = controller;

    try {
      const { state: playbackState, track: currentTrack } =
        await spotifyService.getSnapshot(signal);

      if (generation !== syncGenerationRef.current) return null;

      rateLimitStrikesRef.current = 0;

      dispatch({
        type: PlaybackActionType.SyncState,
        currentTrack: currentTrack,
        isPlaying: playbackState?.isPlaying ?? false,
        shuffleState: playbackState?.shuffleState ?? false,
        progressMs: playbackState?.progressMs ?? currentTrack?.progressMs ?? 0,
        durationMs: playbackState?.durationMs ?? currentTrack?.durationMs ?? 0,
        // Null too when the device refuses volume changes, so no slider offers one.
        volumePercent:
          playbackState?.device?.supportsVolume === false ? null : (playbackState?.device?.volumePercent ?? null),
        at: performance.now(),
      });

      // Detect active playlist from context URI
      const contextUri = playbackState?.contextUri ?? null;
      if (contextUri?.startsWith(PLAYLIST_URI_PREFIX)) {
        const playlistId = contextUri.slice(PLAYLIST_URI_PREFIX.length);
        dispatch({
          type: PlaybackActionType.SetSelectedPlaylist,
          selectedPlaylistId: playlistId,
        });

        if (loadedPlaylistImageIdRef.current !== playlistId) {
          await loadPlaylistImage(playlistId, generation, signal);
        }
      }

      return {
        contextUri,
        trackId: currentTrack?.trackId ?? null,
        isPlaying: playbackState?.isPlaying ?? false,
      };
    } catch (err) {
      // An aborted or superseded request is not an error worth showing.
      if (signal.aborted || generation !== syncGenerationRef.current) {
        return null;
      }

      if (err instanceof ApiError && err.isRateLimited) {
        applyRateLimitBackoff(err);
        return null;
      }

      dispatch({
        type: PlaybackActionType.SetError,
        error: describeError(err, "Failed to sync playback state."),
      });
      return null;
    }
  }, [applyRateLimitBackoff, loadPlaylistImage]);

  const syncPlaybackState = useCallback(async () => {
    await runSync();
  }, [runSync]);

  const play = useCallback(async () => {
    // Optimistic update — protected from the next sync by the suppression window.
    dispatch({
      type: PlaybackActionType.SetPlaying,
      isPlaying: true,
      at: performance.now(),
    });
    try {
      await spotifyService.play();
    } catch (err) {
      dispatch({
        type: PlaybackActionType.SetError,
        error: describeError(err, "Failed to resume playback."),
      });
      dispatch({
        type: PlaybackActionType.SetPlaying,
        isPlaying: false,
        at: performance.now(),
      });
    }
  }, []);

  const pause = useCallback(async () => {
    dispatch({
      type: PlaybackActionType.SetPlaying,
      isPlaying: false,
      at: performance.now(),
    });
    try {
      await spotifyService.pause();
    } catch (err) {
      dispatch({
        type: PlaybackActionType.SetError,
        error: describeError(err, "Failed to pause playback."),
      });
      dispatch({
        type: PlaybackActionType.SetPlaying,
        isPlaying: true,
        at: performance.now(),
      });
    }
  }, []);

  const skipNext = useCallback(async () => {
    try {
      await spotifyService.skipNext();
      await runSync();
    } catch (err) {
      dispatch({
        type: PlaybackActionType.SetError,
        error: describeError(err, "Failed to skip to next track."),
      });
    }
  }, [runSync]);

  const skipPrevious = useCallback(async () => {
    try {
      await spotifyService.skipPrevious();
      await runSync();
    } catch (err) {
      dispatch({
        type: PlaybackActionType.SetError,
        error: describeError(err, "Failed to skip to previous track."),
      });
    }
  }, [runSync]);

  const toggleShuffle = useCallback(async () => {
    // Optimistic update
    dispatch({
      type: PlaybackActionType.SetShuffle,
      shuffleState: !state.shuffleState,
    });
    try {
      const result = await spotifyService.toggleShuffle();
      dispatch({
        type: PlaybackActionType.SetShuffle,
        shuffleState: result.newShuffleState,
      });
    } catch (err) {
      dispatch({
        type: PlaybackActionType.SetError,
        error: describeError(err, "Failed to toggle shuffle."),
      });
      // Revert optimistic update
      dispatch({
        type: PlaybackActionType.SetShuffle,
        shuffleState: state.shuffleState,
      });
    }
  }, [state.shuffleState]);

  const restart = useCallback(async () => {
    try {
      await spotifyService.restart();
      dispatch({
        type: PlaybackActionType.SetProgress,
        progressMs: 0,
        at: performance.now(),
      });
    } catch (err) {
      dispatch({
        type: PlaybackActionType.SetError,
        error: describeError(err, "Failed to restart track."),
      });
    }
  }, []);

  const seekTo = useCallback(
    async (positionMs: number) => {
      // Optimistic update — the suppression window keeps the next sync from
      // snapping the thumb back before Spotify has applied the seek.
      dispatch({
        type: PlaybackActionType.SetProgress,
        progressMs: positionMs,
        at: performance.now(),
      });
      try {
        await spotifyService.seek(positionMs);
      } catch (err) {
        dispatch({
          type: PlaybackActionType.SetError,
          error: describeError(err, "Failed to seek."),
        });
        // Sync to get the real position back
        await runSync();
      }
    },
    [runSync],
  );

  const clearError = useCallback(() => {
    dispatch({ type: PlaybackActionType.ClearError });
  }, []);

  /**
   * Fetches the user's playlists from the backend.
   */
  const fetchPlaylists = useCallback(async () => {
    try {
      const playlists = await spotifyService.getPlaylists();
      dispatch({ type: PlaybackActionType.SetPlaylists, playlists });
    } catch {
      console.warn("Failed to fetch playlists");
      dispatch({ type: PlaybackActionType.SetPlaylists, playlists: [] });
    }
  }, []);

  /**
   * Switches playback to a different playlist, then polls until Spotify reports
   * the new context — stopping as soon as it does rather than always burning
   * the full ladder of delays.
   */
  const changePlaylist = useCallback(
    async (playlistId: string) => {
      try {
        await spotifyService.changePlaylist(playlistId);
        dispatch({
          type: PlaybackActionType.SetSelectedPlaylist,
          selectedPlaylistId: playlistId,
        });

        // Pre-fetch the new playlist image immediately, and record it so the syncs
        // that follow do not fetch the same artwork again.
        try {
          const imageUrl = await spotifyService.getPlaylistImage(playlistId);
          loadedPlaylistImageIdRef.current = playlistId;
          dispatch({
            type: PlaybackActionType.SetPlaylistImage,
            playlistImageUrl: imageUrl,
          });
        } catch {
          console.warn("Failed to fetch playlist image after switch");
        }

        // Bounded poll-until-changed
        const targetUri = `spotify:playlist:${playlistId}`;
        for (const pollDelay of PLAYLIST_SWITCH_POLL_DELAYS) {
          await delay(pollDelay);
          const outcome = await runSync();
          if (outcome?.contextUri === targetUri) break;
        }
      } catch (err) {
        dispatch({
          type: PlaybackActionType.SetError,
          error: describeError(err, "Failed to change playlist."),
        });
      }
    },
    [runSync],
  );

  const value: PlaybackContextValue = {
    ...state,
    syncPlaybackState,
    fetchPlaylists,
    changePlaylist,
    play,
    pause,
    skipNext,
    skipPrevious,
    toggleShuffle,
    restart,
    seekTo,
    clearError,
  };

  return (
    <PlaybackContext.Provider value={value}>
      {children}
    </PlaybackContext.Provider>
  );
}

/**
 * Custom hook to access the playback context. Must be used within a PlaybackProvider.
 */
export function usePlayback(): PlaybackContextValue {
  const context = useContext(PlaybackContext);
  if (context === undefined) {
    throw new Error("usePlayback must be used within a PlaybackProvider");
  }
  return context;
}
