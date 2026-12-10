import { Check } from "lucide-react";
import { useSettings } from "../../context/SettingsContext";
import { AMBIENT_CHOICES, THEMES } from "../../utils/themes";
import { Toggle } from "./Toggle";

/** What the home background does while a song plays. */
type MusicBackground = "theme" | "tint" | "cover";

const MUSIC_BACKGROUNDS: { id: MusicBackground; label: string }[] = [
  { id: "theme", label: "Theme" },
  { id: "tint", label: "Tint" },
  { id: "cover", label: "Cover" },
];

const HEADPHONES: { id: "charcoal" | "white" | "deep"; label: string }[] = [
  { id: "charcoal", label: "Charcoal" },
  { id: "white", label: "White" },
  { id: "deep", label: "Deep" },
];

const MUSIC_BACKGROUND_HINTS: Record<MusicBackground, string> = {
  theme: "While a song plays, home and ambient keep the theme.",
  tint: "While a song plays, the glow takes the cover's colour.",
  cover: "While a song plays, home and ambient show its cover, blurred.",
};

/** Theme presets as swatches, the music background, Bobo, and the ambient mode delay. */
export function ThemeSection() {
  const { settings, update } = useSettings();
  const musicBackground: MusicBackground = settings.coverBackground ? "cover" : settings.albumTint ? "tint" : "theme";

  return (
    <div className="flex flex-col gap-5">
      <div className="grid grid-cols-4 gap-3">
        {THEMES.map((theme) => {
          const selected = settings.theme === theme.id;
          return (
            <button
              key={theme.id}
              onClick={() => void update({ ...settings, theme: theme.id })}
              aria-pressed={selected}
              className={`relative flex h-24 flex-col justify-end overflow-hidden rounded-2xl p-3 text-left ring-2 transition-transform active:scale-[0.97] focus:outline-none ${
                selected ? "ring-white" : "ring-white/10"
              }`}
              style={{ background: `radial-gradient(ellipse at top, ${theme.glow} 0%, #000 90%)` }}
            >
              <span
                className="absolute right-3 top-3 flex h-6 w-6 items-center justify-center rounded-full"
                style={{ backgroundColor: theme.accent }}
              >
                {selected && <Check className="h-4 w-4 text-black" strokeWidth={3} aria-hidden />}
              </span>
              <span className="text-sm font-semibold text-white">{theme.name}</span>
            </button>
          );
        })}
      </div>

      <div className="flex items-center justify-between gap-4 rounded-2xl bg-white/[0.07] p-4 ring-1 ring-white/10">
        <div className="min-w-0">
          <p className="font-semibold text-white">Background with music</p>
          <p className="text-sm text-gray-400">{MUSIC_BACKGROUND_HINTS[musicBackground]}</p>
        </div>
        <div
          className="flex shrink-0 gap-1 rounded-full bg-black/30 p-1"
          role="radiogroup"
          aria-label="Background while music plays"
        >
          {MUSIC_BACKGROUNDS.map(({ id, label }) => {
            const selected = musicBackground === id;
            return (
              <button
                key={id}
                role="radio"
                aria-checked={selected}
                onClick={() => void update({ ...settings, albumTint: id === "tint", coverBackground: id === "cover" })}
                className={`h-10 min-w-11 rounded-full px-3 text-sm font-semibold transition-colors focus:outline-none focus:ring-2 focus:ring-accent ${
                  selected ? "bg-accent text-black" : "text-gray-300"
                }`}
              >
                {label}
              </button>
            );
          })}
        </div>
      </div>

      <div className="flex items-center justify-between gap-4 rounded-2xl bg-white/[0.07] p-4 ring-1 ring-white/10">
        <div>
          <p className="font-semibold text-white">Show Bobo</p>
          <p className="text-sm text-gray-400">The little face above the clock and in ambient mode.</p>
        </div>
        <Toggle
          checked={settings.bobo !== false}
          onChange={(bobo) => void update({ ...settings, bobo })}
          label="Show Bobo"
        />
      </div>

      {settings.bobo !== false && (
        <div className="flex items-center justify-between gap-4 rounded-2xl bg-white/[0.07] p-4 ring-1 ring-white/10">
          <div className="min-w-0">
            <p className="font-semibold text-white">Bobo's headphones</p>
            <p className="text-sm text-gray-400">What he wears while music plays. Deep is a dark shade of the theme.</p>
          </div>
          <div className="flex shrink-0 gap-1 rounded-full bg-black/30 p-1" role="radiogroup" aria-label="Bobo's headphones">
            {HEADPHONES.map(({ id, label }) => {
              const selected = (settings.boboHeadphones ?? "charcoal") === id;
              return (
                <button
                  key={id}
                  role="radio"
                  aria-checked={selected}
                  onClick={() => void update({ ...settings, boboHeadphones: id })}
                  className={`h-10 min-w-11 rounded-full px-3 text-sm font-semibold transition-colors focus:outline-none focus:ring-2 focus:ring-accent ${
                    selected ? "bg-accent text-black" : "text-gray-300"
                  }`}
                >
                  {label}
                </button>
              );
            })}
          </div>
        </div>
      )}

      <div className="flex items-center justify-between gap-4 rounded-2xl bg-white/[0.07] p-4 ring-1 ring-white/10">
        <div className="min-w-0">
          <p className="font-semibold text-white">Ambient mode</p>
          <p className="text-sm text-gray-400">After this long without a touch: the cover, or a big clock.</p>
        </div>
        <div className="flex shrink-0 gap-1 rounded-full bg-black/30 p-1" role="radiogroup" aria-label="Ambient mode delay">
          {AMBIENT_CHOICES.map((minutes) => {
            const selected = (settings.ambientMinutes ?? 2) === minutes;
            return (
              <button
                key={minutes}
                role="radio"
                aria-checked={selected}
                onClick={() => void update({ ...settings, ambientMinutes: minutes })}
                className={`h-10 min-w-11 rounded-full px-3 text-sm font-semibold transition-colors focus:outline-none focus:ring-2 focus:ring-accent ${
                  selected ? "bg-accent text-black" : "text-gray-300"
                }`}
              >
                {minutes === 0 ? "Off" : `${minutes}m`}
              </button>
            );
          })}
        </div>
      </div>
    </div>
  );
}
