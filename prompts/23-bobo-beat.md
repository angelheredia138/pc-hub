# 23 — Bobo grooves to the beat

Spotify won't give this app a song's tempo (audio features answer 403 for apps
registered after Nov 2024; tried and removed, see `22-bobo-face.md`). So the PC agent
works out the beat itself from the music it hears, and Bobo's groove follows it.

Branch: `feat/bobo-beat`, cut from `feat/bobo-face` once that's merged.

## What it does

- While music plays on the PC, the agent listens to **only the music app's sound**
  (Spotify, or whichever app the hub shows as playing), never the game or Discord.
- Every couple of seconds it works out the tempo (BPM) and where the beats fall, and
  sends them to the Pi when they change.
- Bobo's groove runs at that tempo and dips on the beat. With no beat known (music on
  the phone, a podcast, a quiet intro), he keeps the current 80 BPM groove.

## Cost on the gaming PC

- The capture is the same mechanism Windows uses for screen recorders: a copy of the
  app's audio. It adds no delay and doesn't touch what you hear.
- About every 10 ms it measures how loud the low end is (a few hundred additions);
  every 2 s it compares the last 8 s with itself to find the tempo (one small sum over
  ~800 numbers). Expected: **well under 1% of one core, a few MB of memory.**
- It runs on its own thread at below-normal priority, like the rest of the agent, so a
  game always gets the CPU first. It starts only when music plays and stops 10 s after
  it pauses.
- An agent setting, `Beat:Enabled` in `appsettings.json` (default on), turns it off
  entirely.
- **Done means measured:** the agent's CPU use with a game running and music playing,
  with and without it, and an in-game FPS check. If it isn't negligible, it doesn't ship.

## How

### Agent (`agent/src/PcHubAgent`)

1. **`Pc/AppAudioCapture.cs`**: per-process loopback capture
   (`ActivateAudioInterfaceAsync` with `PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE`,
   Windows 10 2004+ / Windows 11). It uses its own COM interop in `CoreAudioInterop.cs`
   (`IAudioClient`, `IAudioCaptureClient`, the activation completion handler), with no
   new package. The target process comes from the audio session of the media app
   (`IAudioSessionControl2.GetProcessId`, already used for Discord's sessions). It is
   event-driven, so there are no busy loops.
2. **`Pc/BeatTracker.cs`**: pure maths, no Windows, fully unit-tested.
   - Downmix to mono, then low-pass (~150 Hz, one biquad) to keep the kick and bass.
   - Take energy per 10 ms frame; the rises in energy are the "onsets".
   - Every 2 s, autocorrelate the last 8 s of onsets over 70–180 BPM, weighted gently
     toward ~120 to settle double/half guesses. That gives the BPM and a confidence.
   - Find the phase (where beats land) by comb-matching onsets at that tempo, giving
     the time of the last beat.
   - Report only when confident, and smooth over a few windows so the BPM doesn't
     wobble.
3. **`Pc/BeatService.cs`**: hosted service.
   - Watches the media state; while something plays, captures that app's process.
   - Feeds the tracker and publishes changes (BPM moves by more than 2, or the phase
     drifts by more than 60 ms) through `PcStateTracker`.
   - It follows the app when it switches, and it stops when paused or disabled.
4. **Protocol**: add `double? Bpm` and `long? LastBeatMsAgo` to `MediaStateDto`, at the
   end and nullable, so old agents and Pis still understand each other. This goes in
   both copies of `AgentProtocol.cs`.

### Backend

- `AgentStateStore` keeps the fields. `PcMedia` gains `Bpm` and `LastBeatAt`, which is
  turned into Pi wall-clock time on arrival; a few ms of network latency is fine.
- Tests cover the mapping and an agent that sends neither field.

### Frontend

- `models/pc.ts` `PcMedia` gains `bpm` and `lastBeatAt`.
- HomePage and ambient: use the PC's beat when the PC is the one playing (same rule the
  hub already uses to pick PC media vs. Spotify), else 80 BPM.
  `grooveSeconds(bpm)` (already in `utils/bobo.ts`) folds it to 70–135.
- **On the beat:** `Bobo` sets a negative `animation-delay` so the groove's dips line
  up with `lastBeatAt`. It re-aligns only when the tempo or phase report changes, never
  per frame, and the move-mixing on each loop stays as it is.
- Tests: tempo to loop length (exists), and the phase-to-delay maths.

## Tests and checks

- `BeatTracker` against synthetic click tracks: 90/120/140/174 BPM, with noise, with
  swing, with a silent gap. Each must land within ±2 BPM and settle within 8 s, with no
  report on silence or noise only.
- Real songs on the PC: you pick three or four with known BPMs; compare in the agent
  log.
- The CPU/FPS measurement above, during a game.
- On the Pi: watch Bobo with a steady song and record a short burst of screenshots.

## Out of scope

- Beat for music playing on the phone or another speaker (nothing to listen to; those
  stay at 80 BPM).
- Any visual change to the groove moves themselves.

## History: paused 2026-12-10, mid-test

Built but **uncommitted and not wired to the screen**. In the agent: `Pc/BeatTracker.cs`,
`BeatReporter.cs`, `AppAudioCapture.cs`, `MusicProcess.cs`, `BeatService.cs`,
`HearBeatCommand.cs`, `BeatOptions`, and `beat.state` in both `AgentProtocol.cs`. On
the Pi: `AgentStateStore` (moves beat times onto the Pi clock) and `PcBeat` in
`PcStateResponse`. The frontend is untouched, and the real agent on the PC was never
updated; only a test copy ran.

What testing found:
- **Per-app capture works** on the PC (Spotify only), at **0.1–0.36% of one core**.
- **Tempo from listening** is roughly right but jumps between double and half speed.
  **Beat timing from listening alone is unreliable** on real music (±400 ms between
  readings). Averaging bass over 20 ms fixed a real smearing bug; it wasn't enough.
- **ReccoBeats** (`api.reccobeats.com/v1/audio-features?ids=<spotify id>`, free, no key)
  gives exact tempos: Mr. Brightside 148.0, Blinding Lights 171.0, Fill In The Blank
  162.8. **Gap:** newer songs can be missing (Serpentine by Wisp, Aug 2025: not there,
  and Deezer has bpm 0). Deezer's `bpm` is often 0, so it's not a fallback.
  ReccoBeats `track?ids=` also accepts an ISRC.
- **Next test (where we paused):** give the listener ReccoBeats' exact tempo and only
  find where the beats land:
  `PcHubAgent.exe --hear-beat Spotify 30 --bpm 162.8` with Fill In The Blank playing.
  Pass if the beat stays within ~50 ms of both the last prediction and the first
  reading.

Decision after the test:
- If it passes: ReccoBeats tempo (Pi looks it up from `trackId`, cached) plus the
  listener for where the beats land, while the PC plays.
- If it fails: ReccoBeats tempo only, speed matched and not on the beat, and remove the
  agent listening code.

Either way, songs with no tempo stay at 80 bpm. Sending song IDs to ReccoBeats was
explained to the user, who suggested an external lookup; confirm before shipping.

## Test result (2026-12-10 evening): known tempo + listening — passes

Fill In The Blank on loop, `--hear-beat Spotify 40 --bpm 162.8`, Spotify's volume very
low (peak 0.00–0.01):
- **Once the beat is clear (lock strength ≥ ~0.12, from ~18 s on): each reading lands
  within ±40 ms of the previous prediction** (4, 12, 16, 22, −2, −31, −37, −13, 16, 16,
  10 ms). Against the first reading it wanders slowly, 40–120 ms over 20 s. That's a
  real drummer with no click track, so continuous re-locking is needed, and works.
- In the first ~16 s (strength 0.02–0.08) two readings were off by ~100 ms, so beat
  timing should only be used above a strength threshold (~0.12).
- CPU 0.23% of one core. The reporter re-sent every 2–4 s at a 60 ms drift threshold,
  so the screen must ease into corrections, not jump.
- Consistent isn't the same as correct: a fixed offset (late, or on the off-beat) can
  only be judged by watching Bobo on the Pi.

Proposed build:
- Pi looks up ReccoBeats tempo by Spotify `trackId` (cached) and sends it to the agent
  (`beat.tempo` command).
- Agent listens only with a known tempo, for where the beats land.
- Screen: speed from the tempo (any device, PC or phone), beat timing when the PC's
  is in, eased in smoothly.
- No tempo, newer songs: steady 80 bpm.
- Drop the agent's own tempo search.

## As built (2026-12-10, uncommitted on `feat/bobo-face`)

- **Pi:** `ISongTempoService` / `ReccoBeatsTempoService` looks up the tempo by Spotify
  track id, cached 6 h (5 min after a failure), and passes it on with the `media.tempo`
  command (`Bpm`, `Title`). `GET api/tempo/{trackId}?title=` (22-char id) serves the
  screen. `AgentStateStore` moves `beat.state` onto the Pi clock (`SentAtUnixMs`).
- **Agent:** `BeatService` listens to Spotify only, and only while it has a tempo and a
  Spotify session is playing. `BeatFeed` (shared with `--hear-beat`) fills short gaps
  with silence and starts over after >1 s. `BeatTracker.Analyse(bpm)` needs a known
  tempo (8 s history, ≥6 s). `BeatReporter`: lock ≥ 0.12, first beat needs two readings
  within 50 ms, re-sends on >40 ms drift, keeps the beat through 30 s of weak lock.
  Logs a `Beat:` status line once a minute. `Beat:Enabled` turns it off.
- **Screen:** `useBoboGroove` asks `/api/tempo` when a song starts and every 30 s while
  it plays (cached on the Pi; re-tells a PC that restarted). Speed from the tempo
  (`grooveSeconds`, folded into 70–135); `grooveRate` eases the CSS animation onto the
  beat (±12%, over 2 loops) when the PC's beat agrees with the tempo within 0.5 bpm.
  No tempo: 80 bpm.

Checked on the real setup, Fill In The Blank: tempo 162.8 from ReccoBeats, agent
listening, beat sent. Filmed Bobo on the Pi (burst screenshots, PC→Pi clock offset
measured over ssh) against the PC's beats: dips a median **+52 ms** and **+34 ms** after
the beat in two clean runs (one run in between was spoiled by the screen changing
layout). CPU 0.2–0.5% of one core. The measuring script was a scratch file, not kept.

Song changes (same day): Bobo shows a "thinking" mood (headphones on, left eye
squinted, looking up and aside) when the track changes, for at least 1 s and until the
tempo is in (at most 3 s), then starts the groove fresh at the new speed instead of
changing speed mid-move (`withThinking`, `useBoboGroove(track, isPlaying).isThinking`).
The song tile shows a chip: "163 bpm", or a dimmed "no bpm" when ReccoBeats doesn't
have the song (he grooves at a steady 80 then).

## Replaced (2026-12-10 night): he bops to the sound itself

Everything above about tempos and beats is gone. The tempo lookup (ReccoBeats,
`TempoController`, `media.tempo`), the agent's beat finding (`BeatTracker`,
`BeatReporter`, `BeatFeed`, `beat.state`), the playback-rate glide and the
thinking face are all deleted. Bobo now bops to the PC's live music levels, the
same ones that drive the equalizer, so there is no BPM to find and no fallback.

- **Agent.** `LevelsService` listens to Spotify while the Pi says the screen is
  watching (`levels.watch`, every 30 s; it stops 2 minutes after the last one, or
  10 s after Spotify goes quiet). It sends 8 bands 30 times a second
  (`audio.levels`). `--hear-levels [app] [seconds] [--every]` prints them. The
  config section is `Levels:Enabled`.
- **Pi.** `PcLevelsWatcher` sends `levels.watch` as soon as a screen opens
  `api/pc/levels`, then every 30 s while any screen has it open.
  `AgentStateStore.PublishLevels` passes the levels straight on; nothing is stored.
- **Screen.** `usePcLevels` runs while music plays and keeps the bands as 0–1.
  On every frame Bobo's loop runs `bopStep`:
  - his loudness is mostly the bass;
  - a jump of 0.06 or more above the recent level, at least 260 ms after the last
    one, counts as a hit;
  - each hit throws him into a dip on alternate sides, deeper for a harder hit,
    with a new random move each time;
  - a critically damped spring brings him back up.
  The transform is written straight onto `.bobo`, which runs no CSS animation
  while grooving. With no live levels (Spotify isn't playing on the PC) he stands
  still with his headphones on and the bars hide.
- **Checked on the Pi.** He dips about every 0.3–0.6 s with the song; the Pi was
  about 72% idle.
