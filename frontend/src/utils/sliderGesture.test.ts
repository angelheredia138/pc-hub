import { describe, expect, it } from "vitest";
import { classifyGesture, sliderValueAt, verticalSliderValueAt } from "./sliderGesture";

describe("classifyGesture", () => {
  it("waits while the finger has barely moved (a tap)", () => {
    expect(classifyGesture(0, 0)).toBeNull();
    expect(classifyGesture(4, -5)).toBeNull();
  });

  it("treats a mostly vertical move as a scroll", () => {
    expect(classifyGesture(3, 12)).toBe("scroll");
    expect(classifyGesture(-10, -10)).toBe("scroll");
  });

  it("treats a mostly sideways move as a drag", () => {
    expect(classifyGesture(12, 3)).toBe("drag");
    expect(classifyGesture(-9, 2)).toBe("drag");
  });
});

describe("sliderValueAt", () => {
  it("maps the thumb's travel to 0–100", () => {
    expect(sliderValueAt(111, 100, 222, 22)).toBe(0);
    expect(sliderValueAt(211, 100, 222, 22)).toBe(50);
    expect(sliderValueAt(311, 100, 222, 22)).toBe(100);
  });

  it("clamps outside the track", () => {
    expect(sliderValueAt(0, 100, 222, 22)).toBe(0);
    expect(sliderValueAt(999, 100, 222, 22)).toBe(100);
  });
});

describe("verticalSliderValueAt", () => {
  // A 222 px track from y=100 to y=322, with a 22 px thumb: 200 px of travel.
  it("is 0 at the bottom and 100 at the top, allowing for the thumb", () => {
    expect(verticalSliderValueAt(311, 100, 222, 22)).toBe(0);
    expect(verticalSliderValueAt(111, 100, 222, 22)).toBe(100);
    expect(verticalSliderValueAt(211, 100, 222, 22)).toBe(50);
  });

  it("clamps outside the track", () => {
    expect(verticalSliderValueAt(999, 100, 222, 22)).toBe(0);
    expect(verticalSliderValueAt(0, 100, 222, 22)).toBe(100);
  });
});
