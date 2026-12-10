import { Smartphone } from "lucide-react";
import { usePhone } from "../../hooks/usePhone";

/** At or below this the level turns red, as on the iPhone. */
export const LOW_BATTERY_PERCENT = 20;

/**
 * The iPhone's battery: a phone glyph, the percentage and a small battery that fills to
 * match, red when low. Absent when no phone is connected. The iPhone shares only the
 * level over Bluetooth, not whether it's charging, so there's no charging bolt.
 */
export function PhoneBattery() {
  const { battery } = usePhone();
  if (battery === null) return null;

  const low = battery <= LOW_BATTERY_PERCENT;

  return (
    <div
      className={`flex h-10 items-center gap-1.5 px-1 ${low ? "text-red-400" : "text-gray-400"}`}
      role="img"
      aria-label={`Phone battery ${battery}%`}
    >
      <Smartphone className="h-4 w-4" strokeWidth={2} aria-hidden />
      <span className="text-sm font-medium tabular-nums">{battery}%</span>
      <span
        className="relative ml-0.5 flex h-3.5 w-7 items-center rounded-[4px] border-[1.5px] border-current p-[1.5px]"
        aria-hidden
      >
        <span
          className={`h-full rounded-[2px] ${low ? "bg-red-500" : "bg-current"}`}
          style={{ width: `${Math.max(battery, 8)}%` }}
        />
        <span className="absolute -right-[4.5px] top-1/2 h-1.5 w-[2px] -translate-y-1/2 rounded-r-sm bg-current" />
      </span>
    </div>
  );
}
