import { Check, Heart, X } from "lucide-react";
import { useSettings } from "../../context/SettingsContext";
import { AMBIENT_CHOICES, THEMES } from "../../utils/themes";
import { Toggle } from "./Toggle";
import { usePc } from "../../hooks/usePc";
import { usePhone } from "../../hooks/usePhone";
import { boboListenDetail } from "../../utils/boboVoice";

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
  const pc = usePc();
  const listenDetail = boboListenDetail(settings.boboVoice !== false, pc.bobo, pc.isLive);
  const { missed } = usePhone();
  const hearts = settings.heartContacts ?? [];
  // Recent one-to-one senders to pick from, so nobody types a name on the hub.
  const senders = [...new Set(missed.filter((m) => m.kind === "text" && !m.group).map((m) => m.title.trim()))]
    .filter((name) => name && !hearts.some((h) => h.toLowerCase() === name.toLowerCase()))
    .slice(0, 6);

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
          <p className="font-semibold text-white">Listen for “Bobo”</p>
          <p className="text-sm text-gray-400">{listenDetail}</p>
        </div>
        <Toggle
          checked={settings.boboVoice !== false}
          onChange={(boboVoice) => void update({ ...settings, boboVoice })}
          label="Listen for Bobo"
        />
      </div>

      <div className="flex items-center justify-between gap-4 rounded-2xl bg-white/[0.07] p-4 ring-1 ring-white/10">
        <div className="min-w-0">
          <p className="font-semibold text-white">Bobo talks</p>
          <p className="text-sm text-gray-400">Answers out loud on the PC; off: every answer shows as text</p>
        </div>
        <Toggle
          checked={settings.boboTalks !== false}
          onChange={(boboTalks) => void update({ ...settings, boboTalks })}
          label="Bobo talks"
        />
      </div>

      <div className="flex flex-col gap-3 rounded-2xl bg-white/[0.07] p-4 ring-1 ring-white/10">
        <div className="min-w-0">
          <p className="font-semibold text-white">Hearts for texts from</p>
          <p className="text-sm text-gray-400">
            {hearts.length > 0
              ? "A text from them makes hearts float around Bobo."
              : senders.length > 0
                ? "Tap someone who texted lately."
                : "Pick from people who texted lately: none right now."}
          </p>
        </div>
        {(hearts.length > 0 || senders.length > 0) && (
          <div className="flex flex-wrap gap-2">
            {hearts.map((name) => (
              <button
                key={`h-${name}`}
                onClick={() => void update({ ...settings, heartContacts: hearts.filter((h) => h !== name) })}
                aria-label={`Stop hearts for ${name}`}
                className="flex h-10 items-center gap-1.5 rounded-full bg-pink-500/25 px-3 text-sm font-semibold text-pink-100 ring-1 ring-pink-400/50 focus:outline-none focus:ring-2 focus:ring-accent"
              >
                <Heart size={14} className="fill-pink-400 text-pink-400" />
                {name}
                <X size={14} className="text-pink-200/70" />
              </button>
            ))}
            {hearts.length < 5 &&
              senders.map((name) => (
                <button
                  key={`s-${name}`}
                  onClick={() => void update({ ...settings, heartContacts: [...hearts, name] })}
                  aria-label={`Hearts for ${name}`}
                  className="flex h-10 items-center gap-1.5 rounded-full bg-black/30 px-3 text-sm text-gray-300 ring-1 ring-white/10 focus:outline-none focus:ring-2 focus:ring-accent"
                >
                  <Heart size={14} />
                  {name}
                </button>
              ))}
          </div>
        )}
      </div>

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
