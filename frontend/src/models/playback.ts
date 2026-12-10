// Models related to Spotify playback state and controls.

export interface CurrentTrack {
  title: string;
  artist: string;
  albumImageUrl: string | null;
  artistImageUrl: string | null;
  progressMs: number;
  durationMs: number;
  trackId: string;
}

export interface PlaybackState {
  isPlaying: boolean;
  shuffleState: boolean;
  progressMs: number;
  durationMs: number;
  device: Device | null;
  contextUri: string | null;
}

/**
 * Playback state and current track from a single backend call — what the app polls.
 * `state` is null when nothing is playing; `track` is additionally null during ads.
 */
export interface PlaybackSnapshot {
  state: PlaybackState | null;
  track: CurrentTrack | null;
}

export interface Device {
  id: string | null;
  name: string;
  type: string;
  isActive: boolean;
  volumePercent: number;
  /** False when Spotify refuses volume changes on this device (its iPhone app, for one). */
  supportsVolume?: boolean;
}

export interface DeviceList {
  devices: Device[];
}

export interface ShuffleToggleResult {
  newShuffleState: boolean;
}

export interface PlaylistSummary {
  id: string;
  name: string;
  imageUrl: string | null;
}
