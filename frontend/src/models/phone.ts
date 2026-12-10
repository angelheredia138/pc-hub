// Models for iPhone notifications relayed over Bluetooth.

/** What a notification is: a text (or another allowed app's notification), or a missed call. */
export type PhoneNotificationKind = "text" | "missedCall";

/** A notification from the phone. */
export interface PhoneNotification {
  /** The phone's id for it; a later dismissal names the same id. */
  id: number;
  /** The iOS bundle id, e.g. "com.apple.MobileSMS". */
  appId: string;
  /** The app's display name, e.g. "Messages". */
  appName: string;
  /** For a text, who sent it. */
  title: string;
  /** For a text, what it says. */
  body: string;
  /** When the Pi received it (ISO 8601). */
  receivedAt: string;
  /** The sender's contact photo on the Pi (an API path), or null to draw initials. */
  photoUrl: string | null;
  /** A text or a missed call. */
  kind: PhoneNotificationKind;
  /** For a group text, the group's name; null for a one-to-one text. */
  group: string | null;
  /** The group's photo on the Pi (an API path), or null to draw its initials. */
  groupPhotoUrl: string | null;
}

/** A text (or missed call) the Pi showed that is still unread on the phone. */
export interface MissedText {
  /** Its notification's id. iOS gives each text its own; an updated notification may repeat one. */
  id: number;
  /** Who sent it. */
  title: string;
  /** What it says. */
  body: string;
  /** When the Pi received it (ISO 8601). */
  receivedAt: string;
  /** The sender's contact photo on the Pi (an API path), or null to draw initials. */
  photoUrl: string | null;
  /** A text or a missed call. */
  kind: PhoneNotificationKind;
  /** For a group text, the group's name; null for a one-to-one text. */
  group: string | null;
  /** The group's photo on the Pi (an API path), or null to draw its initials. */
  groupPhotoUrl: string | null;
}

/** The phone ringing, from any app that rings through iOS's call screen. */
export interface PhoneCall {
  /** The call notification's id; the phone dismisses it when the ringing stops. */
  id: number;
  /** Which app is ringing: "Phone", "FaceTime", "WhatsApp"... */
  appName: string;
  /** Who is calling, as the phone names them. */
  caller: string;
  /** Their contact photo on the Pi (an API path), or null to draw initials. */
  photoUrl: string | null;
  /** The phone's label for answering ("Accept"), or null when it offers none. */
  answerLabel: string | null;
  /** The phone's label for declining ("Decline"), or null when it offers none. */
  declineLabel: string | null;
  /** When it started ringing (ISO 8601). */
  receivedAt: string;
}

/** One message on the phone event stream. */
export type PhoneEvent =
  | { type: "show"; notification: PhoneNotification; id: number }
  | { type: "dismiss"; notification: null; id: number }
  /** Every text still unread on the phone, oldest first; replaces any earlier list. */
  | { type: "missed"; notification: null; id: null; missed: MissedText[] }
  /** The call ringing now, or null once it stops. */
  | { type: "call"; notification: null; id: number | null; call: PhoneCall | null }
  /** The phone's battery level in percent, or null once it's no longer known. */
  | { type: "battery"; notification: null; id: null; percentage: number | null };
