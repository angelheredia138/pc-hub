import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useReducer,
  useState,
  type ReactNode,
} from "react";
import * as pcService from "../services/pcService";
import { ApiError } from "../services/apiError";
import { useAuth } from "../hooks/useAuth";
import type { PcDisplayMode } from "../models/pc";
import { currentOutput, initialPcState, PcActionType, pcReducer, selectPcView, type PcView } from "./pcReducer";

/** How long "Switching…" may show before the tile gives up waiting for the PC. */
const SWITCH_TIMEOUT_MS = 4_000;

/** Monitors take a few seconds to re-sync after a detach or restore. */
const DISPLAY_TIMEOUT_MS = 10_000;

/** The methods and state exposed by the PcContext. */
interface PcContextValue extends PcView {
  /** A command failure worth showing, or null. */
  error: string | null;
  clearError: () => void;
  /** The output being switched to, until the PC confirms; null otherwise. */
  switchingTo: string | null;
  setVolume: (volume: number) => Promise<void>;
  setMute: (mute: boolean) => Promise<void>;
  switchOutput: (deviceId: string) => Promise<void>;
  playPause: () => Promise<void>;
  next: () => Promise<void>;
  previous: () => Promise<void>;
  /** The display mode being switched to, until the PC confirms; null otherwise. */
  displaySwitchingTo: PcDisplayMode | null;
  setDisplayMode: (mode: PcDisplayMode) => Promise<void>;
  wake: () => Promise<void>;
  lock: () => Promise<void>;
  restart: () => Promise<void>;
  shutDown: () => Promise<void>;
  /** Shuts the PC down, then the Pi. Resolves true once the Pi has accepted. */
  goodnight: () => Promise<boolean>;
  /** Stars or unstars a clip. A failure shows as {@link error}. */
  starClip: (clipId: string, starred: boolean) => Promise<void>;
  /** Renames a clip back to OBS's name. */
  undoClipName: (clipId: string) => Promise<void>;
  /** Listens for a clip's name again. */
  retryClipName: (clipId: string) => Promise<void>;
}

const PcContext = createContext<PcContextValue | null>(null);

function describeCommandError(error: unknown): string {
  return error instanceof ApiError ? error.message : "Couldn't reach the Pi.";
}

/**
 * Provides the PC's state (outputs, master volume, what's playing) from the backend's
 * event stream, and the commands that act on it. Opened while logged in, like Discord's.
 */
export function PcProvider({ children }: { children: ReactNode }) {
  const { isAuthenticated } = useAuth();
  const [state, dispatch] = useReducer(pcReducer, initialPcState);
  const [switchingTo, setSwitchingTo] = useState<string | null>(null);
  const [displaySwitchingTo, setDisplaySwitchingTo] = useState<PcDisplayMode | null>(null);

  useEffect(() => {
    if (!isAuthenticated) {
      return;
    }

    const disconnect = pcService.connectEvents({
      onState: (server) => dispatch({ type: PcActionType.StateReceived, state: server }),
      onConnectionChange: (isOpen) => dispatch({ type: PcActionType.SocketChanged, isOpen }),
    });

    return () => {
      disconnect();
      dispatch({ type: PcActionType.Reset });
    };
  }, [isAuthenticated]);

  const view = useMemo(() => selectPcView(state), [state]);
  const defaultId = currentOutput(view.audio)?.id ?? null;

  // The switch is done once the PC reports the new default, or the wait runs out.
  // Clearing state from an effect is the point here: it follows the pushed state.
  useEffect(() => {
    if (switchingTo === null) {
      return;
    }

    if (defaultId === switchingTo) {
      // eslint-disable-next-line react-hooks/set-state-in-effect
      setSwitchingTo(null);
      return;
    }

    const timer = setTimeout(() => setSwitchingTo(null), SWITCH_TIMEOUT_MS);
    return () => clearTimeout(timer);
  }, [switchingTo, defaultId]);

  // Likewise for the display: done once the PC reports the mode asked for.
  const displayIsMainOnly = view.display ? view.display.isConnected && !view.display.isActive : null;
  useEffect(() => {
    if (displaySwitchingTo === null) {
      return;
    }

    if (displayIsMainOnly === (displaySwitchingTo === "mainOnly")) {
      // eslint-disable-next-line react-hooks/set-state-in-effect
      setDisplaySwitchingTo(null);
      return;
    }

    const timer = setTimeout(() => setDisplaySwitchingTo(null), DISPLAY_TIMEOUT_MS);
    return () => clearTimeout(timer);
  }, [displaySwitchingTo, displayIsMainOnly]);

  const run = useCallback(async (command: () => Promise<void>) => {
    try {
      await command();
    } catch (error) {
      dispatch({ type: PcActionType.SetError, error: describeCommandError(error) });
      throw error;
    }
  }, []);

  const quietly = useCallback((command: () => Promise<void>) => run(command).catch(() => undefined), [run]);

  const clearError = useCallback(() => dispatch({ type: PcActionType.ClearError }), []);
  const setVolume = useCallback((volume: number) => run(() => pcService.setVolume(volume)), [run]);
  const setMute = useCallback((mute: boolean) => quietly(() => pcService.setMute(mute)), [quietly]);
  const switchOutput = useCallback(
    async (deviceId: string) => {
      setSwitchingTo(deviceId);
      try {
        await run(() => pcService.setOutput(deviceId));
      } catch {
        setSwitchingTo(null);
      }
    },
    [run],
  );
  const playPause = useCallback(() => quietly(() => pcService.playPause()), [quietly]);
  const next = useCallback(() => quietly(() => pcService.next()), [quietly]);
  const previous = useCallback(() => quietly(() => pcService.previous()), [quietly]);

  const setDisplayMode = useCallback(
    async (mode: PcDisplayMode) => {
      setDisplaySwitchingTo(mode);
      try {
        await run(() => pcService.setDisplayMode(mode));
      } catch {
        setDisplaySwitchingTo(null);
      }
    },
    [run],
  );
  const wake = useCallback(() => quietly(() => pcService.wake()), [quietly]);
  const lock = useCallback(() => quietly(() => pcService.lock()), [quietly]);
  const restart = useCallback(() => quietly(() => pcService.restart()), [quietly]);
  const shutDown = useCallback(() => quietly(() => pcService.shutDown()), [quietly]);
  const goodnight = useCallback(
    () =>
      run(() => pcService.goodnight())
        .then(() => true)
        .catch(() => false),
    [run],
  );

  const starClip = useCallback(
    (clipId: string, starred: boolean) => quietly(() => pcService.starClip(clipId, starred)),
    [quietly],
  );
  const undoClipName = useCallback((clipId: string) => quietly(() => pcService.undoClipName(clipId)), [quietly]);
  const retryClipName = useCallback((clipId: string) => quietly(() => pcService.retryClipName(clipId)), [quietly]);

  const value = useMemo<PcContextValue>(
    () => ({
      ...view,
      error: state.error,
      clearError,
      switchingTo,
      setVolume,
      setMute,
      switchOutput,
      playPause,
      next,
      previous,
      displaySwitchingTo,
      setDisplayMode,
      wake,
      lock,
      restart,
      shutDown,
      goodnight,
      starClip,
      undoClipName,
      retryClipName,
    }),
    [
      view,
      state.error,
      clearError,
      switchingTo,
      setVolume,
      setMute,
      switchOutput,
      playPause,
      next,
      previous,
      displaySwitchingTo,
      setDisplayMode,
      wake,
      lock,
      restart,
      shutDown,
      goodnight,
      starClip,
      undoClipName,
      retryClipName,
    ],
  );

  return <PcContext.Provider value={value}>{children}</PcContext.Provider>;
}

/**
 * Accesses the PC's state and commands. Must be used within a PcProvider.
 */
// eslint-disable-next-line react-refresh/only-export-components
export function usePc(): PcContextValue {
  const context = useContext(PcContext);
  if (!context) {
    throw new Error("usePc must be used within a PcProvider");
  }
  return context;
}
