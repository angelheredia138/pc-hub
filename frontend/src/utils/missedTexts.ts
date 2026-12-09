import type { MissedText } from "../models/phone";

/** One conversation's missed texts, as the list shows them: a group chat, or one person. */
export interface MissedConversation {
  /** Stable key: the group's or the sender's name, kept apart so a person and a group of the same name don't merge. */
  key: string;
  /** The group's name, or the sender's. */
  title: string;
  /** Whether this is a group chat; its texts then say who sent each. */
  isGroup: boolean;
  photoUrl: string | null;
  /** Its texts, oldest first, as in a conversation. */
  texts: MissedText[];
  /** When the newest arrived (ISO 8601). */
  latestAt: string;
}

/**
 * Groups missed texts by conversation, the one with the newest text first: a group
 * chat's texts together under the group, anyone else's under their name. Grouped by name
 * rather than notification id, since iOS gives each text its own id.
 */
export function groupMissedTexts(missed: MissedText[]): MissedConversation[] {
  const byConversation = new Map<string, MissedConversation>();

  for (const text of missed) {
    const group = text.group ?? null;
    const key = group !== null ? `group:${group}` : `person:${text.title}`;
    const photoUrl = group !== null ? (text.groupPhotoUrl ?? null) : text.photoUrl;
    const conversation = byConversation.get(key);
    if (conversation) {
      conversation.texts.push(text);
      if (text.receivedAt > conversation.latestAt) conversation.latestAt = text.receivedAt;
      if (photoUrl) conversation.photoUrl = photoUrl;
    } else {
      byConversation.set(key, {
        key,
        title: group ?? text.title,
        isGroup: group !== null,
        photoUrl,
        texts: [text],
        latestAt: text.receivedAt,
      });
    }
  }

  for (const conversation of byConversation.values()) {
    conversation.texts.sort((a, b) => a.receivedAt.localeCompare(b.receivedAt));
  }

  return [...byConversation.values()].sort((a, b) => b.latestAt.localeCompare(a.latestAt));
}

/**
 * Who to name before a group text, or null when the text already says it ("Iris reacted
 * 😂 to ...") or has no sender.
 */
export function groupTextSender(text: MissedText): string | null {
  const sender = text.title.trim();
  if (!sender || text.body.startsWith(sender)) return null;
  return sender;
}

/** "now", "5m ago", "3h ago" or "1d ago": how long ago a text arrived. */
export function formatAgo(receivedAt: string, now: Date): string {
  const minutes = Math.floor((now.getTime() - new Date(receivedAt).getTime()) / 60_000);
  if (minutes < 1) return "now";
  if (minutes < 60) return `${minutes}m ago`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `${hours}h ago`;
  return `${Math.floor(hours / 24)}d ago`;
}

/** The badge's text: the count, capped so the pill stays small. */
export function badgeCount(count: number): string {
  return count > 99 ? "99+" : String(count);
}
