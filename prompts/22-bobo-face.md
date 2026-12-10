# PC Hub — Bobo, phase 1: the face

Read `prompts/13-pc-hub-roadmap.md` first. This item is **frontend only**, plus one
settings field in the backend. **No voice yet**: that is phase 2 (end of this file).

## What the developer asked for (2026-12-10)

- "pivoting the PC Hub to be more of a voice assistant sort of vibe … a whole character
  for it, like a little guy in the middle, maybe just like a face that shows ambiently
  that just kind of like moves around sometimes and reacts to like notifications or
  incoming calls"
- Named **Bobo**. Of nine drafted styles (and monkey, dog and cat versions) they picked
  **style 1, "Pill eyes"**, "for now": two tall rounded pill eyes, no mouth.
- Placement (picked from options): **home: Bobo above the clock**, the clock a little
  smaller under it, nothing else moves. **Ambient with music: keep the big cover, small
  Bobo bopping in the bottom-left corner**; ambient without music: Bobo big and centred
  with the clock under it.
- The first sketch's eyelids were dark rectangles painted over the eyes, and they
  covered the toasts "like eyebrows". **Eyelids must be clip paths, never paint**, and
  nothing of Bobo may ever draw over the toast stack.

- **Changed while building (2026-12-10):** "the center point should be Bobo nowadays".
  Home is now **Bobo big (230 px) in the middle**, the **time small at the top centre
  with a numeric date** ("11:15 AM 12/10/2026", long-press still opens Settings), and the
  **weather shrunk** to a small icon and temperature in the top-right. With Bobo off,
  home is the old layout (big centred clock, full weather).

- **More feedback (2026-12-10):** the up-and-down bop and lowered eyes looked silly.
  Music is now **plain eyes + headphones** (band and cups in `--color-accent`, slipping
  on/off) and a **side-to-side sway**. **Ambient matches home**: small clock on top,
  Bobo big in the middle, and while a song plays its cover, title and artist small along
  the bottom; its background follows the **same** "Background with music" choice as home
  (one setting for both, by request). Also: **Power is the far-right tile** (default
  order and the Pi's saved order), and the Audio tile's corner badge is a bigger round
  output icon without the ⇄ arrows.

- **Groove and headphones, final (2026-12-10):** the groove mixes three moves at random
  each loop (big bounce half the time, diagonal sway, head nod; each 80–120% size,
  either side first) via CSS variables set on `animationiteration`, at a fixed 80 bpm.
  **Song tempo isn't available:** Spotify's audio features answer 403 for this app
  (registered after Nov 2024); tried and removed. A beat from the PC's audio (agent
  loopback) could feed `grooveSeconds` later. Headphones are a tall band to just under
  the clock with big cups; **Settings › Theme › Bobo's headphones: Charcoal (default) /
  White / Deep** (a dark shade of the accent), `boboHeadphones` in both settings models.

## Out of scope (decided, don't re-propose)

Timers and alarms, phone reminders of any kind (push apps, iCloud calendar alerts,
Bluetooth arrive/leave: all rejected), Alexa, animal styles (maybe later), a mouth.

## The design

### Look

- An SVG: two pills (about 0.7 : 1 width to height, fully rounded), side by side with a
  gap of about one eye width. Colour: `var(--color-accent-light)`, so it follows the
  theme (and the album tint, which only changes the glow).
- **Lids are a `clipPath` per eye**: an upper and a lower edge that can move in and tilt.
  Closed, happy (^ ^, lower edge rises as a curve), sleepy (upper edge most of the way
  down), droopy (upper edges tilted down at the outer corners), wide (eyes scale up).
- Motion: CSS transforms and transitions only (springy `cubic-bezier(.3,1.4,.5,1)`).
  **No `filter`, blur, glow or shadows**: the Pi 4's GPU process has crashed before (18).
- `prefers-reduced-motion`: keep blinks and mood changes, drop glances, bops and shakes.

### Component layout

| File | What |
| --- | --- |
| `components/bobo/Bobo.tsx` | Draws Bobo. Props: `mood`, `size` (px width), `className`. Owns the blink timer (every 2–6 s, a double blink 1 time in 5) and the idle glances (every 1.5–4 s a small random look, 40% back to centre; only in `idle` and `music`) |
| `utils/bobo.ts` | Pure: the mood list, its priority, and `pickMood(inputs)`. Unit tested |
| `hooks/useBoboMood.ts` | Reads the contexts that already exist and feeds `pickMood`; holds the short-lived reactions (a text, a clip) for a few seconds |
| `index.css` | Bobo's keyframes (bop, shake, hop, z-float), next to the other keyframes |

### Moods and what triggers them (highest priority first)

| Mood | Trigger (existing state) | Looks like |
| --- | --- | --- |
| `alert` | A phone call ringing (`usePhone().call`) or a Discord incoming call | Wide eyes, quick shake |
| `happy` | A clip saved (a new item in `pc.clips` reaching its saved state), for ~2.5 s; also a tap on Bobo on home | ^ ^ eyes and a little hop |
| `notice` | A new phone text toast or Discord message toast, for ~2 s | Glances up towards the toast stack, eyes slightly wider |
| `droopy` | Phone battery at 20% or below (`usePhone().battery`) | Outer corners drooping, slower blinks |
| `music` | Spotify playing (`usePlayback().isPlaying`) | Gentle head bop at a fixed pace (no beat sync in phase 1), relaxed lids |
| `sleepy` | Ambient between 23:00 and 06:00 with nothing playing | Lids most of the way down, slow blinks, a small "z" drifting up |
| `idle` | Otherwise | Blinks and glances |

The **Goodnight screen** shows Bobo yawning shut above "Goodnight". The two **ring
screens** (`PhoneCallOverlay`, `IncomingCallOverlay`, z-50) cover home, so each gets a
small `alert` Bobo under the caller's name.

### Placement

- **Home** (`HomePage.tsx`): Bobo (about 150 px wide) above `<Clock>` in the centred
  middle area; the clock steps down one size. Check it still fits with the now-playing
  bar and the in-call Discord tile showing (800×480). A tap on Bobo plays `happy`; the
  long-press on the clock for Settings is unchanged.
- **Ambient, no music** (`ClockAmbient`): Bobo big (about 260 px) and centred, the clock
  under it.
- **Ambient, music** (`NowPlayingAmbient`): the cover stays; small Bobo (about 90 px)
  bottom-left, mirroring the clock bottom-right, in `music` mood.
- Bobo stays under the toast stack (z-40) and the ring screens (z-50) everywhere.

### Setting

**Settings › Theme › Show Bobo** (`bobo: boolean`, default `true`): `HubSettings` in
`models/settings.ts` and `DEFAULT_SETTINGS`, and the backend's `HubSettings.cs` /
`FileHubSettingsStore.cs` (a missing field in an old `settings.json` reads as true).
Off: home and ambient look exactly as they do today.

## Part B: blurred album cover as the home background

Asked the same day: "When a song is playing, can we make it configurable to replace the
background with a blurred version of the song's album cover? So that I can switch
between having it just my normal theme versus the song's cover blurred."

- **Settings › Theme › Background while music plays**: a three-way choice, **Theme**
  (today's look), **Album tint** (today's `albumTint`: the glow takes the cover's
  colour), **Blurred cover**. Stored as `musicBackground: "theme" | "tint" | "cover"`;
  an old file's `albumTint: true` reads as `"tint"`, otherwise `"theme"`. Frontend
  model, `DEFAULT_SETTINGS`, backend `HubSettings.cs` and the store's migration.
  **As built:** kept `albumTint` and added `coverBackground` (cover wins; the store
  turns the tint off when both are on). Settings shows "Background with music:
  Theme / Tint / Cover". The blur is a 64 px canvas with `ctx.filter = blur(5px)`.
- **Home only**, and only while Spotify is playing a track with a cover; otherwise the
  theme as now. (Ambient's music mode already shows a blurred cover; the player page
  keeps its own background.)
- **Cheap blur:** don't use a full-screen CSS `filter: blur` on home (it sits under
  everything that animates, Bobo included). Draw the cover onto a tiny canvas (about
  24×24) once per cover, as the album tint already does (Spotify covers send CORS), and
  show that data URL stretched over the screen: the browser's smoothing makes it a soft
  blur for free. A dark scrim (about 50% black) on top keeps the clock, tiles and Bobo
  readable. Cross-fade (~600 ms) when the cover changes and back to the theme on pause.
- Verify on the Pi: a few covers (a bright one, a white one, a dark one) with the clock,
  tiles and Bobo readable on each; switch the setting live.

## Tests

- `utils/bobo.test.ts`: priority order (call beats everything, a clip beats a text,
  battery beats music, sleepy only in ambient at night), and the timed reactions ending.
- Backend: an old settings file without `bobo` loads as true.
- `npm test`, `dotnet test backend`, lint clean in new files.

## Verify on the Pi

Branch `feat/bobo-face`. Full deploy (the settings field is backend too). Screenshots of:
home with and without a track, ambient both ways, a loopback text (Bobo glances up and
the toast is fully visible above him), a low battery, Settings › Show Bobo off. Check
the kiosk's CPU in `top` idle before and after; Bobo should add next to nothing.
**Nothing is merged until the developer has seen it running.**

## Phase 2 preview (voice; the next item, ready to start: phase 1 and its polish in `24-…` are done)

Wake word **"Bobo"** alone (cheap detector such as openWakeWord on the PC mic, then
whisper confirms the transcript starts with "Bobo"), a listening chime in the
headphones (agent `sound.play`), on-screen replies. Commands: pause/skip, song and PC
volume, phone battery, texts from someone, Discord mute/deafen, clips today,
**"Bobo, clip that"** (the only command that mutes Discord, via the clip-naming flow),
and **"Bobo, open Valorant / open Firefox / go to YouTube"** (the agent launches from a
fixed allowlist of apps and sites; spoken text is never run as a command).
Bobo's `listening` and `thinking` moods arrive with it. **The command may come before
the name** ("clip that, Bobo"): keep a rolling buffer of the last ~5 s of mic audio, and
when the wake word fires, transcribe the buffer plus what follows, so either order works.
