import { describe, expect, it } from "vitest";
import type { MissedText } from "../models/phone";
import { badgeCount, formatAgo, groupMissedTexts, groupTextSender } from "./missedTexts";

function text(id: number, title: string, body: string, receivedAt: string, photoUrl: string | null = null): MissedText {
  return { id, title, body, receivedAt, photoUrl, kind: "text", group: null, groupPhotoUrl: null };
}

function groupText(id: number, title: string, group: string, body: string, receivedAt: string): MissedText {
  return { ...text(id, title, body, receivedAt), group };
}

describe("groupMissedTexts", () => {
  it("is empty when nothing was missed", () => {
    expect(groupMissedTexts([])).toEqual([]);
  });

  it("groups each sender's texts, oldest first", () => {
    const senders = groupMissedTexts([
      text(1, "Alex", "one", "2026-12-05T08:00:00Z"),
      text(2, "Sam", "hey", "2026-12-05T08:01:00Z"),
      text(1, "Alex", "two", "2026-12-05T08:02:00Z"),
    ]);

    expect(senders.map((s) => s.title)).toEqual(["Alex", "Sam"]);
    expect(senders[0].texts.map((t) => t.body)).toEqual(["one", "two"]);
    expect(senders[0].latestAt).toBe("2026-12-05T08:02:00Z");
  });

  it("puts the sender with the newest text first", () => {
    const senders = groupMissedTexts([
      text(1, "Alex", "one", "2026-12-05T08:00:00Z"),
      text(2, "Sam", "hey", "2026-12-05T09:00:00Z"),
    ]);

    expect(senders.map((s) => s.title)).toEqual(["Sam", "Alex"]);
  });

  it("keeps one sender together across notification ids", () => {
    const senders = groupMissedTexts([
      text(1, "Alex", "before", "2026-12-05T08:00:00Z"),
      text(40, "Alex", "after reconnect", "2026-12-05T08:05:00Z", "/api/phone/contacts/a.png"),
    ]);

    expect(senders).toHaveLength(1);
    expect(senders[0].texts).toHaveLength(2);
    expect(senders[0].photoUrl).toBe("/api/phone/contacts/a.png");
  });

  it("keeps a group chat's texts together under the group, apart from direct texts", () => {
    const conversations = groupMissedTexts([
      groupText(1, "Alex", "The Crew", "group one", "2026-12-05T08:00:00Z"),
      text(2, "Alex", "just to you", "2026-12-05T08:01:00Z"),
      groupText(3, "Sam", "The Crew", "group two", "2026-12-05T08:02:00Z"),
    ]);

    expect(conversations.map((c) => [c.title, c.isGroup])).toEqual([
      ["The Crew", true],
      ["Alex", false],
    ]);
    expect(conversations[0].texts.map((t) => t.title)).toEqual(["Alex", "Sam"]);
    expect(conversations[1].texts.map((t) => t.body)).toEqual(["just to you"]);
  });

  it("uses the group's photo for a group, not the sender's", () => {
    const [crew] = groupMissedTexts([
      { ...groupText(1, "Alex", "The Crew", "hi", "2026-12-05T08:00:00Z"), photoUrl: "/a.png", groupPhotoUrl: "/crew.png" },
    ]);

    expect(crew.photoUrl).toBe("/crew.png");
  });

  it("keeps a person and a group of the same name apart", () => {
    const conversations = groupMissedTexts([
      groupText(1, "Sam", "Alex", "in the group", "2026-12-05T08:00:00Z"),
      text(2, "Alex", "direct", "2026-12-05T08:01:00Z"),
    ]);

    expect(conversations).toHaveLength(2);
  });
});

describe("groupTextSender", () => {
  it("names who sent a group text", () => {
    expect(groupTextSender(groupText(1, "Alex", "The Crew", "on my way", "2026-12-05T08:00:00Z"))).toBe("Alex");
  });

  it("leaves out a name the text already starts with", () => {
    expect(groupTextSender(groupText(1, "Alex", "The Crew", "Alex reacted 😂 to “hi”", "2026-12-05T08:00:00Z"))).toBeNull();
  });
});

describe("formatAgo", () => {
  const now = new Date("2026-12-05T12:00:00Z");

  it("says now for under a minute", () => {
    expect(formatAgo("2026-12-05T11:59:30Z", now)).toBe("now");
  });

  it("counts minutes, then hours, then days", () => {
    expect(formatAgo("2026-12-05T11:55:00Z", now)).toBe("5m ago");
    expect(formatAgo("2026-12-05T09:00:00Z", now)).toBe("3h ago");
    expect(formatAgo("2026-12-04T11:00:00Z", now)).toBe("1d ago");
  });
});

describe("badgeCount", () => {
  it("shows the count, capped at 99+", () => {
    expect(badgeCount(3)).toBe("3");
    expect(badgeCount(120)).toBe("99+");
  });
});
