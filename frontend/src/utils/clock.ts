/** A moment split into the pieces the home-screen clock draws separately. */
export interface ClockParts {
  /** "5:42" */
  time: string;
  /** "PM" */
  period: string;
  /** "Friday, December 4" */
  date: string;
  /** "12/4/2026", for the small clock above Bobo. */
  numericDate: string;
}

// The kiosk is an English appliance; pinning the locale keeps the layout stable even if
// Chromium starts up with a different default.
const LOCALE = "en-US";

const timeFormat = new Intl.DateTimeFormat(LOCALE, {
  hour: "numeric",
  minute: "2-digit",
  hour12: true,
});

const dateFormat = new Intl.DateTimeFormat(LOCALE, {
  weekday: "long",
  month: "long",
  day: "numeric",
});

const numericDateFormat = new Intl.DateTimeFormat(LOCALE, {
  month: "numeric",
  day: "numeric",
  year: "numeric",
});

/**
 * Splits a moment into a 12-hour time, its AM/PM marker, and a long date, in the
 * device's own time zone.
 */
export function formatClock(now: Date): ClockParts {
  const parts = timeFormat.formatToParts(now);
  const value = (type: Intl.DateTimeFormatPartTypes) =>
    parts.find((part) => part.type === type)?.value ?? "";

  return {
    time: `${value("hour")}:${value("minute")}`,
    period: value("dayPeriod").toUpperCase(),
    date: dateFormat.format(now),
    numericDate: numericDateFormat.format(now),
  };
}

/** Milliseconds from `now` until the next minute begins. */
export function msUntilNextMinute(now: Date): number {
  return 60_000 - (now.getSeconds() * 1_000 + now.getMilliseconds());
}
