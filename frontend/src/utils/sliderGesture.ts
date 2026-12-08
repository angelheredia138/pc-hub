/** How far a finger must move before a touch on a slider counts as a drag or a scroll. */
export const GESTURE_SLOP_PX = 8;

/**
 * What a touch that started on a slider has turned into, given how far it has moved:
 * a sideways drag (change the volume), a vertical swipe (let the list scroll), or not
 * yet either (still within the slop, which also covers a plain tap).
 */
export function classifyGesture(dx: number, dy: number): "drag" | "scroll" | null {
  if (Math.hypot(dx, dy) < GESTURE_SLOP_PX) {
    return null;
  }
  return Math.abs(dx) > Math.abs(dy) ? "drag" : "scroll";
}

/**
 * The value (0–100) under a finger at clientX on a range input, allowing for the thumb:
 * its centre travels from half a thumb in from the left edge to half a thumb in from
 * the right.
 */
export function sliderValueAt(clientX: number, left: number, width: number, thumbPx: number): number {
  const travel = width - thumbPx;
  if (travel <= 0) {
    return 0;
  }
  const fraction = (clientX - left - thumbPx / 2) / travel;
  return Math.round(Math.min(1, Math.max(0, fraction)) * 100);
}
