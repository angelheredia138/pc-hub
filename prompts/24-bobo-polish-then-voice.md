# 24 — Bobo: smoother, bigger bops and a lower spot on home, then voice

Handoff written 2026-12-10, at the end of the session that built Bobo's face, the
equalizer and the bop-to-the-sound (`22-bobo-face.md`, `23-bobo-beat.md`).

## Status: DONE (2026-12-10). Voice (phase 2) is ready to start.

**Nothing in this file blocks phase 2 any more.** Items 1, 1b and 2 below are all
done, approved by the developer, committed and on `main` (`545e2f6`, fast-forwarded
from `feat/bobo-face` and pushed). Go straight to "3. Then: voice" at the end, and
the plan in `22-bobo-face.md` under "Phase 2 preview".

What shipped, in short (all in `frontend/src/utils/bobo.ts`, tests in `bobo.test.ts`):

- **Timing kept exactly:** the same hits as before (`HIT_RISE` 0.06,
  `MIN_HIT_GAP_MS` 260, `LATELY_MS` 220). Raising the gap was tried and rejected:
  on real data it made him fire ~370 ms after a beat, off the grid.
- **Off-beats:** a hit within 400 ms of the last *beat* (`QUICK_HIT_MS`) is an
  off-beat: a dip 0.6 as deep, and no swing. It's measured from the last beat, not
  the last hit, so a real beat after an off-beat still counts.
- **Fixed sway, no randomness** (the developer's ask): `SWAY_PATTERN` is left,
  middle, right, middle, over and over. He moves to the next spot on a beat, at most
  every 550 ms. The middle is a straight-down bop (13%); the sides lean 7% sideways,
  12% down, 5.5° tilt. `nextGrooveStep` and the random moves are gone.
- **Rounder dips:** a stiff spring going down (30/s), so the bottom still lands on
  the hit (~75 ms), and soft ones coming back up (16/s) and side to side (10/s).
  The push fades over 240 ms, the lean over 1100 ms.
- **1b, singing (option 1, screen only):** `bopVoice` is the middle bands (2–5).
  It's compared with its own last few seconds and spread, so a swell (−1…1) is
  relative to the song. A swell lifts him up to 5% and widens his lean up to 1.6×.
  In silence he keeps what he'd heard, and the first singing sets the baseline, so a
  song starting or a pause isn't a swell. Options 2 and 3 (PC-side vocal or pitch)
  were not needed.
- **2, home placement: option (b) picked.** Bobo stays at 250. The now-playing tile
  is slimmer (`p-2`, 56 px cover, `p-3` buttons), the tile row is `h-12`, and Bobo's
  area is `pt-24`. Ambient is unchanged.
- Checks at commit: frontend 224 tests pass, tsc is clean, eslint shows the same 6
  errors that were already there (none in Bobo's files). Deployed to the Pi
  (frontend).

## Where things stood before this work (history)

- All of Bobo's work is **uncommitted** on `feat/bobo-face`. It covers the face, moods,
  headphones, the ambient layout, the equalizer, the bop to the sound, and the
  blurred-cover backdrop.
- It is **deployed**: the Pi had a full deploy, and the PC agent was reinstalled.
- Commit, merge and push only when the developer says so. There are no PRs: the
  branch is fast-forwarded into main.
- How the bop works now is under "Replaced" at the end of `23-bobo-beat.md`. In short:
  - the agent's `LevelsService` sends 8 bands 30 times a second;
  - the Pi's `PcLevelsWatcher` keeps the agent listening while a screen watches;
  - on screen, `bopStep` in `frontend/src/utils/bobo.ts` turns bass hits into dips;
  - `Bobo.tsx`'s frame loop writes the transform onto `.bobo`.
- Checks at hand-off:
  - frontend: 221 tests pass, tsc is clean, and eslint shows the 6 errors that
    were already there;
  - Pi: 286 tests pass;
  - agent: 231 tests pass.

## What the developer said about the bop (2026-12-10)

> "Bopping bigger and smoother. It kind of looks like Bobo's just jittering left and
> right. But honestly it's pretty on beat. It's pretty good. This was the greatest
> implementation so far."

So keep the timing, which reacts to the music's own hits. Change the look of the
motion only.

## The polish plan (done; kept for history)

### 1. Bigger, smoother bops (don't lose the timing)

The tuning is in `frontend/src/utils/bobo.ts`. Here is why it looks jittery today:

- **Short dips.** The push fades fast (`PUSH_FADE_MS` 200) and the spring is stiff
  (`BOP_SPRING` 32/s). Each dip is a quick flick, about 60% of its size, then back up.
- **Every hit flips sides,** and hits can be as close as `MIN_HIT_GAP_MS` 260 ms. On
  busy songs that is a left–right twitch about 3–4 times a second.
- **The moves are small** (`GROOVE_MOVES`: about 5% sideways, 9% down, 4° tilt).
- **Sensitivity:** `HIT_RISE` is 0.06 and `LATELY_MS` is 220. Real levels sit high
  (the agent's AGC), so a kick only rises about 0.1–0.3.

Ideas to try, judged on the Pi with grim bursts plus the developer's eye:

- **Bob on every hit, sway every other one.** Dip down on each hit, but change
  sides only every second hit (or only if 500 ms or more have passed). That's half
  the left–right switches without missing beats.
- **A softer spring with a longer push** (spring about 14–18/s, push about
  300–400 ms) gives a rounder, fuller dip. It also lands later, so check the timing
  still reads as on the beat.
- **Bigger moves:** scale `GROOVE_MOVES` up about 1.3–1.5×. The equalizer box and
  the headphones must still look right at the deepest dip.
- **A raised `MIN_HIT_GAP_MS`** (about 350–400) so fast hi-hat passages can't
  machine-gun him.
- **Tests:** `src/utils/bobo.test.ts` ("bop" block) has the shape tests. Update the
  numbers. Keep "on beat" as a test: the deepest point arrives soon after the hit.
- **Real data:** `PcHubAgent.exe --hear-levels Spotify 6 --every` prints every
  reading. Build it to the scratchpad and feed a recording through a quick
  simulation of `bopStep`. That's how the hit threshold was tuned.

### 1b. Idea: move to the melody and the singing, not only the drums

The developer noticed he moves to the **kicks and drums**, and asked whether he could
follow the **melody or the vocals** more. They're unsure how viable that is, so look
into it and propose before building. Do this after (or together with) the
smoothing in 1.

Why he follows the drums today: `bopLoudness` is about 70% bass (bands 0–1), and a hit
is a sudden jump, which is exactly what a kick or snare is. Singing and melody change
more smoothly, so they rarely count as hits.

Options, cheapest first:

1. **Screen only, no PC change.** Vocals and most melody sit in the middle bands,
   roughly 300 Hz–3 kHz (about bands 2–5 of the 8).
   - Add a second, slower signal from those bands that drives a gentle sway or head
     tilt following the phrasing.
   - Keep the bass hits for the down-dips, so timing stays tight. The drums give the
     bop; the singing gives the sway.
   - Cheap, but it hears guitars and synths in the same bands as the voice.
2. **PC hears the singer better.** Vocals are usually mixed dead centre, while many
   instruments are spread left and right.
   - The capture is folded to mono today (`AppAudioCapture`). Keep left and right,
     and measure the centre signal minus the sides in the vocal range.
   - Send it as one more value with the levels: a rough "voice is singing now" level.
     It costs a little more CPU (measure with `--hear-levels`).
3. **PC tracks the melody's pitch.** Find the main note in the vocal range (an FFT
   peak or autocorrelation, a few times a second). Send "how high the tune is", so
   Bobo's eyes or head lift on high notes and sink on low ones.
   - Feasible and still cheap on the PC; it's the most expressive option.
   - It's noisier on dense mixes, so smooth it heavily.
4. **True vocal separation** (Demucs/Spleeter-style models) works, but it's too
   heavy to run live next to games, and it adds latency. Not recommended.

Recommendation to put to the developer: 1 first (quick to try and judge on the
Pi), then 2 or 3 if the sway doesn't read as "following the singing". The bass hits
should keep driving the dips either way, because that timing is what they liked.

### 2. Bobo sits too high on the home screen

- On the **ambient** screen his height is perfect. Don't change it.
- On the **home** (non-ambient) screen he's a little too high: his headphones almost
  touch the small clock at the top.
- The developer is weighing two fixes and wants them compared:
  - **(a)** make Bobo smaller on home, so he can sit lower;
  - **(b)** make everything else on home a little smaller (the now-playing tile,
    the tile row, the clock/weather), so Bobo keeps his size and moves lower.
- Where to look:
  - `frontend/src/pages/HomePage.tsx`, around line 266. Bobo is
    `<Bobo size={250} …>` inside `flex flex-1 items-center justify-center pt-20`.
  - The small clock is rendered at about line 238, and the volume slider column is
    at about line 261.
  - The bottom area holds the now-playing tile and the tile grid.
- Suggested approach: screenshot both options on the Pi (800×480) and let the
  developer pick. Check with and without a song playing: the now-playing tile
  changes the free space.

### 3. Then: voice (Bobo phase 2): READY, start here

The bop and placement are approved, committed and merged (see "Status" at the top),
so start on voice now. The plan is in `prompts/22-bobo-face.md` under "Phase 2
preview".

- Wake word "Bobo", checked with Whisper on the PC, with a chime.
- "Bobo, clip that" is the only command that mutes Discord.
- App launches only from an allowlist.

Declined, don't re-propose: timers/alarms, Alexa, phone reminders, "Hey Bobo",
muting Discord for everything, animal styles for now, a mouth.

## Handy recipes

- **Pi screenshot:**
  ```
  ssh -i ~/.ssh/id_ed25519_pi angel@raspberrypi.local 'export WAYLAND_DISPLAY=wayland-0 XDG_RUNTIME_DIR=/run/user/1000; grim /tmp/x.png'
  ```
  Then scp it back. A loop of `grim -s 0.5 -g "150,40 500x280"` gives about 12
  frames a second for tracking his eyes.
- **Deploy:**
  - Pi: `bash deploy/deploy.sh`, or `--frontend` for the screen only.
  - Agent: `powershell -NoProfile -ExecutionPolicy Bypass -File .\agent\install\install-agent.ps1`.
    Run it in the user's terminal: %LOCALAPPDATA% is virtualised for the app's own
    shell.
- **Never print** the Pi's `appsettings.Production.json`: it holds secrets.
