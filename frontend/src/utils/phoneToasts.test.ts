import { describe, expect, it } from "vitest";
import type { PhoneEvent, PhoneNotification } from "../models/phone";
import {
  MAX_PHONE_TOASTS,
  applyPhoneEvent,
  phoneToastDuration,
  removePhoneToast,
  type PhoneToast,
} from "./phoneToasts";

function text(id: number, body = "hi"): PhoneNotification {
  return {
    id,
    appId: "com.apple.MobileSMS",
    appName: "Messages",
    title: "Alex",
    body,
    receivedAt: "2026-12-04T17:30:00Z",
    photoUrl: null,
    kind: "text",
    group: null,
    groupPhotoUrl: null,
  };
}

const show = (n: PhoneNotification): PhoneEvent => ({ type: "show", notification: n, id: n.id });
const dismiss = (id: number): PhoneEvent => ({ type: "dismiss", notification: null, id });

describe("applyPhoneEvent", () => {
  it("puts the newest popup on top", () => {
    const toasts = [show(text(1)), show(text(2))].reduce(applyPhoneEvent, [] as PhoneToast[]);
    expect(toasts.map((t) => t.notification.id)).toEqual([2, 1]);
  });

  it("replaces a popup whose id arrives again, moving it to the top", () => {
    const toasts = [show(text(1, "first")), show(text(2)), show(text(1, "second"))].reduce(
      applyPhoneEvent,
      [] as PhoneToast[],
    );
    expect(toasts.map((t) => t.notification.id)).toEqual([1, 2]);
    expect(toasts[0].notification.body).toBe("second");
  });

  it(`keeps at most ${MAX_PHONE_TOASTS}`, () => {
    const toasts = [1, 2, 3, 4, 5].map((id) => show(text(id))).reduce(applyPhoneEvent, [] as PhoneToast[]);
    expect(toasts.map((t) => t.notification.id)).toEqual([5, 4, 3]);
  });

  it("marks a popup the phone dismissed, so it can animate out", () => {
    const toasts = applyPhoneEvent(applyPhoneEvent([], show(text(1))), dismiss(1));
    expect(toasts).toHaveLength(1);
    expect(toasts[0].dismissedByPhone).toBe(true);
  });

  it("ignores a dismissal for a popup not on screen", () => {
    const before = applyPhoneEvent([], show(text(1)));
    expect(applyPhoneEvent(before, dismiss(99))).toBe(before);
  });

  it("brings a dismissed id back if the phone shows it again", () => {
    const toasts = [show(text(1)), dismiss(1), show(text(1))].reduce(applyPhoneEvent, [] as PhoneToast[]);
    expect(toasts).toHaveLength(1);
    expect(toasts[0].dismissedByPhone).toBe(false);
  });
});

describe("removePhoneToast", () => {
  it("removes only that popup", () => {
    const toasts = [show(text(1)), show(text(2))].reduce(applyPhoneEvent, [] as PhoneToast[]);
    expect(removePhoneToast(toasts, 1).map((t) => t.notification.id)).toEqual([2]);
  });
});

describe("phoneToastDuration", () => {
  it("starts at seven seconds and grows with the text", () => {
    expect(phoneToastDuration("")).toBe(7_000);
    expect(phoneToastDuration("ok")).toBe(7_090);
  });

  it("caps long texts", () => {
    expect(phoneToastDuration("a".repeat(1_000))).toBe(15_000);
  });
});
