import { describe, expect, it } from "vitest";
import { formatClock, msUntilNextMinute } from "./clock";

describe("formatClock", () => {
  it("splits an afternoon time", () => {
    // Built from local fields, so the test passes in any time zone.
    const parts = formatClock(new Date(2026, 11, 4, 17, 5));
    expect(parts).toEqual({ time: "5:05", period: "PM", date: "Friday, December 4", numericDate: "12/4/2026" });
  });

  it("shows midnight as 12 AM", () => {
    const parts = formatClock(new Date(2026, 11, 5, 0, 30));
    expect(parts.time).toBe("12:30");
    expect(parts.period).toBe("AM");
  });
});

describe("formatClock numericDate", () => {
  it("is month/day/year", () => {
    expect(formatClock(new Date(2026, 11, 10, 9, 5)).numericDate).toBe("12/10/2026");
  });
});

describe("msUntilNextMinute", () => {
  it("counts down to the next minute boundary", () => {
    expect(msUntilNextMinute(new Date(2026, 11, 4, 17, 5, 45, 500))).toBe(14_500);
  });

  it("is a full minute exactly on the boundary", () => {
    expect(msUntilNextMinute(new Date(2026, 11, 4, 17, 5, 0, 0))).toBe(60_000);
  });
});
