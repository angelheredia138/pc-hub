# 26: Bobo talks back (architecture plan, 2026-12-11)

Follows `25-bobo-voice.md`. Bobo already hears ("Bobo, …" → Whisper on the PC agent →
keyword parser and runner on the Pi → caption on the hub). This adds his voice: short
spoken answers, played on the PC, and a quieter hub caption.

## Decisions (the developer's)

- **Voice:** Piper `en_US-ryan-medium`, `length_scale 0.85` (about 15% faster). Local,
  free, offline. Bobo is a guy: male voices only. Windows' built-in voices: no (robotic).
- **What he says:** answers to questions (battery, time, what's playing, which playlist,
  texts, Discord status…), failures ("Firefox isn't open", "I couldn't find…"), and "I
  didn't catch that". Questions he asks ("Are you sure?").
- **What he doesn't say:** done-it replies ("Opening Spotify", "Paused", "Skipped",
  "Volume 40"). The action is the answer. Those show **no caption** either.
- **Hub caption:** only "Listening…" / thinking (as now), and "didn't understand" with
  what he heard. Spoken answers are not captioned. "Are you sure?" keeps its caption
  (it's waiting for an answer).
- Worried face stays for failures (it's on the face, not the caption).

## Shape

```
PC agent                                  Pi backend                         Hub screen
────────                                  ──────────                         ──────────
wake → Whisper → voice.heard ───────────▶ parser → runner → VoiceReply
                                          │  reply.Kind decides:
                                          │   Done          → nothing said, no caption
                                          │   Answer/Problem→ voice.say(text), no caption*
                                          │   NotUnderstood → voice.say + caption (heard)
                                          │   Question      → voice.say, then voice.listen
voice.say ◀───────────────────────────────┘
  → BoboSpeaker: Piper → PCM → play
    (Spotify turned down meanwhile,
     wake word deaf while he speaks)
  → voice.spoken (done / failed) ────────▶ (logs; ends the "speaking" face)  ─▶ mouth/face anim
```
\* Failures still set `IsOk=false` on the moment, so the face turns worried, but the
caption isn't drawn.

## 1. PC agent: `BoboSpeaker`

**Engine: Piper standalone for Windows** (`piper_windows_amd64.zip`, rhasspy/piper
release 2023.11.14-2: `piper.exe` + `espeak-ng-data` + onnxruntime DLLs, ~25 MB) plus the
voice (`en_US-ryan-medium.onnx` + `.onnx.json`, ~63 MB).

- Why not Piper's ONNX straight from C# (the agent already has OnnxRuntime): Piper needs
  espeak-ng phonemes first; re-creating that in C# is a big job. The exe does it.
- Why not the Python `piper-tts`: a Python install to ship and keep working; the exe has
  no dependencies.

**Keep one Piper process running** (model loaded once; ~1–2 s to load, then each line
is fast):
`piper.exe -m ryan.onnx --length_scale 0.85 --output_raw` with stdin/stdout redirected.
Write one line of text, read raw 16-bit mono PCM at the model's sample rate (22050 Hz,
from the `.onnx.json`) until the utterance ends. Piper writes raw audio per line; detect
the end by reading what's available and a short stdout quiet (or switch to
`--json-input` with `output_file` per request and play the file: simpler, ~100 ms
slower; **start with the file mode**, it's robust, and optimize only if it feels slow).

- Started lazily on the first `voice.say`, restarted if it exits; killed with the agent.
- Text clean-up before speaking: strip quotes/emoji, spell "%" as "percent", "°" as
  "degrees", times "5:30" fine as is; cap at ~200 characters.

**Playback:** not `PlaySound` (that's the chime and ring, and only one sound at a time).
Use `waveOut` via a small P/Invoke wrapper, or the CoreAudio interop the agent already
has (`CoreAudioInterop.cs`) to open a render client on the default output. Plays on the
**default output device** (same as the chime). One utterance at a time; a new `say`
interrupts the current one.

**While he speaks:**
- **Spotify turned down** to ~30% of its session volume (the song-volume control in
  `CoreAudioService` already finds Spotify's session) and restored after; restore also
  on error and if the user changed it meanwhile (only restore if it's still our value).
- **Wake word deaf** (`VoiceListener` ignores detections) for the speech plus 300 ms, so
  his own voice can't wake him.
- Do-not-disturb: the Pi won't send `say` (listening off = Bobo is off).

**Options** (`Voice:Speech` in appsettings): `PiperPath`, `ModelPath`, `LengthScale`
(0.85), `DuckTo` (0.3), `Enabled`. Installer copies piper + model into
`%LOCALAPPDATA%\PcHubAgent\piper\` (download step in `install-agent.ps1`, like the
Whisper model; skip if present). **Not committed:** the model and exe are downloaded.

## 2. Protocol (both `AgentProtocol.cs` files, kept identical)

- `voice.say` (Pi→agent command): `{ id, text }`. Reply ok once playback *started*
  (or error `SPEECH_UNAVAILABLE` when Piper/model is missing → the Pi falls back to
  showing the caption).
- `voice.spoken` (agent→Pi event): `{ id, ok }` when it finished, so the Pi can start
  `voice.listen` after a question and the face can stop "talking".
- `voice.listen` after a question: the agent queues it until the speech ends (so the mic
  doesn't record his own question).

## 3. Pi backend

`VoiceReply` gets a **`Kind`**: `Done`, `Answer`, `Problem`, `NotUnderstood`,
`Question`. Default from `Ok` (true → Done, false → Problem) so most cases need no change;
set explicitly:

| Kind | Cases |
| --- | --- |
| Answer | battery, time/date, what's playing, which playlist, texts from X, Discord status, clips count, anything that *tells* |
| Done | play/pause/skip/back/volume/output/shuffle/repeat/play X, open/close, navigate, clip that, mute/deafen, DND |
| Problem | `Ok=false` replies (not open, couldn't find, Spotify not signed in) |
| NotUnderstood | the parser's "didn't catch that" |
| Question | "Are you sure?" (lock/restart/shut down/goodnight) |

`BoboVoiceService.Answer`:
- Done: the moment ends right away (face back to normal; as "never mind" does), still
  written to voice history. **Exception:** "Playing X" for a search pick is said
  (it tells which thing he picked: Answer), as is "No playlist called …".
- Answer/Problem: send `voice.say`; moment `Phase=Speaking` (new) with `Reply` set but
  `Caption=false`; ends on `voice.spoken` or after a cap (text length × 80 ms + 1 s).
- NotUnderstood: `voice.say` + caption as now.
- Question: `voice.say`, then (on `voice.spoken`) `ListenForAnswerAsync` as now; the
  caption stays.
- If `voice.say` fails (agent old/no Piper): show the caption as today. So the hub never
  goes silent *and* blank.

New hub setting **"Bobo talks"** (default on) in `HubSettings`; off = today's behaviour
(captions for everything).

## 4. Hub screen

- `PcBoboMoment.Caption` (bool, default true): `BoboCaption` draws nothing when false
  (the clock fade logic already keys off a shown caption).
- New phase `speaking`: face mood **talking**, a small mouth/eye bounce while he talks
  (CSS, like the bop); worried look when `isOk=false`.
- Settings → Bobo: "Bobo talks" toggle.

## 5. Tests

- Agent: `BoboSpeaker` behind `ISpeechEngine` + `IAudioOut` fakes: text clean-up; one at
  a time (new interrupts old); Spotify volume ducked and restored (also on failure, and
  not restored if changed meanwhile); wake word deaf while speaking; `voice.listen`
  waits for speech end; missing Piper → `SPEECH_UNAVAILABLE`.
- Pi: kind table per intent; Done ends the moment without a caption; Answer sends say
  and no caption; say failure falls back to caption; Question listens after `spoken`;
  setting off → old behaviour.
- Screen: no caption when `caption=false`; talking mood from `speaking`.
- By ear: latency from end of command to first word (target under ~1 s), loudness vs
  music, his voice not waking him.

## Build order (each step deployable)

1. Installer downloads Piper + Ryan; `BoboSpeaker` file mode + playback + a hidden
   `voice.say` command. Test from the Pi with one hard-coded answer ("Your phone is at
   62 percent").
2. Protocol `voice.say`/`voice.spoken`, Spotify duck, wake-word deafness.
3. Pi: `Kind` on every reply, `Answer` routing, setting, fallback.
4. Screen: `caption=false`, speaking face, settings toggle.
5. Question flow (say → listen) for "Are you sure?".
6. Later: keep-alive streaming mode if latency feels slow; Pi speaker for the Pi-mic
   hybrid (Piper runs on a Pi 4 too).

## Risks

- **Latency:** Piper load per call ~1–2 s in file mode if the process isn't kept;
  keep it alive from step 1 (one process, `--json-input`, a file per line).
- **Headphones vs speakers:** he plays on the default output; if that's headphones
  while gaming, that's where he speaks. Fine for now.
- **Echo:** without deafness, "…Bobo…" in a reply could re-wake him; replies never say
  his name, and he's deaf while speaking anyway.
- **Downloads:** Piper exe + model come from GitHub/Hugging Face at install; pin the
  versions and check SHA-256 in the installer.

## Status 2026-12-11 (end of session, weekly usage 93%)

**Built and deployed, not committed, not yet heard by the developer:**
- Agent: `Voice/BoboSpeaker.cs` (Piper `--json-input` kept running, a WAV per line,
  played with `PlaySound` sync; Spotify turned down to 30% and restored; wake word
  deaf while speaking + 400 ms). `voice.say` (Mode=id, Text) → `SPEECH_UNAVAILABLE`
  when Piper/voice missing. `SpeechOptions` under `Voice:Speech`.
- Installer downloads Piper 2023.11.14-2 + Ryan **v1.0.0** (`.onnx` SHA-256
  `abf4c274…`; the piper-tts download is a different build and its `.onnx.json` breaks
  the 2023 exe) into `%LOCALAPPDATA%\PcHubAgent\piper`.
- Pi: `ReplyKind` (Done/Answer/Problem/NotUnderstood/Question) from `KindOf(intent,
  reply)`; `BoboVoiceService.Answer` says non-Done replies, sets `PcBoboMoment.Caption`
  (false unless NotUnderstood/Question/texts or talking off); falls back to the caption
  if `voice.say` fails. "Didn't catch that" (missed) is said too. `HubSettings.BoboTalks`.
- Screen: caption hidden when `caption === false`; Settings "Bobo talks" switch.
- Also: sway wider (`SWAY_MOVE` x 11, tilt 9); music mood is a gentle happy ^ ^.
- Valorant closes the Riot Client too (config Process list).
- Tests: agent 275, Pi 636, screen 236.

**Not done yet:**
- `voice.spoken` event and "Are you sure?" listening *after* he finishes speaking (now
  the answer-listen may start while he's still asking; the deaf window covers the wake
  word but `ListenOnce` records immediately: check by ear).
- **Bounce per word while talking** (developer asked; no mouth): agent could send word
  timings, or simpler, the screen bobs ~every 220 ms for the line's estimated length
  (words × ~0.3 s) when a spoken moment arrives (`caption === false`, reply set).
- Tempo: he already sways on detected beats, so faster songs sway faster; a real BPM
  estimate (beat intervals median) could scale sway size per song.

### Round 2 (2026-12-11, developer heard him)
- Works well; **voice sounds unnatural** (all Piper voices). Next: try **Kokoro-82M**
  (Apache-2.0, ONNX, much more natural, male voices e.g. am_michael/am_adam/am_puck;
  ~300 MB fp32 or ~80 MB int8; CPU near real time, fast on GPU). Would replace Piper
  behind `IBoboSpeaker` (kokoro-onnx needs Python or its own phonemizer; check a C#
  route first, else a small Python sidecar like Piper's process).
- Fixed: "close Valorant" when only the Riot Client ran said "Closing Valorant":
  `VoiceApp.AlsoClose` (closed along, not counted as open). "What percent is my phone at"
  → battery (`PhonePercent` rule). Sway wider still (x 16, tilt 12). Music face uses the
  tap's ^ ^ (the softer one was ugly).
- Wanted: cuter, more emoticon-like faces (^-^, :3 vibes, rounded eyes kept; no mouth).
- Seen in the log: "what playlist is playing" answered "Your current playlist": check
  what `GetContextAsync` reads (maybe a playlist literally named that, or a fallback).
- Tomorrow: Pi USB mic.

### Round 3 (2026-12-11)
- Not-understood reply is now "I didn't quite catch that" (code changed, **not deployed**).
- "Your current playlist" was right: the developer has a playlist named "Current".
- **Kokoro samples made** (kokoro-onnx in a scratchpad venv, `kokoro-v1.0.onnx` ~310 MB
  + `voices-v1.0.bin`): am_michael/adam/puck/echo/eric/liam/onyx/fenrir, bm_george/lewis
  at speed 1.1. **On CPU each 3-sentence line took ~1.3–1.8 s** (first 3.3 s, warm-up),
  so a short answer is ~0.5 s: fine. Developer to pick one. Running it from the agent:
  a small Python sidecar (like Piper's kept-alive process, JSON line in → WAV path out)
  is the quickest; the C# route needs espeak phonemes too.
- **Emoticon faces wanted** (drafts shown in chat): happy ^-^/^_^ (round arcs + small
  dash), music d^-^b (same + headphones), confused @.@ (spirals), sad/couldn't u.u
  (U cups + dot), being pet >_<, her texts/pets :3 (ω mouth) with hearts. Drawn as
  strokes in the eye colour, still blinking (scaleY). Replaces the pill-morph moods.
- Kokoro feedback: liked **am_fenrir**, also am_eric / am_echo, but still a bit robotic;
  try slower (speed 0.95–1.0). **Parked: keep Piper Ryan for now**, revisit Kokoro later.
- Face feedback round 2: sharp ^ (not rounded), more space between eyes and mouth,
  thinner confused spiral, the :3 mouth must read as a 3, and try drawn **d** and **b**
  letters instead of headphones for music (d^-^b). Focus: emoticon faces.
- Face round 3 (kaomoji direction, developer's examples: (๑ > ᴗ < ๑) (╥﹏╥) (,,>﹏<,,)
  (˶ˆ꒳ˆ˵) ᕙ( •̀ ᗜ •́ )ᕗ (╥ω╥), from emojicombos.com style): **normal pill eyes by
  default; emotion faces only on conditions, and they don't blink.** Keep real
  headphones for music (drawn d/b rejected). Sideways-3 mouth chosen for :3. Drafts
  map: pet/tap (๑>ᴗ<๑) blush; couldn't do it (╥﹏╥) with dripping tears; didn't catch
  that (,,>﹏<,,) or @_@; music (˶ˆ꒳ˆ˵) + headphones; done/proud ᕙ(•̀ᗜ•́)ᕗ with
  flexing arms; battery dying (╥ω╥); her texts (˶ˆωˆ˵) with hearts. Drawn as SVG
  strokes (blush pink #ED93B1, tears blue #85B7EB), not text.
- **Kaomoji faces BUILT + deployed (2026-12-11):** `components/bobo/BoboEmote.tsx`,
  `emoteFor(mood, hearts)` in `utils/bobo.ts`. joy (tap), cry (couldn't), confused
  (reply contains "catch that" → new mood `confused`), music, sob (low phone battery),
  love (heart contact's text). Drawn in place of the eyes, no blinking; normal pill eyes
  otherwise. Strokes thinner (eyes 10, mouth 5). **Proud ᕙ(•̀ᗜ•́)ᕗ left out**: the arms
  looked off; redesign before adding. Developer will review on the hub.
- **Faces round 4 (developer hated mouths/tears/blush):** eyes only. ^ ^ happy (tap,
  music), u u sad (couldn't, dying phone), > < with hearts (heart contact's text), @ @
  drawn as @ symbols (confused). Normal blinking pill eyes otherwise. **Never give Bobo a
  mouth.** Deployed; developer reviewing.
- Round 5: developer loves the eyes-only faces. Spoken answers / problems / "didn't
  catch that" now last 3.5 s (`SaidFor`) instead of 8 s. **Trying hollow 0-shaped eyes**
  (pill outline, stroke 11, `Bobo.tsx`): revert to `fill` if disliked. @ @ spin while
  confused (`.bobo-spin`).
- **Asked: can he change settings by voice? Not yet.** Next idea: "switch theme to X",
  "headphones white", "turn on ambient", "hearts for …" via a `SettingsIntent` on the
  Pi writing `IHubSettingsStore` (the screen already reloads settings when they change).
- **Bug (developer, 2026-12-11):** going from a blink into "thinking" shows a small
  artifact; the transition isn't smooth (likely the blink's scaleY and the eye-path
  morph running at once on the now-hollow outline). Fix next session.
- **Next plan items:** settings by voice (above), proud face redesign, bounce per word
  while talking, Kokoro voice trial (Fenrir, slower), Pi USB mic hybrid.
