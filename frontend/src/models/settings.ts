// Models for the hub's settings screen.

/** The home tiles, by id. */
export type TileId = "music" | "discord" | "audio" | "display" | "power" | "clips";

/** One home tile: which, and whether it shows. */
export interface TileSetting {
  id: TileId;
  visible: boolean;
}

/** The hub's own settings, kept on the Pi. */
export interface HubSettings {
  /** The colour theme's id (utils/themes.ts). */
  theme: string;
  /** Whether the home background takes its colour from what's playing. */
  albumTint: boolean;
  /**
   * Whether the home background, while a song plays, is a blurred copy of its cover.
   * Takes the place of the tint. Missing from a Pi that predates it.
   */
  coverBackground?: boolean;
  /** Whether Bobo shows on home and ambient. Missing from a Pi that predates it: on. */
  bobo?: boolean;
  /** The colour of Bobo's headphones while music plays. */
  boboHeadphones?: "charcoal" | "white" | "deep";
  /** The home tiles in display order. */
  tiles: TileSetting[];
  /** Minutes without a touch before home turns ambient; 0 is off. */
  ambientMinutes: number;
  /** Whether the PC dings for a text and rings for a call. */
  pcSounds: boolean;
  /** Whether the PC listens for "Bobo" on its mic. Missing from a Pi that predates it: on. */
  boboVoice?: boolean;
  /** Whether Bobo answers out loud on the PC (default on). */
  boboTalks?: boolean;
  /** Senders whose texts make hearts float around Bobo. Kept on the Pi only. */
  heartContacts?: string[];
}

/** One contact photo on the Pi. */
export interface ContactPhoto {
  /** The contact's name as the phone shows it. */
  name: string;
  /** The photo's file, served at /api/phone/contacts/{fileName}. */
  fileName: string;
}

/** A link for a phone to add contact photos. */
export interface UploadLink {
  url: string;
  /** ISO 8601. */
  expiresAt: string;
  /** The link as a QR code, an SVG document. */
  qrSvg: string;
}

/** The phone's Bluetooth link. */
export interface PhoneLinkStatus {
  /** Whether Bluetooth can be asked at all (false off the Pi). */
  isAvailable: boolean;
  /** The connected phone's name, or null. */
  connectedDevice: string | null;
  pairedCount: number;
  /** While pairing: when advertising stops (ISO 8601). */
  pairingUntil: string | null;
  /** The phone that paired during the last pairing window. */
  justPaired: string | null;
}
