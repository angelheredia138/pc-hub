import {
  Cloud,
  CloudDrizzle,
  CloudFog,
  CloudLightning,
  CloudMoon,
  CloudRain,
  CloudSnow,
  CloudSun,
  Moon,
  Sun,
  type LucideIcon,
} from "lucide-react";
import { useClock } from "../../hooks/useClock";
import { useLongPress } from "../../hooks/useLongPress";
import { useWeather } from "../../hooks/useWeather";
import { formatClock } from "../../utils/clock";
import {
  describeWeather,
  formatTemperature,
  type WeatherIconKind,
} from "../../utils/weather";

const noop = () => {};

/** The icons for each condition, by day and by night. */
const WEATHER_ICONS: Record<WeatherIconKind, { day: LucideIcon; night: LucideIcon }> = {
  clear: { day: Sun, night: Moon },
  "partly-cloudy": { day: CloudSun, night: CloudMoon },
  cloudy: { day: Cloud, night: Cloud },
  fog: { day: CloudFog, night: CloudFog },
  drizzle: { day: CloudDrizzle, night: CloudDrizzle },
  rain: { day: CloudRain, night: CloudRain },
  snow: { day: CloudSnow, night: CloudSnow },
  storm: { day: CloudLightning, night: CloudLightning },
};

/** The icon for a condition, with a moon instead of a sun at night. */
function WeatherIcon({ kind, isDay }: { kind: WeatherIconKind; isDay: boolean }) {
  const icons = WEATHER_ICONS[kind];
  const Icon = isDay ? icons.day : icons.night;
  return <Icon className="h-10 w-10 text-gray-200" strokeWidth={1.5} aria-hidden />;
}

/**
 * The current temperature with the condition centred under it, and the icon beside
 * them, for the top-right corner; `compact` is just a small icon and the temperature.
 * Absent when there is no reading to show.
 */
export function WeatherNow({ compact = false }: { compact?: boolean }) {
  const weather = useWeather();
  if (!weather) return null;

  const { label, icon } = describeWeather(weather.weatherCode);

  if (compact) {
    const Icon = weather.isDay ? WEATHER_ICONS[icon].day : WEATHER_ICONS[icon].night;
    return (
      <div className="flex items-center gap-2 pr-1" aria-label={`${formatTemperature(weather.temperature)}, ${label}`}>
        <Icon className="h-6 w-6 text-gray-300" strokeWidth={1.5} aria-hidden />
        <span className="text-2xl font-light tabular-nums text-gray-200">{formatTemperature(weather.temperature)}</span>
      </div>
    );
  }

  return (
    // Icon beside the temperature; the condition centred under the temperature alone.
    <div className="grid grid-cols-[auto_auto] items-center gap-x-3 pr-5">
      <WeatherIcon kind={icon} isDay={weather.isDay} />
      {/* The degree sign hangs off the number, so the condition centres on the digits. */}
      <span className="relative justify-self-center text-5xl font-light tabular-nums text-white">
        {formatTemperature(weather.temperature).replace("°", "")}
        <span className="absolute left-full top-0">°</span>
      </span>
      <p className="col-start-2 mt-1 text-center text-base text-gray-400">{label}</p>
    </div>
  );
}

/**
 * The small clock for the top of home, where Bobo is the centrepiece: "11:12 AM" and
 * "12/10/2026" on one line. A long press opens the settings.
 */
export function SmallClock({ onLongPress }: { onLongPress?: () => void }) {
  const { time, period, numericDate } = formatClock(useClock());
  const press = useLongPress(onLongPress ?? noop);

  return (
    <div className="flex select-none items-baseline gap-3 whitespace-nowrap" {...(onLongPress ? press : {})}>
      <span className="text-3xl font-light tabular-nums text-white">
        {time}
        <span className="ml-1 text-base text-gray-400">{period}</span>
      </span>
      <span className="text-lg tabular-nums text-gray-400">{numericDate}</span>
    </div>
  );
}

/**
 * The large centred clock with the date beneath it. A long press opens the settings,
 * so the home screen needs no gear. `size` "md" is a step smaller, for under Bobo.
 */
export function Clock({ onLongPress, size = "lg" }: { onLongPress?: () => void; size?: "lg" | "md" }) {
  const now = useClock();
  const { time, period, date } = formatClock(now);
  const press = useLongPress(onLongPress ?? noop);

  return (
    <div className="flex select-none flex-col items-center text-center" {...(onLongPress ? press : {})}>
      {/* The digits are what's centred; AM/PM hangs off their right edge. */}
      <div className="relative">
        <span
          className={`${size === "lg" ? "text-8xl" : "text-7xl"} font-extralight leading-none tracking-tight tabular-nums text-white`}
        >
          {time}
        </span>
        <span
          className={`absolute bottom-0 left-full ml-2 ${size === "lg" ? "text-2xl" : "text-xl"} font-light text-gray-400`}
        >
          {period}
        </span>
      </div>
      <p className={size === "lg" ? "mt-3 text-xl text-gray-400" : "mt-2 text-lg text-gray-400"}>{date}</p>
    </div>
  );
}
